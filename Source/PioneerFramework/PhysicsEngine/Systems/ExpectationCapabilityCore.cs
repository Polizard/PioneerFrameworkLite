namespace PioneerFramework
{
    /// <summary>
    /// **ECC 检查结果（2026-12-21，ECC-0 纯核心契约）**：
    /// 每个物理步对当前显式期望做一次检查，结果只能是这四类。
    ///
    /// · <see cref="Full"/>：能力内完整覆盖；入场/一次性与已持有复查由
    ///   <see cref="EccContext.Hold"/> 区分，不另拆结果类型；
    /// · <see cref="Partial"/>：只能覆盖部分能力，见证携带可交付部分，残差显式移交；
    /// · <see cref="Reject"/>：不合法/不可达/无能力，显式拒绝（不提交）；
    /// · <see cref="Exit"/>：已持有期望失效/冲突/撤销，主线程须同刻物化并级联清理。
    ///
    /// 本批只定义契约：不接生产调用点，不新增账本、不引入 `Free` 结果。
    /// </summary>
    internal enum EccOutcome : byte
    {
        Full,
        Partial,
        Reject,
        Exit
    }

    /// <summary>
    /// **ECC 原因（2026-12-21，ECC-0 纯核心契约）**。
    /// 原因只描述检查结论，不代替结果；调用方必须同时看 <see cref="EccOutcome"/>。
    /// </summary>
    internal enum EccReason : byte
    {
        None,
        WithinCapability,
        PartialCapability,
        NoCapability,
        NotAdmissible,
        NotApplicable,
        Invalidated,
        Conflict,
        Cancelled,
        TargetMet,
        ModelInvalid
    }

    /// <summary>
    /// **ECC 步上下文（2026-12-21，ECC-0 纯核心契约）**。
    /// `TickSeconds` / `DtSeconds` 由调用方按物理时钟传入；`Hold` 区分:
    /// `false` = 入场/一次性期望（失败给 `Reject`）；`true` = 已持有复查（失败给 `Exit`）。
    /// 构造器只赋值，不做领域兜底或默认替换。
    /// </summary>
    internal readonly struct EccContext
    {
        public readonly double TickSeconds;
        public readonly double DtSeconds;
        public readonly bool Hold;

        public EccContext(double tickSeconds, double dtSeconds, bool hold)
        {
            TickSeconds = tickSeconds;
            DtSeconds = dtSeconds;
            Hold = hold;
        }
    }

    /// <summary>
    /// **ECC 覆盖结果（2026-12-21，ECC-0 纯核心契约）**。
    /// `Witness` 是检查通过后可提交的具体实现；`Residual` 是只能部分覆盖时显式移交的残差。
    /// `Reject/Exit` 的见证/残差是结构上的空槽（`default`），不是把失败掩盖成可交付结果；
    /// 调用方必须先看 <see cref="Outcome"/>，不得把空槽当作可用见证。
    /// </summary>
    internal readonly struct EccCoverage<TWitness, TResidual>
    {
        public readonly EccOutcome Outcome;
        public readonly EccReason Reason;
        public readonly TWitness Witness;
        public readonly TResidual Residual;

        public EccCoverage(EccOutcome outcome, EccReason reason, TWitness witness, TResidual residual)
        {
            Outcome = outcome;
            Reason = reason;
            Witness = witness;
            Residual = residual;
        }
    }

    /// <summary>
    /// **ECC 领域内核契约（2026-12-21，ECC-0）**。
    /// 由各领域以值类型实现静态方法：本步是否合法、需求是什么、能力覆盖多少。
    /// 内核是纯判定；提交、物化、记账、日志与级联清理由主线程按领域政策完成。
    /// </summary>
    internal interface IEccKernel<TInput, TDemand, TWitness, TResidual>
        where TInput : struct
        where TDemand : struct
    {
        /// <summary>检查期望的前提/许可是否成立；原因供 <see cref="Ecc.Resolve"/> 原样带回。</summary>
        static abstract bool Valid(in TInput input, in EccContext ctx, out EccReason why);

        /// <summary>把当前期望换算为能力坐标下的需求；只在 <see cref="Valid"/> 为 true 后调用。</summary>
        static abstract TDemand Demand(in TInput input, in EccContext ctx);

        /// <summary>用同源能力覆盖需求，返回结果/原因/见证/残差；只在 <see cref="Valid"/> 为 true 后调用。</summary>
        static abstract EccCoverage<TWitness, TResidual> Cover(
            in TInput input, in TDemand demand, in EccContext ctx);
    }

    /// <summary>
    /// **ECC 唯一纯核心入口（2026-12-21，ECC-0）**。
    /// 先做许可/前提检查；不合法时按 `Hold` 映射为 `Exit`（已持有）或 `Reject`（入场/一次性），
    /// 且绝不调用 `Demand/Cover`。合法时依次调用一次 `Demand` 与 `Cover`，并原样返回领域结果。
    /// 这里不写状态、不记账、不写日志、不查 Def、不做默认回退。
    /// </summary>
    internal static class Ecc
    {
        internal static EccCoverage<TWitness, TResidual> Resolve<Kernel, TInput, TDemand, TWitness, TResidual>(
            in TInput input, in EccContext ctx)
            where Kernel : struct, IEccKernel<TInput, TDemand, TWitness, TResidual>
            where TInput : struct
            where TDemand : struct
        {
            if (!Kernel.Valid(in input, in ctx, out EccReason why))
                return new EccCoverage<TWitness, TResidual>(
                    ctx.Hold ? EccOutcome.Exit : EccOutcome.Reject, why, default, default);

            TDemand demand = Kernel.Demand(in input, in ctx);
            return Kernel.Cover(in input, in demand, in ctx);
        }
    }
}
