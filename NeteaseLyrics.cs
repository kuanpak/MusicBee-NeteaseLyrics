using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Specialized;
using System.Net;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using System.Text.RegularExpressions;
using F23.StringSimilarity;
using F23.StringSimilarity.Interfaces;
using ToolGood.Words;
using Serilog;
using MusicLyricApp.Api.Music;
using MusicBeePlugin.Models;

namespace MusicBeePlugin
{
    public class NeteaseConfig
    {
        public enum OutputFormat
        {
            Original = 0,
            Both = 1,
            Translation = 2
        }

        public OutputFormat format { get; set; } = OutputFormat.Both;
        public bool fuzzy { get; set; } = false;

        public bool convertToTradChinese { get; set; } = false;
        public bool convertToSCForSearching { get; set; } = false;
        public bool fallbackLrclib { get; set; } = true;
        public bool fallbackKugou { get; set; } = true;
        public bool fallbackKuwo { get; set; } = true;
        public bool fallbackMigu { get; set; } = true;
        public bool fallbackLrcApi { get; set; } = false; // default-off: third-party instance, SPOF/legality gray (ADR-0006)
        public bool embedArtwork { get; set; } = false; // default-off: rewrites media files (ADR-0007)
    }

    public partial class Plugin
    {
        private const string ProviderName = "Netease Cloud Music(网易云音乐)";
        private const string ConfigFilename = "netease_config";
        private const string NoTranslateFilename = "netease_notranslate";
        private NeteaseConfig _config = new NeteaseConfig();
        private ComboBox _formatComboBox = null;
        private CheckBox _fuzzyCheckBox = null;
        private CheckBox _fallbackLrclibCheckBox = null;
        private CheckBox _fallbackKugouCheckBox = null;
        private CheckBox _fallbackKuwoCheckBox = null;
        private CheckBox _fallbackMiguCheckBox = null;
        private CheckBox _fallbackLrcApiCheckBox = null;
        private CheckBox _embedArtworkCheckBox = null;
        private CheckBox _convertToTradCheckBox = null;
        private CheckBox _convertToSCForSearchingCheckBox = null;

        private MusicBeeApiInterface _mbApiInterface;
        private readonly PluginInfo _about = new PluginInfo();

        // ReSharper disable once UnusedMember.Global
        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            var versions = Assembly.GetExecutingAssembly().GetName().Version.ToString().Split('.');

            
    
            _mbApiInterface = new MusicBeeApiInterface();
            _mbApiInterface.Initialise(apiInterfacePtr);
            _about.PluginInfoVersion = PluginInfoVersion;
            _about.Name = "Netease Lyrics (Jacky ver)";
            _about.Description = " A plugin to retrieve lyrics from Netease Cloud Music.(从网易云音乐获取歌词的插件。)";
            _about.Author = "Charlie Jiang";
            _about.TargetApplication = "";   // current only applies to artwork, lyrics or instant messenger name that appears in the provider drop down selector or target Instant Messenger
            _about.Type = PluginType.LyricsRetrieval;
            _about.VersionMajor = short.Parse(versions[0]);  // your plugin version
            _about.VersionMinor = short.Parse(versions[1]);
            _about.Revision = short.Parse(versions[2]);
            _about.MinInterfaceVersion = MinInterfaceVersion;
            _about.MinApiRevision = MinApiRevision;
            _about.ReceiveNotifications = (ReceiveNotificationFlags.DownloadEvents | ReceiveNotificationFlags.PlayerEvents);
            _about.ConfigurationPanelHeight = 340;   // height in pixels that musicbee should reserve in a panel for config settings. When set, a handle to an empty panel will be passed to the Configure function. 9 rows: combo(0) + 8 checkboxes at 50..290 + ~30px checkbox height + DPI headroom

            Log.Logger = new LoggerConfiguration()
                                .MinimumLevel.Debug()
                                .WriteTo.File(path: Path.Combine(_mbApiInterface.Setting_GetPersistentStoragePath(), "netease-.log"),
                                                rollingInterval: RollingInterval.Day)
                                .Destructure.With<IncludePublicFieldsPolicy>()
                                .CreateLogger();

            Log.Information("Initializing Netease Plugin. StoragePath: {StoragePath}", _mbApiInterface.Setting_GetPersistentStoragePath());

            string noTranslatePath = Path.Combine(_mbApiInterface.Setting_GetPersistentStoragePath(), NoTranslateFilename);
            string configPath = Path.Combine(_mbApiInterface.Setting_GetPersistentStoragePath(), ConfigFilename);
            if (File.Exists(configPath))
            {
                try
                {
                    _config = JsonConvert.DeserializeObject<NeteaseConfig>(File.ReadAllText(configPath, Encoding.UTF8));
                }
                catch (Exception ex)
                {
                    _mbApiInterface.MB_Trace("[NeteaseMusic] Failed to load config" + ex);
                }
            }
            if (File.Exists(noTranslatePath))
            {
                File.Delete(noTranslatePath);
                _config.format = NeteaseConfig.OutputFormat.Original;
                SaveSettingsInternal();
            }

            return _about;
        }

