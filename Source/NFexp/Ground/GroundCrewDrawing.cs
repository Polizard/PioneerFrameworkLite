using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace NFexp.Ground;

public static class GroundCrewDrawing
{
    static Vector3 Above(Vector3 p, float offset = 0)
    {
        p.y = AltitudeLayer.MoteOverhead.AltitudeFor() + offset;
        return p;
    }

    public static Vector3 Hoist(JobDriver_GroundCrew crew)
    {
        float time = crew.Task == GroundTask.Unload ? 1 - crew.Progress : crew.Progress;
        var foot = crew.pawn.DrawPos;
        var socket = crew.Site.DrawPos + Vector3.forward * (crew.Pad!.IsSimple ? 1.5f : 2.25f);
        var hook = Vector3.Lerp(foot,socket,Mathf.SmoothStep(0,1,time));
        hook.z += Mathf.Sin(time * Mathf.PI) * 0.9f;
        return Above(hook,0.02f);
    }

    static void Segment(Vector3 a, Vector3 b, bool flowing, bool reverse, int phase)
    {
        GenDraw.DrawLineBetween(Above(a),Above(b),SimpleColor.Orange,0.13f);
        if (!flowing) return;
        float u = ((Find.TickManager.TicksGame + 15 * phase) % 45) / 45f;
        if (reverse) (a,b) = (b,a);
        GenDraw.DrawLineBetween(Above(Vector3.Lerp(a,b,u),0.01f),
            Above(Vector3.Lerp(a,b,u + 0.38f),0.01f),SimpleColor.Cyan,0.095f);
    }

    static void Hose(Thing tank, List<IntVec3> route, Vector3 end, bool flowing, bool reverse, float extension = 1f)
    {
        var a = tank.DrawPos;
        for (int i = 0; i <= route.Count; i++)
        {
            var b = i == route.Count ? end : route[i].ToVector3Shifted();
            float fraction = (route.Count + 1)*extension - i;
            if (fraction <= 0) break;
            if (fraction < 1f) b = Vector3.Lerp(a,b,fraction);
            Segment(a,b,flowing,reverse,i);
            a = b;
        }
    }

    public static void Draw(Thing site, GroundServicePlan? plan)
    {
        if (!site.Spawned || site.Map != Find.CurrentMap) return;
        if (plan == null && site.TryGetComp<CompPropellantStore>()?.intakeEnabled != true) return;
        if (plan != null && plan.hoseStoreId >= 0 && plan.route.Count != 0 &&
            plan.outlet is { Spawned:true } tank && tank.Map == site.Map)
            Hose(tank,plan.route,site.DrawPos,plan.flowing,plan.draining,plan.ExtendedFraction);
        var worker = GroundCrew.Worker(site);
        if (worker == null) return;
        if (worker.Task == GroundTask.Connect && (worker.Laying || worker.Working) && worker.Source is { Spawned:true } source)
            Hose(source,worker.path,worker.Laying ? worker.pawn.DrawPos : site.DrawPos,false,false);
        if (!worker.Working) return;
        if (worker.Task is GroundTask.Install or GroundTask.Unload)
        {
            var hook = Hoist(worker);
            var head = Above(worker.Site.DrawPos + Vector3.forward * (worker.Pad!.IsSimple ? 2.1f : 3f));
            var trolley = Above(new Vector3(hook.x,0,Mathf.Max(head.z,hook.z + 0.45f)));
            GenDraw.DrawLineBetween(head,trolley,SimpleColor.Orange,0.12f);
            GenDraw.DrawLineBetween(trolley,hook,SimpleColor.White,0.044f);
            if (worker.Task == GroundTask.Unload && worker.Pad.Manifest is { Count: > 0 } manifest)
            {
                var item = manifest.Items[0];
                item.Graphic.Draw(hook,Rot4.North,item);
            }
        }
        else if (worker.Task is not (GroundTask.Connect or GroundTask.Recover))
            Segment(worker.pawn.DrawPos,site.DrawPos,true,worker.Task == GroundTask.DrainPad,0);
    }
}
