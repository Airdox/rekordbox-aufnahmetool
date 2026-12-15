using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using DjStudio.Core.Common;

namespace DjStudio.Core.Audio
{
    public sealed class AudioDeviceInfo
    {
        public string Flow { get; set; }
        public string Name { get; set; }
        public string Id { get; set; }
        public bool IsDefault { get; set; }

        public override string ToString() => $"[{Flow}] {Name} {(IsDefault ? "(Default)" : "")}".Trim();
    }

    public sealed class AudioStreamInfo
    {
        public uint SampleRate { get; internal set; }
        public ushort Channels { get; internal set; }
        public ushort BitsPerSample { get; internal set; }
        public ushort ValidBitsPerSample { get; internal set; }
        public ushort BlockAlign { get; internal set; }
        public uint ChannelMask { get; internal set; }
        public Guid SubFormat { get; internal set; }
        public byte[] RawWaveFormat { get; internal set; }
    }

    public sealed class WasapiCaptureEngine : IDisposable
    {
        private const uint CLSCTX_ALL = 23;
        private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        private const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
        private const uint DEVICE_STATE_ACTIVE = 1;

        private readonly AudioRingBuffer ringBuffer;
        private Thread workerThread;
        private volatile bool isRunning;
        private AutoResetEvent stopEvent;

        public AudioRingBuffer RingBuffer => ringBuffer;
        private volatile AudioStreamInfo streamInfo;
        public AudioStreamInfo StreamInfo => streamInfo;
        public bool IsRunning => isRunning;

        private readonly AudioTruePeakMeter truePeakMeter = new AudioTruePeakMeter();
        public AudioTruePeakMeter Meter => truePeakMeter;

        private readonly AudioLimiter limiter = new AudioLimiter(-1.0);
        public AudioLimiter Limiter => limiter;

        private readonly RealtimeTelemetryAnalyzer telemetry = new RealtimeTelemetryAnalyzer();
        public RealtimeTelemetryAnalyzer Telemetry => telemetry;

        private readonly WaveformAudioSampler waveformSampler = new WaveformAudioSampler();
        private readonly ConcurrentQueue<byte[]> packetPool = new ConcurrentQueue<byte[]>();
        private int packetPoolBytes;
        private int packetPoolCount;
        private byte[] monitorScratchBuffer = Array.Empty<byte>();
        private float[] dspLeft = Array.Empty<float>();
        private float[] dspRight = Array.Empty<float>();
        private AutoResetEvent packetEnqueuedSignal;

        public WaveformHistoryBuffer WaveformHistory { get; set; }
        public bool CaptureToRingBuffer { get; set; } = true;
        public bool PauseWaveform { get; set; } = false;
        public int MaxMonitoringWaveformSlices { get; set; } = 18000;

        public void SetPacketSignal(AutoResetEvent signal)
        {
            packetEnqueuedSignal = signal;
        }

        // Sample Peak (linear & dBFS-SP)
        public float PeakLeft => truePeakMeter.SamplePeakL;
        public float PeakRight => truePeakMeter.SamplePeakR;
        public double PeakLeftDbfs => truePeakMeter.SamplePeakLeftDbfs;
        public double PeakRightDbfs => truePeakMeter.SamplePeakRightDbfs;

        // ITU-R BS.1770 True Peak (4x oversampled Inter-Sample Peak, linear & dBFS-TP)
        public float TruePeakLeft => truePeakMeter.TruePeakL;
        public float TruePeakRight => truePeakMeter.TruePeakR;
        public double TruePeakLeftDbfs => truePeakMeter.TruePeakLeftDbfs;
        public double TruePeakRightDbfs => truePeakMeter.TruePeakRightDbfs;
        public bool IsClipping => truePeakMeter.IsClipping;

        public long TotalFrames { get; private set; }
        public long TotalPackets { get; private set; }
        public long TotalDiscontinuities { get; private set; }
        public long TotalTimestampErrors { get; private set; }
        public string LastError { get; private set; }

        public event Action<string> OnError;
        public event Action OnStarted;
        public event Action OnStopped;

        public WasapiCaptureEngine(AudioRingBuffer ringBuffer)
        {
            this.ringBuffer = ringBuffer ?? throw new ArgumentNullException(nameof(ringBuffer));
        }

