using System;
using System.Globalization;
using System.Threading;

namespace HF1TW.Plugin
{
    /// <summary>Classifies the UI context of an observed font target without capturing rendered text.</summary>
    internal enum FontSurface
    {
        /// <summary>No known native UI ancestor identified the surface.</summary>
        Unknown,
        /// <summary>Text associated with the actual main menu component.</summary>
        MainMenu,
        /// <summary>HUD text identified through the observed native hierarchy.</summary>
        Hud,
        /// <summary>The tablet controls, including their native search renderer.</summary>
        Tablet,
        /// <summary>The farm inventory UI, including its native search renderer.</summary>
        Farm,
        /// <summary>Text owned by the supported editable-neon interface.</summary>
        EditableNeon,
        /// <summary>A text renderer attached to a native TMP input field.</summary>
        TmpInput,
        /// <summary>Traditional Unity Text or TextMesh without a more specific UI owner.</summary>
        Legacy,
        /// <summary>Text observed through the managed GUIStyle drawing path.</summary>
        Imgui
    }
    /// <summary>Identifies the native or managed path that observed a component, glyph or mesh.</summary>
    internal enum FontTechnology
    {
        /// <summary>An I2 localization target or language writer was observed.</summary>
        I2,
        /// <summary>A native BUI font operation was observed.</summary>
        Bui,
        /// <summary>A TextMeshProUGUI component was targeted.</summary>
        TmpUgui,
        /// <summary>A world-space TextMeshPro renderer was targeted.</summary>
        Tmp3D,
        /// <summary>A traditional Unity UI Text component was targeted.</summary>
        LegacyText,
        /// <summary>A world-space legacy TextMesh was targeted.</summary>
        LegacyTextMesh,
        /// <summary>A managed GUIStyle draw or measurement operation was observed.</summary>
        Imgui,
        /// <summary>The font path was reached from TMP's native input label update.</summary>
        Input
    }
    /// <summary>Specifies the first observed rejection and categories used for cumulative font counts.</summary>
    internal enum FontReject
    {
        /// <summary>The callback is not running on the verified Unity main thread.</summary>
        WrongThread,
        /// <summary>The observed native language pair does not qualify for a Taiwan font lease.</summary>
        WrongLanguage,
        /// <summary>The target belongs to an unloaded or invalid scene.</summary>
        UnloadedObject,
        /// <summary>Another writer owns the field or changed its current reference.</summary>
        ForeignReference,
        /// <summary>A recursive provider request cannot safely mutate shared font resources.</summary>
        ProviderReentry,
        /// <summary>The requested local face could not supply a required glyph.</summary>
        SourceGlyphMissing,
        /// <summary>Native packing, lookup or target glyph preparation failed.</summary>
        GlyphPreparation,
        /// <summary>The observed allocation would exceed the font resource budget.</summary>
        AtlasBudget,
        /// <summary>The material cannot support the private atlas shader contract.</summary>
        UnsupportedShader,
        /// <summary>Observed Harmony owners overlap a protected method incompatibly.</summary>
        PatchConflict,
        /// <summary>Actual callback shape or cleanup readback did not match the hook plan.</summary>
        PatchReadback,
        /// <summary>Installed or native font/assembly identity required by this path failed verification.</summary>
        SourceIdentity,
        /// <summary>The native renderer or writer returned an exception.</summary>
        NativeException,
        /// <summary>At least one reference still needs safe restoration or retention.</summary>
        DeferredRestore,
        /// <summary>The requested font configuration could not be applied.</summary>
        Configuration,
        /// <summary>Exclusive upper bound for the per-reason counters.</summary>
        MaxValue
    }
    /// <summary>Collects per-session states, original errors and independent startup, disable and exit counts.</summary>
    internal sealed class FontDiagnostics
    {
        /// <summary>Underlying session sink for normal events and complete local exceptions.</summary>
        private readonly Action<string> log;
        /// <summary>Cumulative counts by technology for hits, accepted bindings, observed meshes and restorations; rejections are keyed by reason.</summary>
        private readonly long[] hits = new long[8], accepted = new long[8], bound = new long[8], mesh = new long[8], restored = new long[8], rejected = new long[(int)FontReject.MaxValue];
        /// <summary>Technology counts for currently observed scene handles.</summary>
        private readonly System.Collections.Generic.Dictionary<int, long[]> scenes = new System.Collections.Generic.Dictionary<int, long[]>();
        /// <summary>Counts observations of UI surface categories independently of scene lifetime.</summary>
        private readonly long[] surfaces = new long[9];
        /// <summary>Separate normal, disable and application-exit state emission counts.</summary>
        private readonly int[] emitted = new int[3];
        /// <summary>Identifies the phase whose normal status budget is currently being used.</summary>
        private int phase;
        /// <summary>Language generation to which the current bounded lease sample belongs.</summary>
        private long lifecycleEpoch = -1;
        /// <summary>Number of sampled target transitions within the current language generation.</summary>
        private int lifecycleSamples;
        /// <summary>Separate budget for lifecycle messages, independent of raw exceptions.</summary>
        private int emittedLifecycle;
        /// <summary>Ordinal of the first ordinary rejection, set atomically and independently of faults.</summary>
        private int firstReject = -1;
        /// <summary>Unique ID correlating font events and full exception records for this initialization.</summary>
        private readonly string session = Guid.NewGuid().ToString("N");
        /// <summary>Distinguishes lack of a rejection from the first concrete rejection category.</summary>
        internal FontReject? FirstReject => firstReject < 0 ? (FontReject?)null : (FontReject)firstReject;
        /// <summary>Observed hook, language, preparation and optional-corpus counts; never a rendering guarantee.</summary>
        internal long Planned, Installed, LanguageChanges, ProviderPreparations, CorpusSources, CorpusTerms, CorpusPending;
        /// <summary>Marks an actual shared font failure when summarizing readiness.</summary>
        internal bool Blocked;
        /// <summary>Keeps cleanup summaries from claiming successful activation after a startup failure.</summary>
        internal bool StartupFailed;
        /// <summary>Preserved earliest true error stage, distinct from ordinary target ineligibility.</summary>
        internal string? FirstFault { get; private set; }
        /// <summary>Independent counts for primary errors, logger failures and suppressed normal status messages.</summary>
        internal long Faults, LoggerFailures, SuppressedStates;
        /// <summary>Count of targets whose inherited private references could not safely be remapped.</summary>
        internal long InheritedDeferred;
        /// <summary>Distinct reasons for the session totals; individual target details are recorded separately.</summary>
        private readonly System.Collections.Generic.HashSet<string> inheritedReasons = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        /// <summary>Records why the current clone cannot safely inherit a previously published target lease.</summary>
        /// <param name="target">Unity instance ID of the affected target.</param>
        /// <param name="reason">Specific rejection category or unavailable-source explanation.</param>
        /// <param name="inheritedFont">Font identity observed on the label copied from a previous writer.</param>
        /// <param name="originalAlive">Whether the native font originally observed on the component survives.</param>
        /// <param name="materialAlive">Whether the original material still has a live Unity object.</param>
        /// <param name="materialMatches">Whether the observed material still matches the inherited reference.</param>
        /// <param name="context">Resource identities, local target hierarchy and provider generations observed on this transition.</param>
        internal void DeferInherited(int target, string reason, int inheritedFont, bool originalAlive, bool materialAlive, bool materialMatches, string context)
        {
            Add(ref InheritedDeferred);
            inheritedReasons.Add(reason);
            // The caller deduplicates an unchanged pair and reason but still rechecks eligibility.
            string record = "InheritedSourceDeferred reason=" + reason + " targetId=" + target + " inheritedFontId=" + inheritedFont + " originalAlive=" + originalAlive + " originalMaterialAlive=" + materialAlive + " materialMatches=" + materialMatches + " " + context + " expected=UniqueLiveOriginalAndExactInheritedMaterial outcome=InheritedReferencePreserved independentTargets=Continue";
            try { log("[HF1TW.Font] status=" + record + " session=" + session); }
            catch (Exception error) { Add(ref LoggerFailures); HF1TW.Core.DebugSafeException.ReportLocal(error, "FontDiagnostics.Inherited state=" + record); }
        }
        /// <summary>Uses the active session sink for phase summaries and raw fault records.</summary>
        /// <param name="log">Local sink for the component's state and diagnostic messages.</param>
        internal FontDiagnostics(Action<string> log) { this.log = log; }
        /// <summary>Increments a shared count atomically, saturating at the largest representable count.</summary>
        /// <param name="value">Counter to increment atomically without changing independent counters.</param>
        private static void Add(ref long value) { long before; do { before = Interlocked.Read(ref value); if (before == long.MaxValue) return; } while (Interlocked.CompareExchange(ref value, before + 1, before) != before); }
        /// <summary>Counts an observed callback even when the target is subsequently ineligible.</summary>
        /// <param name="technology">Native display technology associated with this observation.</param>
        internal void Hit(FontTechnology technology) { Add(ref hits[(int)technology]); }
        /// <summary>Counts a component accepted by the technology-specific adapter.</summary>
        /// <param name="technology">Native display technology associated with this observation.</param>
        internal void Accept(FontTechnology technology) { Add(ref accepted[(int)technology]); }
        /// <summary>Counts publications for this rendering technology and records its first bound reference.</summary>
        /// <param name="technology">Native display technology associated with this observation.</param>
        internal void Bind(FontTechnology technology) { Add(ref bound[(int)technology]); if (bound[(int)technology] == 1) State("Bound technology=" + technology); }
        /// <summary>Records positive CPU mesh evidence for this path, independent of visible pixel verification.</summary>
        /// <param name="technology">Native display technology associated with this observation.</param>
        internal void Mesh(FontTechnology technology) { Add(ref mesh[(int)technology]); if (mesh[(int)technology] == 1) State("MeshObserved technology=" + technology); }
        /// <summary>Counts a completed restoration of references owned by this adapter.</summary>
        /// <param name="technology">Native display technology associated with this observation.</param>
        internal void Restore(FontTechnology technology) { Add(ref restored[(int)technology]); }
        /// <summary>Associates a technology observation with the current scene and surface classification.</summary>
        /// <param name="sceneHandle">Unity handle identifying the scene of the observed component.</param>
        /// <param name="surface">Observed game UI context used to classify the font target.</param>
        /// <param name="technology">Native display technology associated with this observation.</param>
        internal void Context(int sceneHandle, FontSurface surface, FontTechnology technology)
        {
            if (!scenes.TryGetValue(sceneHandle, out var values)) scenes.Add(sceneHandle, values = new long[8]);
            Add(ref values[(int)technology]); Add(ref surfaces[(int)surface]);
        }
        /// <summary>Drops the departed scene's counters while retaining cumulative session totals.</summary>
        /// <param name="handle">Unity scene handle to drop from the scene statistics.</param>
        internal void SceneUnloaded(int handle) { if (scenes.Remove(handle)) State("SceneReleased handle=" + handle); }
        /// <summary>Captures the first rejection separately from all true failures.</summary>
        /// <param name="reason">Specific rejection category or unavailable-source explanation.</param>
        internal void Reject(FontReject reason) { Interlocked.CompareExchange(ref firstReject, (int)reason, -1); Add(ref rejected[(int)reason]); }
        /// <summary>Passes the full exception and stage to the session logger, recording a secondary logger failure separately.</summary>
        /// <param name="error">Original exception whose context and cause must be retained.</param>
        /// <param name="stage">Operation boundary where this observation or failure occurred.</param>
        /// <remarks>The first fault stage is retained independently of the cumulative fault count. Full exception records use the ordinary local sink even when the normal-state quota is exhausted.</remarks>
        internal void Failure(Exception error, string stage)
        {
            Fault(stage);
            Add(ref Faults);
            HF1TW.Core.DebugSafeException.ReportLocal(error, "session=" + session + " stage=" + stage, value =>
            {
                try { log((string)value); }
                catch { Add(ref LoggerFailures); throw; }
            });
        }
        /// <summary>Preserves the earliest true fault stage even when cleanup also fails.</summary>
        /// <param name="stage">Operation boundary where this observation or failure occurred.</param>
        internal void Fault(string stage) { if (FirstFault == null) FirstFault = stage; }
        /// <summary>Records a bounded per-language-generation sample of target and reference identities.</summary>
        /// <param name="result">Lifecycle outcome such as a retained or restored component reference.</param>
        /// <param name="epoch">Language or source generation at the observation boundary.</param>
        /// <param name="technology">Native display technology associated with this observation.</param>
        /// <param name="component">Unity instance ID of the affected target.</param>
        /// <param name="original">Instance ID observed on the referenced font or material at this transition.</param>
        /// <param name="owned">Instance ID observed on the referenced font or material at this transition.</param>
        internal void Lifecycle(string result, long epoch, FontTechnology technology, int component, int original, int owned)
        {
            if (lifecycleEpoch != epoch) { lifecycleEpoch = epoch; lifecycleSamples = 0; }
            if (lifecycleSamples++ >= 8) return;
            State("LeaseLifecycle result=" + result + " epoch=" + epoch + " technology=" + technology + " component=" + component + " original=" + original + " owned=" + owned, true);
        }
        /// <summary>Sends a normal state record within its phase budget. Suppressed records are counted explicitly.</summary>
        /// <param name="fixedState">Bounded state record to emit for the current session.</param>
        /// <param name="lifecycle">Whether this event uses the separate lifecycle diagnostic budget.</param>
        internal void State(string fixedState, bool lifecycle = false)
        {
            if (lifecycle ? emittedLifecycle++ >= 96 : emitted[phase]++ >= (phase == 0 ? 96 : 64)) { Add(ref SuppressedStates); return; }
            WriteState(fixedState);
        }

