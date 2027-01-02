using System;
using System.Collections.Generic;
using System.Numerics;

namespace PioneerFramework.Ships
{
    public enum DockMode
    {
        Traversable = 0,
        Mechanical = 1
    }

    [Flags]
    public enum DockTransferCapabilities
    {
        None = 0,
        Power = 1,
        Fuel = 2,
        Cargo = 4,
        Crew = 8,
        /// <summary>
        /// T5/T6 人员接驳：按真实容器交接人员（无图艇↔站用同一套持有者事务），
        /// **不**赋予跨图步行。与 <see cref="Crew"/>（可通行共享图步行）分开判定，
        /// 机械对接永远不得到 Crew；只有两端口都同时支持机械与可通行时才授予 Boarding。
        /// </summary>
        Boarding = 16
    }

    /// <summary>
    /// T5 稳定端口引用：船籍 + 端口稳定 ID。端口 ID 由来源实例（建筑 ThingID 或 Part 实例）保存，
    /// 不能用旋转后的世界位置、列表下标或当前坐标代替。
    /// </summary>
    public readonly struct PortRef : IEquatable<PortRef>
    {
        public readonly int craftId;
        public readonly string portId;

        public PortRef(int craftId, string? portId)
        {
            this.craftId = craftId;
            this.portId = portId ?? "";
        }

        public bool IsValid => craftId > 0 && !string.IsNullOrWhiteSpace(portId);

        public bool Equals(PortRef other) => craftId == other.craftId && string.Equals(portId, other.portId, StringComparison.Ordinal);
        public override bool Equals(object? obj) => obj is PortRef other && Equals(other);
        public override int GetHashCode() => (craftId * 397) ^ StringComparer.Ordinal.GetHashCode(portId ?? "");
        public override string ToString() => $"#{craftId}:{portId}";
        public static bool operator ==(PortRef a, PortRef b) => a.Equals(b);
        public static bool operator !=(PortRef a, PortRef b) => !a.Equals(b);
    }

    public enum DockFailureCode
    {
        None = 0,
        NoDockingInterfaces,
        ModeUnsupported,
        ChannelLengthUnavailable,
        ChannelTooSmall,
        DeckPlaneMismatch,
        GridMisaligned,
        HostCollision,
        VisitorCollision,
        ChannelCollision,
        ApproachBlocked,
        MechanicalOnlyAvailable,
        HostMapOutOfBounds,
        HostMapCellBlocked,
        ChannelBlocked,
        NoMapSpace,
        JointMapTooLarge
    }

    public sealed class DockFailure
    {
        public DockFailureCode code;
        public string hostInterfaceKey = "";
        public string visitorInterfaceKey = "";
        public string craftKey = "";
        public string otherPartId = "";
        public Vector3 position;
        public string message = "";
    }

    public sealed class DockInterface
    {
        public string craftKey = "";
        public string ownerPartId = "";
        public string interfaceId = "";
        /// <summary>T5 稳定端口 ID：船体/建筑/记录登记口 = interfaceId；Part 口 = ownerPartId/interfaceId（唯一来源实例）。</summary>
        public string portId = "";
        public string key = "";
        public CraftPartInterfaceDef definition = null!;
        public Vector3 localPosition;
        public Quaternion localRotation = Quaternion.Identity;
        public Vector3 localNormal = Vector3.UnitY;
        public Vector3 localRight = Vector3.UnitX;
        public Vector3 localUp = Vector3.UnitZ;

        public bool SupportsTraversable => definition.supportsTraversable;
        public bool SupportsMechanical => definition.supportsMechanical;
        public float ChannelMin => definition.channelMinLength;
        public float ChannelMax => definition.channelMaxLength;
        public float Width => definition.width;
        public float Height => definition.height;

        public DockTransferCapabilities Transfers
        {
            get
            {
                DockTransferCapabilities caps = DockTransferCapabilities.None;
                if (definition.sharePower) caps |= DockTransferCapabilities.Power;
                if (definition.shareFuel) caps |= DockTransferCapabilities.Fuel;
                if (definition.shareCargo) caps |= DockTransferCapabilities.Cargo;
                if (definition.supportsTraversable) caps |= DockTransferCapabilities.Crew;
                return caps;
            }
        }
    }

    public sealed class DockRequest
    {
        public string hostCraftKey = "host";
        public string visitorCraftKey = "visitor";
        public DockMode mode = DockMode.Traversable;

        /// <summary>仅当调用方明确允许时，可通行失败后自动改用机械对接；玩家要求通行时默认禁止静默降级。</summary>
        public bool allowMechanicalFallback;

        /// <summary>可选限定接口 key（ownerPartId/interfaceId）；空 = 自动搜索全部兼容接口。</summary>
        public string hostInterfaceKey = "";
        public string visitorInterfaceKey = "";

