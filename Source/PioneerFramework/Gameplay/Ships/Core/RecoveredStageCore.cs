using System;
using System.Collections.Generic;
using System.Linq;

namespace PioneerFramework.Ships
{
    // ═══════════════════════════════════════════════════════════════════════
    // S04 回收与复用纯核（阶段二 §3「回收与复用」/ 验收场景 S04）：
    //   · 已回收火箭级保留成品身份、装配状态、剩余资源、接口兼容信息（本文件数据模型）；
    //   · 整级复用：用回收一级组装另一型号，检查尺寸 / 对接接口 / 结构分级 / Part 定义；
    //   · 兼容则整级复用，报价只含缺失件（不重复收费）；不兼容时给出明确原因，可退化为新造；
    //   · 不依赖 Verse/Unity，Pure.Tests 的 Ships/Core/*.cs 通配直接链入；
    //   · 不依赖捕获/拖带：回收级来自现有 LaunchService/CompReturnedBooster 流程，或由子模组登记。
    // 运行时登记/持久化/物理实体关联在 Runtime/RecoveredStageService.cs。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>回收一级的生命周期。Available = 可被订单预留/复用；Reserved = 已被订单预留；Consumed = 已并入 kit；Lost/Discarded = 不可再用。</summary>
    public enum RecoveredStageStatus
    {
        Available = 0,
        Reserved = 1,
        Consumed = 2,
        Lost = 3,
        Discarded = 4
    }

    /// <summary>随回收级保留的剩余资源（如剩余燃料/材料）；由实际回收/子模组提供者上报，不凭设计凭空补满。</summary>
    public sealed partial class RecoveredStageResourceEntry
    {
        public string defName = "";
        public string label = "";
        public float amount;
        public string unit = "kg";

        public RecoveredStageResourceEntry() { }

        public RecoveredStageResourceEntry(string defName, float amount, string label = "", string unit = "kg")
        {
            this.defName = defName ?? "";
            this.amount = amount;
            this.label = label ?? "";
            this.unit = string.IsNullOrEmpty(unit) ? "kg" : unit;
        }

        public RecoveredStageResourceEntry Clone()
            => new RecoveredStageResourceEntry(defName, amount, label, unit);
    }

    /// <summary>回收级暴露的对接/安装接口信息（来自来源设计 hull.interfaces；用于目标型号兼容判定）。</summary>
    public sealed partial class RecoveredStageInterfaceInfo
    {
        public string id = "";
        public CraftMountKind kind = CraftMountKind.Docking;
        public float width = 2f;
        public float height = 2f;

        public RecoveredStageInterfaceInfo Clone()
            => new RecoveredStageInterfaceInfo { id = id ?? "", kind = kind, width = width, height = height };
    }

    /// <summary>
    /// 一件已回收火箭级的成品身份记录：来源型号/设计快照、结构分级、外廓尺寸、接口、Part 定义、
    /// 剩余资源、当前状态与物理回收件（returnedThingId）关联。
    /// 记录本身不生成/不销毁 Thing；运行时由 RecoveredStageService 与 inert 的 PF_Building_Booster_Returned_* 关联。
    /// </summary>
    public sealed partial class RecoveredStageRecord
    {
        public int stageId;
        public string label = "";

        // ── 成品身份 / 来源追溯 ──
        public string sourceRocketDefName = "";
        public string sourceRecoveryDefName = "";
        public string returnedThingDefName = "";
        public int returnedThingId = -1;
        public CraftKind sourceKind = CraftKind.LaunchVehicle;
        public string sourceDesignId = "";
        public string sourceDesignName = "";
        public int sourceDesignRevision;
        /// <summary>来源设计快照（保留装配状态/Part/接口/分级；不保存乘员/库存/实际燃料/损伤/施工进度）。</summary>
        public CraftDesign? stageDesign;
        /// <summary>结构分级：1 = 第一级（当前框架只复用第一级；不承诺第二级/多级整级复用）。</summary>
        public int structuralStage = 1;
        /// <summary>回收级在来源设计里的 stageId（0 起；来源设计的“一级”= 最大 stageId）。</summary>
        public int sourceStageId = -1;

        // ── 接口兼容信息 ──
        /// <summary>外廓（米）：来源设计 hull.bounds 的绝对宽/高/深。</summary>
        public float width;
        public float height;
        public float depth;
        public List<RecoveredStageInterfaceInfo> interfaces = new();
        /// <summary>回收级所含 Part 定义（保留重复，按名称排序；用于目标型号 Part 定义兼容检查）。</summary>
        public List<string> partDefNames = new();
        /// <summary>回收级涉及的 stageId 集合；单一结构级（Count == 1）才允许整级复用。</summary>
        public List<int> stageIds = new();

        // ── 剩余资源 ──
        public float remainingFuelKg;
        public List<RecoveredStageResourceEntry> remainingResources = new();

