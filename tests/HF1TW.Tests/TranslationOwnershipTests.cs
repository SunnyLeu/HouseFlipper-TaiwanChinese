using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using HF1TW.Core;
using Mono.Cecil;
using Newtonsoft.Json;

/// <summary>Drive the shipped query callbacks and display refresh with in-memory host state and real Harmony patch records.</summary>
internal static class TranslationOwnershipTests
{
    /// <summary>Supported access to private implementation methods in the compiled test subject.</summary>
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    /// <summary>Locates static runtime callbacks and controlled host methods in this test.</summary>
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    /// <summary>Host language name read by the real prefix and postfix.</summary>
    private static string? name;
    /// <summary>Host language code read by the real prefix and postfix.</summary>
    private static string? code;
    /// <summary>Actual ordered term sources visited by the shipped resolution code.</summary>
    private static TranslationTests.Source[] sources = [];
    /// <summary>Left-to-right test host, permitting ordinary translation queries.</summary>
    private static readonly bool rtl = false;
    /// <summary>Provide a live language-name getter, without entering the game engine.</summary>
    /// <returns>The current synthetic name, including null for an unknown observation.</returns>
    private static string? ReadName() => name;
    /// <summary>Provide a live language-code getter independently of the name.</summary>
    /// <returns>The current synthetic locale from the same fixture.</returns>
    private static string? ReadCode() => code;
    /// <summary>Independent method identified as the protected query in the synthetic host.</summary>
    private static void Query() { }
    /// <summary>Method identity outside the protected plan, also usable as a synthetic foreign callback.</summary>
    private static void Unrelated() { }
    /// <summary>Represent a live text surface with observable value identity and setter effects.</summary>
    private sealed class Label
    {
        /// <summary>Current value retained after the host setter and its synchronous callback both complete.</summary>
        private string text = "";
        /// <summary>Optional native-boundary behavior invoked inside the setter, before the new value is committed.</summary>
        internal Action<string>? Writing;
        /// <summary>Run the controlled setter callback on the actual production registry write path.</summary>
        internal string Text
        {
            get => text;
            set { Writing?.Invoke(value); text = value; }
        }
    }

    /// <summary>Check a recorded behavior at the point where the probe can name the failed expectation.</summary>
    /// <param name="value">Whether the actual callback outcome met this case's expectation.</param>
    /// <param name="message">Identifies the violated behavior in the independent assertion report.</param>
    /// <exception cref="InvalidOperationException">The ownership, refresh or callback invariant failed.</exception>
    private static void Expect(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("Translation ownership regression: " + message);
    }

