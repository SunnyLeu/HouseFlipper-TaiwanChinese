using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HF1TW.Plugin
{
    // Pooled native options must recover their own style without overwriting a later owner.
    /// <summary>Temporarily disables one unavailable native font option and restores only visual or navigation state it owns.</summary>
    internal sealed class WorkshopOptionLease : IDisposable
    {
        /// <summary>Borrowed native dropdown control whose interactive state was changed by the module.</summary>
        internal readonly Selectable Selectable;
        /// <summary>Native and module-applied states used to preserve a subsequent external change.</summary>
        private readonly bool originalInteractable, appliedInteractable;
        /// <summary>Text labels that received a temporary disabled appearance.</summary>
        private readonly TMP_Text[] labels;
        /// <summary>Original label colors for each corresponding borrowed control.</summary>
        private readonly Color[] originals;
        /// <summary>The native control's disabled color used during this lease.</summary>
        private readonly Color disabled;
        /// <summary>Indicates that this lease actually changed the visual state and may attempt restoration.</summary>
        private readonly bool styled;
        /// <summary>Native navigation after the container finishes building neighbors and the replacement owned by this menu.</summary>
        private Navigation? previousNavigation, appliedNavigation;
        /// <summary>Captures the original selectable and label styles before showing an unavailable font choice.</summary>
        /// <param name="selectable">Native option control whose enabled state and navigation are leased.</param>
        /// <param name="labels">Text components used to display the option's enabled or unavailable appearance.</param>
        /// <param name="enabled">Whether this option is currently eligible for selection.</param>
        internal WorkshopOptionLease(Selectable selectable, TMP_Text[] labels, bool enabled)
        {
            Selectable = selectable; this.labels = labels;
            originalInteractable = selectable.interactable; appliedInteractable = enabled && originalInteractable;
            originals = labels.Select(label => label.color).ToArray(); disabled = selectable.colors.disabledColor; styled = !enabled;
            selectable.interactable = appliedInteractable;
            if (!enabled) foreach (var label in labels) label.color = disabled;
        }
        /// <summary>Connects the actual ordered available entries after the native container has assigned all links.
        /// Cursor-mode containers normally disable these links. Both endpoints remain within the open list.</summary>
        internal static Selectable? ConnectAvailable(WorkshopOptionLease[] ordered)
        {
            var available = ordered.Where(item => item.Selectable != null && item.Selectable.IsInteractable()).ToArray();
            for (int i = 0; i < available.Length; ++i)
            {
                var entry = available[i];
                entry.previousNavigation = entry.Selectable.navigation;
                var navigation = new Navigation { mode = Navigation.Mode.Explicit,
                    selectOnUp = i > 0 ? available[i - 1].Selectable : null,
                    selectOnDown = i + 1 < available.Length ? available[i + 1].Selectable : null };
                entry.appliedNavigation = navigation;
                entry.Selectable.navigation = navigation;
            }
            return available.Length == 0 ? null : available[0].Selectable;
        }
        /// <summary>Restores only the interactability and colors still owned by this lease when a pooled entry is reused.</summary>
        public void Dispose()
        {
            if (Selectable != null && previousNavigation.HasValue && appliedNavigation.HasValue &&
                Selectable.navigation.Equals(appliedNavigation.Value)) Selectable.navigation = previousNavigation.Value;
            if (Selectable != null && Selectable.interactable == appliedInteractable) Selectable.interactable = originalInteractable;
            for (int i = 0; i < labels.Length; ++i)
                if (styled && labels[i] != null && labels[i].color.Equals(disabled)) labels[i].color = originals[i];
        }
    }
}
