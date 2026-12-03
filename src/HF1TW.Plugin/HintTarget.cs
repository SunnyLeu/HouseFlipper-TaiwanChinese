using UnityEngine;

namespace HF1TW.Plugin
{
    /// <summary>Identifies native hint-rendering ownership without inspecting the text displayed on the target.</summary>
    internal static class HintTarget
    {
        /// <summary>Returns the live recognized hint owner in the target's parent chain, or null when absent.</summary>
        /// <param name="component">Live text component whose parent hierarchy may identify a hint view.</param>
        /// <returns>Recognized hint owner on the current hierarchy, or null if none is found.</returns>
        internal static Component? Find(Component? component)
        {
            if (component == null) return null;
            foreach (var value in component.GetComponentsInParent<Component>(true))
            {
                // Unity can return missing scripts and destroyed native objects.
                if (value == null) continue;
                string? name = value.GetType().FullName;
                // Take() instantiates or borrows an element before KeyTooltip reparents it.
                // The element also identifies its label while it belongs to a pool or template.
                if (name == "HFPadSupport.Hints.TooltipElement" || name == "HFPadSupport.Hints.KeyTipInfoLine" ||
                    name == "HFPadSupport.Hints.KeyTooltip" || name == "HFPadSupport.Hints.ToolTipLine") return value;
            }
            return null;
        }
    }
}
