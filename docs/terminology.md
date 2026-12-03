# Scoped terminology

`data/translation-glossary.json` contains a `rules` array. Each rule has an exact `keys` array and a case-sensitive `required_target_literal`. The maintenance verifier checks each scoped key present in the translation snapshot. It reads the glossary during validation. The running game only needs the snapshot.

| Name | Scope and spelling |
| --- | --- |
| Belle Ray | The identified given-name field uses `Belle` and the family-name field uses `Ray`. A mention of Belle elsewhere does not establish the surname. |
| Mamuśka / Sugu | Preserve `Sugu` in the established surname field. The familiar mother form in `Appraisers/GrannyChoco_name` is 「媽媽」. Do not append the surname there or infer a legal name. |
| Lucia / Lucía Padilla | `Appraisers/LucíaPadilla_name` uses `Lucia`. Its surname field uses `Padilla`. Preserve an explicit `Lucía` at other source locations unless individually resolved. |
| Vinitor | Preserve the series spelling for its listed products. Translate product type, material, dimensions and variants separately. |
| Remaris | Preserve the series spelling for its listed products. Similar spelling does not establish membership. |

Each exact key and required literal is maintained in the glossary. A literal match does not prove identity, formatting, product type or complete sentence meaning. Review neighboring dialogue for context without imposing a literal on those keys. For an established Latin product name, apply the [product-name spacing policy](translation-policy.md#product-names-and-measurements).

Spelling conflicts such as Christopher Grey / Gray or Jake Cheng / Shiro Kenichi require evidence from the specific display location. Preserve evidence for competing readings. A local spelling decision does not merge characters or change a source spelling elsewhere.
