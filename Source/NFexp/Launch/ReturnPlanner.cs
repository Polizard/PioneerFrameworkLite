using System;
using PioneerFramework;
using PioneerFramework.Launch;

namespace NFexp.Launch;

/// <summary>返回轨迹预报。只读飞行快照，试算离轨窗口与修正量。实际运动、耗料、碰撞均由 PFL 执行。</summary>
public readonly struct ReturnPlanner
{
    public readonly double Radius, Mu, Area, Mass, Exhaust;
    public readonly AtmosphereProfile Air;
    public readonly DVector3 Spin, Home;
    public readonly record struct Window(double Wait, double Bank, double Cost);

    public ReturnPlanner(double radius, double mu, AtmosphereProfile air, DVector3 spin, DVector3 home,
        double area, double mass, double exhaust)
    {
        Radius = radius;
        Mu = mu;
        Air = air;
        Spin = spin;
        Home = home.normalized;
        Area = area;
        Mass = mass;
        Exhaust = exhaust;
    }

    public static DVector3 Turn(DVector3 v, DVector3 axis, double angle)
    {
        double c = Math.Cos(angle);
        return v * c + DVector3.Cross(axis, v) * Math.Sin(angle) + axis * (DVector3.Dot(axis, v) * (1 - c));
    }

    public DVector3 RotatePlanet(DVector3 v, double seconds) =>
        Spin.sqrMagnitude > 0 ? Turn(v, Spin.normalized, Spin.magnitude * seconds) : v;

    // 预报到稠密大气内横向速度耗尽附近。把星下点反转到当前时刻，再同当前殖民地比较。
    // 预报可用大步长，穿越大气顶时缩步。此处没有写入 PFL 的物理状态。
    public DVector3 Predict(DVector3 p, DVector3 v, double mass, double delay = 0)
    {
        double elapsed = 0;
        for (int i = 0; i < 2400; i++)
        {
            double r = p.magnitude;
            double h = r - Radius;
            if (h < 18000) return RotatePlanet(p.normalized, -delay - elapsed);
            double radial = DVector3.Dot(p, v) / r;
            if (elapsed > 4000 || (elapsed > 25 && radial > 5 && h > Air.topAltitude)) break;
            double dt = h > Air.topAltitude ? Math.Clamp((h - Air.topAltitude) / Math.Max(1, -radial), 0.05, 5) : 0.5;
            NBodyIntegrator.ComputeBodyAccelJerk(p, v, DVector3.zero, DVector3.zero, Mu, out var gravity, out var jerk);
            if (h < Air.topAltitude)
            {
                var flow = v - DVector3.Cross(Spin, p);
                double k = 0.5 * Air.Density(h) * Area * flow.magnitude / mass;
                gravity -= flow * (k / (1 + dt * k));
            }
            NBodyIntegrator.ThirdOrderTaylorStep(p, v, gravity, jerk, dt, out p, out v);
            elapsed += dt;
        }
        return DVector3.zero;
    }

    // 在切平面内解两个独立的落点误差分量，病态或无交点时拒绝该解。
    public bool Solve(DVector3 guess, DVector3 a, DVector3 b, out double x, out double y)
    {
        x = y = 0;
        if (guess.sqrMagnitude < 0.9 || a.sqrMagnitude < 0.9 || b.sqrMagnitude < 0.9) return false;
        var da = a - guess;
        var db = b - guess;
        var d = Home - guess;
        double det = DVector3.Dot(Home, DVector3.Cross(da, db));
        if (Math.Abs(det) < 1e-16) return false;
        x = DVector3.Dot(Home, DVector3.Cross(d, db)) / det;
        y = DVector3.Dot(Home, DVector3.Cross(da, d)) / det;
        return double.IsFinite(x) && double.IsFinite(y);
    }

    public static DVector3 Departure(DVector3 up, DVector3 tangent, double speed, double retro, double bank)
        => Turn(tangent, up, bank) * (speed - retro) - tangent * speed;

    public DVector3 ForecastWindow(DVector3 p, DVector3 v, double wait, double bank, double retro, out double cost)
    {
        var normal = DVector3.Cross(p, v).normalized;
        double angle = wait * v.magnitude / p.magnitude;
        var up = Turn(p.normalized, normal, angle);
        var tangent = DVector3.Cross(normal, up);
        var burn = Departure(up, tangent, v.magnitude, retro, bank);
        cost = burn.magnitude;
        return Predict(up * p.magnitude, tangent * v.magnitude + burn, Mass * Math.Exp(-cost / Exhaust), wait);
    }

    public bool TryWindow(DVector3 p, DVector3 v, double retro, double budget, out Window result)
    {
        result = default;
        double speed = v.magnitude;
        if (!(speed > retro && retro > 0 && budget > retro && Exhaust > 0 && Mass > 0 && Air.IsActive)) return false;
        var u = p.normalized;
        var n = DVector3.Cross(u, v).normalized;
        var tangent = DVector3.Cross(n, u);
        double rate = speed / p.magnitude;
        var first = ForecastWindow(p, v, 0, 0, retro, out _);
        if (first.sqrMagnitude < 0.9) return false;
        // 只用圆轨相位生成初值。随后同时求解点火时刻及离轨方向，考虑自转和跨轨偏差。
        double lead = Math.Atan2(DVector3.Dot(first, tangent), DVector3.Dot(first, u));
        double start = Math.Atan2(DVector3.Dot(Home, tangent), DVector3.Dot(Home, u)) - lead;
        start = (start % Math.Tau + Math.Tau) % Math.Tau;
        for (int pass = 0; pass < 24; pass++)
        {
            double wait = (start + pass * Math.Tau) / rate;
            for (int j = 0; j < 6; j++)
            {
                var goal = RotatePlanet(Home, wait);
                double error = Math.Atan2(DVector3.Dot(goal, tangent), DVector3.Dot(goal, u)) - lead - rate * wait;
                wait += Math.IEEERemainder(error, Math.Tau) / rate;
            }
            var atEntry = RotatePlanet(Home, wait + 1500);
            double bank = Math.Asin(Math.Clamp(DVector3.Dot(n, atEntry), -1, 1));
            if (Math.Abs(bank) * speed > budget * 1.35) continue;
            for (int j = 0; j < 7; j++)
            {
                var impact = ForecastWindow(p, v, wait, bank, retro, out double cost);
                if (impact.sqrMagnitude < 0.9 || cost > budget * 1.5) break;
                if ((impact - Home).magnitude * Radius < 300)
                {
                    if (wait < 0 || cost > budget) break;
                    result = new Window(wait, bank, cost);
                    return true;
                }
                var later = ForecastWindow(p, v, wait + 1, bank, retro, out _);
                var tilted = ForecastWindow(p, v, wait, bank + 0.0002, retro, out _);
                if (!Solve(impact, later, tilted, out double dt, out double db)) break;
                wait += Math.Clamp(dt, -400, 400);
                bank += Math.Clamp(db * 0.0002, -0.15, 0.15);
            }
        }
        return false;
    }

    public DVector3 Trim(DVector3 p, DVector3 v, double budget, out double miss)
    {
        var predicted = Predict(p, v, Mass);
        miss = (predicted - Home).magnitude * Radius;
        if (predicted.sqrMagnitude < 0.9 || miss < 600 || budget <= 0) return DVector3.zero;
        var up = p.normalized;
        var normal = DVector3.Cross(p, v - DVector3.Cross(Spin, p)).normalized;
        if (normal.sqrMagnitude < 0.9) normal = DVector3.Cross(up,
            Math.Abs(up.y) < 0.9 ? DVector3.up : DVector3.right).normalized;
        var along = DVector3.Cross(normal, up);
        var a = Predict(p, v + along, Mass);
        var b = Predict(p, v + normal, Mass);
        if (!Solve(predicted, a, b, out double x, out double y)) return DVector3.zero;
        var dv = along * x + normal * y;
        if (dv.magnitude > budget) dv = dv.normalized * budget;
        return dv;
    }
}