        /// <summary>T5：可选指定目标口（craftId + 稳定 portId）。先过滤候选再评分；null = 自动选择。</summary>
        public PortRef? hostPort;
        public PortRef? visitorPort;

        public bool tryFoldedConfigurations = true;
        public float maxApproachDistance = 12f;
        public float gapStep = 0.25f;
        public float maxGapSteps = 48f;
        public float tolerance = 0.01f;
    }

    public sealed class DockCandidate
    {
        public DockInterface hostInterface = null!;
        public DockInterface visitorInterface = null!;
        public Vector3 visitorPosition;
        public Quaternion visitorRotation = Quaternion.Identity;
        public float channelLength;
        public float channelWidth;
        public float channelHeight;
        public Vector3 channelCenter;
        public Quaternion channelRotation = Quaternion.Identity;
        public bool traversable;
        public bool mapAligned;
        public int yawSteps;
        public int offsetX;
        public int offsetZ;
        public Dictionary<string, CraftFoldState> hostFoldStates = new(StringComparer.Ordinal);
        public Dictionary<string, CraftFoldState> visitorFoldStates = new(StringComparer.Ordinal);
        public float score;

        public DockTransferCapabilities Transfers => hostInterface.Transfers & visitorInterface.Transfers;
    }

    public sealed class DockSearchResult
    {
        public List<DockCandidate> candidates = new();
        public List<DockFailure> failures = new();
        public bool mechanicalAlternativeAvailable;
        public bool usedMechanicalFallback;

        public DockCandidate? Best => candidates.Count > 0 ? candidates[0] : null;
    }

    /// <summary>一艘船在 3D 中的几何障碍（船体/外部件 OBB，船体局部/世界坐标）。</summary>
    public readonly struct DockObstacle
    {
        public readonly string craftKey;
        public readonly string partId;
        public readonly bool isHull;
        public readonly Obb obb;

        public DockObstacle(string craftKey, string partId, bool isHull, Obb obb)
        {
            this.craftKey = craftKey;
            this.partId = partId;
            this.isHull = isHull;
            this.obb = obb;
        }
    }

    /// <summary>
    /// 物理对接纯核（交接稿 §5.2）：先找兼容接口/合法姿态/通道长度/收拢状态，再做最终姿态、通道与接近路径的
    /// 真实三维碰撞。可通行对接额外要求甲板共面、格网对齐；机械对接允许自由姿态。
    /// 本核不修改任何地图/船体，也不为了塞进地图而移动两船相对位置。
    /// </summary>
    public static class DockPlanner
    {
        private static readonly float[] TraversableRolls = [0f, 90f, 180f, 270f];
        private static readonly float[] MechanicalRolls = [0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f];

        public static DockSearchResult Search(CraftDesign host, string hostKey, CraftDesign visitor, string visitorKey,
            DockRequest request, CraftPartShapeLookup? lookup)
        {
            var result = new DockSearchResult();
            request ??= new DockRequest();
            if (host == null || visitor == null) return result;
            List<DockInterface> hostInterfaces = EnumerateDockingInterfaces(host, hostKey, lookup);
            List<DockInterface> visitorInterfaces = EnumerateDockingInterfaces(visitor, visitorKey, lookup);
            if (hostInterfaces.Count == 0 || visitorInterfaces.Count == 0)
            {
                result.failures.Add(new DockFailure
                {
                    code = DockFailureCode.NoDockingInterfaces,
                    message = hostInterfaces.Count == 0 ? "主船没有对接接口。" : "来船没有对接接口。"
                });
                return result;
            }

            bool foundAnyTraversable = false, foundAnyMechanical = false;
            if (request.mode == DockMode.Traversable)
            {
                int beforeTrav = result.candidates.Count;
                TrySearchMode(host, visitor, hostInterfaces, visitorInterfaces, request, lookup, DockMode.Traversable,
                    result, ref foundAnyTraversable);
                bool anyTraversable = result.candidates.Count > beforeTrav;
                int afterTrav = result.candidates.Count;
                int failuresAfterTrav = result.failures.Count;
                TrySearchMode(host, visitor, hostInterfaces, visitorInterfaces, request, lookup, DockMode.Mechanical,
                    result, ref foundAnyMechanical);
                bool anyMechanical = result.candidates.Count > afterTrav;
                result.mechanicalAlternativeAvailable = anyMechanical && !anyTraversable;
                if (!anyTraversable)
                {
                    if (request.allowMechanicalFallback && anyMechanical)
                    {
                        // 仅调用方明确允许时降级；玩家要求通行时默认不静默改机械。
                        result.usedMechanicalFallback = true;
                    }
                    else
                    {
                        result.candidates.Clear();
                        if (anyMechanical)
                        {
                            result.failures.Add(new DockFailure
                            {
                                code = DockFailureCode.MechanicalOnlyAvailable,
                                message = "没有满足可通行条件的接口/姿态；机械对接可行，但不会静默改成机械对接。"
                            });
                        }
                    }
                }
                else
                {
                    result.candidates.RemoveAll(c => !c.traversable);
                    // 可通行已成功时，机械 roll/姿态产生的碰撞/对齐失败只是备选噪声，不混入结果。
                    if (result.failures.Count > failuresAfterTrav)
                        result.failures.RemoveRange(failuresAfterTrav, result.failures.Count - failuresAfterTrav);
                }
            }
            else
            {
                TrySearchMode(host, visitor, hostInterfaces, visitorInterfaces, request, lookup, DockMode.Mechanical,
                    result, ref foundAnyMechanical);
            }
            result.candidates.Sort((a, b) =>
            {
                int s = a.score.CompareTo(b.score);
                if (s != 0) return s;
                int g = a.channelLength.CompareTo(b.channelLength);
                if (g != 0) return g;
                int k = string.CompareOrdinal(a.hostInterface.key, b.hostInterface.key);
                return k != 0 ? k : string.CompareOrdinal(a.visitorInterface.key, b.visitorInterface.key);
            });
            if (result.candidates.Count > 64) result.candidates.RemoveRange(64, result.candidates.Count - 64);
            return result;
        }