        // ── 当前状态 / 物理关联 ──
        public RecoveredStageStatus status = RecoveredStageStatus.Available;
        public int mapId = -1;
        public int cellX;
        public int cellZ;
        public int registeredTick;
        public int reservedByOrderId = -1;
        public int consumedByOrderId = -1;
        public string notes = "";

        public bool IsAvailable => status == RecoveredStageStatus.Available;
        /// <summary>是否登记了可用于兼容判定的 Part/结构信息（仅靠回收 Def 的惰性记录还不能整级复用）。</summary>
        public bool HasCompatibilityInfo => sourceStageId >= 0 && partDefNames != null && partDefNames.Count > 0;

        public RecoveredStageRecord Clone()
        {
            var copy = new RecoveredStageRecord
            {
                stageId = stageId, label = label ?? "",
                sourceRocketDefName = sourceRocketDefName ?? "", sourceRecoveryDefName = sourceRecoveryDefName ?? "",
                returnedThingDefName = returnedThingDefName ?? "", returnedThingId = returnedThingId,
                sourceKind = sourceKind, sourceDesignId = sourceDesignId ?? "", sourceDesignName = sourceDesignName ?? "",
                sourceDesignRevision = sourceDesignRevision, stageDesign = GroundDesignCopy.Clone(stageDesign),
                structuralStage = structuralStage, sourceStageId = sourceStageId,
                width = width, height = height, depth = depth,
                remainingFuelKg = remainingFuelKg, status = status,
                mapId = mapId, cellX = cellX, cellZ = cellZ, registeredTick = registeredTick,
                reservedByOrderId = reservedByOrderId, consumedByOrderId = consumedByOrderId, notes = notes ?? ""
            };
            if (interfaces != null) for (int i = 0; i < interfaces.Count; i++) if (interfaces[i] != null) copy.interfaces.Add(interfaces[i].Clone());
            if (partDefNames != null) copy.partDefNames.AddRange(partDefNames);
            if (stageIds != null) copy.stageIds.AddRange(stageIds);
            if (remainingResources != null) for (int i = 0; i < remainingResources.Count; i++) if (remainingResources[i] != null) copy.remainingResources.Add(remainingResources[i].Clone());
            return copy;
        }
    }

    /// <summary>一次已触发但尚未落地的发射（可回收火箭）：保存来源设计快照，等回收实体出现时配对登记。</summary>
    public sealed partial class RecoveredStagePendingLaunch
    {
        public int pendingId;
        public int orderId = -1;
        public string rocketDefName = "";
        public CraftDesign? stageDesign;
        public int createdTick;
        public string notes = "";

        public RecoveredStagePendingLaunch Clone() => new()
        {
            pendingId = pendingId, orderId = orderId, rocketDefName = rocketDefName ?? "",
            stageDesign = GroundDesignCopy.Clone(stageDesign), createdTick = createdTick, notes = notes ?? ""
        };
    }

    /// <summary>回收级登记表状态（随 RecoveredStageService 持久化）。</summary>
    public sealed partial class RecoveredStageState
    {
        public List<RecoveredStageRecord> stages = new();
        public List<RecoveredStagePendingLaunch> pendingLaunches = new();
        public int nextStageId = 1;
        public int nextPendingId = 1;

        public RecoveredStageRecord? FindStage(int stageId)
        {
            for (int i = 0; i < stages.Count; i++)
                if (stages[i] != null && stages[i].stageId == stageId) return stages[i];
            return null;
        }

        public RecoveredStageRecord? FindStageForThing(int returnedThingId)
        {
            if (returnedThingId < 0) return null;
            for (int i = 0; i < stages.Count; i++)
                if (stages[i] != null && stages[i].returnedThingId == returnedThingId) return stages[i];
            return null;
        }

        public RecoveredStagePendingLaunch? FindPending(int pendingId)
        {
            for (int i = 0; i < pendingLaunches.Count; i++)
                if (pendingLaunches[i] != null && pendingLaunches[i].pendingId == pendingId) return pendingLaunches[i];
            return null;
        }

        public RecoveredStageState Clone()
        {
            var copy = new RecoveredStageState { nextStageId = nextStageId, nextPendingId = nextPendingId };
            for (int i = 0; i < stages.Count; i++) if (stages[i] != null) copy.stages.Add(stages[i].Clone());
            for (int i = 0; i < pendingLaunches.Count; i++) if (pendingLaunches[i] != null) copy.pendingLaunches.Add(pendingLaunches[i].Clone());
            return copy;
        }
    }

