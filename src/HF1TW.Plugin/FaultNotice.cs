using System;
using System.Collections.Concurrent;
using System.Threading;
using HF1TW.Core;

namespace HF1TW.Plugin
{
    /// <summary>Lifecycle observations from the dialog worker. Only a confirmed native acknowledgement consumes a pending notice.</summary>
    internal enum FaultNoticeState
    {
        /// <summary>No native warning has been scheduled.</summary>
        Idle,
        /// <summary>The background worker has been requested; window creation has not been observed.</summary>
        Queued,
        /// <summary>The worker confirmed the owned warning handle, independently of pixel visibility.</summary>
        DialogCreated,
        /// <summary>Native confirmation completed while the warning was still applicable.</summary>
        Acknowledged,
        /// <summary>Creation, delivery or observation failed and full diagnostics remain available.</summary>
        Failed,
        /// <summary>The warning was withdrawn during language departure or teardown.</summary>
        Cancelled
    }

    // Unity callbacks only queue immutable text and consume managed results. Native
    // modality, window ownership and cancellation live entirely on the UI worker.
    /// <summary>Runs the player warning on a cancellable worker and tracks its actual native outcome separately from Unity.</summary>
    /// <remarks>All native dialog work runs on the worker thread. Unity observes state transitions; a worker acknowledgement is distinct from verified screen visibility.</remarks>
    internal sealed class FaultNotice : IDisposable
    {
        /// <summary>Receives local status messages on the Unity thread.</summary>
        private readonly Action<string>? diagnostic;
        /// <summary>The platform boundary for creating, observing and closing this worker's window.</summary>
        private readonly IFaultDialogApi api;
        /// <summary>Selects the localized warning for the affected feature.</summary>
        private readonly bool fontFailure, workshopFailure;
        /// <summary>Carries native lifecycle events to the Unity thread in publication order.</summary>
        private readonly ConcurrentQueue<FaultNoticeState> events = new ConcurrentQueue<FaultNoticeState>();
        /// <summary>Carries native diagnostics independently of acknowledgement.</summary>
        private readonly ConcurrentQueue<string> details = new ConcurrentQueue<string>();
        /// <summary>Serializes cancellation-source replacement and disposal without waiting for native UI.</summary>
        private readonly object lifetime = new object();
        /// <summary>Non-null while the worker may still have a native window.</summary>
        private CancellationTokenSource? cancellation;
        /// <summary>Interlocked states enforce one notification per fault and suppress late acknowledgement after cancellation.</summary>
        private int attempted, disposed, suppressed, state;
        /// <summary>Returns the latest worker outcome already consumed by the Unity thread.</summary>
        internal FaultNoticeState State => (FaultNoticeState)Volatile.Read(ref state);
        /// <summary>Indicates whether the worker has events or diagnostic details awaiting delivery.</summary>
        internal bool NeedsPolling => !events.IsEmpty || !details.IsEmpty;
        /// <summary>True only after a launch attempt and disposal of its cancellation source.</summary>
        internal bool WorkerCompleted { get { lock (lifetime) return attempted != 0 && cancellation == null; } }

        /// <summary>Constructs a warning without opening a window or changing Unity input.</summary>
        /// <param name="diagnostic">Sink for worker state transitions and original local failures.</param>
        /// <param name="fontFailure">Whether to present the localized warning about the font capability.</param>
        /// <param name="api">Windows dialog operations used by the notification worker.</param>
        /// <param name="workshopFailure">Whether the notification concerns a failed workshop UI operation.</param>
        /// <remarks>All native dialog work runs on the worker thread. Unity observes state transitions; a worker acknowledgement is distinct from verified screen visibility.</remarks>
        internal FaultNotice(Action<string>? diagnostic = null, bool fontFailure = false,
            IFaultDialogApi? api = null, bool workshopFailure = false)
        { this.diagnostic = diagnostic; this.fontFailure = fontFailure; this.workshopFailure = workshopFailure; this.api = api ?? new WindowsFaultDialogApi(); }

        /// <summary>Takes an immutable snapshot of localized text before handing it to the worker.</summary>
        /// <returns>Localized immutable title and body chosen for the failed capability.</returns>
        private FaultDialogMessage Message()
        {
            string title = HF1TW.Core.PlayerText.Get("FaultTitle");
            string body = PlayerText.Get(workshopFailure ? "FaultWorkshop" : fontFailure ? "FaultFont" : "FaultTranslation")
                + PlayerText.Get("FaultClose");
            return new FaultDialogMessage(title, body);
        }

