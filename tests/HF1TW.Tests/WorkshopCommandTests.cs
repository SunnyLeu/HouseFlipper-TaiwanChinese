using HF1TW.Plugin;

/// <summary>Exercises the page's actual command protocol without simulating physical mouse clicks.</summary>
internal static class WorkshopCommandTests
{
    /// <summary>Checks callback dispatch, cancel, confirmed reset and recovery after a failed show.</summary>
    internal static void Run(Action<string, Action> test)
    {
        test("SYNTHETIC workshop command modal isolates refresh, cancel, confirm and stale callbacks", () =>
        {
            var gate = new WorkshopCommands(); long sequence = 0;
            int refreshes = 0, resets = 0, dialogs = 0;
            long first = 0, second = 0;
            gate.Dispatch(++sequence, false, 10, _ =>
            {
                refreshes++;
                gate.Dispatch(++sequence, true, 10, _ => dialogs++);
            });
            if (refreshes != 1 || dialogs != 0 || resets != 0) throw new Exception("Refresh entered another command");
            gate.Dispatch(++sequence, true, 11, token => { first = token; dialogs++; });
            gate.Dispatch(++sequence, false, 12, _ => refreshes++);
            gate.Dispatch(++sequence, true, 12, _ => dialogs++);
            if (!gate.Decide(first, 13, false, () => resets++)) throw new Exception("Cancel did not consume its request");
            gate.Dispatch(++sequence, false, 13, _ => refreshes++);
            if (resets != 0 || refreshes != 1 || dialogs != 1) throw new Exception("Background or cancel changed state");
            gate.Dispatch(++sequence, true, 14, token => { second = token; dialogs++; });
            if (gate.Decide(first, 15, true, () => resets++)) throw new Exception("Stale callback consumed a newer request");
            if (!gate.Decide(second, 16, true, () =>
                { resets++; gate.Dispatch(++sequence, false, 16, _ => refreshes++); })) throw new Exception("Confirmation lost");
            if (gate.Decide(second, 17, true, () => resets++)) throw new Exception("Confirmation accepted twice");
            gate.Dispatch(++sequence, false, 17, _ => refreshes++);
            if (resets != 1 || refreshes != 2 || dialogs != 2) throw new Exception("Independent refresh after reset failed");
        });
        test("SYNTHETIC workshop popup failure or page dismissal expires only its request", () =>
        {
            var gate = new WorkshopCommands(); long sequence = 0;
            long request = 0;
            var cause = new InvalidOperationException("controlled popup failure");
            InvalidOperationException? actual = null;
            try { gate.Dispatch(++sequence, true, 5, _ => throw cause); }
            catch (InvalidOperationException error) { actual = error; }
            if (!ReferenceEquals(actual, cause)) throw new Exception("Original popup failure lost", actual);
            gate.Dispatch(++sequence, true, 6, token => request = token);
            gate.Dismiss();
            if (request == 0 || gate.Decide(request, 8, true, () => throw new Exception("Stale write")) ||
                !gate.CanDispatch(8)) throw new Exception("Dismissal did not release its page-local request");
        });
    }
}
