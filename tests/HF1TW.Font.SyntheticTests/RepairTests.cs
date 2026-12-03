// SYNTHETIC TEST ONLY. Replays actual source, glyph and parser boundary code.
using HF1TW.Plugin;
using TMPro;
using UnityEngine;

/// <summary>Test-side equivalent of the observed LaptopDate fields on the lock screen parent.</summary>
internal sealed class SyntheticLaptopDate : Component
{
    /// <summary>Actual native-shaped time label eligible for the Iansui mesh scope.</summary>
    public TextMeshPro timeText = null!;
    /// <summary>Independent date label on the same parent, always retaining its own layout.</summary>
    public TextMeshPro dateText = null!;
}

/// <summary>Synthetic regression cases for known source, glyph, inherited-reference and native lookup failures.</summary>
internal static partial class Program
{
    /// <summary>Injects local asset and template faults and checks their actual diagnostics and effect on independent valid targets.</summary>
    private static void RepairCases()
    {
        Case("SYNTHETIC native pooled hint roots recover the exact face through rebuild, switch, disable and return", () =>
        {
            var firstRun = new Run(); var secondRun = new Run(fontId: "iansui");
            var runtime = new TaiwanFontRuntime { Diagnostics = firstRun.Diagnostics };
            var adapter = new TmpFontAdapter(runtime, firstRun.Assets, firstRun.Diagnostics);
            var owner = new HFPadSupport.Hints.TooltipElement();
            var original = OriginalFont(); var other = OriginalFont();
            other.material = original.material; other.atlasTextures = original.atlasTextures;
            var template = new TMP_Text { font = original, Parents = [owner] };
            var sibling = new TMP_Text { font = other, Parents = [owner] };
            try
            {
                adapter.Apply(template); adapter.Apply(sibling);
                Assert(!ReferenceEquals(template.font, sibling.font), "different native hint faces lost clone provenance");
                var clone = new TMP_Text { font = template.font, Parents = [new HFPadSupport.Hints.TooltipElement()] };
                adapter.Apply(clone); adapter.Apply(clone);
                Assert(adapter.Bound(clone) && ReferenceEquals(clone.font, template.font), "borrowed/rebuilt hint cannot reuse the same source");
                var iconFont = clone.font; var weight = FontWeight.Regular;
                adapter.Character(clone, 0xe000, ref iconFont, FontStyles.Normal, ref weight);
                Assert(ReferenceEquals(iconFont, original), "private font stole native key icon");
                runtime.Active = false; adapter.RestoreAll(); adapter.Tick();
                Assert(ReferenceEquals(clone.font, original) && ReferenceEquals(clone.fontSharedMaterial, original.material) &&
                    ReferenceEquals(sibling.font, other), "switch off did not restore the exact native hint source");
                runtime.Active = true; adapter.SelectAssets(secondRun.Assets); adapter.Apply(clone);
                Assert(secondRun.Assets.Owns(clone.font), "return on another source failed");
                adapter.NativeWriting(clone); clone.font = other; adapter.Apply(clone);
                Assert(adapter.Bound(clone), "verified native setter did not renew the lease");
                runtime.Active = false; adapter.RestoreAll(); adapter.Tick();
                Assert(ReferenceEquals(clone.font, other), "restoration lost the later native write");
            }
            finally { runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        Case("SYNTHETIC cursor-mode options support native vertical links and restore pooled or externally changed navigation", () =>
        {
            var a = new UnityEngine.UI.Selectable(); var missing = new UnityEngine.UI.Selectable(); var b = new UnityEngine.UI.Selectable();
            using var first = new WorkshopOptionLease(a, [], true);
            using var disabled = new WorkshopOptionLease(missing, [], false);
            using var last = new WorkshopOptionLease(b, [], true);
            Assert(ReferenceEquals(WorkshopOptionLease.ConnectAvailable([first, disabled, last]), a) &&
                ReferenceEquals(a.navigation.selectOnDown, b) && ReferenceEquals(b.navigation.selectOnUp, a) &&
                a.navigation.selectOnUp == null && b.navigation.selectOnDown == null && !missing.IsInteractable(), "cursor-only list failed to connect eligible neighbors");
            b.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.Automatic };
            first.Dispose(); last.Dispose();
            Assert(a.navigation.mode == UnityEngine.UI.Navigation.Mode.None && b.navigation.mode == UnityEngine.UI.Navigation.Mode.Automatic &&
                WorkshopOptionLease.ConnectAvailable([disabled]) == null, "pooled restoration overwrote newer navigation or focused a disabled option");
        });
        Case("SYNTHETIC real hint lookup skips missing/destroyed components and finds live native hint owners", () =>
        {
            var dead = new HFPadSupport.Hints.KeyTooltip { Destroyed = true };
            var live = new HFPadSupport.Hints.KeyTipInfoLine();
            var text = new TMP_Text { Parents = [null, dead, new Component(), live] };
            Assert(HintTarget.Find(null) == null && HintTarget.Find(dead) == null && ReferenceEquals(HintTarget.Find(text), live), "null/destroyed component blocked live hint");
            SyntheticFault.Mode = "ParentEnumeration";
            try { HintTarget.Find(text); throw new Exception("real enumeration error swallowed"); }
            catch (InvalidOperationException error) { var lines = new List<string>(); HF1TW.Core.DebugSafeException.ReportLocal(error, "HintTargetDiagnostic SYNTHETIC TEST ONLY", x => lines.Add(x.ToString()!)); Assert(lines.Any(x => x.Contains("SYNTHETIC native cause") && x.Contains("HintTarget.Find")), "root/inner/native lookup stack lost"); }
            finally { SyntheticFault.Mode = ""; }
        });
        Case("SYNTHETIC ordinary pooled TMP rows preserve each native pair with one shared recipe, atlas and alternate weight", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics);
            var firstOriginal = OriginalFont(); var secondOriginal = OriginalFont();
            secondOriginal.material = firstOriginal.material; secondOriginal.atlasTextures = firstOriginal.atlasTextures;
            var nativePreset = new Material(firstOriginal.material) { mainTexture = null };
            var templates = new TMP_Text[] { new TextMeshProUGUI { font = firstOriginal }, new TextMeshPro { font = secondOriginal },
                new TextMeshProUGUI { font = firstOriginal, fontSharedMaterial = nativePreset } };
            var originalInstance = new Material(firstOriginal.material);
            templates[0].m_fontMaterial = originalInstance;
            try
            {
                foreach (var label in templates) adapter.Apply(label);
                var roots = templates.Select(label => label.font).ToArray();
                Assert(roots.Distinct().Count() == 3 && roots.All(f => ReferenceEquals(f.material, roots[0].material) &&
                    ReferenceEquals(f.atlasTexture, roots[0].atlasTexture)), "identity lost or private atlas/material duplicated");
                var copies = Enumerable.Range(0, 31).Select(i => (i % 3 == 1 ? (TMP_Text)new TextMeshPro() : new TextMeshProUGUI())).ToArray();
                long bytes = run.Assets.EstimatedBytes; long atlas = run.Assets.AtlasBytes; int loads = UnityEngine.TextCore.LowLevel.FontEngine.Loads;
                for (int i = 0; i < copies.Length; i++)
                {
                    var c = copies[i]; c.font = roots[i % 3];
                    c.m_cached_TextElement = c.m_Ellipsis = c.m_Underline = new TMP_Character(95, c.font, new UnityEngine.TextCore.Glyph(2));
                    adapter.Apply(c); adapter.Apply(c);
                    Assert(adapter.Bound(c) && ReferenceEquals(c.font, roots[i % 3]), "clone lost its exact source");
                }
                Assert(run.Assets.EstimatedBytes == bytes && run.Assets.AtlasBytes == atlas && UnityEngine.TextCore.LowLevel.FontEngine.Loads == loads,
                    "same source rows repeated native work or allocated additional font resources");
                var tight = new TMP_Text { font = firstOriginal, fontSharedMaterial = new Material(firstOriginal.material) };
                Set(run.Assets, "otherBytes", (Func<long>)(() => FontTextPolicy.AtlasByteBudget - bytes));
                adapter.Apply(tight);
                Assert(!adapter.Bound(tight) && adapter.Bound(copies[0]) && run.Assets.EstimatedBytes == bytes &&
                    run.Logs.Any(line => line.Contains("FontTableBudget")), "failed new pair leaked resources or revoked healthy rows");
                Set(run.Assets, "otherBytes", (Func<long>)(() => 0)); adapter.RetryRejectedTargets();
                SyntheticFault.Mode = "ParentEnumeration"; adapter.Apply(tight); SyntheticFault.Mode = "";
                Assert(adapter.Bound(tight) && run.Logs.Any(line => line.Contains("TmpBindingDiagnostic") && line.Contains("SYNTHETIC native cause")),
                    "optional classification failure blocked the recovered ordinary pair");
                Assert(run.Assets.EnsureCharacter(65, TaiwanFontWeight.Bold), "bold unavailable");
                var bold = run.Assets.GlyphFont(roots[0], null, 65, TaiwanFontWeight.Bold);
                Assert(roots.All(f => ReferenceEquals(f.fontWeightTable[7].regularTypeface, bold) &&
                    ReferenceEquals(run.Assets.GlyphFont(f, null, 65, TaiwanFontWeight.Bold), bold)), "different source pair duplicated bold variant");
                var late = new TMP_Text { font = roots[1] };
                runtime.Active = false; adapter.RestoreAll(); adapter.RestoreInheritedOnEnable(late); adapter.Tick();
                Assert(ReferenceEquals(late.font, secondOriginal) && ReferenceEquals(templates[0].m_fontMaterial, originalInstance), "late clone or template cache not restored");
                for (int i = 0; i < copies.Length; i++)
                {
                    var native = i % 3 == 1 ? secondOriginal : firstOriginal; var c = copies[i];
                    Assert(ReferenceEquals(c.font, native) && ReferenceEquals(c.fontSharedMaterial, i % 3 == 2 ? nativePreset : native.material) &&
                        ReferenceEquals(c.m_currentFontAsset, native) && c.m_fontMaterial == null && c.m_cached_TextElement == null &&
                        ReferenceEquals(c.m_Ellipsis?.textAsset, native) && ReferenceEquals(c.m_Underline?.textAsset, native), "clone inherited a sibling cache or wrong native material");
                }
                runtime.Active = true; adapter.Apply(late); adapter.NativeWriting(late);
                late.font = firstOriginal; late.fontSharedMaterial = nativePreset; adapter.Apply(late);
                Assert(ReferenceEquals(late.font, roots[2]), "pooled native setter failed to renew provenance");
            }
            finally { runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        Case("SYNTHETIC source loss and a foreign material are isolated, diagnosable and retryable after a native change", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics);
            var original = OriginalFont(); var template = new TMP_Text { font = original }; adapter.Apply(template);
            var root = template.font;
            var replaced = new Material(root.material);
            var changed = new TextMeshProUGUI { font = root, fontSharedMaterial = replaced, text = "SYNTHETIC PRIVATE INPUT" };
            var owner = new Component(); changed.gameObject.Components.Add(owner);
            try
            {
                for (int i = 0; i < 50; ++i) adapter.Apply(changed);
                Assert(!adapter.Bound(changed) && ReferenceEquals(replaced, changed.fontSharedMaterial), "external material taken over");
                original.Destroyed = true;
                var missing = new TMP_Text { font = root }; adapter.Apply(missing); adapter.Apply(missing);
                var canonical = new TMP_Text { font = run.Assets.Primary(original.material) }; adapter.Apply(canonical);
                var notices = run.Logs.Where(x => x.Contains("status=InheritedSourceDeferred")).ToArray();
                Assert(notices.Length == 3 && notices.Any(x => x.Contains("reason=OriginalFontUnavailable")) && notices.Any(x => x.Contains("reason=NoLabelOrigin")) &&
                    notices.Any(x => x.Contains("reason=InheritedMaterialChanged") && x.Contains("targetType=TMPro.TextMeshProUGUI") &&
                        x.Contains("hierarchy=") && x.Contains("UnityEngine.Component") && x.Contains("observedMaterialId=" + replaced.GetInstanceID()) &&
                        x.Contains("sourceGeneration=" + run.Assets.Generation)) && !notices.Any(x => x.Contains(changed.text)), "source refusal lacks bounded target identity");
                var next = OriginalFont(); next.material = original.material; next.atlasTextures = original.atlasTextures;
                typeof(UnityEngine.Object).GetField("id", Fields)!.SetValue(next, original.GetInstanceID());
                changed.font = next; adapter.Apply(changed);
                Assert(adapter.Bound(changed) && !ReferenceEquals(root, changed.font), "recycled source ID reused a dead origin");
                var foreignMaterial = new Material(changed.fontSharedMaterial); changed.fontSharedMaterial = foreignMaterial;
                adapter.Tick(); adapter.Apply(changed);
                Assert(!adapter.Bound(changed) && ReferenceEquals(changed.fontSharedMaterial, foreignMaterial), "sharing an atlas granted permission to restore foreign material");
                changed.fontSharedMaterial = next.material; adapter.Tick();
                File.WriteAllLines(Path.Combine(evidence, "inherited-source-refusals.log"), notices);
            }
            finally { original.Destroyed = false; runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        Case("SYNTHETIC unique inherited private source resumes while changed material remains untouched", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics }; var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics);
            var original = OriginalFont(); original.material.renderQueue = 985;
            var first = new TMP_Text { font = original };
            try
            {
                adapter.Apply(first); var clone = new TMP_Text { font = first.font }; adapter.Apply(clone);
                Assert(adapter.Bound(clone), "unique inherited original skipped");
                var foreign = new TMP_Text { font = first.font, fontSharedMaterial = new Material(first.font.material) };
                var material = foreign.fontSharedMaterial; adapter.Apply(foreign);
                Assert(!adapter.Bound(foreign) && ReferenceEquals(foreign.fontSharedMaterial, material) && run.Diagnostics.Faults == 0, "external material claimed");
                runtime.Active = false; adapter.RestoreAll(); adapter.Tick();
                Assert(ReferenceEquals(clone.font, original), "clone original restore lost");
            }
            finally { runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        Case("SYNTHETIC only the bound Iansui laptop time borrows single-line autosizing and restores it on unwind", () =>
        {
            var run = new Run(fontId: "iansui"); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics, SelectedFontId = "iansui" };
            var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics); var owner = new SyntheticLaptopDate();
            var time = owner.timeText = new TextMeshPro { font = OriginalFont(), text = "\u4e0b\u5348 06:10", enableAutoSizing = true };
            var date = owner.dateText = new TextMeshPro { font = time.font, text = "SYNTHETIC DATE", enableAutoSizing = true };
            owner.gameObject.Components.Add(owner); time.gameObject.transform.parent = date.gameObject.transform.parent = owner.gameObject.transform;
            try
            {
                adapter.Apply(time); adapter.Apply(date);
                Assert(adapter.BeginClockMesh(date) == null && date.enableWordWrapping, "date layout modified");
                var scope = adapter.BeginClockMesh(time);
                Assert(scope != null && !time.enableWordWrapping && adapter.BeginClockMesh(time) == null, "unwrapped pass or nested borrow failed");
                var fault = new IOException("SYNTHETIC native mesh failure"); Exception? observed = null;
                try { try { throw fault; } finally { scope!.End(); } }
                catch (IOException error) { observed = error; }
                Assert(ReferenceEquals(fault, observed) && time.enableWordWrapping && time.fontSizeMax == 72 &&
                    time.text == "\u4e0b\u5348 06:10", "native exception, layout or time content lost");
                time.enableAutoSizing = false; Assert(adapter.BeginClockMesh(time) == null, "fixed-size label incorrectly borrowed");
                time.enableAutoSizing = true; time.enableWordWrapping = false;
                Assert(adapter.BeginClockMesh(time) == null && !time.enableWordWrapping, "existing native unwrapped state changed");
                time.enableWordWrapping = true; owner.timeText = date; Assert(adapter.BeginClockMesh(time) == null, "reassigned owner still borrowed");
                owner.timeText = time;
                Assert(adapter.BeginClockMesh(time) != null, "eligible time could not borrow again");
                runtime.Active = false; adapter.RestoreAll(); Assert(time.enableWordWrapping, "disable during native generation left wrapping off");
                runtime.Active = true; runtime.SelectedFontId = "jhenghei-ui"; adapter.Apply(time);
                Assert(adapter.BeginClockMesh(time) == null && time.enableWordWrapping, "another selected font changed the clock layout");
            }
            finally { runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        Case("SYNTHETIC startup timing is bounded without rasterization or file scans", () =>
        {
            var records = new List<string>(); int loads = UnityEngine.TextCore.LowLevel.FontEngine.Loads;
            using (var timing = new StartupTiming("SYNTHETIC TEST ONLY", records.Add)) for (int i = 0; i < 100; ++i) timing.Stage("Stage" + i);
            Assert(records.Count == 32 && records.All(x => x.Contains("processId=") && x.Contains("stageMs=") && x.Contains("cause=UNCONFIRMED")) && UnityEngine.TextCore.LowLevel.FontEngine.Loads == loads, "unbounded logging or extra font work");
        });
        Case("SYNTHETIC seven source identities and real requested weights share one catalog", () =>
        {
            Assert(FontSourceCatalog.All.Length == 7 && FontSourceCatalog.All.Select(x => x.Id).Distinct().Count() == 7 && FontSourceCatalog.Find("kaiu") == null, "seven exact sources required");
            foreach (var spec in FontSourceCatalog.All)
            {
                var source = new JhengHeiFontSource(fontDirectory, fontId: spec.Id); source.ValidateRequiredGlyphs();
                Assert(source.Primary.Count() == 1, "catalog eagerly required optional weights");
                foreach (var weight in Enum.GetValues<TaiwanFontWeight>())
                {
                    var face = source.PrimaryFace(weight);
                    Assert(spec.Families.Contains(face.Face.Family), "source family lost");
                    Assert(spec.Style(weight).Length != 0 || face.Face.Weight == 400 && ReferenceEquals(face, source.PrimaryFace(TaiwanFontWeight.Regular)), "invented face for single Regular source");
                }
            }
        });
        Case("SYNTHETIC Light hole uses the same JhengHei Regular while other weights stay primary", () =>
        {
            var source = new JhengHeiFontSource(fontDirectory); MaskGlyph(source.PrimaryFace(TaiwanFontWeight.Light), 0x2c9);
            Assert(source.Resolve(0x2c9, TaiwanFontWeight.Light)!.Face.Weight == 400, "Light hole rejected source or used another family");
            Assert(source.Resolve(0x81fa, TaiwanFontWeight.Light)!.Face.Weight == 290, "unrelated Light text lost its real face");
            Assert(source.PrimaryFace(TaiwanFontWeight.Regular).Face.Weight == 400 && source.PrimaryFace(TaiwanFontWeight.Bold).Face.Weight == 700, "unrelated weights lost");
        }); Fixtures();
        Case("SYNTHETIC missing optional Bold and Light do not block installed Regular", () =>
        {
            var spec = FontSourceCatalog.Find("source-han-sans-tc")!;
            var saved = new Dictionary<string, byte[]>();
            try
            {
                foreach (var weight in new[] { TaiwanFontWeight.Bold, TaiwanFontWeight.Light }) { string file = Path.Combine(fontDirectory, spec.File(weight)); saved.Add(file, File.ReadAllBytes(file)); File.Delete(file); }
                var source = new JhengHeiFontSource(fontDirectory, fontId: spec.Id); source.ValidateRequiredGlyphs();
                foreach (var weight in Enum.GetValues<TaiwanFontWeight>()) Assert(ReferenceEquals(source.PrimaryFace(weight), source.PrimaryFace(TaiwanFontWeight.Regular)), "optional face absence changed Regular availability");
            }
            finally { foreach (var file in saved) File.WriteAllBytes(file.Key, file.Value); }
        });
        Case("SYNTHETIC one inkless visible Iansui glyph uses JhengHei while legal blank stays selected", () =>
        {
            string path = Path.Combine(fontDirectory, "Iansui-Regular.ttf"); byte[] saved = File.ReadAllBytes(path);
            try
            {
                var chars = new (uint, uint)[] { (32, 1), (95, 2), (0x2026, 3), (0x25a1, 4), (0x81fa, 5), (0x2c9, 903) };
                File.WriteAllBytes(path, Font("Iansui", "Regular", 400, chars, false, new uint[] { 1, 903 }));
                var run = new Run(fontId: "iansui"); var root = run.Root();
                Assert(run.Sources.PrimaryFace(TaiwanFontWeight.Regular).Face.HasOutline(903) == false, "observed inkless shape not reproduced");
                Assert(run.Assets.EnsureCharacter(0x2c9, TaiwanFontWeight.Regular), "real JhengHei fallback missing");
                var font = Lookup(run, root, 0x2c9, TaiwanFontWeight.Regular);
                Assert(font.faceInfo.familyName == "Microsoft JhengHei UI" && font.characterLookupTable[0x2c9].glyphIndex == 31, "inkless glyph or square claimed as supplied glyph");
                Assert(run.Sources.Resolve(32, TaiwanFontWeight.Regular)!.Face.Family == "Iansui", "legal blank replaced");
            }
            finally { File.WriteAllBytes(path, saved); }
        });
        Case("SYNTHETIC TextCore null sentinel excludes stale inkless glyphs", () =>
        {
            var run = new Run(false); SyntheticFault.Mode = "StaleBuffer";
            foreach (var weight in Enum.GetValues<TaiwanFontWeight>()) Assert(run.Assets.Ensure(new uint[] { 95, 32, 0x2026, 0x25a1, 0x81fa }, weight), "stale glyph crossed sentinel");
            Assert(run.Assets.GlyphCount == 15, "valid prefix coverage differs");
        });
        Case("SYNTHETIC one glyph failure restores only its target after parser unwinds", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics); var original = OriginalFont();
            var bad = new TMP_Text { font = original }; var good = new TMP_Text { font = OriginalFont() };
            try
            {
                adapter.Apply(bad); adapter.Apply(good); var owned = bad.font;
                SyntheticFault.Parsing = true; SyntheticFault.Mode = "Pixels"; var font = owned; var weight = FontWeight.Regular;
                adapter.Character(bad, 0x247e5, ref font, FontStyles.Normal, ref weight);
                Assert(runtime.Active && runtime.Failures == 0 && bad.MeshUpdates == 0 && ReferenceEquals(bad.font, owned) && ReferenceEquals(font, original), "global failure or unsafe synchronous parser restore");
                SyntheticFault.Parsing = false; SyntheticFault.Mode = ""; adapter.Tick();
                Assert(ReferenceEquals(bad.font, original) && adapter.Bound(good) && runtime.Active && runtime.Failures == 0, "bad target revoked good target");
                adapter.Apply(bad); Assert(ReferenceEquals(bad.font, original), "failed target retried every frame");
                adapter.RetryRejectedTargets(); adapter.Apply(bad); Assert(adapter.Bound(bad), "explicit retry unavailable");
            }
            finally { SyntheticFault.Parsing = false; SyntheticFault.Mode = ""; runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        Case("SYNTHETIC single Regular does not claim real Bold or Light and shares its atlas", () =>
        {
            var run = new Run(fontId: "iansui"); var root = run.Root();
            foreach (var weight in Enum.GetValues<TaiwanFontWeight>())
            {
                Assert(run.Assets.EnsureCharacter(0x81fa, weight), "single Regular glyph missing");
                var font = Lookup(run, root, 0x81fa, weight);
                Assert(font.faceInfo.familyName == "Iansui" && font.faceInfo.styleName == "Regular" && !run.Assets.ExactTypeface(font, TaiwanFontWeight.Bold), "invented Bold or Light face");
            }
            Assert(run.Sources.Primary.Count() == 1 && run.Assets.PageCount == 1 && root.fontWeightTable[3].regularTypeface == null && root.fontWeightTable[7].regularTypeface == null, "duplicate atlas or false alternate face");
        });
        Case("SYNTHETIC missing and invalid selected Regular preserve exact source failures", () =>
        {
            string path = Path.Combine(fontDirectory, "Iansui-Regular.ttf"); byte[] saved = File.ReadAllBytes(path);
            try
            {
                File.Delete(path);
                try { _ = new JhengHeiFontSource(fontDirectory, fontId: "iansui"); throw new Exception("missing source accepted"); }
                catch (FileNotFoundException error) { Assert(error.FileName == path && error.Message.StartsWith("FontSourceNotInstalled:iansui/", StringComparison.Ordinal), "missing source location lost"); }
                File.WriteAllBytes(path, Font("SYNTHETIC wrong family", "Regular", 400, new (uint, uint)[] { (65, 1) }, false));
                try { _ = new JhengHeiFontSource(fontDirectory, fontId: "iansui"); throw new Exception("wrong face accepted"); }
                catch (InvalidDataException error) { Assert(error.Message == "InstalledFontFaceIdentity" && error.Data.Contains("expected") && error.Data.Contains("observed"), "face first cause lost"); }
            }
            finally { File.WriteAllBytes(path, saved); }
        });
        Case("SYNTHETIC source switch restores exact original owner without destroying retained old resources", () =>
        {
            var first = new Run(); var second = new Run(fontId: "iansui"); var runtime = new TaiwanFontRuntime { Diagnostics = first.Diagnostics };
            var a = new TmpFontAdapter(runtime, first.Assets, first.Diagnostics); var b = new TmpFontAdapter(runtime, second.Assets, second.Diagnostics);
            var original = OriginalFont(); var label = new TMP_Text { font = original };
            try
            {
                a.Apply(label); var old = label.font; label.RetainMeshOnRefresh = true; label.textInfo.meshInfo = [new() { material = old.material }];
                a.RestoreAll(); runtime.SelectedFontId = "iansui"; b.Apply(label);
                Assert(second.Assets.Owns(label.font) && first.Assets.Published, "new source not bound or old referenced assets released");
                label.RetainMeshOnRefresh = false; runtime.Active = false; b.RestoreAll(); a.Tick(); b.Tick();
                Assert(ReferenceEquals(label.font, original) && ReferenceEquals(label.fontSharedMaterial, original.material), "cross-source original lost");
            }
            finally { runtime.Active = false; label.RetainMeshOnRefresh = false; a.RestoreAll(); b.RestoreAll(); a.Tick(); b.Tick(); }
        });
        Case("SYNTHETIC family aliases belong only to their own collection face", () =>
        {
            var left = Font("Iansui", "Regular", 400, [(65, 2)], false);
            var right = Font("SYNTHETIC other face", "Regular", 400, [(65, 2)], false);
            var collection = new byte[20 + left.Length + right.Length]; "ttcf"u8.CopyTo(collection);
            Write32(collection, 8, 2); Write32(collection, 12, 20); Write32(collection, 16, (uint)(20 + left.Length));
            void AddFace(byte[] face, int offset)
            {
                face.CopyTo(collection, offset);
                int count = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(face.AsSpan(4));
                for (int i = 0; i < count; i++)
                {
                    int index = 20 + 16 * i;
                    uint local = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(face.AsSpan(index));
                    Write32(collection, offset + index, local + (uint)offset);
                }
            }
            AddFace(left, 20); AddFace(right, 20 + left.Length);
            Assert(new SfntFace(collection, 0).FamilyAliases.Contains("\u82ab\u837d") &&
                !new SfntFace(collection, 0).FamilyAliases.Contains("SYNTHETIC other face") &&
                !new SfntFace(collection, 1).FamilyAliases.Contains("\u82ab\u837d"), "name records crossed a TTC face boundary");
            // Keep the historical primary-name interpretation for non-Legacy consumers. The
            // Legacy alias list alone must reject a best-ranked record pointing into face 1.
            int NameTable(int face) => (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(collection.AsSpan(face + 20));
            int U16(int offset) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(collection.AsSpan(offset));
            int leftName = NameTable(20), rightName = NameTable(20 + left.Length);
            int leftStore = leftName + U16(leftName + 4), rightStore = rightName + U16(rightName + 4);
            int otherLength = U16(rightName + 14), otherStart = rightStore + U16(rightName + 16);
            Write16(collection, leftName + 14, otherLength); Write16(collection, leftName + 16, otherStart - leftStore);
            var malformed = new SfntFace(collection, 0);
            Assert(malformed.LegacyFamily == "SYNTHETIC other face" && !malformed.FamilyAliases.Contains(malformed.LegacyFamily) &&
                malformed.FamilyAliases.Contains("Iansui") && malformed.FamilyAliases.Contains("\u82ab\u837d"), "out-of-table primary granted Legacy family authority");
        });
        foreach (var mode in new[] { "LegacyChineseName", "LegacySimilarName", "LegacyOtherFace", "LegacyMissingFamily", "LegacyWrongReadback" })
            Case("SYNTHETIC installed family exact alias and readback/" + mode, () =>
            {
                var run = new Run(fontId: "iansui"); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics, SelectedFontId = "iansui" };
                var adapter = new LegacyFontAdapter(runtime, run.Diagnostics);
                var original = new Font(); var text = new UnityEngine.UI.Text { font = original };
                try
                {
                    SyntheticFault.Mode = mode; adapter.Apply(text);
                    if (mode == "LegacyChineseName") Assert(adapter.Bound(text) && text.font!.fontNames[0] == "\u82ab\u837d", "localized face alias missing");
                    else Assert(!adapter.Bound(text) && ReferenceEquals(text.font, original) && run.Logs.Any(l => l.Contains(
                        mode == "LegacyWrongReadback" ? "LegacyDynamicFamilyReadback" : "LegacyInstalledFamily")), "unverified family admitted or cause missing");
                }
                finally { runtime.Active = false; adapter.RestoreAll(); }
            });
        Case("SYNTHETIC Legacy shares selected family and only JhengHei custom fallback", () =>
        {
            var run = new Run(fontId: "iansui"); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics, SelectedFontId = "iansui" }; var adapter = new LegacyFontAdapter(runtime, run.Diagnostics);
            var font = adapter.Font(TaiwanFontWeight.Regular);
            Assert(font.fontNames.SequenceEqual(new[] { "Iansui", "Microsoft JhengHei UI" }), "Legacy catalog differs or forbidden fallback family remains");
        });
    }
}

namespace HFPadSupport.Hints
{
    /// <summary>Named parent stand-in used to check the production hint-owner classifier.</summary>
    public class KeyTipInfoLine : Component { }
    /// <summary>Named tooltip stand-in used to verify destroyed parent handling.</summary>
    public class KeyTooltip : Component { }
    /// <summary>Represents a pooled element before the native tooltip reparents it.</summary>
    public class TooltipElement : Component { }
}
