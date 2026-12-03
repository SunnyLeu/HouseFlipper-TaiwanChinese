using System;
using System.Threading;

namespace HF1TW.Core
{
    /// <summary>Preserves original failures in the configured local sink or standard error.</summary>
    public static class DebugSafeException
    {
        /// <summary>Optional host logger. Standard error is used if it is unavailable or delivery fails.</summary>
        public static Action<object>? LocalSink { get; set; }
        /// <summary>Original exception retained when its normal formatting or delivery failed.</summary>
        public static Exception? LastUndelivered { get; private set; }
        /// <summary>Most recent secondary formatter, sink or fallback error.</summary>
        public static Exception? LastDeliveryFailure { get; private set; }
        /// <summary>Count independent failures of the diagnostic path across threads.</summary>
        private static long localDeliveryFailures;
        /// <summary>Read the diagnostic failure total without tearing a 64-bit counter.</summary>
        public static long LocalDeliveryFailures => Interlocked.Read(ref localDeliveryFailures);
        /// <summary>Break same-thread logger recursion by routing nested failures to standard error.</summary>
        [ThreadStatic] private static bool reportingLocal;

        /// <summary>Render the original exception and its context using the shared full-detail formatter.</summary>
        /// <param name="exception">Original failure whose causes and data are to be preserved.</param>
        /// <param name="context">Capture stage and any available object or path identity.</param>
        /// <returns>Local multiline record containing the captured exception graph.</returns>
        public static string FormatLocal(Exception exception, string context) =>
            HF1TW.Diagnostics.ExceptionText.Format(exception, context);

        // A successful call means a sink accepted text, not that a disk listener flushed it.
        /// <summary>Submit original diagnostics and preserve caller location. A true result records acceptance by a sink.</summary>
        /// <param name="exception">Original failure to deliver to the local diagnostic channel.</param>
        /// <param name="context">Feature, operation and observed values known at the capture site.</param>
        /// <param name="sink">Optional receiver for this record; otherwise use the configured host logger or standard error.</param>
        /// <param name="member">Caller member supplied by the compiler unless overridden.</param>
        /// <param name="file">Caller source document supplied by the compiler unless overridden.</param>
        /// <param name="line">One-based caller line when available.</param>
        /// <returns>True if the sink or standard-error fallback accepted the record; false if delivery failed on both paths.</returns>
        /// <remarks>Recursive reporting uses standard error. Formatting or sink failures retain the undelivered exception and the secondary failure for inspection.</remarks>
        public static bool ReportLocal(Exception exception, string context, Action<object>? sink = null,
            [System.Runtime.CompilerServices.CallerMemberName] string member = "unknown",
            [System.Runtime.CompilerServices.CallerFilePath] string file = "unknown",
            [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            context += " captureMember=" + member + " captureFile=" + file + " captureLine=" + line;
            string original;
            try { original = FormatLocal(exception, context); }
            catch (Exception formatting)
            {
                LastUndelivered = exception; LastDeliveryFailure = formatting;
                Interlocked.Increment(ref localDeliveryFailures);
                original = "[HF1TW.Failure] formatting incomplete; original=" + exception.GetType().FullName + " context=" + context;
            }
            bool prior = reportingLocal; reportingLocal = true;
            try
            {
                try
                {
                    var writer = sink ?? LocalSink;
                    if (writer != null && !prior) writer(original); else Console.Error.WriteLine(original);
                    return true;
                }
                catch (Exception delivery)
                {
                    LastUndelivered = exception; LastDeliveryFailure = delivery;
                    Interlocked.Increment(ref localDeliveryFailures);
                    try { Console.Error.WriteLine(original); Console.Error.WriteLine(FormatLocal(delivery, "LoggerFailure " + context)); return true; }
                    catch (Exception fallback) { LastDeliveryFailure = fallback; Interlocked.Increment(ref localDeliveryFailures); return false; }
                }
            }
            finally { reportingLocal = prior; }
        }

    }
}