        private static void TrySearchMode(CraftDesign host, CraftDesign visitor, List<DockInterface> hostInterfaces,
            List<DockInterface> visitorInterfaces, DockRequest request, CraftPartShapeLookup? lookup, DockMode mode,
            DockSearchResult result, ref bool foundAny)
        {
            bool traversable = mode == DockMode.Traversable;
            var hostConfigs = FoldConfigs(host, lookup, request.tryFoldedConfigurations);
            var visitorConfigs = FoldConfigs(visitor, lookup, request.tryFoldedConfigurations);
            float[] rolls = traversable ? TraversableRolls : MechanicalRolls;
            var reported = new HashSet<string>(StringComparer.Ordinal);

            foreach (DockInterface hi in hostInterfaces)
            {
                if (!string.IsNullOrEmpty(request.hostInterfaceKey) && hi.key != request.hostInterfaceKey) continue;
                if (request.hostPort.HasValue && !string.IsNullOrEmpty(request.hostPort.Value.portId) &&
                    !string.Equals(hi.portId, request.hostPort.Value.portId, StringComparison.Ordinal)) continue;
                if (traversable && !hi.SupportsTraversable) continue;
                if (!traversable && !hi.SupportsMechanical) continue;
                foreach (DockInterface vi in visitorInterfaces)
                {
                    if (!string.IsNullOrEmpty(request.visitorInterfaceKey) && vi.key != request.visitorInterfaceKey) continue;
                    if (request.visitorPort.HasValue && !string.IsNullOrEmpty(request.visitorPort.Value.portId) &&
                        !string.Equals(vi.portId, request.visitorPort.Value.portId, StringComparison.Ordinal)) continue;
                    if (traversable && !vi.SupportsTraversable) continue;
                    if (!traversable && !vi.SupportsMechanical) continue;
                    float minGap = MathF.Max(hi.ChannelMin, vi.ChannelMin);
                    float maxGap = MathF.Min(hi.ChannelMax, vi.ChannelMax);
                    if (maxGap + 1e-4f < minGap) continue;
                    float channelWidth = MathF.Min(hi.Width, vi.Width);
                    float channelHeight = MathF.Min(hi.Height, vi.Height);
                    if (channelWidth < 0.2f || channelHeight < 0.2f) continue;
                    float step = MathF.Max(0.05f, request.gapStep);
                    int steps = Math.Min((int)MathF.Ceiling(request.maxGapSteps), (int)MathF.Ceiling((maxGap - minGap) / step) + 1);
                    foundAny = true;
                    for (int gi = 0; gi < steps; gi++)
                    {
                        float gap = MathF.Min(maxGap, minGap + gi * step);
                        if (gap < minGap - 1e-4f) continue;
                        foreach (float roll in rolls)
                        {
                            ComputePose(hi, vi, gap, roll, out Vector3 visitorPos, out Quaternion visitorRot);
                            bool aligned = TryMapAlignment(visitorPos, visitorRot, out int yawSteps, out int offX, out int offZ);
                            if (traversable)
                            {
                                if (!aligned)
                                {
                                    ReportOnce(result, reported, new DockFailure
                                    {
                                        code = DockFailureCode.GridMisaligned,
                                        hostInterfaceKey = hi.key, visitorInterfaceKey = vi.key,
                                        message = $"可通行对接要求甲板共面且格网对齐：接口 {hi.key} ↔ {vi.key} 在通道长度 {gap:F2}m 下不满足。"
                                    });
                                    continue;
                                }
                                if (channelWidth < 1f - 1e-3f || channelHeight < 1f - 1e-3f)
                                {
                                    ReportOnce(result, reported, new DockFailure
                                    {
                                        code = DockFailureCode.ChannelTooSmall,
                                        hostInterfaceKey = hi.key, visitorInterfaceKey = vi.key,
                                        message = $"可通行通道截面不足 1 格：{channelWidth:F2}m × {channelHeight:F2}m。"
                                    });
                                    continue;
                                }
                            }
                            foreach (FoldConfig hc in hostConfigs)
                            {
                                foreach (FoldConfig vc in visitorConfigs)
                                {
                                    if (!TryBuildCandidate(host, visitor, hi, vi, visitorPos, visitorRot, gap,
                                            channelWidth, channelHeight, channelCenter: hi.localPosition + hi.localNormal * (gap * 0.5f),
                                            channelRotation: hostInterfacesFrame(hi), mode, aligned, yawSteps, offX, offZ,
                                            hc, vc, lookup, request, out DockCandidate? candidate, out DockFailure? failure))
                                    {
                                        if (failure != null) ReportOnce(result, reported, failure);
                                        continue;
                                    }
                                    if (candidate == null) continue;
                                    candidate.score = gap + (hc.foldedCount + vc.foldedCount) * 0.05f + MathF.Abs(roll) * 1e-4f;
                                    result.candidates.Add(candidate);
                                    if (result.candidates.Count >= 128) return;
                                }
                            }
                        }
                    }
                }
            }
        }

