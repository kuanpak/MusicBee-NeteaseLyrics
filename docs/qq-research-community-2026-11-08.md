# QQ Music musicu.fcg gating (code 2001) — community research findings

Researched 2026-11-08 (live web). Each claim tagged **VERIFIED** (page fetched and read this session) or **REPORTED** (search snippet / secondary citation only).

## TL;DR assessment of the 2001 gate

1. **2001 is risk-control (频控/风控), NOT a hard login requirement.** The maintained Python library `l-1124/QQMusicApi` maps inner code 2001 → `RatelimitedError` "触发风控, 需登录或者安全验证" (risk control triggered; login OR security verification clears it), distinct from 2000 → `SignatureRequiredError`. It carries a `feedbackURL` field pointing at the mobile login page — matching the `feedbackURL: https://y.qq.com/m/client/login/index.html` we see. **VERIFIED** (fetched `qqmusic_api/core/response.py` + `core/exceptions.py` from main branch).
2. **Intermittent success with identical anonymous requests is the documented behavior, not our bug.** lx-music PRs call it "偶现风控" (occasional risk control); AwooMusicBot #9 (2026-10-17) reproduced probabilistic 2001 on the *same* machine where a Python urllib probe succeeded and a .NET HttpClient probe failed intermittently. **VERIFIED** (PR text + issue fetched).
3. **The working shape as of Nov 2026 is: zzc-signed request to `u.y.qq.com/cgi-bin/musics.fcg?sign=<zzc…>` with PC (`ct=19`) or Android (`ct=11`) comm and a per-request searchid.** lx-music-desktop (desktop, ~10k users) ships exactly this on its dev branch today; l-1124/QQMusicApi signs the same way. Unsigned `musicu.fcg` is what triggers 2001 after multiple requests. **VERIFIED** (lx-music dev source fetched raw today; l-1124 executor.py fetched).
4. **The official open platform (`developer.y.qq.com/docs/openapi`) is enterprise-only** — "暂不支持个人开发者申请接入" (individual developers not supported), requires business contact for app_id/app_key, sign+timestamp auth, auto-adjusting rate limits. Not viable for a hobby MusicBee plugin. **VERIFIED** (overview page fetched).

## Timeline of community reports

| Date | Source | What happened |
|---|---|---|
| 2022-07/11 | jsososo/QQMusicApi #160, #168 | Old `c.y.qq.com` web search CGI died; community migrated to `musicu.fcg` + `DoSearchForQQMusicDesktop`. Historical context for method churn. **VERIFIED** |
| 2024-07-08 (upd. 2025-06-11) | Jixun's blog "对抗 QQ 音乐网页端的请求签名 (zzc + ag-1)" | Full reverse-engineering of zzc sign; documents that ~end of May 2025 the web client added the `ag-1` AES-128-GCM transport encoding (`u6.y.qq.com/cgi-bin/musics.fcg?encoding=ag-1&sign=…`). zzc algorithm itself unchanged. **VERIFIED** |
| 2025-11-01 | lx-music-desktop PR #2575 "修复TX源搜索失败" | TX source search broken again; fix landed. (Detail of the fix not read — PR page body empty.) **VERIFIED** (PR exists/merged) |
| 2026-03-13 | lx-music-mobile PR #994 "进一步修复tx搜索失败" | **Key evidence.** "由于你疼的神人风控导致不签名在多次请求时便会返回 `{"code":0,"req":{"code":2001,…,"feedbackURL":"https://y.qq.com/m/client/login/index.html"}}` 要求登录" — i.e. unsigned repeated requests → 2001 demanding login. Fix: new `zzcSign()` + POST to `musics.fcg?sign=…`, keep `DoSearchForQQMusicMobile`. Maintainer confirmed random-number searchid works. **VERIFIED** (full diff fetched) |
| 2026-06-07 | lx-music-desktop PR #2848 "再次修复 tx 源搜索偶现风控" | Switched search back from Mobile to `DoSearchForQQMusicDesktop` with PC comm (`ct=19, cv=2151, _channelid, guid, wid…`) and a 37-char hex searchid (32-hex GUID + 5-digit zero-padded random). **VERIFIED** (full diff fetched) |
| 2026-08-24…10-16 | simple-music repo docs `docs/qq-music-api.md` | Anonymous (`uin:"0"`, no cookie) musicu.fcg requests verified working 2026-08-24, **but** search intermittently returns 2001 → they retry up to 5× at 300 ms. Notes the search module on the Web channel must use the module name as envelope key *without* top-level `comm`. Also documents 2000=signature-required classification and zzc+ag-1 channel being *required* for some write ops (80105 otherwise). **VERIFIED** |
| 2026-10-17 | AwooMusicBot issue #9 | **Closest match to our symptom.** QQ music keyword song requests intermittently fail: `primary[musicu.fcg]: attempt 1: API code 2001 at search.code; attempt 2: API code 2001; legacy[client_search_cp]: HTTP 500`. Reporter's own probes: Python urllib with `ct=11, cv=1003006` + `DoSearchForQQMusicDesktop` got code 0 with 12 results for the same keywords; .NET HttpClient intermittently 2001. Old fallback `client_search_cp` now HTTP 500. No VIP/copyright/IP-rate cause identified. **VERIFIED** |
| 2026-10-31 | Hollowden/whatsqqmusic `docs/qqmusic-api.md` (Kanade app) | Fresh capture-based API reference. PC channel: `https://u6.y.qq.com/cgi-bin/musicu.fcg`, comm `ct=19, cv=2276, tmeAppID=qqmusic, guid=<32-hex>, uin/authst/tmeLoginType` (login optional), request key = full `module.method` name; searchid = 37-char uppercase hex. Signed web channel: `u6.y.qq.com/cgi-bin/musics.fcg` + zzc + `encoding=ag-1`. Explicitly warns not to over-define error codes ("2000、80105 等数字不应被文档擅自定义为唯一原因"). Anonymous search through the signed channel is *not* verified there; unauthenticated song search keeps the legacy CGI. **VERIFIED** |

