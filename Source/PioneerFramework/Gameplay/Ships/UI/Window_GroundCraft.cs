using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>地表装配窗口公开入口（设施 Gizmo / 其他工作项 / 子模组共用）。</summary>
    public static class GroundCraftWindowLauncher
    {
        /// <summary>打开设施对应的地表装配窗口；设施无效时返回 null，不抛。返回已打开的窗口实例。</summary>
        public static Window_GroundCraft? Open(CompGroundCraftFacility? facility)
        {
            if (facility == null || facility.parent == null) return null;
            var window = new Window_GroundCraft(facility);
            Find.WindowStack?.Add(window);
            return window;
        }
    }

    /// <summary>
    /// 地表装配窗口（工作项 G / T13）：显示设施角色、设计列表/新建（调用 ShipDesignerLauncher.Open）、
    /// 订单与阶段/进度/失败原因、运输单元位置、发射结果三态，支持暂停/继续/取消/重试/总装/发射，
    /// 并可打开同地图的总装/发射台/制造设施窗口。
    /// 只读事实源为 GroundCraftService（每帧重新取）；不缓存订单数据。
    /// </summary>
    public class Window_GroundCraft : Window
    {
        private readonly CompGroundCraftFacility facility;
        private Vector2 leftScroll;
        private Vector2 rightScroll;
        private string message = "";
        private bool messageIsError;
        private readonly Dictionary<string, bool> standaloneByDesign = new(StringComparer.Ordinal);

        private static readonly Color Bg = new(0.065f, 0.072f, 0.088f, 1f);
        private static readonly Color PanelFill = new(1f, 1f, 1f, 0.04f);
        private static readonly Color White = new(0.93f, 0.95f, 0.97f, 1f);
        private static readonly Color Dim = new(0.68f, 0.73f, 0.78f, 1f);
        private static readonly Color Faint = new(0.50f, 0.55f, 0.60f, 1f);
        private static readonly Color Gold = new(0.96f, 0.84f, 0.55f, 1f);
        private static readonly Color Cyan = new(0.58f, 0.84f, 0.96f, 1f);
        private static readonly Color Green = new(0.55f, 0.92f, 0.66f, 1f);
        private static readonly Color Warn = new(0.98f, 0.80f, 0.42f, 1f);
        private static readonly Color Red = new(1f, 0.56f, 0.52f, 1f);

        private const float BtnH = 26f;
        private const float RowH = 20f;

        public Window_GroundCraft(CompGroundCraftFacility facility)
        {
            this.facility = facility;
            forcePause = false;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            draggable = true;
            resizeable = true;
            absorbInputAroundWindow = false;
            doWindowBackground = false;
            doCloseX = false;
        }

        public override Vector2 InitialSize => new(
            Mathf.Min(1080f, UI.screenWidth - 24f), Mathf.Min(740f, UI.screenHeight - 42f));

        protected override float Margin => 0f;

        private sealed class ActionButton
        {
            public string label = "";
            public Action? action;
        }

        // ── 入口 ─────────────────────────────────────────────────────────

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
            Widgets.DrawBoxSolid(inRect, Bg);

            if (facility == null || facility.parent == null || facility.parent.Destroyed || facility.parent.Map == null)
            {
                Widgets.Label(new Rect(16f, 48f, inRect.width - 32f, RowH), "PF_GroundCraft_FacilityGone".Translate());
                if (Widgets.ButtonText(new Rect(16f, 82f, 120f, 28f), "PF_GroundCraft_Close".Translate())) Close();
                return;
            }

            GroundCraftService service = GroundCraftService.Require();
            float y = 10f;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(16f, y, inRect.width - 110f, 30f),
                "PF_GroundCraft_Title".Translate(facility.Label, FacilityRoleLabel(facility.Role)));
            Text.Font = GameFont.Small;
            if (Widgets.ButtonText(new Rect(inRect.width - 92f, y + 2f, 76f, 26f), "PF_GroundCraft_Close".Translate())) Close();
            y += 32f;

            GroundFacilityInfo info = facility.DescribeFacility();
            Widgets.Label(new Rect(16f, y, inRect.width - 32f, RowH),
                "PF_GroundCraft_FacilityMeta".Translate(facility.FacilityId, info.cellX, info.cellZ,
                    info.workPerSecond.ToString("0.##", CultureInfo.InvariantCulture), info.ticksPerCell));
            y += RowH + 2f;
            // S01：设施能力直接展示（船坞能力决定能否制造独立 Map 载人飞船/带图船）。
            string capsText = info.capabilities == CraftCapabilities.None
                ? "PF_GroundCraft_Caps_None".Translate()
                : CraftCapabilityRules.Describe(info.capabilities);
            Color capsColor = (info.capabilities & CraftCapabilities.Shipyard) != 0 ? Cyan : Dim;
            Color oldCaps = GUI.color;
            GUI.color = capsColor;
            Widgets.Label(new Rect(16f, y, inRect.width - 32f, RowH), "PF_GroundCraft_FacilityCaps".Translate(capsText));
            GUI.color = oldCaps;
            y += RowH + 2f;

            if (!string.IsNullOrEmpty(message))
            {
                Color old = GUI.color;
                GUI.color = messageIsError ? Red : Green;
                Widgets.Label(new Rect(16f, y, inRect.width - 32f, RowH), message);
                GUI.color = old;
            }
            y += RowH + 4f;

            float bodyTop = y;
            float bodyH = Mathf.Max(160f, inRect.height - bodyTop - 10f);
            float leftW = Mathf.Max(300f, (inRect.width - 48f) * 0.56f);
            float rightW = Mathf.Max(260f, inRect.width - 48f - leftW);
            Rect leftOuter = new Rect(16f, bodyTop, leftW, bodyH);
            Rect rightOuter = new Rect(24f + leftW, bodyTop, rightW, bodyH);
            Widgets.DrawBoxSolid(leftOuter, PanelFill);
            Widgets.DrawBoxSolid(rightOuter, PanelFill);

            float innerW = leftW - 20f;
            float leftContentH = EstimateOrdersHeight(service, facility, innerW);
            Widgets.BeginScrollView(leftOuter.ContractedBy(4f), ref leftScroll,
                new Rect(0f, 0f, innerW, Mathf.Max(leftContentH, bodyH - 8f)));
            float lcy = 0f;
            DrawOrdersContent(ref lcy, innerW, service, facility);
            Widgets.EndScrollView();

            float rInnerW = rightW - 20f;
            float rightContentH = EstimateRightHeight(service, facility, rInnerW);
            Widgets.BeginScrollView(rightOuter.ContractedBy(4f), ref rightScroll,
                new Rect(0f, 0f, rInnerW, Mathf.Max(rightContentH, bodyH - 8f)));
            float rcy = 0f;
            DrawRightContent(ref rcy, rInnerW, service, facility);
            Widgets.EndScrollView();
        }

        // ── 布局辅助 ─────────────────────────────────────────────────────

        private void SetMessage(string text, bool error)
        {
            message = text ?? "";
            messageIsError = error;
        }

        private static void DrawWrapped(ref float cy, float x, float width, string text, Color color, float minH = RowH)
        {
            if (string.IsNullOrEmpty(text)) return;
            float h = Mathf.Max(minH, Text.CalcHeight(text, Mathf.Max(40f, width - 4f)));
            Rect r = new Rect(x, cy, width, h);
            Color old = GUI.color;
            GUI.color = color;
            Widgets.Label(r, text);
            GUI.color = old;
            cy += h + 2f;
        }

        private void DrawActionButtons(ref float cy, float width, List<ActionButton> buttons)
        {
            if (buttons == null || buttons.Count == 0) return;
            const float bw = 92f;
            const float gap = 4f;
            float x = 4f;
            for (int i = 0; i < buttons.Count; i++)
            {
                if (x + bw > width - 4f)
                {
                    x = 4f;
                    cy += BtnH + gap;
                }
                if (Widgets.ButtonText(new Rect(x, cy, bw, BtnH), buttons[i].label))
                    buttons[i].action?.Invoke();
                x += bw + gap;
            }
            cy += BtnH + 6f;
        }

        private static bool IsOrderForFacility(GroundCraftOrder order, CompGroundCraftFacility facility)
        {
            int id = facility.FacilityId;
            return facility.Role switch
            {
                GroundFacilityRole.Foundry => order.foundryFacilityId == id,
                GroundFacilityRole.FinalAssembly => order.assemblyFacilityId == id,
                GroundFacilityRole.LaunchPad => order.launchPadFacilityId == id,
                _ => false
            };
        }

        private float EstimateOrdersHeight(GroundCraftService service, CompGroundCraftFacility facility, float width)
        {
            float h = 34f;
            int count = 0;
            for (int i = 0; i < service.Orders.Count; i++)
            {
                GroundCraftOrder? o = service.Orders[i];
                if (o == null || !IsOrderForFacility(o, facility)) continue;
                count++;
                h += 34f;
                if (!string.IsNullOrEmpty(o.waitingReason)) h += 24f;
                if (!string.IsNullOrEmpty(o.failureReason)) h += 26f;
                if (o.IsMergedSource) h += 24f;
                if (!o.IsStack && o.workRequired > 0f) h += 34f;
                if (o.reuseApplied || !string.IsNullOrEmpty(o.reuseSummary)) h += 24f;
                if (service.State.FindTransportForOrder(o.orderId) != null) h += 48f;
                if (service.GetLaunchResult(o) != null) h += 100f;
                h += 40f;
            }
            if (count == 0) h += 30f;
            return h + 20f;
        }

        private static float EstimateRightHeight(GroundCraftService service, CompGroundCraftFacility facility, float width)
        {
            CraftDesignStore? store = CraftDesignStore.Instance;
            float h = 34f + 68f;
            if (store != null) h += store.AllDesigns.Count * 70f + 20f;
            Map? map = facility.parent?.Map;
            int facilities = 0;
            if (map != null)
            {
                facilities += service.GetFacilitiesOnMap(map, GroundFacilityRole.Foundry).Count;
                facilities += service.GetFacilitiesOnMap(map, GroundFacilityRole.FinalAssembly).Count;
                facilities += service.GetFacilitiesOnMap(map, GroundFacilityRole.LaunchPad).Count;
            }
            h += 34f + Mathf.Max(1, facilities) * 32f + 40f;
            RecoveredStageService? stageService = RecoveredStageService.Instance;
            if (stageService != null) h += 34f + Mathf.Max(1, stageService.Stages.Count) * 44f + 20f;
            return h + 20f;
        }

        // ── 左列：订单 ───────────────────────────────────────────────────

        private void DrawOrdersContent(ref float cy, float width, GroundCraftService service, CompGroundCraftFacility facility)
        {
            DrawWrapped(ref cy, 4f, width - 8f, "PF_GroundCraft_Orders".Translate(), Gold, 24f);
            bool any = false;
            // 用下标遍历：按钮动作可能追加整箭订单，仍能继续显示。
            for (int i = 0; i < service.Orders.Count; i++)
            {
                GroundCraftOrder? order = service.Orders[i];
                if (order == null || !IsOrderForFacility(order, facility)) continue;
                any = true;
                DrawOrder(ref cy, width, order, service, facility);
            }
            if (!any) DrawWrapped(ref cy, 8f, width - 12f, "PF_GroundCraft_NoOrders".Translate(), Dim, 22f);
        }

        private void DrawOrder(ref float cy, float width, GroundCraftOrder order, GroundCraftService service, CompGroundCraftFacility facility)
        {
            Color headColor = order.stage == GroundOrderStage.Failed ? Red
                : order.stage == GroundOrderStage.OrbitAchieved ? Green
                : order.stage == GroundOrderStage.Cancelled ? Dim
                : order.stage == GroundOrderStage.LaunchTriggered ? Cyan : White;
            string head = "PF_GroundCraft_OrderHead".Translate(order.orderId, RoleLabel(order.role), order.designName, StageLabel(order.stage));
            DrawWrapped(ref cy, 4f, width - 8f, head, headColor, 22f);

            if (order.IsMergedSource)
                DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_MergedInto".Translate(order.stackOrderId), Dim, RowH);
            if (order.paused)
                DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_PausedLine".Translate(), Warn, RowH);
            if (!order.IsStack && order.workRequired > 0f && !order.IsMergedSource)
            {
                string pct = order.WorkProgress01.ToString("P0", CultureInfo.InvariantCulture);
                DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_Work".Translate(order.workDone, order.workRequired, pct), Dim, RowH);
                Widgets.FillableBar(new Rect(12f, cy, Mathf.Max(40f, width - 26f), 8f), order.WorkProgress01, Widgets.BarFullTexHor, null, false);
                cy += 12f;
            }
            if (!string.IsNullOrEmpty(order.waitingReason) && order.stage != GroundOrderStage.Failed && order.stage != GroundOrderStage.Cancelled)
                DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_WaitingLine".Translate(order.waitingReason), Warn, RowH);
            if (!string.IsNullOrEmpty(order.failureReason))
                DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_FailureLine".Translate(order.failureReason, order.failureTarget), Red, RowH);
            if (order.reuseApplied)
                DrawWrapped(ref cy, 12f, width - 20f,
                    "PF_GroundCraft_ReuseLine".Translate(order.recoveredStageId, order.reuseReusedPartCount,
                        order.reuseMissingPartCount, order.reuseWorkSaved, order.workRequired), Cyan, RowH);
            else if (!string.IsNullOrEmpty(order.reuseSummary))
                DrawWrapped(ref cy, 12f, width - 20f, order.reuseSummary, Warn, RowH);

            GroundTransportState? tr = service.State.FindTransportForOrder(order.orderId);
            if (tr != null && tr.plan != null)
            {
                string dest = tr.destination == GroundTransportDestination.FinalAssembly
                    ? "PF_GroundCraft_DestinationAssembly".Translate()
                    : "PF_GroundCraft_DestinationLaunchPad".Translate();
                string line = "PF_GroundCraft_TransportLine".Translate(tr.transportId,
                    tr.plan.Current.x, tr.plan.Current.z, tr.plan.Goal.x, tr.plan.Goal.z,
                    tr.plan.Progress01.ToString("P0", CultureInfo.InvariantCulture), dest);
                DrawWrapped(ref cy, 12f, width - 20f, line, Cyan, RowH);
                if (tr.parked)
                    DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_TransportParked".Translate(), Dim, RowH);
            }

            GroundLaunchResult? result = service.GetLaunchResult(order);
            if (result != null)
            {
                if (result.trigger == GroundLaunchTriggerState.Rejected)
                    DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_LaunchTriggerRejected".Translate(result.triggerReason), Red, RowH);
                else
                    DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_LaunchTrigger".Translate(TriggerLabel(result.trigger), result.entityId, result.groupId),
                        result.trigger == GroundLaunchTriggerState.Triggered ? White : Dim, RowH);
                Color orbitColor = result.orbit == GroundOrbitState.Achieved ? Green
                    : result.orbit == GroundOrbitState.Failed ? Red : Dim;
                DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_LaunchOrbit".Translate(OrbitLabel(result.orbit), result.orbitEvidence), orbitColor, RowH);
                DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_LaunchPayload".Translate(PayloadLabel(result.payloadOperating), result.payloadEvidence), Dim, RowH);
                DrawWrapped(ref cy, 12f, width - 20f, "PF_GroundCraft_LaunchMap".Translate(result.mapNote), Faint, RowH);
            }

            var buttons = new List<ActionButton>();
            bool merged = order.IsMergedSource;
            bool terminal = order.stage == GroundOrderStage.Failed || order.stage == GroundOrderStage.Cancelled
                || order.stage == GroundOrderStage.OrbitAchieved;
            if (!merged && !terminal && order.stage != GroundOrderStage.LaunchTriggered)
            {
                if (order.paused)
                    buttons.Add(new ActionButton { label = "PF_GroundCraft_Resume".Translate(), action = () => DoResume(order) });
                else
                    buttons.Add(new ActionButton { label = "PF_GroundCraft_Pause".Translate(), action = () => DoPause(order) });
            }
            if (!merged && order.stage != GroundOrderStage.Cancelled && order.stage != GroundOrderStage.OrbitAchieved)
                buttons.Add(new ActionButton { label = "PF_GroundCraft_Cancel".Translate(), action = () => DoCancel(order) });
            if (!merged && (order.stage == GroundOrderStage.Failed || order.stage == GroundOrderStage.Cancelled))
                buttons.Add(new ActionButton { label = "PF_GroundCraft_Retry".Translate(), action = () => DoRetry(order) });
            if (!merged && order.stage == GroundOrderStage.AtAssembly)
                buttons.Add(new ActionButton { label = "PF_GroundCraft_Assemble".Translate(), action = () => DoAssemble(order) });
            if (order.IsStack && order.stage == GroundOrderStage.AtLaunchPad && facility.Role == GroundFacilityRole.LaunchPad)
                buttons.Add(new ActionButton { label = "PF_GroundCraft_Launch".Translate(), action = () => DoLaunch(order) });
            DrawActionButtons(ref cy, width, buttons);
            cy += 4f;
        }

        private void DoPause(GroundCraftOrder order)
        {
            GroundCraftService service = GroundCraftService.Require();
            bool ok = service.PauseOrder(order.orderId, out string why);
            SetMessage(ok ? "PF_GroundCraft_ActionDone".Translate() : why, !ok);
        }

        private void DoResume(GroundCraftOrder order)
        {
            GroundCraftService service = GroundCraftService.Require();
            bool ok = service.ResumeOrder(order.orderId, out string why);
            SetMessage(ok ? "PF_GroundCraft_ActionDone".Translate() : why, !ok);
        }

        private void DoCancel(GroundCraftOrder order)
        {
            GroundCraftService service = GroundCraftService.Require();
            bool ok = service.CancelOrder(order.orderId, out string why);
            SetMessage(ok ? "PF_GroundCraft_ActionDone".Translate() : why, !ok);
        }

        private void DoRetry(GroundCraftOrder order)
        {
            GroundCraftService service = GroundCraftService.Require();
            bool ok = service.RetryOrder(order.orderId, out string why);
            SetMessage(ok ? "PF_GroundCraft_ActionDone".Translate() : why, !ok);
        }

        private void DoAssemble(GroundCraftOrder order)
        {
            GroundCraftService service = GroundCraftService.Require();
            bool ok = service.RequestAssembly(order.orderId, out string why);
            SetMessage(ok ? "PF_GroundCraft_ActionDone".Translate() : why, !ok);
        }

        private void DoLaunch(GroundCraftOrder order)
        {
            GroundCraftService service = GroundCraftService.Require();
            bool ok = service.TriggerLaunch(order.orderId, out string why);
            SetMessage(ok ? "PF_GroundCraft_TriggerOk".Translate(order.orderId) : why, !ok);
        }

        // ── 右列：设计库 + 新建设计 + 同地图设施 ─────────────────────────

        private void DrawRightContent(ref float cy, float width, GroundCraftService service, CompGroundCraftFacility facility)
        {
            CraftDesignStore? store = CraftDesignStore.Instance;
            GroundFacilityInfo info = facility.DescribeFacility();
            DrawWrapped(ref cy, 4f, width - 8f, "PF_GroundCraft_Designs".Translate(), Gold, 24f);

            float half = Mathf.Max(100f, (width - 16f) * 0.5f);
            if (Widgets.ButtonText(new Rect(4f, cy, half, BtnH), "PF_GroundCraft_NewShipWithMap".Translate()))
                CreateAndOpenDesign(CraftKind.Ship, "PF_GroundCraft_NewShipName".Translate(), true);
            if (Widgets.ButtonText(new Rect(12f + half, cy, half, BtnH), "PF_GroundCraft_NewShipPure".Translate()))
                CreateAndOpenDesign(CraftKind.Ship, "PF_GroundCraft_NewShipPureName".Translate(), false);
            cy += BtnH + 4f;
            if (Widgets.ButtonText(new Rect(4f, cy, half, BtnH), "PF_GroundCraft_NewLauncher".Translate()))
                CreateAndOpenDesign(CraftKind.LaunchVehicle, "PF_GroundCraft_NewLauncherName".Translate(), false);
            if (Widgets.ButtonText(new Rect(12f + half, cy, half, BtnH), "PF_GroundCraft_NewPayload".Translate()))
                CreateAndOpenDesign(CraftKind.Payload, "PF_GroundCraft_NewPayloadName".Translate(), false);
            cy += BtnH + 8f;

            if (store == null)
            {
                DrawWrapped(ref cy, 8f, width - 12f, "PF_GroundCraft_NoDesigns".Translate(), Dim, RowH);
            }
            else
            {
                IReadOnlyList<CraftDesign> designs = store.AllDesigns;
                if (designs.Count == 0)
                    DrawWrapped(ref cy, 8f, width - 12f, "PF_GroundCraft_NoDesigns".Translate(), Dim, RowH);
                for (int i = 0; i < designs.Count; i++)
                {
                    CraftDesign? design = designs[i];
                    if (design == null) continue;
                    string kindLabel = RoleLabel(GroundCraftWork.RoleForKind(design.kind));
                    string mapText = design.hull != null && design.hull.hasMap
                        ? "PF_GroundCraft_HasMap".Translate(design.hull.mapWidth, design.hull.mapHeight)
                        : "PF_GroundCraft_NoMap".Translate();
                    string line = "PF_GroundCraft_DesignLine".Translate(design.name, kindLabel, design.revision, design.parts.Count, mapText);
                    DrawWrapped(ref cy, 4f, width - 10f, line, White, RowH);

                    bool groundKind = GroundCraftWork.IsGroundDesignKind(design.kind);
                    if (facility.Role == GroundFacilityRole.Foundry && groundKind)
                    {
                        bool standalone = GetStandalone(design);
                        Widgets.CheckboxLabeled(new Rect(6f, cy, 120f, BtnH), "PF_GroundCraft_Standalone".Translate(), ref standalone);
                        standaloneByDesign[design.designId] = standalone;
                        if (Widgets.ButtonText(new Rect(130f, cy + 2f, 84f, 24f), "PF_GroundCraft_Order".Translate()))
                        {
                            GroundCraftOrder? order = service.PlaceOrder(design, facility, standalone, out string err);
                            if (order != null)
                                SetMessage("PF_GroundCraft_OrderOk".Translate(order.orderId, RoleLabel(order.role), order.designName), false);
                            else SetMessage(err, true);
                        }
                        int nextX = 218;
                        if (design.kind == CraftKind.LaunchVehicle)
                        {
                            if (Widgets.ButtonText(new Rect(218f, cy + 2f, 104f, 24f), "PF_GroundCraft_ReuseOrder".Translate()))
                                DoReuseOrder(service, design, facility, standalone);
                            nextX = 326;
                        }
                        if (Widgets.ButtonText(new Rect(nextX, cy + 2f, 82f, 24f), "PF_GroundCraft_OpenDesigner".Translate()))
                            OpenDesignerFor(store.GetCopy(design.designId) ?? design);
                        // S01：带图船/站/载人飞船要求船坞能力；普通 Foundry 缺能力时在行内先说明原因（下单也会被拒）。
                        CraftCapabilities required = GroundManufacturingGate.RequiredCapabilities(design,
                            GroundRocketAdapter.DefaultOptions().PartLookup);
                        if (required != CraftCapabilities.None)
                        {
                            bool satisfied = (info.capabilities & required) == required;
                            DrawWrapped(ref cy, 130f, width - 136f,
                                satisfied ? "PF_GroundCraft_RequiresShipyard".Translate()
                                    : "PF_GroundCraft_MissingShipyard".Translate(), satisfied ? Cyan : Warn, RowH);
                        }
                        cy += 30f;
                    }
                    else
                    {
                        if (Widgets.ButtonText(new Rect(6f, cy + 2f, 96f, 24f), "PF_GroundCraft_OpenDesigner".Translate()))
                            OpenDesignerFor(store.GetCopy(design.designId) ?? design);
                        cy += 30f;
                    }
                }
            }

            cy += 6f;
            DrawWrapped(ref cy, 4f, width - 8f, "PF_GroundCraft_OtherFacilities".Translate(), Gold, 24f);
            Map? map = facility.parent?.Map;
            bool any = false;
            GroundFacilityRole[] roles = { GroundFacilityRole.Foundry, GroundFacilityRole.FinalAssembly, GroundFacilityRole.LaunchPad };
            for (int r = 0; r < roles.Length; r++)
            {
                List<CompGroundCraftFacility> list = service.GetFacilitiesOnMap(map, roles[r]);
                for (int i = 0; i < list.Count; i++)
                {
                    CompGroundCraftFacility comp = list[i];
                    if (comp == null || ReferenceEquals(comp, facility)) continue;
                    any = true;
                    string label = "PF_GroundCraft_OpenFacility".Translate(FacilityRoleLabel(roles[r]), comp.Label, comp.FacilityId);
                    if (Widgets.ButtonText(new Rect(4f, cy, Mathf.Max(120f, width - 12f), BtnH), label))
                        GroundCraftWindowLauncher.Open(comp);
                    cy += BtnH + 2f;
                }
            }
            if (!any) DrawWrapped(ref cy, 8f, width - 12f, "PF_GroundCraft_NoOtherFacilities".Translate(), Dim, RowH);

            cy += 6f;
            DrawWrapped(ref cy, 4f, width - 8f, "PF_GroundCraft_RecoveredStages".Translate(), Gold, 24f);
            RecoveredStageService? recovered = RecoveredStageService.Instance;
            if (recovered == null || recovered.Stages.Count == 0)
            {
                DrawWrapped(ref cy, 8f, width - 12f, "PF_GroundCraft_NoRecoveredStages".Translate(), Dim, RowH);
            }
            else
            {
                for (int i = 0; i < recovered.Stages.Count; i++)
                {
                    RecoveredStageRecord? stage = recovered.Stages[i];
                    if (stage == null) continue;
                    Color stageColor = stage.status == RecoveredStageStatus.Available ? Green
                        : stage.status == RecoveredStageStatus.Reserved ? Warn : Dim;
                    DrawWrapped(ref cy, 4f, width - 10f, RecoveredStageCore.Describe(stage), stageColor, RowH);
                    cy += 4f;
                }
                DrawWrapped(ref cy, 8f, width - 12f, "PF_GroundCraft_ReuseHint".Translate(), Faint, RowH);
            }

            cy += 6f;
            DrawWrapped(ref cy, 4f, width - 8f, "PF_GroundCraft_DirectRocketHint".Translate(), Faint, RowH);
        }

        /// <summary>S04：在回收一级里找第一个与目标型号整级兼容的可用件下单；无兼容件时给出不兼容原因。</summary>
        private void DoReuseOrder(GroundCraftService service, CraftDesign design, CompGroundCraftFacility foundry, bool standalone)
        {
            RecoveredStageService? stages = RecoveredStageService.Instance;
            if (stages == null || stages.Stages.Count == 0)
            {
                SetMessage("PF_GroundCraft_NoRecoveredStages".Translate(), true);
                return;
            }
            RecoveredStageRecord? chosen = null;
            string lastReason = "";
            for (int i = 0; i < stages.Stages.Count; i++)
            {
                RecoveredStageRecord? stage = stages.Stages[i];
                if (stage == null || !stage.IsAvailable) continue;
                RecoveredStageQuote quote = service.QuoteReuse(stage.stageId, design);
                if (quote.compatible && quote.usable) { chosen = stage; break; }
                if (string.IsNullOrEmpty(lastReason)) lastReason = quote.reason;
            }
            if (chosen == null)
            {
                SetMessage("PF_GroundCraft_ReuseIncompatible".Translate(
                    string.IsNullOrEmpty(lastReason) ? "没有可用的回收一级" : lastReason), true);
                return;
            }
            GroundCraftOrder? order = service.PlaceReuseOrder(design, foundry, chosen.stageId, standalone, out string error);
            if (order == null)
            {
                SetMessage(error, true);
                return;
            }
            SetMessage("PF_GroundCraft_ReuseOk".Translate(order.orderId, chosen.stageId,
                order.reuseReusedPartCount, order.reuseMissingPartCount, order.workRequired), false);
        }

        private bool GetStandalone(CraftDesign design)
        {
            if (design == null) return false;
            if (standaloneByDesign.TryGetValue(design.designId, out bool v)) return v;
            // 默认：载荷按单件总装；飞船/运载器默认等待配套件（可在窗口勾选单件总装）。
            return design.kind == CraftKind.Payload;
        }

        private void CreateAndOpenDesign(CraftKind kind, string name, bool hasMap)
        {
            CraftDesignStore store = CraftDesignStore.Require();
            int mw = hasMap ? 30 : 0;
            int mh = hasMap ? 30 : 0;
            CraftDesign draft = store.CreateDraft(kind, name, mw, mh, hasMap);
            OpenDesignerFor(draft);
        }

        private void OpenDesignerFor(CraftDesign design)
        {
            if (design == null) return;
            // 设计器由 designer 工作项提供：Open 只建窗口，不自动入栈。
            Window_ShipDesigner window = ShipDesignerLauncher.Open(design, saved =>
            {
                if (saved == null) return;
                SetMessage("PF_GroundCraft_DesignSaved".Translate(saved.name, saved.revision, saved.parts.Count), false);
            });
            Find.WindowStack.Add(window);
        }

        // ── 文案（Keyed 中英同步）────────────────────────────────────────

        private static string RoleLabel(GroundCraftRole role) => role switch
        {
            GroundCraftRole.Ship => "PF_GroundCraft_Role_Ship".Translate(),
            GroundCraftRole.LaunchVehicle => "PF_GroundCraft_Role_LaunchVehicle".Translate(),
            GroundCraftRole.Payload => "PF_GroundCraft_Role_Payload".Translate(),
            GroundCraftRole.RocketStack => "PF_GroundCraft_Role_RocketStack".Translate(),
            _ => "PF_GroundCraft_Role_Unknown".Translate()
        };

        private static string FacilityRoleLabel(GroundFacilityRole role) => role switch
        {
            GroundFacilityRole.Foundry => "PF_GroundCraft_FacilityRole_Foundry".Translate(),
            GroundFacilityRole.FinalAssembly => "PF_GroundCraft_FacilityRole_FinalAssembly".Translate(),
            GroundFacilityRole.LaunchPad => "PF_GroundCraft_FacilityRole_LaunchPad".Translate(),
            _ => "PF_GroundCraft_Role_Unknown".Translate()
        };

        private static string StageLabel(GroundOrderStage stage) => stage switch
        {
            GroundOrderStage.Design => "PF_GroundCraft_Stage_Design".Translate(),
            GroundOrderStage.Manufacturing => "PF_GroundCraft_Stage_Manufacturing".Translate(),
            GroundOrderStage.AwaitingTransport => "PF_GroundCraft_Stage_AwaitingTransport".Translate(),
            GroundOrderStage.TransportingToAssembly => "PF_GroundCraft_Stage_TransportingToAssembly".Translate(),
            GroundOrderStage.AtAssembly => "PF_GroundCraft_Stage_AtAssembly".Translate(),
            GroundOrderStage.AssemblyComplete => "PF_GroundCraft_Stage_AssemblyComplete".Translate(),
            GroundOrderStage.TransportingToLaunchPad => "PF_GroundCraft_Stage_TransportingToLaunchPad".Translate(),
            GroundOrderStage.AtLaunchPad => "PF_GroundCraft_Stage_AtLaunchPad".Translate(),
            GroundOrderStage.LaunchTriggered => "PF_GroundCraft_Stage_LaunchTriggered".Translate(),
            GroundOrderStage.OrbitAchieved => "PF_GroundCraft_Stage_OrbitAchieved".Translate(),
            GroundOrderStage.Failed => "PF_GroundCraft_Stage_Failed".Translate(),
            GroundOrderStage.Cancelled => "PF_GroundCraft_Stage_Cancelled".Translate(),
            _ => "PF_GroundCraft_Role_Unknown".Translate()
        };

        private static string TriggerLabel(GroundLaunchTriggerState trigger) => trigger switch
        {
            GroundLaunchTriggerState.NotTriggered => "PF_GroundCraft_Trigger_NotTriggered".Translate(),
            GroundLaunchTriggerState.Triggered => "PF_GroundCraft_Trigger_Triggered".Translate(),
            GroundLaunchTriggerState.Rejected => "PF_GroundCraft_Trigger_Rejected".Translate(),
            _ => "PF_GroundCraft_Trigger_NotTriggered".Translate()
        };

        private static string OrbitLabel(GroundOrbitState orbit) => orbit switch
        {
            GroundOrbitState.Unknown => "PF_GroundCraft_Orbit_Unknown".Translate(),
            GroundOrbitState.Pending => "PF_GroundCraft_Orbit_Pending".Translate(),
            GroundOrbitState.Achieved => "PF_GroundCraft_Orbit_Achieved".Translate(),
            GroundOrbitState.Failed => "PF_GroundCraft_Orbit_Failed".Translate(),
            _ => "PF_GroundCraft_Orbit_Unknown".Translate()
        };

        private static string PayloadLabel(GroundPayloadOperatingState payload) => payload switch
        {
            GroundPayloadOperatingState.Unknown => "PF_GroundCraft_Payload_Unknown".Translate(),
            GroundPayloadOperatingState.Reported => "PF_GroundCraft_Payload_Reported".Translate(),
            GroundPayloadOperatingState.Verified => "PF_GroundCraft_Payload_Verified".Translate(),
            GroundPayloadOperatingState.NotOperating => "PF_GroundCraft_Payload_NotOperating".Translate(),
            _ => "PF_GroundCraft_Payload_Unknown".Translate()
        };
    }
}
