using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using MusicBeePlugin.Models;
using Serilog;
using MusicLyricApp.Utils;

namespace MusicLyricApp.Api.Music
{
    public class QQMusicNativeApi : BaseNativeApi
    {
        private static DateTime _dtFrom = new DateTime(1970, 1, 1, 8, 0, 0, 0, DateTimeKind.Local);



        public QQMusicNativeApi(Func<string> cookieFunc) : base(cookieFunc)
        {
        }

        protected override string HttpRefer()
        {
            return "https://c.y.qq.com/";
        }

        /// <summary>
        /// search song by keyword. Primary: zzc-signed POST u.y.qq.com/cgi-bin/musics.fcg
        /// (PC comm, DoSearchForQQMusicDesktop). Fallback: unsigned musicu.fcg
        /// DoSearchForQQMusicLite. History: Desktop unsigned gated 2026-08-28, Lite gated
        /// ~2026-10-13 (inner code 2001), legacy Soso client_search_cp returned HTTP 500 by
        /// 2026-12-08 (~5s per failed call, hence removed). See docs/qq-search-gating-2026-11-08.md.
        /// </summary>
        public QQMusicBean.Song[] Search(string keyword)
        {
            var signed = SearchSigned(keyword);
            if (signed.Length > 0)
            {
                return signed;
            }

            Log.Debug("QQ signed search empty, falling back to musicu.fcg Lite for {keyword}", keyword);
            return SearchMusicuLite(keyword);
        }

        /// <summary>
        /// Signed search request. The signature covers the exact serialized body, so the
        /// same string is signed and sent. searchid is a per-request random token.
        /// </summary>
        private QQMusicBean.Song[] SearchSigned(string keyword)
        {
            const int numPerPage = 20;

            var payload = new Dictionary<string, object>
                {
                    {
                        "comm", new Dictionary<string, object>
                        {
                            { "_channelid", "0" },
                            { "_os_version", "6.2.9200-2" },
                            { "ct", "19" },
                            { "cv", "2151" },
                            { "guid", PcGuid },
                            { "patch", "118" },
                            { "psrf_access_token_expiresAt", 0 },
                            { "psrf_qqaccess_token", "" },
                            { "psrf_qqopenid", "" },
                            { "psrf_qqunionid", "" },
                            { "tmeAppID", "qqmusic" },
                            { "tmeLoginType", 0 },
                            { "uin", "0" },
                            { "wid", PcWid }
                        }
                    },
                    {
                        QQMusicBean.SignedSearchResult.RequestKey, new Dictionary<string, object>
                        {
                            { "module", QQMusicBean.SignedSearchResult.RequestKey },
                            { "method", "DoSearchForQQMusicDesktop" },
                            {
                                "param", new Dictionary<string, object>
                                {
                                    { "grp", 1 },
                                    { "num_per_page", numPerPage },
                                    { "page_num", 1 },
                                    { "query", keyword },
                                    { "remoteplace", "txt.newclient.top" },
                                    { "search_type", 0 },
                                    { "searchid", NewSearchId() }
                                }
                            }
                        }
                    }
                };

            QQMusicBean.SignedSearchResult resp;
            try
            {
                var body = payload.ToJson();
                var url = "https://u.y.qq.com/cgi-bin/musics.fcg?sign=" + Uri.EscapeDataString(QqZzcSign.Sign(body));
                resp = SendJsonBodyPost(url, body).ToEntity<QQMusicBean.SignedSearchResult>();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "QQ signed search request failed for {keyword}", keyword);
                return new QQMusicBean.Song[0];
            }

            if (resp?.Module != null && resp.Module.Code != 0)
            {
                Log.Debug("QQ signed search inner code {code} for {keyword}", resp.Module.Code, keyword);
                return new QQMusicBean.Song[0];
            }

            return resp?.ToSongs() ?? new QQMusicBean.Song[0];
        }

        /// <summary>PC-client comm identity constants (lx-music's values; not user-bound).</summary>
        private const string PcGuid = "1F70E520B2EAA7D25E11760783C53CA9";
        private const string PcWid = "7223299733393904640";

        /// <summary>32-hex GUID + 5-digit suffix = the 37-char searchid the PC client sends.</summary>
        private static string NewSearchId()
        {
            return Guid.NewGuid().ToString("N").ToUpperInvariant()
                   + (Environment.TickCount % 100000).ToString("00000");
        }

