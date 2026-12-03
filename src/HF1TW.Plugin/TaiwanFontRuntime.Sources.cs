using System;
using System.Collections.Generic;
using System.Linq;

namespace HF1TW.Plugin
{
    /// <summary>Probes installed faces for the workshop and prepares the same verified source for core requests.</summary>
    internal sealed partial class TaiwanFontRuntime
    {
        /// <summary>Successfully probed local font sources available in this runtime session.</summary>
        private readonly Dictionary<string, JhengHeiFontSource> availableSources = new Dictionary<string, JhengHeiFontSource>(StringComparer.Ordinal);
        /// <summary>Superseded prepared generations may still be referenced by external labels.
        /// Keep them inside the same atlas budget and reuse their exact identity on a later switch.</summary>
        private static readonly List<TaiwanFontAssets> retainedRevisions = new List<TaiwanFontAssets>();
        /// <summary>Owns cleanup-only candidates until their last failed destruction succeeds.
        /// These instances are excluded from both source selection and revision reuse.</summary>
        private static readonly HashSet<TaiwanFontAssets> pendingCleanup = new HashSet<TaiwanFontAssets>();
        /// <summary>The lease provider that supplied a positively validated, owned mesh reference.</summary>
        private TaiwanFontAssets? meshProvider;
        /// <summary>Use only a current positive observation of the exact active provider.</summary>
        internal string? ObservedFontId => meshEpoch == Epoch && ReferenceEquals(meshProvider, cachedAssets) && meshProvider != null && ActualFontId == meshFontId ? ActualFontId : null;
        /// <summary>Describe already parsed faces without acquiring installation evidence or native resources.</summary>
        internal string ObservedFace => ObservedFontId == null ? "unknown: no current CPU mesh source observation" :
            string.Join(";", meshProvider!.PrimarySources.Select(face => face.Face.Family + "/" + face.Face.Style + "/" + face.Face.Weight + "/face" + face.Face.Index));
        /// <summary>Bind the mesh evidence to its lease owner, never to another generation with the same ID.</summary>
        internal void ObserveOwnedMesh(TaiwanFontAssets owner)
        { meshProvider = owner; meshFontId = owner.Source.FontId; meshEpoch = Epoch; }
        /// <summary>Include earlier generations and nonselectable private candidates in legacy allocation decisions.</summary>
        internal long RetainedResourceBytes => OtherAtlasBytes(null);
        /// <summary>Probes the selected local source's Regular face for the workshop catalog.</summary>
        /// <param name="id">Stable identifier of an allowed installed font source.</param>
        /// <param name="reason">Receives null after a successful probe, or the observed absence or failure reason.</param>
        /// <returns>True after resolving the Regular face, checking its source identity and verifying native FontEngine initialization, load and family/style readback. A negative probe removes the cached available source and returns false.</returns>
        /// <remarks>The core request prepares its foundation glyphs and atlas later. Catalog success does not verify glyph coverage or screen rendering.</remarks>
        internal bool ProbeFont(string id, out string? reason) => ProbeSource(id, out reason, out _);

        /// <summary>Return the original exception to a core request while a catalog-only probe can use the short reason.</summary>
        /// <param name="id">Stable font source identifier selected by the workshop.</param>
        /// <param name="reason">Receives an explanation on a negative probe, otherwise null.</param>
        /// <param name="cause">Receives the original probe exception on failure and null on success.</param>
        /// <returns>True for a verified local source; on refusal the caller receives the observed reason.</returns>
        /// <remarks>A negative installation lookup is an expected catalog result. When an observed path cannot be read, the full exception is sent to diagnostics and retained as the cause of a core request refusal.</remarks>
        private bool ProbeSource(string id, out string? reason, out Exception? cause)
        {
            cause = null;
            if (Quitting) { reason = "Application quitting; source discovery closed"; return false; }
            try
            {
                if (!OnThread || disposed) throw new InvalidOperationException("FontCatalogInactiveOrWrongThread id=" + id + " onThread=" + OnThread + " disposed=" + disposed);
                var source = new JhengHeiFontSource(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), fontId: id, installedFace: TaiwanFontAssets.InstalledFace);
                source.ValidateRequiredGlyphs();
                var face = source.PrimaryFace(TaiwanFontWeight.Regular);
                // A fresh installed lookup and digest are required even for the active source.
                // Reusing a completed readback never assumes Unity's current global face is ours.
                if (availableSources.TryGetValue(id, out var prior) && prior.PrimaryFace(TaiwanFontWeight.Regular).SameFace(face))
                { reason = null; return true; }
                TaiwanFontAssets.VerifyInstalledFace(face, TraceFace("Catalog", id, face, null));
                availableSources[id] = source; reason = null; return true;
            }
            catch (FontNotInstalledException error) { availableSources.Remove(id); reason = error.Message; cause = error; return false; }
            catch (Exception error)
            {
                availableSources.Remove(id); cause = error; reason = error.GetType().Name + ": " + error.Message;
                error.Data["outcome"] = "Selected source unavailable; other catalog entries retained";
                Diagnostics.Failure(error, "FontCatalog id=" + id); return false;
            }
        }
        /// <summary>Finds or creates the private assets for the requested installed source while enforcing their retention budget.</summary>
        /// <param name="id">Stable font source identifier selected by the workshop.</param>
        /// <returns>Previously prepared asset provider or one created from this source's verified local face.</returns>
        /// <exception cref="System.InvalidOperationException">The requested source is unavailable. Its probe exception is preserved as the inner cause.</exception>
        private TaiwanFontAssets PrepareAssets(string id)
        {
            if (!availableSources.TryGetValue(id, out var source))
            { if (!ProbeSource(id, out var reason, out var cause)) throw new InvalidOperationException("FontSourceUnavailable:" + id + ":" + reason, cause); source = availableSources[id]; }
            var face = source.PrimaryFace(TaiwanFontWeight.Regular);
            if (sourceAssets.TryGetValue(id, out var cached) && cached.Source.PrimaryFace(TaiwanFontWeight.Regular).SameFace(face)) return cached;
            using var timing = new StartupTiming("FontAssets." + id, text => Diagnostics.State("SourceInitialization " + text));
            // Commit a replacement only after its foundation is ready. Until then the previous
            // provider remains selected, with its leases, private assets and budget intact.
            var result = retainedRevisions.FirstOrDefault(a => a.Source.FontId == id && a.Source.PrimaryFace(TaiwanFontWeight.Regular).SameFace(face));
            if (result == null)
            {
                Diagnostics.ProviderPreparations++;
                result = new TaiwanFontAssets(Diagnostics.Reject, id, source, () => OtherAtlasBytes(result), TraceFace);
                if (cached != null && !result.Ensure(FontTextPolicy.Foundation(), TaiwanFontWeight.Regular))
                {
                    var failure = new InvalidOperationException("FontReplacementFoundation:" + id, result.LastFailure);
                    Diagnostics.Failure(failure, "FontReplacementFoundation id=" + id);
                    ReleaseCandidate(result);
                    throw failure;
                }
            }
            else retainedRevisions.Remove(result);
            if (cached != null) retainedRevisions.Add(cached);
            sourceAssets[id] = result;
            ReleaseUnusedRevisions();
            return result;
        }

