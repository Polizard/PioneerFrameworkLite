> [English Translation](#english-translation)

# 发射台总装：火箭地面建造 → 入轨设计

> 状态：已和用户逐段确认，等待用户 review。
> 日期：2026-08-18
> 定位：PFL 的“发射台总装”地面流程设计稿。旧“独立装配区 + 拖运平台”方案降级为未来可选，不再作为主线。

## 1. 目标

把火箭地面建造改成“发射台就是总装台”的流程：

- 发射台是多格建筑。
- 玩家在发射台打开装配界面，先做设计。
- 设计确认后，发射台中心生成一个“未完工火箭框架”。
- 玩家用原版建造菜单对框架施工。
- 施工完成代表火箭外壳和 Part 都造好了。
- 随后生成一张口袋地图，玩家进内部装修。
- 满足条件后点火，火箭入轨成为 SpaceEntity，口袋地图继续作为舱内地图。

PFL 只做机制层，自带一个调试用火箭模板。正式型号由 DMS:NF 提供。

## 2. 整体流程

1. 玩家点击发射台，打开装配界面。
2. 在装配界面里完成设计：
   - 选择火箭型号/模板；
   - 配置 Part（推进器、储罐、分级等）；
   - 配置载荷（类型 + 数量 + 安装位置，交互从简）；
   - 设定框架尺寸（当前正方形，如 3×3 / 5×5，后续开放自定义）。
3. 确认设计后，发射台中心区域生成“未完工火箭框架”。
4. 玩家用原版建造菜单施工这个大型 Building。
5. 施工到 100% 后，同一个 Building 切换为“已完工火箭”。
6. 生成口袋地图，初始已有船体轮廓，内部只有地板和舱门。
7. 玩家进入口袋地图，自己搬材料装修。
8. 满足发射条件后，可从外部 Gizmo 或内部控制台点火。
9. 火箭升空后，主地图火箭消失，发射台保留。
10. 入轨后生成/关联一个 SpaceEntity，并绑定这张口袋地图。

## 3. 发射台 / 总装台

发射台本身是多格建筑，但原版只允许中心 1 格放置运输舱/火箭。需要把可建造区域改成多格。

状态机：

- 空闲：可以开始新设计。
- 设计中：装配界面里编辑，未生成框架。
- 建造中：框架已生成，玩家施工。
- 已完工：火箭建成，口袋地图已生成，可以装修和发射。

可建造区域由发射台等级/大小决定。框架尺寸必须是正方形，并且是发射台可建造区域的子集。

建造中的框架可以拆除。拆除后回到空闲，设计作废，材料按原版拆除规则处理。已完工火箭也允许拆除，但可以设计成只回收部分材料。

## 4. 装配界面

首发不深入前端设计，界面功能可用即可。

界面大致包含：

- Part / 载荷配置区；
- 火箭框架预览区；
- 属性统计区；
- 确认/取消。

数据流：

- `RocketDesignSpec` 在装配界面里编辑。
- 确认后写入发射台 Comp，并生成框架。
- 框架施工时持有 spec。
- 施工完成后，口袋地图按 spec + 型号模板生成，spec 交给完工火箭。
- 发射时由 `SpaceLaunchService` 消费 spec。

首发校验规则：

- 框架尺寸是正方形，且在发射台支持范围内。
- 至少 1 个推进器。
- 至少 1 个储罐。
- 载荷数量不能超过对应安装位。
- 未确认设计前，发射台不能开始施工。

## 5. 未完工火箭框架

框架是一个大型 Building，挂 `CompUnfinishedRocket`。

- 框架不是“脚手架”，视觉贴近原版 Frame/建造中表现。
- 框架是一次性施工到 100%，不分成多个小块。
- 施工过程本身就代表 Part 被建造，不需要额外安装动作。
- 施工完成后，同一个 Building 切换为“已完工火箭”。

## 6. 口袋地图

### 6.1 尺寸

- 口袋地图尺寸按火箭型号预设。
- 当前暂定最大 250×250，不是最终固定值。
- 框架尺寸与口袋地图尺寸相互独立：框架只影响主地图施工占地，地图尺寸由型号模板决定。
- 后续开放玩家自定义长宽。

### 6.2 初始内容

- 完整船体轮廓（外墙）。
- 内部初始只有地板和舱门。
- Part 本体不在地图上出现。
- 船体轮廓由火箭型号/Part 配置生成，不由地面框架直接决定。

### 6.3 与火箭关联

- 口袋地图生成后，通过 `SpaceMapComp` 与完工火箭关联。
- 玩家可以从火箭 Gizmo 进入口袋地图。
- 发射时，地图内容全部随火箭入轨。

### 6.4 对接预留

口袋地图要为对接预留结构。目前确认三种对接情况：

1. Pawn 区 ↔ Pawn 区：主动方整张口袋地图完整复制进被动方口袋地图，对准对接口。
2. Pawn 区 ↔ 非 Pawn 区：对接后 Pawn 可以从生活区进入对方非 Pawn 区。
3. 非 Pawn 区 ↔ 非 Pawn 区：只记录连接关系，不要求地图实际拼接。

## 7. 发射条件

点火前必须满足：

1. 至少 1 个有人控制的控制台。
2. 房间封闭无缺口。有损伤但不影响封闭不算缺口。
3. 燃料足够。
4. 气体循环系统可选，没有也能发射，玩家可以靠宇航服。

点火入口：

- 外部：主地图火箭 Gizmo。
- 内部：控制台 Gizmo。

## 8. 燃料

- 燃料由 Part 储罐承载，Part 数据在 `RocketDesignSpec` 里。
- 地面加注：玩家把燃料搬到发射台，通过发射台 Gizmo 或原版加注逻辑写入 Part 储罐参数。
- 口袋地图内也可以有燃料相关 Building，但首发不要求。
- 保留口袋地图内流体/RimPipe 扩展点，当前不要求向口袋地图输送燃料。

## 9. 发射入轨

- 校验通过后，主地图火箭 Building 消失，发射台保留。
- 口袋地图内容随火箭入轨。
- 生成/关联一个 SpaceEntity，只挂一个 SpacePart。
- Part 参数来自 `RocketDesignSpec`。
- 入轨后，口袋地图继续作为舱内地图。

## 10. Part 与检修口

### 10.1 Part

- Part 不是地面 Building，也不在口袋地图上生成可视实体。
- 数据保存在 `RocketDesignSpec` 中。
- 框架施工代表 Part 被一起建造。

### 10.2 检修口

检修口是原版建筑菜单里的一个 Building。

- 玩家可以在口袋地图的 Pawn 区建造。
- 建好后可自定义它检修哪类 Part（推进器、储罐等）。
- 支持损坏、拆除、重建。
- Pawn 在检修口执行维护 Job，抽象维护对应类型的 Part。

首发维护效果可以很简单：恢复 Part 耐久，或只消耗材料/时间。

## 11. 载荷

- 载荷不是搬进口袋地图的货物，而是安装到火箭上的有效载荷。
- 在装配界面里配置：类型 + 数量 + 安装位置。
- 载荷数据保存在 `RocketDesignSpec`。
- 首发只做配置、保存、随火箭入轨。
- 不做载荷在地图上的实体表现，也不做部署/使用逻辑。

## 12. 存档

需要保存：

- `RocketDesignSpec`：型号、Part、载荷、框架尺寸、对接口、燃料。
- 发射台状态：空闲/设计中/建造中/已完工，当前关联建筑。
- 口袋地图：复用现有地图存档。
- 检修口：普通 Building 存档，并保存它检修哪类 Part。

兼容性目标：

- PFL 只带调试模板，不抢 DMS:NF 内容。
- 存档结构为未来多 Part、自定义地图尺寸、对接、载荷使用预留扩展点。

## 13. 未来扩展点

- 拖运平台。
- 自定义口袋地图长宽。
- 多 Part / 多格火箭。
- 对接（三种情况）。
- 载荷部署与使用。
- 燃料/流体/RimPipe 扩展。
- Part 损耗、故障、太空战损坏、检修口重建。
- 火箭回收 / 退役。

---

## English Translation

### Launchpad Final Assembly: Rocket Ground Construction → Orbit Entry Design

> Status: Confirmed section-by-section with the user, awaiting user review.
> Date: 2026-08-18
> Positioning: Design draft for PFL's "launchpad as final assembly pad" ground flow. The old "separate assembly bay + transporter platform" approach is downgraded to a future option and is no longer the main line.

#### 1. Goal

Change rocket ground construction to a "launchpad is the assembly pad" workflow:

- The launchpad is a multi-cell building.
- The player opens the assembly UI on the launchpad and completes the design first.
- After the design is confirmed, an "unfinished rocket frame" spawns at the center of the launchpad.
- The player constructs the frame using the vanilla build menu.
- Completing construction represents finishing both the rocket hull and all Parts.
- A pocket map is then generated, and the player enters the interior to furnish it.
- Once launch conditions are met, ignition launches the rocket into orbit as a `SpaceEntity`, and the pocket map continues serving as the interior cabin map.

PFL only implements the mechanics layer and ships a single debug rocket template. Production models are provided by DMS:NF.

#### 2. Overall Flow

1. The player clicks the launchpad and opens the assembly UI.
2. In the assembly UI, complete the design:
   - Select the rocket model/template;
   - Configure Parts (thrusters, propellant tanks, staging, etc.);
   - Configure payloads (type + count + mounting position, keeping interaction simple);
   - Set the frame size (currently square, e.g. 3×3 / 5×5; custom dimensions opened later).
3. After confirming the design, an "unfinished rocket frame" spawns in the center area of the launchpad.
4. The player constructs this large `Building` using the vanilla build menu.
5. At 100% construction, the same `Building` switches into a "finished rocket".
6. A pocket map is generated, initially containing the full hull outline, with only floors and airlocks/doors inside.
7. The player enters the pocket map and hauls materials to furnish it.
8. Once launch conditions are met, ignition can be triggered from either the exterior Gizmo or an interior console.
9. After liftoff, the rocket on the main map disappears and the launchpad remains.
10. On orbit entry, a `SpaceEntity` is created/linked and bound to this pocket map.

#### 3. Launchpad / Final Assembly Pad

The launchpad itself is a multi-cell building, but vanilla only allows placing a transport pod/rocket on the single center cell. The buildable area needs to be expanded to multiple cells.

State machine:

- Idle: Ready to start a new design.
- Designing: Editing in the assembly UI; no frame spawned yet.
- Building: Frame has spawned; player is constructing it.
- Completed: Rocket is built, pocket map is generated, ready for furnishing and launch.

The buildable area is determined by launchpad tier/size. The frame size must be square and a subset of the launchpad's buildable area.

A frame under construction can be deconstructed. Deconstructing returns the pad to Idle, discards the design, and handles materials per vanilla deconstruction rules. A completed rocket may also be deconstructed, optionally returning only partial materials.

#### 4. Assembly UI

The initial release will not invest deeply in frontend design; a functional UI is sufficient.

The UI roughly contains:

- Part / payload configuration area;
- Rocket frame preview area;
- Stat summary area;
- Confirm / Cancel.

Data flow:

- `RocketDesignSpec` is edited in the assembly UI.
- Upon confirmation, it is written to the launchpad Comp and the frame is spawned.
- While under construction, the frame holds the spec.
- When construction finishes, the pocket map is generated from the spec + model template, and the spec is handed to the completed rocket.
- At launch, `SpaceLaunchService` consumes the spec.

Initial validation rules:

- Frame size is square and within the launchpad's supported range.
- At least 1 thruster.
- At least 1 propellant tank.
- Payload count cannot exceed the corresponding mounting slots.
- Construction cannot begin on the launchpad before a design is confirmed.

#### 5. Unfinished Rocket Frame

The frame is a large `Building` with `CompUnfinishedRocket`.

- The frame is not "scaffolding"; its visuals stay close to vanilla Frame/under-construction presentation.
- The frame is constructed to 100% as a single unit, not split into multiple small pieces.
- The construction process itself represents building the Parts; no extra installation step is needed.
- When construction completes, the same `Building` switches into a "finished rocket".

#### 6. Pocket Map

##### 6.1 Size

- Pocket map size is preset by rocket model.
- Currently tentatively capped at 250×250 (not a final fixed value).
- Frame size and pocket map size are independent: frame size only affects the main-map construction footprint, while map size is determined by the model template.
- Player-customized width/height will be opened later.

##### 6.2 Initial Contents

- Full hull outline (outer walls).
- Interior initially contains only floors and airlocks/doors.
- Part objects themselves do not appear on the map.
- The hull outline is generated from the rocket model/Part configuration, not directly from the ground frame.

##### 6.3 Linking with the Rocket

- After the pocket map is generated, it is linked to the completed rocket via `SpaceMapComp`.
- The player can enter the pocket map from the rocket's Gizmo.
- At launch, all map contents go into orbit with the rocket.

##### 6.4 Docking Reservations

The pocket map must reserve structure for docking. Three docking cases are currently confirmed:

1. Pawn zone ↔ Pawn zone: The active side's entire pocket map is copied into the passive side's pocket map, aligned to the docking port.
2. Pawn zone ↔ non-Pawn zone: After docking, Pawns can enter the other side's non-Pawn zone from the living quarters.
3. Non-Pawn zone ↔ non-Pawn zone: Only the connection relationship is recorded; actual map stitching is not required.

#### 7. Launch Conditions

All of the following must be satisfied before ignition:

1. At least 1 manned console.
2. Rooms are sealed with no breaches. Damage that does not break sealing does not count as a breach.
3. Sufficient fuel.
4. Gas circulation/life-support system is optional; launching is still allowed without it, as Pawns can rely on spacesuits.

Ignition entry points:

- Exterior: Main-map rocket Gizmo.
- Interior: Console Gizmo.

#### 8. Fuel

- Fuel is carried by Part propellant tanks; Part data lives in `RocketDesignSpec`.
- Ground fueling: The player hauls fuel to the launchpad and writes it into the Part tank parameters via a launchpad Gizmo or vanilla refueling logic.
- Fuel-related `Building`s may also exist inside the pocket map, though not required for the initial release.
- Extension points for in-map fluid/RimPipe systems are preserved; piping fuel into the pocket map is not currently required.

#### 9. Launch and Orbit Entry

- After checks pass, the main-map rocket `Building` disappears and the launchpad remains.
- Pocket map contents go into orbit with the rocket.
- A `SpaceEntity` is created/linked with only a single `SpacePart`.
- Part parameters come from `RocketDesignSpec`.
- After orbit entry, the pocket map continues serving as the interior cabin map.

#### 10. Parts and Maintenance Hatches

##### 10.1 Parts

- Parts are not ground `Building`s and do not spawn as visible entities on the pocket map.
- Their data is stored in `RocketDesignSpec`.
- Constructing the frame represents constructing the Parts together.

##### 10.2 Maintenance Hatch

A maintenance hatch is a `Building` in the vanilla build menu.

- The player can build it in the Pawn zone of the pocket map.
- Once built, the player can customize which category of Part it services (thrusters, propellant tanks, etc.).
- Supports damage, deconstruction, and rebuilding.
- Pawns perform a maintenance Job at the hatch to abstractly maintain the corresponding Part type.

Initial maintenance effects can be simple: restoring Part durability, or just consuming materials/time.

#### 11. Payloads

- Payloads are not cargo hauled into the pocket map; they are payloads mounted onto the rocket.
- Configured in the assembly UI: type + count + mounting position.
- Payload data is stored in `RocketDesignSpec`.
- Initial release only handles configuration, saving, and carrying payloads into orbit.
- No physical payload representation on the map, and no deployment/use logic yet.

#### 12. Save/Load

Data that must be saved:

- `RocketDesignSpec`: model, Parts, payloads, frame size, docking ports, fuel.
- Launchpad state: Idle / Designing / Building / Completed, and currently linked building.
- Pocket map: reuse existing map saving.
- Maintenance hatch: standard `Building` save plus which Part category it services.

Compatibility goals:

- PFL ships only debug templates and does not claim DMS:NF content.
- The save structure reserves extension points for future multi-Part rockets, custom map dimensions, docking, and payload usage.

#### 13. Future Extension Points

- Transporter platform.
- Custom pocket map width and height.
- Multi-Part / multi-cell rockets.
- Docking (all three cases).
- Payload deployment and usage.
- Fuel / fluid / RimPipe extensions.
- Part wear, failures, space combat damage, and maintenance hatch rebuilding.
- Rocket recovery / decommissioning.
