# Synced-Lyrics Source Research: lrclib.net & Alternatives

Compiled 2026-09-28 from primary sources: official lrclib.net API docs + live probes, lrclib server source code (tranxuanthang/lrclib), official client LRCGET (tranxuanthang/lrcget) source, reference client sources (rtcq/syncedlyrics, chenmozhijin/LDDC, WXRIW/Lyricify-Lyrics-Helper, slonopot/LRCLIBee), official Musixmatch developer docs + API ToS, live endpoint probes executed this session, and this repo's code. Source labels: [official] vendor/first-party · [source-code] upstream repo file · [community] forum/issue by maintainers · [reverse-engineered] unofficial API · [live] direct probe this session · [local] this repo.

**Headline findings for this plugin:**
1. **lrclib.net is a perfect WebClient fit** — plain `GET` + JSON, keyless, no cookies/Referer, no HTTP/2 or TLS-fingerprint sensitivity (all live probes via Schannel-class HTTP/1.1 stacks). Only contract: a meaningful `User-Agent` (policy-violating UAs are *not* blocked today — honor system — but the policy is explicit and quoted below). [live + official]
2. **`/api/get` is exact-match, not fuzzy**: normalized string equality on title+artist (+album if given) plus a hard **±2 s duration gate**; wrong `album_name` yields 404 even when title/artist/duration all match. Bracket qualifiers are NOT stripped server-side (`STAY (with POST MALONE)` → 404 [live]) — this repo's `NormalizeTitle` core-title output is the right input. [source-code + live]
3. **`fmt=lrc` on KuGou's download endpoint returns plain base64 LRC with NO KRC decryption** (contenttype=1) — the "KuGou requires KRC XOR+zlib" assumption only holds for word-level timing. KuGou is therefore implementable as a plain-LRC source with the LDDC signature recipe. [live, confirmed]
4. **Musixmatch's anonymous desktop-token path is degraded**: `token.get` now returns an all-zeros token, CJK search returns unrelated tracks, `track.subtitle.get` → 404 [live]. Official API is apikey-gated and ToS-restricted to non-commercial. Not recommended.
5. **CJK verdict**: lrclib's deep Cantopop catalog is thin — 12/14 of this repo's adjudicated CoverOnlyNulls corpus tracks return 0 hits — but every rescue it does make (2/14 + RubberBand 想寫好的功課) is a track the current plugin serves *nothing*. Mainstream Mandopop is fully covered (20/20 synced for 周杰伦 晴天, 陳奕迅 富士山下). Search is script-variant-sensitive: simplified query for a trad-titled song → 0 hits. [live]

---

## 1. lrclib.net — Full API Contract

