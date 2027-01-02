using System.Collections.Generic;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;
using System.Linq;

namespace PioneerFramework.ShipCoreTests
{
    public sealed class LeadOwnershipRuleTests
    {
        [Fact]
        public void StationDeckOutsideShipyardBecomesStation()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.TerrainChanged, isSpaceMap = true,
                isDeck = true, wasDeck = false, current = OwnershipTarget.None
            });
            Assert.Equal(OwnershipTarget.Station, d.target);
            Assert.True(d.changed);
        }

        [Fact]
        public void ExpandingRegionOverExistingStationDeckDoesNotRewriteOwnership()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.RegionChanged, isSpaceMap = true,
                isDeck = true, wasDeck = true, current = OwnershipTarget.Station,
                inShipyardBuildRegion = true, shipyardStarted = true
            });
            Assert.Equal(OwnershipTarget.Station, d.target);
            Assert.False(d.changed);
        }

        [Fact]
        public void NewDeckOrderInsideStartedShipyardRecordsTargetOnly()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.BlueprintPlaced, isSpaceMap = true,
                isDeck = true, blueprintTargetsDeck = true, current = OwnershipTarget.None,
                inShipyardBuildRegion = true, shipyardStarted = true
            });
            Assert.Equal(OwnershipTarget.Craft, d.target);
            Assert.False(d.changed); // 蓝图阶段只记目标，完工才归属
            Assert.False(d.clearPending);
        }

        [Fact]
        public void PendingShipOrderCompletedInsideActiveRegionGoesToShip()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.TerrainChanged, isSpaceMap = true,
                isDeck = true, wasDeck = false, current = OwnershipTarget.None,
                pendingShipOrder = true, inShipyardBuildRegion = true, shipyardStarted = true
            });
            Assert.Equal(OwnershipTarget.Craft, d.target);
            Assert.True(d.changed);
        }

        [Fact]
        public void CancellingBlueprintClearsPendingWithoutTouchingExistingOwnership()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.BlueprintCancelled, isSpaceMap = true,
                isDeck = true, current = OwnershipTarget.Station, pendingShipOrder = true
            });
            Assert.Equal(OwnershipTarget.Station, d.target);
            Assert.False(d.changed);
            Assert.True(d.clearPending);
        }

        [Fact]
        public void RepairingOrReplacingDeckKeepsOriginalOwner()
        {
            foreach (OwnershipTarget owner in new[] { OwnershipTarget.Station, OwnershipTarget.Craft })
            {
                OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
                {
                    situation = OwnershipSituation.TerrainChanged, isSpaceMap = true,
                    isDeck = true, wasDeck = true, current = owner,
                    inShipyardBuildRegion = true, shipyardStarted = true
                });
                Assert.Equal(owner, d.target);
                Assert.False(d.changed);
            }
        }

        [Fact]
        public void RemovingShipDeckRemovesCellOwnership()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.TerrainChanged, isSpaceMap = true,
                isDeck = false, wasDeck = true, current = OwnershipTarget.Craft
            });
            Assert.Equal(OwnershipTarget.None, d.target);
            Assert.True(d.changed);
        }

        [Fact]
        public void ShipyardFacilityCellsAlwaysBelongToStation()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.TerrainChanged, isSpaceMap = true,
                isDeck = true, wasDeck = true, current = OwnershipTarget.Craft,
                isShipyardAccessCell = true
            });
            Assert.Equal(OwnershipTarget.Station, d.target);
            Assert.True(d.changed);
        }

        [Fact]
        public void PauseAndContactNeverRewriteExistingOwnership()
        {
            foreach (OwnershipSituation situation in new[]
                     {
                         OwnershipSituation.PauseOrResume, OwnershipSituation.ConnectivityChanged,
                         OwnershipSituation.RegionChanged
                     })
            {
                OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
                {
                    situation = situation, isSpaceMap = true, isDeck = true, wasDeck = true,
                    current = OwnershipTarget.Craft, shipyardStarted = true, inShipyardBuildRegion = true
                });
                Assert.Equal(OwnershipTarget.Craft, d.target);
                Assert.False(d.changed);
            }
        }

        [Fact]
        public void GroundOrNonSpaceMapsNeverGetCraftOwnership()
        {
            OwnershipDecision d = CraftOwnershipRules.Decide(new OwnershipQuery
            {
                situation = OwnershipSituation.StationInitialize, isSpaceMap = false,
                isDeck = true, current = OwnershipTarget.None
            });
            Assert.Equal(OwnershipTarget.None, d.target);
            Assert.False(d.changed);
        }
    }

    public sealed class LeadShipGeometryTests
    {
        private static readonly Dictionary<string, CraftPartShape> Shapes = new()
        {
            ["mount"] = new CraftPartShape
            {
                defName = "mount", bounds = new Vector3(2f, 1f, 2f), foldedBounds = new Vector3(2f, 1f, 2f),
                surfaceMountable = true,
                interfaces = new[]
                {
                    new CraftPartInterfaceDef
                    {
                        id = "socket-a", kind = CraftMountKind.Socket, y = 0.5f, normalX = 0f, normalY = 1f, normalZ = 0f,
                        upX = 0f, upY = 0f, upZ = 1f, width = 3f, height = 3f,
                        allowRotation = false, allowContinuousRotation = false,
                        fineOffsetMeters = 0.25f, fineRotationDegrees = 15f
                    }
                }
            },
            ["heavy"] = new CraftPartShape
            {
                defName = "heavy", bounds = new Vector3(2f, 2f, 2f), foldedBounds = new Vector3(2f, 2f, 2f),
                requiresSocket = true, surfaceMountable = true,
                interfaces = System.Array.Empty<CraftPartInterfaceDef>()
            },
            ["wide"] = new CraftPartShape
            {
                defName = "wide", bounds = new Vector3(4f, 2f, 2f), foldedBounds = new Vector3(4f, 2f, 2f),
                requiresSocket = true, surfaceMountable = true,
                interfaces = System.Array.Empty<CraftPartInterfaceDef>()
            },
            ["small"] = new CraftPartShape
            {
                defName = "small", bounds = new Vector3(1f, 1f, 1f), foldedBounds = new Vector3(1f, 1f, 1f),
                surfaceMountable = true, interfaces = System.Array.Empty<CraftPartInterfaceDef>()
            },
            ["radiator"] = new CraftPartShape
            {
                defName = "radiator", bounds = new Vector3(6f, 2f, 1f), foldedBounds = new Vector3(1f, 0.5f, 1f),
                folds = true, deployedClearance = new Vector3(0.5f, 0f, 0f), surfaceMountable = true,
                interfaces = System.Array.Empty<CraftPartInterfaceDef>()
            }
        };

        private static bool Lookup(string name, out CraftPartShape shape)
            => Shapes.TryGetValue(name, out shape);

        private static CraftDesign Hull(float x = 10f, float y = 4f, float z = 10f) => new()
        {
            designId = "test", kind = CraftKind.Ship,
            hull = new CraftHullSpec
            {
                instanceId = "hull", defName = "", bounds = new Vector3(x, y, z), surfaceMountable = true
            }
        };

        [Fact]
        public void FreeSurfaceAttachmentAndParentTransformAreResolvedConsistently()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", Lookup, out PartPlacement? mount, out PartPlacementReport mountReport), mountReport.issues.FirstOrDefault()?.message);
            Assert.NotNull(mount);
            Assert.True(ShipGeometry.TryAddPart(design, "heavy", mount!.instanceId, "socket-a", Lookup, out PartPlacement? heavy, out PartPlacementReport heavyReport), heavyReport.issues.FirstOrDefault()?.message);
            Assert.NotNull(heavy);
            Assert.Equal(mount.instanceId, heavy!.parentPartId);
            Assert.Equal("socket-a", heavy.parentInterfaceId);
            Assert.True(ShipGeometry.TryResolveWorldRaw(design, heavy, Lookup, out PartWorldTransform world));
            // 船体顶面 y=2；mount 高 1 ⇒ 中心 2.52；socket 在 mount 局部 +0.5；heavy 高 2 ⇒ 中心再 +1.02。
            Assert.Equal(4.04f, world.position.Y, 2);
            Assert.True(ShipGeometry.ValidateAll(design, Lookup).IsValid);
        }

        [Fact]
        public void SocketRequiredPartRejectsSurfaceAndAcceptsSocket()
        {
            CraftDesign design = Hull();
            Assert.False(ShipGeometry.TryCreatePlacement(design, "heavy", "", "surface+y", Lookup,
                out _, out PartPlacementReport surfaceReport));
            Assert.Contains(surfaceReport.issues, i => i.code == CraftValidationCode.InterfaceKindMismatch);

            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", Lookup, out PartPlacement? mount, out _));
            Assert.True(ShipGeometry.TryAddPart(design, "heavy", mount!.instanceId, "socket-a", Lookup, out _, out PartPlacementReport socketReport), socketReport.issues.FirstOrDefault()?.message);
        }

        [Fact]
        public void InterfaceSizeRotationAndFineTuningAreEnforced()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", Lookup, out PartPlacement? mount, out _));
            Assert.True(ShipGeometry.TryCreatePlacement(design, "wide", mount!.instanceId, "socket-a", Lookup,
                out _, out PartPlacementReport wideReport));
            Assert.Contains(wideReport.issues, i => i.code == CraftValidationCode.InterfaceTooSmall);
            Assert.False(wideReport.CanInstall);

            Assert.True(ShipGeometry.TryCreatePlacement(design, "heavy", mount.instanceId, "socket-a", Lookup,
                out PartPlacement placement, out _));
            placement.fineOffset = new Vector3(1f, 0f, 0f);
            placement.rollDegrees = 90f;
            PartPlacementReport report = ShipGeometry.ValidatePlacement(design, placement, Lookup);
            Assert.Contains(report.issues, i => i.code == CraftValidationCode.FineOffsetOutOfRange);
            Assert.Contains(report.issues, i => i.code == CraftValidationCode.RotationNotAllowed);
        }

        [Fact]
        public void FoldedInstallCanPassWhileDeployedClearanceIsBlockedSeparately()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "radiator", "", "surface+y", Lookup, out PartPlacement? radiator, out PartPlacementReport radReport), radReport.issues.FirstOrDefault()?.message);
            Assert.NotNull(radiator);
            Assert.Equal(CraftFoldState.Folded, radiator!.foldState);

            // 另一件根件放在 +X 远处；折叠辐射器不碰它，展开后净空才碰。
            var other = new PartPlacement
            {
                instanceId = "other", defName = "small", localPosition = new Vector3(3.2f, 3.0f, 0f),
                localRotation = Quaternion.Identity
            };
            design.parts.Add(other);
            PartPlacementReport report = ShipGeometry.ValidatePlacement(design, radiator, Lookup);
            Assert.True(report.CanInstall);
            Assert.False(report.deployedValid);
            Assert.Contains(report.issues, i => i.code == CraftValidationCode.DeployedClearanceBlocked && i.deployedOnly);
            Assert.False(ShipGeometry.ValidateAll(design, Lookup).IsValid);
        }

        [Fact]
        public void CollisionBetweenOverlappingPartsIsRejected()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "small", "", "surface+y", Lookup, out PartPlacement? a, out _));
            var b = new PartPlacement
            {
                instanceId = "b", defName = "small", localPosition = a!.localPosition + new Vector3(0.2f, 0f, 0f)
            };
            design.parts.Add(b);
            PartPlacementReport report = ShipGeometry.ValidatePlacement(design, b, Lookup);
            Assert.False(report.mountValid);
            Assert.Contains(report.issues, i => i.code == CraftValidationCode.Collision);
        }

        [Fact]
        public void HullBoundsChangeDoesNotDriftAttachedParts()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "small", "", "surface+y", Lookup, out PartPlacement? part, out _));
            Vector3 before = part!.localPosition;
            Assert.True(ShipGeometry.TryResolveWorldRaw(design, part, Lookup, out PartWorldTransform worldBefore));
            design.hull.bounds = new Vector3(30f, 8f, 12f); // 扩建船首/加宽
            Assert.Equal(before, part.localPosition);
            Assert.True(ShipGeometry.TryResolveWorldRaw(design, part, Lookup, out PartWorldTransform worldAfter));
            Assert.Equal(worldBefore.position, worldAfter.position);
        }

        [Fact]
        public void RemovePartCascadesToChildren()
        {
            CraftDesign design = Hull();
            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", Lookup, out PartPlacement? mount, out _));
            Assert.True(ShipGeometry.TryAddPart(design, "heavy", mount!.instanceId, "socket-a", Lookup, out PartPlacement? heavy, out _));
            Assert.Equal(2, ShipGeometry.RemovePartCascade(design, mount.instanceId));
            Assert.True(mount.cancelled);
            Assert.True(heavy!.cancelled);
        }
    }

    public sealed class LeadDockingCoreTests
    {
        private static CraftDesign DockedDesign(string id, float width, float depth, CraftPartInterfaceDef iface)
        {
            return new CraftDesign
            {
                designId = id, kind = CraftKind.Ship,
                hull = new CraftHullSpec
                {
                    instanceId = "hull", bounds = new Vector3(width, 4f, depth), surfaceMountable = true,
                    interfaces = new List<CraftPartInterfaceDef> { iface }
                }
            };
        }

        private static CraftPartInterfaceDef Port(string id, float x, float nx, float width = 2f)
            => new()
            {
                id = id, kind = CraftMountKind.Docking, x = x, y = 0f, z = 0f,
                normalX = nx, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f,
                width = width, height = 2f, channelMinLength = 0.5f, channelMaxLength = 4f,
                supportsTraversable = true, supportsMechanical = true
            };

        private static bool Lookup(string name, out CraftPartShape shape)
        {
            shape = default;
            return false;
        }

        [Fact]
        public void SideDockingProducesAlignedTraversableCandidateWithChannel()
        {
            CraftDesign host = DockedDesign("host", 10f, 10f, Port("port-r", 5f, 1f));
            CraftDesign visitor = DockedDesign("visitor", 6f, 8f, Port("port-l", -3f, -1f));
            var req = new DockRequest { hostCraftKey = "host", visitorCraftKey = "visitor", mode = DockMode.Traversable };
            DockSearchResult result = DockPlanner.Search(host, "host", visitor, "visitor", req, Lookup);
            Assert.NotNull(result.Best);
            DockCandidate c = result.Best!;
            Assert.True(c.traversable);
            Assert.True(c.mapAligned);
            Assert.Equal(0, c.yawSteps);
            Assert.Equal(9, c.offsetX); // 10/2 + 6/2 + gap 1
            Assert.Equal(1f, c.channelLength, 2);
            Assert.True(c.visitorPosition.X > 8f);
        }

        [Fact]
        public void TraversableRequestDoesNotSilentlyDowngradeToMechanical()
        {
            CraftPartInterfaceDef mechanicalOnlyHost = Port("port-r", 5f, 1f);
            mechanicalOnlyHost.supportsTraversable = false;
            CraftPartInterfaceDef mechanicalOnlyVisitor = Port("port-l", -3f, -1f);
            mechanicalOnlyVisitor.supportsTraversable = false;
            CraftDesign host = DockedDesign("host", 10f, 10f, mechanicalOnlyHost);
            CraftDesign visitor = DockedDesign("visitor", 6f, 8f, mechanicalOnlyVisitor);
            DockSearchResult result = DockPlanner.Search(host, "host", visitor, "visitor",
                new DockRequest { mode = DockMode.Traversable }, Lookup);
            Assert.Empty(result.candidates);
            Assert.True(result.mechanicalAlternativeAvailable);
            Assert.Contains(result.failures, f => f.code == DockFailureCode.MechanicalOnlyAvailable);

            DockSearchResult fallback = DockPlanner.Search(host, "host", visitor, "visitor",
                new DockRequest { mode = DockMode.Traversable, allowMechanicalFallback = true }, Lookup);
            Assert.NotEmpty(fallback.candidates);
            Assert.True(fallback.usedMechanicalFallback);
            Assert.False(fallback.Best!.traversable);
        }

        [Fact]
        public void MismatchedDeckPlaneCannotBeTraversableButMechanicalCan()
        {
            // 将主船接口装成 +Y 朝上（甲板法线方向），可通行要求甲板共面/格网对齐无法满足。
            CraftPartInterfaceDef topPort = new()
            {
                id = "top", kind = CraftMountKind.Docking, x = 0f, y = 2f, z = 0f,
                normalX = 0f, normalY = 1f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f,
                width = 2f, height = 2f, channelMinLength = 0.5f, channelMaxLength = 4f,
                supportsTraversable = true, supportsMechanical = true
            };
            CraftPartInterfaceDef bottomPort = new()
            {
                id = "bottom", kind = CraftMountKind.Docking, x = 0f, y = -2f, z = 0f,
                normalX = 0f, normalY = -1f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f,
                width = 2f, height = 2f, channelMinLength = 0.5f, channelMaxLength = 4f,
                supportsTraversable = true, supportsMechanical = true
            };
            CraftDesign host = DockedDesign("host", 10f, 10f, topPort);
            CraftDesign visitor = DockedDesign("visitor", 6f, 8f, bottomPort);
            DockSearchResult traversable = DockPlanner.Search(host, "host", visitor, "visitor",
                new DockRequest { mode = DockMode.Traversable }, Lookup);
            Assert.Empty(traversable.candidates);
            Assert.True(traversable.mechanicalAlternativeAvailable);
            DockSearchResult mechanical = DockPlanner.Search(host, "host", visitor, "visitor",
                new DockRequest { mode = DockMode.Mechanical }, Lookup);
            Assert.NotEmpty(mechanical.candidates);
        }

        [Fact]
        public void ExistingMapPlacementRejectsOccupiedCellAndDoesNotMoveShipPose()
        {
            CraftDesign host = DockedDesign("host", 10f, 10f, Port("port-r", 5f, 1f));
            CraftDesign visitor = DockedDesign("visitor", 6f, 8f, Port("port-l", -3f, -1f));
            DockCandidate candidate = DockPlanner.Search(host, "host", visitor, "visitor",
                new DockRequest { mode = DockMode.Traversable }, Lookup).Best!;
            var visitorCells = new List<DockCell>();
            for (int x = -3; x < 3; x++)
                for (int z = -4; z < 4; z++) visitorCells.Add(new DockCell(x, z));
            // 主机图 24x24，原点 (8,8)；客船落位原点 (17,8)，格 x 14..19 在界内。
            DockMapPlan ok = DockMapPlanner.PlanIntoExistingMap(candidate, 24, 24, 8, 8,
                new[] { new DockCell(8, 8) }, visitorCells);
            Assert.True(ok.success, ok.failure?.message);
            Assert.Equal(17, ok.visitorOriginX);
            Assert.NotEmpty(ok.channelCells);

            // 目标格被占：必须失败，不能在规划阶段偷偷平移候选姿态/扩图。
            var blocked = new HashSet<DockCell>(visitorCells.ConvertAll(c => new DockCell(17 + c.x, 8 + c.z)));
            DockMapPlan rejected = DockMapPlanner.PlanIntoExistingMap(candidate, 24, 24, 8, 8, blocked, visitorCells);
            Assert.False(rejected.success);
            Assert.Equal(DockFailureCode.HostMapCellBlocked, rejected.failure!.code);

            // 超出小图：明确越界，不自动扩图。
            DockMapPlan tooSmall = DockMapPlanner.PlanIntoExistingMap(candidate, 10, 10, 2, 2,
                System.Array.Empty<DockCell>(), visitorCells);
            Assert.False(tooSmall.success);
            Assert.Equal(DockFailureCode.HostMapOutOfBounds, tooSmall.failure!.code);
        }

        [Fact]
        public void JointMapIsSizedFromActualDecksAndChannel()
        {
            CraftDesign host = DockedDesign("host", 10f, 10f, Port("port-r", 5f, 1f));
            CraftDesign visitor = DockedDesign("visitor", 6f, 8f, Port("port-l", -3f, -1f));
            DockCandidate candidate = DockPlanner.Search(host, "host", visitor, "visitor",
                new DockRequest { mode = DockMode.Traversable }, Lookup).Best!;
            var hostCells = new List<DockCell>();
            for (int x = -2; x < 2; x++) hostCells.Add(new DockCell(x, 0));
            var visitorCells = new List<DockCell>();
            for (int x = -1; x < 1; x++) visitorCells.Add(new DockCell(x, 0));
            DockMapPlan plan = DockMapPlanner.PlanJointMap(candidate, hostCells, visitorCells, margin: 3);
            Assert.True(plan.success);
            Assert.True(plan.jointWidth > 0 && plan.jointHeight > 0);
            Assert.True(plan.jointWidth < 30 && plan.jointHeight < 20); // 按实际甲板，而非固定预留大图
            Assert.Equal(plan.hostOriginX + candidate.offsetX, plan.visitorJointOriginX);
            Assert.Equal(plan.visitorJointOriginX, plan.visitorOriginX);
        }
    }
}
