using System;
using System.Collections.Generic;
using System.Numerics;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.ShipCoreTests
{
    public sealed class LeadPerformanceCoreTests
    {
        private static PerformanceContribution Make(string key, PerformanceSourceKind kind, float mass,
            float thrust = 0f, float flow = 0f, float prop = 0f, float cap = 0f, float supply = 0f, float draw = 0f,
            float crew = 0f, float ve = 0f)
            => new()
            {
                planKey = key, sourceId = key + ":" + kind, kind = kind, label = key, defName = key,
                dryMassKg = mass, thrustNewtons = thrust, massFlowKgPerSecond = flow,
                propellantMassKg = prop, propellantCapacityKg = cap, powerSupplyWatts = supply,
                powerDrawWatts = draw, crewCapacity = crew, exhaustVelocity = ve
            };

        [Fact]
        public void ActualReplacesBlueprintAndFrameExactlyOnce()
        {
            var key = "wall@3,4";
            PerformanceContribution blueprint = Make(key, PerformanceSourceKind.Blueprint, 100f, crew: 2f, draw: 50f);
            PerformanceContribution frame = Make(key, PerformanceSourceKind.Frame, 100f, crew: 2f, draw: 50f);
            PerformanceContribution actual = Make(key, PerformanceSourceKind.InstalledBuilding, 100f, crew: 2f, draw: 50f);

            CraftPerformanceForecast onlyPlanned = PerformanceForecastBuilder.Build(new[] { blueprint, frame });
            Assert.False(onlyPlanned.current.available);
            Assert.True(onlyPlanned.projected.available);
            Assert.Equal(100f, onlyPlanned.projected.dryMassKg);
            Assert.Equal(1, onlyPlanned.projected.countedSources);

            CraftPerformanceForecast withActual = PerformanceForecastBuilder.Build(new[] { blueprint, frame, actual });
            Assert.Equal(100f, withActual.current.dryMassKg);
            Assert.Equal(100f, withActual.projected.dryMassKg);
            Assert.Equal(1, withActual.projected.countedSources);
            Assert.Equal(2, withActual.suppressed.Count);
            Assert.Equal(PerformanceSourceKind.InstalledBuilding, withActual.selected[0].kind);
        }

        [Fact]
        public void CurrentOnlyContainsInstalledObjectsWhileProjectedIncludesPlans()
        {
            var plannedPart = Make("part:p1", PerformanceSourceKind.PlannedExternalPart, 200f, thrust: 1000f, flow: 2f, cap: 100f, supply: 100f, crew: 1f, ve: 500f);
            CraftPerformanceForecast forecast = PerformanceForecastBuilder.Build(new[] { plannedPart });
            Assert.False(forecast.current.available);
            Assert.True(forecast.projected.available);
            Assert.Equal(200f, forecast.projected.dryMassKg);
            Assert.Equal(100f, forecast.projected.propellantMassKg);
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("满罐容量估算"));
        }

        [Fact]
        public void DeltaVUsesMassFlowAndReportsAssumptions()
        {
            PerformanceContribution engine = Make("part:engine", PerformanceSourceKind.InstalledPart, 1000f, thrust: 1000f, flow: 1f, prop: 1000f, ve: 1000f);
            CraftPerformanceForecast forecast = PerformanceForecastBuilder.Build(new[] { engine });
            Assert.True(forecast.projected.deltaVAvailable);
            Assert.Equal(1000f * MathF.Log(2f), forecast.projected.deltaV, 2);
            Assert.Contains("等效喷速", forecast.projected.deltaVAssumption);

            PerformanceContribution noFuel = Make("part:dry", PerformanceSourceKind.InstalledPart, 1000f, thrust: 1000f, flow: 1f);
            CraftPerformanceForecast noFuelForecast = PerformanceForecastBuilder.Build(new[] { noFuel });
            Assert.False(noFuelForecast.projected.deltaVAvailable);
            Assert.Contains(noFuelForecast.projected.assumptions, a => a.Contains("缺少燃料"));
        }

        [Fact]
        public void PowerAndExtraMetricsSumAndExtensionsRun()
        {
            var a = Make("a", PerformanceSourceKind.InstalledPart, 10f, supply: 500f, draw: 100f, crew: 2f);
            a.extra["heat"] = 40;
            var b = Make("b", PerformanceSourceKind.PlannedExternalPart, 20f, supply: 100f, draw: 300f, crew: 1f);
            b.extra["heat"] = 2.5;
            int called = 0;
            PerformanceExtension ext = (snapshot, contributions) =>
            {
                called++;
                snapshot.extraMetrics["derived"] = contributions.Count * 10.0;
            };
            CraftPerformanceForecast forecast = PerformanceForecastBuilder.Build(new[] { a, b }, new[] { ext });
            Assert.Equal(2, called);
            Assert.Equal(500f, forecast.current.powerSupplyWatts);
            Assert.Equal(100f, forecast.current.powerDrawWatts);
            Assert.Equal(200f, forecast.projected.powerBalanceWatts);
            Assert.Equal(2f, forecast.current.crewCapacity);
            Assert.Equal(3f, forecast.projected.crewCapacity);
            Assert.Equal(40.0, forecast.current.extraMetrics["heat"]);
            Assert.Equal(42.5, forecast.projected.extraMetrics["heat"]);
            Assert.Equal(10.0, forecast.current.extraMetrics["derived"]);
            Assert.Equal(20.0, forecast.projected.extraMetrics["derived"]);
        }

        [Fact]
        public void ForecastsGroupSeparatelyByCraftSoStationDevicesDoNotLeak()
        {
            var inputs = new List<(int, PerformanceContribution)>
            {
                (1, Make("station@0,0", PerformanceSourceKind.InstalledBuilding, 5000f)),
                (2, Make("ship@0,0", PerformanceSourceKind.InstalledPart, 50f, crew: 1f))
            };
            Dictionary<int, CraftPerformanceForecast> grouped = PerformanceForecastBuilder.BuildByCraft(inputs);
            Assert.Equal(5000f, grouped[1].current.dryMassKg);
            Assert.Equal(50f, grouped[2].current.dryMassKg);
            Assert.Equal(1f, grouped[2].current.crewCapacity);
        }

        [Fact]
        public void IncompleteInputsAreExposedWithoutClaimingExactNumbers()
        {
            var c = Make("weird", PerformanceSourceKind.PlannedExternalPart, 10f);
            c.incomplete = true;
            c.blockers.Add("载荷参数缺失");
            CraftPerformanceForecast forecast = PerformanceForecastBuilder.Build(new[] { c });
            Assert.True(forecast.projected.available);
            Assert.Contains(forecast.projected.blockers, b => b.Contains("载荷参数缺失"));
            Assert.Contains(forecast.projected.assumptions, a => a.Contains("输入不完整"));
        }
    }

    public sealed class LeadShipyardCoreTests
    {
        private static readonly Dictionary<string, CraftPartShape> Shapes = new()
        {
            ["mount"] = new CraftPartShape
            {
                defName = "mount", bounds = new Vector3(2f, 1f, 2f), foldedBounds = new Vector3(2f, 1f, 2f),
                massKg = 100f, surfaceMountable = true,
                interfaces = new[]
                {
                    new CraftPartInterfaceDef
                    {
                        id = "socket", kind = CraftMountKind.Socket, y = 0.5f, normalY = 1f, upZ = 1f,
                        width = 3f, height = 3f, allowRotation = false
                    }
                }
            },
            ["heavy"] = new CraftPartShape
            {
                defName = "heavy", bounds = new Vector3(2f, 2f, 2f), foldedBounds = new Vector3(2f, 2f, 2f),
                massKg = 800f, requiresSocket = true, materialDefNames = new[] { "Steel", "ComponentIndustrial" },
                materialCounts = new[] { 160, 8 }
            },
            ["small"] = new CraftPartShape
            {
                defName = "small", bounds = new Vector3(1f, 1f, 1f), foldedBounds = new Vector3(1f, 1f, 1f),
                massKg = 40f, surfaceMountable = true, materialDefNames = new[] { "Steel" }, materialCounts = new[] { 10 }
            },
            ["radiator"] = new CraftPartShape
            {
                defName = "radiator", bounds = new Vector3(6f, 2f, 1f), foldedBounds = new Vector3(1f, 0.5f, 1f),
                folds = true, deployedClearance = new Vector3(0.5f, 0f, 0f), massKg = 90f, surfaceMountable = true,
                materialDefNames = new[] { "Steel" }, materialCounts = new[] { 20 }
            }
        };

        private static bool Lookup(string name, out CraftPartShape shape) => Shapes.TryGetValue(name, out shape);

        private static CraftDesign DesignWith(params PartPlacement[] parts)
        {
            var design = new CraftDesign
            {
                designId = "d", kind = CraftKind.Ship,
                hull = new CraftHullSpec { instanceId = "hull", bounds = new Vector3(10f, 4f, 10f), surfaceMountable = true }
            };
            if (parts != null) design.parts.AddRange(parts);
            return design;
        }

        private static ShipyardLayoutData Layout(float installReach = 100f, bool install = true, bool hullBuild = true,
            bool materialDelivery = true)
        {
            var layout = new ShipyardLayoutData
            {
                shipyardId = 7, region = ShipyardRegion.FromRect(0, 0, 20, 20), isStarted = true, craftId = 3
            };
            layout.facilities.Add(new ShipyardFacilityData
            {
                facilityId = "arm", capabilities = (install ? ShipyardCapabilities.InstallPart : ShipyardCapabilities.None) |
                                                     (hullBuild ? ShipyardCapabilities.HullBuild : ShipyardCapabilities.None) |
                                                     (materialDelivery ? ShipyardCapabilities.MaterialDelivery : ShipyardCapabilities.None),
                position = Vector3.Zero, workRange = installReach, workPerSecond = 10f,
                operatorPosition = new Vector3(5f, 0f, 5f), hasOperatorPosition = true,
                deliveryPosition = new Vector3(6f, 0f, 6f), hasDeliveryPosition = true
            });
            return layout;
        }

        private static (CraftDesign design, PartPlacement mount, PartPlacement heavy) MountAndHeavy()
        {
            CraftDesign design = new()
            {
                designId = "d", kind = CraftKind.Ship,
                hull = new CraftHullSpec { instanceId = "hull", bounds = new Vector3(10f, 4f, 10f), surfaceMountable = true }
            };
            Assert.True(ShipGeometry.TryAddPart(design, "mount", "", "surface+y", Lookup, out PartPlacement? mount, out _));
            Assert.True(ShipGeometry.TryAddPart(design, "heavy", mount!.instanceId, "socket", Lookup, out PartPlacement? heavy, out _));
            return (design, mount, heavy!);
        }

        [Fact]
        public void PlanRecordsRegionEquipmentAndOperatorDeliveryPositionsSeparately()
        {
            var (design, mount, heavy) = MountAndHeavy();
            ShipyardLayoutData layout = Layout();
            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero,
                new[] { new ShipyardCell(2, 2) }, Lookup);
            Assert.False(plan.HasHardFailure);
            Assert.Equal(2, plan.items.Count);
            ShipyardWorkItem? heavyItem = plan.items.Find(i => i.partInstanceId == heavy.instanceId);
            Assert.NotNull(heavyItem);
            Assert.Equal(new Vector3(5f, 0f, 5f), heavyItem!.operatorPosition);
            Assert.Equal(new Vector3(6f, 0f, 6f), heavyItem.deliveryPosition);
            Assert.Equal(160, heavyItem.materials.Find(m => m.thingDefName == "Steel")!.required);
            Assert.Contains("part:" + mount.instanceId, heavyItem.prerequisites);
            Assert.True(heavyItem.targetPosition.Y > 4f);
        }

        [Fact]
        public void EquipmentReachFailureIsLocalizedAndBlocksStart()
        {
            var (design, _, _) = MountAndHeavy();
            ShipyardPlan plan = ShipyardPlanner.Plan(design, Layout(installReach: 1f), Vector3.Zero, null, Lookup);
            Assert.True(plan.HasHardFailure);
            Assert.Contains(plan.failures, f => f.code == ShipyardFailureCode.EquipmentOutOfRange && f.partId.Length > 0);
            ShipyardOrder order = ShipyardPlanner.CreateOrder(plan, "o1", 7, 3, "d", "ship", 1);
            Assert.False(order.TryStart(out string reason));
            Assert.False(string.IsNullOrEmpty(reason));
            Assert.Equal(ShipyardOrderStatus.Blocked, order.status);
        }

        [Fact]
        public void RegionAndHullCapabilityAreCheckedBeforeDeckOrder()
        {
            CraftDesign design = DesignWith();
            ShipyardPlan outside = ShipyardPlanner.Plan(design, Layout(), Vector3.Zero,
                new[] { new ShipyardCell(25, 25) }, Lookup);
            Assert.Contains(outside.failures, f => f.code == ShipyardFailureCode.CellOutsideRegion);
            ShipyardPlan noCap = ShipyardPlanner.Plan(design, Layout(hullBuild: false), Vector3.Zero,
                new[] { new ShipyardCell(1, 1) }, Lookup);
            Assert.Contains(noCap.failures, f => f.code == ShipyardFailureCode.NoHullBuildCapability);
        }

        [Fact]
        public void ExternalInstallCanTargetOutsideRegionAndMapButNeedsEquipmentReach()
        {
            var part = new PartPlacement
            {
                instanceId = "far", defName = "small", parentPartId = "", parentInterfaceId = "",
                localPosition = new Vector3(50f, 3f, 0f)
            };
            CraftDesign design = DesignWith(part);
            ShipyardPlan farPlan = ShipyardPlanner.Plan(design, Layout(installReach: 100f), Vector3.Zero,
                new[] { new ShipyardCell(1, 1) }, Lookup);
            Assert.False(farPlan.HasHardFailure);
            Assert.Equal(new Vector3(50f, 3f, 0f), farPlan.items[0].targetPosition);

            farPlan = ShipyardPlanner.Plan(design, Layout(installReach: 10f), Vector3.Zero,
                new[] { new ShipyardCell(1, 1) }, Lookup);
            Assert.Contains(farPlan.failures, f => f.code == ShipyardFailureCode.EquipmentOutOfRange);
        }

        [Fact]
        public void ParentMustFinishBeforeChildAndIndependentWorkCanContinue()
        {
            var (design, mount, heavy) = MountAndHeavy();
            var independent = new PartPlacement
            {
                instanceId = "ind", defName = "small", localPosition = new Vector3(4f, 3f, 0f)
            };
            design.parts.Add(independent);
            ShipyardPlan plan = ShipyardPlanner.Plan(design, Layout(), Vector3.Zero, null, Lookup);
            Assert.False(plan.HasHardFailure);
            ShipyardOrder order = ShipyardPlanner.CreateOrder(plan, "o2", 7, 3, "d", "ship", 1);
            Assert.True(order.TryStart(out string startReason), startReason);
            Assert.Equal(ShipyardOrderStatus.WaitingForMaterials, order.status);

            var stock = new Dictionary<string, int> { ["Steel"] = 1000, ["ComponentIndustrial"] = 100 };
            int consumeCalls = 0;
            int Charge(string def, int need)
            {
                consumeCalls++;
                stock.TryGetValue(def, out int have);
                int take = Math.Min(have, need);
                stock[def] = have - take;
                return take;
            }
            Assert.True(order.TryChargeMaterials(Charge, out string chargeReason), chargeReason);
            int afterFirst = consumeCalls;
            Assert.True(order.TryChargeMaterials(Charge, out _)); // 幂等：不再扣
            Assert.Equal(afterFirst, consumeCalls);
            Assert.Equal(ShipyardOrderStatus.InProgress, order.status);

            string mountItem = "part:" + mount.instanceId;
            string heavyItem = "part:" + heavy.instanceId;
            string indItem = "part:ind";
            Assert.False(order.AdvanceWork(heavyItem, 999f)); // 父件未完成
            Assert.True(order.AdvanceWork(mountItem, 999f));
            Assert.Equal(ShipyardItemStatus.Completed, order.FindItem(mountItem)!.status);
            Assert.Equal(ShipyardItemStatus.Ready, order.FindItem(heavyItem)!.status);
            Assert.True(order.AdvanceWork(heavyItem, 999f));
            Assert.True(order.AdvanceWork(indItem, 999f));
            Assert.Equal(ShipyardOrderStatus.Completed, order.status);
        }

        [Fact]
        public void PauseResumeCancelAndRefundSettlementAreIdempotent()
        {
            var (design, _, _) = MountAndHeavy();
            ShipyardOrder order = ShipyardPlanner.CreateOrder(
                ShipyardPlanner.Plan(design, Layout(), Vector3.Zero, null, Lookup), "o3", 7, 3, "d", "ship", 1);
            Assert.True(order.TryStart(out _));
            Assert.True(order.Pause());
            Assert.False(order.Pause());
            Assert.Equal(ShipyardOrderStatus.Paused, order.status);
            Assert.False(order.AdvanceWork("part:" + order.items[0].partInstanceId, 10f));
            Assert.True(order.Resume());
            Assert.False(order.Resume());
            Assert.True(order.Cancel("测试取消"));
            Assert.False(order.Cancel("重复取消"));
            Assert.True(order.cancelSettled);
            Assert.Equal(ShipyardOrderStatus.Cancelled, order.status);
            var stock = new Dictionary<string, int> { ["Steel"] = 1000, ["ComponentIndustrial"] = 100 };
            Assert.False(order.TryChargeMaterials((d, n) => { stock[d] -= Math.Min(stock[d], n); return n; }, out _));
            Assert.Equal(1000, stock["Steel"]);
        }

        [Fact]
        public void DeployedClearanceIsSoftAndDoesNotBlockStarting()
        {
            CraftDesign design = new()
            {
                designId = "d", kind = CraftKind.Ship,
                hull = new CraftHullSpec { instanceId = "hull", bounds = new Vector3(10f, 4f, 10f), surfaceMountable = true }
            };
            Assert.True(ShipGeometry.TryAddPart(design, "radiator", "", "surface+y", Lookup, out _,
                out PartPlacementReport radReport));
            Assert.True(radReport.CanInstall);
            design.parts.Add(new PartPlacement
            {
                instanceId = "other", defName = "small", localPosition = new Vector3(3.2f, 3.0f, 0f)
            });
            ShipyardPlan plan = ShipyardPlanner.Plan(design, Layout(), Vector3.Zero, null, Lookup);
            Assert.Contains(plan.failures, f => f.code == ShipyardFailureCode.DeployedBlocked && f.soft);
            Assert.False(plan.HasHardFailure);
            ShipyardOrder order = ShipyardPlanner.CreateOrder(plan, "o4", 7, 3, "d", "ship", 1);
            Assert.True(order.TryStart(out string reason), reason);
            Assert.NotEqual(ShipyardOrderStatus.Blocked, order.status);
        }

        [Fact]
        public void ChangingFacilityReachRefreshesExistingOrder()
        {
            var (design, _, _) = MountAndHeavy();
            ShipyardLayoutData layout = Layout();
            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, Lookup);
            ShipyardOrder order = ShipyardPlanner.CreateOrder(plan, "o5", 7, 3, "d", "ship", 1);
            Assert.True(order.TryStart(out _));
            layout.facilities[0].workRange = 1f;
            ShipyardPlanner.Refresh(design, layout, order, Vector3.Zero, Lookup);
            Assert.Equal(ShipyardOrderStatus.Blocked, order.status);
            Assert.Contains(order.failures, f => f.code == ShipyardFailureCode.EquipmentOutOfRange && !f.soft);
            layout.facilities[0].workRange = 100f;
            ShipyardPlanner.Refresh(design, layout, order, Vector3.Zero, Lookup);
            Assert.NotEqual(ShipyardOrderStatus.Blocked, order.status);
            Assert.DoesNotContain(order.failures, f => f.code == ShipyardFailureCode.EquipmentOutOfRange);
        }

        [Fact]
        public void MissingMaterialDeliveryCapabilityIsReportedWhenNoInstallerCanDeliver()
        {
            var (design, _, _) = MountAndHeavy();
            ShipyardLayoutData layout = Layout(materialDelivery: false);
            layout.facilities.Add(new ShipyardFacilityData
            {
                facilityId = "delivery", capabilities = ShipyardCapabilities.MaterialDelivery,
                position = Vector3.Zero, workRange = 100f
            });
            ShipyardPlan plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, Lookup);
            Assert.DoesNotContain(plan.failures, f => f.code == ShipyardFailureCode.MissingMaterialDelivery);

            layout.facilities.RemoveAll(f => f.facilityId == "delivery");
            layout.facilities[0].capabilities &= ~ShipyardCapabilities.MaterialDelivery;
            layout.facilities[0].capabilities &= ~ShipyardCapabilities.InstallPart;
            plan = ShipyardPlanner.Plan(design, layout, Vector3.Zero, null, Lookup);
            Assert.Contains(plan.failures, f => f.code == ShipyardFailureCode.MissingInstallCapability);
        }
    }
}
