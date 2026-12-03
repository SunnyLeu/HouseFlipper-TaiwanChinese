using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace HF1TW.Plugin
{
    /// <summary>Optional prewarming observes language source catalogs separately from the live label renderer.</summary>
    internal sealed partial class TaiwanFontRuntime
    {
        /// <summary>Records a structural catalog failure; live target demand remains enabled.</summary>
        private bool corpusCatalogUnavailable;
        /// <summary>Backlog of observed terms paired with their exact Taiwan language slot.</summary>
        private readonly Queue<object> corpusTerms = new Queue<object>();
        /// <summary>Tracks source identity per coordinator to prevent duplicate warm-up and repeated source errors.</summary>
        private readonly HashSet<object> corpusSources = new HashSet<object>(ReferenceComparer<object>.Instance);

        /// <summary>Collects optional language corpus data. Source enumeration may be unavailable before
        /// localization initializes; glyph demand from active labels remains independent.</summary>
        /// <remarks>Corpus discovery is optional. Runtime source and term failures are recorded with their actual scope while direct glyph demand remains available.</remarks>
        private void CollectCorpus()
        {
            if (Quitting || corpusCatalogUnavailable) return;
            try
            {
                var sourceType = game.GetType("I2.Loc.LanguageSourceData", true)!;
                var owner = contract.LanguageName.DeclaringType!;
                foreach (var field in owner.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (!field.FieldType.IsGenericType || field.FieldType.GetGenericArguments().Length != 1 ||
                        field.FieldType.GetGenericArguments()[0] != sourceType) continue;
                    if (!(field.GetValue(null) is IEnumerable sources)) continue;
                    foreach (var source in sources)
                    {
                        if (source == null || corpusSources.Contains(source)) continue;
                        try
                        {
                            if (!(sourceType.GetField("mLanguages")!.GetValue(source) is IList languages)) continue;
                            int index = -1;
                            for (int i = 0; i < languages.Count; i++)
                            {
                                var language = languages[i] ?? throw new InvalidDataException("Null language entry at index=" + i);
                                var type = language.GetType();
                                if (!FontTextPolicy.Taiwan(type.GetField("Name")!.GetValue(language) as string, type.GetField("Code")!.GetValue(language) as string)) continue;
                                if (index >= 0) throw new InvalidDataException("Multiple Taiwan language slots: first=" + index + " next=" + i);
                                index = i;
                            }
                            if (index < 0 || !(sourceType.GetField("mTerms")!.GetValue(source) is IList terms) || terms.Count == 0) continue;
                            corpusSources.Add(source); Diagnostics.CorpusSources++;
                            foreach (var term in terms)
                                if (term != null) { corpusTerms.Enqueue(Tuple.Create(term, index)); Diagnostics.CorpusTerms++; }
                        }
                        catch (Exception error)
                        {
                            corpusSources.Add(source);
                            Diagnostics.Failure(error, "Optional font corpus source type=" + source.GetType().FullName +
                                " identity=" + RuntimeHelpers.GetHashCode(source) + "; other sources and live glyph requests continue");
                        }
                    }
                }
            }
            catch (Exception error)
            {
                // An incompatible catalog shape is optional. Avoid raising the same structural
                // failure every tick; live targets can still request every glyph on demand.
                corpusCatalogUnavailable = true;
                Diagnostics.Failure(error, "Optional font corpus enumeration unavailable; on-demand glyphs remain enabled");
            }
            Diagnostics.CorpusPending = corpusTerms.Count;
        }

        /// <summary>Prepares a bounded batch without allowing optional data to disable font rendering.</summary>
        private void CorpusBatch()
        {
            if (Quitting) return;
            int budget = 128;
            var required = new HashSet<uint>();
            while (budget-- > 0 && corpusTerms.Count != 0)
            {
                var entry = (Tuple<object, int>)corpusTerms.Dequeue();
                string? key = null;
                try
                {
                    var type = entry.Item1.GetType();
                    key = type.GetField("Term")!.GetValue(entry.Item1) as string;
                    if (key?.StartsWith("Fonts/", StringComparison.Ordinal) == true) continue;
                    foreach (string name in new[] { "Languages", "Languages_Touch" })
                    {
                        var texts = type.GetField(name)?.GetValue(entry.Item1) as string[];
                        if (texts == null || entry.Item2 >= texts.Length) continue;
                        foreach (uint cp in FontTextPolicy.Scalars(texts[entry.Item2], true)) required.Add(cp);
                    }
                }
                catch (Exception error)
                {
                    Diagnostics.Failure(error, "Optional font corpus entry=" + (key ?? "unknown") +
                        " identity=" + RuntimeHelpers.GetHashCode(entry.Item1) + " languageIndex=" + entry.Item2);
                }
            }
            try
            {
                cachedAssets?.AddFoundation(required);
                if (cachedAssets != null && !cachedAssets.WarmBatch())
                    Diagnostics.State("WarmBatchIncomplete qualified-targets=Preserved original-error=Recorded");
            }
            catch (Exception error) { Diagnostics.Failure(error, "Optional font prewarm id=" + SelectedFontId + "; target glyph preparation remains available"); }
            Diagnostics.CorpusPending = corpusTerms.Count;
        }
    }
}
