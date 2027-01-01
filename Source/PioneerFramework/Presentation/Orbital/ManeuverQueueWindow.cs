using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using RimWorld;

namespace PioneerFramework
{
    /// <summary>
    /// 机动规划队列窗口（重排版）：
    /// - 顶部 Header（Group + 状态）
    /// - burn 执行区：dV 进度条（已消耗/计划）+ 工质消耗 + 「紧急终止当前机动」
    /// - 当前网络区（新机动继承）
    /// - 机动列表：每行「取消此节点及以后机动规划」，逐行 burn 估算
    /// - 底部：清除所有 / 关闭
    /// </summary>
    public class ManeuverQueueWindow : Window
    {
        private readonly int groupId;
        private readonly List<PlannedManeuverSnapshot> queueBuf = new();
        private readonly List<NetworkOptionSnapshot> networkBuf = new();
        private Vector2 scrollPos;

        private const float EntryHeight = 104f;
    private const float SectionGap = 12f;
        private const float WindowWidth = 640f;
        private const float WindowHeight = 540f;   // 竖长条，避免接近正方形

        // ── 视觉风格 ──
        private static readonly Color PanelBg = new(0.055f, 0.075f, 0.10f, 0.95f);
        private static readonly Color SectionBg = new(0.09f, 0.12f, 0.16f, 0.92f);
        private static readonly Color SectionBgAlt = new(0.115f, 0.145f, 0.185f, 0.92f);
        private static readonly Color AccentCyan = new(0.25f, 0.9f, 1f, 0.9f);
        private static readonly Color AccentWarn = new(1f, 0.42f, 0.3f, 0.95f);
        private static readonly Color AccentOk = new(0.35f, 1f, 0.55f, 0.95f);
        private static readonly Color TextDim = new(0.60f, 0.66f, 0.72f, 1f);
        private static readonly Color BarBg = new(0.02f, 0.03f, 0.05f, 0.85f);
        private static readonly Color RowBorder = new(0.25f, 0.3f, 0.35f, 0.55f);

        public ManeuverQueueWindow(int targetGroupId)
        {
            groupId = targetGroupId;
            forcePause = true;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            draggable = true;
        }

        public override Vector2 InitialSize => new(WindowWidth, WindowHeight);

        public override void DoWindowContents(Rect inRect)
        {
            if (!WorldGroupAccess.CanCommand(groupId)) { Close(); return; }
            Text.Font = GameFont.Small;
            float y = 0f;
            PhysicsApi.TryGetSpacecraft(groupId, out var snap);

            DrawHeader(inRect, ref y, snap);
            y += SectionGap;

            if (snap.HasActiveBurn)
            {
                DrawBurnSection(inRect, ref y, snap);
                y += SectionGap;
            }

            DrawNetworkSection(inRect, ref y, snap);
            y += SectionGap;

            DrawQueueList(inRect, ref y);
            DrawFooter(inRect, snap.HasRendezvousGuidance);
        }

        // ════════════════════════════════════
        //  Header
        // ════════════════════════════════════

        private void DrawHeader(Rect inRect, ref float y, in SpacecraftSnapshot snap)
        {
            Rect header = new Rect(0f, y, inRect.width, 56f);
            Widgets.DrawBoxSolid(header, PanelBg);
            Widgets.DrawBoxSolid(new Rect(header.x, header.yMax - 2f, header.width, 2f), AccentCyan);

            string status = snap.HasActiveBurn ? "PFW_BurnNow".Translate()
                : snap.HasRendezvousGuidance
                    ? (snap.RendezvousIsApproach ? "PFW_Approaching" : "PFW_Guiding").Translate(snap.RendezvousTargetId)
                    : snap.PlannedManeuverTotalCount > 0 ? "PFW_Ready".Translate() : "PFW_Idle".Translate();
            Color statusColor = snap.HasActiveBurn ? AccentWarn
                : snap.PlannedManeuverTotalCount > 0 ? AccentOk
                : snap.HasRendezvousGuidance ? AccentCyan
                : snap.HasApproachGuidance ? AccentCyan : TextDim;

            Text.Font = GameFont.Medium;
            GUI.color = statusColor;
            Widgets.Label(new Rect(header.x + 16f, header.y + 4f, 380f, 26f),
                "PFW_QueueTitle".Translate(groupId));
            GUI.color = Color.white;
            Text.Font = GameFont.Tiny;
            GUI.color = TextDim;
            Widgets.Label(new Rect(header.x + 16f, header.yMax - 22f, 400f, 18f),
                status);
            GUI.color = Color.white;
            Text.Font = GameFont.Small;

            // 交会/接近引导激活时提供手动取消（玩家接管）
            if (snap.HasRendezvousGuidance && Widgets.ButtonText(
                new Rect(header.x + header.width - 174f, header.y + 12f, 158f, 32f),
                (snap.RendezvousIsApproach ? "PFW_StopApproach" : "PFW_StopGuide").Translate()))
            {
                PhysicsCommands.ClearRendezvousGuidance(groupId);
            }

            y = header.yMax;
        }

