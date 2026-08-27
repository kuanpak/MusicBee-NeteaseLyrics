using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using MusicBeePlugin.Models;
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
        /// search song by keyword.
        /// DoSearchForQQMusicDesktop was gated behind a login wall for non-browser network
        /// stacks (req_1.code 2001, empty list) on 2026-08-28; the Lite variant with the
        /// qqmusiclight comm block still serves anonymous requests. Response songs live at
        /// data.body.item_song[] instead of data.body.song.list[].
        /// </summary>
        public QQMusicBean.MusicFcgApiResult Search(string keyword)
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

            var resp = SendJsonPost("https://u.y.qq.com/cgi-bin/musicu.fcg", data);

            return resp.ToEntity<QQMusicBean.MusicFcgApiResult>();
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
