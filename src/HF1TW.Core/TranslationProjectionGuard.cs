using System;
using System.Text.RegularExpressions;

namespace HF1TW.Core
{
    /// <summary>Qualifies the host newline projection against its escaped pattern and options.</summary>
    /// <remarks>After the initial observation, the helper must retain the same Regex instance until explicit resume.</remarks>
    public sealed class TranslationProjectionGuard
    {
        /// <summary>Exact escaped pattern stored in the verified display helper's Regex.</summary>
        public const string Pattern = @"\r\n?|\n";
        /// <summary>Reference first observed with the expected pattern and options during this lifetime.</summary>
        private Regex? verified;
        /// <summary>False until the projected display path loses its verified regular expression.</summary>
        public bool Blocked { get; private set; }
        /// <summary>Number of rejected projection attempts, including calls after the first fault.</summary>
        public long RejectedCalls { get; private set; }
        /// <summary>Bind or recheck the Regex for this lifetime. Return a diagnostic on the initial rejection.</summary>
        /// <param name="observed">Current Regex instance obtained from the verified host field.</param>
        /// <param name="failure">Receives the initial mismatch with expected and observed properties; null for a valid or already blocked observation.</param>
        /// <returns>True when the helper retains the reviewed behavior and its bound object identity.</returns>
        public bool Observe(Regex? observed, out Exception? failure)
        {
            failure = null;
            if (Blocked) { ++RejectedCalls; return false; }
            if (verified == null && observed != null && observed.ToString() == Pattern && observed.Options == RegexOptions.None)
            { verified = observed; return true; }
            if (verified != null && ReferenceEquals(verified, observed)) return true;
            failure = new InvalidOperationException("TranslationDisplayProjectionRegexChanged");
            failure.Data["condition"] = verified == null ? "reviewed regex pattern and options" : "same verified regex reference";
            failure.Data["expected.pattern"] = Pattern;
            failure.Data["observed.pattern"] = observed?.ToString() ?? "null";
            failure.Data["expected.options"] = RegexOptions.None;
            failure.Data["observed.options"] = observed == null ? "unknown" : observed.Options.ToString();
            failure.Data["outcome"] = "Projection unavailable; qualified translation queries and other display setters preserved";
            Reject(); return false;
        }
        /// <summary>Invalidate this projection while retaining ordinary query and text setter behavior.</summary>
        public void Reject() { Blocked = true; ++RejectedCalls; }
        /// <summary>Allow fresh binding after explicit resume while retaining the cumulative rejection count.</summary>
        public void Resume() { verified = null; Blocked = false; }
    }
}
