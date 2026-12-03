using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace HF1TW.Core
{
    /// <summary>Validates the supported I2 Windows platform and TextMeshPro format branches.</summary>
    /// <remarks>Projects strings without invoking host methods or resolving game parameter values.</remarks>
    public static class TranslationFormat
    {
        /// <summary>Identify position-only argument slots supported by the host path.</summary>
        private static readonly Regex positional = new Regex(@"\{[0-9]+\}", RegexOptions.CultureInvariant);
        /// <summary>Distinguish literal bracketed button placeholders from I2 control tags.</summary>
        private static readonly Regex bracketedPosition = new Regex(@"\[\{[0-9]+\}\]", RegexOptions.CultureInvariant);
        /// <summary>Locate the platform branch markers understood by the verified Windows method.</summary>
        private static readonly Regex specialization = new Regex(@"\[i2s_(PC|PS4|XBox|Any)\]", RegexOptions.CultureInvariant);
        /// <summary>Recognize the supported TMP markup forms without evaluating markup.</summary>
        private static readonly Regex tag = new Regex("^<(?:/?(?:b|u|color|link)|color=white|link=\"https://[^<>\"\\s]+\"|size=(?:100|200)%)>", RegexOptions.CultureInvariant);
        /// <summary>Recognize numeric comparisons containing literal angle brackets.</summary>
        private static readonly Regex comparison = new Regex(@"^[<>]\s*[0-9]+(?:\.[0-9]+)?", RegexOptions.CultureInvariant);
        /// <summary>Tell the caller whether an actual inner PC-specialization observation is required.</summary>
        /// <param name="text">Raw I2 term value inspected for specialization markers.</param>
        /// <returns>True when a platform marker requires an observed PC branch at runtime.</returns>
        public static bool HasPlatform(string text) => text.IndexOf("[i2s_", StringComparison.Ordinal) >= 0;
        /// <summary>Check both representations without publishing the host-specific projection.</summary>
        /// <param name="original">Raw Taiwan source before host projection.</param>
        /// <param name="replacement">Maintained translation of that source.</param>
        /// <returns>True if the supported branches, positions and markup are compatible.</returns>
        public static bool Supported(string original, string replacement) => TryPrepare(original, replacement, out _, out _, out _);

        /// <summary>Split the default and named specializations while rejecting repeated or unrecognized labels.</summary>
        /// <param name="value">Unprojected source or translated term.</param>
        /// <param name="labels">Receives the prefix branch and each ordered platform label.</param>
        /// <param name="texts">Receives the corresponding branch substrings; partial on failure.</param>
        /// <returns>True for a unique, supported set of branch markers and literal brackets.</returns>
        private static bool Branches(string value, out List<string> labels, out List<string> texts)
        {
            labels = new List<string> { "" }; texts = new List<string>(); int start = 0;
            foreach (Match match in specialization.Matches(value))
            {
                texts.Add(value.Substring(start, match.Index - start));
                string label = match.Groups[1].Value;
                if (labels.Contains(label)) return false;
                labels.Add(label); start = match.Index + match.Length;
            }
            texts.Add(value.Substring(start));
            return texts.All(text => { string rest = bracketedPosition.Replace(text, ""); return rest.IndexOf('[') < 0 && rest.IndexOf(']') < 0 && text != "---"; });
        }

        /// <summary>Compare supported tags structurally, preserving literal face or comparison punctuation.</summary>
        /// <param name="text">One branch of the unformatted term.</param>
        /// <param name="tags">Receives recognized tags and significant literal punctuation in order.</param>
        /// <returns>True when the recognized structure is internally balanced and supported.</returns>
        /// <remarks>Paired rich-text tags must nest consistently. Supported numeric comparisons and face punctuation are inspected as literal text. Rejection leaves the original display path available.</remarks>
        private static bool Markup(string text, out List<string> tags)
        {
            tags = new List<string>(); var stack = new Stack<string>();
            for (int i = 0; i < text.Length; ++i)
            {
                if (text[i] != '<' && text[i] != '>') continue;
                string tail = text.Substring(i); var match = tag.Match(tail);
                if (!match.Success)
                {
                    // A comparison or the observed heart is literal text, never a tag.
                    var literal = comparison.Match(tail);
                    if (literal.Success) { i += literal.Length - 1; continue; }
                    int end = i + 1; while (end < text.Length && text[end] == text[i]) ++end;
                    bool face = i > 0 && (text[i - 1] == ':' || text[i - 1] == ';' || text[i - 1] == '\uff1a' || text[i - 1] == '\uff1b');
                    if (end - i > 2 || !face && !TranslationJson.Blank(text.Substring(end))) return false;
                    tags.Add("literal:" + (face ? text[i - 1].ToString() : "") + text.Substring(i, end - i)); i = end - 1; continue;
                }
                string token = match.Value; tags.Add(token); i += token.Length - 1;
                if (token.StartsWith("<size=", StringComparison.Ordinal)) continue;
                bool closing = token[1] == '/';
                string name = token.Substring(closing ? 2 : 1).Split('=', '>')[0];
                if (closing) { if (stack.Count == 0 || stack.Pop() != name) return false; }
                else
                {
                    if ((name == "color" || name == "link") && token.IndexOf('=') < 0) return false;
                    stack.Push(name);
                }
            }
            return stack.Count == 0;
        }

        /// <summary>Validate parameter multisets and markup per branch, then project the actual PC or default text.</summary>
        /// <param name="original">Source string from the Taiwan field of the selected term.</param>
        /// <param name="replacement">Maintained translation associated with the exact term key.</param>
        /// <param name="originalPc">Receives the source projection to compare with the native output.</param>
        /// <param name="replacementPc">Receives the corresponding translation when validation succeeds.</param>
        /// <param name="reason">Receives the supported state or the specific failed format family.</param>
        /// <returns>True only if both representations support equivalent parameter and markup behavior in each branch.</returns>
        /// <remarks>All branches must have corresponding labels, bracketed placeholders, numeric parameter multisets and markup. PC is selected when present, otherwise the verified host behavior selects the prefix. Outputs on failure are diagnostic only.</remarks>
        public static bool TryPrepare(string original, string replacement, out string originalPc, out string replacementPc, out string reason)
        {
            originalPc = original; replacementPc = replacement; reason = "UnsupportedPlatform";
            if (!Branches(original, out var labels, out var originals) || !Branches(replacement, out var otherLabels, out var replacements) || !labels.SequenceEqual(otherLabels)) return false;
            for (int i = 0; i < originals.Count; ++i)
            {
                string a = originals[i], b = replacements[i]; reason = "UnsupportedParameter";
                if (!bracketedPosition.Matches(a).Cast<Match>().Select(m => m.Value).SequenceEqual(bracketedPosition.Matches(b).Cast<Match>().Select(m => m.Value))) return false;
                if (new[] { a, b }.Any(value => { string rest = positional.Replace(value, ""); return rest.IndexOf('{') >= 0 || rest.IndexOf('}') >= 0; })) return false;
                if (!positional.Matches(a).Cast<Match>().Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal)
                    .SequenceEqual(positional.Matches(b).Cast<Match>().Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal))) return false;
                reason = "UnsupportedMarkup";
                if (!Markup(a, out var left) || !Markup(b, out var right) || !left.SequenceEqual(right)) return false;
            }
            // The inspected PC provider falls back to Any, which returns the prefix.
            int pc = labels.IndexOf("PC"); if (pc < 0) pc = 0;
            originalPc = originals[pc]; replacementPc = replacements[pc];
            if (TranslationJson.Blank(originalPc) || TranslationJson.Blank(replacementPc)) { reason = "EmptyPcBranch"; return false; }
            reason = "SupportedPc"; return true;
        }
    }
}
