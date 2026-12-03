using HF1TW.Plugin;

/// <summary>Exercises owned font restoration, IMGUI style reuse and target lifecycle behavior in isolation.</summary>
internal static class FontLifecycleTests
{
    /// <summary>Record a failed lifetime invariant at its originating assertion.</summary>
    /// <param name="value">True when the stated test invariant holds.</param>
    /// <exception cref="InvalidOperationException">The observed result violates the fixture invariant.</exception>
    private static void Assert(bool value) { if (!value) throw new InvalidOperationException("Font field lease"); }
    /// <summary>Register target and resource lifetime cases, including disposal and reentrant transitions.</summary>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    internal static void Run(Action<string, Action> Case)
    {
        ImguiCacheCases(Case);
        foreach (string change in new[] { "none", "before-publish", "during-publish", "before-release", "during-release", "destroyed-original" })
        {
            string scenario = change;
            Case("SYNTHETIC/production field lease callback ownership/" + scenario, () =>
            {
                var original = new object(); var owned = new object(); var foreign = new object(); object? field = original;
                var lease = new FontFieldLease<object>(original); int writes = 0;
                if (scenario == "before-publish") field = foreign;
                bool published = lease.Publish(owned, () => field, v => { writes++; field = scenario == "during-publish" ? foreign : v; });
                if (scenario is "before-publish" or "during-publish") { Assert(!published && ReferenceEquals(field, foreign)); return; }
                Assert(published && ReferenceEquals(field, owned));
                if (scenario == "before-release") field = foreign;
                bool released = lease.Release(() => field, v => { writes++; field = scenario == "during-release" ? foreign : v; }, _ => scenario != "destroyed-original");
                if (scenario == "destroyed-original") Assert(!released && ReferenceEquals(field, owned) && writes == 1);
                else if (scenario == "during-release") Assert(!released && ReferenceEquals(field, foreign));
                else if (scenario == "before-release") Assert(released && ReferenceEquals(field, foreign) && writes == 1);
                else Assert(released && ReferenceEquals(field, original) && writes == 2);
            });
        }
        Case("SYNTHETIC/font and material restore independently when setter takes over", () =>
        {
            var originalFont = new object(); var ownFont = new object(); var originalMaterial = new object(); var ownMaterial = new object(); var newerMaterial = new object();
            object? font = originalFont, material = originalMaterial;
            var f = new FontFieldLease<object>(font); var m = new FontFieldLease<object>(material);
            Assert(f.Publish(ownFont, () => font, v => font = v)); Assert(m.Publish(ownMaterial, () => material, v => material = v));
            Assert(f.Release(() => font, v => { font = v; material = newerMaterial; }, _ => true));
            Assert(m.Release(() => material, v => material = v, _ => true));
            Assert(ReferenceEquals(font, originalFont) && ReferenceEquals(material, newerMaterial));
        });
        Case("SYNTHETIC/repeated on-off does not accumulate lease state", () =>
        {
            var original = new object(); var own = new object(); object? current = original; var lease = new FontFieldLease<object>(current);
            for (int i = 0; i < 10000; i++) { Assert(lease.Publish(own, () => current, x => current = x)); Assert(lease.Release(() => current, x => current = x, _ => true)); }
            Assert(ReferenceEquals(current, original) && !lease.Assigned);
        });
        Case("SYNTHETIC/production work queue is bounded fair deduplicated and accepts late additions", () =>
        {
            var queue = new FontWorkQueue<int>(); var seen = new Dictionary<int, int>();
            for (int i = 0; i < 4096; i++) { queue.Add(i); queue.Add(i); }
            Assert(queue.Count == 4096);
            queue.Run(0, _ => throw new Exception());
            for (int n = 0; n < 64; n++) { int count = 0; queue.Run(64, i => { count++; seen.TryGetValue(i, out int old); seen[i] = old + 1; queue.Add(i); }); Assert(count == 64); }
            Assert(seen.Count == 4096 && seen.Values.All(v => v == 1));
            queue.Add(5000); Assert(queue.Count == 4097); int visits = 0; queue.Run(10000, _ => visits++); Assert(visits == 4097 && queue.Count == 0);
        });
        Case("SYNTHETIC/production native frames commit after native first font differs", () =>
        {
            var frames = new FontNativeFrames(); var frame = frames.Enter(1); var before = new object(); var incoming = new object(); var own = new object(); object? field = before;
            field = incoming; // The original native setter executes first.
            Assert(frames.Exit(frame, 1, true)); var lease = new FontFieldLease<object>(field);
            Assert(lease.Publish(own, () => field, v => field = v)); Assert(lease.Release(() => field, v => field = v, _ => true)); Assert(ReferenceEquals(field, incoming));
        });
        foreach (string fault in new[] { "nested-exception", "language-cutaway-return", "out-of-order", "cancel" })
        {
            string mode = fault;
            Case("SYNTHETIC/production nested native scope rejects stale publication/" + mode, () =>
            {
                var frames = new FontNativeFrames(); var outer = frames.Enter(10); var inner = frames.Enter(10);
                if (mode == "out-of-order") { Assert(!frames.Exit(outer, 10, true) && frames.Depth == 0); return; }
                if (mode == "cancel") { frames.Cancel(); Assert(!frames.Exit(inner, 10, true) && frames.Depth == 0); return; }
                Assert(!frames.Exit(inner, mode == "language-cutaway-return" ? 12 : 10, mode != "nested-exception"));
                Assert(!frames.Exit(outer, mode == "language-cutaway-return" ? 12 : 10, true) && frames.Depth == 0);
            });
        }
        Case("SYNTHETIC/nested successful native calls publish once at outer completion", () =>
        {
            var frames = new FontNativeFrames(); var outer = frames.Enter(7); var inner = frames.Enter(7); Assert(!frames.Exit(inner, 7, true) && frames.Depth == 1); Assert(frames.Exit(outer, 7, true) && frames.Depth == 0);
        });
    }

