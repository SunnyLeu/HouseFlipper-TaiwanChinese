using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using HF1TW.Compatibility;
using HF1TW.Core;
using Mono.Cecil;

namespace HF1TW.Plugin
{
    /// <summary>Owns the verified translation hooks, process snapshot, player effect and their reversible lifetime.</summary>
    internal sealed class TranslationRuntime : IDisposable
    {
        /// <summary>Harmony owner shared only with the declared translation callback allowances.</summary>
        internal const string Owner = ModuleIdentity.Id + ".translation";
        /// <summary>Process singleton consulted by static Harmony callbacks.</summary>
        private static TranslationRuntime? current;
        /// <summary>Local diagnostic destination supplied by the plugin host.</summary>
        private readonly Action<string> log;
        /// <summary>Confirms the exact cooperating font callbacks before allowing overlap.</summary>
        private readonly Func<MethodBase, Patches?, bool> fontExact;
        /// <summary>Read a current Harmony snapshot for a particular method at the publication boundary.</summary>
        private readonly Func<MethodBase, Patches?> readPatches;
        /// <summary>Enumerate current patched methods when checking for this owner outside its verified plan.</summary>
        private readonly Func<IEnumerable<MethodBase>> patchedMethods;
        /// <summary>All Harmony slots whose owner, callback and ordering affect query eligibility.</summary>
        private static readonly FontPatchKind[] patchKinds = (FontPatchKind[])Enum.GetValues(typeof(FontPatchKind));
        /// <summary>Tracks failures in shared translation prerequisites.</summary>
        private readonly RuntimeHealth health = new RuntimeHealth(true);
        /// <summary>Queues local notices independently of query availability.</summary>
        private readonly RuntimeHealth notification = new RuntimeHealth(true);
        /// <summary>Best-effort process metadata retained even when the start time cannot be read.</summary>
        private string processIdentity = "processId=unknown processStartUtc=unknown";
        /// <summary>Correlation value for all translation diagnostics from this runtime.</summary>
        private readonly string session = Guid.NewGuid().ToString("N");
        /// <summary>Only this Unity thread may publish qualified translation results.</summary>
        private readonly int mainThread = Thread.CurrentThread.ManagedThreadId;
        /// <summary>Verified live host methods indexed by their semantics.</summary>
        private readonly Dictionary<string, MethodInfo> methods = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
        /// <summary>Expected callbacks retained for exact readback, removal and resume.</summary>
        private readonly List<FontPatchExpectation> plans = new List<FontPatchExpectation>();
        /// <summary>Suppresses identical logical events while retaining distinct keys, sources and reasons.</summary>
        private readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Conflicts observed against the installed query plan and the operations already notified in each episode.</summary>
        private readonly Dictionary<MethodBase, Dictionary<string, HashSet<string>>> installedConflicts = new Dictionary<MethodBase, Dictionary<string, HashSet<string>>>();
        /// <summary>Pre-install checks require absent callbacks and therefore cannot clear an installed-plan mismatch.</summary>
        private readonly Dictionary<MethodBase, Dictionary<string, HashSet<string>>> preinstallConflicts = new Dictionary<MethodBase, Dictionary<string, HashSet<string>>>();
        /// <summary>Unplanned uses of this owner. Only a completed global observation can establish their absence.</summary>
        private readonly Dictionary<MethodBase, Dictionary<string, HashSet<string>>> unplannedConflicts = new Dictionary<MethodBase, Dictionary<string, HashSet<string>>>();
        /// <summary>Harmony installation instance used to release only this owner's exact callbacks.</summary>
        private Harmony? harmony;
        /// <summary>Whole startup snapshot retained until process exit, including a deliberate empty snapshot.</summary>
        private TranslationSnapshot? snapshot;
        /// <summary>Player-facing notification state; lifetime is independent of text eligibility.</summary>
        private FaultNotice? notice;
        /// <summary>Verified host fields for live source order and right-to-left query state.</summary>
        private FieldInfo sources = null!, rtl = null!;
        /// <summary>Language/preference epoch, query volume and cumulative callback time for this process.</summary>
        private long epoch, queries, hits, misses, queryTicks;
        /// <summary>Track callback ownership and whether this instance may accept new queries.</summary>
        private bool installed, disposed;
        /// <summary>Player preference, initially off until a valid stored selection is applied.</summary>
        private bool playerEnabled;
        /// <summary>Point-in-time startup count, or null if no trustworthy aggregate is available.</summary>
        private int? eligibleCount;
        /// <summary>Records that some queried term or group required local fallback.</summary>
        private bool queryIsolationObserved;
        /// <summary>Same-batch assembly image that can be handed to the workshop contract reader once.</summary>
        private byte[]? startupImage;
        /// <summary>Optional display-refresh adapter for objects carrying actual query provenance.</summary>
        private TranslationDisplayRuntime? display;
        /// <summary>Records an optional refresh startup failure without withdrawing queries.</summary>
        private bool displayUnavailable;
        /// <summary>Last language/preference generation reconciled into existing display leases.</summary>
        private long displayEpoch = -1;
        /// <summary>Last effective combination of language, player choice and healthy core.</summary>
        private bool displayActive;
        /// <summary>Unity time for the next bounded ownership check of installed display callbacks.</summary>
        private float nextDisplayOwnership;
        /// <summary>Transfer ownership of the verified host image; a second caller receives null.</summary>
        /// <returns>The retained host image on its first transfer, or null once transferred or unavailable.</returns>
        internal byte[]? TakeStartupImage() { var image = startupImage; startupImage = null; return image; }
        /// <summary>Indicates whether the snapshot capability is ready, independently of the player preference.</summary>
        internal bool IsAvailable => snapshot != null && health.Healthy && !disposed;
        /// <summary>Read the current verified language getters after they have been bound.</summary>
        internal bool IsTaiwan => methods.ContainsKey("languageName") && Language().IsTaiwan;
        /// <summary>Translation display version comes from the same identity as the installed product.</summary>
        internal string ProductVersion => ModuleIdentity.Version;
        /// <summary>Describe the most relevant current effect, fault or evidence for the settings interface.</summary>
        internal string State => disposed ? "ExternalDisabled" : snapshot == null ? "PackageRejected" : !health.Healthy ? "Fault" : displayUnavailable || display?.Incomplete == true ? "DisplayRefreshIncomplete" : snapshot.Entries.Count == 0 ? "EmptySnapshot" : !IsTaiwan ? "LanguagePaused" : !playerEnabled ? "PlayerDisabled" : queryIsolationObserved ? "PartialIsolation" : hits > 0 ? "AppliedVisualUnverified" : eligibleCount == null ? "AwaitingSourceObservation" : eligibleCount == 0 ? "ZeroUsableKeys" : eligibleCount < snapshot.Entries.Count ? "PartialIsolation" : "ReadyForQueries";
        /// <summary>Count qualified results actually returned while the player enabled the effect.</summary>
        internal long AppliedQueries => hits;
        /// <summary>Report loaded entries even when no selected source is eligible.</summary>
        internal int? LoadedOverrideCount => snapshot?.Entries.Count;
        /// <summary>Change the effect, invalidate in-flight queries and reconcile currently owned text.</summary>
        /// <param name="value">Requested translation effect for eligible Taiwan-language queries and display leases.</param>
        /// <remarks>Changing the switch advances the epoch before reconciling cached text. Switching off restores owned text independently of query publication eligibility.</remarks>
        internal void SetPlayerEnabled(bool value) { if (playerEnabled == value) return; playerEnabled = value; Interlocked.Increment(ref epoch); display?.Refresh(); }
        /// <summary>Per-thread nesting depth prevents an inner source lookup from qualifying its caller.</summary>
        [ThreadStatic] private static int sourceDepth;
        /// <summary>Capture the host dependencies and diagnostic context without requiring process metadata.</summary>
        /// <param name="log">Host receiver for translation events, with session context attached by Report.</param>
        /// <param name="fontExact">Checks the cooperating font plan for the observed method and patch snapshot.</param>
        /// <param name="readStart">Reads process-start metadata for session correlation; failure leaves that metadata unknown.</param>
        /// <param name="readPatches">Obtains the live Harmony patch snapshot for one method.</param>
        /// <param name="patchedMethods">Enumerates current patched methods to detect use of this owner's ID outside the plan.</param>
        private TranslationRuntime(Action<string> log, Func<MethodBase, Patches?, bool> fontExact, Func<Process, DateTime> readStart,
            Func<MethodBase, Patches?> readPatches, Func<IEnumerable<MethodBase>> patchedMethods)
        {
            this.log = log; this.fontExact = fontExact;
            this.readPatches = readPatches; this.patchedMethods = patchedMethods;
            try
            {
                using (var process = Process.GetCurrentProcess())
                    processIdentity = "processId=" + process.Id + " processStartUtc=" + readStart(process).ToUniversalTime().ToString("o");
            }
            catch (Exception ex) { DebugSafeException.ReportLocal(ex, "Translation.ProcessIdentity"); }
        }
        /// <summary>Record one logical event per distinct detail and preserve undelivered text on sink failure.</summary>
        /// <param name="status">Event describing the decision or observed runtime state.</param>
        /// <param name="fields">Concrete operation, object identity or evidence associated with this event.</param>
        /// <remarks>Deduplication includes both status and detail. If delivery fails, the secondary logger error carries the undelivered record.</remarks>
        private void Report(string status, string fields = "")
        {
            if (reported.Add(status + " " + fields)) WriteEvent(status, fields);
        }

