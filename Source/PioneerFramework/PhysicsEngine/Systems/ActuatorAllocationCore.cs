using System;

namespace PioneerFramework
{
    /// <summary>
    /// **P0-1 执行器精确分配纯核**（2026-12-21，批 B8）。
    ///
    /// 三条口径（均只做本体系向量/标量算术，无 Verse/Unity 依赖，可在 Pure.Tests 直测）：
    /// 1. **轮精确方向余量**：单轮（角动量 h、容量 C）沿单位方向 u 能施加的最大角冲量
    ///    α(u) = h·u + sqrt(C² − |h|² + (h·u)²)；不再是保守标量 `C − |h|`（那只在 u∥h 时紧）。
    ///    多轮按 α_i 比例分配（总份额 = min(|d|, Σα_i)），逐轮写入 allocation。
    /// 2. **RCS 具体喷口**：每喷口给出单位推力力矩 τ_i = r_i × dir_i（N·m / N）、本步最大比冲量
    ///    `ve·ṁ·dt` 与所属工质组；按“每 kg 工质减少残余的角冲量”贪心选喷口（确定性、非负、受
    ///    喷口上限/组内可用工质限制）；工质按组记账 → 燃料不足时自动落到其它组/其它喷口。
    /// 3. **操纵面耦合分配**：三通道效能列可能非正交（如 Yaw 面同时带滚转力矩）；
    ///    在盒约束 u∈[-1,1]^3 下解 min |b − C·u|²（b = 需求/dt），枚举 3^3 个活跃集取精确最小。
    ///
    /// 所有数组长度只读、不分配、不改调用方输入（分配输出元组返回）。
    /// </summary>
    internal static class ActuatorAllocationCore
    {
        private const double Eps = 1e-15;

        /// <summary>轮沿单位方向 u 的最大可用角冲量（N·m·s）。容量≤0 ⇒ 0；|h|&gt;C 视为数值/数据异常按 0 处理？</summary>
        internal static double WheelDirectionalHeadroom(double capacity, in DVector3 momentum, in DVector3 unitDirection)
        {
            if (!(capacity > 0.0)) return 0.0;
            double h2 = momentum.sqrMagnitude;
            double c2 = capacity * capacity;
            double dot = DVector3.Dot(momentum, unitDirection);
            double disc = c2 - h2 + dot * dot;
            if (!(disc >= 0.0) || double.IsNaN(disc)) return 0.0;
            double alpha = dot + Math.Sqrt(disc);
            return alpha > 0.0 ? alpha : 0.0;
        }

        /// <summary>
        /// 每轴正方向的**上界包络**（用于饱和闸门的逐轴上限；不代替精确方向分配）：
        /// 单轮沿 ±e_j 的最大角冲量 = |h_j| + sqrt(C² − |h|² + h_j²)。
        /// </summary>
        internal static DVector3 WheelAxisUpperEnvelope(double capacity, in DVector3 momentum)
        {
            if (!(capacity > 0.0)) return DVector3.zero;
            double c2 = capacity * capacity;
            double h2 = momentum.sqrMagnitude;
            double baseDisc = c2 - h2;
            if (baseDisc < 0.0) baseDisc = 0.0;
            double ex = Math.Abs(momentum.x) + Math.Sqrt(baseDisc + momentum.x * momentum.x);
            double ey = Math.Abs(momentum.y) + Math.Sqrt(baseDisc + momentum.y * momentum.y);
            double ez = Math.Abs(momentum.z) + Math.Sqrt(baseDisc + momentum.z * momentum.z);
            return new DVector3(ex, ey, ez);
        }

        /// <summary>
        /// 多轮分配：沿需求方向 u 取各轮 α_i，按 α_i 比例分摊 min(|d|, Σα_i)。返回施加总角冲量。
        /// allocations[0..count) 清零后写入逐轮角冲量（长度必须 ≥ count）。
        /// </summary>
        internal static DVector3 AllocateWheels(in DVector3 desired, double[] capacities, DVector3[] momenta,
            DVector3[] allocations, int count)
        {
            for (int i = 0; i < count; i++) allocations[i] = DVector3.zero;
            double mag = desired.magnitude;
            if (!(mag > Eps) || count <= 0) return DVector3.zero;
            DVector3 u = desired / mag;
            double totalHeadroom = 0.0;
            // 两遍：先求总余量，再按比例写（不分配临时数组；逐轮重算 α 只多做几次算术）。
            for (int i = 0; i < count; i++)
                totalHeadroom += WheelDirectionalHeadroom(capacities[i], momenta[i], u);
            if (!(totalHeadroom > Eps)) return DVector3.zero;
            double take = Math.Min(mag, totalHeadroom);
            DVector3 total = DVector3.zero;
            for (int i = 0; i < count; i++)
            {
                double alpha = WheelDirectionalHeadroom(capacities[i], momenta[i], u);
                if (!(alpha > 0.0)) continue;
                DVector3 ai = u * (take * (alpha / totalHeadroom));
                allocations[i] = ai;
                total += ai;
            }
            return total;
        }

