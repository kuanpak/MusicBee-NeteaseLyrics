using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using MusicLyricApp.Utils;
using Serilog;

namespace MusicLyricApp.Api.Music
{
    /// <summary>
    /// Fallback-tier lyric providers consulted only when the primary NetEase+QQ
    /// ladder serves nothing (Match[null] or every same-song body empty).
    /// Contracts verified live 2026-09-28: docs/synced-lyrics-source-research.md + ADR-0006.
    /// </summary>
    public static class FallbackLyricApis
    {
        private const int TimeoutMs = 10000;
        private const string LrclibUa =
            "mb_NeteaseLyrics/1.9.0 (https://github.com/LasmGratel/MusicBee-NeteaseLyrics)";

        /// <summary>lrclib record (camelCase JSON; reflection Newtonsoft via ToEntity&lt;T&gt;).</summary>
        public class LrclibRecord
        {
            public long id { get; set; }
            public string trackName { get; set; }
            public string artistName { get; set; }
            public string albumName { get; set; }
            public double duration { get; set; } // seconds (float in JSON)
            public bool instrumental { get; set; }
            public string plainLyrics { get; set; }
            public string syncedLyrics { get; set; }
        }

        /// <summary>KuGou /v1/search candidate. id/accesskey are the lyric-download keys.</summary>
        public class KugouCandidate
        {
            public string id { get; set; }
            public string accesskey { get; set; }
            public string song { get; set; }
            public string singer { get; set; }
            public int duration { get; set; } // ms
            public int score { get; set; }
        }

        // ---- shared plumbing ----

