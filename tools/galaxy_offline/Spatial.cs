namespace GalaxyOffline;

// 块级空间索引：只缓存 BlockKey -> BlockStarCount，不实体化星；空块靠计数直接剪枝。
public sealed class BlockStarIndex
{
    private readonly GalaxyGenerator _gen;
    private readonly Dictionary<BlockKey, int> _counts = new();
    public long Probed { get; private set; }   // Count() 调用次数（含缓存命中）
    public long Evaluated { get; private set; } // 真正执行 BlockStarCount 的次数
    public BlockStarIndex(GalaxyGenerator gen) { _gen = gen; }
    public int CachedBlocks => _counts.Count;
    public int Count(BlockKey key)
    {
        Probed++;
        if (!_counts.TryGetValue(key, out int n)) { n = _gen.BlockStarCount(key); _counts[key] = n; Evaluated++; }
        return n;
    }
}

public sealed class QueryStats
{
    public long BlocksProbed;     // 计数查询过的块数（含空块）
    public long BlocksGenerated;  // 真正逐星生成过的块数
    public long StarsScanned;     // 逐星生成并算了距离的星数
}

public sealed record StarHit(ulong Id, BlockKey Block, int LocalIndex, double DistanceLy, StarRecord Star, StarPosition Position);

public sealed record RangeResult(IReadOnlyList<StarHit> Hits, QueryStats Stats);

public sealed record NearestResult(bool Found, StarHit? Star, QueryStats Stats);

// 查询只走"块索引 + 邻域块"，不遍历/重建全银河；单个星用解析函数直接算，绝不缓存整盘星。
public static class BlockGeometry
{
    // 单星位移上界：|r(t)-r0| <= 2*amp，切向 |Δθ|*rg <= 2*amp，|z(t)-z0| <= 2*zAmp <= 240 ly，
    // amp <= min(0.04*max(r0,500), 1800)。故块内任意星任意时刻偏离其基础位置(块内)不超过
    // sqrt(8*ampMax^2 + 240^2)。全局最大 = sqrt(8*1800^2 + 240^2) ≈ 5096.8 ly。
    public const double MaxZAmplitudeLy = 120.0;
    public const double MaxAmpLy = 1800.0;
    public const double V0LyPerYear = 220.0 / 299792.458;
    public static readonly double GlobalDisplacementBoundLy = Math.Sqrt(8.0 * MaxAmpLy * MaxAmpLy + 4.0 * MaxZAmplitudeLy * MaxZAmplitudeLy);

    public static BlockKey BlockContaining(double x, double y, double z, double side)
    {
        // 块 k 覆盖 [(k-0.5)*side, (k+0.5)*side]
        return new BlockKey((int)Math.Floor(x / side + 0.5), (int)Math.Floor(y / side + 0.5), (int)Math.Floor(z / side + 0.5));
    }

