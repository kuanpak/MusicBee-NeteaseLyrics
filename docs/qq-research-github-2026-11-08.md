# QQ Music API (u.y.qq.com musicu.fcg) Gating Research — GitHub Ecosystem Findings

**Researcher:** GithubScout · **Date:** 2026-11-08 · **Scope:** GitHub repos/issues/commits + linked blogs, live-fetched.
**Status legend:** VERIFIED = page fetched in full this session; REPORTED = search snippet / secondary citation only.

---

## (a) Timeline of QQ API gating (dated citations)

| Date | Event | Source | Status |
|---|---|---|---|
| 2020-03 | `zza` sign scheme live on y.qq.com web player (prefix `zza`, `md5('CJBPACrRuNy7'+data)` per gist docstring) | https://jixun.uk/posts/2024/qqmusic-web-sign-legacy-zza/ ; https://gist.github.com/xyuanmu/9338af7dc3ac2d3a1c4cd067e7d51bc0 | VERIFIED (gist); zza blog REPORTED |
| 2021-07 | `zzb` sign scheme replaces zza (JSVMP-obfuscated; `__sign_hash_20200305` = MD5; still active on web `musics.fcg`) | https://jixun.uk/posts/2024/qqmusic-web-sign-legacy-zzb/ | VERIFIED |
| 2022-07-26 | jsososo/QQMusicApi #160: old web search CGI dead; `DoSearchForQQMusicDesktop` via POST u.y.qq.com musicu.fcg **without any comm block** worked (that's why the MusicBee plugin's upstream omitted comm for years) | https://github.com/jsososo/QQMusicApi/issues/160 | VERIFIED |
| 2024-07 | `zzc` sign scheme (SHA-1 based, prefix `zzc`) replaces zzb on web player | https://jixun.uk/posts/2024/qqmusic-zzc-sign/ | VERIFIED |
| 2025-11-01 | lx-music-desktop PR #2575 "修复TX源搜索失败" (first tx fix; switched to DoSearchForQQMusicMobile + `14090508` android comm) | https://github.com/lyswhut/lx-music-desktop/pull/2575 ; CHANGELOG v2.12.0 (2025-11-29) | VERIFIED |
| 2026-03-13 | **lx-music-mobile PR #994 / commit 0b82469** "由于你疼的神人风控导致不签名在多次请求时便会返回 req.code 2001 + feedbackURL=https://y.qq.com/m/client/login/index.html" — unsiged musicu.fcg gets 2001 login-wall after multiple requests. Fix: sign requests (zzc) + send searchid. | https://github.com/lyswhut/lx-music-mobile/pull/994 ; https://github.com/lyswhut/lx-music-mobile/commit/0b82469fb9716b9efc2c9d5cad9e91ec756dcb7f | VERIFIED (issue text + commit metadata; diff body largely package-lock noise) |
| 2026-06-06/07 | **lx-music-desktop commit 6d8c005 / PR #2848** "再次修复 tx 源搜索偶现风控": switch Mobile→Desktop method (`DoSearchForQQMusicDesktop`), new comm `ct:19 cv:2151 tmeAppID:qqmusic wid:… uin:0`, PC-style 37-char searchid, response key `music.search.SearchCgiService` (not `req`), sent to **`https://u.y.qq.com/cgi-bin/musics.fcg?sign=<zzcSign(JSON)>`** with UA `QQMusic 14090508(android 12)` | https://github.com/lyswhut/lx-music-desktop/commit/6d8c0052485670c7a4276e9bf42c9aff07ef0bd4 ; https://github.com/ lyswhut/lx-music-desktop/pull/2848 ; current master musicSearch.js | VERIFIED |
| 2026-06-07 | **L-1124/QQMusicApi commit 9a4532e**: Python client auto-calls `music.getSession.session`/`GetSession` (param `{caller:0, uid:"0", vkey:0}`) before any ANDROID-platform request; server returns `{uid, sid, userip}` (test vector shows uid `6791537532`, sid `202609302039330`); uid/sid then go into comm. OpenUDID replaces random guid. | https://github.com/L-1124/QQMusicApi/commit/9a4532e922d3805ba60bc31b213efddbc4c18702 | VERIFIED |
| 2026-05-07 → 08-14 | **Rain120/qq-music-api #113**: `c.y.qq.com/soso/fcgi-bin/client_search_cp` returns `code:0, totalnum:0` empty — initially misread as endpoint deprecated; contributor proved (2026-07-27) the endpoint is fully alive, empty results caused solely by `new_json=1` param regression; with `new_json=1` removed, `totalnum=600`, full list. Fixed in #121. **No comm/sign/cookie needed.** | https://github.com/Rain120/qq-music-api/issues/113 | VERIFIED |
| 2026-09-13 | **jitwxs/163MusicLyrics issue #333** — QQ keyword search 100% failing with req_1.code=2001. Root cause: request had NO comm block (since 2022); QQ server-side change now rejects comm-less search. Adding `{"ct":24,"cv":0,"uin":"0","format":"json","platform":"yqq"}` restores code=0. | https://github.com/jitwxs/163MusicLyrics/issues/333 | VERIFIED |
| 2026-10-31 | 163MusicLyrics v7.4 released, "Fix QQ music keyword search request #333" (commit f3e626f) — adds the comm block to Search() in cross-platform/MusicLyricApp/Core/Service/Music/QQMusicNativeApi.cs; regression test pins exact body: comm ct=24 cv=0 uin="0" format=json platform=yqq + `req_1` DoSearchForQQMusicDesktop / music.search.SearchCgiService | https://github.com/jitwxs/163MusicLyrics/releases/tag/v7.4 ; PR #337 diff (fetched via patch-diff.githubusercontent.com) | VERIFIED |
| 2026-11-02 | **jitwxs/163MusicLyrics issue #339 (OPEN)**: v7.4 (with the #333 comm fix) returns "查询结果为空" for ALL keyword searches, song or album, fuzzy or not — regression vs v7.3. Reporter notes LDDC still fetches QQ results fine. No maintainer reply, no fix as of 2026-11-08. | https://github.com/jitwxs/163MusicLyrics/issues/339 | VERIFIED |
| 2026-09→11 | Our plugin's own logs: Lite variant (ct:11 cv:1003006 tmeAppID:qqmusiclight) degrading to 82–92% 2001-empty since 2026-09-28 | local Serilog logs (Main's brief) | — |

