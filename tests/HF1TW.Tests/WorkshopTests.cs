using HF1TW.Core;
using System.Text;

/// <summary>Exercises the workshop model, persisted preferences, font catalogue, resource labels and binding tests.</summary>
internal static class WorkshopTests
{
    /// <summary>Raise a case-specific failure when the workshop behavior differs from the expected outcome.</summary>
    /// <param name="value">True when the stated test invariant holds.</param>
    /// <param name="reason">Diagnostic identifying the expected behavior that was violated.</param>
    /// <exception cref="Exception">The expected workshop behavior did not occur in the fixture.</exception>
    private static void Check(bool value, string reason = "SYNTHETIC workshop assertion") { if (!value) throw new Exception(reason); }
    /// <summary>Controlled preference store that tracks writes and can fail while preserving its original error.</summary>
    private sealed class Store : IWorkshopPreferenceStore
    {
        /// <summary>Last complete synthetic preference selection available to the model.</summary>
        internal WorkshopPreferences Value = new();
        /// <summary>Count actual save calls to detect writes during passive initialization or refresh.</summary>
        internal int Writes;
        /// <summary>Enable the controlled save failure for the persistence and fallback cases.</summary>
        internal bool Fail;
        /// <summary>Return the fixture's current settings without changing the write count.</summary>
        /// <returns>The fixture's current saved preference object.</returns>
        public WorkshopPreferences Load() => Value;
        /// <summary>Count, store or reject the entire supplied selection as one operation.</summary>
        /// <param name="value">Complete preference state offered for persistence; the fixture may simulate a save failure.</param>
        /// <exception cref="IOException">The store is configured to reject the write.</exception>
        public void Save(WorkshopPreferences value) { ++Writes; if (Fail) throw new IOException("SYNTHETIC preference failure", new InvalidOperationException("SYNTHETIC original cause")); Value = value; }
    }
    /// <summary>Verify player intent transitions, font choices, reset semantics and legitimate storage behavior.</summary>
    /// <param name="root">Isolated workspace holding the tested assemblies and this run's evidence.</param>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    /// <param name="gameRoot">Licensed game installation providing read-only managed assemblies.</param>
    internal static void Run(string root, Action<string, Action> Case, string gameRoot)
    {
        Case("SYNTHETIC complete persisted values bypass defaults; damaged defaults disable both effects", () =>
        {
            var initialize = typeof(WorkshopPreferences).GetMethod("ReadDefaults", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            WorkshopPreferences Read(Func<Stream?> open) => (WorkshopPreferences)initialize.Invoke(null, new object[] { open })!;
            var custom = new WorkshopPreferences(true, true, "sample-local-choice");
            var loaded = Read(() => new MemoryStream(custom.Encode(), false));
            Check(loaded.FontEnabled && loaded.TranslationEnabled && loaded.FontId == custom.FontId);
            var messages = new List<string>();
            var priorSink = DebugSafeException.LocalSink;
            try
            {
                DebugSafeException.LocalSink = value => messages.Add(value.ToString()!);
                foreach (var bad in new[] { Read(() => null), Read(() => new MemoryStream(new byte[] { 255 })) })
                    Check(!bad.FontEnabled && !bad.TranslationEnabled && bad.FontId == "jhenghei-ui");
                Check(messages.Count == 2 && messages.Any(m => m.Contains("FileNotFoundException")) && messages.Any(m => m.Contains("DecoderFallbackException")));
            }
            finally { DebugSafeException.LocalSink = priorSink; }
            var first = new WorkshopPreferences();
            Check(!first.TranslationEnabled && !first.FontEnabled && first.FontId == "jhenghei-ui");
            Check(WorkshopPreferences.Parse(custom.Encode()).FontId == "sample-local-choice");
        });
        Case("SYNTHETIC information modes reset per page and links have exact centralized destinations", () =>
        {
            var state = new WorkshopInformationState(); Check(!state.Expanded, "new page expanded");
            state.Toggle(); Check(state.Expanded, "double-click or Submit did not expand"); state.Toggle(); Check(!state.Expanded, "collapse missing");
            state.Toggle(); state.Enter(); Check(!state.Expanded, "reenter retained diagnostics mode");
            string heading = WorkshopInformation.Heading("9.8.7", "SYNTHETIC-pack", null);
            Check(heading.Contains("9.8.7") && heading.Contains("SYNTHETIC-pack") && heading.Contains("\u5c1a\u672a\u78ba\u8a8d"), "actual identity or unknown state lost");
            Check(WorkshopInformation.Link("project") == WorkshopInformation.ProjectUrl && WorkshopInformation.Link("license") == WorkshopInformation.LicenseUrl && WorkshopInformation.Link("https://untrusted.invalid") == null, "untrusted link target accepted");
            string normal = WorkshopInformation.Attribution;
            Check(normal.Contains("GitHub \u5c08\u6848\u9801\u9762\uff1a<link=\"project\"><u><color=#8ECFFF>" + WorkshopInformation.ProjectUrl) && !normal.Contains("<link=\"project\">GitHub"), "project label became link or URL hidden");
            Check(WorkshopInformation.AttributionFor("project").Contains("<link=\"project\"><u><color=#FFD780>") && WorkshopInformation.AttributionFor(null) == normal && WorkshopInformation.AttributionFor("license").Contains("<link=\"license\"><u><color=#FFD780>PolyForm"), "underline, independent Hover, or restore lost");
            foreach (float height in new[] { 40f, 60f, 100f }) foreach (float spacing in new[] { 0f, 4f, 8f })
            { float gap = WorkshopInformation.InformationGap(height, spacing) + 2 * spacing; Check(gap >= height * 2 / 3 && gap <= height, "net spacing outside one third to half of old two-height gap"); }
            Check(WorkshopInformation.Attribution.Contains("\u00a9 2026 Sunny Leu") && !WorkshopInformation.Attribution.Contains("\uff08\u672c\u6a21\u7d44\u539f\u5275\u5167\u5bb9\uff09") && WorkshopInformation.Attribution.Contains("\u4e0d\u6db5\u84cb\u539f\u904a\u6232\u7d20\u6750\u3001\u7e41\u4e2d\u8b6f\u6587\u53ca\u7b2c\u4e09\u65b9\u5143\u4ef6"), "attribution or rights scope differs");
        });
        WorkshopCommandTests.Run(Case);
        Case("SYNTHETIC workshop operation correlation survives rejected edits, nested callbacks and optional metadata failure", () =>
        {
            var store = new Store { Value = new WorkshopPreferences(true, false) };
            var model = new WorkshopModel(store, true); model.SetLanguage(true);
            var log = new List<string>(); var commands = new HF1TW.Plugin.WorkshopCommands();
            long token = 0;
            using (new WorkshopOperation("ResetButton", 0, model, log.Add, () => 7, () => 8, () => 10))
            {
                token = WorkshopOperation.CurrentId;
                HF1TW.Plugin.WorkshopCommands.Edit(model, false, () => commands.Dispatch(token, true, 10, _ =>
                {
                    using var nested = new WorkshopOperation("RefreshButton", 0, model, log.Add, () => 7, () => 9, () => 10);
                    commands.Dispatch(WorkshopOperation.CurrentId, false, 10, _ => throw new Exception("Reentered modal"));
                }));
                Check(WorkshopOperation.CurrentId == token);
            }
            using (new WorkshopOperation("PopupConfirmCallback", token, model, log.Add, () => 7, () => 8, () => throw new IOException("SYNTHETIC frame")))
            {
                long decision = WorkshopOperation.CurrentId;
                Check(decision != token && WorkshopOperation.CurrentFrame == null);
                commands.Decide(token, WorkshopOperation.CurrentFrame, true, () => HF1TW.Plugin.WorkshopCommands.Edit(model, false, () => model.Reset(true)));
                Check(log.Any(line => line.Contains("id=" + decision + " parent=0 origin=" + token) && line.Contains("stage=Model.Reset") && line.Contains("beforeTranslation=True") && line.Contains("translation=False")));
            }
            Check(WorkshopOperation.CurrentId == 0 && store.Writes == 1 && log.Any(line => line.Contains("stage=CommandRefused.Reentry")));
            model.SetLanguage(false);
            using (new WorkshopOperation("RefreshButton", 0, model, log.Add, () => 7, () => 9, () => 12))
                HF1TW.Plugin.WorkshopCommands.Edit(model, false, () => throw new Exception("Edited outside Taiwan"));
            Check(log.Any(line => line.Contains("stage=EditRefused.Model") && line.Contains("taiwan=False")));
        });
        WorkshopBindingTests.Run(root, Case, gameRoot);
        WorkshopTemplateTests.Run(root, Case, gameRoot);
        TranslationDisplayTests.Run(Case, gameRoot);
        Case("SYNTHETIC saved On On applies before any view without saving or resetting selected id", () =>
        {
            var store = new Store { Value = new WorkshopPreferences(true, true, "kaiu") };
            foreach (var model in new[] { new WorkshopModel(store, true), new WorkshopModel(store, true) })
            {
                model.SetLanguage(true); bool translation = false, font = false; string? selected = null;
                model.ApplySavedIntent(value => translation = value, (value, id) => { font = value; selected = id; }, (_, error) => throw error);
                Check(translation && font && selected == "kaiu" && model.Saved && store.Writes == 0);
            }
        });
        foreach (string failedFeature in new[] { "Translation", "Font", "Reporter" })
            Case("SYNTHETIC saved intent isolates failure in " + failedFeature, () =>
            {
                var store = new Store { Value = new WorkshopPreferences(true, true) }; var model = new WorkshopModel(store, true); model.SetLanguage(true);
                bool translated = false, font = false; var failures = new List<Exception>();
                model.ApplySavedIntent(value => { translated = value; if (failedFeature != "Font") throw new IOException("SYNTHETIC translation cause", new InvalidOperationException("SYNTHETIC inner")); },
                    (value, _) => { font = value; if (failedFeature == "Font") throw new IOException("SYNTHETIC font cause"); },
                    (feature, error) => { failures.Add(error); if (failedFeature == "Reporter") throw new IOException("SYNTHETIC reporter failure"); });
                Check(translated && font && failures.Count == 1 && store.Writes == 0 && model.Preferences.TranslationEnabled && model.Preferences.FontEnabled);
                Check(failedFeature == "Font" || failures[0].InnerException?.Message == "SYNTHETIC inner");
            });
        Case("SYNTHETIC external Off and other language suspend application without changing saved On On", () =>
        {
            var store = new Store { Value = new WorkshopPreferences(true, true) };
            foreach (bool external in new[] { false, true })
            {
                var model = new WorkshopModel(store, external); model.SetLanguage(!external); bool? a = null, b = null;
                model.ApplySavedIntent(value => a = value, (value, _) => b = value, (_, error) => throw error);
                Check(a == false && b == false && store.Writes == 0 && model.Preferences.FontEnabled && model.Preferences.TranslationEnabled);
            }
        });
        Case("SYNTHETIC workshop defaults and independent switches", () =>
        {
            var store = new Store(); var model = new WorkshopModel(store, true); model.SetLanguage(true);
            Check(!model.Preferences.TranslationEnabled && !model.Preferences.FontEnabled && model.Preferences.FontId == "jhenghei-ui" && store.Writes == 0);
            Check(model.SetTranslation(true) && model.Preferences.TranslationEnabled && !model.Preferences.FontEnabled);
            Check(model.SetFont(true) && model.SetTranslation(false) && model.Preferences.FontEnabled && !model.Preferences.TranslationEnabled);
        });
        Case("SYNTHETIC native Setup and refresh callbacks cannot save", () =>
        {
            var store = new Store(); var model = new WorkshopModel(store, true); model.SetLanguage(true);
            using (model.RefreshScope()) { Check(!model.SetFont(true)); using (model.RefreshScope()) Check(!model.SetTranslation(true)); Check(!model.Reset(true)); }
            Check(store.Writes == 0 && !model.Preferences.FontEnabled && model.CanEdit);
        });
        Case("SYNTHETIC retired kaiu reads without migration and cannot become a new player selection", () =>
        {
            var store = new Store { Value = new WorkshopPreferences(true, true, "kaiu") }; var model = new WorkshopModel(store, true); model.SetLanguage(true);
            model.SetFonts(new[] { new WorkshopFont("jhenghei-ui", "SYNTHETIC JhengHei", true), new WorkshopFont("kaiu", "SYNTHETIC retired", true) });
            Check(!model.SelectFont("kaiu") && model.Preferences.FontId == "kaiu" && model.Preferences.FontEnabled && store.Writes == 0);
            Check(model.SelectFont("jhenghei-ui") && model.Preferences.FontId == "jhenghei-ui" && store.Writes == 1);
        });
        Case("SYNTHETIC uninstalled and incompatible fonts have different states and both reject selection", () =>
        {
            var model = new WorkshopModel(new Store(), true); model.SetLanguage(true); model.SetFont(true);
            model.SetFonts(new[] { new WorkshopFont("missing", "SYNTHETIC", WorkshopFontAvailability.NotInstalled, "FontSourceNotInstalled"), new WorkshopFont("bad", "SYNTHETIC", WorkshopFontAvailability.Incompatible, "FontFaceLoad") });
            Check(!model.Fonts[0].Installed && model.Fonts[1].Installed && !model.Fonts[1].Available && !model.SelectFont("missing") && !model.SelectFont("bad"));
        });
        Case("SYNTHETIC exact reset prompt and native category state precedence", () =>
        {
            Check(WorkshopText.ResetPrompt == "\u662f\u5426\u78ba\u8a8d\u8981\u9084\u539f\"\u7e41\u4e2d\u5de5\u574a\"\u6a21\u7d44\u7684\u9810\u8a2d\u503c\uff1f\n\u9019\u53ea\u6703\u91cd\u8a2d\u672c\u6a21\u7d44\u7684\u8a2d\u5b9a\uff0c\u4e0d\u6703\u5f71\u97ff\u5230\u5176\u4ed6\u904a\u6232\u8a2d\u5b9a\u3002");
            Check(WorkshopText.CategoryState(false, false, false) == WorkshopCategoryState.None && WorkshopText.CategoryState(false, false, true) == WorkshopCategoryState.Lock);
            Check(WorkshopText.CategoryState(true, false, true) == WorkshopCategoryState.Selection && WorkshopText.CategoryState(false, true, true) == WorkshopCategoryState.Selection);
        });
        Case("SYNTHETIC non-Taiwan controls reject and roundtrip preserves intent", () =>
        {
            var store = new Store(); var model = new WorkshopModel(store, true); model.SetLanguage(true); model.SetFont(true); model.SetTranslation(true); int writes = store.Writes;
            model.SetLanguage(false); Check(!model.SetTranslation(false) && !model.SetFont(false) && !model.Reset(true));
            Check(store.Writes == writes && model.Preferences.FontEnabled && model.Preferences.TranslationEnabled);
            model.SetLanguage(true); Check(model.CanEdit && model.Preferences.FontEnabled);
        });
        Case("SYNTHETIC external disable dominates saved intent", () =>
        {
            var store = new Store { Value = new WorkshopPreferences(true, true) }; var model = new WorkshopModel(store, false); model.SetLanguage(true);
            Check(!model.CanEdit && !model.SetFont(false) && model.Preferences.FontEnabled && store.Writes == 0);
        });
        Case("SYNTHETIC uninstalled font pointer and Submit both reject", () =>
        {
            var store = new Store(); var model = new WorkshopModel(store, true); model.SetLanguage(true);
            model.SetFonts(new[] { new WorkshopFont("jhenghei-ui", "SYNTHETIC FONT", false) }); model.SetFont(true); int writes = store.Writes;
            Check(!model.SelectFont("jhenghei-ui") && !model.SelectFont("jhenghei-ui") && !model.SelectFont("untrusted")); Check(store.Writes == writes);
        });
        Case("SYNTHETIC catalog removal and reload do not rewrite selected id", () =>
        {
            var store = new Store { Value = new WorkshopPreferences(true, true) }; var model = new WorkshopModel(store, true); model.SetLanguage(true);
            model.SetFonts(Array.Empty<WorkshopFont>()); Check(!model.SelectFont("jhenghei-ui") && store.Writes == 0 && model.Preferences.FontId == "jhenghei-ui");
            var restart = new WorkshopModel(store, true); Check(restart.Preferences.FontEnabled && restart.Fonts.Count == 0);
        });
        Case("SYNTHETIC save failure retains live intent and retry persists", () =>
        {
            var store = new Store { Fail = true }; var model = new WorkshopModel(store, true); model.SetLanguage(true); Check(model.SetTranslation(true));
            Check(!model.Saved && model.Preferences.TranslationEnabled && model.SaveFailure?.InnerException?.Message == "SYNTHETIC original cause");
            store.Fail = false; Check(model.SetTranslation(true) && model.Saved && store.Value.TranslationEnabled);
        });
        Case("SYNTHETIC reset requires confirmation and touches only mod preferences", () =>
        {
            var store = new Store { Value = new WorkshopPreferences(true, true, "removed-font") }; var model = new WorkshopModel(store, true); model.SetLanguage(true);
            Check(!model.Reset(false) && store.Writes == 0); Check(model.Reset(true) && store.Writes == 1 && !model.Preferences.FontEnabled && !model.Preferences.TranslationEnabled && model.Preferences.FontId == "jhenghei-ui");
        });
        Case("SYNTHETIC preferences persisted independently and external drift refused", () =>
        {
            string directory = Path.Combine(root, "artifacts", "workshop-preferences"); Directory.CreateDirectory(directory);
            string unrelated = Path.Combine(directory, "unrelated-game-settings.txt"); File.WriteAllText(unrelated, "SYNTHETIC GAME SETTING");
            var store = new WorkshopPreferenceStore(directory); Check(!store.Load().FontEnabled); store.Save(new WorkshopPreferences(true, false));
            Check(new WorkshopPreferenceStore(directory).Load().TranslationEnabled);
            File.WriteAllBytes(store.FilePath, new WorkshopPreferences(false, true).Encode());
            try { store.Save(new WorkshopPreferences()); throw new Exception("Expected stale save rejection"); } catch (IOException error) { Check(error.Message == "WorkshopPreferencesChangedExternally"); }
            Check(File.ReadAllText(unrelated) == "SYNTHETIC GAME SETTING" && new WorkshopPreferenceStore(directory).Load().FontEnabled);
        });
        foreach (string invalid in new[] { "{\"schemaVersion\":1.0,\"translationEnabled\":false,\"fontEnabled\":false,\"fontId\":\"x\"}", "{\"schemaVersion\":1,\"translationEnabled\":true,\"translationEnabled\":false,\"fontEnabled\":false,\"fontId\":\"x\"}", "{\"schemaVersion\":1,\"translationEnabled\":false,\"fontEnabled\":false,\"fontId\":\"x\",\"other\":true}" })
            Case("SYNTHETIC strict preference rejection " + invalid, () => { try { WorkshopPreferences.Parse(Encoding.UTF8.GetBytes(invalid)); } catch (FormatException) { return; } throw new Exception("Expected preference rejection"); });
        Case("SYNTHETIC PC explicit segment and default fallback", () =>
        {
            Check(TranslationFormat.TryPrepare("base[i2s_PC]pc {0}[i2s_PS4]ps", "new[i2s_PC]new pc {0}[i2s_PS4]new ps", out string a, out string b, out _) && a == "pc {0}" && b == "new pc {0}");
            Check(TranslationFormat.TryPrepare("base[i2s_PS4]ps[i2s_XBox]x", "new[i2s_PS4]p[i2s_XBox]x", out a, out b, out _) && a == "base" && b == "new");
            Check(TranslationFormat.TryPrepare("base[i2s_Any]unused", "new[i2s_Any]unused", out a, out b, out _) && a == "base" && b == "new");
        });
        Case("SYNTHETIC unknown duplicate mixed specialization and parameters reject", () =>
        {
            foreach (string value in new[] { "x[i2s_Unknown]a", "x[i2s_PC]a[i2s_PC]b", "x[i2s_PC]a[other]", "x[i2s_PC][i2s_[PC]]", "{[name]}", "{0:N2}" }) Check(!TranslationFormat.Supported(value, value));
            Check(!TranslationFormat.Supported("x[i2s_PC]{0}", "x[i2s_PC]{1}"));
            Check(!TranslationFormat.Supported("[i2s_PS4]console", "[i2s_PS4]console"));
        });
        Case("SYNTHETIC bounded rich text attributes nesting and size state", () =>
        {
            Check(TranslationFormat.Supported("<color=white><u><b><link=\"https://example.invalid/a\">text {0}</link></b></u></color>", "<color=white><u><b><link=\"https://example.invalid/a\">new {0}</link></b></u></color>"));
            Check(TranslationFormat.Supported("<size=200%>{0} MIN<size=100%>text", "<size=200%>{0} min<size=100%>new"));
            Check(!TranslationFormat.Supported("<b><u>x</b></u>", "<b><u>x</b></u>"));
            Check(!TranslationFormat.Supported("<link=\"https://a.invalid\">x</link>", "<link=\"https://b.invalid\">x</link>"));
            Check(!TranslationFormat.Supported("<sprite=0>", "<sprite=0>"));
        });
        Case("SYNTHETIC literal comparisons and heart preserve visible text", () =>
        {
            Check(TranslationFormat.Supported("\uff1c0.5 m", "< 50 cm")); Check(TranslationFormat.Supported("\uff1e2 m", "> 200 cm"));
            Check(TranslationFormat.TryPrepare("text<3", "new <3", out string a, out string b, out _) && a == "text<3" && b == "new <3");
            Check(!TranslationFormat.Supported("<unknown>x</unknown>", "<unknown>x</unknown>"));
            Check(TranslationFormat.Supported("assign {0}: [{1}][i2s_PS4]assign {0}: [{1}]", "new {0}: [{1}][i2s_PS4]new {0}: [{1}]"));
            Check(!TranslationFormat.Supported("assign [{1}]", "assign {1}"));
            Check(TranslationFormat.Supported("hi :> sad :< heart <33", "hello :> unhappy :< thanks <33"));
            Check(TranslationFormat.Supported("title <[i2s_PS4]title \uff1b<<", "new <[i2s_PS4]new \uff1b<<"));
            Check(!TranslationFormat.Supported("hi :>", "hi :<"));
        });
    }
}
