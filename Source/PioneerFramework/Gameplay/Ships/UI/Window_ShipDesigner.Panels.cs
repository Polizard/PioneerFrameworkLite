using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;
using NVector3 = System.Numerics.Vector3;

namespace PioneerFramework.Ships
{
    public partial class Window_ShipDesigner
    {
        // ── 左栏：选件目录 / 已装零件 / 船体尺寸 ──

        private void DrawLeftPanel(Rect rect)
        {
            const float hullHeight = 120f;
            var hullRect = new Rect(rect.x, rect.yMax - hullHeight, rect.width, hullHeight);
            float partsHeight = Mathf.Clamp(rect.height * 0.27f, 104f, 190f);
            var partsRect = new Rect(rect.x, hullRect.y - PanelGap, rect.width, partsHeight);
            var catalogRect = new Rect(rect.x, rect.y, rect.width, Mathf.Max(80f, partsRect.y - PanelGap - rect.y));
            DrawCatalogPanel(catalogRect);
            DrawPartsPanel(partsRect);
            DrawHullPanel(hullRect);
        }

        private void DrawCatalogPanel(Rect rect)
        {
            DrawPanel(rect);
            Rect inner = rect.ContractedBy(8f);
            if (inner.height < 40f || inner.width < 60f) return;
            var header = new Rect(inner.x, inner.y, inner.width, 22f);
            DrawText(header, "选件目录", GameFont.Small, Color.white);
            if (controller.PendingDefName.Length > 0 && Button(new Rect(header.xMax - 68f, header.y, 68f, 22f), "取消选件"))
                controller.ClearSelection();
            float y = inner.y + 26f;
            catalogFilter = Widgets.TextField(new Rect(inner.x, y, inner.width, 24f), catalogFilter ?? "");
            y += 28f;
            var listRect = new Rect(inner.x, y, inner.width, inner.yMax - y);
            if (listRect.height < 22f) return;
            IReadOnlyList<ShipDesignerCatalogEntry> entries = controller.Catalog;
            if (!HasCatalogMatch(entries))
            {
                DrawText(new Rect(listRect.x, listRect.y + 4f, listRect.width, 20f), "没有匹配的零件。", GameFont.Tiny, Dim);
                return;
            }
            const float rowHeight = 26f;
            float contentWidth = listRect.width - 16f;
            int matchCount = 0;
            for (int i = 0; i < entries.Count; i++) if (MatchesCatalogFilter(entries[i])) matchCount++;
            Widgets.BeginScrollView(listRect, ref catalogScroll, new Rect(0f, 0f, contentWidth, Mathf.Max(1f, matchCount * rowHeight)));
            float rowY = 0f;
            for (int i = 0; i < entries.Count; i++)
            {
                ShipDesignerCatalogEntry entry = entries[i];
                if (!MatchesCatalogFilter(entry)) continue;
                var row = new Rect(0f, rowY, contentWidth, rowHeight - 2f);
                rowY += rowHeight;
                bool armed = controller.PendingDefName == entry.defName;
                if (armed) Widgets.DrawBoxSolid(row, RowSelected);
                else if (Mouse.IsOver(row)) Widgets.DrawBoxSolid(row, RowHover);
                Widgets.DrawBoxSolid(new Rect(row.x + 1f, row.y + 5f, 3f, row.height - 10f), CategoryColor(entry.category));
                string tags = entry.TagText;
                float tagWidth = 0f;
                if (tags.Length > 0)
                {
                    GameFont oldFont = Text.Font;
                    Text.Font = GameFont.Tiny;
                    tagWidth = Text.CalcSize(tags).x + 6f;
                    Text.Font = oldFont;
                    DrawText(new Rect(row.xMax - tagWidth, row.y, tagWidth, row.height), tags, GameFont.Tiny,
                        armed ? Gold : Dim, TextAnchor.MiddleRight, false);
                }
                float labelWidth = Mathf.Max(24f, row.width - 10f - tagWidth);
                DrawText(new Rect(row.x + 8f, row.y, labelWidth, row.height), entry.label, GameFont.Tiny,
                    armed ? Gold : Color.white, TextAnchor.MiddleLeft, false);
                string tip = entry.label + " (" + entry.defName + ")\n类别：" +
                    (entry.category.Length == 0 ? "未分类" : entry.category) + " · 质量 " + entry.massKg.ToString("0.#") +
                    " kg · 尺寸 " + entry.bounds.X.ToString("0.##") + "×" + entry.bounds.Y.ToString("0.##") + "×" + entry.bounds.Z.ToString("0.##") + " m";
                if (tags.Length > 0) tip += "\n约束：" + tags;
                if (!string.IsNullOrEmpty(entry.description)) tip += "\n" + entry.description;
                TooltipHandler.TipRegion(row, tip);
                if (Widgets.ButtonInvisible(row))
                {
                    if (armed) controller.ClearSelection();
                    else controller.SelectCatalogPart(entry.defName);
                }
            }
            Widgets.EndScrollView();
        }

