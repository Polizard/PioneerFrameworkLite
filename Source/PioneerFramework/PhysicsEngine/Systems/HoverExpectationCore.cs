using System;

namespace PioneerFramework
{
    /// <summary>
    /// **ECC-2 解析悬浮输入（2026-12-21，纯核心）**：
    /// 只读值类型，承载 CanHover 共用的许可输入与工时计费所需的 m/g/ve/余额。
    /// 并行区只读；不得在这里写状态、查 Def 或写日志。
    /// </summary>
    internal readonly struct AnalyticHoverInput
    {
        public readonly bool HasBody;
        public readonly bool AboveSurface;
        public readonly bool TransferActive;
        public readonly bool CombatActionActive;
        public readonly float FullVectorVe;
        public readonly double MassKg;
        public readonly double GravityMagnitude;
        /// <summary>本步实际可用/已扣的全矢量工质余额（kg）；只由主线程结算口给。</summary>
        public readonly double CapabilityPropellantKg;

        public AnalyticHoverInput(bool hasBody, bool aboveSurface, bool transferActive, bool combatActionActive,
            float fullVectorVe, double massKg, double gravityMagnitude, double capabilityPropellantKg)
        {
            HasBody = hasBody;
            AboveSurface = aboveSurface;
            TransferActive = transferActive;
            CombatActionActive = combatActionActive;
            FullVectorVe = fullVectorVe;
            MassKg = massKg;
            GravityMagnitude = gravityMagnitude;
            CapabilityPropellantKg = capabilityPropellantKg;
        }
    }

    /// <summary>解析悬浮的每步需求：工质质量（kg）与等效质量流率（kg/s）。</summary>
    internal readonly struct AnalyticHoverDemand
    {
        public readonly double PropellantMassKg;
        public readonly double PropellantRateKgPerSec;

        public AnalyticHoverDemand(double propellantMassKg, double propellantRateKgPerSec)
        {
            PropellantMassKg = propellantMassKg;
            PropellantRateKgPerSec = propellantRateKgPerSec;
        }
    }

    /// <summary>解析悬浮的见证：本步实际可记入的工质质量与需求速率。</summary>
    internal readonly struct AnalyticHoverWitness
    {
        public readonly double PropellantMassKg;
        public readonly double PropellantRateKgPerSec;

        public AnalyticHoverWitness(double propellantMassKg, double propellantRateKgPerSec)
        {
            PropellantMassKg = propellantMassKg;
            PropellantRateKgPerSec = propellantRateKgPerSec;
        }
    }

    /// <summary>
    /// **解析悬浮可用性唯一判据（ECC-2）**：
    /// `Validate` 与 `CanHover` 共用；`PermissionValid` 是并行区用的许可子集
    /// （能力/工质结算在主线程 ApplyHover）。两档语义：
    /// · 物理档（analytic=false）无全矢量网 ⇒ 仍放行并给 NoCapability 原因（保留既有提醒）；
    /// · 解析档无全矢量网 ⇒ 拒绝（NoCapability）。
    /// </summary>
    internal static class HoverExpectation
    {
        internal static bool Validate(in AnalyticHoverInput input, bool analytic, out EccReason why)
        {
            if (!PermissionCore(in input, analytic, out why)) return false;
            if (!(input.FullVectorVe > 0f))
            {
                why = EccReason.NoCapability;
                return !analytic;
            }
            why = EccReason.None;
            return true;
        }

        /// <summary>并行档位判定：只查许可（天体/地表/搬运/交战），不查能力余额。</summary>
        internal static bool PermissionValid(in AnalyticHoverInput input, out EccReason why)
            => PermissionCore(in input, analytic: true, out why);

        private static bool PermissionCore(in AnalyticHoverInput input, bool analytic, out EccReason why)
        {
            if (!input.HasBody)
            {
                why = EccReason.NotApplicable;
                return false;
            }
            if (!input.AboveSurface)
            {
                why = EccReason.Invalidated;
                return false;
            }
            if (input.TransferActive)
            {
                why = EccReason.Conflict;
                return false;
            }
            if (analytic && input.CombatActionActive)
            {
                why = EccReason.NotAdmissible;
                return false;
            }
            why = EccReason.None;
            return true;
        }
    }

    /// <summary>
    /// **ECC-2 解析悬浮内核**：`Valid` 与 `CanHover` 同源；`Demand = m·g·dt/ve`；
    /// `Cover` 以本步实际扣得工质作为能力，足额 ⇒ Full，部分 ⇒ Partial（残差显式），
    /// 无余额/需求无效 ⇒ Exit（持有中）或 Reject（入场）。
    /// </summary>
    internal readonly struct AnalyticHoverKernel
        : IEccKernel<AnalyticHoverInput, AnalyticHoverDemand, AnalyticHoverWitness, double>
    {
        public static bool Valid(in AnalyticHoverInput input, in EccContext ctx, out EccReason why)
            => HoverExpectation.Validate(in input, analytic: true, out why);

        public static AnalyticHoverDemand Demand(in AnalyticHoverInput input, in EccContext ctx)
        {
            // 与既有解析档计费同序：dv = g*dt，再 m*dv/ve；速率按 m*g/ve。
            double dv = input.GravityMagnitude > 0.0 && ctx.DtSeconds > 0.0
                ? input.GravityMagnitude * ctx.DtSeconds
                : 0.0;
            double mass = dv > 0.0 ? input.MassKg * dv / input.FullVectorVe : 0.0;
            double rate = input.GravityMagnitude > 0.0
                ? input.MassKg * input.GravityMagnitude / input.FullVectorVe
                : 0.0;
            return new AnalyticHoverDemand(mass, rate);
        }

        public static EccCoverage<AnalyticHoverWitness, double> Cover(
            in AnalyticHoverInput input, in AnalyticHoverDemand demand, in EccContext ctx)
        {
            double need = demand.PropellantMassKg;
            if (!(need > 0.0))
            {
                EccOutcome invalid = ctx.Hold ? EccOutcome.Exit : EccOutcome.Reject;
                return new EccCoverage<AnalyticHoverWitness, double>(
                    invalid, EccReason.ModelInvalid, default, need);
            }

            double have = input.CapabilityPropellantKg;
            // 吸收 ConsumeGroupPropellant 返回 float 的舍入；不是把缺口抹成成功。
            double tolerance = 1e-6 * Math.Max(need, 1.0);
            if (have + tolerance >= need)
            {
                var witness = new AnalyticHoverWitness(need, demand.PropellantRateKgPerSec);
                return new EccCoverage<AnalyticHoverWitness, double>(
                    EccOutcome.Full, EccReason.WithinCapability, witness, 0.0);
            }

            if (have > 0.0)
            {
                var witness = new AnalyticHoverWitness(have, demand.PropellantRateKgPerSec);
                return new EccCoverage<AnalyticHoverWitness, double>(
                    EccOutcome.Partial, EccReason.PartialCapability, witness, need - have);
            }

            EccOutcome noCapability = ctx.Hold ? EccOutcome.Exit : EccOutcome.Reject;
            return new EccCoverage<AnalyticHoverWitness, double>(
                noCapability, EccReason.NoCapability, default, need);
        }
    }
}
