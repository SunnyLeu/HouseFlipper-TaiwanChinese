using System;
using System.Diagnostics;
using System.Globalization;
using HF1TW.Core;

namespace HF1TW.Plugin
{
    // Startup/explicit initialization only. Never called by per-character hooks.
    /// <summary>Reports duration of each observed startup stage and total elapsed time through the component's local logger.</summary>
    internal sealed class StartupTiming : IDisposable
    {
        /// <summary>Monotonic timer shared by all stages of this component initialization.</summary>
        private readonly Stopwatch clock = Stopwatch.StartNew();
        /// <summary>Local status sink; logger errors are recorded without failing the caller's stage.</summary>
        private readonly Action<string> log;
        /// <summary>Component label and per-initialization identifier used to join timing records.</summary>
        private readonly string component, session = Guid.NewGuid().ToString("N");
        /// <summary>Starting wall-clock time in UTC for correlating with external session logs.</summary>
        private readonly string utc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        /// <summary>Current process identity when available, or explicit unknown values.</summary>
        private string process = "processId=unknown processStartUtc=unknown";
        /// <summary>Name of the operation whose elapsed time will be reported at the next transition.</summary>
        private string stage = "Begin";
        /// <summary>Elapsed milliseconds recorded at the preceding transition.</summary>
        private long previous;
        /// <summary>Caps normal timing messages independently of raw errors.</summary>
        private int emitted;
        /// <summary>Starts a component session and observes its process identity without making startup depend on it.</summary>
        /// <param name="component">Feature name attached to each initialization timing record.</param>
        /// <param name="log">Local sink for the component's state and diagnostic messages.</param>
        internal StartupTiming(string component, Action<string> log)
        {
            this.component = component; this.log = log;
            try { using (var current = Process.GetCurrentProcess()) process = "processId=" + current.Id + " processStartUtc=" + current.StartTime.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "StartupTiming.ProcessIdentity"); }
        }
        /// <summary>Finishes the preceding stage and records its measured duration plus the session total.</summary>
        /// <param name="next">Name of the stage that begins after recording elapsed time.</param>
        internal void Stage(string next)
        {
            long elapsed = clock.ElapsedMilliseconds;
            if (emitted++ < 32)
                try { log("[HF1TW.Startup] component=" + component + " session=" + session + " " + process + " utc=" + utc + " stage=" + stage + " next=" + next + " stageMs=" + (elapsed - previous).ToString(CultureInfo.InvariantCulture) + " totalMs=" + elapsed.ToString(CultureInfo.InvariantCulture) + " cause=UNCONFIRMED"); }
                catch (Exception error) { DebugSafeException.ReportLocal(error, "StartupTiming.Logger component=" + component + " stage=" + stage); }
            previous = elapsed; stage = next;
        }
        /// <summary>Emits the final transition and stops the monotonic clock.</summary>
        public void Dispose() { Stage("End"); clock.Stop(); }
    }
}