        // ReSharper disable once UnusedMember.Global
        public bool Configure(IntPtr panelHandle)
        {
            if (panelHandle == IntPtr.Zero) return false;
            var configPanel = (Panel)Control.FromHandle(panelHandle);
            // Components are automatically disposed when this is called.
            configPanel.Controls.Clear();

            // MB_AddPanel doesn't skin the component correctly either
            //_formatComboBox = (ComboBox)_mbApiInterface.MB_AddPanel(null, PluginPanelDock.ComboBox);
            _formatComboBox = new ComboBox();
            _formatComboBox.DropDownStyle = ComboBoxStyle.DropDownList;
            _formatComboBox.Items.Add("Only original text");
            _formatComboBox.Items.Add("Original text and translation");
            _formatComboBox.Items.Add("Only translation");
            _formatComboBox.AutoSize = true;
            _formatComboBox.Location = new Point(0, 0);
            _formatComboBox.Width = 300;
            _formatComboBox.SelectedIndex = (int)_config.format;
            configPanel.Controls.Add(_formatComboBox);

            _fuzzyCheckBox = new CheckBox();
            _fuzzyCheckBox.Text = "Fuzzy matching (Don't double check match and use first result directly)";
            _fuzzyCheckBox.Location = new Point(0, 50);
            _fuzzyCheckBox.Checked = _config.fuzzy;
            _fuzzyCheckBox.AutoSize = true;
            configPanel.Controls.Add(_fuzzyCheckBox);

            _convertToTradCheckBox = new CheckBox();
            _convertToTradCheckBox.Text = "Convert to Traditional Chinese";
            _convertToTradCheckBox.Location = new Point(0, 80);
            _convertToTradCheckBox.Checked = _config.convertToTradChinese;
            _convertToTradCheckBox.AutoSize = true;
            configPanel.Controls.Add(_convertToTradCheckBox);

            _convertToSCForSearchingCheckBox = new CheckBox();
            _convertToSCForSearchingCheckBox.Text = "Convert to Simplified Chinese for searching";
            _convertToSCForSearchingCheckBox.Location = new Point(0, 110);
            _convertToSCForSearchingCheckBox.Checked = _config.convertToSCForSearching;
            _convertToSCForSearchingCheckBox.AutoSize = true;
            configPanel.Controls.Add(_convertToSCForSearchingCheckBox);
            _fallbackLrclibCheckBox = new CheckBox();
            _fallbackLrclibCheckBox.Text = "Search lrclib.net when NetEase/QQ find nothing";
            _fallbackLrclibCheckBox.Location = new Point(0, 140);
            _fallbackLrclibCheckBox.Checked = _config.fallbackLrclib;
            _fallbackLrclibCheckBox.AutoSize = true;
            configPanel.Controls.Add(_fallbackLrclibCheckBox);
            _fallbackKugouCheckBox = new CheckBox();
            _fallbackKugouCheckBox.Text = "Search KuGou when NetEase/QQ find nothing";
            _fallbackKugouCheckBox.Location = new Point(0, 170);
            _fallbackKugouCheckBox.Checked = _config.fallbackKugou;
            _fallbackKugouCheckBox.AutoSize = true;
            configPanel.Controls.Add(_fallbackKugouCheckBox);
            _fallbackKuwoCheckBox = new CheckBox();
            _fallbackKuwoCheckBox.Text = "Search KuWo when NetEase/QQ find nothing";
            _fallbackKuwoCheckBox.Location = new Point(0, 200);
            _fallbackKuwoCheckBox.Checked = _config.fallbackKuwo;
            _fallbackKuwoCheckBox.AutoSize = true;
            configPanel.Controls.Add(_fallbackKuwoCheckBox);
            _fallbackMiguCheckBox = new CheckBox();
            _fallbackMiguCheckBox.Text = "Search MiGu when NetEase/QQ find nothing";
            _fallbackMiguCheckBox.Location = new Point(0, 230);
            _fallbackMiguCheckBox.Checked = _config.fallbackMigu;
            _fallbackMiguCheckBox.AutoSize = true;
            configPanel.Controls.Add(_fallbackMiguCheckBox);
            _fallbackLrcApiCheckBox = new CheckBox();
            _fallbackLrcApiCheckBox.Text = "Search LrcAPI (Apple-TTML corpus, third-party)";
            _fallbackLrcApiCheckBox.Location = new Point(0, 260);
            _fallbackLrcApiCheckBox.Checked = _config.fallbackLrcApi;
            _fallbackLrcApiCheckBox.AutoSize = true;
            configPanel.Controls.Add(_fallbackLrcApiCheckBox);
            _embedArtworkCheckBox = new CheckBox();
            _embedArtworkCheckBox.Text = "Embed missing album artwork (rewrites the file)";
            _embedArtworkCheckBox.Location = new Point(0, 290);
            _embedArtworkCheckBox.Checked = _config.embedArtwork;
            _embedArtworkCheckBox.AutoSize = true;
            configPanel.Controls.Add(_embedArtworkCheckBox);
            return false;
        }

        // called by MusicBee when the user clicks Apply or Save in the MusicBee Preferences screen.
        // its up to you to figure out whether anything has changed and needs updating
        // ReSharper disable once UnusedMember.Global
        public void SaveSettings()
        {
            if (_formatComboBox.SelectedIndex < 0 || _formatComboBox.SelectedIndex > 2)
                _config.format = NeteaseConfig.OutputFormat.Both;
            else
                _config.format = (NeteaseConfig.OutputFormat)_formatComboBox.SelectedIndex;
            _config.fuzzy = _fuzzyCheckBox.Checked;
            _config.convertToTradChinese = _convertToTradCheckBox.Checked;
            _config.convertToSCForSearching = _convertToSCForSearchingCheckBox.Checked;
            _config.fallbackLrclib = _fallbackLrclibCheckBox.Checked;
            _config.fallbackKugou = _fallbackKugouCheckBox.Checked;
            _config.fallbackKuwo = _fallbackKuwoCheckBox.Checked;
            _config.fallbackMigu = _fallbackMiguCheckBox.Checked;
            _config.fallbackLrcApi = _fallbackLrcApiCheckBox.Checked;
            _config.embedArtwork = _embedArtworkCheckBox.Checked;
            SaveSettingsInternal();
        }

        private void SaveSettingsInternal()
        {
            string configPath = Path.Combine(_mbApiInterface.Setting_GetPersistentStoragePath(), ConfigFilename);
            //MessageBox.Show($"Saving config as {configPath}");
            var json = JsonConvert.SerializeObject(_config);
            File.WriteAllText(configPath, json, Encoding.UTF8);
        }

        // MusicBee is closing the plugin (plugin is being disabled by user or MusicBee is shutting down)
        // ReSharper disable once UnusedMember.Global
        public void Close(PluginCloseReason reason)
        {
            Log.CloseAndFlush();
        }

