using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UI;

namespace HF1TW.Plugin
{
    /// <summary>Handles traditional Unity Text and TextMesh separately from TMP, including original materials and shadows.</summary>
    internal sealed partial class LegacyFontAdapter
    {
        /// <summary>Records the actual original font, material and style of one traditional text target.</summary>
        private sealed class Lease
        {
            /// <summary>The native Text or TextMesh instance whose references were observed.</summary>
            internal readonly Component Component;
            /// <summary>Checks font identity across callback-capable native setters and restoration.</summary>
            internal readonly FontFieldLease<Font> Font;
            /// <summary>Tracks optional renderer material ownership independently from font ownership.</summary>
            internal readonly FontFieldLease<Material>? Material;
            /// <summary>Native style observed before font publication.</summary>
            internal readonly FontStyle OriginalStyle;
            /// <summary>Style observed after publication, used to preserve newer external overrides.</summary>
            internal FontStyle AppliedStyle;
            /// <summary>Indicates the adapter must finish releasing its previous references before reuse.</summary>
            internal bool Restoring;
            /// <summary>Last concrete pending readback reported for this lease; suppress unchanged retries.</summary>
            internal string? RestoreFailure;
            /// <summary>Native callback families that observed this target and require separate counts.</summary>
            internal readonly HashSet<FontTechnology> Origins = new HashSet<FontTechnology>();
            /// <summary>Captures a legacy component's font, material and style so owned changes can be reverted independently.</summary>
            /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
            /// <param name="original">Native font observed before publishing the module-owned font.</param>
            /// <param name="material">Material whose identity, shader recipe or atlas binding is being inspected.</param>
            internal Lease(Component component, Font original, Material? material, FontStyle originalStyle)
            { Component = component; Font = new FontFieldLease<Font>(original); OriginalStyle = originalStyle; AppliedStyle = OriginalStyle; if (component is TextMesh) { Renderer = component.GetComponent<Renderer>(); Material = new FontFieldLease<Material>(material); } }
            /// <summary>Renderer originally observed for this component; a replacement is never written.</summary>
            internal readonly Renderer? Renderer;
            /// <summary>Source publication whose material and style remain required for a valid binding.</summary>
            internal FontOrigin? Publication;
        }
        /// <summary>Outstanding references across scene and coordinator transitions.</summary>
        private static readonly Dictionary<Component, Lease> leases = new Dictionary<Component, Lease>(ReferenceComparer<Component>.Instance);
        /// <summary>Weakly tracks external writers to avoid reacquiring their fields.</summary>
        private static readonly ConditionalWeakTable<Component, object> foreign = new ConditionalWeakTable<Component, object>();
        /// <summary>Limits per-frame ownership and restoration checks for active leases.</summary>
        private static readonly FontWorkQueue<Lease> checks = new FontWorkQueue<Lease>();
        /// <summary>Keep each published OS-family font tied to the provider generation and requested
        /// weight that resolved its family recipe. Earlier Unity references remain valid on replacement.</summary>
        private static readonly Dictionary<Tuple<string, long, TaiwanFontWeight>, Font> fonts = new Dictionary<Tuple<string, long, TaiwanFontWeight>, Font>();
        /// <summary>Remembers the private material's texture for atlas rebuild synchronization.</summary>
        private static readonly Dictionary<Material, Texture?> materialTextures = new Dictionary<Material, Texture?>(ReferenceComparer<Material>.Instance);
        /// <summary>Ensures only one static font texture-rebuild subscription for the process.</summary>
        private static bool rebuiltHook;
        /// <summary>Provides main-thread intent, mutation scope and active font source.</summary>
        private readonly TaiwanFontRuntime runtime;
        /// <summary>Receives measured usage, restoration and local failure evidence.</summary>
        private readonly FontDiagnostics diagnostics;
        /// <summary>Acquisition can fail before any target field is written. Suppress repetition
        /// only for the same target, language/selection epoch, source generation and weight.</summary>
        private readonly ConditionalWeakTable<Component, Tuple<long, long, TaiwanFontWeight, Font, Material?, FontStyle>> failedSources =
            new ConditionalWeakTable<Component, Tuple<long, long, TaiwanFontWeight, Font, Material?, FontStyle>>();
        /// <summary>A failed target getter can also be reached by every mesh callback. Retry at a verified
        /// native writer, a language/selection epoch, a new provider generation or a restoration boundary.</summary>
        private readonly ConditionalWeakTable<Component, Tuple<long, long>> failedObservations = new ConditionalWeakTable<Component, Tuple<long, long>>();
        /// <summary>Connects traditional text and TextMesh leases to the active font source and diagnostics.</summary>
        /// <param name="runtime">Owning coordinator used to check language, source and native-writer state.</param>
        /// <param name="diagnostics">Session diagnostics shared with the owning font coordinator.</param>
        internal LegacyFontAdapter(TaiwanFontRuntime runtime, FontDiagnostics diagnostics)
        {
            this.runtime = runtime; this.diagnostics = diagnostics;
            if (!rebuiltHook) { UnityEngine.Font.textureRebuilt += TextureRebuilt; rebuiltHook = true; }
        }
        /// <summary>Number of traditional targets still held in the lease ledger.</summary>
        internal int Count => leases.Count;
        /// <summary>Currently loaded targets eligible for same-page restoration or reapplication.</summary>
        internal Component[] Targets => leases.Values.Where(lease => lease.Component != null && runtime.Loaded(lease.Component)).Select(lease => lease.Component).ToArray();
        /// <summary>Counts targets whose live font remains exactly the one published by the lease.</summary>
        internal int ActiveCount => leases.Values.Count(lease => lease.Component != null && ReferenceEquals(Read(lease.Component), lease.Font.Owned));
        /// <summary>Identifies an existing lease that still needs writer or restoration observation.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        /// <returns>True when a lease exists for the target's current instance ID.</returns>
        internal bool Tracked(Component component) => component != null && (leases.ContainsKey(component) || foreign.TryGetValue(component, out _));
        /// <summary>Reports a current owned font reference on the component.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        /// <returns>True when the native component still references the lease's owned font.</returns>
        internal bool Bound(Component component)
        {
            if (component == null || !leases.TryGetValue(component, out var lease) || lease.Restoring || lease.Publication == null) return false;
            long generation = lease.Publication.Generation;
            if (ObservationFailed(component, generation)) return false;
            try { return IsBound(lease); }
            catch (Exception error)
            {
                RememberObservationFailure(component, generation);
                ReportTargetFailure(error, "LegacyFontAdapter.Bound", component, generation, "Binding unconfirmed; lease retained for restoration");
                return false;
            }
        }
        /// <summary>Adds the calling technology to the lease's restoration and rendering evidence.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        /// <param name="origin">Technology that originally supplied the component or performed the observed write.</param>
        internal void Origin(Component component, FontTechnology origin) { if (component != null && leases.TryGetValue(component, out var lease)) lease.Origins.Add(origin); }
        /// <summary>Estimates owned material and distinct atlas storage for the common font resource budget.</summary>
        internal long EstimatedBytes
        {
            get
            {
                var seen = new HashSet<Texture>(ReferenceComparer<Texture>.Instance); long size = (materialTextures.Count + 2L * (fonts.Count + origins.Count)) * 16384L;
                foreach (var font in fonts.Values.Concat(origins.Keys)) if (font != null && font.material != null && font.material.mainTexture is Texture2D texture && seen.Add(texture))
                    size += 2L * texture.width * texture.height * (texture.format == TextureFormat.Alpha8 ? 1 : 16);
                return size;
            }
        }
        /// <summary>Handles an atlas texture rebuild affecting fonts created by this adapter.</summary>
        /// <param name="font">Native legacy font to observe or assign on the affected component.</param>
        private static void TextureRebuilt(Font font)
        {
            if (font == null || !origins.TryGetValue(font, out var origin) || font.material == null) return;
            var material = origin.PrivateMaterial;
            if (material != null && materialTextures.TryGetValue(material, out var before) && ReferenceEquals(material.mainTexture, before))
            {
                material.mainTexture = font.material.mainTexture; materialTextures[material] = font.material.mainTexture;
            }
        }
        /// <summary>Obtains the source- and weight-specific Unity Font without changing the game's shared font.</summary>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>Installed legacy font associated with this weight, subject to the source checks.</returns>
        /// <exception cref="System.InvalidOperationException">The required installed family is absent or the host could not create a dynamic legacy font.</exception>
        internal Font Font(TaiwanFontWeight weight)
        {
            var key = Tuple.Create(runtime.SelectedFontId, runtime.LegacyGeneration, weight);
            if (fonts.TryGetValue(key, out var cached) && cached != null) return cached;
            var font = CreateFont(weight);
            fonts.Add(key, font);
            return font;
        }
        /// <summary>Obtains a dynamic OS font, then budgets its native material and observed texture before publishing it.</summary>
        private Font CreateFont(TaiwanFontWeight weight, Font? original = null, long variantBytes = 0)
        {
            var key = Tuple.Create(runtime.SelectedFontId, runtime.LegacyGeneration, weight);
            if (runtime.RetainedResourceBytes + 32768 + variantBytes > FontTextPolicy.AtlasByteBudget) throw new InvalidOperationException("LegacyFontBudget generation=" + key.Item2 + " weight=" + weight);
            var names = UnityEngine.Font.GetOSInstalledFontNames();
            var source = runtime.FontFace(weight);
            string? family = source.Face.FamilyAliases.FirstOrDefault(alias => names.Contains(alias, StringComparer.Ordinal));
            if (family == null)
            {
                // TextCore can load a file even when the legacy OS-name API cannot
                // create the same face. Preserve precisely which identity was refused.
                var error = new InvalidOperationException("LegacyInstalledFamily");
                error.Data["expected"] = string.Join("|", source.Face.FamilyAliases);
                error.Data["observed"] = "No verified face alias matched Font.GetOSInstalledFontNames; returned names=" + names.Length;
                error.Data["source.path"] = source.SourcePath; error.Data["source.sha256"] = source.Sha256;
                error.Data["source.faceIndex"] = source.Face.Index; error.Data["source.style"] = source.Face.Style;
                error.Data["provider"] = key.Item1; error.Data["generation"] = key.Item2; error.Data["weight"] = weight;
                throw error;
            }
            var fallback = names.Contains("Microsoft JhengHei UI") ? new[] { family, "Microsoft JhengHei UI" }.Distinct(StringComparer.Ordinal).ToArray() : new[] { family };
            var font = UnityEngine.Font.CreateDynamicFontFromOSFont(fallback, FontTextPolicy.PointSize);
            if (font == null || !font.dynamic) throw new InvalidOperationException("LegacyDynamicFont");
            if (ReferenceEquals(original, font) || originalGroups.ContainsKey(font) || origins.ContainsKey(font) || fonts.Values.Any(f => ReferenceEquals(f, font)))
                throw new InvalidOperationException("LegacyPublishedFontReusedByHost id=" + font.GetInstanceID() + " source=" + key);
            try
            {
                if (!string.Equals(font.fontNames?.FirstOrDefault(), family, StringComparison.Ordinal))
                    throw new InvalidOperationException("LegacyDynamicFamilyReadback expected=" + family + " observed=" +
                        string.Join("|", font.fontNames ?? Array.Empty<string>()) + " path=" + source.SourcePath + " faceIndex=" + source.Face.Index + " sha256=" + source.Sha256);
                long textureBytes = 0;
                if (font.material != null && font.material.mainTexture is Texture2D texture &&
                    !fonts.Values.Concat(origins.Keys).Any(existing => existing != null && existing.material != null && ReferenceEquals(existing.material.mainTexture, texture)))
                    textureBytes = 2L * texture.width * texture.height * (texture.format == TextureFormat.Alpha8 ? 1 : 16);
                long used = runtime.RetainedResourceBytes;
                if (used + 32768 + variantBytes + textureBytes > FontTextPolicy.AtlasByteBudget)
                    throw new InvalidOperationException("LegacyFontAtlasBudget source=" + key + " retained=" + used + " atlas=" + textureBytes);
                font.hideFlags = HideFlags.HideAndDontSave;
                return font;
            }
            catch
            {
                try { UnityEngine.Object.Destroy(font); } catch (Exception cleanup) { diagnostics.Failure(cleanup, "LegacyFontAdapter.UnpublishedFontCleanup"); }
                throw;
            }
        }
        /// <summary>Reads the current font of supported Text or TextMesh components.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        /// <returns>Current font reference on the supported native component.</returns>
        private static Font? Read(Component component) => component is Text text ? text.font : component is TextMesh mesh ? mesh.font : null;
        /// <summary>Reads the native style used to distinguish weight and restore borrowed formatting.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        /// <returns>Current native font style of the supported component.</returns>
        private static FontStyle ReadStyle(Component component) => component is Text text ? text.fontStyle : component is TextMesh mesh ? mesh.fontStyle : FontStyle.Normal;
        /// <summary>Applies a style only on the corresponding supported native component.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        /// <param name="style">Unity legacy font style observed or assigned on that target.</param>
        private static void WriteStyle(Component component, FontStyle style) { if (component is Text text) text.fontStyle = style; else if (component is TextMesh mesh) mesh.fontStyle = style; }
        /// <summary>Resolves a rendering weight from the component's current style.</summary>
        /// <param name="font">Native legacy font to observe or assign on the affected component.</param>
        /// <param name="style">Unity legacy font style observed or assigned on that target.</param>
        /// <returns>Requested Taiwan weight inferred from the observed native style and font.</returns>
        internal static TaiwanFontWeight Weight(Font? font, FontStyle style)
        {
            if (style == FontStyle.Bold || style == FontStyle.BoldAndItalic) return TaiwanFontWeight.Bold;
            var names = font == null ? Array.Empty<string>() : font.fontNames;
            if (names.Any(n => n.IndexOf("Light", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Thin", StringComparison.OrdinalIgnoreCase) >= 0)) return TaiwanFontWeight.Light;
            if (names.Any(n => n.IndexOf("Bold", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Black", StringComparison.OrdinalIgnoreCase) >= 0)) return TaiwanFontWeight.Bold;
            return TaiwanFontWeight.Regular;
        }
        /// <summary>Assigns the selected font through the supported legacy component's native setter.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        /// <param name="font">Native legacy font to observe or assign on the affected component.</param>
        private static void Write(Component component, Font? font) { if (component is Text text) text.font = font; else if (component is TextMesh mesh) mesh.font = font; }
        /// <summary>Acquires a reversible font/material lease for an eligible legacy text component.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        internal void Apply(Component component)
        {
            if (!runtime.Active || runtime.Mutating || component == null || !runtime.Loaded(component) || !(component is Text || component is TextMesh)) return;
            if (foreign.TryGetValue(component, out _)) return;
            long generation = runtime.LegacyGeneration;
            if (ObservationFailed(component, generation)) return;
            Font? original;
            Material? nativeMaterial;
            Lease lease;
            string stage = "LegacyFontAdapter.ObserveOriginal";
            try
            {
                if (leases.TryGetValue(component, out var old))
                {
                    if (old.Restoring) { if (!Resume(old)) return; }
                    else
                    {
                        if (ReferenceEquals(Read(component), old.Font.Owned)) return;
                        foreign.GetValue(component, _ => new object()); Release(old); diagnostics.Reject(FontReject.ForeignReference); return;
                    }
                }
                original = Read(component);
                if (original == null) return;
                if (origins.TryGetValue(original, out var inherited))
                {
                    // Even an unobserved clone can carry this private font through the next disable.
                    possibleCopies = true;
                    stage = "LegacyFontAdapter.ObserveInherited";
                    var acquired = InheritedLease(component, inherited);
                    if (acquired == null) return;
                    if (inherited.Selection == runtime.SelectedFontId && inherited.Generation == generation) return;
                    Release(acquired);
                    if (leases.ContainsKey(component)) return;
                    stage = "LegacyFontAdapter.ObserveOriginal";
                    original = Read(component);
                    if (original == null || origins.ContainsKey(original)) return;
                }
                if (fonts.Values.Any(f => ReferenceEquals(f, original))) return;
                nativeMaterial = ComponentMaterial(component);
                lease = new Lease(component, original, nativeMaterial, ReadStyle(component));
            }
            catch (Exception error)
            {
                RememberObservationFailure(component, generation);
                ReportTargetFailure(error, stage, component, generation, "Publication skipped; existing references and restoration records preserved");
                return;
            }
            var renderer = lease.Renderer;
            try
            {
                var weight = Weight(original, lease.OriginalStyle);
                var source = PrepareForTarget(lease, nativeMaterial, weight);
                if (source == null || !runtime.Active) return;
                lease.Publication = source;
                var own = source.PrivateFont;
                possibleCopies = true;
                using (runtime.Mutation())
                {
                    // Publish has checked the original. Keep the attempted identity through the
                    // callback-capable setter so Release can recognize a write followed by an exception.
                    if (!lease.Font.Publish(own, () => Read(component), f => { lease.Font.Adopt(own); Write(component, f); })) return;
                    if (weight == TaiwanFontWeight.Bold && (lease.OriginalStyle == FontStyle.Normal || lease.OriginalStyle == FontStyle.Italic))
                    { lease.AppliedStyle = lease.OriginalStyle == FontStyle.Italic ? FontStyle.BoldAndItalic : FontStyle.Bold; WriteStyle(component, lease.AppliedStyle); }
                    if (renderer != null && lease.Material != null && lease.Material.Original != null)
                    {
                        var material = source.PrivateMaterial!;
                        if (!lease.Material.Publish(material, () => renderer.sharedMaterial, m => { lease.Material.Adopt(material); renderer.sharedMaterial = m; }))
                        { lease.Font.Release(() => Read(component), f => Write(component, f), f => f != null); return; }
                    }
                }
                leases.Add(component, lease); checks.Add(lease); diagnostics.Bind(component is Text ? FontTechnology.LegacyText : FontTechnology.LegacyTextMesh); runtime.Context(component, component is Text ? FontTechnology.LegacyText : FontTechnology.LegacyTextMesh);
                if (runtime.IsHintTarget(component)) runtime.HintSource(component, component is Text ? FontTechnology.LegacyText : FontTechnology.LegacyTextMesh, "BoundReference", string.Join("|", original.fontNames), string.Join("|", own.fontNames) + ";weight=" + weight + ";perGlyphFallback=UNKNOWN;TextPicSprites=Preserved");
            }
            catch (Exception hf1Error)
            {
                RememberObservationFailure(component, generation);
                ReportTargetFailure(hf1Error, "LegacyFontAdapter.Publish", component, generation, "Target publication stopped; check and restore owned fields");
                if (lease.Font.Assigned || lease.Material?.Assigned == true)
                {
                    if (!leases.ContainsKey(component)) { leases.Add(component, lease); checks.Add(lease); }
                    Release(lease);
                }
            }
        }
        /// <summary>Suppresses repeated getter calls on an unchanged failed target without declaring an outside writer.</summary>
        private bool ObservationFailed(Component target, long generation) => failedObservations.TryGetValue(target, out var prior) &&
            prior.Item1 == runtime.Epoch && prior.Item2 == generation;
        /// <summary>Stores only managed lifetime and source state, never a field value invented after a failed read.</summary>
        private void RememberObservationFailure(Component target, long generation)
        {
            failedObservations.Remove(target);
            failedObservations.Add(target, Tuple.Create(runtime.Epoch, generation));
        }
        /// <summary>Retains the primary error even if the native object disappeared or its diagnostic ID also throws.</summary>
        private void ReportTargetFailure(Exception error, string stage, Component target, long? generation, string outcome)
        {
            Exception? identityError = null;
            try { error.Data["targetId"] = Identity(target); }
            catch (Exception secondary) { identityError = secondary; error.Data["targetId"] = "unavailable"; }
            error.Data["targetType"] = target.GetType().FullName;
            error.Data["selected"] = runtime.SelectedFontId; error.Data["epoch"] = runtime.Epoch;
            error.Data["generation"] = generation?.ToString() ?? "unavailable"; error.Data["outcome"] = outcome;
            diagnostics.Failure(error, stage);
            if (identityError != null) diagnostics.Failure(identityError, stage + ".TargetIdentity");
        }
        /// <summary>Acquire a legacy font before taking any field ownership. An unavailable
        /// source is retried on a later selection, generation or weight. Actual external writes
        /// are still handled independently by ForeignWriting and the lease readbacks.</summary>
        private FontOrigin? PrepareForTarget(Lease lease, Material? nativeMaterial, TaiwanFontWeight weight)
        {
            var component = lease.Component;
            long epoch = runtime.Epoch, generation = runtime.LegacyGeneration;
            if (failedSources.TryGetValue(component, out var prior))
            {
                if (prior.Item1 == epoch && prior.Item2 == generation && prior.Item3 == weight && ReferenceEquals(prior.Item4, lease.Font.Original) &&
                    ReferenceEquals(prior.Item5, nativeMaterial) && prior.Item6 == lease.OriginalStyle) return null;
                failedSources.Remove(component);
            }
            try { return ComponentOrigin(lease, nativeMaterial, weight); }
            catch (Exception error)
            {
                failedSources.GetValue(component, _ => Tuple.Create(epoch, generation, weight, lease.Font.Original!, nativeMaterial, lease.OriginalStyle));
                error.Data["weight"] = weight;
                ReportTargetFailure(error, "LegacyFontAdapter.PrepareForTarget", component, generation,
                    "No target fields published; retry on another epoch, source generation or weight; other targets continue");
                return null;
            }
        }
        /// <summary>Yields tracked references to a verified native writer.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        internal void NativeWriting(Component component)
        { if (runtime.Mutating || component == null) return; foreign.Remove(component); failedObservations.Remove(component); if (leases.TryGetValue(component, out var lease)) Release(lease); }
        /// <summary>Preserves another writer's new font or material while retiring the previous lease.</summary>
        /// <param name="component">Native legacy Text or TextMesh whose font field is observed or leased.</param>
        internal void ForeignWriting(Component component)
        { if (runtime.Mutating || component == null) return; if (leases.TryGetValue(component, out var lease)) Release(lease); foreign.GetValue(component, _ => new object()); diagnostics.Reject(FontReject.ForeignReference); }
        /// <summary>Restores only fields whose current values still match the lease and records incomplete cleanup for retry.</summary>
        /// <param name="lease">Recorded original and published references for this component.</param>
        /// <remarks>Respect a later font or material writer. The ledger remains pending when an original reference cannot be safely restored.</remarks>
        private void Release(Lease lease)
        {
            lease.Restoring = true;
            if (lease.Component == null) { Remove(lease); return; }
            try
            {
                using (runtime.Mutation())
                {
                    var renderer = lease.Renderer != null && ReferenceEquals(lease.Renderer, lease.Component.GetComponent<Renderer>()) ? lease.Renderer : null;
                    bool font = lease.Font.Release(() => Read(lease.Component), f => Write(lease.Component, f), f => f != null);
                    if (ReadStyle(lease.Component) == lease.AppliedStyle && ReferenceEquals(Read(lease.Component), lease.Font.Original)) WriteStyle(lease.Component, lease.OriginalStyle);
                    bool material = renderer == null || lease.Material?.Release(() => renderer.sharedMaterial, m => renderer.sharedMaterial = m, m => m != null) != false;
                    if (!font || !material)
                    {
                        string state = "fontRestored=" + font + " materialRestored=" + material + " expectedFont=" + Identity(lease.Font.Original) +
                            " currentFont=" + Identity(Read(lease.Component)) + " expectedMaterial=" + Identity(lease.Material?.Original) +
                            " currentMaterial=" + Identity(ComponentMaterial(lease.Component));
                        if (lease.RestoreFailure != state)
                        {
                            lease.RestoreFailure = state;
                            var error = new InvalidOperationException("LegacyRestorePending " + state);
                            error.Data["target"] = lease.Component.GetInstanceID(); error.Data["type"] = lease.Component.GetType().FullName;
                            error.Data["outcome"] = "Unrestored fields retained for retry; independent targets continue";
                            diagnostics.Failure(error, "LegacyFontAdapter.Release");
                        }
                        diagnostics.Reject(FontReject.DeferredRestore); return;
                    }
                }
                Remove(lease); diagnostics.Restore(lease.Component is Text ? FontTechnology.LegacyText : FontTechnology.LegacyTextMesh);
                foreach (var origin in lease.Origins) diagnostics.Restore(origin);
            }
            catch (Exception hf1Error) { diagnostics.Failure(hf1Error, "LegacyFontAdapter"); diagnostics.Reject(FontReject.DeferredRestore); }
        }
        /// <summary>Removes the same managed lease only, including destroyed Unity wrappers and reentrant replacements.</summary>
        private static void Remove(Lease lease)
        {
            if (leases.TryGetValue(lease.Component, out var current) && ReferenceEquals(current, lease)) leases.Remove(lease.Component);
        }
        /// <summary>Reconciles a previously restoring lease before starting a fresh binding.</summary>
        /// <param name="lease">Recorded original and published references for this component.</param>
        /// <returns>True when pending restoration allows this target to be reconsidered safely.</returns>
        private bool Resume(Lease lease)
        {
            var component = lease.Component;
            var renderer = component is TextMesh ? component.GetComponent<Renderer>() : null;
            if ((!ReferenceEquals(Read(component), lease.Font.Original) && !ReferenceEquals(Read(component), lease.Font.Owned)) ||
                (renderer != null && lease.Material != null && !ReferenceEquals(renderer.sharedMaterial, lease.Material.Original) && !ReferenceEquals(renderer.sharedMaterial, lease.Material.Owned)))
            { foreign.GetValue(component, _ => new object()); Release(lease); diagnostics.Reject(FontReject.ForeignReference); return false; }
            Release(lease);
            return !leases.ContainsKey(component);
        }
        /// <summary>Records a positive geometry observation only when a tracked component uses the expected dynamic font.</summary>
        /// <param name="text">Native Text whose generated vertices are being checked.</param>
        /// <param name="vertices">Unity vertex helper carrying the generated legacy text mesh.</param>
        internal void Mesh(Text text, VertexHelper vertices)
        {
            if (runtime.Active && text != null && vertices.currentVertCount > 0 && Bound(text)) { diagnostics.Mesh(FontTechnology.LegacyText); if (leases.TryGetValue(text, out var lease)) foreach (var origin in lease.Origins) diagnostics.Mesh(origin); }
        }
        /// <summary>Attempts to release all known legacy leases without dropping failed restorations.</summary>
        internal void RestoreAll()
        {
            if (possibleCopies)
            {
                possibleCopies = false;
                try { TaiwanTextRegistry.VisitLegacyCopies(RestoreInheritedOnEnable); }
                catch (Exception error) { possibleCopies = true; diagnostics.Failure(error, "LegacyFontAdapter.RestoreSceneCopies"); }
            }
            foreach (var lease in leases.Values.ToArray()) Release(lease);
        }
        /// <summary>Scans a bounded group of legacy leases for external mutations, valid geometry and pending restores.</summary>
        internal void Tick()
        {
            checks.Run(128, lease =>
            {
                var id = lease.Component;
                if (!leases.TryGetValue(id, out var current) || !ReferenceEquals(lease, current)) return;
                if (!runtime.Active || lease.Component == null || !runtime.Loaded(lease.Component) || lease.Restoring)
                {
                    if (runtime.Active && lease.Component != null && runtime.Loaded(lease.Component))
                    { if (Resume(lease)) Apply(lease.Component); }
                    else Release(lease);
                    // A failed release still owns references and must remain scheduled.
                    if (leases.ContainsKey(id)) checks.Add(lease);
                    return;
                }
                if (!ReferenceEquals(Read(lease.Component), lease.Font.Owned)) { foreign.GetValue(lease.Component, _ => new object()); Release(lease); diagnostics.Reject(FontReject.ForeignReference); return; }
                if (lease.Component is TextMesh mesh)
                {
                    var renderer = mesh.GetComponent<Renderer>(); var geometry = mesh.GetComponent<MeshFilter>();
                    if (renderer != null && lease.Material?.Assigned == true && ReferenceEquals(renderer.sharedMaterial, lease.Material.Owned))
                    {
                        if (materialTextures.TryGetValue(lease.Material.Owned!, out var before) && !ReferenceEquals(lease.Material.Owned!.mainTexture, before))
                        {
                            var error = new InvalidOperationException("LegacyOwnedMaterialTextureChanged"); error.Data["targetId"] = lease.Component.GetInstanceID();
                            error.Data["expected.textureId"] = before == null ? "null" : before.GetInstanceID().ToString();
                            error.Data["observed.textureId"] = lease.Material.Owned.mainTexture == null ? "null" : lease.Material.Owned.mainTexture.GetInstanceID().ToString();
                            error.Data["outcome"] = "Only affected Legacy lease retired; other targets and TMP preserved";
                            diagnostics.Failure(error, "LegacyFontAdapter.MaterialOwnership"); diagnostics.Reject(FontReject.ForeignReference); foreign.GetValue(lease.Component, _ => new object()); Release(lease); return;
                        }
                        if (!ReferenceEquals(lease.Material.Owned!.mainTexture, mesh.font.material.mainTexture)) TextureRebuilt(mesh.font);
                        if (geometry != null && geometry.sharedMesh != null && geometry.sharedMesh.vertexCount > 0) { diagnostics.Mesh(FontTechnology.LegacyTextMesh); foreach (var origin in lease.Origins) diagnostics.Mesh(origin); }
                    }
                    else if (renderer != null && lease.Material?.Assigned == true) { foreign.GetValue(mesh, _ => new object()); Release(lease); diagnostics.Reject(FontReject.ForeignReference); return; }
                }
                checks.Add(lease);
            });
        }
    }
}