        /// <summary>Record entry/completion of a cold native face probe, independently of
        /// high-frequency status quotas. Cache hits, glyphs and per-frame callbacks do not call this.</summary>
        internal void NativeBoundary(string detail) => WriteState("NativeFaceBoundary " + detail);

        /// <summary>Write a session-bound state event and preserve a sink failure locally.</summary>
        private void WriteState(string fixedState)
        {
            try { log("[HF1TW.Font] status=" + fixedState + " visual=VISUAL_UNVERIFIED session=" + session); }
            catch (Exception hf1Error) { Add(ref LoggerFailures); HF1TW.Core.DebugSafeException.ReportLocal(hf1Error, "FontDiagnostics.Logger session=" + session + " undeliveredState=" + fixedState); }
        }
        /// <summary>Emits the current phase's counts and readiness without turning zero startup counts into exit evidence.</summary>
        /// <param name="exiting">Whether the application is in its terminal exit phase.</param>
        /// <param name="leases">Number of active target leases observed for the summary.</param>
        /// <param name="sceneCount">Number of scenes represented by the current diagnostic observations.</param>
        /// <param name="assets">Current private source, if initialized, supplying the observed allocation and coverage totals.</param>
        /// <param name="terminal">Whether to emit the terminal rather than a normal state snapshot.</param>
        /// <remarks>The counts describe runtime observations. A recorded binding or CPU mesh check alone does not establish screen coverage.</remarks>
        internal void Snapshot(bool exiting, int leases, int sceneCount, TaiwanFontAssets? assets, bool terminal = false)
        {
            int priorPhase = phase; phase = exiting ? 2 : terminal ? 1 : 0;
            string status = StartupFailed ? "StartupRejected" : Blocked ? "CoverageBlocked" : assets?.FoundationReady == true && CorpusSources > 0 && CorpusPending == 0 ? "ProviderReady" : "Armed";
            State((exiting ? "ExitTotals" : terminal ? "DisableTotals" : "Totals") + " readiness=" + status + " planned=" + Planned + " installed=" + Installed + " preparations=" + ProviderPreparations + " leases=" + leases + " scenes=" + sceneCount + " corpusSources=" + CorpusSources + " corpusTerms=" + CorpusTerms + " corpusPending=" + CorpusPending + " glyphs=" + (assets?.GlyphCount ?? 0) + " required=" + (assets?.RequiredCount ?? 0) + " pages=" + (assets?.PageCount ?? 0) + " atlasBytes=" + (assets?.AtlasBytes ?? 0) + " languageChanges=" + LanguageChanges + " firstReject=" + (FirstReject?.ToString() ?? "none") + " firstFault=" + (FirstFault ?? "none") + " faults=" + Faults + " loggerFailures=" + LoggerFailures + " suppressedStates=" + SuppressedStates);
            foreach (FontTechnology technology in Enum.GetValues(typeof(FontTechnology)))
            {
                int i = (int)technology;
                State("PipelineTotals technology=" + technology + " hits=" + hits[i].ToString(CultureInfo.InvariantCulture) + " accepted=" + accepted[i] + " bindings=" + bound[i] + " meshObserved=" + mesh[i] + " restored=" + restored[i]);
            }
            if (InheritedDeferred != 0) State("InheritedSourceTotals deferred=" + InheritedDeferred + " reasons=" + string.Join(",", inheritedReasons));
            for (int i = 0; i < rejected.Length; i++) if (rejected[i] != 0) State("RejectTotals reason=" + (FontReject)i + " count=" + rejected[i]);
            for (int i = 0; i < surfaces.Length; i++) if (surfaces[i] != 0) State("SurfaceTotals surface=" + (FontSurface)i + " bindings=" + surfaces[i]);
            foreach (var scene in scenes) State("SceneTotals handle=" + scene.Key + " bindings=" + string.Join(",", scene.Value));
            phase = priorPhase;
        }
    }
}
