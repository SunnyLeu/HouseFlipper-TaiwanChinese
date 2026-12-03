using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace HF1TW.Plugin
{
    // Read-only SFNT/cmap reader. No platform rasterizer, font copy or text export.
    /// <summary>Reads names, weight, cmap and available outline information from one bounds-checked SFNT face.</summary>
    internal sealed class SfntFace
    {
        /// <summary>Actual installed file bytes whose offsets are checked before SFNT table reads.</summary>
        private readonly byte[] bytes;
        /// <summary>Offsets of supported Unicode cmap subtables in this face.</summary>
        private readonly List<int> maps = new List<int>();
        /// <summary>Offsets and dimensions of TrueType glyph/outline tables for this face.</summary>
        private readonly int glyphTable = -1, glyphTableSize, locations = -1, locationFormat, glyphCount;
        /// <summary>Native and typographic family/style names decoded from the current face's name tables.</summary>
        internal readonly string Family, Style, LegacyFamily, LegacyStyle;
        /// <summary>Localized family records belonging only to this parsed face, for exact legacy OS-name lookup.</summary>
        internal readonly string[] FamilyAliases;
        /// <summary>Collection face index and observed weight used for exact installed identity checks.</summary>
        internal readonly int Index, Weight;
        /// <summary>Parses one SFNT face from the installed file and validates the table ranges used for identity and mapping.</summary>
        /// <param name="bytes">Original SFNT or collection bytes read from the installed file.</param>
        /// <param name="index">Zero-based face index in the supplied font file.</param>
        /// <exception cref="System.IO.InvalidDataException">The selected face, table range, supported cmap or required SFNT metadata is invalid.</exception>
        internal SfntFace(byte[] bytes, int index)
        {
            this.bytes = bytes; Index = index;
            int face = Tag(0) == "ttcf" ? Checked(U32(12 + index * 4)) : index == 0 ? 0 : throw new InvalidDataException("FaceIndex");
            if (Tag(0) == "ttcf" && (index < 0 || index >= U32(8))) throw new InvalidDataException("FaceIndex");
            var tables = new Dictionary<string, int>(StringComparer.Ordinal);
            int count = U16(face + 4); if (count > 256) throw new InvalidDataException("SfntTables");
            for (int i = 0; i < count; i++) { int p = face + 12 + i * 16, start = Checked(U32(p + 8)), size = Checked(U32(p + 12)); Range(start, size); tables.Add(Tag(p), start); }
            int names = tables["name"], nameCount = U16(names + 2), storage = names + U16(names + 4);
            int nameSize = 0;
            for (int i = 0; i < count; i++) if (Tag(face + 12 + i * 16) == "name") nameSize = Checked(U32(face + 24 + i * 16));
            var familyNames = new List<string>();
            string Name(int kind)
            {
                string best = ""; int score = -1;
                for (int i = 0; i < nameCount; i++)
                {
                    int p = names + 6 + i * 12, platform = U16(p), language = U16(p + 4);
                    if ((platform != 0 && platform != 3) || U16(p + 6) != kind) continue;
                    int rank = (platform == 3 ? 2 : 0) + (language == 0x409 ? 1 : 0);
                    bool family = kind == 1 || kind == 16;
                    int offset = storage + U16(p + 10), length = U16(p + 8);
                    // Preserve selection of the primary name. Optional localized records must fit this
                    // face's own name table and cannot borrow data from an adjacent collection face.
                    bool fits = p + 12 <= names + nameSize && offset >= storage && length % 2 == 0 && (long)offset + length <= (long)names + nameSize;
                    if (rank <= score && (!family || !fits)) continue;
                    Range(offset, length);
                    string value = Encoding.BigEndianUnicode.GetString(bytes, offset, length);
                    if (family && fits && value.Length != 0 && !familyNames.Contains(value)) familyNames.Add(value);
                    if (rank > score) { best = value; score = rank; }
                }
                return best;
            }
            LegacyFamily = Name(1); LegacyStyle = Name(2);
            Family = Name(16); if (Family.Length == 0) Family = LegacyFamily;
            // Prefer the canonical spelling only if this face contained a valid local record
            // for it. Other font consumers retain their established primary-name interpretation.
            FamilyAliases = new[] { LegacyFamily, Family }.Where(familyNames.Contains).Concat(familyNames).Distinct(StringComparer.Ordinal).ToArray();
            Style = Name(17); if (Style.Length == 0) Style = LegacyStyle;
            Weight = tables.TryGetValue("OS/2", out int os2) ? U16(os2 + 4) : 0;
            if (tables.TryGetValue("glyf", out int glyf) && tables.TryGetValue("loca", out int loca))
            {
                glyphTable = glyf; locations = loca; locationFormat = U16(tables["head"] + 50); glyphCount = U16(tables["maxp"] + 4);
                if (locationFormat != 0 && locationFormat != 1) throw new InvalidDataException("SfntLocationFormat");
                for (int i = 0; i < count; i++) if (Tag(face + 12 + i * 16) == "glyf") glyphTableSize = Checked(U32(face + 12 + i * 16 + 12));
                Range(locations, checked((glyphCount + 1) * (locationFormat == 0 ? 2 : 4)));
            }
            int cmap = tables["cmap"], mapCount = U16(cmap + 2);
            for (int i = 0; i < mapCount; i++)
            {
                int p = cmap + 4 + i * 8, platform = U16(p), encoding = U16(p + 2), start = cmap + Checked(U32(p + 4));
                if ((platform == 0 || platform == 3 && (encoding == 1 || encoding == 10)) && (U16(start) == 4 || U16(start) == 12))
                { Range(start, U16(start) == 12 ? Checked(U32(start + 4)) : U16(start + 2)); if (!maps.Contains(start)) maps.Add(start); }
            }
            if (maps.Count == 0) throw new InvalidDataException("UnicodeCmapMissing");
            maps.Sort((left, right) => U16(right).CompareTo(U16(left)));
        }
        /// <summary>Determines whether the bytes are a single font or a collection and reads its supported face count.</summary>
        /// <param name="value">SFNT header bytes to inspect for a TrueType collection signature.</param>
        /// <returns>One for a single face or the face count from the collection header.</returns>
        internal static int FaceCount(byte[] value) => value.Length >= 12 && Encoding.ASCII.GetString(value, 0, 4) == "ttcf" ? checked((int)((uint)value[8] << 24 | (uint)value[9] << 16 | (uint)value[10] << 8 | value[11])) : 1;
        /// <summary>Converts a font-table offset to a managed array index with overflow protection.</summary>
        /// <param name="value">Unsigned table offset to convert into an array index.</param>
        /// <returns>Managed array offset after checking its integer range.</returns>
        private static int Checked(uint value) => checked((int)value);
        /// <summary>Validates a requested byte interval before consulting a font table.</summary>
        /// <param name="start">Byte offset into the face's verified SFNT data.</param>
        /// <param name="count">Number of consecutive bytes required by the table reader.</param>
        /// <exception cref="System.IO.InvalidDataException">The requested interval falls outside the supplied SFNT bytes.</exception>
        private void Range(int start, int count) { if (start < 0 || count < 0 || start > bytes.Length - count) throw new InvalidDataException("SfntBounds"); }
        /// <summary>Reads an unsigned big-endian 16-bit field from a validated table range.</summary>
        /// <param name="p">Byte offset into the face's verified SFNT data.</param>
        /// <returns>Unsigned 16-bit value at the supplied big-endian table offset.</returns>
        private ushort U16(int p) { Range(p, 2); return (ushort)(bytes[p] << 8 | bytes[p + 1]); }
        /// <summary>Reads an unsigned big-endian 32-bit field from a validated table range.</summary>
        /// <param name="p">Byte offset into the face's verified SFNT data.</param>
        /// <returns>Unsigned 32-bit value at the supplied big-endian table offset.</returns>
        private uint U32(int p) { Range(p, 4); return (uint)bytes[p] << 24 | (uint)bytes[p + 1] << 16 | (uint)bytes[p + 2] << 8 | bytes[p + 3]; }
        /// <summary>Reads a four-byte SFNT table identifier.</summary>
        /// <param name="p">Byte offset into the face's verified SFNT data.</param>
        /// <returns>Four-character SFNT table tag.</returns>
        private string Tag(int p) { Range(p, 4); return Encoding.ASCII.GetString(bytes, p, 4); }
        /// <summary>Reports known TrueType glyph outline presence; unsupported outline formats remain unknown.</summary>
        /// <param name="glyph">Native glyph index within the verified source face.</param>
        /// <returns>True or false when outline extent can be established; null when this font has no supported outline information.</returns>
        /// <exception cref="System.IO.InvalidDataException">The glyph index, outline range or glyph header falls outside its table.</exception>
        internal bool? HasOutline(uint glyph)
        {
            // CFF/unknown outlines remain subject to the native rasterizer checks.
            if (glyphTable < 0 || locations < 0) return null;
            if (glyph >= glyphCount) throw new InvalidDataException("SfntGlyphIndex");
            int slot = checked(locations + (int)glyph * (locationFormat == 0 ? 2 : 4));
            int start = locationFormat == 0 ? U16(slot) * 2 : Checked(U32(slot));
            int end = locationFormat == 0 ? U16(slot + 2) * 2 : Checked(U32(slot + 4));
            if (start < 0 || end < start || end > glyphTableSize) throw new InvalidDataException("SfntGlyphBounds");
            if (start == end) return false;
            if (end - start < 10) throw new InvalidDataException("SfntGlyphHeader");
            return unchecked((short)U16(glyphTable + start)) != 0;
        }
        /// <summary>Maps a Unicode scalar through a supported cmap table and returns the actual glyph identifier.</summary>
        /// <param name="cp">Unicode scalar being considered for preparation or native fallback.</param>
        /// <returns>Native glyph index returned by the supported cmap, or zero for a missing mapping.</returns>
        internal uint Glyph(uint cp)
        {
            if (!FontTextPolicy.Scalar(cp)) return 0;
            foreach (int t in maps)
            {
                if (U16(t) == 12)
                {
                    int low = 0, high = Checked(U32(t + 12)) - 1;
                    while (low <= high)
                    {
                        int middle = low + (high - low) / 2, p = t + 16 + middle * 12;
                        uint first = U32(p), last = U32(p + 4);
                        if (cp < first) high = middle - 1; else if (cp > last) low = middle + 1; else return U32(p + 8) + cp - first;
                    }
                }
                else if (cp <= 0xffff)
                {
                    int count = U16(t + 6) / 2, ends = t + 14, starts = ends + count * 2 + 2, deltas = starts + count * 2, ranges = deltas + count * 2;
                    for (int i = 0; i < count; i++)
                    {
                        if (cp > U16(ends + i * 2)) continue;
                        if (cp < U16(starts + i * 2)) break;
                        int offset = U16(ranges + i * 2), delta = U16(deltas + i * 2);
                        if (offset == 0) return (cp + (uint)delta) & 0xffff;
                        uint glyph = U16(ranges + i * 2 + offset + checked((int)(cp - U16(starts + i * 2))) * 2);
                        return glyph == 0 ? 0 : (glyph + (uint)delta) & 0xffff;
                    }
                }
            }
            return 0;
        }
    }

    /// <summary>One observed installed font file and face, its digest, path and lookup provenance.</summary>
    internal sealed class InstalledFontFace
    {
        /// <summary>Verified local font bytes retained for cmap and contour lookup.</summary>
        internal readonly byte[] Bytes;
        /// <summary>Parsed SFNT metadata of the selected collection entry.</summary>
        internal readonly SfntFace Face;
        /// <summary>Observed source digest, native filename/path and installation lookup mechanism.</summary>
        internal readonly string Sha256, FileName, SourcePath, Resolution;
        /// <summary>Matches the Windows path, actual file contents and collection entry.
        /// Parsed family/style and glyph data are derived from those exact bytes.</summary>
        internal bool SameFace(InstalledFontFace other) => Face.Index == other.Face.Index &&
            string.Equals(SourcePath, other.SourcePath, StringComparison.OrdinalIgnoreCase) && Sha256 == other.Sha256;
        /// <summary>Binds the observed source bytes, face index, file and SHA to their parsed font metadata.</summary>
        /// <param name="bytes">Original SFNT or collection bytes read from the installed file.</param>
        /// <param name="file">Observed font file name or absolute path used for source provenance.</param>
        /// <param name="face">Zero-based collection face to parse.</param>
        /// <param name="sha256">Previously observed digest of the supplied bytes, if available.</param>
        /// <param name="resolution">Mechanism that located the native font file.</param>
        internal InstalledFontFace(byte[] bytes, string file, int face, string? sha256 = null, string resolution = "ExplicitSource")
        {
            Bytes = bytes; FileName = Path.GetFileName(file); SourcePath = Path.IsPathRooted(file) ? Path.GetFullPath(file) : "unknown: caller supplied filename only"; Face = new SfntFace(bytes, face); Resolution = resolution;
            if (sha256 != null) Sha256 = sha256;
            else using (var hash = SHA256.Create()) Sha256 = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }

    /// <summary>The installed-font lookup returned no location for a permitted family and style.</summary>
    internal sealed class FontNotInstalledException : FileNotFoundException
    {
        /// <summary>Distinguishes an expected negative lookup from a path that the operating system already identified.</summary>
        /// <param name="id">Stable selection ID of the family for which no installed location was found.</param>
        /// <param name="style">Requested style with no matching installed source.</param>
        /// <param name="attemptedPath">Conventional local filename tried when the registered lookup supplied no location.</param>
        internal FontNotInstalledException(string id, string style, string? attemptedPath = null) : base("FontSourceNotInstalled:" + id + "/" + style, attemptedPath) { }
    }

    /// <summary>Every matching registration identified a path for which the operating system reported a missing file or directory.</summary>
    /// <remarks>Each inner exception is the original file or directory failure from its candidate. Other read or identity failures use the ordinary aggregate rejection.</remarks>
    internal sealed class MissingRegisteredFontFilesException : AggregateException
    {
        /// <summary>Retains every observed candidate failure for the requested family and style.</summary>
        /// <param name="message">The requested family and style whose registered files were unavailable.</param>
        /// <param name="failures">Original operating-system exceptions with registration context attached.</param>
        internal MissingRegisteredFontFilesException(string message, IEnumerable<Exception> failures) : base(message, failures) { }
    }

    /// <summary>Resolves allowed selected fonts and the local JhengHei UI fallback without installing fonts.</summary>
    internal sealed class JhengHeiFontSource
    {
        /// <summary>Shares the exact same loaded file bytes across multiple faces in a collection.</summary>
        private readonly Dictionary<string, byte[]> files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Successfully resolved native face for each supported weight.</summary>
        private readonly Dictionary<TaiwanFontWeight, InstalledFontFace> primary = new Dictionary<TaiwanFontWeight, InstalledFontFace>();
        /// <summary>Root used for installed font file lookup.</summary>
        private readonly string directory;
        /// <summary>Allowed families, filenames and styles of the selected player source.</summary>
        private readonly FontSourceDefinition definition;
        /// <summary>Optional direct installed-file resolver for the selected family.</summary>
        private readonly Func<string, string?>? registeredPath;
        /// <summary>Native family/style lookup that also returns the collection face index.</summary>
        private readonly Func<string, string, InstalledFontLocation?>? installedFace;
        /// <summary>Lazily prepared JhengHei UI resolver for glyphs missing from the player-selected source.</summary>
        private JhengHeiFontSource? fallback;
        /// <summary>Original failure from attempting to open the permitted fallback source.</summary>
        private Exception? fallbackFailure;
        /// <summary>Prevents repeated disk/registry probing of the same missing fallback.</summary>
        private bool fallbackTried;
        /// <summary>Combined loaded installed-source bytes considered by the shared resource budget.</summary>
        internal long ByteCount { get; private set; }
        /// <summary>Distinct prepared primary faces, excluding duplicates after a Regular fallback.</summary>
        internal IEnumerable<InstalledFontFace> Primary => primary.Values.Distinct();
        /// <summary>Stable source ID used by player preferences and diagnostic records.</summary>
        internal string FontId => definition.Id;
        /// <summary>Resolves the selected allowed family and its designated local fallback using the available installed-font lookup.</summary>
        /// <param name="installedDirectory">Directory for conventional installed-font file lookup.</param>
        /// <param name="registeredPath">Optional lookup for the registered file of a named family.</param>
        /// <param name="fontId">Stable ordinal identifier of the selected installed font.</param>
        /// <param name="installedFace">Native family/style resolver returning the observed file and collection index.</param>
        /// <exception cref="System.IO.InvalidDataException">The source ID or selected Regular face does not satisfy the catalog contract.</exception>
        /// <exception cref="System.IO.IOException">A located Regular font file cannot be opened or read.</exception>
        internal JhengHeiFontSource(string installedDirectory, Func<string, string?>? registeredPath = null, string fontId = FontSourceCatalog.JhengHeiUiId, Func<string, string, InstalledFontLocation?>? installedFace = null)
        {
            directory = Path.GetFullPath(installedDirectory); this.registeredPath = registeredPath; this.installedFace = installedFace;
            definition = FontSourceCatalog.Find(fontId) ?? throw new InvalidDataException("FontSourceNotImplemented:" + fontId);
            primary.Add(TaiwanFontWeight.Regular, Open(TaiwanFontWeight.Regular));
        }
        /// <summary>Loads the requested weight's registered font file and verifies exact SFNT identity.</summary>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>Parsed local face with exact installed file, face index and identity provenance.</returns>
        /// <remarks>A negative family lookup has no located file. After the engine or registry supplies a location, preserve the native read failure and its complete source context.</remarks>
        /// <exception cref="FontNotInstalledException">The lookup found no installed location for the requested family/style.</exception>
        /// <exception cref="System.IO.IOException">The located file disappeared, could not be read, or violates the local path/size contract.</exception>
        /// <exception cref="System.IO.InvalidDataException">Face metadata does not match the selected catalog entry.</exception>
        /// <exception cref="System.AggregateException">The registry lookup identified candidates but none supplied the requested face. The original candidate exceptions distinguish missing paths from other failures.</exception>
        private InstalledFontFace Open(TaiwanFontWeight weight)
        {
            string file = definition.File(weight), style = definition.Style(weight);
            if (file.Length == 0) return primary[TaiwanFontWeight.Regular];
            InstalledFontLocation? location = null;
            if (installedFace != null)
            {
                try
                {
                    foreach (string family in definition.Families)
                    {
                        foreach (string lookup in FontSourceCatalog.LookupFamilies(family, style))
                        {
                            location = installedFace(lookup, style) ?? (lookup == family ? null : installedFace(lookup, "Regular"));
                            if (location != null) break;
                        }
                        if (location != null) break;
                    }
                }
                catch (AggregateException error)
                {
                    error.Data["fontId"] = definition.Id; error.Data["requested.weight"] = weight;
                    error.Data["operation"] = "Locate installed family/style";
                    throw;
                }
                if (location == null) throw new FontNotInstalledException(definition.Id, style);
            }
            else
            {
                string path = Path.Combine(directory, file);
                if (!File.Exists(path)) path = registeredPath?.Invoke(definition.Families[0]) ?? throw new FontNotInstalledException(definition.Id, style, path);
                location = new InstalledFontLocation(path, definition.Id == FontSourceCatalog.JhengHeiUiId ? 1 : 0);
            }
            string full = Path.GetFullPath(location.Path);
            if (!files.TryGetValue(full, out var bytes))
            {
                try
                {
                    // Read native attributes directly. FileInfo.Exists would discard the
                    // operating-system failure for a path supplied by the installed-face lookup.
                    if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new IOException("FontSourceReparsePoint:" + full);
                    long length = new FileInfo(full).Length;
                    if (length <= 0 || length > FontTextPolicy.FontByteBudget - ByteCount)
                    { var error = new InvalidDataException("FontSourceByteBudgetOrEmpty"); error.Data["observed.bytes"] = length; error.Data["expected.maximumAdditionalBytes"] = FontTextPolicy.FontByteBudget - ByteCount; throw error; }
                    bytes = File.ReadAllBytes(full); if (bytes.LongLength != length) throw new InvalidDataException("FontSourceChanged:" + full);
                }
                catch (Exception error)
                {
                    error.Data["source.path"] = full; error.Data["source.resolution"] = location.Resolution;
                    error.Data["source.faceIndex"] = location.FaceIndex; error.Data["fontId"] = definition.Id;
                    error.Data["requested.weight"] = weight; error.Data["operation"] = "Read located installed font";
                    if (error is FileNotFoundException missing) error.Data["FileName"] = missing.FileName;
                    throw;
                }
                files.Add(full, bytes); ByteCount += bytes.Length;
            }
            var face = new InstalledFontFace(bytes, full, location.FaceIndex, resolution: location.Resolution);
            if (!definition.Matches(face.Face, weight))
            {
                var error = new InvalidDataException("InstalledFontFaceIdentity"); error.Data["fontId"] = definition.Id; error.Data["source.path"] = full;
                error.Data["expected"] = string.Join("|", definition.Families) + "/" + style; error.Data["observed"] = face.Face.Family + "/" + face.Face.Style + "/" + face.Face.Weight + "/face" + face.Face.Index; throw error;
            }
            return face;
        }
        /// <summary>Returns a compatible installed face or the actual Regular face when an optional weight is unavailable.</summary>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>Verified requested face, or the actual Regular face for an unavailable optional weight.</returns>
        /// <remarks>Only the first attempt for each optional weight opens the file. A missing or invalid optional face retains Regular and records the original failure when a location was known.</remarks>
        internal InstalledFontFace PrimaryFace(TaiwanFontWeight weight)
        {
            if (primary.TryGetValue(weight, out var existing)) return existing;
            InstalledFontFace face;
            try { face = Open(weight); }
            catch (FontNotInstalledException) { face = primary[TaiwanFontWeight.Regular]; }
            catch (Exception error)
            {
                error.Data["fontId"] = definition.Id; error.Data["requested.weight"] = weight; error.Data["outcome"] = "Optional face unavailable; actual Regular retained";
                HF1TW.Core.DebugSafeException.ReportLocal(error, "FontSource.OptionalFace"); face = primary[TaiwanFontWeight.Regular];
            }
            primary.Add(weight, face); return face;
        }
        /// <summary>Returns the selected weight's already-prepared face or the ready Regular face without reopening files.</summary>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>Already prepared face for this weight, otherwise the verified Regular face.</returns>
        internal InstalledFontFace PreparedFace(TaiwanFontWeight weight) => primary.TryGetValue(weight, out var face) ? face : primary[TaiwanFontWeight.Regular];
        /// <summary>Requires a real mapped glyph and excludes known empty outlines for visible characters.</summary>
        /// <param name="face">Installed face whose cmap and outline tables supply glyph coverage.</param>
        /// <param name="cp">Unicode scalar being considered for preparation or native fallback.</param>
        /// <returns>True when the face maps the scalar to a usable glyph under the outline policy.</returns>
        private static bool Usable(InstalledFontFace face, uint cp)
        {
            uint glyph = face.Face.Glyph(cp); bool needsInk = !(cp <= 0xffff && char.IsWhiteSpace((char)cp));
            return glyph != 0 && (!needsInk || face.Face.HasOutline(glyph) != false);
        }
        /// <summary>Tries the chosen face and then the designated local fallback; a missing glyph is returned to native rendering.</summary>
        /// <param name="cp">Unicode scalar being considered for preparation or native fallback.</param>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>A suitable installed face, or null when that scalar must use native rendering.</returns>
        /// <remarks>The designated JhengHei fallback is probed once. If its engine path or every matching registry file is missing, the originals are logged once and missing glyphs use native rendering. Other probe failures and mixed registration errors remain faults; later requests do not repeat the registration search.</remarks>
        /// <exception cref="System.AggregateException">A registry candidate failed for a reason other than absence and no candidate supplied a valid fallback face.</exception>
        internal InstalledFontFace? Resolve(uint cp, TaiwanFontWeight weight)
        {
            var selected = PrimaryFace(weight); if (Usable(selected, cp)) return selected;
            if (!FontTextPolicy.Visible(cp) || FontTextPolicy.Icon(cp)) return null;
            // The only custom fallback family is JhengHei UI; its real Regular also
            // fills an optional Light/Bold hole, without inventing a different face.
            if (definition.Id == FontSourceCatalog.JhengHeiUiId)
            { var regular = PrimaryFace(TaiwanFontWeight.Regular); return Usable(regular, cp) ? regular : null; }
            if (!fallbackTried)
            {
                fallbackTried = true;
                try { fallback = new JhengHeiFontSource(directory, registeredPath, FontSourceCatalog.JhengHeiUiId, installedFace); }
                catch (FontNotInstalledException) { fallback = null; }
                catch (Exception error) when (error is FileNotFoundException || error is DirectoryNotFoundException || error is MissingRegisteredFontFilesException)
                {
                    error.Data["requested.fontId"] = definition.Id; error.Data["requested.scalar"] = cp; error.Data["glyph.weight"] = weight;
                    error.Data["outcome"] = "Located fallback unavailable; character delegated to native rendering";
                    HF1TW.Core.DebugSafeException.ReportLocal(error, "FontSource.Fallback"); fallback = null;
                }
                catch (Exception error) { fallbackFailure = error; throw; }
            }
            if (fallbackFailure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fallbackFailure).Throw();
            return fallback?.Resolve(cp, weight);
        }
        /// <summary>Obtains the selected Regular face for the source probe. Glyph packing is deferred until the core needs the font.</summary>
        internal void ValidateRequiredGlyphs()
        {
            // Basic source identity is the Regular face. Optional weights and fixed
            // sample glyphs cannot reject an otherwise usable installed source.
            _ = PrimaryFace(TaiwanFontWeight.Regular);
        }
    }
}
