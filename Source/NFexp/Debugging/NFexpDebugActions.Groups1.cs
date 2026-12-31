using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Payload;
using NFexp.Research;
using NFexp.Testing;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Debugging
{
    public static partial class NFexpDebugActions
    {
        // ══════════════════════════ 00 追加 ══════════════════════════

        public static void EnsureTestPersonnel() => Guard("00 确保测试人员", () =>
        {
            if (!RequireMap(out Map map)) return;
            string report = TestScene.EnsureTestStaff(map, true, out int before, out int after);
            Info("测试人员：" + before + " → " + after + " 名可值守/可试车候选。");
            Show("测试人员（现有殖民者，启用研究工作并提升研究技能）", report);
        });

        // ══════════════════════════ 10 追加 ══════════════════════════

        private static ActivityRule[] RecordRules()
        {
            AerospaceProgram program = AerospaceProgram.Require();
            return AerospaceProgram.LoadRules().Where(r => r.grantsRecord).ToArray();
        }

        public static void RemoveRecordMenu() => Guard("10 单独移除专项记录", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            ActivityRule[] rules = RecordRules();
            if (rules.Length == 0) { Say("没有 grantsRecord 的活动规则。"); return; }
            var options = new List<FloatMenuOption>();
            foreach (ActivityRule rule in rules)
            {
                ActivityRule captured = rule;
                options.Add(new FloatMenuOption("移除记录：" + ActivityName(rule.defName) + "（" + rule.defName + "）；当前=" + (program.HasRecord(rule.defName) ? "有" : "无"), () =>
                {
                    Guard("10 移除记录", () =>
                    {
                        AerospaceProgram p = AerospaceProgram.Require();
                        p.DebugRemoveRecord(captured.defName);
                        Info("已移除专项记录（调试调整，不改收据/次数/衰减）：" + captured.defName + "；HasRecord=" + (p.HasRecord(captured.defName) ? "有" : "无") + "；RecordCount=" + p.RecordCount);
                        FlightTrace.Record(new FlightTraceEntry { source = "debug-record", occurrence = "remove-record", activity = captured.defName, after = "HasRecord=false", debug = true, note = "菜单 10 DebugRemoveRecord（仅调试调整）" });
                    });
                }));
            }
            if (Find.WindowStack != null) Find.WindowStack.Add(new FloatMenu(options));
        });

        public static void AddRecordMenu() => Guard("10 单独补专项记录", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            ActivityRule[] rules = RecordRules();
            if (rules.Length == 0) { Say("没有 grantsRecord 的活动规则。"); return; }
            var options = new List<FloatMenuOption>();
            foreach (ActivityRule rule in rules)
            {
                ActivityRule captured = rule;
                options.Add(new FloatMenuOption("补记录：" + ActivityName(rule.defName) + "（" + rule.defName + "）；当前=" + (program.HasRecord(rule.defName) ? "有" : "无"), () =>
                {
                    Guard("10 补记录", () =>
                    {
                        AerospaceProgram p = AerospaceProgram.Require();
                        p.DebugAddRecord(captured.defName);
                        Info("已补专项记录（调试调整，不改收据/次数/衰减）：" + captured.defName + "；HasRecord=" + (p.HasRecord(captured.defName) ? "有" : "无") + "；RecordCount=" + p.RecordCount);
                        FlightTrace.Record(new FlightTraceEntry { source = "debug-record", occurrence = "add-record", activity = captured.defName, after = "HasRecord=true", debug = true, note = "菜单 10 DebugAddRecord（仅调试调整）" });
                    });
                }));
            }
            if (Find.WindowStack != null) Find.WindowStack.Add(new FloatMenu(options));
        });

        public static void ResetAdjustments() => Guard("10 重置调试调整", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            double beforeData = program.Data;
            int beforeRecords = program.RecordCount;
            program.DebugResetAdjustments();
            Info("已重置调试数据/记录调整：数据 " + beforeData.ToString("0.###") + " → " + program.Data.ToString("0.###") + "；RecordCount " + beforeRecords + " → " + program.RecordCount + "（回到收据状态）。");
            FlightTrace.Record(new FlightTraceEntry { source = "debug-record", occurrence = "reset-adjustments", before = "data=" + beforeData.ToString("0.###") + ";records=" + beforeRecords, after = "data=" + program.Data.ToString("0.###") + ";records=" + program.RecordCount, debug = true });
        });

        private static void SimulateRule(ActivityRule rule, int times)
        {
            AerospaceProgram program = AerospaceProgram.Require();
            var payloads = rule.requiresSciencePayload ? new List<string> { AerospaceConstants.SciencePayloadDefName } : null;
            double beforeDebugData = program.DebugData;
            int beforeReceipts = program.DebugReceiptCount;
            List<ActivitySettlement> results = program.Simulate(rule.eventId, rule.missionKind, rule.testKind, payloads, 1.0, times);
            double gain = results.Sum(r => r.TotalGain);
            string detail = string.Join("；", results.Select(r => (r.accepted ? "接受" : r.duplicate ? "重复" : "拒绝:" + r.rejectReason) + "(" + describeGrants(r) + ")"));
            Info("模拟 " + rule.eventId + "/" + rule.missionKind + " ×" + times + "（写隔离模拟账）：接受 " + results.Count(r => r.accepted) + " / 重复 " + results.Count(r => r.duplicate) + " / 拒绝 " + results.Count(r => !r.accepted && !r.duplicate) + "；模拟数据 " + beforeDebugData.ToString("0.###") + " → " + program.DebugData.ToString("0.###") + "（+" + gain.ToString("0.###") + "）；模拟收据 " + beforeReceipts + " → " + program.DebugReceiptCount + "；正式账不变。");
            FlightTrace.Record(new FlightTraceEntry { source = "debug-sim", occurrence = "simulate", activity = rule.defName, before = "debugData=" + beforeDebugData.ToString("0.###") + ";debugReceipts=" + beforeReceipts, after = "debugData=" + program.DebugData.ToString("0.###") + ";debugReceipts=" + program.DebugReceiptCount, debug = true, note = detail });
            Show("隔离模拟：" + rule.defName + " ×" + times, "事件=" + rule.eventId + " 任务=" + rule.missionKind + " 试车=" + rule.testKind + " 载荷=" + (payloads != null ? string.Join(",", payloads) : "（无）") + " multiplier=1\n" + detail + "\n模拟账：" + program.DebugReceiptCount + " 条收据 / 数据 " + program.DebugData.ToString("0.###") + "；正式账：数据 " + program.Data.ToString("0.###") + " / 记录 " + program.RecordCount + " / 收据 " + program.ReceiptCount);
        }

        private static string describeGrants(ActivitySettlement s)
            => s == null || s.grants == null || s.grants.Count == 0 ? "无收益" : string.Join("+", s.grants.Select(g => g.activityDefName.Replace("DMSNF_Activity_", "") + ":" + g.dataGain.ToString("0.###") + (g.recordCreated ? "+记录" : "")));

        private static void SimulateMenu(int times)
        {
            Guard("10 模拟活动 ×" + times, () =>
            {
                var rules = AerospaceProgram.LoadRules().Where(r => r.grantsRecord || r.baseData > 0).ToList();
                var options = new List<FloatMenuOption>();
                foreach (ActivityRule rule in rules)
                {
                    ActivityRule captured = rule;
                    options.Add(new FloatMenuOption(ActivityName(rule.defName) + "（" + rule.eventId + "/" + rule.missionKind + (string.IsNullOrEmpty(rule.testKind) ? "" : "/" + rule.testKind) + "）×" + times + " → 隔离模拟账", () =>
                    {
                        Guard("10 模拟 ×" + times, () => SimulateRule(captured, times));
                    }));
                }
                if (Find.WindowStack != null) Find.WindowStack.Add(new FloatMenu(options));
            });
        }

        public static void Simulate1() => SimulateMenu(1);
        public static void Simulate2() => SimulateMenu(2);
        public static void Simulate10() => SimulateMenu(10);

        public static void SimulateAllOnce() => Guard("10 模拟 9 项活动各 1 次", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            double before = program.DebugData;
            int beforeReceipts = program.DebugReceiptCount;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var sb = new StringBuilder();
            foreach (ActivityRule rule in AerospaceProgram.LoadRules())
            {
                string sig = rule.eventId + "|" + rule.missionKind + "|" + rule.testKind;
                if (!seen.Add(sig)) continue;
                bool sci = AerospaceProgram.LoadRules().Any(r => r.eventId == rule.eventId && r.missionKind == rule.missionKind && r.requiresSciencePayload);
                var payloads = sci ? new List<string> { AerospaceConstants.SciencePayloadDefName } : null;
                List<ActivitySettlement> results = program.Simulate(rule.eventId, rule.missionKind, rule.testKind, payloads, 1.0, 1);
                ActivitySettlement s = results[results.Count - 1];
                sb.AppendLine("· " + rule.eventId + "/" + rule.missionKind + " → " + (s.accepted ? "接受" : s.duplicate ? "重复" : "拒绝:" + s.rejectReason) + "；grants=" + describeGrants(s));
            }
            sb.AppendLine("模拟账：" + beforeReceipts + " → " + program.DebugReceiptCount + " 条；数据 " + before.ToString("0.###") + " → " + program.DebugData.ToString("0.###") + "；正式账仍为数据 " + program.Data.ToString("0.###") + " / 收据 " + program.ReceiptCount + "（未被模拟改动）。");
            Show("隔离模拟：9 项活动各 1 次", sb.ToString());
            Info("已模拟全部 9 项活动各 1 次（仅隔离模拟账）；正式账不变。");
        });

        public static void ClearSimulation() => Guard("10 清空隔离模拟账", () =>
        {
            AerospaceProgram program = AerospaceProgram.Require();
            int before = program.DebugReceiptCount;
            double beforeData = program.DebugData;
            program.DebugClearSimulation();
            Info("已清空隔离模拟账：收据 " + before + " → " + program.DebugReceiptCount + "；模拟数据 " + beforeData.ToString("0.###") + " → " + program.DebugData.ToString("0.###") + "；正式账不变（数据 " + program.Data.ToString("0.###") + " / 收据 " + program.ReceiptCount + "）。");
        });

        // ══════════════════════════ 20 追加 ══════════════════════════

        private static void ForceOutcomeAction(EngineTestOutcome outcome)
        {
            Guard("20 指定下一次结果：" + EngineStandText.OutcomeLabel(outcome), () =>
            {
                if (!PickStand(out _, out CompEngineStand stand, out string reason)) { Say(reason); return; }
                bool ok = EngineStandDebug.ForceNextOutcome(stand, outcome, out string r);
                if (!ok) { Say("指定失败：" + r); return; }
                bool accident = outcome == EngineTestOutcome.Fire || outcome == EngineTestOutcome.Explosion || outcome == EngineTestOutcome.Detach;
                if (accident) RecordAccidentBaseline(stand);
                Info("已指定下一次试车结果为：" + EngineStandText.OutcomeLabel(outcome) + "（一次性；按实例；取消/离岗/读档清除）。" + (accident ? "已记录事故登记对照基线（事故不得登记或增加衰减次数）。" : ""));
                FlightTrace.Record(new FlightTraceEntry { source = "engine-test", occurrence = "force-outcome", facility = "stand#" + stand.parent.thingIDNumber, activity = StandActivity(stand), after = "forced=" + outcome, debug = true, note = "一次性强制结果（按实例）" });
            });
        }

        public static void StandForceSuccess() => ForceOutcomeAction(EngineTestOutcome.Success);
        public static void StandForceExplosion() => ForceOutcomeAction(EngineTestOutcome.Explosion);
        public static void StandForceDetach() => ForceOutcomeAction(EngineTestOutcome.Detach);

        public static void StandCycleMultiplier() => Guard("20 切换装药倍率", () =>
        {
            if (!PickStand(out _, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            List<float> allowed = stand.Config.allowedMultipliers;
            if (allowed == null || allowed.Count == 0) { Say("试车台未配置可用的装药倍率档位。"); return; }
            double current = stand.Multiplier;
            int idx = -1;
            for (int i = 0; i < allowed.Count; i++) if (Math.Abs(allowed[i] - current) <= 1e-6) { idx = i; break; }
            double next = allowed[(idx + 1 + allowed.Count) % allowed.Count];
            if (!EngineStandDebug.SetMultiplier(stand, next, out string r)) { Say("切换倍率失败：" + r); return; }
            EngineStandPreview p = EngineStandDebug.Preview(stand);
            Info("装药倍率 " + EngineStandText.Mul(current) + " → " + EngineStandText.Mul(next) + "；预计数据 " + p.expectedData.ToString("0.###") + "；风险合计 " + (p.totalAccidentChance * 100).ToString("0.##") + "%（备选档位：" + string.Join("/", allowed.Select(x => EngineStandText.Mul(x))) + "）。");
        });

        public static void StandCycleProject() => Guard("20 切换试车项目", () =>
        {
            if (!PickStand(out _, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            EngineTestProjectKind current = stand.ProjectKind;
            EngineTestProjectKind next = current == EngineTestProjectKind.Chemical ? EngineTestProjectKind.Electric : EngineTestProjectKind.Chemical;
            if (!EngineStandDebug.SelectProject(stand, next, out string r)) { Say("切换项目失败：" + r); return; }
            EngineStandPreview p = EngineStandDebug.Preview(stand);
            Info("试车项目 " + EngineStandText.ProjectLabel(current) + " → " + EngineStandText.ProjectLabel(next) + "；消耗 燃料 " + p.fuelRequired + " / 钢 " + p.steelRequired + " / 零部件 " + p.componentsRequired + "；工作量 " + p.workRequired.ToString("0.#") + "；预计数据 " + p.expectedData.ToString("0.###"));
        });

        private static bool EnsurePreparedStand(Map map, CompEngineStand stand, out string report)
        {
            var sb = new StringBuilder();
            if (stand.Phase == EngineStandPhase.Idle)
            {
                if (!EngineStandDebug.SelectProject(stand, EngineTestProjectKind.Chemical, out string pr)) { report = "选择项目失败：" + pr; return false; }
                sb.Append("已选化学试车项目。");
            }
            if (stand.Phase == EngineStandPhase.Preparing)
            {
                if (EngineStandDebug.AddMissingMaterials(stand, out string mr)) sb.Append("已补齐材料。");
                else if (!string.IsNullOrEmpty(mr)) sb.Append("材料：" + mr + "。");
            }
            EngineStandPreview p = EngineStandDebug.Preview(stand);
            if (!p.canStart)
            {
                report = sb + "当前仍不可开始：" + EngineStandDebug.DescribeBlocker(stand, p.blocker) + (string.IsNullOrEmpty(p.blockerDetail) ? "" : "（" + p.blockerDetail + "）");
                return false;
            }
            report = sb.ToString() + "材料齐备，可开始。";
            return true;
        }

        public static void StandAdvanceToPreIgnition() => Guard("20 推进到点火前", () =>
        {
            if (!PickStand(out Map map, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            if (stand.Phase == EngineStandPhase.Burning) { Say("试车台已在燃烧中（已点火），当前不是点火前；可用「推进到最后一拍」。"); return; }
            bool ok = EnsurePreparedStand(map, stand, out string report);
            if (ok && Find.TickManager != null) Find.TickManager.Pause();
            Info("停在点火前：" + report + (ok ? " 游戏已暂停（解除暂停后研究员开始计时；届时才会点火扣料）。" : ""));
            Show("停在点火前", report);
        });

        private static CompEngineTestConsole? FindEngineConsole(Map map, CompEngineStand stand)
        {
            CompEngineTestConsole? scene = SceneTestConsole(map);
            if (scene != null && scene.FindPairedStandForDisplay() == stand) return scene;
            CompEngineTestConsole? best = null;
            int bestD = int.MaxValue;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                CompEngineTestConsole? c = b?.TryGetComp<CompEngineTestConsole>();
                if (c == null) continue;
                if (c.FindPairedStandForDisplay() != stand) continue;
                int d = (c.parent.Position - stand.parent.Position).LengthHorizontalSquared;
                if (d < bestD) { bestD = d; best = c; }
            }
            return best;
        }

        public static void StandAdvanceToLastTick() => Guard("20 推进到最后一拍", () =>
        {
            if (!PickStand(out Map map, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            AerospaceProgram program = AerospaceProgram.Require();
            CompEngineTestConsole? console = FindEngineConsole(map, stand);
            if (console?.parent == null) { Say("找不到与试车台配对的试车测控控制台（需同图、范围 30 格内、通电）。"); return; }
            if (stand.Phase == EngineStandPhase.Idle && !EngineStandDebug.SelectProject(stand, EngineTestProjectKind.Chemical, out string sr)) { Say("选择项目失败：" + sr); return; }
            if (stand.Phase == EngineStandPhase.Preparing)
            {
                EngineStandDebug.AddMissingMaterials(stand, out _);
                string activity = StandActivity(stand);
                bool open = program.IsActivityOpen(activity);
                if (!open) { Say("活动未开放（研究未完成：" + activity + "）：请先完成研究，否则点火会被拒。"); return; }
                // 点火（真实纯核入口：扣料 + 分配批次号 + 掷预定结果；强制结果一次性覆盖）
                EngineStandBlocker blocker = stand.Core.Ignite(stand.Inventory, open, program.AllocateEngineTestBatchSerial(), Rand.Value);
                if (blocker != EngineStandBlocker.None) { Say("点火失败：" + EngineStandDebug.DescribeBlocker(stand, blocker)); return; }
                program.testMarker = true;
            }
            if (stand.Phase != EngineStandPhase.Burning) { Say("当前状态不是燃烧中（" + stand.Phase + "），无法推进到最后一拍。"); return; }
            double required = stand.Core.workRequired;
            stand.Core.workDone = Math.Max(0.0, required - 0.05);
            // 指派研究员到控制台：下一拍工作即抵达 workRequired 并结算（强制结果生效）
            Pawn? pawn = map.mapPawns.FreeColonistsSpawned.FirstOrDefault(p => TestScene.IsTestOperatorCandidate(p) && console.IsUsableNow(p, false, out _));
            if (pawn == null) pawn = map.mapPawns.FreeColonistsSpawned.FirstOrDefault(TestScene.IsTestOperatorCandidate);
            string jobNote;
            if (pawn == null) { jobNote = "没有可工作的研究员（需自由殖民者、研究工作启用、可操作、到岗可达）；进度已停在最后一拍，可由玩家研究员继续。"; }
            else
            {
                Job job = JobMaker.MakeJob(EngineStandDefOf.NFexp_EngineTest, console.parent, stand.parent);
                job.count = stand.OrderVersion;
                pawn.jobs?.StartJob(job, JobCondition.InterruptForced);
                jobNote = "已指派研究员 #" + pawn.thingIDNumber + " 前往控制台；到岗后下一拍完成并结算（强制结果=" + stand.ForcedOutcome + "）。";
            }
            Info("已推进到最后一拍：点火后工作量 " + stand.Core.workDone.ToString("0.##") + " / " + required.ToString("0.##") + "；批次=" + stand.BatchSerial + "；" + jobNote);
            FlightTrace.Record(new FlightTraceEntry { source = "engine-test", occurrence = "advance-last-tick", facility = "stand#" + stand.parent.thingIDNumber, activity = StandActivity(stand), after = "burning work=" + stand.Core.workDone.ToString("0.##") + "/" + required.ToString("0.##") + ";forced=" + stand.ForcedOutcome, debug = true, note = jobNote });
        });

        public static void StandCancel() => Guard("20 取消试车", () =>
        {
            if (!PickStand(out _, out CompEngineStand stand, out string reason)) { Say(reason); return; }
            bool ok = EngineStandDebug.CancelTest(stand, out string r);
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            if (d != null && d.accidentWatchActive && d.accidentWatchStandId == stand.parent.thingIDNumber) { d.accidentWatchActive = false; d.accidentCheckResult = "事故对照已取消（试车被取消）。"; }
            Info(ok ? "已取消试车：点火前材料放回地面；点火后只放回未用余料（已耗不退）；强制结果已清。" : "取消结果：" + (string.IsNullOrEmpty(r) ? "已取消" : r));
        });

        // ══════════════════════════ 30 追加 ══════════════════════════

        private static bool PickEditableAssembler(out Map map, out Thing thing, out CompRocketAssembler assembler, out string reason)
        {
            map = CurrentMap()!;
            thing = null!;
            assembler = null!;
            reason = "";
            if (map == null) { reason = "当前没有玩家地图。"; return false; }
            Thing? sel = Find.Selector?.SingleSelectedThing;
            CompRocketAssembler? a = sel?.TryGetComp<CompRocketAssembler>();
            if (a != null && a.parent != null && a.CanEditDesign) { thing = a.parent; assembler = a; return true; }
            CompAssemblyCenter? center = TestScene.SceneCenter(map);
            if (center?.Assembler != null && center.Assembler.CanEditDesign) { thing = center.parent; assembler = center.Assembler; return true; }
            foreach (CompLaunchPad pad in TestScene.ScenePads(map, true))
                if (pad.Assembler != null && pad.Assembler.CanEditDesign) { thing = pad.parent; assembler = pad.Assembler; return true; }
            if (a != null && a.parent != null) { reason = "所选设施当前不能改设计（" + a.StateText + "）；先取消/完工前操作，或改装配中心模板。"; return false; }
            reason = "本图没有可编辑设计的装配中心/工位（施工中/已完工/倒计时都不能改设计）。";
            return false;
        }

        private static void MutateDesign(string label, Func<RocketDesignSpec, string> mutate)
        {
            Guard("30 " + label, () =>
            {
                if (!PickEditableAssembler(out Map map, out Thing thing, out CompRocketAssembler assembler, out string reason)) { Say(reason); return; }
                string result = mutate(assembler.Design);
                string desc = FirstFlightPreset.DescribeDesign(assembler.Design, out string missing);
                bool quoted = assembler.TryQuoteAssemblyMaterials(out List<ThingDefCountClass> quote, out string qReason);
                string quoteText = quoted ? "报价：" + string.Join("、", quote.Select(q => (q.thingDef?.defName ?? "?") + "×" + q.count)) : "报价失败：" + qReason;
                Info(label + " → " + result + "；" + desc + (string.IsNullOrEmpty(missing) ? "" : "（" + missing + "）") + "；" + quoteText);
                Show(label + " · 设计诊断", result + "\n" + BuildDesignReport(map, thing, assembler));
                FlightTrace.Record(new FlightTraceEntry { source = "design", occurrence = "mutate", facility = NFexpDiagnostics.SafeLabel(thing), designVersion = FirstFlightPreset.DesignId, after = desc + "；" + result + "；" + quoteText, note = label });
            });
        }

        public static void SingleEngine()
        {
            MutateDesign("切单发（发动机并联 2→1）", d =>
            {
                int n = 0;
                foreach (DesignPartSpec p in d.parts)
                {
                    if (p == null || p.category != "thruster") continue;
                    p.quantity = 1;
                    p.parallelCount = 1;
                    n++;
                }
                return n == 0 ? "设计中没有推进器（thruster）行，未改动" : "已把 " + n + " 行推进器改为单发（parallelCount=1）";
            });
        }

        public static void NoCore()
        {
            MutateDesign("切无核心（移除控制核心）", d =>
            {
                int removed = d.parts.RemoveAll(p => p != null && p.category == "control");
                return removed == 0 ? "设计中没有控制核心（control）行，未改动" : "已移除控制核心 " + removed + " 行";
            });
        }

        public static void WrongInstall()
        {
            MutateDesign("切错装（控制核心位置换成储罐）", d =>
            {
                int n = 0;
                foreach (DesignPartSpec p in d.parts)
                {
                    if (p == null || p.category != "control") continue;
                    p.defName = FirstFlightPreset.PartTankMedium;
                    n++;
                }
                return n == 0 ? "设计中没有控制核心（control）行，未改动" : "已把 " + n + " 行控制核心的部件定义改为储罐 " + FirstFlightPreset.PartTankMedium + "（类别仍为 control：错装）";
            });
        }

        public static void MissingPart()
        {
            MutateDesign("切缺件（移除推进剂储罐）", d =>
            {
                int removed = d.parts.RemoveAll(p => p != null && p.category == "tank");
                return removed == 0 ? "设计中没有储罐（tank）行，未改动" : "已移除储罐 " + removed + " 行（缺件）";
            });
        }

        public static void LoadPadPreset() => Guard("30 载入双发预设到工位/中心", () =>
        {
            PickBestAssemblyTarget(out Map map, out Thing thing, out CompRocketAssembler assembler, out string reason);
            if (assembler == null) { Say(reason); return; }
            if (!assembler.CanEditDesign) { Say("目标当前状态不能改设计（" + assembler.StateText + "）；施工中/已完工/倒计时都不可改。"); return; }
            FirstFlightPreset.ApplyInto(assembler.Design, FirstFlightPreset.BuildFirstFlight());
            Info("已载入双发首飞预设到 " + NFexpDiagnostics.SafeLabel(thing) + "：" + FirstFlightPreset.DescribeDesign(assembler.Design, out _) + "（5 件：载荷舱1 + 控制核心1 + 储罐1 + 发动机2）");
            FlightTrace.Record(new FlightTraceEntry { source = "design", occurrence = "load-first-flight", facility = NFexpDiagnostics.SafeLabel(thing), designVersion = FirstFlightPreset.DesignId, after = FirstFlightPreset.DescribeDesign(assembler.Design, out _) });
        });

        private static bool TryPickBuildOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)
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
                if (o != null && (o.phase == GroundOrderPhase.Building || o.phase == GroundOrderPhase.Ordered)) { order = o; return true; }
            }
            for (int i = service.Orders.Count - 1; i >= 0; i--)
            {
                GroundOrderRecord o = service.Orders[i];
                if (o == null || o.IsTerminal) continue;
                if (o.phase != GroundOrderPhase.Building && o.phase != GroundOrderPhase.Ordered) continue;
                CompLaunchPad? p = service.PadOf(o);
                if (p == null) continue;
                pad = p; order = o; map = service.MapOf(o) ?? map; return true;
            }
            return false;
        }

        public static void PauseBuild() => Guard("30 完工前暂停施工", () =>
        {
            if (!TryPickBuildOrder(out _, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有处于施工中的订单（订单需为 Building/Ordered）。"); return; }
            if (pad.Assembler == null) { Say("工位缺少 PFL 组装器组件。"); return; }
            bool ok = pad.Assembler.PauseBuild();
            Info(ok ? "已暂停施工（PauseBuild）：订单 #" + order.orderId + " 工位 #" + pad.parent.thingIDNumber + "；已就位材料保留在组装器；恢复用「恢复施工」。" : "暂停失败：当前不可暂停（状态=" + pad.Assembler.StateText + "，已暂停=" + pad.Assembler.IsBuildPaused + "）。");
            FlightTrace.Record(new FlightTraceEntry { source = "construction", occurrence = "pause-build", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, before = order.phase.ToString(), after = "paused=" + pad.Assembler.IsBuildPaused });
        });

        public static void ResumeBuild() => Guard("30 恢复施工", () =>
        {
            if (!PickOrder(out _, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            if (pad.Assembler == null) { Say("工位缺少 PFL 组装器组件。"); return; }
            bool ok = pad.Assembler.ResumeBuild();
            Info(ok ? "已恢复施工（ResumeBuild）：订单 #" + order.orderId + " 工位 #" + pad.parent.thingIDNumber + "。" : "恢复失败：当前不在暂停施工态（状态=" + pad.Assembler.StateText + "，暂停=" + pad.Assembler.IsBuildPaused + "）。");
            FlightTrace.Record(new FlightTraceEntry { source = "construction", occurrence = "resume-build", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, after = "paused=" + pad.Assembler.IsBuildPaused });
        });

        private static void CancelOrderOnPad(int padIndex)
        {
            Guard("30 取消第 " + (padIndex + 1) + " 座工位订单", () =>
            {
                if (!RequireMap(out Map map)) return;
                List<CompLaunchPad> pads = MapCompCache.PadsOnMap(map).Where(p => p != null && !p.IsSimple).OrderBy(p => p.parent.thingIDNumber).ToList();
                if (padIndex < 0 || padIndex >= pads.Count) { Say("本图没有第 " + (padIndex + 1) + " 座运载火箭发射工位（共 " + pads.Count + " 座）。"); return; }
                CompLaunchPad pad = pads[padIndex];
                AerospaceGroundService service = AerospaceGroundService.Require();
                GroundOrderRecord? order = pad.CurrentOrder ?? service.FindActiveOrderByPad(map.uniqueID, pad.parent.thingIDNumber);
                if (order == null) { Say("工位 #" + pad.parent.thingIDNumber + " 没有可取消的活动订单。"); return; }
                bool ok = service.CancelOrder(order.orderId, out string reason);
                Info((ok ? "已取消订单 #" + order.orderId + "：" : "取消订单 #" + order.orderId + " 被拒：") + reason + "（phase=" + order.phase + "）");
                FlightTrace.Record(new FlightTraceEntry { source = "construction", occurrence = "cancel-order", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, craftId = order.craftId, before = "phase=" + order.phase, after = "phase=" + order.phase + ";" + reason, firstFailure = ok ? "" : reason });
            });
        }

        public static void CancelOrderPad1() => CancelOrderOnPad(0);
        public static void CancelOrderPad2() => CancelOrderOnPad(1);

        public static void CheckIndependence() => Guard("30 显示双工位独立", () =>
        {
            if (!RequireMap(out Map map)) return;
            var sb = new StringBuilder();
            sb.AppendLine("【双工位独立检查】（两座轨道工位应各有独立订单/设计副本/施工实物/craftId）");
            List<CompLaunchPad> pads = MapCompCache.PadsOnMap(map).Where(p => p != null && !p.IsSimple).OrderBy(p => p.parent.thingIDNumber).ToList();
            if (pads.Count < 2) { sb.AppendLine("本图轨道工位只有 " + pads.Count + " 座（需要 2 座；先建场/补缺）。"); Show("双工位独立检查", sb.ToString()); return; }
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            int i = 0;
            foreach (CompLaunchPad pad in pads.Take(2))
            {
                i++;
                GroundOrderRecord? order = pad.CurrentOrder ?? service?.FindActiveOrderByPad(map.uniqueID, pad.parent.thingIDNumber);
                CompRocketAssembler? a = pad.Assembler;
                sb.AppendLine("工位 #" + i + "（thingID=" + pad.parent.thingIDNumber + "）：assembler=" + (a?.StateText ?? "缺") + " 进度=" + ((a?.Progress01 ?? 0f) * 100f).ToString("0.#") + "%；订单=" + (order == null ? "无" : "#" + order.orderId + " phase=" + order.phase + " design=" + order.designId + " craftId=" + order.craftId + " center=" + order.centerThingId));
                if (a != null)
                {
                    sb.AppendLine("   设计副本：" + FirstFlightPreset.DescribeDesign(a.Design, out _) + "；实物 siteThingId=" + (a.ConstructionSite?.thingIDNumber.ToString() ?? "无"));
                    sb.AppendLine("   材料：" + string.Join("；", a.MaterialRows().Select(r => r.DefName + " " + r.Delivered + "/" + r.Required)) + "；暂停=" + a.IsBuildPaused);
                }
            }
            List<GroundOrderRecord> active = service?.Orders.Where(o => o != null && !o.IsTerminal).OrderBy(o => o.orderId).ToList() ?? new List<GroundOrderRecord>();
            sb.AppendLine("活动订单数=" + active.Count + "；订单号=" + string.Join(",", active.Select(o => "#" + o.orderId)) + "；craftId=" + string.Join(",", active.Select(o => o.craftId.ToString())) + "；padThingId=" + string.Join(",", active.Select(o => o.padThingId.ToString())));
            bool distinctOrders = active.Select(o => o.orderId).Distinct().Count() == active.Count;
            bool distinctPads = active.Select(o => o.padThingId).Distinct().Count() == active.Count;
            var craftIds = active.Where(o => o.craftId >= 0).Select(o => o.craftId).ToList();
            bool distinctCrafts = craftIds.Distinct().Count() == craftIds.Count;
            sb.AppendLine("判定：订单独立=" + (distinctOrders ? "PASS" : "FAIL") + "；工位独立=" + (distinctPads ? "PASS" : "FAIL") + "；实物 craftId 独立=" + (distinctCrafts ? "PASS" : "FAIL") + "（" + craftIds.Count + " 个 craftId）");
            Show("双工位独立检查", sb.ToString());
            Info("双工位独立检查已生成。");
        });

        public static void RemoveCenterCheckOrders() => Guard("30 拆除装配中心并检查订单仍在", () =>
        {
            if (!RequireMap(out Map map)) return;
            AerospaceGroundService service = AerospaceGroundService.Require();
            List<GroundOrderRecord> before = service.Orders.Where(o => o != null && !o.IsTerminal).OrderBy(o => o.orderId).ToList();
            if (before.Count == 0) { Say("当前没有活动订单：先下单后再验证「拆中心不丢订单」。"); return; }
            CompAssemblyCenter? center = PickCenter(map, out string reason);
            if (center?.parent == null) { Say(string.IsNullOrEmpty(reason) ? "本图没有装配中心。" : reason); return; }
            int centerId = center.parent.thingIDNumber;
            AerospaceProgram.Instance!.testMarker = true;
            string centerLabel = NFexpDiagnostics.SafeLabel(center.parent);
            center.parent.Destroy(DestroyMode.Vanish);
            List<GroundOrderRecord> after = service.Orders.Where(o => o != null && !o.IsTerminal).OrderBy(o => o.orderId).ToList();
            var sb = new StringBuilder();
            sb.AppendLine("已拆除装配中心 " + centerLabel + "（Vanish；不可逆，可用 00 只补缺项重建）。");
            sb.AppendLine("拆除前活动订单：" + string.Join("、", before.Select(o => "#" + o.orderId + "(" + o.phase + ",pad=" + o.padThingId + ",center=" + o.centerThingId + ")")));
            sb.AppendLine("拆除后活动订单：" + string.Join("、", after.Select(o => "#" + o.orderId + "(" + o.phase + ",pad=" + o.padThingId + ",craft=" + o.craftId + ")")));
            bool same = before.Select(o => o.orderId).SequenceEqual(after.Select(o => o.orderId));
            sb.AppendLine("判定：" + (same ? "PASS：拆除中心后订单仍在（订单挂在工位 + 地面服务，不依赖中心）。" : "FAIL：订单集发生变化（请检查）。"));
            Show("重连中心不丢订单检查", sb.ToString());
            Info(same ? "拆除装配中心后订单仍在（PASS）。" : "订单集发生变化（FAIL）。");
            FlightTrace.Record(new FlightTraceEntry { source = "construction", occurrence = "remove-center-check-orders", facility = "center#" + centerId, before = "activeOrders=" + before.Count, after = "activeOrders=" + after.Count + ";same=" + same, firstFailure = same ? "" : "拆中心后订单集变化" });
        });

        public static void OrderReport() => Guard("30 订单与实物 ID 清单", () =>
        {
            if (!RequireMap(out Map map)) return;
            AerospaceGroundService service = AerospaceGroundService.Require();
            var sb = new StringBuilder();
            sb.AppendLine("【订单与实物 ID】共 " + service.Orders.Count + " 条订单；" + service.Launches.Count + " 条发射记录");
            foreach (GroundOrderRecord o in service.Orders.OrderBy(o => o.orderId))
            {
                if (o == null) continue;
                CompLaunchPad? pad = service.PadOf(o);
                CraftRecord? craft = o.craftId >= 0 ? CraftRegistry.Instance?.Get(o.craftId) : null;
                sb.AppendLine("· 订单 #" + o.orderId + " phase=" + o.phase + " padThing=" + o.padThingId + "(" + (pad == null ? "缺失" : "在场") + ") center=" + o.centerThingId + " craft=" + (craft == null ? (o.craftId >= 0 ? "缺失" : "未登记") : "C" + craft.craftId + " " + craft.state) + " launchId=" + o.launchId + " design=" + o.designId);
                if (pad?.Assembler != null) sb.AppendLine("    site=" + (pad.Assembler.ConstructionSite?.thingIDNumber.ToString() ?? "无") + " assembler=" + pad.Assembler.StateText + " progress=" + (pad.Assembler.Progress01 * 100f).ToString("0.#") + "% 暂停=" + pad.Assembler.IsBuildPaused);
                sb.AppendLine("    lastReason=" + o.lastReason);
            }
            Show("订单与实物 ID 清单", sb.ToString());
            Info("订单清单已生成。");
        });

        // ══════════════════════════ 40 追加 ══════════════════════════

        public static void PayloadState() => Guard("40 载荷实物归属/质量差", () =>
        {
            if (!PickPad(out Map map, out CompLaunchPad pad)) { Say("本图没有 NF 发射工位。"); return; }
            Show("载荷实物归属与质量差", BuildPayloadText(map, pad));
            Info("载荷状态已生成（只读）。");
        });

        private static string BuildPayloadText(Map map, CompLaunchPad pad)
        {
            var sb = new StringBuilder();
            CompPayloadManifest? manifest = pad.Manifest;
            sb.AppendLine("工位 " + NFexpDiagnostics.SafeLabel(pad.parent) + " 载荷清单：");
            if (manifest == null) { sb.AppendLine("缺少 CompPayloadManifest 组件。"); return sb.ToString(); }
            sb.AppendLine("状态=" + manifest.Status + "；件数=" + manifest.Count + "；清单质量=" + manifest.TotalMassKg.ToString("0.###") + " kg；最大件数=" + manifest.Props.maxItems + "；允许=" + string.Join(",", manifest.Props.allowedDefNames != null && manifest.Props.allowedDefNames.Count > 0 ? manifest.Props.allowedDefNames : PayloadCatalog.AllDefNames));
            foreach (Thing t in manifest.Items)
                sb.AppendLine("  · " + (t?.def?.defName ?? "?") + " #" + (t?.thingIDNumber ?? -1) + " 堆叠=" + (t?.stackCount ?? 0) + " Mass=" + (t?.def?.BaseMass.ToString("0.###") ?? "?") + " holdingOwner=" + (t?.holdingOwner != null ? "清单（唯一归属）" : "无") + " spawned=" + (t?.Spawned ?? false));
            if (manifest.Count == 0) sb.AppendLine("  （空舱：用 40 装载科学件/通导件/遥感件，或把实物放到工位附近后 TryLoadFromNearby）");
            // 附近地图上同类实物
            float radius = 45f;
            foreach (string defName in PayloadCatalog.AllDefNames)
            {
                int nearby = 0;
                foreach (Thing t in map.listerThings.AllThings)
                {
                    if (t == null || t.Destroyed || t.def?.defName != defName) continue;
                    if (t.Position.DistanceTo(pad.parent.Position) <= radius) nearby++;
                }
                sb.AppendLine("附近 " + radius.ToString("0") + " 格内 " + PayloadCatalog.DisplayName(defName) + "（" + defName + "）实物：" + nearby + " 件");
            }
            RocketDesignSpec? design = pad.Assembler?.Design;
            FuelStatePreview preview = FuelingBridge.Preview(map, pad.CurrentOrder, design, manifest.TotalMassKg, pad.parent.Position);
            sb.AppendLine("质量差（飞行初值 vs 设计）：载荷清单质量=" + manifest.TotalMassKg.ToString("0.###") + " kg；预览总质量=" + (preview.mass?.totalMassKg ?? 0).ToString("0.#") + " kg（干重 " + preview.dryMassKg.ToString("0.#") + " + 载荷 " + preview.payloadMassKg.ToString("0.#") + " + 燃料 " + preview.fuelKg.ToString("0.#") + "）；科学件应为 100 kg（Mass=100）；清单会随舱计入总质量与 TWR。");
            return sb.ToString();
        }

        private static void LoadPayload(string defName, string label)
        {
            Guard("40 装载" + label, () =>
            {
                if (!PickPad(out Map map, out CompLaunchPad pad)) { Say("本图没有 NF 发射工位。"); return; }
                CompPayloadManifest? manifest = pad.Manifest;
                if (manifest == null) { Say("工位缺少 CompPayloadManifest 组件。"); return; }
                bool ok = manifest.TryLoadFromNearby(map, pad.parent.Position, 45f, defName, out string reason);
                if (!ok)
                {
                    // 复制/演示用：附近没有该载荷实物时，按真实物品生成一件再走 TryLoadFromNearby（记录为调试创建物，清理时移除）
                    ThingDef? payloadDef = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                    if (payloadDef == null) { Say("缺少载荷 Def：" + defName); return; }
                    IntVec3 near = pad.parent.InteractionCell.IsValid ? pad.parent.InteractionCell : pad.parent.Position;
                    if (TestScene.TryFindFreeCellPublic(map, near, 12, out IntVec3 cell))
                    {
                        Thing item = ThingMaker.MakeThing(payloadDef);
                        if (payloadDef.CanHaveFaction) item.SetFaction(Faction.OfPlayer);
                        if (GenPlace.TryPlaceThing(item, cell, map, ThingPlaceMode.Near))
                        {
                            item.SetForbidden(false);
                            NFexpDebugDirector.Require().sceneRecords.Add(new NFexpTestSceneRecord { kind = "payload", defName = defName, thingId = item.thingIDNumber, mapId = map.uniqueID, x = item.Position.x, z = item.Position.z, note = "调试补发载荷实物（" + label + "）" });
                            FlightTrace.Record(new FlightTraceEntry { source = "payload", occurrence = "debug-spawn-payload", facility = "pad#" + pad.parent.thingIDNumber, payload = defName, note = "附近没有实物：调试补发一件后走真实装入" });
                            ok = manifest.TryLoadFromNearby(map, pad.parent.Position, 45f, defName, out reason);
                        }
                    }
                    else reason = (string.IsNullOrEmpty(reason) ? "附近没有实物" : reason) + "；且找不到可用空地补发实物";
                }
                if (!ok) { Say("装载" + label + "失败：" + reason); return; }
                Info("已装载" + label + "（真实实物转入清单；唯一归属）：状态=" + manifest.Status + " / " + manifest.Count + " 件 / " + manifest.TotalMassKg.ToString("0.###") + " kg。");
                Show("装载结果", BuildPayloadText(map, pad));
                FlightTrace.Record(new FlightTraceEntry { source = "payload", occurrence = "load", facility = "pad#" + pad.parent.thingIDNumber, payload = defName, manifest = manifest.Status + ";" + manifest.Count + "件;" + manifest.TotalMassKg.ToString("0.###") + "kg", after = "loaded" });
            });
        }

        public static void LoadScience() => LoadPayload(AerospaceConstants.SciencePayloadDefName, "真科学件");
        public static void LoadComms() => LoadPayload(AerospaceConstants.CommsNavPayloadDefName, "通导件");
        public static void LoadRemote() => LoadPayload(AerospaceConstants.RemoteSensingPayloadDefName, "遥感件");

        public static void UnloadPayload() => Guard("40 卸下载荷（空舱）", () =>
        {
            if (!PickPad(out Map map, out CompLaunchPad pad)) { Say("本图没有 NF 发射工位。"); return; }
            CompPayloadManifest? manifest = pad.Manifest;
            if (manifest == null) { Say("工位缺少 CompPayloadManifest 组件。"); return; }
            if (manifest.Count == 0) { Info("空舱：本就无载荷（状态=" + manifest.Status + "）。"); return; }
            IntVec3 cell = pad.parent.InteractionCell.IsValid ? pad.parent.InteractionCell : pad.parent.Position;
            bool ok = manifest.TryUnloadToCell(cell, map, out string reason);
            Info(ok ? "已卸下载荷回地图（唯一归属转移）：状态=" + manifest.Status + " / " + manifest.Count + " 件。" : "卸下失败：" + reason);
            FlightTrace.Record(new FlightTraceEntry { source = "payload", occurrence = "unload", facility = "pad#" + pad.parent.thingIDNumber, manifest = manifest.Status + ";" + manifest.Count + "件", before = "loaded", after = ok ? "empty" : "unchanged", firstFailure = ok ? "" : reason });
        });

        public static void TogglePump() => Guard("40 停泵/恢复自动加注", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            if (order.FuelRequested) order.StopFuel();
            else order.autoFuel = true;
            Info("订单 #" + order.orderId + " 自动加注：" + (order.autoFuel ? "已恢复（按速率从范围内储罐取料）" : "已停泵（停止自动加注；不动已有燃料）") + "；箭内燃料=" + FuelingBridge.FuelKgOf(order).ToString("0.#") + " kg。");
            FlightTrace.Record(new FlightTraceEntry { source = "fueling", occurrence = "toggle-pump", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, after = "autoFuel=" + order.autoFuel });
        });

        public static void DrainNow() => Guard("40 回输 20,000 kg 到储罐", () =>
        {
            if (!PickOrder(out Map map, out CompLaunchPad pad, out GroundOrderRecord order)) { Say("没有活动订单。"); return; }
            if (order.craftId < 0) { Say("订单尚未完工（无成品船籍/逐罐燃料账本），无法回输。"); return; }
            AerospaceGroundService service = AerospaceGroundService.Require();
            float storeBefore = FuelingBridge.TotalStoreKg(FuelingBridge.StoresForPad(map, pad.parent.Position));
            float rocketBefore = FuelingBridge.FuelKgOf(order);
            float moved = service.DrainNow(order.orderId, 20000f);
            float storeAfter = FuelingBridge.TotalStoreKg(FuelingBridge.StoresForPad(map, pad.parent.Position));
            float rocketAfter = FuelingBridge.FuelKgOf(order);
            bool conserved = Math.Abs((storeAfter + rocketAfter) - (storeBefore + rocketBefore)) <= 0.05f;
            string msg = "回输 " + moved.ToString("0.##") + " kg：箭内 " + rocketBefore.ToString("0.##") + " → " + rocketAfter.ToString("0.##") + " kg；储罐合计 " + storeBefore.ToString("0.##") + " → " + storeAfter.ToString("0.##") + " kg；守恒=" + (conserved ? "PASS" : "FAIL（Δ=" + ((storeAfter + rocketAfter) - (storeBefore + rocketBefore)).ToString("0.###") + "）");
            Info(msg);
            FlightTrace.Record(new FlightTraceEntry { source = "fueling", occurrence = "drain", facility = "pad#" + pad.parent.thingIDNumber, orderId = order.orderId, craftId = order.craftId, before = "store=" + storeBefore.ToString("0.##") + ";rocket=" + rocketBefore.ToString("0.##"), after = "store=" + storeAfter.ToString("0.##") + ";rocket=" + rocketAfter.ToString("0.##"), firstFailure = conserved ? "" : "回输不守恒", note = msg });
        });

        private static CompPropellantStore? PickStore(Map map, out CompLaunchPad? pad)
        {
            pad = PickPad(out _, out CompLaunchPad p) ? p : null;
            Thing? sel = Find.Selector?.SingleSelectedThing;
            CompPropellantStore? store = sel?.TryGetComp<CompPropellantStore>();
            if (store != null) return store;
            CompPropellantStore? scene = TestScene.SceneStore(map);
            if (scene != null) return scene;
            return MapCompCache.StoresOnMap(map).FirstOrDefault();
        }

        public static void MoveStoreOutOfRange() => Guard("40 把储罐移出范围", () =>
        {
            if (!RequireMap(out Map map)) return;
            CompPropellantStore? store = PickStore(map, out CompLaunchPad? pad);
            if (store?.parent == null) { Say("本图没有推进剂储罐。"); return; }
            if (pad == null) { Say("本图没有发射工位可验证覆盖范围。"); return; }
            CompPropellantStore s = store;
            CompLaunchPad targetPad = pad;
            // 找一块距所有工位都超过 serviceRadius+5 的空地
            float need = s.Props.serviceRadius + 5f;
            IntVec3 found = IntVec3.Invalid;
            for (int z = 2; z < map.Size.z - 2 && !found.IsValid; z += 1)
            {
                for (int x = 2; x < map.Size.x - 2; x += 1)
                {
                    var c = new IntVec3(x, 0, z);
                    if (!TestScene.IsCellFreePublic(map, c)) continue;
                    bool farEnough = true;
                    foreach (CompLaunchPad p in MapCompCache.PadsOnMap(map))
                        if (p != null && (p.parent.Position - c).LengthHorizontal <= need) { farEnough = false; break; }
                    if (!farEnough) continue;
                    found = c;
                    break;
                }
            }
            if (!found.IsValid) { Say("找不到远离所有工位（>" + need.ToString("0") + " 格）的空地，无法演示移出范围。"); return; }
            TrackStoreRecord(map, s, out _);
            IntVec3 before = s.parent.Position;
            float kg = s.StoredKg;
            s.parent.DeSpawn(DestroyMode.Vanish);
            Thing spawned = GenSpawn.Spawn(s.parent, found, map, Rot4.North);
            UpdateStoreRecord(map, s, spawned);
            Info("储罐 #" + s.parent.thingIDNumber + " 已移到 " + found + "（原 " + before + "）；距工位 " + s.DistanceTo(targetPad.parent.Position).ToString("0.##") + " 格 > " + s.Props.serviceRadius.ToString("0") + "：InRange=" + s.InRange(targetPad.parent.Position) + "；覆盖工位 " + FuelingBridge.StoresForPad(map, targetPad.parent.Position).Count + " 座；储罐仍存 " + s.StoredKg.ToString("0.#") + " kg（原 " + kg.ToString("0.#") + " kg，未丢失）。");
            FlightTrace.Record(new FlightTraceEntry { source = "fueling", occurrence = "move-store-out", facility = "store#" + s.parent.thingIDNumber, before = "pos=" + before + ";inRange=true", after = "pos=" + found + ";inRange=" + s.InRange(targetPad.parent.Position) + ";kg=" + s.StoredKg.ToString("0.#"), note = "移出覆盖范围（改距离）" });
        });

        private static void TrackStoreRecord(Map map, CompPropellantStore store, out NFexpTestSceneRecord? rec)
        {
            rec = null;
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            if (d == null || store?.parent == null) return;
            rec = d.sceneRecords.FirstOrDefault(r => r != null && r.thingId == store.parent.thingIDNumber);
            if (rec == null)
            {
                rec = new NFexpTestSceneRecord { kind = "facility", defName = store.parent.def.defName, thingId = store.parent.thingIDNumber, mapId = map.uniqueID, x = store.parent.Position.x, z = store.parent.Position.z, note = "store" };
                d.sceneRecords.Add(rec);
            }
        }

        private static void UpdateStoreRecord(Map map, CompPropellantStore store, Thing? thing)
        {
            NFexpTestSceneRecord? rec = NFexpDebugDirector.Instance?.sceneRecords.FirstOrDefault(r => r != null && r.thingId == store.parent.thingIDNumber);
            if (rec == null) return;
            rec.x = thing?.Position.x ?? store.parent.Position.x;
            rec.z = thing?.Position.z ?? store.parent.Position.z;
            rec.mapId = map.uniqueID;
        }

        public static void MoveStoreBack() => Guard("40 把储罐移回范围", () =>
        {
            if (!RequireMap(out Map map)) return;
            CompPropellantStore? store = PickStore(map, out CompLaunchPad? pad);
            if (store?.parent == null) { Say("本图没有推进剂储罐。"); return; }
            if (pad == null) { Say("本图没有发射工位。"); return; }
            CompPropellantStore s = store;
            CompLaunchPad targetPad = pad;
            // 优先回到测试场布局中储罐位（锚点+布局）
            IntVec3 target = IntVec3.Invalid;
            NFexpDebugDirector? d = NFexpDebugDirector.Instance;
            if (d != null && d.sceneAnchorX >= 0 && TestScene.TryGetFacilitySizes(out Dictionary<string, (int w, int h)> sizes, out _))
            {
                TestSceneLayout layout = TestScenePlanner.Plan(d.sceneAnchorX, d.sceneAnchorZ, k => sizes[k]);
                TestSceneLayoutItem? item = layout.Find("store");
                if (item != null)
                {
                    var c = new IntVec3(item.CenterX, 0, item.CenterZ);
                    if (TestScene.IsCellFreePublic(map, c)) target = c;
                }
            }
            if (!target.IsValid)
            {
                for (int r = 1; r <= 40 && !target.IsValid; r++)
                {
                    for (int dz = -r; dz <= r && !target.IsValid; dz++)
                    {
                        for (int dx = -r; dx <= r && !target.IsValid; dx++)
                        {
                            if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
                            var c = new IntVec3(targetPad.parent.Position.x + dx, 0, targetPad.parent.Position.z + dz);
                            if (!TestScene.IsCellFreePublic(map, c)) continue;
                            if (s.DistanceTo(c) <= s.Props.serviceRadius) target = c;
                        }
                    }
                }
            }
            if (!target.IsValid) { Say("找不到覆盖范围内的空地放置储罐（请手动放置）。"); return; }
            float kg = s.StoredKg;
            s.parent.DeSpawn(DestroyMode.Vanish);
            Thing spawned = GenSpawn.Spawn(s.parent, target, map, Rot4.North);
            UpdateStoreRecord(map, s, spawned);
            Info("储罐 #" + s.parent.thingIDNumber + " 已移回 " + target + "；距工位 " + s.DistanceTo(targetPad.parent.Position).ToString("0.##") + " 格 ≤ " + s.Props.serviceRadius.ToString("0") + "：InRange=" + s.InRange(targetPad.parent.Position) + "；储罐仍存 " + s.StoredKg.ToString("0.#") + " kg（原 " + kg.ToString("0.#") + " kg）。");
            FlightTrace.Record(new FlightTraceEntry { source = "fueling", occurrence = "move-store-back", facility = "store#" + s.parent.thingIDNumber, after = "pos=" + target + ";inRange=" + s.InRange(targetPad.parent.Position) + ";kg=" + s.StoredKg.ToString("0.#") });
        });

        public static void ContendLastFuel() => Guard("40 两台争用末批燃料", () =>
        {
            if (!RequireMap(out Map map)) return;
            AerospaceGroundService service = AerospaceGroundService.Require();
            List<CompLaunchPad> pads = MapCompCache.PadsOnMap(map).Where(p => p != null && !p.IsSimple).OrderBy(p => p.parent.thingIDNumber).ToList();
            if (pads.Count < 2) { Say("需要两座运载火箭发射工位（当前 " + pads.Count + " 座）。"); return; }
            GroundOrderRecord? o1 = pads[0].CurrentOrder ?? service.FindActiveOrderByPad(map.uniqueID, pads[0].parent.thingIDNumber);
            GroundOrderRecord? o2 = pads[1].CurrentOrder ?? service.FindActiveOrderByPad(map.uniqueID, pads[1].parent.thingIDNumber);
            if (o1 == null || o2 == null) { Say("两座工位都需要活动订单（最好已完工：craftId≥0）；当前 o1=" + (o1?.orderId.ToString() ?? "无") + "，o2=" + (o2?.orderId.ToString() ?? "无") + "。先用 30 下单并让施工完成。"); return; }
            if (o1.craftId < 0 || o2.craftId < 0) { Say("两台工位订单都需已完工并登记逐罐燃料账本（craftId≥0）；当前 craftId=" + o1.craftId + "/" + o2.craftId + "。"); return; }
            List<CompPropellantStore> stores = MapCompCache.StoresOnMap(map);
            if (stores.Count == 0) { Say("本图没有推进剂储罐。"); return; }
            CompPropellantStore store = stores[0];
            float storeBefore = store.StoredKg;
            float f1Before = FuelingBridge.FuelKgOf(o1);
            float f2Before = FuelingBridge.FuelKgOf(o2);
            // 末批：只给 40,000 kg（两台都远未满）；按调用顺序逐台取，不足则后取者等待
            store.DebugSetStoredKg(40000f);
            var sb = new StringBuilder();
            sb.AppendLine("【两台争用末批燃料】储罐 #" + store.parent.thingIDNumber + " 置为 40,000 kg（末批）；工位 #1 订单 #" + o1.orderId + " / 工位 #2 订单 #" + o2.orderId + "（均含真实逐罐账本）。");
            sb.AppendLine("起始：储罐=" + store.StoredKg.ToString("0.##") + " kg；箭1=" + f1Before.ToString("0.##") + " kg；箭2=" + f2Before.ToString("0.##") + " kg；总=" + (store.StoredKg + f1Before + f2Before).ToString("0.##") + " kg（注：置末批前储罐 " + storeBefore.ToString("0.##") + " kg）");
            float totalStart = store.StoredKg + f1Before + f2Before;
            void Step(string label, int orderId, float maxKg)
            {
                float s0 = store.StoredKg;
                float added = service.PumpNow(orderId, maxKg);
                float s1 = store.StoredKg;
                float r1 = FuelingBridge.FuelKgOf(o1);
                float r2 = FuelingBridge.FuelKgOf(o2);
                bool ok = Math.Abs((s1 + r1 + r2) - (s0 + FuelingBridge.FuelKgOf(orderId == o1.orderId ? o2 : o1) + (orderId == o1.orderId ? r1 - added : r2 - added))) < 0.05f || Math.Abs((s1 + r1 + r2) - totalStart) <= 0.05f;
                sb.AppendLine("  " + label + "：申请 ≤" + maxKg.ToString("0") + " kg → 实际 " + added.ToString("0.##") + " kg；储罐 " + s0.ToString("0.##") + " → " + s1.ToString("0.##") + " kg；箭1=" + r1.ToString("0.##") + " kg；箭2=" + r2.ToString("0.##") + " kg；三方合计=" + (s1 + r1 + r2).ToString("0.##") + " kg");
                FlightTrace.Record(new FlightTraceEntry { source = "fueling", occurrence = "contend-pump", facility = "store#" + store.parent.thingIDNumber, orderId = orderId, craftId = orderId == o1.orderId ? o1.craftId : o2.craftId, before = "store=" + s0.ToString("0.##") + ";arrow1=" + (orderId == o1.orderId ? r1 - added : r1).ToString("0.##") + ";arrow2=" + (orderId == o2.orderId ? r2 - added : r2).ToString("0.##"), after = "store=" + s1.ToString("0.##") + ";arrow1=" + r1.ToString("0.##") + ";arrow2=" + r2.ToString("0.##"), note = label + "；守恒=" + (Math.Abs(s1 + r1 + r2 - totalStart) <= 0.05f ? "PASS" : "FAIL") });
            }
            // 末批只够一台半：先工位1取 30,000，再工位2取 30,000（只得 10,000），再工位1取 10,000（应为 0）
            Step("步骤1 工位#1 取 30,000", o1.orderId, 30000f);
            Step("步骤2 工位#2 取 30,000", o2.orderId, 30000f);
            Step("步骤3 工位#1 再取 10,000", o1.orderId, 10000f);
            float f1After = FuelingBridge.FuelKgOf(o1);
            float f2After = FuelingBridge.FuelKgOf(o2);
            bool conserved = Math.Abs((store.StoredKg + f1After + f2After) - totalStart) <= 0.05f;
            bool noDouble = f1After + f2After <= totalStart + 0.05f;
            bool secondStarved = store.StoredKg <= 0.05f;
            sb.AppendLine("结束：储罐=" + store.StoredKg.ToString("0.##") + " kg；箭1=" + f1After.ToString("0.##") + " kg；箭2=" + f2After.ToString("0.##") + " kg；总=" + (store.StoredKg + f1After + f2After).ToString("0.##") + " kg");
            sb.AppendLine("判定：守恒=" + (conserved ? "PASS" : "FAIL") + "；无双花（箭内增量≤末批）=" + (noDouble ? "PASS" : "FAIL") + "；缺料等待（末批耗尽、后取为 0/受余量约束）=" + (secondStarved ? "PASS" : "FAIL") + "；未暗中补满（储罐不回升）=" + (store.StoredKg <= 0.05f ? "PASS" : "FAIL"));
            Show("两台争用末批燃料（守恒/无双花）", sb.ToString());
            Info("两台争用末批燃料演示完成。");
        });
    }
}
