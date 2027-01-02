using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>阶段二总控窗口入口（玩家/调试统一入口；不替代各子窗口）。</summary>
    public static class StageTwoWindowLauncher
    {
        public static Window_SpaceProgram Open() => new Window_SpaceProgram();

        public static void Show()
        {
            if (Current.Game == null)
            {
                Messages.Message("当前没有进行中的游戏，无法打开航天计划面板。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            if (Find.WindowStack == null)
            {
                Messages.Message("窗口系统不可用，无法打开航天计划面板。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            Find.WindowStack.Add(Open());
        }
    }

    /// <summary>
    /// 阶段二「航天计划」总控（窗口布局不是本阶段裁定内容；这里是功能导航与 S01–S09 验收入口）：
    /// · 真实玩家窗口：任务编排、设计图库、统一管理、地表总装；
    /// · 其余模块（飞行/并入分离/舱段/加注/回收/在轨工程）通过本面板调用公开服务与调试夹具；
    /// · 所有按钮只调用公开服务/夹具，不在 UI 里复制能力或规则；失败原因由服务返回并显示。
    /// 未在游戏内人工验收（见阶段二交付说明）。
    /// </summary>
    public sealed class Window_SpaceProgram : Window
    {
        private Vector2 scroll;
        private string lastAction = "选择下方入口；阶段二所有操作都会给出成功结果或具体拒绝原因（同时写入日志/消息）。";

        public override Vector2 InitialSize => new(Mathf.Min(1020f, UI.screenWidth - 32f), Mathf.Min(780f, UI.screenHeight - 32f));

        public Window_SpaceProgram()
        {
            doCloseX = true;
            closeOnCancel = true;
            absorbInputAroundWindow = true;
            preventCameraMotion = true;
            draggable = true;
        }

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 30f), "先驱框架 · 航天计划（阶段二）");
            Text.Font = GameFont.Small;
            GUI.color = new Color(0.72f, 0.76f, 0.82f, 1f);
            Widgets.Label(new Rect(0f, 28f, inRect.width, 40f), "任务编排 / 设计图 / 飞行与观看 / 并入分离 / 预制舱与加注 / 回收复用 / 控制与在轨工程。真实窗口与验收入口并列；布局尚未定稿。");
            GUI.color = Color.white;

            var outer = new Rect(0f, 72f, inRect.width, inRect.height - 112f);
            float viewW = outer.width - 18f;
            float contentH = 1500f;
            Widgets.BeginScrollView(outer, ref scroll, new Rect(0f, 0f, viewW, contentH));
            float y = 0f;

            Section(ref y, viewW, "一、已就绪的玩家窗口", new (string, Action)[]
            {
                ("任务编排（模板/下达/批量/暂停删除）", () => OpenWindow(() => MissionWindowLauncher.Show())),
                ("设计图库（导入导出/缺依赖/替换恢复）", () => OpenWindow(() => BlueprintLibraryWindowLauncher.Open())),
                ("统一管理（资产/历史/异常/能力/追溯）", () => OpenWindow(() => ProgramManagementWindowLauncher.Show())),
                ("地表总装窗口（制造/转运/总装/发射）", () => OpenWindow(CraftFrameworkDebugActions.OpenGroundCraftPanel)),
                ("船坞窗口（当前图首座船坞）", () => OpenWindow(CraftFrameworkDebugActions.OpenCurrentShipyard)),
                ("离坞/对接/分离窗口", () => OpenWindow(() => CraftDockingLauncher.Show()))
            });

            Section(ref y, viewW, "二、任务与飞行（S05 / S06）", new (string, Action)[]
            {
                ("S06：注册示例预设并批量下达三艘成品", StageTwoDebugActionsMissions.DemoS06Batch),
                ("S06：补授通信能力后重试受阻实例", StageTwoDebugActionsMissions.RetryS06BatchAfterGrant),
                ("S06：推进全部任务一步", StageTwoDebugActionsMissions.AdvanceAllMissions),
                ("S05：默认程序发射演示（带观看）", () => StageTwoDebugActionsFlight.LaunchDefaultProgram(true)),
                ("S05：手动接管当前任务", StageTwoDebugActionsFlight.TakeOverCurrentMission),
                ("S05：交还控制权（按真实状态继续）", StageTwoDebugActionsFlight.ReturnControlCurrentMission),
                ("S05：退出观看（不中止任务/不切控制）", StageTwoDebugActionsFlight.ExitViewingCurrentMission),
                ("S05：重新开始观看当前任务", StageTwoDebugActionsFlight.StartViewingCurrentMission),
                ("S05：查看任务与分项结果（写日志）", StageTwoDebugActionsFlight.InspectMissions),
                ("S05：记录一级回收成功（不覆盖入轨）", () => StageTwoDebugActionsFlight.ReportDemoRecoveryOutcome(true)),
                ("S05：记录一级回收失败（不覆盖入轨）", () => StageTwoDebugActionsFlight.ReportDemoRecoveryOutcome(false))
            });

            Section(ref y, viewW, "三、预制舱段、无图载人、加注（S01 / §2）", new (string, Action)[]
            {
                ("创建未部署核心舱载荷（无 Map）", StageTwoDebugActionsDeployment.CreateCorePayloadDemo),
                ("部署核心舱为独立基地（真实布局）", StageTwoDebugActionsDeployment.DeployCoreDemo),
                ("创建未部署扩建舱段载荷", StageTwoDebugActionsDeployment.CreateExpansionPayloadDemo),
                ("在轨部署扩建舱段", StageTwoDebugActionsDeployment.DeployExpansionDemo),
                ("无图载人艇：登舰容纳", StageTwoDebugActionsDeployment.CrewBoardDemo),
                ("无图载人艇：卸载到地图", StageTwoDebugActionsDeployment.CrewUnloadDemo),
                ("加注：默认满/目标/实际/性能演示", StageTwoDebugActionsDeployment.FuelDemo),
                ("注册演示加注规则（模拟子模组设施）", StageTwoDebugActionsDeployment.RegisterDemoFuelRule),
                ("注销演示加注规则", StageTwoDebugActionsDeployment.UnregisterDemoFuelRule),
                ("检查部署/容纳/加注状态（写日志）", StageTwoDebugActionsDeployment.InspectDeploymentState)
            });

            Section(ref y, viewW, "四、永久并入与主动分离（S02）", new (string, Action)[]
            {
                ("检查合并/分离状态与历史", StageTwoDebugActionsComposition.InspectComposition),
                ("预览永久并入（按当前图成对船）", StageTwoDebugActionsComposition.PreviewMergePair),
                ("执行永久并入（保留建筑/Pawn/物品）", StageTwoDebugActionsComposition.ExecuteMergePair),
                ("预览主动分离范围", StageTwoDebugActionsComposition.PreviewSeparationStructure),
                ("执行主动分离（独立身份与我方地图）", StageTwoDebugActionsComposition.ExecuteSeparationStructure)
            });

            Section(ref y, viewW, "五、设计图与缺失依赖（S03）", new (string, Action)[]
            {
                ("创建缺床+缺发动机的蓝图夹具", StageTwoDebugActions.BlueprintCreateMissingFixture),
                ("自动替换缺失项（含发动机）", StageTwoDebugActions.BlueprintReplaceMissingDemo),
                ("恢复缺失模组（不覆盖替换/修改）", StageTwoDebugActions.BlueprintRestoreMissingDemo),
                ("导出蓝图演示", StageTwoDebugActions.BlueprintExportDemo),
                ("导入蓝图演示", StageTwoDebugActions.BlueprintImportDemo),
                ("从现有航天器捕获布局", StageTwoDebugActions.BlueprintCaptureDemo),
                ("打开蓝图库", StageTwoDebugActions.BlueprintOpenLibrary),
                ("检查蓝图库/缺依赖/施工计划（写日志）", StageTwoDebugActions.BlueprintInspectLibrary)
            });

            Section(ref y, viewW, "六、地表回收复用与船坞门槛（S01 / S04）", new (string, Action)[]
            {
                ("登记回收一级（试运行）", StageTwoDebugActionsGround.RegisterRecoveredFromStore),
                ("在殖民地附近刷出回收件（真实回收实体入口）", StageTwoDebugActionsGround.SpawnReturnedBoosterNearHome),
                ("刷新回收级（按地图实物）", StageTwoDebugActionsGround.RefreshRecoveredFromWorld),
                ("查看整级复用报价", StageTwoDebugActionsGround.QuoteReuseDebug),
                ("用回收一级下达复用总装订单", StageTwoDebugActionsGround.PlaceReuseDebug),
                ("验证船坞能力门槛（普通 Foundry vs 船坞）", StageTwoDebugActionsGround.TestShipyardGateDebug)
            });

            Section(ref y, viewW, "七、控制/通信/遗弃策略/统一管理（S07 / S08）", new (string, Action)[]
            {
                ("S07：失联 + 子模组限制遥控（本地可操作）", StageTwoDebugActionsControlPresence.DemoCraftControl),
                ("S08：保留废弃卫星 + 简化/清理整流罩", StageTwoDebugActionsControlPresence.DemoCraftPresence),
                ("统一管理：快照/指标/追溯/指令演示", StageTwoDebugActionsControlPresence.DemoProgramManagement),
                ("打开统一管理窗口", StageTwoDebugActionsControlPresence.OpenProgramManagement)
            });

            Section(ref y, viewW, "八、在轨工程接口（S09）", new (string, Action)[]
            {
                ("注册测试工程操作（模拟作业子模组）", StageTwoDebugActionsEngineering.RegisterDemoOperation),
                ("查询执行者→目标可用性与原因", StageTwoDebugActionsEngineering.QueryCurrent),
                ("执行测试工程操作并回报结果", StageTwoDebugActionsEngineering.ExecuteCurrent),
                ("撤销/恢复测试工程条件", StageTwoDebugActionsEngineering.ToggleCondition),
                ("注销测试工程操作", StageTwoDebugActionsEngineering.UnregisterDemoOperation),
                ("检查统一能力判定/工程历史（写日志）", StageTwoDebugActionsOverview.InspectCapabilities)
            });

            Widgets.EndScrollView();

            GUI.color = new Color(1f, 0.85f, 0.5f, 1f);
            Widgets.Label(new Rect(0f, inRect.height - 36f, inRect.width, 34f), "最近动作：" + lastAction);
            GUI.color = Color.white;
        }

        private void Section(ref float y, float width, string title, (string label, Action action)[] buttons)
        {
            GUI.color = new Color(0.78f, 0.9f, 1f, 1f);
            Widgets.Label(new Rect(0f, y, width, 24f), title);
            GUI.color = Color.white;
            y += 26f;
            const float rowH = 30f;
            float colW = (width - 8f) * 0.5f;
            for (int i = 0; i < buttons.Length; i += 2)
            {
                DrawButton(buttons[i], 0f, y, colW);
                if (i + 1 < buttons.Length) DrawButton(buttons[i + 1], colW + 8f, y, colW);
                y += rowH;
            }
            y += 10f;
        }

        private void DrawButton((string label, Action action) button, float x, float y, float w)
        {
            if (!Widgets.ButtonText(new Rect(x, y, w, 26f), button.label)) return;
            try
            {
                button.action();
                lastAction = "已执行：" + button.label;
            }
            catch (Exception e)
            {
                lastAction = "执行失败：" + button.label + " — " + e.Message;
                Log.Warning("[PFL Stage2] 面板动作失败：" + button.label + "\n" + e);
                Messages.Message("执行失败：" + e.Message, MessageTypeDefOf.RejectInput, false);
            }
        }

        private void OpenWindow(Action open)
        {
            try { open(); }
            catch (Exception e)
            {
                lastAction = "打开窗口失败：" + e.Message;
                Messages.Message("打开窗口失败：" + e.Message, MessageTypeDefOf.RejectInput, false);
            }
        }
    }
}
