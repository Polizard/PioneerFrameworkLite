using System;
using System.Linq;
using System.Collections.Generic;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Research;
using NFexp.Testing;
using NFexp.Payload;
using PioneerFramework;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Ships;
using RimWorld;
using UnityEngine;
using Verse;
using static NFexp.UI.FlightDesk;

namespace NFexp.UI;

public sealed class PlaceWorker_Flight : PlaceWorker
{
    public override void DrawGhost(ThingDef def, IntVec3 center, Rot4 rot, Color ghostCol, Thing? thing = null)
    {
        float radius = def.GetCompProperties<CompProperties_EngineTestConsole>()?.standSearchRadius
            ?? def.GetCompProperties<CompProperties_EngineStand>()?.explosionEffectRadius
            ?? def.GetCompProperties<CompProperties_AssemblyCenter>()?.padSearchRadius
            ?? def.GetCompProperties<CompProperties_LaunchConsole>()?.linkRadius
            ?? def.GetCompProperties<CompProperties_PropellantStore>()?.serviceRadius
            ?? PayloadSearchRules.DefaultPadSearchRadius;
        Coverage(def,center,radius,thing);
    }

    public static void Coverage(ThingDef def, IntVec3 center, float radius, Thing? self)
    {
        var map=Find.CurrentMap;
        if (map==null || !center.IsValid || radius<=0) return;
        var origin=center.ToVector3Shifted();
        if (radius < GenRadial.MaxRadialPatternRadius) GenDraw.DrawRadiusRing(center,radius);
        else
        {
            Vector3 point(float angle) => origin+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*radius;
            for (int i=0; i<96; i++)
                GenDraw.DrawLineBetween(point(i*Mathf.PI/48),point((i+1)*Mathf.PI/48));
        }
        foreach (var b in map.listerBuildings.allBuildingsColonist)
        {
            if (b==self) continue;
            float link = def.defName switch
            {
                "DMSNF_LaunchPad" => b.TryGetComp<CompPropellantStore>()?.Props.serviceRadius ??
                    b.TryGetComp<CompLaunchConsole>()?.Props.linkRadius ??
                    b.TryGetComp<CompAssemblyCenter>()?.Props.padSearchRadius ?? 0,
                "DMSNF_EngineTestStand" => b.TryGetComp<CompEngineTestConsole>()?.Props.standSearchRadius ?? 0,
                "DMSNF_EngineTestConsole" when b.TryGetComp<CompEngineStand>() != null => radius,
                "DMSNF_AssemblyCenter" or "DMSNF_LaunchConsole" or "DMSNF_PropellantStore"
                    when b.TryGetComp<CompLaunchPad>() is { IsSimple:false } => radius,
                _ => 0
            };
            if (link>0 && (b.Position-center).LengthHorizontalSquared <= link*link)
                GenDraw.DrawLineBetween(origin,b.Position.ToVector3Shifted());
        }
    }
}
