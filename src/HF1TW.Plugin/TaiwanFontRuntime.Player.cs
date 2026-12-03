using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HF1TW.Core;
using TMPro;
using UnityEngine;

namespace HF1TW.Plugin
{
    /// <summary>Applies live player font requests and qualifies target-specific CPU mesh observations.</summary>
    internal sealed partial class TaiwanFontRuntime
    {
        /// <summary>Flushes the last active font coordinator's exit observations for Unity's quitting event.</summary>
        internal static void FinalProcessTotals() { processQuitting = true; (current ?? lastForExit)?.Quit(); }
        /// <summary>Closes publication before shutdown restoration can synchronously enable another component.</summary>
        internal bool Quitting { get; private set; }
        /// <summary>Controls requests and publication even when there is no active component lease yet.</summary>
        private bool PublicationOpen => !Quitting && !disposed;
        /// <summary>Captures final font totals and attempts to restore owned references before the application exits.</summary>
        internal void Quit()
        {
            if (Quitting) return;
            Quitting = true;
            pending.Clear(); pendingLegacy.Clear(); previewReadbacks.Clear();
            fallbackFontId = null; failureRestorePending = false;
            try { tmp?.RestoreAll(); }
            catch (Exception error) { Diagnostics.Failure(error, "Quit.TMP"); }
            try { legacy?.RestoreAll(); }
            catch (Exception error) { Diagnostics.Failure(error, "Quit.Legacy"); }
            RetryCandidateCleanup();
            Diagnostics.Snapshot(true, (tmp?.Count ?? 0) + (legacy?.Count ?? 0), registry?.SceneCount ?? 0, cachedAssets);
        }
        /// <summary>Tracks labels waiting for a native mesh callback. Empty text is not a failed render.</summary>
        private readonly HashSet<TMP_Text> previewReadbacks = new HashSet<TMP_Text>(ReferenceComparer<TMP_Text>.Instance);
        /// <summary>Validates the shared source, switches new leases and refreshes current labels. Failure in one label preserves other targets.</summary>
        /// <param name="enabled">Whether to enable adaptation or restore existing font leases.</param>
        /// <param name="id">Stable identifier of the selected local font source.</param>
        /// <param name="retry">Whether an explicit player change permits retrying a previously rejected operation.</param>
        /// <param name="targets">Visible components to refresh immediately, in addition to any already leased targets.</param>
        /// <returns>True when the core accepted the request; target-specific preview failures remain independently observable.</returns>
        /// <remarks>Validate a candidate source and its foundation before changing active leases. Individual target or material failures do not revoke a valid source for the other labels.</remarks>
        internal bool RequestPlayerFont(bool enabled, string id, bool retry, Component[]? targets = null)
        {
            if (!OnThread || !PublicationOpen) return false;
            if (ObservedFontId is string observed) successfulFontId = observed;
            if (enabled && FontSourceCatalog.Find(id) == null) { playerStatus = "FontNotAllowed"; return false; }
            if (enabled && requestFailed && !retry) return false;
            if (retry && pendingCleanup.Count != 0) RetryCandidateCleanup();
            requestFailed = false;
            var currentTargets = (targets ?? Array.Empty<Component>()).Concat(tmp?.Targets ?? Array.Empty<Component>()).Concat(legacy?.Targets ?? Array.Empty<Component>()).Concat(registry?.Targets ?? Array.Empty<Component>())
                .Where(target => target != null && target.gameObject.activeInHierarchy).Distinct(ReferenceComparer<Component>.Instance).ToArray();
            if (enabled && (id != SelectedFontId || cachedAssets == null ||
                (availableSources.TryGetValue(id, out var verified) ? !cachedAssets.Source.PrimaryFace(TaiwanFontWeight.Regular).SameFace(verified.PrimaryFace(TaiwanFontWeight.Regular)) : !playerEnabled)))
            {
                TaiwanFontAssets? candidate = null;
                try
                {
                    // Validate the shared source before releasing any lease. Target-specific
                    // glyphs and materials are checked by the adapter for each native label.
                    candidate = PrepareAssets(id);
                    if (!candidate.Ensure(FontTextPolicy.Foundation(), TaiwanFontWeight.Regular)) throw new InvalidOperationException("FontCandidateGlyphPreparation:" + id, candidate.LastFailure);
                    tmp?.RestoreAll(); legacy?.RestoreAll();
                    // Preserve each adapter's pending restoration ledger, even when a
                    // destroyed material prevents one label from completing this switch.
                    SelectPreparedSource(id, candidate);
                    Interlocked.Increment(ref epoch);
                }
                catch (Exception error)
                {
                    requestFailed = true; playerStatus = "ApplyFailed"; Diagnostics.Failure(error, "FontCandidate id=" + id);
                    if (candidate != null && !candidate.Published && !ReferenceEquals(candidate, cachedAssets))
                    {
                        if (sourceAssets.TryGetValue(id, out var selected) && ReferenceEquals(selected, candidate)) sourceAssets.Remove(id);
                        ReleaseCandidate(candidate);
                    }
                    if (successfulFontId != null && successfulFontId != id)
                    {
                        playerEnabled = true;
                        // Preparation has not published or released the active source.
                        // Keep its leases instead of forcing an unnecessary mesh restore.
                        if (SelectedFontId != successfulFontId || failed) { fallbackFontId = successfulFontId; failureRestorePending = true; }
                    }
                    return false;
                }
            }
            if (playerEnabled != enabled) Interlocked.Increment(ref epoch);
            playerEnabled = enabled;
            if (!enabled)
            {
                tmp?.RestoreAll(); legacy?.RestoreAll(); nativeFrames.Cancel();
                pending.Clear(); pendingLegacy.Clear(); previewReadbacks.Clear(); lastTaiwan = false; playerStatus = "PlayerDisabled"; return true;
            }
            if (failed && retry)
            {
                // A retry reuses immutable method/source evidence. Ownership is observed
                // again; no full Start/Dispose or source-file hash loop is performed.
                if (Diagnostics.Installed == 0)
                {
                    installationStarted = false;
                    if (!InstallComponents(OwnersSafe, Install, Remove, PatchPresent, out bool rollback))
                    { playerStatus = rollback ? "HookRetryRejected" : "HookRollbackIncomplete"; return false; }
                    InstallImgui();
                }
                if (!OwnersSafe()) { playerStatus = "HookRetryRejected"; return false; }
                failed = false; Diagnostics.Blocked = false; ownershipConflictReported = false;
                PrepareImgui();
                playerStatus = "RetryPendingReadback";
            }
            if (failed) return false;
            if (IsTaiwan && !Provider()) return false;
            if (retry) tmp?.RetryRejectedTargets();
            // The request has already performed this eligibility transition. Tick must
            // not restore the same live targets after the synchronous preview.
            lastTaiwan = playerEnabled && !failed && Taiwan;
            registry?.Reset(); playerStatus = "ReadyVisualUnverified";
            previewReadbacks.Clear();
            if (currentTargets.Length != 0) Preview(currentTargets);
            return !failed;
        }
        /// <summary>Switches new font demand to an already validated source. Existing target leases
        /// retain the assets that originally owned their references until restoration succeeds.</summary>
        /// <param name="id">Stable identifier of the selected local font source.</param>
        /// <param name="candidate">Prepared source whose shared foundation has already passed validation.</param>
        private void SelectPreparedSource(string id, TaiwanFontAssets candidate)
        {
            cachedAssets = candidate;
            SelectedFontId = id;
            candidate.Reporter(Diagnostics.Reject, TraceFace);
            tmp?.SelectAssets(candidate);
            imgui?.Dispose();
            imgui = null;
            if (tmp != null) PrepareImgui();
            ReleaseUnusedRevisions();
        }