        // uninstall this plugin - clean up any persisted files
        // ReSharper disable once UnusedMember.Global
        public void Uninstall()
        {
            var dataPath = _mbApiInterface.Setting_GetPersistentStoragePath();
            var p = Path.Combine(dataPath, NoTranslateFilename);
            if (File.Exists(p)) File.Delete(p);
            string configPath = Path.Combine(_mbApiInterface.Setting_GetPersistentStoragePath(), ConfigFilename);
            if (File.Exists(configPath)) File.Delete(configPath);
        }

        // ReSharper disable once UnusedMember.Global
        /// <summary>
        /// Plugin entry method. Triggered by MusicBee for getting lyrics
        /// </summary>
        /// <param name="sourceFileUrl"></param>
        /// <param name="artist"></param>
        /// <param name="trackTitle"></param>
        /// <param name="album"></param>
        /// <param name="synchronisedPreferred"></param>
        /// <param name="provider"></param>
        /// <returns></returns>
        public string RetrieveLyrics(string sourceFileUrl, string artist, string trackTitle, string album,
            bool synchronisedPreferred, string provider)
        {

            try
            {
                // Fallback providers (lrclib/KuGou) query with RAW tags: lrclib does not
                // fold script variants (simplified query for a trad-titled song → 0 hits)
                // and KuGou auto-corrects trad→simp server-side. Capture before the
                // SC-for-searching mutation below (ADR-0006).
                var rawArtist = artist;
                var rawTitle = trackTitle;
                var rawAlbum = album;

                if (_config.convertToSCForSearching)
                {
                    artist = WordsHelper.ToSimplifiedChinese(artist);
                    trackTitle = WordsHelper.ToSimplifiedChinese(trackTitle);
                    album = WordsHelper.ToSimplifiedChinese(album);
                }

                Log.Debug("RetrieveLyrics - {sourceFileUrl} | {artist} | {trackTitle} | {album} | {synchronisedPreferred} | {provider}",
                    sourceFileUrl, artist, trackTitle, album, synchronisedPreferred, provider);

                if (provider != ProviderName) return null;

                var id = 0L;
                var specifiedId = _mbApiInterface.Library_GetFileTag(sourceFileUrl, MetaDataType.Custom10)
                                  ?? _mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Custom10);

                // MusicBee 是纯**，会自动去掉标题内的各种东西
                // 问题在于有些歌曲括号里的内容比歌名还长
                // 所以我们这里手动获取给他加回来
                var realTitle = _mbApiInterface.NowPlaying_GetFileTag(MetaDataType.TrackTitle);
                var realArtist = _mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Artists);

                if (_config.convertToSCForSearching)
                {
                    realTitle = WordsHelper.ToSimplifiedChinese(realTitle);
                }

                Log.Debug("realTitle: {realTitle}, realArtist", realTitle, realArtist);

                id = TryParseNeteaseURL(specifiedId);

                int? dur = null; // seconds; set in the search branch, reused by the fallback exits
                SearchResultSong song = null;
                List<SearchResultSong> searchResult = new List<SearchResultSong>();
                if (id == 0)
                {
                    var durMs = _mbApiInterface.NowPlaying_GetDuration();
                    // NowPlaying_GetDuration returns milliseconds; candidate durations
                    // are seconds. Values > 10000 are unambiguously ms (a >2.7h "seconds"
                    // reading is impossible for a track).
                    if (durMs > 10000) durMs = durMs / 1000;
                    dur = durMs; // method-scope seconds for the fallback tier (both exits)
                    Log.Debug("Library duration for gate: {dur}s", dur);
                    searchResult = QueryBestMatch(realTitle, artist, album, dur);
                    if (searchResult.Count == 0)
                    {
                        var fallbackBody = QueryFallbackLyrics(rawTitle, rawArtist, dur);
                        if (fallbackBody == null) return null;
                        return FinishFallbackBody(fallbackBody, synchronisedPreferred);
                    }
                    Console.Error.WriteLine(string.Join(", ", searchResult));
                    song = searchResult.First();
                    id = searchResult.First().id;
                }
                else
                {
                    song = new SearchResultSong
                    {
                        id = id,
                        source = Sources.NetEase
                    };
                }


                if (id == 0)
                    return null;

                Log.Debug("Song Id: {id}, source: {source}", id, song.source);

                bool IsSynced(LyricResult lr) => lr?.lrc?.lyric != null && lr.lrc.lyric.TrimStart().StartsWith("[");

                // Lyric body preference (adjudicated 2026-08-30, extends ADR-0004):
                //   1. synced body over unsynced
                //   2. translation available over not
                //   3. QQ over NetEase
                // Explore same-song candidates in preference order (QQ first);
                // early-exit on the best achievable body: synced + translation.
                // Unsynced text remains the beats-nothing floor.
                LyricResult lyricResult = null; // final synced result (or null -> unsynced path)
                LyricResult bestUnsynced = null;
                SearchResultSong chosen = null;

                // QQ-first so preference #3 is deterministic under score ties
                var candidatesOrdered = searchResult
                    .OrderByDescending(c => c.source == Sources.QQ)
                    .ToList();

                foreach (var cand in candidatesOrdered)
                {
                    var res = RequestLyric(cand.id, cand);
                    if (res?.lrc?.lyric == null) continue; // fetch failure; try next candidate

                    if (IsCreditsOnlyBody(res.lrc.lyric))
                    {
                        // Credits-only stub (NetEase "[00:00.00-1] 作曲 : X" style): no real
                        // content — treat as empty so the fallback tier can still fire.
                        Log.Debug("Lyric body for {id} is credits-only; skipping.", cand.id);
                        continue;
                    }

                    if (IsSynced(res))
                    {
                        if (lyricResult == null || IsBetterBody(res, lyricResult))
                        {
                            lyricResult = res;
                            chosen = cand;
                        }
                        if (!string.IsNullOrEmpty(res.tlyric?.lyric))
                        {
                            Log.Information("Lyric body selected: {id} ({source}, synced+translation) - best achievable.", cand.id, cand.source);
                            break; // synced + translation cannot be beaten under the preference order
                        }
                    }
                    else if (bestUnsynced == null && !string.IsNullOrEmpty(res.lrc.lyric))
                    {
                        bestUnsynced = res; // unsynced floor
                    }
                }

