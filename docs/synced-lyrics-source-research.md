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
| `GET https://lyrics.kugou.com/v1/search` | ✅ open (signature required — the ONLY load-bearing factor) | Params `keyword="artists - title"` (multi-artist joined `、` or `/`; a partial single artist from a duo can 404), `duration` in **ms**, `hash=''`, `lrctxt=1`, `man=no`, `appid=3116`, `clientver=11070`, `album_audio_id=""` (a stale/wrong id 404s). Signature = `md5(SECRET + k=v concat sorted, no separators + SECRET)` over all params incl. `album_audio_id`; `mid` NOT signed. Headers irrelevant (UA/mid/KG-CLIENTTIMEMS/x-router/gzip all verified insensitive). Candidates: `id`, `accesskey`, `duration`(ms), `score`, `contenttype`. `status:404` + `candidates:[]` = provider no-lyrics (map like QQ `-1901`). [live, confirmed ×10 stable] |
| `GET http://lyrics.kugou.com/download` | ✅ open (**no signature needed**; works with/without) | Params `accesskey`, `id`, `fmt=lrc`, `client=mobi`, `charset=utf8`, `ver=1`. Response `{status:200, contenttype:1, fmt:'lrc', content: base64}` → UTF-8 line-synced LRC (**strip BOM**; junk tags `[id:$00000000]`/`[hash:...]` present). `contenttype:2` = unsynced plain text (ADR-0004 floor); `contenttype:0` = KRC (never request). **C# port: response gzips when `Accept-Encoding: gzip` sent — omit the header (WebClient default identity) or enable `AutomaticDecompression`.** [live, confirmed] |
- CJK note: KuGou **now has** RubberBand's 陪著你走 — search `RubberBand - 陪著你走` → id 109086145 (score 60, ugc), `fmt=lrc` download → contenttype:1, 45 synced trad-Chinese LRC lines `[00:05.65]谁说…` [live 2026-09-28, recipe probe]. Coverage gaps differ from lrclib's; needs its own matcher integration (PascalCase DTOs, hash+accesskey two-step). Signature is C#-portable (`MD5` + sorted k=v concat; no separators). Unsigned `/api/v1/search` is dead (HTTP 200 + `Content-Length:0` — that empty body is the bad-signature/unsigned symptom, not server randomness). [live]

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

---

## 6. Additional Sources Survey: KuWo · MiGu · Taiwan/HK · International · Dead [compiled 2026-09-29]

Scope: sources beyond the already-covered NetEase/QQ/lrclib/KuGou (§3) and the dismissed Musixmatch/Genius/Megalobiz/Deezer (§3 "Already integrated / dismissed"). Primary sources: reference-client source code (listen1, Meting JS, HisAtri/LrcApi, SolitudeKing/music-lib, lm041520/Comet, unm_engine_migu, prismriver-lyrics, spicetify, th-ch/youtube-music), official docs (KKBOX OpenAPI spec, Apple MusicKit, Spotify web-api), and live probes run 2026-09-29 from this repo's network (Schannel-class HTTP/1.1 stacks: curl + Python urllib). Same host constraints as §5: net48/C# 7.3, synchronous `WebClient`, no new NuGet deps, anonymous/keyless preferred; embedded credentials are ToS-disqualifying.

### 6.0 Summary verdict table

