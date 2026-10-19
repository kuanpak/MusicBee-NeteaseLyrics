using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using MusicLyricApp.Api.Music;
using Serilog;

namespace MusicBeePlugin
{
    // Album-artwork backfill (ADR-0007). Opt-in: when the playing track has NO
    // artwork at all, resolve the song through the same Matcher ladder the lyric
    // path uses (Custom10 netease= pin honored) and embed the catalog's cover
    // into the file via Library_SetArtworkEx. Existing art is never overwritten;
    // a negative cache (10 min, session-only) keeps repeat plays of unmatched
    // tracks from re-probing. The search+download runs on a background thread so
    // the synchronous TrackChanged notify path never blocks on network I/O.
    public partial class Plugin
    {
        private const string QqCoverBaseUrl = "https://y.gtimg.cn/music/photo_new/T002R800x800M000";

        private static readonly object ArtworkBackfillLock = new object();
        private static readonly Dictionary<string, DateTime> ArtworkMissCache = new Dictionary<string, DateTime>();
        private static readonly TimeSpan ArtworkMissTtl = TimeSpan.FromMinutes(10);
        private static readonly HashSet<string> ArtworkInFlight = new HashSet<string>();


        /// <summary>
        /// TrackChanged entry point (called from ReceiveNotification). Probes existing
        /// art synchronously (cheap, no network), then queues the network work.
        /// </summary>
        private void OnTrackChangedForArtwork(string sourceFileUrl)
        {
            if (!_config.embedArtwork) return;
            if (string.IsNullOrEmpty(sourceFileUrl)) return;

            // Probe with picture-data retrieval: the location flag alone can lie.
            // A library-DB record that claims EmbedInFile while the physical write
            // never flushed (MusicBee defers file writes while the track plays; a
            // restart mid-playback kills the pending flush) would otherwise block
            // re-embedding forever. Location claims embedded but no bytes -> phantom.
            var loc = PictureLocations.None;
            var picUrl = default(string);
            var existing = default(byte[]);
            var hasArt = _mbApiInterface.Library_GetArtworkEx(sourceFileUrl, 0, true, ref loc, ref picUrl, ref existing);
            if (hasArt && (loc & PictureLocations.EmbedInFile) != 0 && existing != null && existing.Length > 0)
            {
                Log.Debug("Artwork probe: art already present ({loc}, {bytes} bytes) for {file}", loc, existing.Length, sourceFileUrl);
                return; // never overwrite
            }
            if (hasArt && (loc & (PictureLocations.LinkToOrganisedCopy | PictureLocations.LinkToSource | PictureLocations.FolderThumb)) != 0)
            {
                // Linked/thumb art lives outside the file; MusicBee can resolve it
                // to a real picture without our writing anything - respect it.
                Log.Debug("Artwork probe: linked art present ({loc}) for {file}", loc, sourceFileUrl);
                return;
            }

            if (hasArt && (loc & PictureLocations.EmbedInFile) != 0 && (existing == null || existing.Length == 0))
                Log.Debug("Artwork probe: phantom embedded record (no picture data) for {file} - re-embedding", sourceFileUrl);
            else
                Log.Debug("Artwork probe: no art for {file} - queueing backfill", sourceFileUrl);

            // Capture tags NOW, synchronously: NowPlaying_* is only guaranteed to
            // describe this track during the TrackChanged callback. Reading them on
            // the worker thread races a subsequent TrackChanged (wrong tags -> wrong
            // art) and previously forced a "supersede" guard that silently skipped
            // any track played after a different one (2026-10-13 incident:
            // 初戀無限 Touch matched exact but never embedded).
            var tags = GetNowPlayingTagsForArtwork(sourceFileUrl);
            if (tags == null)
            {
                Log.Debug("Artwork backfill: no readable tags for {file}", sourceFileUrl);
                return;
            }
            ThreadPool.QueueUserWorkItem(_ => ArtworkBackfillWorker(sourceFileUrl, tags.Value));
        }

