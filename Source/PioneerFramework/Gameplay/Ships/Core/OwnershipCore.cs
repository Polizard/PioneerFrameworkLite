using System;

namespace PioneerFramework.Ships
{
    /// <summary>自动归属判定输入。由运行时事件填充；规则本身是纯函数。</summary>
    public sealed class OwnershipQuery
    {
        public OwnershipSituation situation;
        public bool isSpaceMap;

        /// <summary>本次目标格是否为可归属甲板地形（原版普通地板/专用甲板）。</summary>
        public bool isDeck;
        public bool wasDeck;

        /// <summary>当前归属。</summary>
        public OwnershipTarget current = OwnershipTarget.None;

        public bool inShipyardBuildRegion;
        public bool shipyardStarted;

        /// <summary>该格是否存在已记录目标舰船的新船甲板订单（蓝图/框架待完工）。</summary>
        public bool pendingShipOrder;

        public bool isShipyardFacilityCell;
        public bool isShipyardAccessCell;

        /// <summary>该格是否位于空间站自身结构/施工通道等按用途自动识别为站体的建筑占格内。</summary>
        public bool isStationStructureCell;

        public bool blueprintTargetsDeck;

        /// <summary>施工范围/区域调整/暂停/接触/通道接通等只读事件：禁止改写既有归属。</summary>
        public bool readOnlyContext;
    }

    /// <summary>自动归属判定结果：归属、是否改变、是否清除待完工记录、原因。</summary>
    public readonly struct OwnershipDecision
    {
        public readonly OwnershipTarget target;
        public readonly bool changed;
        public readonly bool clearPending;
        public readonly string reason;

        public OwnershipDecision(OwnershipTarget target, bool changed, string reason, bool clearPending = false)
        {
            this.target = target;
            this.changed = changed;
            this.reason = reason;
            this.clearPending = clearPending;
        }

        public static OwnershipDecision Keep(OwnershipTarget current, string reason)
            => new(current, false, reason);
    }

    /// <summary>
    /// 甲板自动归属规则（交接稿 §3.1）。核心不变量：
    /// · 玩家不涂区域/不选归属；归属只由“甲板完工/蓝图订单/设施占格”这些事件推进；
    /// · 已有归属不因船坞区扩大、暂停、接触、连通而改写；
    /// · 取消蓝图/框架只清待完工记录，不产生幽灵格；拆除甲板才移除对应格；
    /// · 设施/施工通道/站体结构永远是空间站，不能被船体订单吞并。
    /// </summary>
    public static class CraftOwnershipRules
    {
        public static OwnershipDecision Decide(OwnershipQuery q)
        {
            if (q == null) return new OwnershipDecision(OwnershipTarget.None, false, "无上下文");
            if (!q.isSpaceMap) return OwnershipDecision.Keep(q.current, "非太空/站内地图，不做舰船归属");

            // 只读操作（区域调整、暂停、船体接触、通道接通）绝不改写已有归属。
            if (q.readOnlyContext || q.situation == OwnershipSituation.RegionChanged ||
                q.situation == OwnershipSituation.PauseOrResume ||
                q.situation == OwnershipSituation.ConnectivityChanged)
                return OwnershipDecision.Keep(q.current, "区域/暂停/接触/连通不改写既有归属");

            if (q.isShipyardFacilityCell || q.isShipyardAccessCell || q.isStationStructureCell)
            {
                if (q.current == OwnershipTarget.Station)
                    return OwnershipDecision.Keep(OwnershipTarget.Station, "站体设施/通道/附属平台归站");
                return new OwnershipDecision(OwnershipTarget.Station, true, "站体设施/通道/附属平台归站");
            }

            switch (q.situation)
            {
                case OwnershipSituation.StationInitialize:
                    if (q.isDeck)
                    {
                        if (q.current == OwnershipTarget.Station)
                            return OwnershipDecision.Keep(OwnershipTarget.Station, "初始化：既有站板归站");
                        return new OwnershipDecision(OwnershipTarget.Station, true, "初始化：既有站板归站");
                    }
                    return OwnershipDecision.Keep(q.current, "初始化：非甲板不改归属");

                case OwnershipSituation.FacilityPlaced:
                    if (q.current == OwnershipTarget.Station)
                        return OwnershipDecision.Keep(OwnershipTarget.Station, "设施落格归站");
                    return new OwnershipDecision(OwnershipTarget.Station, true, "设施落格归站");

                case OwnershipSituation.BlueprintCancelled:
                case OwnershipSituation.FrameCancelled:
                    // 仅清待完工记录；不改变已有归属，也不产生幽灵格。
                    return new OwnershipDecision(q.current, false, "取消订单：仅清待完工记录", clearPending: true);

                case OwnershipSituation.BlueprintPlaced:
                    if (!q.blueprintTargetsDeck)
                        return OwnershipDecision.Keep(q.current, "非甲板蓝图不改变甲板归属");
                    if (q.current != OwnershipTarget.None)
                        return OwnershipDecision.Keep(q.current, "已有归属保持，不由蓝图改写");
                    if (q.shipyardStarted && q.inShipyardBuildRegion)
                        return new OwnershipDecision(OwnershipTarget.Craft, false, "造船区域内新甲板订单：记录目标舰船（待完工归属）", clearPending: false);
                    return new OwnershipDecision(OwnershipTarget.None, false, "建造区域外/未开工：站板订单（完工归站）");

                case OwnershipSituation.TerrainChanged:
                    if (q.isDeck)
                    {
                        if (q.current != OwnershipTarget.None)
                        {
                            // T7：既有甲板不因后续船坞订单/扩区/维修改属；陈旧待建记录只清记录。
                            return new OwnershipDecision(q.current, false,
                                "维修/替换甲板延续原属（待完工记录不覆盖既有归属）",
                                clearPending: q.pendingShipOrder);
                        }
                        if (q.pendingShipOrder && q.shipyardStarted && q.inShipyardBuildRegion)
                            return new OwnershipDecision(OwnershipTarget.Craft, true, "新船甲板完工：归目标舰船");
                        return new OwnershipDecision(OwnershipTarget.Station, q.current != OwnershipTarget.Station,
                            "普通甲板完工：归空间站");
                    }
                    // 非甲板：
                    if (q.wasDeck && q.current == OwnershipTarget.Craft)
                        return new OwnershipDecision(OwnershipTarget.None, true, "拆除舰船甲板：移除对应归属格");
                    if (q.wasDeck && q.current == OwnershipTarget.Station)
                        return new OwnershipDecision(OwnershipTarget.None, true, "拆除站板：移除对应归属格");
                    return OwnershipDecision.Keep(q.current, "非甲板地形不改归属");

                case OwnershipSituation.CellRemoved:
                    if (q.current == OwnershipTarget.None)
                        return OwnershipDecision.Keep(OwnershipTarget.None, "无归属可移除");
                    return new OwnershipDecision(OwnershipTarget.None, true, "移除归属格");

                default:
                    return OwnershipDecision.Keep(q.current, "未处理事件不改归属");
            }
        }
    }
}
