using System;
using System.Linq;
using HF1TW.Core;
using UnityEngine.Events;

namespace HF1TW.Plugin
{
    /// <summary>Registers this page's exact native delegates. Operations begin when a delegate is invoked;
    /// opening a menu or supplying a model value to the native control never creates a player selection.</summary>
    internal sealed class WorkshopPageCallbacks
    {
        private readonly WorkshopModel model;
        private readonly Action<string> report;
        private readonly Action<Action> edit;
        private readonly Func<int> pageId, frame;
        private readonly Func<string?> blocked;
        private readonly WorkshopCommands commands;
        /// <summary>Native UI failure boundary, if supplied by the page.</summary>
        private readonly Action<Action> decisionBoundary;

        /// <summary>Bind only the owning page's edit, eligibility and identity observations.</summary>
        internal WorkshopPageCallbacks(WorkshopModel model, Action<string> report, Action<Action> edit,
            Func<int> pageId, Func<int> frame, Func<string?> blocked, WorkshopCommands commands, Action<Action>? decisionBoundary = null)
        {
            this.model = model; this.report = report; this.edit = edit; this.pageId = pageId;
            this.frame = frame; this.blocked = blocked; this.commands = commands;
            this.decisionBoundary = decisionBoundary ?? (a => a());
        }

        /// <summary>Route an eligible request after the coordinator updates language. The modal and
        /// reentry gate owns this invocation through model notification and synchronous native work.</summary>
        private void Dispatch(bool reset, Action<long> apply)
        {
            edit(() =>
            {
                string? refusal = blocked();
                if (refusal != null) { WorkshopOperation.Observe("CommandRefused." + refusal); return; }
                commands.Dispatch(WorkshopOperation.CurrentId, reset, WorkshopOperation.CurrentFrame, apply);
            });
        }

        /// <summary>Attach the actual native Setup callback. Setup and SetToggled can invoke it
        /// during a redraw, even inside another player's operation; skip those echoes before tracing.</summary>
        internal void BindToggle(bool translation, Func<int> controlId, Action<UnityAction<bool>> setup)
        {
            setup(value =>
            {
                if (model.IsRefreshing) return;
                using var op = new WorkshopOperation(translation ? "TranslationToggle" : "FontToggle", 0, model,
                    report, pageId, controlId, frame, request: value.ToString());
                Dispatch(false, _ =>
                {
                    bool previous = translation ? model.Preferences.TranslationEnabled : model.Preferences.FontEnabled;
                    bool accepted = translation ? model.SetTranslation(value) : model.SetFont(value);
                    WorkshopOperation.Observe(!accepted ? "ToggleRefused" : previous == value ? "ToggleUnchanged" : "ToggleAccepted");
                });
            });
        }

        /// <summary>Bind an allowlisted entry at AddItem. Native ComboBombo supplies a parameterless
        /// callback; the physical option's instance is unavailable. The opening control is separate.</summary>
        internal void BindSelection(string fontId, Func<int> dropdownId, Action<Action> addItem)
        {
            addItem(() =>
            {
                using var op = new WorkshopOperation("SelectFont", 0, model, report, pageId, null, frame, dropdownId, request: fontId);
                Dispatch(false, _ =>
                {
                    string previous = model.Preferences.FontId;
                    if (model.SelectFont(fontId))
                        WorkshopOperation.Observe(previous == fontId ? "SelectionUnchanged" : "SelectionAccepted");
                    else
                        WorkshopOperation.Observe("SelectionRefused selectable=" + model.FontSelectionEnabled +
                            " availability=" + (model.Fonts.FirstOrDefault(f => f.Id == fontId)?.Availability.ToString() ?? "Missing"));
                });
            });
        }

        /// <summary>Register the native command button listener at its own control. Reset alone
        /// holds a pending decision token until the native dialog completes or is dismissed.</summary>
        internal void BindCommand(bool reset, Func<int> controlId, Action<UnityAction> register, Action<long> apply)
        {
            register(() =>
            {
                using var op = new WorkshopOperation(reset ? "ResetButton" : "RefreshButton", 0, model, report, pageId, controlId, frame);
                Dispatch(reset, apply);
            });
        }

        /// <summary>Identity of one native show attempt. Capture the returned popup once, so an
        /// old decision cannot inherit a newer popup's identity or claim the initiating button as its own.</summary>
        internal sealed class PopupRequest
        {
            internal readonly long Origin;
            internal readonly int? OriginControl;
            internal int? Instance { get; private set; }

            /// <summary>Bind the accepted reset request and the original measured button instance.</summary>
            internal PopupRequest(long origin) { Origin = origin; OriginControl = WorkshopOperation.CurrentButton; }

            /// <summary>Snapshot the actual popup component after a successful native show.</summary>
            internal void ObserveInstance(Func<int> read)
            {
                try { Instance = read(); }
                catch (Exception ex) { DebugSafeException.ReportLocal(ex, "Workshop.CommandMetadata.Popup"); }
            }
        }

        /// <summary>Create one request and bind both data entries to that request before native Show.
        /// The native host reports the observed popup instance on the returned request.</summary>
        internal PopupRequest BindPopup(long origin, Action<bool, UnityAction> assign, Func<PopupRequest, bool> live)
        {
            var request = new PopupRequest(origin);
            BindDecision(request, true, listener => assign(true, listener), () => live(request));
            BindDecision(request, false, listener => assign(false, listener), () => live(request));
            return request;
        }

        /// <summary>Assign the native popup data's actual UnityAction. The API supplies the
        /// decision kind but no decision button. Confirm can reset only a live matching token.</summary>
        private void BindDecision(PopupRequest request, bool confirmed, Action<UnityAction> assign, Func<bool> live)
        {
            assign(() => decisionBoundary(() =>
            {
                Func<int>? origin = request.OriginControl.HasValue ? () => request.OriginControl.Value : null;
                using var op = new WorkshopOperation(confirmed ? "PopupConfirmCallback" : "PopupCancelCallback",
                    request.Origin, model, report, pageId, null, frame, origin, request.Instance);
                if (!live() || request.Origin != commands.Pending) { WorkshopOperation.Observe("PopupDecisionRefused.StaleOrHidden"); return; }
                commands.Decide(request.Origin, WorkshopOperation.CurrentFrame, confirmed, () => edit(() =>
                {
                    if (model.Reset(true)) WorkshopOperation.Observe("ResetApplied");
                }));
                WorkshopOperation.Observe("PopupDecisionReturned");
            }));
        }
    }
}