        private static Quaternion hostInterfacesFrame(DockInterface iface) => iface.localRotation;

        private static void ComputePose(DockInterface host, DockInterface visitor, float gap, float rollDegrees,
            out Vector3 visitorPos, out Quaternion visitorRot)
        {
            // 接口零位：X=right, Y=normal, Z=up；对接时来船法线朝向主船法线反向，可绕公共轴滚转。
            Quaternion hostFrame = hostInterfacesFrame(host);
            // 两口相对：法线 Y→−Y，同时保持接口面内“上”方向（Z）不变；绕 X 翻会把甲板倒置。
            // 需要倾斜/倒置的机械对接由 roll（绕法线）与接口自身姿态覆盖。
            Quaternion flip = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI);
            Quaternion visitorFrameWorld = ShipMath.SafeNormalize(hostFrame * flip * ShipMath.RollAroundLocalY(rollDegrees));
            visitorRot = ShipMath.SafeNormalize(visitorFrameWorld * Quaternion.Inverse(visitor.localRotation));
            Vector3 visitorInterfaceWorld = host.localPosition + host.localNormal * gap;
            visitorPos = visitorInterfaceWorld - ShipMath.Rotate(visitor.localPosition, visitorRot);
        }

        private static bool TryBuildCandidate(CraftDesign host, CraftDesign visitor, DockInterface hi, DockInterface vi,
            Vector3 visitorPos, Quaternion visitorRot, float gap, float channelWidth, float channelHeight,
            Vector3 channelCenter, Quaternion channelRotation, DockMode mode, bool aligned, int yawSteps,
            int offX, int offZ, FoldConfig hc, FoldConfig vc, CraftPartShapeLookup? lookup, DockRequest request,
            out DockCandidate? candidate, out DockFailure? failure)
        {
            candidate = null;
            failure = null;
            List<DockObstacle> hostObstacles = BuildObstacles(host, "host", Vector3.Zero, Quaternion.Identity, hc.states, lookup);
            List<DockObstacle> visitorObstacles = BuildObstacles(visitor, "visitor", visitorPos, visitorRot, vc.states, lookup);
            float tol = MathF.Max(0.001f, request.tolerance);
            // 最终姿态：两船任何船体/外部件真实三维碰撞都拒绝。
            foreach (DockObstacle h in hostObstacles)
            {
                foreach (DockObstacle v in visitorObstacles)
                {
                    if (!h.obb.Overlaps(v.obb, tol)) continue;
                    failure = new DockFailure
                    {
                        code = DockFailureCode.HostCollision,
                        hostInterfaceKey = hi.key, visitorInterfaceKey = vi.key,
                        otherPartId = v.partId + " / " + h.partId,
                        position = v.obb.center,
                        message = $"对接最终姿态碰撞：主船 {h.partId} 与来船 {v.partId}（接口 {hi.key} ↔ {vi.key}）。"
                    };
                    return false;
                }
            }
            // 对接通道真实占用。
            Obb channel = new(channelCenter, new Vector3(channelWidth * 0.5f, gap * 0.5f, channelHeight * 0.5f), channelRotation);
            foreach (DockObstacle h in hostObstacles)
            {
                if (h.partId == hi.ownerPartId) continue;
                if (!channel.Overlaps(h.obb, tol)) continue;
                failure = new DockFailure
                {
                    code = DockFailureCode.ChannelCollision, hostInterfaceKey = hi.key, visitorInterfaceKey = vi.key,
                    otherPartId = h.partId, position = channel.center,
                    message = $"对接通道与主船 {h.partId} 碰撞。"
                };
                return false;
            }
            foreach (DockObstacle v in visitorObstacles)
            {
                if (v.partId == vi.ownerPartId) continue;
                if (!channel.Overlaps(v.obb, tol)) continue;
                failure = new DockFailure
                {
                    code = DockFailureCode.ChannelCollision, hostInterfaceKey = hi.key, visitorInterfaceKey = vi.key,
                    otherPartId = v.partId, position = channel.center,
                    message = $"对接通道与来船 {v.partId} 碰撞。"
                };
                return false;
            }
            // 接近路径：从最终姿态向外沿主船接口法线后退采样，检查扫掠碰撞。
            float maxApproach = MathF.Max(0f, request.maxApproachDistance);
            for (float extra = 0f; extra <= maxApproach + 1e-4f; extra = NextApproachSample(extra, maxApproach))
            {
                Vector3 pos = visitorPos + hi.localNormal * extra;
                List<DockObstacle> moving = BuildObstacles(visitor, "visitor", pos, visitorRot, vc.states, lookup);
                foreach (DockObstacle h in hostObstacles)
                {
                    foreach (DockObstacle v in moving)
                    {
                        if (!h.obb.Overlaps(v.obb, tol)) continue;
                        failure = new DockFailure
                        {
                            code = DockFailureCode.ApproachBlocked,
                            hostInterfaceKey = hi.key, visitorInterfaceKey = vi.key,
                            otherPartId = v.partId + " / " + h.partId,
                            position = v.obb.center,
                            message = $"接近路径受阻：距最终位置 {extra:F1}m 时主船 {h.partId} 与来船 {v.partId} 碰撞。"
                        };
                        return false;
                    }
                }
            }
            candidate = new DockCandidate
            {
                hostInterface = hi, visitorInterface = vi,
                visitorPosition = visitorPos, visitorRotation = visitorRot,
                channelLength = gap, channelWidth = channelWidth, channelHeight = channelHeight,
                channelCenter = channelCenter, channelRotation = channelRotation,
                traversable = mode == DockMode.Traversable, mapAligned = aligned,
                yawSteps = yawSteps, offsetX = offX, offsetZ = offZ,
                hostFoldStates = new Dictionary<string, CraftFoldState>(hc.states, StringComparer.Ordinal),
                visitorFoldStates = new Dictionary<string, CraftFoldState>(vc.states, StringComparer.Ordinal)
            };
            return true;
        }