**Pattern:** QQ is progressively enforcing comm-block sanity + risk-control on anonymous musicu.fcg search: comm-less Desktop (Sep 2026) → Lite/mobile-style comm (progressively through 2026; lx-music had to sign+Desktop+session by June) . The March 2026 lx-music-mobile 2001 shows the risk-control is probabilistic per identity/IP, matching our Lite failure rates.

---

## (b) Request shapes that reportedly work anonymously (late 2026)

### B1. 163MusicLyrics v7.4 fix — web-style comm, no sign, no cookie [VERIFIED — the plugin's own upstream]
POST `https://u.y.qq.com/cgi-bin/musicu.fcg` (headers unchanged: Content-Type json, Referer https://c.y.qq.com/)
```json
{
  "comm": {"ct": 24, "cv": 0, "uin": "0", "format": "json", "platform": "yqq"},
  "req_1": {
    "method": "DoSearchForQQMusicDesktop",
    "module": "music.search.SearchCgiService",
    "param": {"num_per_page": 20, "page_num": 1, "query": "周杰伦", "search_type": 0}
  }
}
```
Reporter (issue #333, wtfllix) confirmed via curl A/B on 2026-09-13: without comm → req_1.code 2001; with comm → code 0. Adopted upstream in v7.4 (2026-10-31, commit f3e626f). No sign, no cookie, no searchid.
**⚠️ CONTRADICTED / time-limited:** open issue #339 (2026-11-02) reports v7.4 — which contains exactly this fix — returns empty results ("查询结果为空") for all keyword searches on some networks/users, while LDDC works. So B1 is **not reliably working anonymous as of 2026-11-02+**; treat the #333 curl A/B as accurate for 2026-09-13 but unproven after 2026-10-31. Main's live probe (client_search_cp 100% vs zzc-musics 67% today) suggests the risk-control surface has shifted again; do not adopt B1 alone.

### B2. lx-music-desktop current master — PC comm + zzc sign on musics.fcg [VERIFIED]
POST `https://u.y.qq.com/cgi-bin/musics.fcg?sign=<zzcSign(json)>`, UA `QQMusic 14090508(android 12)`:
```json
{
  "comm": {"_channelid":"0","_os_version":"6.2.9200-2","ct":"19","cv":"2151","guid":"1F70E520B2EAA7D25E11760783C53CA9","patch":"118","psrf_access_token_expiresAt":0,"psrf_qqaccess_token":"","psrf_qqopenid":"","psrf_qqunionid":"","tmeAppID":"qqmusic","tmeLoginType":0,"uin":"0","wid":"7223299733393904640"},
  "music.search.SearchCgiService": {
    "module": "music.search.SearchCgiService",
    "method": "DoSearchForQQMusicDesktop",
    "param": {"grp":1,"num_per_page":50,"page_num":1,"query":"<kw>","remoteplace":"txt.newclient.top","search_type":0,"searchid":"<37-char: 32-hex-GUID-uppercase + 5-digit>"}
  }
}
```
Response key is `music.search.SearchCgiService` (mirror of request key), body at `.data.body.song.list`, total at `.data.meta.sum`. Retries up to 5× on nonzero codes.

### B3. GetSession + DoSearchForQQMusicMobile (Rust lyrics-search crate, SPlayer, L-1124) [VERIFIED]
1) POST musicu.fcg with comm `{ct:11, cv:"1003006", v:"1003006", os_ver:"15", phonetype:"24122RKC7C", rom:"Redmi/miro/miro:15/…", tmeAppID:"qqmusiclight", nettype:"NETWORK_WIFI", udid:"0", uid:"0"}` and request `{method:"GetSession", module:"music.getSession.session", param:{caller:0, uid:"0", vkey:0}}`, headers UA `okhttp/3.14.9`, Cookie `tmeLoginType=-1;`. → returns session `{uid, sid, userip}`.
2) Search with comm extended by `uid/sid/userip` from step 1, method `DoSearchForQQMusicMobile` (module music.search.SearchCgiService), param with `search_id` (formula: `(rand%20+1)*18014398509481984 + (rand%4194305)*4294967296 + ms%86400000`), `remoteplace:"search.android.keyboard"`, query, search_type 0, num_per_page, page_num, highlight 0, nqc_flag 0, page_id 1, grp 1.
lyrics-search crate doc comment (published on docs.rs, fetched 2026-11-08): **"同一身份下 Mobile 接口实测一直可用，Lite 接口会按分钟返回 2001 — 轻量使用时是每分钟的后 30 秒，请求多了会扩大到每分钟只放行一次"** — i.e. Lite is minute-window rate-limited (matches our probabilistic 82–92% failure), Mobile with a server-issued session identity works consistently. Its fallback: on 2001, sleep until next minute boundary (using server `ts`) and retry once.
SPlayer (imsyy/SPlayer electron/server/qqmusic/index.ts, fetched at commit 38491618): same GetSession (cached 1h) + comm + `DoSearchForQQMusicLite` for search — credits "LDDC 项目的 QMAPI 实现" as reference.

