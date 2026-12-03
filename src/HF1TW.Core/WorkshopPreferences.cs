using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HF1TW.Core
{
    /// <summary>Immutable persisted player intent. Its schema is independent of product versions.</summary>
    public sealed class WorkshopPreferences
    {
        /// <summary>Stable selection used for a new player or a confirmed workshop reset.</summary>
        public static string DefaultFontId => defaults.Value.FontId;

        /// <summary>Fail-safe intent when defaults or a saved preference file cannot be read.</summary>
        internal static WorkshopPreferences Disabled => new WorkshopPreferences(false, false, "jhenghei-ui");

        /// <summary>Load product defaults only on first use. Explicitly supplied saved choices are independent.</summary>
        private static readonly Lazy<WorkshopPreferences> defaults = new Lazy<WorkshopPreferences>(
            () => ReadDefaults(() => typeof(WorkshopPreferences).GetTypeInfo().Assembly.GetManifestResourceStream("HF1TW.WorkshopDefaults")));

        /// <summary>Open, validate and close the embedded preferences using the normal schema. Preserve corrupt or missing-resource diagnostics.</summary>
        /// <param name="open">Opens the schema-1 default resource or returns null when unavailable.</param>
        /// <returns>Validated product defaults, or disabled fail-safe intent after a reported resource failure.</returns>
        private static WorkshopPreferences ReadDefaults(Func<Stream?> open)
        {
            try
            {
                using (var stream = open() ?? throw new FileNotFoundException("Default workshop preferences are missing.", "HF1TW.WorkshopDefaults"))
                using (var buffer = new MemoryStream())
                {
                    stream.CopyTo(buffer);
                    return Parse(buffer.ToArray());
                }
            }
            catch (Exception error)
            {
                DebugSafeException.ReportLocal(error, "Workshop.DefaultPreferences: both effects disabled");
                return Disabled;
            }
        }
        /// <summary>Whether the player requested Taiwan translation effects.</summary>
        public bool TranslationEnabled { get; }
        /// <summary>Whether the player requested a local display font override.</summary>
        public bool FontEnabled { get; }
        /// <summary>Saved local font identifier retained even while the font effect is off.</summary>
        public string FontId { get; }
        /// <summary>Create player intent using first-run defaults when no explicit choice is present.</summary>
        public WorkshopPreferences() : this(defaults.Value.TranslationEnabled, defaults.Value.FontEnabled, defaults.Value.FontId) { }

        /// <summary>Keep an explicitly supplied switch choice and take the unspecified font settings from product defaults.</summary>
        /// <param name="translationEnabled">Explicit translation switch whose value overrides the initial default.</param>
        public WorkshopPreferences(bool translationEnabled) : this(translationEnabled, defaults.Value.FontEnabled, DefaultFontId) { }

        /// <summary>Use the default font selection with independently supplied switch choices.</summary>
        /// <param name="translationEnabled">Explicit translation switch value.</param>
        /// <param name="fontEnabled">Explicit independent font switch value.</param>
        public WorkshopPreferences(bool translationEnabled, bool fontEnabled) : this(translationEnabled, fontEnabled, DefaultFontId) { }

        /// <summary>Represent an explicit complete choice without consulting defaults or rewriting the saved identifier.</summary>
        /// <param name="translationEnabled">Persisted translation intent.</param>
        /// <param name="fontEnabled">Persisted font intent.</param>
        /// <param name="fontId">Exact local font selection retained while the font effect is off.</param>
        /// <exception cref="ArgumentException">The selected font identifier is blank.</exception>
        public WorkshopPreferences(bool translationEnabled, bool fontEnabled, string fontId)
        { if (TranslationJson.Blank(fontId)) throw new ArgumentException("WorkshopFontId"); TranslationEnabled = translationEnabled; FontEnabled = fontEnabled; FontId = fontId; }
        /// <summary>Reject ambiguous schema, booleans and identifiers before exposing persisted settings.</summary>
        /// <param name="bytes">Complete schema-1 preference file in strict UTF-8.</param>
        /// <returns>The two validated switches and unmodified stored font ID.</returns>
        /// <exception cref="FormatException">The schema, fields or value types do not match the preference contract.</exception>
        /// <exception cref="System.Text.DecoderFallbackException">The preference file contains invalid UTF-8.</exception>
        public static WorkshopPreferences Parse(byte[] bytes)
        {
            var root = TranslationJson.Parse(bytes, 1); TranslationJson.Fields(root, "schemaVersion", "translationEnabled", "fontEnabled", "fontId");
            TranslationJson.Integer(root, "schemaVersion", 1, 1);
            if (root["translationEnabled"]!.Type != JTokenType.Boolean || root["fontEnabled"]!.Type != JTokenType.Boolean) throw new FormatException("WorkshopPreferenceBoolean");
            return new WorkshopPreferences((bool)root["translationEnabled"]!, (bool)root["fontEnabled"]!, TranslationJson.Text(root, "fontId"));
        }
        /// <summary>Serialize schema 1 and both independent player choices as UTF-8 with a trailing newline.</summary>
        /// <returns>Strict UTF-8 JSON bytes with schema 1 and the full current preferences.</returns>
        public byte[] Encode() => TranslationJson.Utf8.GetBytes(new JObject { ["schemaVersion"] = 1, ["translationEnabled"] = TranslationEnabled, ["fontEnabled"] = FontEnabled, ["fontId"] = FontId }.ToString(Formatting.None) + "\n");
    }

    /// <summary>Persistence boundary for loading intent and saving explicit user changes.</summary>
    public interface IWorkshopPreferenceStore
    {
        /// <summary>Load the complete saved preferences or return defaults for a missing file.</summary>
        /// <returns>Validated saved intent, or first-use defaults when the backing file is absent.</returns>
        WorkshopPreferences Load();
        /// <summary>Persist all settings together and report a rejected or incomplete write.</summary>
        /// <param name="preferences">Complete intent to persist in one transaction.</param>
        void Save(WorkshopPreferences preferences);
    }
    /// <summary>Owns the local preference path and detects changes made outside the current observation.</summary>
    public sealed class WorkshopPreferenceStore : IWorkshopPreferenceStore
    {
        /// <summary>Resolved local settings directory, independent of the install or extraction folder.</summary>
        public string DirectoryPath { get; }
        /// <summary>Stable preferences filename under the resolved local settings directory.</summary>
        public string FilePath => Path.Combine(DirectoryPath, "preferences.json");
        /// <summary>Last observed content digest, or null for an observed absent file.</summary>
        private string? observedSha;
        /// <summary>Expose the local observation for diagnostics and preservation checks.</summary>
        public string? ObservedSha256 => observedSha;
        /// <summary>Distinguish absence observed by Load from an uninitialized store.</summary>
        private bool observed;
        /// <summary>Resolve the supplied or per-user directory before any access.</summary>
        /// <param name="directory">An explicit local settings directory or null to resolve the current user's application-data location.</param>
        /// <exception cref="IOException">The resolved settings location is unavailable or not absolute.</exception>
        public WorkshopPreferenceStore(string? directory = null)
        {
            string local = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HF1TW");
            if (string.IsNullOrWhiteSpace(local) || !Path.IsPathRooted(local)) throw new IOException("WorkshopLocalApplicationDataUnavailable");
            DirectoryPath = Path.GetFullPath(local);
        }
        /// <summary>Reject reparse points in the file or its ancestors before writing.</summary>
        /// <exception cref="IOException">An existing preference path or ancestor is a reparse point.</exception>
        private void Safe()
        {
            for (string? path = FilePath; path != null; path = Path.GetDirectoryName(path))
                if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("WorkshopPreferenceReparsePoint:" + path);
        }
        /// <summary>Observe the file identity before parsing; an absent file has the defined first-run defaults.</summary>
        /// <returns>Parsed preferences or the embedded defaults for an observed missing file.</returns>
        /// <exception cref="IOException">Reading or verifying the path fails.</exception>
        /// <exception cref="FormatException">Existing preference bytes do not satisfy schema 1.</exception>
        public WorkshopPreferences Load()
        {
            Safe(); observed = true;
            if (!File.Exists(FilePath)) { observedSha = null; return new WorkshopPreferences(); }
            byte[] bytes = File.ReadAllBytes(FilePath); observedSha = Fingerprint.Bytes(bytes); return WorkshopPreferences.Parse(bytes);
        }
        /// <summary>Verify the previous observation, write and read back a temporary file, then commit and read back final bytes.</summary>
        /// <param name="preferences">All three player choices intended to replace the observed preference state.</param>
        /// <exception cref="InvalidOperationException">Load has not established an original state.</exception>
        /// <exception cref="IOException">A path is unsafe, the original changed, or write/readback failed.</exception>
        /// <remarks>The store rechecks the original after preparing a temporary file and preserves a cleanup fault separately from the initiating failure.</remarks>
        public void Save(WorkshopPreferences preferences)
        {
            Safe(); if (!observed) throw new InvalidOperationException("WorkshopPreferencesNotLoaded");
            string? current = File.Exists(FilePath) ? Fingerprint.File(FilePath) : null;
            if (current != observedSha) throw new IOException("WorkshopPreferencesChangedExternally");
            byte[] bytes = preferences.Encode(); WorkshopPreferences.Parse(bytes);
            Directory.CreateDirectory(DirectoryPath); Safe();
            string temp = Path.Combine(DirectoryPath, "preferences." + Guid.NewGuid().ToString("N") + ".tmp");
            Exception? first = null;
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { file.Write(bytes, 0, bytes.Length); file.Flush(true); }
                if (Fingerprint.File(temp) != Fingerprint.Bytes(bytes)) throw new IOException("WorkshopPreferenceTemporaryReadback");
                // Check again after preparing the temporary file and immediately before replacing the observed original.
                Safe(); current = File.Exists(FilePath) ? Fingerprint.File(FilePath) : null;
                if (current != observedSha) throw new IOException("WorkshopPreferencesChangedBeforeCommit");
                if (current == null) File.Move(temp, FilePath); else File.Replace(temp, FilePath, null);
                observedSha = Fingerprint.Bytes(bytes);
                if (Fingerprint.File(FilePath) != observedSha) throw new IOException("WorkshopPreferenceReadback");
            }
            catch (Exception error) { first = error; error.Data["HF1TW.SourcePath"] = FilePath; throw; }
            finally
            {
                if (File.Exists(temp)) try { File.Delete(temp); }
                    catch (Exception cleanup) { DebugSafeException.ReportLocal(cleanup, "Workshop.PreferenceTemporaryCleanup"); if (first == null) throw; }
            }
        }
    }
}
