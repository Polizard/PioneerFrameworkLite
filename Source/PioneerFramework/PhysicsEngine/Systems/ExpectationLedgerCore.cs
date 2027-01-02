using System;

namespace PioneerFramework
{
    /// <summary>
    /// **ECC-5 单条期望检查样本**（2026-12-21）：结果/原因 + 需求/交付/残差 + 物理 tick。
    /// 只作观测记录，不参与判定，不改变 Outcome/Residual 的语义。
    /// </summary>
    internal readonly struct ExpectationSample
    {
        public readonly double TickSeconds;
        public readonly EccOutcome Outcome;
        public readonly EccReason Reason;
        public readonly double Demand;
        public readonly double Delivered;
        public readonly double Residual;

        public ExpectationSample(double tickSeconds, EccOutcome outcome, EccReason reason,
            double demand, double delivered, double residual)
        {
            TickSeconds = tickSeconds;
            Outcome = outcome;
            Reason = reason;
            Demand = demand;
            Delivered = delivered;
            Residual = residual;
        }
    }

    /// <summary>
    /// **ECC-5 期望/交付/残差与终端指标账本**（2026-12-21，纯核心）。
    ///
    /// · 只做 O(1) 累计，无分配、无日志、无判定修改；
    /// · 主线程记账（并行区只读判定，不写共享账本）；
    /// · 生产调用点由 `PerfProbe.Enabled` 门控，默认关闭时零写入；
    /// · 终端误差/Δv 超支/修正次数/切换跳变由调用方按既有口径喂入；账本不设阈值、不改验收结论。
    /// </summary>
    internal sealed class ExpectationLedger
    {
        public long Samples { get; private set; }
        public long FullCount { get; private set; }
        public long PartialCount { get; private set; }
        public long RejectCount { get; private set; }
        public long ExitCount { get; private set; }

        public double DemandTotal { get; private set; }
        public double DeliveredTotal { get; private set; }
        public double ResidualTotal { get; private set; }
        public double ResidualMax { get; private set; }

        public long GoalsMet { get; private set; }
        public long GoalsMissed { get; private set; }
        public double TerminalErrorMax { get; private set; }
        public double TerminalRelativeSpeedMax { get; private set; }

        public double DeltaVOverspendTotal { get; private set; }
        public double DeltaVOverspendMax { get; private set; }
        public long Corrections { get; private set; }
        public long Switches { get; private set; }
        public double SwitchJumpMax { get; private set; }

        public void RecordExpectation(in ExpectationSample sample)
        {
            Samples++;
            switch (sample.Outcome)
            {
                case EccOutcome.Full: FullCount++; break;
                case EccOutcome.Partial: PartialCount++; break;
                case EccOutcome.Reject: RejectCount++; break;
                case EccOutcome.Exit: ExitCount++; break;
            }

            DemandTotal += sample.Demand;
            DeliveredTotal += sample.Delivered;
            ResidualTotal += sample.Residual;
            if (sample.Residual > ResidualMax) ResidualMax = sample.Residual;
        }

        public void RecordGoal(bool met)
        {
            if (met) GoalsMet++;
            else GoalsMissed++;
        }

        public void RecordTerminal(double distanceErrorMeters, double relativeSpeedMps, bool met)
        {
            if (distanceErrorMeters > TerminalErrorMax) TerminalErrorMax = distanceErrorMeters;
            if (relativeSpeedMps > TerminalRelativeSpeedMax) TerminalRelativeSpeedMax = relativeSpeedMps;
            RecordGoal(met);
        }

        /// <summary>Δv 超支 = max(0, 实际交付 − 命令量)；欠交付不记作超支。</summary>
        public void RecordDeltaV(double commandedDv, double deliveredDv)
        {
            double overspend = deliveredDv - commandedDv;
            if (overspend <= 0.0) return;
            DeltaVOverspendTotal += overspend;
            if (overspend > DeltaVOverspendMax) DeltaVOverspendMax = overspend;
        }

        public void RecordCorrection() => Corrections++;

        public void RecordSwitch(double jumpMeters)
        {
            Switches++;
            if (jumpMeters > SwitchJumpMax) SwitchJumpMax = jumpMeters;
        }
    }
}
