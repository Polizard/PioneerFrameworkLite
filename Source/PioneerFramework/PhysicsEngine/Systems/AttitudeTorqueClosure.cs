using System;
using System.Runtime.CompilerServices;

namespace PioneerFramework
{
    /// <summary>
    /// **P0-1 力矩闭环两段模型（纯数学，2026-12-20）**：
    ///
    /// 需求角冲量（主轴系）= `I·(ω_target − ω_current) − τ_ext·dt`；
    /// 能力每主轴 = `h_cap_i = p_i·ω_cap_i`（`ω_cap_i` = def 覆盖 或 `RateForMoment(p_i)`，
    /// 即 `clamp(τ_ref/p_i, 0.2°,30°)`；**不按 dt 缩放**，保持现有设置姿态的手感）。
    ///
    /// · 全程在能力内 ⇒ **快路径**：返回**原目标世界向量**（逐位），不记轮/工质；
    /// · 任一主轴超 ⇒ **饱和段**：`h_ctrl = clamp(h_req, ±h_cap)`，
    ///   `ω_new = ω_current + I⁻¹(h_ctrl + τ_ext·dt)`；请求由调用方保留，下一步重判；
    /// · 无目标 ⇒ 自由响应 `ω_new = ω_current + I⁻¹ τ_ext·dt`（外力矩不得被直接设吞掉）；
    /// · 无惯量数据 ⇒ `Applicable=false`（调用方走既有 no-inertia 运动学路径，不伪造饱和）。
    ///
    /// 单位：ω rad/s（世界/本体系），h N·m·s，p kg·m²，τ N·m，dt s。
    /// 本批 saturated 的控制限幅 = 同一 rated authority（轮/RCS/操纵面控制力矩分配另批）；
    /// 引擎偏心矩由调用方先扣掉轮吸收的部分（见 `WheelDesaturationCore.UnabsorbedTorque`）。
    /// ECC-1（2026-12-21）：目标路径的 `Within` 判定改由纯核心 ECC 判定内核给出
    /// （`Full` = 原快路径，`Partial` = 原饱和分支）；数值公式不变，无目标/无惯量旧路径留在 ECC 外。
    /// 纯：只 using System / System.Runtime.CompilerServices；可在 Pure.Tests 单测。
    /// </summary>
    internal static class AttitudeTorqueClosure
    {
        private const double Eps = 1e-12;

        internal readonly struct Result
        {
            public readonly DVector3 NewOmegaWorld;
            public readonly bool Applicable;
            public readonly bool HasTarget;
            public readonly bool FastPath;
            public readonly bool Saturated;
            public readonly DVector3 DemandPrincipal;
            public readonly DVector3 CapabilityPrincipal;
            /// <summary>B7b：饱和时夹到实际能力后的控制需求（本体系角冲量），供分配器落设备。</summary>
            public readonly DVector3 DesiredControlImpulseBody;
            /// <summary>2026-12-24（ECC 残差账本）：本步需求/交付/残差角冲量模长（N·m·s，主轴系同尺）。
            /// 快路径 = 需求/需求/0；饱和 = 需求/实际夹紧/差；无目标 = 0。</summary>
            public readonly double DemandMagnitude;
            public readonly double DeliveredMagnitude;
            public readonly double ResidualMagnitude;

            public Result(DVector3 newOmegaWorld, bool applicable, bool hasTarget, bool fastPath, bool saturated,
                DVector3 demandPrincipal, DVector3 capabilityPrincipal,
                DVector3 desiredControlImpulseBody = default,
                double demandMagnitude = 0.0, double deliveredMagnitude = 0.0, double residualMagnitude = 0.0)
            {
                NewOmegaWorld = newOmegaWorld;
                Applicable = applicable;
                HasTarget = hasTarget;
                FastPath = fastPath;
                Saturated = saturated;
                DemandPrincipal = demandPrincipal;
                CapabilityPrincipal = capabilityPrincipal;
                DesiredControlImpulseBody = desiredControlImpulseBody;
                DemandMagnitude = demandMagnitude;
                DeliveredMagnitude = deliveredMagnitude;
                ResidualMagnitude = residualMagnitude;
            }
        }

        /// <summary>ECC-1 P0-1 判定输入：本步需求与 rated 能力（主轴系，Step 用原公式同源算出）。</summary>
        private readonly struct EccDecisionInput
        {
            public readonly DVector3 HReqPrincipal;
            public readonly DVector3 HCapPrincipal;

            public EccDecisionInput(DVector3 hReqPrincipal, DVector3 hCapPrincipal)
            {
                HReqPrincipal = hReqPrincipal;
                HCapPrincipal = hCapPrincipal;
            }
        }

