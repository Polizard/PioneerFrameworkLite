using System;
using NFexp.Ground;
using PioneerFramework.Launch;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace NFexp.Launch;

/// <summary>返场箭体。以原发射台为落点，接地后留在原位，地勤回收完成后清场。</summary>
public sealed class ReturningRocket : Thing
{
    public int launchId = -1;
    public int padId = -1;
    public int touchdownTick = -1;
    public int lastBurnTick = -1;
    public float height = 30f;
    public bool Landed => touchdownTick >= 0;
    public int Age => Landed ? Math.Max(0, AerospaceGroundService.CurrentTick - touchdownTick) : 0;
    public bool Ready => Landed && Age >= RocketReturn.SettleTicks;
    public bool Braking => !Landed && lastBurnTick >= 0 && AerospaceGroundService.CurrentTick - lastBurnTick <= 4;
    public bool VisibleAtPad => Spawned && Map == Find.CurrentMap && !WorldRendererUtility.WorldSelected &&
        Find.CameraDriver != null && Find.CameraDriver.CurrentViewRect.Contains(Position);

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref launchId, "nfReturnFlight", -1);
        Scribe_Values.Look(ref padId, "nfReturnPad", -1);
        Scribe_Values.Look(ref touchdownTick, "nfReturnTouchdown", -1);
        Scribe_Values.Look(ref lastBurnTick, "nfReturnBurn", -1);
        Scribe_Values.Look(ref height, "nfReturnHeight", 30f);
    }

    public void Descend(double altitude, bool thrust)
    {
        if (Landed) return;
        height = RocketReturn.ScreenHeight(altitude);
        if (thrust) lastBurnTick = AerospaceGroundService.CurrentTick;
    }

    public void Land(int tick, bool playImpact)
    {
        if (Landed) return;
        touchdownTick = Math.Max(0, tick);
        height = 0;
        if (!playImpact || !VisibleAtPad) return;
        Find.CameraDriver.shaker.DoShake(0.085f);
        DustRing(18, 3.4f);
    }

    public Thing? Pad
    {
        get
        {
            if (Spawned)
                foreach (Thing t in Position.GetThingList(Map))
                    if (t.thingIDNumber == padId) return t;
            return null;
        }
    }

    protected override void Tick()
    {
        base.Tick();
        if (!Spawned) return;
        var flight = AerospaceGroundService.Instance?.GetLaunch(launchId);
        if (flight == null || flight.settled || Pad == null)
        {
            if (flight?.returnVehicle == this) flight.returnVehicle = null;
            Destroy(DestroyMode.Vanish);
            return;
        }
        if (Braking && height < 3.6f && AerospaceGroundService.CurrentTick % 8 == 0 && VisibleAtPad)
            DustRing(4, 1.6f);
    }

    public void DustRing(int count, float speed)
    {
        // 只使用视觉参数，不因镜头位置改变游戏随机序列。
        Rand.PushState(thingIDNumber ^ AerospaceGroundService.CurrentTick);
        try
        {
            var center = Position.ToVector3Shifted();
            for (int i = 0; i < count; ++i)
            {
                float angle = 360f * i / count + Rand.Range(-6f, 6f);
                var dir = Quaternion.Euler(0, angle, 0) * Vector3.forward;
                var puff = FleckMaker.GetDataStatic(center + dir * 0.7f, Map,
                    FleckDefOf.DustPuffThick, Rand.Range(1.1f, 2.2f));
                puff.velocityAngle = angle;
                puff.velocitySpeed = speed * Rand.Range(0.7f, 1.15f);
                puff.rotationRate = Rand.Range(-45f, 45f);
                Map.flecks.CreateFleck(puff);
            }
        }
        finally { Rand.PopState(); }
    }

    private static Mesh? flame;

    // 在地图平面画有实体宽度的金属杆，避免远景下细线被工位底纹遮没。
    public static void DrawBar(Vector3 start, Vector3 end, float width, Color color)
    {
        var delta = end - start;
        float length = delta.magnitude;
        if (length < 0.01f) return;
        var rotation = Quaternion.Euler(0, Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg, 0);
        var matrix = Matrix4x4.TRS((start + end) * 0.5f, rotation, new Vector3(width, 1f, length));
        Graphics.DrawMesh(MeshPool.plane10, matrix, SolidColorMaterials.SimpleSolidColorMaterial(color, true), 0);
    }

    protected override void DrawAt(Vector3 drawLoc, bool flip = false)
    {
        if (!Spawned || Map != Find.CurrentMap || WorldComponent_GravshipController.GravshipRenderInProgess) return;
        Vector3 foot = drawLoc + Vector3.forward * height;
        foot.y = AltitudeLayer.Skyfaller.AltitudeFor();
        // 起飞和返回使用同一张火箭贴图，喷口位于图心下方约 4.7 格。
        float settle = Landed && Age < 26 ? Mathf.Sin(Age * Mathf.PI / 26f) * 0.13f : 0f;
        var nozzle = foot + Vector3.forward * (0.32f - settle);
        float spread = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(6, 1, height));
        if (spread > 0)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var end = foot + Vector3.right * (side * (0.48f + spread * 1.22f));
                var joint = nozzle + Vector3.forward * 1.65f + Vector3.right * (side * 0.63f);
                var edge = Vector3.right * 0.29f;
                var steel = new Color(0.17f, 0.19f, 0.22f);
                DrawBar(joint, end, 0.24f, steel);
                DrawBar(joint + Vector3.up * 0.01f, end + Vector3.up * 0.01f, 0.12f, Color.white);
                DrawBar(end - edge, end + edge, 0.20f, steel);
            }
        }
        if (Braking)
        {
            flame ??= CompRocketExhaustTrail.CreatePlumeMesh();
            float length = Mathf.Min(height + 0.4f, 3.35f + 0.3f * Mathf.Sin(AerospaceGroundService.CurrentTick * 0.7f));
            var matrix = Matrix4x4.TRS(nozzle + Vector3.forward * 0.12f, Quaternion.Euler(0,180,0),
                new Vector3(1.14f,1f,length));
            Graphics.DrawMesh(flame, matrix, SolidColorMaterials.SimpleSolidColorMaterial(Color.white, true), 0);
        }
        Graphic.Draw(nozzle + Vector3.forward * 4.7f, Rot4.North, this);
        if (Landed && Pad is { } site && GroundCrew.Worker(site) is { Task:GroundTask.Recover, Working:true } worker &&
            worker.job.count == launchId && worker.Pad?.Manifest is { Recovering:true, Count:>0 } cargo)
            DrawExtraction(worker, cargo.Items[0], nozzle);
    }

    public static float Extraction(float progress) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.22f, 0.94f, progress));

    public static void DrawExtraction(JobDriver_GroundCrew worker, Thing item, Vector3 nozzle)
    {
        float progress = worker.Progress;
        var hatch = nozzle + Vector3.forward * 2.35f;
        hatch.y = AltitudeLayer.Skyfaller.AltitudeFor() + 0.05f;
        var hands = worker.pawn.DrawPos;
        hands.y = hatch.y;
        float t = Extraction(progress);
        var hook = Vector3.Lerp(hatch, hands, t) + Vector3.forward * (Mathf.Sin(t * Mathf.PI) * 0.8f);
        var rail = new Vector3(hook.x, hatch.y, Mathf.Max(hatch.z + 1.3f, hook.z + 0.4f));
        DrawBar(hatch + Vector3.forward * 1.3f, rail, 0.17f, new Color(0.98f, 0.55f, 0.18f));
        DrawBar(rail, hook, 0.085f, Color.white);
        if (progress >= 0.22f) item.Graphic.Draw(hook + Vector3.up * 0.02f, Rot4.North, item);
    }
}
