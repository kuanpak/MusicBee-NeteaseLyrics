# Repository Guidelines

MusicBee plugin (`mb_NeteaseLyrics.dll`) that fetches synchronized lyrics from NetEase Cloud Music and QQ Music, optionally merging Chinese translations into the LRC output, and backfills missing album artwork (opt-in, ADR-0007). Classic (non-SDK) .NET Framework 4.8 class library; deployed by copying the DLL into `C:\Program Files (x86)\MusicBee\Plugins\` and restarting MusicBee.

## Project Overview

- MusicBee loads the class `MusicBeePlugin.Plugin` from the built `mb_NeteaseLyrics.dll` and calls `RetrieveLyrics(...)` when it needs lyrics for the playing track.
- Candidates from both providers are ranked by the pure `Matcher` engine (`Matcher.cs`, docs/adr/0001-0003, 0005, 0006): exact-match tier → scored tier (threshold 0.7 + margin 0.05 vs distinct songs + duration gate Δ≤5s) → relaxed pass preserving legacy recall under a core-title floor (JW ≥ 0.5; band-member solo work with a perfect artist score can no longer ride into the relaxed win). Lyric-fetch fallback retries only same-song alternates (other provider's copy), never a different song. A fallback tier (ADR-0006) consults lrclib.net + KuGou + KuWo + MiGu + LrcAPI (config-gated, default on) whenever the primary tier serves nothing — matched-null, all same-song bodies empty, or unsynced-text-only when the host prefers synced (requireSynced mode: only synced fallback bodies accepted, never displacing primary unsynced text with fallback unsynced) — querying with RAW (un-SC-converted) tags; its candidates run through the same Matcher ladder as `Sources.Lrclib`/`Sources.KuGou`/`Sources.KuWo`/`Sources.MiGu`/`Sources.LrcApi` `SearchResultSong`s; signed KuGou lyric search (MD5 over sorted params) + unsigned `fmt=lrc` download; KuWo legacy kt-search + m-host lrclist→LRC join; MiGu pd.musicapp.migu.cn search + plain lyricUrl; LrcAPI advance (Matcher-gated, default-off) for Apple-TTML corpus; line-level LRC only, unsynced text as the ADR-0004 floor.
- Album-artwork backfill (ADR-0007, `ArtworkBackfill.cs`, ladder aligned to android-music-meta-updater spec 2026-10-19): on `TrackChanged`, if the playing track has no artwork (probe verifies actual picture bytes, so phantom library records self-heal), the matched song's album cover is fetched — QQ direct from `SearchResultAlbum.picMid` carried by the search (`y.gtimg.cn …R800x800M000…jpg`, no second call; `GetSong` recovery if mid absent), NetEase `api/song/detail` (needs `Cookie: appver=1.5.0.75771;`, `album.picUrl`/`al.picUrl`, `?param=800y800`), iTunes `itunes.apple.com/search` HK Matcher-gated `1200x1200bb` third tier — and embedded via `Library_SetArtworkEx` + `Library_CommitTagsToFile`; >2 MB embeds downsample to ~1000px JPEG q88 (GDI+). Opt-in `embedArtwork` (default off — rewrites media files); existing/linked art never touched; 10-min miss cache; attribution log `album picture found [source=… bytes=… resized=…]`.
- Serilog writes daily-rolling logs to MusicBee's persistent storage (`Setting_GetPersistentStoragePath()` → `%APPDATA%\MusicBee`, i.e. `C:\Users\Jacky\AppData\Roaming\MusicBee\netease-YYYYMMDD.log`). Plugin config (`netease_config`) lives in the same folder.

## Architecture & Data Flow

```mermaid
flowchart LR
    MB[MusicBee host] -->|vtable marshal| PI[Plugin: MusicBeeInterface.cs]
    PI --> RL[RetrieveLyrics - NeteaseLyrics.cs]
    RL -->|tag pin: Custom10 netease=ID| Q[QueryBestMatch]
    RL -->|search| NE[NetEase API music.163.com]
    RL -->|search| QQ[QQMusicNativeApi u.y.qq.com]
    Q --> JW[Matcher ladder: exact / scored / relaxed]
    RL --> LY[RequestLyric - lrc + tlyric]
    LY --> LP[LyricProcessor.InjectTranslation]
    LP -->|LRC string| MB
    MB -.->|TrackChanged notification| AW[ArtworkBackfill.cs - ADR-0007]
    AW -->|probe GetArtworkEx / embed SetArtworkEx + CommitTagsToFile| MB
    AW -->|resolve: pin or Matcher ladder| Q
    AW -->|cover fetch| NE

