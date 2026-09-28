using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using F23.StringSimilarity;
using ToolGood.Words;
using Serilog;

namespace MusicBeePlugin
{
    /// <summary>
    /// The library track we are finding lyrics for. Durations in seconds; null = unknown.
    /// </summary>
    public class TrackQuery
    {
        public string Title { get; }
        public string Artist { get; }
        public string Album { get; }
        public int? DurationSeconds { get; }

        public TrackQuery(string title, string artist, string album, int? durationSeconds)
        {
            Title = title ?? "";
            Artist = artist ?? "";
            Album = album ?? "";
            DurationSeconds = durationSeconds;
        }
    }

    /// <summary>
    /// Pure matching engine implementing the two-pass ladder (docs/adr/0001):
    /// exact-match tier, then scored tier with duration gate and margin rule;
    /// relaxed pass preserves today's recall when strict finds nothing.
    /// Artist comparison is set-based Jaccard (docs/adr/0002); titles are
    /// qualifier-stripped and script-normalized before scoring (docs/adr/0003).
    /// </summary>
    public static class Matcher
    {
        private static readonly JaroWinkler Jw = new JaroWinkler();

        private const double ScoreThreshold = 0.7;
        private const double MarginThreshold = 0.05;
        private const int DurationToleranceSeconds = 5;
        // Relaxed-pass core-title floor (ADR-0005): an unrelated title must not ride a
        // perfect artist score into the relaxed win. 2026-09-28 incident sat at 0.456
        // (爱的痛别式 vs 想写好的功课); the nearest legit same-family variant in the
        // 2026-08 corpus (悲伤/哀伤 siblings) is 0.924 — 0.5 splits them with margin.
        private const double RelaxedTitleFloor = 0.5;

        // ---- normalization ----

