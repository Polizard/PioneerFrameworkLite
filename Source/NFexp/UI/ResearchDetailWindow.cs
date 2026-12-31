using System;
using System.Collections.Generic;
using System.Text;
using System.Linq;
using static NFexp.UI.FlightDesk;
using NFexp.Research;
using RimWorld;
using UnityEngine;
using Verse;

namespace NFexp.UI
{
    /// <summary>
    /// 航天研究文本格式化（纯数据 → 字符串；不读 DefDatabase、不依赖 Unity，便于单测）：
    /// 保留原有诊断与外部调用入口。游戏界面使用当前语言的简明说明。
    /// </summary>
    public static class ResearchDetailText
    {
        public const string LockedLabelDefault = "Locked";

        /// <summary>已完成 / 研究中（进行中）/ 可研究 / 锁定。</summary>
        public static string StatusText(ResearchGateResult result, bool isCurrent)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (result.finished) return "已完成";
            if (isCurrent) return "研究中（进行中）";
            if (result.CanStart) return "可研究";
            return "锁定";
        }

        public static Color StatusColor(ResearchGateResult result, bool isCurrent)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (result.finished) return new Color(0.55f, 0.95f, 0.55f);
            if (isCurrent) return new Color(1f, 0.85f, 0.35f);
            if (result.CanStart) return new Color(0.55f, 0.85f, 1f);
            return new Color(1f, 0.55f, 0.55f);
        }

        public static string DescribeData(ResearchGateResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            ResearchGateInput input = result.input;
            if (result.finished) return $"航天数据：{input.dataHave:0.###}（研究已完成，不再要求）";
            if (input.requiredData <= ResearchGateCore.DataEpsilon)
                return $"航天数据：无需门槛（当前累计 {input.dataHave:0.###}）";
            if (input.dataHave + ResearchGateCore.DataEpsilon >= input.requiredData)
                return $"航天数据：{input.dataHave:0.###} / {input.requiredData:0.###}（已满足）";
            return $"航天数据：{input.dataHave:0.###} / {input.requiredData:0.###}（差 {input.requiredData - input.dataHave:0.###}）";
        }

        public static string DescribeRecord(ResearchGateResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            ResearchGateInput input = result.input;
            if (string.IsNullOrEmpty(input.requiredRecord)) return "专项记录：无要求";
            string label = string.IsNullOrEmpty(input.requiredRecordLabel) ? input.requiredRecord : input.requiredRecordLabel;
            if (result.finished) return $"专项记录：{label}（研究已完成，不再要求）";
            if (!input.requiredRecordDefExists) return $"专项记录：缺少活动定义（{input.requiredRecord}）";
            return input.recordHave ? $"专项记录：{label}（已有）" : $"专项记录：{label}（缺少）";
        }

        public static string DescribeBench(ResearchGateResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            ResearchGateInput input = result.input;
            if (string.IsNullOrEmpty(input.requiredBenchDefName)) return "研究台：不要求指定研究台";
            string label = string.IsNullOrEmpty(input.requiredBenchLabel) ? input.requiredBenchDefName : input.requiredBenchLabel;
            if (result.finished) return $"研究台：{label}（研究已完成，不再要求）";
            return input.benchAvailable ? $"研究台：{label}（可用）" : $"研究台：{label}（缺少可用研究台）";
        }

        /// <summary>前置研究行；listAll=true 列出全部（✓/✗），false 只列未完成项（主面板省高度）。</summary>
        public static string DescribePrerequisites(ResearchGateResult result, bool listAll = true)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (result.finished) return "前置研究：已完成（不再要求）";
            List<PrerequisiteStatus> prereqs = result.input.prerequisites ?? new List<PrerequisiteStatus>();
            if (prereqs.Count == 0) return "前置研究：无";

            int missing = 0;
            for (int i = 0; i < prereqs.Count; i++)
                if (prereqs[i] != null && !prereqs[i].finished) missing++;

            var sb = new StringBuilder();
            sb.Append(missing == 0 ? "前置研究：全部完成" : $"前置研究：缺少 {missing}/{prereqs.Count}");
            sb.Append("（");
            bool any = false;
            for (int i = 0; i < prereqs.Count; i++)
            {
                PrerequisiteStatus? p = prereqs[i];
                if (p == null) continue;
                if (!listAll && p.finished) continue;
                if (any) sb.Append("、");
                any = true;
                sb.Append(p.finished ? "✓" : "✗");
                if (p.hidden) sb.Append("隐藏前置:");
                sb.Append(string.IsNullOrEmpty(p.label) ? p.defName : p.label);
            }
            if (!any) sb.Append(missing == 0 ? prereqs.Count + "/" + prereqs.Count : "无未完成项");
            sb.Append("）");
            return sb.ToString();
        }

        private static void AppendReasons(StringBuilder sb, ResearchGateResult result)
        {
            for (int i = 0; i < result.reasons.Count; i++)
            {
                ResearchGateReason r = result.reasons[i];
                sb.Append("\n· ").Append(r.message);
                if (!string.IsNullOrEmpty(r.guidance)) sb.Append("\n  取得办法：").Append(r.guidance);
            }
        }

        /// <summary>研究主面板 DrawProjectPrimaryInfo 的追加文本（数据/记录/研究台/前置/缺口与取得办法）。</summary>
        public static string BuildPrimaryInfo(ResearchGateResult result, bool isCurrent)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            var sb = new StringBuilder();
            sb.Append("【NFexp 航天研究】").Append(StatusText(result, isCurrent)).Append('\n');
            sb.Append(DescribeData(result)).Append('\n');
            sb.Append(DescribeRecord(result)).Append('\n');
            sb.Append(DescribeBench(result)).Append('\n');
            sb.Append(DescribePrerequisites(result, listAll: false));
            if (result.reasons.Count > 0)
            {
                sb.Append("\n缺口与取得办法：");
                AppendReasons(sb, result);
            }
            else if (!result.finished)
            {
                sb.Append("\n全部条件满足，可以开始研究。");
            }
            return sb.ToString();
        }

        /// <summary>12 节点详情窗每条节点的完整文本（状态、数据、记录、研究台、全部前置、缺口与取得办法）。</summary>
        public static string BuildDetail(ResearchGateResult result, bool isCurrent)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            var sb = new StringBuilder();
            sb.Append("状态：").Append(StatusText(result, isCurrent)).Append('\n');
            sb.Append(DescribeData(result)).Append('\n');
            sb.Append(DescribeRecord(result)).Append('\n');
            sb.Append(DescribeBench(result)).Append('\n');
            sb.Append(DescribePrerequisites(result, listAll: true));
            if (result.reasons.Count > 0)
            {
                sb.Append("\n缺口与取得办法：");
                AppendReasons(sb, result);
            }
            else if (!result.finished)
            {
                sb.Append("\n缺口：无（全部条件满足）");
            }
            return sb.ToString();
        }

        /// <summary>锁定按钮上可显示的文本：Locked + 每条缺口的 message + 取得办法。</summary>
        public static string BuildLockButtonText(ResearchGateResult result, string lockedLabel = LockedLabelDefault)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (string.IsNullOrEmpty(lockedLabel)) lockedLabel = LockedLabelDefault;
            var sb = new StringBuilder(lockedLabel);
            if (result.reasons.Count == 0)
            {
                sb.Append("\n（门控未列出具体缺口；打开航天研究详情查看逐项结果）");
                return sb.ToString();
            }
            for (int i = 0; i < result.reasons.Count; i++)
            {
                ResearchGateReason r = result.reasons[i];
                sb.Append("\n· ").Append(r.message);
                if (!string.IsNullOrEmpty(r.guidance)) sb.Append("\n  取得办法：").Append(r.guidance);
            }
            return sb.ToString();
        }

        /// <summary>锁定按钮 tooltip：Locked + 缺口/取得办法 + 打开详情窗提示。</summary>
        public static string BuildLockTooltip(ResearchGateResult result, string lockedLabel = LockedLabelDefault)
        {
            return BuildLockButtonText(result, lockedLabel) + $"\n\n点击查看全部 {ResearchDetailWindow.NodeDefNames.Length} 个航天研究节点详情与取得办法。";
        }
    }

    /// <summary>
    /// 航天研究详情窗按当前已加载的节点列出 ResearchGateResult
    /// （状态、数据进度、专项记录、研究台、全部前置、缺口与取得办法），以及全局数据/记录与 R11 可选前置诊断。
    /// 只读快照，不写账本；每 0.5 秒或点「刷新」重算（避免每帧扫地图研究台）。
    /// 入口：研究主面板 NF 节点详情底部按钮、锁定按钮点击、调试菜单（public static Open()）。
    /// </summary>
    public class ResearchDetailWindow : Window
    {
        /// <summary>内置研究的兼容清单。仅在没有载入任何节点时用于诊断。</summary>
        public static readonly string[] NodeDefNames =
        {
            AerospaceConstants.ResearchRocketPropulsion,
            AerospaceConstants.ResearchSuborbitalSounding,
            AerospaceConstants.ResearchOrbitalLaunch,
            AerospaceConstants.ResearchReentryThermal,
            AerospaceConstants.ResearchSatellitePlatform,
            AerospaceConstants.ResearchCommsNavigation,
            AerospaceConstants.ResearchSensingScience,
            AerospaceConstants.ResearchLogisticsHabitation,
            AerospaceConstants.ResearchElectricPropulsion,
            AerospaceConstants.ResearchKineticWeapons,
            AerospaceConstants.ResearchOrbitalMissile,
            AerospaceConstants.ResearchDirectedEnergy,
        };

        public const float WindowWidth = 1000f;
        public const float WindowHeight = 780f;
        public const float AutoRefreshSeconds = 0.5f;
        public const float CardGap = 8f;

        private Vector2 scrollPosition;
        private List<ResearchGateResult>? results;
        private string optionalReport = "";
        private string? lastError;
        private float refreshAt;

        public ResearchDetailWindow()
        {
            forcePause = false;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            draggable = true;
            absorbInputAroundWindow = false;
            resizeable = false;
            doCloseX = true;
            doCloseButton = false;
        }

        public override Vector2 InitialSize => new Vector2(Mathf.Min(780f, Verse.UI.screenWidth-30f), Mathf.Min(640f, Verse.UI.screenHeight-30f));

        /// <summary>
        /// 按节点定义的顺序评估研究。缺失的 ResearchProjectDef 也会保留诊断结果。
        /// 评估前先幂等校正 R11 可选前置。供详情窗、调试菜单与聚合诊断复用；只读（除 R11 前置校正外不写任何状态）。
        /// </summary>
        public static List<ResearchGateResult> EvaluateAllNodes(AerospaceProgram? program)
        {
            OptionalPrerequisites.EnsureOptionalPrerequisites();
            return NodeNames(ResearchGate.AllNodes()).Select(name => ResearchGate.Evaluate(name,program)).ToList();
        }

        // 保留旧公开字段供缺失全部定义时诊断。正常列表完全由加载的节点决定。
        public static string[] NodeNames(IEnumerable<Content.AerospaceNodeDef> nodes)
        {
            var names = nodes.Where(n=>n!=null && !string.IsNullOrEmpty(n.research))
                .OrderBy(n=>n.order).ThenBy(n=>n.research,StringComparer.Ordinal)
                .Select(n=>n.research).Distinct(StringComparer.Ordinal).ToArray();
            return names.Length == 0 ? NodeDefNames.ToArray() : names;
        }

        public static void FocusProject(ResearchProjectDef research)
        {
            if (ResearchGate.IsGated(research)) { Focus(research.defName); return; }
            Find.WindowStack.WindowOfType<Window_NFexpLaunch>()?.Close();
            Find.MainTabsRoot.SetCurrentTab(MainButtonDefOf.Research);
            if (MainButtonDefOf.Research.TabWindow is MainTabWindow_Research tab)
                tab.Select(research);
        }

        public static void Open()
        {
            if (Find.WindowStack == null)
                throw new InvalidOperationException("ResearchDetailWindow.Open() 需要已初始化的 Find.WindowStack。");
            if (Find.WindowStack.WindowOfType<ResearchDetailWindow>() != null) return;
            Find.WindowStack.Add(new ResearchDetailWindow());
        }

        /// <summary>立即重新评估所有节点与 R11 可选前置诊断；异常时记录 lastError 并在窗口显示。</summary>
        public void Refresh()
        {
            AerospaceProgram? program = AerospaceProgram.Instance;
            try
            {
                results = EvaluateAllNodes(program);
                optionalReport = OptionalPrerequisites.OptionalDependencyReport();
                lastError = null;
            }
            catch (Exception e)
            {
                results = null;
                optionalReport = "";
                lastError = e.Message;
                Log.ErrorOnce("[NFexp] ResearchDetailWindow 评估航天研究节点失败：" + e, 0x4E465301);
            }
            refreshAt = Time.realtimeSinceStartup + AutoRefreshSeconds;
        }

        public string SelectedNode = "";

        public static void Focus(string defName)
        {
            Open();
            var window=Find.WindowStack.WindowOfType<ResearchDetailWindow>();
            if (window == null) return;
            window.SelectedNode=defName;
            window.scrollPosition=Vector2.zero;
            window.Refresh();
        }

        public static string Brief(ResearchGateResult gate)
        {
            var i=gate.input;
            if (!i.nodeExists) return T("MissingNode");
            var info=new List<string>();
            if (i.requiredData>0)
                info.Add($"{T("Data")}   {i.dataHave:0.#} / {i.requiredData:0.#}");
            if (!string.IsNullOrEmpty(i.requiredRecord))
            {
                info.Add((i.recordHave ? "✓  " : "–  ")+(i.requiredRecordDefExists && !string.IsNullOrEmpty(i.requiredRecordLabel) &&
                        i.requiredRecordLabel != i.requiredRecord ? i.requiredRecordLabel : T("MissingActivity")));
                if (!i.recordHave && i.requiredRecord==AerospaceConstants.ActivitySoundingRocketLaunch && !Window_NFexpLaunch.SoundingAvailable)
                    info.Add(T("NoSounding"));
            }
            if (!i.benchAvailable && i.requiredBenchLabel.Length>0) info.Add("–  "+i.requiredBenchLabel);
            foreach (var pre in i.prerequisites)
                if (!pre.finished && !pre.hidden) info.Add("–  "+pre.label);
            return info.Count==0 ? T(i.finished ? "Done" : "Clear") : string.Join("\n",info);
        }

        public static Content.AerospaceActivityDef? Activity(string name) => string.IsNullOrEmpty(name)
            ? null : DefDatabase<Content.AerospaceActivityDef>.GetNamedSilentFail(name);
        public static string ActivityBuilding(string activity) => Activity(activity)?.facilityDefName ?? "";

        public static void GoToBuilding(ThingDef def)
        {
            if (Find.CurrentMap==null) return;
            var target=Find.CurrentMap.listerThings.ThingsOfDef(def).FirstOrDefault(t=>t.Faction==Faction.OfPlayer);
            Find.WindowStack.WindowOfType<ResearchDetailWindow>()?.Close();
            Find.MainTabsRoot.EscapeCurrentTab();
            if (target!=null)
            {
                Locate(target);
                if (target.TryGetComp<Ground.CompLaunchPad>() != null ||
                    target.TryGetComp<Ground.CompAssemblyCenter>() != null ||
                    target.TryGetComp<Testing.CompEngineStand>() != null) FlightDesk.Open(target);
                return;
            }
            Find.WindowStack.WindowOfType<Window_NFexpLaunch>()?.Close();
            var build=def.designationCategory?.ResolvedAllowedDesignators.OfType<Designator_Build>().FirstOrDefault(b=>b.PlacingDef==def);
            if (build?.Visible==true) Find.DesignatorManager.Select(build);
            else Reject(def.LabelCap+" · "+T("ResearchLocked"));
        }

        public override void DoWindowContents(Rect r)
        {
            var font=Text.Font;
            var anchor=Text.Anchor;
            var wrap=Text.WordWrap;
            var color=GUI.color;
            try
            {
                Text.Anchor=TextAnchor.UpperLeft;
                Text.WordWrap=true;
                Text.Font=GameFont.Medium;
                Widgets.Label(new Rect(0,0,r.width-56,36),T("ResearchInfo"));
                Text.Font=GameFont.Small;
                if (Time.realtimeSinceStartup>=refreshAt || results==null) Refresh();
                if (results == null || results.Count == 0)
                {
                    Widgets.Label(new Rect(0,48,r.width,r.height-48),T("ProgramUnavailable"));
                    return;
                }
                var selected = results.FirstOrDefault(g=>g.input.researchDefName==SelectedNode);
                if (selected==null && SelectedNode.Length>0)
                {
                    Widgets.Label(new Rect(0,48,r.width,r.height-48),T("MissingNode"));
                    if (Widgets.ButtonText(new Rect(0,r.height-34,110,32),T("Back"))) SelectedNode="";
                    return;
                }
                selected ??= results.FirstOrDefault(g=>!g.finished) ?? results[0];
                var i=selected.input;
                var outer=new Rect(0,43,r.width,r.height-87);
                float w=r.width-22;
                var first=Brief(selected);
                var title=DefDatabase<ResearchProjectDef>.GetNamedSilentFail(i.researchDefName)?.LabelCap.ToString() ?? i.label;
                var desc=DefDatabase<ResearchProjectDef>.GetNamedSilentFail(i.researchDefName)?.description ?? "";
                var activity = !i.recordHave ? Activity(i.requiredRecord) : null;
                var name = !i.benchAvailable && i.requiredBenchDefName.Length>0 ?
                    i.requiredBenchDefName : activity?.facilityDefName ?? "";
                var building=string.IsNullOrEmpty(name) || selected.finished ? null : DefDatabase<ThingDef>.GetNamedSilentFail(name);
                string details=title+"\n"+first;
                if (activity!=null && !selected.finished)
                {
                    if (!string.IsNullOrEmpty(activity.guidanceKey) && activity.guidanceKey.CanTranslate())
                        details+="\n"+(activity.requiresSciencePayload
                            ? activity.guidanceKey.Translate(PayloadLabel(AerospaceConstants.SciencePayloadDefName)).ToString()
                            : activity.guidanceKey.Translate().ToString());
                    else if (activity.requiresSciencePayload)
                        details+="\n"+F("RequiresItem",PayloadLabel(AerospaceConstants.SciencePayloadDefName));
                    else if (!string.IsNullOrEmpty(activity.description)) details+="\n"+activity.description;
                }
                else if (!string.IsNullOrEmpty(desc)) details+="\n"+desc;
                float dh=Text.CalcHeight(details,w-26)+22;
                float h=dh+18+(building!=null ? 39 : 0);
                var labels=results.Select(a=>(a.finished ? "✓  " : a.CanStart ? "○  " : "–  ")+
                    (string.IsNullOrEmpty(a.input.label) ? T("Gone") : a.input.label)).ToList();
                var heights=labels.Select(label=>Mathf.Max(34,Text.CalcHeight(label,w-26)+12)).ToList();
                var view=new Rect(0,0,w,Mathf.Max(outer.height,h+heights.Sum()+results.Count*4));
                Widgets.BeginScrollView(outer,ref scrollPosition,view);
                Action? action=null;
                try
                {
                    Widgets.DrawBoxSolid(new Rect(0,0,w,dh),new Color(0.17f,0.23f,0.24f));
                    Widgets.Label(new Rect(12,9,w-26,dh-12),details);
                    if (building!=null && Widgets.ButtonText(new Rect(0,dh+5,w,33),T("GoTo")+"  "+building.LabelCap))
                        action=()=>GoToBuilding(building);
                    float y=h;
                    for (int index=0;index<results.Count;index++)
                    {
                        var entry=results[index];
                        var rect=new Rect(0,y,w,heights[index]);
                        if (entry==selected) Widgets.DrawBoxSolid(rect,new Color(0.18f,0.38f,0.4f));
                        else Widgets.DrawHighlightIfMouseover(rect);
                        Widgets.Label(rect.ContractedBy(6),labels[index]);
                        if (Widgets.ButtonInvisible(rect))
                        {
                            SelectedNode=entry.input.researchDefName;
                            action=()=>scrollPosition=Vector2.zero;
                        }
                        y+=heights[index]+4;
                    }
                }
                finally { Widgets.EndScrollView(); }
                if (Widgets.ButtonText(new Rect(0,r.height-34,110,32),T("Refresh"))) Refresh();
                if (Widgets.ButtonText(new Rect(r.width-110,r.height-34,110,32),T("Close"))) Close();
                action?.Invoke();
            }
            finally { Text.Font=font; Text.Anchor=anchor; Text.WordWrap=wrap; GUI.color=color; }
        }
    }
}
