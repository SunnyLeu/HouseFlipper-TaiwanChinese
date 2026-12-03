using System.Security.Cryptography;
using System.Text;
using HF1TW.Plugin;
using HF1TW.Compatibility;
using Mono.Cecil;
using Newtonsoft.Json;
using Microsoft.Win32;
using System.Diagnostics;
using System.Reflection;
using Mono.Cecil.Cil;

/// <summary>Inspects host metadata and verifies the font planner against the actual compiled plugin.</summary>
internal static class FontCoverageTests
{
    /// <summary>Keep the failing font-contract condition in the original test error.</summary>
    /// <param name="value">True when the stated test invariant holds.</param>
    /// <param name="message">Diagnostic identifying the expected behavior that was violated.</param>
    /// <exception cref="InvalidOperationException">The observed result violates the font contract under test.</exception>
    private static void Assert(bool value, string message = "Font coverage") { if (!value) throw new InvalidOperationException(message); }
    /// <summary>Register real-image contract checks and bounded synthetic compatibility cases.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="gameRoot">Licensed game installation providing read-only managed assemblies.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    internal static void Run(string root, string gameRoot, Action<string, Action> Case)
    {
        Case("SYNTHETIC/production PE method pin verifies own saved assembly and rejects identity drift", () =>
        {
            var assembly = typeof(FontCoverageTests).Assembly;
            using var pin = new FontHookContract(assembly);
            pin.Verify(typeof(FontCoverageTests).GetMethod("Assert", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!);
            bool rejected = false;
            try { pin.Verify(typeof(object).GetMethod("ToString")!); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected);
        });
        MethodBoundaryCases(Case);
        using var native = AssemblyDefinition.ReadAssembly(Path.Combine(gameRoot, "HouseFlipper_Data/Managed/Assembly-CSharp.dll"));
        var nativeMethods = CanonicalAssembly.Types(native.MainModule.Types).SelectMany(t => t.Methods).Where(m => m.HasBody).ToArray();
        var observedI2 = nativeMethods.Where(FontHookContract.ObserveI2).ToArray();
        var observedBui = nativeMethods.Where(FontHookContract.ObserveBui).ToArray();
        Case("REAL_OFFLINE_BUILDPLANS/\u9694\u96e2\u5b50\u7a0b\u5e8f\u9a57\u8b49\u5b8c\u6574\u8a08\u756b\u8207\u4fdd\u8b77\u96c6\u5408\uff1b\u4e0d\u5b89\u88dd\u639b\u9264", () => RunOfflineMethodPlan(root, gameRoot));
        Case("REAL_METADATA/actual main I2 aliases UGUI 3D helper and BUI lifecycle are admitted by production selector", () =>
        {
            Assert(observedI2.Any(m => m.DeclaringType.FullName == "I2.Loc.Localize" && m.Name == "OnLocalize"));
            Assert(observedBui.Any(m => m.Name == "ChangeFonts"));
            Assert(observedI2.Any(m => m.FullName == I2FontContract.HelperSignature && FontHookContract.NativeFontWriter(m)));
        });
        File.WriteAllText(Path.Combine(root, "artifacts/font-native-surface.json"), JsonConvert.SerializeObject(new { boundary = "REAL READ-ONLY CIL SELECTED BY PRODUCTION LOGIC; HARMONY NOT_EXECUTED", gameSha256 = HF1TW.Core.Fingerprint.File(Path.Combine(gameRoot, "HouseFlipper_Data/Managed/Assembly-CSharp.dll")), i2 = observedI2.Select(m => new { token = m.MetadataToken.ToInt32(), signature = m.FullName }), bui = observedBui.Select(m => new { token = m.MetadataToken.ToInt32(), signature = m.FullName }), nativeFontWriters = nativeMethods.Where(FontHookContract.NativeFontWriter).Select(m => new { token = m.MetadataToken.ToInt32(), signature = m.FullName }) }, Formatting.Indented) + "\n");
        Case("SYNTHETIC exact Taiwan language qualifies", () => Assert(FontTextPolicy.Taiwan("Chinese Traditional", "zh-TW")));
        foreach (var pair in new[] { ("Chinese traditional", "zh-TW"), ("Chinese Traditional", "zh-tw"), ("Chinese Traditional ", "zh-TW"), ("Chinese Traditional", " zh-TW"), ("Chinese", "zh-TW"), ("Chinese Traditional", "en") })
            Case("SYNTHETIC/exact paired language identity/" + pair, () => Assert(!FontTextPolicy.Taiwan(pair.Item1, pair.Item2)));
        Case("SYNTHETIC/Unicode scalar pairs and malformed UTF16", () =>
        {
            Assert(FontTextPolicy.Scalars("A\ud851\udfe5\ud83c\udfb6\u3105\u02ca").SequenceEqual(new uint[] { 65, 0x247e5, 0x1f3b6, 0x3105, 0x2ca }));
            Assert(FontTextPolicy.Scalars("\ud800A\udfff").SequenceEqual(new uint[] { 65 }));
        });
        Case("SYNTHETIC/rich text sprites PUA and no-parse are kept out of font demands appropriately", () =>
        {
            Assert(FontTextPolicy.Scalars("<b>\u81fa</b><sprite=0><font=other>\u7063</font>", true).SequenceEqual(new uint[] { '\u81fa', '\u7063' }));
            Assert(FontTextPolicy.Scalars("<noparse><b></noparse>", true).SequenceEqual(new uint[] { '<', 'b', '>' }));
            Assert(FontTextPolicy.Icon(0xe001) && FontTextPolicy.Icon(0xf0001) && !FontTextPolicy.Icon('\u81fa'));
        });
        Case("SYNTHETIC/scalars are not bounded by historical 204 or current corpus", () =>
        {
            Assert(FontTextPolicy.Scalars(new string('\u81fa', 12000) + "\U000247e5").Last() == 0x247e5);
            Assert(!FontTextPolicy.Scalar(0xd800) && !FontTextPolicy.Scalar(0x110000));
        });
        Case("SYNTHETIC/style and controlled nearest-weight routing", () =>
        {
            Assert(FontTextPolicy.Weight(300, false) == TaiwanFontWeight.Light && FontTextPolicy.Weight(400, false) == TaiwanFontWeight.Regular && FontTextPolicy.Weight(600, false) == TaiwanFontWeight.Bold && FontTextPolicy.Weight(100, true) == TaiwanFontWeight.Bold);
        });
        Case("SYNTHETIC/SFNT corrupt bytes and absent face fail closed", () =>
        {
            foreach (byte[] bytes in new[] { Array.Empty<byte>(), new byte[16], Encoding.ASCII.GetBytes("ttcf000000000000") })
            { bool refused = false; try { new SfntFace(bytes, 1); } catch (InvalidDataException) { refused = true; } Assert(refused); }
        });
        using var plugin = AssemblyDefinition.ReadAssembly(Path.Combine(root, "src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll"));
        var all = CanonicalAssembly.Types(plugin.MainModule.Types).ToArray();
        static IEnumerable<MethodReference> Calls(MethodDefinition method) => method.HasBody ? method.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>() : [];
        Case("COMPILED_STRUCTURE/all adapters are connected to one active coordinator", () =>
        {
            var coordinator = all.Single(t => t.FullName == "HF1TW.Plugin.TaiwanFontRuntime");
            var calls = coordinator.Methods.SelectMany(Calls).ToArray();
            foreach (string adapter in new[] { "TmpFontAdapter", "LegacyFontAdapter", "ImguiFontAdapter", "TaiwanTextRegistry" }) Assert(calls.Any(m => m.DeclaringType.Name == adapter));
            Assert(all.Single(t => t.Name == "I2FontRuntime").Methods.Single(m => m.Name == "Start").Body.Instructions.Any(i => i.Operand is MethodReference m && m.DeclaringType.FullName == coordinator.FullName));
            Assert(!calls.Any(m => m.DeclaringType.Name == "I2FontAssets" || m.DeclaringType.Name == "I2FontPolicy" && m.Name == "Evaluate"));
        });
        Case("COMPILED_STRUCTURE/input adapter never reads composition payload or mutates input contract", () =>
        {
            var types = all.Where(t => new[] { "TaiwanFontRuntime", "TmpFontAdapter", "LegacyFontAdapter", "ImguiFontAdapter", "TaiwanTextRegistry", "FontDiagnostics", "TaiwanFontAssets" }.Contains(t.Name));
            var calls = types.SelectMany(t => t.Methods).SelectMany(Calls).ToArray();
            Assert(!calls.Any(m => m.Name == "get_compositionString" || m.Name == "set_text" || m.Name == "AddListener" || m.Name == "get_clipboard" || m.Name.Contains("caret", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("selection", StringComparison.OrdinalIgnoreCase)));
            Assert(!calls.Any(m => m.DeclaringType.FullName == "TMPro.TMP_Settings" && m.Name.StartsWith("set_", StringComparison.Ordinal)));
            Assert(!calls.Any(m => m.DeclaringType.FullName == "UnityEngine.GUI" && m.Name == "set_skin"));
        });

    }

    /// <summary>Require the supplied operation to reject the specific unsupported method form.</summary>
    /// <param name="action">Method-binding operation expected to fail.</param>
    /// <param name="code">Expected rejection code or distinguishing diagnostic.</param>
    private static void Refuses(Action action, string code)
    {
        try { action(); } catch (InvalidDataException error) when (error.Message == code) { return; }
        throw new InvalidOperationException("\u672a\u62d2\u7d55\uff1a" + code);
    }
    /// <summary>Generic callback used to verify rejection of an unbound method signature.</summary>
    /// <typeparam name="T">Unbound type parameter used to distinguish an open generic callback signature.</typeparam>
    private static void SyntheticGeneric<T>() { }
    /// <summary>Abstract fixture exposing an operation that has no managed body.</summary>
    private abstract class SyntheticAbstract
    {
        /// <summary>Synthetic abstract target used to check the method-body boundary.</summary>
        public abstract void Target();
    }
    /// <summary>Synthetic host type with an abstract property accessor.</summary>
    private abstract class SyntheticAbstractAccessor
    {
        /// <summary>Abstract getter used to distinguish native accessor allowlists from arbitrary bodyless methods.</summary>
        public abstract string Value { get; }
    }
    /// <summary>Exercise method binding for supported, unmanaged, abstract and generic forms.</summary>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    private static void MethodBoundaryCases(Action<string, Action> Case)
    {
        Case("SYNTHETIC/I2 \u5be6\u4f8b\u53ca\u975c\u614b\u5efa\u69cb\u5b50\u6392\u9664\u4e0d\u6ce2\u53ca\u4e00\u822c\u65b9\u6cd5\u8207\u539f\u751f\u5b57\u578b\u5beb\u5165", () =>
        {
            using var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("SYNTHETIC.ConstructorBoundary", new Version(1, 0)), "SYNTHETIC.ConstructorBoundary", ModuleKind.Dll);
            var module = assembly.MainModule;
            var type = new TypeDefinition("I2.Loc", "SYNTHETIC", Mono.Cecil.TypeAttributes.Public, module.TypeSystem.Object); module.Types.Add(type);
            foreach (string target in new[] { "I2.Loc.ILocalizeTarget", "TMPro.TMP_Text", "UnityEngine.UI.Text", "UnityEngine.TextMesh" })
                foreach (string name in new[] { ".ctor", ".cctor", "Dispatch" })
                {
                    var method = new MethodDefinition(name, Mono.Cecil.MethodAttributes.Public | (name == "Dispatch" ? 0 : Mono.Cecil.MethodAttributes.SpecialName | Mono.Cecil.MethodAttributes.RTSpecialName) | (name == ".cctor" ? Mono.Cecil.MethodAttributes.Static : 0), module.TypeSystem.Void); type.Methods.Add(method);
                    int split = target.LastIndexOf('.'); var owner = new TypeReference(target[..split], target[(split + 1)..], module, module.TypeSystem.CoreLibrary);
                    method.Body.Instructions.Add(Instruction.Create(OpCodes.Call, new MethodReference(target.StartsWith("I2.", StringComparison.Ordinal) ? ".ctor" : "set_font", module.TypeSystem.Void, owner)));
                    method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
                    Assert(FontHookContract.ObserveI2(method) == (name == "Dispatch"), target + "/" + name);
                    Assert(FontHookContract.NativeFontWriter(method) == !target.StartsWith("I2.", StringComparison.Ordinal), "\u539f\u751f\u5beb\u5165\u9078\u53d6\u4e0d\u5f97\u5168\u9762\u6392\u9664\u5efa\u69cb\u5b50");
                }
        });
        Case("SYNTHETIC/\u4f86\u6e90 MVID\u3001\u65b9\u6cd5\u7a2e\u985e\u3001\u5b8c\u6574\u7c3d\u7ae0\u8207\u539f\u59cb CIL \u8ca0\u4f8b\u4ecd\u62d2\u7d55", () =>
        {
            var assembly = typeof(FontCoverageTests).Assembly;
            Refuses(() => { using var bad = new FontHookContract(assembly, File.ReadAllBytes(assembly.Location), Guid.Empty.ToString()); }, "FontAssemblyIdentity");
            using var pin = new FontHookContract(assembly);
            Refuses(() => pin.Verify(typeof(FontCoverageTests).GetMethod(nameof(SyntheticGeneric), BindingFlags.Static | BindingFlags.NonPublic)!), "FontMethodKind");
            Refuses(() => pin.Verify(typeof(SyntheticAbstract).GetMethod("Target")!), "FontMethodKind");
            Refuses(() => pin.Verify(typeof(object).GetMethod("ToString")!), "FontMethodKind");
            var method = typeof(FontCoverageTests).GetMethod(nameof(Assert), BindingFlags.Static | BindingFlags.NonPublic)!;
            var metadata = (AssemblyDefinition)typeof(FontHookContract).GetField("metadata", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pin)!;
            var native = (MethodDefinition)metadata.MainModule.LookupToken(method.MetadataToken); string name = native.Name;
            try { native.Name += "_SYNTHETIC_DRIFT"; Refuses(() => pin.Verify(method), "FontMethodSignature"); } finally { native.Name = name; }
            var image = (byte[])typeof(FontHookContract).GetField("image", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pin)!;
            using var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(image, false));
            var section = pe.PEHeaders.SectionHeaders.Single(s => native.RVA >= s.VirtualAddress && native.RVA - s.VirtualAddress < Math.Max(s.VirtualSize, s.SizeOfRawData));
            int offset = section.PointerToRawData + native.RVA - section.VirtualAddress;
            int body = offset + ((image[offset] & 3) == 2 ? 1 : (BitConverter.ToUInt16(image, offset) >> 12) * 4); byte original = image[body];
            try { image[body] ^= 1; Refuses(() => pin.Verify(method), "FontMethodIl"); } finally { image[body] = original; }
            pin.Verify(method);
        });
    }

