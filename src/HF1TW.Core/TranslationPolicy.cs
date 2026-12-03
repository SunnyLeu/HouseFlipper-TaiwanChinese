using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace HF1TW.Core
{
    /// <summary>Captured raw host source and identities that must still match after the original query.</summary>
    public sealed class TranslationSource
    {
        /// <summary>Concrete I2 source that produced the successful result.</summary>
        public object Source { get; }
        /// <summary>Term object selected by the exact dictionary key.</summary>
        public object Term { get; }
        /// <summary>Observed language array; reference replacement invalidates this observation.</summary>
        public object LanguageArray { get; }
        /// <summary>Original Taiwan string prior to specialization or parameter formatting.</summary>
        public string Raw { get; }
        /// <summary>Retain live object identities and the unmodified Taiwan field for final validation.</summary>
        /// <param name="source">I2 language source that served the successful query.</param>
        /// <param name="term">Native term object selected by its exact key.</param>
        /// <param name="array">The term's observed language-array object.</param>
        /// <param name="raw">Original Taiwan value before specialization or formatting.</param>
        internal TranslationSource(object source, object term, object array, string raw)
        { Source = source; Term = term; LanguageArray = array; Raw = raw; }
        /// <summary>Require source, term, language storage and raw value to match the second observation.</summary>
        /// <param name="other">New source observation made before publication.</param>
        /// <returns>True if source, term, array and unmodified Taiwan text all still match.</returns>
        public bool Same(TranslationSource? other) => other != null && ReferenceEquals(Source, other.Source) && ReferenceEquals(Term, other.Term) && ReferenceEquals(LanguageArray, other.LanguageArray) && Raw == other.Raw;
    }
    /// <summary>Observe unformatted I2 fields without invoking another translation query or initializing game state.</summary>
    public static class TranslationSources
    {
        /// <summary>Field descriptors indexed by host type and field name for that type lifetime.</summary>
        /// <remarks>Values are read again on each observation; a cached descriptor never establishes source eligibility.</remarks>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Type, Dictionary<string, FieldInfo>> fields =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Type, Dictionary<string, FieldInfo>>();

        /// <summary>Resolve the actual host field and preserve type/name context for an incompatible host.</summary>
        /// <param name="value">Current host object whose field value must be observed.</param>
        /// <param name="name">Exact public or nonpublic instance-field name.</param>
        /// <returns>The current field value, including null when supplied by the host.</returns>
        /// <exception cref="MissingFieldException">The observed CLR type does not expose the required field.</exception>
        private static object? Field(object value, string name)
        {
            Type type = value.GetType();
            var cache = fields.GetOrCreateValue(type);
            lock (cache)
            {
                if (!cache.TryGetValue(name, out var field))
                {
                    field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (field == null) throw new MissingFieldException(type.FullName, name);
                    cache.Add(name, field);
                }
                return field.GetValue(value);
            }
        }

        /// <summary>Check the concrete source chosen by the original callback, preserving an exact rejection reason.</summary>
        /// <param name="source">Language source selected by the original query.</param>
        /// <param name="entry">Snapshot entry describing the required key and original digest.</param>
        /// <param name="rejected">Optional local callback for logical mismatch details.</param>
        /// <returns>Provenance for a matching text term, or null when the key or fields do not qualify.</returns>
        public static TranslationSource? Read(object source, TranslationEntry entry, Action<string>? rejected = null)
        {
            if (!(Field(source, "mDictionary") is IDictionary terms) || !terms.Contains(entry.Key))
            {
                rejected?.Invoke("Dictionary does not yet contain key=" + entry.Key);
                return null;
            }
            return ReadTerm(source, terms[entry.Key], entry, rejected);
        }

        /// <summary>Check term identity, usage and the unique Taiwan column before comparing its raw digest.</summary>
        /// <param name="source">Owning language source for the selected dictionary entry.</param>
        /// <param name="term">Current term object from that dictionary.</param>
        /// <param name="entry">Maintained key, original digest and replacement text.</param>
        /// <param name="rejected">Optional receiver of the failed condition and the observed source identity.</param>
        /// <returns>A qualified observation, or null when usage, language structure or original text differs.</returns>
        /// <remarks>Term, source and language array identities come from the same host observation. Non-target text is never compared; its column structure must still allow an unambiguous selection of the original Taiwan field.</remarks>
        private static TranslationSource? ReadTerm(object source, object? term, TranslationEntry entry, Action<string>? rejected)
        {
            TranslationSource? Reject(string reason)
            {
                rejected?.Invoke(reason + " key=" + entry.Key + " source=" + source.GetType().FullName +
                    "#" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(source));
                return null;
            }
            if (term == null) return Reject("Dictionary term is null");
            string? name = Field(term, "Term") as string;
            if (!string.Equals(name, entry.Key, StringComparison.Ordinal)) return Reject("Exact term mismatch actual=" + (name ?? "<null>"));
            object? termType = Field(term, "TermType");
            if (termType == null || Convert.ToInt32(termType, CultureInfo.InvariantCulture) != 0)
                return Reject("Expected text term type 0 actual=" + (termType ?? "<null>"));
            if (!(Field(term, "Languages") is string[] raw) || !(Field(source, "mLanguages") is IList languages))
                return Reject("Missing text or language array");
            if (raw.Length != languages.Count) return Reject("Language array length=" + languages.Count + " text array length=" + raw.Length);
            int taiwan = -1;
            for (int index = 0; index < languages.Count; ++index)
            {
                object? language = languages[index];
                if (language == null) return Reject("Language metadata is null at index=" + index);
                string? code = Field(language, "Code") as string;
                string? label = Field(language, "Name") as string;
                if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(label))
                    return Reject("Missing language metadata at index=" + index + " name=" + label + " code=" + code);
                // The native name-based lookup passes the selected index to the term reader.
                // Other locales can share a code without changing the unique Taiwan column.
                if (code != LanguageSnapshot.TaiwanCode && !string.Equals(label, LanguageSnapshot.TaiwanName, StringComparison.OrdinalIgnoreCase)) continue;
                if (taiwan >= 0 || code != LanguageSnapshot.TaiwanCode || label != LanguageSnapshot.TaiwanName)
                    return Reject("Ambiguous Taiwan column at index=" + index + " previous=" + taiwan + " name=" + label + " code=" + code);
                taiwan = index;
            }
            if (taiwan < 0) return Reject("No Taiwan column");
            string original = raw[taiwan];
            if (original == null || TranslationJson.Blank(original)) return Reject("Empty Taiwan text at index=" + taiwan);
            if (!entry.MatchesOriginal(original, out string digest))
                return Reject("Original Taiwan text digest expected=" + entry.OriginalSha256 + " actual=" + digest);
            return new TranslationSource(source, term, raw, original);
        }

        /// <summary>Find the first exact key in current source order. Never select a later source to bypass an ineligible term.</summary>
        /// <param name="sources">Current host sources in lookup order.</param>
        /// <param name="entry">Snapshot entry for the requested exact key.</param>
        /// <param name="rejected">Optional diagnostic receiver for absent or incompatible source data.</param>
        /// <returns>The observation from the first source containing the key, or null if that source is ineligible or no source contains it.</returns>
        public static TranslationSource? Resolve(IEnumerable sources, TranslationEntry entry, Action<string>? rejected = null)
        {
            foreach (object? source in sources)
            {
                if (source != null && Field(source, "mDictionary") is IDictionary terms && terms.Contains(entry.Key))
                    return ReadTerm(source, terms[entry.Key], entry, rejected);
            }
            rejected?.Invoke("No loaded source contains key=" + entry.Key);
            return null;
        }
    }
    /// <summary>Provenance collected during one original host invocation on one thread.</summary>
    public sealed class TranslationQueryFrame
    {
        /// <summary>Previous scope restored by the finalizer, including for failed nested calls.</summary>
        internal TranslationQueryFrame? Parent;
        /// <summary>Makes a second finalization of the same scope harmless.</summary>
        internal bool Ended;
        /// <summary>Exact original query argument, which can be absent on host fallback paths.</summary>
        public string? Key;
        /// <summary>Execution thread qualification and flags for ambiguous nested observations.</summary>
        public bool MainThread, Tainted, SourceReentered;
        /// <summary>Exactly one original source must have returned success.</summary>
        public int SuccessfulSources;
        /// <summary>Count nested specialization calls while collecting the PC decision.</summary>
        public int PlatformDepth;
        /// <summary>True only after the original specialization getter actually returned PC.</summary>
        public bool PcSpecializationObserved;
        /// <summary>Original language and epoch checked again after the query returns.</summary>
        public LanguageSnapshot? Before;
        /// <summary>Qualified source captured by the successful inner callback.</summary>
        public TranslationSource? Source;
    }
    /// <summary>Manages per-thread scopes, rejecting ambiguous reentry without disrupting the host.</summary>
    public static class TranslationQueryGuard
    {
        /// <summary>Innermost active query on this thread, or null outside callbacks.</summary>
        [ThreadStatic] private static TranslationQueryFrame? current;
        /// <summary>Expose the current scope to verified source and platform callbacks.</summary>
        public static TranslationQueryFrame? Current => current;
        /// <summary>Push one scope and invalidate both participants if the host re-enters.</summary>
        /// <param name="main">Whether the current callback runs on the verified Unity thread.</param>
        /// <param name="key">Native lookup key; it may be absent for an unqualified call.</param>
        /// <returns>A scope that must be passed to the corresponding finalizer.</returns>
        /// <remarks>Nested lookups taint both scopes so the inner lookup cannot authorize its caller.</remarks>
        public static TranslationQueryFrame Enter(bool main, string? key)
        {
            if (current != null) current.Tainted = true;
            var next = new TranslationQueryFrame { Parent = current, MainThread = main, Key = key, Tainted = current != null };
            current = next; return next;
        }
        /// <summary>Pop only the matching scope; report out-of-order finalizers instead of corrupting another query.</summary>
        /// <param name="frame">The exact frame received from the matching prefix; null or an already closed frame is harmless.</param>
        /// <exception cref="InvalidOperationException">The active thread-local frame is not the one being finalized.</exception>
        public static void Exit(TranslationQueryFrame? frame)
        {
            if (frame == null || frame.Ended) return;
            if (!ReferenceEquals(frame, current)) throw new InvalidOperationException("TranslationScopeMismatch");
            frame.Ended = true; current = frame.Parent;
        }
    }
    /// <summary>Final substitution decision after the original game query has returned.</summary>
    public static class TranslationPolicy
    {
        /// <summary>Return the original value unless the language, source, method ownership, format and atomic siblings qualify.</summary>
        /// <param name="snapshot">Verified complete translation snapshot selected for this process.</param>
        /// <param name="frame">Original query identity, language epoch and successful source observation.</param>
        /// <param name="after">Language observation at the end of the native call.</param>
        /// <param name="languageOverride">Explicit language selected by the caller, or null to follow the active locale.</param>
        /// <param name="originalSucceeded">True only when the native query ran and reported success.</param>
        /// <param name="output">Text returned by the native query before this callback.</param>
        /// <param name="ownersSafe">Result of the protected query ownership observation.</param>
        /// <param name="rtl">Host right-to-left state, which this projection does not support.</param>
        /// <param name="resolve">Reads current source provenance for the entry and any atomic siblings.</param>
        /// <param name="status">Receives the substitution, isolation or official-fallback decision.</param>
        /// <returns>The prepared translation for a fully eligible query; otherwise the original output, including null.</returns>
        /// <remarks>This decision does not invoke the original query or the parameter provider again. Group validation observes each sibling in current source order.</remarks>
        public static string? Replace(TranslationSnapshot snapshot, TranslationQueryFrame frame, LanguageSnapshot after,
            string? languageOverride, bool originalSucceeded, string? output, bool ownersSafe, bool rtl,
            Func<string, TranslationSource?> resolve, out string status)
        {
            status = "OfficialFallback";
            if (!frame.MainThread || frame.Tainted || frame.SourceReentered || frame.Before == null || !frame.Before.Same(after) ||
                languageOverride != null && languageOverride != LanguageSnapshot.TaiwanName || !originalSucceeded || !ownersSafe || rtl ||
                frame.Key == null || !snapshot.Entries.TryGetValue(frame.Key, out var entry)) return output;
            if (frame.SuccessfulSources != 1 || frame.Source == null) { status = "SourceIsolated"; return output; }
            // This equality is only a final guard. Source identity, raw field and the
            // verified no-op CIL branches independently establish equivalence.
            if (!frame.Source.Same(resolve(entry.Key)) || !entry.MatchesOriginal(frame.Source.Raw, out _))
            { status = "SourceIsolated"; return output; }
            if (!TranslationFormat.TryPrepare(frame.Source.Raw, entry.Text, out var observed, out var replacement, out _) ||
                TranslationFormat.HasPlatform(frame.Source.Raw) && !frame.PcSpecializationObserved)
            { status = "KeyUnsupported"; return output; }
            if (output != observed) { status = "SourceIsolated"; return output; }
            // The selected key was just revalidated. Only its siblings need independent observations.
            if (entry.GroupId != null)
            {
                foreach (string key in snapshot.Groups[entry.GroupId])
                {
                    if (key == entry.Key) continue;
                    var member = snapshot.Entries[key];
                    var source = resolve(key);
                    if (source == null || !member.MatchesOriginal(source.Raw, out _) || !TranslationFormat.Supported(source.Raw, member.Text))
                    { status = "GroupIsolated"; return output; }
                }
            }
            status = "Applied"; return replacement;
        }
    }
}