        private bool HasCatalogMatch(IReadOnlyList<ShipDesignerCatalogEntry> entries)
        {
            for (int i = 0; i < entries.Count; i++) if (MatchesCatalogFilter(entries[i])) return true;
            return false;
        }

        private bool MatchesCatalogFilter(ShipDesignerCatalogEntry entry)
        {
            string filter = (catalogFilter ?? "").Trim();
            if (filter.Length == 0) return true;
            return entry.label.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                entry.defName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                entry.category.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static Color CategoryColor(string category) => category switch
        {
            "radiator" => new Color(0.42f, 0.66f, 0.78f, 1f),
            "reactor" => new Color(0.82f, 0.52f, 0.38f, 1f),
            "structure" => new Color(0.64f, 0.58f, 0.48f, 1f),
            "docking" => new Color(0.72f, 0.56f, 0.76f, 1f),
            "thruster" => new Color(0.78f, 0.6f, 0.44f, 1f),
            "tank" => new Color(0.56f, 0.68f, 0.76f, 1f),
            _ => new Color(0.5f, 0.62f, 0.58f, 1f)
        };

        private void DrawPartsPanel(Rect rect)
        {
            DrawPanel(rect);
            Rect inner = rect.ContractedBy(8f);
            if (inner.height < 36f || inner.width < 60f) return;
            var parts = new List<PartPlacement>();
            foreach (PartPlacement part in controller.Design.ActiveParts) parts.Add(part);
            DrawText(new Rect(inner.x, inner.y, inner.width, 20f), "已装零件 (" + parts.Count + ")", GameFont.Small, Color.white);
            var listRect = new Rect(inner.x, inner.y + 24f, inner.width, inner.yMax - inner.y - 24f);
            if (listRect.height < 20f) return;
            if (parts.Count == 0)
            {
                DrawText(new Rect(listRect.x, listRect.y + 4f, listRect.width, 20f), "尚未安装零件。", GameFont.Tiny, Dim);
                return;
            }
            const float rowHeight = 24f;
            float contentWidth = listRect.width - 16f;
            Widgets.BeginScrollView(listRect, ref partsScroll, new Rect(0f, 0f, contentWidth, parts.Count * rowHeight + 2f));
            float rowY = 0f;
            for (int i = 0; i < parts.Count; i++)
            {
                PartPlacement part = parts[i];
                var row = new Rect(0f, rowY, contentWidth, rowHeight - 2f);
                rowY += rowHeight;
                bool selected = controller.SelectedPartId == part.instanceId;
                if (selected) Widgets.DrawBoxSolid(row, RowSelected);
                else if (Mouse.IsOver(row)) Widgets.DrawBoxSolid(row, RowHover);
                bool hasIssue = false;
                bool allDeployed = true;
                foreach (CraftValidationIssue issue in controller.Validation.issues)
                {
                    if (issue == null || (issue.partId != part.instanceId && issue.otherPartId != part.instanceId)) continue;
                    hasIssue = true;
                    if (!ShipDesignerController.IsDeployedIssue(issue)) allDeployed = false;
                }
                string badge = hasIssue ? (allDeployed ? "展开" : "问题") : "OK";
                Color badgeColor = hasIssue ? (allDeployed ? Warn : Danger) : Good;
                DrawText(new Rect(row.x + 4f, row.y, Mathf.Max(24f, row.width - 44f), row.height),
                    controller.LabelForPart(part.instanceId), GameFont.Tiny, selected ? Gold : Color.white, TextAnchor.MiddleLeft, false);
                DrawText(new Rect(row.xMax - 40f, row.y, 40f, row.height), badge, GameFont.Tiny, badgeColor, TextAnchor.MiddleRight, false);
                string parent = part.IsRoot ? "根件" : (part.parentPartId == controller.HullInstanceId ? "船体" : controller.LabelForPart(part.parentPartId)) + " / " + part.parentInterfaceId;
                TooltipHandler.TipRegion(row, controller.LabelForPart(part.instanceId) + "\n" + part.defName + "\n挂接：" + parent +
                    "\n左键选中查看详情 / 微调 / 折叠 / 删除。");
                if (Widgets.ButtonInvisible(row)) controller.SelectPart(part.instanceId);
            }
            Widgets.EndScrollView();
        }

        private void DrawHullPanel(Rect rect)
        {
            DrawPanel(rect);
            Rect inner = rect.ContractedBy(8f);
            if (inner.height < 60f || inner.width < 80f) return;
            DrawText(new Rect(inner.x, inner.y, inner.width, 20f), "船体尺寸 (m)", GameFont.Small, Color.white);
            NVector3 bounds = controller.Design.hull.bounds;
            float y = inner.y + 25f;
            DrawHullAxisRow(new Rect(inner.x, y, inner.width, 24f), "长 X", 0, bounds.X);
            y += 26f;
            DrawHullAxisRow(new Rect(inner.x, y, inner.width, 24f), "高 Y", 1, bounds.Y);
            y += 26f;
            DrawHullAxisRow(new Rect(inner.x, y, inner.width, 24f), "宽 Z", 2, bounds.Z);
            TooltipHandler.TipRegion(new Rect(inner.x, inner.y + 22f, inner.width, 78f),
                "改尺寸不会移动已装件（核心保存相对变换，禁止静默换位）；\n动态表面接口会随新尺寸移动，需要时请自行重新定位。");
        }

        private void DrawHullAxisRow(Rect row, string label, int axis, float value)
        {
            DrawText(new Rect(row.x, row.y, 34f, row.height), label, GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
            if (Button(new Rect(row.x + 36f, row.y, 24f, row.height), "-", value > 1f)) controller.NudgeHullBounds(axis, -1f);
            DrawText(new Rect(row.x + 62f, row.y, 52f, row.height), value.ToString("0.#"), GameFont.Tiny, Color.white, TextAnchor.MiddleCenter, false);
            if (Button(new Rect(row.x + 116f, row.y, 24f, row.height), "+")) controller.NudgeHullBounds(axis, 1f);
        }

        // ── 右栏：上下文（待放置/选中件/空态） + 全设计校验 ──

        private void DrawRightPanel(Rect rect)
        {
            float validationHeight = Mathf.Clamp(rect.height * 0.30f, 128f, 230f);
            var contextRect = new Rect(rect.x, rect.y, rect.width, Mathf.Max(80f, rect.height - validationHeight - PanelGap));
            var validationRect = new Rect(rect.x, rect.yMax - validationHeight, rect.width, validationHeight);
            DrawPanel(contextRect);
            DrawContextPanel(contextRect);
            DrawValidationPanel(validationRect);
        }

        private void DrawContextPanel(Rect rect)
        {
            Rect inner = rect.ContractedBy(8f);
            if (inner.height < 24f || inner.width < 60f) return;
            float contentWidth = inner.width - 16f;
            float contentHeight;
            if (controller.PendingDefName.Length > 0) contentHeight = PendingContentHeight(contentWidth);
            else if (controller.SelectedPart != null) contentHeight = SelectedContentHeight(contentWidth);
            else contentHeight = 340f;
            Widgets.BeginScrollView(inner, ref rightScroll, new Rect(0f, 0f, contentWidth, Mathf.Max(contentHeight, inner.height - 2f)));
            float y = 2f;
            if (controller.PendingDefName.Length > 0) y = DrawPendingContent(contentWidth, y);
            else if (controller.SelectedPart != null) y = DrawSelectedContent(contentWidth, y);
            else y = DrawNoneContent(contentWidth, y);
            Widgets.EndScrollView();
        }

        private float PendingContentHeight(float width)
        {
            float height = 640f + controller.InterfaceOptions.Count * 40f;
            if (controller.PreviewReport != null && controller.PreviewReport.issues.Count > 0)
                height += MeasureIssueList(controller.PreviewReport.issues, width);
            return height + 80f;
        }

        private float SelectedContentHeight(float width)
        {
            float height = 840f;
            if (controller.SelectedReport.issues.Count > 0) height += MeasureIssueList(controller.SelectedReport.issues, width);
            return height + 80f;
        }

        private float DrawPendingContent(float w, float y)
        {
            ShipDesignerCatalogEntry? entry = null;
            IReadOnlyList<ShipDesignerCatalogEntry> entries = controller.Catalog;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].defName != controller.PendingDefName) continue;
                entry = entries[i];
                break;
            }
            string label = entry?.label ?? controller.DisplayName(controller.PendingDefName);
            DrawText(new Rect(0f, y, Mathf.Max(60f, w - 74f), 24f), "待放置：" + label, GameFont.Small, Gold);
            if (Button(new Rect(w - 70f, y, 70f, 22f), "取消选件"))
            {
                controller.ClearSelection();
                return y + 30f;
            }
            y += 30f;

