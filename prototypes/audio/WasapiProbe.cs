using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DjStudio
{
    public static class WasapiProbe
    {
        private const uint Active = 1;
        private const uint ClsctxAll = 23;
        private const uint Loopback = 0x00020000;
        private const uint EventCallback = 0x00040000;
        private const uint Silent = 2;
        private const uint Discontinuous = 1;
        private const uint InvalidTimestamp = 4;
        private const uint ConvertPcm = 0x88000000;

        public sealed class Endpoint
        {
            public string Flow { get; internal set; }
            public string Name { get; internal set; }
            public string Id { get; internal set; }
            public bool Default { get; internal set; }
        }

        public sealed class Report
        {
            public string Endpoint { get; internal set; }
            public string Flow { get; internal set; }
            public bool Started { get; internal set; }
            public uint SampleRate { get; internal set; }
            public ushort Channels { get; internal set; }
            public ushort Bits { get; internal set; }
            public ushort ValidBits { get; internal set; }
            public string ChannelMask { get; internal set; }
            public string Format { get; internal set; }
            public long QpcFrequency { get; internal set; }
            public long StartQpcTicks { get; internal set; }
            public long EndQpcTicks { get; internal set; }
            public long Frames { get; internal set; }
            public long Packets { get; internal set; }
            public long SilentFrames { get; internal set; }
            public long Discontinuities { get; internal set; }
            public long TimestampErrors { get; internal set; }
            public double AudioSeconds { get { return (double)Frames / SampleRate; } }
        }

        public static Endpoint[] ListEndpoints()
        {
            var enumerator = (IDeviceEnumerator)new DeviceEnumerator();
            try
            {
                var endpoints = new List<Endpoint>();
                endpoints.AddRange(Enumerate(enumerator, 0));
                endpoints.AddRange(Enumerate(enumerator, 1));
                return endpoints.ToArray();
            }
            finally { Release(enumerator); }
        }

        public static Report CheckWithTestTone(string selector, string path)
        {
            Exception playbackError = null;
            var playback = new Thread(() =>
            {
                try { Thread.Sleep(1200); PlayTestTone(selector, 3); }
                catch (Exception error) { playbackError = error; }
            });
            playback.SetApartmentState(ApartmentState.MTA);
            playback.Start();
            Report report;
            try { report = Record(false, selector, path, 7); }
            finally { playback.Join(); }
            if (playbackError != null) throw new InvalidOperationException("Playback control failed.", playbackError);
            return report;
        }

        public static System.Threading.Tasks.Task PlayTestToneAsync(string selector, int seconds)
        {
            return System.Threading.Tasks.Task.Run(() => PlayTestTone(selector, seconds));
        }

        private static void PlayTestTone(string selector, int seconds)
        {
            const int rate = 48000;
            int frames = rate * seconds;
            var tone = new short[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                double fade = Math.Min(1, (double)Math.Min(i, frames - 1 - i) / 512);
                tone[2 * i] = (short)(1100 * fade * Math.Sin(i * 2 * Math.PI * 347 / rate));
                tone[2 * i + 1] = (short)(1100 * fade * Math.Sin(i * 2 * Math.PI * 997 / rate));
            }

            var enumerator = (IDeviceEnumerator)Activator.CreateInstance(
                Type.GetTypeFromCLSID(typeof(DeviceEnumerator).GUID));
            IDevice device = null;
            IAudioClient client = null;
            IRenderClient render = null;
            IntPtr format = Marshal.AllocHGlobal(18);
            try
            {
                var matches = Array.FindAll(Enumerate(enumerator, 0),
                    endpoint => string.Equals(endpoint.Name, selector, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(endpoint.Id, selector, StringComparison.OrdinalIgnoreCase));
                if (matches.Length != 1) throw new ArgumentException("Select exactly one active render endpoint.");
                Check(enumerator.GetDevice(matches[0].Id, out device), "Get test render device");
                Guid clientId = typeof(IAudioClient).GUID;
                Check(device.Activate(ref clientId, ClsctxAll, IntPtr.Zero, out object instance), "Activate test render client");
                client = (IAudioClient)instance;
                Marshal.WriteInt16(format, 0, 1);
                Marshal.WriteInt16(format, 2, 2);
                Marshal.WriteInt32(format, 4, rate);
                Marshal.WriteInt32(format, 8, rate * 4);
                Marshal.WriteInt16(format, 12, 4);
                Marshal.WriteInt16(format, 14, 16);
                Marshal.WriteInt16(format, 16, 0);
                Check(client.Initialize(0, ConvertPcm, 1_000_000, 0, format, IntPtr.Zero), "Initialize shared control render");
                Check(client.GetBufferSize(out uint capacity), "Get test render capacity");
                Guid renderId = typeof(IRenderClient).GUID;
                Check(client.GetService(ref renderId, out instance), "GetService IAudioRenderClient");
                render = (IRenderClient)instance;
                int sent = WriteTone(render, tone, 0, (int)Math.Min(capacity, frames));
                Check(client.Start(), "Start control playback");
                try
                {
                    var timer = Stopwatch.StartNew();
                    while (timer.Elapsed.TotalSeconds < seconds + 2)
                    {
                        Check(client.GetCurrentPadding(out uint padding), "Read test render padding");
                        if (sent == frames && padding == 0) return;
                        int count = Math.Min(frames - sent, (int)(capacity - padding));
                        if (count > 0) sent += WriteTone(render, tone, sent, count);
                        Thread.Sleep(10);
                    }
                    throw new IOException("Test tone playback did not drain in time.");
                }
                finally { client.Stop(); }
            }
            finally
            {
                Marshal.FreeHGlobal(format);
                Release(render);
                Release(client);
                Release(device);
                Release(enumerator);
            }
        }

        private static int WriteTone(IRenderClient render, short[] tone, int offset, int frames)
        {
            Check(render.GetBuffer((uint)frames, out IntPtr packet), "Get test render buffer");
            Marshal.Copy(tone, 2 * offset, packet, 2 * frames);
            Check(render.ReleaseBuffer((uint)frames, 0), "Release test render buffer");
            return frames;
        }

        public static Report Inspect(bool input, string selector)
        {
            return OpenAndMeasure(input, selector, null, 0);
        }

        public static Report Record(bool input, string selector, string path, int seconds)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("A WAV path is required.");
            return OpenAndMeasure(input, selector, path, seconds);
        }

        private static Report OpenAndMeasure(bool input, string selector, string path, int seconds)
        {
            var enumerator = (IDeviceEnumerator)new DeviceEnumerator();
            IDevice device = null;
            IAudioClient client = null;
            ICaptureClient capture = null;
            IntPtr format = IntPtr.Zero;
            try
            {
                var matches = Array.FindAll(Enumerate(enumerator, input ? 1 : 0),
                    endpoint => string.Equals(endpoint.Name, selector, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(endpoint.Id, selector, StringComparison.OrdinalIgnoreCase));
                if (matches.Length != 1)
                    throw new ArgumentException("Select one active endpoint by exact name or ID. Matches: " + matches.Length);

                Check(enumerator.GetDevice(matches[0].Id, out device), "GetDevice");
                Guid clientId = typeof(IAudioClient).GUID;
                object service;
                Check(device.Activate(ref clientId, ClsctxAll, IntPtr.Zero, out service), "Activate IAudioClient");
                client = (IAudioClient)service;
                Check(client.GetMixFormat(out format), "GetMixFormat");

                var report = new Report {
                    Endpoint = matches[0].Name, Flow = input ? "Capture" : "RenderLoopback",
                    QpcFrequency = Stopwatch.Frequency
                };
                ushort tag = Read16(format, 0);
                ushort blockBytes = Read16(format, 12);
                int formatBytes = tag == 1 ? 16 : 18 + Read16(format, 16);
                report.SampleRate = unchecked((uint)Marshal.ReadInt32(format, 4));
                report.Channels = Read16(format, 2);
                report.Bits = Read16(format, 14);
                report.ValidBits = tag == 0xfffe ? Read16(format, 18) : report.Bits;
                report.ChannelMask = tag == 0xfffe ? "0x" + Marshal.ReadInt32(format, 20).ToString("x") : "unspecified";
                report.Format = tag == 0xfffe
                    ? Marshal.PtrToStructure<Guid>(IntPtr.Add(format, 24)).ToString()
                    : "0x" + tag.ToString("x");
                byte[] waveFormat = new byte[formatBytes];
                Marshal.Copy(format, waveFormat, 0, waveFormat.Length);

                using (var ready = new AutoResetEvent(false))
                {
                    uint flags = EventCallback | (input ? 0 : Loopback);
                    Check(client.Initialize(0, flags, 1_000_000, 0, format, IntPtr.Zero), "Initialize shared stream");
                    Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()), "SetEventHandle");
                    Check(client.GetBufferSize(out uint maxFrames), "GetBufferSize");
                    Guid captureId = typeof(ICaptureClient).GUID;
                    Check(client.GetService(ref captureId, out service), "GetService IAudioCaptureClient");
                    capture = (ICaptureClient)service;
                    if (path == null) return report;

                    var data = new byte[checked((int)(maxFrames * blockBytes))];
                    string logPath = Path.ChangeExtension(path, ".packets.csv");
                    if (File.Exists(path) || File.Exists(logPath)) throw new IOException("An output path already exists.");
                    using (var log = new StreamWriter(new FileStream(logPath, FileMode.CreateNew)))
                    using (var wav = new WaveFile(path, waveFormat, tag != 1))
                    {
                        log.WriteLine("fileFrame,frames,deviceFrame,qpc100ns,receivedQpcTicks,flags");
                        report.StartQpcTicks = Stopwatch.GetTimestamp();
                        Check(client.Start(), "Start");
                        report.Started = true;
                        try
                        {
                            long deadline = report.StartQpcTicks + seconds * Stopwatch.Frequency;
                            while (Stopwatch.GetTimestamp() < deadline)
                            {
                                ready.WaitOne(50);
                                Drain(capture, wav, log, data, blockBytes, report);
                            }
                        }
                        finally
                        {
                            report.EndQpcTicks = Stopwatch.GetTimestamp();
                            client.Stop();
                        }
                    }
                }
                return report;
            }
            finally
            {
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                Release(capture);
                Release(client);
                Release(device);
                Release(enumerator);
            }
        }

        private static void Drain(ICaptureClient capture, WaveFile wav, StreamWriter log,
            byte[] buffer, ushort blockBytes, Report report)
        {
            Check(capture.GetNextPacketSize(out uint pending), "GetNextPacketSize");
            while (pending != 0)
            {
                Check(capture.GetBuffer(out IntPtr pointer, out uint frames, out uint flags,
                    out ulong deviceFrame, out ulong qpc), "GetBuffer");
                long received = Stopwatch.GetTimestamp();
                int bytes = checked((int)(frames * blockBytes));
                try
                {
                    if (bytes > buffer.Length) throw new IOException("Packet exceeded audio buffer size.");
                    if ((flags & Silent) != 0) Array.Clear(buffer, 0, bytes);
                    else Marshal.Copy(pointer, buffer, 0, bytes);
                }
                finally { Check(capture.ReleaseBuffer(frames), "ReleaseBuffer"); }

                wav.Write(buffer, bytes, frames);
                log.WriteLine(FormattableString.Invariant($"{report.Frames},{frames},{deviceFrame},{qpc},{received},{flags}"));
                report.Frames += frames;
                report.Packets++;
                if ((flags & Silent) != 0) report.SilentFrames += frames;
                if ((flags & Discontinuous) != 0) report.Discontinuities++;
                if ((flags & InvalidTimestamp) != 0) report.TimestampErrors++;
                Check(capture.GetNextPacketSize(out pending), "GetNextPacketSize");
            }
        }

        private static Endpoint[] Enumerate(IDeviceEnumerator enumerator, int flow)
        {
            IDevice defaultDevice = null;
            IDeviceCollection collection = null;
            string defaultId = null;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(flow, 0, out defaultDevice) >= 0)
                    Check(defaultDevice.GetId(out defaultId), "Get default endpoint ID");
                Check(enumerator.EnumAudioEndpoints(flow, Active, out collection), "EnumAudioEndpoints");
                Check(collection.GetCount(out uint count), "GetCount");
                var endpoints = new List<Endpoint>();
                for (uint i = 0; i < count; i++)
                {
                    IDevice device = null;
                    IPropertyStore props = null;
                    try
                    {
                        Check(collection.Item(i, out device), "Get endpoint");
                        Check(device.GetId(out string id), "Get endpoint ID");
                        Check(device.OpenPropertyStore(0, out props), "OpenPropertyStore");
                        var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
                        Check(props.GetValue(ref key, out PropVariant value), "Read friendly name");
                        try
                        {
                            string name = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : id;
                            endpoints.Add(new Endpoint { Flow = flow == 0 ? "Render" : "Capture", Name = name,
                                Id = id, Default = id == defaultId });
                        }
                        finally { PropVariantClear(ref value); }
                    }
                    finally { Release(props); Release(device); }
                }
                return endpoints.ToArray();
            }
            finally { Release(collection); Release(defaultDevice); }
        }

        private static ushort Read16(IntPtr address, int offset) => unchecked((ushort)Marshal.ReadInt16(address, offset));
        private static void Release(object value) { if (value != null) Marshal.ReleaseComObject(value); }
        private static void Check(int result, string action)
        {
            if (result < 0) throw new COMException(action + ": 0x" + result.ToString("x8"), result);
        }

        private sealed class WaveFile : IDisposable
        {
            private readonly BinaryWriter writer;
            private readonly long dataSizeOffset;
            private readonly long factOffset;
            private long dataBytes;
            private long writtenFrames;

            public WaveFile(string path, byte[] format, bool includeFact)
            {
                writer = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
                try
                {
                    Tag("RIFF"); writer.Write(0u); Tag("WAVE");
                    Tag("fmt "); writer.Write((uint)format.Length); writer.Write(format);
                    if (format.Length % 2 != 0) writer.Write((byte)0);
                    if (includeFact)
                    {
                        Tag("fact"); writer.Write(4u);
                        factOffset = writer.BaseStream.Position;
                        writer.Write(0u);
                    }
                    Tag("data");
                    dataSizeOffset = writer.BaseStream.Position;
                    writer.Write(0u);
                }
                catch { writer.Dispose(); throw; }
            }

            private void Tag(string tag) => writer.Write(Encoding.ASCII.GetBytes(tag));

            public void Write(byte[] buffer, int count, uint frames)
            {
                if (writer.BaseStream.Position + count + 1 - 8 > uint.MaxValue)
                    throw new IOException("RIFF size limit reached.");
                writer.Write(buffer, 0, count);
                dataBytes += count;
                writtenFrames += frames;
            }

            public void Dispose()
            {
                using (writer)
                {
                    writer.BaseStream.SetLength(dataSizeOffset + 4 + dataBytes);
                    writer.BaseStream.Position = dataSizeOffset + 4 + dataBytes;
                    if (dataBytes % 2 != 0) writer.Write((byte)0);
                    uint riffSize = checked((uint)(writer.BaseStream.Position - 8));
                    writer.BaseStream.Position = 4;
                    writer.Write(riffSize);
                    if (factOffset != 0)
                    {
                        writer.BaseStream.Position = factOffset;
                        writer.Write(checked((uint)writtenFrames));
                    }
                    writer.BaseStream.Position = dataSizeOffset;
                    writer.Write(checked((uint)dataBytes));
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid Format; public uint Id; }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropVariant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Pointer;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        [ComImport, Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
        private class DeviceEnumerator { }

        [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, uint states, out IDeviceCollection collection);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
        }

        [ComImport, Guid("0bd7a1be-7a1a-44db-8397-cc5392387b5e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IDevice device);
        }

        [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevice
        {
            [PreserveSig] int Activate(ref Guid iid, uint clsctx, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
            [PreserveSig] int OpenPropertyStore(uint mode, out IPropertyStore properties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        }

        [ComImport, Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int share, uint flags, long duration, long period, IntPtr format, IntPtr session);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint frames);
            [PreserveSig] int IsFormatSupported(int share, IntPtr format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong qpc);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }

        [ComImport, Guid("f294acfc-3146-4483-a7bf-addca7c260e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IRenderClient
        {
            [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
            [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
        }
    }
}
