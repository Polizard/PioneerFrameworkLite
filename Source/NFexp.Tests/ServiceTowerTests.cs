using NFexp.Ground;
using Xunit;

namespace NFexp.Tests;

public sealed class ServiceTowerTests
{
    static GroundOrderRecord Countdown(int total,int left) => new()
    {
        phase=GroundOrderPhase.Countdown, countdownTicksTotal=total, countdownTicksLeft=left
    };

    [Theory]
    [InlineData(600,0f)]
    [InlineData(270,0f)]
    [InlineData(150,0.5f)]
    [InlineData(30,1f)]
    [InlineData(0,1f)]
    public void DefaultCountdownClearsBeforeIgnition(int left,float expected)
    {
        var order=Countdown(600,left);
        Assert.Equal(expected,ServiceTower.Ease(ServiceTower.Target(order)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(45)]
    [InlineData(120)]
    [InlineData(600)]
    [InlineData(1800)]
    public void CustomCountdownTravelsOnlyAwayFromRocket(int total)
    {
        var order=Countdown(total,total);
        float position=ServiceTower.Target(order);
        Assert.Equal(0f,position);
        while (order.countdownTicksLeft>0)
        {
            --order.countdownTicksLeft;
            float next=ServiceTower.Advance(position,ServiceTower.Target(order));
            Assert.InRange(next,position,1f);
            position=next;
        }
        Assert.Equal(1f,position);
        Assert.Equal(1f,ServiceTower.Target(null));
    }

    [Fact]
    public void WaitingAndCancellationKeepTheSamePhysicalPosition()
    {
        var order=Countdown(600,117);
        float position=ServiceTower.Advance(-1,ServiceTower.Target(order));
        Assert.InRange(position,0.6f,0.7f);
        order.waitingForOperatorTicks=90;
        Assert.Equal(position,ServiceTower.Advance(position,ServiceTower.Target(order)));
        order.phase=GroundOrderPhase.Built;
        for(int i=0;i<ServiceTower.TravelTicks;i++)
        {
            float next=ServiceTower.Advance(position,ServiceTower.Target(order));
            Assert.InRange(next,0f,position);
            Assert.InRange(position-next,0f,0.005f);
            position=next;
        }
        Assert.Equal(0f,position);
    }
}
