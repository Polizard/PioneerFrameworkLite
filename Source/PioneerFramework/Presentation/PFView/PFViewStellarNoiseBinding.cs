using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 一个渲染视图持有一份绑定；相同档位的所有视图和恒星共用一份三维表。
    /// 只在绘制线程调用。两个通道同时切换，等待上传期间仍可用原版 S3A。
    /// </summary>
    public sealed class PFViewStellarNoiseBinding : IDisposable
    {
        private readonly Shader originalSurface;
        private readonly Shader originalHalo;
        private readonly Shader? cachedSurface;
        private readonly Shader? cachedHalo;
        private readonly int memoryMiB;
        private readonly PFViewStellarNoiseArithmetic arithmetic;
        private Volume? volume;
        private bool disabled;

        public PFViewStellarNoiseBinding(Shader surface, Shader halo)
        {
            originalSurface = surface;
            originalHalo = halo;
            memoryMiB = SystemInfo.graphicsMemorySize;
            arithmetic = PFViewStellarNoiseCore.ArithmeticFor(SystemInfo.graphicsDeviceVendorID);
            if (arithmetic == PFViewStellarNoiseArithmetic.Unknown)
            {
                disabled = true;
                Log.Message("[PFView·恒星] 当前 GPU 的噪声舍入顺序未经验证，保留 S3A。");
                return;
            }
            cachedSurface = Shader.Find("PF_StellarSurfaceCached");
            cachedHalo = Shader.Find("PF_StellarHaloCached");
            if (cachedSurface == null || cachedHalo == null)
            {
                disabled = true;
                Log.Warning("[PFView·恒星] 缓存着色器未加载，保留 S3A。");
            }
        }

        public bool UsesCachedShader(Material surface) => cachedSurface != null && surface.shader == cachedSurface;
        public int ResidentSize => volume?.Texture != null ? volume.Size : 0;

        public void Apply(Material surface, Material? halo, int budget, float eyeLengthSquared)
        {
            int size = disabled ? 0 : PFViewStellarNoiseCore.ResolveSize(
                PioneerFrameworkLiteMod.Settings?.stellarNoiseMode ?? PFViewStellarNoiseMode.Auto, memoryMiB);
            if (volume != null && volume.RequestedSize != size)
                ReleaseVolume();

            if (size > 0 && PFViewStellarNoiseCore.SupportsRay(budget, eyeLengthSquared))
            {
                volume ??= Volume.Acquire(size, arithmetic);
                Texture3D? texture = volume.GetTexture();
                if (texture != null)
                {
                    try
                    {
                        Bind(surface, cachedSurface!, texture);
                        if (halo != null) Bind(halo, cachedHalo!, texture);
                        return;
                    }
                    catch (Exception ex)
                    {
                        disabled = true;
                        ReleaseVolume();
                        Log.Warning("[PFView·恒星] 绑定三维噪声表失败，保留 S3A。 " + ex.Message);
                    }
                }
            }
            Restore(surface, originalSurface);
            if (halo != null) Restore(halo, originalHalo);
        }

        private static void Bind(Material material, Shader shader, Texture3D texture)
        {
            if (material.shader == shader && material.GetTexture("_StellarNoise") == texture) return;
            material.SetTexture("_StellarNoise", texture);
            material.shader = shader;
        }

        private static void Restore(Material material, Shader shader)
        {
            if (material.shader == shader) return;
            material.shader = shader;
            material.SetTexture("_StellarNoise", null);
        }

        private void ReleaseVolume()
        {
            volume?.Release();
            volume = null;
        }

        public void Dispose()
        {
            disabled = true;
            ReleaseVolume();
        }

        // 视图打开、关闭和材质修改都在主线程。只有 Bake 在后台执行，绝不调用宿主 API。
        private sealed class Volume
        {
            private static readonly System.Collections.Generic.Dictionary<(int, PFViewStellarNoiseArithmetic), Volume> shared = new();
            private readonly PFViewStellarNoiseArithmetic arithmetic;
            private readonly CancellationTokenSource cancellation = new();
            private Task<float[]>? pending;
            private int owners;

            public int RequestedSize { get; }
            public int Size { get; private set; }
            public Texture3D? Texture { get; private set; }

            private Volume(int size, PFViewStellarNoiseArithmetic arithmetic)
            {
                RequestedSize = Size = size;
                this.arithmetic = arithmetic;
                StartBake();
            }

            public static Volume Acquire(int size, PFViewStellarNoiseArithmetic arithmetic)
            {
                if (!shared.TryGetValue((size, arithmetic), out var table))
                    shared.Add((size, arithmetic), table = new Volume(size, arithmetic));
                table.owners++;
                return table;
            }

            private void StartBake()
            {
                int size = Size;
                CancellationToken token = cancellation.Token;
                pending = Task.Run(() => PFViewStellarNoiseCore.Bake(size, arithmetic, token), token);
            }

            public Texture3D? GetTexture()
            {
                if (pending?.IsCompleted != true) return Texture;
                var done = pending;
                pending = null;
                Texture3D? upload = null;
                try
                {
                    float[] values = done.GetAwaiter().GetResult();
                    upload = new Texture3D(2 * Size, Size, Size, TextureFormat.RGBAFloat, mipChain: false, linear: true)
                    {
                        name = "PF_StellarNoise_" + Size,
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp
                    };
                    upload.SetPixelData(values, 0);
                    upload.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                    if (upload.GpuTexture == null)
                        throw new InvalidOperationException("Stellar noise volume has no GPU allocation.");
                    Texture = upload;
                    Log.Message($"[PFView·恒星] {arithmetic} 共享噪声表已就绪，{2 * Size}×{Size}×{Size}。");
                }
                catch (Exception ex)
                {
                    upload?.Dispose();
                    Size = PFViewStellarNoiseCore.FallbackSize(Size);
                    Log.Warning("[PFView·恒星] 噪声表生成或上传失败，" +
                        (Size > 0 ? "改用小型缓存。" : "保留 S3A。") + " " + ex.Message);
                    if (Size > 0) StartBake();
                }
                return Texture;
            }

            public void Release()
            {
                if (--owners != 0) return;
                shared.Remove((RequestedSize, arithmetic));
                cancellation.Cancel();
                if (pending != null)
                {
                    _ = pending.ContinueWith(task =>
                    {
                        _ = task.Exception;
                        cancellation.Dispose();
                    }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    pending = null;
                }
                else cancellation.Dispose();
                Texture?.Dispose();
                Texture = null;
            }
        }
    }
}
