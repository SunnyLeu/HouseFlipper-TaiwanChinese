using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using HF1TW.Core;

namespace HF1TW.Plugin
{
    /// <summary>Immutable title and body handed to the worker before it enters the native UI call.</summary>
    internal sealed class FaultDialogMessage
    {
        /// <summary>Localized window caption for the user-visible warning.</summary>
        internal string Title { get; }
        /// <summary>Localized warning body captured at scheduling time.</summary>
        internal string Text { get; }
        /// <summary>Captures the display values without retaining Unity scene objects.</summary>
        /// <param name="title">Localized window caption.</param>
        /// <param name="text">Localized message body shown in the native warning.</param>
        internal FaultDialogMessage(string title, string text)
        { Title = title; Text = text; }
    }

    /// <summary>Win32 CBT callback signature, restricted to observations on the warning worker's thread.</summary>
    /// <param name="code">Win32 hook event code supplied to the next callback.</param>
    /// <param name="window">Native window handle supplied by the operating system.</param>
    /// <param name="data">Native callback data passed through without interpreting another hook's payload.</param>
    /// <returns>Result to return to the Win32 hook chain.</returns>
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate IntPtr FaultDialogHook(int code, IntPtr window, IntPtr data);

    // Replace only the OS boundary in isolated tests; the worker, cancellation,
    // confirmation and cleanup paths remain the production implementation.
    /// <summary>Provides the Win32 interactions restricted to this worker's own native dialog.</summary>
    internal interface IFaultDialogApi
    {
        /// <summary>Returns the native thread identity used to verify callbacks and the dialog HWND.</summary>
        /// <returns>Win32 ID of the calling thread.</returns>
        uint ThreadId();
        /// <summary>Observes window creation on the one specified thread.</summary>
        /// <param name="callback">Delegate kept alive for the duration of the native hook or enumeration.</param>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <returns>Handle of the installed thread-scoped CBT hook.</returns>
        IntPtr Install(FaultDialogHook callback, uint thread);
        /// <summary>Forwards the original notification to the next hook in the native chain.</summary>
        /// <param name="code">Win32 hook event code supplied to the next callback.</param>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="data">Native callback data passed through without interpreting another hook's payload.</param>
        /// <returns>Result from the next native hook in the chain.</returns>
        IntPtr Next(int code, IntPtr window, IntPtr data);
        /// <summary>Releases the temporary worker hook during cleanup.</summary>
        /// <param name="hook">Handle for the native hook installed by the current warning worker.</param>
        void Remove(IntPtr hook);
        /// <summary>Looks for an owned dialog on the worker thread if the creation callback was unavailable.</summary>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <returns>Verified owned dialog handle, or zero if the window cannot be found.</returns>
        IntPtr Find(uint thread);
        /// <summary>Revalidates the candidate handle before observing or closing it.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <returns>True only for a matching live dialog owned by this process and worker thread.</returns>
        bool IsDialog(IntPtr window, uint thread);
        /// <summary>Blocks only the worker while the player's unowned native dialog is displayed.</summary>
        /// <param name="message">Localized content passed to the native dialog worker.</param>
        /// <returns>Native message-box result used to distinguish acknowledgement from failure.</returns>
        int Show(FaultDialogMessage message);
        /// <summary>Posts a close request to a currently verified owned dialog.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        void Close(IntPtr window, uint thread);
    }

