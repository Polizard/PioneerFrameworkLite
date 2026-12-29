> [English Translation](#english-translation)

# 方格连通性实验室（TopologyLab）

> **要给别人看这份算法，请读 [`Algorithms-and-Derivations.md`](Algorithms-and-Derivations.md)**（独立可读：问题 → 推演 → 设计 → 实测 → 边界）。
> 本文是"怎么跑 + 设计要点 + 踩坑记录"。

脱离游戏的独立小程序：验证"在方格地图上拿掉/放上一格之后，图形断没断、断成几块"的
增量算法，并把四种做法放在同一份工作负载上比。

对应研究稿：`Source/PioneerFramework/DesignNotes/奥德赛飞船系统研究-20260924.md`（§14 评审 / §15 文献 / §16 本实验室结论）。
**不参与 mod 编译**：mod 只编译 `Source/PioneerFramework` 自己的 csproj。

## 跑法

```
dotnet run --project Source/TopologyLab -c Release                 # 完整（约 1~3 分钟）
... 追加 quick            # 迭代少一些，先看门道
... 追加 batchmax 5       # 限定批量等价测试的最大批量
... 追加 bench            # 只跑性能基准
... 追加 dumpbox          # 只跑 5×5 方框诊断（打印背景归属）
```

退出码：任何判据失败返回 1，可直接进 CI。

## 被验证的算法

要以 O(1) 判断"断没断"，靠三件事：

1. **绕数 = 连通块数 − 孔洞数**（平面图欧拉公式在方格上的离散形式）：`χ = w/4 = c − h`
   ⇒ 维护 `w` 与 `h` 就能 O(1) 得到 `c`。
2. **`w` 局部可算**：每个格点看周围 4 格，恰好 1 格 = 凸角 `+1`、恰好 3 格 = 凹角 `−1`、
   2 格对角 = `±2`（符号由连通性配对决定）。拿掉一格只改动它的 4 个角点。
3. **前景与背景必须互补配对**：`(4 邻域前景, 8 邻域背景)` 或反过来，混用会破坏 Jordan 定理。

由此得到的不对称解法（与文献一致）：

| 操作 | 便宜的一侧 | O(1) 得到的量 | 需要修复的一侧 |
|---|---|---|---|
| 拿掉一格 | 背景只会**合并**（并查集 O(α) 精确给 Δh） | `Δc = Δw/4 + Δh` | 前景（只在 `Δc > 0` 时） |
| 放上一格 | 前景只会**合并**（并查集 O(α) 精确给 Δc） | `Δh = Δc − Δw/4` | 背景（可推迟/合并到批末） |

## 四种做法（同一负载对比）

| 变体 | 说明 |
|---|---|
| 全量重算 | 暴力基准，也是**正确性权威** |
| 脏标记 + 局部 BFS | 同样工作，但**关掉 O(1) 检测**（`AlwaysRepair = true`）⇒ 每次都要 flood |
| 增量（带检测） | 上面的算法，只有计数真变了才修复 |
| 批量 | 一批多格只做**一轮**修复（而不是每格一轮） |

## 判据（每步都对拍，不是抽样）

- 计数：`c`、`h` 与暴力全量一致
- 恒等式：`w % 4 == 0` 且 `w/4 == c − h`
- **分区**：同根 ⇔ 同暴力分量（前景与背景各查一遍）
- 批量 ≡ 逐格：终态完全一致
- 边界用例：空/满/1×1/对角相碰（两种配对给不同答案）/空心方框/破角补角/一字长条断开接回/细环断口/洞中有岛
- 内部对账：`CompactAll` 重建后孔洞数必须等于维护值（不符即抛）

## 踩过的坑（留着当教材）

1. **坐标两套混用**：内部坐标 `(x,y)` 与 padded 索引 `i=(y+1)*Size+(x+1)`。
   在 `Add` 里用内部坐标算背景邻居、却当成 padded 索引用 ⇒ 修复播种到错位的格子、
   覆盖不全 ⇒ 分区错。**归零靠的是一次"事后暴力对照"的诊断输出，不是推理。**
2. **把 `List<int>` 当定长数组用**（`list[k++] = v`）：Count 为 0 时抛异常；更坏的是
   上一步残留的 Count 让它"有时候不抛"，于是错得静悄悄。
3. **并查集不支持删除节点**：格子会被反复拿走/放回。曾让"被拿走的格子"继续当根，
   放回时把它的旧孩子一并并进别人的分量 ⇒ 错合并。
   **正解：每次"放上一格"给一个全新节点，永不复用**，节点池靠 `CompactAll` 回收。
4. **批量删除的修复闸门不能看净值**：一批里可能既有"拿掉孤块"（`Δc = −1`）又有
   "切断链条"（`Δc = +1`），净值为 0，但断裂确实发生了 ⇒ 必须按**正的部分之和**决定是否修复。
5. **我自己的断言写错了**：曾断言"拿掉一格不可能减少块数"——错的，被拿掉的格子本身
   就是孤块时 `c` 会减少 1（合法范围 `[−1, +3]`）。
6. **`Find` 成环会死循环**，比报错难查得多 ⇒ 加了 `GuardFind` 环检测。

## 结论（跑出来的数字见运行输出）

- 单格增删：增量版与"关掉检测"版是**同一份工作负载**，差距就是 O(1) 检测省下的 flood；
  最坏情况（细环断口，两端都是大块）单独统计。
- 批量：一批 N 格只做一轮修复，对比"逐格 N 轮"。
- 恒等式与分区在全部随机对拍里成立 ⇒ **"绕数 + 双图并查集"这条路是可行的**；
  按 §15 的文献，删除方向的 O(1) 摊还是可达的（Łącki–Sankowski STACS 2015），
  完全动态的 O(1) 不可能（Pătraşcu–Demaine 2004，平面图同样成立）。

---

## English Translation

# Grid Connectivity Lab (TopologyLab)

> **To share this algorithm with others, read [`Algorithms-and-Derivations.md`](Algorithms-and-Derivations.md)** (standalone readable: problem → derivation → design → benchmarks → boundaries).
> This document covers "how to run + key design points + pitfalls encountered".

A standalone utility outside the game that verifies the incremental algorithm for "after removing/adding a cell on a grid map, did the shape split and into how many pieces", comparing four approaches on the same workload.

Corresponding research note: `Source/PioneerFramework/DesignNotes/奥德赛飞船系统研究-20260924.md` (§14 review / §15 literature / §16 conclusions from this lab).
**Excluded from mod compilation**: the mod compiles only `Source/PioneerFramework`'s own csproj.

## How to Run

```
dotnet run --project Source/TopologyLab -c Release                 # full (approx. 1~3 min)
... append quick            # fewer iterations for a quick look
... append batchmax 5       # cap max batch size for batch-equivalence tests
... append bench            # run performance benchmarks only
... append dumpbox          # run 5x5 box diagnostics only (prints background ownership)
```

Exit code: returns `1` on any failed criterion, suitable for CI.

## Algorithm Under Test

Determining "did it split?" in O(1) relies on three facts:

1. **Winding number = components − holes** (discrete planar-graph Euler formula on a grid): `χ = w/4 = c − h`
   ⇒ maintaining `w` and `h` yields `c` in O(1).
2. **`w` is locally computable**: each grid vertex inspects its 4 surrounding cells: exactly 1 filled = convex corner `+1`, exactly 3 = concave corner `−1`, 2 diagonal = `±2` (sign set by connectivity pairing). Removing a cell changes only its 4 corners.
3. **Foreground and background must use complementary pairing**: `(4-neighbor foreground, 8-neighbor background)` or vice versa; mixing breaks the Jordan curve theorem.

This gives the asymmetric solution (matching the literature):

| Operation | Cheap Side | O(1) Derived Quantity | Side Requiring Repair |
| --- | --- | --- | --- |
| Remove a cell | Background only **merges** (union-find gives exact `Δh` in O(α)) | `Δc = Δw/4 + Δh` | Foreground (only when `Δc > 0`) |
| Add a cell | Foreground only **merges** (union-find gives exact `Δc` in O(α)) | `Δh = Δc − Δw/4` | Background (deferrable/batched to end of batch) |

## Four Variants (Compared on the Same Workload)

| Variant | Description |
| --- | --- |
| Full recompute | Brute-force baseline and **correctness oracle** |
| Dirty flag + local BFS | Same workload with **O(1) detection turned off** (`AlwaysRepair = true`) ⇒ floods every time |
| Incremental (with detection) | The algorithm above; repairs only when the count actually changes |
| Batched | Runs **one** repair pass per batch of multiple cells (instead of one per cell) |

## Verification Criteria (Checked Every Step, Not Sampled)

- Counts: `c` and `h` match brute-force full recompute
- Identity: `w % 4 == 0` and `w/4 == c − h`
- **Partition**: same root ⇔ same brute-force component (checked separately for foreground and background)
- Batch ≡ single-cell: final state matches identically
- Edge cases: empty / full / 1×1 / diagonal touch (two pairings give different answers) / hollow box / broken & patched corner / severed & reconnected bar / thin-ring break / island inside a hole
- Internal reconciliation: hole count after `CompactAll` rebuild must equal the maintained value (throws on mismatch)

## Pitfalls Encountered (Kept as Lessons)

1. **Mixing two coordinate systems**: inner coordinates `(x,y)` vs padded index `i=(y+1)*Size+(x+1)`.
   In `Add`, background neighbors were computed in inner coordinates but used as padded indices ⇒ repair seeded shifted cells with incomplete coverage ⇒ wrong partition. **Root cause was found via a one-off post-step brute-force diff printout, not deduction.**
2. **Using `List<int>` as a fixed-length array** (`list[k++] = v`): throws when `Count` is 0; worse, stale `Count` from a prior step made it "sometimes not throw", failing silently.
3. **Union-find does not support node deletion**: cells are repeatedly removed and re-added. Letting a removed cell stay as a root caused re-adding it to merge its old children into someone else's component ⇒ erroneous merge.
   **Fix: allocate a brand-new node on every "add cell", never reusing old ones**, reclaiming the node pool via `CompactAll`.
4. **Batch-remove repair gate cannot inspect net delta**: a batch may both remove an isolated cell (`Δc = −1`) and sever a chain (`Δc = +1`), netting to 0 even though a split occurred ⇒ must gate repair on the **sum of positive parts**.
5. **Buggy assertion**: once asserted "removing a cell cannot decrease component count"—false, removing an isolated cell reduces `c` by 1 (valid range `[−1, +3]`).
6. **Cycle in `Find` causes an infinite loop**, harder to diagnose than an exception ⇒ added `GuardFind` cycle detection.

## Conclusions (See Run Output for Numbers)

- Single-cell add/remove: incremental vs "detection off" run the **same workload**, so the gap is precisely the floods saved by O(1) detection; worst case (severing a thin ring between two large halves) is measured separately.
- Batch: N cells take a single repair pass vs N per-cell passes.
- Identity and partition held across all random differential checks ⇒ **"winding number + dual union-find" is viable**; per the §15 literature, decremental O(1) amortized is achievable (Łącki–Sankowski STACS 2015), while fully dynamic O(1) is impossible (Pătraşcu–Demaine 2004, which holds for planar graphs as well).
