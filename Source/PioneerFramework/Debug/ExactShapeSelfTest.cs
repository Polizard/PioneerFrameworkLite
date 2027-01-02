using System;
using System.Collections.Generic;
using System.Text;
using PioneerFramework.Combat;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 精确窄相球/圆柱解析接触的**一键断言**（2026-11-29）：
    /// 直接调 `CombatManager.CollectLocalExactForTest`，不铺场景、不等物理步；
    /// 校验 球–盒 / 圆柱–盒 / 球–球 / 盒–盒 的法向、深度、接触点。
    /// </summary>
    internal static class ExactShapeSelfTest
    {
        public static void Run()
        {
            var sb = new StringBuilder();
            int pass = 0, fail = 0;

            // 球 A(1.5,0,0) r=1 vs 盒 B(0) half=1
            Run("球–盒", sb, ref pass, ref fail,
                new List<CombatManager.PartLocal>
                {
                    new(new DVector3(1.5, 0, 0), new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                        DQuaternion.identity, false, InertiaTensor.Shape.Sphere, 0),
                },
                new List<CombatManager.PartLocal>
                {
                    new(DVector3.zero, new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, 1),
                },
                -1, 0, 0, 0.5, 1, 0, 0);

            // 圆柱 A(0,0,2.5) half=(1,1,2), 轴 Z vs 盒 B(0) half=1
            Run("圆柱–盒", sb, ref pass, ref fail,
                new List<CombatManager.PartLocal>
                {
                    new(new DVector3(0, 0, 2.5), new DVector3(1, 1, 2), new DVector3(1, 1, 2),
                        DQuaternion.identity, false, InertiaTensor.Shape.Cylinder, 0),
                },
                new List<CombatManager.PartLocal>
                {
                    new(DVector3.zero, new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, 1),
                },
                0, 0, -1, 0.5, 0, 0, 1);

            // 球 A(0) r=1 vs 球 B(1.5,0,0) r=1
            Run("球–球", sb, ref pass, ref fail,
                new List<CombatManager.PartLocal>
                {
                    new(DVector3.zero, new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                        DQuaternion.identity, false, InertiaTensor.Shape.Sphere, 0),
                },
                new List<CombatManager.PartLocal>
                {
                    new(new DVector3(1.5, 0, 0), new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                        DQuaternion.identity, false, InertiaTensor.Shape.Sphere, 1),
                },
                1, 0, 0, 0.5, 1, 0, 0);

            // 球 A(0,0,2.5) r=1 vs 圆柱 B(0) half=(1,1,2), 轴 Z
            Run("球–圆柱", sb, ref pass, ref fail,
                new List<CombatManager.PartLocal>
                {
                    new(new DVector3(0, 0, 2.5), new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                        DQuaternion.identity, false, InertiaTensor.Shape.Sphere, 0),
                },
                new List<CombatManager.PartLocal>
                {
                    new(DVector3.zero, new DVector3(1, 1, 2), new DVector3(1, 1, 2),
                        DQuaternion.identity, false, InertiaTensor.Shape.Cylinder, 1),
                },
                0, 0, -1, 0.5, 0, 0, 1.5);

            // 圆柱 A(0) vs 圆柱 B(1.5,0,0)
            Run("圆柱–圆柱", sb, ref pass, ref fail,
                new List<CombatManager.PartLocal>
                {
                    new(DVector3.zero, new DVector3(1, 1, 2), new DVector3(1, 1, 2),
                        DQuaternion.identity, false, InertiaTensor.Shape.Cylinder, 0),
                },
                new List<CombatManager.PartLocal>
                {
                    new(new DVector3(1.5, 0, 0), new DVector3(1, 1, 2), new DVector3(1, 1, 2),
                        DQuaternion.identity, false, InertiaTensor.Shape.Cylinder, 1),
                },
                1, 0, 0, 0.5, 1, 0, 0);

            // 盒–盒 回归（解析路径不应破坏原 AABB 路径）
            Run("盒–盒", sb, ref pass, ref fail,
                new List<CombatManager.PartLocal>
                {
                    new(DVector3.zero, new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
                },
                new List<CombatManager.PartLocal>
                {
                    new(new DVector3(1.5, 0, 0), new DVector3(1, 1, 1), new DVector3(1, 1, 1),
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, 1),
                },
                1, 0, 0, 0.5, 0.75, 0, 0);

            string verdict = fail == 0 ? "PASS" : "FAIL";
            string summary = $"[精确窄相·形状自测] {verdict}｜PASS={pass} FAIL={fail}";
            Log.Message(summary + "\n" + sb);
            Messages.Message(summary, fail == 0 ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.NegativeEvent, false);
        }

        private static void Run(string name, StringBuilder sb, ref int pass, ref int fail,
            List<CombatManager.PartLocal> a, List<CombatManager.PartLocal> b,
            double nx, double ny, double nz, double depth, double px, double py, double pz)
        {
            var sink = new List<CollisionContactPoint>(8);
            CombatManager.CollectLocalExactForTest(a, b,
                DQuaternion.identity, DVector3.zero, DVector3.zero, DQuaternion.identity, sink);

            if (sink.Count == 0)
            {
                fail++;
                sb.AppendLine($"{name}: FAIL（无接触）");
                return;
            }

            var c = sink[0];
            for (int i = 1; i < sink.Count; i++)
                if (sink[i].Penetration > c.Penetration) c = sink[i];

            bool ok = Near(c.Normal.x, nx) && Near(c.Normal.y, ny) && Near(c.Normal.z, nz)
                && Near(c.Penetration, depth)
                && Near(c.Point.x, px) && Near(c.Point.y, py) && Near(c.Point.z, pz);
            if (ok) pass++; else fail++;
            sb.AppendLine($"{name}: {(ok ? "PASS" : "FAIL")}｜n=({c.Normal.x:F4},{c.Normal.y:F4},{c.Normal.z:F4}) " +
                $"d={c.Penetration:F4} p=({c.Point.x:F4},{c.Point.y:F4},{c.Point.z:F4})");
        }

        private static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-6;
    }
}
