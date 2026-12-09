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

                        // Codec-specific duration and padding validation
                        // Physical facts:
                        // 1. Lossless formats (WAV, FLAC) must be sample-exact: duration must match within 10 ms (container tag rounding).
                        // 2. MP3 encoding (LAME) uses 1152 samples/frame (24.0ms @ 48kHz, 26.1ms @ 44.1kHz).
                        //    LAME introduces encoder delay (576 samples) and trailing flush padding (up to 1152 samples).
                        //    Encoding can NEVER legitimately shorten audio: any shortening > 50 ms indicates truncation/data loss!
                        //    Allowed elongation due to LAME padding is capped at +120 ms (max ~4-5 MP3 frames).
                        if (expectedDuration > 0)
                        {
                            string fmt = (expectedFormat ?? "").ToLowerInvariant().TrimStart('.');
                            if (fmt == "wav" || fmt == "flac")
                            {
                                double losslessTolerance = 0.01; // 10 ms
                                if (Math.Abs(duration - expectedDuration) > losslessTolerance)
                                {
                                    report.ErrorMessage = $"Duration mismatch for lossless format '{fmt}': expected {expectedDuration:F3}s, actual {duration:F3}s (tolerance ±{losslessTolerance:F3}s exceeded)";
                                    return report;
                                }
                            }
                            else if (fmt == "mp3")
                            {
                                // Strict asymmetric bounds for MP3:
                                // Shortening is strictly forbidden (max 50ms for container timestamp rounding)
                                double maxUnderDuration = 0.05; // 50 ms
                                double maxOverDuration = 0.12;  // 120 ms LAME padding ceiling
                                if (duration < expectedDuration - maxUnderDuration)
                                {
                                    report.ErrorMessage = $"MP3 duration truncated: expected ~{expectedDuration:F3}s, actual {duration:F3}s (shortening of {(expectedDuration - duration):F3}s exceeds allowed 0.05s). Audio data was lost!";
                                    return report;
                                }
                                if (duration > expectedDuration + maxOverDuration)
                                {
                                    report.ErrorMessage = $"MP3 duration exceeds allowed LAME padding: expected ~{expectedDuration:F3}s, actual {duration:F3}s (excess of {(duration - expectedDuration):F3}s exceeds allowed 0.12s)";
                                    return report;
                                }
                            }
                            else
                            {
                                // Generic fallback: max 50ms shortening, max 200ms elongation
                                if (duration < expectedDuration - 0.05 || duration > expectedDuration + 0.20)
                                {
                                    report.ErrorMessage = $"Duration mismatch for '{fmt}': expected ~{expectedDuration:F3}s, actual {duration:F3}s";
                                    return report;
                                }
                            }
                        }

                        if (expectedSampleRate > 0 && rate != expectedSampleRate)
                        {
                            report.ErrorMessage = $"Sample rate mismatch: expected {expectedSampleRate}, actual {rate}";
                            return report;
                        }

                        // Stream decode integrity verification: decode bitstream with ffmpeg to null muxer
                        // This guarantees that all frames and samples are completely decodable without bitstream corruption or premature EOF.
                        string decodeError = VerifyStreamIntegrity(filePath);
                        if (!string.IsNullOrEmpty(decodeError))
                        {
                            report.ErrorMessage = $"Stream decode check failed: {decodeError}";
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

        private static string VerifyStreamIntegrity(string filePath)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = $"-v error -xerror -i \"{filePath}\" -f null -",
                    UseShellExecute = false,
                    RedirectStandardOutput = false,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(psi))
                {
                    string stderr = process.StandardError.ReadToEnd();
                    process.WaitForExit(30000);
                    if (process.ExitCode != 0)
                    {
                        return string.IsNullOrWhiteSpace(stderr) ? $"ffmpeg returned exit code {process.ExitCode}" : stderr.Trim();
                    }
                    return null;
                }
            }
            catch (Exception ex)
            {
                return $"Integrity check exception: {ex.Message}";
            }
        }
    }
}
