using System;
using System.Diagnostics;
using System.Threading;
using HF1TW.Core;

namespace HF1TW.Plugin
{
    /// <summary>Observes low-frequency TextCore and private resource boundaries using the existing session sink.
    /// A returned metric or an unmatched entry is evidence about that call only.</summary>
    internal sealed class FontNativeTrace
    {
        /// <summary>Process-lifetime counters distinguish a single call pair and the order of individual records.</summary>
        private static long nextCall, nextSequence;
        /// <summary>Nested observed operations on the writer thread, including any actual synchronous reentry.</summary>
        [ThreadStatic] private static int depth;
        /// <summary>Actual runtime session recipient and immutable pre-operation context.</summary>
        private readonly FontDiagnostics diagnostics;
        /// <summary>Caller-supplied source, request and resource state captured outside the logger.</summary>
        private readonly string context;

        /// <summary>Capture managed source and operation state before crossing a native boundary.</summary>
        internal FontNativeTrace(FontDiagnostics diagnostics, string context)
        { this.diagnostics = diagnostics; this.context = context; }

        /// <summary>Execute the actual operation once. Preserve the original exception; an unmanaged
        /// process termination can leave just the Enter record. Result formatting is diagnostic-only.</summary>
        internal T Call<T>(string method, Func<T> operation, Func<T, string> describe, Func<T, bool>? accepted = null)
        {
            long call = Interlocked.Increment(ref nextCall);
            depth++;
            try
            {
                Emit(call, method, "Enter", "");
                T value;
                try { value = operation(); }
                catch (Exception error) { Emit(call, method, "Threw", error.GetType().FullName + ":" + error.Message); throw; }
                try { Emit(call, method, accepted == null || accepted(value) ? "Returned" : "Rejected", describe(value)); }
                catch (Exception error) { DebugSafeException.ReportLocal(error, "NativeTrace.ResultFormatting"); }
                return value;
            }
            finally { depth--; }
        }

        /// <summary>Attach monotonic sequence and timing without touching the native engine or scene.</summary>
        private void Emit(long call, string method, string phase, string observed)
        {
            try
            {
                diagnostics.NativeBoundary("phase=" + phase + " call=" + call + " seq=" + Interlocked.Increment(ref nextSequence) +
                    " ticks=" + Stopwatch.GetTimestamp() + " utc=" + DateTime.UtcNow.ToString("o") +
                    " thread=" + Thread.CurrentThread.ManagedThreadId + " traceDepth=" + depth + " method=" + method +
                    " " + context + " observed=" + observed);
            }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "NativeTrace.Delivery"); }
        }
    }
}
