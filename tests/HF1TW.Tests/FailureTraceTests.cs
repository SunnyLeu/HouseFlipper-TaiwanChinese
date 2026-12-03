using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HF1TW.Core;
using HF1TW.Compatibility;
using HF1TW.Plugin;

// SYNTHETIC TEST ONLY. This value stub does not load or execute Unity.
namespace HF1TW.Plugin
{
    /// <summary>Font diagnostic fixture with no generated native assets.</summary>
    internal sealed class TaiwanFontAssets
    {
        /// <summary>Report that the synthetic font foundation has not been initialized.</summary>
        internal bool FoundationReady => false;
        /// <summary>Report zero populated glyphs in this diagnostic-only fixture.</summary>
        internal long GlyphCount => 0;
        /// <summary>Report zero required code points for the synthetic empty asset.</summary>
        internal long RequiredCount => 0;
        /// <summary>Report zero atlas pages without allocating a Unity texture.</summary>
        internal long PageCount => 0;
        /// <summary>Report zero native atlas bytes during diagnostic capture.</summary>
        internal long AtlasBytes => 0;
    }
}
/// <summary>Exercises failures in exception formatting, local delivery and diagnostic export.</summary>
internal static class FailureTraceTests
{
    /// <summary>Fail the current diagnostic case when its original content or ordering is lost.</summary>
    /// <param name="value">True when the stated test invariant holds.</param>
    /// <exception cref="InvalidOperationException">The observed result violates the fixture invariant.</exception>
    private static void Assert(bool value) { if (!value) throw new InvalidOperationException("SYNTHETIC TEST ONLY failure trace assertion"); }
    /// <summary>Preserve a real nested call frame while producing the synthetic root cause.</summary>
    /// <param name="depth">Number of remaining frames before throwing the controlled root cause.</param>
    /// <param name="message">Exact diagnostic payload passed to the deepest frame.</param>
    /// <exception cref="IOException">The requested stack depth has been reached.</exception>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Deep(int depth, string message) { if (depth == 0) throw new IOException(message); Deep(depth - 1, message); GC.KeepAlive(depth); }
    /// <summary>Exception whose message accessor itself fails during formatting.</summary>
    private sealed class BrokenMessage : Exception
    {
        /// <summary>Throw while reading the message to exercise formatter fallback.</summary>
        public override string Message => throw new InvalidOperationException("SYNTHETIC message getter failed");
    }
    /// <summary>Data object with a failing diagnostic string representation.</summary>
    private sealed class BrokenValue
    {
        /// <summary>Throw during conversion of a data value while retaining the enclosing exception.</summary>
        /// <returns>No string is returned by this fault injection.</returns>
        /// <exception cref="IOException">The synthetic exception-data formatter fails on every call.</exception>
        public override string ToString() => throw new IOException("SYNTHETIC Data formatter failed");
    }
    /// <summary>Exception whose Data accessor fails before enumeration begins.</summary>
    private sealed class BrokenData : Exception
    {
        /// <summary>Reproduce a failure reading the exception data dictionary.</summary>
        public override System.Collections.IDictionary Data => throw new IOException("SYNTHETIC Data getter failed");
    }
    /// <summary>Exception with a data dictionary that can be read only in part.</summary>
    private sealed class PartialData : Exception
    {
        /// <summary>Supply an enumerator exposing one valid diagnostic entry before failure.</summary>
        public override System.Collections.IDictionary Data => new PartialDictionary();
        /// <summary>Dictionary fixture whose enumeration fails after yielding a real entry.</summary>
        private sealed class PartialDictionary : System.Collections.Hashtable
        {
            /// <summary>Create an independent partial enumerator for each traversal.</summary>
            /// <returns>A fresh enumerator that yields one entry before failing.</returns>
            public override System.Collections.IDictionaryEnumerator GetEnumerator() => new PartialEnumerator();
        }
        /// <summary>Enumerator that can deliver one complete key/value pair before throwing.</summary>
        private sealed class PartialEnumerator : System.Collections.IDictionaryEnumerator
        {
            /// <summary>Track whether the first entry has already been delivered.</summary>
            private bool moved;
            /// <summary>First data key that must survive the later enumeration fault.</summary>
            public object Key => "SYNTHETIC available key";
            /// <summary>First data value that must survive the later enumeration fault.</summary>
            public object Value => "SYNTHETIC available value";
            /// <summary>Combine the first synthetic key and value using the IDictionary contract.</summary>
            public System.Collections.DictionaryEntry Entry => new(Key, Value);
            /// <summary>Expose the same first entry through the nongeneric enumeration API.</summary>
            public object Current => Entry;
            /// <summary>Yield the first entry and fault on the next request.</summary>
            /// <returns>True on the first step; subsequent calls raise the configured enumeration failure.</returns>
            /// <exception cref="IOException">The fixture has already yielded its available entry.</exception>
            public bool MoveNext() { if (moved) throw new IOException("SYNTHETIC enumeration failed"); moved = true; return true; }
            /// <summary>Disallow resetting the single-pass failing enumerator.</summary>
            public void Reset() => throw new NotSupportedException();
        }
    }
    /// <summary>Writer that reproduces a failure of the standard-error backup path.</summary>
    private sealed class BrokenWriter : TextWriter
    {
        /// <summary>Identify the failing writer as UTF-8 without changing its failure behavior.</summary>
        public override Encoding Encoding => Encoding.UTF8;
        /// <summary>Throw when the normal diagnostic backup attempts to publish a line.</summary>
        /// <param name="value">Diagnostic line offered to the deliberately unavailable fallback sink.</param>
        /// <exception cref="IOException">The synthetic fallback writer rejects the write.</exception>
        public override void WriteLine(string? value) => throw new IOException("SYNTHETIC fallback failed");
    }
    /// <summary>Collect independent assertions for preserved stacks, nested errors and secondary delivery failures.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="test">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    internal static void Run(string root, Action<string, Action> test)
    {
        string directory = Path.Combine(root, "artifacts", "failure-trace-synthetic"); Directory.CreateDirectory(directory);
        var originalSink = DebugSafeException.LocalSink;
        var logs = new List<string>(); DebugSafeException.LocalSink = value => logs.Add((string)value);
        try
        {
            test("\u5b8c\u6574\u9577\u8a0a\u606f\u3001\u591a\u5c64\u8207\u591a\u5206\u652f\u539f\u59cb\u4f8b\u5916", () =>
            {
                Exception original;
                string message = "SYNTHETIC TEST ONLY C:\\Users\\Synthetic\\\u539f\u59cb\u932f\u8aa4.txt\u000d\u000a" + new string('\u932f', 100000) + "\0END";
                try { Deep(48, message); throw new Exception("unreachable"); } catch (IOException ex) { original = ex; }
                original.Data[17] = 23;
                original.Data["stage"] = "SYNTHETIC native extraction";
                original.Data["stderr"] = "SYNTHETIC STDERR\r\noriginal bytes retained";
                original.Data["null-value"] = null;
                original.Data[new BrokenValue()] = "SYNTHETIC value survives broken key";
                original.Data["broken-value"] = new BrokenValue();
                original.Data["after-broken"] = "SYNTHETIC later entry preserved";
                Exception nested = original;
                for (int i = 0; i < 16; i++) nested = new TargetInvocationException("wrapper-" + i, nested);
                var graph = new AggregateException("SYNTHETIC graph", nested, new IOException("second branch"), original);
                string text = DebugSafeException.FormatLocal(graph, "session=" + new string('a', 32) + " stage=synthetic");
                File.WriteAllText(Path.Combine(directory, "expected-message.txt"), message);
                File.WriteAllText(Path.Combine(directory, "expected-stack.txt"), original.StackTrace!);
                File.WriteAllText(Path.Combine(directory, "original-error.log"), text);
                Assert(text.Contains(message) && text.Contains(original.StackTrace!) && text.Contains("wrapper-15") && text.Contains("second branch") && text.Contains("ref="));
                var tokens = new[] { "keyType=System.Int32", "value=23", "SYNTHETIC native extraction", "SYNTHETIC STDERR", "valueType=null", "SYNTHETIC value survives broken key", "SYNTHETIC Data formatter failed", "SYNTHETIC later entry preserved", "captureFailure:", "relation=inner:" };
                foreach (string token in tokens) Assert(text.Contains(token));
                File.WriteAllLines(Path.Combine(directory, "expected-data-tokens.txt"), tokens);
                Assert(DebugSafeException.ReportLocal(graph, "session=" + new string('a', 32)));
                File.WriteAllText(Path.Combine(directory, "writer.log"), "[Error  :Synthetic] " + logs.Last());
            });
            test("\u4f8b\u5916\u6b04\u4f4d\u64f7\u53d6\u5931\u6557\u4ecd\u53ef\u67e5", () =>
            {
                string text = DebugSafeException.FormatLocal(new BrokenMessage(), "SYNTHETIC getter");
                Assert(text.Contains("getter failed") && text.Contains("captureFailure") && text.Contains(nameof(BrokenMessage)));
                string dataFailure = DebugSafeException.FormatLocal(new BrokenData(), "SYNTHETIC Data getter");
                Assert(dataFailure.Contains(nameof(BrokenData)) && dataFailure.Contains("Data.enumeration=incomplete") && dataFailure.Contains("SYNTHETIC Data getter failed"));
                string partial = DebugSafeException.FormatLocal(new PartialData(), "SYNTHETIC partial dictionary");
                Assert(partial.Contains(nameof(PartialData)) && partial.Contains("SYNTHETIC available value") && partial.Contains("Data.enumeration=incomplete") && partial.Contains("SYNTHETIC enumeration failed"));
            });
            test("Logger \u8207\u5099\u63f4\u5206\u958b\u4fdd\u5b58\u9996\u56e0", () =>
            {
                var saved = Console.Error; var buffer = new StringWriter(); Console.SetError(buffer);
                var primary = new IOException("SYNTHETIC primary"); var logger = new IOException("SYNTHETIC logger");
                try
                {
                    Assert(DebugSafeException.ReportLocal(primary, "SYNTHETIC logger injection", _ => throw logger));
                    Assert(buffer.ToString().Contains(primary.Message) && buffer.ToString().Contains(logger.Message));
                    File.WriteAllText(Path.Combine(directory, "logger-fallback.log"), buffer.ToString());
                    Console.SetError(new BrokenWriter());
                    Assert(!DebugSafeException.ReportLocal(primary, "SYNTHETIC both outputs fail", _ => throw logger));
                    Assert(ReferenceEquals(DebugSafeException.LastUndelivered, primary) && DebugSafeException.LocalDeliveryFailures >= 3);
                }
                finally { Console.SetError(saved); }
            });
            test("\u4ea4\u6613\u9996\u56e0\u3001\u79fb\u9664\u8207\u8b80\u56de\u6545\u969c\u5747\u53ef\u67e5", () =>
            {
                int start = logs.Count;
                bool installed = I2FontPatchTransaction.Install(new[] { 1, 2 }, () => true,
                    _ => throw new IOException("SYNTHETIC apply primary"), _ => throw new IOException("SYNTHETIC rollback secondary"),
                    _ => throw new IOException("SYNTHETIC readback secondary"), out bool rolledBack);
                string text = string.Join("\n", logs.Skip(start)); File.WriteAllText(Path.Combine(directory, "transaction.log"), text);
                Assert(!installed && !rolledBack && text.IndexOf("apply primary", StringComparison.Ordinal) < text.IndexOf("rollback secondary", StringComparison.Ordinal) && text.Contains("readback secondary"));
            });
            test("\u72c0\u614b\u984d\u5ea6\u4e0d\u963b\u64cb\u932f\u8aa4\u4e14\u6b63\u5e38\u62d2\u7d55\u4e0d\u5360\u9996\u56e0", () =>
            {
                var lines = new List<string>(); var diagnostics = new FontDiagnostics(lines.Add);
                diagnostics.Reject(FontReject.WrongLanguage);
                for (int i = 0; i < 100; i++) diagnostics.State("Armed");
                diagnostics.Failure(new IOException("SYNTHETIC quota bypass"), "Open");
                Assert(diagnostics.FirstFault == "Open" && diagnostics.SuppressedStates == 4 && lines.Last().Contains("quota bypass"));
            });
            test("\u555f\u52d5\u5931\u6557\u4e0d\u53ef\u7531\u6e05\u7406\u6458\u8981\u6539\u5831 Armed", () =>
            {
                var lines = new List<string>(); var diagnostics = new FontDiagnostics(lines.Add) { StartupFailed = true, Blocked = false, Planned = 0, Installed = 0, LanguageChanges = 0, ProviderPreparations = 0, CorpusSources = 0, CorpusTerms = 0, CorpusPending = 0 };
                diagnostics.Snapshot(false, 0, 0, null, true);
                Assert(lines[0].Contains("readiness=StartupRejected") && !lines[0].Contains("readiness=Armed"));
                File.WriteAllLines(Path.Combine(directory, "startup-rejected.log"), lines);
            });
        }
        finally { DebugSafeException.LocalSink = originalSink; }
    }
}
