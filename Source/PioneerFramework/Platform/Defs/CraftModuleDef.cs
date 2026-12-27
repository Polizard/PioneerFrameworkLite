using System;
using System.Collections.Generic;
using System.Numerics;
using PioneerFramework.Ships;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 预制舱/模块 Def（阶段二 §1：核心舱与扩建舱段部署前均为无 Map 载荷）。
    /// 纯数据声明：布局（甲板格/屋顶/建筑/外部 Part）、乘员容量、载荷燃料容量、默认部署条件与方式。
    /// 运行时不把居住/船坞能力写死在船籍：能力来自真实建筑/设备（CompCraftCapabilitySource）与已装 Part；
    /// 拆除设备后 CraftCapabilityService 扫描结果自然失去能力。
    /// 说明：CraftModuleDef 本身不是 ThingDef，不进建造菜单；制造成“无 Map 载荷”走 CraftDeploymentService.CreatePayload
    /// （或子模组制造/转运流程在完工后绑定同一 CraftRecord）。
    /// </summary>
    public class CraftModuleDef : Def
    {
        /// <summary>模块类别：核心舱（建立独立地图）或扩建舱段（在宿主图上在轨组装）。</summary>
        public CraftModuleCategory category = CraftModuleCategory.Core;

        /// <summary>部署布局：cells（甲板/屋顶）、buildings（墙/门/家具/设备）、parts（外部 Part）。</summary>
        public CraftLayoutSnapshot layout = new();

        /// <summary>模块提供的乘员容量（部署前无图载人艇/核心舱载荷可走运输舱式容纳）。</summary>
        public float crewCapacity;

        /// <summary>模块载荷级燃料容量（kg；0 = 无）。仅无图载荷阶段使用；部署后以真实储罐/已装件为准。</summary>
        public float fuelCapacityKg;
        public string propellantDefName = "";

        /// <summary>默认部署条件：宿主必须具备的能力标签（如 "Expansion"；按 CraftCapabilityRules 解析）。</summary>
        public List<string> requiredHostCapabilities = new();

        /// <summary>默认部署条件：宿主地图上必须真实存在的建筑/设备 DefName（拆除/摧毁后部署被拒绝）。</summary>
        public List<string> requiredFacilityDefNames = new();

        /// <summary>默认部署条件：扩建是否要求宿主已有已部署核心舱/居住能力。核心舱忽略。</summary>
        public bool requiresHostCore = true;

        /// <summary>默认部署条件：扩建对宿主地图尺寸的技术下限（0 = 不要求）。</summary>
        public int minHostMapWidth;
        public int minHostMapHeight;

        /// <summary>部署方式（空 = 按类别默认：核心 independent_map，扩建 in_place_attach）；未知方式默认拒绝。</summary>
        public string deploymentMethod = "";

        /// <summary>核心部署后的船籍分类（默认 Station；仅用于检索/显示，能力判定只看 CraftCapabilityService）。</summary>
        public CraftKind resultKind = CraftKind.Station;

        /// <summary>模块说明/备注（原样保留，供载荷记录/UI 显示；不参与规则推断）。</summary>
        public List<string> notes = new();

        /// <summary>转成纯核可用的模块声明（深拷贝布局；补全布局尺寸/船体 bounds；不保留运行态地图）。</summary>
        public CraftModuleSpec ToSpec()
        {
            var spec = new CraftModuleSpec
            {
                defName = defName ?? "",
                label = label ?? "",
                description = description ?? "",
                category = category,
                crewCapacity = crewCapacity,
                fuelCapacityKg = fuelCapacityKg,
                propellantDefName = propellantDefName ?? "",
                requiresHostCore = requiresHostCore,
                minHostMapWidth = minHostMapWidth,
                minHostMapHeight = minHostMapHeight,
                deploymentMethod = string.IsNullOrEmpty(deploymentMethod)
                    ? (category == CraftModuleCategory.Core
                        ? ModuleDeploymentRules.DeploymentMethodIndependentMap
                        : ModuleDeploymentRules.DeploymentMethodInPlaceAttach)
                    : deploymentMethod,
                resultKind = resultKind
            };
            if (requiredHostCapabilities != null) spec.requiredHostCapabilities.AddRange(requiredHostCapabilities);
            if (requiredFacilityDefNames != null) spec.requiredFacilityDefNames.AddRange(requiredFacilityDefNames);
            if (notes != null) spec.notes.AddRange(notes);
            CraftLayoutSnapshot cloned = ModuleDeploymentCodec.CloneLayout(layout);
            if (cloned.width <= 0) cloned.width = cloned.EffectiveWidth;
            if (cloned.height <= 0) cloned.height = cloned.EffectiveHeight;
            cloned.hull ??= new CraftHullSpec();
            cloned.hull.bounds = new Vector3(Math.Max(1, cloned.EffectiveWidth), 4f, Math.Max(1, cloned.EffectiveHeight));
            // 部署前是纯布局快照，不携带已生成地图。
            cloned.hull.hasMap = false;
            cloned.hull.mapWidth = 0;
            cloned.hull.mapHeight = 0;
            if (string.IsNullOrEmpty(cloned.sourceName)) cloned.sourceName = label ?? "";
            spec.layout = cloned;
            return spec;
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors()) yield return error;
            if (layout == null) yield return "CraftModuleDef.layout must not be null.";
            else if (layout.cells == null || layout.cells.Count == 0) yield return "CraftModuleDef.layout requires at least one deck cell.";
            if (crewCapacity < 0f) yield return "CraftModuleDef.crewCapacity must not be negative.";
            if (fuelCapacityKg < 0f) yield return "CraftModuleDef.fuelCapacityKg must not be negative.";
        }
    }
}