        // ════════════════════════════════════
        //  Burn 执行区（dV 进度条 + 紧急终止）
        // ════════════════════════════════════

        private void DrawBurnSection(Rect inRect, ref float y, in SpacecraftSnapshot snap)
        {
            Rect section = new Rect(4f, y, inRect.width - 8f, 130f);
            Widgets.DrawBoxSolid(section, SectionBg);
            Widgets.DrawBoxSolid(new Rect(section.x, section.y, 3f, section.height), AccentWarn);

            // 标题
            Text.Font = GameFont.Small;
            GUI.color = AccentWarn;
            Widgets.Label(new Rect(section.x + 12f, section.y + 8f, section.width - 24f, 18f), "PFW_BurnNow".Translate());
            GUI.color = Color.white;

            // dV 进度条（计划 = 已施加 + 剩余）
            double applied = snap.AppliedBurnDv;
            double planned = applied + snap.RemainingBurnDv;
            float frac = planned > 0.001 ? (float)(applied / planned) : 0f;
            Rect barRect = new Rect(section.x + 12f, section.y + 32f, section.width - 24f, 18f);
            Widgets.DrawBoxSolid(barRect, BarBg);
            float fillW = barRect.width * Mathf.Clamp01(frac);
            if (fillW > 2f)
                Widgets.DrawBoxSolid(new Rect(barRect.x, barRect.y, fillW, barRect.height), AccentCyan);
            Widgets.DrawBox(barRect, 1);

            // 信息行：dV 与工质
            Text.Font = GameFont.Tiny;
            GUI.color = Color.white;
            Widgets.Label(new Rect(barRect.x, barRect.yMax + 7f, barRect.width * 0.55f, 16f),
                "PFW_BurnCost".Translate(applied.ToString("F1"), planned.ToString("F1"), frac.ToString("P0")));
            GUI.color = TextDim;
            Widgets.Label(new Rect(barRect.x + barRect.width * 0.55f, barRect.yMax + 7f, barRect.width * 0.45f, 16f),
                "PFW_Spent".Translate(snap.BurnConsumedPropellant.ToString("F1")));
            GUI.color = Color.white;
            Text.Font = GameFont.Small;

            // 紧急终止（引擎侧命令仍带"无引擎即 false"的契约）
            Rect stopRect = new Rect(section.x + 12f, section.yMax - 40f, section.width * 0.42f, 30f);
            GUI.color = new Color(0.85f, 0.28f, 0.24f);
            if (Widgets.ButtonText(stopRect, "PFW_Abort".Translate()))
                PhysicsCommands.EmergencyStopBurn(groupId);
            GUI.color = Color.white;

            // 右侧提示
            GUI.color = TextDim;
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(stopRect.xMax + 10f, section.yMax - 36f, section.width - stopRect.width - 34f, 22f),
                "PFW_NoRefund".Translate());
            GUI.color = Color.white;
            Text.Font = GameFont.Small;

            y = section.yMax;
        }

        // ════════════════════════════════════
        //  当前网络区
        // ════════════════════════════════════

        private void DrawNetworkSection(Rect inRect, ref float y, in SpacecraftSnapshot snap)
        {
            networkBuf.Clear();
            PhysicsQueries.CopyNetworkOptions(groupId, networkBuf);

            Rect section = new Rect(4f, y, inRect.width - 8f, 80f);
            Widgets.DrawBoxSolid(section, SectionBg);
            Widgets.DrawBoxSolid(new Rect(section.x, section.y, 3f, section.height), AccentCyan);

            Widgets.Label(new Rect(section.x + 12f, section.y + 6f, section.width - 24f, 18f),
                "PFW_Network".Translate());
            Text.Font = GameFont.Tiny;
            GUI.color = TextDim;
            Widgets.Label(new Rect(section.x + 12f, section.y + 28f, section.width - 24f, 16f),
                "PFW_NetworkHelp".Translate());
            GUI.color = Color.white;
            Text.Font = GameFont.Small;

            if (networkBuf.Count > 0)
            {
                string current = "PFW_All".Translate();
                foreach (var n in networkBuf)
                    if (n.DefName == snap.CurrentNetworkDefName) current = n.Label;
                if (Widgets.ButtonText(new Rect(section.x + 12, section.yMax - 31, section.width - 24, 27),
                    current.Truncate(section.width - 40)))
                {
                    var options = new List<FloatMenuOption>();
                    void Select(string? name)
                    {
                        if (WorldGroupAccess.CanCommand(groupId)) PhysicsCommands.SetCurrentNetwork(groupId, name);
                    }
                    options.Add(new("PFW_All".Translate(), () => Select(null)));
                    foreach (var n in networkBuf)
                        options.Add(new(n.Label, () => Select(n.DefName)));
                    Find.WindowStack.Add(new FloatMenu(options));
                }
                GUI.color = Color.white;
            }
            else
            {
                GUI.color = TextDim;
                Text.Font = GameFont.Tiny;
                Widgets.Label(new Rect(section.x + 12f, section.yMax - 28f, section.width - 24f, 20f),
                    "PFW_NoEngine".Translate());
                GUI.color = Color.white;
                Text.Font = GameFont.Small;
            }

            y = section.yMax;
        }

