using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **B2b1 操纵面/飞行控制核心·游戏内一键自检**（2026-12-20）：纯表，不建船。
    /// 控制面 clDeflect、归一化通道导数、速率、偏转后升力/力矩。
    /// </summary>
    public static class FlightControlAcceptanceRunner
    {
        private static int pass, fail;
        public static int LastPass { get; private set; }
        public static int LastFail { get; private set; }

        private static AeroAirfoilTable Airfoil()
        {
            var slices = new List<AeroAirfoilSlice>();
            foreach (double mach in new[] { 0.0, 0.5, 1.0, 2.0, 5.0 })
            {
                var alphas = new double[37];
                var cls = new double[37];
                var cds = new double[37];
                for (int i = 0; i < 37; i++)
                {
                    alphas[i] = -180.0 + i * 10.0;
                    cls[i] = 0.1 * alphas[i];
                    cds[i] = 0.02;
                }
                slices.Add(new AeroAirfoilSlice(mach, 4.0, alphas, cls, cds));
            }
            if (!AeroAirfoilTable.TryBuild(slices, out var table) || table == null)
                throw new InvalidOperationException("test airfoil build failed");
            return table;
        }

        public static void Run()
        {
            pass = fail = 0;
            var airfoil = Airfoil();
            var control = new AeroWingElement(new DVector3(0, 1, 2), DVector3.right, DVector3.forward, DVector3.up,
                2.0, 2.0, airfoil, AeroWingElement.ChannelPitch, 25.0 * Math.PI / 180.0, 60.0 / 25.0);
            if (!GroupAeroTable.TryBuild(Array.Empty<AeroBoxElement>(), new[] { control }, 1, out var table) ||
                table == null)
            {
                Check(false, "操纵面表烘焙", "TryBuild 失败");
                Finish();
                return;
            }

            Check(table.hasControlSurfaces, "hasControlSurfaces");
            Check(Math.Abs(table.controlPitchRate - 2.4) < 1e-5, "Pitch 归一化速率",
                $"{table.controlPitchRate:F6}（60°/s ÷ 25° = 2.4/s）");
            Check(Math.Abs(table.ControlRate(1)) < 1e-12 && Math.Abs(table.ControlRate(2)) < 1e-12,
                "无 Roll/Yaw 操纵面 ⇒ rate 0");
            Check(Math.Abs(table.ControlLongLValue(0, 7, 0) - 3.4906585) < 1e-5, "控制面升力导数 L/q",
                $"{table.ControlLongLValue(0, 7, 0):F6}（4·25°·2m²）");

            var v = new DVector3(0, 0, 50);
            bool eval0 = table.TryEvaluate(v, DQuaternion.identity, 1.2, 340, 1000, 0, DVector3.zero,
                DVector3.zero, out var a0, out var t0);
            bool eval1 = table.TryEvaluate(v, DQuaternion.identity, 1.2, 340, 1000, 0, DVector3.zero,
                new DVector3(1, 0, 0), out var a1, out var t1);
            Check(eval0 && eval1 && a1.y > a0.y, "Pitch 满偏 ⇒ 升力增加",
                eval1 ? $"a0.y={a0.y:F3} → a1.y={a1.y:F3}" : "TryEvaluate 失败");
            Check(eval0 && eval1 && Math.Abs(t1.x - t0.x) > 1.0, "Pitch 满偏 ⇒ 俯仰力矩改变",
                eval1 ? $"τx {t0.x:F2} → {t1.x:F2}" : "TryEvaluate 失败");
            Finish();
        }

        private static void Check(bool ok, string what, string detail = "")
        {
            if (ok) pass++; else fail++;
            Log.Message($"[B2b1操纵面] {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? "：" + detail : "")}");
        }

        private static void Finish()
        {
            LastPass = pass; LastFail = fail;
            Log.Message($"[B2b1操纵面] 结论：{(fail == 0 ? "PASS" : "FAIL")}（PASS={pass} FAIL={fail}）");
        }
    }
}