        private static float NextApproachSample(float current, float max)
        {
            if (current >= max - 1e-4f) return max + 1f;
            float next = current < 2f ? current + 0.5f : current < 6f ? current + 1f : current + 2f;
            next = MathF.Min(max, next);
            return next > current + 1e-5f ? next : max + 1f;
        }

        private static void ReportOnce(DockSearchResult result, HashSet<string> seen, DockFailure failure)
        {
            if (failure == null) return;
            string key = failure.code + "|" + failure.hostInterfaceKey + "|" + failure.visitorInterfaceKey + "|" + failure.otherPartId;
            if (seen.Add(key)) result.failures.Add(failure);
        }

        private sealed class FoldConfig
        {
            public string name = "as-is";
            public Dictionary<string, CraftFoldState> states = new(StringComparer.Ordinal);
            public int foldedCount;
        }

        private static List<FoldConfig> FoldConfigs(CraftDesign design, CraftPartShapeLookup? lookup, bool includeFolded)
        {
            var configs = new List<FoldConfig> { new() { name = "as-is" } };
            if (!includeFolded || design == null) return configs;
            var folded = new FoldConfig { name = "all-folded" };
            foreach (PartPlacement p in design.ActiveParts)
            {
                if (lookup == null || !lookup(p.defName, out CraftPartShape shape) || !shape.folds) continue;
                folded.states[p.instanceId] = CraftFoldState.Folded;
                folded.foldedCount++;
            }
            if (folded.foldedCount > 0) configs.Add(folded);
            return configs;
        }

        public static List<DockInterface> EnumerateDockingInterfaces(CraftDesign design, string craftKey,
            CraftPartShapeLookup? lookup)
        {
            var result = new List<DockInterface>();
            if (design == null) return result;
            string hullId = design.hull?.instanceId ?? ShipGeometry.HullPartId;
            AddInterfaces(design, hullId, craftKey, lookup, result, null);
            // 船体/记录登记口优先：与记录口同 id 的 Part 口被抑制（拆掉登记口后旧 Part 口不会复活；
            // 记录里保留禁用墓碑，继续抑制同 id 的 Part 口）。
            var hullIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (DockInterface iface in result)
                if (!string.IsNullOrEmpty(iface.interfaceId)) hullIds.Add(iface.interfaceId);
            foreach (PartPlacement p in design.ActiveParts)
                AddInterfaces(design, p.instanceId, craftKey, lookup, result, hullIds);
            return result;
        }

