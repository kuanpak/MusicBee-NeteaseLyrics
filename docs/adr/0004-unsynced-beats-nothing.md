# Lyric body selection: preference order with unsynced floor

Some songs exist on QQ with lyrics only as unsynced prose — a metadata preamble (release time, credits) followed by plain text after a `Lyrics:` marker, no `[mm:ss]` tags (Kudos Lam - rainy season, 2026-08-28). Later, the YOASOBI 怪物 case (2026-08-30) showed the opposite gap: both providers carried the song, QQ's body had no translation while NetEase's did, and the stop-at-first-success ladder never looked at NetEase.

We decided one body-selection order governs all same-song candidates (chosen song and alternates alike): synced beats unsynced, translation beats none, QQ beats NetEase. The chooser fetches every same-song candidate in QQ-first order and evaluates each body, early-exiting on synced+translation (unbeatable). Unsynced text remains the beats-nothing floor, cleaned of its metadata preamble and TC-converted like any lyric; never a different song; a failed fetch never discards a body already in hand.
