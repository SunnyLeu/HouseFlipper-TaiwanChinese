using System;
using System.Collections.Generic;

namespace HF1TW.Diagnostics
{
    /// <summary>Formats complete exception graphs for local diagnostics in each consuming assembly.</summary>
    /// <remarks>The formatter is linked as shared source; it does not require another deployed assembly or a separate log schema.</remarks>
    internal static class ExceptionText
    {
        /// <summary>Walk inner and aggregate causes by object identity. Include exception data, native codes and original stacks.</summary>
        /// <param name="exception">First cause observed by the caller.</param>
        /// <param name="context">Capture stage and any available object or path information.</param>
        /// <param name="marker">Record prefix recognized by the consuming logger.</param>
        /// <returns>Local diagnostic text with cross-references for repeated exception objects.</returns>
        /// <remarks>Aggregate and inner causes may share instances or contain cycles. Repeated objects are identified by reference; failures reading an exception property or data entry are queued as additional causes without replacing the original.</remarks>
        internal static string Format(Exception exception, string context, string marker = "HF1TW.Failure")
        {
            var text = new System.Text.StringBuilder();
            text.AppendLine("[" + marker + "] " + context);
            var pending = new Queue<Tuple<Exception, string>>();
            var seen = new List<Exception>();
            pending.Enqueue(Tuple.Create(exception, "root"));
            while (pending.Count != 0)
            {
                var item = pending.Dequeue();
                int prior = seen.FindIndex(e => ReferenceEquals(e, item.Item1));
                if (prior >= 0) { text.AppendLine(item.Item2 + " ref=" + prior); continue; }
                var error = item.Item1;
                int id = seen.Count; seen.Add(error);
                text.AppendLine("exception=" + id + " relation=" + item.Item2 + " type=" + error.GetType().FullName);
                // A broken diagnostic property is a second failure; retain it and keep reading the first exception.
                void Field(string name, Func<string?> read)
                {
                    try { text.AppendLine(name + "=" + (read() ?? "unknown")); }
                    catch (Exception capture) { text.AppendLine(name + "=unknown (getter failed)"); pending.Enqueue(Tuple.Create(capture, "captureFailure:" + id + ":" + name)); }
                }
                Field("message", () => error.Message);
                Field("hresult", () => error.HResult.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Field("stack", () => error.StackTrace);
                Field("source", () => error.Source);
                Field("targetSite", () => error.TargetSite?.ToString());
                if (error is System.ComponentModel.Win32Exception native) Field("nativeErrorCode", () => native.NativeErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
                // Capture each available key/value independently. Secondary extraction
                // failures must not replace the original exception or its other entries.
                System.Collections.IDictionaryEnumerator? entries = null;
                try
                {
                    entries = error.Data.GetEnumerator();
                    int index = 0;
                    while (entries.MoveNext())
                    {
                        string prefix = "Data[" + index++ + "]";
                        void DataField(string part, Func<object?> read)
                        {
                            object? value;
                            try { value = read(); }
                            catch (Exception capture)
                            {
                                text.AppendLine(prefix + "." + part + "=unknown (getter failed)");
                                pending.Enqueue(Tuple.Create(capture, "captureFailure:" + id + ":" + prefix + "." + part));
                                return;
                            }
                            text.AppendLine(prefix + "." + part + "Type=" + (value?.GetType().FullName ?? "null"));
                            Field(prefix + "." + part, () => value == null ? "null" : value.ToString() ?? "null (ToString returned null)");
                        }
                        DataField("key", () => entries.Key);
                        DataField("value", () => entries.Value);
                    }
                    text.AppendLine("Data.count=" + index);
                }
                catch (Exception capture)
                {
                    text.AppendLine("Data.enumeration=incomplete; remaining entries unknown");
                    pending.Enqueue(Tuple.Create(capture, "captureFailure:" + id + ":Data.enumeration"));
                }
                finally
                {
                    try { (entries as IDisposable)?.Dispose(); }
                    catch (Exception capture) { pending.Enqueue(Tuple.Create(capture, "captureFailure:" + id + ":Data.Dispose")); }
                }
                text.AppendLine("throwPosition=unknown unless supplied by native stack; context is the capture site");
                if (error.InnerException != null) pending.Enqueue(Tuple.Create(error.InnerException, "inner:" + id));
                if (error is AggregateException aggregate)
                    for (int i = 0; i < aggregate.InnerExceptions.Count; i++) pending.Enqueue(Tuple.Create(aggregate.InnerExceptions[i], "aggregate:" + id + ":" + i));
                if (error is System.Reflection.ReflectionTypeLoadException load)
                    for (int i = 0; i < load.LoaderExceptions.Length; i++)
                        if (load.LoaderExceptions[i] != null) pending.Enqueue(Tuple.Create(load.LoaderExceptions[i]!, "loader:" + id + ":" + i));
            }
            text.AppendLine("[" + marker + ".End] " + context);
            return text.ToString();
        }

    }
}