        /// <summary>Charge current and superseded providers to the same budget while native
        /// meshes may still reference their textures. Exclude only the provider doing its own accounting.</summary>
        private long OtherAtlasBytes(TaiwanFontAssets? self) =>
            sourceAssets.Values.Concat(retainedRevisions).Where(a => !ReferenceEquals(a, self)).Sum(a => a.EstimatedBytes) +
            pendingCleanup.Where(a => !ReferenceEquals(a, self)).Sum(a => a.PendingAllocationBytes) + (legacy?.EstimatedBytes ?? 0);

        /// <summary>Retain the failing constructor's private ledger even if assignment of the new instance never completed.</summary>
        internal static void RetainUnpublishedCleanup(TaiwanFontAssets candidate) => pendingCleanup.Add(candidate);

        /// <summary>Keep a failed cleanup owned, budgeted and unavailable for publication or normal selection.</summary>
        private void ReleaseCandidate(TaiwanFontAssets candidate)
        {
            pendingCleanup.Add(candidate);
            try { candidate.DestroyUnpublished(); pendingCleanup.Remove(candidate); }
            catch (Exception error) { Diagnostics.Failure(error, "FontCandidateCleanup id=" + candidate.Source.FontId); }
        }

        /// <summary>Try each remaining private ledger once on an explicit retry or shutdown, outside hot glyph operations.</summary>
        private void RetryCandidateCleanup()
        {
            foreach (var candidate in pendingCleanup.ToArray()) ReleaseCandidate(candidate);
        }

        /// <summary>Snapshot actual state for a cold face or resource transition. Missing diagnostics
        /// cannot veto a core operation. No input text or additional TextCore lookup is collected.</summary>
        private FontNativeTrace? TraceFace(string purpose, string id, InstalledFontFace face, TaiwanFontAssets? subject)
        {
            try
            {
                long request = HF1TW.Core.WorkshopOperation.CurrentId;
                return new FontNativeTrace(Diagnostics, "request=" + request +
                    " frame=" + (HF1TW.Core.WorkshopOperation.CurrentFrame ?? UnityEngine.Time.frameCount) +
                    (request == 0 ? " trigger=OutsideWorkshopCallback" : " trigger=WorkshopCallback " + HF1TW.Core.WorkshopOperation.CurrentIntent) +
                    " purpose=" + purpose + " id=" + id + " path=" + face.SourcePath + " resolution=" + face.Resolution + " index=" + face.Face.Index +
                    " sha256=" + face.Sha256 + " bytes=" + face.Bytes.Length + " family=" + face.Face.Family + " style=" + face.Face.Style +
                    " pointSize=" + FontTextPolicy.PointSize + " epoch=" + Epoch + " selected=" + SelectedFontId + " activeProvider=" + (cachedAssets?.Source.FontId ?? "none") +
                    " activeGeneration=" + (cachedAssets?.Generation.ToString() ?? "none") + " subjectGeneration=" + (subject?.Generation.ToString() ?? "none") +
                    " subjectPublished=" + (subject?.Published.ToString() ?? "none") + " pendingGeneration=" +
                    (subject != null && !ReferenceEquals(subject, cachedAssets) && !subject.Published && purpose != "Assets.Release" ? subject.Generation.ToString() : "none") +
                    " fontEffectEnabled=" + playerEnabled + " taiwan=" + IsTaiwan + " providerBusy=" + (subject?.Preparing ?? false) +
                    " writerDepth=" + nativeFrames.Depth + " restorePending=" + failureRestorePending);
            }
            catch (Exception error) { HF1TW.Core.DebugSafeException.ReportLocal(error, "NativeTrace.Context"); return null; }
        }

        /// <summary>Release superseded unpublished candidates after the selection handoff.
        /// Published versions own at least one budgeted atlas and remain eligible for exact reuse.</summary>
        private void ReleaseUnusedRevisions()
        {
            for (int i = retainedRevisions.Count - 1; i >= 0; i--)
            {
                var prior = retainedRevisions[i];
                if (prior.Published || ReferenceEquals(prior, cachedAssets)) continue;
                retainedRevisions.RemoveAt(i);
                ReleaseCandidate(prior);
            }
        }
    }
}
