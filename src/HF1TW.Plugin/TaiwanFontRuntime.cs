using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using HF1TW.Compatibility;
using HF1TW.Core;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace HF1TW.Plugin
{
    /// <summary>Coordinates current-language font hooks, private resources and reversible target-specific references on Unity's main thread.</summary>
    internal sealed partial class TaiwanFontRuntime : IDisposable
    {
        /// <summary>Binds one verified original method to a technology and specific optional callbacks.</summary>
        private sealed class Plan
        {
            /// <summary>Verified original live method that is the target of this hook plan.</summary>
            internal readonly MethodInfo Method;
            /// <summary>Actual reflected callbacks required for this plan's exact post-install readback.</summary>
            internal readonly MethodInfo? Prefix, Postfix, Finalizer, Transpiler;
            /// <summary>Technology to which this hook's usage and diagnostic counts belong.</summary>
            internal readonly FontTechnology Technology;
            /// <summary>Binds the requested callback names to concrete methods and classifies the target by its rendering technology.</summary>
            /// <param name="method">Protected native method or verified callback being planned or observed.</param>
            /// <param name="technology">Native display technology associated with this observation.</param>
            /// <param name="prefix">Optional callback to run before the original method.</param>
            /// <param name="postfix">Optional callback to run after the original method.</param>
            /// <param name="finalizer">Optional finalizer to record or unwind the native call.</param>
            /// <param name="transpiler">Optional instruction-level Harmony callback.</param>
            internal Plan(MethodInfo method, FontTechnology technology, string? prefix = null, string? postfix = null, string? finalizer = null, MethodInfo? transpiler = null)
            { Method = method; Technology = technology; Prefix = Callback(prefix); Postfix = Callback(postfix); Finalizer = Callback(finalizer); Transpiler = transpiler; }
        }
        /// <summary>Tracks recursive writes performed by the module so they are distinguishable from external changes.</summary>
        private sealed class Scope : IDisposable
        {
            /// <summary>Coordinator whose mutation depth this scope increments and restores.</summary>
            private readonly TaiwanFontRuntime runtime;
            /// <summary>Enters a mutation scope so synchronous setter callbacks can identify this coordinator's own writes.</summary>
            /// <param name="runtime">Coordinator whose owned setter nesting depth is being tracked.</param>
            internal Scope(TaiwanFontRuntime runtime) { this.runtime = runtime; runtime.mutating++; }
            /// <summary>Closes the module-owned setter scope and restores its previous reentrancy depth.</summary>
            /// <remarks>Restore owned component references before removing callbacks or releasing assets. References retained outside the coordinator can outlive this instance.</remarks>
            public void Dispose() { runtime.mutating--; }
        }
        /// <summary>Carries a native writer and its original component between Harmony prefix and finalizer.</summary>
        private sealed class NativeScope
        {
            /// <summary>The coordinator whose native writer is being observed.</summary>
            internal TaiwanFontRuntime Runtime = null!;
            /// <summary>Nested writer frame that must complete with the same language epoch.</summary>
            internal FontNativeFrame Frame = null!;
            /// <summary>Technology used for publication and restoration evidence.</summary>
            internal FontTechnology Technology;
            /// <summary>Optional legacy target to revisit after the original native setter.</summary>
            internal Component? Legacy;
        }
        /// <summary>Carries writer identity and language epoch across a native setter.</summary>
        private sealed class WriteScope
        {
            /// <summary>The coordinator that recognized the original setter.</summary>
            internal TaiwanFontRuntime Runtime = null!;
            /// <summary>Whether the setter originated on a verified native writer path.</summary>
            internal bool Native;
            /// <summary>Setter input and pre-write state for a previously rejected TMP target.</summary>
            internal TmpFontAdapter.RejectedWrite? Rejected;
            /// <summary>Language/source generation captured before the native write.</summary>
            internal long Epoch;
        }
        /// <summary>The active owner consulted by the static Unity/Harmony entry points.</summary>
        private static TaiwanFontRuntime? current;
        /// <summary>Retains access to the final coordinator for application-quitting diagnostics.</summary>
        private static TaiwanFontRuntime? lastForExit;
        /// <summary>Retains Unity's process shutdown after the last coordinator is disposed.</summary>
        private static bool processQuitting;
        /// <summary>Guards the single process-lifetime Unity quitting subscription.</summary>
        private static bool quitHooked;
        /// <summary>Prepared assets currently selected for new target leases.</summary>
        private static TaiwanFontAssets? cachedAssets;
        /// <summary>Bounded process cache for published private assets, keyed by stable source ID.</summary>
        private static readonly Dictionary<string, TaiwanFontAssets> sourceAssets = new Dictionary<string, TaiwanFontAssets>(StringComparer.Ordinal);
        /// <summary>Limits repeated normal partial-coverage status for a source without suppressing faults.</summary>
        private readonly HashSet<string> reportedNativeCoverage = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Current selected source for publication, independent of a saved preference that may have fallen back.</summary>
        internal string SelectedFontId { get; private set; } = WorkshopPreferences.DefaultFontId;
        /// <summary>Remembers a failed source request until an explicit retry or change in selected source.</summary>
        private bool requestFailed;
        /// <summary>Tracks the last successful source, current mesh-observed source and pending shared-source fallback.</summary>
        private string? successfulFontId, meshFontId, fallbackFontId;
        /// <summary>Language generation in which visible character references were last observed on the CPU.</summary>
        private long meshEpoch = -1;
        /// <summary>Managed thread identity of the Unity initialization that acquired these hooks.</summary>
        private readonly int thread = Thread.CurrentThread.ManagedThreadId;
        /// <summary>Optional notification callback for a genuine shared font failure.</summary>
        private readonly Action<FontReject>? fault;
        /// <summary>Component hook transaction. IMGUI uses a separately verified group.</summary>
        private readonly List<Plan> plans = new List<Plan>();
        /// <summary>Tokens from this observed game module for native setter call-site classification.</summary>
        private readonly HashSet<int> nativeWriters = new HashSet<int>();
        /// <summary>Verified original accessors whose patch ownership affects safe font publication and restoration.</summary>
        private readonly HashSet<MethodBase> nativePaths = new HashSet<MethodBase>();
        /// <summary>TMP targets queued for reapplication after the native writer finishes.</summary>
        private readonly HashSet<TMP_Text> pending = new HashSet<TMP_Text>(ReferenceComparer<TMP_Text>.Instance);
        /// <summary>Legacy targets queued for adaptation at the same native writer boundary.</summary>
        private readonly HashSet<Component> pendingLegacy = new HashSet<Component>(ReferenceComparer<Component>.Instance);
        // IMGUI substitutes private style copies. It never owns a TMP/Legacy component
        // lease, and uses a distinct owner for rollback and periodic readback.
        /// <summary>Separate Harmony owner for private GUIStyle rendering and measurements.</summary>
        private const string ImguiOwner = I2FontPolicy.Owner + ".imgui";
        /// <summary>Verified original IMGUI methods and their callbacks for the optional style transaction.</summary>
        private readonly List<Plan> imguiPlans = new List<Plan>();
        /// <summary>Protected draw and style accessors for the private IMGUI group.</summary>
        private readonly HashSet<MethodBase> imguiPaths = new HashSet<MethodBase>();
        /// <summary>Harmony instance used exclusively for the optional IMGUI group.</summary>
        private Harmony? imguiHarmony;
        /// <summary>Verified ownership contract for the current native GUIStyle methods.</summary>
        private FontPatchOwnership? imguiOwnership;
        /// <summary>Distinguishes successful IMGUI installation from attempted but incomplete rollback.</summary>
        private bool imguiInstalled, imguiAttempted;
        /// <summary>Expected callbacks for the component group and exact overlapping translation hooks.</summary>
        private FontPatchOwnership ownership = null!;
        /// <summary>Tracks whether any installation was attempted and whether an ownership conflict was already recorded.</summary>
        private bool installationStarted, ownershipConflictReported;
        /// <summary>Native scene component types used for optional diagnostics of text locations.</summary>
        private readonly List<Tuple<Type, FontSurface>> surfaces = new List<Tuple<Type, FontSurface>>();
        /// <summary>Verified current language fields and writers used by the font coordinator.</summary>
        private I2FontContract contract = null!;
        /// <summary>Loaded game assembly paired with its current on-disk metadata for live method binding.</summary>
        private Assembly game = null!;
        /// <summary>Optional owner from this game's already loaded assembly; used only for an Iansui 3D label.</summary>
        internal Type? LaptopDateType => game.GetType("LaptopDate", false);
        /// <summary>Owner-specific handle for the shared component hook transaction.</summary>
        private Harmony? harmony;
        /// <summary>Owns current TMP publication and deferred restoration work.</summary>
        private TmpFontAdapter? tmp;
        /// <summary>Tracks traditional Text and TextMesh font and material leases.</summary>
        private LegacyFontAdapter? legacy;
        /// <summary>Optional adapter for owned GUIStyle snapshots, independently disposable on style failure.</summary>
        private ImguiFontAdapter? imgui;
        /// <summary>Incremental target discovery across loaded scenes and the persistent plugin scene.</summary>
        private TaiwanTextRegistry? registry;
        /// <summary>Reentrancy depth of module-owned native setter operations.</summary>
        private int mutating;
        /// <summary>Stack delimiting verified native writer callbacks and nested mutations.</summary>
        private readonly FontNativeFrames nativeFrames = new FontNativeFrames();
        /// <summary>Generation changed across language transitions and player font source changes.</summary>
        private long epoch;
        /// <summary>Nested language writers currently preventing new font publication.</summary>
        private int languageDepth;
        /// <summary>Current observation generation used to invalidate stale callbacks and readbacks.</summary>
        internal long Epoch => Interlocked.Read(ref epoch);
        /// <summary>Lifecycle flags for shutdown, shared faults, language transitions and deferred source recovery.</summary>
        private bool disposed, failed, lastTaiwan, failureRestorePending;
        /// <summary>Player's currently effective independent font switch; defaults to disabled before preferences are applied.</summary>
        private bool playerEnabled;
        /// <summary>Most recent request/preview outcome for display in the workshop.</summary>
        private string playerStatus = "Ready";
        /// <summary>Combines player intent, available live bindings, shared failure and pending restoration into an actual state.</summary>
        internal string PlayerStatus => disposed ? "ExternalDisabled" : failed ? "ApplyFailed" : requestFailed ? successfulFontId == null ? "ApplyFailedOriginalPreserved" : "ApplyFailedPreviousRetained" : !playerEnabled ? ((tmp?.Count ?? 0) + (legacy?.Count ?? 0)) > 0 ? "RestorePending" : "PlayerDisabled" : !IsTaiwan ? "LanguagePaused" : playerStatus.StartsWith("Preview", StringComparison.Ordinal) ? playerStatus : ((tmp?.ActiveCount ?? 0) + (legacy?.ActiveCount ?? 0)) > 0 ? "AppliedVisualUnverified" : playerStatus;
        /// <summary>Reports a selected source only when an active target has a corresponding live lease.</summary>
        internal string? ActualFontId => Active && ((tmp?.ActiveCount ?? 0) + (legacy?.ActiveCount ?? 0)) > 0 ? SelectedFontId : null;
        /// <summary>Monotonic Unity timestamps for bounded polling, summaries, ownership and optional warming.</summary>
        private float nextTick, nextTotals, nextOwnershipCheck, nextCorpusCheck;
        /// <summary>Session sink for font behavior, source identities, original exceptions and restoration outcomes.</summary>
        internal readonly FontDiagnostics Diagnostics;
        /// <summary>Prevents reentering normal publication through synchronous module-owned setters.</summary>
        internal bool Mutating => mutating != 0;
        /// <summary>True only on the same managed Unity thread that initialized the coordinator.</summary>
        internal bool OnThread => Thread.CurrentThread.ManagedThreadId == thread;
        /// <summary>Reads the two verified native language fields for the current publication decision.</summary>
        private bool Taiwan => FontTextPolicy.Taiwan(contract.LanguageName.GetValue(null) as string, contract.LanguageCode.GetValue(null) as string);
        /// <summary>Allows publication only on an eligible main-thread session outside a language mutation.</summary>
        internal bool Active => PublicationOpen && playerEnabled && !failed && OnThread && languageDepth == 0 && Taiwan;
        /// <summary>Reflects published TMP resources still held conservatively for external references.</summary>
        internal static bool HasRetained => TmpFontAdapter.HasRetained || pendingCleanup.Count != 0;
        /// <summary>Creates independent diagnostics and captures the feature-specific fault callback.</summary>
        /// <param name="log">Local sink for the component's state and diagnostic messages.</param>
        /// <param name="fault">Callback that reports a genuine font failure to the owning plugin.</param>
        private TaiwanFontRuntime(Action<string> log, Action<FontReject>? fault) { Diagnostics = new FontDiagnostics(log); this.fault = fault; }
        /// <summary>Allows UI queries to observe language safely without turning a failed getter into positive eligibility.</summary>
        internal bool IsTaiwan { get { try { return OnThread && contract != null && Taiwan; } catch (Exception hf1Error) { Diagnostics.Failure(hf1Error, "Runtime"); return false; } } }
        /// <summary>Marks an owned setter scope until its disposable lease is released.</summary>
        /// <returns>Disposable scope that releases the owned setter nesting level.</returns>
        internal IDisposable Mutation() => new Scope(this);
        /// <summary>Requires a live target in a valid loaded scene before it can receive a new lease.</summary>
        /// <param name="component">Live Unity text or input component being inspected by the coordinator.</param>
        /// <returns>True when the component belongs to a valid loaded Unity scene.</returns>
        internal bool Loaded(Component component) => component != null && component.gameObject.scene.IsValid() && component.gameObject.scene.isLoaded;

        /// <summary>Discovers live hook contracts, installs verified component and optional style groups, and registers scene events on the Unity thread.</summary>
        /// <param name="log">Local sink for the component's state and diagnostic messages.</param>
        /// <param name="fault">Callback that reports a genuine font failure to the owning plugin.</param>
        /// <returns>The initialized coordinator, or null after a required startup check or hook transaction fails.</returns>
        /// <remarks>Returns null after reporting the original failure and attempting independent cleanup if the required component hooks cannot be installed.</remarks>
        internal static TaiwanFontRuntime? Start(Action<string> log, Action<FontReject>? fault = null)
        {
            if (processQuitting) return null;
            var runtime = new TaiwanFontRuntime(log, fault);
            using var timing = new StartupTiming("Font", log);
            string stage = "UnityIdentity";
            try
            {
                if (current != null) throw new InvalidOperationException("Font coordinator already active");
                string? context = SynchronizationContext.Current?.GetType().FullName;
                if (context != "UnityEngine.UnitySynchronizationContext")
                    throw new InvalidOperationException("Font startup requires UnityEngine.UnitySynchronizationContext; observed=" + (context ?? "null"));
                stage = "GameAssembly";
                runtime.game = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "Assembly-CSharp");
                // The planner binds language fields and writers against the same live game image.
                stage = "FontContract.BindRuntime";
                timing.Stage(stage);
                stage = "BuildPlans";
                timing.Stage(stage);
                runtime.BuildPlans(); runtime.harmony = new Harmony(I2FontPolicy.Owner); current = runtime;
                foreach (var mapping in new[] { Tuple.Create("MainMenu", FontSurface.MainMenu), Tuple.Create("HUD", FontSurface.Hud), Tuple.Create("Empyrean.HouseFlipper.Tablet.CategoriesView", FontSurface.Tablet), Tuple.Create("Empyrean.HouseFlipper.Tablet.FarmInventoryGroupView", FontSurface.Farm), Tuple.Create("HF.DineOut.EditableNeons.NeonModificationHandler", FontSurface.EditableNeon) })
                { var type = runtime.game.GetType(mapping.Item1, false); if (type != null && typeof(Component).IsAssignableFrom(type)) runtime.surfaces.Add(Tuple.Create(type, mapping.Item2)); }
                runtime.Diagnostics.Planned = runtime.plans.Count + runtime.imguiPlans.Count;
                stage = "PatchTransaction";
                timing.Stage(stage);
                if (!runtime.InstallComponents(runtime.OwnersSafe, runtime.Install, runtime.Remove, runtime.PatchPresent, out bool rollback))
                { runtime.Diagnostics.Reject(rollback ? FontReject.PatchConflict : FontReject.PatchReadback); throw new InvalidOperationException("PatchTransaction"); }
                runtime.InstallImgui();
                lastForExit = runtime;
                if (!quitHooked) { Application.quitting += FinalProcessTotals; quitHooked = true; }
                SceneManager.sceneLoaded += runtime.SceneLoaded; SceneManager.sceneUnloaded += runtime.SceneUnloaded;
                runtime.lastTaiwan = runtime.Taiwan;
                runtime.Diagnostics.State("Armed"); runtime.Diagnostics.Snapshot(false, 0, 0, cachedAssets);
                timing.Stage("Ready");
                return runtime;
            }
            catch (Exception hf1Error)
            {
                timing.Stage("Failed:" + stage);
                runtime.Diagnostics.StartupFailed = true;
                runtime.Diagnostics.Failure(hf1Error, stage);
                runtime.Diagnostics.Reject(FontReject.SourceIdentity); runtime.Diagnostics.State("StartupRejected stage=" + stage);
                try { runtime.Dispose(); } catch (Exception cleanup) { runtime.Diagnostics.Failure(cleanup, "StartupCleanup"); }
                return null;
            }
        }
        /// <summary>Resolves a named private callback on this coordinator or returns null for an unused slot.</summary>
        /// <param name="name">Exact static callback name on the runtime.</param>
        /// <returns>Resolved static callback, or null for an intentionally unused slot.</returns>
        /// <exception cref="System.MissingMethodException">A named callback is absent from the runtime.</exception>
        private static MethodInfo? Callback(string? name) => name == null ? null : typeof(TaiwanFontRuntime).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingMethodException(name);
        /// <summary>Wraps a verified callback with the exact installation priority expected by ownership readback.</summary>
        /// <param name="method">Module callback to wrap, or null for an unused slot.</param>
        /// <returns>Harmony descriptor for the exact method and priority, or null for an unused slot.</returns>
        private static HarmonyMethod? Hook(MethodInfo? method) => method == null ? null : new HarmonyMethod(method) { priority = Priority.Last };
        /// <summary>Installs the plan's callbacks and records that rollback may be needed even after a partial failure.</summary>
        /// <param name="plan">Expected method and callbacks for one hook.</param>
        private void Install(Plan plan)
        { installationStarted = true; harmony!.Patch(plan.Method, prefix: Hook(plan.Prefix), postfix: Hook(plan.Postfix), transpiler: Hook(plan.Transpiler), finalizer: Hook(plan.Finalizer), ilmanipulator: null); }
        /// <summary>Removes hooks for this font owner on the exact original method and checks for residual owned callbacks.</summary>
        /// <param name="plan">Expected method and callbacks for one hook.</param>
        /// <exception cref="System.InvalidOperationException">The current registration does not permit exact owned-callback removal.</exception>
        private void Remove(Plan plan)
        {
            if (harmony == null || !installationStarted) return;
            harmony.Unpatch(plan.Method, HarmonyPatchType.All, I2FontPolicy.Owner);
            if (ownership.HasOwn(Harmony.GetPatchInfo(plan.Method))) throw new InvalidOperationException("FontUnpatchReadback");
        }
        // Restore both native component-hook families in reverse publication order.
        // Keep removing independently owned hooks even if one readback fails.
        /// <summary>Attempts rollback of every planned component method, retaining individual failures and reporting incomplete cleanup.</summary>
        /// <param name="remove">Removes only callbacks belonging to the supplied plan.</param>
        /// <returns>True if all planned owned callbacks were removed and readback passed.</returns>
        private bool RemoveComponents(Action<Plan> remove)
        {
            bool complete = true;
            foreach (var plan in plans.AsEnumerable().Reverse())
                try { remove(plan); }
                catch (Exception cleanup) { complete = false; Diagnostics.Failure(cleanup, "Component.Unpatch"); Diagnostics.Reject(FontReject.PatchReadback); }
            return complete;
        }
        /// <summary>Checks that the installed component callbacks match the exact plan for this method.</summary>
        /// <param name="plan">Expected method and callbacks for one hook.</param>
        /// <returns>True when this method's observed font callbacks agree with the installed plan.</returns>
        private bool PatchPresent(Plan plan) => PatchesAreExact(plan.Method, Harmony.GetPatchInfo(plan.Method));
        /// <summary>Allows another feature to verify the current font owner on a shared method before modifying its own hooks.</summary>
        /// <param name="method">Protected native method or verified callback being planned or observed.</param>
        /// <param name="patches">Current Harmony patch information for the protected method; null means no known callbacks.</param>
        /// <returns>True when this method's observed font callbacks agree with the installed plan.</returns>
        internal bool PatchesAreExact(MethodBase method, Patches? patches)
        {
            return ownership != null && ownership.Exact(method, patches);
        }
        /// <summary>Reads the actual protected-method snapshots before installation, during operation or while verifying a retry.</summary>
        /// <returns>True when the protected component group has only compatible owners and registrations.</returns>
        private bool OwnersSafe()
        {
            bool safe; FontPatchConflict? conflict;
            try { safe = ownership.Check(Harmony.GetPatchInfo, harmony!.GetPatchedMethods(), installationStarted, out conflict); }
            catch (Exception hf1Error) { Diagnostics.Failure(hf1Error, "Runtime"); safe = false; conflict = new FontPatchConflict(null, FontPatchKind.Prefix, FontPatchFailure.Readback); }
            if (!safe && !ownershipConflictReported)
            {
                ownershipConflictReported = true;
                // Only fixed enums and method metadata; no third-party strings or player data.
                string mvid = "unknown"; int token = 0;
                try { if (conflict!.Method != null) { mvid = conflict.Method.Module.ModuleVersionId.ToString(); token = conflict.Method.MetadataToken; } } catch (Exception hf1Error) { Diagnostics.Failure(hf1Error, "Runtime"); }
                Diagnostics.State("PatchConflict reason=" + conflict!.Reason + " kind=" + conflict.Kind + " mvid=" + mvid + " token=" + token);
            }
            return safe;
        }
        // Monitor these exact accessors without installing callbacks on native-only properties.
        /// <summary>Adds verified native properties and accessors to the ownership checks without installing callbacks on them.</summary>
        /// <param name="catalogs">Per-assembly metadata bindings used to verify the live setters.</param>
        /// <param name="type">Host type declaring native setters protected by the font ownership check.</param>
        /// <param name="properties">Property setters whose write semantics and owners must be checked.</param>
        private void Protect(Dictionary<Assembly, FontHookContract> catalogs, Type type, params string[] properties)
        {
            if (!catalogs.ContainsKey(type.Assembly)) throw new InvalidDataException("FontProtectedAssembly: " + type.FullName);
            foreach (string name in properties)
            {
                var property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ?? throw new MissingMemberException(type.FullName, name);
                foreach (var method in property.GetAccessors(true))
                {
                    if (!catalogs.ContainsKey(method.Module.Assembly)) throw new InvalidDataException("FontProtectedAssembly: " + type.FullName + "." + name);
                    if (method.DeclaringType != property.DeclaringType || method.Module != property.Module || method.IsStatic || method.IsGenericMethod || method.IsAbstract || !method.IsSpecialName)
                        throw new InvalidDataException("FontProtectedAccessor: " + type.FullName + "." + name + "::" + method.Name);
                    var paths = type == typeof(GUIStyle) || type == typeof(GUIStyleState) || type == typeof(RectOffset) ? imguiPaths : nativePaths;
                    paths.Add(method);
                }
            }
        }
        /// <summary>Binds each plan against the live assembly image, separating shared text components from optional IMGUI methods.</summary>
        /// <exception cref="System.MissingMethodException">A required host method for the component plan could not be resolved.</exception>
        /// <exception cref="System.InvalidOperationException">The required plan cannot be built against the observed host.</exception>
        private void BuildPlans()
        {
            // Each catalog pairs the running module with its own observed metadata image.
            var assemblies = new[] { game, typeof(TMP_Text).Assembly, typeof(Text).Assembly,
                typeof(Font).Assembly, typeof(Component).Assembly };
            var catalogs = new Dictionary<Assembly, FontHookContract>();
            Exception? primaryFailure = null;
            try
            {
                foreach (var assembly in assemblies.Distinct()) catalogs.Add(assembly, new FontHookContract(assembly));
                var baseline = CompatibilityBaseline.Embedded();
                contract = I2FontContract.BindObservedLanguage(game, catalogs[game], baseline);
                void Add(Type type, string name, Type[] args, FontTechnology technology, string? prefix = null, string? postfix = null, string? finalizer = null)
                {
                    var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, args, null) ?? throw new MissingMethodException(type.FullName, name);
                    catalogs[method.Module.Assembly].Verify(method); plans.Add(new Plan(method, technology, prefix, postfix, finalizer));
                }
                foreach (var type in new[] { typeof(TextMeshProUGUI), typeof(TextMeshPro) })
                {
                    var technology = type == typeof(TextMeshPro) ? FontTechnology.Tmp3D : FontTechnology.TmpUgui;
                    Add(type, "OnEnable", Type.EmptyTypes, technology, postfix: nameof(ComponentReady));
                    if (type == typeof(TextMeshPro))
                        Add(type, "GenerateTextMesh", Type.EmptyTypes, technology, nameof(Before3DMesh), nameof(AfterMesh), nameof(Finish3DMesh));
                    else Add(type, "GenerateTextMesh", Type.EmptyTypes, technology, nameof(BeforeMesh), nameof(AfterMesh), nameof(EngineException));
                }
                Add(typeof(TMP_Text), "ParseInputText", Type.EmptyTypes, FontTechnology.TmpUgui, nameof(BeforeMesh), finalizer: nameof(EngineException));
                Add(typeof(TMP_Text), "GetTextElement", new[] { typeof(uint), typeof(TMP_FontAsset), typeof(FontStyles), typeof(FontWeight), typeof(bool).MakeByRefType() }, FontTechnology.TmpUgui, nameof(BeforeCharacter), nameof(AfterCharacter), nameof(EngineException));
                Add(typeof(TMP_Text), "set_font", new[] { typeof(TMP_FontAsset) }, FontTechnology.TmpUgui, nameof(BeforeTmpWrite), nameof(AfterTmpWrite), nameof(EngineException));
                foreach (string setter in new[] { "set_fontSharedMaterial", "set_fontMaterial" }) Add(typeof(TMP_Text), setter, new[] { typeof(Material) }, FontTechnology.TmpUgui, nameof(BeforeTmpWrite), nameof(AfterTmpWrite), nameof(EngineException));
                foreach (string setter in new[] { "set_fontSharedMaterials", "set_fontMaterials" }) Add(typeof(TMP_Text), setter, new[] { typeof(Material[]) }, FontTechnology.TmpUgui, nameof(BeforeTmpWrite), nameof(AfterTmpWrite), nameof(EngineException));
                Add(typeof(TMP_InputField), "UpdateLabel", Type.EmptyTypes, FontTechnology.Input, nameof(BeforeInput), nameof(AfterInput), nameof(EngineException));
                Add(typeof(Text), "OnEnable", Type.EmptyTypes, FontTechnology.LegacyText, postfix: nameof(ComponentReady));
                Add(typeof(Text), "OnPopulateMesh", new[] { typeof(VertexHelper) }, FontTechnology.LegacyText, nameof(BeforeLegacyMesh), nameof(AfterLegacyMesh), nameof(EngineException));
                Add(typeof(Text), "set_font", new[] { typeof(Font) }, FontTechnology.LegacyText, nameof(BeforeLegacyWrite), nameof(AfterLegacyWrite), nameof(EngineException));
                foreach (var method in catalogs[game].Methods)
                {
                    if (FontHookContract.NativeFontWriter(method)) { nativeWriters.Add(method.MetadataToken.ToInt32()); nativePaths.Add(catalogs[game].Bind(method)); }
                    bool i2 = FontHookContract.ObserveI2(method), bui = FontHookContract.ObserveBui(method);
                    if (i2 || bui) plans.Add(new Plan(catalogs[game].Bind(method), i2 ? FontTechnology.I2 : FontTechnology.Bui, nameof(BeforeNative), finalizer: nameof(AfterNative)));
                }
                foreach (var writer in contract.LanguageWriters) { catalogs[game].Verify(writer); plans.Add(new Plan(writer, FontTechnology.I2, nameof(LanguageChanging), finalizer: nameof(LanguageChanged))); }
                if (plans.GroupBy(p => p.Method).Any(g => g.Count() != 1)) throw new InvalidOperationException("DuplicateFontHook");
                // These exact reads/writes participate in font publication, synchronization or restoration.
                // Protect only monitors ownership; the accessor must belong to the observed property and module.
                // Methods installed through plans still undergo the full signature and original CIL verification.
                Protect(catalogs, typeof(Text), "font", "fontStyle"); Protect(catalogs, typeof(TextMesh), "font", "fontStyle");
                Protect(catalogs, typeof(Renderer), "sharedMaterial"); Protect(catalogs, typeof(Font), "fontNames");
                Protect(catalogs, typeof(TMP_Text), "font", "fontSharedMaterial", "fontSharedMaterials", "fontMaterial", "fontMaterials");
                foreach (var type in new[] { typeof(TextMeshProUGUI), typeof(TextMeshPro) })
                { var method = type.GetMethod("LoadFontAsset", BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingMethodException(type.FullName, "LoadFontAsset"); catalogs[method.Module.Assembly].Verify(method); nativePaths.Add(method); }
                try
                {
                    var guiAssembly = typeof(GUIStyle).Assembly;
                    if (!catalogs.ContainsKey(guiAssembly)) catalogs.Add(guiAssembly, new FontHookContract(guiAssembly));
                    foreach (var method in catalogs[typeof(GUIStyle).Assembly].Methods.Where(m => m.DeclaringType.FullName == "UnityEngine.GUIStyle" && !m.IsStatic && (m.Name == "Draw" || m.Name == "DrawCursor" || m.Name == "DrawWithTextSelection" || m.Name == "CalcSize" || m.Name == "CalcSizeWithConstraints" || m.Name == "CalcHeight" || m.Name == "CalcMinMaxWidth")))
                        imguiPlans.Add(new Plan(catalogs[typeof(GUIStyle).Assembly].Bind(method), FontTechnology.Imgui, nameof(ImguiHit), finalizer: nameof(EngineException), transpiler: typeof(ImguiFontAdapter).GetMethod(nameof(ImguiFontAdapter.UsePrivateStyle), BindingFlags.Static | BindingFlags.NonPublic)));
                    Protect(catalogs, typeof(GUIStyle), "font", "fontStyle", "fontSize", "name", "imagePosition", "alignment", "clipping", "wordWrap", "richText", "stretchWidth", "stretchHeight", "contentOffset", "clipOffset", "Internal_clipOffset", "fixedWidth", "fixedHeight", "lineHeight", "normal", "hover", "active", "focused", "onNormal", "onHover", "onActive", "onFocused", "border", "margin", "padding", "overflow");
                    Protect(catalogs, typeof(GUIStyleState), "background", "textColor"); Protect(catalogs, typeof(RectOffset), "left", "right", "top", "bottom");
                    imguiPaths.Add(typeof(GUIStyle).GetConstructor(new[] { typeof(GUIStyle) }) ?? throw new MissingMethodException("GUIStyle.ctor"));
                    imguiPaths.Add(typeof(GUIStyle).GetMethod("Internal_Copy", BindingFlags.Static | BindingFlags.NonPublic) ?? throw new MissingMethodException("GUIStyle.Internal_Copy"));
                    if (imguiPlans.Count == 0) throw new MissingMethodException("Expected GUIStyle drawing and measurement methods; observed none");
                    imguiOwnership = new FontPatchOwnership(ImguiOwner, Priority.Last,
                        imguiPlans.Select(p => new FontPatchExpectation(p.Method, p.Prefix, p.Postfix, p.Transpiler, p.Finalizer)),
                        imguiPaths, Array.Empty<FontPatchAllowance>());
                }
                catch (Exception error)
                {
                    imguiPlans.Clear(); imguiPaths.Clear(); imguiOwnership = null;
                    Diagnostics.Failure(error, "IMGUI.Plan"); Diagnostics.State("ImguiUnavailable stage=Plan otherFontGroups=Preserved");
                }
                // Allow only formal translation callbacks bound to an overlapping method in this image.
                var roles = new Dictionary<MethodBase, string>();
                for (int i = 0; i < contract.LanguageWriters.Length; i++) roles.Add(contract.LanguageWriters[i], "languageWriter" + i);
                foreach (var entry in baseline.Roles.Where(r => r.Key == "query" || r.Key == "sourceQuery"))
                    foreach (var method in catalogs[game].DeclaredMethods(entry.Value.DeclaringType).Where(m => m.FullName == entry.Value.FullName))
                    {
                        if (!nativeWriters.Contains(method.MetadataToken.ToInt32()) && !plans.Any(p => p.Method.Module == game.ManifestModule && p.Method.MetadataToken == method.MetadataToken.ToInt32())) continue;
                        roles[catalogs[game].Bind(method)] = entry.Key;
                    }
                ownership = new FontPatchOwnership(I2FontPolicy.Owner, Priority.Last,
                    plans.Select(p => new FontPatchExpectation(p.Method, p.Prefix, p.Postfix, p.Transpiler, p.Finalizer)), nativePaths,
                    TranslationRuntime.FontAllowances(roles));
                // Report observations from this run. A diagnostic identity is optional for activation.
                try
                {
                    Diagnostics.State("RuntimeIdentity gameSha256=" + catalogs[game].ObservedSha256 +
                        " gameMvid=" + game.ManifestModule.ModuleVersionId + " tmpSha256=" + catalogs[typeof(TMP_Text).Assembly].ObservedSha256 +
                        " pluginSha256=" + Fingerprint.File(typeof(TaiwanFontRuntime).Assembly.Location) +
                        " loader=" + typeof(ConfigFile).Assembly.FullName + " harmony=" + typeof(Harmony).Assembly.FullName);
                }
                catch (Exception error) { Diagnostics.Failure(error, "Runtime"); }
            }
            catch (Exception error) { primaryFailure = error; Diagnostics.Failure(error, "BuildPlans"); throw; }
            finally
            {
                List<Exception>? cleanupFailures = null;
                foreach (var catalog in catalogs.Values)
                    try { catalog.Dispose(); }
                    catch (Exception cleanup) { Diagnostics.Failure(cleanup, "BuildPlans.MetadataDispose"); (cleanupFailures ?? (cleanupFailures = new List<Exception>())).Add(cleanup); }
                if (primaryFailure == null && cleanupFailures != null) throw new AggregateException("BuildPlans metadata cleanup failed", cleanupFailures);
            }
        }
        // The component transaction owns both native-writer lease families and the shared
        // language epoch. Record its count only after every binding is read back.
        /// <summary>Applies component hook plans as a transaction with readback, bounded rollback and a separate cleanup result.</summary>
        /// <param name="check">Observes whether the current callback ownership permits the transaction.</param>
        /// <param name="install">Installs the callbacks specified by one plan.</param>
        /// <param name="remove">Removes only callbacks belonging to the supplied plan.</param>
        /// <param name="present">Checks whether the expected callback is present after installation or removal.</param>
        /// <param name="rollback">Receives whether attempted rollback left no owned hook behind.</param>
        /// <returns>True when all component hooks installed and passed readback; rollback is reported separately.</returns>
        private bool InstallComponents(Func<bool> check, Action<Plan> install, Action<Plan> remove, Func<Plan, bool> present, out bool rollback)
        {
            if (!I2FontPatchTransaction.Install(plans, check, install, remove, present, out rollback)) return false;
            Diagnostics.Installed = plans.Count;
            return true;
        }

        // A missing private style accessor or failed GUI callback cannot revoke the
        // shared language/writer transaction. Roll back this owner's exact methods only.
        /// <summary>Activates the independent draw and measurement group or restores native GUI styles after failure.</summary>
        private void InstallImgui()
        {
            if (imguiOwnership == null || imguiInstalled) return;
            try
            {
                imguiHarmony = new Harmony(ImguiOwner);
                imguiAttempted = false;
                InstallStyleHooks(ImguiOwnersSafe, plan =>
                {
                    imguiAttempted = true;
                    imguiHarmony.Patch(plan.Method, Hook(plan.Prefix), Hook(plan.Postfix), Hook(plan.Transpiler), Hook(plan.Finalizer), ilmanipulator: null);
                }, RemoveImgui, plan => imguiOwnership.Exact(plan.Method, Harmony.GetPatchInfo(plan.Method)));
            }
            catch (Exception error) { DisableImgui(error, "Install"); }
        }

        // A requested style transaction is optional. Report its own failure and
        // preserve the already installed component hooks and their native leases.
        /// <summary>Applies and verifies the optional GUIStyle hook group independently of the shared font transaction.</summary>
        /// <param name="check">Observes whether the current callback ownership permits the transaction.</param>
        /// <param name="install">Installs the callbacks specified by one plan.</param>
        /// <param name="remove">Removes only callbacks belonging to the supplied plan.</param>
        /// <param name="present">Checks whether the expected callback is present after installation or removal.</param>
        /// <remarks>An optional style-hook failure is isolated from the component group; rollback must not remove another owner's registrations.</remarks>
        private void InstallStyleHooks(Func<bool> check, Action<Plan> install, Action<Plan> remove, Func<Plan, bool> present)
        {
            if (imguiOwnership == null) return;
            if (!I2FontPatchTransaction.Install(imguiPlans, check, install, remove, present, out bool rolledBack))
            {
                var error = new InvalidOperationException("IMGUI patch transaction failed; rollbackComplete=" + rolledBack);
                DisableImgui(error, "Install"); return;
            }
            imguiInstalled = true;
            Diagnostics.Installed += imguiPlans.Count;
        }
        /// <summary>Checks exact IMGUI owner and callback shape without examining unrelated native text methods.</summary>
        /// <returns>True when style callbacks have the expected ownership and shape.</returns>
        private bool ImguiOwnersSafe()
        {
            if (imguiOwnership == null || imguiHarmony == null) return false;
            try
            {
                if (imguiOwnership.Check(Harmony.GetPatchInfo, imguiHarmony.GetPatchedMethods(), imguiAttempted, out var conflict)) return true;
                Diagnostics.State("ImguiPatchConflict reason=" + conflict!.Reason + " kind=" + conflict.Kind + " method=" + conflict.Method);
            }
            catch (Exception error) { Diagnostics.Failure(error, "IMGUI.OwnershipReadback"); }
            return false;
        }
        /// <summary>Removes the module's IMGUI callbacks and verifies that no owned hooks remain on the target.</summary>
        /// <param name="plan">Expected method and callbacks for one hook.</param>
        /// <exception cref="System.InvalidOperationException">The current registration does not permit exact owned-callback removal.</exception>
        private void RemoveImgui(Plan plan)
        {
            if (!imguiAttempted || imguiHarmony == null) return;
            imguiHarmony.Unpatch(plan.Method, HarmonyPatchType.All, ImguiOwner);
            if (imguiOwnership!.HasOwn(Harmony.GetPatchInfo(plan.Method)))
                throw new InvalidOperationException("IMGUI owner remains on " + plan.Method);
        }
        /// <summary>Retires private styles and their hooks, preserving independent component rendering and original diagnostics.</summary>
        /// <param name="error">Original exception whose context and cause must be retained.</param>
        /// <param name="stage">Operation boundary where this observation or failure occurred.</param>
        private void DisableImgui(Exception? error, string stage)
        {
            bool wasInstalled = imguiInstalled;
            imguiInstalled = false; // Residual callbacks must immediately return the original style.
            if (error != null) Diagnostics.Failure(error, "IMGUI." + stage);
            try { imgui?.Dispose(); } catch (Exception cleanup) { Diagnostics.Failure(cleanup, "IMGUI.StyleCleanup"); }
            imgui = null;
            bool removed = true;
            for (int i = imguiPlans.Count - 1; imguiAttempted && i >= 0; i--)
                try { RemoveImgui(imguiPlans[i]); } catch (Exception cleanup) { removed = false; Diagnostics.Failure(cleanup, "IMGUI.Unpatch"); }
            if (removed) imguiAttempted = false;
            if (wasInstalled && removed) Diagnostics.Installed -= imguiPlans.Count;
            if (error != null) Diagnostics.State("ImguiUnavailable stage=" + stage + " rollbackComplete=" + removed + " otherFontGroups=Preserved");
        }
        /// <summary>Creates a private style adapter only when both native drawing hooks and a legacy font source are usable.</summary>
        private void PrepareImgui()
        {
            if (!imguiInstalled || legacy == null) return;
            try { imgui = new ImguiFontAdapter(this, legacy); }
            catch (Exception error) { DisableImgui(error, "StyleInitialization"); }
        }
        /// <summary>Classifies an observed font write using the active native frame and verified game call sites.</summary>
        /// <returns>True when the active frame or verified native caller establishes the game's writer.</returns>
        private bool NativeWriter()
        {
            // Only a verified game's actual setter call site can renew a lease. No input is inspected.
            foreach (var frame in new StackTrace(2, false).GetFrames() ?? Array.Empty<StackFrame>())
            {
                var method = frame.GetMethod(); if (method == null) continue;
                if (method.DeclaringType == null) continue;
                if (method.Module.Assembly == game) return nativeFrames.Depth != 0 || nativeWriters.Contains(method.MetadataToken);
                var name = method.Module.Assembly.GetName().Name ?? "";
                if (method.Module.Assembly == typeof(TaiwanFontRuntime).Assembly || name.StartsWith("Unity", StringComparison.Ordinal) || name.StartsWith("System", StringComparison.Ordinal) || name == "mscorlib" || name == "0Harmony" || name.StartsWith("MonoMod", StringComparison.Ordinal)) continue;
                return false;
            }
            return false;
        }
        /// <summary>Counts the hook hit and checks thread and language before allowing the operation to publish a font.</summary>
        /// <param name="method">Protected native method or verified callback being planned or observed.</param>
        /// <param name="group">Optional hook group used to attribute the observation to its rendering technology.</param>
        /// <returns>True if current thread, language and feature state allow the observed hook to proceed.</returns>
        private bool Count(MethodBase method, List<Plan>? group = null)
        {
            var plan = (group ?? plans).FirstOrDefault(p => p.Method == method); if (plan != null) Diagnostics.Hit(plan.Technology);
            if (!OnThread) { Diagnostics.Reject(FontReject.WrongThread); return false; }
            if (!Active) { if (PublicationOpen && !failed) Diagnostics.Reject(FontReject.WrongLanguage); return false; }
            return true;
        }
        /// <summary>Creates shared adapters once for the selected source. Optional corpus discovery cannot invalidate a usable provider.</summary>
        /// <returns>True if the active shared font provider and its adapters are available.</returns>
        private bool Provider()
        {
            if (!PublicationOpen) return false;
            if (tmp != null) return true;
            try
            {
                cachedAssets = PrepareAssets(SelectedFontId);
                cachedAssets.Reporter(Diagnostics.Reject, TraceFace);
                tmp = new TmpFontAdapter(this, cachedAssets, Diagnostics); legacy = new LegacyFontAdapter(this, Diagnostics); PrepareImgui(); registry = new TaiwanTextRegistry(this); registry.Reset();
                foreach (var face in cachedAssets.PrimarySources) Diagnostics.State("FontSource file=" + face.FileName + " family=" + face.Face.Family + " faceIndex=" + face.Face.Index + " style=" + face.Face.Style + " weight=" + face.Face.Weight + " resolution=" + face.Resolution + " sha256=" + face.Sha256);
                CollectCorpus(); return true;
            }
            catch (Exception hf1Error) { Diagnostics.Failure(hf1Error, "Runtime"); Fail(FontReject.SourceIdentity); return false; }
        }
        /// <summary>Selects a real installed face for the requested weight under the active source's fallback policy.</summary>
        /// <param name="weight">Requested font weight or actual native weight used to select the corresponding face.</param>
        /// <returns>Verified selected source face for the requested rendering weight.</returns>
        internal InstalledFontFace FontFace(TaiwanFontWeight weight) => (cachedAssets ?? throw new InvalidOperationException("LegacyFontProviderMissing id=" + SelectedFontId)).SourceFace(weight);
        /// <summary>Generation of the prepared provider serving both legacy and IMGUI demand.</summary>
        internal long LegacyGeneration => (cachedAssets ?? throw new InvalidOperationException("LegacyFontProviderMissing id=" + SelectedFontId)).Generation;
        /// <summary>Temporarily applies the fixed attribution font to one label with complete reference restoration on failure.</summary>
        /// <param name="label">Live TMP label whose font, mesh or lease is being examined.</param>
        /// <returns>True when the label has a verified dedicated attribution asset.</returns>
        internal bool PrepareAttribution(TMP_Text label)
        {
            // A finite module-owned block, independent of player font selection.
            if (!OnThread || !PublicationOpen || failed) return false;
            if (tmp != null) tmp.ExcludeFromPlayerFont(label); else TmpFontAdapter.MarkFixed(label);
            var original = label.font; var material = label.fontSharedMaterial;
            try
            {
                var assets = PrepareAssets(FontSourceCatalog.JhengHeiUiId);
                var values = FontTextPolicy.Scalars(label.text, true).Where(cp => !FontTextPolicy.Icon(cp)).Distinct().ToArray();
                if (!assets.Ensure(values, TaiwanFontWeight.Regular)) throw new InvalidOperationException("AttributionGlyphPreparation", assets.LastFailure);
                var root = assets.Primary(material);
                foreach (uint cp in values)
                {
                    if (assets.CharacterStatus(cp, TaiwanFontWeight.Regular) != FontGlyphStatus.Ready) throw new InvalidOperationException("AttributionNativeGlyphRequired:" + cp);
                    assets.GlyphFont(root, null, cp, TaiwanFontWeight.Regular);
                }
                assets.MarkPublished();
                using (Mutation()) { label.font = root; label.fontSharedMaterial = root.material; }
                label.SetAllDirty(); return true;
            }
            catch (Exception error)
            {
                error.Data["targetId"] = label.GetInstanceID(); error.Data["expected"] = "installed jhenghei-ui Regular for attribution only"; error.Data["outcome"] = "Readable native attribution retained; page and player font independent";
                Diagnostics.Failure(error, "Workshop.AttributionFont");
                using (Mutation()) { label.font = original; label.fontSharedMaterial = material; }
                return false;
            }
        }
        /// <summary>Copies native font identities from a source hierarchy before cloned controls acquire their own leases.</summary>
        /// <param name="source">Native object from which the settings clone inherited its text references.</param>
        /// <param name="clone">New workshop-owned copy whose inherited references or listeners must be isolated.</param>
        internal void PrepareClone(GameObject source, GameObject clone)
        {
            var originals = source.GetComponentsInChildren<TMP_Text>(true); var copies = clone.GetComponentsInChildren<TMP_Text>(true);
            if (originals.Length != copies.Length) throw new InvalidOperationException("WorkshopCloneTextShape");
            using (Mutation()) for (int i = 0; i < originals.Length; ++i) TmpFontAdapter.CopyNativeFont(originals[i], copies[i]);
        }
        /// <summary>Routes a loaded component to the appropriate adapter only when the language and mutation boundaries allow it.</summary>
        /// <param name="component">Live Unity text or input component being inspected by the coordinator.</param>
        internal void Apply(Component component)
        {
            if (!Active || Mutating || !Loaded(component) || !Provider()) return;
            if (component is TMP_Text label) tmp!.Apply(label); else legacy!.Apply(component);
        }
        /// <summary>Classifies the component's scene and text technology for diagnostics without recording its text.</summary>
        /// <param name="component">Live Unity text or input component being inspected by the coordinator.</param>
        /// <param name="technology">Native display technology associated with this observation.</param>
        internal void Context(Component component, FontTechnology technology)
        {
            FontSurface surface = component is Text || component is TextMesh ? FontSurface.Legacy : FontSurface.Unknown;
            if (component.GetComponentInParent<TMP_InputField>() != null) surface = FontSurface.TmpInput;
            foreach (var mapping in surfaces) if (component.GetComponentInParent(mapping.Item1) != null) { surface = mapping.Item2; break; }
            Diagnostics.Context(component.gameObject.scene.handle, surface, technology);
        }
        /// <summary>Last observed font state for a single hint target, used to avoid repeating identical status.</summary>
        private sealed class HintObservation
        {
            /// <summary>Last observed binding and source description for this specific hint.</summary>
            internal string Last = "";
        }
        /// <summary>Observations keyed by borrowed component references without extending their lifetimes.</summary>
        private readonly ConditionalWeakTable<Component, HintObservation> hintObservations = new ConditionalWeakTable<Component, HintObservation>();
        /// <summary>Checks live native parent types for a hint owner; an observation error does not invalidate the font lease.</summary>
        /// <param name="component">Live Unity text or input component being inspected by the coordinator.</param>
        /// <returns>True when a recognized existing hint view owns the component.</returns>
        internal bool IsHintTarget(Component component)
        {
            try { return HintTarget.Find(component) != null; }
            catch (Exception error)
            {
                error.Data["condition"] = "Parent component enumeration failed";
                error.Data["targetId"] = component == null ? "unavailable: null or destroyed Unity object" : component.GetInstanceID().ToString();
                error.Data["outcome"] = "Hint diagnostic unavailable; font adaptation continues";
                Diagnostics.Failure(error, "HintTargetDiagnostic"); return false;
            }
        }
        /// <summary>Records the observed hint font and source identities when the binding changes.</summary>
        /// <param name="component">Live Unity text or input component being inspected by the coordinator.</param>
        /// <param name="technology">Native display technology associated with this observation.</param>
        /// <param name="stage">Operation boundary where this observation or failure occurred.</param>
        /// <param name="original">Original font/source identity observed at the hint site.</param>
        /// <param name="actual">Current font/source identity read from that hint site.</param>
        internal void HintSource(Component component, FontTechnology technology, string stage, string original, string actual)
        {
            try
            {
                var owner = HintTarget.Find(component);
                if (owner == null) return;
                string Encode(string value) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
                string state = "HintFontSource targetId=" + component.GetInstanceID() + " ownerType=" + owner.GetType().FullName + " technology=" + technology + " stage=" + stage + " selectedId=" + SelectedFontId + " originalBase64=" + Encode(original) + " actualBase64=" + Encode(actual) + " pixels=UNITY_PENDING";
                var observed = hintObservations.GetValue(component, _ => new HintObservation());
                if (observed.Last != state) { observed.Last = state; Diagnostics.State(state); }
            }
            catch (Exception error)
            { error.Data["targetId"] = component.GetInstanceID(); error.Data["outcome"] = "Hint source diagnostic unavailable; font lease and independent features preserved"; Diagnostics.Failure(error, "HintFontSourceDiagnostic"); }
        }
        /// <summary>Adapts eligible text, or returns a previously unseen pooled TMP clone to its proven
        /// native pair on enable after the player turned off fonts or left the Taiwan language.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        private static void ComponentReady(Component __instance)
        {
            var r = current;
            if (r == null || !r.OnThread || r.disposed || r.failed || r.Mutating) return;
            if (r.Active) r.Apply(__instance);
            else if (r.Loaded(__instance))
            {
                if (__instance is TMP_Text label) r.tmp?.RestoreInheritedOnEnable(label);
                else if (__instance is Text) r.legacy?.RestoreInheritedOnEnable(__instance);
            }
        }
        /// <summary>Updates the component lease before the native parser or renderer consumes font references.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__originalMethod">Actual native method whose Harmony callback is running.</param>
        private static void BeforeMesh(TMP_Text __instance, MethodBase __originalMethod) { var r = current; if (r != null && r.Count(__originalMethod)) r.Apply(__instance); }
        /// <summary>Runs normal 3D adaptation, then borrows unwrapped autosizing only for a verified live clock lease.</summary>
        /// <param name="__instance">Native 3D text about to generate its mesh.</param>
        /// <param name="__originalMethod">Existing verified GenerateTextMesh target.</param>
        /// <param name="__state">Present only if this invocation changed the clock field.</param>
        private static void Before3DMesh(TextMeshPro __instance, MethodBase __originalMethod, out LaptopClockLayout? __state)
        {
            __state = null;
            var r = current;
            if (r == null || !r.Count(__originalMethod)) return;
            r.Apply(__instance);
            if (r.Active && !r.Mutating && r.SelectedFontId == "iansui") __state = r.tmp?.BeginClockMesh(__instance);
        }
        /// <summary>Preserves the native exception and independently releases any clock layout borrow.</summary>
        /// <param name="__state">Layout scope acquired by this 3D mesh call.</param>
        /// <param name="__exception">Original exception, if the host failed.</param>
        /// <returns>The same original exception after the independent cleanup attempt.</returns>
        private static Exception? Finish3DMesh(LaptopClockLayout? __state, Exception? __exception)
        {
            try { return EngineException(__exception); }
            finally
            {
                try { __state?.End(); }
                catch (Exception error) { HF1TW.Core.DebugSafeException.ReportLocal(error, "LaptopClockLayout.Finalizer"); }
            }
        }
        /// <summary>Observes native mesh results and resolves outstanding preview readbacks after rendering returns.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        private static void AfterMesh(TMP_Text __instance) { var r = current; if (r?.Active == true) { bool observed = r.tmp?.Mesh(__instance) == true; r.ObservePreviewMesh(__instance, observed); } }
        /// <summary>Prepares a glyph for the original TMP lookup; a local failure defers restoration until the parser unwinds.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__0">Unicode scalar requested by the original TMP lookup.</param>
        /// <param name="__1">Font asset argument; may be redirected to the prepared page or native source.</param>
        /// <param name="__2">FontStyles argument supplied by the original TMP lookup.</param>
        /// <param name="__3">Weight supplied to or resolved during the original TMP lookup.</param>
        private static void BeforeCharacter(TMP_Text __instance, uint __0, ref TMP_FontAsset __1, FontStyles __2, ref FontWeight __3)
        { var r = current; if (r?.Active == true && !r.Mutating) try { r.tmp?.Character(__instance, __0, ref __1, __2, ref __3); } catch (Exception hf1Error) { hf1Error.Data["targetId"] = __instance.GetInstanceID(); hf1Error.Data["outcome"] = "Target restore deferred until parser unwinds; other targets preserved"; r.Diagnostics.Failure(hf1Error, "RuntimeCallback"); r.tmp?.RejectTarget(__instance, true, hf1Error.Message); } }
        /// <summary>Marks an alternate typeface only when the actual lookup result uses the verified face and weight.</summary>
        /// <param name="__result">Element returned by the original TMP character lookup.</param>
        /// <param name="__2">FontStyles argument supplied by the original TMP lookup.</param>
        /// <param name="__3">Weight supplied to or resolved during the original TMP lookup.</param>
        /// <param name="__4">By-reference flag reporting use of an alternate typeface to TMP.</param>
        private static void AfterCharacter(TMP_TextElement? __result, FontStyles __2, FontWeight __3, ref bool __4)
        { var r = current; if (r?.Active == true && !r.Mutating && r.tmp?.ExactTypeface(__result, __2, __3) == true) __4 = true; }
        /// <summary>Distinguishes a native setter from another owner's write before touching an existing TMP lease.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__originalMethod">Actual native method whose Harmony callback is running.</param>
        /// <param name="__state">Scope carried between the matching Harmony prefix and postfix or finalizer.</param>
        /// <param name="__0">Incoming font, material or material array supplied by the native setter.</param>
        private static void BeforeTmpWrite(TMP_Text __instance, object? __0, MethodBase __originalMethod, out WriteScope? __state)
        {
            __state = null; var r = current; if (r == null || r.Mutating || !r.OnThread || r.disposed || r.failed || TmpFontAdapter.Fixed(__instance)) return;
            // Outside Taiwan, observe only an existing lease's native / foreign writer.
            // This retires our references; it never creates a non-Taiwan font binding.
            if (!r.Count(__originalMethod) && r.tmp?.Tracked(__instance) != true) return;
            if (!r.Provider()) return;
            bool native = r.NativeWriter(); __state = new WriteScope { Runtime = r, Native = native, Epoch = r.epoch };
            if (native) { r.tmp!.NativeWriting(__instance); __state.Rejected = r.tmp.CaptureRejectedWrite(__instance, __0); } else r.tmp!.ForeignWriting(__instance);
        }
        /// <summary>Completes a same-epoch native setter observation after the original method returns.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__state">Scope carried between the matching Harmony prefix and postfix or finalizer.</param>
        /// <param name="__runOriginal">Indicates whether Harmony actually ran the original setter.</param>
        private static void AfterTmpWrite(TMP_Text __instance, WriteScope? __state, bool __runOriginal)
        {
            var r = current; if (!__runOriginal || r?.Active != true || __state?.Native != true || !ReferenceEquals(__state.Runtime, r) || __state.Epoch != r.epoch) return;
            r.tmp?.ObserveRejectedWrite(__instance, __state.Rejected);
            if (r.nativeFrames.Depth != 0) r.pending.Add(__instance); else { r.tmp?.CompleteNativeWrite(__instance); r.Apply(__instance); }
        }
        /// <summary>Establishes a frame for a verified game writer and releases owned references it is about to replace.</summary>
        /// <param name="__originalMethod">Actual native method whose Harmony callback is running.</param>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__state">Scope carried between the matching Harmony prefix and postfix or finalizer.</param>
        private static void BeforeNative(MethodBase __originalMethod, object? __instance, out NativeScope? __state)
        {
            __state = null; var r = current; if (r == null || r.Mutating || !r.OnThread || r.disposed || r.failed) return;
            if (!r.Count(__originalMethod) && r.legacy == null) return;
            __state = new NativeScope { Runtime = r, Frame = r.nativeFrames.Enter(r.epoch), Technology = r.plans.First(p => p.Method == __originalMethod).Technology };
            try
            {
                for (Type? type = __instance?.GetType(); type != null; type = type.BaseType)
                {
                    if (!type.IsGenericType || type.GetGenericTypeDefinition().FullName != "I2.Loc.LocalizeTarget`1") continue;
                    var target = type.GetGenericArguments()[0];
                    if (target != typeof(Text) && target != typeof(TextMesh)) break;
                    if (type.GetField("mTarget", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(__instance) is Component component && r.Loaded(component) && r.Provider())
                    { if (r.Active || r.legacy!.Tracked(component)) { __state.Legacy = component; r.legacy!.NativeWriting(component); } }
                    break;
                }
            }
            catch (Exception hf1Error) { r.Diagnostics.Failure(hf1Error, "RuntimeCallback"); r.Fail(FontReject.SourceIdentity); }
        }
        /// <summary>Closes a native writer frame, preserves its original exception and reconciles component state.</summary>
        /// <param name="__exception">Original exception supplied by Harmony; its identity is preserved.</param>
        /// <param name="__state">Scope carried between the matching Harmony prefix and postfix or finalizer.</param>
        /// <returns>Original exception passed to the finalizer, including null after successful native execution.</returns>
        private static Exception? AfterNative(Exception? __exception, NativeScope? __state)
        {
            var r = __state?.Runtime;
            if (r != null && __state != null)
            {
                bool commit = r.nativeFrames.Exit(__state.Frame, r.epoch, __exception == null);
                if (__state.Legacy != null) r.pendingLegacy.Add(__state.Legacy);
                if (__exception != null) { r.Diagnostics.Failure(__exception, "NativeFinalizer"); r.Diagnostics.Reject(FontReject.NativeException); }
                if (r.nativeFrames.Depth == 0)
                {
                    var pending = r.pending.ToArray(); r.pending.Clear();
                    var legacy = r.pendingLegacy.ToArray(); r.pendingLegacy.Clear();
                    if (commit && r.Active)
                    {
                        foreach (var label in pending) { r.tmp?.CompleteNativeWrite(label); r.Apply(label); if (r.tmp?.Bound(label) == true) { r.tmp.Origin(label, __state.Technology); r.Diagnostics.Bind(__state.Technology); } }
                        foreach (var component in legacy) { r.Apply(component); if (r.legacy?.Bound(component) == true) { r.legacy.Origin(component, __state.Technology); r.Diagnostics.Bind(__state.Technology); } }
                        if (pending.Length != 0 || legacy.Length != 0) r.Diagnostics.Accept(__state.Technology);
                    }
                }
            }
            return __exception;
        }
        /// <summary>Prepares the native input field's text and placeholder renderers without touching input values or selection.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__originalMethod">Actual native method whose Harmony callback is running.</param>
        private static void BeforeInput(TMP_InputField __instance, MethodBase __originalMethod)
        {
            var r = current; if (r == null || !r.Count(__originalMethod)) return;
            // Only renderer references: never text, compositionString, selection or event callbacks.
            if (__instance.textComponent != null) r.Apply(__instance.textComponent);
            if (__instance.placeholder is TMP_Text placeholder) r.Apply(placeholder);
        }
        /// <summary>Observes the native label after its own composition-aware update has run.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        private static void AfterInput(TMP_InputField __instance)
        { var r = current; if (r?.Active == true && __instance.textComponent != null) r.tmp?.Mesh(__instance.textComponent); }
        /// <summary>Adapts legacy text before native vertex generation when the active language qualifies.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__originalMethod">Actual native method whose Harmony callback is running.</param>
        private static void BeforeLegacyMesh(Text __instance, MethodBase __originalMethod) { var r = current; if (r != null && r.Count(__originalMethod)) r.Apply(__instance); }
        /// <summary>Records positive native geometry observations without modifying its vertices.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__0">VertexHelper filled by the original Text mesh generator.</param>
        private static void AfterLegacyMesh(Text __instance, VertexHelper __0) { var r = current; if (r?.Active == true) r.legacy?.Mesh(__instance, __0); }
        /// <summary>Releases or defers a tracked legacy lease according to the actual setter's ownership.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__originalMethod">Actual native method whose Harmony callback is running.</param>
        /// <param name="__state">Scope carried between the matching Harmony prefix and postfix or finalizer.</param>
        private static void BeforeLegacyWrite(Text __instance, MethodBase __originalMethod, out WriteScope? __state)
        {
            __state = null; var r = current; if (r == null || r.Mutating || !r.OnThread || r.disposed || r.failed) return;
            if (!r.Count(__originalMethod) && r.legacy?.Tracked(__instance) != true) return;
            if (!r.Provider()) return;
            bool native = r.NativeWriter(); __state = new WriteScope { Runtime = r, Native = native, Epoch = r.epoch }; if (native) r.legacy!.NativeWriting(__instance); else r.legacy!.ForeignWriting(__instance);
        }
        /// <summary>Applies a stable native legacy setter result only when writer and language observations still agree.</summary>
        /// <param name="__instance">Actual Unity component receiving the original native operation.</param>
        /// <param name="__state">Scope carried between the matching Harmony prefix and postfix or finalizer.</param>
        private static void AfterLegacyWrite(Text __instance, WriteScope? __state)
        { var r = current; if (r?.Active == true && __state?.Native == true && ReferenceEquals(__state.Runtime, r) && __state.Epoch == r.epoch) { if (r.nativeFrames.Depth != 0) r.pendingLegacy.Add(__instance); else r.Apply(__instance); } }
        /// <summary>Tracks native style use without changing a shared GUI skin.</summary>
        /// <param name="__originalMethod">Actual native method whose Harmony callback is running.</param>
        private static void ImguiHit(MethodBase __originalMethod)
        {
            // Only the committed style owner may contribute an IMGUI hit, even if
            // an earlier failed unpatch left a callback pending in Harmony.
            var runtime = current;
            if (runtime != null && runtime.imguiInstalled) runtime.Count(__originalMethod, runtime.imguiPlans);
        }
        /// <summary>Returns a private synchronized style during eligible GUI calls and the native style on local failure.</summary>
        /// <param name="original">Style supplied to the original native GUI call.</param>
        /// <returns>Private style selected by the eligible adapter or the preserved native style.</returns>
        internal static GUIStyle PrivateStyle(GUIStyle original)
        {
            var r = current;
            if (r == null || !r.imguiInstalled) return original;
            original = ImguiFontAdapter.Original(original);
            if (r?.Active != true || !r.Provider()) return original;
            try { return r.imgui!.Resolve(original); } catch (Exception hf1Error) { r.Diagnostics.Failure(hf1Error, "RuntimeCallback"); r.Diagnostics.Reject(FontReject.GlyphPreparation); return original; }
        }
        /// <summary>Preserves the exact exception from a native renderer and records available diagnostics.</summary>
        /// <param name="__exception">Original exception supplied by Harmony; its identity is preserved.</param>
        /// <returns>Original exception passed to the finalizer, including null after successful native execution.</returns>
        private static Exception? EngineException(Exception? __exception)
        { if (__exception != null) { current?.Diagnostics.Failure(__exception, "EngineFinalizer"); current?.Diagnostics.Reject(FontReject.NativeException); } return __exception; }
        /// <summary>Releases owned references at the outermost language write and suspends publication during nested writes.</summary>
        /// <param name="__state">Scope carried between the matching Harmony prefix and postfix or finalizer.</param>
        private static void LanguageChanging(out TaiwanFontRuntime? __state)
        {
            __state = current; var r = __state; if (r == null) return;
            Interlocked.Increment(ref r.epoch); r.Diagnostics.LanguageChanges++;
            if (r.OnThread)
            {
                r.languageDepth++;
                if (r.languageDepth == 1) { r.tmp?.RestoreAll(); r.legacy?.RestoreAll(); r.pending.Clear(); r.pendingLegacy.Clear(); }
                r.LanguageTrace("BeforeWriter");
            }
        }
        /// <summary>Reconciles the new language on the outermost finalizer while preserving the native writer's exception.</summary>
        /// <param name="__exception">Original exception supplied by Harmony; its identity is preserved.</param>
        /// <param name="__state">Scope carried between the matching Harmony prefix and postfix or finalizer.</param>
        /// <returns>Original exception passed to the finalizer, including null after successful native execution.</returns>
        private static Exception? LanguageChanged(Exception? __exception, TaiwanFontRuntime? __state)
        {
            var r = __state;
            if (r?.OnThread == true)
            {
                if (__exception != null) r.Diagnostics.Failure(__exception, "LanguageFinalizer");
                if (r.languageDepth > 0) r.languageDepth--;
                if (r.languageDepth == 0)
                {
                    try
                    {
                        // Use the final getter, including a writer that threw after changing it.
                        // Tick must not restore leases newly bound after this finalizer again.
                        r.lastTaiwan = r.playerEnabled && !r.failed && !r.disposed && r.Taiwan;
                        r.LanguageTrace("AfterWriter");
                        if (r.Active) { r.registry?.Reset(); r.CollectCorpus(); }
                    }
                    catch (Exception error) { r.Diagnostics.Failure(error, "LanguageReconcile"); }
                }
            }
            return __exception;
        }
        /// <summary>Emits the observed language generation and active/deferred lease counts at a lifecycle boundary.</summary>
        /// <param name="phase">Lifecycle boundary being recorded.</param>
        private void LanguageTrace(string phase)
        {
            try
            {
                string? name = contract.LanguageName.GetValue(null) as string, code = contract.LanguageCode.GetValue(null) as string;
                string language = FontTextPolicy.Taiwan(name, code) ? "Taiwan" : name == "English" && code == "en" ? "English" : name == "Chinese Simplified" && code == "zh-CN" ? "Simplified" : "Other";
                Diagnostics.State("LanguageLifecycle phase=" + phase + " epoch=" + Epoch + " depth=" + languageDepth + " language=" + language + " tmpLeases=" + (tmp?.Count ?? 0) + " legacyLeases=" + (legacy?.Count ?? 0) + " deferred=" + (tmp?.DeferredCount ?? 0), true);
            }
            catch (Exception error) { Diagnostics.Failure(error, "LanguageTrace"); }
        }
        /// <summary>Registers a newly loaded scene for incremental target discovery and optional corpus collection.</summary>
        /// <param name="scene">Unity scene whose loaded or unloaded objects affect incremental font discovery.</param>
        /// <param name="mode">Unity load mode accompanying the scene-loaded callback.</param>
        private void SceneLoaded(Scene scene, LoadSceneMode mode) { if (Active && Provider()) { registry!.Add(scene); CollectCorpus(); } }
        /// <summary>Advances pending lease checks and drops the departed scene's registry state.</summary>
        /// <param name="scene">Unity scene whose loaded or unloaded objects affect incremental font discovery.</param>
        private void SceneUnloaded(Scene scene) { if (OnThread) { tmp?.Tick(); legacy?.Tick(); registry?.Remove(scene); Diagnostics.SceneUnloaded(scene.handle); } }
        /// <summary>Processes bounded discovery and warm-up, retries pending restoration and periodically rechecks exact hook ownership.</summary>
        internal void Tick()
        {
            if (disposed || !OnThread || Time.unscaledTime < nextTick) return;
            nextTick = Time.unscaledTime + 0.05f;
            try
            {
                if (Quitting) { tmp?.Tick(); legacy?.Tick(); return; }
                if (failureRestorePending) { failureRestorePending = false; RestoreFailure(); RestoreSuccessfulSource(); }
                if (!failed && Time.unscaledTime >= nextOwnershipCheck)
                {
                    nextOwnershipCheck = Time.unscaledTime + 1; if (!OwnersSafe()) { Fail(FontReject.PatchConflict); return; }
                    if (imguiInstalled && !ImguiOwnersSafe()) DisableImgui(new InvalidOperationException("IMGUI ownership readback changed"), "Ownership");
                }
                bool taiwan = playerEnabled && !failed && Taiwan;
                if (languageDepth != 0) return;
                ObservePlayerEligibility(taiwan);
                if (taiwan && Provider()) { if (Time.unscaledTime >= nextCorpusCheck) { nextCorpusCheck = Time.unscaledTime + 1; CollectCorpus(); } CorpusBatch(); if (cachedAssets!.NativeGlyphCount != 0 && reportedNativeCoverage.Add(SelectedFontId)) Diagnostics.State("PartialGlyphCoverage source=" + SelectedFontId + " native-lookups=" + cachedAssets.NativeGlyphCount); registry!.Tick(); }
                tmp?.Tick(); legacy?.Tick();
                if (OtherAtlasBytes(null) > FontTextPolicy.AtlasByteBudget) { Fail(FontReject.AtlasBudget); return; }
                if (Time.unscaledTime >= nextTotals) { nextTotals = Time.unscaledTime + 30; Diagnostics.Snapshot(false, (tmp?.Count ?? 0) + (legacy?.Count ?? 0), registry?.SceneCount ?? 0, cachedAssets); }
            }
            catch (Exception hf1Error) { Diagnostics.Failure(hf1Error, "Runtime"); Fail(FontReject.GlyphPreparation); }
        }
        /// <summary>Records a shared failure, preserves recoverable sources and removes only the affected hook group when necessary.</summary>
        /// <param name="reason">Specific rejection category or unavailable-source explanation.</param>
        /// <param name="deferRestore">Whether restoration must wait until the active native callback can safely unwind.</param>
        internal void Fail(FontReject reason, bool deferRestore = false)
        {
            if (failed) return; failed = true; Diagnostics.Blocked = true; Diagnostics.Fault(reason.ToString()); Diagnostics.Reject(reason); Diagnostics.State("CoverageBlocked reason=" + reason);
            if (reason != FontReject.PatchConflict && successfulFontId != null && successfulFontId != SelectedFontId)
            { fallbackFontId = successfulFontId; failureRestorePending = true; }
            if (deferRestore) failureRestorePending = true; else RestoreFailure();
            if (reason == FontReject.PatchConflict)
            {
                DisableImgui(null, "SharedOwnership");
                if (RemoveComponents(Remove) && !imguiAttempted) Diagnostics.Installed = 0;
            }
            try { fault?.Invoke(reason); } catch (Exception hf1Error) { Diagnostics.Failure(hf1Error, "Runtime"); }
        }
        /// <summary>Restores tracked target references, then cancels pending callbacks on the failed source.</summary>
        private void RestoreFailure()
        {
            tmp?.RestoreAll(); legacy?.RestoreAll(); imgui?.Dispose();
            nativeFrames.Cancel(); pending.Clear(); pendingLegacy.Clear();
        }
        /// <summary>Reuses a previously successful source only if its resources remain present and exact hook ownership is still valid.</summary>
        private void RestoreSuccessfulSource()
        {
            string? id = fallbackFontId; fallbackFontId = null;
            if (id == null) return;
            if (!sourceAssets.ContainsKey(id) || !OwnersSafe())
            { Diagnostics.State("PreviousSuccessfulSourceRejected id=" + id + " expected=retained-source-and-exact-ownership observed=unavailable-or-overlap outcome=original-font-preserved"); return; }
            SelectPreparedSource(id, sourceAssets[id]);
            failed = false; requestFailed = true; Diagnostics.Blocked = false; playerStatus = "ApplyFailedPreviousRetained";
            Interlocked.Increment(ref epoch);
            if (Provider()) { registry!.Reset(); Diagnostics.State("PreviousSuccessfulSourceRetained id=" + id); }
        }
        /// <summary>Stops publication, releases owned style/target references, detaches events and verifies hook removal before disposing unpublished assets.</summary>
        /// <remarks>Restore owned component references before removing callbacks or releasing assets. References retained outside the coordinator can outlive this instance.</remarks>
        public void Dispose()
        {
            if (disposed) return;
            failed = true; DisableImgui(null, "Dispose"); tmp?.RestoreAll(); legacy?.RestoreAll(); disposed = true;
            nativeFrames.Cancel(); pending.Clear(); pendingLegacy.Clear();
            SceneManager.sceneLoaded -= SceneLoaded; SceneManager.sceneUnloaded -= SceneUnloaded;
            if (RemoveComponents(Remove) && !imguiAttempted) Diagnostics.Installed = 0;
            if (!Quitting) Diagnostics.Snapshot(false, (tmp?.Count ?? 0) + (legacy?.Count ?? 0), registry?.SceneCount ?? 0, cachedAssets, true);
            if (ReferenceEquals(current, this)) current = null;
            RetryCandidateCleanup();
            foreach (var pair in sourceAssets.Where(p => !p.Value.Published).ToArray()) { sourceAssets.Remove(pair.Key); if (ReferenceEquals(cachedAssets, pair.Value)) cachedAssets = null; ReleaseCandidate(pair.Value); }
            foreach (var prior in retainedRevisions.Where(a => !a.Published).ToArray()) { retainedRevisions.Remove(prior); if (ReferenceEquals(cachedAssets, prior)) cachedAssets = null; ReleaseCandidate(prior); }
            Diagnostics.State(HasRetained ? "DisabledReferencesRetained" : "Disabled");
        }
    }
}
