using HF1TW.Core;
using HF1TW.Compatibility;
using Mono.Cecil;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections;
using System.Diagnostics;
using System.Text;
using System.Reflection;
using HarmonyLib;
using HF1TW.Plugin;

/// <summary>Verifies snapshot parsing, source provenance, query isolation and exact method contracts using controlled inputs.</summary>
static class TranslationTests
{
    /// <summary>Method identity used for synthetic patch ownership and removal checks.</summary>
    static void SyntheticCallback() { }
    /// <summary>Assert a property of the supplied synthetic translation observation.</summary>
    /// <param name="value">Whether the product returned the expected value or decision.</param>
    static void Check(bool value) { if (!value) throw new Exception("SYNTHETIC translation assertion"); }
    /// <summary>Require the supplied parse operation to fail with the expected syntax or encoding error family.</summary>
    /// <param name="action">Operation expected to fail during text decoding or structural validation.</param>
    static void Reject(Action action) { try { action(); } catch (Exception e) when (e is FormatException || e is DecoderFallbackException || e is EncoderFallbackException) { return; } throw new Exception("Expected translation rejection"); }
    /// <summary>Serialize a structural fixture to strict UTF-8 for the production reader.</summary>
    /// <param name="value">JSON tree to encode for the strict reader.</param>
    /// <returns>Compact UTF-8 bytes without a byte-order mark.</returns>
    static byte[] Bytes(JObject value) => Encoding.UTF8.GetBytes(value.ToString(Formatting.None));
    /// <summary>Build a synthetic structural fixture with actual product field names and no private inputs.</summary>
    /// <param name="keys">Exact synthetic keys to include, initially without atomic groups.</param>
    /// <returns>A complete editable schema-2 fixture with matching original Taiwan digests.</returns>
    /// <remarks>The supplied keys are emitted without deduplication so negative cases can exercise duplicate-key rejection in the real reader.</remarks>
    internal static JObject Pack(params string[] keys)
    {
        return new JObject
        {
            ["schemaVersion"] = 2,
            ["kind"] = "translation",
            ["locale"] = "zh-TW",
            ["entries"] = new JArray(keys.Select(key => new JObject
            {
                ["key"] = key,
                ["expectedOriginalZhTwSha256"] = TranslationJson.HashText("SYNTHETIC original {0}"),
                ["text"] = "SYNTHETIC replacement {0}"
            })),
            ["atomicGroups"] = new JArray()
        };
    }
    /// <summary>Exercise the production UTF-8 snapshot reader.</summary>
    /// <param name="obj">Synthetic snapshot tree to pass through actual byte serialization and parsing.</param>
    /// <returns>The verified production snapshot.</returns>
    /// <exception cref="System.FormatException">The supplied JSON violates the translation snapshot contract.</exception>
    static TranslationSnapshot Parse(JObject obj) => TranslationSnapshot.Parse(Bytes(obj));

