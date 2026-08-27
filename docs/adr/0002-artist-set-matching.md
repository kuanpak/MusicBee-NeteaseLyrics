# Artist matching by set overlap, not string similarity

Comparing artist strings with Jaro-Winkler is order-sensitive: `吳若希、蕭正楠` vs `蕭正楠, 吳若希` scores 0, and per-element containment boosts inflate junk-artist lists. We decided to compare artist *sets*: split both sides on CJK/ASCII delimiters (`、`, `，`, `,`, `&`, `feat`), lowercase, convert to simplified Chinese, and score Jaccard overlap. `{A,B}` vs `{A}` — a duet tag vs a single-artist catalog entry — scores 1/2: partial credit, matching Lyricify's practice.