| Source | Synced? | Anonymous? | CJK coverage signal | WebClient-fit | Verdict |
|---|---|---|---|---|---|
| **KuWo** (酷我) | ✅ line LRC (`lrclist`) | ✅ legacy search + m-host lyric fetch | Mainstream SC Cantopop yes (富士山下, 陪着你走-卢冠廷, K歌之王), anchor tracks NO (一杯/想寫好的功課/911 absent) | ✅ plain GET+JSON, no sig/cookies | **Integrate** — cheapest remaining CJK source; anonymous chain verified end-to-end |
| **MiGu** (咪咕) | ✅ plain LRC via `lyricUrl` | ✅ Android-mimic headers only | Mandopop broad (晴天, K歌之王 synced); SC bodies even for Cantopop; RubberBand catalog absent; CJK-only keywords work, EN+CJK query degraded | ✅ plain GET+JSON; lyric file is a bare GET | **Integrate after KuWo** — zero crypto, two-request chain, honest SC-only bodies |
| **LrcAPI / api.lrc.cx** | ✅ LRC (from Apple TTML & others) | ✅ public instance keyless | **Traditional-Chinese Apple-synced lyrics** incl. 想寫好的功課 (trad) & 陪着你走; fuzzy matcher misses short titles (一杯 → wrong song) | ✅ plain GET, LRC text out | **Candidate (self-host consideration)** — public instance third-party/SPOF; only path to Apple's TTML corpus anonymously |
| **KKBOX** | ✅ in app (synced karaoke) | ❌ client-id/secret OAuth | Best-in-class Cantopop | n/a (no public lyric endpoint) | **Dismiss** — FAQ: "May I obtain lyrics via KKBOX Open API? No. They are copyright-protected" |
| **friDay 音乐 / MyMusic (TW)** | ✅ in app | ❌ no open API | TW/HK deep | n/a | **Dismiss** — no public API; hosts unreachable from this network |
| **mojim 魔鏡歌詞網** | ❌ plain text only | was open | Was the TW/HK lyric bible | n/a | **Dead** — site closed 2024-07; domain now sinks to a private IP (192.168.1.2) |
| **lrcgc 歌词千寻** | ✅ LRC files (historically) | was open | CN UGC LRC archive | n/a | **Degraded** — main site serves "站点升级中…马上回来！" error page; search subdomain answers "找不到" |
| **265e.com** | ? | ? | ? | n/a | **Dead** — nginx 404 on root |
| **xiaojiangclub 笑匠** | ✅ real LRC downloads | ✅ | **NetEase mirror only** — ids verified = NetEase song ids; WP search broken | ✅ plain GET | **Dismiss** — zero marginal coverage over NetEase; 301 to ad-spam on first hit |
| **QianQian 千千/百度** | ✅ historically (TTL lrc) | ❌ appid+signature | CN | n/a | **Dismiss** — v1 API returns `errno 22001 签名错误:缺少appid参数`; `tingapi.taihe.com` NXDOMAIN |
| **Xiami 虾米** | — | — | — | — | **Dead** — ceased service 2021-02-05 |
| **Apple Music** | ✅ TTML (word-level) | ❌ | Anchors present incl. 一杯 (id 6800598942) | ❌ | **Dismiss (direct)** — MusicKit exposes `hasLyrics` only; content is JWT-gated amp-api |
| **Spotify** | ✅ (Musixmatch-served) | ❌ | n/a | ❌ | **Dismiss** — color-lyrics needs OAuth bearer; dev platform refuses lyrics |
| **YouTube Music** | ✅ in app | ❌ (gated) | n/a | ❌ | **Dismiss** — innertube `browse` MPLY lyrics → "Lyrics not available at this time" for all client contexts tried |
| **Tidal** | ✅ in app | ❌ | n/a | n/a | **Dismiss** — no lyrics endpoint in official API or tidalapi |
| **Deezer** | ❌ | — | — | — | **Dismiss** — no lyrics API (already noted §3) |

### 6.1 KuWo (酷我) [live 2026-09-29]

**Reference clients.** LDDC has **no KuWo module** — `LDDC/core/api/lyrics/` on `main` and every tag v0.5.0–v0.9.2 contains only `kg.py`/`ne.py`/`qm.py`/`lrclib.py`/`local.py`; `Source` enum: QM/KG/NE/LRCLIB/Local only. The task brief's premise (LDDC `kw.py`) is stale. Live recipes live in: listen1 (`js/provider/kuwo.js`), Meting JS (`src/providers/kuwo.js`, the PHP `providers/kuwo.php` era is gone — repo is JS now), and HisAtri/LrcApi (`mod/searchx/`). [source-code] https://github.com/listen1/listen1_chrome_extension/blob/master/js/provider/kuwo.js · https://github.com/metowolf/Meting/blob/master/src/providers/kuwo.js · https://github.com/chenmozhijin/LDDC (tree audit)

