using System;
using System.Collections.Generic;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using RimWorld;
using Verse;

namespace NFexp.Ground
{
    /// <summary>
    /// 首飞预设（交接稿 §2.3）：单级双发，箭本体 6.7 t / 630 钢铁 / 18 工业零部件；
    /// 结构：载荷舱 → 控制核心 → 100 t 化学推进剂罐 → 小推力发动机 ×2（并联，同一轴向站）。
    /// 同时定义简易台的探空预设（单件“探空试验段”：同一推进参数，10 t 罐 + 载荷舱 + 控制核心 + 引擎）。
    /// 纯数据；Def 是否存在/材料/质量在运行时由 PFL DefDatabase 与 GroundOrderRules 校验。
    /// </summary>
    public static class FirstFlightPreset
    {
        public const string DesignId = "DMSNF_FirstFlight_SingleStageTwin";
        public const string DesignName = "首飞试验箭 · 单级双发";
        public const string SoundingDesignId = "DMSNF_Sounding_SingleStage";
        public const string SoundingDesignName = "探空试验箭 · 单级";
        public const string FinishedRocketDef = "PF_FinishedAssemblyRocket";

        public const string PartPayloadBay = "PF_ShipPart_PayloadBay_Debug";
        public const string PartControlCore = "PF_ShipPart_ControlCore_Debug";
        public const string PartTankMedium = "PF_ShipPart_Tank_Kerolox_Medium";
        public const string PartTankDebug = "PF_ShipPart_Tank_Debug";
        public const string PartEngineSmall = "PF_ShipPart_Engine_Lifter_Small";
        public const string PartSoundingVehicle = "DMSNF_SoundingVehicle";
        /// <summary>R3 再入/穿梭试验用单件载具（100 t 罐 + 1.2 MN 单机 + 载荷舱 + 控制核心；见 Defs/ShipParts/NFexp_Reentry.xml）。</summary>
        public const string PartReentryVehicle = "DMSNF_ReentryVehicle";
        /// <summary>R5 对接试验用接口模块（物理上为船体一件；对接接口登记到 CraftRecord，见 AerospaceGroundService）。</summary>
        public const string PartDockingModule = "DMSNF_DockingModule";

        public const string MissionOrbital = "Orbital";
        public const string MissionSounding = "Sounding";
        public const string MissionReentry = "Reentry";
        public const string MissionShuttle = "Shuttle";
        public const string PartShuttleVehicle = "DMSNF_ShuttleVehicle";
        public const string ReentryDesignId = "DMSNF_ReentryTest";
        public const string ReentryDesignName = "再入试验箭 · 单级";
        public const string ShuttleDesignId = "DMSNF_ShuttleTest";
        public const string ShuttleDesignName = "穿梭试验箭 · 单级";
        public const string DockingDesignId = "DMSNF_DockingTester";
        public const string DockingDesignName = "对接试验箭 · 单级双发带接口";

        public static bool MatchesFirstFlight(RocketDesignSpec? design) => MatchesLayout(design, BuildFirstFlight());

        public static bool MatchesLayout(RocketDesignSpec? design, RocketDesignSpec preset)
        {
            if (design?.parts == null || design.payloads == null || design.keepStageIds == null ||
                design.recoverableStageIds == null || design.parallelIgnitionStageIds == null || design.dockingPorts == null)
                return false;
            if (design.parts.Count != preset.parts.Count || design.payloads.Count > 0 ||
                design.frameSize != preset.frameSize || design.CabinType != preset.CabinType ||
                design.keepStageIds.Count != 0 || design.recoverableStageIds.Count != 0 ||
                design.parallelIgnitionStageIds.Count != 0 || design.dockingPorts.Count != 0) return false;
            for (int i = 0; i < preset.parts.Count; ++i)
            {
                var a = design.parts[i];
                var b = preset.parts[i];
                if (a == null || a.defName != b.defName || a.category != b.category || a.parallelCount != b.parallelCount || a.quantity != b.quantity ||
                    a.stageId != b.stageId || a.parentIndex != b.parentIndex || a.useExplicitPose || a.useShapeOverride ||
                    a.blockId != b.blockId || !Equals(a.installPosition, b.installPosition)) return false;
            }
            return true;
        }

