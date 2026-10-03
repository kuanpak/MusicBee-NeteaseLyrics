# Album Artwork Research: Can This Plugin Fetch & Attach Cover Art?

Compiled 2026-10-03 from primary sources: the vendored host contract (`MusicBeeInterface.cs` [local]), the **official MusicBee plugin SDK** — `C# Source3.1.zip` (rev-57 `MusicBeeInterface.cs` dated 2026-05-06 + official plugin template `TestCSharpDll.cs`, byte-identical to the live download at https://getmusicbee.com/download/plugins/MusicBeeInterface.cs except one cosmetic enum line) — a working third-party artwork-provider plugin read in full (tumuyan/MusicBeePlug_AlbumCover `master/Main.cs`), the MusicBee wiki API documentation, live endpoint probes executed this session (NetEase search/album-detail, QQ musicu.fcg Lite search, both providers' cover CDNs), and this repo's code. Source labels: [official] vendor/first-party · [source-code] upstream repo file · [community] wiki/forum by maintainers · [live] direct probe this session · [local] this repo.

---

## Verdict (interface capability first)

**FEASIBLE — the MusicBee plugin API fully supports adding/updating album artwork, and our plugin can reach every artwork function without any interface upgrade.**

1. **A dedicated host-mediated path exists**: `PluginType.ArtworkRetrieval` plugins implement `RetrieveArtwork(sourceFileUrl, albumArtist, album, provider)` and return a Base64 string of the image binary; MusicBee itself downloads, stores, and tags the art, honoring the user's own artwork-location preferences. Documented in the **official SDK template** (`TestCSharpDll.cs:113-118`: "return Base64 string representation of the artwork binary data from the requested provider / only required if PluginType = ArtworkRetrieval / return null if no artwork is found"; provider iteration at `:100`) and proven in production by tumuyan/MusicBeePlug_AlbumCover, which fetches covers from the *same* NetEase/QQ endpoints this plugin already queries. [official SDK + source-code]
2. **A direct write path also exists and is already marshaled for us**: `Library_SetArtworkEx(sourceFileUrl, index, byte[] imageData)` (api version 47 band) writes picture data for any library file. Our `MinApiRevision = 48` guarantees the host exposes the full vtable through the api-48 band, so Get/SetArtworkEx are callable today — no vendored-file refresh, no revision bump. [local: `MusicBeeInterface.cs:237-238,733-734` vs `NeteaseLyrics.cs:81`]
3. **Missing-art detection is first-class**: `Library_GetArtworkEx(..., retrievePictureData:false, ref pictureLocations, ref pictureUrl, ref imageData)` reports where the art lives (`PictureLocations`: `EmbedInFile`/`LinkToOrganisedCopy`/`LinkToSource`/`FolderThumb`) without transferring pixels — a cheap "is art missing?" probe. [local: `MusicBeeInterface.cs:733`, enum `:666-674`]
4. **The one genuine constraint is `PluginType` exclusivity**: the enum has `LyricsRetrieval = 2` and `ArtworkRetrieval = 3` as *distinct single values* — there is no combined type (closest hybrid: `TagOrArtworkRetrieval = 11`, about tagging, not lyrics). Our plugin declares `LyricsRetrieval` (`NeteaseLyrics.cs:76`), so the host-dispatched `RetrieveArtwork` path requires either a second small DLL typed `ArtworkRetrieval` (proven pattern) or a live test of whether the host dispatches `ArtworkRetrieval`-contract methods to a `LyricsRetrieval`-typed plugin that implements them (undocumented; do not rely on it). The `Library_SetArtworkEx` path has **no** type constraint — any plugin can call it. [local: `MusicBeeInterface.cs:260-275`; official SDK `MusicBeeInterface.cs:307,315`; template `:115`]

Everything else — cover-URL data availability, sizing, Base64 contract — is confirmed below with live probes.

---

## 1. Host Contract: Every Artwork-Related API in the Vendored Interface

All references are to the repo's `MusicBeeInterface.cs` (snapshot tag `#5772`). The struct is `[StructLayout(LayoutKind.Sequential)]` (`:16`) and fields marshal positionally — a member is *reachable* only when the running host's `ApiRevision` ≥ the band the member sits in. `Initialise` (`:19-37`) copies version-specific byte lengths and falls back to `Marshal.SizeOf(this)` for v3_0-class hosts (`:35-36`); the `MusicBeeVersion` gate is `:38-56`. Our declared floor is `MinApiRevision = 48` (`:14`, consumed at `NeteaseLyrics.cs:81`) ⇒ every host that loads us at all exposes bands ≤ 48 ⇒ **all rows below through the v47 band are guaranteed reachable**.

### 1.1 Artwork get/set on library files

| API | Struct field (line) | API band | Delegate (line) & signature |
|---|---|---|---|
| `Library_GetArtwork` | `:70-71` (marked `[Obsolete("Use Library_GetArtworkEx")]`) | base band (pre-v16) | `:732` — `string (string sourceFileUrl, int index)` — returns picture URL, deprecated |
| `Library_GetArtworkEx` | `:237` | **v47** (`// api version 47` at `:233`) | `:733` — `bool (string sourceFileUrl, int index, bool retrievePictureData, ref PictureLocations pictureLocations, ref string pictureUrl, ref byte[] imageData)` |
| `Library_SetArtworkEx` | `:238` | **v47** | `:734` — `bool (string sourceFileUrl, int index, byte[] imageData)` |
| `Library_GetArtworkUrl` | `:196` | v28 (`:195`) | `:732` — `string (string sourceFileUrl, int index)` |

Note: the official SDK interface (`C# Source3.1.zip:MusicBeeInterface.cs`, `MinApiRevision = 57` at its `:13`, dated 2026-05-06; byte-identical to https://getmusicbee.com/download/plugins/MusicBeeInterface.cs except one unrelated enum entry) carries the identical Get/SetArtworkEx pair at its `:254-255` with delegates at its `:904-905` — the vendored copy is not stale for artwork purposes. The official file additionally offers `Library_GetNoArtworkUrl` (api version 57 band, its `:280-281`) — a "no-artwork placeholder" URL getter we cannot reach without an interface refresh; not needed for this feature. [official, live]

### 1.2 Now-playing artwork getters (read-only)

| API | Struct field (line) | API band | Delegate (line) |
|---|---|---|---|
| `NowPlaying_GetArtwork` | `:103` | base band | `:785` — `string ()` |
| `NowPlaying_GetDownloadedArtwork` | `:155` | pre-v16 tail (after v15 group) | `:785` |
| `NowPlaying_GetArtworkUrl` | `:198` | v28 | `:785` |
| `NowPlaying_GetDownloadedArtworkUrl` | `:199` | v28 | `:785` |

### 1.3 Artist/soundtrack pictures (adjacent, not album art)

| API | Struct field (line) | API band | Delegate (line) |
|---|---|---|---|
| `NowPlaying_GetArtistPicture` | `:154` | pre-v16 tail | `:786` |
| `Library_GetArtistPicture` | `:187` | v25 (`:185`) | `:735` |
| `Library_GetArtistPictureThumb` / `NowPlaying_GetArtistPictureThumb` | `:197`, `:200` | v28 | `:737`, `:788` |
| `Library_GetArtistPictureUrls` / `NowPlaying_GetArtistPictureUrls` | `:204-205` | v30 (`:203`) | `:736`, `:787` |
| `NowPlaying_GetSoundtrackPictureUrls` | `:218` | v33 (`:211`) | `:787` |

### 1.4 Supporting surface

- `PluginType` (`:260-275`): `LyricsRetrieval = 2` (`:264`), `ArtworkRetrieval = 3` (`:265`), `TagRetrieval = 10` (`:272`), `TagOrArtworkRetrieval = 11` (`:273`). Single-valued; no lyrics+artwork combination exists. [local]
- `PictureLocations` flags (`:666-674`): `None = 0`, `EmbedInFile = 1`, `LinkToOrganisedCopy = 2`, `LinkToSource = 4`, `FolderThumb = 8` — how MusicBee reports/decides where art is stored. [local]
- `MetaDataType.Artwork = 40` (`:405`) — artwork as a (read-mostly) tag field. [local]
- `NotificationType.NowPlayingArtworkReady = 8` (`:317`) — fires when the host has artwork ready for the playing track; useful as a post-set refresh signal. [local]
- `ReceiveNotificationFlags` (`:295-303`): our plugin sets only `DownloadEvents = 0x8` (`NeteaseLyrics.cs:82`) — we do **not** currently receive `PlayerEvents` (`0x1`), hence no `TrackChanged`-driven work today. [local]
- Menu/command surface for a manual "fetch art" action: `MB_AddMenuItem` (field `:119`, delegate `:689`), `MB_RegisterCommand` (field `:129`, delegate `:691`). Library iteration: `Library_QueryFilesEx` (field `:212`, v33; delegate `:741`). [local]
- `SettingId.FileTaggingPreserveModificationTime = 2` (`:526`) — the user's file-write timestamp policy, honored by host-side tag/artwork commits. [local]
- `MB_RefreshPanels` (field `:117`, delegate `:687`) — cheap UI refresh after a write. [local]

### 1.5 The provider-dispatch contract (host-mediated path)

From the working artwork provider (tumuyan/MusicBeePlug_AlbumCover, `master/Main.cs`, read in full this session) and the wiki:

- `about.Type = PluginType.ArtworkRetrieval` (`Main.cs:46`). [source-code]
- `string[] GetProviders()` (`Main.cs:168-171`); the host iterates providers "one by one and passed to the RetrieveLyrics/RetrieveArtwork function in order set by the user in the MusicBee Tags(2) preferences screen **until a match is found**" (`Main.cs:166-167`) — i.e. the host only asks when art is missing or the user requests it. [source-code]
- **Official SDK template** (`C# Source3.1.zip:TestCSharpDll.cs`): `GetProviders` + provider-iteration comment `:100`, `RetrieveLyrics` stub `:106-111`, `RetrieveArtwork` stub `:113-118` — "return Base64 string representation of the artwork binary data … only required if PluginType = ArtworkRetrieval … return null if no artwork is found" with `//Return Convert.ToBase64String(artworkBinaryData)` example. [official]
- Note the parameter difference from `RetrieveLyrics`: artwork dispatch receives **albumArtist + album** (no track title, no duration, no `synchronisedPreferred`) — album-level matching, which is *easier* than what our `Matcher` already does. [source-code]
- That plugin queries `y.qq.com`, `music.163.com`, vgmdb, douban — the same anonymous endpoints this repo already uses. Provider dispatch + our data sources are proven compatible. [source-code] https://github.com/tumuyan/MusicBeePlug_AlbumCover

## 2. Data Availability: Cover URLs in Responses We Already Consume

### 2.1 QQ Music — zero extra requests

`QQMusicNativeApi.Search` (DoSearchForQQMusicLite, `Api/Music/QQMusicNativeApi.cs:33-67`) parses `req_1.data.body.item_song[]` into `QQMusicBean.Song` (`Models/QQMusicBean.cs:337-390`). Each song carries `Album` (`:342`) of type `SongAlbum` (`:375-388`) which **already has `Mid` (`:379`) and `Pmid` (`:381`)**.

Live probe (2026-10-03, exact plugin request shape incl. `comm:{ct:11, cv:"1003006", tmeAppID:"qqmusiclight"}`, `search_type:0`, query `晴天 周杰伦`):

```
item_song[0].album = { mid: 000MkMni19ClKG, pmid: 000MkMni19ClKG_5, name: 叶惠美 }  (title: 晴天)
```

Cover URL pattern (both verified live, HTTP 200 `image/jpeg`):

- `https://y.gtimg.cn/music/photo_new/T002R300x300M000000MkMni19ClKG.jpg` → 33,448 B [live]
- `https://y.gtimg.cn/music/photo_new/T002R800x800M000000MkMni19ClKG_5.jpg` (pmid, higher-res variant) → 183,710 B [live]

Size is encoded in the path segment (`R300x300`, `R500x500`, `R800x800`); `mid` alone suffices for 300/800. **The data is already in the DTO — the plugin's mapping simply discards it**: `NeteaseLyrics.cs:809-812` maps only `album.name` into `SearchResultAlbum` (whose shape, `DataStucture.cs:90-99`, carries just `id` + `name`). Adding art = stop dropping `Album.Mid`/`Album.Pmid` at mapping time, plus one `WebClient.DownloadData` for the JPEG.

### 2.2 NetEase — one extra request per track (or per album)

The old search endpoint this plugin uses (`music.163.com/api/search/get`, `NeteaseLyrics.cs:838-843`) returns a **slim** album object: `id`, `name`, `picId` — **no `picUrl`** (live: `{"id":255723258, "name":"晴天(深情版)", "picId":109951173569626660, …}`). [live]

Two ready remedies, both verified live 2026-10-03, anonymous, plain GET + JSON:

- `GET music.163.com/api/song/detail?ids=[<songId>]` → `songs[0].album.picUrl` + `blurPicUrl` (e.g. song 186016 → `https://p1.music.126.net/ZGffiDQZrGj5s_hnR1CNbg==/109951165566379710.jpg`). [live]
- `GET music.163.com/api/v1/album/<albumId>` → `album.picUrl` (e.g. album 255723258 → `https://p1.music.126.net/F0fTkmBTVykCa2o7Vgu1rQ==/109951173569626660.jpg`, picId-matched). Album-level call amortizes across all tracks of an album — the better choice for library sweeps. [live]

CDN behavior: `p1.music.126.net/...jpg` serves the full-res image (1.9 MB for the 叶惠美 cover); the resize suffix `?param=300y300` is accepted (HTTP 200) for smaller fetches. [live]

### 2.3 Fallback tier (lrclib/KuGou/KuWo/MiGu/LrcApi)

No album-art data in any of their responses (they are lyric-only corpora; MiGu candidates are pre-filtered on `lyricUrl`, `NeteaseLyrics.cs:661`). Art retrieval stays on the NetEase+QQ primary tier. [local]

### 2.4 What the matcher gives us for free

`QueryBestMatch` (`NeteaseLyrics.cs:499-546`) already resolves the *correct catalog entry* — the exact same resolution album art needs. For QQ-sourced candidates the album mid/pmid rides along in `SearchResultSong`'s source payload once mapping stops discarding it; for NetEase, the chosen `song.id`/`album.id` feeds the detail call. **No new matching logic is required**: art for the matched song's album is by definition the right cover. [local]

## 3. Integration Design Options

| # | Design | Mechanism | Pros | Cons |
|---|---|---|---|---|
| **A** | **Second tiny DLL, `PluginType.ArtworkRetrieval`, sharing `Matcher` + API clients** | Implements `GetProviders` + `RetrieveArtwork` returning `Convert.ToBase64String(jpeg)`; host downloads/tags/stores per user prefs | Proven pattern (tumuyan); art appears in Tags(2) provider ladder → respects user ordering, only called when art missing; zero destructive writes by us; album-level params (albumArtist+album) simplify matching; reuses QQ mid already in DTO | Second deployable to build/deploy/version (`mb_*.dll` naming, x86); duplicated Initialise/Configure boilerplate; art fetch cadence tied to host art policy, not our lyric flow |
| **B** | **Self-serve inside `RetrieveLyrics`** via `Library_GetArtworkEx` (detect) + `Library_SetArtworkEx` (write) | After a successful lyric match: probe art (`retrievePictureData:false`, check `PictureLocations == None`), fetch cover bytes, `SetArtworkEx(sourceFileUrl, 0, bytes)` | One DLL, no type change, works today (rev 48 ≥ 47); piggybacks on existing match; fully under our control/gating | **Bypasses user's provider ordering** (we act even if user prefers Last.fm etc.); `SetArtworkEx` rewrites the audio file (embedded art = destructive; honors MusicBee's own storage prefs only partially); fires on every lyric fetch unless gated by a negative cache; unexpected side-effect for a "lyrics" plugin — must be opt-in config |
| **C** | Implement `RetrieveArtwork` on the *existing* `LyricsRetrieval`-typed plugin | Hope the host dispatches it | Cheapest if it works | **Undocumented and unverified** — the wiki scopes `RetrieveArtwork` to `ArtworkRetrieval`-typed plugins and the enum is exclusive; needs a live test before any reliance; if silent, feature just never runs |
| **D** | Manual command: `MB_AddMenuItem` "Fetch missing artwork" + `Library_QueryFilesEx` sweep | Iterate library files missing art, run matcher, `SetArtworkEx` | Batch coverage of library, not just playing track; explicit user intent; no background surprises | Most new UI code; same destructive-write caveats as B |

**Recommendation: A** for the clean host-respecting path (it is also the only option where MusicBee — not the plugin — owns file writes), with **B** as the pragmatic single-DLL variant if a second artifact is unacceptable (gated behind an opt-in checkbox, negative-cached, `PictureLocations.None`-only). **C** must be live-tested before counting on it; **D** is a natural later add-on on top of A's or B's fetch core.

For B, the missing-art probe is: `Library_GetArtworkEx(url, 0, false, ref loc, ref picUrl, ref null)` → treat `loc == PictureLocations.None` (or `false` return) as missing; after a `SetArtworkEx` success, `MB_RefreshPanels()` updates the UI (and `NowPlayingArtworkReady` semantics suggest the host re-reads art on demand). [local interface + inference]

## 4. Risks & Constraints

- **Destructive file writes (option B/D)**: `Library_SetArtworkEx` embeds picture data — for `EmbedInFile`-configured libraries this rewrites the audio file (ID3v2 APIC / FLAC METADATA_BLOCK). Corrupt-write risk is low (host-managed) but the plugin now mutates media files as a side effect of lyric fetching. Mitigations: opt-in config, `PictureLocations.None` gate, negative result cache (keyed like `FallbackCacheKey`), never overwrite existing art. The host honors `FileTaggingPreserveModificationTime` (`:526`) for its own commits. [local + inference]
- **Provider-ordering bypass (B/D)**: MusicBee's Tags(2) artwork provider ladder exists exactly to let users choose art sources; self-writing on lyric fetch ignores it. Users running dedicated art plugins (e.g. the built-in Last.fm/Google providers, or tumuyan's) may get double-fetches or conflicting art. [community wiki + inference]
- **`PluginType` exclusivity (A/C)**: `LyricsRetrieval` vs `ArtworkRetrieval` are distinct enum values (`:264-265`); switching our existing plugin's type would break lyric dispatch. A second DLL or a live test of C is required — this is the *only* interface-level limitation found, and it is architectural, not capability-level. [local]
- **Sync-only, playback-driven lifecycle**: `RetrieveLyrics` fires when the host wants lyrics for the playing track (or on manual lyric search). Under B, art backfill inherits that cadence — library-wide coverage only via D. Under A, cadence is the host's art policy. Our `ReceiveNotifications = DownloadEvents` (`NeteaseLyrics.cs:82`) delivers no `TrackChanged`; switching to `PlayerEvents` would be needed for any event-driven design. [local]
- **x86 / net48 host**: host is a 32-bit .NET Framework process (deploy target is x86 Release, per repo convention). Cover payloads are trivial (33 KB–1.9 MB `byte[]`; Base64 ≈ +33%); no memory/streaming concern. `WebClient` (the repo's mandated HTTP stack) handles both CDNs fine — verified via curl-class Schannel clients this session. [local + live]
- **Image format**: wiki notes uncertainty about accepted formats; the reference provider returns QQ JPEG and works — JPEG (and NetEase JPEG) is the safe choice; QQ also serves PNG at `T002R300x300M000{mid}.png`-style paths if ever needed. [community + source-code + live]
- **QQ `pmid` vs `mid`**: `pmid` (`…_N` suffix) selects a specific uploaded variant and unlocks the higher-res URL; both verified 200. Either is stable; prefer `mid` for uniformity, `pmid` when present and larger. [live]
- **NetEase rate posture**: one extra anonymous GET per matched track (or per album) — far below the soft-limit posture already documented for search/lyric in `docs/lyrics-api-research.md`. [live + prior research]

## 5. Sources

**Primary (host contract)**
- `MusicBeeInterface.cs` (vendored, repo root, snapshot `#5772`) — artwork APIs `:70-71, :103, :154-155, :187, :196-200, :204-205, :218, :237-238`; delegates `:732-737, :784-788`; `PluginType` `:260-275`; `PictureLocations` `:666-674`; `MetaDataType.Artwork` `:405`; `NotificationType.NowPlayingArtworkReady` `:317`; `ReceiveNotificationFlags` `:295-303`; marshalling `:16-56`; `MinApiRevision = 48` `:14`.
- Official current interface file, downloaded 2026-10-03: https://getmusicbee.com/download/plugins/MusicBeeInterface.cs (ApiRevision 57; GetArtworkEx/SetArtworkEx at its `:254-255`, delegates `:902-904`; `Library_GetNoArtworkUrl` at its `:280-281`).
- Official SDK package `C# Source3.1.zip` (user-provided, local path `C:\Users\Jacky\source\repos\LasmGratel\C# Source3.1.zip`): rev-57 `MusicBeeInterface.cs` + plugin template `TestCSharpDll.cs`; verified byte-identical to the live official download (single cosmetic diff: `SkinInputComboBoxButton = 9` enum entry present only in the zip copy). Get/SetArtworkEx at zip's `MusicBeeInterface.cs:254-255` (delegates `:904-905`); `RetrieveArtwork` contract at `TestCSharpDll.cs:113-118`.

**Reference implementation (artwork provider)**
- tumuyan/MusicBeePlug_AlbumCover — https://github.com/tumuyan/MusicBeePlug_AlbumCover · `master/Main.cs` read in full: `PluginType.ArtworkRetrieval` `:46`, provider iteration comment `:166-167`, `GetProviders` `:168-171`, `RetrieveArtwork` `:173-176`.

**Documentation**
- MusicBee Wiki API Documentation (RetrieveArtwork/GetProviders contract): https://musicbee.fandom.com/wiki/API_Documentation

**Live probes (2026-10-03, anonymous, Schannel-class clients)**
- QQ search `POST u.y.qq.com/cgi-bin/musicu.fcg` (DoSearchForQQMusicLite, plugin-exact params) → `item_song[].album.{mid,pmid}` present.
- QQ covers: `https://y.gtimg.cn/music/photo_new/T002R300x300M000000MkMni19ClKG.jpg` (200, 33,448 B) · `…T002R800x800M000000MkMni19ClKG_5.jpg` (200, 183,710 B).
- NetEase search `music.163.com/api/search/get` → slim album (`picId`, no `picUrl`); `api/song/detail?ids=[186016]` and `api/v1/album/255723258` → full `album.picUrl`.
- NetEase CDN: `p1.music.126.net/ZGffiDQZrGj5s_hnR1CNbg==/109951165566379710.jpg` (200, 1,913,288 B; `?param=300y300` accepted, 200).

**This repo**
- `NeteaseLyrics.cs` — type/notification declaration `:76-82`; `RetrieveLyrics` `:248-272`; tag addressing `:275-282`; QQ mapping that drops `Album.Mid/Pmid` `:799-816`; NetEase search `:828-843`; `GetProviders`/`ReceiveNotification` `:1006-1012`.
- `Models/QQMusicBean.cs` — `Song.Album` `:342`; `SongAlbum.Mid` `:379`, `.Pmid` `:381`.
- `DataStucture.cs` — `SearchResultSong` `:33-41`; `SearchResultAlbum` (no pic field) `:90-99`.
- `Api/Music/QQMusicNativeApi.cs` — `Search` `:33-67`.

**Prior repo research cross-referenced**: `docs/lyrics-api-research.md` (host contract, endpoint health, rate posture), `docs/synced-lyrics-source-research.md` (fallback tier shapes).

## Open questions

- Whether the host dispatches `RetrieveArtwork` to a plugin typed `LyricsRetrieval` that implements it (option C) — undocumented everywhere, *including the official SDK template* (its `:115` scopes the method to `PluginType = ArtworkRetrieval`); requires a live test with a debug build. [unverified]
- Whether MusicBee ever dispatches `RetrieveLyrics`-style calls to a plugin typed `TagOrArtworkRetrieval` — same open question, mirrored; relevant only if we consider switching type. [unverified]
- Exact `Library_SetArtworkEx` storage behavior when the library is configured for `LinkToOrganisedCopy`/`FolderThumb` vs `EmbedInFile` (does it follow the user's Tools→Options→Tags storage policy, or always embed?) — interface file is silent; empirically checkable in one session. [unverified]

## Appendix: Official SDK package in hand

- `C:\Users\Jacky\source\repos\LasmGratel\C# Source3.1.zip` is the official MusicBee plugin SDK (rev-57 `MusicBeeInterface.cs` dated 2026-05-06 + the official plugin template `TestCSharpDll.cs`). Verified byte-identical to the live official download except one cosmetic enum line. If we ever refresh the vendored `MusicBeeInterface.cs`, copy from this zip. Refreshing would unlock `Library_GetNoArtworkUrl` (api 57) and nothing else artwork-relevant.
