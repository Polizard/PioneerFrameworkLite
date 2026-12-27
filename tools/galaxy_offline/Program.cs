using System.Diagnostics;
using System.Globalization;

namespace GalaxyOffline;

public sealed record GalaxyConfig(string Seed, long TargetStars, double DiskRadiusLy = 50000.0, double DiskScaleLy = 15000.0, double DiskScaleHeightLy = 500.0, double BlockSideLy = 500.0, int CacheCapacity = 64);

public readonly record struct BlockKey(int X, int Y, int Z);

public readonly record struct StarIdentity(BlockKey Block, int LocalIndex)
{
    // 12 bits per block coordinate (signed, bias 2048) + 20 bits local index = 56 bits.
    public ulong Pack() => ((ulong)(uint)(Block.X + 2048) & 0xFFFUL)
        | (((ulong)(uint)(Block.Y + 2048) & 0xFFFUL) << 12)
        | (((ulong)(uint)(Block.Z + 2048) & 0xFFFUL) << 24)
        | ((ulong)(uint)LocalIndex << 36);
    public static bool TryUnpack(ulong id, out StarIdentity identity)
    {
        int x = (int)((id & 0xFFFUL)) - 2048;
        int y = (int)((id >> 12) & 0xFFFUL) - 2048;
        int z = (int)((id >> 24) & 0xFFFUL) - 2048;
        int local = (int)((id >> 36) & 0xFFFFFUL);
        identity = new StarIdentity(new BlockKey(x, y, z), local);
        return x >= -2048 && x <= 2047 && y >= -2048 && y <= 2047 && z >= -2048 && z <= 2047;
    }
}

public sealed class StarRecord
{
    public ulong Id;
    public int LocalIndex;
    public double MassSolar;
    public string Spectral = "";
    public double TemperatureK;
    public int Planets;
    public double GuidingRadiusLy;
    public double BaseAngleRad;
    public double RadialAmplitudeLy;
    public double RadialPhaseRad;
    public double ZLy;
    public double ZAmplitudeLy;
    public double ZPhaseRad;
    public double OmegaRadPerYear;
}

public readonly record struct StarPosition(double X, double Y, double Z);

public sealed class StarBlock
{
    public BlockKey Key;
    public StarRecord[] Stars = Array.Empty<StarRecord>();
    public int ExpectedCount;
}

