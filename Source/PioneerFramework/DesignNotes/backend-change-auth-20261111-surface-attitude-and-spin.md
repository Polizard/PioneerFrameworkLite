> [English Translation](#english-translation)

# 后端变更授权 — 曲面姿态与自转（2026-11-11）

## 授权

- **授权人**：用户（后端负责人）
- **授权方式**：会话内直接指令，分三次递进
  - 22:3x「我们也换成新的吧」→ 太阳系四体迁到 `existing.circular.v2`
  - 22:4x「我给予你授权」→ 动 `Gameplay/Launch/**`（`UsesProviderPose`）
  - 22:5x「我给予你授权，这三点都做了」→ 本授权件 + 倾斜自转轴探针 + 月球真潮汐锁定
- **本文件性质**：按用户明确指令由 DSH 落盘，用于满足 `【NOSTEPANYMORE】` 锁的「授权件」要求。
  内容是对上述用户指令的记录，**不是 AI 自行授予**；没有这份记录前，锁照旧生效。

## 变更范围

| 文件 | 变更 | 类型 |
|---|---|---|
| `Source/PioneerFramework/Gameplay/Launch/GetSurfaceState.Pose.cs` | `UsesProviderPose` 去掉「排除既有星历桥」的半个条件 | 后端 |
| `Source/PioneerFramework/Gameplay/Launch/GetSurfaceState.cs` | 仅 `RotationOmega` 的文档注释（说明标量口径与倾斜轴禁区） | 后端（注释） |
| `1.7/Defs/CelestialBodies/CelestialBodies_SolarSystem.xml` | 四体由 v1 烘焙载荷改可读 `<motion>`；月球改真潮汐锁定 | 内容 |
| `Source/PioneerFramework.Tests/CelestialSurfaceRotationTests.cs` | 新增：倾斜轴经纬度不变量 + Y 轴共转等价回归 | 测试 |
| `Source/PioneerFramework.Tests/CelestialDefaultContentTests.cs` | 新增：月球同步目标解析到 Earth、载荷 v2、日长 317900 | 测试 |
| `Source/PioneerFramework.Tests/PFViewPhysicalBodiesTests.cs`、`PlanetaryFrameSourceTests.cs` | XML 载入器兼容 `<motion>`（原读 payload） | 测试 |
| `tools/tests/test_celestial_payload.py` | 断言迁到新授权形态（原用例在零 payload 后会假绿） | 工具测试 |

## 前提变化（写清「变在哪」）

旧代码把既有星历桥排除在「提供方姿态」之外，注释写明理由是**保持 Y 轴标量算式**：
桥当时只给 `dayLengthTicks` 一个标量，没有姿态。

`existing.circular.v2` 落地后，桥自己产出权威自转（轴、相位、逆行、同步目标），
`CelestialMotionState` 的 `Orientation` 与 `AngularVelocity` 对桥同样完整 ⇒ 排除的前提消失。

对轴=+Y、相位 0 的既有内容，两条路**代数等价**：
`Cross(ω, p)`（ω=(0,−ω,0)）= `ω·(−p_z, 0, p_x)` = `SurfaceFrame.SurfaceVelocity(p, ω)`。

## 判据

- **探针先自证**（旧代码 vs 新代码，同一组用例）：
  - 旧代码：`TiltedSpinKeepsFixedSurfacePointLatLonInvariant` **2/2 失败**（30° 与 90° 倾斜轴都把经纬度算漂）
  - 新代码：3/3 通过（含 Y 轴共转等价回归）
- 全量：`PioneerFramework.Tests` **1855/1855**；`Pure.Tests` **1056/1056**；Python 工具 **28/28**；`check-def-fields.ps1` clean
- 月球：内容侧断言 `moon.InitializationReferences["frameOrigin"] == earth.Id`、
  载荷 `UsesAuthoritativeRotation == true`、`SynchronousTargetReference == "frameOrigin"`、`DayLengthTicks == 317900`

## 回退

| 层 | 动作 |
|---|---|
| 后端 | `GetSurfaceState.Pose.cs` 把条件改回 `... && runtime.Physics is not ExistingCelestialEphemerisBridge`（单行） |
| 内容 | 从 `_backups/20261111-2155-pre-pull-master-2799E8F8/1.7/Defs/CelestialBodies/CelestialBodies_SolarSystem.xml` 取回旧文件 |
| 测试 | 删除 `CelestialSurfaceRotationTests.cs`，还原两条断言与两个载入器 |

## 遗留（未在本授权内）

1. 倾斜轴目前只有**合成探针**，没有内容级反例；真要 author 倾斜轴天体，还需要游戏内冒烟。
2. `RotationOmega` 保留为标量口径 + 无运行时兜底；倾斜轴天体不得拿它当速率模长。
3. 交付 DLL 未重建（`1.7/Assemblies/PioneerFrameworkLite.dll` 在合并里仍是 UU）。

---

## English Translation

# Backend Change Authorization — Surface Attitude and Rotation (2026-11-11)

## Authorization

- **Authorizer**: User (Backend Lead)
- **Method**: Direct in-session instructions, escalated in three steps
  - 22:3x "Let's switch to the new one too" → migrate the four Solar System bodies to `existing.circular.v2`
  - 22:4x "I give you authorization" → modify `Gameplay/Launch/**` (`UsesProviderPose`)
  - 22:5x "I give you authorization, do all three" → this authorization record + tilted spin-axis probe + true tidal locking for the Moon
- **Nature of this document**: Written to disk by DSH per explicit user instruction to satisfy the "authorization record" requirement of the `【NOSTEPANYMORE】` lock.
  The content records the user instructions above and is **not self-granted by AI**; without this record, the lock remains in effect.

## Scope of Changes

| File | Change | Type |
|---|---|---|
| `Source/PioneerFramework/Gameplay/Launch/GetSurfaceState.Pose.cs` | Removed the half-condition excluding the existing ephemeris bridge from `UsesProviderPose` | Backend |
| `Source/PioneerFramework/Gameplay/Launch/GetSurfaceState.cs` | Doc comment only on `RotationOmega` (explaining scalar convention and tilted-axis prohibition) | Backend (comment) |
| `1.7/Defs/CelestialBodies/CelestialBodies_SolarSystem.xml` | Migrated four bodies from v1 baked payload to readable `<motion>`; switched the Moon to true tidal locking | Content |
| `Source/PioneerFramework.Tests/CelestialSurfaceRotationTests.cs` | Added: tilted-axis lat/lon invariant + Y-axis corotation equivalence regression | Tests |
| `Source/PioneerFramework.Tests/CelestialDefaultContentTests.cs` | Added: Moon synchronous target resolves to Earth, payload v2, day length 317900 | Tests |
| `Source/PioneerFramework.Tests/PFViewPhysicalBodiesTests.cs`, `PlanetaryFrameSourceTests.cs` | XML loader supports `<motion>` (previously read payload) | Tests |
| `tools/tests/test_celestial_payload.py` | Migrated assertions to the new authorized form (original case would false-green after zero payload) | Tool tests |

## Premise Change (Clearly Stating "What Changed")

The old code excluded the existing ephemeris bridge from "provider pose", with a comment stating the reason was to **preserve the Y-axis scalar formula**:
at the time, the bridge only supplied a single scalar `dayLengthTicks`, with no attitude.

After `existing.circular.v2` landed, the bridge itself produces authoritative rotation (axis, phase, retrograde, synchronous target),
so `CelestialMotionState`'s `Orientation` and `AngularVelocity` are equally complete for the bridge ⇒ the premise for exclusion no longer holds.

For existing content with axis = +Y and phase 0, the two paths are **algebraically equivalent**:
`Cross(ω, p)` (ω=(0,−ω,0)) = `ω·(−p_z, 0, p_x)` = `SurfaceFrame.SurfaceVelocity(p, ω)`.

## Criteria

- **Probe self-proven first** (old code vs new code, same test set):
  - Old code: `TiltedSpinKeepsFixedSurfacePointLatLonInvariant` **2/2 failed** (both 30° and 90° tilted axes caused lat/lon drift)
  - New code: 3/3 passed (including Y-axis corotation equivalence regression)
- Full suite: `PioneerFramework.Tests` **1855/1855**; `Pure.Tests` **1056/1056**; Python tools **28/28**; `check-def-fields.ps1` clean
- Moon: content-side assertions `moon.InitializationReferences["frameOrigin"] == earth.Id`,
  payload `UsesAuthoritativeRotation == true`, `SynchronousTargetReference == "frameOrigin"`, `DayLengthTicks == 317900`

## Rollback

| Layer | Action |
|---|---|
| Backend | In `GetSurfaceState.Pose.cs`, revert the condition to `... && runtime.Physics is not ExistingCelestialEphemerisBridge` (single line) |
| Content | Restore old file from `_backups/20261111-2155-pre-pull-master-2799E8F8/1.7/Defs/CelestialBodies/CelestialBodies_SolarSystem.xml` |
| Tests | Delete `CelestialSurfaceRotationTests.cs`, revert the two assertions and two loaders |

## Open / Remaining (Not Under This Authorization)

1. Tilted spin axes currently only have **synthetic probes** and no content-level counterexample; authoring a real tilted-axis body still requires an in-game smoke test.
2. `RotationOmega` is retained as a scalar convention + no-runtime fallback; tilted-axis bodies must not use it as a speed magnitude.
3. The deliverable DLL has not been rebuilt (`1.7/Assemblies/PioneerFrameworkLite.dll` is still UU in the merge).
