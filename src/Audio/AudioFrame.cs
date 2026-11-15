using System;

namespace DjStudio.Core.Audio
{
    public sealed class AudioPacket
    {
        public byte[] Data { get; }
        public int FrameCount { get; }
        public long QpcTicks { get; }
        public ulong DevicePosition { get; }
        public uint Flags { get; }

        public bool IsDiscontinuity => (Flags & 0x1) != 0; // AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY
        public bool IsSilence => (Flags & 0x2) != 0;       // AUDCLNT_BUFFERFLAGS_SILENT

        public AudioPacket(byte[] data, int frameCount, long qpcTicks, ulong devicePosition, uint flags)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            FrameCount = frameCount;
            QpcTicks = qpcTicks;
            DevicePosition = devicePosition;
            Flags = flags;
        }
    }
}
