using System;
using System.Collections.Generic;
using System.Linq;

namespace HF1TW.Core
{
    /// <summary>Correlates synchronous work on the UI thread with its workshop callback. A modal decision has its own ID and refers to the original request.</summary>
    public sealed class WorkshopOperation : IDisposable
    {
        /// <summary>Active scope on this thread; background work cannot inherit UI authority.</summary>
        [ThreadStatic] private static WorkshopOperation? current;
        /// <summary>Independent sequence for this process, including nested callbacks and new pages.</summary>
        private static long sequence;
        /// <summary>Restore the caller's context when a nested callback returns.</summary>
        private readonly WorkshopOperation? parent;
        /// <summary>Player intent is already managed state and needs no host API observation.</summary>
        private readonly WorkshopModel model;
        /// <summary>Snapshot of intent and persistence status at the callback boundary.</summary>
        private readonly WorkshopPreferences before;
        private readonly bool wasSaved;
        /// <summary>Local workshop reporter and source identity for this callback.</summary>
        private readonly Action<string> report;
        private readonly string action;
        private readonly long origin, id;
        private readonly int? page, button, frame, originControl, popup;
        /// <summary>Requested toggle value or allowlisted font identifier; never contains editable player text.</summary>
        private readonly string requested;

        /// <summary>Process-unique ID of the currently executing workshop callback, or zero outside it.</summary>
        public static long CurrentId => current?.id ?? 0;
        /// <summary>Frame already observed on entering the current callback; null if unavailable.</summary>
        public static int? CurrentFrame => current?.frame;
        /// <summary>Original control observed on entry, available when binding a later popup decision.</summary>
        public static int? CurrentButton => current?.button;
        /// <summary>Current managed intent for low-frequency native diagnostics, without invoking a Unity getter.</summary>
        public static string CurrentIntent => current == null ? "translation=unknown font=unknown" :
            "translation=" + current.model.Preferences.TranslationEnabled + " font=" + current.model.Preferences.FontEnabled;

