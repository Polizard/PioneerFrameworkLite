using System;
using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// W5（2026-12-22）：人工表面原生桥的安装入口。
    /// 原来唯一安装点是旧 RingWorld 的 RingWorldStartup；旧星环归档后迁到这里，
    /// 保证 SurfaceNativeBridge / SurfaceMotionBridge 等仍在启动时装上。
    /// 环专用的 3 个 shape hooks（GetHeadingFromTo / LongLatOf / LineIntersects）随旧层退役，不再安装。
    /// </summary>
    [StaticConstructorOnStartup]
    internal static class SurfaceNativeBootstrap
    {
        static SurfaceNativeBootstrap()
        {
            SurfaceNativeBridge.Install(_ => { });
        }
    }
}