        public static List<AudioDeviceInfo> EnumerateEndpoints()
        {
            var list = new List<AudioDeviceInfo>();
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            try
            {
                list.AddRange(EnumerateFlow(enumerator, 0)); // Render
                list.AddRange(EnumerateFlow(enumerator, 1)); // Capture
                return list;
            }
            finally
            {
                Marshal.ReleaseComObject(enumerator);
            }
        }

        public static IDisposable MuteLoopbackOutput(AudioDeviceInfo endpoint)
        {
            if (endpoint == null || endpoint.Flow != "Render")
                throw new ArgumentException("Wähle einen Wiedergabe-Endpunkt für die Stummschaltung.", nameof(endpoint));

            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice device = null;
            IAudioEndpointVolume volume = null;
            try
            {
                Marshal.ThrowExceptionForHR(enumerator.GetDevice(endpoint.Id, out device));
                var iid = typeof(IAudioEndpointVolume).GUID;
                Marshal.ThrowExceptionForHR(device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object instance));
                volume = (IAudioEndpointVolume)instance;
                Marshal.ThrowExceptionForHR(volume.GetMute(out bool muted));
                if (!muted) Marshal.ThrowExceptionForHR(volume.SetMute(true, IntPtr.Zero));
                var lease = new MutedOutput(volume, restore: !muted);
                volume = null;
                return lease;
            }
            finally
            {
                if (volume != null) Marshal.ReleaseComObject(volume);
                if (device != null) Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(enumerator);
            }
        }

        private sealed class MutedOutput : IDisposable
        {
            private IAudioEndpointVolume volume;
            private readonly bool restore;

            public MutedOutput(IAudioEndpointVolume volume, bool restore)
            {
                this.volume = volume;
                this.restore = restore;
            }

            public void Dispose()
            {
                if (volume == null) return;
                try
                {
                    if (restore) Marshal.ThrowExceptionForHR(volume.SetMute(false, IntPtr.Zero));
                }
                finally
                {
                    Marshal.ReleaseComObject(volume);
                    volume = null;
                }
            }
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            void RegisterControlChangeNotify(IntPtr callback);
            void UnregisterControlChangeNotify(IntPtr callback);
            void GetChannelCount(out uint channelCount);
            void SetMasterVolumeLevel(float level, IntPtr context);
            void SetMasterVolumeLevelScalar(float level, IntPtr context);
            void GetMasterVolumeLevel(out float level);
            void GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(uint channel, float level, IntPtr context);
            void SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
            void GetChannelVolumeLevel(uint channel, out float level);
            void GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }

