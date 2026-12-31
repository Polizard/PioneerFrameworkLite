using System.Collections.Generic;
using PioneerFramework.Components;

namespace PioneerFramework.Launch;

/// <summary>一次起飞的实装值，按设计中储罐的装配顺序传递，独立于可复用的设计。</summary>
public sealed class GroundLaunchLoad
{
    public readonly record struct Tank(int Stage, string Propellant, double CapacityKg, double MassKg);

    public List<Tank> Tanks { get; } = new();
    public float PayloadKg { get; init; }

    public bool TryApply(IReadOnlyList<SpacePart> parts, out string reason)
    {
        reason = "Invalid fuel or payload for the assembled vehicle.";
        if (parts == null || !float.IsFinite(PayloadKg) || PayloadKg < 0) return false;
        var targets = new List<PropellantTankComponentData>(Tanks.Count);
        HullMassComponent? cargo = null;
        foreach (var part in parts)
        {
            if (part == null || part.isDestroyed) return false;
            if (cargo == null && part.GetComponent<PayloadBayComponentData>() != null)
                cargo = part.GetComponent<HullMassComponent>();
            var tank = part.GetComponent<PropellantTankComponentData>();
            if (tank == null) continue;
            if (targets.Count >= Tanks.Count) return false;
            var fill = Tanks[targets.Count];
            if (part.stageId != fill.Stage || string.IsNullOrEmpty(fill.Propellant)
                || tank.propellantDefName != fill.Propellant || tank.capacityKg != fill.CapacityKg
                || !double.IsFinite(fill.CapacityKg) || fill.CapacityKg <= 0
                || !double.IsFinite(fill.MassKg) || fill.MassKg < 0 || fill.MassKg > fill.CapacityKg)
                return false;
            targets.Add(tank);
        }
        if (targets.Count != Tanks.Count) return false;
        if (PayloadKg > 0 && (cargo == null || !float.IsFinite(cargo.mass + PayloadKg))) return false;

        // 完整校验后再写入新建部件。必须在质心和推进系统初始化之前执行。
        for (int i = 0; i < targets.Count; i++) targets[i].massKg = Tanks[i].MassKg;
        if (PayloadKg > 0) cargo!.mass += PayloadKg;
        reason = string.Empty;
        return true;
    }
}