    /// <summary>整级复用兼容检查/报价选项。默认宁严勿松：尺寸、接口、Part 定义、结构分级都要可解释。</summary>
    public sealed class RecoveredStageReuseOptions
    {
        /// <summary>目标设计中被回收级替换的结构级 id；-1 = 自动取目标设计最大 stageId（第一级）。</summary>
        public int TargetStageId = -1;
        /// <summary>尺寸/接口尺寸比较容差（米）。</summary>
        public float Tolerance = 0.01f;
        public bool RequireSizeFit = true;
        public bool RequireInterfaceMatch = true;
        public bool RequirePartDefinitions = true;
        /// <summary>Part 目录查询（运行时 = GroundRocketAdapter.DefaultOptions().PartLookup；纯测试注入）。</summary>
        public Func<string, GroundPartInfo?>? PartLookup;
        /// <summary>目标型号/接口要求的必选接口 id（为空 = 不额外要求；回收级声明了接口则仍需匹配）。</summary>
        public List<string> RequiredInterfaceIds = new();
    }

    /// <summary>一条不可整级复用的具体原因（能定位到尺寸轴 / 接口 id / Part 定义 / 结构级）。</summary>
    public sealed class RecoveredStageReuseBlocker
    {
        public string code = "";
        public string message = "";
        public RecoveredStageReuseBlocker() { }
        public RecoveredStageReuseBlocker(string code, string message) { this.code = code; this.message = message ?? ""; }
        public override string ToString() => code + ": " + message;
    }

    /// <summary>一条目标 Part 的计价/复用匹配：reused = 整级复用免制造；否则为缺失件（需制造和结算）。</summary>
    public sealed class RecoveredStagePartMatch
    {
        public string targetInstanceId = "";
        public string defName = "";
        public string sourceInstanceId = "";
        public int stageId;
        public float work;
        public bool reused;
    }

    /// <summary>整级复用报价：兼容时报价只含缺失件；不兼容时带原因并可退化为全新制造（remainingWork=fullWork）。</summary>
    public sealed class RecoveredStageQuote
    {
        public int stageId = -1;
        public bool compatible;
        public bool usable;
        public bool fallbackToNewBuild = true;
        public string reason = "";
        public List<RecoveredStageReuseBlocker> blockers = new();
        public List<string> notes = new();
        public List<RecoveredStagePartMatch> reusedParts = new();
        public List<RecoveredStagePartMatch> missingParts = new();
        public float fullWork;
        public float reusedWork;
        public float missingWork;
        /// <summary>本次要结算的制造工时：兼容时 = 缺失件工时（夹在 [60,12000]，无缺失件=0）；不兼容时 = fullWork（退化新造）。</summary>
        public float remainingWork;
        /// <summary>因整级复用免掉的制造工时。</summary>
        public float savedWork;
        public float reusedFuelKg;
        public float targetFuelCapacityKg;
        public int targetStageId = -1;
        public int sourceStageId = -1;
        public string summary = "";

        public string ReusedSummary()
            => reusedParts.Count == 0 ? "无" : string.Join("、", reusedParts.Select(p => p.defName));
        public string MissingSummary()
            => missingParts.Count == 0 ? "无" : string.Join("、", missingParts.Select(p => p.defName));
    }

    /// <summary>回收一级整级复用纯规则（S04）。</summary>
    public static class RecoveredStageCore
    {
        public const float DefaultTolerance = 0.01f;
        /// <summary>当前框架只把回收件当“第一级 / 单一结构级”整级复用。</summary>
        public const int FirstStageNumber = 1;

        public static string StatusText(RecoveredStageStatus status) => status switch
        {
            RecoveredStageStatus.Available => "可复用",
            RecoveredStageStatus.Reserved => "已被订单预留",
            RecoveredStageStatus.Consumed => "已并入成品",
            RecoveredStageStatus.Lost => "实体已丢失",
            RecoveredStageStatus.Discarded => "已废弃",
            _ => status.ToString()
        };

        /// <summary>目标/来源设计的一级 = 未取消 Part 中 stageId 最大的那一级；无 Part 返回 -1。</summary>
        public static int FirstStageIdOf(CraftDesign? design)
        {
            if (design?.parts == null) return -1;
            int max = -1;
            for (int i = 0; i < design.parts.Count; i++)
            {
                PartPlacement? p = design.parts[i];
                if (p == null || p.cancelled) continue;
                if (p.stageId > max) max = p.stageId;
            }
            return max;
        }

        public static List<PartPlacement> StagePartsOf(CraftDesign? design, int stageId)
        {
            var list = new List<PartPlacement>();
            if (design?.parts == null || stageId < 0) return list;
            for (int i = 0; i < design.parts.Count; i++)
            {
                PartPlacement? p = design.parts[i];
                if (p == null || p.cancelled || p.stageId != stageId) continue;
                list.Add(p);
            }
            return list;
        }

        private static List<PartPlacement> ActiveParts(CraftDesign? design)
        {
            var list = new List<PartPlacement>();
            if (design?.parts == null) return list;
            for (int i = 0; i < design.parts.Count; i++)
            {
                PartPlacement? p = design.parts[i];
                if (p != null && !p.cancelled) list.Add(p);
            }
            return list;
        }