        /// <summary>Deliver an event whose lifetime and deduplication have already been decided by its producer.</summary>
        /// <param name="status">Observed feature state or refusal being recorded.</param>
        /// <param name="fields">Concrete operation and identity details to include in this session.</param>
        private void WriteEvent(string status, string fields)
        {
            string message = "[HF1TW.Translation] session=" + session + " status=" + status + " " + processIdentity + " " + fields;
            try { log(message); }
            catch (Exception error)
            {
                error.Data["UndeliveredMessage"] = message;
                DebugSafeException.ReportLocal(error, "Translation.Logger");
            }
        }
        /// <summary>Parse the complete receipt-owned snapshot. No second snapshot is distributed or merged.</summary>
        /// <param name="readOwned">Reads the complete snapshot bytes after verifying current installation ownership.</param>
        /// <param name="path">Snapshot location to preserve with diagnostics and load timing.</param>
        /// <returns>The complete validated snapshot, including a deliberate empty set.</returns>
        /// <exception cref="FormatException">The snapshot grammar or structure is invalid.</exception>
        /// <exception cref="IOException">The input cannot be read or its installed identity fails verification.</exception>
        private TranslationSnapshot LoadPack(Func<byte[]> readOwned, string path)
        {
            long memory = GC.GetTotalMemory(false);
            var clock = Stopwatch.StartNew();
            try
            {
                var selected = TranslationSnapshot.Parse(readOwned());
                Report(selected.Entries.Count == 0 ? "EmptySnapshot" : "Selected",
                    "entries=" + selected.Entries.Count + " path=" + path + " loadMs=" +
                    clock.Elapsed.TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture) +
                    " memoryDeltaBytes=" + (GC.GetTotalMemory(false) - memory));
                return selected;
            }
            catch (Exception error) { error.Data["SnapshotPath"] = path; throw; }
        }

        /// <summary>Validate the installer receipt and the exact bytes about to be decoded.</summary>
        /// <param name="directory">Installed plugin directory containing the snapshot and its receipt.</param>
        /// <returns>Exact snapshot bytes whose digest matches the completed receipt.</returns>
        /// <exception cref="InvalidDataException">The receipt phase, owner, matching path count or content digest is inconsistent.</exception>
        /// <exception cref="IOException">A file or path cannot be read safely.</exception>
        private static byte[] ReadOwnedSnapshot(string directory)
        {
            const string name = "zh-TW.json";
            const string destination = "BepInEx/plugins/HF1TW/" + name;
            var receipt = TranslationJson.Parse(ReadLocal(directory, "ownership.json"), 6);
            string schema = TranslationJson.Text(receipt, "schema");
            string owner = TranslationJson.Text(receipt, "owner");
            string phase = TranslationJson.Text(receipt, "phase");
            if (schema != "HF1TW.Ownership/3" || owner != ModuleIdentity.Id || phase != "Complete")
                throw new InvalidDataException("Expected completed HF1TW.Ownership/3 receipt for " + ModuleIdentity.Id +
                    "; schema=" + schema + " owner=" + owner + " phase=" + phase);
            var rows = TranslationJson.Array(receipt, "files").Select(TranslationJson.Object)
                .Where(row => TranslationJson.Text(row, "destination") == destination).ToArray();
            if (rows.Length != 1) throw new InvalidDataException("Expected one receipt row for " + destination + "; found=" + rows.Length);
            string expected = TranslationJson.Sha(rows[0], "sha256");
            byte[] bytes = ReadLocal(directory, name);
            string actual = Fingerprint.Bytes(bytes);
            if (actual != expected) throw new InvalidDataException("Snapshot digest mismatch: expected=" + expected + " actual=" + actual);
            return bytes;
        }

