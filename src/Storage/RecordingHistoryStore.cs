using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DjStudio.Core.Storage
{
    public sealed class RecordingHistoryEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string RecordedAtUtc { get; set; } = string.Empty;
        public string RecordedAtLocal { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string Format { get; set; } = string.Empty;
        public double DurationSeconds { get; set; }
        public int TrackCount { get; set; }
        public string SetDirectory { get; set; } = string.Empty;
        public string ExportFilePath { get; set; } = string.Empty;
        public string CueSheetPath { get; set; } = string.Empty;
        public string TracklistTextPath { get; set; } = string.Empty;
        public string CsvTracklistPath { get; set; } = string.Empty;

        [JsonIgnore]
        public string DurationDisplay
        {
            get
            {
                double safeSeconds = double.IsNaN(DurationSeconds) || double.IsInfinity(DurationSeconds)
                    ? 0.0
                    : Math.Max(0.0, DurationSeconds);
                var ts = TimeSpan.FromSeconds(safeSeconds);
                return $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}";
            }
        }

        [JsonIgnore]
        public string ExportFileName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(ExportFilePath))
                {
                    return Path.GetFileName(ExportFilePath);
                }
                if (!string.IsNullOrWhiteSpace(SetDirectory))
                {
                    string trimmed = SetDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    return Path.GetFileName(trimmed);
                }
                return string.Empty;
            }
        }

        [JsonIgnore]
        public string SetDisplayTitle
        {
            get
            {
                bool hasArtist = !string.IsNullOrWhiteSpace(Artist);
                bool hasTitle = !string.IsNullOrWhiteSpace(Title);
                if (hasArtist && hasTitle)
                {
                    return $"{Artist.Trim()} – {Title.Trim()}";
                }
                if (hasTitle)
                {
                    return Title.Trim();
                }
                if (hasArtist)
                {
                    return Artist.Trim();
                }
                return ExportFileName;
            }
        }

        [JsonIgnore]
        public string CompanionFilesDisplay
        {
            get
            {
                var parts = new List<string>(3);
                if (!string.IsNullOrWhiteSpace(CsvTracklistPath)) parts.Add("CSV");
                if (!string.IsNullOrWhiteSpace(TracklistTextPath)) parts.Add("TXT");
                if (!string.IsNullOrWhiteSpace(CueSheetPath)) parts.Add("CUE");
                return string.Join(" · ", parts);
            }
        }
    }

    public static class RecordingHistoryStore
    {
        private static readonly object SyncRoot = new object();
        private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        public static string DefaultHistoryPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DJRecordingStudio",
            "history.json");

        public static List<RecordingHistoryEntry> Load(string path = null)
        {
            string targetPath = ResolvePath(path);
            lock (SyncRoot)
            {
                return LoadInternal(targetPath);
            }
        }

        public static void Add(RecordingHistoryEntry entry, string path = null, int maxEntries = 200)
        {
            if (entry == null) return;

            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                entry.Id = Guid.NewGuid().ToString("N");
            }
            if (string.IsNullOrWhiteSpace(entry.RecordedAtUtc))
            {
                entry.RecordedAtUtc = DateTime.UtcNow.ToString("O");
            }
            if (string.IsNullOrWhiteSpace(entry.RecordedAtLocal))
            {
                entry.RecordedAtLocal = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
            }

            string targetPath = ResolvePath(path);
            lock (SyncRoot)
            {
                var entries = LoadInternal(targetPath);
                entries.Insert(0, entry);

                if (maxEntries <= 0)
                {
                    entries.Clear();
                }
                else if (entries.Count > maxEntries)
                {
                    entries.RemoveRange(maxEntries, entries.Count - maxEntries);
                }

                SaveAtomicInternal(entries, targetPath);
            }
        }

        public static void Clear(string path = null)
        {
            string targetPath = ResolvePath(path);
            lock (SyncRoot)
            {
                SaveAtomicInternal(new List<RecordingHistoryEntry>(), targetPath);
            }
        }

        private static string ResolvePath(string path)
        {
            return string.IsNullOrWhiteSpace(path) ? DefaultHistoryPath : Path.GetFullPath(path);
        }

        private static List<RecordingHistoryEntry> LoadInternal(string targetPath)
        {
            try
            {
                if (!File.Exists(targetPath))
                {
                    return new List<RecordingHistoryEntry>();
                }

                string json = File.ReadAllText(targetPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new List<RecordingHistoryEntry>();
                }

                var items = JsonSerializer.Deserialize<List<RecordingHistoryEntry>>(json, SerializerOptions);
                if (items == null)
                {
                    return new List<RecordingHistoryEntry>();
                }

                items.RemoveAll(item => item == null);
                return items;
            }
            catch
            {
                return new List<RecordingHistoryEntry>();
            }
        }

        private static void SaveAtomicInternal(List<RecordingHistoryEntry> entries, string targetPath)
        {
            string directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = Path.Combine(directory ?? string.Empty, $".tmp_{Guid.NewGuid():N}.json");
            try
            {
                string json = JsonSerializer.Serialize(entries ?? new List<RecordingHistoryEntry>(), SerializerOptions);
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                File.Move(tempPath, targetPath, true);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // Best-effort temp cleanup
                }
            }
        }
    }
}
