// SYNTHETIC TEST ONLY. Production request, preview and eligibility bodies are linked unchanged.
using HF1TW.Plugin;
using System.Reflection;
using HF1TW.Core;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace HF1TW.Core
{
    /// <summary>Player choices supplied to the real workshop model without opening OS preference paths.</summary>
    /// <param name="TranslationEnabled">The saved translation switch.</param>
    /// <param name="FontEnabled">The saved independent font switch.</param>
    /// <param name="FontId">The selected local font catalog identifier.</param>
    public sealed record WorkshopPreferences(bool TranslationEnabled = false, bool FontEnabled = false, string FontId = "jhenghei-ui")
    {
        /// <summary>Default source for the isolated JhengHei fixture.</summary>
        internal const string DefaultFontId = "jhenghei-ui";
        /// <summary>Disabled preference result used by the model on read failure.</summary>
        internal static WorkshopPreferences Disabled => new();
    }
    /// <summary>Persistence boundary of the linked model for testing the actual commit and notification order.</summary>
    public interface IWorkshopPreferenceStore
    {
        /// <summary>Load the fixture's last saved intent.</summary>
        /// <returns>Previously committed switches and source ID.</returns>
        WorkshopPreferences Load();
        /// <summary>Save the supplied intent before notifying the font and translation callbacks.</summary>
        /// <param name="value">New preferences committed by the actual workshop model.</param>
        void Save(WorkshopPreferences value);
    }
    /// <summary>In-memory preference store; no real player data is touched.</summary>
    internal sealed class FontRequestStore : IWorkshopPreferenceStore
    {
        /// <summary>Initial or most recently saved values observed by the fixture.</summary>
        private WorkshopPreferences saved = new();
        /// <summary>Read back the latest committed values.</summary>
        /// <returns>The persisted fixture preferences.</returns>
        public WorkshopPreferences Load() => saved;
        /// <summary>Keep the exact preference object emitted by the production model.</summary>
        /// <param name="value">Committed independent switches and font selection.</param>
        public void Save(WorkshopPreferences value) => saved = value;
    }
}
namespace HF1TW.Plugin
{
    /// <summary>Supplies the actual font service and a controllable settings-page enumeration to the product workshop callback.</summary>
    internal sealed partial class WorkshopRuntime
    {
        /// <summary>The actual linked font-request implementation running against the owned synthetic labels.</summary>
        private readonly TaiwanFontRuntime fonts;
        /// <summary>Current synthetic settings page; enumeration can fail while the font service continues.</summary>
        private readonly Page view;
        /// <summary>Binds a page and an initialized synthetic font runtime for one workshop scenario.</summary>
        /// <param name="fonts">The runtime that receives the actual player font request.</param>
        /// <param name="enumerate">The current-page target provider, which may throw in the fault case.</param>
        internal WorkshopRuntime(TaiwanFontRuntime fonts, Func<Component[]> enumerate) { this.fonts = fonts; view = new Page(enumerate); }
        /// <summary>The subset of the native view used by the product font dispatch method.</summary>
        /// <param name="enumerate">The callback used to enumerate the current synthetic settings page.</param>
        private sealed class Page(Func<Component[]> enumerate)
        {
            /// <summary>Obtains current page labels or propagates the enumeration exception to the production callback.</summary>
            /// <returns>The current page components produced by the arranged callback.</returns>
            /// <remarks>Enumeration exceptions reach the real workshop dispatch boundary, which can still forward the independent core request.</remarks>
            internal Component[] TextTargets() => enumerate();
        }
    }
    /// <summary>Tracks synthetic writer depth for deferred preview readback tests.</summary>
    internal sealed class RequestNativeFrames
    {
        /// <summary>Current depth used to exercise deferred refresh versus immediate readback.</summary>
        internal int Depth { get; set; }
        /// <summary>Clears the simulated native writer scope during disable.</summary>
        internal void Cancel() { Depth = 0; }
    }
    /// <summary>Substitutes hook ownership for this isolated request fixture; actual patch transactions are exercised separately.</summary>
    internal static class I2FontPatchTransaction
    {
        /// <summary>Returns the configured ownership outcome for synthetic request retries without installing Harmony callbacks.</summary>
        /// <param name="plans">The requested synthetic steps; the double performs no patch installation.</param>
        /// <param name="owners">The callback whose ownership decision determines success.</param>
        /// <param name="install">The production-shaped install callback, unused by this double.</param>
        /// <param name="remove">The undo callback, unused because no callbacks are installed.</param>
        /// <param name="present">The verification callback from the host-facing signature.</param>
        /// <param name="rollback">Receives false because no rollback operation is needed in the double.</param>
        /// <returns>The result returned by the supplied ownership predicate.</returns>
        internal static bool Install(IEnumerable<int> plans, Func<bool> owners, Action<int> install, Action<int> remove, Func<int, bool> present, out bool rollback)
        { rollback = false; return owners(); }
    }
    /// <summary>Supplies synthetic dependencies for the unmodified production player-request and corpus methods.</summary>
    internal sealed partial class TaiwanFontRuntime
    {
        /// <summary>Process and subscription state used by the linked production application-exit callback.</summary>
        private static bool processQuitting;
        private static TaiwanFontRuntime? current, lastForExit;
        /// <summary>Starts a fresh simulated process so both Unity notification orders exercise the production callback.</summary>
        internal Action SyntheticQuitNotification()
        {
            current = lastForExit = this; processQuitting = false;
            return FinalProcessTotals;
        }
        /// <summary>Observes that the process quit guard survives duplicate notifications.</summary>
        internal bool ProcessQuitting => processQuitting;
        /// <summary>Source currently selected by the production request under test.</summary>
        private static TaiwanFontAssets? cachedAssets;
        /// <summary>Fixture assets keyed by the same stable source IDs used in the production selector.</summary>
        private static readonly Dictionary<string, TaiwanFontAssets> sourceAssets = new(StringComparer.Ordinal);
        /// <summary>Tracks last successful, most recently mesh-observed and pending fallback source identities.</summary>
        private string? successfulFontId, meshFontId = null, fallbackFontId;
        /// <summary>Actual mesh evidence is recorded by the linked TMP adapter at this synthetic epoch.</summary>
        private long meshEpoch = -1;
        /// <summary>Controls the request state, including failure, shutdown, enable and language transitions.</summary>
        private bool requestFailed, disposed = false, failed, playerEnabled = true, lastTaiwan;
        /// <summary>Captures transaction and deferred-restoration flags used by retry branches.</summary>
        internal bool failureRestorePending, installationStarted, ownershipConflictReported;
        /// <summary>Most recent status generated by the linked production request.</summary>
        private string playerStatus = "Ready";
        /// <summary>Real TMP adapter operating against the fixture's field and mesh doubles.</summary>
        private TmpFontAdapter? tmp;
        /// <summary>Real legacy adapter operating on synthetic Text and TextMesh objects.</summary>
        private LegacyFontAdapter? legacy;
        /// <summary>Managed stand-in for private style restoration during a source switch.</summary>
        private ImguiFontAdapter? imgui;
        /// <summary>Real incremental registry backed by the fixture scene hierarchy.</summary>
        private TaiwanTextRegistry? registry;
        /// <summary>Synthetic native writer state supplied to the production preview path.</summary>
        private readonly RequestNativeFrames nativeFrames = new();
        /// <summary>Pending TMP targets cleared on disable or source transition.</summary>
        private readonly HashSet<TMP_Text> pending = [];
        /// <summary>Pending legacy targets cleared independently of TMP targets.</summary>
        private readonly HashSet<Component> pendingLegacy = [];
        /// <summary>Dummy operation IDs standing in for an already verified hook plan.</summary>
        private readonly List<int> plans = [];
        /// <summary>Simulated exact Taiwan language eligibility.</summary>
        internal bool Taiwan = true;
        /// <summary>All driver operations in this fixture execute on the owning test thread.</summary>
        internal bool OnThread => true;
        /// <summary>Returns the current synthetic language state to the production coordinator.</summary>
        internal bool IsTaiwan => Taiwan;
        /// <summary>Reports the selected source only when the real adapters still hold active target leases.</summary>
        internal string? ActualFontId => Active && (tmp?.ActiveCount ?? 0) + (legacy?.ActiveCount ?? 0) > 0 ? SelectedFontId : null;
        /// <summary>Delegates the request's retry to the supplied synthetic hook transaction.</summary>
        /// <param name="check">The predicate for current hook ownership.</param>
        /// <param name="apply">The install callback passed to the synthetic transaction.</param>
        /// <param name="remove">The removal callback passed to the synthetic transaction.</param>
        /// <param name="present">The readback predicate for the planned hook.</param>
        /// <param name="rollback">Receives the synthetic transaction's rollback indicator.</param>
        /// <returns>The transaction's observed success flag.</returns>
        private bool InstallComponents(Func<bool> check, Action<int> apply, Action<int> remove, Func<int, bool> present, out bool rollback)
            => I2FontPatchTransaction.Install(plans, check, apply, remove, present, out rollback);
        /// <summary>Supplies a stable ownership observation in tests focused on source publication.</summary>
        /// <returns>True for the fixture's conflict-free method ownership.</returns>
        private bool OwnersSafe() => true;
        /// <summary>Leaves native IMGUI installation outside this managed source-request fixture.</summary>
        private void InstallImgui() { }
        /// <summary>Creates the substitute private-style adapter for a successful source change.</summary>
        private void PrepareImgui() { imgui = new ImguiFontAdapter(this, legacy!); }
        /// <summary>Dispatch to the real IMGUI adapter without invoking any native drawing or transpiler.</summary>
        internal UnityEngine.GUIStyle ResolveStyle(UnityEngine.GUIStyle style) => imgui!.Resolve(style);
        /// <summary>Provide the metadata name resolved by the (unexecuted) full-host transpiler.</summary>
        internal static UnityEngine.GUIStyle PrivateStyle(UnityEngine.GUIStyle style) => style;
        /// <summary>Consumes a synthetic patch step without installing a real native callback.</summary>
        /// <param name="plan">The synthetic hook plan identifier.</param>
        private void Install(int plan) { }
        /// <summary>Consumes a synthetic rollback step without removing a real native callback.</summary>
        /// <param name="plan">The synthetic hook plan identifier to remove.</param>
        private void Remove(int plan) { }
        /// <summary>Supplies the patch-readback answer for this request-only fixture.</summary>
        /// <param name="plan">The synthetic hook plan identifier to inspect.</param>
        /// <returns>True for this fixture's successful hook readback.</returns>
        private bool PatchPresent(int plan) => true;
        /// <summary>Records language transitions observed by the production request logic.</summary>
        /// <param name="stage">The stage included in the synthetic language transition record.</param>
        private void LanguageTrace(string stage) => Diagnostics.State("SYNTHETIC " + stage);
        // Exercise the real corpus reader with the same reflection shape as a game catalog.
        /// <summary>The fixture assembly that declares the synthetic I2 source collection inspected by the linked production code.</summary>
        private readonly System.Reflection.Assembly game = typeof(I2.Loc.LanguageSourceData).Assembly;
        /// <summary>Supplies the declaring type of the synthetic catalog field to the actual corpus enumeration.</summary>
        private readonly SyntheticLanguageContract contract = new();
        /// <summary>Reflection shape required by the production language-source reader.</summary>
        private sealed class SyntheticLanguageContract
        {
            /// <summary>Returns the static language field of the synthetic I2-shaped catalog.</summary>
            public System.Reflection.FieldInfo LanguageName => typeof(I2.Loc.SyntheticCatalog).GetField("LanguageName")!;
        }
        /// <summary>Runs both real optional corpus stages against the current synthetic sources.</summary>
        internal void WarmSyntheticCorpus() { CollectCorpus(); CorpusBatch(); }

