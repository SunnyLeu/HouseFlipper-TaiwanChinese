// SYNTHETIC TEST ONLY. Managed inputs for the real IMGUI snapshot and private-style cache.
namespace UnityEngine
{
    /// <summary>Layout flags observed by the adapter; these doubles do not render pixels.</summary>
    public enum ImagePosition { ImageLeft }
    /// <summary>Initial text alignment.</summary>
    public enum TextAnchor { UpperLeft }
    /// <summary>Initial clipping behavior.</summary>
    public enum TextClipping { Clip }
    /// <summary>Mutable per-style margin and padding coordinates.</summary>
    public sealed class RectOffset { public int left, right, top, bottom; }
    /// <summary>Per-style appearance values owned by the synthetic GUIStyle instance.</summary>
    public sealed class GUIStyleState { public Texture2D? background; public Color textColor; }
    /// <summary>Model the fields and internal accessors consumed by the linked production
    /// snapshot. Copy construction allocates independent offsets and child states.</summary>
    public sealed class GUIStyle
    {
        /// <summary>Nonzero stand-in for the handle whose identity the production adapter reads.</summary>
        private readonly IntPtr m_Ptr = new(1);
        /// <summary>Create a distinct style without aliasing the source's mutable states.</summary>
        public GUIStyle() { }
        /// <summary>Unity's native copy is simulated; the product applies its own snapshot immediately afterwards.</summary>
        public GUIStyle(GUIStyle source) { name = source.name; }
        /// <summary>Underlying style identity used by draw and measure operations.</summary>
        public string name = "";
        /// <summary>Borrowed or module-owned dynamic font and original styling.</summary>
        public Font? font;
        public FontStyle fontStyle;
        public int fontSize;
        public ImagePosition imagePosition;
        public TextAnchor alignment;
        public TextClipping clipping;
        public bool wordWrap, richText, stretchWidth, stretchHeight;
        public Vector2 contentOffset, clipOffset;
        internal Vector2 Internal_clipOffset { get; set; }
        public float fixedWidth, fixedHeight, lineHeight;
        public readonly RectOffset border = new(), margin = new(), padding = new(), overflow = new();
        public readonly GUIStyleState normal = new(), hover = new(), active = new(), focused = new(),
            onNormal = new(), onHover = new(), onActive = new(), onFocused = new();
    }
}
namespace HarmonyLib
{
    /// <summary>Type-only substitute for the isolated build of the IMGUI IL producer; no patch is installed.</summary>
    internal sealed class CodeInstruction
    {
        /// <summary>Accept the opcode and optional operand required by the linked iterator.</summary>
        internal CodeInstruction(System.Reflection.Emit.OpCode opcode, object? operand = null) { }
    }
    /// <summary>Provide the managed method identity used by the transpiler at compile time.</summary>
    internal static class AccessTools
    {
        /// <summary>Resolve the synthetic callback if the iterator is inspected.</summary>
        internal static System.Reflection.MethodInfo? Method(Type owner, string name) =>
            owner.GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
    }
}
