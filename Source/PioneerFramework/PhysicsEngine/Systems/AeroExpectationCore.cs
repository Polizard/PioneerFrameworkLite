using System;

namespace PioneerFramework
{
    /// <summary>
    /// **气动 E_model 失败类别**（2026-12-24；供并行物理步标记与主线程 ECC 日志）。
    /// 判定本身在 <see cref="AeroModelKernel"/>：本枚举只记录"哪一项没成立"。
    /// </summary>
    internal enum AeroModelFailure : byte
    {
        None = 0,
        TableMissing,
        TableStale,
        MassInvalid,
        SoundInvalid,
        MachOutOfRange,
        AtmosphereNoThermo,
        Unknown
    }

    /// <summary>
    /// **E_model 检查输入**（纯）：T2 气动表/几何版本、大气热力学、质量、音速、Mach 与表界。
    /// 任何一项不成立 ⇒ 模型无效（失败，不退回 T1、不默认零气动）。
    /// </summary>
    internal readonly struct AeroModelInput
    {
        public readonly bool HasTable;
        public readonly bool GeometryVersionMatches;
        public readonly bool HasThermodynamics;
        public readonly double MassKg;
        public readonly double SoundSpeedMps;
        public readonly double Mach;
        public readonly double MachMin;
        public readonly double MachMax;

        public AeroModelInput(bool hasTable, bool geometryVersionMatches, bool hasThermodynamics,
            double massKg, double soundSpeedMps, double mach, double machMin, double machMax)
        {
            HasTable = hasTable;
            GeometryVersionMatches = geometryVersionMatches;
            HasThermodynamics = hasThermodynamics;
            MassKg = massKg;
            SoundSpeedMps = soundSpeedMps;
            Mach = mach;
            MachMin = machMin;
            MachMax = machMax;
        }
    }

    /// <summary>
    /// **ECC 气动 E_model 内核**（2026-12-24）。需求/交付按"模型有效性"标量计：
    /// 合法 ⇒ `Full/WithinCapability`（witness=1、residual=0）；
    /// 任一项不成立 ⇒ `Valid=false` + `ModelInvalid`，由 `Ecc.Resolve` 按 `EccContext.Hold`
    /// 映射为 `Exit`（已持有手动/SAS 目标）或 `Reject`（入场/一次性）。
    /// 纯：只 using System；可链入 Pure.Tests。
    /// </summary>
    internal readonly struct AeroModelKernel
        : IEccKernel<AeroModelInput, double, double, double>
    {
        public static bool Valid(in AeroModelInput input, in EccContext ctx, out EccReason why)
        {
            if (!input.HasTable || !input.GeometryVersionMatches || !input.HasThermodynamics
                || !(input.MassKg > 0.0) || !(input.SoundSpeedMps > 0.0)
                || !(input.Mach >= input.MachMin && input.Mach <= input.MachMax))
            {
                why = EccReason.ModelInvalid;
                return false;
            }
            why = EccReason.None;
            return true;
        }

        public static double Demand(in AeroModelInput input, in EccContext ctx) => 1.0;

        public static EccCoverage<double, double> Cover(in AeroModelInput input, in double demand,
            in EccContext ctx)
            => new EccCoverage<double, double>(EccOutcome.Full, EccReason.WithinCapability, demand, 0.0);
    }
}
