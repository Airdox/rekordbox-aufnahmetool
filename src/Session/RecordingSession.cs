using System;
using System.IO;
using System.Threading;
using DjStudio.Core.Audio;
using DjStudio.Core.Export;
using DjStudio.Core.Midi;
using DjStudio.Core.Storage;
using DjStudio.Core.Tracklist;

namespace DjStudio.Core.Session
{
    public sealed class SessionCompletedEventArgs : EventArgs
    {
        public bool Succeeded { get; }
        public string FinalAudioPath { get; }
        public string CueSheetPath { get; }
        public string TracklistTextPath { get; }
        public double DurationSeconds { get; }
        public int TrackCount { get; }
        public string ErrorMessage { get; }

        public SessionCompletedEventArgs(ExportReport report, int trackCount)
        {
            Succeeded = report.Succeeded;
            FinalAudioPath = report.FinalAudioPath;
            CueSheetPath = report.CueSheetPath;
            TracklistTextPath = report.TracklistTextPath;
            DurationSeconds = report.DurationSeconds;
            TrackCount = trackCount;
            ErrorMessage = report.ErrorMessage;
        }

        public SessionCompletedEventArgs(string error)
        {
            Succeeded = false;
            ErrorMessage = error;
        }
    }

    public sealed class RecordingSession : IDisposable
    {
        private readonly AudioRingBuffer ringBuffer = new AudioRingBuffer(2048);
        private readonly Midi14BitParser midiParser = new Midi14BitParser();
        private readonly AudibilityFsm tracklistFsm = new AudibilityFsm();

        private WasapiCaptureEngine audioEngine;
        private Flx4MidiEngine midiEngine;
        private ResilientWavWriter wavWriter;
        private Thread diskWriterThread;
        private volatile bool isRecording;
        private volatile bool isPaused;
        private string tempWavPath;
        private ExportOptions currentExportOptions;

        public bool IsRecording => isRecording;
        public bool IsPaused => isPaused;
        public AudibilityFsm Tracklist => tracklistFsm;
        public Midi14BitParser Midi => midiParser;
        public WasapiCaptureEngine Audio => audioEngine;

        public double CurrentRecordingSeconds => wavWriter?.DurationSeconds ?? 0.0;
        public long DroppedAudioPackets => ringBuffer.DroppedPackets;

        public double PeakLeftDbfs => audioEngine?.PeakLeftDbfs ?? -60.0;
        public double PeakRightDbfs => audioEngine?.PeakRightDbfs ?? -60.0;
        public float PeakLeft => audioEngine?.PeakLeft ?? 0f;
        public float PeakRight => audioEngine?.PeakRight ?? 0f;

        public string LastError { get; private set; }

        public event EventHandler<SessionCompletedEventArgs> SessionCompleted;
        public event Action<string> OnSessionError;

        public RecordingSession()
        {
            audioEngine = new WasapiCaptureEngine(ringBuffer);
            audioEngine.OnError += err => { LastError = err; };
            midiEngine = new Flx4MidiEngine(midiParser);
            midiEngine.OnError += err => { LastError = err; };
            tracklistFsm.BindMidiParser(midiParser, () => CurrentRecordingSeconds);
            try
            {
                midiEngine.Start();
            }
            catch { }
        }

