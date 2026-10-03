# Netease Lyrics Plugin

MusicBee lyrics-retrieval plugin. This glossary pins the matching domain: how a playing track is matched to a catalog song so its lyrics can be fetched — and, since ADR-0007, how a missing album cover is resolved and embedded using the same matching.

## Language

**Candidate**:
A catalog song returned by a provider search, considered as a possible match for the playing track.

**Wrong match**:
A candidate accepted that is a different song/recording than the playing track; wrong lyrics served silently.
_Avoid_: false positive, bad match

**Missed match**:
The correct song exists in the catalog but no candidate is accepted; no lyrics served.
_Avoid_: false negative, miss

**Strict pass**:
The first matching pass: text score above threshold AND duration within tolerance. Unknown duration never vetoes.
_Avoid_: exact pass, filtered pass

**Relaxed pass**:
The fallback pass, run only when the strict pass accepts nothing. Behaves like the legacy matcher except for a core-title floor (ADR-0005): candidates whose normalized core title is under 0.5 title similarity to the playing track are ineligible.
_Avoid_: fallback pass, loose pass

**Fallback tier**:
The providers (lrclib, KuGou) consulted only when the primary NetEase+QQ search serves nothing: no acceptable match, every same-song lyric body empty, or unsynced text only when the host prefers synced lyrics (where only a synced fallback body is accepted). Never consulted in parallel with the primary tier.
_Avoid_: secondary provider, backup source

**Duration gate**:
The strict-pass tolerance check comparing playing-track duration to candidate duration.

**Qualifier**:
Bracketed title suffix denoting a release variant, e.g. `（DJ版）`, `(Live)`, `(Explicit)`. Stripped before title scoring; retained for tie-breaking.
_Avoid_: tag, suffix, annotation

**Exact match**:
A candidate whose normalized core title and artist set both equal the playing track's. Ranks above all scored candidates and bypasses the margin rule, but still subject to the duration gate.

**Core title**:
The title with qualifiers and leading track numbers removed — the string title similarity is computed on.

**Cover**:
A candidate by a different artist performing the same song. Rejected when no candidate shares an artist with the playing track.

**Script normalization**:
Converting traditional and simplified Chinese to one form before comparison. Does not extend to Hangul romanization.

**Cross-contamination**:
One catalog id accepted for two different library songs. Matcher must never produce this.

## Lyric body selection

**Body**:
A provider's lyric payload for a song: the main text plus optionally a translation track.

**Synced body**:
A body whose main text carries `[mm:ss]` time tags. Preferred over unsynced.

**Unsynced text**:
A body without time tags, often prose with a metadata preamble. Served only when no synced body exists among same-song candidates — beats nothing.

**Translation track**:
The provider's translated lyric (`tlyric`/`trans`), alignable by timestamp. Preferred present over absent.

**Body selection order**:
Synced > translation > QQ. Applied across all same-song candidates; QQ-first exploration makes provider ties deterministic.

**Same-song alternate**:
Another catalog entry (typically the other provider's copy) of the identical song. The only legitimate fallback target.

## Artwork backfill (ADR-0007)

**Backfill**:
Embedding the matched song's album cover into a track that has no artwork, triggered on `TrackChanged` when the user opts in (`embedArtwork`).

**Probe**:
The `Library_GetArtworkEx` call that decides whether art exists. Checks actual picture bytes, not just the reported location: an `EmbedInFile` claim with no bytes is a **phantom record** (a staged write MusicBee lost to a restart) and counts as missing.

**Embed**:
`Library_SetArtworkEx` writes the cover bytes; `Library_CommitTagsToFile` forces the physical flush (MusicBee otherwise stages it). The picture lands inside the file (ID3v2 APIC / FLAC picture block).

**Cover source**:
QQ `GetSong → Album.Pmid/Mid → y.gtimg.cn T002R800x800M000` or NetEase `song/detail → album.picUrl ?param=800y800`. 800×800 JPEG (~0.1-0.3 MB) per embed.

**Miss cache**:
10-minute session cache of artist|title lookups that found no cover, so unmatched tracks don't re-probe every play. Transient network errors are not cached.
