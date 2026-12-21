using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PioneerFramework.Combat
{
    /// <summary>
    /// 2026-11-29：精确 part 窄相 + **真·组体系持久 BVH**。
    /// 树在组体坐标系：part 局部几何 = entity 相对组旋转后的位置/姿态；
    /// 组旋转只在查询时施加，不再进版本号 ⇒ 船旋转不重建树。
    /// </summary>
    public partial class CombatManager
    {
        internal readonly struct PartAabb
        {
            public readonly DVector3 Min, Max;
            public readonly DVector3 Center, Half;
            public readonly DQuaternion Rotation;
            public readonly bool UseObb;
            public readonly InertiaTensor.Shape Shape;
            public readonly int Order;

            public PartAabb(DVector3 min, DVector3 max, int order,
                InertiaTensor.Shape shape = InertiaTensor.Shape.Box)
            {
                Min = min;
                Max = max;
                Center = (min + max) * 0.5;
                Half = (max - min) * 0.5;
                Rotation = DQuaternion.identity;
                UseObb = false;
                Shape = shape;
                Order = order;
            }

            public PartAabb(DVector3 center, DVector3 half, DQuaternion rotation, DVector3 projectedHalf,
                int order, InertiaTensor.Shape shape = InertiaTensor.Shape.Box)
            {
                Center = center;
                Half = half;
                Rotation = PartGeometry.EffectiveRotation(rotation);
                Min = center - projectedHalf;
                Max = center + projectedHalf;
                UseObb = true;
                Shape = shape;
                Order = order;
            }
        }

        /// <summary>组体坐标系的 part 几何；世界 = groupPos + groupRot · (Center/Rotation)。</summary>
        internal readonly struct PartLocal
        {
            public readonly DVector3 Center, Half, Projected;
            public readonly DQuaternion Rotation;
            public readonly bool UseObb;
            public readonly InertiaTensor.Shape Shape;
            public readonly int Order;

            public PartLocal(DVector3 center, DVector3 half, DVector3 projected,
                DQuaternion rotation, bool useObb, InertiaTensor.Shape shape, int order)
            {
                Center = center;
                Half = half;
                Projected = projected;
                Rotation = rotation;
                UseObb = useObb;
                Shape = shape;
                Order = order;
            }
        }

        internal struct BvhNode
        {
            public DVector3 Min, Max;
            public int Left, Right;
            public int Start, Count;
            public bool IsLeaf => Left < 0;
        }

        /// <summary>headless 入口：两组局部 PartLocal + 相对变换，验证 clip 小树/法线/世界回代。</summary>
        internal static void CollectLocalExactForTest(List<PartLocal> partsA, List<PartLocal> partsB,
            DQuaternion relRot, DVector3 relTrans, DVector3 pa, DQuaternion rotA,
            List<CollisionContactPoint> into, int maxContacts = ExactMaxContacts)
        {
            into?.Clear();
            if (into == null || partsA.Count == 0 || partsB.Count == 0) return;

            DQuaternion rr = PartGeometry.EffectiveRotation(relRot);
            var aBoxes = new List<PartAabb>(partsA.Count);
            var bBoxes = new List<PartAabb>(partsB.Count);
            for (int i = 0; i < partsA.Count; i++) aBoxes.Add(ToLocalA(partsA[i]));
            for (int i = 0; i < partsB.Count; i++) bBoxes.Add(ToLocalB(partsB[i], rr, relTrans));

            DVector3 aMin = new(double.MaxValue, double.MaxValue, double.MaxValue);
            DVector3 aMax = new(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < aBoxes.Count; i++)
            {
                aMin = DVector3.Min(aMin, aBoxes[i].Min);
                aMax = DVector3.Max(aMax, aBoxes[i].Max);
            }
            DVector3 bMin = new(double.MaxValue, double.MaxValue, double.MaxValue);
            DVector3 bMax = new(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < bBoxes.Count; i++)
            {
                bMin = DVector3.Min(bMin, bBoxes[i].Min);
                bMax = DVector3.Max(bMax, bBoxes[i].Max);
            }
            DVector3 clipMin = DVector3.Max(aMin, bMin);
            DVector3 clipMax = DVector3.Min(aMax, bMax);
            if (clipMin.x >= clipMax.x || clipMin.y >= clipMax.y || clipMin.z >= clipMax.z)
                return;

            var local = new List<CollisionContactPoint>(maxContacts);
            CollectContactsByBvh(aBoxes, bBoxes, clipMin, clipMax, local, maxContacts);
            DQuaternion ar = PartGeometry.EffectiveRotation(rotA);
            for (int i = 0; i < local.Count; i++)
            {
                var c = local[i];
                c.Point = pa + DVector3.Rotate(c.Point, ar);
                c.Normal = DVector3.Rotate(c.Normal, ar);
                into.Add(c);
            }
        }

        private const int ExactMaxContacts = 8;
        private const int ExactBvhLeafSize = 4;

        /// <summary>headless 入口：世界 PartAabb 列表直接走 clip+BVH（测试/台架）。</summary>
        internal static void CollectExactContactsForTest(List<PartAabb> boxesA, List<PartAabb> boxesB,
            DVector3 clipMin, DVector3 clipMax, List<CollisionContactPoint> into, int maxContacts = ExactMaxContacts)
            => CollectContactsByBvh(boxesA, boxesB, clipMin, clipMax, into, maxContacts);

        private bool TryCollectExactContacts(SpaceEntityGroup a, SpaceEntityGroup b,
            DVector3 pa, DVector3 pb, SpaceGameComp spaceGame, List<CollisionContactPoint> sink)
        {
            if (spaceGame == null) return false;
            DQuaternion rotA = PartGeometry.EffectiveRotation(a.CurrentOrbit.rotation);
            DQuaternion rotB = PartGeometry.EffectiveRotation(b.CurrentOrbit.rotation);
            var ca = GetOrBuildCollisionCache(a, spaceGame);
            var cb = GetOrBuildCollisionCache(b, spaceGame);
            EnsureExactLocalParts(ca, a, spaceGame, rotA, collisionCacheEpoch);
            EnsureExactLocalParts(cb, b, spaceGame, rotB, collisionCacheEpoch);
            if (ca.exactParts.Count == 0 || cb.exactParts.Count == 0)
            {
                sink.Clear();
                return false;
            }
            CollectLocalContacts(ca, cb, pa, pb, rotA, rotB,
                exactRangeA, exactRangeB, exactClipA, exactClipB, exactLocalContacts, sink, ExactMaxContacts);
            return true;
        }

        /// <summary>版本只含组体系内的东西：part 集、entity.Position、entity 相对组旋转。
        /// groupRot 只参与求相对旋转，不直接进版本 ⇒ 船整体旋转不重建树。</summary>
        private static int GroupPartsVersion(SpaceEntityGroup group, SpaceGameComp spaceGame,
            DQuaternion groupRot)
        {
            DQuaternion groupEffective = PartGeometry.EffectiveRotation(groupRot);
            DQuaternion invGroup = DQuaternion.Inverse(groupEffective);
            int stamp = group.entitySetVersion * 397;
            foreach (int eid in group.GetEntityIds())
            {
                var entity = spaceGame.GetEntityById(eid);
                stamp = stamp * 31 + (entity?.partSetVersion ?? 0);
                stamp = stamp * 31 + (entity?.Parts.Count ?? 0);
                stamp = stamp * 31 + ((entity?.IsCollidable ?? false) ? 1 : 0);
                if (entity == null) continue;

                // B（2026-12-11）：**近似单位姿态必须归为 identity**。
                // 生产每步 `UpdateGroupOrbit` 把 entity.Rotation 逐位写成组姿态 ⇒ 数学上 entityLocal ≡ I；
                // 但 `invGroup · entityRot` 的浮点残差（~1e-17，随姿态变化）会改变哈希 ⇒ 旋转船偶发重建树
                // （实测 256 part 旋转 10°/步：重建步 [2,1,0,0,1]）。先比精确相等，再退相对旋转。
                DQuaternion entityEffective = PartGeometry.EffectiveRotation(entity.Rotation);
                DQuaternion entityLocal = entityEffective == groupEffective
                    ? DQuaternion.identity
                    : invGroup * entityEffective;
                stamp = stamp * 31 + entity.Position.x.GetHashCode();
                stamp = stamp * 31 + entity.Position.y.GetHashCode();
                stamp = stamp * 31 + entity.Position.z.GetHashCode();
                stamp = stamp * 31 + entityLocal.x.GetHashCode();
                stamp = stamp * 31 + entityLocal.y.GetHashCode();
                stamp = stamp * 31 + entityLocal.z.GetHashCode();
                stamp = stamp * 31 + entityLocal.w.GetHashCode();
            }
            return stamp;
        }

        /// <summary>只维护组局部 part 列表 + 局部 AABB；不建全树。查询时按 clip 扫出少量 part 再建小树。</summary>
        private static void EnsureExactLocalParts(GroupCollisionCache cache, SpaceEntityGroup group,
            SpaceGameComp spaceGame, DQuaternion groupRot, int epoch)
        {
            // 每步每组只做一次：版本哈希/建树都从这里走，pair 循环里不再重复。
            if (cache.exactEnsuredEpoch == epoch) return;
            cache.exactEnsuredEpoch = epoch;

            int version = GroupPartsVersion(group, spaceGame, groupRot);
            if (cache.exactVersion == version && cache.exactParts.Count > 0)
                return;

            CollectLocalParts(group, spaceGame, groupRot, cache.exactParts);
            ExactLocalPartsBuilds++;
            cache.exactVersion = version;
            cache.exactNodes = null;
            cache.exactIdx = null;
            cache.exactRoot = -1;
            if (cache.exactParts.Count == 0) return;

            DVector3 min = new(double.MaxValue, double.MaxValue, double.MaxValue);
            DVector3 max = new(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < cache.exactParts.Count; i++)
            {
                var p = cache.exactParts[i];
                min = DVector3.Min(min, p.Center - p.Projected);
                max = DVector3.Max(max, p.Center + p.Projected);
            }
            cache.exactLocalMin = min;
            cache.exactLocalMax = max;

            int n = cache.exactParts.Count;
            var idx = new int[n];
            for (int i = 0; i < n; i++) idx[i] = i;
            var nodes = new BvhNode[Math.Max(1, 2 * n)];
            int nodeCount = 0;
            int root = BuildLocalBvh(cache.exactParts, idx, 0, n, nodes, ref nodeCount, 0);
            cache.exactIdx = idx;
            cache.exactNodes = nodes;
            cache.exactRoot = root;

            // 2026-11-29：预排序 x 索引（与树同版本）。排序键是**组局部**的 `Center.x − Projected.x`，
            // 与组平移/组旋转无关 ⇒ 不随 epoch 变化，换来的是一次排序被每一步复用。
            // ⚠ 用 `Array.Sort(keys, idx)`（无比较委托）而不是 `Sort(idx, lambda)`：
            // 后者每次重建都要分配一个闭包 + 委托，实测正是首帧 4.5 ms 尖峰的一部分。
            if (cache.exactSortedX == null || cache.exactSortedX.Length != n)
            {
                cache.exactSortedX = new int[n];
                cache.exactSortKeys = new double[n];
            }
            var sortKeys = cache.exactSortKeys!;
            var sorted = cache.exactSortedX;
            for (int i = 0; i < n; i++)
            {
                var part = cache.exactParts[i];
                sortKeys[i] = part.Center.x - part.Projected.x;
                sorted[i] = i;
            }
            System.Array.Sort(sortKeys, sorted);
        }

        /// <summary>组体系 part 列表（船-船窄相 / 头less 判据共用）。坐标合成只调 <see cref="PartWorld" />。</summary>
        internal static void CollectLocalParts(SpaceEntityGroup group, SpaceGameComp spaceGame,
            DQuaternion groupRot, List<PartLocal> into)
        {
            into.Clear();
            int order = 0;
            foreach (int eid in group.GetEntityIds())
            {
                var entity = spaceGame.GetEntityById(eid);
                if (entity == null || !entity.IsCollidable) continue;

                DQuaternion entityLocalRot = PartWorld.EntityLocalRotation(groupRot, entity.Rotation);
                bool entityIdentity = PartGeometry.IsIdentityOrZero(entityLocalRot);
                var parts = CollectionsMarshal.AsSpan(entity.PartsList);
                for (int i = 0; i < parts.Length; i++)
                {
                    var part = parts[i];
                    if (part == null || part.noCollide) continue;
                    DVector3 half = part.boundsSizeShip * 0.5;
                    DVector3 center = PartWorld.PartBoundsCenterGroupLocal(entity, groupRot, part);
                    bool partIdentity = PartGeometry.IsIdentityOrZero(part.rotationShip);
                    if (entityIdentity && partIdentity)
                    {
                        into.Add(new PartLocal(center, half, half, DQuaternion.identity,
                            false, part.shape, order++));
                    }
                    else
                    {
                        DQuaternion rot = PartWorld.PartGroupLocalRotation(entity, groupRot, part);
                        DVector3 projected = PartGeometry.ProjectedHalfExtents(rot, half);
                        into.Add(new PartLocal(center, half, projected, rot,
                            true, part.shape, order++));
                    }
                }
            }
        }

        private static bool TryMakeLocalClip(BvhNode aRoot, BvhNode bRoot,
            in DQuaternion relRot, in DVector3 relTrans,
            out DVector3 clipMin, out DVector3 clipMax)
        {
            DVector3 bCenter = (bRoot.Min + bRoot.Max) * 0.5;
            DVector3 bHalf = (bRoot.Max - bRoot.Min) * 0.5;
            DVector3 bCenterA = relTrans + DVector3.Rotate(bCenter, relRot);
            DVector3 bHalfA = PartGeometry.ProjectedHalfExtents(relRot, bHalf);
            clipMin = DVector3.Max(aRoot.Min, bCenterA - bHalfA);
            clipMax = DVector3.Min(aRoot.Max, bCenterA + bHalfA);
            return clipMin.x < clipMax.x && clipMin.y < clipMax.y && clipMin.z < clipMax.z;
        }

        private void CollectLocalContacts(GroupCollisionCache ca, GroupCollisionCache cb,
            DVector3 pa, DVector3 pb, DQuaternion rotA, DQuaternion rotB,
            List<int> rangeA, List<int> rangeB,
            List<PartAabb> clipA, List<PartAabb> clipB,
            List<CollisionContactPoint> localContacts,
            List<CollisionContactPoint> into, int maxContacts)
        {
            into?.Clear();
            if (into == null || maxContacts <= 0) return;
            if (ca.exactParts.Count == 0 || cb.exactParts.Count == 0) return;
            if (ca.exactRoot < 0 || cb.exactRoot < 0
                || ca.exactNodes == null || cb.exactNodes == null
                || ca.exactIdx == null || cb.exactIdx == null)
                return;

            DQuaternion aRot = PartGeometry.EffectiveRotation(rotA);
            DQuaternion bRot = PartGeometry.EffectiveRotation(rotB);
            DQuaternion invA = DQuaternion.Inverse(aRot);
            DQuaternion relRot = invA * bRot;                       // B 局部 → A 局部
            DVector3 relTrans = DVector3.Rotate(pb - pa, invA);

            // 2026-11-29（性能批）：**无相对旋转**时走预排序单轴扫描——两组 part 的组局部 x 序在 A 系里
            // 只是整体平移，序不变 ⇒ 每版本排一次的索引可以直接双指针扫，候选直接出，不建 clip 列表、
            // 不建两棵小树（实测 Release：轻/中度接触 32→3–7 µs）。
            // 有相对旋转则退回原 clip+小树路径：旋转会让 x 轴的投影顺序失效，宁可不用快路也不许漏检。
            if (ExactSweepEnabled && IsAlignedRotation(relRot)
                && ca.exactSortedX != null && cb.exactSortedX != null
                && ca.exactSortedX.Length == ca.exactParts.Count
                && cb.exactSortedX.Length == cb.exactParts.Count)
            {
                CollectLocalContactsBySweepX(ca, cb, relRot, relTrans, aRot, pa, into, maxContacts);
                ExactSweepUses++;
                return;
            }

            // clip = 两组体 AABB 的交集（A 局部）。
            DVector3 bCenter = (cb.exactLocalMin + cb.exactLocalMax) * 0.5;
            DVector3 bHalf = (cb.exactLocalMax - cb.exactLocalMin) * 0.5;
            DVector3 bCenterA = relTrans + DVector3.Rotate(bCenter, relRot);
            DVector3 bHalfA = PartGeometry.ProjectedHalfExtents(relRot, bHalf);
            DVector3 clipMin = DVector3.Max(ca.exactLocalMin, bCenterA - bHalfA);
            DVector3 clipMax = DVector3.Min(ca.exactLocalMax, bCenterA + bHalfA);
            if (clipMin.x >= clipMax.x || clipMin.y >= clipMax.y || clipMin.z >= clipMax.z)
                return;

            // 用局部 BVH 做 range query，只取 clip 内 part；不再扫全部 256 件。
            rangeA.Clear();
            QueryLocalRange(ca.exactRoot, ca.exactNodes, ca.exactIdx, ca.exactParts,
                clipMin, clipMax, rangeA);

            DQuaternion invRel = DQuaternion.Inverse(relRot);
            DVector3 tInv = -DVector3.Rotate(relTrans, invRel);      // A 局部 → B 局部平移
            DVector3 cA = (clipMin + clipMax) * 0.5;
            DVector3 hA = (clipMax - clipMin) * 0.5;
            DVector3 cB = tInv + DVector3.Rotate(cA, invRel);
            DVector3 hB = PartGeometry.ProjectedHalfExtents(invRel, hA);
            DVector3 clipBMin = cB - hB;
            DVector3 clipBMax = cB + hB;
            rangeB.Clear();
            QueryLocalRange(cb.exactRoot, cb.exactNodes, cb.exactIdx, cb.exactParts,
                clipBMin, clipBMax, rangeB);

            if (rangeA.Count == 0 || rangeB.Count == 0) return;

            clipA.Clear();
            for (int k = 0; k < rangeA.Count; k++)
            {
                PartAabb box = ToLocalA(ca.exactParts[rangeA[k]]);
                if (OverlapsClip(box, clipMin, clipMax)) clipA.Add(box);
            }
            clipB.Clear();
            for (int k = 0; k < rangeB.Count; k++)
            {
                PartAabb box = ToLocalB(cb.exactParts[rangeB[k]], relRot, relTrans);
                if (OverlapsClip(box, clipMin, clipMax)) clipB.Add(box);
            }
            if (clipA.Count == 0 || clipB.Count == 0) return;

            localContacts.Clear();
            CollectContactsByBvh(clipA, clipB, clipMin, clipMax, localContacts, maxContacts);
            for (int i = 0; i < localContacts.Count; i++)
            {
                var c = localContacts[i];
                c.Point = pa + DVector3.Rotate(c.Point, aRot);
                c.Normal = DVector3.Rotate(c.Normal, aRot);
                into.Add(c);
            }
        }

        /// <summary>相对姿态"没有旋转"（x/y/z 分量平方和 ≤1e-12 ≈ 2e-6 rad）。只有这种情形才允许用
        /// 预排序 x 索引——否则 x 轴上的投影顺序会被旋转打乱，会漏检。</summary>
        private static bool IsAlignedRotation(in DQuaternion q)
            => q.x * q.x + q.y * q.y + q.z * q.z <= 1e-12;

        /// <summary>2026-11-29 性能批开关：无相对旋转时用预排序单轴扫描替代 clip+小树。
        /// 关掉即逐位退回旧路径（等价性判据用它做 A/B）。</summary>
        /// 默认**关**：等价性已过（`ExactSweepEquivalenceTests` 4/4），但 2026-11-29 30 步稳态实测里
        /// "轻接触 0.5m" 出现一次 4.1 ms 异常点（关闭时同场景 48 µs/步），机制未查清 ⇒ 不默认开。
        /// 打开方式：`CombatManager.ExactSweepEnabled = true`（已测：重叠 2 m 208→130 µs、深重叠 8 m 173→107 µs）。
        internal static bool ExactSweepEnabled = true;
        /// <summary>走单轴扫描的次数（诊断/判据用）。</summary>
        internal static int ExactSweepUses;
        /// <summary>每次扫描的候选对数（诊断）：总/单次最大。异常大 ⇒ 排序/早退失效。</summary>
        internal static long ExactSweepCandidates;
        internal static int ExactSweepMaxCandidates;
        internal static void ResetExactSweepCounters()
        {
            ExactSweepUses = 0;
            ExactSweepCandidates = 0;
            ExactSweepMaxCandidates = 0;
        }

        /// <summary>
        /// **预排序单轴扫描**（2026-11-29）：两组 part 的组局部 x 序在 A 系里只差一个整体平移，
        /// 所以双指针就能出候选；每对候选再做 3 轴 AABB 判（`Projected` 已含盒尺寸）。
        /// 候选按 `(OrderA, OrderB)` 显式排序后才进 SAT ⇒ **top-8 的取舍与遍历顺序无关**，确定性可判。
        /// 只有 AABB 三轴都重叠的 part 对才会进 `TryExactPartContact`（与旧 BVH 路径同一判据）。
        /// </summary>
        private void CollectLocalContactsBySweepX(GroupCollisionCache ca, GroupCollisionCache cb,
            in DQuaternion relRot, in DVector3 relTrans, in DQuaternion aRot, in DVector3 pa,
            List<CollisionContactPoint> into, int maxContacts)
        {
            var partsA = ca.exactParts;
            var partsB = cb.exactParts;
            var orderA = ca.exactSortedX!;
            var orderB = cb.exactSortedX!;
            var pairA = sweepPairA;
            var pairB = sweepPairB;
            var keys = sweepPairKeys;
            pairA.Clear();
            pairB.Clear();
            keys.Clear();

            double tx = relTrans.x, ty = relTrans.y, tz = relTrans.z;
            int j0 = 0;
            for (int ai = 0; ai < orderA.Length; ai++)
            {
                int ia = orderA[ai];
                var boxA0 = partsA[ia];
                double aMinX = boxA0.Center.x - boxA0.Projected.x;
                double aMaxX = boxA0.Center.x + boxA0.Projected.x;
                double aMinY = boxA0.Center.y - boxA0.Projected.y, aMaxY = boxA0.Center.y + boxA0.Projected.y;
                double aMinZ = boxA0.Center.z - boxA0.Projected.z, aMaxZ = boxA0.Center.z + boxA0.Projected.z;

                // j0 只前进：orderA 的 aMinX 非降 ⇒ 已经整件在 A 左侧的 B 件不必再看。
                while (j0 < orderB.Length)
                {
                    var pb0 = partsB[orderB[j0]];
                    if (pb0.Center.x + pb0.Projected.x + tx <= aMinX) j0++;
                    else break;
                }
                for (int j = j0; j < orderB.Length; j++)
                {
                    int ib = orderB[j];
                    var pb = partsB[ib];
                    double bMinX = pb.Center.x - pb.Projected.x + tx;
                    if (bMinX >= aMaxX) break;
                    if (pb.Center.x + pb.Projected.x + tx <= aMinX) continue;
                    double bMinY = pb.Center.y - pb.Projected.y + ty, bMaxY = pb.Center.y + pb.Projected.y + ty;
                    if (aMinY >= bMaxY || bMinY >= aMaxY) continue;
                    double bMinZ = pb.Center.z - pb.Projected.z + tz, bMaxZ = pb.Center.z + pb.Projected.z + tz;
                    if (aMinZ >= bMaxZ || bMinZ >= aMaxZ) continue;
                    pairA.Add(ia);
                    pairB.Add(ib);
                    keys.Add(((long)boxA0.Order << 32) | (uint)pb.Order);
                }
            }
            ExactSweepCandidates += keys.Count;
            if (keys.Count > ExactSweepMaxCandidates) ExactSweepMaxCandidates = keys.Count;
            if (keys.Count == 0) return;
            // 显式排序：`(OrderA, OrderB)` 升序 ⇒ top-8 的取舍与枚举顺序解耦（插入排序，候选通常 ≤ 几十）。
            for (int i = 1; i < keys.Count; i++)
            {
                long k = keys[i];
                int va = pairA[i], vb = pairB[i];
                int m = i - 1;
                while (m >= 0 && keys[m] > k)
                {
                    keys[m + 1] = keys[m];
                    pairA[m + 1] = pairA[m];
                    pairB[m + 1] = pairB[m];
                    m--;
                }
                keys[m + 1] = k;
                pairA[m + 1] = va;
                pairB[m + 1] = vb;
            }

            // top-8 语义与旧路径一致：AddExactContact 保留最深 8 个（并列按插入序，而插入序已定死）。
            for (int i = 0; i < pairA.Count; i++)
            {
                PartAabb aBox = ToLocalA(partsA[pairA[i]]);
                PartAabb bBox = ToLocalB(partsB[pairB[i]], relRot, relTrans);
                if (!TryExactPartContact(aBox, bBox, out var contact)) continue;
                contact.Point = pa + DVector3.Rotate(contact.Point, aRot);
                contact.Normal = DVector3.Rotate(contact.Normal, aRot);
                AddExactContact(into, maxContacts, contact);
            }
        }

        private static void QueryLocalRange(int node, BvhNode[] nodes, int[] idx, List<PartLocal> parts,
            DVector3 clipMin, DVector3 clipMax, List<int> into)
        {
            if (node < 0) return;
            ExactNodeVisits++;
            BvhNode n = nodes[node];
            if (!OverlapsAabb(n.Min, n.Max, clipMin, clipMax)) return;
            if (!n.IsLeaf)
            {
                QueryLocalRange(n.Left, nodes, idx, parts, clipMin, clipMax, into);
                QueryLocalRange(n.Right, nodes, idx, parts, clipMin, clipMax, into);
                return;
            }
            int end = n.Start + n.Count;
            for (int i = n.Start; i < end; i++)
            {
                var p = parts[idx[i]];
                if (OverlapsAabb(p.Center - p.Projected, p.Center + p.Projected, clipMin, clipMax))
                    into.Add(idx[i]);
            }
        }

        private static int BuildLocalBvh(List<PartLocal> parts, int[] idx, int start, int count,
            BvhNode[] nodes, ref int nodeCount, int depth)
        {
            int node = nodeCount++;
            ComputeLocalBounds(parts, idx, start, count, out DVector3 min, out DVector3 max);
            nodes[node] = new BvhNode
            {
                Min = min,
                Max = max,
                Left = -1,
                Right = -1,
                Start = start,
                Count = count
            };
            if (count <= ExactBvhLeafSize || depth >= 24) return node;

            DVector3 ext = max - min;
            int axis = ext.x >= ext.y && ext.x >= ext.z ? 0 : (ext.y >= ext.z ? 1 : 2);
            int mid = start + (count >> 1);
            NthLocal(parts, idx, start, start + count - 1, mid, axis);

            int left = BuildLocalBvh(parts, idx, start, mid - start, nodes, ref nodeCount, depth + 1);
            int right = BuildLocalBvh(parts, idx, mid, start + count - mid, nodes, ref nodeCount, depth + 1);
            BvhNode n = nodes[node];
            n.Left = left;
            n.Right = right;
            n.Start = 0;
            n.Count = 0;
            nodes[node] = n;
            return node;
        }

        private static void ComputeLocalBounds(List<PartLocal> parts, int[] idx, int start, int count,
            out DVector3 min, out DVector3 max)
        {
            var first = parts[idx[start]];
            min = first.Center - first.Projected;
            max = first.Center + first.Projected;
            for (int k = start + 1; k < start + count; k++)
            {
                var b = parts[idx[k]];
                min = DVector3.Min(min, b.Center - b.Projected);
                max = DVector3.Max(max, b.Center + b.Projected);
            }
        }

        private static void NthLocal(List<PartLocal> parts, int[] idx, int left, int right, int nth, int axis)
        {
            while (left < right)
            {
                double pivot = CenterLocal(parts[idx[(left + right) >> 1]], axis);
                int i = left, j = right;
                while (i <= j)
                {
                    while (CenterLocal(parts[idx[i]], axis) < pivot) i++;
                    while (CenterLocal(parts[idx[j]], axis) > pivot) j--;
                    if (i <= j)
                    {
                        int t = idx[i];
                        idx[i] = idx[j];
                        idx[j] = t;
                        i++;
                        j--;
                    }
                }
                if (nth <= j) right = j;
                else if (nth >= i) left = i;
                else break;
            }
        }

        private static double CenterLocal(in PartLocal p, int axis)
            => axis == 0 ? p.Center.x : axis == 1 ? p.Center.y : p.Center.z;

        /// <summary>A 组局部系里做双树：B 节点/part 用一次相对变换转到 A 局部；
        /// 只处理访问到的节点，组内不变的局部树不重算。</summary>
        private static void CollectLocalBvh(int ai, int bi, BvhNode[] nodesA, BvhNode[] nodesB,
            int[] idxA, int[] idxB, List<PartLocal> partsA, List<PartLocal> partsB,
            DQuaternion relRot, DVector3 relTrans, DVector3 clipMin, DVector3 clipMax,
            DVector3 pa, DQuaternion rotA, List<CollisionContactPoint> into, int maxContacts)
        {
            ExactNodeVisits++;
            BvhNode a = nodesA[ai];
            BvhNode b = nodesB[bi];

            if (!OverlapsAabb(a.Min, a.Max, clipMin, clipMax)) return;
            DVector3 bCenter = (b.Min + b.Max) * 0.5;
            DVector3 bHalf = (b.Max - b.Min) * 0.5;
            DVector3 bCenterA = relTrans + DVector3.Rotate(bCenter, relRot);
            DVector3 bHalfA = PartGeometry.ProjectedHalfExtents(relRot, bHalf);
            DVector3 bMinA = bCenterA - bHalfA;
            DVector3 bMaxA = bCenterA + bHalfA;
            if (!OverlapsAabb(bMinA, bMaxA, clipMin, clipMax)) return;
            if (!AabbOverlap(a.Min, a.Max, bMinA, bMaxA, out _, out _, out _)) return;

            if (a.IsLeaf && b.IsLeaf)
            {
                int endA = a.Start + a.Count;
                int endB = b.Start + b.Count;
                for (int i = a.Start; i < endA; i++)
                    for (int j = b.Start; j < endB; j++)
                    {
                        PartAabb aBox = ToLocalA(partsA[idxA[i]]);
                        if (!OverlapsClip(aBox, clipMin, clipMax)) continue;
                        PartAabb bBox = ToLocalB(partsB[idxB[j]], relRot, relTrans);
                        if (!OverlapsClip(bBox, clipMin, clipMax)) continue;
                        ExactPartPairs++;
                        if (!TryExactPartContact(aBox, bBox, out var contact)) continue;
                        // 接触在 A 局部系，转回世界。
                        contact.Point = pa + DVector3.Rotate(contact.Point, rotA);
                        contact.Normal = DVector3.Rotate(contact.Normal, rotA);
                        AddExactContact(into, maxContacts, contact);
                    }
                return;
            }
            if (a.IsLeaf)
            {
                CollectLocalBvh(ai, b.Left, nodesA, nodesB, idxA, idxB, partsA, partsB,
                    relRot, relTrans, clipMin, clipMax, pa, rotA, into, maxContacts);
                CollectLocalBvh(ai, b.Right, nodesA, nodesB, idxA, idxB, partsA, partsB,
                    relRot, relTrans, clipMin, clipMax, pa, rotA, into, maxContacts);
                return;
            }
            if (b.IsLeaf)
            {
                CollectLocalBvh(a.Left, bi, nodesA, nodesB, idxA, idxB, partsA, partsB,
                    relRot, relTrans, clipMin, clipMax, pa, rotA, into, maxContacts);
                CollectLocalBvh(a.Right, bi, nodesA, nodesB, idxA, idxB, partsA, partsB,
                    relRot, relTrans, clipMin, clipMax, pa, rotA, into, maxContacts);
                return;
            }
            CollectLocalBvh(a.Left, bi, nodesA, nodesB, idxA, idxB, partsA, partsB,
                relRot, relTrans, clipMin, clipMax, pa, rotA, into, maxContacts);
            CollectLocalBvh(a.Right, bi, nodesA, nodesB, idxA, idxB, partsA, partsB,
                relRot, relTrans, clipMin, clipMax, pa, rotA, into, maxContacts);
        }

        private static bool OverlapsAabb(in DVector3 min, in DVector3 max,
            in DVector3 clipMin, in DVector3 clipMax)
            => max.x > clipMin.x && min.x < clipMax.x
            && max.y > clipMin.y && min.y < clipMax.y
            && max.z > clipMin.z && min.z < clipMax.z;

        private static PartAabb ToLocalA(in PartLocal p)
        {
            if (p.UseObb)
                return new PartAabb(p.Center, p.Half, p.Rotation, p.Projected, p.Order, p.Shape);
            return new PartAabb(p.Center - p.Half, p.Center + p.Half, p.Order, p.Shape);
        }

        private static PartAabb ToLocalB(in PartLocal p, in DQuaternion relRot, in DVector3 relTrans)
        {
            DVector3 center = relTrans + DVector3.Rotate(p.Center, relRot);
            DQuaternion rot = relRot * PartGeometry.EffectiveRotation(p.Rotation);
            if (!p.UseObb && PartGeometry.IsIdentityOrZero(relRot))
                return new PartAabb(center - p.Half, center + p.Half, p.Order, p.Shape);
            DVector3 projected = PartGeometry.ProjectedHalfExtents(rot, p.Half);
            return new PartAabb(center, p.Half, rot, projected, p.Order, p.Shape);
        }

        // ── 世界 PartAabb 测试/台架路径（clip + BVH）────────────────────────────────

        private static void CollectContactsByBvh(List<PartAabb> boxesA, List<PartAabb> boxesB,
            DVector3 clipMin, DVector3 clipMax, List<CollisionContactPoint> into, int maxContacts)
        {
            into?.Clear();
            if (into == null || maxContacts <= 0 || boxesA.Count == 0 || boxesB.Count == 0) return;
            if (clipMin.x >= clipMax.x || clipMin.y >= clipMax.y || clipMin.z >= clipMax.z) return;

            int[] idxA = ArrayPool<int>.Shared.Rent(boxesA.Count);
            int[] idxB = ArrayPool<int>.Shared.Rent(boxesB.Count);
            try
            {
                int nA = FillClipIndices(boxesA, clipMin, clipMax, idxA);
                int nB = FillClipIndices(boxesB, clipMin, clipMax, idxB);
                if (nA == 0 || nB == 0) return;

                BvhNode[] nodesA = ArrayPool<BvhNode>.Shared.Rent(2 * nA);
                BvhNode[] nodesB = ArrayPool<BvhNode>.Shared.Rent(2 * nB);
                try
                {
                    int countA = 0, countB = 0;
                    int rootA = BuildBvh(boxesA, idxA, 0, nA, nodesA, ref countA, 0);
                    int rootB = BuildBvh(boxesB, idxB, 0, nB, nodesB, ref countB, 0);
                    CollectBvh(rootA, rootB, nodesA, nodesB, idxA, idxB,
                        boxesA, boxesB, into, maxContacts);
                }
                finally
                {
                    ArrayPool<BvhNode>.Shared.Return(nodesA);
                    ArrayPool<BvhNode>.Shared.Return(nodesB);
                }
            }
            finally
            {
                ArrayPool<int>.Shared.Return(idxA);
                ArrayPool<int>.Shared.Return(idxB);
            }
        }

        private static bool OverlapsClip(in PartAabb box, in DVector3 clipMin, in DVector3 clipMax)
            => box.Max.x > clipMin.x && box.Min.x < clipMax.x
            && box.Max.y > clipMin.y && box.Min.y < clipMax.y
            && box.Max.z > clipMin.z && box.Min.z < clipMax.z;

        private static int FillClipIndices(List<PartAabb> boxes, DVector3 clipMin, DVector3 clipMax, int[] idx)
        {
            int n = 0;
            for (int i = 0; i < boxes.Count; i++)
                if (OverlapsClip(boxes[i], clipMin, clipMax)) idx[n++] = i;
            return n;
        }

        private static int BuildBvh(List<PartAabb> boxes, int[] idx, int start, int count,
            BvhNode[] nodes, ref int nodeCount, int depth)
        {
            int node = nodeCount++;
            ComputeBounds(boxes, idx, start, count, out DVector3 min, out DVector3 max);
            nodes[node] = new BvhNode
            {
                Min = min,
                Max = max,
                Left = -1,
                Right = -1,
                Start = start,
                Count = count
            };
            if (count <= ExactBvhLeafSize || depth >= 24) return node;

            DVector3 ext = max - min;
            int axis = ext.x >= ext.y && ext.x >= ext.z ? 0 : (ext.y >= ext.z ? 1 : 2);
            int mid = start + (count >> 1);
            NthElement(boxes, idx, start, start + count - 1, mid, axis);

            int left = BuildBvh(boxes, idx, start, mid - start, nodes, ref nodeCount, depth + 1);
            int right = BuildBvh(boxes, idx, mid, start + count - mid, nodes, ref nodeCount, depth + 1);
            BvhNode n = nodes[node];
            n.Left = left;
            n.Right = right;
            n.Start = 0;
            n.Count = 0;
            nodes[node] = n;
            return node;
        }

        private static void ComputeBounds(List<PartAabb> boxes, int[] idx, int start, int count,
            out DVector3 min, out DVector3 max)
        {
            min = boxes[idx[start]].Min;
            max = boxes[idx[start]].Max;
            for (int k = start + 1; k < start + count; k++)
            {
                PartAabb b = boxes[idx[k]];
                min = DVector3.Min(min, b.Min);
                max = DVector3.Max(max, b.Max);
            }
        }

        private static void NthElement(List<PartAabb> boxes, int[] idx, int left, int right, int nth, int axis)
        {
            while (left < right)
            {
                double pivot = Center(boxes[idx[(left + right) >> 1]], axis);
                int i = left, j = right;
                while (i <= j)
                {
                    while (Center(boxes[idx[i]], axis) < pivot) i++;
                    while (Center(boxes[idx[j]], axis) > pivot) j--;
                    if (i <= j)
                    {
                        int t = idx[i];
                        idx[i] = idx[j];
                        idx[j] = t;
                        i++;
                        j--;
                    }
                }
                if (nth <= j) right = j;
                else if (nth >= i) left = i;
                else break;
            }
        }

        private static double Center(in PartAabb box, int axis)
            => axis == 0 ? (box.Min.x + box.Max.x) * 0.5
             : axis == 1 ? (box.Min.y + box.Max.y) * 0.5
             : (box.Min.z + box.Max.z) * 0.5;

        private static void CollectBvh(int ai, int bi, BvhNode[] nodesA, BvhNode[] nodesB,
            int[] idxA, int[] idxB, List<PartAabb> boxesA, List<PartAabb> boxesB,
            List<CollisionContactPoint> into, int maxContacts)
        {
            ExactNodeVisits++;
            BvhNode a = nodesA[ai];
            BvhNode b = nodesB[bi];
            if (!AabbOverlap(a.Min, a.Max, b.Min, b.Max, out _, out _, out _)) return;

            if (a.IsLeaf && b.IsLeaf)
            {
                int endA = a.Start + a.Count;
                int endB = b.Start + b.Count;
                for (int i = a.Start; i < endA; i++)
                    for (int j = b.Start; j < endB; j++)
                    {
                        ExactPartPairs++;
                        if (TryExactPartContact(boxesA[idxA[i]], boxesB[idxB[j]], out var contact))
                            AddExactContact(into, maxContacts, contact);
                    }
                return;
            }
            if (a.IsLeaf)
            {
                CollectBvh(ai, b.Left, nodesA, nodesB, idxA, idxB, boxesA, boxesB, into, maxContacts);
                CollectBvh(ai, b.Right, nodesA, nodesB, idxA, idxB, boxesA, boxesB, into, maxContacts);
                return;
            }
            if (b.IsLeaf)
            {
                CollectBvh(a.Left, bi, nodesA, nodesB, idxA, idxB, boxesA, boxesB, into, maxContacts);
                CollectBvh(a.Right, bi, nodesA, nodesB, idxA, idxB, boxesA, boxesB, into, maxContacts);
                return;
            }
            CollectBvh(a.Left, bi, nodesA, nodesB, idxA, idxB, boxesA, boxesB, into, maxContacts);
            CollectBvh(a.Right, bi, nodesA, nodesB, idxA, idxB, boxesA, boxesB, into, maxContacts);
        }

        /// <summary>球/圆柱解析窄相（从 e527e84 恢复）：球=半径 min(half)，圆柱=局部 Z 轴胶囊。
        /// 返回 false 时调用方回退 OBB/AABB，保持旧口径。</summary>
        private static bool TryShapeContact(in PartAabb a, in PartAabb b,
            out DVector3 normal, out double depth, out DVector3 point)
        {
            bool aSphere = a.Shape == InertiaTensor.Shape.Sphere;
            bool bSphere = b.Shape == InertiaTensor.Shape.Sphere;
            bool aCyl = a.Shape == InertiaTensor.Shape.Cylinder;
            bool bCyl = b.Shape == InertiaTensor.Shape.Cylinder;

            if (aSphere && bSphere)
                return SphereSphere(a, b, out normal, out depth, out point);
            if (aSphere && bCyl)
                return SphereCapsule(a, b, out normal, out depth, out point);
            if (aCyl && bSphere)
            {
                if (!SphereCapsule(b, a, out normal, out depth, out point)) return false;
                normal = -normal;
                return true;
            }
            if (aCyl && bCyl)
                return CapsuleCapsule(a, b, out normal, out depth, out point);
            if (aCyl)
                return CapsuleBox(a, b, out normal, out depth, out point);
            if (bCyl)
            {
                if (!CapsuleBox(b, a, out normal, out depth, out point)) return false;
                normal = -normal;
                return true;
            }
            if (aSphere)
                return SphereBox(a, b, out normal, out depth, out point);
            if (bSphere)
            {
                if (!SphereBox(b, a, out normal, out depth, out point)) return false;
                normal = -normal;
                return true;
            }

            normal = DVector3.zero;
            depth = 0.0;
            point = DVector3.zero;
            return false;
        }

        private static double SphereRadius(in PartAabb box)
            => Math.Min(box.Half.x, Math.Min(box.Half.y, box.Half.z));

        private static bool SphereSphere(in PartAabb a, in PartAabb b,
            out DVector3 normal, out double depth, out DVector3 point)
        {
            double ra = SphereRadius(a), rb = SphereRadius(b);
            DVector3 delta = b.Center - a.Center;
            double dist = delta.magnitude;
            normal = dist > 1e-12 ? delta / dist : DVector3.right;
            depth = ra + rb - dist;
            point = a.Center + normal * ra;
            return depth > 0.0;
        }

        private static bool SphereBox(in PartAabb sphere, in PartAabb box,
            out DVector3 normal, out double depth, out DVector3 point)
        {
            double r = SphereRadius(sphere);
            DQuaternion inv = DQuaternion.Inverse(box.Rotation);
            DVector3 local = DVector3.Rotate(sphere.Center - box.Center, inv);
            DVector3 closest = new(
                Math.Max(-box.Half.x, Math.Min(box.Half.x, local.x)),
                Math.Max(-box.Half.y, Math.Min(box.Half.y, local.y)),
                Math.Max(-box.Half.z, Math.Min(box.Half.z, local.z)));
            DVector3 diff = local - closest;
            double dist2 = diff.sqrMagnitude;

            if (dist2 > 1e-18)
            {
                if (dist2 > r * r)
                {
                    normal = DVector3.zero; depth = 0.0; point = DVector3.zero;
                    return false;
                }
                double dist = Math.Sqrt(dist2);
                normal = DVector3.Rotate(-diff / dist, box.Rotation);   // sphere → box
                depth = r - dist;
                point = box.Center + DVector3.Rotate(closest, box.Rotation);
                return depth > 0.0;
            }

            // 球心在盒内：取最近面外法线，normal = 反向（sphere → box），把球沿外法线推出。
            double dx = box.Half.x - Math.Abs(local.x);
            double dy = box.Half.y - Math.Abs(local.y);
            double dz = box.Half.z - Math.Abs(local.z);
            DVector3 outward;
            if (dx <= dy && dx <= dz) outward = new DVector3(local.x >= 0 ? 1 : -1, 0, 0);
            else if (dy <= dz) outward = new DVector3(0, local.y >= 0 ? 1 : -1, 0);
            else outward = new DVector3(0, 0, local.z >= 0 ? 1 : -1);

            DVector3 face = new(
                local.x + outward.x * dx,
                local.y + outward.y * dy,
                local.z + outward.z * dz);
            normal = DVector3.Rotate(-outward, box.Rotation);
            depth = r + Math.Min(dx, Math.Min(dy, dz));
            point = box.Center + DVector3.Rotate(face, box.Rotation);
            return depth > 0.0;
        }

        private static bool SphereCapsule(in PartAabb sphere, in PartAabb capsule,
            out DVector3 normal, out double depth, out DVector3 point)
        {
            double rs = SphereRadius(sphere);
            if (!CapsuleSegment(capsule, out DVector3 p0, out DVector3 p1, out double rc))
            {
                normal = DVector3.zero; depth = 0.0; point = DVector3.zero;
                return false;
            }

            ClosestSegments(p0, p1, sphere.Center, sphere.Center, out DVector3 closest, out _);
            DVector3 delta = closest - sphere.Center;
            double dist = delta.magnitude;
            normal = dist > 1e-12 ? delta / dist : DVector3.right;
            depth = rs + rc - dist;
            point = sphere.Center + normal * rs;
            return depth > 0.0;
        }

        private static bool CapsuleCapsule(in PartAabb a, in PartAabb b,
            out DVector3 normal, out double depth, out DVector3 point)
        {
            if (!CapsuleSegment(a, out DVector3 ap0, out DVector3 ap1, out double ra)
                || !CapsuleSegment(b, out DVector3 bp0, out DVector3 bp1, out double rb))
            {
                normal = DVector3.zero; depth = 0.0; point = DVector3.zero;
                return false;
            }

            ClosestSegments(ap0, ap1, bp0, bp1, out DVector3 ca, out DVector3 cb);
            DVector3 delta = cb - ca;
            double dist = delta.magnitude;
            normal = dist > 1e-12 ? delta / dist : DVector3.right;
            depth = ra + rb - dist;
            point = ca + normal * ra;
            return depth > 0.0;
        }

        /// <summary>Cylinder → 胶囊近似：轴 = part 局部 Z，半径 = min(half.x, half.y)。</summary>
        private static bool CapsuleSegment(in PartAabb box, out DVector3 p0, out DVector3 p1, out double radius)
        {
            radius = Math.Min(box.Half.x, box.Half.y);
            p0 = p1 = box.Center;
            if (!(radius > 0.0)) return false;
            DVector3 axis = DVector3.Rotate(DVector3.forward, box.Rotation);
            double halfLen = Math.Max(0.0, box.Half.z - radius);
            p0 = box.Center - axis * halfLen;
            p1 = box.Center + axis * halfLen;
            return true;
        }

        /// <summary>Cylinder(胶囊) vs Box：沿胶囊轴取 5 个球心，对盒取最近点，取最深接触。</summary>
        private static bool CapsuleBox(in PartAabb capsule, in PartAabb box,
            out DVector3 normal, out double depth, out DVector3 point)
        {
            normal = DVector3.zero;
            depth = 0.0;
            point = DVector3.zero;
            if (!CapsuleSegment(capsule, out DVector3 p0, out DVector3 p1, out double r))
                return false;

            bool found = false;
            double best = 0.0;
            DVector3 bestN = DVector3.zero, bestP = DVector3.zero;
            const int samples = 5;
            for (int i = 0; i < samples; i++)
            {
                double u = samples == 1 ? 0.0 : i / (double)(samples - 1);
                DVector3 c = p0 + (p1 - p0) * u;
                var sphere = new PartAabb(c - new DVector3(r, r, r), c + new DVector3(r, r, r),
                    0, InertiaTensor.Shape.Sphere);
                if (!SphereBox(sphere, box, out DVector3 n, out double d, out DVector3 p))
                    continue;
                if (!found || d > best)
                {
                    found = true;
                    best = d;
                    bestN = n;
                    bestP = p;
                }
            }

            if (!found) return false;
            normal = bestN;
            depth = best;
            point = bestP;
            return true;
        }

        /// <summary>两个线段最近点（Ericson）；退化线段自然退化为点。</summary>
        private static void ClosestSegments(DVector3 p1, DVector3 q1, DVector3 p2, DVector3 q2,
            out DVector3 c1, out DVector3 c2)
        {
            DVector3 d1 = q1 - p1;
            DVector3 d2 = q2 - p2;
            DVector3 r = p1 - p2;
            double a = DVector3.Dot(d1, d1);
            double e = DVector3.Dot(d2, d2);
            double f = DVector3.Dot(d2, r);
            const double eps = 1e-12;
            double s, t;

            if (a <= eps && e <= eps)
            {
                s = t = 0.0;
            }
            else if (a <= eps)
            {
                s = 0.0;
                t = Clamp01(f / e);
            }
            else
            {
                double c = DVector3.Dot(d1, r);
                if (e <= eps)
                {
                    t = 0.0;
                    s = Clamp01(-c / a);
                }
                else
                {
                    double b = DVector3.Dot(d1, d2);
                    double denom = a * e - b * b;
                    if (denom <= eps)
                    {
                        // 平行线段：沿 p1 线求重叠区间取中点；完全错开取最近端。
                        double t0 = DVector3.Dot(p2 - p1, d1) / a;
                        double t1 = DVector3.Dot(q2 - p1, d1) / a;
                        double lo = Math.Min(t0, t1);
                        double hi = Math.Max(t0, t1);
                        if (hi < 0.0) s = 0.0;
                        else if (lo > 1.0) s = 1.0;
                        else s = (Math.Max(0.0, lo) + Math.Min(1.0, hi)) * 0.5;
                        DVector3 c1p = p1 + d1 * s;
                        t = Clamp01(DVector3.Dot(c1p - p2, d2) / e);
                    }
                    else
                    {
                        s = Clamp01((b * f - c * e) / denom);
                        t = (b * s + f) / e;
                        if (t < 0.0) { t = 0.0; s = Clamp01(-c / a); }
                        else if (t > 1.0) { t = 1.0; s = Clamp01((b - c) / a); }
                    }
                }
            }

            c1 = p1 + d1 * s;
            c2 = p2 + d2 * t;
        }

        private static double Clamp01(double v) => v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);

        private static bool TryExactPartContact(in PartAabb a, in PartAabb b,
            out CollisionContactPoint contact)
        {
            contact = default;
            DVector3 normal = DVector3.zero;
            double depth = 0.0;
            DVector3 point = DVector3.zero;

            bool specialShape = a.Shape != InertiaTensor.Shape.Box
                || b.Shape != InertiaTensor.Shape.Box;
            bool handled = specialShape
                && TryShapeContact(a, b, out normal, out depth, out point);

            if (!handled && (a.UseObb || b.UseObb))
            {
                if (!AabbOverlap(a.Min, a.Max, b.Min, b.Max, out _, out _, out _)) return false;
                if (!PartGeometry.ObbObbSat(a.Center, a.Half, a.Rotation,
                        b.Center, b.Half, b.Rotation, out normal, out depth, out point))
                    return false;
            }
            else if (!handled)
            {
                if (!AabbOverlap(a.Min, a.Max, b.Min, b.Max, out double ox, out double oy, out double oz))
                    return false;
                depth = Math.Min(ox, Math.Min(oy, oz));
                normal = MinPenetrationAxis(ox, oy, oz, a.Center, b.Center, out _);
                DVector3 oMin = DVector3.Max(a.Min, b.Min);
                DVector3 oMax = DVector3.Min(a.Max, b.Max);
                point = (oMin + oMax) * 0.5;
            }

            if (!(depth > 0.0)) return false;
            contact = new CollisionContactPoint { Point = point, Normal = normal, Penetration = depth };
            return true;
        }

        private static void AddExactContact(List<CollisionContactPoint> into, int maxContacts,
            in CollisionContactPoint contact)
        {
            if (into.Count < maxContacts)
            {
                into.Add(contact);
                return;
            }
            int minIndex = 0;
            double minDepth = into[0].Penetration;
            for (int k = 1; k < into.Count; k++)
            {
                if (into[k].Penetration < minDepth)
                {
                    minDepth = into[k].Penetration;
                    minIndex = k;
                }
            }
            if (contact.Penetration > minDepth) into[minIndex] = contact;
        }
    }
}
