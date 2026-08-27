# Handoff

## State
Fixed QQ search breakage (2026-08-28): `DoSearchForQQMusicDesktop` got fingerprint-gated for Schannel/HTTP1.1 stacks (req_1.code 2001); migrated `Api/Music/QQMusicNativeApi.cs` Search() to `DoSearchForQQMusicLite` (comm `ct:11,cv:"1003006",tmeAppID:"qqmusiclight"`), songs at `req_1.data.body.item_song[]`. All committed on `feat/convert2TC`: `f3a3228` (user's WIP: similarity tweaks, LyricProcessor guard), `b10b8af` (QQ fix + contract tests + docs/lyrics-api-research.md), `015eacf` (AGENTS.md), `567a5ce` (Integration/ live-API tests). Suite 23/23 green. Fixed DLL deployed to `C:\Program Files (x86)\MusicBee\Plugins\` (hash 58d6099…); user must restart MusicBee to load it.

## Next
1. User restarts MusicBee and confirms QQ lyrics work again (verify via `%APPDATA%\MusicBee\netease-*.log`).
2. `QQMusicAPI.postman_collection.json` untracked — contains user's NMTID cookie; user to decide scrub-and-track vs gitignore.
3. Optional backlog in docs/lyrics-api-research.md §5: client_search_cp fallback, artist set-matching, lrclib.net provider.

## Context
- Postman (Chromium stack) masks QQ gating — replicate with curl before concluding auth is required.
- Test project `..\NeteaseLyricsTests` is AnyCPU and outside this git repo (no .git); main must be built AnyCPU last or suite throws BadImageFormatException. Deployable build is x86.
- MSBuild/curl on this box only exec via `powershell.exe -NoProfile -Command "& 'path' args"`; direct exec fails. Program Files writes need elevated PowerShell copy.
- Research doc + AGENTS.md are load-bearing docs; update when conventions change.
