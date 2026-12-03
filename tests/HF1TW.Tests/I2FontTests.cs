using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using HF1TW.Plugin;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Newtonsoft.Json;

// Pure models + current real DLL metadata. No Unity objects, Harmony install or game execution.
/// <summary>Verifies semantic language getter and writer contracts against deliberately varied Cecil fixtures.</summary>
internal static class I2FontTests
{
    /// <summary>Record an unmet synthetic font contract as a test failure.</summary>
    /// <param name="value">True when the stated test invariant holds.</param>
    /// <param name="message">Diagnostic identifying the expected behavior that was violated.</param>
    /// <exception cref="InvalidOperationException">The observed result violates the font contract under test.</exception>
    private static void Assert(bool value, string message = "Language method binding assertion") { if (!value) throw new InvalidOperationException(message); }
    // Build just the reviewed language roles. Padding rows deliberately renumber every
    // getter, writer and backing field independently of the historical game assembly.
    /// <summary>Create the isolated assembly used to check actual getter and writer method semantics.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="corruptGetter">Substitute an incorrect getter body in the synthetic assembly.</param>
    /// <param name="corruptWriter">Substitute an incorrect language writer body in the synthetic assembly.</param>
    /// <returns>The generated managed assembly exposing the chosen getter/writer variants.</returns>
    private static System.Reflection.Assembly LanguageFixture(string root, bool corruptGetter, bool corruptWriter)
    {
        string id = "SyntheticLanguage" + Guid.NewGuid().ToString("N");
        using var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(id, new Version(1, 0)), id, ModuleKind.Dll);
        var module = assembly.MainModule; var roles = HF1TW.Compatibility.CompatibilityBaseline.Embedded().Roles;
        string RoleName(string role) => roles[role].FullName.Split(new[] { "::" }, StringSplitOptions.None)[1].Split('(')[0];
        var target = new TypeDefinition("", roles["languageName"].DeclaringType, TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(target);
        MethodDefinition Method(string name, TypeReference result, params TypeReference[] parameters)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static, result);
            foreach (var t in parameters) method.Parameters.Add(new ParameterDefinition(t));
            target.Methods.Add(method); return method;
        }
        FieldDefinition Field(string name)
        {
            var field = new FieldDefinition(name, FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.String);
            target.Fields.Add(field); return field;
        }
        Method("Padding", module.TypeSystem.Void).Body.GetILProcessor().Emit(OpCodes.Ret); Field("PaddingField");
        var nameField = Field("\u065c\u063e\u0676\u066c\u0677\u067b"); var codeField = Field("\u066a\u0688\u0682\u0670\u0618\u0618");
        var init = Method("\u063c\u0666\u0626\u0665\u0626\u0668", module.TypeSystem.Void); init.Body.GetILProcessor().Emit(OpCodes.Ret);
        var derive = Method("\u0627\u062d\u0659\u0680\u063f\u0614", module.TypeSystem.String, module.TypeSystem.String);
        var il = derive.Body.GetILProcessor(); il.Emit(OpCodes.Ldstr, "zh-TW"); il.Emit(OpCodes.Ret);
        foreach (string role in new[] { "languageName", "languageCode" })
        {
            il = Method(RoleName(role), module.TypeSystem.String).Body.GetILProcessor();
            il.Emit(OpCodes.Call, init); il.Emit(OpCodes.Ldsfld, role == "languageName" || corruptGetter ? nameField : codeField); il.Emit(OpCodes.Ret);
        }
        il = Method(RoleName("languageWriter0"), module.TypeSystem.Void, module.TypeSystem.String, module.TypeSystem.String, module.TypeSystem.Boolean, module.TypeSystem.Boolean).Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Stsfld, nameField);
        il.Emit(corruptWriter ? OpCodes.Ldarg_0 : OpCodes.Ldarg_1); il.Emit(OpCodes.Stsfld, codeField); il.Emit(OpCodes.Ret);
        il = Method(RoleName("languageWriter1"), module.TypeSystem.Void, module.TypeSystem.String).Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Stsfld, nameField); il.Emit(OpCodes.Ldsfld, nameField); il.Emit(OpCodes.Call, derive); il.Emit(OpCodes.Stsfld, codeField); il.Emit(OpCodes.Ret);
        string path = Path.Combine(root, "artifacts", "fixtures", id + ".dll"); Directory.CreateDirectory(Path.GetDirectoryName(path)!); assembly.Write(path);
        return System.Reflection.Assembly.LoadFile(path);
    }

    /// <summary>Exercise the verified font-method contract and the rollback behavior of the production transaction.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    internal static void Run(string root, Action<string, Action> Case)
    {
        Case("SYNTHETIC equivalent reordered language tokens bind live writers and IME code field", () =>
        {
            var game = LanguageFixture(root, false, false);
            var contract = I2FontContract.BindLanguage(game);
            contract.LanguageWriters[0].Invoke(null, new object[] { "Chinese Traditional", "zh-TW", true, true });
            Assert((string?)contract.LanguageName.GetValue(null) == "Chinese Traditional" && (string?)I2FontContract.BindCode(game).GetValue(null) == "zh-TW");
        });
        Case("SYNTHETIC swapped getter field and changed writer semantics reject only their dependent operations", () =>
        {
            var getter = LanguageFixture(root, true, false);
            var writer = LanguageFixture(root, false, true);
            try { I2FontContract.BindCode(getter); throw new InvalidOperationException("Swapped getter accepted"); }
            catch (InvalidDataException ex) { Assert(ex.Message.Contains("LanguageGetterSemantics")); }
            try { I2FontContract.BindLanguage(writer); throw new InvalidOperationException("Altered writer accepted"); }
            catch (InvalidDataException ex) { Assert(ex.Message.Contains("LanguageWriterSemantics")); }
            Assert(I2FontContract.BindCode(writer).FieldType == typeof(string));
            try { using var mixed = new FontHookContract(writer, File.ReadAllBytes(getter.Location), writer.ManifestModule.ModuleVersionId.ToString()); throw new InvalidOperationException("Mixed image accepted"); }
            catch (InvalidDataException ex) { Assert(ex.Message == "FontMetadataIdentity"); }
        });
    }
}
