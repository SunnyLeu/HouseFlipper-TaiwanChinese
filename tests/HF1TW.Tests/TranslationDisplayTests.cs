using HF1TW.Core;

/// <summary>Checks provenance-based rendering, repaint qualification and safe restoration at actual setter boundaries.</summary>
internal static class TranslationDisplayTests
{
    // SYNTHETIC TEST ONLY. Same registry and setter lifecycle as the Unity adapter.
    // Two overloads in a non-game assembly exercise both independent outcomes of the live selector.
    /// <summary>Provides distinct generic and nongeneric setters for structural verification against the same component type.</summary>
    private sealed class SyntheticTextSurface
    {
        /// <summary>Generic setter overload that the semantic method verifier must isolate.</summary>
        /// <param name="value">The text supplied to this deliberately inert overload.</param>
        /// <typeparam name="T">The otherwise unused generic argument that disqualifies this overload from setter binding.</typeparam>
        public void SetText<T>(string value) { }
        /// <summary>Supported nongeneric setter on the same synthetic type.</summary>
        /// <param name="value">The text supplied to this deliberately inert overload.</param>
        public void SetText(string value) { }
    }

    /// <summary>Synthetic display target that participates in actual registry reads and writes.</summary>
    private sealed class Node
    {
        /// <summary>Value currently reported by the simulated display component.</summary>
        internal string Text = "SYNTHETIC official";
        /// <summary>Model the target's existence and visibility independently in lifecycle cases.</summary>
        internal bool Alive = true, Hidden;
        /// <summary>Optional reentrant mutation triggered between the simulated setter observations.</summary>
        internal Action<string>? DuringWrite;
        /// <summary>Observe the setter input and reconcile its readback using the actual display registry.</summary>
        /// <param name="value">The next displayed string.</param>
        /// <param name="fixture">The fixture supplying current ownership and reconciliation behavior.</param>
        internal void Set(string value, Fixture fixture)
        {
            Invoke(value, fixture, true, () => { Text = value; DuringWrite?.Invoke(value); });
        }

