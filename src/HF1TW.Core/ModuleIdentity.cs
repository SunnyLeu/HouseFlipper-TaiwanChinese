namespace HF1TW.Core
{
    /// <summary>Product identity shared by the loader, assembly metadata and installer.</summary>
    public static class ModuleIdentity
    {
        /// <summary>Stable plugin identifier used for configuration and hook ownership.</summary>
        public const string Id = "tw.sunny.hf1.taiwanchinese";

        /// <summary>Invariant product name for loader and assembly metadata.</summary>
        public const string Name = "House Flipper Taiwan Chinese";

        /// <summary>Semantic product version consumed by MSBuild and the player bundle.</summary>
        public const string Version = "1.0.0";
    }
}