public sealed class Rng64
{
    private ulong _state;
    public Rng64(ulong seed) { _state = seed | 1UL; }
    public ulong NextULong()
    {
        ulong z = (_state += 0x9E3779B97F4A7C15UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
    public double NextDouble() => (NextULong() >> 11) * (1.0 / 9007199254740992.0);
    public int NextInt(int max) => max <= 1 ? 0 : (int)(NextULong() % (ulong)max);
    public double NextGaussian()
    {
        double u1 = Math.Max(NextDouble(), 1e-12);
        double u2 = NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}

public static class Hash64
{
    public static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }
    public static ulong Seed(string text, uint salt)
    {
        ulong h = 1469598103934665603UL ^ salt;
        foreach (char c in text) { h ^= c; h *= 1099511628211UL; }
        return Mix(h);
    }
    public static ulong Combine(ulong a, ulong b) => Mix(a ^ Mix(b));
}

public sealed class GalaxyGenerator
{
    public GalaxyConfig Config { get; }
    public ulong SeedHash { get; }
    public double DensityNormalization { get; }
    public double V0LyPerYear { get; } = 220.0 / 299792.458; // 220 km/s flat rotation curve
    private const double TwoPi = Math.PI * 2.0;

    public GalaxyGenerator(GalaxyConfig config)
    {
        Config = config;
        SeedHash = Hash64.Seed(config.Seed, 0x51A7C0DEu);
        DensityNormalization = ComputeNormalization();
    }

    public double DensityRaw(double x, double y, double z)
    {
        double r = Math.Sqrt(x * x + y * y);
        if (r > Config.DiskRadiusLy * 2.2) return 0.0;
        double theta = Math.Atan2(y, x);
        double arm = 1.0 + 0.35 * Math.Cos(2.0 * (theta - 2.2 * Math.Log(Math.Max(r, 1.0) / 8000.0)));
        double radial = Math.Exp(-r / Config.DiskScaleLy);
        if (r < 1500.0) radial *= 1.0 + 0.8 * Math.Exp(-(r * r) / (1500.0 * 1500.0)); // 轻微核球
        double zh = z / Config.DiskScaleHeightLy;
        double sech = 1.0 / Math.Cosh(Math.Clamp(zh, -20.0, 20.0));
        return radial * sech * sech * Math.Max(0.05, arm);
    }

    private double ComputeNormalization()
    {
        double sum = 0.0;
        double rMax = Config.DiskRadiusLy * 2.2;
        double zMax = Config.DiskScaleHeightLy * 8.0;
        int nr = 160, nz = 48, na = 24;
        double dr = rMax / nr, dz = (2.0 * zMax) / nz, da = TwoPi / na;
        for (int ir = 0; ir < nr; ir++)
        {
            double r = (ir + 0.5) * dr;
            for (int iz = 0; iz < nz; iz++)
            {
                double z = -zMax + (iz + 0.5) * dz;
                double zsum = 0.0;
                for (int ia = 0; ia < na; ia++)
                {
                    double a = ia * da;
                    zsum += DensityRaw(r * Math.Cos(a), r * Math.Sin(a), z);
                }
                sum += zsum * r * dr * dz * da;
            }
        }
        return sum;
    }

    public double BlockDensity(BlockKey key)
    {
        double h = Config.BlockSideLy * 0.5;
        double cx = key.X * Config.BlockSideLy, cy = key.Y * Config.BlockSideLy, cz = key.Z * Config.BlockSideLy;
        return DensityRaw(cx, cy, cz);
    }

    public double BlockExpectedStars(BlockKey key)
    {
        double vol = Config.BlockSideLy * Config.BlockSideLy * Config.BlockSideLy;
        double raw = BlockDensity(key) * vol;
        return Config.TargetStars * raw / DensityNormalization;
    }

    public int BlockStarCount(BlockKey key)
    {
        double lambda = BlockExpectedStars(key);
        if (lambda <= 1e-9) return 0;
        // 确定性泊松采样（Knuth，大 lambda 用正态近似）
        ulong s = Hash64.Combine(SeedHash, (ulong)(uint)key.X * 0x9E3779B185EBCA87UL ^ (ulong)(uint)key.Y * 0xC2B2AE3D27D4EB4FUL ^ (ulong)(uint)key.Z * 0x165667B19E3779F9UL);
        Rng64 rng = new Rng64(s);
        if (lambda < 30.0)
        {
            double L = Math.Exp(-lambda), p = 1.0; int k = 0;
            do { k++; p *= rng.NextDouble(); } while (p > L && k < 100000);
            return k - 1;
        }
        double g = rng.NextGaussian();
        return Math.Max(0, (int)Math.Round(lambda + Math.Sqrt(lambda) * g));
    }

    private ulong StarSeed(StarIdentity id) => Hash64.Combine(SeedHash, id.Pack());

    public StarRecord GenerateStar(StarIdentity id)
    {
        Rng64 rng = new Rng64(StarSeed(id));
        double u = rng.NextDouble();
        double mass = SampleKroupaMass(rng);
        string spectral = SpectralOf(mass);
        double temp = TemperatureOf(mass);
        int planets = PlanetCount(mass, rng);
        // 基础位置：块内均匀分布（块级密度已给出旋臂/盘轮廓）
        double side = Config.BlockSideLy;
        double bx = id.Block.X * side, by = id.Block.Y * side, bz = id.Block.Z * side;
        double x0 = bx + (rng.NextDouble() - 0.5) * side;
        double y0 = by + (rng.NextDouble() - 0.5) * side;
        double z0 = bz + (rng.NextDouble() - 0.5) * side;
        double r0 = Math.Sqrt(x0 * x0 + y0 * y0);
        double phi0 = Math.Atan2(y0, x0);
        double phase = rng.NextDouble() * TwoPi;
        double amp = Math.Min(0.04 * Math.Max(r0, 500.0), 1800.0) * rng.NextDouble();
        double rg = Math.Max(50.0, r0 - amp * Math.Cos(phase));
        double omega = V0LyPerYear / rg;
        double zAmp = Math.Min(180.0, 40.0 + 80.0 * rng.NextDouble());
        StarRecord star = new StarRecord
        {
            Id = id.Pack(), LocalIndex = id.LocalIndex, MassSolar = mass, Spectral = spectral, TemperatureK = temp, Planets = planets,
            GuidingRadiusLy = rg, BaseAngleRad = phi0, RadialAmplitudeLy = amp, RadialPhaseRad = phase, ZLy = z0, ZAmplitudeLy = zAmp, ZPhaseRad = rng.NextDouble() * TwoPi, OmegaRadPerYear = omega,
        };
        return star;
    }

    private static double SampleKroupaMass(Rng64 rng)
    {
        // 0.08–50 Msun，分段幂律：0.08–0.5 (α=1.3)，0.5–50 (α=2.3)；解析反变换采样
        const double mMin = 0.08, mBreak = 0.5, mMax = 50.0;
        double i1 = (Math.Pow(mBreak, -0.3) - Math.Pow(mMin, -0.3)) / -0.3;
        double i2 = (Math.Pow(mMax, -1.3) - Math.Pow(mBreak, -1.3)) / -1.3;
        double u = rng.NextDouble();
        if (u < i1 / (i1 + i2))
        {
            double u2 = rng.NextDouble();
            double a = Math.Pow(mMin, -0.3), b = Math.Pow(mBreak, -0.3);
            return Math.Pow(a + u2 * (b - a), -1.0 / 0.3);
        }
        else
        {
            double u2 = rng.NextDouble();
            double a = Math.Pow(mBreak, -1.3), b = Math.Pow(mMax, -1.3);
            return Math.Pow(a + u2 * (b - a), -1.0 / 1.3);
        }
    }

    private static string SpectralOf(double mass) => mass >= 16.0 ? "O" : mass >= 2.1 ? "B" : mass >= 1.4 ? "A" : mass >= 1.04 ? "F" : mass >= 0.8 ? "G" : mass >= 0.45 ? "K" : "M";
    private static double TemperatureOf(double mass)
    {
        if (mass >= 16.0) return 30000 + 24000 * (mass - 16.0) / 34.0;
        if (mass >= 2.1) return 10000 + 20000 * (mass - 2.1) / 13.9;
        if (mass >= 1.4) return 7500 + 2500 * (mass - 1.4) / 0.7;
        if (mass >= 1.04) return 6000 + 1500 * (mass - 1.04) / 0.36;
        if (mass >= 0.8) return 5300 + 700 * (mass - 0.8) / 0.24;
        if (mass >= 0.45) return 3700 + 1600 * (mass - 0.45) / 0.35;
        return 2300 + 1400 * mass;
    }
    private static int PlanetCount(double mass, Rng64 rng)
    {
        double baseP = mass < 0.45 ? 0.6 : mass < 1.4 ? 1.6 : 1.1;
        double u = rng.NextDouble();
        return (int)Math.Min(12, Math.Floor(-Math.Log(Math.Max(1e-9, 1.0 - u * 0.9)) * baseP));
    }

    public StarBlock GenerateBlock(BlockKey key)
    {
        int count = BlockStarCount(key);
        StarRecord[] stars = new StarRecord[count];
        for (int i = 0; i < count; i++) stars[i] = GenerateStar(new StarIdentity(key, i));
        return new StarBlock { Key = key, Stars = stars, ExpectedCount = count };
    }

    public bool TryResolveStar(ulong id, out StarRecord star)
    {
        star = null!;
        if (!StarIdentity.TryUnpack(id, out StarIdentity ident)) return false;
        if (ident.LocalIndex >= BlockStarCount(ident.Block)) return false;
        star = GenerateStar(ident);
        return true;
    }

    public StarPosition PositionAt(StarRecord star, double years)
    {
        double omega = star.OmegaRadPerYear;
        double kappa = Math.Sqrt(2.0) * omega;
        double nu = 2.4 * omega;
        double r = star.GuidingRadiusLy + star.RadialAmplitudeLy * Math.Cos(kappa * years + star.RadialPhaseRad);
        double phi = star.BaseAngleRad + omega * years + (star.RadialAmplitudeLy / Math.Max(star.GuidingRadiusLy, 1.0)) * (Math.Sin(kappa * years + star.RadialPhaseRad) - Math.Sin(star.RadialPhaseRad));
        double z = star.ZLy + star.ZAmplitudeLy * (Math.Sin(nu * years + star.ZPhaseRad) - Math.Sin(star.ZPhaseRad));
        return new StarPosition(r * Math.Cos(phi), r * Math.Sin(phi), z);
    }

    public StarPosition PositionAt(ulong id, double years)
    {
        if (!TryResolveStar(id, out StarRecord star)) throw new ArgumentOutOfRangeException(nameof(id));
        return PositionAt(star, years);
    }
}

public sealed class BlockPager
{
    private readonly GalaxyGenerator _gen;
    private readonly Dictionary<BlockKey, LinkedListNode<BlockKey>> _cache = new();
    private readonly LinkedList<BlockKey> _lru = new();
    public BlockPager(GalaxyGenerator gen, int capacity) { _gen = gen; Capacity = capacity; }
    public int Capacity { get; }
    public int Count => _cache.Count;
    public long GeneratedStars { get; private set; }
    public StarBlock GetBlock(BlockKey key)
    {
        if (_cache.TryGetValue(key, out LinkedListNode<BlockKey>? node))
        {
            _lru.Remove(node); _lru.AddFirst(node);
            // 用同一块重新取引用需要再查一次字典；这里直接返回缓存值
            return _cacheRef[key];
        }
        StarBlock block = _gen.GenerateBlock(key);
        GeneratedStars += block.Stars.Length;
        _cache[key] = _lru.AddFirst(key);
        _cacheRef[key] = block;
        if (_cache.Count > Capacity)
        {
            LinkedListNode<BlockKey> last = _lru.Last!; _lru.RemoveLast();
            _cache.Remove(last.Value); _cacheRef.Remove(last.Value);
        }
        return block;
    }
    private readonly Dictionary<BlockKey, StarBlock> _cacheRef = new();
}

public static class Program
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Main(string[] args)
    {
        foreach (long target in new[] { 100_000_000L, 1_000_000_000L }) RunBench(target);
        return 0;
    }

    private static void RunBench(long target)
    {
        Console.WriteLine($"=== TargetStars={target:N0} ===");
        Stopwatch sw = Stopwatch.StartNew();
        GalaxyConfig cfg = new GalaxyConfig("offline-test", target);
        GalaxyGenerator gen = new GalaxyGenerator(cfg);
        sw.Stop();
        Console.WriteLine($"init: {sw.Elapsed.TotalMilliseconds:F2} ms; normalization={gen.DensityNormalization:E3}");
        Console.WriteLine($"central block lambda={gen.BlockExpectedStars(new BlockKey(0,0,0)):F1}; blockSide={cfg.BlockSideLy} ly");

        // 1) determinism + analytic orbit checks
        BlockKey bk = new BlockKey(0, 0, 0);
        StarIdentity sid = new StarIdentity(bk, 0);
        ulong starId = sid.Pack();
        StarRecord s1 = gen.GenerateStar(sid); StarRecord s2 = gen.GenerateStar(sid);
        StarPosition p0 = gen.PositionAt(s1, 0.0); StarPosition p0b = gen.PositionAt(s2, 0.0);
        StarPosition p1 = gen.PositionAt(s1, 1000.0); StarPosition p2 = gen.PositionAt(s1, 1_000_000.0);
        bool det = s1.MassSolar == s2.MassSolar && s1.Spectral == s2.Spectral && p0.X == p0b.X && p0.Y == p0b.Y && p0.Z == p0b.Z;
        bool finite = double.IsFinite(p0.X) && double.IsFinite(p1.X) && double.IsFinite(p2.X);
        double moved = Math.Sqrt(Math.Pow(p1.X - p0.X, 2) + Math.Pow(p1.Y - p0.Y, 2) + Math.Pow(p1.Z - p0.Z, 2));
        double movedLong = Math.Sqrt(Math.Pow(p2.X - p0.X, 2) + Math.Pow(p2.Y - p0.Y, 2) + Math.Pow(p2.Z - p0.Z, 2));
        Console.WriteLine($"determinism={det} finite={finite} mass={s1.MassSolar:F3} class={s1.Spectral} planets={s1.Planets} moved@1ky={moved:F2}ly moved@1My={movedLong:F1}ly");
        // ID pack/unpack roundtrip
        bool packOk = StarIdentity.TryUnpack(starId, out StarIdentity un) && un.Block == bk && un.LocalIndex == 0;
        Console.WriteLine($"pack/unpack={packOk} id={starId}");

        // 2) direct single-star resolution (random IDs across galaxy ID space; no full galaxy objects)
        const int directN = 100_000;
        sw.Restart();
        int okCount = 0;
        double checksum = 0.0;
        for (int i = 0; i < directN; i++)
        {
            // 以原点附近已占用块的 ID 空间随机采样，避免大部分落到空块；同时随机散布到不同块
            Rng64 qr = new Rng64((ulong)i * 0x9E3779B97F4A7C15UL + 12345);
            int bx = (int)(qr.NextDouble() * 101) - 50;
            int by = (int)(qr.NextDouble() * 101) - 50;
            int bz = (int)(qr.NextDouble() * 9) - 4;
            BlockKey key = new BlockKey(bx, by, bz);
            int n = gen.BlockStarCount(key);
            if (n <= 0) continue;
            int local = qr.NextInt(n);
            ulong id = new StarIdentity(key, local).Pack();
            if (gen.TryResolveStar(id, out StarRecord st)) { okCount++; checksum += st.MassSolar; }
        }
        sw.Stop();
        Console.WriteLine($"direct resolve: {okCount}/{directN} ok in {sw.Elapsed.TotalMilliseconds:F1} ms ({okCount / Math.Max(sw.Elapsed.TotalSeconds, 1e-9):F0}/s), checksum={checksum:F1}");

        // 3) block streaming: generate 40 nearby blocks, measure throughput and cache memory
        const int blocksN = 40;
        BlockPager pager = new BlockPager(gen, 32);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long memBefore = GC.GetTotalMemory(true);
        sw.Restart();
        long stars = 0;
        for (int bx = -5; bx <= 5 && bx < -5 + blocksN; bx++)
        {
            BlockKey k = new BlockKey(bx, 0, 0);
            StarBlock b = pager.GetBlock(k); stars += b.Stars.Length;
        }
        while (pager.Count < Math.Min(blocksN, 32))
        {
            for (int by = -1; by <= 1 && pager.Count < Math.Min(blocksN, 32); by++)
            {
                for (int bx = -4; bx <= 4 && pager.Count < Math.Min(blocksN, 32); bx++) pager.GetBlock(new BlockKey(bx, by, 1));
            }
            break;
        }
        sw.Stop();
        long memAfter = GC.GetTotalMemory(true);
        Console.WriteLine($"block streaming: residentBlocks={pager.Count}/{pager.Capacity} generatedStars={stars} in {sw.Elapsed.TotalMilliseconds:F1} ms ({stars / Math.Max(sw.Elapsed.TotalSeconds, 1e-9):F0} stars/s), cacheMem={(memAfter - memBefore) / (1024.0 * 1024.0):F2} MB");

        // 4) cache eviction stress: request 200 random blocks with capacity 32; ensure no unbounded retained stars
        sw.Restart(); ulong generatedBefore = (ulong)pager.GeneratedStars;
        Rng64 qr2 = new Rng64(777);
        for (int i = 0; i < 200; i++)
        {
            int bx = (int)(qr2.NextDouble() * 81) - 40, by = (int)(qr2.NextDouble() * 81) - 40, bz = (int)(qr2.NextDouble() * 9) - 4;
            pager.GetBlock(new BlockKey(bx, by, bz));
        }
        sw.Stop();
        Console.WriteLine($"eviction stress: 200 random blocks in {sw.Elapsed.TotalMilliseconds:F1} ms; cacheCount={pager.Count}; generatedDelta={pager.GeneratedStars - (long)generatedBefore}");
        Console.WriteLine();
    }
}
