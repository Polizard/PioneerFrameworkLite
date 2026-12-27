# GalaxyOffline — 纯 C# 惰性银河离线原型

只在本目录内运行的离线数学原型：不引用 UnityEngine / Verse / RimWorld，不改游戏运行时代码、不改 PFL 后端、不改存档格式。
现有能力：块分页 LRU 缓存、64 位稳定 StarId、Kroupa IMF、解析轨道 PositionAt(t)、单星直接解析、
按块空间索引的范围查询 / 最近星查询、seed 确定性 PPM 星图预览、自检（金标准 + 暴力对照）与亿级基准。

## 运行

```powershell
# 自检 + 基准（结果同时写入 benchmark_result.txt；通过时退出码 0）
dotnet run -c Release --project refs/PioneerFrameworkLite/tools/galaxy_offline/GalaxyOffline.csproj

# 仅重建金标准 golden.txt（改了模型公式/默认参数后才需要）
dotnet run -c Release --project refs/PioneerFrameworkLite/tools/galaxy_offline/GalaxyOffline.csproj -- --emit-golden
```

程序从 AppContext.BaseDirectory 或当前目录向上查找 GalaxyOffline.csproj，据此定位 benchmark_result.txt、golden.txt 与 out/。
预览文件输出到 out/galaxy_preview_<TargetStars>.ppm（P6 二进制 RGB，240x240）。PPM 可用 Pillow 等转 PNG，例如：
`python -c "from PIL import Image; Image.open('out/galaxy_preview_1000000000.ppm').save('out/galaxy_preview_1000000000.png')"`。

## 文件

