using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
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
        public string CsvTracklistPath { get; }
        public string SetDirectory { get; }
        public double DurationSeconds { get; }
        public int TrackCount { get; }
        public string ErrorMessage { get; }
        public ExportOptions ExportOptions { get; }
        public bool LoudnessOptimized { get; }
        public double AppliedGainDb { get; }
        public double? InputIntegratedLufs { get; }
        public string LoudnessOptimizationMode { get; }

        public SessionCompletedEventArgs(ExportReport report, int trackCount)
            : this(report, trackCount, null)
        {
        }

        public SessionCompletedEventArgs(ExportReport report, int trackCount, ExportOptions exportOptions)
        {
            Succeeded = report?.Succeeded ?? false;
            FinalAudioPath = report?.FinalAudioPath;
            CueSheetPath = report?.CueSheetPath;
            TracklistTextPath = report?.TracklistTextPath;
            CsvTracklistPath = report?.CsvTracklistPath;
            SetDirectory = report?.SetDirectory;
            DurationSeconds = report?.DurationSeconds ?? 0.0;
            TrackCount = trackCount;
            ErrorMessage = report?.ErrorMessage;
            ExportOptions = exportOptions;
            LoudnessOptimized = report?.LoudnessOptimized ?? false;
            AppliedGainDb = report?.AppliedGainDb ?? 0.0;
            InputIntegratedLufs = report?.InputIntegratedLufs;
            LoudnessOptimizationMode = report?.LoudnessOptimizationMode;
        }

        public SessionCompletedEventArgs(string error)
        {
            Succeeded = false;
            ErrorMessage = error;
        }
    }

    public sealed class RecordingFinalizedEventArgs : EventArgs
    {
        public bool Succeeded { get; }
        public string SourceWavPath { get; }
        public double DurationSeconds { get; }
        public IReadOnlyList<TrackEntry> ConfirmedTracks { get; }
        public string ErrorMessage { get; }

        public RecordingFinalizedEventArgs(string wavPath, double duration, IReadOnlyList<TrackEntry> tracks)
        {
            Succeeded = true;
            SourceWavPath = wavPath;
            DurationSeconds = duration;
            ConfirmedTracks = tracks;
        }

        public RecordingFinalizedEventArgs(string error)
        {
            Succeeded = false;
            ErrorMessage = error;
            ConfirmedTracks = Array.Empty<TrackEntry>();
        }
    }

    public sealed class RecordingSession : IDisposable
    {
        private readonly AudioRingBuffer ringBuffer = new AudioRingBuffer(2048);
        private readonly Midi14BitParser midiParser = new Midi14BitParser();
        private readonly AudibilityFsm tracklistFsm = new AudibilityFsm();
        private readonly object tracklistLock = new object();

        private readonly AutoResetEvent packetAvailableEvent = new AutoResetEvent(false);
        private WasapiCaptureEngine audioEngine;
        private Flx4MidiEngine midiEngine;
        private ResilientWavWriter wavWriter;
        private Thread diskWriterThread;
        private volatile bool isRecording;
        private volatile bool isPaused;
        private DeckMetadata deck1Metadata;
        private DeckMetadata deck2Metadata;
        private string tempWavPath;
        private ExportOptions currentExportOptions;

        public bool IsRecording => isRecording;
        public bool IsPaused => isPaused;
        public AudibilityFsm Tracklist => tracklistFsm;
        public long TracklistVersion => tracklistFsm.StructuralVersion;
        public Midi14BitParser Midi => midiParser;
        public WasapiCaptureEngine Audio => audioEngine;
        public RealtimeTelemetryAnalyzer Telemetry => audioEngine?.Telemetry;

        public double CurrentRecordingSeconds => wavWriter?.DurationSeconds ?? 0.0;
        public long DroppedAudioPackets => ringBuffer.DroppedPackets;

        public double PeakLeftDbfs => audioEngine?.PeakLeftDbfs ?? -60.0;
        public double PeakRightDbfs => audioEngine?.PeakRightDbfs ?? -60.0;
        public float PeakLeft => audioEngine?.PeakLeft ?? 0f;
        public float PeakRight => audioEngine?.PeakRight ?? 0f;

        // ITU-R BS.1770 True Peak (4x oversampled Inter-Sample Peak) & Clipping
        public double TruePeakLeftDbfs => audioEngine?.TruePeakLeftDbfs ?? -60.0;
        public double TruePeakRightDbfs => audioEngine?.TruePeakRightDbfs ?? -60.0;
        public float TruePeakLeft => audioEngine?.TruePeakLeft ?? 0f;
        public float TruePeakRight => audioEngine?.TruePeakRight ?? 0f;
        public bool IsClipping => audioEngine?.IsClipping ?? false;

        // Lookahead True-Peak Limiter (prevents clipping before recording)
        public bool LimiterEnabled
        {
            get => audioEngine?.Limiter.Enabled ?? true;
            set { if (audioEngine != null) audioEngine.Limiter.Enabled = value; }
        }
        public double LimiterCeilingDbfs
        {
            get => audioEngine?.Limiter.CeilingDbfs ?? -1.0;
            set { if (audioEngine != null) audioEngine.Limiter.CeilingDbfs = value; }
        }
        public double LimiterGainReductionDb => audioEngine?.Limiter.GainReductionDb ?? 0.0;
        public bool IsLimiting => audioEngine?.Limiter.IsLimiting ?? false;

        private readonly WaveformHistoryBuffer waveformHistory = new WaveformHistoryBuffer();
        public WaveformHistoryBuffer WaveformHistory => waveformHistory;
        public double Channel1Fader => deck1Metadata?.ChannelFader ?? midiParser.Channel1Normalized;
        public double Channel2Fader => deck2Metadata?.ChannelFader ?? midiParser.Channel2Normalized;
        public double Crossfader => deck1Metadata?.Crossfader ?? midiParser.CrossfaderNormalized;

        public string LastError { get; private set; }

        public event EventHandler<SessionCompletedEventArgs> SessionCompleted;
        public event Action<string> OnSessionError;

        public RecordingSession()
        {
            audioEngine = new WasapiCaptureEngine(ringBuffer);
            audioEngine.WaveformHistory = waveformHistory;
            audioEngine.SetPacketSignal(packetAvailableEvent);
            audioEngine.OnError += err => { LastError = err; };
            midiEngine = new Flx4MidiEngine(midiParser);
            midiEngine.OnError += err => { LastError = err; };
            try
            {
                midiEngine.Start();
            }
            catch { }
        }

        public bool StartMonitoring(string audioEndpoint, bool isCaptureFlow = false)
        {
            if (!midiEngine.IsListening)
            {
                try { midiEngine.Start(); } catch { }
            }
            if (audioEngine == null) return false;
            if (audioEngine.IsRunning) return true;
            try
            {
                audioEngine.CaptureToRingBuffer = false;
                audioEngine.PauseWaveform = false;
                audioEngine.Start(audioEndpoint, isCaptureFlow);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void StopMonitoring()
        {
            if (!isRecording)
            {
                audioEngine.Stop();
            }
        }

        public bool Start(string audioEndpoint, string outputDirectory, string sessionName, ExportOptions exportOptions,
            bool isCaptureFlow = false)
        {
            if (isRecording) return false;

            if (!DiskSpaceMonitor.HasSufficientSpace(outputDirectory, 2.0))
            {
                LastError = "Insufficient disk space (< 2.0 GiB available).";
                OnSessionError?.Invoke(LastError);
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
                audioEngine.Stop();
                ringBuffer.Reset();
                waveformHistory.Clear();
                audioEngine.Telemetry.ResetIntegrated();
                audioEngine.CaptureToRingBuffer = true;
                audioEngine.PauseWaveform = false;
                audioEngine.Start(audioEndpoint, isCaptureFlow);
                for (int waited = 0; audioEngine.StreamInfo == null && audioEngine.IsRunning && waited < 1000; waited += 20)
                {
                    Thread.Sleep(20);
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
                lock (tracklistLock)
                {
                    tracklistFsm.ResetRecording();
                    AdvanceTracklist(0.0);
                }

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
                LastError = $"Session start failed: {ex.Message}";
                OnSessionError?.Invoke(LastError);
                return false;
            }
        }

        public void Pause()
        {
            if (isRecording && !isPaused)
            {
                isPaused = true;
                if (audioEngine != null) audioEngine.PauseWaveform = true;
            }
        }

        public void Resume()
        {
            if (isRecording && isPaused)
            {
                isPaused = false;
                if (audioEngine != null) audioEngine.PauseWaveform = false;
            }
        }

        public void Stop()
        {
            var result = FinishRecording();
            if (result != null)
            {
                SessionCompleted?.Invoke(this, result);
            }
        }

        // The GUI reads the result on its dispatcher thread.
        public Task<SessionCompletedEventArgs> StopAsync() => Task.Run(FinishRecording);

        public TrackEntry[] GetConfirmedTracks()
        {
            lock (tracklistLock)
            {
                var entries = tracklistFsm.ConfirmedTracks;
                var snapshot = new TrackEntry[entries.Count];
                for (int i = 0; i < entries.Count; i++)
                {
                    snapshot[i] = entries[i].Copy();
                }
                return snapshot;
            }
        }

        public void UpdateRekordboxDecks(DeckMetadata[] decks)
        {
            lock (tracklistLock)
            {
                deck1Metadata = decks?[0];
                deck2Metadata = decks?[1];
                double time = CurrentRecordingSeconds;
                tracklistFsm.SetDeckMetadata(1, deck1Metadata?.Title, deck1Metadata?.Artist,
                    deck1Metadata?.IsPlaying ?? false, time);
                tracklistFsm.SetDeckMetadata(2, deck2Metadata?.Title, deck2Metadata?.Artist,
                    deck2Metadata?.IsPlaying ?? false, time);
            }
        }

        private void AdvanceTracklist(double currentTime)
        {
            tracklistFsm.UpdateFaders(Channel1Fader, Channel2Fader, Crossfader, currentTime);
        }

        public string TempWavPath => tempWavPath;
        public ExportOptions CurrentExportOptions => currentExportOptions;

        public RecordingFinalizedEventArgs FinalizeRecording()
        {
            if (!isRecording) return new RecordingFinalizedEventArgs("Keine Aufnahme aktiv.");
            audioEngine.Stop();
            audioEngine.CaptureToRingBuffer = false;
            audioEngine.PauseWaveform = false;
            isRecording = false;
            packetAvailableEvent.Set();

            if (diskWriterThread != null && diskWriterThread.IsAlive)
            {
                diskWriterThread.Join();
            }
            diskWriterThread = null;

            isPaused = false;
            double duration = CurrentRecordingSeconds;
            if (wavWriter != null)
            {
                wavWriter.Close();
                wavWriter = null;
            }

            // Ensure source WAV header is consistent
            if (File.Exists(tempWavPath))
            {
                var repair = WavRecovery.Repair(tempWavPath);
                if (repair.Succeeded && repair.RecoveredDurationSeconds > 0)
                {
                    duration = repair.RecoveredDurationSeconds;
                }
            }

            // Close pending tracks in FSM
            lock (tracklistLock)
            {
                tracklistFsm.StopAll(duration);
            }

            var tracks = GetConfirmedTracks();
            if (currentExportOptions != null)
            {
                currentExportOptions.Tracklist = tracks;
            }

            return new RecordingFinalizedEventArgs(tempWavPath, duration, tracks);
        }

        public ExportReport ExportRecording(ExportOptions options)
        {
            var opts = options ?? currentExportOptions ?? new ExportOptions();
            if (opts.Tracklist == null || opts.Tracklist.Count == 0)
            {
                opts.Tracklist = GetConfirmedTracks();
            }
            return ExportPipeline.Execute(tempWavPath, opts);
        }

        public Task<SessionCompletedEventArgs> ExportRecordingAsync(ExportOptions options)
        {
            return Task.Run(() =>
            {
                var opts = options ?? currentExportOptions ?? new ExportOptions();
                var report = ExportRecording(opts);
                return new SessionCompletedEventArgs(report, opts.Tracklist?.Count ?? 0, opts);
            });
        }

        private SessionCompletedEventArgs FinishRecording()
        {
            var finalized = FinalizeRecording();
            if (finalized == null || !finalized.Succeeded)
            {
                return new SessionCompletedEventArgs(finalized?.ErrorMessage ?? "Aufnahme-Abschluss fehlgeschlagen.");
            }

            var opts = currentExportOptions ?? new ExportOptions();
            var report = ExportRecording(opts);
            return new SessionCompletedEventArgs(report, finalized.ConfirmedTracks.Count, opts);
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
                    audioEngine?.RecyclePacketBuffer(packet.Data);
                }
                else
                {
                    packetAvailableEvent.WaitOne(150);
                }

                // Advance FSM with current recording audio time
                if (isRecording && !isPaused)
                {
                    lock (tracklistLock)
                    {
                        AdvanceTracklist(CurrentRecordingSeconds);
                    }
                }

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
            packetAvailableEvent.Dispose();
        }
    }
}
