using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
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
                try
                {
                    // 1) Custom10 netease= pin bypasses search (same contract as lyrics)
                    var pin = TryParseNeteaseURL(
                        _mbApiInterface.Library_GetFileTag(sourceFileUrl, MetaDataType.Custom10)
                        ?? _mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Custom10));
                    if (pin != 0)
                    {
                        cover = FetchNeteaseCoverFromSongId(pin);
                        if (cover != null) coverSource = "netease-pin";
                    }

                    // 2) Matcher ladder over the same combined NetEase+QQ search
                    if (cover == null)
                    {
                        var results = QueryBestMatch(tags.Title, tags.Artist, tags.Album, tags.DurationSec);
                        if (results.Count == 0)
                        {
                            RecordArtworkMiss(key);
                            return;
                        }

                        foreach (var cand in results)
                        {
                            byte[] pic;
                            string via;
                            if (cand.source == Sources.QQ)
                            {
                                pic = FetchQqCoverFromSongId(cand.id);
                                if (pic == null) continue;
                                via = "qq";
                            }
                            else
                            {
                                pic = FetchNeteaseCoverFromSongId(cand.id);
                                via = "netease";
                            }
                            if (pic == null) continue;
                            cover = pic;
                            coverSource = via;
                            break;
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
                    Log.Information("Artwork embedded ({source}, {bytes} bytes) for {file}",
                        coverSource, cover.Length, sourceFileUrl);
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
        /// so resolve through song/detail (one extra GET). Returns raw JPEG bytes or null.
        /// </summary>
        private static byte[] FetchNeteaseCoverFromSongId(long songId)
        {
            try
            {
                using (var client = new WebClient())
                {
                    client.Headers.Add(HttpRequestHeader.Referer, "http://music.163.com/");
                    var json = Encoding.UTF8.GetString(client.DownloadData(
                        "http://music.163.com/api/song/detail?os=pc&ids=[" + songId + "]"));
                    var detail = JsonConvert.DeserializeObject<NeteaseSongDetailResponse>(json);
                    var picUrl = detail?.songs?[0]?.album?.picUrl;
                    if (string.IsNullOrEmpty(picUrl)) return null;
                    // Embed-size cap: original covers run multi-MB (誰許我夢: 3.4 MB
                    // at 1254x1254); 800y800 (~300 KB) matches the QQ path and typical
                    // MusicBee embed sizes.
                    return DownloadCover(picUrl + "?param=800y800");
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "NetEase song/detail failed for {songId}", songId);
                return null;
            }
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
            public NeteaseSongDetailAlbum album;
        }

        private class NeteaseSongDetailAlbum
        {
            public string picUrl;
        }
    }
}