        public bool StartMonitoring(string audioEndpoint)
        {
            if (!midiEngine.IsListening)
            {
                try { midiEngine.Start(); } catch { }
            }
            if (audioEngine == null) return false;
            if (audioEngine.IsRunning) return true;
            try
            {
                audioEngine.Start(audioEndpoint, isCaptureFlow: false);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void StopMonitoring()
        {
            if (!isRecording && audioEngine != null && audioEngine.IsRunning)
            {
                audioEngine.Stop();
            }
        }

        public bool Start(string audioEndpoint, string outputDirectory, string sessionName, ExportOptions exportOptions)
        {
            if (isRecording) return false;

            if (!DiskSpaceMonitor.HasSufficientSpace(outputDirectory, 2.0))
            {
                OnSessionError?.Invoke("Insufficient disk space (< 2.0 GiB available).");
                return false;
            }

            currentExportOptions = exportOptions ?? new ExportOptions();
            currentExportOptions.OutputDirectory = outputDirectory;
            currentExportOptions.OutputBaseName = sessionName;

            string outDir = Path.GetFullPath(outputDirectory);
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);

            tempWavPath = Path.Combine(outDir, $"{sessionName}_{DateTime.UtcNow:yyyyMMddTHHmmssZ}_temp.wav");

            try
            {
                ringBuffer.Reset();

                if (!audioEngine.IsRunning)
                {
                    audioEngine.Start(audioEndpoint, isCaptureFlow: false);

                    // Wait briefly for format negotiation
                    int waited = 0;
                    while (audioEngine.StreamInfo == null && waited < 1000)
                    {
                        Thread.Sleep(20);
                        waited += 20;
                    }
                }
                else
                {
                    int waited = 0;
                    while (audioEngine.StreamInfo == null && waited < 500)
                    {
                        Thread.Sleep(20);
                        waited += 20;
                    }
                }

                if (audioEngine.StreamInfo == null)
                {
                    string err = audioEngine.LastError ?? "Failed to negotiate WASAPI stream format.";
                    audioEngine.Stop();
                    LastError = err;
                    OnSessionError?.Invoke(err);
                    return false;
                }

                wavWriter = new ResilientWavWriter(tempWavPath, audioEngine.StreamInfo);
                if (!midiEngine.IsListening)
                {
                    try { midiEngine.Start(); } catch { }
                }

                // If user hasn't moved faders yet, initialize standard starting state (Deck 1 active, Deck 2 ready, Crossfader center)
                if (!midiParser.HasUserMovedFaders)
                {
                    midiParser.SetInitialFaderState(Midi14BitParser.Max14BitValue, 0, Midi14BitParser.Max14BitValue / 2);
                }
                tracklistFsm.UpdateFaders(midiParser.Channel1Normalized, midiParser.Channel2Normalized, midiParser.CrossfaderNormalized, 0.0);

                isRecording = true;
                isPaused = false;

                diskWriterThread = new Thread(DiskWriterLoop)
                {
                    Name = "Session_Disk_Writer",
                    IsBackground = true,
                    Priority = ThreadPriority.Normal
                };
                diskWriterThread.Start();

                return true;
            }
            catch (Exception ex)
            {
                isRecording = false;
                audioEngine.Stop();
                midiEngine.Stop();
                wavWriter?.Dispose();
                wavWriter = null;
                OnSessionError?.Invoke($"Session start failed: {ex.Message}");
                return false;
            }
        }

        public void Pause()
        {
            if (isRecording && !isPaused)
            {
                isPaused = true;
            }
        }

        public void Resume()
        {
            if (isRecording && isPaused)
            {
                isPaused = false;
            }
        }

        public void Stop()
        {
            if (!isRecording) return;

            isRecording = false;
            isPaused = false;

            audioEngine.Stop();
            // Keep midiEngine listening for continuous controller monitoring

            if (diskWriterThread != null && diskWriterThread.IsAlive)
            {
                diskWriterThread.Join(3000);
            }
            diskWriterThread = null;

            if (wavWriter != null)
            {
                wavWriter.Close();
                wavWriter = null;
            }

            // Close pending tracks in FSM
            tracklistFsm.StopAll(CurrentRecordingSeconds);
            currentExportOptions.Tracklist = tracklistFsm.ConfirmedTracks;

            // Execute automated export pipeline
            var report = ExportPipeline.Execute(tempWavPath, currentExportOptions);
            SessionCompleted?.Invoke(this, new SessionCompletedEventArgs(report, tracklistFsm.ConfirmedTracks.Count));
        }

        private void DiskWriterLoop()
        {
            long lastCheckpointTime = Environment.TickCount64;

            while (isRecording || ringBuffer.Count > 0)
            {
                if (ringBuffer.TryDequeue(out AudioPacket packet))
                {
                    if (!isPaused)
                    {
                        wavWriter.WritePacket(packet);
                    }
                }
                else
                {
                    Thread.Sleep(10);
                }

                // Advance FSM with current recording audio time
                tracklistFsm.Tick(CurrentRecordingSeconds);

                // Checkpoint every 5 seconds
                long now = Environment.TickCount64;
                if (now - lastCheckpointTime >= 5000)
                {
                    wavWriter?.Checkpoint();
                    lastCheckpointTime = now;
                }
            }

            wavWriter?.Checkpoint();
        }

        public void Dispose()
        {
            Stop();
            audioEngine?.Dispose();
            midiEngine?.Dispose();
            wavWriter?.Dispose();
        }
    }
}