1. **Host contract** — `MusicBeeInterface.cs` (vendored MusicBee API; do not edit) marshals the `MusicBeeApiInterface` struct by `ApiRevision` via `CopyMemory`. Lifecycle: `Initialise` → `Configure` (WinForms settings) → `SaveSettings` → `RetrieveLyrics` → `Close`/`Uninstall`.
2. **Lyrics callback** — `RetrieveLyrics(sourceFileUrl, artist, trackTitle, album, synchronisedPreferred, provider)` in `NeteaseLyrics.cs`. Returns `null` unless `provider == "Netease Lyrics (Jacky ver)"`. Re-reads raw title/artist tags (`NowPlaying_GetFileTag`) because MusicBee strips bracketed content.
3. **ID pinning** — a `Custom10` tag value like `netease=12345` (or a pasted URL, parsed by `TryParseNeteaseURL`) bypasses search entirely.
4. **Search** — NetEase `GET music.163.com/api/search/get/` and QQ song search in `Api/Music/QQMusicNativeApi.cs` returning a unified `Song[]`: **primary** zzc-signed `POST u.y.qq.com/cgi-bin/musics.fcg?sign=…` (PC comm `ct:"19" cv:"2151"`, `DoSearchForQQMusicDesktop`, per-request 37-char `searchid`; results under the mirrored request key `music.search.SearchCgiService` → `data.body.song.list[]`). The signature (`QqZzcSign`, SHA1 index-pick + XOR/base64) covers the **exact serialized body**, so the payload is serialized once, signed, and sent as that same string via `SendJsonBodyPost`. **Fallback** unsigned `POST u.y.qq.com/cgi-bin/musicu.fcg` `DoSearchForQQMusicLite` (`req_1.data.body.item_song[]`) when the signed call fails/empties. History: Desktop unsigned gated 2026-08-28, Lite gated ~2026-10-13 (inner code 2001), legacy Soso `client_search_cp` HTTP 500 by 2026-12-08 and removed — see `docs/qq-search-gating-2026-11-08.md`. Normalized to `SearchResultSong` tagged `Sources.NetEase`/`Sources.QQ`; `SignedSearchResult.ToSongs()` returns the shared `Song` DTO.
5. **Ranking** — `Matcher.BestMatch` (`QueryBestMatch` adapter in `NeteaseLyrics.cs`): exact tier (normalized title + artist-set equality), scored tier (artist-set Jaccard 0.35 + album JW 0.1 + core-title JW 0.55; margin rule vs distinct songs), duration gate (Δ≤5s when both known — `NowPlaying_GetDuration()` is ms, converted; unknown never vetoes), relaxed fallback. Title normalization strips bracket qualifiers, feat fragments, version suffixes (`- Instrumental`), leading numbers, zero-width chars; folds punctuation; converts script. Artist sets are order-insensitive with containment equivalence (`Sherman 潘靜文` = `潘静文`).
6. **Lyric body selection** (ADR-0004) — every same-song candidate is fetched QQ-first and its body evaluated under the preference order **synced > translation > QQ** (early-exit on synced+translation; `IsBetterBody` compares translation presence). Unsynced text is the beats-nothing floor: served cleaned (`CleanUnsyncedLyric` strips QQ's metadata preamble at the `Lyrics:` marker) only when no synced body exists anywhere. Fetches: NetEase `GET music.163.com/api/song/lyric?os=pc&id=...&lv=-1&kv=-1&tv=-1`; QQ `c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg` (jsonp wrapper stripped, Base64/UTF-8-decoded; `-1901` = no lyric at source, `1101` = bad mid — logged with id).
7. **Merge & return** — `LyricProcessor.InjectTranslation` folds `tlyric` (translation) into `lrc` by matching time labels (`" / "` separator, skips `//` placeholders, ordinal-sorted); optional SC→TC via `TraditionalChineseConverter.cs` (fixes ToolGood.Words 3.0.3.3 dictionary defects: `一个→一個` not `一箇`, zodiac `丑` never becomes `醜`); unsynced text is TC-converted too; LRC string returned to MusicBee.

8. **Album-artwork backfill** (ADR-0007, `ArtworkBackfill.cs`) — opt-in (`embedArtwork`, default off). On `TrackChanged`, probes art via `Library_GetArtworkEx` (with picture data: a location flag claiming `EmbedInFile` with no bytes is a phantom library record — treated as missing and re-embedded; linked/thumb art is respected and never touched). Resolution reuses the lyric machinery: Custom10 `netease=` pin, else `QueryBestMatch`. Cover fetch: QQ `GetSong → Album.Pmid/Mid → y.gtimg.cn …T002R800x800M000{pmid}.jpg`; NetEase `api/song/detail → album.picUrl?param=800y800` (search payload is slim). `Library_SetArtworkEx` + `Library_CommitTagsToFile` embed and flush; `MB_RefreshPanels` refreshes UI. Network work runs on the thread pool; misses are negative-cached 10 min (`ArtworkMissCache`).

**Patterns to preserve:** all HTTP is synchronous `WebClient` (`System.Net.Http` is NOT referenced — keep it that way). All JSON is reflection-based Newtonsoft via `Utils/JsonUtils.cs` extensions (`ToEntity<T>`/`ToJson<T>`). Errors: catch/log at the `RetrieveLyrics` boundary, then rethrow.

## Key Directories

| Path | Purpose |
|---|---|
| `.` (root) | Plugin entry (`NeteaseLyrics.cs`), LRC merging (`LyricProcessor.cs`), DTOs (`DataStucture.cs` — typo is intentional, don't rename) |
| `Api/Music/` | Provider clients: `BaseNativeApi.cs` (WebClient + headers/UA/cookie plumbing), `QQMusicNativeApi.cs` |
| `Models/` | `QQMusicBean.cs` — nested POCOs mirroring raw QQ JSON |
| `Utils/` | `JsonUtils.cs` — Newtonsoft extensions |
| `F23.StringSimilarity/` | Vendored MIT library (feature23/StringSimilarity). Only `JaroWinkler` is consumed. Do not restyle or replace with the NuGet package |
| `packages/` | Restored packages for the **test project** (main project uses PackageReference) |
| `MusicBeeInterface.cs` | Vendored MusicBee API source — compiled in, never edit |
| `ArtworkBackfill.cs` | Album-art backfill on TrackChanged (ADR-0007): probe, match, fetch, embed |

## Development Commands

No package-manager scripts, linters, or CI. Build with MSBuild / Visual Studio 18 (Visual Studio 2022 also builds the solution, but 18 is the toolchain for all builds):

```powershell
# Build (x86 matches MusicBee's 32-bit host; AnyCPU also works)
msbuild NeteaseLyrics.sln /p:Configuration=Release /p:Platform=x86

# Output
#   bin\x86\Release\mb_NeteaseLyrics.dll   (single file — Costura embeds all deps)
#   pkg\NeteaseLyrics_1.8.1.0.zip          (Release-only AfterBuild zip, uses AssemblyVersion)

# Deploy (manual — no automated deploy step in the repo)
#   close MusicBee, then:
copy bin\x86\Release\mb_NeteaseLyrics.dll "C:\Program Files (x86)\MusicBee\Plugins\"
#   restart MusicBee (deploy needs admin elevation; MusicBee holds a lock on the DLL while running)

# Tests (project lives in sibling dir ..\NeteaseLyricsTests, part of the solution)
vstest.console.exe ..\NeteaseLyricsTests\bin\Debug\NeteaseLyricsTests.dll
```

Runtime debugging: check `%APPDATA%\MusicBee\netease-*.log` (Serilog, Debug level, daily rolling). Id-complete trail per fetch: `QQ SendJsonBodyPost: …` (signed musics.fcg search + its body, Debug) → `QQ signed search inner code …` (signed call answered but was gated, e.g. 2001) / `QQ signed search request failed` (signed call threw) → `QQ signed search empty, falling back to musicu.fcg Lite` (signed→Lite hop) → `QQ SendJsonPost: …` + `QQ musicu Lite fallback inner code …` (Lite fallback fired, with inner code on failure) → `QQ search returned no songs (signed + musicu Lite both empty)` → `QQ Song: id: …` (ingest) → `Library duration for gate: Ns` → `Similarity. Result=… {"id":…}` (per candidate; legacy format the corpus extractor parses) → `Match[exact|scored|relaxed|null] {id} …` (decision + tier) → `lrclib GET /api/get|/api/search: …` + `KuGou lyric search: …` + `KuGou download: id=… contenttype=…` + `KuWo search: …` + `KuWo lyric fetch: musicId=…` + `MiGu search: …` + `MiGu lyric fetch: …` + `LrcAPI advance search: …` (fallback tier per-call, Debug) → `Fallback tier found nothing…` / `Fallback lyric served: {source} ({sync|unsynced}) …` (fallback outcome) → `QQ RequestLyric {id}` / `NetEase RequestLyric:{id}` (fetch, with retcode on failure) → `Lyric body selected: {id} ({source}, …)` or `Serving cleaned unsynced lyric …` or `Serving fallback synced lyric (primary offered unsynced only)`.

Artwork backfill trail (ADR-0007, on `TrackChanged`): `Artwork probe: …` (no art / already present / linked / phantom record) → `QQ Song`/`Similarity`/`Match[…]` (same ladder lines as lyrics) → `Artwork embedded ({source}, {bytes} bytes) for {file}` or `Artwork backfill found nothing for {title} / {artist}`. `Library_CommitTagsToFile` forces the physical write; MusicBee otherwise stages it and can drop it on restart.

## Code Conventions & Common Patterns

- **C# 7.3** — no `LangVersion` set; classic net48 project. No C# 8+ syntax (no switch expressions, nullable ref types, ranges, using declarations).
- **Namespaces** — root namespace `MusicBeePlugin`; API/utils use inherited `MusicLyricApp.Api.Music` / `MusicLyricApp.Utils` namespaces (ported from upstream MusicLyricApp). Keep new API code in `MusicLyricApp.*`.
- **DTO styles** — NetEase DTOs in `DataStucture.cs` use public *fields* (Serilog destructuring handled by `IncludePublicFieldsPolicy`); QQ models use auto-properties named to match raw JSON. No source-generated JSON.
- **Logging** — Serilog static `Log.*`; structured templates (`{id}`, `{@song}`); `Log.Error(ex, ...)` then rethrow at boundaries. Verbose `Log.Debug` on every network call and match decision.
- **Async** — none. MusicBee calls the plugin synchronously; use `WebClient`/`Thread.Sleep`, not `HttpClient`/`async`.
- **ReSharper suppressions** — `// ReSharper disable once UnusedMember.Global` on MusicBee-invoked lifecycle methods (called via reflection by the host); keep them.
- **Bumping version** — edit `AssemblyVersion` in `Properties/AssemblyInfo.cs` (drives the Release zip name; `AssemblyFileVersion` is stale at 1.0.0.0 — leave or sync it, zip uses AssemblyVersion only).

## Important Files

- `NeteaseLyrics.cs` — plugin entry: lifecycle, `RetrieveLyrics`, search/lyric fetch, config persistence, Serilog init.
- `Matcher.cs` — pure matching engine (two-pass ladder). No network, no MusicBee API — durations passed in. `docs/adr/0001-0003` + `CONTEXT.md` document the design decisions and glossary.
- `TraditionalChineseConverter.cs` — SC→TC with dictionary-defect corrections.
- `LyricProcessor.cs` — LRC translation merge.
- `Api/Music/BaseNativeApi.cs`, `Api/Music/QQMusicNativeApi.cs` — HTTP clients (WebClient, UA/Referer/Cookie headers, jsonp unwrapping).
- `NeteaseLyrics.csproj` — non-SDK net48; PackageReference deps: Costura.Fody 5.7.0, MSBuildTasks 1.5.0.235, Newtonsoft.Json 13.0.3, Serilog.Sinks.File 6.0.0, ToolGood.Words 3.0.3.3.
- `FodyWeavers.xml` — `<Costura />` embeds all copy-local refs → single-file DLL (expect no loose DLLs in output).
- `README.MD` — bilingual user doc (install, Custom10 pinning, provider priority).

## Runtime/Tooling Preferences

- **Target**: .NET Framework 4.8, x86 preferred (MusicBee is 32-bit). Windows-only; no Bun/Node/anything else involved.
- **Restore**: main project restores via `dotnet restore`/msbuild PackageReference; the test project is packages.config-style and restores into this repo's `packages/` dir — build the **solution**, not the csproj alone, or restore both.
- **Costura/Fody**: after touching `FodyWeavers.xml`, clean-build. Refs are embedded as compressed resources; the deployable artifact is exactly one DLL.
- **Testing against the host** requires MusicBee installed at `C:\Program Files (x86)\MusicBee\` — plugin cannot run standalone.

## Testing & QA

- **Offline unit/contract tests**: `Matching\MatcherTests.cs` (ladder tiers, normalization, artist sets, incident pins — Ms. Icy punctuation/units, Forward 最后旅程 fallback, STAY exact-tier), `Matching\CorpusRegressionTests.cs` (replays the full 188-track production corpus from `corpus.json`; pins no-wrong-family, exact-tier injectivity, NULLs confined to adjudicated cover-only pools, named wins), `QQMusic\QQMusicBeanTests.cs` (Lite response deserialization contract), `QQMusic\QqZzcSignTests.cs` (zzc signature against independent Python reference vectors incl. Jixun's published one), `QQMusic\QQMusicSignedSearchTests.cs` (signed response contract under the mirrored request key), `F23.StringSimilarity\JaroWinklerTests.cs`.
- **Live-API integration tests**: `Integration\*.cs` — hit real QQ Music + NetEase endpoints via the plugin's own clients (`QQMusicNativeApi`, `Plugin.Query`). Tagged `Category=Integration`, serialized via `[Collection("NetworkApi")]` to respect rate limits. They double as canaries: if a provider gates the plugin's network stack again (as QQ did to `DoSearchForQQMusicDesktop` on 2026-08-28 with `code:2001`), these fail first. Skip when offline:
  ```
  vstest.console.exe ..\NeteaseLyricsTests\bin\Release\NeteaseLyricsTests.dll --TestCaseFilter:"Category!=Integration"
  ```
- Build both Release configs before running (test project is AnyCPU; main project's last build must be AnyCPU or the suite throws `BadImageFormatException`). Deployed plugin is built `x86`.
- Runtime verification: deploy to MusicBee and exercise lyric retrieval, then read `%APPDATA%\MusicBee\netease-*.log` (Serilog Debug-level).
- No CI, no coverage gates.
