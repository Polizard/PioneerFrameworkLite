using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using NVec3 = System.Numerics.Vector3;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 船坞窗口入口（Gizmo / 其他工作项 / 子模组共用）。
    /// 用法：ShipyardWindowLauncher.Open(manager, shipyardId) 或 ShipyardWindowLauncher.Open(shipyardId)；
    /// 返回打开的窗口实例（管理器/船坞不存在时返回 null，不抛）。
    /// </summary>
    public static class ShipyardWindowLauncher
    {
        public static Window_Shipyard? Open(ShipyardManager? manager, int shipyardId)
        {
            if (manager == null) return null;
            var window = new Window_Shipyard(manager, shipyardId);
            Find.WindowStack?.Add(window);
            return window;
        }

        public static Window_Shipyard? Open(int shipyardId) => Open(ShipyardManager.Instance, shipyardId);
    }

    /// <summary>
    /// 船坞管理窗口：显示船坞名/预制或模块、施工范围、设施与能力、目标船/设计、订单状态/进度、
    /// 施工项（状态/原因/材料/安装位置/操作位/交付位）；提供开工提交、暂停、继续、取消、交付材料、刷新、
    /// 区域设置（矩形范围输入 + 默认范围）、设计选择/新建/打开设计器（ShipDesignerLauncher）。
    /// 只读状态以 ShipyardManager/ShipyardRuntime 为唯一事实源，窗口不缓存订单数据；每次重绘重新取。
    /// </summary>
    public class Window_Shipyard : Window
    {
        private const float WindowWidth = 1000f;
        private const float WindowHeight = 780f;
        private const float RowH = 22f;
        private const float BtnH = 28f;

        private readonly ShipyardManager manager;
        private readonly int shipyardId;
        private Vector2 scroll;

        private string regionMinX = "0";
        private string regionMinZ = "0";
        private string regionWidth = "0";
        private string regionHeight = "0";
        private string regionSignature = "";
        private string message = "";
        private bool messageIsError;
        private bool refreshedOnOpen;
        private string refuelKgText = "";
        private string refuelPartId = "";
        private int refuelStageId = FuelingCore.AllStages;
        private string refuelSignature = "";
        private int refuelSeq;
        private ShipyardLeaveDockPreview? leavePreviewCache;
        private int leavePreviewTick = -1;
        private int leavePreviewCraftId = -1;

        public Window_Shipyard(ShipyardManager manager, int shipyardId)
        {
            this.manager = manager;
            this.shipyardId = shipyardId;
            forcePause = false;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            draggable = true;
            absorbInputAroundWindow = false;
        }

        public override Vector2 InitialSize => new(Mathf.Min(WindowWidth, UI.screenWidth - 24f), Mathf.Min(WindowHeight, UI.screenHeight - 24f));

        private void SetMessage(string text, bool error)
        {
            message = text ?? "";
            messageIsError = error;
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

            // 打开窗口时同步一次：把设计器里的最新改动、待完工甲板单与设施能力都拉进来（只做一次，不逐帧重算）。
            if (!refreshedOnOpen)
            {
                refreshedOnOpen = true;
                manager.RefreshShipyard(shipyardId);
            }
            ShipyardRuntime? rt = manager.Get(shipyardId);
            float y = 0f;
            if (rt == null)
            {
                Widgets.Label(new Rect(0f, y, inRect.width, RowH), "PF_Shipyard_NoShipyard".Translate());
                if (Widgets.ButtonText(new Rect(0f, y + RowH + 8f, 120f, BtnH), "PF_Shipyard_Close".Translate())) Close();
                return;
            }

            SyncRegionBuffers(rt);
            ShipyardOrder? order = rt.order;
            CraftDesignStore? store = CraftDesignStore.Instance;
            string designId = manager.GetDesignId(shipyardId) ?? "";
            CraftDesign? design = store?.Peek(designId);
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftRecord? craft = order != null && order.craftId >= 0 ? registry?.Get(order.craftId) : null;

            // ── 标题 ──
            string kind = ShipyardText.FacilityKind(rt.layout.isPrefab ? ShipyardFacilityKind.Prefab : ShipyardFacilityKind.Core);
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, y, inRect.width, 30f), "PF_Shipyard_Header".Translate(rt.layout.label, kind, shipyardId));
            Text.Font = GameFont.Small;
            y += 34f;

            // ── 概览：范围 / 设计 / 目标舰船 ──
            string regionText = DescribeRegion(rt.layout.region);
            string designText = design != null
                ? "PF_Shipyard_DesignOption".Translate(design.name, design.designId, design.revision, design.parts.Count)
                : "PF_Shipyard_NoDesign".Translate();
            string craftText = craft != null
                ? "PF_Shipyard_CraftRow".Translate(craft.name, craft.craftId, ShipyardText.CraftState(craft.state))
                : "PF_Shipyard_NoCraft".Translate();
            Widgets.Label(new Rect(0f, y, inRect.width, RowH),
                "PF_Shipyard_MetaRow".Translate(regionText, designText, craftText));
            y += RowH + 2f;

            // ── 订单状态 + 进度条 ──
            if (order != null)
            {
                string status = ShipyardText.OrderStatus(order.status);
                string progress = order.Progress01.ToString("P0", CultureInfo.InvariantCulture);
                string work = ShipyardText.FormatNumber(order.DoneWork, "0.#") + "/" + ShipyardText.FormatNumber(order.TotalWork, "0.#");
                Widgets.Label(new Rect(0f, y, inRect.width - 240f, RowH),
                    "PF_Shipyard_OrderRow".Translate(status, order.orderId, work, progress));
                Widgets.FillableBar(new Rect(inRect.width - 230f, y + 3f, 220f, 16f), order.Progress01, Widgets.BarFullTexHor, null, false);
                y += RowH + 2f;
                if (order.started && order.paused)
                {
                    Widgets.Label(new Rect(0f, y, inRect.width, RowH), "PF_Shipyard_OrderPausedHint".Translate());
                    y += RowH;
                }
            }
            else
            {
                Widgets.Label(new Rect(0f, y, inRect.width, RowH), "PF_Shipyard_NoOrderRow".Translate());
                y += RowH + 2f;
            }

            // ── 操作按钮行 ──
            bool active = order != null && !order.IsTerminal;
            bool canContinue = !active && order != null &&
                               ShipyardOrderContinuation.ShouldContinueOnSameCraft(order, craft, designId, design);
            float bx = 0f;
            string startLabel = active ? "PF_Shipyard_Resubmit".Translate()
                : (canContinue ? "PF_Shipyard_Continue".Translate() : "PF_Shipyard_Start".Translate());
            if (Widgets.ButtonText(new Rect(bx, y, 180f, BtnH), startLabel))
            {
                bool wasNew = !active;
                int beforeCraftId = order != null ? order.craftId : -1;
                bool ok = manager.TrySubmitOrder(shipyardId, out string why);
                if (ok)
                {
                    ShipyardRuntime? afterRt = manager.Get(shipyardId);
                    bool continued = afterRt?.order != null && order != null && !ReferenceEquals(afterRt.order, order) &&
                                     beforeCraftId >= 0 && afterRt.order.craftId == beforeCraftId;
                    SetMessage(continued ? "PF_Shipyard_ContinueOk".Translate()
                        : (wasNew ? "PF_Shipyard_StartOk".Translate() : "PF_Shipyard_SubmitOk".Translate()), false);
                }
                else
                    SetMessage("PF_Shipyard_StartFailed".Translate(why), true);
            }
            bx += 186f;
            if (active && !order!.paused && Widgets.ButtonText(new Rect(bx, y, 100f, BtnH), "PF_Shipyard_Pause".Translate()))
            {
                if (manager.PauseOrder(shipyardId)) SetMessage("PF_Shipyard_PauseOk".Translate(), false);
                else SetMessage("PF_Shipyard_PauseNothing".Translate(), true);
            }
            bx += 106f;
            if (active && order!.paused && Widgets.ButtonText(new Rect(bx, y, 100f, BtnH), "PF_Shipyard_Resume".Translate()))
            {
                if (manager.ResumeOrder(shipyardId, out string why)) SetMessage("PF_Shipyard_ResumeOk".Translate(), false);
                else SetMessage(why, true);
            }
            bx += 106f;
            if (active && Widgets.ButtonText(new Rect(bx, y, 100f, BtnH), "PF_Shipyard_Cancel".Translate()))
            {
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("取消当前船坞订单？已投入的工时无法恢复。", () =>
                {
                    if (manager.Get(shipyardId)?.order != order) return;
                    if (manager.CancelOrder(shipyardId)) SetMessage("PF_Shipyard_CancelOk".Translate(), false);
                    else SetMessage("PF_Shipyard_CancelNothing".Translate(), true);
                }, true));
            }
            bx += 106f;
            if (active && Widgets.ButtonText(new Rect(bx, y, 100f, BtnH), "PF_Shipyard_Deliver".Translate()))
            {
                if (manager.TryDeliverMaterials(shipyardId, out string why)) SetMessage("PF_Shipyard_DeliverOk".Translate(), false);
                else SetMessage(why, true);
            }
            bx += 106f;
            if (Widgets.ButtonText(new Rect(bx, y, 80f, BtnH), "PF_Shipyard_Refresh".Translate()))
            {
                manager.RefreshShipyard(shipyardId);
                SetMessage("PF_Shipyard_Refreshed".Translate(), false);
            }
            bx += 86f;
            if (Widgets.ButtonText(new Rect(bx, y, 80f, BtnH), "PF_Shipyard_Close".Translate())) Close();
            y += BtnH + 6f;

            // ── T8：检查离坞/离坞 + 由本站首次加注（船坞交付完工后、离坞前）──
            DrawLeaveAndRefuel(rt, order, inRect.width, ref y);

            // ── 设计行 ──
            if (Widgets.ButtonText(new Rect(0f, y, 160f, BtnH), "PF_Shipyard_DesignSelect".Translate()))
                ShowDesignMenu(rt);
            if (Widgets.ButtonText(new Rect(166f, y, 160f, BtnH), "PF_Shipyard_DesignOpen".Translate()))
                OpenDesigner();
            if (Widgets.ButtonText(new Rect(332f, y, 160f, BtnH), "PF_Shipyard_DesignNew".Translate()))
            {
                if (rt.IsBuilding) SetMessage("PF_Shipyard_Msg_DesignLocked".Translate(), true);
                else NewDesign();
            }
            y += BtnH + 6f;

            // ── 区域设置行 ──
            float rx = 0f;
            Widgets.Label(new Rect(rx, y + 4f, 78f, RowH), "PF_Shipyard_RegionLabel".Translate());
            rx += 82f;
            Widgets.Label(new Rect(rx, y + 4f, 18f, RowH), "PF_Shipyard_RegionMinX".Translate());
            rx += 20f;
            regionMinX = Widgets.TextField(new Rect(rx, y + 2f, 62f, RowH), regionMinX);
            rx += 68f;
            Widgets.Label(new Rect(rx, y + 4f, 18f, RowH), "PF_Shipyard_RegionMinZ".Translate());
            rx += 20f;
            regionMinZ = Widgets.TextField(new Rect(rx, y + 2f, 62f, RowH), regionMinZ);
            rx += 68f;
            Widgets.Label(new Rect(rx, y + 4f, 30f, RowH), "PF_Shipyard_RegionWidth".Translate());
            rx += 32f;
            regionWidth = Widgets.TextField(new Rect(rx, y + 2f, 52f, RowH), regionWidth);
            rx += 58f;
            Widgets.Label(new Rect(rx, y + 4f, 30f, RowH), "PF_Shipyard_RegionHeight".Translate());
            rx += 32f;
            regionHeight = Widgets.TextField(new Rect(rx, y + 2f, 52f, RowH), regionHeight);
            rx += 60f;
            if (Widgets.ButtonText(new Rect(rx, y, 100f, BtnH), "PF_Shipyard_RegionApply".Translate())) ApplyRegion();
            rx += 106f;
            if (Widgets.ButtonText(new Rect(rx, y, 100f, BtnH), "PF_Shipyard_RegionDefault".Translate()))
            {
                if (manager.ResetRegionToDefault(shipyardId, out string why)) SetMessage("PF_Shipyard_RegionApplied".Translate(), false);
                else SetMessage(why, true);
            }
            y += BtnH + 4f;

            // ── 消息行 ──
            if (!string.IsNullOrEmpty(message))
            {
                Color old = GUI.color;
                GUI.color = messageIsError ? new Color(1f, 0.55f, 0.45f) : new Color(0.65f, 0.95f, 0.65f);
                Widgets.Label(new Rect(0f, y, inRect.width, RowH), message);
                GUI.color = old;
            }
            y += RowH + 4f;

            // ── 设施与能力 ──
            Widgets.Label(new Rect(0f, y, inRect.width, RowH), "PF_Shipyard_Facilities".Translate());
            y += RowH;
            var facilities = new List<ShipyardFacilityData>(rt.layout.facilities);
            if (facilities.Count == 0)
            {
                Widgets.Label(new Rect(8f, y, inRect.width, RowH), "PF_Shipyard_NoFacilities".Translate());
                y += RowH;
            }
            else
            {
                for (int i = 0; i < facilities.Count; i++)
                {
                    ShipyardFacilityData f = facilities[i];
                    if (f == null) continue;
                    string caps = ShipyardText.Capabilities(f.capabilities);
                    string state = f.isOperational ? "" : " · " + (string.IsNullOrEmpty(f.disabledReason) ? "PF_Shipyard_FacilityInoperable".Translate() : f.disabledReason);
                    string line = "PF_Shipyard_FacilityRow".Translate(f.label, ShipyardText.FacilityKind(f.kind), caps,
                        ShipyardText.FormatNumber(f.workRange, "0.#"), ShipyardText.FormatNumber(f.workPerSecond, "0.##"),
                        ShipyardText.FormatNumber(f.automation, "0.##"));
                    Widgets.Label(new Rect(8f, y + 3f, inRect.width - 110f, RowH), line + state);
                    if (f.kind == ShipyardFacilityKind.Module)
                    {
                        CompShipyardFacility? comp = manager.FindFacilityComp(f.facilityId);
                        if (comp != null)
                        {
                            string btn = comp.enabled ? "PF_Shipyard_FacilityOffAction".Translate() : "PF_Shipyard_FacilityOnAction".Translate();
                            if (Widgets.ButtonText(new Rect(inRect.width - 96f, y, 96f, RowH), btn))
                            {
                                comp.SetEnabled(!comp.enabled);
                                SetMessage(comp.enabled ? "PF_Shipyard_FacilityEnabledMsg".Translate(comp.Label) : "PF_Shipyard_FacilityDisabledMsg".Translate(comp.Label), false);
                            }
                        }
                    }
                    y += RowH + 2f;
                }
            }
            y += 4f;

            // ── 施工项列表（滚动）──
            Widgets.Label(new Rect(0f, y, inRect.width, RowH), "PF_Shipyard_Items".Translate(order?.items.Count ?? 0));
            y += RowH;
            float listTop = y;
            float listHeight = Mathf.Max(90f, inRect.height - listTop - 6f);
            if (order == null || order.items.Count == 0)
            {
                if (order == null) Widgets.Label(new Rect(8f, listTop, inRect.width, RowH), "PF_Shipyard_NoItemsNoOrder".Translate());
                else Widgets.Label(new Rect(8f, listTop, inRect.width, RowH), "PF_Shipyard_NoItems".Translate());
                DrawOrderOnlyFailures(order, rt, new Rect(8f, listTop + RowH, inRect.width - 20f, listHeight - RowH));
                return;
            }

            var orderFailures = new List<ShipyardFailure>();
            for (int i = 0; i < order.failures.Count; i++)
            {
                ShipyardFailure f = order.failures[i];
                if (f != null && string.IsNullOrEmpty(f.itemId)) orderFailures.Add(f);
            }
            float contentH = orderFailures.Count * RowH;
            for (int i = 0; i < order.items.Count; i++)
            {
                ShipyardWorkItem item = order.items[i];
                if (item == null) continue;
                contentH += RowH * 2f;
                if (!string.IsNullOrEmpty(ReasonForItem(item, order, rt))) contentH += RowH;
            }
            contentH += 6f;
            float innerW = inRect.width - 22f;
            Widgets.BeginScrollView(new Rect(0f, listTop, inRect.width, listHeight), ref scroll, new Rect(0f, 0f, innerW, contentH));
            float cy = 0f;
            for (int i = 0; i < orderFailures.Count; i++)
            {
                Color old = GUI.color;
                GUI.color = new Color(1f, 0.6f, 0.5f);
                Widgets.Label(new Rect(4f, cy, innerW - 8f, RowH), "PF_Shipyard_OrderFailure".Translate(FailureText(orderFailures[i], rt)));
                GUI.color = old;
                cy += RowH;
            }
            for (int i = 0; i < order.items.Count; i++)
            {
                ShipyardWorkItem item = order.items[i];
                if (item == null) continue;
                if (i % 2 == 1) Widgets.DrawBoxSolid(new Rect(0f, cy, innerW, RowH * 2f), new Color(1f, 1f, 1f, 0.03f));
                string target = ShipyardText.FormatVector(item.targetPosition);
                string line1 = "PF_Shipyard_ItemRow".Translate(ShipyardText.ItemStatus(item.status), item.label, item.partInstanceId,
                    target, ShipyardText.FormatNumber(item.workDone, "0.#"), ShipyardText.FormatNumber(item.workRequired, "0.#"));
                Widgets.Label(new Rect(4f, cy, innerW - 70f, RowH), line1);
                // 定位：交给 presentation 的 ShipMapViewService（已安装件选中+移镜头；未安装件用施工目标轮廓定位）。
                if (Widgets.ButtonText(new Rect(innerW - 62f, cy, 58f, RowH), "PF_Shipyard_Locate".Translate()))
                {
                    bool located = ShipMapViewService.FocusOrderItem(order.craftId, item.partInstanceId);
                    SetMessage(located ? "PF_Shipyard_Located".Translate(item.label) : "PF_Shipyard_LocateFailed".Translate(), !located);
                }
                cy += RowH;
                string op = item.hasOperatorPosition ? ShipyardText.FormatVector(item.operatorPosition) : "PF_Shipyard_ItemNoPosition".Translate();
                string dl = item.hasDeliveryPosition ? ShipyardText.FormatVector(item.deliveryPosition) : "PF_Shipyard_ItemNoPosition".Translate();
                string line2 = "PF_Shipyard_ItemRow2".Translate(MaterialsText(item), op, dl);
                Widgets.Label(new Rect(12f, cy, innerW - 20f, RowH), line2);
                cy += RowH;
                string reason = ReasonForItem(item, order, rt);
                if (!string.IsNullOrEmpty(reason))
                {
                    Color old = GUI.color;
                    GUI.color = item.lastFailure != null ? new Color(1f, 0.6f, 0.5f) : new Color(1f, 0.85f, 0.55f);
                    Widgets.Label(new Rect(12f, cy, innerW - 20f, RowH), "PF_Shipyard_ItemReason".Translate(reason));
                    GUI.color = old;
                    cy += RowH;
                }
            }
            Widgets.EndScrollView();
        }

        // ── T8：离坞入口与首次加注（复用 PFL 公开 API；离坞预检只读，执行失败自动回滚）──

        private void DrawLeaveAndRefuel(ShipyardRuntime rt, ShipyardOrder? order, float width, ref float y)
        {
            if (order == null || order.craftId < 0) return;
            ShipyardLeaveDockService? leave = ShipyardLeaveDockService.Instance;
            if (leave == null) return;
            // 预检会扫一次全图物件（跨界检查）：窗口内按 30 tick 缓存，按钮/加注后立即刷新，不逐帧全图扫描。
            int tickNow = Find.TickManager?.TicksGame ?? -1;
            bool needLeavePreview = leavePreviewCache == null || leavePreviewCraftId != order.craftId
                || tickNow < 0 || leavePreviewTick < 0 || Math.Abs(tickNow - leavePreviewTick) >= 30;
            if (needLeavePreview)
            {
                leavePreviewCache = leave.Preview(order.craftId);
                leavePreviewTick = tickNow;
                leavePreviewCraftId = order.craftId;
            }
            ShipyardLeaveDockPreview leavePreview = leavePreviewCache!;
            // 离坞行：检查离坞 + 离坞 + 预检结果。
            string leaveText = leavePreview.allowed
                ? "PF_Shipyard_LeavePreviewOk".Translate(leavePreview.ownedCellCount, leavePreview.mapWidth, leavePreview.mapHeight, leavePreview.stationCraftId)
                : "PF_Shipyard_LeavePreviewBlocked".Translate(leavePreview.message);
            Widgets.Label(new Rect(0f, y + 4f, width - 250f, RowH), "PF_Shipyard_LeavePreview".Translate(leaveText));
            if (Widgets.ButtonText(new Rect(width - 244f, y, 116f, BtnH), "PF_Shipyard_LeaveCheck".Translate()))
            {
                leavePreviewCache = leave.Preview(order.craftId);
                leavePreviewTick = Find.TickManager?.TicksGame ?? -1;
                leavePreviewCraftId = order.craftId;
                leavePreview = leavePreviewCache;
                SetMessage(leavePreview.allowed ? labelOk(leavePreview) : labelBlocked(leavePreview), !leavePreview.allowed);
            }
            if (Widgets.ButtonText(new Rect(width - 122f, y, 116f, BtnH), "PF_Shipyard_LeaveAction".Translate()))
            {
                if (!leavePreview.allowed)
                {
                    SetMessage(labelBlocked(leavePreview), true);
                }
                else
                {
                    int craftId = order.craftId;
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                        "PF_Shipyard_LeaveConfirm".Translate(leavePreview.stationCraftId, craftId, leavePreview.ownedCellCount, leavePreview.mapWidth, leavePreview.mapHeight),
                        () =>
                        {
                            ShipyardLeaveDockResult result = ShipyardLeaveDockService.Require().TryLeaveDock(craftId);
                            if (result.success)
                            {
                                Messages.Message("PF_Shipyard_LeaveOk".Translate(result.message), MessageTypeDefOf.TaskCompletion, false);
                                Close();
                            }
                            else
                            {
                                SetMessage("PF_Shipyard_LeaveFailed".Translate(result.message), true);
                            }
                        }, true));
                }
            }
            y += BtnH + 4f;

            // 加注行：仅交付完工后（订单完成、离坞前）显示。
            if (order.status != ShipyardOrderStatus.Completed) return;
            ShipyardRefuelService? refuel = ShipyardRefuelService.Instance;
            if (refuel == null) return;
            float requested = 0f;
            if (!string.IsNullOrWhiteSpace(refuelKgText))
            {
                if (!float.TryParse(refuelKgText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out requested)
                    || !FuelingRules.IsValidNumber(requested) || requested < 0f)
                    requested = -1f;
            }
            ShipyardRefuelPreview preview = refuel.Preview(shipyardId, order.craftId, requested < 0f ? 0f : requested,
                string.IsNullOrEmpty(refuelPartId) ? null : refuelPartId, refuelStageId);
            string signature = order.craftId + "|" + preview.partId + "|" + preview.stationAvailableKg.ToString("0.##", CultureInfo.InvariantCulture)
                + "|" + preview.shipFreeKg.ToString("0.##", CultureInfo.InvariantCulture);
            if (signature != refuelSignature)
            {
                refuelSignature = signature;
                refuelKgText = preview.plannedKg > 0f ? preview.plannedKg.ToString("0.#", CultureInfo.InvariantCulture) : "";
            }
            if (!string.IsNullOrEmpty(preview.partId) && (string.IsNullOrEmpty(refuelPartId) || refuelPartId == preview.partId))
            {
                refuelPartId = preview.partId;
                refuelStageId = preview.stageId;
            }
            string refuelText;
            if (preview.allowed)
            {
                refuelText = "PF_Shipyard_RefuelPreview".Translate(
                    preview.stationAvailableKg.ToString("0.#", CultureInfo.InvariantCulture),
                    preview.stationActualKg.ToString("0.#", CultureInfo.InvariantCulture),
                    preview.stationCapacityKg.ToString("0.#", CultureInfo.InvariantCulture),
                    preview.stationReserveKg.ToString("0.#", CultureInfo.InvariantCulture),
                    preview.shipFreeKg.ToString("0.#", CultureInfo.InvariantCulture),
                    preview.plannedKg.ToString("0.#", CultureInfo.InvariantCulture));
            }
            else
            {
                refuelText = "PF_Shipyard_RefuelPreviewBlocked".Translate(preview.message);
            }
            Widgets.Label(new Rect(0f, y + 4f, width - 480f, RowH), "PF_Shipyard_RefuelLabel".Translate() + "  " + refuelText);
            // 目标罐选择（真实目标：craftId + stageId + part.instanceId）。
            string tankLabel = string.IsNullOrEmpty(refuelPartId)
                ? "PF_Shipyard_RefuelNoTank".Translate()
                : "PF_Shipyard_LeaveTankPick".Translate(refuelPartId);
            if (Widgets.ButtonText(new Rect(width - 474f, y, 190f, BtnH), tankLabel))
            {
                ShowRefuelTankMenu(order.craftId, preview);
            }
            Widgets.Label(new Rect(width - 280f, y + 4f, 96f, RowH), "PF_Shipyard_RefuelKg".Translate());
            refuelKgText = Widgets.TextField(new Rect(width - 186f, y + 2f, 64f, RowH), refuelKgText);
            if (Widgets.ButtonText(new Rect(width - 118f, y, 118f, BtnH), "PF_Shipyard_RefuelAction".Translate()))
            {
                if (requested < 0f)
                {
                    SetMessage("PF_Shipyard_RefuelInvalidKg".Translate(), true);
                }
                else
                {
                    string op = "shipyard-refuel:" + shipyardId.ToString(CultureInfo.InvariantCulture) + ":" + order.craftId.ToString(CultureInfo.InvariantCulture)
                        + ":" + (Find.TickManager?.TicksGame ?? 0).ToString(CultureInfo.InvariantCulture) + ":" + (++refuelSeq).ToString(CultureInfo.InvariantCulture);
                    ShipyardRefuelResult result = ShipyardRefuelService.Require().TryRefuel(shipyardId, order.craftId, requested,
                        string.IsNullOrEmpty(refuelPartId) ? null : refuelPartId, refuelStageId, op);
                    if (result.success)
                    {
                        refuelSignature = "";
                        leavePreviewCache = null;
                        SetMessage("PF_Shipyard_RefuelOk".Translate(result.message), false);
                    }
                    else
                    {
                        SetMessage("PF_Shipyard_RefuelFailed".Translate(result.message), true);
                    }
                }
            }
            y += BtnH + 4f;
        }

        private static string labelOk(ShipyardLeaveDockPreview preview)
        {
            return "PF_Shipyard_LeavePreviewOk".Translate(preview.ownedCellCount, preview.mapWidth, preview.mapHeight, preview.stationCraftId);
        }

        private static string labelBlocked(ShipyardLeaveDockPreview preview)
        {
            return "PF_Shipyard_LeavePreviewBlocked".Translate(preview.message);
        }

        private void ShowRefuelTankMenu(int shipCraftId, ShipyardRefuelPreview preview)
        {
            var options = new List<FloatMenuOption>();
            if (preview.shipTanks == null || preview.shipTanks.Count == 0)
            {
                options.Add(new FloatMenuOption("PF_Shipyard_RefuelNoTank".Translate(), null));
            }
            else
            {
                for (int i = 0; i < preview.shipTanks.Count; i++)
                {
                    ShipyardRefuelTankOption option = preview.shipTanks[i];
                    if (option == null) continue;
                    string label = "PF_Shipyard_LeaveTankOption".Translate(option.partId, option.propellantDefName,
                        option.actualKg.ToString("0.#", CultureInfo.InvariantCulture),
                        option.capacityKg.ToString("0.#", CultureInfo.InvariantCulture),
                        option.freeKg.ToString("0.#", CultureInfo.InvariantCulture));
                    if (!option.compatibleWithStation) label += "  ·  " + "PF_Shipyard_RefuelNoTank".Translate();
                    string partId = option.partId;
                    int stageId = option.stageId;
                    options.Add(new FloatMenuOption(label, () =>
                    {
                        refuelPartId = partId;
                        refuelStageId = stageId;
                        refuelSignature = "";
                        SetMessage("PF_Shipyard_LeaveTankPick".Translate(partId), false);
                    }));
                }
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }
        private void DrawOrderOnlyFailures(ShipyardOrder? order, ShipyardRuntime rt, Rect rect)
        {
            if (order == null || rect.height <= 0f) return;
            float cy = rect.y;
            Color old = GUI.color;
            for (int i = 0; i < order.failures.Count; i++)
            {
                ShipyardFailure f = order.failures[i];
                if (f == null || !string.IsNullOrEmpty(f.itemId)) continue;
                GUI.color = new Color(1f, 0.6f, 0.5f);
                Widgets.Label(new Rect(rect.x, cy, rect.width, RowH), "PF_Shipyard_OrderFailure".Translate(FailureText(f, rt)));
                cy += RowH;
                if (cy > rect.y + rect.height) break;
            }
            GUI.color = old;
        }

        /// <summary>失败文本：本地化失败码 + 核心细节；若失败定位到某个设施，追加设施名（“原因在对应设施上”）。</summary>
        private static string FailureText(ShipyardFailure failure, ShipyardRuntime rt)
        {
            string text = ShipyardText.Failure(failure);
            if (failure != null && !string.IsNullOrEmpty(failure.facilityId) && rt != null)
            {
                ShipyardFacilityData? fd = rt.layout.FindFacility(failure.facilityId);
                if (fd != null) text += " @ " + fd.label;
            }
            return text;
        }

        private static string MaterialsText(ShipyardWorkItem item)
        {
            if (item.materials == null || item.materials.Count == 0) return "PF_Shipyard_ItemNoPosition".Translate();
            var sb = new StringBuilder();
            for (int i = 0; i < item.materials.Count; i++)
            {
                ShipyardMaterialRequirement? row = item.materials[i];
                if (row == null) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(row.thingDefName).Append(' ').Append(row.charged.ToString(CultureInfo.InvariantCulture))
                    .Append('/').Append(row.required.ToString(CultureInfo.InvariantCulture));
            }
            return sb.Length == 0 ? "PF_Shipyard_ItemNoPosition".Translate() : sb.ToString();
        }

        /// <summary>item 的显示原因：先硬阻塞（item.lastFailure），再软阻塞（订单 failures 里同 itemId，如缺料），再前置等待。</summary>
        private static string ReasonForItem(ShipyardWorkItem item, ShipyardOrder order, ShipyardRuntime rt)
        {
            if (item.lastFailure != null) return FailureText(item.lastFailure, rt);
            for (int i = 0; i < order.failures.Count; i++)
            {
                ShipyardFailure f = order.failures[i];
                if (f != null && f.itemId == item.itemId) return FailureText(f, rt);
            }
            if (!string.IsNullOrEmpty(item.blockedByItemId)) return "PF_Shipyard_ItemPrereq".Translate(item.blockedByItemId);
            if (!item.materialsCharged) return "PF_Shipyard_Failure_MissingMaterial".Translate();
            return "";
        }

        private string DescribeRegion(ShipyardRegion? region)
        {
            if (region == null || region.IsEmpty) return "PF_Shipyard_RegionEmpty".Translate();
            if (region.rectangular)
                return "PF_Shipyard_RegionRect".Translate(region.minX, region.minZ, region.width, region.height);
            return "PF_Shipyard_RegionCells".Translate(region.cells.Count);
        }

        private static string RegionSignature(ShipyardRegion? region)
        {
            if (region == null) return "null";
            if (region.rectangular)
                return string.Format(CultureInfo.InvariantCulture, "r:{0},{1},{2},{3}", region.minX, region.minZ, region.width, region.height);
            return "c:" + region.cells.Count.ToString(CultureInfo.InvariantCulture);
        }

        private void SyncRegionBuffers(ShipyardRuntime rt)
        {
            ShipyardRegion? region = rt.layout.region;
            string sig = RegionSignature(region);
            if (sig == regionSignature) return;
            regionSignature = sig;
            if (region == null)
            {
                regionMinX = regionMinZ = regionWidth = regionHeight = "0";
                return;
            }
            regionMinX = region.minX.ToString(CultureInfo.InvariantCulture);
            regionMinZ = region.minZ.ToString(CultureInfo.InvariantCulture);
            regionWidth = region.width.ToString(CultureInfo.InvariantCulture);
            regionHeight = region.height.ToString(CultureInfo.InvariantCulture);
        }

        private void ApplyRegion()
        {
            if (!int.TryParse(regionMinX.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mx) ||
                !int.TryParse(regionMinZ.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mz) ||
                !int.TryParse(regionWidth.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) ||
                !int.TryParse(regionHeight.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) ||
                w < 0 || h < 0)
            {
                SetMessage("PF_Shipyard_RegionInvalid".Translate(), true);
                return;
            }
            if (manager.SetRegion(shipyardId, ShipyardRegion.FromRect(mx, mz, w, h), out string why))
                SetMessage("PF_Shipyard_RegionApplied".Translate(), false);
            else
                SetMessage(why, true);
        }

        private void ShowDesignMenu(ShipyardRuntime rt)
        {
            var options = new List<FloatMenuOption>();
            CraftDesignStore? store = CraftDesignStore.Instance;
            if (store != null)
            {
                for (int i = 0; i < store.AllDesigns.Count; i++)
                {
                    CraftDesign design = store.AllDesigns[i];
                    if (design == null || string.IsNullOrEmpty(design.designId)) continue;
                    CraftDesign captured = design;
                    string label = "PF_Shipyard_DesignOption".Translate(captured.name, captured.designId, captured.revision, captured.parts.Count);
                    options.Add(new FloatMenuOption(label, () =>
                    {
                        if (manager.SelectDesign(shipyardId, captured.designId, out string why))
                            SetMessage("PF_Shipyard_DesignPicked".Translate(captured.name), false);
                        else
                            SetMessage(why, true);
                    }));
                }
            }
            if (options.Count == 0) options.Add(new FloatMenuOption("PF_Shipyard_NoDesigns".Translate(), null));
            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void NewDesign()
        {
            CraftDesignStore? store = CraftDesignStore.Instance;
            if (store == null) { SetMessage("PF_Shipyard_Msg_NoDesignStore".Translate(), true); return; }
            CraftDesign draft = store.CreateDraft(CraftKind.Ship, "PF_Shipyard_NewDesignName".Translate());
            if (!manager.SelectDesign(shipyardId, draft.designId, out string why)) { SetMessage(why, true); return; }
            CraftDesign? copy = store.GetCopy(draft.designId);
            if (copy == null) { SetMessage("PF_Shipyard_Msg_NoDesign".Translate(), true); return; }
            OpenDesignerFor(copy);
        }

        private void OpenDesigner()
        {
            CraftDesignStore? store = CraftDesignStore.Instance;
            if (store == null) { SetMessage("PF_Shipyard_Msg_NoDesignStore".Translate(), true); return; }
            string designId = manager.GetDesignId(shipyardId) ?? "";
            CraftDesign? design = string.IsNullOrEmpty(designId) ? null : store.GetCopy(designId);
            if (design == null)
            {
                // 还没有设计：先建草稿并接入（未开工时），再进设计器；保存回调会更新设计。
                ShipyardRuntime? rt = manager.Get(shipyardId);
                if (rt != null && rt.IsBuilding) { SetMessage("PF_Shipyard_Msg_DesignLocked".Translate(), true); return; }
                CraftDesign draft = store.CreateDraft(CraftKind.Ship, "PF_Shipyard_NewDesignName".Translate());
                manager.OnDesignSaved(shipyardId, draft);
                design = store.GetCopy(draft.designId);
            }
            if (design == null) return;
            OpenDesignerFor(design);
        }

        private void OpenDesignerFor(CraftDesign design)
        {
            // 设计器由 designer 工作项提供（PioneerFramework.Ships.ShipDesignerLauncher）；保存回调收到 Store 的深拷贝。
            Find.WindowStack.Add(ShipDesignerLauncher.Open(design, saved =>
            {
                if (saved == null) return;
                manager.OnDesignSaved(shipyardId, saved);
                SetMessage("PF_Shipyard_DesignSaved".Translate(saved.name, saved.revision, saved.parts.Count), false);
            }));
        }
    }
}
