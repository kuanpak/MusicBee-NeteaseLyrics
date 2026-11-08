# QQ Search Outage — Root Cause & Adjustment Plan (2026-11-08)

Investigated 2026-11-08 after user-reported QQ lyric misses. Companion artifacts: `qq-research-github-2026-11-08.md` (ecosystem timeline, request shapes, sign algorithms), `qq-research-community-2026-11-08.md` (community/forum evidence, zzc spec with verified test vectors), `qq-2001-workaround-research.md` (2026-10-13 baseline — now superseded on several rows). Everything below was verified live this session from **both** Python/OpenSSL and PowerShell/Schannel (the plugin's TLS class) unless marked otherwise.

## Root cause

**QQ lyric *fetch* is not broken — QQ *search* is.** Today's log shows `Lyric body selected: 732313479 ("QQ", synced…)` — when a songmid is known, `fcg_query_lyric_new.fcg` and `fcg_play_single_song.fcg` both still work anonymously. The outage is `u.y.qq.com/cgi-bin/musicu.fcg` returning inner `code 2001` + empty `item_song` for our `DoSearchForQQMusicLite` shape:

| Window (plugin Serilog logs) | QQ requests | Songs ingested | `2001` failures |
|---|---|---|---|
| Aug 30 – Sep 23 | 150 | 2191 | 0 (0%) |
| Sep 28 | 36 | 409 | 4 (11%) |
| Oct 1–3 | 24 | 172 | 13 (54%) |
| Oct 13–19 | 219 | 385 | 185 (84–92%) |
| Nov 8 (today) | 65 | 224 | 53 (82%) |

- `2001` is QQ risk-control (`RatelimitedError` in l-1124/QQMusicApi's error map: "触发风控, 需登录**或**安全验证"), not a hard login requirement. lx-music-mobile PR #994 (2026-03-13) documents the mechanism: unsigned musicu.fcg search returns `2001` + `feedbackURL` to the login page after repeated requests; success stays probabilistic.
- The Rust `lyrics-search` crate pins the Lite behavior exactly: **Lite is minute-window rate-limited** ("每分钟的后 30 秒" for light use, tightening with volume), while `DoSearchForQQMusicMobile` + server-issued session stays open. Our 82% daily failure = we search in the gated part of every window.
- Login cookies do **not** lift the gate for our stack (verified in-plugin 2026-10-14: real Edge `qqmusic_key`/`qm_keyst` cookies → still 2001).
- Our upstream jitwxs/163MusicLyrics is broken the same way: #333 (Sep 13, comm-less Desktop 2001) was fixed in v7.4 (Oct 31) with a web-comm block, and **#339 (Nov 2, still open)** reports v7.4 now returns empty for *all* keyword searches. Upstream has no fix. LDDC survives via session handshake + Mobile method.
- The remembered `zzb…qqzice` md5-sandwich sign scheme **does not exist** in any source (GithubScout web-wide search) — earlier "sign worked" probe results were time-window luck. The real schemes: `zza` (2020, md5 salt) → `zzb` (2021, md5 index-pick+XOR) → `zzc` (2024, SHA1 index-pick+XOR — current, spec + test vectors in the community artifact).

## Live probe matrix (2026-11-08, interleaved, anonymous)

| Variant | Result |
|---|---|
| musicu.fcg Lite, plugin-exact (ct11/1003006/qqmusiclight), Chrome/63 UA | `2001` empty, deterministic-fail for today's failing queries; occasional windows pass |
| Same with modern Chrome UA / no tmeAppID / ct24 web-comm | no change; ct24 gives `code:0` + **0 items** (silent-empty soft block) |
| musicu.fcg Lite/Desktop + fake `zzb` sign | same probabilistic pattern (scheme is fake — see above) |
| zzc-signed `musics.fcg` (lx-music PC shape: ct19/cv2151, 37-hex searchid) | **~67–80%** (2001s interspersed; matches lx-music's "reduced but didn't eliminate" history) |
| `GET c.y.qq.com/soso/fcgi-bin/client_search_cp` (sansenjian fork shape: ct=24, qqmusic_ver=1298, remoteplace=txt.yqq.song, aggr=1, cr=1, platform=yqq.json, g_tk=5381, w=query) | **100% — 25+/25 calls across 3 hours, both TLS stacks**, incl. every query the plugin failed on today, TC input, and multi-term `title artist title` form |
| `GET …/client_search_song` (old variant) | HTTP 404 — dead |
| `GET …/smartbox_new.fcg` | alive but suggest-shaped (≤4 items) — break-glass only |
| `POST musicu.fcg` `music.musichallSong.PlayLyricInfo`/`GetPlayLyricInfo` | anonymous `code:0`, lyric+trans bodies — usable lyric fallback |
| `POST c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg` (plugin's current lyric fetch) | unchanged, works |
| `POST c.y.qq.com/v8/fcg-bin/fcg_play_single_song.fcg` (GetSong) | unchanged, works |

`client_search_cp` response carries everything the plugin consumes: `songname`, `songmid`, `songid`, `interval` (secs), `albummid`, `albumname`, `singer[].name` — full parity with the Lite DTO incl. ADR-0007 artwork (`picMid` ← `albummid`). Community-verified alive since 2026-07-27 (Rain120 #113: the May "dead endpoint" report was their own `new_json=1` regression); standardized on by the maintained fork `sansenjian/qq-music-api` (the npm package the user flagged — it's a Node koa2 service, not embeddable in the plugin, but its source provided the working shape).

## Adjustment plan (ranked)

1. **Switch QQ song search to `client_search_cp` as primary** (`QQMusicNativeApi.Search`): add a GET send path to `BaseNativeApi`, new `ClientSearchCpResult` DTO (`data.song.list[]`), map into existing `SearchResultSong` (id ← `songid`, picMid ← `albummid`, durationSec ← `interval`, source `Sources.QQ`). Keep `num_per_page=20/30`, `p=1`. Do **not** send `new_json=1` (the known empty-result trap).
2. **Keep the existing musicu.fcg Lite call as automatic fallback** when cp returns HTTP 5xx/404 or empty — either endpoint dying then degrades instead of outages. (Reverse order is defensible too; cp-first wins on determinism.)
3. Optional robustness if cp ever gets gated: port **zzc sign** (~20 lines C#: SHA1-hex → index picks + XOR-base64 → `zzc…`.toLowerCase, spec + test vectors verified in `qq-research-community-2026-11-08.md`) and move the musicu path to `musics.fcg?sign=`. Not worth it while cp is 100%.
4. **No changes** to: lyric fetch (`fcg_query_lyric_new.fcg`), `GetSong`, artwork URLs, Matcher ladder, fallback tier (lrclib/KuGou/KuWo/MiGu/LrcAPI) — all verified unaffected.
5. Do **not** chase: login cookies (proven useless for this stack), `client_search_song` (404), `ct24` comm on musicu (silent-empty), session handshake (adds a call, unproven need while cp lives), official open platform (enterprise-only).


## Status: implemented 2026-11-08 (v1.11.0.0)

Items 1+2 shipped: `QQMusicNativeApi.Search` now returns a unified `Song[]` — cp primary (`SearchClientSearchCp`) + musicu Lite fallback (`SearchMusicuLite`); `SendGet` added to `BaseNativeApi` (explicit UTF-8); `ClientSearchCpResult.ToSongs()` in `Models/QQMusicBean.cs`. Contract tests: `QQMusicClientSearchCpTests` (real captured fixture). Full suite 84/84 incl. live canaries. Also fixed a KuWo LRC centisecond bug exposed by provider drift (`(ms%1000).ToString("00")` → `((ms%1000)/10).ToString("00")`).

Risk: cp openness is policy, not contract — same caveat as every QQ surface. The fallback ordering in (2) plus the existing five-source tier keeps lyric delivery resilient either way.
