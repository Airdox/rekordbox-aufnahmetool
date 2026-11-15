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
        public static ValidationReport Validate(string filePath, string expectedFormat, double expectedDuration, uint expectedSampleRate = 48000)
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

                        // Check duration tolerance (0.2s)
                        if (expectedDuration > 0 && Math.Abs(duration - expectedDuration) > 0.25)
                        {
                            report.ErrorMessage = $"Duration mismatch: expected ~{expectedDuration:F2}s, actual {duration:F2}s";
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