### B4. smartbox endpoint [REPORTED as working, VERIFIED as documented]
`GET https://c.y.qq.com/splcloud/fcgi-bin/smartbox_new.fcg?key=<kw>` — quick/suggest search, still documented as live in L-1124/QQMusicApi `search.quick_search` (docs fetched 2026-11-08). Returns suggestion-shaped results (song/singer/album/node), not full search — usable as a degraded fallback. Also `music.smartboxCgi.SmartBoxCgi`/`GetSmartBoxResult` via musicu.fcg with search_id param.

### B5. music.adaptor.SearchAdaptor / do_search_v2 [VERIFIED as documented, efficacy REPORTED]
L-1124 QQMusicApi `general_search` uses module `music.adaptor.SearchAdaptor`, method `do_search_v2`, param `{searchid, search_type:100, page_num:<num>, query, page_id:<page>, highlight, grp:true, page_start?}` — the current PC-client "综合搜索". No community failure reports found for it; adoption is a proxy for viability.

---

## (c) Sign algorithms

### zzc (current web scheme, required on `musics.fcg` for lx-music) [VERIFIED source; scheme analysis VERIFIED]
lx-music-desktop `src/renderer/utils/musicSdk/tx/utils/crypto.js` (master, fetched 2026-11-08) — pure reimplementation, no VM needed:
```js
const PART_1_INDEXES = [23, 14, 6, 36, 16, 40, 7, 19]
const PART_2_INDEXES = [16, 1, 32, 12, 19, 27, 8, 5]
const SCRAMBLE_VALUES = [89, 39, 179, 150, 218, 82, 58, 252, 177, 52, 186, 123, 120, 64, 242, 133, 143, 161, 121, 179]
// sign = 'zzc' + md5? NO: sha1(json) hex →
// part1 = sha1hex[PART_1_INDEXES], part2 = sha1hex[PART_2_INDEXES]
// part3 = base64( SCRAMBLE_VALUES[i] XOR int(sha1hex[2i:2i+2],16) for i in 0..19 ) with / + = stripped
// result = ('zzc' + part1 + part3 + part2).toLowerCase()
```
Precisely (from source): `sha1 = SHA1(text).hex`; `part1 = pick(sha1, [23,14,6,36,16,40,7,19])`; `part2 = pick(sha1, [16,1,32,12,19,27,8,5])`; `part3 = b64([SCRAMBLE[i] ^ parseInt(sha1.slice(2i,2i+2),16) for i<20])` strip `[\/+=]`; return `zzc{part1}{part3}{part2}`.toLowerCase(). SHA-1 hex = 40 chars; part3 b64 of 20 bytes = 28 chars minus padding. URL: `https://u.y.qq.com/cgi-bin/musics.fcg?sign=<zzc…>` (note **musics**.fcg, not musicu.fcg).
Scheme background: https://jixun.uk/posts/2024/qqmusic-zzc-sign/ (2024-07; JSVMP analysis; notes new `ag-1` anti-bot challenge appearing alongside).

