using System.Text;
using HF1TW.Core;
using HF1TW.Plugin;
using UnityEngine.Events;

namespace UnityEngine.Events
{
    /// <summary>Managed equivalent of the host's parameterless event listener.</summary>
    public delegate void UnityAction();
    /// <summary>Managed equivalent of the host's typed event listener.</summary>
    public delegate void UnityAction<T>(T value);
}

internal static partial class Program
{
    /// <summary>Controlled native receiver with object-derived identity and the delegates
    /// actually registered by the production page callback binder.</summary>
    private sealed class EventControl : UnityEngine.Component
    {
        internal UnityAction? Listener;
        internal UnityAction<bool>? ToggleListener;
        internal Action? Item;
        /// <summary>Match the observed eager Setup callback and the SetToggled redraw dispatch.</summary>
        internal void Setup(UnityAction<bool> listener) { ToggleListener = listener; listener(false); }
        internal void SetToggled(bool value) => ToggleListener!(value);
    }

    /// <summary>Run every actual registered callback against local controls and the production model.
    /// Native widget construction, input routing, rendered pixels and popup visibility remain unobserved.</summary>
    private static void WorkshopEventCases()
    {
        Case("SYNTHETIC exact registered workshop delegates separate edits, sync, origin and popup identities", () =>
        {
            var lines = new List<string>();
            var store = new FontRequestStore();
            var model = new WorkshopModel(store, true);
            model.SetLanguage(true);
            model.SetFonts(new[] { new WorkshopFont("iansui", "Iansui", true), new WorkshopFont("missing", "Synthetic missing", false) });
            var page = new EventControl(); var translation = new EventControl(); var font = new EventControl();
            var dropdown = new EventControl(); var select = new EventControl(); var unavailable = new EventControl();
            var refresh = new EventControl(); var reset = new EventControl();
            var gate = new WorkshopCommands();
            var frame = 1; bool visible = true; int refreshes = 0, resets = 0;
            WorkshopPageCallbacks.PopupRequest? active = null;
            var callbacks = new WorkshopPageCallbacks(model, lines.Add, a => WorkshopCommands.Edit(model, false, a), page.GetInstanceID,
                () => frame, () => !visible ? "Page" : active != null ? "Modal" : null, gate);
            using (model.RefreshScope())
            {
                callbacks.BindToggle(true, translation.GetInstanceID, translation.Setup);
                callbacks.BindToggle(false, font.GetInstanceID, font.Setup);
            }
            Assert(lines.Count == 0, "Setup echo opened a player operation");
            model.Changed += change =>
            {
                if (change == WorkshopChange.Reset) resets++;
                using (model.RefreshScope())
                {
                    translation.SetToggled(model.Preferences.TranslationEnabled);
                    font.SetToggled(model.Preferences.FontEnabled);
                }
            };
            callbacks.BindSelection("iansui", dropdown.GetInstanceID, a => select.Item = a);
            callbacks.BindSelection("missing", dropdown.GetInstanceID, a => unavailable.Item = a);
            callbacks.BindCommand(false, refresh.GetInstanceID, a => refresh.Listener = a, _ => { refreshes++; model.SetFonts(model.Fonts); });
            UnityAction? confirm = null, cancel = null;
            EventControl? popup = null;
            callbacks.BindCommand(true, reset.GetInstanceID, a => reset.Listener = a, id =>
            {
                active = callbacks.BindPopup(id, (ok, a) => { if (ok) confirm = a; else cancel = a; },
                    expected => visible && ReferenceEquals(expected, active));
                popup = new EventControl();
                active.ObserveInstance(popup.GetInstanceID);
            });
            select.Item!();
            Assert(model.Preferences.FontId != "iansui" && lines.Any(l => l.Contains("stage=SelectionRefused selectable=False")), "disabled selection must refuse visibly");
            font.SetToggled(true); translation.SetToggled(true);
            Assert(model.Preferences.TranslationEnabled && model.Preferences.FontEnabled &&
                lines.Count(l => l.Contains("stage=Received") && l.Contains("Toggle ")) == 2, "redraw must not create toggle operations");
            select.Item(); select.Item(); unavailable.Item!();
            Assert(model.Preferences.FontId == "iansui" && lines.Any(l => l.Contains("stage=SelectionUnchanged")) &&
                lines.Any(l => l.Contains("availability=NotInstalled")), "accepted, unchanged and missing are distinct");
            refresh.Listener!(); reset.Listener!();
            int oldPopup = popup!.GetInstanceID(); long firstOrigin = active!.Origin;
            UnityAction stale = confirm!;
            font.SetToggled(false); refresh.Listener();
            Assert(model.Preferences.FontEnabled && refreshes == 1, "background controls changed an open dialog");
            cancel!(); active = null;
            Assert(model.Preferences.FontEnabled && model.Preferences.FontId == "iansui" && resets == 0, "cancel changed intent");
            frame++; reset.Listener();
            int newPopup = popup!.GetInstanceID(); long newOrigin = active!.Origin;
            stale(); confirm!(); confirm!(); active = null;
            Assert(oldPopup != newPopup && resets == 1 && !model.Preferences.FontEnabled && !model.Preferences.TranslationEnabled, "only current confirm can commit once");
            Assert(lines.Any(l => l.Contains("stage=PopupDecisionRefused.StaleOrHidden") && l.Contains("origin=" + firstOrigin + " ") &&
                l.Contains("button=unknown originControl=" + reset.GetInstanceID() + " popup=" + oldPopup + " ")), "stale popup identity was borrowed");
            Assert(lines.Any(l => l.Contains("stage=PopupConfirm ") && l.Contains("origin=" + newOrigin + " ") && l.Contains("popup=" + newPopup + " ")), "confirm provenance lost");
            frame++; refresh.Listener(); font.SetToggled(true);
            visible = false; translation.SetToggled(true); visible = true;
            model.SetLanguage(false); font.SetToggled(false);
            Assert(refreshes == 2 && model.Preferences.FontEnabled && !model.Preferences.TranslationEnabled &&
                lines.Any(l => l.Contains("CommandRefused.Page")) && lines.Any(l => l.Contains("EditRefused.Model")), "subsequent independent edit or refusal failed");
            File.WriteAllLines(Path.Combine(evidence, "workshop-registered.original.log"), lines, new UTF8Encoding(false));
        });
    }
}
