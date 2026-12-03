using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;

namespace HF1TW.Plugin
{
    /// <summary>Distinguishes pending geometry and native ownership from a confirmed or invalid owned mesh.</summary>
    internal enum PreviewMeshState
    {
        /// <summary>Visible non-sprite characters and material references were verified on the CPU.</summary>
        Complete,
        /// <summary>There is no visible text requiring private glyph geometry.</summary>
        NoVisibleText,
        /// <summary>The active renderer has not produced a character mesh yet.</summary>
        PendingNativeMesh,
        /// <summary>The target is currently outside active rendering.</summary>
        NotRendering,
        /// <summary>The current renderer uses a native or externally owned reference.</summary>
        NativeOrForeign,
        /// <summary>Rendered character or material references could not pass the owned mesh readback.</summary>
        InvalidMesh
    }
    /// <summary>Publishes reversible private font/material leases on TMP labels and observes actual native glyph lookup.</summary>
    internal sealed class TmpFontAdapter
    {
        /// <summary>Checks whether a live label remains paired with its leased private reference.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <returns>True when the label's current font is the private reference recorded in its lease.</returns>
        internal bool Owns(TMP_Text label) => label != null && leases.TryGetValue(label, out var lease) && !lease.Restoring && !lease.PendingFailureRestore && ReferenceEquals(label.font, lease.Owned);
        /// <summary>Reconstructs native references in cloned text components before independent leases are established.</summary>
        /// <param name="source">Native TMP source whose pre-substitution fields may be required by a clone.</param>
        /// <param name="clone">Cloned TMP label that must inherit native fields independently of any player lease.</param>
        internal static void CopyNativeFont(TMP_Text source, TMP_Text clone)
        {
            if (!leases.TryGetValue(source, out var lease) || !ReferenceEquals(source.font, lease.Owned) ||
                !ReferenceEquals(source.fontSharedMaterial, lease.OwnedMaterial) || !ReferenceEquals(clone.font, lease.Owned) ||
                !ReferenceEquals(clone.fontSharedMaterial, lease.OwnedMaterial)) return;
            if (lease.Original == null || lease.OriginalMaterial == null) throw new InvalidOperationException("WorkshopCloneOriginalFontUnavailable");
            RestoreCopiedFields(clone, lease.Assets, lease.Original, lease.OriginalMaterial);
        }
        /// <summary>Tracks the original, published and subsequently observed state of a single native TMP label.</summary>
        private sealed class Lease
        {
            /// <summary>Target whose native fields and generated mesh must be checked before releasing assets.</summary>
            internal readonly TMP_Text Label;
            /// <summary>Private source that produced the inherited or directly leased reference.</summary>
            internal readonly TaiwanFontAssets Assets;
            /// <summary>Native and privately owned fonts paired at the time of publication.</summary>
            internal readonly TMP_FontAsset Original, Owned;
            /// <summary>Borrowed preset to restore only if the current material still belongs to this lease.</summary>
            internal readonly Material OriginalMaterial;
            /// <summary>Exact material on the private root when this lease published it.</summary>
            internal readonly Material OwnedMaterial;
            /// <summary>Rendering path used for mesh accounting and rollback diagnostics.</summary>
            internal readonly FontTechnology Technology;
            /// <summary>Additional technologies that observed the same target; each receives the matching restoration count.</summary>
            internal readonly HashSet<FontTechnology> Origins = new HashSet<FontTechnology>();
            /// <summary>Original 3D renderer instance, checked again before restoring shadow settings.</summary>
            internal readonly Renderer? Renderer;
            /// <summary>Native receive-shadows setting saved before private publication.</summary>
            internal readonly bool OriginalReceiveShadows;
            /// <summary>Borrowed renderer casting mode prior to native font setter effects.</summary>
            internal readonly UnityEngine.Rendering.ShadowCastingMode OriginalShadowCasting;
            /// <summary>Observed post-publication setting used to avoid overwriting a subsequent external change.</summary>
            internal bool AppliedReceiveShadows;
            /// <summary>Observed published casting mode paired with the original renderer.</summary>
            internal UnityEngine.Rendering.ShadowCastingMode AppliedShadowCasting;
            /// <summary>Native cached field values preserved for exact restoration or for cloning an inherited source.</summary>
            internal readonly Dictionary<FieldInfo, object?> Cache = new Dictionary<FieldInfo, object?>();
            /// <summary>Post-publication cache used to distinguish still-owned values from newer writes.</summary>
            internal readonly Dictionary<FieldInfo, object?> OwnedCache = new Dictionary<FieldInfo, object?>();
            /// <summary>Marks a lease undergoing native restoration before it can be rebound.</summary>
            internal bool Restoring;
            /// <summary>Defers callback-capable restoration until the native parser unwinds.</summary>
            internal bool PendingFailureRestore;
            /// <summary>Tracks hint classification and whether an owned hint mesh has already been observed.</summary>
            internal bool Hint, HintMeshObserved;
            /// <summary>Optional single-line layout scope owned only by the Iansui 3D laptop time field.</summary>
            internal LaptopClockLayout? Clock;
            /// <summary>Scalars intentionally left to native glyph lookup for this target.</summary>
            internal readonly HashSet<uint> NativeCharacters = new HashSet<uint>();
            /// <summary>Snapshots the original label, font, material and dependent renderer/cache state for a reversible replacement.</summary>
            /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
            /// <param name="original">Original native TMP font before this label acquired its lease.</param>
            /// <param name="material">Material whose identity, shader recipe or atlas binding is being inspected.</param>
            /// <param name="owned">Private TMP font expected on the leased label.</param>
            /// <param name="assets">Verified private font assets used to identify the label's owned references.</param>
            internal Lease(TMP_Text label, TMP_FontAsset original, Material material, TMP_FontAsset owned, TaiwanFontAssets assets)
            {
                Label = label; Assets = assets; Original = original; OriginalMaterial = material; Owned = owned; OwnedMaterial = owned.material;
                Technology = label is TextMeshPro ? FontTechnology.Tmp3D : FontTechnology.TmpUgui;
                foreach (var field in cacheFields) Cache.Add(field, field.GetValue(label));
                if (label is TextMeshPro) { Renderer = label.GetComponent<Renderer>(); if (Renderer != null) { OriginalReceiveShadows = Renderer.receiveShadows; OriginalShadowCasting = Renderer.shadowCastingMode; } }
            }
        }
        /// <summary>Track exact component references; destroyed targets and newly allocated native IDs never share a lease.</summary>
        private static readonly Dictionary<TMP_Text, Lease> leases = new Dictionary<TMP_Text, Lease>(ReferenceComparer<TMP_Text>.Instance);
        /// <summary>Marks labels claimed by another font writer without retaining destroyed labels.</summary>
        private static readonly ConditionalWeakTable<TMP_Text, object> foreign = new ConditionalWeakTable<TMP_Text, object>();
        /// <summary>Weak set of labels whose fixed display policy takes precedence over player font selection.</summary>
        private static readonly ConditionalWeakTable<TMP_Text, object> fixedFonts = new ConditionalWeakTable<TMP_Text, object>();
        /// <summary>Checks whether the target has a dedicated font and must be excluded from general player font routing.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <returns>True when this label is reserved for its separately managed font policy.</returns>
        internal static bool Fixed(TMP_Text label) => fixedFonts.TryGetValue(label, out _);
        /// <summary>Marks an attribution label whose font should remain independent of the player's font switch.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        internal static void MarkFixed(TMP_Text label) { fixedFonts.GetValue(label, _ => new object()); }
        /// <summary>Restores any active player lease and removes this label from subsequent player-font publication.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <exception cref="System.InvalidOperationException">An existing player lease cannot be restored before reserving the label.</exception>
        internal void ExcludeFromPlayerFont(TMP_Text label)
        {
            if (leases.TryGetValue(label, out var lease) && !Restore(lease, true)) throw new InvalidOperationException("FixedFontOriginalRestorePending");
            MarkFixed(label);
        }
        /// <summary>Leases whose labels or child meshes still reference retained private resources.</summary>
        private static readonly Dictionary<TMP_Text, Lease> deferred = new Dictionary<TMP_Text, Lease>(ReferenceComparer<TMP_Text>.Instance);
        /// <summary>Bounds the number of active and deferred leases inspected per update.</summary>
        private static readonly FontWorkQueue<Lease> checks = new FontWorkQueue<Lease>(), deferredChecks = new FontWorkQueue<Lease>();
        /// <summary>Main-thread language, mutation and selected-source state used by the adapter.</summary>
        private readonly TaiwanFontRuntime runtime;
        /// <summary>Current source for new leases; previously published leases keep their original asset identity.</summary>
        private TaiwanFontAssets assets;
        /// <summary>Local sink for original target errors and separately counted rejections.</summary>
        private readonly FontDiagnostics diagnostics;
        /// <summary>Native pairs quarantined after local failures until a verified replacement or explicit retry, without preventing garbage collection.</summary>
        private ConditionalWeakTable<TMP_Text, Rejection> rejected = new ConditionalWeakTable<TMP_Text, Rejection>();
        /// <summary>Preserves the failing native pair and one completed setter observation pending its outer writer.</summary>
        private sealed class Rejection
        {
            /// <summary>Native font whose preparation or readback failed.</summary>
            internal readonly TMP_FontAsset Font;
            /// <summary>Original shared material paired with the failed font.</summary>
            internal readonly Material Material;
            /// <summary>Provider generation at the failure.</summary>
            internal readonly long Generation;
            /// <summary>Original reason retained while repeated observations are suppressed.</summary>
            internal readonly string Reason;
            /// <summary>Font read back after an executed native setter.</summary>
            internal TMP_FontAsset? NextFont;
            /// <summary>Material observed in the same native readback.</summary>
            internal Material? NextMaterial;