    /// <summary>Load the actual runtime planning logic and check contracts using isolated patch observations.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="gameRoot">Licensed game installation providing read-only managed assemblies.</param>
    private static void RunOfflineMethodPlan(string root, string gameRoot)
    {
        string child = Path.Combine(root, "artifacts/font-method-plan-child"); Directory.CreateDirectory(child);
        string project = Path.Combine(child, "FontMethodPlan.csproj"), report = Path.Combine(root, "artifacts/font-method-plan.json");
        File.WriteAllText(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>\n");
        File.WriteAllText(Path.Combine(child, "Program.cs"), """
            using System.Reflection;
            using System.Runtime.Loader;
            try {
                AssemblyLoadContext.Default.Resolving += (context, name) => {
                    foreach (string directory in new[] { Path.GetDirectoryName(args[0])!, Path.Combine(args[1], "HouseFlipper_Data/Managed"), Path.GetFullPath(Path.Combine(Path.GetDirectoryName(args[2])!, "../.cache/references")), Path.GetFullPath(Path.Combine(Path.GetDirectoryName(args[2])!, "../.cache/loader/BepInEx/core")) }) {
                        string path = Path.Combine(directory, name.Name + ".dll");
                        if (File.Exists(path)) return context.LoadFromAssemblyPath(Path.GetFullPath(path));
                    }
                    return null;
                };
                if (args.Length == 4) AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[3]));
                Assembly.LoadFrom(args[0]).GetType("FontCoverageTests", true)!.GetMethod(
                    args.Length == 4 ? "VerifyMissingStyle" : "VerifyOfflineMethodPlan", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { args[1], args[2] });
                return 0;
            } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            """);
        void Run(string stage, params string[] args)
        {
            var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("FontPlanChildNotStarted");
            using var stdout = new MemoryStream(); using var stderr = new MemoryStream();
            var output = process.StandardOutput.BaseStream.CopyToAsync(stdout); var errors = process.StandardError.BaseStream.CopyToAsync(stderr);
            process.WaitForExit(); Task.WaitAll(output, errors);
            File.WriteAllBytes(Path.Combine(child, stage + ".stdout.original.bin"), stdout.ToArray()); File.WriteAllBytes(Path.Combine(child, stage + ".stderr.original.bin"), stderr.ToArray());
            File.WriteAllText(Path.Combine(child, stage + ".json"), JsonConvert.SerializeObject(new { executable = "dotnet", arguments = args, workingDirectory = root, exitCode = process.ExitCode }, Formatting.Indented));
            Assert(process.ExitCode == 0, "\u96e2\u7dda\u65b9\u6cd5\u8a08\u756b\u5b50\u7a0b\u5e8f\u5931\u6557\uff1a" + stage + "; " + Encoding.UTF8.GetString(stderr.ToArray()));
        }
        Run("build", "build", project, "-c", "Release", "--configfile", Path.Combine(root, "NuGet.Config"), "--disable-build-servers", "--nologo", "-v:minimal", "-m:1", "-nr:false");
        Run("run", Path.Combine(child, "bin/Release/net11.0/FontMethodPlan.dll"), typeof(FontCoverageTests).Assembly.Location, gameRoot, report);
        // Remove only the private style accessor's property name from a disposable
        // real metadata image. Resolve this variant exclusively inside a second process.
        string variant = Path.Combine(child, "UnityEngine.IMGUIModule.dll");
        using (var assembly = AssemblyDefinition.ReadAssembly(Path.Combine(gameRoot, "HouseFlipper_Data/Managed/UnityEngine.IMGUIModule.dll")))
        {
            assembly.MainModule.GetType("UnityEngine.GUIStyle").Properties.Single(p => p.Name == "Internal_clipOffset").Name = "SyntheticMissingPrivateClip";
            assembly.MainModule.Mvid = Guid.NewGuid();
            assembly.Write(variant);
        }
        Run("missing-style", Path.Combine(child, "bin/Release/net11.0/FontMethodPlan.dll"), typeof(FontCoverageTests).Assembly.Location, gameRoot,
            Path.Combine(root, "artifacts/font-missing-style.json"), variant);
        var result = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(report));
        Assert((int)result["gameBindCount"]! > 0 && (int)result["explicitVerifyCount"]! > 0 && (int)result["guiBindCount"]! > 0 && (int)result["failed"]! == 0);
        Assert((bool)result["completeBuildPlans"]! && (bool)result["protectSetEqual"]! && (int)result["loadFontAssetVerified"]! == 2);
        Assert((string)result["testedPluginSha256"]! == HF1TW.Core.Fingerprint.File(Path.Combine(root, "src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll")));
        Assert(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Assembly-CSharp" || a.GetName().Name!.StartsWith("UnityEngine", StringComparison.Ordinal)), "\u5b50\u7a0b\u5e8f\u4e0d\u5f97\u6c61\u67d3\u4e3b\u6e2c\u8a66\u7a0b\u5e8f");
    }

    // Use the compiled product's actual group transactions. The controlled callback
    // store stands in for Harmony's apply/remove/readback methods; no Unity is started.
    /// <summary>Exercise real group installation and removal against a synthetic hook store.</summary>
    /// <param name="runtime">Instance of the production font planner populated from this test image.</param>
    /// <param name="missingStyle">True when the private style accessor was deliberately removed.</param>
    /// <param name="badStyleReadback">True to simulate incomplete readback of otherwise installed style hooks.</param>
    /// <returns>Recorded component/style counts, callback-hit delta and verified restoration result.</returns>
    private static object VerifyGroupInstall(object runtime, bool missingStyle, bool badStyleReadback)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = runtime.GetType();
        object[] Plans(string field) => ((System.Collections.IEnumerable)type.GetField(field, members)!.GetValue(runtime)!).Cast<object>().ToArray();
        var components = Plans("plans"); var styles = Plans("imguiPlans");
        Assert(components.Length > 0 && (missingStyle ? styles.Length == 0 : styles.Length > 0));
        var installed = new HashSet<object>(); int mutations = 0;
        Action<object> attach = p => { Assert(installed.Add(p)); mutations++; };
        Action<object> detach = p => { installed.Remove(p); };
        Func<object, bool> present = p => installed.Contains(p);
        Func<bool> ready = () => true;
        var required = type.GetMethod("InstallComponents", members)!;
        object?[] refused = { (Func<bool>)(() => false), attach, detach, present, false };
        Assert(!(bool)required.Invoke(runtime, refused)! && mutations == 0);
        object?[] setup = { ready, attach, detach, present, false };
        Assert((bool)required.Invoke(runtime, setup)! && installed.SetEquals(components));
        type.GetMethod("InstallStyleHooks", members)!.Invoke(runtime, new object[] { ready, attach, detach, (Func<object, bool>)(p => present(p) && !badStyleReadback) });
        bool gui = (bool)type.GetField("imguiInstalled", members)!.GetValue(runtime)!;
        Assert(gui == (!missingStyle && !badStyleReadback));
        Assert(installed.SetEquals(gui ? components.Concat(styles) : components));
        var diag = type.GetField("Diagnostics", members)!.GetValue(runtime)!;
        var count = (long)diag.GetType().GetField("Installed", members)!.GetValue(diag)!;
        Assert(count == installed.Count);
        var current = type.GetField("current", BindingFlags.Static | BindingFlags.NonPublic)!;
        var enabled = type.GetField("playerEnabled", members)!;
        bool wasEnabled = (bool)enabled.GetValue(runtime)!;
        var counters = (long[])diag.GetType().GetField("hits", members)!.GetValue(diag)!;
        int index = (int)FontTechnology.Imgui;
        long priorHits = counters[index], hitDelta;
        current.SetValue(null, runtime);
        try
        {
            // Entry counters run before language eligibility. Disable publication to avoid
            // executing native Unity initialization in this real-metadata child.
            enabled.SetValue(runtime, false);
            var plan = styles.Length == 0 ? components[0] : styles[0];
            var target = (MethodInfo)plan.GetType().GetField("Method", members)!.GetValue(plan)!;
            type.GetMethod("ImguiHit", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { target });
            hitDelta = counters[index] - priorHits;
            Assert(hitDelta == (gui ? 1 : 0), "IMGUI hook entry counter expected=" + (gui ? 1 : 0) + " observed=" + hitDelta);
            if (!gui) Assert(type.GetMethod("PrivateStyle", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object?[] { null }) == null);
        }
        finally { enabled.SetValue(runtime, wasEnabled); current.SetValue(null, null); }
        Assert((bool)type.GetMethod("RemoveComponents", members)!.Invoke(runtime, new object[] { detach })!);
        Assert(installed.SetEquals(gui ? styles : Array.Empty<object>()));
        foreach (var p in styles) detach(p);
        Assert(installed.Count == 0);
        return new
        {
            syntheticHookStore = true,
            componentHooks = components.Length,
            styleHooks = gui ? styles.Length : 0,
            stylePlanned = styles.Length,
            styleReadbackFault = badStyleReadback,
            missingPrivateStyle = missingStyle,
            imguiHookHitDelta = hitDelta,
            restored = true,
            sharedFailureWrites = 0,
            unity = "NOT_EXECUTED"
        };
    }