        /// <summary>
        /// ECC-1 P0-1 判定内核：`Full` = 原快路径（能力内直接设目标），`Partial` = 原饱和分支。
        /// 需求/能力的数值仍由 `Step` 用原公式算出后喂入（不改数值）；内核只把既有 `Within`
        /// 判定显式化为 ECC 覆盖结果，并给出 rated 能力下已接受的控制角冲量与残差。
        /// 实际执行器限幅与 `DesiredControlImpulseBody` 仍按原分支在 `Step` 中原式计算。
        /// </summary>
        /// <summary>ECC-9：实际执行器快路径门控输入（本体系逐轴）。</summary>
        private readonly struct ActualGateInput
        {
            public readonly DVector3 HReqBody;
            public readonly DVector3 HCapBody;
            public readonly double HCapIsotropicBody;

            public ActualGateInput(DVector3 hReqBody, DVector3 hCapBody, double hCapIsotropicBody = 0.0)
            {
                HReqBody = hReqBody;
                HCapBody = hCapBody;
                HCapIsotropicBody = hCapIsotropicBody;
            }
        }

        /// <summary>
        /// ECC-9：实际执行器能否覆盖快路径需求。Full = 实际也够（保持旧快路径）；
        /// Partial = 实际只能给 witness/残差，必须走饱和分配路径。
        /// </summary>
        private readonly struct ActualGateKernel
            : IEccKernel<ActualGateInput, DVector3, DVector3, DVector3>
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool Valid(in ActualGateInput input, in EccContext ctx, out EccReason why)
            {
                why = EccReason.None;
                return true;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static DVector3 Demand(in ActualGateInput input, in EccContext ctx) => input.HReqBody;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static EccCoverage<DVector3, DVector3> Cover(
                in ActualGateInput input, in DVector3 demand, in EccContext ctx)
            {
                DVector3 cap = input.HCapBody;
                if (WithinActual(demand, cap, input.HCapIsotropicBody))
                    return new EccCoverage<DVector3, DVector3>(EccOutcome.Full, EccReason.WithinCapability,
                        demand, default);
                DVector3 accepted = ClampToActual(demand, cap, input.HCapIsotropicBody);
                DVector3 residual = new(
                    demand.x - accepted.x,
                    demand.y - accepted.y,
                    demand.z - accepted.z);
                return new EccCoverage<DVector3, DVector3>(EccOutcome.Partial, EccReason.PartialCapability,
                    accepted, residual);
            }
        }

        private readonly struct EccDecisionKernel
            : IEccKernel<EccDecisionInput, DVector3, DVector3, DVector3>
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static bool Valid(in EccDecisionInput input, in EccContext ctx, out EccReason why)
            {
                why = EccReason.None;
                return true;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static DVector3 Demand(in EccDecisionInput input, in EccContext ctx)
                => input.HReqPrincipal;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static EccCoverage<DVector3, DVector3> Cover(
                in EccDecisionInput input, in DVector3 demand, in EccContext ctx)
            {
                DVector3 cap = input.HCapPrincipal;
                if (Within(demand.x, cap.x) && Within(demand.y, cap.y) && Within(demand.z, cap.z))
                    return new EccCoverage<DVector3, DVector3>(EccOutcome.Full, EccReason.WithinCapability,
                        demand, default);

                DVector3 accepted = new(Clamp(demand.x, cap.x), Clamp(demand.y, cap.y), Clamp(demand.z, cap.z));
                DVector3 residual = new(
                    demand.x - accepted.x,
                    demand.y - accepted.y,
                    demand.z - accepted.z);
                return new EccCoverage<DVector3, DVector3>(EccOutcome.Partial, EccReason.PartialCapability,
                    accepted, residual);
            }
        }

