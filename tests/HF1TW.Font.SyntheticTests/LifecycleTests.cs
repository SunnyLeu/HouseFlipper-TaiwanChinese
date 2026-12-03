// SYNTHETIC TEST ONLY. Actual product adapters; Unity references and rendering are doubles.
using HF1TW.Plugin;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

/// <summary>Synthetic lifetime regressions using the actual target and resource adapters.</summary>
internal static partial class Program
{
    /// <summary>Creates a native-looking input font with a distinct material/atlas identity for restoration assertions.</summary>
    /// <returns>A new borrowed fixture font with its own material and checked native lookup entries.</returns>
    private static TMP_FontAsset OriginalFont()
    {
        var font = new TMP_FontAsset { material = new Material(), atlasTextures = [new Texture2D(16, 16, TextureFormat.Alpha8, false)], faceInfo = new() { styleName = "Regular" } };
        font.material.mainTexture = font.atlasTexture;
        return font;
    }

    /// <summary>Runs enabled, suspended, destroyed, reentrant and incomplete restoration scenarios without a Unity player.</summary>
    private static void LifecycleCases()
    {
        Case("SYNTHETIC/quitting blocks late component, preview and source work while restoring references", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var original = OriginalFont(); var label = new TMP_Text { font = original, text = "" };
            var late = new TMP_Text { font = original, text = "A" };
            runtime.SyntheticSources(("jhenghei-ui", run.Assets));
            Assert(runtime.RequestPlayerFont(true, "jhenghei-ui", true, [label]), "initial request");
            var adapter = (TmpFontAdapter)Field(runtime, "tmp");
            Assert(adapter.Bound(label), "positive initial binding");
            var updates = label.MeshUpdates; var preparations = run.Diagnostics.ProviderPreparations;
            try
            {
                Action applicationEvent = runtime.SyntheticQuitNotification();
                applicationEvent();
                runtime.Apply(late);
                runtime.ObserveSyntheticNativeMesh(late);
                adapter.Tick();
                Assert(!runtime.Active && !adapter.Bound(late), "late enable rebound after quit");
                Assert(!runtime.RequestPlayerFont(true, "iansui", true, [late]) && !runtime.Preview([late]), "late request or preview accepted");
                Assert(!runtime.ProbeFont("iansui", out _), "source was probed after quit");
                runtime.WarmSyntheticCorpus();
                TaiwanFontRuntime.FinalProcessTotals(); applicationEvent();
                Assert(runtime.ProcessQuitting, "duplicate notifications reopened the process");
                adapter.Tick();
                Assert(ReferenceEquals(label.font, original) && ReferenceEquals(label.fontSharedMaterial, original.material), "native pair not restored");
                Assert(label.MeshUpdates == updates && late.MeshUpdates == 0 && run.Diagnostics.ProviderPreparations == preparations, "forced mesh or new provider after quit");
            }
            finally { runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        Case("SYNTHETIC/workshop clone borrows native font without changing live source", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics); var original = OriginalFont();
            var source = new TMP_Text { font = original }; TMP_Text? clone = null;
            try
            {
                adapter.Apply(source); Assert(adapter.Bound(source), "source bound");
                var owned = source.font; clone = new TMP_Text { font = owned, fontSharedMaterial = source.fontSharedMaterial };
                TmpFontAdapter.CopyNativeFont(source, clone);
                Assert(ReferenceEquals(clone.font, original), "clone must not retain the module font while disabled or non-Taiwan");
                Assert(ReferenceEquals(source.font, owned) && adapter.Bound(source), "cloning must not restore or overwrite the source component");
            }
            finally { runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        foreach (string mode in new[] { "inactive", "retained-mesh", "restore-failure" })
        {
            string scenario = mode;
            Case("SYNTHETIC/TMP same surviving label rebinds after language restoration/" + mode, () =>
            {
                var run = new Run();
                var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
                var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics);
                var original = OriginalFont();
                var label = new TMP_Text { font = original };
                try
                {
                    adapter.Apply(label);
                    Assert(adapter.Bound(label), "initial Taiwan binding");
                    label.textInfo.meshInfo = [new() { material = label.fontSharedMaterial }];
                    label.isActiveAndEnabled = scenario != "inactive";
                    label.RetainMeshOnRefresh = scenario == "retained-mesh";
                    runtime.Active = false;
                    if (scenario == "restore-failure") SyntheticFault.Mode = "RestoreMesh";
                    adapter.RestoreAll();
                    Assert(ReferenceEquals(label.font, original), "official reference on cutaway");
                    // A language may return before the next cleanup tick; no menu / scene change.
                    SyntheticFault.Mode = "";
                    runtime.Active = true;
                    label.isActiveAndEnabled = true;
                    adapter.Apply(label);
                    adapter.Tick();
                    Assert(adapter.Bound(label), "REGRESSION: our own restore was treated as foreign and prevented rebind");
                    run.Diagnostics.Snapshot(true, adapter.Count, 1, run.Assets);
                    Assert(!run.Logs.Any(line => line.Contains("reason=ForeignReference")), "self-restore poisoned owner isolation");
                    File.WriteAllLines(Path.Combine(evidence, "lifecycle-" + scenario + ".synthetic.log"), run.Logs);
                }
                finally
                {
                    SyntheticFault.Mode = "";
                    runtime.Active = false;
                    label.isActiveAndEnabled = true;
                    label.RetainMeshOnRefresh = false;
                    adapter.RestoreAll();
                    adapter.Tick();
                    Assert(adapter.Count == 0 && ReferenceEquals(label.font, original), "cleanup exact original");
                }
            });
        }
        foreach (bool pendingRestore in new[] { false, true })
            foreach (bool materialOnly in new[] { false, true })
            {
                bool pending = pendingRestore, material = materialOnly;
                Case("SYNTHETIC/TMP external owner survives scan enable and deferred retry/" + pending + "/" + material, () =>
                {
                    var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
                    var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics);
                    var original = OriginalFont(); var incoming = OriginalFont(); var label = new TMP_Text { font = original };
                    try
                    {
                        adapter.Apply(label);
                        if (pending) { label.isActiveAndEnabled = false; label.textInfo.meshInfo = [new() { material = label.fontSharedMaterial }]; runtime.Active = false; adapter.RestoreAll(); runtime.Active = true; }
                        if (material) label.m_sharedMaterial = incoming.material; else label.font = incoming;
                        for (int i = 0; i < 8; i++) { adapter.Tick(); adapter.Apply(label); }
                        Assert(material ? ReferenceEquals(label.fontSharedMaterial, incoming.material) : ReferenceEquals(label.font, incoming), "foreign reference overwritten");
                        Assert(!adapter.Bound(label), "foreign owner must remain isolated");
                    }
                    finally { runtime.Active = false; label.isActiveAndEnabled = true; label.textInfo = new(); adapter.RestoreAll(); adapter.Tick(); }
                });
            }
        Case("SYNTHETIC/TMP batch restore cost and a newer replacement lease", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics); var native = OriginalFont();
            var labels = Enumerable.Range(0, 256).Select(_ => new TMP_Text { font = native }).ToArray();
            foreach (var label in labels) adapter.Apply(label);
            int initial = adapter.Count;
            Assert(initial == labels.Length, "batch contains missing or unrelated leases");
            runtime.Active = false;
            var timer = System.Diagnostics.Stopwatch.StartNew(); adapter.RestoreAll(); timer.Stop();
            File.WriteAllText(Path.Combine(evidence, "tmp-batch-restore.json"), System.Text.Json.JsonSerializer.Serialize(new {
                evidence = "SYNTHETIC TEST ONLY", targets = initial, remaining = adapter.Count, restoreTicks = timer.ElapsedTicks,
                frequency = System.Diagnostics.Stopwatch.Frequency }));
            Assert(adapter.Count == 0 && labels.All(l => ReferenceEquals(l.font, native)), "batch restoration incomplete");
            // A newer lease can be installed synchronously by a callback during the old mesh refresh.
            var target = labels[0]; var next = OriginalFont(); runtime.Active = true; adapter.Apply(target);
            target.MeshBuilder = _ =>
            {
                target.MeshBuilder = null;
                bool previous = runtime.Mutating; runtime.Mutating = false;
                try { adapter.NativeWriting(target); target.font = next; adapter.Apply(target); }
                finally { runtime.Mutating = previous; }
            };
            try { adapter.RestoreAll(); Assert(adapter.Bound(target), "outer retirement removed a newer lease"); }
            finally { target.MeshBuilder = null; runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
            Assert(ReferenceEquals(target.font, next), "newer lease restored wrong native font");
        });
        Case("SYNTHETIC/TMP pooled material rejection follows verified native pair", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics);
            var old = OriginalFont(); var next = OriginalFont();
            var label = new TMP_Text { font = old }; var peer = new TMP_Text { font = next };
            try
            {
                adapter.Apply(label); adapter.RejectTarget(label, true, "Synthetic invalid material");
                for (int i = 0; i < 4; i++) adapter.Tick();
                adapter.Apply(label); adapter.Apply(peer);
                Assert(!adapter.Bound(label) && adapter.Bound(peer), "rejection spread or old pair retried");
                adapter.NativeWriting(label);
                var noChange = adapter.CaptureRejectedWrite(label, old);
                adapter.ObserveRejectedWrite(label, noChange); adapter.CompleteNativeWrite(label); adapter.Apply(label);
                Assert(!adapter.Bound(label), "native setter without change cleared rejection");
                adapter.NativeWriting(label);
                var change = adapter.CaptureRejectedWrite(label, next);
                label.font = next;
                adapter.ObserveRejectedWrite(label, change); adapter.Apply(label);
                Assert(!adapter.Bound(label), "rebound before outer writer committed");
                adapter.CompleteNativeWrite(label); adapter.Apply(label);
                Assert(adapter.Bound(label), "new verified source pair did not rebind");
                runtime.Active = false; adapter.RestoreAll();
                Assert(ReferenceEquals(label.font, next) && ReferenceEquals(label.fontSharedMaterial, next.material), "wrong native pair restored");
            }
            finally { runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        Case("SYNTHETIC/TMP verified native writer renews a previously foreign lease", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics); var original = OriginalFont(); var next = OriginalFont(); var label = new TMP_Text { font = original };
            adapter.Apply(label); adapter.ForeignWriting(label); label.font = next; adapter.Apply(label); Assert(!adapter.Bound(label), "foreign renewed without native writer");
            adapter.NativeWriting(label); adapter.Apply(label); Assert(adapter.Bound(label), "verified native write could not renew");
            runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); Assert(ReferenceEquals(label.font, next), "new native original lost");
        });
        Case("SYNTHETIC/TMP failed restore retries without losing the lease or original exception", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics); var original = OriginalFont(); var label = new TMP_Text { font = original };
            adapter.Apply(label); runtime.Active = false; SyntheticFault.Mode = "RestoreMesh"; adapter.RestoreAll(); adapter.Tick();
            Assert(adapter.Count == 1, "failed restore lease discarded");
            SyntheticFault.Mode = ""; adapter.Tick();
            Assert(adapter.Count == 0 && ReferenceEquals(label.font, original), "restore did not retry");
            Assert(run.Logs.Any(l => l.Contains("System.InvalidOperationException") && l.Contains("SYNTHETIC restore mesh root") && l.Contains("SYNTHETIC inner source") && l.Contains("ForceMeshUpdate")), "original chain lost");
            run.Diagnostics.Snapshot(true, adapter.Count, 1, run.Assets);
            File.WriteAllLines(Path.Combine(evidence, "lifecycle-failure-chain.synthetic.log"), run.Logs);
        });
        Case("SYNTHETIC/native font changes during non-Taiwan retirement preserve the new original", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var tmp = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics); var legacy = new LegacyFontAdapter(runtime, run.Diagnostics);
            var label = new TMP_Text { font = OriginalFont(), isActiveAndEnabled = false }; var text = new Text { font = new Font() };
            var next = OriginalFont(); var nextLegacy = new Font();
            tmp.Apply(label); legacy.Apply(text); label.textInfo.meshInfo = [new() { material = label.fontSharedMaterial }];
            runtime.Active = false; tmp.RestoreAll(); legacy.RestoreAll();
            tmp.NativeWriting(label); legacy.NativeWriting(text); label.font = next; text.font = nextLegacy;
            tmp.Apply(label); legacy.Apply(text); Assert(!tmp.Bound(label) && !legacy.Bound(text), "non-Taiwan global binding");
            runtime.Active = true; tmp.Apply(label); legacy.Apply(text); Assert(tmp.Bound(label) && legacy.Bound(text), "native renewal blocked");
            runtime.Active = false; label.isActiveAndEnabled = true; tmp.RestoreAll(); legacy.RestoreAll(); tmp.Tick(); legacy.Tick();
            Assert(ReferenceEquals(label.font, next) && ReferenceEquals(text.font, nextLegacy), "new official original not restored");
        });
        Case("SYNTHETIC/Legacy third-party reference drift remains isolated", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new LegacyFontAdapter(runtime, run.Diagnostics); var original = new Font(); var incoming = new Font(); var label = new Text { font = original };
            adapter.Apply(label); label.font = incoming;
            for (int i = 0; i < 4; i++) { adapter.Tick(); adapter.Apply(label); }
            Assert(ReferenceEquals(label.font, incoming) && !adapter.Bound(label), "foreign Legacy owner overwritten");
            runtime.Active = false; adapter.RestoreAll(); adapter.Tick();
        });
        Case("SYNTHETIC/Legacy failed restore stays in bounded retry queue", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new LegacyFontAdapter(runtime, run.Diagnostics); var original = new Font { name = "SYNTHETIC original" }; var label = new Text { font = original };
            try
            {
                adapter.Apply(label); Assert(adapter.Bound(label), "legacy bind"); runtime.Active = false; SyntheticFault.Mode = "LegacyRestore";
                adapter.RestoreAll(); adapter.Tick(); Assert(adapter.Count == 1, "failed legacy restore lost");
                SyntheticFault.Mode = ""; adapter.Tick();
                Assert(adapter.Count == 0 && ReferenceEquals(label.font, original), "REGRESSION: inactive failure dequeued its last restore retry");
                runtime.Active = true; adapter.Apply(label); Assert(adapter.Bound(label), "legacy return binding");
            }
            finally { SyntheticFault.Mode = ""; runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
        });
        Case("SYNTHETIC/Legacy late inactive copies, source loss, external fields and recycled numeric IDs", () =>
        {
            var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
            var adapter = new LegacyFontAdapter(runtime, run.Diagnostics);
            var native = new Font(); var text = new Text { font = native }; var mesh = new TextMesh { font = native };
            var mat = new Material(); mesh.gameObject.Components.Add(new Renderer { sharedMaterial = mat });
            var scene = new Scene { handle = 821 }; var persistent = new Scene { handle = 822 };
            SceneManager.Scenes.Add(scene); TaiwanChinesePlugin.Instance = new TaiwanChinesePlugin { gameObject = new GameObject { scene = persistent } };
            try
            {
                adapter.Apply(text); adapter.Apply(mesh);
                var privateText = text.font!; var privateMesh = mesh.font; var publishedMeshMaterial = mesh.GetComponent<Renderer>()!.sharedMaterial;
                var foreign = new Text { font = privateText, fontStyle = FontStyle.Italic }; adapter.Apply(foreign);
                Assert(!adapter.Bound(foreign) && ReferenceEquals(privateText, foreign.font), "changed style overwritten");
                var late = new Text { font = privateText }; late.gameObject.activeInHierarchy = false; late.gameObject.scene = scene;
                scene.Roots.Add(late.gameObject); late.gameObject.Components.Add(late);
                var lateMesh = new TextMesh { font = privateMesh }; lateMesh.gameObject.activeInHierarchy = false; lateMesh.gameObject.scene = persistent;
                persistent.Roots.Add(lateMesh.gameObject); lateMesh.gameObject.Components.Add(lateMesh);
                var renderer = new Renderer { sharedMaterial = mesh.GetComponent<Renderer>()!.sharedMaterial };
                lateMesh.gameObject.Components.Add(renderer);
                var replaced = new Material(); var drift = new TextMesh { font = privateMesh };
                drift.gameObject.Components.Add(new Renderer { sharedMaterial = replaced }); adapter.Apply(drift);
                Assert(!adapter.Bound(drift) && ReferenceEquals(drift.GetComponent<Renderer>()!.sharedMaterial, replaced), "foreign material overwritten");
                var recycled = new Text { font = privateText };
                typeof(UnityEngine.Object).GetField("id", Fields)!.SetValue(recycled, text.GetInstanceID());
                adapter.Apply(recycled); Assert(adapter.Bound(recycled) && adapter.Bound(text), "numeric ID replaced another live lease");
                var lost = new Text { font = privateText }; native.Destroyed = true;
                for (int i = 0; i < 130; i++) run.Diagnostics.State("SYNTHETIC fill ordinary status quota");
                adapter.Apply(lost);
                Assert(!adapter.Bound(lost) && ReferenceEquals(lost.font, privateText) && run.Logs.Any(l => l.Contains("OriginalFontDestroyed")), "destroyed original used");
                native.Destroyed = false; runtime.Active = false; adapter.RestoreAll();
                Assert(ReferenceEquals(late.font, native) && ReferenceEquals(lateMesh.font, native) && ReferenceEquals(renderer.sharedMaterial, mat), "late inactive scene copy lost");
                var delayed = new Text { font = privateText }; adapter.RestoreInheritedOnEnable(delayed);
                Assert(ReferenceEquals(delayed.font, native) && ReferenceEquals(recycled.font, native), "late enable or recycled wrapper failed restoration");
                runtime.Active = true;
                var inheritedAgain = new TextMesh { font = privateMesh };
                var priorRenderer = new Renderer { sharedMaterial = publishedMeshMaterial };
                inheritedAgain.gameObject.Components.Add(priorRenderer); adapter.Apply(inheritedAgain);
                var newlyPooled = new TextMesh { font = privateMesh }; newlyPooled.gameObject.scene = persistent;
                newlyPooled.gameObject.Components.Add(newlyPooled); newlyPooled.gameObject.Components.Add(new Renderer { sharedMaterial = priorRenderer.sharedMaterial });
                persistent.Roots.Add(newlyPooled.gameObject);
                runtime.Active = false; adapter.RestoreAll();
                Assert(ReferenceEquals(newlyPooled.font, native), "republished inherited template did not schedule another restoration search");
                runtime.Active = true; adapter.Apply(delayed); Assert(adapter.Bound(delayed), "valid copy could not re-enable");
            }
            finally { native.Destroyed = false; runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); SceneManager.Scenes.Remove(scene); TaiwanChinesePlugin.Instance = null; }
        });
        Case("SYNTHETIC/Legacy double clones preserve grouped font origins and atlas costs", LegacyCloneLoad);
        Case("SYNTHETIC/Legacy getter faults isolate scene discovery, inherited restoration and preview", LegacyObservationFaults);
        foreach (bool inactive in new[] { false, true })
            Case("SYNTHETIC/registry existing and late TMP Legacy TextMesh round trips without menu/" + inactive, () => RegistryRoundTrip(inactive));
        Case("SYNTHETIC/lifecycle states retain a bounded budget after ordinary totals are exhausted", () =>
        {
            var logs = new List<string>(); var diagnostics = new FontDiagnostics(logs.Add);
            for (int i = 0; i < 200; i++) diagnostics.State("Armed");
            diagnostics.State("LanguageLifecycle phase=AfterWriter epoch=9 depth=0 language=Taiwan tmpLeases=0 legacyLeases=0 deferred=1", true);
            for (int i = 0; i < 1000; i++) diagnostics.Lifecycle("RebindReady", 9, FontTechnology.TmpUgui, i, 1, 2);
            Assert(logs.Count(l => l.Contains("LanguageLifecycle")) == 1 && logs.Count(l => l.Contains("LeaseLifecycle")) == 8, "lifecycle diagnostics suppressed or unbounded");
            File.WriteAllLines(Path.Combine(evidence, "lifecycle-quota.synthetic.log"), logs);
        });
    }

    /// <summary>Throws from only the selected native-shaped accessors of one scene target.</summary>
    private sealed class FaultingLegacyText : Text
    {
        /// <summary>Controls a target-local material exception and counts only actual failed reads.</summary>
        internal bool FailMaterial;
        internal int FailedReads;
        /// <summary>Allows loss of the native diagnostic identity independently of the material fault.</summary>
        internal bool FailIdentity;
        /// <summary>Simulates a callback throwing once after a native setter committed its reference.</summary>
        internal bool FailAfterWrite;
        /// <summary>Reads or sets the original material unless this target's read fault is active.</summary>
        public override Material material
        {
            get
            {
                if (!FailMaterial) return base.material;
                ++FailedReads;
                throw new IOException("SYNTHETIC Legacy material getter", new InvalidOperationException("SYNTHETIC native material cause"));
            }
            set => base.material = value;
        }
        /// <summary>Preserves the actual assigned field before throwing the arranged callback exception.</summary>
        public override Font? font
        {
            get => base.font;
            set { base.font = value; if (FailAfterWrite) { FailAfterWrite = false; throw new IOException("SYNTHETIC Legacy post-write callback"); } }
        }
        /// <summary>Leaves ordinary identity reads intact until the restoration test selects the secondary fault.</summary>
        public override int GetInstanceID() => FailIdentity ? throw new IOException("SYNTHETIC Legacy identity getter") : base.GetInstanceID();
    }

    /// <summary>Runs real discovery, request, preview and restoration bodies against failing and healthy native-shaped targets.</summary>
    private static void LegacyObservationFaults()
    {
        var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
        runtime.SyntheticSources(("jhenghei-ui", run.Assets));
        Assert(runtime.RequestPlayerFont(true, "jhenghei-ui", true), "initial request");
        var legacy = (LegacyFontAdapter)Field(runtime, "legacy");
        var tmp = (TmpFontAdapter)Field(runtime, "tmp");
        var registry = (TaiwanTextRegistry)Field(runtime, "registry");
        var native = new Font(); var material = new Material();
        var template = new FaultingLegacyText { font = native, material = material };
        var tmpNative = OriginalFont(); var tmpLabel = new TMP_Text { font = tmpNative };
        var scene = new Scene { handle = 826 };
        var root = new GameObject { scene = scene }; scene.Roots.Add(root); SceneManager.Scenes.Add(scene);
        var ordinary = new FaultingLegacyText { font = native, material = material, FailMaterial = true };
        var clone = new FaultingLegacyText { material = material, FailMaterial = true };
        var partial = new FaultingLegacyText { font = native, material = material, FailAfterWrite = true };
        var healthy = new Text { font = native, material = material };
        try
        {
            runtime.Apply(tmpLabel); runtime.Apply(template);
            Assert(tmp.Bound(tmpLabel) && legacy.Bound(template), "initial leases missing");
            var tmpPrivate = tmpLabel.font; var privateFont = template.font;
            long bytes = legacy.EstimatedBytes;
            clone.font = privateFont;
            foreach (var target in new Text[] { ordinary, clone, partial, healthy }) { target.gameObject = root; root.Components.Add(target); }
            registry.Reset(); registry.Tick();
            Assert(ReferenceEquals(ordinary.font, native) && ordinary.fontStyle == FontStyle.Normal && !legacy.Tracked(ordinary), "ordinary fault changed a field or fabricated ownership");
            Assert(ReferenceEquals(clone.font, privateFont) && clone.fontStyle == FontStyle.Normal && !legacy.Tracked(clone), "unverified clone fields or ownership changed");
            Assert(ReferenceEquals(partial.font, native) && !legacy.Tracked(partial), "partially committed setter lost its original");
            Assert(legacy.Bound(healthy) && ReferenceEquals(healthy.font, privateFont) && legacy.EstimatedBytes == bytes, "later target failed or allocated another group");
            Assert(tmp.Bound(tmpLabel) && ReferenceEquals(tmpLabel.font, tmpPrivate) && !run.Diagnostics.Blocked && runtime.Failures == 0, "independent TMP or core lost");
            template.FailMaterial = true;
            Assert(!runtime.Preview([template, healthy]) && legacy.Tracked(template) && ReferenceEquals(template.font, privateFont), "unreadable preview reported completion or discarded its lease");
            for (int i = 0; i < 4; i++) { runtime.Apply(ordinary); runtime.Apply(clone); Assert(!legacy.Bound(template), "unconfirmed preview reported bound"); }
            Assert(ordinary.FailedReads == 1 && clone.FailedReads == 1 && template.FailedReads == 1, "same-state callback retried a failed getter");
            // This late copy was never visited by discovery. Restoration must reach it after the failing sibling.
            var late = new Text { font = privateFont, material = material, gameObject = root }; root.Components.Add(late);
            clone.FailIdentity = true;
            Assert(runtime.RequestPlayerFont(false, "jhenghei-ui", false), "disable failed");
            Assert(ReferenceEquals(clone.font, privateFont) && ReferenceEquals(late.font, native) && ReferenceEquals(healthy.font, native) &&
                ReferenceEquals(template.font, native) && ReferenceEquals(tmpLabel.font, tmpNative), "one clone prevented independent restoration");
            int first = run.Logs.FindIndex(l => l.Contains("stage=LegacyFontAdapter.RestoreInherited ") || l.Contains("stage=LegacyFontAdapter.RestoreInherited\r") || l.Contains("stage=LegacyFontAdapter.RestoreInherited\n"));
            Assert(first >= 0 && run.Logs[first].Contains("SYNTHETIC native material cause") && run.Logs[first].Contains("unavailable") &&
                run.Logs.Skip(first + 1).Any(l => l.Contains("SYNTHETIC Legacy identity getter")), "secondary fault obscured the material error");
            foreach (var stage in new[] { "ObserveOriginal", "ObserveInherited", "Bound" })
                Assert(run.Logs.Any(l => l.Contains("stage=LegacyFontAdapter." + stage) && l.Contains("SYNTHETIC Legacy material getter") &&
                    l.Contains("get_material") && l.Contains("generation") && l.Contains("targetId")), "missing local diagnostic " + stage);
            ordinary.FailMaterial = clone.FailMaterial = template.FailMaterial = clone.FailIdentity = false;
            legacy.RestoreInheritedOnEnable(clone);
            Assert(ReferenceEquals(clone.font, native) && ReferenceEquals(ordinary.material, material) && ReferenceEquals(clone.material, material), "late recovery lost original fields");
            Assert(runtime.RequestPlayerFont(true, "jhenghei-ui", true, [ordinary, clone, template, healthy, partial, tmpLabel]), "re-enable failed");
            Assert(new Text[] { ordinary, clone, template, healthy, partial }.All(t => legacy.Bound(t)) && tmp.Bound(tmpLabel), "temporary failure poisoned a later lifecycle");
            File.WriteAllLines(Path.Combine(evidence, "legacy-observation.synthetic.log"), run.Logs);
        }
        finally
        {
            ordinary.FailMaterial = clone.FailMaterial = template.FailMaterial = clone.FailIdentity = false;
            runtime.Active = false; legacy.RestoreAll(); tmp.RestoreAll(); legacy.Tick(); tmp.Tick();
            SceneManager.Scenes.Remove(scene);
        }
    }

    /// <summary>Exercises two original faces sharing material/weight, four UI/mesh groups, and two levels of pooled copies.</summary>
    private static void LegacyCloneLoad()
    {
        var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
        Set(run.Assets, "<Generation>k__BackingField", 55221L);
        runtime.SyntheticSources(("jhenghei-ui", run.Assets));
        Assert(runtime.RequestPlayerFont(true, "jhenghei-ui", true), "valid empty-scene request");
        var adapter = (LegacyFontAdapter)Field(runtime, "legacy");
        var originals = new[] { new Font(), new Font() };
        var material = new Material(); originals[1].material = originals[0].material;
        var rows = new List<(Component Target, int Face, bool Mesh)>();
        Component Make(bool mesh, Font font, Material mat)
        {
            Component c = mesh ? new TextMesh { font = font } : new Text { font = font };
            c.gameObject.Components.Add(c);
            if (mesh) c.gameObject.Components.Add(new Renderer { gameObject = c.gameObject, sharedMaterial = mat });
            return c;
        }
        Font Current(Component c) => c is Text t ? t.font! : ((TextMesh)c).font;
        Material CurrentMaterial(Component c) => c is TextMesh ? c.GetComponent<Renderer>()!.sharedMaterial ?? throw new InvalidOperationException("Missing clone renderer material") : material;
        long initial = adapter.EstimatedBytes;
        SyntheticFault.Mode = "LegacyAtlas";
        try
        {
            foreach (bool mesh in new[] { false, true })
                for (int i = 0; i < originals.Length; i++)
                {
                    var template = Make(mesh, originals[i], material);
                    adapter.Apply(template); rows.Add((template, i, mesh));
                }
            var roots = rows.Select(r => Current(r.Target)).Distinct().ToArray();
            var layers = rows.ToArray();
            for (int depth = 0; depth < 2; depth++)
            {
                for (int i = 0; i < 31; i++)
                {
                    var source = layers[i % layers.Length];
                    var clone = Make(source.Mesh, Current(source.Target), CurrentMaterial(source.Target));
                    adapter.Apply(clone); rows.Add((clone, source.Face, source.Mesh));
                }
                layers = rows.Skip(4).ToArray();
            }
            int bound = rows.Count(r => adapter.Bound(r.Target));
            var faces = rows.Select(r => Current(r.Target)).Distinct().ToArray();
            int atlases = faces.Select(f => f.material.mainTexture).Where(t => t != null).Distinct().Count();
            long retained = adapter.EstimatedBytes - initial;
            runtime.Active = false; var timer = System.Diagnostics.Stopwatch.StartNew(); adapter.RestoreAll(); timer.Stop();
            var restored = rows.Count(r => ReferenceEquals(Current(r.Target), originals[r.Face]) && ReferenceEquals(CurrentMaterial(r.Target), material));
            File.WriteAllText(Path.Combine(evidence, "legacy-clone-load.json"), System.Text.Json.JsonSerializer.Serialize(new {
                evidence = "SYNTHETIC TEST ONLY", groups = 4, total = rows.Count, bound, restored, fonts = faces.Length,
                atlases, syntheticAtlasFormat = "256x256 Alpha8", retainedEstimatedBytes = retained, restoreTicks = timer.ElapsedTicks,
                stopwatchFrequency = System.Diagnostics.Stopwatch.Frequency, realUnityMemory = "unmeasured" }));
            Assert(roots.Length == 4 && faces.Length == 4 && atlases == 4, "source pairs were merged or clones allocated additional fonts");
            Assert(bound == rows.Count && restored == rows.Count, "double clones lost their own restored font or material");
        }
        finally { SyntheticFault.Mode = ""; runtime.Active = false; adapter.RestoreAll(); adapter.Tick(); }
    }

    /// <summary>Exercises target discovery across a scene/language round trip, including the initially inactive case.</summary>
    /// <param name="inactive">True to include the initially inactive component case in the discovery and restoration sequence.</param>
    private static void RegistryRoundTrip(bool inactive)
    {
        var run = new Run(); var runtime = new TaiwanFontRuntime { Diagnostics = run.Diagnostics };
        var tmp = new TmpFontAdapter(runtime, run.Assets, run.Diagnostics); var legacy = new LegacyFontAdapter(runtime, run.Diagnostics);
        runtime.ApplyComponent = c => { if (c is TMP_Text text) tmp.Apply(text); else legacy.Apply(c); };
        var scene = new Scene(); SceneManager.Scenes.Clear(); SceneManager.Scenes.Add(scene); Time.unscaledTime = 0;
        var originals = new Dictionary<Component, UnityEngine.Object>();
        void AddLabels()
        {
            var root = new GameObject { scene = scene, activeInHierarchy = !inactive }; scene.Roots.Add(root);
            Component[] labels = [new TextMeshProUGUI { font = OriginalFont() }, new TextMeshPro { font = OriginalFont() }, new Text { font = new Font() }, new TextMesh { font = new Font() }];
            foreach (var c in labels) { c.gameObject = root; c.isActiveAndEnabled = !inactive; root.Components.Add(c); originals.Add(c, c is TMP_Text t ? t.font : c is Text l ? l.font! : ((TextMesh)c).font!); }
            root.Components.Add(new Renderer { gameObject = root, sharedMaterial = new Material() });
        }
        AddLabels(); var registry = new TaiwanTextRegistry(runtime); registry.Reset(); registry.Tick();
        var input = new TMP_InputField { textComponent = originals.Keys.OfType<TMP_Text>().First() };
        string text = input.text, composition = input.compositionString; bool focus = input.isFocused; int caret = input.caretPosition, anchor = input.selectionAnchorPosition, selection = input.selectionFocusPosition;
        try
        {
            foreach (string code in new[] { "en", "zh-CN" })
            {
                Assert(originals.Keys.All(c => c is TMP_Text t ? tmp.Bound(t) : legacy.Bound(c)), "registry failed to bind existing labels");
                foreach (var label in originals.Keys.OfType<TMP_Text>()) label.textInfo.meshInfo = [new() { material = label.fontSharedMaterial }];
                runtime.Active = FontTextPolicy.Taiwan(code == "en" ? "English" : "Chinese Simplified", code); Assert(!runtime.Active, "non-Taiwan policy");
                tmp.RestoreAll(); legacy.RestoreAll(); registry.Tick(); tmp.Tick(); legacy.Tick();
                Assert(originals.All(p => ReferenceEquals(p.Value, p.Key is TMP_Text t ? t.font : p.Key is Text l ? l.font : ((TextMesh)p.Key).font)), "official language references not restored");
                AddLabels(); runtime.Active = FontTextPolicy.Taiwan("Chinese Traditional", "zh-TW"); runtime.Epoch++; registry.Reset();
                for (int i = 0; i < 4; i++) { registry.Tick(); tmp.Tick(); legacy.Tick(); }
                Assert(originals.Keys.All(c => c is TMP_Text t ? tmp.Bound(t) : legacy.Bound(c)), "return scan requires enable / menu event");
            }
            AddLabels(); Time.unscaledTime = 4; registry.Tick();
            Assert(originals.Keys.All(c => c is TMP_Text t ? tmp.Bound(t) : legacy.Bound(c)), "late discovery failed");
            Assert(input.text == text && input.compositionString == composition && input.isFocused == focus && input.caretPosition == caret && input.selectionAnchorPosition == anchor && input.selectionFocusPosition == selection, "input semantics changed");
        }
        finally
        {
            runtime.Active = false;
            foreach (var c in originals.Keys) { c.isActiveAndEnabled = true; c.gameObject.activeInHierarchy = true; }
            tmp.RestoreAll(); legacy.RestoreAll(); tmp.Tick(); legacy.Tick(); SceneManager.Scenes.Clear();
            Assert(tmp.Count == 0 && legacy.Count == 0 && originals.All(p => ReferenceEquals(p.Value, p.Key is TMP_Text t ? t.font : p.Key is Text l ? l.font : ((TextMesh)p.Key).font)), "disable original references");
        }
    }
}
