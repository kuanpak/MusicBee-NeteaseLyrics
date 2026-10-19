# ADR-0007: Album-artwork backfill on playback

Date: 2026-10-03
Status: Accepted

## Context

Users of the plugin play local files that never had album art. The MusicBee
plugin API exposes everything needed to fix this without changing the plugin's
`PluginType` (feasibility evidence: `docs/album-artwork-research.md`):

- `Library_GetArtworkEx` — probes whether/where art exists, optionally returns bytes
- `Library_SetArtworkEx` — writes picture data for a library file
- `Library_CommitTagsToFile` — forces the physical file write
- `NotificationType.TrackChanged` + `ReceiveNotificationFlags.PlayerEvents`

`PluginType.ArtworkRetrieval` (host-mediated provider dispatch) was rejected:
`PluginType` is single-valued (`LyricsRetrieval = 2` vs `ArtworkRetrieval = 3`,
no combined type — vendored `MusicBeeInterface.cs:264-265`), and switching the
existing plugin's type would break lyric dispatch. A second DLL was rejected as
deployment overhead. The direct-write path has no type constraint.

## Decision

1. **Trigger**: `ReceiveNotification(TrackChanged)` (plugin now also sets
   `ReceiveNotificationFlags.PlayerEvents`). Probes art synchronously, then
   queues the network work on the thread pool — the notify path never blocks.
2. **Gate (opt-in)**: `embedArtwork` config flag, **default off** — embedding
   rewrites media files; that must be explicit.
3. **Never overwrite**: skip when real art exists — embedded (verified by
   actual picture bytes, not just the location flag) or any linked/thumb form.
4. **Phantom-record self-heal**: a library-DB record claiming `EmbedInFile`
   with no picture bytes (staged write lost to a restart) is treated as
   missing art and re-embedded. Without this, one lost flush blocks the
   track forever.
5. **Resolution** reuses the lyrics machinery: Custom10 `netease=` pin first,
   then `QueryBestMatch` (the full Matcher ladder, duration gate included).
   Art for the matched song's album is by definition the right cover — no
   album-level matcher is needed.
6. **Fetch ladder** (aligned with android-music-meta-updater's field-proven spec, 2026-10-19):
   QQ cover direct from the **album mid/pmid carried on the search result**
   (`SearchResultAlbum.picMid` — no second API call; falls back to `GetSong` when
   absent) → `y.gtimg.cn …T002R800x800M000{pmid}.jpg`; NetEase from
   `api/song/detail` (requires `Cookie: appver=1.5.0.75771;` — HTML error page
   without it; honors both `album.picUrl` and `al.picUrl` payload shapes) →
   `picUrl?param=800y800`; cross-source same-song alternates via the Matcher's
   same-song pool (free); **iTunes** (`itunes.apple.com/search`, HK storefront,
   keyless, Matcher-gated incl. duration Δ≤5s) when the Chinese catalogs serve
   nothing, artwork at `1200x1200bb`. Any embed still >2 MB after URL caps is
   **downsampled to ~1000 px JPEG q88** (GDI+, no new dependency) — downsample,
   never reject. Attribution line per embed:
   `album picture found [source=QQ|NETEASE|ITUNES bytes=N resized=bool]`.
7. **Persistence**: `Library_SetArtworkEx` stages the write into MusicBee's
   library; `Library_CommitTagsToFile` forces the flush (MusicBee defers
   physical writes while the track plays — an early restart can drop them,
   which is exactly how phantom records arise). `MB_RefreshPanels` updates UI.
8. **Negative cache**: 10-minute session cache keyed `artist|title` (mirrors
   `FallbackMissCache`), so unmatched tracks don't re-probe every play.
   Transient network failures are logged but not cached.

## Consequences

- Opted-in users get covers automatically as tracks play; library-wide
  coverage accrues naturally (no batch sweep — a manual command could later
  reuse the same core).
- Files grow by the cover size; mtime is preserved by MusicBee's own
  tag-write policy (`SettingId.FileTaggingPreserveModificationTime`).
- The write happens while the track plays; the flush is forced immediately,
  so a crash window remains only between stage and commit.
- QQ's DoSearchForQQMusicLite intermittently returns `code 2001` (login
  gating, seen live 2026-10-03); the NetEase path carries the feature alone
  when that happens — acceptable, same posture as lyrics.


## Amendments

- **2026-10-13**: tier 3 (iTunes) added after the 不在場 gap; also fixed the
  worker's early `return` on zero QQ+NetEase candidates which previously
  short-circuited any later tier, and replaced the supersede-guard (which
  silently skipped every track played after a different one) with
  synchronous tag capture in the TrackChanged callback.
- **2026-10-19**: ladder aligned to the android-music-meta-updater spec
  (`.album-art-ladder.md`): `SearchResultAlbum.picMid` carries the QQ cover key
  through the search mapping (rung 1, no second call); NetEase song/detail
  sends the mandatory `appver` cookie and accepts the `al` payload shape;
  >2 MB embeds are downsampled to ~1000 px JPEG q88 via GDI+ (TagLib#
  deliberately not adopted — `Library_SetArtworkEx` already writes APIC,
  zero new dependencies); attribution log line adopted
  (`album picture found [source=… bytes=… resized=…]`). Verified live:
  GLORIA (NetEase rung, 1,066,541-byte APIC on disk) and crash-adams
  California Girl (72,564 bytes). QQ rung code-verified only — QQ search
  was 2001-gated the whole session (95 rejections).

## Verification trail (2026-10-03)

- 誰許我夢 (exact tier, score 1.000): embedded 800×800-cap NetEase cover,
  APIC frame physically present on disk after flush.
- いばら: phantom record detected → re-embedded → APIC on disk.
- Tracks with art: probe skips, never overwritten (EmbedInFile bytes present,
  linked/thumb respected).
