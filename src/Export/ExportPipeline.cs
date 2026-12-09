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

        // Metadata tags
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public string Genre { get; set; }
        public string Year { get; set; }
        public string Date { get; set; }
        public string Comment { get; set; }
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
            options = options ?? new ExportOptions();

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

            // Clean up any stale leftover partial or tmp export files in outDir
            CleanStaleStagingFiles(outDir);

            string baseName = string.IsNullOrWhiteSpace(options.OutputBaseName)
                ? Path.GetFileNameWithoutExtension(sourceWavPath)
                : options.OutputBaseName;

            string ext = (options.TargetFormat ?? "mp3").ToLowerInvariant().TrimStart('.');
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

            // Staging file uses hidden dot-prefix and audio extension on the same destination volume
            string stagingPath = Path.Combine(outDir, $".tmp_{Guid.NewGuid():N}.{ext}");

            try
            {
                // Step 1: Encode with full metadata
                string encoderArgs = BuildEncoderArgs(sourceWavPath, stagingPath, ext, options.Mp3Bitrate, options);
                var psi = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = encoderArgs,
                    UseShellExecute = false,
                    RedirectStandardOutput = false,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var process = Process.Start(psi))
                {
                    var stderrBuilder = new StringBuilder();
                    process.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            stderrBuilder.AppendLine(e.Data);
                        }
                    };
                    process.BeginErrorReadLine();

                    // Dynamic timeout: minimum 120s, plus 250ms per second of source audio
                    int timeoutMs = Math.Max(120000, (int)(sourceDuration * 250));
                    bool exited = process.WaitForExit(timeoutMs);

                    if (!exited)
                    {
                        try
                        {
                            process.Kill(entireProcessTree: true);
                        }
                        catch { }

                        report.ErrorMessage = $"FFmpeg encoding timed out after {timeoutMs / 1000}s and process was terminated.";
                        TryDeleteFile(stagingPath);
                        return report; // Source WAV remains safe!
                    }

                    // Ensure error stream reading has completed
                    process.WaitForExit();
                    string stderr = stderrBuilder.ToString();

                    if (process.ExitCode != 0 || !File.Exists(stagingPath))
                    {
                        report.ErrorMessage = $"FFmpeg encoding failed (code {process.ExitCode}): {stderr}";
                        TryDeleteFile(stagingPath);
                        return report; // Source WAV remains safe!
                    }
                }

                // Step 2: Validate partial export
                var val = ExportValidator.Validate(stagingPath, ext, sourceDuration);
                if (!val.IsValid)
                {
                    report.ErrorMessage = $"Exported file failed validation: {val.ErrorMessage}";
                    TryDeleteFile(stagingPath);
                    return report; // Source WAV remains safe!
                }

                // Step 3: Atomic Publish
                AtomicPublisher.Publish(stagingPath, finalPath);

                // Step 3b: Verify published destination file
                if (!File.Exists(finalPath) || new FileInfo(finalPath).Length == 0)
                {
                    report.ErrorMessage = $"Published file does not exist or is empty at {finalPath}";
                    return report;
                }

                // Step 4: Write Tracklist and CUE Sheet if tracks present
                if (options.Tracklist != null && options.Tracklist.Count > 0)
                {
                    string cuePath = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(finalPath)}.cue");
                    WriteCueSheet(cuePath, targetFileName, options.Tracklist, options);
                    report.CueSheetPath = cuePath;

                    string txtPath = Path.Combine(outDir, $"{Path.GetFileNameWithoutExtension(finalPath)}_tracklist.txt");
                    WriteTracklistText(txtPath, options.Tracklist, options);
                    report.TracklistTextPath = txtPath;
                }

                // Step 5: Safe Cleanup - enforce absolute protection of source files!
                // Rules for deleting source WAV:
                // 1. User did NOT set PreserveSourceWav.
                // 2. Target format is NOT WAV (if TargetFormat is WAV, source WAV must NEVER be deleted).
                // 3. Source file actually exists and is NOT path-identical to finalPath.
                // 4. Final output file exists, is non-empty, and was validated.
                if (!options.PreserveSourceWav && File.Exists(sourceWavPath))
                {
                    bool isTargetWav = string.Equals(ext, "wav", StringComparison.OrdinalIgnoreCase);
                    if (!isTargetWav)
                    {
                        string fullSource = Path.GetFullPath(sourceWavPath);
                        string fullFinal = Path.GetFullPath(finalPath);
                        if (!string.Equals(fullSource, fullFinal, StringComparison.OrdinalIgnoreCase))
                        {
                            TryDeleteFile(sourceWavPath);
                        }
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
                report.ErrorMessage = $"Export pipeline exception: {ex.Message}";
                return report;
            }
            finally
            {
                // Ensure temporary staging file is never abandoned
                TryDeleteFile(stagingPath);
            }
        }

        private static void CleanStaleStagingFiles(string directory)
        {
            try
            {
                var dirInfo = new DirectoryInfo(directory);
                var cutoff = DateTime.UtcNow - TimeSpan.FromHours(1);

                foreach (var file in dirInfo.EnumerateFiles(".tmp_*"))
                {
                    if (file.LastWriteTimeUtc < cutoff)
                    {
                        TryDeleteFile(file.FullName);
                    }
                }
                foreach (var file in dirInfo.EnumerateFiles("*.partial"))
                {
                    if (file.LastWriteTimeUtc < cutoff)
                    {
                        TryDeleteFile(file.FullName);
                    }
                }
            }
            catch
            {
                // Ignore cleanup warnings
            }
        }

        private static void TryDeleteFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Best effort cleanup
            }
        }

        private static string BuildEncoderArgs(string source, string staging, string format, string bitrate, ExportOptions options)
        {
            var sb = new StringBuilder();
            sb.Append("-v error -y -i \"").Append(source).Append("\" ");

            // Metadata tags
            if (options != null)
            {
                if (!string.IsNullOrWhiteSpace(options.Title))
                    sb.Append("-metadata title=\"").Append(EscapeFfmpegMeta(options.Title)).Append("\" ");
                if (!string.IsNullOrWhiteSpace(options.Artist))
                    sb.Append("-metadata artist=\"").Append(EscapeFfmpegMeta(options.Artist)).Append("\" ");
                if (!string.IsNullOrWhiteSpace(options.Album))
                    sb.Append("-metadata album=\"").Append(EscapeFfmpegMeta(options.Album)).Append("\" ");
                if (!string.IsNullOrWhiteSpace(options.Genre))
                    sb.Append("-metadata genre=\"").Append(EscapeFfmpegMeta(options.Genre)).Append("\" ");
                if (!string.IsNullOrWhiteSpace(options.Year))
                    sb.Append("-metadata date=\"").Append(EscapeFfmpegMeta(options.Year)).Append("\" ");
                else if (!string.IsNullOrWhiteSpace(options.Date))
                    sb.Append("-metadata date=\"").Append(EscapeFfmpegMeta(options.Date)).Append("\" ");
                if (!string.IsNullOrWhiteSpace(options.Comment))
                    sb.Append("-metadata comment=\"").Append(EscapeFfmpegMeta(options.Comment)).Append("\" ");
            }

            switch (format)
            {
                case "flac":
                    sb.Append("-c:a flac -sample_fmt s32 -f flac \"").Append(staging).Append("\"");
                    break;
                case "wav":
                    sb.Append("-c:a pcm_s24le -f wav \"").Append(staging).Append("\"");
                    break;
                case "mp3":
                default:
                    string br = string.IsNullOrWhiteSpace(bitrate) ? "192k" : bitrate;
                    sb.Append($"-c:a libmp3lame -b:a {br} -write_xing 1 -id3v2_version 3 -f mp3 \"").Append(staging).Append("\"");
                    break;
            }
            return sb.ToString();
        }

        private static string EscapeFfmpegMeta(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ");
        }

        public static void WriteCueSheet(string cuePath, string audioFileName, IReadOnlyList<TrackEntry> tracks, ExportOptions options = null)
        {
            using (var sw = new StreamWriter(cuePath, false, Encoding.UTF8))
            {
                if (options != null)
                {
                    if (!string.IsNullOrWhiteSpace(options.Artist))
                        sw.WriteLine($"PERFORMER \"{EscapeCue(options.Artist)}\"");
                    if (!string.IsNullOrWhiteSpace(options.Title))
                        sw.WriteLine($"TITLE \"{EscapeCue(options.Title)}\"");
                    if (!string.IsNullOrWhiteSpace(options.Album))
                        sw.WriteLine($"REM ALBUM \"{EscapeCue(options.Album)}\"");
                    if (!string.IsNullOrWhiteSpace(options.Genre))
                        sw.WriteLine($"REM GENRE \"{EscapeCue(options.Genre)}\"");
                    if (!string.IsNullOrWhiteSpace(options.Date))
                        sw.WriteLine($"REM DATE \"{EscapeCue(options.Date)}\"");
                    else if (!string.IsNullOrWhiteSpace(options.Year))
                        sw.WriteLine($"REM DATE \"{EscapeCue(options.Year)}\"");
                    if (!string.IsNullOrWhiteSpace(options.Comment))
                        sw.WriteLine($"REM COMMENT \"{EscapeCue(options.Comment)}\"");
                }

                string fileType = "WAVE";
                string ext = Path.GetExtension(audioFileName).ToLowerInvariant();
                if (ext == ".mp3") fileType = "MP3";
                else if (ext == ".flac") fileType = "FLAC";

                sw.WriteLine($"FILE \"{audioFileName}\" {fileType}");
                int index = 1;
                if (tracks != null)
                {
                    foreach (var track in tracks)
                    {
                        sw.WriteLine($"  TRACK {index:D2} AUDIO");
                        sw.WriteLine($"    TITLE \"{EscapeCue(track.Title ?? "Unknown Title")}\"");
                        sw.WriteLine($"    PERFORMER \"{EscapeCue(track.Artist ?? "Unknown Artist")}\"");
                        var ts = TimeSpan.FromSeconds(track.StartSeconds);
                        int totalMinutes = (int)ts.TotalMinutes;
                        int frames = (int)((track.StartSeconds - Math.Floor(track.StartSeconds)) * 75.0);
                        sw.WriteLine($"    INDEX 01 {totalMinutes:D2}:{ts.Seconds:D2}:{frames:D2}");
                        index++;
                    }
                }
            }
        }

        public static void WriteTracklistText(string txtPath, IReadOnlyList<TrackEntry> tracks, ExportOptions options = null)
        {
            using (var sw = new StreamWriter(txtPath, false, Encoding.UTF8))
            {
                sw.WriteLine("DJ RECORDING STUDIO - TRACKLIST");
                sw.WriteLine("================================");
                if (options != null)
                {
                    if (!string.IsNullOrWhiteSpace(options.Title))
                        sw.WriteLine($"Mix:      {options.Title}");
                    if (!string.IsNullOrWhiteSpace(options.Artist))
                        sw.WriteLine($"DJ:       {options.Artist}");
                    if (!string.IsNullOrWhiteSpace(options.Album))
                        sw.WriteLine($"Album:    {options.Album}");
                    if (!string.IsNullOrWhiteSpace(options.Date) || !string.IsNullOrWhiteSpace(options.Year))
                        sw.WriteLine($"Datum:    {options.Date ?? options.Year}");
                    if (!string.IsNullOrWhiteSpace(options.Genre))
                        sw.WriteLine($"Genre:    {options.Genre}");
                    if (!string.IsNullOrWhiteSpace(options.Comment))
                        sw.WriteLine($"Kommentar: {options.Comment}");
                    sw.WriteLine("--------------------------------");
                }
                if (tracks != null && tracks.Count > 0)
                {
                    foreach (var track in tracks)
                    {
                        sw.WriteLine(track.ToString());
                    }
                }
                else
                {
                    sw.WriteLine("(Keine Tracks erkannt)");
                }
            }
        }

        private static string EscapeCue(string value)
        {
            return value.Replace("\"", "'");
        }
    }
}