    /// <summary>Coordinates native creation, cancellation and immutable results outside the Unity thread.</summary>
    internal static class NativeFaultDialog
    {
        /// <summary>Runs one worker's native warning and distinguishes observed closure, cancellation and uncertain delivery.</summary>
        /// <param name="api">Windows dialog operations used by the notification worker.</param>
        /// <param name="message">Localized content passed to the native dialog worker.</param>
        /// <param name="token">Cancellation signal for the warning worker.</param>
        /// <param name="created">Notifies the coordinator after the worker identifies its owned dialog handle.</param>
        /// <param name="detail">Optional sink for the native dialog's lifecycle and cleanup events.</param>
        /// <returns>Acknowledged for an observed dialog returning IDOK, Cancelled after requested cancellation, or Failed when a callback fault prevents confirmation.</returns>
        /// <exception cref="OperationCanceledException">Cancellation was already requested at entry or before the native display call.</exception>
        /// <exception cref="InvalidOperationException">The native call returned without a confirmed owned window or returned an unexpected response.</exception>
        /// <remarks>The worker observes only its own dialog. A failed creation hook is logged and observation falls back to that thread. Cancellation can request closure while the native call is still active; posted closure and window creation alone do not acknowledge the notice. The timer is drained on the worker, and cleanup failures are recorded separately.</remarks>
        internal static FaultNoticeState Show(IFaultDialogApi api, FaultDialogMessage message, CancellationToken token, Action created, Action<string>? detail = null)
        {
            token.ThrowIfCancellationRequested();
            var sync = new object();
            IntPtr window = IntPtr.Zero, hook = IntPtr.Zero;
            uint thread = 0;
            Timer? observer = null;
            bool observed = false, callbackFailed = false, finished = false;
            int observing = 0, closeAttempts = 0, observerFailures = 0, nativeResult = 0;
            long nextClose = 0;
            var clock = Stopwatch.StartNew();
            void Detail(string value) { detail?.Invoke(value); }
            void Failure(Exception error, string stage)
            {
                lock (sync) callbackFailed = true;
                DebugSafeException.ReportLocal(error, "FaultNotice." + stage);
            }
            void Observe(IntPtr candidate)
            {
                if (candidate == IntPtr.Zero || !api.IsDialog(candidate, thread)) return;
                bool publish;
                lock (sync)
                {
                    if (finished || observed) return;
                    window = candidate; observed = true; publish = true;
                }
                if (publish) created();
            }
            FaultDialogHook callback = (code, candidate, data) =>
            {
                // A negative code must always pass through without inspection.
                if (code >= 0)
                {
                    try
                    {
                        // The native boundary is never called while holding sync.
                        if (code == 5) Observe(candidate);
                        else if (code == 4) lock (sync) { if (candidate == window) window = IntPtr.Zero; }
                    }
                    catch (Exception error) { Failure(error, "NativeHook"); }
                }
                try { return api.Next(code, candidate, data); }
                catch (Exception error) { Failure(error, "NativeHookNext"); return IntPtr.Zero; }
            };
            try
            {
                thread = api.ThreadId();
                Detail("PresentationDefaultUnowned");
                try
                {
                    hook = api.Install(callback, thread);
                    if (hook == IntPtr.Zero) throw new InvalidOperationException("NativeHookReturnedNull");
                }
                catch (Exception error)
                {
                    // MessageBoxW does not require a hook. Keep the original failure
                    // and observe only this otherwise empty UI worker's dialog.
                    DebugSafeException.ReportLocal(error, "FaultNotice.NativeHookInstallFallback");
                }
                // Cancellation only sets a managed token on the Unity caller.
                // All enumeration, maintenance and bounded close retries are on
                // this observer, outside both sync and FaultNotice.lifetime.
                observer = new Timer(_ =>
                {
                    if (Interlocked.Exchange(ref observing, 1) != 0) return;
                    try
                    {
                        IntPtr current; bool ended;
                        lock (sync) { ended = finished; current = window; }
                        if (ended) return;
                        if (current == IntPtr.Zero) { Observe(api.Find(thread)); lock (sync) current = window; }
                        if (current == IntPtr.Zero || !api.IsDialog(current, thread)) return;
                        if (token.IsCancellationRequested)
                        {
                            if (closeAttempts >= 3 || clock.ElapsedMilliseconds < nextClose) return;
                            closeAttempts++; nextClose = clock.ElapsedMilliseconds + 200;
                            Detail("CancelCloseAttempt" + (closeAttempts == 1 ? "One" : closeAttempts == 2 ? "Two" : "Three"));
                            try { api.Close(current, thread); Detail("CancelClosePosted"); }
                            catch (Exception error) { Failure(error, "NativeClose"); }
                            if (closeAttempts == 3) Detail("CancelCloseRetryLimitWindowEndStillRequired");
                        }
                    }
                    catch (Exception failure)
                    {
                        if (++observerFailures <= 3) Failure(failure, "NativeObserve");
                        if (observerFailures == 3) Detail("NativeObserveFailureLimitOriginalsRetained");
                    }
                    finally { Volatile.Write(ref observing, 0); }
                }, null, 0, 50);
                token.ThrowIfCancellationRequested();
                nativeResult = api.Show(message);
                // Existing translation readers accept alphabetic status IDs.
                // Unexpected numeric results remain in the original exception.
                Detail(nativeResult == 1 ? "DialogEndedNativeIdOk" + (token.IsCancellationRequested ? "Cancelled" : "Returned") : "DialogEndedNativeUnexpectedResult");
            }
            finally
            {
                lock (sync) { finished = true; window = IntPtr.Zero; }
                if (observer != null)
                {
                    // Only this background UI worker waits for its own observer.
                    // Dispose/Update on Unity never joins or waits for native work.
                    using (var idle = new ManualResetEvent(false))
                        if (observer.Dispose(idle) && !idle.WaitOne(2000))
                            Failure(new TimeoutException("NativeObserverCleanupNotVerified"), "NativeObserverCleanup");
                }
                if (hook != IntPtr.Zero)
                    try { api.Remove(hook); }
                    catch (Exception error) { DebugSafeException.ReportLocal(error, "FaultNotice.NativeUnhook"); }
                GC.KeepAlive(callback);
            }
            lock (sync)
            {
                if (token.IsCancellationRequested) return callbackFailed ? FaultNoticeState.Failed : FaultNoticeState.Cancelled;
                if (callbackFailed) return FaultNoticeState.Failed;
                if (nativeResult != 1 || !observed) throw new InvalidOperationException("NativeDialogInteractionUnconfirmed: result=" + nativeResult + "; created=" + observed);
                // IDOK is the native return value, not proof of a mouse click.
                return FaultNoticeState.Acknowledged;
            }
        }
    }

