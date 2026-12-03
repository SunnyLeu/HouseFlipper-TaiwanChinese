using Newtonsoft.Json;

/// <summary>Executes offline product regressions against a single isolated build.</summary>
internal static class Program
{
    /// <summary>Runs independent assertions and records original exceptions in the same report.</summary>
    /// <param name="args">Isolated workspace and read-only game installation directories, in that order.</param>
    /// <returns>Zero for a nonempty successful run, or one if a test or the runner fails.</returns>
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2) throw new ArgumentException("Expected workspace and read-only game directory.");
            string root = Path.GetFullPath(args[0]);
            string game = Path.GetFullPath(args[1]);
            if (!File.Exists(Path.Combine(Directory.GetParent(root)!.FullName, "isolation.json")))
                throw new InvalidOperationException($"An isolated build is required: {root}");

            var results = new List<object>();
            int failures = 0;

            // Keep subsequent independent regressions available after an assertion fails.
            void Check(string name, Action assertion)
            {
                try
                {
                    assertion();
                    results.Add(new { name, passed = true });
                }
                catch (Exception error)
                {
                    failures++;
                    string diagnostic = HF1TW.Core.DebugSafeException.FormatLocal(error, name);
                    Console.Error.WriteLine(diagnostic);
                    results.Add(new { name, passed = false, diagnostic });
                }
            }

            TranslationTests.Run(root, game, Check);
            FontCoverageTests.Run(root, game, Check);
            FontLifecycleTests.Run(Check);
            I2FontRuntimeTests.Run(root, Check);
            I2FontTests.Run(root, Check);
            WorkshopTests.Run(root, Check, game);
            WorkshopBindingTests.VerifyAdapterWiring(root, Check);
            FailureTraceTests.Run(root, Check);
            FaultNoticeTests.Run(root, Check);
            var report = new { total = results.Count, passed = results.Count - failures, failed = failures, results };
            File.WriteAllText(Path.Combine(root, "artifacts", "core-test-results.json"),
                JsonConvert.SerializeObject(report, Formatting.Indented));
            Console.WriteLine($"Offline assertions passed: {report.passed}/{report.total}");
            return failures == 0 && results.Count > 0 ? 0 : 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