            string tags = entry?.TagText ?? "";
            string summary = "尺寸 " + (entry?.bounds.X ?? 0f).ToString("0.##") + " × " + (entry?.bounds.Y ?? 0f).ToString("0.##") + " × " +
                (entry?.bounds.Z ?? 0f).ToString("0.##") + " m · 质量 " + (entry?.massKg ?? 0f).ToString("0.#") + " kg" +
                (tags.Length > 0 ? " · " + tags : "");
            DrawText(new Rect(0f, y, w, 18f), summary, GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
            y += 20f;

            bool hasTarget = controller.HasPreviewTarget;
            if (hasTarget)
            {
                string ownerLabel = "?";
                IReadOnlyList<ShipDesignerInterfaceOption> options = controller.InterfaceOptions;
                for (int i = 0; i < options.Count; i++)
                {
                    if (options[i].ownerPartId != controller.TargetOwnerId || options[i].interfaceId != controller.TargetInterfaceId) continue;
                    ownerLabel = options[i].ownerLabel;
                    break;
                }
                string kind = ShipDesignerController.MountKindLabel(controller.PreviewInterface?.kind ?? CraftMountKind.Surface);
                DrawText(new Rect(0f, y, w, 18f), "目标接口：" + ownerLabel + " / " + controller.TargetInterfaceId + " · " + kind,
                    GameFont.Tiny, Info, TextAnchor.MiddleLeft, false);
                y += 20f;
            }
            else
            {
                DrawText(new Rect(0f, y, w, 34f), "尚未选择目标接口：在 3D 视图中点选接口标记，或在下方“可用接口”列表选择。", GameFont.Tiny, Dim);
                y += 38f;
            }

            PartPlacementReport? report = hasTarget ? controller.PreviewReport : null;
            if (report != null)
            {
                string statusText;
                Color statusColor;
                if (report.CanInstall && report.HasDeployedBlocker) { statusText = "可放置（收拢）；展开净空受阻"; statusColor = Warn; }
                else if (report.CanInstall && report.FullyValid) { statusText = "可放置：安装 / 收拢 / 展开均合法"; statusColor = Good; }
                else if (report.CanInstall) { statusText = "可放置"; statusColor = Good; }
                else { statusText = "不可放置：见下方原因"; statusColor = Danger; }
                DrawText(new Rect(0f, y, w, 18f), statusText, GameFont.Tiny, statusColor, TextAnchor.MiddleLeft, false);
                y += 20f;
                if (report.issues.Count > 0)
                {
                    y = DrawIssueList(new Rect(0f, y, w, 1f), ref y, report.issues, w, false);
                    y += 2f;
                }
            }

            if (hasTarget)
            {
                y = Section(0f, y, w, "放置前微调（只影响预览）");
                CraftPartInterfaceDef? iface = controller.PreviewInterface;
                y = DrawRollControls(0f, y, w, iface, controller.PreviewRollDegrees, controller.SetPreviewRoll);
                y += 2f;
                DrawText(new Rect(0f, y, w, 18f), "微调平移（上限 " + controller.PreviewFineOffsetLimit.ToString("0.##") + " m，按向量长度）",
                    GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
                y += 20f;
                NVector3 offset = controller.PreviewFineOffset;
                y = DrawNudgeRow(0f, y, w, "X", offset.X, 0.05f, " m", d => controller.NudgePreviewFineOffset(new NVector3(d, 0f, 0f)));
                y = DrawNudgeRow(0f, y, w, "Y", offset.Y, 0.05f, " m", d => controller.NudgePreviewFineOffset(new NVector3(0f, d, 0f)));
                y = DrawNudgeRow(0f, y, w, "Z", offset.Z, 0.05f, " m", d => controller.NudgePreviewFineOffset(new NVector3(0f, 0f, d)));
                y = DrawNudgeRow(0f, y, w, "旋转", controller.PreviewFineRotationDegrees, 5f, "°", d => controller.NudgePreviewFineRotation(d));
                DrawText(new Rect(0f, y, w, 18f), "微调旋转上限 ±" + controller.PreviewFineRotationLimit.ToString("0.#") + "°；越界会被核心拒绝并保持原值。",
                    GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
                y += 20f;
                if (Button(new Rect(0f, y, 128f, 26f), "重置预览微调")) controller.ResetPreviewTuning();
                y += 32f;

                bool canPlace = controller.PreviewCanInstall;
                string placeLabel = !canPlace ? "无法放置（见原因）" : controller.PreviewHasDeployedBlocker ? "放置（收拢；展开受阻）" : "放置";
                var placeRect = new Rect(0f, y, w, 32f);
                if (Button(placeRect, placeLabel, canPlace)) controller.AddPendingPart();
                TooltipHandler.TipRegion(placeRect, canPlace
                    ? "把预览件加入设计；也可在 3D 视图中双击目标接口放置。放置后自动选中新件，可继续滚转 / 微调 / 折叠。"
                    : "当前预览不可放置：缺安装座 / 接口不兼容 / 接口已占用 / 碰撞 / 超范围，详见上方原因。");
                y += 38f;
            }
            else
            {
                y += 4f;
            }

            y = Section(0f, y, w, "可用接口 (" + controller.InterfaceOptions.Count + ")");
            IReadOnlyList<ShipDesignerInterfaceOption> all = controller.InterfaceOptions;
            for (int i = 0; i < all.Count; i++)
            {
                ShipDesignerInterfaceOption option = all[i];
                var row = new Rect(0f, y, w, 32f);
                bool isTarget = hasTarget && option.ownerPartId == controller.TargetOwnerId && option.interfaceId == controller.TargetInterfaceId;
                DrawInterfaceRow(row, option, isTarget);
                if (Widgets.ButtonInvisible(row)) controller.SelectInterface(option.ownerPartId, option.interfaceId);
                y += 34f;
            }
            return y + 8f;
        }

        private void DrawInterfaceRow(Rect row, ShipDesignerInterfaceOption option, bool isTarget)
        {
            Color stateColor = OptionStateColor(option);
            if (isTarget) Widgets.DrawBoxSolid(row, RowSelected);
            else if (Mouse.IsOver(row)) Widgets.DrawBoxSolid(row, RowHover);
            Widgets.DrawBoxSolid(new Rect(row.x, row.y + 4f, 3f, row.height - 8f), stateColor);
            DrawText(new Rect(row.x + 8f, row.y + 1f, Mathf.Max(20f, row.width - 10f), 16f), option.ownerLabel + " / " + option.interfaceId,
                GameFont.Tiny, isTarget ? Gold : Color.white, TextAnchor.MiddleLeft, false);
            DrawText(new Rect(row.x + 8f, row.y + 16f, Mathf.Max(20f, row.width - 10f), 15f), option.KindLabel + " · " + option.StateLabel,
                GameFont.Tiny, stateColor, TextAnchor.MiddleLeft, false);
            string tip = option.ownerLabel + " / " + option.interfaceId + "\n类型：" + option.KindLabel + " · " + option.StateLabel;
            if (!string.IsNullOrEmpty(option.reason)) tip += "\n原因：" + option.reason;
            else if (!string.IsNullOrEmpty(option.probeIssue)) tip += "\n提示：" + option.probeIssue;
            TooltipHandler.TipRegion(row, tip);
        }

        private static Color OptionStateColor(ShipDesignerInterfaceOption option)
        {
            if (option.occupied) return Dim;
            if (!option.compatible) return Danger;
            if (option.probeDeployedBlocked) return Warn;
            if (!option.probeValid) return new Color(0.95f, 0.62f, 0.4f, 1f);
            return Good;
        }

        private float DrawSelectedContent(float w, float y)
        {
            PartPlacement? part = controller.SelectedPart;
            if (part == null) return y;
            PartPlacementReport report = controller.SelectedReport;
            DrawText(new Rect(0f, y, Mathf.Max(60f, w - 74f), 24f), "选中零件", GameFont.Small, Color.white);
            if (Button(new Rect(w - 70f, y, 70f, 22f), "取消选择"))
            {
                controller.ClearSelection();
                return y + 30f;
            }
            y += 30f;
            DrawText(new Rect(0f, y, w, 22f), controller.LabelForPart(part.instanceId), GameFont.Small, Gold, TextAnchor.MiddleLeft, false);
            y += 24f;
            DrawText(new Rect(0f, y, w, 17f), "定义：" + part.defName, GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
            y += 18f;
            DrawText(new Rect(0f, y, w, 17f), "实例：" + part.instanceId, GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
            y += 18f;
            string parent = part.IsRoot ? "根件（无父接口）"
                : (part.parentPartId == controller.HullInstanceId ? "船体" : controller.LabelForPart(part.parentPartId)) + " / " + part.parentInterfaceId;
            DrawText(new Rect(0f, y, w, 17f), "挂接：" + parent, GameFont.Tiny, Color.white, TextAnchor.MiddleLeft, false);
            y += 18f;
            DrawText(new Rect(0f, y, w, 17f), "折叠：" + (part.foldState == CraftFoldState.Folded ? "收拢" : "展开") + " · 滚转 " +
                part.rollDegrees.ToString("0.#") + "° · 微调旋转 " + part.fineRotationDegrees.ToString("0.#") + "°",
                GameFont.Tiny, Color.white, TextAnchor.MiddleLeft, false);
            y += 18f;
            NVector3 fo = part.fineOffset;
            DrawText(new Rect(0f, y, w, 17f), "微调平移：(" + fo.X.ToString("0.###") + ", " + fo.Y.ToString("0.###") + ", " + fo.Z.ToString("0.###") + ") m",
                GameFont.Tiny, Color.white, TextAnchor.MiddleLeft, false);
            y += 18f;
            if (ShipGeometry.TryResolveWorldRaw(controller.Design, part, controller.Lookup, out PartWorldTransform world))
            {
                DrawText(new Rect(0f, y, w, 17f), "船体局部位置：(" + world.position.X.ToString("0.##") + ", " + world.position.Y.ToString("0.##") + ", " +
                    world.position.Z.ToString("0.##") + ") m", GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
                y += 18f;
            }
            CraftPartInterfaceDef? iface = controller.SelectedParentInterface;
            if (iface != null)
            {
                DrawText(new Rect(0f, y, w, 17f), "接口 " + iface.id + " · " + ShipDesignerController.MountKindLabel(iface.kind) + " · 上限 " +
                    controller.SelectedFineOffsetLimit.ToString("0.##") + " m / ±" + controller.SelectedFineRotationLimit.ToString("0.#") + "°",
                    GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
                y += 18f;
            }
            y += 4f;

            y = Section(0f, y, w, "滚转");
            y = DrawRollControls(0f, y, w, iface, part.rollDegrees, controller.SetSelectedRoll);
            y += 2f;
            y = Section(0f, y, w, "微调平移（父件局部轴向；越界会被拒绝）");
            const float offsetStep = 0.05f;
            y = DrawNudgeRow(0f, y, w, "X", part.fineOffset.X, offsetStep, " m", d => controller.NudgeSelectedFineOffset(new NVector3(d, 0f, 0f)));
            y = DrawNudgeRow(0f, y, w, "Y", part.fineOffset.Y, offsetStep, " m", d => controller.NudgeSelectedFineOffset(new NVector3(0f, d, 0f)));
            y = DrawNudgeRow(0f, y, w, "Z", part.fineOffset.Z, offsetStep, " m", d => controller.NudgeSelectedFineOffset(new NVector3(0f, 0f, d)));
            y = DrawNudgeRow(0f, y, w, "旋转", part.fineRotationDegrees, 5f, "°", d => controller.NudgeSelectedFineRotation(d));
            y += 4f;

            if (controller.Lookup(part.defName, out CraftPartShape shape) && shape.folds)
            {
                bool folded = part.foldState == CraftFoldState.Folded;
                if (Button(new Rect(0f, y, w, 28f), folded ? "展开（当前：收拢）" : "收拢（当前：展开）")) controller.ToggleSelectedFold();
                y += 32f;
                if (folded && report.HasDeployedBlocker)
                {
                    DrawText(new Rect(0f, y, w, 30f), "收拢可安装；展开净空受阻（原因见下方问题列表）。", GameFont.Tiny, Warn);
                    y += 34f;
                }
            }
            else
            {
                DrawText(new Rect(0f, y, w, 18f), "该零件不可折叠。", GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
                y += 22f;
            }

            var deleteRect = new Rect(0f, y, w, 28f);
            if (Button(deleteRect, "删除零件（含子件）")) controller.DeleteSelected();
            TooltipHandler.TipRegion(deleteRect, "级联删除该零件及其全部子件；可用撤销恢复（Delete）");
            y += 34f;

            y = Section(0f, y, w, "该零件的问题");
            if (report.issues.Count == 0)
            {
                DrawText(new Rect(0f, y, w, 18f), "无问题。", GameFont.Tiny, Good, TextAnchor.MiddleLeft, false);
                y += 22f;
            }
            else
            {
                y = DrawIssueList(new Rect(0f, y, w, 1f), ref y, report.issues, w, true);
            }
            return y + 8f;
        }

        private float DrawNoneContent(float w, float y)
        {
            y = Section(0f, y, w, "开始装配");
            DrawText(new Rect(0f, y, w, 40f), "1）左侧选件目录点选零件；2）在 3D 视图或“可用接口”列表中点选目标接口；3）确认预览后点“放置”。", GameFont.Tiny, Dim);
            y += 44f;
            DrawText(new Rect(0f, y, w, 40f), "普通件可吸附到动态表面；requiresSocket 重件必须装到安装座的 Socket 接口；折叠件默认收拢安装，展开净空单独校验。", GameFont.Tiny, Dim);
            y += 44f;
            DrawText(new Rect(0f, y, w, 40f), "点选已装零件（3D 中或左侧列表）可查看问题、滚转 / 微调、折叠 / 展开或级联删除。", GameFont.Tiny, Dim);
            y += 44f;
            y = Section(0f, y, w, "当前设计");
            int count = ActivePartCount();
            DrawText(new Rect(0f, y, w, 18f), "已装 " + count + " 件 · 总质量 " + ActiveMassKg().ToString("0") + " kg · 甲板格 " +
                (controller.Design.hullCells?.Count ?? 0), GameFont.Tiny, Color.white, TextAnchor.MiddleLeft, false);
            y += 20f;
            int blocking = 0, deployedOnly = 0;
            foreach (CraftValidationIssue issue in controller.Validation.issues)
            {
                if (issue == null) continue;
                if (ShipDesignerController.IsDeployedIssue(issue)) deployedOnly++;
                else blocking++;
            }
            DrawText(new Rect(0f, y, w, 18f), blocking == 0 && deployedOnly == 0 ? "全设计校验通过。" : "校验问题：安装/挂接 " + blocking + " · 展开 " + deployedOnly,
                GameFont.Tiny, blocking == 0 && deployedOnly == 0 ? Good : blocking > 0 ? Danger : Warn, TextAnchor.MiddleLeft, false);
            y += 26f;
            DrawText(new Rect(0f, y, w, 44f), "船体尺寸改动不会移动已装件；动态表面接口随船体尺寸移动，需要时请自行重新定位（禁止静默换位）。", GameFont.Tiny, Dim);
            y += 48f;
            return y + 8f;
        }

        private void DrawValidationPanel(Rect rect)
        {
            DrawPanel(rect);
            Rect inner = rect.ContractedBy(8f);
            if (inner.height < 24f || inner.width < 60f) return;
            IReadOnlyList<CraftValidationIssue> issues = controller.Validation.issues;
            int blocking = 0, deployed = 0;
            for (int i = 0; i < issues.Count; i++)
            {
                CraftValidationIssue issue = issues[i];
                if (issue == null) continue;
                if (ShipDesignerController.IsDeployedIssue(issue)) deployed++;
                else blocking++;
            }
            string title = issues.Count == 0 ? "全设计校验：通过" : "全设计校验：安装/挂接 " + blocking + " · 展开 " + deployed;
            DrawText(new Rect(inner.x, inner.y, inner.width, 20f), title, GameFont.Small,
                issues.Count == 0 ? Good : blocking > 0 ? Danger : Warn);
            var listRect = new Rect(inner.x, inner.y + 24f, inner.width, inner.yMax - inner.y - 24f);
            if (listRect.height < 20f) return;
            if (issues.Count == 0)
            {
                DrawText(new Rect(listRect.x, listRect.y, listRect.width, 20f), "没有校验问题。保存草稿不要求校验通过；是否可施工由船坞 / 订单另行判定。", GameFont.Tiny, Dim);
                return;
            }
            float width = listRect.width - 16f;
            float contentHeight = Mathf.Max(listRect.height, MeasureIssueList(issues, width) + 8f);
            Widgets.BeginScrollView(listRect, ref validationScroll, new Rect(0f, 0f, width, contentHeight));
            float y = 2f;
            DrawIssueList(new Rect(0f, 0f, width, 1f), ref y, issues, width, true);
            Widgets.EndScrollView();
        }

        // ── 控件：滚转 / 微调 / 问题列表 ──

        private float DrawRollControls(float x, float y, float width, CraftPartInterfaceDef? iface, float currentDegrees,
            Func<float, bool> setDegrees)
        {
            if (iface == null)
            {
                DrawText(new Rect(x, y, width, 20f), "没有挂接接口（根件），不能滚转或微调。", GameFont.Tiny, Dim);
                return y + 24f;
            }
            DrawText(new Rect(x, y, width, 18f), "滚转（当前 " + ShipGeometry.NormalizeDegrees(currentDegrees).ToString("0.#") + "°）",
                GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
            y += 20f;
            if (!iface.allowRotation)
            {
                DrawText(new Rect(x, y, width, 20f), "此接口不允许滚转（仅 0° 合法）。", GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
                return y + 26f;
            }
            if (!iface.allowContinuousRotation)
            {
                float[] allowed = iface.allowedRollDegrees ?? Array.Empty<float>();
                if (allowed.Length == 0)
                {
                    DrawText(new Rect(x, y, width, 20f), "此接口只允许 0°。", GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
                    y += 24f;
                    if (Button(new Rect(x, y, 72f, 26f), "归零")) setDegrees(0f);
                    return y + 32f;
                }
                int shown = Mathf.Min(allowed.Length, 6);
                float buttonWidth = Mathf.Min(72f, (width - (shown - 1) * 4f) / shown);
                for (int i = 0; i < shown; i++)
                {
                    float angle = allowed[i];
                    if (Button(new Rect(x + i * (buttonWidth + 4f), y, buttonWidth, 26f), angle.ToString("0.#") + "°")) setDegrees(angle);
                }
                y += 30f;
                if (allowed.Length > shown)
                {
                    DrawText(new Rect(x, y, width, 18f), "还有 " + (allowed.Length - shown) + " 个允许角未列出。", GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
                    y += 20f;
                }
                return y + 2f;
            }
            float w4 = (width - 12f) / 4f;
            if (Button(new Rect(x, y, w4, 26f), "-90°")) setDegrees(currentDegrees - 90f);
            if (Button(new Rect(x + w4 + 4f, y, w4, 26f), "-15°")) setDegrees(currentDegrees - 15f);
            if (Button(new Rect(x + 2f * (w4 + 4f), y, w4, 26f), "+15°")) setDegrees(currentDegrees + 15f);
            if (Button(new Rect(x + 3f * (w4 + 4f), y, w4, 26f), "+90°")) setDegrees(currentDegrees + 90f);
            y += 30f;
            if (Button(new Rect(x, y, 72f, 26f), "归零")) setDegrees(0f);
            y += 30f;
            return y;
        }

        private float DrawNudgeRow(float x, float y, float width, string label, float value, float step, string unit,
            Func<float, bool> nudge)
        {
            const float labelWidth = 30f;
            const float buttonWidth = 26f;
            const float valueWidth = 88f;
            DrawText(new Rect(x, y, labelWidth, 24f), label, GameFont.Tiny, Dim, TextAnchor.MiddleLeft, false);
            if (Button(new Rect(x + labelWidth, y, buttonWidth, 24f), "-")) nudge(-step);
            DrawText(new Rect(x + labelWidth + buttonWidth + 2f, y, valueWidth, 24f), value.ToString("0.###") + unit, GameFont.Tiny,
                Color.white, TextAnchor.MiddleCenter, false);
            if (Button(new Rect(x + labelWidth + buttonWidth + valueWidth + 6f, y, buttonWidth, 24f), "+")) nudge(step);
            return y + 26f;
        }

        private static string IssueLine(CraftValidationIssue issue)
            => "[" + ShipDesignerController.IssueBadge(issue) + "] " + (string.IsNullOrEmpty(issue.message) ? issue.code.ToString() : issue.message);

        private static Color IssueColor(CraftValidationIssue issue)
            => ShipDesignerController.IsDeployedIssue(issue) ? Warn : Danger;

        private static float MeasureIssueList(IReadOnlyList<CraftValidationIssue> issues, float width)
        {
            GameFont oldFont = Text.Font;
            Text.Font = GameFont.Tiny;
            float height = 0f;
            for (int i = 0; i < issues.Count; i++)
            {
                CraftValidationIssue issue = issues[i];
                if (issue == null) continue;
                height += Mathf.Max(18f, Text.CalcHeight(IssueLine(issue), Mathf.Max(60f, width - 10f))) + 5f;
            }
            Text.Font = oldFont;
            return height + 4f;
        }

        private float DrawIssueList(Rect area, ref float y, IReadOnlyList<CraftValidationIssue> issues, float width, bool selectable)
        {
            for (int i = 0; i < issues.Count; i++)
            {
                CraftValidationIssue issue = issues[i];
                if (issue == null) continue;
                string text = IssueLine(issue);
                GameFont oldFont = Text.Font;
                Text.Font = GameFont.Tiny;
                float height = Mathf.Max(18f, Text.CalcHeight(text, Mathf.Max(60f, width - 10f)));
                Text.Font = oldFont;
                var row = new Rect(area.x, y, width, height);
                Color color = IssueColor(issue);
                bool hover = selectable && Mouse.IsOver(row);
                if (hover) Widgets.DrawBoxSolid(row, RowHover);
                Widgets.DrawBoxSolid(new Rect(row.x, row.y + 2f, 3f, Mathf.Max(8f, height - 4f)), color);
                DrawText(new Rect(row.x + 8f, row.y, row.width - 8f, height), text, GameFont.Tiny, color, TextAnchor.UpperLeft);
                if (selectable)
                {
                    string clickId = controller.FindActivePart(issue.partId) != null ? issue.partId
                        : (controller.FindActivePart(issue.otherPartId) != null ? issue.otherPartId : "");
                    if (clickId.Length > 0)
                    {
                        TooltipHandler.TipRegion(row, "点击选中 " + controller.LabelForPart(clickId));
                        if (Widgets.ButtonInvisible(row)) controller.SelectPart(clickId);
                    }
                }
                y += height + 5f;
            }
            return y;
        }
    }
}