            /// <summary>Captures the original pair even if the label currently holds an owned lease.</summary>
            internal Rejection(TMP_FontAsset font, Material material, long generation, string reason)
            { Font = font; Material = material; Generation = generation; Reason = reason; }
        }
        /// <summary>Records the exact input and pre-write references of a verified setter on a rejected label.</summary>
        internal sealed class RejectedWrite
        {
            /// <summary>Pre-write font, after any earlier lease has retired.</summary>
            internal readonly TMP_FontAsset BeforeFont;
            /// <summary>Pre-write shared material on the same target.</summary>
            internal readonly Material BeforeMaterial;
            /// <summary>Reference requested by the setter, or its first material slot.</summary>
            internal readonly object? Expected;
            /// <summary>Identity of the specific rejection observed at entry.</summary>
            internal readonly object Rejection;

            /// <summary>Observes the pair after any required retirement of an old lease.</summary>
            internal RejectedWrite(TMP_Text label, object? input, object rejection)
            {
                BeforeFont = label.font; BeforeMaterial = label.fontSharedMaterial; Rejection = rejection;
                Expected = input is Material[] sequence ? sequence.FirstOrDefault() : input;
            }
        }
        /// <summary>Suppress repeated diagnostics only while this target retains the same unprovable inherited pair.</summary>
        private ConditionalWeakTable<TMP_Text, Tuple<TMP_FontAsset, Material, string>> unresolved = new ConditionalWeakTable<TMP_Text, Tuple<TMP_FontAsset, Material, string>>();
        /// <summary>Returns the currently loaded leased labels for same-page font refresh.</summary>
        internal Component[] Targets => leases.Values.Where(lease => lease.Label != null && runtime.Loaded(lease.Label)).Select(lease => (Component)lease.Label).ToArray();
        /// <summary>Allows explicitly retried player requests to reconsider targets previously rejected by this adapter.</summary>
        internal void RetryRejectedTargets()
        {
            rejected = new ConditionalWeakTable<TMP_Text, Rejection>();
            unresolved = new ConditionalWeakTable<TMP_Text, Tuple<TMP_FontAsset, Material, string>>();
        }
        /// <summary>Quarantines one failed TMP label and restores immediately or after native parsing unwinds.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <param name="defer">Whether the current target must await a later restoration or retry.</param>
        /// <param name="reason">Original local failure used to distinguish this pair's refusal.</param>
        internal void RejectTarget(TMP_Text label, bool defer, string reason)
        {
            if (label == null) return;
            leases.TryGetValue(label, out var lease);
            rejected.Remove(label);
            rejected.Add(label, new Rejection(lease?.Original ?? label.font, lease?.OriginalMaterial ?? label.fontSharedMaterial,
                lease?.Assets.Generation ?? assets.Generation, reason));
            if (lease == null) return;
            if (defer) { lease.PendingFailureRestore = true; checks.Add(lease); }
            else Restore(lease, true);
        }
        /// <summary>Starts new proof only for a rejected label on a verified native writer.</summary>
        internal RejectedWrite? CaptureRejectedWrite(TMP_Text label, object? input)
        {
            if (leases.ContainsKey(label) || !rejected.TryGetValue(label, out var failure)) return null;
            failure.NextFont = null; failure.NextMaterial = null;
            return new RejectedWrite(label, input, failure);
        }
        /// <summary>Qualifies the result of an executed setter against its input, previous state and rejected pair.</summary>
        internal void ObserveRejectedWrite(TMP_Text label, RejectedWrite? write)
        {
            if (write == null || label == null || !rejected.TryGetValue(label, out var failure) || !ReferenceEquals(write.Rejection, failure)) return;
            var font = label.font; var material = label.fontSharedMaterial;
            if (font == null || material == null || !(ReferenceEquals(write.Expected, font) || ReferenceEquals(write.Expected, material)) ||
                (ReferenceEquals(font, write.BeforeFont) && ReferenceEquals(material, write.BeforeMaterial)) ||
                (ReferenceEquals(font, failure.Font) && ReferenceEquals(material, failure.Material) && assets.Generation == failure.Generation)) return;
            failure.NextFont = font; failure.NextMaterial = material;
        }
        /// <summary>Releases one rejection only after the outer writer commits the same live pair observed at setter return.</summary>
        internal void CompleteNativeWrite(TMP_Text label)
        {
            if (label == null || !rejected.TryGetValue(label, out var failure) || failure.NextFont == null || failure.NextMaterial == null ||
                foreign.TryGetValue(label, out _) || !ReferenceEquals(label.font, failure.NextFont) || !ReferenceEquals(label.fontSharedMaterial, failure.NextMaterial)) return;
            rejected.Remove(label);
            diagnostics.State("TmpRejectedPairReplaced targetId=" + label.GetInstanceID() + " oldFont=" + ObjectId(failure.Font) +
                " oldMaterial=" + ObjectId(failure.Material) + " generation=" + failure.Generation + " cause=" + failure.Reason +
                " newFont=" + ObjectId(label.font) + " newMaterial=" + ObjectId(label.fontSharedMaterial));
        }
        /// <summary>Looks up a required TMP field for tracking or restoring native references.</summary>
        /// <param name="name">Native TMP field identifier required to restore the observed cache.</param>
        /// <returns>Reflection handle for the required font or material field on TMP_Text.</returns>
        /// <exception cref="System.MissingFieldException">The host TMP type does not expose the required native field.</exception>
        private static FieldInfo Field(string name) => typeof(TMP_Text).GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance) ?? throw new MissingFieldException(name);
        /// <summary>Reflection handles for replacing and restoring TMP's owned font and material references.</summary>
        private static readonly FieldInfo fontField = Field("m_fontAsset"), materialField = Field("m_sharedMaterial"), currentMaterialField = Field("m_currentMaterial");
        /// <summary>Verified TMP cache fields whose owned values may require restoration after a native setter.</summary>
        private static readonly FieldInfo[] cacheFields = new[] { "m_currentFontAsset", "m_currentMaterial", "m_fontMaterial", "m_cached_TextElement", "m_Ellipsis", "m_Underline", "m_padding", "m_isMaskingEnabled" }.Select(Field).ToArray();
        /// <summary>Redirects new leases after a source change. Incomplete restorations retain
        /// their original assets through their own lease and are retried by the existing queue.</summary>
        /// <param name="selected">Prepared assets to use for new labels after a successful source change.</param>
        internal void SelectAssets(TaiwanFontAssets selected) => assets = selected;