        private static readonly Regex BracketRegex = new Regex(@"[（(【\[][^）)】\]]*[）)】\]]", RegexOptions.Compiled);
        private static readonly Regex LeadingNumberRegex = new Regex(@"^\s*\d+\s*[.、]?\s*", RegexOptions.Compiled);
        private static readonly Regex FeatRegex = new Regex(@"\s*(feat\.?|ft\.?)\s+\S+.*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        // trailing version tags without brackets: "Song - Instrumental", "Song-Live"
        private static readonly Regex VersionSuffixRegex = new Regex(
            @"[\s\-–—]+(instrumental|acapella|a cappella|karaoke|remix|live|demo|acoustic|version|ver\.?|伴奏|纯音乐|純音樂)\s*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex WhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled);
        // zero-width/invisible chars (U+200B etc.) appear in provider names and break equality
        private static readonly Regex InvisibleRegex = new Regex(@"[\u200B-\u200D\uFEFF\u00AD]", RegexOptions.Compiled);
        // punctuation folds to space so "Ms. Icy" == "Ms.Icy" for song-identity comparisons
        private static readonly Regex PunctuationRegex = new Regex(@"[\p{P}\p{S}]", RegexOptions.Compiled);

        /// <summary>Normalize a title: script-convert, strip qualifiers/feat/leading numbers, lowercase.</summary>
        public static string NormalizeTitle(string title)
        {
            var s = InvisibleRegex.Replace(WordsHelper.ToSimplifiedChinese((title ?? "").ToLowerInvariant()), "");
            s = BracketRegex.Replace(s, " ");
            s = FeatRegex.Replace(s, " ");
            s = VersionSuffixRegex.Replace(s, "");
            s = LeadingNumberRegex.Replace(s, "");
            s = PunctuationRegex.Replace(s, " ");
            s = WhitespaceRegex.Replace(s, " ").Trim();
            return s;
        }
        private static double ArtistSetScore(HashSet<string> a, HashSet<string> b)
        {
            if (a.Count == 0 || b.Count == 0) return 0.0;

            // Element equivalence: equal; one contains the other; or equal after removing
            // internal spaces ("Arvin 曾傲棐" vs "Arvin曾傲棐" are the same HK-style name).
            int matches = 0;
            var remaining = new HashSet<string>(b);
            foreach (var x in a)
            {
                var xFlat = x.Replace(" ", "");
                string hit = null;
                if (remaining.Contains(x)) hit = x;
                else
                {
                    foreach (var y in remaining)
                    {
                        var yFlat = y.Replace(" ", "");
                        if ((y.Length >= 2 && x.Contains(y)) || (x.Length >= 2 && y.Contains(x))
                            || (xFlat.Length >= 2 && xFlat == yFlat))
                        {
                            hit = y;
                            break;
                        }
                    }
                }
                if (hit != null)
                {
                    matches++;
                    remaining.Remove(hit);
                }
            }

            int union = a.Count + b.Count - matches;
            return (double)matches / union;
        }

        private static readonly Regex ArtistSplitRegex = new Regex(@"[、,，&／/]|(?:\s+(?:feat\.?|ft\.?|and|x|×)\s+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static HashSet<string> ParseArtistSet(string artist)
        {
            var s = InvisibleRegex.Replace(WordsHelper.ToSimplifiedChinese((artist ?? "").ToLowerInvariant()), "");
            var parts = ArtistSplitRegex.Split(s)
                .Select(p => WhitespaceRegex.Replace(p, " ").Trim())
                .Where(p => p.Length > 0)
                .Select(p => p.Trim('(', ')'))
                // "Fatboy@ERROR" -> "error": group tags keep the group name alone
                .Select(p => p.Contains('@') ? p.Substring(p.IndexOf('@') + 1) : p)
                .Where(p => p.Length > 0);
            return new HashSet<string>(parts);
        }

        /// <summary>Jaccard overlap of normalized artist sets. 1.0 = identical sets.</summary>
        public static double ArtistSetScore(string libraryArtist, string candidateArtist)
        {
            return ArtistSetScore(ParseArtistSet(libraryArtist), ParseArtistSet(candidateArtist));
        }

        /// <summary>Exact-match tier: normalized core title and artist set both equal.</summary>
        public static bool IsExactMatch(string libraryTitle, string libraryArtist, SearchResultSong candidate)
        {
            var libTitle = NormalizeTitle(libraryTitle);
            var candTitle = NormalizeTitle(candidate.name);
            if (libTitle.Length == 0 || candTitle.Length == 0) return false;
            if (!string.Equals(libTitle, candTitle, StringComparison.OrdinalIgnoreCase)) return false;

            var libArtists = ParseArtistSet(libraryArtist);
            var candArtists = ParseArtistSet(string.Join("、", candidate.artists?.Select(a => a.name) ?? Enumerable.Empty<string>()));
            if (libArtists.Count == 0 || candArtists.Count == 0) return false;
            // containment-aware equality: "Sherman 潘靜文" counts as equal to "潘静文"
            return ArtistSetScore(libraryArtist, string.Join("、", candidate.artists.Select(a => a.name))) >= 0.999;
        }
        /// <summary>Weighted text score: artist set 0.35 + album 0.1 + core title 0.55.</summary>
        public static double Score(TrackQuery library, SearchResultSong candidate)
        {
            var artistScore = ArtistSetScore(library.Artist, string.Join("、", candidate.artists?.Select(a => a.name) ?? Enumerable.Empty<string>()));
            var albumScore = Jw.Similarity(NormalizeTitle(candidate.album?.name ?? ""), NormalizeTitle(library.Album));
            var titleScore = Jw.Similarity(NormalizeTitle(candidate.name), NormalizeTitle(library.Title));
            var result = artistScore * 0.35 + albumScore * 0.1 + titleScore * 0.55;

            // Per-candidate trace in the legacy format so log diagnosis and the
            // corpus extractor keep working: id, artists, album, source, score.
            Log.Debug("Similarity. Result={result} {@song}", result, candidate);
            return result;
        }

        /// <summary>Duration gate: true when both known and within tolerance, or either unknown.</summary>
        public static bool DurationWithinTolerance(int? librarySeconds, int? candidateSeconds)
        {
            if (librarySeconds == null || candidateSeconds == null) return true;
            return Math.Abs(librarySeconds.Value - candidateSeconds.Value) <= DurationToleranceSeconds;
        }

        /// <summary>Two catalog entries represent the same song (title + primary artist equal after normalization).</summary>
        public static bool IsSameSong(SearchResultSong a, SearchResultSong b)
        {
            if (!string.Equals(NormalizeTitle(a.name), NormalizeTitle(b.name), StringComparison.OrdinalIgnoreCase))
                return false;
            // primary (first) artist only: featuring artists are transliterated differently
            // across catalogs (LiSA、필릭스 vs LiSA、Felix) and must not split song identity
            var pa = NormalizeTitle(a.artists?.FirstOrDefault()?.name ?? "");
            var pb = NormalizeTitle(b.artists?.FirstOrDefault()?.name ?? "");
            if (pa.Length == 0 || pb.Length == 0) return false;
            return string.Equals(pa, pb, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The two-pass ladder. Returns the best candidate, or null when nothing acceptable exists.
        /// Each decision logs its tier so production logs stay debuggable (and corpus-extractable).
        /// </summary>
        public static SearchResultSong BestMatch(TrackQuery library, IList<SearchResultSong> candidates)
        {
            if (candidates == null || candidates.Count == 0) return null;

            // ---- strict pass ----
            // exact tier: normalized title + artist set both equal; bypasses the margin rule
            var exact = candidates.Where(c => IsExactMatch(library.Title, library.Artist, c)).ToList();
            if (exact.Count > 0)
            {
                var gated = exact.Where(c => DurationWithinTolerance(library.DurationSeconds, c.durationSec)).ToList();
                if (gated.Count > 0)
                {
                    var chosen = gated.OrderByDescending(c => Score(library, c)).First();
                    Log.Information("Match[exact] {id} {name} (score {score:F3}, cands {count}, libDur {libDur}s)",
                        chosen.id, chosen.name, Score(library, chosen), candidates.Count, library.DurationSeconds);
                    return chosen;
                }
                Log.Debug("Match: exact-text candidates all duration-distant (live/DJ cuts); falling to scored tier");
            }

            // scored tier: threshold + margin + duration gate
            var scored = candidates
                .Where(c => DurationWithinTolerance(library.DurationSeconds, c.durationSec))
                .Select(c => new { Song = c, Score = Score(library, c) })
                .Where(x => x.Score >= ScoreThreshold)
                .OrderByDescending(x => x.Score)
                .ToList();

            if (scored.Count > 0)
            {
                var best = scored[0];
                // runner-up must be a DISTINCT song: skip catalog copies of the best
                var distinctRunnerUp = scored.Skip(1).FirstOrDefault(x => !IsSameSong(best.Song, x.Song));
                var runnerUp = distinctRunnerUp?.Score ?? 0;
                if (scored.Count == 1 || best.Score - runnerUp >= MarginThreshold)
                {
                    if (ArtistSetScore(library.Artist, string.Join("、", best.Song.artists.Select(a => a.name))) > 0)
                    {
                        Log.Information("Match[scored] {id} {name} (score {score:F3}, runner-up {runner:F3}, cands {count})",
                            best.Song.id, best.Song.name, best.Score, runnerUp, candidates.Count);
                        return best.Song;
                    }
                }
                else
                {
                    Log.Debug("Match: scored-tier near-tie (best {best:F3} vs distinct runner-up {runner:F3}); trying relaxed",
                        best.Score, runnerUp);
                }
            }

            // ---- relaxed pass (legacy recall; ADR-0005 core-title floor; thin margin -> null) ----
            var relaxed = candidates
                .Select(c => new
                {
                    Song = c,
                    Score = Score(library, c), // logs the per-candidate Similarity trace for every candidate
                    TitleScore = Jw.Similarity(NormalizeTitle(c.name), NormalizeTitle(library.Title))
                })
                .Where(x => x.TitleScore >= RelaxedTitleFloor)
                .OrderByDescending(x => x.Score)
                .ToList();
            if (relaxed.Count == 0) return null;
            var rBest = relaxed[0];
            var rDistinctRunnerUp = relaxed.Skip(1).FirstOrDefault(x => !IsSameSong(rBest.Song, x.Song));
            var rRunnerUp = rDistinctRunnerUp?.Score ?? 0;
            if (relaxed.Count == 1 || rBest.Score - rRunnerUp >= MarginThreshold)
            {
                if (ArtistSetScore(library.Artist, string.Join("、", rBest.Song.artists.Select(a => a.name))) > 0)
                {
                    Log.Information("Match[relaxed] {id} {name} (score {score:F3}, runner-up {runner:F3}, cands {count})",
                        rBest.Song.id, rBest.Song.name, rBest.Score, rRunnerUp, candidates.Count);
                    return rBest.Song;
                }
            }
            Log.Information("Match[null] no acceptable candidate for {title} / {artist} (cands {count})",
                library.Title, library.Artist, candidates.Count);
            return null;
        }
    }
}
