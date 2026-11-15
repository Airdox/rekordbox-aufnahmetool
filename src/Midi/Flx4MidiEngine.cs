using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DjStudio.Core.Midi
{
    public sealed class MidiInputDeviceInfo
    {
        public uint Index { get; set; }
        public string Name { get; set; }
        public ushort ManufacturerId { get; set; }
        public ushort ProductId { get; set; }

        public override string ToString() => $"[{Index}] {Name}";
    }

    public sealed class Flx4MidiEngine : IDisposable
    {
        private const uint CALLBACK_FUNCTION = 0x00030000;
        private const uint MIM_DATA = 0x3C3;
        private const uint MIM_ERROR = 0x3C5;

        private delegate void MidiInProc(IntPtr hMidiIn, uint wMsg, UIntPtr dwInstance, UIntPtr dwParam1, UIntPtr dwParam2);

        private readonly Midi14BitParser parser;
        private readonly MidiInProc callback;
        private IntPtr handle;
        private bool isListening;

        public Midi14BitParser Parser => parser;
        public bool IsListening => isListening;

        public event Action<string> OnError;

        public Flx4MidiEngine() : this(new Midi14BitParser())
        {
        }

        public Flx4MidiEngine(Midi14BitParser parser)
        {
            this.parser = parser ?? new Midi14BitParser();
            this.callback = OnMidiMessage;
        }

        public static List<MidiInputDeviceInfo> EnumerateDevices()
        {
            var list = new List<MidiInputDeviceInfo>();
            uint count = midiInGetNumDevs();
            for (uint i = 0; i < count; i++)
            {
                if (midiInGetDevCaps(new UIntPtr(i), out MIDIINCAPS caps, (uint)Marshal.SizeOf<MIDIINCAPS>()) == 0)
                {
                    list.Add(new MidiInputDeviceInfo
                    {
                        Index = i,
                        Name = caps.szPname,
                        ManufacturerId = caps.wMid,
                        ProductId = caps.wPid
                    });
                }
            }
            return list;
        }

        public bool Start(int deviceIndex = -1)
        {
            if (isListening) return true;

            uint targetIndex = 0;
            if (deviceIndex >= 0)
            {
                targetIndex = (uint)deviceIndex;
            }
            else
            {
                var devices = EnumerateDevices();
                var flx4 = devices.Find(d => d.Name.IndexOf("FLX4", StringComparison.OrdinalIgnoreCase) >= 0);
                if (flx4 != null)
                {
                    targetIndex = flx4.Index;
                }
                else if (devices.Count > 0)
                {
                    targetIndex = devices[0].Index;
                }
                else
                {
                    OnError?.Invoke("No MIDI input devices found.");
                    return false;
                }
            }

            int hr = midiInOpen(out handle, targetIndex, callback, UIntPtr.Zero, CALLBACK_FUNCTION);
            if (hr != 0)
            {
                OnError?.Invoke($"midiInOpen failed with error code: {hr}");
                return false;
            }

            hr = midiInStart(handle);
            if (hr != 0)
            {
                midiInClose(handle);
                handle = IntPtr.Zero;
                OnError?.Invoke($"midiInStart failed with error code: {hr}");
                return false;
            }

            isListening = true;
            return true;
        }

        public void Stop()
        {
            if (!isListening) return;

            isListening = false;
            if (handle != IntPtr.Zero)
            {
                midiInStop(handle);
                midiInClose(handle);
                handle = IntPtr.Zero;
            }
            parser.Reset();
        }

        private void OnMidiMessage(IntPtr hMidiIn, uint wMsg, UIntPtr dwInstance, UIntPtr dwParam1, UIntPtr dwParam2)
        {
            if (wMsg != MIM_DATA) return;

            long qpc = Stopwatch.GetTimestamp();
            uint packed = (uint)dwParam1.ToUInt64();

            uint status = packed & 0xFF;
            uint data1 = (packed >> 8) & 0xFF;
            uint data2 = (packed >> 16) & 0xFF;

            parser.ProcessMessage(status, data1, data2, qpc);
        }

        public void Dispose()
        {
            Stop();
            GC.KeepAlive(callback);
        }

        #region WinMM P/Invoke

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MIDIINCAPS
        {
            public ushort wMid;
            public ushort wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public uint dwSupport;
        }

        [DllImport("winmm.dll")]
        private static extern uint midiInGetNumDevs();

        [DllImport("winmm.dll", CharSet = CharSet.Auto)]
        private static extern uint midiInGetDevCaps(UIntPtr uDeviceID, out MIDIINCAPS caps, uint cbMidiInCaps);

        [DllImport("winmm.dll")]
        private static extern int midiInOpen(out IntPtr lphMidiIn, uint uDeviceID, MidiInProc dwCallback, UIntPtr dwCallbackInstance, uint dwFlags);

        [DllImport("winmm.dll")]
        private static extern int midiInStart(IntPtr hMidiIn);

        [DllImport("winmm.dll")]
        private static extern int midiInStop(IntPtr hMidiIn);

        [DllImport("winmm.dll")]
        private static extern int midiInClose(IntPtr hMidiIn);

        #endregion
    }
}