    /// <summary>Verify the response when a required font style cannot be bound from the observed source.</summary>
    /// <param name="gameRoot">Licensed game installation providing read-only managed assemblies.</param>
    /// <param name="report">Destination for the observed missing-style result and diagnostic messages.</param>
    private static void VerifyMissingStyle(string gameRoot, string report)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        string path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(report)!, "../src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll"));
        var type = Assembly.LoadFrom(path).GetType("HF1TW.Plugin.TaiwanFontRuntime", true)!;
        var messages = new List<string>();
        var runtime = Activator.CreateInstance(type, members, null, new object?[] { (Action<string>)messages.Add, null }, null)!;
        type.GetField("game", members)!.SetValue(runtime, Assembly.LoadFrom(Path.Combine(gameRoot, "HouseFlipper_Data/Managed/Assembly-CSharp.dll")));
        type.GetMethod("BuildPlans", members)!.Invoke(runtime, null);
        Assert(messages.Any(m => m.Contains("Internal_clipOffset")) && messages.Any(m => m.Contains("ImguiUnavailable stage=Plan")));
        var result = VerifyGroupInstall(runtime, true, false);
        File.WriteAllText(report, JsonConvert.SerializeObject(new { pluginSha256 = HF1TW.Core.Fingerprint.File(path), result, messages }, Formatting.Indented));
    }

    // Invoked only in the generated child. It resolves metadata and reads CIL; no game method or Harmony patch is executed.
    /// <summary>Read actual assemblies in an isolated child and exercise the product planner using synthetic ownership observations.</summary>
    /// <param name="gameRoot">Licensed game installation providing read-only managed assemblies.</param>
    /// <param name="report">Destination for metadata identities, contract bindings and group-isolation evidence.</param>
    private static void VerifyOfflineMethodPlan(string gameRoot, string report)
    {
        string managed = Path.Combine(gameRoot, "HouseFlipper_Data/Managed");
        var records = new List<object>(); var failures = new List<string>(); var identities = new List<object>();
        var catalogs = new Dictionary<Assembly, (IDisposable Pin, IEnumerable<MethodDefinition> Methods, Func<MethodDefinition, MethodInfo> Bind, Action<MethodInfo> Verify)>();
        string pluginPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(report)!, "../src/HF1TW.Plugin/bin/Release/netstandard2.0/HF1TW.Plugin.dll"));
        string testedPluginSha256 = HF1TW.Core.Fingerprint.File(pluginPath);
        int gameBinds = 0, explicitVerifies = 0, guiBinds = 0; string? constructorFailure = null; bool constructorInfo = false, copyConstructorProtected = false;
        bool completeBuildPlans = false, protectSetEqual = false; int loadFontAssetVerified = 0;
        var protection = new List<object>(); var protectionFailures = new List<object>(); var negativeCases = new List<object>();
        var explicitTargets = new HashSet<MethodInfo>();
        object? fullPlan = null;
        try
        {
            // Use the actual newly built product DLL, not the test assembly's linked copy of the contract.
            var hook = Assembly.LoadFrom(pluginPath).GetType("HF1TW.Plugin.FontHookContract", true)!;
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic, statics = BindingFlags.Static | BindingFlags.NonPublic;
            var observeI2 = hook.GetMethod("ObserveI2", statics)!.CreateDelegate<Func<MethodDefinition, bool>>();
            var observeBui = hook.GetMethod("ObserveBui", statics)!.CreateDelegate<Func<MethodDefinition, bool>>();
            var nativeFontWriter = hook.GetMethod("NativeFontWriter", statics)!.CreateDelegate<Func<MethodDefinition, bool>>();
            Assembly Load(string file)
            {
                var assembly = Assembly.LoadFrom(Path.Combine(managed, file));
                var pin = (IDisposable)Activator.CreateInstance(hook, instance, null, new object[] { assembly }, null)!;
                catalogs.Add(assembly, (pin, (IEnumerable<MethodDefinition>)hook.GetProperty("Methods", instance)!.GetValue(pin)!, hook.GetMethod("Bind", instance)!.CreateDelegate<Func<MethodDefinition, MethodInfo>>(pin), hook.GetMethod("Verify", instance)!.CreateDelegate<Action<MethodInfo>>(pin)));
                identities.Add(new { path = assembly.Location, sha256 = HF1TW.Core.Fingerprint.File(assembly.Location), mvid = assembly.ManifestModule.ModuleVersionId }); return assembly;
            }
            var game = Load("Assembly-CSharp.dll");
            var tmp = Load("Unity.TextMeshPro.dll");
            var ui = Load("UnityEngine.UI.dll");
            var gui = Load("UnityEngine.IMGUIModule.dll");
            Load("UnityEngine.TextRenderingModule.dll");
            Load("UnityEngine.CoreModule.dll");
            void Verify(string group, MethodDefinition? definition, Func<MethodInfo> bind)
            {
                try { var method = bind(); records.Add(new { group, token = method.MetadataToken, signature = definition?.FullName ?? method.ToString(), runtimeType = method.GetType().FullName, status = "PASS" }); }
                catch (Exception error) { failures.Add(error.ToString()); records.Add(new { group, token = definition?.MetadataToken.ToInt32(), signature = definition?.FullName, status = "FAIL", error = error.ToString() }); }
            }
            void Add(Assembly owner, string type, string name, params string[] parameters)
            {
                explicitVerifies++;
                Verify("explicit", null, () => { var method = owner.GetType(type, true)!.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Single(m => m.Name == name && m.GetParameters().Select(p => p.ParameterType.FullName).SequenceEqual(parameters)); catalogs[method.Module.Assembly].Verify(method); explicitTargets.Add(method); return method; });
            }
            foreach (string type in new[] { "TMPro.TextMeshProUGUI", "TMPro.TextMeshPro" }) { Add(tmp, type, "OnEnable"); Add(tmp, type, "GenerateTextMesh"); }
            Add(tmp, "TMPro.TMP_Text", "ParseInputText"); Add(tmp, "TMPro.TMP_Text", "GetTextElement", "System.UInt32", "TMPro.TMP_FontAsset", "TMPro.FontStyles", "TMPro.FontWeight", "System.Boolean&");
            Add(tmp, "TMPro.TMP_Text", "set_font", "TMPro.TMP_FontAsset");
            foreach (string name in new[] { "set_fontSharedMaterial", "set_fontMaterial" }) Add(tmp, "TMPro.TMP_Text", name, "UnityEngine.Material");
            foreach (string name in new[] { "set_fontSharedMaterials", "set_fontMaterials" }) Add(tmp, "TMPro.TMP_Text", name, "UnityEngine.Material[]");
            Add(tmp, "TMPro.TMP_InputField", "UpdateLabel"); Add(ui, "UnityEngine.UI.Text", "OnEnable"); Add(ui, "UnityEngine.UI.Text", "OnPopulateMesh", "UnityEngine.UI.VertexHelper"); Add(ui, "UnityEngine.UI.Text", "set_font", "UnityEngine.Font");
            foreach (var method in catalogs[gui].Methods.Where(m => m.DeclaringType.FullName == "UnityEngine.GUIStyle" && !m.IsStatic && new[] { "Draw", "DrawCursor", "DrawWithTextSelection", "CalcSize", "CalcSizeWithConstraints", "CalcHeight", "CalcMinMaxWidth" }.Contains(m.Name)))
            { guiBinds++; Verify("GUIStyle", method, () => catalogs[gui].Bind(method)); }
            var selected = catalogs[game].Methods.ToArray();
            var excluded = selected.Single(m => m.DeclaringType.FullName == "I2.Loc.LocalizeTarget`1" && m.IsConstructor && !m.IsStatic);
            constructorInfo = game.ManifestModule.ResolveMethod(excluded.MetadataToken.ToInt32()) is ConstructorInfo;
            Assert(constructorInfo && !observeI2(excluded));
            try { catalogs[game].Bind(excluded); throw new InvalidOperationException("\u5efa\u69cb\u5b50\u4e0d\u5f97\u653e\u5bec\u6210 MethodInfo"); }
            catch (InvalidDataException error) when (error.Message == "FontMethodResolve") { constructorFailure = error.ToString(); }
            foreach (var method in selected)
            {
                if (nativeFontWriter(method)) { gameBinds++; Verify("NativeFontWriter", method, () => catalogs[game].Bind(method)); }
                bool i2 = observeI2(method), bui = observeBui(method);
                if (i2 || bui) { gameBinds++; Verify(i2 ? "I2" : "Bui", method, () => catalogs[game].Bind(method)); }
            }
            // Read Protect's actual argument lists from the final DLL, rather than maintaining a second list.
            using var product = AssemblyDefinition.ReadAssembly(pluginPath);
            var runtimeDefinition = CanonicalAssembly.Types(product.MainModule.Types).Single(t => t.FullName == "HF1TW.Plugin.TaiwanFontRuntime");
            var instructions = runtimeDefinition.Methods.Single(m => m.Name == "BuildPlans").Body.Instructions;
            var requests = new List<(Type Type, string[] Properties)>();
            for (int index = 0; index < instructions.Count; index++)
            {
                if (instructions[index].Operand is not MethodReference called || called.Name != "Protect") continue;
                int start = index - 1;
                while (start >= 0 && instructions[start].OpCode != OpCodes.Ldtoken) start--;
                Assert(start >= 0 && instructions[start].Operand is TypeReference, "Protect type token");
                var reference = (TypeReference)instructions[start].Operand;
                var assembly = catalogs.Keys.Single(a => a.GetName().Name == ((AssemblyNameReference)reference.Scope).Name);
                requests.Add((assembly.GetType(reference.FullName, true)!, instructions.Skip(start + 1).Take(index - start - 1).Where(i => i.OpCode == OpCodes.Ldstr).Select(i => (string)i.Operand).ToArray()));
            }
            Assert(requests.Count > 0 && requests.All(r => r.Properties.Length != 0), "\u5b8c\u6574 Protect \u547c\u53eb\u96c6\u5408");
            var runtimeType = hook.Assembly.GetType("HF1TW.Plugin.TaiwanFontRuntime", true)!;
            object NewRuntime() => Activator.CreateInstance(runtimeType, instance, null, new object?[] { (Action<string>)(line => Console.Error.WriteLine(line)), null }, null)!;
            var propertyRuntime = NewRuntime();
            var protectMethod = runtimeType.GetMethod("Protect", instance)!;
            var dictionary = (System.Collections.IDictionary)Activator.CreateInstance(protectMethod.GetParameters()[0].ParameterType)!;
            foreach (var pair in catalogs) dictionary.Add(pair.Key, pair.Value.Pin);
            var expectedAccessors = new HashSet<MethodBase>();
            foreach (var request in requests)
                foreach (string name in request.Properties)
                {
                    var property = request.Type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ?? throw new MissingMemberException(request.Type.FullName, name);
                    foreach (var accessor in property.GetAccessors(true))
                    {
                        expectedAccessors.Add(accessor);
                        string oldStatus = "EXTERN_NO_CIL", reflectionSignature = accessor.ReturnType.FullName!.Replace('+', '/') + " " + accessor.DeclaringType!.FullName!.Replace('+', '/') + "::" + accessor.Name + "(" + string.Join(",", accessor.GetParameters().Select(p => (p.ParameterType.FullName ?? "").Replace('+', '/'))) + ")";
                        var metadata = (AssemblyDefinition)hook.GetField("metadata", instance)!.GetValue(catalogs[accessor.Module.Assembly].Pin)!;
                        var native = (MethodDefinition)metadata.MainModule.LookupToken(accessor.MetadataToken);
                        if (accessor.GetMethodBody() != null)
                        {
                            try { catalogs[accessor.Module.Assembly].Verify(accessor); oldStatus = "PASS"; }
                            catch (Exception error)
                            {
                                oldStatus = error.Message;
                                protectionFailures.Add(new { type = request.Type.FullName, property = name, accessor = accessor.Name, module = accessor.Module.Name, mvid = accessor.Module.ModuleVersionId, token = "0x" + accessor.MetadataToken.ToString("X8"), reflectionSignature, metadataSignature = native.FullName, native.HasBody, staticEqual = native.IsStatic == accessor.IsStatic, error = error.ToString() });
                            }
                        }
                        protection.Add(new { type = request.Type.FullName, property = name, accessor = accessor.Name, module = accessor.Module.Name, mvid = accessor.Module.ModuleVersionId, token = "0x" + accessor.MetadataToken.ToString("X8"), oldStatus, reflectionSignature, metadataSignature = native.FullName });
                    }
                    protectMethod.Invoke(propertyRuntime, new object[] { dictionary, request.Type, new[] { name } });
                }
            HashSet<MethodBase> ProtectedAccessors() =>
                ((HashSet<MethodBase>)runtimeType.GetField("nativePaths", instance)!.GetValue(propertyRuntime)!)
                .Union((HashSet<MethodBase>)runtimeType.GetField("imguiPaths", instance)!.GetValue(propertyRuntime)!).ToHashSet();
            protectSetEqual = ProtectedAccessors().SetEquals(expectedAccessors);
            Assert(protectSetEqual && !((System.Collections.IEnumerable)runtimeType.GetField("plans", instance)!.GetValue(propertyRuntime)!).Cast<object>().Any(), "Protect \u4e0d\u5f97\u5b89\u88dd\u639b\u9264\u6216\u6f0f\u6389 accessor");
            void RejectProtection(Type type, string property, string expected)
            {
                var before = ProtectedAccessors().ToArray();
                try { protectMethod.Invoke(propertyRuntime, new object[] { dictionary, type, new[] { property } }); throw new InvalidOperationException("\u672a\u62d2\u7d55 " + expected); }
                catch (TargetInvocationException error) when (error.InnerException is MissingMemberException && expected == "MissingMemberException" || error.InnerException is InvalidDataException invalid && invalid.Message.StartsWith(expected, StringComparison.Ordinal))
                { negativeCases.Add(new { type = type.FullName, property, expected, error = error.ToString() }); }
                Assert(ProtectedAccessors().SetEquals(before), "\u8ca0\u4f8b\u4e0d\u5f97\u6c61\u67d3\u4fdd\u8b77\u96c6\u5408");
            }
            RejectProtection(requests[0].Type, "SYNTHETIC_MISSING_PROPERTY", "MissingMemberException");
            RejectProtection(typeof(SyntheticAbstractAccessor), "Value", "FontProtectedAssembly");
            using (var syntheticPin = (IDisposable)Activator.CreateInstance(hook, instance, null, new object[] { typeof(FontCoverageTests).Assembly }, null)!)
            {
                dictionary.Add(typeof(FontCoverageTests).Assembly, syntheticPin);
                try { RejectProtection(typeof(SyntheticAbstractAccessor), "Value", "FontProtectedAccessor"); }
                finally { dictionary.Remove(typeof(FontCoverageTests).Assembly); }
            }
            // Execute the real BuildPlans, including its later LoadFontAsset verification and ownership construction.
            // Only .NET constructors and reflection run here; no Unity API or Harmony installation is invoked.
            var runtime = NewRuntime();
            var contractType = hook.Assembly.GetType("HF1TW.Plugin.I2FontContract", true)!;
            var contract = contractType.GetMethod("BindLanguage", statics)!.Invoke(null, new object[] { game })!;
            runtimeType.GetField("game", instance)!.SetValue(runtime, game); runtimeType.GetField("contract", instance)!.SetValue(runtime, contract);
            runtimeType.GetMethod("BuildPlans", instance)!.Invoke(runtime, null);
            var coreNative = (HashSet<MethodBase>)runtimeType.GetField("nativePaths", instance)!.GetValue(runtime)!;
            var guiNative = (HashSet<MethodBase>)runtimeType.GetField("imguiPaths", instance)!.GetValue(runtime)!;
            var actualNative = coreNative.Union(guiNative).ToHashSet();
            var actualPlans = ((System.Collections.IEnumerable)runtimeType.GetField("plans", instance)!.GetValue(runtime)!).Cast<object>().Select(p => (MethodInfo)p.GetType().GetField("Method", instance)!.GetValue(p)!).ToHashSet();
            actualPlans.UnionWith(((System.Collections.IEnumerable)runtimeType.GetField("imguiPlans", instance)!.GetValue(runtime)!).Cast<object>().Select(p => (MethodInfo)p.GetType().GetField("Method", instance)!.GetValue(p)!));
            var expectedNative = new HashSet<MethodBase>(expectedAccessors);
            foreach (var method in selected.Where(nativeFontWriter)) expectedNative.Add(game.ManifestModule.ResolveMethod(method.MetadataToken.ToInt32())!);
            foreach (string type in new[] { "TMPro.TextMeshProUGUI", "TMPro.TextMeshPro" })
            {
                var method = tmp.GetType(type, true)!.GetMethod("LoadFontAsset", BindingFlags.Instance | BindingFlags.NonPublic)!;
                catalogs[tmp].Verify(method); expectedNative.Add(method); loadFontAssetVerified++;
            }
            var guiTypeForSet = gui.GetType("UnityEngine.GUIStyle", true)!;
            expectedNative.Add(guiTypeForSet.GetConstructor(new[] { guiTypeForSet })!);
            expectedNative.Add(guiTypeForSet.GetMethod("Internal_Copy", BindingFlags.Static | BindingFlags.NonPublic)!);
            Assert(actualNative.SetEquals(expectedNative), "BuildPlans \u5b8c\u6574 nativePaths \u96c6\u5408");
            var expectedPlans = selected.Where(m => observeI2(m) || observeBui(m)).Select(m => (MethodInfo)game.ManifestModule.ResolveMethod(m.MetadataToken.ToInt32())!).ToHashSet();
            expectedPlans.UnionWith((MethodInfo[])contractType.GetProperty("LanguageWriters", instance)!.GetValue(contract)!);
            foreach (var method in catalogs[gui].Methods.Where(m => m.DeclaringType.FullName == "UnityEngine.GUIStyle" && !m.IsStatic && new[] { "Draw", "DrawCursor", "DrawWithTextSelection", "CalcSize", "CalcSizeWithConstraints", "CalcHeight", "CalcMinMaxWidth" }.Contains(m.Name))) expectedPlans.Add(catalogs[gui].Bind(method));
            expectedPlans.UnionWith(explicitTargets);
            Assert(actualPlans.SetEquals(expectedPlans) && actualPlans.Count == 122);
            var ownership = runtimeType.GetField("ownership", instance)!.GetValue(runtime)!;
            var check = ownership.GetType().GetMethod("Check", instance)!;
            int conflicts = 0;
            foreach (var accessor in expectedAccessors)
                foreach (FontPatchKind kind in Enum.GetValues<FontPatchKind>())
                {
                    var patch = new HarmonyLib.Patch(typeof(FontCoverageTests).GetMethod(nameof(Assert), statics)!, 0, "SYNTHETIC.unknown.owner", HarmonyLib.Priority.Last, [], [], false);
                    HarmonyLib.Patch[] Kind(FontPatchKind candidate) => kind == candidate ? new[] { patch } : [];
                    var snapshot = new HarmonyLib.Patches(Kind(FontPatchKind.Prefix), Kind(FontPatchKind.Postfix), Kind(FontPatchKind.Transpiler), Kind(FontPatchKind.Finalizer), Kind(FontPatchKind.ILManipulator));
                    object?[] arguments = { (Func<MethodBase, HarmonyLib.Patches?>)(m => m.Equals(accessor) ? snapshot : null), Array.Empty<MethodBase>(), false, null };
                    var subgroup = guiNative.Contains(accessor) ? runtimeType.GetField("imguiOwnership", instance)!.GetValue(runtime)! : ownership;
                    Assert(!(bool)check.Invoke(subgroup, arguments)!);
                    var conflict = arguments[3]!;
                    Assert(accessor.Equals(conflict.GetType().GetField("Method", instance)!.GetValue(conflict)) && conflict.GetType().GetField("Kind", instance)!.GetValue(conflict)!.ToString() == kind.ToString() && conflict.GetType().GetField("Reason", instance)!.GetValue(conflict)!.ToString() == "ForeignOverlap");
                    conflicts++;
                }
            var success = VerifyGroupInstall(runtime, false, false);
            var rejected = NewRuntime();
            runtimeType.GetField("game", instance)!.SetValue(rejected, game);
            runtimeType.GetMethod("BuildPlans", instance)!.Invoke(rejected, null);
            var readback = VerifyGroupInstall(rejected, false, true);
            var processMetadata = TranslationTests.VerifyOptionalProcessMetadata(hook.Assembly, Path.GetDirectoryName(report)!);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(report)!, "runtime-isolation.json"),
                JsonConvert.SerializeObject(new { pluginSha256 = testedPluginSha256, success, readback, processMetadata }, Formatting.Indented));
            completeBuildPlans = true;
            object Identity(MethodBase method) => new { type = method.DeclaringType!.FullName, method = method.Name, module = method.Module.Name, mvid = method.Module.ModuleVersionId, token = "0x" + method.MetadataToken.ToString("X8") };
            fullPlan = new { boundary = "REAL_BUILDPLANS_WITH_SYNTHETIC_PATCH_SNAPSHOTS; NO_UNITY_INITIALIZATION_OR_PATCH_INSTALL", protectCalls = requests.Count, accessorCount = expectedAccessors.Count, nativePathsCount = actualNative.Count, plansCount = actualPlans.Count, accessorPlanOverlap = expectedAccessors.Count(m => m is MethodInfo info && actualPlans.Contains(info)), exactAccessorConflictChecks = conflicts, nativePaths = actualNative.Select(Identity), plans = actualPlans.Select(Identity) };
            var guiType = gui.GetType("UnityEngine.GUIStyle", true)!;
            MethodBase copy = guiType.GetConstructor(new[] { guiType }) ?? throw new MissingMethodException("GUIStyle.ctor(GUIStyle)");
            var guard = new FontPatchOwnership("SYNTHETIC.offline.owner", HarmonyLib.Priority.Last, [], [copy], []);
            var reads = new HashSet<MethodBase>();
            copyConstructorProtected = copy is ConstructorInfo && guard.Check(m => { reads.Add(m); return null; }, [], false, out _) && reads.Contains(copy);
            Assert(copyConstructorProtected && gameBinds > 0 && explicitVerifies > 0 && guiBinds > 0 && failures.Count == 0);
        }
        catch (Exception error) { failures.Add(error.ToString()); Console.Error.WriteLine(error); throw; }
        finally
        {
            foreach (var catalog in catalogs.Values)
                try { catalog.Pin.Dispose(); } catch (Exception error) { failures.Add(error.ToString()); Console.Error.WriteLine(error); }
            File.WriteAllText(report, JsonConvert.SerializeObject(new { boundary = "REAL_OFFLINE_BUILDPLANS; UNITY_INITIALIZATION_AND_HARMONY_INSTALL_NOT_EXECUTED", testedPluginPath = pluginPath, testedPluginSha256, gameBindCount = gameBinds, explicitVerifyCount = explicitVerifies, guiBindCount = guiBinds, completeBuildPlans, protectSetEqual, loadFontAssetVerified, protection, originalVerifyFailures = protectionFailures, firstOriginalVerifyFailure = protectionFailures.FirstOrDefault(), negativeCases, fullPlan, constructorInfo, constructorExcluded = constructorInfo && constructorFailure != null, expectedConstructorBindFailure = constructorFailure, copyConstructorProtected, failed = failures.Count, failures, identities, records }, Formatting.Indented) + "\n");
        }
    }
}
