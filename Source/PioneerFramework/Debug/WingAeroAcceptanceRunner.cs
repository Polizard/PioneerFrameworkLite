using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **B2a 翼面气动核心·游戏内一键自检**（2026-12-20）：纯表，不依赖场景/船。
    /// 线性翼型 → WingElement → T2 解耦表：升力/阻力/俯仰力矩/迎角符号/越界失败。
    /// 点击后在日志打 `[B2a翼面]` PASS/FAIL 结论。
    /// </summary>
    public static class WingAeroAcceptanceRunner
    {
        private static int pass, fail;
        public static int LastPass { get; private set; }
        public static int LastFail { get; private set; }

        private static AeroAirfoilTable Airfoil(double alphaLimit = 180.0)
        {
            var slices = new List<AeroAirfoilSlice>();
            foreach (double mach in new[] { 0.0, 0.5, 1.0, 2.0, 5.0 })
            {
                var alphas = new List<double>();
                var cls = new List<double>();
                var cds = new List<double>();
                for (double a = -alphaLimit; a <= alphaLimit + 1e-9; a += 10.0)
                {
                    alphas.Add(a);
                    cls.Add(0.1 * a);
                    cds.Add(0.02);
                }
                slices.Add(new AeroAirfoilSlice(mach, 0.0, alphas.ToArray(), cls.ToArray(), cds.ToArray()));
            }
            if (!AeroAirfoilTable.TryBuild(slices, out var table) || table == null)
                throw new InvalidOperationException("test airfoil build failed");
            return table;
        }

        public static void Run()
        {
            pass = fail = 0;
            var airfoil = Airfoil();
            var wing = new AeroWingElement(new DVector3(0, 1, 0), DVector3.right, DVector3.forward, DVector3.up,
                10.0, 10.0, airfoil);
            if (!GroupAeroTable.TryBuild(Array.Empty<AeroBoxElement>(), new[] { wing }, 1, out var table) ||
                table == null)
            {
                Check(false, "翼面表烘焙", "TryBuild 失败");
                Finish();
                return;
            }

            Check(Math.Abs(table.LiftAlphaValue(5, 0) - 10.0) < 1e-9, "α_local=+10° 升力 L/q",
                $"{table.LiftAlphaValue(5, 0):F6}（期望 10）");
            Check(Math.Abs(table.DragAlphaValue(5, 0) - 0.2) < 1e-9, "α_local=+10° 阻力 D/q",
                $"{table.DragAlphaValue(5, 0):F6}（期望 0.2）");
            Check(table.LongMomentXValue(5, 0) > 0.0, "翼在 +Y 的俯仰力矩",
                $"{table.LongMomentXValue(5, 0):F4}（期望 >0）");
            Check(table.LiftAlphaValue(7, 0) < 0.0, "体轴 α=+10° ⇒ 负升力",
                $"{table.LiftAlphaValue(7, 0):F4}（期望 <0）");

            double aRad = -10.0 * Math.PI / 180.0;
            var v = new DVector3(0, 50 * Math.Sin(aRad), 50 * Math.Cos(aRad));
            bool evaluated = table.TryEvaluate(v, DQuaternion.identity, 1.2, 340, 1000, 0, DVector3.zero,
                out var accel, out var torque);
            Check(evaluated && accel.y > 0.0, "真实大气评估升力向上",
                evaluated ? $"a=({accel.x:F3},{accel.y:F3},{accel.z:F3})" : "TryEvaluate 失败");
            Check(evaluated && torque.x > 0.0, "评估力矩 +X",
                evaluated ? $"τ=({torque.x:F2},{torque.y:F2},{torque.z:F2})" : "TryEvaluate 失败");

            // 翼型只覆盖 α±10° ⇒ T2 表 α 网格越界，必须失败（不默认/不外推）。
            try
            {
                var tinyAirfoil = Airfoil(10.0);
                var tinyWing = new AeroWingElement(new DVector3(0, 1, 0), DVector3.right, DVector3.forward,
                    DVector3.up, 10.0, 10.0, tinyAirfoil);
                bool tinyOk = GroupAeroTable.TryBuild(Array.Empty<AeroBoxElement>(), new[] { tinyWing }, 1,
                    out _);
                Check(!tinyOk, "翼型 α 越界 ⇒ 表失败（不默认/不外推）", tinyOk ? "错误地成功了" : "正确失败");
            }
            catch (Exception e)
            {
                Check(false, "翼型 α 越界检查", e.GetType().Name + ": " + e.Message);
            }

            Finish();
        }

        private static void Check(bool ok, string what, string detail = "")
        {
            if (ok) pass++; else fail++;
            Log.Message($"[B2a翼面] {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? "：" + detail : "")}");
        }

        private static void Finish()
        {
            LastPass = pass; LastFail = fail;
            Log.Message($"[B2a翼面] 结论：{(fail == 0 ? "PASS" : "FAIL")}（PASS={pass} FAIL={fail}）");
        }
    }
}
