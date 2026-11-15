using System;
using System.IO;
using System.Text;
using DjStudio.Core.Audio;
using DjStudio.Core.Common;

namespace DjStudio.Core.Storage
{
    public sealed class ResilientWavWriter : IDisposable
    {
        private readonly string filePath;
        private readonly FileStream stream;
        private readonly BinaryWriter writer;
        private readonly ushort channels;
        private readonly uint sampleRate;
        private readonly ushort bitsPerSample;
        private readonly ushort blockAlign;
        private readonly bool isFloat;
        private readonly long dataChunkPosition;

        private long dataBytesWritten;
        private long framesWritten;
        private long lastCheckpointBytes;
        private bool isClosed;

        public string FilePath => filePath;
        public long FramesWritten => framesWritten;
        public long DataBytesWritten => dataBytesWritten;
        public double DurationSeconds => sampleRate == 0 ? 0.0 : (double)framesWritten / sampleRate;

        public ResilientWavWriter(string filePath, AudioStreamInfo format)
            : this(filePath, format.Channels, format.SampleRate, format.BitsPerSample,
                   format.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"))
        {
        }

        public ResilientWavWriter(string filePath, ushort channels, uint sampleRate, ushort bitsPerSample, bool isFloat)
        {
            this.filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
            this.channels = channels;
            this.sampleRate = sampleRate;
            this.bitsPerSample = bitsPerSample;
            this.isFloat = isFloat;
            this.blockAlign = (ushort)(channels * (bitsPerSample / 8));

            string dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            stream = new FileStream(filePath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
            writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

            // Write initial header with 0 data size
            WriteHeader();
            dataChunkPosition = stream.Position;
        }

        private void WriteHeader()
        {
            stream.Seek(0, SeekOrigin.Begin);

            // RIFF header
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write((uint)0); // Placeholder for RIFF size (file size - 8)
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));

            // fmt chunk
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write((uint)16); // Subchunk1Size for standard PCM
            writer.Write((ushort)(isFloat ? 3 : 1)); // 1 = PCM, 3 = IEEE Float
            writer.Write(channels);
            writer.Write(sampleRate);
            uint byteRate = sampleRate * blockAlign;
            writer.Write(byteRate);
            writer.Write(blockAlign);
            writer.Write(bitsPerSample);

            // data chunk header
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write((uint)0); // Placeholder for data chunk size
        }

        public void WritePacket(AudioPacket packet)
        {
            if (isClosed) throw new ObjectDisposedException(nameof(ResilientWavWriter));
            if (packet == null || packet.Data.Length == 0) return;

            stream.Write(packet.Data, 0, packet.Data.Length);
            dataBytesWritten += packet.Data.Length;
            framesWritten += packet.FrameCount;
        }

        public void WriteBytes(byte[] buffer, int offset, int count)
        {
            if (isClosed) throw new ObjectDisposedException(nameof(ResilientWavWriter));
            if (buffer == null || count <= 0) return;

            stream.Write(buffer, offset, count);
            dataBytesWritten += count;
            framesWritten += count / blockAlign;
        }

        public void Checkpoint()
        {
            if (isClosed || dataBytesWritten == lastCheckpointBytes) return;

            long currentPos = stream.Position;

            // Seek and update RIFF size (Offset 4)
            stream.Seek(4, SeekOrigin.Begin);
            uint riffSize = (uint)Math.Min((long)uint.MaxValue, dataBytesWritten + (dataChunkPosition - 8));
            writer.Write(riffSize);

            // Seek and update data chunk size (Offset dataChunkPosition - 4)
            stream.Seek(dataChunkPosition - 4, SeekOrigin.Begin);
            uint dataSize = (uint)Math.Min((long)uint.MaxValue, dataBytesWritten);
            writer.Write(dataSize);

            // Restore position
            stream.Seek(currentPos, SeekOrigin.Begin);
            stream.Flush();

            NativeMethods.FlushFileBuffers(stream.SafeFileHandle.DangerousGetHandle());
            lastCheckpointBytes = dataBytesWritten;
        }

        public void Close()
        {
            if (isClosed) return;

            try
            {
                Checkpoint();
            }
            finally
            {
                isClosed = true;
                writer.Dispose();
                stream.Dispose();
            }
        }

        public void Dispose()
        {
            Close();
        }
    }
}
