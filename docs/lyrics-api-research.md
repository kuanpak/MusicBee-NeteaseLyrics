# MusicBee Plugin Development & Lyrics API Research

Compiled 2026-08-28 from primary sources: official MusicBee API docs + live interface file, upstream reverse-engineering project source code (jsososo/QQMusicApi, Rain120/qq-music-api, NeteaseCloudMusicApiEnhanced, LDDC, listen1, Lyricify-Lyrics-Helper, syncedlyrics, 163MusicLyrics), live endpoint probes executed this session, and this repo's code. Source labels: [official] vendor/first-party · [source-code] upstream repo file · [community] forum/issue by maintainers · [reverse-engineered] unofficial API · [live] direct probe this session · [local] this repo.

**Headline findings for this plugin:**
1. ⚠️ **QQ search is broken for guests as of 2026-08-28** — `DoSearchForQQMusicDesktop` with `search_type:0` returns `code:2001` + empty list + login `feedbackURL`. This repo's `Api/Music/QQMusicNativeApi.cs:26-54` uses exactly that call. Fallback: `client_search_cp` (still open). [live]
2. **NetEase endpoints the plugin uses are alive and anonymous-friendly** — both search and lyric verified `code:200` with no cookies; the `appver=1.5.0.75771` cookie and `csrf_token` params are removable no-ops. [live]
3. **The vendored `MusicBeeInterface.cs` is stale (rev 48, MB 3.0 era)** vs. current official rev 58 / `MinApiRevision` 57. Backwards-compatible, so it still loads, but post-2019 API members are unavailable. [source-code: diff vs https://getmusicbee.com/download/plugins/MusicBeeInterface.cs]

---

## 1. MusicBee Plugin SDK / Host Contract

### Discovery & loading
- Plugin DLLs must be named `MB_*.dll` (case-insensitive) and placed in the `Plugins` folder where MusicBee is installed. [official] https://getmusicbee.com/help/api/
- Host is a **32-bit .NET Framework process**; official sample now targets **net4.8** (`<TargetFrameworkVersion>v4.8</TargetFrameworkVersion>`), matching this repo. [official] https://getmusicbee.com/help/api/ · [source-code] `C# Source3.1.zip` `CSharpDll.csproj` (MediaFire archive linked from API page)
- MusicBee reflects over the `MusicBeePlugin.Plugin` class at load. [community] https://musicbee.fandom.com/wiki/API_Documentation

### Plugin class contract (verified against official sample `TestCSharpDll.cs`)
- `PluginInfo Initialise(IntPtr apiInterfacePtr)` — instantiate `MusicBeeApiInterface`, `Initialise(ptr)`, return filled `PluginInfo` (includes `MinInterfaceVersion`/`MinApiRevision` — host older than these rejects the plugin). [source-code] sample + https://getmusicbee.com/download/plugins/MusicBeeInterface.cs
- `bool Configure(IntPtr panelHandle)` — only called with non-zero handle when `ConfigurationPanelHeight > 0`; panel via `Panel.FromHandle`. [source-code] sample
- `SaveSettings()`, `Close(PluginCloseReason)`, `Uninstall()`, `ReceiveNotification(sourceFileUrl, type)` — `ReceiveNotification` only fires beyond `PluginStartup` when `ReceiveNotificationFlags != StartupOnly`. [source-code] sample
- **Lyrics providers**: set `PluginInfo.Type = PluginType.LyricsRetrieval (2)`; `GetProviders()` returns display names; `RetrieveLyrics(sourceFileUrl, artist, trackTitle, album, synchronisedPreferred, provider)` is called per provider **in the user's order from Preferences → Tags(2)** until one returns non-null. Return LRC when `synchronisedPreferred`. Provider-string matching is the plugin's own responsibility (this repo's `if (provider != ProviderName) return null;` is correct). [source-code] sample comments · [community] wiki API_Documentation
- `RetrieveLyrics` runs on a MusicBee worker thread — the sync-WebClient design is contract-compatible. [source-code, inference from sample]

### MusicBeeApiInterface marshalling
- Flat `[StructLayout(LayoutKind.Sequential)]` struct of delegates, copied from the host pointer via `CopyMemory`, re-copied with version-specific byte lengths (v2_0=456 … ≤v3_4=692, v3_4_1=696, v3_5=700, else `Marshal.SizeOf`). Never reorder/insert fields; take upstream interface updates whole-file. [source-code] interface file
- Current official: **max ApiRevision = 58** (`NowPlaying_GetPeak`), `MinInterfaceVersion = 43`, `MinApiRevision = 57`; repo's vendored copy: `MinInterfaceVersion = 36`, `MinApiRevision = 48`, version map stops at v3_0, missing `MB_UninstallPlugin`, `MB_Evaluate`, `Podcasts_*`, `NowPlaying_GetPeak`, etc. [source-code] live interface file vs `MusicBeeInterface.cs:12-14` [local]
- API is officially backwards compatible — old plugins keep loading. [official] https://getmusicbee.com/help/api/

### Deployment & debugging
- Deploy: copy `mb_NeteaseLyrics.dll` → `C:\Program Files (x86)\MusicBee\Plugins\` (admin needed; MusicBee locks the DLL while running). Community post-build convention: `copy /Y "$(TargetDir)\*.*" "C:\Program Files (x86)\MusicBee\Plugins\"`. [community] https://musicbee.fandom.com/wiki/Tutorial:_Creating_A_Simple_Plugin
- Debug: add MusicBee.exe to the solution as startup project, F5 — breakpoints work. [community] same tutorial
- `Setting_GetPersistentStoragePath()`: installed builds → `%APPDATA%\MusicBee` (contains `MusicBee3Settings.ini`); portable → `<portable-root>\AppData`. This repo's Serilog `netease-*.log` + `netease_config` land there correctly. [community] https://getmusicbee.com/forum/index.php?topic=41682.0 · topic=42989.0
- `MB_Trace(string)` output destination is undocumented anywhere primary — Serilog-to-persistent-storage (current approach) remains the reliable logging choice. Community companion: **mb_clouseau** trace-logging plugin — https://getmusicbee.com/forum/index.php?topic=43956.0. [community]
- Current stable MusicBee 3.6.9668 (2026-06-20); latest interface file: https://getmusicbee.com/download/plugins/MusicBeeInterface.cs. [official] https://getmusicbee.com/
- Interface file ships with no license header; this repo's provenance warning comment is the established community practice. Don't encode version in DLL filename (wiki tip) — repo complies. [source-code, local] · [community] wiki

## 2. NetEase Cloud Music API

### Endpoints this plugin uses (both verified live 2026-08-28, anonymous)
| Endpoint | Notes |
|---|---|
| `GET http://music.163.com/api/search/get/?s=…&type=1&offset=0&total=true&limit=N` | `code:200`, `result.songs[]` with `id, name, artists[], album{}, duration(ms)`. `limit` **cap = 100** (`limit=101` → `code:400`). [live] |
| `GET http://music.163.com/api/song/lyric?os=pc&id=…&lv=-1&kv=-1&tv=-1` | `code:200`, `lrc/tlyric/klyric` each `{version, lyric}`. [live] |

- `Referer: http://music.163.com/` is convention; both endpoints answered without it in live probes. The plugin's `Cookie: appver=1.5.0.75771` and `csrf_token=hlpretag=&hlposttag=` params are **legacy no-ops** — identical responses with/without (verified live). Removable. [live]
- Lyric flag semantics: `lv`→`lrc`, `kv`→`klyric` (karaoke, word-level `(start,duration)` tuples), `tv`→`tlyric` (translation), `rv`→`romalrc` (romaji — absent on the `os=pc` variant in live probes; may need `/api/song/lyric/new` for `yrc` word-timing). Omitting a flag omits its field. `-1` = fetch. [live] · [source-code] https://github.com/NeteaseCloudMusicApiEnhanced/api-enhanced/blob/main/module/lyric.js · docs https://neteasecloudmusicapienhanced.js.org/
- Search `type`: 1 single / 10 album / 100 artist / 1000 playlist / 1006 lyrics / 1018 all. [source-code] `module/search.js`
- `tlyric` aligns by identical `[mm:ss.xx]` labels; untranslated + metadata lines are simply absent from tlyric — merge = join on timestamp. YesPlayMusic parses both tracks and matches on `min*60+sec+ms*0.01`. [live] · [source-code] https://github.com/qier222/YesPlayMusic/blob/master/src/utils/lyrics.js
- **Rate limiting**: soft, temporary IP blocks; `-460 "Cheating"` can persist 24h+ when triggered; datacenter/foreign IPs are restricted (YesPlayMusic hardcodes `realIP=211.161.244.70`; api-enhanced added 2-min server-side caching because uncached hammering "easily triggers high-frequency IP errors"). A per-user-action search+lyric plugin is far below issue-report thresholds. [community] Binaryify issues #108, #328, #450 · docs home.md · [source-code] YesPlayMusic `src/utils/request.js`
- No official public API exists; all endpoints unofficial. Successor of the archived Binaryify repo (30.3k★): **NeteaseCloudMusicApiEnhanced/api-enhanced** (active 2026-08). [official repo metadata]
- weapi/eapi/linuxapi/xeapi encrypted families exist (AES/RSA envelopes in `util/crypto.js`) — **not needed** for anonymous search/lyrics. [source-code] `util/crypto.js`, `util/config.json`
- Deep paging clamps rather than errors — don't trust `songCount` as an exact total. [live, inference]

## 3. QQ Music API

### Status matrix (live-probed 2026-08-28)
| Endpoint | Status | Notes |
|---|---|---|
| `POST u.y.qq.com/cgi-bin/musicu.fcg` · `DoSearchForQQMusicDesktop`, `search_type:0` | ⚠️ **network-stack-gated, not login-walled** | Returns `code:2001` + empty list for Schannel/HTTP1.1 clients (.NET `WebClient`, curl) but succeeds from Chromium's stack (Postman/electron: BoringSSL/HTTP2), from the same IP and cookies — confirmed 2026-08-28 by side-by-side probes (user's Postman vs curl with identical headers, incl. Postman's `NMTID` cookie). `search_type:2` (albums) still open on any stack. **Fix shipped: plugin migrated to `DoSearchForQQMusicLite`.** [live, confirmed] · corroborating corpus: https://github.com/jsososo/QQMusicApi/issues/160 |
| `GET c.y.qq.com/soso/fcgi-bin/client_search_cp?w=…&format=json` (NO `new_json=1`) | ✅ open, guest | `code:0`, `data.song.list[]` with `songmid/songname/albummid/interval`. `new_json=1` silently returns `totalnum:0` — the 2022→2026 recurring breakage (Rain120 #68 → #113 → PR #121 fixed 2026-08-14). [live] · [community] https://github.com/Rain120/qq-music-api/pull/121 |
| musicu.fcg `DoSearchForQQMusicLite` (mobile comm `ct:11, cv:"1003006", tmeAppID:"qqmusiclight"`) | ✅ open, guest | Response at `data.body.item_song[]` — **different shape** from Desktop's `body.song.list`. [source-code] https://github.com/chenmozhijin/LDDC/blob/master/LDDC/core/api/lyrics/qm.py |
| `GET c.y.qq.com/v8/fcg-bin/fcg_play_single_song.fcg?songmid=…&format=json` | ✅ open, no Referer/cookie needed | `data[0].id/mid/name/interval/album/singer[]`. [live] · [source-code] https://github.com/metowolf/Meting/blob/master/src/providers/tencent.js |
| `GET c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=…&format=json` | ✅ open, **Referer required** (`https://y.qq.com/…`; missing → `retcode:-1310`) | `lyric`+`trans` = Base64 UTF-8 LRC. `nobase64=1` → plaintext. Accepts `songmid` or `musicid` interchangeably. Errors: `1101` bad mid, `-1901` no lyric. [live] · [source-code] https://github.com/jsososo/QQMusicApi/blob/master/routes/lyric.js |
| `fcg_query_lyric_yqq.fcg` | ❌ **dead** (`-1301`) | Do not implement. [live] |
| musicu.fcg `GetPlayLyricInfo` (`music.musichallSong.PlayLyricInfo`) | ✅ open | `trans`+`roma` flags; returns **QRC-encrypted hex** (needs LDDC `qrc_decrypt`); numeric `songID` required. Only worth it for romaji/karaoke. [source-code] LDDC `qm.py` |

### Notes
- **Referer**: `Referer: https://c.y.qq.com/` (this repo's `BaseNativeApi.HttpRefer()` value) **passes the lyric endpoint's check** — confirmed by the user's Postman collection (`QQMusicAPI.postman_collection.json`, saved response `retcode:0` + base64 lyric with that exact Referer, 2024-12-31) and live lyric fetches in the plugin's log the same day. Only *missing* Referer yields `-1310`. No change needed. [live + user evidence, confirmed]
- `g_tk=5381` = djb2 hash of the login `skey`, seeded 5381; guests hash the empty string → exactly the seed. Not validated server-side for guest endpoints. [source-code] https://github.com/Rve27/RvMusic-Player/blob/master/app/src/main/java/com/rve/musicplayer/data/network/qqmusic/QqMusicApiService.kt
- `songmid` (14-char media id) is the stable public identifier; numeric `songid` needed by some modules only. [source-code, multiple repos]
- Base64 exists to carry UTF-8+newlines losslessly through the legacy GBK-era FCGI channel (listen1's `nobase64=1` gets `&#10;`-escaped newlines instead). .NET: `Convert.FromBase64String` + `Encoding.UTF8` — exactly what this repo does (`NeteaseLyrics.cs:494-511` [local]). [source-code] listen1 `js/provider/qq.js`
- **Silent failure is the norm**: QQ returns `code:0` with empty lists rather than errors. Always check inner `req.code == 0` AND non-empty list, then fall back to the alternate endpoint. [community, multiple issues]
- Don't ship shared login cookies — jsososo's public account was banned 2021-02. [community] https://github.com/jsososo/QQMusicApi/issues/94
- Maintained reference projects: **LDDC** (best-maintained QQ lyric client, active 2026-08), jsososo/QQMusicApi (active), Rain120/qq-music-api (active, branch `next`). [official repo metadata]

## 4. Lyrics Matching, LRC Handling & Translation Merge

### LRC format
- `[mm:ss.xx]line` (hundredths); multi-timestamp lines repeat the text; ID tags `[ti:] [ar:] [al:] [by:] [offset:±ms]`; enhanced A2 word timing `<mm:ss.xx>`; `M:/F:/D:` duet prefixes. No normative owner — Wikipedia + real parsers are the practical spec. https://en.wikipedia.org/wiki/LRC_(file_format) [official-encyclopedic]
- Reference parser (state machine, up to 64 timestamps/line, `offset:` subtracted, fractional-second normalization for 2/3/4-digit ms): Lyricify `Parsers/LrcParser.cs` — https://raw.githubusercontent.com/WXRIW/Lyricify-Lyrics-Helper/master/Lyricify.Lyrics.Helper/Parsers/LrcParser.cs [source-code]

### Translation merge
- This repo (`LyricProcessor.InjectTranslation`): exact string-equality on time label, `" / "` separator, ordinal sort. [local]
- 163MusicLyrics handles the real-world failure mode this repo doesn't: **translations whose timestamps deviate by a few ms** — exact-match pass, then deviation-window retime scan (`ResolveTransLyricDigitDeviationAndLost`, configurable `MatchPrecisionDeviation`), plus lost-translation policies (IGNORE / FILL_ORIGIN / empty). Worth adopting if misaligned merges are observed. https://raw.githubusercontent.com/jitwxs/163MusicLyrics/master/archive-winform/MusicLyricApp/Utils/LyricUtils.cs [source-code]
- Merge presentation modes in the wild: interleave (STAGGER), same-line concat with separator (this repo), next-line parenthesized (syncedlyrics/Musixmatch). No standard. [source-code, multiple]

### Track matching practice
- **Lyricify-Lyrics-Helper** (most mature CJK matcher): *no fuzzy metric for the primary decision* — normalization ladder (force simplified + lowercase, `’→'`, `，→,`, bracket normalization, feat stripping) → bracket-keyword grades → positional compare → LCS ratio only as final tier (thresholds >90/>80/>68/>55). Artist comparison is **order-insensitive set membership** (split on `", "`). Weights: title×1, artist×1, album×0.4, albumArtist×0.2, duration×1 with null-rescaling. `CompareHelper.cs`, `MatchHelpers/{NameMatch,ArtistMatch,DurationMatch}.cs` [source-code]
- **Relevance to this repo**: JaroWinkler is order-sensitive — Chinese multi-artist tags `A、B` vs `B、A` score poorly (the repo's own `JaroWinklerTests` codifies score 0 for `'吳若希、蕭正楠'` vs `'蕭正楠, 吳若希'`). Lyricify sidesteps by comparing artist sets. Middle path: vendored `WeightedLevenshtein` + trad/simp substitution-cost table. [source-code + local inference]
- **syncedlyrics**: `rapidfuzz.token_set_ratio` (token-based, order-insensitive), feat-stripping regex, min_score 65. [source-code] https://github.com/moehmeni/syncedlyrics
- Duration is a strong precision lever this repo ignores (Lyricify: <300ms VeryHigh … >3500ms NoMatch; lrclib hard-gates ±2s). [source-code + official]

### trad/simplified Chinese
- Unconverted trad tags vs simp titles score as full substitutions under JW/LCS (樂/乐 share no codepoint); full-width/half-width (`Ａ`/`A`, `，`/`,`) likewise. Both Lyricify and 163MusicLyrics force one script before comparing. This repo converts lyrics output (ToolGood.Words) but **does not normalize metadata before matching** — candidate improvement. [source-code, multiple]
- `ToolGood.Words` = OpenCC-derived dictionaries; `ToSimplifiedChinese(s, 1|2)` selects HK/TW variants; char-map path can mis-convert one-to-many chars (乾→干/乾) — fine for search normalization, not for display text. https://github.com/toolgood/ToolGood.Words [source-code]

### lrclib.net (open lyrics API — candidate secondary provider)
- Keyless; `User-Agent` with app name required; honor `429`/`Retry-After`; 200–500ms request spacing recommended. `GET /api/get?track_name&artist_name&album_name&duration` (±2s duration gate), `GET /api/search` (max 20 results, no pagination). Server-side matching is strong but CJK coverage is thin — secondary/fallback only. https://lrclib.net/docs [official]

## 5. Consolidated Recommendations for mb_NeteaseLyrics

1. **QQ search migration** (urgent): replace/augment `DoSearchForQQMusicDesktop` with `client_search_cp` (`format=json`, never `new_json=1`) or `DoSearchForQQMusicLite`; parse the differing response shapes separately; treat empty-list-with-code-0 as failure and fall back. [live + source-code]
2. **QQ Referer**: switch QQ lyric requests to `Referer: https://y.qq.com/` unconditionally (live-validated). [live]
3. **NetEase cleanup**: drop `appver` cookie + `csrf_token` params (verified no-ops). [live]
4. **Vendored interface refresh**: pull https://getmusicbee.com/download/plugins/MusicBeeInterface.cs whole-file if post-rev-48 members are ever needed; keep the provenance header. [official]
5. **Matching upgrades** (optional, evidence-backed): artist set-comparison instead of order-sensitive JW; force-script normalization (`ToSimplifiedChinese`) on title/artist/album before scoring; duration cross-check via `fcg_play_single_song.fcg` `interval` or NetEase `duration`. [source-code: Lyricify]

6. **Translation merge robustness**: adopt deviation-tolerant timestamp matching if misaligned lines are observed (163MusicLyrics algorithm). [source-code]
7. Consider **lrclib.net** as a Latin-script fallback provider. [official]

## Postscript 2026-08-28: root cause confirmed, fix shipped

The plugin broke because QQ's `DoSearchForQQMusicDesktop` began returning `req_1.code:2001` + empty list for **Schannel/HTTP1.1 network stacks** while continuing to serve Chromium-stack clients — the user's Postman (electron/Chromium) kept working, which masked the breakage. Plugin's midnight log captured the exact transition: QQ search fine at 00:26, empty from 00:45 onward (QQ `SendJsonPost` completes in ~300ms, zero `QQ Song:` lines, `qqresult.Code` path skips silently — `NeteaseLyrics.cs:400` old code). Reproduced both directions with curl (same headers incl. Postman's `NMTID` cookie → `2001`) and the migrated plugin (`STAY BLACKPINK` → 42 songs, QQ source). NetEase path never broke.

**Fix**: `QQMusicNativeApi.Search` → `DoSearchForQQMusicLite` with `comm:{ct:11, cv:"1003006", tmeAppID:"qqmusiclight"}`; songs parse from `req_1.data.body.item_song[]` (`QQMusicBean.MusicFcgReq1DataBody.Item_song`); `Query()` now logs a warning and skips QQ when `Req_1.Code != 0` or list empty instead of throwing on the old path. Built Release x86, deployed to `C:\Program Files (x86)\MusicBee\Plugins\` (hash-verified `58d6099…`), smoke-tested via 32-bit PowerShell `Add-Type` + `Query()` call. **Restart MusicBee to load the new DLL.**

Lesson for agents: anonymous API "login walls" are sometimes **TLS/HTTP-fingerprint gates**. When a request works in Postman but fails from code with identical headers, replicate with curl (also Schannel-class) before concluding auth is required. [live, confirmed]

## Open questions
- Whether `DoSearchForQQMusicDesktop` song search works with valid login cookies today (no test account; `feedbackURL` implies yes). [live, unresolved]
- NetEase per-IP QPS threshold for −460 — undocumented; maintainer "never measured". [community]
- Where `MB_Trace` writes — no primary source names a destination. [community, unresolved]
- Whether QQ `Trans` timestamps ever deviate from `Lyric` timestamps in practice (motivates rec. 6). [unverified]
- Whether the QQ fingerprint gate is TLS-JA3-based, HTTP/2-based, or header-order-based — not isolated; only the stack-level difference was confirmed. [live, unresolved]
