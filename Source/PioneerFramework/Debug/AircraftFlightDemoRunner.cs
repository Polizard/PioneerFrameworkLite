using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// B6b：完整飞行模式的单 part 小飞机入口（真实重力、真实碰撞、手动键/SAS/前向油门；不走 B3d 测试保持）。
    /// 仍放在调试菜单；正式建造/发射入口后续批。
    /// </summary>
    public static class AircraftFlightDemoRunner
    {
        private static int lastGroupId = -1;

        public static int LastGroupId => lastGroupId;

        public static void Run()
        {
            var sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null)
            {
                Log.Warning("[B2b2飞机] 不在太空场景（缺 SpaceGameComp）");
                return;
            }
            var group = DebugShipSpawner.SpawnAircraftFlightDemo();
            if (group == null)
            {
                Log.Error("[B2b2飞机] 真实飞行生成失败（见前一条日志）");
                return;
            }
            lastGroupId = group.GroupId;
            // B6f：无 Map 飞机没有操舵台，自动打开手动操舵 HUD，避免玩家找不到入口。
            if (SteeringController.IsOpen && SteeringController.GroupId != group.GroupId)
                Window_Steering.StopControl();
            if (!SteeringController.IsOpen || SteeringController.GroupId != group.GroupId)
                SteeringController.Open(group.GroupId, true);
            if (Find.WindowStack.WindowOfType<Window_Steering>() == null)
                Find.WindowStack.Add(new Window_Steering(false, false));
            Log.Message($"[B2b2飞机] 真实飞行 G{group.GroupId}：重力开启、exemptPlanetCollision=false、"
                + "无 B3d 引力掩码/姿态保持；选中后手动旋转键、前进键油门、SAS 可切换。");
            Messages.Message("单part小飞机（真实飞行）已生成：在 PFView 选中 → 手动操舵（无 Map 飞行控制 HUD），"
                + "手动旋转键 + 前进油门 + SAS；重力开启，会掉。", MessageTypeDefOf.TaskCompletion, false);
        }
    }
}
