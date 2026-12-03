namespace HF1TW.Core
{

    /// <summary>Local expanded state for the workshop information section.</summary>
    public sealed class WorkshopInformationState
    {
        /// <summary>Whether details are visible for this workshop visit.</summary>
        public bool Expanded { get; private set; }
        /// <summary>Start a fresh visit with the information panel collapsed.</summary>
        public void Enter() { Expanded = false; }
        /// <summary>Toggle details in response to a deliberate UI action.</summary>
        public void Toggle() { Expanded = !Expanded; }
    }
    /// <summary>Compose the information panel from local text resources and supported links.</summary>
    public static class WorkshopInformation
    {
        /// <summary>Canonical project location used by the project link.</summary>
        public const string ProjectUrl = "https://github.com/SunnyLeu/HouseFlipper-TaiwanChinese";
        /// <summary>Official terms governing the module author's code.</summary>
        public const string LicenseUrl = "https://polyformproject.org/licenses/noncommercial/1.0.0";
        /// <summary>Horizontal inset used to align the workshop information block.</summary>
        public const float InformationInset = 10;
        /// <summary>Vertical separation between information sections in UI units.</summary>
        public const float SectionSpacing = 8;
        /// <summary>Compute a nonnegative gap relative to native button layout and spacing.</summary>
        /// <param name="buttonHeight">Height of the native settings button in UI units.</param>
        /// <param name="nativeSpacing">Spacing applied by the surrounding native layout.</param>
        /// <returns>Extra nonnegative vertical spacing required for the information controls.</returns>
        public static float InformationGap(float buttonHeight, float nativeSpacing)
            => System.Math.Max(0, buttonHeight * 0.75f - 2 * nativeSpacing);
        /// <summary>Wrap one supported URL label in TMP link markup and highlight only the hovered link.</summary>
        /// <param name="id">Known workshop link identifier used in the TMP tag.</param>
        /// <param name="text">Player-visible link label.</param>
        /// <param name="hovered">Current hover identifier, or null when neither link is highlighted.</param>
        /// <returns>TMP markup with the selected hover color for the supplied label.</returns>
        private static string LinkText(string id, string text, string? hovered)
            => "<link=\"" + id + "\"><u><color=" + (id == hovered ? "#FFD780" : "#8ECFFF") + ">" + text + "</color></u></link>";
        /// <summary>Combine observed module version, translation version and active font for display.</summary>
        /// <param name="version">Module version, or null when unavailable.</param>
        /// <param name="translationVersion">Translation display version, or null when unavailable.</param>
        /// <param name="actualFont">Observed font label; null requests the localized unconfirmed label.</param>
        /// <returns>Localized heading containing the observed version and font fields.</returns>
        public static string Heading(string? version, string? translationVersion, string? actualFont)
            => PlayerText.Get("ProductName") + " " + (version ?? "unknown") + HF1TW.Core.PlayerText.Get("TranslationVersion") + (translationVersion ?? "unknown") + HF1TW.Core.PlayerText.Get("ActualFont") + (actualFont ?? HF1TW.Core.PlayerText.Get("UnconfirmedFont"));
        /// <summary>Build default attribution text with neither link highlighted.</summary>
        public static string Attribution => AttributionFor(null);
        /// <summary>Render the code, game and translation notices with optional hover emphasis.</summary>
        /// <param name="hovered">Link identifier under the pointer, or null for normal colors.</param>
        /// <returns>Localized attribution, project link and separated rights notices.</returns>
        public static string AttributionFor(string? hovered) =>
            HF1TW.Core.PlayerText.Get("Attribution") + LinkText("license", "PolyForm Noncommercial 1.0.0", hovered) + HF1TW.Core.PlayerText.Get("ProjectPage") + LinkText("project", ProjectUrl, hovered) + "\n" +
            HF1TW.Core.PlayerText.Get("UnofficialStatus") +
            HF1TW.Core.PlayerText.Get("GameRights") +
            HF1TW.Core.PlayerText.Get("TranslationRights");
        /// <summary>Resolve only known workshop link IDs to their fixed destinations.</summary>
        /// <param name="id">Link identifier obtained from the clicked native text region.</param>
        /// <returns>The fixed project or license URL, or null for an unknown identifier.</returns>
        public static string? Link(string id) => id == "project" ? ProjectUrl : id == "license" ? LicenseUrl : null;
    }
    /// <summary>Visual state of the workshop category button.</summary>
    public enum WorkshopCategoryState
    {
        /// <summary>No selection, hover or locked category presentation.</summary>
        None,
        /// <summary>Highlight the selected or hovered workshop category.</summary>
        Selection,
        /// <summary>Use the pinned category presentation when selection is inactive.</summary>
        Lock
    }
    /// <summary>Resolve localized workshop labels and map selection state to its native visual.</summary>
    public static class WorkshopText
    {
        /// <summary>Resource-backed player-facing workshop name.</summary>
        public static string Name => HF1TW.Core.PlayerText.Get("WorkshopName");
        /// <summary>Prompt shown before resetting both independent player choices.</summary>
        public static string ResetPrompt => HF1TW.Core.PlayerText.Get("ResetQuestionStart") + Name + HF1TW.Core.PlayerText.Get("ResetQuestionEnd");
        /// <summary>Prefer current selection or hover, then pinned state, then the default presentation.</summary>
        /// <param name="selected">Whether the workshop category is currently selected.</param>
        /// <param name="pointer">Whether the pointer is over this category.</param>
        /// <param name="pinned">Whether the game reports the category as locked or pinned.</param>
        /// <returns>The precedence-ordered native presentation for this category.</returns>
        public static WorkshopCategoryState CategoryState(bool selected, bool pointer, bool pinned)
            => selected || pointer ? WorkshopCategoryState.Selection : pinned ? WorkshopCategoryState.Lock : WorkshopCategoryState.None;
    }
}
