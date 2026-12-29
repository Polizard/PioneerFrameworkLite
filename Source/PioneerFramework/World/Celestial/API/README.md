> [English Translation](#english-translation)

# 通用天体框架公开契约

契约状态为 2026-11-05 本地地图生成版。框架存档格式 v4（v1/v2/v3 存档明确拒绝，需新建世界）；默认解析提供者检查点载荷 v2；运动协议仍为 `PhysicsContractVersion(1,0)`。本文是可交付的正文，`Docs/CelestialFrameworkAPI.md` 由本文件复制生成。

## 范围与入口

XML 定义天然天体参数及显式 comp 能力。一个 Def 可以产生固定天体或同类的多个实例，允许运行中创建。框架负责身份、生命周期、地表、殖民地地图、现有环境和呈现描述；运动由 `ICelestialPhysicsBridge` 提供。环世界等巨构继续由独立框架负责，本轮不增加环境机制。

扩展通过 `CelestialWorldServices.TryGetCurrent()` 获取当前世界的服务。其 `Query` 为 `ICelestialQueryService`，`Bodies` 为 `ICelestialBodyService`。服务对象固定绑定原世界；读档或切换游戏后应重新获取。业务扩展不调用 `CelestialRuntime.Advance`、协调器或内部创建管线。

| 身份或版本 | 含义 |
| --- | --- |
| `CelestialInstanceId` | 本世界内的稳定实例身份，移除后保留占用历史 |
| DefName / `DefinitionId` | 模板来源，可供多个实例共享 |
| 兼容 handle | 现有业务的数值适配，不替代实例 ID |
| `WorldSessionId` | 当前运行会话；读档后变化 |
| Catalog revision | 创建、移除等业务请求的投递前置条件 |
| Descriptor revision | 指定实例描述的版本；命令的 `ExpectedRevision` 使用它 |
| `PhysicsSampleStamp` | 已提交的 clock/state/topology/time/frame 共同边界 |

延迟回调重新验证会话、实例身份和相应修订。读取 Catalog、回执或 Sample 不推进模拟。Blocked 实例可查询诊断，但不暴露有效业务能力。

## XML 与参数

可复用的荒芜、温带、温室、冰封、气态巨行星和冰巨行星模板见 [通用行星种类](PlanetKinds.md)。这些模板不改变默认地月系。

查看 [独立样例](../../../../../Examples/CelestialCompSample/README.md) 和 `1.7/Defs/CelestialBodies/CelestialBodies_SolarSystem.xml`。

```xml
<li Class="PioneerFramework.Celestial.CompProperties_SphericalBody">
  <key>shape</key>
  <radiusMeters><min>250000</min><max>650000</max></radiusMeters>
</li>
```

固定值用 `<value>`；范围同时提供 `<min>` 和 `<max>`，上下界均包含。混用、缺边界、倒置和非法数值提前拒绝。生成种子、稳定生成路径、组件 key 和参数名决定采样。实例保存解析后的配置，恢复时不重采样 XML。key 必须唯一且发行后保持稳定。XML 继承要替换整个组件列表时使用 `Inherit="False"`。

category/tags 是元数据。几何、运动、surface、biomes、map.generation、大气、光源、现有环境和 visual.* 均通过组件明确提供。已注册的 capability 名称必须由对应接口实现；扩展应在首次世界初始化前使用 `CelestialCapabilityRegistry.Global.Register` 注册自身接口。未注册的扩展名称仅参与依赖图匹配。

系统条目支持固定/范围 count、父条目，以及 Global/Parent/Self/Siblings 初始化引用范围。多个候选需指定 index。`rootSurfaceEntry` 必须唯一选出带 surface 能力的主地表。动态创建传入 `CelestialCreateRequest` 或 `CelestialCreateBatchRequest`，内容均为数据；框架内部解析模板与工厂。`ParameterOverrides` 为纯数据列表，每项使用 CompKey、ParameterKey 和 Value 或 Min/Max 覆盖数值参数，仍通过原确定性采样器。整数参数要求 int32 整数边界；重复、无效形式与未消费的拼错参数拒绝。保存解析结果，不重新应用覆盖。

## 动态创建、代次与重试

```csharp
var services = CelestialWorldServices.TryGetCurrent();
if (services == null) return;
var query = services.Query;
var opened = services.Bodies.OpenEpoch(query.WorldSessionId);
if (!opened.Success) return;
long epoch = opened.Value;
// parent/light 由调用者明确选择。完整可编译用例见 SampleCreation.cs。
var operation = SampleCreation.CreateProbe("create-probe-1", epoch, parent, light);
// 保存 operation.OperationId，轮询 Bodies.GetOperation；Applied 后使用 InstanceIds。
```

`CelestialOperationScope` 用原始请求名与 epoch 生成 `QualifiedOperationId`。创建之外的 `CelestialOperationContext` 可通过 `scope.ToContext()` 生成；命令使用 `scope.QualifiedOperationId` 并填写目标描述修订。同一开放代次、同一 ID、同一逻辑内容返回原回执，不同内容返回 `OperationConflict`。会话和投递修订用于合法性检查，不加入逻辑 hash；创建 hash 排除本地化 label，包含解析配置、故障策略、父关系和初始化引用。

| 每世界限制 | 值 |
| --- | --- |
| 同时开放代次 | 8（初始包含 epoch 0） |
| 每代次回执总数 | 4096，pending 与终态合计预留 |
| 每代次 pending | 256 |

业务方在任务组完成且没有 pending 后显式调用 `CloseEpoch(session, epoch)`。关闭会回收终态请求详情并保留高水位；旧请求返回 `OperationExpired`，读档后同样拒绝。**不能把过期的旧动作换成新代次自动重放。** 新代次仅用于用户或业务明确发起的新动作。代次用尽时先完成 pending，再关闭已完成代次；框架不静默淘汰开放代次。

长期组件在 Ready 后必须通过 `Context.SubmitNewAction(actionEpoch, command)` 明确指定新动作的开放代次；原始 command.OperationId 在该调用中保持未限定形式。业务方显式 OpenEpoch，并把作用域交给组件；关闭前 pending 检查仍生效。未限定的默认 Submit 只在 Registering 的创建通知阶段使用创建代次，Ready 后返回 OperationScopeRequired。因此关闭成功创建事务不影响后续显式新动作。旧动作查询/重试仍使用原完整 ID 与原代次，不自动换代。可编译用法见样例 SampleCreation.SubmitComponentAction。

不确定提交先按原 ID 查询或重交，保持内容一致。提供者短暂不可用时，创建/移除保留 Pending，在安全边界查询并重试同一个物理请求。已接受但响应丢失不会重复卸载资源。被阻碍的移除先重新检查地图、引用等条件，再继续。`DiscardFailedCreation` 只回收已标识的创建失败重对象；仍有成员关系、根身份或外部资源的实例受保护，ID/handle 不复用。

## 生命周期与组件

注册工厂、配置 codec 和状态 codec 到 `CelestialBuiltinCompRegistry.Global`；首次世界初始化后封表。工厂必须使用传入的不可变解析配置，并创建符合描述的能力接口。配置编码只在解析/恢复时冻结，按字段生成新的配置版本；运行状态在显式检查点采集，不要求扩展实现 dirty 标记。

内置组件只有一张登记表：`CelestialBuiltinComps`（API 纯表）是 handler、解析配置类型、最高配置版本与能力契约的唯一来源。能力注册表、`CompProperties.Create` 的类型校验以及 `CelestialBuiltinCompRegistry` 的 handler/版本集都从该表派生，不再分别维护三处清单。新增内置 comp = 加一行表，并在 `CelestialBuiltinCompRegistry` 的 decode/factory switch 补齐同一 handler；漏登会在 `Create()` 显式抛错，并由 `CelestialBuiltinCompTableTests` 锁死表/注册表/能力契约的集合一致性，不会静默退化成读档 MissingHandler。扩展组件仍按上段自行注册工厂与 codec，不进入内置表。

| 阶段 | 约定 |
| --- | --- |
| `OnInitialized` | 仅新建初始化业务状态 |
| 状态恢复 → `OnAttached` | 恢复先解码状态，再绑定上下文及资源；AttachReason 为 Restored |
| `OnReady` | 新建物理注册确认后运行，恢复不重放 |
| `OnRestored` | 原生对象、物理检查点与上下文绑定完成后通知一次 |
| `Advance` | 已提交区间，按显式 Scheduled 间隔调度 |
| `Handle` | 明确事件；EventsOnly 不进入时间调度队列 |
| `CaptureState` | 捕获当前业务状态，保存失败保留原始记录与诊断 |
| `CanRemove` / `OnRelease` | 检查阻碍并释放独占资源；Release 最多执行一次，抛错也解除上下文 |

依赖图使用 provides/requires 与 before/after，独占槽防止冲突。默认 `failurePolicy=BlockBody`。显式 `DisableOptional` 仅允许安全的非关键依赖闭包停用；触及 geometry、physics.binding、surface 或默认关键依赖时阻断整颗天体。停用策略、故障诊断及原始载荷持久化；恢复不会重新激活已停用组件。缺失处理器或提供者造成的恢复挂起单独保存原生命周期，补回模块后可恢复；业务故障产生的 Blocked 保持原诊断。已明确停用的组件仅从活动排序图中移除相关排序边，完整原 descriptor 保留，拼错的未知排序目标继续拒绝。保存中的待补偿创建由独立控制记录恢复原注销请求，不激活失败组件。

## 共同边界与执行顺序

| 容器 | 职责及顺序 |
| --- | --- |
| Catalog | 实例身份与已发布描述；稳定 handle 顺序缓存 |
| Operations | 创建/移除/地表/地图幂等回执；按 ID 查询，不承诺跨类别 FIFO |
| References | 外部资源引用及会话释放凭据；按实例索引 |
| Commands | 组件副作用命令；pending 队列明确 FIFO |

宿主推进：捕获输入版本 → 锁外 Prepare 物理与参与者 → 版本复核 → 共同 Commit（或整体 Abort）→ 同步创建/移除 → 锁外 FIFO 命令 → 锁外组件调度/事件 → 原生工作队列。命令和调度器在短锁内选择、校验及发布结果，Execute/Advance/Handle 在锁外运行；组件顺序来自已解析的依赖图，没有跨类别请求的统一 FIFO 保证。回调中新投递的命令留待下次边界。保存只在无 prepared interval、无执行中回调、无 queued/running 原生工作的安全边界捕获，编码和压缩在发布锁外执行。

Prepare 期间查询读取旧的已提交描述、能力成员与版本；提交后回调读取回调开始时的已提交视图。此两阶段 CanRemove 返回 HostWorkPending blocker，避免执行实时资源与组件预检；真正 Remove 仍会重新校验。回调阶段拒绝创建、移除、关闭代次、保存和再次推进，允许命令及事件排队。能力对象引用不代表可跨线程修改组件内部状态。

原生建层/建图只在绑定的宿主线程执行；工作线程请求返回 Pending，宿主 GameComponentUpdate 或推进结束后泵送，暂停期间也能处理。宿主所有权仅在游戏生命周期入口显式交接，任意线程调用内部 Advance 不能重绑。作业重新验证会话、实例、描述修订及当前原生资源；不同请求 ID 排队到同一目标时复用已成功的层/地图，分别保留幂等回执。业务 facade 可排入请求；扩展不得在 worker 中直接操作 Verse/Unity 对象。工厂、生命周期附着与 CaptureState 仍需快速且有界，不能阻塞等待宿主可变服务。

## 运动、预测与诊断

`ICelestialPhysicsBridge` 提供 Prepare/Commit/Abort、查询和检查点。所有向量来自 Stamp.ReferenceFrameId 的统一惯性参考系；姿态从固连系旋入该系。坐标和半径用米、速度 m/s、GM m³/s²；当前兼容模型一个物理 tick 对应一秒。连接验证 ProviderId、契约版本、session、时间与 topology，不能混用不同来源的状态。

Provider diagnostics 公开 Ready/Unavailable/Restoring/Faulted 和结构化 Errors。Unavailable/Restoring 阻止新推进，保留已有描述用于诊断；Faulted/一致性错误阻止推进。公开 Sample 只返回提供者允许的已提交/呈现采样。

可选 `ICelestialPhysicsForecastProvider` 返回独立预测，带 `BasedOn` 和 `Source`（ProviderId、ContractVersion、PredictionSchemaVersion=1）。规划器验证来源与依据版本，预测不能提交时间、消费燃料或替代业务权威状态。缺失时返回 ForecastUnavailable。默认 `PFL.ExistingEphemeris` / `existing.circular.v1` 复用既有解析公式，保留现有父系组合。

可选 `ICelestialPhysicsRetention` 接收终态 token 和已关闭代次确认。默认适配器回收内部记录并持久化过期高水位。扩展提供者未实现时，框架仍拒绝旧请求；提供者自行管理内部保留成本。清理失败保留诊断，不改变已经提交的物理结果。

错误以可扩展稳定 Code 为身份，Category 和 RetryDisposition 表达类别及重试条件；扩展自定义 Code 可用 CategoryOverride/RetryOverride 明确语义。`LocalizationKey` 返回稳定类别键，内建六类均有中英文本，调用方以 Code 作为第一个格式参数（例如 error.LocalizationKey.Translate(error.Code)）。Detail 供诊断，不从文案猜测错误性质。

| 常见 Code | 动作 |
| --- | --- |
| ProviderUnavailable / ProviderRestoring | 等待提供者就绪，保留原请求 ID |
| RevisionConflict / PublicationConflict | 获取当前边界，检查动作仍有效后重试原逻辑请求 |
| StaleSession | 重新获取服务；重新核对原任务和当前回执 |
| OperationExpired | 旧代次永久过期，不自动重放 |
| EpochHasPendingOperations | 完成或明确终结 pending 后关闭 |
| EpochReceiptLimitReached / EpochLimitReached | 手动关闭完成的代次或拆分新的明确任务 |
| NativePatchMissing / NativeContractMissing | 当前游戏签名或必需 hook 不匹配，阻止相关初始化 |
| HandlerMissing / UnsupportedStateVersion / UnsupportedStatePayload | 保留未知原始载荷，启用匹配模块；版本错误和载荷错误按各 codec 的 Code 区分 |

## 地表、地图与原生边界

主地表绑定 Scenario 明确的 surfaceLayer 字段及原生根层调用；按 WorldGrid/Game/World 精确定位生成会话。额外 Scenario 部件复用根 Def 不能取得根身份。地表构造头在原生 InitializeLayer 和世界绘制层构造前可用；恢复先读取头，再进入原生层恢复。必需 Harmony 目标和实际安装结果均预检，失败明确报告，保留原始生成异常。

Creation 在创建流程生成；OnDemand 需显式 RequestSurface。地图另经 RequestMap 的 Inspect/Settle/Land/Generate 行为请求。地址包含实例、层、tile 及可选 MapParent 身份。同一 Def 的多实例、多地图独立保存。查询与 Inspect 不触发生成。新建地图从有效的 ICelestialMapGenerationCapability 获取冻结的 LocalMapGenerationSpec，排队执行前和完成时再次核对能力和原生层对象身份，停用组件的历史配置不能授权新生成。已知对象缺失/替换返回身份错误；仅明确退役允许新的明确请求创建替代对象。地图、WorldObject、飞船、运输、巨构与扩展引用会阻止框架移除，主地表不能移除。天然配方、用途配方、原生候选、扩展注册和地图失败诊断见 [本地地图生成 API](../../../MapGeneration/API/README.md)。

地图生成失败会回收半成品：原生在内容与收尾之前已把 Map 注册进 `Game.Maps`，失败结算先 best-effort 移除本次会话注册的那张 Map（不触碰其他地图），再把失败写入站点记录。因此站点保留 `Failure` 与失败 Generation 而 `MapId` 为空，父对象保留，同地址后续请求继续以 `MapGenerationIncomplete` 拒绝，保存重载后仍为失败身份。移除失败不掩盖原始异常：清理诊断追加在原始失败之后，记录保留当时已知的 `MapId`。

保存入口在 SafeSaver 接触目标文件前完成一次捕获：恢复态、未收敛的宿主作业（prepared interval、执行中回调、queued/running 原生工作）、地图或地表身份不一致与文档校验失败都在该前缀直接拒绝保存并提示首个错误 Code（`RuntimeUnavailable`/`RestorePending`/`HostWorkPending`/`MapIdentityMismatch`/`SurfaceIdentityMismatch`/`InvalidSaveDocument`/`CheckpointCaptureFailed` 等）；捕获成功才继续写档，同一次捕获的文档由随后 ExposeData 消费一次后立即清空，非 SaveGame 路径仍回退现场捕获。v4 编码、Brotli 分块框架与 Scribe 键名均未改变。

地形数值语义有独立版本锚：`CelestialPlanetTerrain.AlgorithmVersion` 唯一决定 Sample/SelectBiome/SurfaceMoisture/SelectOceanTiles/Field 的语义。场种类由 `terrain.fieldKind` 冻结在配置里（省略 = `Waves`，显式 `Rock` 才会写入 payload；旧 payload 缺字段读回 Waves ⇒ 既有存档与内容哈希不变）。`Waves` 的数值语义未变，因此 `AlgorithmVersion` 仍为 1；新增 `Rock` 只影响使用该 kind 的新内容，改 `Rock` 公式同样必须 `+1`。地表构造头持久化 terrainAlgorithmVersion 并在读档时校验，与当前值不等即 `UnsupportedTerrainAlgorithmVersion`（原生 Scribe 侧重载时以地表存档拒绝呈现、框架 v4 侧由 codec 返回 `InvalidSaveDocument`）；世界层生成/再生成前也会先比对 header 版本。引入该字段之前写出的 v4 档缺少此字段，按 `LegacyVersionWithoutHeaderField` 读取，因此当前版本仍为 1 时旧档可读；一旦公式语义变化必须 +1，此后旧档被显式拒绝，而不是按新公式静默重算。恢复以原生 Header 的保存值为准，并与框架 v4 的 surface 记录交叉校验，不假设当前常量；该字段使 v4 payload 新增一个 JSON 属性，新构建可读旧 v4 档（缺字段按 Legacy），旧构建读新档会因未知字段显式拒绝（单向兼容）。

原生 WorldGrid 的删除通知会退役已关联的非主地表，仅清理该层关联，保留天体及其他层。生成期间删除的层不能发布为成功。历史地表回执保留 Applied 及 SurfaceRetired 诊断；再次提交该旧请求返回 Rejected/SurfaceRetired，保存重载后仍然有效，新的明确请求可以重新生成。直接丢失或替换层对象且没有原生删除通知时，仍拒绝保存与替代生成并报告 SurfaceIdentityMismatch。该通知不授权删除主地表，也不绕过原生对地图和世界对象的清理。

内建球面 subdivisions 只允许 0～10，原生半径与物理半径分开保存。此上限是资源保护，10000 天体是受控台架规模，均不构成 FPS 或高细分生成性能承诺。更大地表需自有能力和明确适配。父子关系及初始化引用的移除检查仍扫描目录，不承诺常数时间。本轮保留原数值判据、浮点归约顺序与物理算法。

地图生成的边界与取舍见 [本地地图生成 API](../../../MapGeneration/API/README.md) 的「已知限制与有意取舍」一节：P2-2/P2-4/P2-6/P2-7 已在 2026-11-06 第二批修复后写明新边界（原生步骤语义阶段重排与用途派生种子、profile diversity 与显式初始输入必须字节一致、记录 v2 的 `RecipeHash` 改为对冻结配方字符串取 SHA-256、站点在父对象换 tile 后的同站点迁移判据）；启动契约预检范围、嵌套生成单例保护与宿主线程请求要求仍按原边界保留。

## 存档与版本

v4 使用独立固定字段 DTO。冻结配方和地图来源、阶段结果、失败身份与报告摘要随存档保存。外层包含 formatVersion、brotli 标识、decodedLength、SHA-256、块数及按 index 排列的块；压缩块最多 256 KiB，未压缩上限 128 MiB。缺字段、未知核心字段、重复键、截断、重复/调序块、哈希不符、尾随流和解压越界均拒绝。未知组件配置/状态与命名空间扩展 byte bag 原样保留；未知内容不推断默认值。

创建/命令/物理/移除逻辑 hash schema 独立为 2/1/1/1，与存档 v4 分开版本化；按固定二进制字段顺序及确定数值格式编码。内建 profile 配置字段和顺序固定，已知版本的 JSON 配置同样拒绝缺字段、未知字段和重复字段；损坏载荷随诊断原样保留。已解码的原始配置字节冻结保留。默认物理检查点载荷 v2 同时保存开放代次与过期高水位。

v1/v2/v3 文档一律返回 `UnsupportedSaveVersion`，需要新建测试世界。不自动迁移、不覆盖旧用户存档。原生地图身份、组件状态和物理检查点来自同一共同边界。

全局恢复失败会暂停太空模拟、记录去重错误并向玩家提示。修复依赖后可由提示框、开发菜单或 CelestialBodyManager.RetryCelestialRestore 显式重试；成功后才允许保存。正常保存入口在 SafeSaver 接触目标文件前拒绝未恢复或不安全边界，防止 Scribe_Deep 捕获组件异常后仍写出部分文档。加载期 adapter 与未恢复 runtime 的 CaptureCheckpoint 仅供诊断保留，ExposeData 不会将其写成新存档。组件级缺失仍可保留原始配置/状态为 Blocked，依照故障策略完成其余世界的恢复。

命名空间 Extensions 字节袋当前用于保留及往返未知存档数据，未提供运行时公共写入口；扩展的可变业务状态使用 comp 状态契约。category/tags 保持开放元数据，旧消费者需要的 Star/Planet/Moon 兼容角色来自明确的物理 comp 初始化或视觉/父子关系投影。

## 行星参数与作者示例

[PlanetAuthoring.md](PlanetAuthoring.md) 是数值字段、完整有效区间、覆盖路径、组件版本与实际消费者的完整表，包含气体注册、typed列表/组件替换与手工验收边界。[PlanetKinds.md](PlanetKinds.md) 说明现有六个可选模板、开发者变体与检查面板。默认太阳/地球保持原行为；默认月球已显式启用 `climate`/`exposure`（环境配置 v2，极端昼夜温差 + 真空暴露）；历史实例从原字节恢复。新增能力均由明确组件启用。

## 构建与验证

固定 SDK 10.0.402；主交付仅 `1.7/Assemblies/PioneerFrameworkLite.dll`。样例 Debug 输出 bin/Debug，独立 Mod Release 输出自身 Assemblies；样例引用的框架编译隔离到 bin，避免重写真实交付件。构建及验证见根 README、tools/test-all.ps1 和样例说明。

冻结 v1/v2 fixtures 与实际发货 XML 回归共同使用；v1/v2 fixtures 仅用作旧格式拒绝回归，由原历史版本冻结保存。台架记录 CPU 延迟、分配、状态/配置编码次数与存档体积。自动测试覆盖纯核、托管原生入口和 Scribe 顺序，无法证明真实渲染、GPU 成本、交战手感或游戏内存读档；这些项目见本机人工验收单，由人工记录结果。

---

## English Translation

# General Celestial Framework Public Contract

Contract status: 2026-11-05 Local Map Generation Edition. Framework save format v4 (v1/v2/v3 saves are explicitly rejected and require a new world); default analytical provider checkpoint payload v2; motion protocol remains `PhysicsContractVersion(1,0)`. This document is the deliverable canonical text; `Docs/CelestialFrameworkAPI.md` is generated by copying this file.

## Scope and Entry Points

XML defines natural celestial parameters and explicit comp capabilities. A single Def can produce a fixed body or multiple instances of the same kind, including dynamic runtime creation. The framework owns identity, lifecycle, surfaces, colony maps, existing environments, and presentation descriptors; motion is supplied by `ICelestialPhysicsBridge`. Megastructures such as ringworlds remain owned by a separate framework, with no new environment mechanics added here.

Extensions retrieve the current world's services via `CelestialWorldServices.TryGetCurrent()`. Its `Query` is `ICelestialQueryService`, and `Bodies` is `ICelestialBodyService`. Service objects are permanently bound to the original world; re-acquire them after loading a save or switching games. Business extensions do not call `CelestialRuntime.Advance`, coordinators, or internal creation pipelines.

| Identity or Version | Meaning |
| --- | --- |
| `CelestialInstanceId` | Stable instance identity within this world; occupancy history is retained after removal |
| DefName / `DefinitionId` | Template source, sharable by multiple instances |
| Compatibility handle | Numeric adapter for existing consumers; does not replace instance ID |
| `WorldSessionId` | Current runtime session; changes on save reload |
| Catalog revision | Delivery precondition for business requests such as creation and removal |
| Descriptor revision | Version of a specific instance's descriptor; used by command `ExpectedRevision` |
| `PhysicsSampleStamp` | Common committed boundary for clock/state/topology/time/frame |

Deferred callbacks revalidate session, instance identity, and the corresponding revision. Reading the Catalog, receipts, or Samples does not advance simulation. Blocked instances can be queried for diagnostics but do not expose valid business capabilities.

## XML and Parameters

Reusable templates for barren, temperate, greenhouse, frozen, gas giant, and ice giant planets are documented in [Generic Planet Kinds](PlanetKinds.md). These templates do not alter the default Earth-Moon system.

See [Standalone Sample](../../../../../Examples/CelestialCompSample/README.md) and `1.7/Defs/CelestialBodies/CelestialBodies_SolarSystem.xml`.

```xml
<li Class="PioneerFramework.Celestial.CompProperties_SphericalBody">
  <key>shape</key>
  <radiusMeters><min>250000</min><max>650000</max></radiusMeters>
</li>
```

Fixed values use `<value>`; ranges provide both `<min>` and `<max>` inclusively. Mixing forms, missing bounds, inverted bounds, and invalid numbers are rejected upfront. Generation seed, stable generation path, component key, and parameter name determine sampling. Instances persist resolved config and do not resample XML on restore. Keys must be unique and remain stable after release. Use `Inherit="False"` in XML inheritance to replace an entire component list.

`category`/`tags` are metadata. Geometry, motion, `surface`, `biomes`, `map.generation`, atmosphere, light source, existing environment, and `visual.*` are all explicitly supplied by components. Registered capability names must be implemented by their matching interfaces; extensions should register their interfaces with `CelestialCapabilityRegistry.Global.Register` before first world initialization. Unregistered extension names participate only in dependency-graph matching.

System entries support fixed/range `count`, parent entries, and `Global`/`Parent`/`Self`/`Siblings` initialization reference scopes. Multiple candidates require specifying `index`. `rootSurfaceEntry` must uniquely select the primary surface with `surface` capability. Dynamic creation accepts `CelestialCreateRequest` or `CelestialCreateBatchRequest`, both pure data; the framework resolves templates and factories internally. `ParameterOverrides` is a pure-data list using `CompKey`, `ParameterKey`, and `Value` or `Min`/`Max` to override numeric parameters through the same deterministic sampler. Integer parameters require `int32` integer bounds; duplicates, invalid forms, and unconsumed/misspelled parameters are rejected. Resolved results are persisted without re-applying overrides.

## Dynamic Creation, Epochs, and Retries

```csharp
var services = CelestialWorldServices.TryGetCurrent();
if (services == null) return;
var query = services.Query;
var opened = services.Bodies.OpenEpoch(query.WorldSessionId);
if (!opened.Success) return;
long epoch = opened.Value;
// parent/light 由调用者明确选择。完整可编译用例见 SampleCreation.cs。
var operation = SampleCreation.CreateProbe("create-probe-1", epoch, parent, light);
// 保存 operation.OperationId，轮询 Bodies.GetOperation；Applied 后使用 InstanceIds。
```

`CelestialOperationScope` combines the raw request name and `epoch` into `QualifiedOperationId`. Non-creation `CelestialOperationContext` instances can be produced via `scope.ToContext()`; commands use `scope.QualifiedOperationId` and supply the target descriptor revision. Same open epoch, same ID, and same logical content return the original receipt; different content returns `OperationConflict`. Session and delivery revisions are checked for validity and excluded from the logical hash; creation hash excludes localized labels and includes resolved config, failure policy, parent relation, and initialization references.

| Per-World Limit | Value |
| --- | --- |
| Concurrent open epochs | 8 (initially includes epoch 0) |
| Total receipts per epoch | 4096 (reserved across pending and terminal) |
| Pending per epoch | 256 |

Callers explicitly invoke `CloseEpoch(session, epoch)` once a task group finishes with no pending operations. Closing reclaims terminal request details while preserving the high-water mark; old requests return `OperationExpired`, including after save reload. **Do not automatically replay an expired old action under a new epoch.** New epochs are only for new actions explicitly initiated by the user or business logic. When epochs are exhausted, drain pending operations and close finished epochs; the framework never silently evicts open epochs.

After reaching `Ready`, long-lived components must explicitly specify a new action's open epoch via `Context.SubmitNewAction(actionEpoch, command)`; the raw `command.OperationId` stays unqualified in that call. Callers explicitly call `OpenEpoch` and pass the scope to the component; the pending check before closing still applies. The default unqualified `Submit` uses the creation epoch only during the `Registering` creation notification phase and returns `OperationScopeRequired` once `Ready`. Closing a successful creation transaction therefore does not affect subsequent explicit new actions. Queries/retries of old actions still use the original full ID and epoch without auto-rebinding. See `SampleCreation.SubmitComponentAction` for compilable usage.

For ambiguous submissions, query or resubmit with the original ID and identical content. During brief provider unavailability, creation/removal stays `Pending`, queries at safe boundaries, and retries the same physical request. Accepted requests whose response was lost do not double-unload resources. Blocked removals re-check maps, references, and other conditions before continuing. `DiscardFailedCreation` reclaims only identified heavyweight failed-creation objects; instances still holding membership, root identity, or external resources remain protected, and IDs/handles are never reused.

## Lifecycle and Components

Register factories, config codecs, and state codecs in `CelestialBuiltinCompRegistry.Global`; the table seals after first world initialization. Factories must use the passed immutable resolved config and construct capability interfaces matching the descriptor. Config encoding freezes only at resolution/restore, generating new config versions per field; runtime state is captured at explicit checkpoints without requiring extensions to implement dirty flags.

Built-in components share a single registry table: `CelestialBuiltinComps` (pure API table) is the single source of truth for handler, resolved config type, max config version, and capability contract. The capability registry, `CompProperties.Create` type checks, and `CelestialBuiltinCompRegistry`'s handler/version sets all derive from this table instead of maintaining three separate lists. Adding a built-in comp means adding one row to the table and adding the matching handler in `CelestialBuiltinCompRegistry`'s decode/factory switch; omissions throw explicitly in `Create()`, and `CelestialBuiltinCompTableTests` locks set consistency across table, registry, and capability contracts so missing entries never silently degrade into `MissingHandler` on load. Extension components continue registering their own factories and codecs outside the built-in table.

| Phase | Contract |
| --- | --- |
| `OnInitialized` | Business state init on new creation only |
| State restore → `OnAttached` | Restore decodes state first, then binds context and resources; `AttachReason` is `Restored` |
| `OnReady` | Runs after new-creation physics registration is confirmed; not replayed on restore |
| `OnRestored` | Notified once after native objects, physics checkpoint, and context binding complete |
| `Advance` | Committed intervals, dispatched on explicit `Scheduled` intervals |
| `Handle` | Explicit events; `EventsOnly` never enters the time-scheduling queue |
| `CaptureState` | Captures current business state; save failures keep original records and diagnostics |
| `CanRemove` / `OnRelease` | Checks blockers and releases exclusive resources; `Release` runs at most once, clearing context even if it throws |

The dependency graph uses `provides`/`requires` and `before`/`after`, with exclusive slots preventing conflicts. Default `failurePolicy=BlockBody`. Explicit `DisableOptional` permits disabling only a safe non-critical dependency closure; touching `geometry`, `physics.binding`, `surface`, or default critical dependencies blocks the entire body. Disable policies, fault diagnostics, and raw payloads persist; restore never reactivates disabled components. Restore suspensions caused by missing handlers or providers preserve the original lifecycle separately and resume when the module returns; business-fault `Blocked` states keep their original diagnostics. Explicitly disabled components remove only their ordering edges from the active sort graph while preserving the full original descriptor; misspelled unknown sort targets continue to reject. Pending creation compensations saved on disk restore their original unregister request from a separate control record without activating failed components.

## Common Boundary and Execution Order

| Container | Responsibility and Ordering |
| --- | --- |
| Catalog | Instance identity and published descriptors; cached in stable handle order |
| Operations | Idempotent receipts for create/remove/surface/map; queried by ID, no cross-category FIFO promise |
| References | External resource references and session release tokens; indexed by instance |
| Commands | Component side-effect commands; pending queue is strictly FIFO |

Host advance: capture input versions → prepare physics and participants outside locks → revalidate versions → joint `Commit` (or whole `Abort`) → sync create/remove → FIFO commands outside locks → component schedule/events outside locks → native work queue. Commands and the scheduler select, validate, and publish results under short locks while running `Execute`/`Advance`/`Handle` outside locks; component order follows the resolved dependency graph with no unified cross-category FIFO guarantee. Commands queued inside callbacks wait for the next boundary. Saves capture only at a safe boundary with no prepared interval, no executing callback, and no queued/running native work; encoding and compression run outside the publish lock.

Queries during `Prepare` read the previous committed descriptors, capability membership, and versions; post-commit callbacks read the committed view as of callback start. During these two phases, `CanRemove` returns the `HostWorkPending` blocker to avoid running live resource and component prechecks; actual `Remove` revalidates. The callback phase rejects create, remove, close-epoch, save, and re-entrant advance, while allowing commands and events to enqueue. Holding a capability object reference does not permit cross-thread mutation of internal component state.

Native layer/map creation runs only on the bound host thread; worker-thread requests return `Pending` and are pumped during host `GameComponentUpdate` or after advances, including while paused. Host ownership transfers explicitly only at game lifecycle entry points; arbitrary-thread calls to internal `Advance` cannot rebind it. Jobs revalidate session, instance, descriptor revision, and current native resources; distinct request IDs queued for the same target reuse the succeeded layer/map while retaining separate idempotent receipts. Business facades may enqueue requests; extensions must not touch Verse/Unity objects directly from workers. Factories, lifecycle attach, and `CaptureState` must remain fast and bounded without blocking on mutable host services.

## Motion, Forecasts, and Diagnostics

`ICelestialPhysicsBridge` provides `Prepare`/`Commit`/`Abort`, queries, and checkpoints. All vectors are expressed in `Stamp.ReferenceFrameId`'s unified inertial frame; attitude rotates from body-fixed frame into that inertial frame. Position and radius are in meters, velocity in m/s, GM in m³/s²; the current compatibility model equates one physics tick to one second. Connections validate `ProviderId`, contract version, session, time, and topology so states from different sources cannot mix.

Provider diagnostics expose `Ready`/`Unavailable`/`Restoring`/`Faulted` and structured `Errors`. `Unavailable`/`Restoring` block new advances while keeping existing descriptors for diagnostics; `Faulted`/consistency errors block advances. Public `Sample` returns only committed/presented samples allowed by the provider.

Optional `ICelestialPhysicsForecastProvider` returns independent forecasts carrying `BasedOn` and `Source` (`ProviderId`, `ContractVersion`, `PredictionSchemaVersion=1`). Planners verify source and basis version; forecasts cannot commit time, consume fuel, or replace authoritative business state. Absence returns `ForecastUnavailable`. Default `PFL.ExistingEphemeris` / `existing.circular.v1` reuses existing analytic formulas and parent-child composition.

Optional `ICelestialPhysicsRetention` receives terminal tokens and closed-epoch confirmations. The default adapter reclaims internal records and persists expired high-water marks. When extension providers omit it, the framework still rejects old requests while providers manage internal retention cost themselves. Cleanup failure preserves diagnostics without altering committed physics results.

Errors use an extensible stable `Code` as identity, with `Category` and `RetryDisposition` expressing category and retry semantics; custom extension codes can set `CategoryOverride`/`RetryOverride` explicitly. `LocalizationKey` returns a stable category key; all six built-in categories have Chinese and English text, and callers pass `Code` as the first format argument (e.g., `error.LocalizationKey.Translate(error.Code)`). `Detail` is diagnostic only—do not infer error semantics by parsing prose.

| Common `Code` | Action |
| --- | --- |
| `ProviderUnavailable` / `ProviderRestoring` | Wait for provider readiness; keep original request ID |
| `RevisionConflict` / `PublicationConflict` | Fetch current boundary, verify action is still valid, retry original logical request |
| `StaleSession` | Re-acquire services; recheck original task and current receipt |
| `OperationExpired` | Old epoch is permanently expired; do not auto-replay |
| `EpochHasPendingOperations` | Finish or explicitly terminate pending operations before closing |
| `EpochReceiptLimitReached` / `EpochLimitReached` | Manually close completed epochs or split into a new explicit task |
| `NativePatchMissing` / `NativeContractMissing` | Current game signature or required hook mismatch; blocks related initialization |
| `HandlerMissing` / `UnsupportedStateVersion` / `UnsupportedStatePayload` | Preserve unknown raw payload and enable matching module; version vs payload errors are distinguished by each codec's `Code` |

## Surfaces, Maps, and Native Boundaries

The primary surface binds to `Scenario`'s explicit `surfaceLayer` field and native root-layer calls; generation sessions are located accurately by `WorldGrid`/`Game`/`World`. Extra `Scenario` parts reusing the root Def cannot claim root identity. The surface construction header is available before native `InitializeLayer` and world draw-layer construction; restore reads the header before entering native layer restore. Required Harmony targets and actual installation results are both preflighted, reporting failures explicitly while preserving original generation exceptions.

`Creation` surfaces generate during creation; `OnDemand` requires explicit `RequestSurface`. Maps are requested separately via `RequestMap` (`Inspect`/`Settle`/`Land`/`Generate`). Addresses include instance, layer, tile, and optional `MapParent` identity. Multiple instances and maps from the same Def persist independently. Queries and `Inspect` never trigger generation. New maps fetch their frozen `LocalMapGenerationSpec` from a valid `ICelestialMapGenerationCapability`, rechecking capability and native layer object identity both before queued execution and upon completion; historical configs of disabled components cannot authorize new generation. Missing/replaced known objects return identity errors; only explicit retirement allows a new explicit request to create a replacement. Maps, `WorldObject`s, ships, transports, megastructures, and extension references block framework removal, and the primary surface cannot be removed. Natural recipes, purpose recipes, native candidates, extension registration, and map failure diagnostics are documented in [Local Map Generation API](../../../MapGeneration/API/README.md).

Map generation failures reclaim half-built maps: native code has already registered the `Map` into `Game.Maps` before content and post-init, so failure settlement first performs a best-effort removal of the `Map` registered by this session (without touching other maps) and then writes the failure into the site record. The site therefore keeps `Failure` and the failed `Generation` with an empty `MapId`, the parent object stays, subsequent requests at the same address keep rejecting with `MapGenerationIncomplete`, and save/reload preserves the failed identity. Removal failure does not mask the original exception: cleanup diagnostics append after the original failure and the record preserves the `MapId` known at the time.

The save entry captures once before `SafeSaver` touches the target file: restore state, unsettled host work (prepared interval, executing callback, queued/running native work), map or surface identity mismatches, and document validation failures all reject the save in that prefix and report the first error `Code` (`RuntimeUnavailable`/`RestorePending`/`HostWorkPending`/`MapIdentityMismatch`/`SurfaceIdentityMismatch`/`InvalidSaveDocument`/`CheckpointCaptureFailed`, etc.). Only after capture succeeds does writing proceed; the captured document is consumed once by the subsequent `ExposeData` call and immediately cleared, while non-`SaveGame` paths still fall back to live capture. v4 encoding, Brotli chunk framing, and Scribe key names are unchanged.

Terrain numerical semantics have an independent version anchor: `CelestialPlanetTerrain.AlgorithmVersion` solely defines the semantics of `Sample`/`SelectBiome`/`SurfaceMoisture`/`SelectOceanTiles`/`Field`. The field kind is frozen into config by `terrain.fieldKind` (omitted = `Waves`; explicit `Rock` is written to payload; old payloads missing the field read back as `Waves`, keeping existing saves and content hashes unchanged). `Waves` numerical semantics are unchanged, so `AlgorithmVersion` stays 1; adding `Rock` affects only new content that selects it, and changing `Rock` formulas likewise requires `+1`. The surface construction header persists `terrainAlgorithmVersion` and validates it on load; any mismatch yields `UnsupportedTerrainAlgorithmVersion` (surfaced as a surface-save rejection during native Scribe reload and `InvalidSaveDocument` from the codec on the framework v4 side); world-layer generation/regeneration also checks the header version first. v4 saves written before this field existed omit it and read as `LegacyVersionWithoutHeaderField`, keeping them readable while the current version stays 1; once formula semantics change, the version must be incremented by 1, after which old saves are explicitly rejected instead of silently recomputed with new formulas. Restore trusts the saved value in the native header and cross-checks it against the framework v4 surface record without assuming the current constant; this field adds one JSON property to the v4 payload, so new builds read old v4 saves (missing field treated as Legacy) while old builds reject new saves due to the unknown field (one-way compatibility).

Deletion notifications from native `WorldGrid` retire the associated non-primary surface, clearing only that layer association while preserving the celestial body and other layers. Layers deleted mid-generation cannot publish as successful. Historical surface receipts keep `Applied` with a `SurfaceRetired` diagnostic; resubmitting that old request returns `Rejected`/`SurfaceRetired` (still valid after save/reload), while a new explicit request may regenerate. When a layer object disappears or is replaced directly without a native deletion notification, saving and replacement generation remain rejected with `SurfaceIdentityMismatch`. This notification never authorizes deleting the primary surface and never bypasses native cleanup of maps and world objects.

Built-in spherical `subdivisions` allows only 0–10, and native radius is stored separately from physical radius. This cap is a resource guard; 10,000 bodies is a controlled bench scale, and neither constitutes a promise of FPS or high-subdivision generation performance. Larger surfaces require custom capabilities and explicit adapters. Removal checks for parent-child relations and initialization references still scan the catalog with no constant-time guarantee. This release preserves original numerical criteria, floating-point reduction order, and physics algorithms.

For map generation boundaries and trade-offs, see the "Known Limitations and Intentional Trade-offs" section of [Local Map Generation API](../../../MapGeneration/API/README.md): P2-2/P2-4/P2-6/P2-7 were fixed in the 2026-11-06 batch 2 with updated boundaries (semantic-stage reordering and purpose-derived seeds for native steps, byte-for-byte equality required between profile `diversity` and explicit initial inputs, v2 record `RecipeHash` switched to SHA-256 of the frozen recipe string, and cross-tile same-site migration criteria after parent movement). Startup contract preflight scope, nested-generation singleton protection, and host-thread request preference remain as originally bounded.

## Saves and Versioning

v4 uses an independent fixed-field DTO. Frozen recipes and map provenance, stage outcomes, failed identities, and report summaries persist in the save. The outer envelope contains `formatVersion`, Brotli marker, `decodedLength`, SHA-256, chunk count, and index-ordered chunks; compressed chunks cap at 256 KiB and uncompressed payload caps at 128 MiB. Missing fields, unknown core fields, duplicate keys, truncation, duplicate/reordered chunks, hash mismatch, trailing streams, and decompression overruns are all rejected. Unknown component configs/states and namespaced extension byte bags round-trip verbatim without inferring defaults.

Logical hash schemas for create/command/physics/remove are independently versioned at 2/1/1/1, separate from save format v4, encoding fixed binary field order and deterministic numeric formats. Built-in profile config fields and order are fixed, and known-version JSON configs likewise reject missing, unknown, and duplicate fields; corrupt payloads are preserved verbatim alongside diagnostics. Decoded raw config bytes are frozen and retained. Default physics checkpoint payload v2 also persists open epochs and expired high-water marks.

v1/v2/v3 documents unconditionally return `UnsupportedSaveVersion` and require a new test world, with no auto-migration and no overwriting of old user saves. Native map identity, component state, and physics checkpoints come from the same common boundary.

Global restore failure pauses space simulation, logs deduplicated errors, and prompts the player. After fixing dependencies, retry explicitly via the dialog, dev menu, or `CelestialBodyManager.RetryCelestialRestore`; saving is enabled only after retry succeeds. Normal save entry points reject unrestored or unsafe boundaries before `SafeSaver` touches the target file, preventing `Scribe_Deep` from catching a component exception and still writing a partial document. Load-time adapters and `CaptureCheckpoint` on an unrestored runtime are retained strictly for diagnostics, and `ExposeData` never writes them as a new save. Component-level misses still keep raw config/state as `Blocked`, completing restore for the rest of the world per failure policy.

The namespaced `Extensions` byte bag currently serves only to preserve and round-trip unknown save data, with no public runtime write API; mutable extension business state uses the comp state contract. `category`/`tags` remain open metadata; legacy `Star`/`Planet`/`Moon` compatibility roles consumed by older callers come from explicit physics comp initialization or visual/parent-child projection.

## Planet Parameters and Authoring Examples

[PlanetAuthoring.md](PlanetAuthoring.md) is the complete table of numeric fields, full valid intervals, override paths, component versions, and actual consumers, including gas registration, typed list/component replacement, and manual acceptance boundaries. [PlanetKinds.md](PlanetKinds.md) describes the six optional templates, dev variants, and inspector panel. Default Sun and Earth keep their original behavior; the default Moon explicitly enables `climate`/`exposure` (environment config v2, extreme day/night swings + vacuum exposure); historical instances restore from original bytes. All new capabilities are enabled by explicit components.

## Build and Verification

Pinned to SDK 10.0.402; the primary deliverable is solely `1.7/Assemblies/PioneerFrameworkLite.dll`. Sample Debug output goes to `bin/Debug`, standalone mod Release builds output to their own `Assemblies`, and framework compilation referenced by samples is isolated into `bin` so the real deliverable is never overwritten. See the root README, `tools/test-all.ps1`, and sample docs for build and verification.

Frozen v1/v2 fixtures are used alongside actual shipped XML regressions; v1/v2 fixtures serve strictly as legacy-format rejection regressions frozen by their historical versions. The bench records CPU latency, allocations, state/config encode counts, and save size. Automated tests cover pure core, hosted native entry points, and Scribe ordering, but cannot prove real rendering, GPU cost, combat feel, or in-game memory reload; those items live in the local manual acceptance checklist for human sign-off.