No Sep–Nov 2026 *announcement* of "musicu.fcg now requires login" exists anywhere I could find; every source treats it as progressive risk-control tightening (unsigned → 2001 after N requests), consistent with our 2026-09-28 first-seen / 2026-10-13 ramp-up. linux.do threads on QQ Music API exist (t/topic/1306830 Meting API, t/topic/2124416 开源音乐API) but the site returns HTTP 403 to fetchers — content unread. **REPORTED** (titles only).

## What works now (best-documented anonymous shapes)

### A. lx-music-desktop current production shape (fetched from `dev` branch today) — **VERIFIED**

```
POST https://u.y.qq.com/cgi-bin/musics.fcg?sign=<zzcSign(JSON.stringify(payload))>
Content-Type: JSON, User-Agent: QQMusic 14090508(android 12)

{
  "comm": {
    "_channelid": "0", "_os_version": "6.2.9200-2",
    "ct": "19", "cv": "2151",
    "guid": "1F70E520B2EAA7D25E11760783C53CA9",   // constant in lx-music
    "patch": "118",
    "psrf_access_token_expiresAt": 0, "psrf_qqaccess_token": "",
    "psrf_qqopenid": "", "psrf_qqunionid": "",
    "tmeAppID": "qqmusic", "tmeLoginType": 0,
    "uin": "0", "wid": "7223299733393904640"
  },
  "music.search.SearchCgiService": {
    "module": "music.search.SearchCgiService",
    "method": "DoSearchForQQMusicDesktop",
    "param": {
      "grp": 1, "num_per_page": 30, "page_num": 1,
      "query": "<kw>", "remoteplace": "txt.newclient.top",
      "search_type": 0, "searchid": "<37-char hex>"
    }
  }
}
```
- searchid: 32 uppercase hex chars + 5-digit zero-padded random (37 chars total); maintainer confirmed a plain random string also passes (lx-music-mobile #994 comment).
- Response list at `body['music.search.SearchCgiService'].data.body.song.list`, total at `meta.sum`.
- Retry up to 5× when code ≠ 0.

### B. l-1124/QQMusicApi (maintained Python lib) — **VERIFIED**

- `search.search_by_type` is pinned to the **ANDROID platform** (`DoSearchForQQMusicMobile`) with a QIMEI session (QIMEI36 fetched via the beacon API with hardcoded RSA pubkey/appKey `0AND0HD6FE4HY80F`, channel `10003505`, package `com.tencent.qqmusic`).
- Executor: when `sign=True`, payload → `json.dumps` → `zzc_sign` → `POST https://u.y.qq.com/cgi-bin/musics.fcg?_=<ms>&sign=<zzc>`; otherwise unsigned `musicu.fcg`. Token-bucket rate limiter (default 10 rps) built into the transport.
- Error map: `{2000: SignatureRequiredError, 2001: RatelimitedError(需登录或安全验证, keeps feedbackURL), 1000/104400/104401: CredentialExpired}`.

### C. Anonymous quirk on the *unsigned* Web channel (simple-music, 2026-08-24) — **VERIFIED**

For `music.search.SearchCgiService` on plain `musicu.fcg` with web comm (`ct:24, cv:4747474, platform:"yqq.json", uin:"0", g_tk:5381`), the envelope key must equal the module name and there must be **no top-level `comm`**, or you get empty data:
```json
{ "music.search.SearchCgiService": { "module": "music.search.SearchCgiService",
  "method": "DoSearchForQQMusicDesktop",
  "param": { "search_type": 0, "query": "…", "page_num": 1, "num_per_page": 20 } } }
```
Even then, 2001 appears intermittently → simple-music retries 5× at 300 ms intervals. This matches our Lite-method experience (including that a bare envelope sometimes succeeds).

### D. Legacy fallbacks status (2026-10-17) — **VERIFIED via AwooMusicBot #9**
- `c.y.qq.com/soso/fcgi-bin/client_search_cp` → **HTTP 500** (dead as anonymous fallback).
- `smartbox_new.fcg` (quick search): still referenced as a working GET with `g_tk=5381` in jsososo #168's snippet, but that's 2022-era; Kanade replaced 联想 with `music.smartboxCgi.SmartBoxCgi.GetSmartBoxResultForPc` via the PC channel. No 2026 confirmation of anonymous smartbox availability. **REPORTED**
- Song detail by mid (`CgiGetTrackInfo`) and share-link resolution reportedly still work anonymously when search is gated (AwooMusicBot #9 detail probe returned 200/code 0). **VERIFIED** (single report)

## zzc sign algorithm — exact spec (**VERIFIED**, reproduced and checked against 3 published test vectors from Jixun's post: `zzcSign('123')='zzcec1b555gzqzg7laztguyjl2bu20r6x1w50c55f60'` etc. — all PASS)

Input: the exact JSON string sent as the request body (must re-sign if field order/whitespace changes).

```python
from hashlib import sha1
from base64 import b64encode
import re

PART_1_INDEXES = [23, 14, 6, 36, 16, 7, 19]        # (lx-music also lists 40 — SHA1 hex is 40 chars, index 40 is safe/no-op)
PART_2_INDEXES = [16, 1, 32, 12, 19, 27, 8, 5]
SCRAMBLE_VALUES = [89, 39, 179, 150, 218, 82, 58, 252, 177, 52, 186, 123,
                   120, 64, 242, 133, 143, 161, 121, 179]

def zzc_sign(payload: str) -> str:
    h = sha1(payload.encode()).hexdigest().upper()          # 40 hex chars
    part1 = ''.join(h[i] for i in PART_1_INDEXES)           # 7-8 chars picked by position
    part2 = ''.join(h[i] for i in PART_2_INDEXES)           # 8 chars
    part3 = bytes(v ^ int(h[i*2:i*2+2], 16)                 # XOR each hash byte-pair
                  for i, v in enumerate(SCRAMBLE_VALUES))   # → 20 bytes
    b64 = re.sub(r'[\\/+=]', '', b64encode(part3).decode()) # base64, strip = + / \
    return ('zzc' + part1 + b64 + part2).lower()
```
Notes:
- C# port is trivial (SHA1 hex uppercase → index picks + XOR → Convert.ToBase64String → trim `=+/` → lowercase).
- The `zzb` scheme named in our task brief is the **2021-era predecessor**; everything in 2025–2026 uses `zzc` (JSVMP-obfuscated on the web client, but the extracted algorithm above is stable since 2024-07). **VERIFIED** (Jixun series posts).
- `ag-1` is a separate transport encryption (AES-128-GCM body, `encoding=ag-1` param) layered on the signed channel; **not needed for anonymous search** — lx-music desktop/mobile do search without it; simple-music needed it only for write ops. **VERIFIED**.
- Ready-made libs: npm `@jixun/qmweb-sign` (zzc + ag-1, MIT); Python `qqmusic-api-python` (l-1124). **VERIFIED**.

## Recommendations for our plugin (assessment, not community claim)

1. Our Lite method (`DoSearchForQQMusicLite`, tmeAppID `qqmusiclight`, UA Chrome/63, Referer c.y.qq.com, NMTID cookie) is the *mobile-web-lite* identity — the least-privileged client and the last one gated. The Awoo report shows even `DoSearchForQQMusicDesktop` unsigned now 2001s intermittently; the only community-validated durable fix is **zzc-sign + musics.fcg** (shape A above) — pure SHA1/base64/XOR, no JS execution needed.
2. Cheaper mitigations short of signing: PC comm (`ct=19`) with 37-hex searchid + persistent guid + retry-with-backoff (lx-music PR #2848's exact change reduced, but did not eliminate, 2001s — hence "再次修复" wording).
3. Our fallback tier already covers QQ miss → lrclib/KuGou/KuWo/MiGu, so signing QQ is an optimization, not a blocker.
4. Open platform is not an option (enterprise-only). If we ever need official lyrics at scale, Tencent Cloud AME (`ame.tencentcloudapi.com`, DescribeLyric/SearchKTVMusics, 50 req/s default) exists but is a paid enterprise KTV/-streaming product — search returns its own KTV catalog (MusicId like `mid-11x9dj3`), not the QQ Music consumer catalog. **VERIFIED** (API docs fetched).

## Source URLs (all fetched 2026-11-08 unless noted)

- https://github.com/lyswhut/lx-music-mobile/pull/994 (+ .diff) — 2001 risk-control definition, zzc fix, 2026-03-13
- https://github.com/lyswhut/lx-music-desktop/pull/2848 (+ .diff) — Desktop-method + comm/searchid fix, 2026-06-07
- https://raw.githubusercontent.com/lyswhut/lx-music-desktop/dev/src/renderer/utils/musicSdk/tx/utils/crypto.js — current zzc impl
- https://raw.githubusercontent.com/lyswhut/lx-music-desktop/dev/src/renderer/utils/musicSdk/tx/utils/index.js — musics.fcg?sign= URL
- https://raw.githubusercontent.com/lyswhut/lx-music-desktop/dev/src/renderer/utils/musicSdk/tx/musicSearch.js — current production search shape
- https://github.com/Enkianssus/AwooMusicBot/issues/9 — 2026-10-17 intermittent 2001 + client_search_cp HTTP 500
- https://github.com/l-1124/QQMusicApi (main): core/response.py (CGI_ERROR_MAP), core/exceptions.py, core/executor.py (sign flow), modules/search.py, utils/common.py (get_searchID), utils/qimei.py, algorithms/sign.py
- https://jixun.uk/posts/2024/qqmusic-zzc-sign/ — zzc reverse-engineering, test vectors, ag-1 addendum (2025-06-11), npm package
- https://github.com/jixunmoe/qmweb-sign — sign library
- https://raw.githubusercontent.com/Yyyangshenghao/simple-music/master/docs/qq-music-api.md — 2026-08/10 anon verification, 2001 retry policy, envelope quirk, open-platform assessment
- https://raw.githubusercontent.com/Hollowden/whatsqqmusic/main/docs/qqmusic-api.md — Kanade 2026-10-31 API reference (PC channel, comm shapes, ag-1, login cookies)
- https://developer.y.qq.com/docs/openapi — official open platform: enterprise-only
- https://cloud.tencent.com/document/api/1592/76186 + AME SDK models — Tencent Cloud AME SearchKTVMusics/DescribeLyric (enterprise KTV)
- https://github.com/jsososo/QQMusicApi/issues/160, /168, /187 — 2022 migration history, cookie longevity approaches (icqq/QQ-bot login)
- https://github.com/lyswhut/lx-music-desktop/pull/2575 — 2025-11 TX search fix (exists; content not analyzed)
- https://doc.vkeys.cn/v3/…/7-lyric.html — 落月API third-party QQ lyric search (maintained by others; dev-stage)
- Not readable (403/paywall): linux.do/t/topic/1306830, linux.do/t/topic/2124416, nmsl.life MCQTSS sign post, v2ex threads (only historical hits)
