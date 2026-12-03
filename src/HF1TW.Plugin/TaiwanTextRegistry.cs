using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace HF1TW.Plugin
{
    // Bounded incremental scene traversal covers inactive and late native-created TextMesh too.
    // No per-frame Resources.FindObjectsOfTypeAll or fixed lifetime cap of 64 labels.
    /// <summary>Discovers supported text components incrementally in loaded scenes and supplies them to the font coordinator.</summary>
    internal sealed class TaiwanTextRegistry
    {
        /// <summary>Incremental traversal backlog of discovered transforms.</summary>
        private readonly Queue<Transform> pending = new Queue<Transform>();
        /// <summary>Transform IDs pending traversal and scene IDs already registered for discovery.</summary>
        private readonly HashSet<int> queued = new HashSet<int>(), scenes = new HashSet<int>();
        /// <summary>Coordinator receiving eligible native text components.</summary>
        private readonly TaiwanFontRuntime runtime;
        /// <summary>Weak references supporting immediate refresh of existing labels without retaining destroyed objects.</summary>
        private readonly List<WeakReference<Component>> known = new List<WeakReference<Component>>();
        /// <summary>Weak identity index preventing multiple entries for the same live component.</summary>
        private readonly ConditionalWeakTable<Component, object> knownIds = new ConditionalWeakTable<Component, object>();
        /// <summary>Returns live known targets and drops destroyed or unloaded registrations.</summary>
        internal Component[] Targets
        {
            get
            {
                var live = new List<Component>();
                for (int i = known.Count - 1; i >= 0; --i)
                    if (known[i].TryGetTarget(out var target) && target != null && runtime.Loaded(target)) { if (target.gameObject.activeInHierarchy) live.Add(target); }
                    else known.RemoveAt(i);
                return live.ToArray();
            }
        }
        /// <summary>Unity time for the next fallback discovery of scenes with late-created controls.</summary>
        private float nextDiscovery;
        /// <summary>Number of registered scenes in the active discovery cycle.</summary>
        internal int SceneCount => scenes.Count;
        /// <summary>Maintains incremental scene roots and weak references to observed text targets for this coordinator.</summary>
        /// <param name="runtime">Font coordinator to receive eligible components discovered in loaded scenes.</param>
        internal TaiwanTextRegistry(TaiwanFontRuntime runtime) { this.runtime = runtime; }
        /// <summary>Requeues loaded scenes and the persistent plugin scene while preserving live known components.</summary>
        internal void Reset()
        {
            known.RemoveAll(reference => !reference.TryGetTarget(out var target) || target == null || !runtime.Loaded(target));
            pending.Clear(); queued.Clear(); scenes.Clear();
            for (int i = 0; i < SceneManager.sceneCount; i++) Add(SceneManager.GetSceneAt(i));
            if (TaiwanChinesePlugin.Instance != null) Add(TaiwanChinesePlugin.Instance.gameObject.scene);
        }
        /// <summary>Checks currently loaded roots once at a restoration boundary, including inactive and persistent components.</summary>
        internal static void VisitLegacyCopies(Action<Component> visit)
        {
            var seen = new HashSet<int>();
            void Visit(Scene scene)
            {
                if (!scene.IsValid() || !scene.isLoaded || !seen.Add(scene.handle)) return;
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var text in root.transform.GetComponentsInChildren<Text>(true)) if (text != null) visit(text);
                    foreach (var mesh in root.transform.GetComponentsInChildren<TextMesh>(true)) if (mesh != null) visit(mesh);
                }
            }
            for (int i = 0; i < SceneManager.sceneCount; i++) Visit(SceneManager.GetSceneAt(i));
            if (TaiwanChinesePlugin.Instance != null) Visit(TaiwanChinesePlugin.Instance.gameObject.scene);
        }
        /// <summary>Queues a loaded scene once without eagerly traversing every component in it.</summary>
        /// <param name="scene">Unity scene whose loaded or unloaded objects affect incremental font discovery.</param>
        internal void Add(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            scenes.Add(scene.handle);
            foreach (var root in scene.GetRootGameObjects()) Queue(root.transform);
        }
        /// <summary>Adds a live transform only once to the pending traversal.</summary>
        /// <param name="transform">Scene hierarchy node to queue for incremental discovery.</param>
        private void Queue(Transform transform) { if (transform != null && queued.Add(transform.GetInstanceID())) pending.Enqueue(transform); }
        /// <summary>Removes a departing scene's registration so a later scene load can be observed again.</summary>
        /// <param name="scene">Unity scene whose loaded or unloaded objects affect incremental font discovery.</param>
        internal void Remove(Scene scene) { scenes.Remove(scene.handle); }
        /// <summary>Discovers targets in bounded batches and hands eligible components to the active coordinator.</summary>
        internal void Tick()
        {
            if (pending.Count == 0 && Time.unscaledTime >= nextDiscovery) { nextDiscovery = Time.unscaledTime + 3; Reset(); }
            int budget = 32;
            while (budget-- != 0 && pending.Count != 0)
            {
                var transform = pending.Dequeue(); if (transform == null) continue;
                queued.Remove(transform.GetInstanceID());
                if (!runtime.Loaded(transform)) continue;
                foreach (var component in transform.GetComponents<TMP_Text>().Cast<Component>().Concat(transform.GetComponents<Text>()).Concat(transform.GetComponents<TextMesh>()))
                { if (!knownIds.TryGetValue(component, out _)) { knownIds.Add(component, new object()); known.Add(new WeakReference<Component>(component)); } runtime.Apply(component); }
                for (int i = 0; i < transform.childCount; i++) Queue(transform.GetChild(i));
            }
        }
    }
}
