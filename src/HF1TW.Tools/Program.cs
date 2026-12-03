/// <summary>Offline entry point for verifying maintained translation data and terminology.</summary>
internal static class Program
{
    /// <summary>Returns zero after the complete snapshot and its terminology constraints pass.</summary>
    /// <param name="args">The translation-verify command, snapshot path and glossary path.</param>
    /// <returns>Zero for successful verification or one after the original verification failure has been reported.</returns>
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 3 && args[0] == "translation-verify")
                return TranslationCommands.Run(args);

            throw new ArgumentException("Usage: translation-verify <snapshot.json> <glossary.json>");
        }
        catch (Exception error)
        {
            HF1TW.Core.DebugSafeException.ReportLocal(error, "TranslationVerification");
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