        /// <summary>
        /// 从来源设计登记一件已回收第一级（纯构造；不碰存档/Thing）。
        /// 保留：成品身份（来源设计 id/型号/修订）、装配状态（来源设计快照）、外廓尺寸、对接接口、
        /// 结构分级、Part 定义、剩余资源；不保存乘员/库存/实际燃料/损伤/施工进度。
        /// </summary>
        public static RecoveredStageRecord? FromDesign(int stageId, CraftDesign? design, string label = "",
            string sourceRocketDefName = "", string sourceRecoveryDefName = "", string returnedThingDefName = "",
            float remainingFuelKg = 0f, IEnumerable<RecoveredStageResourceEntry>? resources = null)
        {
            if (design == null) return null;
            int firstStage = FirstStageIdOf(design);
            if (firstStage < 0) return null;
            List<PartPlacement> stageParts = StagePartsOf(design, firstStage);
            var record = new RecoveredStageRecord
            {
                stageId = stageId,
                label = string.IsNullOrEmpty(label) ? $"{design.name} 回收一级" : label,
                sourceRocketDefName = sourceRocketDefName ?? "",
                sourceRecoveryDefName = sourceRecoveryDefName ?? "",
                returnedThingDefName = returnedThingDefName ?? "",
                sourceKind = design.kind,
                sourceDesignId = design.designId ?? "",
                sourceDesignName = design.name ?? "",
                sourceDesignRevision = design.revision,
                stageDesign = GroundDesignCopy.Clone(design),
                structuralStage = FirstStageNumber,
                sourceStageId = firstStage,
                width = MathF.Abs(design.hull?.bounds.X ?? 0f),
                height = MathF.Abs(design.hull?.bounds.Y ?? 0f),
                depth = MathF.Abs(design.hull?.bounds.Z ?? 0f),
                remainingFuelKg = Math.Max(0f, remainingFuelKg),
                status = RecoveredStageStatus.Available
            };
            for (int i = 0; i < stageParts.Count; i++) record.partDefNames.Add(stageParts[i].defName ?? "");
            record.partDefNames.Sort(StringComparer.Ordinal);
            var stageIds = new HashSet<int>();
            for (int i = 0; i < stageParts.Count; i++) stageIds.Add(stageParts[i].stageId);
            record.stageIds.AddRange(stageIds.OrderBy(x => x));
            CraftHullSpec? hull = design.hull;
            if (hull?.interfaces != null)
            {
                for (int i = 0; i < hull.interfaces.Count; i++)
                {
                    CraftPartInterfaceDef? iface = hull.interfaces[i];
                    if (iface == null || string.IsNullOrEmpty(iface.id)) continue;
                    record.interfaces.Add(new RecoveredStageInterfaceInfo
                    {
                        id = iface.id, kind = iface.kind, width = iface.width, height = iface.height
                    });
                }
            }
            if (resources != null)
            {
                foreach (RecoveredStageResourceEntry entry in resources)
                    if (entry != null) record.remainingResources.Add(entry.Clone());
            }
            record.notes = "由来源设计快照登记；剩余燃料/材料由实际回收/子模组提供者上报（默认 0，不凭设计补满）。";
            return record;
        }

