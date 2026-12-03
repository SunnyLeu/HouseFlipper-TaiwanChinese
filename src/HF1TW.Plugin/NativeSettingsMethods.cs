using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HF1TW.Compatibility;
using Mono.Cecil;

namespace HF1TW.Plugin
{
    // Existing reviewed native operations, shared by the adapter and offline tests.
    /// <summary>Selects and verifies the native methods required by independently enabled settings control groups.</summary>
    internal static class NativeSettingsMethods
    {
        /// <summary>Names and canonical method digests for the native operations directly used by the workshop.</summary>
        private static readonly string[][] Rules = {
            new[] { "BaseMenuViewWithSidePanel", "Init", "b276f2dbf60404f44fd0aca8db53afdb9acf15c8be643623d1f5c627ab00af8e" },
            new[] { "SettingsView", "ReturnFocusToMenu", "58250b4f962b37e8ea1d83cf9c03f3b318d01cc22a1d2196d9f1e4c11ad6b066" },
            new[] { "ComboBomboItemButton", "Load", "608fd37849b70c8f5dc7d52c5b248a8731356a09222e426dcbf766bb211968f0" },
            new[] { "ComboBomboItemButton", "OnSubmit", "01ce09bf7b60443588a4362c0f81e91db0a7c871290ff82a2de9615018783093" },
            new[] { "ComboBomboItemButton", "OnPointerClick", "913299c3de27a3415501573448b940067d54d504d3e062f55336def65faa0dd2" },
            new[] { "SettingsToggleOption", "Setup", "df61b5fcdb1137a1a7905dc54d4794a54e87bb55ca7bb8b19413b42a05cba82e" },
            new[] { "SettingsToggleOption", "SetToggled", "3cd2078b27c47bbecc71bdf78e1195b444e3655b0407366a3a547950000719b6" },
            new[] { "SettingsDropdownOption", "Setup", "e1c50790c3d1fd883b98ef916db43cf12622c0aeb71be31c37d538ce8d5487e7" },
            new[] { "SettingsOption", "Lock", "735c8beba15c079421aaaf186757c2df8310f2d3020a3493a1adebeb784264e8" },
            new[] { "SettingsOption", "Unlock", "3fb7173f1323999c46c008be3c73c39b80bd49f5ba0dd6cddf1bc18c0a527903" },
            new[] { "ComboBombo", "add_HideEvent", "107e7099df9232f0662c54abb5fde8a58c53fcdcf5ea725ef4559d945103ee47" },
            new[] { "ComboBombo", "remove_HideEvent", "9fd5eef8df77d6a301823c212b8917df43c2c4b3299ebbc51b27771b5ffbe195" },
            new[] { "ComboBombo", "Prepare", "2441f6da56003d702432976bd78fc333132b61c0dc394a982b90f89667a685c9" },
            new[] { "ComboBombo", "ShowBelow", "4ec6e5904c01eda2e9b8a8ede0dfb1cb43ee63ee1c40ad713897ee5b368991cb" },
            new[] { "PopupManager", "ShowMainMenuPopup", "d810ecbcc3a711eab891d69fd87ee43d6354cfeadd53e3e61b4773ed188e95d9" }
        };
        /// <summary>Selects only methods declared by each requested control type. Callers verify
        /// the core page, dropdown and reset groups separately so one optional contract can fail alone.</summary>
        /// <param name="catalog">Verified metadata index for this game assembly.</param>
        /// <param name="include">Selects the native settings capability group whose methods are required.</param>
        /// <returns>Matching original method declarations for only the requested control group.</returns>
        internal static MethodDefinition[] SelectVerified(FontHookContract catalog, Func<string, bool>? include = null)
        {
            var result = new List<MethodDefinition>();
            foreach (var rule in Rules)
            {
                if (include != null && !include(rule[0])) continue;
                var candidates = catalog.DeclaredMethods(rule[0]).Where(m => m.HasBody && m.Name == rule[1]).ToArray();
                if (candidates.Length != 1) throw catalog.Reject("WorkshopNativeMethod", "candidate.count:" + rule[0] + "." + rule[1], 1, candidates.Length);
                var method = candidates[0]; string actual = CanonicalAssembly.MethodHash(method);
                if (actual != rule[2]) throw catalog.Reject("WorkshopNativeMethodChanged", "canonicalIl.sha256", rule[2], actual, method);
                result.Add(method);
            }
            return result.ToArray();
        }
        /// <summary>Resolves verified metadata selections against the loaded game image for one optional or required group.</summary>
        /// <param name="catalog">Verified metadata index for this game assembly.</param>
        /// <param name="include">Selects the native settings capability group whose methods are required.</param>
        /// <returns>Verified live method handles corresponding to the selected native controls.</returns>
        internal static MethodInfo[] Bind(FontHookContract catalog, Func<string, bool>? include = null) => SelectVerified(catalog, include).Select(catalog.Bind).ToArray();
    }
}
