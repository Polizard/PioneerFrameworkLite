using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using NFexp.Content;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Payload;
using NFexp.Research;
using NFexp.Testing;
using NFexp.UI;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace NFexp.Debugging
{
    /// <summary>
    /// 「NFexp Test」开发者菜单的全部动作实现。所有入口先检查 Prefs.DevMode/Current.Game/地图；异常一律捕获并报原因，
    /// 不让调试动作崩菜单。只读检查无副作用；会改世界的动作首次写入持久化 testMarker 并写 FlightTrace。
    /// </summary>
    public static partial class NFexpDebugActions
    {
        // ── 通用安全壳与目标解析 ──────────────────────────────────

        private static void Guard(string name, Action body)
        {
            try
            {
                if (!Prefs.DevMode) { Say("需要开发者模式（Prefs.DevMode）才能执行调试动作。"); return; }
                if (Current.Game == null) { Say("没有当前游戏。"); return; }
                body();
            }
            catch (Exception e)
            {
                Log.Warning("[NFexp·调试] " + name + " 失败：" + e);
                try { Messages.Message(name + " 失败：" + e.Message, MessageTypeDefOf.RejectInput, false); } catch { }
                try { FlightTrace.Record(new FlightTraceEntry { source = "debug-action", occurrence = name, firstFailure = e.Message, note = "调试动作异常（已捕获）" }); } catch { }
            }
        }

        private static void Say(string msg, bool good = false)
        {
            Messages.Message(msg, good ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
            Log.Message("[NFexp·调试] " + msg);
        }

        private static void Info(string msg)
        {
            Messages.Message(msg, MessageTypeDefOf.NeutralEvent, false);
            Log.Message("[NFexp·调试] " + msg);
        }

        private static void Show(string title, string text)
        {
            Log.Message("[NFexp·调试] " + title + "\n" + text);
            if (Find.WindowStack != null) Window_NFexpDiagnostics.OpenText(title, text);
        }

        private static Map? CurrentMap() => Find.CurrentMap ?? Find.AnyPlayerHomeMap;

        private static bool RequireMap(out Map map)
        {
            map = CurrentMap()!;
            if (map == null) { Say("当前没有可用的玩家地图。"); return false; }
            return true;
        }

        private static bool PickPad(out Map map, out CompLaunchPad pad, int index = 0)
        {
            map = CurrentMap()!;
            pad = null!;
            if (map == null) return false;
            Thing? sel = Find.Selector?.SingleSelectedThing;
            if (sel?.TryGetComp<CompLaunchPad>() is { } selPad) { pad = selPad; return true; }
            if (sel?.TryGetComp<CompLaunchConsole>() is { } selConsole && selConsole.LinkedPad != null) { pad = selConsole.LinkedPad; return true; }
            if (sel?.TryGetComp<CompRocketAssembler>() is { } selAsm && selAsm.parent?.TryGetComp<CompLaunchPad>() is { } asmPad) { pad = asmPad; return true; }
            List<CompLaunchPad> orbital = MapCompCache.PadsOnMap(map).Where(p => p != null && !p.IsSimple).OrderBy(p => p.parent.thingIDNumber).ToList();
            if (index >= 0 && index < orbital.Count) { pad = orbital[index]; return true; }
            List<CompLaunchPad> all = MapCompCache.PadsOnMap(map).OrderBy(p => p.parent.thingIDNumber).ToList();
            if (all.Count > 0) { pad = all[0]; return true; }
            return false;
        }

        private static bool PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)
        {
            map = CurrentMap()!;
            pad = null!;
            order = null!;
            if (map == null) return false;
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (service == null) return false;
            if (PickPad(out map, out pad))
            {
                GroundOrderRecord? o = pad.CurrentOrder;
                if (o != null && !o.IsTerminal) { order = o; return true; }
            }
            // 回退：最近的非终止订单（按订单号倒序）
            for (int i = service.Orders.Count - 1; i >= 0; i--)
            {
                GroundOrderRecord o = service.Orders[i];
                if (o == null || o.IsTerminal) continue;
                CompLaunchPad? p = service.PadOf(o);
                if (p == null) continue;
                pad = p;
                order = o;
                map = service.MapOf(o) ?? map;
                return true;
            }
            return false;
        }

        private static bool PickStand(out Map map, out CompEngineStand stand, out string reason)
        {
            map = CurrentMap()!;
            stand = null!;
            reason = "";
            if (map == null) { reason = "当前没有可用的玩家地图。"; return false; }
            Thing? sel = Find.Selector?.SingleSelectedThing;
            if (sel != null && EngineStandDebug.TryGetStand(sel, out stand, out reason)) return true;
            CompEngineStand? scene = TestScene.SceneStand(map);
            if (scene != null) { stand = scene; return true; }
            foreach (Thing t in map.listerThings.ThingsOfDef(EngineStandDefOf.DMSNF_EngineTestStand))
            {
                CompEngineStand? s = t?.TryGetComp<CompEngineStand>();
                if (s != null) { stand = s; return true; }
            }
            reason = string.IsNullOrEmpty(reason) ? "本图没有发动机试车台（可先在菜单 00 建立首飞测试场）。" : reason;
            return false;
        }

        private static CompEngineTestConsole? SceneTestConsole(Map map)
            => TestScene.SceneThings(map, TestSceneDefs.EngineTestConsole).FirstOrDefault()?.TryGetComp<CompEngineTestConsole>();

        private static CompAssemblyCenter? PickCenter(Map? map, out string reason)
        {
            reason = "";
            Thing? sel = Find.Selector?.SingleSelectedThing;
            if (sel?.TryGetComp<CompAssemblyCenter>() is { } selCenter) return selCenter;
            if (sel?.TryGetComp<CompRocketAssembler>() is { } selAsm && selAsm.parent?.TryGetComp<CompAssemblyCenter>() is { } asmCenter) return asmCenter;
            if (map == null) { reason = "当前没有玩家地图。"; return null; }
            CompAssemblyCenter? scene = TestScene.SceneCenter(map);
            if (scene != null) return scene;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                CompAssemblyCenter? c = b?.TryGetComp<CompAssemblyCenter>();
                if (c != null) return c;
            }
            reason = "本图没有航天器装配中心（可先在菜单 00 建场）。";
            return null;
        }

        private static bool TryPickPadAssembler(out Map map, out Thing padThing, out CompRocketAssembler assembler, out string reason)
        {
            map = CurrentMap()!;
            padThing = null!;
            assembler = null!;
            reason = "";
            if (map == null) { reason = "当前没有玩家地图。"; return false; }
            Thing? sel = Find.Selector?.SingleSelectedThing;
            CompRocketAssembler? a = sel?.TryGetComp<CompRocketAssembler>();
            if (a != null && a.parent?.TryGetComp<CompAssemblyCenter>() == null)
            {
                padThing = a.parent!;
                assembler = a;
                return true;
            }
            if (PickPad(out map, out CompLaunchPad pad) && pad.Assembler != null)
            {
                padThing = pad.parent;
                assembler = pad.Assembler;
                return true;
            }
            CompAssemblyCenter? center = PickCenter(map, out reason);
            if (center?.Assembler != null)
            {
                padThing = center.parent;
                assembler = center.Assembler;
                return true;
            }
            reason = string.IsNullOrEmpty(reason) ? "本图没有带 PFL 组装器的 NF 设施。" : reason;
            return false;
        }

        private static void PickBestAssemblyTarget(out Map map, out Thing thing, out CompRocketAssembler assembler, out string reason)
        {
            map = CurrentMap()!;
            thing = null!;
            assembler = null!;
            reason = "";
            Thing? sel = Find.Selector?.SingleSelectedThing;
            CompRocketAssembler? a = sel?.TryGetComp<CompRocketAssembler>();
            if (a != null && a.parent != null)
            {
                thing = a.parent;
                assembler = a;
                return;
            }
            if (map == null) { reason = "当前没有玩家地图。"; return; }
            CompLaunchPad? pad = TestScene.ScenePad(map, 0);
            if (pad?.Assembler != null) { thing = pad.parent; assembler = pad.Assembler; return; }
            CompAssemblyCenter? center = TestScene.SceneCenter(map);
            if (center?.Assembler != null) { thing = center.parent; assembler = center.Assembler; return; }
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                CompRocketAssembler? ar = b?.TryGetComp<CompRocketAssembler>();
                if (ar != null) { thing = b; assembler = ar; return; }
            }
            reason = "本图没有带 PFL 组装器的装配中心/工位。";
        }

        private static bool LatestLaunch(out AerospaceGroundService service, out LaunchRecord? rec, out LaunchMission? mission)
        {
            service = AerospaceGroundService.Require();
            rec = null;
            mission = null;
            for (int i = service.Launches.Count - 1; i >= 0; i--)
            {
                if (service.Launches[i] != null) { rec = service.Launches[i]; break; }
            }
            if (rec != null) mission = LaunchMissionService.Instance?.GetMission(rec.missionId);
            return rec != null;
        }

        private static string ActivityName(string defName)
        {
            AerospaceActivityDef? def = DefDatabase<AerospaceActivityDef>.GetNamedSilentFail(defName);
            return def?.label ?? defName;
        }

        private static string StandActivity(CompEngineStand stand) => EngineStandRules.ActivityDefName(stand.ProjectKind);

        // ══════════════════════════ 00 环境与建场 ══════════════════════════

        public static void CheckEnvironment() => Guard("00 只读自检", () =>
        {
            if (!RequireMap(out Map map)) return;
            var sb = new StringBuilder();
            sb.AppendLine("【NFexp 只读自检】tick=" + (Find.TickManager?.TicksGame ?? 0) + " · DevMode=" + Prefs.DevMode + " · 当前游戏=" + (Current.Game != null) + " · 当前地图=" + (map != null) + "（mapId=" + map?.uniqueID + "）");
            Assembly nf = typeof(NFexpDebugActions).Assembly;
            Assembly pfl = typeof(LaunchMissionService).Assembly;
            sb.AppendLine("NFexp 程序集：v" + (nf.GetName().Version?.ToString() ?? "?") + " MVID=" + nf.ManifestModule.ModuleVersionId);
            sb.AppendLine("PFL 程序集：" + pfl.GetName().Name + " v" + (pfl.GetName().Version?.ToString() ?? "?") + " MVID=" + pfl.ManifestModule.ModuleVersionId);
            // 研究/活动/账本
            var nodes = ResearchGate.AllNodes().ToList();
            var rules = AerospaceProgram.LoadRules();
            AerospaceProgram? program = AerospaceProgram.Instance;
            sb.AppendLine("研究节点：" + nodes.Count + "（应为 12） · 活动规则：" + rules.Count + "（应为 10，T9 新增 A10 在轨实验） · 账本=" + (program != null ? "已加载" : "缺失"));
            if (program != null)
                sb.AppendLine("账本：" + program.Describe() + " · testMarker=" + (program.testMarker ? "true（已持久化）" : "false"));
            // 缺失 Def
            var missingDefs = new List<string>();
            string[] requiredDefs =
            {
                TestSceneDefs.EngineTestStand, TestSceneDefs.EngineTestConsole, TestSceneDefs.SimpleLaunchPad, TestSceneDefs.AssemblyCenter,
                TestSceneDefs.OrbitalLaunchPad, TestSceneDefs.PropellantStore, TestSceneDefs.LaunchConsole,
                TestSceneDefs.SciencePayload, "DMSNF_CommsNavPayload", "DMSNF_RemoteSensingPayload",
                "DMSNF_Make_ScienceExperimentPayload", "DMSNF_Make_CommsNavPayload", "DMSNF_Make_RemoteSensingPayload",
                FirstFlightPreset.FinishedRocketDef, FirstFlightPreset.PartPayloadBay, FirstFlightPreset.PartControlCore,
                FirstFlightPreset.PartTankMedium, FirstFlightPreset.PartEngineSmall, "DMSNF_LaunchControl",
                AerospaceConstants.ResearchRocketPropulsion, AerospaceConstants.ResearchSuborbitalSounding, AerospaceConstants.ResearchOrbitalLaunch,
                AerospaceConstants.ResearchReentryThermal, AerospaceConstants.ResearchSatellitePlatform, AerospaceConstants.ResearchCommsNavigation,
                AerospaceConstants.ResearchSensingScience, AerospaceConstants.ResearchLogisticsHabitation, AerospaceConstants.ResearchElectricPropulsion,
                AerospaceConstants.ResearchKineticWeapons, AerospaceConstants.ResearchOrbitalMissile, AerospaceConstants.ResearchDirectedEnergy,
                AerospaceConstants.ActivityChemicalEngineTest, AerospaceConstants.ActivitySoundingRocketLaunch, AerospaceConstants.ActivityOrbitalInsertionDeployment,
                AerospaceConstants.ActivityOrbitalPayloadCalibration, AerospaceConstants.ActivityReentryThermalProtectionTest, AerospaceConstants.ActivityRendezvousDocking,
                AerospaceConstants.ActivityElectricPropulsionTest, AerospaceConstants.ActivityRoutineSpaceOperation, AerospaceConstants.ActivityShuttleFlight,
                AerospaceConstants.ActivityOrbitalExperiment, "DMSNF_OrbitalExperiment"
            };
            foreach (string defName in requiredDefs)
            {
                bool ok = DefDatabase<ThingDef>.GetNamedSilentFail(defName) != null || DefDatabase<ResearchProjectDef>.GetNamedSilentFail(defName) != null
                    || DefDatabase<AerospaceActivityDef>.GetNamedSilentFail(defName) != null || DefDatabase<JobDef>.GetNamedSilentFail(defName) != null
                    || DefDatabase<ShipPartDef>.GetNamedSilentFail(defName) != null;
                if (!ok) missingDefs.Add(defName);
            }
            sb.AppendLine("缺失关键 Def：" + (missingDefs.Count == 0 ? "无" : string.Join("、", missingDefs)));
            // 贴图（仅 NF ThingDef）
            var missingTex = new List<string>();
            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def == null || def.defName == null || !def.defName.StartsWith("DMSNF_", StringComparison.Ordinal)) continue;
                string? tex = def.graphicData?.texPath;
                if (string.IsNullOrEmpty(tex)) { missingTex.Add(def.defName + "（无 texPath）"); continue; }
                if (ContentFinder<Texture2D>.Get(tex!, false) == null) missingTex.Add(def.defName + "→" + tex);
            }
            sb.AppendLine("缺失贴图：" + (missingTex.Count == 0 ? "无" : string.Join("、", missingTex)));
            // 关键 API（反射）
            sb.AppendLine("关键 API：" + ApiCheck(pfl, nf));
            // 事件是否接通 + 9 项来源
            sb.AppendLine("事件/来源诊断：");
            foreach (string line in FollowUpMissions.SourceDiagnostics()) sb.AppendLine("  · " + line);
            // 天体/大气
            if (LaunchSite.TryResolve(map, out LaunchSite site, out string siteReason))
            {
                sb.AppendLine("发射站点：bodyId=" + site.BodyId + " R=" + (site.Radius / 1000.0).ToString("0.##") + " km μ=" + site.Mu.ToString("0.###E+0") + " 大气厚度=" + (site.AtmosphereThickness / 1000.0).ToString("0.##") + " km SOI≈" + (double.IsNaN(site.SoiApprox) ? "NaN" : (site.SoiApprox / 1000.0).ToString("0.##") + " km"));
                if (FuelingBridge.TryGetSurfaceGravity(map, out int bodyId, out double g, out double tr, out double ta, out string gReason))
                    sb.AppendLine("地表重力 g=" + g.ToString("0.###") + " m/s²；目标圆轨半径=" + (tr / 1000.0).ToString("0.#") + " km / 高度=" + (ta / 1000.0).ToString("0.#") + " km（body=" + bodyId + "）");
                else sb.AppendLine("地表重力/目标解析失败：" + gReason);
            }
            else sb.AppendLine("发射站点解析失败：" + siteReason);
            // 测试场
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            sb.AppendLine("测试场：锚点=" + (d == null ? "无导演组件" : d.sceneAnchorX + "," + d.sceneAnchorZ) + " · 清单=" + (d?.sceneRecords.Count ?? 0) + " 条 · 建场次数=" + (d?.sceneBuildCount ?? 0) + " · 挂起断点=" + (d?.pendingKind.ToString() ?? "无"));
            Show("NFexp 只读自检", sb.ToString());
            Info("只读自检完成（已写入日志/窗口；无副作用）。");
        });

        private static string ApiCheck(Assembly pfl, Assembly nf)
        {
            var missing = new List<string>();
            void NeedType(Assembly asm, string typeName, params string[] methods)
            {
                Type? t = asm.GetType(typeName, false);
                if (t == null) { missing.Add("Type " + typeName); return; }
                foreach (string m in methods)
                {
                    if (t.GetMethod(m, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy) == null)
                        missing.Add(typeName + "." + m);
                }
            }
            NeedType(pfl, "PioneerFramework.GroundAssembly.CompRocketAssembler", "StartBuild", "PauseBuild", "ResumeBuild", "CancelBuild", "TryQuoteAssemblyMaterials", "MaterialRows");
            NeedType(pfl, "PioneerFramework.Ships.LaunchMissionService", "CreateMission", "StartMission", "GetMission", "CancelMission", "RecordOutcome");
            NeedType(pfl, "PioneerFramework.Ships.CraftFuelingService", "AddFuel", "DrainFuel", "RegisterTank", "GetActualFuel");
            NeedType(pfl, "PioneerFramework.Ships.CraftRegistry", "CreateCraft", "SetState", "Get");
            NeedType(pfl, "PioneerFramework.Ships.LaunchViewingService", "StartViewing", "ExitViewing", "IsViewing");
            NeedType(pfl, "PioneerFramework.Ships.CraftDockingLedger");
            NeedType(pfl, "PioneerFramework.PhysicsQueries", "TryGetRendezvousProbe", "TryCollectTelemetry");
            NeedType(pfl, "PioneerFramework.Launch.LaunchSite");
            NeedType(nf, "NFexp.Research.AerospaceProgram", "Submit", "Preview", "Simulate", "ReplayLastSimulation", "DebugSetData", "DebugAddRecord", "DebugRemoveRecord", "AllocateEngineTestBatchSerial", "AllocateLaunchSerial");
            NeedType(nf, "NFexp.Research.ResearchGate", "EvaluateAll", "Evaluate", "IsGated");
            NeedType(nf, "NFexp.Ground.AerospaceGroundService", "PlaceOrder", "CancelOrder", "PumpNow", "DrainNow", "TrySyncOrder");
            return missing.Count == 0 ? "全部就绪（PFL+NFexp 关键类型/方法）" : "缺失：" + string.Join("、", missing);
        }

        public static void PreviewScene() => Guard("00 预览测试场", () =>
        {
            Map? map = CurrentMap();
            Show("NFexp 测试场预览", TestScene.PreviewText(map));
            Info("测试场预览已生成（只读）。");
        });

        public static void BuildScene() => Guard("00 建立首飞测试场", () =>
        {
            string msg = TestScene.Build(TestSceneStop.BeforeOrder, out string detail);
            Info(msg);
            Show("NFexp 建场结果（默认停在下单前）", detail);
        });

        private static void BuildWithStop(TestSceneStop stop, string title)
        {
            Guard("00 " + title, () =>
            {
                string msg = TestScene.Build(stop, out string detail);
                Info(msg);
                Show(title + " · 结果", detail);
            });
        }

        public static void BuildBeforeHotFire() => BuildWithStop(TestSceneStop.BeforeHotFire, "建场并停在热试车前");
        public static void BuildBeforeSounding() => BuildWithStop(TestSceneStop.BeforeSounding, "建场并停在探空前");
        public static void BuildHalfTank() => BuildWithStop(TestSceneStop.HalfTank, "建场并置半罐");
        public static void BuildBeforeCountdown() => BuildWithStop(TestSceneStop.BeforeCountdown, "建场并停在倒计时前");
        public static void BuildBeforeCircularization() => BuildWithStop(TestSceneStop.BeforeCircularization, "建场并真实起飞到圆化前");

        private static void ApplyStopAction(TestSceneStop stop, string title)
        {
            Guard("00 " + title, () =>
            {
                string msg = TestScene.ApplyStop(stop, out string detail);
                Info(msg);
                Show(title + " · 结果", detail + "\n\n" + (string.IsNullOrEmpty(NFexpDebugDirector.Instance?.lastStopReport) ? "" : NFexpDebugDirector.Instance!.lastStopReport));
            });
        }

        public static void AdvanceBeforeCountdown() => ApplyStopAction(TestSceneStop.BeforeCountdown, "推进到倒计时前");
        public static void AdvanceBeforeCircularization() => ApplyStopAction(TestSceneStop.BeforeCircularization, "推进到圆化前（真实起飞）");

        public static void FillMissing() => Guard("00 只补缺项", () =>
        {
            string msg = TestScene.FillMissing(out string detail);
            Info(msg);
            Show("NFexp 只补缺项结果", detail);
        });

        public static void ListCreated() => Guard("00 列出本场创建物", () =>
        {
            Show("本场创建物与测试标记", TestScene.ListCreatedText());
            Info("已列出本场创建物（写入日志/窗口）。");
        });

        // ══════════════════════════ 10 研究与活动 ══════════════════════════

        public static void OpenResearchDetail() => Guard("10 打开研究详情窗", () =>
        {
            ResearchDetailWindow.Open();
            Info("已打开研究详情窗（12 节点逐条门控）。");
        });

        public static void ResearchNodesReport() => Guard("10 列出 12 节点门控", () =>
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            List<ResearchGateResult> results = ResearchDetailWindow.EvaluateAllNodes(program);
            var sb = new StringBuilder();
            sb.AppendLine("【12 节点门控逐条】（只读）" + (program != null ? program.Describe() : "账本缺失"));
            for (int i = 0; i < results.Count; i++)
            {
                ResearchGateResult r = results[i];
                string label = string.IsNullOrEmpty(r.input.label) ? r.input.researchDefName : r.input.label;
                sb.AppendLine("R" + (i + 1) + " " + r.input.researchDefName + "（" + label + "）：" + (r.finished ? "已完成" : r.CanStart ? "可研究" : "锁定")
                    + " | 数据 " + r.input.dataHave.ToString("0.###") + "/" + r.input.requiredData.ToString("0.###")
                    + " | 记录=" + (string.IsNullOrEmpty(r.input.requiredRecord) ? "无要求" : (r.input.recordHave ? "有" : "缺") + "(" + r.input.requiredRecord + ")")
                    + " | 研究台=" + (string.IsNullOrEmpty(r.input.requiredBenchDefName) ? "不要求" : (r.input.benchAvailable ? "可用" : "缺")));
                foreach (ResearchGateReason reason in r.reasons) sb.AppendLine("    缺口：" + reason.message + (string.IsNullOrEmpty(reason.guidance) ? "" : " ｜ 取得办法：" + reason.guidance));
            }
            sb.AppendLine();
            sb.AppendLine("R11 可选前置：" + OptionalPrerequisites.OptionalDependencyReport());
            Show("12 节点门控结果", sb.ToString());
            Info("12 节点门控结果已写入日志/窗口。");
        });

        private static void SetData(double value)
        {
            Guard("10 置 " + value + " 航天数据", () =>
            {
                AerospaceProgram program = AerospaceProgram.Require();
                double before = program.Data;
                program.DebugSetData(value);
                double after = program.Data;
                Info("调试调整：航天数据 " + before.ToString("0.###") + " → " + after.ToString("0.###") + "（DebugSetData；不改收据/次数/衰减；testMarker=" + (program.testMarker ? "true" : "false") + "）。");
                FlightTrace.Record(new FlightTraceEntry { source = "debug-data", occurrence = "set-data", activity = "ledger", before = before.ToString("0.###"), after = after.ToString("0.###"), debug = true, note = "菜单 10 置数据（调试调整；非正式收据）" });
            });
        }

        public static void SetData59() => SetData(59.0);
        public static void SetData60() => SetData(60.0);

        private static ResearchGateInput CloneGateInput(ResearchGateInput src)
            => new ResearchGateInput
            {
                researchDefName = src.researchDefName, label = src.label, finished = src.finished, nodeExists = src.nodeExists,
                requiredData = src.requiredData, dataHave = src.dataHave, requiredRecord = src.requiredRecord,
                requiredRecordLabel = src.requiredRecordLabel, requiredRecordDefExists = src.requiredRecordDefExists, recordHave = src.recordHave,
                prerequisites = src.prerequisites != null ? src.prerequisites.Select(p => new PrerequisiteStatus { defName = p.defName, label = p.label, finished = p.finished, hidden = p.hidden }).ToList() : new List<PrerequisiteStatus>(),
                requiredBenchDefName = src.requiredBenchDefName, requiredBenchLabel = src.requiredBenchLabel, benchAvailable = src.benchAvailable
            };

        public static void Verify60NoA1() => Guard("10 验证 60 数据缺 A1 仍阻止 R2", () =>
        {
            ResearchProjectDef? r2 = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(AerospaceConstants.ResearchSuborbitalSounding);
            if (r2 == null) { Say("缺少 R2 研究 Def：" + AerospaceConstants.ResearchSuborbitalSounding); return; }
            AerospaceProgram? program = AerospaceProgram.Instance;
            ResearchGateInput baseInput = ResearchGate.BuildInput(r2, program);
            ResearchGateInput withRecord = CloneGateInput(baseInput);
            withRecord.finished = false;
            withRecord.dataHave = 60;
            withRecord.recordHave = true;
            withRecord.benchAvailable = true;
            withRecord.prerequisites = withRecord.prerequisites.Select(p => new PrerequisiteStatus { defName = p.defName, label = p.label, finished = true, hidden = p.hidden }).ToList();
            ResearchGateInput withoutRecord = CloneGateInput(withRecord);
            withoutRecord.recordHave = false;
            ResearchGateResult accepted = ResearchGateCore.Evaluate(withRecord);
            ResearchGateResult blocked = ResearchGateCore.Evaluate(withoutRecord);
            var sb = new StringBuilder();
            sb.AppendLine("【只读合成判据】R2 " + r2.defName + "：node 要求数据=" + baseInput.requiredData.ToString("0.###") + "，要求记录=" + baseInput.requiredRecord + "；合成输入：dataHave=60、其他前置/研究台均满足。");
            sb.AppendLine("有 A1 记录：" + (accepted.CanStart ? "可以开始研究（PASS）" : "仍被阻止：" + accepted.Summary));
            sb.AppendLine("缺 A1 记录：" + (blocked.CanStart ? "未阻止（FAIL）" : "被阻止（PASS）：" + blocked.Summary));
            sb.AppendLine("判定：" + ((accepted.CanStart && !blocked.CanStart && blocked.HasReason("record")) ? "PASS：60 数据缺 A1 记录仍阻止 R2" : "FAIL/配置异常：请检查 R2 的 requiredData/requiredRecord（" + baseInput.requiredData + " / " + baseInput.requiredRecord + "）"));
            sb.AppendLine("当前真实账本：数据=" + (program?.Data ?? 0).ToString("0.###") + "，A1 记录=" + (program?.HasRecord(AerospaceConstants.ActivityChemicalEngineTest) == true ? "有" : "无") + "，R2 finished=" + r2.IsFinished + "。");
            Show("验证：60 数据缺 A1 仍阻止 R2（只读）", sb.ToString());
            Info("判据已生成（只读合成，不改账本）。");
        });

        public static void ActivityReport() => Guard("10 活动/衰减/记录来源报告", () =>
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            IReadOnlyList<ActivityRule> rules = AerospaceProgram.LoadRules();
            List<string> sources = FollowUpMissions.SourceDiagnostics();
            var sb = new StringBuilder();
            sb.AppendLine("【9 项活动：正式账 vs 隔离模拟账、衰减前后值、锁定原因、记录来源】");
            if (program == null) sb.AppendLine("账本缺失（AerospaceProgram 未加载）。");
            else sb.AppendLine("正式：" + program.Describe() + " ｜ 模拟：收据 " + program.DebugReceiptCount + " 条，数据 " + program.DebugData.ToString("0.###"));
            foreach (ActivityRule rule in rules)
            {
                int formalCount = program?.SuccessCount(rule.defName) ?? 0;
                double decay = ActivityLedgerCore.DecayFor(formalCount);
                double nextGain = rule.baseData * decay;
                double debugCount = program?.DebugSuccessCount(rule.defName) ?? 0.0;
                bool open = program?.IsActivityOpen(rule.defName) ?? false;
                sb.AppendLine("· " + rule.defName + "（" + ActivityName(rule.defName) + "）event=" + rule.eventId + " mission=" + rule.missionKind + " test=" + rule.testKind + " requiresScience=" + rule.requiresSciencePayload + " grantsRecord=" + rule.grantsRecord);
                sb.AppendLine("    开放研究=" + rule.opensResearch + "（" + (open ? "已完成/开放" : "未完成→活动锁定") + "）；正式成功次数=" + formalCount + "；Record=" + ((program?.HasRecord(rule.defName) ?? false) ? "有" : "无") + "；活动数据=" + (program?.ActivityData(rule.defName) ?? 0).ToString("0.###"));
                sb.AppendLine("    衰减：base=" + rule.baseData.ToString("0.###") + " × " + decay.ToString("0.####") + "（0.65^" + formalCount + "）→ 下一次收益=" + nextGain.ToString("0.###") + "；模拟账成功次数=" + debugCount.ToString("0.###"));
            }
            sb.AppendLine("活动来源：");
            foreach (string s in sources) sb.AppendLine("  · " + s);
            Show("9 项活动/衰减/记录来源报告", sb.ToString());
            Info("活动报告已生成。");
        });

        public static void CombatPrereq() => Guard("10 检查战斗前置 R10/R11/R12", () =>
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            var sb = new StringBuilder();
            sb.AppendLine("【战斗三节点前置检查（R10/R11/R12）】");
            foreach (string defName in new[] { AerospaceConstants.ResearchKineticWeapons, AerospaceConstants.ResearchOrbitalMissile, AerospaceConstants.ResearchDirectedEnergy })
            {
                ResearchProjectDef? proj = DefDatabase<ResearchProjectDef>.GetNamedSilentFail(defName);
                if (proj == null) { sb.AppendLine("· " + defName + "：缺少 ResearchProjectDef"); continue; }
                ResearchGateResult g = ResearchGate.Evaluate(proj, program);
                sb.AppendLine("· " + defName + "（" + proj.LabelCap + "）：" + (g.finished ? "已完成" : g.CanStart ? "可研究" : "锁定") + "；" + ResearchDetailText.DescribePrerequisites(g, true));
                foreach (ResearchGateReason r in g.reasons) sb.AppendLine("    缺口：" + r.message);
            }
            sb.AppendLine();
            sb.AppendLine("可选依赖：" + OptionalPrerequisites.OptionalDependencyReport());
            sb.AppendLine("实际加载：DMSE_RadarBasis=" + (OptionalPrerequisites.HasRadarBasis ? "存在" : "不存在") + "；DMSE_LoiteringMunitions=" + (OptionalPrerequisites.HasLoiteringMunitions ? "存在" : "不存在"));
            Show("战斗前置检查（R10/R11/R12）", sb.ToString());
            Info("战斗前置检查已写入日志/窗口。");
        });

        // ══════════════════════════ 20 试车 ══════════════════════════

        private static string StandDetailsText(Map map, CompEngineStand stand)
        {
            var sb = new StringBuilder();
            sb.AppendLine(EngineStandDebug.PreviewText(stand));
            sb.AppendLine();
            sb.AppendLine("【补充读数】");
            EngineStandPreview p = EngineStandDebug.Preview(stand);
            sb.AppendLine("研究员候选：" + map.mapPawns.FreeColonistsSpawned.Count(TestScene.IsTestOperatorCandidate) + " 名（自由、可操作、研究工作启用）；测试控制台=" + (SceneTestConsole(map)?.parent?.LabelShort ?? "无"));
            sb.AppendLine("工作量：" + p.workRequired.ToString("0.#") + "（当前进度 " + (p.progress01 * 100f).ToString("0.#") + "%）；消耗：燃料 " + p.fuelRequired + " 单位 / 钢 " + p.steelRequired + " / 零部件 " + p.componentsRequired);
            sb.AppendLine("风险：火灾 " + (p.fireChance * 100).ToString("0.##") + "% / 爆炸 " + (p.explosionChance * 100).ToString("0.##") + "% / 脱落 " + (p.detachChance * 100).ToString("0.##") + "%；合计 " + (p.totalAccidentChance * 100).ToString("0.##") + "%");
            CompProperties_EngineStand props = stand.Props;
            sb.AppendLine("热影响：火灾半径 " + props.fireEffectRadius.ToString("0.##") + " 格 / 伤害 " + props.fireDamage + "；爆炸半径 " + props.explosionEffectRadius.ToString("0.##") + " 格 / 伤害 " + props.explosionDamage + "；事故引燃概率 " + (props.accidentFireChance * 100).ToString("0.#") + "%；喷焰间隔 " + props.ignitionFxIntervalTicks + " tick");
            sb.AppendLine("残骸拆解：化学事故钢渣 " + stand.Config.wreckSteelChemical + " / 电推 " + stand.Config.wreckSteelElectric + "；当前待落地残骸钢 " + stand.PendingWreckSteel + "（事故掉落少量钢铁物品）");
            return sb.ToString();
        }

        public static void StandPreview() => Guard("20 试车台预览", () =>
        {
            if (!PickStand(out Map map, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            Show("试车台预览与读数", StandDetailsText(map, stand));
            Info("试车台预览已生成（只读）。");
        });

        public static void StandAddMissing() => Guard("20 补齐试车材料", () =>
        {
            if (!PickStand(out _, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            bool ok = EngineStandDebug.AddMissingMaterials(stand, out string r);
            Info(ok ? "已补齐当前项目/倍率所需材料（燃料/钢/零部件）。" : "补齐材料未执行：" + r);
        });

        public static void StandRemoveOne() => Guard("20 少一份材料", () =>
        {
            if (!PickStand(out _, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            bool ok = EngineStandDebug.RemoveOneUnitOfEach(stand, out string r);
            Info(ok ? "已把三种材料各移除 1 单位（有的才减）。" : "移除失败：" + r);
        });

        public static void StandForceFire() => Guard("20 指定下一次结果：火灾", () =>
        {
            if (!PickStand(out _, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            bool ok = EngineStandDebug.ForceNextOutcome(stand, EngineTestOutcome.Fire, out string r);
            if (!ok) { Say("指定失败：" + r); return; }
            RecordAccidentBaseline(stand);
            Info("已指定下一次试车结果为：火灾（一次性；取消/离岗/读档清除）。已记录事故登记对照基线：事故不得登记或增加衰减次数。");
        });

        private static void RecordAccidentBaseline(CompEngineStand stand)
        {
            NFexpDebugDirector d = NFexpDebugDirector.Require();
            AerospaceProgram? program = AerospaceProgram.Instance;
            string activity = StandActivity(stand);
            d.accidentWatchActive = true;
            d.accidentWatchStandId = stand.parent.thingIDNumber;
            d.accidentWatchSeenWorkTick = stand.LastWorkTick;
            d.accidentWatchSeenOutcome = (int)stand.LastOutcome;
            d.accidentWatchActivity = activity;
            d.accidentBaseSuccess = program?.SuccessCount(activity) ?? 0.0;
            d.accidentBaseData = program?.Data ?? 0.0;
            d.accidentBaseRecords = program?.RecordCount ?? 0;
            d.accidentBaseReceipts = program?.ReceiptCount ?? 0;
            d.accidentBaseDebugSuccess = program?.DebugSuccessCount(activity) ?? 0.0;
            d.accidentBaseDebugData = program?.DebugData ?? 0.0;
            d.accidentCheckResult = "事故对照进行中：结果=" + EngineTestOutcome.Fire + "；活动=" + activity + "；正式成功 " + d.accidentBaseSuccess.ToString("0.###") + " / 数据 " + d.accidentBaseData.ToString("0.###") + " / 记录 " + d.accidentBaseRecords + " / 收据 " + d.accidentBaseReceipts + "（完成试车后自动比对）。";
            FlightTrace.Record(new FlightTraceEntry { source = "engine-test", occurrence = "force-outcome", facility = "stand#" + stand.parent.thingIDNumber, activity = activity, after = "forced=Fire", debug = true, before = d.accidentCheckResult });
        }

        public static void StandClearForce() => Guard("20 清除指定结果", () =>
        {
            if (!PickStand(out _, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            bool ok = EngineStandDebug.ClearForcedOutcome(stand);
            Info(ok ? "已清除试车台一次性强制结果。" : "清除失败。");
        });

        public static void StandAccidentCheck() => Guard("20 事故不登记对照", () =>
        {
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            if (d == null) { Say("缺少调试导演组件。"); return; }
            if (d.accidentWatchActive) { Info("事故对照进行中：" + d.accidentCheckResult); return; }
            if (string.IsNullOrEmpty(d.accidentCheckResult)) { Say("尚无事故对照结果：先在菜单 20 指定下一次结果为火灾/爆炸/脱落，再完成一次试车。"); return; }
            Show("事故不登记对照（成功次数/数据/记录前后）", d.accidentCheckResult);
            Info("事故对照已显示。");
        });

        // ══════════════════════════ 30 设计与施工 ══════════════════════════

        public static void LoadCenterPreset() => Guard("30 载入双发预设到装配中心", () =>
        {
            if (!RequireMap(out Map map)) return;
            CompAssemblyCenter? center = PickCenter(map, out string reason);
            if (center?.Assembler == null) { Say(string.IsNullOrEmpty(reason) ? "装配中心缺少 PFL 组装器组件。" : reason); return; }
            if (!center.Assembler.CanEditDesign) { Say("中心当前状态不能改设计（" + center.Assembler.StateText + "）。"); return; }
            FirstFlightPreset.ApplyInto(center.Assembler.Design, FirstFlightPreset.BuildFirstFlight());
            Info("装配中心已载入双发首飞预设：" + FirstFlightPreset.DescribeDesign(center.Assembler.Design, out _));
            FlightTrace.Record(new FlightTraceEntry { source = "design", occurrence = "load-first-flight", facility = "center#" + center.parent.thingIDNumber, designVersion = FirstFlightPreset.DesignId, after = FirstFlightPreset.DescribeDesign(center.Assembler.Design, out _), note = "载入首飞预设（单级双发）" });
        });

        public static void DesignReport() => Guard("30 设计/材料/订单诊断", () =>
        {
            PickBestAssemblyTarget(out Map map, out Thing thing, out CompRocketAssembler assembler, out string reason);
            if (assembler == null) { Say(reason); return; }
            Show("设计/施工诊断", BuildDesignReport(map, thing, assembler));
            Info("设计/施工诊断已生成。");
        });

        private static string BuildDesignReport(Map map, Thing thing, CompRocketAssembler assembler)
        {
            var sb = new StringBuilder();
            sb.AppendLine("设施：" + NFexpDiagnostics.SafeLabel(thing) + " · 状态=" + assembler.StateText + " · 进度=" + (assembler.Progress01 * 100f).ToString("0.#") + "% · 暂停施工=" + assembler.IsBuildPaused);
            RocketDesignSpec design = assembler.Design;
            sb.AppendLine("设计摘要：" + FirstFlightPreset.DescribeDesign(design, out string missing) + (string.IsNullOrEmpty(missing) ? "" : "（" + missing + "）"));
            sb.AppendLine("展开部件（" + design.parts.Count + " 行）：");
            int total = 0;
            foreach (DesignPartSpec p in design.parts)
            {
                if (p == null) continue;
                int count = RocketDesignRules.PartCountOf(p);
                total += count;
                ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(p.defName);
                sb.AppendLine("  · " + p.defName + " [" + p.category + "] 行数=" + p.quantity + " 并联=" + p.parallelCount + " → 展开 " + count + " 件；stage=" + p.stageId + " block=" + p.blockId + "；" + (def == null ? "缺部件 Def" : "质量=" + def.massKg.ToString("0.#") + "kg 类别=" + def.category + " 推进剂=" + (def.propellantDefName ?? "") + " 罐容=" + def.tankCapacityKg.ToString("0.#")));
            }
            sb.AppendLine("展开合计：" + total + " 件（首飞预设应为 5 件：载荷舱1 + 控制核心1 + 储罐1 + 发动机2）；几何：frame=" + design.frameSize + " map=" + design.mapWidth + "×" + design.mapHeight + " cabin=" + design.CabinType);
            sb.AppendLine("材料账（TryQuoteAssemblyMaterials）：");
            if (assembler.TryQuoteAssemblyMaterials(out List<ThingDefCountClass> quote, out string qReason))
            {
                foreach (ThingDefCountClass line in quote) sb.AppendLine("  · " + (line.thingDef?.defName ?? "?") + " × " + line.count);
            }
            else sb.AppendLine("  报价失败：" + qReason);
            sb.AppendLine("订单材料预留/到货（MaterialRows）：");
            var rows = assembler.MaterialRows().ToList();
            if (rows.Count == 0) sb.AppendLine("  （当前没有材料订单：尚未开工或非施工中）");
            else foreach (AssemblyMaterialRow row in rows) sb.AppendLine("  · " + row.DefName + " 需要 " + row.Required + " / 已到 " + row.Delivered + " / 缺 " + row.Missing);
            sb.AppendLine("已持有材料堆：" + assembler.GetDirectlyHeldThings().Count + " 堆（由 PFL 组装器 IThingHolder 持有；预留随施工/取消由 PFL 释放）。");
            sb.AppendLine("订单与实物 ID：");
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            GroundOrderRecord? order = null;
            if (service != null)
            {
                CompLaunchPad? pad = thing.TryGetComp<CompLaunchPad>();
                if (pad != null) order = service.FindActiveOrderByPad(map.uniqueID, pad.parent.thingIDNumber);
                if (order == null) order = service.Orders.Where(o => o != null && !o.IsTerminal && o.centerThingId == (thing.TryGetComp<CompAssemblyCenter>() != null ? thing.thingIDNumber : -1)).OrderByDescending(o => o.orderId).FirstOrDefault();
            }
            if (order == null) sb.AppendLine("  （无活动订单）");
            else
            {
                sb.AppendLine("  order#" + order.orderId + " pad=" + order.padThingId + " center=" + order.centerThingId + " craftId=" + order.craftId + " launchId=" + order.launchId + " design=" + order.designId + " phase=" + order.phase);
                Thing? craftSite = assembler.ConstructionSite;
                sb.AppendLine("  在建/成品实物：siteThingId=" + (craftSite != null ? craftSite.thingIDNumber.ToString() : "无") + " def=" + (craftSite?.def?.defName ?? "-") + " pos=" + (craftSite?.Position.ToString() ?? "-"));
            }
            // 工人与寻路
            sb.AppendLine("工人与寻路：");
            var builders = map.mapPawns.FreeColonistsSpawned.Where(p => p != null && !p.Dead && !p.Downed && p.workSettings != null && p.workSettings.WorkIsActive(WorkTypeDefOf.Construction)).ToList();
            sb.AppendLine("  可施工殖民者：" + builders.Count + " 名（Construction 工作启用）；可达性按工位/施工点检查：");
            CompLaunchPad? anyPad = thing.TryGetComp<CompLaunchPad>();
            IntVec3 targetCell = anyPad != null ? anyPad.parent.Position : (thing.Map != null ? thing.Position : map.Center);
            foreach (Pawn p in builders.Take(8))
                sb.AppendLine("    · 殖民者 #" + p.thingIDNumber + " 可达=" + p.CanReach(targetCell, PathEndMode.Touch, Danger.Deadly));
            var haulers = map.mapPawns.FreeColonistsSpawned.Where(p => p != null && !p.Dead && !p.Downed && p.workSettings != null && p.workSettings.WorkIsActive(WorkTypeDefOf.Hauling)).ToList();
            sb.AppendLine("  可搬运殖民者：" + haulers.Count + " 名（Hauling 工作启用；材料需先搬到工位/蓝图）。");
            return sb.ToString();
        }

        public static void PlaceTwoOrders() => Guard("30 投放同设计两单", () =>
        {
            if (!RequireMap(out Map map)) return;
            AerospaceGroundService service = AerospaceGroundService.Require();
            AerospaceProgram? program = AerospaceProgram.Instance;
            if (program == null || !program.IsResearchOpen(AerospaceConstants.ResearchOrbitalLaunch))
            {
                Say("研究 R3（" + AerospaceConstants.ResearchOrbitalLaunch + "）未完成，不能下轨道工位订单。请先完成研究或在菜单 10 用数据/记录推进后于游戏内研究完成。");
                return;
            }
            List<CompLaunchPad> pads = MapCompCache.PadsOnMap(map).Where(p => p != null && !p.IsSimple).OrderBy(p => p.parent.thingIDNumber).ToList();
            if (pads.Count < 2) { Say("同图需要至少两座运载火箭发射工位（当前 " + pads.Count + " 座；先建场/补缺）。"); return; }
            CompAssemblyCenter? center = PickCenter(map, out _);
            RocketDesignSpec? source = center?.Assembler?.Design;
            if (source == null || source.parts.Count == 0)
            {
                source = FirstFlightPreset.BuildFirstFlight();
                if (center?.Assembler != null && center.Assembler.CanEditDesign) FirstFlightPreset.ApplyInto(center.Assembler.Design, source);
            }
            var sb = new StringBuilder();
            int centerId = center?.parent?.thingIDNumber ?? -1;
            int okCount = 0;
            foreach (CompLaunchPad pad in pads.Take(2))
            {
                GroundOrderRecord? order = service.PlaceOrder(map, pad, centerId, source, FirstFlightPreset.DesignId, FirstFlightPreset.DesignName, FirstFlightPreset.MissionOrbital, out string reason);
                if (order != null) { okCount++; sb.AppendLine("工位 #" + pad.parent.thingIDNumber + "：订单 #" + order.orderId + " 已开工（" + reason + "）"); }
                else sb.AppendLine("工位 #" + pad.parent.thingIDNumber + "：下单失败：" + reason);
                FlightTrace.Record(new FlightTraceEntry { source = "design", occurrence = "place-order", facility = "pad#" + pad.parent.thingIDNumber, orderId = order?.orderId ?? -1, craftId = order?.craftId ?? -1, designVersion = FirstFlightPreset.DesignId, after = order != null ? "order#" + order.orderId + ":" + order.phase : "rejected:" + reason, note = "投放同设计两单" });
            }
            Info("投放同设计两单：成功 " + okCount + " / " + Math.Min(2, pads.Count));
            Show("投放同设计两单结果", sb.ToString());
        });

        // ══════════════════════════ 40 装载与加注 ══════════════════════════

        public static void FuelingReport() => Guard("40 载荷/加注/守恒报告", () =>
        {
            if (!PickPad(out Map map, out CompLaunchPad pad)) { Say("本图没有 NF 发射工位。"); return; }
            GroundOrderRecord? order = pad.CurrentOrder;
            Show("载荷/加注/守恒诊断", BuildFuelingReport(map, pad, order));
            Info("加注诊断已生成（只读）。");
        });

        private static string BuildFuelingReport(Map map, CompLaunchPad pad, GroundOrderRecord? order)
        {
            var sb = new StringBuilder();
            sb.AppendLine("工位：" + NFexpDiagnostics.SafeLabel(pad.parent) + "（" + (pad.IsSimple ? "简易台/探空" : "运载火箭工位/轨道") + "）；订单=" + (order == null ? "无" : "#" + order.orderId + " " + order.phase + " autoFuel=" + order.autoFuel));
            var crew = GroundCrew.Worker(pad.parent);
            sb.AppendLine(crew == null ? "地勤待命" : $"地勤 {crew.pawn.LabelShort} · {crew.Task} · 工序 {crew.CurToilIndex} · {crew.Progress:P0}");
            if (order?.service is { } plan)
            {
                sb.AppendLine($"输油目标 {plan.targetKg:0.#} kg · 回输 {plan.draining} · 储罐 #{plan.hoseStoreId} · 软管 {plan.route.Count} 格 · 流动 {plan.flowing} · 收管 {plan.Reeling}");
                sb.AppendLine($"指定载荷 #{plan.cargo?.thingIDNumber ?? -1} · 卸载 {plan.unloading} · 待回收飞行 #{pad.Manifest?.recoveryLaunchId ?? -1}");
            }
            CompPayloadManifest? manifest = pad.Manifest;
            sb.AppendLine("载荷清单：" + (manifest == null ? "缺少载荷清单组件" : manifest.Status + " / " + manifest.Count + " 件 / " + manifest.TotalMassKg.ToString("0.#") + " kg"));
            if (manifest != null)
            {
                foreach (Thing t in manifest.Items)
                    sb.AppendLine("  · 载荷实物 " + (t?.def?.defName ?? "?") + " thingID=" + (t?.thingIDNumber ?? -1) + " holdingOwner=" + (t?.holdingOwner != null ? "有（唯一归属：清单）" : "无") + " spawned=" + (t?.Spawned ?? false));
            }
            // 储罐
            List<CompPropellantStore> stores = FuelingBridge.StoresForPad(map, pad.parent.Position);
            List<CompPropellantStore> allStores = MapCompCache.StoresOnMap(map);

            sb.AppendLine("储存罐（全图 " + allStores.Count + " 个；本工位覆盖范围 " + stores.Count + " 个，半径判定含等号）：");
            foreach (CompPropellantStore s in allStores)
            {
                sb.AppendLine("  · 储罐 #" + s.parent.thingIDNumber + "：" + s.StoredKg.ToString("0.#") + " / " + s.CapacityKg.ToString("0.#") + " kg（" + s.Units.ToString("0.##") + " 单位）剩余=" + s.FreeKg.ToString("0.#") + "kg；距工位=" + s.DistanceTo(pad.parent.Position).ToString("0.##") + " 格；覆盖=" + s.InRange(pad.parent.Position));
            }
            if (stores.Count == 0) sb.AppendLine("  （工位不在任何储罐覆盖范围内：加注将得不到燃料）");
            if (order != null)
            {
                FuelSummary? fs = order.craftId >= 0 ? FuelingBridge.FuelSummaryOf(order) : null;
                if (fs == null) sb.AppendLine("箭内燃料账本：尚未建立（需工位完工同步或订单未完工）");
                else
                {
                    sb.AppendLine("箭内逐罐（CraftFuelingService 权威账本）：");
                    foreach (FuelTankRecord tank in fs.tanks)
                        sb.AppendLine("  · " + tank.partId + "（" + tank.partDefName + "）" + tank.actualKg.ToString("0.#") + " / " + tank.capacityKg.ToString("0.#") + " kg；manual=" + tank.isManual + " isPayload=" + tank.isPayload);
                    sb.AppendLine("箭内合计：" + fs.totalActualKg.ToString("0.#") + " / " + fs.totalCapacityKg.ToString("0.#") + " kg");
                }
                float storeTotal = FuelingBridge.TotalStoreKg(stores);
                float rocketKg = FuelingBridge.FuelKgOf(order);
                sb.AppendLine("守恒读数：地面范围内储罐合计=" + storeTotal.ToString("0.##") + " kg + 箭内=" + rocketKg.ToString("0.##") + " kg = " + (storeTotal + rocketKg).ToString("0.##") + " kg（转移只应在两者之间搬运；飞行消耗另记）");
                RocketDesignSpec? design = pad.Assembler?.Design;
                FuelStatePreview preview = FuelingBridge.Preview(map, order, design, manifest?.TotalMassKg ?? 0f, pad.parent.Position);
                sb.AppendLine("飞行初值预览：" + preview.Summary);
                LaunchCheckResult check = LaunchCoordinator.Validate(AerospaceGroundService.Require(), order, forCountdown: order.phase == GroundOrderPhase.Built, requireOperatorOnStation: false);
                sb.AppendLine("发射检查（只读）：" + (check.ok ? "全部通过" : check.Summary));
                sb.AppendLine("发射初值字段：fuel=" + check.fuelKg.ToString("0.#") + "kg payloadMass=" + check.payloadMassKg.ToString("0.#") + "kg dryMass=" + check.dryMassKg.ToString("0.#") + "kg thrust=" + (check.thrustN / 1000.0).ToString("0.#") + "kN twr=" + check.twr.ToString("0.###") + " targetBody=" + check.targetBodyId + " targetAltitude=" + check.targetAltitudeMeters.ToString("0") + "m");
            }
            return sb.ToString();
        }

        private static void SetStoreUnits(int units)
        {
            Guard("40 置供料 " + units + " 单位", () =>
            {
                if (!RequireMap(out Map map)) return;
                List<CompPropellantStore> stores = MapCompCache.StoresOnMap(map);
                if (stores.Count == 0) { Say("本图没有推进剂储罐（DMSNF_PropellantStore）。"); return; }
                var sb = new StringBuilder();
                foreach (CompPropellantStore s in stores)
                {
                    float before = s.StoredKg;
                    s.DebugSetStoredKg(units * 100f);
                    sb.AppendLine("储罐 #" + s.parent.thingIDNumber + "：" + before.ToString("0.#") + " → " + s.StoredKg.ToString("0.#") + " kg（" + s.Units.ToString("0.##") + " 单位）；剩余容量 " + s.FreeKg.ToString("0.#") + " kg。");
                    FlightTrace.Record(new FlightTraceEntry { source = "fueling", occurrence = "debug-set-store", facility = "store#" + s.parent.thingIDNumber, before = before.ToString("0.#") + "kg", after = s.StoredKg.ToString("0.#") + "kg", debug = true, note = "菜单 40 置供料 " + units + " 单位（调试直接设值；不是搬运，不计入守恒）" });
                }
                Info("已置供料 " + units + " 单位（" + (units * 100) + " kg）。");
                Show("置供料 " + units + " 单位", sb.ToString());
            });
        }

        public static void SetStore0() => SetStoreUnits(0);
        public static void SetStore500() => SetStoreUnits(500);
        public static void SetStore1000() => SetStoreUnits(1000);

        public static void PumpNow() => Guard("40 手动加注一次", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单；请先在 30 下单并让殖民者施工完工，或先建立测试场。"); return; }
            if (order.craftId < 0) { Say("订单尚未完工（无成品船籍/逐罐燃料账本）；先让施工完成。当前阶段=" + order.phase); return; }
            AerospaceGroundService service = AerospaceGroundService.Require();
            float storeBefore = FuelingBridge.TotalStoreKg(FuelingBridge.StoresForPad(map, pad.parent.Position));
            float rocketBefore = FuelingBridge.FuelKgOf(order);
            float added = service.PumpNow(order.orderId, 40000f);
            float storeAfter = FuelingBridge.TotalStoreKg(FuelingBridge.StoresForPad(map, pad.parent.Position));
            float rocketAfter = FuelingBridge.FuelKgOf(order);
            bool conserved = Math.Abs((storeAfter + rocketAfter) - (storeBefore + rocketBefore)) <= 0.05f;
            string msg = "加注 " + added.ToString("0.##") + " kg：箭内 " + rocketBefore.ToString("0.##") + " → " + rocketAfter.ToString("0.##") + " kg；储罐合计 " + storeBefore.ToString("0.##") + " → " + storeAfter.ToString("0.##") + " kg；守恒=" + (conserved ? "PASS" : "FAIL（Δ=" + ((storeAfter + rocketAfter) - (storeBefore + rocketBefore)).ToString("0.###") + "）");
            Info(msg);
            FlightTrace.Record(new FlightTraceEntry { source = "fueling", occurrence = "pump", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, craftId = order.craftId, before = "store=" + storeBefore.ToString("0.##") + ";rocket=" + rocketBefore.ToString("0.##"), after = "store=" + storeAfter.ToString("0.##") + ";rocket=" + rocketAfter.ToString("0.##"), firstFailure = conserved ? "" : "加注不守恒", note = msg });
        });

        // ══════════════════════════ 50 发射控制 ══════════════════════════

        private static string BuildLaunchStatus(GroundOrderRecord order)
        {
            var sb = new StringBuilder();
            Map? map = order.mapId >= 0 ? CraftRegistry.FindMap(order.mapId) : null;
            AerospaceGroundService service = AerospaceGroundService.Require();
            CompLaunchPad? pad = service.PadOf(order);
            if (map == null || pad == null) { sb.AppendLine("订单 #" + order.orderId + "：地图或工位不存在。"); return sb.ToString(); }
            LaunchCheckResult check = LaunchCoordinator.Validate(service, order, forCountdown: order.phase == GroundOrderPhase.Built, requireOperatorOnStation: false);
            sb.AppendLine("订单 #" + order.orderId + "（" + order.phase + "）工位 #" + pad.parent.thingIDNumber + "；设计=" + order.designName + "；最近状态=" + order.lastReason);
            sb.AppendLine("阻塞项：" + (check.ok ? "无（全部检查通过）" : check.issues.Count + " 项"));
            foreach (LaunchCheckIssue issue in check.issues) sb.AppendLine("  · [" + issue.code + "] " + issue.message);
            sb.AppendLine("操作者：首选/在岗 pawn=" + (order.operatorPawnId >= 0 ? "#" + order.operatorPawnId : "（未指定）") + "；本次检查候选=" + (check.operatorPawn != null ? "#" + check.operatorPawn.thingIDNumber : "无") + "；操作位=" + check.stationCell + "（控制台=" + check.consoleThingId + "）");
            sb.AppendLine("预约/倒计时：countdown=" + order.countdownTicksLeft + "/" + order.countdownTicksTotal + " tick；waitingOperator=" + order.waitingForOperatorTicks + "；自动加注=" + order.autoFuel + "；consoleThingId=" + order.consoleThingId);
            sb.AppendLine("已占资源：箭内燃料=" + FuelingBridge.FuelKgOf(order).ToString("0.#") + " kg；载荷=" + (pad.Manifest == null ? "缺清单" : pad.Manifest.Count + " 件/" + pad.Manifest.TotalMassKg.ToString("0.#") + " kg(" + pad.Manifest.Status + ")") + "；craftId=" + order.craftId + "（状态=" + (order.craftId >= 0 ? CraftRegistry.Instance?.Get(order.craftId)?.state.ToString() ?? "?" : "-") + "）");
            int launchesThisOrder = 0;
            foreach (LaunchRecord l in service.Launches) if (l != null && l.orderId == order.orderId) launchesThisOrder++;
            int beginTrace = FlightTrace.Snapshot().Count(e => e != null && e.orderId == order.orderId && e.occurrence == "begin-countdown");
            sb.AppendLine("发射请求次数：TryBeginCountdown 追踪=" + beginTrace + " 次；已登记发射记录=" + launchesThisOrder + " 条（成功只应 1 条；失败保留原箭 0 条）");
            if (pad.IsSimple) sb.AppendLine("探空：NFexp 探空适配器（单件探空试验段 + PFL 物理 + 安全落地/回收）真实出大气层并返回，成功结算 A2（见 70 证据）。");
            return sb.ToString();
        }

        public static void LaunchStatus() => Guard("50 发射准备状态", () =>
        {
            if (!PickOrder(out _, out _, out GroundOrderRecord order)) { Say("没有活动订单（先在 30 下单并完成施工/装载/加注）。"); return; }
            Show("发射准备状态", BuildLaunchStatus(order));
            Info("发射准备状态已生成（只读）。");
        });

        public static void PrepareAndLaunch() => Guard("50 准备并发射", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            bool ok = LaunchCoordinator.TryBeginCountdown(order.orderId, out string reason);
            if (ok)
            {
                Info("倒计时开始：" + reason);
                FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "manual-begin-countdown", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, after = "Countdown", note = reason });
            }
            else Say("无法发射：" + reason);
        });

        // ══════════════════════════ 60 飞行与观察 ══════════════════════════

        private static string BuildFlightReport()
        {
            var sb = new StringBuilder();
            if (!LatestLaunch(out AerospaceGroundService service, out LaunchRecord? rec, out LaunchMission? mission) || rec == null)
            {
                sb.AppendLine("尚无发射记录（尚无 L 记录）。先完成 50 的真实发射。");
                return sb.ToString();
            }
            sb.AppendLine("发射记录：" + FlightObserver.Describe(rec));
            sb.AppendLine("起飞参数：燃料=" + rec.fuelKgAtLiftoff.ToString("0.#") + "kg 干重=" + rec.dryMassKg.ToString("0.#") + "kg 载荷质量=" + rec.payloadMassKg.ToString("0.#") + "kg TWR=" + rec.twrAtLiftoff.ToString("0.###") + " 转移成功=" + rec.payloadTransferOk + " 载荷=" + string.Join(",", rec.payloadDefNames ?? new List<string>()));
            sb.AppendLine("任务目标：" + (mission == null ? "（找不到 M" + rec.missionId + "）" : "kind=" + mission.spec.target.kind + " bodyId=" + mission.spec.target.bodyId + " alt=" + mission.spec.target.altitudeMeters.ToString("0") + "m radius=" + mission.spec.target.radiusMeters.ToString("0") + "m desc=" + mission.spec.target.description));
            if (mission != null)
            {
                sb.AppendLine("任务状态：" + mission.status + "（" + mission.statusMessage + "）· 分项结果：" + mission.Results.Describe());
                if (mission.Program?.actions != null)
                {
                    sb.AppendLine("程序动作：");
                    foreach (FlightProgramAction a in mission.Program.actions) sb.AppendLine("  · " + (a?.id ?? "?") + "：" + (a?.actionId ?? "?") + " " + (a?.label ?? ""));
                }
                if (mission.runner?.actionStates != null && mission.runner.actionStates.Count > 0)
                {
                    sb.AppendLine("动作状态：");
                    foreach (FlightActionStateRecord st in mission.runner.actionStates)
                        sb.AppendLine("  · " + st.actionId + "（" + st.typeId + "）state=" + st.state + " code=" + st.code + " msg=" + st.message + " at=" + st.completedAtSeconds.ToString("0.##") + "s");
                }
                FlightProgramContext? c = mission.lastMainContext;
                if (c == null) sb.AppendLine("lastMainContext：尚无（物理步尚未推进/任务未运行）。");
                else
                {
                    sb.AppendLine("lastMainContext：alt=" + c.altitudeMeters.ToString("0.##") + "m radius=" + c.radiusMeters.ToString("0.##") + "m speed=" + c.speedMetersPerSecond.ToString("0.##") + "m/s fuelKg=" + c.fuelKg.ToString("0.#") + " fuelFraction=" + c.fuelFraction.ToString("0.####") + " hasOrbit=" + c.hasOrbit + " groupExists=" + c.groupExists + " groupActive=" + c.groupActive + " stage=" + c.currentStageId + " notes=" + c.notes);
                }
            }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            SpaceEntityGroup? group = sg?.GetGroupById(rec.groupId);
            if (group == null) sb.AppendLine("编队 G" + rec.groupId + "：不存在/已销毁");
            else
            {
                sb.AppendLine("编队：G" + group.GroupId + " IsActive=" + group.IsActive + " IsCircularOrbit=" + group.IsCircularOrbit + " circularRadius=" + group.circularRadius.ToString("0.##") + "m circularCentralBodyId=" + group.circularCentralBodyId + " 实体=[" + string.Join(",", group.GetEntityIds()) + "]");
                if (PhysicsQueries.TryCollectTelemetry(group.GroupId, out TelemetrySnapshot snap))
                {
                    sb.AppendLine("遥测：推进剂质量=" + snap.PropellantMass.ToString("0.#") + "kg / 容量 " + snap.PropellantCapacity.ToString("0.#") + "kg · Δv≈" + snap.ReferenceDeltaV.ToString("0.#") + "m/s · 成员=" + snap.MemberCount + " · 有推进=" + snap.HasPropulsion + (snap.Networks.Count > 0 ? " · 网络=" + string.Join("、", snap.Networks.Select(n => n.Name + ":" + n.MassKg.ToString("0.#") + "kg")) : ""));
                }
                else sb.AppendLine("遥测：TryCollectTelemetry 失败（编队无推进源或已失效）。");
                double estMass = rec.dryMassKg + rec.payloadMassKg + (snap != null ? snap.PropellantMass : 0.0);
                sb.AppendLine("质量/推力：干重 " + rec.dryMassKg.ToString("0.#") + " + 载荷 " + rec.payloadMassKg.ToString("0.#") + " + 遥测推进剂 " + (snap?.PropellantMass ?? 0).ToString("0.#") + " ≈ " + estMass.ToString("0.#") + " kg；设计推力见起飞 TWR=" + rec.twrAtLiftoff.ToString("0.###") + "（PFL 无公开瞬时推力读数，取设计/遥测口径）");
            }
            SpaceEntity? entity = sg?.GetEntityById(rec.entityId);
            sb.AppendLine("实体 E" + rec.entityId + "：" + (entity == null ? "不存在/已销毁" : "存在 Parts=" + entity.Parts?.Count + " group=" + entity.GroupId));
            double targetAlt = rec.targetAltitudeMeters > 0 ? rec.targetAltitudeMeters : AerospaceConstants.FirstFlightTargetAltitudeMeters;
            double alt = mission?.lastMainContext?.altitudeMeters ?? double.NaN;
            bool circular = (mission?.lastMainContext?.hasOrbit ?? false) || (group?.IsCircularOrbit ?? false);
            sb.AppendLine("入轨判据：ActualOrbit=" + (mission?.Results?.StatusOf(FlightOutcomeKind.ActualOrbit).ToString() ?? "无任务") + "；IsCircularOrbit=" + circular + "；目标天体 match=" + (group != null && group.circularCentralBodyId == rec.targetBodyId) + "；高度 " + (double.IsNaN(alt) ? "?" : alt.ToString("0") + " / 目标 " + targetAlt.ToString("0")) + "；载荷舱件完整=" + (entity != null && entity.Parts != null && entity.Parts.Any(p => p != null && !p.isDestroyed && p.GetComponent<PioneerFramework.Components.PayloadBayComponentData>() != null)));
            if (!double.IsNaN(alt) && alt >= targetAlt * 0.9 && !circular)
                sb.AppendLine("★ 高度达标但未圆化：奖励为 0（FlightObserver 只在 ActualOrbit=Succeeded + 真实圆轨 + 目标匹配 + 实体/载荷舱完好 + 科学件清单齐全时提交 A3/A4；高度/动作完成不算入轨）。");
            return sb.ToString();
        }

        public static void FlightObserve() => Guard("60 飞行只读查询", () =>
        {
            Show("飞行与观察（只读）", BuildFlightReport());
            Info("飞行查询已生成（只读）。");
        });

        public static void InjectFuelExhaustion() => Guard("60 注入：爬升中耗尽燃料", () =>
        {
            AerospaceGroundService service = AerospaceGroundService.Require();
            service.forcedFlightFailure = true;
            service.forcedFlightFailureReason = "调试注入：爬升中耗尽燃料（一次性，仅影响下一次观察结算，不改 PFL 物理）";
            Info("已注入下一次飞行失败：爬升中耗尽燃料（一次性；读档清除；不发奖）。在下一次观察（≤30 tick）生效。");
            FlightTrace.Record(new FlightTraceEntry { source = "inject", occurrence = "forced-flight-failure", after = "fuel-exhaustion", debug = true, note = "一次性强制飞行失败注入" });
        });

        // ══════════════════════════ 70 返航、对接和业务 ══════════════════════════

        public static void SourceDiagnostics() => Guard("70 A2/A5/A6/A8/A9 来源诊断", () =>
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            var sb = new StringBuilder();
            sb.AppendLine("【A2/A5/A6/A8/A9 逐项是否合格与来源诊断】");
            (string label, string def, string eventType, string mission)[] items =
            {
                ("A2 探空", AerospaceConstants.ActivitySoundingRocketLaunch, AerospaceConstants.EventLaunchSuccess, AerospaceConstants.MissionSounding),
                ("A5 再入", AerospaceConstants.ActivityReentryThermalProtectionTest, AerospaceConstants.EventReentrySuccess, AerospaceConstants.MissionReentry),
                ("A6 对接", AerospaceConstants.ActivityRendezvousDocking, AerospaceConstants.EventRendezvousDockingComplete, AerospaceConstants.MissionDocking),
                ("A8 业务", AerospaceConstants.ActivityRoutineSpaceOperation, AerospaceConstants.EventRoutineSpaceOperation, AerospaceConstants.MissionRoutine),
                ("A9 穿梭", AerospaceConstants.ActivityShuttleFlight, AerospaceConstants.EventShuttleFlight, AerospaceConstants.MissionShuttle)
            };
            List<string> diag = FollowUpMissions.SourceDiagnostics();
            foreach (var it in items)
            {
                ActivityRule? rule = AerospaceProgram.RuleFor(it.def);
                bool open = program?.IsActivityOpen(it.def) ?? false;
                bool hasRecord = program?.HasRecord(it.def) ?? false;
                int count = program?.SuccessCount(it.def) ?? 0;
                string source = diag.FirstOrDefault(x => x.StartsWith(it.def + "：", StringComparison.Ordinal)) ?? "（无来源诊断行）";
                string verdict = source.Contains("缺少事件来源") ? "不合格：缺少真实来源（只能走隔离模拟账演示）" : "来源已接通（需真实任务证据；失败/缺证据不发奖）";
                sb.AppendLine("· " + it.label + "（" + it.def + "）：来源=" + verdict + "；活动开放=" + (open ? "是" : "否") + "；记录=" + (hasRecord ? "有" : "无") + "；成功次数=" + count);
                sb.AppendLine("    " + source);
            }
            sb.AppendLine();
            sb.AppendLine("R11 可选前置：" + OptionalPrerequisites.OptionalDependencyReport());
            Show("A2/A5/A6/A8/A9 来源诊断", sb.ToString());
            Info("来源诊断已生成。");
        });

        public static void DockingScan() => Guard("70 A6 对接只读扫描", () =>
        {
            var sb = new StringBuilder();
            CraftDockingLedger? ledger = CraftDockingLedger.Instance;
            CraftRegistry? registry = CraftRegistry.Instance;
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            AerospaceProgram? program = AerospaceProgram.Instance;
            sb.AppendLine("【A6 对接只读检查】CraftDockingLedger=" + (ledger != null ? "已加载" : "缺失") + "；CraftRegistry=" + (registry != null ? "已加载" : "缺失") + "；SpaceGameComp=" + (sg != null ? "已加载" : "缺失"));
            if (ledger == null || registry == null || sg == null || program == null) { Show("A6 对接只读扫描", sb.ToString()); return; }
            int n = 0;
            foreach (CraftDockRelation rel in ledger.Relations)
            {
                if (rel == null) continue;
                n++;
                int host = rel.hostCraftId, visitor = rel.visitorCraftId;
                CraftRecord? h = registry.Get(host);
                CraftRecord? v = registry.Get(visitor);
                SpaceEntityGroup? hg = h?.groupId >= 0 ? sg.GetGroupById(h!.groupId) : null;
                SpaceEntityGroup? vg = v?.groupId >= 0 ? sg.GetGroupById(v!.groupId) : null;
                sb.AppendLine("关系：hostCraft=" + host + " visitorCraft=" + visitor + " operationId=" + (rel.operationId ?? "") + " normalized=" + FollowUpMissions.NormalizeDockOccurrence(rel.operationId));
                sb.AppendLine("  host: craft=" + (h == null ? "缺失" : "state=" + h.state + " group=" + h.groupId + " 在轨=" + (hg?.IsCircularOrbit ?? false)) + "；visitor: craft=" + (v == null ? "缺失" : "state=" + v.state + " group=" + v.groupId + " 在轨=" + (vg?.IsCircularOrbit ?? false)));
                if (h == null || v == null || hg == null || vg == null) { sb.AppendLine("  结算判定：否（船籍或编队缺失）"); continue; }
                bool probeOk = PhysicsQueries.TryGetRendezvousProbe(hg.GroupId, vg.GroupId, out double dist, out double relVel, out double phase);
                sb.AppendLine("  交会探针：ok=" + probeOk + (probeOk ? " 距离=" + dist.ToString("0.###") + " km 相对速度=" + relVel.ToString("0.###") + " m/s 相位差=" + phase.ToString("0.###") + "°" : "") + "；阈值 ≤ " + FollowUpMissions.DockingMaxRendezvousKm.ToString("0") + " km");
                int lo = Math.Min(host, visitor), hi = Math.Max(host, visitor);
                var evt = new AerospaceEvent { sourceKind = "docking", sourceInstanceId = "dockpair:" + lo + ":" + hi, occurrenceId = FollowUpMissions.NormalizeDockOccurrence(rel.operationId), eventType = AerospaceConstants.EventRendezvousDockingComplete, missionKind = AerospaceConstants.MissionDocking, success = true, relatedId = "craft:" + lo + "+" + hi + ";group:" + h.groupId + "+" + v.groupId, gameTick = Find.TickManager?.TicksGame ?? 0, note = "read-only docking scan" };
                ActivitySettlement preview = program.Preview(evt);
                bool wouldSettle = preview.accepted && probeOk && dist <= FollowUpMissions.DockingMaxRendezvousKm;
                sb.AppendLine("  结算判定：" + (wouldSettle ? "会结算（Once）" : "不会结算") + "；预览 accepted=" + preview.accepted + " duplicate=" + preview.duplicate + " reject=" + preview.rejectReason + "；来源键=" + evt.sourceInstanceId + "；活动键=" + evt.occurrenceId + (probeOk && dist > FollowUpMissions.DockingMaxRendezvousKm ? "；原因：距离超过阈值（仅靠近，未对接）" : ""));
            }
            if (n == 0) sb.AppendLine("当前没有任何对接关系（CraftDockingLedger.Relations 为空）：A6 无法结算。PFL 有 CraftDockingService/Dock 接口，但 NF 当前无无图双器接近场景来源；A6 只能走真实对接关系 + 双方在轨 + 距离阈值。");
            Show("A6 对接只读扫描", sb.ToString());
            Info("A6 只读扫描完成。");
        });

        // ══════════════════════════ 80 结算与读档 ══════════════════════════

        public static void PreviewRecent() => Guard("80 预览最近事件", () =>
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            if (program == null) { Say("缺少航天账本组件（AerospaceProgram）。"); return; }
            var sb = new StringBuilder();
            AerospaceEvent? evt = null;
            if (!string.IsNullOrEmpty(program.lastSimSourceInstanceId))
            {
                evt = new AerospaceEvent
                {
                    sourceKind = "debug-sim", sourceInstanceId = program.lastSimSourceInstanceId, occurrenceId = program.lastSimOccurrenceId,
                    eventType = program.lastSimEventType, missionKind = program.lastSimMissionKind, testKind = program.lastSimTestKind,
                    success = program.lastSimSuccess, payloadDefNames = new List<string>(program.lastSimPayloads ?? new List<string>()),
                    multiplier = program.lastSimMultiplier, debug = true, note = "preview of last simulation"
                };
            }
            else
            {
                IReadOnlyList<ActivityReceipt> recent = program.RecentFormalReceipts(1);
                ActivityReceipt? last = recent.Count > 0 ? recent[recent.Count - 1] : null;
                if (last != null)
                {
                    ActivityRule? rule = AerospaceProgram.RuleFor(last.activityDefName);
                    evt = new AerospaceEvent
                    {
                        sourceKind = last.sourceKind, sourceInstanceId = last.sourceInstanceId, occurrenceId = last.occurrenceId,
                        eventType = last.eventType, missionKind = last.missionKind, testKind = rule?.testKind ?? "",
                        success = true, payloadDefNames = rule?.requiresSciencePayload == true ? new List<string> { AerospaceConstants.SciencePayloadDefName } : new List<string>(),
                        multiplier = last.multiplier, debug = false, relatedId = last.relatedId, note = "rebuild preview from last formal receipt"
                    };
                }
            }
            if (evt == null) { Say("尚无最近模拟或正式事件可预览；先用菜单 10 模拟一次或完成一次真实活动。"); return; }
            ActivitySettlement p = program.Preview(evt);
            sb.AppendLine("预览事件（不写账）：sourceKind=" + evt.sourceKind + " source=" + evt.sourceInstanceId + " occurrence=" + evt.occurrenceId + " event=" + evt.eventType + " mission=" + evt.missionKind + " test=" + evt.testKind + " success=" + evt.success + " payload=[" + string.Join(",", evt.payloadDefNames ?? new List<string>()) + "] multiplier=" + evt.multiplier + " debug=" + evt.debug);
            sb.AppendLine("预览结果：accepted=" + p.accepted + " duplicate=" + p.duplicate + " reject=" + p.rejectReason + " summary=" + p.summary);
            sb.AppendLine("命中条件（服务端判定）：" + DescribeSettlement(p));
            Show("预览最近事件（program.Preview）", sb.ToString());
            Info("最近事件预览已生成（只读，不写账）。");
        });

        private static string DescribeSettlement(ActivitySettlement s)
        {
            if (s == null) return "（无结果）";
            var sb = new StringBuilder();
            sb.Append("来源键=").Append(string.IsNullOrEmpty(s.sourceInstanceId) ? "—" : s.sourceInstanceId);
            sb.Append("；发生项/活动键=").Append(string.IsNullOrEmpty(s.occurrenceId) ? "—" : s.occurrenceId).Append("（").Append(s.eventType).Append("/").Append(s.missionKind).Append("）");
            sb.Append("；数据 ").Append(s.dataBefore.ToString("0.###")).Append(" → ").Append(s.dataAfter.ToString("0.###"));
            if (s.grants != null && s.grants.Count > 0)
            {
                sb.Append("；grants=[");
                for (int i = 0; i < s.grants.Count; i++)
                {
                    ActivityGrant g = s.grants[i];
                    if (i > 0) sb.Append(" | ");
                    sb.Append(g.activityDefName).Append(" key=").Append(g.key).Append(" base=").Append(g.baseData.ToString("0.###"))
                      .Append(" multiplier=").Append(g.multiplier.ToString("0.###")).Append(" prior=").Append(g.priorCount)
                      .Append(" decay=").Append(g.decayFactor.ToString("0.####")).Append(" gain=").Append(g.dataGain.ToString("0.###"))
                      .Append(" after=").Append(g.dataAfter.ToString("0.###")).Append(" record=").Append(g.recordCreated);
                }
                sb.Append("]");
            }
            if (s.rejections != null && s.rejections.Count > 0)
            {
                sb.Append("；rejections=[");
                for (int i = 0; i < s.rejections.Count; i++)
                {
                    if (i > 0) sb.Append(" | ");
                    ActivityRejection rj = s.rejections[i];
                    sb.Append(rj.code).Append(":").Append(rj.activityDefName).Append(":").Append(rj.message);
                }
                sb.Append("]");
            }
            return sb.ToString();
        }

        public static void ReplaySimTwice() => Guard("80 重放同一事件两次", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            if (string.IsNullOrEmpty(program.lastSimSourceInstanceId))
            {
                program.Simulate(AerospaceConstants.EventEngineTestComplete, AerospaceConstants.MissionEngineTest, AerospaceConstants.TestKindChemical, null, 1.0, 1);
            }
            int beforeReceipts = program.DebugReceiptCount;
            double beforeData = program.DebugData;
            ActivitySettlement first = program.ReplayLastSimulation();
            ActivitySettlement second = program.ReplayLastSimulation();
            var sb = new StringBuilder();
            sb.AppendLine("重放最近模拟事件两次（同一 source/occurrence → 应全部去重，不变更模拟账；正式账不受影响）：");
            sb.AppendLine("来源=" + program.lastSimSourceInstanceId + " 发生项=" + program.lastSimOccurrenceId + " 事件=" + program.lastSimEventType);
            sb.AppendLine("第 1 次：accepted=" + first.accepted + " duplicate=" + first.duplicate + " reject=" + first.rejectReason + " summary=" + first.summary + " ｜ " + DescribeSettlement(first));
            sb.AppendLine("第 2 次：accepted=" + second.accepted + " duplicate=" + second.duplicate + " reject=" + second.rejectReason + " summary=" + second.summary + " ｜ " + DescribeSettlement(second));
            sb.AppendLine("模拟账：收据 " + beforeReceipts + " → " + program.DebugReceiptCount + "；模拟数据 " + beforeData.ToString("0.###") + " → " + program.DebugData.ToString("0.###") + "；正式收据=" + program.ReceiptCount + "（不变）");
            sb.AppendLine("判定：" + ((first.duplicate && second.duplicate && program.DebugReceiptCount == beforeReceipts) ? "PASS：重放被去重，模拟账未增长" : "注意：重放未按 duplicate 处理（请检查账本状态）"));
            Show("重放同一事件两次（去重）", sb.ToString());
            Info("重放两次完成。");
        });

        // ══════════════════════════ 90 报告与清理 ══════════════════════════

        private static Thing? PickInspectable()
        {
            Thing? sel = Find.Selector?.SingleSelectedThing;
            if (sel != null && NFexpDiagnostics.IsNfInspectable(sel)) return sel;
            Map? map = CurrentMap();
            if (map == null) return null;
            foreach (string defName in new[] { TestSceneDefs.EngineTestStand, TestSceneDefs.AssemblyCenter, TestSceneDefs.OrbitalLaunchPad, TestSceneDefs.PropellantStore, TestSceneDefs.LaunchConsole, TestSceneDefs.EngineTestConsole })
            {
                ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                if (def == null || map.listerThings == null) continue;
                Thing? t = map.listerThings.ThingsOfDef(def).FirstOrDefault();
                if (t != null) return t;
            }
            return null;
        }

        public static void CopyDiagnostics() => Guard("90 复制当前对象诊断", () =>
        {
            Thing? target = PickInspectable();
            if (target == null) { Say("没有选中 NFexp 对象，且本图没有 NF 设施；请先选中试车台/控制台/中心/工位/储罐/在建箭/成品。"); return; }
            string text = NFexpDiagnostics.BuildReport(target, Prefs.DevMode);
            Log.Message("[NFexp·诊断] " + text);
            bool copied = DebugReportExporter.CopyToClipboard(text);
            string fileName = "";
            try { DebugReportExporter.Export("NFexp_Diagnose_" + target.def.defName, text, out fileName); }
            catch (Exception e) { Log.Warning("[NFexp·诊断] 导出失败：" + e.Message); }
            Info("对象诊断：日志" + (copied ? " + 剪贴板" : "") + (fileName.Length > 0 ? " + 导出 " + fileName : "") + "（不含用户路径/殖民者姓名/存档）。");
        });

        private static string BuildLaunchReportText(LaunchRecord rec)
        {
            AerospaceGroundService service = AerospaceGroundService.Require();
            GroundOrderRecord? order = service.GetOrder(rec.orderId);
            LaunchMission? mission = LaunchMissionService.Instance?.GetMission(rec.missionId);
            var sb = new StringBuilder();
            sb.AppendLine("【NFexp 最近发射报告】");
            sb.AppendLine("launchId=L" + rec.launchId + " · orderId=#" + rec.orderId + " · craftId=" + rec.craftId + " · missionId=M" + rec.missionId + " · groupId=G" + rec.groupId + " · entityId=E" + rec.entityId + " · mapId=" + rec.mapId);
            sb.AppendLine("任务种类=" + rec.missionKind + " · 设计=" + rec.designId + " · 目标 body=" + rec.targetBodyId + " alt=" + rec.targetAltitudeMeters.ToString("0") + "m radius=" + rec.targetRadiusMeters.ToString("0") + "m");
            sb.AppendLine("载荷=[" + string.Join(",", rec.payloadDefNames ?? new List<string>()) + "] · payloadThingIds=[" + string.Join(",", rec.payloadThingIds ?? new List<int>()) + "] · 起飞转移成功=" + rec.payloadTransferOk);
            sb.AppendLine("起飞燃料=" + rec.fuelKgAtLiftoff.ToString("0.#") + "kg · 干重=" + rec.dryMassKg.ToString("0.#") + "kg · 载荷质量=" + rec.payloadMassKg.ToString("0.#") + "kg · TWR=" + rec.twrAtLiftoff.ToString("0.###"));
            sb.AppendLine("开始 tick=" + rec.launchedTick.ToString("0") + " · 结束 tick=" + rec.endedTick.ToString("0") + " · 状态=" + rec.status + " · 已结算=" + rec.settled + " · 入轨成功=" + rec.orbitSuccess);
            sb.AppendLine("失败原因=" + (string.IsNullOrEmpty(rec.failureReason) ? "（无）" : rec.failureReason));
            sb.AppendLine("结算=" + (string.IsNullOrEmpty(rec.settleSummary) ? "（尚未结算）" : rec.settleSummary));
            sb.AppendLine("来源注记=" + (string.IsNullOrEmpty(rec.sourceNote) ? "（无）" : rec.sourceNote));
            sb.AppendLine("观察器描述：" + FlightObserver.Describe(rec));
            sb.AppendLine("任务：" + (mission == null ? "（找不到任务）" : "M" + mission.missionId + " status=" + mission.status + " msg=" + mission.statusMessage + " · 分项=" + mission.Results.Describe()));
            if (order != null) sb.AppendLine("订单：#" + order.orderId + " phase=" + order.phase + " pad=" + order.padThingId + " center=" + order.centerThingId + " design=" + order.designName + " lastReason=" + order.lastReason);
            List<FlightTraceEntry> hits = FlightTrace.Snapshot().Where(e => e != null && (e.launchId == rec.launchId || (e.orderId == rec.orderId && e.orderId >= 0))).ToList();
            sb.AppendLine("追踪链命中 " + hits.Count + " 条（最近 20）：");
            foreach (FlightTraceEntry e in hits.Skip(Math.Max(0, hits.Count - 20))) sb.AppendLine(FlightTraceFormat.FormatEntry(e));
            return sb.ToString();
        }

        public static void ExportLaunchReport() => Guard("90 导出最近发射报告", () =>
        {
            if (!LatestLaunch(out _, out LaunchRecord? rec, out _) || rec == null) { Say("尚无发射记录可导出。"); return; }
            string text = BuildLaunchReportText(rec);
            Log.Message("[NFexp·发射报告] " + text);
            string path = DebugReportExporter.Export("NFexp_LaunchReport_L" + rec.launchId, text, out string fileName);
            Info("最近发射报告已导出：" + fileName + "（含 ID/载荷/燃料/成功失败/结算；不含用户路径/殖民者姓名）。");
            Show("最近发射报告 L" + rec.launchId, text);
        });

        public static void CancelInjections() => Guard("90 取消单次注入", () =>
        {
            Map? map = CurrentMap();
            var cleared = new List<string>();
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            if (service != null)
            {
                if (service.forcedLaunchRejectReason.Length > 0) cleared.Add("forcedLaunchRejectReason=" + service.forcedLaunchRejectReason);
                if (service.forcedFlightFailure) cleared.Add("forcedFlightFailure=" + service.forcedFlightFailureReason);
            }
            TestScene.CancelOneShotInjections(map);
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            if (d != null)
            {
                if (d.accidentWatchActive) { d.accidentWatchActive = false; d.accidentCheckResult = "事故对照已取消。"; cleared.Add("事故对照"); }
                if (d.pendingKind != NFexpPendingKind.None) cleared.Add("pending=" + d.pendingKind);
            }
            int stands = 0;
            if (map != null)
                foreach (Thing t in map.listerThings.ThingsOfDef(EngineStandDefOf.DMSNF_EngineTestStand))
                    if (t?.TryGetComp<CompEngineStand>() is { } st && st.ForcedOutcome != EngineTestOutcome.None) { st.ClearForcedOutcome(); stands++; }
            Info("已取消单次注入：" + (cleared.Count == 0 && stands == 0 ? "没有生效中的强制开关/断点" : string.Join("、", cleared) + (stands > 0 ? "、试车台强制结果 " + stands + " 个" : "")) + "。");
        });

        public static void ListOrphanOrders() => Guard("90 列出孤立订单与持有者", () =>
        {
            AerospaceGroundService service = AerospaceGroundService.Require();
            var sb = new StringBuilder();
            sb.AppendLine("【孤立订单与持有者检查】订单 " + service.Orders.Count + " 条；发射记录 " + service.Launches.Count + " 条");
            int orphans = 0;
            foreach (GroundOrderRecord o in service.Orders)
            {
                if (o == null) continue;
                Map? map = service.MapOf(o);
                CompLaunchPad? pad = service.PadOf(o);
                CraftRecord? craft = o.craftId >= 0 ? CraftRegistry.Instance?.Get(o.craftId) : null;
                LaunchRecord? launch = null;
                foreach (LaunchRecord l in service.Launches) if (l != null && l.orderId == o.orderId) { launch = l; break; }
                bool padMissing = map == null || pad == null;
                bool craftBad = o.craftId >= 0 && (craft == null || craft.state == CraftState.Destroyed);
                if (padMissing || craftBad) orphans++;
                sb.AppendLine("· 订单 #" + o.orderId + " phase=" + o.phase + " padThing=" + o.padThingId + " map=" + o.mapId + " center=" + o.centerThingId + " craft=" + o.craftId + " launch=" + o.launchId);
                sb.AppendLine("    持有者：工位=" + (pad == null ? "缺失/被拆（孤立）" : "#" + pad.parent.thingIDNumber + " 订单字段=" + pad.OrderId + " 状态=" + pad.Assembler?.StateText) + "；中心=" + (map != null && MapCompCache.FindThingById(map, o.centerThingId) != null ? "在场" : "缺失（不影响工位订单）"));
                sb.AppendLine("    实物：craft=" + (craft == null ? (o.craftId >= 0 ? "缺失" : "尚未登记") : "C" + craft.craftId + " state=" + craft.state + " entity=" + craft.entityId + " group=" + craft.groupId) + "；发射=" + (launch == null ? "无" : FlightObserver.Describe(launch)) + "；最近状态=" + o.lastReason);
            }
            foreach (LaunchRecord l in service.Launches)
            {
                if (l == null || l.settled) continue;
                LaunchMission? mission = LaunchMissionService.Instance?.GetMission(l.missionId);
                if (mission == null || !mission.IsActive) { orphans++; sb.AppendLine("· 未结算发射 L" + l.launchId + "：mission=" + (mission == null ? "缺失" : mission.status.ToString()) + " status=" + l.status + "（孤立）"); }
            }
            sb.AppendLine("合计疑似孤立：" + orphans + " 条（仅报告；不自动删除/改动）。");
            Show("孤立订单与持有者", sb.ToString());
            Info("孤立订单检查完成。");
        });

        public static void PreviewCleanup() => Guard("90 预览清理测试场", () =>
        {
            Show("测试场清理预览", TestScene.CleanupPreviewText());
            Info("清理预览已生成（只读）。");
        });

        public static void ExecuteCleanup() => Guard("90 执行清理测试场", () =>
        {
            string msg = TestScene.Cleanup(out string detail);
            Info(msg);
            Show("测试场清理结果与未清项", detail);
        });

        // ══════════════════════════ DEV 检查 ══════════════════════════

        public static void InspectSelected() => Guard("DEV 检查选中对象", () =>
        {
            Thing? sel = Find.Selector?.SingleSelectedThing;
            if (sel == null) { Say("没有选中对象；请选中 NF 设施/在建箭/成品，或用设施子菜单。"); return; }
            if (!NFexpDiagnostics.IsNfInspectable(sel)) { Say("选中对象不是 NFexp 可检查对象（" + NFexpDiagnostics.SafeLabel(sel) + "）。"); return; }
            Window_NFexpDiagnostics.OpenFor(sel);
        });
    }
}