### Identity & data provenance
- Free, nonprofit, keyless, openly accessible; "no need for an API key or any kind of registering". [official] https://lrclib.net/docs
- Database is **user-published**: anyone can `POST /api/publish` (anonymous, proof-of-work gated); LRCGET is the official bulk-publishing client. "Missing tracks can be picked up by the background lyrics fetching service and may become available in a later request." [official] docs
- Server code MIT-licensed ([source-code] https://github.com/tranxuanthang/lrclib `LICENSE`); full SQLite database dumps are published (47.6 GB `lrclib-db-dump-20260923T042405Z.sqlite3.gz`, updated 2026-09-23) at https://db-dumps.lrclib.net/ / listing via `https://lrclib-db-dumps.bu3nnyut4y9jfkdg.workers.dev`. [live] · [source-code] lrclib-homepage app JS
- No formal attribution license is documented for lyric content; the requested attribution *is* the UA identification (below). Homepage: "LRCLIB is always free and nonprofit… please consider a donation". [live]

### User-Agent policy (quoted verbatim)
> "If you are developing an application to interact with LRCLIB, we require you to identify your client in requests. Set the `User-Agent` header with your application's name, version, and a link to its homepage or project page or an email address." Example: `LRCGET v0.2.0 (https://github.com/tranxuanthang/lrcget)`. If the header cannot be modified (browser JS), `X-User-Agent` or `Lrclib-Client` are accepted alternatives. [official] https://lrclib.net/docs

Live enforcement check 2026-09-28: default `python-urllib/3.13`, `curl/8.0`, and *empty* UA all returned HTTP 200 with results — the policy is unenforced today but SHOULD be honored. `X-User-Agent` also accepted. [live]

### Rate limiting & throttling
- Exceeding limits → `429 Too ManyRequests` + `Retry-After` header (seconds); "must honor this header. Ignoring it and continuing to send requests may result in a temporary ban." [official]
- Throttling guidance: sequential requests, **200–500 ms spacing**, especially for batch/library scans. [official]
- The server additionally emits **`503 ServerOverloaded`** ("The server is busy, please retry in a moment") with `Retry-After: 1` when its internal load semaphore is exhausted — observed repeatedly during this session's spaced probes (≈1/8 requests under light load; retry after 2 s succeeded). `Retry-After` is CORS-exposed. [live + source-code] `server/src/errors.rs:78-95`, `router.rs:103`
- Server-side caches: `/api/get` results cached 24 h (hits and misses, request-coalesced); `/api/search` cached (`search:v3:` keys). [source-code] `server/src/state.rs` (ARCHITECTURE.md)

### Endpoints

| Endpoint | Method | Params | Notes |
|---|---|---|---|
| `/api/get` | GET | `track_name`*, `artist_name`*, `album_name`, `duration` (1–3600 s) | Best-match lookup. ±2 s duration gate. 404 `TrackNotFound` JSON when nothing matches. * = required, min length 1. [official + source-code] |
| `/api/get/{id}` | GET | numeric LRCLIB id | Fetch record by id (ids come from get/search). [official] |
| `/api/search` | GET | `q` (any field) **or** `track_name` (+`artist_name`, `album_name`) | Array response. **Max 20 results, no pagination.** `q` takes precedence when both given. Neither `q` nor `track_name` → `[]`. [official + live] |
| `/api/publish` | POST | JSON body: `trackName`*, `artistName`*, `albumName`*, `duration`*, `plainLyrics`, `syncedLyrics`, `lyricsfile` | Experimental. Header `X-Publish-Token` = `{prefix}:{nonce}` from a single-use SHA-256 proof-of-work challenge (`POST /api/request-challenge`, TTL 5 min; nonce increments until `sha256(prefix+nonce)` ≤ target). All-empty body → instrumental record. `lyricsfile` takes precedence over plain/synced. Revisions preserved. 201 Created. [official + source-code] LRCGET `challenge_solver.rs` |
| `/api/flag` | POST | `trackId`*, `content` | Report wrong lyrics; same PoW token. [official] |

### Response schema (identical shape for get/get-by-id/search[])
```json
{
  "id": 36839078, "name": "想寫好的功課",            // name = alias of trackName
  "trackName": "想寫好的功課", "artistName": "RubberBand",
  "albumName": "想寫好的功課", "duration": 294.0,     // float seconds
  "instrumental": false, "hasWordSync": false,
  "plainLyrics": "…\n", "syncedLyrics": "[00:10.14] …\n",
  "lyricsfile": "version: '1.0'\nmetadata: …"         // YAML, always present
}
```
[official + live] · Word-level ("enhanced") lyrics: exposed only via `hasWordSync: true` + the `lyricsfile` YAML (`lines[].words` per-word timings). `syncedLyrics` itself is always line-level LRC; records published with only plain/synced are never word-synced. [official + live: hasWordSync present on deployed API]

### Matching semantics (server source, `server/src/repositories/track_repository.rs:142-207`)
- WHERE `name_lower = ?` AND `artist_name_lower = ?` [AND `duration BETWEEN ?-2 AND ?+2`] [AND `album_name_lower = ?`] ORDER BY `tracks.id` LIMIT 1 — **pure equality, no fuzzy fallback, no synced-preference ordering** (a stale "Prefer tracks with synced lyrics" comment sits above `ORDER BY tracks.id`). [source-code]
- Input normalization (`prepare_input`, `server/src/utils.rs:11-27`): Unicode lay-lowercase (diacritics folded), all ASCII punctuation → space, `'`/`’` removed, whitespace collapsed. Effects verified live: `STAY!`/`stay` both match `Stay`; `STAY (with POST MALONE)` does **not** match `STAY` (qualifier survives as words). [live]
- Duration edge behavior (RubberBand 想寫好的功課, records 24599814@277 s / 36839078@294 s): `duration=294|292|296` → 294-record; `duration=277|280` → 277-record; `duration=290|297` → 404; no duration → 277-record (lowest id). `album_name` exact mismatch → 404 despite correct duration. [live, confirmed]
- The practical trap for THIS repo: the user's library file of RubberBand 想寫好的功課 is 271 s (MusicBee tag) vs lrclib's 294 s record → `duration=271` on `/api/get` returns 404. Tag durations and lrclib record durations can diverge far beyond ±2 s; the album-less `/api/search` + client-side Matcher path is the reliable route, with `/api/get` as a fast path only. [live 2026-09-28, parent-session probe]
- `/api/search` is now a Tantivy full-text index (score-ordered, `SEARCH_RESULT_LIMIT = 20`) — much looser than `/api/get`: substring/token matches, no duration filter. [source-code] `server/src/search_index.rs:21,156`
- Deployed service is **ahead of the open-source server HEAD** (2026-08-07 `05ad859`): live responses include `hasWordSync` and `lyricsfile`, absent from GitHub HEAD's `TrackResponse`. The docs site documents them. [live + source-code + official]

## 2. Reference Client Integration Patterns

- **LRCGET** (official, Rust/Tauri): retrieval uses **only `/api/get`** with all four params; `duration` sent as `duration.round()` integer. UA exactly `LRCGET v{version} (https://github.com/tranxuanthang/lrcget)`. 10 s timeout. Status handling: 200 → body (treats all-fields-empty as NotFound); 404 → `Response::None`; 400/503/500 → parsed `ResponseError`; anything else → UnknownError. Lyric-body ladder: `syncedLyrics` → (plain = `plainLyrics` or timestamp-stripped synced) → `plainLyrics` → `instrumental` → None. Re-download avoidance is **DB-side**: scan results table with `without_plain_lyrics` / `without_synced_lyrics` filters feeding a sequential download queue (frontend paces with `await delay(1)` between items — the server semaphore is trusted for load). [source-code] `src-tauri/src/lrclib/get.rs`, `src/composables/downloader.js`, `src-tauri/src/main.rs:634-700`
- **LRCLIBee** (slonopot — an existing *MusicBee* LRCLIB provider, net4x/HttpClient): fallback ladder: (1) `/api/get` ("by signature", only when duration ≠ 0); (2) `/api/search(artist,title)` + client-side pick: Levenshtein distance ≤ 5 (configurable `AllowedDistance`) on the lowercased concatenation `"artist title"`, **exact** duration equality, optional album verification; (3) same with artist truncated at configured delimiters; (4) optional title-only search with exact title+duration. Detects API errors by probing the JSON for a `statusCode` property. Options `PreferSyncedLyrics`/`OnlySyncedLyrics`; UA `LRCLIBee [https://github.com/slonopot/LRCLIBee]`. [source-code] https://github.com/slonopot/LRCLIBee `LRCLIBClient.cs`, `Util.cs` (last commit 2025-12-07)
- **syncedlyrics** (canonical repo is now **rtcq/syncedlyrics** — PyPI homepage; the old moehomeni path 404s): uses only `GET /api/search?q=<term>` → sorts by rapidfuzz similarity on `"artistName - trackName"` → takes top result's id → `GET /api/get/{id}`. **No duration is ever consulted**; a commented-out "first result with non-empty syncedLyrics" filter was removed, so a plain-only top match wins. No custom User-Agent (ships python-requests default — violates lrclib policy). Provider order: Musixmatch → Lrclib → NetEase → Megalobiz → Genius; a plain hit on an early provider does NOT stop the search for synced (`is_preferred` vs `is_acceptable`). [source-code] `syncedlyrics/providers/lrclib.py`, `__init__.py:53-89`, `utils.py:142-190`
- **LDDC** (chenmozhijin, active 2025-06): UA `LDDC/{version}`; search = `/api/search?q=keyword` with client-side 20-slice "pagination"; lyric fetch = `/api/get` requiring title+artist+album+duration (raises `APIParamsError` if album unknown — no album-less fallback); duration converted ms→s; lyric type classified client-side (`lrc2data` + `judge_lyrics_type`: line-sync vs word-sync). Missing-lyric detection via `error` key in JSON. [source-code] `LDDC/core/api/lyrics/lrclib.py`
- **Lyricify-Lyrics-Helper** (WXRIW, active 2026-09-11): UA `Lyricify-Lyrics-Helper (https://github.com/WXRIW/Lyricify-Lyrics-Helper)`; wraps `Search(trackName, artistName?, albumName?, duration?)`, `Get(...)`, `GetById(id)` with `Uri.EscapeDataString` URL building; `LRCLIBSearcher` naively splits a combined search string in half (first half title, second half artist) then re-searches with the whole string if empty; results feed the shared `CompareHelper` grade matcher. [source-code] `Providers/Web/LRCLIB/Api.cs`, `Searchers/LRCLIBSearcher.cs`

## 3. Alternative Synced-Lyrics Sources

### KuGou (mobile endpoints, LDDC recipe) — status matrix [live 2026-09-28]
| Endpoint | Status | Notes |
|---|---|---|
| `GET http://complexsearch.kugou.com/v2/search/song` | ✅ open (signature required) | MD5 signature = `md5(SECRET + "k=v…" sorted + SECRET)`, SECRET `LnT6xpN3khm36zse0QzvmgTZ3waWdRSA`; base params appid `3116`, clientver `11070`, platform `AndroidFilter`, UA `Android14-1070-11070-201-0-SearchSong-wifi`, headers `mid`(md5 of epoch-ms), `KG-Rec/KG-RC/KG-CLIENTTIMEMS`, `x-router: complexsearch.kugou.com`. Response `data.lists[]` PascalCase (`FileName/Singers/Duration/FileHash/ID`). `dfid:"-"` works (dfid registration via `userservice.kugou.com/risk/v1/r_register_dev` optional). **Auto-corrects trad→simp** (`correctiontype:11, correctiontip:"陪着你走"`). [live + source-code] LDDC `kg.py:91-165` |
| `GET http://mobiles.kugou.com/api/v3/search/song` (fallback, unsigned) | ✅ open, any UA | Old v3 API; returns `data.lists[]`/`info[]`; same trad→simp correction observed. `correct=0` did not suppress it. [live + source-code] `kg.py:306-360` |
| `GET https://lyrics.kugou.com/v1/search` | ✅ open (same signature scheme, module `Lyric`) | Params `keyword="artists - title"`, `duration` in **ms**, `hash`, `lrctxt=1`, `man=no`, appid 3116. **`album_audio_id` must be `""` or the exact song id — a stale/wrong id returns 404 with an unrelated `keyword` echo.** Candidates: `id`, `accesskey`, `duration`(ms), `score`. [live, confirmed] |
| `GET http://lyrics.kugou.com/download?accesskey&id&fmt=krc\|lrc&client=mobi&charset=utf8&ver=1` | ✅ open | **`fmt=lrc` → `contenttype:1`, base64 UTF-8 plain LRC — no decryption needed** (verified: 王浩信/谭嘉仪 陪著你走 full line-synced LRC). `fmt=krc` → `contenttype:0`, base64(XOR `KRC_KEY="@Gaw^2tGQ61-\xce\xd2ni"` over bytes[4:]) + zlib → word-timing KRC XML. `contenttype:2` = unsynced plain text. LDDC only ever requests `krc`. [live, confirmed + source-code] `kg.py:516-543`, `decryptor/__init__.py:52-71` |
- CJK note: KuGou did **not** have RubberBand's 陪著你走 (only 谭嘉仪/卢冠廷/王浩信-谭嘉仪/Gibb-Z versions) — different coverage gaps than lrclib; would need its own matcher integration (PascalCase DTOs, hash+accesskey two-step). Signature is C#-portable (`MD5` + `sorted(params)` string concat; `json.dumps` only matters for dict values, none used). [live + inference]

### Musixmatch
- **Official API** (`api.musixmatch.com/ws/1.1/`): mandatory `apikey` (401 without); paid plans (Basic/Grow/Scale/Enterprise). Synced endpoints: `matcher.subtitle.get` (`q_track`, `q_artist`, `f_subtitle_length` + `f_subtitle_length_max_deviation` = server-side duration gate), `track.subtitle.get` (`subtitle_format=lrc`), `track.richsync.get` (word-level), `track.subtitle.translation.get`. Content restrictions: artist/track-level worldwide or per-country — body silently omitted when restricted. **ToS: license granted "solely … for non-commercial purposes" unless separately agreed** — a distributed plugin with embedded credentials sits awkwardly at best. [official] https://docs.musixmatch.com/ (llms.txt, getting-started, api-reference/lyrics-catalog/matcher-subtitle-get, content-restrictions) · https://about.musixmatch.com/apiterms clause 1.1
- **syncedlyrics' approach** (and onetagger before it): unofficial desktop endpoint `apic-desktop.musixmatch.com/ws/1.1/` with `app_id=web-desktop-app-v1.0` + anonymous `token.get` usertoken (cached 10 min, 401 → sleep 10 s retry). **Live 2026-09-28: degraded** — `token.get` returns an all-zeros 56-char token; `track.search` answers 200 but with unrelated results for CJK queries (晴天 周杰伦 → "Casual / Doja Cat"); `track.subtitle.get` → 404. The hardcoded-token era is effectively over. [live + source-code] `syncedlyrics/providers/musixmatch.py`

### Already integrated / dismissed
- **NetEase + QQ** (this repo): primary CJK sources with translation merge (ADR-0004); no re-research — this document only positions them in the fallback order. [local]
- **Genius**: unsynced only — syncedlyrics scrapes HTML lyric containers into `unsynced` and uses it solely as plaintext fallback; no `[mm:ss]` data exists. **Dismissed for synced retrieval.** [source-code] `syncedlyrics/providers/genius.py`
- **Megalobiz**: 503 from this network 2026-09-28 (syncedlyrics' last HTML-scraping LRC source). Dead/unreliable. [live]
- **Deezer**: commented out in syncedlyrics (no usable synced-lyrics API). [source-code]

## 4. CJK Coverage Probe Against This Repo's NULL Pool [live 2026-09-28]

Method: `GET /api/search?q=<title> <artist>`, UA `MusicBeeNeteaseLyricsResearch/1.0`, ~0.4–0.6 s spacing, against the 14 adjudicated CoverOnlyNulls corpus tracks (`CorpusRegressionTests.cs`) — tracks the current NetEase+QQ matcher serves nothing.

- **12/14 → 0 hits. 2/14 synced rescues** (replicated independently in this session):
  - `q="你是我的病 Lab"` → id 13384594, `你是我的病` / LAB, 211 s, synced ✔ (second record 23319113 / "Lab", 211 s, synced ✔)
  - `q="昨天，今天 莫文蔚"` → id 38132448, `昨天，今天 (汪苏泷概念创作集《联名2》作品)` / 莫文蔚, 176 s, synced ✔ (alt 38287822, 175 s, full-width brackets variant)
- Known anchor: RubberBand 想寫好的功課 — **two** records now, both synced: id 36839078 (294 s, trad-Chinese LRC — the one this repo needs) and id 24599814 (277 s, now also carries syncedLyrics; it is what a duration-less `/api/get` returns).
- Script-variant sensitivity: `q=想写好的功课` (simplified) → 0 hits; `track_name=想寫好的功課` (traditional) → 2. **lrclib does not fold trad/simp** — queries should be issued in the tag's native script (this repo already searches SC-converted for CN providers; an lrclib path should use the *original* tags, or query both).
- Depth probes: 遗憾还是会完 潘静文 → 0; 細界 → 0; 陪著你走 RubberBand → 4 records, all synced; mainstream Mandopop saturated (周杰伦 晴天 → 20/20 synced; 陳奕迅 富士山下 → 20/20 synced incl. trad-Chinese).
- **Verdict (honest)**: deep Cantopop catalog is thin (12/14 empty on exactly the tracks this plugin misses most), but mainstream 2025 singles and some niche tracks exist; every rescue the plugin would gain is a track currently served *nothing* — lrclib can only improve the NULL pool, never displace a NetEase/QQ hit. Note the 莫文蔚 rescue's `trackName` carries a bracket qualifier — this repo's `NormalizeTitle` already handles that shape when gating lrclib names during matching.

## 5. Consolidated Recommendations for mb_NeteaseLyrics

1. **Consult lrclib only when the NetEase+QQ ladder returns null** (fallback tier, after `Match[null]`). Rationale: (a) this repo's matcher is strictly stronger than lrclib's exact-match `/api/get`; (b) NetEase is the only translation source (ADR-0004 merge) and lrclib has none; (c) a parallel-first lrclib hit would cannibalize better bodies. Since lrclib candidates only enter on null, they never interact with ADR-0004 same-song body selection — they *are* the floor. [local + official]
2. **Endpoint shape for `RetrieveLyrics`**: `GET /api/get?track_name={NormalizeTitle core}&artist_name={artist}&duration={NowPlaying_GetDuration()/1000}` — omit `album_name` (exact-match trap: wrong album 404s even with correct duration [live]); the ±2 s gate is tighter than this repo's Δ≤5 s Matcher gate but plays the same role. **The ±2 s `/api/get` gate can 404 on this repo's own anchor track (271 s tag vs 294 s record [live])** — treat `/api/get` as a fast path (when it 404s, fall through to `/api/search`) and rely on the existing Matcher ladder (exact-tier title+artist equality tolerates duration divergence; its duration gate only vetoes when Δ>5 s AND the tier hasn't already accepted via title+artist equality) — lrclib candidates should run through the same BestMatch ladder as NetEase/QQ candidates. Round duration to integer like LRCGET. On 404, fall back to `/api/search?track_name=…&artist_name=…` (≤20 results) and run candidates through the existing `Matcher` as `SearchResultSong` (`durationSec = (int)duration`, `source = Sources.Lrclib`) so duration/artist-set logic stays in one engine. [official + live + local]
3. **Query text**: strip bracket qualifiers before `/api/get` (server does not — `STAY (with POST MALONE)` → 404 [live]); do **not** SC-convert for lrclib (trad-titled songs vanish under simplified queries [live]) — use raw tags, or issue both variants on 0-hit.
4. **WebClient compatibility**: confirmed plain GET + JSON over TLS with default .NET stack; no HTTP/2, cookies, Referer, or fingerprint sensitivity (verified from Schannel-class clients). Set `User-Agent: mb_NeteaseLyrics/{version} (https://github.com/LasmGratel/MusicBee-NeteaseLyrics)` per policy. **Zero new NuGet references** — Newtonsoft `ToEntity<T>` suffices for the camelCase DTO. [live + local]
5. **Error/flow handling**: 404 → null (treat like QQ `-1901`); **429 → honor `Retry-After`** (Thread.Sleep) once, then give up for the track; **503 ServerOverloaded is common under light load** — retry once after 2 s [live]; `instrumental:true` → return null; timeouts ~10 s like LRCGET. [official + live + source-code]
6. **ADR-0004 floor mapping**: a plainLyrics-only lrclib record is exactly the "unsynced beats nothing" floor — serve `plainLyrics` raw (it carries no QQ-style metadata preamble, so `CleanUnsyncedLyric` is unneeded; still TC-convert per config). A synced record returns `syncedLyrics` directly as the LRC body. `lyricsfile`/`hasWordSync` should be ignored (MusicBee consumes line-level LRC only). [local + official]
7. **Caching**: server caches get/search 24 h, but MusicBee re-calls `RetrieveLyrics` per playback — a tiny negative-result cache (key: normalized artist|title|duration-bucket, in-memory or alongside `netease_config`) avoids repeat 404 round-trips on the 12/14-style misses. Optional; per-user-action volume is far below rate limits. [source-code + local inference]
8. **KuGou (backlog, second phase)**: implementable with plain LRC via `fmt=lrc` (no KRC decryption — verified live); needs the LDDC signature recipe, PascalCase DTOs, hash+accesskey two-step, and its own `Sources.KG` matcher entries. Coverage overlaps lrclib's gaps only partially (no RubberBand 陪著你走 either). Worth it only if the NULL pool stays material after lrclib. **Musixmatch: do not integrate** (ToS non-commercial clause + degraded anonymous path). [live + official]

## Open questions
- Whether the deployed (post-OSS-HEAD) `/api/get` no-duration path prefers synced records — GitHub HEAD orders by `tracks.id` only; docs are silent. Moot if duration is always passed. [source-code, unresolved]
- The actual 429 threshold (never triggered live, even unspaced; only 503s observed). [live, unresolved]
- What lrclib's "background lyrics fetching service" ingests and whether missing Cantopop fills in over time (docs mention it; mechanism undocumented in the OSS server). [official, unresolved]
- Whether KuGou `fmt=lrc` exists for every record that has `fmt=krc` (verified on one record; KRC-only songs untested at scale). [live, unresolved]
- Musixmatch desktop-endpoint degradation: regional or permanent. [live, unresolved]
