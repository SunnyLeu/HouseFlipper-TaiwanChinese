using System;
using System.Reflection;
using HarmonyLib;

namespace HF1TW.Plugin
{
    /// <summary>Unity service used by plugin lifecycle and player controls to access the active font coordinator.</summary>
    internal sealed class I2FontRuntime : IDisposable
    {
        /// <summary>Single coordinator responsible for hook ownership, target discovery and reversible font leases.</summary>
        private readonly TaiwanFontRuntime runtime;
        /// <summary>Wraps a coordinator only after its essential live hook plan has been verified.</summary>
        /// <param name="runtime">Verified production font coordinator wrapped by this bridge.</param>
        private I2FontRuntime(TaiwanFontRuntime runtime) { this.runtime = runtime; }
        /// <summary>Attempts the component font group and returns null when its required contracts cannot be verified.</summary>
        /// <param name="log">Local sink for the component's state and diagnostic messages.</param>
        /// <param name="fault">Callback that reports a genuine font failure to the owning plugin.</param>
        /// <returns>Bridge to the running font coordinator, or null when initialization was refused.</returns>
        /// <remarks>Initialization of this bridge belongs to the font capability. Translation can continue if the native font contract is unavailable.</remarks>
        internal static I2FontRuntime? Start(Action<string> log, Action<FontReject>? fault = null)
        {
            var runtime = TaiwanFontRuntime.Start(log, fault);
            return runtime == null ? null : new I2FontRuntime(runtime);
        }
        /// <summary>Checks the supplied Harmony snapshot of a shared method for the precise installed font callbacks.</summary>
        /// <param name="method">Method whose implementation or installed callbacks are being inspected.</param>
        /// <param name="patches">Current Harmony patch information for the protected method; null means no known callbacks.</param>
        /// <returns>True if the installed font callbacks for the shared method match the expected plan.</returns>
        internal bool PatchesAreExact(MethodBase method, Patches? patches) => runtime.PatchesAreExact(method, patches);
        /// <summary>Advances bounded discovery, restoration, glyph warming and ownership readback on the Unity thread.</summary>
        internal void Tick() => runtime.Tick();
        /// <summary>Returns the coordinator's current language qualification.</summary>
        internal bool IsTaiwan => runtime.IsTaiwan;
        /// <summary>Describes current fallback or activation status separately from the saved preference.</summary>
        internal string PlayerStatus => runtime.PlayerStatus;
        /// <summary>Identifies the current applied source when live leases exist.</summary>
        internal string? ActualFontId => runtime.ActualFontId;
        /// <summary>Identifies the source confirmed in mesh readback for the current language epoch.</summary>
        internal string? ObservedFontId => runtime.ObservedFontId;
        /// <summary>Describes the prepared native face when known.</summary>
        internal string ObservedFace => runtime.ObservedFace;
        /// <summary>Attempts the attribution-only font without switching other targets.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <returns>True if the dedicated label received a validated private attribution font.</returns>
        internal bool PrepareAttribution(TMPro.TMP_Text label) => runtime.PrepareAttribution(label);
        /// <summary>Applies an independent player switch or source change to known targets and the visible workshop.</summary>
        /// <param name="enabled">Whether saved player intent requests the font effect.</param>
        /// <param name="id">Stable font source identifier selected by the player.</param>
        /// <param name="retry">Whether an explicit player change permits retrying a previously rejected operation.</param>
        /// <param name="targets">Visible components to refresh immediately, in addition to any already leased targets.</param>
        /// <returns>True if the core accepted the switch or source change; individual target results are diagnosed separately.</returns>
        internal bool RequestPlayerFont(bool enabled, string id, bool retry, UnityEngine.Component[]? targets = null) => runtime.RequestPlayerFont(enabled, id, retry, targets);
        /// <summary>Checks installation identity and native loadability and returns an explanation when unavailable.</summary>
        /// <param name="id">Stable font source identifier selected by the player.</param>
        /// <param name="reason">Receives the source probe's explanation when unavailable, otherwise null.</param>
        /// <returns>True if the selected installed face passes source and native-engine checks.</returns>
        internal bool ProbeFont(string id, out string? reason) => runtime.ProbeFont(id, out reason);
        /// <summary>Repairs inherited private font references before cloned controls receive independent leases.</summary>
        /// <param name="source">Native object that supplies original text references for the settings clone.</param>
        /// <param name="clone">New workshop-owned copy whose inherited references or listeners must be isolated.</param>
        internal void PrepareClone(UnityEngine.GameObject source, UnityEngine.GameObject clone) => runtime.PrepareClone(source, clone);
        /// <summary>Restores owned references and removes the coordinator's own hooks.</summary>
        public void Dispose() => runtime.Dispose();
    }
}
