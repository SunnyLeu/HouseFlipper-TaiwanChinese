using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using HF1TW.Compatibility;
using HF1TW.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HF1TW.Plugin
{
    /// <summary>Reconciles native text assignments that carry actual translation query provenance.</summary>
    /// <remarks>The adapter tracks only observed setter values. It does not modify localization source tables or replace arbitrary strings by content.</remarks>
    internal sealed class TranslationDisplayRuntime : IDisposable
    {
        /// <summary>Harmony identity for callbacks installed by the display adapter.</summary>
        private const string Owner = ModuleIdentity.Id + ".translation.display";
        /// <summary>Single active adapter consulted by static host callbacks.</summary>
        private static TranslationDisplayRuntime? current;
        /// <summary>Harmony instance responsible for installing and releasing this adapter's callbacks.</summary>
        private readonly Harmony harmony = new Harmony(Owner);
        /// <summary>Verified per-method plans from the supported text surfaces and projection helper.</summary>
        private readonly List<FontPatchExpectation> plans = new List<FontPatchExpectation>();
        /// <summary>Numeric native setters whose original IL publishes the backing count, dirty flag and input source.</summary>
        private readonly Dictionary<MethodBase, (int Count, int Source)> numericWriters = new Dictionary<MethodBase, (int, int)>();
        /// <summary>Plans retained until their exact owned callbacks have been removed.</summary>
        private readonly List<FontPatchExpectation> installedPlans = new List<FontPatchExpectation>();
        /// <summary>Associates actual returned string references with setters and reversible target leases.</summary>
        private readonly TranslationDisplayRegistry registry = new TranslationDisplayRegistry(Alive, Read, Write);
        /// <summary>Only the constructing Unity thread may read or update native display state.</summary>
        private readonly int thread = System.Threading.Thread.CurrentThread.ManagedThreadId;
        /// <summary>Determine whether the current player preference and language permit the translated view.</summary>
        private readonly Func<bool> enabled;
        /// <summary>Check live query ownership only when a provenanced lease can publish translated text.</summary>
        private readonly Func<bool> queryOwnersSafe;
        /// <summary>One lazy ownership observation shared only by synchronous writes in the current refresh.</summary>
        private bool? refreshOwnership;
        /// <summary>A preference or language transition invalidates the current synchronous batch.</summary>
        private long refreshEpoch;
        /// <summary>Revalidate source provenance before assigning previously observed text.</summary>
        private readonly Func<string, string, string, bool> eligible;
        /// <summary>Read the current generation to discard a projection that spans a preference or language change.</summary>
        private readonly Func<long> epoch;
        /// <summary>Field holding the current host Regex for the supported localized-name transformation.</summary>
        private FieldInfo? projectionRegex;
        /// <summary>Validates the expected pattern, options and object identity across one projection lifetime.</summary>
        private readonly TranslationProjectionGuard projectionGuard = new TranslationProjectionGuard();
        /// <summary>Count rejected calls independently of healthy direct display setters.</summary>
        internal long ProjectionRejectedCalls => projectionGuard.RejectedCalls;
        /// <summary>Per-thread observation of a single original display helper invocation.</summary>
        private sealed class Projection
        {
            /// <summary>Adapter that began the projection, checked again before publishing its output.</summary>
            internal TranslationDisplayRuntime Runtime = null!;
            /// <summary>Previous projection scope restored by the finalizer.</summary>
            internal Projection? Parent;
            /// <summary>Exact host Regex instance observed at entry.</summary>
            internal Regex Regex = null!;
            /// <summary>Language and preference generation at entry.</summary>
            internal long Epoch;
            /// <summary>Number of qualified inner translation registrations during the projection.</summary>
            internal int Count;
            /// <summary>Source key and both unprojected candidate strings from the inner query.</summary>
            internal string Key = "", Original = "", Translated = "";
            /// <summary>Player effect choice observed when the inner query returned.</summary>
            internal bool Enabled;
            /// <summary>True only for a scope with the expected verified Regex.</summary>
            internal bool Valid;
        }
        /// <summary>Innermost active host projection on this thread.</summary>
        [ThreadStatic] private static Projection? projection;
        /// <summary>Prevents callbacks from acquiring leases while this adapter is suspended.</summary>
        private bool disposed;
        /// <summary>At least one refresh capability failed and its original error was reported.</summary>
        internal bool Incomplete { get; private set; }
        /// <summary>Attach the display feature and failing stage to the original exception.</summary>
        /// <param name="error">Original display exception whose feature and stage are recorded in local diagnostics.</param>
        /// <param name="stage">Specific installation, setter, readback or cleanup operation that failed.</param>
        internal void RecordFailure(Exception error, string stage)
        { Incomplete = true; error.Data["feature"] = "TranslationDisplay"; error.Data["stage"] = stage; DebugSafeException.ReportLocal(error, "Translation.Display" + stage); }
        /// <summary>Verify setter and projection contracts independently and install their usable callbacks.</summary>
        /// <param name="enabled">Reads the current combined runtime, player and language state.</param>
        /// <param name="queryOwnersSafe">Obtains a current ownership decision before republishing retained text.</param>
        /// <param name="eligible">Rechecks the key, source and unprojected output pair carried by a lease.</param>
        /// <param name="epoch">Reads the live generation changed by language and preference transitions.</param>
        /// <param name="game">Loaded game assembly containing the verified projection helper.</param>
        /// <param name="gameImage">Actual bytes of the game image used to inspect that helper.</param>
        /// <exception cref="InvalidOperationException">Another active display adapter already owns these callbacks.</exception>
        /// <remarks>Each supported native surface is bound independently. A projection failure can leave ordinary direct setters available.</remarks>
        internal TranslationDisplayRuntime(Func<bool> enabled, Func<bool> queryOwnersSafe, Func<string, string, string, bool> eligible, Func<long> epoch, Assembly game, byte[] gameImage)
        {
            if (current != null) throw new InvalidOperationException("TranslationDisplayDuplicate");
            this.enabled = enabled; this.queryOwnersSafe = queryOwnersSafe; this.eligible = eligible; this.epoch = epoch; current = this;
            try
            {
                foreach (var type in new[] { typeof(TMP_Text), typeof(Text), typeof(TextMesh) })
                {
                    try
                    {
                        using (var catalog = new FontHookContract(type.Assembly))
                        {
                            foreach (var method in catalog.VerifiedTextSetters(type, RecordFailure))
                            {
                                if (type == typeof(TMP_Text) && method.Name == "SetText" && method.GetParameters().Any(p => p.ParameterType == typeof(float)))
                                {
                                    var definition = (Mono.Cecil.MethodDefinition)catalog.Module.LookupToken(method.MetadataToken);
                                    var instructions = definition.Body.Instructions;
                                    // Forwarding overloads delegate to the single real buffer writer. Its terminal
                                    // stores follow the count publication; a wrapper return has no separate readback.
                                    int commit = instructions.ToList().FindIndex(i => i.Operand is Mono.Cecil.MethodReference called &&
                                        called.DeclaringType.FullName == "TMPro.TMP_Text/TextBackingContainer" && called.Name == "set_Count");
                                    if (commit >= 0 && instructions.Skip(commit + 1).Where(i => i.OpCode == Mono.Cecil.Cil.OpCodes.Stfld)
                                        .Select(i => ((Mono.Cecil.FieldReference)i.Operand).Name).Take(2)
                                        .SequenceEqual(new[] { "m_IsTextBackingStringDirty", "m_inputSource" }))
                                    {
                                        var store = instructions.Skip(commit + 1).First(i => i.OpCode == Mono.Cecil.Cil.OpCodes.Stfld &&
                                            ((Mono.Cecil.FieldReference)i.Operand).Name == "m_inputSource");
                                        // Only this inspected control flow excludes a loop back across the commit.
                                        // Other matching writers still use field evidence without inferring a fault location.
                                        bool ordered = CanonicalAssembly.MethodHash(definition) == "a0d6448df90e4beae16eab3d560a71c1a01e8783b4203e230e45b01a5be9b8b1";
                                        numericWriters.Add(method, ordered ? (instructions[commit].Offset, store.Offset) : (-1, -1));
                                    }
                                }
                                var prefix = typeof(TranslationDisplayRuntime).GetMethod(nameof(Writing), BindingFlags.NonPublic | BindingFlags.Static)!;
                                var finalizer = typeof(TranslationDisplayRuntime).GetMethod(nameof(Written), BindingFlags.NonPublic | BindingFlags.Static)!;
                                plans.Add(new FontPatchExpectation(method, prefix, null, null, finalizer));
                            }
                        }
                    }
                    catch (Exception error) { error.Data["type"] = type.FullName; RecordFailure(error, "AssemblyContract"); }
                }
                try
                {
                    using (var catalog = new FontHookContract(game, gameImage, game.ManifestModule.ModuleVersionId.ToString()))
                    {
                        var getName = catalog.Methods.Single(m => m.DeclaringType.FullName == "ItemData" && m.Name == "GetLocalizedName");
                        var helper = FontHookContract.Calls(getName).Last().Resolve();
                        if (CanonicalAssembly.MethodHash(helper) != "35f13beb23f21b5ff5eaef3c466a915ada17453c83b73e5991821419cebe74ca") throw new InvalidOperationException("TranslationDisplayProjectionContractChanged");
                        var field = helper.Body.Instructions.Select(i => i.Operand).OfType<Mono.Cecil.FieldReference>().Single(f => f.FieldType.FullName == typeof(Regex).FullName);
                        projectionRegex = game.ManifestModule.ResolveField(field.MetadataToken.ToInt32());
                        plans.Add(new FontPatchExpectation(catalog.Bind(helper), typeof(TranslationDisplayRuntime).GetMethod(nameof(ProjectionPrefix), BindingFlags.NonPublic | BindingFlags.Static), null, null,
                            typeof(TranslationDisplayRuntime).GetMethod(nameof(ProjectionFinalizer), BindingFlags.NonPublic | BindingFlags.Static)));
                    }
                }
                catch (Exception error) { RecordFailure(error, "ProjectionContract"); }
                Install();
            }
            catch { try { Dispose(); } catch (Exception cleanup) { DebugSafeException.ReportLocal(cleanup, "Translation.DisplayStartupCleanup"); } throw; }
        }
        /// <summary>Install and read back each plan, rolling back only the affected callback on failure.</summary>
        private void Install()
        {
            foreach (var plan in plans)
            {
                bool attempted = false;
                try
                {
                    if (FontPatchOwnership.Values(Harmony.GetPatchInfo(plan.Method), FontPatchKind.Prefix).Any(p => p.owner == Owner) ||
                        FontPatchOwnership.Values(Harmony.GetPatchInfo(plan.Method), FontPatchKind.Finalizer).Any(p => p.owner == Owner)) throw new InvalidOperationException("TranslationDisplayDuplicateOwnCallback:" + plan.Method);
                    attempted = true; installedPlans.Add(plan);
                    harmony.Patch(plan.Method, prefix: new HarmonyMethod(plan.Callback(FontPatchKind.Prefix)), finalizer: new HarmonyMethod(plan.Callback(FontPatchKind.Finalizer)));
                    CheckPlan(plan);
                }
                catch (Exception error)
                {
                    error.Data["method"] = plan.Method.ToString(); RecordFailure(error, "Install");
                    if (attempted) try { RemovePlan(plan); installedPlans.Remove(plan); }
                        catch (Exception cleanup) { cleanup.Data["method"] = plan.Method.ToString(); RecordFailure(cleanup, "InstallCleanup"); }
                }
            }
        }
        /// <summary>Rebind the projection guard and recover verified callbacks after explicit suspension.</summary>
        /// <exception cref="InvalidOperationException">A different display adapter already owns the active singleton, so this suspended instance cannot resume.</exception>
        /// <remarks>Resume rebinds the projection guard and freshly installs verified callbacks. An unexpected installation/refresh failure attempts local cleanup and preserves the original exception.</remarks>
        internal void Resume()
        {
            if (!disposed) return;
            if (current != null && !ReferenceEquals(current, this)) throw new InvalidOperationException("TranslationDisplayDuplicateResume");
            current = this; disposed = false;
            projectionGuard.Resume();
            try { Install(); Refresh(); }
            catch { try { Dispose(); } catch (Exception cleanup) { DebugSafeException.ReportLocal(cleanup, "Translation.DisplayResumeCleanup"); } throw; }
        }
        /// <summary>Require a live Unity component in a valid loaded scene before touching a target.</summary>
        /// <param name="value">Candidate target from the weak display registry.</param>
        /// <returns>True for a live component in a loaded, valid Unity scene.</returns>
        private static bool Alive(object value) => value is Component c && c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded;
        /// <summary>Recognize native input ancestry so display refresh cannot overwrite editable player text.</summary>
        /// <param name="c">Component whose ancestry must be checked before tracking text.</param>
        /// <returns>True when a native TMP or uGUI input field owns the component.</returns>
        private static bool Editable(Component c) => c.GetComponentInParent<TMP_InputField>() != null || c.GetComponentInParent<InputField>() != null;
        /// <summary>Read the committed numeric TMP buffer without consuming its destructive dirty-string getter.</summary>
        /// <remarks>The native formatter publishes count, dirty flag and input source only after building its output.
        /// Its text getter can return a transient string once, then the previous direct text. A lease instead binds
        /// the exact native array, source kind, direct field identity, length and observed code units. Each confirmed
        /// assignment receives a distinct marker; equal text from a later writer cannot identify the previous one.</remarks>
        private sealed class NumericBuffer
        {
            /// <summary>Named fields of the actual TMP storage, read without invoking layout or native mutation.</summary>
            private const BindingFlags Fields = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            /// <summary>Distinguishes numeric, string, and array input on the actual text component.</summary>
            private static readonly FieldInfo? SourceField = typeof(TMP_Text).GetField("m_inputSource", Fields);
            /// <summary>Backing container reused by the numeric formatter.</summary>
            private static readonly FieldInfo? ContainerField = typeof(TMP_Text).GetField("m_TextBackingArray", Fields);
            /// <summary>Exact native buffer object and its committed length.</summary>
            private static readonly FieldInfo? ValuesField = ContainerField?.FieldType.GetField("m_Array", Fields);
            /// <summary>Number of UTF-16 units before the committed terminator.</summary>
            private static readonly FieldInfo? CountField = ContainerField?.FieldType.GetField("m_Count", Fields);
            /// <summary>Published after the count, cleared when TMP materializes its transient getter result.</summary>
            private static readonly FieldInfo? DirtyField = typeof(TMP_Text).GetField("m_IsTextBackingStringDirty", Fields);
            /// <summary>String field retained across numeric writes, used to detect a different direct writer.</summary>
            private static readonly FieldInfo? DirectField = typeof(TMP_Text).GetField("m_text", Fields);
            /// <summary>Resolve the native enum literal by name, independently of its integer representation.</summary>
            private static readonly object? NumericSource = SourceField?.FieldType.IsEnum == true && Enum.IsDefined(SourceField.FieldType, "SetText") ?
                Enum.Parse(SourceField.FieldType, "SetText") : null;
            /// <summary>Keep a marker only for a live observed target, without holding the component alive.</summary>
            private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, NumericBuffer> observed =
                new System.Runtime.CompilerServices.ConditionalWeakTable<TMP_Text, NumericBuffer>();
            /// <summary>Pair the native array with a private copy of its committed units and the original string field.</summary>
            private readonly uint[] buffer, units;
            private readonly object? direct;
            /// <summary>Unique readback marker used internally by the reference-based registry.</summary>
            private readonly string identity;

            /// <summary>Capture the committed native output without replaying its formatter or altering the buffer.</summary>
            private NumericBuffer(uint[] buffer, int count, object? direct)
            {
                this.buffer = buffer; units = new uint[count]; Array.Copy(buffer, units, count);
                this.direct = direct;
                // A nonempty private marker stays unique even for two empty formatted results.
                // It is never assigned to a game field or used as display text.
                identity = new string('x', 1);
            }

            /// <summary>Whether the host names its current input source as the numeric SetText path.</summary>
            internal static bool Numeric(TMP_Text target) => NumericSource != null && Equals(SourceField!.GetValue(target), NumericSource);

            /// <summary>Native publication markers observed without clearing the host's string dirty flag.</summary>
            internal static (bool Numeric, int Count, bool Dirty) Boundary(TMP_Text target)
            {
                if (NumericSource == null || ValuesField == null || CountField == null || DirtyField == null || DirectField == null)
                    throw new MissingFieldException(typeof(TMP_Text).FullName, "numeric SetText input source, buffer, count, dirty flag or direct text");
                return (Numeric(target), (int)CountField.GetValue(ContainerField!.GetValue(target)), (bool)DirtyField.GetValue(target));
            }

            /// <summary>Replace the marker only when the original formatter reached its publication boundary.</summary>
            internal static bool Capture(TMP_Text target, (bool Numeric, int Count, bool Dirty) before, bool returned,
                int at, (int Count, int Source) offsets)
            {
                var after = Boundary(target);
                bool? published = Publication(before, after, returned, at, offsets);
                if (published == false) return false;
                if (published == null)
                {
                    // The same buffer may have been published and then thrown, or entirely untouched.
                    // Quarantine just this formatted readback; its fields and unrelated targets stay intact.
                    observed.Remove(target);
                    throw new InvalidOperationException("TranslationNumericPublicationUnknown target=" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(target) +
                        " source=SetText previousCount=" + before.Count + " observedCount=" + after.Count +
                        " previousDirty=" + before.Dirty + " observedDirty=" + after.Dirty +
                        " exceptionIL=" + at + " countIL=" + offsets.Count + " sourceIL=" + offsets.Source +
                        " expected=distinguishable native publication observed=indeterminate; preserve fields and relinquish numeric readback");
                }
                var values = (uint[])ValuesField!.GetValue(ContainerField!.GetValue(target));
                if (values == null || after.Count < 0 || after.Count >= values.Length || values[after.Count] != 0)
                    throw new InvalidOperationException("TranslationDisplayNumericBuffer count=" + after.Count + " capacity=" + (values?.Length.ToString() ?? "null"));
                var capture = new NumericBuffer(values, after.Count, DirectField!.GetValue(target));
                observed.Remove(target); observed.Add(target, capture);
                return true;
            }

            /// <summary>Classify publication from a completed call, actual native frame, or changed commit marker.</summary>
            /// <returns>Null when the observations also fit a different write to the same reused buffer.</returns>
            internal static bool? Publication((bool Numeric, int Count, bool Dirty) before,
                (bool Numeric, int Count, bool Dirty) after, bool returned, int at, (int Count, int Source) offsets)
            {
                if (!after.Numeric || at >= 0 && offsets.Count >= 0 && at < offsets.Count) return false;
                if (returned || at >= 0 && offsets.Source >= 0 && at > offsets.Source ||
                    !before.Numeric || before.Count != after.Count || !before.Dirty && after.Dirty) return true;
                return null;
            }

            /// <summary>Require both storage identities, count, terminator and every committed unit to match.</summary>
            internal string? Match(uint[] values, int count, object? directText)
            {
                if (!ReferenceEquals(values, buffer) || !ReferenceEquals(directText, direct) ||
                    count != units.Length || values[count] != 0) return null;
                for (int i = 0; i < count; ++i) if (values[i] != units[i]) return null;
                return identity;
            }

            /// <summary>Only this component's last attested buffer can supply the stable formatted lease marker.</summary>
            internal static string? Read(TMP_Text target)
            {
                if (!Numeric(target)) { observed.Remove(target); return target.text; }
                if (!observed.TryGetValue(target, out var known)) return null;
                object container = ContainerField!.GetValue(target);
                return known.Match((uint[])ValuesField!.GetValue(container), (int)CountField!.GetValue(container), DirectField!.GetValue(target));
            }
        }
        /// <summary>Read an attested numeric publication marker or the direct component text reference.</summary>
        /// <param name="value">Native text component for which a lease is being inspected.</param>
        /// <returns>Identity of the current assignment, or null when the target cannot prove one.</returns>
        private static string? Read(object value) => value is TMP_Text tmp ? NumericBuffer.Read(tmp) : value is Text text ? text.text : value is TextMesh mesh ? mesh.text : null;
        /// <summary>Apply to the component's own text API and refresh TMP geometry when appropriate.</summary>
        /// <param name="value">Owned TMP, uGUI or TextMesh target.</param>
        /// <param name="text">Exact official or translated value selected by its lease.</param>
        private static void Write(object value, string text)
        {
            if (value is TMP_Text tmp) { tmp.text = text; tmp.SetAllDirty(); }
            else if (value is Text legacy) legacy.text = text;
            else if (value is TextMesh mesh) mesh.text = text;
        }
        /// <summary>Retain the originating adapter, native arguments and the production lease transaction.</summary>
        private sealed class Setter
        {
            /// <summary>Exact adapter that began the callback, even if a transition disposes it.</summary>
            internal readonly TranslationDisplayRuntime Runtime;
            /// <summary>Entry ownership retained for comparison with the final native outcome.</summary>
            internal readonly TranslationDisplayRegistry.WriteScope Scope;
            /// <summary>Numeric overload arguments preserved for replay after a proven publication.</summary>
            internal object[]? Arguments;
            /// <summary>Only the terminal numeric overload writes the buffer; forwarding overloads cannot prove a publication.</summary>
            internal bool Terminal;
            /// <summary>Actual IL boundaries for classifying an original, unmapped-frame-free native exception.</summary>
            internal (int Count, int Source) Offsets;
            /// <summary>Native state preceding the terminal formatter; never used for wrapper-only calls.</summary>
            internal (bool Numeric, int Count, bool Dirty) BeforeFormat;
            /// <summary>Keep each Harmony invocation bound to its original registry transaction.</summary>
            internal Setter(TranslationDisplayRuntime runtime, TranslationDisplayRegistry.WriteScope scope)
            { Runtime = runtime; Scope = scope; }
        }

        /// <summary>Observe entry without retiring the old lease or modifying the native argument.</summary>
        private static void Writing(Component __instance, string? __0, MethodBase __originalMethod, object[] __args, ref Setter? __state)
        {
            var r = current;
            if (r == null || r.disposed || System.Threading.Thread.CurrentThread.ManagedThreadId != r.thread) return;
            try
            {
                if (Editable(__instance)) return;
                var scope = r.registry.BeginWrite(__instance, __0, r.epoch());
                if (scope == null) return;
                __state = new Setter(r, scope);
                if (__originalMethod.Name == "SetText" && __args.Length > 1 && __args[1] is float)
                {
                    __state.Arguments = (object[])__args.Clone();
                    if (r.numericWriters.TryGetValue(__originalMethod, out __state.Offsets))
                    {
                        __state.BeforeFormat = NumericBuffer.Boundary((TMP_Text)__instance);
                        __state.Terminal = true;
                    }
                }
            }
            catch (Exception error) { r.RecordFailure(error, "Writing method=" + __originalMethod); }
        }

        /// <summary>Read back every exit, adopting only the same input under the observed setter and its original arguments.</summary>
        /// <returns>The exact incoming host exception, including when independent observation or cleanup fails.</returns>
        private static Exception? Written(Component __instance, string? __0, Exception? __exception, bool __runOriginal,
            MethodBase __originalMethod, object[] __args, Setter? __state)
        {
            if (__exception != null) DebugSafeException.ReportLocal(__exception, "Translation.DisplayOriginalSetter method=" + __originalMethod);
            if (__state == null) return __exception;
            var r = __state.Runtime;
            try
            {
                Action<object, string>? replay = null;
                bool published = false;
                var args = __state.Arguments;
                if (args != null)
                {
                    replay = (target, format) =>
                    {
                        var copy = (object[])args.Clone(); copy[0] = format; __originalMethod.Invoke(target, copy);
                    };
                    if (__state.Terminal && !__state.Scope.Superseded && __runOriginal)
                    {
                        int at = -1;
                        if (__exception != null && __state.Offsets.Count >= 0)
                        {
                            var exact = new System.Diagnostics.StackTrace(__exception, false).GetFrames()?
                                .Where(f => Equals(f.GetMethod(), __originalMethod)).ToArray();
                            if (exact?.Length == 1) at = exact[0].GetILOffset();
                        }
                        bool captured = NumericBuffer.Capture((TMP_Text)__instance, __state.BeforeFormat, __exception == null, at, __state.Offsets);
                        published = captured && args.Skip(1).SequenceEqual(__args.Skip(1));
                    }
                }
                bool reconcile = r.registry.CompleteWrite(__state.Scope, __0, __runOriginal, __exception, r.epoch(), replay, published);
                if (reconcile) r.registry.ReconcileTarget(__instance, !r.disposed && ReferenceEquals(current, r) && r.enabled(),
                    r.CanRepublish, error => r.RecordFailure(error, "SetterRefresh"));
            }
            catch (Exception error) { r.RecordFailure(error, "Written method=" + __originalMethod); }
            finally
            {
                try { r.registry.EndWrite(__state.Scope); }
                catch (Exception error) { r.RecordFailure(error, "SetterScope method=" + __originalMethod); }
            }
            return __exception;
        }
        /// <summary>Prevents recursive reconciliation through setters invoked by the adapter itself.</summary>
        private bool refreshing;
        /// <summary>Record a qualified query result and associate it with its active projection, if any.</summary>
        /// <param name="key">Exact snapshot key of the eligible inner query.</param>
        /// <param name="original">Native query output before replacement.</param>
        /// <param name="translated">Replacement prepared by the verified format contract.</param>
        /// <param name="apply">Whether this query is publishing the translated side.</param>
        /// <returns>The string reference carrying the registry token used by later text setters.</returns>
        internal string Register(string key, string original, string translated, bool apply)
        {
            var scope = projection;
            if (scope != null && scope.Valid && ReferenceEquals(scope.Runtime, this))
            { ++scope.Count; scope.Key = key; scope.Original = original; scope.Translated = translated; scope.Enabled = apply; }
            return registry.Register(key, original, translated, apply);
        }
        /// <summary>Begin one projection scope and bind the exact observed Regex before the host runs.</summary>
        /// <param name="__state">Receives the projection scope and verified Regex observation for this invocation.</param>
        private static void ProjectionPrefix(ref Projection? __state)
        {
            var r = current; if (r == null || r.disposed || System.Threading.Thread.CurrentThread.ManagedThreadId != r.thread) return;
            __state = new Projection { Runtime = r, Parent = projection, Epoch = r.epoch() }; projection = __state;
            try
            {
                if (r.projectionGuard.Blocked) { r.projectionGuard.Observe(null, out _); return; }
                var regex = r.projectionRegex?.GetValue(null) as Regex;
                if (!r.projectionGuard.Observe(regex, out var failure))
                { if (failure != null) r.RecordFailure(failure, "ProjectionPrefix"); return; }
                __state.Regex = regex!; __state.Valid = true;
            }
            catch (Exception error) { r.projectionGuard.Reject(); r.RecordFailure(error, "ProjectionPrefix"); }
        }
        /// <summary>Validate the observed output and generation, then unwind the scope even if the host threw.</summary>
        /// <param name="__exception">Exception from the native projection method, if any.</param>
        /// <param name="__state">Scope containing the inner query, epoch and exact Regex captured by the prefix.</param>
        /// <param name="__result">Actual native projection output; replaced only by an equivalent registered projection.</param>
        /// <returns>The original native exception after unwinding the projection scope.</returns>
        /// <remarks>Only a single qualified inner result with the same epoch and Regex object may establish projected provenance. The previous projection scope is restored even when the host throws.</remarks>
        private static Exception? ProjectionFinalizer(Exception? __exception, Projection? __state, ref string? __result)
        {
            if (__state == null) return __exception;
            try
            {
                var r = __state.Runtime;
                if (__state.Valid && __exception == null && !r.disposed && __state.Count == 1 && __result != null && r.epoch() == __state.Epoch && ReferenceEquals(r.projectionRegex?.GetValue(null), __state.Regex))
                {
                    string original = __state.Regex.Replace(__state.Original, " "), translated = __state.Regex.Replace(__state.Translated, " ");
                    if (__result == (__state.Enabled ? translated : original))
                        __result = r.registry.RegisterProjected(__state.Key, original, translated, __state.Original, __state.Translated, __result, __state.Enabled);
                    else r.RecordFailure(new InvalidOperationException("TranslationDisplayProjectionOutputChanged key=" + __state.Key), "ProjectionReadback");
                }
                if (__exception != null) DebugSafeException.ReportLocal(__exception, "Translation.DisplayOriginalProjection");
            }
            catch (Exception error) { __state.Runtime.RecordFailure(error, "ProjectionFinalizer"); }
            finally
            {
                if (ReferenceEquals(projection, __state)) projection = __state.Parent;
                else __state.Runtime.RecordFailure(new InvalidOperationException("TranslationDisplayProjectionScopeMismatch"), "ProjectionScope");
            }
            return __exception;
        }
        /// <summary>Latch an observed query ownership refusal for the rest of a synchronous refresh. Independent calls obtain new evidence.</summary>
        internal void RejectBatchPublication()
        {
            if (refreshing) refreshOwnership = false;
        }

        /// <summary>Verify the ownership of the originating query and the current source for this lease.</summary>
        /// <param name="key">Key from the exact registered token.</param>
        /// <param name="original">Unprojected official value associated with the token.</param>
        /// <param name="translated">Unprojected translation paired with that value.</param>
        /// <returns>True only when originating query ownership and current source/format remain eligible.</returns>
        private bool CanRepublish(string key, string original, string translated)
        {
            // Standalone setter callbacks are separate observations. A bulk refresh,
            // including its synchronous setter callbacks, shares one point-in-time check.
            if (!refreshing) return queryOwnersSafe() && eligible(key, original, translated);
            if (refreshEpoch != epoch() || refreshOwnership == false) return false;
            if (!refreshOwnership.HasValue)
            {
                bool currentOwnersSafe = queryOwnersSafe();
                // A synchronous callback may already have observed a refusal while
                // the initial observation was running. Retain it until batch exit.
                refreshOwnership = currentOwnersSafe && refreshOwnership != false;
            }
            return refreshOwnership == true && eligible(key, original, translated) &&
                refreshOwnership == true && refreshEpoch == epoch();
        }

        /// <summary>Reconcile surviving display leases once for the current effect and eligibility.</summary>
        /// <remarks>The first qualifying lease observes query ownership for this synchronous batch. A later observed ownership refusal prevents further translated writes in that batch, including after reentry. Batch exit discards the observation. Restoring official text does not require translation publication authority.</remarks>
        internal void Refresh()
        {
            if (disposed || refreshing) return;
            refreshing = true;
            try
            {
                refreshEpoch = epoch();
                registry.Reconcile(enabled(), CanRepublish, error => RecordFailure(error, "Refresh"));
            }
            finally { refreshOwnership = null; refreshing = false; }
        }
        /// <summary>Recheck ownership of each installed callback before trusting it for display updates.</summary>
        internal void CheckOwnership()
        {
            // Other setters may legally coexist. Their subsequent values retire a
            // lease; unknown ownership alone does not disable translation queries.
            foreach (var plan in installedPlans) CheckPlan(plan);
        }
        /// <summary>Require exactly one expected callback of each kind with unchanged priority and ordering.</summary>
        /// <param name="plan">Installed native setter or projection callback pair to inspect.</param>
        /// <exception cref="InvalidOperationException">This adapter's required callback or its ordering differs from the installed snapshot.</exception>
        private static void CheckPlan(FontPatchExpectation plan)
        {
            foreach (var kind in new[] { FontPatchKind.Prefix, FontPatchKind.Finalizer })
            {
                var own = FontPatchOwnership.Values(Harmony.GetPatchInfo(plan.Method), kind).Where(p => p.owner == Owner).ToArray();
                if (own.Length != 1 || own[0].PatchMethod != plan.Callback(kind) || own[0].priority != Priority.Normal || own[0].before.Length != 0 || own[0].after.Length != 0 || own[0].wrapTryCatch)
                { var error = new InvalidOperationException("TranslationDisplayOwnCallbackChanged"); error.Data["method"] = plan.Method.ToString(); error.Data["kind"] = kind; error.Data["expected.ownCallbacks"] = 1; error.Data["observed.ownCallbacks"] = own.Length; throw error; }
            }
        }
        /// <summary>Restore leased text first, remove owned callbacks and retain incomplete-cleanup evidence.</summary>
        /// <exception cref="InvalidOperationException">Some recorded callbacks could not be safely removed; their original diagnostic records remain available.</exception>
        public void Dispose()
        {
            if (disposed) return;
            registry.Reconcile(false, eligible, error => RecordFailure(error, "Dispose"));
            disposed = true;
            foreach (var plan in installedPlans.ToArray())
                try { RemovePlan(plan); installedPlans.Remove(plan); }
                catch (Exception error) { error.Data["method"] = plan.Method.ToString(); RecordFailure(error, "Cleanup"); }
            if (installedPlans.Count != 0) throw new InvalidOperationException("TranslationDisplayCleanupIncomplete; original failures recorded");
            if (ReferenceEquals(current, this)) current = null;
        }
        /// <summary>Remove each exact callback only while both owner and live method identity remain verified.</summary>
        /// <param name="plan">Installed method and expected callback identities to relinquish.</param>
        /// <exception cref="InvalidOperationException">An owner or callback changed, or a removed callback is still present on readback.</exception>
        private void RemovePlan(FontPatchExpectation plan)
        {
            foreach (var kind in new[] { FontPatchKind.Prefix, FontPatchKind.Finalizer })
            {
                var callback = plan.Callback(kind)!; var patches = Harmony.GetPatchInfo(plan.Method);
                if (!FontPatchOwnership.Values(patches, kind).Any(p => p.owner == Owner && p.PatchMethod == callback)) continue;
                if (!FontPatchOwnership.MayRemoveCallback(patches, kind, Owner, callback, Priority.Normal)) throw new InvalidOperationException("TranslationDisplayCleanupOwnershipChanged");
                harmony.Unpatch(plan.Method, callback);
                if (FontPatchOwnership.Values(Harmony.GetPatchInfo(plan.Method), kind).Any(p => p.owner == Owner && p.PatchMethod == callback)) throw new InvalidOperationException("TranslationDisplayUnpatchReadback");
            }
        }
    }
}
