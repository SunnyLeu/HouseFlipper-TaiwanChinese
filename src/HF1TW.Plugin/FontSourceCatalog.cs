using System;
using System.Collections.Generic;
using System.Linq;

namespace HF1TW.Plugin
{
    /// <summary>Locally observed source path and collection face index returned by the installation lookup.</summary>
    internal sealed class InstalledFontLocation
    {
        /// <summary>Resolved file path of the selected registered source.</summary>
        internal readonly string Path;
        /// <summary>Selected SFNT collection index; distinct faces may share file bytes.</summary>
        internal readonly int FaceIndex;
        /// <summary>Describes how the installed source was located for diagnostic readback.</summary>
        internal readonly string Resolution;
        /// <summary>Identifies a verified installation path, face index and the lookup mechanism that found it.</summary>
        /// <param name="path">Installed font file reported for the requested family and style.</param>
        /// <param name="faceIndex">Zero-based face index within the native font or collection.</param>
        /// <param name="resolution">Mechanism that located the native font file.</param>
        internal InstalledFontLocation(string path, int faceIndex, string resolution = "FontEngineSystemReference") { Path = path; FaceIndex = faceIndex; Resolution = resolution; }
    }
    /// <summary>Pairs a player-visible source name with the native identity rules used to validate installation.</summary>
    internal sealed class FontSourceDefinition
    {
        /// <summary>Stable preference identifier and localized display label, kept separate from native family identity.</summary>
        internal readonly string Id, Name;
        /// <summary>Permitted native family names, filenames and real styles for each supported weight.</summary>
        internal readonly string[] Families, Files, Styles;
        /// <summary>Binds a stable player selection to the exact families, files and supported styles used for local lookup.</summary>
        /// <param name="id">Stable font selection identifier stored in player preferences.</param>
        /// <param name="name">Localized display label for the registered font source.</param>
        /// <param name="families">Accepted native family names for this player selection.</param>
        /// <param name="files">Registered filenames for the supported weights.</param>
        /// <param name="styles">Native style names expected for the supported weights.</param>
        internal FontSourceDefinition(string id, string name, string[] families, string[] files, string[] styles)
        { Id = id; Name = name; Families = families; Files = files; Styles = styles; }
        /// <summary>Returns the catalog's required native style for the requested weight.</summary>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>Native style name selected for the requested weight.</returns>
        internal string Style(TaiwanFontWeight weight) => Styles[weight == TaiwanFontWeight.Bold ? 1 : weight == TaiwanFontWeight.Light ? 2 : 0];
        /// <summary>Returns the expected registered filename for the requested weight.</summary>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>Registered filename for the weight, or an empty string for an absent optional face.</returns>
        internal string File(TaiwanFontWeight weight) => Files[weight == TaiwanFontWeight.Bold ? 1 : weight == TaiwanFontWeight.Light ? 2 : 0];
        /// <summary>Checks both exact family identity and the requested weight from the face metadata.</summary>
        /// <param name="face">Parsed SFNT face whose family and weight are to be validated.</param>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>True when the actual face's family, style and weight satisfy the catalog entry.</returns>
        internal bool Matches(SfntFace face, TaiwanFontWeight weight)
        {
            bool family = Families.Contains(face.Family, StringComparer.Ordinal) || Families.Contains(face.LegacyFamily, StringComparer.Ordinal);
            return family && (weight == TaiwanFontWeight.Regular ? face.Weight == 400 : weight == TaiwanFontWeight.Bold ? face.Weight == 700 : face.Weight == 290 || face.Weight == 300);
        }
    }
    /// <summary>Fixed set of supported installed families recognized by the font loader and workshop.</summary>
    internal static class FontSourceCatalog
    {
        /// <summary>Fixed attribution and designated missing-glyph fallback family, independent of player preferences.</summary>
        internal const string JhengHeiUiId = "jhenghei-ui";

        /// <summary>Supported installed-source definitions in workshop display order.</summary>
        internal static readonly FontSourceDefinition[] All = {
            new FontSourceDefinition(JhengHeiUiId, HF1TW.Core.PlayerText.Get("JhengHei"), new[] { "Microsoft JhengHei UI" }, new[] { "msjh.ttc", "msjhbd.ttc", "msjhl.ttc" }, new[] { "Regular", "Bold", "Light" }),
            new FontSourceDefinition("source-han-sans-tc", HF1TW.Core.PlayerText.Get("SourceHan"), new[] { "Source Han Sans TC" }, new[] { "SourceHanSansTC-Regular.otf", "SourceHanSansTC-Bold.otf", "SourceHanSansTC-Light.otf" }, new[] { "Regular", "Bold", "Light" }),
            new FontSourceDefinition("noto-sans-cjk-tc", HF1TW.Core.PlayerText.Get("NotoSans"), new[] { "Noto Sans CJK TC" }, new[] { "NotoSansCJKtc-Regular.otf", "NotoSansCJKtc-Bold.otf", "NotoSansCJKtc-Light.otf" }, new[] { "Regular", "Bold", "Light" }),
            new FontSourceDefinition("genyo-gothic-tw", HF1TW.Core.PlayerText.Get("GenYo"), new[] { "GenYoGothic2 TW" }, new[] { "GenYoGothic2TW-R.otf", "GenYoGothic2TW-B.otf", "GenYoGothic2TW-L.otf" }, new[] { "R", "B", "L" }),
            new FontSourceDefinition("gensen-rounded-tw", HF1TW.Core.PlayerText.Get("GenSen"), new[] { "GenSenRounded2 TW" }, new[] { "GenSenRounded2TW-R.otf", "GenSenRounded2TW-B.otf", "GenSenRounded2TW-L.otf" }, new[] { "R", "B", "L" }),
            new FontSourceDefinition("jf-openhuninn", HF1TW.Core.PlayerText.Get("Huninn"), new[] { "jf-openhuninn-2.1" }, new[] { "jf-openhuninn-2.1.ttf", "", "" }, new[] { "Regular", "", "" }),
            new FontSourceDefinition("iansui", HF1TW.Core.PlayerText.Get("Iansui"), new[] { "Iansui" }, new[] { "Iansui-Regular.ttf", "", "" }, new[] { "Regular", "", "" })
        };
        /// <summary>Looks up an allowed installed-source definition by the player's stable ordinal identifier.</summary>
        /// <param name="id">Stable font selection identifier stored in player preferences.</param>
        /// <returns>Matching source definition, or null for an unknown ID.</returns>
        internal static FontSourceDefinition? Find(string id) => All.SingleOrDefault(value => value.Id == id);
        /// <summary>Returns the player-facing label or preserves the unrecognized identifier for diagnosis.</summary>
        /// <param name="id">Stable font selection identifier stored in player preferences.</param>
        /// <returns>Localized source name, or the original ID when absent from the catalog.</returns>
        internal static string Name(string id) => Find(id)?.Name ?? (id == "kaiu" ? HF1TW.Core.PlayerText.Get("RetiredKai") : id);
        /// <summary>Enumerates permitted family aliases for the requested installed face lookup.</summary>
        /// <param name="family">Native font family name being resolved.</param>
        /// <param name="style">Requested native style name used to form permitted lookup aliases.</param>
        /// <returns>Family names to try, in lookup order for this style.</returns>
        internal static IEnumerable<string> LookupFamilies(string family, string style)
        { yield return family; if (style.Length != 0) yield return family + " " + style; }
    }
}