        /// <summary>
        /// musicu.fcg DoSearchForQQMusicLite — the 2026-08-28..2026-11-08 primary.
        /// Response songs live at req_1.data.body.item_song[].
        /// </summary>
        private QQMusicBean.Song[] SearchMusicuLite(string keyword)
        {
            var data = new Dictionary<string, object>
                {
                    {
                        "comm", new Dictionary<string, object>
                        {
                            { "ct", 11 },
                            { "cv", "1003006" },
                            { "v", "1003006" },
                            { "tmeAppID", "qqmusiclight" },
                        }
                    },
                    {
                        "req_1", new Dictionary<string, object>
                        {
                            { "method", "DoSearchForQQMusicLite" },
                            { "module", "music.search.SearchCgiService" },
                            {
                                "param", new Dictionary<string, object>
                                {
                                    { "num_per_page", 20 },
                                    { "page_num", 1 },
                                    { "query", keyword },
                                    { "search_type", 0 },
                                }
                            }
                        }
                    }
                };

            var resp = SendJsonPost("https://u.y.qq.com/cgi-bin/musicu.fcg", data)
                .ToEntity<QQMusicBean.MusicFcgApiResult>();


            if (resp?.Req_1 != null && resp.Req_1.Code != 0)
            {
                Log.Debug("QQ musicu Lite fallback inner code {code} for {keyword}",
                    resp.Req_1.Code, keyword);
            }

            return (resp?.Req_1?.Code == 0 && resp.Req_1.Data?.Body?.Item_song != null)
                ? resp.Req_1.Data.Body.Item_song
                : new QQMusicBean.Song[0];
        }

        public QQMusicBean.AlbumResult GetAlbum(string albumMid)
        {
            var data = new Dictionary<string, string>
                {
                    { "albummid", albumMid }
                };

            var resp = SendPost("https://c.y.qq.com/v8/fcg-bin/fcg_v8_album_info_cp.fcg", data);

            return resp.ToEntity<QQMusicBean.AlbumResult>();
        }

        public QQMusicBean.PlaylistResult GetPlaylist(string playlistId)
        {
            var data = new Dictionary<string, string>
                {
                    { "disstid", playlistId },
                    { "format", "json" },
                    { "outCharset", "utf8" },
                    { "type", "1" },
                    { "json", "1" },
                    { "utf8", "1" },
                    { "onlysong", "0" }, // 返回歌曲明细
                    { "new_format", "1" },
                };
            var resp = SendPost("https://c.y.qq.com/qzone/fcg-bin/fcg_ucc_getcdinfo_byids_cp.fcg", data);

            return resp.ToEntity<QQMusicBean.PlaylistResult>();
        }

        /// <summary>
        /// query music song
        /// </summary>
        /// <param name="id">query song by id, support songId and midId, eg: 001RaE0n4RrGX9 or 204422870</param>
        /// <returns>music song</returns>
        public QQMusicBean.SongResult GetSong(string id)
        {
            const string callBack = "getOneSongInfoCallback";

            var data = new Dictionary<string, string>
                {
                    { CheckNum(id) ? "songid" : "songmid", id },
                    { "tpl", "yqq_song_detail" },
                    { "format", "jsonp" },
                    { "callback", callBack },
                    { "g_tk", "5381" },
                    { "jsonpCallback", callBack },
                    { "loginUin", "0" },
                    { "hostUin", "0" },
                    { "outCharset", "utf8" },
                    { "notice", "0" },
                    { "platform", "yqq" },
                    { "needNewCode", "0" },
                };

            var resp = SendPost("https://c.y.qq.com/v8/fcg-bin/fcg_play_single_song.fcg", data);

            return ResolveRespJson(callBack, resp).ToEntity<QQMusicBean.SongResult>();
        }

        public QQMusicBean.LyricResult GetLyric(string songMid)
        {
            var currentMillis = (DateTime.Now.ToLocalTime().Ticks - _dtFrom.Ticks) / 10000;

            const string callBack = "MusicJsonCallback_lrc";

            var data = new Dictionary<string, string>
                {
                    { "callback", "MusicJsonCallback_lrc" },
                    { "pcachetime", currentMillis.ToString() },
                    { "songmid", songMid },
                    { "g_tk", "5381" },
                    { "jsonpCallback", callBack },
                    { "loginUin", "0" },
                    { "hostUin", "0" },
                    { "format", "jsonp" },
                    { "inCharset", "utf8" },
                    { "outCharset", "utf8" },
                    { "notice", "0" },
                    { "platform", "yqq" },
                    { "needNewCode", "0" },
                };

            var resp = SendPost("https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg", data);

            return ResolveRespJson(callBack, resp).ToEntity<QQMusicBean.LyricResult>();
        }


        private static string ResolveRespJson(string callBackSign, string val)
        {
            if (!val.StartsWith(callBackSign))
            {
                return string.Empty;
            }

            var jsonStr = val.Replace(callBackSign + "(", string.Empty);
            return jsonStr.Remove(jsonStr.Length - 1);
        }

        protected virtual string GetGuid()
        {
            var guid = new StringBuilder(10);
            var r = new Random();
            for (var i = 0; i < 10; i++)
            {
                guid.Append(Convert.ToString(r.Next(10)));
            }

            return guid.ToString();
        }

        private bool CheckNum(string id)
        {
            return long.TryParse(id, out _);
        }
    }
}
