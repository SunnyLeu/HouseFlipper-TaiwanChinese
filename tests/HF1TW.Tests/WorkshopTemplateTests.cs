using HF1TW.Core;
using HF1TW.Plugin;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Newtonsoft.Json;

/// <summary>Checks native workshop template binding, layout choices and localization using isolated inputs.</summary>
internal static class WorkshopTemplateTests
{
    /// <summary>Propagate the exact template expectation that the observed configuration violated.</summary>
    /// <param name="value">True when the stated test invariant holds.</param>
    /// <param name="reason">Diagnostic identifying the expected behavior that was violated.</param>
    /// <exception cref="InvalidOperationException">The observed result violates the named test invariant.</exception>
    private static void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
    // Bounded replay of the real painter's branches, not a second color policy.
    // Only observed bool inputs and the chosen enum are modeled; Unity is never loaded.
    /// <summary>Replay the supported native painter instructions to determine the chosen visual state without starting Unity.</summary>
    /// <param name="type">Cecil type defining the native button painter.</param>
    /// <param name="selected">Value supplied for the selected state.</param>
    /// <param name="pointer">Whether the pointer is over the control.</param>
    /// <param name="locked">Value supplied for the interaction lock.</param>
    /// <returns>Native state selected by replay of the observed control-flow branches.</returns>
    private static int PainterState(TypeDefinition type, bool selected, bool pointer, bool locked)
    {
        var selectedField = type.Methods.SingleOrDefault(m => m.Name == "OnSelect")?.Body.Instructions.Select(i => i.Operand).OfType<FieldReference>().SingleOrDefault()?.FullName;
        var pointerField = type.Methods.SingleOrDefault(m => m.Name == "OnPointerEnter")?.Body.Instructions.Select(i => i.Operand).OfType<FieldReference>().SingleOrDefault()?.FullName;
        int painted = -1;
        int Run(MethodDefinition method)
        {
            var stack = new Stack<int>(); var at = method.Body.Instructions[0]; int steps = 0;
            while (at != null && ++steps <= 128)
            {
                var next = at.Next;
                switch (at.OpCode.Code)
                {
                    case Code.Ldarg_0: stack.Push(-1); break;
                    case Code.Ldc_I4_0: stack.Push(0); break;
                    case Code.Ldc_I4_1: stack.Push(1); break;
                    case Code.Ldc_I4_2: stack.Push(2); break;
                    case Code.Ldfld:
                        stack.Pop(); var field = (FieldReference)at.Operand;
                        stack.Push(field.FullName == selectedField ? (selected ? 1 : 0) : field.FullName == pointerField ? (pointer ? 1 : 0) : field.FieldType.FullName is "MenuButton" or "SettingsOption" ? -1 : throw new InvalidOperationException("UnprovenPainterField:" + field)); break;
                    case Code.Brfalse_S: if (stack.Pop() == 0) next = (Instruction)at.Operand; break;
                    case Code.Brtrue_S: if (stack.Pop() != 0) next = (Instruction)at.Operand; break;
                    case Code.Ceq: int right = stack.Pop(); stack.Push(stack.Pop() == right ? 1 : 0); break;
                    case Code.Call:
                    case Code.Callvirt:
                        var call = (MethodReference)at.Operand;
                        if (call.DeclaringType.FullName == type.FullName && call.Parameters.Count == 1 && call.ReturnType.FullName == "System.Void") { painted = stack.Pop(); stack.Pop(); }
                        else
                        {
                            stack.Pop();
                            stack.Push(call.Name == "get_IsSelected" ? (selected ? 1 : 0) : call.Name == "get_IsPointerOver" ? (pointer ? 1 : 0) : call.Name == "get_IsLocked" ? (locked ? 1 : 0) : call.DeclaringType.FullName == type.FullName ? Run(call.Resolve()) : throw new InvalidOperationException("UnprovenPainterCall:" + call));
                        }
                        break;
                    case Code.Ret: return stack.Count == 0 ? painted : stack.Pop();
                    default: throw new InvalidOperationException("UnprovenPainterInstruction:" + at);
                }
                at = next;
            }
            throw new InvalidOperationException("PainterReplayBound");
        }
        Run(type.Methods.Single(m => m.Name == "Update")); return painted;
    }
    /// <summary>Verify the supported control construction and its independent native template checks.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    /// <param name="gameRoot">Licensed game installation providing read-only managed assemblies.</param>
    internal static void Run(string root, Action<string, Action> Case, string gameRoot)
    {
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(gameRoot, "HouseFlipper_Data/Managed/Assembly-CSharp.dll"));
        var graphic = game.MainModule.Types.Single(t => t.FullName == "UnityEngine.UI.Extensions.NonDrawingGraphic");
        var records = new List<object>();
        Case("REAL_CIL_REPLAY native category precedence and dropdown whole-row lock lifecycle", () =>
        {
            var category = game.MainModule.Types.Single(t => t.FullName == "MenuButtonPainter");
            var row = game.MainModule.Types.Single(t => t.FullName == "SettingOptionPainter");
            foreach (bool selected in new[] { false, true }) foreach (bool pointer in new[] { false, true }) foreach (bool active in new[] { false, true })
                Check(PainterState(category, selected, pointer, active) == (int)WorkshopText.CategoryState(selected, pointer, active), "Workshop differs from the actual native category branches");
            // Click transfers focus into content, pointer exit retains Lock; repeat,
            // native-page roundtrip, navigation focus and menu disable use the same states.
            foreach (int activation in new[] { 1, 2, 3 })
            {
                Check(PainterState(category, true, true, true) == 1, "click must be vivid");
                Check(PainterState(category, false, true, true) == 1, "hover must remain vivid after content focus");
                Check(PainterState(category, false, false, true) == 2, "pointer exit must retain ordinary active state");
            }
            Check(PainterState(category, true, false, true) == 1 && PainterState(category, false, false, false) == 0, "navigation focus and page/menu close differ");
            foreach (bool selected in new[] { false, true }) foreach (bool pointer in new[] { false, true })
            {
                Check(PainterState(row, selected, pointer, true) == 2, "open dropdown must keep the whole row locked even after focus moves into its list");
                Check(PainterState(row, selected, pointer, false) == (selected || pointer ? 1 : 0), "selection/cancel must restore the native row lifecycle");
            }
            records.Add(new { kind = "NativePainterBranchReplay", categoryUpdateSha256 = HF1TW.Compatibility.CanonicalAssembly.MethodHash(category.Methods.Single(m => m.Name == "Update")), rowUpdateSha256 = HF1TW.Compatibility.CanonicalAssembly.MethodHash(row.Methods.Single(m => m.Name == "Update")), boundary = "REAL_CIL_REPLAY WITH SYNTHETIC INPUTS; UNITY PIXELS UNOBSERVED" });
        });
        Case("SYNTHETIC workshop failure uses existing nonblocking notice without claiming independent features stopped", () =>
        {
            using var api = new SyntheticFaultDialogApi(); var health = new RuntimeHealth(true); health.Fail("NativeMountUnavailable");
            using var notice = new FaultNotice(api: api, workshopFailure: true); notice.Update(health);
            NativeNoticeTests.Wait(api.Created, "workshop synthetic notice created");
            Check(api.Message!.Text.Contains("\u7e41\u4e2d\u5de5\u574a"), "Warning must describe the workshop scope");
            Check(api.WorkerThread != Environment.CurrentManagedThreadId, "The native warning must not block Unity");
            api.Confirm(); Check(SpinWait.SpinUntil(() => notice.WorkerCompleted, TimeSpan.FromSeconds(5)), "Synthetic notice worker must finish"); notice.Poll(health);
            Check(notice.State == FaultNoticeState.Acknowledged && api.Shows == 1, "Synthetic acknowledgement is separate from game visibility");
        });
        Case("REAL_METADATA old assembly-name gate rejects legitimate Graphic and shared behavior policy accepts", () =>
        {
            var legacyNames = new[] { "MenuButton", "SettingsToggleOption", "SettingsDropdownOption", "HFUI.Button", "HFUI.Toggle", "I2.Loc.Localize" };
            Check(!legacyNames.Contains(graphic.FullName), "Original A1 rejection must remain reproducible");
            Check(NativeTemplatePolicy.Classify(graphic) == NativeTemplateDisposition.PassiveGraphic, "Field-free clear/no-op Graphic must pass independently of its name");
            string name = graphic.Name; graphic.Name = "SYNTHETIC_OtherPassiveGraphic";
            try { Check(NativeTemplatePolicy.Classify(graphic) == NativeTemplateDisposition.PassiveGraphic, "Policy must use behavior rather than a new name allowlist"); }
            finally { graphic.Name = name; }
        });
        foreach (string typeName in new[] { "MenuButton", "SettingsToggleOption", "SettingsDropdownOption", "SettingsOption", "HFUI.Button", "HFUI.Toggle", "HFPadSupport.HFPadButton", "HFPadSupport.HFPadToggle", "I2.Loc.Localize", "MenuButtonPainter", "SettingOptionPainter", "SelectionActionsHandler" })
            Case("REAL_METADATA reviewed template and inherited behavior " + typeName, () =>
            {
                var type = game.MainModule.Types.Single(t => t.FullName == typeName);
                var result = NativeTemplatePolicy.Classify(type);
                Check(result == (typeName == "I2.Loc.Localize" ? NativeTemplateDisposition.RemoveLocalizer : NativeTemplateDisposition.NativeControl), "Reviewed native role differs");
                records.Add(new { typeName, shape = NativeTemplatePolicy.Shape(type), disposition = result.ToString(), boundary = "REAL_METADATA; SERIALIZED HIERARCHY AND UNITY LIFECYCLE UNOBSERVED" });
            });
        foreach (string danger in new[] { "field", "globalWrite", "borrowedAssetCall", "namespaceSpoof", "reviewedBodyDrift" })
            Case("SYNTHETIC dangerous component rejected before cloning: " + danger, () =>
            {
                var type = danger == "reviewedBodyDrift" ? game.MainModule.Types.Single(t => t.FullName == "SettingsDropdownOption") : graphic;
                var method = type.Methods.First(m => m.Name == (danger == "reviewedBodyDrift" ? "Setup" : "SetMaterialDirty"));
                var saved = method.Body.Instructions.ToArray(); string savedName = type.Name;
                var field = new FieldDefinition("SYNTHETIC_BorrowedReference", FieldAttributes.Public | FieldAttributes.Static, game.MainModule.TypeSystem.Object);
                try
                {
                    if (danger == "field") type.Fields.Add(field);
                    else if (danger == "namespaceSpoof") { type.Name = "SYNTHETIC_UnknownUi"; method.Body.Instructions.Insert(0, Instruction.Create(OpCodes.Ldnull)); }
                    else
                    {
                        method.Body.Instructions.Clear();
                        if (danger == "globalWrite") { type.Fields.Add(field); method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldnull)); method.Body.Instructions.Add(Instruction.Create(OpCodes.Stsfld, field)); }
                        else method.Body.Instructions.Add(Instruction.Create(OpCodes.Call, new MethodReference("ReleaseBorrowedAsset", game.MainModule.TypeSystem.Void, type) { HasThis = false }));
                        method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
                    }
                    Exception? failure = null;
                    try { NativeTemplatePolicy.Classify(type); } catch (InvalidOperationException error) { failure = error; }
                    Check(failure != null && failure.Data.Contains("condition") && failure.Data.Contains("expected") && failure.Data.Contains("observed"), "Refusal must preserve its exact condition");
                    DebugSafeException.ReportLocal(failure!, "Workshop.Template SYNTHETIC TEST ONLY", text => File.AppendAllText(Path.Combine(root, "artifacts/workshop-template-failure.original.log"), text + Environment.NewLine));
                }
                finally { type.Fields.Remove(field); type.Name = savedName; method.Body.Instructions.Clear(); foreach (var instruction in saved) method.Body.Instructions.Add(instruction); }
                NativeTemplatePolicy.Classify(type);
            });
        File.WriteAllText(Path.Combine(root, "artifacts/workshop-template-metadata.json"), JsonConvert.SerializeObject(new { boundary = "REAL METADATA / SYNTHETIC MUTATIONS; NO GAME ASSEMBLY EXECUTION", gameSha256 = Fingerprint.File(Path.Combine(gameRoot, "HouseFlipper_Data/Managed/Assembly-CSharp.dll")), records }, Formatting.Indented));
    }
}
