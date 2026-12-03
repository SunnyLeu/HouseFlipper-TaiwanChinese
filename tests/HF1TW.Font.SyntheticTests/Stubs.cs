// SYNTHETIC TEST ONLY. Managed dependency doubles; no Unity objects, engine or pixels are real.
using System.Reflection;
using HF1TW.Plugin;
namespace UnityEngine.Rendering
{
    /// <summary>Shader property categories exposed to the material-recipe tests.</summary>
    public enum ShaderPropertyType
    {
        /// <summary>Scalar shader preset property.</summary>
        Float,
        /// <summary>Range-valued shader preset property.</summary>
        Range,
        /// <summary>Four-channel shader preset property.</summary>
        Vector,
        /// <summary>Color-valued shader preset property.</summary>
        Color,
        /// <summary>Texture reference and transform property.</summary>
        Texture
    }
    /// <summary>Renderer shadow modes observed before and after a 3D label font change.</summary>
    public enum ShadowCastingMode
    {
        /// <summary>No shadow casting in this borrowed renderer state.</summary>
        Off,
        /// <summary>Shadow casting is enabled in the observed renderer state.</summary>
        On
    }
}
namespace UnityEngine
{
    /// <summary>Managed substitute for private resource lifetime flags.</summary>
    public enum HideFlags
    {
        /// <summary>Marks an owned test asset hidden and not persisted.</summary>
        HideAndDontSave
    }
    /// <summary>Supported synthetic atlas texture format.</summary>
    public enum TextureFormat
    {
        /// <summary>Single-channel alpha atlas used for checking visible glyph ink.</summary>
        Alpha8
    }
    /// <summary>Native-object stand-in with instance identity and Unity-like destroyed-object comparisons.</summary>
    public class Object
    {
        /// <summary>Monotonic fixture counter that assigns distinct native-like instance IDs.</summary>
        static int next;
        /// <summary>Stable identity of this particular managed fixture object.</summary>
        readonly int id = ++next;
        /// <summary>Native-shaped display name used for source and restoration readback.</summary>
        public string name = "";
        /// <summary>Object lifetime flags inspected by the production asset factory.</summary>
        public HideFlags hideFlags;
        /// <summary>Indicates a simulated destroyed native peer while its wrapper may remain reachable.</summary>
        public bool Destroyed;
        /// <summary>Returns the stable native-like instance ID used by target ledgers.</summary>
        /// <returns>The fixture's process-local identifier, unchanged after simulated destruction.</returns>
        public virtual int GetInstanceID() => id;
        /// <summary>Marks a fixture object destroyed or throws an injected original destruction failure.</summary>
        /// <param name="value">The fixture object whose native peer is being released.</param>
        /// <exception cref="System.InvalidOperationException">The scenario requests a simulated native destruction failure.</exception>
        public static void Destroy(Object value) { if (SyntheticFault.Mode == "Destroy" || SyntheticFault.Mode == "WeightAndDestroy" || SyntheticFault.Mode == "InitialPackAndDestroy") throw new InvalidOperationException("SYNTHETIC Destroy root"); value.Destroyed = true; }
        /// <summary>Models Unity equality where destroyed native wrappers compare as null.</summary>
        /// <param name="a">The first wrapper, which may be null or destroyed.</param>
        /// <param name="b">The second wrapper, which may be null or destroyed.</param>
        /// <returns>True for the same wrapper or two null-like wrappers.</returns>
        public static bool operator ==(Object? a, Object? b) => ReferenceEquals(a, b) || (ReferenceEquals(a, null) || a.Destroyed) && (ReferenceEquals(b, null) || b.Destroyed);
        /// <summary>Complements the synthetic destroyed-object equality operation.</summary>
        /// <param name="a">The first wrapper in a Unity-style lifetime comparison.</param>
        /// <param name="b">The second wrapper in that comparison.</param>
        /// <returns>True when the wrappers are distinguishable by the fixture's Unity equality rules.</returns>
        public static bool operator !=(Object? a, Object? b) => !(a == b);
        /// <summary>Uses managed reference identity for explicit object comparisons.</summary>
        /// <param name="other">The managed object to compare with this wrapper.</param>
        /// <returns>True only for the same managed reference, regardless of its native lifetime.</returns>
        public override bool Equals(object? other) => ReferenceEquals(this, other);
        /// <summary>Returns the assigned instance ID for dictionary participation.</summary>
        /// <returns>The assigned instance ID used by collections keyed on this wrapper.</returns>
        public override int GetHashCode() => id;
    }
    /// <summary>Shared base identity for borrowed and private test textures.</summary>
    public class Texture : Object { }
    /// <summary>Alpha-only color sample used by synthetic atlas coverage checks.</summary>
    public struct Color
    {
        /// <summary>Synthetic alpha used by atlas ink and disabled-style assertions.</summary>
        public float a;
        /// <summary>Constructs a sample with the requested native alpha.</summary>
        /// <param name="alpha">The synthetic pixel's alpha channel.</param>
        public Color(float alpha) { a = alpha; }
        /// <summary>Converts the sample to the deterministic vector representation used by material recipes.</summary>
        /// <param name="c">The alpha-only fixture color.</param>
        /// <returns>A vector with alpha in x and zero in the remaining channels.</returns>
        public static explicit operator Vector4(Color c) => new() { x = c.a };
    }
    /// <summary>Pair of coordinates used to represent texture scale and offset.</summary>
    public struct Vector2
    {
        /// <summary>Two synthetic coordinates returned by material texture scale/offset reads.</summary>
        public float x, y;
    }
    /// <summary>Four-component shader vector used by material-recipe comparisons.</summary>
    public struct Vector4
    {
        /// <summary>Four deterministic shader channels readable by positional index.</summary>
        public float x, y, z, w;
        /// <summary>Selects the requested vector channel for material-recipe serialization.</summary>
        /// <param name="i">The channel index: 0 selects x, 1 selects y, 2 selects z, and other values select w.</param>
        public float this[int i] => i == 0 ? x : i == 1 ? y : i == 2 ? z : w;
    }
    /// <summary>Atlas stand-in that can return ink, a blank glyph or a stale packing buffer.</summary>
    public class Texture2D : Texture
    {
        /// <summary>Synthetic atlas extent for verifying glyph rectangle bounds.</summary>
        public int width, height;
        /// <summary>Pixel format reported to the actual atlas validator.</summary>
        public TextureFormat format;
        /// <summary>Creates the managed atlas description without allocating a native texture.</summary>
        /// <param name="w">The atlas width in pixels.</param>
        /// <param name="h">The atlas height in pixels.</param>
        /// <param name="f">The pixel format reported during validation.</param>
        /// <param name="m">The native mipmap flag, accepted without creating mipmaps in this fixture.</param>
        public Texture2D(int w, int h, TextureFormat f, bool m) { width = w; height = h; format = f; }
        /// <summary>Returns controlled glyph ink or zero alpha, including the deliberately stale-buffer branch.</summary>
        /// <param name="x">The rectangle's starting column; the stale-buffer case recognizes column 32.</param>
        /// <param name="y">The starting row required by the host signature.</param>
        /// <param name="w">The requested rectangle width in pixels.</param>
        /// <param name="h">The requested rectangle height in pixels.</param>
        /// <returns>One controlled alpha sample for validating ink, independent of rectangle area.</returns>
        public Color[] GetPixels(int x, int y, int w, int h) => [new Color(SyntheticFault.Mode == "Pixels" || SyntheticFault.Mode == "StaleBuffer" && x == 32 ? 0 : 1)];
    }
    /// <summary>Exposes one defined material property for deterministic recipe readback.</summary>
    public class Shader : Object
    {
        /// <summary>Optional SDF property absent from this otherwise readable shader.</summary>
        internal string? MissingSdfProperty { get; set; }
        /// <summary>Declares one known property for deterministic source material hashing.</summary>
        /// <returns>One, the number of enumerable recipe properties exposed by the fixture.</returns>
        public int GetPropertyCount() => 1;
        /// <summary>Returns the native property name expected by this fixture.</summary>
        /// <param name="i">The property slot supplied by the recipe reader.</param>
        /// <returns>The fixture's face-dilate property name.</returns>
        public string GetPropertyName(int i) => "_FaceDilate";
        /// <summary>Returns the stable numeric property identifier for the supplied slot.</summary>
        /// <param name="i">The property slot supplied by the recipe reader.</param>
        /// <returns>The slot index itself, used as the deterministic property ID.</returns>
        public int GetPropertyNameId(int i) => i;
        /// <summary>Reports a scalar property so the production recipe takes the corresponding read path.</summary>
        /// <param name="i">The enumerated property slot.</param>
        /// <returns>Float, forcing the scalar-property read path.</returns>
        public Rendering.ShaderPropertyType GetPropertyType(int i) => Rendering.ShaderPropertyType.Float;
    }
    /// <summary>Managed material with identity, render queue, shader properties and texture references.</summary>
    public class Material : Object
    {
        /// <summary>Shader object whose identity distinguishes recipe and supports a targeted null-shader failure.</summary>
        public Shader shader = new();
        /// <summary>Render ordering retained when cloning a private font material.</summary>
        public int renderQueue;
        /// <summary>Keywords included in the production material recipe.</summary>
        public string[] shaderKeywords = [];
        /// <summary>Texture whose identity must agree with the private font atlas.</summary>
        public Texture? mainTexture;
        /// <summary>Constructs the default material preset for synthetic labels.</summary>
        public Material() { }
        /// <summary>Clones the source preset's shader, keywords, ordering and texture while separating keyword storage.</summary>
        /// <param name="other">The preset whose render queue, texture, shader and keywords are borrowed or copied.</param>
        public Material(Material other) { shader = other.shader; renderQueue = other.renderQueue; shaderKeywords = other.shaderKeywords.ToArray(); mainTexture = other.mainTexture; }
        /// <summary>Allows the unsupported-shader fault to reject required properties.</summary>
        /// <param name="n">The exact shader property name to probe.</param>
        /// <returns>False for the unsupported-shader fault or the specific missing SDF property; otherwise true.</returns>
        public bool HasProperty(string n) => SyntheticFault.Mode != "Shader" && shader.MissingSdfProperty != n;
        /// <summary>Accepts production writes to shader parameters without touching a real graphics device.</summary>
        /// <param name="n">The named shader parameter supplied by production code.</param>
        /// <param name="v">The requested value, intentionally not persisted by this graphics-free double.</param>
        public void SetFloat(string n, float v) { }
        /// <summary>Returns a deterministic scalar preset value.</summary>
        /// <param name="n">The numeric property identifier from the fixture shader.</param>
        /// <returns>Zero for every fixture scalar.</returns>
        public float GetFloat(int n) => 0;
        /// <summary>Returns an opaque sample for the fixture's color-property path.</summary>
        /// <param name="n">The numeric property identifier from the fixture shader.</param>
        /// <returns>An opaque fixture color.</returns>
        public Color GetColor(int n) => new(1);
        /// <summary>Returns a deterministic four-channel vector.</summary>
        /// <param name="n">The numeric property identifier from the fixture shader.</param>
        /// <returns>A vector whose four channels are zero.</returns>
        public Vector4 GetVector(int n) => new();
        /// <summary>Exposes an absent optional texture property.</summary>
        /// <param name="n">The numeric property identifier from the fixture shader.</param>
        /// <returns>Null to represent an unbound optional texture.</returns>
        public Texture? GetTexture(int n) => null;
        /// <summary>Returns the unmodified unit texture scale.</summary>
        /// <param name="n">The named texture property being inspected.</param>
        /// <returns>Unit scaling along both axes.</returns>
        public Vector2 GetTextureScale(string n) => new() { x = 1, y = 1 };
        /// <summary>Returns an unmodified texture offset.</summary>
        /// <param name="n">The named texture property being inspected.</param>
        /// <returns>Zero offset along both axes.</returns>
        public Vector2 GetTextureOffset(string n) => new();
    }
    /// <summary>Provides managed construction of test font assets without invoking a Unity player.</summary>
    public class ScriptableObject : Object
    {
        /// <summary>Constructs the requested managed asset type for an isolated lifecycle test.</summary>
        /// <typeparam name="T">The managed asset type to create using its parameterless constructor.</typeparam>
        /// <returns>A newly constructed managed instance; no native asset is allocated.</returns>
        public static T CreateInstance<T>() where T : new() => new T();
    }
    /// <summary>Owns synthetic component membership, hierarchy activity and scene association.</summary>
    public class GameObject
    {
        /// <summary>Synthetic active-in-hierarchy state used during registration and rendering.</summary>
        public bool activeInHierarchy = true;
        /// <summary>Loaded-scene identity to which the fixture object belongs.</summary>
        public SceneManagement.Scene scene = new();
        /// <summary>Borrowed components attached to this fixture object.</summary>
        public readonly List<Component> Components = [];
        /// <summary>Lazily assigned transform backing the fixture hierarchy.</summary>
        private Transform? node;
        /// <summary>Returns the stable transform paired with this object.</summary>
        public Transform transform => node ??= new Transform { gameObject = this };
    }
    /// <summary>Supplies the native component queries consumed by the production adapters.</summary>
    public class Component : Object
    {
        /// <summary>Owning object used to determine scene and active-in-hierarchy state.</summary>
        public GameObject gameObject = new();
        /// <summary>Ordered synthetic parents queried by hint and input renderers.</summary>
        public Component?[] Parents = [];
        /// <summary>Whether the fixture target is eligible for immediate mesh refresh.</summary>
        public bool isActiveAndEnabled = true;
        /// <summary>Returns the first attached component compatible with the requested native lookup.</summary>
        /// <typeparam name="T">The compatible component type to search for.</typeparam>
        /// <returns>The first compatible attached component, or null if none was attached.</returns>
        public T? GetComponent<T>() where T : class => gameObject.Components.OfType<T>().FirstOrDefault();
        /// <summary>Returns all components of the requested type attached to this fixture object.</summary>
        /// <typeparam name="T">The component type to include in the returned array.</typeparam>
        /// <returns>An array containing the compatible components attached to this object.</returns>
        public T[] GetComponents<T>() => gameObject.Components.OfType<T>().ToArray();
        /// <summary>Exposes fixture child-component results for submesh retention checks.</summary>
        /// <param name="b">The include-inactive flag from Unity; this fixture has a flat component set.</param>
        /// <typeparam name="T">The component type requested by the production hierarchy query.</typeparam>
        /// <returns>The object's compatible components without a recursive scene search.</returns>
        public T[] GetComponentsInChildren<T>(bool b) => GetComponents<T>();
        /// <summary>Returns the supplied parent components or injects the controlled enumeration error.</summary>
        /// <param name="b">The include-inactive flag accepted by the native signature.</param>
        /// <typeparam name="T">The expected type of each parent supplied by the fixture.</typeparam>
        /// <returns>The explicitly arranged parents in fixture order.</returns>
        /// <exception cref="System.InvalidOperationException">The configured parent-enumeration failure is active.</exception>
        public T[] GetComponentsInParent<T>(bool b) { if (SyntheticFault.Mode == "ParentEnumeration") throw new InvalidOperationException("SYNTHETIC parent enumeration root", new IOException("SYNTHETIC native cause")); return Parents.Select(x => (T)(object)x!).ToArray(); }
    }
    /// <summary>Provides a bounded synthetic child hierarchy for incremental scene discovery.</summary>
    public class Transform : Component
    {
        /// <summary>Optional parent for structural diagnostics, without accessing label text.</summary>
        public Transform? parent;
        /// <summary>Ordered synthetic child nodes traversed by the production registry.</summary>
        public readonly List<Transform> Children = [];
        /// <summary>Reports how many children are available for bounded discovery.</summary>
        public int childCount => Children.Count;
        /// <summary>Returns the requested child in fixture traversal order.</summary>
        /// <param name="i">The zero-based position in the synthetic child list.</param>
        /// <returns>The transform at that position.</returns>
        /// <exception cref="System.ArgumentOutOfRangeException">The fixture has no child at the supplied index.</exception>
        public Transform GetChild(int i) => Children[i];
    }
    /// <summary>Tracks the font material and shadow state of a 3D text renderer.</summary>
    public class Renderer : Component
    {
        /// <summary>Borrowed setting checked before restoring the original receive-shadows value.</summary>
        public bool receiveShadows;
        /// <summary>Original or externally changed shadow casting mode tracked independently of material ownership.</summary>
        public Rendering.ShadowCastingMode shadowCastingMode;
        /// <summary>Native-shaped material reference inspected before publication and restoration.</summary>
        public Material? sharedMaterial;
    }
    /// <summary>Carries the geometry count observed by the legacy mesh readback.</summary>
    public class Mesh : Object
    {
        /// <summary>Positive fixture geometry is used as evidence separate from font assignment.</summary>
        public int vertexCount;
    }
    /// <summary>Connects a fixture object to its currently observed mesh.</summary>
    public class MeshFilter : Component
    {
        /// <summary>Mesh reference observed by legacy TextMesh geometry checks.</summary>
        public Mesh? sharedMesh;
    }
    /// <summary>Legacy font style values used by text and world-space targets.</summary>
    public enum FontStyle
    {
        /// <summary>Native normal styling, selecting the regular weight.</summary>
        Normal,
        /// <summary>Native bold styling for selection of a heavier face.</summary>
        Bold,
        /// <summary>Native italic styling retained by the legacy renderer.</summary>
        Italic,
        /// <summary>Native combined bold/italic styling retained during publication.</summary>
        BoldAndItalic
    }
    /// <summary>Managed dynamic font with actual family-name, rebuild and material observations for tests.</summary>
    public class Font : Object
    {
        /// <summary>Installed family names associated with the dynamic fixture font.</summary>
        public string[] fontNames = [];
        /// <summary>Marks a managed font as dynamically created for legacy rendering.</summary>
        public bool dynamic = true;
        /// <summary>Material holding the synthetic font's atlas texture.</summary>
        public Material material = new();
        /// <summary>Native-shaped notification emitted when the managed font texture changes.</summary>
        public static event Action<Font>? textureRebuilt;
        /// <summary>Enumerates only families exposed by this isolated fixture.</summary>
        /// <returns>The fixed set of family names available to this test environment.</returns>
        public static string[] GetOSInstalledFontNames() => SyntheticFault.Mode switch
        {
            "LegacyChineseName" => ["\u82ab\u837d"],
            "LegacySimilarName" => ["Iansui Plus"],
            "LegacyOtherFace" => ["SYNTHETIC other face"],
            "LegacyMissingFamily" => ["Microsoft JhengHei UI"],
            _ =>
            ["Microsoft JhengHei UI", "Microsoft JhengHei UI Light", "Noto Sans CJK TC", "Iansui", "Source Han Sans TC", "GenYoGothic2 TW", "GenSenRounded2 TW", "jf-openhuninn-2.1"]
        };
        /// <summary>Creates a managed equivalent of the requested local dynamic font.</summary>
        /// <param name="names">The requested family preference list stored on the new font.</param>
        /// <param name="size">The requested point size, accepted without rasterizing a native face.</param>
        /// <returns>A new managed font bearing the supplied family names.</returns>
        public static Font CreateDynamicFontFromOSFont(string[] names, int size) => SyntheticFault.Mode == "LegacyCreate" ?
            throw new InvalidOperationException("SYNTHETIC OS-family creation root") : new() { fontNames = SyntheticFault.Mode == "LegacyWrongReadback" ? ["Unexpected family"] : names, material = new Material {
                mainTexture = SyntheticFault.Mode == "LegacyAtlas" ? new Texture2D(256, 256, TextureFormat.Alpha8, false) : null } };
        /// <summary>Raises the fixture texture-rebuilt event so owned materials can be reconciled.</summary>
        /// <param name="f">The font passed to subscribers of the fixture texture-rebuilt event.</param>
        public static void Rebuild(Font f) => textureRebuilt?.Invoke(f);
    }
    /// <summary>World-space legacy text with independent font and style state.</summary>
    public class TextMesh : Component
    {
        /// <summary>Current legacy font reference used for lease ownership checks.</summary>
        [System.Diagnostics.CodeAnalysis.AllowNull] public Font font = null!;
        /// <summary>Current world-space text style preserved during restore.</summary>
        public FontStyle fontStyle;
    }
    /// <summary>Provides controlled unscaled time for periodic production checks.</summary>
    public static class Time
    {
        /// <summary>Controllable unscaled timestamp for throttled discovery and readback.</summary>
        public static float unscaledTime;
        /// <summary>Managed frame number for source-native boundary observation.</summary>
        public static int frameCount;
    }
}
namespace UnityEngine.UI
{
    /// <summary>Native control palette value used by disabled font-option leases.</summary>
    public struct ColorBlock
    {
        /// <summary>Disabled label color supplied by the synthetic native control palette.</summary>
        public UnityEngine.Color disabledColor;
    }
    /// <summary>Native-shaped directed links of one synthetic dropdown option.</summary>
    public struct Navigation
    {
        /// <summary>Navigation modes exercised by the menu fixture.</summary>
        public enum Mode { None, Horizontal, Vertical, Automatic, Explicit }
        /// <summary>Whether to resolve the neighboring selection by explicit reference.</summary>
        public Mode mode;
        /// <summary>Neighbors reached by native vertical move events.</summary>
        public Selectable? selectOnUp, selectOnDown;
    }
    /// <summary>Represents native interactability and color states on a pooled dropdown entry.</summary>
    public class Selectable : UnityEngine.Component
    {
        /// <summary>Current native interactability of a pooled font option.</summary>
        public bool interactable = true;
        /// <summary>Navigation assigned by the native host fixture before the workshop connects eligible entries.</summary>
        public Navigation navigation;
        /// <summary>Control palette used to derive a genuine disabled appearance.</summary>
        public ColorBlock colors = new() { disabledColor = new UnityEngine.Color(0.4f) };
        /// <summary>Returns the effective interactivity observed by option-lease readback.</summary>
        /// <returns>The current value of the fixture's interactable flag.</returns>
        public bool IsInteractable() => interactable;
    }
    /// <summary>Legacy UI text whose setter supports injected restoration errors.</summary>
    public class Text : UnityEngine.Component
    {
        /// <summary>Shared default graphic material; an external UI material can replace it.</summary>
        private static readonly UnityEngine.Material defaultMaterial = new();
        /// <summary>Reads the assigned native-style material; a per-target double may throw from this getter.</summary>
        public virtual UnityEngine.Material material { get; set; } = defaultMaterial;
        /// <summary>Backing reference for the native-shaped legacy font setter.</summary>
        private UnityEngine.Font? value;
        /// <summary>Original or applied style of this synthetic UI label.</summary>
        public UnityEngine.FontStyle fontStyle;
        /// <summary>Assigns or observes the legacy font and can inject failure during native restoration.</summary>
        public virtual UnityEngine.Font? font { get => value; set { if (SyntheticFault.Mode == "LegacyRestore" && value?.name == "SYNTHETIC original") throw new IOException("SYNTHETIC legacy restore root"); this.value = value; } }
    }
    /// <summary>Exposes the vertex count used to qualify a legacy mesh observation.</summary>
    public class VertexHelper
    {
        /// <summary>Geometry count used to distinguish binding from positive mesh evidence.</summary>
        public int currentVertCount;
    }
}
namespace UnityEngine.SceneManagement
{
    /// <summary>Managed scene with a known handle and explicit root game objects.</summary>
    public class Scene
    {
        /// <summary>Stable numeric handle used by the registry and per-scene diagnostics.</summary>
        public int handle = 1;
        /// <summary>Whether objects in this synthetic scene can receive active font leases.</summary>
        public bool isLoaded = true;
        /// <summary>Explicit roots used for deterministic bounded hierarchy traversal.</summary>
        public readonly List<UnityEngine.GameObject> Roots = [];
        /// <summary>Marks the fixture scene as having a real scene identity in this model.</summary>
        /// <returns>True for this fixture's scene identity, independently of its loaded flag.</returns>
        public bool IsValid() => true;
        /// <summary>Returns a snapshot of fixture roots without searching a real scene.</summary>
        /// <returns>A new array of the roots explicitly attached to this scene.</returns>
        public UnityEngine.GameObject[] GetRootGameObjects() => Roots.ToArray();
    }
    /// <summary>Synthetic loaded-scene collection for testing incremental registry discovery.</summary>
    public static class SceneManager
    {
        /// <summary>Controllable collection of loaded managed scenes.</summary>
        public static readonly List<Scene> Scenes = [];
        /// <summary>Returns the number of explicit fixture scenes.</summary>
        public static int sceneCount => Scenes.Count;
        /// <summary>Selects a registered scene by its current loaded index.</summary>
        /// <param name="i">The zero-based position in the fixture's loaded-scene list.</param>
        /// <returns>The scene at the requested position.</returns>
        /// <exception cref="System.ArgumentOutOfRangeException">The index is outside the registered scenes.</exception>
        public static Scene GetSceneAt(int i) => Scenes[i];
    }
}
namespace UnityEngine.TextCore
{
    /// <summary>Installed face identity returned by the font-engine test boundary.</summary>
    public struct FaceInfo
    {
        /// <summary>Native-family and style values returned after loading the fixture face.</summary>
        public string familyName, styleName;
    }
    /// <summary>Integer rectangle occupied or requested by a synthetic glyph.</summary>
    public struct GlyphRect
    {
        /// <summary>Origin and extent of the glyph in the synthetic atlas.</summary>
        public int x, y, width, height;
        /// <summary>Constructs the observed packed rectangle, including invalid bounds in negative cases.</summary>
        /// <param name="a">The left edge in atlas pixels.</param>
        /// <param name="b">The bottom edge in atlas pixels.</param>
        /// <param name="c">The rectangle width in pixels.</param>
        /// <param name="d">The rectangle height in pixels.</param>
        public GlyphRect(int a, int b, int c, int d) { x = a; y = b; width = c; height = d; }
    }
    /// <summary>Native-shaped glyph with an original index and atlas placement.</summary>
    public class Glyph
    {
        /// <summary>Original native glyph index for exact cmap/readback comparison.</summary>
        public uint index;
        /// <summary>Packed atlas rectangle assigned by the fixture font engine.</summary>
        public GlyphRect glyphRect;
        /// <summary>Atlas page index associated with the native-shaped glyph.</summary>
        public int atlasIndex;
        /// <summary>Constructs a mapped fixture glyph with a default nonempty rectangle.</summary>
        /// <param name="i">The native glyph index retained in the fixture's lookup tables.</param>
        public Glyph(uint i) { index = i; glyphRect = new(0, 0, 8, 8); }
    }
}
namespace UnityEngine.TextCore.LowLevel
{
    using UnityEngine.TextCore;
    /// <summary>Native-shaped success and failure results for font-engine calls.</summary>
    public enum FontEngineError
    {
        /// <summary>The fixture native call completed.</summary>
        Success,
        /// <summary>A configured native-engine failure prevented completion.</summary>
        Invalid
    }
    /// <summary>Packing strategy value expected by the production atlas builder.</summary>
    public enum GlyphPackingMode
    {
        /// <summary>The fixed packing strategy passed by the actual production builder.</summary>
        BestShortSideFit
    }
    /// <summary>Glyph rendering mode value passed by the production source.</summary>
    public enum GlyphRenderMode
    {
        /// <summary>The signed-distance atlas mode requested by the actual font source.</summary>
        SDFAA
    }
    /// <summary>File path and face index returned by the installed-system lookup boundary.</summary>
    public struct FontReference
    {
        /// <summary>Observed file path of a synthetic system-font reference.</summary>
        public string? filePath;
        /// <summary>Index of the selected face within the registered font collection.</summary>
        public int faceIndex;
    }
    /// <summary>Synthetic font-engine calls backed by controlled SFNT bytes and named failure injection.</summary>
    public static class FontEngine
    {
        /// <summary>Currently loaded parsed fixture face, including its family, style and glyph mappings.</summary>
        static SfntFace current = null!;
        /// <summary>Counts real calls made to the managed load, pack and glyph-index boundaries.</summary>
        public static int Loads, Rasterizations, IndexQueries;
        /// <summary>Counts catalog file loads separately from atlas loads of retained bytes.</summary>
        internal static int FileLoads;
        /// <summary>Reports success or the explicit initialization fault for the current case.</summary>
        /// <returns>Invalid for the initialization fault; otherwise Success.</returns>
        public static FontEngineError InitializeFontEngine() => SyntheticFault.Mode == "Initialize" ? FontEngineError.Invalid : FontEngineError.Success;
        /// <summary>Returns a configured engine reference or reports absence so installed-source lookup can continue.</summary>
        /// <param name="family">The requested installed family name.</param>
        /// <param name="style">The requested face style.</param>
        /// <param name="reference">Receives the arranged location and face index, or a default value when absent.</param>
        /// <returns>True when the configured engine lookup supplied a reference.</returns>
        /// <remarks>A positive lookup identifies a location and face index; opening that location is a separate operation which can fail.</remarks>
        public static bool TryGetSystemFontReference(string family, string style, out FontReference reference)
        {
            var found = SystemFace?.Invoke(family, style);
            reference = found.GetValueOrDefault();
            return found.HasValue;
        }
        /// <summary>Optional engine-provided location for a family/style in the font source diagnostic tests.</summary>
        internal static Func<string, string, FontReference?>? SystemFace { get; set; }
        /// <summary>Parses the actual fixture bytes and face index and can independently report native load failure.</summary>
        /// <param name="bytes">The complete synthetic SFNT or collection bytes.</param>
        /// <param name="size">The requested point size from the host API.</param>
        /// <param name="index">The face index to parse within the supplied bytes.</param>
        /// <returns>Invalid for the configured load fault; otherwise Success after parsing the face.</returns>
        public static FontEngineError LoadFontFace(byte[] bytes, int size, int index) { Loads++; current = new SfntFace(bytes, index); return SyntheticFault.Mode == "Load" ? FontEngineError.Invalid : FontEngineError.Success; }
        /// <summary>Returns actual parsed native names or a deliberately conflicting face identity.</summary>
        /// <returns>The parsed family and style, with an altered family only for the identity-mismatch case.</returns>
        public static FaceInfo GetFaceInfo()
        {
            InsideFaceReadback?.Invoke();
            return new() { familyName = SyntheticFault.Mode == "Face" ? "SYNTHETIC wrong identity" : current.Family, styleName = current.Style };
        }
        /// <summary>Test-owned boundary invoked only inside this managed TextCore double.</summary>
        internal static Action? InsideFaceReadback;

