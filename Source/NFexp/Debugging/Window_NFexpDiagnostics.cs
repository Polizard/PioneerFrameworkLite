using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Payload;
using NFexp.Research;
using NFexp.Testing;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using UnityEngine;
using Verse;

namespace NFexp.Debugging
{
    /// <summary>报告导出（UTF-8 到本地日志目录；不包含用户路径/殖民者姓名/整份存档）。</summary>
    public static class DebugReportExporter
    {
        public const string FolderName = "NFexpDiagnostics";

        public static string SanitizeFileName(string prefix)
        {
            string p = string.IsNullOrWhiteSpace(prefix) ? "NFexpReport" : prefix.Trim();
            var sb = new StringBuilder();
            foreach (char c in p)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.') sb.Append(c);
                else sb.Append('_');
            }
            string s = sb.ToString();
            if (s.Length == 0) s = "NFexpReport";
            return s.Length > 64 ? s.Substring(0, 64) : s;
        }

        /// <summary>导出文本到本地日志目录（SaveData/NFexpDiagnostics）。失败抛异常由调用方报出，不静默吞掉。</summary>
        public static string Export(string prefix, string content, out string fileName)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            string dir = Path.Combine(GenFilePaths.SaveDataFolderPath, FolderName);
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            fileName = SanitizeFileName(prefix) + "_" + stamp + ".txt";
            string path = Path.Combine(dir, fileName);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }

        public static bool CopyToClipboard(string text)
        {
            try { GUIUtility.systemCopyBuffer = text ?? ""; return true; }
            catch (Exception e) { Log.Warning("[NFexp·报告] 复制到剪贴板失败：" + e.Message); return false; }
        }
    }

    /// <summary>
    /// 统一诊断文本（选中对象/订单/任务反查）：普通阻塞原因玩家可见；内部 ID/注入/重算/清理仅 DevMode 显示。
    /// 文本中不放用户路径、殖民者姓名；殖民者一律以 #thingID 表示。
    /// </summary>
    public static class NFexpDiagnostics
    {
        public static bool IsNfInspectable(Thing? t)
        {
            if (t?.def == null) return false;
            string d = t.def.defName;
            if (string.IsNullOrEmpty(d)) return false;
            return d.StartsWith("DMSNF_", StringComparison.Ordinal) || d == FirstFlightPreset.FinishedRocketDef;
        }

        public static string SafeLabel(Thing? t)
        {
            if (t == null) return "（无）";
            if (t is Pawn p) return "殖民者 #" + p.thingIDNumber;
            string def = t.def?.defName ?? "?";
            string label = t.def?.label ?? def;
            return label + "（" + def + "） #" + t.thingIDNumber;
        }

        private static string IdLine(Thing t, bool dev)
        {
            if (!dev) return SafeLabel(t);
            return SafeLabel(t) + " @ map=" + (t.Map?.uniqueID ?? -1) + " pos=" + t.Position + " spawned=" + t.Spawned + " destroyed=" + t.Destroyed;
        }

        /// <summary>按选中对象/或指定设施生成统一诊断。devMode=false 时仅含玩家可理解的阻塞与解决办法。</summary>
        public static string BuildReport(Thing? target, bool devMode)
        {
            var sb = new StringBuilder();
            Map? map = target?.Map ?? Find.CurrentMap ?? Find.AnyPlayerHomeMap;
            sb.AppendLine("【NFexp 诊断】" + (devMode ? "DEV（含内部 ID/注入/追踪）" : "玩家摘要（仅阻塞原因与解决办法）"));
            sb.AppendLine("对象：" + (target == null ? "（未选中对象）" : IdLine(target, devMode)));
            if (target == null)
            {
                sb.AppendLine("请选中 NF 设施/在建箭/成品（或从调试菜单 DEV 检查子菜单选择设施）。");
                return sb.ToString();
            }
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            // 反查：所选对象 → 工位/中心/assembler/订单
            CompRocketAssembler? assembler = target.TryGetComp<CompRocketAssembler>();
            if (assembler == null && target.def.defName == FirstFlightPreset.FinishedRocketDef)
                assembler = CompRocketAssembler.ForConstructionSite(target);
            CompLaunchPad? pad = target.TryGetComp<CompLaunchPad>() ?? assembler?.parent?.TryGetComp<CompLaunchPad>();
            CompAssemblyCenter? center = target.TryGetComp<CompAssemblyCenter>();
            CompLaunchConsole? console = target.TryGetComp<CompLaunchConsole>();
            if (pad == null && console?.LinkedPad != null) pad = console.LinkedPad;
            CompLaunchConsole? linkedConsole = pad != null ? LaunchCoordinator.FindConsoleForPad(pad) : null;
            GroundOrderRecord? order = null;
            if (service != null)
            {
                if (pad != null) order = service.FindActiveOrderByPad(pad.parent.Map.uniqueID, pad.parent.thingIDNumber);
                if (order == null && center != null)
                    order = service.Orders.Where(o => o != null && !o.IsTerminal && o.centerThingId == center.parent.thingIDNumber).OrderByDescending(o => o.orderId).FirstOrDefault();
                if (order == null && console != null && console.LinkedPad != null)
                    order = service.FindActiveOrderByPad(console.LinkedPad.parent.Map.uniqueID, console.LinkedPad.parent.thingIDNumber);
            }
            // 玩家可见阻塞原因
            sb.AppendLine();
            sb.AppendLine("─ 阻塞原因与解决办法 " + (devMode ? "─" : "") + "─");
            bool anyBlocker = false;
            if (pad != null && order != null)
            {
                LaunchCheckResult check = LaunchCoordinator.Validate(service!, order, forCountdown: order.phase == GroundOrderPhase.Built, requireOperatorOnStation: false);
                if (check.ok) sb.AppendLine("· 发射检查：全部通过（可准备并发射）。");
                else
                {
                    anyBlocker = true;
                    foreach (LaunchCheckIssue issue in check.issues) sb.AppendLine("· [" + issue.code + "] " + issue.message);
                }
            }
            if (pad?.Assembler != null)
            {
                CompRocketAssembler a = pad.Assembler;
                if (a.State == AssemblerState.Building)
                {
                    var rows = a.MaterialRows().ToList();
                    if (rows.Count > 0)
                    {
                        int missing = rows.Sum(r => r.Missing);
                        if (missing > 0)
                        {
                            anyBlocker = true;
                            sb.AppendLine("· 施工材料未齐：缺 " + string.Join("、", rows.Where(r => r.Missing > 0).Select(r => r.DefName + "×" + r.Missing)) + "（搬运工送料到工位；或检查原料是否可达）。");
                        }
                    }
                    if (a.IsBuildPaused) { anyBlocker = true; sb.AppendLine("· 施工已暂停（PauseBuild）：在菜单 30 恢复施工，或工位 Gizmo 恢复。"); }
                    if (!string.IsNullOrEmpty(a.MaterialOrderError)) { anyBlocker = true; sb.AppendLine("· 施工订单异常：" + a.MaterialOrderError); }
                }
                if (a.State == AssemblerState.Complete && a.ConstructionSite != null && order != null && order.phase == GroundOrderPhase.Built)
                    sb.AppendLine("· 工位已完工，实物在台；装载/加注后由发射控制台准备并发射。");
            }
            StandDiagnostics(target, sb, devMode, ref anyBlocker);
            if (target.TryGetComp<CompPropellantStore>() is { } store)
            {
                sb.AppendLine("· 推进剂储罐：" + store.StoredKg.ToString("0.#") + " / " + store.CapacityKg.ToString("0.#") + " kg（" + store.Units.ToString("0.##") + " 单位）；覆盖半径 " + store.Props.serviceRadius.ToString("0.#") + " 格。");
                if (store.StoredKg <= 0.001f) sb.AppendLine("  空罐：在菜单 40 置供料或把化合燃料放在覆盖范围内自动收货。");
            }
            if (target.TryGetComp<CompPayloadManifest>() is { } manifest)
            {
                sb.AppendLine("· 载荷清单：" + manifest.Status + " / " + manifest.Count + " 件 / " + manifest.TotalMassKg.ToString("0.#") + " kg" + (manifest.Count == 0 ? "（空舱：在菜单 40 装载科学实验载荷）" : ""));
            }
            if (!anyBlocker) sb.AppendLine("· 当前未发现阻塞项。");

            // 订单/实物/任务链（内部 ID）
            if (devMode)
            {
                sb.AppendLine();
                sb.AppendLine("─ DEV：关联与身份 ─");
                if (order != null)
                {
                    sb.AppendLine("订单 #" + order.orderId + " phase=" + order.phase + " pad=" + order.padThingId + " center=" + order.centerThingId
                        + " craftId=" + order.craftId + " launchId=" + order.launchId + " design=" + order.designId + " autoFuel=" + order.autoFuel
                        + " countdown=" + order.countdownTicksLeft + "/" + order.countdownTicksTotal + " opPawn=" + order.operatorPawnId + " console=" + order.consoleThingId
                        + " lastReason=" + order.lastReason);
                    CraftRecord? craft = order.craftId >= 0 ? CraftRegistry.Instance?.Get(order.craftId) : null;
                    sb.AppendLine("craft：" + (craft == null ? "（无）" : "C#" + craft.craftId + " state=" + craft.state + " entity=" + craft.entityId + " group=" + craft.groupId));
                    LaunchRecord? launch = service?.FindLaunchByMission(-1);
                    launch = null;
                    foreach (LaunchRecord l in service?.Launches ?? Array.Empty<LaunchRecord>())
                        if (l != null && l.orderId == order.orderId) launch = l;
                    if (launch != null)
                    {
                        sb.AppendLine("发射记录：" + FlightObserver.Describe(launch));
                        sb.AppendLine("  起飞载荷=" + string.Join(",", launch.payloadDefNames) + " 燃料=" + launch.fuelKgAtLiftoff.ToString("0.#") + "kg 转移成功=" + launch.payloadTransferOk + " targetBody=" + launch.targetBodyId + " targetAlt=" + launch.targetAltitudeMeters.ToString("0"));
                        LaunchMission? mission = LaunchMissionService.Instance?.GetMission(launch.missionId);
                        sb.AppendLine("任务：" + (mission == null ? "（找不到 M" + launch.missionId + "）" : "M" + mission.missionId + " status=" + mission.status + " mainGroup=" + mission.mainGroupId + " mainEntity=" + mission.mainEntityId + " msg=" + mission.statusMessage));
                        if (mission?.lastMainContext != null)
                        {
                            FlightProgramContext c = mission.lastMainContext;
                            sb.AppendLine("  上下文：alt=" + c.altitudeMeters.ToString("0") + "m speed=" + c.speedMetersPerSecond.ToString("0.##") + "m/s fuel=" + c.fuelKg.ToString("0.#") + "kg hasOrbit=" + c.hasOrbit + " stage=" + c.currentStageId);
                        }
                    }
                }
                else sb.AppendLine("未关联到活动订单。");
                if (service != null)
                {
                    sb.AppendLine("注入状态：forcedLaunchRejectReason=\"" + service.forcedLaunchRejectReason + "\" forcedFlightFailure=" + service.forcedFlightFailure + " reason=\"" + service.forcedFlightFailureReason + "\"");
                }
                NFexpDebugDirector? d = NFexpDebugDirector.Instance;
                if (d != null)
                {
                    sb.AppendLine("调试导演：pending=" + d.pendingKind + " order=" + d.pendingOrderId + " launch=" + d.pendingLaunchId + " obstacles=" + d.obstacleThingIds.Count + " sceneRecords=" + d.sceneRecords.Count);
                    if (!string.IsNullOrEmpty(d.lastStopReport)) sb.AppendLine("最近断点：" + d.lastStopReport);
                }
                // 追踪链反查
                var ids = new HashSet<int>();
                ids.Add(target.thingIDNumber);
                if (order != null)
                {
                    ids.Add(order.orderId); ids.Add(order.padThingId); ids.Add(order.centerThingId); ids.Add(order.craftId); ids.Add(order.launchId);
                }
                if (pad != null) ids.Add(pad.parent.thingIDNumber);
                if (center != null) ids.Add(center.parent.thingIDNumber);
                if (console != null) ids.Add(console.parent.thingIDNumber);
                List<FlightTraceEntry> trace = FlightTrace.Snapshot();
                var hits = trace.Where(e => e != null && (
                    ids.Contains(e.orderId) || ids.Contains(e.craftId) || ids.Contains(e.launchId) || ids.Contains(e.missionId) || ids.Contains(e.groupId) || ids.Contains(e.entityId)
                    || (e.facility.Contains("#") && ids.Any(id => id >= 0 && e.facility.EndsWith("#" + id, StringComparison.Ordinal)))
                )).ToList();
                sb.AppendLine();
                sb.AppendLine("─ DEV：追踪链命中 " + hits.Count + " 条（最近 30）─");
                if (hits.Count == 0) sb.AppendLine("（尚无匹配的追踪记录）");
                else foreach (FlightTraceEntry e in hits.Skip(Math.Max(0, hits.Count - 30))) sb.AppendLine(FlightTraceFormat.FormatEntry(e));
            }
            return sb.ToString();
        }

        private static void StandDiagnostics(Thing target, StringBuilder sb, bool devMode, ref bool anyBlocker)
        {
            CompEngineStand? stand = target.TryGetComp<CompEngineStand>();
            if (stand == null && target.TryGetComp<CompEngineTestConsole>() is { } tc) stand = tc.FindPairedStandForDisplay();
            if (stand == null) return;
            EngineStandPreview p = EngineStandDebug.Preview(stand);
            sb.AppendLine("· 试车台：" + EngineStandText.ProjectLabel(p.projectKind) + " ×" + EngineStandText.Mul(p.multiplier) + "，阶段=" + EngineStandDebug.PhaseLabel(p.phase) + "，进度=" + (p.progress01 * 100f).ToString("0.#") + "%");
            sb.AppendLine("  消耗：燃料 " + p.fuelRequired + " / 钢 " + p.steelRequired + " / 零部件 " + p.componentsRequired + "；库存 " + p.fuelHave + "/" + p.steelHave + "/" + p.componentsHave);
            sb.AppendLine("  预计数据 " + p.expectedData.ToString("0.###") + "（base " + p.baseData.ToString("0.###") + " × 衰减 " + p.decayFactor.ToString("0.###") + " × 倍率 " + p.multiplier.ToString("0.##") + "）；风险 火 " + (p.fireChance * 100).ToString("0.##") + "% / 爆 " + (p.explosionChance * 100).ToString("0.##") + "% / 脱落 " + (p.detachChance * 100).ToString("0.##") + "%；残骸钢 " + p.wreckSteel);
            if (!p.canStart)
            {
                anyBlocker = true;
                sb.AppendLine("  试车阻塞：" + EngineStandDebug.DescribeBlocker(stand, p.blocker) + (string.IsNullOrEmpty(p.blockerDetail) ? "" : "（" + p.blockerDetail + "）"));
            }
            if (devMode)
            {
                sb.AppendLine("  DEV：orderVersion=" + stand.OrderVersion + " batch=" + stand.BatchSerial + " forced=" + stand.ForcedOutcome + " lastOutcome=" + stand.LastOutcome + " lastSettled=" + stand.LastSettlementAccepted + " lastDataGain=" + stand.LastDataGain.ToString("0.###") + " lastSummary=" + stand.LastSettlementSummary);
            }
        }

        /// <summary>订单/任务反查报告（菜单 DEV 检查用）：按订单列出链上全部步骤。</summary>
        public static string BuildOrderReport(int orderId, bool devMode)
        {
            AerospaceGroundService? service = AerospaceGroundService.Instance;
            GroundOrderRecord? order = service?.GetOrder(orderId);
            if (order == null) return "订单 #" + orderId + " 不存在。";
            Thing? padThing = service!.PadOf(order)?.parent;
            return BuildReport(padThing, devMode) + "\n（反查订单 #" + orderId + "；反查入口：菜单 30/50/90）";
        }
    }

    /// <summary>统一诊断窗：展示选中对象/指定文本；按钮：刷新、复制、写日志、导出 UTF-8、关闭。</summary>
    public sealed class Window_NFexpDiagnostics : Window
    {
        private readonly Thing? target;
        private readonly bool textMode;
        private string title = "NFexp 诊断";
        private string text = "";
        private Vector2 scroll;
        private float nextRefresh;
        private string footer = "";

        public override Vector2 InitialSize => new Vector2(Mathf.Min(980f, Verse.UI.screenWidth-24f), Mathf.Min(760f, Verse.UI.screenHeight-24f));

        private Window_NFexpDiagnostics(Thing? target, string? title, string? text)
        {
            this.target = target;
            textMode = text != null;
            if (!string.IsNullOrEmpty(title)) this.title = title!;
            if (text != null) this.text = text!;
            forcePause = false;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            draggable = true;
            absorbInputAroundWindow = true;
            doCloseX = true;
            doCloseButton = false;
            resizeable = true;
        }

        public static void OpenFor(Thing target, string? title = null)
        {
            if (Find.WindowStack == null) throw new InvalidOperationException("Window_NFexpDiagnostics.OpenFor 需要已初始化的 WindowStack。");
            Find.WindowStack.Add(new Window_NFexpDiagnostics(target, title, null));
        }

        /// <summary>打开只读文本报告（自检/试车预览/活动报告/追踪链等）。</summary>
        public static void OpenText(string title, string text)
        {
            if (Find.WindowStack == null) throw new InvalidOperationException("Window_NFexpDiagnostics.OpenText 需要已初始化的 WindowStack。");
            Find.WindowStack.Add(new Window_NFexpDiagnostics(null, title, text));
        }

        public static void OpenForSelection()
        {
            Thing? sel = Find.Selector?.SingleSelectedThing;
            if (sel == null) throw new InvalidOperationException("当前没有选中对象。");
            OpenFor(sel);
        }

        private void Refresh()
        {
            if (textMode) return;
            text = NFexpDiagnostics.BuildReport(target, Prefs.DevMode);
            nextRefresh = Time.realtimeSinceStartup + 0.5f;
        }

        public override void DoWindowContents(Rect inRect)
        {
            var font=Text.Font;
            var anchor=Text.Anchor;
            var wrap=Text.WordWrap;
            var color=GUI.color;
            try { RenderReport(inRect); }
            finally { Text.Font=font; Text.Anchor=anchor; Text.WordWrap=wrap; GUI.color=color; }
        }

        public void RenderReport(Rect inRect)
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.WordWrap = true;
            if (!textMode && Time.realtimeSinceStartup >= nextRefresh) Refresh();
            float y = 0f;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, y, inRect.width - 30f, 30f), title);
            Text.Font = GameFont.Small;
            y += 34f;
            float footerH = 40f;
            Rect scrollOuter = new Rect(0f, y, inRect.width, Mathf.Max(60f, inRect.height - y - footerH));
            float height = Mathf.Max(Text.CalcHeight(text, scrollOuter.width - 24f), scrollOuter.height - 4f);
            Rect view = new Rect(0f, 0f, scrollOuter.width - 24f, height);
            Widgets.BeginScrollView(scrollOuter, ref scroll, view);
            Widgets.Label(new Rect(0f, 0f, view.width, height), text);
            Widgets.EndScrollView();
            float by = inRect.height - 32f;
            if (!textMode && Widgets.ButtonText(new Rect(0f, by, 90f, 30f), "刷新")) Refresh();
            if (Widgets.ButtonText(new Rect(100f, by, 90f, 30f), "复制"))
            {
                bool ok = DebugReportExporter.CopyToClipboard(text);
                footer = ok ? "已复制到剪贴板。" : "复制失败。";
            }
            if (Widgets.ButtonText(new Rect(200f, by, 90f, 30f), "写日志"))
            {
                Log.Message("[NFexp·诊断] " + title + "\n" + text);
                footer = "已写入日志。";
            }
            if (Widgets.ButtonText(new Rect(300f, by, 120f, 30f), "导出 UTF-8"))
            {
                try
                {
                    DebugReportExporter.Export("NFexp_" + title, text, out string fileName);
                    footer = "已导出到本地 NFexpDiagnostics：" + fileName;
                }
                catch (Exception e)
                {
                    footer = "导出失败：" + e.Message;
                    Messages.Message("导出失败：" + e.Message, MessageTypeDefOf.RejectInput, false);
                }
            }
            if (Widgets.ButtonText(new Rect(inRect.width - 100f, by, 100f, 30f), "关闭")) Close();
            if (!string.IsNullOrEmpty(footer)) Widgets.Label(new Rect(430f, by + 6f, inRect.width - 540f, 24f), footer);
        }
    }
}