        /// <summary>
        /// 评估回收一级能否整级复用到目标型号，并生成报价（纯函数、确定性）：
        /// · 目标必须是 LaunchVehicle / RocketStack 设计，且目标一级 = 最大 stageId 的 Part；
        /// · 结构分级：回收级必须是单一结构级（stageIds.Count == 1）；
        /// · Part 定义：回收级的每个 Part 定义在目标一级都有足够件数（回收级多出/目标一级缺少 ⇒ 不兼容）；
        ///   目标一级多出的件 + 其它结构级的件 = 缺失件（制造并结算）；
        /// · 尺寸：回收级外廓不得超过目标 hull 声明外廓（宽/高/深，容差可配）；
        /// · 对接接口：回收级声明的每个接口在目标 hull 都有同 id/同类型且承得下尺寸的接口；可选必选接口；
        /// · 兼容时 reusedParts 免制造、missingParts 才计入工时；全部复用则 remainingWork = 0（不重复收费）；
        /// · 不兼容时 blockers 给出原因，报价退化为全新制造（remainingWork = fullWork），不谎报可复用。
        /// </summary>
        public static RecoveredStageQuote EvaluateReuse(RecoveredStageRecord? stage, CraftDesign? target,
            RecoveredStageReuseOptions? options = null)
        {
            options ??= new RecoveredStageReuseOptions();
            var quote = new RecoveredStageQuote { stageId = stage?.stageId ?? -1, sourceStageId = stage?.sourceStageId ?? -1 };
            float tol = Math.Max(0f, options.Tolerance);
            Func<string, GroundPartInfo?> lookup = options.PartLookup ?? (_ => null);

            if (stage == null)
            {
                quote.blockers.Add(new RecoveredStageReuseBlocker("stage-missing", "未找到回收一级记录（stageId 无效）。"));
                return Fallback(quote, target, options);
            }
            if (stage.status != RecoveredStageStatus.Available)
            {
                string reserved = stage.reservedByOrderId >= 0 ? $"（预留订单 #{stage.reservedByOrderId}）" : "";
                string consumed = stage.consumedByOrderId >= 0 ? $"（已并入订单 #{stage.consumedByOrderId}）" : "";
                quote.blockers.Add(new RecoveredStageReuseBlocker("stage-unavailable",
                    $"回收一级 #{stage.stageId} 当前状态为「{StatusText(stage.status)}」{reserved}{consumed}，不能用于新的整级复用。"));
            }
            if (target == null)
            {
                quote.blockers.Add(new RecoveredStageReuseBlocker("target-missing", "缺少目标型号设计，无法检查接口兼容。"));
                return Fallback(quote, null, options);
            }
            if (target.kind != CraftKind.LaunchVehicle && target.kind != CraftKind.RocketStack)
            {
                quote.blockers.Add(new RecoveredStageReuseBlocker("target-kind",
                    $"回收一级只能整级复用到运载器（LaunchVehicle）型号；目标「{target.name}」类型为 {target.kind}。"));
            }
            if (!stage.HasCompatibilityInfo)
            {
                quote.blockers.Add(new RecoveredStageReuseBlocker("stage-no-part-info",
                    $"回收一级 #{stage.stageId} 缺少来源设计的 Part 定义/结构分级快照，无法检查接口兼容；"
                    + "请在登记时提供来源设计（RegisterFromDesign/IRecoveredStageSourceProvider），或改走全新制造。"));
            }
            var targetActive = ActiveParts(target);
            int targetStageId = options.TargetStageId >= 0 ? options.TargetStageId : FirstStageIdOf(target);
            quote.targetStageId = targetStageId;
            if (targetActive.Count == 0)
            {
                quote.blockers.Add(new RecoveredStageReuseBlocker("target-no-parts", $"目标型号「{target.name}」没有可制造的 Part。"));
                return Fallback(quote, target, options);
            }
            var targetStageParts = targetActive.Where(p => p.stageId == targetStageId).ToList();
            if (targetStageParts.Count == 0)
            {
                quote.blockers.Add(new RecoveredStageReuseBlocker("target-stage-missing",
                    $"目标型号「{target.name}」没有结构级 {targetStageId} 的 Part：无法确定要被回收级替换的一级。"));
                return Fallback(quote, target, options);
            }

            if (quote.blockers.Count > 0) return Fallback(quote, target, options);

            // ── 来源回收级的 Part（实例 id 用于追溯；无设计快照时只用定义名）──
            var sourceEntries = new List<(string defName, string instanceId)>();
            if (stage.stageDesign != null)
            {
                List<PartPlacement> sourceParts = StagePartsOf(stage.stageDesign, stage.sourceStageId);
                for (int i = 0; i < sourceParts.Count; i++)
                    sourceEntries.Add((sourceParts[i].defName ?? "", sourceParts[i].instanceId ?? ""));
            }
            if (sourceEntries.Count == 0 && stage.partDefNames != null)
            {
                for (int i = 0; i < stage.partDefNames.Count; i++) sourceEntries.Add((stage.partDefNames[i] ?? "", ""));
            }
            if (sourceEntries.Count == 0)
            {
                quote.blockers.Add(new RecoveredStageReuseBlocker("stage-no-parts", $"回收一级 #{stage.stageId} 的 Part 定义列表为空，无法整级复用。"));
                return Fallback(quote, target, options);
            }

            // ── 结构分级：只复用单一结构级 ──
            if (stage.stageIds != null && stage.stageIds.Count > 1)
            {
                quote.blockers.Add(new RecoveredStageReuseBlocker("multi-stage",
                    $"回收一级 #{stage.stageId} 包含多个结构级（{string.Join(",", stage.stageIds)}），当前框架只支持单一结构级整级复用；请改用全新制造。"));
            }

            // ── Part 定义兼容：回收级每个 Part 定义必须被目标一级覆盖（数量足够）──
            if (options.RequirePartDefinitions)
            {
                var sourceCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < sourceEntries.Count; i++)
                {
                    string def = sourceEntries[i].defName;
                    sourceCounts[def] = sourceCounts.TryGetValue(def, out int n) ? n + 1 : 1;
                }
                var targetCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < targetStageParts.Count; i++)
                {
                    string def = targetStageParts[i].defName ?? "";
                    targetCounts[def] = targetCounts.TryGetValue(def, out int n) ? n + 1 : 1;
                }
                foreach (KeyValuePair<string, int> kv in sourceCounts.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    targetCounts.TryGetValue(kv.Key, out int have);
                    if (have == 0)
                    {
                        quote.blockers.Add(new RecoveredStageReuseBlocker("part-def-missing",
                            $"Part 定义不兼容：目标型号「{target.name}」一级不使用 `{kv.Key}`（回收级含 {kv.Value} 件）。"));
                    }
                    else if (have < kv.Value)
                    {
                        quote.blockers.Add(new RecoveredStageReuseBlocker("part-def-count",
                            $"Part 定义数量不兼容：目标型号「{target.name}」一级的 `{kv.Key}` 只有 {have} 件，回收级有 {kv.Value} 件（回收级多出的件无处安装）。"));
                    }
                }
            }