        private static void AddInterfaces(CraftDesign design, string ownerPartId, string craftKey,
            CraftPartShapeLookup? lookup, List<DockInterface> result, HashSet<string>? suppressedPartIds)
        {
            foreach (ResolvedInterface ri in ShipGeometry.EnumerateInterfaces(design, ownerPartId, lookup))
            {
                if (ri.definition == null || ri.definition.kind != CraftMountKind.Docking) continue;
                bool isHull = string.IsNullOrEmpty(ri.ownerPartId) || ri.ownerPartId == (design.hull?.instanceId ?? ShipGeometry.HullPartId);
                if (!isHull && suppressedPartIds != null && suppressedPartIds.Contains(ri.definition.id)) continue;
                string portId = isHull ? ri.definition.id : ri.ownerPartId + "/" + ri.definition.id;
                result.Add(new DockInterface
                {
                    craftKey = craftKey,
                    ownerPartId = ownerPartId,
                    interfaceId = ri.definition.id,
                    portId = portId,
                    key = ownerPartId + "/" + ri.definition.id,
                    definition = ri.definition,
                    localPosition = ri.worldPosition,
                    localRotation = ri.worldRotation,
                    localNormal = ri.worldNormal,
                    localRight = ri.worldRight,
                    localUp = ri.worldUp
                });
            }
        }

        public static List<DockObstacle> BuildObstacles(CraftDesign design, string craftKey, Vector3 craftPos,
            Quaternion craftRot, Dictionary<string, CraftFoldState>? foldStates, CraftPartShapeLookup? lookup)
        {
            var result = new List<DockObstacle>();
            if (design == null) return result;
            Vector3 hullCenter = craftPos;
            Vector3 hullSize = design.hull?.bounds ?? Vector3.Zero;
            if (hullSize.LengthSquared() > 1e-8f)
                result.Add(new DockObstacle(craftKey, design.hull?.instanceId ?? ShipGeometry.HullPartId, true,
                    Obb.FromCenterSize(hullCenter, hullSize, craftRot)));
            foreach (PartPlacement p in design.ActiveParts)
            {
                if (lookup == null || !lookup(p.defName, out CraftPartShape shape)) continue;
                if (!ShipGeometry.TryResolveWorldRaw(design, p, lookup, out PartWorldTransform world)) continue;
                CraftFoldState state = p.foldState;
                if (foldStates != null && foldStates.TryGetValue(p.instanceId, out CraftFoldState overridden)) state = overridden;
                Vector3 size = state == CraftFoldState.Folded ? shape.FoldedBounds : shape.bounds;
                Vector3 center = craftPos + ShipMath.Rotate(world.position, craftRot);
                Quaternion rot = ShipMath.SafeNormalize(craftRot * world.rotation);
                result.Add(new DockObstacle(craftKey, p.instanceId, false, Obb.FromCenterSize(center, size, rot)));
            }
            return result;
        }

