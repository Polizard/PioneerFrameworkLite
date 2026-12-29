> [English Translation](#english-translation)

# 方格连通性增量算法：判定"断没断、断成几块"

> 算法、推演与实测。配套代码 `Source/TopologyLab/`（独立工程，可复现，退出码即判据）。
> 目标读者：需要"在方格图上频繁增删格子、并立刻知道图形是否分裂"的工程师。

---

## 0. 摘要

**问题**：一张 M×N 的方格图，每格"有砖/无砖"。反复执行"拿掉一格/放上一格"（允许一次多格），
每次都要立刻回答：**现在有几块连通块（c）、几个孔洞（h）**，以及**每格属于哪一块**。

**做法**：不重扫全图，而是维护三个量——**绕数 w**（局部可算，O(1)）、**孔洞数 h**、
以及前景/背景两套并查集；靠平面图欧拉公式

```
χ = w/4 = c − h        ⇒   Δc = Δw/4 + Δh
```

在 O(1) 内判断"这次改动到底有没有改变连通块数"，**只有真的断裂时才去做一次泛洪修复**。

**结果（250×250 = 62,500 格，Release，单线程）**：

| 项 | 前景 4 邻域 + 背景 8 邻域 | 前景 8 邻域 + 背景 4 邻域 |
|---|---|---|
| 全量重算（暴力 BFS 基准） | 1.88 ms | 1.44 ms |
| **单格增删（本算法）** | **4.8 µs** | **25.0 µs** |
| └ 每次改动平均扫描格数 | 522 / 62,500 | 2,452 / 62,500 |
| 单格增删（每次重排背景，不作优化） | 805 µs（×168 慢） | 465 µs（×19 慢） |
| 批量 9 格 | 1.07 ms/批（118 µs/格） | 0.73 ms/批 |
| 批量 100 格 | 1.28 ms/批（12.8 µs/格） | 0.80 ms/批 |
| **批量 1000 格** | **1.82 ms/批（1.8 µs/格）** | 1.29 ms/批 |
| 最坏情况：砍断"哑铃"的桥（断成两个大块） | 扫 31,125 格（= 整个连通区域） | 同 |
| 最坏情况：把桥接回 | **扫 0 格** | 同 |

**正确性**：与暴力全量**逐步对拍**约 130 万次操作（计数、恒等式、每格分区、批量≡逐格），无一次不符。

---

## 1. 问题定义

- 地图：M×N 方格，外圈补一圈恒为空的 **padding**，用来表示"外部"（区分孔洞与外部）。
- 输入：布尔存在性数组 `A`（1 = 有砖）。
- 操作：`Add(cell)` / `Remove(cell)`，以及一次多格 `AddBatch(cells)` / `RemoveBatch(cells)`。
- 输出：
  1. `c`：前景连通块数；
  2. `h`：孔洞数 = 不连外部背景的背景连通分量数；
  3. **分区**：每格属于哪一块（同一块共享一个标记）。
- 目标：单次改动尽量 O(1)；**允许用内存换时间**（这是本题的题设）。

**连通性语义必须先定**，且前景与背景必须**互补配对**：

| 配对 | 含义 |
|---|---|
| 前景 4 邻域 + 背景 8 邻域 | "必须共边才算连"（对角相碰不算） |
| 前景 8 邻域 + 背景 4 邻域 | "对角相碰也算连" |

**这不是实现细节，而是物理语义**：同一张图在两种配对下答案不同（见 §6.3 的边界用例），
而且"共点算不算连"在真实系统里往往由别的子系统（寻路、房间、气密）决定，必须与它们对齐。

---

## 2. 三块基石（推演）

### 2.1 基石一：绕数 = 连通块数 − 孔洞数

平面区域有 `χ = c − h`（欧拉公式；`χ` 是欧拉示性数）。把它离散化到方格上：

- 对每个**格点** v（格子的角，不是格子本身），看它周围 4 格里有几格有砖，记 `n(v)`；
- 给每个格点一个整数贡献：

| 该格点周围有砖的格数 | 贡献 |
|---|---|
| 恰好 1 | `+1`（凸角） |
| 恰好 3 | `−1`（凹角） |
| 2 格，且**对角** | `+2` 或 `−2`（见 §2.3，这是配对开关） |
| 2 格共边 / 0 格 / 4 格 | `0` |

令 `w = Σ_v 贡献`，则

```
w / 4  =  c − h
```

这正是图像分析里的**欧拉数**（Euler number）局部计数法：等价于经典的 2×2 bit-quad
（凸凹模式计数），出处见 Gray 1971 / Pratt。

### 2.2 基石二：`w` 是局部可算的 ⇒ 单格改动 O(1)

`w` 只依赖每个格点周围 4 格。**拿掉或放上一格，只改动它的 4 个角点**：

```
Δw = Σ_{该格 4 个角点} (改动后的贡献 − 改动前的贡献)
```

⇒ 4 次局部查询，O(1)，不需要任何搜索。实测这一步的常数就是几十纳秒的量级。

### 2.3 基石三：前景与背景必须互补配对（对角项 `±2` 的来历）

**对角项的符号就是"共点算不算连"这个开关**：

- 若前景取 **4 邻域**（对角相碰**不算连**），两格对角各自是一个独立区域的凸角 ⇒ 两个 `+1` 都保留 ⇒ 该格点贡献 `+2`。
- 若前景取 **8 邻域**（对角相碰**算连**），两格连成一体、不再是凸角 ⇒ 两个 `+1` 相互抵消 ⇒ 贡献 `−2`。

配对的**互补性**不是审美要求，而是 Jordan 定理的要求。反例（(4,4) 混用）：

```
. X .
X . X        中间那格是空的；四个"X"在 4 邻域下互不相连（对角），
. X .        但中间那格在 4 邻域下也无法到达外部 ⇒ 一块"没有曲线的洞"
```

在 (4,4) 下：前景 = 4 个互不相连的块；背景 = 中间格自成一块（不连外部）。
于是"一条并不连通的曲线把平面分成了内外"——Jordan 定理失效，`c − h` 与局部计数不再一致。
**取互补配对（4 配 8）则自洽**：8 邻域下曲线连通且确实分隔内外；或者反过来取 (8,4)，曲线不连通也就不分隔。

---

## 3. 增量维护设计

### 3.1 不对称：每条方向都有"只合并"的一侧

关键观察（也是全部效率的来源）：

| 操作 | 前景侧 | 背景侧 |
|---|---|---|
| **拿掉**一格（该格变成背景） | 可能**分裂** | 只会**合并** |
| **放上**一格（该格变成前景） | 只会**合并** | 可能**分裂** |

而**并查集擅长合并**（O(α)），不擅长分裂。于是：

- **拿掉一格**：背景侧只会合并 ⇒ 并查集**精确**给出 `Δh`；再由恒等式
  `Δc = Δw/4 + Δh` 得到 `Δc`。**O(1) 就能知道"到底断没断"**，不必去搜索。
- **放上**一格：前景侧只会合并 ⇒ 并查集**精确**给出 `Δc`；再由恒等式
  `Δh = Δc − Δw/4` 得到 `Δh`。同样 O(1)。

也就是说：**每个方向都用一个便宜的并查集拿到一个量，另一个量由恒等式推导。**
"断裂"只发生在不便宜的那一侧，而我们**已经知道它有没有发生**——只在真发生时才修。

### 3.2 断裂修复：只动受影响的一侧

`Δc ≠ 0` 时，从被改动格的邻居出发泛洪，每一块换一个新标记（根）。
本实现的代价是 **O(连通区域大小)**；文献的版本用"从两端并行 DFS、先耗尽的一侧先停"，
可做到 **O(较小的一块)**，并在平面图删除方向上达到 O(1) 摊还（见 §5）。

注意方向不对称带来的好处：**合并方向（把桥接回）是 0 格扫描**（实测），
真正的开销只在"砍断"那一刻，而砍断是罕见事件。

### 3.3 批量：一批只做一轮修复

一次放/拿 N 格时，若按逐格处理就要做 N 轮修复。改为：

- 逐格做并查集记账（O(α) 每格）与绕数更新（O(1) 每格）；
- **整批只做一次**背景重排 / 一次前景断裂修复。

实测 1000 格：1.8 µs/格，比逐格路径快 **26～54 倍**。

> **批量修复的闸门不能看净值**：一批里可能既有"拿掉孤块"（`Δc = −1`）又有"切断链条"（`Δc = +1`），
> 净值为 0 但断裂确实发生了 ⇒ 必须按**正的部分之和**决定是否修复。

### 3.4 一条可证明无害的跳过（把单格从 805 µs 打到 4.8 µs）

背景结构**只在"放上一格"时需要重排**（它会分裂），而它被用到的唯一地方是
**将来"拿掉一格"时数"有几个不同的邻居分量、其中几个是有限的（孔洞）"**。

设原背景分量为 `C`（`touch = C 是否连外部`）。分裂成若干块后：

```
Δh = (有限块的个数) − (C 有限 ? 1 : 0)
```

于是：

> **若 `C` 连外部 且 `Δh == 0`，则一块有限块都没产生**（否则 `Δh` 会大于 0），
> 即所有块都不连外部。把这几块**当成一块**时：
> - 任何将来查询里的 `有限分量数` 不变（都不有限）；
> - 合并后的 `touch` 不变（都不连外部）。
> ⇒ **任何将来的 `Δh` 都完全一致** ⇒ 可以整块保留，不做泛洪。

配套把**判据**收窄（这是"仪器"的判据，不是算法）：背景结构只承诺两件事——
①每格"是否连外部"与暴力一致；②**有限（= 孔洞）分量**必须精确分区。
连外部的若干块允许被合并成一块。理由与上面的证明一一对应。

**一个副产物**：这也说明"背景分区"根本不是必需产物，我们真正要的是
**前景分区 + 两个计数**。文献里"双图并查集"的角色也正是只负责检测（"删边两侧是否同面"），
不负责产出标记。

### 3.5 并查集的节点生命周期（不可删节点的绕法）

并查集**不支持删除节点**，而格子会被反复拿走/放回。若让"被拿走的格子"继续当根，
它可能还挂着孩子，**放回时会把那些孩子一并并进别人的分量** ⇒ 错合并。

做法：

- **每次"放上一格"给一个全新节点**，永不复用；
- 被拿走的格子的旧节点**留在树里当"穿线"**——它恰好是"未修复的分裂"得以存在的原因，由计数器检测；
- 节点池只增不减 ⇒ 超过阈值（4×格数）时做一次**整图重建（Compact）**回收；
- Compact 同时充当**兜底**：局部修复的对账对不上时直接整图重建（正确性优先），并顺带对账孔洞数（不符即报错）。

---

## 4. 伪代码

```
状态：
  A[]                     存在性（含 padding）
  w                       绕数（四分之一转为单位）
  c, h                    连通块数、孔洞数
  UF_fg, UF_bg            前景/背景并查集（节点只增不减）
  node_fg[], node_bg[]    每格 → 节点号

Add(x, y):
  if A[x,y]: return
  dw ← Δw(把该格置为有砖)          # 只看它 4 个角点
  w += dw;  A[x,y] ← 1
  me ← UF_fg.新节点()
  roots ← 该格前景邻居所在分量的根（去重）
  dc ← (roots 为空 ? +1 : −(|roots|−1))
  c += dc
  Δh ← dc − dw/4                    # 恒等式
  h += Δh
  # 背景侧：该格离开背景 ⇒ 可能分裂
  if UF_bg.该分量还有别的格子 or 强制修复:
      if not (原分量连外部 and Δh == 0):    # ← 可证明无害的跳过（§3.4）
          从该格的背景邻居泛洪，每块换新节点
  按需 Compact

Remove(x, y):
  if not A[x,y]: return
  dw ← −Δw(把该格置为无砖)
  w += dw;  A[x,y] ← 0
  Δh ← UF_bg.并入该格()             # 只会合并 ⇒ O(α) 精确
  h += Δh
  dc ← dw/4 + Δh                    # 恒等式（合法范围 [−1, +3]）
  c += dc
  if dc > 0: 从该格前景邻居泛洪，每块换新节点（修复断裂）
  按需 Compact

AddBatch(cells) / RemoveBatch(cells):
  逐格做上面的记账，但把"泛洪修复"与"背景重排"推迟到批末各做一次；
  批量删除是否要修复，按 Σ max(0, dc_每格) 判断（不是净值）
  若局部修复的块数与 Σ max(0, dc) 不符 ⇒ 整图 Compact 兜底
```

---

## 5. 复杂度与理论边界

- **单次改动**：绕数 O(1)、并查集 O(α)、断裂修复 O(连通区域)（罕见）。
  实测单格 4.8 µs、平均扫 522 格（其中绝大多数操作根本不触发修复）。
- **批量**：一批一次修复 ⇒ 1000 格 1.8 µs/格。
- **最坏情况**：一次断裂可能扫整个连通区域（实测哑铃砍桥 31,125 格）。
  文献的"两端并行 DFS 取小者"可以改善到 O(较小块)；本实现未做这一步。
- **理论边界**（这决定了"能不能做到严格 O(1)"）：
  - **完全动态（插入+删除）的连通性有 Ω(log n) 下界**（cell-probe），且**硬实例是"不相交路径"**，
    因此**平面图同样成立**；平面嵌入图上的 O(log n) 上界与之匹配 ⇒ 即最优约为 Θ(log n)。
    **所以"完全动态 + O(1)"是被证明不可能的**，除非放宽模型（摊还、离线、只删）。
  - **只删**（平面图）：可以达到 **O(n) 总更新 + O(1) 查询** ⇒ 每次删除 O(1) 摊还。
  - **只插**：并查集 O(α)。
  - **离线**（变更序列已知）：时间分治 + 可回滚并查集，O(log) 摊还、查询 O(1)。
  本算法属于"用恒等式把动态性拆成一个便宜方向 + 一个由恒等式推导的方向"，
  于是**主路径（拿掉一格）落在"只删"这一类里**，其余靠局部修复兜住。

---

## 6. 验证

### 6.1 方法：不是抽样，是**每一步都与暴力全量对拍**

暴力基准是每次从头 BFS，四个判据：

1. **计数**：`c`、`h` 与暴力一致；
2. **恒等式**：`w % 4 == 0` 且 `w/4 == c − h`；
3. **分区**：同标记 ⇔ 同暴力分量（前景精确查；背景按 §3.4 收窄后的承诺查）；
4. **批量 ≡ 逐格**：同一批操作两条路径的终态完全一致。

另外还有内部对账：整图 Compact 重建后，孔洞数必须等于维护值（不符即抛）。

### 6.2 覆盖与结果

| 项 | 规模 | 结果 |
|---|---|---|
| 随机对拍 | 864 例（尺寸 3～34 正方，两种配对，每例最多 1500 步） | 全过（≈130 万次操作逐步验证） |
| 批量等价 | 200 例（地图最大约 50×50，批量 1～30 格，每例 60 步） | 全过 |
| 边界用例 | 14 个手写（空/满/单格/对角相碰/空心方框/破角补角/长条断开接回/细环断口/洞中有岛…） | 全过 |
| 最坏情况 | 哑铃砍桥/接回，50×50 与 250×250 | 全过，结果与暴力一致 |

边界用例里有一条专门验证 §2.3 的开关：**同样的"两格对角相碰"，4 邻域语义给 2 块，8 邻域语义给 1 块**——
两种配对都自洽，但答案不同。

### 6.3 实测数字

见 §0 摘要表。补充说明：
- 全量重算是把 62,500 格从头 BFS 一遍的代价（1.4～1.9 ms），**这就是"不增量"的基线**；
- 单格 4.8 µs 的关键是 §3.4 的跳过；关掉它立刻退化到 805 µs（**×168**），
  这说明"O(1) 检测"本身不够，**还必须避免无谓的结构重排**；
- 本机偏慢，绝对值应视为上界；不同配对（4/8 与 8/4）差 5 倍，
  原因是 8 邻域背景（配 4 邻域前景）下背景分量更碎，更容易触发重排。

---

## 7. 这个验证过程抓出的问题（证明验证是有效的）

实现这套算法的过程中被逐步对拍抓出的问题，都是"看起来对"的那一类：

| # | 现象 | 真因 |
|---|---|---|
| 1 | 特定图（方框补角）分区错 | **两套坐标系混用**：用"内部坐标"算邻居、却按"含 padding 的索引"取值 ⇒ 修复播种错位、覆盖不全 |
| 2 | 随机序列跑到上千步后**错合并** | 并查集不支持删节点；被拿走的格子继续当根，放回时把它的旧孩子并进别人的分量（⇒ §3.5） |
| 3 | 批量删除偶发**漏掉断裂** | 修复闸门看了**净值**，而"拿掉孤块(−1)"与"切断链条(+1)"会抵消（⇒ §3.3 的注） |
| 4 | 修复时泛洪结果错乱 | 泛洪**一边改父指针**，破坏了泛洪自己用的"是否同分量"判据 ⇒ 必须分两阶段（先标记、后换根） |
| 5 | 偶发异常、偶发正常 | 把 `List<int>` 当定长数组用（`list[k++] = v`）：Count 为 0 时抛异常，更坏的是上一步残留的 Count 让它**有时候不炸** |
| 6 | 无输出、进程挂住 | 并查集父指针**成环** ⇒ 死循环（比抛异常难查得多）⇒ 加环检测 |
| 7 | 报出"不可能"的错误 | **我自己的断言写错了**：曾断言"拿掉一格不可能减少块数"——被拿掉的格子本身就是孤块时 `c` 会减少 1（合法范围 `[−1, +3]`） |

第 7 条值得单独说：**判据本身出错时，报的是被测物的错**。
上面每一条都是靠"每步与暴力对拍"抓到的，而不是靠阅读代码。

---

## 8. 适用边界与未决

**适用**：
- 平面方格图（结论依赖平面图的 `χ = c − h`；一般图没有"孔洞"，判断裂要另找割点算法）。
- 变更局部、频率高（这正是增量算法的主场）；若变更很稀，`dirty + 全量 BFS`（1.9 ms）就够，不必上这套。
- 需要的是**"数量 + 分区"**：断没断（O(1)）、断成几块（O(1)）、每格属于哪块（查表 O(1)）。

**不适用 / 不给**：
- 不给**割点集合 / 最小割**（"是哪一格把它分成两半的"需要另一套结构）。
- 不给"具体是哪几块"以外的几何信息。
- 最坏情况仍是 O(连通区域) 而非 O(1)：这是**本质的**（见 §5 的下界），
  只能靠"断裂罕见 + 只扫较小侧"压常数。
- "一格有没有砖"的语义由调用方决定（专用地板地形 / 任意建筑格 / 可通行地板 / 房间…）。
  **这是唯一还没定的输入**，它直接决定"孔洞"有没有物理意义：
  若"砖"是墙，所有房间都是洞；若"砖"是地板，房间算前景。

**已知可继续优化的点**：
- 批量路径目前**每批仍做一次全背景泛洪**，所以小批摊不薄：9 格批量是 118 µs/格，
  而 1000 格批量只要 1.8 µs/格。把 §3.4 的跳过按格用到 `AddBatch` 即可消掉这个常数；
- 断裂修复可改为"两端并行 DFS、取较小侧"，把 O(连通区域) 降到 O(较小块)。

---

## 9. 参考文献

- **Pătraşcu & Demaine**, *Lower Bounds for Dynamic Connectivity*, STOC 2004 / SICOMP 35(4):932–963, 2006
  —— 完全动态连通性的 Ω(log n) 下界（硬实例为不相交路径，平面图同样成立）。
  <https://people.csail.mit.edu/mip/docs/enc-algs/connect.pdf>
- **Łącki & Sankowski**, *Optimal Decremental Connectivity in Planar Graphs*, STACS 2015, LIPIcs 30:608–621
  （期刊版 ToC 61(4):1037–1053, 2017；arXiv:1409.7240）
  —— 只删方向 O(n) 总更新 + O(1) 查询；核心判据"删边两侧是否同面"由**双图（对偶图）并查集**验证；
  断裂时从两端并行 DFS 取较小侧。
  <https://drops.dagstuhl.de/entities/document/10.4230/LIPIcs.STACS.2015.608> · <https://arxiv.org/abs/1409.7240>
- **Holm & Rotenberg**, *Good r-divisions Imply Optimal Amortized Decremental Biconnectivity*,
  STACS 2021, LIPIcs 187:42:1–42:18（期刊版 ToC 68:1014–1048, 2024；arXiv:1808.02568）
  —— 推广到 2-边连通/双连通与有界亏格、minor-free 图；技术核心是 **r-division**（每块 O(√r) 个边界顶点）。
  <http://arxiv.org/abs/1808.02568> · <https://drops.dagstuhl.de/entities/document/10.4230/LIPIcs.STACS.2021.42>
- **Eppstein, Italiano, Tamassia, Tarjan, Westbrook, Yung**, *Maintenance of a Minimum Spanning Forest
  in a Dynamic Plane Graph*, J. Algorithms 13(1):33–54, 1992 —— 平面嵌入图 O(log n)/操作（分离器 sparsification）。
- **Gray**, *Local Properties of Binary Images in Two Dimensions*, IEEE Trans. Computers C-20(5):551–561, 1971
  —— 欧拉数的局部（2×2）可算性；工程表述见 Pratt《Digital Image Processing》的 bit-quad。
- **Gustedt**, *Efficient union-find for planar graphs and other sparse graph classes*, TCS 203(1):123–141, 1998
  —— 平面图上的并查集可线性时间。

---

## 10. 复现

```
cd <仓库根>
dotnet run --project Source/TopologyLab -c Release                 # 完整：正确性 + 基准
... 追加 quick            # 迭代少一些
... 追加 bench            # 只跑基准
... 追加 batchmax 5       # 限定批量等价测试的最大批量
... 追加 dumpbox          # 5×5 方框诊断（打印背景归属）
```

- `GridTopology.cs`：算法与**判据**（暴力全量、恒等式、分区校验）
- `Program.cs`：对拍驱动、边界用例、基准
- `README.md`：设计要点与踩坑记录
- 退出码：任何判据失败返回 1，可直接进 CI。

---

## English Translation

# Incremental Grid Connectivity Algorithm: Detecting "Did It Split, and Into How Many Pieces?"

> Algorithm, derivation, and benchmarks. Companion code in `Source/TopologyLab/` (standalone project, reproducible, exit code is the verdict).
> Target audience: engineers who frequently add/remove cells on a grid and need to know immediately whether a shape has split.

---

## 0. Summary

**Problem**: Given an M×N grid where each cell is either filled or empty, repeatedly remove or add a cell (or a batch of cells), and after each operation immediately report: **how many connected components (`c`), how many holes (`h`)**, and **which component each cell belongs to**.

**Approach**: Instead of rescanning the full grid, maintain three quantities—the **winding number `w`** (locally computable in O(1)), the **hole count `h`**, and two union-find structures (foreground and background)—using the planar-graph Euler formula

```
χ = w/4 = c − h        ⇒   Δc = Δw/4 + Δh
```

to decide in O(1) whether the edit changed the component count, **triggering a flood-fill repair only when a split actually occurs**.

**Results (250×250 = 62,500 cells, Release, single-threaded)**:

| Metric | 4-Neighbor FG + 8-Neighbor BG | 8-Neighbor FG + 4-Neighbor BG |
| --- | --- | --- |
| Full recompute (brute-force BFS baseline) | 1.88 ms | 1.44 ms |
| **Single-cell add/remove (this algorithm)** | **4.8 µs** | **25.0 µs** |
| └ Average cells scanned per edit | 522 / 62,500 | 2,452 / 62,500 |
| Single-cell add/remove (always re-partition BG, unoptimized) | 805 µs (×168 slower) | 465 µs (×19 slower) |
| Batch of 9 cells | 1.07 ms/batch (118 µs/cell) | 0.73 ms/batch |
| Batch of 100 cells | 1.28 ms/batch (12.8 µs/cell) | 0.80 ms/batch |
| **Batch of 1000 cells** | **1.82 ms/batch (1.8 µs/cell)** | 1.29 ms/batch |
| Worst case: cut the bridge of a "dumbbell" (splits into 2 large halves) | 31,125 cells scanned (= whole component) | same |
| Worst case: reconnect the bridge | **0 cells scanned** | same |

**Correctness**: Step-by-step differential testing against brute-force full recompute across ~1.3 million operations (counts, identity, per-cell partition, batch ≡ single-cell) with zero mismatches.

---

## 1. Problem Statement

- Grid: M×N cells surrounded by a 1-cell border of always-empty **padding** representing the "exterior" (distinguishing holes from the outside).
- Input: boolean occupancy array `A` (`1` = filled).
- Operations: `Add(cell)` / `Remove(cell)`, and batched `AddBatch(cells)` / `RemoveBatch(cells)`.
- Output:
  1. `c`: number of foreground connected components;
  2. `h`: number of holes = number of background components not connected to the exterior;
  3. **Partition**: which component each cell belongs to (cells in the same component share one label).
- Goal: as close to O(1) per edit as possible; **trading memory for time is allowed** (by problem premise).

**Connectivity semantics must be fixed upfront**, and foreground/background must use **complementary pairing**:

| Pairing | Meaning |
| --- | --- |
| 4-neighbor foreground + 8-neighbor background | "Must share an edge to connect" (diagonal touch does not connect) |
| 8-neighbor foreground + 4-neighbor background | "Diagonal touch also connects" |

**This is not an implementation detail—it is physical semantics**: the same grid produces different answers under the two pairings (see edge cases in §6.2), and whether touching corners connect is typically dictated by other subsystems (pathfinding, rooms, airtightness) that must agree.

---

## 2. Three Cornerstones (Derivation)

### 2.1 Cornerstone 1: Winding Number = Components − Holes

A planar region satisfies `χ = c − h` (Euler's formula; `χ` is the Euler characteristic). Discretized on a grid:

- For each **grid vertex** `v` (a cell corner, not a cell), count how many of its 4 surrounding cells are filled, denoted `n(v)`;
- Assign each vertex an integer contribution:

| Filled Cells Around Vertex | Contribution |
| --- | --- |
| Exactly 1 | `+1` (convex corner) |
| Exactly 3 | `−1` (concave corner) |
| 2, **diagonally opposite** | `+2` or `−2` (see §2.3; the pairing switch) |
| 2 edge-adjacent / 0 / 4 | `0` |

Let `w = Σ_v contribution`; then

```
w / 4  =  c − h
```

This is the local **Euler number** count in image analysis, equivalent to classical 2×2 bit-quads (convex/concave pattern counting; see Gray 1971 / Pratt).

### 2.2 Cornerstone 2: `w` Is Locally Computable ⇒ Single-Cell Edit in O(1)

`w` depends only on the 4 cells around each vertex. **Removing or adding one cell changes only its 4 corners**:

```
Δw = Σ_{4 corners of cell} (new contribution − old contribution)
```

⇒ 4 local lookups, O(1), no search needed. In benchmarks this step costs tens of nanoseconds.

### 2.3 Cornerstone 3: Complementary FG/BG Pairing (Origin of the `±2` Diagonal Term)

**The sign of the diagonal term is the switch controlling whether touching corners connect**:

- Under **4-neighbor** foreground (diagonal touch **does not connect**), the two diagonal cells are convex corners of separate regions ⇒ both `+1` contributions stay ⇒ vertex contributes `+2`.
- Under **8-neighbor** foreground (diagonal touch **connects**), the two cells merge into one region and are no longer convex corners ⇒ the two `+1` contributions cancel ⇒ contribution `−2`.

**Complementary pairing** is required by the Jordan curve theorem, not aesthetics. Counterexample (mixing `(4,4)`):

```
. X .
X . X        middle cell is empty; the four "X" cells do not connect under 4-neighbors (diagonal),
. X .        yet the middle cell cannot reach the exterior under 4-neighbors ⇒ a "hole with no curve"
```

Under `(4,4)`: foreground has 4 disconnected pieces; background has an isolated middle cell (unreachable from outside). Thus "a disconnected curve separates inside from outside"—the Jordan curve theorem fails, and `c − h` no longer matches the local count. **Complementary pairing (`4` with `8`) stays self-consistent**: under 8-neighbors the curve connects and genuinely separates inside from outside; conversely under `(8,4)` the curve disconnects and does not separate.

---

## 3. Incremental Maintenance Design

### 3.1 Asymmetry: Every Direction Has a "Merge-Only" Side

The key observation (and source of all efficiency):

| Operation | Foreground Side | Background Side |
| --- | --- | --- |
| **Remove** a cell (becomes background) | May **split** | Only **merges** |
| **Add** a cell (becomes foreground) | Only **merges** | May **split** |

**Union-find excels at merging** (O(α)), not splitting. Therefore:

- **Remove a cell**: background only merges ⇒ union-find gives exact `Δh`; the identity `Δc = Δw/4 + Δh` then gives `Δc`. **We know in O(1) whether it split** without searching.
- **Add a cell**: foreground only merges ⇒ union-find gives exact `Δc`; the identity `Δh = Δc − Δw/4` then gives `Δh`. Also O(1).

In short: **each direction uses one cheap union-find to obtain one quantity and derives the other from the identity.** Splits occur only on the expensive side, and we **already know whether one occurred**—repairing only when needed.

### 3.2 Split Repair: Touch Only the Affected Side

When `Δc ≠ 0`, flood-fill from the neighbors of the edited cell and assign each piece a new label (root). This implementation takes **O(component size)**; the literature version runs parallel DFS from both ends and stops when the smaller side finishes, achieving **O(smaller piece)** and O(1) amortized for planar decremental updates (see §5).

Note the directional asymmetry advantage: **merging (reconnecting a bridge) scans 0 cells** (measured). The real cost hits only on "cutting", which is rare.

### 3.3 Batching: One Repair Pass per Batch

Adding or removing N cells one by one triggers N repair passes. Instead:

- Do union-find bookkeeping (O(α) per cell) and winding-number updates (O(1) per cell) for each cell;
- Run background re-partitioning / foreground split repair **once at the end of the batch**.

Measured for 1000 cells: 1.8 µs/cell, **26–54× faster** than single-cell updates.

> **The batch repair gate cannot inspect the net delta**: a batch may both remove an isolated cell (`Δc = −1`) and sever a chain (`Δc = +1`), netting to 0 even though a split genuinely happened ⇒ gate repair on the **sum of positive parts**.

### 3.4 A Provably Safe Skip (Dropping Single-Cell Cost from 805 µs to 4.8 µs)

The background structure **needs re-partitioning only on "add cell"** (where it may split), and the only place it is read is on a **future "remove cell" to count how many distinct neighbor components exist and how many are finite (holes)**.

Let the original background component be `C` (`touch = whether C connects to the exterior`). After splitting into several pieces:

```
Δh = (number of finite pieces) − (C finite ? 1 : 0)
```

Therefore:

> **If `C` connects to the exterior AND `Δh == 0`, then zero finite pieces were produced** (otherwise `Δh > 0`),
> meaning every piece still reaches the exterior. Treating all these pieces as **one component**:
> - Any future query sees the exact same `finite component count` (none are finite);
> - The merged component's `touch` is unchanged (all touch the exterior).
> ⇒ **Every future `Δh` is identical** ⇒ we can leave it intact without flood-filling.

Correspondingly, narrow the **oracle criterion** (a test-harness invariant, not an algorithm change): the background structure promises only two things—
① each cell's "reaches exterior" matches brute force; ② **finite (= hole) components** are partitioned exactly.
Exterior-connected pieces may remain merged together, for the exact reason proven above.

**Byproduct**: this also shows "background partition" is not a required output; what we truly need is the **foreground partition + two counts**. In the literature, the dual-graph union-find likewise serves only to detect ("are both sides of the deleted edge on the same face?"), not to emit labels.

### 3.5 Union-Find Node Lifecycle (Working Around Non-Deletable Nodes)

Union-find **does not support deleting nodes**, yet cells are repeatedly removed and re-added. Letting a removed cell remain as a root risks keeping old children attached so **re-adding it merges those children into someone else's component** ⇒ erroneous merge.

Solution:

- **Allocate a brand-new node on every "add cell"**, never reusing old ones;
- Old nodes of removed cells **remain in the tree as "pass-throughs"**—the exact reason an unrepaired split can exist until detected by the counters;
- The node pool grows monotonically ⇒ rebuild the whole grid (**`Compact`**) once it exceeds a threshold (`4 × cell count`) to reclaim space;
- `Compact` also acts as a **safety net**: if local repair's count reconciliation disagrees, fall back directly to full rebuild (correctness first) while verifying the hole count (throwing on mismatch).

---

## 4. Pseudocode

```
State:
  A[]                     occupancy (with padding)
  w                       winding number (in quarter-turns)
  c, h                    component count, hole count
  UF_fg, UF_bg            foreground/background union-find (append-only nodes)
  node_fg[], node_bg[]    cell → node index

Add(x, y):
  if A[x,y]: return
  dw ← Δw(set cell filled)          # inspects only its 4 corners
  w += dw;  A[x,y] ← 1
  me ← UF_fg.NewNode()
  roots ← distinct roots of foreground neighbors
  dc ← (roots empty ? +1 : −(|roots|−1))
  c += dc
  Δh ← dc − dw/4                    # identity
  h += Δh
  # Background side: cell leaves background ⇒ may split
  if UF_bg.component_has_other_cells or force_repair:
      if not (old_component_touches_exterior and Δh == 0):    # ← provably safe skip (§3.4)
          flood-fill from background neighbors; assign new node to each piece
  Compact if needed

Remove(x, y):
  if not A[x,y]: return
  dw ← −Δw(set cell empty)
  w += dw;  A[x,y] ← 0
  Δh ← UF_bg.MergeCell()            # merge-only ⇒ exact O(α)
  h += Δh
  dc ← dw/4 + Δh                    # identity (valid range [−1, +3])
  c += dc
  if dc > 0: flood-fill from foreground neighbors; assign new node to each piece (repair split)
  Compact if needed

AddBatch(cells) / RemoveBatch(cells):
  do the per-cell bookkeeping above, deferring flood repair and background re-partition to end of batch;
  gate batch-remove repair on Σ max(0, dc_per_cell) (not the net sum)
  if local repair piece count disagrees with Σ max(0, dc) ⇒ fall back to full Compact
```

---

## 5. Complexity and Theoretical Bounds

- **Single edit**: winding number O(1), union-find O(α), split repair O(component size) (rare).
  Measured: 4.8 µs/edit, averaging 522 cells scanned (most edits never trigger repair).
- **Batch**: one repair pass per batch ⇒ 1.8 µs/cell at batch size 1000.
- **Worst case**: a single split can scan an entire component (measured: cutting the dumbbell bridge scans 31,125 cells).
  The literature's "parallel DFS from both ends, stop on smaller side" improves this to O(smaller piece); not yet implemented here.
- **Theoretical bounds** (determining whether strict O(1) is possible):
  - **Fully dynamic (insert + delete) connectivity has an `Ω(log n)` lower bound** (cell-probe), whose **hard instance is disjoint paths**, so it **holds for planar graphs too**; planar embedded graphs match this with an O(log n) upper bound ⇒ optimal is roughly `Θ(log n)`.
    **Therefore, "fully dynamic + O(1)" is provably impossible** without relaxing the model (amortized, offline, or decremental-only).
  - **Decremental-only** (planar graphs): **O(n) total updates + O(1) queries** ⇒ O(1) amortized per deletion.
  - **Incremental-only**: union-find O(α).
  - **Offline** (edit sequence known): divide-and-conquer on time + rollback union-find, O(log) amortized, O(1) queries.
  This algorithm uses the identity to split dynamicity into one cheap direction plus one derived direction, placing the **primary path (removing a cell) in the decremental class** and covering the rest with local repair.

---

## 6. Verification

### 6.1 Method: Step-by-Step Differential Testing Against Brute Force (Not Sampling)

The brute-force oracle runs full BFS from scratch after every edit, checking four invariants:

1. **Counts**: `c` and `h` match brute force;
2. **Identity**: `w % 4 == 0` and `w/4 == c − h`;
3. **Partition**: same label ⇔ same brute-force component (exact for foreground; narrowed contract per §3.4 for background);
4. **Batch ≡ single-cell**: identical final state for the same batch via both paths.

Plus internal reconciliation: after full `Compact` rebuild, the hole count must equal the maintained value (throws on mismatch).

### 6.2 Coverage and Results

| Item | Scale | Result |
| --- | --- | --- |
| Random differential | 864 cases (sizes 3–34 square, both pairings, up to 1500 steps each) | All passed (~1.3M operations verified step by step) |
| Batch equivalence | 200 cases (maps up to ~50×50, batch sizes 1–30, 60 steps each) | All passed |
| Edge cases | 14 hand-written (empty / full / single cell / diagonal touch / hollow box / broken & patched corner / severed & reconnected bar / thin-ring break / island inside hole…) | All passed |
| Worst case | Dumbbell bridge cut / reconnect at 50×50 and 250×250 | All passed, matching brute force |

One edge case specifically verifies the §2.3 switch: **the exact same "two diagonal cells" yields 2 components under 4-neighbor semantics and 1 component under 8-neighbor semantics**—both pairings are self-consistent, yet give different answers.

### 6.3 Measured Numbers

See the §0 summary table. Additional notes:
- Full recompute is the cost of BFS-ing all 62,500 cells from scratch (1.4–1.9 ms)—the **non-incremental baseline**;
- The 4.8 µs single-cell result hinges on the §3.4 skip; disabling it regresses immediately to 805 µs (**×168**), showing that **O(1) detection alone is not enough—unnecessary structural re-partitioning must also be avoided**;
- The benchmark machine is relatively slow, so absolute numbers should be read as upper bounds; the 5× gap between `(4,8)` and `(8,4)` occurs because 8-neighbor background (paired with 4-neighbor foreground) fragments more easily and triggers re-partitioning more often.

---

## 7. Bugs Caught by This Verification (Proof It Works)

Every bug caught by step-by-step differential testing was the subtle "looks right" kind:

| # | Symptom | Root Cause |
|---|---|---|
| 1 | Wrong partition on specific shape (box corner patch) | **Mixed coordinate systems**: computed neighbors in inner coordinates but indexed the padded array ⇒ shifted repair seeds and incomplete coverage |
| 2 | **Erroneous merge** after ~1000 random steps | Union-find cannot delete nodes; a removed cell stayed as a root, merging its old children into someone else's component when re-added (⇒ §3.5) |
| 3 | Occasional **missed split** on batch remove | Repair gate checked the **net delta**, where removing an isolated cell (−1) canceled severing a chain (+1) (⇒ §3.3 note) |
| 4 | Corrupted flood-fill during repair | Flood-fill **mutated parent pointers in place**, breaking its own "same component?" test ⇒ must split into two phases (mark first, then re-root) |
| 5 | Intermittent crashes and silent passes | Used `List<int>` as a fixed-length array (`list[k++] = v`): threw when `Count` was 0, and worse, stale `Count` let it **sometimes not throw** |
| 6 | No output, process hung | **Cycle** in union-find parent pointers ⇒ infinite loop (harder to debug than throwing) ⇒ added cycle detection |
| 7 | Reported an "impossible" error | **Buggy assertion**: asserted "removing a cell cannot reduce component count"—removing an isolated cell reduces `c` by 1 (valid range `[−1, +3]`) |

Item 7 deserves highlighting: **when the oracle itself is wrong, it blames the code under test.** Every bug above was caught by step-by-step brute-force comparison, not code reading.

---

## 8. Applicability, Boundaries, and Open Questions

**Good fit**:
- Planar grid graphs (relies on planar `χ = c − h`; general graphs have no "holes" and need articulation-point algorithms to detect splits).
- Local, frequent edits (where incremental algorithms shine); for rare edits, `dirty + full BFS` (1.9 ms) is sufficient and simpler.
- Outputs needed are **"counts + partition"**: did it split (O(1)), how many pieces (O(1)), which piece owns a cell (O(1) lookup).

**Not a fit / not provided**:
- Does not compute **cut-vertex sets / min-cuts** ("which cell splits it in half" needs a different structure).
- Does not provide geometric info beyond "which component".
- Worst case remains O(component size), not O(1): this is **fundamental** (see §5 lower bounds); you can only lower constants via "rare splits + scan smaller side".
- What "occupied cell" means is up to the caller (dedicated floor terrain / any building cell / walkable floor / rooms…). **This is the sole undecided input**, and it directly decides whether "holes" mean anything physically: if "occupied" means walls, every room is a hole; if "occupied" means floor, rooms are foreground.

**Known further optimizations**:
- Batched `AddBatch` still runs **one full background flood per batch**, so small batches do not amortize well: 9-cell batches cost 118 µs/cell vs 1.8 µs/cell at 1000 cells. Applying the §3.4 skip per cell in `AddBatch` removes that constant.
- Split repair can switch to "parallel DFS from both ends, take the smaller side", reducing O(component size) to O(smaller piece).

---

## 9. References

- **Pătraşcu & Demaine**, *Lower Bounds for Dynamic Connectivity*, STOC 2004 / SICOMP 35(4):932–963, 2006
  —— `Ω(log n)` lower bound for fully dynamic connectivity (hard instance: disjoint paths; holds on planar graphs too).
  <https://people.csail.mit.edu/mip/docs/enc-algs/connect.pdf>
- **Łącki & Sankowski**, *Optimal Decremental Connectivity in Planar Graphs*, STACS 2015, LIPIcs 30:608–621
  (journal version ToC 61(4):1037–1053, 2017; arXiv:1409.7240)
  —— O(n) total updates + O(1) queries for decremental connectivity; core check ("same face on both sides of deleted edge") via **dual-graph union-find**; parallel DFS from both ends on splits.
  <https://drops.dagstuhl.de/entities/document/10.4230/LIPIcs.STACS.2015.608> · <https://arxiv.org/abs/1409.7240>
- **Holm & Rotenberg**, *Good r-divisions Imply Optimal Amortized Decremental Biconnectivity*,
  STACS 2021, LIPIcs 187:42:1–42:18 (journal version ToC 68:1014–1048, 2024; arXiv:1808.02568)
  —— extends to 2-edge-connectivity/biconnectivity and bounded-genus/minor-free graphs via **r-divisions** (`O(√r)` boundary vertices per piece).
  <http://arxiv.org/abs/1808.02568> · <https://drops.dagstuhl.de/entities/document/10.4230/LIPIcs.STACS.2021.42>
- **Eppstein, Italiano, Tamassia, Tarjan, Westbrook, Yung**, *Maintenance of a Minimum Spanning Forest
  in a Dynamic Plane Graph*, J. Algorithms 13(1):33–54, 1992 —— O(log n)/op on embedded planar graphs (separator sparsification).
- **Gray**, *Local Properties of Binary Images in Two Dimensions*, IEEE Trans. Computers C-20(5):551–561, 1971
  —— local (2×2) computability of Euler number; engineering presentation as bit-quads in Pratt's *Digital Image Processing*.
- **Gustedt**, *Efficient union-find for planar graphs and other sparse graph classes*, TCS 203(1):123–141, 1998
  —— linear-time union-find on planar graphs.

---

## 10. Reproduction

```
cd <仓库根>
dotnet run --project Source/TopologyLab -c Release                 # full: correctness + benchmarks
... append quick            # fewer iterations
... append bench            # benchmarks only
... append batchmax 5       # cap max batch size for batch-equivalence tests
... append dumpbox          # 5x5 box diagnostics (prints background ownership)
```

- `GridTopology.cs`: algorithm and **oracles** (brute-force full recompute, identity, partition checks)
- `Program.cs`: differential test driver, edge cases, benchmarks
- `README.md`: key design points and pitfalls
- Exit code: returns `1` on any failed criterion, suitable for CI.