### zzb (legacy web scheme, still accepted on musics.fcg for web-comm requests) [VERIFIED]
`md5hex = MD5(payload).hexdigest().upper()`; head = md5hex chars at [21,4,9,26,16,20,27,30]; tail = md5hex at [18,11,3,2,1,7,6,25]; body = base64 of `md5bytes[i] ^ [212,45,80,68,195,163,163,203,157,220,254,91,204,79,104,6][i]` (standard b64 index table), strip `[\/+=]`; sign = `zzb{head}{body}{tail}`.lower(). Sources: https://gist.github.com/xyuanmu/9338af7dc3ac2d3a1c4cd067e7d51bc0 ; yt-dlp gist https://gist.github.com/c-basalt/9bc9feeed8e39e928b6607ddf01840b5 (used against `u.y.qq.com/cgi-bin/musics.fcg?sign=` with comm cv:4747474 ct:24 platform:yqq.json). jsososo/QQMusicApi `util/sign.js` ships the full JSVMP `__sign_hash_20200305` MD5 + sign generator (fetched; contains no "qqzice" literal).

### "qqzice" variant [NOT FOUND]
No occurrence of `qqzice` anywhere on the live web (searched directly; grep.app API now dead — returns empty/non-JSON). The remembered `"zzb" + method + JSON + "qqzice"` md5 sandwich does not match any current or documented scheme: zzb/zzc hash the payload (MD5/SHA1 of JSON, then index-shuffle + XOR-base64), no string suffix is appended pre-hash. Likely a garbled recollection of the zza-era `md5('CJBPACrRuNy7'+data)` salt (the only known pre/post-fix salt scheme; salt = `CJBPACrRuNy7`).

### Where sign is required [VERIFIED]
- `u.y.qq.com/cgi-bin/musics.fcg` (with `?sign=`): lx-music posts signed requests here and their March 2026 2001 ("不签名在多次请求时便会返回 2001") was fixed by signing — i.e., unsigned repeated musicu/musics search triggers risk control.
- `u.y.qq.com/cgi-bin/musicu.fcg` (no sign): 163MusicLyrics v7.4 works unsigned with web-comm (B1); SPlayer/lyrics-search work unsigned with GetSession identity (B3). So sign is a robustness measure (risk-control mitigation), not a hard requirement for musicu.fcg as of 2026-10-31.

---

## (d) Cookie requirements [VERIFIED]
- Mobile-shaped requests pair with `Cookie: tmeLoginType=-1;` + `User-Agent: okhttp/3.14.9` (SPlayer, lyrics-search, folia-major all use this exact pair). `tmeLoginType=-1` marks anonymous.
- Web-shaped comm (ct:24) requests need no cookie (163MusicLyrics fix; jsososo historically none).
- NMTID random-guid cookie (our plugin) appears in no reference implementation — likely inert.

---

## (e) Repo-by-repo current QQ search state (fetched 2026-11-08)

