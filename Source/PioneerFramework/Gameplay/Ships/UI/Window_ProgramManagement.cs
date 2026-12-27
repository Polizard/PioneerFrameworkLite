using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 统一管理窗口（阶段二 §4；职责展示/操作入口，只定职责不定复杂布局）。
    /// · 展示 ProgramManagementService 的统一快照：章节/条目/指标/异常/历史；
    /// · 右侧显示选中条目的详情、能力、指令（调用同一 CraftControlService/CraftPresenceService 判权与操作）与航天器追溯；
    /// · 只读为主：可执行的动作全部来自快照内指令（不可用会显示具体原因，不伪报成功）。
    /// 真实游戏内的布局/滚动/鼠标交互尚未人工验收（见交付报告未验证项）。
    /// </summary>
    public sealed class Window_ProgramManagement : Window
    {
        private ProgramManagementService? service;
        private ProgramManagementSnapshot snapshot = new();
        private string status = "";
        private string selectedSectionId = ProgramManagementSections.Craft;
        private string selectedItemId = "";
        private Vector2 leftScroll;
        private Vector2 rightScroll;
        private bool showAnomaliesAndHistory = true;

        public override Vector2 InitialSize => new(Mathf.Min(1100f, UI.screenWidth - 32f), Mathf.Min(780f, UI.screenHeight - 32f));

        public Window_ProgramManagement()
        {
            doCloseX = true;
            closeOnCancel = true;
            absorbInputAroundWindow = true;
            preventCameraMotion = true;
            draggable = true;
            Refresh();
        }

        private void Refresh()
        {
            try
            {
                service = ProgramManagementService.Instance ?? ProgramManagementService.Require();
                snapshot = service.BuildSnapshot();
            }
            catch (Exception e)
            {
                snapshot = new ProgramManagementSnapshot();
                status = "构建管理快照失败，已隔离：" + e.Message;
            }
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (snapshot == null) Refresh();
            float y = 0f;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, y, inRect.width - 260f, 30f), "先驱框架 · 航天计划统一管理");
            Text.Font = GameFont.Small;
            y += 32f;

            if (Widgets.ButtonText(new Rect(inRect.width - 250f, 2f, 80f, 26f), "刷新"))
            {
                Refresh();
                status = snapshot.Describe();
            }
            if (Widgets.ButtonText(new Rect(inRect.width - 166f, 2f, 110f, 26f), showAnomaliesAndHistory ? "收起异常/历史" : "显示异常/历史"))
                showAnomaliesAndHistory = !showAnomaliesAndHistory;
            if (Widgets.ButtonText(new Rect(inRect.width - 82f, 2f, 80f, 26f), "关闭")) Close();

            // 概览指标（一行摘要 + 关键指标）
            var overview = new StringBuilder();
            overview.Append($"章节 {snapshot.sections.Count}｜航天器 {snapshot.crafts.Count}｜异常 {snapshot.Anomalies.Count}｜历史 {snapshot.History.Count}");
            int shown = 0;
            for (int i = 0; i < snapshot.metrics.Count && shown < 6; i++)
            {
                ProgramMetric m = snapshot.metrics[i];
                if (m == null) continue;
                overview.Append("｜" + m.Describe());
                shown++;
            }
            Widgets.Label(new Rect(0f, y, inRect.width, 22f), overview.ToString());
            y += 24f;

            // 全局指令（存在策略/应用等；与条目指令共用同一执行入口）
            float globalX = 0f;
            for (int i = 0; i < snapshot.commands.Count; i++)
            {
                ProgramManagementCommand command = snapshot.commands[i];
                if (command == null || !string.IsNullOrEmpty(command.targetId)) continue;
                if (globalX + 170f > inRect.width) break;
                if (Widgets.ButtonText(new Rect(globalX, y, 166f, 26f), command.label))
                {
                    if (command.available) RunCommand(command);
                    else status = $"指令 `{command.id}` 不可用：{command.reason}";
                }
                globalX += 170f;
            }
            y += 30f;

            // 左侧：章节与条目列表
            float leftW = inRect.width * 0.38f;
            float listH = Mathf.Max(220f, inRect.height - y - 80f);
            var leftOuter = new Rect(0f, y, leftW, listH);
            var entries = new List<ProgramManagementItem>();
            for (int s = 0; s < snapshot.sections.Count; s++)
            {
                ProgramManagementSection section = snapshot.sections[s];
                if (section == null) continue;
                if (!showAnomaliesAndHistory && (section.id == ProgramManagementSections.Anomalies || section.id == ProgramManagementSections.History)) continue;
                if (section.items != null) entries.AddRange(section.items);
            }
            float rowH = 30f;
            float headerH = 0f;
            for (int s = 0; s < snapshot.sections.Count; s++) headerH += 24f;
            var leftContent = new Rect(0f, 0f, leftOuter.width - 18f, Mathf.Max(1f, headerH + entries.Count * rowH + 8f));
            Widgets.BeginScrollView(leftOuter, ref leftScroll, leftContent);
            float ly = 0f;
            var listed = new HashSet<string>(StringComparer.Ordinal);
            for (int s = 0; s < snapshot.sections.Count; s++)
            {
                ProgramManagementSection section = snapshot.sections[s];
                if (section == null) continue;
                if (!showAnomaliesAndHistory && (section.id == ProgramManagementSections.Anomalies || section.id == ProgramManagementSections.History)) continue;
                int count = section.items?.Count ?? 0;
                Widgets.Label(new Rect(0f, ly, leftContent.width, 22f), $"— {section.title}（{count}）{section.id} —");
                ly += 24f;
                if (section.items == null) continue;
                for (int i = 0; i < section.items.Count; i++)
                {
                    ProgramManagementItem item = section.items[i];
                    if (item == null || !listed.Add(item.id)) continue;
                    string marker = item.id == selectedItemId ? "▶ " : (item.blocked ? "! " : (item.problem ? "* " : "  "));
                    string label = marker + item.label + (string.IsNullOrEmpty(item.status) ? "" : " [" + item.status + "]");
                    if (Widgets.ButtonText(new Rect(0f, ly, leftContent.width, 26f), label))
                    {
                        selectedItemId = item.id;
                        selectedSectionId = item.sectionId;
                    }
                    ly += rowH;
                }
            }
            Widgets.EndScrollView();

            // 右侧：详情 + 追溯 + 指令
            float rx = leftW + 12f;
            float rw = inRect.width - rx;
            var rightOuter = new Rect(rx, y, rw, listH);
            var lines = new List<string>();
            var commands = new List<ProgramManagementCommand>();
            ProgramManagementItem? selected = snapshot.FindItem(selectedItemId);
            if (selected != null)
            {
                lines.Add($"【{selected.sectionId}】{selected.label}（{selected.id}）");
                lines.Add("种类/状态：" + selected.kind + " / " + selected.status + " · 来源：" + selected.source);
                if (!string.IsNullOrEmpty(selected.summary)) lines.Add("摘要：" + selected.summary);
                if (selected.blocked) lines.Add("受阻：" + selected.blockedReason);
                if (selected.craftId >= 0) lines.Add($"关联航天器：#{selected.craftId} · 地图 {selected.mapId} · 设施 {(selected.facilityId >= 0 ? selected.facilityId.ToString() : "-")}");
                if (selected.fields != null)
                    foreach (KeyValuePair<string, string> pair in selected.fields)
                        lines.Add($"  · {pair.Key} = {pair.Value}");
                if (selected.metrics != null)
                    for (int i = 0; i < selected.metrics.Count; i++)
                        if (selected.metrics[i] != null) lines.Add("  指标 " + selected.metrics[i].Describe());
                if (selected.tags != null && selected.tags.Count > 0)
                    lines.Add("标记：" + string.Join("、", selected.tags));
                if (selected.commands != null) commands.AddRange(selected.commands);

                if (selected.kind == "craft" && selected.craftId >= 0)
                {
                    ProgramManagementTrace trace = snapshot.Trace(selected.craftId);
                    lines.Add("");
                    lines.Add(trace.Describe());
                    if (trace.craft != null)
                    {
                        lines.Add($"  能力：{trace.craft.capabilityDescription}");
                        lines.Add($"  联系：{CraftControlRules.DescribeContact(trace.craft.contact)} · 存在：{CraftPresenceRules.DescribeState(trace.craft.presenceState)} · 管理：{(trace.craft.managed ? "是" : "否")} · 可追踪：{(trace.craft.trackable ? "是" : "否")}");
                    }
                    for (int i = 0; i < trace.blockedReasons.Count; i++) lines.Add("  受阻原因：" + trace.blockedReasons[i]);
                    for (int i = 0; i < trace.relatedItems.Count; i++)
                    {
                        ProgramManagementItem related = trace.relatedItems[i];
                        lines.Add($"  关联条目：{related.sectionId}/{related.kind} · {related.label}（{related.id}）{(related.blocked ? " [受阻：" + related.blockedReason + "]" : "")}");
                    }
                    for (int i = 0; i < trace.anomalies.Count; i++)
                        if (trace.anomalies[i] != null) lines.Add($"  异常 #{trace.anomalies[i].sequence}：{trace.anomalies[i].message}");
                    for (int i = 0; i < trace.history.Count && i < 12; i++)
                        if (trace.history[i] != null) lines.Add($"  历史 #{trace.history[i].sequence}：{trace.history[i].message}");
                }
            }
            else
            {
                lines.Add("未选中条目：点左侧列表查看详情、能力、追溯与指令。");
                lines.Add("");
                lines.Add("提示：选择航天器条目可查看控制/联系判权、存在状态与关联任务/设施追溯。");
            }
            if (snapshot.content.Count > 0)
            {
                lines.Add("");
                lines.Add($"贡献内容（{snapshot.content.Count}）：");
                for (int i = 0; i < snapshot.content.Count && i < 6; i++)
                {
                    ProgramManagementContent c = snapshot.content[i];
                    if (c == null) continue;
                    lines.Add($"  · [{c.source}] {c.title}：{c.body}");
                }
            }
            if (snapshot.notes.Count > 0)
            {
                lines.Add("");
                lines.Add("说明：");
                for (int i = 0; i < snapshot.notes.Count && i < 8; i++) lines.Add("  · " + snapshot.notes[i]);
            }
            float rightContentH = Mathf.Max(120f, 24f + commands.Count * 30f + lines.Count * 20f + 20f);
            Widgets.BeginScrollView(rightOuter, ref rightScroll, new Rect(0f, 0f, rightOuter.width - 18f, rightContentH));
            float ry = 0f;
            for (int i = 0; i < commands.Count; i++)
            {
                ProgramManagementCommand command = commands[i];
                if (command == null) continue;
                if (Widgets.ButtonText(new Rect(0f, ry, 210f, 26f), command.label + (command.available ? "" : "（不可用）")))
                {
                    if (command.available) RunCommand(command);
                    else status = $"指令 `{command.id}` 不可用：{command.reason}";
                }
                Widgets.Label(new Rect(216f, ry + 2f, rightOuter.width - 234f, 24f), command.available ? command.description : "不可用：" + command.reason);
                ry += 30f;
            }
            for (int i = 0; i < lines.Count; i++)
            {
                Widgets.Label(new Rect(0f, ry, rightOuter.width - 20f, 20f), lines[i]);
                ry += 20f;
            }
            Widgets.EndScrollView();

            // 底部状态
            float bottomY = y + listH + 6f;
            Widgets.Label(new Rect(0f, bottomY, inRect.width, Mathf.Max(24f, inRect.height - bottomY)),
                (string.IsNullOrEmpty(status) ? snapshot.Describe() + "（指令不可用会给出具体原因；清理仅针对明确 eligible 且策略许可的对象）" : status));
        }

        private void RunCommand(ProgramManagementCommand command)
        {
            ProgramManagementService? svc = service ?? ProgramManagementService.Instance;
            if (svc == null)
            {
                status = "ProgramManagementService 不可用。";
                return;
            }
            try
            {
                ProgramManagementCommandResult result = svc.ExecuteCommand(command.id, command.targetId, command.craftId);
                status = (result.success ? "成功：" : "失败（" + result.code + "）：") + result.message;
            }
            catch (Exception e)
            {
                status = "执行指令异常，已隔离：" + e.Message;
            }
            Refresh();
        }
    }

    /// <summary>统一管理窗口的公开入口（调试夹具/子模组统一从这里打开）。</summary>
    public static class ProgramManagementWindowLauncher
    {
        public static Window_ProgramManagement Open() => new();

        public static Window_ProgramManagement Show()
        {
            Window_ProgramManagement window = Open();
            if (Find.WindowStack != null) Find.WindowStack.Add(window);
            return window;
        }
    }
}
