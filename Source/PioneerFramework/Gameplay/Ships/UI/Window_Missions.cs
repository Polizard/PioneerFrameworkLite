using System;
using System.Collections.Generic;
using System.Globalization;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 航天计划任务窗口的公开入口（玩家/调试/子模组统一从这里打开）。
    /// Open() 只创建窗口不自动入栈；Show() 创建并加入 WindowStack（无游戏/窗口系统不可用时给出提示，不抛异常）。
    /// </summary>
    public static class MissionWindowLauncher
    {
        public static Window_Missions Open() => new Window_Missions();

        public static Window_Missions Show()
        {
            Window_Missions window = Open();
            if (Current.Game == null)
            {
                Messages.Message("当前没有进行中的游戏，无法打开任务窗口。", MessageTypeDefOf.RejectInput, false);
                return window;
            }
            if (Find.WindowStack == null)
            {
                Messages.Message("窗口系统不可用，无法打开任务窗口。", MessageTypeDefOf.RejectInput, false);
                return window;
            }
            Find.WindowStack.Add(window);
            return window;
        }
    }

    /// <summary>
    /// 玩家可用的任务管理窗口（阶段二 §4「任务编排与运行」，验收 S06；界面布局留待后续统一裁定）。
    /// 三个页签：
    /// · 模板库：模板列表（含子模组预设）、新建/编辑/另存副本/删除、动作序列/触发条件/所需能力/异常处理动作/关联设计图与飞行程序；
    /// · 下达任务：选择模板、选择成品航天器创建单体或批量任务（未完工船会被明确拒绝且不加入，不影响其它船）；
    /// · 任务列表：查看状态/进度/受阻原因/结果/资源/历史，暂停/继续/取消/保留/推进/推进至完成/替换执行对象。
    /// 事实源一律实时读取 MissionManager/CraftRegistry/注册表（不缓存状态）；能力判定由运行时快照经 CraftCapabilityService 生成。
    /// 文本直接使用中文（本窗口未新增 Keyed XML，避免与其他工作项的语言文件互相覆盖）；真实布局/鼠标/滚动尚未在游戏内人工验收。
    /// </summary>
    public sealed class Window_Missions : Window
    {
        private enum MissionTab { Templates = 0, Create = 1, Missions = 2 }

        private static readonly Color PanelFill = new(1f, 1f, 1f, 0.04f);
        private static readonly Color Dim = new(0.68f, 0.73f, 0.78f, 1f);
        private static readonly Color Good = new(0.55f, 0.92f, 0.66f, 1f);
        private static readonly Color Warn = new(0.98f, 0.80f, 0.42f, 1f);
        private static readonly Color Bad = new(1f, 0.56f, 0.52f, 1f);
        private static readonly Color Info = new(0.58f, 0.84f, 0.96f, 1f);

        private MissionTab tab = MissionTab.Missions;
        private string status = "模板可提前保存；实际任务只能绑定已完工的成品航天器创建。";
        private bool statusIsError;

        // 模板编辑区
        private Vector2 templateListScroll;
        private Vector2 registeredActionScroll;
        private Vector2 editorScroll;
        private string selectedTemplateId = "";
        private string editingTemplateId = "";
        private string editingSourceLabel = "新建";
        private string editName = "新任务模板";
        private string editDescription = "";
        private string editDesignId = "";
        private string editFlightProgramId = "";
        private string editNotes = "";
        private CraftCapabilities editRequiredCapabilities = CraftCapabilities.None;
        private readonly List<string> editActionIds = new();
        private readonly List<string> editTriggerIds = new();
        private readonly List<string> editExceptionActionIds = new();

        // 下达任务页签
        private Vector2 createTemplateScroll;
        private Vector2 createCraftScroll;
        private Vector2 createResultScroll;
        private string createTemplateId = "";
        private int singleCraftId = -1;
        private readonly List<int> batchCraftIds = new();
        private readonly List<string> createResultLines = new();

        // 任务列表页签
        private Vector2 missionListScroll;
        private Vector2 missionHistoryScroll;
        private Vector2 replaceCraftScroll;
        private string selectedMissionId = "";

        public override Vector2 InitialSize => new(Mathf.Min(1120f, UI.screenWidth - 24f), Mathf.Min(800f, UI.screenHeight - 42f));
        protected override float Margin => 0f;

        public Window_Missions()
        {
            doCloseX = true;
            closeOnCancel = true;
            absorbInputAroundWindow = true;
            preventCameraMotion = true;
            draggable = true;
            resizeable = true;
        }

        public override void DoWindowContents(Rect inRect)
        {
            // Text.* 是全局静态状态：本窗口画完必须还原，否则帧末会触发
            // “Word wrap was false at end of frame.”（Text.StartOfOnGUI 的检查）。
            bool previousWordWrap = Text.WordWrap;
            GameFont previousFont = Text.Font;
            TextAnchor previousAnchor = Text.Anchor;
            try
            {
                DoWindowContentsCore(inRect);
            }
            finally
            {
                Text.WordWrap = previousWordWrap;
                Text.Font = previousFont;
                Text.Anchor = previousAnchor;
            }
        }

        private void DoWindowContentsCore(Rect inRect)
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.WordWrap = false;
            Widgets.DrawBoxSolid(inRect, new Color(0.065f, 0.072f, 0.088f, 1f));

            if (Current.Game == null)
            {
                Widgets.Label(new Rect(16f, 44f, inRect.width - 32f, 24f), "当前没有进行中的游戏，无法管理任务。");
                return;
            }
            MissionManager? manager = MissionManager.Instance;
            if (manager == null)
            {
                Widgets.Label(new Rect(16f, 44f, inRect.width - 32f, 24f), "任务管理器尚未初始化（MissionManager 未挂载）；请进入存档后重试。");
                return;
            }

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(12f, 6f, inRect.width - 24f, 30f), "先驱框架 · 航天计划任务");
            Text.Font = GameFont.Small;

            Color oldColor = GUI.color;
            GUI.color = statusIsError ? Bad : (string.IsNullOrEmpty(status) ? Dim : Good);
            Widgets.Label(new Rect(12f, 34f, inRect.width - 24f, 22f), status);
            GUI.color = oldColor;

            const float tabY = 62f;
            DrawTabButton(new Rect(12f, tabY, 120f, 28f), "模板库", MissionTab.Templates);
            DrawTabButton(new Rect(136f, tabY, 120f, 28f), "下达任务", MissionTab.Create);
            DrawTabButton(new Rect(260f, tabY, 120f, 28f), "任务列表", MissionTab.Missions);
            GUI.color = Dim;
            Widgets.Label(new Rect(396f, tabY + 4f, inRect.width - 408f, 22f), "多船协同/自动调度：" + MissionManager.DescribeCoordinationUnavailable());
            GUI.color = oldColor;

            var area = new Rect(8f, tabY + 36f, inRect.width - 16f, inRect.height - tabY - 44f);
            EnsureSelections(manager);
            switch (tab)
            {
                case MissionTab.Templates: DrawTemplatesTab(area, manager); break;
                case MissionTab.Create: DrawCreateTab(area, manager); break;
                default: DrawMissionsTab(area, manager); break;
            }
        }

        private void DrawTabButton(Rect rect, string label, MissionTab target)
        {
            string text = (tab == target ? "● " : "○ ") + label;
            if (Widgets.ButtonText(rect, text)) tab = target;
        }

        private void SetStatus(string message, bool error)
        {
            status = message ?? "";
            statusIsError = error;
        }

        private void EnsureSelections(MissionManager manager)
        {
            List<MissionTemplate> all = manager.AllTemplates();
            bool selectedFound = false;
            bool createFound = false;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].id == selectedTemplateId) selectedFound = true;
                if (all[i].id == createTemplateId) createFound = true;
            }
            if (!selectedFound) selectedTemplateId = all.Count > 0 ? all[0].id : "";
            if (!createFound) createTemplateId = all.Count > 0 ? all[0].id : "";

            IReadOnlyList<MissionRecord> missions = manager.Missions;
            bool missionFound = false;
            for (int i = 0; i < missions.Count; i++)
                if (missions[i] != null && missions[i].missionId == selectedMissionId) { missionFound = true; break; }
            if (!missionFound) selectedMissionId = missions.Count > 0 ? missions[missions.Count - 1].missionId : "";
        }

        // ── 页签一：模板库 ────────────────────────────────────────────────

        private void DrawTemplatesTab(Rect area, MissionManager manager)
        {
            List<MissionTemplate> all = manager.AllTemplates();
            float leftW = Mathf.Min(390f, area.width * 0.42f);
            float rightX = leftW + 10f;
            float rightW = Mathf.Max(220f, area.width - rightX);

            if (Widgets.ButtonText(new Rect(0f, 0f, 112f, 24f), "新建模板"))
            {
                NewTemplateEditor();
                selectedTemplateId = "";
                SetStatus("已打开空白模板编辑区；编辑动作序列后点“保存模板”。", false);
            }
            Widgets.Label(new Rect(120f, 2f, leftW - 120f, 22f), "模板列表（含预设）");

            float listH = Mathf.Max(150f, area.height * 0.40f);
            var listRect = new Rect(0f, 30f, leftW, listH - 30f);
            float rowH = 46f;
            var listContent = new Rect(0f, 0f, listRect.width - 18f, Mathf.Max(1, all.Count) * rowH + 6f);
            Widgets.BeginScrollView(listRect, ref templateListScroll, listContent);
            float ry = 0f;
            for (int i = 0; i < all.Count; i++)
            {
                MissionTemplate t = all[i];
                bool isPreset = MissionPresetRegistry.Find(t.id) != null;
                string mark = selectedTemplateId == t.id ? "● " : "○ ";
                string badge = isPreset ? "[预设]" : "[自建 v" + t.revision + "]";
                Widgets.Label(new Rect(0f, ry + 2f, listContent.width - 68f, 20f), mark + t.name + " " + badge);
                Widgets.Label(new Rect(0f, ry + 21f, listContent.width - 68f, 18f),
                    t.id + " · 动作 " + t.actionIds.Count + " · 能力 " + MissionTemplateRules.DescribeCapabilities(t.requiredCapabilities));
                if (Widgets.ButtonText(new Rect(listContent.width - 62f, ry + 8f, 58f, 24f), "载入"))
                {
                    selectedTemplateId = t.id;
                    LoadTemplateForEdit(t, isPreset);
                }
                ry += rowH;
            }
            Widgets.EndScrollView();

            float actY = listH + 8f;
            Widgets.Label(new Rect(0f, actY, leftW, 22f), "已注册动作（来自 MissionActionRegistry；点击加到编辑中的模板）");
            var actRect = new Rect(0f, actY + 24f, leftW, Mathf.Max(80f, area.height - actY - 24f));
            IReadOnlyList<IMissionAction> actions = MissionActionRegistry.Actions;
            if (actions.Count == 0)
            {
                Widgets.Label(new Rect(0f, actY + 28f, leftW - 8f, 40f), "（暂无已注册动作：需要子模组提供；调试菜单可注册示例预设/动作）");
            }
            else
            {
                float actRowH = 44f;
                var actContent = new Rect(0f, 0f, actRect.width - 18f, actions.Count * actRowH + 6f);
                Widgets.BeginScrollView(actRect, ref registeredActionScroll, actContent);
                float ay = 0f;
                for (int i = 0; i < actions.Count; i++)
                {
                    IMissionAction action = actions[i];
                    Widgets.Label(new Rect(0f, ay + 2f, actContent.width - 112f, 20f), action.Label + " [" + action.Id + "]");
                    Widgets.Label(new Rect(0f, ay + 20f, actContent.width - 112f, 18f),
                        "所需能力：" + MissionTemplateRules.DescribeCapabilities(action.RequiredCapabilities));
                    if (Widgets.ButtonText(new Rect(actContent.width - 108f, ay + 8f, 52f, 24f), "动作+"))
                    {
                        editActionIds.Add(action.Id);
                        SetStatus("已把动作 [" + action.Id + "] 追加到编辑中的模板。", false);
                    }
                    if (Widgets.ButtonText(new Rect(actContent.width - 52f, ay + 8f, 52f, 24f), "异常+"))
                    {
                        editExceptionActionIds.Add(action.Id);
                        SetStatus("已把动作 [" + action.Id + "] 定义为异常处理动作（框架不自动执行）。", false);
                    }
                    ay += actRowH;
                }
                Widgets.EndScrollView();
            }

            // 右列：模板编辑区
            var editorRect = new Rect(rightX, 0f, rightW, area.height);
            Widgets.DrawBoxSolid(editorRect, PanelFill);
            var inner = new Rect(rightX + 6f, 4f, rightW - 24f, area.height - 8f);
            float contentH = 640f + editActionIds.Count * 24f + editExceptionActionIds.Count * 24f + MissionTriggerRegistry.Triggers.Count * 22f;
            Widgets.BeginScrollView(inner, ref editorScroll, new Rect(0f, 0f, inner.width - 18f, contentH));
            DrawTemplateEditor(inner.width - 18f, manager);
            Widgets.EndScrollView();
        }

        private void DrawTemplateEditor(float w, MissionManager manager)
        {
            float y = 0f;
            string editing = string.IsNullOrEmpty(editingTemplateId) ? "新建模板（保存后分配 id）" : editingTemplateId;
            Widgets.Label(new Rect(0f, y, w, 22f), "编辑区：" + editing + " " + editingSourceLabel);
            y += 26f;

            Widgets.Label(new Rect(0f, y + 2f, 56f, 22f), "名称");
            editName = Widgets.TextField(new Rect(58f, y, Mathf.Min(300f, w - 60f), 24f), editName);
            y += 30f;

            Widgets.Label(new Rect(0f, y + 2f, 56f, 22f), "描述");
            editDescription = Widgets.TextField(new Rect(58f, y, w - 60f, 24f), editDescription);
            y += 30f;

            Widgets.Label(new Rect(0f, y + 2f, 56f, 22f), "备注");
            editNotes = Widgets.TextField(new Rect(58f, y, w - 60f, 24f), editNotes);
            y += 34f;

            float half = Mathf.Max(140f, (w - 90f) * 0.5f);
            Widgets.Label(new Rect(0f, y + 2f, 78f, 22f), "设计图 id");
            editDesignId = Widgets.TextField(new Rect(80f, y, half - 80f, 24f), editDesignId);
            float fx = half + 8f;
            Widgets.Label(new Rect(fx, y + 2f, 96f, 22f), "飞行程序 id");
            editFlightProgramId = Widgets.TextField(new Rect(fx + 98f, y, Mathf.Max(60f, w - fx - 98f), 24f), editFlightProgramId);
            y += 34f;

            Widgets.Label(new Rect(0f, y, w, 22f), "动作序列（按顺序执行；来自已注册动作）：");
            y += 24f;
            if (editActionIds.Count == 0) { Widgets.Label(new Rect(8f, y, w - 8f, 22f), "（空：从左侧“已注册动作”点“动作+”追加）"); y += 24f; }
            for (int i = 0; i < editActionIds.Count; i++)
            {
                string id = editActionIds[i];
                IMissionAction? action = MissionActionRegistry.Find(id);
                string label = action == null ? "(未注册) " : action.Label + " ";
                Widgets.Label(new Rect(8f, y + 2f, w - 78f, 22f), (i + 1) + ". " + label + "[" + id + "]");
                if (Widgets.ButtonText(new Rect(w - 66f, y, 62f, 22f), "移除"))
                {
                    editActionIds.RemoveAt(i);
                    i--;
                    continue;
                }
                y += 24f;
            }
            y += 6f;

            Widgets.Label(new Rect(0f, y, w, 22f), "异常处理动作（预设可声明；框架只记录/展示，不自动执行应急行为）：");
            y += 24f;
            if (editExceptionActionIds.Count == 0) { Widgets.Label(new Rect(8f, y, w - 8f, 22f), "（无）"); y += 24f; }
            for (int i = 0; i < editExceptionActionIds.Count; i++)
            {
                string id = editExceptionActionIds[i];
                IMissionAction? action = MissionActionRegistry.Find(id);
                string label = action == null ? "(未注册) " : action.Label + " ";
                Widgets.Label(new Rect(8f, y + 2f, w - 78f, 22f), label + "[" + id + "]");
                if (Widgets.ButtonText(new Rect(w - 66f, y, 62f, 22f), "移除"))
                {
                    editExceptionActionIds.RemoveAt(i);
                    i--;
                    continue;
                }
                y += 24f;
            }
            y += 6f;

            Widgets.Label(new Rect(0f, y, w, 22f), "所需能力（用 CraftCapabilityService 评估实际航天器；缺失只阻塞该实例）：");
            y += 24f;
            float colW = Mathf.Max(90f, w / 3f);
            int col = 0;
            float cx = 4f;
            float cy = y;
            foreach (CraftCapabilities flag in CraftCapabilityRules.AllFlags)
            {
                bool on = (editRequiredCapabilities & flag) == flag;
                Widgets.CheckboxLabeled(new Rect(cx, cy, colW - 4f, 22f), CraftCapabilityRules.Describe(flag), ref on);
                if (on != ((editRequiredCapabilities & flag) == flag))
                    editRequiredCapabilities = on ? (editRequiredCapabilities | flag) : (editRequiredCapabilities & ~flag);
                col++;
                if (col >= 3) { col = 0; cx = 4f; cy += 22f; }
                else cx += colW;
            }
            y = cy + 26f;

            Widgets.Label(new Rect(0f, y, w, 22f), "触发条件（全部满足才推进；manual = 手动推进）：");
            y += 24f;
            var knownTriggers = new HashSet<string>(StringComparer.Ordinal);
            IReadOnlyList<IMissionTrigger> triggers = MissionTriggerRegistry.Triggers;
            if (triggers.Count == 0) { Widgets.Label(new Rect(8f, y, w - 8f, 22f), "（暂无已注册触发条件）"); y += 24f; }
            for (int i = 0; i < triggers.Count; i++)
            {
                IMissionTrigger trigger = triggers[i];
                knownTriggers.Add(trigger.Id);
                bool on = editTriggerIds.Contains(trigger.Id);
                Widgets.CheckboxLabeled(new Rect(4f, y, w - 8f, 22f), trigger.Label + " [" + trigger.Id + "]", ref on);
                if (on) { if (!editTriggerIds.Contains(trigger.Id)) editTriggerIds.Add(trigger.Id); }
                else editTriggerIds.Remove(trigger.Id);
                y += 22f;
            }
            for (int i = 0; i < editTriggerIds.Count; i++)
            {
                if (knownTriggers.Contains(editTriggerIds[i])) continue;
                Widgets.Label(new Rect(8f, y + 2f, w - 78f, 22f), "(未注册触发条件) [" + editTriggerIds[i] + "]");
                if (Widgets.ButtonText(new Rect(w - 66f, y, 62f, 22f), "移除")) { editTriggerIds.RemoveAt(i); i--; continue; }
                y += 24f;
            }
            y += 8f;

            if (Widgets.ButtonText(new Rect(0f, y, 150f, 28f), "保存模板"))
            {
                MissionTemplate template = BuildEditorTemplate(editingTemplateId, false);
                MissionTemplate? saved = manager.SaveTemplate(template, out string error);
                if (saved == null) SetStatus("保存模板失败：" + error, true);
                else
                {
                    editingTemplateId = saved.id;
                    editingSourceLabel = "（自建）";
                    selectedTemplateId = saved.id;
                    SetStatus("模板已保存：[" + saved.id + "]「" + saved.name + "」v" + saved.revision + "（可先于航天器提前保存）。", false);
                }
            }
            if (Widgets.ButtonText(new Rect(158f, y, 150f, 28f), "另存为新模板"))
            {
                MissionTemplate template = BuildEditorTemplate("", true);
                MissionTemplate? saved = manager.SaveTemplate(template, out string error);
                if (saved == null) SetStatus("另存失败：" + error, true);
                else
                {
                    editingTemplateId = saved.id;
                    editingSourceLabel = "（自建）";
                    selectedTemplateId = saved.id;
                    editName = saved.name;
                    SetStatus("已另存为模板：[" + saved.id + "]「" + saved.name + "」。", false);
                }
            }
            if (Widgets.ButtonText(new Rect(316f, y, 130f, 28f), "删除所选模板"))
            {
                if (string.IsNullOrEmpty(selectedTemplateId)) SetStatus("未选择可删除的模板。", true);
                else
                {
                    string target = selectedTemplateId;
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("删除所选任务模板？", () =>
                    {
                    if (target != selectedTemplateId) return;
                    if (manager.DeleteTemplate(target, out string error))
                {
                    SetStatus("已删除模板 [" + selectedTemplateId + "]。", false);
                    NewTemplateEditor();
                    selectedTemplateId = "";
                }
                else SetStatus("删除失败：" + error, true);
                    }, true));
                }
            }
            y += 36f;
            Widgets.Label(new Rect(0f, y, w, 22f), "提示：预设只读；载入预设后编辑保存会得到自建副本（或点“另存为新模板”）。模板只需有名称与动作序列即可保存。");
        }

        private void NewTemplateEditor()
        {
            editingTemplateId = "";
            editingSourceLabel = "新建";
            editName = "新任务模板";
            editDescription = "";
            editDesignId = "";
            editFlightProgramId = "";
            editNotes = "";
            editRequiredCapabilities = CraftCapabilities.None;
            editActionIds.Clear();
            editTriggerIds.Clear();
            editExceptionActionIds.Clear();
        }

        private void LoadTemplateForEdit(MissionTemplate template, bool isPreset)
        {
            editingTemplateId = isPreset ? "" : template.id;
            editingSourceLabel = isPreset ? "（来自预设；保存将另存为自建副本）" : "（自建）";
            editName = string.IsNullOrWhiteSpace(template.name) ? "未命名任务模板" : template.name + (isPreset ? " 副本" : "");
            editDescription = template.description ?? "";
            editDesignId = template.designId ?? "";
            editFlightProgramId = template.flightProgramId ?? "";
            editNotes = template.notes ?? "";
            editRequiredCapabilities = template.requiredCapabilities;
            editActionIds.Clear();
            if (template.actionIds != null) editActionIds.AddRange(template.actionIds);
            editTriggerIds.Clear();
            if (template.triggerIds != null) editTriggerIds.AddRange(template.triggerIds);
            editExceptionActionIds.Clear();
            if (template.exceptionActionIds != null) editExceptionActionIds.AddRange(template.exceptionActionIds);
            SetStatus("已载入模板 [" + template.id + "]" + (isPreset ? "（预设：保存会另存为自建副本）" : "") + "。", false);
        }

        private MissionTemplate BuildEditorTemplate(string id, bool asCopy)
        {
            var template = new MissionTemplate
            {
                id = id ?? "",
                name = string.IsNullOrWhiteSpace(editName) ? "未命名任务模板" : editName.Trim(),
                description = editDescription ?? "",
                notes = editNotes ?? "",
                designId = (editDesignId ?? "").Trim(),
                flightProgramId = (editFlightProgramId ?? "").Trim(),
                requiredCapabilities = editRequiredCapabilities,
                isPreset = false,
                source = "player"
            };
            if (asCopy) template.name = template.name + " 副本";
            for (int i = 0; i < editActionIds.Count; i++) template.actionIds.Add(editActionIds[i]);
            for (int i = 0; i < editTriggerIds.Count; i++) template.triggerIds.Add(editTriggerIds[i]);
            for (int i = 0; i < editExceptionActionIds.Count; i++) template.exceptionActionIds.Add(editExceptionActionIds[i]);
            return template;
        }

        // ── 页签二：下达任务 ──────────────────────────────────────────────

        private void DrawCreateTab(Rect area, MissionManager manager)
        {
            List<MissionTemplate> all = manager.AllTemplates();
            float leftW = Mathf.Max(300f, area.width * 0.36f);
            float rightX = leftW + 10f;
            float rightW = Mathf.Max(280f, area.width - rightX);

            Widgets.Label(new Rect(0f, 0f, leftW, 22f), "1) 选择任务模板（预设或自建）：");
            var tplRect = new Rect(0f, 26f, leftW, Mathf.Max(110f, area.height * 0.46f - 26f));
            if (all.Count == 0)
            {
                Widgets.Label(new Rect(0f, 30f, leftW - 8f, 40f), "当前没有可用模板：请到“模板库”新建，或由子模组/调试菜单注册预设。");
            }
            else
            {
                float tplRowH = 44f;
                var tplContent = new Rect(0f, 0f, tplRect.width - 18f, all.Count * tplRowH + 6f);
                Widgets.BeginScrollView(tplRect, ref createTemplateScroll, tplContent);
                float ty = 0f;
                for (int i = 0; i < all.Count; i++)
                {
                    MissionTemplate t = all[i];
                    bool isPreset = MissionPresetRegistry.Find(t.id) != null;
                    string mark = createTemplateId == t.id ? "● " : "○ ";
                    if (Widgets.ButtonText(new Rect(0f, ty, tplContent.width, 24f), mark + t.name + " [" + t.id + "]" + (isPreset ? " [预设]" : " [自建 v" + t.revision + "]")))
                    {
                        createTemplateId = t.id;
                        singleCraftId = -1;
                        batchCraftIds.Clear();
                    }
                    Widgets.Label(new Rect(6f, ty + 24f, tplContent.width - 6f, 18f),
                        "动作 " + t.actionIds.Count + " · 能力 " + MissionTemplateRules.DescribeCapabilities(t.requiredCapabilities)
                        + (string.IsNullOrEmpty(t.designId) ? "" : " · 设计图 " + t.designId)
                        + (string.IsNullOrEmpty(t.flightProgramId) ? "" : " · 飞行程序 " + t.flightProgramId));
                    ty += tplRowH;
                }
                Widgets.EndScrollView();
            }

            float detailY = tplRect.y + tplRect.height + 8f;
            float detailH = Mathf.Max(120f, area.height - detailY);
            Widgets.DrawBoxSolid(new Rect(0f, detailY, leftW, detailH), PanelFill);
            MissionTemplate? chosen = manager.ResolveTemplate(createTemplateId);
            if (chosen == null)
            {
                Widgets.Label(new Rect(6f, detailY + 6f, leftW - 12f, 22f), "未选择模板。");
            }
            else
            {
                float dy = detailY + 6f;
                Widgets.Label(new Rect(6f, dy, leftW - 12f, 20f), "模板详情：" + chosen.name + " [" + chosen.id + "] v" + chosen.revision);
                dy += 20f;
                Widgets.Label(new Rect(6f, dy, leftW - 12f, 20f), "描述：" + (string.IsNullOrEmpty(chosen.description) ? "（无）" : chosen.description));
                dy += 20f;
                Widgets.Label(new Rect(6f, dy, leftW - 12f, 20f), "动作序列：" + MissionTemplateRules.DescribeActionSequence(chosen));
                dy += 20f;
                Widgets.Label(new Rect(6f, dy, leftW - 12f, 20f), "所需能力：" + MissionTemplateRules.DescribeCapabilities(chosen.requiredCapabilities));
                dy += 20f;
                string triggers = chosen.triggerIds.Count == 0 ? "（无额外触发条件）" : string.Join("、", chosen.triggerIds);
                Widgets.Label(new Rect(6f, dy, leftW - 12f, 20f), "触发条件：" + triggers);
                dy += 20f;
                string exceptions = chosen.exceptionActionIds.Count == 0 ? "（无）" : string.Join("、", chosen.exceptionActionIds) + "（框架不自动执行）";
                Widgets.Label(new Rect(6f, dy, leftW - 12f, 20f), "异常处理动作：" + exceptions);
                dy += 20f;
                Widgets.Label(new Rect(6f, dy, leftW - 12f, 20f), "关联设计图/飞行程序：" + (string.IsNullOrEmpty(chosen.designId) ? "-" : chosen.designId) + " / " + (string.IsNullOrEmpty(chosen.flightProgramId) ? "-" : chosen.flightProgramId));
                dy += 22f;
                Widgets.Label(new Rect(6f, dy, leftW - 12f, 20f), "实际任务只能在成品航天器制造完成后创建；未完工/已销毁/已并入会被明确拒绝。");
            }

            // 右列：航天器选择
            Widgets.Label(new Rect(rightX, 0f, rightW, 22f), "2) 选择执行航天器（成品/就绪才可绑定；未完工会在创建时被拒绝且不加入批量）：");
            CraftRegistry? registry = CraftRegistry.Instance;
            IReadOnlyList<CraftRecord> crafts = registry?.Crafts ?? Array.Empty<CraftRecord>();
            float craftTop = 26f;
            float craftH = Mathf.Max(130f, area.height * 0.54f - craftTop);
            var craftRect = new Rect(rightX, craftTop, rightW, craftH);
            Widgets.DrawBoxSolid(craftRect, PanelFill);
            if (crafts.Count == 0)
            {
                Widgets.Label(new Rect(rightX + 6f, craftTop + 6f, rightW - 12f, 24f), "船籍表为空：没有可选航天器。");
            }
            else
            {
                float cRowH = 50f;
                var craftContent = new Rect(0f, 0f, rightW - 18f, crafts.Count * cRowH + 6f);
                Widgets.BeginScrollView(new Rect(rightX + 4f, craftTop + 4f, rightW - 8f, craftH - 8f), ref createCraftScroll, craftContent);
                float cyy = 0f;
                for (int i = 0; i < crafts.Count; i++)
                {
                    CraftRecord craft = crafts[i];
                    if (craft == null) continue;
                    MissionCraftSnapshot snapshot = manager.CaptureCraft(craft.craftId);
                    MissionCheckResult bindCheck = MissionCraftRules.CheckBindable(snapshot);
                    string markSingle = singleCraftId == craft.craftId ? "● " : "○ ";
                    bool inBatch = batchCraftIds.Contains(craft.craftId);
                    Widgets.Label(new Rect(0f, cyy + 2f, craftContent.width - 170f, 20f),
                        markSingle + craft.name + " #" + craft.craftId + " " + craft.kind + " · " + craft.state + (inBatch ? " · [批量已选]" : ""));
                    Widgets.Label(new Rect(0f, cyy + 20f, craftContent.width - 170f, 20f),
                        bindCheck.available
                            ? "可绑定 · 能力：" + CraftCapabilityRules.Describe(snapshot.capabilities)
                            : "不可绑定：" + bindCheck.reason);
                    if (Widgets.ButtonText(new Rect(craftContent.width - 166f, cyy + 8f, 76f, 24f), "选为单体")) singleCraftId = craft.craftId;
                    if (Widgets.ButtonText(new Rect(craftContent.width - 86f, cyy + 8f, 80f, 24f), inBatch ? "取消批量" : "批量选中"))
                    {
                        if (inBatch) batchCraftIds.Remove(craft.craftId);
                        else batchCraftIds.Add(craft.craftId);
                    }
                    cyy += cRowH;
                }
                Widgets.EndScrollView();
            }

            float btnY = craftTop + craftH + 8f;
            if (Widgets.ButtonText(new Rect(rightX, btnY, 170f, 28f), "创建单体任务"))
            {
                createResultLines.Clear();
                if (string.IsNullOrEmpty(createTemplateId)) SetStatus("请先选择任务模板。", true);
                else if (singleCraftId < 0) SetStatus("请先在右侧点“选为单体”选择执行航天器。", true);
                else
                {
                    MissionCreateResult result = manager.CreateMission(createTemplateId, singleCraftId);
                    createResultLines.Add(result.message);
                    if (result.success && result.mission != null)
                    {
                        selectedMissionId = result.mission.missionId;
                        SetStatus("已创建单体任务：" + result.message, false);
                    }
                    else SetStatus("创建被拒绝：" + result.reason, true);
                }
            }
            if (Widgets.ButtonText(new Rect(rightX + 178f, btnY, 220f, 28f), "批量下达（已选 " + batchCraftIds.Count + " 艘）"))
            {
                createResultLines.Clear();
                if (string.IsNullOrEmpty(createTemplateId)) SetStatus("请先选择任务模板。", true);
                else if (batchCraftIds.Count == 0) SetStatus("请先点“批量选中”勾选要下达的航天器。", true);
                else
                {
                    MissionBatchResult batch = manager.CreateBatch(createTemplateId, batchCraftIds);
                    createResultLines.Add(batch.message);
                    for (int i = 0; i < batch.items.Count; i++)
                    {
                        MissionCreateResult item = batch.items[i];
                        if (item == null) continue;
                        createResultLines.Add(item.success && item.mission != null
                            ? "✔ #" + item.craftId + " → " + item.mission.missionId + "（" + item.message + "）"
                            : "✘ #" + item.craftId + " 拒绝：" + item.reason);
                    }
                    if (batch.success)
                    {
                        List<MissionCreateResult> created = batch.Created;
                        MissionRecord? firstCreated = created.Count > 0 ? created[0].mission : null;
                        if (firstCreated != null) selectedMissionId = firstCreated.missionId;
                        SetStatus("批量下达完成：" + batch.message, batch.RejectedCount > 0);
                    }
                    else SetStatus("批量下达未创建任何任务：" + batch.message, true);
                }
            }

            float resY = btnY + 36f;
            float resH = Mathf.Max(60f, area.height - resY);
            Widgets.Label(new Rect(rightX, resY, rightW, 20f), "下达结果（批量中未完工/失败项只影响自身，不拖累其它船）：");
            var resOuter = new Rect(rightX, resY + 22f, rightW, Mathf.Max(30f, resH - 24f));
            Widgets.DrawBoxSolid(resOuter, PanelFill);
            float resContentH = Mathf.Max(24f, createResultLines.Count * 20f + 8f);
            Widgets.BeginScrollView(resOuter.ContractedBy(4f), ref createResultScroll, new Rect(0f, 0f, resOuter.width - 18f, resContentH));
            for (int i = 0; i < createResultLines.Count; i++)
                Widgets.Label(new Rect(0f, i * 20f, resOuter.width - 24f, 20f), createResultLines[i]);
            Widgets.EndScrollView();
        }

        // ── 页签三：任务列表 ──────────────────────────────────────────────

        private void DrawMissionsTab(Rect area, MissionManager manager)
        {
            IReadOnlyList<MissionRecord> missions = manager.Missions;
            float leftW = Mathf.Max(330f, area.width * 0.37f);
            float rightX = leftW + 10f;
            float rightW = Mathf.Max(280f, area.width - rightX);

            Widgets.Label(new Rect(0f, 0f, leftW, 22f), "任务列表");
            float listH = Mathf.Max(160f, area.height - 70f); // 留出底部“推进全部/协同不可用”按钮行
            var listRect = new Rect(0f, 26f, leftW, listH);
            Widgets.DrawBoxSolid(listRect, PanelFill);
            if (missions.Count == 0)
            {
                Widgets.Label(new Rect(6f, 32f, leftW - 12f, 24f), "尚无任务：请到“下达任务”绑定成品航天器创建。");
            }
            else
            {
                float mRowH = 62f;
                var listContent = new Rect(0f, 0f, listRect.width - 18f, missions.Count * mRowH + 6f);
                Widgets.BeginScrollView(listRect.ContractedBy(4f), ref missionListScroll, listContent);
                float my = 0f;
                for (int i = 0; i < missions.Count; i++)
                {
                    MissionRecord m = missions[i];
                    if (m == null) continue;
                    string mark = selectedMissionId == m.missionId ? "● " : "○ ";
                    Widgets.Label(new Rect(0f, my + 2f, listContent.width - 60f, 20f),
                        mark + m.missionId + " [" + StatusLabel(m.status) + "] 「" + m.templateName + "」");
                    Widgets.Label(new Rect(0f, my + 21f, listContent.width - 60f, 18f),
                        "执行：" + m.craftName + " #" + m.craftId + " · 进度 " + m.ProgressDone + "/" + m.totalActions
                        + (m.retained ? " · 保留" : "") + (m.fromBatch ? " · 批 " + m.batchId : ""));
                    if (m.status == MissionStatus.Blocked && !string.IsNullOrEmpty(m.blockedReason))
                    {
                        Color old = GUI.color;
                        GUI.color = Warn;
                        Widgets.Label(new Rect(0f, my + 39f, listContent.width - 60f, 18f), "受阻：" + m.blockedReason);
                        GUI.color = old;
                    }
                    if (Widgets.ButtonText(new Rect(listContent.width - 56f, my + 6f, 52f, 24f), "选中"))
                        selectedMissionId = m.missionId;
                    if (Widgets.ButtonText(new Rect(listContent.width - 56f, my + 32f, 52f, 24f), "推进"))
                    {
                        selectedMissionId = m.missionId;
                        MissionAdvanceResult r = manager.Advance(m.missionId);
                        SetStatus("推进 " + m.missionId + "：" + r.message, r.failed || r.blocked);
                    }
                    my += mRowH;
                }
                Widgets.EndScrollView();
            }
            if (Widgets.ButtonText(new Rect(0f, area.height - 30f, 220f, 28f), "推进全部任务（未暂停/未结束）"))
            {
                int count = 0;
                foreach (var m in missions)
                    if (m != null && !m.IsTerminal && m.status != MissionStatus.Paused) count++;
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation($"推进全部 {count} 个可运行任务？", () =>
                {
                List<MissionAdvanceResult> results = manager.AdvanceAll();
                int completed = 0, failed = 0, blocked = 0, other = 0;
                for (int i = 0; i < results.Count; i++)
                {
                    if (results[i].completed) completed++;
                    else if (results[i].failed) failed++;
                    else if (results[i].blocked) blocked++;
                    else other++;
                }
                SetStatus("推进全部：共 " + results.Count + " 个可推进实例；完成 " + completed + "，失败 " + failed + "，受阻 " + blocked + "，其它 " + other + "。", failed > 0);
                }));
            }
            if (Widgets.ButtonText(new Rect(228f, area.height - 30f, 150f, 28f), "AI 调度：不可用"))
                SetStatus(MissionManager.DescribeCoordinationUnavailable(), true);

            // 右列：选中任务详情
            MissionRecord? mission = manager.Get(selectedMissionId);
            var detailRect = new Rect(rightX, 0f, rightW, area.height);
            Widgets.DrawBoxSolid(detailRect, PanelFill);
            if (mission == null)
            {
                Widgets.Label(new Rect(rightX + 8f, 8f, rightW - 16f, 24f), "未选中任务。");
                return;
            }

            float dw = rightW - 20f;
            float dx = rightX + 10f;
            float dy = 6f;
            MissionCraftSnapshot craftSnap = manager.CaptureCraft(mission.craftId);
            GUI.color = StatusColor(mission.status);
            Widgets.Label(new Rect(dx, dy, dw, 22f), "任务 " + mission.missionId + " · 状态：" + StatusLabel(mission.status) + " · 进度 " + mission.ProgressDone + "/" + mission.totalActions + "（" + (mission.ProgressFraction * 100f).ToString("0", CultureInfo.InvariantCulture) + "%）");
            GUI.color = Color.white;
            dy += 22f;
            Widgets.Label(new Rect(dx, dy, dw, 20f), "模板：「" + mission.templateName + "」[" + mission.templateId + " v" + mission.templateRevision + "]");
            dy += 20f;
            Widgets.Label(new Rect(dx, dy, dw, 20f), "执行航天器：「" + mission.craftName + "」#" + mission.craftId + (craftSnap.exists ? "（" + craftSnap.state + "）" : "（当前不存在）"));
            dy += 20f;
            Widgets.Label(new Rect(dx, dy, dw, 20f), "批次：" + (string.IsNullOrEmpty(mission.batchId) ? "-" : mission.batchId) + " · 来源：" + (mission.fromBatch ? "批量" : "单体") + " · 保留：" + (mission.retained ? "是" : "否") + " · 已推进 " + mission.advanceCount + " 次");
            dy += 20f;
            GUI.color = string.IsNullOrEmpty(mission.blockedReason) ? Color.white : Warn;
            Widgets.Label(new Rect(dx, dy, dw, 20f), "受阻原因：" + (string.IsNullOrEmpty(mission.blockedReason) ? "-" : mission.blockedReason) + "（累计受阻 " + mission.blockedCount + " 次）");
            GUI.color = Color.white;
            dy += 20f;
            GUI.color = mission.status == MissionStatus.Failed ? Bad : (mission.status == MissionStatus.Completed ? Good : Color.white);
            Widgets.Label(new Rect(dx, dy, dw, 20f), "结果：" + (string.IsNullOrEmpty(mission.resultCode) ? "-" : mission.resultCode) + " " + (string.IsNullOrEmpty(mission.resultMessage) ? "" : mission.resultMessage));
            GUI.color = Color.white;
            dy += 20f;
            Widgets.Label(new Rect(dx, dy, dw, 20f), "动作进度：" + DescribeMissionActions(mission));
            dy += 20f;
            if (!string.IsNullOrEmpty(mission.currentActionMessage))
            {
                Widgets.Label(new Rect(dx, dy, dw, 20f), "当前动作：" + mission.currentActionMessage + "（" + (mission.currentActionProgress * 100f).ToString("0", CultureInfo.InvariantCulture) + "%）");
                dy += 20f;
            }
            Widgets.Label(new Rect(dx, dy, dw, 20f), "资源：" + DescribeResources(mission));
            dy += 20f;
            Widgets.Label(new Rect(dx, dy, dw, 20f), "关联设计图/飞行程序：" + (string.IsNullOrEmpty(mission.designId) ? "-" : mission.designId) + " / " + (string.IsNullOrEmpty(mission.flightProgramId) ? "-" : mission.flightProgramId)
                + (mission.exceptionActionIds.Count > 0 ? " · 异常处理动作：" + string.Join("、", mission.exceptionActionIds) + "（不自动执行）" : ""));
            dy += 26f;

            // 控制按钮
            if (Widgets.ButtonText(new Rect(dx, dy, 78f, 26f), "暂停"))
            {
                MissionOperationResult r = manager.Pause(mission.missionId);
                SetStatus(r.message, !r.success);
            }
            if (Widgets.ButtonText(new Rect(dx + 82f, dy, 78f, 26f), "继续"))
            {
                MissionOperationResult r = manager.Resume(mission.missionId);
                SetStatus(r.message, !r.success);
            }
            if (Widgets.ButtonText(new Rect(dx + 164f, dy, 78f, 26f), "取消"))
            {
                MissionOperationResult r = manager.Cancel(mission.missionId);
                SetStatus(r.message, !r.success);
            }
            if (Widgets.ButtonText(new Rect(dx + 246f, dy, 96f, 26f), mission.retained ? "取消保留" : "保留任务"))
            {
                MissionOperationResult r = manager.SetRetained(mission.missionId, !mission.retained);
                SetStatus(r.message, !r.success);
            }
            if (Widgets.ButtonText(new Rect(dx + 346f, dy, 78f, 26f), "推进"))
            {
                MissionAdvanceResult r = manager.Advance(mission.missionId);
                SetStatus(r.message, r.failed || r.blocked);
            }
            if (Widgets.ButtonText(new Rect(dx + 428f, dy, 108f, 26f), "推进至完成"))
            {
                MissionAdvanceResult r = manager.Advance(mission.missionId, -1, 4096);
                SetStatus(r.message, r.failed || r.blocked);
            }
            dy += 34f;

            // 历史
            float remainH = Mathf.Max(120f, area.height - dy);
            float historyH = Mathf.Min(190f, remainH * 0.48f);
            Widgets.Label(new Rect(dx, dy, dw, 20f), "历史/追溯（共 " + mission.history.Count + " 条" + (mission.historyDropped > 0 ? "，已裁掉旧 " + mission.historyDropped + " 条" : "") + "）：");
            var histRect = new Rect(dx, dy + 22f, dw, Mathf.Max(40f, historyH - 24f));
            Widgets.DrawBoxSolid(histRect, new Color(1f, 1f, 1f, 0.03f));
            float histContentH = Mathf.Max(22f, mission.history.Count * 20f + 6f);
            Widgets.BeginScrollView(histRect.ContractedBy(3f), ref missionHistoryScroll, new Rect(0f, 0f, histRect.width - 20f, histContentH));
            for (int i = 0; i < mission.history.Count; i++)
            {
                MissionHistoryEntry entry = mission.history[i];
                if (entry == null) continue;
                Widgets.Label(new Rect(0f, i * 20f, histRect.width - 26f, 20f),
                    "[" + entry.tick + "] #" + entry.sequence + " " + HistoryKindLabel(entry.kind) + "：" + entry.message);
            }
            Widgets.EndScrollView();
            dy += historyH + 4f;

            // 替换执行对象
            float replaceH = Mathf.Max(60f, area.height - dy);
            Widgets.Label(new Rect(dx, dy, dw, 20f), "替换执行对象（只能换成其它真实存在且成品/就绪的航天器；进度/资源/历史保留）：");
            var replaceRect = new Rect(dx, dy + 22f, dw, Mathf.Max(34f, replaceH - 24f));
            Widgets.DrawBoxSolid(replaceRect, new Color(1f, 1f, 1f, 0.03f));
            CraftRegistry? registry = CraftRegistry.Instance;
            IReadOnlyList<CraftRecord> crafts = registry?.Crafts ?? Array.Empty<CraftRecord>();
            var replaceRows = new List<CraftRecord>();
            for (int i = 0; i < crafts.Count; i++)
            {
                CraftRecord c = crafts[i];
                if (c == null || c.craftId == mission.craftId) continue;
                if (MissionCraftRules.IsReadyState(c.state)) replaceRows.Add(c);
            }
            if (replaceRows.Count == 0)
            {
                Widgets.Label(new Rect(replaceRect.x + 6f, replaceRect.y + 6f, replaceRect.width - 12f, 22f), "没有其它成品航天器可替换。");
            }
            else
            {
                float rRowH = 26f;
                var replaceContent = new Rect(0f, 0f, replaceRect.width - 18f, replaceRows.Count * rRowH + 4f);
                Widgets.BeginScrollView(replaceRect.ContractedBy(3f), ref replaceCraftScroll, replaceContent);
                for (int i = 0; i < replaceRows.Count; i++)
                {
                    CraftRecord c = replaceRows[i];
                    MissionCraftSnapshot snap = manager.CaptureCraft(c.craftId);
                    Widgets.Label(new Rect(0f, i * rRowH + 2f, replaceContent.width - 70f, 22f),
                        c.name + " #" + c.craftId + " · " + c.state + " · 能力：" + CraftCapabilityRules.Describe(snap.capabilities));
                    if (Widgets.ButtonText(new Rect(replaceContent.width - 64f, i * rRowH, 60f, 23f), "替换"))
                    {
                        MissionOperationResult r = manager.ReplaceExecutor(mission.missionId, c.craftId);
                        SetStatus(r.message, !r.success);
                    }
                }
                Widgets.EndScrollView();
            }
        }

        private static string DescribeMissionActions(MissionRecord mission)
        {
            if (mission.actionIds == null || mission.actionIds.Count == 0) return "（无动作）";
            var parts = new List<string>();
            for (int i = 0; i < mission.actionIds.Count; i++)
            {
                string id = mission.actionIds[i];
                IMissionAction? action = MissionActionRegistry.Find(id);
                string label = action == null ? "(未注册)" + id : action.Label;
                string prefix = i < mission.completedActionCount ? "✔" : (i == mission.currentActionIndex ? "▶" : "·");
                parts.Add(prefix + label);
            }
            return string.Join("  ", parts);
        }

        private static string DescribeResources(MissionRecord mission)
        {
            if (mission.resources == null || mission.resources.Count == 0) return "无";
            var parts = new List<string>();
            for (int i = 0; i < mission.resources.Count; i++)
            {
                MissionResource r = mission.resources[i];
                if (r == null) continue;
                parts.Add(r.key + "=" + r.amount.ToString("0.##", CultureInfo.InvariantCulture) + (string.IsNullOrEmpty(r.unit) ? "" : r.unit)
                    + "（耗 " + r.consumed.ToString("0.##", CultureInfo.InvariantCulture) + " / 产 " + r.produced.ToString("0.##", CultureInfo.InvariantCulture) + "）");
            }
            return parts.Count == 0 ? "无" : string.Join("；", parts);
        }

        private static string StatusLabel(MissionStatus status) => status switch
        {
            MissionStatus.Pending => "待推进",
            MissionStatus.Running => "推进中",
            MissionStatus.Blocked => "受阻",
            MissionStatus.Paused => "已暂停",
            MissionStatus.Completed => "已完成",
            MissionStatus.Failed => "已失败",
            MissionStatus.Cancelled => "已取消",
            _ => status.ToString()
        };

        private static Color StatusColor(MissionStatus status) => status switch
        {
            MissionStatus.Completed => Good,
            MissionStatus.Failed => Bad,
            MissionStatus.Blocked => Warn,
            MissionStatus.Paused => Info,
            MissionStatus.Running => Info,
            _ => Color.white
        };

        private static string HistoryKindLabel(MissionHistoryKind kind) => kind switch
        {
            MissionHistoryKind.Created => "创建",
            MissionHistoryKind.Started => "开始",
            MissionHistoryKind.ActionCompleted => "动作完成",
            MissionHistoryKind.ActionFailed => "动作失败",
            MissionHistoryKind.ActionBlocked => "动作受阻",
            MissionHistoryKind.ActionInProgress => "动作进行中",
            MissionHistoryKind.Unblocked => "解除阻塞",
            MissionHistoryKind.Paused => "暂停",
            MissionHistoryKind.Resumed => "继续",
            MissionHistoryKind.Retained => "保留",
            MissionHistoryKind.Unretained => "取消保留",
            MissionHistoryKind.Cancelled => "取消",
            MissionHistoryKind.ExecutorReplaced => "替换执行对象",
            MissionHistoryKind.Completed => "完成",
            MissionHistoryKind.Failed => "失败",
            MissionHistoryKind.ExceptionDeclared => "异常处理动作",
            MissionHistoryKind.BatchCreated => "批量创建",
            _ => kind.ToString()
        };
    }
}