        // ════════════════════════════════════
        //  机动列表（逐行取消 + burn 估算）
        // ════════════════════════════════════

        private void DrawQueueList(Rect inRect, ref float y)
        {
            PhysicsQueries.CopyPlannedManeuvers(groupId, queueBuf);
            int count = queueBuf.Count;

            Rect titleRect = new Rect(4f, y, inRect.width - 8f, 24f);
            Widgets.DrawBoxSolid(titleRect, SectionBg);
            Widgets.DrawBoxSolid(new Rect(titleRect.x, titleRect.y, 3f, titleRect.height), AccentCyan);
            Widgets.Label(new Rect(titleRect.x + 12f, titleRect.y + 3f, titleRect.width - 24f, 18f),
                "PFW_Queued".Translate(count));
            y += 28f;

            if (count == 0)
            {
                Rect emptyRect = WorldPanelLayout.QueueList(inRect, y);
                Widgets.DrawBoxSolid(emptyRect, SectionBg);
                GUI.color = TextDim;
                Text.Font = GameFont.Tiny;
                Widgets.Label(emptyRect.ContractedBy(12f),
                    "PFW_Empty".Translate());
                GUI.color = Color.white;
                Text.Font = GameFont.Small;
                y = emptyRect.yMax;
                return;
            }

            Rect listRect = WorldPanelLayout.QueueList(inRect, y);
            float listContentH = count * EntryHeight;
            Widgets.BeginScrollView(listRect, ref scrollPos,
                new Rect(0f, 0f, listRect.width - 20f, listContentH));

            int currentTick = (int)System.Math.Round(TimeScaleManager.GetPhysicsTickSafe());

            for (int i = 0; i < count; i++)
            {
                Rect entry = new Rect(0f, i * EntryHeight, listRect.width - 20f, EntryHeight - 2f);
                Widgets.DrawBoxSolid(entry, (i % 2 == 0) ? SectionBg : SectionBgAlt);
                DrawQueueEntry(entry, i, queueBuf[i], currentTick);
                if (i < count - 1)
                {
                    GUI.color = RowBorder;
                    Widgets.DrawLineHorizontal(entry.x + 8f, entry.yMax, entry.width - 16f);
                    GUI.color = Color.white;
                }
            }

            Widgets.EndScrollView();
            y = listRect.yMax;
        }

