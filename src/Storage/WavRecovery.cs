using System;
using System.IO;
using System.Text;

namespace DjStudio.Core.Storage
{
    public sealed class RecoveryResult
    {
        public bool Succeeded { get; set; }
        public bool HeaderWasRepaired { get; set; }
        public long RecoveredFrames { get; set; }
        public int DiscardedIncompleteBytes { get; set; }
        public double RecoveredDurationSeconds { get; set; }
        public string ErrorMessage { get; set; }
    }

    public static class WavRecovery
    {
        public static RecoveryResult Repair(string inputPath, string outputPath = null)
        {
            var result = new RecoveryResult();
            if (!File.Exists(inputPath))
            {
                result.ErrorMessage = $"Input file does not exist: {inputPath}";
                return result;
            }

            string targetPath = outputPath ?? inputPath;
            bool inPlace = string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase);

            try
            {
                using (var stream = new FileStream(inputPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                using (var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true))
                {
                    if (stream.Length < 44)
                    {
                        result.ErrorMessage = "File too small to contain valid WAV header.";
                        return result;
                    }

                    // Check RIFF and WAVE
                    string riff = Encoding.ASCII.GetString(reader.ReadBytes(4));
                    uint reportedRiffSize = reader.ReadUInt32();
                    string wave = Encoding.ASCII.GetString(reader.ReadBytes(4));

                    if (riff != "RIFF" || wave != "WAVE")
                    {
                        result.ErrorMessage = "Not a valid RIFF/WAVE file.";
                        return result;
                    }

                    // Find fmt chunk
                    ushort channels = 0;
                    uint sampleRate = 0;
                    ushort blockAlign = 0;
                    ushort bitsPerSample = 0;
                    long dataChunkHeaderPos = -1;
                    uint reportedDataSize = 0;

                    while (stream.Position + 8 <= stream.Length)
                    {
                        string chunkId = Encoding.ASCII.GetString(reader.ReadBytes(4));
                        uint chunkSize = reader.ReadUInt32();

                        if (chunkId == "fmt ")
                        {
                            long fmtStart = stream.Position;
                            ushort formatTag = reader.ReadUInt16();
                            channels = reader.ReadUInt16();
                            sampleRate = reader.ReadUInt32();
                            uint byteRate = reader.ReadUInt32();
                            blockAlign = reader.ReadUInt16();
                            bitsPerSample = reader.ReadUInt16();
                            stream.Seek(fmtStart + chunkSize, SeekOrigin.Begin);
                        }
                        else if (chunkId == "data")
                        {
                            dataChunkHeaderPos = stream.Position - 8;
                            reportedDataSize = chunkSize;
                            break;
                        }
                        else
                        {
                            stream.Seek(chunkSize, SeekOrigin.Current);
                        }
                    }

                    if (dataChunkHeaderPos < 0 || blockAlign == 0)
                    {
                        result.ErrorMessage = "Could not find valid 'fmt ' or 'data' chunk.";
                        return result;
                    }

                    long dataStartPos = dataChunkHeaderPos + 8;
                    long rawDataBytes = stream.Length - dataStartPos;
                    int incompleteBytes = (int)(rawDataBytes % blockAlign);
                    long validDataBytes = rawDataBytes - incompleteBytes;
                    long validFrames = validDataBytes / blockAlign;

                    bool needsHeaderRepair = (reportedDataSize != validDataBytes) || (reportedRiffSize != validDataBytes + dataStartPos - 8) || (incompleteBytes > 0);

                    if (needsHeaderRepair)
                    {
                        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
                        {
                            // Fix RIFF size
                            stream.Seek(4, SeekOrigin.Begin);
                            writer.Write((uint)Math.Min((long)uint.MaxValue, validDataBytes + dataStartPos - 8));

                            // Fix data size
                            stream.Seek(dataChunkHeaderPos + 4, SeekOrigin.Begin);
                            writer.Write((uint)Math.Min((long)uint.MaxValue, validDataBytes));

                            // Truncate incomplete bytes if present
                            if (incompleteBytes > 0)
                            {
                                stream.SetLength(dataStartPos + validDataBytes);
                            }

                            stream.Flush();
                        }
                        result.HeaderWasRepaired = true;
                    }

                    result.Succeeded = true;
                    result.RecoveredFrames = validFrames;
                    result.DiscardedIncompleteBytes = incompleteBytes;
                    result.RecoveredDurationSeconds = sampleRate == 0 ? 0 : (double)validFrames / sampleRate;
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
                return result;
            }
        }
    }
}