        public static RocketDesignSpec BuildFirstFlight() => new RocketDesignSpec
        {
            rocketDefName = FinishedRocketDef,
            CabinType = RocketCabinType.None,
            frameSize = 3,
            mapWidth = 50,
            mapHeight = 50,
            fuelAmount = 0f,
            parts = new List<DesignPartSpec>
            {
                Part(PartPayloadBay, "payload-bay", 1, 1, 0),
                Part(PartControlCore, "control", 1, 1, 0),
                Part(PartTankMedium, "tank", 1, 1, 0),
                Part(PartEngineSmall, "thruster", 1, 2, 0)
            },
            payloads = new List<RocketPayloadSpec>(),
            keepStageIds = new List<int>(),
            recoverableStageIds = new List<int>(),
            parallelIgnitionStageIds = new List<int>(),
            dockingPorts = new List<string>()
        };

        public static RocketDesignSpec BuildSounding() => new RocketDesignSpec
        {
            rocketDefName = FinishedRocketDef,
            CabinType = RocketCabinType.None,
            frameSize = 3,
            mapWidth = 50,
            mapHeight = 50,
            fuelAmount = 0f,
            // 探空必须真实返回并安全落地：PFL 的多 part 无图编队触地一律残骸，
            // 所以探空预设改用单件“探空试验段”（引擎+10t 罐+载荷舱+控制核心，
            // 同一套 Engine_Lifter_Small 参数与 Chemfuel 换算；见 Defs/ShipParts/NFexp_Sounding.xml）。
            parts = new List<DesignPartSpec>
            {
                Part(PartSoundingVehicle, "thruster", 1, 1, 0)
            },
            payloads = new List<RocketPayloadSpec>(),
            keepStageIds = new List<int>(),
            recoverableStageIds = new List<int>(),
            parallelIgnitionStageIds = new List<int>(),
            dockingPorts = new List<string>()
        };

        /// <summary>
        /// 再入/穿梭试验预设（R3）：单件“再入试验段”（100 t 化学推进剂、单台 1.2 MN 集成机、载荷舱、控制核心）。
        /// 为什么单件：PFL 多 part 无图编队触地仍判残骸；本载具走 PFL 正常入轨（LaunchFromGround）→ NFexp 离轨/再入制导 →
        /// 单件 PFL 安全接地（GroupSafelyLanded / LandGroup）→ 载荷回收 → 提交 ReentrySuccess/Reentry（A5）。
        /// 单机 massFlowRate=400 等效双发 1.2 MN（单 part 只能挂一个 EngineComponentData）；ve 3000 与首飞同族。
        /// </summary>
        public static RocketDesignSpec BuildReentry() => new RocketDesignSpec
        {
            rocketDefName = FinishedRocketDef,
            CabinType = RocketCabinType.None,
            frameSize = 3,
            mapWidth = 50,
            mapHeight = 50,
            fuelAmount = 0f,
            parts = new List<DesignPartSpec>
            {
                Part(PartReentryVehicle, "thruster", 1, 1, 0)
            },
            payloads = new List<RocketPayloadSpec>(),
            keepStageIds = new List<int>(),
            recoverableStageIds = new List<int>(),
            parallelIgnitionStageIds = new List<int>(),
            dockingPorts = new List<string>()
        };

        /// <summary>穿梭飞行预设（A9 活动开放；载具同再入/穿梭试验段族）：单件 DMSNF_ShuttleVehicle，执行入轨→离轨→再入→安全回收往返。</summary>
        public static RocketDesignSpec BuildShuttle() => new RocketDesignSpec
        {
            rocketDefName = FinishedRocketDef,
            CabinType = RocketCabinType.None,
            frameSize = 3,
            mapWidth = 50,
            mapHeight = 50,
            fuelAmount = 0f,
            parts = new List<DesignPartSpec>
            {
                Part(PartShuttleVehicle, "thruster", 1, 1, 0)
            },
            payloads = new List<RocketPayloadSpec>(),
            keepStageIds = new List<int>(),
            recoverableStageIds = new List<int>(),
            parallelIgnitionStageIds = new List<int>(),
            dockingPorts = new List<string>()
        };