        private static List<AudioDeviceInfo> EnumerateFlow(IMMDeviceEnumerator enumerator, int flow)
        {
            var results = new List<AudioDeviceInfo>();
            IMMDevice defaultDev = null;
            string defaultId = null;
            if (enumerator.GetDefaultAudioEndpoint(flow, 0, out defaultDev) >= 0 && defaultDev != null)
            {
                defaultDev.GetId(out defaultId);
                Marshal.ReleaseComObject(defaultDev);
            }

            IMMDeviceCollection col = null;
            try
            {
                if (enumerator.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out col) >= 0 && col != null)
                {
                    col.GetCount(out uint count);
                    for (uint i = 0; i < count; i++)
                    {
                        IMMDevice dev = null;
                        IPropertyStore store = null;
                        try
                        {
                            col.Item(i, out dev);
                            dev.GetId(out string id);
                            dev.OpenPropertyStore(0, out store);
                            var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
                            store.GetValue(ref key, out PropVariant val);
                            string name = val.Type == 31 ? Marshal.PtrToStringUni(val.Pointer) : id;
                            PropVariantClear(ref val);

                            results.Add(new AudioDeviceInfo
                            {
                                Flow = flow == 0 ? "Render" : "Capture",
                                Name = name,
                                Id = id,
                                IsDefault = (id == defaultId)
                            });
                        }
                        finally
                        {
                            if (store != null) Marshal.ReleaseComObject(store);
                            if (dev != null) Marshal.ReleaseComObject(dev);
                        }
                    }
                }
            }
            finally
            {
                if (col != null) Marshal.ReleaseComObject(col);
            }
            return results;
        }

        public void Start(string endpointNameOrId = null, bool isCaptureFlow = false)
        {
            if (isRunning) throw new InvalidOperationException("Capture engine is already running.");

            Stop();
            streamInfo = null;
            LastError = null;
            stopEvent = new AutoResetEvent(false);
            isRunning = true;
            TotalFrames = 0;
            TotalPackets = 0;
            TotalDiscontinuities = 0;
            TotalTimestampErrors = 0;

            workerThread = new Thread(() => CaptureLoop(endpointNameOrId, isCaptureFlow))
            {
                Name = "WASAPI_Capture_Thread",
                IsBackground = true,
                Priority = ThreadPriority.Highest
            };
            workerThread.Start();
        }

        public void Stop()
        {
            if (workerThread == null) return;

            isRunning = false;
            stopEvent?.Set();
            if (workerThread != null && workerThread.IsAlive)
            {
                workerThread.Join();
            }
            stopEvent?.Dispose();
            stopEvent = null;
            workerThread = null;
            truePeakMeter.Reset();
            limiter.Reset();
            waveformSampler.Reset();
            ClearPacketPool();
            OnStopped?.Invoke();
        }

        private byte[] RentPacketBuffer(int byteCount)
        {
            if (Volatile.Read(ref packetPoolBytes) == byteCount && packetPool.TryDequeue(out byte[] pooled))
            {
                Interlocked.Decrement(ref packetPoolCount);
                if (pooled.Length == byteCount)
                {
                    return pooled;
                }
            }
            return new byte[byteCount];
        }

        internal void RecyclePacketBuffer(byte[] buffer)
        {
            if (buffer == null || buffer.Length == 0 || !isRunning) return;
            if (Volatile.Read(ref packetPoolBytes) != buffer.Length)
            {
                ClearPacketPool();
                Volatile.Write(ref packetPoolBytes, buffer.Length);
            }
            if (Volatile.Read(ref packetPoolCount) < 64)
            {
                Interlocked.Increment(ref packetPoolCount);
                packetPool.Enqueue(buffer);
            }
        }

        private void ClearPacketPool()
        {
            while (packetPool.TryDequeue(out _))
            {
                Interlocked.Decrement(ref packetPoolCount);
            }
            Volatile.Write(ref packetPoolCount, 0);
        }

        private void CaptureLoop(string endpointNameOrId, bool isCaptureFlow)
        {
            uint taskIndex = 0;
            IntPtr avrtHandle = NativeMethods.AvSetMmThreadCharacteristics("Pro Audio", ref taskIndex);

            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IAudioClient client = null;
            IAudioCaptureClient capture = null;
            IntPtr formatPtr = IntPtr.Zero;
            AutoResetEvent packetReadyEvent = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                device = ResolveDevice(enumerator, endpointNameOrId, isCaptureFlow);

                Guid iidAudioClient = typeof(IAudioClient).GUID;
                Marshal.ThrowExceptionForHR(device.Activate(ref iidAudioClient, CLSCTX_ALL, IntPtr.Zero, out object clientObj));
                client = (IAudioClient)clientObj;

                Marshal.ThrowExceptionForHR(client.GetMixFormat(out formatPtr));
                var negotiatedFormat = ReadStreamInfo(formatPtr);

                packetReadyEvent = new AutoResetEvent(false);
                uint flags = AUDCLNT_STREAMFLAGS_EVENTCALLBACK | (isCaptureFlow ? 0 : AUDCLNT_STREAMFLAGS_LOOPBACK);

                // 100ms buffer request (1,000,000 in 100ns units)
                Marshal.ThrowExceptionForHR(client.Initialize(0, flags, 1_000_000, 0, formatPtr, IntPtr.Zero));
                Marshal.ThrowExceptionForHR(client.SetEventHandle(packetReadyEvent.SafeWaitHandle.DangerousGetHandle()));

                Guid iidCaptureClient = typeof(IAudioCaptureClient).GUID;
                Marshal.ThrowExceptionForHR(client.GetService(ref iidCaptureClient, out object captureObj));
                capture = (IAudioCaptureClient)captureObj;

                Marshal.ThrowExceptionForHR(client.Start());
                streamInfo = negotiatedFormat;
                OnStarted?.Invoke();

                var waitHandles = new WaitHandle[] { packetReadyEvent, stopEvent };
                ushort blockAlign = StreamInfo.BlockAlign;

                while (isRunning)
                {
                    int index = WaitHandle.WaitAny(waitHandles, 100);
                    if (index == 1) break; // stopEvent

                    DrainPackets(capture, blockAlign);
                }

                client.Stop();
            }
            catch (Exception ex)
            {
                LastError = ex.ToString();
                OnError?.Invoke($"Capture error: {ex.Message}");
            }
            finally
            {
                if (packetReadyEvent != null) packetReadyEvent.Dispose();
                if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
                if (capture != null) Marshal.ReleaseComObject(capture);
                if (client != null) Marshal.ReleaseComObject(client);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);

                if (avrtHandle != IntPtr.Zero)
                {
                    NativeMethods.AvRevertMmThreadCharacteristics(avrtHandle);
                }
                isRunning = false;
            }
        }

        private void DrainPackets(IAudioCaptureClient capture, ushort blockAlign)
        {
            while (true)
            {
                int hr = capture.GetNextPacketSize(out uint pendingFrames);
                if (hr < 0 || pendingFrames == 0) break;

                hr = capture.GetBuffer(out IntPtr pData, out uint numFrames, out uint flags, out ulong devPos, out ulong qpc);
                if (hr < 0) break;

                int byteCount = checked((int)(numFrames * blockAlign));
                bool enqueue = CaptureToRingBuffer;
                byte[] raw;
                if (enqueue)
                {
                    raw = RentPacketBuffer(byteCount);
                }
                else
                {
                    if (monitorScratchBuffer.Length < byteCount)
                    {
                        monitorScratchBuffer = new byte[byteCount];
                    }
                    raw = monitorScratchBuffer;
                }

                if ((flags & 0x2) != 0) // Silent flag
                {
                    Array.Clear(raw, 0, byteCount);
                }
                else
                {
                    Marshal.Copy(pData, raw, 0, byteCount);
                }

                capture.ReleaseBuffer(numFrames);

                var currentStreamInfo = StreamInfo;
                int frames = AudioSampleCodec.DecodeStereo(raw, (int)numFrames, currentStreamInfo, ref dspLeft, ref dspRight);

                if (frames > 0)
                {
                    // 1. Apply lookahead True-Peak Limiter ONCE on shared float buffers
                    bool limited = limiter.ProcessFloatBlock(dspLeft, dspRight, frames, currentStreamInfo.SampleRate);
                    if (limited && enqueue)
                    {
                        AudioSampleCodec.EncodeStereo(dspLeft, dspRight, frames, currentStreamInfo, raw);
                    }

                    // 2. Measure post-limiter True Peak & Sample Peak
                    truePeakMeter.ProcessFloatBlock(dspLeft, dspRight, frames);

                    // 2b. Feed zero-alloc DSP telemetry (FFT, Vectorscope, ITU-R BS.1770-4 LUFS)
                    telemetry.PushFloatBlock(dspLeft, dspRight, frames, currentStreamInfo.SampleRate);

                    // 3. Feed audio-clock-locked 20ms waveform slices directly from capture thread
                    var wf = WaveformHistory;
                    if (wf != null && !PauseWaveform)
                    {
                        waveformSampler.ProcessFloatBlock(
                            dspLeft, dspRight, frames, currentStreamInfo.SampleRate, wf,
                            truePeakMeter.TruePeakL, truePeakMeter.TruePeakR,
                            truePeakMeter.LastBlockClipped,
                            enqueue ? 0 : MaxMonitoringWaveformSlices,
                            limiter.LastBlockGainReductionDb);
                    }
                }

                if (enqueue)
                {
                    var packet = new AudioPacket(raw, (int)numFrames, (long)qpc, devPos, flags);
                    if (ringBuffer.TryEnqueue(packet))
                    {
                        packetEnqueuedSignal?.Set();
                    }
                    else
                    {
                        RecyclePacketBuffer(raw);
                    }
                    if (packet.IsDiscontinuity) TotalDiscontinuities++;
                }
                else if ((flags & 0x1) != 0)
                {
                    TotalDiscontinuities++;
                }

                TotalFrames += numFrames;
                TotalPackets++;
                if ((flags & 0x4) != 0) TotalTimestampErrors++;
            }
        }



        private static IMMDevice ResolveDevice(IMMDeviceEnumerator enumerator, string nameOrId, bool isCapture)
        {
            int flow = isCapture ? 1 : 0;
            if (string.IsNullOrWhiteSpace(nameOrId))
            {
                Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(flow, 0, out IMMDevice defaultDev));
                return defaultDev;
            }

            if (enumerator.GetDevice(nameOrId, out IMMDevice devById) >= 0 && devById != null)
            {
                return devById;
            }

            var endpoints = EnumerateFlow(enumerator, flow);
            foreach (var ep in endpoints)
            {
                if (ep.Name.IndexOf(nameOrId, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Marshal.ThrowExceptionForHR(enumerator.GetDevice(ep.Id, out IMMDevice matched));
                    return matched;
                }
            }

            throw new ArgumentException($"Der gewählte Audio-Endpunkt ist nicht verfügbar: {nameOrId}");
        }

        private static AudioStreamInfo ReadStreamInfo(IntPtr pFormat)
        {
            ushort tag = (ushort)Marshal.ReadInt16(pFormat, 0);
            ushort channels = (ushort)Marshal.ReadInt16(pFormat, 2);
            uint sampleRate = (uint)Marshal.ReadInt32(pFormat, 4);
            ushort blockAlign = (ushort)Marshal.ReadInt16(pFormat, 12);
            ushort bits = (ushort)Marshal.ReadInt16(pFormat, 14);
            ushort cbSize = (ushort)Marshal.ReadInt16(pFormat, 16);

            ushort validBits = bits;
            uint channelMask = 0;
            Guid subFormat = Guid.Empty;

            if (tag == 0xFFFE && cbSize >= 22) // WAVE_FORMAT_EXTENSIBLE
            {
                validBits = (ushort)Marshal.ReadInt16(pFormat, 18);
                channelMask = (uint)Marshal.ReadInt32(pFormat, 20);
                subFormat = Marshal.PtrToStructure<Guid>(IntPtr.Add(pFormat, 24));
            }

            int totalBytes = 18 + cbSize;
            byte[] rawFormat = new byte[totalBytes];
            Marshal.Copy(pFormat, rawFormat, 0, totalBytes);

            return new AudioStreamInfo
            {
                SampleRate = sampleRate,
                Channels = channels,
                BitsPerSample = bits,
                ValidBitsPerSample = validBits,
                BlockAlign = blockAlign,
                ChannelMask = channelMask,
                SubFormat = subFormat,
                RawWaveFormat = rawFormat
            };
        }

        public void Dispose()
        {
            Stop();
        }

        #region COM Interop Definitions

        [ComImport, Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice endpoint);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0bd7a1be-7a1a-44db-8397-cc5392387b5e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object interfacePointer);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore properties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out uint state);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint iProp, out PropertyKey pkey);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant propvar);
            [PreserveSig] int Commit();
        }

        [ComImport, Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
            [PreserveSig] int GetBufferSize(out uint numBufferFrames);
            [PreserveSig] int GetStreamLatency(out long hnsLatency);
            [PreserveSig] int GetCurrentPadding(out uint numPaddingFrames);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
            [PreserveSig] int GetDevicePeriod(out long hnsDefaultDevicePeriod, out long hnsMinimumDevicePeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr eventHandle);
            [PreserveSig] int GetService(ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object interfacePointer);
        }

        [ComImport, Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr dataPointer, out uint numFramesToRead, out uint flags, out ulong devicePosition, out ulong qpcPosition);
            [PreserveSig] int ReleaseBuffer(uint numFramesRead);
            [PreserveSig] int GetNextPacketSize(out uint numFramesInNextPacket);
        }

        private struct PropertyKey
        {
            public Guid Format;
            public uint Id;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PropVariant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Pointer;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant pvar);

        #endregion
    }
}
