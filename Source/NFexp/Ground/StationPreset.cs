using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using Verse;

namespace NFexp.Ground;

/// <summary>
/// T1 首站固定模板：只有一种核心舱（外部件 + 锁定内部布局），无自由编辑。
/// 这里只放设计/任务标识；真实布局在 NFexp/1.7/Defs/Ships 的 DMSNF_CraftModule_Core_Station。
/// </summary>
public static class StationPreset
{
    public const string CoreModuleDefName = "DMSNF_CraftModule_Core_Station";
    public const string CorePartDefName = "DMSNF_StationCore";
    /// <summary>首站/通用对接口建筑 DefName（T6 以其站内位置为人员/货物接收点）。</summary>
    public const string DockingPortDefName = "DMSNF_UniversalDockingPort";
    public const string CoreDesignId = "DMSNF_StationCore_Standard";
    public const string CoreDesignName = "首站核心舱";
    public const string MissionBuildCore = "BuildStationCore";
    public const string MissionTransportCore = "TransportCore";
    public const string TransportDesignName = "首站运载器";
    public const string CarrierDesignId = "DMSNF_ShuttleHeavy";
    public const string HeavyTank = "PF_ShipPart_Tank_Kerolox_Heavy";
    public const string HeavyEngine = "PF_ShipPart_Engine_Lifter_Heavy";

    // 运送成品专用。与单件往返试验共用穿梭段，增加的罐和双发均实际制造、加注并参与飞行。
    public static RocketDesignSpec BuildCarrier()
    {
        RocketDesignSpec design = FirstFlightPreset.BuildShuttle();
        design.parts.Insert(0, new DesignPartSpec
        {
            defName = HeavyTank, category = "tank", quantity = 1, parallelCount = 1, stageId = 0, installPosition = ""
        });
        design.parts.Add(new DesignPartSpec
        {
            defName = HeavyEngine, category = "thruster", quantity = 1, parallelCount = 2, stageId = 0, installPosition = ""
        });
        return design;
    }

    public static bool MatchesCarrier(RocketDesignSpec? design) => FirstFlightPreset.MatchesLayout(design, BuildCarrier());

    /// <summary>首站核心舱外部件设计：单件集成核心（推进/控制/储罐），内部布局由模块 Def 锁定。</summary>
    public static RocketDesignSpec BuildCore() => new()
    {
        rocketDefName = FirstFlightPreset.FinishedRocketDef,
        CabinType = RocketCabinType.None,
        frameSize = 3,
        mapWidth = 60,
        mapHeight = 60,
        fuelAmount = 0f,
        parts = new List<DesignPartSpec>
        {
            new()
            {
                defName = CorePartDefName,
                category = "thruster",
                quantity = 1,
                parallelCount = 1,
                stageId = 0,
                installPosition = ""
            }
        },
        payloads = new List<RocketPayloadSpec>(),
        keepStageIds = new List<int>(),
        recoverableStageIds = new List<int>(),
        parallelIgnitionStageIds = new List<int>(),
        dockingPorts = new List<string>()
    };

    public static bool MatchesCore(RocketDesignSpec? design)
    {
        if (design?.parts == null || design.parts.Count != 1 || design.payloads == null || design.payloads.Count > 0) return false;
        DesignPartSpec p = design.parts[0];
        return p != null && p.defName == CorePartDefName && p.category == "thruster" && p.quantity == 1 && p.parallelCount == 1;
    }

    /// <summary>该船籍是否是尚未部署的首站核心舱（按真实模块记录 + 设计快照，不看名字）。</summary>
    public static bool IsCoreProduct(CraftRecord? craft)
    {
        if (craft == null || craft.mapId >= 0) return false;
        if (craft.assemblyDesign?.parts?.Any(p => p != null && p.defName == CorePartDefName) != true) return false;
        CraftModulePayload? payload = CraftDeploymentService.Instance?.FindPayload(craft.craftId);
        return payload != null && !payload.deployed && payload.category == CraftModuleCategory.Core
            && string.Equals(payload.moduleDefName, CoreModuleDefName, StringComparison.Ordinal);
    }

    /// <summary>核心舱 Def 的固定布局与约束（构造时现场解析，不缓存 Def 数据库）。</summary>
    public static CraftModuleDef? CoreModuleDef => DefDatabase<CraftModuleDef>.GetNamedSilentFail(CoreModuleDefName);

    public static bool ModuleDefValid(out string reason)
    {
        CraftModuleDef? def = CoreModuleDef;
        if (def == null) { reason = "缺少首站核心舱模块 Def：" + CoreModuleDefName; return false; }
        if (def.category != CraftModuleCategory.Core) { reason = "首站核心舱模块类别不是 Core。"; return false; }
        if (def.resultKind != CraftKind.Station) { reason = "首站核心舱模块 resultKind 必须是 Station。"; return false; }
        string method = def.deploymentMethod ?? "";
        if (!string.Equals(method, ModuleDeploymentRules.DeploymentMethodIndependentMap, StringComparison.Ordinal))
        {
            reason = "首站核心舱模块 deploymentMethod 必须是 independent_map。";
            return false;
        }
        if (def.layout == null || def.layout.cells == null || def.layout.cells.Count == 0)
        {
            reason = "首站核心舱模块缺少锁定布局。";
            return false;
        }
        reason = "";
        return true;
    }
}
