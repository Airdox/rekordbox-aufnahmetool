using System;
using System.Threading;

namespace DjStudio.Core.Audio
{
    public sealed class AudioRingBuffer
    {
        private readonly AudioPacket[] buffer;
        private readonly int mask;
        private long writeIndex;
        private long readIndex;
        private long droppedPackets;
        private long droppedFrames;

        public int Capacity => buffer.Length;
        public long DroppedPackets => Interlocked.Read(ref droppedPackets);
        public long DroppedFrames => Interlocked.Read(ref droppedFrames);

        public int Count
        {
            get
            {
                long write = Volatile.Read(ref writeIndex);
                long read = Volatile.Read(ref readIndex);
                long diff = write - read;
                return (int)Math.Max(0, diff);
            }
        }

        public AudioRingBuffer(int capacityPowerOfTwo = 2048)
        {
            if (capacityPowerOfTwo < 2 || (capacityPowerOfTwo & (capacityPowerOfTwo - 1)) != 0)
            {
                throw new ArgumentException("Capacity must be a power of two.", nameof(capacityPowerOfTwo));
            }

            buffer = new AudioPacket[capacityPowerOfTwo];
            mask = capacityPowerOfTwo - 1;
        }

        public bool TryEnqueue(AudioPacket packet)
        {
            if (packet == null) return false;

            long currentWrite = Volatile.Read(ref writeIndex);
            long currentRead = Volatile.Read(ref readIndex);

            if (currentWrite - currentRead >= Capacity)
            {
                Interlocked.Increment(ref droppedPackets);
                Interlocked.Add(ref droppedFrames, packet.FrameCount);
                return false;
            }

            buffer[currentWrite & mask] = packet;
            Volatile.Write(ref writeIndex, currentWrite + 1);
            return true;
        }

        public bool TryDequeue(out AudioPacket packet)
        {
            long currentRead = Volatile.Read(ref readIndex);
            long currentWrite = Volatile.Read(ref writeIndex);

            if (currentRead >= currentWrite)
            {
                packet = null;
                return false;
            }

            packet = buffer[currentRead & mask];
            buffer[currentRead & mask] = null; // Help GC
            Volatile.Write(ref readIndex, currentRead + 1);
            return true;
        }

        public void Reset()
        {
            Volatile.Write(ref readIndex, 0);
            Volatile.Write(ref writeIndex, 0);
            Interlocked.Exchange(ref droppedPackets, 0);
            Interlocked.Exchange(ref droppedFrames, 0);
            Array.Clear(buffer, 0, buffer.Length);
        }
    }
}
