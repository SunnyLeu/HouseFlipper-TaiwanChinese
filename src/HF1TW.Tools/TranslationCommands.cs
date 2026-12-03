using HF1TW.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

/// <summary>Validate release translation data and key-scoped terminology during maintenance.</summary>
internal static class TranslationCommands
{
    /// <summary>Check the complete snapshot and each applicable literal without loading game libraries.</summary>
    /// <param name="args">The verification command followed by the snapshot path and the terminology-rule path.</param>
    /// <returns>Zero after validating the snapshot, checking every applicable rule and printing the observed counts.</returns>
    /// <exception cref="ArgumentException">The invocation does not supply both input paths.</exception>
    /// <exception cref="FormatException">The snapshot or glossary is malformed or a scoped entry lacks its required literal.</exception>
    /// <exception cref="IOException">An input file could not be read.</exception>
    /// <remarks>Each glossary rule applies only to its exact case-sensitive keys present in this complete snapshot. No term is admitted, removed or rewritten during verification.</remarks>
    internal static int Run(string[] args)
    {
        if (args.Length != 3) throw new ArgumentException("translation-verify <snapshot> <glossary>");
        TranslationSnapshot snapshot;
        try { snapshot = TranslationSnapshot.Parse(File.ReadAllBytes(args[1])); }
        catch (Exception error) { error.Data["SnapshotPath"] = Path.GetFullPath(args[1]); throw; }

        int ruleCount = 0;
        int checkedTerms = 0;
        try
        {
            var glossary = TranslationJson.Parse(File.ReadAllBytes(args[2]));
            TranslationJson.Fields(glossary, "rules");
            foreach (var token in TranslationJson.Array(glossary, "rules"))
            {
                var rule = TranslationJson.Object(token);
                TranslationJson.Fields(rule, "keys", "required_target_literal");
                string literal = TranslationJson.Text(rule, "required_target_literal");
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in TranslationJson.Array(rule, "keys"))
                {
                    if (item.Type != JTokenType.String) throw new FormatException("Expected a glossary key for " + literal);
                    string key = (string)item!;
                    if (key.Length == 0 || !keys.Add(key)) throw new FormatException("Empty or duplicate glossary key: " + key);
                    // An absent override uses the official result and imposes no requirement on the game.
                    if (!snapshot.Entries.TryGetValue(key, out var entry)) continue;
                    if (!entry.Text.Contains(literal, StringComparison.Ordinal))
                        throw new FormatException("Required literal missing. key=" + key + " expected=" + literal + " actual=" + entry.Text);
                    ++checkedTerms;
                }
                if (keys.Count == 0) throw new FormatException("Glossary rule has an empty scope: " + literal);
                ++ruleCount;
            }
        }
        catch (Exception error) { error.Data["GlossaryPath"] = Path.GetFullPath(args[2]); throw; }
        Console.WriteLine(JsonConvert.SerializeObject(new { entries = snapshot.Entries.Count, groups = snapshot.Groups.Count, rules = ruleCount, checkedTerms }));
        return 0;
    }
}
