using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DjStudio.Core.Export
{
    public sealed class LoudnessMeasurement
    {
        public bool Succeeded { get; set; }
        public double InputIntegratedLufs { get; set; }
        public double InputTruePeakDbtp { get; set; }
        public double InputLra { get; set; }
        public double InputThresholdLufs { get; set; }
        public bool IsSilenceOrBelowThreshold { get; set; }
        public string ErrorMessage { get; set; }
    }

    public sealed class LoudnessPlan
    {
        public bool ShouldApplyFilter { get; set; }
        public double AppliedGainDb { get; set; }
        public double ProjectedTruePeakDbtp { get; set; }
        public bool RequiresLimiter { get; set; }
        public double EstimatedLimiterGrDb { get; set; }
        public string Mode { get; set; }
        public string FilterGraph { get; set; }
    }

    public static class LoudnessOptimizer
    {
        public const double MinSignalThresholdLufs = -55.0;
        public const double MaxLimiterGainReductionDb = 6.0;

        public static LoudnessMeasurement Measure(
            string sourceWavPath,
            bool enableHighPass20Hz = true,
            double sourceDurationSeconds = 0.0)
        {
            var result = new LoudnessMeasurement();

            if (string.IsNullOrWhiteSpace(sourceWavPath) || !File.Exists(sourceWavPath))
            {
                result.ErrorMessage = $"Source WAV does not exist: {sourceWavPath}";
                return result;
            }

            string hp = enableHighPass20Hz ? "highpass=f=20:p=2," : string.Empty;
            string args = $"-hide_banner -nostats -i \"{sourceWavPath}\" -af \"{hp}loudnorm=I=-14:TP=-1.0:LRA=15:print_format=json\" -f null -";

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = false,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(psi))
                {
                    if (process == null)
                    {
                        result.ErrorMessage = "Failed to start ffmpeg process for loudness measurement.";
                        return result;
                    }

                    var stderrBuilder = new StringBuilder();
                    process.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            stderrBuilder.AppendLine(e.Data);
                        }
                    };
                    process.BeginErrorReadLine();

                    int timeoutMs = Math.Max(120000, (int)(Math.Max(0.0, sourceDurationSeconds) * 250));
                    bool exited = process.WaitForExit(timeoutMs);

                    if (!exited)
                    {
                        try
                        {
                            process.Kill(entireProcessTree: true);
                        }
                        catch { }

                        result.ErrorMessage = $"FFmpeg loudness measurement timed out after {timeoutMs / 1000}s.";
                        return result;
                    }

                    process.WaitForExit();
                    string stderr = stderrBuilder.ToString();

                    if (process.ExitCode != 0)
                    {
                        result.ErrorMessage = $"FFmpeg loudness measurement failed (code {process.ExitCode}): {stderr}";
                        return result;
                    }

                    string json = ExtractLastJsonObject(stderr);
                    if (string.IsNullOrWhiteSpace(json))
                    {
                        result.ErrorMessage = "FFmpeg loudnorm JSON output was not found in stderr.";
                        return result;
                    }

                    using (var doc = JsonDocument.Parse(json))
                    {
                        var root = doc.RootElement;

                        if (!TryParseLoudnormValue(root, "input_i", out double inputI, out bool iIsBelowFloor))
                        {
                            result.ErrorMessage = "Missing or invalid 'input_i' in loudnorm JSON output.";
                            return result;
                        }

                        if (!TryParseLoudnormValue(root, "input_tp", out double inputTp, out bool tpIsBelowFloor))
                        {
                            result.ErrorMessage = "Missing or invalid 'input_tp' in loudnorm JSON output.";
                            return result;
                        }

                        bool lraParsed = TryParseLoudnormValue(root, "input_lra", out double inputLra, out _);
                        bool threshParsed = TryParseLoudnormValue(root, "input_thresh", out double inputThresh, out bool threshIsBelowFloor);

                        result.InputIntegratedLufs = inputI;
                        result.InputTruePeakDbtp = inputTp;
                        result.InputLra = lraParsed ? inputLra : 0.0;
                        result.InputThresholdLufs = threshParsed ? inputThresh : -99.0;
                        result.IsSilenceOrBelowThreshold = iIsBelowFloor || tpIsBelowFloor || threshIsBelowFloor;
                        result.Succeeded = true;
                        return result;
                    }
                }
            }
            catch (Exception ex)
            {
                result.ErrorMessage = $"Loudness measurement exception: {ex.Message}";
                return result;
            }
        }

        public static LoudnessPlan ComputePlan(
            LoudnessMeasurement measurement,
            double targetLufs = -14.0,
            double truePeakCeilingDbtp = -1.0,
            double maxBoostDb = 12.0,
            bool enableHighPass20Hz = true,
            double minSignalThresholdLufs = MinSignalThresholdLufs,
            double maxLimiterGrDb = MaxLimiterGainReductionDb)
        {
            targetLufs = Math.Clamp(targetLufs, -24.0, -8.0);
            truePeakCeilingDbtp = Math.Clamp(truePeakCeilingDbtp, -3.0, -0.3);
            maxBoostDb = Math.Clamp(maxBoostDb, 0.0, 24.0);
            maxLimiterGrDb = Math.Max(0.0, maxLimiterGrDb);

            string hpfFilter = enableHighPass20Hz ? "highpass=f=20:p=2" : null;

            if (measurement == null ||
                !measurement.Succeeded ||
                measurement.IsSilenceOrBelowThreshold ||
                double.IsNaN(measurement.InputIntegratedLufs) ||
                double.IsInfinity(measurement.InputIntegratedLufs) ||
                double.IsNaN(measurement.InputTruePeakDbtp) ||
                double.IsInfinity(measurement.InputTruePeakDbtp) ||
                measurement.InputIntegratedLufs <= minSignalThresholdLufs)
            {
                return new LoudnessPlan
                {
                    ShouldApplyFilter = enableHighPass20Hz,
                    AppliedGainDb = 0.0,
                    ProjectedTruePeakDbtp = (measurement != null && measurement.Succeeded && !double.IsNaN(measurement.InputTruePeakDbtp) && !double.IsInfinity(measurement.InputTruePeakDbtp))
                        ? measurement.InputTruePeakDbtp
                        : -99.0,
                    RequiresLimiter = false,
                    EstimatedLimiterGrDb = 0.0,
                    Mode = "Skipped (Signal zu leise)",
                    FilterGraph = hpfFilter
                };
            }

            double desiredGainDb = targetLufs - measurement.InputIntegratedLufs;
            double gainDb = Math.Min(desiredGainDb, maxBoostDb);

            double maxSafeGainBeforeExcessiveGr = (truePeakCeilingDbtp - measurement.InputTruePeakDbtp) + maxLimiterGrDb;
            if (desiredGainDb >= 0.0 && gainDb > maxSafeGainBeforeExcessiveGr)
            {
                gainDb = Math.Max(0.0, maxSafeGainBeforeExcessiveGr);
            }

            if (gainDb > 0.0 && maxBoostDb <= 0.0)
            {
                gainDb = 0.0;
            }

            if (Math.Abs(gainDb) < 0.15)
            {
                gainDb = 0.0;
            }

            double projectedTp = measurement.InputTruePeakDbtp + gainDb;
            bool needsLimiter = projectedTp > truePeakCeilingDbtp + 0.05;

            if (gainDb == 0.0 && !needsLimiter)
            {
                return new LoudnessPlan
                {
                    ShouldApplyFilter = enableHighPass20Hz,
                    AppliedGainDb = 0.0,
                    ProjectedTruePeakDbtp = measurement.InputTruePeakDbtp,
                    RequiresLimiter = false,
                    EstimatedLimiterGrDb = 0.0,
                    Mode = "Unverändert (Bereits optimal)",
                    FilterGraph = hpfFilter
                };
            }

            var filters = new List<string>(3);
            if (enableHighPass20Hz)
            {
                filters.Add("highpass=f=20:p=2");
            }

            double appliedGainDb = 0.0;
            if (Math.Abs(gainDb) >= 0.15)
            {
                appliedGainDb = gainDb;
                filters.Add(string.Format(CultureInfo.InvariantCulture, "volume={0:F2}dB", gainDb));
            }

            if (needsLimiter)
            {
                double limitLinear = Math.Clamp(Math.Pow(10.0, truePeakCeilingDbtp / 20.0), 0.0625, 1.0);
                filters.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "alimiter=limit={0:F6}:attack=5:release=50:asc=true:asc_level=0.5:level=false:latency=true",
                    limitLinear));
            }

            return new LoudnessPlan
            {
                ShouldApplyFilter = true,
                AppliedGainDb = appliedGainDb,
                ProjectedTruePeakDbtp = projectedTp,
                RequiresLimiter = needsLimiter,
                EstimatedLimiterGrDb = needsLimiter ? Math.Max(0.0, projectedTp - truePeakCeilingDbtp) : 0.0,
                Mode = needsLimiter ? "Linear + True-Peak Limiter" : "Linear",
                FilterGraph = string.Join(",", filters)
            };
        }

        private static string ExtractLastJsonObject(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            int depth = 0;
            int start = -1;
            bool inString = false;
            bool escaped = false;
            string lastJson = null;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (c == '\\')
                    {
                        escaped = true;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                }
                else if (c == '{')
                {
                    if (depth == 0)
                    {
                        start = i;
                    }
                    depth++;
                }
                else if (c == '}')
                {
                    if (depth > 0)
                    {
                        depth--;
                        if (depth == 0 && start >= 0)
                        {
                            lastJson = text.Substring(start, i - start + 1);
                            start = -1;
                        }
                    }
                }
            }

            return lastJson;
        }

        private static bool TryParseLoudnormValue(JsonElement root, string propertyName, out double value, out bool isInfOrBelowFloor)
        {
            value = 0.0;
            isInfOrBelowFloor = false;

            if (!root.TryGetProperty(propertyName, out JsonElement elem))
            {
                return false;
            }

            if (elem.ValueKind == JsonValueKind.Number)
            {
                value = elem.GetDouble();
                if (double.IsInfinity(value) || double.IsNaN(value))
                {
                    value = -99.0;
                    isInfOrBelowFloor = true;
                }
                else if (value <= -99.0)
                {
                    isInfOrBelowFloor = true;
                }
                return true;
            }

            if (elem.ValueKind == JsonValueKind.String)
            {
                string raw = elem.GetString()?.Trim();
                if (string.IsNullOrEmpty(raw))
                {
                    return false;
                }

                if (raw.Equals("-inf", StringComparison.OrdinalIgnoreCase) ||
                    raw.Equals("inf", StringComparison.OrdinalIgnoreCase) ||
                    raw.Equals("+inf", StringComparison.OrdinalIgnoreCase) ||
                    raw.Equals("-infinity", StringComparison.OrdinalIgnoreCase) ||
                    raw.Equals("infinity", StringComparison.OrdinalIgnoreCase) ||
                    raw.Equals("nan", StringComparison.OrdinalIgnoreCase))
                {
                    value = -99.0;
                    isInfOrBelowFloor = true;
                    return true;
                }

                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                {
                    if (double.IsInfinity(value) || double.IsNaN(value))
                    {
                        value = -99.0;
                        isInfOrBelowFloor = true;
                    }
                    else if (value <= -99.0)
                    {
                        isInfOrBelowFloor = true;
                    }
                    return true;
                }
            }

            return false;
        }
    }
}
