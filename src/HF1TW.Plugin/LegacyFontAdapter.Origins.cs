using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UI;

namespace HF1TW.Plugin
{
    /// <summary>Recovers the exact source of inherited component fonts without borrowing another target's lease.</summary>
    internal sealed partial class LegacyFontAdapter
    {
        /// <summary>Immutable native and published field identities for one component-font group.</summary>
        private sealed class FontOrigin
        {
            /// <summary>Catalog selection and generation that acquired this OS font.</summary>
            internal readonly string Selection;
            internal readonly long Generation;
            /// <summary>Weight used when the factory selected the installed face.</summary>
            internal readonly TaiwanFontWeight Weight;
            /// <summary>Component kind and renderer presence participating in the original material dependency.</summary>
            internal readonly bool IsMesh, HasRenderer;
            /// <summary>Original and published font references retained as long as a copy could inherit them.</summary>
            internal readonly Font OriginalFont, PrivateFont;
            /// <summary>UI material or renderer preset, plus the private mesh material when the renderer used one.</summary>
            internal readonly Material? OriginalMaterial, PrivateMaterial;
            /// <summary>Styles observed before and required after publication.</summary>
            internal readonly FontStyle OriginalStyle, AppliedStyle;

            /// <summary>Binds the entire native tuple before publishing the first field to a component.</summary>
            internal FontOrigin(TaiwanFontRuntime runtime, Lease lease, Material? material, Font font, Material? variant, TaiwanFontWeight weight)
            {
                Selection = runtime.SelectedFontId; Generation = runtime.LegacyGeneration; Weight = weight;
                IsMesh = lease.Component is TextMesh; HasRenderer = lease.Renderer != null; OriginalFont = lease.Font.Original!;
                OriginalMaterial = material; PrivateFont = font; PrivateMaterial = variant; OriginalStyle = lease.OriginalStyle;
                AppliedStyle = weight != TaiwanFontWeight.Bold ? OriginalStyle : OriginalStyle == FontStyle.Normal ? FontStyle.Bold :
                    OriginalStyle == FontStyle.Italic ? FontStyle.BoldAndItalic : OriginalStyle;
            }

            /// <summary>Compares CLR identities and style within the bucket for this original font.</summary>
            internal bool Matches(TaiwanFontRuntime runtime, Lease lease, Material? material, TaiwanFontWeight weight) =>
                Generation == runtime.LegacyGeneration && Selection == runtime.SelectedFontId && Weight == weight &&
                IsMesh == (lease.Component is TextMesh) && HasRenderer == (lease.Renderer != null) &&
                ReferenceEquals(OriginalMaterial, material) && OriginalStyle == lease.OriginalStyle && PrivateFont != null &&
                (ReferenceEquals(PrivateMaterial, null) || PrivateMaterial != null);
        }

        /// <summary>Only published component fonts carry recoverable source tuples. IMGUI fonts remain separate.</summary>
        private static readonly Dictionary<Font, FontOrigin> origins = new Dictionary<Font, FontOrigin>(ReferenceComparer<Font>.Instance);
        /// <summary>Groups with the same native face permit reuse without scanning unrelated original fonts.</summary>
        private static readonly Dictionary<Font, List<FontOrigin>> originalGroups = new Dictionary<Font, List<FontOrigin>>(ReferenceComparer<Font>.Instance);
        /// <summary>Once a component receives a private field, not-yet-observed clones may exist in any loaded scene.</summary>
        private static bool possibleCopies;
        /// <summary>Coalesces an unchanged refusal on a live clone while allowing changed field observations.</summary>
        private readonly ConditionalWeakTable<Component, Tuple<FontOrigin, Material?, FontStyle, string>> unresolved =
            new ConditionalWeakTable<Component, Tuple<FontOrigin, Material?, FontStyle, string>>();

        /// <summary>Reads the dependent material on this component without instantiating a renderer material.</summary>
        private static Material? ComponentMaterial(Component component) => component is Text text ? text.material : component.GetComponent<Renderer>()?.sharedMaterial;

        /// <summary>Checks live component, owned font, dependent material and style before reporting a complete preview.</summary>
        private static bool IsBound(Lease lease)
        {
            var origin = lease.Publication;
            if (lease.Component == null || lease.Restoring || origin == null || origin.PrivateFont == null || origin.OriginalFont == null ||
                !ReferenceEquals(Read(lease.Component), origin.PrivateFont) || ReadStyle(lease.Component) != origin.AppliedStyle) return false;
            return (!origin.HasRenderer || lease.Renderer != null && ReferenceEquals(lease.Component.GetComponent<Renderer>(), lease.Renderer)) &&
                ReferenceEquals(ComponentMaterial(lease.Component), origin.PrivateMaterial ?? origin.OriginalMaterial);
        }
        /// <summary>Builds one source group and reserves its observed font, material and atlas before any target sees it.</summary>
        private FontOrigin ComponentOrigin(Lease lease, Material? nativeMaterial, TaiwanFontWeight weight)
        {
            var native = lease.Font.Original!;
            if (originalGroups.TryGetValue(native, out var list))
            {
                var match = list.FirstOrDefault(item => item.Matches(runtime, lease, nativeMaterial, weight));
                if (match != null) return match;
            }
            bool needsVariant = lease.Renderer != null && nativeMaterial != null;
            var font = CreateFont(weight, native, needsVariant ? 16384 : 0);
            Material? variant = null;
            try
            {
                if (needsVariant)
                {
                    variant = new Material(nativeMaterial!) { name = "HF1TW.TaiwanFont.LegacyMaterial", hideFlags = HideFlags.HideAndDontSave };
                    variant.mainTexture = font.material.mainTexture;
                }
                var origin = new FontOrigin(runtime, lease, nativeMaterial, font, variant, weight);
                if (list == null) originalGroups.Add(native, list = new List<FontOrigin>());
                origins.Add(font, origin); list.Add(origin);
                if (variant != null) materialTextures.Add(variant, variant.mainTexture);
                return origin;
            }
            catch
            {
                // The factory has not exposed any of these references to a component.
                if (origins.TryGetValue(font, out var draft)) { origins.Remove(font); list?.Remove(draft); }
                if (variant != null)
                {
                    materialTextures.Remove(variant);
                    try { UnityEngine.Object.Destroy(variant); } catch (Exception error) { diagnostics.Failure(error, "LegacyFontAdapter.UnpublishedMaterialCleanup"); }
                }
                try { UnityEngine.Object.Destroy(font); } catch (Exception error) { diagnostics.Failure(error, "LegacyFontAdapter.UnpublishedFontCleanup"); }
                throw;
            }
        }

