using System;
using HF1TW.Core;

namespace HF1TW.Plugin
{
    /// <summary>Tracks command dispatch and one outstanding reset decision for a single owned page.</summary>
    internal sealed class WorkshopCommands
    {
        /// <summary>Zero outside a reset request. Only this token may consume the decision.</summary>
        internal long Pending { get; private set; }
        /// <summary>Prevents synchronous reentry from model notifications or native setup.</summary>
        private bool dispatching;
        /// <summary>Suppress background edits during the frame in which the modal closes.</summary>
        private int? closedFrame;

        /// <summary>Returns whether the current frame can accept an independent page edit.</summary>
        internal bool CanDispatch(int? frame) => !dispatching && Pending == 0 && (!frame.HasValue || frame != closedFrame);

        /// <summary>Apply the workshop edit contract after the coordinator refreshed language. A rejected callback retains its reason.</summary>
        internal static void Edit(WorkshopModel model, bool disposed, Action action)
        {
            if (disposed || !model.CanEdit) { WorkshopOperation.Observe(disposed ? "EditRefused.Disposed" : "EditRefused.Model"); return; }
            WorkshopOperation.Observe("EditEnter");
            action();
            WorkshopOperation.Observe("EditReturned");
        }

        /// <summary>Runs one eligible refresh or reset request. Only reset retains its token after dispatch.</summary>
        /// <param name="reset">Whether the command opens the reset confirmation.</param>
        /// <param name="frame">Current Unity frame.</param>
        /// <param name="action">Owned operation receiving its command token.</param>
        internal void Dispatch(long id, bool reset, int? frame, Action<long> action)
        {
            if (!CanDispatch(frame))
            {
                WorkshopOperation.Observe(dispatching ? "CommandRefused.Reentry" : Pending != 0 ? "CommandRefused.Modal" : "CommandRefused.DecisionFrame");
                return;
            }
            dispatching = true;
            if (reset) Pending = id;
            try { WorkshopOperation.Observe("CommandEnter"); action(id); WorkshopOperation.Observe("CommandReturned"); }
            catch { if (reset) Dismiss(); WorkshopOperation.Observe("CommandFailed"); throw; }
            finally { dispatching = false; }
        }

        /// <summary>Consumes only the current token before invoking any reset or model notifications.</summary>
        /// <returns>True if the pending request received this decision.</returns>
        internal bool Decide(long token, int? frame, bool confirmed, Action reset)
        {
            if (token == 0 || token != Pending) { WorkshopOperation.Observe("PopupDecisionRefused.Stale"); return false; }
            Dismiss();
            closedFrame = frame;
            WorkshopOperation.Observe(confirmed ? "PopupConfirm" : "PopupCancel");
            if (confirmed) reset();
            return true;
        }

        /// <summary>Invalidates callbacks on native dismissal, eligibility loss, or page teardown.</summary>
        internal void Dismiss()
        {
            Pending = 0;
        }
    }
}