        /// <summary>Drive the shipped transaction through skipped, throwing and successful direct or numeric setters.</summary>
        internal void Invoke(string value, Fixture fixture, bool run, Action body,
            Action<object, string>? project = null, Func<bool>? formatCommitted = null)
        {
            var scope = fixture.Registry.BeginWrite(this, value, fixture.Epoch);
            Exception? original = null;
            try { if (run) body(); }
            catch (Exception error) { original = error; throw; }
            finally
            {
                if (scope != null)
                    try
                    {
                        if (fixture.Registry.CompleteWrite(scope, value, run, original, fixture.Epoch,
                            project, formatCommitted?.Invoke() == true))
                            fixture.Registry.ReconcileTarget(this, fixture.Enabled, fixture.Eligible, fixture.Errors.Add);
                    }
                    finally { fixture.Registry.EndWrite(scope); }
            }
        }
    }
    /// <summary>Small host adapter for exercising production lease tracking with controlled observations.</summary>
    private sealed class Fixture
    {
        /// <summary>Current player effect and live-source qualification for this scenario.</summary>
        internal bool Enabled = true, SourceValid = true;
        /// <summary>A generation change invalidates in-flight translation publication.</summary>
        internal long Epoch;
        /// <summary>Capture independent refresh and restoration errors for assertion.</summary>
        internal readonly List<Exception> Errors = new();
        /// <summary>Optional replacement for the default synthetic key/original/replacement predicate.</summary>
        internal Func<string, string, string, bool>? Validate;
        /// <summary>Production registry under test; the fixture supplies only target accessors.</summary>
        internal readonly TranslationDisplayRegistry Registry;
        /// <summary>Connect node reads, liveness and setter replay to the production registry.</summary>
        internal Fixture() { Registry = new TranslationDisplayRegistry(n => ((Node)n).Alive, n => ((Node)n).Text, (n, v) => ((Node)n).Set(v, this)); }
        /// <summary>Recheck key and source qualification before allowing a leased display write.</summary>
        /// <param name="key">The exact query key in the lease.</param>
        /// <param name="original">The recorded native output.</param>
        /// <param name="translated">The recorded translation candidate.</param>
        /// <returns>True only when the fixture's current source and validation policy both permit publication.</returns>
        internal bool Eligible(string key, string original, string translated) => SourceValid && (Validate?.Invoke(key, original, translated) ?? (key == "SYNTHETIC/key" && original == "SYNTHETIC official" && translated == "SYNTHETIC translation"));
        /// <summary>Register an actual query token corresponding to the current synthetic player preference.</summary>
        /// <returns>The registered output for the current translation switch.</returns>
        internal string Query() => Registry.Register("SYNTHETIC/key", "SYNTHETIC official", "SYNTHETIC translation", Enabled);
        /// <summary>Apply a preference transition and reconcile live owned targets immediately.</summary>
        /// <param name="enabled">True to publish eligible translations; false to restore owned originals.</param>
        /// <remarks>Reconciliation acts on live, still-owned targets. The fixture records setter failures separately for assertions about local isolation.</remarks>
        internal void Toggle(bool enabled) { ++Epoch; Enabled = enabled; Registry.Reconcile(enabled, Eligible, Errors.Add); }
    }
    /// <summary>Preserve the failing display invariant in the test error.</summary>
    /// <param name="value">The display invariant under test.</param>
    /// <param name="why">The concrete failure reason to retain.</param>
    /// <exception cref="System.InvalidOperationException">The observed display state violates the named invariant.</exception>
    private static void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
    /// <summary>Exercise compiled setter callbacks and native-buffer provenance without creating a Unity scene.</summary>
    internal static void VerifySetterSubject(System.Reflection.Assembly product)
    {
        const System.Reflection.BindingFlags members = System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance;
        var display = product.GetType("HF1TW.Plugin.TranslationDisplayRuntime", true)!;
        using (var image = Mono.Cecil.AssemblyDefinition.ReadAssembly(product.Location))
        {
            var type = image.MainModule.GetType(display.FullName);
            var ctor = type.Methods.Single(m => m.IsConstructor && !m.IsStatic);
            var names = ctor.Body.Instructions.Where(i => i.OpCode == Mono.Cecil.Cil.OpCodes.Ldstr).Select(i => (string)i.Operand);
            var install = type.Methods.Single(m => m.Name == "Install");
            Check(names.Contains("Writing") && names.Contains("Written") && HF1TW.Plugin.FontHookContract.Calls(ctor).Any(m => m.Name == "Install") &&
                HF1TW.Plugin.FontHookContract.Calls(install).Any(m => m.DeclaringType.FullName == "HarmonyLib.Harmony" && m.Name == "Patch"),
                "compiled setter plan does not install its prefix and finalizer");
            Check(HF1TW.Plugin.FontHookContract.Calls(type.Methods.Single(m => m.Name == "Writing")).Any(m => m.Name == "BeginWrite") &&
                HF1TW.Plugin.FontHookContract.Calls(type.Methods.Single(m => m.Name == "Written")).Any(m => m.Name == "CompleteWrite"),
                "compiled setter callbacks bypass the tested transaction");
        }

        var numeric = display.GetNestedType("NumericBuffer", members)!;
        var ctorBuffer = numeric.GetConstructors(members).Single(c => !c.IsStatic);
        var match = numeric.GetMethod("Match", members)!;
        var decide = numeric.GetMethod("Publication", members)!;
        uint[] buffer = [52, 50, 0]; string direct = new string('d', 1);
        object Marker() => ctorBuffer.Invoke(new object[] { buffer, 2, direct });
        var a = Marker(); var b = Marker();
        object? Read(object record, uint[] array, string field) => match.Invoke(record, new object[] { array, 2, field });
        Check(ReferenceEquals(Read(a, buffer, direct), Read(a, buffer, direct)) &&
            !ReferenceEquals(Read(a, buffer, direct), Read(b, buffer, direct)) &&
            Read(a, (uint[])buffer.Clone(), direct) == null && Read(a, buffer, new string('d', 1)) == null,
            "later identical formatted bytes or different direct field inherited earlier marker");
        buffer[0] = 53; Check(Read(a, buffer, direct) == null, "in-place numeric buffer change lost"); buffer[0] = 52;
        // '42' and '{0}' with argument 42 both leave the same two units. The previous and new
        // query tokens can point to different original formats. A missing frame cannot pick one.
        (bool, int, bool) state = (true, 2, true);
        bool? Decide(bool returned, int at) => (bool?)decide.Invoke(null, new object[] { state, state, returned, at, (50, 60) });
        Check(Decide(true, -1) == true && Decide(false, 40) == false && Decide(false, 70) == true &&
            Decide(false, -1) == null && Decide(false, 55) == null, "ambiguous native location granted or lost publication");

        // Two distinct qualified formats and originals can generate identical committed units
        // in the same native array. Keep the same original exception object for unknown positions.
        var unknownPosition = new IOException("SYNTHETIC missing native IL position");
        foreach (int position in new[] { 40, 70, -1 })
        {
            object? currentMarker = null;
            string rendered = "";
            var node = new Node();
            var registry = new TranslationDisplayRegistry(_ => true, _ => (string?)currentMarker, (_, _) => throw new InvalidOperationException("numeric lease lost overload"));
            string previous = registry.Register("SYNTHETIC/formatA", "native-A {0}", "42", true);
            string next = registry.Register("SYNTHETIC/formatB", "native-B {0}", "{0}", true);
            void Replay(object target, string format)
            { rendered = format.Replace("{0}", "42"); currentMarker = Read(Marker(), buffer, direct); }
            var initial = registry.BeginWrite(node, previous, 1)!;
            rendered = "42"; currentMarker = Read(a, buffer, direct);
            try { registry.CompleteWrite(initial, previous, true, null, 1, Replay, true); }
            finally { registry.EndWrite(initial); }
            var changed = registry.BeginWrite(node, next, 1)!;
            bool? proof = Decide(false, position);
            if (proof != false)
            {
                rendered = next.Replace("{0}", "42");
                currentMarker = proof == true ? Read(b, buffer, direct) : null;
            }
            try { registry.CompleteWrite(changed, next, true, unknownPosition, 1, Replay, proof == true); }
            finally { registry.EndWrite(changed); }
            registry.Reconcile(false, (_, _, _) => false, error => throw error);
            Check(rendered == (position == 40 ? "native-A 42" : position == 70 ? "native-B 42" : "42"),
                "identical formatted output selected the wrong origin at position " + position);
        }

        var subject = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(display);
        var setter = display.GetNestedType("Setter", members)!.GetConstructors(members).Single(c => !c.IsStatic);
        var finalizer = display.GetMethod("Written", members)!;
        foreach (bool writeFirst in new[] { false, true })
        {
            var f = new Fixture { Validate = (_, _, _) => true }; var node = new Node();
            display.GetField("registry", members)!.SetValue(subject, f.Registry);
            display.GetField("epoch", members)!.SetValue(subject, (Func<long>)(() => f.Epoch));
            node.Set(f.Query(), f);
            string replacement = f.Registry.Register("SYNTHETIC/two", "second original", "second translation", true);
            var frame = f.Registry.BeginWrite(node, replacement, f.Epoch)!;
            var holder = setter.Invoke(new object[] { subject, frame });
            var original = new IOException("SYNTHETIC compiled setter failure", new InvalidOperationException("original inner"));
            if (writeFirst) node.Text = replacement;
            object? result = finalizer.Invoke(null, new object?[] { null, replacement, original, true,
                typeof(TranslationDisplayTests).GetMethod(nameof(Check), members), Array.Empty<object>(), holder });
            Check(ReferenceEquals(result, original), "compiled finalizer replaced host exception");
            f.Toggle(false);
            Check(node.Text == (writeFirst ? "second original" : "SYNTHETIC official"), "compiled finalizer lost prior or new restoration");
        }
    }