        /// <summary>
        /// RCS 喷口分配（确定性贪心：每轮选“每 kg 工质带来的残余平方减少最大”的喷口）。
        /// 只向能减小残余的方向出力（dot(remaining, τ_i) &gt; 0）；受喷口最大比冲、
        /// 所属工质组剩余工质限制；工质组按 fuelAvailableKg − fuelUsedKg 记账。
        /// 返回总施加角冲量；fuelUsedKg 累加本次消耗（调用方先清零）。
        /// </summary>
        internal static DVector3 AllocateRcsNozzles(in DVector3 desired, int count,
            DVector3[] torquePerNewton, double[] maxImpulse, double[] exhaustVelocity,
            int[] fuelGroup, double[] fuelAvailableKg, double[] fuelUsedKg, double[] usedImpulse)
        {
            for (int i = 0; i < count; i++) usedImpulse[i] = 0.0;
            DVector3 remaining = desired;
            DVector3 total = DVector3.zero;
            if (count <= 0 || !(desired.sqrMagnitude > Eps)) return total;

            int fuelGroups = fuelUsedKg.Length;
            for (int g = 0; g < fuelGroups; g++) fuelUsedKg[g] = 0.0;

            for (int guard = 0; guard <= count; guard++)
            {
                if (!(remaining.sqrMagnitude > Eps)) break;
                int best = -1;
                double bestScore = 0.0;
                double bestImpulse = 0.0;
                for (int i = 0; i < count; i++)
                {
                    double ve = exhaustVelocity[i];
                    if (!(ve > 0.0)) continue;
                    double leftImpulse = maxImpulse[i] - usedImpulse[i];
                    if (!(leftImpulse > Eps)) continue;
                    int grp = fuelGroup[i];
                    if (grp < 0 || grp >= fuelGroups) continue;
                    double fuelLeft = fuelAvailableKg[grp] - fuelUsedKg[grp];
                    if (!(fuelLeft > 0.0)) continue;
                    DVector3 tau = torquePerNewton[i];
                    double tau2 = tau.sqrMagnitude;
                    if (!(tau2 > Eps)) continue;
                    double along = DVector3.Dot(remaining, tau);
                    if (!(along > 0.0)) continue;
                    double tOpt = along / tau2;
                    double tMax = Math.Min(leftImpulse, fuelLeft * ve);
                    double t = Math.Min(tOpt, tMax);
                    if (!(t > Eps)) continue;
                    double improvement = 2.0 * t * along - t * t * tau2;
                    if (!(improvement > 0.0)) continue;
                    double fuel = t / ve;
                    double score = improvement / fuel;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = i;
                        bestImpulse = t;
                    }
                }
                if (best < 0) break;
                int bg = fuelGroup[best];
                usedImpulse[best] += bestImpulse;
                fuelUsedKg[bg] += bestImpulse / exhaustVelocity[best];
                DVector3 contribution = torquePerNewton[best] * bestImpulse;
                total += contribution;
                remaining -= contribution;
            }
            return total;
        }

