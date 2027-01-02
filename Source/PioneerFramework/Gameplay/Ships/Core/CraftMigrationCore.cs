using System;
using System.Collections.Generic;
using System.Numerics;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 迁移/共享地图的纯核失败原因。定位到具体格/Thing，UI 可在对应位置说明原因。
    /// 只描述“规划阶段能确定”的失败；运行期异常统一由 CraftMapMigration 的整体回滚兜底。
    /// </summary>
    public enum CraftMigrationFailureCode
    {
        None = 0,
        InvalidRequest,
        SourceCellOutOfBounds,
        TargetCellOutOfBounds,
        TargetCellBlocked,
        DuplicateTargetCell,
        CrossBoundaryThing,
        UnsupportedThing,
        UnsupportedZone,
        SourceMismatch,
        ChannelDisconnected
    }

    public sealed class CraftMigrationFailure
    {
        public CraftMigrationFailureCode code;
        public string thingId = "";
        public int sourceX;
        public int sourceZ;
        public int targetX;
        public int targetZ;
        public string message = "";

        public override string ToString() => $"{code}: {message}";
    }

    /// <summary>
    /// 船体局部格 ↔ 地图格的纯变换。约定与 DockMapPlanner.RotateCell / CraftMapMath.RotateCell 完全一致：
    /// yawSteps=1 时局部 (x,z) → 地图 (z,-x)，即整船在格网上顺时针转 90°（x 东、z 北）。
    /// 为什么单独有纯核版：Core 目录会被纯测试链入，不能引用 Verse 的 CraftMapMath。
    /// </summary>
    public readonly struct CraftGridTransform : IEquatable<CraftGridTransform>
    {
        public readonly int originX;
        public readonly int originZ;
        public readonly int yawSteps;

        public CraftGridTransform(int originX, int originZ, int yawSteps)
        {
            this.originX = originX;
            this.originZ = originZ;
            this.yawSteps = CraftMigrationCore.NormalizeYaw(yawSteps);
        }

        public DockCell LocalToMap(int localX, int localZ)
        {
            (int x, int z) = CraftMigrationCore.RotateCell(localX, localZ, yawSteps);
            return new DockCell(originX + x, originZ + z);
        }

        public DockCell LocalToMap(DockCell local) => LocalToMap(local.x, local.z);

        public DockCell MapToLocal(int mapX, int mapZ)
        {
            (int x, int z) = CraftMigrationCore.InverseRotateCell(mapX - originX, mapZ - originZ, yawSteps);
            return new DockCell(x, z);
        }

        public DockCell MapToLocal(DockCell cell) => MapToLocal(cell.x, cell.z);

        /// <summary>本船地图格 → 另一套船体变换下的地图格（经局部格中转）。</summary>
        public DockCell MapToMap(CraftGridTransform target, DockCell mapCell)
        {
            DockCell local = MapToLocal(mapCell);
            return target.LocalToMap(local);
        }

        /// <summary>本图上的建筑/物品朝向（Rot4.AsInt 0..3）→ 目标图上的朝向。</summary>
        public int MapToMapRotation(CraftGridTransform target, int sourceMapRotation)
            => CraftMigrationCore.NormalizeYaw(sourceMapRotation - yawSteps + target.yawSteps);

        public bool Equals(CraftGridTransform other)
            => originX == other.originX && originZ == other.originZ && yawSteps == other.yawSteps;

        public override bool Equals(object? obj) => obj is CraftGridTransform other && Equals(other);
        public override int GetHashCode() => ((originX * 397) ^ originZ) * 31 + yawSteps;
        public override string ToString() => $"origin=({originX},{originZ}) yaw={yawSteps}";
    }

    public sealed class CraftMigrationCell
    {
        public DockCell source;
        public DockCell target;
    }

    /// <summary>一个 Thing 在源图上的状态（由运行时从实际 Thing 读取，纯核不碰 Verse）。</summary>
    public sealed class CraftMigrationThingInput
    {
        public string thingId = "";
        public DockCell position;
        /// <summary>源图上的 Rot4.AsInt（0=北,1=东,2=南,3=西）。</summary>
        public int rotation;
        /// <summary>源图上 Thing.OccupiedRect() 的全部格；空时退化为 position 单格。</summary>
        public List<DockCell> footprint = new();
        /// <summary>false = 该 Thing 不允许安全迁移（第三方特殊状态等），规划直接拒绝。</summary>
        public bool migratable = true;
        public string rejectReason = "";
    }

    /// <summary>规划结果里的一个 Thing：源/目标锚点、朝向与完整占地格（目标占地 = 源占地的逐格旋转映射）。</summary>
    public sealed class CraftMigrationThing
    {
        public string thingId = "";
        public DockCell sourcePosition;
        public DockCell targetPosition;
        public int sourceRotation;
        public int targetRotation;
        public List<DockCell> sourceFootprint = new();
        public List<DockCell> targetFootprint = new();
    }

    public sealed class CraftMigrationPlanRequest
    {
        public string operationId = "";
        public int craftId = -1;
        public int sourceMapId = -1;
        public int targetMapId = -1;
        public int sourceMapWidth;
        public int sourceMapHeight;
        public int targetMapWidth;
        public int targetMapHeight;
        public CraftGridTransform source;
        public CraftGridTransform target;

        /// <summary>本船在源图上归属的甲板格（必须整体迁移）。</summary>
        public List<DockCell> sourceCells = new();

        /// <summary>目标图上不可覆盖的格：站体/他船归属格、任何 Thing 占格、屋顶、非太空地形。</summary>
        public List<DockCell> targetBlockedCells = new();

        public List<CraftMigrationThingInput> things = new();

        /// <summary>运行时预检得到的拒绝原因（如不支持的区划类型），原样并入失败列表。</summary>
        public List<CraftMigrationFailure> preflightFailures = new();
    }

    public sealed class CraftMigrationPlan
    {
        public string operationId = "";
        public int craftId = -1;
        public int sourceMapId = -1;
        public int targetMapId = -1;
        public CraftGridTransform source;
        public CraftGridTransform target;
        public List<CraftMigrationCell> cells = new();
        public List<CraftMigrationThing> things = new();
        public List<CraftMigrationFailure> failures = new();
        public bool truncated;

        public bool Success => failures.Count == 0;

        public DockCell? FindTarget(DockCell sourceCell)
        {
            for (int i = 0; i < cells.Count; i++)
                if (cells[i].source.Equals(sourceCell)) return cells[i].target;
            return null;
        }
    }

    /// <summary>
    /// 迁移规划纯核（交接稿 §5.3/§5.5）。只做“平移 + 90° 整数倍旋转”的格映射与冲突判定：
    /// · 源甲板格必须整体映射到目标图内、目标格互不重复且未被占用；
    /// · 任何 Thing 的完整占地必须落在本船甲板格内（跨边界建筑/物体 = 拒绝并给出位置，绝不裁剪）；
    /// · 朝向随船体 yaw 一起旋转（Rot4 顺时针步进）。
    /// 本核不读写任何世界状态；运行时预检与整体事务以同一份映射执行并在失败时回滚。
    /// </summary>
    public static class CraftMigrationCore
    {
        public const int DefaultMaxFailures = 32;

        public static int NormalizeYaw(int yawSteps) => ((yawSteps % 4) + 4) % 4;

        /// <summary>与 DockMapPlanner.RotateCell 同一约定：1 → (z,-x)。</summary>
        public static (int x, int z) RotateCell(int x, int z, int yawSteps)
        {
            return NormalizeYaw(yawSteps) switch
            {
                1 => (z, -x),
                2 => (-x, -z),
                3 => (-z, x),
                _ => (x, z)
            };
        }

        public static (int x, int z) InverseRotateCell(int x, int z, int yawSteps)
        {
            return NormalizeYaw(yawSteps) switch
            {
                1 => (-z, x),
                2 => (-x, -z),
                3 => (z, -x),
                _ => (x, z)
            };
        }

        /// <summary>源图上的 Rot4 步进 + 船体 yaw → 目标图上的 Rot4 步进。</summary>
        public static int RotateRotation(int rotationSteps, int yawSteps)
            => NormalizeYaw(NormalizeYaw(rotationSteps) + NormalizeYaw(yawSteps));

        public static int UnrotateRotation(int rotationSteps, int yawSteps)
            => NormalizeYaw(NormalizeYaw(rotationSteps) - NormalizeYaw(yawSteps));

        /// <summary>把一张图上的格集合按源/目标船体变换整体映射。</summary>
        public static List<DockCell> MapCells(CraftGridTransform source, CraftGridTransform target,
            IEnumerable<DockCell> sourceCells)
        {
            var result = new List<DockCell>();
            if (sourceCells == null) return result;
            foreach (DockCell cell in sourceCells) result.Add(source.MapToMap(target, cell));
            return result;
        }

        /// <summary>目标格是否全部在目标图边界内；返回第一个越界格。</summary>
        public static bool AllInBounds(IEnumerable<DockCell> cells, int width, int height, out DockCell offender)
        {
            offender = default;
            if (cells == null) return true;
            foreach (DockCell c in cells)
            {
                if (c.x < 0 || c.z < 0 || c.x >= width || c.z >= height)
                {
                    offender = c;
                    return false;
                }
            }
            return true;
        }

        public static CraftMigrationPlan Plan(CraftMigrationPlanRequest? request)
        {
            var plan = new CraftMigrationPlan();
            if (request == null)
            {
                AddFailure(plan, new CraftMigrationFailure
                {
                    code = CraftMigrationFailureCode.InvalidRequest,
                    message = "缺少迁移请求。"
                });
                return plan;
            }

            plan.operationId = request.operationId ?? "";
            plan.craftId = request.craftId;
            plan.sourceMapId = request.sourceMapId;
            plan.targetMapId = request.targetMapId;
            plan.source = request.source;
            plan.target = request.target;

            if (request.sourceCells == null || request.sourceCells.Count == 0)
                AddFailure(plan, new CraftMigrationFailure
                {
                    code = CraftMigrationFailureCode.InvalidRequest,
                    message = "本船在源图上没有已归属甲板格，无法按位置迁移。"
                });

            var region = new HashSet<DockCell>();
            var ordered = new List<DockCell>();
            if (request.sourceCells != null)
            {
                var seenSource = new HashSet<DockCell>();
                foreach (DockCell cell in request.sourceCells)
                {
                    if (!seenSource.Add(cell)) continue;
                    ordered.Add(cell);
                }
            }
            ordered.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));

            foreach (DockCell sc in ordered)
            {
                if (sc.x < 0 || sc.z < 0 || sc.x >= request.sourceMapWidth || sc.z >= request.sourceMapHeight)
                {
                    AddFailure(plan, new CraftMigrationFailure
                    {
                        code = CraftMigrationFailureCode.SourceCellOutOfBounds, sourceX = sc.x, sourceZ = sc.z,
                        message = $"源甲板格 {sc} 越出源图边界 {request.sourceMapWidth}x{request.sourceMapHeight}。"
                    });
                    continue;
                }
                region.Add(sc);
            }

            var blocked = new HashSet<DockCell>();
            if (request.targetBlockedCells != null)
                foreach (DockCell c in request.targetBlockedCells) blocked.Add(c);

            var targetSeen = new HashSet<DockCell>();
            foreach (DockCell sc in ordered)
            {
                if (!region.Contains(sc)) continue;
                DockCell tc = request.source.MapToMap(request.target, sc);
                if (tc.x < 0 || tc.z < 0 || tc.x >= request.targetMapWidth || tc.z >= request.targetMapHeight)
                {
                    AddFailure(plan, new CraftMigrationFailure
                    {
                        code = CraftMigrationFailureCode.TargetCellOutOfBounds, sourceX = sc.x, sourceZ = sc.z,
                        targetX = tc.x, targetZ = tc.z,
                        message = $"目标格 {tc}（源 {sc}）越出目标图边界 {request.targetMapWidth}x{request.targetMapHeight}，不自动扩图。"
                    });
                    continue;
                }
                if (blocked.Contains(tc))
                {
                    AddFailure(plan, new CraftMigrationFailure
                    {
                        code = CraftMigrationFailureCode.TargetCellBlocked, sourceX = sc.x, sourceZ = sc.z,
                        targetX = tc.x, targetZ = tc.z,
                        message = $"目标格 {tc}（源 {sc}）已被占用：站体/他船/建筑/屋顶/非空地形，不覆盖。"
                    });
                    continue;
                }
                if (!targetSeen.Add(tc))
                {
                    AddFailure(plan, new CraftMigrationFailure
                    {
                        code = CraftMigrationFailureCode.DuplicateTargetCell, sourceX = sc.x, sourceZ = sc.z,
                        targetX = tc.x, targetZ = tc.z,
                        message = $"多个源格映射到同一目标格 {tc}。"
                    });
                    continue;
                }
                plan.cells.Add(new CraftMigrationCell { source = sc, target = tc });
            }

            if (request.things != null)
            {
                foreach (CraftMigrationThingInput input in request.things)
                {
                    if (input == null) continue;
                    if (!input.migratable)
                    {
                        AddFailure(plan, new CraftMigrationFailure
                        {
                            code = CraftMigrationFailureCode.UnsupportedThing, thingId = input.thingId ?? "",
                            sourceX = input.position.x, sourceZ = input.position.z,
                            message = string.IsNullOrEmpty(input.rejectReason)
                                ? $"Thing {input.thingId} 不允许安全迁移。"
                                : $"Thing {input.thingId} 不允许安全迁移：{input.rejectReason}"
                        });
                        continue;
                    }

                    var footprint = new HashSet<DockCell>();
                    if (input.footprint != null)
                        foreach (DockCell c in input.footprint) footprint.Add(c);
                    if (footprint.Count == 0) footprint.Add(input.position);
                    footprint.Add(input.position); // 锚点一定属于本 Thing；否则朝向/落点无法核对。

                    DockCell badCell = default;
                    bool crossBoundary = false;
                    foreach (DockCell fc in footprint)
                    {
                        if (region.Contains(fc)) continue;
                        badCell = fc;
                        crossBoundary = true;
                        break;
                    }
                    if (crossBoundary)
                    {
                        AddFailure(plan, new CraftMigrationFailure
                        {
                            code = CraftMigrationFailureCode.CrossBoundaryThing, thingId = input.thingId ?? "",
                            sourceX = badCell.x, sourceZ = badCell.z,
                            message = $"Thing {input.thingId} 的占地格 {badCell} 不在本船归属甲板内（跨边界建筑/物体），迁移会裁剪或吞并，已拒绝。"
                        });
                        continue;
                    }

                    var targetFootprint = new List<DockCell>();
                    foreach (DockCell fc in footprint)
                        targetFootprint.Add(request.source.MapToMap(request.target, fc));
                    targetFootprint.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));

                    DockCell sourcePos = input.position;
                    DockCell targetPos = request.source.MapToMap(request.target, sourcePos);
                    if (!targetFootprint.Contains(targetPos))
                    {
                        AddFailure(plan, new CraftMigrationFailure
                        {
                            code = CraftMigrationFailureCode.CrossBoundaryThing, thingId = input.thingId ?? "",
                            sourceX = sourcePos.x, sourceZ = sourcePos.z, targetX = targetPos.x, targetZ = targetPos.z,
                            message = $"Thing {input.thingId} 映射后的锚点 {targetPos} 不在其占地内（源占地不完整）。"
                        });
                        continue;
                    }

                    var sourceFootprint = new List<DockCell>(footprint);
                    sourceFootprint.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
                    targetFootprint.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
                    plan.things.Add(new CraftMigrationThing
                    {
                        thingId = input.thingId ?? "",
                        sourcePosition = sourcePos,
                        targetPosition = targetPos,
                        sourceRotation = NormalizeYaw(input.rotation),
                        targetRotation = request.source.MapToMapRotation(request.target, NormalizeYaw(input.rotation)),
                        sourceFootprint = sourceFootprint,
                        targetFootprint = targetFootprint
                    });
                }
            }

            if (request.preflightFailures != null)
                foreach (CraftMigrationFailure failure in request.preflightFailures)
                    if (failure != null) AddFailure(plan, failure);

            return plan;
        }

        private static void AddFailure(CraftMigrationPlan plan, CraftMigrationFailure failure)
        {
            if (plan.failures.Count >= DefaultMaxFailures)
            {
                plan.truncated = true;
                return;
            }
            plan.failures.Add(failure);
        }

        /// <summary>核对运行期实际落位占地与规划期望是否同一集合（逐格一致，不依赖枚举顺序）。</summary>
        public static bool FootprintMatches(IEnumerable<DockCell>? expected, IEnumerable<DockCell>? actual)
        {
            var a = new HashSet<DockCell>();
            if (expected != null) foreach (DockCell c in expected) a.Add(c);
            var b = new HashSet<DockCell>();
            if (actual != null) foreach (DockCell c in actual) b.Add(c);
            return a.SetEquals(b);
        }

        /// <summary>占地是否为轴对齐实心矩形（用于测试核对 90° 旋转后尺寸交换）。</summary>
        public static bool IsAxisAlignedRectangle(IEnumerable<DockCell>? cells)
        {
            var set = new HashSet<DockCell>();
            if (cells != null) foreach (DockCell c in cells) set.Add(c);
            if (set.Count == 0) return false;
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (DockCell c in set)
            {
                if (c.x < minX) minX = c.x;
                if (c.z < minZ) minZ = c.z;
                if (c.x > maxX) maxX = c.x;
                if (c.z > maxZ) maxZ = c.z;
            }
            long area = (long)(maxX - minX + 1) * (maxZ - minZ + 1);
            return area == set.Count;
        }

        /// <summary>
        /// 可通行通道连通性：主船甲板格必须能只经“甲板/通道/来船甲板”四邻接走到来船甲板格。
        /// 为什么放在规划里：通道格是取整后得到的，接口贴边时可能和任一侧甲板差一格；不连通就不是真可通行。
        /// </summary>
        public static bool AreChannelCellsConnected(IEnumerable<DockCell>? hostCells, IEnumerable<DockCell>? visitorCells,
            IEnumerable<DockCell>? channelCells)
        {
            var host = new HashSet<DockCell>();
            if (hostCells != null) foreach (DockCell c in hostCells) host.Add(c);
            var visitor = new HashSet<DockCell>();
            if (visitorCells != null) foreach (DockCell c in visitorCells) visitor.Add(c);
            if (host.Count == 0 || visitor.Count == 0) return false;
            var walkable = new HashSet<DockCell>(host);
            walkable.UnionWith(visitor);
            if (channelCells != null) foreach (DockCell c in channelCells) walkable.Add(c);

            var visited = new HashSet<DockCell>();
            var queue = new Queue<DockCell>();
            foreach (DockCell c in host)
                if (visited.Add(c)) queue.Enqueue(c);
            while (queue.Count > 0)
            {
                DockCell cur = queue.Dequeue();
                if (visitor.Contains(cur)) return true;
                TryWalk(cur.x + 1, cur.z);
                TryWalk(cur.x - 1, cur.z);
                TryWalk(cur.x, cur.z + 1);
                TryWalk(cur.x, cur.z - 1);
            }
            return false;

            void TryWalk(int x, int z)
            {
                var next = new DockCell(x, z);
                if (!walkable.Contains(next) || !visited.Add(next)) return;
                queue.Enqueue(next);
            }
        }

        /// <summary>把一张图上的 Rot4 朝向换成另一张图上的朝向（源图 Rot4 步进 → 目标图 Rot4 步进）。</summary>
        public static int MapRotation(CraftGridTransform source, CraftGridTransform target, int sourceMapRotation)
            => source.MapToMapRotation(target, sourceMapRotation);
    }

    /// <summary>
    /// 对接姿态的坐标适配（纯核）。DockPlanner 在“主船局部格网”里给出 candidate，
    /// 但共享地图要落到“保留地图的格网”里：
    /// · 主船相对其地图有 yawSteps 时，offset/接口位置/通道方向都要先转到地图格网；
    /// · 两艘普通船也可以反过来保留来船的地图（主船搬入来船图），这时要先把 candidate 镜像到对方局部系。
    /// 约定：互逆变换与 DockPlanner.TryMapAlignment / DockMapPlanner.RotateCell 完全一致。
    /// </summary>
    public static class CraftDockingFrame
    {
        public static Vector3 RotateHorizontal(Vector3 v, int yawSteps)
        {
            return CraftMigrationCore.NormalizeYaw(yawSteps) switch
            {
                1 => new Vector3(v.Z, v.Y, -v.X),
                2 => new Vector3(-v.X, v.Y, -v.Z),
                3 => new Vector3(-v.Z, v.Y, v.X),
                _ => v
            };
        }

        public static Quaternion YawQuat(int yawSteps)
            => Quaternion.CreateFromAxisAngle(Vector3.UnitY, CraftMigrationCore.NormalizeYaw(yawSteps) * MathF.PI * 0.5f);

        /// <summary>
        /// 把“船体局部系”的 candidate 转到“保留地图的格网系”。返回的 candidate 可直接喂给
        /// DockMapPlanner.PlanIntoExistingMap(..., hostOriginX, hostOriginZ, ...) 与 ChannelCells。
        /// 物理相对姿态不变：只做整格网旋转，不改 gap/roll。
        /// </summary>
        public static DockCandidate ToMapFrame(DockCandidate candidate, int mapYawSteps)
        {
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            int yaw = CraftMigrationCore.NormalizeYaw(mapYawSteps);
            if (yaw == 0) return candidate;
            Quaternion yawQ = YawQuat(yaw);
            return new DockCandidate
            {
                hostInterface = RotateInterface(candidate.hostInterface, yaw),
                visitorInterface = candidate.visitorInterface,
                visitorPosition = RotateHorizontal(candidate.visitorPosition, yaw),
                visitorRotation = ShipMath.SafeNormalize(yawQ * candidate.visitorRotation),
                channelLength = candidate.channelLength,
                channelWidth = candidate.channelWidth,
                channelHeight = candidate.channelHeight,
                channelCenter = RotateHorizontal(candidate.channelCenter, yaw),
                channelRotation = ShipMath.SafeNormalize(yawQ * candidate.channelRotation),
                traversable = candidate.traversable,
                mapAligned = candidate.mapAligned,
                yawSteps = CraftMigrationCore.NormalizeYaw(candidate.yawSteps + yaw),
                offsetX = CraftMigrationCore.RotateCell(candidate.offsetX, candidate.offsetZ, yaw).x,
                offsetZ = CraftMigrationCore.RotateCell(candidate.offsetX, candidate.offsetZ, yaw).z,
                hostFoldStates = candidate.hostFoldStates,
                visitorFoldStates = candidate.visitorFoldStates,
                score = candidate.score
            };
        }

        private static DockInterface RotateInterface(DockInterface iface, int yaw)
        {
            if (iface == null) return null!;
            Quaternion yawQ = YawQuat(yaw);
            return new DockInterface
            {
                craftKey = iface.craftKey,
                ownerPartId = iface.ownerPartId,
                interfaceId = iface.interfaceId,
                key = iface.key,
                definition = iface.definition,
                localPosition = RotateHorizontal(iface.localPosition, yaw),
                localRotation = ShipMath.SafeNormalize(yawQ * iface.localRotation),
                localNormal = RotateHorizontal(iface.localNormal, yaw),
                localRight = RotateHorizontal(iface.localRight, yaw),
                localUp = RotateHorizontal(iface.localUp, yaw)
            };
        }

        /// <summary>offset 在旋转后的新系里的值：offset' = R(yaw) * offset。</summary>
        public static (int x, int z) RotateOffset(int offsetX, int offsetZ, int yawSteps)
            => CraftMigrationCore.RotateCell(offsetX, offsetZ, yawSteps);

        /// <summary>
        /// 主船在来船局部系里的偏移。原式：p_host = offset + R(yaw) * p_visitor。
        /// 反解：p_visitor = -R(-yaw) * offset + R(-yaw) * p_host，所以 offset' = -R(-yaw)*offset，yaw' = -yaw。
        /// </summary>
        public static (int x, int z) InvertOffset(int offsetX, int offsetZ, int yawSteps)
        {
            int invYaw = CraftMigrationCore.NormalizeYaw(-CraftMigrationCore.NormalizeYaw(yawSteps));
            (int x, int z) r = CraftMigrationCore.RotateCell(offsetX, offsetZ, invYaw);
            return (-r.x, -r.z);
        }

        /// <summary>
        /// 把 candidate 镜像到“来船局部系”（保留来船地图、主船搬入时用）。镜像后：
        /// hostInterface = 原来船接口（仍在自己局部系原点），visitorInterface = 原主船接口；
        /// yaw/offset = 原主船在来船系里的姿态。几何等价，物理相对姿态不变。
        /// </summary>
        public static DockCandidate Mirror(DockCandidate candidate)
        {
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            int c = CraftMigrationCore.NormalizeYaw(candidate.yawSteps);
            int invYaw = CraftMigrationCore.NormalizeYaw(-c);
            (int ox, int oz) = InvertOffset(candidate.offsetX, candidate.offsetZ, c);
            Vector3 invPos = -RotateHorizontal(candidate.visitorPosition, invYaw);
            Quaternion invRot = ShipMath.SafeNormalize(Quaternion.Inverse(candidate.visitorRotation));
            Quaternion yawQ = YawQuat(invYaw);
            Vector3 channelCenter = invPos + RotateHorizontal(candidate.channelCenter - candidate.visitorPosition, invYaw);
            return new DockCandidate
            {
                hostInterface = candidate.visitorInterface,
                visitorInterface = candidate.hostInterface,
                visitorPosition = invPos,
                visitorRotation = invRot,
                channelLength = candidate.channelLength,
                channelWidth = candidate.channelWidth,
                channelHeight = candidate.channelHeight,
                channelCenter = channelCenter,
                channelRotation = ShipMath.SafeNormalize(yawQ * candidate.channelRotation),
                traversable = candidate.traversable,
                mapAligned = candidate.mapAligned,
                yawSteps = invYaw,
                offsetX = ox,
                offsetZ = oz,
                hostFoldStates = candidate.visitorFoldStates,
                visitorFoldStates = candidate.hostFoldStates,
                score = candidate.score
            };
        }
    }
}
