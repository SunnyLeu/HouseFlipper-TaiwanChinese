using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HF1TW.Core
{
    /// <summary>Tracks native setter assignments derived from exact query-result string instances.</summary>
    /// <remarks>Unrelated assignments retire their leases, including assignments with identical text but different provenance. Targets are held weakly.</remarks>
    public sealed class TranslationDisplayRegistry
    {
        /// <summary>Identity attached to the exact string returned by an eligible query or its verified projection.</summary>
        internal sealed class Token
        {
            /// <summary>Source key and the two reversible display values for the same observation.</summary>
            internal readonly string Key, Original, Translated;
            /// <summary>Unprojected original and translated inputs used for a fresh eligibility check.</summary>
            internal readonly string ValidationOriginal, ValidationTranslated;
            /// <summary>Indicates which side of the pair was originally published.</summary>
            internal readonly bool IsTranslation;
            /// <summary>An identical reference was attributed to incompatible inputs and cannot confer ownership.</summary>
            internal bool Ambiguous;
            /// <summary>Capture provenance for an unprojected or projected result without altering the observed string.</summary>
            /// <param name="key">Exact key observed in the qualifying query.</param>
            /// <param name="original">Official display value for restoration.</param>
            /// <param name="translated">The translated display value for this observation.</param>
            /// <param name="applied">Whether the translated side was published by the query.</param>
            /// <param name="validationOriginal">Optional unprojected original used to revalidate a projected display result.</param>
            /// <param name="validationTranslated">Optional unprojected translation used in that same validation.</param>
            internal Token(string key, string original, string translated, bool applied, string? validationOriginal = null, string? validationTranslated = null)
            { Key = key; Original = original; Translated = translated; IsTranslation = applied; ValidationOriginal = validationOriginal ?? original; ValidationTranslated = validationTranslated ?? translated; }
        }
        /// <summary>One target still displaying a value derived from a known query.</summary>
        internal sealed class Lease
        {
            /// <summary>Provenance shared with the result registered from the query.</summary>
            internal readonly Token Token;
            /// <summary>Last observed setter readback and corresponding unformatted logical value.</summary>
            internal string Current, Logical;
            /// <summary>An interrupted publication can restore its original but cannot authorize another translation.</summary>
            internal bool RestoreOnly;
            /// <summary>Original setter replay for targets that format their inputs.</summary>
            internal readonly Action<object, string>? Project;
            /// <summary>Create a reversible lease only after checking the setter's value against provenance.</summary>
            /// <param name="token">Provenance of the latest recognized setter assignment.</param>
            /// <param name="current">Actual text object read back after the setter ran.</param>
            /// <param name="project">Native formatting setter replay, or null for a direct text assignment.</param>
            internal Lease(Token token, string current, Action<object, string>? project)
            { Token = token; Current = current; Logical = token.IsTranslation ? token.Translated : token.Original; Project = project; }
        }
        /// <summary>Weakly associate a string object with its query without retaining unused results.</summary>
        private readonly ConditionalWeakTable<string, Token> tokens = new ConditionalWeakTable<string, Token>();
        /// <summary>Track the last eligible setter for each live target.</summary>
        private readonly ConditionalWeakTable<object, Lease> leases = new ConditionalWeakTable<object, Lease>();
        /// <summary>Avoid duplicate weak target registrations across successive leases.</summary>
        private readonly ConditionalWeakTable<object, object> registered = new ConditionalWeakTable<object, object>();
        /// <summary>Enumerate candidates for a refresh without keeping scene objects alive.</summary>
        private readonly List<WeakReference<object>> targets = new List<WeakReference<object>>();
        /// <summary>Native target liveness and scene-membership predicate.</summary>
        private readonly Func<object, bool> alive;
        /// <summary>Read back actual component text after setters and before restoration.</summary>
        private readonly Func<object, string?> read;
        /// <summary>Native direct text setter for unformatted values.</summary>
        private readonly Action<object, string> write;
        /// <summary>Identify a module-owned write to prevent self-observation from revoking its lease.</summary>
        private object? writingTarget;
        /// <summary>Exact string being written to the current target, cleared after the write.</summary>
        private string? writingValue;
        /// <summary>Bind host liveness, value readback and native setter operations for this registry.</summary>
        /// <param name="alive">Determines whether a target still belongs to a live native surface.</param>
        /// <param name="read">Reads the target's current text for identity and write readback.</param>
        /// <param name="write">Assigns a direct string through the target's native text API.</param>
        public TranslationDisplayRegistry(Func<object, bool> alive, Func<object, string?> read, Action<object, string> write)
        { this.alive = alive; this.read = read; this.write = write; }
        /// <summary>Record an eligible query result and return the exact string to publish for this preference.</summary>
        /// <param name="key">Exact key of the qualified lookup.</param>
        /// <param name="original">Official value returned by the native query.</param>
        /// <param name="translated">Prepared replacement for the same query.</param>
        /// <param name="enabled">Whether to publish the translated side now.</param>
        /// <returns>The exact string reference a later setter can use as provenance.</returns>
        public string Register(string key, string original, string translated, bool enabled)
            => RegisterValue(key, original, translated, enabled ? new string(translated.ToCharArray()) : original, enabled, original, translated);
        /// <summary>Record a host transformation, retaining both projected text and unprojected validation inputs.</summary>
        /// <param name="key">Inner query key associated with the verified host projection.</param>
        /// <param name="originalDisplay">Official text after the known host transformation.</param>
        /// <param name="translatedDisplay">Translated text after that transformation.</param>
        /// <param name="originalSource">Unprojected official value to recheck against the snapshot.</param>
        /// <param name="translatedSource">Unprojected replacement to recheck against the snapshot.</param>
        /// <param name="observed">Actual string returned by the original projection.</param>
        /// <param name="enabled">Whether the translation was enabled during the inner query.</param>
        /// <returns>The official or translated display reference registered for later native setter observation.</returns>
        public string RegisterProjected(string key, string originalDisplay, string translatedDisplay, string originalSource, string translatedSource, string observed, bool enabled)
            => RegisterValue(key, originalDisplay, translatedDisplay, enabled ? new string(translatedDisplay.ToCharArray()) : observed, enabled, originalSource, translatedSource);
        /// <summary>Mark conflicting attribution as ambiguous instead of guessing which key owns a string.</summary>
        /// <param name="key">Query key to associate with this reference.</param>
        /// <param name="original">Official text to restore.</param>
        /// <param name="translated">Translated text eligible for publication.</param>
        /// <param name="value">Actual string object being attached to the token table.</param>
        /// <param name="enabled">Whether the returned reference represents a translated result.</param>
        /// <param name="validationOriginal">Unprojected original used to check later eligibility.</param>
        /// <param name="validationTranslated">Unprojected translation used to check later eligibility.</param>
        /// <returns>The same reference passed as the published value; conflicting provenance marks it ambiguous.</returns>
        private string RegisterValue(string key, string original, string translated, string value, bool enabled, string validationOriginal, string validationTranslated)
        {
            if (tokens.TryGetValue(value, out var token))
            { if (token.Key != key || token.Original != original || token.Translated != translated || token.ValidationOriginal != validationOriginal || token.ValidationTranslated != validationTranslated) token.Ambiguous = true; }
            else tokens.Add(value, new Token(key, original, translated, enabled, validationOriginal, validationTranslated));
            return value;
        }
        /// <summary>One native setter call and the exact field and lease observed before it ran.</summary>
        public sealed class WriteScope
        {
            /// <summary>The target, input, provenance and previous owner captured on the main thread.</summary>
            internal readonly object Target;
            internal readonly string? Input, Before;
            internal readonly Lease? Previous;
            internal readonly Token? Provenance;
            /// <summary>Parent invocation, generation and whether this call is the registry's own replay.</summary>
            internal readonly WriteScope? Parent;
            internal readonly long Epoch;
            internal readonly bool Self;
            /// <summary>A nested invocation established newer state on this same target.</summary>
            public bool Superseded { get; internal set; }
            /// <summary>Capture entry evidence without revoking ownership or writing a native field.</summary>
            internal WriteScope(object target, string? input, string? before, Lease? previous, Token? token,
                WriteScope? parent, long epoch, bool self)
            { Target = target; Input = input; Before = before; Previous = previous; Provenance = token; Parent = parent; Epoch = epoch; Self = self; }
        }

        /// <summary>Main-thread setter stack; updates on a different label cannot disqualify this invocation.</summary>
        private WriteScope? active;

        /// <summary>Claim the first callback from a self-write; a reentrant caller is a distinct writer.</summary>
        private bool selfEntered;

        /// <summary>Capture provenance before a native setter, leaving the existing lease available to restoration.</summary>
        /// <returns>Null for a target with neither a token, an existing lease nor an observed writer in progress.</returns>
        public WriteScope? BeginWrite(object target, string? value, long epoch)
        {
            leases.TryGetValue(target, out var lease);
            Token? token = null;
            if (value != null) tokens.TryGetValue(value, out token);
            if (token == null && lease == null)
            {
                var ancestor = active;
                while (ancestor != null && !ReferenceEquals(ancestor.Target, target)) ancestor = ancestor.Parent;
                if (ancestor == null) return null;
            }
            if (!alive(target)) return null;
            bool self = !selfEntered && ReferenceEquals(target, writingTarget) && ReferenceEquals(value, writingValue);
            var scope = new WriteScope(target, value, read(target), lease, token, active, epoch, self);
            if (self) selfEntered = true;
            return active = scope;
        }

        /// <summary>Unwind the matching setter even if the independent adapter readback failed.</summary>
        public void EndWrite(WriteScope scope)
        {
            if (!ReferenceEquals(active, scope)) throw new InvalidOperationException("TranslationDisplaySetterScopeMismatch");
            active = scope.Parent;
        }

        /// <summary>Accept an actual committed assignment, keep an unchanged owner, or retire only a displaced owner.</summary>
        /// <param name="scope">Entry observation belonging to this adapter and target.</param>
        /// <param name="finalInput">Final argument reference, including changes by other callbacks.</param>
        /// <param name="ran">Whether the original method ran.</param>
        /// <param name="error">Original host exception, retained by its caller.</param>
        /// <param name="epoch">Current player/language generation.</param>
        /// <param name="project">Exact numeric native overload and arguments for later restoration.</param>
        /// <param name="formatPublished">The verified formatter established its completed backing-store state.</param>
        /// <returns>Whether a normal completion can reconcile the current target.</returns>
        public bool CompleteWrite(WriteScope scope, string? finalInput, bool ran, Exception? error, long epoch,
            Action<object, string>? project = null, bool formatPublished = false)
        {
            if (!ReferenceEquals(active, scope) || scope.Superseded || !alive(scope.Target)) return false;
            leases.TryGetValue(scope.Target, out var currentLease);
            if (!ReferenceEquals(currentLease, scope.Previous)) return false;
            string? after = read(scope.Target);
            bool changed = !ReferenceEquals(scope.Before, after);
            bool qualified = ran && after != null && ReferenceEquals(finalInput, scope.Input) &&
                (project == null ? ReferenceEquals(after, finalInput) : formatPublished);
            bool normal = error == null && ran;
            // A failure or cancellation before publication may not claim an existing field.
            if (!normal && !changed) qualified = false;
            if (scope.Self && qualified && currentLease != null)
            {
                currentLease.Current = after!; currentLease.Logical = finalInput!;
                if (error != null) currentLease.RestoreOnly = true;
            }
            else if (!scope.Self && qualified && scope.Provenance != null && !scope.Provenance.Ambiguous)
            {
                var next = new Lease(scope.Provenance, after!, project) { RestoreOnly = !normal || scope.Epoch != epoch };
                leases.Remove(scope.Target); leases.Add(scope.Target, next);
                if (!registered.TryGetValue(scope.Target, out _))
                { registered.Add(scope.Target, new object()); targets.Add(new WeakReference<object>(scope.Target)); }
            }
            else if (currentLease != null && (!ReferenceEquals(currentLease.Current, after) ||
                project != null && normal && formatPublished))
                leases.Remove(scope.Target);
            else if (!changed) return false;
            // A language transition may restore the same lease inside a host setter, before
            // that setter has written anything. Its eventual readback can still be proven.
            // A separate nested assignment or loss of ownership instead invalidates the outer claim.
            if (!scope.Self || !qualified || currentLease == null)
                for (var outer = scope.Parent; outer != null; outer = outer.Parent)
                    if (ReferenceEquals(outer.Target, scope.Target)) outer.Superseded = true;
            return !scope.Self && normal;
        }

        /// <summary>Register a completed direct assignment whose field is already observable.</summary>
        public void Observe(object target, string? value) => ObserveCompleted(target, value, null);
        /// <summary>Register a completed numeric assignment with its original native replay.</summary>
        public void ObserveFormatted(object target, string? format, Action<object, string> nativeFormatSetter)
            => ObserveCompleted(target, format, nativeFormatSetter);
        /// <summary>Completed-assignment callers share the same identity and ownership rules as native hooks.</summary>
        private void ObserveCompleted(object target, string? value, Action<object, string>? project)
        {
            var scope = BeginWrite(target, value, 0);
            if (scope == null) return;
            try { CompleteWrite(scope, value, true, null, 0, project, project != null); }
            finally { EndWrite(scope); }
        }
        /// <summary>Refresh all surviving weak targets and return the number changed.</summary>
        /// <param name="enabled">Whether translation may be applied; false requests restoration.</param>
        /// <param name="eligible">Revalidates the key and both unprojected strings before any translation is applied.</param>
        /// <param name="failure">Receives per-target native setter or readback exceptions.</param>
        /// <returns>Number of surviving targets whose owned display state changed.</returns>
        public int Reconcile(bool enabled, Func<string, string, string, bool> eligible, Action<Exception> failure)
        {
            int changed = 0;
            for (int i = targets.Count - 1; i >= 0; --i)
            {
                if (!targets[i].TryGetTarget(out var target) || !alive(target))
                { if (target != null) { leases.Remove(target); registered.Remove(target); } targets.RemoveAt(i); continue; }
                if (!leases.TryGetValue(target, out _)) { registered.Remove(target); targets.RemoveAt(i); continue; }
                if (ReconcileTarget(target, enabled, eligible, failure)) ++changed;
            }
            return changed;
        }
        /// <summary>Restore or apply one leased target only if its current value still matches the owned readback.</summary>
        /// <param name="target">One target observed in a setter or visited in a refresh.</param>
        /// <param name="enabled">Whether to request translated text, subject to current eligibility.</param>
        /// <param name="eligible">Verifies the current key and unprojected source/replacement pair.</param>
        /// <param name="failure">Receives the original failure with target-key and operation context.</param>
        /// <returns>True after a changed, owned value is read back; false on no change, lost ownership or local failure.</returns>
        /// <remarks>When restoring, the saved official text is selected without invoking the publication eligibility callback.</remarks>
        public bool ReconcileTarget(object target, bool enabled, Func<string, string, string, bool> eligible, Action<Exception> failure)
        {
            if (ReferenceEquals(target, writingTarget)) return false;
            if (!alive(target) || !leases.TryGetValue(target, out var lease)) return false;
            try
            {
                if (!ReferenceEquals(read(target), lease.Current)) { leases.Remove(target); return false; }
                string desired = enabled && !lease.RestoreOnly && !lease.Token.Ambiguous && eligible(lease.Token.Key, lease.Token.ValidationOriginal, lease.Token.ValidationTranslated) ? lease.Token.Translated : lease.Token.Original;
                if (string.Equals(desired, lease.Logical, StringComparison.Ordinal)) return false;
                var previousTarget = writingTarget; var previousValue = writingValue; bool previousEntered = selfEntered;
                writingTarget = target; writingValue = desired; selfEntered = false;
                bool observedSetter;
                try { (lease.Project ?? write)(target, desired); observedSetter = selfEntered; }
                finally { writingTarget = previousTarget; writingValue = previousValue; selfEntered = previousEntered; }
                if (!leases.TryGetValue(target, out var after) || !ReferenceEquals(after, lease)) return false;
                // The observed native setter may have been skipped. Only its actual commit
                // can advance a formatted lease, whose marker is not the input string.
                if (observedSetter && !ReferenceEquals(lease.Logical, desired)) return false;
                string? observed = read(target);
                if (!observedSetter && lease.Project != null && ReferenceEquals(observed, lease.Current)) return false;
                if (observed == null || lease.Project == null && !ReferenceEquals(observed, desired))
                { leases.Remove(target); throw new InvalidOperationException("TranslationDisplayWriteReadback"); }
                lease.Current = observed; lease.Logical = desired; return true;
            }
            catch (Exception error)
            {
                error.Data["feature"] = "TranslationDisplayRestore"; error.Data["key"] = lease.Token.Key;
                error.Data["enabled"] = enabled; error.Data["condition"] = "owned display value, setter and readback";
                failure(error); return false;
            }
        }
    }
}
