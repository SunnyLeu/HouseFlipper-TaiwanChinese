using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace HF1TW.Plugin
{
    /// <summary>Distinguishes a prepared glyph, an intentional native fallback and a failed preparation.</summary>
    internal enum FontGlyphStatus
    {
        /// <summary>The selected or designated fallback face supplied a valid private glyph.</summary>
        Ready,
        /// <summary>Neither supported source supplied this scalar; preserve native rendering.</summary>
        Native,
        /// <summary>Preparation encountered a real source, packing or lookup error.</summary>
        Failed
    }
    // Glyph pages are shared by material variants; no borrowed atlas, font table or material is edited.
    /// <summary>Owns source-specific private atlases, TMP variants and material families over verified installed font faces.</summary>
    internal sealed class TaiwanFontAssets
    {
        /// <summary>Private atlas page, its verified source face, packed glyph ranges and owned TMP variants.</summary>
        private sealed class Page
        {
            /// <summary>Installed font file and face that supplied this page's glyphs.</summary>
            internal readonly InstalledFontFace Source;
            /// <summary>Private atlas texture used by this page's material variants.</summary>
            internal readonly Texture2D Texture;
            /// <summary>Font-engine metrics obtained after loading the installed face at the requested point size.</summary>
            internal readonly FaceInfo Face;
            /// <summary>Remaining packing rectangles in this fixed-size atlas.</summary>
            internal readonly List<GlyphRect> Free = new List<GlyphRect> { new GlyphRect(0, 0, FontTextPolicy.AtlasSize - 1, FontTextPolicy.AtlasSize - 1) };
            /// <summary>Occupied atlas rectangles; subsequent additions must preserve published positions.</summary>
            internal readonly List<GlyphRect> Used = new List<GlyphRect>();
            /// <summary>Glyphs packed into this page, indexed by the original native glyph ID.</summary>
            internal readonly Dictionary<uint, Glyph> Glyphs = new Dictionary<uint, Glyph>();
            /// <summary>Mappings from actual Unicode scalars to their source glyph IDs.</summary>
            internal readonly Dictionary<uint, uint> Characters = new Dictionary<uint, uint>();
            /// <summary>TMP font assets backed by this page and a particular material preset identity.</summary>
            internal readonly Dictionary<int, TMP_FontAsset> Variants = new Dictionary<int, TMP_FontAsset>();
            /// <summary>Last native atlas packing result, separately observable from a missing glyph.</summary>
            internal bool? LastPackSucceeded;
            /// <summary>Associates a private atlas texture with the verified installed face, packing rectangles and glyph/character maps.</summary>
            /// <param name="source">Installed face that supplied the atlas glyphs and font-engine metrics.</param>
            /// <param name="texture">Private atlas texture backing this page.</param>
            /// <param name="face">Live font-engine metrics captured when the page was created.</param>
            internal Page(InstalledFontFace source, Texture2D texture, FaceInfo face) { Source = source; Texture = texture; Face = face; }
        }
        /// <summary>Private material recipe and weight roots that preserve one native preset's styling.</summary>
        private sealed class Family
        {
            /// <summary>Private copy of the native recipe from which this family constructs its page variants.</summary>
            internal readonly Material Preset;
            /// <summary>Primary font asset for each published weight belonging to this material family.</summary>
            internal readonly Dictionary<TaiwanFontWeight, TMP_FontAsset> Roots = new Dictionary<TaiwanFontWeight, TMP_FontAsset>();
            /// <summary>Serialized roots for labels with the same live native font/material pair. Weak-table keys
            /// use managed reference identity even when Unity destroys an object and recycles its instance ID.</summary>
            internal readonly ConditionalWeakTable<TMP_FontAsset, ConditionalWeakTable<Material, TMP_FontAsset>> LabelRoots =
                new ConditionalWeakTable<TMP_FontAsset, ConditionalWeakTable<Material, TMP_FontAsset>>();
            /// <summary>Shared alternate faces for all label roots. Updated only after native weight-table publication succeeds.</summary>
            internal readonly TMP_FontWeightPair[] LabelWeights = new TMP_FontWeightPair[10];
            /// <summary>Retains a native material as the recipe for private weight-specific TMP roots.</summary>
            /// <param name="preset">Native material supplying the private variants' shader and styling.</param>
            internal Family(Material preset) { Preset = preset; }
        }
        /// <summary>Provider that resolves the selected family and the permitted installed fallback.</summary>
        private readonly JhengHeiFontSource sources;
        /// <summary>The immutable Regular face snapshot used to establish this provider's identity.</summary>
        internal JhengHeiFontSource Source => sources;
        /// <summary>Current session's context supplier; isolated providers without a logger still function.</summary>
        private Func<string, string, InstalledFontFace, TaiwanFontAssets?, FontNativeTrace?>? traceFactory;
        /// <summary>Process-local generations distinguish providers even when their selected source ID is unchanged.</summary>
        private static long nextGeneration;
        /// <summary>Managed identity of this provider, allocated before any native construction steps.</summary>
        internal long Generation { get; } = System.Threading.Interlocked.Increment(ref nextGeneration);
        /// <summary>True while this provider owns its synchronous glyph preparation scope.</summary>
        internal bool Preparing => busy;
        /// <summary>Counts actual grouped face loads; already prepared glyphs never advance this sequence.</summary>
        private long batchSequence;
        /// <summary>Private atlas pages retained in publication order, including earlier pages still used by native renderers.</summary>
        private readonly List<Page> pages = new List<Page>();
        /// <summary>Material families indexed by their exact visual recipe.</summary>
        private readonly Dictionary<string, Family> families = new Dictionary<string, Family>(StringComparer.Ordinal);
        /// <summary>Conservative base estimate for a private TMP variant or retained material recipe.</summary>
        private const long PrivateObjectEstimate = 16384L;
        /// <summary>Per-asset managed/native storage estimates used for publication budgeting.</summary>
        private readonly Dictionary<TMP_FontAsset, long> variantEstimates = new Dictionary<TMP_FontAsset, long>(ReferenceComparer<TMP_FontAsset>.Instance);
        /// <summary>Total estimated storage committed to page/label lookups, retained recipes and failed releases.</summary>
        private long variantBytes;
        /// <summary>Unity objects created by this source and eligible for cleanup only before publication.</summary>
        private readonly List<Object> owned = new List<Object>();
        /// <summary>Describes the provider of a private font even after a player switches providers.
        /// Only label roots have an exact native pair. Canonical rendering variants and fixed attribution
        /// roots have no label origin and cannot authorize reconstructing an unknown clone.</summary>
        internal sealed class Origin
        {
            /// <summary>Provider whose atlas, glyph lookups and material are referenced by this font.</summary>
            internal readonly TaiwanFontAssets Provider;
            /// <summary>Native font before substitution, or null for a rendering-only root.</summary>
            internal readonly TMP_FontAsset? Font;
            /// <summary>Native preset to restore, independent of the material used to construct the rendering recipe.</summary>
            internal readonly Material? Material;
            /// <summary>Exact private material installed with this font; sharing its texture alone conveys no ownership.</summary>
            internal readonly Material PublishedMaterial;
            /// <summary>Native IDs captured while live, retained solely for diagnostics after destruction.</summary>
            internal readonly int? NativeFontId, NativeMaterialId;
            /// <summary>Captures only resource identity. Per-label TMP caches stay on their respective leases.</summary>
            /// <param name="provider">Provider retaining these published resources.</param>
            /// <param name="published">Private material on this root when created.</param>
            /// <param name="font">Native font for a cloneable label, if applicable.</param>
            /// <param name="material">Native material paired with that font.</param>
            internal Origin(TaiwanFontAssets provider, Material published, TMP_FontAsset? font, Material? material)
            {
                Provider = provider; PublishedMaterial = published; Font = font; Material = material;
                NativeFontId = font?.GetInstanceID(); NativeMaterialId = material?.GetInstanceID();
            }
        }
        /// <summary>Reference-keyed provenance follows a private font to a new label without extending an obsolete provider's lifetime on its own.</summary>
        private static readonly ConditionalWeakTable<TMP_FontAsset, Origin> origins = new ConditionalWeakTable<TMP_FontAsset, Origin>();
        /// <summary>Private materials used to validate mesh and restoration references.</summary>
        private readonly HashSet<Material> materials = new HashSet<Material>(ReferenceComparer<Material>.Instance);
        /// <summary>Per-weight scalars prepared with an actual privately packed glyph.</summary>
        private readonly Dictionary<TaiwanFontWeight, HashSet<uint>> ready = new Dictionary<TaiwanFontWeight, HashSet<uint>>();
        /// <summary>Per-weight scalars returned to native rendering after the applicable local faces lack a usable glyph.</summary>
        private readonly Dictionary<TaiwanFontWeight, HashSet<uint>> native = new Dictionary<TaiwanFontWeight, HashSet<uint>>();
        /// <summary>Atlas page containing a prepared scalar for a specific rendering weight.</summary>
        private readonly Dictionary<TaiwanFontWeight, Dictionary<uint, Page>> glyphPages = new Dictionary<TaiwanFontWeight, Dictionary<uint, Page>>();
        /// <summary>Resolves the preset family responsible for a currently published private font.</summary>
        private readonly Dictionary<TMP_FontAsset, Family> fontFamilies = new Dictionary<TMP_FontAsset, Family>(ReferenceComparer<TMP_FontAsset>.Instance);
        /// <summary>Identifies the private page backing a given TMP font asset.</summary>
        private readonly Dictionary<TMP_FontAsset, Page> fontPages = new Dictionary<TMP_FontAsset, Page>(ReferenceComparer<TMP_FontAsset>.Instance);
        /// <summary>Tracks glyph use by a particular private variant for subsequent lookup updates.</summary>
        private readonly Dictionary<TMP_FontAsset, HashSet<uint>> variantDemands = new Dictionary<TMP_FontAsset, HashSet<uint>>(ReferenceComparer<TMP_FontAsset>.Instance);
        /// <summary>Callback for categorizing real preparation refusals without changing player settings.</summary>
        private Action<FontReject> reject;
        /// <summary>Distinct scalars requested for optional incremental preparation.</summary>
        private readonly HashSet<uint> foundation = new HashSet<uint>(FontTextPolicy.Foundation());
        /// <summary>Tracks cursor and weight across successive bounded corpus warm-up calls.</summary>
        private int warmWeight, warmIndex;
        /// <summary>Marks optional warm-up failure separately from on-demand label rendering.</summary>
        private bool warmFailed;
        /// <summary>Stable ordered snapshot of the current warm-up demand.</summary>
        private uint[] warm = Array.Empty<uint>();
        /// <summary>Prevents recursive mutation of shared private font-engine packing state.</summary>
        private bool busy;
        /// <summary>Observes the estimate of other retained sources when enforcing the shared allocation budget.</summary>
        private readonly Func<long>? otherBytes;
        /// <summary>Original most recent preparation exception used for source/target diagnostics.</summary>
        internal Exception? LastFailure { get; private set; }
        /// <summary>Number of recorded native fallbacks over the tracked weight sets.</summary>
        internal int NativeGlyphCount => native.Values.Sum(values => values.Count);
        /// <summary>Once set, external Unity objects may hold private assets and unconditional destruction is unsafe.</summary>
        internal bool Published { get; private set; }
        /// <summary>Storage estimate of the allocated private atlas pages.</summary>
        internal long AtlasBytes { get; private set; }
        /// <summary>Combined source, page and variant estimate used by the coordinator's budget.</summary>
        internal long EstimatedBytes => AtlasBytes + variantBytes;
        /// <summary>Charge only objects still in the private destruction ledger after a failed cleanup.
        /// Page storage uses the known allocation recipe without reading a destroyed Unity object.</summary>
        internal long PendingAllocationBytes => owned.Sum(item => item is Texture2D
            ? 2L * FontTextPolicy.AtlasSize * FontTextPolicy.AtlasSize
            : item is TMP_FontAsset font && variantEstimates.TryGetValue(font, out var bytes) ? Math.Max(bytes, PrivateObjectEstimate) : PrivateObjectEstimate);
        /// <summary>Number of private atlas pages created for this source.</summary>
        internal int PageCount => pages.Count;
        /// <summary>Total glyph placements recorded by the private atlas pages.</summary>
        internal int GlyphCount => ready.Values.Sum(x => x.Count);
        /// <summary>Reports completion of optional foundation preparation, independently of individual live glyph readiness.</summary>
        internal bool FoundationReady => warmWeight == 3 && !warmFailed;
        /// <summary>Obtains the prepared installed face used by the requested rendering weight.</summary>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>Verified face chosen for the requested rendering weight.</returns>
        internal InstalledFontFace SourceFace(TaiwanFontWeight weight) => sources.PrimaryFace(weight);
        /// <summary>Number of distinct scalars requested for the foundation.</summary>
        internal int RequiredCount => foundation.Count;
        /// <summary>Installed faces actually prepared for the selected source; optional absent weights are not claimed.</summary>
        internal IEnumerable<InstalledFontFace> PrimarySources => sources.Primary;
        /// <summary>Connects asset rejection counts to the active coordinator without changing rendering outcomes.</summary>
        /// <param name="report">Sink for new source-preparation rejection categories.</param>
        internal void Reporter(Action<FontReject> report, Func<string, string, InstalledFontFace, TaiwanFontAssets?, FontNativeTrace?>? trace = null) { reject = report; traceFactory = trace; }
        /// <summary>Initializes private glyph state for an installed source. Assets acquire publication lifetime only when handed to a renderer.</summary>
        /// <param name="reject">Receives the category of a rejected preparation or target.</param>
        /// <param name="fontId">Stable ordinal identifier of the selected installed font.</param>
        /// <param name="preparedSource">Previously verified source to reuse when constructing private assets.</param>
        /// <param name="otherBytes">Reads the estimated bytes retained by other sources for the shared resource budget.</param>
        /// <exception cref="System.InvalidOperationException">The native font engine cannot initialize or the shared initial glyph set cannot be prepared.</exception>
        /// <param name="trace">Session-bound observer for cold native operations and private asset publication.</param>
        internal TaiwanFontAssets(Action<FontReject> reject, string fontId = "jhenghei-ui", JhengHeiFontSource? preparedSource = null, Func<long>? otherBytes = null, Func<string, string, InstalledFontFace, TaiwanFontAssets?, FontNativeTrace?>? trace = null)
        {
            this.reject = reject; this.otherBytes = otherBytes; traceFactory = trace;
            sources = preparedSource ?? new JhengHeiFontSource(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), fontId: fontId, installedFace: InstalledFace);
            try
            {
                foreach (TaiwanFontWeight weight in Enum.GetValues(typeof(TaiwanFontWeight))) { ready.Add(weight, new HashSet<uint>()); native.Add(weight, new HashSet<uint>()); glyphPages.Add(weight, new Dictionary<uint, Page>()); }
                Initialize(Trace("Atlas.Foundation", sources.PrimaryFace(TaiwanFontWeight.Regular)));
                if (!Ensure(new uint[] { 32, 95, 0x2026, 0x81fa }, TaiwanFontWeight.Regular)) throw new InvalidOperationException("FontInitialGlyphs", LastFailure);
            }
            catch (Exception hf1Error)
            {
                HF1TW.Core.DebugSafeException.ReportLocal(hf1Error, "TaiwanFontAssets");
                try { DestroyUnpublished(); }
                catch (Exception cleanup)
                {
                    TaiwanFontRuntime.RetainUnpublishedCleanup(this);
                    hf1Error.Data["constructorCleanup"] = cleanup.ToString();
                    HF1TW.Core.DebugSafeException.ReportLocal(cleanup, "TaiwanFontAssets.ConstructorCleanup");
                }
                throw;
            }
        }
        /// <summary>Resolves the exact static native font-engine overload used by the atlas builder.</summary>
        /// <param name="name">Exact font-engine method or TMP property name to bind.</param>
        /// <param name="args">Native parameter types of the required static font-engine overload.</param>
        /// <returns>Exact matching static native FontEngine overload.</returns>
        /// <exception cref="System.MissingMethodException">The exact native overload is unavailable in this host.</exception>
        private static MethodInfo Engine(string name, params Type[] args) => typeof(FontEngine).GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, args, null) ?? throw new MissingMethodException(name);
        /// <summary>Returns the Regular face's installed path when available.</summary>
        /// <param name="family">Installed native family name passed to the platform font lookup.</param>
        /// <returns>Installed Regular face path, or null for a negative lookup.</returns>
        internal static string? RegisteredPath(string family)
            => InstalledFace(family, "Regular")?.Path;
        /// <summary>Locates a specific installed family/style and resolves the matching face index.</summary>
        /// <param name="family">Installed native family name passed to the platform font lookup.</param>
        /// <param name="style">Native style name paired with the installed family lookup.</param>
        /// <returns>Observed path and face index, or null when neither source found an installation.</returns>
        /// <exception cref="System.InvalidOperationException">An affirmative system-font lookup lacks a usable path or face index.</exception>
        internal static InstalledFontLocation? InstalledFace(string family, string style)
        {
            var type = typeof(FontEngine).Assembly.GetType("UnityEngine.TextCore.LowLevel.FontReference", true)!;
            object[] args = { family, style, null! };
            if (!(bool)Engine("TryGetSystemFontReference", typeof(string), typeof(string), type.MakeByRefType()).Invoke(null, args)!) return WindowsInstalledFontLookup.Find(family, style);
            string? path = type.GetField("filePath", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(args[2]) as string;
            var index = type.GetField("faceIndex", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(args[2]);
            if (string.IsNullOrWhiteSpace(path) || !(index is int face) || face < 0) throw new InvalidOperationException("InstalledFontReferenceIncomplete family=" + family + " style=" + style);
            return new InstalledFontLocation(path!, face);
        }
        /// <summary>Validates native loading and identity readback of an actual installed face.</summary>
        /// <param name="source">Installed face that supplied the atlas glyphs and font-engine metrics.</param>
        /// <exception cref="System.InvalidOperationException">The font engine refuses the face or the observed native identity differs from the source.</exception>
        /// <param name="trace">Optional low-frequency boundary observer.</param>
        internal static void VerifyInstalledFace(InstalledFontFace source, FontNativeTrace? trace = null)
        {
            // Authenticate the actual file that TextCore will open. Deny replacement and writes
            // only for this synchronous load/readback; do not lock a user's installed font for
            // the lifetime of a catalog entry or expose a transient managed buffer to this probe.
            using (var guard = File.Open(source.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var hash = SHA256.Create())
            {
                string observed = BitConverter.ToString(hash.ComputeHash(guard)).Replace("-", "").ToLowerInvariant();
                if (observed != source.Sha256)
                    throw new IOException("FontCatalogFileChanged path=" + source.SourcePath + " expected=" + source.Sha256 + " observed=" + observed);
                Initialize(trace);
                var result = trace == null ? FontEngine.LoadFontFace(source.SourcePath, FontTextPolicy.PointSize, source.Face.Index) :
                    trace.Call("LoadFontFace.File", () => FontEngine.LoadFontFace(source.SourcePath, FontTextPolicy.PointSize, source.Face.Index), e => e.ToString(), e => e == FontEngineError.Success);
                ReadLoadedFace(source, result, trace);
            }
        }

        /// <summary>Trace initialization at real provider or catalog boundaries only.</summary>
        private static void Initialize(FontNativeTrace? trace)
        {
            var init = trace == null ? FontEngine.InitializeFontEngine() :
                trace.Call("InitializeFontEngine", FontEngine.InitializeFontEngine, e => e.ToString(), e => e == FontEngineError.Success);
            if (init != FontEngineError.Success) throw new InvalidOperationException("FontEngineInitialization observed=" + init);
        }

        /// <summary>Take a fresh action/selection snapshot at the actual operation boundary.</summary>
        private FontNativeTrace? Trace(string purpose, InstalledFontFace source) => traceFactory?.Invoke(purpose, sources.FontId, source, this);
        /// <summary>Writes the required TMP asset member on a module-owned object.</summary>
        /// <param name="asset">Module-owned TMP font asset to configure.</param>
        /// <param name="name">Exact font-engine method or TMP property name to bind.</param>
        /// <param name="value">Property value to write to the owned TMP asset.</param>
        /// <exception cref="System.MissingMemberException">The expected TMP asset property does not exist.</exception>
        private static void Set(TMP_FontAsset asset, string name, object value)
        {
            var p = typeof(TMP_FontAsset).GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ?? throw new MissingMemberException(name);
            p.SetValue(asset, value, null);
        }
        /// <summary>Registers a newly allocated Unity object for unpublished rollback or conservative retention after publication.</summary>
        /// <typeparam name="T">Unity object type created and owned by this source.</typeparam>
        /// <param name="value">New private Unity object being added to this source's ownership ledger.</param>
        /// <returns>The supplied private object after registering its lifetime.</returns>
        private T Own<T>(T value) where T : Object { owned.Add(value); value.hideFlags = HideFlags.HideAndDontSave; return value; }
        /// <summary>Tests membership in this source's registered private TMP variants.</summary>
        /// <param name="value">Font reference observed on a renderer or in a TMP cache.</param>
        /// <returns>True for a live variant in the private font set; false for a null, destroyed or unregistered font.</returns>
        internal bool Owns(TMP_FontAsset? value) => value != null && fontPages.ContainsKey(value);
        /// <summary>Looks up the constructor's recorded origin across provider/scene transitions.</summary>
        /// <param name="font">Live font currently referenced by a label.</param>
        /// <param name="origin">Provider, published material and any native pair for this exact object.</param>
        /// <returns>True for a private font, including one with no restorable label origin.</returns>
        internal static bool TryOrigin(TMP_FontAsset font, out Origin origin) => origins.TryGetValue(font, out origin!);
        /// <summary>Tests ownership for a write, independently of a foreign material's atlas dependency.</summary>
        /// <param name="value">Observed material or cache entry.</param>
        /// <returns>True only for the provider's own material instance.</returns>
        internal bool OwnsMaterialInstance(Material value) => materials.Contains(value);
        /// <summary>Tests whether a material is private or still references this source's private atlas.</summary>
        /// <param name="value">Material observed on a renderer, submesh or cached reference.</param>
        /// <returns>True for a live material in the private material set or one whose main texture is a registered private page texture. Otherwise false.</returns>
        /// <remarks>An external material can keep an atlas in use. This test establishes that dependency without granting ownership or permission to destroy the material.</remarks>
        internal bool Owns(Material? value) => value != null && (materials.Contains(value) || value.mainTexture is Texture2D t && pages.Any(p => ReferenceEquals(p.Texture, t)));
        /// <summary>Tests whether a texture is the actual atlas of a registered private page.</summary>
        /// <param name="value">Texture reference observed on the target or its material.</param>
        /// <returns>True for the same live texture instance as one of this source's atlas pages, otherwise false.</returns>
        internal bool Owns(Texture? value) => value != null && pages.Any(p => ReferenceEquals(p.Texture, value));
        /// <summary>Checks whether the observed font and material agree on one registered atlas page.</summary>
        /// <param name="font">TMP font whose page registration and atlas array are read.</param>
        /// <param name="material">Renderer material whose main texture is compared with that page.</param>
        /// <returns>True when the live font maps to a page, its atlas array has exactly one entry identical to the page texture, and the live material references that same texture. Null or mismatching references return false.</returns>
        /// <remarks>An external material can satisfy the texture check. A positive readback does not establish ownership of the material or visible rendering.</remarks>
        internal bool MeshReferenceValid(TMP_FontAsset? font, Material? material)
            => font != null && material != null && fontPages.TryGetValue(font, out var page) && font.atlasTextures != null && font.atlasTextures.Length == 1 && ReferenceEquals(font.atlasTextures[0], page.Texture) && ReferenceEquals(material.mainTexture, page.Texture);
        /// <summary>Queues distinct eligible corpus glyphs for optional incremental preparation.</summary>
        /// <param name="values">Unicode scalar demand supplied to the source's incremental glyph preparation.</param>
        internal void AddFoundation(IEnumerable<uint> values)
        {
            bool changed = false;
            foreach (uint cp in values) if (FontTextPolicy.Visible(cp) && !FontTextPolicy.Icon(cp)) changed |= foundation.Add(cp);
            if (changed) { warmWeight = warmIndex = 0; warmFailed = false; warm = foundation.OrderBy(x => x).ToArray(); }
        }
        /// <summary>Processes a bounded subset of queued foundation glyphs and reports real preparation failures.</summary>
        /// <returns>Whether this bounded warm-up step succeeded; failures leave subsequent on-demand work available.</returns>
        internal bool WarmBatch()
        {
            if (warmWeight == 3) return !warmFailed;
            if (warm.Length == 0) warm = foundation.OrderBy(x => x).ToArray();
            var batch = warm.Skip(warmIndex).Take(FontTextPolicy.GlyphBatch).ToArray();
            bool success = Ensure(batch, TaiwanFontWeight.Regular);
            if (!success) { warmFailed = true; reject(FontReject.GlyphPreparation); }
            warmIndex += batch.Length;
            if (warmIndex >= warm.Length) { warmIndex = 0; warmWeight = 3; }
            return success;
        }
        /// <summary>Loads and validates an installed face at the fixed point size used by the atlas.</summary>
        /// <param name="source">Installed face that supplied the atlas glyphs and font-engine metrics.</param>
        /// <param name="trace">Optional low-frequency boundary observer.</param>
        private static FaceInfo Load(InstalledFontFace source, FontNativeTrace? trace)
        {
            var result = trace == null ? FontEngine.LoadFontFace(source.Bytes, FontTextPolicy.PointSize, source.Face.Index) :
                trace.Call("LoadFontFace.Bytes", () => FontEngine.LoadFontFace(source.Bytes, FontTextPolicy.PointSize, source.Face.Index), e => e.ToString(), e => e == FontEngineError.Success);
            return ReadLoadedFace(source, result, trace);
        }

        /// <summary>Read metrics once, immediately after loading this face. The same
        /// verified metrics travel with any atlas page created for this load.</summary>
        private static FaceInfo ReadLoadedFace(InstalledFontFace source, FontEngineError result, FontNativeTrace? trace)
        {
            if (result != FontEngineError.Success)
            {
                var error = new InvalidOperationException("FontFaceLoad"); error.Data["source.path"] = source.SourcePath; error.Data["source.sha256"] = source.Sha256;
                error.Data["source.resolution"] = source.Resolution; error.Data["source.faceIndex"] = source.Face.Index; error.Data["expected"] = "FontEngine.LoadFontFace Success"; error.Data["observed"] = result; throw error;
            }
            var face = trace == null ? FontEngine.GetFaceInfo() : trace.Call("GetFaceInfo", FontEngine.GetFaceInfo,
                observed => observed.familyName + "/" + observed.styleName, observed => MatchesFace(source, observed));
            if (!MatchesFace(source, face))
            {
                var error = new InvalidOperationException("FontEngineFaceReadback"); error.Data["source.path"] = source.SourcePath; error.Data["source.faceIndex"] = source.Face.Index;
                error.Data["expected"] = source.Face.Family + "/" + source.Face.Style + " or " + source.Face.LegacyFamily + "/" + source.Face.LegacyStyle; error.Data["observed"] = face.familyName + "/" + face.styleName; throw error;
            }
            return face;
        }
        /// <summary>Compare only the metrics already returned by TextCore, including its legacy family/style spelling.</summary>
        private static bool MatchesFace(InstalledFontFace source, FaceInfo face) =>
            (face.familyName == source.Face.Family && face.styleName == source.Face.Style) || (face.familyName == source.Face.LegacyFamily && face.styleName == source.Face.LegacyStyle);
        /// <summary>Allocates a private atlas page only within the source's resource budget.</summary>
        /// <param name="source">Installed face that supplied the atlas glyphs and font-engine metrics.</param>
        /// <returns>A new private atlas page registered to the verified source.</returns>
        /// <exception cref="System.InvalidOperationException">Another private page would exceed the retained atlas budget.</exception>
        /// <param name="face">Metrics from the immediately preceding verified load of this source.</param>
        private Page NewPage(InstalledFontFace source, FaceInfo face)
        {
            // Alpha8 has a CPU and GPU copy; reserve both before native allocation.
            long bytes = 2L * FontTextPolicy.AtlasSize * FontTextPolicy.AtlasSize;
            if ((otherBytes?.Invoke() ?? 0) + AtlasBytes + variantBytes + bytes > FontTextPolicy.AtlasByteBudget) { reject(FontReject.AtlasBudget); throw new InvalidOperationException("AtlasBudget"); }
            var texture = Own(new Texture2D(FontTextPolicy.AtlasSize, FontTextPolicy.AtlasSize, TextureFormat.Alpha8, false));
            texture.name = "HF1TW.TaiwanFont.Atlas";
            Engine("ResetAtlasTexture", typeof(Texture2D)).Invoke(null, new object[] { texture });
            var page = new Page(source, texture, face); pages.Add(page); AtlasBytes += bytes; return page;
        }
        /// <summary>Attaches face, codepoint and native atlas context to a genuine preparation error.</summary>
        /// <param name="code">Machine-readable diagnostic or rejection code.</param>
        /// <param name="page">Private atlas page supplying the verified face, texture and glyphs.</param>
        /// <param name="glyph">Native SFNT glyph identifier whose packing or ink validation failed.</param>
        /// <param name="expected">Contract value used as the comparison baseline.</param>
        /// <param name="observed">Value or shape actually obtained from the current host or resource.</param>
        /// <returns>Diagnostic exception containing the glyph index, source and observed atlas conditions.</returns>
        private static InvalidOperationException GlyphFailure(string code, Page page, uint glyph, string expected, string observed)
        {
            var error = new InvalidOperationException(code);
            error.Data["stage"] = "PrivateGlyphAtlas"; error.Data["source.path"] = page.Source.SourcePath; error.Data["source.sha256"] = page.Source.Sha256;
            error.Data["source.face"] = page.Source.Face.Index; error.Data["source.style"] = page.Source.Face.Style;
            error.Data["glyph.index"] = glyph; error.Data["atlas.id"] = page.Texture.GetInstanceID(); error.Data["atlas.format"] = page.Texture.format;
            error.Data["expected"] = expected; error.Data["observed"] = observed; error.Data["outcome"] = "GlyphPreparation rejected; this failed glyph not published";
            error.Data["native.packSucceeded"] = (object?)page.LastPackSucceeded ?? "unknown: pack not called";
            object? metrics = page.Glyphs.TryGetValue(glyph, out var value) ? typeof(Glyph).GetProperty("metrics")?.GetValue(value, null) : null;
            foreach (string name in new[] { "width", "height", "horizontalBearingX", "horizontalBearingY", "horizontalAdvance" })
                error.Data["native.metrics." + name] = metrics?.GetType().GetProperty(name)?.GetValue(metrics, null) ?? "unknown: native glyph or metrics property unavailable";
            error.Data["fixedFoundation.codepoints"] = string.Join(",", FontTextPolicy.Foundation().Where(cp => page.Source.Face.Glyph(cp) == glyph).Select(cp => "U+" + cp.ToString("X4")));
            return error;
        }
        /// <summary>Ensures glyphs for the requested weight without substituting unrelated code points when a face is missing a character.</summary>
        /// <param name="values">Unicode scalar demand supplied to the source's incremental glyph preparation.</param>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>True if demand completed, including intentional native fallbacks; false on a preparation fault.</returns>
        /// <remarks>A missing glyph may be delegated to the native renderer. Invalid packing, source identity or atlas readback instead records the actual failure in LastFailure.</remarks>
        internal bool Ensure(IEnumerable<uint> values, TaiwanFontWeight weight)
        {
            if (busy)
            {
                LastFailure = new InvalidOperationException("GlyphProviderReentry"); LastFailure.Data["expected"] = "provider outside an active preparation"; LastFailure.Data["observed"] = "busy";
                HF1TW.Core.DebugSafeException.ReportLocal(LastFailure, "TaiwanFontAssets.Reentry"); reject(FontReject.ProviderReentry); return false;
            }
            busy = true;
            LastFailure = null;
            try
            {
                var demand = values.Where(cp => FontTextPolicy.Visible(cp) && !FontTextPolicy.Icon(cp) && !ready[weight].Contains(cp) && !native[weight].Contains(cp)).Distinct().ToArray();
                if (demand.Length == 0) return true;
                FontNativeTrace? lastBatch = null;
                foreach (var batch in Batches(demand))
                {
                    var grouped = new Dictionary<InstalledFontFace, List<uint>>();
                    foreach (uint cp in batch)
                    {
                        var source = sources.Resolve(cp, weight);
                        if (source == null)
                        {
                            // No synthetic square alias. The TMP adapter gives only this
                            // scalar back to its exact original native font lookup.
                            native[weight].Add(cp); reject(FontReject.SourceGlyphMissing); continue;
                        }
                        if (!grouped.TryGetValue(source, out var list)) grouped.Add(source, list = new List<uint>());
                        list.Add(cp);
                    }
                    foreach (var group in grouped)
                    {
                        // Each actual load reselects a mutable TextCore face, even if a page already
                        // exists. Record one pair per native boundary, not one per scalar or frame.
                        var trace = traceFactory?.Invoke("Atlas.Batch batch=" + (++batchSequence) + " weight=" + weight +
                            " demand=" + group.Value.Count, sources.FontId, group.Key, this);
                        lastBatch = trace;
                        FaceInfo face = Load(group.Key, trace);
                        var remaining = group.Value.ToList();
                        Page? page = pages.LastOrDefault(p => ReferenceEquals(p.Source, group.Key));
                        while (remaining.Count != 0)
                        {
                            bool fresh = page == null;
                            if (page == null)
                            {
                                var allocation = Trace("Atlas.Page", group.Key);
                                page = allocation == null ? NewPage(group.Key, face) : allocation.Call("CreatePage", () => NewPage(group.Key, face), _ => "pages=" + pages.Count + " atlasBytes=" + AtlasBytes);
                            }
                            var indices = trace == null ? ReadIndices(remaining, group.Key) :
                                trace.Call("TryGetGlyphIndex.Batch", () => ReadIndices(remaining, group.Key), entries => "count=" + entries.Count);
                            var missing = indices.Values.Where(g => !page.Glyphs.ContainsKey(g)).Distinct().ToList();
                            if (missing.Count != 0)
                            {
                                object[] args = { missing, FontTextPolicy.Padding, GlyphPackingMode.BestShortSideFit, page.Free, page.Used, GlyphRenderMode.SDFAA, page.Texture, null! };
                                bool Pack() => (bool)Engine("TryAddGlyphsToTexture", typeof(List<uint>), typeof(int), typeof(GlyphPackingMode), typeof(List<GlyphRect>), typeof(List<GlyphRect>), typeof(GlyphRenderMode), typeof(Texture2D), typeof(Glyph[]).MakeByRefType()).Invoke(null, args)!;
                                // A partial pack can be continued on the next page. Report the
                                // native boolean separately from any later rectangle/readback fault.
                                page.LastPackSucceeded = trace == null ? Pack() : trace.Call("TryAddGlyphsToTexture", Pack, allFit => "allFit=" + allFit);
                                // This exact TextCore returns a reused buffer terminated by ONE null.
                                // Slots after that sentinel retain glyphs from earlier faces/pages.
                                if (args[7] is Glyph[] glyphs) foreach (var glyph in glyphs.TakeWhile(g => g != null))
                                {
                                    if (!missing.Contains(glyph.index)) throw GlyphFailure("UnexpectedPackedGlyph", page, glyph.index, "glyph from this requested batch prefix", "unrequested native glyph");
                                    var rect = glyph.glyphRect;
                                    if (rect.x < 0 || rect.y < 0 || rect.width < 0 || rect.height < 0 || rect.x + rect.width > FontTextPolicy.AtlasSize || rect.y + rect.height > FontTextPolicy.AtlasSize) throw GlyphFailure("AtlasRectangle", page, glyph.index, "rectangle inside private atlas", rect.x + "," + rect.y + "," + rect.width + "," + rect.height);
                                    page.Glyphs[glyph.index] = glyph;
                                }
                            }
                            int before = remaining.Count;
                            if (trace == null) ReadPackedPage(page, indices, remaining, weight);
                            else trace.Call("GetPixels.PageReadback", () => ReadPackedPage(page, indices, remaining, weight), count => "rectanglesRead=" + count);
                            if (page.Variants.Count != 0)
                            {
                                int RefreshVariants() { foreach (var variant in page.Variants.Values) Refresh(page, variant); return page.Variants.Count; }
                                if (trace == null) RefreshVariants();
                                else trace.Call("Refresh.PageVariants", RefreshVariants, count => "variants=" + count);
                            }
                            if (remaining.Count == before && fresh) throw new InvalidOperationException("GlyphCannotFitEmptyPage");
                            if (remaining.Count != 0) page = null;
                        }
                    }
                }
                if (families.Count != 0)
                {
                    if (lastBatch == null) ReconnectFamilies();
                    else lastBatch.Call("ReconnectFamilies", () => { ReconnectFamilies(); return families.Count; }, count => "families=" + count);
                }
                // A packed rectangle can survive a later TMP refresh failure. Keep
                // the native allocation reusable, but do not admit a fast-path hit
                // until lookup tables and family links for this demand succeeded.
                foreach (uint cp in demand) if (!native[weight].Contains(cp)) ready[weight].Add(cp);
                return true;
            }
            catch (Exception hf1Error) { LastFailure = hf1Error; HF1TW.Core.DebugSafeException.ReportLocal(hf1Error, "TaiwanFontAssets"); reject(FontReject.GlyphPreparation); return false; }
            finally { busy = false; }
        }
        /// <summary>Compare one page's outstanding cmap demand with the currently loaded native face.
        /// Enclose the entire native loop in a single trace pair without outputting individual scalars.</summary>
        private static Dictionary<uint, uint> ReadIndices(List<uint> remaining, InstalledFontFace source)
        {
            var indices = new Dictionary<uint, uint>();
            foreach (uint cp in remaining)
            {
                bool found = FontEngine.TryGetGlyphIndex(cp, out uint glyph);
                uint expected = source.Face.Glyph(cp);
                if (!found || glyph == 0 || glyph != expected)
                    throw new InvalidOperationException("NativeCmapReadback source=" + source.SourcePath + " face=" + source.Face.Index +
                        " found=" + found + " expectedGlyph=" + expected + " observedGlyph=" + glyph);
                indices.Add(cp, glyph);
            }
            return indices;
        }

        /// <summary>Read each new nonblank rectangle and commit the validated character to the private
        /// page. The batch result counts real native pixel reads, including zero on a partially full page.</summary>
        private int ReadPackedPage(Page page, Dictionary<uint, uint> indices, List<uint> remaining, TaiwanFontWeight weight)
        {
            int reads = 0;
            foreach (var item in indices)
            {
                if (!page.Glyphs.TryGetValue(item.Value, out var glyph)) continue;
                bool blank = item.Key <= 0xffff && char.IsWhiteSpace((char)item.Key);
                if (!blank && (glyph.glyphRect.width == 0 || glyph.glyphRect.height == 0)) throw GlyphFailure("VisibleGlyphEmpty", page, glyph.index, "nonempty visible glyph rectangle", glyph.glyphRect.width + "x" + glyph.glyphRect.height);
                if (!blank)
                {
                    var rect = glyph.glyphRect;
                    var pixels = page.Texture.GetPixels(rect.x, rect.y, rect.width, rect.height);
                    reads++;
                    if (!pixels.Any(pixel => pixel.a > 0)) throw GlyphFailure("GlyphAtlasInkMissing", page, glyph.index, "positive alpha inside glyph rectangle", "positiveAlpha=0; pixels=" + pixels.Length + "; rectangle=" + rect.x + "," + rect.y + "," + rect.width + "," + rect.height);
                }
                page.Characters[item.Key] = item.Value; glyphPages[weight][item.Key] = page; remaining.Remove(item.Key);
            }
            return reads;
        }
        /// <summary>Partitions glyph preparation to bound work and keep existing atlas placements stable.</summary>
        /// <param name="values">Unicode scalar demand supplied to the source's incremental glyph preparation.</param>
        /// <returns>Arrays of scalars bounded by the configured glyph batch size.</returns>
        private static IEnumerable<uint[]> Batches(uint[] values) { for (int i = 0; i < values.Length; i += FontTextPolicy.GlyphBatch) yield return values.Skip(i).Take(FontTextPolicy.GlyphBatch).ToArray(); }
        /// <summary>Reports the cached outcome for a scalar and weight, preparing new glyph demand when needed.</summary>
        /// <param name="value">Unicode scalar value requested by the native character lookup.</param>
        /// <param name="weight">Weight whose private and native lookup sets apply.</param>
        /// <returns>Ready when a private glyph is available; Native for an already delegated scalar or a successful pass that supplied no private glyph; Failed when preparation rejects the request.</returns>
        /// <remarks>Filtered input such as a private-use icon stays on the native path. A cached result concerns this source and weight only.</remarks>
        internal FontGlyphStatus CharacterStatus(uint value, TaiwanFontWeight weight)
        {
            if (ready[weight].Contains(value)) return FontGlyphStatus.Ready;
            if (native[weight].Contains(value)) return FontGlyphStatus.Native;
            if (!Ensure(new[] { value }, weight)) return FontGlyphStatus.Failed;
            return ready[weight].Contains(value) ? FontGlyphStatus.Ready : FontGlyphStatus.Native;
        }
        /// <summary>Attempts to supply a privately backed glyph for a single scalar at the requested weight.</summary>
        /// <param name="value">Unicode scalar value to look up or prepare.</param>
        /// <param name="weight">Weight passed to the same character-status lookup.</param>
        /// <returns>True only for Ready. Both native fallback and a failed preparation return false; callers that distinguish those outcomes use <see cref="CharacterStatus"/>.</returns>
        internal bool EnsureCharacter(uint value, TaiwanFontWeight weight) => CharacterStatus(value, weight) == FontGlyphStatus.Ready;
        /// <summary>Rebuilds lookup data for owned TMP assets after additional characters are packed.</summary>
        /// <param name="page">Private atlas page supplying the verified face, texture and glyphs.</param>
        /// <param name="font">Private TMP variant whose lookup tables or page identity is being inspected.</param>
        /// <exception cref="System.InvalidOperationException">The variant exceeds the table budget or TMP returned inconsistent character/glyph mappings.</exception>
        private void Refresh(Page page, TMP_FontAsset font)
        {
            var characters = page.Characters.Where(c => variantDemands[font].Contains(c.Key)).ToArray();
            var glyphs = characters.Select(c => page.Glyphs[c.Value]).Distinct().ToList();
            long estimate = PrivateObjectEstimate + glyphs.Count * 128L + characters.Length * 128L;
            variantEstimates.TryGetValue(font, out long before);
            long projected = (otherBytes?.Invoke() ?? 0) + EstimatedBytes + estimate - before;
            if (projected > FontTextPolicy.AtlasByteBudget)
            {
                var error = new InvalidOperationException("FontTableBudget");
                error.Data["projected.bytes"] = projected; error.Data["budget.bytes"] = FontTextPolicy.AtlasByteBudget;
                error.Data["font.id"] = font.GetInstanceID(); error.Data["source.path"] = page.Source.SourcePath;
                error.Data["provider.generation"] = Generation; throw error;
            }
            variantBytes += estimate - before; variantEstimates[font] = estimate;
            Set(font, "glyphTable", glyphs);
            Set(font, "characterTable", characters.Select(c => new TMP_Character(c.Key, font, page.Glyphs[c.Value])).ToList());
            font.ReadFontAssetDefinition();
            if (characters.Any(c => !font.characterLookupTable.TryGetValue(c.Key, out var character) || character.unicode != c.Key || character.glyphIndex != c.Value || !ReferenceEquals(character.textAsset, font) ||
                !ReferenceEquals(character.glyph, page.Glyphs[c.Value]) || !font.glyphLookupTable.TryGetValue(c.Value, out var checkedGlyph) || !ReferenceEquals(checkedGlyph, page.Glyphs[c.Value]))) throw new InvalidOperationException("TmpLookupReadback");
        }
        /// <summary>Resolves a page's private TMP representation for the requested material family.</summary>
        /// <param name="page">Private atlas page supplying the verified face, texture and glyphs.</param>
        /// <param name="family">Private recipe whose weight roots and page fallback links are being connected.</param>
        /// <param name="initialScalar">Optional additional scalar required before exposing a newly built variant.</param>
        /// <returns>Verified private asset for this page and recipe.</returns>
        /// <exception cref="System.InvalidOperationException">The constructed variant failed texture or lookup readback or exceeded the resource budget.</exception>
        private TMP_FontAsset Variant(Page page, Family family, uint? initialScalar = null)
        {
            var preset = family.Preset;
            int key = preset.GetInstanceID();
            if (page.Variants.TryGetValue(key, out var cached)) return cached;
            Material? material = null;
            TMP_FontAsset? font = null;
            try
            {
                material = new Material(preset); Own(material); materials.Add(material); material.name = "HF1TW.TaiwanFont.Material";
                material.mainTexture = page.Texture; material.SetFloat("_TextureWidth", FontTextPolicy.AtlasSize); material.SetFloat("_TextureHeight", FontTextPolicy.AtlasSize); material.SetFloat("_GradientScale", FontTextPolicy.Padding + 1);
                font = ScriptableObject.CreateInstance<TMP_FontAsset>();
                InitializeFont(font, page, family, material, initialScalar);
                origins.Add(font, new Origin(this, material, null, null));
                page.Variants.Add(key, font);
                return font;
            }
            catch
            {
                // A failed variant has never been returned or attached to a live label.
                DiscardVariant(page, key, font, material);
                throw;
            }
        }
        /// <summary>Builds one budgeted static TMP lookup over an existing page. The caller owns rollback until
        /// registration succeeds. Glyphs, textures and the supplied private material are borrowed from the provider.</summary>
        /// <param name="font">New unpublished font whose lookup entries must refer back to this font.</param>
        /// <param name="page">Existing private texture, source metrics and packed glyphs.</param>
        /// <param name="family">Rendering recipe that serves additional pages and weights.</param>
        /// <param name="material">Private page material, including one shared by several source pairs.</param>
        /// <param name="initialScalar">Optional first character requested for this page variant.</param>
        private void InitializeFont(TMP_FontAsset font, Page page, Family family, Material material, uint? initialScalar)
        {
            Own(font); font.name = "HF1TW.TaiwanFont.Private";
            Set(font, "version", "1.1.0"); Set(font, "atlasWidth", FontTextPolicy.AtlasSize); Set(font, "atlasHeight", FontTextPolicy.AtlasSize);
            Set(font, "atlasPadding", FontTextPolicy.Padding); Set(font, "atlasRenderMode", GlyphRenderMode.SDFAA);
            font.faceInfo = page.Face; font.material = material; font.atlasTextures = new[] { page.Texture };
            font.atlasPopulationMode = AtlasPopulationMode.Static; font.isMultiAtlasTexturesEnabled = false;
            font.fallbackFontAssetTable = new List<TMP_FontAsset>(); Set(font, "fontWeightTable", new TMP_FontWeightPair[10]);
            variantDemands.Add(font, new HashSet<uint>(page.Characters.Keys.Where(cp => cp == 32 || cp == 95 || cp == 0x2026 || cp == 0x25a1)));
            if (initialScalar.HasValue) variantDemands[font].Add(initialScalar.Value);
            Refresh(page, font);
            if (!ReferenceEquals(font.material.mainTexture, font.atlasTexture)) throw new InvalidOperationException("PrivateMaterialReadback");
            fontFamilies.Add(font, family); fontPages.Add(font, page);
        }
        /// <summary>Release a private candidate only. Keep a failed destruction in the ownership ledger for later cleanup.</summary>
        /// <param name="value">Unpublished private material or font whose associations have been withdrawn.</param>
        /// <param name="retainedEstimate">Bytes to keep in the source budget if destruction of this private candidate fails.</param>
        /// <remarks>If Unity refuses destruction, retain the object in the ownership ledger and charge the unreleased estimate. Report this secondary failure independently of the error that rejected the candidate.</remarks>
        private void ReleaseCandidate(Object value, long retainedEstimate)
        {
            try { if (value != null) Object.Destroy(value); owned.RemoveAll(item => ReferenceEquals(item, value)); }
            catch (Exception error)
            {
                // Keep this object's ownership and count its unreleased allocation.
                // It is no longer a usable variant. Cleanup of an unpublished source can retry.
                variantBytes += retainedEstimate;
                error.Data["retained.bytes"] = retainedEstimate; error.Data["outcome"] = "Unpublished candidate retained in ownership ledger";
                HF1TW.Core.DebugSafeException.ReportLocal(error, "FontCandidate.Release " + value.GetType().FullName);
            }
        }
        /// <summary>Remove all lookup and estimate entries associated with one unpublished page variant.</summary>
        /// <param name="page">Private atlas page supplying the verified face, texture and glyphs.</param>
        /// <param name="key">Private recipe instance ID in this page's variant lookup.</param>
        /// <param name="font">Private TMP variant whose lookup tables or page identity is being inspected.</param>
        /// <param name="material">Material whose identity, shader recipe or atlas binding is being inspected.</param>
        /// <remarks>Only unpublished candidate objects can reach this cleanup path. Remove their page, family and demand lookups before releasing the font and material.</remarks>
        private void DiscardVariant(Page page, int key, TMP_FontAsset? font, Material? material)
        {
            if (!ReferenceEquals(font, null))
            {
                if (page.Variants.TryGetValue(key, out var registered) && ReferenceEquals(registered, font)) page.Variants.Remove(key);
                if (variantEstimates.TryGetValue(font!, out long estimate)) { variantBytes -= estimate; variantEstimates.Remove(font!); }
                fontFamilies.Remove(font!); fontPages.Remove(font!); variantDemands.Remove(font!); origins.Remove(font!);
                ReleaseCandidate(font!, Math.Max(estimate, PrivateObjectEstimate));
            }
            if (!ReferenceEquals(material, null)) { materials.Remove(material!); ReleaseCandidate(material!, PrivateObjectEstimate); }
        }
        /// <summary>Returns the private regular root for a source material recipe, preserving separate private variants where required.</summary>
        /// <param name="preset">Native material supplying the private variants' shader and styling.</param>
        /// <returns>Regular root of the verified private material family.</returns>
        /// <exception cref="System.InvalidOperationException">The material lacks required SDF properties or the private root failed atlas readback.</exception>
        internal TMP_FontAsset Primary(Material preset)
        {
            var family = GetFamily(preset);
            var root = family.Roots[TaiwanFontWeight.Regular];
            if (!ReferenceEquals(root.material.mainTexture, root.atlasTexture)) throw new InvalidOperationException("PrivateMaterialReadback");
            return root;
        }
        /// <summary>Obtains a root that carries the exact native source identity through Unity serialization.
        /// Fixed attribution and page lookups use the recipe's separate canonical root. Only one additional
        /// regular lookup is needed per distinct pair and recipe, regardless of the number of cloned labels.</summary>
        /// <param name="renderingPreset">Material used to compute the visual recipe, possibly the native font's fallback preset.</param>
        /// <param name="original">Live native font to restore when the player releases a label or its clone.</param>
        /// <param name="originalMaterial">Exact material observed on the label before substitution.</param>
        /// <returns>A private font on the shared regular page with the family's material and alternate faces.</returns>
        internal TMP_FontAsset LabelRoot(Material renderingPreset, TMP_FontAsset original, Material originalMaterial)
        {
            var family = GetFamily(renderingPreset);
            var regular = family.Roots[TaiwanFontWeight.Regular];
            var byMaterial = family.LabelRoots.GetOrCreateValue(original);
            if (byMaterial.TryGetValue(originalMaterial, out var cached))
            {
                if (cached != null && cached.material != null && ReferenceEquals(cached.material, regular.material) &&
                    ReferenceEquals(cached.material.mainTexture, cached.atlasTexture)) return cached;
                if (cached != null) throw new InvalidOperationException("PrivateLabelMaterialReadback root=" + cached.GetInstanceID() + " generation=" + Generation);
                // The native peer is gone. Drop only this dead lookup's accounting and weak origin.
                DiscardVariant(fontPages[cached!], family.Preset.GetInstanceID(), cached, null);
                byMaterial.Remove(originalMaterial);
            }
            var page = fontPages[regular];
            var root = ScriptableObject.CreateInstance<TMP_FontAsset>();
            try
            {
                InitializeFont(root, page, family, regular.material, null);
                root.fallbackFontAssetTable.Add(regular);
                Set(root, "fontWeightTable", family.LabelWeights);
                origins.Add(root, new Origin(this, regular.material, original, originalMaterial));
                byMaterial.Add(originalMaterial, root);
                return root;
            }
            catch
            {
                // The canonical variant and the shared material may already be in use.
                DiscardVariant(page, family.Preset.GetInstanceID(), root, null);
                throw;
            }
        }
        /// <summary>Looks up or creates a private material family using the complete inspected preset recipe.</summary>
        /// <param name="preset">Native material supplying the private variants' shader and styling.</param>
        /// <returns>Previously published family or a new family after successful setup of its roots and links.</returns>
        /// <remarks>New weights and page links are assembled against the candidate's own recipe before its cache key is published. Failed candidates relinquish their indexes without reconnecting previously published families.</remarks>
        /// <exception cref="System.InvalidOperationException">The source material cannot support the private atlas or its family cannot be constructed and verified.</exception>
        private Family GetFamily(Material preset)
        {
            string key = Recipe(preset);
            if (families.TryGetValue(key, out var existing)) return existing;
            bool gradient = preset.HasProperty("_GradientScale"), texture = preset.HasProperty("_MainTex");
            if (!gradient || !texture)
            {
                reject(FontReject.UnsupportedShader);
                var error = new InvalidOperationException("SdfShaderRequired");
                error.Data["material.id"] = preset.GetInstanceID(); error.Data["shader.id"] = preset.shader.GetInstanceID();
                error.Data["expected"] = "_GradientScale and _MainTex"; error.Data["observed.gradientScale"] = gradient;
                error.Data["observed.mainTex"] = texture; error.Data["outcome"] = "Original target retained; material family not published";
                throw error;
            }
            long projected = (otherBytes?.Invoke() ?? 0) + EstimatedBytes + PrivateObjectEstimate;
            if (projected > FontTextPolicy.AtlasByteBudget)
                throw new InvalidOperationException("FontRecipeBudget material=" + preset.GetInstanceID() + " projected=" + projected + " budget=" + FontTextPolicy.AtlasByteBudget);
            var recipe = new Material(preset);
            int id = recipe.GetInstanceID();
            // Charge the recipe during construction, so preparing its roots cannot cross the global
            // budget and cause a later coordinator tick to disable healthy, already published fonts.
            variantBytes += PrivateObjectEstimate;
            try
            {
                var candidate = new Family(Own(recipe));
                ConnectFamily(candidate);
                // All roots, fallback links, weight data and atlas bindings are now usable.
                families.Add(key, candidate);
                return candidate;
            }
            catch
            {
                // Only this private recipe can index these variants. Existing families
                // have not been reconnected and cannot reference the unpublished roots.
                foreach (var page in pages)
                    if (page.Variants.TryGetValue(id, out var font)) DiscardVariant(page, id, font, font.material);
                variantBytes -= PrivateObjectEstimate; ReleaseCandidate(recipe, PrivateObjectEstimate);
                throw;
            }
        }
        /// <summary>Chooses the prepared asset and material family that contain the requested glyph at its actual weight.</summary>
        /// <param name="currentFont">Font supplied by the active native lookup, used to identify its material family.</param>
        /// <param name="overridePreset">Optional material recipe used instead of the current font's family.</param>
        /// <param name="cp">Unicode scalar being considered for preparation or native fallback.</param>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>Private variant containing the demanded glyph for the requested page and weight.</returns>
        internal TMP_FontAsset GlyphFont(TMP_FontAsset currentFont, Material? overridePreset, uint cp, TaiwanFontWeight weight)
        {
            Family family;
            if (overridePreset != null) family = GetFamily(overridePreset);
            else if (!fontFamilies.TryGetValue(currentFont, out family!)) family = GetFamily(currentFont.material);
            var page = glyphPages[weight][cp]; bool created = !page.Variants.ContainsKey(family.Preset.GetInstanceID());
            // Keep regular glyphs on their actual label root. Other weights, fallback pages and
            // explicit rich-text recipes use the same demand-driven variants as the canonical root.
            var font = overridePreset == null && fontPages.TryGetValue(currentFont, out var currentPage) && ReferenceEquals(page, currentPage)
                ? currentFont : Variant(page, family, cp);
            if (!created && variantDemands[font].Add(cp))
            {
                try { Refresh(page, font); }
                catch
                {
                    variantDemands[font].Remove(cp);
                    try { Refresh(page, font); }
                    catch (Exception cleanup) { HF1TW.Core.DebugSafeException.ReportLocal(cleanup, "GlyphFont.RestorePreviousTable"); }
                    throw;
                }
            }
            if (created) ConnectFamily(family);
            return font;
        }
        /// <summary>Confirms that the chosen private typeface is the source's verified face for the requested weight.</summary>
        /// <param name="font">Private TMP variant whose lookup tables or page identity is being inspected.</param>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>True when the private page belongs to the selected source with the required actual weight.</returns>
        internal bool ExactTypeface(TMP_FontAsset? font, TaiwanFontWeight weight)
        {
            if (font == null || !fontPages.TryGetValue(font, out var page) || !sources.Primary.Contains(page.Source)) return false;
            return weight == TaiwanFontWeight.Bold ? page.Source.Face.Weight == 700 : weight == TaiwanFontWeight.Light && page.Source.Face.Weight < 400;
        }
        /// <summary>Calculates a cache key from shader, render queue, keywords and material properties used by text rendering.</summary>
        /// <param name="material">Material whose identity, shader recipe or atlas binding is being inspected.</param>
        /// <returns>Ordinal cache key for the material's shader, keywords and relevant styling properties.</returns>
        internal static string Recipe(Material material)
        {
            var shader = material.shader;
            var value = new StringBuilder().Append(shader.GetInstanceID()).Append('|').Append(material.renderQueue);
            foreach (string keyword in material.shaderKeywords.OrderBy(x => x, StringComparer.Ordinal)) value.Append('|').Append(keyword);
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                string name = shader.GetPropertyName(i);
                if (name == "_MainTex" || name == "_TextureWidth" || name == "_TextureHeight" || name == "_GradientScale") continue;
                int id = shader.GetPropertyNameId(i); var kind = shader.GetPropertyType(i); value.Append('|').Append(id).Append(':');
                if (kind == ShaderPropertyType.Float || kind == ShaderPropertyType.Range) value.Append(material.GetFloat(id).ToString("R", CultureInfo.InvariantCulture));
                else if (kind == ShaderPropertyType.Vector || kind == ShaderPropertyType.Color)
                {
                    Vector4 vector = kind == ShaderPropertyType.Color ? (Vector4)material.GetColor(id) : material.GetVector(id);
                    for (int part = 0; part < 4; part++) value.Append(vector[part].ToString("R", CultureInfo.InvariantCulture)).Append(',');
                }
                else if (kind == ShaderPropertyType.Texture)
                {
                    var texture = material.GetTexture(id); value.Append(texture == null ? 0 : texture.GetInstanceID());
                    var scale = material.GetTextureScale(name); var offset = material.GetTextureOffset(name);
                    value.Append('/').Append(scale.x.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(scale.y.ToString("R", CultureInfo.InvariantCulture)).Append('/').Append(offset.x.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(offset.y.ToString("R", CultureInfo.InvariantCulture));
                }
            }
            return value.ToString(); // Material state only; never retained or emitted as input evidence.
        }
        /// <summary>Reconnects only owned weight and fallback assets after new atlas pages become available.</summary>
        private void ReconnectFamilies()
        {
            foreach (var family in families.Values) ConnectFamily(family);
        }
        /// <summary>Connect weights and page fallbacks within one recipe; a candidate family cannot change any published family.</summary>
        /// <param name="family">Private recipe whose weight roots and page fallback links are being connected.</param>
        /// <exception cref="System.InvalidOperationException">No prepared regular page exists or the required variant fails its asset contract.</exception>
        private void ConnectFamily(Family family)
        {
            foreach (var weight in new[] { TaiwanFontWeight.Regular, TaiwanFontWeight.Light, TaiwanFontWeight.Bold })
            {
                // Reuse the selected source's verified face for this requested weight.
                var source = sources.PreparedFace(weight);
                var main = pages.Where(p => ReferenceEquals(p.Source, source)).ToArray();
                if (main.Length == 0 && weight != TaiwanFontWeight.Regular) { family.Roots[weight] = family.Roots[TaiwanFontWeight.Regular]; continue; }
                if (main.Length == 0) main = glyphPages[weight].Values.Distinct().ToArray();
                if (main.Length == 0) throw new InvalidOperationException("RegularPageUnavailable");
                var font = Variant(main[0], family); family.Roots[weight] = font;
                var fallback = main.Skip(1).Concat(pages.Where(p => !sources.Primary.Contains(p.Source))).Where(p => p.Variants.ContainsKey(family.Preset.GetInstanceID())).Select(p => p.Variants[family.Preset.GetInstanceID()]).ToList();
                font.fallbackFontAssetTable = fallback;
            }
            var table = new TMP_FontWeightPair[10];
            if (sources.PreparedFace(TaiwanFontWeight.Light).Face.Weight < 400 && !ReferenceEquals(family.Roots[TaiwanFontWeight.Light], family.Roots[TaiwanFontWeight.Regular])) table[3].regularTypeface = family.Roots[TaiwanFontWeight.Light];
            if (sources.PreparedFace(TaiwanFontWeight.Bold).Face.Weight == 700 && !ReferenceEquals(family.Roots[TaiwanFontWeight.Bold], family.Roots[TaiwanFontWeight.Regular])) table[7].regularTypeface = family.Roots[TaiwanFontWeight.Bold];
            Set(family.Roots[TaiwanFontWeight.Regular], "fontWeightTable", table);
            Array.Copy(table, family.LabelWeights, table.Length);
        }
        /// <summary>Records that native or external code may now retain references to these resources.</summary>
        internal void MarkPublished()
        {
            if (Published) return;
            var trace = Trace("Assets.Publication", sources.PrimaryFace(TaiwanFontWeight.Regular));
            if (trace == null) Published = true;
            else trace.Call("MarkPublished", () => Published = true, _ => "Published");
        }
        /// <summary>Releases only assets never published to Unity targets; published resources may still be referenced.</summary>
        /// <remarks>Once an external renderer may hold a reference, unconditional destruction is forbidden. A failed unpublished cleanup retains the ledger and all individual errors.</remarks>
        /// <exception cref="System.AggregateException">At least one owned object failed destruction; each available failure is retained.</exception>
        internal void DestroyUnpublished()
        {
            if (Published) return;
            // Cleanup can run on a partially constructed provider. Do not reprobe the
            // missing face merely to describe the resources that still need destruction.
            var known = sources.Primary.FirstOrDefault();
            var trace = known == null ? null : Trace("Assets.Release", known);
            if (trace == null) ReleaseUnpublished();
            else trace.Call("DestroyUnpublished", () => { ReleaseUnpublished(); return true; }, _ => "Released");
        }
        /// <summary>Destroy each unpublished object and retain all individual cleanup failures.</summary>
        private void ReleaseUnpublished()
        {
            var failures = new List<Exception>();
            for (int i = owned.Count - 1; i >= 0; i--)
                try { if (owned[i] != null) Object.Destroy(owned[i]); owned.RemoveAt(i); }
                catch (Exception error) { HF1TW.Core.DebugSafeException.ReportLocal(error, "DestroyUnpublished index=" + i); failures.Add(error); }
            if (failures.Count != 0) throw new AggregateException("DestroyUnpublished incomplete; retained ownership ledger", failures);
            foreach (var font in fontPages.Keys) origins.Remove(font);
            owned.Clear(); pages.Clear(); materials.Clear(); families.Clear(); variantEstimates.Clear(); fontFamilies.Clear(); fontPages.Clear(); variantDemands.Clear(); AtlasBytes = variantBytes = 0;
        }
    }
}
