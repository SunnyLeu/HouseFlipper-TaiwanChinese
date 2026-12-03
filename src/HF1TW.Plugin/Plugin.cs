using System;
using BepInEx;
using HF1TW.Core;

namespace HF1TW.Plugin
{
    /// <summary>Owns the independent translation, font and workshop lifetimes on the Unity thread.</summary>
    [BepInPlugin(ModuleIdentity.Id, ModuleIdentity.Name, ModuleIdentity.Version)]
    public sealed class TaiwanChinesePlugin : BaseUnityPlugin
    {
        /// <summary>The plugin whose scene is included in the incremental text registry.</summary>
        internal static TaiwanChinesePlugin? Instance;
        /// <summary>Active component and native-input font adaptation, independent of translation.</summary>
        private I2FontRuntime? i2Font;
        /// <summary>Active or suspended query runtime. Suspension preserves the verified snapshot until re-enable.</summary>
        private TranslationRuntime? translation, suspendedTranslation;
        /// <summary>Owns settings-view leases and applies persisted independent switches.</summary>
        private WorkshopRuntime? workshop;
        /// <summary>Asynchronous native warning owned by the current font coordinator.</summary>
        private FaultNotice? fontNotice;
        /// <summary>Tracks first font failure and actual native acknowledgement across Unity callbacks.</summary>
        private readonly RuntimeHealth fontHealth = new RuntimeHealth(true);
        /// <summary>Guards against re-entering partially initialized hooks during Unity activation.</summary>
        private bool i2FontAttempted, translationAttempted, workshopAttempted;

        /// <summary>Publishes a status without letting a logging failure cancel another feature.</summary>
        /// <param name="line">Complete local event text for the configured logger.</param>
        private void Log(string line) => NativeLogDelivery.Write(Logger, line);

        /// <summary>Registers the sole plugin instance before any feature can acquire hooks.</summary>
        private void Awake()
        {
            if (Instance != null && !ReferenceEquals(this, Instance))
            {
                Log("[HF1TW] Duplicate plugin instance; existing hooks remain owned by the first instance.");
                return;
            }
            Instance = this;
            DebugSafeException.LocalSink = value => Logger.LogError(value);
            Config.SaveOnConfigSet = false;
            Log("[HF1TW] LOADED version=" + ModuleIdentity.Version);
            OnEnable();
        }

        /// <summary>Each service starts independently; repeated activation never installs duplicate hooks.</summary>
        private void OnEnable()
        {
            if (!ReferenceEquals(Instance, this)) return;
            StartI2Font();
            StartTranslationAndWorkshop();
        }

        /// <summary>Stops active services independently and retains incomplete cleanup for diagnosis.</summary>
        private void OnDisable() => StopIndependentRuntimes();

        /// <summary>Attempts the native component group once; a failed font plan leaves queries available.</summary>
        private void StartI2Font()
        {
            if (i2FontAttempted) return;
            i2FontAttempted = true;
            try { i2Font = I2FontRuntime.Start(Log, FontFailed); }
            catch (Exception error)
            {
                DebugSafeException.ReportLocal(error, "Plugin.FontStartup");
                Log("[HF1TW.Font] status=StartupRejected");
            }
        }
        /// <summary>Resumes an existing snapshot when possible and starts the UI even if query binding failed.</summary>
        private void StartTranslationAndWorkshop()
        {
            if (!translationAttempted)
            {
                translationAttempted = true;
                try
                {
                    if (suspendedTranslation != null) { translation = suspendedTranslation; suspendedTranslation = null; translation.Resume(); }
                    else translation = TranslationRuntime.Start(Log, (method, patches) => i2Font?.PatchesAreExact(method, patches) == true);
                }
                catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.TranslationStartup"); }
            }
            if (!workshopAttempted)
            {
                workshopAttempted = true;
                try { workshop = WorkshopRuntime.Start(translation, i2Font, Log); }
                catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.WorkshopStartup"); }
            }
        }
        /// <summary>Detaches UI listeners, pending warnings, query hooks and font leases independently.</summary>
        private void StopIndependentRuntimes()
        {
            // One failed cleanup must not skip the other independent features.
            // Retain a failed object's reference/attempt flag for diagnosis; do not
            // start a second runtime over a cleanup whose ownership is unresolved.
            void Cleanup(string feature, Action action)
            { try { action(); } catch (Exception error) { error.Data["feature"] = feature; error.Data["outcome"] = "Cleanup incomplete; reference retained; other cleanup continues"; DebugSafeException.ReportLocal(error, "Plugin.IndependentCleanup"); } }
            Cleanup("Workshop", () => { workshop?.Dispose(); workshop = null; workshopAttempted = false; });

            Cleanup("FontNotice", () => { fontNotice?.Dispose(); fontNotice = null; });
            Cleanup("Translation", () =>
            {
                if (translation != null)
                {
                    translation.Dispose();
                    suspendedTranslation = translation;
                    translation = null;
                }
                translationAttempted = false;
            });
            Cleanup("Fonts", () => { i2Font?.Dispose(); i2Font = null; i2FontAttempted = false; });

        }
        /// <summary>Schedules a dismissible warning for the applicable language after a shared font failure.</summary>
        /// <param name="reason">First observed font rejection passed to player notification.</param>
        private void FontFailed(FontReject reason)
        {
            if (i2Font?.IsTaiwan != true || !fontHealth.Fail("TaiwanFontFailure reason=" + reason)) return;
            fontNotice = new FaultNotice(code => Log("[HF1TW.Font] notification=" + code + " visual=VISUAL_UNVERIFIED"), true);
        }
        /// <summary>Stops pending notices and records each feature's final observable counts.</summary>
        private void OnApplicationQuit()
        {
            try { TaiwanFontRuntime.FinalProcessTotals(); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.Quit.Font"); }
            try { fontNotice?.Dispose(); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.Quit.FontNotice"); }
            try { translation?.Quit(); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.Quit.Translation"); }
        }

        /// <summary>Refreshes player intent and pending fault windows independently of hook activation.</summary>
        private void Update()
        {
            try { translation?.Tick(); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.Tick.Translation"); }
            try { workshop?.Tick(); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.Tick.Workshop"); }
            try { i2Font?.Tick(); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.Tick.Fonts"); }
            try { fontNotice?.Update(fontHealth, i2Font?.IsTaiwan == true); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.FontNotice"); }
        }

        /// <summary>Consumes native dialog outcomes on Unity's own thread.</summary>
        private void OnGUI()
        {
            try { translation?.PollNotice(); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.TranslationNotice"); }
            try { fontNotice?.Poll(fontHealth); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.FontNotice"); }
        }

        /// <summary>Releases owned resources and the logger only for the active instance.</summary>
        private void OnDestroy()
        {
            StopIndependentRuntimes();
            if (!ReferenceEquals(Instance, this)) return;
            Instance = null;
            DebugSafeException.LocalSink = null;
        }
    }
}
