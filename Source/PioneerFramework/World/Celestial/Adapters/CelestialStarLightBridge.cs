// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：99d7303
using System;
using System.Collections.Generic;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.Celestial
{
    /// <summary>
    /// 表现层只读桥：给「当前这颗行星」向上找到它的主光源（`light.source` 能力）并交出 authored 光描述。
    /// 与 <see cref="CelestialEnvironmentBridge"/> 同规格：任何失败都 fail-open 返回 false，不向每帧热路径抛异常；
    /// 只读取已提交的能力配置，不改状态、不碰物理步（渲染表现层的合法入口）。
    /// </summary>
    public static class CelestialStarLightBridge
    {
        /// <summary>layer 自身或其祖先里恰好有一个 light.source 时返回 true，并给出它的 authored 强度/颜色。</summary>
        public static bool TryGet(PlanetLayer layer, out CelestialLightDescription light, out CelestialInstanceId starId)
        {
            light = null!;
            starId = default;
            if (layer is not CelestialSurfaceLayer surface) return false;
            try
            {
                if (CelestialBodyManager.GetCached()?.TryGetCelestialRuntime(out var runtime) != true) return false;
                var body = runtime.Query(surface.Header.OwnerId);
                if (!body.Success || body.Value.Lifecycle != CelestialLifecycle.Ready) return false;
                CelestialInstanceId? cursor = body.Value.Id;
                var seen = new HashSet<CelestialInstanceId>();
                while (cursor is { } id && seen.Add(id))
                {
                    var capabilities = runtime.GetCapabilities<ICelestialLightSourceCapability>(id);
                    if (capabilities.Count == 1)
                    {
                        light = capabilities[0].GetDescription();
                        starId = id;
                        return true;
                    }
                    var next = runtime.Query(id);
                    if (!next.Success) return false;
                    cursor = next.Value.ParentId;
                }
                return false;
            }
            catch (Exception exception)
            {
                Report(exception);
                return false;
            }
        }

        private static void Report(Exception exception) =>
            Log.ErrorOnce("[PFL Celestial] StarLightUnavailable (render falls back to builtin star light): " +
                exception.GetType().Name + ": " + exception.Message,
                ("StarLight:" + exception.GetType().Name + ":" + exception.Message).GetHashCode());
    }
}
