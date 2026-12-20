using System;
using System.Threading;
using System.Threading.Tasks;

namespace PioneerFramework
{
    /// <summary>标准体积恒星的噪声缓存大小。仅影响预计算范围，保留完整采样预算。</summary>
    public enum PFViewStellarNoiseMode
    {
        Auto = 0,
        Large = 1,
        Small = 2,
        Disabled = 3
    }

    public enum PFViewStellarNoiseArithmetic
    {
        Unknown,
        Nvidia,
        Intel
    }

    /// <summary>
    /// PF_StellarVolumeCached 的只读噪声表。星体、相机、相位均不参与构造。
    /// 每个单元用两个 RGBA32F 值表达八角点，按 z、y、x、角点排列。
    /// </summary>
    public static class PFViewStellarNoiseCore
    {
        public const int LargeSize = 144;
        public const int SmallSize = 72;
        public const int LowMemoryMiB = 4096;

        public static PFViewStellarNoiseArithmetic ArithmeticFor(int vendorId) => vendorId switch
        {
            0x10de => PFViewStellarNoiseArithmetic.Nvidia,
            0x8086 => PFViewStellarNoiseArithmetic.Intel,
            _ => PFViewStellarNoiseArithmetic.Unknown
        };

        public static PFViewStellarNoiseMode Sanitize(int mode) =>
            mode is >= 0 and <= (int)PFViewStellarNoiseMode.Disabled
                ? (PFViewStellarNoiseMode)mode : PFViewStellarNoiseMode.Auto;

        public static int ResolveSize(PFViewStellarNoiseMode mode, int memoryMiB) => mode switch
        {
            PFViewStellarNoiseMode.Disabled => 0,
            PFViewStellarNoiseMode.Small => SmallSize,
            PFViewStellarNoiseMode.Large => LargeSize,
            _ => memoryMiB is > 0 and <= LowMemoryMiB ? SmallSize : LargeSize
        };

        public static int FallbackSize(int size) => size == LargeSize ? SmallSize : 0;

        // 更改采样预算或极端远景时，使用原 S3A，避免扩大缓存坐标与不透明度推导的适用域。
        public static bool SupportsRay(int budget, float eyeLengthSquared) =>
            budget == 64 && eyeLengthSquared is >= 0f and <= 4096f;

        public static float[] Bake(int size, PFViewStellarNoiseArithmetic arithmetic, CancellationToken token = default)
        {
            if (size != LargeSize && size != SmallSize) throw new ArgumentOutOfRangeException(nameof(size));
            if (arithmetic is not (PFViewStellarNoiseArithmetic.Nvidia or PFViewStellarNoiseArithmetic.Intel))
                throw new ArgumentOutOfRangeException(nameof(arithmetic));
            token.ThrowIfCancellationRequested();
            bool intel = arithmetic == PFViewStellarNoiseArithmetic.Intel;
            int width = size * 2;
            float[] x = Axis(width, .1031f, intel);
            float[] y = Axis(width, .1030f, intel);
            float[] z = Axis(width, .0973f, intel);
            // 每个 XY 组合在全部深度切片共用，省掉沿 Z 重复计算的点积前两项。
            var xy = new float[width * width];
            for (int j = 0; j < width; j++)
            for (int i = 0; i < width; i++)
                xy[j * width + i] = intel
                    ? MathF.FusedMultiplyAdd(y[j], x[i] + 33.33f, x[i] * (y[j] + 33.33f))
                    : MathF.FusedMultiplyAdd(x[i], y[j] + 33.33f, y[j] * (x[i] + 33.33f));

            var values = GC.AllocateUninitializedArray<float>(size * size * size * 8);
            var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 3 };
            Parallel.For(0, size, options, k =>
            {
                int dst = k * size * size * 8;
                for (int j = 0; j < size; j++)
                {
                    token.ThrowIfCancellationRequested();
                    for (int i = 0; i < width; i += 2)
                    for (int corner = 0; corner < 4; corner++)
                    {
                        int row = j * 2 + (corner & 1);
                        int index = row * width + i;
                        float pz = z[k * 2 + (corner >> 1)];
                        float py = y[row];
                        float dl = MathF.FusedMultiplyAdd(pz, pz + 33.33f, xy[index]);
                        float dr = MathF.FusedMultiplyAdd(pz, pz + 33.33f, xy[index + 1]);
                        float left = ((x[i] + dl) + (py + dl)) * (pz + dl);
                        float a = (x[i + 1] + dr) + (py + dr);
                        float b = pz + dr;
                        float origin = left - MathF.Floor(left);
                        values[dst++] = origin;
                        // 对齐 S3A 在 Vulkan 上展开 mix(fract(left), fract(right), f.x) 的舍入顺序。
                        // 括号影响球缘的 .995 分区和深度，不能合并成两次独立的 fract。
                        float offset = MathF.Floor(a * b) + origin;
                        values[dst++] = intel ? MathF.FusedMultiplyAdd(a, b, -offset) : a * b - offset;
                    }
                }
            });
            return values;
        }

        private static float[] Axis(int width, float scale, bool intel)
        {
            var values = new float[width];
            for (int i = 0; i < width; i++)
            {
                int cell = i / 2 - width / 4;
                float value = intel ? (cell + (i & 1)) * scale : cell * scale + (i & 1) * scale;
                // 在实测 Intel 驱动上 fract 向下截断，负坐标处的 1 ULP 差异会被哈希放大。
                double fraction = (double)value - MathF.Floor(value);
                float rounded = (float)fraction;
                values[i] = intel && rounded > fraction ? MathF.BitDecrement(rounded) : rounded;
            }
            return values;
        }
    }
}
