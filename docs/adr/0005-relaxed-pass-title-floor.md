# Relaxed pass requires a core-title floor

## Status

Accepted (2026-09-28). Supersedes the "relaxed pass preserves today's behavior verbatim" clause of ADR-0001.

## Context

2026-09-28 incident: `想写好的功课` (RubberBand, 271s) — the true song is absent from both NetEase and QQ catalogs (verified by direct catalog search on both query shapes the plugin uses). The search results contained only unrelated songs, plus `愛的痛別式（電影《不赦之罪》主題曲）` by `6號@RubberBand`.

The ladder behaved as follows:

- Scored tier rejected it correctly: title JW 0.456, total 0.646 < 0.7 threshold; duration Δ=57s vetoed it independently.
- Relaxed pass then served it: the `@`-group artist rule scored `6號@RubberBand` as a perfect 1.0 Jaccard match against library artist `RubberBand` (plain substring containment `"6号@rubberband".Contains("rubberband")` alone also yields 1.0 — the artist channel cannot distinguish a band member's solo work from the band).
- ADR-0001's relaxed pass retained the legacy matcher's behavior verbatim: only artist-overlap > 0 and best-vs-runner-up dominance. With a single dominant candidate — exactly what happens when the true song is absent and the junk pool is heterogeneous — **any** candidate rides to the win regardless of title.

The user-visible symptom: correct artist, completely unrelated lyrics served silently. NetEase even had a synced body for the wrong song, so ADR-0004's body-selection ladder had nothing to correct.

## Decision

The relaxed pass gains an absolute **core-title floor**: a candidate is eligible only if `JW(normalized core title, normalized library core title) ≥ 0.5`.

- Incident pair (`爱的痛别式` vs `想写好的功课`): 0.456 — rejected.
- Nearest legitimate same-family variant in the 2026-08 corpus (`悲伤`/`哀伤` siblings, distinct songs): 0.924 — far above the floor, still served.
- The floor's placement (0.5) sits in the empty band between "same song with qualifier/script differences" (≥ 0.9 in the corpus) and "different song by a member of the same band" (0.456), and is strictly tighter than the scored-tier threshold implies algebraically (a composite 0.7 with perfect artist and album channels requires title ≥ (0.7 − 0.35 − 0.10)/0.55 ≈ 0.455).

The per-candidate `Similarity.` trace still logs for **every** candidate before the floor filters (the corpus extractor parses it from the tail of the ladder; suppressing it would break extraction of relaxed-pass incidents like this one).

## Consequences

- When the true song is absent from both catalogs, the plugin now returns null (no lyric) instead of wrong lyrics. Recovery for the user: Custom10 pinning (`netease=<id>`) or lrclib (backlog) — same escape hatch as the adjudicated `Cover-only` pools.
- Band-member solo work (`6號@RubberBand`) can no longer match the band's library entries through the relaxed pass; it can still match through the scored tier when title and duration genuinely align.
- Recall is preserved: the full 188-track corpus regression passes with the floor (no new NULLs beyond the adjudicated pools, no named-win flips).
- The floor applies only to the relaxed pass; the strict/scored tier is unchanged.
