using System.Security.Cryptography;
using System.Text;

namespace GalaxyOffline;

public sealed record PreviewStats(int Width, int Height, long BlocksScanned, long BlocksWithStars, long StarsSampled, string Path, string Sha256Hex);

// 星图预览导出（PPM P6，二进制 RGB）：只读过程，不缓存整盘星。
// 视图：俯视 xy 平面，x∈[-halfExtent, +halfExtent] 从左到右，y 从下到上；z 只取 [-zExtent, +zExtent] 内块。
// 确定性来源：按 (bx,by,bz) 字典序扫描固定块范围；每块只取 local index 0..M-1（M=starsPerBlock）；
// 每颗样本按所在块的星数 BlockStarCount 加权（体现密度；块级期望星数即盘/旋臂密度），颜色按光谱型；
// 累加后做一次固定的 3x3 高斯核平滑（降点云采样噪声），最后统一色调映射。
// 累加与映射都是逐像素固定运算，同 seed + 同配置 + 同参数 → 字节级相同文件（含 SHA-256 一致）。
public static class PreviewExporter
{
    public static PreviewStats ExportPpm(GalaxyGenerator gen, string outputPath, int width, int height, int starsPerBlock, double halfExtentLy, double zExtentLy)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "width/height must be > 0");
        if (starsPerBlock <= 0) throw new ArgumentOutOfRangeException(nameof(starsPerBlock), "starsPerBlock must be > 0");
        if (!(halfExtentLy > 0.0) || !double.IsFinite(halfExtentLy)) throw new ArgumentOutOfRangeException(nameof(halfExtentLy));
        if (!(zExtentLy >= 0.0) || !double.IsFinite(zExtentLy)) throw new ArgumentOutOfRangeException(nameof(zExtentLy));
        double side = gen.Config.BlockSideLy;
        // 块 k 的立方体覆盖 [(k-0.5)s, (k+0.5)s]；取与 [-extent, extent] 相交（完整包含/被包含在边界内）的块。
        int x0 = (int)Math.Ceiling((-halfExtentLy + side * 0.5) / side);
        int x1 = (int)Math.Floor((halfExtentLy - side * 0.5) / side);
        int z0 = (int)Math.Ceiling((-zExtentLy + side * 0.5) / side);
        int z1 = (int)Math.Floor((zExtentLy - side * 0.5) / side);
        if (x0 > x1 || z0 > z1) throw new ArgumentException("preview window does not cover any full block");
        double[] accR = new double[width * height];
        double[] accG = new double[width * height];
        double[] accB = new double[width * height];
        long blocksScanned = 0, blocksWithStars = 0, starsSampled = 0;
        for (int bx = x0; bx <= x1; bx++)
        {
            for (int by = x0; by <= x1; by++)
            {
                for (int bz = z0; bz <= z1; bz++)
                {
                    blocksScanned++;
                    BlockKey key = new(bx, by, bz);
                    int n = gen.BlockStarCount(key);
                    if (n <= 0) continue;
                    blocksWithStars++;
                    int m = Math.Min(n, starsPerBlock);
                    double weight = n;
                    for (int i = 0; i < m; i++)
                    {
                        StarRecord star = gen.GenerateStar(new StarIdentity(key, i));
                        StarPosition pos = gen.PositionAt(star, 0.0);
                        int ix = (int)Math.Floor((pos.X + halfExtentLy) / (2.0 * halfExtentLy) * width);
                        int iy = (int)Math.Floor((halfExtentLy - pos.Y) / (2.0 * halfExtentLy) * height);
                        if (ix < 0 || ix >= width || iy < 0 || iy >= height) continue;
                        (double r, double g, double b) = SpectralColor(star.Spectral);
                        int p = iy * width + ix;
                        accR[p] += r * weight; accG[p] += g * weight; accB[p] += b * weight;
                        starsSampled++;
                    }
                }
            }
        }
        // 固定 3x3 平滑核 [1 2 1; 2 4 2; 1 2 1] / 16（边界外按 0），确定性降噪。
        accR = Blur3x3(accR, width, height);
        accG = Blur3x3(accG, width, height);
        accB = Blur3x3(accB, width, height);
        double maxAcc = 0.0;
        for (int p = 0; p < accR.Length; p++)
        {
            if (accR[p] > maxAcc) maxAcc = accR[p];
            if (accG[p] > maxAcc) maxAcc = accG[p];
            if (accB[p] > maxAcc) maxAcc = accB[p];
        }
        if (maxAcc <= 0.0) throw new InvalidOperationException("preview window contains no stars: " + outputPath);
        // 色调映射：1 - exp(-acc / (0.18*maxAcc))，最亮像素约 0.996，再四舍五入到 0..255。
        double invScale = 1.0 / (0.18 * maxAcc);
        byte[] header = Encoding.ASCII.GetBytes("P6\n" + width.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + height.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n255\n");
        byte[] file = new byte[header.Length + width * height * 3];
        Buffer.BlockCopy(header, 0, file, 0, header.Length);
        int o = header.Length;
        for (int p = 0; p < accR.Length; p++)
        {
            file[o++] = Tone(accR[p], invScale);
            file[o++] = Tone(accG[p], invScale);
            file[o++] = Tone(accB[p], invScale);
        }
        string? dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(outputPath, file);
        byte[] hash = SHA256.HashData(file);
        return new PreviewStats(width, height, blocksScanned, blocksWithStars, starsSampled, outputPath, Convert.ToHexString(hash));
    }

    private static byte Tone(double acc, double invScale)
    {
        if (acc <= 0.0) return 0;
        double v = 255.0 * (1.0 - Math.Exp(-acc * invScale));
        return (byte)Math.Clamp((int)Math.Round(v), 0, 255);
    }

    private static double[] Blur3x3(double[] src, int width, int height)
    {
        double[] dst = new double[src.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double sum = 0.0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int yy = y + dy;
                    if (yy < 0 || yy >= height) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx;
                        if (xx < 0 || xx >= width) continue;
                        int k = (dx == 0 ? 2 : 1) * (dy == 0 ? 2 : 1);
                        sum += k * src[yy * width + xx];
                    }
                }
                dst[y * width + x] = sum / 16.0;
            }
        }
        return dst;
    }

    private static (double R, double G, double B) SpectralColor(string spectral) => spectral switch
    {
        "O" => (0.80, 0.88, 1.00),
        "B" => (0.86, 0.92, 1.00),
        "A" => (0.97, 0.97, 1.00),
        "F" => (1.00, 0.98, 0.94),
        "G" => (1.00, 0.95, 0.84),
        "K" => (1.00, 0.88, 0.72),
        "M" => (1.00, 0.78, 0.62),
        _ => throw new ArgumentException("unknown spectral class: " + spectral),
    };
}