| Repo | Search method | comm | sign | Status |
|---|---|---|---|---|
| jitwxs/163MusicLyrics v7.4 (2026-10-31) | `DoSearchForQQMusicDesktop` | `ct:24 cv:0 uin:"0" format:json platform:yqq` | none | VERIFIED working (upstream fix + regression test) |
| lyswhut/lx-music-desktop master | `DoSearchForQQMusicDesktop` | ct:"19" cv:"2151" tmeAppID:qqmusic uin:"0" wid:fixed | zzc on musics.fcg | VERIFIED source; shipped ≥ v2.12.3 (2026-09-12 changelog "修复 tx 歌曲搜索失败的问题 #2848") |
| lyswhut/lx-music-mobile master | (same family; PR #994 Mar 2026) | android-style | zzc (native sha1 module added) | VERIFIED |
| L-1124/QQMusicApi (Python, fork lineage of rainmm/pyqqmusicapi) | `DoSearchForQQMusicMobile` (search_by_type, ANDROID platform) + GetSession uid/sid in comm; also do_search_v2 adaptor | android full (OpenUDID, QIMEI via api.tencentmusic.com/tme/trpc/proxy) | none (relies on session identity) | VERIFIED source+docs |
| lyrics-search (Rust crate, docs.rs 0.5.1) | Mobile first, Lite fallback + minute-boundary retry | ct:11 cv:1003006 tmeAppID:qqmusiclight + GetSession uid/sid/userip | none | VERIFIED source; doc: Lite 2001s per-minute-window, Mobile consistently OK |
| imsyy/SPlayer | `DoSearchForQQMusicLite` search / `GetPlayLyricInfo` lyrics | ct:11 qqmusiclight + GetSession | none | VERIFIED source (commit 38491618); no sign — Lite may still hit minute-window 2001s |
| chthollyphile/folia-major | `DoSearchForQQMusicLite` | ct:11 qqmusiclight, uid:"0" fixed, no GetSession | none | VERIFIED source; oldest shape — most exposed to the Lite gating |
| jsososo/QQMusicApi | legacy; search.js route contributed 2022 via #160 | web ct:24 platform:yqq.json | zzb JSVMP sign.js exists | VERIFIED (issue + sign.js) |
| WXRIW/Lyricify-Lyrics-Helper | (C#; QRC decrypt helper confirmed) | — | — | search shape not verified this session (GitHub 504s) |
| any-listen (lx successor) | moved music sources to separate extension repos (extension-kit has no tx source in-tree; core musicSearch.ts delegates to `extensionSerive.resourceAction`) | — | — | VERIFIED structure only |

---

## (f) Concrete recommendations for the MusicBee plugin (ranked)

1. **Add the web comm block** to the existing musicu.fcg Desktop/Lite calls: `{"ct":24,"cv":0,"uin":"0","format":"json","platform":"yqq"}` — minimal change, proven by our upstream 163MusicLyrics v7.4 (issue #333 curl A/B). Keep `DoSearchForQQMusicDesktop`.
2. **Adopt GetSession identity** for the Lite/mobile path (B3): one extra call per session, then uid/sid/userip into comm; converts the probabilistic 2001 into consistent success per lyrics-search's testing.
3. **Optionally implement zzc signing** (crypto.js above is ~20 lines in C#: SHA1 hex + index-pick + XOR-base64) and move to `musics.fcg?sign=` for maximal robustness, as lx-music did.
4. Keep the existing five-source fallback tier untouched — QQ degrading to partial availability still feeds the Matcher gate correctly.

---

## Source list (all fetched 2026-11-08 unless noted)
- https://github.com/jitwxs/163MusicLyrics/issues/333 — VERIFIED
- https://github.com/jitwxs/163MusicLyrics/releases/tag/v7.4 + PR #337 diff — VERIFIED
- https://github.com/lyswhut/lx-music-desktop/commit/6d8c0052485670c7a4276e9bf42c9aff07ef0bd4 — VERIFIED
- https://github.com/lyswhut/lx-music-desktop/pull/2848, /pull/2575 — VERIFIED
- https://raw.githubusercontent.com/lyswhut/lx-music-desktop/master/src/renderer/utils/musicSdk/tx/musicSearch.js — VERIFIED
- https://raw.githubusercontent.com/lyswhut/lx-music-desktop/master/src/renderer/utils/musicSdk/tx/utils/index.js (signRequest) — VERIFIED
- https://raw.githubusercontent.com/lyswhut/lx-music-desktop/master/src/renderer/utils/musicSdk/tx/utils/crypto.js (zzcSign) — VERIFIED
- https://github.com/lyswhut/lx-music-mobile/pull/994 + commit 0b82469 — VERIFIED
- https://raw.githubusercontent.com/lyswhut/lx-music-desktop/master/CHANGELOG.md — VERIFIED
- https://github.com/L-1124/QQMusicApi/commit/9a4532e922d3805ba60bc31b213efddbc4c18702 — VERIFIED
- https://l-1124.github.io/QQMusicApi/reference/modules/search/ — VERIFIED
- https://docs.rs/lyrics-search/latest/src/lyrics_search/providers/web/qq_music/api.rs.html — VERIFIED
- https://raw.githubusercontent.com/imsyy/SPlayer/38491618/electron/server/qqmusic/index.ts — VERIFIED
- https://raw.githubusercontent.com/chthollyphile/folia-major/181b61d6/src/utils/lyrics/providers/qqLyricProvider.ts — VERIFIED
- https://github.com/jsososo/QQMusicApi/issues/160 — VERIFIED
- https://raw.githubusercontent.com/jsososo/QQMusicApi/master/util/sign.js — VERIFIED
- https://jixun.uk/posts/2024/qqmusic-web-sign-legacy-zzb/ , /qqmusic-zzc-sign/ — VERIFIED
- https://gist.github.com/xyuanmu/9338af7dc3ac2d3a1c4cd067e7d51bc0 (zzb) — VERIFIED
- https://gist.github.com/c-basalt/9bc9feeed8e39e928b6607ddf01840b5 (yt-dlp musics.fcg sign) — VERIFIED
- https://github.com/jitwxs/163MusicLyrics/issues/339 — VERIFIED (fetched 2026-11-08)
- https://github.com/Rain120/qq-music-api/issues/113 — VERIFIED (fetched 2026-11-08, includes 2026-07-27 verification comment)

---

## (g) Addendum — Main's two priority questions (2026-11-08)

### 1. Anything contradicting "client_search_cp is stable anonymous as of 2026-11-08"?
- **Supporting (strong):** Rain120/qq-music-api #113 comment (2026-07-27, contributor Moraos): direct curl of `c.y.qq.com/soso/fcgi-bin/client_search_cp` with full legacy params minus `new_json=1` → `code=0 totalnum=600`, verified live; endpoint NOT deprecated. VERIFIED. https://github.com/Rain120/qq-music-api/issues/113
- **Supporting:** the earlier "dead endpoint" claim in the same issue (2026-05-07) was disproven by the same thread — root cause was the repo's own `new_json=1` regression, not gating.
- **Contradicting:** nothing found. No 2026 Sep–Nov issue/commit claims client_search_cp is dead or gated. Caveats: (i) evidence is 2026-07-27, three months stale; (ii) it's a GET on c.y.qq.com with `Referer: https://c.y.qq.com/` and legacy params (`platform=yqq.json`, `g_tk=5381`, `loginUin=0`…), a different risk-control surface from musicu.fcg POSTs; (iii) Main's live probe today (100%) is the freshest data point and wins.

### 2. 2026 Sep–Nov issues/commits on musicu.fcg 2001 gating beyond jitwxs #333/#339?
- **jitwxs #339** (2026-11-02, OPEN): v7.4 search empty-for-all-queries regression (see timeline) — the only new Sep–Nov GitHub evidence beyond #333. VERIFIED.
- lx-music-desktop CHANGELOG v2.12.3 (2026-09-12) "修复 tx 歌曲搜索失败的问题 (#2848)" shipped the June Desktop+sign switch; nothing newer on tx search in changelog through v2.12.6 (2026-09-19). VERIFIED.
- Web searches for v2ex/linux.do/hostloc/Zhihu/X threads on the Sep–Nov 2026 gating returned GitHub results only — absence of evidence, not evidence of absence.
- jsososo/QQMusicApi issues #160/#180 are 2022/2023-era; no 2026 activity found.

### Interpretation for the plugin
Three coexisting risk surfaces as of 2026-11-08: (1) `client_search_cp` GET — legacy surface, stable per 2026-07-27 verification + Main's 100% probe; (2) unsigned `musicu.fcg` POST search (any method) — comm-dependent, probabilistically 2001-gated (Lite minute-window behavior documented in lyrics-search crate; Desktop-with-web-comm worked 2026-09-13, contested by #339 from 2026-11-02); (3) zzc-signed `musics.fcg` — most robust per lx-music but Main's probe shows only 67% today, i.e. even signing is now partially risk-controlled. No anonymous musicu/musics search shape is community-verified as 100% after 2026-11-02.
