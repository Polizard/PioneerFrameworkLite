using System;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace PioneerFramework;

public enum WorldGroupCommand { Follow, Plan, Queue, Rendezvous }

public static class WorldViewKeys
{
    public static bool Usable(KeyCode key, bool hasFocus, bool modified, bool reserved) =>
        hasFocus && !modified && !reserved && key != KeyCode.None && key < KeyCode.Mouse0;

    public static bool HasFocus()
    {
        if (!Application.isFocused || GUIUtility.keyboardControl != 0 || GUIUtility.hotControl != 0 ||
            Find.WindowStack.AnySearchWidgetFocused || Find.WindowStack.WindowsPreventCameraMotion ||
            !WorldCelestialHost.CanUseWorld() || Find.UIRoot.screenshotMode.FiltersCurrentEvent ||
            (!WorldCelestialHost.Active && (Find.WorldSelector.SelectedObjects.Count > 0 || Find.WorldSelector.SelectedTile.Valid)) ||
            Find.DesignatorManager.SelectedDesignator != null) return false;
        foreach (var win in Find.WindowStack.Windows)
        {
            if (win is ImmediateWindow && !win.focusWhenOpened && !win.absorbInputAroundWindow) continue;
            if (win is FloatMenu || win.layer >= WindowLayer.Dialog || win.absorbInputAroundWindow) return false;
        }
        return true;
    }

    public static KeyBindingDef? Binding(WorldGroupCommand action) =>
        DefDatabase<KeyBindingDef>.GetNamedSilentFail("PFW_" + action);

    // 按玩家当前主键、副键判冲突。重绑后立即生效，不改写其他 Def 的设置。
    public static bool Reserved(KeyBindingDef owner, KeyCode key)
    {
        foreach (var pair in KeyPrefs.KeyPrefsData.keyPrefs)
            if (pair.Key != owner && (pair.Value.keyBindingA == key || pair.Value.keyBindingB == key)) return true;
        return false;
    }

    public static string Hint(WorldGroupCommand action)
    {
        var def = Binding(action);
        if (def == null || !KeyPrefs.KeyPrefsData.keyPrefs.TryGetValue(def, out var b)) return "";
        if (Usable(b.keyBindingA, true, false, Reserved(def, b.keyBindingA))) return b.keyBindingA.ToStringReadable();
        if (Usable(b.keyBindingB, true, false, Reserved(def, b.keyBindingB))) return b.keyBindingB.ToStringReadable();
        return b.keyBindingA == KeyCode.None && b.keyBindingB == KeyCode.None ? "" : "PFW_Conflict".Translate().ToString();
    }

    public static bool TryRead(Event e, out WorldGroupCommand action)
    {
        action = default;
        if (e.type != EventType.KeyDown || !Usable(e.keyCode, HasFocus(),
                e.shift || e.alt || e.control || e.command, false)) return false;
        foreach (WorldGroupCommand candidate in Enum.GetValues<WorldGroupCommand>())
        {
            var def = Binding(candidate);
            if (def == null || !def.KeyDownEvent || Reserved(def, e.keyCode)) continue;
            action = candidate;
            return true;
        }
        return false;
    }
}