        /// <summary>设计是否为 A9 穿梭飞行预设（单件 DMSNF_ShuttleVehicle）。</summary>
        public static bool MatchesShuttle(RocketDesignSpec? design)
        {
            if (design?.parts == null || design.parts.Count != 1 || design.payloads == null || design.payloads.Count > 0) return false;
            DesignPartSpec p = design.parts[0];
            return p != null && p.defName == PartShuttleVehicle && p.category == "thruster" && p.quantity == 1 && p.parallelCount == 1;
        }

        /// <summary>

        /// 对接试验预设（R5）：在首飞单级双发基础上加一件“对接接口模块”（DMSNF_DockingModule）。
        /// 飞行物理仍是四类五件 + 接口模块；落地不回收（对接在轨），接口登记到 CraftRecord 后由
        /// CraftDockingService 机械对接；A6 由 FollowUpMissions.ObserveDocking 结算。
        /// </summary>
        public static RocketDesignSpec BuildDockingTester() => new RocketDesignSpec
        {
            rocketDefName = FinishedRocketDef,
            CabinType = RocketCabinType.None,
            frameSize = 3,
            mapWidth = 50,
            mapHeight = 50,
            fuelAmount = 0f,
            parts = new List<DesignPartSpec>
            {
                Part(PartDockingModule, "misc", 1, 1, 0),
                Part(PartPayloadBay, "payload-bay", 1, 1, 0),
                Part(PartControlCore, "control", 1, 1, 0),
                Part(PartTankMedium, "tank", 1, 1, 0),
                Part(PartEngineSmall, "thruster", 1, 2, 0)
            },
            payloads = new List<RocketPayloadSpec>(),
            keepStageIds = new List<int>(),
            recoverableStageIds = new List<int>(),
            parallelIgnitionStageIds = new List<int>(),
            dockingPorts = new List<string>()
        };

        /// <summary>设计是否为 R2 探空预设（单件 DMSNF_SoundingVehicle）。</summary>
        public static bool MatchesSoundingDesign(RocketDesignSpec? design)
        {
            if (design?.parts == null || design.parts.Count != 1 || design.payloads == null || design.payloads.Count > 0) return false;
            DesignPartSpec p = design.parts[0];
            return p != null && p.defName == PartSoundingVehicle && p.category == "thruster" && p.quantity == 1 && p.parallelCount == 1;
        }

        /// <summary>设计是否为 R3 再入/穿梭试验预设（单件 DMSNF_ReentryVehicle；不比较运行时 fuelAmount/payloads）。</summary>
        public static bool MatchesReentry(RocketDesignSpec? design)
        {
            if (design?.parts == null || design.parts.Count != 1 || design.payloads == null || design.payloads.Count > 0) return false;
            DesignPartSpec p = design.parts[0];
            return p != null && p.defName == PartReentryVehicle && p.category == "thruster" && p.quantity == 1 && p.parallelCount == 1;
        }

        /// <summary>设计是否为 R5 对接试验预设（首飞四行 + 对接接口模块一行，顺序固定）。</summary>
        public static bool MatchesDockingTester(RocketDesignSpec? design) => MatchesLayout(design, BuildDockingTester());

        private static DesignPartSpec Part(string defName, string category, int quantity, int parallelCount, int stageId)
            => new DesignPartSpec
            {
                defName = defName,
                category = category,
                quantity = quantity,
                parallelCount = parallelCount,
                installPosition = "",
                stageId = stageId,
                blockId = 0,
                useExplicitPose = false,
                parentIndex = -1
            };

        public static RocketDesignSpec? DesignForMission(string missionKind)
            => missionKind == MissionSounding ? BuildSounding()
             : missionKind == MissionOrbital ? BuildFirstFlight()
             : missionKind == MissionReentry ? BuildReentry()
             : missionKind == MissionShuttle ? BuildShuttle()
             : null;

        public static string DesignIdFor(string missionKind)
            => missionKind == MissionSounding ? SoundingDesignId
             : missionKind == MissionReentry ? ReentryDesignId
             : missionKind == MissionShuttle ? ShuttleDesignId
             : DesignId;

        public static string DesignNameFor(string missionKind)
            => missionKind == MissionSounding ? SoundingDesignName
             : missionKind == MissionReentry ? ReentryDesignName
             : missionKind == MissionShuttle ? ShuttleDesignName
             : DesignName;