        /// <summary>Record a shared prerequisite failure, suspend unsafe queries and notify the player.</summary>
        /// <param name="error">Original shared-prerequisite failure to record before suspending queries.</param>
        /// <param name="stage">Startup or callback stage that could not safely continue.</param>
        private void Failure(Exception error, string stage)
        { DebugSafeException.ReportLocal(error, "Translation." + stage); health.Fail(stage); notification.Fail(stage); EnsureNotice(); Report("Fault", "stage=" + stage + " notification=PendingNativeDialog"); }
        /// <summary>Lazily create the real translation fault notification before any startup work can fail.</summary>
        private void EnsureNotice()
        { if (notice == null) notice = new FaultNotice(diagnostic: code => Report("Notice" + code, "visual=VISUAL_UNVERIFIED")); }
        /// <summary>Prepare the verified translation capability. The persisted player preference controls its effect.</summary>
        /// <param name="log">Host receiver for translation and startup diagnostics.</param>
        /// <param name="fontExact">Confirms the exact font callbacks allowed to coexist on a protected method.</param>
        /// <returns>The initialized runtime, including a diagnosable unavailable state if a shared prerequisite failed.</returns>
        /// <remarks>Only verified same-image methods receive callbacks. Optional display or eligibility-statistics failures have independent error boundaries.</remarks>
        internal static TranslationRuntime Start(Action<string> log, Func<MethodBase, Patches?, bool> fontExact)
        {
            var runtime = new TranslationRuntime(log, fontExact, process => process.StartTime, Harmony.GetPatchInfo, Harmony.GetAllPatchedMethods);
            string stage = "Initialization";
            using var timing = new StartupTiming("Translation", log);
            try
            {
                if (current != null) throw new InvalidOperationException("TranslationDuplicateStartup");
                current = runtime;
                runtime.EnsureNotice();
                stage = "Load";
                timing.Stage(stage);
                string directory = Path.GetDirectoryName(typeof(TranslationRuntime).Assembly.Location)!;
                runtime.snapshot = runtime.LoadPack(() => ReadOwnedSnapshot(directory), Path.Combine(directory, "zh-TW.json"));
                if (runtime.snapshot.Entries.Count == 0) return runtime;
                var game = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "Assembly-CSharp");
                if (SynchronizationContext.Current?.GetType().FullName != "UnityEngine.UnitySynchronizationContext")
                    throw new InvalidOperationException("TranslationUnityThread");
                stage = "MethodContract";
                timing.Stage(stage);
                byte[] image = File.ReadAllBytes(game.Location);
                runtime.startupImage = image;
                using (var metadata = AssemblyDefinition.ReadAssembly(new MemoryStream(image, false)))
                using (var catalog = new FontHookContract(game, image, metadata.MainModule.Mvid.ToString()))
                {
                    var contract = TranslationQueryContract.Inspect(metadata, game.Location);
                    foreach (var pair in contract.Methods) runtime.methods.Add(pair.Key, catalog.Bind(pair.Value));
                    runtime.sources = game.ManifestModule.ResolveField(contract.Sources.MetadataToken.ToInt32());
                    runtime.rtl = game.ManifestModule.ResolveField(contract.Rtl.MetadataToken.ToInt32());
                }
                MethodInfo Callback(string name) => typeof(TranslationRuntime).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;
                runtime.plans.Add(new FontPatchExpectation(runtime.methods["query"], Callback(nameof(QueryPrefix)), Callback(nameof(QueryPostfix)), null, Callback(nameof(QueryFinalizer))));
                runtime.plans.Add(new FontPatchExpectation(runtime.methods["sourceQuery"], Callback(nameof(SourcePrefix)), Callback(nameof(SourcePostfix)), null, Callback(nameof(SourceFinalizer))));
                runtime.plans.Add(new FontPatchExpectation(runtime.methods["platform"], Callback(nameof(PlatformPrefix)), null, null, Callback(nameof(PlatformFinalizer))));
                runtime.plans.Add(new FontPatchExpectation(runtime.methods["specialization"], null, Callback(nameof(SpecializationObserved)), null, null));
                runtime.plans.Add(new FontPatchExpectation(runtime.methods["specializationFallback"], null, Callback(nameof(FallbackObserved)), null, null));
                foreach (var pair in runtime.methods.Where(p => p.Key.StartsWith("languageWriter", StringComparison.Ordinal))) runtime.plans.Add(new FontPatchExpectation(pair.Value, Callback(nameof(LanguageChanging)), null, null, null));
                stage = "Ownership";
                timing.Stage(stage);
                if (!runtime.OwnersSafe(false, "Startup")) throw new InvalidOperationException("TranslationForeignOverlap");
                runtime.harmony = new Harmony(Owner); stage = "Install";
                int applied = 0;
                bool success = I2FontPatchTransaction.Install(runtime.plans, () => runtime.OwnersSafe(applied == runtime.plans.Count, "Installation"), plan =>
                {
                    HarmonyMethod? Patch(FontPatchKind kind) => plan.Callback(kind) == null ? null : new HarmonyMethod(plan.Callback(kind)) { priority = Priority.Normal };
                    runtime.harmony.Patch(plan.Method, prefix: Patch(FontPatchKind.Prefix), postfix: Patch(FontPatchKind.Postfix), finalizer: Patch(FontPatchKind.Finalizer));
                    ++applied;
                }, runtime.RemovePlan, plan => new[] { FontPatchKind.Prefix, FontPatchKind.Postfix, FontPatchKind.Finalizer }
                    .Any(kind => FontPatchOwnership.Values(Harmony.GetPatchInfo(plan.Method), kind).Any(p => p.owner == Owner && p.PatchMethod == plan.Callback(kind))), out bool rollbackComplete);
                if (!success) { runtime.Report(rollbackComplete ? "InstallRolledBack" : "RollbackFailed"); throw new InvalidOperationException("TranslationInstallationFailed; original failure recorded by I2FontPatchTransaction"); }
                runtime.installed = true;
                if (!runtime.OwnersSafe(true, "InstallationReadback")) throw new InvalidOperationException("TranslationHookReadback");
                runtime.OpenDisplay(image);
                runtime.Report("HooksInstalled", "visual=NOT_EXECUTED");
                runtime.ObserveEligibility(runtime.ReportEligibility);
                return runtime;
            }
            catch (Exception error)
            {
                error.Data["HF1TW.ModuleDirectory"] = Path.GetDirectoryName(typeof(TranslationRuntime).Assembly.Location);
                error.Data["HF1TW.FailureStage"] = stage;
                runtime.Failure(error, stage); runtime.RemoveOwnCallbacks(); return runtime;
            }
        }
        /// <summary>Read an installed file only after checking its full local path for redirection.</summary>
        /// <param name="directory">Installed module directory under which the file resides.</param>
        /// <param name="name">Fixed product filename selected by the caller.</param>
        /// <returns>All bytes read after inspecting the path chain.</returns>
        /// <exception cref="IOException">The path contains a reparse point or file I/O fails.</exception>
        private static byte[] ReadLocal(string directory, string name)
        {
            string path = Path.Combine(directory, name);
            for (var item = new FileInfo(path) as FileSystemInfo; item != null; item = item is FileInfo file ? file.Directory : ((DirectoryInfo)item).Parent)
                if (item.Exists && (item.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("TranslationReparsePoint:" + item.FullName);
            return File.ReadAllBytes(path);
        }
        /// <summary>Identify overloaded and dynamic methods without assuming a metadata token exists.</summary>
        /// <param name="method">Reflected original or callback to identify in an ownership observation.</param>
        /// <returns>Scoped member identity and signature, or an explicit absent marker.</returns>
        private static string DescribeMethod(MethodBase? method) => method == null ? "<absent>" :
            (method.DeclaringType?.AssemblyQualifiedName ?? method.Module.Name + "#" +
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(method)) + "::" + method;

        /// <summary>Capture one ownership conflict and stop further cached publication in an active refresh.</summary>
        /// <param name="observed">Conflict identities seen in this protected set or global owner scan. Created only on a refusal.</param>
        /// <param name="method">Actual method whose patch slot is inconsistent with the verified plan.</param>
        /// <param name="kind">Harmony slot containing the conflicting or missing callback.</param>
        /// <param name="expected">Required owner, callback or allowed ordering for this slot.</param>
        /// <param name="patch">The actual conflicting patch, or null for a missing expected callback.</param>
        private void ObserveOverlap(ref HashSet<string>? observed, MethodBase method, FontPatchKind kind, string expected, Patch? patch)
        {
            display?.RejectBatchPublication();
            string detail = patch == null ? "<absent>" : "owner=" + patch.owner + " callback=" + DescribeMethod(patch.PatchMethod) +
                " priority=" + patch.priority + " before=[" + string.Join(",", patch.before) + "] after=[" +
                string.Join(",", patch.after) + "] wrapTryCatch=" + patch.wrapTryCatch;
            (observed ??= new HashSet<string>(StringComparer.Ordinal)).Add("method=" + DescribeMethod(method) + " kind=" + kind +
                " expected=" + expected + " observed=" + detail + " outcome=TranslationOperationRejected");
        }

        /// <summary>Retire cleared conflicts on this method and queue each affected operation's first notice.</summary>
        /// <param name="history">Active episodes grouped by method for one ownership requirement.</param>
        /// <param name="method">The exact method whose patch slots were inspected.</param>
        /// <param name="observed">Conflict identities actually seen on this method during the scan.</param>
        /// <param name="examinedAll">True when all slots on this method were examined. A failed read cannot clear an unseen conflict.</param>
        /// <param name="operation">Caller whose rejection is being reported.</param>
        /// <param name="notices">New records to deliver after updating history, allowing a log listener to reenter.</param>
        private static void ReconcileConflicts(Dictionary<MethodBase, Dictionary<string, HashSet<string>>> history,
            MethodBase method, HashSet<string>? observed, bool examinedAll, string operation, ref List<string>? notices)
        {
            if (observed == null)
            {
                if (examinedAll && history.Count != 0) history.Remove(method);
                return;
            }
            if (!history.TryGetValue(method, out var active))
            {
                active = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                history.Add(method, active);
            }
            else if (examinedAll)
            {
                foreach (var prior in active.Keys.Where(detail => !observed.Contains(detail)).ToArray()) active.Remove(prior);
            }
            foreach (var detail in observed)
            {
                if (!active.TryGetValue(detail, out var operations)) active.Add(detail, operations = new HashSet<string>(StringComparer.Ordinal));
                if (operations.Add(operation)) (notices ??= new List<string>()).Add(detail);
            }
        }

        /// <summary>Check exact live callbacks, cooperating font ownership and unplanned uses of this owner.</summary>
        /// <param name="complete">Require all planned translation callbacks when true, or their absence before installation when false.</param>
        /// <param name="operation">Operation that would use or establish this query ownership.</param>
        /// <returns>True only for the expected translation plan and allowed font coexistence.</returns>
        /// <remarks>The installed and pre-install plans have different expectations. Each completed observation retires only absent conflicts in its own scope. The global scan for this owner runs only after the protected methods pass. A refusal also invalidates an active display batch before its next publication.</remarks>
        private bool OwnersSafe(bool complete, string operation)
        {
            MethodBase? observing = null;
            FontPatchKind? observingKind = null;
            Patch? observingPatch = null;
            Exception? readFailure = null;
            var history = complete ? installedConflicts : preinstallConflicts;
            HashSet<string>? observed = null;
            List<string>? notices = null;
            try
            {
                bool safe = true;
                foreach (var method in methods.Values.Distinct())
                {
                    observing = method; observingKind = null; observingPatch = null; observed = null;
                    var patches = readPatches(method);
                    var plan = plans.SingleOrDefault(p => p.Method.Equals(method));
                    bool? fontMatches = null;
                    foreach (var kind in patchKinds)
                    {
                        observingKind = kind; observingPatch = null;
                        var expected = complete ? plan?.Callback(kind) : null;
                        var all = FontPatchOwnership.Values(patches, kind);
                        int ownCount = 0;
                        foreach (var patch in all)
                        {
                            observingPatch = patch;
                            if (patch.owner == Owner)
                            {
                                ++ownCount;
                                if (expected != null && ownCount == 1 && patch.PatchMethod == expected &&
                                    patch.priority == Priority.Normal && patch.before.Length == 0 && patch.after.Length == 0 && !patch.wrapTryCatch) continue;
                                string shape = expected == null ? "no callback for " + Owner :
                                    "one callback=" + DescribeMethod(expected) + " owner=" + Owner + " priority=" + Priority.Normal +
                                    " before=[] after=[] wrapTryCatch=False; observedOwnOrdinal=" + ownCount;
                                ObserveOverlap(ref observed, method, kind, shape, patch);
                            }
                            else
                            {
                                if (patch.owner == I2FontPolicy.Owner && (fontMatches ??= fontExact(method, patches))) continue;
                                ObserveOverlap(ref observed, method, kind, "no foreign callback except the verified " + I2FontPolicy.Owner + " plan", patch);
                            }
                            safe = false;
                        }
                        if (expected != null && ownCount == 0)
                        {
                            ObserveOverlap(ref observed, method, kind, "one callback=" + DescribeMethod(expected) +
                                " owner=" + Owner + " priority=" + Priority.Normal + " before=[] after=[] wrapTryCatch=False", null);
                            safe = false;
                        }
                    }
                    ReconcileConflicts(history, method, observed, true, operation, ref notices);
                }
                if (!safe) return false;

                // An unplanned method can disappear entirely from the global enumeration.
                // Only an enumeration that reaches its end establishes that absence.
                history = unplannedConflicts;
                observing = null; observingKind = null; observingPatch = null; observed = null;
                var absent = history.Count == 0 ? null : new HashSet<MethodBase>(history.Keys);
                foreach (var method in patchedMethods())
                {
                    if (methods.Values.Contains(method)) continue;
                    absent?.Remove(method);
                    observing = method; observingKind = null; observingPatch = null; observed = null;
                    var patches = readPatches(method);
                    foreach (var kind in patchKinds)
                    {
                        observingKind = kind; observingPatch = null;
                        foreach (var patch in FontPatchOwnership.Values(patches, kind))
                        {
                            observingPatch = patch;
                            if (patch.owner != Owner) continue;
                            ObserveOverlap(ref observed, method, kind, "no translation-owned callback on an unplanned method", patch);
                            safe = false;
                        }
                    }
                    ReconcileConflicts(history, method, observed, true, operation, ref notices);
                    observing = null; observingKind = null; observingPatch = null; observed = null;
                }
                if (absent != null) foreach (var method in absent) history.Remove(method);
                return safe;
            }
            catch (Exception error)
            {
                display?.RejectBatchPublication();
                if (observing != null) ReconcileConflicts(history, observing, observed, false, operation, ref notices);
                error.Data["operation"] = operation;
                error.Data["method"] = DescribeMethod(observing);
                error.Data["kind"] = observingKind?.ToString() ?? "<not yet observed>";
                if (observingPatch != null)
                {
                    error.Data["owner"] = observingPatch.owner;
                    error.Data["priority"] = observingPatch.priority;
                }
                error.Data["outcome"] = "Ownership could not be established; translation operation rejected";
                readFailure = error;
                return false;
            }
            finally
            {
                // Deliver only after committing the observations. A listener may synchronously query again.
                if (notices != null)
                    foreach (string detail in notices) WriteEvent("OwnershipConflict", "operation=" + operation + " " + detail);
                if (readFailure != null) DebugSafeException.ReportLocal(readFailure, "Translation.OwnershipObservation");
            }
        }
        /// <summary>Declare only the translation prefix on shared language writers to the font subsystem.</summary>
        /// <param name="roles">Current method-role associations inspected by the font coordinator.</param>
        /// <returns>Exact translation prefixes permitted on language writers shared with the font coordinator.</returns>
        internal static IEnumerable<FontPatchAllowance> FontAllowances(IEnumerable<KeyValuePair<MethodBase, string>> roles)
        {
            foreach (var role in roles.Where(r => r.Value.StartsWith("languageWriter", StringComparison.Ordinal)))
                yield return new FontPatchAllowance(role.Key, Owner, FontPatchKind.Prefix, typeof(TranslationRuntime).GetMethod(nameof(LanguageChanging), BindingFlags.Static | BindingFlags.NonPublic)!);
        }
        /// <summary>Read both live language values under one epoch; discard a transition observed in flight.</summary>
        /// <returns>Both host getter values at a single epoch, or an unknown sample if the epoch changed between reads.</returns>
        private LanguageSnapshot Language()
        {
            long before = Interlocked.Read(ref epoch); string? name = methods["languageName"].Invoke(null, null) as string;
            string? code = methods["languageCode"].Invoke(null, null) as string;
            return before == Interlocked.Read(ref epoch) ? new LanguageSnapshot(name, code, before) : new LanguageSnapshot(null, null, -1);
        }
        /// <summary>A damaged term or a late source affects only the query and its true atomic siblings.</summary>
        /// <param name="key">Exact key selected by the active query or atomic sibling check.</param>
        /// <returns>Qualified provenance from the current first matching source, otherwise null.</returns>
        private TranslationSource? Resolve(string key) => ObserveSource(key, true);

        /// <summary>Read current sources. Aggregate statistics omit routine missing-key messages.</summary>
        /// <param name="key">Snapshot key to find in current host source order.</param>
        /// <param name="diagnose">Whether ordinary key-level mismatch details should reach the local log.</param>
        /// <returns>The current matching Taiwan source observation, or null for missing, ineligible or failed source data.</returns>
        private TranslationSource? ObserveSource(string key, bool diagnose)
        {
            try
            {
                if (sources.GetValue(null) is IEnumerable list)
                    return TranslationSources.Resolve(list, snapshot!.Entries[key], diagnose ? detail => Report("SourceObservation", detail) : (Action<string>?)null);
                Report("SourcesNotReady", "key=" + key + " field=" + sources);
            }
            catch (Exception error) { IsolateObservation(key, null, error); }
            return null;
        }

        /// <summary>Preserve the fault with the affected key/source and leave unrelated hooks installed.</summary>
        /// <param name="key">Snapshot key whose source could not be inspected.</param>
        /// <param name="source">Known source object, or null for a failure resolving the source list.</param>
        /// <param name="error">Original observation exception to retain with key and source identity.</param>
        private void IsolateObservation(string key, object? source, Exception error)
        {
            queryIsolationObserved = true;
            error.Data["TranslationKey"] = key;
            error.Data["Source"] = source == null ? "source-list resolution" : source.GetType().FullName +
                "#" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(source);
            DebugSafeException.ReportLocal(error, "Translation.SourceObservation");
            notification.Fail("SourceObservation");
        }

        /// <summary>Startup statistics have no authority to retract already verified query callbacks.</summary>
        /// <param name="observe">Optional all-key statistics pass to run after establishing query capability.</param>
        private void ObserveEligibility(Action observe)
        {
            try { observe(); }
            catch (Exception error)
            {
                eligibleCount = null;
                DebugSafeException.ReportLocal(error, "Translation.EligibilityStatistics");
                Report("EligibilityStatisticsUnavailable", "queries=Preserved");
            }
        }
        /// <summary>Start optional display reconciliation while preserving queries if this adapter fails.</summary>
        /// <param name="image">Bytes of the same verified host image used to bind the query callbacks.</param>
        private void OpenDisplay(byte[] image)
        {
            try { display = new TranslationDisplayRuntime(() => !disposed && health.Healthy && playerEnabled && IsTaiwan, DisplayOwnershipSafe, DisplayEligible, () => Interlocked.Read(ref epoch), methods["query"].Module.Assembly, image); }
            catch (Exception error) { displayUnavailable = true; DebugSafeException.ReportLocal(error, "Translation.DisplayStartup"); notification.Fail("DisplayRefreshIncomplete"); Report("DisplayRefreshIncomplete", "queries=Preserved"); }
        }
        /// <summary>Check the same protected query methods before publishing a retained display result.</summary>
        /// <returns>True when current query ownership allows previously registered text to be published in this scope.</returns>
        private bool DisplayOwnershipSafe() => OwnersSafe(true, "DisplayPublication");
        /// <summary>Revalidate source, format and any group siblings before restoring a leased display string.</summary>
        /// <param name="key">Exact key carried by the registered query result.</param>
        /// <param name="original">Unprojected official output recorded with that result.</param>
        /// <param name="translated">Unprojected replacement recorded with that result.</param>
        /// <returns>True if the current key and atomic siblings remain source/format eligible and the recorded pair still matches.</returns>
        private bool DisplayEligible(string key, string original, string translated)
        {
            var snapshot = this.snapshot;
            if (snapshot == null || !snapshot.Entries.TryGetValue(key, out var entry)) return false;
            var members = entry.GroupId == null ? (IEnumerable<string>)new[] { key } : snapshot.Groups[entry.GroupId];
            foreach (string member in members)
            {
                var candidate = snapshot.Entries[member]; var source = Resolve(member);
                if (source == null || !candidate.MatchesOriginal(source.Raw, out _) ||
                    !TranslationFormat.TryPrepare(source.Raw, candidate.Text, out string observed, out string replacement, out _) ||
                    member == key && (observed != original || replacement != translated)) return false;
            }
            return true;
        }
        /// <summary>Count current eligible entries for diagnostics. Future source changes are checked at query time.</summary>
        private void ReportEligibility()
        {
            var snapshot = this.snapshot!;
            if (!(sources.GetValue(null) is IEnumerable list) || !list.Cast<object?>().Any(item => item != null))
            {
                eligibleCount = null;
                Report("SourcesNotReady", "snapshotEntries=" + snapshot.Entries.Count + " observation=PointInTime");
                return;
            }
            int eligible = 0;
            foreach (var entry in snapshot.Entries.Values)
            {
                IEnumerable<string> keys = entry.GroupId == null ? new[] { entry.Key } : snapshot.Groups[entry.GroupId];
                if (keys.All(k => { var source = ObserveSource(k, false); return source != null && TranslationFormat.Supported(source.Raw, snapshot.Entries[k].Text); })) ++eligible;
            }
            eligibleCount = eligible;
            Report(eligible == 0 ? "ZeroUsableKeys" : "SourceEligibility", "eligible=" + eligible + " total=" + snapshot.Entries.Count + " observation=PointInTime");
        }
        /// <summary>Invalidate qualifications captured before a language mutation.</summary>
        private static void LanguageChanging() { var runtime = current; if (runtime != null) Interlocked.Increment(ref runtime.epoch); }
        /// <summary>Begin observing the actual inner platform-selection branch for the active query.</summary>
        /// <param name="__state">Receives true when this prefix entered a tracked platform call scope.</param>
        private static void PlatformPrefix(ref bool __state)
        {
            var frame = TranslationQueryGuard.Current; if (frame == null) return;
            __state = true; if (++frame.PlatformDepth != 1) frame.Tainted = true;
        }
        /// <summary>Balance the observed platform call scope while preserving any original exception.</summary>
        /// <param name="__exception">Original host exception, or null on success.</param>
        /// <param name="__state">Whether the matching prefix entered the platform scope.</param>
        /// <returns>The original exception instance, including null on success.</returns>
        private static Exception? PlatformFinalizer(Exception? __exception, bool __state)
        { if (__state && TranslationQueryGuard.Current != null) --TranslationQueryGuard.Current.PlatformDepth; return __exception; }
        /// <summary>Require an actual PC result from the host specialization getter.</summary>
        /// <param name="__result">Specialization selected by the host getter.</param>
        /// <param name="__runOriginal">Whether Harmony allowed that getter to run.</param>
        private static void SpecializationObserved(string __result, bool __runOriginal)
        {
            var frame = TranslationQueryGuard.Current; if (frame == null || frame.PlatformDepth != 1) return;
            if (!__runOriginal || __result != "PC") frame.Tainted = true;
            else frame.PcSpecializationObserved = true;
        }
        /// <summary>Validate the host's PC-to-Any fallback without supplying a platform value.</summary>
        /// <param name="__0">Platform specialization whose fallback was requested.</param>
        /// <param name="__result">Fallback specialization returned by the host.</param>
        /// <param name="__runOriginal">Whether the host fallback method actually ran.</param>
        private static void FallbackObserved(string __0, string __result, bool __runOriginal)
        {
            var frame = TranslationQueryGuard.Current; if (frame == null || frame.PlatformDepth != 1) return;
            if (!__runOriginal || __0 != "PC" || __result != "Any") frame.Tainted = true;
        }
        /// <summary>Capture language and query identity only on an eligible foreground invocation.</summary>
        /// <param name="__0">Original query key, including null for an ineligible lookup.</param>
        /// <param name="__state">Receives the thread-local query scope used by source observation, postfix and finalizer.</param>
        private static void QueryPrefix(string? __0, ref TranslationQueryFrame? __state)
        {
            var runtime = current; if (runtime == null || runtime.disposed || !runtime.health.Healthy) return;
            try
            {
                __state = TranslationQueryGuard.Enter(Thread.CurrentThread.ManagedThreadId == runtime.mainThread, __0);
                if (__state.MainThread && !__state.Tainted && __0 != null && runtime.snapshot!.Entries.ContainsKey(__0)) __state.Before = runtime.Language();
            }
            catch (Exception ex) { runtime.Failure(ex, "QueryPrefix"); }
        }
        /// <summary>Mark original source nesting and start fresh platform evidence for its return.</summary>
        /// <param name="__state">Receives true when this source call increments the active query's nesting depth.</param>
        private static void SourcePrefix(ref bool __state)
        {
            if (TranslationQueryGuard.Current == null) return;
            __state = true;
            if (++sourceDepth != 1) TranslationQueryGuard.Current.SourceReentered = true;
            else TranslationQueryGuard.Current.PcSpecializationObserved = false;
        }
        /// <summary>Observe exactly the source that returned the successful raw-language result.</summary>
        /// <param name="__instance">Actual language source executing the original lookup.</param>
        /// <param name="__0">Term key supplied to the source lookup.</param>
        /// <param name="__1">Unmodified result from the source, before the outer query returns.</param>
        /// <param name="__2">Explicit source language, or null for the current language.</param>
        /// <param name="__3">Explicit string passed to the native term-value lookup; only its null/default branch is qualified.</param>
        /// <param name="__4">Native option that adds a language-row predicate; only the verified false branch can supply provenance.</param>
        /// <param name="__5">Boolean passed to the native term lookup; only its verified false branch is accepted.</param>
        /// <param name="__result">Whether the native lookup reported success.</param>
        /// <param name="__runOriginal">Whether the native source method executed.</param>
        /// <remarks>Only one successful qualifying source may supply provenance. The original raw field and selected platform behavior must explain the observed native text before the frame can retain the source. Reader faults taint this query and are recorded with its key.</remarks>
        private static void SourcePostfix(object __instance, string? __0, string? __1, string? __2, string? __3, bool __4, bool __5, bool __result, bool __runOriginal)
        {
            var frame = TranslationQueryGuard.Current; var runtime = current;
            if (runtime == null || frame == null || !frame.MainThread || frame.Tainted || frame.Before?.IsTaiwan != true || frame.Key != __0 || !__result || !__runOriginal) return;
            ++frame.SuccessfulSources;
            if (__2 != null && __2 != LanguageSnapshot.TaiwanName || __3 != null || __4 || __5) return;
            try
            {
                if (!runtime.snapshot!.Entries.TryGetValue(__0!, out var entry)) return;
                var observed = TranslationSources.Read(__instance, entry, detail => runtime.Report("SourceObservation", detail));
                if (observed == null) return;
                if (!TranslationFormat.TryPrepare(observed.Raw, entry.Text, out string projected, out _, out string reason))
                {
                    runtime.Report("FormatIsolated", "key=" + entry.Key + " reason=" + reason + " original=" + observed.Raw + " translation=" + entry.Text);
                    return;
                }
                if (projected != __1)
                {
                    runtime.Report("SourceOutputMismatch", "key=" + entry.Key + " expected=" + projected + " observed=" + (__1 ?? "<null>"));
                    return;
                }
                if (TranslationFormat.HasPlatform(observed.Raw) && !frame.PcSpecializationObserved)
                {
                    runtime.Report("PlatformSourceIsolated", "key=" + entry.Key + " expected=PC observed=no confirmed PC specialization");
                    return;
                }
                frame.Source = observed;
            }
            catch (Exception ex) { frame.Tainted = true; runtime.IsolateObservation(__0!, __instance, ex); }
        }
        /// <summary>Restore thread-local source depth even when the host throws.</summary>
        /// <param name="__exception">Original source lookup exception, if any.</param>
        /// <param name="__state">Whether this source call incremented depth.</param>
        /// <returns>The same exception supplied by the host, or null.</returns>
        private static Exception? SourceFinalizer(Exception? __exception, bool __state)
        { if (__state) --sourceDepth; return __exception; }
        /// <summary>Publish a replacement only after rechecking language, ownership, source and format.</summary>
        /// <param name="__7">Explicit language override supplied to the original query.</param>
        /// <param name="__1">Native output; only an eligible enabled result may replace this reference.</param>
        /// <param name="__result">Unchanged native success flag.</param>
        /// <param name="__runOriginal">Whether Harmony executed the original query.</param>
        /// <param name="__state">Scope captured by the prefix for this specific lookup.</param>
        /// <remarks>Off mode can register qualified official results for a later refresh. A non-Taiwan or unreliable starting observation cannot confer provenance and does not trigger global patch enumeration.</remarks>
        private static void QueryPostfix(string? __7, ref string? __1, bool __result, bool __runOriginal, TranslationQueryFrame? __state)
        {
            var runtime = current;
            if (runtime == null || runtime.disposed || !runtime.health.Healthy || __state?.Before == null || !__state.MainThread) return;
            long start = Stopwatch.GetTimestamp();
            try
            {
                // Both a known other locale and an incomplete or unstable observation lack
                // Taiwan provenance. Preserve the native result without inspecting global patch state.
                if (!__state.Before.IsTaiwan) { ++runtime.misses; return; }
                string? result = TranslationPolicy.Replace(runtime.snapshot!, __state, runtime.Language(), __7, __result && __runOriginal, __1,
                    runtime.OwnersSafe(true, "QueryPublication"), (bool)runtime.rtl.GetValue(null), runtime.Resolve, out string status);
                if (status == "Applied")
                {
                    // Off observes eligible provenance without changing the official result.
                    // Cached results subsequently assigned by a pooled UI retain that identity.
                    if (__1 != null && result != null)
                    {
                        string original = __1;
                        __1 = runtime.playerEnabled ? result : original;
                        if (runtime.display != null)
                            try { __1 = runtime.display.Register(__state.Key!, original, result, runtime.playerEnabled); }
                            catch (Exception error) { runtime.display.RecordFailure(error, "Register"); }
                    }
                    if (runtime.playerEnabled && ++runtime.hits == 1) { runtime.Report("FirstApplied", "key=" + __state.Key + " evidence=RuntimeQuery visual=NOT_EXECUTED"); }
                }
                else { ++runtime.misses; if (status == "SourceIsolated" || status == "GroupIsolated" || status == "KeyUnsupported") { runtime.queryIsolationObserved = true; runtime.notification.Fail(status); } runtime.Report(status, "key=" + __state.Key); }
            }
            catch (Exception ex) { runtime.Failure(ex, "QueryPostfix"); }
            finally { ++runtime.queries; runtime.queryTicks += Stopwatch.GetTimestamp() - start; }
        }
        /// <summary>Restore the exact query frame and preserve the host's original exception.</summary>
        /// <param name="__exception">The original host query exception, or null.</param>
        /// <param name="__state">The matching scope established by the prefix.</param>
        /// <returns>The original exception, independently of any secondary scope-restoration failure.</returns>
        private static Exception? QueryFinalizer(Exception? __exception, TranslationQueryFrame? __state)
        {
            if (__exception != null) DebugSafeException.ReportLocal(__exception, "Translation.OriginalQuery");
            try { TranslationQueryGuard.Exit(__state); }
            catch (Exception ex) { current?.Failure(ex, "ScopeRestore"); }
            return __exception;
        }
        /// <summary>Refresh display leases on effective-state changes and poll the independent notice.</summary>
        internal void Tick()
        {
            if (disposed) return;
            try { notice?.Update(notification); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Translation.NoticeUpdate"); }
            try
            {
                if (display != null)
                {
                    if (UnityEngine.Time.unscaledTime >= nextDisplayOwnership) { nextDisplayOwnership = UnityEngine.Time.unscaledTime + 1; display.CheckOwnership(); }
                    bool active = health.Healthy && playerEnabled && IsTaiwan;
                    long observed = Interlocked.Read(ref epoch);
                    if (observed != displayEpoch || active != displayActive) { displayEpoch = observed; displayActive = active; display.Refresh(); }
                    if (display.Incomplete) { notification.Fail("DisplayRefreshIncomplete"); Report("DisplayRefreshIncomplete"); }
                }
            }
            catch (Exception ex) { if (display != null) display.RecordFailure(ex, "Tick"); else DebugSafeException.ReportLocal(ex, "Translation.DisplayTick"); notification.Fail("DisplayRefreshIncomplete"); Report("DisplayRefreshIncomplete"); }
        }
        /// <summary>Allow the outer host to poll pending faults when the normal update path is unavailable.</summary>
        internal void PollNotice() { if (disposed) return; try { notice?.Update(notification); } catch (Exception ex) { DebugSafeException.ReportLocal(ex, "Translation.NoticePoll"); } }
        /// <summary>Release the notice and emit final query counts and measured callback ticks.</summary>
        internal void Quit() { notice?.Dispose(); Report("ExitTotals", "queries=" + queries + " hits=" + hits + " misses=" + misses + " queryTicks=" + queryTicks + " frequency=" + Stopwatch.Frequency + " projectionRejectedCalls=" + (display?.ProjectionRejectedCalls ?? 0)); }
        /// <summary>Attempt cleanup per callback and retain each independent rollback failure.</summary>
        private void RemoveOwnCallbacks()
        {
            if (harmony == null) return;
            foreach (var plan in plans) try { RemovePlan(plan); } catch (Exception ex) { DebugSafeException.ReportLocal(ex, "Translation.Rollback"); Report("RollbackFailed"); }
            installed = false;
        }
        /// <summary>Unpatch only a callback with the expected owner, priority and exact method identity.</summary>
        /// <param name="plan">Exact method and callbacks originally installed by this runtime.</param>
        /// <exception cref="InvalidOperationException">Callback ownership changed or the expected callback remains after removal.</exception>
        private void RemovePlan(FontPatchExpectation plan)
        {
            foreach (FontPatchKind kind in new[] { FontPatchKind.Prefix, FontPatchKind.Postfix, FontPatchKind.Finalizer })
            {
                var callback = plan.Callback(kind); if (callback == null) continue;
                var patches = Harmony.GetPatchInfo(plan.Method);
                if (!FontPatchOwnership.Values(patches, kind).Any(p => p.owner == Owner && p.PatchMethod == callback)) continue;
                if (!FontPatchOwnership.MayRemoveCallback(patches, kind, Owner, callback, Priority.Normal)) throw new InvalidOperationException("TranslationCleanupOwnershipChanged");
                harmony!.Unpatch(plan.Method, callback);
                if (FontPatchOwnership.Values(Harmony.GetPatchInfo(plan.Method), kind).Any(p => p.owner == Owner && p.PatchMethod == callback)) throw new InvalidOperationException("TranslationUnpatchReadback");
            }
        }
        /// <summary>Reinstall the verified callbacks against the retained startup snapshot after suspension.</summary>
        /// <remarks>The retained snapshot is used unchanged. Ownership and callback readback are re-established before reopening dependent display hooks.</remarks>
        internal void Resume()
        {
            if (!disposed) return;
            Interlocked.Increment(ref epoch); disposed = false;
            notice = null; EnsureNotice();
            try
            {
                if (current != null && !ReferenceEquals(current, this)) throw new InvalidOperationException("TranslationDuplicateResume");
                current = this;
                // Resume the original immutable snapshot and its previously verified callbacks.
                if (!health.Healthy || snapshot == null || snapshot.Entries.Count == 0) return;
                if (!OwnersSafe(false, "Resume")) throw new InvalidOperationException("TranslationResumeForeignOverlap");
                int applied = 0;
                bool success = I2FontPatchTransaction.Install(plans, () => OwnersSafe(applied == plans.Count, "ResumeInstallation"), plan =>
                {
                    HarmonyMethod? Patch(FontPatchKind kind) => plan.Callback(kind) == null ? null : new HarmonyMethod(plan.Callback(kind)) { priority = Priority.Normal };
                    harmony!.Patch(plan.Method, prefix: Patch(FontPatchKind.Prefix), postfix: Patch(FontPatchKind.Postfix), finalizer: Patch(FontPatchKind.Finalizer)); ++applied;
                }, RemovePlan, plan => new[] { FontPatchKind.Prefix, FontPatchKind.Postfix, FontPatchKind.Finalizer }
                    .Any(kind => FontPatchOwnership.Values(Harmony.GetPatchInfo(plan.Method), kind).Any(p => p.owner == Owner && p.PatchMethod == plan.Callback(kind))), out bool rollback);
                if (!success) throw new InvalidOperationException("TranslationResumeInstallationFailed rollback=" + rollback);
                installed = true;
                if (!OwnersSafe(true, "ResumeReadback")) throw new InvalidOperationException("TranslationResumeHookReadback");
                try { display?.Resume(); }
                catch (Exception error) { DebugSafeException.ReportLocal(error, "Translation.DisplayResume"); notification.Fail("DisplayRefreshIncomplete"); Report("DisplayRefreshIncomplete", "queries=Preserved"); }
                Report("HooksResumed", "selection=OriginalStartupSnapshot visual=VISUAL_UNVERIFIED");
            }
            catch (Exception error) { Failure(error, "Resume"); RemoveOwnCallbacks(); }
        }
        /// <summary>Restore display leases before removing owned callbacks and releasing the singleton.</summary>
        /// <remarks>Existing display leases are reconciled before owned callbacks are removed. The suspended instance retains its startup snapshot for explicit resume.</remarks>
        public void Dispose()
        {
            if (disposed) return; Interlocked.Increment(ref epoch); disposed = true;
            try { display?.Dispose(); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Translation.DisplayCleanup"); }
            notice?.Dispose(); if (installed) RemoveOwnCallbacks(); if (ReferenceEquals(current, this)) current = null;
        }
    }
}
