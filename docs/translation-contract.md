# Translation snapshot

The module reads one complete UTF-8 file, `zh-TW.json`, from its installed plugin directory. Its ownership receipt must identify the module, a completed transaction, the exact destination and the SHA-256 of the bytes being read. A digest identifies content. Authorization to change a translation is a separate maintenance decision.

## File format

| Field | Meaning |
| --- | --- |
| `schemaVersion` | Integer 2. No fraction, exponent, leading zero or quoted number. |
| `kind` | The literal `translation`. |
| `locale` | The literal `zh-TW`. |
| `entries` | An array of objects with exactly `key`, `expectedOriginalZhTwSha256` and `text`. |
| `atomicGroups` | An array of objects with exactly `groupId` and `keys`. |

Keys use ordinal, case-sensitive comparison. An entry requires a nonempty unique key, a lowercase 64-character hexadecimal digest and nonblank replacement text. The digest is SHA-256 over the strict UTF-8 bytes of the original Taiwan field. Do not trim, normalize Unicode, expand parameters, alter line endings or replace an empty source with a fallback. `Fonts/` identifies technical assets and is excluded.

Group IDs are nonblank and unique. Each group lists at least two distinct entries. A key may occur in at most one group. The reverse index is derived in memory. Group membership represents a real runtime dependency such as two interdependent subtitle components. Reviewing several terms together has no effect on their runtime membership.

The reader rejects malformed UTF-8, a BOM, unpaired surrogates, invalid JSON, excessive nesting (maximum container depth four), duplicate or unknown properties, missing fields, ambiguous keys and invalid group references before exposing any entries. Blank means only U+0009–000D, U+0020, U+0085, U+00A0, U+1680, U+2000–200A, U+2028, U+2029, U+202F, U+205F or U+3000. Leading or trailing whitespace in nonblank text is significant. The empty snapshot has two empty arrays and deliberately leaves every official string intact.

## Source selection and fallback

An original, successful, non-reentrant query on the Unity main thread must identify the same Taiwan language before and after the call, with the same language epoch. The source callback observes the actual source, exact dictionary key, text term type, language array and unique `Chinese Traditional` / `zh-TW` column. Its raw value must match the entry digest. Before substituting the result, the runtime rechecks the selected source, term and array identities, current source order, raw text, projected output and method ownership. An observation outside the exact Taiwan pair cannot capture Taiwan provenance and leaves the official output untouched without enumerating global hooks. A change to unrelated language text cannot invalidate its Taiwan counterpart. A mismatch isolates the term and any atomic siblings. Other languages, source tables, saves and editable player text remain under game control.

Parameter, markup and PC / Any specialization rules are checked before applying replacement text. The original success flag and parameter provider are preserved. A missing source can become eligible on a later query. Zero eligible terms at one observation does not invalidate the loaded snapshot. Disabling the player preference or leaving the Taiwan language suppresses translation effects. Re-enabling reuses the same verified snapshot. Before republishing cached text, a synchronous refresh observes query ownership once when it first needs to validate an eligible lease. If a query observes an ownership conflict during a setter callback, later targets in that refresh retain their official text. A later independent refresh or setter obtains a new observation. Returning to official text does not require permission to publish a translation. Ownership diagnostics identify the operation, method, slot, owner, callback and ordering. A continuous conflict is reported once per affected operation. After an observation in the same scope establishes that it cleared, its recurrence produces a new record. A skipped global scan cannot establish that an unplanned use of the owner has cleared. Method-contract diagnostics retain the observed candidates and evaluated digests for the rejected role or reachable branch. Replace the file through the installer and restart the game to select a new snapshot.

An unreadable or invalid snapshot retains the official strings. A missing key in a valid snapshot also retains the official result. The runtime distributes no previous snapshot. Installer transaction rollback independently restores the actual pre-transaction bytes.

Display setters retain the prior restoration record until the call's actual result is known. A skipped call or early exception can leave that record valid. A proven write followed by an exception can carry restoration responsibility while preserving the original exception. A later assignment on the same target takes precedence. On the supported numeric TMP path, the formatter's buffer and publication state provide the readback. When those observations cannot distinguish two writers, the target keeps its current fields and local diagnostics record the uncertainty.

## Maintenance

The maintained file is `data/translations/zh-TW.json`. Validate its format and the separately maintained key-scoped terminology before packaging. Local terminology checks apply to overrides that are present. They do not require all scoped keys to appear in every future snapshot. Keep source verification, authorization to edit a particular translation and actual game rendering distinct. See [localization policy](translation-policy.md) and [terminology](terminology.md).
