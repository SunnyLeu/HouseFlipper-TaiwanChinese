# Taiwan localization policy

Maintain the game's `zh-TW` overrides with separate authorization for changes to wording. Preserve exact keys, meaningful whitespace and line breaks, positional arguments, tags, technical values and source-language material. Leave the other languages intact. Empty official text is never filled by guessing an English fallback. Preserve player input, saved content and text within image pixels. Separate text components shown over an image may be translated when their use is known.

## Evidence and review

Identify the exact source and display context. For nontrivial terms, compare original strings from at least three distinct base languages besides `zh-TW`. Regional copies do not count separately. Define any simple-case exceptions before applying them. Conflicts, a missing English value, or an ambiguous position require additional context from related objects, variants, characters, complete conversations, arguments or call sites. Languages are evidence and do not vote.

Investigate a concrete contradiction only as far as it can change the decision. Models and relative dimensions do not establish real-world scale. Static evidence can support semantic selection while leaving on-screen rendering unverified. Record bounded unknowns, affected keys, conflicting evidence, and what could resolve them. Preserve unresolved originals. A missing exact key and an unidentified source are different findings.

Review representative stories, controls, tasks, furniture and building products. Examine high-impact or disputed text individually. A broad rewrite still preserves negation, quantities, conditions, objectives, relationships and important details. Do not invent gender, nationality, age, motivation, kinship or construction steps. A formatting pass cannot approve a complete translation. Changes to review guidance do not retroactively approve earlier wording.

## Names and language labels

For person names, surnames, aliases and signatures, prefer the supported original spelling, including case, accents, hyphens, spaces and separators. Verify the precise name field, surrounding dialogue, mission, message and references. Similar spelling, a shared name or an avatar identifier does not justify merging people. Handle titles, affectionate nicknames, animal names, bands, brands, locations and work titles according to their own context. A conflict between spellings stays local to the documented display locations. Never introduce a kanji transliteration based only on an identifier. Chinese names that explicitly require a separator use `・` (U+30FB). Original names retain their own separators.

The language menu uses the Taiwan Chinese name and that language's own name. A native language label may retain its own script. See [scoped terminology](terminology.md) for exact literals.

## Product names and measurements

Translate category, material, dimensions and variants independently of any brand or series. If a Latin-script brand or series is established and retained, put it first followed by exactly one U+0020 space and the Chinese description, as in `Vinitor 皮椅` and `Vinitor 木製餐桌`. Do not apply this ordering to ordinary mixed-language sentences, uncertain series or personal names.

Use the multiplication sign `×` (U+00D7), with one U+0020 on each side, between actual dimensions. For example, `Ceral 轉角書架 250 × 125 公分`. In established product names, shop filters and categories, express linear dimensions, plant heights and their thresholds in centimeters. Use exact decimal conversion, multiply meters by 100, retain axis order, units and qualifiers, and avoid unsupported precision. A shared unit can follow the final dimension. Verify the scope of mixed units and decimal commas from original context. Preserve range ends and their inclusion when specified. Use natural 「到」 for ranges and retain comparison directions, sizes such as `S` / `M` / `L`, and one U+0020 before 「公分」. Never reinterpret an item count, axis, model number, style or threshold as another measure. Do not extend these rules to areas, volume, speed, dynamic measurements, skill distances, recipes or unrelated prose. Rendering, wrapping and atlas coverage require evidence from the actual screen.

## Addresses and terms

Localize established fictional addresses into a Taiwan format when consistent with the story. Preserve significant real settings. Use actual county/city and township/district combinations with verified matching three-digit postal codes. Do not claim that fictional streets or house numbers are deliverable. Use natural street, section, lane and alley forms. Preserve significant numbers and story context. Keep one U+0020 between the street/section and the Arabic house number, before 「號」 and on both sides of 「之」 in a compound number, as in `自強路 28 之 1 號`. Preserve exact line break requirements per location.

Use 「防空洞」 for a bunker, 「暖氣」 for a radiator, 「牛腩」 for beef brisket and 「月昇灣」 (昇 U+6607) for Moonrise Bay. Distinguish shelters, fireplaces, stoves and other objects by their meaning. These are scoped semantic choices.

## Punctuation and formatting

Use natural Taiwan Chinese punctuation `。，、；：？！` where the sentence needs it. Buttons and short labels need no terminal punctuation solely for uniformity. Use `「」` and nested `『』`; books, films, games, documents and periodicals use `《》`, while individual songs, articles and artworks use `〈〉`. Distinguish a product style, printed slogan and actual title before applying title marks.

Use full-width Chinese parentheses without extra outer spaces, as in `咖啡（拉花）`. An English etymological gloss uses a single U+0020 and ASCII parentheses, as in `tomato (番茄)` or `restaurant (餐廳)`. Prefer one ordinary space around retained Latin words and Arabic numbers where natural. Preserve useful units, boundaries and quantities, as in `500 克小麥麵粉` and `小火燉煮約 3 到 4 個小時`.

Use `……` (two U+2026) in dialogue, and `——` (two U+2014) for the Chinese dash. The progress labels `Buttons/SearchItem`, `Loading`, `Menu/Sending` and `Saving` may use a single ellipsis. Preserve minus signs, hyphens, decimal points, thousands separators, percentages, currency, temperatures, degree markers, URLs, email, filenames, exact technical text, quoted foreign text, game markup and placeholders. Use ASCII `/` with spaces between alternatives in prose. Preserve syntax in paths and URLs. Never normalize an entire string or globally replace characters based only on appearance.

These conventions are project choices within common Taiwan punctuation practice. The reference is the [Ministry of Education punctuation manual](https://language.moe.gov.tw/001/Upload/FILES/SITE_CONTENT/M0001/HAU/haushou.htm).

## Acceptance

Check exact source and output strings, context, format markers, whitespace, grammar, typography, units, names and scope. Retain the history of authorized changes through normal source maintenance. A tooling result establishes its checked conditions. Acceptance of wording and actual game rendering require their own evidence.
