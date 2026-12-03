using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace HF1TW.Plugin
{
    /// <summary>Resolves native GUIStyle draw and measurement inputs through a reversible private-style cache.</summary>
    internal sealed class ImguiFontAdapter : IDisposable
    {
        /// <summary>Value snapshot of one native RectOffset; no mutable native object is shared with the private copy.</summary>
        private readonly struct Edges : IEquatable<Edges>
        {
            /// <summary>The four native edge values used for equality and synchronization of one offset.</summary>
            private readonly int left, right, top, bottom;
            /// <summary>Captures the four independent native rect offsets for later comparison and private synchronization.</summary>
            /// <param name="value">Source rectangle offsets whose four edge distances are captured.</param>
            internal Edges(RectOffset value) { left = value.left; right = value.right; top = value.top; bottom = value.bottom; }
            /// <summary>Tests all four measured edges, including unequal horizontal or vertical insets.</summary>
            /// <param name="other">Snapshot to compare with this source observation.</param>
            /// <returns>True when all four rectangle offsets match.</returns>
            public bool Equals(Edges other) => left == other.left && right == other.right && top == other.top && bottom == other.bottom;
            /// <summary>Writes the measured values into the private style's own offset object.</summary>
            /// <param name="value">Private rectangle offsets that receive the captured distances.</param>
            internal void Apply(RectOffset value) { value.left = left; value.right = right; value.top = top; value.bottom = bottom; }
        }
        /// <summary>Captures a native GUIStyle state's borrowed background and foreground text color.</summary>
        private readonly struct State : IEquatable<State>
        {
            /// <summary>Borrowed native background texture whose identity must remain stable for reuse.</summary>
            private readonly Texture2D? background;
            /// <summary>Observed state-specific native text color.</summary>
            private readonly Color textColor;
            /// <summary>Snapshots the background texture and text color of one GUIStyle state.</summary>
            /// <param name="value">Source GUI style state whose background and text color are captured.</param>
            internal State(GUIStyleState value) { var image = value.background; background = image == null ? null : image; textColor = value.textColor; }
            /// <summary>Compares background identity and color to decide if a private state still matches its source.</summary>
            /// <param name="other">Snapshot to compare with this source observation.</param>
            /// <returns>True when both style states use the same background reference and text color.</returns>
            public bool Equals(State other) => ReferenceEquals(background, other.background) && textColor.Equals(other.textColor);
            /// <summary>Synchronizes the private state's background and color without altering the borrowed source.</summary>
            /// <param name="value">Private style state that receives the captured background and color.</param>
            internal void Apply(GUIStyleState value) { value.background = background; value.textColor = textColor; }
        }
        /// <summary>Captures the native identity, typography, layout, edge and interaction state used in IMGUI caching.</summary>
        private readonly struct Snapshot : IEquatable<Snapshot>
        {
            /// <summary>Native source style identity observed at capture time.</summary>
            private readonly IntPtr pointer;
            /// <summary>Preserves the native style's name in its private copy.</summary>
            private readonly string name;
            /// <summary>Original native font identity whose replacement is scoped to the private style.</summary>
            private readonly Font? sourceFont;
            /// <summary>Actual loaded legacy font applied to the private style.</summary>
            private readonly Font replacement;
            /// <summary>Source style weight and the effective weight supported by the real selected font.</summary>
            private readonly FontStyle fontStyle, appliedFontStyle;
            /// <summary>Native draw size to preserve when substituting a font.</summary>
            private readonly int fontSize;
            /// <summary>Source style's image/text presentation policy.</summary>
            private readonly ImagePosition imagePosition;
            /// <summary>Native text anchoring captured for private layout synchronization.</summary>
            private readonly TextAnchor alignment;
            /// <summary>Observed text clipping behavior used during native drawing.</summary>
            private readonly TextClipping clipping;
            /// <summary>Native wrapping, rich-text and stretch flags that influence layout and measurement.</summary>
            private readonly bool wordWrap, richText, stretchWidth, stretchHeight;
            /// <summary>Native content and clip offsets, including the reviewed internal clip alignment.</summary>
            private readonly Vector2 contentOffset, clipOffset, internalClipOffset;
            /// <summary>Native fixed dimensions and observed line height used to invalidate stale private layout.</summary>
            private readonly float fixedWidth, fixedHeight, lineHeight;
            /// <summary>Source rectangle measurements for border, margin, padding and overflow.</summary>
            private readonly Edges border, margin, padding, overflow;
            /// <summary>Snapshots for all native normal, hover, active, focused and selected variants.</summary>
            private readonly State normal, hover, active, focused, onNormal, onHover, onActive, onFocused;
            // Keep both bindings: metadata alone does not prove their native storage aliases.
#pragma warning disable CS0618
            /// <summary>Captures the native style and all borrowed layout and state values that affect the private copy.</summary>
            /// <param name="source">Native GUI style supplied to the drawing or measurement path.</param>
            /// <param name="fonts">Legacy font adapter that resolves the selected installed face for the snapshot.</param>
            internal Snapshot(GUIStyle source, LegacyFontAdapter fonts)
            {
                pointer = Pointer(source); name = source.name;
                var font = source.font; sourceFont = font == null ? null : font;
                fontStyle = source.fontStyle; var weight = LegacyFontAdapter.Weight(sourceFont, fontStyle);
                replacement = fonts.Font(weight);
                appliedFontStyle = weight == TaiwanFontWeight.Bold && (fontStyle == FontStyle.Normal || fontStyle == FontStyle.Italic)
                    ? fontStyle == FontStyle.Italic ? FontStyle.BoldAndItalic : FontStyle.Bold : fontStyle;
                fontSize = source.fontSize; imagePosition = source.imagePosition; alignment = source.alignment; clipping = source.clipping;
                wordWrap = source.wordWrap; richText = source.richText; stretchWidth = source.stretchWidth; stretchHeight = source.stretchHeight;
                contentOffset = source.contentOffset; clipOffset = source.clipOffset; internalClipOffset = readInternalClipOffset(source);
                fixedWidth = source.fixedWidth; fixedHeight = source.fixedHeight; lineHeight = source.lineHeight;
                border = new Edges(source.border); margin = new Edges(source.margin); padding = new Edges(source.padding); overflow = new Edges(source.overflow);
                normal = new State(source.normal); hover = new State(source.hover); active = new State(source.active); focused = new State(source.focused);
                onNormal = new State(source.onNormal); onHover = new State(source.onHover); onActive = new State(source.onActive); onFocused = new State(source.onFocused);
            }
            /// <summary>Compares the source identity and the complete observed layout/rendering state.</summary>
            /// <param name="other">Snapshot to compare with this source observation.</param>
            /// <returns>True when the native handle, source font, layout and captured appearance match.</returns>
            public bool Equals(Snapshot other) => pointer == other.pointer && name == other.name && ReferenceEquals(sourceFont, other.sourceFont) &&
                ReferenceEquals(replacement, other.replacement) && fontStyle == other.fontStyle && appliedFontStyle == other.appliedFontStyle && fontSize == other.fontSize &&
                imagePosition == other.imagePosition && alignment == other.alignment && clipping == other.clipping && wordWrap == other.wordWrap && richText == other.richText &&
                stretchWidth == other.stretchWidth && stretchHeight == other.stretchHeight && contentOffset.Equals(other.contentOffset) && clipOffset.Equals(other.clipOffset) && internalClipOffset.Equals(other.internalClipOffset) &&
                fixedWidth.Equals(other.fixedWidth) && fixedHeight.Equals(other.fixedHeight) && lineHeight.Equals(other.lineHeight) &&
                border.Equals(other.border) && margin.Equals(other.margin) && padding.Equals(other.padding) && overflow.Equals(other.overflow) &&
                normal.Equals(other.normal) && hover.Equals(other.hover) && active.Equals(other.active) && focused.Equals(other.focused) &&
                onNormal.Equals(other.onNormal) && onHover.Equals(other.onHover) && onActive.Equals(other.onActive) && onFocused.Equals(other.onFocused);
            /// <summary>Synchronizes the owned style and its private child states from this observed snapshot.</summary>
            /// <param name="style">Owned private style that receives all captured appearance and layout fields.</param>
            internal void Apply(GUIStyle style)
            {
                // Public setters update the existing private native style and its existing child states.
                // Internal_Copy RETURNS a newly allocated pointer; it is not an in-place CopyFrom API.
                style.name = name; style.font = replacement; style.fontStyle = appliedFontStyle; style.fontSize = fontSize;
                style.imagePosition = imagePosition; style.alignment = alignment; style.clipping = clipping;
                style.wordWrap = wordWrap; style.richText = richText; style.stretchWidth = stretchWidth; style.stretchHeight = stretchHeight;
                style.contentOffset = contentOffset; style.clipOffset = clipOffset; writeInternalClipOffset(style, internalClipOffset); style.fixedWidth = fixedWidth; style.fixedHeight = fixedHeight;
                border.Apply(style.border); margin.Apply(style.margin); padding.Apply(style.padding); overflow.Apply(style.overflow);
                normal.Apply(style.normal); hover.Apply(style.hover); active.Apply(style.active); focused.Apply(style.focused);
                onNormal.Apply(style.onNormal); onHover.Apply(style.onHover); onActive.Apply(style.onActive); onFocused.Apply(style.onFocused);
            }
#pragma warning restore CS0618
        }
        /// <summary>Native GUIStyle pointer field required to recognize an invalidated wrapper.</summary>
        private static readonly FieldInfo pointer = typeof(GUIStyle).GetField("m_Ptr", BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException("GUIStyle.m_Ptr");
        /// <summary>Reviewed native clip-offset property absent from public layout fields.</summary>
        private static readonly PropertyInfo internalClip = typeof(GUIStyle).GetProperty("Internal_clipOffset", BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingMemberException("GUIStyle.Internal_clipOffset");
        /// <summary>Bound getter used to capture the native private clip offset.</summary>
        private static readonly Func<GUIStyle, Vector2> readInternalClipOffset = (Func<GUIStyle, Vector2>)Delegate.CreateDelegate(typeof(Func<GUIStyle, Vector2>), internalClip.GetGetMethod(true) ?? throw new MissingMethodException("GUIStyle.get_Internal_clipOffset"));
        /// <summary>Bound setter used exclusively on module-owned copies.</summary>
        private static readonly Action<GUIStyle, Vector2> writeInternalClipOffset = (Action<GUIStyle, Vector2>)Delegate.CreateDelegate(typeof(Action<GUIStyle, Vector2>), internalClip.GetSetMethod(true) ?? throw new MissingMethodException("GUIStyle.set_Internal_clipOffset"));
        /// <summary>Obtains the current native handle needed to distinguish a live GUIStyle from a stale wrapper.</summary>
        /// <param name="style">Native GUI style supplied to the drawing or measurement path.</param>
        /// <returns>Current native style pointer, or zero when the field contains no handle.</returns>
        private static IntPtr Pointer(GUIStyle style) => (IntPtr)(pointer.GetValue(style) ?? IntPtr.Zero);
        /// <summary>Caches and synchronizes private styles against successive source observations.</summary>
        private readonly ImguiStyleCache<GUIStyle, Snapshot> cache;
        /// <summary>Provides current language eligibility and player selection for IMGUI adaptation.</summary>
        private readonly TaiwanFontRuntime runtime;
        /// <summary>Provides the verified legacy font shared by native text and IMGUI styles.</summary>
        private readonly LegacyFontAdapter fonts;
        /// <summary>Adapts drawing through a private style cache backed by the active legacy font provider.</summary>
        /// <param name="runtime">Owning coordinator used to check current language and player intent.</param>
        /// <param name="fonts">Legacy font adapter that resolves the selected installed face for the snapshot.</param>
        internal ImguiFontAdapter(TaiwanFontRuntime runtime, LegacyFontAdapter fonts)
        {
            this.runtime = runtime; this.fonts = fonts;
            cache = new ImguiStyleCache<GUIStyle, Snapshot>(() => runtime.Active, style => Pointer(style) != IntPtr.Zero,
                style => new Snapshot(style, this.fonts), style => new GUIStyle(style), (style, snapshot) => snapshot.Apply(style));
        }
        /// <summary>Returns the native style associated with a previously published private copy.</summary>
        /// <param name="original">Native GUI style supplied to the drawing or measurement path.</param>
        /// <returns>Native source associated with the owned style, or the argument itself.</returns>
        internal static GUIStyle Original(GUIStyle original) => ImguiStyleCache<GUIStyle, Snapshot>.Original(original)!;
        /// <summary>Obtains the appropriate private style for the active rendering scope or leaves the original available.</summary>
        /// <param name="original">Native GUI style supplied to the drawing or measurement path.</param>
        /// <returns>Eligible private style or the safely retained original for this call.</returns>
        /// <remarks>The shared GUI skin is borrowed. Synchronization and mutation are confined to private styles.</remarks>
        internal GUIStyle Resolve(GUIStyle original)
        {
            var style = cache.Resolve(original)!;
            if (!ReferenceEquals(style, Original(original)))
            { runtime.Diagnostics.Bind(FontTechnology.Imgui); runtime.Diagnostics.Context(0, FontSurface.Imgui, FontTechnology.Imgui); }
            return style;
        }
        /// <summary>Releases the private-style cache without mutating the shared game skin.</summary>
        public void Dispose() { cache.Dispose(); }
        // Replace only this managed wrapper's local `this` argument. Shared styles and GUI.skin
        // are untouched. Draw/cursor/selection/measurement all use the same private style.
        /// <summary>Routes the current call's style reference through the font coordinator while preserving the native method body.</summary>
        /// <param name="original">Original method instructions into which the private-style substitution is inserted.</param>
        /// <returns>Modified instruction stream that resolves the style at call time.</returns>
        internal static IEnumerable<CodeInstruction> UsePrivateStyle(IEnumerable<CodeInstruction> original)
        {
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TaiwanFontRuntime), nameof(TaiwanFontRuntime.PrivateStyle)));
            yield return new CodeInstruction(OpCodes.Starg_S, (byte)0);
            foreach (var instruction in original) yield return instruction;
        }
    }
}