    /// <summary>Supply the identities of the target and representative other source languages.</summary>
    /// <returns>The Taiwan locale followed by distinct non-target test locale identifiers.</returns>
    static IEnumerable<string> Locales() => Enumerable.Range(0, 24).Select(i => i == 0 ? "zh-TW" : "synthetic-" + i);
    /// <summary>Synthetic metadata row whose fields match those read from the host language source.</summary>
    public class Lang
    {
        /// <summary>Exact language name and code supplied to the runtime observer.</summary>
        public string Name = "", Code = "";
    }
    /// <summary>Synthetic term bearing the same fields inspected by the source reader.</summary>
    public class TermRow
    {
        /// <summary>Exact I2 dictionary key, compared ordinally with the lookup argument.</summary>
        public string Term = "";
        /// <summary>Term usage discriminator; changing it exercises non-text isolation.</summary>
        public int TermType = 0;
        /// <summary>Unformatted translations indexed by the accompanying language metadata.</summary>
        public string[] Languages = Array.Empty<string>();
    }
    /// <summary>Synthetic host language source with independently mutable term and locale storage.</summary>
    public class Source
    {
        /// <summary>Ordered language-column descriptors for this observation.</summary>
        public List<Lang> mLanguages = Locales().Select(k => new Lang { Name = k == "zh-TW" ? LanguageSnapshot.TaiwanName : "SYNTHETIC_LANGUAGE_" + k, Code = k }).ToList();
        /// <summary>Exact-key term table that can be replaced or changed between callbacks.</summary>
        public Dictionary<string, TermRow> mDictionary = new(StringComparer.Ordinal);
        /// <summary>Bind each requested key to an independent array of raw source values.</summary>
        /// <param name="keys">Term keys whose source values initially match the synthetic snapshot.</param>
        public Source(params string[] keys) { foreach (string key in keys) mDictionary[key] = new TermRow { Term = key, Languages = Enumerable.Repeat("SYNTHETIC original {0}", 24).ToArray() }; }
    }
    /// <summary>Drive the compiled translation loader and callbacks after an optional process or statistics failure.</summary>
    /// <param name="product">Actual Release plugin whose methods qualify the synthetic source and payload.</param>
    /// <param name="evidenceDirectory">Same-batch output directory for original conflict events.</param>
    /// <returns>Separate observations for process identity, source isolation and publication ownership.</returns>
    /// <remarks>A missing process timestamp affects diagnostic identity only. A bad payload retains its own read error; it must not be reported as successful snapshot selection.</remarks>
    internal static object VerifyOptionalProcessMetadata(Assembly product, string evidenceDirectory)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = product.GetType("HF1TW.Plugin.TranslationRuntime", true)!;
        var logs = new List<string>();
        var runtime = Activator.CreateInstance(type, members, null, new object[]{(Action<string>)logs.Add,
            (Func<MethodBase,Patches?,bool>)((_,_)=>true),(Func<Process,DateTime>)(_=>throw new IOException("SYNTHETIC process start unavailable")),
            (Func<MethodBase,Patches?>)Harmony.GetPatchInfo,(Func<IEnumerable<MethodBase>>)Harmony.GetAllPatchedMethods}, null)!;
        var pack = Pack("Synthetic/A");
        var load = type.GetMethod("LoadPack", members)!;
        TranslationSnapshot Load(byte[] payload) => (TranslationSnapshot)load.Invoke(runtime, new object[] {
            (Func<byte[]>)(() => payload), "SYNTHETIC/snapshot.json" })!;
        var selected = Load(Bytes(pack));
        try { Load(new byte[] { 0xff }); throw new InvalidOperationException("Invalid snapshot was accepted."); }
        catch (TargetInvocationException error) when (error.InnerException is DecoderFallbackException original)
        { Check(Equals(original.Data["SnapshotPath"], "SYNTHETIC/snapshot.json")); }

        // Exercise the installed runtime's actual statistics boundary with a throwing observer.
        var statistics = type.GetMethod("ObserveEligibility", members)!;
        statistics.Invoke(runtime, new object[] { (Action)(() => throw new IOException("SYNTHETIC unavailable statistics")) });
        var health = (RuntimeHealth)type.GetField("health", members)!.GetValue(runtime)!;
        Check(health.Healthy && logs.Any(line => line.Contains("EligibilityStatisticsUnavailable")));

