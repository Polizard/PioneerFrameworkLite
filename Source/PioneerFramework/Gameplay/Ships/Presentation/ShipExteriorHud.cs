using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships.Presentation
{
    /// <summary>
    /// 舰外视图 HUD：模式切换（内部/外观/剖切）、显示开关、剖切滑块、选中信息、聚焦、重叠候选列表与快捷键。
    /// 画在 GameComponentOnGUI（UIRoot.UIRootOnGUI 内、窗口栈之前），只在当前地图确在绘制且快照有外部件时显示；
    /// 鼠标在任意窗口上时不接受 HUD 点击（避免越过窗口栈抢点击）。所有规则调用 ShipMapViewService。
    /// 文案用中文直写：本工作项不新增 Keyed 语言键（避免改动他组 Defs/Languages），后续可统一迁到 Translate。
    /// </summary>
    internal static class ShipExteriorHud
    {
        /// <summary>最近一次 HUD 面板矩形（GUI 坐标，左上原点）；服务用它排除“鼠标在 HUD 上”的场景悬停。</summary>
        internal static Rect PanelRect;

        private const float PanelWidth = 392f;
        private const float Pad = 10f;

        private static readonly Color PanelColor = new(0.04f, 0.075f, 0.105f, 0.94f);
        private static readonly Color AccentColor = new(0.22f, 0.9f, 0.75f, 1f);
        private static readonly Color DimColor = new(0.72f, 0.80f, 0.84f, 1f);
        private static readonly Color ButtonColor = new(0.12f, 0.18f, 0.23f, 0.95f);
        private static readonly Color RowHover = new(0.20f, 0.32f, 0.38f, 0.95f);
        private static readonly Color RowSelected = new(0.25f, 0.42f, 0.36f, 0.95f);
        private static readonly Color RowIdle = new(0.08f, 0.12f, 0.16f, 0.85f);
        private static readonly Color FocusColor = new(0.18f, 0.36f, 0.33f, 0.95f);

        public static void OnGUI()
        {
            Event? e = Event.current;
            if (e == null) return;
            if (HandleShortcuts(e)) return;

            ShipViewState state = ShipMapViewService.State;
            IReadOnlyList<ShipExteriorPart> parts = ShipMapViewService.Parts;
            ShipPartSelection? selected = ShipMapViewService.SelectedPart;
            int candidateCount = state.Candidates.Count;
            bool section = state.Mode == ShipViewMode.Section;
            bool hasFocusRow = state.FocusCraftId >= 0 || selected.HasValue;
            int candidateRows = candidateCount > 1 ? Mathf.Min(candidateCount, 5) : 0;
            bool moreCandidates = candidateCount > candidateRows;

            float height = 8f + 20f + 4f + 24f + 4f
                + (section ? 32f : 0f)
                + (selected.HasValue ? 38f : 0f)
                + (hasFocusRow ? 24f : 0f)
                + (candidateRows > 0 ? 18f + candidateRows * 20f + (moreCandidates ? 14f : 0f) : 0f)
                + 18f + 8f;
            float x = 16f;
            float y = Mathf.Max(8f, UI.screenHeight - height - 96f);
            PanelRect = new Rect(x, y, PanelWidth, height);

            bool overWindow = Find.WindowStack != null && Find.WindowStack.GetWindowAt(UI.MousePositionOnUIInverted) != null;
            bool interactive = !overWindow;
            Vector2 mouse = e.mousePosition;

            Color oldColor = GUI.color;
            TextAnchor oldAnchor = Text.Anchor;
            GameFont oldFont = Text.Font;
            try
            {
                Widgets.DrawBoxSolid(PanelRect, PanelColor);
                Widgets.DrawBoxSolid(new Rect(PanelRect.x, PanelRect.y, 3f, PanelRect.height), AccentColor);
                float cy = PanelRect.y + 8f;
                float innerLeft = PanelRect.x + Pad;
                float innerWidth = PanelRect.width - Pad * 2f;

                // 标题行
                Text.Anchor = TextAnchor.MiddleLeft;
                Text.Font = GameFont.Small;
                GUI.color = Color.white;
                Widgets.Label(new Rect(innerLeft, cy, innerWidth - 110f, 20f), "舰外零件视图");
                Text.Anchor = TextAnchor.MiddleRight;
                Text.Font = GameFont.Tiny;
                GUI.color = DimColor;
                Widgets.Label(new Rect(innerLeft + innerWidth - 150f, cy, 150f, 20f),
                    state.Enabled ? "部件 " + parts.Count : "已隐藏（不拦截输入）");
                cy += 20f + 4f;

                // 模式按钮 + 显隐 + 清除
                float bx = innerLeft;
                if (Button(new Rect(bx, cy, 62f, 24f), "内部 F6", interactive, state.Mode == ShipViewMode.Interior))
                    ShipMapViewService.SetMode(ShipViewMode.Interior);
                bx += 62f + 4f;
                if (Button(new Rect(bx, cy, 62f, 24f), "外观 F7", interactive, state.Mode == ShipViewMode.Exterior))
                    ShipMapViewService.SetMode(ShipViewMode.Exterior);
                bx += 62f + 4f;
                if (Button(new Rect(bx, cy, 62f, 24f), "剖切 F8", interactive, state.Mode == ShipViewMode.Section))
                    ShipMapViewService.SetMode(ShipViewMode.Section);
                bx += 62f + 4f;
                if (Button(new Rect(bx, cy, 92f, 24f), state.Enabled ? "隐藏舰外" : "显示舰外", interactive, !state.Enabled))
                    ShipMapViewService.SetEnabled(!state.Enabled);
                bx += 92f + 4f;
                float clearWidth = Mathf.Max(40f, innerLeft + innerWidth - bx);
                if (Button(new Rect(bx, cy, clearWidth, 24f), "清除", interactive, false))
                {
                    ShipMapViewService.ClearFocus();
                    ShipMapViewService.ClearSelection();
                }
                cy += 24f + 4f;

                // 剖切滑块
                if (section)
                {
                    ShipMapViewService.GetSectionRange(out float minH, out float maxH);
                    float value = state.SectionHeight;
                    Text.Anchor = TextAnchor.MiddleLeft;
                    Text.Font = GameFont.Tiny;
                    GUI.color = DimColor;
                    Widgets.Label(new Rect(innerLeft, cy, 112f, 24f), "剖切高度 " + value.ToString("F1", CultureInfo.InvariantCulture) + " m");
                    var sliderRect = new Rect(innerLeft + 110f, cy, innerWidth - 110f, 24f);
                    if (interactive)
                    {
                        float newValue = Widgets.HorizontalSlider(sliderRect, value, minH, maxH, true, null,
                            minH.ToString("F0", CultureInfo.InvariantCulture), maxH.ToString("F0", CultureInfo.InvariantCulture), 0.1f);
                        if (Mathf.Abs(newValue - state.SectionHeight) > 0.001f)
                            ShipMapViewService.SetSectionHeight(newValue);
                    }
                    else
                    {
                        Widgets.DrawBoxSolid(new Rect(sliderRect.x, sliderRect.y + 10f, sliderRect.width, 4f), ButtonColor);
                        float t = Mathf.InverseLerp(minH, maxH, value);
                        Widgets.DrawBoxSolid(new Rect(sliderRect.x + sliderRect.width * t - 2f, sliderRect.y + 5f, 4f, 14f), AccentColor);
                    }
                    cy += 32f;
                }

                // 选中信息
                if (selected.HasValue)
                {
                    ShipPartSelection sel = selected.Value;
                    string status = !sel.installed ? "施工目标（未安装）"
                        : (sel.flags & ShipPartVisualFlags.Conflict) != 0 ? "冲突"
                        : (sel.flags & ShipPartVisualFlags.Working) != 0 ? "工作中" : "";
                    Text.Anchor = TextAnchor.MiddleLeft;
                    Text.Font = GameFont.Small;
                    GUI.color = Color.white;
                    string line = "选中：" + sel.craftName + " / " + sel.label + (status.Length > 0 ? "  [" + status + "]" : "");
                    Widgets.Label(new Rect(innerLeft, cy, innerWidth, 18f), line);
                    cy += 18f;
                    Text.Font = GameFont.Tiny;
                    GUI.color = DimColor;
                    string detail = sel.installed
                        ? "实例 " + sel.instanceId + " · 高度 " + sel.height.ToString("F1", CultureInfo.InvariantCulture) + " m"
                        : "实例 " + sel.instanceId + " · 设计目标（不可拾取）";
                    Widgets.Label(new Rect(innerLeft, cy, innerWidth, 16f), detail);
                    cy += 20f;
                }

                // 聚焦行
                if (hasFocusRow)
                {
                    var rowRect = new Rect(innerLeft, cy, innerWidth, 22f);
                    if (state.FocusCraftId >= 0)
                    {
                        string focusName = "";
                        for (int i = 0; i < parts.Count; i++)
                        {
                            if (parts[i].craftId != state.FocusCraftId) continue;
                            focusName = parts[i].craftName;
                            break;
                        }
                        Text.Anchor = TextAnchor.MiddleLeft;
                        Text.Font = GameFont.Tiny;
                        GUI.color = DimColor;
                        Widgets.Label(new Rect(rowRect.x, rowRect.y, rowRect.width - 110f, rowRect.height),
                            "聚焦：" + focusName + "（别船淡化，拾取优先本船）");
                        if (Button(new Rect(rowRect.xMax - 104f, rowRect.y, 104f, 22f), "取消聚焦", interactive, false))
                            ShipMapViewService.ClearFocus();
                    }
                    else if (selected.HasValue)
                    {
                        Text.Anchor = TextAnchor.MiddleLeft;
                        Text.Font = GameFont.Tiny;
                        GUI.color = DimColor;
                        Widgets.Label(new Rect(rowRect.x, rowRect.y, rowRect.width - 104f, rowRect.height),
                            "多船重叠时可聚焦本船");
                        if (Button(new Rect(rowRect.xMax - 100f, rowRect.y, 100f, 22f), "聚焦所选船", interactive, false))
                            ShipMapViewService.FocusCraft(selected.Value.craftId);
                    }
                    cy += 24f;
                }

                // 重叠候选列表
                if (candidateRows > 0)
                {
                    Text.Anchor = TextAnchor.MiddleLeft;
                    Text.Font = GameFont.Tiny;
                    GUI.color = DimColor;
                    Widgets.Label(new Rect(innerLeft, cy, innerWidth, 16f), "重叠候选（重复点击同一处按深度循环；点击行直接选中）");
                    cy += 18f;
                    int hoverIndex = -1;
                    for (int i = 0; i < candidateRows; i++)
                    {
                        var row = new Rect(innerLeft, cy, innerWidth, 19f);
                        bool activeRow = i == state.CandidateCursor;
                        bool hover = interactive && row.Contains(mouse);
                        if (hover) hoverIndex = i;
                        Widgets.DrawBoxSolid(row, activeRow ? RowSelected : hover ? RowHover : RowIdle);
                        string label;
                        if (i < state.Candidates.Count && ShipMapViewService.TryGetPart(state.Candidates[i].craftId, state.Candidates[i].instanceId, out ShipExteriorPart part))
                            label = (activeRow ? "▶ " : "   ") + (i + 1) + ". " + part.label + " · " + part.craftName
                                + " · 高 " + part.heightCenter.ToString("F1", CultureInfo.InvariantCulture) + " m";
                        else if (i < state.Candidates.Count)
                            label = (activeRow ? "▶ " : "   ") + (i + 1) + ". " + state.Candidates[i].instanceId;
                        else
                            label = "";
                        Text.Anchor = TextAnchor.MiddleLeft;
                        Text.Font = GameFont.Tiny;
                        GUI.color = Color.white;
                        Widgets.Label(new Rect(row.x + 6f, row.y, row.width - 12f, row.height), label);
                        if (interactive && Widgets.ButtonInvisible(row))
                            ShipMapViewService.SelectCandidate(i);
                        cy += 20f;
                    }
                    if (moreCandidates)
                    {
                        Text.Anchor = TextAnchor.MiddleLeft;
                        Text.Font = GameFont.Tiny;
                        GUI.color = DimColor;
                        Widgets.Label(new Rect(innerLeft, cy, innerWidth, 14f), "… 还有 " + (candidateCount - candidateRows) + " 个候选");
                        cy += 14f;
                    }
                    ShipMapViewService.SetHudHover(interactive ? hoverIndex : -1);
                }

                // 快捷键提示
                Text.Anchor = TextAnchor.MiddleLeft;
                Text.Font = GameFont.Tiny;
                GUI.color = DimColor;
                Widgets.Label(new Rect(innerLeft, cy, innerWidth, 16f), "F6 内部 · F7 外观 · F8 剖切 · F9 清除选择/聚焦");
            }
            finally
            {
                GUI.color = oldColor;
                Text.Anchor = oldAnchor;
                Text.Font = oldFont;
            }
        }

        private static bool HandleShortcuts(Event e)
        {
            if (e.type != EventType.KeyDown) return false;
            KeyCode key = e.keyCode;
            if (key != KeyCode.F6 && key != KeyCode.F7 && key != KeyCode.F8 && key != KeyCode.F9) return false;
            if (Find.WindowStack != null && Find.WindowStack.WindowsPreventCameraMotion) return false;
            if (Find.DesignatorManager?.SelectedDesignator != null) return false;
            if (Find.Targeter != null && Find.Targeter.IsTargeting) return false;
            switch (key)
            {
                case KeyCode.F6: ShipMapViewService.SetMode(ShipViewMode.Interior); break;
                case KeyCode.F7: ShipMapViewService.SetMode(ShipViewMode.Exterior); break;
                case KeyCode.F8: ShipMapViewService.SetMode(ShipViewMode.Section); break;
                case KeyCode.F9:
                    ShipMapViewService.ClearFocus();
                    ShipMapViewService.ClearSelection();
                    break;
            }
            e.Use();
            return true;
        }

        private static bool Button(Rect rect, string label, bool interactive, bool active)
        {
            bool clicked = false;
            if (interactive)
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = Color.white;
                clicked = Widgets.ButtonText(rect, label);
            }
            else
            {
                Widgets.DrawBoxSolid(rect, active ? FocusColor : ButtonColor);
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = DimColor;
                Widgets.Label(rect, label);
            }
            if (active) Widgets.DrawBoxSolid(new Rect(rect.x + 4f, rect.yMax - 3f, rect.width - 8f, 2f), AccentColor);
            return clicked;
        }
    }
}
