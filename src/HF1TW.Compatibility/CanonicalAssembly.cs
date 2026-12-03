using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using HF1TW.Core;

namespace HF1TW.Compatibility
{
    /// <summary>Serialize method semantics without unstable token numbers or physical instruction offsets.</summary>
    public static class CanonicalAssembly
    {
        /// <summary>Enumerate each supplied type and its nested definitions recursively.</summary>
        /// <param name="types">Top-level or nested definitions at which traversal begins.</param>
        /// <returns>Each supplied definition followed recursively by its nested types.</returns>
        public static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> types) => types.SelectMany(t => new[] { t }.Concat(Types(t.NestedTypes)));
        /// <summary>Identify a member by full signature and declaring assembly or module scope.</summary>
        /// <param name="r">Method, field or type reference appearing in the current contract.</param>
        /// <returns>Full member signature with its declaring scope.</returns>
        private static string Ref(MemberReference r) => r.FullName + "@" + (r is TypeReference t ? t.Scope : r.DeclaringType?.Scope);
        /// <summary>Hash raw attribute payloads after ordering by constructor identity.</summary>
        /// <param name="w">Destination for the deterministic method-hash input.</param>
        /// <param name="p">Metadata owner whose custom attributes are serialized in order.</param>
        private static void Attributes(BinaryWriter w, ICustomAttributeProvider p)
        {
            w.Write(p.CustomAttributes.Count);
            foreach (var a in p.CustomAttributes.OrderBy(a => Ref(a.Constructor), StringComparer.Ordinal)) { w.Write(Ref(a.Constructor)); w.Write(Fingerprint.Bytes(a.GetBlob())); }
        }
        /// <summary>Record each declaration's security action and exact payload digest.</summary>
        /// <param name="w">Destination for deterministic metadata serialization.</param>
        /// <param name="p">Owner of declarative security attributes and actions.</param>
        private static void Security(BinaryWriter w, ISecurityDeclarationProvider p)
        {
            w.Write(p.SecurityDeclarations.Count);
            foreach (var d in p.SecurityDeclarations) { w.Write((int)d.Action); w.Write(Fingerprint.Bytes(d.GetBlob())); }
        }
        /// <summary>Distinguish null from each typed invariant-culture operand or default value.</summary>
        /// <param name="value">Metadata constant or operand value to encode, including null.</param>
        /// <returns>Type-qualified invariant text or the explicit null marker.</returns>
        private static string Value(object? value) => value == null ? "null" : value.GetType().FullName + ":" + Convert.ToString(value, CultureInfo.InvariantCulture);
        /// <summary>Serialize known marshaling metadata by named property and fail on unsupported shapes.</summary>
        /// <param name="w">Binary writer receiving the marshaling descriptor.</param>
        /// <param name="info">Optional return-value or parameter marshaling metadata.</param>
        /// <exception cref="NotSupportedException">A marshaling property cannot be read without arguments or has an unsupported representation.</exception>
        private static void Marshal(BinaryWriter w, MarshalInfo? info)
        {
            w.Write(info != null); if (info == null) return;
            w.Write(info.GetType().FullName);
            foreach (var p in info.GetType().GetProperties().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                if (!p.CanRead || p.GetIndexParameters().Length != 0)
                    throw new NotSupportedException("Cannot inspect marshaling metadata property: type=" + info.GetType().FullName +
                        " property=" + p.Name + " canRead=" + p.CanRead + " indexParameters=" + p.GetIndexParameters().Length);
                var value = p.GetValue(info, null); w.Write(p.Name);
                if (value is TypeReference t) w.Write(Ref(t));
                else if (value == null || value is string || value is Guid || value.GetType().IsPrimitive || value.GetType().IsEnum) w.Write(Value(value));
                else throw new NotSupportedException("Unsupported marshaling metadata value: type=" + info.GetType().FullName +
                    " property=" + p.Name + " valueType=" + value.GetType().FullName + " value=" + value);
            }
        }
        /// <summary>Include generic parameter attributes and referenced type constraints in signature order.</summary>
        /// <param name="w">Writer receiving the generic-parameter shape.</param>
        /// <param name="p">Definition supplying names, attributes and generic constraints.</param>
        private static void Generic(BinaryWriter w, IGenericParameterProvider p)
        {
            w.Write(p.GenericParameters.Count);
            foreach (var g in p.GenericParameters) { w.Write(g.Name); w.Write((int)g.Attributes); Attributes(w, g); w.Write(g.Constraints.Count); foreach (var c in g.Constraints) w.Write(Ref(c)); }
        }
        /// <summary>Include parameter type, modifiers, default value, attributes and marshaling behavior.</summary>
        /// <param name="w">Writer receiving the complete parameter shape.</param>
        /// <param name="p">Parameter whose type, flags, constants and associated metadata affect compatibility.</param>
        private static void Parameter(BinaryWriter w, ParameterDefinition p)
        {
            w.Write(p.Name ?? ""); w.Write(Ref(p.ParameterType)); w.Write((int)p.Attributes); w.Write(Value(p.Constant)); Attributes(w, p);
            Marshal(w, p.MarshalInfo);
        }
        /// <summary>Return the digest for one method and its complete executable metadata.</summary>
        /// <param name="m">Method definition in the inspected host image.</param>
        /// <returns>Lowercase SHA-256 over the canonical signature, metadata and method body.</returns>
        public static string MethodHash(MethodDefinition m) => Digest(w => Method(w, m));
        /// <summary>Write calling convention, signature, body, exception regions and semantic operands in order.</summary>
        /// <param name="w">Destination for the canonical method representation.</param>
        /// <param name="m">Current module's method, including its instructions and exception regions.</param>
        /// <remarks>Branch destinations use instruction indices. Metadata references use scoped signatures to avoid depending on a previous image's token numbering.</remarks>
        private static void Method(BinaryWriter w, MethodDefinition m)
        {
            w.Write(Ref(m)); w.Write((int)m.Attributes); w.Write((int)m.ImplAttributes); w.Write((int)m.CallingConvention);
            w.Write(m.HasThis); w.Write(m.ExplicitThis); w.Write(Ref(m.ReturnType)); Attributes(w, m); Security(w, m); Generic(w, m);
            w.Write((int)m.MethodReturnType.Attributes); w.Write(Value(m.MethodReturnType.Constant)); Attributes(w, m.MethodReturnType);
            Marshal(w, m.MethodReturnType.MarshalInfo);
            w.Write(m.Parameters.Count); foreach (var p in m.Parameters) Parameter(w, p);
            w.Write(m.Overrides.Count); foreach (var o in m.Overrides) w.Write(Ref(o));
            w.Write(m.HasPInvokeInfo); if (m.HasPInvokeInfo) { w.Write(m.PInvokeInfo.EntryPoint); w.Write(m.PInvokeInfo.Module.Name); w.Write((int)m.PInvokeInfo.Attributes); }
            w.Write(m.HasBody); if (!m.HasBody) return;
            w.Write(m.Body.InitLocals); w.Write(m.Body.MaxStackSize);
            w.Write(m.Body.Variables.Count); foreach (var v in m.Body.Variables) w.Write(Ref(v.VariableType));
            // Encode branch destinations by instruction index so token or offset reassignment alone is immaterial.
            var index = m.Body.Instructions.Select((item, i) => new { item, i }).ToDictionary(x => x.item, x => x.i);
            Func<Instruction?, int> label = i => i == null ? -1 : index[i];
            w.Write(m.Body.Instructions.Count);
            foreach (var i in m.Body.Instructions)
            {
                w.Write(i.OpCode.Name);
                switch (i.Operand)
                {
                    case null: w.Write("none"); break;
                    case Instruction target: w.Write("branch"); w.Write(label(target)); break;
                    case Instruction[] targets: w.Write("switch"); w.Write(targets.Length); foreach (var t in targets) w.Write(label(t)); break;
                    case ParameterDefinition p: w.Write("param"); w.Write(p.Index); break;
                    case VariableDefinition v: w.Write("local"); w.Write(v.Index); break;
                    case MemberReference r: w.Write("member"); w.Write(Ref(r)); break;
                    case CallSite site: w.Write("callsite"); w.Write(site.FullName); w.Write((int)site.CallingConvention); w.Write(site.HasThis); w.Write(site.ExplicitThis); break;
                    default: w.Write(Value(i.Operand)); break;
                }
            }
            w.Write(m.Body.ExceptionHandlers.Count);
            foreach (var e in m.Body.ExceptionHandlers) { w.Write((int)e.HandlerType); w.Write(e.CatchType == null ? "" : Ref(e.CatchType)); w.Write(label(e.TryStart)); w.Write(label(e.TryEnd)); w.Write(label(e.HandlerStart)); w.Write(label(e.HandlerEnd)); w.Write(label(e.FilterStart)); }
        }

        /// <summary>Stream canonical bytes into SHA-256, finalize once and return lower-case hexadecimal.</summary>
        /// <param name="action">Writes the exact canonical representation to a fresh in-memory binary stream.</param>
        /// <returns>The lowercase SHA-256 of the resulting byte sequence.</returns>
        private static string Digest(Action<BinaryWriter> action)
        {
            using (var sha = SHA256.Create())
            using (var stream = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                action(writer); writer.Flush(); stream.FlushFinalBlock(); return BitConverter.ToString(sha.Hash!).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
