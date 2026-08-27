using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.RegularExpressions;

namespace MusicBeePlugin
{
    [SuppressMessage("ReSharper", "InconsistentNaming")]
    static class LyricProcessor
    {
        // Regex to match lyric lines with time labels and content
        private static readonly Regex LyricLineRegex = new Regex(@"((\[.+?])+)(.*)", RegexOptions.Compiled);

        /// <summary>
        /// Injects translations into the original lyrics by matching time labels.
        /// </summary>
        /// <param name="originalLrc">The original lyrics in LRC format.</param>
        /// <param name="translationLrc">The translated lyrics in LRC format.</param>
        /// <returns>A string containing the merged lyrics with translations.</returns>
        public static string InjectTranslation(string originalLrc, string translationLrc)
        {
            // Parse and expand the original and translation entries
            var originalEntries = ExpandEntries(Parse(originalLrc));
            var translationEntries = ExpandEntries(Parse(translationLrc));

            // Merge translations into the original lyrics
            foreach (var originalEntry in originalEntries)
            {
                if (!string.IsNullOrEmpty(originalEntry.content) && originalEntry.content != "//")
                {
                    var translationEntry = translationEntries.FirstOrDefault(entry => entry.timeLabel == originalEntry.timeLabel);
                    if (!string.IsNullOrEmpty(translationEntry?.content) && translationEntry.content != "//")
                        originalEntry.content += " / " + translationEntry.content;
                }
            }

            // Sort the entries by time label and return the merged lyrics
            originalEntries.Sort();
            return string.Join("\n", originalEntries);
        }

        /// <summary>
        /// Parses the LRC string into a list of LyricEntry objects.
        /// </summary>
        /// <param name="lrc">The LRC string to parse.</param>
        /// <returns>A list of LyricEntry objects representing the parsed lyrics.</returns>
        private static List<LyricEntry> Parse(string lrc)
        {
            return (
                from line in lrc.Split('\n') // Split the LRC string into lines
                where !string.IsNullOrWhiteSpace(line) // Ignore empty or whitespace lines
                select LyricLineRegex.Matches(line) into matches // Match each line against the regex
                where matches.Count >= 1 // Ensure there is at least one match
                select matches[0] into match // Select the first match
                where match.Groups.Count >= 3 // Ensure the match has the required groups
                let content = match.Groups[3].Value // Extract the content group
                from Capture capture in match.Groups[1].Captures // Extract each time label
                select new LyricEntry(capture.Value, content)).ToList(); // Create a LyricEntry for each time label
        }

        /// <summary>
        /// Expands entries with multiple time labels into individual entries for each time label.
        /// </summary>
        /// <param name="entries">The list of LyricEntry objects to expand.</param>
        /// <returns>A list of expanded LyricEntry objects.</returns>
        private static List<LyricEntry> ExpandEntries(List<LyricEntry> entries)
        {
            return entries.SelectMany(entry => entry.ExpandTimeLabel()).ToList();
        }
    }

    [SuppressMessage("ReSharper", "InconsistentNaming")]
    internal class LyricEntry : IComparable<LyricEntry>
    {
        // Regex to match individual time labels
        private static readonly Regex LyricTimeRegex = new Regex(@"(\[[0-9.:]*])", RegexOptions.Compiled);

        public string timeLabel; // The time label of the lyric entry
        public string content; // The content of the lyric entry

        /// <summary>
        /// Initializes a new instance of the LyricEntry class.
        /// </summary>
        /// <param name="timeLabel">The time label of the lyric entry.</param>
        /// <param name="content">The content of the lyric entry.</param>
        public LyricEntry(string timeLabel, string content)
        {
            this.timeLabel = timeLabel;
            this.content = content;
        }

        /// <summary>
        /// Returns a string representation of the LyricEntry.
        /// </summary>
        /// <returns>A string combining the time label and content.</returns>
        public override string ToString()
        {
            return timeLabel + content;
        }

        /// <summary>
        /// Expands a LyricEntry with multiple time labels into individual entries for each time label.
        /// </summary>
        /// <returns>An enumerable of expanded LyricEntry objects.</returns>
        public IEnumerable<LyricEntry> ExpandTimeLabel()
        {
            var matches = LyricTimeRegex.Matches(timeLabel);
            foreach (var match in matches.Cast<Match>())
                yield return new LyricEntry(match.Value, content);
        }

        /// <summary>
        /// Compares this LyricEntry to another based on the time label.
        /// </summary>
        /// <param name="other">The other LyricEntry to compare to.</param>
        /// <returns>An integer indicating the relative order of the entries.</returns>
        public int CompareTo(LyricEntry other)
        {
            if (ReferenceEquals(this, other)) return 0;
            if (ReferenceEquals(null, other)) return 1;
            return string.Compare(timeLabel, other.timeLabel, StringComparison.Ordinal);
        }
    }
}
