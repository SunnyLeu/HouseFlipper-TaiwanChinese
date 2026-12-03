using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using BepInEx.Logging;
using HF1TW.Core;

namespace HF1TW.Plugin
{
    /// <summary>Route normal messages to BepInEx and coalesce native entry drains without waiting for disk I/O.</summary>
    internal static class NativeLogDelivery
    {
        /// <summary>The product uses one drain owner across all plugin log sources.</summary>
        private static readonly DiskDrain drain = new DiskDrain(ThreadPool.QueueUserWorkItem);

        /// <summary>Publish through the normal, filtered listener route before requesting any managed flush.</summary>
        internal static void Write(ManualLogSource source, string line)
        {
            try { source.LogMessage(line); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Plugin.Log attempted=" + line); return; }
            // An entry drain can finish before the last return is written. Register
            // both sides with the same nonblocking worker; the next entry, a timer,
            // and a Unity quit callback are not prerequisites for a completion drain.
            if (!line.StartsWith("[HF1TW.Font] status=NativeFaceBoundary phase=", StringComparison.Ordinal)) return;
            try { RequestDiskFlush(); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "NativeTrace.QueueDiskFlush"); }
        }

        /// <summary>Bind optional disk-listener members separately; failure leaves ordinary logging usable.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RequestDiskFlush()
        {
            var writers = Logger.Listeners.OfType<DiskLogListener>().Where(d => (d.DisplayedLogLevel & LogLevel.Message) != 0 && d.LogWriter != null).Select(d => d.LogWriter).ToArray();
            if (writers.Length != 0) drain.Request(writers);
        }

        /// <summary>One owner drains snapshots of the requested writers. New entries can register the
        /// same writer again as soon as its previous snapshot is detached.</summary>
        internal sealed class DiskDrain
        {
            /// <summary>Protects both the pending batch and ownership transfer, never a disk operation.</summary>
            private readonly object gate = new object();
            /// <summary>Listener writers requested since the previous snapshot was removed.</summary>
            private readonly HashSet<TextWriter> pending = new HashSet<TextWriter>();
            /// <summary>Asynchronous work-item submission, using the host ThreadPool in production.</summary>
            private readonly Func<WaitCallback, bool> schedule;
            /// <summary>True from successful acquisition until an empty batch is observed under the same lock.</summary>
            private bool running;

            /// <summary>Use the supplied asynchronous scheduler only when acquiring idle ownership.</summary>
            internal DiskDrain(Func<WaitCallback, bool> schedule) { this.schedule = schedule; }

            /// <summary>Register writers that have received the entry. Scheduling rejection is
            /// reported to the caller and releases ownership for a later independent request.</summary>
            internal void Request(TextWriter[] writers)
            {
                lock (gate)
                {
                    foreach (var writer in writers) pending.Add(writer);
                    if (running || pending.Count == 0) return;
                    running = true;
                    try
                    {
                        if (!schedule(Drain)) throw new InvalidOperationException("NativeTrace.DiskFlushQueueRejected");
                    }
                    catch { running = false; pending.Clear(); throw; }
                }
            }

            /// <summary>Release ownership atomically with the final empty check. No listener I/O
            /// runs under the registration lock; an individual failure does not skip other sinks.</summary>
            private void Drain(object? state)
            {
                while (true)
                {
                    TextWriter[] batch;
                    lock (gate)
                    {
                        if (pending.Count == 0) { running = false; return; }
                        batch = pending.ToArray();
                        pending.Clear();
                    }
                    foreach (var writer in batch)
                    {
                        try { writer.Flush(); }
                        catch (Exception error) { DebugSafeException.ReportLocal(error, "NativeTrace.DiskFlush", Console.Error.WriteLine); }
                    }
                }
            }
        }
    }
}
