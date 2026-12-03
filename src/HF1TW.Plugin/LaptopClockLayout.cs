using System;
using System.Reflection;
using TMPro;
using UnityEngine;

namespace HF1TW.Plugin
{
    /// <summary>Lets the native autosizer fit the Iansui laptop time on one line during an existing
    /// 3D mesh pass. The verified host stores the date in a separate field. No text, transform,
    /// size range or persisted preference is changed.</summary>
    internal sealed class LaptopClockLayout
    {
        /// <summary>Host component and exact serialized time slot verified at font binding.</summary>
        private readonly Component owner;
        /// <summary>Live target whose normal mesh caller owns the temporary layout scope.</summary>
        private readonly TextMeshPro time;
        /// <summary>Host time reference and the native boolean read directly by GenerateTextMesh.</summary>
        private readonly FieldInfo slot, wrapping;
        /// <summary>True only after this scope has changed the original wrapping value from true to false.</summary>
        private bool borrowed;

        /// <summary>Retains the verified references for this particular font lease.</summary>
        /// <param name="owner">LaptopDate instance on the time field's parent.</param>
        /// <param name="time">Exact 3D time label recorded by the owner.</param>
        /// <param name="slot">Validated native timeText field, rechecked before each layout borrow.</param>
        /// <param name="wrapping">TMP backing field whose public setter would dirty the mesh currently being generated.</param>
        private LaptopClockLayout(Component owner, TextMeshPro time, FieldInfo slot, FieldInfo wrapping)
        { this.owner = owner; this.time = time; this.slot = slot; this.wrapping = wrapping; }

        /// <summary>Identifies the actual component relationship in the loaded game. A different
        /// label, missing owner or different layout remains with native TMP behavior.</summary>
        /// <param name="label">Newly bound Iansui 3D label.</param>
        /// <param name="ownerType">LaptopDate type from the selected game assembly.</param>
        /// <returns>A local layout lease only for the exact time field.</returns>
        internal static LaptopClockLayout? Find(TextMeshPro label, Type? ownerType)
        {
            var parent = label.gameObject.transform.parent;
            if (parent == null || ownerType == null) return null;
            foreach (var component in parent.GetComponents<Component>())
            {
                if (component == null || component.GetType() != ownerType) continue;
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                var slot = ownerType.GetField("timeText", fields);
                if (slot == null || slot.FieldType != typeof(TextMeshPro)) throw new MissingFieldException(ownerType.FullName, "TextMeshPro timeText");
                if (!ReferenceEquals(slot.GetValue(component), label)) continue;
                var wrapping = typeof(TMP_Text).GetField("m_enableWordWrapping", fields);
                if (wrapping == null || wrapping.FieldType != typeof(bool)) throw new MissingFieldException(typeof(TMP_Text).FullName, "Boolean m_enableWordWrapping");
                return new LaptopClockLayout(component, label, slot, wrapping);
            }
            return null;
        }

        /// <summary>Temporarily selects unwrapped layout using the label's existing auto-size limits.
        /// Nested mesh passes inherit the outer value without taking ownership of its restoration.</summary>
        /// <returns>True when the matching mesh finalizer must return the borrowed value.</returns>
        internal bool Begin()
        {
            if (borrowed || owner == null || time == null || !time.enableAutoSizing || !time.enableWordWrapping ||
                time.fontSizeMin >= time.fontSizeMax || !ReferenceEquals(time.gameObject.transform.parent, owner.gameObject.transform) ||
                !ReferenceEquals(slot.GetValue(owner), time)) return false;
            wrapping.SetValue(time, false);
            borrowed = true;
            return true;
        }

        /// <summary>Restores the original setting after a normal return, exception or early font
        /// release. Direct field access avoids scheduling another layout from inside its own finalizer.</summary>
        internal void End()
        {
            if (!borrowed) return;
            if (time != null && !time.enableWordWrapping) wrapping.SetValue(time, true);
            borrowed = false;
        }
    }
}
