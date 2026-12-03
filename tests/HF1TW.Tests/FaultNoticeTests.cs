using HF1TW.Core;
using Mono.Cecil;

/// <summary>Registers normal fault-dialog, complete diagnostic and cancellation regressions.</summary>
internal static class FaultNoticeTests
{
    /// <summary>Fail with the specific notice behavior that was expected.</summary>
    /// <param name="ok">True when the stated test invariant holds.</param>
    /// <param name="reason">Diagnostic identifying the expected behavior that was violated.</param>
    /// <exception cref="InvalidOperationException">The observed result violates the named test invariant.</exception>
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    /// <summary>Run the retained fault-notice cases with a caller-owned test output root.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    internal static void Run(string root, Action<string, Action> Case)
    {
        NativeNoticeTests.Run(root, Case);
        Case("compiled module payload has no process creation termination or unknown native imports", () =>
        {
            var rows = new List<object>();
            foreach (string project in new[] { "HF1TW.Plugin", "HF1TW.Core", "HF1TW.Compatibility" })
            {
                string file = Path.Combine(root, "src", project, "bin/Release/netstandard2.0", project == "HF1TW.Plugin" ? "HF1TW.Plugin.dll" : project + ".dll");
                using var assembly = AssemblyDefinition.ReadAssembly(file);
                foreach (var method in assembly.MainModule.GetTypes().SelectMany(t => t.Methods))
                {
                    if (method.HasPInvokeInfo)
                    {
                        string target = method.PInvokeInfo.Module.Name + "!" + method.PInvokeInfo.EntryPoint;
                        bool existing = new[] { "kernel32.dll!CreateFileW", "kernel32.dll!GetFileInformationByHandle", "kernel32.dll!CreateDirectoryW" }.Contains(target);
                        bool notice = method.DeclaringType.FullName == "HF1TW.Plugin.WindowsFaultDialogApi" && new[] { "kernel32.dll!GetCurrentThreadId", "kernel32.dll!GetCurrentProcessId", "user32.dll!SetWindowsHookExW", "user32.dll!CallNextHookEx", "user32.dll!UnhookWindowsHookEx", "user32.dll!MessageBoxW", "user32.dll!PostMessageW", "user32.dll!EnumThreadWindows", "user32.dll!GetWindowThreadProcessId", "user32.dll!GetClassNameW", "user32.dll!IsWindow", "user32.dll!IsWindowVisible", "user32.dll!GetAncestor", "user32.dll!GetWindow", "user32.dll!GetForegroundWindow", "user32.dll!GetWindowLongPtrW", "user32.dll!SetWindowPos" }.Contains(target);
                        Check(existing || notice, "unknown native import: " + target); rows.Add(new { file = Path.GetFileName(file), method = method.FullName, target });
                    }
                    if (!method.HasBody) continue;
                    foreach (var instruction in method.Body.Instructions)
                    {
                        Check(instruction.OpCode.Code != Mono.Cecil.Cil.Code.Calli, "unresolved indirect native call");
                        if (instruction.Operand is not MethodReference call) continue;
                        string type = call.DeclaringType.FullName;
                        Check(type != "System.Diagnostics.ProcessStartInfo" && !(type == "System.Diagnostics.Process" && call.Name is "Start" or "Kill" or "CloseMainWindow") && !type.StartsWith("System.Management.", StringComparison.Ordinal), "process delegation: " + call.FullName);
                        if (type == "System.Diagnostics.Process") rows.Add(new { file = Path.GetFileName(file), method = method.FullName, offset = instruction.Offset, target = call.FullName });
                    }
                }
            }
            File.WriteAllText(Path.Combine(root, "artifacts/module-process-review.json"), Newtonsoft.Json.JsonConvert.SerializeObject(new { boundary = "OWNED ASSEMBLY METADATA; no execution of official Unity assemblies; runtime reflection bindings retain existing contract tests", status = "PASS", rows }, Newtonsoft.Json.Formatting.Indented));
        });
    }
}