        private void ArtworkBackfillWorker(string sourceFileUrl, NowPlayingTags tags)
        {
            if (!ArtworkInFlight.Add(sourceFileUrl)) return; // single-flight
            try
            {
                var key = ArtworkCacheKey(tags.Artist, tags.Title);
                lock (ArtworkBackfillLock)
                {
                    DateTime missAt;
                    if (ArtworkMissCache.TryGetValue(key, out missAt) && DateTime.UtcNow - missAt < ArtworkMissTtl)
                        return; // recent negative result; skip the search again
                    ArtworkMissCache.Remove(key);
                }


                byte[] cover = null;
                string coverSource = null;
                bool resized = false;
                try
                {
                    // Rung 1a) Custom10 netease= pin bypasses search (same contract as lyrics)
                    var pin = TryParseNeteaseURL(
                        _mbApiInterface.Library_GetFileTag(sourceFileUrl, MetaDataType.Custom10)
                        ?? _mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Custom10));
                    if (pin != 0)
                    {
                        cover = FetchNeteaseCoverFromSongId(pin);
                        if (cover != null) coverSource = "netease-pin";
                    }

                    // Rungs 1b+2+3) Matcher ladder over the combined NetEase+QQ search:
                    // QQ candidates resolve their cover straight from the album mid the
                    // search already carried (rung 1 — no second API call); NetEase
                    // candidates go through song/detail (rung 2). The same-song pool
                    // from QueryBestMatch gives rung 3 (cross-source) for free.
                    if (cover == null)
                    {
                        var results = QueryBestMatch(tags.Title, tags.Artist, tags.Album, tags.DurationSec);
                        foreach (var cand in results)
                        {
                            byte[] pic;
                            string via;
                            if (cand.source == Sources.QQ)
                            {
                                // Rung 1: mid rode along with the search result
                                var mid = cand.album != null ? cand.album.picMid : null;
                                if (string.IsNullOrEmpty(mid))
                                {
                                    // older shape / mid stripped: recover via GetSong (one call)
                                    pic = FetchQqCoverFromSongId(cand.id);
                                }
                                else
                                {
                                    pic = DownloadCover(QqCoverBaseUrl + mid + ".jpg");
                                }
                                if (pic == null) continue;
                                via = "qq";
                            }
                            else
                            {
                                pic = FetchNeteaseCoverFromSongId(cand.id);
                                if (pic == null) continue;
                                via = "netease";
                            }
                            cover = pic;
                            coverSource = via;
                            break;
                        }
                    }

                    // Rung 4) iTunes fallback (2026-10-13 incident: 不在場 absent from both
                    // NetEase and QQ, but iTunes carried it — the source MusicBee's own
                    // artwork provider uses). Keyless; Matcher-gated (duration Δ≤5s when
                    // known — wrong art is worse than no art).
                    if (cover == null)
                    {
                        cover = FetchItunesCover(tags.Title, tags.Artist, tags.Album, tags.DurationSec);
                        if (cover != null) coverSource = "itunes";
                    }

                    // Embed-size guard: URL caps cover most cases, but originals can
                    // still exceed 2 MB (spec: downsample, don't reject) — 1000px JPEG q88.
                    if (cover != null && cover.Length > 2 * 1024 * 1024)
                    {
                        var small = DownsampleCover(cover, 1000, 88);
                        if (small != null)
                        {
                            cover = small;
                            resized = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Artwork backfill search failed for {file}", sourceFileUrl);
                }

                if (cover == null)
                {
                    RecordArtworkMiss(key);
                    Log.Information("Artwork backfill found nothing for {title} / {artist}",
                        tags.Title, tags.Artist);
                    return;
                }

                if (_mbApiInterface.Library_SetArtworkEx(sourceFileUrl, 0, cover))
                {
                    // Field-proven attribution line (spec 2026-10-19)
                    Log.Information("album picture found [source={source} bytes={bytes} resized={resized}] embedded for {file}",
                        coverSource.ToUpperInvariant(), cover.Length, resized, sourceFileUrl);
                    // Force the physical flush; MusicBee otherwise stages the write
                    // and can drop it on restart. Safe no-op when already committed.
                    try { _mbApiInterface.Library_CommitTagsToFile(sourceFileUrl); } catch { }
                    try { _mbApiInterface.MB_RefreshPanels(); } catch { }
                }
                else
                {
                    Log.Warning("Artwork embed rejected by host for {file}", sourceFileUrl);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Artwork backfill crashed for {file}", sourceFileUrl);
            }

            finally
            {
                lock (ArtworkBackfillLock) ArtworkInFlight.Remove(sourceFileUrl);
            }
        }

        private void RecordArtworkMiss(string key)
        {
            lock (ArtworkBackfillLock) ArtworkMissCache[key] = DateTime.UtcNow;
        }

        private void RecordArtworkMissQuiet(string fileUrl)
        {
            // no-op: crashes are logged, not cached (a transient network failure must
            // not pin a 10-minute negative for a song that would match on retry)
        }

        private struct NowPlayingTags
        {
            public string Title;
            public string Artist;
            public string Album;
            public int? DurationSec;
        }

        private NowPlayingTags? GetNowPlayingTagsForArtwork(string sourceFileUrl)
        {
            var title = _mbApiInterface.NowPlaying_GetFileTag(MetaDataType.TrackTitle);
            // Artists = full multi-artist list; fall back to displayed Artist
            var artists = _mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Artists);
            var artist = string.IsNullOrEmpty(artists)
                ? _mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Artist)
                : artists;
            var album = _mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Album);
            if (string.IsNullOrEmpty(album))
                album = _mbApiInterface.Library_GetFileTag(sourceFileUrl, MetaDataType.Album);
            var durMs = _mbApiInterface.NowPlaying_GetDuration();
            int? dur = null;
            if (durMs > 10000) dur = durMs / 1000;
            if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(artist)) return null;
            return new NowPlayingTags
            {
                Title = title,
                Artist = artist,
                Album = album ?? "",
                DurationSec = dur
            };
        }

        /// <summary>
        /// QQ album cover: GetSong returns the song bean incl. Album.Mid/Pmid; the cover
        /// lives on y.gtimg.cn with the size encoded in the path (R800x800). Returns raw
        /// JPEG bytes or null.
        /// </summary>
        private static byte[] FetchQqCoverFromSongId(long songId)
        {
            try
            {
                var api = new QQMusicNativeApi(() => "");
                var songResult = api.GetSong(songId.ToString());
                if (songResult.Code != 0 || songResult.Data == null || songResult.Data.Length == 0)
                {
                    Log.Debug("QQ GetSong for artwork: id {songId} failed (code {code})", songId, songResult.Code);
                    return null;
                }
                var album = songResult.Data[0].Album;
                var pmid = !string.IsNullOrEmpty(album?.Pmid) ? album.Pmid : album?.Mid;
                if (string.IsNullOrEmpty(pmid)) return null;
                return DownloadCover(QqCoverBaseUrl + pmid + ".jpg");
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "QQ GetSong for artwork failed: id {songId}", songId);
                return null;
            }
        }

        /// <summary>
        /// NetEase album picUrl: the search endpoint's album payload is slim (picId only),
        /// so resolve through song/detail (one extra GET). The endpoint requires the
        /// appver cookie — without it, it serves an HTML error page instead of JSON
        /// (field-proven in android-music-meta-updater, spec 2026-10-19); this repo's
        /// earlier probes worked because WebClient tolerates the error body. Both
        /// payload shapes are honored: songs[].album.picUrl (web) and songs[].al.picUrl.
        /// Returns raw JPEG bytes or null.
        /// </summary>
        private static byte[] FetchNeteaseCoverFromSongId(long songId)
        {
            try
            {
                using (var client = new WebClient())
                {
                    client.Headers.Add(HttpRequestHeader.Referer, "http://music.163.com/");
                    client.Headers.Add(HttpRequestHeader.Cookie, "appver=1.5.0.75771;");
                    var json = Encoding.UTF8.GetString(client.DownloadData(
                        "http://music.163.com/api/song/detail?os=pc&ids=[" + songId + "]"));
                    var detail = JsonConvert.DeserializeObject<NeteaseSongDetailResponse>(json);
                    var song0 = detail?.songs != null && detail.songs.Count > 0 ? detail.songs[0] : null;
                    var picUrl = song0?.album?.picUrl ?? song0?.al?.picUrl;
                    if (string.IsNullOrEmpty(picUrl)) return null;
                    // Embed-size cap: original covers run multi-MB (誰許我夢: 3.4 MB
                    // at 1254x1254); 800y800 (~300 KB) matches the QQ path and typical
                    // MusicBee embed sizes. Anything still >2 MB after download is
                    // downsampled by the worker (spec: downsample, don't reject).
                    return DownloadCover(picUrl + "?param=800y800");
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "NetEase song/detail failed for {songId}", songId);
                return null;
            }
        }

        private class ItunesSearchResponse
        {
            public int resultCount;
            public List<ItunesResult> results;
        }

        private class ItunesResult
        {
            public string wrapperType;
            public string trackName;
            public string artistName;
            public string collectionName;
            public string artworkUrl100;
            public int trackTimeMillis;
        }

        /// <summary>
        /// iTunes cover fallback: keyless itunes.apple.com/search (HK storefront —
        /// best Cantopop coverage). Candidates run through the same Matcher ladder;
        /// artwork URL upscaled to 1200x1200bb per user preference. JPEG bytes or null.
        /// </summary>
        private static byte[] FetchItunesCover(string title, string artist, string album, int? durationSec)
        {
            try
            {
                using (var client = new WebClient())
                {
                    var url = "https://itunes.apple.com/search?media=music&entity=song&limit=20&country=HK&term=" +
                              Uri.EscapeDataString((title + " " + artist).Trim());
                    Log.Debug("iTunes artwork search: {title} / {artist}", title, artist);
                    var body = Encoding.UTF8.GetString(client.DownloadData(url));
                    var resp = JsonConvert.DeserializeObject<ItunesSearchResponse>(body);
                    var tracks = (resp?.results ?? new List<ItunesResult>())
                        .Where(r => r.wrapperType == "track")
                        .ToList();
                    Log.Debug("iTunes artwork search: {count} result(s)", tracks.Count);
                    if (tracks.Count == 0) return null;

                    var songs = tracks.Select(r => new SearchResultSong
                    {
                        name = r.trackName,
                        id = 0,
                        artists = SplitItunesArtists(r.artistName).Select(a => new SearchResultArtist { name = a }).ToList(),
                        album = new SearchResultAlbum { name = r.collectionName },
                        durationSec = r.trackTimeMillis > 0 ? r.trackTimeMillis / 1000 : (int?)null,
                        source = Sources.NetEase
                    }).ToList();

                    var library = new TrackQuery(title, artist, album, durationSec);
                    var best = Matcher.BestMatch(library, songs);
                    if (best == null)
                    {
                        Log.Debug("iTunes artwork: no acceptable candidate for {title} / {artist}", title, artist);
                        return null;
                    }
                    var art = tracks[songs.IndexOf(best)].artworkUrl100;
                    if (string.IsNullOrEmpty(art)) return null;
                    // Apple's URL is size-parameterized (.../100x100bb.jpg); swap to 1200x1200.
                    var big = Regex.Replace(art, "/\\d+x\\d+bb\\.", "/1200x1200bb.");
                    return DownloadCover(big);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "iTunes artwork search failed for {title} / {artist}", title, artist);
                return null;
            }
        }

        /// <summary>iTunes artist strings use "A & B" for features; split on &amp; and commas for artist-set matching.</summary>
        private static List<string> SplitItunesArtists(string artistName)
        {
            if (string.IsNullOrEmpty(artistName))
                return new List<string>();
            return artistName.Split(new[] { " & ", "&", "; ", ";", "," }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        }

        private static byte[] DownloadCover(string url)
        {
            try
            {
                using (var client = new WebClient())
                {
                    client.Headers.Add(HttpRequestHeader.Referer, "http://y.qq.com/");
                    var bytes = client.DownloadData(url);
                    if (bytes == null || bytes.Length < 100) return null; // empty/error payload guard
                    if (bytes.Length > 10 * 1024 * 1024) return null;   // sanity ceiling 10 MB
                    return bytes;
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Cover download failed: {url}", url);
                return null;
            }
        }

        private static string ArtworkCacheKey(string artist, string title)
        {
            return (artist ?? "").Trim().ToLowerInvariant() + "|" + (title ?? "").Trim().ToLowerInvariant();
        }

        private class NeteaseSongDetailResponse
        {
            public List<NeteaseSongDetailSong> songs;
        }

        private class NeteaseSongDetailSong
        {
            public NeteaseSongDetailAlbum album; // web payload shape
            public NeteaseSongDetailAlbum al;    // app payload shape (android-music-meta-updater spec)
        }

        private class NeteaseSongDetailAlbum
        {
            public string picUrl;
        }

        /// <summary>
        /// Downsampler for oversized embeds (spec 2026-10-19: >2 MB → ~1000px JPEG q88;
        /// real case 可惜不是你 2.69 MB → 85 KB). Uses GDI+ (System.Drawing is already
        /// referenced by the plugin — no new dependency). Returns null on any failure,
        /// in which case the caller keeps the original bytes rather than losing the art.
        /// </summary>
        private static byte[] DownsampleCover(byte[] jpeg, int maxEdge, int quality)
        {
            try
            {
                using (var msIn = new System.IO.MemoryStream(jpeg))
                using (var img = System.Drawing.Image.FromStream(msIn))
                {
                    int w = img.Width, h = img.Height;
                    if (w > maxEdge || h > maxEdge)
                    {
                        double scale = Math.Min((double)maxEdge / w, (double)maxEdge / h);
                        w = Math.Max(1, (int)Math.Round(w * scale));
                        h = Math.Max(1, (int)Math.Round(h * scale));
                    }
                    var codec = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders()
                        .First(c => c.MimeType == "image/jpeg");
                    var eps = new System.Drawing.Imaging.EncoderParameters(1);
                    eps.Param[0] = new System.Drawing.Imaging.EncoderParameter(
                        System.Drawing.Imaging.Encoder.Quality, (long)quality);
                    using (var bmp = new System.Drawing.Bitmap(img, w, h))
                    using (var msOut = new System.IO.MemoryStream())
                    {
                        bmp.Save(msOut, codec, eps);
                        return msOut.ToArray();
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Cover downsample failed — keeping original bytes");
                return null;
            }
        }
    }
}
