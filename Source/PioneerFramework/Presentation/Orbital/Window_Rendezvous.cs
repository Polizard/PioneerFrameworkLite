using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimWorld;

namespace PioneerFramework
{
    /// <summary>
    /// **交会窗口（选目标 + 接合/断开）**——照 MJ 的 `MechJebModuleRendezvousAutopilotWindow` 的
    /// 控件面做（2026-09-28，用户："把 MJ 的那套 UI 从机动节点下面迁移出来，然后加一个选择目标的 UI"）。
    ///
    /// ## 与旧入口的关系
    /// 旧的「选时间/燃料档」菜单（`SpaceGroupVisualManager.OpenRendezvousLegMenu` →
    /// `SpaceGameComp.BuildRendezvousLawOptions`/`BeginRendezvousLaw`）是**已作废的自制律**的旋钮
    /// （腿长/螺旋价），而新路（MJ 阶梯）**没有"腿长"这个旋钮** ⇒ 那一串档位按钮是**冗余**的（用户原话）。
    /// 本窗口是它的替代：**选目标 → 接合**，其余交给阶梯自己决定（它的计划与价格打在 `[阶梯]` 日志里）。
    /// ⚠ 按"先有替代再撤旧的"：旧入口此刻**还在**，等本窗口在游戏内确认可用后再撤。
    ///
    /// ## MI 的控件面对照（照搬该照搬的，丢掉宿主专有的）
    /// · "Select a target to rendezvous with." ⇒ 目标列表（**只列同一中心天体**的编队，同 MJ 的同志要求）
    /// · "Engage / Disengage autopilot" ⇒ 「接合（挂阶梯引导）」/「断开」
    /// · Status 行 ⇒ 状态（引导中/待命）+ 距离/相对速度/相位差
    /// · `Auto-warp` ✗ KSP 专有，不要（RimWorld 的速度档与高度无关）
    /// · "Max # of phasing orbits" ✗ 我们的阶梯把它当内部政策（`Params.MaxPhasingOrbits`），不摆给玩家
    ///
    /// 批 5e §4.3b（2026-11-01）：取数改 id + 快照 / 查询（`TryGetRendezvousProbe`），动作走 `PhysicsCommands`。
    /// </summary>
    public class Window_Rendezvous : Window
    {
        private readonly int selfId;
        private readonly List<SpacecraftSnapshot> candidateBuf = new();
        private int _targetId = -1;
        private Vector2 _scroll;

        private const float RowH = 30f;
        private const float Gap = 8f;

        public Window_Rendezvous(int selfGroupId)
        {
            selfId = selfGroupId;
            closeOnCancel = true;
            closeOnAccept = false;
            forcePause = true;
            doCloseX = true;
            draggable = true;
        }

        public override Vector2 InitialSize => new(560f, 520f);

