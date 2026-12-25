// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：1c68701
namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 人工表面层的**视觉模式**（2026-11-26 用户要求"两种都要有"）。
    ///
    /// 背景：选中人工表面层后，`SurfaceCameraBridge` 会接管 `WorldCameraDriver`——
    /// 远景被绑成"看着该层中心"，拉近到 `InnerAltitude` 以下直接贴面（像进入行星地表）。
    /// 这对"进入巨构"是对的，但"只是想看看"就很难受（相机被锁）。
    ///
    /// 所以拆两种模式：
    /// - **进入（Enter）**：`FreeCamera = false`，相机接管、可贴面；
    /// - **预览（Preview）**：`FreeCamera = true`，层照样选中（保证可见），但相机完全自由。
    ///
    /// 为什么放在呈现层而不是 surface 的模块位：`StructureSurfaceService.Reconcile()` 会按节点的
    /// capability 重算 `SetDisabledModules(...)`，写进模块位的开关会被下一帧冲掉。
    /// 这是一个纯观看态开关，不该进数据。
    /// </summary>
    public static class SurfaceViewMode
    {
        /// <summary>true = 不接管相机（自由视角预览）；false = 接管相机（进入该层）。</summary>
        public static bool FreeCamera { get; set; }

        /// <summary>当前模式名（供日志/UI）。</summary>
        public static string Name => FreeCamera ? "预览（自由相机）" : "进入（相机接管）";
    }
}
