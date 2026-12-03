using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace HF1TW.Compatibility
{
    /// <summary>Identifies the host query and the method-local behavior required for translation.</summary>
    /// <remarks>Signatures and reachable method bodies are resolved in the current image. A changed assembly digest alone cannot disqualify an otherwise compatible role.</remarks>
    public sealed class TranslationQueryContract
    {
        /// <summary>Current-image method definitions with each semantic role validated independently.</summary>
        public IReadOnlyDictionary<string, MethodDefinition> Methods { get; }
        /// <summary>Exact static source collection referenced by the inspected translation query.</summary>
        public FieldDefinition Sources { get; }
        /// <summary>Right-to-left flag read by the inspected host query.</summary>
        public FieldDefinition Rtl { get; }
        /// <summary>Publish current-image definitions only after every required query role has been resolved.</summary>
        /// <param name="methods">Current-image definitions keyed by their verified roles.</param>
        /// <param name="sources">Static I2 source-list field observed in the verified query.</param>
        /// <param name="rtl">Current host right-to-left state field read by that query.</param>
        private TranslationQueryContract(Dictionary<string, MethodDefinition> methods, FieldDefinition sources, FieldDefinition rtl)
        { Methods = methods; Sources = sources; Rtl = rtl; }
        /// <summary>Follow direct calls defined in the current host module without probing external assemblies.</summary>
        /// <param name="method">Verified caller whose direct same-module calls are candidates for a dependent role.</param>
        /// <returns>Distinct resolved callees in instruction order, excluding external assemblies.</returns>
        /// <exception cref="MissingMethodException">A referenced same-module method cannot be resolved.</exception>
        private static IEnumerable<MethodDefinition> Calls(MethodDefinition method) => method.Body.Instructions
            .Where(i => (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt) && i.Operand is MethodReference)
            .Select(i => (MethodReference)i.Operand).Where(m => m.DeclaringType.Scope == method.Module).Select(m => m.Resolve() ?? throw new MissingMethodException("Unable to resolve " + m.FullName + " called by " + method.FullName)).Distinct();
        /// <summary>Inspect an image opened directly from disk and retain its source location on rejection.</summary>
        /// <param name="assembly">Current managed host image opened for metadata inspection.</param>
        /// <returns>Role-to-method bindings and the source/RTL fields of the verified query.</returns>
        /// <exception cref="InvalidOperationException">A required role is absent, ambiguous or has incompatible method semantics.</exception>
        public static TranslationQueryContract Inspect(AssemblyDefinition assembly) => Inspect(assembly, assembly.MainModule.FileName);

        /// <summary>Validate the current host roles and their reachable branches, including images read from memory.</summary>
        /// <param name="assembly">Metadata for the exact image being bound to the live host.</param>
        /// <param name="hostPath">Actual disk location for failure diagnostics when the metadata reader used an in-memory stream.</param>
        /// <returns>The complete validated role map and associated query fields.</returns>
        /// <exception cref="InvalidOperationException">A required method or reachable branch cannot be uniquely verified.</exception>
        /// <remarks>Contract failures retain the original exception and attach role, image, expected digest, observed candidate signatures and the digests that were evaluated.</remarks>
        public static TranslationQueryContract Inspect(AssemblyDefinition assembly, string? hostPath)
        {
            var baseline = CompatibilityBaseline.Embedded();
            var methods = new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);
            var all = CanonicalAssembly.Types(assembly.MainModule.Types).SelectMany(t => t.Methods).ToArray();

            // A primary role must first be unique by signature. A branch must be unique
            // by digest within its caller or declaring type. Record only hashes actually read.
            void Bind(string role, IEnumerable<MethodDefinition> candidates, string expected, string scope, bool branch)
            {
                var found = new List<MethodDefinition>();
                var hashes = new Dictionary<MethodDefinition, string>();
                var matching = new List<MethodDefinition>();
                bool enumerated = false;
                try
                {
                    foreach (var candidate in candidates) found.Add(candidate);
                    enumerated = true;
                    if (found.Count == 0) throw new InvalidOperationException(branch ? "TranslationBranchMissing" : "TranslationRoleMissing");
                    if (!branch && found.Count != 1) throw new InvalidOperationException("TranslationRoleAmbiguous");
                    foreach (var candidate in found)
                    {
                        if (branch && !candidate.HasBody) continue;
                        string digest = CanonicalAssembly.MethodHash(candidate);
                        hashes.Add(candidate, digest);
                        if (digest == expected) matching.Add(candidate);
                    }
                    if (matching.Count == 0) throw new InvalidOperationException(branch ? "TranslationBranchDigestMismatch" : "TranslationRoleDigestMismatch");
                    if (matching.Count != 1) throw new InvalidOperationException("TranslationBranchAmbiguous");
                    methods.Add(role, matching[0]);
                }
                catch (Exception error)
                {
                    // Preserve exceptions from Cecil resolution and canonicalization alongside
                    // the exact candidates known before the failure, including absent method bodies.
                    error.Data["HostPath"] = string.IsNullOrEmpty(hostPath) ? "<unknown: in-memory image>" : hostPath;
                    error.Data["HostModule"] = assembly.MainModule.Name;
                    error.Data["HostMvid"] = assembly.MainModule.Mvid;
                    error.Data["TranslationRole"] = role;
                    error.Data["CandidateScope"] = scope;
                    error.Data["ExpectedSha256"] = expected;
                    error.Data["ObservedCandidateCount"] = found.Count;
                    error.Data["EnumerationComplete"] = enumerated;
                    error.Data["ObservedDigestMatches"] = matching.Count;
                    for (int i = 0; i < found.Count; i++)
                    {
                        var candidate = found[i];
                        string identity = candidate.FullName + " token=" + candidate.MetadataToken;
                        if (hashes.TryGetValue(candidate, out var actual)) identity += " sha256=" + actual;
                        else identity += candidate.HasBody ? " digest not evaluated" : " no method body";
                        error.Data["Candidate[" + i + "]"] = identity;
                    }
                    throw;
                }
            }

            foreach (string role in new[] { "query", "sourceQuery", "languageName", "languageCode" }.Concat(baseline.Roles.Keys.Where(k => k.StartsWith("languageWriter", StringComparison.Ordinal))))
            {
                var evidence = baseline.Roles[role];
                var candidates = role == "query" ? CompatibilityScanner.Candidates(all) : all.Where(m => m.FullName == evidence.FullName);
                Bind(role, candidates, evidence.CanonicalSha256, role == "query" ? CompatibilityScanner.QuerySignature : evidence.FullName, false);
            }

            // Branch digests describe methods reached from the bound caller, except for
            // the specialization getter which is selected from the platform-declaring type.
            void BindCalled(string role, string caller, string expected) =>
                Bind(role, Calls(methods[caller]), expected, "calls of " + methods[caller].FullName, true);

            BindCalled("parameters", "query", "d7c0f348ba7afedabc19022693fdc0f973ed368e247b7c37cdb45966af0ec43b");
            BindCalled("parameterBody", "parameters", "bfee28bd6af52585707b65a91d4db1a84791f865d599cab364168b966ece914b");
            BindCalled("termGet", "sourceQuery", "82ccae6cd43b58796d03c5e9a9cda31cb6df746e9ef90b783f67a9e3b6fe9a84");
            BindCalled("platform", "termGet", "c313b08cf7a9292fc01a8499efd77aac29ebf0e8f8d2a5fbae526bf33e73de1b");
            BindCalled("specializationBase", "platform", "2360ec81a72c8be33788f6d9286caa6efeae3e9f0c32ca6e1697ef076ad60523");
            var platformType = methods["platform"].DeclaringType;
            Bind("specialization", platformType.Methods, "9840fe6a4b5572c9cbd5a5738a65954693a6c38c75bcdc78c80d7646de7601f8", "methods of " + platformType.FullName, true);
            BindCalled("specializationFallback", "platform", "497f6aa2bc106b1439e381a6890a42ceb8c8d01636859d73b4e61716455c3c94");
            BindCalled("languageIndex", "sourceQuery", "169dae7202eab148845d6e28c7212bdbb590d08f2f830e579c52cbd640a0468e");
            BindCalled("termLookup", "sourceQuery", "bbc73cb756c67b007c11e350ec34ac5cb09befd28aeb8765a41554054d36f0b6");
            var fields = methods["query"].Body.Instructions.Where(i => i.OpCode == OpCodes.Ldsfld).Select(i => ((FieldReference)i.Operand).Resolve()).Distinct().ToArray();
            var sources = fields.Single(f => f.FieldType.FullName == "System.Collections.Generic.List`1<I2.Loc.LanguageSourceData>");
            var rtl = fields.Single(f => f.FieldType.FullName == "System.Boolean");
            return new TranslationQueryContract(methods, sources, rtl);
        }
    }
}
