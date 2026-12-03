using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HF1TW.Core;
using HF1TW.Compatibility;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace HF1TW.Plugin
{
    // Read-only metadata inspection and live language bindings. Neither executes game methods.
    /// <summary>Binds the native language fields and writers that govern safe reversible font publication.</summary>
    internal sealed class I2FontContract
    {
        /// <summary>Exact native helper signature recognized when selecting observed I2 font writers.</summary>
        internal const string HelperSignature = "System.Void I2.Loc.LocalizeTarget_TextMeshPro_Label::\u0649\u0675\u0657\u066f\u0619\u062f(TMPro.TMP_Text,TMPro.TMP_FontAsset)";
        /// <summary>Created only after the required getters and writer roles were resolved in one observed image.</summary>
        private I2FontContract() { }
        /// <summary>Validated native static field backing the current language name.</summary>
        internal FieldInfo LanguageName { get; private set; } = null!;
        /// <summary>Validated native static field backing the current locale code.</summary>
        internal FieldInfo LanguageCode { get; private set; } = null!;
        /// <summary>Verified native writers whose callbacks delimit a language-generation transition.</summary>
        internal MethodInfo[] LanguageWriters { get; private set; } = Array.Empty<MethodInfo>();

        // Resolve roles in this image by their signatures. Bind through the same observed
        // image so a token can identify a different method in another build without being trusted.
        /// <summary>Locates the single static, nonabstract implementation matching a language role's exact signature.</summary>
        /// <param name="catalog">Verified type and method index for the same host assembly.</param>
        /// <param name="expected">Expected signature and method semantics for the named language role.</param>
        /// <param name="role">Stable semantic role used to identify the expected game method.</param>
        /// <returns>Unique metadata declaration matching the required static method signature.</returns>
        /// <exception cref="System.IO.InvalidDataException">The required role is missing or does not have one matching static method.</exception>
        private static MethodDefinition Role(FontHookContract catalog, MethodEvidence expected, string role)
        {
            var matches = catalog.DeclaredMethods(expected.DeclaringType).Where(m => m.IsStatic && m.HasBody && m.FullName == expected.FullName).ToArray();
            if (matches.Length != 1)
                throw new InvalidDataException("Language role=" + role + " expected one " + expected.FullName + "; observed=" + matches.Length);
            return matches[0];
        }

        // IME observes only the language code. It needs neither the name getter nor the
        // coordinator's language-changing callbacks to release its field-specific resources.
        /// <summary>Resolves the actual static language-code field through the verified getter in the current game assembly.</summary>
        /// <param name="game">Currently loaded game assembly supplying the methods and language state.</param>
        /// <returns>Verified static backing field for the current language code.</returns>
        internal static FieldInfo BindCode(Assembly game)
        {
            using (var catalog = new FontHookContract(game))
                return ReadField(game, catalog, CompatibilityBaseline.Embedded().Roles["languageCode"], "languageCode", CodeFieldName);
        }
        /// <summary>Original game's field identifier expected in the language name getter body.</summary>
        private const string NameFieldName = "\u065c\u063e\u0676\u066c\u0677\u067b";
        /// <summary>Original game's locale field identifier expected in the language code getter body.</summary>
        private const string CodeFieldName = "\u066a\u0688\u0682\u0670\u0618\u0618";
        /// <summary>Native initializer both reviewed getters must invoke before reading their field.</summary>
        private const string InitializeLanguageName = "\u063c\u0666\u0626\u0665\u0626\u0668";
        /// <summary>Reviewed native name-to-code lookup called by the one-argument writer.</summary>
        private const string CodeFromName = "\u0627\u062d\u0659\u0680\u063f\u0614";

        // Prove that the live getter initializes the language and reads the intended
        // backing field. The field token is derived from the verified body of this getter.
        /// <summary>Requires an initializing getter followed by the expected string field read before resolving the live field token.</summary>
        /// <param name="game">Currently loaded game assembly supplying the methods and language state.</param>
        /// <param name="catalog">Verified type and method index for the same host assembly.</param>
        /// <param name="expected">Expected signature and method semantics for the named language role.</param>
        /// <param name="role">Stable semantic role used to identify the expected game method.</param>
        /// <param name="name">Exact native backing-field identifier required by the language getter.</param>
        /// <returns>Runtime FieldInfo for the string field actually returned by the original native getter.</returns>
        /// <exception cref="System.IO.InvalidDataException">The original getter does not read the required initialized string field.</exception>
        /// <exception cref="System.MissingFieldException">The verified native backing field cannot be resolved in the loaded assembly.</exception>
        private static FieldInfo ReadField(Assembly game, FontHookContract catalog, MethodEvidence expected, string role, string name)
        {
            var getter = Role(catalog, expected, role);
            catalog.Bind(getter);
            var body = getter.Body.Instructions.Where(i => i.OpCode != OpCodes.Nop).ToArray();
            if (body.Length != 3 || body[0].OpCode != OpCodes.Call || !(body[0].Operand is MethodReference initializer) ||
                initializer.Name != InitializeLanguageName || initializer.HasThis || initializer.Parameters.Count != 0 ||
                initializer.ReturnType.FullName != "System.Void" || initializer.DeclaringType.FullName != getter.DeclaringType.FullName ||
                body[1].OpCode != OpCodes.Ldsfld || !(body[1].Operand is FieldReference field) || field.Name != name ||
                field.FieldType.FullName != "System.String" || field.DeclaringType.FullName != getter.DeclaringType.FullName || body[2].OpCode != OpCodes.Ret)
                throw new InvalidDataException("LanguageGetterSemantics role=" + role + " expected initializer and static String " + name +
                    "; observed method=" + getter.FullName + " token=" + getter.MetadataToken + " body=" + string.Join(" | ", body.Select(i => i.ToString())));
            return game.ManifestModule.ResolveField(field.MetadataToken.ToInt32()) ??
                throw new MissingFieldException("Language field " + name + " token=" + field.MetadataToken + " was absent in " + game.FullName);
        }

        // Observe stores by field and value source, independent of metadata table order.
        /// <summary>Verifies that a language write stores the actual name and code in the proper order and evaluates the right value source.</summary>
        /// <param name="catalog">Verified type and method index for the same host assembly.</param>
        /// <param name="expected">Expected signature and method semantics for the named language role.</param>
        /// <param name="role">Stable semantic role used to identify the expected game method.</param>
        /// <param name="derivesCode">Whether this writer derives the language code from its name argument.</param>
        /// <returns>Live method whose language-name and code writes passed the contract.</returns>
        /// <exception cref="System.IO.InvalidDataException">The paired method does not perform the required language-name and code writes.</exception>
        private static MethodInfo BindWriter(FontHookContract catalog, MethodEvidence expected, string role, bool derivesCode)
        {
            var writer = Role(catalog, expected, role);
            var body = writer.Body.Instructions.Where(i => i.OpCode != OpCodes.Nop).ToArray();
            int Store(string name)
            {
                var indices = Enumerable.Range(0, body.Length).Where(i => body[i].OpCode == OpCodes.Stsfld &&
                    body[i].Operand is FieldReference f && f.Name == name && f.DeclaringType.FullName == writer.DeclaringType.FullName &&
                    f.FieldType.FullName == "System.String").ToArray();
                return indices.Length == 1 ? indices[0] : -1;
            }
            int nameStore = Store(NameFieldName), codeStore = Store(CodeFieldName);
            bool valid = nameStore > 0 && body[nameStore - 1].OpCode == OpCodes.Ldarg_0 && codeStore > nameStore;
            if (valid && derivesCode)
                valid = codeStore >= 2 && body[codeStore - 2].OpCode == OpCodes.Ldsfld &&
                    body[codeStore - 2].Operand is FieldReference name && name.FullName == ((FieldReference)body[nameStore].Operand).FullName &&
                    body[codeStore - 1].OpCode == OpCodes.Call && body[codeStore - 1].Operand is MethodReference lookup &&
                    !lookup.HasThis && lookup.Name == CodeFromName && lookup.DeclaringType.FullName == writer.DeclaringType.FullName &&
                    lookup.ReturnType.FullName == "System.String" && Arguments(lookup, "System.String");
            else if (valid) valid = body[codeStore - 1].OpCode == OpCodes.Ldarg_1;
            if (!valid) throw new InvalidDataException("LanguageWriterSemantics role=" + role + " method=" + writer.FullName +
                " token=" + writer.MetadataToken + " expected=name-from-argument-0,code-from-" + (derivesCode ? "name-lookup" : "argument-1") +
                "; observed=" + string.Join(" | ", body.Select(i => i.ToString())));
            return catalog.Bind(writer);
        }
        /// <summary>Pairs the current loaded game image with the method-level language contract and returns its verified fields and writers.</summary>
        /// <param name="game">Currently loaded game assembly supplying the methods and language state.</param>
        /// <returns>Binding of the verified host's two language fields and their writers.</returns>
        /// <remarks>The contract uses the current loaded and disk image pair. Role signatures and original language writes establish eligibility independently of a game build number.</remarks>
        /// <exception cref="System.IO.InvalidDataException">The current image or one of the required language getter/writer contracts fails verification.</exception>
        internal static I2FontContract BindLanguage(Assembly game)
        {
            using (var catalog = new FontHookContract(game))
                return BindObservedLanguage(game, catalog, CompatibilityBaseline.Embedded());
        }
        // Reuse the coordinator's live-image catalog across role binding and patch planning.
        /// <summary>Uses the existing verified catalog for both language fields and their native writers.</summary>
        /// <param name="game">Currently loaded game assembly supplying the methods and language state.</param>
        /// <param name="catalog">Verified type and method index for the same host assembly.</param>
        /// <param name="baseline">Method-level evidence to match against the current game image.</param>
        /// <returns>Binding of the verified host's two language fields and their writers.</returns>
        /// <exception cref="System.IO.InvalidDataException">The current image or one of the required language getter/writer contracts fails verification.</exception>
        internal static I2FontContract BindObservedLanguage(Assembly game, FontHookContract catalog, CompatibilityBaseline baseline)
        {
            var roles = baseline.Roles;
            return new I2FontContract
            {
                LanguageName = ReadField(game, catalog, roles["languageName"], "languageName", NameFieldName),
                LanguageCode = ReadField(game, catalog, roles["languageCode"], "languageCode", CodeFieldName),
                LanguageWriters = new[] { BindWriter(catalog, roles["languageWriter0"], "languageWriter0", false), BindWriter(catalog, roles["languageWriter1"], "languageWriter1", true) }
            };
        }

        /// <summary>Compares the sequence of metadata parameter types against a required helper signature.</summary>
        /// <param name="method">Method whose implementation or installed callbacks are being inspected.</param>
        /// <param name="names">Expected parameter type names in declaration order.</param>
        /// <returns>True when parameter types match the expected names in the same order.</returns>
        private static bool Arguments(MethodReference method, params string[] names) => method.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(names);
    }
}