    /// <summary>Implements the thread-local Win32 dialog boundary without mutating the game window or player input.</summary>
    internal sealed class WindowsFaultDialogApi : IFaultDialogApi
    {
        // No owner: never disable the Unity window or synchronously message its
        // thread for owner modality. Only our background worker waits in MessageBoxW.
        // Foreground/topmost are requests, not guarantees for exclusive fullscreen.
        /// <summary>Combines a standard OK warning with foreground/topmost hints; no game window becomes its owner.</summary>
        internal const uint Flags = 0x00000030 | 0x00010000 | 0x00040000; // MB_OK | MB_ICONWARNING | MB_SETFOREGROUND | MB_TOPMOST
        /// <summary>Returns the native Windows thread ID of the caller.</summary>
        /// <returns>Win32 ID of the calling thread.</returns>
        public uint ThreadId() => GetCurrentThreadId();
        /// <summary>Installs a temporary CBT hook scoped to the worker's thread ID.</summary>
        /// <param name="callback">Delegate kept alive for the duration of the native hook or enumeration.</param>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <returns>Handle of the installed thread-scoped CBT hook.</returns>
        /// <exception cref="Win32Exception">Windows did not return a hook for the requested worker thread.</exception>
        public IntPtr Install(FaultDialogHook callback, uint thread)
        {
            var hook = SetWindowsHookExW(5, callback, IntPtr.Zero, thread); // WH_CBT, this worker only
            if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "SetWindowsHookExW failed for fault notice worker");
            return hook;
        }
        /// <summary>Passes the original CBT notification through the hook chain.</summary>
        /// <param name="code">Win32 hook event code supplied to the next callback.</param>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="data">Native callback data passed through without interpreting another hook's payload.</param>
        /// <returns>Result from the next native hook in the chain.</returns>
        public IntPtr Next(int code, IntPtr window, IntPtr data) => CallNextHookEx(IntPtr.Zero, code, window, data);
        /// <summary>Uninstalls the worker hook and reports any native error.</summary>
        /// <param name="hook">Handle for the native hook installed by the current warning worker.</param>
        /// <exception cref="Win32Exception">Windows could not release the supplied native hook.</exception>
        public void Remove(IntPtr hook)
        { if (!UnhookWindowsHookEx(hook)) throw new Win32Exception(Marshal.GetLastWin32Error(), "UnhookWindowsHookEx failed for fault notice worker"); }
        /// <summary>Opens an unowned Unicode message box and preserves the native return code.</summary>
        /// <param name="message">Localized content passed to the native dialog worker.</param>
        /// <returns>Native message-box result used to distinguish acknowledgement from failure.</returns>
        /// <exception cref="Win32Exception">The native message box returned zero; the exception retains the Win32 error code.</exception>
        /// <remarks>The native call runs on the notification worker. Its result identifies a dialog response and does not establish a physical mouse click or visibility in exclusive fullscreen.</remarks>
        public int Show(FaultDialogMessage message)
        {
            int result = MessageBoxW(IntPtr.Zero, message.Text, message.Title, Flags);
            if (result == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "MessageBoxW failed for fault notice");
            return result;
        }
        /// <summary>Enumerates top-level windows of the specified worker and returns the first owned warning.</summary>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <returns>Verified owned dialog handle, or zero if the window cannot be found.</returns>
        /// <exception cref="InvalidOperationException">An ownership check inside the enumeration callback threw; the original exception is retained as the inner cause.</exception>
        public IntPtr Find(uint thread)
        {
            IntPtr found = IntPtr.Zero;
            Exception? failure = null;
            EnumWindow callback = (window, _) =>
            {
                try { if (Owned(window, thread)) found = window; return found == IntPtr.Zero; }
                catch (Exception error) { failure = error; return false; }
            };
            // FALSE also means no windows, or that our callback found the dialog.
            EnumThreadWindows(thread, callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            if (failure != null) throw new InvalidOperationException("NativeDialogEnumerationFailed", failure);
            return found;
        }
        /// <summary>Verifies live window, top-level identity, no owner, thread, process and actual dialog class.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <returns>True only for a matching live dialog owned by this process and worker thread.</returns>
        private static bool Owned(IntPtr window, uint thread)
        {
            if (!IsWindow(window) || GetAncestor(window, 2) != window || GetWindow(window, 4) != IntPtr.Zero) return false;
            if (GetWindowThreadProcessId(window, out uint process) != thread || process != GetCurrentProcessId()) return false;
            var name = new StringBuilder(32);
            return GetClassNameW(window, name, name.Capacity) != 0 && name.ToString() == "#32770";
        }
        /// <summary>Checks that the currently observed handle still passes all worker ownership tests.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <returns>True only for a matching live dialog owned by this process and worker thread.</returns>
        public bool IsDialog(IntPtr window, uint thread) => Owned(window, thread);
        /// <summary>Revalidates the native target and asynchronously posts WM_CLOSE without waiting on Unity.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <exception cref="Win32Exception">The close request could not be queued for the revalidated window.</exception>
        /// <remarks>A stale or foreign handle is left untouched. Successful posting is asynchronous and does not establish that the dialog has already ended.</remarks>
        public void Close(IntPtr window, uint thread)
        {
            // Revalidate before posting; a destroyed/stale HWND is no longer ours.
            // No synchronous messages or title reads can block the Unity caller.
            if (!Owned(window, thread)) return;
            if (!PostMessageW(window, 0x0010, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error(), "PostMessageW WM_CLOSE failed for owned fault dialog");
        }

        /// <summary>Window-enumeration callback used to identify the worker's owned dialog.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="data">Native callback data passed through without interpreting another hook's payload.</param>
        /// <returns>True to continue enumerating; false when the desired window has been found.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Winapi)][return: MarshalAs(UnmanagedType.Bool)] private delegate bool EnumWindow(IntPtr window, IntPtr data);
        /// <summary>Reads the current native thread ID for worker-specific enumeration and verification.</summary>
        /// <returns>Win32 ID of the calling thread.</returns>
        [DllImport("kernel32.dll", ExactSpelling = true)] private static extern uint GetCurrentThreadId();
        /// <summary>Reads the current process ID to reject a handle belonging to another process.</summary>
        /// <returns>Win32 process ID for this instance.</returns>
        [DllImport("kernel32.dll", ExactSpelling = true)] private static extern uint GetCurrentProcessId();
        /// <summary>Registers a CBT observer limited to the supplied native thread.</summary>
        /// <param name="kind">Win32 hook type requested for the dialog worker.</param>
        /// <param name="callback">Delegate kept alive for the duration of the native hook or enumeration.</param>
        /// <param name="module">Module handle passed to the Win32 thread-hook registration.</param>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <returns>Native hook handle, or zero on registration failure.</returns>
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] private static extern IntPtr SetWindowsHookExW(int kind, FaultDialogHook callback, IntPtr module, uint thread);
        /// <summary>Passes the unchanged original notification to the next Windows hook.</summary>
        /// <param name="hook">Handle for the native hook installed by the current warning worker.</param>
        /// <param name="code">Win32 hook event code supplied to the next callback.</param>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="data">Native callback data passed through without interpreting another hook's payload.</param>
        /// <returns>Result from the next native hook in the chain.</returns>
        [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr window, IntPtr data);
        /// <summary>Releases the worker's temporary observer handle at dialog completion.</summary>
        /// <param name="hook">Handle for the native hook installed by the current warning worker.</param>
        /// <returns>True on successful removal; false leaves a Win32 error code.</returns>
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        /// <summary>Shows the localized Unicode warning on the background worker.</summary>
        /// <param name="owner">Owner window handle for the message box; the warning worker uses an unowned dialog.</param>
        /// <param name="text">Localized message body shown in the native warning.</param>
        /// <param name="title">Localized window caption.</param>
        /// <param name="flags">Win32 style or relationship flags selected by the caller.</param>
        /// <returns>Button identifier, or zero if the native message box could not be created.</returns>
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)] private static extern int MessageBoxW(IntPtr owner, string text, string title, uint flags);
        /// <summary>Posts a nonblocking close request to the verified native window.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="message">Win32 message identifier to post to the observed owned window.</param>
        /// <param name="wParam">Native message parameter passed to the window procedure.</param>
        /// <param name="lParam">Native message parameter passed to the window procedure.</param>
        /// <returns>True when the message was queued to the target window.</returns>
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        /// <summary>Enumerates top-level windows owned by one native worker thread.</summary>
        /// <param name="thread">Native ID of the worker thread that owns the dialog or its hook.</param>
        /// <param name="callback">Enumeration delegate receiving windows belonging to the selected thread.</param>
        /// <param name="data">Native callback data passed through without interpreting another hook's payload.</param>
        /// <returns>True after enumeration completes; false on cancellation by the callback or failure.</returns>
        [DllImport("user32.dll", ExactSpelling = true)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumThreadWindows(uint thread, EnumWindow callback, IntPtr data);
        /// <summary>Obtains window thread and process identity for ownership verification.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="process">Receives the Win32 process ID owning the supplied window handle.</param>
        /// <returns>Thread ID owning the window, or zero for an invalid handle.</returns>
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        /// <summary>Reads the actual native class name into a bounded Unicode buffer.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="name">Buffer receiving the Unicode window class name.</param>
        /// <param name="capacity">Maximum UTF-16 code units available in the destination buffer.</param>
        /// <returns>Characters copied excluding the terminator, or zero on failure.</returns>
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int capacity);
        /// <summary>Checks that a candidate handle still denotes a current native window.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <returns>True when the handle currently identifies a window.</returns>
        [DllImport("user32.dll", ExactSpelling = true)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr window);
        /// <summary>Checks that a candidate dialog is its own top-level root.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="flags">Win32 style or relationship flags selected by the caller.</param>
        /// <returns>Related window handle selected by the native relationship flag, or zero.</returns>
        [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        /// <summary>Checks that the candidate is unowned before allowing closure.</summary>
        /// <param name="window">Native window handle supplied by the operating system.</param>
        /// <param name="command">Requested Win32 window relationship.</param>
        /// <returns>Related window handle selected by the native relationship flag, or zero.</returns>
        [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr GetWindow(IntPtr window, uint command);
    }
}