        /// <summary>Load an actual isolated test file through the host's path/size/index overload.</summary>
        public static FontEngineError LoadFontFace(string path, int size, int index)
        { FileLoads++; return LoadFontFace(System.IO.File.ReadAllBytes(path), size, index); }
        /// <summary>Looks up the scalar from the fixture cmap with optional incorrect/failed native results.</summary>
        /// <param name="cp">The Unicode scalar to look up in the current fixture face.</param>
        /// <param name="glyph">Receives the observed glyph index, including the deliberate mismatch in the cmap fault case.</param>
        /// <returns>True for a nonzero index unless lookup failure is injected.</returns>
        public static bool TryGetGlyphIndex(uint cp, out uint glyph) { IndexQueries++; glyph = current.Glyph(cp); if (SyntheticFault.Mode == "Cmap") glyph++; return SyntheticFault.Mode != "Index" && glyph != 0; }
        /// <summary>Accepts initialization of a private fixture atlas without clearing any real graphics resource.</summary>
        /// <param name="texture">The fixture atlas passed through the native-shaped reset call.</param>
        public static void ResetAtlasTexture(Texture2D texture) { }
        /// <summary>Builds a synthetic glyph buffer for the requested indices and injects packing, geometry or outline faults for the production reader.</summary>
        /// <param name="values">The original glyph indices requested for packing.</param>
        /// <param name="padding">The requested pixel padding, accepted for native signature compatibility.</param>
        /// <param name="mode">The packing strategy supplied by the production builder.</param>
        /// <param name="free">The caller's free-space rectangles, preserved by the double.</param>
        /// <param name="used">The caller's occupied rectangles, preserved by the double.</param>
        /// <param name="render">The selected render mode, accepted without native rasterization.</param>
        /// <param name="texture">The destination fixture texture used by subsequent ink readback.</param>
        /// <param name="glyphs">Receives the controlled glyph buffer, which may include empty, invalid or inactive trailing slots.</param>
        /// <returns>False for the injected packing failure; otherwise true, subject to independent production readback.</returns>
        /// <remarks>Only the active prefix corresponds to the requested glyphs. Extra buffer slots in the stale-buffer scenario must never be consumed as new glyphs.</remarks>
        public static bool TryAddGlyphsToTexture(List<uint> values, int padding, GlyphPackingMode mode, List<GlyphRect> free, List<GlyphRect> used, GlyphRenderMode render, Texture2D texture, out Glyph[] glyphs)
        {
            if (SyntheticFault.Mode == "InitialPackAndDestroy") throw new IOException("SYNTHETIC initial packing root");
            // Only the active prefix belongs to this native result. Stale trailing glyph slots
            // intentionally contain misleading geometry to exercise production readback bounds.
            Rasterizations += values.Count; glyphs = SyntheticFault.Mode == "Pack" ? [] : values.Select(i => new Glyph(i)).ToArray();
            if (SyntheticFault.Mode == "StaleBuffer" && values.Count > 0) { var buffer = new Glyph[glyphs.Length + 2]; glyphs.CopyTo(buffer, 0); buffer[^1] = new Glyph(values[0]) { glyphRect = new(32, 0, 8, 8) }; glyphs = buffer; }
            if (SyntheticFault.Mode == "Rectangle") foreach (var g in glyphs) g.glyphRect = new(-1, 0, 8, 8);
            if (SyntheticFault.Mode == "Empty") foreach (var g in glyphs) g.glyphRect = new(0, 0, 0, 0);
            foreach (var g in glyphs) if (g != null && current.HasOutline(g.index) == false) g.glyphRect = new(0, 0, 0, 0);
            return SyntheticFault.Mode != "Pack";
        }
    }
}
namespace TMPro
{
    using UnityEngine;
    using UnityEngine.TextCore;
    /// <summary>Population mode used when an owned private TMP asset is constructed.</summary>
    public enum AtlasPopulationMode
    {
        /// <summary>Indicates the fixture atlas is explicitly populated by the production builder.</summary>
        Static
    }
    /// <summary>TMP style flags required by the production weight selection.</summary>
    [Flags]
    public enum FontStyles
    {
        /// <summary>No explicit bold styling requested by the native lookup.</summary>
        Normal = 0,
        /// <summary>A bold run, independently observed from its numeric weight.</summary>
        Bold = 1
    }
    /// <summary>Native weight values interpreted by the real font policy.</summary>
    public enum FontWeight
    {
        /// <summary>Native weight 300 used in Light face-selection checks.</summary>
        Light = 300,
        /// <summary>Native weight 400 used as the regular source.</summary>
        Regular = 400,
        /// <summary>Native weight 700 used in bold source and fallback checks.</summary>
        Bold = 700
    }
    /// <summary>Differentiates a renderable character from a sprite that must remain native.</summary>
    public enum TMP_TextElementType
    {
        /// <summary>A normal character eligible for owned glyph lookup.</summary>
        Character,
        /// <summary>A native sprite that must not be replaced as a character.</summary>
        Sprite
    }
    /// <summary>Character/glyph lookup inputs shared by the fixture TMP tables.</summary>
    public class TMP_TextElement
    {
        /// <summary>The actual Unicode scalar used as the character lookup key.</summary>
        public uint unicode;
        /// <summary>Native glyph identifier corresponding to this element.</summary>
        public uint glyphIndex;
        /// <summary>The font or other text asset that owns this element.</summary>
        public UnityEngine.Object? textAsset;
        /// <summary>The glyph object read back by the production mesh validator.</summary>
        public Glyph glyph = null!;
    }
    /// <summary>Represents a mapped code point in a specific actual private TMP test asset.</summary>
    public class TMP_Character : TMP_TextElement
    {
        /// <summary>Constructs one character entry with the observed code point, font and original glyph index.</summary>
        /// <param name="cp">The Unicode scalar for this character entry.</param>
        /// <param name="font">The font asset that owns the entry.</param>
        /// <param name="glyph">The glyph object whose original index is retained.</param>
        public TMP_Character(uint cp, TMP_FontAsset font, Glyph glyph) { unicode = cp; textAsset = font; this.glyph = glyph; glyphIndex = glyph.index; }
    }
    /// <summary>Weight table entry pointing to a separate private typeface.</summary>
    public struct TMP_FontWeightPair
    {
        /// <summary>Links a weight selection to the prepared regular typeface for that weight.</summary>
        public TMP_FontAsset? regularTypeface;
    }
    /// <summary>Mutable managed TMP tables and material/atlas state used for production lookup and restoration tests.</summary>
    public class TMP_FontAsset : ScriptableObject
    {
        /// <summary>TMP asset version set by the actual private asset factory.</summary>
        public string version { get; set; } = "";
        /// <summary>Atlas width exposed to the production builder and readback.</summary>
        public int atlasWidth { get; set; }
        /// <summary>Atlas height exposed to the production builder and readback.</summary>
        public int atlasHeight { get; set; }
        /// <summary>Padding assigned to this packed atlas.</summary>
        public int atlasPadding { get; set; }
        /// <summary>An unused native-shaped field outside the product's reflection contract.</summary>
        public LowLevelPlaceholder unused;
        /// <summary>Configured native glyph-rendering mode.</summary>
        public UnityEngine.TextCore.LowLevel.GlyphRenderMode atlasRenderMode { get; set; }
        /// <summary>Mutable glyph records used to rebuild the synthetic lookup dictionary.</summary>
        public List<Glyph> glyphTable { get; set; } = [];
        /// <summary>Mutable scalar-to-glyph rows published by the real asset builder.</summary>
        public List<TMP_Character> characterTable { get; set; } = [];
        /// <summary>Weight links maintained by the private material family.</summary>
        public TMP_FontWeightPair[] fontWeightTable
        {
            get => weights;
            set
            {
                if ((SyntheticFault.Mode == "WeightTable" || SyntheticFault.Mode == "WeightAndDestroy") && value.Any(pair => pair.regularTypeface != null))
                    throw new IOException("SYNTHETIC configured weight table publication failed");
                weights = value;
            }
        }
        /// <summary>Retains the last successful private weight table for independent restore and retry checks.</summary>
        private TMP_FontWeightPair[] weights = [];
        /// <summary>Installed family/style read back after the source is loaded.</summary>
        public FaceInfo faceInfo;
        /// <summary>Material whose texture is checked against this font's atlas.</summary>
        public Material material = null!;
        /// <summary>Array of texture references used for atlas and mesh ownership checks.</summary>
        public Texture2D[] atlasTextures = [];
        /// <summary>First atlas texture used by the managed private asset.</summary>
        public Texture2D atlasTexture => atlasTextures[0];
        /// <summary>Native-shaped setting specifying static atlas population.</summary>
        public AtlasPopulationMode atlasPopulationMode;
        /// <summary>Native-shaped option indicating whether the font may append multiple atlases.</summary>
        public bool isMultiAtlasTexturesEnabled;
        /// <summary>Sequence of private fallback assets exposed to the actual glyph routing code.</summary>
        public List<TMP_FontAsset> fallbackFontAssetTable = [];
        /// <summary>Lookup populated by scalar for post-publication readback.</summary>
        public Dictionary<uint, TMP_Character> characterLookupTable = [];
        /// <summary>Lookup populated by native glyph index.</summary>
        public Dictionary<uint, Glyph> glyphLookupTable = [];
        /// <summary>Rebuilds lookup dictionaries from the private tables and can inject independent character or glyph readback failures.</summary>
        public void ReadFontAssetDefinition() { glyphLookupTable = glyphTable.ToDictionary(g => g.index); characterLookupTable = characterTable.ToDictionary(c => c.unicode); if (SyntheticFault.Mode == "Lookup") characterLookupTable.Clear(); if (SyntheticFault.Mode == "GlyphLookup") glyphLookupTable.Clear(); }
    }
    /// <summary>Placeholder for the otherwise unused target namespace in linked source.</summary>
    public struct LowLevelPlaceholder { }
    /// <summary>Per-character mesh observation used to compare code point, glyph, face and material.</summary>
    public struct TMP_CharacterInfo
    {
        /// <summary>Whether this character actually participates in generated geometry.</summary>
        public bool isVisible;
        /// <summary>Character/sprite discriminator used by the production adapter.</summary>
        public TMP_TextElementType elementType;
        /// <summary>Mapped TMP element associated with the rendered character.</summary>
        public TMP_TextElement? textElement;
        /// <summary>Native character value exposed when an element lookup is unavailable.</summary>
        public char character;
        /// <summary>Index into the generated mesh/material array.</summary>
        public int materialReferenceIndex;
        /// <summary>Native font reference actually used by this character in mesh readback.</summary>
        public TMP_FontAsset fontAsset;
    }
    /// <summary>Single native mesh material slot for readback against a prepared atlas.</summary>
    public struct TMP_MeshInfo
    {
        /// <summary>Actual fixture material referenced by one mesh slot.</summary>
        public Material material;
    }
    /// <summary>Collection of character and material observations for a rendered fixture label.</summary>
    public class TMP_TextInfo
    {
        /// <summary>Number of characters to inspect in this observed mesh.</summary>
        public int characterCount;
        /// <summary>Per-character references consumed by the real mesh validator.</summary>
        public TMP_CharacterInfo[] characterInfo = [];
        /// <summary>Material slots for checking the visible character's atlas references.</summary>
        public TMP_MeshInfo[] meshInfo = [];
    }
    /// <summary>Native-shaped TMP label with original/private fields, generated mesh state and controlled setter callbacks.</summary>
    public class TMP_Text : Component
    {
        /// <summary>Native-shaped assigned and active font fields observed by reference restoration.</summary>
        public TMP_FontAsset m_fontAsset = null!, m_currentFontAsset = null!;
        /// <summary>Shared, active and per-instance material fields participating in rollback.</summary>
        public Material m_sharedMaterial = null!, m_currentMaterial = null!, m_fontMaterial = null!;
        /// <summary>TMP element and special-character caches inspected and restored by the actual adapter.</summary>
        public TMP_TextElement? m_cached_TextElement, m_Ellipsis, m_Underline;
        /// <summary>Padding cache checked before restoring a previously owned target.</summary>
        public float m_padding;
        /// <summary>Masking flag cached by TMP, preserved across publication and restoration.</summary>
        public bool m_isMaskingEnabled;
        /// <summary>Observed mesh data that tests may generate, corrupt or retain across updates.</summary>
        public TMP_TextInfo textInfo = new();
        /// <summary>Synthetic label content used to request glyphs and verify exact preservation.</summary>
        public string text = "SYNTHETIC TEST ONLY";
        /// <summary>Requested source weight as reported by the native label.</summary>
        public FontWeight fontWeight = FontWeight.Regular;
        /// <summary>Style flags used when deciding whether a requested glyph is bold.</summary>
        public FontStyles fontStyle;
        /// <summary>Controls markup handling during glyph demand.</summary>
        public bool richText = true;
        /// <summary>Whether the native-shaped label may shrink using its own existing size limits.</summary>
        public bool enableAutoSizing;
        /// <summary>Native size range supplied by a layout fixture.</summary>
        public float fontSizeMin, fontSizeMax = 72;
        /// <summary>Actual backing field shape inspected by the scoped clock adapter.</summary>
        private bool m_enableWordWrapping = true;
        /// <summary>Reads/writes the fixture's wrapping option as the host property does.</summary>
        public bool enableWordWrapping { get => m_enableWordWrapping; set => m_enableWordWrapping = value; }
        /// <summary>Counts calls to rebuild the synthetic label mesh.</summary>
        public int MeshUpdates;
        /// <summary>Observed label color used by pooled font-option lease tests.</summary>
        public Color color = new(1);
        /// <summary>Models native font assignment updating both face and material references.</summary>
        public TMP_FontAsset font { get => m_fontAsset; set { m_fontAsset = m_currentFontAsset = value; m_sharedMaterial = m_currentMaterial = m_fontMaterial = value.material; } }
        /// <summary>Exposes the current shared material independently of native font assignment.</summary>
        public Material fontSharedMaterial { get => m_sharedMaterial; set => m_sharedMaterial = value; }
        /// <summary>Accepts invalidation requests without starting a real canvas or renderer.</summary>
        public void SetAllDirty() { }
        /// <summary>Rebuilds the synthetic ellipsis cache from this target's restored face.</summary>
        /// <param name="source">Native font whose special character is being resolved.</param>
        private void GetEllipsisSpecialCharacter(TMP_FontAsset source) { m_Ellipsis = new TMP_Character(0x2026, source, new UnityEngine.TextCore.Glyph(1)); }
        /// <summary>Rebuilds the synthetic underline cache from this target's restored face.</summary>
        /// <param name="source">Native font whose special character is being resolved.</param>
        private void GetUnderlineSpecialCharacter(TMP_FontAsset source) { m_Underline = new TMP_Character(95, source, new UnityEngine.TextCore.Glyph(2)); }
        /// <summary>Simulates retained stale geometry after a refresh.</summary>
        public bool RetainMeshOnRefresh;
        /// <summary>Optional callback that produces or damages mesh state in the current case.</summary>
        public Action<TMP_Text>? MeshBuilder;
        /// <summary>Counts and performs synthetic mesh updates, raising controlled original exceptions on unsafe parser reentry or failed restoration.</summary>
        /// <param name="a">The include-inactive flag accepted by the native signature.</param>
        /// <param name="b">The force-reparse flag accepted by the native signature.</param>
        /// <exception cref="System.InvalidOperationException">The test attempts an unsafe parser reentry or simulates a restoration failure.</exception>
        public void ForceMeshUpdate(bool a = false, bool b = false) { MeshUpdates++; if (SyntheticFault.Parsing) throw new InvalidOperationException("SYNTHETIC unsafe parser reentry"); if (SyntheticFault.Mode == "RestoreMesh") throw new InvalidOperationException("SYNTHETIC restore mesh root", new IOException("SYNTHETIC inner source")); if (MeshBuilder != null) MeshBuilder(this); else if (!RetainMeshOnRefresh) textInfo = new(); }
    }
    /// <summary>World-space TMP text label participating in 3D adapter and restoration tests.</summary>
    public class TextMeshPro : TMP_Text { }
    /// <summary>Canvas-backed TMP label used to distinguish UI and world-space paths.</summary>
    public class TextMeshProUGUI : TMP_Text { }
    /// <summary>Child UI mesh that may retain a published private asset after label restoration.</summary>
    public class TMP_SubMeshUI : Component
    {
        /// <summary>Font reference that may keep a private asset alive after the parent label is restored.</summary>
        public TMP_FontAsset fontAsset = null!;
        /// <summary>Material reference that may keep an atlas variant alive after parent restoration.</summary>
        public Material sharedMaterial = null!;
    }
    /// <summary>World-space submesh with the same ownership observations as its UI counterpart.</summary>
    public class TMP_SubMesh : TMP_SubMeshUI { }
    /// <summary>Native input-field state used to detect accidental mutation of composition or selection.</summary>
    public class TMP_InputField : Component
    {
        /// <summary>Native renderer and placeholder targeted by font-only adaptation.</summary>
        public TMP_Text? textComponent, placeholder;
        /// <summary>Input and composition values checked for exact preservation during label processing.</summary>
        public string text = "SYNTHETIC", compositionString = "SYNTHETIC composition";
        /// <summary>Observed focus state that font handling must preserve.</summary>
        public bool isFocused = true;
        /// <summary>Caret and selection endpoints that font rendering must not mutate.</summary>
        public int caretPosition = 3, selectionAnchorPosition = 1, selectionFocusPosition = 3;
    }
}
namespace HF1TW.Plugin
{
    /// <summary>Fixture identity comparer immune to destroyed-object equality semantics.</summary>
    /// <typeparam name="T">The reference type whose object identity must survive simulated destruction.</typeparam>
    internal sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
    {
        /// <summary>One managed identity comparer per fixture reference type.</summary>
        internal static readonly ReferenceComparer<T> Instance = new();
        /// <summary>Compares managed identity without invoking the simulated native equality operator.</summary>
        /// <param name="a">The first managed reference.</param>
        /// <param name="b">The second managed reference.</param>
        /// <returns>True only when both arguments refer to the same object, including two null references.</returns>
        public bool Equals(T? a, T? b) => ReferenceEquals(a, b);
        /// <summary>Returns an identity hash that remains consistent when a wrapper becomes destroyed.</summary>
        /// <param name="value">The non-null managed object used as a reference key.</param>
        /// <returns>The runtime identity hash, independent of simulated destruction or overloaded equality.</returns>
        public int GetHashCode(T value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
    }
    // Only the coordinator's external boundary is doubled. All assets, adapter and diagnostics code is linked unchanged.
    /// <summary>Supplies fixture lifecycle state to the linked production font adapters without loading Unity.</summary>
    internal sealed partial class TaiwanFontRuntime
    {
        /// <summary>Underlying coordinator availability controlled by each isolated case.</summary>
        private bool active = true;
        /// <summary>Combines fixture availability, player intent, shared failure and language to determine publication eligibility.</summary>
        public bool Active { get => PublicationOpen && active && playerEnabled && !failed && Taiwan; set => active = value; }
        /// <summary>Indicates a simulated native setter write initiated by the module.</summary>
        public bool Mutating;
        /// <summary>Current fixture language/source generation.</summary>
        private long epoch;
        /// <summary>Exposes generation changes to the production lease and preview code.</summary>
        public long Epoch { get => epoch; set => epoch = value; }
        /// <summary>Count of synthetic coordinator-level faults, separate from local target failures.</summary>
        public int Failures;
        /// <summary>Optional case callback for observing deferred restoration.</summary>
        public Action? Restore { get; set; }
        /// <summary>The actual production diagnostics object used by the linked adapters.</summary>
        public FontDiagnostics Diagnostics = null!;
        /// <summary>Stable source identifier selected in this fixture session.</summary>
        public string SelectedFontId = "jhenghei-ui";
        /// <summary>Provides the fixture's clock owner in place of the production game assembly.</summary>
        internal Type LaptopDateType => typeof(SyntheticLaptopDate);
        /// <summary>Optional case callback observing exactly which component the registry reaches.</summary>
        public Action<UnityEngine.Component>? ApplyComponent;
        /// <summary>Accepts native hint evidence without producing a real UI surface.</summary>
        /// <param name="c">The monitored component.</param>
        /// <param name="technology">The adapter technology being reported.</param>
        /// <param name="stage">The observation stage.</param>
        /// <param name="original">The original font description.</param>
        /// <param name="actual">The adapter's observed font description.</param>
        public void HintSource(UnityEngine.Component c, FontTechnology technology, string stage, string original, string actual) { }
        /// <summary>Runs the production parent-chain classification against synthetic native components.</summary>
        /// <param name="c">The candidate synthetic target.</param>
        /// <returns>Whether a recognized hint component owns the target.</returns>
        public bool IsHintTarget(UnityEngine.Component c) => HintTarget.Find(c) != null;
        /// <summary>Requires the fixture component's current scene to be loaded.</summary>
        /// <param name="c">The component whose scene state is queried.</param>
        /// <returns>True when the component's arranged scene is marked loaded.</returns>
        public bool Loaded(UnityEngine.Component c) => c.gameObject.scene.isLoaded;
        /// <summary>Routes test components to an explicit observer or the real TMP/legacy adapter.</summary>
        /// <param name="c">The component supplied to the observer or type-specific adapter.</param>
        public void Apply(UnityEngine.Component c) { if (ApplyComponent != null) ApplyComponent(c); else if (c is TMPro.TMP_Text t) tmp?.Apply(t); else legacy?.Apply(c); }
        /// <summary>Enters the managed reentrancy scope used during production setter operations.</summary>
        /// <returns>A disposable scope that clears the simulated native-setter guard when released.</returns>
        /// <remarks>Dispose the returned scope after the module-owned write so subsequent native changes can be observed.</remarks>
        public IDisposable Mutation() => new MutationScope(this);
        /// <summary>Accepts scene/technology observations without requiring a live Unity scene.</summary>
        /// <param name="c">The component participating in the observation.</param>
        /// <param name="t">The rendering technology reported by the caller.</param>
        public void Context(UnityEngine.Component c, FontTechnology t) { }
        /// <summary>Returns the actual parsed fixture face selected for the requested weight.</summary>
        /// <param name="weight">The requested weight in the selected fixture family.</param>
        /// <returns>The verified face used for that weight, including the supported regular fallback.</returns>
        public InstalledFontFace FontFace(TaiwanFontWeight weight) => cachedAssets?.Source.FontId == SelectedFontId ? cachedAssets.SourceFace(weight) : new JhengHeiFontSource(SyntheticFault.FontDirectory, fontId: SelectedFontId).PrimaryFace(weight);
        /// <summary>Use the real request's generation; direct synthetic adapter-only cases lack a coordinator provider.</summary>
        internal long LegacyGeneration => cachedAssets?.Source.FontId == SelectedFontId ? cachedAssets.Generation : 0;
        /// <summary>Marks a queued restoration request for later processing outside the native parser.</summary>
        public bool RestorePending;
        /// <summary>Records a simulated aggregate failure and optionally defers the recovery callback.</summary>
        /// <param name="r">The reason recorded as a coordinator-level failure.</param>
        /// <param name="deferRestore">True to defer the restoration callback; false to run the callback immediately.</param>
        public void Fail(FontReject r, bool deferRestore = false) { Failures++; Active = false; Diagnostics.Blocked = true; Diagnostics.Fault(r.ToString()); Diagnostics.Reject(r); Diagnostics.State("CoverageBlocked reason=" + r); if (deferRestore) RestorePending = true; else Restore?.Invoke(); }
        /// <summary>Runs pending recovery only after the active parsing operation returns.</summary>
        public void FlushFailure() { if (RestorePending) { RestorePending = false; Restore?.Invoke(); } }
        /// <summary>Guard object marking the duration of a synthetic module-owned setter mutation.</summary>
        sealed class MutationScope : IDisposable
        {
            /// <summary>The coordinator whose mutation flag this scope owns.</summary>
            readonly TaiwanFontRuntime r;
            /// <summary>Marks the test runtime as currently inside its own mutation.</summary>
            /// <param name="r">The runtime whose mutation guard this scope sets and later clears.</param>
            public MutationScope(TaiwanFontRuntime r) { this.r = r; r.Mutating = true; }
            /// <summary>Releases the mutation flag so subsequent external writes are observed normally.</summary>
            public void Dispose() { r.Mutating = false; }
        }
    }
    /// <summary>Minimal plugin-in-scene identity required by the production registry.</summary>
    internal class TaiwanChinesePlugin : UnityEngine.Component
    {
        /// <summary>Optional plugin scene owner supplied to the actual incremental target registry.</summary>
        public static TaiwanChinesePlugin? Instance { get; set; }
    }
}
/// <summary>Controls named managed fault modes and fixture paths for a single test case.</summary>
internal static class SyntheticFault
{
    /// <summary>Unmodified product diagnostics delivered to the fixture's simulated local log sink.</summary>
    internal static readonly List<string> Errors = [];

    /// <summary>Save the exact record accepted by the sink. Keep stderr available as independent runner evidence.</summary>
    /// <param name="text">The complete formatted diagnostic record from the production exception sink.</param>
    internal static void Capture(string text) { Errors.Add(text); Console.Error.WriteLine(text); }

    /// <summary>Specifies an injected failure branch and the external directory containing synthetic font bytes.</summary>
    public static string Mode = "", FontDirectory = "";
    /// <summary>Records whether a parser callback is active, allowing unsafe recursive mesh rebuilds to fail the test.</summary>
    public static bool Parsing;
}