        internal static Result Step(in InertiaTensor.InertiaResult inertia, DQuaternion rotation,
            DVector3 currentOmegaWorld, bool hasTarget, DVector3 targetOmegaWorld,
            DVector3 externalTorqueBody, double dtSeconds, float maxAngularRate,
            DVector3 actualSaturationCapabilityBody = default, bool useActualActuatorLimit = false,
            bool applySaturatedControl = true, bool useActualForFull = false,
            double actualIsotropicImpulseCapacityBody = 0.0)
        {
            if (!inertia.HasData || !(inertia.p1 > 0.0) || !(inertia.p2 > 0.0) || !(inertia.p3 > 0.0))
                return new Result(hasTarget ? targetOmegaWorld : currentOmegaWorld, false, hasTarget, false, false,
                    DVector3.zero, DVector3.zero);
            if (!hasTarget && externalTorqueBody.sqrMagnitude <= 0.0)
                return new Result(currentOmegaWorld, true, false, false, false, DVector3.zero, DVector3.zero);

            DQuaternion inverse = DQuaternion.Inverse(rotation);
            DVector3 currentP = PrincipalFromBody(inertia, DVector3.Rotate(currentOmegaWorld, inverse));
            DVector3 extP = PrincipalFromBody(inertia, externalTorqueBody);
            DVector3 hExt = extP * dtSeconds;

            double rateCap1 = CapabilityRate(inertia.p1, maxAngularRate);
            double rateCap2 = CapabilityRate(inertia.p2, maxAngularRate);
            double rateCap3 = CapabilityRate(inertia.p3, maxAngularRate);
            DVector3 hCap = new(inertia.p1 * rateCap1, inertia.p2 * rateCap2, inertia.p3 * rateCap3);

            if (!hasTarget)
            {
                // ECC-1 登记：无目标自由积分暂留在 ECC 外（与旧路径逐位一致）。
                DVector3 newP = new(
                    currentP.x + hExt.x / inertia.p1,
                    currentP.y + hExt.y / inertia.p2,
                    currentP.z + hExt.z / inertia.p3);
                return new Result(ToWorld(inertia, rotation, newP), true, false, false, false, DVector3.zero, hCap);
            }

            DVector3 targetP = PrincipalFromBody(inertia, DVector3.Rotate(targetOmegaWorld, inverse));
            DVector3 hReq = new(
                inertia.p1 * (targetP.x - currentP.x) - hExt.x,
                inertia.p2 * (targetP.y - currentP.y) - hExt.y,
                inertia.p3 * (targetP.z - currentP.z) - hExt.z);

            // ECC-1：把原来的 `Within` 快路径判定显式化为纯核心 ECC 判定。
            var decisionInput = new EccDecisionInput(hReq, hCap);
            var ctx = new EccContext(0.0, dtSeconds, false);
            EccCoverage<DVector3, DVector3> coverage =
                Ecc.Resolve<EccDecisionKernel, EccDecisionInput, DVector3, DVector3, DVector3>(
                    in decisionInput, in ctx);
            if (coverage.Outcome != EccOutcome.Full && coverage.Outcome != EccOutcome.Partial)
                throw new InvalidOperationException(
                    "P0-1 ECC decision returned an unexpected outcome: " + coverage.Outcome);

            // ECC-9：有真实执行器快照时，快路径还必须由实际能力覆盖；否则不能直接设目标 ω。
            bool actualGateFailed = false;
            if (coverage.Outcome == EccOutcome.Full && useActualForFull && useActualActuatorLimit)
            {
                DVector3 hReqBody = BodyFromPrincipal(inertia, hReq);
                var gateInput = new ActualGateInput(hReqBody, actualSaturationCapabilityBody,
                    actualIsotropicImpulseCapacityBody);
                EccCoverage<DVector3, DVector3> actualCoverage =
                    Ecc.Resolve<ActualGateKernel, ActualGateInput, DVector3, DVector3, DVector3>(
                        in gateInput, in ctx);
                if (actualCoverage.Outcome != EccOutcome.Full)
                    actualGateFailed = true;
            }
            if (coverage.Outcome == EccOutcome.Full && !actualGateFailed)
                return new Result(targetOmegaWorld, true, true, true, false, hReq, hCap,
                    default, hReq.magnitude, hReq.magnitude, 0.0);   // Full = 精确快路径

            // B7a/ECC-9：rated 内但实际执行器不足时也进入饱和分支；限幅可切换到
            // 实际执行器可用角冲量（轮容量 / RCS 力矩 / 操纵面力矩 × dt）。
            // B8（2026-12-21）：实际执行器容量是**本体系逐轴**口径（设备/柱列都在本体系），
            // 因此先在体轴夹紧再回主轴；旧写法把体轴容量当主轴向量旋转，主轴基与体轴不一致时会夹错轴。
            DVector3 hCtrl;
            DVector3 desiredBody;
            if (useActualActuatorLimit)
            {
                DVector3 hReqBody = BodyFromPrincipal(inertia, hReq);
                DVector3 cb = actualSaturationCapabilityBody;
                desiredBody = ClampToActual(hReqBody, cb, actualIsotropicImpulseCapacityBody);
                hCtrl = PrincipalFromBody(inertia, desiredBody);
            }
            else
            {
                // Partial 见证就是 rated 能力下接受的 h_ctrl；与实际限幅分支数值逐位一致。
                hCtrl = coverage.Witness;
                desiredBody = BodyFromPrincipal(inertia, hCtrl);
            }
            DVector3 newSaturated;
            if (!applySaturatedControl)
            {
                // B7b：饱和控制由操纵面等设备在下一步产生；本步不叠抽象 h_ctrl，只积分外力。
                newSaturated = new(
                    currentP.x + hExt.x / inertia.p1,
                    currentP.y + hExt.y / inertia.p2,
                    currentP.z + hExt.z / inertia.p3);
            }
            else
            {
                newSaturated = new(
                    currentP.x + (hCtrl.x + hExt.x) / inertia.p1,
                    currentP.y + (hCtrl.y + hExt.y) / inertia.p2,
                    currentP.z + (hCtrl.z + hExt.z) / inertia.p3);
            }
            return new Result(ToWorld(inertia, rotation, newSaturated), true, true, false, true, hReq, hCap,
                desiredBody, hReq.magnitude, hCtrl.magnitude, (hReq - hCtrl).magnitude);
        }

