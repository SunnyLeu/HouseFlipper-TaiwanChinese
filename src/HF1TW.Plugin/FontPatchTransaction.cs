using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HF1TW.Plugin
{
    // The same bounded traversal and call-scope machinery is exercised without Unity in offline tests.
    /// <summary>Compares live target references by identity regardless of Unity's destroyed-object equality override.</summary>
    /// <typeparam name="T">Managed reference type whose identity must remain independent of overloaded native equality.</typeparam>
    internal sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
    {
        /// <summary>Reusable comparer for dictionaries and sets of this reference type.</summary>
        internal static readonly ReferenceComparer<T> Instance = new ReferenceComparer<T>();
        /// <summary>Determines whether two references denote the exact same managed instance.</summary>
        /// <param name="a">Managed reference to compare by object identity.</param>
        /// <param name="b">Managed reference to compare by object identity.</param>
        /// <returns>True when both arguments are the same managed reference.</returns>
        public bool Equals(T? a, T? b) => ReferenceEquals(a, b);
        /// <summary>Returns the identity hash without invoking a target's overridable hash code.</summary>
        /// <param name="value">Reference whose runtime identity hash is required.</param>
        /// <returns>Identity-based hash suitable for a reference-keyed dictionary.</returns>
        public int GetHashCode(T value) => RuntimeHelpers.GetHashCode(value);
    }
    /// <summary>Applies a group of owned callbacks and independently verifies the full group or its rollback.</summary>
    internal static class I2FontPatchTransaction
    {
        /// <summary>Returns true only when every planned hook passes ownership and readback. A failed install attempts reverse removal and reports rollback separately.</summary>
        /// <typeparam name="T">One verified hook plan interpreted by the installation, removal and readback delegates.</typeparam>
        /// <param name="plans">Ordered hook plans being installed or validated as a group.</param>
        /// <param name="ownersSafe">Observes whether the current callback ownership permits the transaction.</param>
        /// <param name="apply">Installs the callbacks specified by one plan.</param>
        /// <param name="remove">Removes only callbacks belonging to the supplied plan.</param>
        /// <param name="ownPatchPresent">Reads whether the callbacks for one plan are currently installed.</param>
        /// <param name="rollbackComplete">Receives whether attempted rollback left no owned hook behind.</param>
        /// <returns>True after verified installation; false on ownership refusal or failed installation.</returns>
        /// <remarks>An apply call can fail after adding part of a plan. The rollback visits plans in reverse order and checks remaining owned callbacks even for the throwing plan.</remarks>
        internal static bool Install<T>(IReadOnlyList<T> plans, Func<bool> ownersSafe, Action<T> apply, Action<T> remove,
            Func<T, bool> ownPatchPresent, out bool rollbackComplete)
        {
            rollbackComplete = true;
            if (!ownersSafe()) return false;
            try
            {
                foreach (var plan in plans) apply(plan);
                if (!ownersSafe()) throw new InvalidOperationException("PatchOwnershipChanged");
                foreach (var plan in plans) if (!ownPatchPresent(plan)) throw new InvalidOperationException("PatchReadbackFailed");
                return true;
            }
            catch (Exception primaryFailure)
            {
                HF1TW.Core.DebugSafeException.ReportLocal(primaryFailure, "I2FontLease.Apply");
                // Include the throwing plan: a tool may throw after installing only part of it.
                for (int i = plans.Count - 1; i >= 0; i--) try { remove(plans[i]); } catch (Exception hf1Error) { HF1TW.Core.DebugSafeException.ReportLocal(hf1Error, "I2FontLease"); rollbackComplete = false; }
                foreach (var plan in plans) try { if (ownPatchPresent(plan)) rollbackComplete = false; } catch (Exception hf1Error) { HF1TW.Core.DebugSafeException.ReportLocal(hf1Error, "I2FontLease"); rollbackComplete = false; }
                return false;
            }
        }
    }
}
