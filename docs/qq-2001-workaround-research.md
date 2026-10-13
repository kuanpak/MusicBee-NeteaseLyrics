# QQ Music Search `code 2001` — Workaround Research (2026-10-13)

Investigated 2026-10-13 (23:30–23:45 CST) after `DoSearchForQQMusicLite` — the endpoint adopted on 2026-08-28 to escape the Desktop `2001` gate — began failing intermittently from the plugin (35 fails / 2 successes in one user session). Sources: live probes from this machine via curl 8.21.0/Schannel/HTTP1.1 **and** .NET Framework 4.8 `WebClient` (the plugin's exact stack and exact request shape), the plugin's own logs (user ground truth), and upstream code (LDDC, jsososo issues). Source labels: [live] direct probe this session · [source-code] upstream repo · [community] issue/forum · [local] this repo.

## Verdict (up front)

**No stable workaround exists today (2026-10-13). The gate is a time-varying, per-edge-host + per-client-fingerprint risk score — not a property any single change fixes.** A research-session claim that "switch host to `shu6.y.qq.com`" was **falsified by a controlled probe**: at 23:46:24 the plugin's own `WebClient` got `500003/860100001` on **both** `shu6` and `u`, while the same plugin had succeeded on `u` at 23:07 and 23:32 (21-song responses) — i.e. `shu6`'s earlier 6/6 was a good risk window, not an edge-policy difference. Curl-class fingerprints were rejected on every host at all times (separately confirmed twice, 23:35 and 23:46).

What survives scrutiny:
- The intermittency is real and bidirectional — the plugin's exact stack passes *sometimes* (2/37 requests 2026-10-13 evening; those windows produced full 20-song results). Waiting/retrying within the plugin is therefore the only lever that demonstrably works.
- **Login cookies do NOT lift the gate** (verified in-plugin 2026-10-14 00:16:57): user logged into y.qq.com in a real Edge instance; the resulting `qqmusic_key`/`qm_keyst`/`euin`/`wxuin` cookies (283-char header) were replayed from the plugin's own `WebClient` stack → `code=2001 items=0` on **both** `u.y.qq.com` and `t.y.qq.com` (the third host, the one the real web player itself uses — observed via CDP network capture). Authenticated-and-still-2001 means the risk score ranks the client fingerprint **above** authentication; the web player passes only because of its full Chromium TLS/h2/JS environment. Login is hereby a dead end for this stack.
- **Host rotation (`shu6 → u → u6`) on `2001`/`500003`/empty is worth adopting anyway**: it costs one loop, and any future host-policy divergence gets picked up automatically. Just don't expect it to fix tonight's window — both edges gated simultaneously at 23:46.
- **`client_search_cp` is now HTTP 500** (regression vs 2026-08-28 — do not adopt); `smartbox_new` still answers `code:0` but is suggest-shaped (≤10 items, no album info); Desktop search stays dead on every host/stack tested; LDDC session handshake and every comm/param/UA/cookie variant do not lift the gate on `u`.
- NetEase + the five-source lyric fallback already absorb QQ-search outages (proven live: 初戀無限 Touch and 戒糖失敗 both embedded covers and served lyrics via NetEase while QQ 2001'd; 不在場 needed the new iTunes artwork tier).

## Verification table (all probes 2026-10-13, anonymous, HTTP/1.1)

| # | Endpoint / variant | Result today | Works from Schannel/HTTP1.1? |
|---|---|---|---|
| 1 | `POST u.y.qq.com/cgi-bin/musicu.fcg` · Lite, plugin-exact comm `{ct:11,cv:"1003006",v,tmeAppID:"qqmusiclight"}` | `2001` + empty — intermittent passes (curl: 20 songs once in ~20 tries; plugin log: 2/37 that evening) | ❌ flaky; mostly gated |
| 2 | Same on `shu6.y.qq.com` | **`code:0`, 20 songs, `meta.sum` correct — 6/6 via plugin's `WebClient` (71 KB each), 10/10 via curl plugin-exact, 8/8 LDDC-shape**; real queries `不在場 馮允謙`→不在场 冯允谦, `STAY BLACKPINK`→20 songs | ✅ **stable, this is the fix** |
| 3 | Same on `u6.y.qq.com` / `lite.y.qq.com` | `2001` both | ❌ |
| 4 | `shu6` + unknown method (`…Hoster` typo control) | `500003/860100001` — real backend routing, not blanket-pass | n/a (sanity) |
| 5 | Lite on `u` with LDDC session handshake (`GetSession` → comm `uid`/`sid`/`userip`) | `GetSession` itself `code:0` (works on both hosts); search with session comm still `2001` ×3 | ❌ session doesn't lift gate |
| 6 | Lite on `u` with full LDDC comm (`os_ver`,`phonetype`,`rom`,`nettype`,`udid`) + okhttp UA + `tmeLoginType=-1` cookie + LDDC param (`search_id`,`remoteplace:"search.android.keyboard"`,`grp`,`nqc_flag`,…) | `2001` (each factor also tested alone) | ❌ no param/UA/cookie fix on `u` |
| 7 | Lite on `u`/`shu6` with `comm:{ct:24,cv:0}` (web comm) | `code:0` but `item_song:0`, `meta.sum:0` — silent empty (soft block) | ❌ false positive; check `meta.sum` |
| 8 | Desktop (`DoSearchForQQMusicDesktop`) any comm, `u` or `shu6` | `2001` on `u`; on `shu6` `code:0` but empty lists | ❌ dead for guests |
| 9 | `GET c.y.qq.com/soso/fcgi-bin/client_search_cp?w=…&format=json` (no `new_json`) | **HTTP 500, empty body** — from curl *and* .NET `WebClient`; also 500 on `c6.y.qq.com`; 404 on `shu6`/`u6` | ❌ regression vs 2026-08-28 |
| 10 | `GET c.y.qq.com/splcloud/fcgi-bin/smartbox_new.fcg?key=…` | `code:0` alive; song section present (晴天→canonical `0039MnYb0qxYhV`; `不在場 馮允謙`→1 mid) but suggest-shaped: ≤~10 items, no `album.mid` | ⚠️ last-resort songmid resolver only |
| 11 | `GET c.y.qq.com/v8/fcg-bin/fcg_play_single_song.fcg?songmid=…` | still open (`code:0`, full song+album) | ✅ unchanged |

Ground truth from the plugin itself [local, user log]: plugin `WebClient` succeeded on `u` twice at 23:07/23:32 (21 songs incl. `不在場 馮允謙`) amid many `2001`s — proving intermittency rather than a hard block, and that the discriminator acts below the "TLS library" level (plugin's Schannel `WebClient` passes where Schannel curl fails, same headers).

## Interpretation

- The 2026-08-28 model ("Schannel/HTTP1.1 clients gated") is **refined**: the gate is a time-varying risk score over (edge host, client fingerprint, request window). The plugin's Schannel `WebClient` passes where Schannel curl fails with identical headers (23:32 vs 23:35), yet the *same* `WebClient` is rejected minutes later (23:46) — fingerprint gates curl harder/always; the temporal window gates everyone. LDDC survives on `u` more often because it uses `httpx` with `http2=True` (Chromium-class stack) [source-code].
- `code:0` is not success by itself — variant 7 returns `code:0` with `meta.sum:0` and empty lists. The plugin's existing "empty list ⇒ treat as failure" logic is correct and must stay.
- LDDC's `GetSession` handshake is real (`music.getSession.session` returns `uid`/`sid`/`userip`) but does **not** unlock search on a gated edge.

## Recommendation for this plugin

1. **Adopt host rotation** `shu6 → u → u6` on `2001`/`500003`/empty-result in `QQMusicNativeApi.Search` (~30 min incl. build/deploy). Trivial cost; converts any future single-edge policy change from outage into a fallback hop; the Serilog host label makes "edge gated" vs "all edges gated" distinguishable in production logs. Do not expect it to change tonight's behavior — 23:46 showed both edges gating simultaneously.
2. **No retry/backoff change**: the plugin already treats 2001/empty as failure and the NetEase+fallback tiers absorb it; a QQ retry storm would *worsen* the risk score.
3. Do **not** adopt: `client_search_cp` (HTTP 500 today), Desktop method (dead), `ct:24` comm (silent-empty trap), session handshake (no effect on the gate).
4. Keep `smartbox_new` in mind only as a break-glass songmid resolver if all musicu edges close.

Risk: any openness on any edge is policy, not contract. QQ search remains best-effort, with NetEase primary + five-source lyric fallback + iTunes artwork tier behind it — the architecture already treats QQ as one source among many.

## Sources

- [live] controlled falsification probe: plugin `Initialise`-injected `QQHOSTPROBE` (removed after use) hitting `shu6`+`u` back-to-back at 23:46:24 → both `500003/860100001`, while the same stack succeeded on `u` at 23:07/23:32 (Serilog `QQ Song:` lines) — this contradicts the session's earlier 6/6-`shu6` observation and pins the temporal component.
- [community] jsososo/QQMusicApi #160 (2022 search breakage → Desktop method) https://github.com/jsososo/QQMusicApi/issues/160 · #168 https://github.com/jsososo/QQMusicApi/issues/168
- [community] Rain120/qq-music-api PR #121 (`new_json` breakage history) https://github.com/Rain120/qq-music-api/pull/121
- [local] `docs/lyrics-api-research.md` (2026-08-28 status matrix; this session's #9/#1 rows supersede it), `Api/Music/QQMusicNativeApi.cs`, `Api/Music/BaseNativeApi.cs` (WebClient header order/UA), plugin Serilog log (user session 2026-10-13).
- [live] all rows in the table above; DNS: `shu6` → 140.207.124.177 (+240e:e1:aa00:4000::46/4f), `u` → 203.205.255.185, `lite` → 59.36.121.66.