        /// <summary>B7c：把即时实际执行器（轮/RCS）角冲量加到姿态结果（本体系角冲量，世界 ω）。</summary>
        internal static DVector3 AddBodyImpulse(in InertiaTensor.InertiaResult inertia, DQuaternion rotation,
            DVector3 omegaWorld, DVector3 bodyImpulse)
        {
            if (!inertia.HasData || !(inertia.p1 > 0.0) || !(inertia.p2 > 0.0) || !(inertia.p3 > 0.0))
                return omegaWorld;
            DQuaternion inverse = DQuaternion.Inverse(rotation);
            DVector3 currentP = PrincipalFromBody(inertia, DVector3.Rotate(omegaWorld, inverse));
            DVector3 impulseP = PrincipalFromBody(inertia, bodyImpulse);
            DVector3 nextP = new(
                currentP.x + impulseP.x / inertia.p1,
                currentP.y + impulseP.y / inertia.p2,
                currentP.z + impulseP.z / inertia.p3);
            return ToWorld(inertia, rotation, nextP);
        }

        private static double CapabilityRate(double moment, float maxAngularRate)
            => maxAngularRate > 0f ? maxAngularRate : InertiaTensor.RateForMoment(moment);

        private static bool Within(double value, double cap)
            => Math.Abs(value) <= cap * (1.0 + Eps) + Eps;

        private static double Clamp(double value, double cap)
            => value > cap ? cap : (value < -cap ? -cap : value);

        /// <summary>2026-12-24：实际能力 = 盒（轮/操纵面）+ 各向同性球（RCS 标量角冲量）。
        /// iso&lt;=0 时退化为原逐轴盒判定（逐位不变）。</summary>
        private static bool WithinActual(in DVector3 demand, in DVector3 box, double iso)
        {
            if (!(iso > 0.0))
                return Within(demand.x, box.x) && Within(demand.y, box.y) && Within(demand.z, box.z);
            double dx = Math.Abs(demand.x) - box.x;
            double dy = Math.Abs(demand.y) - box.y;
            double dz = Math.Abs(demand.z) - box.z;
            if (dx < 0.0) dx = 0.0;
            if (dy < 0.0) dy = 0.0;
            if (dz < 0.0) dz = 0.0;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return dist <= iso * (1.0 + Eps) + Eps;
        }

        /// <summary>盒⊕球最近点投影：先逐轴夹到盒，残余超出球半径时沿残余方向缩到球面。</summary>
        private static DVector3 ClampToActual(in DVector3 demand, in DVector3 box, double iso)
        {
            DVector3 b = new(Clamp(demand.x, box.x), Clamp(demand.y, box.y), Clamp(demand.z, box.z));
            if (!(iso > 0.0)) return b;
            DVector3 d = demand - b;
            double m = d.magnitude;
            if (!(m > iso)) return b;
            return b + d * (iso / m);
        }

        private static DVector3 PrincipalFromBody(in InertiaTensor.InertiaResult r, DVector3 b)
            => new(
                r.r00 * b.x + r.r10 * b.y + r.r20 * b.z,
                r.r01 * b.x + r.r11 * b.y + r.r21 * b.z,
                r.r02 * b.x + r.r12 * b.y + r.r22 * b.z);

        private static DVector3 BodyFromPrincipal(in InertiaTensor.InertiaResult r, DVector3 p)
            => new(
                r.r00 * p.x + r.r01 * p.y + r.r02 * p.z,
                r.r10 * p.x + r.r11 * p.y + r.r12 * p.z,
                r.r20 * p.x + r.r21 * p.y + r.r22 * p.z);

        private static DVector3 ToWorld(in InertiaTensor.InertiaResult r, DQuaternion rotation, DVector3 principal)
            => DVector3.Rotate(BodyFromPrincipal(r, principal), rotation);
    }
}
