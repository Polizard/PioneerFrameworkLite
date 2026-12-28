using System;
using System.Collections.Generic;

namespace NFexp.Payload
{
    /// <summary>
    /// 候选载荷物品的纯数据投影（不依赖 Verse/Unity；由 CompPayloadManifest 从地图 Thing 映射）。
    /// 把“从候选物品里选最近可用件”的判定与运行时隔离，便于纯测试与复用。
    /// </summary>
    public readonly struct PayloadSearchCandidate
    {
        public readonly int ThingId;
        public readonly int X;
        public readonly int Z;
        public readonly string DefName;
        public readonly bool Spawned;
        public readonly bool Destroyed;
        public readonly bool Forbidden;
        public readonly bool HasHoldingOwner;
        public readonly int StackCount;

        public PayloadSearchCandidate(int thingId, int x, int z, string? defName, bool spawned, bool destroyed,
            bool forbidden, bool hasHoldingOwner, int stackCount)
        {
            ThingId = thingId;
            X = x;
            Z = z;
            DefName = defName ?? "";
            Spawned = spawned;
            Destroyed = destroyed;
            Forbidden = forbidden;
            HasHoldingOwner = hasHoldingOwner;
            StackCount = stackCount;
        }
    }

    /// <summary>附近载荷搜索查询：中心格 + 半径 + 目标 defName + 是否尊重玩家禁用标记。</summary>
    public sealed class PayloadSearchQuery
    {
        public int CenterX;
        public int CenterZ;
        public float Radius = PayloadSearchRules.DefaultPadSearchRadius;
        public string DefName = "";
        /// <summary>
        /// true = 跳过 IsForbidden 的物品；默认 false。
        /// “装载/准备并发射”是玩家显式动作：玩家禁用某件物品不应导致旁边装不上。
        /// </summary>
        public bool RespectForbidden;
    }

    /// <summary>附近载荷搜索的纯结果（选中件 + 计数明细 + 可读失败原因）。</summary>
    public sealed class PayloadSearchResult
    {
        public bool Found;
        public PayloadSearchCandidate Selected;
        /// <summary>参与判定的候选总数（含其它类型）。</summary>
        public int ConsideredCount;
        /// <summary>半径内、类型匹配、已生成、未毁、有堆叠的件数（先不看容器/禁用）。</summary>
        public int MatchingInRadius;
        /// <summary>上述匹配件中最终可用的件数（未持有，且在 RespectForbidden 时未禁用）。</summary>
        public int EligibleInRadius;
        /// <summary>上述匹配件中在其它容器内（holdingOwner 非空）的件数。</summary>
        public int HeldInRadius;
        /// <summary>上述匹配件中未持有但被玩家禁用的件数。</summary>
        public int ForbiddenInRadius;
        /// <summary>半径内其它类型任务载荷的件数（仅用于诊断，绝不被选作本次载荷）。</summary>
        public int OtherPayloadInRadius;
        public string FailureReason = "";
    }

    /// <summary>
    /// 附近载荷筛选纯规则（无 Verse/Unity）：
    /// · 只看半径内、已生成、未毁、stackCount&gt;0 的同 defName 物品；
    /// · holdingOwner 非空（在其它容器/清单）一律跳过，保留唯一归属；
    /// · Forbidden 默认忽略（RespectForbidden=false 时仍可选）；RespectForbidden=true 时跳过并计入原因；
    /// · 多件取欧氏距离最近；同距按 ThingId 升序稳定（与输入顺序无关）；
    /// · 错误类型不选，但会把半径内其它任务载荷数量写进失败原因，便于玩家排查。
    /// </summary>
    public static class PayloadSearchRules
    {
        /// <summary>工位附近搜索默认半径（格）：覆盖 5x5/7x7 工位占用矩形及四周放置区。</summary>
        public const float DefaultPadSearchRadius = 30f;