            // ── 外廓尺寸兼容：回收级不得超出目标型号声明外廓 ──
            if (options.RequireSizeFit)
            {
                float tw = MathF.Abs(target.hull?.bounds.X ?? 0f);
                float th = MathF.Abs(target.hull?.bounds.Y ?? 0f);
                float td = MathF.Abs(target.hull?.bounds.Z ?? 0f);
                if (stage.width <= 0f || stage.height <= 0f || stage.depth <= 0f)
                    quote.notes.Add("回收级未登记完整外廓尺寸，跳过尺寸适配检查（接口与 Part 定义仍检查）。");
                else if (tw > 0f && th > 0f && td > 0f)
                {
                    if (stage.width > tw + tol)
                        quote.blockers.Add(new RecoveredStageReuseBlocker("size-width",
                            $"尺寸不兼容：回收级宽 {stage.width:0.##} m 超出目标型号「{target.name}」外廓宽 {tw:0.##} m。"));
                    if (stage.height > th + tol)
                        quote.blockers.Add(new RecoveredStageReuseBlocker("size-height",
                            $"尺寸不兼容：回收级高 {stage.height:0.##} m 超出目标型号「{target.name}」外廓高 {th:0.##} m。"));
                    if (stage.depth > td + tol)
                        quote.blockers.Add(new RecoveredStageReuseBlocker("size-depth",
                            $"尺寸不兼容：回收级深 {stage.depth:0.##} m 超出目标型号「{target.name}」外廓深 {td:0.##} m。"));
                }
                else quote.notes.Add("目标型号未声明完整外廓尺寸，跳过尺寸适配检查。");
            }

            // ── 对接接口兼容：回收级接口在目标 hull 有同 id/同类型/尺寸足够 ──
            if (options.RequireInterfaceMatch)
            {
                var targetIfaces = new Dictionary<string, CraftPartInterfaceDef>(StringComparer.Ordinal);
                CraftHullSpec? thull = target.hull;
                if (thull?.interfaces != null)
                {
                    for (int i = 0; i < thull.interfaces.Count; i++)
                    {
                        CraftPartInterfaceDef? gi = thull.interfaces[i];
                        if (gi != null && !string.IsNullOrEmpty(gi.id) && !targetIfaces.ContainsKey(gi.id)) targetIfaces[gi.id] = gi;
                    }
                }
                if (stage.interfaces == null || stage.interfaces.Count == 0)
                    quote.notes.Add("回收级未声明显式对接接口（按表面安装处理）；目标若要求必选接口则见下。");
                else
                {
                    for (int i = 0; i < stage.interfaces.Count; i++)
                    {
                        RecoveredStageInterfaceInfo si = stage.interfaces[i];
                        if (si == null || string.IsNullOrEmpty(si.id)) continue;
                        if (!targetIfaces.TryGetValue(si.id, out CraftPartInterfaceDef? ti))
                        {
                            quote.blockers.Add(new RecoveredStageReuseBlocker("interface-missing",
                                $"接口不兼容：目标型号「{target.name}」缺少对接接口 `{si.id}`（回收级提供 {si.kind}，{si.width:0.##}×{si.height:0.##} m）。"));
                            continue;
                        }
                        if (ti.kind != si.kind)
                        {
                            quote.blockers.Add(new RecoveredStageReuseBlocker("interface-kind",
                                $"接口不兼容：接口 `{si.id}` 类型不同（回收级 {si.kind}，目标 {ti.kind}）。"));
                            continue;
                        }
                        if (si.width > ti.width + tol || si.height > ti.height + tol)
                        {
                            quote.blockers.Add(new RecoveredStageReuseBlocker("interface-size",
                                $"接口尺寸不兼容：接口 `{si.id}` 回收级 {si.width:0.##}×{si.height:0.##} m 超过目标 {ti.width:0.##}×{ti.height:0.##} m。"));
                        }
                    }
                }
                if (options.RequiredInterfaceIds != null && options.RequiredInterfaceIds.Count > 0)
                {
                    for (int i = 0; i < options.RequiredInterfaceIds.Count; i++)
                    {
                        string rid = options.RequiredInterfaceIds[i];
                        if (string.IsNullOrEmpty(rid)) continue;
                        bool provided = stage.interfaces != null && stage.interfaces.Any(x => x != null && x.id == rid);
                        if (!provided)
                            quote.blockers.Add(new RecoveredStageReuseBlocker("required-interface-missing",
                                $"接口不兼容：目标型号要求接口 `{rid}`，但回收级未提供。"));
                    }
                }
            }

