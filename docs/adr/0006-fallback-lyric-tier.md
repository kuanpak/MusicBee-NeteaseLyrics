## Update 2026-09-29: three additional fallback providers

Added KuWo (酷我), MiGu (咪咕), and LrcAPI (api.lrc.cx) per docs/synced-lyrics-source-research.md §6. Ladder order: lrclib → KuGou → KuWo → MiGu → LrcAPI. KuWo + MiGu default on; LrcAPI default **off** (third-party public instance, SPOF + legally gray — self-host the OSS for clean use). All four run through the same `Matcher.BestMatch` ladder. KuWo: legacy `www.kuwo.cn/search/searchMusicBykeyWord` + `m.kuwo.cn/newh5/singles/songinfoandlrc` (the modern `/api/www/` family is token-gated — verified closed 2026-09-29). MiGu: `pd.musicapp.migu.cn/MIGUM2.0/v1.0/content/search_all.do` (okhttp UA, no signature, lyricUrl direct plain LRC). LrcAPI: `/api/lrcapi/lyrics/advance` (Apple-TTML-derived trad-Chinese corpus; fuzzy server-side matcher MUST be Matcher-gated — `title=一杯` returns a different RubberBand song). MiGu query shaping: drops romanized artist when title is CJK (server returns western noise otherwise).

# Fallback lyric tier: lrclib and KuGou after serve-nothing

## Status

Accepted (2026-09-28). Implements the backlog item "lrclib as additional source", extended to KuGou after recipe validation.

## Context

Two serve-nothing states exist in the plugin today: the Matcher ladder returns `Match[null]` (true song absent from both catalogs — the 2026-09-28 想写好的功课 incident), and every same-song body comes back empty at NetEase+QQ (`-1901` everywhere). In both cases the user gets nothing, even when other open lyric libraries carry the track.

Research (docs/synced-lyrics-source-research.md, all claims live-verified 2026-09-28) found:

- **lrclib.net** — keyless, plain GET+JSON, WebClient-compatible, no fingerprint sensitivity. Deep Cantopop coverage is thin (12/14 of the corpus NULL pool → 0 hits) but every hit is a track currently served nothing. `/api/get` is exact-match with a ±2s duration gate that 404s on this repo's own anchor track (271s tag vs 294s record); `/api/search` is Tantivy full-text that works raw. lrclib does **not** fold script variants — trad tags must be queried unconverted, unlike the SC-converted NetEase/QQ path.
- **KuGou** — lyric search at `lyrics.kugou.com/v1/search` requires an MD5 signature (the only load-bearing auth factor; unsigned → HTTP 200 + empty body); download at `/download?fmt=lrc` needs **no** signature and returns plain base64 LRC (no KRC decryption). Coverage gaps differ from lrclib's (has 陪著你走, lacks other tracks).
- **Musixmatch** — rejected: ToS non-commercial clause + degraded anonymous path.

## Decision

1. **Fallback tier, not parallel.** lrclib and KuGou are consulted only at the serve-nothing states — `Match[null]`, every same-song body empty, or (added 2026-09-28b) the primary tier offering **unsynced text only** while the host prefers synced lyrics: in that mode (`requireSynced`) only a *synced* fallback body is accepted, since a synced lrclib/KuGou body outranks unsynced primary text under ADR-0004's own order; an unsynced fallback body never displaces the primary's own, and a requireSynced miss does not write the negative cache. Otherwise never consulted in parallel. NetEase remains the only translation source (ADR-0004 merge), and a parallel-first hit would cannibalize better NetEase/QQ bodies. Fallback bodies therefore never participate in same-song body selection — they *are* the floor (or a synced upgrade of it).
2. **One matching engine.** lrclib records and KuGou candidates are normalized to `SearchResultSong` (`Sources.Lrclib`/`Sources.KuGou`) and run through the existing `Matcher.BestMatch` ladder — exact tier, duration gate, margin rule, ADR-0005 relaxed-pass title floor. The exact tier's title+artist equality tolerates the tag/record duration divergence that 404s `/api/get` (pinned by `Ladder_LrclibExactMatch_SurvivesDurationDivergence`).
4. **Body semantics per ADR-0004.** lrclib `syncedLyrics` and KuGou `contenttype:1` serve directly as LRC; lrclib `plainLyrics` and KuGou `contenttype:2` are the unsynced-beats-nothing floor (served as plain text; no QQ-style preamble to clean). `instrumental:true` records are skipped. Word-level timing (KRC, lrclib `lyricsfile`) is never requested — MusicBee consumes line-level LRC only.
5. **Config-gated, default on.** Two checkboxes (`fallbackLrclib`, `fallbackKugou`); defaults on because the tier only ever fires on tracks currently served nothing.
6. **Blast-radius controls.** 10s per-request timeout (WebClient subclass); lrclib 429 → sleep `Retry-After` once then give up the track, 503 → one retry after 2s; KuGou `status:404` → definitive negative mapped like QQ `-1901`; in-memory negative-result cache (10-min TTL, keyed normalized artist|title) so repeat plays of NULL-pool tracks don't re-probe within a session. No new NuGet references.

## Consequences

- The 2026-09-28 incident track (RubberBand 想寫好的功課) now serves a synced trad-Chinese LRC from lrclib when NetEase+QQ fail (live-verified via the integration suite).
- Two new network dependencies with failure modes isolated to the fallback tier; both are canaries (integration tests fail first if gated).
- No cross-provider translation merge: a fallback body serves alone. Recording this as a deliberate v1 simplification; revisit if a KuGou/L-rc body for a translated song is observed to misalign.
- The negative cache is session-scoped (never persisted): lrclib is user-published with background ingestion, so a miss today may be a hit tomorrow.
