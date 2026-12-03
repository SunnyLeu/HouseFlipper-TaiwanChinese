using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization.Json;

namespace HF1TW.Core
{
    /// <summary>Reads player-facing labels from the resources of the same assembly as the module.
    /// A missing label is diagnosed once and the control remains accessible by its identifier.</summary>
    public static class PlayerText
    {
        /// <summary>Labels loaded once from this product assembly; absent entries use the stable identifier.</summary>
        private static readonly Dictionary<string, string> labels = Load();
        /// <summary>Deduplicate missing-label diagnostics by exact resource key across calling threads.</summary>
        private static readonly HashSet<string> missing = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Opens the embedded UTF-8 resource once without consulting user or game paths.</summary>
        /// <returns>The resource identifier to display-text map, or an empty map after reporting a load failure.</returns>
        private static Dictionary<string, string> Load()
        {
            try
            {
                using (var stream = typeof(PlayerText).GetTypeInfo().Assembly.GetManifestResourceStream("HF1TW.WorkshopText")
                    ?? throw new FileNotFoundException("Embedded player text is unavailable", "HF1TW.WorkshopText"))
                {
                    var reader = new DataContractJsonSerializer(typeof(Dictionary<string, string>),
                        new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
                    return (Dictionary<string, string>?)reader.ReadObject(stream)
                        ?? throw new InvalidDataException("Expected a dictionary of player-facing labels");
                }
            }
            catch (Exception error)
            {
                DebugSafeException.ReportLocal(error, "PlayerText.Load");
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }
        }

        /// <summary>Returns the exact display value or the missing label's stable identifier.</summary>
        /// <param name="key">Stable resource identifier requested by a display component.</param>
        /// <returns>The exact localized label, or its identifier after reporting an unavailable label.</returns>
        public static string Get(string key)
        {
            if (labels.TryGetValue(key, out var value) && value != null) return value;
            bool first;
            lock (missing) first = missing.Add(key);
            if (first) DebugSafeException.ReportLocal(new KeyNotFoundException(key), "PlayerText.Get: display identifier used");
            return key;
        }
    }
}
