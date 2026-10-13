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
6. **Fetch**: QQ cover from `GetSong(id).Album.Pmid/Mid` →
   `y.gtimg.cn/music/photo_new/T002R800x800M000{pmid}.jpg`; NetEase from
   `api/song/detail` → `album.picUrl?param=800y800` (search's album payload is
   slim — picId only, no URL); **iTunes fallback** (`itunes.apple.com/search`,
   HK storefront, keyless, Matcher-gated) when the QQ+NetEase ladder serves
   nothing, artwork at `1200x1200bb` — added 2026-10-13 after 不在場/馮允謙
   was absent from both Chinese catalogs while iTunes carried it (282 KB
   embed). Chinese-catalog embeds stay 800×800 ≈ 100-300 KB; original
   resolution runs multi-MB (誰許我夢: 3.4 MB at 1254×1254) and would bloat
   every track of an album with a duplicate.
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

## Verification trail (2026-10-03)

- 誰許我夢 (exact tier, score 1.000): embedded 800×800-cap NetEase cover,
  APIC frame physically present on disk after flush.
- いばら: phantom record detected → re-embedded → APIC on disk.
- Tracks with art: probe skips, never overwritten (EmbedInFile bytes present,
  linked/thumb respected).
