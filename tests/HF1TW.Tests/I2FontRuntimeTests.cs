using HF1TW.Plugin;
using HarmonyLib;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Real production scope/chain/transaction/lifetime code + offline compiled-adapter inspection.
// Object nodes below are SYNTHETIC TEST ONLY, not counterfeit Unity objects or assemblies.
/// <summary>Verifies font callback ownership and lifecycle wiring in the built plugin using controlled patch observations.</summary>
internal static class I2FontRuntimeTests
{
    /// <summary>Stop the current synthetic runtime case if its ownership or lifecycle invariant fails.</summary>
    /// <param name="value">True when the stated test invariant holds.</param>
    /// <exception cref="InvalidOperationException">The observed result violates the fixture invariant.</exception>
    private static void Assert(bool value) { if (!value) throw new InvalidOperationException("I2 runtime contract"); }
    /// <summary>Enumerate called methods in a compiled body for ownership and callback wiring assertions.</summary>
    /// <param name="m">Compiled Cecil method whose call-site operands are inspected.</param>
    /// <returns>Method operands referenced by its instructions, or an empty sequence for a method without a body.</returns>
    private static IEnumerable<MethodReference> Calls(MethodDefinition m) => m.HasBody ? m.Body.Instructions.Where(i => i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt || i.OpCode == OpCodes.Newobj).Select(i => i.Operand).OfType<MethodReference>() : [];
    /// <summary>Check compiled runtime wiring and synthetic patch-state transitions.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    internal static void Run(string root, Action<string, Action> Case)
    {
        OwnershipCases(Case);
        foreach (int failAt in new[] { -1, 0, 1, 2, 3, 4 })
        {
            int failed = failAt;
            Case("SYNTHETIC/production patch transaction rolls back partial apply/" + failed, () =>
            {
                var installed = new HashSet<int>(); var removed = new List<int>(); int[] plans = [0, 1, 2, 3, 4];
                bool success = I2FontPatchTransaction.Install(plans, () => true, p => { installed.Add(p); if (p == failed) throw new InvalidOperationException(); }, p => { removed.Add(p); installed.Remove(p); }, installed.Contains, out var rollback);
                Assert(success == (failed < 0) && rollback);
                Assert(failed < 0 ? installed.Count == 5 : installed.Count == 0 && removed.SequenceEqual(plans.Reverse()));
            });
        }
        Case("SYNTHETIC/ownership refusal precedes writes and rollback failure stays explicit", () =>
        {
            int writes = 0; Assert(!I2FontPatchTransaction.Install(new[] { 0 }, () => false, _ => writes++, _ => writes++, _ => false, out var initial) && initial && writes == 0);
            var installed = new HashSet<int>(); Assert(!I2FontPatchTransaction.Install(new[] { 0 }, () => true, p => { installed.Add(p); throw new Exception(); }, _ => throw new Exception(), installed.Contains, out var complete) && !complete && installed.Count == 1);
        });
        using var plugin = AssemblyDefinition.ReadAssembly(Path.Combine(root, "src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll"));
        var types = HF1TW.Compatibility.CanonicalAssembly.Types(plugin.MainModule.Types).ToArray();
        var facade = types.Single(t => t.Name == "I2FontRuntime");
        var runtime = types.Single(t => t.Name == "TaiwanFontRuntime");
        OwnershipWiring(root, types, runtime, Case);
        Case("COMPILED_STRUCTURE/language finalizer reconciles final getter and tracked writers remain observable", () =>
        {
            var finalizer = runtime.Methods.Single(m => m.Name == "LanguageChanged");
            Assert(finalizer.Parameters.Any(p => p.Name == "__state" && p.ParameterType.Name == "TaiwanFontRuntime"));
            Assert(finalizer.Body.Instructions.Any(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "lastTaiwan"));
            Assert(Calls(finalizer).Any(m => m.Name == "get_Taiwan") && Calls(finalizer).Any(m => m.Name == "Reset"));
            Assert(runtime.Methods.Single(m => m.Name == "get_Active").Body.Instructions.Any(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference f && f.Name == "languageDepth"));
            foreach (string name in new[] { "BeforeTmpWrite", "BeforeLegacyWrite" }) Assert(Calls(runtime.Methods.Single(m => m.Name == name)).Any(m => m.Name == "Tracked"));
        });
        Case("COMPILED_STRUCTURE/font coordinator adapters and registry never write input state or global TMP defaults", () =>
        {
            var fontTypes = types.Where(t => new[] { "TaiwanFontRuntime", "TmpFontAdapter", "LegacyFontAdapter", "TaiwanTextRegistry" }.Contains(t.Name)).ToArray();
            var calls = fontTypes.SelectMany(t => t.Methods).SelectMany(Calls).ToArray();
            var forbidden = new[] { "set_text", "SetTextWithoutNotify", "get_compositionString", "set_caretPosition", "set_selectionAnchorPosition", "set_selectionFocusPosition", "ActivateInputField", "DeactivateInputField", "SetSelectedGameObject", "SendOnValueChanged", "SendOnSubmit" };
            Assert(!calls.Any(m => forbidden.Contains(m.Name)));
            Assert(!calls.Any(m => m.DeclaringType.Name == "TMP_Settings" && m.Name.StartsWith("set_", StringComparison.Ordinal)));
            Assert(!fontTypes.SelectMany(t => t.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions).Any(i => (i.OpCode == OpCodes.Stfld || i.OpCode == OpCodes.Stsfld) && i.Operand is FieldReference f && (f.DeclaringType.Name == "TMP_InputField" || f.DeclaringType.Name == "TMP_Settings")));
        });
        Case("COMPILED_STRUCTURE/old pre-write qualification is replaced by shared native-post-write coordinator", () =>
        {
            Assert(!facade.Methods.Any(m => m.Name == "Qualified" || m.Name == "BeforeFont"));
            Assert(Calls(facade.Methods.Single(m => m.Name == "Start")).Any(m => m.DeclaringType.Name == "TaiwanFontRuntime" && m.Name == "Start"));
            Assert(runtime.Methods.Any(m => m.Name == "AfterNative") && runtime.Methods.Any(m => m.Name == "AfterTmpWrite"));
        });
        Case("COMPILED_STRUCTURE/native finalizers preserve original exception object", () =>
        {
            foreach (string name in new[] { "AfterNative", "EngineException", "LanguageChanged" }) Assert(runtime.Methods.Single(m => m.Name == name).ReturnType.FullName == "System.Exception");
            Assert(!Calls(runtime.Methods.Single(m => m.Name == "BeforeNative")).Any(m => m.Name == "set_text" || m.Name == "set_font"));
        });
        Case("COMPILED_STRUCTURE/real identity full-signature raw CIL and patch readback remain mandatory", () =>
        {
            var contract = types.Single(t => t.Name == "FontHookContract");
            Assert(WorkshopBindingTests.FollowCalls(contract.Methods.Single(m => m.Name == "Verify")).Any(m => m.Name == "GetILAsByteArray"));
            Assert(WorkshopBindingTests.FollowCalls(runtime.Methods.Single(m => m.Name == "Start")).Any(m => m.DeclaringType.Name == "I2FontPatchTransaction"));
            Assert(runtime.Methods.Any(m => m.Name == "PatchesAreExact"));
        });
        Case("COMPILED_STRUCTURE/registry is incremental with no global per-frame discovery", () =>
        {
            var registry = types.Single(t => t.Name == "TaiwanTextRegistry");
            var calls = registry.Methods.SelectMany(Calls).ToArray();
            Assert(!calls.Any(m => m.Name.Contains("FindObjects", StringComparison.Ordinal)));
            Assert(calls.Any(m => m.Name == "GetRootGameObjects") && calls.Any(m => m.Name == "GetChild"));
            Assert(!Calls(runtime.Methods.Single(m => m.Name == "Tick")).Any(m => m.Name == "get_text"));
        });
        Case("COMPILED_STRUCTURE/three-dimensional restore avoids native shared-material loader", () =>
        {
            var restore = types.Single(t => t.Name == "TmpFontAdapter").Methods.Single(m => m.Name == "Restore");
            Assert(!Calls(restore).Any(m => m.Name == "set_font"));
            Assert(Calls(restore).Any(m => m.Name == "SetValue") && Calls(restore).Any(m => m.Name == "Retained"));
        });
        Case("COMPILED_STRUCTURE/actual quit totals are wired independently of startup snapshot", () =>
        {
            var pluginType = types.Single(t => t.Name == "TaiwanChinesePlugin");
            var notification = runtime.Methods.Single(m => m.Name == "FinalProcessTotals");
            var onQuit = Calls(pluginType.Methods.Single(m => m.Name == "OnApplicationQuit")).First();
            Assert(onQuit.FullName == notification.FullName);
            var start = runtime.Methods.Single(m => m.Name == "Start");
            Assert(start.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldftn && i.Operand is MethodReference callback && callback.FullName == notification.FullName));
            Assert(Calls(start).Any(m => m.Name == "add_quitting"));
            Assert(Calls(notification).Any(m => m.DeclaringType.FullName == runtime.FullName && m.Name == "Quit"));
            var quit = Calls(runtime.Methods.Single(m => m.Name == "Quit")).Select(m => m.Name).ToList();
            Assert(quit.IndexOf("set_Quitting") >= 0 && quit.IndexOf("set_Quitting") < quit.IndexOf("RestoreAll") && quit.Contains("Snapshot") && !quit.Contains("Cancel"));
            Assert(Calls(runtime.Methods.Single(m => m.Name == "AfterNative")).Any(m => m.Name == "Exit"));
            Assert(Calls(runtime.Methods.Single(m => m.Name == "get_Active")).Any(m => m.Name == "get_PublicationOpen"));
            Assert(Calls(runtime.Methods.Single(m => m.Name == "get_PublicationOpen")).Any(m => m.Name == "get_Quitting"));
            Assert(Calls(runtime.Methods.Single(m => m.Name == "ComponentReady")).Any(m => m.DeclaringType.Name == "LegacyFontAdapter" && m.Name == "RestoreInheritedOnEnable"));
            Assert(Calls(runtime.Methods.Single(m => m.Name == "AfterTmpWrite")).Any(m => m.Name == "ObserveRejectedWrite"));
            Assert(Calls(runtime.Methods.Single(m => m.Name == "AfterNative")).Any(m => m.Name == "CompleteNativeWrite"));
        });
    }

    /// <summary>Distinct synthetic identities for the owned callbacks, cooperating translation hook and foreign party.</summary>
    private const string Own = "SYNTHETIC.font.owner", Translation = "SYNTHETIC.translation.owner", Foreign = "SYNTHETIC.thirdparty.owner";
    /// <summary>First synthetic host method used for ownership observations.</summary>
    private static void Target() { }
    /// <summary>Second target used to verify that one method's ownership does not cover another.</summary>
    private static void SecondTarget() { }
    /// <summary>Unrelated method that must never acquire cleanup authority.</summary>
    private static void Unrelated() { }
    /// <summary>Synthetic language writer used to test an explicitly allowed overlap.</summary>
    private static void NativeWriter() { }
    /// <summary>Owned prefix identity for exact callback comparison.</summary>
    private static void OwnPrefix() { }
    /// <summary>Owned postfix identity for exact callback comparison.</summary>
    private static void OwnPostfix() { }
    /// <summary>Owned transpiler identity for testing patch-kind isolation.</summary>
    private static void OwnTranspiler() { }
    /// <summary>Owned finalizer identity used to verify exact removal authority.</summary>
    private static void OwnFinalizer() { }
    /// <summary>Foreign callback identity injected into synthetic patch snapshots.</summary>
    private static void ForeignCallback() { }
    /// <summary>Look up a test callback by exact static method name.</summary>
    /// <param name="name">Exact name of a private static callback declared by the fixture.</param>
    /// <returns>Reflection identity used in the simulated Harmony record.</returns>
    private static MethodInfo Method(string name) => typeof(I2FontRuntimeTests).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!;
    /// <summary>Build an offline Harmony patch record with a controlled owner and ordering.</summary>
    /// <param name="callback">Method implementing this simulated handler.</param>
    /// <param name="owner">Owner string recorded for the handler.</param>
    /// <param name="priority">Harmony ordering priority recorded for the handler.</param>
    /// <returns>A Harmony patch descriptor without installing a callback.</returns>
    private static Patch Patch(MethodInfo callback, string owner, int priority = Priority.Last) => new(callback, 0, owner, priority, [], [], false);
    /// <summary>Assemble callback records by patch kind without patching any host method.</summary>
    /// <param name="patches">Kind and descriptor for each synthetic callback observed on one method.</param>
    /// <returns>Read-only Harmony snapshot grouped by callback kind.</returns>
    private static Patches Snapshot(IEnumerable<(FontPatchKind Kind, Patch Patch)> patches)
    {
        var values = patches.ToArray();
        Patch[] Get(FontPatchKind kind) => values.Where(p => p.Kind == kind).Select(p => p.Patch).ToArray();
        return new Patches(Get(FontPatchKind.Prefix), Get(FontPatchKind.Postfix), Get(FontPatchKind.Transpiler), Get(FontPatchKind.Finalizer), Get(FontPatchKind.ILManipulator));
    }
    /// <summary>Flatten a synthetic patch snapshot while preserving each record's kind.</summary>
    /// <param name="patches">Possibly absent patch metadata for one method.</param>
    /// <returns>Callback-kind and descriptor pairs in the synthetic snapshot.</returns>
    private static IEnumerable<(FontPatchKind Kind, Patch Patch)> Entries(Patches? patches) =>
        Enum.GetValues<FontPatchKind>().SelectMany(kind => FontPatchOwnership.Values(patches, kind).Select(patch => (kind, patch)));
    /// <summary>Generate the complete owned callback set expected for a test plan.</summary>
    /// <returns>The four expected callback kinds paired with the fixture's owned handler identities.</returns>
    private static (FontPatchKind Kind, Patch Patch)[] OwnPatches() => [
        (FontPatchKind.Prefix,Patch(Method(nameof(OwnPrefix)),Own)),
        (FontPatchKind.Postfix,Patch(Method(nameof(OwnPostfix)),Own)),
        (FontPatchKind.Transpiler,Patch(Method(nameof(OwnTranspiler)),Own)),
        (FontPatchKind.Finalizer,Patch(Method(nameof(OwnFinalizer)),Own))];
    /// <summary>Construct the expected callback identities for one synthetic method.</summary>
    /// <param name="method">Synthetic target method whose precise callback set is known.</param>
    /// <returns>The expected prefix, postfix, transpiler and finalizer for the supplied target.</returns>
    private static FontPatchExpectation Expect(MethodBase method) => new(method, Method(nameof(OwnPrefix)), Method(nameof(OwnPostfix)), Method(nameof(OwnTranspiler)), Method(nameof(OwnFinalizer)));
    /// <summary>Execute the production ownership guard against a supplied method-to-snapshot mapping.</summary>
    /// <param name="guard">Production ownership policy under test.</param>
    /// <param name="map">Current synthetic patch records indexed by target method.</param>
    /// <param name="installed">True when the owned callbacks must already be installed.</param>
    /// <param name="conflict">Receives the first observed ownership disagreement if the check fails.</param>
    /// <param name="reads">Optional set recording which methods the production policy inspected.</param>
    /// <returns>True when the supplied observations satisfy the active ownership phase.</returns>
    private static bool Check(FontPatchOwnership guard, Dictionary<MethodBase, Patches> map, bool installed, out FontPatchConflict? conflict,
        HashSet<MethodBase>? reads = null) => guard.Check(method => { reads?.Add(method); return map.GetValueOrDefault(method); }, map.Where(p => guard.HasOwn(p.Value)).Select(p => p.Key), installed, out conflict);
    /// <summary>Exercise permitted overlap, foreign ownership, drift and cleanup restrictions.</summary>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    private static void OwnershipCases(Action<string, Action> Case)
    {
        var target = Method(nameof(Target)); var unrelated = Method(nameof(Unrelated)); var native = Method(nameof(NativeWriter));
        var guard = new FontPatchOwnership(Own, Priority.Last, [Expect(target)], [native], []);
        Case("SYNTHETIC/\u8907\u88fd\u5efa\u69cb\u5b50\u7684 MethodBase \u6240\u6709\u6b0a\u4fdd\u8b77\u4ecd\u62d2\u7d55\u6240\u6709\u672a\u77e5\u639b\u9264\u7a2e\u985e", () =>
        {
            MethodBase copy = typeof(SyntheticCopy).GetConstructor(new[] { typeof(SyntheticCopy) })!;
            Assert(copy is ConstructorInfo);
            var policy = new FontPatchOwnership(Own, Priority.Last, [Expect(target)], [copy], []);
            var map = new Dictionary<MethodBase, Patches>(); var reads = new HashSet<MethodBase>();
            Assert(Check(policy, map, false, out _, reads) && reads.Contains(copy));
            foreach (var kind in Enum.GetValues<FontPatchKind>())
            {
                map[copy] = Snapshot([(kind, Patch(Method(nameof(ForeignCallback)), Foreign))]);
                Assert(!Check(policy, map, false, out var conflict) && conflict?.Method == copy && conflict.Kind == kind && conflict.Reason == FontPatchFailure.ForeignOverlap);
            }
            map.Clear(); map[target] = Snapshot(OwnPatches()); Assert(Check(policy, map, true, out _));
        });
        foreach (var kind in Enum.GetValues<FontPatchKind>())
        {
            var captured = kind;
            Case("SYNTHETIC/production real HarmonyX ownership permits same-assembly unrelated " + kind, () =>
            {
                Assert(target.Module.Assembly == unrelated.Module.Assembly);
                var map = new Dictionary<MethodBase, Patches> { { unrelated, Snapshot([(captured, Patch(Method(nameof(ForeignCallback)), Foreign))]) } };
                var reads = new HashSet<MethodBase>(); Assert(Check(guard, map, false, out _, reads) && !reads.Contains(unrelated));
                map[target] = Snapshot(OwnPatches()); Assert(Check(guard, map, true, out _, reads) && !reads.Contains(unrelated));
            });
            foreach (bool isNative in new[] { false, true })
            {
                bool writer = isNative;
                Case("SYNTHETIC/production ownership blocks precise " + (writer ? "native path/" : "planned target/") + kind, () =>
                {
                    var blocked = writer ? native : target;
                    var foreign = (captured, Patch(Method(nameof(ForeignCallback)), Foreign));
                    var map = new Dictionary<MethodBase, Patches> { { blocked, Snapshot([foreign]) } };
                    Assert(!Check(guard, map, false, out var conflict) && conflict != null && conflict.Reason == FontPatchFailure.ForeignOverlap && conflict.Method?.Equals(blocked) == true && conflict.Kind == captured);
                    map[target] = Snapshot(OwnPatches());
                    map[blocked] = Snapshot((writer ? Array.Empty<(FontPatchKind, Patch)>() : OwnPatches()).Append(foreign));
                    Assert(!Check(guard, map, true, out conflict) && conflict?.Reason == FontPatchFailure.ForeignOverlap && conflict.Kind == captured);
                });
            }
        }
        foreach (string change in new[] { "missing-all", "missing-prefix", "duplicate", "priority", "callback", "kind", "ilmanipulator", "before-order", "wrap" })
        {
            string mode = change;
            Case("SYNTHETIC/production exact own readback rejects/" + mode, () =>
            {
                var patches = OwnPatches().ToList();
                if (mode == "missing-all") patches.Clear();
                if (mode == "missing-prefix") patches.RemoveAt(0);
                if (mode == "duplicate") patches.Add(patches[0]);
                if (mode == "priority") patches[0] = (FontPatchKind.Prefix, Patch(Method(nameof(OwnPrefix)), Own, Priority.Normal));
                if (mode == "callback") patches[0] = (FontPatchKind.Prefix, Patch(Method(nameof(ForeignCallback)), Own));
                if (mode == "kind") patches[0] = (FontPatchKind.Postfix, patches[0].Patch);
                if (mode == "ilmanipulator") patches.Add((FontPatchKind.ILManipulator, Patch(Method(nameof(OwnPrefix)), Own)));
                if (mode == "before-order") patches[0] = (FontPatchKind.Prefix, new Patch(Method(nameof(OwnPrefix)), 0, Own, Priority.Last, [Foreign], [], false));
                if (mode == "wrap") patches[0] = (FontPatchKind.Prefix, new Patch(Method(nameof(OwnPrefix)), 0, Own, Priority.Last, [], [], false, true));
                var map = new Dictionary<MethodBase, Patches>(); if (mode != "missing-all") map[target] = Snapshot(patches);
                Assert(!Check(guard, map, true, out var conflict) && conflict?.Reason == FontPatchFailure.OwnShape);
                Assert(!guard.Exact(target, map.GetValueOrDefault(target)));
            });
        }
        Case("SYNTHETIC/production own owner cannot pre-exist or escape planned methods", () =>
        {
            var map = new Dictionary<MethodBase, Patches> { { target, Snapshot(OwnPatches()) } };
            Assert(!Check(guard, map, false, out var conflict) && conflict?.Reason == FontPatchFailure.OwnBeforeInstall);
            map[unrelated] = Snapshot(OwnPatches()); Assert(!Check(guard, map, true, out conflict) && conflict != null && conflict.Reason == FontPatchFailure.UnexpectedOwnMethod && conflict.Method?.Equals(unrelated) == true);
        });
        Case("SYNTHETIC/production ownership readback exception refuses safely", () =>
        { Assert(!guard.Check(_ => throw new InvalidOperationException(), [], false, out var conflict) && conflict?.Reason == FontPatchFailure.Readback); });
        Case("SYNTHETIC allow only the precise overlapping translation callback and ordering", () =>
        {
            var callback = Method(nameof(OwnPrefix));
            var allowed = new FontPatchAllowance(target, Translation, FontPatchKind.Prefix, callback);
            var policy = new FontPatchOwnership(Own, Priority.Last, [Expect(target)], [], [allowed]);
            Assert(policy.AllowedOverlap(target, Patch(callback, Translation, Priority.Normal), FontPatchKind.Prefix));
            Assert(!policy.AllowedOverlap(target, Patch(callback, Translation, Priority.Last), FontPatchKind.Prefix));
            Assert(!policy.AllowedOverlap(target, Patch(Method(nameof(ForeignCallback)), Translation, Priority.Normal), FontPatchKind.Prefix));
            Assert(!policy.AllowedOverlap(target, new Patch(callback, 0, Translation, Priority.Normal, [Foreign], [], false), FontPatchKind.Prefix));
            Assert(!policy.AllowedOverlap(unrelated, Patch(callback, Translation, Priority.Normal), FontPatchKind.Prefix));
        });
        foreach (int throwAt in new[] { 0, 1 })
        {
            int failAt = throwAt;
            Case("SYNTHETIC/production transaction and real HarmonyX snapshots preserve foreign patches after partial install/" + throwAt, () =>
            {
                var plans = new[] { Expect(target), Expect(Method(nameof(SecondTarget))) };
                var allowed = new[] { new FontPatchAllowance(target, Translation, FontPatchKind.Prefix, Method(nameof(ForeignCallback))) };
                var policy = new FontPatchOwnership(Own, Priority.Last, plans, [], allowed);
                var foreign = Patch(Method(nameof(ForeignCallback)), Foreign);
                var translationPatch = Patch(allowed[0].Callback, Translation, Priority.Normal);
                var map = new Dictionary<MethodBase, Patches> { { unrelated, Snapshot([(FontPatchKind.ILManipulator, foreign)]) }, { target, Snapshot([(allowed[0].Kind, translationPatch)]) } };
                bool started = false; int step = 0; var removed = new List<MethodBase>();
                bool success = I2FontPatchTransaction.Install(plans, () => Check(policy, map, started, out _), p =>
                {
                    started = true; map[p.Method] = Snapshot(Entries(map.GetValueOrDefault(p.Method)).Concat(step == failAt ? OwnPatches().Take(1) : OwnPatches()));
                    if (step++ == failAt) throw new InvalidOperationException("SYNTHETIC partial apply");
                }, p => { removed.Add(p.Method); map[p.Method] = Snapshot(Entries(map.GetValueOrDefault(p.Method)).Where(e => e.Patch.owner != Own)); Assert(!policy.HasOwn(map[p.Method])); }, p => policy.Exact(p.Method, map.GetValueOrDefault(p.Method)), out bool rollback);
                Assert(!success && rollback && removed.SequenceEqual(plans.Reverse().Select(p => p.Method)));
                Assert(ReferenceEquals(map[unrelated].ILManipulators.Single(), foreign) && ReferenceEquals(map[target].Prefixes.Single(), translationPatch));
                Assert(map.Values.All(p => !policy.HasOwn(p)));
            });
        }
        Case("SYNTHETIC/production post-install conflict rolls back own patches and preserves newly overlapping third-party patch", () =>
        {
            var plan = Expect(target); var foreign = Patch(Method(nameof(ForeignCallback)), Foreign); var map = new Dictionary<MethodBase, Patches>(); bool started = false;
            bool success = I2FontPatchTransaction.Install(new[] { plan }, () => Check(guard, map, started, out _), p =>
            { started = true; map[p.Method] = Snapshot(OwnPatches().Append((FontPatchKind.ILManipulator, foreign))); }, p =>
            { map[p.Method] = Snapshot(Entries(map[p.Method]).Where(e => e.Patch.owner != Own)); Assert(!guard.HasOwn(map[p.Method])); }, p => guard.Exact(p.Method, map.GetValueOrDefault(p.Method)), out bool rollback);
            Assert(!success && rollback && !guard.HasOwn(map[target]) && ReferenceEquals(map[target].ILManipulators.Single(), foreign));
        });
        Case("SYNTHETIC/production periodic check accepts late unrelated then rejects late exact overlap", () =>
        {
            var map = new Dictionary<MethodBase, Patches> { { target, Snapshot(OwnPatches()) } };
            Assert(Check(guard, map, true, out _)); var foreign = Patch(Method(nameof(ForeignCallback)), Foreign);
            map[unrelated] = Snapshot([(FontPatchKind.Finalizer, foreign)]); Assert(Check(guard, map, true, out _));
            map[target] = Snapshot(OwnPatches().Append((FontPatchKind.Transpiler, foreign)));
            Assert(!Check(guard, map, true, out var conflict) && conflict?.Method == target && conflict.Kind == FontPatchKind.Transpiler);
            map[target] = Snapshot([(FontPatchKind.Transpiler, foreign)]); // Owner-only removal after restoration.
            Assert(!guard.HasOwn(map[target]) && ReferenceEquals(map[target].Transpilers.Single(), foreign) && ReferenceEquals(map[unrelated].Finalizers.Single(), foreign));
        });
    }

    /// <summary>Copy-constructor fixture used to test native style-copy protection.</summary>
    private sealed class SyntheticCopy
    {
        /// <summary>Expose the exact copy signature used in the ownership plan.</summary>
        /// <param name="original">Source instance used solely to expose a native-style copy constructor signature.</param>
        public SyntheticCopy(SyntheticCopy original) { }
    }

    /// <summary>Inspect the compiled ownership path and confirm every required role reaches its actual guard.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="types">Types read from the tested plugin image.</param>
    /// <param name="runtime">Compiled coordinator type whose guard calls are checked.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    private static void OwnershipWiring(string root, TypeDefinition[] types, TypeDefinition runtime, Action<string, Action> Case)
    {
        Case("COMPILED_STRUCTURE/start readback and periodic ownership share exact production guard", () =>
        {
            var check = runtime.Methods.Single(m => m.Name == "OwnersSafe"); var calls = Calls(check).ToArray();
            Assert(calls.Any(m => m.DeclaringType.Name == "FontPatchOwnership" && m.Name == "Check"));
            Assert(calls.Any(m => m.Name == "GetPatchedMethods") && !calls.Any(m => m.Name == "GetAllPatchedMethods"));
            Assert(Calls(runtime.Methods.Single(m => m.Name == "Tick")).Any(m => m.Name == "OwnersSafe"));
            Assert(Calls(runtime.Methods.Single(m => m.Name == "PatchesAreExact")).Any(m => m.DeclaringType.Name == "FontPatchOwnership" && m.Name == "Exact"));
            var build = runtime.Methods.Single(m => m.Name == "BuildPlans");
            Assert(Calls(build).Any(m => m.Name == "NativeFontWriter") && Calls(build).Any(m => m.Name == "FontAllowances"));
            Assert(Calls(build).Any(m => m.Name == "ObserveI2") && Calls(build).Any(m => m.Name == "ObserveBui"));
            var nativePaths = runtime.Fields.Single(f => f.Name == "nativePaths");
            Assert(nativePaths.FieldType.FullName == "System.Collections.Generic.HashSet`1<System.Reflection.MethodBase>");
            Assert(Calls(build).Any(m => m.Name == "GetConstructor") && Calls(build).Any(m => m.Name == "Add" && m.DeclaringType.FullName == nativePaths.FieldType.FullName));
        });
        Case("COMPILED_STRUCTURE/Protect \u53ea\u4fdd\u8b77\u7cbe\u78ba accessor\uff1b\u5be6\u969b\u639b\u9264\u4ecd\u5b8c\u6574\u9a57\u8b49", () =>
        {
            var protect = runtime.Methods.Single(m => m.Name == "Protect");
            var calls = Calls(protect).ToArray();
            Assert(calls.Any(m => m.Name == "GetProperty") && calls.Any(m => m.Name == "GetAccessors") && calls.Any(m => m.Name == "ContainsKey"));
            Assert(!calls.Any(m => m.Name == "Verify" || m.Name == "Bind" || m.Name == "GetMethodBody"));
            Assert(!protect.Body.Instructions.Any(i => i.Operand is FieldReference f && f.Name == "plans"));
            foreach (string name in new[] { "get_DeclaringType", "get_Module", "get_IsStatic", "get_IsGenericMethod", "get_IsAbstract", "get_IsSpecialName" })
                Assert(calls.Any(m => m.Name == name));
            var add = HF1TW.Compatibility.CanonicalAssembly.Types(new[] { runtime }).SelectMany(t => t.Methods).Single(m => m.Name.Contains("g__Add|", StringComparison.Ordinal));
            Assert(Calls(add).Any(m => m.Name == "Verify"));
            Assert(Calls(runtime.Methods.Single(m => m.Name == "BuildPlans")).Any(m => m.Name == "Bind"));
        });
        Case("COMPILED_STRUCTURE/conflict restoration removes only precise font owner and verifies any residual patch", () =>
        {
            var remove = runtime.Methods.Single(m => m.Name == "Remove");
            var unpatch = Calls(remove).Single(m => m.Name == "Unpatch");
            Assert(unpatch.Parameters.Count == 3 && unpatch.Parameters[2].ParameterType.FullName == "System.String");
            Assert(remove.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == I2FontPolicy.Owner));
            Assert(Calls(remove).Any(m => m.Name == "HasOwn"));
            Assert(remove.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference field && field.Name == "installationStarted"));
            var calls = Calls(runtime.Methods.Single(m => m.Name == "Fail")).ToArray();
            var pending = new Queue<MethodDefinition>(); var seen = new HashSet<int>(); var reachable = new List<MethodReference>();
            pending.Enqueue(runtime.Methods.Single(m => m.Name == "Fail"));
            while (pending.TryDequeue(out var method))
            {
                if (!seen.Add(method.MetadataToken.ToInt32())) continue;
                foreach (var call in Calls(method))
                {
                    reachable.Add(call);
                    if (call.DeclaringType.FullName == runtime.FullName) pending.Enqueue(call.Resolve());
                }
            }
            var targets = reachable.Where(m => m.Name == "RestoreAll").Select(m => m.DeclaringType.Name).Distinct().ToArray();
            bool preciseRemoval = calls.Any(m => m.Name == "RemoveComponents") && runtime.Methods.Single(m => m.Name == "Fail").Body.Instructions
                .Any(i => i.OpCode == OpCodes.Ldftn && i.Operand is MethodReference m && m.Name == "Remove" && m.DeclaringType == runtime);
            if (!targets.Contains("TmpFontAdapter") || !targets.Contains("LegacyFontAdapter") || !preciseRemoval)
            {
                var error = new InvalidOperationException("Font conflict cleanup must reach both adapters and precise hook removal");
                error.Data["expected.restoreTargets"] = "TmpFontAdapter,LegacyFontAdapter"; error.Data["observed.restoreTargets"] = string.Join(",", targets);
                error.Data["observed.preciseRemoval"] = preciseRemoval; throw error;
            }
        });
        Case("COMPILED_STRUCTURE/private IMGUI adapter uses shared production cache without a frame clock", () =>
        {
            var adapter = types.Single(t => t.Name == "ImguiFontAdapter");
            Assert(adapter.Methods.SelectMany(Calls).Any(m => m.DeclaringType.Name.StartsWith("ImguiStyleCache", StringComparison.Ordinal) && m.Name == "Resolve"));
            Assert(!adapter.Methods.SelectMany(Calls).Any(m => m.DeclaringType.Name == "Time" || m.Name == "GetHashCode"));
            var styleCalls = Calls(runtime.Methods.Single(m => m.Name == "PrivateStyle")).ToArray();
            Assert(styleCalls.Any(m => m.Name == "Original") && styleCalls.Any(m => m.Name == "Resolve"));
        });
        Case("ACTUAL_METADATA/GUIStyle property synchronization covers this pinned player surface", () =>
        {
            using var unity = AssemblyDefinition.ReadAssembly(Path.Combine(root, ".cache/references/UnityEngine.IMGUIModule.dll"));
            var gui = unity.MainModule.Types.Single(t => t.FullName == "UnityEngine.GUIStyle");
            var adapter = types.Single(t => t.Name == "ImguiFontAdapter"); var snapshot = adapter.NestedTypes.Single(t => t.Name == "Snapshot");
            var capture = Calls(snapshot.Methods.Single(m => m.IsConstructor)).ToArray(); var apply = Calls(snapshot.Methods.Single(m => m.Name == "Apply")).ToArray();
            var states = new[] { "normal", "hover", "active", "focused", "onNormal", "onHover", "onActive", "onFocused" }; var edges = new[] { "border", "margin", "padding", "overflow" };
            foreach (var property in gui.Properties.Where(p => p.GetMethod.IsPublic && !p.GetMethod.IsStatic))
            {
                Assert(capture.Any(m => m.Name == "get_" + property.Name) || property.Name == "isHeightDependantOnWidth");
                if (property.SetMethod != null) Assert(apply.Any(m => m.Name == (states.Contains(property.Name) || edges.Contains(property.Name) ? "get_" : "set_") + property.Name));
            }
            foreach (string name in new[] { "Internal_clipOffset", "m_Ptr" }) Assert(adapter.Methods.SelectMany(m => m.HasBody ? m.Body.Instructions : []).Any(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == name));
            foreach (var pair in new[] { ("State", "UnityEngine.GUIStyleState"), ("Edges", "UnityEngine.RectOffset") })
            {
                var nested = adapter.NestedTypes.Single(t => t.Name == pair.Item1); var properties = pair.Item1 == "State" ? new[] { "background", "textColor" } : new[] { "left", "right", "top", "bottom" };
                foreach (string property in properties)
                { Assert(Calls(nested.Methods.Single(m => m.IsConstructor)).Any(m => m.Name == "get_" + property)); Assert(Calls(nested.Methods.Single(m => m.Name == "Apply")).Any(m => m.Name == "set_" + property)); }
            }
            Assert(!gui.Methods.Any(m => m.Name == "CopyFrom" || m.Name == "Dispose"));
            var copy = gui.Methods.Single(m => m.Name == "Internal_Copy"); Assert(copy.ReturnType.FullName == "System.IntPtr" && copy.Parameters.Count == 2);
            Assert(gui.Fields.Single(f => f.Name == "m_Ptr").FieldType.FullName == "System.IntPtr");
            var internalClip = gui.Properties.Single(p => p.Name == "Internal_clipOffset"); Assert(internalClip.GetMethod.ReturnType.FullName == "UnityEngine.Vector2" && internalClip.SetMethod.Parameters.Single().ParameterType.FullName == "UnityEngine.Vector2");
            Assert(Calls(gui.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 1)).Any(m => m.Name == "Internal_Copy"));
            Assert(Calls(gui.Methods.Single(m => m.Name == "Finalize")).Any(m => m.Name == "Internal_Destroy"));
            Assert(!adapter.Methods.Concat(adapter.NestedTypes.SelectMany(t => t.Methods)).SelectMany(Calls).Any(m => m.Name == "Internal_Destroy" || m.Name == "Internal_Copy"));
        });
    }
}