        /// <summary>Assign the correlation ID before querying optional Unity identities. Failures in diagnostics do not change command dispatch.</summary>
        public WorkshopOperation(string action, long origin, WorkshopModel model, Action<string> report,
            Func<int> pageId, Func<int>? buttonId, Func<int> frameNumber,
            Func<int>? originId = null, int? popupId = null, string request = "none")
        {
            id = System.Threading.Interlocked.Increment(ref sequence);
            parent = current; this.model = model; this.action = action; this.origin = origin; this.report = report;
            before = model.Preferences; wasSaved = model.Saved; current = this;
            page = Sample(pageId, "page"); button = Sample(buttonId, "button"); frame = Sample(frameNumber, "frame");
            originControl = Sample(originId, "originControl"); popup = popupId; requested = request;
            Observe("Received");
        }
        /// <summary>Preserve an unavailable metadata field independently and continue the actual UI operation.</summary>
        private static int? Sample(Func<int>? read, string field)
        {
            if (read == null) return null;
            try { return read(); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.CommandMetadata." + field); return null; }
        }
        /// <summary>Write only during a scoped callback; ordinary ticks and programmatic view updates are silent.</summary>
        public static void Observe(string stage)
        {
            var op = current;
            if (op == null) return;
            try
            {
                var p = op.model.Preferences;
                op.report("Command id=" + op.id + " parent=" + (op.parent?.id ?? 0) + " origin=" + op.origin + " action=" + op.action +
                    " stage=" + stage + " utc=" + DateTime.UtcNow.ToString("O") + " frame=" + (op.frame?.ToString() ?? "unknown") +
                    " page=" + (op.page?.ToString() ?? "unknown") + " button=" + (op.button?.ToString() ?? "unknown") +
                    " originControl=" + (op.originControl?.ToString() ?? "unknown") + " popup=" + (op.popup?.ToString() ?? "unknown") + " requested=" + op.requested +
                    " beforeTranslation=" + op.before.TranslationEnabled + " beforeFont=" + op.before.FontEnabled +
                    " beforeIdBase64=" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(op.before.FontId)) + " beforeSaved=" + op.wasSaved +
                    " translation=" + p.TranslationEnabled + " font=" + p.FontEnabled +
                    " idBase64=" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(p.FontId)) + " saved=" + op.model.Saved +
                    " taiwan=" + op.model.IsTaiwan + " external=" + op.model.ExternalEnabled + " canEdit=" + op.model.CanEdit);
            }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.CommandDiagnostic"); }
        }
        /// <summary>Release this synchronous context; the original request ID alone survives in a popup callback.</summary>
        public void Dispose() { if (ReferenceEquals(current, this)) current = parent; }
    }

    /// <summary>Reason for reconciling workshop views and effective player choices.</summary>
    public enum WorkshopChange
    {
        /// <summary>The independent translation switch changed.</summary>
        Translation,
        /// <summary>The independent font switch changed.</summary>
        Font,
        /// <summary>The selected local font identifier changed.</summary>
        Selection,
        /// <summary>The game entered or left the eligible language.</summary>
        Language,
        /// <summary>Local font availability or labels were refreshed.</summary>
        Catalog,
        /// <summary>The player confirmed a reset to first-run intent.</summary>
        Reset
    }
    /// <summary>Distinguishes a usable local font from a missing file or incompatible source.</summary>
    public enum WorkshopFontAvailability
    {
        /// <summary>The selected face is available for use.</summary>
        Ready,
        /// <summary>The local font source could not be found.</summary>
        NotInstalled,
        /// <summary>The source was found but cannot meet its font contract.</summary>
        Incompatible
    }
    /// <summary>One player-visible local font and its current availability observation.</summary>
    public sealed class WorkshopFont
    {
        /// <summary>Persistent identifier used by preferences, independent of the localized label.</summary>
        public string Id { get; }
        /// <summary>Player-facing label for this catalogue choice.</summary>
        public string DisplayName { get; }
        /// <summary>Result of resolving this local font and its supported face.</summary>
        public WorkshopFontAvailability Availability { get; }
        /// <summary>The local source exists, even if it fails the usability check.</summary>
        public bool Installed => Availability != WorkshopFontAvailability.NotInstalled;
        /// <summary>Only a ready source can be selected from the workshop.</summary>
        public bool Available => Availability == WorkshopFontAvailability.Ready;
        /// <summary>Machine-readable or localized explanation supplied by the font discovery path.</summary>
        public string? UnavailableReason { get; }
        /// <summary>Construct a catalogue choice from a basic local presence observation.</summary>
        /// <param name="id">Stable preference identifier for this catalogue item.</param>
        /// <param name="displayName">Localized label shown in the font selector.</param>
        /// <param name="installed">Whether a basic source probe found this option installed.</param>
        /// <param name="unavailableReason">Optional diagnostic reason when the source is absent.</param>
        public WorkshopFont(string id, string displayName, bool installed, string? unavailableReason = null) : this(id, displayName, installed ? WorkshopFontAvailability.Ready : WorkshopFontAvailability.NotInstalled, unavailableReason) { }
        /// <summary>Retain the explicit compatibility result and its reason.</summary>
        /// <param name="id">Stable preference identifier for the observed source.</param>
        /// <param name="displayName">Player-facing label independent of the ID.</param>
        /// <param name="availability">Current probe result distinguishing ready, absent and incompatible.</param>
        /// <param name="unavailableReason">Optional explanation for an unavailable source.</param>
        public WorkshopFont(string id, string displayName, WorkshopFontAvailability availability, string? unavailableReason = null) { Id = id; DisplayName = displayName; Availability = availability; UnavailableReason = unavailableReason; }
    }
    /// <summary>Owns workshop preferences, editable language state and the observed catalogue.</summary>
    /// <remarks>A saved player request can differ from the effective translation or available font. Notification and persistence failures are recorded independently.</remarks>
    public sealed class WorkshopModel
    {
        /// <summary>Persists explicit changes; passive reconciliation never writes intent.</summary>
        private readonly IWorkshopPreferenceStore store;
        /// <summary>Nested view refresh depth prevents programmatic updates becoming user edits.</summary>
        private int refreshing;
        /// <summary>Current player intent, independent of whether an effect can be applied.</summary>
        public WorkshopPreferences Preferences { get; private set; }
        /// <summary>Current immutable catalogue published to the workshop.</summary>
        public IReadOnlyList<WorkshopFont> Fonts { get; private set; } = Array.Empty<WorkshopFont>();
        /// <summary>Whether the host currently reports Taiwan Chinese.</summary>
        public bool IsTaiwan { get; private set; }
        /// <summary>Whether this workshop may expose effects in the current host configuration.</summary>
        public bool ExternalEnabled { get; }
        /// <summary>Whether the last preference load or save produced usable persisted intent.</summary>
        public bool Saved { get; private set; } = true;
        /// <summary>Original preference load or save failure for diagnostics.</summary>
        public Exception? SaveFailure { get; private set; }
        /// <summary>Permit player changes only with an enabled Taiwan workshop outside a refresh.</summary>
        public bool CanEdit => ExternalEnabled && IsTaiwan && refreshing == 0;
        /// <summary>Native Setup and SetToggled callbacks inside a model redraw are synchronization.</summary>
        public bool IsRefreshing => refreshing != 0;
        /// <summary>Font choices require editable intent and the independent font switch.</summary>
        public bool FontSelectionEnabled => CanEdit && Preferences.FontEnabled;
        /// <summary>Notify each subscriber independently so one broken view cannot suppress the rest.</summary>
        public event Action<WorkshopChange>? Changed;
        /// <summary>Load existing player intent, recording unreadable settings and their fallback explicitly.</summary>
        /// <param name="store">Loads complete saved intent and persists deliberate player edits.</param>
        /// <param name="externalEnabled">Whether host configuration permits this workshop to expose effective choices.</param>
        /// <remarks>An unreadable store produces disabled intent and retains the original load failure. Missing preferences are handled by the store's normal first-use contract.</remarks>
        public WorkshopModel(IWorkshopPreferenceStore store, bool externalEnabled)
        {
            this.store = store; ExternalEnabled = externalEnabled;
            try { Preferences = store.Load(); }
            catch (Exception error) { Preferences = WorkshopPreferences.Disabled; Saved = false; SaveFailure = error; DebugSafeException.ReportLocal(error, "Workshop.PreferenceLoad"); }
        }
        /// <summary>Suspend edits while rebuilding a view and restore the prior nesting depth on disposal.</summary>
        /// <returns>A single-use scope whose disposal releases the current refresh depth.</returns>
        public IDisposable RefreshScope() { ++refreshing; return new Scope(this); }
        /// <summary>Single-use guard for one increment of the refresh counter.</summary>
        private sealed class Scope : IDisposable
        {
            /// <summary>Cleared after release to make repeated Dispose calls harmless.</summary>
            private WorkshopModel? owner;
            /// <summary>Own one nesting increment from the creating model.</summary>
            /// <param name="owner">Model whose refresh nesting increment this scope must release.</param>
            internal Scope(WorkshopModel owner) { this.owner = owner; }
            /// <summary>Release exactly one refresh scope without converting view activity into edits.</summary>
            public void Dispose() { if (owner != null) { --owner.refreshing; owner = null; } }
        }
        /// <summary>Publish each change independently and capture subscriber failures.</summary>
        /// <param name="change">Specific preference, catalogue or language state transition to publish.</param>
        private void Notify(WorkshopChange change)
        {
            if (WorkshopOperation.CurrentId != 0) WorkshopOperation.Observe("Model." + change);
            if (Changed == null) return;
            foreach (Action<WorkshopChange> callback in Changed.GetInvocationList())
                try { callback(change); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.ChangeCallback"); }
        }
        /// <summary>Update intent when editable, persist if needed and retain the precise save result.</summary>
        /// <param name="preferences">New complete player intent.</param>
        /// <param name="change">User operation delivered to independent view and runtime listeners.</param>
        /// <returns>False when edits are disabled; true when the intent was accepted, even if saving failed.</returns>
        /// <remarks>Saved and SaveFailure track persistence separately from accepted in-memory intent.</remarks>
        private bool Commit(WorkshopPreferences preferences, WorkshopChange change)
        {
            if (!CanEdit) return false;
            bool different = Preferences.TranslationEnabled != preferences.TranslationEnabled || Preferences.FontEnabled != preferences.FontEnabled || Preferences.FontId != preferences.FontId;
            Preferences = preferences;
            if (different || !Saved)
            {
                try { store.Save(preferences); Saved = true; SaveFailure = null; }
                catch (Exception error) { Saved = false; SaveFailure = error; DebugSafeException.ReportLocal(error, "Workshop.PreferenceSave"); }
            }
            Notify(change); return true;
        }
        /// <summary>Update the translation preference while retaining both font choices.</summary>
        /// <param name="enabled">Requested value of the translation switch.</param>
        /// <returns>True when the player's edit was accepted.</returns>
        public bool SetTranslation(bool enabled) => Commit(new WorkshopPreferences(enabled, Preferences.FontEnabled, Preferences.FontId), WorkshopChange.Translation);
        /// <summary>Update the font preference while preserving translation intent and the selected ID.</summary>
        /// <param name="enabled">Requested value of the font switch, independent of the selected font ID.</param>
        /// <returns>True when the player's edit was accepted.</returns>
        public bool SetFont(bool enabled) => Commit(new WorkshopPreferences(Preferences.TranslationEnabled, enabled, Preferences.FontId), WorkshopChange.Font);
        /// <summary>Accept only a currently selectable catalogue item and persist the new ID.</summary>
        /// <param name="id">Exact identifier of the local catalogue entry selected by the player.</param>
        /// <returns>True only when selection is enabled and the requested source is available.</returns>
        public bool SelectFont(string id)
        {
            if (id == "kaiu" || !FontSelectionEnabled || !Fonts.Any(f => f.Id == id && f.Available)) return false;
            return Commit(new WorkshopPreferences(Preferences.TranslationEnabled, true, id), WorkshopChange.Selection);
        }
        /// <summary>Restore first-run preferences only on explicit confirmation.</summary>
        /// <param name="confirmed">Explicit confirmation from the player to restore this module's defaults.</param>
        /// <returns>True only when the reset was confirmed and editing was permitted.</returns>
        public bool Reset(bool confirmed) => confirmed && Commit(new WorkshopPreferences(), WorkshopChange.Reset);
        /// <summary>Apply effective translation and font choices independently without requiring a mounted UI.</summary>
        /// <param name="translation">Receives the eligible effective translation switch.</param>
        /// <param name="font">Receives the eligible effective font switch and saved font ID.</param>
        /// <param name="failure">Receives the affected feature and original exception when an application callback fails.</param>
        /// <remarks>Both features are attempted separately. Applying stored intent does not write preferences or require a mounted settings view.</remarks>
        public void ApplySavedIntent(Action<bool> translation, Action<bool, string> font, Action<string, Exception> failure)
        {
            // Applying saved intent never saves and never depends on a Settings view.
            bool eligible = ExternalEnabled && IsTaiwan;
            try { translation(eligible && Preferences.TranslationEnabled); }
            catch (Exception error) { ReportApplyFailure(failure, "Translation", error); }
            try { font(eligible && Preferences.FontEnabled, Preferences.FontId); }
            catch (Exception error) { ReportApplyFailure(failure, "Font", error); }
        }
        /// <summary>Deliver the original application fault and preserve a separate reporter failure.</summary>
        /// <param name="report">Feature-level diagnostic receiver.</param>
        /// <param name="feature">Translation or font operation whose callback failed.</param>
        /// <param name="error">Original callback failure retained if reporting also fails.</param>
        private static void ReportApplyFailure(Action<string, Exception> report, string feature, Exception error)
        {
            try { report(feature, error); }
            catch (Exception logger)
            {
                DebugSafeException.ReportLocal(error, "Workshop.IntentOriginalFailure feature=" + feature);
                DebugSafeException.ReportLocal(logger, "Workshop.IntentFailureReporter");
            }
        }
        /// <summary>Publish a language transition only when the target-language state changes.</summary>
        /// <param name="taiwan">Whether the verified host language is currently Taiwan Chinese.</param>
        public void SetLanguage(bool taiwan) { if (IsTaiwan != taiwan) { IsTaiwan = taiwan; Notify(WorkshopChange.Language); } }
        /// <summary>Replace the catalogue atomically after rejecting ambiguous duplicate identifiers.</summary>
        /// <param name="fonts">New observations of local font choices with their stable IDs.</param>
        /// <exception cref="FormatException">The catalogue contains duplicate identifiers.</exception>
        public void SetFonts(IEnumerable<WorkshopFont> fonts)
        {
            var values = fonts.ToArray(); if (values.Select(f => f.Id).Distinct(StringComparer.Ordinal).Count() != values.Length) throw new FormatException("WorkshopDuplicateFont");
            Fonts = Array.AsReadOnly(values); Notify(WorkshopChange.Catalog);
        }
    }
}