        /// <summary>Updates active labels individually and distinguishes pending mesh generation from a failed readback.</summary>
        /// <param name="targets">Visible components to refresh immediately, in addition to any already leased targets.</param>
        /// <returns>True for a nonempty target set only when all requested targets completed and the core remains available.</returns>
        /// <remarks>A pending native generation is distinct from a rejected or verified CPU-side mesh. These observations do not establish on-screen appearance.</remarks>
        internal bool Preview(Component[] targets)
        {
            if (!Active || !Provider()) return false;
            int complete = 0, preserved = 0; bool verified = false;
            foreach (var target in targets)
            {
                try
                {
                    Apply(target);
                    if (failed) return false;
                    if (target is TMP_Text label)
                    {
                        if (Mutating || nativeFrames.Depth != 0)
                        { previewReadbacks.Add(label); PreviewState(label, PreviewMeshState.PendingNativeMesh, "Parser or native writer active; mesh readback deferred"); continue; }
                        if (label.isActiveAndEnabled) { label.SetAllDirty(); label.ForceMeshUpdate(); }
                        var state = tmp!.PreviewState(label);
                        if (state == PreviewMeshState.PendingNativeMesh)
                        {
                            previewReadbacks.Add(label); PreviewState(label, state, "AwaitNativeMesh; lease retained; pixels unverified"); continue;
                        }
                        if (state == PreviewMeshState.NativeOrForeign || state == PreviewMeshState.NotRendering)
                        { ++preserved; PreviewState(label, state, "Native or nonrendering target preserved; other targets continue"); continue; }
                        if (state == PreviewMeshState.InvalidMesh) { RejectPreviewMesh(label, state); continue; }
                        verified |= state == PreviewMeshState.Complete;
                    }
                    else if (legacy?.Bound(target) != true)
                    {
                        ++preserved;
                        continue;
                    }
                    ++complete;
                }
                catch (Exception error)
                {
                    error.Data["targetId"] = target == null ? "destroyed" : target.GetInstanceID().ToString();
                    error.Data["outcome"] = "Only this preview target restored; remaining targets continue";
                    Diagnostics.Failure(error, "WorkshopPreview"); if (target is TMP_Text label) tmp!.RejectTarget(label, false, error.Message);
                }
            }
            playerStatus = previewReadbacks.Count != 0 ? "PreviewReadbackPending" : preserved != 0 ? "PreviewNativeTargetsPreserved" : targets.Length == 0 ? "ReadyVisualUnverified" : complete != targets.Length ? "PreviewReadbackIncomplete" : cachedAssets!.NativeGlyphCount != 0 ? "PartialGlyphCoverage" : "AppliedVisualUnverified";
            if (verified && !failed) successfulFontId = SelectedFontId;
            return complete == targets.Length && complete != 0 && !failed;
        }
        /// <summary>Records the specific target, mesh state and outcome without capturing input text.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <param name="state">CPU-side mesh readback or preview state for the affected label.</param>
        /// <param name="outcome">Disposition of the affected capability after this decision.</param>
        private void PreviewState(TMP_Text label, PreviewMeshState state, string outcome)
        {
            Diagnostics.State("PreviewReadback targetId=" + label.GetInstanceID() + " targetType=" + label.GetType().Name + " state=" + state +
                " ownsFont=" + tmp!.Owns(label) + " characters=" + (label.textInfo?.characterCount ?? 0) + " componentEnabled=" + label.isActiveAndEnabled + " outcome=" + outcome);
        }
        /// <summary>Diagnoses invalid geometry or material on one target and restores only that label.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <param name="state">CPU-side mesh readback or preview state for the affected label.</param>
        private void RejectPreviewMesh(TMP_Text label, PreviewMeshState state)
        {
            var error = new InvalidOperationException("WorkshopPreviewMeshReadback");
            error.Data["targetId"] = label.GetInstanceID(); error.Data["targetType"] = label.GetType().FullName;
            error.Data["expected"] = "rendered non-sprite character with verified owned/native glyph and material";
            error.Data["observed"] = "state=" + state + ";ownsFont=" + tmp!.Owns(label) + ";characters=" + (label.textInfo?.characterCount ?? 0) + ";componentEnabled=" + label.isActiveAndEnabled;
            error.Data["outcome"] = "Only this target restored; other targets and translation preserved";
            Diagnostics.Failure(error, "WorkshopPreviewReadback"); tmp.RejectTarget(label, false, error.Message);
        }
        /// <summary>Completes a deferred readback after native rendering returns, without reentering its parser.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <param name="verifiedMesh">Whether the actual CPU-side character, glyph and material references were verified.</param>
        private void ObservePreviewMesh(TMP_Text label, bool verifiedMesh)
        {
            if (!previewReadbacks.Contains(label)) return;
            try
            {
                var state = verifiedMesh ? PreviewMeshState.Complete : tmp!.PreviewState(label);
                if (state == PreviewMeshState.PendingNativeMesh) return;
                previewReadbacks.Remove(label);
                if (state == PreviewMeshState.InvalidMesh) RejectPreviewMesh(label, state);
                else PreviewState(label, state, "Native generation observed; pixels remain unverified");
                if (state == PreviewMeshState.Complete) { successfulFontId = SelectedFontId; if (previewReadbacks.Count == 0) playerStatus = "AppliedVisualUnverified"; }
            }
            catch (Exception error)
            { error.Data["targetId"] = label.GetInstanceID(); Diagnostics.Failure(error, "WorkshopDeferredPreviewReadback"); tmp?.RejectTarget(label, false, error.Message); previewReadbacks.Remove(label); }
        }
        /// <summary>Releases eligible leases on language departure and restarts incremental discovery on return.</summary>
        /// <param name="taiwan">Whether the current language qualifies for Taiwan font adaptation.</param>
        private void ObservePlayerEligibility(bool taiwan)
        {
            if (taiwan == lastTaiwan) return;
            Interlocked.Increment(ref epoch); tmp?.RestoreAll(); legacy?.RestoreAll(); pending.Clear(); pendingLegacy.Clear();
            lastTaiwan = taiwan; LanguageTrace("TickFallback");
            if (taiwan) { registry?.Reset(); CollectCorpus(); }
        }
    }
}
