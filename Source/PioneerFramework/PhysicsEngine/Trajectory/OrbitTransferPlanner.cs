using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimWorld;

namespace PioneerFramework
{
    /// <summary>
    /// 转移到指定的目标圆轨（给定轨道半径和法向量）。
    /// 使用纯霍曼转移 + 平面变化解析公式，不需要 Lambert 求解。
    /// 转移时间 = 霍曼半周期，即时出发。
    /// </summary>
    public class OrbitTransferPlanner : Window
    {
        private SpaceEntityGroup selfGroup;
        private SpaceGameComp spaceGame;

        // 目标轨道参数
        private string targetRadiusKmText = "26315";
        private string inclinationDegText = "0";
        private string lanDegText = "0";

        // 法向量分量输入（替代 inc/LAN）
        private string normalXText = "0";
        private string normalYText = "0";
        private string normalZText = "1";
        private bool useNormalVectorInput;

        private double targetRadiusMeters = -1;
        private DVector3 targetNormal;

        private bool parametersValid;
        private bool solutionValid;
        private string resultMsg = null!;   // null!：引擎/Def/存档绑定（N2 可空族家规）

        private double departureDV;
        private double arrivalDV;
        private double totalDV;
        private double transferTimeSeconds;

        // 存储计算中间量用于确认
        private int departureTick;
        private int arrivalTick;
        private DVector3 departurePosSystem;  // 世界坐标
        private DVector3 departureVelSystem;
        private HohmannResult hohmann;        // 纯核结果（2026-10-27）

        private const float ButtonHeight = 30f;
        private const float LabelHeight = 22f;
        private const float FieldWidth = 100f;
        private const float WindowWidth = 420f;
        private const float WindowHeight = 440f;

        public OrbitTransferPlanner(SpaceEntityGroup self, SpaceGameComp gameComp)
        {
            selfGroup = self;
            spaceGame = gameComp;

            forcePause = true;
            closeOnAccept = false;
            closeOnCancel = true;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = true;
            draggable = true;
            resizeable = false;
        }

        public override Vector2 InitialSize => new(WindowWidth, WindowHeight);

        public override void DoWindowContents(Rect inRect)
        {
            if (!WorldGroupAccess.IsCurrent(selfGroup)) { Close(); return; }
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 30f),
                "PFW_TransferTitle".Translate(selfGroup.GroupId));
            Text.Font = GameFont.Small;

            float y = 35f;

            // ── 目标轨道参数输入 ──
            DrawInputRow(ref y, inRect.width, "PFW_Radius".Translate(), ref targetRadiusKmText);

            if (Widgets.ButtonText(new Rect(0f, y, inRect.width, 22f),
                useNormalVectorInput ? "PFW_ToAngles".Translate() : "PFW_ToNormal".Translate()))
            {
                useNormalVectorInput = !useNormalVectorInput;
                InvalidateSolution();
            }
            y += 26f;

            if (useNormalVectorInput)
            {
                DrawInputRow(ref y, inRect.width, "PFW_NormalX".Translate(), ref normalXText);
                DrawInputRow(ref y, inRect.width, "PFW_NormalY".Translate(), ref normalYText);
                DrawInputRow(ref y, inRect.width, "PFW_NormalZ".Translate(), ref normalZText);
            }
            else
            {
                DrawInputRow(ref y, inRect.width, "PFW_Inclination".Translate(), ref inclinationDegText);
                DrawInputRow(ref y, inRect.width, "PFW_Lan".Translate(), ref lanDegText);
            }
            y += 4f;

            var close = new Rect(inRect.width - 134, inRect.height - ButtonHeight, 134, ButtonHeight);
            if (Widgets.ButtonText(close, "PFW_Close".Translate())) { Close(); return; }
            parametersValid = ParseInput();
            if (!parametersValid)
            {
                InvalidateSolution();
                Widgets.Label(new Rect(0f, y, inRect.width, 46), "PFW_InvalidOrbit".Translate());
                return;
            }

            if (Widgets.ButtonText(new Rect(0f, y, inRect.width, ButtonHeight), "PFW_ComputeTransfer".Translate()))
                ComputeHohmannTransfer();
            y += ButtonHeight + 8;
            if (!solutionValid)
            {
                if (!string.IsNullOrEmpty(resultMsg))
                    Widgets.Label(new Rect(0, y, inRect.width, close.y - y), resultMsg);
                return;
            }