        /// <summary>Emits an observation without allowing a failing status sink to corrupt notice state.</summary>
        /// <param name="code">Machine-readable diagnostic or rejection code.</param>
        private void Diagnostic(string code)
        {
            try { diagnostic?.Invoke(code); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "FaultNotice.Diagnostic"); }
        }
        /// <summary>Transfers an observation from the native worker to the main thread.</summary>
        /// <param name="value">Worker state to publish for the foreground coordinator.</param>
        private void Publish(FaultNoticeState value) => events.Enqueue(value);
        /// <summary>Delivers queued events and acknowledges a still-applicable fault only after the native result.</summary>
        /// <param name="health">Health state holding the pending failure and acknowledgement.</param>
        public void Poll(RuntimeHealth health)
        {
            while (details.TryDequeue(out var code)) Diagnostic("Native" + code);
            while (events.TryDequeue(out var value))
            {
                if (value == FaultNoticeState.Acknowledged && (Volatile.Read(ref disposed) != 0 || Volatile.Read(ref suppressed) != 0)) value = FaultNoticeState.Cancelled;
                Volatile.Write(ref state, (int)value);
                if (value == FaultNoticeState.Acknowledged) health.MarkAcknowledged();
                Diagnostic("Native" + value);
            }
        }
        /// <summary>Schedules the worker once for an eligible pending fault; language departure cancels an existing notice.</summary>
        /// <param name="health">Health state holding the pending failure and acknowledgement.</param>
        /// <param name="eligible">Whether a pending notice may be delivered at this observation.</param>
        /// <remarks>Only a pending, eligible failure may start the worker. Subsequent updates poll the same notification rather than displaying additional windows.</remarks>
        public void Update(RuntimeHealth health, bool eligible = true)
        {
            if (!eligible && Volatile.Read(ref attempted) != 0) { Volatile.Write(ref suppressed, 1); Cancel(); }
            Poll(health);
            if (!eligible || Volatile.Read(ref disposed) != 0 || !health.PendingNotification || Interlocked.CompareExchange(ref attempted, 1, 0) != 0) return;
            var message = Message();
            lock (lifetime)
            {
                if (disposed != 0) return;
                cancellation = new CancellationTokenSource();
                var token = cancellation.Token;
                Publish(FaultNoticeState.Queued);
                try
                {
                    new Thread(() => Run(message, token)) { IsBackground = true, Name = "HF1TW Fault Notice" }.Start();
                }
                catch (Exception error)
                {
                    DebugSafeException.ReportLocal(error, "FaultNotice.WorkerStart");
                    cancellation.Dispose(); cancellation = null; Publish(FaultNoticeState.Failed);
                }
            }
            Poll(health);
        }
        /// <summary>Owns the native dialog and its cancellation source until success, cancellation or recorded failure.</summary>
        /// <param name="message">Immutable localized dialog text captured before the worker started.</param>
        /// <param name="token">Cancellation signal for the warning worker.</param>
        private void Run(FaultDialogMessage message, CancellationToken token)
        {
            try { Publish(NativeFaultDialog.Show(api, message, token, () => Publish(FaultNoticeState.DialogCreated), code => details.Enqueue(code))); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { Publish(FaultNoticeState.Cancelled); }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "FaultNotice.NativeShow"); Publish(FaultNoticeState.Failed); }
            finally { lock (lifetime) { cancellation!.Dispose(); cancellation = null; } }
        }
        /// <summary>Requests cancellation without synchronously sending messages to a native window.</summary>
        private void Cancel()
        {
            lock (lifetime)
            {
                if (cancellation == null || cancellation.IsCancellationRequested) return;
                Diagnostic("NativeCloseRequested");
                try { cancellation.Cancel(); }
                catch (Exception error) { DebugSafeException.ReportLocal(error, "FaultNotice.Cancel"); }
            }
        }
        /// <summary>Suppresses future delivery and requests closure of a pending owned window.</summary>
        /// <remarks>Requests cancellation and leaves worker completion observable without blocking the game thread on player input.</remarks>
        public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) == 0) { Cancel(); Diagnostic("NativeDisposed"); } }

    }
}
