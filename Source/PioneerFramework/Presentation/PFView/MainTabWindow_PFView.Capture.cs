using System;
using System.IO;
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    public partial class MainTabWindow_PFView
    {
        /// <summary>
        /// 调试用：把当前 PFView 画面落成 PNG（2026-10-14）。
        ///
        /// 用途：像"西瓜纹/亮度"这类**只能看**的问题，落成文件就变成可读判据（离屏看图，不靠描述）；
        /// PNG 编解码链在 1.7 上已被烘焙流水线验证过（`ReadPixels` + `EncodeToPNG` 都通）。
        /// 落点：`GenFilePaths.SaveDataFolderPath/PFView_shots/pfview_&lt;时间戳&gt;.png`。
        /// </summary>
        internal static string? CaptureToPng()
        {
            var win = Find.WindowStack?.WindowOfType<MainTabWindow_PFView>();
            if (win == null) return null;
            var rt = win.renderTexture;
            if (rt == null || rt.width <= 0 || rt.height <= 0) return null;

            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0f, 0f, rt.width, rt.height), 0, 0);
            tex.Apply(false);
            RenderTexture.active = prev;

            byte[] png = ImageConversion.EncodeToPNG(tex);
            UnityEngine.Object.Destroy(tex);
            if (png == null || png.Length == 0) return null;

            string dir = Path.Combine(GenFilePaths.SaveDataFolderPath, "PFView_shots");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "pfview_" + $"{DateTime.Now:yyyyMMdd_HHmmss}" + ".png");
            File.WriteAllBytes(path, png);
            return path;
        }

        // ════════════════════════════════════════════════════
        //  批 0：据点 Group 的 capture-replay 实验（2026-11-25）
        // ════════════════════════════════════════════════════

        /// <summary>批 0 实验开关（调试窗勾选）；默认关，不进渲染队列。</summary>
        internal bool DebugMapCapture;

        private PFViewMapCapture.Capture? mapCaptureCache;
        private int mapCaptureCacheFrame = int.MinValue;
        private int mapCaptureLastLogFrame = int.MinValue;

        /// <summary>
        /// 批 0：把源图的静态 submesh 重放到 PFView 的 renderCamera。
        /// **必须在 `renderCamera.Render()` 之前调用**（否则本帧不生效）。
        /// 源图 = `Find.CurrentMap`；批 0 只验证"能进来、能倾斜、深度/shader 不爆"，不接据点 Group。
        /// </summary>
        private void RenderMapCaptureIfEnabled()
        {
            if (!DebugMapCapture || renderCamera == null)
            {
                mapCaptureCache = null;
                mapCaptureCacheFrame = int.MinValue;
                return;
            }

            Map? map = Find.CurrentMap;
            if (map == null) return;

            // 30 帧重建一次：section mesh 会随建造/破坏变脏；批 0 不追求每帧精确。
            if (mapCaptureCache == null || mapCaptureCache.Map != map
                || RealTime.frameCount - mapCaptureCacheFrame >= 30)
            {
                mapCaptureCache = PFViewMapCapture.Build(map);
                mapCaptureCacheFrame = RealTime.frameCount;

                if (RealTime.frameCount - mapCaptureLastLogFrame >= 300)
                {
                    mapCaptureLastLogFrame = RealTime.frameCount;
                    Log.Message($"[PFView·批0] capture map {map.uniqueID} {map.Size.x}x{map.Size.z}: " +
                                $"sections={mapCaptureCache.Sections} drawCalls={mapCaptureCache.DrawCalls} " +
                                $"verts={mapCaptureCache.VertexCount} build={mapCaptureCache.BuildMs}ms" +
                                (mapCaptureCache.Error == null ? "" : $" ERROR={mapCaptureCache.Error}"));
                }
            }

            PFViewMapCapture.Draw(renderCamera, mapCaptureCache);
        }

        /// <summary>调试窗读数（无捕获时给 "-"）。</summary>
        internal string MapCaptureStats()
        {
            if (!DebugMapCapture) return "off";
            var c = mapCaptureCache;
            if (c == null) return "waiting";
            if (c.Error != null) return "ERROR " + c.Error;
            return $"map {c.Map?.uniqueID} {c.Map?.Size.x}x{c.Map?.Size.z} · sections {c.Sections} · draws {c.DrawCalls} · verts {c.VertexCount} · build {c.BuildMs}ms";
        }
    }
}