            Widgets.Label(new Rect(0, y, inRect.width, 48), "PFW_TransferQuote".Translate(
                departureDV.ToString("F1"), arrivalDV.ToString("F1"), totalDV.ToString("F1")));
            y += 48;
            Widgets.Label(new Rect(0, y, inRect.width, 48), "PFW_TransferDuration".Translate(
                transferTimeSeconds.ToString("F0"), (hohmann.DeltaI * Mathf.Rad2Deg).ToString("F1")));
            if (Widgets.ButtonText(new Rect(0, close.y, close.x - 12, ButtonHeight), "PFW_ConfirmTransfer".Translate()))
                ConfirmTransfer();
        }

        private void InvalidateSolution()
        {
            solutionValid = false;
            resultMsg = "";
        }

        private void DrawInputRow(ref float y, float width, string label, ref string text)
        {
            Widgets.Label(new Rect(0f, y, width - FieldWidth - 10f, LabelHeight), label);
            var updated = Widgets.TextField(new Rect(width - FieldWidth, y, FieldWidth, 22f), text);
            if (updated != text) { text = updated; InvalidateSolution(); }
            y += LabelHeight + 2f;
        }

        private bool ParseInput()
        {
            if (!PlanEditorView.TryNumber(targetRadiusKmText, out double rKm) || rKm <= 0)
                return false;
            targetRadiusMeters = rKm * 1000.0;
            if (!double.IsFinite(targetRadiusMeters)) return false;

            if (useNormalVectorInput)
            {
                if (!PlanEditorView.TryNumber(normalXText, out double nx) ||
                    !PlanEditorView.TryNumber(normalYText, out double ny) ||
                    !PlanEditorView.TryNumber(normalZText, out double nz))
                    return false;
                targetNormal = new DVector3(nx, ny, nz);
                if (!double.IsFinite(targetNormal.sqrMagnitude) || targetNormal.sqrMagnitude < 1e-12) return false;
                targetNormal = targetNormal.normalized;
                return true;
            }
            else
            {
                if (!PlanEditorView.TryNumber(inclinationDegText, out double incDeg) ||
                    !PlanEditorView.TryNumber(lanDegText, out double lanDeg))
                    return false;
                double incRad = incDeg * Mathf.Deg2Rad;
                double lanRad = lanDeg * Mathf.Deg2Rad;
                targetNormal = new DVector3(
                    System.Math.Sin(lanRad) * System.Math.Sin(incRad),
                    -System.Math.Cos(lanRad) * System.Math.Sin(incRad),
                    System.Math.Cos(incRad)
                ).normalized;
                return true;
            }
        }

        /// <summary>
        /// 获取自机当前的世界坐标系位置和速度。
        /// </summary>
        private (DVector3 pos, DVector3 vel) GetCurrentWorldState()
        {
            int nowTick = (int)Math.Round(TimeScaleManager.GetPhysicsTickSafe());

            if (selfGroup.IsCircularOrbit)
            {
                DVector3 pos = selfGroup.GetCircularPositionAtTick(nowTick);
                // 解析速度（当前相位切线），不能裸读 CurrentOrbit.velocity（会停在入轨瞬间）
                return (pos, selfGroup.GetCircularVelocityAtTick(nowTick));
            }

            return (selfGroup.CurrentOrbit.positionSystem.v, selfGroup.CurrentOrbit.velocitySystem.v);
        }

        /// <summary>
        /// 获取中心天体在给定 tick 时的世界坐标偏移和速度。
        /// 地球 = 零；月球 = 月心的位置+速度。
        /// </summary>
        private (DVector3 offset, DVector3 vel) GetCentralBodyOffsetAndVel(int tick)
        {
            int bodyId = selfGroup.CelestialBodyId;
            if (bodyId < 0) return (DVector3.zero, DVector3.zero);
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (mgr == null) return (DVector3.zero, DVector3.zero);
            var body = mgr.GetBodyById(bodyId);
            if (mgr.TryGetCelestialRuntime(out _))
            {
                var predicted = mgr.FrameOffsetForPlanning(bodyId, tick);
                if (!predicted.Success) throw new InvalidOperationException(predicted.Errors[0].Code);
                return predicted.Value;
            }
            if (body == null || body.bodyType == CelestialBodyType.Planet)
                return (DVector3.zero, DVector3.zero);
            return (mgr.GetBodyPositionParent(bodyId, tick), mgr.GetBodyVelocityParent(bodyId, tick));
        }

        /// <summary>
        /// 使用霍曼转移解析公式计算 dV。不依赖 Lambert。
        /// </summary>
        private void ComputeHohmannTransfer()
        {
            solutionValid = false;
            resultMsg = "";

            double mu = spaceGame.GetBodyGM(selfGroup.CelestialBodyId);

            // 获取世界坐标状态，然后转换到中心天体坐标系
            var (r1System, v1System) = GetCurrentWorldState();
            var (bodyOff, bodyVel) = GetCentralBodyOffsetAndVel((int)Math.Round(TimeScaleManager.GetPhysicsTickSafe()));
            DVector3 r1 = r1System - bodyOff;   // 中心天体相对坐标
            DVector3 v1 = v1System - bodyVel;

            // 数学全在纯核（2026-10-27）；本窗口只负责取状态、存字段、显示。
            var res = OrbitPlanner.PlanHohmann(r1, v1, mu, targetRadiusMeters, targetNormal);
            if (!res.Valid) { resultMsg = res.Reason; return; }
            hohmann = res;
            departureDV = System.Math.Abs(res.TanDv1);
            arrivalDV = res.ArrivalDv;
            totalDV = res.TotalDv;
            transferTimeSeconds = res.TransferSeconds;

            departurePosSystem = r1System;      // 世界坐标（供预览）
            departureVelSystem = v1System;
            double physicsTickNow = TimeScaleManager.GetPhysicsTickSafe();
            departureTick = (int)Math.Round(physicsTickNow);
            arrivalTick = departureTick + UnityEngine.Mathf.RoundToInt((float)transferTimeSeconds);

            solutionValid = true;
        }

        private void ConfirmTransfer()
        {
            if (!solutionValid || !WorldGroupAccess.IsCurrent(selfGroup)) { WorldGroupAccess.Reject(); return; }

            // 2026-10-27：走唯一入队口 `OrbitAdapter.TryQueuePlan`；**第二发带转移轨道参考系**——
            // 否则到达刹车会在"点火前轨道"上分解（`PlanNode.refOrbit` 存在的理由）。
            var mgr = CelestialBodyManager.GetCached() ?? Current.Game?.GetComponent<CelestialBodyManager>();
            double nowTick = TimeScaleManager.GetPhysicsTickSafe();
            if (!OrbitAdapter.TryToOrbitView(selfGroup, mgr, nowTick, out OrbitView ovNow))
            {
                Messages.Message("无法获取当前轨道，转移未排入。", MessageTypeDefOf.RejectInput, false);
                return;
            }

            double mu = spaceGame.GetBodyGM(selfGroup.CelestialBodyId);
            DVector3 dv1 = hohmann.Dv1;
            DVector3 dv2 = hohmann.Dv2;
            DVector3 vTransfer = departureVelSystem + dv1;
            OrbitView transferView = OrbitView.FromStateVectors(departurePosSystem, vTransfer, mu,
                departureTick, DVector3.up, spaceGame.GetBodySafeRadius(selfGroup.CelestialBodyId));

            var nodes = new List<PlanNode>
            {
                new PlanNode(dv1, departureTick, PlanOwner.Manual),
                new PlanNode(dv2, arrivalTick, PlanOwner.Manual, 0.0, transferView, true),
            };
            int previewIndex = 0;
            if (!OrbitAdapter.TryQueuePlan(selfGroup, ovNow, nodes, out string queueReason, out _, null,
                m => { m.previewNodePosition = previewIndex++ == 0 ? departurePosSystem : DVector3.zero; return m; }))
            {
                Messages.Message($"转移未排入：{queueReason}", MessageTypeDefOf.RejectInput, false);
                return;
            }

            // 启用轨道保持
            if (selfGroup.CelestialBodyId >= 0)
            {
                selfGroup.EnterOrbitKeeping(new HashSet<int> { selfGroup.CelestialBodyId });
            }

            Log.Message($"[OrbitTransfer] Group {selfGroup.GroupId} Hohmann: r={targetRadiusMeters / 1000.0:F0}km dv1={departureDV:F1} dv2={arrivalDV:F1} total={totalDV:F1} dt={transferTimeSeconds:F0}s");

            Close();
        }
    }
}
