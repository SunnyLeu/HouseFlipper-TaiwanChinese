using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HF1TW.Compatibility;
using HF1TW.Core;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace HF1TW.Plugin
{
    /// <summary>Binds current Cecil metadata and the loaded CLR module, enforcing signature, implementation and image identity.</summary>
    internal sealed class FontHookContract : IDisposable
    {
        /// <summary>Actual loaded CLR assembly whose methods can be bound.</summary>
        private readonly Assembly assembly;
        /// <summary>Disposable Cecil reader over the exact observed image held by this catalog.</summary>
        private readonly AssemblyDefinition metadata;
        /// <summary>Immutable-by-contract bytes supplied by the current startup observation.</summary>
        private readonly byte[] image;
        /// <summary>Computed at most once for diagnostic identification of this byte image.</summary>
        private string? imageSha;
        // Pair method tokens with the live module's own image, including on a different host build.
        /// <summary>Pairs a live assembly with read-only metadata of its current image. A mismatched loaded module cannot authorize token binding.</summary>
        /// <param name="assembly">Loaded assembly whose matching on-disk image supplies the metadata.</param>
        /// <remarks>The catalog owns its Cecil reader until disposal. Tokens are resolved only in the paired live module.</remarks>
        /// <exception cref="IOException">The current assembly image cannot be read.</exception>
        /// <exception cref="InvalidDataException">The on-disk and loaded module identities differ.</exception>
        internal FontHookContract(Assembly assembly) : this(assembly, File.ReadAllBytes(assembly.Location), assembly.ManifestModule.ModuleVersionId.ToString()) { }
        /// <summary>Pairs a live assembly with read-only metadata of its current image. A mismatched loaded module cannot authorize token binding.</summary>
        /// <param name="assembly">Loaded assembly whose matching on-disk image supplies the metadata.</param>
        /// <param name="observedImage">Bytes already observed for the paired on-disk assembly.</param>
        /// <param name="expectedMvid">Module version identifier observed for the corresponding loaded module.</param>
        /// <remarks>The observed bytes must remain unmodified for the catalog lifetime. This overload reuses them without reopening the file.</remarks>
        /// <exception cref="ArgumentNullException">The image argument is null.</exception>
        /// <exception cref="InvalidDataException">The live or metadata module identifier differs from the expected observation.</exception>
        internal FontHookContract(Assembly assembly, byte[] observedImage, string expectedMvid)
        {
            this.assembly = assembly;
            if (assembly.ManifestModule.ModuleVersionId.ToString() != expectedMvid) throw Reject("FontAssemblyIdentity", "runtime.mvid", expectedMvid, assembly.ManifestModule.ModuleVersionId);
            image = observedImage ?? throw new ArgumentNullException(nameof(observedImage));
            metadata = AssemblyDefinition.ReadAssembly(new MemoryStream(image, false));
            if (metadata.MainModule.Mvid.ToString() != expectedMvid) { var error = Reject("FontMetadataIdentity", "metadata.mvid", expectedMvid, metadata.MainModule.Mvid); metadata.Dispose(); throw error; }
        }
        /// <summary>Metadata of the already-paired live module, borrowed only for this catalog's lifetime.</summary>
        internal ModuleDefinition Module => metadata.MainModule;

        /// <summary>Walks the current module's type tree, including nested declarations, without invoking game code.</summary>
        /// <param name="values">Top-level or nested Cecil type definitions from the observed module.</param>
        /// <returns>Each declaration in the supplied type trees, including nested types.</returns>
        private static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> values)
        { foreach (var type in values) { yield return type; foreach (var child in Types(type.NestedTypes)) yield return child; } }
        // Language roles are on a single declaring type; avoid walking the entire game for each lookup.
        /// <summary>Returns methods on the requested metadata type in this image without enumerating unrelated declarations.</summary>
        /// <param name="typeName">Full metadata name of the required declaring type.</param>
        /// <returns>Methods declared on that exact type, or an empty sequence if the type is absent.</returns>
        internal IEnumerable<MethodDefinition> DeclaredMethods(string typeName)
        {
            var type = metadata.MainModule.GetType(typeName);
            return type == null ? Enumerable.Empty<MethodDefinition>() : type.Methods;
        }
        /// <summary>Enumerates methods with bodies in this module and its nested types.</summary>
        internal IEnumerable<MethodDefinition> Methods => Types(metadata.MainModule.Types).SelectMany(t => t.Methods).Where(m => m.HasBody);
        /// <summary>Enumerates method-reference operands in the original body for structural candidate selection.</summary>
        /// <param name="method">The Cecil declaration whose original operand stream is enumerated.</param>
        /// <returns>Method-reference operands in instruction order, or an empty sequence for a bodyless method.</returns>
        internal static IEnumerable<MethodReference> Calls(MethodDefinition method) => method.HasBody ? method.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>() : Enumerable.Empty<MethodReference>();
        /// <summary>Selects methods that reference a supported text type's font setter.</summary>
        /// <param name="method">The candidate body to search for native font setter references.</param>
        /// <returns>True when at least one operand names a supported font setter; implementation verification remains a separate step.</returns>
        internal static bool NativeFontWriter(MethodDefinition method) => Calls(method).Any(c => (c.DeclaringType.FullName == "TMPro.TMP_Text" || c.DeclaringType.FullName == "UnityEngine.UI.Text" || c.DeclaringType.FullName == "UnityEngine.TextMesh") && c.Name.StartsWith("set_font", StringComparison.Ordinal));
        /// <summary>Finds I2 localization operations that call the reviewed target, TMP helper or font setter; constructors are excluded.</summary>
        /// <param name="method">The possible I2 localization operation, inspected without executing it.</param>
        /// <returns>True when this nonconstructor method reaches the verified I2 font path.</returns>
        internal static bool ObserveI2(MethodDefinition method) => !method.IsConstructor && method.DeclaringType.FullName.StartsWith("I2.Loc.", StringComparison.Ordinal) && Calls(method).Any(c => c.DeclaringType.FullName == "I2.Loc.ILocalizeTarget" || c.FullName == I2FontContract.HelperSignature || c.Name == "set_font" && (c.DeclaringType.FullName == "TMPro.TMP_Text" || c.DeclaringType.FullName == "UnityEngine.UI.Text" || c.DeclaringType.FullName == "UnityEngine.TextMesh"));
        /// <summary>Identifies the native BUI font path through its actual call relationships.</summary>
        /// <param name="method">The candidate declaration compared to the expected BUI manager signature.</param>
        /// <returns>True when the method calls the BUI font path selected by this contract.</returns>
        internal static bool ObserveBui(MethodDefinition method) => method.HasBody && method.DeclaringType.FullName == "Empyrean.HouseFlipper.BUI.BuiManager" && method.ReturnType.FullName == "System.Void" && method.Parameters.Count == 1 && method.Parameters[0].ParameterType.FullName == "TMPro.TMP_FontAsset";
        /// <summary>Resolves a metadata method in the paired live module and validates the reflected method before returning it.</summary>
        /// <param name="method">The Cecil declaration from this catalog whose metadata token will be resolved.</param>
        /// <returns>The matching live method after identity, signature and body verification.</returns>
        /// <remarks>Token resolution precedes signature and body verification. Rejections retain the original Cecil declaration in their diagnostic context.</remarks>
        /// <exception cref="InvalidDataException">The token does not identify a supported matching implementation.</exception>
        internal MethodInfo Bind(MethodDefinition method)
        {
            try
            {
                var bound = assembly.ManifestModule.ResolveMethod(method.MetadataToken.ToInt32()) as MethodInfo ?? throw Reject("FontMethodResolve", "resolved.kind", "MethodInfo", "null or constructor", method);
                Verify(bound); return bound;
            }
            catch (Exception error) { Describe(error, method); throw; }
        }
        /// <summary>Requires the runtime method to match the disk module, signature and original managed implementation.</summary>
        /// <param name="method">The live method whose metadata identity and implementation must agree.</param>
        /// <exception cref="InvalidDataException">The method is not a matching concrete managed method in the observed image.</exception>
        internal void Verify(MethodInfo method) => VerifyImplementation(method, false);
        /// <summary>Validates a text setter and permits the native internal-call implementation only for its reviewed target.</summary>
        /// <param name="method">The reflected display setter, which may be the supported TextMesh internal call.</param>
        /// <exception cref="InvalidDataException">Neither the managed implementation nor the specific native text setter satisfies the display contract.</exception>
        internal void VerifyTextDisplay(MethodInfo method) => VerifyImplementation(method, true);
        // Validate each available display setter independently. A foreign implementation or an
        // unsupported overload must not discard the other hooks already verified for this surface.
        /// <summary>Checks each supported setter separately, retaining precise failure context for incompatible display targets.</summary>
        /// <param name="type">Runtime type whose individual display setters are to be checked.</param>
        /// <param name="failure">Receives the individual failure while independent candidates continue.</param>
        /// <returns>Only setters that passed their individual checks; other failures go to the supplied reporter.</returns>
        /// <remarks>Enumeration performs the checks lazily while the catalog is open. A missing candidate or individual setter rejection is sent to the reporter. Exceptions from the reporter itself propagate.</remarks>
        internal IEnumerable<MethodInfo> VerifiedTextSetters(Type type, Action<Exception, string> failure)
        {
            var methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(m => m.Name == "set_text" || m.Name == "SetText" && m.GetParameters().Length > 0 && m.GetParameters()[0].ParameterType == typeof(string)).Distinct();
            bool found = false;
            foreach (var method in methods)
            {
                found = true;
                try { VerifyTextDisplay(method); }
                catch (Exception error) { error.Data["method"] = method.ToString(); failure(error, "MethodContract"); continue; }
                yield return method;
            }
            if (!found) failure(new MissingMethodException(type.FullName, "set_text or SetText(String, ...)"), "MethodContract");
        }

        /// <summary>Compares Original IL when available or permits the narrowly recognized native setter contract.</summary>
        /// <param name="method">Method whose implementation or installed callbacks are being inspected.</param>
        /// <param name="allowTextMeshInternalCall">Whether this setter is eligible for the verified native TextMesh internal-call form.</param>
        /// <remarks>Only the verified native TextMesh text setter can qualify as a bodyless internal call. Other admissible managed methods require original instruction bytes.</remarks>
        /// <exception cref="InvalidDataException">The module, method kind, signature or original implementation fails verification.</exception>
        private void VerifyImplementation(MethodInfo method, bool allowTextMeshInternalCall)
        {
            if (method.Module.Assembly != assembly) throw Reject("FontMethodKind", "runtime.assembly", assembly.FullName, method.Module.Assembly.FullName, runtime: method);
            if (method.IsGenericMethod || method.IsAbstract) throw Reject("FontMethodKind", "runtime.kind", "non-generic concrete method", "generic=" + method.IsGenericMethod + "; abstract=" + method.IsAbstract, runtime: method);
            var native = metadata.MainModule.LookupToken(method.MetadataToken) as MethodDefinition;
            if (native == null) throw Reject("FontMethodSignature", "metadata.token", "method definition", "not_found", runtime: method);
            string? difference = SignatureDifference(native, method);
            if (difference != null) throw Reject("FontMethodSignature", difference, native.FullName + "; static=" + native.IsStatic + "; body=" + native.HasBody, method + "; static=" + method.IsStatic, native, method);
            if (!native.HasBody)
            {
                // HarmonyX has a native wrapper backend. Only this observed Unity
                // setter may use it; no IL fingerprint exists for an InternalCall.
                bool supported = allowTextMeshInternalCall && native.IsInternalCall && !native.IsPInvokeImpl && native.RVA == 0 &&
                    (method.GetMethodImplementationFlags() & System.Reflection.MethodImplAttributes.InternalCall) != 0 &&
                    native.DeclaringType.FullName == "UnityEngine.TextMesh" && native.Name == "set_text" &&
                    !native.IsStatic && native.ReturnType.FullName == "System.Void" && native.Parameters.Count == 1 && native.Parameters[0].ParameterType.FullName == "System.String";
                if (!supported) throw Reject("FontMethodBodyUnsupported", "method.implementation", "verified managed IL or explicitly allowed TextMesh InternalCall", native.ImplAttributes, native, method);
                return;
            }
            try
            {
                var il = method.GetMethodBody()?.GetILAsByteArray();
                string expected = Fingerprint.Bytes(RawIl(native.RVA)), observed = il == null ? "unknown: runtime body unavailable" : Fingerprint.Bytes(il);
                if (expected != observed) throw Reject("FontMethodIl", "rawIl.sha256", expected, observed, native, method);
            }
            catch (Exception error) { Describe(error, native, method); throw; }
        }
        // Compare the actual type tree. CLR generic FullName includes assembly-qualified
        // arguments; Cecil FullName uses angle brackets. Neither rendering is a contract.
        /// <summary>Returns the first observable signature mismatch, including nested parameter types and by-reference attributes.</summary>
        /// <param name="native">Metadata declaration from the observed assembly image.</param>
        /// <param name="method">The reflected CLR signature being compared to the Cecil declaration.</param>
        /// <returns>The path of the first mismatching signature element, or null for a match.</returns>
        internal static string? SignatureDifference(MethodDefinition native, MethodInfo method)
        {
            if (native.IsStatic != method.IsStatic) return "method.isStatic";
            if (native.Name != method.Name) return "method.name";
            if (native.HasGenericParameters != method.IsGenericMethod) return "method.genericArity";
            string? difference = TypeDifference(native.DeclaringType, method.DeclaringType!, "declaringType") ?? TypeDifference(native.ReturnType, method.ReturnType, "returnType");
            if (difference != null) return difference;
            var parameters = method.GetParameters();
            if (native.Parameters.Count != parameters.Length) return "parameters.count";
            for (int i = 0; i < parameters.Length; ++i)
            {
                difference = TypeDifference(native.Parameters[i].ParameterType, parameters[i].ParameterType, "parameters[" + i + "].type");
                if (difference != null) return difference;
                if (native.Parameters[i].IsOut != parameters[i].IsOut || native.Parameters[i].IsIn != parameters[i].IsIn) return "parameters[" + i + "].attributes";
            }
            return null;
        }
        /// <summary>Recursively compares CLR and Cecil type structures without depending on incompatible string renderings.</summary>
        /// <param name="expected">Cecil type reference at the current signature path.</param>
        /// <param name="actual">CLR type occupying the same position in the live signature.</param>
        /// <param name="path">Member or type argument path used to locate the first structural difference.</param>
        /// <returns>The path of the first mismatching signature element, or null for a match.</returns>
        private static string? TypeDifference(TypeReference expected, Type actual, string path)
        {
            if (expected is GenericInstanceType generic)
            {
                if (!actual.IsGenericType || actual.IsGenericTypeDefinition) return path + ".genericInstance";
                string? difference = TypeDifference(generic.ElementType, actual.GetGenericTypeDefinition(), path + ".genericDefinition");
                if (difference != null) return difference;
                var arguments = actual.GetGenericArguments();
                if (generic.GenericArguments.Count != arguments.Length) return path + ".genericArguments.count";
                for (int i = 0; i < arguments.Length; ++i)
                { difference = TypeDifference(generic.GenericArguments[i], arguments[i], path + ".genericArguments[" + i + "]"); if (difference != null) return difference; }
                return null;
            }
            if (expected is GenericParameter parameter)
                return actual.IsGenericParameter && parameter.Position == actual.GenericParameterPosition && (parameter.Type == GenericParameterType.Method) == (actual.DeclaringMethod != null) ? null : path + ".genericParameter";
            if (expected is ArrayType array)
            {
                if (!actual.IsArray || array.Rank != actual.GetArrayRank() || array.IsVector != (actual == actual.GetElementType()!.MakeArrayType())) return path + ".arrayShape";
                return TypeDifference(array.ElementType, actual.GetElementType()!, path + ".elementType");
            }
            if (expected is ByReferenceType byRef) return actual.IsByRef ? TypeDifference(byRef.ElementType, actual.GetElementType()!, path + ".elementType") : path + ".byRef";
            if (expected is PointerType pointer) return actual.IsPointer ? TypeDifference(pointer.ElementType, actual.GetElementType()!, path + ".elementType") : path + ".pointer";
            if (expected is TypeSpecification || actual.HasElementType || actual.IsGenericParameter || actual.IsGenericType && !actual.IsGenericTypeDefinition) return path + ".typeKind";
            return expected.FullName == (actual.FullName ?? "").Replace('+', '/') ? null : path + ".name";
        }
        // Reuse the inspected image for both startup observations and any subsequent fault record.
        /// <summary>Lazy SHA-256 of this exact inspected assembly image, reused when describing subsequent method failures.</summary>
        internal string ObservedSha256 => imageSha ?? (imageSha = Fingerprint.Bytes(image));

        /// <summary>Creates a stage-specific rejection with expected and observed values and live/metadata identity when available.</summary>
        /// <param name="code">Machine-readable diagnostic or rejection code.</param>
        /// <param name="condition">Specific member, instruction or value that failed verification.</param>
        /// <param name="expected">Contract value used as the comparison baseline.</param>
        /// <param name="observed">Value or shape actually obtained from the current host or resource.</param>
        /// <param name="native">Metadata declaration from the observed assembly image.</param>
        /// <param name="runtime">Live reflected method from the assembly paired with the metadata.</param>
        /// <returns>An exception populated with the role, actual difference and available source identities.</returns>
        internal InvalidDataException Reject(string code, string condition, object? expected, object? observed, MethodDefinition? native = null, MethodInfo? runtime = null)
        {
            var error = new InvalidDataException(code);
            error.Data["condition"] = condition; error.Data["expected"] = expected ?? "unknown"; error.Data["observed"] = observed ?? "unknown";
            Describe(error, native, runtime); return error;
        }
        /// <summary>Attaches available image, token, method and source context to an existing exception without replacing it.</summary>
        /// <param name="error">Original exception whose context and cause must be retained.</param>
        /// <param name="native">Metadata declaration from the observed assembly image.</param>
        /// <param name="runtime">Live reflected method from the assembly paired with the metadata.</param>
        internal void Describe(Exception error, MethodDefinition? native = null, MethodInfo? runtime = null)
        {
            void Add(string key, object? value) { if (!error.Data.Contains(key)) error.Data[key] = value ?? "unknown"; }
            Add("feature", "MethodBinding"); Add("outcome", "Rejected; no hook authorized");
            Add("source.assembly", assembly.FullName); Add("source.path", assembly.Location);
            Add("source.runtimeMvid", assembly.ManifestModule.ModuleVersionId); Add("source.metadataMvid", metadata?.MainModule.Mvid.ToString() ?? "unknown: metadata not read");
            Add("source.sha256", image == null ? "unknown: image not read" : ObservedSha256);
            Add("method", native?.FullName ?? runtime?.ToString()); Add("method.token", native?.MetadataToken.ToInt32() ?? runtime?.MetadataToken);
            Add("runtime.signature", runtime?.ToString() ?? "unknown: method not resolved");
            Add("runtime.assembly", runtime?.Module.Assembly.FullName ?? "unknown: method not resolved");
            Add("runtime.mvid", runtime?.Module.ModuleVersionId.ToString() ?? "unknown: method not resolved");
        }
        /// <summary>Reads a bounded method body from the paired PE image and rejects invalid headers or offsets.</summary>
        /// <param name="rva">Relative virtual address of the method body in the observed PE image.</param>
        /// <returns>Original instruction bytes for the bounded method body in the paired image.</returns>
        /// <exception cref="InvalidDataException">The PE signature, method location, header form or declared body length fails validation.</exception>
        /// <exception cref="EndOfStreamException">The image ends while a required header field is being read.</exception>
        private byte[] RawIl(int rva)
        {
            using (var reader = new BinaryReader(new MemoryStream(image, false)))
            {
                reader.BaseStream.Position = 0x3c; int pe = reader.ReadInt32(); reader.BaseStream.Position = pe;
                if (reader.ReadUInt32() != 0x4550) throw new InvalidDataException("FontPE");
                reader.ReadUInt16(); int sections = reader.ReadUInt16(); reader.BaseStream.Position = pe + 20;
                int optional = reader.ReadUInt16(); int sectionTable = pe + 24 + optional, offset = -1;
                for (int i = 0; i < sections; i++)
                {
                    reader.BaseStream.Position = sectionTable + i * 40 + 8;
                    uint virtualSize = reader.ReadUInt32(), virtualAddress = reader.ReadUInt32(), rawSize = reader.ReadUInt32(), rawPointer = reader.ReadUInt32();
                    if ((uint)rva >= virtualAddress && (uint)rva - virtualAddress < Math.Max(virtualSize, rawSize)) { offset = checked((int)(rawPointer + (uint)rva - virtualAddress)); break; }
                }
                if (offset < 0) throw new InvalidDataException("FontMethodRva");
                reader.BaseStream.Position = offset; byte header = reader.ReadByte(); int size;
                if ((header & 3) == 2) size = header >> 2;
                else if ((header & 3) == 3)
                {
                    reader.BaseStream.Position = offset; int flags = reader.ReadUInt16(); reader.ReadUInt16(); size = reader.ReadInt32(); reader.BaseStream.Position = offset + (flags >> 12) * 4;
                }
                else throw new InvalidDataException("FontMethodHeader");
                if (size < 0 || size > 16 * 1024 * 1024) throw new InvalidDataException("FontMethodSize");
                var result = reader.ReadBytes(size); if (result.Length != size) throw new InvalidDataException("FontMethodTruncated"); return result;
            }
        }
        /// <summary>Closes the metadata reader owned by this image observation.</summary>
        public void Dispose() { metadata.Dispose(); }
    }
}
