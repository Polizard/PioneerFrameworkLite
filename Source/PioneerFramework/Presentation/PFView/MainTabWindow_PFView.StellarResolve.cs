using System;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    public partial class MainTabWindow_PFView
    {
        // 每个窗口最多占用一个额外的颜色/深度目标，其他恒星仍可独立走全分辨率路径。
        private RenderTexture? stellarResolveTarget;
        private Material? stellarResolveSurface;
        private Material? stellarResolveHalo;
        private bool stellarResolveQueued;
        private bool stellarResolveValid;
        private bool stellarResolveReused;
        private bool stellarResolveFailed;
        private int stellarResolveIdleFrames;
        private float stellarResolveScale = 1f;
        private PFViewStellarResolution stellarResolveMode;
        private StellarVolumeKey stellarVolumeKey;

        // 相位唯一确定漂移、拱高及热场帧。比较使用实际绘制参数，移动时不复用上一帧。
        private readonly record struct StellarVolumeKey(int Body, Mesh Mesh, Matrix4x4 Model, Vector3 Eye,
            Vector3 Position, Quaternion Rotation, float FieldOfView, float Aspect, float Near, float Far,
            float Phase, Texture Heat, Texture Noise);

        private bool TryQueueStellarResolve(int bodyId, Material surface, Mesh mesh, in Matrix4x4 matrix,
            in PFViewStellarFrame frame, Vector3 eye)
        {
            if (stellarResolveQueued || stellarResolveFailed || stellarOffscreenActive || PFViewStellarProbe.S3BEnabled ||
                !PFViewStellarProbe.SurfacePass || !PFViewStellarProbe.HaloPass || !DebugUseStellarHeatCache ||
                stellarCamera == null || renderCamera == null || renderTexture == null ||
                stellarNoise?.UsesCachedShader(surface) != true || stellarHeatCache?.Texture == null)
                return false;

            var mode = PioneerFrameworkLiteMod.Settings?.stellarResolution ?? PFViewStellarResolution.Auto;
            float focal = .5f * renderTexture.height / Mathf.Tan(.5f * renderCamera.fieldOfView * Mathf.Deg2Rad);
            float previous = mode == stellarResolveMode && bodyId == stellarVolumeKey.Body ? stellarResolveScale : 1f;
            stellarResolveScale = PFViewStellarResolutionCore.Scale(mode, focal / Mathf.Max(.0001f, eye.magnitude), previous);
            stellarResolveMode = mode;
            if (stellarResolveScale >= 1f) return false;

            int width = Mathf.Max(1, Mathf.RoundToInt(renderTexture.width * stellarResolveScale));
            int height = Mathf.Max(1, Mathf.RoundToInt(renderTexture.height * stellarResolveScale));
            if (!EnsureStellarResolve(width, height)) return false;

            Texture2D heat = stellarHeatCache.Texture;
            Transform camera = renderCamera.transform;
            var key = new StellarVolumeKey(bodyId, mesh, matrix, eye, camera.position, camera.rotation,
                renderCamera.fieldOfView, renderCamera.aspect, renderCamera.nearClipPlane, renderCamera.farClipPlane,
                frame.Phase, heat, surface.GetTexture("_StellarNoise"));
            stellarResolveReused = stellarResolveValid && key.Equals(stellarVolumeKey);
            if (!stellarResolveReused)
            {
                stellarResolveValid = false;
                stellarVolumeKey = key;
                // 负值仅用于独占离屏目标。ApplyStellarVisual 在下一帧先恢复普通 pass 参数。
                surface.SetVector("_StellarParams", new Vector4(PFViewStellarVisualCore.SurfaceSteps, -1f, .19f,
                    PFViewStellarVisualCore.Extent));
                Graphics.DrawMesh(mesh, matrix, surface, StarLayer, null, 0);
            }

            var viewport = new Vector4(1f / renderTexture.width, 1f / renderTexture.height, 0f, 0f);
            var eyeValue = new Vector4(eye.x, eye.y, eye.z, 1f);
            float position = PFViewStellarHeatCacheCore.FramePosition(frame.Phase);
            ApplyStellarFrame(stellarResolveSurface!, in frame, heat, position, eyeValue, PFViewStellarVisualCore.SurfaceSteps, 0f);
            ApplyStellarFrame(stellarResolveHalo!, in frame, heat, position, eyeValue, PFViewStellarVisualCore.SurfaceSteps, 1f);
            stellarResolveSurface!.SetVector("_StellarDrift", viewport);
            stellarResolveHalo!.SetVector("_StellarDrift", viewport);
            Graphics.DrawMesh(mesh, matrix, stellarResolveSurface, SceneLayer, null, 0);
            stellarCompositeHaloDraws.Add((bodyId, mesh, matrix, stellarResolveHalo));
            stellarResolveQueued = true;
            stellarResolveIdleFrames = 0;
            return true;
        }

        private bool EnsureStellarResolve(int width, int height)
        {
            try
            {
                if (stellarResolveSurface == null || stellarResolveHalo == null)
                {
                    Shader surface = Shader.Find("PF_StellarSurfaceResolve");
                    Shader halo = Shader.Find("PF_StellarHaloResolve");
                    if (surface == null || halo == null) throw new InvalidOperationException("Missing stellar resolve shader.");
                    stellarResolveSurface = new Material(surface) { renderQueue = PFViewLayers.PlanetAndShips };
                    stellarResolveHalo = new Material(halo) { renderQueue = PFViewLayers.StellarHalo };
                }
                if (stellarResolveTarget != null && stellarResolveTarget.IsCreated() &&
                    stellarResolveTarget.width == width && stellarResolveTarget.height == height)
                    return true;

                ReleaseStellarResolveTarget();
                stellarResolveTarget = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                {
                    name = "PFViewStellarVolume",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp
                };
                if (!stellarResolveTarget.Create()) throw new InvalidOperationException("Stellar target allocation failed.");
                stellarResolveSurface.SetTexture("_StellarStarTex", stellarResolveTarget);
                stellarResolveHalo.SetTexture("_StellarStarTex", stellarResolveTarget);
                return true;
            }
            catch (Exception ex)
            {
                DestroyStellarResolve();
                stellarResolveFailed = true;
                Log.Warning("[PFView·恒星] 无法创建离屏重建资源，本次窗口保留全分辨率渲染。 " + ex.Message);
                return false;
            }
        }

        private void ReleaseStellarResolveTarget()
        {
            stellarResolveValid = false;
            stellarVolumeKey = default;
            if (stellarResolveTarget == null) return;
            if (stellarCamera != null && stellarCamera.targetTexture == stellarResolveTarget)
                stellarCamera.targetTexture = null;
            stellarResolveTarget.Release();
            UnityEngine.Object.Destroy(stellarResolveTarget);
            stellarResolveTarget = null;
        }

        private void DestroyStellarResolve()
        {
            ReleaseStellarResolveTarget();
            if (stellarResolveSurface != null) UnityEngine.Object.Destroy(stellarResolveSurface);
            if (stellarResolveHalo != null) UnityEngine.Object.Destroy(stellarResolveHalo);
            stellarResolveSurface = stellarResolveHalo = null;
            stellarResolveScale = 1f;
            stellarResolveIdleFrames = 0;
            stellarResolveQueued = stellarResolveFailed = false;
        }
    }
}
