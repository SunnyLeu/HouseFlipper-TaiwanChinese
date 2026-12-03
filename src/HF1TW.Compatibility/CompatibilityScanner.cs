using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Mono.Cecil;
using Newtonsoft.Json;
using HF1TW.Core;

namespace HF1TW.Compatibility
{
    /// <summary>Method-specific contract loaded from the embedded description of verified host roles.</summary>
    public sealed class MethodEvidence
    {
        /// <summary>Complete Cecil signature used to locate the role in the current game image.</summary>
        public string FullName = "";
        /// <summary>Qualified host type recorded for consumers that bind by declaring type.</summary>
        public string DeclaringType = "";
        /// <summary>Digest of the expected method body and relevant executable metadata.</summary>
        public string CanonicalSha256 = "";
    }
    /// <summary>Named method baselines needed by features using a verified host operation.</summary>
    public sealed class CompatibilityBaseline
    {
        /// <summary>Ordinal role names mapped to their expected method signatures and digests.</summary>
        public Dictionary<string, MethodEvidence> Roles = new Dictionary<string, MethodEvidence>(StringComparer.Ordinal);
        /// <summary>Read this build's embedded method contract or reject a missing or unparseable resource.</summary>
        /// <returns>The method roles and digests from the packaged compatibility resource.</returns>
        /// <exception cref="InvalidOperationException">The assembly does not contain its required baseline resource.</exception>
        /// <exception cref="FormatException">The embedded JSON deserializes to a null contract.</exception>
        public static CompatibilityBaseline Embedded()
        {
            using (var stream = typeof(CompatibilityBaseline).GetTypeInfo().Assembly.GetManifestResourceStream("HF1TW.Baseline") ?? throw new InvalidOperationException("Missing embedded method contract"))
            using (var reader = new StreamReader(stream)) return JsonConvert.DeserializeObject<CompatibilityBaseline>(reader.ReadToEnd()) ?? throw new FormatException("Invalid embedded method contract");
        }
    }
    /// <summary>Locate translation-query candidates structurally before validating their specific method semantics.</summary>
    public static class CompatibilityScanner
    {
        /// <summary>Parameter types in the order expected by the I2 TryGetTranslation overload.</summary>
        public const string QuerySignature = "System.String|System.String&|System.Boolean|System.Int32|System.Boolean|System.Boolean|UnityEngine.GameObject|System.String|System.Boolean";
        /// <summary>Return public static boolean methods with a body, an out string and the exact parameter profile.</summary>
        /// <param name="asm">Host image whose complete type hierarchy should be searched.</param>
        /// <returns>Methods with the public static query signature, a body, and an out string.</returns>
        public static MethodDefinition[] Candidates(AssemblyDefinition asm) =>
            Candidates(CanonicalAssembly.Types(asm.MainModule.Types).SelectMany(type => type.Methods));

        /// <summary>Filter a previously enumerated image using the same current signature and out-parameter requirements.</summary>
        /// <param name="methods">Method inventory already enumerated from the current module.</param>
        /// <returns>Every matching query candidate; callers must verify uniqueness and method semantics.</returns>
        internal static MethodDefinition[] Candidates(IEnumerable<MethodDefinition> methods) => methods.Where(m =>
            m.IsStatic && m.IsPublic && m.HasBody && m.ReturnType.FullName == "System.Boolean" &&
            string.Join("|", m.Parameters.Select(p => p.ParameterType.FullName)) == QuerySignature && m.Parameters[1].IsOut && !m.HasGenericParameters).ToArray();
    }
}
