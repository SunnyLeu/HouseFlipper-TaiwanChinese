using System;
using System.Runtime.CompilerServices;

namespace HF1TW.Plugin
{
    // No Unity stand-ins: this same cache decides publication, reuse and invalidation in production.
    /// <summary>Coordinates weakly held native-to-private GUI style mappings and synchronizes changed snapshots on demand.</summary>
    /// <typeparam name="TStyle">Reference type representing a native GUI style or its private copy.</typeparam>
    /// <typeparam name="TSnapshot">Comparable value capturing source state relevant to private synchronization.</typeparam>
    internal sealed class ImguiStyleCache<TStyle, TSnapshot> : IDisposable where TStyle : class where TSnapshot : struct, IEquatable<TSnapshot>
    {
        /// <summary>Associates an externally retained private style with the original needed on language cutaway.</summary>
        private sealed class Source
        {
            /// <summary>Borrowed native style that must remain reachable while a private copy is externally held.</summary>
            internal readonly TStyle Style;
            /// <summary>Pairs a private copy with its original style for language cutaway.</summary>
            /// <param name="style">Style being checked for an existing source-to-private association.</param>
            internal Source(TStyle style) { Style = style; }
        }
        /// <summary>Tracks a cached private copy, its last source snapshot and incomplete or reentrant synchronization.</summary>
        private sealed class Entry
        {
            /// <summary>Owned style object reused instead of allocating a native style each frame.</summary>
            internal TStyle? Style;
            /// <summary>Last observed source state successfully applied to the private copy.</summary>
            internal TSnapshot Snapshot;
            /// <summary>Prevents publication of a partially synchronized or reentrantly requested style.</summary>
            internal bool Ready, Resolving;
        }
        // An externally retained private style keeps its original available for language cutaway.
        // Both keys are weak: an unreachable source/private cycle is not a global resource root.
        /// <summary>Weak mappings let a retained private style locate its original for language cutaway without rooting the entire cache.</summary>
        private static readonly ConditionalWeakTable<TStyle, Source> owned = new ConditionalWeakTable<TStyle, Source>();
        /// <summary>Caches private copies by weak source identity without prolonging the lifetime of a native style.</summary>
        private ConditionalWeakTable<TStyle, Entry> entries = new ConditionalWeakTable<TStyle, Entry>();
        /// <summary>Checks current language, intent and feature eligibility before substituting a private style.</summary>
        private readonly Func<bool> active;
        /// <summary>Determines whether a source or private wrapper still has a usable native handle.</summary>
        private readonly Func<TStyle, bool> alive;
        /// <summary>Obtains the exact source state used for invalidation and synchronization.</summary>
        private readonly Func<TStyle, TSnapshot> capture;
        /// <summary>Creates an isolated native copy from a verified source style.</summary>
        private readonly Func<TStyle, TStyle> create;
        /// <summary>Applies an observed source snapshot to an existing private copy.</summary>
        private readonly Action<TStyle, TSnapshot> synchronize;
        /// <summary>Prevents substitution after returning ownership of the style cache.</summary>
        private bool disposed;
        /// <summary>Number of private style allocations performed.</summary>
        internal long Created { get; private set; }
        /// <summary>Number of updates applied to existing private copies.</summary>
        internal long Synchronized { get; private set; }
        /// <summary>Number of requests served by an unchanged private copy.</summary>
        internal long Reused { get; private set; }
        /// <summary>Number of recursive requests kept on the original style.</summary>
        internal long Reentered { get; private set; }
        /// <summary>Uses the supplied native-style snapshot and synchronization operations to cache private copies by source identity.</summary>
        /// <param name="active">Reports whether substitution is currently eligible.</param>
        /// <param name="alive">Checks whether the style still has a valid native object.</param>
        /// <param name="capture">Captures all source properties used to decide whether the private copy is stale.</param>
        /// <param name="create">Creates a private style with the supplied source's native layout and appearance.</param>
        /// <param name="synchronize">Applies a changed snapshot to the existing private style.</param>
        internal ImguiStyleCache(Func<bool> active, Func<TStyle, bool> alive, Func<TStyle, TSnapshot> capture,
            Func<TStyle, TStyle> create, Action<TStyle, TSnapshot> synchronize)
        { this.active = active; this.alive = alive; this.capture = capture; this.create = create; this.synchronize = synchronize; }
        /// <summary>Updates the diagnostic counter without overflowing an already-saturated statistic.</summary>
        /// <param name="value">Previous nonnegative diagnostic count.</param>
        /// <returns>The next counter value capped at the largest representable value.</returns>
        private static long Increment(long value) => value == long.MaxValue ? value : value + 1;
        /// <summary>Returns the borrowed source when presented with a private copy, preserving fallback to native style.</summary>
        /// <param name="style">Style being checked for an existing source-to-private association.</param>
        /// <returns>Borrowed original of the private style, or the supplied style (including null).</returns>
        internal static TStyle? Original(TStyle? style) => style != null && owned.TryGetValue(style, out var source) ? source.Style : style;
        /// <summary>Reuses a prior private style when its source snapshot is current or synchronizes the owned copy after source changes.</summary>
        /// <param name="incoming">Style supplied to the native drawing or measuring call.</param>
        /// <returns>Reusable private style for an eligible source, otherwise its original or null.</returns>
        /// <remarks>A reentrant request uses the original style. A fresh snapshot after synchronization prevents publication across a language cutaway or a concurrent source change.</remarks>
        /// <exception cref="System.InvalidOperationException">The native creation callback returned the original style or an unusable private copy.</exception>
        internal TStyle? Resolve(TStyle? incoming)
        {
            var source = Original(incoming);
            if (source == null || disposed || !active() || !alive(source)) return source;
            var entry = entries.GetValue(source, _ => new Entry());
            // Never publish a partially synchronized style during a setter/capture callback.
            if (entry.Resolving) { Reentered = Increment(Reentered); return source; }
            entry.Resolving = true;
            try
            {
                var snapshot = capture(source);
                if (disposed || !active() || !alive(source)) return source;
                if (entry.Style == null || !alive(entry.Style))
                {
                    entry.Ready = false;
                    var style = create(source);
                    if (ReferenceEquals(style, source) || !alive(style)) throw new InvalidOperationException("ImguiPrivateStyleIdentity");
                    owned.Add(style, new Source(source)); entry.Style = style; Created = Increment(Created);
                }
                if (disposed || !active() || !alive(source) || !alive(entry.Style)) return source;
                if (!entry.Ready || !entry.Snapshot.Equals(snapshot))
                {
                    entry.Ready = false;
                    synchronize(entry.Style, snapshot); Synchronized = Increment(Synchronized);
                    // A newer source mutation or a language cutaway during synchronization wins.
                    if (disposed || !active() || !alive(source) || !alive(entry.Style) || !snapshot.Equals(capture(source))) return source;
                    entry.Snapshot = snapshot; entry.Ready = true;
                }
                else Reused = Increment(Reused);
                return entry.Style;
            }
            finally { entry.Resolving = false; }
        }
        /// <summary>Drops managed cache ownership without explicitly destroying native GUIStyle objects owned by Unity.</summary>
        public void Dispose()
        {
            disposed = true;
            entries = new ConditionalWeakTable<TStyle, Entry>();
            // GUIStyle owns its native pointer and finalizer. No manual Destroy/Dispose/GC.Collect.
        }
    }
}
