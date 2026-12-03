using HF1TW.Core;

namespace HF1TW.Plugin
{
    /// <summary>Identifies this module's component font hooks during ownership checks.</summary>
    internal static class I2FontPolicy
    {
        /// <summary>Stable Harmony owner used only by the verified native component font transaction.</summary>
        internal const string Owner = ModuleIdentity.Id + ".fonts";
    }
}