        /// <summary>
        /// 操纵面三通道盒约束最小二乘：min |b − C·u|²，b = desired/dt，C = [cp cr cy]，u∈[-1,1]^3。
        /// 枚举 27 个活跃集（每变量：自由 / +1 / −1），自由块奇异则跳过；取目标最小（并列取枚举序先者）。
        /// dt≤0 或需求为 0 ⇒ command=0、applied=0。返回 applied = dt·C·u（本体系角冲量）。
        /// </summary>
        internal static DVector3 AllocateSurfaceChannels(in DVector3 desiredImpulse, in DVector3 colPitch,
            in DVector3 colRoll, in DVector3 colYaw, double dtSeconds, out DVector3 command)
        {
            command = DVector3.zero;
            if (!(dtSeconds > 0.0) || !(desiredImpulse.sqrMagnitude > Eps)) return DVector3.zero;
            DVector3 b = desiredImpulse / dtSeconds;

            // G = CᵀC（对称 3×3）、rhs = Cᵀb。
            double g00 = DVector3.Dot(colPitch, colPitch);
            double g01 = DVector3.Dot(colPitch, colRoll);
            double g02 = DVector3.Dot(colPitch, colYaw);
            double g11 = DVector3.Dot(colRoll, colRoll);
            double g12 = DVector3.Dot(colRoll, colYaw);
            double g22 = DVector3.Dot(colYaw, colYaw);
            double r0 = DVector3.Dot(colPitch, b);
            double r1 = DVector3.Dot(colRoll, b);
            double r2 = DVector3.Dot(colYaw, b);

            double G(int i, int j)
            {
                int lo = i < j ? i : j;
                int hi = i < j ? j : i;
                return lo == 0 ? (hi == 0 ? g00 : hi == 1 ? g01 : g02)
                    : lo == 1 ? (hi == 1 ? g11 : g12) : g22;
            }

            double bestCost = double.PositiveInfinity;
            double bestNorm2 = double.PositiveInfinity;
            DVector3 bestU = DVector3.zero;
            Span<double> u = stackalloc double[3];
            Span<int> status = stackalloc int[3];
            Span<int> freeIdx = stackalloc int[3];
            Span<double> a = stackalloc double[12];

            for (int mask = 0; mask < 27; mask++)
            {
                int m = mask;
                int freeCount = 0;
                for (int i = 0; i < 3; i++)
                {
                    int st = m % 3;
                    m /= 3;
                    // 零列对目标无贡献：固定为 0（不参与自由/边界枚举，避免退化解取 ±1）。
                    if (G(i, i) <= 1e-18) st = 3;
                    status[i] = st;
                    if (st == 0) freeIdx[freeCount++] = i;
                }

                // 自由块：A x = rhs − G_fa·u_a（RHS 放第 freeCount 列）。
                for (int fi = 0; fi < freeCount; fi++)
                {
                    int i = freeIdx[fi];
                    double sum = i == 0 ? r0 : i == 1 ? r1 : r2;
                    for (int j = 0; j < 3; j++)
                    {
                        if (status[j] == 0 || status[j] == 3) continue;
                        double uj = status[j] == 1 ? 1.0 : -1.0;
                        sum -= G(i, j) * uj;
                    }
                    a[fi * 4 + freeCount] = sum;
                    for (int fj = 0; fj < freeCount; fj++)
                        a[fi * 4 + fj] = G(freeIdx[fi], freeIdx[fj]);
                }

                bool solvable = true;
                for (int fi = 0; fi < freeCount; fi++)
                {
                    int pivot = -1;
                    double bestAbs = 1e-12;
                    for (int r = fi; r < freeCount; r++)
                    {
                        double v = Math.Abs(a[r * 4 + fi]);
                        if (v > bestAbs) { bestAbs = v; pivot = r; }
                    }
                    if (pivot < 0) { solvable = false; break; }
                    if (pivot != fi)
                    {
                        for (int c = fi; c <= freeCount; c++)
                        {
                            double t = a[fi * 4 + c];
                            a[fi * 4 + c] = a[pivot * 4 + c];
                            a[pivot * 4 + c] = t;
                        }
                    }
                    double diag = a[fi * 4 + fi];
                    for (int r = fi + 1; r < freeCount; r++)
                    {
                        double factor = a[r * 4 + fi] / diag;
                        if (factor == 0.0) continue;
                        for (int c = fi; c <= freeCount; c++)
                            a[r * 4 + c] -= factor * a[fi * 4 + c];
                    }
                }
                if (!solvable) continue;

                for (int i = 0; i < 3; i++)
                    u[i] = status[i] == 1 ? 1.0 : status[i] == 2 ? -1.0 : 0.0;
                for (int fi = freeCount - 1; fi >= 0; fi--)
                {
                    double sum = a[fi * 4 + freeCount];
                    for (int fj = fi + 1; fj < freeCount; fj++)
                        sum -= a[fi * 4 + fj] * u[freeIdx[fj]];
                    u[freeIdx[fi]] = sum / a[fi * 4 + fi];
                }

                bool feasible = true;
                for (int i = 0; i < 3; i++)
                {
                    if (status[i] != 0) continue;
                    if (u[i] < -1.0 - 1e-12 || u[i] > 1.0 + 1e-12) { feasible = false; break; }
                    if (u[i] > 1.0) u[i] = 1.0;
                    else if (u[i] < -1.0) u[i] = -1.0;
                }
                if (!feasible) continue;

                // |b − C·u|² = |b|² − 2uᵀr + uᵀGu（|b|² 是常数，保留绝对值便于诊断）。
                double uTr = u[0] * r0 + u[1] * r1 + u[2] * r2;
                double quad = g00 * u[0] * u[0] + g11 * u[1] * u[1] + g22 * u[2] * u[2]
                    + 2.0 * (g01 * u[0] * u[1] + g02 * u[0] * u[2] + g12 * u[1] * u[2]);
                double cost = b.sqrMagnitude - 2.0 * uTr + quad;
                // 目标 = |b − C u|²，常数 |b|² 不影响 argmin；比较时保留绝对值便于诊断。
                double norm2 = u[0] * u[0] + u[1] * u[1] + u[2] * u[2];
                double tol = 1e-12 * Math.Max(1.0, Math.Abs(bestCost));
                if (cost < bestCost - tol || (Math.Abs(cost - bestCost) <= tol && norm2 < bestNorm2))
                {
                    bestCost = cost;
                    bestNorm2 = norm2;
                    bestU = new DVector3(u[0], u[1], u[2]);
                }
            }

            command = bestU;
            return (colPitch * bestU.x + colRoll * bestU.y + colYaw * bestU.z) * dtSeconds;
        }
    }
}
