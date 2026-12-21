using System;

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
    /// 纯：只 using System；可在 Pure.Tests 单测。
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

            public Result(DVector3 newOmegaWorld, bool applicable, bool hasTarget, bool fastPath, bool saturated,
                DVector3 demandPrincipal, DVector3 capabilityPrincipal,
                DVector3 desiredControlImpulseBody = default)
            {
                NewOmegaWorld = newOmegaWorld;
                Applicable = applicable;
                HasTarget = hasTarget;
                FastPath = fastPath;
                Saturated = saturated;
                DemandPrincipal = demandPrincipal;
                CapabilityPrincipal = capabilityPrincipal;
                DesiredControlImpulseBody = desiredControlImpulseBody;
            }
        }

        internal static Result Step(in InertiaTensor.InertiaResult inertia, DQuaternion rotation,
            DVector3 currentOmegaWorld, bool hasTarget, DVector3 targetOmegaWorld,
            DVector3 externalTorqueBody, double dtSeconds, float maxAngularRate,
            DVector3 actualSaturationCapabilityBody = default, bool useActualActuatorLimit = false,
            bool applySaturatedControl = true)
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

            if (Within(hReq.x, hCap.x) && Within(hReq.y, hCap.y) && Within(hReq.z, hCap.z))
                return new Result(targetOmegaWorld, true, true, true, false, hReq, hCap);   // 精确快路径

            // B7a：快路径仍按 rated hCap 判定；只有进入饱和分支后，限幅可切换到
            // 实际执行器可用角冲量（轮容量 / RCS 力矩 / 操纵面力矩 × dt）。
            // B8（2026-12-21）：实际执行器容量是**本体系逐轴**口径（设备/柱列都在本体系），
            // 因此先在体轴夹紧再回主轴；旧写法把体轴容量当主轴向量旋转，主轴基与体轴不一致时会夹错轴。
            DVector3 hCtrl;
            DVector3 desiredBody;
            if (useActualActuatorLimit)
            {
                DVector3 hReqBody = BodyFromPrincipal(inertia, hReq);
                DVector3 cb = actualSaturationCapabilityBody;
                desiredBody = new DVector3(Clamp(hReqBody.x, cb.x), Clamp(hReqBody.y, cb.y),
                    Clamp(hReqBody.z, cb.z));
                hCtrl = PrincipalFromBody(inertia, desiredBody);
            }
            else
            {
                hCtrl = new(Clamp(hReq.x, hCap.x), Clamp(hReq.y, hCap.y),
                    Clamp(hReq.z, hCap.z));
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
                desiredBody);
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
