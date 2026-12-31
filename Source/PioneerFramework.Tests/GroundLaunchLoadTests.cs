using System;
using PioneerFramework.Components;
using PioneerFramework.Launch;
using Xunit;

namespace PioneerFramework.Tests;

public class GroundLaunchLoadTests
{
    public static SpacePart MakeTank(int stage)
    {
        var part = new SpacePart { stageId = stage };
        part.AddComponent(new PropellantTankComponentData { propellantDefName = "test", massKg = 400d, capacityKg = 400d });
        return part;
    }

    [Fact]
    public void DryAndPartialTanksReachTheFlightExactlyAndCargoAddsMassOnce()
    {
        var first = MakeTank(0);
        var second = MakeTank(1);
        var cargo = new SpacePart();
        cargo.AddComponent(new HullMassComponent { mass = 12f });
        cargo.AddComponent(new PayloadBayComponentData());
        var load = new GroundLaunchLoad { PayloadKg = 100f };
        load.Tanks.Add(new(0,"test",400d,0d));
        load.Tanks.Add(new(1,"test",400d,175.5d));
        Assert.True(load.TryApply(new[] { first,cargo,second },out var why),why);
        Assert.Equal(0d,first.GetComponent<PropellantTankComponentData>()!.massKg);
        Assert.Equal(175.5d,second.GetComponent<PropellantTankComponentData>()!.massKg);
        Assert.Equal(112f,cargo.GetComponent<HullMassComponent>()!.mass);
    }

    [Theory]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(401d)]
    public void InvalidSecondTankCannotPartiallyUpdateFirst(double amount)
    {
        var first = MakeTank(0);
        var load = new GroundLaunchLoad();
        load.Tanks.Add(new(0,"test",400d,23d));
        load.Tanks.Add(new(1,"test",400d,amount));
        Assert.False(load.TryApply(new[] {first,MakeTank(1)},out _));
        Assert.Equal(400d,first.GetComponent<PropellantTankComponentData>()!.massKg);
    }

    [Fact]
    public void MissingBayOrTankAndWrongStageAreRejected()
    {
        var t = MakeTank(0);
        var load = new GroundLaunchLoad { PayloadKg=30f };
        load.Tanks.Add(new(0,"test",400d,5d));
        Assert.False(load.TryApply(new[] {t},out _));
        Assert.False(new GroundLaunchLoad().TryApply(new[] {t},out _));
        var wrong = new GroundLaunchLoad();
        wrong.Tanks.Add(new(7,"test",400d,3d));
        Assert.False(wrong.TryApply(new[] {t},out _));
        Assert.False(wrong.TryApply(Array.Empty<SpacePart>(),out _));
        Assert.Equal(400d,t.GetComponent<PropellantTankComponentData>()!.massKg);
    }
}
