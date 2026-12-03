using System.Collections.Concurrent;
using System.ComponentModel;
using HF1TW.Core;
using HF1TW.Plugin;

// SYNTHETIC TEST ONLY: real coordinator/worker/close logic, replaced Win32 calls.
// Confirm() is a test surrogate, never evidence that a human saw a game screen.
/// <summary>Models creation, acknowledgement, cancellation and failures on an isolated notice worker using controlled handles and signals.</summary>
internal sealed class SyntheticFaultDialogApi : IFaultDialogApi, IDisposable
{
    /// <summary>Synchronization points for entering Show, permitting creation, observing creation and returning an answer.</summary>
    internal readonly ManualResetEventSlim Entered = new(), PermitCreate = new(true), Created = new(), Answer = new();
    /// <summary>Last message passed through the real notice worker into the synthetic API.</summary>
    internal FaultDialogMessage? Message;
    /// <summary>Installed hook delegate that the synthetic dialog can call during creation.</summary>
    internal FaultDialogHook? Hook;
    /// <summary>Counters and thread observations used to verify bounded discovery, cleanup and retry behavior.</summary>
    internal int Shows, Closes, Removes, WorkerThread, NextCalls, Finds, Visible, CloseFailuresRemaining;
    /// <summary>Inject missing window creation or hook availability and record whether the worker was a background thread.</summary>
    internal bool Background, SkipCreation, HookUnavailable, NullHook;
    /// <summary>Synthetic modal result used to distinguish acknowledgement from cancellation.</summary>
    internal int Result = 1;
    /// <summary>Select the native API operation that should raise the controlled failure.</summary>
    internal string? FailAt;
    /// <summary>Original injected exception and its nested I/O cause, retained in published diagnostics.</summary>
    internal Exception Error = new InvalidOperationException("SYNTHETIC native window failure", new IOException("SYNTHETIC original native cause"));
    /// <summary>Record the exact synthetic window handle targeted by the close request.</summary>
    internal IntPtr ClosedWindow;
    /// <summary>Return the controlled native thread ID while recording the worker context.</summary>
    /// <returns>The fixed fixture thread ID; the managed worker identity is recorded independently.</returns>
    public uint ThreadId() { WorkerThread = Environment.CurrentManagedThreadId; Background = Thread.CurrentThread.IsBackground; return 77; }
    /// <summary>Capture the hook or simulate an installation failure or an unavailable handle.</summary>
    /// <param name="callback">Callback registered to observe creation of the isolated notice window.</param>
    /// <param name="thread">Thread identifier to which the hook must be confined.</param>
    /// <returns>The configured synthetic handle or zero, unless installation is configured to throw.</returns>
    public IntPtr Install(FaultDialogHook callback, uint thread)
    { if (FailAt == "Install" || HookUnavailable) throw Error; if (NullHook) return IntPtr.Zero; Hook = callback; return new IntPtr(23); }
    /// <summary>Count hook-chain forwarding and return a controlled result.</summary>
    /// <param name="code">Hook-chain notification code to forward.</param>
    /// <param name="window">Window parameter carried by the hook notification.</param>
    /// <param name="data">Original notification data passed to the next handler.</param>
    /// <returns>The controlled forwarding result after recording the call.</returns>
    public IntPtr Next(int code, IntPtr window, IntPtr data)
    { NextCalls++; if (FailAt == "Next") throw Error; return new IntPtr(29); }
    /// <summary>Count hook release attempts and optionally inject the configured removal failure.</summary>
    /// <param name="hook">Registration handle owned by the dialog worker.</param>
    public void Remove(IntPtr hook) { Removes++; if (FailAt == "Remove") throw Error; }
    /// <summary>Report the synthetic dialog handle only when window discovery is eligible.</summary>
    /// <param name="thread">Worker thread whose dialog is being located.</param>
    /// <returns>The matching window handle or zero when no such dialog is visible.</returns>
    public IntPtr Find(uint thread)
    { Interlocked.Increment(ref Finds); if (FailAt == "Find") throw Error; return Volatile.Read(ref Visible) != 0 ? new IntPtr(101) : IntPtr.Zero; }
    /// <summary>Recognize only the expected synthetic handle on the designated worker thread.</summary>
    /// <param name="window">Candidate handle reported by discovery.</param>
    /// <param name="thread">Expected owner thread of the fault notice.</param>
    /// <returns>True only when the candidate is the worker's live dialog.</returns>
    public bool IsDialog(IntPtr window, uint thread) => thread == 77 && window == new IntPtr(101) && Volatile.Read(ref Visible) != 0;
    /// <summary>Simulate modal creation, notification and completion using the fixture signals.</summary>
    /// <param name="message">Title, body and options for the scoped fault notice.</param>
    /// <returns>The configured message-box result after the fixture releases the modal wait.</returns>
    public int Show(FaultDialogMessage message)
    {
        Interlocked.Increment(ref Shows); Message = message; Entered.Set();
        if (FailAt == "Show") throw Error;
        NativeNoticeTests.Wait(PermitCreate, "creation gate");
        Hook?.Invoke(-1, new IntPtr(999), IntPtr.Zero);
        if (!SkipCreation) { Volatile.Write(ref Visible, 1); Hook?.Invoke(5, new IntPtr(101), IntPtr.Zero); }
        Created.Set();
        if (FailAt == nameof(Close) && !Answer.Wait(1200)) throw new TimeoutException("SYNTHETIC permanent native close failure; recovery NOT_VERIFIED; no Confirm used");
        NativeNoticeTests.Wait(Answer, "synthetic user answer");
        Volatile.Write(ref Visible, 0); Hook?.Invoke(4, new IntPtr(101), IntPtr.Zero);
        return Result;
    }
    /// <summary>Record a scoped close request and allow cancellation or failure to be observed.</summary>
    /// <param name="window">Owned dialog to close through the configured cancellation path.</param>
    /// <param name="thread">Thread identity that must own the dialog.</param>
    public void Close(IntPtr window, uint thread)
    { NativeNoticeTests.Check(thread == 77, "close retains owned worker identity"); Interlocked.Increment(ref Closes); ClosedWindow = window; if (FailAt == nameof(Close) || Interlocked.Decrement(ref CloseFailuresRemaining) >= 0) throw Error; Answer.Set(); }
    /// <summary>Unblock the simulated user acknowledgement without feeding a console command.</summary>
    internal void Confirm() => Answer.Set();
    /// <summary>Release any synthetic creation and answer waiters before tearing down the fixture.</summary>
    public void Dispose() { PermitCreate.Set(); Answer.Set(); }
}