| 文件 | 作用 |
|---|---|
| Program.cs | 配置/ID/PRNG/哈希/GalaxyGenerator（密度、泊松块星数、IMF、轨道）、BlockPager（LRU） |
| Spatial.cs | BlockStarIndex（块计数缓存）、BlockGeometry（AABB/位移上界）、SpatialQueries（QueryRange / Nearest） |
| Preview.cs | PreviewExporter.ExportPpm（低分辨率点云星图） |
| SelfTest.cs | Golden（golden.txt 读写）+ 自检：金标准、确定性、顺序无关、小范围暴力对照、参数校验 |
| Bench.cs | Program.Main（--emit-golden）、1e8/1e9 基准、LOD/小块内存对照、预览导出 |
| golden.txt | 金标准：seed=offline-test 的块星数、星属性、t=0/1000/1e6 位置（"R" round-trip 文本，135 键） |
| benchmark_result.txt | 最近一次完整运行的自检与基准输出（程序自动写入） |
| out/*.ppm | 预览图（确定性生成，可重建） |

## 公式（与代码一致）

- 密度（`DensityRaw(x,y,z)`）：`r=sqrt(x²+y²)`；`r>2.2*DiskRadiusLy` 返回 0；`arm=1+0.35*cos(2*(θ-2.2*ln(max(r,1)/8000)))`；
  `radial=exp(-r/DiskScaleLy)`，`r<1500` 时再乘 `1+0.8*exp(-r²/1500²)`；`sech=1/cosh(z/DiskScaleHeightLy)`（clamp ±20）；
  密度 = `radial*sech²*max(0.05,arm)`。归一化 `DensityNormalization` 用 160(r)×48(z)×24(θ) 中点求积。
- 块：边长 `BlockSideLy`（默认 500 ly），块 k 覆盖 `[(k-0.5)s, (k+0.5)s]`，坐标 k∈[-2048,2047] 以适配 ID 位宽。
  块内分 2×2×2 子块，`BlockDensity` 取 8 个子块中心 `DensityRaw` 的平均值（`λ = TargetStars * BlockDensity * s³ / DensityNormalization`）；`BlockStarCount`：λ<30 用 Knuth 泊松，λ≥30 用
  `max(0, round(λ + sqrt(λ)*gauss))`（正态近似）。空块（λ≤1e-9）计数 0。
- StarId：`((x+2048)&0xFFF) | (((y+2048)&0xFFF)<<12) | (((z+2048)&0xFFF)<<24) | (local<<36)`（56 位有效）；local 上限 20 位。
- 星：`seed = Hash64.Combine(SeedHash, Pack(id))`（SplitMix64 型 Rng64）。质量用分段幂律（Kroupa 形式）反变换：
  0.08–0.5 段 α=1.3（幂 -0.3），0.5–50 段 α=2.3（幂 -1.3），分段概率按积分占比。光谱阈值 O≥16 / B≥2.1 / A≥1.4 / F≥1.04 / G≥0.8 / K≥0.45 / M，其余；
  温度在阈值间线性插值（O 30000–54000K，M 2300–2400K 内按质量线性）。行星数 `min(12, floor(-ln(1-0.9u)*baseP))`，baseP 按质量 0.6/1.6/1.1。
- 位置：先按 8 个子块中心的 `DensityRaw` 权重抽一个子块，再在子块内均匀抽样得到基础位置 `(x0,y0,z0)`（块内仍严格落在原块 AABB 内）；`r0=sqrt(x0²+y0²)`，`φ0=atan2(y0,x0)`；
  `phase=2πu`；`amp=min(0.04*max(r0,500),1800)*u`；`rg=max(50, r0-amp*cos(phase))`；`ω=V0/rg`，`V0=220/299792.458 ly/yr`；
  `zAmp=min(180, 40+80u)`（实际上限 120）；`κ=sqrt(2)*ω`，`ν=2.4*ω`。
  `PositionAt(t)`：`r=rg+amp*cos(κt+phase)`；`φ=φ0+ωt+(amp/rg)*(sin(κt+phase)-sin(phase))`；`z=z0+zAmp*(sin(νt+zPhase)-sin(zPhase))`；
  返回 `(r cosφ, r sinφ, z)`。**t=0 时位置恰为块内基础位置**（这是空间索引 t=0 精确路径的依据）。
- 时间相关位移上界（用于 t≠0 剪枝）：`DisplacementBoundAt(block, side, t)` = 转动弦长 `2*rMaxPos*sin(min(pi, omegaMax*t)/2)`
  + 本轮 `2*sqrt(2)*ampMax*min(1, kappaMax*t/2)` + 垂直 `2*120*min(1, nuMax*t/2)`；t 很小时很紧，t 大时饱和；
  全局 `GlobalDisplacementBoundAt(t)` 用 `v0*t` 弦长 + 保守本轮项（`min(5096.8, 0.30*v0*t)`）+ 垂直项；`t==0` 精确为 0。

## 查询与 LOD

- **BlockStarIndex**：只缓存 `BlockKey→int` 星数（含空块），不实体化任何星。
- **QueryRange(gen, index, center, radius, t=0)**：枚举与球相交的块（外接块范围 + `AABB距离 ≤ R(+D_block)` 剪枝），跳过空块，
  对候选块逐星 `GenerateStar` + `PositionAt(t)` 过滤，返回按 Id 升序的命中；不扫描全银河、不保留块。
  t=0 只用几何精确剪枝；t≠0 用**时间相关**块位移上界外扩（短时间几乎与 t=0 一样紧），无漏星。
- **Nearest(gen, index, point, maxRadius, t=0)**：按块下界（t=0：点到块 AABB 距离；t≠0：`max(0, AABB距离-D_block)`）
  做 best-first 邻域块扩张（每次弹块把 26 个邻块入队）；弹出下界 > 当前最优（或 > maxRadius）即停；同距取 Id 小者。
  `maxRadius` 必须有限且 >0。t=0 通常只生成点所在 1 块；t≠0 使用时间相关下界（短时间也常只生成 1 块），长时间/远距离仍可能展开较多块。
- **块实体化 / 内存旋钮**：
  - `GalaxyConfig.MaterializeCapPerBlock`（默认 0=不限制）：`GenerateBlock` 只实体化块内 local index `0..min(N,cap)-1`；
    局部编号→种子是独立均匀哈希，任意前缀是空间无偏子样本。**不改变** `BlockStarCount`、StarId、`GenerateStar`、
    `TryResolveStar`（单星直接解析始终是全量模型，不受 cap 影响）。用于 BlockPager/流式/预览内存控制。
  - `BlockSideLy`：缩小块边长（如 125 ly）→ 每块星数约按体积降为 1/64，但块数变多、几何更细。
- **预览**：固定范围 `±1.15*DiskRadiusLy`（俯视 xy）与 `z∈±2250 ly`（9 层 z 块），按 (bx,by,bz) 字典序；每块取 local 0..starsPerBlock-1
  （基准里 4），每颗样本按 `BlockStarCount` 加权、按光谱型着色，累计后做固定 3×3 核 [1 2 1;2 4 2;1 2 1]/16 平滑，
  色调映射 `255*(1-exp(-acc/(0.18*maxAcc)))`。同 seed/参数 → 字节级同文件（SHA-256 相同）；重复导出与不同 seed 均在基准里验证。

## 自检与基准（本次实测摘要，详见 benchmark_result.txt）

环境：Windows，.NET 10.0.15（Release），32 逻辑核，Workstation GC。时间随机器波动，以下为最近一次运行：

| 指标 | TargetStars=1e8 | TargetStars=1e9 |
|---|---|---|
| init（含归一化求积） | 9.96 ms | 9.65 ms |
| 单星直接解析（10 万随机 ID） | 98,266/100,000 ok, 75.9 ms (1.29M/s) | 100,000/100,000 ok, 39.3 ms (2.54M/s) |
| 最近星（原点 / r=8kly / r=20.6kly，t=0） | 12.40 / 2.33 / 0.49 ms；每点仅 1 块 | 28.65 / 12.35 / 2.41 ms；每点仅 1 块 |
| 范围查询 R=500ly（原点 / r=8kly / r=20.6kly） | 104.5 / 45.7 / 6.7 ms；命中 49716/23852/5412；每查询 27 块 | 823.5 / 384.8 / 82.3 ms；命中 498897/239237/53400；每查询 27 块 |
| 块流式 32 块默认（side=500, cap=不限） | 227,324 星, 47.8 ms, 缓存 27.76 MB | 2,273,790 星, 1047.3 ms, 缓存 277.44 MB |
| 逐出压力 200 随机块后常驻（cap=32） | cacheCount=32, 2.66 MB（随机块平均更稀） | cacheCount=32, 26.53 MB（随机块平均更稀） |
| 内存对照 cap=256/块（side=500） | 8,192 实体星, 1.01 MB | 8,192 实体星, 1.01 MB |
| 内存对照 cap=64/块（side=500） | 2,048 实体星, 0.26 MB | 2,048 实体星, 0.26 MB |
| 内存对照 side=125ly 全量 | 3,536 星, 0.44 MB | 35,473 星, 4.34 MB |
| 预览 PPM（240x240，重复导出一致） | 335 ms(2 次), sha 99F4C4F6…, 同 seed 一致/异 seed 不同 | 424 ms(2 次), sha 1545A47B…, 重复一致 |

- 内存结论：默认全量流式约 128 B/实体星（StarRecord 约 128 B），1e9 中心区单块即可达 14.4 万星，32 块常驻 277 MB；
  把 `MaterializeCapPerBlock` 降到 256 后同一窗口常驻缓存 1.01 MB，或把块边长缩到 125 ly 后 4.34 MB——**内存可控**；
  查询/单星解析不受 cap 影响（LOD 只限制常驻块材料）。若查询需要全量密度，最近星在中心区仍需生成整个点所在块（1e9 约 14.4 万星 ~ 28 ms）。
- 自检 13 项全部 PASS：金标准 135/135 键逐字一致；重复调用/新实例/逆序位级一致；pager 不同取块顺序一致；
  小配置（30 万星）范围查询 25 例与暴力（不做 AABB 剪枝的块外接范围全扫）完全一致（48,150 命中）；最近星 7 例（t=0 与 t=1000）
  与暴力邻域一致（并用包围盒边界 > 暴力最优距离 + 位移上界认证全局性；暴力扫描 46,646 星）；极小半径返回空结果；参数校验抛异常。

## 未验证项 / 已知近似

1. 纯离线原型：未接入 RimWorld/PFL 运行时，未验证游戏内帧时间、并发、内存占用，也未触达后端与存档格式（按约束未改）。
2. 金标准 "R" 文本位级比对依赖同一 .NET 运行库与浮点实现；跨 OS/架构/运行库版本时 Math.Cos/Sin/Exp 的末位差异可能需重建 golden.txt（未在其他平台验证）。
3. 银河分布是块级近似：密度取块中心、块内均匀、z 截断，块边界密度不连续；未与真实天文观测或 PFL 原银河参数/旋转曲线以外的数据对照，
   也未做统计检验（IMF 分布、泊松正态近似 λ≥30 的误差、长期轨道形状）。
4. 轨道是本轮（epicyclic）解析近似，不是精确引力势积分；1 Myr 仅验证有限与连续，未与 N-body/真实势场对照。
5. 暴力对照只在小配置（30 万星）上做；1e8/1e9 只验证了自洽（金标准、重放、顺序无关），未做全量暴力核对。
6. t≠0 查询已改为时间相关位移上界（暴力对照覆盖 t=0/1000/2500/1e6），但极大 t 或大半径查询仍可能展开很多块；未做全量天文统计检验。
7. 内存数字为单次 `GC.GetTotalMemory(true)` 前后差值（Workstation GC），受 JIT/GC 噪声影响；未测峰值、LOH、不同 GC 模式或并发场景。
8. 预览只做了目检（240x240 螺旋可见）与字节级确定性验证，未做与真实观测图像的定量比较。