| Endpoint | Status [live 2026-09-29] | Notes |
|---|---|---|
| `GET https://www.kuwo.cn/api/www/search/searchMusicBykeyWord` | ⛔ rejected | `"The request is illegal!"` for: no headers; Meting's hardcoded 2021 `kw_token=3E7JFQ7MRPL`+`csrf` pair; a *fresh* homepage `Hm_Iuvt_...` cookie + listen1 `Secret: h(token, name)` header; and csrf+Secret+cookie combos. The modern `/api/www/` family is effectively closed to anonymous clients. Note the homepage sets only `Hm_Iuvt_cdb524f42f23cer9b268564v7y735ewrq2324` — **no `kw_token` is issued to curl-class clients at all**. |
| `GET https://www.kuwo.cn/search/searchMusicBykeyWord?...&all=<kw>` (listen1 legacy) | ✅ open, any UA | Old kt-search endpoint. Params `vipver=1&client=kt&ft=music&cluster=0&strategy=2012&encoding=utf8&rformat=json&mobi=1&issubtitle=1&show_copyright_off=1&pn={page-1}&rn=20&all={keyword}`. Response `abslist[]` with `SONGNAME/ARTIST/ALBUM/DC_TARGETID/ARTISTID/ALBUMID/DURATION` (sec). `http://search.kuwo.cn/r.s` (Meting-PHP-era) still answers too (single-quoted pseudo-JSON). [source-code + live] listen1 `kuwo.js` search case '0' |
| `GET https://m.kuwo.cn/newh5/singles/songinfoandlrc?musicId={rid}` | ✅ open, UA-insensitive | Plain JSON `{status:200, data:{lrclist:[{time:"26.3", lineLyric:"…"}]}}` — **float seconds as strings; client joins into LRC** (listen1 `kw_get_lrc`). Works with empty UA over TLS. The brief's `singlesong_lyric` variant is dead (XHTML error page). [live + source-code] listen1 `kuwo.js` lyric() |
| `m.kuwo.cn/newh5app/api/mobile/v1/...` | ⛔ | `"CSRF Token Not Found!"` — the newer mobile API family is gated. |
| `mobi.kuwo.cn/mobi.s` | ⛔ | `f=websearch`/`f=lyric` variants → HTTP 404. |

- **Translation behavior**: KuWo's `lrclist` interleaves original+translation on the same timestamps; listen1 ships translation-splitting commented out and returns `tlrc: ''` — treat the merged body as one LRC. [source-code]
- **CJK probe [live]**: 晴天 周杰倫 → 6645 hits; 富士山下 → exact SC match; 陪著你走 (trad query) → auto-converts to 陪着你走 and surfaces 卢冠廷&刘天兰's original (id 1665207, lyric fetch → 26 synced SC lines) plus 林忆莲's cover. **All three Cantopop anchors are absent**: 一杯 RubberBand → no RubberBand entry; 想寫好的功課 → irrelevant western "Rubber Band" tracks; 911 陳奕迅 → not found. Same shape as lrclib: mainstream Cantopop covered, the long tail this repo misses is missing here too.
- **C# port cost**: minimal — two GETs, no signature, no cookies, Newtonsoft DTOs for `abslist` (PascalCase-ish) and `lrclist`. `time` is a decimal-seconds string (`26.3`), formatted `[mm:ss.xx]` client-side. Map "no lrclist" to null like QQ `-1901`.

### 6.2 MiGu (咪咕) [live 2026-09-29]

**Reference clients.** LDDC has no MiGu either (same audit). Working recipes: HisAtri/LrcApi `mod/searchx/migu.py` (web `music.migu.cn/v3/api/...` — now 301-redirected to the SPA, dead), Comet `migu_client.py` (Android `pd.musicapp.migu.cn` — working), SolitudeKing/music-lib `migu/lyric.go` (`c.musicapp.migu.cn/MIGUM2.0/v1.0/content/resourceinfo.do` — working), unm_engine_migu (same search host). No signature is involved anywhere — the "android signature" fear is overstated for lyrics; the signed APIs are for *streaming URLs*. [source-code] https://github.com/HisAtri/LrcApi/blob/main/mod/searchx/migu.py · https://github.com/lm041520/Comet/blob/f480214e/api/app/core/music/migu_client.py · https://github.com/SolitudeKing/music-lib/blob/master/migu/lyric.go · https://docs.rs/unm_engine_migu

