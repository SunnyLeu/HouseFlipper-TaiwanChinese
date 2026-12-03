using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HF1TW.Core;
using HF1TW.Compatibility;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace HF1TW.Plugin
{
    // Shared pre-clone and post-clone decisions. Namespace spelling is never trust.
    /// <summary>Classifies native template behaviors before their clones are activated in the workshop.</summary>
    internal enum NativeTemplateDisposition
    {
        /// <summary>Reviewed native behavior that may remain on a safely isolated clone.</summary>
        NativeControl,
        /// <summary>Localization component that must be removed before the cloned control is published.</summary>
        RemoveLocalizer,
        /// <summary>Reviewed passive visual component without active gameplay behavior.</summary>
        PassiveGraphic,
        /// <summary>Verified standard engine UI component used by the owned page.</summary>
        EngineUi
    }
    /// <summary>Determines which native components may be cloned, removed or accepted as passive UI without rewriting gameplay callbacks.</summary>
    internal static class NativeTemplatePolicy
    {
        /// <summary>Reviewed component identities and per-type behavior digests for cloning native controls.</summary>
        private static readonly Dictionary<string, string> Reviewed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "MenuButtonPainter", "8081df1960b5f10e26af5aca9bada6eda0a4cfbd7eb4539603b33c5f65e273fb" },
            { "SettingOptionPainter", "6507ce4a1dba1c61a70d34a52a3109b44f5c01d9475f646b440f74671fb829ec" },
            { "SelectionActionsHandler", "40a674cb284b52edc338f6f38109b69f98ec2bf187d50c1cc93ba2782fcea3c4" },
            { "MenuButton", "968a954f6d6b2859d9fac326c879b46f5a401c841bdb99d525ef47382b28ef85" },
            { "SettingsOption", "80fcd1516b245b0ddf3a12c5a8d55f6769d8f495b467162a5a6eaa0584244375" },
            { "SettingsToggleOption", "7c1d21fa0cc3700ad09931e1bc456a2401b88b91ba5ec6b44863566e486660c9" },
            { "SettingsDropdownOption", "e3bbd40607d1e0458de5311d9094cd19feef7bd0405a72903e621b5c2e1036ac" },
            { "HFUI.Button", "437e1bef280f1a3d3e3bbc8d8e12f53c7a85969c2488e37d1f1d10e882d6ca0a" },
            { "HFUI.Toggle", "6bd46cc3581eee0e3fbcac1bb32ce2ee6c88ea196f0e3268a41855accecfc5a7" },
            { "HFPadSupport.HFPadButton", "1142713e623c75800acf16bd4acb4cdb19de7e79e0777b6eb4c3d635f0331a34" },
            { "HFPadSupport.HFPadToggle", "f2b034f76bf928ac22701dcd4bca32f7e346f6cc1af90e8ed797250a1e52100c" },
            { "I2.Loc.Localize", "9b8613702772a7365f582bfe6acebafa726d224871a9b23823d75f86262e52f1" },
        };
        /// <summary>Identifies native settings components whose cloning contract has been explicitly reviewed.</summary>
        /// <param name="name">Full native component type name from the clone source.</param>
        /// <returns>True for the exact native component names covered by the clone contract.</returns>
        internal static bool ReviewedName(string name) => Reviewed.ContainsKey(name);
        /// <summary>Hashes the native component's behavior and structure used to justify its clone classification.</summary>
        /// <param name="type">Actual reflected or metadata component type whose assembly, name or behavior is being checked.</param>
        /// <returns>Canonical digest of the component's observed structure and method bodies.</returns>
        internal static string Shape(TypeDefinition type)
        {
            string value = type.FullName + "|" + type.BaseType?.FullName + "\n" +
                string.Join("\n", type.Fields.Select(f => f.FullName + "|" + f.Attributes).OrderBy(s => s, StringComparer.Ordinal)) + "\n" +
                string.Join("\n", type.Methods.Select(m => CanonicalAssembly.MethodHash(m)).OrderBy(s => s, StringComparer.Ordinal));
            return Fingerprint.Bytes(Encoding.UTF8.GetBytes(value));
        }
        /// <summary>Checks the declaring assembly scope of engine UI base types before accepting passive graphics.</summary>
        /// <param name="type">Actual reflected or metadata component type whose assembly, name or behavior is being checked.</param>
        /// <returns>True when the type has the native UI scope required by the passive-graphic check.</returns>
        private static bool UiScope(TypeReference type) => type.Scope.Name == "UnityEngine.UI" || type.Scope.Name == "UnityEngine.UI.dll";
        /// <summary>Identifies visual-only native graphics that can be validated independently of the game assembly name.</summary>
        /// <param name="type">Actual reflected or metadata component type whose assembly, name or behavior is being checked.</param>
        /// <returns>True for a verified visual component with no unapproved active behavior.</returns>
        internal static bool PassiveGraphic(TypeDefinition type)
        {
            // A field-free Graphic subclass with only no-ops, a base constructor and
            // VertexHelper.Clear cannot publish callbacks, assets or global writes.
            if (type.BaseType == null || !UiScope(type.BaseType) ||
                (type.BaseType.FullName != "UnityEngine.UI.Graphic" && type.BaseType.FullName != "UnityEngine.UI.MaskableGraphic") ||
                type.Fields.Count != 0 || type.Interfaces.Count != 0 || type.HasGenericParameters || type.IsAbstract ||
                type.CustomAttributes.Any(a => a.AttributeType.FullName == "UnityEngine.RequireComponent")) return false;
            foreach (var method in type.Methods)
            {
                if (!method.HasBody || method.IsStatic || method.ReturnType.FullName != "System.Void" || method.Body.ExceptionHandlers.Count != 0) return false;
                var il = method.Body.Instructions.Where(i => i.OpCode != OpCodes.Nop).ToArray();
                if (!method.IsConstructor && method.Parameters.Count == 0 && il.Length == 1 && il[0].OpCode == OpCodes.Ret) continue;
                if (method.IsConstructor && method.Parameters.Count == 0 && il.Length == 3 && il[0].OpCode == OpCodes.Ldarg_0 && il[2].OpCode == OpCodes.Ret &&
                    il[1].OpCode == OpCodes.Call && il[1].Operand is MethodReference ctor && ctor.Name == ".ctor" && ctor.DeclaringType.FullName == type.BaseType.FullName && UiScope(ctor.DeclaringType)) continue;
                if (!method.IsConstructor && method.Parameters.Count == 1 && method.Parameters[0].ParameterType.FullName == "UnityEngine.UI.VertexHelper" && il.Length == 3 &&
                    il[0].OpCode == OpCodes.Ldarg_1 && il[2].OpCode == OpCodes.Ret && il[1].OpCode == OpCodes.Callvirt && il[1].Operand is MethodReference clear &&
                    clear.Name == "Clear" && clear.Parameters.Count == 0 && clear.ReturnType.FullName == "System.Void" && clear.DeclaringType.FullName == "UnityEngine.UI.VertexHelper" && UiScope(clear.DeclaringType)) continue;
                return false;
            }
            return type.Methods.Count != 0;
        }
        /// <summary>Checks native component inheritance and behavior before permitting a copied template to become active.</summary>
        /// <param name="type">Actual reflected or metadata component type whose assembly, name or behavior is being checked.</param>
        /// <returns>The verified passive graphic, removable localizer or reviewed native control disposition.</returns>
        /// <exception cref="System.InvalidOperationException">The native behavior is unreviewed or its observed structure no longer matches the clone contract.</exception>
        internal static NativeTemplateDisposition Classify(TypeDefinition type)
        {
            if (PassiveGraphic(type)) return NativeTemplateDisposition.PassiveGraphic;
            if (Reviewed.TryGetValue(type.FullName, out string? expected) && expected != null)
            {
                string observed = Shape(type);
                if (observed != expected) throw Reject(type, "template.component.structure", expected, observed);
                return type.FullName == "I2.Loc.Localize" ? NativeTemplateDisposition.RemoveLocalizer : NativeTemplateDisposition.NativeControl;
            }
            throw Reject(type, "template.component.behavior", "reviewed native control or field-free passive Graphic", type.FullName);
        }
        /// <summary>Builds a concrete template rejection with observed native type and failing contract condition.</summary>
        /// <param name="type">Actual reflected or metadata component type whose assembly, name or behavior is being checked.</param>
        /// <param name="condition">Specific member, instruction or value that failed verification.</param>
        /// <param name="expected">Contract value used as the comparison baseline.</param>
        /// <param name="observed">Value or shape actually obtained from the current host or resource.</param>
        /// <returns>An exception identifying the native type, exact failed condition and observed value.</returns>
        private static Exception Reject(TypeDefinition type, string condition, string expected, string observed)
        {
            var error = new InvalidOperationException("WorkshopTemplateBehaviorUnreviewed:" + type.FullName);
            error.Data["condition"] = condition; error.Data["expected"] = expected; error.Data["observed"] = observed;
            error.Data["component.type"] = type.FullName; error.Data["component.token"] = type.MetadataToken.ToInt32(); error.Data["component.mvid"] = type.Module.Mvid;
            error.Data["outcome"] = "Reject this template before cloning; original objects and independent runtimes preserved";
            return error;
        }
    }
}
