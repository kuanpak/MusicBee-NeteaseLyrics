# Handoff

## State
`feat/better-matching` complete through `a4f4ebc`: pure `Matcher.cs` two-pass ladder (exact tier / scored+margin+duration gate / relaxed), same-song-only lyric fallback, `TraditionalChineseConverter` (fixes 一个→一個, zodiac 丑), ms→s duration fix, punctuation-folding song identity. Deployed x86 `5a04775…`, suite 42/42 (incl. 188-track corpus regression pins). Incidents fixed & pinned: STAY→Rihanna coin-flip, Forward 最后旅程 cover-fallback, Ms. Icy units+punctuation. Design docs: CONTEXT.md, docs/adr/0001-0003; AGENTS.md updated to match.

## Next
1. User validates remaining library tracks against new matcher; new incidents → extract corpus, pin as tests (workflow proven).
2. Backlog in docs/lyrics-api-research.md §5: client_search_cp fallback endpoint, lrclib.net provider.
3. Consider merging `feat/better-matching` → `feat/convert2TC` when satisfied.

## Context
- `NowPlaying_GetDuration()` returns ms — converted via >10000 heuristic; gate value logged (`Library duration for gate:`) — check units first when duration vetoes look wrong.
- QQ `-1901` = no lyrics at source (legit miss); `1101` = bad mid. Same-song fallback only retries other provider's copy.
- MusicBee keeps lyrics in `D:\Users\Jacky\Music\MusicBee\MusicBeeLibrary.lyrics` (not file tags); right-click delete+search is the trigger for re-fetch; lyrics-cache delete forces rebuild.
- Program Files Plugins dir has Everyone write — plain `cp` works. Suite needs main built AnyCPU last (x86 poisons it); deployable is x86.
- Match logs: `Similarity. Result=` per candidate (legacy format, corpus-extractable) + `Match[tier]` decision lines.
