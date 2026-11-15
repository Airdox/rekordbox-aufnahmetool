using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using DjStudio.Core.Storage;
using DjStudio.Core.Tracklist;

namespace DjStudio.Core.Export
{
    public sealed class ExportOptions
    {
        public string TargetFormat { get; set; } = "mp3"; // "wav", "flac", "mp3"
        public string Mp3Bitrate { get; set; } = "192k";
        public string OutputDirectory { get; set; }
        public string OutputBaseName { get; set; }
        public bool PreserveSourceWav { get; set; } = false;
        public IReadOnlyList<TrackEntry> Tracklist { get; set; }
    }

    public sealed class ExportReport
    {
        public bool Succeeded { get; set; }
        public string FinalAudioPath { get; set; }
        public string CueSheetPath { get; set; }
        public string TracklistTextPath { get; set; }
        public double DurationSeconds { get; set; }
        public long FileSizeBytes { get; set; }
        public string ErrorMessage { get; set; }
    }

    public static class ExportPipeline
    {
        public static ExportReport Execute(string sourceWavPath, ExportOptions options)
        {
            var report = new ExportReport();

            if (!File.Exists(sourceWavPath))
            {
                report.ErrorMessage = $"Source WAV does not exist: {sourceWavPath}";
                return report;
            }

            // Ensure source WAV header is consistent
            var recovery = WavRecovery.Repair(sourceWavPath);
            if (!recovery.Succeeded)
            {
                report.ErrorMessage = $"Source WAV header corrupted: {recovery.ErrorMessage}";
                return report;
            }

            double sourceDuration = recovery.RecoveredDurationSeconds;
            string outDir = string.IsNullOrWhiteSpace(options.OutputDirectory)
                ? Path.GetDirectoryName(Path.GetFullPath(sourceWavPath))
                : Path.GetFullPath(options.OutputDirectory);

            if (!Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            string baseName = string.IsNullOrWhiteSpace(options.OutputBaseName)
                ? Path.GetFileNameWithoutExtension(sourceWavPath)
                : options.OutputBaseName;

            string ext = options.TargetFormat.ToLowerInvariant().TrimStart('.');
            if (ext != "wav" && ext != "flac" && ext != "mp3")
            {
                ext = "mp3";
            }

            string targetFileName = $"{baseName}.{ext}";
            string finalPath = Path.Combine(outDir, targetFileName);

            // Handle destination collision gracefully by appending suffix
            int counter = 1;
            while (File.Exists(finalPath))
            {
                targetFileName = $"{baseName}_{counter:D2}.{ext}";
                finalPath = Path.Combine(outDir, targetFileName);
                counter++;
            }

            string stagingPath = Path.Combine(outDir, $"{baseName}.{Guid.NewGuid():N}.partial");

            try
            {
                // Step 1: Encode
                string encoderArgs = BuildEncoderArgs(sourceWavPath, stagingPath, ext, options.Mp3Bitrate);
                var psi = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = encoderArgs,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(psi))
                {
                    string stderr = process.StandardError.ReadToEnd();
                    process.WaitForExit(60000);

                    if (process.ExitCode != 0 || !File.Exists(stagingPath))
                    {
                        report.ErrorMessage = $"FFmpeg encoding failed (code {process.ExitCode}): {stderr}";
                        if (File.Exists(stagingPath)) File.Delete(stagingPath);
                        return report;
                    }
                }

                // Step 2: Validate partial export
                var val = ExportValidator.Validate(stagingPath, ext, sourceDuration);
                if (!val.IsValid)
                {
                    report.ErrorMessage = $"Exported file failed validation: {val.ErrorMessage}";
                    if (File.Exists(stagingPath)) File.Delete(stagingPath);
                    return report; // Source WAV remains untouched!
                }

                // Step 3: Atomic Publish
                AtomicPublisher.Publish(stagingPath, finalPath);

                // Step 4: Write Tracklist and CUE Sheet if tracks present
                if (options.Tracklist != null && options.Tracklist.Count > 0)
                {
                    string cuePath = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(finalPath)}.cue");
                    WriteCueSheet(cuePath, targetFileName, options.Tracklist);
                    report.CueSheetPath = cuePath;

                    string txtPath = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(finalPath)}_tracklist.txt");
                    WriteTracklistText(txtPath, options.Tracklist);
                    report.TracklistTextPath = txtPath;
                }

                // Step 5: Safe Cleanup
                if (!options.PreserveSourceWav && File.Exists(sourceWavPath))
                {
                    try
                    {
                        File.Delete(sourceWavPath);
                    }
                    catch
                    {
                        // Ignore deletion error; final output is already published safely
                    }
                }

                report.Succeeded = true;
                report.FinalAudioPath = finalPath;
                report.DurationSeconds = val.DurationSeconds;
                report.FileSizeBytes = new FileInfo(finalPath).Length;
                return report;
            }
            catch (Exception ex)
            {
                if (File.Exists(stagingPath))
                {
                    try { File.Delete(stagingPath); } catch { }
                }
                report.ErrorMessage = $"Export pipeline exception: {ex.Message}";
                return report;
            }
        }

        private static string BuildEncoderArgs(string source, string staging, string format, string bitrate)
        {
            switch (format)
            {
                case "flac":
                    return $"-v error -y -i \"{source}\" -c:a flac -sample_fmt s32 -f flac \"{staging}\"";
                case "wav":
                    return $"-v error -y -i \"{source}\" -c:a pcm_s24le -f wav \"{staging}\"";
                case "mp3":
                default:
                    return $"-v error -y -i \"{source}\" -c:a libmp3lame -b:a {bitrate} -write_xing 1 -f mp3 \"{staging}\"";
            }
        }

        private static void WriteCueSheet(string cuePath, string audioFileName, IReadOnlyList<TrackEntry> tracks)
        {
            using (var sw = new StreamWriter(cuePath, false, Encoding.UTF8))
            {
                sw.WriteLine($"FILE \"{audioFileName}\" WAVE");
                int index = 1;
                foreach (var track in tracks)
                {
                    sw.WriteLine($"  TRACK {index:D2} AUDIO");
                    sw.WriteLine($"    TITLE \"{EscapeCue(track.Title ?? "Unknown Title")}\"");
                    sw.WriteLine($"    PERFORMER \"{EscapeCue(track.Artist ?? "Unknown Artist")}\"");
                    var ts = TimeSpan.FromSeconds(track.StartSeconds);
                    int frames = (int)((track.StartSeconds - Math.Floor(track.StartSeconds)) * 75.0);
                    sw.WriteLine($"    INDEX 01 {ts.Minutes:D2}:{ts.Seconds:D2}:{frames:D2}");
                    index++;
                }
            }
        }

        private static void WriteTracklistText(string txtPath, IReadOnlyList<TrackEntry> tracks)
        {
            using (var sw = new StreamWriter(txtPath, false, Encoding.UTF8))
            {
                sw.WriteLine("DJ RECORDING STUDIO - TRACKLIST");
                sw.WriteLine("================================");
                foreach (var track in tracks)
                {
                    sw.WriteLine(track.ToString());
                }
            }
        }

        private static string EscapeCue(string value)
        {
            return value.Replace("\"", "'");
        }
    }
}
