using System;
using System.Collections.Generic;
using System.Linq;

namespace HF1TW.Plugin
{
    /// <summary>Weight classes supported by the installed-font source resolver.</summary>
    internal enum TaiwanFontWeight
    {
        /// <summary>Use the actual light face when available, with the supported local fallback.</summary>
        Light,
        /// <summary>Use the base regular face of the selected family.</summary>
        Regular,
        /// <summary>Use the actual bold face when available, with the supported local fallback.</summary>
        Bold
    }
    /// <summary>Defines scalar selection, recognized markup, baseline glyph demand and resource sizing for the font coordinator.</summary>
    internal static class FontTextPolicy
    {
        /// <summary>Private atlas size, point size, padding and maximum native glyphs packed per operation.</summary>
        internal const int AtlasSize = 2048, PointSize = 48, Padding = 6, GlyphBatch = 32;
        /// <summary>Separate storage budgets for installed source bytes and private atlas resources.</summary>
        internal const long FontByteBudget = 128L * 1024 * 1024, AtlasByteBudget = 256L * 1024 * 1024;
        /// <summary>Requires both the native Traditional Chinese name and its precise locale code.</summary>
        /// <param name="name">Exact active language name reported by the game.</param>
        /// <param name="code">Locale code paired with the observed display name.</param>
        /// <returns>True only for the exact Traditional Chinese name and Taiwan locale pair.</returns>
        internal static bool Taiwan(string? name, string? code) => name == "Chinese Traditional" && code == "zh-TW";
        /// <summary>Maps the actual native weight/style combination to a supported requested face.</summary>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <param name="bold">Whether the label explicitly requests bold styling.</param>
        /// <returns>Regular, Light or Bold as selected by the native weight and bold flag.</returns>
        internal static TaiwanFontWeight Weight(int weight, bool bold) => bold || weight >= 600 ? TaiwanFontWeight.Bold : weight <= 300 ? TaiwanFontWeight.Light : TaiwanFontWeight.Regular;
        /// <summary>Recognizes a legal Unicode scalar and excludes surrogate code points.</summary>
        /// <param name="cp">Unicode scalar being considered for preparation or native fallback.</param>
        /// <returns>True for a valid Unicode scalar, excluding surrogate halves.</returns>
        internal static bool Scalar(uint cp) => cp <= 0x10ffff && !(cp >= 0xd800 && cp <= 0xdfff);
        /// <summary>Identifies private-use ranges that must retain their native icon handling.</summary>
        /// <param name="cp">Unicode scalar being considered for preparation or native fallback.</param>
        /// <returns>True for code points in the private-use ranges reserved for native icons.</returns>
        internal static bool Icon(uint cp) => cp >= 0xe000 && cp <= 0xf8ff || cp >= 0xf0000 && cp <= 0xffffd || cp >= 0x100000 && cp <= 0x10fffd;
        /// <summary>Selects eligible code points for glyph preparation without replacing control codes.</summary>
        /// <param name="cp">Unicode scalar being considered for preparation or native fallback.</param>
        /// <returns>True when the scalar is eligible for textual glyph demand under the filtering rules.</returns>
        internal static bool Visible(uint cp) => Scalar(cp) && cp >= 32 && cp != 127 && !(cp >= 0x200b && cp <= 0x200f) && !(cp >= 0x202a && cp <= 0x202e) && !(cp >= 0x2060 && cp <= 0x206f) && !(cp >= 0xfe00 && cp <= 0xfe0f) && !(cp >= 0xe0100 && cp <= 0xe01ef) && cp != 0xfeff;
        // This is a glyph demand iterator. Its caller must neither retain nor log the string.
        /// <summary>Walks Unicode text and skips recognized markup, sprite syntax and invalid surrogate sequences.</summary>
        /// <param name="text">Text to inspect without rewriting the caller's input.</param>
        /// <param name="richText">Whether recognized TMP markup should be excluded when collecting scalars.</param>
        /// <returns>Decoded scalars in text order after applying the requested markup policy.</returns>
        internal static IEnumerable<uint> Scalars(string? text, bool richText = false)
        {
            if (text == null) yield break;
            bool literal = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (richText && text[i] == '<')
                {
                    int end = text.IndexOf('>', i + 1);
                    if (end >= 0 && end - i <= 512)
                    {
                        string tag = text.Substring(i + 1, end - i - 1);
                        if (tag == "noparse") { literal = true; i = end; continue; }
                        if (tag == "/noparse") { literal = false; i = end; continue; }
                        int split = tag.IndexOfAny(new[] { '=', ' ' });
                        string key = (split < 0 ? tag : tag.Substring(0, split)).TrimStart('/').ToLowerInvariant();
                        if (!literal && (key == "sprite" || key == "font" || key == "material" || key == "b" || key == "i" || key == "u" || key == "s" || key == "color" || key == "size" || key == "align" || key == "br" || key == "link" || key == "style" || key == "voffset" || key == "space" || key == "cspace" || key == "mspace" || key == "indent" || key == "line-indent" || key == "line-height" || key == "mark" || key == "sub" || key == "sup" || key == "uppercase" || key == "lowercase" || key == "smallcaps" || key == "width" || key == "pos" || key == "margin" || key == "nobr" || key.StartsWith("#", StringComparison.Ordinal))) { i = end; continue; }
                    }
                }
                uint cp = text[i];
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) cp = (uint)char.ConvertToUtf32(text[i], text[++i]);
                else if (char.IsSurrogate(text[i])) continue;
                if (Visible(cp)) yield return cp;
            }
        }
        /// <summary>Returns the baseline set of Latin, Bopomofo and tone scalars used to establish basic font readiness.</summary>
        /// <returns>Fresh array of baseline scalar values used for private glyph preparation.</returns>
        internal static uint[] Foundation() => Enumerable.Range(32, 95).Concat(Enumerable.Range(0x3105, 0x312f - 0x3105 + 1)).Concat(Enumerable.Range(0x31a0, 32)).Concat(new[] { 0x2c9, 0x2ca, 0x2c7, 0x2cb, 0x2d9 }).Select(x => (uint)x).Distinct().OrderBy(x => x).ToArray();
    }

    // Reference fields are leased independently. Re-read after every callback-capable setter.
    /// <summary>Records one native field's original reference and restores it only while the published value remains owned.</summary>
    /// <typeparam name="T">Reference type stored in the native field and compared by object identity.</typeparam>
    internal sealed class FontFieldLease<T> where T : class
    {
        /// <summary>Reference present before this lease attempted publication.</summary>
        internal T? Original { get; private set; }
        /// <summary>Value successfully written and read back as belonging to this lease.</summary>
        internal T? Owned { get; private set; }
        /// <summary>Records that publication succeeded and restoration must respect subsequent native writes.</summary>
        internal bool Assigned { get; private set; }
        /// <summary>Captures a native reference before publishing an owned replacement.</summary>
        /// <param name="original">Native reference observed before acquiring this field.</param>
        internal FontFieldLease(T? original) { Original = original; }
        /// <summary>Writes only when the field still contains the expected original or previously owned reference and verifies readback.</summary>
        /// <param name="value">Reference to publish while this lease owns the field.</param>
        /// <param name="read">Reads the current native field, including changes made synchronously by another writer.</param>
        /// <param name="write">Writes one owned or restored field reference.</param>
        /// <returns>True if the owned reference was published and survived immediate readback.</returns>
        internal bool Publish(T value, Func<T?> read, Action<T?> write)
        {
            if (Assigned && !ReferenceEquals(read(), Owned)) return false;
            if (!Assigned && !ReferenceEquals(read(), Original)) return false;
            write(value);
            if (!ReferenceEquals(read(), value)) return false;
            Owned = value; Assigned = true; return true;
        }
        /// <summary>Records a validated inherited private reference without calling a native setter on the clone.</summary>
        internal void Adopt(T value) { Owned = value; Assigned = true; }
        /// <summary>Restores only a still-owned field and checks that the native reference survives synchronous setter callbacks.</summary>
        /// <param name="read">Reads the current native field, including changes made synchronously by another writer.</param>
        /// <param name="write">Writes one owned or restored field reference.</param>
        /// <param name="alive">Tests whether the original reference still has a valid native object.</param>
        /// <returns>True if the lease can stop retaining the field after checking its current state.</returns>
        /// <remarks>If a different writer already replaced the owned value, relinquish ownership without a write. A destroyed original or failed readback keeps the lease pending.</remarks>
        internal bool Release(Func<T?> read, Action<T?> write, Func<T, bool> alive)
        {
            if (!Assigned) return true;
            if (!ReferenceEquals(read(), Owned)) { Assigned = false; return true; }
            if (Original != null && !alive(Original)) return false;
            write(Original);
            if (!ReferenceEquals(read(), Original)) return false;
            Assigned = false; return true;
        }
    }
    /// <summary>Deduplicates pending work and budgets processing across Unity updates.</summary>
    /// <typeparam name="T">Queue element used as the deduplication key while work is pending.</typeparam>
    internal sealed class FontWorkQueue<T> where T : notnull
    {
        /// <summary>Pending work in native observation order.</summary>
        private readonly Queue<T> queue = new Queue<T>();
        /// <summary>Identity set preventing duplicate pending entries.</summary>
        private readonly HashSet<T> enqueued = new HashSet<T>();
        /// <summary>Number of items still waiting in the bounded work queue.</summary>
        internal int Count => queue.Count;
        /// <summary>Registers a new element for bounded incremental processing.</summary>
        /// <param name="value">Item to enqueue once until the worker dequeues it.</param>
        internal void Add(T value) { if (enqueued.Add(value)) queue.Enqueue(value); }
        /// <summary>Processes a bounded portion of the registered work while allowing the collection to change.</summary>
        /// <param name="budget">Maximum number of queued items to process in this pass.</param>
        /// <param name="visit">Callback that processes one dequeued item.</param>
        internal void Run(int budget, Action<T> visit)
        {
            int count = Math.Min(Math.Max(0, budget), queue.Count);
            while (count-- > 0) { T value = queue.Dequeue(); enqueued.Remove(value); visit(value); }
        }
    }
    /// <summary>Thread-local coordinator frame for a single native writer and its parent, epoch and outcome.</summary>
    internal sealed class FontNativeFrame
    {
        /// <summary>Enclosing native writer whose publication may depend on the nested result.</summary>
        internal readonly FontNativeFrame? Parent;
        /// <summary>Language and source generation at writer entry.</summary>
        internal readonly long Epoch;
        /// <summary>Marks tainted frames and prevents duplicate/out-of-order completion from publishing a lease.</summary>
        internal bool Failed, Exited;
        /// <summary>Captures native writer context and the current epoch so stale nested results cannot be published.</summary>
        /// <param name="parent">Enclosing native writer, or null for the outermost call.</param>
        /// <param name="epoch">Language or source generation at the observation boundary.</param>
        internal FontNativeFrame(FontNativeFrame? parent, long epoch) { Parent = parent; Epoch = epoch; }
    }
    /// <summary>Thread-local coordinator frame for a single native writer and its parent, epoch and outcome.</summary>
    internal sealed class FontNativeFrames
    {
        /// <summary>Topmost writer frame; unrelated external setters cannot assume its native ownership.</summary>
        private FontNativeFrame? current;
        /// <summary>Number of active writer frames pending finalization.</summary>
        internal int Depth { get; private set; }
        /// <summary>Pushes a native operation frame and records the active language generation.</summary>
        /// <param name="epoch">Language or source generation at the observation boundary.</param>
        /// <returns>Frame that the corresponding finalizer must pass to Exit.</returns>
        internal FontNativeFrame Enter(long epoch) { current = new FontNativeFrame(current, epoch); Depth++; return current; }
        /// <summary>Pops the expected native frame and determines whether its results can still be applied.</summary>
        /// <param name="frame">Native writer frame previously returned on entry.</param>
        /// <param name="epoch">Language or source generation at the observation boundary.</param>
        /// <param name="succeeded">Whether the native writer completed without an original exception.</param>
        /// <returns>True only when the completed frame can still publish against its generation.</returns>
        /// <remarks>Generation changes and a failed nested writer disqualify publication; the caller still preserves the native outcome.</remarks>
        internal bool Exit(FontNativeFrame frame, long epoch, bool succeeded)
        {
            if (frame.Exited || !ReferenceEquals(current, frame)) { Cancel(); return false; }
            frame.Exited = true;
            if (!succeeded || epoch != frame.Epoch) for (var item = frame; item != null; item = item.Parent) item.Failed = true;
            current = frame.Parent; Depth--;
            return current == null && !frame.Failed && epoch == frame.Epoch;
        }
        /// <summary>Clears unfinished native writer frames during restoration or teardown.</summary>
        internal void Cancel() { for (var item = current; item != null; item = item.Parent) item.Failed = true; current = null; Depth = 0; }
    }
}
