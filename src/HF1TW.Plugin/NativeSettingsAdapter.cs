using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HF1TW.Core;
using HF1TW.Compatibility;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace HF1TW.Plugin
{
    // Native templates and the native subview/ComboBombo/Popup services are reused.
    // The extra category has its own Button and router, never an official enum value.
    /// <summary>Owns the verified native settings hooks and private workshop pages for this plugin instance.</summary>
    internal sealed class NativeSettingsAdapter : IDisposable
    {
        /// <summary>Harmony owner reserved for native workshop controls; other modules' settings hooks remain independent.</summary>
        private const string Owner = ModuleIdentity.Id + ".workshop";
        /// <summary>Reflection flags for the reviewed native instance fields, including nonpublic inherited declarations.</summary>
        private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        /// <summary>Current settings adapter for static native callbacks; cleared when this owner is detached.</summary>
        private static NativeSettingsAdapter? current;
        /// <summary>Player preferences, capability state and diagnostics backing this adapter.</summary>
        private readonly WorkshopRuntime runtime;
        /// <summary>Native current-dialog slot read by the verified ShowMainMenuPopup guard.</summary>
        private FieldInfo? currentPopup;
        /// <summary>Currently loaded game assembly used to resolve native controls and verify callback targets.</summary>
        private readonly Assembly game;
        /// <summary>Instance used solely for the workshop owner's callbacks.</summary>
        private readonly Harmony harmony = new Harmony(Owner);
        /// <summary>Owned pages indexed by the specific settings-view instance.</summary>
        private readonly Dictionary<int, Page> pages = new Dictionary<int, Page>();
        /// <summary>Permitted generated font selection callbacks paired with installed-source availability.</summary>
        private readonly Dictionary<Action, bool> options = new Dictionary<Action, bool>();
        /// <summary>Availability of currently attached native dropdown button instances.</summary>
        private readonly Dictionary<int, bool> optionButtons = new Dictionary<int, bool>();
        /// <summary>Tracks temporary interactivity and style on pooled dropdown entries.</summary>
        private readonly Dictionary<int, WorkshopOptionLease> optionLeases = new Dictionary<int, WorkshopOptionLease>();
        /// <summary>Owned redirect components attached when a native item is unavailable.</summary>
        private readonly Dictionary<int, WorkshopUnavailableOption> optionFocus = new Dictionary<int, WorkshopUnavailableOption>();
        /// <summary>Attempted methods tracked before patch publication for precise rollback.</summary>
        private readonly List<MethodInfo> patched = new List<MethodInfo>();
        /// <summary>Methods verified in the current settings image before native hook installation.</summary>
        private readonly HashSet<MethodInfo> verified = new HashSet<MethodInfo>();
        /// <summary>Verified cloning behavior of each reviewed native component type.</summary>
        private readonly Dictionary<Type, NativeTemplateDisposition> componentKinds = new Dictionary<Type, NativeTemplateDisposition>();
        /// <summary>Preserves the original classification error for use at the affected template.</summary>
        private readonly Dictionary<Type, Exception> componentFailures = new Dictionary<Type, Exception>();
        /// <summary>Exact callback shapes used for installation and subsequent readback.</summary>
        private readonly List<FontPatchExpectation> hookPlans = new List<FontPatchExpectation>();
        /// <summary>Independent capability flags for selecting a local font and resetting preferences.</summary>
        private bool fontPickerAvailable = true, resetAvailable = true;
        /// <summary>Prevents abandoned settings callbacks from mutating disposed views.</summary>
        private bool disposed;
        /// <summary>Next scheduled update of displayed runtime observations.</summary>
        private float nextInformation;
        /// <summary>Schedules bounded hook-ownership observations and route-status reporting.</summary>
        private float nextOwnership, routeNoticeAfter;
        /// <summary>Counts native route events observed for workshop diagnostics.</summary>
        private int nativeEvents;
        /// <summary>Verified painter entry for the owned category's native visual state.</summary>
        private MethodInfo nativeMenuPaint = null!;
        /// <summary>Verified native field identifying the previous category for focus restoration.</summary>
        private FieldInfo nativeReturnButton = null!;
        /// <summary>Verified state field consumed by the native painter.</summary>
        private FieldInfo nativeMenuState = null!;
        /// <summary>Locates the currently loaded game assembly for binding native settings operations.</summary>
        /// <param name="runtime">Workshop coordinator that owns the view, saved player choices and feature state.</param>
        /// <exception cref="InvalidOperationException">The loaded game assembly cannot be identified uniquely.</exception>
        private NativeSettingsAdapter(WorkshopRuntime runtime)
        { this.runtime = runtime; game = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "Assembly-CSharp"); }
        /// <summary>Finds the named native field through the object's ancestry and preserves missing-field diagnostics.</summary>
        /// <param name="value">Native component instance containing the requested field or method.</param>
        /// <param name="name">Exact native member identifier used in the reflected lookup.</param>
        /// <returns>Value of the named native field, including null when the field itself is null.</returns>
        /// <exception cref="MissingFieldException">No matching instance field exists on the component or any base type.</exception>
        private static object? Field(object value, string name)
        {
            for (Type? type = value.GetType(); type != null; type = type.BaseType)
            { var field = type.GetField(name, InstanceFields | BindingFlags.DeclaredOnly); if (field != null) return field.GetValue(value); }
            throw Difference(new MissingFieldException(value.GetType().FullName, name), "field.exists:" + name, true, false);
        }
        /// <summary>Attaches the exact condition, expected value and actual observation to the original exception.</summary>
        /// <typeparam name="T">Exception type retained while attaching the observed structural difference.</typeparam>
        /// <param name="error">Original exception whose context and cause must be retained.</param>
        /// <param name="condition">Specific member, instruction or value that failed verification.</param>
        /// <param name="expected">Contract value used as the comparison baseline.</param>
        /// <param name="observed">Value or shape actually obtained from the current host or resource.</param>
        /// <returns>The same exception with the expected and observed values attached.</returns>
        private static T Difference<T>(T error, string condition, object? expected, object? observed) where T : Exception
        { error.Data["condition"] = condition; error.Data["expected"] = expected ?? "unknown"; error.Data["observed"] = observed ?? "null"; return error; }
        /// <summary>Resolves a unique native instance overload for the supplied arguments before invoking it.</summary>
        /// <param name="value">Native component instance containing the requested field or method.</param>
        /// <param name="name">Exact native member identifier used in the reflected lookup.</param>
        /// <param name="args">Arguments for the named native component method, in signature order.</param>
        /// <returns>Result returned by the requested native method, or null for void.</returns>
        /// <exception cref="AmbiguousMatchException">The supplied arguments match zero or multiple instance overloads.</exception>
        /// <exception cref="TargetInvocationException">The invoked native method threw. Its original exception remains available as the inner cause.</exception>
        private static object? Call(object value, string name, params object[] args)
        {
            var methods = value.GetType().GetMethods(InstanceFields).Where(m => m.Name == name && m.GetParameters().Length == args.Length && m.GetParameters().Select((p, i) => args[i] == null || p.ParameterType.IsInstanceOfType(args[i])).All(x => x)).ToArray();
            try
            {
                if (methods.Length != 1)
                {
                    var error = new AmbiguousMatchException("WorkshopNativeMethod:" + name);
                    error.Data["condition"] = "compatibleOverload.count"; error.Data["expected"] = 1; error.Data["observed"] = methods.Length;
                    error.Data["argument.types"] = string.Join(",", args.Select(a => a?.GetType().FullName ?? "null")); throw error;
                }
                return methods[0].Invoke(value, args);
            }
            catch (Exception error) { Context(error, "Invoke", value.GetType().FullName + "." + name, value.GetType().Assembly, "OperationRejected"); throw; }
        }
        /// <summary>Records the failing native operation, object or method, image identity and fallback decision on the error.</summary>
        /// <param name="error">Original exception whose context and cause must be retained.</param>
        /// <param name="stage">Operation boundary where this observation or failure occurred.</param>
        /// <param name="target">View or object identity relevant to the captured operation.</param>
        /// <param name="source">Loaded host assembly that supplied the affected native UI member.</param>
        /// <param name="outcome">Disposition of the affected capability after this decision.</param>
        private static void Context(Exception error, string stage, string? target, Assembly source, string outcome)
        {
            void Add(string key, object? value) { if (!error.Data.Contains(key)) error.Data[key] = value ?? "unknown"; }
            Add("feature", "WorkshopNativeSettings"); Add("workshop.stage", stage); Add("workshop.target", target);
            Add("workshop.sourceAssembly", source.FullName); Add("workshop.sourcePath", source.Location); Add("workshop.sourceMvid", source.ManifestModule.ModuleVersionId);
            Add("workshop.outcome", outcome);
        }
        /// <summary>Requires a component reference on the expected owned clone before using it for control wiring.</summary>
        /// <typeparam name="T">Required component type inside the private clone's hierarchy.</typeparam>
        /// <param name="clone">New workshop-owned copy whose inherited references or listeners must be isolated.</param>
        /// <param name="name">Exact native member identifier used in the reflected lookup.</param>
        /// <returns>Typed component belonging to the owned clone after ownership verification.</returns>
        /// <exception cref="InvalidOperationException">The field does not contain the required component type inside the cloned hierarchy.</exception>
        private static T OwnedField<T>(Component clone, string name) where T : Component
        {
            var field = Field(clone, name);
            var value = field as T ?? throw Difference(new InvalidOperationException("WorkshopCloneFieldMissing:" + name), "clone.field.type:" + name, typeof(T).FullName, field?.GetType().FullName);
            if (value.transform != clone.transform && !value.transform.IsChildOf(clone.transform)) throw Difference(new InvalidOperationException("WorkshopCloneReferenceEscaped:" + name), "clone.field.ownership:" + name, "clone or descendant", "external component id=" + value.GetInstanceID());
            return value;
        }
        /// <summary>Identifies a native text label belonging to the reviewed settings template.</summary>
        /// <param name="source">Original native control from which the owned clone obtains its structure.</param>
        /// <returns>Original native template's verified text label.</returns>
        /// <exception cref="InvalidOperationException">Neither the native text field nor the named Label child identifies a unique label.</exception>
        private static TMP_Text TemplateLabel(Component source)
        {
            var labels = source.GetType().GetFields(InstanceFields).Where(f => f.FieldType == typeof(TextMeshProUGUI)).Select(f => f.GetValue(source)).OfType<TMP_Text>().ToArray();
            if (labels.Length == 1) return labels[0];
            // The real AmbientOcclusion toggle has a null optional text field but
            // a unique owned Label child. Resolve that child rather than rejecting it.
            labels = source.GetComponentsInChildren<TMP_Text>(true).Where(t => t.gameObject.name == "Label").ToArray();
            if (labels.Length != 1) throw Difference(new InvalidOperationException("WorkshopSourceLabelUnavailable"), "template.label.count", 1, labels.Length);
            return labels[0];
        }
        /// <summary>Maps a validated template label to the corresponding text component of a cloned control.</summary>
        /// <param name="source">Original native control from which the owned clone obtains its structure.</param>
        /// <param name="clone">New workshop-owned copy whose inherited references or listeners must be isolated.</param>
        /// <returns>Text component corresponding to the original label inside the private clone.</returns>
        /// <exception cref="InvalidOperationException">The verified source label is outside its template, or its corresponding clone lacks a text component.</exception>
        private static TMP_Text CloneLabel(Component source, GameObject clone)
        {
            var label = TemplateLabel(source);
            var path = new Stack<int>(); var at = label.transform;
            while (at != source.transform) { if (at.parent == null) throw new InvalidOperationException("WorkshopLabelOutsideTemplate"); path.Push(at.GetSiblingIndex()); at = at.parent; }
            at = clone.transform; while (path.Count != 0) at = at.GetChild(path.Pop());
            return at.GetComponent<TMP_Text>() ?? throw new InvalidOperationException("WorkshopClonedLabelMissing");
        }
        /// <summary>Locates the left-hand native label without confusing it with the selected font value on the right.</summary>
        /// <param name="clone">New workshop-owned copy whose inherited references or listeners must be isolated.</param>
        /// <param name="valueLabel">Existing dropdown value control, excluded when resolving the title field.</param>
        /// <returns>Inherited title label on the clone, independently identified from the value label.</returns>
        /// <exception cref="InvalidOperationException">The clone has no usable direct Label child or its title aliases the value label.</exception>
        private static TMP_Text DropdownTitle(GameObject clone, TMP_Text valueLabel)
        {
            // SettingsDropdownOption.buttonLabel is the RIGHT value. The source
            // term Menu/ShadowsQuality belongs to its separate direct Label child.
            var title = clone.transform.Find("Label")?.GetComponent<TMP_Text>() ?? throw new InvalidOperationException("WorkshopDropdownTitleMissing");
            if (ReferenceEquals(title, valueLabel)) throw new InvalidOperationException("WorkshopDropdownTitleAliasesValue");
            return title;
        }
        /// <summary>Verifies the live settings contracts, installs owned callbacks and attaches to already initialized loaded views.</summary>
        /// <param name="runtime">Workshop coordinator that owns the view, saved player choices and feature state.</param>
        /// <returns>Adapter with its required settings hooks installed and available optional groups recorded.</returns>
        /// <exception cref="InvalidOperationException">An adapter already owns the native route, or required core UI bindings or their ownership cannot be verified.</exception>
        /// <remarks>A single catch-up pass attaches initialized settings views already in loaded scenes. Optional picker failure leaves the core route available. A core startup failure attempts to dispose partial UI ownership before rethrowing the original cause.</remarks>
        internal static NativeSettingsAdapter Start(WorkshopRuntime runtime)
        {
            if (current != null) throw new InvalidOperationException("WorkshopDuplicateAdapter");
            var adapter = new NativeSettingsAdapter(runtime); current = adapter;
            try
            {
                adapter.VerifyMethods(runtime.TakeStartupImage() ?? File.ReadAllBytes(adapter.game.Location));
                adapter.Hook(adapter.game.GetType("BaseMenuViewWithSidePanel", true)!.GetMethod("Init", InstanceFields)!, null, nameof(Initialised));
                adapter.Hook(adapter.game.GetType("MenuButtonPainter", true)!.GetMethod("Update", InstanceFields)!, null, nameof(NativeMenuPainted));
                if (adapter.fontPickerAvailable)
                    try
                    {
                        var item = adapter.game.GetType("ComboBomboItemButton", true)!;
                        adapter.Hook(item.GetMethod("Load", InstanceFields)!, null, nameof(ItemLoaded));
                        adapter.Hook(item.GetMethod("OnSubmit", InstanceFields)!, nameof(AllowItemInput), null);
                        adapter.Hook(item.GetMethod("OnPointerClick", InstanceFields)!, nameof(AllowItemInput), null);
                    }
                    catch (Exception error) { adapter.DisableFontPicker(error); }
                // A single catch-up observation, not a per-frame scene scan.
                foreach (var value in Resources.FindObjectsOfTypeAll(adapter.game.GetType("SettingsView", true)!))
                    if (value is Component component && component.gameObject.scene.IsValid() && component.gameObject.scene.isLoaded && (bool)(Call(component, "get_IsInitialised") ?? false)) adapter.TryAttach(component);
                runtime.Report("NativeSettingsRouteArmed"); return adapter;
            }
            catch (Exception error)
            {
                Context(error, "Start", "SettingsView", adapter.game, "NativeUiUnavailable; translation and fonts preserved");
                try { adapter.Dispose(); } catch (Exception cleanup) { Context(cleanup, "StartupCleanup", "SettingsView", adapter.game, "CleanupIncomplete; primary error preserved"); DebugSafeException.ReportLocal(cleanup, "Workshop.StartupCleanup"); }
                throw;
            }
        }
        /// <summary>Tracks the exact attempted callback before patching so a partial install can be rolled back and diagnosed.</summary>
        /// <param name="method">Verified native settings method on which the callbacks are installed.</param>
        /// <param name="prefix">Name of the adapter callback for this slot, or null if no callback is required.</param>
        /// <param name="postfix">Name of the adapter callback for this slot, or null if no callback is required.</param>
        /// <exception cref="MissingMethodException">The method is missing or outside the verified bindings.</exception>
        /// <exception cref="InvalidOperationException">Existing owners overlap this target or post-install callback readback fails.</exception>
        /// <remarks>The adapter tracks the attempted method before patching, so startup cleanup can inspect partially installed callbacks.</remarks>
        private void Hook(MethodInfo method, string? prefix, string? postfix)
        {
            try
            {
                if (method == null || !verified.Contains(method))
                {
                    var error = new MissingMethodException("WorkshopNativeHookIdentity"); error.Data["condition"] = "hook.methodVerified"; error.Data["expected"] = true; error.Data["observed"] = false; throw error;
                }
                var existing = Harmony.GetPatchInfo(method);
                if (existing != null && existing.Owners.Count != 0)
                {
                    var error = new InvalidOperationException("WorkshopNativeHookOverlap"); error.Data["condition"] = "hook.owners"; error.Data["expected"] = "none"; error.Data["observed"] = string.Join(",", existing.Owners); throw error;
                }
                MethodInfo? Method(string? name) => name == null ? null : typeof(NativeSettingsAdapter).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
                HarmonyMethod? Callback(string? name) => name == null ? null : new HarmonyMethod(Method(name)) { priority = Priority.Normal };
                // Track the attempted method before mutation, so partial Patch failures
                // still go through owner-specific cleanup and readback.
                patched.Add(method); hookPlans.Add(new FontPatchExpectation(method, Method(prefix), Method(postfix), null, null));
                harmony.Patch(method, prefix: Callback(prefix), postfix: Callback(postfix)); CheckHook(hookPlans.Last());
            }
            catch (Exception error) { Context(error, "Hook", method?.ToString(), game, "NativeUiUnavailable; own attempted hooks rolled back"); if (method != null) error.Data["method.token"] = method.MetadataToken; throw; }
        }
        /// <summary>Binds core controls, optional font selection and reset independently against one observed metadata image.</summary>
        /// <param name="image">Bytes already observed for the paired on-disk assembly.</param>
        /// <exception cref="InvalidOperationException">Required core methods, painter behavior or reflected field relationships cannot be uniquely verified.</exception>
        /// <remarks>Core, picker and reset checks reuse one host-image catalog. An unavailable picker or popup disables that optional UI group while the required core methods and clone ownership checks still apply.</remarks>
        private void VerifyMethods(byte[] image)
        {
            using (var catalog = new FontHookContract(game, image, game.ManifestModule.ModuleVersionId.ToString()))
            {
                void Bind(Func<string, bool> include) { foreach (var method in NativeSettingsMethods.Bind(catalog, include)) verified.Add(method); }
                Bind(type => type == "BaseMenuViewWithSidePanel" || type == "SettingsView" || type == "SettingsToggleOption");
                try { Bind(type => type == "ComboBomboItemButton" || type == "ComboBombo" || type == "SettingsDropdownOption" || type == "SettingsOption"); }
                catch (Exception error) { DisableFontPicker(error); }
                try
                {
                    Bind(type => type == "PopupManager");
                    var show = catalog.Module.Types.Single(t => t.FullName == "PopupManager").Methods.Single(m => m.Name == "ShowMainMenuPopup");
                    var currentField = (Mono.Cecil.FieldReference)show.Body.Instructions[1].Operand;
                    currentPopup = game.ManifestModule.ResolveField(currentField.MetadataToken.ToInt32());
                }
                catch (Exception error) { resetAvailable = false; Context(error, "ResetContract", "PopupManager", game, "ResetUnavailable; page and independent switches preserved"); DebugSafeException.ReportLocal(error, "Workshop.ResetContract"); runtime.Report("ResetUnavailable"); }

                // Field binding and template classification consume the same verified byte image.
                var metadata = catalog.Module;
                foreach (var type in metadata.Types.Where(t => NativeTemplatePolicy.ReviewedName(t.FullName) || NativeTemplatePolicy.PassiveGraphic(t)))
                {
                    Type runtimeType = game.GetType(type.FullName, true)!;
                    try { componentKinds.Add(runtimeType, NativeTemplatePolicy.Classify(type)); }
                    catch (Exception error) { componentFailures.Add(runtimeType, error); }
                }
                var painter = metadata.Types.Single(t => t.FullName == "MenuButtonPainter");
                var returnMethod = metadata.Types.Single(t => t.FullName == "SettingsView").Methods.Single(m => m.Name == "ReturnFocusToMenu");
                var returnField = returnMethod.Body.Instructions.Select(i => i.Operand).OfType<Mono.Cecil.FieldReference>().First(f => f.FieldType.FullName == "MenuButton");
                nativeReturnButton = game.ManifestModule.ResolveField(returnField.MetadataToken.ToInt32());
                NativeTemplatePolicy.Classify(painter);
                var update = painter.Methods.Single(m => m.Name == "Update");
                var paint = update.Body.Instructions.Select(i => i.Operand).OfType<Mono.Cecil.MethodReference>()
                    .First(m => m.DeclaringType.FullName == painter.FullName && m.Parameters.Count == 1).Resolve();
                // The reviewed native renderer touches only its state, owned image and
                // native colors. It does not read MenuButton, route or category enums.
                if (paint.Body.Instructions.Any(i => i.Operand is Mono.Cecil.FieldReference f && f.Name == "target")) throw new InvalidOperationException("WorkshopNativePaintTargetRead");
                nativeMenuPaint = catalog.Bind(paint);
                verified.Add(catalog.Bind(update));
                var stateField = paint.Body.Instructions.Select(i => i.Operand).OfType<Mono.Cecil.FieldReference>()
                    .Where(field => field.FieldType.FullName == paint.Parameters[0].ParameterType.FullName).GroupBy(field => field.FullName).Select(group => group.First()).Single();
                nativeMenuState = game.ManifestModule.ResolveField(stateField.MetadataToken.ToInt32());
            }
        }
        /// <summary>Updates an owned menu-button painter via its verified native representation of the selection state.</summary>
        /// <param name="painter">Native menu-state painter whose category appearance is being reconciled.</param>
        /// <param name="selection">Workshop category visual state to paint.</param>
        private void Paint(Component painter, WorkshopCategoryState selection)
        {
            var state = nativeMenuPaint.GetParameters()[0].ParameterType;
            nativeMenuPaint.Invoke(painter, new[] { Enum.Parse(state, selection.ToString()) });
        }
        /// <summary>Observes native painting and reapplies only the owned workshop category state when appropriate.</summary>
        /// <param name="__instance">Native menu painter after its original draw.</param>
        private static void NativeMenuPainted(Component __instance)
        {
            var adapter = current; if (adapter == null || adapter.disposed) return;
            foreach (var page in adapter.pages.Values)
                if (page.SuppressNativeSelection(__instance)) { adapter.UiAction(() => adapter.Paint(__instance, WorkshopCategoryState.None), "NativeCategoryPaint"); return; }
        }
        /// <summary>Reads back the exact native callback shape after installation.</summary>
        /// <param name="plan">Expected method and callbacks for one hook.</param>
        /// <exception cref="InvalidOperationException">The installation no longer has the expected callback identity or ordering.</exception>
        private void CheckHook(FontPatchExpectation plan)
        {
            var ownership = new FontPatchOwnership(Owner, Priority.Normal, new[] { plan }, Array.Empty<MethodBase>(), Array.Empty<FontPatchAllowance>());
            if (!ownership.Check(Harmony.GetPatchInfo, new[] { plan.Method }, true, out var conflict))
                throw Difference(new InvalidOperationException("WorkshopHookReadback"), "hook.exactCallbacks:" + plan.Method.Name, "own exact callbacks without foreign overlap", conflict?.Reason + ":" + conflict?.Kind);
        }
        /// <summary>Removes the owned hook only while its method and ownership still permit precise cleanup.</summary>
        /// <param name="plan">Expected method and callbacks for one hook.</param>
        /// <exception cref="InvalidOperationException">The callback is no longer safe to remove, remains installed after removal, or belongs to an unexpected use of this owner.</exception>
        private void RemoveHook(FontPatchExpectation plan)
        {
            foreach (var kind in new[] { FontPatchKind.Prefix, FontPatchKind.Postfix })
            {
                var callback = plan.Callback(kind); if (callback == null) continue;
                var patches = Harmony.GetPatchInfo(plan.Method);
                if (!FontPatchOwnership.Values(patches, kind).Any(p => p.owner == Owner && p.PatchMethod == callback)) continue;
                if (!FontPatchOwnership.MayRemoveCallback(patches, kind, Owner, callback, Priority.Normal))
                    throw Difference(new InvalidOperationException("WorkshopCleanupOwnershipChanged"), "cleanup.exactCallback:" + plan.Method.Name, "one own unchanged callback", "overlap or shape drift; preserved");
                harmony.Unpatch(plan.Method, callback);
                if (FontPatchOwnership.Values(Harmony.GetPatchInfo(plan.Method), kind).Any(p => p.owner == Owner && p.PatchMethod == callback)) throw new InvalidOperationException("WorkshopHookCleanupReadback");
            }
            if (Harmony.GetPatchInfo(plan.Method)?.Owners.Contains(Owner) == true)
                throw Difference(new InvalidOperationException("WorkshopUnexpectedOwnCallbackPreserved"), "cleanup.ownerAbsent:" + plan.Method.Name, "owner absent", "unrecognized own callback preserved for diagnosis");
        }
        /// <summary>Records loss of the optional dropdown and preserves remaining workshop controls.</summary>
        /// <param name="error">Original exception whose context and cause must be retained.</param>
        private void DisableFontPicker(Exception error)
        {
            fontPickerAvailable = false;
            Context(error, "FontPicker", "ComboBombo", game, "FontSelectionUnavailable; page and independent switches preserved"); DebugSafeException.ReportLocal(error, "Workshop.FontPicker"); runtime.Report("FontSelectionUnavailable");
            foreach (var plan in hookPlans.Where(p => p.Method.DeclaringType?.Name == "ComboBomboItemButton"))
                try { RemoveHook(plan); } catch (Exception cleanup) { DebugSafeException.ReportLocal(cleanup, "Workshop.FontPickerCleanup"); runtime.Report("NativeCleanupIncomplete"); }
        }
        /// <summary>Attempts one incremental settings-page attachment and reports genuine template or ownership errors.</summary>
        /// <param name="settings">Native settings component owning the workshop page.</param>
        private void TryAttach(Component settings)
        {
            try { Attach(settings); }
            catch (Exception error) { Context(error, "Attach", settings.GetType().FullName, game, "NativeMountUnavailable; other features preserved"); DebugSafeException.ReportLocal(error, "Workshop.NativeAttach"); runtime.Report("NativeMountUnavailable"); }
        }
        /// <summary>Routes a native UI event through local fault reporting without interrupting unrelated game actions.</summary>
        /// <param name="action">Workshop edit to invoke after the current eligibility checks.</param>
        /// <param name="stage">Operation boundary where this observation or failure occurred.</param>
        private void UiAction(Action action, string stage)
        {
            try { action(); }
            catch (Exception error) { Context(error, stage, "SettingsView", game, "This UI action failed; independent runtimes preserved"); DebugSafeException.ReportLocal(error, "Workshop." + stage); runtime.Report("NativeActionFailed stage=" + stage); }
        }
        /// <summary>Receives native settings-view initialization and attempts attachment only on the active module instance.</summary>
        /// <param name="__instance">Native settings or option component supplied by the patched method.</param>
        private static void Initialised(object __instance)
        {
            var adapter = current; if (adapter == null || __instance.GetType().FullName != "SettingsView") return;
            ++adapter.nativeEvents; adapter.TryAttach((Component)__instance);
        }
        /// <summary>Handles pooled native dropdown items and applies the availability of the selected local font.</summary>
        /// <param name="__instance">Native settings or option component supplied by the patched method.</param>
        /// <param name="__1">Native dropdown item data used while binding the pooled option.</param>
        /// <remarks>A recycled item first releases its previous lease. Only callback identities recorded for this workshop acquire new availability behavior; unrelated native options keep their normal input.</remarks>
        private static void ItemLoaded(object __instance, object __1)
        {
            var adapter = current; if (adapter == null) return;
            try
            {
                var component = (Component)__instance; int id = component.GetInstanceID(); adapter.ReleaseOption(id);
                var action = __1.GetType().GetFields(InstanceFields).Where(f => f.FieldType == typeof(Action)).Select(f => f.GetValue(__1)).OfType<Action>().SingleOrDefault();
                if (action == null || !adapter.options.TryGetValue(action, out bool enabled)) return;
                adapter.optionButtons[id] = enabled;
                var selectable = (Selectable?)Call(__instance, "get_Selectable");
                if (selectable == null) throw new InvalidOperationException("WorkshopOptionSelectableMissing");
                adapter.optionLeases[id] = new WorkshopOptionLease(selectable, component.GetComponentsInChildren<TMP_Text>(true), enabled);
                if (!enabled)
                {
                    var focus = component.gameObject.AddComponent<WorkshopUnavailableOption>();
                    focus.Redirect = () => adapter.SkipUnavailableOption(id); adapter.optionFocus[id] = focus;
                }
            }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.DropdownItem"); adapter.runtime.Report("DropdownReadbackFailed"); }
        }
        /// <summary>Releases the owned lease for a pooled font item before another use.</summary>
        /// <param name="id">Native pooled option instance ID whose input or lease is being reconciled.</param>
        private void ReleaseOption(int id)
        {
            if (optionLeases.TryGetValue(id, out var lease))
            {
                lease.Dispose();
                optionLeases.Remove(id);
            }
            if (optionFocus.TryGetValue(id, out var focus))
            { if (focus != null) { focus.Redirect = null; Object.Destroy(focus); } optionFocus.Remove(id); }
            optionButtons.Remove(id);
        }
        /// <summary>Redirects focus from an unavailable font entry without selecting or enabling it.</summary>
        /// <param name="id">Native pooled option instance ID whose input or lease is being reconciled.</param>
        private void SkipUnavailableOption(int id)
        {
            var items = optionLeases.ToArray(); int start = Array.FindIndex(items, item => item.Key == id);
            for (int offset = 1; offset <= items.Length; ++offset)
            {
                var item = items[(start + offset + items.Length) % items.Length];
                if (optionButtons.TryGetValue(item.Key, out bool enabled) && enabled && item.Value.Selectable != null && item.Value.Selectable.IsInteractable())
                { Focus(item.Value.Selectable.gameObject); return; }
            }
            foreach (var page in pages.Values.Where(page => page.Visible)) page.ReturnFontFocus();
        }
        /// <summary>Releases all outstanding pooled option leases before rebuilding or closing the dropdown.</summary>
        private void ReleaseOptions()
        { foreach (var id in optionLeases.Keys.ToArray()) ReleaseOption(id); optionButtons.Clear(); options.Clear(); }
        /// <summary>Preserves native input on unrelated entries and blocks selection of unavailable workshop entries.</summary>
        /// <param name="__instance">Native settings or option component supplied by the patched method.</param>
        /// <returns>True if the native option may consume this input event.</returns>
        private static bool AllowItemInput(object __instance)
        {
            var adapter = current;
            return adapter == null || !adapter.optionButtons.TryGetValue(((Component)__instance).GetInstanceID(), out bool enabled) || enabled && adapter.runtime.Model.FontSelectionEnabled;
        }
        /// <summary>Validates native templates and creates the owned workshop page in the active settings view.</summary>
        /// <param name="settings">Native settings component owning the workshop page.</param>
        /// <exception cref="InvalidOperationException">Required hierarchy, container, button or core template checks failed.</exception>
        /// <remarks>Mounting requires verified native controls in this live settings view. An incompatible dropdown can be omitted. If page construction or initial refresh fails, registration is undone and partial owned UI is cleaned up with separate diagnostics.</remarks>
        private void Attach(Component settings)
        {
            if (disposed || pages.ContainsKey(settings.GetInstanceID())) return;
            var container = Field(settings, "subviewsContainer") as Transform ?? throw Difference(new InvalidOperationException("WorkshopNativeContainerMissing"), "settings.subviewsContainer", "Transform", "null or wrong type");
            var menu = ((IEnumerable?)Field(settings, "buttons"))?.Cast<Component>().ToArray() ?? throw Difference(new InvalidOperationException("WorkshopNativeMenuMissing"), "settings.buttons", "component collection", "null");
            var sounds = menu.Where(b => Call(b, "get_Type")?.ToString() == "Sound").ToArray();
            if (sounds.Length != 1) throw Difference(new InvalidOperationException("WorkshopNativeSoundTemplateCount"), "settings.soundTemplate.count", 1, sounds.Length);
            Component sound = sounds[0];
            var prefabs = ((IEnumerable?)Field(settings, "subviewsPrefabs"))?.Cast<Component>().ToArray() ?? throw Difference(new InvalidOperationException("WorkshopNativePrefabsMissing"), "settings.subviewsPrefabs", "component collection", "null");
            Component Template(string type) => prefabs.SelectMany(p => p.GetComponentsInChildren(game.GetType(type, true)!, true)).FirstOrDefault() ?? throw Difference(new InvalidOperationException("WorkshopNativeTemplateMissing:" + type), "settings.template.exists:" + type, true, false);
            var toggle = Template("SettingsToggleOption"); Component? dropdown = null;
            if (fontPickerAvailable)
                try { dropdown = Template("SettingsDropdownOption"); ValidateTemplate(dropdown.gameObject); }
                catch (Exception error) { Context(error, "DropdownTemplate", "SettingsDropdownOption", game, "FontSelectionUnavailable for this page; switches preserved"); DebugSafeException.ReportLocal(error, "Workshop.DropdownTemplate"); runtime.Report("FontSelectionUnavailable"); dropdown = null; }
            if (!container.IsChildOf(settings.transform)) throw Difference(new InvalidOperationException("WorkshopNativeHierarchyUnconfirmed"), "settings.container.isDescendant", true, false);
            if (sound.transform.parent == null) throw Difference(new InvalidOperationException("WorkshopNativeHierarchyUnconfirmed"), "settings.soundTemplate.parentExists", true, false);
            if (sound.GetComponent<Button>() == null) throw Difference(new InvalidOperationException("WorkshopNativeHierarchyUnconfirmed"), "settings.soundTemplate.hasButton", true, false);
            foreach (var template in new[] { sound.gameObject, toggle.gameObject }) ValidateTemplate(template);
            Page? page = null;
            try { page = new Page(this, settings, container, sound, menu, toggle, dropdown); pages.Add(settings.GetInstanceID(), page); page.Refresh(); runtime.Report("NativeSettingsMountedVisualUnverified"); }
            catch (Exception error)
            {
                Context(error, "Mount", settings.GetType().FullName, game, "NativeMountUnavailable; originals preserved");
                pages.Remove(settings.GetInstanceID());
                try { page?.Dispose(); } catch (Exception cleanup) { Context(cleanup, "PartialMountCleanup", settings.GetType().FullName, game, "CleanupIncomplete; primary error preserved"); DebugSafeException.ReportLocal(cleanup, "Workshop.PartialMountCleanup"); }
                throw;
            }
        }
        /// <summary>Checks the concrete behavior of cloned native components before enabling an independent copy.</summary>
        /// <param name="template">Game object proposed as a source for a private UI clone.</param>
        /// <exception cref="InvalidOperationException">A template script is missing or its behavior cannot be safely classified for a private clone.</exception>
        private void ValidateTemplate(GameObject template)
        {
            foreach (var component in template.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component == null) throw Difference(new InvalidOperationException("WorkshopTemplateMissingScript"), "template.script.present", true, false);
                ComponentKind(component.GetType());
            }
        }
        /// <summary>Returns the recorded template classification or the original reason this type was unsafe to clone.</summary>
        /// <param name="type">Actual component type being classified for safe cloning.</param>
        /// <returns>Disposition of the component under the reviewed clone policy.</returns>
        /// <exception cref="InvalidOperationException">The component belongs to an unverified behavior class.</exception>
        /// <remarks>Earlier classification errors are rethrown with their original exception dispatch information.</remarks>
        private NativeTemplateDisposition ComponentKind(Type type)
        {
            if (type == typeof(WorkshopHighlight)) return NativeTemplateDisposition.EngineUi;
            if (type.Assembly == typeof(Graphic).Assembly || type.Assembly == typeof(TMP_Text).Assembly) return NativeTemplateDisposition.EngineUi;
            if (type.Assembly == game && componentKinds.TryGetValue(type, out var kind)) return kind;
            if (componentFailures.TryGetValue(type, out var failure)) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            throw Difference(new InvalidOperationException("WorkshopTemplateBehaviorUnreviewed:" + type.FullName), "template.component.behavior", "verified engine UI/TMP, reviewed native behavior or passive Graphic", type.AssemblyQualifiedName);
        }
        /// <summary>Disconnects native gameplay callbacks and settings references from an owned clone before it becomes interactive.</summary>
        /// <param name="clone">New workshop-owned copy whose inherited references or listeners must be isolated.</param>
        /// <param name="keep">Optional component type whose behavior should survive template isolation.</param>
        /// <exception cref="InvalidOperationException">The clone is active, component ownership is unverifiable, or a retained asynchronous asset lease cannot be isolated.</exception>
        /// <remarks>This operation applies only to an owned inactive clone. It detaches inherited listeners, group and navigation state and verifies cloned painter references before retaining or removing individual behaviors.</remarks>
        private void Isolate(GameObject clone, Type? keep = null)
        {
            if (clone.activeInHierarchy) throw Difference(new InvalidOperationException("WorkshopCloneMustBeInactive"), "clone.activeInHierarchy", false, true);
            ValidateTemplate(clone);
            foreach (var button in clone.GetComponentsInChildren<Button>(true)) button.onClick = new Button.ButtonClickedEvent();
            foreach (var toggle in clone.GetComponentsInChildren<Toggle>(true)) { toggle.onValueChanged = new Toggle.ToggleEvent(); toggle.group = null; }
            foreach (var selectable in clone.GetComponentsInChildren<Selectable>(true)) selectable.navigation = new Navigation { mode = Navigation.Mode.Automatic };
            foreach (var component in clone.GetComponentsInChildren<MonoBehaviour>(true))
            {
                var kind = ComponentKind(component.GetType());
                if (component.GetType().FullName == "SettingOptionPainter" || component.GetType().FullName == "MenuButtonPainter")
                {
                    OwnedField<Component>(component, "target");
                    OwnedField<Image>(component, "highlightImage");
                    if (component.GetType().FullName == "SettingOptionPainter") continue;
                    // Keep the original painter as a disabled renderer and invoke its
                    // exact native paint method. Its target-dependent Update never runs.
                    component.enabled = false;
                    var highlight = component.gameObject.AddComponent<WorkshopHighlight>(); highlight.Prepare(selection => UiAction(() => Paint(component, selection), "CategoryPaint"));
                    continue;
                }
                // Reset all native event fields, including HFUI.Toggle focus events;
                // RemoveAllListeners alone leaves serialized persistent callbacks.
                for (Type? type = component.GetType(); type != null && type.Assembly == game; type = type.BaseType)
                    foreach (var field in type.GetFields(InstanceFields | BindingFlags.DeclaredOnly))
                    {
                        if (typeof(UnityEventBase).IsAssignableFrom(field.FieldType)) field.SetValue(component, Activator.CreateInstance(field.FieldType, true));
                        else if (typeof(Delegate).IsAssignableFrom(field.FieldType)) field.SetValue(component, null);
                        else if (component.GetType() == keep && field.FieldType.FullName?.Contains("AsyncOperationHandle") == true)
                        {
                            var owned = Activator.CreateInstance(field.FieldType, true);
                            if (!(owned is ICollection handles) || handles.Count != 0) throw Difference(new InvalidOperationException("WorkshopCloneAssetLeaseIsolation"), "clone.assetLeases.empty:" + field.Name, 0, "unverifiable");
                            field.SetValue(component, owned);
                        }
                        else if (component.GetType() == keep && field.FieldType.IsArray) field.SetValue(component, Array.CreateInstance(field.FieldType.GetElementType()!, 0));
                    }
                if (kind == NativeTemplateDisposition.EngineUi || kind == NativeTemplateDisposition.PassiveGraphic || component.GetType() == keep || component is Selectable || component is Graphic) continue;
                // Only a newly cloned, inactive hierarchy is destroyed. Originals and
                // borrowed fonts/materials are untouched. Localize must not rewrite labels.
                component.enabled = false; Object.DestroyImmediate(component);
            }
        }
        /// <summary>Owns one settings page, its staged cloned controls, callbacks and focus/visibility leases.</summary>
        private sealed class Page : IDisposable
        {
            /// <summary>Native settings-view instance containing this owned page.</summary>
            internal readonly Component Settings;
            /// <summary>Owner that verifies native calls and removes page-specific leases.</summary>
            private readonly NativeSettingsAdapter adapter;
            /// <summary>Native content parent shared by views of the same settings screen.</summary>
            private readonly Transform container;
            /// <summary>Inactive construction root, published page and the module's own category entry.</summary>
            private readonly GameObject staging, page, category;
            /// <summary>Owned category and command buttons wired only to workshop operations.</summary>
            private readonly Button categoryButton, refreshButton, resetButton, dropdownButton;
            /// <summary>Native-style controls for the two separately persisted player switches.</summary>
            private readonly Component translationToggle, fontToggle;
            /// <summary>Optional native font list control, absent when its own contract was rejected.</summary>
            private readonly Component? dropdown;
            /// <summary>Labels for the status heading, expanded observations, attribution and selected font.</summary>
            private readonly TMP_Text info, details, attribution, selectedLabel;
            /// <summary>Owned information section laid out inside the workshop scroll area.</summary>
            private readonly RectTransform informationBody;
            /// <summary>Ephemeral expanded/collapsed state for this page; never persisted as a game preference.</summary>
            private readonly WorkshopInformationState information = new WorkshopInformationState();
            /// <summary>Owned title label of the font-selection row.</summary>
            private readonly TMP_Text fontTitle;
            /// <summary>Controls row visibility/input affordances independently of the saved font intent.</summary>
            private readonly CanvasGroup fontRow;
            /// <summary>Original label colors used to restore an available font row.</summary>
            private readonly Color fontTitleColor, fontValueColor;
            /// <summary>Owned page content whose height follows the actual native layout.</summary>
            private readonly RectTransform content;
            /// <summary>Single scroll owner covering the controls and information section.</summary>
            private readonly ScrollRect scroll;
            /// <summary>Adjusts the gap below the reset button from measured native size and spacing.</summary>
            private readonly LayoutElement informationGap;
            /// <summary>Native category instances observed for navigation and restoring the previous page.</summary>
            private readonly HashSet<Component> nativeCategories;
            /// <summary>The previously visible native category to restore after leaving the workshop.</summary>
            private GameObject? returnCategory;
            /// <summary>Borrowed native dropdown service used by the font row.</summary>
            private readonly object? combo;
            /// <summary>The exact native HideEvent callback registered by this page, removed before unlock.</summary>
            private readonly Action fontHidden;
            /// <summary>Borrowed native buttons and their exact attached delegates for reversible teardown.</summary>
            private readonly List<Tuple<Button, UnityAction>> nativeListeners = new List<Tuple<Button, UnityAction>>();
            /// <summary>Tracks native content temporarily hidden while this owned page is open.</summary>
            private readonly List<GameObject> hidden = new List<GameObject>();
            /// <summary>Separates page visibility from final destruction of owned UI resources.</summary>
            private bool open, disposed;
            /// <summary>Records whether this page must relinquish the borrowed combo service and row lock.</summary>
            private bool fontMenuOpen;
            /// <summary>Report a continuous optional display failure once, clearing it after a good render.</summary>
            private string? lastInformationError;
            /// <summary>Dispatch state belongs only to the owned page and its modal callbacks.</summary>
            private readonly WorkshopCommands commands = new WorkshopCommands();
            /// <summary>Registers only this page's native edit and decision callbacks.</summary>
            private readonly WorkshopPageCallbacks callbacks;
            /// <summary>Borrowed references observed after the native show, cleared when that request ends.</summary>
            private Object? popupManager;
            /// <summary>Observed native popup component; its active hierarchy is checked before each decision.</summary>
            private Component? ownedPopup;
            /// <summary>Originating callback retained until a native close is actually observed or the page releases it.</summary>
            private WorkshopPageCallbacks.PopupRequest? activeRequest;
            /// <summary>Reports whether this owned page is active for current settings updates.</summary>
            internal bool Visible => open && page != null && page.activeInHierarchy;
            /// <summary>Builds an owned page from verified native controls and connects events only to module preferences.</summary>
            /// <param name="adapter">Owner of the native control bindings and private page lifecycle.</param>
            /// <param name="settings">Native settings component owning the workshop page.</param>
            /// <param name="container">Native settings container under which the private panel will be attached.</param>
            /// <param name="sound">Native settings audio component whose validated controls supply templates.</param>
            /// <param name="menu">Existing native category controls whose state is preserved around the workshop page.</param>
            /// <param name="toggleTemplate">Validated control used as the source for private checkbox controls.</param>
            /// <param name="dropdownTemplate">Optional native dropdown whose validated controls supply the font selector.</param>
            /// <exception cref="InvalidOperationException">A required native layout, scroll surface or owned category component could not be obtained.</exception>
            /// <remarks>Controls are prepared in a private staging hierarchy. Optional dropdown setup has its own failure boundary; constructor failure cleans up partial clones and preserves the original mount error.</remarks>
            internal Page(NativeSettingsAdapter adapter, Component settings, Transform container, Component sound, Component[] menu, Component toggleTemplate, Component? dropdownTemplate)
            {
                using var timing = new StartupTiming("WorkshopPage", text => adapter.runtime.Report("Startup " + text));
                this.adapter = adapter; Settings = settings; this.container = container;
                fontHidden = () => adapter.UiAction(FontMenuClosed, "FontMenuClosed");
                nativeCategories = new HashSet<Component>(menu);
                try
                {
                    staging = new GameObject("HF1TW.Workshop.Staging", typeof(RectTransform)); staging.SetActive(false); staging.transform.SetParent(settings.transform, false);
                    page = new GameObject("HF1TW.Workshop.Page", typeof(RectTransform), typeof(ScrollRect)); page.SetActive(false); page.transform.SetParent(container, false);
                    callbacks = new WorkshopPageCallbacks(adapter.runtime.Model, adapter.runtime.Report, adapter.runtime.Edit,
                        page.GetInstanceID, () => Time.frameCount, EditBlock, commands, a => adapter.UiAction(a, "ResetDecision"));
                    var rect = (RectTransform)page.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
                    GameObject Clone(GameObject source, Transform parent)
                    { var result = Object.Instantiate(source, staging.transform, false); result.SetActive(false); adapter.runtime.PrepareClone(source, result); result.transform.SetParent(parent, false); return result; }
                    var prefabs = ((IEnumerable)Field(settings, "subviewsPrefabs")!).Cast<Component>().ToArray();
                    var nativePage = prefabs.Single(p => p.GetType().FullName == "GeneralSettingsView");
                    var nativeLayout = nativePage.GetComponent<VerticalLayoutGroup>();
                    var nativeFitter = nativePage.GetComponent<ContentSizeFitter>();
                    if (nativeLayout == null || nativeFitter == null) throw new InvalidOperationException("WorkshopNativeLayoutUnavailable");
                    var viewport = new GameObject("HF1TW.Workshop.Viewport", typeof(RectTransform), typeof(RectMask2D)); viewport.transform.SetParent(page.transform, false);
                    var viewportRect = (RectTransform)viewport.transform; viewportRect.anchorMin = Vector2.zero; viewportRect.anchorMax = Vector2.one; viewportRect.offsetMin = viewportRect.offsetMax = Vector2.zero;
                    var body = new GameObject("HF1TW.Workshop.Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter)); body.transform.SetParent(viewport.transform, false); content = (RectTransform)body.transform;
                    var nativeRect = (RectTransform)nativePage.transform;
                    content.anchorMin = nativeRect.anchorMin; content.anchorMax = nativeRect.anchorMax; content.pivot = nativeRect.pivot; content.anchoredPosition = nativeRect.anchoredPosition; content.sizeDelta = nativeRect.sizeDelta;
                    var layout = body.GetComponent<VerticalLayoutGroup>();
                    layout.padding = new RectOffset(nativeLayout.padding.left, nativeLayout.padding.right, nativeLayout.padding.top, nativeLayout.padding.bottom);
                    layout.spacing = nativeLayout.spacing; layout.childAlignment = nativeLayout.childAlignment;
                    layout.childControlWidth = nativeLayout.childControlWidth; layout.childControlHeight = nativeLayout.childControlHeight;
                    layout.childForceExpandWidth = nativeLayout.childForceExpandWidth; layout.childForceExpandHeight = nativeLayout.childForceExpandHeight;
                    var fitter = body.GetComponent<ContentSizeFitter>(); fitter.horizontalFit = nativeFitter.horizontalFit; fitter.verticalFit = nativeFitter.verticalFit;
                    var background = nativePage.transform.Find("Background") ?? throw new InvalidOperationException("WorkshopNativeBackgroundUnavailable");
                    var ownedBackground = Clone(background.gameObject, content); adapter.Isolate(ownedBackground); ownedBackground.SetActive(true);
                    scroll = page.GetComponent<ScrollRect>(); scroll.viewport = viewportRect; scroll.content = content; scroll.horizontal = false; scroll.vertical = true;
                    var nativeScroll = prefabs.Where(p => p.GetType().FullName == "ControlSettingsView").SelectMany(p => p.GetComponentsInChildren<ScrollRect>(true)).FirstOrDefault();
                    if (nativeScroll == null) throw new InvalidOperationException("WorkshopNativeScrollUnavailable");
                    scroll.movementType = nativeScroll.movementType; scroll.scrollSensitivity = nativeScroll.scrollSensitivity; scroll.inertia = nativeScroll.inertia; scroll.decelerationRate = nativeScroll.decelerationRate; scroll.elasticity = nativeScroll.elasticity;
                    category = Clone(sound.gameObject, sound.transform.parent);
                    var copiedMenu = category.GetComponent(sound.GetType()); var oldButton = (Button)copiedMenu;
                    Graphic graphic = oldButton.targetGraphic; var colors = oldButton.colors; var transition = oldButton.transition;
                    TMP_Text label = CloneLabel(sound, category);
                    if (graphic != null && graphic.transform != category.transform && !graphic.transform.IsChildOf(category.transform)) throw new InvalidOperationException("WorkshopCategoryGraphicEscaped");
                    adapter.Isolate(category); Object.DestroyImmediate(copiedMenu);
                    categoryButton = category.AddComponent<Button>(); categoryButton.targetGraphic = graphic; categoryButton.colors = colors; categoryButton.transition = transition;
                    label.text = WorkshopText.Name; category.name = "HF1TW.Workshop.Category";
                    var categoryLayout = category.GetComponent<LayoutElement>(); if (categoryLayout != null) categoryLayout.preferredWidth = label.preferredWidth + 24;
                    category.transform.SetSiblingIndex(sound.transform.GetSiblingIndex() + 1); categoryButton.onClick.AddListener(() => adapter.UiAction(Open, "OpenPage"));
                    Component Toggle(string title, bool translation)
                    {
                        var clone = Clone(toggleTemplate.gameObject, content); adapter.Isolate(clone, toggleTemplate.GetType());
                        var control = clone.GetComponent(toggleTemplate.GetType());
                        if (Field(control, "text") == null) control.GetType().GetField("text", InstanceFields)!.SetValue(control, CloneLabel(toggleTemplate, clone));
                        OwnedField<TMP_Text>(control, "text").text = title; var toggle = OwnedField<Toggle>(control, "toggle");
                        if (Field(control, "background") != null) OwnedField<Image>(control, "background");
                        using (adapter.runtime.Model.RefreshScope())
                            callbacks.BindToggle(translation, toggle.GetInstanceID, listener => Call(control, "Setup", false, listener));
                        clone.SetActive(true); return control;
                    }
                    translationToggle = Toggle(HF1TW.Core.PlayerText.Get("EnableTranslation"), true);
                    fontToggle = Toggle(HF1TW.Core.PlayerText.Get("EnableFont"), false);
                    Button Command(string title)
                    {
                        var source = nativePage.transform.Find("RestoreDefaults") ?? throw new InvalidOperationException("WorkshopNativeCommandTemplateUnavailable");
                        var clone = Clone(source.gameObject, content); var handlerType = adapter.game.GetType("SelectionActionsHandler", true)!;
                        adapter.Isolate(clone, handlerType); var button = clone.GetComponentInChildren<Button>(true);
                        var handler = clone.GetComponentsInChildren(handlerType, true).Single();
                        var selection = button.transform.Find("Selection")?.gameObject ?? throw new InvalidOperationException("WorkshopNativeCommandSelectionUnavailable");
                        ((UnityEvent)Field(handler, "onSelect")!).AddListener(() => selection.SetActive(true));
                        ((UnityEvent)Field(handler, "onDeselect")!).AddListener(() => selection.SetActive(false)); selection.SetActive(false);
                        clone.GetComponentsInChildren<TMP_Text>(true).Single().text = title; clone.SetActive(true); return button;
                    }
                    GameObject? drop = null;
                    try
                    {
                        if (dropdownTemplate == null) throw new InvalidOperationException("WorkshopDropdownTemplateUnavailable");
                        drop = Clone(dropdownTemplate.gameObject, content); adapter.Isolate(drop, dropdownTemplate.GetType()); dropdown = drop.GetComponent(dropdownTemplate.GetType());
                        dropdownButton = OwnedField<Button>(dropdown, "button"); selectedLabel = OwnedField<TMP_Text>(dropdown, "buttonLabel"); OwnedField<RectTransform>(dropdown, "dropdownMenuTarget");
                        DropdownTitle(drop, selectedLabel).text = HF1TW.Core.PlayerText.Get("SelectFont");
                        combo = Field(settings, "comboBombo") ?? throw new InvalidOperationException("WorkshopNativeComboMissing");
                        var setup = dropdown.GetType().GetMethods(InstanceFields).Single(m => m.Name == "Setup");
                        using (adapter.runtime.Model.RefreshScope()) setup.Invoke(dropdown, new object[] { combo, new UnityAction(OpenFonts), Array.CreateInstance(setup.GetParameters()[2].ParameterType.GetElementType()!, 0) });
                        drop.SetActive(true);
                    }
                    catch (Exception error)
                    {
                        Context(error, "CreateFontSelector", "SettingsDropdownOption", adapter.game, "Only font selection unavailable; page and switches preserved"); DebugSafeException.ReportLocal(error, "Workshop.CreateFontSelector");
                        if (drop != null) Object.Destroy(drop); dropdown = null; combo = null;
                        dropdownButton = Command(HF1TW.Core.PlayerText.Get("FontMenuUnavailable")); selectedLabel = dropdownButton.GetComponentsInChildren<TMP_Text>(true).Single(); dropdownButton.interactable = false;
                    }
                    fontTitle = dropdown != null ? DropdownTitle(dropdown.gameObject, selectedLabel) : selectedLabel;
                    var row = dropdown != null ? dropdown.gameObject : dropdownButton.gameObject;
                    fontRow = row.GetComponent<CanvasGroup>() ?? row.AddComponent<CanvasGroup>();
                    fontTitleColor = fontTitle.color; fontValueColor = selectedLabel.color;
                    refreshButton = Command(HF1TW.Core.PlayerText.Get("RefreshFontList"));
                    callbacks.BindCommand(false, refreshButton.GetInstanceID, refreshButton.onClick.AddListener, _ => adapter.runtime.RefreshFonts());
                    resetButton = Command(HF1TW.Core.PlayerText.Get("ResetDefaults"));
                    callbacks.BindCommand(true, resetButton.GetInstanceID, resetButton.onClick.AddListener, ConfirmReset);
                    var gap = new GameObject("HF1TW.Workshop.InformationGap", typeof(RectTransform), typeof(LayoutElement)); gap.transform.SetParent(content, false);
                    informationGap = gap.GetComponent<LayoutElement>(); informationGap.flexibleHeight = 0;
                    var block = new GameObject("HF1TW.Workshop.Information", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement), typeof(Image), typeof(Selectable));
                    block.transform.SetParent(content, false); informationBody = (RectTransform)block.transform;
                    var blockLayout = block.GetComponent<VerticalLayoutGroup>(); blockLayout.childAlignment = TextAnchor.UpperLeft;
                    blockLayout.childControlWidth = blockLayout.childControlHeight = true; blockLayout.childForceExpandWidth = true; blockLayout.childForceExpandHeight = false;
                    blockLayout.spacing = WorkshopInformation.SectionSpacing;
                    blockLayout.padding = new RectOffset((int)WorkshopInformation.InformationInset, (int)WorkshopInformation.InformationInset, 0, 0);
                    var blockSize = block.GetComponent<LayoutElement>(); blockSize.flexibleWidth = 1; blockSize.flexibleHeight = 0;
                    var hit = block.GetComponent<Image>(); hit.color = Color.clear;
                    var selector = block.GetComponent<Selectable>(); selector.targetGraphic = hit; selector.transition = Selectable.Transition.None;
                    TMP_Text InformationText(string name)
                    {
                        var textObject = Clone(TemplateLabel(toggleTemplate).gameObject, informationBody); adapter.Isolate(textObject); textObject.name = name;
                        var text = textObject.GetComponent<TMP_Text>(); text.enableWordWrapping = true; text.alignment = TextAlignmentOptions.TopLeft; text.raycastTarget = true;
                        text.enableAutoSizing = false; text.fontSize *= 0.85f; text.margin = Vector4.zero; text.richText = true;
                        text.lineSpacing = text.paragraphSpacing = 0;
                        var size = textObject.GetComponent<LayoutElement>() ?? textObject.AddComponent<LayoutElement>(); size.ignoreLayout = false;
                        size.minWidth = 0; size.preferredWidth = -1; size.flexibleWidth = 1; size.flexibleHeight = 0; size.minHeight = 0; size.preferredHeight = -1;
                        textObject.SetActive(true); return text;
                    }
                    info = InformationText("HF1TW.Workshop.Heading"); details = InformationText("HF1TW.Workshop.Diagnostics"); attribution = InformationText("HF1TW.Workshop.Attribution");
                    attribution.text = WorkshopInformation.Attribution; adapter.runtime.PrepareAttribution(attribution);
                    var interaction = block.AddComponent<WorkshopInformationInteraction>(); interaction.Texts = new[] { info, details, attribution }; interaction.Attribution = attribution;
                    interaction.Toggle = () => adapter.UiAction(() => { if (AcceptsEdit()) { information.Toggle(); Refresh(); } }, "InformationMode");
                    foreach (var button in menu.Select(x => x.GetComponent<Button>()).Where(x => x != null))
                    { UnityAction action = () => { returnCategory = button.gameObject; Close(false); }; button.onClick.AddListener(action); nativeListeners.Add(Tuple.Create(button, action)); }
                    foreach (var selectable in page.GetComponentsInChildren<Selectable>(true))
                    {
                        var cancel = selectable.gameObject.AddComponent<WorkshopCancel>(); cancel.Cancel = () => adapter.UiAction(() => { if (AcceptsEdit()) Close(true); }, "CancelPage");
                        var focus = selectable.gameObject.AddComponent<WorkshopScrollFocus>(); focus.Scroll = scroll;
                    }
                    category.SetActive(true);
                }
                catch { try { Dispose(); } catch (Exception cleanup) { DebugSafeException.ReportLocal(cleanup, "Workshop.PartialPageCleanup"); } throw; }
            }
            /// <summary>Shows the owned page and gives its content focus using the native settings navigation rules.</summary>
            private void Open()
            {
                if (disposed) return;
                // A repeated click selects the category again. Transfer focus on every
                // activation, including an already open page, as native categories do.
                if (open) { if (AcceptsEdit()) FocusContent(); return; }
                if (adapter.nativeReturnButton.GetValue(Settings) is Component previous) returnCategory = previous.gameObject;
                Call(Settings, "HideCombobombo");
                hidden.Clear(); foreach (Transform child in container) if (child.gameObject != page && child.gameObject.activeSelf) { hidden.Add(child.gameObject); child.gameObject.SetActive(false); }
                information.Enter(); open = true; category.GetComponent<WorkshopHighlight>().Pinned = true; page.SetActive(true); Refresh(); scroll.verticalNormalizedPosition = 1; FocusContent();
                Observe();
            }
            /// <summary>Completes a pending focus transfer from the active workshop category to its own controls.</summary>
            private void FocusContent()
            {
                var target = ((Component)Field(translationToggle, "toggle")!).gameObject;
                adapter.Focus(target);
                // UISelector queues selection and may suppress it while its native lock
                // is active. Only finish the transfer from our category to our content;
                // navigation focus obtained later remains a genuine Selection state.
                var events = EventSystem.current;
                if (events != null && events.currentSelectedGameObject == category)
                    events.SetSelectedGameObject(target);
            }
            /// <summary>Hides the owned content and relinquishes native focus and dropdown locks.</summary>
            /// <param name="restore">Whether to restore the previous native settings selection when closing.</param>
            private void Close(bool restore)
            {
                if (activeRequest != null)
                {
                    using var scope = ObservePopup(activeRequest);
                    WorkshopOperation.Observe("PopupOwnershipReleased.PageClosed");
                }
                DismissConfirmation();
                if (!open) return; open = false; category.GetComponent<WorkshopHighlight>().Pinned = false; page.SetActive(false);
                try { if (Settings != null) Call(Settings, "HideCombobombo"); }
                catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.DropdownClose"); }
                FontMenuClosed();
                adapter.ReleaseOptions();
                if (restore && !container.Cast<Transform>().Any(t => t.gameObject != page && t.gameObject.activeSelf))
                    foreach (var value in hidden) if (value != null && value.transform.parent == container) value.SetActive(true);
                if (restore && Settings != null && Settings.gameObject.activeInHierarchy)
                { Call(Settings, "ReturnFocusToMenu"); if (returnCategory != null) adapter.Focus(returnCategory); }
                hidden.Clear();
            }
            /// <summary>Refreshes the owned page's controls inside a refresh scope so native toggle callbacks cannot save incidental changes.</summary>
            internal void Refresh()
            {
                if (disposed) return; var model = adapter.runtime.Model;
                ReconcileConfirmation();
                if (Settings == null || !Settings.gameObject.activeInHierarchy) { Close(true); return; }
                if (open && container.Cast<Transform>().Any(t => t.gameObject != page && t.gameObject.activeSelf)) Close(false);
                bool fontEnabled = dropdown != null && adapter.fontPickerAvailable && model.ExternalEnabled && model.IsTaiwan && model.Preferences.FontEnabled;
                if (!fontEnabled && fontMenuOpen) { Call(Settings, "HideCombobombo"); FontMenuClosed(); }
                using (model.RefreshScope())
                {
                    Call(translationToggle, "SetToggled", model.Preferences.TranslationEnabled); Call(fontToggle, "SetToggled", model.Preferences.FontEnabled);
                    Call(translationToggle, "SetInteractable", model.IsTaiwan); Call(fontToggle, "SetInteractable", model.IsTaiwan);
                    dropdownButton.interactable = fontEnabled; fontRow.interactable = fontEnabled;
                    fontTitle.color = fontEnabled ? fontTitleColor : dropdownButton.colors.disabledColor;
                    selectedLabel.color = fontEnabled ? fontValueColor : dropdownButton.colors.disabledColor;
                    refreshButton.interactable = model.IsTaiwan; resetButton.interactable = adapter.resetAvailable && model.IsTaiwan;
                    var font = model.Fonts.FirstOrDefault(f => f.Id == model.Preferences.FontId);
                    selectedLabel.text = dropdown == null ? HF1TW.Core.PlayerText.Get("FontMenuUnavailable") : font?.DisplayName ?? WorkshopRuntime.FontName(model.Preferences.FontId);
                    RefreshInformationArea();
                    LayoutRebuilder.MarkLayoutForRebuild(content);
                }
                Observe();
            }
            /// <summary>Refresh only optional information text and its layout. A failed
            /// observation or display object cannot revoke the independent controls.</summary>
            private void RefreshInformationArea()
            {
                try
                {
                    info.text = adapter.runtime.Information();
                    details.gameObject.SetActive(information.Expanded);
                    if (information.Expanded) details.text = adapter.runtime.Information(true, true);
                    var commandRect = resetButton.transform;
                    while (commandRect.parent != null && commandRect.parent != content) commandRect = commandRect.parent;
                    float commandHeight = Mathf.Max(((RectTransform)commandRect).rect.height, LayoutUtility.GetPreferredHeight((RectTransform)commandRect));
                    informationGap.minHeight = informationGap.preferredHeight = WorkshopInformation.InformationGap(commandHeight, content.GetComponent<VerticalLayoutGroup>().spacing);
                    float width = content.rect.width - content.GetComponent<VerticalLayoutGroup>().padding.horizontal;
                    if (width > 0)
                    {
                        informationBody.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                        var informationLayout = informationBody.GetComponent<VerticalLayoutGroup>();
                        float textWidth = Mathf.Max(1, width - informationLayout.padding.horizontal);
                        float height = 0; int sections = 0;
                        foreach (var text in new[] { info, details, attribution })
                        {
                            if (!text.gameObject.activeSelf) continue;
                            text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, textWidth);
                            float preferred = text.GetPreferredValues(text.text, textWidth, 0).y;
                            text.GetComponent<LayoutElement>().preferredHeight = preferred; height += preferred; ++sections;
                        }
                        height += Mathf.Max(0, sections - 1) * informationLayout.spacing + informationLayout.padding.vertical;
                        informationBody.GetComponent<LayoutElement>().preferredHeight = height;
                        informationBody.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                    }
                    lastInformationError = null;
                }
                catch (Exception error)
                {
                    string signature = error.GetType().FullName + ":" + error.Message;
                    if (signature != lastInformationError)
                    {
                        lastInformationError = signature;
                        error.Data["outcome"] = "Information area incomplete; page edits remain available";
                        DebugSafeException.ReportLocal(error, "Workshop.InformationArea");
                    }
                    information.Enter();
                    try { if (details != null && details.gameObject.activeSelf) details.gameObject.SetActive(false); }
                    catch (Exception cleanup) { DebugSafeException.ReportLocal(cleanup, "Workshop.InformationCollapse"); }
                }
            }
            /// <summary>Tests whether the workshop page should suppress a native category's stale locked selection paint.</summary>
            /// <param name="painter">Native menu-state painter whose category appearance is being reconciled.</param>
            /// <returns>True when the visible custom page owns the selection and the native paint must be withheld.</returns>
            internal bool SuppressNativeSelection(Component painter) => Visible && Field(painter, "target") is Component target && nativeCategories.Contains(target) && adapter.nativeMenuState.GetValue(painter)?.ToString() == "Lock";
            /// <summary>Avoids redundant status refresh for unchanged visible control observations.</summary>
            private string? lastObservation;
            /// <summary>Reconciles native settings-route observations with the currently displayed owned page.</summary>
            private void Observe()
            {
                string state = "NativeHierarchy categoryActive=" + category.activeSelf + " categoryInHierarchy=" + category.activeInHierarchy +
                    " pageActive=" + page.activeSelf + " pageInHierarchy=" + page.activeInHierarchy + " open=" + open +
                    " settingsActive=" + Settings.gameObject.activeInHierarchy + " categoryId=" + category.GetInstanceID() + " pageId=" + page.GetInstanceID();
                if (state != lastObservation) { lastObservation = state; adapter.runtime.Report(state + " pixels=UNITY_UNOBSERVED interaction=USER_REPORT_REQUIRED"); }
            }
            /// <summary>Opens a font list using installed-source availability and the native dropdown lock/unlock lifecycle.</summary>
            private void OpenFonts()
            {
                adapter.runtime.Edit(() =>
                {
                    if (!AcceptsEdit() || !adapter.fontPickerAvailable || dropdown == null || combo == null || !adapter.runtime.Model.FontSelectionEnabled) return;
                    adapter.ReleaseOptions(); Call(combo, "Prepare");
                    foreach (var font in adapter.runtime.Model.Fonts)
                    {
                        callbacks.BindSelection(font.Id, dropdownButton.GetInstanceID, action =>
                        {
                            adapter.options.Add(action, font.Available);
                            Call(combo, "AddItem", font.DisplayName + (font.Available ? "" : font.Availability == WorkshopFontAvailability.NotInstalled ? HF1TW.Core.PlayerText.Get("FontMissing") : HF1TW.Core.PlayerText.Get("FontIncompatible")), action);
                        });
                    }
                    fontMenuOpen = true;
                    try
                    {
                        // Match OpenDropdown: HideEvent owns Unlock and focus return,
                        // while Lock keeps the whole native settings row highlighted.
                        Call(combo, "add_HideEvent", fontHidden);
                        Call(combo, "ShowBelow", (RectTransform)Field(dropdown, "dropdownMenuTarget")!);
                        if (fontMenuOpen)
                        {
                            Call(dropdown, "Lock");
                            try
                            {
                                var ordered = adapter.optionLeases.Values.Where(item => item.Selectable != null)
                                .OrderBy(item => item.Selectable.transform.GetSiblingIndex()).ToArray();
                                var first = WorkshopOptionLease.ConnectAvailable(ordered);
                                if (first != null)
                                {
                                    adapter.Focus(first.gameObject);
                                    // The native selector can suppress its queued transfer in cursor mode.
                                    // Complete only a transfer still on the control that opened this menu.
                                    var events = EventSystem.current;
                                    if (events != null && events.currentSelectedGameObject == dropdownButton.gameObject)
                                        events.SetSelectedGameObject(first.gameObject);
                                }
                                adapter.runtime.Report("FontMenuNavigation options=" + ordered.Length + " available=" +
                                    ordered.Count(item => item.Selectable.IsInteractable()) + " firstTarget=" +
                                    (first != null ? first.GetInstanceID().ToString() : "none"));
                            }
                            catch (Exception error)
                            {
                                error.Data["dropdownId"] = dropdownButton.GetInstanceID();
                                error.Data["outcome"] = "Navigation incomplete; mouse selection and dismissal remain available";
                                DebugSafeException.ReportLocal(error, "Workshop.FontMenuNavigation");
                            }
                        }
                    }
                    catch
                    {
                        try { FontMenuClosed(); } catch (Exception cleanup) { DebugSafeException.ReportLocal(cleanup, "Workshop.FontMenuOpenCleanup"); }
                        throw;
                    }
                });
            }
            /// <summary>Detaches the module's hide callback, unlocks the owned settings row and restores valid focus.</summary>
            private void FontMenuClosed()
            {
                if (!fontMenuOpen) return;
                fontMenuOpen = false;
                var events = EventSystem.current;
                var selected = events != null ? events.currentSelectedGameObject : null;
                bool returningFromItem = selected != null && adapter.optionLeases.Values.Any(item =>
                    item.Selectable != null && item.Selectable.gameObject == selected);
                try { if (combo != null) Call(combo, "remove_HideEvent", fontHidden); }
                finally
                {
                    try { if (dropdown != null) Call(dropdown, "Unlock"); }
                    finally { adapter.ReleaseOptions(); }
                }
                if (Visible && dropdownButton.IsInteractable())
                {
                    ReturnFontFocus();
                    if (returningFromItem && events != null && events.currentSelectedGameObject == selected)
                        events.SetSelectedGameObject(dropdownButton.gameObject);
                }
            }
            /// <summary>Uses the verified native focus service to return to the font button after dismissal.</summary>
            internal void ReturnFontFocus() => adapter.Focus(dropdownButton.gameObject);
            /// <summary>Requests native confirmation before restoring the module's independent preference defaults.</summary>
            /// <exception cref="InvalidOperationException">The active popup service or expected data fields cannot be resolved uniquely.</exception>
            /// <exception cref="MissingMethodException">The verified popup method is unavailable on the host.</exception>
            private void ConfirmReset(long request)
            {
                if (!adapter.resetAvailable) { commands.Dismiss(); WorkshopOperation.Observe("CommandRefused.ResetUnavailable"); return; }
                var managerType = adapter.game.GetType("PopupManager", true)!;
                var manager = Object.FindObjectOfType(managerType) ?? throw new InvalidOperationException("WorkshopNativePopupUnavailable");
                var currentField = adapter.currentPopup ?? throw new InvalidOperationException("WorkshopResetPopupSlotUnavailable");
                if (currentField.GetValue(manager) is Object existing && existing != null)
                {
                    WorkshopOperation.Observe("PopupRefused.Occupied");
                    DismissConfirmation();
                    return;
                }
                var show = managerType.GetMethod("ShowMainMenuPopup", InstanceFields) ?? throw new MissingMethodException("ShowMainMenuPopup");
                WorkshopOperation.Observe("PopupDataCreate");
                var dataType = show.GetParameters()[0].ParameterType; var data = Activator.CreateInstance(dataType)!;
                var fields = dataType.GetFields(InstanceFields | BindingFlags.DeclaredOnly); fields.Single(f => f.FieldType == typeof(string)).SetValue(data, WorkshopText.ResetPrompt);
                var buttons = fields.Single(f => f.FieldType.IsArray); var buttonType = buttons.FieldType.GetElementType()!; var values = Array.CreateInstance(buttonType, 2);
                var token = callbacks.BindPopup(request, (confirmed, listener) =>
                {
                    object value = Activator.CreateInstance(buttonType)!; var members = buttonType.GetFields(InstanceFields | BindingFlags.DeclaredOnly);
                    members.Single(f => f.FieldType == typeof(string)).SetValue(value, confirmed ? HF1TW.Core.PlayerText.Get("Confirm") : HF1TW.Core.PlayerText.Get("Cancel"));
                    members.Single(f => f.FieldType == typeof(UnityAction)).SetValue(value, listener);
                    values.SetValue(value, confirmed ? 0 : 1);
                }, expected => { ReconcileConfirmation(); return !disposed && Visible && ownedPopup != null && ReferenceEquals(activeRequest, expected); });
                buttons.SetValue(data, values); WorkshopOperation.Observe("PopupShowEnter"); show.Invoke(manager, new[] { data });
                popupManager = manager;
                ownedPopup = currentField.GetValue(manager) as Component;
                if (ownedPopup == null || !ownedPopup.gameObject.activeInHierarchy)
                {
                    DismissConfirmation();
                    throw new InvalidOperationException("WorkshopResetPopupNotObservedAfterShow");
                }
                activeRequest = token;
                token.ObserveInstance(ownedPopup.GetInstanceID);
                WorkshopOperation.Observe("NativePopupObserved instance=" + (token.Instance?.ToString() ?? "unknown"));
            }
            /// <summary>Capture only this page, its owned control and the current frame. No input data is sampled.</summary>
            private WorkshopOperation ObservePopup(WorkshopPageCallbacks.PopupRequest request) =>
                new WorkshopOperation("ResetPopupObservation", request.Origin, adapter.runtime.Model, adapter.runtime.Report,
                    page.GetInstanceID, null, () => Time.frameCount, request.OriginControl.HasValue ? () => request.OriginControl.Value : null, request.Instance);

            /// <summary>Releases only this page's decision token and borrowed observations.</summary>
            private void DismissConfirmation()
            {
                commands.Dismiss();
                ownedPopup = null; popupManager = null; activeRequest = null;
            }

            /// <summary>Release a pending token if the native service dismisses or replaces its popup independently.</summary>
            private void ReconcileConfirmation()
            {
                if (ReferenceEquals(popupManager, null)) return;
                try
                {
                    bool active = popupManager != null && ownedPopup != null && ownedPopup.gameObject.activeInHierarchy &&
                        ownedPopup == (Object?)adapter.currentPopup!.GetValue(popupManager);
                    if (active && Visible && adapter.runtime.Model.IsTaiwan) return;
                    using var scope = activeRequest == null ? null : ObservePopup(activeRequest);
                    WorkshopOperation.Observe(active ? "PopupOwnershipReleased" : "PopupClosedOrReplacedObserved");
                }
                catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.ResetPopupObservation"); }
                DismissConfirmation();
            }

            /// <summary>Reconcile the live popup before evaluating only this page's eligibility.</summary>
            private string? EditBlock()
            {
                ReconcileConfirmation();
                if (disposed || !Visible) return "Page";
                return ownedPopup != null ? "Modal blockedBy=" + (activeRequest?.Origin.ToString() ?? "unknown") : null;
            }

            /// <summary>Gate navigation and incidental page interaction using the current native frame.</summary>
            private bool AcceptsEdit() => EditBlock() == null && commands.CanDispatch(Time.frameCount);
            /// <summary>Closes this owned page, detaches exact native listeners and releases its cloned UI.</summary>
            public void Dispose()
            {
                if (disposed) return; Close(true); disposed = true;
                foreach (var item in nativeListeners) if (item.Item1 != null) item.Item1.onClick.RemoveListener(item.Item2);
                if (category != null) Object.Destroy(category); if (page != null) Object.Destroy(page); if (staging != null) Object.Destroy(staging);
            }
        }
        /// <summary>Uses native focus services to move selection only to the intended live control.</summary>
        /// <param name="target">Private UI object to select in the current Unity event system.</param>
        private void Focus(GameObject target)
        {
            try
            {
                var manager = game.GetType("Code.GameManagers.GameManager", true)!.GetMethod("get_Instance", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
                var selector = Call(manager, "get_UISelector")!; Call(selector, "MarkForSelection", target);
            }
            catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.NativeFocus"); if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(target); }
        }
        /// <summary>Refreshes each active owned page and drops abandoned settings views independently.</summary>
        internal void Refresh()
        {
            foreach (var pair in pages.ToArray())
                try { pair.Value.Refresh(); }
                catch (Exception error)
                {
                    Context(error, "PageRefresh", pair.Key.ToString(), game, "This page unavailable; other pages and independent runtimes preserved"); DebugSafeException.ReportLocal(error, "Workshop.PageRefresh"); runtime.Report("NativePageUnavailable");
                    try { pair.Value.Dispose(); } catch (Exception cleanup) { DebugSafeException.ReportLocal(cleanup, "Workshop.PageRefreshCleanup"); }
                    pages.Remove(pair.Key);
                }
        }
        /// <summary>Collects active labels under the current settings views for immediate same-page refresh.</summary>
        /// <returns>Distinct active TMP, uGUI and TextMesh components under each visible page's native settings root.</returns>
        /// <remarks>The hierarchy is observed on demand and enumeration can fail if a native page has been destroyed. The workshop coordinator owns the separate fallback to a core font request with no immediate page targets.</remarks>
        internal Component[] TextTargets() => pages.Values.Where(p => p.Visible).SelectMany(p =>
            p.Settings.GetComponentsInChildren<TMP_Text>(false).Cast<Component>().Concat(p.Settings.GetComponentsInChildren<Text>(false)).Concat(p.Settings.GetComponentsInChildren<TextMesh>(false))).Distinct(ReferenceComparer<Component>.Instance).ToArray();
        /// <summary>Refreshes only the native settings text participating in this workshop.</summary>
        internal void RefreshNativeText()
        {
            var localize = game.GetType("I2.Loc.Localize", true)!;
            foreach (var page in pages.Values.Where(p => p.Visible))
                foreach (var label in page.Settings.GetComponentsInChildren(localize, false)) Call(label, "OnLocalize", true);
        }
        /// <summary>Checks live ownership and refreshes current workshop information on bounded intervals.</summary>
        internal void Tick()
        {
            if (disposed) return;
            if (Time.unscaledTime >= nextOwnership)
            {
                nextOwnership = Time.unscaledTime + 1;
                foreach (var plan in hookPlans)
                {
                    if (plan.Method.DeclaringType?.Name == "ComboBomboItemButton")
                    { if (fontPickerAvailable) try { CheckHook(plan); } catch (Exception error) { DisableFontPicker(error); } }
                    else CheckHook(plan);
                }
            }
            if (routeNoticeAfter == 0) routeNoticeAfter = Time.unscaledTime + 10;
            if (Time.unscaledTime >= routeNoticeAfter && nativeEvents == 0 && pages.Count == 0)
            { runtime.Report("NativeRouteAwaitingSettingsEvent nativeEvents=0 mountedPages=0 pixels=UNITY_UNOBSERVED"); routeNoticeAfter = float.PositiveInfinity; }
            foreach (var pair in pages.Where(p => p.Value.Settings == null).ToArray()) { pair.Value.Dispose(); pages.Remove(pair.Key); }
            if (Time.unscaledTime >= nextInformation) { nextInformation = Time.unscaledTime + 0.5f; Refresh(); }
        }
        /// <summary>Detaches owned page and pooled-control listeners, then removes verified workshop hooks.</summary>
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            foreach (var page in pages.Values)
                try { page.Dispose(); }
                catch (Exception error) { Context(error, "PageCleanup", "SettingsView", game, "NativeCleanupIncomplete; hook cleanup continues"); DebugSafeException.ReportLocal(error, "Workshop.NativePageCleanup"); runtime.Report("NativeCleanupIncomplete"); }
            pages.Clear();
            try { ReleaseOptions(); } catch (Exception error) { DebugSafeException.ReportLocal(error, "Workshop.OptionCleanup"); runtime.Report("NativeCleanupIncomplete"); }
            foreach (var method in patched)
                try
                {
                    RemoveHook(hookPlans.Single(p => p.Method.Equals(method)));
                }
                catch (Exception error) { Context(error, "HookCleanup", method.ToString(), game, "NativeCleanupIncomplete; other owners preserved"); error.Data["method.token"] = method.MetadataToken; DebugSafeException.ReportLocal(error, "Workshop.NativeHookCleanup"); runtime.Report("NativeCleanupIncomplete"); }
            if (ReferenceEquals(current, this)) current = null;
        }
    }
    /// <summary>Routes an owned settings cancel event to native-style page navigation.</summary>
    internal sealed class WorkshopCancel : MonoBehaviour, ICancelHandler
    {
        /// <summary>Callback owned by the page that installed this cancel handler.</summary>
        internal Action? Cancel;
        /// <summary>Returns owned page navigation to the parent route and consumes the handled cancel event.</summary>
        /// <param name="eventData">Unity input event associated with the selection or cancellation.</param>
        public void OnCancel(BaseEventData eventData) { Cancel?.Invoke(); eventData.Use(); }
    }
    /// <summary>Handles links, diagnostic expansion and hover styling on the information section only.</summary>
    internal sealed class WorkshopInformationInteraction : MonoBehaviour, IPointerClickHandler, ISubmitHandler, IPointerEnterHandler, IPointerExitHandler
    {
        /// <summary>Actual text components eligible for link hit testing.</summary>
        internal TMP_Text[] Texts = Array.Empty<TMP_Text>();
        /// <summary>Owned TMP label containing project and license link regions.</summary>
        internal TMP_Text? Attribution;
        /// <summary>Changes only information expansion, independently of persistent player intent.</summary>
        internal Action? Toggle;
        /// <summary>True while the mouse is within the owned information region.</summary>
        private bool pointer;
        /// <summary>Event camera used to resolve pointer positions to TMP link regions.</summary>
        private Camera? pointerCamera;
        /// <summary>Last highlighted link identity, used to restore normal appearance on pointer exit.</summary>
        private string? hovered;
        /// <summary>Resolves a pointer into an actual TMP link region rather than treating the whole label as a URL.</summary>
        /// <param name="position">Pointer position used for TMP link hit testing.</param>
        /// <param name="camera">Event camera used to map screen coordinates to the TMP label.</param>
        /// <returns>First intersecting TMP link ID, or null when no active label reports a hit. The caller resolves supported destinations separately.</returns>
        private string? LinkAt(Vector2 position, Camera? camera)
        {
            foreach (var text in Texts)
            {
                if (text == null || !text.gameObject.activeInHierarchy) continue;
                int index = TMP_TextUtilities.FindIntersectingLink(text, position, camera);
                if (index >= 0) return text.textInfo.linkInfo[index].GetLinkID();
            }
            return null;
        }
        /// <summary>Refreshes the hovered attribution link without changing any saved settings.</summary>
        /// <param name="id">TMP link identifier currently under the pointer, or null after leaving it.</param>
        private void Hover(string? id)
        {
            if (hovered == id) return;
            hovered = id;
            if (Attribution != null) Attribution.text = WorkshopInformation.AttributionFor(id);
        }
        /// <summary>Starts link hit-testing with the relevant native event camera.</summary>
        /// <param name="data">Unity input event that triggered the hover, click or keyboard selection.</param>
        public void OnPointerEnter(PointerEventData data) { pointer = true; pointerCamera = data.enterEventCamera; }
        /// <summary>Clears link highlighting when the pointer leaves the information region.</summary>
        /// <param name="data">Unity input event that triggered the hover, click or keyboard selection.</param>
        public void OnPointerExit(PointerEventData data) { pointer = false; Hover(null); }
        /// <summary>Clears any pending information hover without changing game or player settings.</summary>
        private void OnDisable() { pointer = false; Hover(null); }
        /// <summary>Updates link styling only while a pointer remains in the owned information region.</summary>
        private void Update()
        {
            if (!pointer) return;
            try { Hover(LinkAt(Input.mousePosition, pointerCamera)); }
            catch (Exception error) { pointer = false; DebugSafeException.ReportLocal(error, "Workshop.InformationHover"); Hover(null); }
        }
        /// <summary>Handles an owned information click and follows only recognized project or license links.</summary>
        /// <param name="data">Unity input event that triggered the hover, click or keyboard selection.</param>
        public void OnPointerClick(PointerEventData data)
        {
            try
            {
                if (data.button != PointerEventData.InputButton.Left) return;
                string? id = LinkAt(data.position, data.pressEventCamera);
                string? url = id == null ? null : WorkshopInformation.Link(id);
                if (url != null) { Application.OpenURL(url); data.Use(); return; }
                if (data.clickCount > 0 && data.clickCount % 2 == 0) { Toggle?.Invoke(); data.Use(); }
            }
            catch (Exception error) { error.Data["targetId"] = GetInstanceID(); error.Data["outcome"] = "Only information click failed; preferences unchanged"; DebugSafeException.ReportLocal(error, "Workshop.InformationClick"); }
        }
        /// <summary>Handles keyboard/controller activation on the module's information widget.</summary>
        /// <param name="data">Unity input event that triggered the hover, click or keyboard selection.</param>
        public void OnSubmit(BaseEventData data) { Toggle?.Invoke(); data.Use(); }
    }
    /// <summary>Redirects native focus away from unselectable installed-font entries.</summary>
    internal sealed class WorkshopUnavailableOption : MonoBehaviour, ISelectHandler
    {
        /// <summary>Callback selecting a genuinely available option on native navigation.</summary>
        internal Action? Redirect;
        /// <summary>Redirects focus when native navigation lands on an unavailable font item.</summary>
        /// <param name="eventData">Unity input event associated with the selection or cancellation.</param>
        public void OnSelect(BaseEventData eventData) { Redirect?.Invoke(); }
    }
    /// <summary>Keeps a selected workshop control visible inside its containing scroll viewport.</summary>
    internal sealed class WorkshopScrollFocus : MonoBehaviour, ISelectHandler
    {
        /// <summary>Owned scroll container to reposition for this control's focus.</summary>
        internal ScrollRect? Scroll;
        /// <summary>Scrolls the native viewport just enough to expose the newly focused owned control.</summary>
        /// <param name="eventData">Unity input event associated with the selection or cancellation.</param>
        public void OnSelect(BaseEventData eventData)
        {
            var scroll = Scroll; if (scroll == null || scroll.viewport == null || scroll.content == null || scroll.content.rect.height <= scroll.viewport.rect.height) return;
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, transform);
            var viewport = scroll.viewport.rect; float delta = bounds.max.y > viewport.yMax ? viewport.yMax - bounds.max.y : bounds.min.y < viewport.yMin ? viewport.yMin - bounds.min.y : 0;
            if (delta != 0) { scroll.StopMovement(); scroll.content.anchoredPosition += new Vector2(0, delta); }
        }
    }
    // Replacement for native painters whose target requires MenuButton/SettingsOption.
    // All writes are to the cloned highlight image; no original callback is retained.
    /// <summary>Forwards select and hover transitions to the visual renderer of the workshop's own category control.</summary>
    internal sealed class WorkshopHighlight : MonoBehaviour, ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
    {
        /// <summary>Invokes the verified native painter with a resolved category state.</summary>
        private Action<WorkshopCategoryState>? paint;
        /// <summary>Last painted category state to avoid redundant native rendering work.</summary>
        private WorkshopCategoryState? last;
        /// <summary>Current keyboard/controller selection and pointer presence used in category painting.</summary>
        private bool selected, pointer;
        /// <summary>Holds the category's active-page appearance independently of hover.</summary>
        internal bool Pinned;
        /// <summary>Binds the verified native paint operation for this owned category.</summary>
        /// <param name="renderer">Applies the requested selected, highlighted or normal appearance to the owned category.</param>
        internal void Prepare(Action<WorkshopCategoryState> renderer) { paint = renderer; }
        /// <summary>Repaints the owned category only when selection, hover or open-page state changes.</summary>
        private void Update()
        {
            var selectable = GetComponent<Selectable>(); var active = selectable != null && selectable.IsInteractable() ? WorkshopText.CategoryState(selected, pointer, Pinned) : WorkshopCategoryState.None;
            if (last != active) { paint?.Invoke(active); last = active; }
        }
        /// <summary>Observes keyboard or controller selection of this category.</summary>
        /// <param name="data">Unity input event that triggered the hover, click or keyboard selection.</param>
        public void OnSelect(BaseEventData data) { selected = true; }
        /// <summary>Releases selection while preserving an active-page pin or current hover.</summary>
        /// <param name="data">Unity input event that triggered the hover, click or keyboard selection.</param>
        public void OnDeselect(BaseEventData data) { selected = false; }
        /// <summary>Sets the native hover state for this owned category.</summary>
        /// <param name="data">Unity input event that triggered the hover, click or keyboard selection.</param>
        public void OnPointerEnter(PointerEventData data) { pointer = true; }
        /// <summary>Releases only hover; the open-page selection remains pinned.</summary>
        /// <param name="data">Unity input event that triggered the hover, click or keyboard selection.</param>
        public void OnPointerExit(PointerEventData data) { pointer = false; }
        /// <summary>Clears ephemeral highlight state when this owned category is deactivated.</summary>
        private void OnDisable() { selected = false; pointer = false; Pinned = false; last = null; paint?.Invoke(WorkshopCategoryState.None); }
    }
}