        var source = new Source("Synthetic/A");
        TranslationSource? Resolve(string key) => TranslationSources.Resolve(new[] { source }, selected.Entries[key]);
        var language = new LanguageSnapshot(LanguageSnapshot.TaiwanName, LanguageSnapshot.TaiwanCode, 1);
        // Run the source callback first against a damaged host object, then against a healthy source.
        var singleton = type.GetField("current", BindingFlags.Static | BindingFlags.NonPublic)!;
        var previous = singleton.GetValue(null);
        var callback = type.GetMethod("SourcePostfix", BindingFlags.Static | BindingFlags.NonPublic)!;
        type.GetField("snapshot", members)!.SetValue(runtime, selected);
        try
        {
            singleton.SetValue(null, runtime);
            foreach (object target in new object[] { new object(), source })
            {
                var frame = TranslationQueryGuard.Enter(true, "Synthetic/A");
                try
                {
                    frame.Before = language;
                    callback.Invoke(null, new object?[] { target, "Synthetic/A", "SYNTHETIC original {0}", null, null, false, false, true, true });
                    string? value = TranslationPolicy.Replace(selected, frame, language, null, true, "SYNTHETIC original {0}", true, false, Resolve, out _);
                    Check(value == (target == source ? "SYNTHETIC replacement {0}" : "SYNTHETIC original {0}"));
                    Check(health.Healthy);
                }
                finally { TranslationQueryGuard.Exit(frame); }
            }
        }
        finally { singleton.SetValue(null, previous); }
        Check(logs.Any(s => s.Contains("processId=unknown processStartUtc=unknown")));
        return new { process = "unknown", optionalStatistics = "local fault", sourceFault = "local fault", healthyQuery = "applied", publication = TranslationOwnershipTests.Run(product, evidenceDirectory) };
    }

    /// <summary>Check exact Taiwan selection in a table whose two unrelated codes coincide.</summary>
    internal static void CheckLanguageColumns()
    {
        const string key = "Synthetic/A", sibling = "Synthetic/B";
        var pack = Pack(key, sibling);
        pack["atomicGroups"] = new JArray(new JObject { ["groupId"] = "pair", ["keys"] = new JArray(key, sibling) });
        var snapshot = Parse(pack);
        var source = new Source(key, sibling);
        foreach (var row in source.mDictionary.Values)
            for (int i = 1; i < 24; ++i) row.Languages[i] = row.Term + " native " + i;
        source.mLanguages[2].Code = source.mLanguages[1].Code;
        var originalRows = source.mDictionary.Values.Select(t => (string[])t.Languages.Clone()).ToArray();
        TranslationSource? Find(string k) => TranslationSources.Read(source, snapshot.Entries[k]);
        var taiwan = new LanguageSnapshot(LanguageSnapshot.TaiwanName, LanguageSnapshot.TaiwanCode, 1);
        string? Apply(LanguageSnapshot locale, string output, out string status)
        {
            var query = new TranslationQueryFrame { Key = key, MainThread = true, SuccessfulSources = 1, Before = locale, Source = Find(key) };
            return TranslationPolicy.Replace(snapshot, query, locale, null, true, output, true, false, Find, out status);
        }
        string original = source.mDictionary[key].Languages[0];
        Check(Apply(taiwan, original, out var status) == "SYNTHETIC replacement {0}" && status == "Applied");
        for (int i = 1; i < 24; ++i)
        {
            var lang = source.mLanguages[i]; string value = source.mDictionary[key].Languages[i];
            Check(ReferenceEquals(Apply(new LanguageSnapshot(lang.Name, lang.Code, 1), value, out _), value));
        }
        Check(source.mDictionary.Values.Select((row, i) => row.Languages.SequenceEqual(originalRows[i])).All(equal => equal));
        var foreign = source.mLanguages[2];
        string savedName = foreign.Name, savedCode = foreign.Code;
        foreign.Name = LanguageSnapshot.TaiwanName; foreign.Code = LanguageSnapshot.TaiwanCode; Check(Find(key) == null);
        foreign.Code = savedCode; Check(Find(key) == null);
        foreign.Name = LanguageSnapshot.TaiwanName.ToUpperInvariant(); Check(Find(key) == null);
        foreign.Name = savedName; foreign.Code = LanguageSnapshot.TaiwanCode; Check(Find(key) == null);
        foreign.Code = savedCode;
        Check(Apply(taiwan, "changed output", out status) == "changed output" && status == "SourceIsolated");
        source.mDictionary[sibling].Languages[0] = "changed sibling";
        Check(Apply(taiwan, original, out status) == original && status == "GroupIsolated");
        source.mDictionary[key].Languages[0] = "changed source"; Check(Find(key) == null);
        source.mDictionary[key].Languages = originalRows[0][..23]; Check(Find(key) == null);
    }

    /// <summary>Register strict parsing, source drift, atomic group, ownership and actual CIL regressions.</summary>
    /// <param name="root">Isolated build workspace whose artifacts directory receives original evidence.</param>
    /// <param name="game">Licensed read-only game directory used for current managed metadata.</param>
    /// <param name="Case">Assertion runner receiving independent case names and bodies.</param>
    internal static void Run(string root, string game, Action<string, Action> Case)
    {
        Case("SYNTHETIC duplicate unrelated codes preserve exact Taiwan and all 23 other columns", CheckLanguageColumns);
        var sample = Pack("Synthetic/A"); var bytes = Bytes(sample); var snapshot = TranslationSnapshot.Parse(bytes);
        foreach (string number in new[] { "0", "-1", "2.0", "2e0", "+2", "02", "9223372036854775808", "NaN", "Infinity", "0x2" })
            Case("SYNTHETIC schema reject " + number, () => Reject(() => TranslationSnapshot.Parse(
                Encoding.UTF8.GetBytes(sample.ToString(Formatting.None).Replace("\"schemaVersion\":2", "\"schemaVersion\":" + number)))));
        foreach (string suffix in new[] { "{}", "true", "//x", "\u00a0", "\0" }) Case("SYNTHETIC trailing " + Convert.ToHexString(Encoding.UTF8.GetBytes(suffix)), () => Reject(() => TranslationSnapshot.Parse(bytes.Concat(Encoding.UTF8.GetBytes(suffix)).ToArray())));
        Case("SYNTHETIC BOM and malformed UTF8", () => { Reject(() => TranslationSnapshot.Parse(new byte[] { 239, 187, 191 }.Concat(bytes).ToArray())); foreach (var bad in new[] { new byte[] { 0xc0, 0xaf }, new byte[] { 0xed, 0xa0, 0x80 }, new byte[] { 0xff } }) Reject(() => TranslationSnapshot.Parse(bad)); });
        foreach (string bad in new[] { "{\"x\":1,\"x\":2}", "{\"x\":[[[[]]]]}", "{\"x\":\"\\ud800\"}", "{\"x\":\"\\udc00\"}", "{\"x\":'a'}", "{x:1}", "{\"x\":1,}", "{\"x\":[1,]}", "{/*x*/}", "{\"x\":\"\\q\"}" })
            Case("SYNTHETIC strict JSON " + bad, () => Reject(() => TranslationJson.Parse(Encoding.UTF8.GetBytes(bad))));
        Case("SYNTHETIC surrogate pair valid and exact whitespace/newlines", () => { Check((string)TranslationJson.Parse(Encoding.UTF8.GetBytes("{\"x\":\"\\ud83d\\ude00\"}"))["x"]! == "\ud83d\ude00"); Check(TranslationJson.HashText(" x\r\n") != TranslationJson.HashText(" x\n")); Check(TranslationJson.HashText("\u00e9") != TranslationJson.HashText("e\u0301")); Check(TranslationJson.HashText("\u53f0\u7063") == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("\u53f0\u7063"))).ToLowerInvariant()); });
        Case("SYNTHETIC entire pack rejects late duplicate/unknown/blank", () => { var p = Pack("A"); ((JArray)p["entries"]!).Add(p["entries"]![0]!.DeepClone()); Reject(() => Parse(p)); p = Pack(); p["unexpected"] = 1; Reject(() => Parse(p)); p = Pack("A"); p["entries"]![0]!["text"] = "\u0085\u3000\t"; Reject(() => Parse(p)); });
        Case("SYNTHETIC group membership is defined once and validated", () =>
        {
            var data = Pack("A", "B");
            data["atomicGroups"] = new JArray(new JObject { ["groupId"] = "group", ["keys"] = new JArray("A", "B") });
            var valid = Parse(data);
            Check(valid.Entries["A"].GroupId == "group" && valid.Groups["group"].Count == 2);
            foreach (string member in new[] { "A", "unknown" })
            { data["atomicGroups"]![0]!["keys"]![1] = member; Reject(() => Parse(data)); }
            Reject(() => Parse(Pack("Fonts/FontName")));
        });
        Case("SYNTHETIC valid empty snapshot", () => Check(Parse(Pack()).Entries.Count == 0));
        var source = new Source("Synthetic/A");
        TranslationSource? Resolve(string k) => TranslationSources.Resolve(new[] { source }, snapshot.Entries[k]);
        TranslationQueryFrame Frame() => new() { Key = "Synthetic/A", MainThread = true, Before = new(LanguageSnapshot.TaiwanName, LanguageSnapshot.TaiwanCode, 1), SuccessfulSources = 1, Source = Resolve("Synthetic/A") };
        string? Apply(TranslationQueryFrame frame, LanguageSnapshot? after = null, bool success = true, bool owners = true, bool rtl = false, string? language = null) => TranslationPolicy.Replace(snapshot, frame, after ?? new(LanguageSnapshot.TaiwanName, LanguageSnapshot.TaiwanCode, 1), language, success, "SYNTHETIC original {0}", owners, rtl, Resolve, out _);
        Case("SYNTHETIC positional preserved once and plain independently supported", () => { Check(Apply(Frame()) == "SYNTHETIC replacement {0}"); Check(TranslationFormat.Supported("plain", "longer plain\n\u00d7")); Check(string.Format(Apply(Frame())!, 42) == "SYNTHETIC replacement 42"); foreach (string v in new[] { "{[name]}", "[i2p_one]", "[i2s_Windows]", "{name}", "{0:N2}", "---" }) Check(!TranslationFormat.Supported(v, v)); Check(!TranslationFormat.Supported("{0}", "{1}")); });
        Case("SYNTHETIC original result/exception untouched on all guards", () => { Check(Apply(Frame(), success: false) == "SYNTHETIC original {0}"); Check(Apply(Frame(), owners: false) == "SYNTHETIC original {0}"); Check(Apply(Frame(), rtl: true) == "SYNTHETIC original {0}"); foreach (string lang in new[] { "", "zh-TW", "English" }) Check(Apply(Frame(), language: lang) == "SYNTHETIC original {0}"); var frame = Frame(); frame.MainThread = false; Check(Apply(frame) == "SYNTHETIC original {0}"); });
        Case("SYNTHETIC 23 languages/switch away and back epoch", () => { foreach (var locale in Locales().Where(k => k != "zh-TW")) Check(Apply(Frame(), new("SYNTHETIC_LANGUAGE_" + locale, locale, 2)) == "SYNTHETIC original {0}"); Check(Apply(Frame(), new(LanguageSnapshot.TaiwanName, LanguageSnapshot.TaiwanCode, 3)) == "SYNTHETIC original {0}"); Check(Apply(Frame()) == "SYNTHETIC replacement {0}"); });
        Case("SYNTHETIC actual source/raw and fallback cannot counterfeit", () => { var frame = Frame(); source.mDictionary["Synthetic/A"] = new TermRow { Term = "Synthetic/A", Languages = Enumerable.Repeat("SYNTHETIC original {0}", 24).ToArray() }; Check(Apply(frame) == "SYNTHETIC original {0}"); source.mDictionary["Synthetic/A"].Languages[0] = ""; Check(Resolve("Synthetic/A") == null); source.mDictionary["Synthetic/A"].Languages[0] = "SYNTHETIC original {0}"; source.mDictionary["Synthetic/A"].TermType = 1; Check(Resolve("Synthetic/A") == null); source.mDictionary["Synthetic/A"].TermType = 0; });
        Case("SYNTHETIC reentry and scope finalization", () => { var a = TranslationQueryGuard.Enter(true, "A"); var b = TranslationQueryGuard.Enter(true, "B"); Check(a.Tainted && b.Tainted); TranslationQueryGuard.Exit(b); TranslationQueryGuard.Exit(a); TranslationQueryGuard.Exit(a); Check(TranslationQueryGuard.Current == null); });
        Case("SYNTHETIC hard group isolation leaves independent key available", () =>
        {
            var pack = Pack("A", "B", "C");
            pack["atomicGroups"] = new JArray(new JObject { ["groupId"] = "G", ["keys"] = new JArray("A", "B") }); var grouped = Parse(pack); var gs = new Source("A", "B", "C");
            TranslationSource? Lookup(string key) => TranslationSources.Read(gs, grouped.Entries[key]);
            string? Run(string key, out string status) => TranslationPolicy.Replace(grouped, new TranslationQueryFrame { Key = key, MainThread = true, Before = new(LanguageSnapshot.TaiwanName, LanguageSnapshot.TaiwanCode, 1), SuccessfulSources = 1, Source = Lookup(key) }, new(LanguageSnapshot.TaiwanName, LanguageSnapshot.TaiwanCode, 1), null, true, "SYNTHETIC original {0}", true, false, Lookup, out status);
            Check(Run("A", out _) == "SYNTHETIC replacement {0}"); gs.mDictionary["B"].Languages[1] = "CHANGED";
            Check(Run("A", out _) == "SYNTHETIC replacement {0}");
            gs.mDictionary["B"].Languages[0] = "CHANGED";
            Check(Run("A", out var status) == "SYNTHETIC original {0}" && status == "GroupIsolated"); Check(Run("C", out _) == "SYNTHETIC replacement {0}");
            var watch = Stopwatch.StartNew(); for (int i = 0; i < 1000; i++) Run("A", out _); watch.Stop(); File.WriteAllText(Path.Combine(root, "artifacts/translation-group-performance.json"), JsonConvert.SerializeObject(new { boundary = "SYNTHETIC TEST ONLY", members = 2, queries = 1000, ms = watch.Elapsed.TotalMilliseconds }));
        });
        Case("SYNTHETIC missing key and delayed source retain complete snapshot", () =>
        {
            var frame = Frame(); frame.Key = "Absent"; Check(Apply(frame) == "SYNTHETIC original {0}");
            var delayed = new List<Source>();
            Check(TranslationSources.Resolve(delayed, snapshot.Entries["Synthetic/A"]) == null);
            delayed.Add(source);
            Check(TranslationSources.Resolve(delayed, snapshot.Entries["Synthetic/A"]) != null);
        });
        Case("SYNTHETIC owner spoof and shared callback cannot acquire cleanup", () =>
        {
            var callback = typeof(TranslationTests).GetMethod(nameof(SyntheticCallback), BindingFlags.Static | BindingFlags.NonPublic)!;
            Patch Make(string owner, int priority = Priority.Normal) => new(callback, 0, owner, priority, Array.Empty<string>(), Array.Empty<string>(), false);
            Patches Snapshot(params Patch[] prefix) => new(prefix, Array.Empty<Patch>(), Array.Empty<Patch>(), Array.Empty<Patch>(), Array.Empty<Patch>());
            Check(FontPatchOwnership.MayRemoveCallback(Snapshot(Make("own")), FontPatchKind.Prefix, "own", callback, Priority.Normal));
            Check(!FontPatchOwnership.MayRemoveCallback(Snapshot(Make("own"), Make("foreign")), FontPatchKind.Prefix, "own", callback, Priority.Normal));
            var crossKind = new Patches(new[] { Make("own") }, new[] { Make("foreign") }, Array.Empty<Patch>(), Array.Empty<Patch>(), Array.Empty<Patch>());
            Check(!FontPatchOwnership.MayRemoveCallback(crossKind, FontPatchKind.Prefix, "own", callback, Priority.Normal));
            Check(!FontPatchOwnership.MayRemoveCallback(Snapshot(Make("own", Priority.First)), FontPatchKind.Prefix, "own", callback, Priority.Normal));
        });
        Case("SYNTHETIC shared production patch transaction rolls back throwing plan", () =>
        {
            var active = new HashSet<int>(); var plan = new[] { 1, 2, 3 }; int checks = 0; bool rolled;
            Check(!I2FontPatchTransaction.Install(plan, () => ++checks == 1, p => { active.Add(p); if (p == 2) throw new IOException("SYNTHETIC first install failure"); }, p => active.Remove(p), p => active.Contains(p), out rolled)); Check(rolled && active.Count == 0);
        });
        Case("Actual CIL no-op path: plain, positional, newline, multiplication", () => TranslationBranchProof.Run(root, game));
        Case("Current metadata distinguishes missing, ambiguous, changed role and changed reachable branch", () =>
        {
            string path = Path.Combine(game, "HouseFlipper_Data/Managed/Assembly-CSharp.dll");
            using var asm = AssemblyDefinition.ReadAssembly(path);
            var contract = TranslationQueryContract.Inspect(asm);
            Check(ReferenceEquals(CompatibilityScanner.Candidates(asm).Single(), contract.Methods["query"]));
            using var diagnostics = new StreamWriter(new FileStream(Path.Combine(root, "artifacts/translation-contract-rejections.log"),
                FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));

            void Refusal(string role, string reason, Action<InvalidOperationException> verify)
            {
                try { TranslationQueryContract.Inspect(asm); }
                catch (InvalidOperationException error)
                {
                    if (error.Message != reason || !Equals(error.Data["HostPath"], path) ||
                        !Equals(error.Data["TranslationRole"], role) || !Equals(error.Data["EnumerationComplete"], true))
                        throw new InvalidOperationException("Expected " + role + "/" + reason + " at " + path + Environment.NewLine +
                            DebugSafeException.FormatLocal(error, "UnexpectedMetadataRefusal"), error);
                    verify(error);
                    Check(DebugSafeException.ReportLocal(error, "Translation.MethodContract", value => diagnostics.WriteLine((string)value)));
                    return;
                }
                throw new InvalidOperationException("Modified in-memory metadata unexpectedly qualified: " + role);
            }

            // Vary the root's structural candidacy in memory. The later roles cannot
            // mask these cases by referring to a renamed method in an earlier caller.
            var query = contract.Methods["query"];
            var queryAttributes = query.Attributes;
            query.IsPublic = false;
            try { Refusal("query", "TranslationRoleMissing", ex => Check(Equals(ex.Data["ObservedCandidateCount"], 0) && !ex.Data.Contains("Candidate[0]"))); }
            finally { query.Attributes = queryAttributes; }
            var duplicate = new MethodDefinition("SyntheticSecondQuery", query.Attributes, query.ReturnType);
            foreach (var parameter in query.Parameters)
                duplicate.Parameters.Add(new ParameterDefinition(parameter.Name, parameter.Attributes, parameter.ParameterType));
            query.DeclaringType.Methods.Add(duplicate);
            try
            {
                Refusal("query", "TranslationRoleAmbiguous", ex => Check(Equals(ex.Data["ObservedCandidateCount"], 2) &&
                ex.Data["Candidate[0]"]!.ToString()!.Contains(query.FullName) && ex.Data["Candidate[1]"]!.ToString()!.Contains(duplicate.FullName)));
            }
            finally { query.DeclaringType.Methods.Remove(duplicate); }

            foreach (string role in new[] { "languageName", "parameterBody" })
            {
                var method = contract.Methods[role];
                var instruction = method.Body.Instructions[0];
                var saved = instruction.OpCode;
                string expected = CanonicalAssembly.MethodHash(method);
                instruction.OpCode = saved == Mono.Cecil.Cil.OpCodes.Nop ? Mono.Cecil.Cil.OpCodes.Break : Mono.Cecil.Cil.OpCodes.Nop;
                try
                {
                    string actual = CanonicalAssembly.MethodHash(method);
                    Refusal(role, role == "parameterBody" ? "TranslationBranchDigestMismatch" : "TranslationRoleDigestMismatch", ex =>
                        Check(actual != expected && Equals(ex.Data["ExpectedSha256"], expected) && Equals(ex.Data["ObservedDigestMatches"], 0) &&
                            ex.Data.Values.Cast<object>().Any(v => v.ToString()!.Contains(method.FullName) && v.ToString()!.Contains(actual))));
                }
                finally { instruction.OpCode = saved; }
            }
        });
        Case("SYNTHETIC actual Windows platform method projects PC and Any", () =>
        {
            using var image = AssemblyDefinition.ReadAssembly(Path.Combine(game, "HouseFlipper_Data/Managed/Assembly-CSharp.dll"));
            var method = TranslationQueryContract.Inspect(image).Methods["platform"];
            foreach (string value in new[] { "base[i2s_PC]pc[i2s_PS4]other", "default[i2s_PS4]other" })
            {
                Check(TranslationFormat.TryPrepare(value, value, out var projected, out _, out _));
                Check(PcBranchReplay.Execute(method, value, out _) == projected);
            }
        });

    }
}