        public static PayloadSearchResult SelectNearest(IReadOnlyList<PayloadSearchCandidate>? candidates, PayloadSearchQuery? query)
        {
            var result = new PayloadSearchResult();
            if (query == null) { result.FailureReason = "搜索查询为空。"; return result; }
            string defName = query.DefName ?? "";
            if (string.IsNullOrWhiteSpace(defName)) { result.FailureReason = "未指定要查找的载荷 defName。"; return result; }
            if (float.IsNaN(query.Radius) || float.IsInfinity(query.Radius) || query.Radius < 0f)
            {
                result.FailureReason = $"搜索半径无效（{query.Radius}）；需为有限非负数。";
                return result;
            }
            double r2 = (double)query.Radius * query.Radius;
            long bestDist2 = long.MaxValue;
            int bestThingId = int.MaxValue;
            int count = candidates?.Count ?? 0;
            for (int i = 0; i < count; i++)
            {
                PayloadSearchCandidate c = candidates![i];
                result.ConsideredCount++;
                string cDef = c.DefName ?? "";
                bool sameDef = string.Equals(cDef, defName, StringComparison.Ordinal);
                long dx = (long)c.X - query.CenterX;
                long dz = (long)c.Z - query.CenterZ;
                long dist2 = dx * dx + dz * dz;
                bool inRadius = dist2 <= r2;
                bool alive = c.Spawned && !c.Destroyed && c.StackCount > 0;
                if (!sameDef)
                {
                    // 错误类型不选；只记录其它任务载荷（普通物资不污染原因）。
                    if (alive && inRadius && PayloadCatalog.IsAllowed(cDef)) result.OtherPayloadInRadius++;
                    continue;
                }
                if (!alive || !inRadius) continue;
                result.MatchingInRadius++;
                if (c.HasHoldingOwner) { result.HeldInRadius++; continue; }
                if (c.Forbidden)
                {
                    result.ForbiddenInRadius++;
                    if (query.RespectForbidden) continue;
                }
                result.EligibleInRadius++;
                if (!result.Found || dist2 < bestDist2 || (dist2 == bestDist2 && c.ThingId < bestThingId))
                {
                    result.Found = true;
                    result.Selected = c;
                    bestDist2 = dist2;
                    bestThingId = c.ThingId;
                }
            }
            if (!result.Found) result.FailureReason = DescribeFailure(query, result);
            return result;
        }

        public static string DescribeFailure(PayloadSearchQuery query, PayloadSearchResult result)
        {
            if (query == null) return "搜索查询为空。";
            string defName = query.DefName ?? "";
            string display = PayloadCatalog.DisplayName(defName);
            string label = string.IsNullOrEmpty(display) || display == defName ? defName : $"{defName}（{display}）";
            if (result.MatchingInRadius == 0)
            {
                string other = result.OtherPayloadInRadius > 0
                    ? $"；半径内另有其它类型载荷 {result.OtherPayloadInRadius} 件（不会被选作本任务载荷）"
                    : "";
                return $"半径 {query.Radius:0.#} 格内（中心 ({query.CenterX},{query.CenterZ})）未找到 {label}{other}；需已制作并放在地图上。";
            }
            string prefix = $"半径 {query.Radius:0.#} 格内找到 {result.MatchingInRadius} 件 {label}，但";
            if (result.HeldInRadius > 0 && result.ForbiddenInRadius > 0)
                return prefix + $"均在其它容器/已被禁用（在其它容器中 {result.HeldInRadius} 件、被玩家禁用 {result.ForbiddenInRadius} 件）。";
            if (result.HeldInRadius > 0)
                return prefix + $"均在其它容器中（holdingOwner 非空，同一物品只能归一个容器；共 {result.HeldInRadius} 件）。";
            if (result.ForbiddenInRadius > 0)
                return prefix + $"均已被玩家禁用（IsForbidden；共 {result.ForbiddenInRadius} 件）。";
            return prefix + "均不可用。";
        }
    }
}
