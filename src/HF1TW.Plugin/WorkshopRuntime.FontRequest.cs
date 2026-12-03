using System;
using HF1TW.Core;
using UnityEngine;

namespace HF1TW.Plugin
{
    /// <summary>Dispatches core font requests independently of the optional view's live label enumeration.</summary>
    internal sealed partial class WorkshopRuntime
    {
        /// <summary>Display the face witnessed on a rendered lease. Optional details cannot
        /// make the page unavailable when a source or its observation has disappeared.</summary>
        internal string PreparedFaceInformation()
        {
            try { return fonts?.ObservedFace ?? "unknown"; }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.ObservedFace"); return "unknown"; }
        }
        /// <summary>Use one page observation for the requested source and any permitted fallback.
        /// An unavailable page leaves the core free to update or restore its existing target leases.</summary>
        /// <param name="requested">Whether the core font effect is requested after applying current eligibility.</param>
        /// <param name="effective">Source selected after checking the saved choice and available fallbacks.</param>
        /// <param name="retry">Whether an explicit player change permits retrying a previously rejected operation.</param>
        /// <param name="fallbackAvailable">Whether the designated fallback was observed as selectable.</param>
        /// <param name="pageIncomplete">Receives true if native page enumeration failed and its immediate refresh is incomplete.</param>
        /// <returns>Whether the selected or fallback core request was accepted, independent of immediate view refresh.</returns>
        /// <remarks>A page enumeration failure preserves its original exception. The same no-page observation is passed to the primary request and any fallback; existing leases remain eligible for restoration.</remarks>
        internal bool RequestCoreFont(bool requested, string effective, bool retry, bool fallbackAvailable, out bool pageIncomplete)
        {
            pageIncomplete = false;
            if (fonts == null) return false;
            Component[]? targets = null;
            try { targets = view?.TextTargets(); }
            catch (Exception error)
            {
                pageIncomplete = true;
                error.Data["requested.enabled"] = requested; error.Data["requested.fontId"] = effective;
                error.Data["outcome"] = "Current page targets unavailable; dispatching the core request using existing leases";
                DebugSafeException.ReportLocal(error, "Workshop.FontTargets");
            }
            bool applied = fonts.RequestPlayerFont(requested, effective, retry, targets);
            if (requested && !applied && fallbackAvailable && fonts.ActualFontId == null && effective != WorkshopPreferences.DefaultFontId)
                applied = fonts.RequestPlayerFont(true, WorkshopPreferences.DefaultFontId, true, targets);
            return applied;
        }
    }
}