        /// <summary>Constructs an adapter for one coordinator and its current private font source.</summary>
        /// <param name="runtime">Font coordinator supplying active language, source and native-writer state.</param>
        /// <param name="assets">Verified private font assets used to identify the label's owned references.</param>
        /// <param name="diagnostics">Session diagnostics shared with the owning font coordinator.</param>
        internal TmpFontAdapter(TaiwanFontRuntime runtime, TaiwanFontAssets assets, FontDiagnostics diagnostics) { this.runtime = runtime; this.assets = assets; this.diagnostics = diagnostics; }
        /// <summary>Reports outstanding leased or deferred references across coordinator lifetimes.</summary>
        internal static bool HasRetained => leases.Count != 0 || deferred.Count != 0;
        /// <summary>Number of currently tracked TMP leases, including unfinished restoration work.</summary>
        internal int Count => leases.Count;
        /// <summary>Number of targets still displaying this adapter's owned font where readback succeeds.</summary>
        internal int ActiveCount => leases.Values.Count(lease => lease.Label != null && !lease.Restoring && ReferenceEquals(lease.Label.font, lease.Owned));
        /// <summary>Number of targets awaiting removal of residual owned references.</summary>
        internal int DeferredCount => deferred.Count;
        /// <summary>Determines whether an existing lease needs observation even while the active language is ineligible.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <returns>True if a lease is present for this label's managed identity.</returns>
        internal bool Tracked(TMP_Text label) => label != null && (leases.ContainsKey(label) || deferred.ContainsKey(label) || foreign.TryGetValue(label, out _));
        /// <summary>Reports whether the label currently refers to its leased private font.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <returns>True when the label's current font is the private reference recorded in its lease.</returns>
        internal bool Bound(TMP_Text label) => label != null && leases.TryGetValue(label, out var lease) && ReferenceEquals(label.font, lease.Owned);
        /// <summary>Records an additional native technology that refers to a tracked label.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <param name="origin">Technology that originally supplied the component or performed the observed write.</param>
        internal void Origin(TMP_Text label, FontTechnology origin) { if (label != null && leases.TryGetValue(label, out var lease)) lease.Origins.Add(origin); }
        /// <summary>Yields owned references before a verified native setter and prepares the label for a later rebind.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        internal void NativeWriting(TMP_Text label)
        {
            if (runtime.Mutating || label == null) return;
            if (leases.TryGetValue(label, out var lease))
            {
                if (!Restore(lease, false)) return;
                RemoveCurrent(leases, lease);
            }
            foreign.Remove(label);
            unresolved.Remove(label);
        }
        /// <summary>Retires this adapter's ownership when another writer takes over a tracked label.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        internal void ForeignWriting(TMP_Text label)
        {
            if (runtime.Mutating || label == null) return;
            foreign.GetValue(label, _ => new object()); diagnostics.Reject(FontReject.ForeignReference);
            if (leases.TryGetValue(label, out var lease) && Restore(lease, false)) RemoveCurrent(leases, lease);
        }
        /// <summary>Binds a loaded eligible label to a private font only when its material and any inherited ownership can be identified.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        internal void Apply(TMP_Text label)
        {
            if (!runtime.Active || runtime.Mutating || label == null || !runtime.Loaded(label) || Fixed(label)) return;
            if (rejected.TryGetValue(label, out _)) return;
            int id = label.GetInstanceID();
            if (foreign.TryGetValue(label, out _)) return;
            if (leases.TryGetValue(label, out var existing))
            {
                if (existing.Restoring)
                {
                    // Our restored references are not a foreign writer. Retained meshes keep
                    // their resource ledger while this same component obtains a fresh lease.
                    if (!Resume(existing)) return;
                }
                else
                {
                    if (ReferenceEquals(label.font, existing.Owned) && ReferenceEquals(label.fontSharedMaterial, existing.OwnedMaterial)) return;
                    foreign.GetValue(label, _ => new object()); Restore(existing, false); diagnostics.Reject(FontReject.ForeignReference); return;
                }
            }
            var technology = label is TextMeshPro ? FontTechnology.Tmp3D : FontTechnology.TmpUgui;
            try
            {
                var original = label.font; var preset = label.fontSharedMaterial;
                if (original == null) return;
                if (TaiwanFontAssets.TryOrigin(original, out var inherited))
                {
                    if (!RecoverInherited(label, original, preset, inherited)) return;
                    original = label.font; preset = label.fontSharedMaterial;
                }
                if (preset == null) return;
                var renderingPreset = !ReferenceEquals(preset.mainTexture, original.atlasTexture) && original.material != null ? original.material : preset;
                var own = assets.LabelRoot(renderingPreset, original, preset);
                if (!runtime.Active || !ReferenceEquals(label.font, original) || !ReferenceEquals(label.fontSharedMaterial, preset))
                { diagnostics.Reject(FontReject.ForeignReference); return; }
                var lease = new Lease(label, original, preset, own, assets); leases.Add(label, lease);
                checks.Add(lease);
                assets.MarkPublished(); // A synchronous callback may retain an owned reference even if readback later fails.
                using (runtime.Mutation()) label.font = own;
                foreach (var field in cacheFields) lease.OwnedCache[field] = field.GetValue(label);
                if (lease.Renderer != null) { lease.AppliedReceiveShadows = lease.Renderer.receiveShadows; lease.AppliedShadowCasting = lease.Renderer.shadowCastingMode; }
                // LoadFontAsset executes on the PRIVATE font and material, including the 3D writes.
                if (!ReferenceEquals(label.font, own) || !ReferenceEquals(label.fontSharedMaterial, own.material))
                { diagnostics.Reject(FontReject.ForeignReference); foreign.GetValue(label, _ => new object()); Restore(lease, false); return; }
                label.SetAllDirty();
                diagnostics.Accept(technology); diagnostics.Bind(technology);
                if (runtime.SelectedFontId == "iansui" && label is TextMeshPro clockCandidate)
                {
                    try { lease.Clock = LaptopClockLayout.Find(clockCandidate, runtime.LaptopDateType); }
                    catch (Exception error) { error.Data["targetId"] = id; error.Data["outcome"] = "Native clock layout retained"; diagnostics.Failure(error, "LaptopClockLayout.Bind"); }
                }
                try
                {
                    runtime.Context(label, technology);
                    lease.Hint = runtime.IsHintTarget(label);
                    if (lease.Hint) runtime.HintSource(label, technology, "BoundReference", original.faceInfo.familyName + "/" + original.faceInfo.styleName, own.faceInfo.familyName + "/" + own.faceInfo.styleName + ";weight=" + (int)label.fontWeight);
                }
                catch (Exception error) { error.Data["targetId"] = id; error.Data["outcome"] = "Font lease retained"; diagnostics.Failure(error, "TmpBindingDiagnostic"); }
            }
            catch (Exception hf1Error) { hf1Error.Data["targetId"] = label.GetInstanceID(); hf1Error.Data["outcome"] = "Only this target restored"; diagnostics.Failure(hf1Error, "TmpFontAdapter"); RejectTarget(label, false, hf1Error.Message); }
        }
        /// <summary>Checks the exact 3D lease before applying a temporary host mesh-layout setting.</summary>
        /// <param name="label">Target about to run its native GenerateTextMesh.</param>
        /// <returns>The scope to finalize, or null when the original layout applies.</returns>
        internal LaptopClockLayout? BeginClockMesh(TextMeshPro label)
        {
            if (!leases.TryGetValue(label, out var lease) || lease.Clock == null || lease.Restoring || lease.PendingFailureRestore ||
                !ReferenceEquals(lease.Assets, assets) || !ReferenceEquals(label.font, lease.Owned) || !ReferenceEquals(label.fontSharedMaterial, lease.OwnedMaterial)) return null;
            try { return lease.Clock.Begin() ? lease.Clock : null; }
            catch (Exception error)
            {
                lease.Clock = null; error.Data["targetId"] = label.GetInstanceID(); error.Data["outcome"] = "Native mesh layout retained; font lease preserved";
                diagnostics.Failure(error, "LaptopClockLayout.Begin"); return null;
            }
        }
        /// <summary>Releases a previously unseen clone on its first native enable outside player-font eligibility.
        /// Uses only the recorded pair; it neither initializes a provider nor publishes a player font.</summary>
        /// <param name="label">Newly enabled TMP component on the Unity thread.</param>
        internal void RestoreInheritedOnEnable(TMP_Text label)
        {
            if (runtime.Mutating || label == null || Fixed(label) || leases.ContainsKey(label) || foreign.TryGetValue(label, out _)) return;
            try
            {
                var font = label.font;
                if (font != null && TaiwanFontAssets.TryOrigin(font, out var source) && RecoverInherited(label, font, label.fontSharedMaterial, source) && !runtime.Quitting)
                    label.SetAllDirty();
            }
            catch (Exception error) { error.Data["targetId"] = label.GetInstanceID(); diagnostics.Failure(error, "TmpInheritedRestore"); }
        }
        /// <summary>Recovers the native fields serialized into a clone. Only private dependent caches are
        /// reset. Per-instance material and text-element caches must never be copied from a different label.</summary>
        /// <param name="label">Observed, independently owned instance.</param>
        /// <param name="root">Actual private font on the instance.</param>
        /// <param name="preset">Shared material currently paired with the private font.</param>
        /// <param name="source">Immutable origin established when the provider created this root.</param>
        /// <returns>True after the exact original font and material have been recovered.</returns>
        private bool RecoverInherited(TMP_Text label, TMP_FontAsset root, Material preset, TaiwanFontAssets.Origin source)
        {
            bool matches = preset != null && ReferenceEquals(preset, source.PublishedMaterial) && ReferenceEquals(root.material, preset);
            string? reason = ReferenceEquals(source.Font, null) ? "NoLabelOrigin" : source.Font == null ? "OriginalFontUnavailable" :
                source.Material == null ? "OriginalMaterialUnavailable" : !matches ? "InheritedMaterialChanged" : null;
            if (reason != null)
            {
                if (!unresolved.TryGetValue(label, out var prior) || !ReferenceEquals(prior.Item1, root) || !ReferenceEquals(prior.Item2, preset) || prior.Item3 != reason)
                {
                    unresolved.Remove(label); unresolved.Add(label, Tuple.Create(root, preset!, reason));
                    string context = "hierarchy=unknown";
                    try
                    {
                        // Type names and structural IDs identify the native owner without reading rendered or editable text.
                        var nodes = new List<string>();
                        for (var node = label.gameObject.transform; node != null && nodes.Count < 5; node = node.parent)
                            nodes.Add(node.GetInstanceID() + "[" + string.Join(",", node.GetComponents<Component>().Where(c => c != null).Take(8).Select(c => c.GetType().FullName)) + "]");
                        context = "hierarchy=" + string.Join("/", nodes);
                    }
                    catch (Exception error) { error.Data["targetId"] = label.GetInstanceID(); diagnostics.Failure(error, "TmpInheritedHierarchy"); }
                    diagnostics.DeferInherited(label.GetInstanceID(), reason, root.GetInstanceID(), source.Font != null, source.Material != null, matches,
                        "targetType=" + label.GetType().FullName + " " + context + " observedMaterialId=" + ObjectId(preset) +
                        " publishedMaterialId=" + ObjectId(source.PublishedMaterial) + " originalFontId=" + (source.NativeFontId?.ToString() ?? "none") +
                        " originalMaterialId=" + (source.NativeMaterialId?.ToString() ?? "none") + " epoch=" + runtime.Epoch + " sourceGeneration=" + source.Provider.Generation +
                        " selectedGeneration=" + assets.Generation + " creationSite=unobserved");
                }
                return false;
            }
            unresolved.Remove(label);
            using (runtime.Mutation()) RestoreCopiedFields(label, source.Provider, source.Font!, source.Material!);
            return true;
        }
        /// <summary>Restores exact serialized references without invoking the 3D font setter on a game material.
        /// Clears private per-label material/text-element caches for native lazy initialization and resolves
        /// previously private special glyphs using the clone's own style and weight.</summary>
        /// <param name="label">Clone inside the coordinator's mutation scope.</param>
        /// <param name="provider">Provider that owns the inherited cache references.</param>
        /// <param name="nativeFont">Live native font carried by the source root.</param>
        /// <param name="nativeMaterial">Exact native preset paired with the font before publication.</param>
        private static void RestoreCopiedFields(TMP_Text label, TaiwanFontAssets provider, TMP_FontAsset nativeFont, Material nativeMaterial)
        {
            foreach (var field in cacheFields)
            {
                if (!OwnedCache(field.GetValue(label), provider)) continue;
                if (field.Name == "m_currentFontAsset") field.SetValue(label, nativeFont);
                else if (field == currentMaterialField) field.SetValue(label, nativeMaterial);
                else
                {
                    if (field.Name == "m_Ellipsis" || field.Name == "m_Underline")
                    {
                        string method = field.Name == "m_Ellipsis" ? "GetEllipsisSpecialCharacter" : "GetUnderlineSpecialCharacter";
                        var refresh = typeof(TMP_Text).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(TMP_FontAsset) }, null)
                            ?? throw new MissingMethodException(typeof(TMP_Text).FullName, method);
                        refresh.Invoke(label, new object[] { nativeFont });
                        // A native lookup with no matching character leaves the old cache intact.
                        if (!OwnedCache(field.GetValue(label), provider)) continue;
                    }
                    field.SetValue(label, null);
                }
            }
            materialField.SetValue(label, nativeMaterial); fontField.SetValue(label, nativeFont);
        }
        /// <summary>Formats a live resource ID or the observed missing/destroyed state in a local diagnostic.</summary>
        /// <param name="value">Unity resource observed at the rejection boundary.</param>
        /// <returns>Instance ID, or a reason it cannot identify a live native resource.</returns>
        private static string ObjectId(UnityEngine.Object? value) => ReferenceEquals(value, null) ? "null" : value == null ? "destroyed" : value.GetInstanceID().ToString();
        /// <summary>Routes one real scalar to the verified font or native fallback and defers recovery during native parsing.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <param name="cp">Unicode scalar being considered for preparation or native fallback.</param>
        /// <param name="font">Original TMP lookup font passed by reference; may be redirected to an owned page or restored native asset.</param>
        /// <param name="style">FontStyles flags supplied by TMP for the current character.</param>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <remarks>The original native lookup continues once. Only font and weight references for a supported scalar are adjusted by this callback.</remarks>
        internal void Character(TMP_Text label, uint cp, ref TMP_FontAsset font, FontStyles style, ref FontWeight weight)
        {
            if (!runtime.Active || label == null || !leases.TryGetValue(label, out var lease)) return;
            if (lease.Restoring || !ReferenceEquals(assets, lease.Assets) || lease.PendingFailureRestore || rejected.TryGetValue(label, out _)) { font = lease.Original; return; }
            if (!ReferenceEquals(label.font, lease.Owned)) { ForeignWriting(label); return; }
            if (FontTextPolicy.Icon(cp)) { if (assets.Owns(font)) font = lease.Original; return; }
            if (!FontTextPolicy.Visible(cp)) return;
            string sourceStyle = lease.Original.faceInfo.styleName ?? "";
            if (weight == FontWeight.Regular && sourceStyle.IndexOf("Light", StringComparison.OrdinalIgnoreCase) >= 0) weight = FontWeight.Light;
            if (weight == FontWeight.Regular && (sourceStyle.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0 || sourceStyle.IndexOf("Black", StringComparison.OrdinalIgnoreCase) >= 0)) weight = FontWeight.Bold;
            var chosen = FontTextPolicy.Weight((int)weight, (style & FontStyles.Bold) != 0);
            var status = assets.CharacterStatus(cp, chosen);
            if (status == FontGlyphStatus.Native)
            { lease.NativeCharacters.Add(cp); font = lease.Original; return; }
            if (status == FontGlyphStatus.Failed)
            {
                var error = assets.LastFailure ?? new InvalidOperationException("FontCharacterPreparationUnavailable");
                error.Data["targetId"] = label.GetInstanceID(); error.Data["requested.weight"] = chosen;
                error.Data["target.expected"] = "verified glyph or explicit native scalar lookup";
                error.Data["target.observed"] = "glyph preparation failed; target restore deferred until parser returns";
                diagnostics.Failure(error, "TmpFontAdapter.Character");
                // GetTextElement runs inside SetArraySizes. A synchronous ForceMeshUpdate
                // here reenters that parser and changes its character counters/arrays.
                font = lease.Original; RejectTarget(label, true, error.Message); return;
            }
            // Rich-text font tags also pass this scalar lookup. Preserve their material preset.
            var currentMaterial = currentMaterialField.GetValue(label) as Material;
            var preset = currentMaterial != null && !assets.Owns(currentMaterial) ? currentMaterial : null;
            font = assets.GlyphFont(font, preset, cp, chosen);
        }
        /// <summary>Confirms a returned TMP character belongs to the requested owned typeface.</summary>
        /// <param name="element">Character returned by TMP to check against the actual private typeface.</param>
        /// <param name="style">FontStyles flags supplied by TMP for the current character.</param>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>True if the selected private element actually uses the face required by the native style.</returns>
        internal bool ExactTypeface(TMP_TextElement? element, FontStyles style, FontWeight weight)
        { return element is TMP_Character character && assets.ExactTypeface(character.textAsset as TMP_FontAsset, FontTextPolicy.Weight((int)weight, (style & FontStyles.Bold) != 0)); }
        /// <summary>Reads native character, glyph and material references after generation without treating a CPU result as visible pixels.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <returns>True when the available generated character and material references pass CPU-side checks.</returns>
        internal bool Mesh(TMP_Text label)
        {
            if (!runtime.Active || label == null || !leases.TryGetValue(label, out var lease) || lease.Restoring || !ReferenceEquals(assets, lease.Assets) || lease.PendingFailureRestore || !ReferenceEquals(label.font, lease.Owned)) return false;
            var info = label.textInfo;
            if (info == null || info.characterCount == 0 || info.characterInfo == null || info.meshInfo == null || info.characterCount > info.characterInfo.Length) return false;
            int positive = 0, nativeCount = 0;
            for (int i = 0; i < info.characterCount; i++)
            {
                var character = info.characterInfo[i];
                if (!character.isVisible || character.elementType == TMP_TextElementType.Sprite) continue;
                uint cp = character.textElement?.unicode ?? character.character;
                if (FontTextPolicy.Icon(cp)) continue;
                if (lease.NativeCharacters.Contains(cp))
                {
                    if (character.materialReferenceIndex < 0 || character.materialReferenceIndex >= info.meshInfo.Length || info.meshInfo[character.materialReferenceIndex].material == null)
                    { diagnostics.Reject(FontReject.GlyphPreparation); return false; }
                    ++nativeCount; continue;
                }
                if (character.materialReferenceIndex < 0 || character.materialReferenceIndex >= info.meshInfo.Length || !assets.MeshReferenceValid(character.fontAsset, info.meshInfo[character.materialReferenceIndex].material))
                { diagnostics.Reject(FontReject.GlyphPreparation); return false; }
                positive++;
            }
            if (positive != 0) { runtime.ObserveOwnedMesh(lease.Assets); diagnostics.Mesh(lease.Technology); foreach (var origin in lease.Origins) diagnostics.Mesh(origin); }
            if (lease.Hint && !lease.HintMeshObserved && (positive != 0 || nativeCount != 0))
            {
                lease.HintMeshObserved = true;
                runtime.HintSource(label, lease.Technology, "FirstCpuMesh", lease.Original.faceInfo.familyName + "/" + lease.Original.faceInfo.styleName,
                    string.Join("|", info.characterInfo.Take(info.characterCount).Where(character => character.isVisible && character.elementType != TMP_TextElementType.Sprite && character.fontAsset != null).Select(character => character.fontAsset.faceInfo.familyName + "/" + character.fontAsset.faceInfo.styleName).Distinct()) + ";nativeFallback=" + nativeCount + ";spritesPreserved=" + info.characterInfo.Take(info.characterCount).Any(character => character.elementType == TMP_TextElementType.Sprite));
            }
            return positive != 0 || nativeCount != 0;
        }
        /// <summary>Classifies one live target's mesh and distinguishes pending native generation from invalid output.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <returns>Readback state distinguishing a pending mesh, an eligible generated mesh and invalid output.</returns>
        internal PreviewMeshState PreviewState(TMP_Text label)
        {
            if (label == null || !runtime.Loaded(label) || !label.gameObject.activeInHierarchy || !label.isActiveAndEnabled) return PreviewMeshState.NotRendering;
            bool visible = FontTextPolicy.Scalars(label.text, true).Any(cp => FontTextPolicy.Visible(cp) && !FontTextPolicy.Icon(cp));
            if (!visible) return PreviewMeshState.NoVisibleText;
            if (!Owns(label)) return PreviewMeshState.NativeOrForeign;
            var info = label.textInfo;
            if (info == null || info.characterCount == 0) return PreviewMeshState.PendingNativeMesh;
            if (info.characterInfo == null || info.meshInfo == null || info.characterCount > info.characterInfo.Length) return PreviewMeshState.InvalidMesh;
            if (!info.characterInfo.Take(info.characterCount).Any(character => character.isVisible && character.elementType != TMP_TextElementType.Sprite && !FontTextPolicy.Icon(character.textElement?.unicode ?? character.character)))
                return PreviewMeshState.NoVisibleText;
            return Mesh(label) ? PreviewMeshState.Complete : PreviewMeshState.InvalidMesh;
        }
        /// <summary>Inspects actual label, cache, mesh and submesh references before a private resource can be released.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <param name="owner">Verified private font assets used to identify the label's owned references.</param>
        /// <returns>True while the label or its dependent render caches still refer to the owner's private resources.</returns>
        private bool Retained(TMP_Text label, TaiwanFontAssets owner)
        {
            if (label == null) return false;
            if (owner.Owns(label.font) || owner.Owns(label.fontSharedMaterial)) return true;
            foreach (var field in cacheFields)
            {
                var value = field.GetValue(label);
                if (value is Material material ? owner.Owns(material) : OwnedCache(value, owner)) return true;
            }
            var info = label.textInfo;
            if (info?.meshInfo != null && info.meshInfo.Any(m => owner.Owns(m.material))) return true;
            if (label.GetComponentsInChildren<TMP_SubMeshUI>(true).Any(s => s != null && (owner.Owns(s.fontAsset) || owner.Owns(s.sharedMaterial)))) return true;
            return label.GetComponentsInChildren<TMP_SubMesh>(true).Any(s => s != null && (owner.Owns(s.fontAsset) || owner.Owns(s.sharedMaterial)));
        }
        /// <summary>Identifies managed or boxed references to privately owned TMP font and material assets.</summary>
        /// <param name="value">Cache reference being inspected for ownership by this source.</param>
        /// <param name="owner">Verified private font assets used to identify the label's owned references.</param>
        /// <returns>True if this cache entry holds a reference to a private font or material of the given source.</returns>
        private static bool OwnedCache(object? value, TaiwanFontAssets owner)
        {
            if (value is TMP_FontAsset font) return owner.Owns(font);
            if (value is Material material) return owner.OwnsMaterialInstance(material);
            if (value is TMP_TextElement element) return owner.Owns(element.textAsset as TMP_FontAsset);
            if (value == null || !value.GetType().IsValueType) return false;
            return value.GetType().GetField("fontAsset", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(value) is TMP_FontAsset special && owner.Owns(special);
        }
        /// <summary>Finishes a pending lease restoration before the same component can receive a replacement lease.</summary>
        /// <param name="lease">Recorded original and published references for this component.</param>
        /// <returns>True when restoration permits the existing lease to resume safely.</returns>
        private bool Resume(Lease lease)
        {
            var label = lease.Label;
            if ((!ReferenceEquals(label.font, lease.Original) && !ReferenceEquals(label.font, lease.Owned)) ||
                (!ReferenceEquals(label.fontSharedMaterial, lease.OriginalMaterial) && !ReferenceEquals(label.fontSharedMaterial, lease.OwnedMaterial)))
            { foreign.GetValue(label, _ => new object()); Restore(lease, false); diagnostics.Reject(FontReject.ForeignReference); return false; }
            if (!Restore(lease, false) || !ReferenceEquals(label.font, lease.Original) || !ReferenceEquals(label.fontSharedMaterial, lease.OriginalMaterial)) return false;
            if (leases.TryGetValue(label, out var retained) && ReferenceEquals(retained, lease))
            {
                leases.Remove(label); diagnostics.Restore(lease.Technology);
                foreach (var origin in lease.Origins) diagnostics.Restore(origin);
            }
            diagnostics.Lifecycle("RebindReady", runtime.Epoch, lease.Technology, label.GetInstanceID(), lease.Original.GetInstanceID(), lease.Owned.GetInstanceID());
            return true;
        }
        /// <summary>Restores fields still referring to owned objects, preserves later writers and retains resources while native references exist.</summary>
        /// <param name="lease">Recorded original and published references for this component.</param>
        /// <param name="refreshMesh">Whether it is safe to request a mesh refresh during restoration.</param>
        /// <returns>True when the original references can be restored and the shared lease safely released.</returns>
        /// <remarks>A write is allowed only while the corresponding reference remains owned. A failed readback keeps enough state for a later restoration attempt.</remarks>
        private bool Restore(Lease lease, bool refreshMesh)
        {
            lease.Restoring = true;
            var label = lease.Label;
            if (label == null) { RemoveCurrent(leases, lease); return true; }
            try
            {
                using (runtime.Mutation())
                {
                    try { lease.Clock?.End(); }
                    catch (Exception error) { error.Data["targetId"] = label.GetInstanceID(); diagnostics.Failure(error, "LaptopClockLayout.Release"); }
                    // Direct reference restoration avoids 3D LoadFontAsset writing a shared ORIGINAL material.
                    if (ReferenceEquals(label.font, lease.Owned))
                    {
                        if (lease.Original == null) { diagnostics.Reject(FontReject.DeferredRestore); return false; }
                        fontField.SetValue(label, lease.Original);
                    }
                    if (ReferenceEquals(label.fontSharedMaterial, lease.OwnedMaterial))
                    {
                        if (lease.OriginalMaterial == null) { diagnostics.Reject(FontReject.DeferredRestore); return false; }
                        materialField.SetValue(label, lease.OriginalMaterial);
                    }
                    if (ReferenceEquals(label.font, lease.Original)) foreach (var field in cacheFields)
                    {
                        object? value = field.GetValue(label);
                        if (OwnedCache(value, lease.Assets) || field.FieldType.IsPrimitive && lease.OwnedCache.TryGetValue(field, out var applied) && Equals(value, applied)) field.SetValue(label, lease.Cache[field]);
                    }
                    if (ReferenceEquals(label.font, lease.Original) && lease.Renderer != null && ReferenceEquals(label.GetComponent<Renderer>(), lease.Renderer))
                    {
                        if (lease.Renderer.receiveShadows == lease.AppliedReceiveShadows) lease.Renderer.receiveShadows = lease.OriginalReceiveShadows;
                        if (lease.Renderer.shadowCastingMode == lease.AppliedShadowCasting) lease.Renderer.shadowCastingMode = lease.OriginalShadowCasting;
                    }
                    if (!runtime.Quitting)
                    {
                        label.SetAllDirty();
                        if (refreshMesh && label.isActiveAndEnabled && label.gameObject.activeInHierarchy) label.ForceMeshUpdate(false, true);
                    }
                }
                if (Retained(label, lease.Assets))
                {
                    deferred[label] = lease; deferredChecks.Add(lease); diagnostics.Reject(FontReject.DeferredRestore);
                    // A foreign material can legitimately keep our atlas. Observe that dependency
                    // without repeatedly dirtying the label or trying to reclaim its material.
                    if (foreign.TryGetValue(label, out _)) RemoveCurrent(leases, lease);
                    return true;
                }
                RemoveCurrent(deferred, lease);
                RemoveCurrent(leases, lease); diagnostics.Restore(lease.Technology);
                foreach (var origin in lease.Origins) diagnostics.Restore(origin);
                return true;
            }
            catch (Exception hf1Error) { diagnostics.Failure(hf1Error, "TmpFontAdapter.Restore"); diagnostics.Reject(FontReject.DeferredRestore); return false; }
        }
        /// <summary>Removes only this lease under its CLR reference key, even if Unity has destroyed the wrapper.</summary>
        private static void RemoveCurrent(Dictionary<TMP_Text, Lease> ledger, Lease lease)
        {
            if (ledger.TryGetValue(lease.Label, out var current) && ReferenceEquals(current, lease)) ledger.Remove(lease.Label);
        }
        /// <summary>Attempts restoration over a snapshot of current leases. Unrestored entries stay eligible for retry.</summary>
        internal void RestoreAll() { foreach (var lease in leases.Values.ToArray()) Restore(lease, true); }
        /// <summary>Performs a bounded round of lease readback and deferred restoration without a full scene scan.</summary>
        internal void Tick()
        {
            deferredChecks.Run(64, lease =>
            {
                if (!deferred.TryGetValue(lease.Label, out var pending) || !ReferenceEquals(lease, pending)) return;
                if (lease.Label == null || !Retained(lease.Label, lease.Assets)) deferred.Remove(lease.Label!);
                else deferredChecks.Add(lease);
            });
            checks.Run(128, lease =>
            {
                if (!leases.TryGetValue(lease.Label, out var current) || !ReferenceEquals(current, lease)) return;
                if (lease.PendingFailureRestore)
                { lease.PendingFailureRestore = false; Restore(lease, true); }
                else if (lease.Restoring)
                {
                    if (runtime.Active && lease.Label != null && runtime.Loaded(lease.Label) && !rejected.TryGetValue(lease.Label, out _))
                    { if (Resume(lease)) Apply(lease.Label); }
                    else Restore(lease, true);
                }
                else if (!runtime.Active || lease.Label == null || !runtime.Loaded(lease.Label)) Restore(lease, true);
                else if (!ReferenceEquals(lease.Label.font, lease.Owned) || !ReferenceEquals(lease.Label.fontSharedMaterial, lease.OwnedMaterial))
                { foreign.GetValue(lease.Label, _ => new object()); Restore(lease, true); diagnostics.Reject(FontReject.ForeignReference); }
                if (leases.TryGetValue(lease.Label!, out var next)) checks.Add(next);
            });
        }
    }
}