                if (lyricResult != null)
                {
                    song = chosen;
                    if (string.IsNullOrEmpty(lyricResult.tlyric?.lyric))
                        Log.Information("Lyric body selected: {id} ({source}, synced, no translation found among candidates).", song.id, song.source);
                }
                else if (bestUnsynced != null)
                {
                    // Primary tier has ONLY unsynced text. When the host prefers synced
                    // lyrics, one fallback attempt is worth it: a synced lrclib/KuGou body
                    // outranks unsynced primary text under the ADR-0004 preference order.
                    // An unsynced fallback body never displaces the primary's own.
                    var cleaned = CleanUnsyncedLyric(bestUnsynced.lrc.lyric);
                    if (synchronisedPreferred)
                    {
                        var fbSynced = QueryFallbackLyrics(rawTitle, rawArtist, dur, requireSynced: true);
                        if (fbSynced != null)
                        {
                            Log.Information("Serving fallback synced lyric (primary offered unsynced only).");
                            return FinishFallbackBody(fbSynced, synchronisedPreferred);
                        }
                        Log.Information("Serving cleaned unsynced lyric (no synced body available anywhere).");
                    }
                    if (string.IsNullOrEmpty(cleaned))
                    {
                        Log.Warning("Unsynced body present but nothing usable after cleaning.");
                        return null;
                    }
                    return _config.convertToTradChinese ? TraditionalChineseConverter.Convert(cleaned) : cleaned;
                }
                else
                {
                    // All same-song bodies empty at NetEase+QQ (-1901 etc.): the last
                    // serve-nothing state — consult the fallback tier (ADR-0006).
                    var fallbackBody = QueryFallbackLyrics(rawTitle, rawArtist, dur);
                    if (fallbackBody == null)
                    {
                        Log.Warning("Lyric fetch failed: no body at all for {title} / {artist}.", realTitle, artist);
                        return null;
                    }
                    return FinishFallbackBody(fallbackBody, synchronisedPreferred);
                }

                if (_config.convertToTradChinese)
                {
                    lyricResult.lrc.lyric = TraditionalChineseConverter.Convert(lyricResult.lrc.lyric);
                    if (lyricResult.tlyric?.lyric != null)
                    {
                        lyricResult.tlyric.lyric = TraditionalChineseConverter.Convert(lyricResult.tlyric.lyric);
                    }
                }

                if (lyricResult.tlyric?.lyric == null || _config.format == NeteaseConfig.OutputFormat.Original)
                    return lyricResult.lrc.lyric; // No need to process translation