        /// <summary>Sets up the real TMP, legacy and discovery adapters around the selected fixture font.</summary>
        /// <returns>True once the selected fixture source and its adapters are available.</returns>
        private bool Provider()
        {
            if (tmp != null) return true;
            cachedAssets = PrepareAssets(SelectedFontId);
            tmp = new TmpFontAdapter(this, cachedAssets, Diagnostics); legacy = new LegacyFontAdapter(this, Diagnostics);
            PrepareImgui(); registry = new TaiwanTextRegistry(this); return true;
        }
        /// <summary>Replaces the available font sources for a single isolated request case.</summary>
        /// <param name="sources">Catalog IDs and owned asset providers available to the next player request.</param>
        internal void SyntheticSources(params (string Id, TaiwanFontAssets Assets)[] sources)
        {
            cachedAssets = null; sourceAssets.Clear(); retainedRevisions.Clear(); availableSources.Clear();
            foreach (var source in sources) { sourceAssets.Add(source.Id, source.Assets); availableSources.Add(source.Id, source.Assets.Source); }
        }
        /// <summary>Replays the actual eligibility transition with the current test language and player switch.</summary>
        internal void ObserveSyntheticTick() => ObservePlayerEligibility(playerEnabled && !failed && Taiwan);
        /// <summary>Completes a pending preview using a real adapter inspection of the synthetic mesh.</summary>
        /// <param name="label">The label whose current mesh references are submitted for preview readback.</param>
        internal void ObserveSyntheticNativeMesh(TMP_Text label) => ObservePreviewMesh(label, tmp?.Mesh(label) == true);
        /// <summary>Exposes the count of labels still awaiting native generation in the current request.</summary>
        internal int PendingPreviewCount => previewReadbacks.Count;
        /// <summary>Routes a test scalar through the real TMP character adapter.</summary>
        /// <param name="label">The synthetic label being parsed.</param>
        /// <param name="cp">The requested Unicode scalar.</param>
        /// <param name="font">The font selected by the host, updated by reference when adapted.</param>
        /// <param name="weight">The requested weight, updated by reference by the real character adapter.</param>
        internal void SyntheticCharacter(TMP_Text label, uint cp, ref TMP_FontAsset font, ref FontWeight weight)
        { tmp?.Character(label, cp, ref font, FontStyles.Normal, ref weight); }
    }
}
namespace I2.Loc
{
    /// <summary>Holds the static source list and native-language field shape used by the production corpus reader.</summary>
    internal static class SyntheticCatalog
    {
        /// <summary>Field whose declaring type the production source enumerator consults.</summary>
        public static string LanguageName = "Chinese Traditional";
        /// <summary>Typed source list containing independent healthy and malformed test sources.</summary>
        public static List<LanguageSourceData> Sources = new();
    }

    /// <summary>Matches the fields read from an I2 source without loading any game assembly.</summary>
    internal sealed class LanguageSourceData
    {
        /// <summary>Native-shaped language slots used to identify the exact Taiwan language index.</summary>
        public object[] mLanguages = [];
        /// <summary>Synthetic term rows, including deliberately malformed optional entries.</summary>
        public object[] mTerms = [];
    }

    /// <summary>One synthetic language slot with independently mutable native name and code.</summary>
    internal sealed class SyntheticLanguage
    {
        /// <summary>Native language display name used in paired eligibility checks.</summary>
        public string Name = "Chinese Traditional";
        /// <summary>Exact locale code required alongside the display name.</summary>
        public string Code = "zh-TW";
    }

    /// <summary>One term whose exact field text can be used for the optional font corpus.</summary>
    internal sealed class SyntheticTerm
    {
        /// <summary>Synthetic key used to exclude technical font entries from optional prewarming.</summary>
        public string Term = "Jobs/Example";
        /// <summary>Current per-language values used by the actual corpus reader.</summary>
        public string[] Languages = ["A"];
    }
}
/// <summary>Tests the player's live source requests through the production selection and preview code.</summary>
internal static partial class Program
{
    /// <summary>Run actual catalog acquisition under a model action against isolated files.
    /// A separate test process can exit from inside the substitute call; production code owns every native trace field.</summary>
    internal static bool ObserveSyntheticNativeBoundary(string path, Action<string> sink, Action insideReadback)
    {
        fontDirectory = path; Fixtures();
        var runtime = new TaiwanFontRuntime { Diagnostics = new FontDiagnostics(sink) };
        runtime.SyntheticSources();
        var store = new FontRequestStore(); var model = new WorkshopModel(store, true);
        model.SetLanguage(true); model.SetTranslation(true);
        using var action = new WorkshopOperation("Refresh", 0, model, sink, () => 3, () => 5, () => 9);
        FontEngine.SystemFace = (_, _) => new FontReference { filePath = Path.Combine(path, "Iansui-Regular.ttf"), faceIndex = 0 };
        FontEngine.InsideFaceReadback = insideReadback;
        try
        {
            model.SetFonts(new[] { "iansui" }.Select(id => new WorkshopFont(id, id, runtime.ProbeFont(id, out _))));
            return model.Fonts[0].Available;
        }
        finally { FontEngine.InsideFaceReadback = null; FontEngine.SystemFace = null; }
    }
    /// <summary>Dispatch the real registered selection delegate. The host, installed files and
    /// TextCore methods are doubles; the second same-face load and its diagnostic context are production code.</summary>
    internal static bool ObserveSelectionBatch(string path, Action<string> sink, Action secondRead)
    {
        fontDirectory = path; Fixtures();
        var runtime = new TaiwanFontRuntime { Diagnostics = new FontDiagnostics(sink) };
        runtime.SyntheticSources();
        FontEngine.SystemFace = (family, style) => family.Contains("JhengHei", StringComparison.Ordinal)
            ? new FontReference { filePath = Path.Combine(path, style == "Bold" ? "msjhbd.ttc" : style == "Light" ? "msjhl.ttc" : "msjh.ttc"), faceIndex = 1 }
            : new FontReference { filePath = Path.Combine(path, "Iansui-Regular.ttf"), faceIndex = 0 };
        try
        {
            var model = new WorkshopModel(new FontRequestStore(), true);
            model.SetLanguage(true); model.SetTranslation(true); model.SetFont(true);
            Assert(runtime.RequestPlayerFont(true, "jhenghei-ui", true) && runtime.ProbeFont("iansui", out _), "initial provider or new catalog face unavailable");
            model.SetFonts(new[] { new WorkshopFont("iansui", "Iansui", true) });
            bool applied = false;
            model.Changed += change =>
            {
                if (change == WorkshopChange.Selection)
                    applied = runtime.RequestPlayerFont(model.Preferences.FontEnabled, model.Preferences.FontId, true);
            };
            var page = new Component();
            var picker = new Component();
            var callbacks = new WorkshopPageCallbacks(model, sink, a => { if (model.CanEdit) a(); },
                page.GetInstanceID, () => Time.frameCount, () => null, new WorkshopCommands());
            Action? selected = null;
            callbacks.BindSelection("iansui", picker.GetInstanceID, a => selected = a);
            int readbacks = 0;
            FontEngine.InsideFaceReadback = () => { if (++readbacks == 2) secondRead(); };
            selected!();
            Assert(readbacks >= 2, "second face readback not reached");
            return applied;
        }
        finally { FontEngine.InsideFaceReadback = null; FontEngine.SystemFace = null; }
    }