        /// <summary>Verifies every dependent field on the copy before recording its own, independently restorable lease.</summary>
        private Lease? InheritedLease(Component target, FontOrigin origin)
        {
            var material = ComponentMaterial(target); var style = ReadStyle(target);
            var renderer = target is TextMesh ? target.GetComponent<Renderer>() : null;
            string? reason = origin.OriginalFont == null ? "OriginalFontDestroyed" :
                !ReferenceEquals(origin.OriginalMaterial, null) && origin.OriginalMaterial == null ? "OriginalMaterialDestroyed" :
                (target is TextMesh) != origin.IsMesh || (renderer != null) != origin.HasRenderer ? "ComponentKindChanged" :
                style != origin.AppliedStyle ? "StyleChanged" :
                !ReferenceEquals(material, origin.PrivateMaterial ?? origin.OriginalMaterial) ? "MaterialChanged" :
                !ReferenceEquals(origin.PrivateMaterial, null) && (origin.PrivateMaterial == null ||
                    !materialTextures.TryGetValue(origin.PrivateMaterial, out var texture) || !ReferenceEquals(texture, origin.PrivateMaterial.mainTexture)) ? "PublishedMaterialChanged" : null;
            if (reason != null)
            {
                if (!unresolved.TryGetValue(target, out var prior) || !ReferenceEquals(prior.Item1, origin) ||
                    !ReferenceEquals(prior.Item2, material) || prior.Item3 != style || prior.Item4 != reason)
                {
                    unresolved.Remove(target); unresolved.Add(target, Tuple.Create(origin, material, style, reason));
                    diagnostics.DeferInherited(target.GetInstanceID(), reason, origin.PrivateFont.GetInstanceID(), origin.OriginalFont != null,
                        ReferenceEquals(origin.OriginalMaterial, null) || origin.OriginalMaterial != null,
                        ReferenceEquals(material, origin.PrivateMaterial ?? origin.OriginalMaterial), "type=" + target.GetType().FullName +
                        " source=" + origin.Selection + " generation=" + origin.Generation + " originalFont=" + Identity(origin.OriginalFont) +
                        " publishedFont=" + Identity(origin.PrivateFont) + " expectedMaterial=" + Identity(origin.PrivateMaterial ?? origin.OriginalMaterial) +
                        " observedMaterial=" + Identity(material) + " expectedStyle=" + origin.AppliedStyle + " observedStyle=" + style +
                        " reason=" + reason + " outcome=FieldsPreserved");
                }
                return null;
            }
            unresolved.Remove(target);
            var lease = new Lease(target, origin.OriginalFont!, origin.OriginalMaterial, origin.OriginalStyle) { AppliedStyle = origin.AppliedStyle, Publication = origin };
            lease.Font.Adopt(origin.PrivateFont);
            if (origin.PrivateMaterial != null) lease.Material!.Adopt(origin.PrivateMaterial);
            leases.Add(target, lease); checks.Add(lease);
            diagnostics.Bind(origin.IsMesh ? FontTechnology.LegacyTextMesh : FontTechnology.LegacyText);
            return lease;
        }
        /// <summary>Describes the available native identity without querying a destroyed object.</summary>
        private static string Identity(UnityEngine.Object? item) => ReferenceEquals(item, null) ? "null" : item == null ? "destroyed" : item.GetInstanceID().ToString();

        /// <summary>Returns verified inherited fields during a disable, language departure, scene search or late enable.</summary>
        internal void RestoreInheritedOnEnable(Component target)
        {
            if (target == null || runtime.Mutating || leases.ContainsKey(target) || foreign.TryGetValue(target, out _)) return;
            FontOrigin? origin = null;
            try
            {
                var font = Read(target);
                if (font == null || !origins.TryGetValue(font, out origin)) return;
                var lease = InheritedLease(target, origin);
                if (lease != null) Release(lease);
                else possibleCopies = true;
            }
            catch (Exception error)
            {
                possibleCopies = true;
                ReportTargetFailure(error, "LegacyFontAdapter.RestoreInherited", target, origin?.Generation,
                    "Copy fields preserved for a later restoration boundary; scene traversal continues");
            }
        }
    }
}