        public override void DoWindowContents(Rect inRect)
        {
            var space = SpaceGameComp.GetCached();
            var source = space?.GetGroupById(selfId);
            if (space == null || source == null || !WorldGroupAccess.CanCommand(source)
                || !PhysicsApi.TryGetSpacecraft(selfId, out var self)) { Close(); return; }
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0, 0, inRect.width - 32, 34), "PFW_GuideTitle".Translate(selfId));
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(0, 40, inRect.width, 28), "PFW_ChooseTarget".Translate());
            PhysicsApi.CopySpacecrafts(candidateBuf);
            candidateBuf.RemoveAll(g => !WorldGroupAccess.TargetAllowed(source, space.GetGroupById(g.GroupId)));
            candidateBuf.Sort((a, b) => a.GroupId.CompareTo(b.GroupId));
            if (!candidateBuf.Exists(c => c.GroupId == _targetId)) _targetId = -1;
            Rect list = new(0, 72, inRect.width, Mathf.Max(60, inRect.height - 262));
            if (candidateBuf.Count == 0) Widgets.Label(list, "PFW_NoTarget".Translate());
            else
            {
                var view = new Rect(0, 0, list.width - 18, candidateBuf.Count * (RowH + 2));
                Widgets.BeginScrollView(list, ref _scroll, view);
                float y = 0;
                foreach (var candidate in candidateBuf)
                {
                    int id = candidate.GroupId;
                    var (km, speed, phase, ok) = Probe(id);
                    string label = ok ? "PFW_Relative".Translate(id, km.ToString("F1") + " km", speed.ToString("F1") + " m/s")
                        : "PFW_Unpredictable".Translate(id);
                    var row = new Rect(0, y, view.width, RowH);
                    GUI.color = id == _targetId ? new Color(.55f, .9f, 1) : Color.white;
                    if (Widgets.ButtonText(row, label.Truncate(row.width - 10))) _targetId = id;
                    GUI.color = Color.white;
                    y += RowH + 2;
                }
                Widgets.EndScrollView();
            }
            float top = list.yMax + Gap;
            var selected = _targetId < 0 ? null : space.GetGroupById(_targetId);
            bool valid = selected != null && Probe(_targetId).ok;
            if (valid)
            {
                var (km, speed, phase, _) = Probe(_targetId);
                Widgets.Label(new Rect(0, top, inRect.width, 48), "PFW_TargetInfo".Translate(_targetId,
                    km.ToString("F1"), speed.ToString("F1"), phase.ToString("F1")));
            }
            else Widgets.Label(new Rect(0, top, inRect.width, 48), "PFW_SelectValid".Translate());
            Widgets.Label(new Rect(0, top + 50, inRect.width, 52), "PFW_GuideInfo".Translate(
                self.RendezvousDistanceTolMeters.ToString("F0"), self.RendezvousMatchDistMeters.ToString("F0")));
            Widgets.Label(new Rect(0, top + 104, inRect.width, 30), source.HasRendezvousGuidance
                ? (source.HasApproachGuidance ? "PFW_Approaching" : "PFW_Guiding").Translate(source.rendezvousTargetId)
                : "PFW_Idle".Translate());
            bool prev = GUI.enabled;
            GUI.enabled = prev && valid && !self.HasRendezvousGuidance;
            if (Widgets.ButtonText(new Rect(0, inRect.yMax - 36, 174, 34), "PFW_StartGuide".Translate())
                && valid && !self.HasRendezvousGuidance && WorldGroupAccess.IsCurrent(source)
                && WorldGroupAccess.TargetAllowed(source, selected))
            {
                int tick = (int)System.Math.Round(TimeScaleManager.GetPhysicsTickSafe());
                if (!PhysicsCommands.EngageRendezvous(selfId, _targetId, tick)) WorldGroupAccess.Reject();
            }
            GUI.enabled = prev && self.HasRendezvousGuidance;
            if (Widgets.ButtonText(new Rect(182, inRect.yMax - 36, 170, 34),
                (source.HasApproachGuidance ? "PFW_StopApproach" : "PFW_StopGuide").Translate()) && self.HasRendezvousGuidance)
                PhysicsCommands.ClearRendezvousGuidance(selfId);
            GUI.enabled = prev;
            if (Widgets.ButtonText(new Rect(inRect.width - 112, inRect.yMax - 36, 112, 34), "PFW_Close".Translate())) Close();
        }

        /// <summary>
        /// 取本机与目标的相对状态。**走 `OrbitAdapter.TryToOrbitView`**（与制导同一条构造路径）——
        /// 不直接读 `positionBody`：那两个字段只在少数点被写入，会给出滞后读数（P-1 §6 R5 的实测教训）。
        /// 批 5e §4.3b：该口径整体收在 `PhysicsQueries.TryGetRendezvousProbe`。
        /// </summary>
        private (double distKm, double relVel, double phaseDeg, bool ok) Probe(int otherGroupId)
            => PhysicsQueries.TryGetRendezvousProbe(selfId, otherGroupId, out double distKm, out double relVel, out double phaseDeg)
                ? (distKm, relVel, phaseDeg, true)
                : (0.0, 0.0, 0.0, false);
    }
}