    /// <summary>Exercises settings choices, first selection, source changes, deferred mesh readback, local failure isolation and restoration.</summary>
    private static void PlayerRequestCases()
    {
        Case("SYNTHETIC registered selection traces the second native load and actual readback on the same face", () =>
        {
            var lines = new List<string>();
            Assert(ObserveSelectionBatch(fontDirectory, lines.Add, () => { }), "selection did not apply");
            string received = lines.Single(s => s.Contains(" action=SelectFont ") && s.Contains(" stage=Received "));
            string request = received.Split(' ').Single(x => x.StartsWith("id=", StringComparison.Ordinal)).Substring(3);
            var second = lines.Where(s => s.Contains("purpose=Atlas.Batch batch=2 ") && s.Contains(" id=iansui ")).ToArray();
            foreach (string method in new[] { "LoadFontFace.Bytes", "GetFaceInfo", "TryGetGlyphIndex.Batch", "TryAddGlyphsToTexture", "GetPixels.PageReadback" })
            {
                string enter = second.Single(s => s.Contains("method=" + method + " ") && s.Contains("phase=Enter "));
                string call = enter.Split(' ').Single(x => x.StartsWith("call=", StringComparison.Ordinal));
                Assert(request != "0" && enter.Contains("request=" + request + " ") &&
                    second.Any(s => s.Contains(call + " ") && s.Contains("phase=Returned ")), "missing correlated batch return");
                Assert(enter.Contains("activeProvider=jhenghei-ui ") && !enter.Contains("activeGeneration=none") &&
                    !enter.Contains("pendingGeneration=none") && enter.Contains("epoch="), "provider or epoch missing");
            }
            File.WriteAllLines(Path.Combine(evidence, "second-batch.original.log"), lines);
        });
        Case("SYNTHETIC published page readback fault retains its boundary and an independent retry succeeds", () =>
        {
            var run = new Run(); _ = run.Root();
            var records = new List<string>(); var diagnostics = new FontDiagnostics(records.Add);
            run.Assets.Reporter(diagnostics.Reject, (purpose, id, face, owner) =>
                new FontNativeTrace(diagnostics, "purpose=" + purpose + " subjectGeneration=" + owner?.Generation));
            SyntheticFault.Mode = "Pixels";
            Assert(!run.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular), "failed pixel readback accepted");
            Assert(records.Any(line => line.Contains("method=GetPixels.PageReadback ") && line.Contains("phase=Threw ") && line.Contains("GlyphAtlasInkMissing")),
                "page readback failure lost its original condition");
            // The packed rectangle survives this injected table corruption. The next
            // retry must revalidate the tables instead of hitting the ready cache.
            SyntheticFault.Mode = "Lookup";
            Assert(!run.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular) &&
                records.Any(line => line.Contains("method=Refresh.PageVariants ") && line.Contains("phase=Threw ")), "failed table refresh escaped detection");
            SyntheticFault.Mode = "";
            Assert(run.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular), "retry could not reuse the packed page");
            foreach (string method in new[] { "GetPixels.PageReadback", "Refresh.PageVariants", "ReconnectFamilies" })
                Assert(records.Any(line => line.Contains("method=" + method + " ") && line.Contains("phase=Returned ")), "missing batch return " + method);
            int after = records.Count;
            Assert(run.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular) && records.Count == after, "cache hit created native events");
            File.WriteAllLines(Path.Combine(evidence, "atlas-stages.original.log"), records);
        });
        Case("SYNTHETIC actual native boundary records observed failure under the workshop request", () =>
        {
            var logs = new List<string>();
            Assert(!ObserveSyntheticNativeBoundary(fontDirectory, logs.Add, () => throw new InvalidOperationException("SYNTHETIC controlled face readback")), "refused face reported as available");
            string enter = logs.Single(s => s.Contains("phase=Enter") && s.Contains("method=GetFaceInfo "));
            string failed = logs.Single(s => s.Contains("phase=Threw") && s.Contains("method=GetFaceInfo "));
            string call = enter.Split(' ').Single(x => x.StartsWith("call=", StringComparison.Ordinal));
            Assert(failed.Contains(call + " ") && failed.Contains("SYNTHETIC controlled face readback") && !enter.Contains("request=0 ") &&
                enter.Contains("frame=9") && enter.Contains("id=iansui") && enter.Contains("purpose=Catalog"), "native/operation association or original failure lost");
            File.WriteAllLines(Path.Combine(evidence, "native-boundary-failure.original.log"), logs);
        });
        Case("SYNTHETIC catalog refresh reuses only verified file/face/content and preserves published generations", () =>
        {
            var records = new List<string>();
            var runtime = new TaiwanFontRuntime { Diagnostics = new FontDiagnostics(records.Add) };
            runtime.SyntheticSources();
            string a = Path.Combine(fontDirectory, "Iansui-Regular.ttf"), b = Path.Combine(fontDirectory, "probe-copy.ttf"), path = a;
            File.Copy(a, b);
            byte[] original = File.ReadAllBytes(b);
            int index = 0;
            FontEngine.SystemFace = (family, style) => family.Contains("JhengHei", StringComparison.Ordinal)
                ? new FontReference { filePath = Path.Combine(fontDirectory, style == "Bold" ? "msjhbd.ttc" : style == "Light" ? "msjhl.ttc" : "msjh.ttc"), faceIndex = 1 }
                : new FontReference { filePath = path, faceIndex = index };
            int calls = FontEngine.FileLoads;
            try
            {
                Assert(runtime.ProbeFont("iansui", out _) && FontEngine.FileLoads == calls + 1, "cold native readback missing");
                // A fault on the native boundary does not disturb an unchanged verified face.
                SyntheticFault.Mode = "Face";
                Assert(runtime.ProbeFont("iansui", out _) && FontEngine.FileLoads == calls + 1, "repeat refresh replaced current native face");
                path = b;
                Assert(!runtime.ProbeFont("iansui", out string? reason) && reason!.Contains("FontEngineFaceReadback") && FontEngine.FileLoads == calls + 2, "different path used stale evidence");
                SyntheticFault.Mode = "";
                Assert(runtime.ProbeFont("iansui", out _) && runtime.RequestPlayerFont(true, "iansui", true), "valid changed source or activation rejected");
                var active = (TaiwanFontAssets)typeof(TaiwanFontRuntime).GetField("cachedAssets", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                var originalRoot = active.Primary(new Material()); active.MarkPublished();
                var gameFont = new UnityEngine.Font { name = "SYNTHETIC original" };
                var text = new UnityEngine.UI.Text { font = gameFont };
                var mesh = new TextMesh { font = gameFont };
                var style = new GUIStyle { font = gameFont, name = "SYNTHETIC IMGUI source" };
                runtime.RequestPlayerFont(true, "iansui", true, [text, mesh]);
                var oldDynamic = text.font; var oldMesh = mesh.font; var oldStyle = runtime.ResolveStyle(style);
                Assert(oldDynamic != null && !ReferenceEquals(oldDynamic, gameFont) && !ReferenceEquals(oldMesh, oldDynamic) &&
                    !ReferenceEquals(style, oldStyle) && oldStyle.font != null && oldStyle.font.fontNames.SequenceEqual(oldDynamic.fontNames) && oldMesh.fontNames.SequenceEqual(oldDynamic.fontNames), "legacy and IMGUI initial provider mismatch");
                long oldBudget = runtime.RetainedResourceBytes;
                var alternate = original.Concat(new byte[] { 0 }).ToArray(); File.WriteAllBytes(b, alternate);
                Assert(runtime.ProbeFont("iansui", out _) && FontEngine.FileLoads == calls + 4, "changed bytes at the same installed path ignored");
                Assert(runtime.RequestPlayerFont(true, "iansui", true, [text, mesh]) && active.Owns(originalRoot), "previous published atlas destroyed");
                var replacement = (TaiwanFontAssets)typeof(TaiwanFontRuntime).GetField("cachedAssets", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                Assert(!ReferenceEquals(active, replacement) && replacement.Source.PrimaryFace(TaiwanFontWeight.Regular).Bytes.Length == alternate.Length, "changed source silently selected old provider");
                var newDynamic = text.font; var newStyle = runtime.ResolveStyle(oldStyle);
                Assert(newDynamic != null && !ReferenceEquals(newDynamic, oldDynamic) && !ReferenceEquals(mesh.font, oldMesh) && mesh.font.fontNames.SequenceEqual(newDynamic.fontNames) &&
                    !ReferenceEquals(newStyle.font, oldStyle.font) && newStyle.font != null && newStyle.font.fontNames.SequenceEqual(newDynamic.fontNames) && ReferenceEquals(runtime.ResolveStyle(style), newStyle) &&
                    oldStyle.font != null && !oldStyle.font.Destroyed && oldDynamic != null && !oldDynamic.Destroyed && !oldMesh.Destroyed &&
                    ReferenceEquals(style.font, gameFont) && runtime.RetainedResourceBytes > oldBudget, "same-ID generations alias or old reference lost");
                // A new weight can independently fail in the OS-family API. The successful
                // generation, its other targets and borrowed game references stay available.
                var unsupported = new UnityEngine.UI.Text { font = gameFont, fontStyle = FontStyle.Bold };
                SyntheticFault.Mode = "LegacyMissingFamily"; runtime.Apply(unsupported);
                int afterMissing = records.Count;
                runtime.Apply(unsupported);
                Assert(runtime.Active && ReferenceEquals(unsupported.font, gameFont) && ReferenceEquals(text.font, newDynamic) &&
                    ReferenceEquals(runtime.ResolveStyle(style).font, newStyle.font) && records.Count == afterMissing &&
                    records.Any(s => s.Contains("LegacyInstalledFamily") && s.Contains("source.path") && s.Contains("source.faceIndex")),
                    "missing family was retried or changed another target");
                SyntheticFault.Mode = "";
                Assert(runtime.RequestPlayerFont(false, "iansui", false) && ReferenceEquals(text.font, gameFont) &&
                    ReferenceEquals(mesh.font, gameFont) && ReferenceEquals(runtime.ResolveStyle(newStyle), style), "legacy/IMGUI cutaway did not restore originals");
                Assert(runtime.RequestPlayerFont(false, "iansui", false) && runtime.ProbeFont("iansui", out _) &&
                    runtime.RequestPlayerFont(true, "iansui", true) && FontEngine.FileLoads == calls + 4, "disable/refresh/re-enable repeated cold probe");
                SyntheticFault.Mode = "LegacyCreate"; runtime.Apply(unsupported); SyntheticFault.Mode = "";
                Assert(ReferenceEquals(unsupported.font, gameFont) && records.Any(s => s.Contains("SYNTHETIC OS-family creation root")), "next epoch did not retry source construction");
                runtime.RequestPlayerFont(true, "jhenghei-ui", true, [unsupported]);
                Assert(!ReferenceEquals(unsupported.font, gameFont) && unsupported.font.fontNames.Contains("Microsoft JhengHei UI"), "available provider could not reacquire a previously refused target");
                runtime.RequestPlayerFont(true, "iansui", true, [unsupported]);
                Assert(records.Any(x => x.Contains("phase=Enter") && x.Contains("method=LoadFontFace.File") && x.Contains("id=iansui") && x.Contains("index=0") && x.Contains(b)) &&
                    records.Count(x => x.Contains("phase=Returned") && x.Contains("method=GetFaceInfo ") && x.Contains("purpose=Catalog") && x.Contains(" id=iansui ")) == 3 &&
                    records.Any(x => x.Contains("phase=Rejected") && x.Contains("method=GetFaceInfo ") && x.Contains("purpose=Catalog")),
                    "attempt, successful readback and managed identity rejection indistinguishable");
                File.WriteAllBytes(b, original);
                Assert(runtime.ProbeFont("iansui", out _) && runtime.RequestPlayerFont(true, "iansui", true) &&
                    ReferenceEquals(active, typeof(TaiwanFontRuntime).GetField("cachedAssets", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)),
                    "published revision not reused on return to exact verified bytes");
                // Two entries in this collection deliberately share names, offsets and file bytes.
                File.WriteAllBytes(b, Font("Iansui", "Regular", 400, new (uint, uint)[] { (65, 6) }, true));
                Assert(runtime.ProbeFont("iansui", out _), "synthetic collection not admitted");
                int priorLoads = FontEngine.FileLoads; index = 1;
                Assert(runtime.ProbeFont("iansui", out _) && FontEngine.FileLoads == priorLoads + 1, "different collection index reused prior native readback");
                File.Delete(b);
                var originalLabelFont = OriginalFont();
                var label = new TMP_Text { text = "A", font = originalLabelFont };
                label.MeshBuilder = value =>
                {
                    if (ReferenceEquals(value.font, originalLabelFont)) { value.textInfo = new(); return; }
                    var font = value.font; var weight = FontWeight.Regular; runtime.SyntheticCharacter(value, 65, ref font, ref weight);
                    value.textInfo = new() { characterCount = 1, characterInfo = [new() { isVisible = true, textElement = font.characterLookupTable[65], fontAsset = font, materialReferenceIndex = 0 }], meshInfo = [new() { material = font.material }] };
                };
                Assert(!runtime.ProbeFont("iansui", out _) && active.Owns(originalRoot), "file removal left selectable catalog row or destroyed published root");
                Assert(runtime.RequestPlayerFont(true, "iansui", true, [label]), "existing provider failed to render after removal");
                var workshop = new WorkshopRuntime(runtime, () => [label]);
                int beforeLoads = FontEngine.Loads; long beforePreparations = runtime.Diagnostics.ProviderPreparations;
                int lookups = 0;
                FontEngine.SystemFace = (family, styleName) => { lookups++; throw new IOException("SYNTHETIC detail must not resolve a face"); };
                string observed = workshop.PreparedFaceInformation();
                Assert(observed.Contains("Iansui/Regular") && runtime.ObservedFontId == "iansui" && active.Owns(originalRoot) &&
                    runtime.Active && lookups == 0 && FontEngine.Loads == beforeLoads && runtime.Diagnostics.ProviderPreparations == beforePreparations,
                    "offline details reacquired or lost the witnessed provider");
                runtime.Epoch++;
                Assert(workshop.PreparedFaceInformation().StartsWith("unknown", StringComparison.Ordinal) && lookups == 0, "stale epoch claimed as current");
                label.MeshBuilder = null;
                runtime.RequestPlayerFont(false, "iansui", false);
            }
            finally { FontEngine.SystemFace = null; SyntheticFault.Mode = ""; File.Delete(b); }
        });
        Case("SYNTHETIC outer replacement and constructor preserve failed cleanup ownership until retry", () =>
        {
            var logs = new List<string>(); bool rejectReplacement = false, atFullFoundation = false;
            var runtime = new TaiwanFontRuntime { Diagnostics = new FontDiagnostics(line =>
            {
                logs.Add(line);
                if (rejectReplacement && line.Contains("phase=Enter") && line.Contains("method=GetFaceInfo") && line.Contains("Atlas.Batch batch=2 "))
                    atFullFoundation = true;
            }) };
            var pending = (HashSet<TaiwanFontAssets>)typeof(TaiwanFontRuntime).GetField("pendingCleanup", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var currents = (Dictionary<string, TaiwanFontAssets>)typeof(TaiwanFontRuntime).GetField("sourceAssets", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            runtime.SyntheticSources();
            string original = Path.Combine(fontDirectory, "Iansui-Regular.ttf"), local = Path.Combine(fontDirectory, "cleanup-copy.ttf");
            var bytes = File.ReadAllBytes(original); File.WriteAllBytes(local, bytes);
            FontEngine.SystemFace = (family, style) => family.Contains("JhengHei", StringComparison.Ordinal)
                ? new FontReference { filePath = Path.Combine(fontDirectory, style == "Bold" ? "msjhbd.ttc" : style == "Light" ? "msjhl.ttc" : "msjh.ttc"), faceIndex = 1 }
                : new FontReference { filePath = local, faceIndex = 0 };
            try
            {
                Assert(runtime.ProbeFont("iansui", out _) && runtime.RequestPlayerFont(true, "iansui", true), "initial provider");
                var old = currents["iansui"]; var oldRoot = old.Primary(new Material()); old.MarkPublished();
                long before = runtime.RetainedResourceBytes;
                File.WriteAllBytes(local, bytes.Concat(new byte[] { 1 }).ToArray());
                Assert(runtime.ProbeFont("iansui", out _), "changed catalog identity");
                rejectReplacement = true;
                FontEngine.InsideFaceReadback = () =>
                {
                    if (!atFullFoundation) return;
                    SyntheticFault.Mode = "Destroy"; throw new IOException("SYNTHETIC full replacement readback root");
                };
                Assert(!runtime.RequestPlayerFont(true, "iansui", true), "double-failed replacement accepted");
                var first = pending.Single();
                Assert(first.PendingAllocationBytes > 0 && runtime.RetainedResourceBytes == before + first.PendingAllocationBytes &&
                    !currents.ContainsValue(first) && ReferenceEquals(currents["iansui"], old) && old.Owns(oldRoot) && runtime.Active &&
                    logs.Any(s => s.Contains("SYNTHETIC full replacement readback root")) && logs.Any(s => s.Contains("SYNTHETIC Destroy root")),
                    "unowned replacement or lost first/secondary cause");
                // Return to the unchanged original; this retry must drain the orphan by itself.
                rejectReplacement = false; FontEngine.InsideFaceReadback = null; SyntheticFault.Mode = "";
                File.WriteAllBytes(local, bytes);
                Assert(runtime.ProbeFont("iansui", out _) && runtime.RequestPlayerFont(true, "iansui", true) &&
                    pending.Count == 0 && first.PendingAllocationBytes == 0 && runtime.RetainedResourceBytes == before, "replacement budget did not converge");
                File.WriteAllBytes(local, bytes.Concat(new byte[] { 2 }).ToArray());
                Assert(runtime.ProbeFont("iansui", out _), "constructor fixture identity");
                SyntheticFault.Mode = "InitialPackAndDestroy";
                Assert(!runtime.RequestPlayerFont(true, "iansui", true), "constructor failure accepted");
                var second = pending.Single();
                Assert(!currents.ContainsValue(second) && runtime.RetainedResourceBytes == before + second.PendingAllocationBytes &&
                    second.PendingAllocationBytes > 0 && old.Owns(oldRoot) && logs.Any(s => s.Contains("SYNTHETIC initial packing root")),
                    "constructor exception lost ownership or cause");
                SyntheticFault.Mode = ""; File.WriteAllBytes(local, bytes);
                Assert(runtime.ProbeFont("iansui", out _) && runtime.RequestPlayerFont(true, "iansui", true) &&
                    pending.Count == 0 && second.PendingAllocationBytes == 0 && runtime.RetainedResourceBytes == before, "constructor budget did not converge");
                File.WriteAllLines(Path.Combine(evidence, "provider-recovery.original.log"), logs);
            }
            finally { SyntheticFault.Mode = ""; FontEngine.InsideFaceReadback = null; FontEngine.SystemFace = null; File.Delete(local); }
        });
        foreach (string unavailable in new[] { "NotInstalled", "Incompatible" })
            Case("SYNTHETIC native option " + unavailable + " is visibly disabled and pooled style restores without stealing later colors", () =>
            {
                var selectable = new UnityEngine.UI.Selectable(); var label = new TMP_Text(); var color = label.color;
                using (var lease = new WorkshopOptionLease(selectable, [label], false))
                    Assert(!selectable.IsInteractable() && label.color.Equals(selectable.colors.disabledColor) && !label.color.Equals(color), "disabled label or interaction missing");
                Assert(selectable.IsInteractable() && label.color.Equals(color), "pooled option restriction leaked");
                using (var lease = new WorkshopOptionLease(selectable, [label], false)) label.color = new Color(0.7f);
                Assert(label.color.Equals(new Color(0.7f)), "later native or third-party color was overwritten");
                var ready = new UnityEngine.UI.Selectable(); using var readyLease = new WorkshopOptionLease(ready, [label], true);
                Assert(ready.IsInteractable(), "one unavailable option disabled the next available option");
            });
        Case("SYNTHETIC installed exact Iansui family resolves from user scope while Iansui 094 stays a different family", () =>
        {
            string path = Path.Combine(fontDirectory, "Iansui-Regular.ttf"); byte[] saved = File.ReadAllBytes(path);
            try
            {
                var entries = new[] { new InstalledRegistryFont("User", "Iansui Regular (TrueType)", path) };
                var source = new JhengHeiFontSource(fontDirectory, fontId: "iansui", installedFace: (family, style) => WindowsInstalledFontLookup.Find(family, style, entries));
                var face = source.PrimaryFace(TaiwanFontWeight.Regular);
                Assert(face.Face.Family == "Iansui" && face.Face.Index == 0 && face.Resolution.Contains("RegistryUser"), "installed exact identity lost");
                TaiwanFontAssets.VerifyInstalledFace(face);
                Assert(WindowsInstalledFontLookup.Find("Iansui", "Regular", Array.Empty<InstalledRegistryFont>()) == null, "file existence without installation record admitted");
                try { WindowsInstalledFontLookup.Find("Iansui", "Regular", [new("User", "Iansui Regular (TrueType)", path + ".missing")]); throw new Exception("missing registered file accepted"); }
                catch (MissingRegisteredFontFilesException error)
                {
                    Assert(error.InnerExceptions.Count == 1 && error.InnerExceptions[0] is FileNotFoundException missing &&
                        missing.FileName == path + ".missing" && Equals(missing.Data["source.scope"], "User") &&
                        missing.StackTrace?.Contains("System.IO.") == true, "the actual OS failure and registration were not retained");
                }
                File.WriteAllBytes(path, Font("Iansui 094", "Regular", 400, new (uint, uint)[] { (65, 6) }, false));
                var old = new[] { new InstalledRegistryFont("User", "Iansui 094 Regular (TrueType)", path) };
                try { WindowsInstalledFontLookup.Find("Iansui", "Regular", old); throw new Exception("different installed family coerced to current Iansui"); }
                catch (AggregateException error) { Assert(error.InnerExceptions.Any(cause => cause.Message == "FontSourceInstalledFaceUnresolved"), "old face rejection must preserve its actual cause"); }
                try { _ = new JhengHeiFontSource(fontDirectory, fontId: "iansui", installedFace: (family, style) => WindowsInstalledFontLookup.Find("Iansui 094", style, old)); throw new Exception("old family accepted as current"); }
                catch (InvalidDataException error) { Assert(error.Message == "InstalledFontFaceIdentity", "different face identity must remain rejected"); }
            }
            finally { File.WriteAllBytes(path, saved); }
        });
        Case("SYNTHETIC registered fallback distinguishes missing files, valid later faces, and mixed read failures", () =>
        {
            var spec = FontSourceCatalog.Find("noto-sans-cjk-tc")!;
            string missing = Path.Combine(fontDirectory, "SYNTHETIC-\u5b57\u578b.ttf.missing");
            string missingParent = Path.Combine(fontDirectory, "absent-directory", "msjh.ttc");
            string invalid = Path.Combine(fontDirectory, "invalid-registry-font.ttf");
            File.WriteAllBytes(invalid, [1, 2, 3]);
            var registration = "Microsoft JhengHei UI Regular (TrueType)";
            var absentFile = new InstalledRegistryFont("User", registration, missing);
            var absentDirectory = new InstalledRegistryFont("Machine", registration, missingParent);
            var unreadable = new InstalledRegistryFont("User", registration, fontDirectory);
            var badTable = new InstalledRegistryFont("Machine", registration, invalid);
            var goodFace = new InstalledRegistryFont("Machine", registration, Path.Combine(fontDirectory, "msjh.ttc"));
            var selected = new InstalledRegistryFont("User", spec.Families[0] + " Regular (TrueType)", Path.Combine(fontDirectory, spec.File(TaiwanFontWeight.Regular)));
            var mismatchedFace = new InstalledRegistryFont("Machine", registration, selected.Path);
            var missingBold = new InstalledRegistryFont("Machine", spec.Families[0] + " Bold (TrueType)", missing + "-bold");
            var records = new List<InstalledRegistryFont> { selected, missingBold, absentFile, absentDirectory };
            int enumerations = 0, firstDiagnostic = SyntheticFault.Errors.Count;
            // Enumerate only owned fixture records, using the same registry/face selection as an engine lookup miss.
            InstalledFontLocation? Lookup(string family, string style)
            {
                enumerations++;
                return WindowsInstalledFontLookup.Find(family, style, records);
            }
            var source = new JhengHeiFontSource(fontDirectory, fontId: spec.Id, installedFace: Lookup);
            var regular = source.PrimaryFace(TaiwanFontWeight.Regular);
            Assert(ReferenceEquals(source.PrimaryFace(TaiwanFontWeight.Bold), regular), "unreadable optional Bold did not retain the selected Regular face");
            var diagnostics = new FontDiagnostics(SyntheticFault.Capture);
            var assets = new TaiwanFontAssets(diagnostics.Reject, spec.Id, source);
            Assert(assets.CharacterStatus(0x247e5, TaiwanFontWeight.Regular) == FontGlyphStatus.Native, "missing-only registered fallback blocked native glyph lookup");
            int afterMiss = enumerations;
            var missingRecords = SyntheticFault.Errors.Skip(firstDiagnostic).Where(x => x.Contains("] FontSource.Fallback ")).ToArray();
            Assert(missingRecords.Length == 1 && missingRecords[0].Contains(missing) && missingRecords[0].Contains(missingParent) &&
                missingRecords[0].Contains("System.IO.FileNotFoundException") && missingRecords[0].Contains("System.IO.DirectoryNotFoundException") &&
                missingRecords[0].Contains("FileName") && missingRecords[0].Contains("source.registryName") && missingRecords[0].Contains("glyph.weight") &&
                missingRecords[0].Contains("WindowsInstalledFontLookup.Find") && missingRecords[0].Contains("delegated to native rendering"), "registered fallback lost native causes, location, weight or disposition");
            Assert(assets.CharacterStatus(0x1f3b6, TaiwanFontWeight.Regular) == FontGlyphStatus.Native && enumerations == afterMiss &&
                SyntheticFault.Errors.Skip(firstDiagnostic).Count(x => x.Contains("] FontSource.Fallback ")) == 1, "missing registry candidates were retried or repeatedly logged for another scalar");
            var original = OriginalFont(); var label = new TMP_Text { font = original, text = "" };
            var runtime = new TaiwanFontRuntime { Diagnostics = diagnostics };
            runtime.SyntheticSources((spec.Id, assets));
            try
            {
                Assert(runtime.RequestPlayerFont(true, spec.Id, true, [label]) && assets.Owns(label.font), "selected source rejected after missing fallback");
                var lookupFont = label.font; var weight = FontWeight.Regular;
                runtime.SyntheticCharacter(label, 0x247e5, ref lookupFont, ref weight);
                Assert(ReferenceEquals(lookupFont, original), "the native character lookup did not receive its original font");
                lookupFont = label.font;
                runtime.SyntheticCharacter(label, 'A', ref lookupFont, ref weight);
                Assert(assets.Owns(lookupFont) && ReferenceEquals(source.Resolve('A', TaiwanFontWeight.Regular), regular), "later supported glyph lost the selected face");
            }
            finally { runtime.RequestPlayerFont(false, spec.Id, true); }

            // A candidate list is a new resolver observation for each source instance. Mixed
            // access/format failures must never enter the missing-only native fallback branch.
            foreach (var failures in new[] { new[] { badTable }, new[] { absentFile, unreadable, badTable, mismatchedFace } })
            {
                records.Clear(); records.Add(selected); records.AddRange(failures);
                var failingSource = new JhengHeiFontSource(fontDirectory, fontId: spec.Id, installedFace: Lookup);
                var failingAssets = new TaiwanFontAssets(diagnostics.Reject, spec.Id, failingSource);
                Assert(failingAssets.CharacterStatus(0x247e5, TaiwanFontWeight.Regular) == FontGlyphStatus.Failed &&
                    failingAssets.LastFailure is AggregateException && failingAssets.LastFailure is not MissingRegisteredFontFilesException, "invalid or mixed registrations reported as an ordinary glyph miss");
                var aggregate = (AggregateException)failingAssets.LastFailure!;
                Assert(aggregate.InnerExceptions.Count == failures.Length && aggregate.InnerExceptions.Any(cause => cause is InvalidDataException), "invalid SFNT cause missing");
                if (failures.Length > 1)
                    Assert(aggregate.InnerExceptions.OfType<FileNotFoundException>().Single().FileName == missing &&
                        aggregate.InnerExceptions.Any(cause => cause is UnauthorizedAccessException && Equals(cause.Data["source.path"], fontDirectory)) &&
                        aggregate.InnerExceptions.Any(cause => cause.Message == "FontSourceInstalledFaceUnresolved" && cause.Data["observed"] is string face && face.Contains(spec.Families[0])),
                        "mixed missing/access/face identity causes lost or generalized");
                int afterFailure = enumerations;
                Assert(failingAssets.CharacterStatus(0x1f3b6, TaiwanFontWeight.Regular) == FontGlyphStatus.Failed &&
                    ReferenceEquals(failingAssets.LastFailure, aggregate) && enumerations == afterFailure &&
                    failingAssets.EnsureCharacter('A', TaiwanFontWeight.Regular), "genuine retained failure was reprobed or blocked a glyph in the selected source");
            }
            records.Add(goodFace);
            var recovered = new JhengHeiFontSource(fontDirectory, fontId: spec.Id, installedFace: Lookup);
            Assert(recovered.Resolve(0x247e5, TaiwanFontWeight.Regular)?.Face.Family == "Microsoft JhengHei UI", "a usable later registered face was not selected");
            File.WriteAllLines(Path.Combine(evidence, "registered-font.original.log"), SyntheticFault.Errors.Skip(firstDiagnostic));
        });
        Case("SYNTHETIC localized HKCU relative path uses user Fonts while HKLM uses system Fonts and refresh observes installation changes", () =>
        {
            string user = Path.Combine(fontDirectory, "UserFonts"), machine = Path.Combine(fontDirectory, "MachineFonts");
            Directory.CreateDirectory(user); Directory.CreateDirectory(machine);
            string path = Path.Combine(user, "Iansui-Regular.ttf");
            File.Copy(Path.Combine(fontDirectory, "Iansui-Regular.ttf"), path, true);
            var entries = new[] { new InstalledRegistryFont("User", "\u82ab\u837d Regular (TrueType)", "Iansui-Regular.ttf") };
            var location = WindowsInstalledFontLookup.Find("Iansui", "Regular", entries, user, machine);
            Assert(location != null && location.Path == path && location.FaceIndex == 0, "localized user installation unresolved");
            File.Copy(path, Path.Combine(machine, "Iansui-Regular.ttf"), true);
            Assert(WindowsInstalledFontLookup.Find("Iansui", "Regular", [new("Machine", "Iansui Regular (TrueType)", "Iansui-Regular.ttf")], user, machine)!.Path.StartsWith(machine), "machine path resolved to user directory");
            File.WriteAllBytes(path, new byte[] { 0 });
            try { WindowsInstalledFontLookup.Find("Iansui", "Regular", entries, user, machine); throw new Exception("corrupt installation accepted"); }
            catch (AggregateException error) { Assert(error.InnerExceptions.Count == 1, "corrupt original error missing"); }
            File.Copy(Path.Combine(fontDirectory, "Iansui-Regular.ttf"), path, true);
            Assert(WindowsInstalledFontLookup.Find("Iansui", "Regular", entries, user, machine) != null, "refresh reused corrupt result");
            Assert(WindowsInstalledFontLookup.Find("Iansui", "Regular", [], user, machine) == null, "unregistered local file became installed");
            try { WindowsInstalledFontLookup.ResolvePath(new("User", "Iansui", "../outside.ttf"), user, machine); throw new Exception("relative path escape accepted"); }
            catch (InvalidDataException) { }
        });
        Case("SYNTHETIC pooled TMP clone inherits private font but receives a separate native-restorable lease", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics }; var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics);
            var original = OriginalFont(); var template = new TMP_Text { font = original, text = "A" };
            adapter.Apply(template);
            var clone = new TMP_Text { font = template.font, fontSharedMaterial = template.fontSharedMaterial, text = "A" };
            adapter.Apply(clone);
            Assert(adapter.Owns(clone), "inherited private reference skipped clone lease");
            adapter.RestoreAll();
            Assert(ReferenceEquals(clone.font, original) && ReferenceEquals(template.font, original), "clone or template lost native source");
            adapter.Apply(clone); Assert(adapter.Owns(clone), "pooled target could not reenable"); adapter.RestoreAll();
        });
        Case("SYNTHETIC clone created from a prior selected source restores native caches after switching source", () =>
        {
            var first = new Run(); var second = new Run(fontId: "noto-sans-cjk-tc"); var runtime = new TaiwanFontRuntime { Diagnostics = first.Diagnostics };
            var a = new TmpFontAdapter(runtime, first.Assets, first.Diagnostics); var b = new TmpFontAdapter(runtime, second.Assets, second.Diagnostics);
            var original = OriginalFont(); var template = new TMP_Text { font = original, text = "A" }; a.Apply(template);
            var clone = new TMP_Text { font = template.font, fontSharedMaterial = template.fontSharedMaterial, text = "A" };
            runtime.SelectedFontId = "noto-sans-cjk-tc"; b.Apply(clone);
            Assert(second.Assets.Owns(clone.font) && b.Owns(clone), "prior-source clone not rebound"); b.RestoreAll();
            Assert(ReferenceEquals(clone.font, original) && ReferenceEquals(clone.m_currentFontAsset, original) && !first.Assets.Owns(clone.m_currentMaterial), "prior private source leaked into native restore cache");
        });
        Case("SYNTHETIC attribution exclusion preserves its fixed source across global font reapply", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics }; var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics);
            var original = OriginalFont(); var label = new TMP_Text { font = original, text = "A" };
            TmpFontAdapter.MarkFixed(label); adapter.Apply(label); adapter.RestoreAll(); adapter.Apply(label);
            Assert(ReferenceEquals(label.font, original) && !adapter.Owns(label), "global choice overrode attribution source");
        });
        Case("SYNTHETIC early zero-character readback retains lease until native mesh while corrupt material remains a local error", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            runtime.SyntheticSources(("jhenghei-ui", run.Assets));
            var original = OriginalFont(); var label = new TMP_Text { font = original, text = "A" };
            try
            {
                Assert(runtime.RequestPlayerFont(true, "jhenghei-ui", true, [label]), "request rejected early mesh");
                Assert(runtime.PendingPreviewCount == 1 && run.Assets.Owns(label.font) && !run.Logs.Any(line => line.Contains("message=WorkshopPreviewMeshReadback")), "zero characters became a fake failure");
                var font = label.font; var weight = FontWeight.Regular; runtime.SyntheticCharacter(label, 65, ref font, ref weight);
                label.textInfo = new() { characterCount = 1, characterInfo = [new() { isVisible = true, textElement = font.characterLookupTable[65], fontAsset = font, materialReferenceIndex = 0 }], meshInfo = [new() { material = font.material }] };
                runtime.ObserveSyntheticNativeMesh(label); Assert(runtime.PendingPreviewCount == 0 && run.Assets.Owns(label.font), "valid native mesh did not resolve pending state");
                label.MeshBuilder = text => text.textInfo.meshInfo = [new() { material = new Material() }];
                runtime.Preview([label]);
                Assert(runtime.Active && ReferenceEquals(label.font, original) && run.Logs.Any(line => line.Contains("message=WorkshopPreviewMeshReadback") && line.Contains("InvalidMesh")), "invalid material was hidden or disabled runtime");
            }
            finally { label.MeshBuilder = null; runtime.RequestPlayerFont(false, "jhenghei-ui", true, [label]); }
        });
        Case("SYNTHETIC production request same live Settings and left-category Off On Off On ID switch survive next Tick", () =>
        {
            var first = new Run(); var second = new Run(fontId: "noto-sans-cjk-tc");
            var runtime = new TaiwanFontRuntime { Diagnostics = first.Diagnostics };
            runtime.SyntheticSources(("jhenghei-ui", first.Assets), ("noto-sans-cjk-tc", second.Assets));
            var original = OriginalFont(); var left = new TMP_Text { font = original, text = "A" };
            var right = new TMP_Text { font = original, text = "A" }; Component[] targets = [left, right];
            void Render(TMP_Text label)
            {
                if (ReferenceEquals(label.font, original)) { label.textInfo = new(); return; }
                var font = label.font; var weight = FontWeight.Regular; runtime.SyntheticCharacter(label, 65, ref font, ref weight);
                label.textInfo = new() { characterCount = 1, characterInfo = [new() { isVisible = true, textElement = font.characterLookupTable[65], fontAsset = font, materialReferenceIndex = 0 }], meshInfo = [new() { material = font.material }] };
            }
            left.MeshBuilder = right.MeshBuilder = Render;
            try
            {
                Assert(runtime.RequestPlayerFont(false, "jhenghei-ui", true, targets), "initial Off");
                foreach (bool enabled in new[] { true, false, true })
                {
                    Assert(runtime.RequestPlayerFont(enabled, "jhenghei-ui", true, targets), "request failed");
                    var before = left.font; int updates = left.MeshUpdates; runtime.ObserveSyntheticTick();
                    Assert(ReferenceEquals(left.font, before) && updates == left.MeshUpdates, "next Tick withdrew immediate update");
                    Assert(enabled ? first.Assets.Owns(left.font) && first.Assets.Owns(right.font) : ReferenceEquals(left.font, original) && ReferenceEquals(right.font, original), "same live component font readback");
                }
                Assert(runtime.RequestPlayerFont(true, "noto-sans-cjk-tc", true, targets), "ID switch"); runtime.ObserveSyntheticTick();
                Assert(second.Assets.Owns(left.font) && second.Assets.Owns(right.font), "selected source not immediate");
                runtime.Taiwan = false; runtime.ObserveSyntheticTick(); Assert(ReferenceEquals(left.font, original), "non-Taiwan original restore");
            }
            finally { runtime.Taiwan = true; runtime.RequestPlayerFont(false, "jhenghei-ui", true, targets); }
        });
        Case("SYNTHETIC optional corpus isolates a duplicate language and a malformed term", () =>
        {
            var run = new Run();
            var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var language = new I2.Loc.SyntheticLanguage();
            I2.Loc.SyntheticCatalog.Sources = [
                new() { mLanguages = [language, language], mTerms = [new I2.Loc.SyntheticTerm()] },
                new() { mLanguages = [language], mTerms = [new object(), new I2.Loc.SyntheticTerm()] }
            ];
            runtime.SyntheticSources(("jhenghei-ui", run.Assets));
            var normal = new TMP_Text { font = OriginalFont(), text = "A" };
            try
            {
                long initialSources = runtime.Diagnostics.CorpusSources, initialTerms = runtime.Diagnostics.CorpusTerms;
                runtime.WarmSyntheticCorpus();
                Assert(runtime.Diagnostics.CorpusSources == initialSources + 1 && runtime.Diagnostics.CorpusTerms == initialTerms + 2 && runtime.Diagnostics.CorpusPending == 0, "valid source or term lost");
                Assert(run.Logs.Any(line => line.Contains("Multiple Taiwan language slots")) &&
                    run.Logs.Any(line => line.Contains("Optional font corpus entry=")), "missing source or term cause");
                Assert(runtime.RequestPlayerFont(true, "jhenghei-ui", true, [normal]) && run.Assets.Owns(normal.font), "optional corpus prevented live label publication");
            }
            finally
            {
                I2.Loc.SyntheticCatalog.Sources.Clear();
                runtime.RequestPlayerFont(false, "jhenghei-ui", true, [normal]);
            }
        });
        foreach (bool switchSource in new[] { false, true })
            Case("SYNTHETIC damaged material during " + (switchSource ? "source switch" : "first selection"), () =>
            {
                var first = new Run();
                var second = new Run(fontId: "noto-sans-cjk-tc");
                var runtime = new TaiwanFontRuntime { Diagnostics = first.Diagnostics };
                runtime.SyntheticSources(("jhenghei-ui", first.Assets), ("noto-sans-cjk-tc", second.Assets));
                var normal = new TMP_Text { font = OriginalFont(), text = "" };
                var damagedFont = OriginalFont();
                string absent = switchSource ? "_MainTex" : "_GradientScale";
                damagedFont.material.shader.MissingSdfProperty = absent;
                var damaged = new TMP_Text { font = damagedFont, text = "A" };
                var priorFont = OriginalFont();
                var retainedTarget = new TMP_Text { font = priorFont, text = "" };
                var normalFont = normal.font;
                if (switchSource)
                    Assert(runtime.RequestPlayerFont(true, "jhenghei-ui", true, [normal, retainedTarget]), "initial healthy font unavailable");
                string requested = switchSource ? "noto-sans-cjk-tc" : "jhenghei-ui";
                try
                {
                    Assert(runtime.RequestPlayerFont(true, requested, true, [damaged, normal]), "one corrupt material rejected the shared source");
                    Assert((switchSource ? second.Assets : first.Assets).Owns(normal.font), "healthy label did not switch to the requested source");
                    Assert(ReferenceEquals(damaged.font, damagedFont), "corrupt label did not retain its native font");
                    Assert(first.Logs.Any(line => line.Contains("SdfShaderRequired") && line.Contains("observed.gradientScale") &&
                        line.Contains("observed.mainTex") && line.Contains("targetId")), "material and affected target diagnosis lost");
                    var active = switchSource ? second.Assets : first.Assets;
                    // Pool the same actually rejected label, then read back the completed setter's new native pair.
                    var adapter = (TmpFontAdapter)Field(runtime, "tmp");
                    adapter.NativeWriting(damaged);
                    var nativeWrite = adapter.CaptureRejectedWrite(damaged, normalFont);
                    damaged.font = normalFont;
                    adapter.ObserveRejectedWrite(damaged, nativeWrite); adapter.CompleteNativeWrite(damaged);
                    runtime.Apply(damaged);
                    Assert(adapter.Bound(damaged) && active.Owns(normal.font), "verified replacement of damaged pooled material remained rejected");
                    var laterMaterial = new Material { renderQueue = 2231 };
                    var laterRoot = active.Primary(laterMaterial);
                    Assert(active.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular), "failed family blocked a later glyph");
                    var glyph = active.GlyphFont(laterRoot, null, 0x247e5, TaiwanFontWeight.Regular);
                    Assert(glyph.characterLookupTable.ContainsKey(0x247e5) && active.Owns(normal.font), "later lookup damaged the good label");
                    Assert(runtime.RequestPlayerFont(false, requested, true) && ReferenceEquals(normal.font, normalFont) &&
                        ReferenceEquals(retainedTarget.font, priorFont) && ReferenceEquals(damaged.font, normalFont), "lease restoration after partial selection");
                }
                finally { runtime.RequestPlayerFont(false, requested, true, [normal, damaged]); }
            });
        Case("SYNTHETIC located font loss preserves native exceptions through optional weight, glyph fallback and catalog requests", () =>
        {
            string missing = Path.Combine(fontDirectory, "SYNTHETIC-\u5b57\u578b-missing.ttf");
            var records = SyntheticFault.Errors;
            int start = records.Count;
            var sink = new List<string>();
            var runtime = new TaiwanFontRuntime { Diagnostics = new FontDiagnostics(sink.Add) };
            runtime.SyntheticSources();
            try
            {
                // A true negative engine lookup has no resolved location and needs no failure traffic.
                var expectedMiss = new JhengHeiFontSource(fontDirectory, fontId: "jhenghei-ui",
                    installedFace: (family, style) => family == "Microsoft JhengHei UI" && style == "Regular" ? new InstalledFontLocation(Path.Combine(fontDirectory, "msjh.ttc"), 1) : null);
                Assert(ReferenceEquals(expectedMiss.PrimaryFace(TaiwanFontWeight.Bold), expectedMiss.PrimaryFace(TaiwanFontWeight.Regular)) &&
                    records.Count == start, "ordinary uninstalled optional style was reported as a failure");

                FontEngine.SystemFace = (_, style) => new FontReference
                {
                    filePath = style == "Regular" ? Path.Combine(fontDirectory, "msjh.ttc") : missing,
                    faceIndex = 1
                };
                var optional = new JhengHeiFontSource(fontDirectory, installedFace: TaiwanFontAssets.InstalledFace);
                Assert(ReferenceEquals(optional.PrimaryFace(TaiwanFontWeight.Bold), optional.PrimaryFace(TaiwanFontWeight.Regular)), "missing located weight did not keep Regular");

                // The selected font has no supplementary glyph; the engine locates its fallback
                // family, but the returned path disappeared before the operating-system read.
                var spec = FontSourceCatalog.Find("noto-sans-cjk-tc")!;
                FontEngine.SystemFace = (family, _) => new FontReference
                {
                    filePath = family.Contains("JhengHei", StringComparison.OrdinalIgnoreCase) ? missing : Path.Combine(fontDirectory, spec.File(TaiwanFontWeight.Regular)),
                    faceIndex = family.Contains("JhengHei", StringComparison.OrdinalIgnoreCase) ? 1 : 0
                };
                var selected = new JhengHeiFontSource(fontDirectory, fontId: spec.Id, installedFace: TaiwanFontAssets.InstalledFace);
                Assert(selected.Resolve(0x247e5, TaiwanFontWeight.Regular) == null && selected.Resolve('A', TaiwanFontWeight.Regular) != null, "localized fallback failure disabled selected face");
                int afterFallback = records.Count;
                Assert(selected.Resolve(0x247e5, TaiwanFontWeight.Regular) == null && records.Count == afterFallback, "missing fallback reprobed or repeatedly logged");

                FontEngine.SystemFace = (_, _) => new FontReference { filePath = missing, faceIndex = 0 };
                Assert(!runtime.ProbeFont(spec.Id, out string? reason) && reason!.Contains("FileNotFoundException"), "catalog missed the located-file failure");
                Assert(!runtime.RequestPlayerFont(true, spec.Id, true) &&
                    sink.Any(x => x.Contains("FontSourceUnavailable") && x.Contains("System.IO.FileNotFoundException") && x.Contains("relation=inner")),
                    "core preparation replaced the original file exception");
                var observed = records.Skip(start).Concat(sink.Where(line => line.StartsWith("[HF1TW.Failure]", StringComparison.Ordinal))).ToArray();
                foreach (string stage in new[] { "FontSource.OptionalFace", "FontSource.Fallback", "FontCatalog id=", "FontCandidate id=" })
                {
                    Assert(observed.Any(x => x.Contains(stage) && x.Contains("System.IO.FileNotFoundException") &&
                        x.Contains(missing) && x.Contains("FileName") && x.Contains("FontEngineSystemReference") &&
                        x.Contains("JhengHeiFontSource.Open") && x.Contains("requested.weight") && x.Contains("outcome")), "incomplete located-file diagnostic: " + stage);
                }
                File.WriteAllLines(Path.Combine(evidence, "located-font.original.log"), observed);
            }
            finally { FontEngine.SystemFace = null; }
        });
        Case("SYNTHETIC partial material family creation leaves previous roots, ownership and budget intact", () =>
        {
            var run = new Run();
            var good = new Material();
            var originalRoot = run.Assets.Primary(good);
            run.Assets.MarkPublished();
            var familyCount = ((System.Collections.IDictionary)Field(run.Assets, "families")).Count;
            var ownedCount = ((System.Collections.IList)Field(run.Assets, "owned")).Count;
            long estimate = run.Assets.EstimatedBytes;
            foreach (string fault in new[] { "Lookup", "WeightTable" })
            {
                SyntheticFault.Mode = fault;
                Exception? refusal = null;
                try { run.Assets.Primary(new Material()); }
                catch (Exception error) { refusal = error; }
                finally { SyntheticFault.Mode = ""; }
                Assert(refusal != null && refusal.ToString().Contains(fault == "Lookup" ? "TmpLookupReadback" : "weight table publication failed"), "unexpected failure branch");
                Assert(run.Assets.EstimatedBytes == estimate && ((System.Collections.IDictionary)Field(run.Assets, "families")).Count == familyCount &&
                    ((System.Collections.IList)Field(run.Assets, "owned")).Count == ownedCount, "failed candidate retained in resource or budget indices");
                Assert(ReferenceEquals(originalRoot, run.Assets.Primary(good)) && !originalRoot.Destroyed, "previous published root changed");
            }
            Assert(run.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular) && run.Assets.Primary(new Material()) != null,
                "subsequent demand reconnected an invalid candidate");
        });
        Case("SYNTHETIC failed candidate cleanup keeps first cause, budget and an unpublished cleanup ledger", () =>
        {
            var run = new Run();
            long initial = run.Assets.EstimatedBytes;
            int ownedBefore = ((System.Collections.IList)Field(run.Assets, "owned")).Count;
            int records = SyntheticFault.Errors.Count;
            SyntheticFault.Mode = "WeightAndDestroy";
            Exception? original = null;
            try { run.Assets.Primary(new Material()); }
            catch (Exception error) { original = error; }
            finally { SyntheticFault.Mode = ""; }
            Assert(original != null && original.ToString().Contains("weight table publication failed") &&
                SyntheticFault.Errors.Skip(records).Any(x => x.Contains("FontCandidate.Release") && x.Contains("SYNTHETIC Destroy root") && x.Contains("retained.bytes")),
                "secondary destruction failure replaced the original or lost its allocation diagnostic");
            Assert(run.Assets.EstimatedBytes > initial && ((System.Collections.IList)Field(run.Assets, "owned")).Count > ownedBefore &&
                ((System.Collections.IDictionary)Field(run.Assets, "families")).Count == 0, "unreleased resources exposed or unaccounted");
            Assert(run.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular) && run.Assets.Primary(new Material()) != null, "failed cleanup poisoned independent family");
            run.Assets.DestroyUnpublished();
            Assert(run.Assets.EstimatedBytes == 0 && ((System.Collections.IList)Field(run.Assets, "owned")).Count == 0, "unpublished source cleanup did not release its ledger");
        });
        Case("SYNTHETIC workshop page enumeration fault preserves enable, source fallback, and disable", () =>
        {
            var run = new Run();
            var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            runtime.SyntheticSources(("jhenghei-ui", run.Assets));
            var original = OriginalFont();
            var label = new TMP_Text { font = original, text = "" };
            bool broken = true; int enumerations = 0;
            var workshop = new WorkshopRuntime(runtime, () =>
            {
                enumerations++;
                if (broken) throw new IOException("SYNTHETIC missing workshop page", new InvalidOperationException("SYNTHETIC page enumeration cause"));
                return [label];
            });
            var store = new FontRequestStore();
            var model = new WorkshopModel(store, true);
            model.SetLanguage(true); model.SetTranslation(true);
            model.SetFonts([new WorkshopFont("jhenghei-ui", "Default", true), new WorkshopFont("noto-sans-cjk-tc", "Alternate", true)]);
            bool incomplete = false, applied = false, translated = false;
            model.Changed += change => model.ApplySavedIntent(value => translated = value,
                (enabled, id) => applied = workshop.RequestCoreFont(enabled, id, true, true, out incomplete),
                (feature, error) => throw new InvalidOperationException("Unexpected independent callback failure: " + feature, error));
            Assert(model.SetFont(true) && store.Load().FontEnabled && applied && incomplete && runtime.Active && enumerations == 1 && translated,
                "saved enable or independent translation intent lost to page enumeration");
            broken = false;
            Assert(model.SetFont(true) && applied && !incomplete && run.Assets.Owns(label.font), "later healthy page did not refresh");
            broken = true;
            Assert(model.SetFont(false) && !store.Load().FontEnabled && applied && incomplete && ReferenceEquals(original, label.font) && enumerations == 3 && translated,
                "disable did not restore a label already leased by the core");
            Assert(model.SetFont(true) && applied && incomplete && enumerations == 4, "could not re-enable retained source");
            try
            {
                FontEngine.SystemFace = (_, _) => new FontReference { filePath = Path.Combine(fontDirectory, "missing-selected.ttf"), faceIndex = 0 };
                Assert(model.SelectFont("noto-sans-cjk-tc") && store.Load().FontId == "noto-sans-cjk-tc" && applied && incomplete && enumerations == 5 &&
                    runtime.Active && runtime.SelectedFontId == "jhenghei-ui", "fallback failed, replaced saved selection or enumerated the broken page twice");
            }
            finally { FontEngine.SystemFace = null; }
            Assert(SyntheticFault.Errors.Any(x => x.Contains("Workshop.FontTargets") && x.Contains("SYNTHETIC page enumeration cause")), "page exception not delivered");
            broken = false;
            Assert(model.SetFont(false) && applied && !incomplete && !runtime.Active && translated, "later healthy page did not recover");
        });
        Case("SYNTHETIC Legacy preview requires each target to retain the actual published tuple", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            runtime.SyntheticSources(("jhenghei-ui", run.Assets));
            var good = new UnityEngine.UI.Text { font = new Font() }; var unbound = new UnityEngine.UI.Text();
            var tmp = new TMP_Text { font = OriginalFont(), text = "" };
            try
            {
                Assert(runtime.RequestPlayerFont(true, "jhenghei-ui", true) && runtime.Preview([good]), "working Legacy preview rejected");
                Assert(!runtime.Preview([unbound]) && !runtime.Preview([tmp, unbound]) && runtime.Active, "unbound or mixed preview reported complete");
                Assert(runtime.Preview([good, tmp]), "unrelated good previews lost eligibility");
            }
            finally { runtime.RequestPlayerFont(false, "jhenghei-ui", false); }
        });
        Case("SYNTHETIC production preview target error preserves original cause and other live target", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            runtime.SyntheticSources(("jhenghei-ui", run.Assets));
            var badOriginal = OriginalFont(); var bad = new TMP_Text { font = badOriginal, text = "A" };
            var good = new TMP_Text { font = OriginalFont(), text = "" };
            bad.MeshBuilder = _ => throw new IOException("SYNTHETIC live target mesh root");
            try
            {
                runtime.RequestPlayerFont(true, "jhenghei-ui", true, [bad, good]);
                Assert(runtime.Active && run.Assets.Owns(good.font), "one target disabled independent target");
                Assert(run.Logs.Any(line => line.Contains("SYNTHETIC live target mesh root") && line.Contains("targetId")), "original local cause lost");
            }
            finally { bad.MeshBuilder = null; runtime.RequestPlayerFont(false, "jhenghei-ui", true, [bad, good]); }
        });
    }
}
