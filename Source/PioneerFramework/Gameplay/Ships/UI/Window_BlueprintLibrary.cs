using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 蓝图库窗口入口（总控面板 / 调试菜单 / 子模组统一从这里打开）：
    /// <c>BlueprintLibraryWindowLauncher.Open()</c> 创建窗口并加入 Find.WindowStack（无活动存档时返回 null，不抛）。
    /// </summary>
    public static class BlueprintLibraryWindowLauncher
    {
        public static Window_BlueprintLibrary? Open()
        {
            if (Current.Game == null) return null;
            var window = new Window_BlueprintLibrary();
            Find.WindowStack?.Add(window);
            return window;
        }

        public static Window_BlueprintLibrary? Show() => Open();
    }

    /// <summary>
    /// 玩家蓝图库面板（S03）：列出已存蓝图，查看依赖/占位/施工计划（真实 Def/材料/解锁/设施规则），
    /// 支持导出/导入文件、刷新依赖、自动替换缺件、恢复依赖、移除/恢复条目、预览与逐步放置内部蓝图。
    /// 只调用 BlueprintService 公开入口；失败以可读消息显示，不抛异常。
    /// </summary>
    public class Window_BlueprintLibrary : Window
    {
        private const float RowH = 22f;
        private const float BtnH = 26f;

        private string selectedId = "";
        private string selectedEntryId = "";
        private string pathBuffer = "";
        private string originXText = "";
        private string originZText = "";
        private string yawText = "0";
        private string message = "";
        private bool messageIsError;
        private int placeIndex;
        private string planForId = "";
        private BlueprintBuildPlan? currentPlan;
        private string planSummary = "";
        private Vector2 listScroll;
        private Vector2 entryScroll;

        public Window_BlueprintLibrary()
        {
            forcePause = false;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            draggable = true;
            absorbInputAroundWindow = false;
        }

        public override Vector2 InitialSize => new(Mathf.Min(1080f, UI.screenWidth - 24f), Mathf.Min(760f, UI.screenHeight - 24f));

        private void SetMessage(string text, bool error)
        {
            message = text ?? "";
            messageIsError = error;
        }

        private static string StatusLabel(BlueprintEntryStatus status)
        {
            switch (status)
            {
                case BlueprintEntryStatus.Ready: return "可开工";
                case BlueprintEntryStatus.BlockedMissing: return "缺件";
                case BlueprintEntryStatus.BlockedByDependency: return "依赖阻塞";
                case BlueprintEntryStatus.Substituted: return "替代件";
                case BlueprintEntryStatus.Removed: return "已移除";
                default: return status.ToString();
            }
        }

        private void RefreshSelected()
        {
            currentPlan = null;
            planSummary = "";
            if (string.IsNullOrEmpty(selectedId))
            {
                planForId = "";
                return;
            }
            BlueprintPlanResult result = BlueprintService.GetBuildPlan(selectedId, Find.CurrentMap, true);
            currentPlan = result.plan;
            planSummary = result.message;
            planForId = selectedId;
            placeIndex = 0;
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
            if (Current.Game == null)
            {
                Widgets.Label(new Rect(0f, 0f, inRect.width, RowH), "蓝图库需要活动存档。");
                return;
            }
            CraftBlueprintLibrary? library = CraftBlueprintLibrary.Instance;
            if (library == null) library = CraftBlueprintLibrary.Require();
            if (string.IsNullOrEmpty(pathBuffer))
            {
                try { pathBuffer = Path.Combine(GenFilePaths.SaveDataFolderPath, "PFLBlueprints", "blueprint.json"); }
                catch { pathBuffer = "PFLBlueprint.json"; }
            }
            Map? map = Find.CurrentMap;
            if (string.IsNullOrEmpty(originXText) && map != null) originXText = map.Center.x.ToString();
            if (string.IsNullOrEmpty(originZText) && map != null) originZText = map.Center.z.ToString();

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width - 100f, 30f), "蓝图库 · 设计图 / 缺依赖 / 逐步放置");
            Text.Font = GameFont.Small;
            if (Widgets.ButtonText(new Rect(inRect.width - 84f, 2f, 80f, BtnH), "关闭"))
            {
                Close();
                return;
            }

            float top = 36f;
            var left = new Rect(0f, top, 286f, inRect.height - top - 30f);
            var right = new Rect(left.xMax + 10f, top, inRect.width - left.width - 10f, inRect.height - top - 30f);
            Widgets.DrawBoxSolid(left, new Color(0.12f, 0.13f, 0.16f, 0.65f));
            Widgets.DrawBoxSolid(right, new Color(0.12f, 0.13f, 0.16f, 0.65f));

            DrawLibraryPanel(left, library);
            DrawDetailsPanel(right, library, map);

            Text.Font = GameFont.Small;
            if (!string.IsNullOrEmpty(message))
            {
                Color previousColor = GUI.color;
                GUI.color = messageIsError ? new Color(1f, 0.7f, 0.6f) : new Color(0.85f, 0.95f, 0.85f);
                Widgets.Label(new Rect(4f, inRect.height - 24f, inRect.width - 8f, 22f), message);
                GUI.color = previousColor;
            }
        }

        private void DrawLibraryPanel(Rect panel, CraftBlueprintLibrary library)
        {
            float x = panel.x + 8f;
            float w = panel.width - 16f;
            float y = panel.y + 6f;
            IReadOnlyList<BlueprintDocument> docs = library.All;
            Widgets.Label(new Rect(x, y, w, RowH), "已存蓝图（" + docs.Count + " 份）");
            y += RowH + 2f;

            float bottomArea = 176f;
            var listRect = new Rect(x, y, w, Math.Max(80f, panel.yMax - y - bottomArea));
            float contentW = listRect.width - 18f;
            float contentH = Math.Max(listRect.height, docs.Count * (RowH + 2f) + 2f);
            Widgets.BeginScrollView(listRect, ref listScroll, new Rect(0f, 0f, contentW, contentH));
            for (int i = 0; i < docs.Count; i++)
            {
                BlueprintDocument doc = docs[i];
                if (doc == null) continue;
                var row = new Rect(0f, i * (RowH + 2f), contentW, RowH);
                if (doc.blueprintId == selectedId) Widgets.DrawBoxSolid(row, new Color(0.25f, 0.42f, 0.65f, 0.45f));
                Widgets.Label(new Rect(4f, row.y, row.width - 8f, RowH), doc.name + "  [" + doc.entries.Count + " 项]");
                if (Widgets.ButtonInvisible(row))
                {
                    selectedId = doc.blueprintId;
                    selectedEntryId = "";
                    RefreshSelected();
                    SetMessage("已选择蓝图：" + doc.name, false);
                }
            }
            Widgets.EndScrollView();
            y = listRect.yMax + 6f;

            // 文件路径 + 导出/导入/删除
            Widgets.Label(new Rect(x, y, w, RowH), "文件路径（跨存档/社区分享）");
            y += RowH;
            pathBuffer = Widgets.TextField(new Rect(x, y, w, 24f), pathBuffer);
            y += 28f;
            float half = (w - 6f) * 0.5f;
            if (Widgets.ButtonText(new Rect(x, y, half, BtnH), "导出选中"))
            {
                if (string.IsNullOrEmpty(selectedId)) SetMessage("先选择一个蓝图。", true);
                else
                {
                    BlueprintOperationResult r = BlueprintService.ExportToFile(selectedId, pathBuffer);
                    SetMessage(r.message, !r.success);
                    if (r.success) Log.Message("[PFL 蓝图] " + r.message);
                }
            }
            if (Widgets.ButtonText(new Rect(x + half + 6f, y, half, BtnH), "导入文件"))
            {
                BlueprintImportResult r = BlueprintService.ImportFromFile(pathBuffer, true);
                SetMessage(r.message, !r.success);
                if (r.success && r.document != null)
                {
                    selectedId = r.document.blueprintId;
                    selectedEntryId = "";
                    RefreshSelected();
                    Log.Message("[PFL 蓝图] " + r.message);
                }
            }
            y += BtnH + 4f;
            if (Widgets.ButtonText(new Rect(x, y, w, BtnH), "删除选中蓝图（仅本存档库）"))
            {
                if (string.IsNullOrEmpty(selectedId)) SetMessage("先选择一个蓝图。", true);
                else
                {
                    string deletedName = library.Get(selectedId)?.name ?? selectedId;
                    string target = selectedId;
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation($"删除本存档中的蓝图「{deletedName}」？", () =>
                    {
                    if (target != selectedId) return;
                    BlueprintOperationResult r = BlueprintService.DeleteBlueprint(target);
                    SetMessage(r.message, !r.success);
                    if (r.success)
                    {
                        selectedId = docs.Count > 1 ? docs.FirstOrDefault(d => d != null && d.blueprintId != selectedId)?.blueprintId ?? "" : "";
                        selectedEntryId = "";
                        RefreshSelected();
                        SetMessage("已删除蓝图：" + deletedName, false);
                    }
                    }, true));
                }
            }
        }

        private void DrawDetailsPanel(Rect panel, CraftBlueprintLibrary library, Map? map)
        {
            float x = panel.x + 8f;
            float w = panel.width - 16f;
            float y = panel.y + 6f;
            if (string.IsNullOrEmpty(selectedId))
            {
                Widgets.Label(new Rect(x, y, w, RowH * 2f), "选择左侧蓝图，或导入一个蓝图文件（JSON，UTF-8）。");
                return;
            }
            BlueprintDocument? doc = library.Get(selectedId);
            if (doc == null)
            {
                Widgets.Label(new Rect(x, y, w, RowH), "蓝图不存在（可能已被删除）。");
                return;
            }
            if (planForId != selectedId) RefreshSelected();

            Widgets.Label(new Rect(x, y, w, RowH), "名称：" + doc.name + "    标识：" + doc.blueprintId + "    尺寸：" + doc.width + "×" + doc.height + "    条目：" + doc.entries.Count);
            y += RowH + 1f;
            Widgets.Label(new Rect(x, y, w, RowH), "来源：" + (string.IsNullOrEmpty(doc.sourceName) ? "（导入/手工）" : doc.sourceName) + (string.IsNullOrEmpty(doc.sourceDesignId) ? "" : " / " + doc.sourceDesignId + " rev " + doc.sourceRevision));
            y += RowH + 1f;
            string depSummary = "依赖：" + doc.dependencies.Count + " 项；" + planSummary;
            Widgets.Label(new Rect(x, y, w, RowH), depSummary);
            y += RowH + 3f;
            if (currentPlan != null && currentPlan.predictionIncomplete)
            {
                Widgets.Label(new Rect(x, y, w, RowH), "预测不完整（缺少输入）：" + string.Join("、", currentPlan.missingInputs));
                y += RowH + 1f;
            }

            // 操作按钮（两行）
            float bw = (w - 4f * 4f) / 5f;
            if (Widgets.ButtonText(new Rect(x, y, bw, BtnH), "刷新依赖/计划"))
            {
                BlueprintDependencyResult r = BlueprintService.RefreshDependencies(selectedId);
                RefreshSelected();
                SetMessage(r.message, !r.success);
            }
            if (Widgets.ButtonText(new Rect(x + (bw + 4f), y, bw, BtnH), "自动替换缺件"))
            {
                string target = selectedId;
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation($"替换「{library.Get(target)?.name}」中的缺失部件？", () =>
                {
                    if (target != selectedId) return;
                    BlueprintBatchEditResult r = BlueprintService.ReplaceMissing(target);
                    RefreshSelected();
                    SetMessage(r.message, !r.success);
                }));
            }
            if (Widgets.ButtonText(new Rect(x + 2f * (bw + 4f), y, bw, BtnH), "恢复依赖"))
            {
                BlueprintRestoreResult r = BlueprintService.RestoreDependencies(selectedId);
                RefreshSelected();
                SetMessage(r.message + " 恢复 " + r.restored.Count + " 项；保留替换/修改 " + r.skipped.Count + " 项；仍缺 " + r.stillMissing.Count + " 项。", !r.success);
            }
            if (Widgets.ButtonText(new Rect(x + 3f * (bw + 4f), y, bw, BtnH), "移除选中条目"))
            {
                if (string.IsNullOrEmpty(selectedEntryId)) SetMessage("先在下方条目列表选中一个条目。", true);
                else
                {
                    BlueprintEditResult r = BlueprintService.RemoveEntry(selectedId, selectedEntryId);
                    RefreshSelected();
                    SetMessage(r.message, !r.success);
                }
            }
            if (Widgets.ButtonText(new Rect(x + 4f * (bw + 4f), y, bw, BtnH), "恢复原始定义"))
            {
                if (string.IsNullOrEmpty(selectedEntryId)) SetMessage("先在下方条目列表选中一个条目。", true);
                else
                {
                    BlueprintEditResult r = BlueprintService.RevertEntry(selectedId, selectedEntryId);
                    RefreshSelected();
                    SetMessage(r.message, !r.success);
                }
            }
            y += BtnH + 6f;

            // 放置设置 + 按钮
            Widgets.Label(new Rect(x, y + 4f, 92f, RowH), "放置原点 X");
            originXText = Widgets.TextField(new Rect(x + 92f, y, 46f, 24f), originXText);
            Widgets.Label(new Rect(x + 144f, y + 4f, 18f, RowH), "Z");
            originZText = Widgets.TextField(new Rect(x + 164f, y, 46f, 24f), originZText);
            Widgets.Label(new Rect(x + 216f, y + 4f, 60f, RowH), "朝向 (0-3)");
            yawText = Widgets.TextField(new Rect(x + 276f, y, 36f, 24f), yawText);
            float px = x + 324f;
            float pbw = 108f;
            if (Widgets.ButtonText(new Rect(px, y, pbw, BtnH), "预览放置"))
            {
                RunPlacement(map, preview: true, nextOnly: false);
            }
            if (Widgets.ButtonText(new Rect(px + pbw + 4f, y, pbw, BtnH), "放置下一项"))
            {
                RunPlacement(map, preview: false, nextOnly: true);
            }
            if (Widgets.ButtonText(new Rect(px + 2f * (pbw + 4f), y, pbw, BtnH), "全部放置"))
            {
                RunPlacement(map, preview: false, nextOnly: false);
            }
            Widgets.Label(new Rect(px + 3f * (pbw + 4f), y + 4f, 260f, RowH), "下一步索引：" + placeIndex + "（只放地形/建筑，屋顶与 Part 见说明）");
            y += BtnH + 6f;

            // 条目列表（计划步骤）
            float colStatus = 72f, colKind = 46f, colDef = 150f, colName = 120f;
            Widgets.Label(new Rect(x, y, w, RowH), "条目（点击选中）：状态 / 类型 / 当前定义 / 名称 / 原因");
            y += RowH + 1f;
            var listRect = new Rect(x, y, w, Math.Max(60f, panel.yMax - y - 4f));
            if (currentPlan == null)
            {
                Widgets.Label(listRect, "没有施工计划（蓝图可能已损坏）。");
                return;
            }
            List<BlueprintBuildStep> steps = currentPlan.steps;
            float contentW = listRect.width - 18f;
            float contentH = Math.Max(listRect.height, steps.Count * (RowH + 1f) + 2f);
            Widgets.BeginScrollView(listRect, ref entryScroll, new Rect(0f, 0f, contentW, contentH));
            for (int i = 0; i < steps.Count; i++)
            {
                BlueprintBuildStep s = steps[i];
                if (s == null) continue;
                var row = new Rect(0f, i * (RowH + 1f), contentW, RowH);
                if (s.entryId == selectedEntryId) Widgets.DrawBoxSolid(row, new Color(0.25f, 0.42f, 0.65f, 0.45f));
                float cx = 2f;
                Color previousRowColor = GUI.color;
                GUI.color = s.canStart ? new Color(0.8f, 0.95f, 0.8f) : (s.status == BlueprintEntryStatus.Substituted ? new Color(0.95f, 0.9f, 0.65f) : new Color(1f, 0.75f, 0.7f));
                Widgets.Label(new Rect(cx, row.y, colStatus, RowH), StatusLabel(s.status));
                GUI.color = previousRowColor;
                cx += colStatus;
                Widgets.Label(new Rect(cx, row.y, colKind, RowH), BlueprintDependencyRules.KindLabel(s.kind));
                cx += colKind;
                Widgets.Label(new Rect(cx, row.y, colDef, RowH), s.currentDefName);
                cx += colDef;
                Widgets.Label(new Rect(cx, row.y, colName, RowH), s.displayName);
                cx += colName;
                string reason = s.canStart
                    ? (string.IsNullOrEmpty(s.inputBlockReason) ? "" : "输入阻塞：" + s.inputBlockReason)
                    : (!string.IsNullOrEmpty(s.inputBlockReason) ? s.inputBlockReason : s.reason);
                Widgets.Label(new Rect(cx, row.y, Math.Max(40f, contentW - cx - 4f), RowH), reason);
                if (Widgets.ButtonInvisible(row))
                {
                    selectedEntryId = s.entryId;
                    SetMessage("选中条目：" + s.entryId + "（" + BlueprintDependencyRules.KindLabel(s.kind) + " / " + s.currentDefName + "）", false);
                }
            }
            Widgets.EndScrollView();
        }

        private void RunPlacement(Map? map, bool preview, bool nextOnly)
        {
            if (map == null) { SetMessage("当前没有打开的地图，无法放置。", true); return; }
            if (string.IsNullOrEmpty(selectedId)) { SetMessage("先选择一个蓝图。", true); return; }
            if (!int.TryParse(originXText, out int ox) || !int.TryParse(originZText, out int oz)) { SetMessage("放置原点 X/Z 必须为整数。", true); return; }
            if (!int.TryParse(yawText, out int yaw)) yaw = 0;
            yaw = ((yaw % 4) + 4) % 4;
            var origin = new IntVec3(ox, 0, oz);
            BlueprintPlacementReport report;
            if (preview)
            {
                report = BlueprintService.PreviewPlacement(selectedId, map, origin, yaw);
                placeIndex = 0;
            }
            else if (nextOnly)
            {
                report = BlueprintService.PlaceNext(selectedId, map, origin, yaw, placeIndex);
                placeIndex = report.nextIndex;
            }
            else
            {
                report = BlueprintService.PlaceAll(selectedId, map, origin, yaw);
                placeIndex = report.nextIndex;
            }
            SetMessage(report.message, !report.success);
            Log.Message("[PFL 蓝图] " + report.message);
            for (int i = 0; i < report.steps.Count; i++)
            {
                BlueprintPlacementStepResult s = report.steps[i];
                if (s.failed || s.placed || s.wouldPlace) Log.Message("[PFL 蓝图] " + s.entryId + " " + s.defName + " placed=" + s.placed + " wouldPlace=" + s.wouldPlace + " failed=" + s.failed + " reason=" + s.reason);
            }
            RefreshSelected();
        }
    }
}