    /// <summary>Check the same compiled callbacks for off-mode provenance, later conflicts and current-language scan costs.</summary>
    /// <param name="product">Tested plugin assembly containing the actual query and display callbacks.</param>
    /// <param name="evidenceDirectory">Existing isolated directory for the original ownership events.</param>
    /// <returns>Observed scan counts and diagnostic records for inclusion in the same-batch isolation report.</returns>
    /// <remarks>The fixture substitutes host observations and text surfaces. No Harmony patch is installed and no Unity process is started.</remarks>
    internal static object Run(Assembly product, string evidenceDirectory)
    {
        var type = product.GetType("HF1TW.Plugin.TranslationRuntime", true)!;
        var displayType = product.GetType("HF1TW.Plugin.TranslationDisplayRuntime", true)!;
        TranslationDisplayTests.VerifySetterSubject(product);
        var logs = new List<string>();
        using var output = new StreamWriter(new FileStream(Path.Combine(evidenceDirectory, "translation-ownership.original.log"),
            FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
        // Receive each committed product event before it becomes a JSON summary.
        void Record(string line) { output.WriteLine(line); logs.Add(line); }
        var patchMap = new Dictionary<MethodBase, Patches>();
        int reads = 0, enumerations = 0;
        MethodBase? unreadable = null;
        var readFailure = new IOException("SYNTHETIC ownership snapshot unavailable");
        Patches? Read(MethodBase method)
        {
            ++reads;
            if (Equals(method, unreadable)) throw readFailure;
            return patchMap.GetValueOrDefault(method);
        }
        IEnumerable<MethodBase> Enumerate() { ++enumerations; return patchMap.Keys; }
        var runtime = Activator.CreateInstance(type, Instance, null, new object[] {
            (Action<string>)Record, (Func<MethodBase,Patches?,bool>)((_, _) => false),
            (Func<Process,DateTime>)(process => process.StartTime), (Func<MethodBase,Patches?>)Read,
            (Func<IEnumerable<MethodBase>>)Enumerate }, null)!;
        var methods = (Dictionary<string, MethodInfo>)type.GetField("methods", Instance)!.GetValue(runtime)!;
        MethodInfo Host(string method) => typeof(TranslationOwnershipTests).GetMethod(method, Static)!;
        var query = Host(nameof(Query));
        var unrelated = Host(nameof(Unrelated));
        var prefix = type.GetMethod("QueryPrefix", Static)!;
        var postfix = type.GetMethod("QueryPostfix", Static)!;
        var finalizer = type.GetMethod("QueryFinalizer", Static)!;
        var sourcePostfix = type.GetMethod("SourcePostfix", Static)!;
        methods.Add("query", query);
        methods.Add("languageName", Host(nameof(ReadName)));
        methods.Add("languageCode", Host(nameof(ReadCode)));
        type.GetField("sources", Instance)!.SetValue(runtime, typeof(TranslationOwnershipTests).GetField(nameof(sources), Static));
        type.GetField("rtl", Instance)!.SetValue(runtime, typeof(TranslationOwnershipTests).GetField(nameof(rtl), Static));
        Expect(!rtl, "expected a left-to-right host");
        var planType = product.GetType("HF1TW.Plugin.FontPatchExpectation", true)!;
        var plan = Activator.CreateInstance(planType, Instance, null, new object?[] { query, prefix, postfix, null, finalizer }, null);
        ((System.Collections.IList)type.GetField("plans", Instance)!.GetValue(runtime)!).Add(plan);
        const string key = "Synthetic/A", official = "SYNTHETIC original {0}", translated = "SYNTHETIC replacement {0}";
        const string owner = ModuleIdentity.Id + ".translation", foreign = "synthetic.foreign";
        Patch Own(MethodInfo method) => new(method, 0, owner, Priority.Normal, [], [], false);
        Patch Foreign(MethodInfo method, string id) => new(method, 0, id, Priority.Low, ["synthetic.before"], ["synthetic.after"], false);
        Patches QueryPatches(params Patch[] additional) => new([Own(prefix)], new[] { Own(postfix) }.Concat(additional).ToArray(), [], [Own(finalizer)], []);
        patchMap[query] = QueryPatches();
        patchMap[unrelated] = new Patches([Foreign(unrelated, foreign)], [], [], [], []);
        var snapshot = TranslationSnapshot.Parse(Encoding.UTF8.GetBytes(TranslationTests.Pack(key).ToString(Formatting.None)));
        type.GetField("snapshot", Instance)!.SetValue(runtime, snapshot);

        // Replace only the Unity scene/getter/setter boundary. The shipped runtime still
        // registers real query provenance and drives its own setter, refresh and ownership policy.
        var display = RuntimeHelpers.GetUninitializedObject(displayType);
        Exception? nextLivenessFailure = null;
        bool Alive(object target)
        {
            var failure = nextLivenessFailure;
            nextLivenessFailure = null;
            if (failure != null) throw failure;
            return target is Label;
        }
        var registry = new TranslationDisplayRegistry(Alive, value => ((Label)value).Text,
            (value, text) => ((Label)value).Text = text);
        displayType.GetField("registry", Instance)!.SetValue(display, registry);
        bool Enabled() => (bool)type.GetField("playerEnabled", Instance)!.GetValue(runtime)! &&
            (bool)type.GetProperty("IsTaiwan", Instance)!.GetValue(runtime)!;
        displayType.GetField("enabled", Instance)!.SetValue(display, (Func<bool>)Enabled);
        displayType.GetField("queryOwnersSafe", Instance)!.SetValue(display,
            type.GetMethod("DisplayOwnershipSafe", Instance)!.CreateDelegate<Func<bool>>(runtime));
        displayType.GetField("eligible", Instance)!.SetValue(display,
            type.GetMethod("DisplayEligible", Instance)!.CreateDelegate<Func<string, string, string, bool>>(runtime));
        displayType.GetField("epoch", Instance)!.SetValue(display, (Func<long>)(() => (long)type.GetField("epoch", Instance)!.GetValue(runtime)!));
        type.GetField("display", Instance)!.SetValue(runtime, display);
        // Check that the normal constructor receives the observed runtime delegates.
        using (var image = AssemblyDefinition.ReadAssembly(product.Location))
        {
            var open = image.MainModule.GetType(type.FullName).Methods.Single(m => m.Name == "OpenDisplay");
            var delegates = open.Body.Instructions.Where(i => i.OpCode == Mono.Cecil.Cil.OpCodes.Ldftn)
                .Select(i => ((MethodReference)i.Operand).Name).ToArray();
            Expect(delegates.Contains("DisplayOwnershipSafe") && delegates.Contains("DisplayEligible"), "production display delegates");
        }

        var single = type.GetField("current", Static)!;
        object? prior = single.GetValue(null);
        string RunQuery()
        {
            object?[] enter = { key, null };
            prefix.Invoke(null, enter);
            try
            {
                sourcePostfix.Invoke(null, new object?[] { sources[0], key, official, null, null, false, false, true, true });
                object?[] args = { null, official, true, true, enter[1] };
                postfix.Invoke(null, args);
                return (string)args[1]!;
            }
            finally
            {
                Expect(finalizer.Invoke(null, new object?[] { null, enter[1] }) == null && TranslationQueryGuard.Current == null, "query scope restoration");
            }
        }
        void SetEnabled(bool value) => type.GetMethod("SetPlayerEnabled", Instance)!.Invoke(runtime, new object[] { value });
        void Refresh() => displayType.GetMethod("Refresh", Instance)!.Invoke(display, null);
        var scanCounts = new Dictionary<string, int>();
        try
        {
            single.SetValue(null, runtime);
            sources = [new TranslationTests.Source(key)];
            name = "English"; code = "en";
            Expect(RunQuery() == official && reads == 0 && enumerations == 0, "known other language scanned hooks");
            scanCounts["otherLanguage"] = enumerations;
            object?[] state = { key, null };
            prefix.Invoke(null, state);
            var originalException = new IOException("SYNTHETIC host query failure");
            Expect(ReferenceEquals(originalException, finalizer.Invoke(null, new object?[] { originalException, state[1] })) &&
                TranslationQueryGuard.Current == null, "original exception or query depth changed on foreign-language path");
            name = null; code = null;
            Expect(RunQuery() == official && reads == 0 && enumerations == 0, "unknown language authorized publication");

            name = LanguageSnapshot.TaiwanName; code = LanguageSnapshot.TaiwanCode;
            string registered = RunQuery();
            Expect(ReferenceEquals(registered, official) && enumerations == 1, "eligible off-mode provenance");
            scanCounts["eligibleOffQuery"] = enumerations;
            var labels = new[] { new Label { Text = registered }, new Label { Text = registered } };
            foreach (var label in labels) registry.Observe(label, registered);

            // An overlap arriving after a qualified Off query must prevent cached
            // text publication, and only one protected-method check serves this batch.
            patchMap[query] = QueryPatches(Foreign(unrelated, foreign));
            int previousReads = reads;
            SetEnabled(true);
            Expect(labels.All(l => l.Text == official) && reads == previousReads + methods.Count, "conflicted cached refresh or duplicate scan");
            Expect(RunQuery() == official && RunQuery() == official, "new query accepted foreign overlap");
            var reported = logs.Where(line => line.Contains("status=OwnershipConflict") && line.Contains("operation=QueryPublication")).ToArray();
            Expect(reported.Length == 1 && reported[0].Contains("kind=Postfix") && reported[0].Contains("owner=" + foreign) &&
                reported[0].Contains(nameof(Unrelated)) && reported[0].Contains(nameof(Query)) &&
                reported[0].Contains("priority=" + Priority.Low) && reported[0].Contains("before=[synthetic.before]") &&
                reported[0].Contains("after=[synthetic.after]"), "conflict identity, ordering or deduplication");

            // Verify the recurrence before introducing any other conflict identity.
            patchMap[query] = QueryPatches();
            Expect(RunQuery() == translated, "restored query ownership did not restore normal publication");
            patchMap[query] = QueryPatches(Foreign(unrelated, foreign));
            Expect(RunQuery() == official && RunQuery() == official, "reintroduced identical conflict qualified");
            int secondEpisodeRecords = logs.Count(line => line == reported[0]);
            Expect(secondEpisodeRecords == 2, "first observation of the second episode was suppressed or duplicated");

            patchMap[query] = QueryPatches(Foreign(Host(nameof(ReadCode)), foreign));
            Expect(RunQuery() == official && logs.Any(l => l.Contains("owner=" + foreign) && l.Contains(nameof(ReadCode))), "changed callback obscured");
            patchMap[query] = QueryPatches(Foreign(unrelated, foreign), Foreign(Host(nameof(ReadCode)), "synthetic.second"));
            Expect(RunQuery() == official && logs.Any(l => l.Contains("owner=synthetic.second") && l.Contains(nameof(ReadCode))), "second callback obscured");
            patchMap[Host(nameof(ReadName))] = new Patches([Foreign(unrelated, foreign)], [], [], [], []);
            Expect(RunQuery() == official && logs.Any(l => l.Contains("kind=Prefix") && l.Contains(nameof(ReadName)) &&
                l.Contains("owner=" + foreign)), "second protected method obscured");

            int offReads = reads;
            SetEnabled(false);
            Expect(reads == offReads, "turning off scanned owner state");
            patchMap.Remove(Host(nameof(ReadName)));
            patchMap[query] = QueryPatches();
            int before = enumerations;
            SetEnabled(true);
            Expect(labels.All(l => l.Text == translated) && enumerations == before + 1,
                "unrelated hook blocked reapplication or refresh checked globally per target");
            scanCounts["unrelatedHookRefreshTwoTargets"] = enumerations - before;
            before = enumerations;
            Expect(RunQuery() == translated && enumerations == before + 1, "eligible Taiwan query skipped ownership");
            scanCounts["eligibleOnQuery"] = enumerations - before;
            patchMap[query] = QueryPatches(Foreign(unrelated, foreign));
            offReads = reads;
            SetEnabled(false);
            Expect(labels.All(l => l.Text == official) && reads == offReads, "ownership blocked restoration");

            // A safe query confirmed clearance. Re-adding exactly the same patch
            // is a new refusal, while the following identical query remains quiet.
            int previousEpisodes = logs.Count(line => line == reported[0]);
            Expect(RunQuery() == official && RunQuery() == official, "recurring conflict allowed a result");
            int repeatedEpisodes = logs.Count(line => line == reported[0]);
            Expect(repeatedEpisodes == previousEpisodes + 1, "a recovered conflict was silenced or repeatedly logged");
            // Removing just this callback ends its own episode even when another protected conflict persists.
            var other = Foreign(Host(nameof(ReadCode)), "overlapping.second");
            patchMap[query] = QueryPatches(Foreign(unrelated, foreign), other);
            Expect(RunQuery() == official, "coexisting conflicts qualified");
            string continuing = logs.Single(line => line.Contains("operation=QueryPublication") && line.Contains("owner=overlapping.second"));
            patchMap[query] = QueryPatches(other);
            Expect(RunQuery() == official, "remaining conflict qualified");
            patchMap[query] = QueryPatches(Foreign(unrelated, foreign), other);
            Expect(RunQuery() == official && logs.Count(line => line == continuing) == 1 &&
                logs.Count(line => line == reported[0]) == repeatedEpisodes + 1, "partial clearance lost the independent episode");

            // A later method's failed read cannot undo a clearance already observed on
            // the query method. Equally it cannot assert clearance on the unreadable slot.
            var languageReader = Host(nameof(ReadName));
            patchMap[Host(nameof(ReadName))] = new Patches([other], [], [], [], []);
            Expect(RunQuery() == official, "combined protected conflicts qualified");
            int beforePartial = logs.Count(line => line == reported[0]);
            string readerEvent = logs.Last(line => line.Contains("operation=QueryPublication") &&
                line.Contains("kind=Prefix") && line.Contains("owner=overlapping.second"));
            int readerReports = logs.Count(line => line == readerEvent);
            patchMap[query] = QueryPatches();
            unreadable = languageReader;
            var originalSink = DebugSafeException.LocalSink;
            try
            {
                DebugSafeException.LocalSink = record => Record((string)record);
                Expect(RunQuery() == official && logs.Any(line => line.Contains("Translation.OwnershipObservation") &&
                    line.Contains(readFailure.Message) && line.Contains(nameof(ReadName))), "read failure lost its original cause or method");
            }
            finally { unreadable = null; DebugSafeException.LocalSink = originalSink; }
            patchMap[query] = QueryPatches(Foreign(unrelated, foreign));
            Expect(RunQuery() == official && logs.Count(line => line == reported[0]) == beforePartial + 1 &&
                logs.Count(line => line == readerEvent) == readerReports, "incomplete observation crossed method boundaries");
            patchMap.Remove(languageReader);

            // An early protected refusal must not invent a clearance in the
            // skipped global scope, even when the protected set changes several times.
            patchMap[query] = QueryPatches();
            patchMap[unrelated] = new Patches([Own(prefix)], [], [], [], []);
            Expect(RunQuery() == official, "unplanned use of the translation owner was accepted");
            var outside = logs.Single(line => line.Contains("no translation-owned callback on an unplanned method"));
            int preBlocked = enumerations;
            patchMap[query] = QueryPatches(Foreign(unrelated, foreign));
            Expect(RunQuery() == official && enumerations == preBlocked, "protected refusal unnecessarily enumerated global hooks");
            patchMap[query] = QueryPatches();
            Expect(RunQuery() == official && logs.Count(line => line == outside) == 1, "skipped observation cleared unplanned evidence");
            patchMap[unrelated] = new Patches([Foreign(unrelated, foreign)], [], [], [], []);

            // The first actual setter installs a synthetic conflicting observation
            // and drives the compiled native-query callbacks before returning. The
            // registry is still in the same synchronous bulk reconciliation.
            int writes = 0;
            Label? first = null;
            string? nestedResult = null;
            foreach (var label in labels)
            {
                label.Writing = value =>
                {
                    if (value != translated) return;
                    ++writes;
                    if (writes != 1) return;
                    first = label;
                    patchMap[query] = QueryPatches(Foreign(unrelated, foreign));
                    nestedResult = RunQuery();
                    Refresh(); // The nested request must not establish a new batch.
                };
            }
            before = enumerations;
            SetEnabled(true);
            Expect(first != null && writes == 1 && nestedResult == official && first.Text == translated &&
                labels.Single(label => !ReferenceEquals(label, first)).Text == official, "stale batch ownership published to a later target");
            Expect(enumerations == before + 1, "mid-batch refusal forced a per-target global scan");
            scanCounts["setterConflictRefreshTwoTargets"] = enumerations - before;
            foreach (var label in labels) label.Writing = null;
            offReads = reads;
            SetEnabled(false);
            Expect(labels.All(label => label.Text == official) && reads == offReads, "mid-batch conflict blocked restoration");

            // Even a batch that unwinds by exception must relinquish its cached
            // evidence, so an independent refresh observes the current host again.
            patchMap[query] = QueryPatches();
            var nativeFailure = new IOException("SYNTHETIC target liveness failed during refresh");
            foreach (var label in labels) label.Writing = _ => nextLivenessFailure = nativeFailure;
            bool originalPreserved = false;
            try { SetEnabled(true); }
            catch (TargetInvocationException error) when (ReferenceEquals(error.InnerException, nativeFailure)) { originalPreserved = true; }
            finally { foreach (var label in labels) label.Writing = null; nextLivenessFailure = null; }
            Expect(originalPreserved, "native exception changed while leaving a refresh");
            before = enumerations;
            Refresh();
            Expect(enumerations == before + 1 && labels.All(label => label.Text == translated), "independent refresh failed to recover after exception");
            scanCounts["refreshAfterException"] = enumerations - before;

            Expect(logs.Count(line => line.Contains("status=OfficialFallback") && line.Contains("key=" + key)) == 1,
                "ending ownership episodes cleared unrelated status deduplication");
            return new
            {
                boundary = "Compiled plugin callbacks; synthetic host state and patch records; no hooks installed",
                scanCounts,
                episodes = new
                {
                    firstEpisodeRecords = reported.Length,
                    afterClearanceAndRecurrence = secondEpisodeRecords,
                    beforeLaterRepeat = previousEpisodes,
                    afterLaterRepeat = repeatedEpisodes,
                    continuingConflictRecords = logs.Count(line => line == continuing),
                    skippedGlobalRecords = logs.Count(line => line == outside)
                },
                setterCallback = new { translatedWritesInConflictedBatch = writes, nestedResult, originalPreserved },
                diagnostics = logs.ToArray()
            };
        }
        finally
        {
            single.SetValue(null, prior);
            sources = []; name = null; code = null;
        }
    }
}