    // Abstract state supplied to the production generic cache. These are not Unity/native objects.
    /// <summary>Capture a synthetic style's font references and visual state for structural equality and drift checks.</summary>
    /// <param name="Font">Original font reference in the source style.</param>
    /// <param name="Replacement">Substitute font reference selected for the private copy.</param>
    /// <param name="Weight">Effective face weight represented by the fixture.</param>
    /// <param name="Size">Source point size.</param>
    /// <param name="LineHeight">Source line height.</param>
    /// <param name="Border">Border geometry sampled from the source style.</param>
    /// <param name="Margin">Outer margin retained by the private copy.</param>
    /// <param name="Padding">Inner padding retained by the private copy.</param>
    /// <param name="Overflow">Overflow policy retained by the private copy.</param>
    /// <param name="Alignment">Text alignment retained by the private copy.</param>
    /// <param name="Color">Source text color discriminator.</param>
    /// <param name="Background">Borrowed background object.</param>
    /// <param name="CursorClip">Cursor clipping state for the source style.</param>
    /// <param name="ContentOffset">Source content offset discriminator.</param>
    /// <param name="Wrap">Whether the source wraps text.</param>
    /// <param name="RichText">Whether the source permits rich text.</param>
    /// <param name="NativeIdentity">Identity discriminator for the underlying native style.</param>
    private readonly record struct StyleState(object? Font, object? Replacement, int Weight, int Size, float LineHeight,
        int Border, int Margin, int Padding, int Overflow, int Alignment, int Color, object? Background,
        int CursorClip, int ContentOffset, bool Wrap, bool RichText, int NativeIdentity);
    /// <summary>Mutable test style whose state and liveness are tracked by the real cache.</summary>
    private sealed class StyleNode
    {
        /// <summary>Simulated native liveness flag used during cache cleanup.</summary>
        internal bool Alive = true;
        /// <summary>Captured visual identity used to compare source and derived styles.</summary>
        internal StyleState State;
    }
    /// <summary>Isolated cache with injectable capture, creation and synchronization callbacks.</summary>
    private sealed class CacheScenario : IDisposable
    {
        /// <summary>Controls whether the synthetic font effect is active.</summary>
        internal bool Active = true;
        /// <summary>Number of source snapshots taken during this scenario.</summary>
        internal int Captures;
        /// <summary>Optional callbacks that simulate failures or nested activity at each cache phase.</summary>
        internal Action? OnCapture, OnCreate, OnSync;
        /// <summary>Production style cache configured with the scenario's read, create and restore operations.</summary>
        internal readonly ImguiStyleCache<StyleNode, StyleState> Cache;
        /// <summary>Wire synthetic style state into the actual cache under test.</summary>
        internal CacheScenario()
        {
            Cache = new ImguiStyleCache<StyleNode, StyleState>(() => Active, n => n.Alive, n => { Captures++; OnCapture?.Invoke(); return n.State; },
                n => { OnCreate?.Invoke(); return new StyleNode { State = n.State }; }, (n, s) => { OnSync?.Invoke(); n.State = s; });
        }
        /// <summary>Release tracked styles by exercising the cache's own disposal code.</summary>
        public void Dispose() => Cache.Dispose();
    }
    /// <summary>Create a live source style with a distinct initial visual value.</summary>
    /// <param name="value">Native-style identity discriminator used to distinguish otherwise equal fixture values.</param>
    /// <returns>A live style node initialized with independent borrowed references.</returns>
    private static StyleNode Source(int value = 1) => new() { State = new(new object(), new object(), 400, 20, 24, 1, 2, 3, 4, 5, 6, new object(), 7, 8, true, true, value) };
    /// <summary>Check repeated lookups, source drift, failed refresh and cleanup without a Unity scene.</summary>
    /// <param name="Case">Registers a named assertion with the runner and preserves its original exception on failure.</param>
    private static void ImguiCacheCases(Action<string, Action> Case)
    {
        Case("SYNTHETIC/production IMGUI cache reuses one private object for 4096 frames of draw cursor selection and measurement", () =>
        {
            using var run = new CacheScenario(); var source = Source(); var before = source.State; var style = run.Cache.Resolve(source);
            Assert(style != null && !ReferenceEquals(source, style));
            for (int frame = 0; frame < 4096; frame++)
                for (int operation = 0; operation < 6; operation++) Assert(ReferenceEquals(style, run.Cache.Resolve(source)));
            Assert(run.Cache.Created == 1 && run.Cache.Synchronized == 1 && run.Cache.Reused == 4096 * 6 && source.State.Equals(before));
        });
        Case("SYNTHETIC/production IMGUI cache isolates different sources with identical state", () =>
        {
            using var run = new CacheScenario(); var a = Source(); var b = new StyleNode { State = a.State };
            var first = run.Cache.Resolve(a)!; var second = run.Cache.Resolve(b)!;
            Assert(!ReferenceEquals(first, second)); a.State = a.State with { Size = 42 }; Assert(ReferenceEquals(first, run.Cache.Resolve(a)));
            Assert(first.State.Size == 42 && second.State.Size == 20 && b.State.Size == 20 && run.Cache.Created == 2);
        });
        var changes = new (string Name, Func<StyleState, StyleState> Change)[]{
            ("font",s=>s with{Font=new object()}),("replacement-font",s=>s with{Replacement=new object()}),("weight",s=>s with{Weight=700}),
            ("font-size",s=>s with{Size=32}),("line-height",s=>s with{LineHeight=40}),("border",s=>s with{Border=31}),
            ("margin",s=>s with{Margin=32}),("padding",s=>s with{Padding=33}),("overflow",s=>s with{Overflow=34}),
            ("alignment",s=>s with{Alignment=35}),("state-color",s=>s with{Color=36}),("state-background",s=>s with{Background=new object()}),
            ("cursor-clip",s=>s with{CursorClip=37}),("content-offset",s=>s with{ContentOffset=38}),
            ("word-wrap",s=>s with{Wrap=false}),("rich-text",s=>s with{RichText=false}),("native-identity",s=>s with{NativeIdentity=2})};
        foreach (var change in changes)
        {
            var mutation = change;
            Case("SYNTHETIC/production IMGUI cache synchronizes changed snapshot in existing private instance/" + change.Name, () =>
            {
                using var run = new CacheScenario(); var source = Source(); var style = run.Cache.Resolve(source)!;
                source.State = mutation.Change(source.State); var newer = source.State;
                Assert(ReferenceEquals(style, run.Cache.Resolve(source)) && style.State.Equals(newer) && source.State.Equals(newer));
                for (int i = 0; i < 1000; i++) Assert(ReferenceEquals(style, run.Cache.Resolve(source)));
                Assert(run.Cache.Created == 1 && run.Cache.Synchronized == 2);
            });
        }
        Case("SYNTHETIC/production IMGUI language cutaway unwraps private style and preserves newer third-party source", () =>
        {
            using var run = new CacheScenario(); var source = Source(); var style = run.Cache.Resolve(source)!;
            for (int i = 0; i < 1000; i++)
            {
                run.Active = false; source.State = source.State with { Size = i + 10 };
                Assert(ReferenceEquals(source, run.Cache.Resolve(source)) && ReferenceEquals(source, run.Cache.Resolve(style)));
                run.Active = true; Assert(ReferenceEquals(style, run.Cache.Resolve(style)) && style.State.Size == i + 10 && source.State.Size == i + 10);
            }
            Assert(run.Cache.Created == 1 && run.Cache.Synchronized == 1001);
        });
        Case("SYNTHETIC/production IMGUI own-style and nested lookups cannot create wrapper chains", () =>
        {
            using var run = new CacheScenario(); var source = Source(); var style = run.Cache.Resolve(source)!;
            for (int depth = 0; depth < 4096; depth++) Assert(ReferenceEquals(style, run.Cache.Resolve(style)));
            Assert(ReferenceEquals(source, ImguiStyleCache<StyleNode, StyleState>.Original(style)) && run.Cache.Created == 1);
        });
        foreach (string phase in new[] { "capture", "create", "synchronize" })
        {
            string at = phase;
            Case("SYNTHETIC/production IMGUI reentry before publication safely uses original/" + phase, () =>
            {
                using var run = new CacheScenario(); var source = Source(); int reentries = 0;
                Action callback = () => { reentries++; Assert(ReferenceEquals(source, run.Cache.Resolve(source))); };
                if (at == "capture") run.OnCapture = callback; else if (at == "create") run.OnCreate = callback; else run.OnSync = callback;
                var style = run.Cache.Resolve(source); Assert(!ReferenceEquals(style, source) && run.Cache.Created == 1 && run.Cache.Reentered == reentries && reentries > 0);
            });
        }
        Case("SYNTHETIC/production IMGUI source mutation during sync wins over stale private snapshot", () =>
        {
            using var run = new CacheScenario(); var source = Source(); run.OnSync = () => { run.OnSync = null; source.State = source.State with { Size = 99, Color = 100 }; };
            Assert(ReferenceEquals(source, run.Cache.Resolve(source)) && source.State.Size == 99);
            var style = run.Cache.Resolve(source)!; Assert(!ReferenceEquals(style, source) && style.State.Equals(source.State) && run.Cache.Created == 1 && run.Cache.Synchronized == 2);
        });
        foreach (string phase in new[] { "capture", "create", "synchronize", "dispose" })
        {
            string at = phase;
            Case("SYNTHETIC/production IMGUI mid-resolution language or disposal prevents publication/" + phase, () =>
            {
                using var run = new CacheScenario(); var source = Source(); var before = source.State;
                Action stop = () => run.Active = false;
                if (at == "capture") run.OnCapture = stop; else if (at == "create") run.OnCreate = stop; else if (at == "dispose") run.OnSync = () => run.Cache.Dispose(); else run.OnSync = stop;
                Assert(ReferenceEquals(source, run.Cache.Resolve(source)) && source.State.Equals(before));
            });
        }
        Case("SYNTHETIC/production IMGUI failed sync retries the same unpublished object", () =>
        {
            using var run = new CacheScenario(); var source = Source(); run.OnSync = () => throw new InvalidOperationException("SYNTHETIC sync failure");
            bool threw = false; try { run.Cache.Resolve(source); } catch (InvalidOperationException) { threw = true; }
            Assert(threw && run.Cache.Created == 1);
            run.OnSync = null; var style = run.Cache.Resolve(source); Assert(!ReferenceEquals(source, style) && style!.State.Equals(source.State) && run.Cache.Created == 1);
        });
        Case("SYNTHETIC/production IMGUI null and dead-source bypass never capture native state", () =>
        {
            using var run = new CacheScenario(); var source = Source(); source.Alive = false;
            Assert(run.Cache.Resolve(null) == null && ReferenceEquals(source, run.Cache.Resolve(source)) && run.Captures == 0 && run.Cache.Created == 0);
        });
        Case("SYNTHETIC/production IMGUI invalid private lifetime rebuilds once and unwraps old object", () =>
        {
            using var run = new CacheScenario(); var source = Source(); var old = run.Cache.Resolve(source)!; old.Alive = false;
            var style = run.Cache.Resolve(source)!; Assert(!ReferenceEquals(old, style) && run.Cache.Created == 2);
            for (int i = 0; i < 1000; i++) Assert(ReferenceEquals(style, run.Cache.Resolve(old)));
            Assert(run.Cache.Created == 2); source.Alive = false; int captures = run.Captures;
            Assert(ReferenceEquals(source, run.Cache.Resolve(style)) && run.Captures == captures);
        });
        Case("SYNTHETIC/production IMGUI disposed cache and new lifecycle unwrap retained old private style", () =>
        {
            var source = Source(); using var first = new CacheScenario(); var old = first.Cache.Resolve(source)!; first.Cache.Dispose();
            Assert(ReferenceEquals(source, first.Cache.Resolve(old))); source.State = source.State with { Padding = 77 };
            using var next = new CacheScenario(); var style = next.Cache.Resolve(old)!;
            Assert(!ReferenceEquals(style, old) && !ReferenceEquals(style, source) && style.State.Padding == 77 && next.Cache.Created == 1);
            Assert(ReferenceEquals(source, ImguiStyleCache<StyleNode, StyleState>.Original(style)));
        });
        Case("SYNTHETIC/production IMGUI weak cache does not root unreachable source-private cycles", () =>
        {
            using var run = new CacheScenario(); var weak = UnrootedStyles(run);
            for (int i = 0; i < 3 && weak.Any(w => w.IsAlive); i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
            Assert(weak.All(w => !w.IsAlive) && run.Cache.Created == 64);
            GC.KeepAlive(run);
        });
    }
    /// <summary>Construct weakly rooted styles outside the caller's frame for collection checks.</summary>
    /// <param name="run">Style-cache scenario whose temporary source and copy may be collected after this call.</param>
    /// <returns>Weak references to the temporary styles for the lifetime check.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference[] UnrootedStyles(CacheScenario run)
    {
        var weak = new List<WeakReference>();
        for (int i = 0; i < 64; i++) { var source = Source(i); var style = run.Cache.Resolve(source)!; weak.Add(new(source)); weak.Add(new(style)); }
        return weak.ToArray();
    }
}