| Endpoint | Status [live 2026-09-29] | Notes |
|---|---|---|
| `GET https://pd.musicapp.migu.cn/MIGUM2.0/v1.0/content/search_all.do?ua=Android_migu&version=5.0.1&text={kw}&pageNo=1&pageSize=30&searchSwitch={"song":1}` | ✅ open | Headers: `User-Agent: okhttp/3.4.1`, `channel: 0146951` (both optional-ish but sent by all clients). Response `songResultData.result[]` with `name`, `singers[].name`, `albums[].name`, `copyrightId`, `contentId`, `duration`, and **`lyricUrl` (direct .lrc)**. |
| `GET {lyricUrl}` (`https://d.musicapp.migu.cn/data/oss/resource/...`) | ✅ open | Plain-GET **line-synced LRC** (CRLF; `[ti:]`-less bodies start straight at `[00:01.00]`). 404 on truncated URLs — take the field verbatim. |
| `GET https://c.musicapp.migu.cn/MIGUM2.0/v1.0/content/resourceinfo.do?resourceId={contentId}&resourceType=2` | ✅ open | Returns `resource[0].lrcUrl` (+song/album metadata) — alternate route when search omitted `lyricUrl`. |
| `music.migu.cn/v3/api/music/audioPlayer/getLyric` (LrcApi recipe) | ⛔ dead | 301 → SPA HTML. |

- **No `mrc`/word-level anywhere reachable anonymously** — `lyricUrl` is always plain LRC; the word-timed `mrc` lives behind app-signed streaming-side APIs. Honest difficulty: *low*.
- **CJK probe [live]**: 晴天 → synced LRC (SC body, `[00:29.45]故事的小黄花…`); K歌之王 陈奕迅 → synced; 陪着你走 (trad query auto-converted) → 卢冠廷 original + Live + covers with lyrics; 想寫好的功課 → no true match (好的/功课 noise); RubberBand's 一杯 absent. **Keyword-shape trap**: CJK-only keywords return clean results; **artist-in-English + title-in-CJK returns western artist noise** (RubberBand 一杯 → Charlie Worsham/The Trammps) — query as `{title} {artist-in-CJK}` or title-only, never leading with the romanized band name. `duration` is null on some rows — don't gate on it.
- **C# port cost**: two GETs (search → lyricUrl), zero crypto. Bodies are **Simplified Chinese even for Cantopop** — run through the existing TC converter when configured. lyric `lyricUrl` on some rows points at `file-down` service URLs; treat non-200/HTML as no-lyric.

### 6.3 LrcAPI (api.lrc.cx) — accidental Apple-TTML front door [live 2026-09-29]

- **What it is**: HisAtri/LrcApi — a Flask aggregator built for StreamMusic; public instance at `api.lrc.cx` serves `/lyrics` (LRC text) and `/api/lrcapi/lyrics/advance` (JSON) **keylessly**. Docs: https://docs.lrc.cx/docs/APIv1/lyrics · source: https://github.com/HisAtri/LrcApi (`api/lyrics.py`, `mod/searchx/`). The advance response embeds **Apple Music TTML** (`lrc_ttml` with `itunes:timing="Line"`, `zh-Hant` bodies + embedded `zh-Hans` translations) and `lyric_path`s like `/v1/catalog/us/songs/1794451111/syllable-lyrics` — i.e. the unreachable-in-principle Apple lyric corpus, mirrored anonymously. [live + source-code]
- **Verified deliverables [live]**: `GET /lyrics?title=晴天&artist=周杰伦` → line-synced **traditional-Chinese** LRC; `title=想寫好的功課&artist=RubberBand` → the full trad TTML-derived LRC this repo's anchor needs (id 1794451111); 陪着你走 RubberBand → 10 advance results, all with `lrc_ttml`, incl. the 卢冠廷 original.
- **The catch — its matcher is fuzzy and can serve wrong-song lyrics**: `title=一杯&artist=RubberBand` returns 細街盃's lyrics (a different RubberBand song; the Apple catalog *does* have 一杯 as id 6800598942 in us/hk/tw storefronts, verified via the anonymous `itunes.apple.com/search` API — LrcAPI just can't be pointed at an id; `id`/`song_id` params are ignored). Any integration MUST run advance candidates through this repo's Matcher rather than trusting `/lyrics`' first fuzzy hit. `path=` param only reads co-located `.lrc` files on the *server's* disk (self-host mode) — irrelevant remotely.
- **Posture**: public instance = third-party SPOF, no SLA, and legally gray (it re-serves licensed Apple lyrics). Self-hosting the OSS is the clean route but out of scope for a distributed plugin. **Verdict: strong coverage signal, conditional integration** — if the fallback tier wants Apple's trad-Chinese sync corpus without auth, this is the only anonymous door; treat as experimental, matcher-gated, config-gated default-off.

