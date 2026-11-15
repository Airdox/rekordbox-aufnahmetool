using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Flx4MidiProbe
{
    public sealed class MidiDevice
    {
        public uint Index { get; set; }
        public string Name { get; set; }
        public ushort ManufacturerId { get; set; }
        public ushort ProductId { get; set; }
        public uint DriverVersion { get; set; }
    }

    public sealed class MidiMessage
    {
        public long QpcArrivalTicks { get; set; }
        public uint WinMmMillisecondsSinceStart { get; set; }
        public string StatusHex { get; set; }
        public int Data1 { get; set; }
        public int Data2 { get; set; }
        public string Fader { get; set; }
        public string Part { get; set; }
        public int? Value14 { get; set; }
    }

    public sealed class WinMmInput
    {
        private const uint CallbackFunction = 0x30000;
        private const uint MimData = 0x3C3;
        private const uint MimError = 0x3C5;
        private const int QueueLimit = 4096;

        private readonly MidiInCallback callback;
        private readonly ConcurrentQueue<RawMessage> queue = new ConcurrentQueue<RawMessage>();
        private readonly int?[] pendingMsb = new int?[3];
        private IntPtr handle;
        private int queueCount;
        private int droppedMessages;
        private int malformedMessages;

        public int DroppedMessages => droppedMessages;
        public int MalformedMessages => malformedMessages;

        private WinMmInput()
        {
            callback = OnMessage;
        }

        public static MidiDevice[] Enumerate()
        {
            var devices = new List<MidiDevice>();
            uint count = midiInGetNumDevs();
            for (uint index = 0; index < count; index++)
            {
                devices.Add(GetDevice(index));
            }
            return devices.ToArray();
        }

        public static WinMmInput Open(uint index, string expectedName)
        {
            MidiDevice device = GetDevice(index);
            if (!string.Equals(device.Name, expectedName, StringComparison.Ordinal)
                || device.Name.IndexOf("FLX4", StringComparison.OrdinalIgnoreCase) == -1)
            {
                throw new InvalidOperationException("Der gewählte WinMM-Eingang hat sich geändert.");
            }

            var input = new WinMmInput();
            Check(midiInOpen(out input.handle, index, input.callback, UIntPtr.Zero, CallbackFunction), "midiInOpen");
            return input;
        }

        public void Start() => Check(midiInStart(handle), "midiInStart");

        public uint Stop() => midiInStop(handle);

        public uint Close()
        {
            uint result = midiInClose(handle);
            GC.KeepAlive(callback);
            return result;
        }

        public MidiMessage[] Drain()
        {
            var messages = new List<MidiMessage>();
            while (queue.TryDequeue(out RawMessage raw))
            {
                Interlocked.Decrement(ref queueCount);
                int status = (int) (raw.Packed & 0xff);
                var message = new MidiMessage
                {
                    QpcArrivalTicks = raw.Qpc,
                    WinMmMillisecondsSinceStart = raw.WinMmMilliseconds,
                    StatusHex = status.ToString("X2"),
                    Data1 = (int) ((raw.Packed >> 8) & 0xff),
                    Data2 = (int) ((raw.Packed >> 16) & 0xff)
                };
                AnnotateFader(status, message);
                messages.Add(message);
            }
            return messages.ToArray();
        }

        private void AnnotateFader(int status, MidiMessage message)
        {
            // DDJ-FLX4 List of MIDI messages, mixer controls 3-7 and 3-8.
            int fader;
            int msbController;
            if (status == 0xb0 || status == 0xb1)
            {
                fader = status - 0xb0;
                msbController = 0x13;
            }
            else if (status == 0xb6)
            {
                fader = 2;
                msbController = 0x1f;
            }
            else
            {
                return;
            }

            if ((message.Data1 != msbController && message.Data1 != msbController + 0x20) || message.Data2 > 0x7f)
            {
                return;
            }

            message.Fader = fader == 2 ? "crossfader" : "channel" + (fader + 1);
            if (message.Data1 == msbController)
            {
                message.Part = "MSB";
                pendingMsb[fader] = message.Data2;
            }
            else
            {
                message.Part = "LSB";
                if (pendingMsb[fader].HasValue)
                {
                    message.Value14 = (pendingMsb[fader].Value << 7) | message.Data2;
                    pendingMsb[fader] = null;
                }
            }
        }

        private void OnMessage(IntPtr device, uint message, UIntPtr instance, UIntPtr param1, UIntPtr param2)
        {
            if (message == MimError)
            {
                Interlocked.Increment(ref malformedMessages);
            }
            if (message != MimData)
            {
                return;
            }
            if (Interlocked.Increment(ref queueCount) > QueueLimit)
            {
                Interlocked.Decrement(ref queueCount);
                Interlocked.Increment(ref droppedMessages);
                return;
            }
            queue.Enqueue(new RawMessage
            {
                Qpc = Stopwatch.GetTimestamp(),
                Packed = (uint) param1.ToUInt64(),
                WinMmMilliseconds = (uint) param2.ToUInt64()
            });
        }

        private static MidiDevice GetDevice(uint index)
        {
            Check(midiInGetDevCaps(new UIntPtr(index), out MidiInCaps caps, (uint) Marshal.SizeOf<MidiInCaps>()),
                "midiInGetDevCapsW");
            return new MidiDevice
            {
                Index = index,
                Name = caps.Name,
                ManufacturerId = caps.ManufacturerId,
                ProductId = caps.ProductId,
                DriverVersion = caps.DriverVersion
            };
        }

        private static void Check(uint result, string operation)
        {
            if (result != 0)
            {
                var detail = new StringBuilder(256);
                midiInGetErrorText(result, detail, (uint) detail.Capacity);
                throw new InvalidOperationException($"{operation}: MMRESULT {result} {detail}");
            }
        }

        private struct RawMessage
        {
            public long Qpc;
            public uint Packed;
            public uint WinMmMilliseconds;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MidiInCaps
        {
            public ushort ManufacturerId;
            public ushort ProductId;
            public uint DriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string Name;
            public uint Support;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void MidiInCallback(IntPtr device, uint message, UIntPtr instance, UIntPtr param1, UIntPtr param2);

        [DllImport("winmm.dll")]
        private static extern uint midiInGetNumDevs();

        [DllImport("winmm.dll", EntryPoint = "midiInGetDevCapsW", CharSet = CharSet.Unicode)]
        private static extern uint midiInGetDevCaps(UIntPtr index, out MidiInCaps caps, uint size);

        [DllImport("winmm.dll")]
        private static extern uint midiInOpen(out IntPtr handle, uint index, MidiInCallback callback, UIntPtr instance,
            uint flags);

        [DllImport("winmm.dll")]
        private static extern uint midiInStart(IntPtr handle);

        [DllImport("winmm.dll")]
        private static extern uint midiInStop(IntPtr handle);

        [DllImport("winmm.dll")]
        private static extern uint midiInClose(IntPtr handle);

        [DllImport("winmm.dll", EntryPoint = "midiInGetErrorTextW", CharSet = CharSet.Unicode)]
        private static extern uint midiInGetErrorText(uint error, StringBuilder detail, uint length);
    }
}
