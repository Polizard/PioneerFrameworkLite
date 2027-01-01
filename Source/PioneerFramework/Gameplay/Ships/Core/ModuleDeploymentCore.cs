using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PioneerFramework.Ships
{
    /// <summary>预制模块类别：核心舱（建立独立地图）或扩建舱段（在宿主图上在轨组装）。</summary>
    public enum CraftModuleCategory
    {
        Core = 0,
        Expansion = 1
    }

    /// <summary>模块部署结果代码（字符串便于日志/UI/测试钉住；失败必须给出可读原因）。</summary>
    public static class ModuleDeploymentCodes
    {
        public const string Ok = "ok";
        public const string InvalidRequest = "invalid-request";
        public const string ModuleDefMissing = "module-def-missing";
        public const string CraftMissing = "craft-missing";
        public const string CraftNotOperational = "craft-not-operational";
        public const string CraftHasMap = "craft-has-map";
        public const string AlreadyDeployed = "already-deployed";
        public const string CategoryMismatch = "category-mismatch";
        public const string LayoutInvalid = "layout-invalid";
        public const string PayloadHasOccupants = "payload-has-occupants";
        public const string ConditionNotMet = "condition-not-met";
        public const string RuleRejected = "rule-rejected";
        public const string MapSizeInvalid = "map-size-invalid";
        public const string NoSpace = "no-space";
        public const string WorldUnavailable = "world-unavailable";
        public const string Failed = "failed";
    }

    /// <summary>
    /// 预制模块声明（纯数据）。运行时由 <c>CraftModuleDef</c>（Verse Def）适配进来，纯测试可直接构造。
    /// 只声明“布局 + 条件 + 部署方式”；不把 IndependentMapHabitat/Shipyard 等能力写死到船籍：
    /// 部署后能力由真实建筑/设备（CompCraftCapabilitySource）与已装 Part 提供，拆除即失去。
    /// </summary>
    public sealed class CraftModuleSpec
    {
        public string defName = "";
        public string label = "";
        public string description = "";
        public CraftModuleCategory category = CraftModuleCategory.Core;

        /// <summary>部署布局（甲板格/屋顶/建筑/外部 Part）；部署前不生成地图。</summary>
        public CraftLayoutSnapshot layout = new();

        /// <summary>模块声明的乘员容量（部署前无图载人艇/核心舱载荷可走运输舱式容纳）。</summary>
        public float crewCapacity;

        /// <summary>模块载荷级燃料容量（kg；0 = 无）。仅无图载荷阶段使用；部署后以真实储罐/已装件为准。</summary>
        public float fuelCapacityKg;
        public string propellantDefName = "";

        /// <summary>默认规则：宿主必须具备的能力标签（逗号/空白分隔，按 CraftCapabilityRules 解析）。</summary>
        public List<string> requiredHostCapabilities = new();

        /// <summary>默认规则：宿主地图上必须真实存在这些 DefName 的建筑/设备（拆除后部署被拒绝）。</summary>
        public List<string> requiredFacilityDefNames = new();

        /// <summary>默认规则：扩建是否要求宿主已有“已部署的核心舱/居住能力”。</summary>
        public bool requiresHostCore;

        /// <summary>默认规则：扩建对宿主地图尺寸的技术下限（0 = 不要求）。</summary>
        public int minHostMapWidth;
        public int minHostMapHeight;

        /// <summary>部署方式（子模组可声明）：核心默认 independent_map，扩建默认 in_place_attach；未知方式默认拒绝。</summary>
        public string deploymentMethod = "";

        /// <summary>核心部署后的船籍分类（默认 Station；仅用于检索/显示，不用于能力推断）。</summary>
        public CraftKind resultKind = CraftKind.Station;

        public List<string> notes = new();
    }

    /// <summary>一次部署规则/条件评估结果。allowed=false 时 reasons 给出全部具体原因（不抛给玩家）。</summary>
    public sealed class ModuleDeploymentDecision
    {
        public bool allowed;
        public string code = ModuleDeploymentCodes.Ok;
        public string message = "";
        public List<string> reasons = new();

        public static ModuleDeploymentDecision Allow(string message = "")
            => new() { allowed = true, code = ModuleDeploymentCodes.Ok, message = message ?? "" };

        public static ModuleDeploymentDecision Reject(string code, string reason)
        {
            var d = new ModuleDeploymentDecision { allowed = false, code = string.IsNullOrEmpty(code) ? ModuleDeploymentCodes.Failed : code };
            if (!string.IsNullOrWhiteSpace(reason)) d.reasons.Add(reason!);
            d.message = d.reasons.Count > 0 ? string.Join("；", d.reasons) : "条件不满足。";
            return d;
        }

        public ModuleDeploymentDecision AddReason(string code, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) return this;
            allowed = false;
            if (string.IsNullOrEmpty(this.code) || this.code == ModuleDeploymentCodes.Ok) this.code = string.IsNullOrEmpty(code) ? ModuleDeploymentCodes.Failed : code;
            reasons.Add(reason!);
            message = string.Join("；", reasons);
            return this;
        }
    }

    /// <summary>
    /// 模块部署规则上下文（纯快照）。运行时从 CraftRegistry/能力服务/地图扫描填充；
    /// 子模组规则只读它来判定（能力、实际设施 DefName、宿主地图尺寸、载荷乘员数等），不直接访问地图。
    /// </summary>
    public sealed class ModuleDeploymentContext
    {
        public CraftModuleCategory category;
        public string moduleDefName = "";
        public CraftModuleSpec? spec;
        /// <summary>本次实际使用的布局快照（请求覆盖 / 载荷记录 / 模块 Def）。</summary>
        public CraftLayoutSnapshot? layout;

        public int craftId = -1;
        public bool craftExists;
        public bool craftOperational;
        public bool craftHasMap;
        public CraftState craftState = CraftState.Designing;
        public CraftCapabilities craftCapabilities;
        public bool craftPayloadBound;
        public bool craftAlreadyDeployed;
        /// <summary>船籍/玩家的稳定阵营 ID（-1 = 未知）；供子模组规则判定控制权，不直接访问 Verse。</summary>
        public int craftFactionId = -1;
        public int playerFactionId = -1;
        public float payloadCrewCapacity;
        public int payloadOccupantCount;

        public int hostCraftId = -1;
        public bool hostExists;
        public bool hostOperational;
        public bool hostHasMap;
        public int hostMapId = -1;
        public CraftCapabilities hostCapabilities;
        public bool hostHasDeployedCore;
        public int hostMapWidth;
        public int hostMapHeight;
        public List<string> hostFacilityDefNames = new();

        public List<string> notes = new();
    }

    /// <summary>
    /// 子模组部署规则扩展点：可拒绝并给出条件原因；允许时也可补充说明。
    /// 默认规则（Def 声明）总会先执行；本扩展点用于“子模组决定部署条件/方式”。
    /// </summary>
    public interface ICraftModuleDeploymentRule
    {
        string Id { get; }
        ModuleDeploymentDecision Evaluate(ModuleDeploymentContext context);
    }

    /// <summary>部署规则注册表（按 Id 稳定排序；测试/重载必须清理）。</summary>
    public static class ModuleDeploymentRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, ICraftModuleDeploymentRule> rules = new(StringComparer.Ordinal);

        public static IReadOnlyList<ICraftModuleDeploymentRule> Rules
        {
            get
            {
                lock (sync)
                {
                    var list = new List<ICraftModuleDeploymentRule>(rules.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                    return list;
                }
            }
        }

        public static bool Register(ICraftModuleDeploymentRule rule, out string error)
        {
            error = "";
            if (rule == null) { error = "部署规则不能为空。"; return false; }
            string id = rule.Id ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "部署规则必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                if (rules.ContainsKey(id)) { error = $"部署规则 Id `{id}` 已注册。"; return false; }
                rules[id] = rule;
            }
            return true;
        }

        public static bool Unregister(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return rules.Remove(id!);
        }

        public static void Clear()
        {
            lock (sync) rules.Clear();
        }

        public static ICraftModuleDeploymentRule? Find(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (sync) return rules.TryGetValue(id!, out ICraftModuleDeploymentRule? rule) ? rule : null;
        }
    }

    /// <summary>模块部署纯规则：布局校验、核心地图尺寸/原点、扩建空位搜索、默认+注册规则评估。
    /// 不含地图生成/Thing 生成（运行时 CraftDeploymentService 负责）。</summary>
    public static class ModuleDeploymentRules
    {
        /// <summary>与 StationCreationService 的技术边界保持一致（纯核不引用 Verse，故在此重述常量）。</summary>
        public const int MinMapSide = 20;
        public const int MaxMapSide = 250;
        public const int DefaultMargin = 4;
        public const int DefaultExpansionMargin = 1;
        public const string DeploymentMethodIndependentMap = "independent_map";
        public const string DeploymentMethodInPlaceAttach = "in_place_attach";

        /// <summary>布局自身合法性：非空甲板、坐标非负、建筑不重叠且 DefName 非空、Part Id 唯一。
        /// 不检查 Def 是否存在（纯核看不到 DefDatabase）；运行时在 PreflightLayout 再查实际 Def 与占地。</summary>
        public static ModuleDeploymentDecision ValidateLayout(CraftLayoutSnapshot? layout)
        {
            var decision = new ModuleDeploymentDecision { allowed = true, code = ModuleDeploymentCodes.Ok };
            if (layout == null) return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.LayoutInvalid, "缺少布局快照。");
            if (layout.cells == null || layout.cells.Count == 0)
                return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.LayoutInvalid, "布局没有任何甲板格（cells），无法生成真实甲板。");

            var deck = new HashSet<(int x, int z)>();
            int width = layout.width > 0 ? layout.width : layout.EffectiveWidth;
            int height = layout.height > 0 ? layout.height : layout.EffectiveHeight;
            foreach (CraftLayoutCell? cell in layout.cells)
            {
                if (cell == null) { decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, "布局甲板格存在空项。"); continue; }
                if (cell.x < 0 || cell.z < 0)
                {
                    decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, $"甲板格坐标不能为负：({cell.x},{cell.z})。");
                    continue;
                }
                if (cell.x >= width || cell.z >= height)
                {
                    decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, $"甲板格 ({cell.x},{cell.z}) 超出布局声明范围 {width}×{height}。");
                    continue;
                }
                if (!deck.Add((cell.x, cell.z)))
                    decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, $"甲板格重复：({cell.x},{cell.z})。");
            }

            var buildingCells = new HashSet<(int x, int z)>();
            if (layout.buildings != null)
            {
                foreach (CraftLayoutBuilding? b in layout.buildings)
                {
                    if (b == null) { decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, "布局建筑存在空项。"); continue; }
                    if (string.IsNullOrWhiteSpace(b.defName))
                    {
                        decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, $"建筑坐标 ({b.x},{b.z}) 缺少 defName。");
                        continue;
                    }
                    if (b.x < 0 || b.z < 0)
                    {
                        decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, $"建筑 {b.defName} 坐标不能为负：({b.x},{b.z})。");
                        continue;
                    }
                    int bw = Math.Max(1, b.width);
                    int bh = Math.Max(1, b.height);
                    for (int dx = 0; dx < bw; dx++)
                    for (int dz = 0; dz < bh; dz++)
                    {
                        var c = (b.x + dx, b.z + dz);
                        if (c.Item1 >= width || c.Item2 >= height)
                        {
                            decision.AddReason(ModuleDeploymentCodes.LayoutInvalid,
                                $"建筑 {b.defName} 声明占地 ({b.x},{b.z}) {bw}×{bh} 超出布局范围 {width}×{height}。");
                            break;
                        }
                        if (!buildingCells.Add(c))
                            decision.AddReason(ModuleDeploymentCodes.LayoutInvalid,
                                $"建筑 {b.defName} 在 ({c.Item1},{c.Item2}) 与其他布局建筑重叠。");
                    }
                }
            }

            var partIds = new HashSet<string>(StringComparer.Ordinal);
            if (layout.parts != null)
            {
                foreach (PartPlacement? p in layout.parts)
                {
                    if (p == null) { decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, "布局 Part 存在空项。"); continue; }
                    if (string.IsNullOrWhiteSpace(p.instanceId))
                    {
                        decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, $"布局 Part 缺少 instanceId（defName={p.defName}）。");
                        continue;
                    }
                    if (!partIds.Add(p.instanceId))
                        decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, $"布局 Part instanceId 重复：{p.instanceId}。");
                    if (string.IsNullOrWhiteSpace(p.defName))
                        decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, $"布局 Part {p.instanceId} 缺少 defName。");
                }
            }
            if (decision.allowed)
            {
                decision.message = $"布局有效：{layout.cells.Count} 格甲板、{layout.buildings?.Count ?? 0} 座建筑、{layout.parts?.Count ?? 0} 个外部 Part，范围 {width}×{height}。";
            }
            return decision;
        }

        /// <summary>核心舱地图尺寸：请求尺寸（0=自动 = 布局 + 两侧 margin）夹取到技术范围；小于布局则拒绝。</summary>
        public static bool TryComputeCoreMapSize(int layoutWidth, int layoutHeight, int requestedWidth, int requestedHeight,
            int margin, out int mapWidth, out int mapHeight, out string message)
        {
            message = "";
            mapWidth = 0;
            mapHeight = 0;
            if (layoutWidth <= 0 || layoutHeight <= 0)
            {
                message = $"布局尺寸无效：{layoutWidth}×{layoutHeight}。";
                return false;
            }
            if (layoutWidth > MaxMapSide || layoutHeight > MaxMapSide)
            {
                message = $"布局尺寸 {layoutWidth}×{layoutHeight} 超过单图技术上限 {MaxMapSide}×{MaxMapSide}，无法生成独立地图。";
                return false;
            }
            margin = Math.Clamp(margin, 0, 32);
            if (requestedWidth > 0 && requestedWidth < layoutWidth)
            {
                message = $"请求地图宽度 {requestedWidth} 小于布局宽度 {layoutWidth}。";
                return false;
            }
            if (requestedHeight > 0 && requestedHeight < layoutHeight)
            {
                message = $"请求地图高度 {requestedHeight} 小于布局高度 {layoutHeight}。";
                return false;
            }
            int w = requestedWidth > 0 ? requestedWidth : layoutWidth + margin * 2;
            int h = requestedHeight > 0 ? requestedHeight : layoutHeight + margin * 2;
            int cw = Math.Clamp(w, MinMapSide, MaxMapSide);
            int ch = Math.Clamp(h, MinMapSide, MaxMapSide);
            if (cw != w || ch != h)
                message = $"地图尺寸按技术范围夹取：请求 {w}×{h} → {cw}×{ch}（{MinMapSide}..{MaxMapSide}；玩法上限/成本待定）。";
            if (cw < layoutWidth || ch < layoutHeight)
            {
                message = $"夹取后地图 {cw}×{ch} 仍小于布局 {layoutWidth}×{layoutHeight}。";
                return false;
            }
            mapWidth = cw;
            mapHeight = ch;
            return true;
        }

        /// <summary>把布局居中放进地图时的局部原点（CraftRecord.originX/Z）。</summary>
        public static (int x, int z) CenterOrigin(int layoutWidth, int layoutHeight, int mapWidth, int mapHeight)
            => (Math.Max(0, (mapWidth - layoutWidth) / 2), Math.Max(0, (mapHeight - layoutHeight) / 2));

        /// <summary>
        /// 在宿主图上给扩建舱段找一块空位（返回布局原点；局部 (x,z) → 地图 (origin+x, origin+z)）。
        /// 只考虑未被占用（blockedCells 含宿主/其他船归属格、Thing、屋顶）的格子，优先贴近宿主，确定性排序。
        /// 找不到返回 null。纯函数，可在纯测试里钉住。
        /// </summary>
        public static (int x, int z)? FindExpansionOrigin(int layoutWidth, int layoutHeight, int mapWidth, int mapHeight,
            IEnumerable<(int x, int z)>? hostCells, IEnumerable<(int x, int z)>? blockedCells,
            int margin = DefaultExpansionMargin)
        {
            if (layoutWidth <= 0 || layoutHeight <= 0 || mapWidth <= 0 || mapHeight <= 0) return null;
            margin = Math.Max(0, margin);
            int maxX = mapWidth - margin - layoutWidth;
            int maxZ = mapHeight - margin - layoutHeight;
            if (maxX < margin || maxZ < margin) return null;

            bool[] blocked = new bool[mapWidth * mapHeight];
            if (blockedCells != null)
            {
                foreach (var c in blockedCells)
                {
                    if (c.x < 0 || c.z < 0 || c.x >= mapWidth || c.z >= mapHeight) continue;
                    blocked[c.z * mapWidth + c.x] = true;
                }
            }

            bool hasHost = false;
            int hostMinX = int.MaxValue, hostMaxX = int.MinValue, hostMinZ = int.MaxValue, hostMaxZ = int.MinValue;
            if (hostCells != null)
            {
                foreach (var c in hostCells)
                {
                    hasHost = true;
                    if (c.x < hostMinX) hostMinX = c.x;
                    if (c.x > hostMaxX) hostMaxX = c.x;
                    if (c.z < hostMinZ) hostMinZ = c.z;
                    if (c.z > hostMaxZ) hostMaxZ = c.z;
                }
            }

            (int x, int z)? best = null;
            int bestScore = int.MaxValue;
            for (int z = margin; z <= maxZ; z++)
            {
                for (int x = margin; x <= maxX; x++)
                {
                    bool free = true;
                    for (int dz = 0; dz < layoutHeight && free; dz++)
                    {
                        int row = (z + dz) * mapWidth + x;
                        for (int dx = 0; dx < layoutWidth; dx++)
                        {
                            if (blocked[row + dx]) { free = false; break; }
                        }
                    }
                    if (!free) continue;
                    int score;
                    if (!hasHost)
                    {
                        // 无宿主格时优先靠近地图中心（稳定兜底）。
                        int cx = x + layoutWidth / 2, cz = z + layoutHeight / 2;
                        score = Math.Abs(cx - mapWidth / 2) + Math.Abs(cz - mapHeight / 2);
                    }
                    else
                    {
                        int gapX = x > hostMaxX ? x - hostMaxX - 1 : (x + layoutWidth - 1 < hostMinX ? hostMinX - (x + layoutWidth - 1) - 1 : 0);
                        int gapZ = z > hostMaxZ ? z - hostMaxZ - 1 : (z + layoutHeight - 1 < hostMinZ ? hostMinZ - (z + layoutHeight - 1) - 1 : 0);
                        score = gapX + gapZ;
                    }
                    if (score < bestScore || (score == bestScore && best.HasValue && (z < best.Value.z || (z == best.Value.z && x < best.Value.x))))
                    {
                        bestScore = score;
                        best = (x, z);
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// 综合评估部署条件：基础检查 + 模块 Def 声明的默认条件 + 子模组注册规则。
        /// spec 可为 null（仅布局/缺 Def 时跳过 Def 条件，但基础检查、布局与注册规则仍生效）。
        /// </summary>
        public static ModuleDeploymentDecision Evaluate(ModuleDeploymentContext context, CraftModuleSpec? spec = null)
        {
            if (context == null) return ModuleDeploymentDecision.Reject(ModuleDeploymentCodes.InvalidRequest, "缺少部署上下文。");
            spec ??= context.spec;
            CraftLayoutSnapshot? layout = context.layout ?? spec?.layout;
            var decision = new ModuleDeploymentDecision { allowed = true, code = ModuleDeploymentCodes.Ok };

            void Deny(string code, string reason) => decision.AddReason(code, reason);

            if (!context.craftExists) Deny(ModuleDeploymentCodes.CraftMissing, $"待部署航天器 #{context.craftId} 不存在。");
            else
            {
                if (!context.craftOperational) Deny(ModuleDeploymentCodes.CraftNotOperational, $"待部署航天器 #{context.craftId} 当前不可部署（已销毁/已并入）。");
                if (context.craftAlreadyDeployed) Deny(ModuleDeploymentCodes.AlreadyDeployed, $"该模块载荷已经部署过（同一 craftId 不重复部署；扩建请用新的载荷）。");
                if (context.craftHasMap) Deny(ModuleDeploymentCodes.CraftHasMap, $"航天器 #{context.craftId} 已有地图：预制模块在部署前必须是无 Map 载荷；带图飞船/已部署站不能按未部署模块处理。");
                if (context.payloadOccupantCount > 0)
                    Deny(ModuleDeploymentCodes.PayloadHasOccupants, $"该模块载荷内仍容纳 {context.payloadOccupantCount} 名乘员/物品；请先用无图容纳服务 Unload 到地图再部署（未部署载荷不携带隐藏乘员跨入带图身份）。");
            }

            if (spec != null)
            {
                if (spec.category != context.category)
                    Deny(ModuleDeploymentCodes.CategoryMismatch, $"模块 `{spec.defName}` 类别为 {spec.category}，本次请求按 {context.category} 部署（核心/扩建不能混用）。");
                string method = spec.deploymentMethod ?? "";
                if (context.category == CraftModuleCategory.Core)
                {
                    if (!string.IsNullOrEmpty(method) && method != DeploymentMethodIndependentMap)
                        Deny(ModuleDeploymentCodes.ConditionNotMet, $"核心舱模块 `{spec.defName}` 声明部署方式 `{method}`，本框架只支持 `{DeploymentMethodIndependentMap}`（由实际布局生成独立地图）。");
                }
                else
                {
                    if (!string.IsNullOrEmpty(method) && method != DeploymentMethodInPlaceAttach)
                        Deny(ModuleDeploymentCodes.ConditionNotMet, $"扩建舱段模块 `{spec.defName}` 声明部署方式 `{method}`，本框架只支持 `{DeploymentMethodInPlaceAttach}`（在宿主图上在轨组装）。");
                    if (!context.hostExists)
                        Deny(ModuleDeploymentCodes.ConditionNotMet, $"扩建部署缺少宿主航天器：未指定或宿主 #{context.hostCraftId} 不存在。");
                    else
                    {
                        if (!context.hostOperational) Deny(ModuleDeploymentCodes.ConditionNotMet, $"宿主航天器 #{context.hostCraftId} 当前不可作业（未完工/已销毁/已并入）。");
                        if (!context.hostHasMap || context.hostMapWidth <= 0 || context.hostMapHeight <= 0)
                            Deny(ModuleDeploymentCodes.ConditionNotMet, $"宿主航天器 #{context.hostCraftId} 没有已加载的独立地图，无法在轨组装扩建舱段。");
                        if (spec.requiresHostCore && !context.hostHasDeployedCore)
                            Deny(ModuleDeploymentCodes.ConditionNotMet, $"模块 `{spec.defName}` 要求宿主已有已部署核心舱/居住能力；宿主 #{context.hostCraftId} 尚未具备。");
                        CraftCapabilities required = CraftCapabilityRules.ParseTags(spec.requiredHostCapabilities, context.notes);
                        if (required != CraftCapabilities.None)
                        {
                            CraftCapabilities missing = CraftCapabilityRules.Missing(context.hostCapabilities, required);
                            if (missing != CraftCapabilities.None)
                                Deny(ModuleDeploymentCodes.ConditionNotMet,
                                    $"宿主缺少能力：{CraftCapabilityRules.Describe(missing)}（模块 `{spec.defName}` 要求 {CraftCapabilityRules.Describe(required)}；宿主当前：{CraftCapabilityRules.Describe(context.hostCapabilities)}）。");
                        }
                        if (spec.requiredFacilityDefNames != null && spec.requiredFacilityDefNames.Count > 0)
                        {
                            var have = new HashSet<string>(context.hostFacilityDefNames ?? new List<string>(), StringComparer.Ordinal);
                            var missingFacilities = new List<string>();
                            foreach (string? facility in spec.requiredFacilityDefNames)
                            {
                                if (string.IsNullOrWhiteSpace(facility)) continue;
                                if (!have.Contains(facility!.Trim())) missingFacilities.Add(facility.Trim());
                            }
                            if (missingFacilities.Count > 0)
                                Deny(ModuleDeploymentCodes.ConditionNotMet,
                                    $"宿主缺少实际设施：{string.Join("、", missingFacilities)}（需真实建筑/设备在位；被拆除或摧毁后不能部署）。");
                        }
                        if (spec.minHostMapWidth > 0 && context.hostMapWidth < spec.minHostMapWidth)
                            Deny(ModuleDeploymentCodes.ConditionNotMet, $"宿主地图宽度 {context.hostMapWidth} 小于模块要求 {spec.minHostMapWidth}。");
                        if (spec.minHostMapHeight > 0 && context.hostMapHeight < spec.minHostMapHeight)
                            Deny(ModuleDeploymentCodes.ConditionNotMet, $"宿主地图高度 {context.hostMapHeight} 小于模块要求 {spec.minHostMapHeight}。");
                    }
                }
            }

            ModuleDeploymentDecision layoutDecision = ValidateLayout(layout);
            if (!layoutDecision.allowed) decision.AddReason(ModuleDeploymentCodes.LayoutInvalid, layoutDecision.message);

            // 子模组规则：全部评估，拒绝原因全部收集（先可读、再拒绝；不因规则异常崩溃）。
            var ruleFailures = new List<string>();
            string ruleCode = "";
            foreach (ICraftModuleDeploymentRule rule in ModuleDeploymentRegistry.Rules)
            {
                ModuleDeploymentDecision? result;
                try
                {
                    result = rule.Evaluate(context);
                }
                catch (Exception e)
                {
                    if (string.IsNullOrEmpty(ruleCode)) ruleCode = ModuleDeploymentCodes.RuleRejected;
                    ruleFailures.Add($"部署规则 `{rule.Id}` 评估异常，已隔离：{e.Message}");
                    continue;
                }
                if (result == null) continue;
                if (result.allowed) continue;
                if (string.IsNullOrEmpty(ruleCode)) ruleCode = string.IsNullOrEmpty(result.code) ? ModuleDeploymentCodes.RuleRejected : result.code;
                string body = result.reasons.Count > 0 ? string.Join("；", result.reasons) : result.message;
                ruleFailures.Add($"[规则 {rule.Id}] {(string.IsNullOrWhiteSpace(body) ? "条件不满足。" : body)}");
            }
            if (ruleFailures.Count > 0)
            {
                decision.allowed = false;
                if (string.IsNullOrEmpty(decision.code) || decision.code == ModuleDeploymentCodes.Ok)
                    decision.code = string.IsNullOrEmpty(ruleCode) ? ModuleDeploymentCodes.RuleRejected : ruleCode;
                foreach (string failure in ruleFailures) decision.reasons.Add(failure);
            }

            if (decision.allowed)
            {
                if (string.IsNullOrWhiteSpace(decision.message))
                    decision.message = $"部署条件满足（{context.category}，模块 `{(string.IsNullOrEmpty(context.moduleDefName) ? "(未命名)" : context.moduleDefName)}`）。";
                decision.code = ModuleDeploymentCodes.Ok;
                decision.reasons.Clear();
            }
            else
            {
                if (string.IsNullOrEmpty(decision.code) || decision.code == ModuleDeploymentCodes.Ok) decision.code = ModuleDeploymentCodes.ConditionNotMet;
                decision.message = decision.reasons.Count > 0 ? string.Join("；", decision.reasons) : "部署条件不满足。";
            }
            return decision;
        }
    }

    /// <summary>
    /// 布局快照的 JSON 编解码（模块载荷记录用；只序列化布局数据，不保存乘员/库存/实际燃料/损伤/施工进度）。
    /// 采用 System.Text.Json（net10 内置，不加包）；IncludeFields 覆盖 CraftLayoutSnapshot 的公开字段。
    /// </summary>
    public static class ModuleDeploymentCodec
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            IncludeFields = true,
            IgnoreReadOnlyProperties = true,
            PropertyNameCaseInsensitive = true,
            WriteIndented = false
        };

        public static string SerializeLayout(CraftLayoutSnapshot? layout)
        {
            try { return JsonSerializer.Serialize(layout ?? new CraftLayoutSnapshot(), Options); }
            catch { return ""; }
        }

        public static bool TryParseLayout(string? json, out CraftLayoutSnapshot layout, out string error)
        {
            layout = new CraftLayoutSnapshot();
            error = "";
            if (string.IsNullOrWhiteSpace(json)) { error = "布局 JSON 为空。"; return false; }
            try
            {
                CraftLayoutSnapshot? parsed = JsonSerializer.Deserialize<CraftLayoutSnapshot>(json!, Options);
                if (parsed == null) { error = "布局 JSON 解析结果为空。"; return false; }
                layout = parsed;
                return true;
            }
            catch (Exception e)
            {
                error = "布局 JSON 解析失败：" + e.Message;
                return false;
            }
        }

        public static CraftLayoutSnapshot ParseLayout(string? json)
            => TryParseLayout(json, out CraftLayoutSnapshot layout, out _) ? layout : new CraftLayoutSnapshot();

        public static CraftLayoutSnapshot CloneLayout(CraftLayoutSnapshot? layout)
            => ParseLayout(SerializeLayout(layout));
    }

    /// <summary>模块部署结果（成功给出地图/原点/放置数量；失败给出代码+可读原因，不抛给玩家）。</summary>
    public sealed class ModuleDeploymentResult
    {
        public bool success;
        public string code = "";
        public string message = "";
        public int craftId = -1;
        public string moduleDefName = "";
        public CraftModuleCategory category;
        public int hostCraftId = -1;
        public int mapId = -1;
        public int originX;
        public int originZ;
        public int mapWidth;
        public int mapHeight;
        public int placedCells;
        public int spawnedBuildings;
        public int installedParts;
        public List<string> reasons = new();
        public List<string> notes = new();

        public static ModuleDeploymentResult Fail(string code, string message)
            => new() { success = false, code = string.IsNullOrEmpty(code) ? ModuleDeploymentCodes.Failed : code, message = message ?? "", reasons = { message ?? "" } };

        public static ModuleDeploymentResult Fail(ModuleDeploymentDecision decision, string fallbackCode = ModuleDeploymentCodes.Failed)
        {
            var result = new ModuleDeploymentResult
            {
                success = false,
                code = decision != null && !string.IsNullOrEmpty(decision.code) ? decision.code : fallbackCode,
                message = decision != null && !string.IsNullOrEmpty(decision.message) ? decision.message : "部署条件不满足。"
            };
            if (decision != null && decision.reasons != null) result.reasons.AddRange(decision.reasons);
            if (result.reasons.Count == 0 && !string.IsNullOrEmpty(result.message)) result.reasons.Add(result.message);
            return result;
        }
    }
}
