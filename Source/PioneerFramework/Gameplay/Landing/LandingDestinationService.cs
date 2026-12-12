using System;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Landing
{
    public static class LandingDestinationService
    {
        public static IntVec2 RequiredMapSize(IntVec2 size) => new IntVec2(Math.Max(250, size.x + 20), Math.Max(250, size.z + 20));
        public static bool IsAllowed(bool friendly, bool quest, bool supported, bool landable) => friendly && !quest && supported && landable;
        public static T ResolveExisting<T>(Func<T?> find, Func<T> create) where T : class => find() ?? create();
        public static Map? FindExisting(PlanetTile tile) => Current.Game == null ? null : Find.Maps.FirstOrDefault(m => m.Tile == tile && m.Parent is not SpacecraftMapParent);

        public static LandingReport Check(PlanetTile target, int bodyId, IntVec2 requiredSize)
        {
            var mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            var layer = mgr == null ? null : Launch.GetSurfaceState.GetLayerForBody(mgr, bodyId);
            if (!target.Valid || layer == null || target.Layer != layer || target.tileId >= layer.TilesCount)
                return LandingReport.Reject("PFL_LandingWrongLayer");
            if (target.Tile.PrimaryBiome == null || target.Tile.PrimaryBiome.impassable || target.Tile.hilliness == Hilliness.Impassable)
                return LandingReport.Reject("PFL_LandingUnsupportedDestination");
            foreach (var obj in Find.WorldObjects.ObjectsAt(target))
            {
                if (obj is not MapParent parent) continue;
                bool supported = parent is LandedShipMapParent || parent is Settlement || parent.GetType() == typeof(MapParent);
                if (!IsAllowed(parent.Faction == null || parent.Faction == Faction.OfPlayer, !parent.questTags.NullOrEmpty(), supported, true))
                    return LandingReport.Reject("PFL_LandingUnsupportedDestination");
                if (!parent.HasMap && (parent is not LandedShipMapParent own || own.EverGenerated))
                    return LandingReport.Reject("PFL_LandingDestinationUnavailable");
                if (parent.GetType() == typeof(MapParent)) return LandingReport.Reject("PFL_LandingUnsupportedDestination");
            }
            return LandingReport.Ok();
        }

        public static void BeginResolve(LandingTaskData task, Action<Map> ready, Action<LandingReport> failed)
        {
            Game session = Current.Game;
            string taskId = task.TaskId;
            int targetHandle = task.TargetBodyId;
            var targetTile = task.TargetTile;
            var bodies = session.GetComponent<CelestialBodyManager>();
            Celestial.CelestialTargetToken? target = null;
            if (bodies?.TryGetCelestialRuntime(out _) == true)
            {
                var captured = bodies.CaptureTarget(targetHandle);
                if (!captured.Success) { failed(LandingReport.Reject("PFL_LandingDestinationUnavailable")); return; }
                target = captured.Value;
            }
            bool Pending() => ReferenceEquals(session, Current.Game) &&
                ReferenceEquals(session.GetComponent<LandingTransitManager>()?.FindTask(taskId), task) &&
                task.Status == LandingTransitStatus.PreparingDestination;
            void Reject(LandingReport report) { if (Pending()) failed(SurfaceTouchdownService.DescribeDestinationFailure(task, report)); }
            LongEventHandler.QueueLongEvent(() =>
            {
                if (!Pending()) return;
                try
                {
                    if (task.TargetBodyId != targetHandle || task.TargetTile != targetTile || target != null && !bodies!.ValidateTarget(target).Success)
                    { Reject(LandingReport.Reject("PFL_LandingDestinationUnavailable")); return; }
                    var sourceCheck = CheckSourceIdentity(task);
                    if (!sourceCheck.Success) { Reject(sourceCheck); return; }
                    var largest = new IntVec2(0, 0);
                    foreach (var source in task.SourceMaps)
                    {
                        if (source.SourceCells.Count == 0) continue;
                        largest.x = Math.Max(largest.x, source.SourceCells.Max(c => c.x) - source.SourceCells.Min(c => c.x) + 1);
                        largest.z = Math.Max(largest.z, source.SourceCells.Max(c => c.z) - source.SourceCells.Min(c => c.z) + 1);
                    }
                    var size = RequiredMapSize(largest);
                    var expand = TryResolveTarget(task);
                    if (!expand.Success) { Reject(expand); return; }
                    bool targetChanged = task.TargetTile != targetTile;
                    if (targetChanged) LandingTransitService.DestroyMarkers(task);
                    RefreshDestinationSnapshot(task, bodies);
                    LandingTransitService.EnsureMarker(task);
                    if (targetChanged && task.Destination.HasQuote &&
                        Math.Abs(task.Destination.DeltaV - task.FuelReceipt.QuotedDeltaV) > 1.0)
                        Messages.Message("PFL_LandingQuoteChanged".Translate(
                            task.Destination.DeltaV.ToString("F0"), task.FuelReceipt.QuotedDeltaV.ToString("F0")),
                            MessageTypeDefOf.CautionInput, false);
                    var check = Check(task.TargetTile, task.TargetBodyId, size);
                    if (!check.Success) { Reject(check); return; }
                    Map map = task.TargetTile.Layer is Celestial.CelestialSurfaceLayer ? LandingDestinationRuntime.Generate(task, size, largest) :
                        ResolveExisting(() => FindExisting(task.TargetTile), () => LandingDestinationRuntime.Generate(task, size, largest));
                    task.ForceNewDestination = false;
                    if (!Pending()) return;
                    if (target != null && !bodies!.ValidateTarget(target).Success)
                    { Reject(LandingReport.Reject("PFL_LandingDestinationUnavailable")); return; }
                    task.DestinationMapId = map.uniqueID; task.DestinationParentId = map.Parent.ID;
                    ready(map);
                }
                catch (Exception e) { Reject(LandingReport.Reject("PFL_LandingDestinationError", e.Message)); }
            }, "PFL_LandingPreparing", false, e => Reject(LandingReport.Reject("PFL_LandingDestinationError", e.Message)));
        }

        /// <summary>
        /// D7/D8：已有可用图优先；没有（或被「放不下」强制）时用 P0-2a 适配器外扩找空地。
        /// 只改 task.TargetTile；失败不改。
        /// </summary>
        private static LandingReport TryResolveTarget(LandingTaskData task)
        {
            // 无效 tile 交给既有 Check 报 PFL_LandingWrongLayer；BFS 没有起点。
            if (!task.TargetTile.Valid) return LandingReport.Ok();
            if (task.DestinationResolved && !task.ForceNewDestination) return LandingReport.Ok();
            bool hasExisting = FindExisting(task.TargetTile) != null;
            if (!task.ForceNewDestination && !LandingDestinationPolicy.RequiresExpandedSearch(hasExisting))
                return LandingReport.Ok();
            if (!LandingSiteQuery.TryFind(task.TargetTile, LandingSiteQuery.DefaultMaxRings, task, out var found, out var site))
                return LandingReport.Reject("PFL_LandingNoSite", site.Rings, site.Failure);
            task.TargetTile = found;
            task.DestinationResolved = true;
            return LandingReport.Ok();
        }

        /// <summary>
        /// P1-2：初始落点解析（报价/扣料之前）。已有可用图 ⇒ 原格；否则 BFS 找一个实得空地。
        /// 失败不改 task，返回明确报告；不退回原格。
        /// </summary>
        public static LandingReport TryResolveInitialTarget(PlanetTile target, out PlanetTile actual)
        {
            actual = target;
            if (!target.Valid) return LandingReport.Ok();
            if (FindExisting(target) != null) return LandingReport.Ok();
            if (!LandingSiteQuery.TryFind(target, LandingSiteQuery.DefaultMaxRings, null, out var found, out var site))
                return LandingReport.Reject("PFL_LandingNoSite", site.Rings, site.Failure);
            actual = found;
            return LandingReport.Ok();
        }

        /// <summary>
        /// P1-2：用**出发时刻**的船/天体状态重算实得格报价；报价不可用则 HasQuote=false（不拿旧值冒充）。
        /// </summary>
        internal static void RefreshDestinationSnapshot(LandingTaskData task, CelestialBodyManager? mgr)
        {
            task.Destination = new LandingDestinationSnapshot { Tile = task.TargetTile };
            if (mgr == null || !task.TargetTile.Valid || task.StartPosition.sqrMagnitude < 1.0) return;
            var body = mgr.GetBodyById(task.TargetBodyId);
            var layer = Launch.GetSurfaceState.GetLayerForBody(mgr, task.TargetBodyId);
            if (body == null || layer == null || task.TargetTile.tileId < 0 || task.TargetTile.tileId >= layer.TilesCount) return;
            var tileFixed = Launch.GetSurfaceState.TileToFixedPosition(layer, task.TargetTile.tileId, body.radius);
            LandingQuote.Result quote;
            if (mgr.TryGetCelestialRuntime(out _))
            {
                var surface = Launch.GetSurfaceState.FixedSurfaceState(mgr, task.TargetBodyId, tileFixed, task.StartPhysicsTick);
                quote = LandingQuote.EvaluateSurface(task.StartPosition.v, task.StartVelocity.v, task.DepartureCenter.v,
                    body.radius, task.DepartureCenter.v + surface.pos, task.DepartureVelocity.v + surface.vel);
            }
            else
            {
                quote = LandingQuote.Evaluate(task.StartPosition.v, task.StartVelocity.v, task.DepartureCenter.v,
                    task.DepartureVelocity.v, body.radius, Launch.GetSurfaceState.RotationOmega(mgr, task.TargetBodyId),
                    tileFixed, task.StartPhysicsTick);
            }
            if (!quote.ok) return;
            var ll = Launch.GetSurfaceState.BodyLongLat(mgr, task.TargetBodyId,
                quote.tilePos - task.DepartureCenter.v, task.StartPhysicsTick);
            task.Destination = new LandingDestinationSnapshot
            {
                Tile = task.TargetTile, HasQuote = true, DeltaV = quote.deltaV,
                SurfaceDistance = quote.surfaceDistance, MaxSurfaceDistance = quote.maxDistance,
                LatitudeRad = ll.Latitude, LongitudeRad = ll.Longitude,
                Spot = SpaceGameComp.FormatLongLat(ll.Latitude, ll.Longitude)
            };
        }

        private static LandingReport CheckSourceIdentity(LandingTaskData task)
        {
            var sg = Current.Game.GetComponent<SpaceGameComp>();
            var group = sg.GetGroupById(task.GroupId);
            if (group == null || group.LandingTaskId != task.TaskId ||
                !group.GetEntityIds().OrderBy(id => id).SequenceEqual(task.EntityIds.OrderBy(id => id)))
                return LandingReport.Reject("PFL_LandingSourceUnavailable", "Source group identity changed.");
            if (!LandingSourceMapService.TryCollect(sg, group, out var maps, out var mapless, out var report)) return report;
            if (maps.Count != task.SourceMaps.Count || !mapless.OrderBy(id => id).SequenceEqual(task.MaplessEntityIds.OrderBy(id => id)))
                return LandingReport.Reject("PFL_LandingSourceUnavailable", "Source map identity changed.");
            foreach (var source in task.SourceMaps)
            {
                var live = maps.FirstOrDefault(m => m.MapId == source.MapId);
                if (live == null || !live.EntityIds.OrderBy(id => id).SequenceEqual(source.EntityIds.OrderBy(id => id)))
                    return LandingReport.Reject("PFL_LandingSourceUnavailable", "Source map owner changed.");
            }
            return LandingReport.Ok();
        }
    }
}
