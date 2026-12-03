using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using HF1TW.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace HF1TW.Plugin
{
    /// <summary>Coordinates persistent player intent and native controls independently of translation or font hook success.</summary>
    internal sealed partial class WorkshopRuntime : IDisposable
    {
        /// <summary>Current preferences, language eligibility and availability for the controls.</summary>
        internal readonly WorkshopModel Model;
        /// <summary>Optional query service. The font switch still works when this service is unavailable.</summary>
        private readonly TranslationRuntime? translation;
        /// <summary>Optional font coordinator; its capability and the player's switch are separate.</summary>
        private readonly I2FontRuntime? fonts;
        /// <summary>Module preference directory used to locate the optional local font allowlist.</summary>
        private readonly string directory;
        /// <summary>Current session sink for workshop statuses and preference observations.</summary>
        private readonly Action<string> log;
        /// <summary>Reads and writes only module preferences with external-change detection.</summary>
        private readonly WorkshopPreferenceStore preferenceStore;
        /// <summary>Observed process identity for correlating logs; a failed probe is explicitly unknown.</summary>
        private readonly string processIdentity;
        /// <summary>Owned native settings page, absent while unsupported or after disposal.</summary>
        private NativeSettingsAdapter? view;
        /// <summary>Unity time at which a fallback language observation is due.</summary>
        private float nextLanguage;
        /// <summary>Latest catalog and refresh outcomes, including target-level partial failures.</summary>
        private string catalogStatus = "Ready", refreshStatus = "NotObserved";
        /// <summary>Prevents stale native control callbacks from applying preferences after teardown.</summary>
        private bool disposed;
        /// <summary>Last source actually used successfully; an unavailable replacement must not overwrite that evidence.</summary>
        private string? lastSuccessfulFont;
        /// <summary>Tracks presentation of a fault affecting native settings controls.</summary>
        private readonly RuntimeHealth notification = new RuntimeHealth(true);
        /// <summary>Pending warning for a degraded native settings control.</summary>
        private FaultNotice? notice;
        /// <summary>Independently dismissible warning for an unavailable selected font.</summary>
        private FaultNotice? sourceNotice;
        /// <summary>Tracks the currently scheduled selected-font warning.</summary>
        private RuntimeHealth sourceNotification = new RuntimeHealth(true);
        /// <summary>Suppresses repeated player windows for a source while keeping raw diagnostic errors.</summary>
        private readonly HashSet<string> sourceWarnings = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Transfers the once-read game image to the settings binder without rereading the file.</summary>
        /// <returns>Previously observed game image on first transfer, otherwise null.</returns>
        internal byte[]? TakeStartupImage() => translation?.TakeStartupImage();
        /// <summary>Restores source font identities on cloned labels before a clone acquires its own lease.</summary>
        /// <param name="source">Original object supplying native text references for a private clone.</param>
        /// <param name="clone">New workshop-owned copy whose inherited references or listeners must be isolated.</param>
        internal void PrepareClone(GameObject source, GameObject clone) => fonts?.PrepareClone(source, clone);
        /// <summary>Loads the player's preferences and records independent process observations for this instance.</summary>
        /// <param name="translation">Verified translation service; may be unavailable independently of the settings view.</param>
        /// <param name="fonts">Font service used to apply saved intent and evaluate available sources.</param>
        /// <param name="log">Local sink for the component's state and diagnostic messages.</param>
        private WorkshopRuntime(TranslationRuntime? translation, I2FontRuntime? fonts, Action<string> log)
        {
            this.translation = translation; this.fonts = fonts; this.log = log;
            preferenceStore = new WorkshopPreferenceStore(); directory = preferenceStore.DirectoryPath;
            Model = new WorkshopModel(preferenceStore, true);
            processIdentity = "processId=unknown processStartUtc=unknown";
            try { using (var process = System.Diagnostics.Process.GetCurrentProcess()) processIdentity = "processId=" + process.Id + " processStartUtc=" + process.StartTime.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.ProcessIdentity"); }
        }
        /// <summary>Applies saved intent before attempting optional native UI bindings. A view failure preserves core state.</summary>
        /// <param name="translation">Verified translation service; may be unavailable independently of the settings view.</param>
        /// <param name="fonts">Font service used to apply saved intent and evaluate available sources.</param>
        /// <param name="log">Local sink for the component's state and diagnostic messages.</param>
        /// <returns>Coordinator with independently applied intent; null if its required model could not be created.</returns>
        /// <remarks>The saved switches are reconciled before native view creation. Startup preserves usable independent services and records the actual unavailable view or control group.</remarks>
        internal static WorkshopRuntime? Start(TranslationRuntime? translation, I2FontRuntime? fonts, Action<string> log)
        {
            WorkshopRuntime? runtime = null;
            using var timing = new StartupTiming("Workshop", log);
            try
            {
                runtime = new WorkshopRuntime(translation, fonts, log); timing.Stage("FontCatalog"); runtime.RefreshFonts(); timing.Stage("ApplySavedIntent"); runtime.RefreshLanguage();
                runtime.Model.Changed += runtime.Changed;
                runtime.Changed(WorkshopChange.Language);
                timing.Stage("NativeUiBind"); runtime.view = NativeSettingsAdapter.Start(runtime); timing.Stage("Ready");
                return runtime;
            }
            catch (Exception error)
            {
                DebugSafeException.ReportLocal(error, "Workshop.Start");
                // Failure to mount the settings increment does not dispose translation/fonts.
                runtime?.Report("NativeUiUnavailable"); return runtime;
            }
        }
        /// <summary>Records workshop state and schedules a notice when a player-facing operation becomes unavailable.</summary>
        /// <param name="state">Machine-readable workshop state for the local diagnostics channel.</param>
        internal void Report(string state)
        {
            if (state == "NativeUiUnavailable" || state == "NativeMountUnavailable" || state == "NativePageUnavailable" || state == "FontSelectionUnavailable" || state == "ResetUnavailable")
            { notification.Fail(state); if (notice == null) notice = new FaultNotice(diagnostic: code => Report("Notice" + code), workshopFailure: true); }
            try { log("[HF1TW.Workshop] status=" + state + " visual=NOT_VERIFIED"); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.Logger"); }
        }
        /// <summary>Refreshes the active language, then runs an eligible workshop edit.</summary>
        /// <param name="action">Edit to invoke only when the workshop is externally enabled, the current language is Taiwan Chinese and the model is outside a refresh scope. An ineligible edit is skipped.</param>
        /// <remarks>An exception reaching this boundary sets ReenterSettingsOrRetryRequired, records Workshop.PlayerAction and reports PlayerActionFailed. That status does not schedule a fault notice or force a repaint.</remarks>
        internal void Edit(Action action)
        {
            try
            {
                RefreshLanguage();
                WorkshopCommands.Edit(Model, disposed, action);
            }
            catch (Exception error) { WorkshopOperation.Observe("EditFailed"); refreshStatus = "ReenterSettingsOrRetryRequired"; DebugSafeException.ReportLocal(error, "Workshop.PlayerAction"); Report("PlayerActionFailed"); }
        }
        /// <summary>Synchronizes edit capability from the available font or translation language observer.</summary>
        private void RefreshLanguage()
        {
            try { Model.SetLanguage(fonts?.IsTaiwan == true || translation?.IsTaiwan == true); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.Language"); Model.SetLanguage(false); }
        }
        /// <summary>Reprobes permitted installed faces without persisting an incidental selection or resetting the switches.</summary>
        internal void RefreshFonts()
        {
            try
            {
                string path = Path.Combine(directory, "font-allowlist.json"); string[] ids = FontSourceCatalog.All.Select(font => font.Id).ToArray();
                if (File.Exists(path))
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("WorkshopFontListReparsePoint");
                    var root = TranslationJson.Parse(File.ReadAllBytes(path), 2); TranslationJson.Fields(root, "schema", "fontIds");
                    if (TranslationJson.Text(root, "schema") != "HF1TW.FontAllowlist/1") throw new FormatException("WorkshopFontListSchema");
                    ids = TranslationJson.Array(root, "fontIds").Select(x => x.Type == JTokenType.String ? (string?)x ?? throw new FormatException("WorkshopNullFontId") : throw new FormatException("WorkshopFontIdType")).ToArray();
                    if (ids.Contains("kaiu", StringComparer.Ordinal)) { Report("RetiredFontAllowlistEntryIgnored id=kaiu"); ids = ids.Where(id => id != "kaiu").ToArray(); }
                    if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length || ids.Any(x => FontSourceCatalog.Find(x) == null)) throw new FormatException("WorkshopFontSourceNotImplemented");
                }
                catalogStatus = "Ready";
                Model.SetFonts(ids.Select(id =>
                {
                    string? reason = "FontRuntimeUnavailable"; bool present = fonts?.ProbeFont(id, out reason) == true;
                    var availability = present ? WorkshopFontAvailability.Ready : reason?.Contains("FontSourceNotInstalled") == true ? WorkshopFontAvailability.NotInstalled : WorkshopFontAvailability.Incompatible;
                    return new WorkshopFont(id, FontName(id), availability, present ? null : reason);
                }));
            }
            catch (Exception error) { catalogStatus = "RefreshFailed"; DebugSafeException.ReportLocal(error, "Workshop.FontCatalog"); Report(catalogStatus); }
        }
        /// <summary>Applies independent toggles, refreshes the mounted view and records the actual preference state.</summary>
        /// <param name="change">Workshop event that initiated reconciliation of the player's saved choices.</param>
        /// <remarks>Persisted intent and the observable refresh state are reported independently. A page error cannot suppress a core disable or a valid fallback request.</remarks>
        private void Changed(WorkshopChange change)
        {
            if (WorkshopOperation.CurrentId != 0) WorkshopOperation.Observe("ChangedEnter." + change);
            if (disposed) return;
            bool pageIncomplete = false;
            Model.ApplySavedIntent(value => translation?.SetPlayerEnabled(value),
                (value, id) => ApplyFontIntent(value, id, change, out pageIncomplete), (feature, error) =>
                {
                    error.Data["feature"] = feature; error.Data["outcome"] = "Independent intent application failed; other features continue";
                    DebugSafeException.ReportLocal(error, "Workshop.ApplySavedIntent"); Report("IntentApplyFailed feature=" + feature);
                });
            try { view?.Refresh(); }
            catch (Exception error) { pageIncomplete = true; DebugSafeException.ReportLocal(error, "Workshop.ViewRefresh"); Report("NativePageUnavailable"); }
            refreshStatus = pageIncomplete ? "PreviewReadbackIncomplete" : Model.IsTaiwan && Model.Preferences.FontEnabled ? fonts?.PlayerStatus ?? "RuntimeUnavailable" : "OfficialOrDisabled";
            var p = Model.Preferences;
            Report("PreferenceState " + processIdentity + " stage=" + change + " translationEnabled=" + p.TranslationEnabled.ToString().ToLowerInvariant() + " fontEnabled=" + p.FontEnabled.ToString().ToLowerInvariant() +
                " fontIdBase64=" + Convert.ToBase64String(TranslationJson.Utf8.GetBytes(p.FontId)) + " preferenceSha256=" + (preferenceStore.ObservedSha256 ?? "absent") + " saved=" + Model.Saved.ToString().ToLowerInvariant() + " ui=" + (view == null ? "Absent" : "AdapterReady"));
            if (WorkshopOperation.CurrentId != 0) WorkshopOperation.Observe("ChangedReturned." + change);
        }
        /// <summary>Tries the saved source, retains a successful one or chooses an available fallback without rewriting preferences.</summary>
        /// <param name="enabled">Whether the saved independent font switch requests an effect.</param>
        /// <param name="id">Stable font identifier from the saved preference.</param>
        /// <param name="change">Workshop event that initiated reconciliation of the player's saved choices.</param>
        /// <param name="pageIncomplete">Receives true if native page enumeration failed and its immediate refresh is incomplete.</param>
        private void ApplyFontIntent(bool enabled, string id, WorkshopChange change, out bool pageIncomplete)
        {
            var p = Model.Preferences;
            bool selectable = Model.Fonts.Any(f => f.Id == p.FontId && f.Available);
            if (fonts?.ActualFontId != null) lastSuccessfulFont = fonts.ActualFontId;
            if (change == WorkshopChange.Reset) lastSuccessfulFont = null;
            bool retained = lastSuccessfulFont == p.FontId;
            string effective = selectable || retained ? id : WorkshopPreferences.DefaultFontId;
            bool fallbackAvailable = Model.Fonts.Any(font => font.Id == WorkshopPreferences.DefaultFontId && font.Available);
            bool requested = enabled && (selectable || retained || fallbackAvailable);
            bool retry = change == WorkshopChange.Font || change == WorkshopChange.Selection || change == WorkshopChange.Catalog;
            bool applied = RequestCoreFont(requested, effective, retry, fallbackAvailable, out pageIncomplete);
            if (enabled && (!selectable && !retained || !applied))
            {
                var unavailable = Model.Fonts.FirstOrDefault(f => f.Id == p.FontId);
                catalogStatus = id == "kaiu" ? "RetiredFontFallback" : unavailable == null ? "SelectedFontRemoved" : unavailable.Availability == WorkshopFontAvailability.NotInstalled ? "NotInstalled" : "SourceUnavailable";
                if (sourceWarnings.Add(id))
                {
                    sourceNotice?.Dispose(); sourceNotification = new RuntimeHealth(true); sourceNotification.Fail(catalogStatus);
                    sourceNotice = new FaultNotice(diagnostic: code => Report("FontSourceNotice" + code), fontFailure: true);
                    Report("FontSourceFallback requested=" + id + " actual=" + (fonts?.ActualFontId ?? "NativeOrPending") + " savedIntent=Preserved reason=" + catalogStatus);
                }
            }
            if (!requested) refreshStatus = "OfficialOrDisabled";
        }
        /// <summary>Applies the fixed attribution font only when its isolated source and renderer can be prepared.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        internal void PrepareAttribution(TMPro.TMP_Text label)
        {
            try
            {
                if (fonts?.PrepareAttribution(label) != true)
                { TmpFontAdapter.MarkFixed(label); Report("AttributionNativeFallback expected=jhenghei-ui"); }
            }
            catch (Exception error)
            {
                TmpFontAdapter.MarkFixed(label); error.Data["targetId"] = label.GetInstanceID(); error.Data["outcome"] = "Native attribution retained; independent page controls preserved";
                DebugSafeException.ReportLocal(error, "Workshop.Attribution"); Report("AttributionNativeFallback expected=jhenghei-ui");
            }
        }
        /// <summary>Builds a localized heading and optional diagnostic details from observed capabilities and player intent.</summary>
        /// <param name="expanded">Whether to include detailed source, query and font diagnostics.</param>
        /// <param name="detailsOnly">Whether to omit the overview heading from the diagnostic text.</param>
        /// <returns>Localized workshop heading, status and optional diagnostic details.</returns>
        internal string Information(bool expanded = false, bool detailsOnly = false)
        {
            string actual = !Model.Preferences.FontEnabled || !Model.IsTaiwan ? HF1TW.Core.PlayerText.Get("NativeFont") :
                fonts?.ObservedFontId is string observed ? FontName(observed) : HF1TW.Core.PlayerText.Get("Unknown");
            string heading = WorkshopInformation.Heading(ModuleIdentity.Version, translation?.ProductVersion, actual);
            if (!expanded) return heading;
            string translated = translation?.State ?? "DataUnavailable"; string fontState = fonts?.PlayerStatus ?? "RuntimeUnavailable";
            return (detailsOnly ? "" : heading + "\n") +
                HF1TW.Core.PlayerText.Get("DiagnosticsHeader") + (Model.IsTaiwan ? HF1TW.Core.PlayerText.Get("Taiwan") : HF1TW.Core.PlayerText.Get("OtherLanguage")) +
                HF1TW.Core.PlayerText.Get("TranslationIntent") + (Model.Preferences.TranslationEnabled ? "On" : "Off") + HF1TW.Core.PlayerText.Get("EffectiveState") + StateText(translated) +
                HF1TW.Core.PlayerText.Get("OverrideCount") + (translation?.LoadedOverrideCount?.ToString() ?? "unknown") +
                HF1TW.Core.PlayerText.Get("QueryCount") + (translation?.AppliedQueries.ToString() ?? "unknown") +
                HF1TW.Core.PlayerText.Get("FontIntent") + (Model.Preferences.FontEnabled ? "On" : "Off") + HF1TW.Core.PlayerText.Get("SelectedId") + Model.Preferences.FontId +
                HF1TW.Core.PlayerText.Get("EffectiveFont") + StateText(fontState) + HF1TW.Core.PlayerText.Get("PreparedFace") + PreparedFaceInformation() +
                HF1TW.Core.PlayerText.Get("GlyphFallback") +
                HF1TW.Core.PlayerText.Get("FontList") + StateText(catalogStatus) + HF1TW.Core.PlayerText.Get("RefreshState") + StateText(refreshStatus) +
                HF1TW.Core.PlayerText.Get("PreferenceStatus") + (Model.Saved ? HF1TW.Core.PlayerText.Get("Saved") : HF1TW.Core.PlayerText.Get("Unsaved")) +
                HF1TW.Core.PlayerText.Get("UiStatus") + (view == null ? HF1TW.Core.PlayerText.Get("UiAbsent") : HF1TW.Core.PlayerText.Get("UiReady")) +
                HF1TW.Core.PlayerText.Get("FaultLocation") +
                string.Concat(Model.Fonts.Select(f => "\n" + f.DisplayName + HF1TW.Core.PlayerText.Get("Colon") + (f.Available ? HF1TW.Core.PlayerText.Get("FontVerified") : f.UnavailableReason ?? "unknown")));
        }
        /// <summary>Returns a display name for a stable local font identifier.</summary>
        /// <param name="id">Stable font identifier from the saved preference.</param>
        /// <returns>Known localized source name or the stored identifier for an unknown selection.</returns>
        internal static string FontName(string id) => FontSourceCatalog.Name(id);
        /// <summary>Translates internal status codes for display and keeps unrecognized diagnostic codes visible.</summary>
        /// <param name="code">Internal state code to convert into a localized description.</param>
        /// <returns>Localized status text with an explicit fallback for unrecognized machine codes.</returns>
        private static string StateText(string code)
        {
            switch (code)
            {
                case "PlayerDisabled": return HF1TW.Core.PlayerText.Get("StatePlayerDisabled");
                case "ExternalDisabled": return HF1TW.Core.PlayerText.Get("StateExternalDisabled");
                case "LanguagePaused": return HF1TW.Core.PlayerText.Get("StateLanguagePaused");
                case "DataUnavailable": return HF1TW.Core.PlayerText.Get("StateDataUnavailable");
                case "PackageRejected": case "Fault": return HF1TW.Core.PlayerText.Get("StateFault");
                case "ZeroUsableKeys": return HF1TW.Core.PlayerText.Get("StateZeroUsableKeys");
                case "EmptySnapshot": return HF1TW.Core.PlayerText.Get("StateEmptySnapshot");
                case "PartialIsolation": return HF1TW.Core.PlayerText.Get("StatePartialIsolation");
                case "ReadyForQueries": return HF1TW.Core.PlayerText.Get("StateReadyForQueries");
                case "AppliedVisualUnverified": case "ReferencesUpdatedVisualUnverified": return HF1TW.Core.PlayerText.Get("StateReferencesUpdatedVisualUnverified");
                case "ApplyFailed": return HF1TW.Core.PlayerText.Get("StateApplyFailed");
                case "ApplyFailedPreviousRetained": return HF1TW.Core.PlayerText.Get("StateApplyFailedPreviousRetained");
                case "ApplyFailedOriginalPreserved": return HF1TW.Core.PlayerText.Get("StateApplyFailedOriginalPreserved");
                case "DisplayRefreshIncomplete": return HF1TW.Core.PlayerText.Get("StateDisplayRefreshIncomplete");
                case "NotInstalled": return HF1TW.Core.PlayerText.Get("StateNotInstalled");
                case "SourceUnavailable": return HF1TW.Core.PlayerText.Get("StateSourceUnavailable");
                case "SelectedFontRemoved": return HF1TW.Core.PlayerText.Get("StateSelectedFontRemoved");
                case "RetiredFontFallback": return HF1TW.Core.PlayerText.Get("StateRetiredFontFallback");
                case "PartialGlyphCoverage": return HF1TW.Core.PlayerText.Get("StatePartialGlyphCoverage");
                case "RefreshFailed": return HF1TW.Core.PlayerText.Get("StateRefreshFailed");
                case "ReenterSettingsOrRetryRequired": case "PreviewReadbackIncomplete": return HF1TW.Core.PlayerText.Get("StatePreviewReadbackIncomplete");
                case "RestorePending": return HF1TW.Core.PlayerText.Get("StateRestorePending");
                case "RuntimeUnavailable": return HF1TW.Core.PlayerText.Get("StateRuntimeUnavailable");
                case "OfficialOrDisabled": return HF1TW.Core.PlayerText.Get("StateOfficialOrDisabled");
                case "Ready": case "ReadyVisualUnverified": return HF1TW.Core.PlayerText.Get("StateReadyVisualUnverified");
                case "NotObserved": return HF1TW.Core.PlayerText.Get("StateNotObserved");
                default: return HF1TW.Core.PlayerText.Get("UnknownStateOpen") + code + HF1TW.Core.PlayerText.Get("UnknownStateClose");
            }
        }
        /// <summary>Polls active notices and native controls without requiring an open settings page.</summary>
        internal void Tick()
        {
            if (disposed) return;
            try { notice?.Update(notification); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.Notice"); }
            try { sourceNotice?.Update(sourceNotification); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.FontSourceNotice"); }
            if (fonts?.ActualFontId != null) lastSuccessfulFont = fonts.ActualFontId;
            if (Time.unscaledTime >= nextLanguage) { nextLanguage = Time.unscaledTime + 0.2f; RefreshLanguage(); }
            try { view?.Tick(); }
            catch (Exception error)
            {
                DebugSafeException.ReportLocal(error, "Workshop.NativeTick"); Report("NativeUiUnavailable");
                try { view?.Dispose(); } catch (Exception cleanup) { DebugSafeException.ReportLocal(cleanup, "Workshop.NativeTickCleanup"); }
                view = null;
            }
        }
        /// <summary>Unsubscribes the model and independently tears down the view and outstanding notices.</summary>
        public void Dispose() { if (disposed) return; disposed = true; Model.Changed -= Changed; try { view?.Dispose(); } finally { try { notice?.Dispose(); } finally { sourceNotice?.Dispose(); } } }
    }
}
