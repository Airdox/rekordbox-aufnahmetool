using System;
using System.Collections.Generic;
using System.Globalization;

namespace DjStudio.Core.Tracklist
{
    internal sealed class RekordboxText
    {
        public string Name { get; set; }
        public string HelpText { get; set; }
        public double X { get; set; }
    }

    internal static class RekordboxDeckLayout
    {
        internal static List<int> FindDecks(IReadOnlyList<RekordboxText> texts)
        {
            var decks = new List<int>();
            for (int i = 3; i + 4 < texts.Count; i++)
            {
                string help = texts[i].HelpText ?? "";
                if ((help.StartsWith("Tonart:", StringComparison.OrdinalIgnoreCase) ||
                     help.StartsWith("Key:", StringComparison.OrdinalIgnoreCase)) &&
                    ReadPosition(texts[i + 3].Name, texts[i + 4].Name).HasValue)
                {
                    decks.Add(i);
                }
            }
            decks.Sort((left, right) => texts[left].X.CompareTo(texts[right].X));
            return decks;
        }

        internal static double? ReadPosition(string clock, string fraction)
        {
            if (string.IsNullOrEmpty(clock)) return null;
            string[] fields = clock.Split(':');
            if (fields.Length != 2 ||
                !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) ||
                !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) ||
                seconds >= 60)
            {
                return null;
            }
            double tenths = fraction?.Length == 2 && (fraction[0] == '.' || fraction[0] == ',') &&
                fraction[1] >= '0' && fraction[1] <= '9' ? (fraction[1] - '0') / 10.0 : 0.0;
            return minutes * 60.0 + seconds + tenths;
        }
    }
}