### 6.4 Taiwan / HK

- **KKBOX** — Open API (https://docs-en.kkbox.codes/, spec `openapi.yaml`) is OAuth2 client-credentials (`client_id`/`client_secret` → token). The spec's own FAQ: *"May I obtain lyrics via KKBOX Open API? No. They are copyright-protected as well."* A `lyrics` schema object (`lyricist`/`composer`/`full_text`) exists in components but **no endpoint references it** (search/tracks/charts/playlists/me only), and it would be unsynced text anyway. Dismiss: key-gated + no lyric content. [official]
- **friDay 音乐 / MyMusic (TW)** — no public developer API documented anywhere; `music.friday.tw` and `mymusic.com.tw` don't even resolve from this network (DoH shows the friday host has no A record). Their lyrics are in-app only. Dismiss. [live + official absence]
- **mojim 魔鏡歌詞網** — closed without notice 2024-07-02 (19-year-old site; news: TechNews/風傳媒/bnext). A "revival" drew warnings that it lacked songs by 灭火器/何韻詩 and was suspected fake/malware. Today `mojim.com` A-resolves (via Google DoH, from this network) to **192.168.1.2 — a private-address DNS sink**. Was plain-text lyrics only (never LRC). Dead; do not touch mirrors. [community + live]
- **lrcgc 歌词千寻** — `www.lrcgc.com` serves a "站点升级中。。。马上回来！" error shell (site header says © 2012-2018, phpwind); `so.lrcgc.com` search answers "找不到和 陪着你走 相关的歌词" for a song that certainly exists in any real CN corpus. Historically served `.lrc` downloads. Degraded/abandoned — recheck occasionally, not integrable now. [live]
- **265e.com** — nginx 404 on root. Dead. [live]
- **xiaojiangclub 笑匠歌词库** — alive and serving real LRC: lyric pages `/lyrics/{id}.html`, downloads `/download/lyric/{id}/lrc.html?direct=1` → raw LRC (`[00:25.29]thank god…`, 47 lines verified). **But the numeric ids ARE NetEase song ids** — verified: page 20780772 = NetEase song 20780772 (Stomp/Young Buck, artist id 84841 matches `/singer/84841.html`), and its LRC body is byte-similar to NetEase's own `music.163.com/api/song/lyric` response. Site is a scraped NetEase mirror with a broken WordPress search (`?s=RubberBand` returns 诸葛亮/金月真美 junk). Marginal coverage = zero; also the first request 301s through an `a1-whatsapp.com` ad-spam redirector. Dismiss. [live]
- **gaugaugau.com 搞搞歌詞網** — the Cantopop community's post-mojim successor (launched 2024-09 by the 搞搞搞 IG one-man band; focuses 70s-80s golden-era + modern Cantopop incl. non-mainstream labels). Plain-text with per-line annotations, **no sync, no API**; server currently refuses connections (38.28.129.44:443 refused). Watch, don't integrate. [community] https://www.andthen.hk/learn/96463-專訪搞搞歌詞網版主-你整緊乜歌詞網呀-gaugaugau/

### 6.5 International

- **Apple Music** — MusicKit/Apple Music API officially exposes only `Song.hasLyrics: Bool` ("A Boolean value that indicates whether the song has lyrics available in the catalog") — **no lyrics-content endpoint exists in the public API**. The content itself lives in the private `amp-api` (`api.music.apple.com/v1/catalog/{cc}/songs/{id}/syllable-lyrics`-style paths, visible in LrcAPI's `lyric_path` field) behind a JWT developer token + media-user token. LrcAPI proves the corpus is the CJK goldmine (trad-Chinese word-timed TTML incl. every anchor this repo misses) but the direct door is auth-gated; see §6.3 for the anonymous proxy. [official] https://developer.apple.com/documentation/musickit/song/haslyrics · [live]
- **Spotify** — official Web API has no lyrics endpoint and staff explicitly declined (licensing burden, "wontfix" on the feature request). Unofficial `spclient.wg.spotify.com/color-lyrics/v2/track/{id}` (the current endpoint after `lyrics/v1/track/` died ~2024-06) requires an OAuth bearer token from a Spotify account; content is Musixmatch/synced-license-served. Dismiss: account-gated + ToS. [official + community + reverse-engineered] https://github.com/spotify/web-api/issues/967 · https://github.com/spicetify/cli/pull/3064
- **YouTube Music** — the innertube chain (`search` → `next` → `browse` with ANDROID_MUSIC context for `timedLyricsModel`) is still the documented recipe (prismriver-lyrics `ytmusic.py`, th-ch/youtube-music uses an old iOS client), **but anonymous access now degrades at every step [live 2026-09-29]**: `search` with the Songs filter returns "No results" for both CJK and English queries (profiles-only without filter); and the lyrics `browse` (MPLY ids resolve fine) returns `musicMessageModel: "Lyrics not available at this time."` under WEB_REMIX, ANDROID_MUSIC, and IOS_MUSIC contexts alike. Third-party reports (pear-desktop #3199, inotia00/ReVanced_Extended #1160) corroborate gating. Dismiss. [source-code + live + community]
- **Tidal** — no lyrics endpoint in the official OpenAPI; tidalapi (community) has none either. Dismiss. [official + source-code] https://tidalapi.netlify.app/api
- **Deezer** — already dismissed §3: no lyrics API (syncedlyrics commented it out). Confirmed: `developers.deezer.com/api` mentions no lyric resource. [official + source-code]

### 6.6 Dead / merged (one-liners so nobody re-researches)

- **千千音乐 (QianQian, ex-百度音乐/千千静听)** — the brand/site `music.taihe.com` still serves a homepage, but its `/v1/search` API answers `errno 22001 "签名错误:缺少appid参数"` and the classic `tingapi.taihe.com` host is NXDOMAIN; the Meting `musicapi.taihe.com` recipe is likewise dead from this network. Not anonymously integrable. [live]
- **虾米音乐 (Xiami)** — ceased music service 2021-02-05 (announced 2021-01-05; pivoted to B2B 音螺). Dead. [official news]

### 6.7 Integration ranking for the fallback tier (ADR-0006 extension)

1. **KuWo** — verified anonymous end-to-end (legacy `searchMusicBykeyWord` → `songinfoandlrc`), plain JSON, no crypto, mainstream Cantopop present. Lowest cost per unit coverage; run candidates through the existing Matcher ladder; `lrclist` absent → null.
2. **MiGu** — verified anonymous (`pd.musicapp.migu.cn` search → `lyricUrl` plain LRC), zero crypto; SC bodies post-convert via TC converter; CJK-only query shaping required. Second-cheapest.
3. **LrcAPI (api.lrc.cx or self-host)** — the only anonymous route to Apple's trad-Chinese synced corpus (rescues 想寫好的功課-style gaps); must be Matcher-gated (fuzzy wrong-song risk verified) and, if the public instance is used, config-gated default-off with an honest note about third-party SPOF/legality.
4. Not recommended: KKBOX/friDay/MyMusic/Apple/Spotify/YT Music/Tidal (auth or gating), mojim/lrcgc/265e/xiaojiangclub/QianQian (dead, degraded, or zero marginal coverage).

### 6.8 Open questions

- Whether KuWo's `songinfoandlrc` ever returns word-level `kwlrc` for selected tracks (only `lrclist` observed; the mobile app's word-timed format wasn't reachable anonymously). [live, unresolved]
- Whether MiGu `duration` (frequently `null` in search results) can be obtained reliably from `resourceinfo.do` for duration-gated matching. [live, unresolved]
- LrcAPI's public-instance longevity and whether its Apple upstream path survives Apple rotating whatever unauthenticated path it scrapes. [live, unresolved]
- Whether lrcgc ever comes back from "站点升级中" (its historical LRC archive would be a CJK UGC supplement). [live, unresolved]
