using System.Reflection;
using System.Reflection.PortableExecutable;
using HF1TW.Core;
using HF1TW.Plugin;
using Mono.Cecil;
using Newtonsoft.Json;

/// <summary>Validates binding of workshop menu roles and the exact compiled adapter that consumes them.</summary>
internal static class WorkshopBindingTests
{
    /// <summary>Follow referenced methods from the compiled body to identify required semantic calls.</summary>
    /// <param name="entry">Entry method from the compiled plugin whose reachable wiring is inspected.</param>
    /// <returns>Referenced call targets reached while following methods defined in the inspected module.</returns>
    internal static IEnumerable<MethodReference> FollowCalls(MethodDefinition entry)
    {
        string owner = entry.DeclaringType.FullName; var pending = new Queue<MethodDefinition>(); var seen = new HashSet<int>(); pending.Enqueue(entry);
        while (pending.TryDequeue(out var method))
        {
            if (!seen.Add(method.MetadataToken.ToInt32()) || !method.HasBody) continue;
            foreach (var call in method.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>())
            { yield return call; if (call.DeclaringType.FullName.StartsWith(owner, StringComparison.Ordinal)) pending.Enqueue(call.Resolve()); }
        }
    }
    /// <summary>Keep the unmet method-binding condition visible at its originating assertion.</summary>
    /// <param name="value">True when the stated test invariant holds.</param>
    /// <param name="reason">Diagnostic identifying the expected behavior that was violated.</param>
    /// <exception cref="InvalidOperationException">The observed result violates the named test invariant.</exception>
    private static void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
    /// <summary>Synthetic setup callback with a boolean parameter and a real delegate call.</summary>
    /// <param name="enabled">Whether the synthetic native control should dispatch its callback.</param>
    /// <param name="callback">Observer of the dispatched control state.</param>
    private static void Setup(bool enabled, Action<bool> callback) { if (enabled) callback(enabled); }
    /// <summary>Expose by-ref, multidimensional array, generic and out parameter shapes to the binder.</summary>
    /// <param name="value">By-reference integer supplying the text output.</param>
    /// <param name="matrix">Multidimensional array used to verify parameter rank.</param>
    /// <param name="text">Receives the decimal value from the by-reference parameter.</param>
    /// <returns>An empty generic dictionary whose nested delegate/array signature is verified.</returns>
    private static Dictionary<string, Action<bool[]>> Shapes(ref int value, int[,] matrix, out string text)
    { text = value.ToString(); return new Dictionary<string, Action<bool[]>>(); }
    /// <summary>Mutate one inspected property, assert the rejection reason and restore the fixture.</summary>
    /// <param name="pin">Production contract bound to the tested image.</param>
    /// <param name="method">Method whose current signature and IL must be verified.</param>
    /// <param name="condition">Expected name of the rejected contract condition.</param>
    /// <param name="mutate">Introduces one controlled difference before verification.</param>
    /// <param name="restore">Restores the original condition in the finally block.</param>
    /// <param name="logs">Collector receiving the original structured error through the local diagnostic path.</param>
    private static void RunFailure(FontHookContract pin, MethodInfo method, string condition, Action mutate, Action restore, List<string> logs)
    {
        try
        {
            mutate();
            try { pin.Verify(method); throw new Exception("Expected structural binding rejection: " + condition); }
            catch (InvalidDataException error)
            {
                Check((string?)error.Data["condition"] == condition, "First difference must identify its actual branch: " + error.Data["condition"]);
                DebugSafeException.ReportLocal(error, "Workshop.Start SYNTHETIC TEST ONLY", value => logs.Add(value.ToString()!));
                string last = logs.Last();
                foreach (string required in new[] { condition, "expected", "observed", "source.sha256", "source.runtimeMvid", "method.token", method.Name, "[HF1TW.Failure.End]" })
                    Check(last.Contains(required, StringComparison.Ordinal), "Final local log missing " + required);
            }
        }
        finally { restore(); }
        pin.Verify(method);
    }
    /// <summary>Compare live and Cecil metadata for the workshop's core and independent optional groups.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    /// <param name="gameRoot">Licensed game installation providing read-only managed assemblies.</param>
    internal static void Run(string root, Action<string, Action> Case, string gameRoot)
    {
        var logs = new List<string>();
        Case("SYNTHETIC generic callback nested generic arrays and by-ref bind with raw IL intact", () =>
        {
            var owner = typeof(WorkshopBindingTests).Assembly;
            using var pin = new FontHookContract(owner);
            foreach (string name in new[] { nameof(Setup), nameof(Shapes) }) pin.Verify(typeof(WorkshopBindingTests).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!);
        });
        foreach (string variant in new[] { "genericArgument", "byRef", "arrayRank", "returnType", "static", "name", "parameterCount", "outAttribute", "rawIl" })
            Case("SYNTHETIC method binding rejects and logs exact difference " + variant, () =>
            {
                var owner = typeof(WorkshopBindingTests).Assembly;
                using var pin = new FontHookContract(owner);
                bool setup = variant == "genericArgument";
                var method = typeof(WorkshopBindingTests).GetMethod(setup ? nameof(Setup) : nameof(Shapes), BindingFlags.Static | BindingFlags.NonPublic)!;
                var metadata = (AssemblyDefinition)typeof(FontHookContract).GetField("metadata", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pin)!;
                var native = (MethodDefinition)metadata.MainModule.LookupToken(method.MetadataToken);
                if (setup)
                {
                    var generic = (GenericInstanceType)native.Parameters[1].ParameterType; var saved = generic.GenericArguments[0];
                    RunFailure(pin, method, "parameters[1].type.genericArguments[0].name", () => generic.GenericArguments[0] = metadata.MainModule.TypeSystem.Int32, () => generic.GenericArguments[0] = saved, logs);
                }
                else if (variant == "byRef" || variant == "arrayRank")
                {
                    int index = variant == "byRef" ? 0 : 1; var saved = native.Parameters[index].ParameterType;
                    TypeReference changed = variant == "byRef" ? ((ByReferenceType)saved).ElementType : new ArrayType(((ArrayType)saved).ElementType);
                    RunFailure(pin, method, "parameters[" + index + "].type." + (variant == "byRef" ? "typeKind" : "arrayShape"), () => native.Parameters[index].ParameterType = changed, () => native.Parameters[index].ParameterType = saved, logs);
                }
                else if (variant == "returnType")
                {
                    var saved = native.ReturnType;
                    RunFailure(pin, method, "returnType.typeKind", () => native.ReturnType = metadata.MainModule.TypeSystem.Boolean, () => native.ReturnType = saved, logs);
                }
                else if (variant == "static") RunFailure(pin, method, "method.isStatic", () => native.IsStatic = false, () => native.IsStatic = true, logs);
                else if (variant == "name") { string saved = native.Name; RunFailure(pin, method, "method.name", () => native.Name = "SYNTHETIC_DIFFERENT", () => native.Name = saved, logs); }
                else if (variant == "parameterCount")
                {
                    var saved = native.Parameters.Last(); RunFailure(pin, method, "parameters.count", () => native.Parameters.Remove(saved), () => native.Parameters.Add(saved), logs);
                }
                else if (variant == "outAttribute") RunFailure(pin, method, "parameters[2].attributes", () => native.Parameters[2].IsOut = false, () => native.Parameters[2].IsOut = true, logs);
                else
                {
                    var image = (byte[])typeof(FontHookContract).GetField("image", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pin)!;
                    using var pe = new PEReader(new MemoryStream(image, false));
                    var section = pe.PEHeaders.SectionHeaders.Single(s => native.RVA >= s.VirtualAddress && native.RVA - s.VirtualAddress < Math.Max(s.VirtualSize, s.SizeOfRawData));
                    int offset = section.PointerToRawData + native.RVA - section.VirtualAddress;
                    int body = offset + ((image[offset] & 3) == 2 ? 1 : (BitConverter.ToUInt16(image, offset) >> 12) * 4); byte saved = image[body];
                    RunFailure(pin, method, "rawIl.sha256", () => image[body] ^= 1, () => image[body] = saved, logs);
                }
            });
        Case("REAL_METADATA all eleven native menu and return-focus methods pass production structural comparison without game execution", () =>
        {
            string currentPath = Path.Combine(gameRoot, "HouseFlipper_Data/Managed/Assembly-CSharp.dll");
            byte[] image = File.ReadAllBytes(currentPath); string gameSha = Fingerprint.Bytes(image);
            string managed = Path.GetDirectoryName(currentPath)!;
            using var context = new MetadataLoadContext(new PathAssemblyResolver(Directory.GetFiles(managed, "*.dll")), "mscorlib");
            var owner = context.LoadFromAssemblyPath(currentPath);
            using var pin = new FontHookContract(owner, image, owner.ManifestModule.ModuleVersionId.ToString());
            var methods = NativeSettingsMethods.SelectVerified(pin); Check(methods.Length == 15, "All reviewed native operations required, including dropdown lock and HideEvent lifecycle");
            var records = new List<object>();
            foreach (var native in methods)
            {
                var method = owner.GetType(native.DeclaringType.FullName.Replace('/', '+'), true)!.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Single(m => m.MetadataToken == native.MetadataToken.ToInt32());
                Check(FontHookContract.SignatureDifference(native, method) == null, native.FullName);
                records.Add(new { token = method.MetadataToken, nativeSignature = native.FullName, reflectionSignature = method.ToString(), structuralDifference = (string?)null });
            }
            var target = methods.Single(m => m.DeclaringType.FullName == "SettingsToggleOption" && m.Name == "Setup");
            var generic = (GenericInstanceType)target.Parameters[1].ParameterType; var saved = generic.GenericArguments[0];
            generic.GenericArguments[0] = target.Module.TypeSystem.Int32;
            try { NativeSettingsMethods.SelectVerified(pin); throw new Exception("Expected canonical IL/signature rejection"); }
            catch (InvalidDataException error) { Check((string?)error.Data["condition"] == "canonicalIl.sha256" && error.Data["method"]!.ToString()!.Contains("SettingsToggleOption::Setup", StringComparison.Ordinal), "Native metadata drift must remain localized"); DebugSafeException.ReportLocal(error, "Workshop.Start REAL_METADATA_MUTATION SYNTHETIC TEST ONLY", x => logs.Add(x.ToString()!)); }
            finally { generic.GenericArguments[0] = saved; }
            NativeSettingsMethods.SelectVerified(pin);
            File.WriteAllText(Path.Combine(root, "artifacts/workshop-real-metadata.json"), JsonConvert.SerializeObject(new { boundary = "REAL METADATA AND METADATA-ONLY REFLECTION; UNITY NOT_EXECUTED; RUNTIME IL NOT_OBSERVED", gamePath = currentPath, gameSha256 = gameSha, gameMvid = owner.ManifestModule.ModuleVersionId, records }, Formatting.Indented));
            Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Assembly-CSharp" || a.GetName().Name!.StartsWith("UnityEngine", StringComparison.Ordinal)), "Metadata proof must not load executable game/Unity assemblies");
        });
        Case("SYNTHETIC binding failures preserve complete final local log for existing readers", () =>
        {
            Check(logs.Count == 10, "Every representative rejection must reach the final sink");
            File.WriteAllText(Path.Combine(root, "artifacts/workshop-binding-failure.original.log"), string.Join(Environment.NewLine, logs), new System.Text.UTF8Encoding(false));
        });
    }
    /// <summary>Check the built plugin's actual calls for preference application, selection and restoration boundaries.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    internal static void VerifyAdapterWiring(string root, Action<string, Action> Case)
    {
        Case("COMPILED_STRUCTURE synchronous font intent is reconciled before preview and next Tick reuses the same boundary", () =>
        {
            using var product = AssemblyDefinition.ReadAssembly(Path.Combine(root, "src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll"));
            var runtime = product.MainModule.Types.Single(type => type.Name == "TaiwanFontRuntime");
            var request = runtime.Methods.Single(method => method.Name == "RequestPlayerFont").Body.Instructions.ToArray();
            int record = Array.FindLastIndex(request, instruction => instruction.OpCode == Mono.Cecil.Cil.OpCodes.Stfld && instruction.Operand is FieldReference field && field.Name == "lastTaiwan");
            int preview = Array.FindIndex(request, instruction => instruction.Operand is MethodReference method && method.Name == "Preview");
            Check(record >= 0 && preview > record, "Immediate player eligibility must be committed before preview; next Tick cannot undo it");
            Check(FollowCalls(runtime.Methods.Single(method => method.Name == "Tick")).Any(method => method.Name == "ObservePlayerEligibility"), "Tick must use the exercised production eligibility boundary");
            var adapter = product.MainModule.Types.Single(type => type.Name == "NativeSettingsAdapter");
            Check(!FollowCalls(adapter.Methods.Single(method => method.Name == "TextTargets")).Any(method => method.Name.Contains("FindObjects", StringComparison.Ordinal)), "Same-page updates must use the existing Settings targets");
            var hint = runtime.Methods.Single(method => method.Name == "HintSource");
            Check(hint.Body.ExceptionHandlers.Any(handler => handler.HandlerType == Mono.Cecil.Cil.ExceptionHandlerType.Catch) && !FollowCalls(hint).Any(method => method.Name == "Fail" || method.Name == "RestoreAll"), "Optional hint diagnostics must not revoke font or translation");
        });
        Case("COMPILED_STRUCTURE native startup uses shared verified binding before hooks and preserves primary cleanup errors", () =>
        {
            using var product = AssemblyDefinition.ReadAssembly(Path.Combine(root, "src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll"));
            var adapter = product.MainModule.Types.Single(t => t.Name == "NativeSettingsAdapter");
            MethodReference[] Calls(string name) => adapter.Methods.Single(m => m.Name == name).Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToArray();
            MethodReference[] ReachableCalls(string name)
            {
                var pending = new Queue<MethodDefinition>(); var seen = new HashSet<int>(); var calls = new List<MethodReference>(); pending.Enqueue(adapter.Methods.Single(m => m.Name == name));
                while (pending.TryDequeue(out var method))
                {
                    if (!seen.Add(method.MetadataToken.ToInt32()) || !method.HasBody) continue;
                    foreach (var call in method.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>())
                    { calls.Add(call); if (call.DeclaringType.FullName.StartsWith(adapter.FullName, StringComparison.Ordinal)) pending.Enqueue(call.Resolve()); }
                }
                return calls.ToArray();
            }
            var start = Calls("Start"); int verified = Array.FindIndex(start, m => m.Name == "VerifyMethods"), hook = Array.FindIndex(start, m => m.Name == "Hook");
            Check(verified >= 0 && hook > verified, "Native hooks must follow successful complete verification");
            Check(ReachableCalls("VerifyMethods").Any(m => m.DeclaringType.Name == "NativeSettingsMethods" && m.Name == "Bind"), "Native startup must use tested shared production binding through local functions");
            Check(start.Any(m => m.Name == "Dispose") && adapter.Methods.Single(m => m.Name == "Start").Body.Instructions.Any(i => i.OpCode == Mono.Cecil.Cil.OpCodes.Rethrow), "Cleanup must preserve original startup exception");
            Check(Calls("Hook").Any(m => m.Name == "GetPatchInfo") && Calls("Dispose").Any(m => m.Name == "RemoveHook") && Calls("RemoveHook").Any(m => m.Name == "MayRemoveCallback"), "Native ownership and exact rollback protections must remain");
            Check(Calls("Isolate").Any(m => m.Name == "ValidateTemplate") && Calls("ValidateTemplate").Any(m => m.Name == "ComponentKind"), "Pre-clone and clone isolation must share component policy");
            Check(Calls("ItemLoaded").Any(m => m.Name == "ReleaseOption") && Calls("ReleaseOption").Any(m => m.Name == "Dispose" && m.DeclaringType.Name == "WorkshopOptionLease"), "Pooled native items must not retain workshop restrictions");
            Check(Calls("TemplateLabel").Any(m => m.Name == "GetComponentsInChildren"), "Real optional null text fields need owned child label resolution");
            var title = adapter.Methods.Single(m => m.Name == "DropdownTitle");
            Check(Calls("DropdownTitle").Any(m => m.Name == "Find") && title.Body.Instructions.Any(i => i.OpCode.Code == Mono.Cecil.Cil.Code.Bne_Un_S) && title.Body.Instructions.Any(i => i.Operand as string == "WorkshopDropdownTitleAliasesValue"), "The inherited left Label must be distinct from the right buttonLabel value");
            var page = adapter.NestedTypes.Single(t => t.Name == "Page");
            var open = page.Methods.Single(m => m.Name == "Open");
            Check(open.Body.Instructions.Count(i => i.Operand is MethodReference call && call.Name == "FocusContent") == 2, "First and repeated category activation must both transfer focus");
            var focus = page.Methods.Single(m => m.Name == "FocusContent");
            Check(FollowCalls(focus).Any(m => m.Name == "get_currentSelectedGameObject") && FollowCalls(focus).Any(m => m.Name == "SetSelectedGameObject"), "Queued native selection must finish only when our own category remains selected");
            var fontOpen = FollowCalls(page.Methods.Single(m => m.Name == "OpenFonts")).ToArray();
            Check(fontOpen.Any(m => m.Name == "Call") && page.NestedTypes.Concat(adapter.NestedTypes).SelectMany(t => t.Methods).Concat(page.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions).Any(i => i.Operand as string == "Lock"), "Font dropdown must use the verified native row Lock");
            var closed = page.Methods.Single(m => m.Name == "FontMenuClosed");
            var openListeners = page.Methods.Concat(page.NestedTypes.SelectMany(t => t.Methods)).Where(m => m.HasBody &&
                m.Body.Instructions.Any(i => i.Operand as string == "ShowBelow")).ToArray();
            Check(openListeners.Any(listener =>
            {
                var il = listener.Body.Instructions.ToArray();
                int show = Array.FindIndex(il, i => i.Operand as string == "ShowBelow");
                int connect = Array.FindIndex(il, i => i.Operand is MethodReference m && m.Name == "ConnectAvailable");
                return connect > show && il.Skip(connect).Any(i => i.Operand is MethodReference m && m.Name == "Focus") &&
                    il.Skip(connect).Any(i => i.Operand is MethodReference m && m.Name == "SetSelectedGameObject");
            }), "Only after native rows have been built, the registered font-opening callback must connect enabled options and hand off focus");
            Check(closed.Body.Instructions.Any(i => i.Operand as string == "remove_HideEvent") && closed.Body.Instructions.Any(i => i.Operand as string == "Unlock") && FollowCalls(closed).Any(m => m.Name == "ReturnFontFocus"), "Native hide must unsubscribe, unlock the row and restore focus without retaining a bright lock");
        });
        Case("COMPILED_STRUCTURE saved intent applies explicitly before Settings creation with shared failure isolation", () =>
        {
            using var product = AssemblyDefinition.ReadAssembly(Path.Combine(root, "src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll"));
            var runtime = product.MainModule.Types.Single(t => t.Name == "WorkshopRuntime");
            var calls = runtime.Methods.Single(m => m.Name == "Start").Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToArray();
            int apply = Array.FindIndex(calls, m => m.Name == "Changed" && m.DeclaringType.Name == "WorkshopRuntime");
            int view = Array.FindIndex(calls, m => m.Name == "Start" && m.DeclaringType.Name == "NativeSettingsAdapter");
            Check(apply >= 0 && view > apply, "saved intent must not wait for Settings construction");
            Check(FollowCalls(runtime.Methods.Single(m => m.Name == "Changed")).Any(m => m.Name == "ApplySavedIntent" && m.DeclaringType.Name == "WorkshopModel"), "startup and player changes must use tested independent intent application");
            var intent = runtime.Methods.Single(m => m.Name == "ApplyFontIntent");
            Check(FollowCalls(intent).Any(m => m.Name == "RequestCoreFont") &&
                !intent.Body.Instructions.Any(i => i.Operand is MethodReference m && m.Name == "TextTargets"),
                "Workshop callback must delegate target observation and core dispatch together");
            var dispatch = runtime.Methods.Single(m => m.Name == "RequestCoreFont");
            Check(dispatch.Body.Instructions.Count(i => i.Operand is MethodReference m && m.Name == "TextTargets") == 1 &&
                dispatch.Body.Instructions.Any(i => i.Operand is MethodReference m && m.DeclaringType.Name == "I2FontRuntime" && m.Name == "RequestPlayerFont"),
                "Primary and fallback requests must reuse the same guarded native page observation");
        });
        Case("COMPILED_STRUCTURE information owns one page scroll and isolated fixed attribution without preference mutation", () =>
        {
            using var product = AssemblyDefinition.ReadAssembly(Path.Combine(root, "src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll"));
            var adapter = product.MainModule.Types.Single(t => t.Name == "NativeSettingsAdapter"); var page = adapter.NestedTypes.Single(t => t.Name == "Page");
            var constructor = page.Methods.Single(m => m.IsConstructor && !m.IsStatic);
            Check(constructor.Body.Instructions.Count(i => i.Operand is TypeReference type && type.FullName == "UnityEngine.UI.ScrollRect") == 1, "Information must use the page ScrollRect; no inner scrollbar");
            Check(FollowCalls(page.Methods.Single(m => m.Name == "Open")).Any(m => m.DeclaringType.Name == "WorkshopInformationState" && m.Name == "Enter"), "Page entry must reset summary mode");
            Check(FollowCalls(page.Methods.Single(m => m.Name == "Refresh")).Any(m => m.Name == "GetPreferredValues"), "Page height must follow wrapped text");
            Check(FollowCalls(page.Methods.Single(m => m.Name == "Refresh")).Any(m => m.Name == "InformationGap"), "net button gap must use the measured native spacing");
            var interaction = product.MainModule.Types.Single(t => t.Name == "WorkshopInformationInteraction");
            foreach (var method in interaction.Methods.Where(m => m.HasBody))
                Check(!FollowCalls(method).Any(m => m.DeclaringType.Name == "WorkshopModel" || m.Name == "RequestPlayerFont"), "Information input must not mutate preferences or reload fonts");
            var pointer = interaction.Methods.Single(m => m.Name == "OnPointerClick");
            Check(FollowCalls(pointer).Any(m => m.Name == "FindIntersectingLink") && FollowCalls(pointer).Any(m => m.DeclaringType.Name == "WorkshopInformation" && m.Name == "Link"), "Only centralized, explicit player-click links may open");
            Check(FollowCalls(interaction.Methods.Single(m => m.Name == "OnPointerExit")).Any(m => m.Name == "AttributionFor") && FollowCalls(interaction.Methods.Single(m => m.Name == "Update")).Any(m => m.Name == "FindIntersectingLink"), "Hover must restore and use actual link hit regions");
            var runtime = product.MainModule.Types.Single(t => t.Name == "TaiwanFontRuntime"); var attribution = runtime.Methods.Single(m => m.Name == "PrepareAttribution");
            Check(attribution.Body.Instructions.Any(i => i.Operand as string == "jhenghei-ui") && !FollowCalls(attribution).Any(m => m.Name == "RequestPlayerFont" || m.Name == "set_SelectedFontId"), "Attribution must not select the player's global source");
            Check(runtime.Methods.Single(m => m.Name == "get_ObservedFontId").Body.Instructions.Any(i => i.Operand is FieldReference field && field.Name == "meshEpoch"), "Actual face observation must belong to the current font epoch");
        });
        Case("COMPILED_STRUCTURE plugin re-enable reconnects workshop and translation with independent cleanup", () =>
        {
            using var product = AssemblyDefinition.ReadAssembly(Path.Combine(root, "src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll"));
            var plugin = product.MainModule.Types.Single(t => t.Name == "TaiwanChinesePlugin");
            MethodReference[] Calls(string name) => plugin.Methods.Single(m => m.Name == name).Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToArray();
            Check(Calls("Awake").Any(m => m.Name == "OnEnable") && Calls("OnEnable").Any(m => m.Name == "StartTranslationAndWorkshop"), "Re-enable must not leave disposed workshop/translation absent");
            Check(Calls("OnDisable").Any(m => m.Name == "StopIndependentRuntimes") && Calls("OnDestroy").Any(m => m.Name == "StopIndependentRuntimes"), "All cleanup paths must use the same independent cleanup chain");
            var cleanup = plugin.Methods.Where(m => m.Name.Contains("StopIndependentRuntimes", StringComparison.Ordinal)).Concat(plugin.NestedTypes.SelectMany(t => t.Methods).Where(m => m.Name.Contains("StopIndependentRuntimes", StringComparison.Ordinal))).ToArray();
            Check(cleanup.Any(m => m.HasBody && m.Body.ExceptionHandlers.Any(h => h.HandlerType == Mono.Cecil.Cil.ExceptionHandlerType.Catch)), "A failed disposal must not skip the remaining features");
            var translation = product.MainModule.Types.Single(t => t.Name == "TranslationRuntime"); var resume = translation.Methods.Single(m => m.Name == "Resume");
            Check(!FollowCalls(resume).Any(m => m.DeclaringType.FullName == "System.IO.File" && m.Name.StartsWith("Read", StringComparison.Ordinal) || m.DeclaringType.Name == "TranslationSelection" && m.Name == "Select"), "Re-enable must reuse the single startup snapshot without hot reload");
            Check(FollowCalls(resume).Any(m => m.Name == "OwnersSafe") && FollowCalls(resume).Any(m => m.Name == "Install" && m.DeclaringType.Name == "I2FontPatchTransaction"), "Resume must revalidate ownership and transact its hooks");
        });
    }
}