/// <summary>Exercises the real notice coordinator using controlled APIs and scoped Windows dialog probes.</summary>
internal static class NativeNoticeTests
{
    // Opt-in isolated Windows probe, invoked by the external offline harness only.
    // Every dialog is cancelled by this probe. No human acknowledgement or game
    // visibility is inferred, and no game assembly is loaded or process started.
    /// <summary>Exercise the isolated native notice API and verify that automated cancellation is distinguished from acknowledgement.</summary>
    /// <returns>Recorded native creation, closure, hook and diagnostic observations for both worker configurations.</returns>
    /// <exception cref="PlatformNotSupportedException">The probe requires Windows.</exception>
    /// <exception cref="InvalidOperationException">The observed worker, dialog or cleanup state violates the probe contract.</exception>
    internal static object WindowsApiProbe()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("NATIVE_API_NOT_EXECUTED");
        var rows = new List<object>();
        foreach (bool rejectHook in new[] { false, true })
        {
            using var cancellation = new CancellationTokenSource();
            using var created = new ManualResetEventSlim();
            using var completed = new ManualResetEventSlim();
            var errors = new ConcurrentQueue<string>();
            var old = DebugSafeException.LocalSink;
            DebugSafeException.LocalSink = value => errors.Enqueue(value.ToString()!);
            var api = new WindowsProbeApi(rejectHook);
            FaultNoticeState state = FaultNoticeState.Idle;
            Exception? failure = null;
            Exception? probeFailure = null;
            var worker = new Thread(() =>
            {
                try { state = NativeFaultDialog.Show(api, new FaultDialogMessage("HF1TW isolated Windows warning", "Automated create/close check. No game API is used. This dialog closes itself."), cancellation.Token, () => created.Set()); }
                catch (Exception error) { failure = error; }
                finally { completed.Set(); }
            })
            { IsBackground = true, Name = "HF1TW isolated Win32 probe" };
            try
            {
                worker.Start();
                Check(created.Wait(TimeSpan.FromSeconds(5)), "real Win32 creation observed within bound");
                IntPtr window = api.Find(api.Worker);
                Check(window != IntPtr.Zero, "real owned dialog found independently");
                api.Close(window, uint.MaxValue);
                Check(!completed.Wait(100), "foreign thread identity cannot close the dialog");
                cancellation.Cancel();
                Check(completed.Wait(TimeSpan.FromSeconds(5)), "real Win32 modal wait ended after cancellation");
                if (failure != null) throw new InvalidOperationException("RealNativeProbeFailed", failure);
                Check(state == FaultNoticeState.Cancelled && api.Find(api.Worker) == IntPtr.Zero, "automated close is not acknowledgement; no surviving window");
                Check(api.Removes == (rejectHook ? 0 : 1), "native hook cleanup count");
                Check(!rejectHook || errors.Any(e => e.Contains("Win32Exception") && e.Contains("NativeHookInstallFallback")), "real rejected hook error retained");
                rows.Add(new { scenario = rejectHook ? "real invalid-thread hook; real MessageBox fallback" : "real hook; real MessageBox", status = "PASS", api.Worker, api.Removes, state = state.ToString(), windowRemaining = false, diagnostics = errors.ToArray(), humanAcknowledgement = "NOT_EXECUTED", gameVisual = "VISUAL_UNVERIFIED" });
            }
            catch (Exception error)
            {
                probeFailure = error;
                error.Data["nativeDiagnostics"] = string.Join(Environment.NewLine, errors);
                if (failure != null) error.Data["nativeWorkerFailure"] = failure.ToString();
                throw;
            }
            finally
            {
                try
                {
                    cancellation.Cancel();
                    // A bounded failure ends the disposable harness, never Steam.
                    if (!completed.Wait(TimeSpan.FromSeconds(5)))
                    {
                        var cleanup = new TimeoutException("NativeProbeCleanupFailed: end the isolated harness process");
                        if (probeFailure != null) probeFailure.Data["nativeCleanupFailure"] = cleanup.ToString();
                        else throw cleanup;
                    }
                }
                finally { DebugSafeException.LocalSink = old; }
            }
        }
        return rows.ToArray();
    }
    /// <summary>Wrap the actual Windows implementation to observe hook cleanup or inject one invalid thread ID.</summary>
    private sealed class WindowsProbeApi : IFaultDialogApi
    {
        /// <summary>Concrete Windows dialog API used for the OS-backed probe.</summary>
        private readonly WindowsFaultDialogApi native = new();
        /// <summary>Select the invalid-thread hook attempt while preserving normal fallback behavior.</summary>
        private readonly bool rejectHook;
        /// <summary>Native worker thread identity used for independent handle lookup and cancellation.</summary>
        internal uint Worker;
        /// <summary>Count successful native hook removals for lifecycle verification.</summary>
        internal int Removes;
        /// <summary>Configure the success or hook-refusal scenario without replacing dialog creation.</summary>
        /// <param name="rejectHook">True to test hook refusal by supplying an invalid thread ID during installation.</param>
        internal WindowsProbeApi(bool rejectHook) { this.rejectHook = rejectHook; }
        /// <summary>Capture and return the native ID of the worker currently making the call.</summary>
        /// <returns>Native Windows thread identifier captured on the dialog worker.</returns>
        public uint ThreadId() => Worker = native.ThreadId();
        /// <summary>Delegate installation to Windows using either the actual thread or a deliberate invalid ID.</summary>
        /// <param name="callback">Callback registered to observe creation of the isolated notice window.</param>
        /// <param name="thread">Thread identifier to which the hook must be confined.</param>
        /// <returns>Native registration handle returned by Windows, subject to the configured refusal.</returns>
        public IntPtr Install(FaultDialogHook callback, uint thread) => native.Install(callback, rejectHook ? uint.MaxValue : thread);
        /// <summary>Pass a hook notification to the next Windows hook and retain its result.</summary>
        /// <param name="code">Hook-chain notification code to forward.</param>
        /// <param name="window">Window parameter carried by the hook notification.</param>
        /// <param name="data">Original notification data passed to the next handler.</param>
        /// <returns>The next native hook's result.</returns>
        public IntPtr Next(int code, IntPtr window, IntPtr data) => native.Next(code, window, data);
        /// <summary>Uninstall the native hook before recording successful cleanup.</summary>
        /// <param name="hook">Registration handle owned by the dialog worker.</param>
        public void Remove(IntPtr hook) { native.Remove(hook); Removes++; }
        /// <summary>Find the dialog window belonging to the specified native thread.</summary>
        /// <param name="thread">Worker thread whose dialog is being located.</param>
        /// <returns>The matching window handle or zero when no such dialog is visible.</returns>
        public IntPtr Find(uint thread) => native.Find(thread);
        /// <summary>Check the actual class and thread association before permitting closure.</summary>
        /// <param name="window">Candidate handle reported by discovery.</param>
        /// <param name="thread">Expected owner thread of the fault notice.</param>
        /// <returns>True only when the candidate is the worker's live dialog.</returns>
        public bool IsDialog(IntPtr window, uint thread) => native.IsDialog(window, thread);
        /// <summary>Run the real Windows message box on the isolated probe worker.</summary>
        /// <param name="message">Title, body and options for the scoped fault notice.</param>
        /// <returns>Windows message-box return code.</returns>
        public int Show(FaultDialogMessage message) => native.Show(message);
        /// <summary>Forward only the explicit handle and thread under verification to the native close routine.</summary>
        /// <param name="window">Owned dialog to close through the configured cancellation path.</param>
        /// <param name="thread">Thread identity that must own the dialog.</param>
        public void Close(IntPtr window, uint thread) => native.Close(window, thread);
    }
    /// <summary>Attach the unmet native-dialog behavior to the test failure.</summary>
    /// <param name="value">True when the stated test invariant holds.</param>
    /// <param name="reason">Diagnostic identifying the expected behavior that was violated.</param>
    /// <exception cref="InvalidOperationException">The observed result violates the named test invariant.</exception>
    internal static void Check(bool value, string reason) { if (!value) throw new InvalidOperationException("SYNTHETIC NOTICE: " + reason); }
    /// <summary>Wait for an expected synchronization point only within the test timeout.</summary>
    /// <param name="signal">Worker event required for the next test assertion.</param>
    /// <param name="reason">Diagnostic if the event does not arrive within the test timeout.</param>
    internal static void Wait(ManualResetEventSlim signal, string reason) => Check(signal.Wait(TimeSpan.FromSeconds(5)), reason);
    /// <summary>Wait for worker completion and observe the actual notice state through Poll.</summary>
    /// <param name="notice">Notice whose worker completion must be polled.</param>
    /// <param name="health">Feature health receiving the resulting notice state.</param>
    internal static void Finished(FaultNotice notice, RuntimeHealth health)
    { Check(SpinWait.SpinUntil(() => notice.WorkerCompleted, TimeSpan.FromSeconds(5)), "worker completed without Unity wait"); notice.Poll(health); }
    /// <summary>Create an enabled feature with one recorded, unacknowledged failure.</summary>
    /// <returns>An enabled synthetic runtime health record with one unacknowledged fault.</returns>
    private static RuntimeHealth Fault() { var health = new RuntimeHealth(true); health.Fail("SYNTHETIC first cause"); return health; }
    /// <summary>Check native fault notices, acknowledgement, cancellation and cleanup independently of Unity rendering.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    internal static void Run(string root, Action<string, Action> Case)
    {

        Case("SYNTHETIC native warning creates and acknowledges one dialog without Unity", () =>
        {
            using var api = new SyntheticFaultDialogApi();
            using var notice = new FaultNotice(api: api);
            var health = Fault();
            int main = Environment.CurrentManagedThreadId;
            notice.Update(health);
            Wait(api.Created, "native boundary receives warning");
            notice.Poll(health);
            Check(notice.State == FaultNoticeState.DialogCreated && health.PendingNotification, "created is not acknowledged");
            Check(api.WorkerThread != main && api.Background, "worker owns modal wait");
            for (int frame = 0; frame < 1000; frame++) notice.Update(health);
            Check(api.Shows == 1 && health.PendingNotification, "no expiry, no duplicate windows");
            api.Confirm();
            Finished(notice, health);
            Check(notice.State == FaultNoticeState.Acknowledged && !health.PendingNotification && !health.Healthy, "answer acknowledges but does not heal fault");
        });
        Case("SYNTHETIC queued notification cannot acknowledge an uncreated window", () =>
        {
            using var api = new SyntheticFaultDialogApi(); api.PermitCreate.Reset(); using var notice = new FaultNotice(api: api);
            var health = Fault(); notice.Update(health); Wait(api.Entered, "show entered"); notice.Poll(health);
            Check(notice.State == FaultNoticeState.Queued && health.PendingNotification, "queued remains unconfirmed");
            api.PermitCreate.Set(); Wait(api.Created, "created"); api.Confirm(); Finished(notice, health);
        });
        Case("SYNTHETIC healthy and disabled modes create no warning", () =>
        {
            foreach (bool enabled in new[] { false, true })
            {
                using var api = new SyntheticFaultDialogApi(); using var notice = new FaultNotice(api: api);
                var health = new RuntimeHealth(enabled); if (!enabled) Check(!health.Fail("disabled"), "disabled is not a fault");
                notice.Update(health); Check(api.Shows == 0 && notice.State == FaultNoticeState.Idle, "healthy/disabled has no native call");
            }
        });
        Case("SYNTHETIC language change cancels a pending translation warning", () =>
        {
            using var api = new SyntheticFaultDialogApi(); using var notice = new FaultNotice(api: api);
            var health = Fault(); notice.Update(health, false); Check(api.Shows == 0 && health.PendingNotification, "isolated without consuming attempt");
            notice.Update(health, true); Wait(api.Created, "eligible later"); notice.Update(health, false); Finished(notice, health);
            Check(api.Closes == 1 && health.PendingNotification && notice.State == FaultNoticeState.Cancelled, "language departure closes without acknowledgement");
        });

        foreach (string stage in new[] { "Show", "Next", "Remove" })
            Case("SYNTHETIC original native " + stage + " failure survives", () =>
            {
                var errors = new ConcurrentQueue<string>(); var old = DebugSafeException.LocalSink; DebugSafeException.LocalSink = value => errors.Enqueue(value.ToString()!);
                using var api = new SyntheticFaultDialogApi { FailAt = stage };
                using var notice = new FaultNotice(api: api); var health = Fault();
                try
                {
                    notice.Update(health);
                    if (stage != "Show") { Wait(api.Created, "created before failure"); api.Confirm(); }
                    Finished(notice, health);
                    Check(errors.Any(e => e.Contains("SYNTHETIC native window failure") && e.Contains("System.IO.IOException") && e.Contains("SyntheticFaultDialogApi")), "root, inner cause and stack retained");
                    if (stage == "Remove") Check(!health.PendingNotification && notice.State == FaultNoticeState.Acknowledged, "cleanup failure cannot erase actual answer");
                    else Check(health.PendingNotification && notice.State == FaultNoticeState.Failed, "failure does not pretend delivery");
                    for (int frame = 0; frame < 100; frame++) notice.Update(health);
                    Check(api.Shows <= 1, "failure not retried every frame");
                }
                finally { DebugSafeException.LocalSink = old; }
            });
        foreach (bool nullHook in new[] { false, true })
            Case("SYNTHETIC unavailable hook falls back to owned window observation null=" + nullHook, () =>
            {
                var errors = new ConcurrentQueue<string>(); var old = DebugSafeException.LocalSink; DebugSafeException.LocalSink = value => errors.Enqueue(value.ToString()!);
                using var api = new SyntheticFaultDialogApi { FailAt = nullHook ? null : "Install", NullHook = nullHook };
                using var notice = new FaultNotice(api: api); var health = Fault();
                try
                {
                    notice.Update(health); Wait(api.Created, "MessageBox boundary reached despite hook failure");
                    Check(SpinWait.SpinUntil(() => { notice.Poll(health); return notice.State == FaultNoticeState.DialogCreated; }, TimeSpan.FromSeconds(5)), "fallback observes creation");
                    Check(health.PendingNotification && api.Shows == 1 && api.Finds > 0, "creation remains unacknowledged");
                    api.Confirm(); Finished(notice, health);
                    Check(notice.State == FaultNoticeState.Acknowledged && !health.PendingNotification && api.Removes == 0, "fallback permits actual answer; no nonexistent hook cleanup");
                    Check(errors.Any(e => e.Contains("NativeHookInstallFallback") && e.Contains(nullHook ? "NativeHookReturnedNull" : "SYNTHETIC original native cause")), "original hook failure retained");
                    int finds = api.Finds; Thread.Sleep(150); Check(api.Finds == finds, "fallback observer ends with dialog");
                }
                finally { DebugSafeException.LocalSink = old; }
            });
        foreach (bool beforeCreation in new[] { false, true })
            Case("SYNTHETIC fallback cancellation closes without acknowledging beforeCreation=" + beforeCreation, () =>
            {
                using var api = new SyntheticFaultDialogApi { HookUnavailable = true };
                if (beforeCreation) api.PermitCreate.Reset();
                using var notice = new FaultNotice(api: api); var health = Fault();
                notice.Update(health); Wait(api.Entered, "fallback show entered");
                if (!beforeCreation) Check(SpinWait.SpinUntil(() => { notice.Poll(health); return notice.State == FaultNoticeState.DialogCreated; }, TimeSpan.FromSeconds(5)), "fallback created");
                notice.Dispose(); api.PermitCreate.Set(); Finished(notice, health);
                Check(api.Closes == 1 && api.ClosedWindow == new IntPtr(101) && api.Removes == 0 && health.PendingNotification && notice.State == FaultNoticeState.Cancelled, "fallback retains cancellation lifetime");
            });
        Case("SYNTHETIC fallback observer failure retains its cause and cannot acknowledge", () =>
        {
            var errors = new ConcurrentQueue<string>(); var old = DebugSafeException.LocalSink; DebugSafeException.LocalSink = value => errors.Enqueue(value.ToString()!);
            using var api = new SyntheticFaultDialogApi { HookUnavailable = true, FailAt = "Find" };
            using var notice = new FaultNotice(api: api); var health = Fault();
            try
            {
                notice.Update(health); Wait(api.Created, "warning attempted despite observer failure");
                Check(SpinWait.SpinUntil(() => errors.Any(e => e.Contains("NativeObserve")), TimeSpan.FromSeconds(5)), "observer failure captured");
                api.Confirm(); Finished(notice, health);
                Check(health.PendingNotification && notice.State == FaultNoticeState.Failed && errors.Any(e => e.Contains("System.IO.IOException") && e.Contains("SyntheticFaultDialogApi.Find")), "root and inner failure survive");
            }
            finally { DebugSafeException.LocalSink = old; }
        });
        Case("SYNTHETIC transient close failure retries without Confirm or Unity waiting", () =>
        {
            using var api = new SyntheticFaultDialogApi { CloseFailuresRemaining = 1 };
            using var notice = new FaultNotice(api: api); var health = Fault();
            notice.Update(health); Wait(api.Created, "close retry window");
            notice.Dispose(); notice.Dispose(); Finished(notice, health);
            Check(api.Closes == 2 && notice.State == FaultNoticeState.Failed && health.PendingNotification && api.Visible == 0, "retry actually ended the wait; first failure remains; no acknowledgement");
        });
        Case("SYNTHETIC permanent close failure stays failed without synthetic confirmation", () =>
        {
            var errors = new ConcurrentQueue<string>(); var old = DebugSafeException.LocalSink; DebugSafeException.LocalSink = value => errors.Enqueue(value.ToString()!);
            using var api = new SyntheticFaultDialogApi { HookUnavailable = true, FailAt = nameof(SyntheticFaultDialogApi.Close) };
            using var notice = new FaultNotice(api: api); var health = Fault();
            try
            {
                notice.Update(health); Wait(api.Created, "fallback close-failure window");
                Check(SpinWait.SpinUntil(() => { notice.Poll(health); return notice.State == FaultNoticeState.DialogCreated; }, TimeSpan.FromSeconds(5)), "fallback observes before cancellation");
                notice.Dispose(); Finished(notice, health);
                Check(api.Closes == 3 && errors.Count(e => e.Contains("FaultNotice.NativeClose")) == 3, "bounded retries preserve all native failures");
                Check(errors.Any(e => e.Contains("recovery NOT_VERIFIED") && e.Contains("no Confirm used")), "watchdog failure is not recovery evidence");
                Check(health.PendingNotification && notice.State == FaultNoticeState.Failed, "failed cleanup is not acknowledgement");
            }
            finally { DebugSafeException.LocalSink = old; }
        });


        foreach (int result in new[] { 0, 2 })
            Case("SYNTHETIC invalid interaction result " + result + " is not success", () =>
            {
                using var api = new SyntheticFaultDialogApi { Result = result }; using var notice = new FaultNotice(api: api);
                var health = Fault(); notice.Update(health); Wait(api.Created, "created"); api.Confirm(); Finished(notice, health);
                Check(health.PendingNotification && notice.State == FaultNoticeState.Failed, "missing/unknown native result");
            });
        Case("SYNTHETIC unobserved dialog cannot acknowledge even an OK result", () =>
        {
            using var api = new SyntheticFaultDialogApi { SkipCreation = true }; using var notice = new FaultNotice(api: api);
            var health = Fault(); notice.Update(health); Wait(api.Created, "synthetic API returned without a dialog"); api.Confirm(); Finished(notice, health);
            Check(health.PendingNotification && notice.State == FaultNoticeState.Failed, "OK without creation evidence is not acknowledgement");
        });
        Case("SYNTHETIC Win32 error code remains inspectable", () =>
        {
            var errors = new ConcurrentQueue<string>(); var old = DebugSafeException.LocalSink; DebugSafeException.LocalSink = value => errors.Enqueue(value.ToString()!);
            using var api = new SyntheticFaultDialogApi { FailAt = "Show", Error = new Win32Exception(1400, "SYNTHETIC invalid window handle") };
            using var notice = new FaultNotice(api: api); var health = Fault();
            try { notice.Update(health); Finished(notice, health); Check(errors.Any(e => e.Contains("1400") && e.Contains("Win32Exception")), "native code and original exception"); }
            finally { DebugSafeException.LocalSink = old; }
        });
        Case("SYNTHETIC cancellation before creation closes only the owned dialog", () =>
        {
            using var api = new SyntheticFaultDialogApi(); api.PermitCreate.Reset(); using var notice = new FaultNotice(api: api);
            var health = Fault(); notice.Update(health); Wait(api.Entered, "worker before window"); notice.Dispose();
            Check(!notice.WorkerCompleted && api.Closes == 0, "dispose did not synchronously wait for window");
            api.PermitCreate.Set(); Finished(notice, health);
            Check(api.Closes == 1 && api.ClosedWindow == new IntPtr(101) && api.Removes == 1 && health.PendingNotification && notice.State == FaultNoticeState.Cancelled, "close race and hook lifetime");
        });
        Case("SYNTHETIC disposal before queue and after native answer cannot falsely acknowledge", () =>
        {
            using var api = new SyntheticFaultDialogApi(); using var notice = new FaultNotice(api: api); var health = Fault();
            notice.Dispose(); notice.Update(health); Check(api.Shows == 0 && health.PendingNotification, "disposed before queue");
            using var answeredApi = new SyntheticFaultDialogApi(); using var answeredNotice = new FaultNotice(api: answeredApi);
            answeredNotice.Update(health); Wait(answeredApi.Created, "answer ready"); answeredApi.Confirm();
            Check(SpinWait.SpinUntil(() => answeredNotice.WorkerCompleted, TimeSpan.FromSeconds(5)), "result queued");
            answeredNotice.Dispose(); answeredNotice.Poll(health); Check(health.PendingNotification && answeredNotice.State == FaultNoticeState.Cancelled, "late result discarded after disposal");
        });
        Case("SYNTHETIC diagnostic sink failure preserves acknowledgement and local cause", () =>
        {
            var errors = new ConcurrentQueue<string>(); var old = DebugSafeException.LocalSink; DebugSafeException.LocalSink = value => errors.Enqueue(value.ToString()!);
            using var api = new SyntheticFaultDialogApi(); using var notice = new FaultNotice(api: api, diagnostic: _ => throw new IOException("SYNTHETIC notification logger failure"));
            var health = Fault();
            try { notice.Update(health); Wait(api.Created, "created despite logger failure"); api.Confirm(); Finished(notice, health); Check(!health.PendingNotification && errors.Any(e => e.Contains("SYNTHETIC notification logger failure")), "secondary logger failure kept"); }
            finally { DebugSafeException.LocalSink = old; }
        });
        Case("SYNTHETIC native creation failure writes an end-to-end diagnostic fixture", () =>
        {
            var lines = new ConcurrentQueue<string>(); lines.Enqueue("SYNTHETIC TEST ONLY; native calls replaced; GAME NOT_EXECUTED");
            var old = DebugSafeException.LocalSink; DebugSafeException.LocalSink = e => lines.Enqueue("[Error :SYNTHETIC] " + e);
            using var api = new SyntheticFaultDialogApi { FailAt = "Show" }; using var process = System.Diagnostics.Process.GetCurrentProcess();
            string prefix = "[Info :SYNTHETIC] [HF1TW.Translation] session=" + new string('e', 32) + " status=";
            string identity = " processId=" + process.Id + " processStartUtc=" + process.StartTime.ToUniversalTime().ToString("o");
            using var notice = new FaultNotice(api: api, diagnostic: code => lines.Enqueue(prefix + "Notice" + code + identity + " visual=VISUAL_UNVERIFIED"));
            var health = Fault();
            try
            {
                notice.Update(health); Finished(notice, health);
                Check(health.PendingNotification && notice.State == FaultNoticeState.Failed, "failed fixture state");
                File.WriteAllLines(Path.Combine(root, "artifacts/notice-failure.original.log"), lines);
            }
            finally { DebugSafeException.LocalSink = old; }
        });
    }
}
