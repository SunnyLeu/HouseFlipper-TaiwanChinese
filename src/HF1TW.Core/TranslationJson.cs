using System;
using System.Globalization;
using System.Text;
using Newtonsoft.Json.Linq;

namespace HF1TW.Core
{
    /// <summary>Parses the closed translation JSON grammar and validates its typed fields.</summary>
    /// <remarks>Numbers are parsed directly as signed 64-bit integers. Permissive JSON extensions and floating-point coercion are excluded.</remarks>
    public static class TranslationJson
    {
        /// <summary>Strict UTF-8 encoding with no BOM and no lossy replacement fallback.</summary>
        public static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        /// <summary>Decode a complete object, reject a BOM and require only JSON whitespace after the root.</summary>
        /// <param name="bytes">Complete document in strict UTF-8, without a byte-order mark.</param>
        /// <param name="maxDepth">Maximum nesting of arrays and objects, counting the root as one.</param>
        /// <returns>The fully consumed root object with case-sensitive property names.</returns>
        /// <exception cref="ArgumentNullException">No input buffer was supplied.</exception>
        /// <exception cref="FormatException">The document is ambiguous, malformed, exceeds the depth limit or has a non-object root.</exception>
        /// <exception cref="DecoderFallbackException">The input contains invalid UTF-8.</exception>
        /// <exception cref="EncoderFallbackException">A JSON Unicode escape decoded to a string with an unpaired surrogate.</exception>
        public static JObject Parse(byte[] bytes, int maxDepth = 4)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191) throw new FormatException("TranslationUtf8Bom");
            var parser = new Parser(Utf8.GetString(bytes), maxDepth);
            var result = parser.Value(0) as JObject ?? throw new FormatException("TranslationRootObject");
            parser.End(); return result;
        }
        /// <summary>Hash exact UTF-8 text without Unicode or line-ending normalization.</summary>
        /// <param name="value">Unmodified source string, including any leading or trailing whitespace.</param>
        /// <returns>Lowercase SHA-256 of the strict UTF-8 representation.</returns>
        /// <exception cref="EncoderFallbackException">The string contains an unpaired surrogate.</exception>
        public static string HashText(string value) => Fingerprint.Bytes(Utf8.GetBytes(value));
        /// <summary>Recognize precisely the contract whitespace set, including the empty string.</summary>
        /// <param name="value">String whose individual code units are checked against the contract whitespace set.</param>
        /// <returns>True for an empty or entirely whitespace value.</returns>
        public static bool Blank(string value)
        {
            foreach (char c in value)
                if (!(c >= '\u0009' && c <= '\u000d' || c == '\u0020' || c == '\u0085' || c == '\u00a0' ||
                    c == '\u1680' || c >= '\u2000' && c <= '\u200a' || c == '\u2028' || c == '\u2029' ||
                    c == '\u202f' || c == '\u205f' || c == '\u3000')) return false;
            return true;
        }
        /// <summary>Reject unknown and missing fields before consumers inspect any values.</summary>
        /// <param name="obj">Object to check before interpreting its properties.</param>
        /// <param name="names">Complete allowed and required set of property names.</param>
        /// <exception cref="FormatException">A property is unknown or required content is missing.</exception>
        public static void Fields(JObject obj, params string[] names)
        {
            var expected = new System.Collections.Generic.HashSet<string>(names, StringComparer.Ordinal);
            foreach (var property in obj.Properties()) if (!expected.Remove(property.Name)) throw new FormatException("TranslationUnknownField:" + property.Name);
            if (expected.Count != 0) throw new FormatException("TranslationMissingField:" + string.Join(",", expected));
        }
        /// <summary>Require a JSON string; optionally allow empty or whitespace-only content for exact comparisons.</summary>
        /// <param name="obj">Object containing the field.</param>
        /// <param name="name">Exact property name.</param>
        /// <param name="nonblank">Require a nonblank value when true; otherwise preserve empty and whitespace content.</param>
        /// <returns>The string without normalization or trimming.</returns>
        /// <exception cref="FormatException">The field is not a string or violates the requested whitespace rule.</exception>
        public static string Text(JObject obj, string name, bool nonblank = true)
        {
            if (obj[name]?.Type != JTokenType.String) throw new FormatException("TranslationString:" + name);
            string value = (string)obj[name]!;
            if (nonblank && Blank(value)) throw new FormatException("TranslationBlank:" + name);
            return value;
        }
        /// <summary>Require the lowercase hexadecimal representation of a SHA-256 digest.</summary>
        /// <param name="obj">Object containing the recorded content identity.</param>
        /// <param name="name">Exact digest property name.</param>
        /// <returns>A 64-character lowercase hexadecimal SHA-256 string.</returns>
        /// <exception cref="FormatException">The field is missing, not a string or not in the required digest format.</exception>
        public static string Sha(JObject obj, string name)
        {
            var value = Text(obj, name);
            if (value.Length != 64) throw new FormatException("TranslationSha256:" + name);
            foreach (char c in value) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) throw new FormatException("TranslationSha256:" + name);
            return value;
        }
        /// <summary>Read an exact signed integer and enforce the supplied contract bounds.</summary>
        /// <param name="obj">Object containing the bounded schema or contract value.</param>
        /// <param name="name">Exact numeric property name.</param>
        /// <param name="minimum">Inclusive lower bound.</param>
        /// <param name="maximum">Inclusive upper bound.</param>
        /// <returns>The signed 64-bit value within the requested bounds.</returns>
        /// <exception cref="FormatException">The field is not an integer or is outside the specified interval.</exception>
        public static long Integer(JObject obj, string name, long minimum, long maximum)
        {
            if (obj[name]?.Type != JTokenType.Integer) throw new FormatException("TranslationInteger:" + name);
            long value = (long)obj[name]!;
            if (value < minimum || value > maximum) throw new FormatException("TranslationIntegerRange:" + name);
            return value;
        }
        /// <summary>Require a present JSON object at the consumer's current location.</summary>
        /// <param name="token">Node expected to contain named properties.</param>
        /// <returns>The original object node.</returns>
        /// <exception cref="FormatException">The node is absent or not an object.</exception>
        public static JObject Object(JToken? token) => token as JObject ?? throw new FormatException("TranslationObject");
        /// <summary>Require a present JSON array at the named object property.</summary>
        /// <param name="obj">Object containing the expected collection.</param>
        /// <param name="name">Exact collection property name.</param>
        /// <returns>The original array node.</returns>
        /// <exception cref="FormatException">The field is absent or not an array.</exception>
        public static JArray Array(JObject obj, string name) => obj[name] as JArray ?? throw new FormatException("TranslationArray:" + name);

        /// <summary>Single-pass grammar reader retaining character offsets for syntax diagnostics.</summary>
        private sealed class Parser
        {
            /// <summary>Strictly decoded source document; escapes are interpreted only within parsed strings.</summary>
            private readonly string text;
            /// <summary>Maximum allowed container depth for this file format.</summary>
            private readonly int maximum;
            /// <summary>Next UTF-16 code unit to inspect in the decoded input.</summary>
            private int offset;
            /// <summary>Bind one input document and its caller's structural depth limit.</summary>
            /// <param name="text">Strictly decoded document whose offsets are reported on failure.</param>
            /// <param name="maximum">Allowed number of nested containers.</param>
            internal Parser(string text, int maximum) { this.text = text; this.maximum = maximum; }
            /// <summary>Skip only the four whitespace characters permitted by JSON.</summary>
            private void Space() { while (offset < text.Length && (text[offset] == ' ' || text[offset] == '\t' || text[offset] == '\r' || text[offset] == '\n')) ++offset; }
            /// <summary>Attach the failure location to a grammar-specific reason.</summary>
            /// <param name="reason">Grammar condition that failed at the current cursor.</param>
            /// <returns>A format error containing the actual offset.</returns>
            private FormatException Error(string reason) => new FormatException(reason + "; offset=" + offset.ToString(CultureInfo.InvariantCulture));
            /// <summary>Inspect the next non-whitespace code unit without consuming it.</summary>
            /// <returns>Next non-whitespace UTF-16 code unit, or a zero sentinel at end of input.</returns>
            private char Peek() { Space(); return offset < text.Length ? text[offset] : '\0'; }
            /// <summary>Consume one expected delimiter or fail at the observed position.</summary>
            /// <param name="value">Delimiter required at the next non-whitespace position.</param>
            /// <exception cref="FormatException">The next character does not match the required delimiter.</exception>
            private void Need(char value) { if (Peek() != value) throw Error("TranslationJsonExpected:" + value); ++offset; }
            /// <summary>Reject a second root or any other content after the parsed value.</summary>
            /// <exception cref="FormatException">Data remains after the root value and JSON whitespace.</exception>
            internal void End() { if (Peek() != '\0' || offset != text.Length) throw Error("TranslationTrailingContent"); }
            /// <summary>Read a bounded container, string, literal or exact integer; reject ambiguous property names.</summary>
            /// <param name="depth">Current number of containing arrays and objects.</param>
            /// <returns>The next parsed token with its original scalar type.</returns>
            /// <exception cref="FormatException">A token is malformed, a key repeats or the nesting/integer bounds are exceeded.</exception>
            /// <remarks>Each nested container increments the depth. Object keys are checked before values are accepted, and scalar numbers are parsed as invariant signed integers with no floating-point conversion.</remarks>
            internal JToken Value(int depth)
            {
                char c = Peek();
                if (c == '{' || c == '[')
                {
                    if (++depth > maximum) throw Error("TranslationContainerDepth");
                    ++offset;
                    if (c == '{')
                    {
                        var obj = new JObject();
                        if (Peek() == '}') { ++offset; return obj; }
                        while (true)
                        {
                            string key = String(); Need(':');
                            if (obj.Property(key) != null) throw Error("TranslationDuplicateProperty:" + key);
                            obj.Add(key, Value(depth));
                            if (Peek() == '}') { ++offset; return obj; }
                            Need(',');
                        }
                    }
                    var array = new JArray();
                    if (Peek() == ']') { ++offset; return array; }
                    while (true) { array.Add(Value(depth)); if (Peek() == ']') { ++offset; return array; } Need(','); }
                }
                if (c == '"') return new JValue(String());
                foreach (string literal in new[] { "true", "false", "null" })
                    if (offset + literal.Length <= text.Length && string.CompareOrdinal(text, offset, literal, 0, literal.Length) == 0)
                    { offset += literal.Length; return literal == "null" ? JValue.CreateNull() : new JValue(literal == "true"); }
                int start = offset;
                if (c == '-') ++offset;
                if (offset >= text.Length || text[offset] < '0' || text[offset] > '9') throw Error("TranslationJsonValue");
                if (text[offset] == '0') ++offset;
                else while (offset < text.Length && text[offset] >= '0' && text[offset] <= '9') ++offset;
                if (!long.TryParse(text.Substring(start, offset - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number)) throw Error("TranslationIntegerOverflow");
                return new JValue(number);
            }
            /// <summary>Decode JSON string escapes and reject control characters and unpaired surrogates.</summary>
            /// <returns>Decoded string with all original Unicode and whitespace retained.</returns>
            /// <exception cref="FormatException">A quote, control character or escape violates JSON grammar.</exception>
            /// <exception cref="EncoderFallbackException">The decoded UTF-16 contains an unpaired surrogate.</exception>
            /// <remarks>Control characters and malformed escapes are rejected with an offset. The completed string is validated for strict UTF-8 representability so escaped unpaired surrogates cannot enter a snapshot.</remarks>
            private string String()
            {
                Need('"'); var value = new StringBuilder(); bool closed = false;
                while (offset < text.Length)
                {
                    char c = text[offset++];
                    if (c == '"') { closed = true; break; }
                    if (c < 32) throw Error("TranslationControlInString");
                    if (c == '\\')
                    {
                        if (offset == text.Length) throw Error("TranslationEscape");
                        c = text[offset++];
                        switch (c)
                        {
                            case '"': case '\\': case '/': break;
                            case 'b': c = '\b'; break;
                            case 'f': c = '\f'; break;
                            case 'n': c = '\n'; break;
                            case 'r': c = '\r'; break;
                            case 't': c = '\t'; break;
                            case 'u':
                                if (offset + 4 > text.Length) throw Error("TranslationUnicodeEscape");
                                int code = 0;
                                for (int i = 0; i < 4; ++i)
                                {
                                    char digit = text[offset++];
                                    int n = digit >= '0' && digit <= '9' ? digit - '0' : digit >= 'a' && digit <= 'f' ? digit - 'a' + 10 : digit >= 'A' && digit <= 'F' ? digit - 'A' + 10 : -1;
                                    if (n < 0) throw Error("TranslationUnicodeEscape"); code = code * 16 + n;
                                }
                                c = (char)code; break;
                            default: throw Error("TranslationEscape");
                        }
                    }
                    value.Append(c);
                }
                if (!closed) throw Error("TranslationUnterminatedString");
                string result = value.ToString(); Utf8.GetByteCount(result); return result;
            }
        }
    }
}