    // 点到块立方体 AABB 的最短距离（点在块内 = 0）。
    public static double AabbDistance(BlockKey key, StarPosition p, double side)
    {
        double dx = Math.Max(0.0, Math.Abs(p.X - key.X * side) - side * 0.5);
        double dy = Math.Max(0.0, Math.Abs(p.Y - key.Y * side) - side * 0.5);
        double dz = Math.Max(0.0, Math.Abs(p.Z - key.Z * side) - side * 0.5);
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    // 该块内任意星在给定 t 偏离基础位置的上界：转动弦长 + 本轮变化 + z 简谐变化（无漏星，t 小时很紧）。
    public static double DisplacementBoundAt(BlockKey key, double side, double years)
    {
        double t = Math.Abs(years);
        if (t == 0.0) return 0.0;
        double h = side * 0.5;
        double maxX = (Math.Abs((double)key.X) + 0.5) * side;
        double maxY = (Math.Abs((double)key.Y) + 0.5) * side;
        double r0Max = Math.Sqrt(maxX * maxX + maxY * maxY);
        double minX = Math.Max(0.0, Math.Abs((double)key.X * side) - h);
        double minY = Math.Max(0.0, Math.Abs((double)key.Y * side) - h);
        double r0Min = Math.Sqrt(minX * minX + minY * minY);
        double ampMax = Math.Min(0.04 * Math.Max(r0Max, 500.0), MaxAmpLy);
        double rgMin = Math.Max(50.0, r0Min - ampMax);
        double omegaMax = V0LyPerYear / rgMin;
        double kappaMax = Math.Sqrt(2.0) * omegaMax;
        double nuMax = 2.4 * omegaMax;
        double rMaxPos = r0Max + 2.0 * ampMax;
        double angle = Math.Min(Math.PI, omegaMax * t);
        double rotChord = 2.0 * rMaxPos * Math.Sin(angle * 0.5);
        double epi = 2.0 * Math.Sqrt(2.0) * ampMax * Math.Min(1.0, kappaMax * t * 0.5);
        double zBound = 2.0 * MaxZAmplitudeLy * Math.Min(1.0, nuMax * t * 0.5);
        return rotChord + epi + zBound;
    }

    // 全局上界：平转弦长 <= v0*t；本轮/垂直用保守系数覆盖所有半径。
    public static double GlobalDisplacementBoundAt(double years, double diskRadiusLy)
    {
        double t = Math.Abs(years);
        if (t == 0.0) return 0.0;
        double vt = V0LyPerYear * t;
        double rMax = diskRadiusLy * 2.2;
        double rot = Math.Min(vt, 2.0 * (rMax + 2.0 * MaxAmpLy));
        double epi = Math.Min(GlobalDisplacementBoundLy, 0.30 * vt);
        double z = Math.Min(2.0 * MaxZAmplitudeLy, 2.0 * MaxZAmplitudeLy * Math.Min(1.0, 0.024 * vt));
        return rot + epi + z;
    }
}

public static class SpatialQueries
{
    private static void RequireFinite(StarPosition p, string name)
    {
        if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.Z))
            throw new ArgumentException(name + " must have finite coordinates", name);
    }

    // 范围查询：返回 PositionAt(t) 落在以 center 为球心、radiusLy 为半径球内的所有星，按 Id 升序。
    // t == 0 时星位置就是块内基础位置（块立方体内），只查与球相交的块；
    // t != 0 时用每块位移上界把半径外扩（AABB 距离 <= R + D_block），再逐星按真实位置过滤——无漏星但更慢。
    public static RangeResult QueryRange(GalaxyGenerator gen, BlockStarIndex index, StarPosition center, double radiusLy, double years = 0.0)
    {
        RequireFinite(center, nameof(center));
        if (!double.IsFinite(radiusLy) || radiusLy < 0.0) throw new ArgumentOutOfRangeException(nameof(radiusLy), "radius must be finite and >= 0");
        if (!double.IsFinite(years)) throw new ArgumentOutOfRangeException(nameof(years));
        double side = gen.Config.BlockSideLy;
        double half = side * 0.5;
        double reach = radiusLy + (years == 0.0 ? 0.0 : BlockGeometry.GlobalDisplacementBoundAt(years, gen.Config.DiskRadiusLy));
        QueryStats stats = new();
        List<StarHit> hits = new();
        long x0 = (long)Math.Floor((center.X - reach) / side - 0.5);
        long x1 = (long)Math.Ceiling((center.X + reach) / side + 0.5);
        long y0 = (long)Math.Floor((center.Y - reach) / side - 0.5);
        long y1 = (long)Math.Ceiling((center.Y + reach) / side + 0.5);
        long z0 = (long)Math.Floor((center.Z - reach) / side - 0.5);
        long z1 = (long)Math.Ceiling((center.Z + reach) / side + 0.5);
        // StarIdentity 的 12 位坐标域是 [-2048, 2047]；域外块无合法 ID 且盘密度为 0，钳到域内不丢星。
        x0 = Math.Max(x0, -2048); x1 = Math.Min(x1, 2047);
        y0 = Math.Max(y0, -2048); y1 = Math.Min(y1, 2047);
        z0 = Math.Max(z0, -2048); z1 = Math.Min(z1, 2047);
        double r2 = radiusLy * radiusLy;
        for (long bx = x0; bx <= x1; bx++)
        {
            for (long by = y0; by <= y1; by++)
            {
                for (long bz = z0; bz <= z1; bz++)
                {
                    BlockKey key = new((int)bx, (int)by, (int)bz);
                    int n = index.Count(key);
                    if (n <= 0) continue;
                    double blockBound = years == 0.0 ? 0.0 : BlockGeometry.DisplacementBoundAt(key, side, years);
                    if (BlockGeometry.AabbDistance(key, center, side) > radiusLy + blockBound) continue;
                    stats.BlocksGenerated++;
                    stats.StarsScanned += n;
                    for (int i = 0; i < n; i++)
                    {
                        StarIdentity ident = new(key, i);
                        StarRecord star = gen.GenerateStar(ident);
                        StarPosition pos = gen.PositionAt(star, years);
                        double dx = pos.X - center.X, dy = pos.Y - center.Y, dz = pos.Z - center.Z;
                        double d2 = dx * dx + dy * dy + dz * dz;
                        if (d2 <= r2) hits.Add(new StarHit(star.Id, key, i, Math.Sqrt(d2), star, pos));
                    }
                }
            }
        }
        hits.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        return new RangeResult(hits, stats);
    }

    // 最近星查询：按块下界做 best-first 邻域扩张。
    // 下界 = 点到块 AABB 的距离（t=0 精确）或 max(0, AABB 距离 - D_block)（t!=0 保守）。
    // 弹出块下界 > 已找到的最近距离即停；距离相同按 Id 小者优先。maxRadiusLy 必须有限，避免空旷处无限扩张。
    public static NearestResult Nearest(GalaxyGenerator gen, BlockStarIndex index, StarPosition point, double maxRadiusLy, double years = 0.0)
    {
        RequireFinite(point, nameof(point));
        if (!double.IsFinite(maxRadiusLy) || maxRadiusLy <= 0.0) throw new ArgumentOutOfRangeException(nameof(maxRadiusLy), "maxRadius must be finite and > 0");
        if (!double.IsFinite(years)) throw new ArgumentOutOfRangeException(nameof(years));
        double side = gen.Config.BlockSideLy;
        QueryStats stats = new();
        PriorityQueue<BlockKey, BlockBound> queue = new();
        HashSet<BlockKey> visited = new();
        double LowerBound(BlockKey key)
        {
            double d = BlockGeometry.AabbDistance(key, point, side);
            if (years == 0.0) return d;
            return Math.Max(0.0, d - BlockGeometry.DisplacementBoundAt(key, side, years));
        }
        void Push(BlockKey key)
        {
            if (visited.Add(key)) queue.Enqueue(key, new BlockBound(LowerBound(key), key));
        }
        Push(BlockGeometry.BlockContaining(point.X, point.Y, point.Z, side));
        bool found = false;
        StarHit? best = null;
        double bestDist = double.PositiveInfinity;
        while (queue.TryDequeue(out BlockKey key, out BlockBound bound))
        {
            if (bound.Bound > maxRadiusLy) break;
            if (found && bound.Bound > bestDist) break;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (dx != 0 || dy != 0 || dz != 0) Push(new BlockKey(key.X + dx, key.Y + dy, key.Z + dz));
            stats.BlocksProbed++;
            int n = index.Count(key);
            if (n <= 0) continue;
            stats.BlocksGenerated++;
            stats.StarsScanned += n;
            for (int i = 0; i < n; i++)
            {
                StarRecord star = gen.GenerateStar(new StarIdentity(key, i));
                StarPosition pos = gen.PositionAt(star, years);
                double dx = pos.X - point.X, dy = pos.Y - point.Y, dz = pos.Z - point.Z;
                double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (dist > maxRadiusLy) continue;
                if (!found || dist < bestDist || (dist == bestDist && best != null && star.Id < best.Id))
                {
                    found = true;
                    bestDist = dist;
                    best = new StarHit(star.Id, key, i, dist, star, pos);
                }
            }
        }
        return new NearestResult(found, best, stats);
    }

    private readonly record struct BlockBound(double Bound, BlockKey Key) : IComparable<BlockBound>
    {
        public int CompareTo(BlockBound other)
        {
            int c = Bound.CompareTo(other.Bound);
            if (c != 0) return c;
            c = Key.X.CompareTo(other.Key.X);
            if (c != 0) return c;
            c = Key.Y.CompareTo(other.Key.Y);
            if (c != 0) return c;
            return Key.Z.CompareTo(other.Key.Z);
        }
    }
}
