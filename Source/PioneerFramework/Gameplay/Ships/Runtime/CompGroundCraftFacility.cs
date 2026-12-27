using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.GroundAssembly;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 地表装配设施属性（子模组可在 XML 里改角色/工时/转运速度/是否自动总装；
    /// 也可在代码里覆写 CompGroundCraftFacility.DescribeFacility 提供自定义能力与路径锚点）。
    /// </summary>
    public class CompProperties_GroundCraftFacility : CompProperties
    {
        /// <summary>Foundry = 制造；FinalAssembly = 总装；LaunchPad = 发射台。</summary>
        public GroundFacilityRole role = GroundFacilityRole.Foundry;

        /// <summary>制造速率（每秒推进的工时；60 game tick = 1 游戏秒）。仅 Foundry 用。</summary>
        public float workPerSecond = 4f;

        /// <summary>可见转运速度（每格消耗的 game tick）；≥1。</summary>
        public int ticksPerCell = 15;

        /// <summary>总装设施：双方到齐后是否自动总装；false 时等玩家在窗口按「总装」。</summary>
        public bool autoAssemble = true;

        /// <summary>留空时用建筑自身 label。</summary>
        public string facilityLabel = "";

        /// <summary>
        /// 设施实际能力标签（阶段二 §2 / S01）：如 Shipyard（可建造独立 Map 载人飞船/带图船）。
        /// 子模组/XML 可覆写；不改既有 PF_GroundCraft_Foundry 默认能力（保持无船坞）。未知标签忽略，不凭空授予能力。
        /// </summary>
        public List<string> capabilityTags = new();

        public CompProperties_GroundCraftFacility()
        {
            compClass = typeof(CompGroundCraftFacility);
        }
    }

    /// <summary>
    /// 地表装配设施 Comp（挂在新建筑上，不改既有 GroundAssembly 建筑）。
    /// 只做能力声明 + 查表；订单/kit/运输/发射状态全部在 GroundCraftService（随存档持久化）。
    /// 不在地面地图调用 CraftOwnershipService（ownership 只用于太空地图）。
    /// </summary>
    public class CompGroundCraftFacility : ThingComp
    {
        private IntVec3 cachedAnchor = IntVec3.Invalid;
        private bool anchorCached;

        public CompProperties_GroundCraftFacility Props => (CompProperties_GroundCraftFacility)props;

        public GroundFacilityRole Role => Props.role;

        /// <summary>
        /// 设施实际能力 = Props.capabilityTags ∪ 同建筑上 CompCraftCapabilitySource（与阶段二统一能力来源一致）。
        /// 拆除/失去来源后能力消失；子模组可覆写本属性或 DescribeFacility 提供自定义能力。
        /// </summary>
        public virtual CraftCapabilities Capabilities
        {
            get
            {
                CraftCapabilities caps = CraftCapabilityRules.ParseTags(Props.capabilityTags);
                CompCraftCapabilitySource? source = parent?.TryGetComp<CompCraftCapabilitySource>();
                if (source != null) caps |= source.Capabilities;
                return caps;
            }
        }

        public bool HasCapability(CraftCapabilities capability)
            => capability != CraftCapabilities.None && (Capabilities & capability) == capability;

        public string Label => !string.IsNullOrEmpty(Props.facilityLabel)
            ? Props.facilityLabel
            : (parent?.LabelShort ?? parent?.def?.label ?? parent?.def?.defName ?? "地表装配设施");

        public int FacilityId => parent?.thingIDNumber ?? -1;

        public bool IsOperational => parent != null && parent.Spawned && parent.Map != null && !parent.Destroyed;

        /// <summary>转运物的落点/起点格（设施旁最近可走且无建筑格）；供订单路径使用。</summary>
        public IntVec3 TransportAnchorCell
        {
            get
            {
                if (anchorCached && cachedAnchor.IsValid) return cachedAnchor;
                cachedAnchor = GroundFacilityCells.FindTransportAnchor(parent);
                anchorCached = cachedAnchor.IsValid;
                return cachedAnchor;
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            cachedAnchor = IntVec3.Invalid;
            anchorCached = false;
            GroundCraftService.Instance?.RegisterFacility(this);
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            GroundCraftService.Instance?.UnregisterFacility(this);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            cachedAnchor = IntVec3.Invalid;
            anchorCached = false;
        }

        /// <summary>
        /// 子模组扩展点：能力/工时/路径锚点都可覆盖。默认从 Props + 建筑位置/地图尺寸派生。
        /// ⚠ 覆写本方法时必须填 <c>capabilities</c> 且 <c>capabilitiesKnown = true</c>（否则纯核按旧版设施快照兼容处理，
        /// 不会做 Shipyard 门槛拒绝）；普通子模组只需在 XML/Props 写 capabilityTags 即可。
        /// </summary>
        public virtual GroundFacilityInfo DescribeFacility()
        {
            if (parent == null || parent.Map == null || !parent.Spawned || parent.Destroyed)
                return new GroundFacilityInfo
                {
                    facilityId = FacilityId, label = Label, role = Role, exists = false, operational = false,
                    capabilities = Capabilities, capabilitiesKnown = true
                };
            IntVec3 anchor = TransportAnchorCell;
            return new GroundFacilityInfo
            {
                facilityId = FacilityId,
                label = Label,
                mapId = parent.Map.uniqueID,
                cellX = anchor.IsValid ? anchor.x : parent.Position.x,
                cellZ = anchor.IsValid ? anchor.z : parent.Position.z,
                mapWidth = parent.Map.Size.x,
                mapHeight = parent.Map.Size.z,
                role = Role,
                exists = true,
                operational = IsOperational,
                capabilities = Capabilities,
                capabilitiesKnown = true,
                workPerSecond = Props.workPerSecond,
                ticksPerCell = Props.ticksPerCell,
                autoAssemble = Props.autoAssemble
            };
        }

        /// <summary>子模组扩展点：该设施是否愿意承接某类地面制造物。默认按角色判定。</summary>
        public virtual bool CanAcceptRole(GroundCraftRole craftRole) => Role switch
        {
            GroundFacilityRole.Foundry => craftRole == GroundCraftRole.Ship || craftRole == GroundCraftRole.LaunchVehicle || craftRole == GroundCraftRole.Payload,
            GroundFacilityRole.FinalAssembly => true,
            GroundFacilityRole.LaunchPad => craftRole == GroundCraftRole.RocketStack,
            _ => false
        };

        public override string CompInspectStringExtra()
        {
            GroundCraftService? service = GroundCraftService.Instance;
            int count = service != null ? service.CountOrdersForFacility(FacilityId) : 0;
            string s = $"地表装配设施：{GroundCraftWork.FacilityRoleText(Role)}";
            CraftCapabilities caps = Capabilities;
            if (caps != CraftCapabilities.None) s += $"\n设施能力：{CraftCapabilityRules.Describe(caps)}";
            else if (Role == GroundFacilityRole.Foundry) s += "\n设施能力：无（不能建造独立 Map 载人飞船/带图船；需 Shipyard 能力）";
            if (count > 0) s += $"（相关订单 {count}）";
            return s;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra())
                yield return g;
            if (parent?.Faction != Faction.OfPlayer) yield break;
            yield return new Command_Action
            {
                defaultLabel = "地表装配",
                defaultDesc = "打开地表装配窗口：选择设计下单制造、查看订单阶段与失败原因、触发总装与发射。",
                icon = TexCommand.DesirePower,
                action = () => GroundCraftWindowLauncher.Open(this)
            };
        }
    }

    /// <summary>
    /// S01 整箭/普通组装器公共船坞门槛（公共校验入口；CompRocketAssembler / CompAssemblyPad 等既有路径可调用）：
    /// · 整箭设计的「有独立 Map」= RocketDesignSpec.CabinType == Spacecraft；乘员容量 = Σ DesignPartSpec 件数 × ShipPartDef.crewCapacity；
    /// · 有独立 Map 的整箭（含带图火箭）必须由具备 Shipyard 能力的建筑建造；无图整箭（CabinType.None）不要求；
    /// · 能力来源 = 建筑上的 CompGroundCraftFacility.capabilityTags ∪ CompCraftCapabilitySource.capabilityTags；
    ///   缺少来源时按无能力处理（不因「没声明」而放行带图整箭），拒绝原因可读。
    /// 现有 CompRocketAssembler 固定 CabinType.None（无图），因此当前整箭路线天然不触发该门槛；
    /// 若未来开放带图整箭/旧发射台链（CompAssemblyPad 可设 Spacecraft），请在 StartBuild/TryStartBuild 调 CanBuildWholeRocket。
    /// </summary>
    public static class GroundShipyardGate
    {
        /// <summary>建筑实际能力：CompGroundCraftFacility + CompCraftCapabilitySource（两者都没有 = None）。</summary>
        public static CraftCapabilities CapabilitiesOf(Thing? facility)
        {
            if (facility == null) return CraftCapabilities.None;
            CraftCapabilities caps = CraftCapabilities.None;
            CompGroundCraftFacility? ground = facility.TryGetComp<CompGroundCraftFacility>();
            if (ground != null) caps |= ground.Capabilities;
            CompCraftCapabilitySource? source = facility.TryGetComp<CompCraftCapabilitySource>();
            if (source != null) caps |= source.Capabilities;
            return caps;
        }

        /// <summary>整箭设计实际乘员容量（件数 × ShipPartDef.crewCapacity；缺目录按 0，不凭空授予载人能力）。</summary>
        public static float WholeRocketCrewCapacity(RocketDesignSpec? spec, Func<string, ShipPartDef?>? catalogLookup = null)
        {
            if (spec?.parts == null) return 0f;
            catalogLookup ??= name => string.IsNullOrEmpty(name) ? null : DefDatabase<ShipPartDef>.GetNamedSilentFail(name);
            float sum = 0f;
            for (int i = 0; i < spec.parts.Count; i++)
            {
                DesignPartSpec? e = spec.parts[i];
                if (e == null) continue;
                ShipPartDef? def = catalogLookup(e.defName ?? "");
                if (def == null || def.crewCapacity <= 0f) continue;
                sum += def.crewCapacity * Math.Max(1, RocketDesignRules.PartCountOf(e));
            }
            return sum;
        }

        /// <summary>整箭设计是否要求船坞能力（带图整箭一律要求；无图整箭不要求）。</summary>
        public static bool WholeRocketRequiresShipyard(RocketDesignSpec? spec)
            => spec != null && spec.CabinType == RocketCabinType.Spacecraft;

        /// <summary>用显式能力判定整箭能否开工（纯判定；测试/子模组可绕过 Thing 直接用）。</summary>
        public static GroundManufacturingCheck CheckWholeRocketCapabilities(CraftCapabilities actual, RocketDesignSpec? spec,
            Func<string, ShipPartDef?>? catalogLookup = null)
        {
            bool hasMap = WholeRocketRequiresShipyard(spec);
            float crew = WholeRocketCrewCapacity(spec, catalogLookup);
            CraftCapabilities required = hasMap ? CraftCapabilities.Shipyard : CraftCapabilities.None;
            string subject = spec == null ? "整箭设计" : $"整箭设计「{spec.rocketDefName}」";
            GroundManufacturingCheck check = GroundManufacturingGate.CheckCapabilities(required, actual, true, hasMap, crew, subject);
            if (check.allowed && hasMap)
                check.summary = $"{subject} 为带独立 Map 整箭（乘员 {crew:0.#} 人）：建筑能力 {CraftCapabilityRules.Describe(actual)} 满足 Shipyard 要求。";
            return check;
        }

        /// <summary>整箭组装器入口校验：返回 false 时 reason 可直接作为拒绝原因展示/写入 StartBuild 结果。</summary>
        public static bool CanBuildWholeRocket(Thing? assembler, RocketDesignSpec? spec, out string reason,
            Func<string, ShipPartDef?>? catalogLookup = null)
        {
            GroundManufacturingCheck check = CheckWholeRocketCapabilities(CapabilitiesOf(assembler), spec, catalogLookup);
            reason = check.allowed ? "" : check.reason;
            return check.allowed;
        }

        /// <summary>地表分体流程的 CompGroundCraftFacility 入口校验（等价于 GroundFlowEngine 的 S01 门槛；UI/子模组可预检）。</summary>
        public static GroundManufacturingCheck CheckDesignForFacility(CraftDesign? design, CompGroundCraftFacility? facility,
            Func<string, GroundPartInfo?>? partLookup = null)
        {
            if (facility == null)
                return new GroundManufacturingCheck { allowed = false, reason = "制造设施无效。", summary = "制造设施无效。" };
            GroundFacilityInfo info = facility.DescribeFacility();
            return GroundManufacturingGate.Check(design, info, partLookup);
        }
    }

    /// <summary>设施旁转运锚点格查找（纯运行时几何；不依赖地图生成）。</summary>
    public static class GroundFacilityCells
    {
        /// <summary>从设施占格外圈由近到远找第一个可走、无建筑、未迷雾的格；找不到退回设施中心格。</summary>
        public static IntVec3 FindTransportAnchor(Thing? parent)
        {
            if (parent == null || parent.Map == null) return IntVec3.Invalid;
            Map map = parent.Map;
            CellRect rect = parent.OccupiedRect();
            IntVec3 center = rect.CenterCell;
            IntVec3 best = center;
            int bestScore = int.MaxValue;
            for (int r = 1; r <= 8; r++)
            {
                for (int x = rect.minX - r; x <= rect.maxX + r; x++)
                {
                    for (int z = rect.minZ - r; z <= rect.maxZ + r; z++)
                    {
                        bool onRing = x == rect.minX - r || x == rect.maxX + r || z == rect.minZ - r || z == rect.maxZ + r;
                        if (!onRing) continue;
                        IntVec3 c = new IntVec3(x, 0, z);
                        if (!c.InBounds(map) || !c.Walkable(map) || c.Fogged(map)) continue;
                        bool occupiedByBuilding = false;
                        List<Thing> things = map.thingGrid.ThingsListAt(c);
                        for (int i = 0; i < things.Count; i++)
                        {
                            if (things[i] is Building b && !b.Destroyed) { occupiedByBuilding = true; break; }
                        }
                        if (occupiedByBuilding) continue;
                        int score = System.Math.Abs(x - center.x) + System.Math.Abs(z - center.z);
                        if (score < bestScore || (score == bestScore && (z < best.z || (z == best.z && x < best.x))))
                        {
                            best = c;
                            bestScore = score;
                        }
                    }
                }
                if (bestScore < int.MaxValue) break;
            }
            return bestScore < int.MaxValue ? best : center;
        }

        /// <summary>该格是否可被转运物占用（可走、未迷雾、无建筑）。</summary>
        public static bool IsFreeWalkable(Map? map, int x, int z)
        {
            if (map == null) return false;
            IntVec3 c = new IntVec3(x, 0, z);
            if (!c.InBounds(map) || !c.Walkable(map) || c.Fogged(map)) return false;
            List<Thing> things = map.thingGrid.ThingsListAt(c);
            for (int i = 0; i < things.Count; i++)
                if (things[i] is Building b && !b.Destroyed && b.def?.defName != "PF_GroundTransportUnit") return false;
            return true;
        }
    }
}