        private static string DownloadString(string url, string ua, int retryAfter503Ms = 2000)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    using (var wc = new TimeoutWebClient(TimeoutMs))
                    {
                        wc.Headers.Add(HttpRequestHeader.UserAgent, ua);
                        wc.Encoding = Encoding.UTF8;
                        // No Accept-Encoding: KuGou download gzips when offered (research doc §3);
                        // identity responses keep the WebClient decode path simple.
                        return wc.DownloadString(url);
                    }
                }
                catch (WebException ex) when (ex.Response is HttpWebResponse h && h.StatusCode == HttpStatusCode.ServiceUnavailable && attempt == 0)
                {
                    // lrclib emits 503 ServerOverloaded under light load; one retry after 2s (live-observed).
                    System.Threading.Thread.Sleep(retryAfter503Ms);
                }
            }
        }

        private static string QueryValue(string url, string ua)
        {
            try
            {
                return DownloadString(url, ua);
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse h && (h.StatusCode == HttpStatusCode.NotFound))
            {
                return null; // definitive negative: lrclib TrackNotFound / KuGou 404 page
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse h && h.StatusCode == (HttpStatusCode)429)
            {
                int retryAfter = 2;
                var ra = ex.Response.Headers["Retry-After"];
                int.TryParse(ra, out retryAfter);
                System.Threading.Thread.Sleep(Math.Min(Math.Max(retryAfter, 1), 10) * 1000);
                return null; // honor once by sleeping, then give up this track (no second request)
            }
            catch (Exception ex)
            {
                Log.Debug("Fallback lyric fetch failed: {url} {type} {msg}", url, ex.GetType().Name, ex.Message);
                return null;
            }
        }

        private sealed class TimeoutWebClient : WebClient
        {
            private readonly int _timeout;
            public TimeoutWebClient(int timeout) { _timeout = timeout; }
            protected override WebRequest GetWebRequest(Uri uri)
            {
                var req = base.GetWebRequest(uri);
                req.Timeout = _timeout;
                if (req is HttpWebRequest h) h.AutomaticDecompression = DecompressionMethods.None;
                return req;
            }
        }

        // ---- lrclib ----

        /// <summary>GET /api/get — exact-match fast path (±2s duration gate). Null when not found.</summary>
        public static LrclibRecord LrclibGet(string trackName, string artistName, int durationSeconds)
        {
            var url = "https://lrclib.net/api/get?" +
                      "track_name=" + Uri.EscapeDataString(trackName ?? "") +
                      "&artist_name=" + Uri.EscapeDataString(artistName ?? "") +
                      "&duration=" + durationSeconds;
            Log.Debug("lrclib GET /api/get: {track} / {artist} ({dur}s)", trackName, artistName, durationSeconds);
            var body = QueryValue(url, LrclibUa);
            if (string.IsNullOrEmpty(body))
            {
                Log.Debug("lrclib /api/get: no record (404/miss)");
                return null;
            }
            var rec = TryDeserialize<LrclibRecord>(body);
            Log.Debug("lrclib /api/get: hit id={id} dur={dur} synced={synced}", rec?.id, rec?.duration, rec != null && rec.syncedLyrics != null);
            return rec;
        }

        /// <summary>GET /api/search — Tantivy full-text, max 20 results, no pagination.</summary>
        public static List<LrclibRecord> LrclibSearch(string trackName, string artistName)
        {
            var url = "https://lrclib.net/api/search?" +
                      "track_name=" + Uri.EscapeDataString(trackName ?? "") +
                      "&artist_name=" + Uri.EscapeDataString(artistName ?? "");
            Log.Debug("lrclib GET /api/search: {track} / {artist}", trackName, artistName);
            var body = QueryValue(url, LrclibUa);
            var records = string.IsNullOrEmpty(body)
                ? new List<LrclibRecord>()
                : TryDeserialize<List<LrclibRecord>>(body) ?? new List<LrclibRecord>();
            Log.Debug("lrclib /api/search: {count} record(s)", records.Count);
            return records;
        }

        // ---- KuGou ----

        private const string KugouSignatureSecret = "LnT6xpN3khm36zse0QzvmgTZ3waWdRSA";
        private const string KugouUA = "Android14-1070-11070-201-0-Lyric-wifi";

        /// <summary>
        /// MD5 signature over the sorted k=v concatenation wrapped in the secret.
        /// The ONLY load-bearing auth factor (verified ×10 stable live 2026-09-28);
        /// unsigned requests get HTTP 200 + empty body.
        /// </summary>
        public static string KugouSignature(IDictionary<string, string> parameters)
        {
            var flat = new StringBuilder();
            foreach (var key in new List<string>(parameters.Keys).OrderBy(k => k, StringComparer.Ordinal))
                flat.Append(key).Append('=').Append(parameters[key]);
            flat.Insert(0, KugouSignatureSecret).Append(KugouSignatureSecret);
            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(flat.ToString()));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>KuGou lyric search. keyword = "artists - title" (multi-artist joined 、). duration in ms.</summary>
        public static List<KugouCandidate> KugouLyricSearch(string keyword, int durationMs)
        {
            var p = new Dictionary<string, string>
            {
                { "appid", "3116" },
                { "clientver", "11070" },
                { "man", "no" },
                { "keyword", keyword },
                { "duration", durationMs.ToString() },
                { "lrctxt", "1" },
                { "album_audio_id", "" },
                { "hash", "" }
            };
            p["signature"] = KugouSignature(p);
            var url = "https://lyrics.kugou.com/v1/search?" + string.Join("&", p.Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value)));
            Log.Debug("KuGou lyric search: keyword={keyword}, duration={dur}ms", keyword, durationMs);
            var body = QueryValue(url, KugouUA);
            if (string.IsNullOrEmpty(body))
            {
                Log.Debug("KuGou lyric search: empty body (bad signature or endpoint change)");
                return new List<KugouCandidate>();
            }
            var root = TryDeserialize<KugouSearchRoot>(body);
            if (root == null || root.status != 200)
            {
                Log.Debug("KuGou lyric search: status={status} (404 = provider no-lyrics)", root?.status);
                return new List<KugouCandidate>();
            }
            Log.Debug("KuGou lyric search: {count} candidate(s)", (root.candidates ?? new List<KugouCandidate>()).Count);
            return root.candidates ?? new List<KugouCandidate>();
        }

        private class KugouSearchRoot
        {
            public int status { get; set; }
            public List<KugouCandidate> candidates { get; set; }
        }

        /// <summary>
        /// KuGou lyric download (no signature). Returns decoded LRC text, or null.
        /// contenttype 1 = line-synced LRC, 2 = unsynced plain (ADR-0004 floor), 0 = KRC (never requested).
        /// </summary>
        public static string KugouDownloadLrc(string id, string accesskey, out int contentType)
        {
            contentType = -1;
            var url = "http://lyrics.kugou.com/download?accesskey=" + Uri.EscapeDataString(accesskey ?? "") +
                      "&id=" + Uri.EscapeDataString(id ?? "") +
                      "&fmt=lrc&client=mobi&charset=utf8&ver=1";
            Log.Debug("KuGou download: id={id}, fmt=lrc", id);
            var body = QueryValue(url, KugouUA);
            if (string.IsNullOrEmpty(body))
            {
                Log.Debug("KuGou download {id}: empty body", id);
                return null;
            }
            var root = TryDeserialize<KugouDownloadRoot>(body);
            if (root == null || root.status != 200 || string.IsNullOrEmpty(root.content))
            {
                Log.Debug("KuGou download {id}: status={status}, no content", id, root?.status);
                return null;
            }
            contentType = root.contenttype;
            Log.Debug("KuGou download {id}: contenttype={ct}", id, contentType);
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(root.content));
                return decoded.TrimStart('\uFEFF'); // BOM observed live
            }
            catch (FormatException)
            {
                Log.Debug("KuGou download {id}: base64 decode failed", id);
                return null;
            }
        }

        private class KugouDownloadRoot
        {
            public int status { get; set; }
            public int contenttype { get; set; }
            public string content { get; set; }
        }

        private static T TryDeserialize<T>(string json) where T : class
        {
            try
            {
                return json.ToEntity<T>();
            }
            catch (Exception ex)
            {
                Log.Debug("Fallback JSON parse failed: {type} {msg}", ex.GetType().Name, ex.Message);
                return null;
            }
        }
    }
}
