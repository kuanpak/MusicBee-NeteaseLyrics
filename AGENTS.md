# Repository Guidelines

MusicBee plugin (`mb_NeteaseLyrics.dll`) that fetches synchronized lyrics from NetEase Cloud Music and QQ Music, optionally merging Chinese translations into the LRC output. Classic (non-SDK) .NET Framework 4.8 class library; deployed by copying the DLL into `C:\Program Files (x86)\MusicBee\Plugins\` and restarting MusicBee.

## Project Overview

- MusicBee loads the class `MusicBeePlugin.Plugin` from the built `mb_NeteaseLyrics.dll` and calls `RetrieveLyrics(...)` when it needs lyrics for the playing track.
- Search results from both providers are ranked with JaroWinkler string similarity; best match wins, second match is the retry fallback.
- Serilog writes daily-rolling logs to MusicBee's persistent storage (`Setting_GetPersistentStoragePath()` → `%APPDATA%\MusicBee`, i.e. `C:\Users\Jacky\AppData\Roaming\MusicBee\netease-YYYYMMDD.log`). Plugin config (`netease_config`) lives in the same folder.

## Architecture & Data Flow

```mermaid
flowchart LR
    MB[MusicBee host] -->|vtable marshal| PI[Plugin: MusicBeeInterface.cs]
    PI --> RL[RetrieveLyrics - NeteaseLyrics.cs]
    RL -->|tag pin: Custom10 netease=ID| Q[QueryBestMatch]
    RL -->|search| NE[NetEase API music.163.com]
    RL -->|search| QQ[QQMusicNativeApi u.y.qq.com]
    Q --> JW[JaroWinkler ranking]
    RL --> LY[RequestLyric - lrc + tlyric]
    LY --> LP[LyricProcessor.InjectTranslation]
    LP -->|LRC string| MB
```

1. **Host contract** — `MusicBeeInterface.cs` (vendored MusicBee API; do not edit) marshals the `MusicBeeApiInterface` struct by `ApiRevision` via `CopyMemory`. Lifecycle: `Initialise` → `Configure` (WinForms settings) → `SaveSettings` → `RetrieveLyrics` → `Close`/`Uninstall`.
2. **Lyrics callback** — `RetrieveLyrics(sourceFileUrl, artist, trackTitle, album, synchronisedPreferred, provider)` in `NeteaseLyrics.cs`. Returns `null` unless `provider == "Netease Lyrics (Jacky ver)"`. Re-reads raw title/artist tags (`NowPlaying_GetFileTag`) because MusicBee strips bracketed content.
3. **ID pinning** — a `Custom10` tag value like `netease=12345` (or a pasted URL, parsed by `TryParseNeteaseURL`) bypasses search entirely.
4. **Search** — NetEase `GET music.163.com/api/search/get/` and QQ `POST u.y.qq.com/cgi-bin/musicu.fcg` (`Api/Music/QQMusicNativeApi.cs`), normalized to `SearchResultSong` tagged with `Sources.NetEase`/`Sources.QQ`.
5. **Ranking** — `Similarity()`: JaroWinkler with weights artist 0.35 / album 0.1 / title 0.55; containment floor 0.9, accept ≥ 0.7.
6. **Lyric fetch** — NetEase `GET music.163.com/api/song/lyric?os=pc&id=...`; QQ `c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg` (jsonp wrapper stripped, Base64/UTF-8-decoded body).
7. **Merge & return** — `LyricProcessor.InjectTranslation` folds `tlyric` (translation) into `lrc` by matching time labels (`" / "` separator, skips `//` placeholders, ordinal-sorted); optional ToolGood.Words traditional→simplified conversion; LRC string returned to MusicBee.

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

## Development Commands

No package-manager scripts, linters, or CI. Build with MSBuild / Visual Studio 2022:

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

Runtime debugging: check `%APPDATA%\MusicBee\netease-*.log` (Serilog, Debug level, daily rolling).

## Code Conventions & Common Patterns

- **C# 7.3** — no `LangVersion` set; classic net48 project. No C# 8+ syntax (no switch expressions, nullable ref types, ranges, using declarations).
- **Namespaces** — root namespace `MusicBeePlugin`; API/utils use inherited `MusicLyricApp.Api.Music` / `MusicLyricApp.Utils` namespaces (ported from upstream MusicLyricApp). Keep new API code in `MusicLyricApp.*`.
- **DTO styles** — NetEase DTOs in `DataStucture.cs` use public *fields* (Serilog destructuring handled by `IncludePublicFieldsPolicy`); QQ models use auto-properties named to match raw JSON. No source-generated JSON.
- **Logging** — Serilog static `Log.*`; structured templates (`{id}`, `{@song}`); `Log.Error(ex, ...)` then rethrow at boundaries. Verbose `Log.Debug` on every network call and match decision.
- **Async** — none. MusicBee calls the plugin synchronously; use `WebClient`/`Thread.Sleep`, not `HttpClient`/`async`.
- **ReSharper suppressions** — `// ReSharper disable once UnusedMember.Global` on MusicBee-invoked lifecycle methods (called via reflection by the host); keep them.
- **Bumping version** — edit `AssemblyVersion` in `Properties/AssemblyInfo.cs` (drives the Release zip name; `AssemblyFileVersion` is stale at 1.0.0.0 — leave or sync it, zip uses AssemblyVersion only).

## Important Files

- `NeteaseLyrics.cs` — plugin entry: lifecycle, `RetrieveLyrics`, search/match logic, config persistence, Serilog init.
- `MusicBeeInterface.cs` — vendored host API (partial `Plugin` class, api struct, enums). Never edit.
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

- Test project: `..\NeteaseLyricsTests\` (in solution, outside this repo folder). xunit 2.9.2 `[Fact]`s + FluentAssertions 7.0.0.
- **Offline unit/contract tests**: `QQMusic\QQMusicBeanTests.cs` (Lite response deserialization contract), `F23.StringSimilarity\JaroWinklerTests.cs` (similarity edge cases incl. Chinese artist ordering).
- **Live-API integration tests**: `Integration\*.cs` — hit real QQ Music + NetEase endpoints via the plugin's own clients (`QQMusicNativeApi`, `Plugin.Query`). Tagged `Category=Integration`, serialized via `[Collection("NetworkApi")]` to respect rate limits. They double as canaries: if a provider gates the plugin's network stack again (as QQ did to `DoSearchForQQMusicDesktop` on 2026-08-28 with `code:2001`), these fail first. Skip when offline:
  ```
  vstest.console.exe ..\NeteaseLyricsTests\bin\Release\NeteaseLyricsTests.dll --TestCaseFilter:"Category!=Integration"
  ```
- Build both Release configs before running (test project is AnyCPU; main project's last build must be AnyCPU or the suite throws `BadImageFormatException`). Deployed plugin is built `x86`.
- Runtime verification: deploy to MusicBee and exercise lyric retrieval, then read `%APPDATA%\MusicBee\netease-*.log` (Serilog Debug-level).
- No CI, no coverage gates.