        /// <summary>深拷贝设计规格（下单时工位保存副本；发射时再拷一份给 PFL，不共享可变列表）。</summary>
        public static RocketDesignSpec Clone(RocketDesignSpec? source)
        {
            var copy = new RocketDesignSpec
            {
                rocketDefName = source?.rocketDefName ?? FinishedRocketDef,
                CabinType = source?.CabinType ?? RocketCabinType.None,
                frameSize = source?.frameSize ?? 3,
                mapWidth = source?.mapWidth ?? 50,
                mapHeight = source?.mapHeight ?? 50,
                fuelAmount = source?.fuelAmount ?? 0f,
                parts = new List<DesignPartSpec>(),
                payloads = new List<RocketPayloadSpec>(),
                keepStageIds = new List<int>(source?.keepStageIds ?? new List<int>()),
                recoverableStageIds = new List<int>(source?.recoverableStageIds ?? new List<int>()),
                parallelIgnitionStageIds = new List<int>(source?.parallelIgnitionStageIds ?? new List<int>()),
                dockingPorts = new List<string>(source?.dockingPorts ?? new List<string>())
            };
            if (source?.parts != null)
            {
                foreach (DesignPartSpec p in source.parts)
                {
                    if (p == null) continue;
                    copy.parts.Add(new DesignPartSpec
                    {
                        defName = p.defName, category = p.category, quantity = p.quantity, parallelCount = p.parallelCount,
                        installPosition = p.installPosition, stageId = p.stageId, blockId = p.blockId,
                        useExplicitPose = p.useExplicitPose, localPosition = p.localPosition,
                        localRotation = p.localRotation, parentIndex = p.parentIndex,
                        useShapeOverride = p.useShapeOverride, shapeOverride = p.shapeOverride
                    });
                }
            }
            if (source?.payloads != null)
            {
                foreach (RocketPayloadSpec p in source.payloads)
                {
                    if (p == null) continue;
                    copy.payloads.Add(new RocketPayloadSpec { defName = p.defName, installPosition = p.installPosition, quantity = p.quantity });
                }
            }
            return copy;
        }

        /// <summary>把预设写入现有设计对象（PFL 的 Design 是只读引用属性，只能就地改字段）。</summary>
        public static void ApplyInto(RocketDesignSpec target, RocketDesignSpec source)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (source == null) throw new ArgumentNullException(nameof(source));
            RocketDesignSpec copy = Clone(source);
            target.rocketDefName = copy.rocketDefName;
            target.CabinType = copy.CabinType;
            target.frameSize = copy.frameSize;
            target.mapWidth = copy.mapWidth;
            target.mapHeight = copy.mapHeight;
            target.fuelAmount = copy.fuelAmount;
            target.parts = copy.parts;
            target.payloads = copy.payloads;
            target.keepStageIds = copy.keepStageIds;
            target.recoverableStageIds = copy.recoverableStageIds;
            target.parallelIgnitionStageIds = copy.parallelIgnitionStageIds;
            target.dockingPorts = copy.dockingPorts;
        }

        /// <summary>首飞设计摘要（材料/质量来自运行期 Def 查询；缺 Def 明确报缺失）。</summary>
        public static string DescribeDesign(RocketDesignSpec? design, out string missing)
        {
            missing = "";
            if (design == null || design.parts == null || design.parts.Count == 0)
            {
                missing = "设计为空";
                return "（空设计）";
            }
            double dry = 0, steel = 0, comps = 0;
            int parts = 0;
            foreach (DesignPartSpec entry in design.parts)
            {
                if (entry == null) continue;
                ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(entry.defName);
                if (def == null) { missing = "缺少部件定义：" + entry.defName; return "（设计含未知部件）"; }
                int count = PioneerFramework.GroundAssembly.RocketDesignRules.PartCountOf(entry);
                parts += count;
                dry += def.massKg * count;
                if (def.assemblyCost != null)
                {
                    foreach (ThingDefCountClass line in def.assemblyCost)
                    {
                        if (line?.thingDef == null) continue;
                        if (line.thingDef.defName == "Steel") steel += line.count * count;
                        else if (line.thingDef.defName == "ComponentIndustrial") comps += line.count * count;
                    }
                }
            }
            return $"{design.parts.Count} 行 / {parts} 件 · 干重 {dry / 1000.0:F2} t · 钢铁 {steel:0} / 工业零部件 {comps:0}";
        }
    }
}