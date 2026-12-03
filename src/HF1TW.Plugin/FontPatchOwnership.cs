using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace HF1TW.Plugin
{
    /// <summary>Distinguishes each Harmony callback slot, including IL manipulation.</summary>
    internal enum FontPatchKind
    {
        /// <summary>Callback that runs before the original method.</summary>
        Prefix,
        /// <summary>Callback that runs after the original method.</summary>
        Postfix,
        /// <summary>Managed CIL rewriting callback installed on the method.</summary>
        Transpiler,
        /// <summary>Completion callback that can observe the native exception.</summary>
        Finalizer,
        /// <summary>HarmonyX IL-manipulator callback on the method.</summary>
        ILManipulator
    }
    /// <summary>Identifies the ownership or readback condition that prevented a safe hook transaction.</summary>
    internal enum FontPatchFailure
    {
        /// <summary>A foreign callback overlaps a method the group must protect.</summary>
        ForeignOverlap,
        /// <summary>This owner's callback identity, kind, priority or order has changed.</summary>
        OwnShape,
        /// <summary>The owner was already present before this transaction began.</summary>
        OwnBeforeInstall,
        /// <summary>The owner appears on a method outside the verified plan.</summary>
        UnexpectedOwnMethod,
        /// <summary>The actual patch snapshot could not be read or verified.</summary>
        Readback
    }
    /// <summary>Pairs an exact live method with the callbacks this module expects to own.</summary>
    internal sealed class FontPatchExpectation
    {
        /// <summary>Exact live method whose callback configuration is being recorded or checked.</summary>
        internal readonly MethodBase Method;
        /// <summary>Expected callback per Harmony slot; unused slots are deliberately null.</summary>
        private readonly MethodInfo?[] callbacks;
        /// <summary>Describes each callback slot; null slots are expected to remain unoccupied by this owner.</summary>
        /// <param name="method">Method whose implementation or installed callbacks are being inspected.</param>
        /// <param name="prefix">Optional callback to run before the original method.</param>
        /// <param name="postfix">Optional callback to run after the original method.</param>
        /// <param name="transpiler">Optional instruction-level Harmony callback.</param>
        /// <param name="finalizer">Optional finalizer to record or unwind the native call.</param>
        internal FontPatchExpectation(MethodBase method, MethodInfo? prefix, MethodInfo? postfix, MethodInfo? transpiler, MethodInfo? finalizer)
        { Method = method; callbacks = new[] { prefix, postfix, transpiler, finalizer, null }; }
        /// <summary>Returns the expected callback for a specific Harmony hook kind.</summary>
        /// <param name="kind">Hook slot or native discriminator selected by the caller.</param>
        /// <returns>The callback required for that slot, or null when the slot should remain empty.</returns>
        internal MethodInfo? Callback(FontPatchKind kind) => callbacks[(int)kind];
    }
    /// <summary>Permits one verified cooperating callback on one particular overlapping live method.</summary>
    internal sealed class FontPatchAllowance
    {
        /// <summary>Exact live method whose callback configuration is being recorded or checked.</summary>
        internal readonly MethodBase Method;
        /// <summary>Required Harmony owner for the cooperating callback.</summary>
        internal readonly string Owner;
        /// <summary>Precise Harmony callback slot affected by the allowance or conflict.</summary>
        internal readonly FontPatchKind Kind;
        /// <summary>Exact callback identity permitted on the cooperating owner's method.</summary>
        internal readonly MethodInfo Callback;
        /// <summary>Binds coexistence to the original method, owner, kind and reflected callback identity.</summary>
        /// <param name="method">Method whose implementation or installed callbacks are being inspected.</param>
        /// <param name="owner">Exact Harmony owner ID for this callback group.</param>
        /// <param name="kind">Hook slot or native discriminator selected by the caller.</param>
        /// <param name="callback">Original callback method whose owner and registration are being verified.</param>
        internal FontPatchAllowance(MethodBase method, string owner, FontPatchKind kind, MethodInfo callback)
        { Method = method; Owner = owner; Kind = kind; Callback = callback; }
    }
    /// <summary>Reports the first observed target and callback kind that violated the requested ownership shape.</summary>
    internal sealed class FontPatchConflict
    {
        /// <summary>Exact live method whose callback configuration is being recorded or checked.</summary>
        internal readonly MethodBase? Method;
        /// <summary>Precise Harmony callback slot affected by the allowance or conflict.</summary>
        internal readonly FontPatchKind Kind;
        /// <summary>Concrete reason an ownership check could not authorize this operation.</summary>
        internal readonly FontPatchFailure Reason;
        /// <summary>Records an observed conflict without inferring a foreign callback's behavior.</summary>
        /// <param name="method">Method whose implementation or installed callbacks are being inspected.</param>
        /// <param name="kind">Hook slot or native discriminator selected by the caller.</param>
        /// <param name="reason">Specific rejection category or unavailable-source explanation.</param>
        internal FontPatchConflict(MethodBase? method, FontPatchKind kind, FontPatchFailure reason)
        { Method = method; Kind = kind; Reason = reason; }
    }

    // This is the production decision, exercised offline with the real pinned HarmonyX Patch/Patches types.
    // External patches are inspected only at exact protected methods. No assembly-wide owner rule exists.
    /// <summary>Checks callback identity and ordering only on the font operation's protected methods and own registrations.</summary>
    internal sealed class FontPatchOwnership
    {
        /// <summary>Complete set of Harmony slot kinds inspected by the verifier.</summary>
        private static readonly FontPatchKind[] kinds = (FontPatchKind[])Enum.GetValues(typeof(FontPatchKind));
        /// <summary>Module-specific owner whose installed callbacks must match the plan.</summary>
        private readonly string owner;
        /// <summary>Required priority for this owner's installed callbacks.</summary>
        private readonly int priority;
        /// <summary>Expected slots indexed by the live method identity, not its name or token alone.</summary>
        private readonly Dictionary<MethodBase, FontPatchExpectation> plans;
        /// <summary>Union of planned targets and native write/read paths affected by publication or restoration.</summary>
        private readonly HashSet<MethodBase> protectedMethods;
        /// <summary>Narrow cooperating callback exceptions for the actual overlapping original method.</summary>
        private readonly FontPatchAllowance[] allowances;
        /// <summary>Captures this group's planned callbacks and protected native methods with explicit per-method coexistence rules.</summary>
        /// <param name="owner">Exact Harmony owner ID for this callback group.</param>
        /// <param name="priority">Required Harmony priority of the owned callbacks.</param>
        /// <param name="plans">Ordered hook plans being installed or validated as a group.</param>
        /// <param name="nativePaths">Native writers whose ownership affects these component hooks.</param>
        /// <param name="allowances">Known foreign callbacks permitted on their exact shared methods.</param>
        internal FontPatchOwnership(string owner, int priority, IEnumerable<FontPatchExpectation> plans,
            IEnumerable<MethodBase> nativePaths, IEnumerable<FontPatchAllowance> allowances)
        {
            this.owner = owner; this.priority = priority;
            this.plans = plans.ToDictionary(p => p.Method);
            protectedMethods = new HashSet<MethodBase>(this.plans.Keys);
            protectedMethods.UnionWith(nativePaths);
            this.allowances = allowances.ToArray();
        }
        /// <summary>Enumerates only the requested patch slot; absent patch info represents an empty slot.</summary>
        /// <param name="patches">Current Harmony patch information for the protected method; null means no known callbacks.</param>
        /// <param name="kind">Hook slot or native discriminator selected by the caller.</param>
        /// <returns>Observed callbacks in the named Harmony slot, or an empty sequence.</returns>
        internal static IEnumerable<Patch> Values(Patches? patches, FontPatchKind kind)
        {
            if (patches == null) return Array.Empty<Patch>();
            switch (kind)
            {
                case FontPatchKind.Prefix: return patches.Prefixes;
                case FontPatchKind.Postfix: return patches.Postfixes;
                case FontPatchKind.Transpiler: return patches.Transpilers;
                case FontPatchKind.Finalizer: return patches.Finalizers;
                default: return patches.ILManipulators;
            }
        }
        /// <summary>Requires an unambiguous matching callback and owner before removal by method.</summary>
        /// <param name="patches">Current Harmony patch information for the protected method; null means no known callbacks.</param>
        /// <param name="kind">Hook slot or native discriminator selected by the caller.</param>
        /// <param name="owner">Exact Harmony owner ID for this callback group.</param>
        /// <param name="callback">Original callback method whose owner and registration are being verified.</param>
        /// <param name="priority">Required Harmony priority of the owned callbacks.</param>
        /// <returns>True only if removing this callback will not also remove a foreign or ambiguous registration.</returns>
        /// <remarks>Removal by callback would also affect another matching registration on the same method. An ambiguous readback therefore preserves the registration.</remarks>
        internal static bool MayRemoveCallback(Patches? patches, FontPatchKind kind, string owner, MethodInfo callback, int priority)
        {
            // Unpatch(original, callback) searches all patch kinds, not just the
            // kind being visited by the cleanup loop.
            var matching = kinds.SelectMany(k => Values(patches, k)).Where(p => p.PatchMethod == callback).ToArray();
            return matching.Length == 1 && Values(patches, kind).Contains(matching[0]) && matching[0].owner == owner && matching[0].priority == priority &&
                matching[0].before.Length == 0 && matching[0].after.Length == 0 && !matching[0].wrapTryCatch;
        }
        /// <summary>Reports whether any hook slot contains the coordinator's owner identifier.</summary>
        /// <param name="patches">Current Harmony patch information for the protected method; null means no known callbacks.</param>
        /// <returns>True when any observed slot includes this coordinator's owner ID.</returns>
        internal bool HasOwn(Patches? patches) => kinds.Any(k => Values(patches, k).Any(p => p.owner == owner));
        /// <summary>Confirms that all of this module's expected slots, priority and ordering still match this target.</summary>
        /// <param name="method">Method whose implementation or installed callbacks are being inspected.</param>
        /// <param name="patches">Current Harmony patch information for the protected method; null means no known callbacks.</param>
        /// <returns>True when all callback slots owned by this coordinator match their plan.</returns>
        internal bool Exact(MethodBase method, Patches? patches)
        {
            if (!plans.TryGetValue(method, out var plan) || patches == null) return false;
            return kinds.All(kind => ExactKind(plan, patches, kind));
        }
        /// <summary>Compares one callback slot, including unexpected duplicates, altered ordering or wrapper flags.</summary>
        /// <param name="plan">Expected method and callbacks for one hook.</param>
        /// <param name="patches">Current Harmony patch information for the protected method; null means no known callbacks.</param>
        /// <param name="kind">Hook slot or native discriminator selected by the caller.</param>
        /// <returns>True when the owned entries for this slot match the expected method and ordering.</returns>
        private bool ExactKind(FontPatchExpectation plan, Patches patches, FontPatchKind kind)
        {
            var own = Values(patches, kind).Where(p => p.owner == owner).ToArray();
            var expected = plan.Callback(kind);
            return expected == null ? own.Length == 0 : own.Length == 1 && own[0].PatchMethod == expected &&
                own[0].priority == priority && own[0].before.Length == 0 && own[0].after.Length == 0 && !own[0].wrapTryCatch;
        }
        /// <summary>Permits only a registered overlapping translation callback with its verified priority and ordering.</summary>
        /// <param name="method">Method whose implementation or installed callbacks are being inspected.</param>
        /// <param name="patch">Observed Harmony patch to compare with an allowed callback.</param>
        /// <param name="kind">Hook slot or native discriminator selected by the caller.</param>
        /// <returns>True only for a permitted callback of the exact method, kind, owner and order.</returns>
        internal bool AllowedOverlap(MethodBase method, Patch patch, FontPatchKind kind) => allowances.Any(a =>
            a.Method.Equals(method) && a.Owner == patch.owner && a.Kind == kind && a.Callback == patch.PatchMethod &&
            patch.priority == Priority.Normal && patch.before.Length == 0 && patch.after.Length == 0 && !patch.wrapTryCatch);
        /// <summary>Checks protected methods and unexpected targets independently of unrelated assembly-wide patches.</summary>
        /// <param name="read">Reads the current patch snapshot for the supplied method.</param>
        /// <param name="ownMethods">Methods on which Harmony reports callbacks belonging to this coordinator.</param>
        /// <param name="installed">Whether this group's callbacks are expected to be present.</param>
        /// <param name="conflict">Receives the first protected-method conflict when validation fails.</param>
        /// <returns>True when protected paths are compatible and the owned target set matches the installation state.</returns>
        /// <remarks>Only overlap on the protected methods or unexpected callbacks belonging to this owner affects the decision. Unrelated foreign registrations do not veto this group.</remarks>
        internal bool Check(Func<MethodBase, Patches?> read, IEnumerable<MethodBase> ownMethods, bool installed, out FontPatchConflict? conflict)
        {
            MethodBase? observing = null;
            var kind = FontPatchKind.Prefix;
            conflict = null;
            try
            {
                foreach (var method in ownMethods)
                    if (!plans.ContainsKey(method)) { conflict = new FontPatchConflict(method, kind, FontPatchFailure.UnexpectedOwnMethod); return false; }
                foreach (var method in protectedMethods)
                {
                    observing = method;
                    var patches = read(method);
                    bool own = HasOwn(patches);
                    if (!installed && own) { conflict = new FontPatchConflict(method, kind, FontPatchFailure.OwnBeforeInstall); return false; }
                    foreach (var next in kinds)
                    {
                        kind = next;
                        if (plans.TryGetValue(method, out var plan) && installed && (patches == null || !ExactKind(plan, patches, kind)))
                        { conflict = new FontPatchConflict(method, kind, FontPatchFailure.OwnShape); return false; }
                        foreach (var patch in Values(patches, kind))
                            if (patch.owner != owner && !AllowedOverlap(method, patch, kind))
                            { conflict = new FontPatchConflict(method, kind, FontPatchFailure.ForeignOverlap); return false; }
                    }
                }
                return true;
            }
            catch (Exception hf1Error) { HF1TW.Core.DebugSafeException.ReportLocal(hf1Error, "FontPatchOwnership"); conflict = new FontPatchConflict(observing, kind, FontPatchFailure.Readback); return false; }
        }
    }
}
