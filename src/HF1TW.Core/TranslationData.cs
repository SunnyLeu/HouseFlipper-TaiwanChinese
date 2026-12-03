using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Newtonsoft.Json.Linq;

namespace HF1TW.Core
{
    /// <summary>One exact localized I2 term and the original Taiwan text it can replace.</summary>
    public sealed class TranslationEntry
    {
        /// <summary>The unmodified, case-sensitive I2 dictionary key.</summary>
        public string Key { get; }

        /// <summary>SHA-256 of the strict UTF-8 encoding of the unmodified target-language field.</summary>
        public string OriginalSha256 { get; }

        /// <summary>The complete replacement, including intentional whitespace and format markers.</summary>
        public string Text { get; }

        /// <summary>Reverse membership derived from the validated group table before publication.</summary>
        public string? GroupId { get; internal set; }

        /// <summary>Last immutable string instance verified against this entry.</summary>
        /// <remarks>A different instance must pass the UTF-8 digest check before replacing the cached reference.</remarks>
        private string? verifiedOriginal;

        /// <summary>Construct an entry only after the reader has validated its required fields.</summary>
        /// <param name="key">Exact I2 term key from the validated snapshot.</param>
        /// <param name="hash">Expected SHA-256 of the original Taiwan text.</param>
        /// <param name="text">Unmodified replacement string, including whitespace and markup.</param>
        internal TranslationEntry(string key, string hash, string text)
        {
            Key = key;
            OriginalSha256 = hash;
            Text = text;
        }

        /// <summary>Validate the actual Taiwan field. Return the observed digest for a mismatch diagnostic.</summary>
        /// <param name="value">Raw value of the observed Taiwan column.</param>
        /// <param name="digest">Receives its actual digest, or the already verified digest for the same immutable instance.</param>
        /// <returns>True when the exact UTF-8 content matches the required original.</returns>
        /// <exception cref="System.Text.EncoderFallbackException">The raw host value contains UTF-16 that cannot be encoded as strict UTF-8.</exception>
        public bool MatchesOriginal(string value, out string digest)
        {
            if (ReferenceEquals(value, verifiedOriginal))
            {
                digest = OriginalSha256;
                return true;
            }

            digest = TranslationJson.HashText(value);
            if (digest != OriginalSha256) return false;
            verifiedOriginal = value;
            return true;
        }
    }

    /// <summary>An entire structurally verified snapshot. The runtime selects one per process.</summary>
    public sealed class TranslationSnapshot
    {
        /// <summary>Exact keys indexed with ordinal comparison, including a valid empty table.</summary>
        public IReadOnlyDictionary<string, TranslationEntry> Entries { get; }

        /// <summary>Groups whose members must all remain eligible before publishing any member.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Groups { get; }

        /// <summary>Expose read-only views after all references and identifiers have been checked.</summary>
        /// <param name="entries">Validated ordinal key index, including derived group references.</param>
        /// <param name="groups">Validated group identifiers and complete member lists.</param>
        private TranslationSnapshot(Dictionary<string, TranslationEntry> entries, Dictionary<string, IReadOnlyList<string>> groups)
        {
            Entries = new ReadOnlyDictionary<string, TranslationEntry>(entries);
            Groups = new ReadOnlyDictionary<string, IReadOnlyList<string>>(groups);
        }

        /// <summary>Decode strict UTF-8, reject ambiguity and build the complete source lookup before returning.</summary>
        /// <param name="bytes">Complete encoded snapshot read for this process.</param>
        /// <returns>The verified set of entries and atomic groups, including an explicitly empty snapshot.</returns>
        /// <exception cref="FormatException">The document grammar, schema, locale, entry or atomic-group structure is invalid.</exception>
        /// <exception cref="System.Text.DecoderFallbackException">The source is not valid UTF-8.</exception>
        /// <remarks>Every entry and group must validate before this method returns a snapshot.</remarks>
        public static TranslationSnapshot Parse(byte[] bytes)
        {
            var root = TranslationJson.Parse(bytes);
            TranslationJson.Fields(root, "schemaVersion", "kind", "locale", "entries", "atomicGroups");
            TranslationJson.Integer(root, "schemaVersion", 2, 2);
            if (TranslationJson.Text(root, "kind") != "translation" || TranslationJson.Text(root, "locale") != "zh-TW")
                throw new FormatException("Expected a translation snapshot for zh-TW.");

            var entries = new Dictionary<string, TranslationEntry>(StringComparer.Ordinal);
            foreach (var item in TranslationJson.Array(root, "entries"))
            {
                var row = TranslationJson.Object(item);
                TranslationJson.Fields(row, "key", "expectedOriginalZhTwSha256", "text");
                string key = TranslationJson.Text(row, "key", false);
                if (key.Length == 0 || entries.ContainsKey(key))
                    throw new FormatException("Duplicate or empty translation key: " + key);
                if (key.StartsWith("Fonts/", StringComparison.Ordinal))
                    throw new FormatException("Font resources cannot be translation keys: " + key);
                entries.Add(key, new TranslationEntry(key, TranslationJson.Sha(row, "expectedOriginalZhTwSha256"), TranslationJson.Text(row, "text")));
            }

            var groups = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (var item in TranslationJson.Array(root, "atomicGroups"))
            {
                var row = TranslationJson.Object(item);
                TranslationJson.Fields(row, "groupId", "keys");
                string id = TranslationJson.Text(row, "groupId");
                if (groups.ContainsKey(id)) throw new FormatException("Duplicate atomic group: " + id);
                var members = new List<string>();
                foreach (var token in TranslationJson.Array(row, "keys"))
                {
                    if (token.Type != JTokenType.String) throw new FormatException("Expected string member in group " + id);
                    string key = (string)token!;
                    if (!entries.TryGetValue(key, out var member) || member.GroupId != null)
                        throw new FormatException("Missing or repeated group member: " + id + " key=" + key);
                    member.GroupId = id;
                    members.Add(key);
                }
                if (members.Count < 2) throw new FormatException("Atomic group requires at least two members: " + id);
                groups.Add(id, members.AsReadOnly());
            }
            return new TranslationSnapshot(entries, groups);
        }
    }
}
