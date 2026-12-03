using System;
using System.Threading;

namespace HF1TW.Core
{
    /// <summary>Observed host language paired with a generation that changes on language or preference writes.</summary>
    public sealed class LanguageSnapshot
    {
        /// <summary>Exact language name and locale code reported by the game.</summary>
        public const string TaiwanName = "Chinese Traditional", TaiwanCode = "zh-TW";
        /// <summary>Exact getter values, including null when no reliable observation is available.</summary>
        public readonly string? Name, Code;
        /// <summary>Generation in which the two values were read.</summary>
        public readonly long Epoch;
        /// <summary>Capture both host identifiers without normalizing or guessing a language.</summary>
        /// <param name="name">Host language name, or null when the observation is incomplete.</param>
        /// <param name="code">Host locale code from the same observation.</param>
        /// <param name="epoch">Runtime generation spanning both getter reads.</param>
        public LanguageSnapshot(string? name, string? code, long epoch) { Name = name; Code = code; Epoch = epoch; }
        /// <summary>Both identifiers must select Taiwan Chinese before substituting text.</summary>
        public bool IsTaiwan => Name == TaiwanName && Code == TaiwanCode;
        /// <summary>Reject an intervening transition even if the player switched away and back.</summary>
        /// <param name="other">Language observation made after the original host query.</param>
        /// <returns>True only if both samples identify Taiwan Chinese in the same generation.</returns>
        public bool Same(LanguageSnapshot other) => IsTaiwan && other.IsTaiwan && Epoch == other.Epoch;
    }

    /// <summary>Latches the first fault for one feature and the acknowledgement state of its notice.</summary>
    public sealed class RuntimeHealth
    {
        /// <summary>Published after the reason is recorded; a nonzero value remains latched.</summary>
        private int failed;
        /// <summary>One-time claim preventing repeat reporting of the same first fault.</summary>
        private int logged;
        /// <summary>Tracks acknowledgement of this particular feature's pending notice.</summary>
        private int acknowledged;
        /// <summary>Serializes the first reason and publication of the failed flag.</summary>
        private readonly object failureLock = new object();
        /// <summary>Whether this instance participates in fault and notification handling.</summary>
        public bool Enabled { get; }
        /// <summary>First failure reason; later faults retain their own diagnostic records.</summary>
        public string Reason { get; private set; } = "";
        /// <summary>Read the published failure latch across callback threads.</summary>
        public bool Healthy => Volatile.Read(ref failed) == 0;
        /// <summary>True until an enabled failed feature receives acknowledgement.</summary>
        public bool PendingNotification => Enabled && !Healthy && Volatile.Read(ref acknowledged) == 0;
        /// <summary>Construct independent health state for a feature or its notification channel.</summary>
        /// <param name="enabled">Whether this health channel participates in fault tracking and notices.</param>
        public RuntimeHealth(bool enabled) { Enabled = enabled; }
        /// <summary>Record the first failure atomically and return true only for the transition.</summary>
        /// <param name="reason">Specific stage or condition responsible for the first fault.</param>
        /// <returns>True when this call first transitioned the enabled feature to failed.</returns>
        public bool Fail(string reason)
        {
            lock (failureLock)
            {
                if (!Enabled || failed != 0) return false;
                Reason = reason;
                Volatile.Write(ref failed, 1);
                return true;
            }
        }
        /// <summary>Claim a failed enabled feature's first summary log exactly once.</summary>
        /// <returns>True once for an enabled failed feature when its first status record is claimed.</returns>
        public bool TakeLog() => Enabled && !Healthy && Interlocked.CompareExchange(ref logged, 1, 0) == 0;
        /// <summary>Acknowledge only an already pending fault.</summary>
        public void MarkAcknowledged() { if (PendingNotification) Interlocked.Exchange(ref acknowledged, 1); }
    }

    /// <summary>Allows one initializer to enter even when host callbacks overlap.</summary>
    public sealed class InitializationGate
    {
        /// <summary>Nonzero after the first caller has acquired initialization.</summary>
        private int initialized;
        /// <summary>Return true exactly once without blocking later callers.</summary>
        /// <returns>True only for the first caller to acquire this initializer.</returns>
        public bool TryEnter() => Interlocked.CompareExchange(ref initialized, 1, 0) == 0;
    }
}