        private void DrawQueueEntry(Rect entry, int index, in PlannedManeuverSnapshot pm, int currentTick)
        {
            int remainingTicks = pm.ExecuteTick - currentTick;

            // burn 估算（按本条机动的网络配置）——提前算好用于显示点火时刻（燃烧居中：点火 = 节点 − 半程燃烧）
            float dvMag = Mathf.Sqrt(pm.RadialDv * pm.RadialDv + pm.TangentialDv * pm.TangentialDv + pm.NormalDv * pm.NormalDv);
            PhysicsQueries.TryBuildBurnQuote(groupId, dvMag, pm.UseNetworkDefNames, out var est);

            string timeStr;
            if (est is { Feasible: true, BurnSeconds: > 0f })
            {
                int ignitionRemaining = remainingTicks - Mathf.RoundToInt(est.BurnSeconds / 2f);
                timeStr = ignitionRemaining > 0 ? "PFW_Ignition".Translate(ignitionRemaining) : "PFW_Imminent".Translate();
            }
            else
            {
                timeStr = remainingTicks > 0 ? $"T-{remainingTicks}s" : "PFW_Due".Translate().ToString();
            }
            string statusStr = (pm.Active ? "PFW_Ready" : "PFW_Cancelled").Translate();
            string netLabel = pm.UseNetworkDefNames == null ? "PFW_All".Translate().ToString() : pm.NetworkLabel;
            Color statusColor = pm.Active ? AccentOk : TextDim;

            if (pm.IntentDescription != null)
                TooltipHandler.TipRegion(entry, "PFW_Intent".Translate(pm.IntentDescription));

            // 行1：编号徽章 + 状态 + 时间 + 网络 + 取消按钮
            Rect badge = new Rect(entry.x + 6f, entry.y + 8f, 26f, 22f);
            Widgets.DrawBoxSolid(badge, new Color(0.15f, 0.35f, 0.5f, 0.95f));
            Widgets.DrawBox(badge, 1);
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(badge, (index + 1).ToString());
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;

            float line1X = entry.x + 40f;
            GUI.color = statusColor;
            Widgets.Label(new Rect(line1X, entry.y + 8f, 90f, 20f), statusStr);
            GUI.color = Color.white;
            Widgets.Label(new Rect(line1X + 86f, entry.y + 8f, 126f, 20f), timeStr);
            GUI.color = TextDim;
            var networkRect = new Rect(line1X + 214, entry.y + 8, entry.xMax - 156 - line1X - 214, 21);
            Widgets.Label(networkRect, netLabel.Truncate(networkRect.width));
            TooltipHandler.TipRegion(networkRect, netLabel);
            GUI.color = Color.white;

            // 取消此节点及以后
            GUI.color = new Color(0.75f, 0.5f, 0.35f);
            if (Widgets.ButtonText(new Rect(entry.x + entry.width - 140f, entry.y + 5f, 132f, 26f),
                "PFW_RemoveFrom".Translate()))
            {
                WorldGroupAccess.ConfirmRemove(groupId, index);
            }
            GUI.color = Color.white;

            // 行2：dV 分量
            GUI.color = Color.white;
            Widgets.Label(new Rect(line1X, entry.y + 38f, entry.width - line1X - 10f, 18f),
                "PFW_Components".Translate(pm.RadialDv.ToString("F0"), pm.TangentialDv.ToString("F0"), pm.NormalDv.ToString("F0")));

            // 行3：burn 估算（est 已在函数开头计算）
            Rect estRect = new Rect(line1X, entry.y + 62f, entry.width - line1X - 10f, 20f);
            if (est != null && est.Feasible)
            {
                GUI.color = TextDim;
                // 备用网络（RCS）：本机动不动它，只报存量——与物理的选网语义一致（见 BurnCore）
                string reserve = "";
                var nets = est.Networks;
                for (int i = 0; i < nets.Count; i++)
                {
                    var ne = nets[i];
                    if (!ne.IsReserve || ne.PropellantLabel == null) continue;
                    reserve += " · " + "PFW_Reserve".Translate(ne.PropellantLabel, ne.AvailableKg.ToString("F0"));
                }
                string quote = "PFW_Quote".Translate(est.RequiredPropellant.ToString("F0"),
                    est.BurnSeconds.ToString("F0"), est.MaxDeltaV.ToString("F0")) + reserve;
                Widgets.Label(estRect, quote.Truncate(estRect.width));
                TooltipHandler.TipRegion(estRect, quote);
                GUI.color = Color.white;
            }
            else if (est == null || !est.HasNetworks)
            {
                GUI.color = AccentWarn;
                Widgets.Label(estRect, "PFW_NoEngine".Translate());
                GUI.color = Color.white;
            }
            else
            {
                GUI.color = AccentWarn;
                BurnNetworkQuote badNet = default;
                bool hasBad = false;
                var nets = est.Networks;
                for (int i = 0; i < nets.Count; i++)
                {
                    if (nets[i].Feasible) continue;
                    badNet = nets[i];
                    hasBad = true;
                    break;
                }
                if (hasBad && badNet.PropellantLabel != null)
                    Widgets.Label(estRect,
                        "PFW_Short".Translate(badNet.PropellantLabel, badNet.RequiredKg.ToString("F0"), badNet.AvailableKg.ToString("F0")));
                else
                    Widgets.Label(estRect,
                        "PFW_ShortTotal".Translate(est.RequiredPropellant.ToString("F0"), est.MaxDeltaV.ToString("F0")));
                GUI.color = Color.white;
            }
        }

        // ════════════════════════════════════
        //  Footer
        // ════════════════════════════════════

        private void DrawFooter(Rect inRect, bool guiding)
        {
            bool prev = GUI.enabled;
            GUI.enabled = prev && (queueBuf.Count > 0 || guiding);
            GUI.color = AccentWarn;
            if (Widgets.ButtonText(WorldPanelLayout.QueueFooter(inRect, false), "PFW_ClearMenu".Translate()))
                WorldGroupAccess.ConfirmClear(groupId);
            GUI.color = Color.white;
            GUI.enabled = prev;
            if (Widgets.ButtonText(WorldPanelLayout.QueueFooter(inRect, true), "PFW_Close".Translate())) Close();
        }
    }
}
