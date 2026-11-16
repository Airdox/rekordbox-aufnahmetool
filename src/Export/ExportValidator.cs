using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace DjStudio.Core.Export
{
    public sealed class ValidationReport
    {
        public bool IsValid { get; set; }
        public string ContainerFormat { get; set; }
        public string Codec { get; set; }
        public uint SampleRate { get; set; }
        public ushort Channels { get; set; }
        public double DurationSeconds { get; set; }
        public string ErrorMessage { get; set; }
    }

    public static class ExportValidator
    {
        public static ValidationReport Validate(string filePath, string expectedFormat, double expectedDuration, uint expectedSampleRate = 0)
        {
            var report = new ValidationReport();

            if (!File.Exists(filePath))
            {
                report.ErrorMessage = $"File not found: {filePath}";
                return report;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "ffprobe",
                    Arguments = $"-v error -show_format -show_streams -of json \"{filePath}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(psi))
                {
                    string json = process.StandardOutput.ReadToEnd();
                    string stderr = process.StandardError.ReadToEnd();
                    process.WaitForExit(10000);

                    if (process.ExitCode != 0)
                    {
                        report.ErrorMessage = $"ffprobe exited with code {process.ExitCode}: {stderr}";
                        return report;
                    }

                    using (var doc = JsonDocument.Parse(json))
                    {
                        var root = doc.RootElement;
                        var formatElem = root.GetProperty("format");
                        string container = formatElem.GetProperty("format_name").GetString();
                        double duration = double.Parse(formatElem.GetProperty("duration").GetString(), CultureInfo.InvariantCulture);

                        var streams = root.GetProperty("streams");
                        if (streams.GetArrayLength() != 1)
                        {
                            report.ErrorMessage = $"Expected 1 audio stream, found {streams.GetArrayLength()}";
                            return report;
                        }

                        var stream = streams[0];
                        string codec = stream.GetProperty("codec_name").GetString();
                        uint rate = uint.Parse(stream.GetProperty("sample_rate").GetString(), CultureInfo.InvariantCulture);
                        ushort channels = (ushort)stream.GetProperty("channels").GetInt32();

                        report.ContainerFormat = container;
                        report.Codec = codec;
                        report.SampleRate = rate;
                        report.Channels = channels;
                        report.DurationSeconds = duration;

                        // Check container / codec matches expected format
                        if (!string.IsNullOrWhiteSpace(expectedFormat))
                        {
                            string fmt = expectedFormat.ToLowerInvariant().TrimStart('.');
                            bool match = false;
                            if (fmt == "mp3" && (container.Contains("mp3") || codec.Contains("mp3"))) match = true;
                            else if (fmt == "flac" && (container.Contains("flac") || codec.Contains("flac"))) match = true;
                            else if (fmt == "wav" && (container.Contains("wav") || codec.Contains("pcm"))) match = true;
                            else if (container.Contains(fmt) || codec.Contains(fmt)) match = true;

                            if (!match)
                            {
                                report.ErrorMessage = $"Format mismatch: expected {expectedFormat}, actual container '{container}', codec '{codec}'";
                                return report;
                            }
                        }

                        // Check duration tolerance (capped at max 0.75s to allow LAME MP3 frame/encoder padding
                        // without permitting truncated/aborted multi-minute exports to pass)
                        double maxTolerance = (expectedDuration > 0)
                            ? Math.Min(0.75, Math.Max(0.25, expectedDuration * 0.0005))
                            : 1.0;
                        if (expectedDuration > 0 && Math.Abs(duration - expectedDuration) > maxTolerance)
                        {
                            report.ErrorMessage = $"Duration mismatch: expected ~{expectedDuration:F2}s, actual {duration:F2}s (tolerance ±{maxTolerance:F2}s exceeded)";
                            return report;
                        }

                        if (expectedSampleRate > 0 && rate != expectedSampleRate)
                        {
                            report.ErrorMessage = $"Sample rate mismatch: expected {expectedSampleRate}, actual {rate}";
                            return report;
                        }

                        report.IsValid = true;
                        return report;
                    }
                }
            }
            catch (Exception ex)
            {
                report.ErrorMessage = $"Validation exception: {ex.Message}";
                return report;
            }
        }
    }
}
