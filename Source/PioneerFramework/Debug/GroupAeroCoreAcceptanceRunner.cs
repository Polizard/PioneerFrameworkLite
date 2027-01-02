using System;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **B1 Group 气动核心·游戏内一键自检**（2026-12-20）：纯表（不依赖场景/船）。
    /// 立方体 BoxElement → T2 解耦表：前飞/侧滑投影、力与质心力矩、隐式阻力、快 atan2。
    /// 点击后在日志打 `[B1气动核心]` PASS/FAIL 结论；不创建/修改任何 Group。
    /// </summary>
    public static class GroupAeroCoreAcceptanceRunner
    {
        private static int pass, fail;
        public static int LastPass { get; private set; }
        public static int LastFail { get; private set; }

        public static void Run()
        {
            pass = fail = 0;
            // 2×2×2 立方体，盒心在 (0,1,0)，Cd=0.35 ⇒ 三轴 CdA = 1.4
            var box = new AeroBoxElement(new DVector3(0, 1, 0), DVector3.right, DVector3.up, DVector3.forward,
                0.35 * 4.0, 0.35 * 4.0, 0.35 * 4.0);
            if (!GroupAeroTable.TryBuild(box, 1, out var table) || table == null)
            {
                Check(false, "烘焙表", "TryBuild 失败");
                Finish();
                return;
            }

            Check(Math.Abs(table.DragAlphaValue(6, 0) - 1.4) < 1e-12, "前飞 Dα(0°)", $"{table.DragAlphaValue(6, 0):F6}");
            Check(Math.Abs(table.DragAlphaValue(12, 0) - 1.4) < 1e-12, "垂流 Dα(90°)", $"{table.DragAlphaValue(12, 0):F6}");
            Check(Math.Abs(table.DragBetaValue(5, 0) - 1.4) < 1e-12, "侧流 Dβ(90°)", $"{table.DragBetaValue(5, 0):F6}");
            Check(Math.Abs(table.DragBetaValue(6, 0) - 1.4) < 1e-12, "后飞 Dβ(180°)", $"{table.DragBetaValue(6, 0):F6}");

            // 前飞：q=1500、D=1.4、F=2100 N；m=1000 ⇒ a=-2.1 m/s²；盒心(0,1,0) ⇒ τx=-2100
            bool fOk = table.TryEvaluate(new DVector3(0, 0, 50), DQuaternion.identity, 1.2, 340, 1000, 0,
                DVector3.zero, out var accel, out var torque);
            Check(fOk && Math.Abs(accel.z + 2.1) < 1e-9 && Math.Abs(accel.x) < 1e-9 && Math.Abs(accel.y) < 1e-9,
                "前飞加速度", $"a=({accel.x:F6},{accel.y:F6},{accel.z:F6})");
            Check(Math.Abs(torque.x + 2100.0) < 1e-6 && Math.Abs(torque.y) < 1e-6 && Math.Abs(torque.z) < 1e-6,
                "前飞质心力矩", $"τ=({torque.x:F3},{torque.y:F3},{torque.z:F3})");

            // 侧滑：F=-X，τz=+2100
            bool sOk = table.TryEvaluate(new DVector3(50, 0, 0), DQuaternion.identity, 1.2, 340, 1000, 0,
                DVector3.zero, out var accelS, out var torqueS);
            Check(sOk && Math.Abs(accelS.x + 2.1) < 1e-9 && Math.Abs(accelS.z) < 1e-9,
                "侧滑加速度", $"a=({accelS.x:F6},{accelS.y:F6},{accelS.z:F6})");
            Check(Math.Abs(torqueS.z - 2100.0) < 1e-6 && Math.Abs(torqueS.x) < 1e-6,
                "侧滑质心力矩", $"τ=({torqueS.x:F3},{torqueS.y:F3},{torqueS.z:F3})");

            // 隐式阻力：dt=2, m=1000, speed=50 ⇒ x=2100*2/(1000*50)=0.084；a=-2.1/1.084
            bool iOk = table.TryEvaluate(new DVector3(0, 0, 50), DQuaternion.identity, 1.2, 340, 1000, 2,
                DVector3.zero, out var accelI, out _);
            double expectedI = -2.1 / 1.084;
            Check(iOk && Math.Abs(accelI.z - expectedI) < 1e-9, "隐式阻力", $"a.z={accelI.z:F6} 期望 {expectedI:F6}");

            // 快 atan2 误差（抽样）
            double maxErr = 0.0;
            for (int i = -90; i <= 90; i += 3)
            for (int j = -90; j <= 90; j += 3)
            {
                double y = i * 0.05, x = j * 0.05;
                if (x == 0.0 && y == 0.0) continue;
                double e = Math.Abs(AeroMath.Atan2Approx(y, x) - Math.Atan2(y, x));
                if (e > maxErr) maxErr = e;
            }
            Check(maxErr < 2.0e-5, "快 atan2 误差", $"max={maxErr:E2} rad");

            // 失败语义：质量 0 / 音速 0 / Mach 超表
            Check(!table.TryEvaluate(new DVector3(0, 0, 50), DQuaternion.identity, 1.2, 340, 0, 2,
                    DVector3.zero, out _, out _), "质量 0 ⇒ 失败（不默认）");
            Check(!table.TryEvaluate(new DVector3(0, 0, 50), DQuaternion.identity, 1.2, 0, 1000, 2,
                    DVector3.zero, out _, out _), "音速 0 ⇒ 失败（不默认）");
            Finish();
        }

        private static void Check(bool ok, string what, string detail = "")
        {
            if (ok) pass++; else fail++;
            Log.Message($"[B1气动核心] {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? "：" + detail : "")}");
        }

        private static void Finish()
        {
            LastPass = pass; LastFail = fail;
            Log.Message($"[B1气动核心] 结论：{(fail == 0 ? "PASS" : "FAIL")}（PASS={pass} FAIL={fail}）");
        }
    }
}