        public static bool TryMapAlignment(Vector3 visitorPos, Quaternion visitorRot, out int yawSteps,
            out int offsetX, out int offsetZ)
        {
            yawSteps = 0; offsetX = 0; offsetZ = 0;
            Vector3 up = ShipMath.Rotate(Vector3.UnitY, visitorRot);
            if (up.Y < 0.9999f) return false; // 甲板不共面（局部 +Y 未对齐主船 +Y）
            if (MathF.Abs(visitorPos.Y) > 0.02f) return false;
            Vector3 forward = ShipMath.Rotate(Vector3.UnitZ, visitorRot);
            float yaw = MathF.Atan2(forward.X, forward.Z) * 180f / MathF.PI;
            float nearest = MathF.Round(yaw / 90f) * 90f;
            float diff = MathF.Abs(ShipGeometry.NormalizeDegrees(yaw - nearest));
            if (diff > 0.25f) return false;
            yawSteps = ((int)MathF.Round(nearest / 90f) % 4 + 4) % 4;
            int rx = (int)MathF.Round(visitorPos.X);
            int rz = (int)MathF.Round(visitorPos.Z);
            if (MathF.Abs(visitorPos.X - rx) > 0.02f || MathF.Abs(visitorPos.Z - rz) > 0.02f) return false;
            offsetX = rx;
            offsetZ = rz;
            return true;
        }
    }

    public readonly struct DockCell : IEquatable<DockCell>
    {
        public readonly int x;
        public readonly int z;
        public DockCell(int x, int z) { this.x = x; this.z = z; }
        public bool Equals(DockCell other) => x == other.x && z == other.z;
        public override bool Equals(object? obj) => obj is DockCell other && Equals(other);
        public override int GetHashCode() => (x * 397) ^ z;
        public override string ToString() => $"({x},{z})";
    }

    public sealed class DockMapPlan
    {
        public bool success;
        public DockFailure? failure;
        public int visitorOriginX;
        public int visitorOriginZ;
        public int yawSteps;
        public List<DockCell> visitorTargetCells = new();
        public List<DockCell> channelCells = new();

        /// <summary>联合地图（若需要新建）：尺寸与两船原点相对联合地图左下角的位置。</summary>
        public int jointWidth;
        public int jointHeight;
        public int hostOriginX;
        public int hostOriginZ;
        public int visitorJointOriginX;
        public int visitorJointOriginZ;
    }

    /// <summary>
    /// 共享地图布局纯核：只按已选定的对接候选做“平移 + 90° 整数倍旋转”的格网落位；
    /// 绝不为了塞进主图而改动对接姿态。主图放不下时明确失败（由上层尝试其他接口/机械对接/联合地图）。
    /// </summary>
    public static class DockMapPlanner
    {
        public static DockMapPlan PlanIntoExistingMap(DockCandidate candidate, int hostMapWidth, int hostMapHeight,
            int hostOriginX, int hostOriginZ, IEnumerable<DockCell>? hostBlockedCells,
            IEnumerable<DockCell>? visitorRelativeCells, IEnumerable<DockCell>? channelBlockedCells = null)
        {
            var plan = new DockMapPlan();
            if (candidate == null || !candidate.mapAligned)
            {
                plan.failure = new DockFailure { code = DockFailureCode.GridMisaligned, message = "对接姿态不是可映射的共面格网姿态。" };
                return plan;
            }
            var blocked = new HashSet<DockCell>();
            if (hostBlockedCells != null) foreach (DockCell c in hostBlockedCells) blocked.Add(c);
            var channelBlock = new HashSet<DockCell>();
            if (channelBlockedCells != null) foreach (DockCell c in channelBlockedCells) channelBlock.Add(c);
            plan.visitorOriginX = hostOriginX + candidate.offsetX;
            plan.visitorOriginZ = hostOriginZ + candidate.offsetZ;
            plan.yawSteps = candidate.yawSteps;
            var targetSet = new HashSet<DockCell>();
            if (visitorRelativeCells != null)
            {
                foreach (DockCell rel in visitorRelativeCells)
                {
                    DockCell local = RotateCell(rel, candidate.yawSteps);
                    var target = new DockCell(plan.visitorOriginX + local.x, plan.visitorOriginZ + local.z);
                    if (target.x < 0 || target.z < 0 || target.x >= hostMapWidth || target.z >= hostMapHeight)
                    {
                        plan.failure = new DockFailure
                        {
                            code = DockFailureCode.HostMapOutOfBounds, position = new Vector3(target.x, 0f, target.z),
                            message = $"主图放不下来船：格 {target} 越界（主图 {hostMapWidth}x{hostMapHeight}）。"
                        };
                        return plan;
                    }
                    if (blocked.Contains(target))
                    {
                        plan.failure = new DockFailure
                        {
                            code = DockFailureCode.HostMapCellBlocked, position = new Vector3(target.x, 0f, target.z),
                            message = $"主图格 {target} 已被占用（站体建筑/其他船只/不可放置），不自动扩图或挪动站体。"
                        };
                        return plan;
                    }
                    targetSet.Add(target);
                    plan.visitorTargetCells.Add(target);
                }
            }
            List<DockCell> channel = ChannelCells(candidate, hostOriginX, hostOriginZ);
            foreach (DockCell c in channel)
            {
                if (c.x < 0 || c.z < 0 || c.x >= hostMapWidth || c.z >= hostMapHeight)
                {
                    plan.failure = new DockFailure
                    {
                        code = DockFailureCode.HostMapOutOfBounds, position = new Vector3(c.x, 0f, c.z),
                        message = $"对接通道格 {c} 越出主图边界。"
                    };
                    return plan;
                }
                // 通道可以覆盖通道格，但不能穿过站体/船只实体（除非是来船落位格本身）。
                if (channelBlock.Contains(c) && !targetSet.Contains(c))
                {
                    plan.failure = new DockFailure
                    {
                        code = DockFailureCode.ChannelBlocked, position = new Vector3(c.x, 0f, c.z),
                        message = $"对接通道格 {c} 被实体占用。"
                    };
                    return plan;
                }
            }
            plan.channelCells = channel;
            plan.success = true;
            return plan;
        }

        /// <summary>按两船实际甲板 + 通道范围计算联合地图尺寸/原点（只在两船现有图都放不下且允许迁移时使用）。</summary>
        public static DockMapPlan PlanJointMap(DockCandidate candidate, IEnumerable<DockCell> hostRelativeCells,
            IEnumerable<DockCell> visitorRelativeCells, int margin = 4)
        {
            var plan = new DockMapPlan();
            if (candidate == null || !candidate.mapAligned)
            {
                plan.failure = new DockFailure { code = DockFailureCode.GridMisaligned, message = "对接姿态不可映射格网。" };
                return plan;
            }
            margin = Math.Max(0, margin);
            var hostSet = new HashSet<DockCell>();
            if (hostRelativeCells != null) foreach (DockCell c in hostRelativeCells) hostSet.Add(c);
            var visitorSet = new HashSet<DockCell>();
            if (visitorRelativeCells != null)
            {
                foreach (DockCell rel in visitorRelativeCells)
                {
                    DockCell local = RotateCell(rel, candidate.yawSteps);
                    visitorSet.Add(new DockCell(candidate.offsetX + local.x, candidate.offsetZ + local.z));
                }
            }
            var channel = ChannelCells(candidate, 0, 0);
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            void Include(DockCell c)
            {
                if (c.x < minX) minX = c.x;
                if (c.z < minZ) minZ = c.z;
                if (c.x > maxX) maxX = c.x;
                if (c.z > maxZ) maxZ = c.z;
            }
            foreach (DockCell c in hostSet) Include(c);
            foreach (DockCell c in visitorSet) Include(c);
            foreach (DockCell c in channel) Include(c);
            if (minX == int.MaxValue)
            {
                plan.failure = new DockFailure { code = DockFailureCode.JointMapTooLarge, message = "没有可用于联合地图的甲板范围。" };
                return plan;
            }
            int width = maxX - minX + 1 + margin * 2;
            int height = maxZ - minZ + 1 + margin * 2;
            plan.jointWidth = width;
            plan.jointHeight = height;
            plan.hostOriginX = margin - minX;
            plan.hostOriginZ = margin - minZ;
            plan.visitorJointOriginX = plan.hostOriginX + candidate.offsetX;
            plan.visitorJointOriginZ = plan.hostOriginZ + candidate.offsetZ;
            plan.visitorOriginX = plan.visitorJointOriginX;
            plan.visitorOriginZ = plan.visitorJointOriginZ;
            plan.yawSteps = candidate.yawSteps;
            foreach (DockCell c in visitorSet)
                plan.visitorTargetCells.Add(new DockCell(c.x + plan.hostOriginX, c.z + plan.hostOriginZ));
            foreach (DockCell c in channel)
                plan.channelCells.Add(new DockCell(c.x + plan.hostOriginX, c.z + plan.hostOriginZ));
            plan.success = true;
            return plan;
        }

        public static DockCell RotateCell(DockCell cell, int yawSteps)
        {
            int steps = ((yawSteps % 4) + 4) % 4;
            return steps switch
            {
                1 => new DockCell(cell.z, -cell.x),
                2 => new DockCell(-cell.x, -cell.z),
                3 => new DockCell(-cell.z, cell.x),
                _ => cell
            };
        }

        public static List<DockCell> ChannelCells(DockCandidate candidate, int hostOriginX, int hostOriginZ)
        {
            var result = new List<DockCell>();
            if (candidate == null) return result;
            Vector3 startLocal = candidate.hostInterface.localPosition;
            Vector3 endLocal = startLocal + candidate.hostInterface.localNormal * candidate.channelLength;
            // 只处理水平通道；垂直/斜通道不产生可步行格（可通行对接已由对齐检查拒绝）。
            float dx = endLocal.X - startLocal.X;
            float dz = endLocal.Z - startLocal.Z;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            if (length < 1e-4f) return result;
            int widthCells = Math.Max(1, Math.Min(4, (int)MathF.Floor(MathF.Min(candidate.channelWidth, candidate.channelHeight) + 0.001f)));
            Vector3 axis = new(dx / length, 0f, dz / length);
            Vector3 lateral = new(-axis.Z, 0f, axis.X);
            int steps = Math.Max(1, (int)MathF.Ceiling(length));
            for (int i = 0; i <= steps; i++)
            {
                float t = length * (i / (float)steps);
                Vector3 p = new(startLocal.X + axis.X * t, 0f, startLocal.Z + axis.Z * t);
                for (int w = 0; w < widthCells; w++)
                {
                    float lateralOffset = (w - (widthCells - 1) * 0.5f) * 1f;
                    float x = p.X + lateral.X * lateralOffset;
                    float z = p.Z + lateral.Z * lateralOffset;
                    var cell = new DockCell(hostOriginX + (int)MathF.Round(x), hostOriginZ + (int)MathF.Round(z));
                    if (!result.Contains(cell)) result.Add(cell);
                }
            }
            return result;
        }
    }
}