            if (quote.blockers.Count > 0) return Fallback(quote, target, options);

            // ── 匹配：目标一级 Part 按定义名匹配回收级 Part；其余全部为缺失件 ──
            var pools = new Dictionary<string, Queue<(string defName, string instanceId)>>(StringComparer.Ordinal);
            for (int i = 0; i < sourceEntries.Count; i++)
            {
                var e = sourceEntries[i];
                if (!pools.TryGetValue(e.defName, out Queue<(string defName, string instanceId)>? q))
                {
                    q = new Queue<(string, string)>();
                    pools[e.defName] = q;
                }
                q.Enqueue(e);
            }
            var originals = new List<PartPlacement>(targetActive);
            float reusedFuelCap = 0f;
            float targetFuelCap = 0f;
            for (int i = 0; i < originals.Count; i++)
            {
                PartPlacement part = originals[i];
                string def = part.defName ?? "";
                GroundPartInfo? info = lookup(def);
                float work = GroundCraftWork.PartWork(info);
                if (info.HasValue && info.Value.tankCapacityKg > 0f) targetFuelCap += info.Value.tankCapacityKg;
                string instanceId = part.instanceId ?? "";
                bool inTargetStage = part.stageId == targetStageId;
                bool matched = false;
                string sourceInstanceId = "";
                if (inTargetStage && pools.TryGetValue(def, out Queue<(string defName, string instanceId)>? pool) && pool.Count > 0)
                {
                    var src = pool.Dequeue();
                    sourceInstanceId = src.instanceId;
                    matched = true;
                }
                var m = new RecoveredStagePartMatch
                {
                    targetInstanceId = instanceId, defName = def, sourceInstanceId = sourceInstanceId,
                    stageId = part.stageId, work = work, reused = matched
                };
                if (matched)
                {
                    quote.reusedParts.Add(m);
                    quote.reusedWork += work;
                    if (info.HasValue && info.Value.tankCapacityKg > 0f) reusedFuelCap += info.Value.tankCapacityKg;
                }
                else
                {
                    quote.missingParts.Add(m);
                    quote.missingWork += work;
                }
            }
            // 来源回收级所有 Part 必须被目标一级用上（数量校验已在前面拦截；这里做最后兜底，避免静默丢件）。
            foreach (KeyValuePair<string, Queue<(string defName, string instanceId)>> kv in pools)
            {
                if (kv.Value.Count > 0)
                    quote.blockers.Add(new RecoveredStageReuseBlocker("part-def-unused",
                        $"Part 定义不兼容：回收级有 {kv.Value.Count} 件 `{kv.Key}` 未被目标型号一级使用。"));
            }
            if (quote.blockers.Count > 0) return Fallback(quote, target, options);

