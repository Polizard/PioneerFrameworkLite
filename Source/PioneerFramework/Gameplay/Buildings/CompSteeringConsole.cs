using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 操舵台建筑 Comp 的配置。挂在操舵台 ThingDef 的 comps 列表里。
    /// </summary>
    public class CompProperties_SteeringConsole : CompProperties
    {
        public CompProperties_SteeringConsole()
        {
            compClass = typeof(CompSteeringConsole);
        }
    }

    /// <summary>
    /// 操舵台：船上存在 ≥1 台完好操舵台 → 激活该船手动操舵（选中建筑 → Gizmo「打开操舵」→ Window_Steering）。
    /// 与推进器/储罐同模式：本身不存数据，功能由 SpaceMapComp + 空间层 SteeringController 驱动。
    /// </summary>
    public class CompSteeringConsole : ThingComp
    {
        /// <summary>目标地图上是否有完好操舵台（开窗条件 / 每帧有效性校验）。null 图 = 没有（无 Map 编队谈不上操舵台）。</summary>
        public static bool HasConsole(Map? map)
        {
            if (map == null) return false;
            var comps = map.GetComponent<SpaceMapComp>();
            if (comps == null) return false;
            foreach (var thing in map.listerThings.ThingsInGroup(ThingRequestGroup.BuildingArtificial))
            {
                if (thing.Destroyed || thing.IsBrokenDown()) continue;
                if (thing.TryGetComp<CompSteeringConsole>() != null)
                    return true;
            }
            return false;
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (var g in base.CompGetGizmosExtra()) yield return g;
            var command = new Command_Action
            {
                defaultLabel = "打开操舵",
                defaultDesc = "打开手动操舵界面：平移/旋转键控、动作组、姿态对准（KSP 式）。",
                // ⚠ 原路径 `Things/Building/Ship/ShipSensorCluster` **不存在** ⇒ 每画一次按钮吐一行红字
                // （2026-10-07 用户"看红字"：实测 871 行）。这里改用**已加载的引用**，不会再有不存在的路径。
                icon = TexCommand.Draft,
                action = OpenSteeringWindow
            };
            // G-02：地面（无 SpaceMapComp）与未绑定 owner 的口袋图不允许开操舵；
            // 按钮置灰并在 tooltip 写出明确原因，不再让点击静默吞掉。
            if (!TryResolveSteeringGroup(parent?.Map, out _, out string reason))
                command.Disable(reason);
            yield return command;

            // [③ + A8] 船上控制台（2026-10-07 用户点名"UI 要在控制台上、别挂在罐子上"）：
            // 同一个 Comp 上再加一个入口（**新窗口在本线自己的文件里**，不动本窗口的布局）。
            var console = PropulsionGizmo.TryMake(this);
            if (console != null) yield return console;
        }

        /// <summary>
        /// 解析操舵台所在图的飞船 group；失败时给出面向玩家的明确原因（不静默）。
        /// 地面/殖民地地图没有 SpaceMapComp ⇒ 未起飞；pocket 图必须有 ownerEntityId → Entity.GroupId。
        /// </summary>
        internal static bool TryResolveSteeringGroup(Map? map, out int groupId, out string reason)
        {
            groupId = -1;
            reason = "";
            if (map == null)
            {
                reason = "操舵台没有地图。";
                return false;
            }
            // 地面/殖民地地图可能在落地时被加过 SpaceMapComp（LandingMapTransferService.TryPlace），
            // 不能拿“有没有 SpaceMapComp”来区分地面与船内景；船内景/空间站地图统一是 pocket map。
            if (!map.IsPocketMap)
            {
                reason = "飞船尚未起飞：地面阶段不能操舵。";
                return false;
            }
            var mapComp = map.GetComponent<SpaceMapComp>();
            if (mapComp == null)
            {
                reason = "操舵台所在的飞船内景缺少 SpaceMapComp，无法解析飞船。";
                return false;
            }
            var spaceGame = Current.Game?.GetComponent<SpaceGameComp>();
            if (spaceGame == null)
            {
                reason = "SpaceGameComp 未加载，无法操舵。";
                return false;
            }
            var entity = spaceGame.GetEntityById(mapComp.ownerEntityId);
            if (entity == null)
            {
                reason = "操舵台未关联飞船（缺 ownerEntityId）。";
                return false;
            }
            if (entity.GroupId < 0)
            {
                reason = "操舵台关联的飞船不在任何 group 中。";
                return false;
            }
            groupId = entity.GroupId;
            return true;
        }

        internal void OpenSteeringWindow()
        {
            if (!TryResolveSteeringGroup(parent?.Map, out int groupId, out string reason))
            {
                Messages.Message(reason, MessageTypeDefOf.RejectInput);
                return;
            }

            var old = Find.WindowStack.WindowOfType<Window_Steering>();
            old?.Close();
            if (SteeringController.IsOpen) Window_Steering.StopControl();
            SteeringController.Open(groupId);
            Find.WindowStack.Add(new Window_Steering());
        }
    }
}
