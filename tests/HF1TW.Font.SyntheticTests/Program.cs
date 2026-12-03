// SYNTHETIC TEST ONLY. Executes unchanged product source against explicit managed dependency doubles.
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using HF1TW.Plugin;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

/// <summary>Exercises linked production font sources using controlled installed-font bytes and native API doubles.</summary>
internal static partial class Program
{
    /// <summary>Binding flags for the explicit private test setup and fault probes.</summary>
    const BindingFlags Fields = BindingFlags.NonPublic | BindingFlags.Instance;
    /// <summary>External directories for synthetic SFNT files and the test evidence of this invocation.</summary>
    static string fontDirectory = "", evidence = "";
    /// <summary>Per-case outcomes and the observed glyph routing records written to evidence.</summary>
    static readonly List<object> results = [], mappings = [];
    /// <summary>Count of independent failed cases used for the process exit status.</summary>
    static int failed;
    /// <summary>Reads a private field for a test-only state observation or deliberate corruption.</summary>
    /// <param name="o">The fixture instance being inspected.</param>
    /// <param name="n">The exact reflected field name.</param>
    /// <returns>The field's current value for the specified instance.</returns>
    static object Field(object o, string n) => o.GetType().GetField(n, Fields)!.GetValue(o)!;
    /// <summary>Replaces a private field in an isolated fixture for a controlled failure branch.</summary>
    /// <param name="o">The isolated instance whose state is being arranged.</param>
    /// <param name="n">The exact reflected field name.</param>
    /// <param name="v">The fixture value to assign.</param>
    static void Set(object o, string n, object v) => o.GetType().GetField(n, Fields)!.SetValue(o, v);
    /// <summary>Fails the current case with its concrete expected condition.</summary>
    /// <param name="v">The condition that must hold in this case.</param>
    /// <param name="why">The invariant to report when the condition is false.</param>
    /// <exception cref="System.InvalidOperationException">The supplied condition is false.</exception>
    static void Assert(bool v, string why) { if (!v) throw new InvalidOperationException(why); }
    /// <summary>Isolates an injected fault to one case, records the original exception and resets test mode afterward.</summary>
    /// <param name="name">The case label retained with the result.</param>
    /// <param name="test">The isolated assertion sequence to execute.</param>
    /// <remarks>Failures are recorded with the original exception and case label. Fault injection is reset before the next independent case.</remarks>
    static void Case(string name, Action test) { SyntheticFault.Mode = ""; try { test(); results.Add(new { name, status = "PASS" }); } catch (Exception e) { failed++; string error = HF1TW.Diagnostics.ExceptionText.Format(e, "SYNTHETIC test=" + name); results.Add(new { name, status = "FAIL", error }); Console.Error.WriteLine(error); } finally { SyntheticFault.Mode = ""; } }
    /// <summary>One synthetic source/asset session with its own diagnostics, face data and material variants.</summary>
    sealed class Run
    {
        /// <summary>Production asset under test; all font-engine dependencies here are explicitly synthetic.</summary>
        internal readonly TaiwanFontAssets Assets;
        /// <summary>Production diagnostics instance used to capture unredacted errors and bounded normal states.</summary>
        internal readonly FontDiagnostics Diagnostics;
        /// <summary>Captured local log records for comparing the conditions, affected targets and preserved errors.</summary>
        internal readonly List<string> Logs = [];
        /// <summary>Installed-font resolver backed by the current disposable SFNT files.</summary>
        internal readonly JhengHeiFontSource Sources;
        /// <summary>Seeds the configured source and optionally primes just the glyphs required by the case.</summary>
        /// <param name="seed">True to prepare the baseline scalars before exercising the caller's case.</param>
        /// <param name="box">True to retain the square glyph; false to mask it in the test faces.</param>
        /// <param name="fontId">The catalog identifier to use for the primary synthetic family.</param>
        /// <remarks>Each run owns its synthetic face bytes and private material ledger. Masking the square glyph affects only this session.</remarks>
        internal Run(bool seed = true, bool box = true, string fontId = "jhenghei-ui")
        {
            Sources = new JhengHeiFontSource(fontDirectory, fontId: fontId);
            Diagnostics = new FontDiagnostics(line =>
            {
                Logs.Add(line);
                if (line.StartsWith("[HF1TW.Failure]", StringComparison.Ordinal)) SyntheticFault.Capture(line);
            })
            { Planned = 122, Installed = 122, StartupFailed = false, LanguageChanges = 0, ProviderPreparations = 0, CorpusSources = 1, CorpusTerms = 1 };
            Assets = (TaiwanFontAssets)RuntimeHelpers.GetUninitializedObject(typeof(TaiwanFontAssets));
            // Initialize only fields of the actual production object. No Ensure / GlyphFont / WarmBatch body is replaced.
            foreach (var f in typeof(TaiwanFontAssets).GetFields(Fields))
            {
                if (f.FieldType.IsValueType) continue;
                object? value = f.Name switch { "otherBytes" or "traceFactory" => null, "<LastFailure>k__BackingField" => null, "sources" => Sources, "reject" => (Action<FontReject>)Diagnostics.Reject, "foundation" => new HashSet<uint>(FontTextPolicy.Foundation()), "warm" => Array.Empty<uint>(), _ => Activator.CreateInstance(f.FieldType)! };
                f.SetValue(Assets, value);
            }
            var ready = (IDictionary)Field(Assets, "ready"); var pages = (IDictionary)Field(Assets, "glyphPages"); var native = (IDictionary)Field(Assets, "native");
            foreach (TaiwanFontWeight w in Enum.GetValues<TaiwanFontWeight>())
            {
                ready.Add(w, new HashSet<uint>()); native.Add(w, new HashSet<uint>()); pages.Add(w, Activator.CreateInstance(pages.GetType().GetGenericArguments()[1])!);
            }
            if (!box) foreach (var f in Enum.GetValues<TaiwanFontWeight>().Select(Sources.PrimaryFace).Distinct()) MaskGlyph(f, 0x25a1);
            if (seed) foreach (var w in Enum.GetValues<TaiwanFontWeight>()) Assert(Assets.Ensure(new uint[] { 32, 95, 0x2026, 0x25a1 }, w), "foundation");
        }
        /// <summary>Requests a regular private root for a fresh synthetic material recipe.</summary>
        /// <returns>A regular private root associated with a newly created fixture material.</returns>
        internal TMP_FontAsset Root() => Assets.Primary(new Material());
    }
    // Only synthetic byte arrays are edited. A cmap offset is not treated as a successful parse.
    /// <summary>Removes one scalar mapping from the test-owned face bytes to exercise the production missing-glyph path.</summary>
    /// <param name="f">The parsed fixture face whose owned synthetic bytes can be changed.</param>
    /// <param name="cp">The scalar whose one-character format-12 group should be made unmapped.</param>
    static void MaskGlyph(InstalledFontFace f, uint cp) { var bytes = f.Bytes; for (int p = 0; p + 12 <= bytes.Length; p++) if (Read32(bytes, p) == cp && Read32(bytes, p + 4) == cp) { Write32(bytes, p + 8, 0); return; } throw new Exception("Synthetic cmap not found"); }
    /// <summary>Reads a big-endian SFNT fixture value for targeted cmap mutations.</summary>
    /// <param name="b">The big-endian fixture buffer.</param>
    /// <param name="p">The offset of the first of four bytes.</param>
    /// <returns>The unsigned 32-bit value at the requested offset.</returns>
    static uint Read32(byte[] b, int p) => (uint)b[p] << 24 | (uint)b[p + 1] << 16 | (uint)b[p + 2] << 8 | b[p + 3];
    /// <summary>Writes an unsigned 16-bit field used by the synthetic font table layout.</summary>
    /// <param name="b">The mutable fixture font bytes.</param>
    /// <param name="p">The destination offset in the buffer.</param>
    /// <param name="v">The value whose low 16 bits are written most-significant byte first.</param>
    static void Write16(byte[] b, int p, int v) { b[p] = (byte)(v >> 8); b[p + 1] = (byte)v; }
    /// <summary>Writes a 32-bit SFNT field while constructing a controlled test font.</summary>
    /// <param name="b">The mutable fixture font bytes.</param>
    /// <param name="p">The destination offset in the buffer.</param>
    /// <param name="v">The unsigned value to encode in big-endian order.</param>
    static void Write32(byte[] b, int p, uint v) { b[p] = (byte)(v >> 24); b[p + 1] = (byte)(v >> 16); b[p + 2] = (byte)(v >> 8); b[p + 3] = (byte)v; }
    /// <summary>Creates minimal SFNT or collection bytes with deliberate family, weight, cmap and optional outline tables.</summary>
    /// <param name="family">The family name for the name-table records.</param>
    /// <param name="style">The face style to encode alongside the family.</param>
    /// <param name="weight">The OS/2 weight class.</param>
    /// <param name="glyphs">The scalar-to-original-glyph map for the format-12 cmap.</param>
    /// <param name="collection">True to wrap the face in a test collection header.</param>
    /// <param name="emptyGlyphs">Glyph indices whose outlines should be explicitly empty, or null to omit the outline tables.</param>
    /// <returns>A minimal font buffer for the production parser, constructed entirely from test inputs.</returns>
    /// <remarks>The name, OS/2 and format-12 cmap tables are read by the production parser. Outline tables are emitted only when the case distinguishes an empty outline from an unsupported outline format.</remarks>
    static byte[] Font(string family, string style, int weight, IEnumerable<(uint Cp, uint Glyph)> glyphs, bool collection, uint[]? emptyGlyphs = null)
    {
        // Encode family and style in the Windows Unicode name-table records read by the production SFNT parser.
        var chars = glyphs.OrderBy(g => g.Cp).ToArray();
        var records = new List<(int Id, int Language, string Text)> { (1, 0x409, family), (2, 0x409, style) };
        if (family == "Iansui") { records.Add((1, 0x404, "\u82ab\u837d")); records.Add((16, 0x409, family)); }
        int start = 6 + 12 * records.Count, pos = start;
        byte[] name = new byte[start + 2 * records.Sum(x => x.Text.Length)];
        Write16(name, 2, records.Count); Write16(name, 4, start);
        for (int i = 0; i < records.Count; i++)
        {
            var x = records[i]; int r = 6 + 12 * i; byte[] text = Encoding.BigEndianUnicode.GetBytes(x.Text);
            Write16(name, r, 3); Write16(name, r + 2, 1); Write16(name, r + 4, x.Language);
            Write16(name, r + 6, x.Id); Write16(name, r + 8, text.Length); Write16(name, r + 10, pos - start);
            text.CopyTo(name, pos); pos += text.Length;
        }
        // Each format-12 group maps one scalar. Supplementary code points therefore exercise the full 32-bit path.
        byte[] cmap = new byte[28 + chars.Length * 12]; Write16(cmap, 2, 1); Write16(cmap, 4, 3); Write16(cmap, 6, 10); Write32(cmap, 8, 12); Write16(cmap, 12, 12); Write32(cmap, 16, (uint)(cmap.Length - 12)); Write32(cmap, 24, (uint)chars.Length);
        for (int i = 0; i < chars.Length; i++) { Write32(cmap, 28 + i * 12, chars[i].Cp); Write32(cmap, 32 + i * 12, chars[i].Cp); Write32(cmap, 36 + i * 12, chars[i].Glyph); }
        var tables = new List<(string Tag, byte[] Data)> { ("name", name), ("OS/2", new byte[8]), ("cmap", cmap) };
        // TrueType outline tables let a mapped-but-empty glyph be distinguished from an unsupported outline format.
        if (emptyGlyphs != null) { int count = checked((int)chars.Max(g => g.Glyph) + 1); var head = new byte[54]; Write16(head, 50, 1); var maxp = new byte[6]; Write16(maxp, 4, count); var loca = new byte[(count + 1) * 4]; var glyf = new byte[count * 10]; for (int i = 0; i <= count; i++) { Write32(loca, i * 4, (uint)(i * 10)); if (i < count) Write16(glyf, i * 10, emptyGlyphs.Contains((uint)i) ? 0 : 1); } tables.AddRange(new[] { ("head", head), ("maxp", maxp), ("loca", loca), ("glyf", glyf) }); }
        // A collection header points to the face offset while table offsets remain relative to these bytes.
        int header = collection ? 20 : 0, tableStart = header + 12 + tables.Count * 16; byte[] bytes = new byte[tableStart + tables.Sum(t => t.Data.Length)];
        if (collection) { Encoding.ASCII.GetBytes("ttcf").CopyTo(bytes, 0); Write32(bytes, 8, 2); Write32(bytes, 12, (uint)header); Write32(bytes, 16, (uint)header); }
        Write32(bytes, header, 0x10000); Write16(bytes, header + 4, tables.Count); int offset = tableStart;
        for (int i = 0; i < tables.Count; i++) { var t = tables[i]; int r = header + 12 + i * 16; Encoding.ASCII.GetBytes(t.Tag).CopyTo(bytes, r); Write32(bytes, r + 8, (uint)offset); Write32(bytes, r + 12, (uint)t.Data.Length); t.Data.CopyTo(bytes, offset); if (t.Tag == "OS/2") Write16(bytes, offset + 4, weight); offset += t.Data.Length; }
        return bytes;
    }
    /// <summary>Writes the case's font inputs beneath the external fixture directory.</summary>
    static void Fixtures()
    {
        Directory.CreateDirectory(fontDirectory); SyntheticFault.FontDirectory = fontDirectory;
        var common = new (uint, uint)[] { (32, 1), (95, 2), (0x2026, 3), (0x25a1, 4), (0x81fa, 5), (65, 6), (0x2c9, 31), (0x247e5, 32), (0x1f3b6, 33) };
        foreach (var f in new[] { ("msjh.ttc", "Regular", 400), ("msjhbd.ttc", "Bold", 700), ("msjhl.ttc", "Light", 290) }) File.WriteAllBytes(Path.Combine(fontDirectory, f.Item1), Font("Microsoft JhengHei UI", f.Item2, f.Item3, common, true));
        foreach (var spec in FontSourceCatalog.All.Where(value => value.Id != "jhenghei-ui"))
            foreach (var weight in Enum.GetValues<TaiwanFontWeight>())
            {
                string file = spec.File(weight); if (file.Length == 0) continue;
                File.WriteAllBytes(Path.Combine(fontDirectory, file), Font(spec.Families[0], spec.Style(weight), weight == TaiwanFontWeight.Bold ? 700 : weight == TaiwanFontWeight.Light ? 300 : 400, common.Where(x => x.Item1 != 0x247e5 && x.Item1 != 0x1f3b6), false));
            }
        // A forbidden family contains this scalar on purpose: it must never be read.
        File.WriteAllBytes(Path.Combine(fontDirectory, "tahoma.ttf"), Font("Tahoma", "Regular", 400, new (uint, uint)[] { (0x378, 99) }, false));
    }
    /// <summary>Performs private glyph lookup using the real asset's source selection and weight routing.</summary>
    /// <param name="r">The session providing the production asset and diagnostics.</param>
    /// <param name="root">The source root material family.</param>
    /// <param name="cp">The original Unicode scalar to resolve.</param>
    /// <param name="weight">The requested font weight.</param>
    /// <returns>The private font verified against the character, glyph, material and atlas lookup results.</returns>
    static TMP_FontAsset Lookup(Run r, TMP_FontAsset root, uint cp, TaiwanFontWeight weight)
    {
        var font = r.Assets.GlyphFont(root, null, cp, weight); Assert(font.characterLookupTable.TryGetValue(cp, out var c), "original scalar lookup missing");
        Assert(c!.unicode == cp && ReferenceEquals(c.textAsset, font) && font.glyphLookupTable.TryGetValue(c.glyphIndex, out var g) && ReferenceEquals(g, c.glyph), "TMP readback");
        Assert(r.Assets.MeshReferenceValid(font, font.material), "atlas/material readback"); return font;
    }
    /// <summary>Checks selected, designated fallback and native glyph recovery for the requested weight.</summary>
    /// <param name="weight">The font weight whose primary, fallback and missing-scalar routes will be checked.</param>
    /// <remarks>Checks that repeated reads of the same mappings do not allocate pages or rasterize again, and that the input UTF-16 sequence survives the fallback selection.</remarks>
    static void Recovery(TaiwanFontWeight weight)
    {
        var r = new Run(fontId: "noto-sans-cjk-tc"); uint[] cps = [0x81fa, 0x247e5, 0x378, 0x31350, 65]; string text = "\u81fa\ud851\udfe5\u0378\ud884\udf50A"; byte[] before = Encoding.Unicode.GetBytes(text);
        Assert(r.Assets.Ensure(cps, weight), "one native scalar must not fail the complete batch"); var root = r.Root();
        foreach (uint cp in cps)
        {
            bool missing = cp == 0x378 || cp == 0x31350; var status = r.Assets.CharacterStatus(cp, weight);
            Assert(status == (missing ? FontGlyphStatus.Native : FontGlyphStatus.Ready), "missing glyph must be distinct from prepared glyph");
            if (missing) { var tables = (IDictionary)Field(r.Assets, "glyphPages"); Assert(!((IDictionary)tables[weight]!).Contains(cp), "native scalar aliased to square"); continue; }
            var font = Lookup(r, root, cp, weight); var c = font.characterLookupTable[cp];
            Assert(c.glyphIndex == (cp == 0x247e5 ? 32 : cp == 65 ? 6 : 5), "primary/fallback index changed");
            Assert(font.faceInfo.familyName == (cp == 0x247e5 ? "Microsoft JhengHei UI" : "Noto Sans CJK TC"), "single scalar fallback changed the whole selected face");
            mappings.Add(new { boundary = "SYNTHETIC TEST ONLY", weight = weight.ToString(), originalScalar = cp, glyph = c.glyphIndex, family = font.faceInfo.familyName, displayScalar = cp });
        }
        int pages = r.Assets.PageCount, objects = ((IList)Field(r.Assets, "owned")).Count, loads = FontEngine.Loads, queries = FontEngine.IndexQueries, rasters = FontEngine.Rasterizations; long bytes = r.Assets.EstimatedBytes;
        for (int i = 0; i < 1000; i++) foreach (uint cp in cps) { var status = r.Assets.CharacterStatus(cp, weight); if (status == FontGlyphStatus.Ready) Lookup(r, root, cp, weight); else Assert(status == FontGlyphStatus.Native, "repeat changed native state"); }
        Assert(pages == r.Assets.PageCount && objects == ((IList)Field(r.Assets, "owned")).Count && bytes == r.Assets.EstimatedBytes && loads == FontEngine.Loads && queries == FontEngine.IndexQueries && rasters == FontEngine.Rasterizations, "cached repeats allocate or rasterize");
        Assert(before.SequenceEqual(Encoding.Unicode.GetBytes(text)), "original UTF16 mutated");
        r.Diagnostics.Snapshot(false, 1, 1, r.Assets); Assert(r.Logs.Any(l => l.Contains("reason=SourceGlyphMissing count=2")) && !r.Diagnostics.Blocked, "native hole count or isolation");
    }
    /// <summary>Runs a mixed-character TMP-lease scenario and verifies exact restoration after disabling the runtime.</summary>
    /// <param name="weight">The requested weight for the mixed native and managed text run.</param>
    /// <remarks>Restoration runs in a finally block even when a mesh assertion fails. The simulated mesh can validate references but cannot establish that Unity rendered pixels.</remarks>
    static void Adapter(TaiwanFontWeight weight)
    {
        var r = new Run(fontId: "noto-sans-cjk-tc"); var runtime = new TaiwanFontRuntime { Diagnostics = r.Diagnostics, SelectedFontId = "noto-sans-cjk-tc" }; var adapter = new TmpFontAdapter(runtime, r.Assets, r.Diagnostics);
        var original = OriginalFont(); var label = new TMP_Text { font = original, text = "SYNTHETIC TEST ONLY \u81fa\ud851\udfe5\u0378" }; string before = label.text;
        try
        {
            adapter.Apply(label); var leaseFont = label.font; Assert(adapter.Count == 1 && r.Assets.Owns(leaseFont), "bind"); var chars = new List<TMP_CharacterInfo>(); var meshes = new List<TMP_MeshInfo>();
            foreach (uint cp in new uint[] { 0x81fa, 0x247e5, 0x378, 0x31350, 65 })
            {
                var font = leaseFont; var w = weight == TaiwanFontWeight.Light ? FontWeight.Light : weight == TaiwanFontWeight.Bold ? FontWeight.Bold : FontWeight.Regular; adapter.Character(label, cp, ref font, FontStyles.Normal, ref w);
                Assert(runtime.Active && runtime.Failures == 0 && adapter.Count == 1 && ReferenceEquals(label.font, leaseFont), "single missing scalar revoked lease");
                TMP_Character c; if (cp == 0x378 || cp == 0x31350) { Assert(ReferenceEquals(font, original), "native scalar did not use exact original lookup"); c = new TMP_Character(cp, original, new UnityEngine.TextCore.Glyph(101)); } else { Assert(font.characterLookupTable.TryGetValue(cp, out c!), "owned glyph missing"); }
                meshes.Add(new() { material = font.material }); chars.Add(new() { isVisible = true, textElement = c, fontAsset = font, materialReferenceIndex = meshes.Count - 1 });
            }
            label.textInfo = new() { characterCount = chars.Count, characterInfo = chars.ToArray(), meshInfo = meshes.ToArray() }; Assert(adapter.Mesh(label), "mixed selected/JhengHei/native mesh rejected");
            r.Assets.AddFoundation(new uint[] { 0x81fa, 0x247e5, 0x378, 0x31350 }); int batches = 0; while (!r.Assets.FoundationReady && batches++ < 1000) Assert(r.Assets.WarmBatch(), "native lookup falsely blocked warming"); Assert(r.Assets.FoundationReady && batches < 1000, "warm progress");
            r.Diagnostics.State("Armed"); r.Diagnostics.Snapshot(true, adapter.Count, 1, r.Assets); Assert(label.text == before && runtime.Failures == 0 && r.Logs.Any(l => l.Contains("meshObserved=1")) && !r.Logs.Any(l => l.Contains("CoverageBlocked")), "mesh/text/isolation");
            File.WriteAllLines(Path.Combine(evidence, "recovered-" + weight + ".synthetic.log"), r.Logs); var icon = leaseFont; var regular = FontWeight.Regular; adapter.Character(label, 0xe001, ref icon, FontStyles.Normal, ref regular); Assert(ReferenceEquals(icon, original), "PUA original route");
        }
        finally { runtime.Active = false; adapter.RestoreAll(); Assert(adapter.Count == 0 && ReferenceEquals(label.font, original), "exact restore"); }
    }
    /// <summary>Collects isolated results and returns failure when any actual source or adapter assertion fails.</summary>
    /// <param name="args">The external fixture font directory and evidence directory, in that order.</param>
    /// <returns>Zero if all cases passed; otherwise a nonzero test failure status.</returns>
    static int Main(string[] args)
    {
        HF1TW.Core.DebugSafeException.LocalSink = value => SyntheticFault.Capture((string)value);
        fontDirectory = args[0]; evidence = args[1]; Directory.CreateDirectory(evidence); Fixtures();
        LifecycleCases();
        RepairCases();
        PlayerRequestCases();
        WorkshopEventCases();
        foreach (var w in Enum.GetValues<TaiwanFontWeight>()) { var weight = w; Case("SYNTHETIC/primary fallback missing BMP and non-BMP mapping/" + w, () => Recovery(weight)); Case("SYNTHETIC/real adapter retains lease warm mesh and original UTF16/" + w, () => Adapter(weight)); }
        Case("SYNTHETIC/PUA invisible control surrogate and markup filtering", () => { var r = new Run(); int count = r.Assets.GlyphCount; Assert(r.Assets.Ensure(new uint[] { 0xe001, 0xf0001, 0xd800, 0x110000, 0, 0x200b, 0xfe0f }, TaiwanFontWeight.Regular) && count == r.Assets.GlyphCount, "filtered scalar"); Assert(FontTextPolicy.Scalars("<b>\u81fa</b><sprite=0>\ud800\u200b", true).SequenceEqual(new uint[] { 0x81fa }), "markup"); });
        Case("SYNTHETIC/no square is required for unrelated missing scalar or successful installed Regular", () => { var r = new Run(seed: false, box: false); Assert(r.Assets.Ensure(new uint[] { 0x378, 0x25a1, 0x81fa }, TaiwanFontWeight.Regular), "native holes blocked valid text"); Assert(r.Assets.CharacterStatus(0x378, TaiwanFontWeight.Regular) == FontGlyphStatus.Native && r.Assets.CharacterStatus(0x25a1, TaiwanFontWeight.Regular) == FontGlyphStatus.Native && r.Assets.EnsureCharacter(0x81fa, TaiwanFontWeight.Regular), "native path or real glyph misreported"); }); Fixtures();
        foreach (var pair in new[] { ("Index", "NativeCmapReadback"), ("Cmap", "NativeCmapReadback"), ("Load", "FontFaceLoad"), ("Face", "FontEngineFaceReadback"), ("Pack", "GlyphCannotFitEmptyPage"), ("Pixels", "GlyphAtlasInkMissing"), ("Rectangle", "AtlasRectangle"), ("Empty", "VisibleGlyphEmpty") }) { var f = pair; Case("SYNTHETIC/unrecoverable engine / atlas failure/" + f.Item1, () => { var r = new Run(); int before = SyntheticFault.Errors.Count; SyntheticFault.Mode = f.Item1; Assert(!r.Assets.Ensure(new uint[] { 0x247e5 }, TaiwanFontWeight.Regular), "real failure swallowed"); Assert(SyntheticFault.Errors.Skip(before).Any(e => e.Contains(f.Item2)), "original cause missing"); if (f.Item1 == "Pixels") Assert(SyntheticFault.Errors.Skip(before).Any(e => e.Contains("source.path") && e.Contains("atlas.format") && e.Contains("positiveAlpha=0") && e.Contains("PrivateGlyphAtlas") && e.Contains(fontDirectory)), "ink failure context lost before final diagnostic"); }); }
        Case("SYNTHETIC/Resolve parser exception is never a missing-glyph alias", () => { var r = new Run(); var f = r.Sources.Primary.Single(f => f.Face.Style == "Regular"); ((List<int>)Field(f.Face, "maps")).Clear(); ((List<int>)Field(f.Face, "maps")).Add(f.Bytes.Length); int before = SyntheticFault.Errors.Count; Assert(!r.Assets.Ensure(new uint[] { 0x378 }, TaiwanFontWeight.Regular), "parser swallowed"); Assert(SyntheticFault.Errors.Skip(before).Any(e => e.Contains("SfntBounds")), "parser cause lost"); });
        Case("SYNTHETIC/AtlasBudget remains enforced for a genuinely new fallback page", () => { var r = new Run(fontId: "noto-sans-cjk-tc"); Set(r.Assets, "<AtlasBytes>k__BackingField", FontTextPolicy.AtlasByteBudget); Assert(!r.Assets.Ensure(new uint[] { 0x247e5 }, TaiwanFontWeight.Regular), "new fallback atlas budget ignored"); Assert(r.Diagnostics.FirstReject == FontReject.AtlasBudget, "budget classification"); });
        Case("SYNTHETIC/other retained source budget rejects only new allocation", () => { var r = new Run(fontId: "noto-sans-cjk-tc"); Assert(r.Assets.EnsureCharacter(0x81fa, TaiwanFontWeight.Regular), "primary preparation"); Set(r.Assets, "otherBytes", (Func<long>)(() => FontTextPolicy.AtlasByteBudget)); Assert(!r.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular) && r.Assets.EnsureCharacter(0x81fa, TaiwanFontWeight.Regular), "budget removed a ready glyph or admitted new atlas"); });
        Case("SYNTHETIC/TMP lookup corruption remains visible", () => { var r = new Run(); var root = r.Root(); Assert(r.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular), "prepare real glyph"); SyntheticFault.Mode = "Lookup"; try { r.Assets.GlyphFont(root, null, 0x247e5, TaiwanFontWeight.Regular); throw new Exception("lookup accepted"); } catch (InvalidOperationException e) when (e.Message == "TmpLookupReadback") { HF1TW.Core.DebugSafeException.ReportLocal(e, "SYNTHETIC.TmpLookupReadback"); } });
        Case("SYNTHETIC/TMP glyph lookup corruption remains visible", () => { var r = new Run(); var root = r.Root(); Assert(r.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular), "prepare real glyph"); SyntheticFault.Mode = "GlyphLookup"; try { r.Assets.GlyphFont(root, null, 0x247e5, TaiwanFontWeight.Regular); throw new Exception("glyph lookup accepted"); } catch (InvalidOperationException e) when (e.Message == "TmpLookupReadback") { HF1TW.Core.DebugSafeException.ReportLocal(e, "SYNTHETIC.GlyphLookupReadback"); } });
        Case("SYNTHETIC/font table budget applies to recovered character demand", () => { var r = new Run(); var root = r.Root(); Assert(r.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular), "prepare real glyph"); Set(r.Assets, "variantBytes", FontTextPolicy.AtlasByteBudget); try { r.Assets.GlyphFont(root, null, 0x247e5, TaiwanFontWeight.Regular); throw new Exception("table budget accepted"); } catch (InvalidOperationException e) when (e.Message == "FontTableBudget") { HF1TW.Core.DebugSafeException.ReportLocal(e, "SYNTHETIC.FontTableBudget"); } });
        Case("SYNTHETIC/registered JhengHei fallback failure preserves root and cannot become ordinary native miss", () => { string path = Path.Combine(fontDirectory, "msjh.ttc"); byte[] saved = File.ReadAllBytes(path); try { File.Delete(path); var r = new Run(fontId: "noto-sans-cjk-tc"); Set(r.Assets, "sources", new JhengHeiFontSource(fontDirectory, _ => throw new IOException("SYNTHETIC registered source root"), "noto-sans-cjk-tc")); int before = SyntheticFault.Errors.Count; Assert(!r.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular), "source exception accepted"); Assert(SyntheticFault.Errors.Skip(before).Any(e => e.Contains("SYNTHETIC registered source root")), "root lost"); } finally { File.WriteAllBytes(path, saved); } });
        Case("SYNTHETIC/rich-text material recipes keep separate private variants on the same square atlas", () => { var r = new Run(); var root = r.Root(); Assert(r.Assets.EnsureCharacter(0x247e5, TaiwanFontWeight.Regular), "prepare real glyph"); var plain = Lookup(r, root, 0x247e5, TaiwanFontWeight.Regular); var custom = new Material(root.material) { renderQueue = 42, shaderKeywords = ["SYNTHETIC_OUTLINE"] }; var styled = r.Assets.GlyphFont(root, custom, 0x247e5, TaiwanFontWeight.Regular); Assert(!ReferenceEquals(styled, plain) && !ReferenceEquals(styled.material, plain.material) && ReferenceEquals(styled.atlasTexture, plain.atlasTexture) && ReferenceEquals(styled.characterLookupTable[0x247e5].glyph, plain.characterLookupTable[0x247e5].glyph) && styled.material.renderQueue == 42 && styled.material.shaderKeywords.SequenceEqual(custom.shaderKeywords), "material recipe / atlas"); int objects = ((IList)Field(r.Assets, "owned")).Count; for (int i = 0; i < 1000; i++) Assert(ReferenceEquals(styled, r.Assets.GlyphFont(root, custom, 0x247e5, TaiwanFontWeight.Regular)), "recipe cache"); Assert(objects == ((IList)Field(r.Assets, "owned")).Count, "material accumulation"); });
        Case("SYNTHETIC/literal U25A1 remains a real scalar and no other scalar aliases its glyph", () => { var r = new Run(); var root = r.Root(); Assert(r.Assets.EnsureCharacter(0x25a1, TaiwanFontWeight.Regular), "literal square removed"); var real = Lookup(r, root, 0x25a1, TaiwanFontWeight.Regular).characterLookupTable[0x25a1]; Assert(real.unicode == 0x25a1 && real.glyphIndex == 4 && r.Assets.CharacterStatus(0x378, TaiwanFontWeight.Regular) == FontGlyphStatus.Native, "literal or native contract"); });
        Case("SYNTHETIC/cleanup failure retains original error and ledger", () => { var r = new Run(); int before = SyntheticFault.Errors.Count; SyntheticFault.Mode = "Destroy"; try { r.Assets.DestroyUnpublished(); throw new Exception("cleanup accepted"); } catch (AggregateException e) { Assert(e.InnerExceptions.All(e => e.Message == "SYNTHETIC Destroy root") && SyntheticFault.Errors.Count > before && ((IList)Field(r.Assets, "owned")).Count > 0, "cleanup cause / ledger"); } });
        File.WriteAllText(Path.Combine(evidence, "synthetic-results.json"), JsonSerializer.Serialize(new { boundary = "SYNTHETIC TEST ONLY; real product assets / adapter / parser / diagnostics methods; dependency doubles; UNITY NOT_EXECUTED", total = results.Count, passed = results.Count - failed, failed, results, mappings }, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllLines(Path.Combine(evidence, "injected-errors.original.log"), SyntheticFault.Errors); Console.WriteLine($"Synthetic total={results.Count} failed={failed}"); return failed == 0 ? 0 : 1;
    }
}