            quote.compatible = true;
            quote.usable = true;
            quote.reason = "";
            quote.fullWork = GroundCraftWork.WorkRequired(target, lookup);
            quote.savedWork = quote.reusedWork;
            quote.remainingWork = quote.missingParts.Count == 0
                ? 0f
                : Math.Clamp(quote.missingWork, GroundCraftWork.MinWork, GroundCraftWork.MaxWork);
            quote.reusedFuelKg = Math.Max(0f, stage.remainingFuelKg);
            quote.targetFuelCapacityKg = targetFuelCap;
            quote.notes.Add("整级复用只结算缺失件工时；回收级已有 Part 不再收费。剩余燃料随级保留，不按设计补满。");
            if (quote.missingParts.Count == 0)
                quote.notes.Add("回收级覆盖目标型号全部 Part：制造工时为 0（整级复用不重复收费）。");
            if (quote.reusedFuelKg > reusedFuelCap + tol && reusedFuelCap > 0f)
                quote.notes.Add($"回收级上报剩余燃料 {quote.reusedFuelKg:0.#} kg 超过复用罐容 {reusedFuelCap:0.#} kg：仅记录，不据此虚报性能。");
            quote.summary = $"回收一级 #{stage.stageId} 可整级复用：复用 {quote.reusedParts.Count} 件（免工时 {quote.reusedWork:0.#}），"
                + $"缺失 {quote.missingParts.Count} 件（需工时 {quote.remainingWork:0.#}）"
                + (quote.reusedFuelKg > 0f ? $"，随级携带剩余燃料 {quote.reusedFuelKg:0.#} kg" : "");
            return quote;
        }

        /// <summary>全新制造报价基线（不涉及回收级）：所有目标 Part 均为缺失件，工时 = 既有 WorkRequired。</summary>
        public static RecoveredStageQuote QuoteNewBuild(CraftDesign? target, RecoveredStageReuseOptions? options = null)
        {
            options ??= new RecoveredStageReuseOptions();
            var quote = new RecoveredStageQuote { stageId = -1, compatible = true, usable = true, fallbackToNewBuild = true };
            Func<string, GroundPartInfo?> lookup = options.PartLookup ?? (_ => null);
            if (target == null)
            {
                quote.compatible = false; quote.usable = false; quote.reason = "缺少目标设计。";
                return quote;
            }
            List<PartPlacement> active = ActiveParts(target);
            quote.targetStageId = options.TargetStageId >= 0 ? options.TargetStageId : FirstStageIdOf(target);
            for (int i = 0; i < active.Count; i++)
            {
                GroundPartInfo? info = lookup(active[i].defName ?? "");
                float work = GroundCraftWork.PartWork(info);
                quote.missingParts.Add(new RecoveredStagePartMatch
                {
                    targetInstanceId = active[i].instanceId ?? "", defName = active[i].defName ?? "",
                    stageId = active[i].stageId, work = work, reused = false
                });
                quote.missingWork += work;
                if (info.HasValue && info.Value.tankCapacityKg > 0f) quote.targetFuelCapacityKg += info.Value.tankCapacityKg;
            }
            quote.fullWork = GroundCraftWork.WorkRequired(target, lookup);
            quote.remainingWork = quote.fullWork;
            quote.summary = $"全新制造「{target.name}」：{quote.missingParts.Count} 件，工时 {quote.fullWork:0.#}。";
            return quote;
        }

        private static RecoveredStageQuote Fallback(RecoveredStageQuote quote, CraftDesign? target, RecoveredStageReuseOptions? options)
        {
            quote.compatible = false;
            quote.usable = false;
            quote.fallbackToNewBuild = true;
            quote.reason = quote.blockers.Count == 0 ? "回收一级不可整级复用。" : string.Join("；", quote.blockers.Select(b => b.message));
            quote.reusedParts.Clear();
            quote.reusedWork = 0f;
            quote.savedWork = 0f;
            quote.reusedFuelKg = 0f;
            quote.missingParts.Clear();
            quote.missingWork = 0f;
            quote.fullWork = 0f;
            quote.remainingWork = 0f;
            quote.targetFuelCapacityKg = 0f;
            if (target != null)
            {
                Func<string, GroundPartInfo?> lookup = options?.PartLookup ?? (_ => null);
                List<PartPlacement> active = ActiveParts(target);
                for (int i = 0; i < active.Count; i++)
                {
                    GroundPartInfo? info = lookup(active[i].defName ?? "");
                    float work = GroundCraftWork.PartWork(info);
                    quote.missingParts.Add(new RecoveredStagePartMatch
                    {
                        targetInstanceId = active[i].instanceId ?? "", defName = active[i].defName ?? "",
                        stageId = active[i].stageId, work = work, reused = false
                    });
                    quote.missingWork += work;
                    if (info.HasValue && info.Value.tankCapacityKg > 0f) quote.targetFuelCapacityKg += info.Value.tankCapacityKg;
                }
                quote.fullWork = GroundCraftWork.WorkRequired(target, lookup);
                quote.remainingWork = quote.fullWork;
            }
            quote.summary = $"回收一级不可整级复用：{quote.reason} 可退化为全新制造（工时 {quote.fullWork:0.#}）。";
            return quote;
        }

        /// <summary>回收级可读摘要（inspect/UI/日志共用；不依赖 Verse）。</summary>
        public static string Describe(RecoveredStageRecord? stage)
        {
            if (stage == null) return "未登记回收一级。";
            string ifaces = stage.interfaces == null || stage.interfaces.Count == 0
                ? "无显式接口" : string.Join(",", stage.interfaces.Select(i => $"{i.id}({i.kind},{i.width:0.##}×{i.height:0.##}m)"));
            string parts = stage.partDefNames == null || stage.partDefNames.Count == 0
                ? "无 Part 信息" : $"{stage.partDefNames.Count} 件：" + string.Join(",", stage.partDefNames);
            string fuel = stage.remainingFuelKg > 0f ? $"剩余燃料 {stage.remainingFuelKg:0.#} kg" : "剩余燃料 0/未上报";
            return $"回收一级 #{stage.stageId}「{stage.label}」 状态={StatusText(stage.status)} 来源={stage.sourceDesignName}"
                + (string.IsNullOrEmpty(stage.sourceRocketDefName) ? "" : $"({stage.sourceRocketDefName})")
                + $" 外廓={stage.width:0.##}×{stage.height:0.##}×{stage.depth:0.##} m 接口={ifaces} Part={parts} {fuel}";
        }
    }
}