    /// <summary>Exercise actual projection metadata and synthetic setter lifecycles, keeping UI rendering unverified.</summary>
    /// <param name="Case">The test suite's case-registration and assertion runner.</param>
    /// <param name="gameRoot">The licensed game installation used for read-only method inspection.</param>
    internal static void Run(Action<string, Action> Case, string gameRoot)
    {
        Case("REAL_METADATA projection guard accepts actual game cctor escaped regex and reversible newline output", () =>
        {
            string path = Path.Combine(gameRoot, "HouseFlipper_Data/Managed/Assembly-CSharp.dll");
            using var game = Mono.Cecil.AssemblyDefinition.ReadAssembly(path);
            var entry = game.MainModule.Types.Single(t => t.Name == "ItemData").Methods.Single(m => m.Name == "GetLocalizedName");
            var helper = HF1TW.Plugin.FontHookContract.Calls(entry).Last().Resolve();
            Check(HF1TW.Compatibility.CanonicalAssembly.MethodHash(helper) == "35f13beb23f21b5ff5eaef3c466a915ada17453c83b73e5991821419cebe74ca", "Exact display projection semantics required");
            var field = helper.Body.Instructions.Select(i => i.Operand).OfType<Mono.Cecil.FieldReference>().Single(f => f.FieldType.FullName == typeof(System.Text.RegularExpressions.Regex).FullName);
            var initializer = field.DeclaringType.Resolve().Methods.Single(m => m.Name == ".cctor");
            string pattern = (string)initializer.Body.Instructions.Single(i => i.OpCode == Mono.Cecil.Cil.OpCodes.Ldstr).Operand;
            Check(pattern == TranslationProjectionGuard.Pattern && pattern != "\r\n?|\n", "game cctor literal must not be replaced by a hand-built decoded regex");
            var regex = new System.Text.RegularExpressions.Regex(pattern); var guard = new TranslationProjectionGuard();
            Check(guard.Observe(regex, out var error) && error == null && guard.RejectedCalls == 0, "actual game regex rejected");
            Check(regex.Replace("a\r\nb\nc\rd", " ") == "a b c d", "reviewed newline projection differs");
        });
        Case("SYNTHETIC projection drift reports first exact cause then counts only while registry remains reversible", () =>
        {
            var guard = new TranslationProjectionGuard(); var regex = new System.Text.RegularExpressions.Regex(TranslationProjectionGuard.Pattern);
            Check(guard.Observe(regex, out _), "normal projection unavailable");
            Check(!guard.Observe(new System.Text.RegularExpressions.Regex("different"), out var error) && error != null && error.Data["expected.pattern"] as string == TranslationProjectionGuard.Pattern && error.Data["observed.pattern"] as string == "different", "drift lost expected or observed pattern");
            for (int i = 0; i < 8; ++i) Check(!guard.Observe(regex, out var repeated) && repeated == null, "repeated projection failure flooded diagnostics");
            Check(guard.Blocked && guard.RejectedCalls == 9, "bounded rejection count missing");
            var f = new Fixture(); var node = new Node(); node.Set(f.Query(), f); f.Toggle(false); f.Toggle(true);
            Check(node.Text == "SYNTHETIC translation" && f.Errors.Count == 0, "projection drift disabled qualified translation registry");
            guard.Resume(); Check(guard.Observe(regex, out _) && guard.RejectedCalls == 9, "explicit resume lost count or cannot rebind");
        });
        Case("SYNTHETIC managed body remains verified and only explicit TextMesh InternalCall is admitted", () =>
        {
            var assembly = typeof(TranslationDisplayTests).Assembly;
            using var contract = new HF1TW.Plugin.FontHookContract(assembly, File.ReadAllBytes(assembly.Location), assembly.ManifestModule.ModuleVersionId.ToString());
            contract.Verify(typeof(TranslationDisplayTests).GetMethod(nameof(Check), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!);
            var native = typeof(UnityEngine.TextMesh).GetMethod("set_text")!;
            try { contract.Verify(native); throw new Exception("implicit native target accepted"); }
            catch (InvalidDataException error) { Check(error.Message == "FontMethodBodyUnsupported", "native rejection cause lost"); }
            contract.VerifyTextDisplay(native);
            try { contract.VerifyTextDisplay(typeof(UnityEngine.TextMesh).GetMethod("OtherNative")!); throw new Exception("unrelated InternalCall accepted"); }
            catch (InvalidDataException error) { Check(error.Message == "FontMethodBodyUnsupported", "unrelated native target cause lost"); }
        });
        Case("SYNTHETIC other host identity keeps usable setter and diagnoses only the unsupported overload", () =>
        {
            using var catalog = new HF1TW.Plugin.FontHookContract(typeof(SyntheticTextSurface).Assembly);
            var failures = new List<(Exception Error, string Stage)>();
            var verified = catalog.VerifiedTextSetters(typeof(SyntheticTextSurface),
                (error, stage) => failures.Add((error, stage))).ToArray();
            Check(verified.Length == 1 && !verified[0].IsGenericMethod, "usable setter lost");
            var failure = failures.Single();
            Check(failure.Stage == "MethodContract" && failure.Error is InvalidDataException &&
                failure.Error.Message == "FontMethodKind" && Equals(failure.Error.Data["condition"], "runtime.kind") &&
                Equals(failure.Error.Data["source.path"], typeof(SyntheticTextSurface).Assembly.Location) &&
                failure.Error.Data["expected"] != null && failure.Error.Data["observed"] != null &&
                failure.Error.Data["method.token"] != null && failure.Error.StackTrace != null, "local cause or method identity lost");
        });
        Case("SYNTHETIC displayed current and hidden pooled texts follow On Off On Off without new queries", () =>
        {
            var f = new Fixture(); var current = new Node(); var pooled = new Node { Hidden = true };
            current.Set(f.Query(), f); pooled.Set(f.Query(), f);
            foreach (bool enabled in new[] { false, true, false })
            {
                f.Toggle(enabled); string expected = enabled ? "SYNTHETIC translation" : "SYNTHETIC official";
                Check(current.Text == expected && pooled.Text == expected && f.Errors.Count == 0, "live/hidden text or reversible lease lost");
            }
            pooled.Hidden = false; Check(pooled.Text == "SYNTHETIC official", "hidden reactivation leaked translation");
        });
        Case("SYNTHETIC Off queries keep original identity and cached translated result restores on later assignment", () =>
        {
            var f = new Fixture(); string cached = f.Query(); f.Toggle(false);
            string original = "SYNTHETIC official"; string returned = f.Registry.Register("SYNTHETIC/key", original, "SYNTHETIC translation", false);
            Check(ReferenceEquals(original, returned), "Off query was overwritten");
            var late = new Node(); late.Set(cached, f); Check(late.Text == original, "cached On result survived a pooled Off setter");
            var existing = new Node(); existing.Set(returned, f); f.Toggle(true);
            Check(existing.Text == "SYNTHETIC translation", "already displayed eligible Off result did not refresh");
        });
        Case("SYNTHETIC later official and third-party equal-content setters retire ownership", () =>
        {
            var f = new Fixture(); var a = new Node(); var b = new Node(); a.Set(f.Query(), f); b.Set(f.Query(), f);
            a.Set("SYNTHETIC later official", f); b.Set(new string("SYNTHETIC translation".ToCharArray()), f);
            f.Toggle(false); f.Toggle(true); f.Toggle(false);
            Check(a.Text == "SYNTHETIC later official" && b.Text == "SYNTHETIC translation", "foreign setter overwritten or text matching used");
        });
        Case("SYNTHETIC source drift and language pause restore owned text without rewriting other language", () =>
        {
            var f = new Fixture(); var a = new Node(); a.Set(f.Query(), f); f.SourceValid = false; f.Toggle(true);
            Check(a.Text == "SYNTHETIC official", "source drift remained applied");
            f.SourceValid = true; f.Toggle(true); f.Toggle(false); a.Set("SYNTHETIC other language", f); f.Toggle(true);
            Check(a.Text == "SYNTHETIC other language", "language writer was overwritten");
        });
        Case("SYNTHETIC a reentrant later writer wins over the restoration setter", () =>
        {
            var f = new Fixture(); var a = new Node(); a.Set(f.Query(), f);
            a.DuringWrite = _ => { a.DuringWrite = null; a.Set("SYNTHETIC external during restore", f); };
            f.Toggle(false); f.Toggle(true);
            Check(a.Text == "SYNTHETIC external during restore", "reentrant external write lost");
        });
        Case("SYNTHETIC setter exception preserves original cause and allows exact retry", () =>
        {
            var f = new Fixture(); var a = new Node(); a.Set(f.Query(), f);
            a.DuringWrite = _ => throw new IOException("SYNTHETIC display setter root", new InvalidOperationException("SYNTHETIC original inner"));
            f.Toggle(false);
            Check(f.Errors.Count == 1 && f.Errors[0].InnerException?.Message == "SYNTHETIC original inner" && f.Errors[0].Data["key"] as string == "SYNTHETIC/key", "failure chain or exact key missing");
            DebugSafeException.ReportLocal(f.Errors[0], "TranslationDisplay SYNTHETIC TEST ONLY");
            a.DuringWrite = null; f.Toggle(false); Check(a.Text == "SYNTHETIC official", "safe failure state did not retain official text");
        });
        Case("SYNTHETIC destroyed and unrelated equal text are never written", () =>
        {
            var f = new Fixture(); var dead = new Node(); var unrelated = new Node(); dead.Set(f.Query(), f); dead.Alive = false;
            unrelated.Set(new string("SYNTHETIC translation".ToCharArray()), f); f.Toggle(false);
            Check(dead.Text == "SYNTHETIC translation" && unrelated.Text == "SYNTHETIC translation", "unowned object mutated");
        });
        Case("SYNTHETIC formatted TMP-style setter replays original arguments through On Off On Off", () =>
        {
            var f = new Fixture { Validate = (_, _, _) => true };
            void Set(Node node, string value, float number)
            {
                node.Invoke(value, f, true,
                    () => node.Text = value.Replace("{0}", number.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    (target, format) => Set((Node)target, format, number), () => true);
            }
            var node = new Node(); string token = f.Registry.Register("SYNTHETIC/format", "official {0}", "translated {0}", true); Set(node, token, 42);
            foreach (bool on in new[] { false, true, false }) { f.Toggle(on); Check(node.Text == (on ? "translated 42" : "official 42"), "native formatter arguments or reversible lease lost"); }
            Set(new Node(), token, 7); Check(f.Errors.Count == 0, "formatted cached setter failed");
        });
        foreach (bool formatted in new[] { false, true })
        {
            Case("SYNTHETIC setter transactions preserve early failures, late restoration and newer nested assignments; formatted=" + formatted, () =>
            {
                var f = new Fixture { Validate = (_, _, _) => true };
                var node = new Node();
                string first = f.Registry.Register("SYNTHETIC/first", "native-A", "changed-A", true);
                string second = f.Registry.Register("SYNTHETIC/second", "native-B", "changed-B", true);
                string Display(string input) => formatted ? input + "/42" : input;
                int calls = 0;
                Action<object, string>? project = null;
                if (formatted) project = (n, v) => Assign((Node)n, v);
                void Assign(Node n, string v)
                {
                    n.Invoke(v, f, true, () => { ++calls; n.Text = Display(v); }, project, () => formatted);
                }

                Assign(node, first);
                node.Invoke(second, f, false, () => throw new InvalidOperationException("skipped body ran"), project);
                var root = new IOException("synthetic setter failure", new InvalidOperationException("original inner"));
                try { node.Invoke(second, f, true, () => throw root, project); }
                catch (IOException seen) { Check(ReferenceEquals(seen, root), "original prewrite exception changed"); }
                f.Toggle(false); Check(node.Text == Display("native-A"), "previous lease lost before actual publication");
                f.Toggle(true);
                int beforeFailure = calls;
                try { node.Invoke(second, f, true, () => { ++calls; node.Text = Display(second); throw root; }, project, () => formatted); }
                catch (IOException seen) { Check(ReferenceEquals(seen, root), "original postwrite exception changed"); }
                Check(calls == beforeFailure + 1 && node.Text == Display(second), "failed native setter was replayed");
                f.Toggle(false); f.Toggle(true);
                Check(node.Text == Display("native-B"), "failed publication acquired more than restoration responsibility");

                foreach (bool sameInput in new[] { false, true })
                {
                    var nested = new Node();
                    nested.Invoke(first, f, true, () => { nested.Text = Display(first); Assign(nested, sameInput ? first : second); },
                        project, () => formatted);
                    f.Toggle(false);
                    Check(nested.Text == Display(sameInput ? "native-A" : "native-B"), "outer finalizer took newer nested lease");
                    f.Toggle(true);
                }

                var crossed = new Node();
                crossed.Invoke(second, f, true, () => { f.Toggle(false); crossed.Text = Display(second); }, project, () => formatted);
                Check(crossed.Text == Display("native-B"), "in-flight earlier generation left a stale translation");
                f.Toggle(true); Check(crossed.Text == Display("native-B"), "stale setter republished after re-enable");

                var existing = new Node(); Assign(existing, first);
                existing.Invoke(second, f, true, () =>
                {
                    f.Toggle(false);
                    Check(existing.Text == Display("native-A"), "nested transition failed to restore the first lease");
                    existing.Text = Display(second);
                }, project, () => formatted);
                Check(existing.Text == Display("native-B"), "a same-lease restoration hid the later outer publication");
                f.Toggle(true); Check(existing.Text == Display("native-B"), "earlier generation reclaimed a restored lease");

                Assign(node, first);
                string external = new string(Display(second).ToCharArray());
                node.Invoke(second, f, true, () => node.Text = external, project, () => false);
                f.Toggle(false);
                Check(ReferenceEquals(external, node.Text), "unproven external readback became reversible");
                Check(f.Errors.Count == 0, "transaction affected another setter");
            });
        }
        Case("SYNTHETIC skipped formatted restoration keeps the current logical value for retry", () =>
        {
            var f = new Fixture { Validate = (_, _, _) => true };
            var target = new Node(); bool permit = true;
            void Set(Node node, string input)
            {
                node.Invoke(input, f, permit, () => node.Text = input.Replace("{0}", "42"),
                    (n, v) => Set((Node)n, v), () => permit);
            }
            Set(target, f.Registry.Register("SYNTHETIC/number", "native {0}", "translated {0}", true));
            permit = false; f.Toggle(false);
            Check(target.Text == "translated 42", "skipped formatter mutated the display");
            permit = true; f.Toggle(false);
            Check(target.Text == "native 42", "skipped native restore consumed the lease");
        });
        Case("SYNTHETIC native item newline projection retains exact source validation and cached display restoration", () =>
        {
            string original = "SYNTHETIC official\r\nitem", translated = "SYNTHETIC translation\nitem";
            var regex = new System.Text.RegularExpressions.Regex(TranslationProjectionGuard.Pattern);
            string originalDisplay = regex.Replace(original, " "), translatedDisplay = regex.Replace(translated, " ");
            var f = new Fixture { Validate = (key, a, b) => key == "SYNTHETIC/item" && a == original && b == translated };
            var node = new Node(); string cached = f.Registry.RegisterProjected("SYNTHETIC/item", originalDisplay, translatedDisplay, original, translated, translatedDisplay, true);
            node.Set(cached, f);
            foreach (bool on in new[] { false, true, false }) { f.Toggle(on); Check(node.Text == (on ? translatedDisplay : originalDisplay), "projected display or raw source validation lost"); }
            var later = new Node(); later.Set(cached, f); Check(later.Text == originalDisplay, "cached projected On output survived Off");
            string observed = new string(originalDisplay.ToCharArray());
            Check(ReferenceEquals(observed, f.Registry.RegisterProjected("SYNTHETIC/item", originalDisplay, translatedDisplay, original, translated, observed, false)), "Off projection changed native output identity");
            Check(f.Errors.Count == 0, "projection error");
        });
    }
}

namespace UnityEngine
{
    // SYNTHETIC metadata fixture only. No native method is invoked or patched.
    /// <summary>Supplies internal-call method shapes for metadata-only text-setter checks.</summary>
    internal sealed class TextMesh
    {
        /// <summary>Synthetic internal-call signature with the precise text-setter identity admitted by the verifier.</summary>
        /// <param name="value">The synthetic string parameter matching the inspected native setter.</param>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        public extern void set_text(string value);
        /// <summary>An unrelated internal call on the same type must remain unsupported.</summary>
        /// <param name="value">The string parameter of an unrelated native method used as a negative control.</param>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.InternalCall)]
        public extern void OtherNative(string value);
    }
}