                if (_config.format == NeteaseConfig.OutputFormat.Translation)
                    return lyricResult.tlyric?.lyric ?? lyricResult.lrc.lyric;
                // translation
                return LyricProcessor.InjectTranslation(lyricResult.lrc.lyric, lyricResult.tlyric.lyric);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "RetrieveLyrics failed: {errMsg}.", ex.Message);
                throw;
            }
        }

        public SearchResultSong QueryWithFeatRemoved(string trackTitle, string artist)
        {
            var ret = Query(trackTitle, artist);
            if (ret != null) return ret;

            ret = Query(RemoveLeadingNumber(RemoveFeat(trackTitle)), artist);
            return ret;
        }

        public SearchResultSong Query(string trackTitle, string artist)
        {
            var ret = Query(trackTitle + " " + artist)?.result?.songs?.Where(rst =>
                _config.fuzzy || string.Equals(GetFirstSeq(RemoveLeadingNumber(rst.name)), GetFirstSeq(trackTitle),
                    StringComparison.OrdinalIgnoreCase)).ToList();
            if (ret != null && ret.Count > 0) return ret[0];

            ret = Query(trackTitle)?.result?.songs?.Where(rst =>
                _config.fuzzy || string.Equals(GetFirstSeq(RemoveLeadingNumber(rst.name)), GetFirstSeq(trackTitle),
                    StringComparison.OrdinalIgnoreCase)).ToList();
            return ret != null && ret.Count > 0 ? ret[0] : null;
        }

        public static double Similarity(INormalizedStringSimilarity algorithm, SearchResultSong song, string trackTitle, string artist, string album)
        {
            string artistNameLower = artist.ToLower();
            double result = 0;
            // caclulate similarity for multiple artists
            double artistSimilarity = 0;
            if (song.artists.Count > 0)
            {
                foreach (var songartist in song.artists)
                {
                    string simplifiedArtist = WordsHelper.ToSimplifiedChinese(songartist.name.ToLower());
                    if (artistNameLower.Contains(simplifiedArtist) || simplifiedArtist.Contains(artistNameLower))
                    {
                        artistSimilarity += Math.Max(0.9, algorithm.Similarity(simplifiedArtist, artistNameLower));
                    }
                    else
                        artistSimilarity += algorithm.Similarity(simplifiedArtist, artistNameLower);
                }
                artistSimilarity = Math.Min(1, artistSimilarity);
            }



            var r = artistSimilarity * 0.35 +
                    algorithm.Similarity(song.album.name, album) * 0.1 +
                    algorithm.Similarity(song.name.ToLower(), trackTitle.ToLower()) * 0.55;
            result = Math.Max(result, r);

            Log.Debug("Similarity. Result={result} {@song}", result, song, trackTitle, artist, album);

            return result;
        }

        // Ranks candidates with the Matcher two-pass ladder (docs/adr/0001..0003).
        // Returns a list so RetrieveLyrics can fall back to the second result when
        // the first lyric body turns out empty/unsynced.
        public List<SearchResultSong> QueryBestMatch(string trackTitle, string artist, string album, int? durationSeconds = null)
        {
            var candidates = (Query($"{trackTitle} {artist} {album}")?.result?.songs
                ?.Concat(Query(trackTitle)?.result?.songs ?? Enumerable.Empty<SearchResultSong>())
                ?? Enumerable.Empty<SearchResultSong>())
                .GroupBy(c => c.id).Select(g => g.First()) // dedupe by catalog id
                .ToList();

            var library = new TrackQuery(trackTitle, artist, album, durationSeconds);

            var best = Matcher.BestMatch(library, candidates);
            if (best == null) return new List<SearchResultSong>();

            // Fallback pool = the chosen song only, plus its same-song alternates
            // (other provider's copy). Different songs at lower scores are NOT
            // fallbacks - serving them after a -1901 is how wrong lyrics leak in
            // (2026-08-28 incident: Forward 最后旅程 fell back to a 0.65
            // user-uploaded cover from a different artist).
            var ranked = candidates
                .Where(c => ReferenceEquals(c, best) || Matcher.IsSameSong(best, c))
                .OrderByDescending(c => Matcher.Score(library, c))
                .ToList();
            ranked.Remove(best);
            ranked.Insert(0, best);
            return ranked;
        }

        // ---- Fallback tier (ADR-0006): lrclib + KuGou, consulted only after the
        // NetEase+QQ ladder serves nothing. Raw (unconverted) tags in; LRC body out. ----

        private static readonly Dictionary<string, DateTime> FallbackMissCache = new Dictionary<string, DateTime>();
        private static readonly object FallbackLock = new object();
        private static readonly TimeSpan FallbackMissTtl = TimeSpan.FromMinutes(10);

        private static string FallbackCacheKey(string title, string artist)
        {
            return (artist ?? "").Trim().ToLowerInvariant() + "|" + (title ?? "").Trim().ToLowerInvariant();
        }

        /// <summary>
        /// Query lrclib then KuGou (both config-gated, both fallback-tier). Returns a
        /// synced LRC body, an unsynced plain body (rendered via the ADR-0004 floor),
        /// or null. Candidates from each provider run through the same Matcher ladder
        /// as NetEase/QQ results; the ladder's exact tier (normalized title + artist
        /// set equality) tolerates duration divergence like the 271s-tag vs 294s-record
        /// case documented in docs/synced-lyrics-source-research.md. In requireSynced
        /// mode (primary tier served unsynced only) unsynced fallback bodies count as
        /// misses and the miss-cache is not written.
        /// </summary>
        private string QueryFallbackLyrics(string title, string artist, int? durationSeconds, bool requireSynced = false)
        {
            var key = FallbackCacheKey(title, artist);
            lock (FallbackLock)
            {
                DateTime missAt;
                if (FallbackMissCache.TryGetValue(key, out missAt) && DateTime.UtcNow - missAt < FallbackMissTtl)
                    return null; // recent negative result; don't re-probe within the session
                FallbackMissCache.Remove(key);
            }

            var library = new TrackQuery(title, artist, null, durationSeconds);
            string body = null;
            string bodySource = null;
            bool unsynced = false;

            if (_config.fallbackLrclib)
            {
                // /api/get fast path (exact match, ±2s gate): correct when tags are clean;
                // 404s on tag/record duration divergence — fall through to /api/search.
                var direct = FallbackLyricApis.LrclibGet(title, artist, durationSeconds ?? 0);
                var records = direct != null
                    ? new List<FallbackLyricApis.LrclibRecord> { direct }
                    : FallbackLyricApis.LrclibSearch(title, artist);
                var songs = records
                    .Where(r => !r.instrumental)
                    .Select(r => new SearchResultSong
                    {
                        name = r.trackName,
                        id = r.id,
                        artists = SplitLrclibArtists(r.artistName).Select(a => new SearchResultArtist { name = a }).ToList(),
                        album = new SearchResultAlbum { name = r.albumName },
                        durationSec = r.duration > 0 ? (int)r.duration : (int?)null,
                        source = Sources.Lrclib
                    })
                    .ToList();
                var hit = songs.Count > 0 ? Matcher.BestMatch(library, songs) : null;
                if (hit != null)
                {
                    var record = records[songs.IndexOf(hit)];
                    if (!string.IsNullOrEmpty(record.syncedLyrics))
                    {
                        body = record.syncedLyrics;
                        bodySource = "lrclib";
                    }
                    else if (!requireSynced && !string.IsNullOrEmpty(record.plainLyrics))
                    {
                        body = record.plainLyrics;
                        bodySource = "lrclib";
                        unsynced = true;
                    }
                }
            }

            if (body == null && _config.fallbackKugou)
            {
                var keyword = BuildKugouKeyword(artist, title);
                var cands = FallbackLyricApis.KugouLyricSearch(keyword, (durationSeconds ?? 0) * 1000);
                var songs = cands.Select(c => new SearchResultSong
                {
                    name = c.song,
                    id = 0, // lyric-download id/accesskey live on the parallel candidate list
                    artists = SplitKugouSingers(c.singer).Select(s => new SearchResultArtist { name = s }).ToList(),
                    durationSec = c.duration > 0 ? c.duration / 1000 : (int?)null,
                    source = Sources.KuGou
                }).ToList();
                var kgBest = songs.Count > 0 ? Matcher.BestMatch(library, songs) : null;
                if (kgBest != null)
                {
                    var idx = songs.IndexOf(kgBest);
                    var cand = idx >= 0 ? cands[idx] : null;
                    if (cand != null)
                    {
                        int ct;
                        var lrc = FallbackLyricApis.KugouDownloadLrc(cand.id, cand.accesskey, out ct);
                        if (ct == 1 && !string.IsNullOrEmpty(lrc)) { body = lrc; bodySource = "KuGou"; }
                        else if (ct == 2 && !requireSynced && !string.IsNullOrEmpty(lrc)) { body = lrc; bodySource = "KuGou"; unsynced = true; }
                    }
                }
            }


            if (body == null && _config.fallbackKuwo)
            {
                var cands = FallbackLyricApis.KuwoSearch(BuildKugouKeyword(artist, title));
                var songs = cands.Select(c => new SearchResultSong
                {
                    name = c.SONGNAME,
                    id = 0,
                    artists = SplitKugouSingers(c.ARTIST ?? "").Select(s => new SearchResultArtist { name = s }).ToList(),
                    album = new SearchResultAlbum { name = c.ALBUM },
                    durationSec = int.TryParse(c.DURATION, out var d) ? d : (int?)null,
                    source = Sources.KuWo
                }).ToList();
                var kwBest = songs.Count > 0 ? Matcher.BestMatch(library, songs) : null;
                if (kwBest != null)
                {
                    var idx = songs.IndexOf(kwBest);
                    var cand = idx >= 0 ? cands[idx] : null;
                    if (cand != null && !string.IsNullOrEmpty(cand.DC_TARGETID))
                    {
                        var lrc = FallbackLyricApis.KuwoLyric(cand.DC_TARGETID);
                        if (!string.IsNullOrEmpty(lrc)) { body = lrc; bodySource = "KuWo"; }
                    }
                }
            }

            if (body == null && _config.fallbackMigu)
            {
                // MiGu punishes romanized artist + CJK title (returns western noise);
                // query as {title} {CJK-artist} or title-only when artist is pure-ASCII.
                var keyword = BuildMiguKeyword(artist, title);
                var cands = FallbackLyricApis.MiguSearch(keyword);
                var songs = cands.Where(c => !string.IsNullOrEmpty(c.lyricUrl)).Select(c => new SearchResultSong
                {
                    name = c.name,
                    id = 0,
                    artists = (c.singers ?? new List<FallbackLyricApis.MiguSinger>()).Select(s => new SearchResultArtist { name = s.name }).ToList(),
                    album = new SearchResultAlbum { name = (c.albums ?? new List<FallbackLyricApis.MiguAlbum>()).FirstOrDefault()?.name },
                    durationSec = c.duration > 0 ? c.duration / 1000 : (int?)null, // raw JSON is ms
                    source = Sources.MiGu
                }).ToList();
                var mgBest = songs.Count > 0 ? Matcher.BestMatch(library, songs) : null;
                if (mgBest != null)
                {
                    var idx = songs.IndexOf(mgBest);
                    var cand = idx >= 0 ? cands[idx] : null;
                    if (cand != null)
                    {
                        var lrc = FallbackLyricApis.MiguLyric(cand.lyricUrl);
                        if (!string.IsNullOrEmpty(lrc)) { body = lrc; bodySource = "MiGu"; }
                    }
                }
            }

            if (body == null && _config.fallbackLrcApi)
            {
                // Fuzzy server-side matcher (demo: title=一杯 returns wrong RubberBand song);
                // all candidates go through Matcher so the wrong-song leak is impossible.
                var records = FallbackLyricApis.LrcApiSearch(title, artist);
                var songs = records
                    .Where(r => !string.IsNullOrEmpty(r.lrc))
                    .Select(r => new SearchResultSong
                    {
                        name = r.title,
                        id = long.TryParse(r.id, out var rid) ? rid : 0,
                        artists = SplitKugouSingers(r.artist ?? "").Select(s => new SearchResultArtist { name = s }).ToList(),
                        album = new SearchResultAlbum { name = r.album },
                        durationSec = r.duration > 0 ? (int)r.duration : (int?)null,
                        source = Sources.LrcApi
                    }).ToList();
                var hit = songs.Count > 0 ? Matcher.BestMatch(library, songs) : null;
                if (hit != null)
                {
                    var record = records[songs.IndexOf(hit)];
                    body = record.lrc;
                    bodySource = "LrcAPI";
                }
            }

            if (body == null)
            {
                Log.Information("Fallback tier found nothing{mode} for {title} / {artist}",
                    requireSynced ? " (synced only)" : "", title, artist);
                // requireSynced misses must not poison the cache: an unsynced body
                // may legitimately serve later at the all-empty exit.
                if (!requireSynced)
                    lock (FallbackLock) { FallbackMissCache[key] = DateTime.UtcNow; }
                return null;
            }

            Log.Information("Fallback lyric served: {source} ({sync}) for {title} / {artist}",
                bodySource, unsynced ? "unsynced" : "synced", title, artist);
            return body;
        }

        /// <summary>lrclib candidates never carry multiple artists per record; split on the separators lrclib itself uses.</summary>
        public static List<string> SplitLrclibArtists(string artistName)
        {
            return string.IsNullOrEmpty(artistName)
                ? new List<string>()
                : artistName.Split(new[] { "; ", ";", "、", "/", "," }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        }

        /// <summary>KuGou keyword: full artist list joined "、", then " - ", then title. Partial artists 404.</summary>
        public static string BuildKugouKeyword(string artist, string title)
        {
            return artist.Trim() + " - " + title.Trim();
        }

        /// <summary>KuGou-style keyword builder for MiGu: <artist> - <title>. MiGu punishes romanized artist + CJK title (returns western noise) - drop the artist when it is pure-ASCII and the title is CJK so the same call yields a clean CJK-only result.</summary>
        public static string BuildMiguKeyword(string artist, string title)
        {
            var hasCjk = !string.IsNullOrEmpty(title) && title.Any(c => c >= 0x3000);
            var artistAscii = !string.IsNullOrEmpty(artist) && artist.All(c => c < 0x80);
            if (hasCjk && artistAscii) return title.Trim();
            return artist.Trim() + " - " + title.Trim();
        }

        public static List<string> SplitKugouSingers(string singer)
        {
            return string.IsNullOrEmpty(singer)
                ? new List<string>()
                : singer.Split(new[] { "/", "、", ";", ",", "，" }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        }


        /// <summary>
        /// True when a timestamped LRC body carries no real content: every line is
        /// credit metadata (作词/作曲/编曲…, the NetEase "[00:00.00-1] 作曲 : X" stub),
        /// or a bare time tag. Such a body renders as a near-empty panel in MusicBee
        /// and must be treated as empty so the ADR-0006 fallback tier still fires
        /// (2026-11-08 incident: 附属蓝图 Kudos Lam — NetEase served only credits).
        /// Keyword match is prefix + "词"|"曲"|"：" style tokens so real lines starting
        /// with 曲/词 characters (曲折…, 词穷…) are not misclassified.
        /// </summary>
        public static bool IsCreditsOnlyBody(string lyric)
        {
            if (string.IsNullOrWhiteSpace(lyric)) return false;

            var sawTimestampedLine = false;
            foreach (var rawLine in lyric.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0) continue;

                // strip leading [mm:ss.xx] (or [mm:ss.xx-1]) tags — possibly several
                var content = line;
                while (content.StartsWith("["))
                {
                    var close = content.IndexOf(']');
                    if (close < 0) break;
                    var tag = content.Substring(1, close - 1);
                    // a time tag: digits, ':', '.', '-', and no letters/CJK
                    var isTimeTag = tag.Length > 0 && tag.IndexOfAny(new[] { ':', '.', '-' }) >= 0
                                    && !tag.Any(char.IsLetter);
                    if (!isTimeTag) break;
                    content = content.Substring(close + 1).TrimStart();
                    sawTimestampedLine = true;
                }
                if (content.Length == 0) continue; // bare tag line: no content

                if (!IsCreditLine(content))
                    return false; // found real content -> not credits-only
            }

            // A synced body whose only content is credit metadata (or nothing at
            // all): contentless. Plain unsynced text (no time tags) is NOT judged
            // here — the unsynced floor owns it.
            return sawTimestampedLine;
        }

        private static readonly string[] CreditKeywords =
        {
            "作词", "作詞", "作曲", "编曲", "編曲", "监制", "監製", "制作人", "製作人",
            "制作人", "和声", "和聲", "录音", "錄音", "混音", "母带", "母帶", "发行", "發行",
            "出品", "歌词", "歌詞", "翻译", "翻譯", "OP :", "OP:", "SP :", "SP:",
            "Vocals", "Guitar", "Bass", "Drums", "Keys", "Producer", "Arranged",
            "Composed", "Lyrics", "Mixed", "Mastered", "Written"
        };

        private static bool IsCreditLine(string content)
        {
            foreach (var kw in CreditKeywords)
            {
                if (content.StartsWith(kw)) return true;
                // "作曲 : X" / "作词:X" / " 作曲：X" — separator before keyword with leading space only
                var idx = content.IndexOf(kw);
                if (idx > 0 && idx <= 4)
                {
                    var prefix = content.Substring(0, idx);
                    if (prefix.Trim().Length == 0) return true;
                }
            }
            return false;
        }
        /// <summary>
        /// Post-process a fallback body per ADR-0004 mapping: TC conversion when
        /// configured; unsynced bodies are returned as plain text (MusicBee renders
        /// them as static lyrics — no QQ-style preamble cleaning needed).
        /// </summary>
        private string FinishFallbackBody(string body, bool synchronisedPreferred)
        {
            if (string.IsNullOrEmpty(body)) return null;
            if (_config.convertToTradChinese)
                body = TraditionalChineseConverter.Convert(body);
            return body;
        }

        /// <summary>
        /// Queries songs from QQ Music and Netease Cloud Music based on the given search string.
        /// Combines results from both sources into a single SearchResult object.
        /// </summary>
        /// <param name="s">The search string (e.g., song title, artist, or album).</param>
        /// <returns>A SearchResult object containing the combined results from QQ Music and Netease Cloud Music.</returns>
        public static SearchResult Query(string s)
        {
            SearchResult result = null;

            // Query QQ Music API (primary signed musics.fcg, fallback musicu Lite; unified Song[])
            QQMusicNativeApi qqApi = new QQMusicNativeApi(() => "");
            var qqSongs = qqApi.Search(s);
            if (qqSongs.Length == 0)
            {
                Log.Warning("QQ search returned no songs (signed + musicu Lite both empty) for {query}", s);
            }
            else
            {
                if (result == null)
                {
                    result = new SearchResult();
                    result.result = new SearchResultResult();
                    result.result.songs = new List<SearchResultSong>();
                }

                foreach (var song in qqSongs)
                {
                    var resultSong = new SearchResultSong
                    {
                        name = song.Title,
                        id = Convert.ToInt64(song.Id),
                        artists = song.Singer.Select(singer => new SearchResultArtist
                        {
                            name = singer.Name
                        }).ToList(),
                        album = new SearchResultAlbum
                        {
                            name = song.Album?.Name,
                            // ADR-0007 rung 1: carry the cover CDN key so artwork
                            // needs no second GetSong round-trip (spec 2026-10-19).
                            picMid = !string.IsNullOrEmpty(song.Album?.Pmid) ? song.Album.Pmid : song.Album?.Mid
                        },
                        durationSec = song.Interval,
                        source = Sources.QQ
                    };
                    result.result.songs.Add(resultSong);

                    // Log details of the song retrieved from QQ Music
                    Log.Debug("QQ Song: id: {id}, title: {title}, singer: {singer}, album: {album}",
                        resultSong.id,
                        resultSong.name,
                        string.Join(",", resultSong.artists.Select(a => a.name)),
                        resultSong.album.name);
                }

                result.source = Sources.QQ;
            }
            // Query Netease Cloud Music API
            SearchResult neteaseResult = null;
            using (var client = new WebClient())
            {
                client.Headers.Add(HttpRequestHeader.Referer, "http://music.163.com/");

                // Encode the search string for the URL
                var nameEncoded = Uri.EscapeUriString(s);

                // Perform the search request to Netease Cloud Music
                var searchResult = JsonConvert.DeserializeObject<SearchResult>(
                    Encoding.UTF8.GetString(
                        client.DownloadData(
                            $"http://music.163.com/api/search/get/?csrf_token=hlpretag=&hlposttag=&s={nameEncoded}&type=1&offset=0&total=true&limit=22")
                    )
                );

                // Process Netease Cloud Music search results
                if (searchResult.code == 200)
                    neteaseResult = searchResult.result.songCount <= 0 ? null : searchResult;

                // NetEase duration is milliseconds; normalize to seconds for the duration gate
                if (neteaseResult != null)
                    foreach (var ns in neteaseResult.result.songs)
                        if (ns.duration > 0) ns.durationSec = (int)(ns.duration / 1000);

                if (neteaseResult != null)
                {
                    if (result == null)
                    {
                        result = neteaseResult;
                    }
                    else
                    {
                        result.result.songs.AddRange(neteaseResult.result.songs);
                    }
                }
            }

            // Return the combined search results
            return result;
        }

        private static LyricResult RequestLyric(long id, SearchResultSong song)
        {
            if (song.source == Sources.NetEase)
            {
                using (var client = new WebClient())
                {
                    client.Headers.Add(HttpRequestHeader.Referer, "http://music.163.com/");
                    client.Headers.Add(HttpRequestHeader.Cookie, "appver=1.5.0.75771;");
                    var lyricResult = JsonConvert.DeserializeObject<LyricResult>(Encoding.UTF8.GetString(client.DownloadData("http://music.163.com/api/song/lyric?os=pc&id=" + id + "&lv=-1&kv=-1&tv=-1")));
                    Log.Debug("NetEase RequestLyric:{id}. code={code}, lrcLen={lrcLen}, tlyricLen={tlyricLen}",
                        id, lyricResult?.code, lyricResult?.lrc?.lyric?.Length ?? -1, lyricResult?.tlyric?.lyric?.Length ?? -1);
                    return lyricResult.code != 200 ? null : lyricResult;
                }
            }
            else
            {
                QQMusicNativeApi qqApi = new QQMusicNativeApi(() => "");
                var qqsong = qqApi.GetSong(id.ToString());
                if (qqsong.Code != 0 || !qqsong.Data.Any())
                {
                    Log.Warning("QQ RequestLyric {id}: GetSong failed (code {code})", id, qqsong.Code);
                    return null;
                }
                var mid = qqsong.Data[0].Mid;
                var qqLyric = qqApi.GetLyric(mid);

                if (qqLyric == null || qqLyric.Code != 0)
                {
                    // -1901 = lyric unavailable/restricted at source; 1101 = bad songmid
                    Log.Warning("QQ RequestLyric {id} (mid {mid}): lyric fetch failed (retcode {code})", id, mid, qqLyric?.Code);
                    return null;
                }
                if (string.IsNullOrEmpty(qqLyric.Lyric))
                {
                    Log.Warning("QQ RequestLyric {id} (mid {mid}): empty lyric body", id, mid);
                    return null;
                }

                Log.Information("QQ RequestLyric:{id}.", id);
                var lyricResult = new LyricResult
                {
                    lrc = new LyricInner
                    {
                        lyric = Encoding.UTF8.GetString(Convert.FromBase64String(qqLyric.Lyric))
                    },
                    tlyric = new LyricInner
                    {
                        lyric = string.IsNullOrEmpty(qqLyric.Trans) ? null : Encoding.UTF8.GetString(Convert.FromBase64String(qqLyric.Trans))
                    }
                };

                return lyricResult;
            }
        }
        /// <summary>
        /// Lyric-body preference order (adjudicated 2026-08-30): sync beats unsynced,
        /// translation beats none, QQ beats NetEase. Caller guarantees both bodies are
        /// synced; this compares translation presence and source.
        /// </summary>
        public static bool IsBetterBody(LyricResult candidate, LyricResult incumbent)
        {
            bool candTrans = !string.IsNullOrEmpty(candidate?.tlyric?.lyric);
            bool incTrans = !string.IsNullOrEmpty(incumbent?.tlyric?.lyric);
            if (candTrans != incTrans) return candTrans;
            // both same on translation; QQ wins ties (exploration order makes this a no-op
            // except when a later NetEase fetch unexpectedly returns translation)
            return false;
        }

        /// <summary>
        /// QQ sometimes serves unsynced prose bodies: a metadata preamble (release
        /// time, description, credits) followed by the lyric text after a
        /// "Lyrics:" marker. Extract the lyric portion; collapse blank-run noise.
        /// Returns null when nothing usable remains.
        /// </summary>
        public static string CleanUnsyncedLyric(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            var text = body.Replace("\r\n", "\n");
            var idx = text.IndexOf("Lyrics:", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) text = text.Substring(idx + "Lyrics:".Length);
            var lines = text.Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();
            if (lines.Count == 0) return null;
            return string.Join("\r\n", lines);
        }

        private static string GetFirstSeq(string s)
        {
            s = s.Replace("\u00A0", " ");
            var pos = s.IndexOf(' ');
            return s.Substring(0, pos == -1 ? s.Length : pos).Trim();
        }

        private string RemoveFeat(string name)
        {
            return Regex.Replace(name, "\\s*\\(feat.+\\)", "", RegexOptions.IgnoreCase);
        }

        private static string RemoveLeadingNumber(string name)
        {
            return Regex.Replace(name, "^\\d+\\.?\\s*", "", RegexOptions.IgnoreCase);
        }

        private static long TryParseNeteaseURL(string input)
        {
            if (input == null)
                return 0;
            if (input.StartsWith("netease="))
            {
                input = input.Substring("netease=".Length);
                long.TryParse(input, out var id);
                return id;
            }

            if (input.Contains("music.163.com"))
            {
                var matches = Regex.Matches(input, "id=(\\d+)");
                if (matches.Count <= 0)
                    return 0;

                var groups = matches[0].Groups;
                if (groups.Count <= 1)
                    return 0;

                var idString = groups[1].Captures[0].Value;
                long.TryParse(idString, out var id);
                return id;
            }

            return 0;
        }

        public string[] GetProviders()
        {
            return new []{ProviderName};
        }
        public void ReceiveNotification(string sourceFileUrl, NotificationType type)
        {
            if (type == NotificationType.TrackChanged)
                OnTrackChangedForArtwork(sourceFileUrl);
        }
    }
}