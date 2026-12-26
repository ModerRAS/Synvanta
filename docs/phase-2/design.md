# Phase 2 · 状态基础设施：设计与接口

> 对应提交见 `git log -1`（Phase 2 实现与文档同一提交）。本文只描述实际落地的实现；未落地内容明确列入“未实现”。

## 1. 本阶段边界

Phase 2 实现了“原始观察进入 → 标准化 → 状态裁决 → 原子持久化 → 审计/Outbox →（运行时轮询）重新校准”的状态基础设施。**没有**实现行动、验证、决策流水线、恢复管理器、重放或持久化调度，它们仍属于 Phase 3/4。

```mermaid
flowchart LR
    Fake[FakeExternalSystem<br/>虚构外部世界] -- 原始 JSON 信封 --> Poller[ObservationPollingService]
    Poller --> Pipeline[ObservationPipeline]
    Pipeline --> Norm[FakeWorldNormalizer]
    Pipeline --> Projector[StateProjector<br/>纯判定]
    Projector --> Schema[FakeWorldSchema / Derived]
    Pipeline --> UoW[IUnitOfWork → SqliteUnitOfWork]
    UoW --> DB[(SQLite<br/>observations / state_projections /<br/>audit_events / outbox_events)]
    Poller -- 无投影或 RecalibrationRequired --> Snapshot[FetchSnapshotAsync] --> Pipeline
```

依赖方向保持 Phase 0 约束：

| 程序集 | 本阶段职责 | 允许依赖 |
| --- | --- | --- |
| `Contracts` | 强类型领域值、观察/状态/审计契约、存储与适配器端口、`IClock` | 仅 BCL（使用 `System.Text.Json.Serialization` 注解供持久化映射） |
| `Core` | `StateProjector`（纯）、`ObservationPipeline`（事务协调） | 仅 `Contracts` + BCL |
| `Persistence.Sqlite` | `SqliteDatabase`、`SqliteUnitOfWork`、四个仓储、迁移脚本 | `Contracts` + `Microsoft.Data.Sqlite` + BCL |
| `FakeAdapter` | 完全虚构的外部系统与原始 JSON 线格式 | `Contracts` + BCL |
| `Simulation` | `FakeWorldSchema`、`FakeWorldNormalizer`、`PortfolioScoreProjector` | `Contracts` + BCL |
| `Runtime` | 新增 `ObservationPollingService` 与 `ObservationPollingOptions`；只依赖 Contracts/Core 的端口 | 同 Phase 1 + `IObservationSource` / `IObservationPipeline` / `IUnitOfWork` |
| `Host` | 组合根：绑定配置、构造 SQLite、FakeAdapter、Normalizer、Projector、Pipeline，启动轮询 | 全部生产项目 |

架构测试会检查项目引用、包白名单、Core/Contracts 不引用持久化/Adapter/DI/HTTP 等实现类型、无领域游戏字段、无静态可变状态。

## 2. 契约落地与对 Phase 0 草图的增量

### 2.1 强类型领域值

- `DomainValue` 封闭联合：`NullValue`、`BoolValue`、`IntegerValue(long)`、`DecimalValue(decimal)`、`TextValue`、`ListValue`、`ObjectValue`；`StatePath` 由 `FieldSegment`/`IndexSegment` 构成并实现结构相等。
- `GameState(StateSchemaRef Schema, ObjectValue Root)`、`DerivedState`、`DomainObject` 均为不可变记录；`DomainValue.ValueEquals/GetValueHashCode` 提供结构比较（对象字段按名称无序比较）。
- JSON 多态标注仅用于持久化/线格式映射，不引入 `JsonElement`/`JsonDocument`/`dynamic` 作为领域字段。

### 2.2 Observation 契约

- `RawObservationEnvelope(Source, ProtocolVersion, RequestId, ActionId?, RemotePosition?, RawPayload)` 是 Adapter 的唯一输入；`RawPayload(ContentType, Bytes)`。
- `IObservationNormalizer` 按 `Source` 注册：`Source`、`NormalizerRef`、`Normalize(envelope)`；失败抛 `NormalizationException`。
- `NormalizedObservation(Schema, ResultPosition?, Updates, Normalizer)`；更新联合：`FullSnapshot`、`AbsoluteSet(Path, Value, ExpectedBasePosition?)`、`RelativeDelta(Path, Operator, Operand, RequiredBase)`、`EventUpdate`。
- `Observation` 记录实际落库字段（`Id`、`IngestSequence`、来源/关联 ID、`ReceivedAt`、协议版本、远端位置、原始载荷、Normalizer、Schema、标准化更新、处理状态、冲突）；**无效标准化时 `Schema` 可为 null、`NormalizedUpdates` 为空**，原始载荷必保留。
- `NormalizedObservation` 不携带 `ObservationId`；`StateProjector.Decide(current, observation, observationId)` 显式接收流水线生成的 ID。

### 2.3 State 契约

- `StateProjection(Revision, RemotePosition?, LastSnapshotId?, LastObservationId?, Consistency, GameState?, DerivedState?)`。`Revision` 为本地版本，远端位置为不透明 `RemotePosition(Namespace, Token)`。
- `IGameStateSchema`：`TryValidateSnapshot`、`TryValidateValue`、`TryApplyDelta`（路径/类型/范围/受检运算由具体 schema 提供，是否采纳更新由 Core 决定）。
- `IDerivedStateProjector` 在新状态提交时同事务重算派生值。
- `IStateProjector.Decide(current?, normalized, observationId)` 与 `QuarantineInvalidNormalization(current?, conflict)` 为纯判定入口，不读写存储/时钟。
- 判定结果：`ApplyProjection`、`NoProjectionChange`、`QuarantineObservation`（`RequiresRecalibration`、`NextProjection?`、`Suppressed`）。

### 2.4 存储端口

```csharp
public interface IUnitOfWork
{
    ValueTask ExecuteAsync(Func<IUnitOfWorkContext, CancellationToken, ValueTask> work, CancellationToken ct = default);
    ValueTask<T> ExecuteAsync<T>(Func<IUnitOfWorkContext, CancellationToken, ValueTask<T>> work, CancellationToken ct = default);
    ValueTask<T> ReadAsync<T>(Func<IUnitOfWorkContext, CancellationToken, ValueTask<T>> work, CancellationToken ct = default);
}

public interface IUnitOfWorkContext
{
    IObservationStore Observations { get; }
    IStateRepository States { get; }
    IAuditRepository Audit { get; }
    IOutboxRepository Outbox { get; }
}
```

- `IObservationStore`：`AddAsync`（必须 `IngestSequence == 0`，由 SQLite 分配并返回新观察）、`GetAsync`、`ListAsync(afterSequence, limit)`。
- `IStateRepository`：`GetCurrentAsync`、`SaveProjectionAsync(expectedOrNull, next)`；仅单行 `scope_id='default'`。检查点/恢复接口按 Phase 0 计划在 Phase 4 扩展。
- `IAuditRepository`：`AppendAsync(draft)`（返回分配的 `AuditSequence`）、`ReadAsync(afterSequence, limit)`。
- `IOutboxRepository`：`AppendAsync(draft)`、`ReadPendingAsync(limit)`、`MarkDispatchedAsync(sequence, timestamp)`。
- 领域失败用 `PersistenceException` / `PersistenceConcurrencyException` 封装 `SqliteException` 或版本冲突；调用方不接触 SQLite 类型。

## 3. StateProjector 判定规则（已实现）

1. 当前/活动 schema 必须与 `observation.Schema` 一致；不一致 → 整批隔离并重校准。
2. 仅 `EventUpdate` → `NoProjectionChange`：只存观察/审计，不改投影、revision、位置或 `LastObservationId`。
3. 含 `FullSnapshot`：必须为本批唯一状态更新（可与事件同批）；经 schema 校验后整体替换状态；从未初始化/重校准/一致状态均可应用（一致状态下相同状态与位置则 `NoProjectionChange`）。`LastSnapshotId = LastObservationId = observationId`。
4. 未初始化时收到绝对/相对增量 → `SnapshotRequired` 隔离；`RecalibrationRequired` 时收到除完整快照外的状态更新 → `ProjectionRequiresRecalibration` 隔离，旧投影不变、不重复递增 revision/请求。
5. 一致状态下按 `StatePath` 归并：
   - 有至少一个 `AbsoluteSet` 的路径：每个值/路径经 schema 校验；带 `ExpectedBasePosition` 时必须等于当前 `RemotePosition`；多个绝对值不同 → 整批 `ConflictingAbsoluteValues`；相同则去重；该路径所有 `RelativeDelta` 记 `Suppressed(AbsoluteDominates)`，不执行。
   - 没有绝对值的路径：必须恰好一个 `RelativeDelta`；当前 `RemotePosition` 为 null → `DeltaBaseMissing`；`RequiredBase` 不相等 → `DeltaBaseMismatch`；schema 拒绝（类型/负数/溢出）→ `DeltaRejected`；同一路径多个 DELTA 无绝对值 → `MultipleDeltasForPath`。
6. 所有写入在副本上进行；任一失败整批隔离，**不存在部分应用**。新状态与当前状态和位置都相同时返回 `NoProjectionChange`。
7. 有变化时 `Revision + 1`，`RemotePosition = observation.ResultPosition`，`LastObservationId = observationId`，重算 `DerivedState`，`LastSnapshotId` 仅快照更新。
8. 冲突时：若原为 `Consistent`，生成 `NextProjection`：仅把 `Consistency` 改为 `RecalibrationRequired` 并 `Revision + 1`，`GameState`/`RemotePosition`/`LastSnapshotId`/`LastObservationId`/`DerivedState` 保留最近可信值；若已重校准则 `NextProjection = null`；若未初始化则无投影行。`RequiresRecalibration = 当前未初始化或为 Consistent`。
9. 无效标准化（未知来源、JSON 错误、协议/schema 错误等）由 `QuarantineInvalidNormalization` 走同样的冲突/重校准规则。

稳定冲突码见 `Synvanta.Automation.Contracts.State.ProjectionConflictCodes`。

## 4. ObservationPipeline 事务与审计

`ObservationPipeline.IngestAsync` 在**一个** `IUnitOfWork.ExecuteAsync` 中完成：

1. 生成 `ObservationId`（UUIDv7）、从 `IClock` 取接收时间；查找来源 Normalizer 并标准化（只捕获 `NormalizationException`）。
2. 在事务内读取当前投影、调用纯 `StateProjector`。
3. 插入原始观察（含内容类型、BLOB、SHA-256、标准化结果或失败信息），由 SQLite 分配 `IngestSequence`。
4. 追加 `ObservationReceived` 审计；再按裁决写入投影更新、Outbox 与结果审计。
5. 若一致性发生变化，追加 `ProjectionConsistencyChanged`。提交前任何失败（包括审计写入触发器的故障注入）都会回滚观察、投影、审计、Outbox 的全部写入。

审计事件顺序：`ObservationReceived` → `ObservationApplied` / `ObservationAppliedNoChange` / `ObservationQuarantined` →（需要时）`RecalibrationRequested`；最后若一致性变化则 `ProjectionConsistencyChanged`。所有审计使用同一接收时间与 `correlationId = observationId`，`actor = observation-pipeline`。

Outbox 仅在本次调用让投影进入/触发重校准需求（`RequiresRecalibration=true`）时写入一条 `RecalibrationRequested`；已处于 `RecalibrationRequired` 的后续冲突不会重复写。

未捕获的非 `NormalizationException` 异常按基础设施/编程错误回滚并向上抛出，不假装成观察结果。

## 5. SQLite 持久化

- 实现：`Microsoft.Data.Sqlite` 10.0.16（不使用 EF Core）。文件数据库路径由 `Persistence:DatabasePath` 指定，默认 `data/synvanta.db`；**不支持 `:memory:`**。
- 连接：写连接 `ReadWriteCreate`，读连接 `ReadOnly`；每个连接执行 `foreign_keys=ON`、`busy_timeout=5000`，写连接 `synchronous=FULL`，初始化时 `journal_mode=WAL`。
- `SqliteUnitOfWork`：进程内写事务经 `SemaphoreSlim` 串行；写事务 `BeginTransaction(deferred:false)`（IMMEDIATE），读事务 deferred；回调里不得做网络 I/O。
- 迁移：嵌入资源 `Migrations/0001_phase2.sql`，`schema_migrations` 记录版本，启动时在事务内只前进；`EnsureCreated` 幂等。

| 表 | 约束与用途 |
| --- | --- |
| `observations` | `ingest_sequence INTEGER PRIMARY KEY AUTOINCREMENT`、`observation_id UNIQUE`；含 raw BLOB、SHA-256、内容类型、标准化 JSON、冲突 JSON。UPDATE/DELETE 触发器拒绝，保证原始观察不可变。 |
| `state_projections` | 单行 `scope_id='default'`；`revision`、`remote_position_json`、`last_snapshot_id`、`last_observation_id`、`consistency`、`game_state_json`、`derived_state_json`、`projection_sha256`、`updated_at` 同一行；`Consistent` 要求有 `game_state_json` 与 `last_observation_id`。 |
| `audit_events` | `sequence INTEGER PRIMARY KEY AUTOINCREMENT`，事件类型/Actor/关联 ID/`payload_json`；UPDATE/DELETE 触发器拒绝（追加式）。 |
| `outbox_events` | `sequence`、类型、`payload_json`、创建/已派发时间、`attempts`；`dispatched_at IS NULL` 部分索引。本阶段只写与查询，尚无后台派发消费者。 |

原子性由 SQLite 事务保证：`observations`、`state_projections`、`audit_events`、`outbox_events` 在同一个连接/事务中写入。

并发与完整性：`SaveProjectionAsync` 插入时依赖主键阻止第二个初始投影；更新使用 `WHERE revision = expectedRevision`，受影响行数不是 1 或唯一约束冲突 → `PersistenceConcurrencyException`；读取时重新计算 `projection_sha256`，不一致抛 `PersistenceException`。

**尚未实现**：独立所有权锁文件、备份/损坏自动重建、检查点、哈希链审计、保留清理。

## 6. Fake Adapter、虚构协议与 Simulation

`FakeExternalSystem`（`Synvanta.Automation.FakeAdapter`）持有完全虚构的状态 `FakeWorldState(AccountBalance, ItemCount, PlayerLevel)`，默认 `(1000, 3, 1)`、初始位置 `P:0`，位置命名空间 `fake-world`，来源 `fake-game`，协议版本 `fake.v1`。

- 命令方法：`SetAccountBalance/SetItemCount/SetPlayerLevel` 生成 `op:set` 的绝对更新信封；`AddToField(field, delta)`（负数转 subtract）生成 `op:delta` 且 `requiredBase` 为变更前位置，`RemotePosition` 为变更后位置；`CreateSnapshotEnvelope()` 生成当前状态完整快照；`InjectRawObservation(payloadJson, ...)` 用于故障/边界注入，不改写虚构世界状态。
- `PullChangesAsync(knownPosition, ct)` 返回并清空待取队列（`knownPosition` 当前不用于过滤）；`FetchSnapshotAsync` 返回当前快照信封。
- 原始 JSON 由一个 `updates` 数组组成，`FakeWirePayloads` 提供 `Updates/SnapshotUpdate/SetUpdate/DeltaUpdate/EventUpdate` 构造器；字段为 `accountBalance`、`itemCount`、`playerLevel`。
- `FakeWorldNormalizer` 属于 Simulation，解析线格式为 `DomainValue`/`NormalizedUpdate`（`fake.normalizer` v1）；字段名到核心状态的映射只存在于 Simulation。FakeAdapter 与 Simulation 不互相引用，只共享虚构线格式约定。
- `FakeWorldSchema`（`fake.world` v1）要求快照恰含三个非负整数字段，只允许这些根路径；DELTA 仅支持非负整数加减并拒绝负数结果或 64 位溢出。
- `PortfolioScoreProjector`（`fake.portfolio` v1）定义虚构派生值 `AccountBalance + ItemCount * 10`，只用于验证派生状态在每次提交时重算。

## 7. Runtime / Host 集成

- 运行时新增 `ObservationPollingService`（IHostedService）：每个周期读取当前投影；**没有投影或 `RecalibrationRequired` 时先取完整快照送入 Pipeline**，成功应用一致快照后再拉取并逐条提交待处理增量；否则直接拉取增量。周期/单次异常记日志（`observation.poll-failed`）并在下一周期重试，不崩溃宿主。
- `ObservationPollingOptions.PollInterval` 默认 1s，校验范围 100ms–5min；`ObservationPollingService` 只在容器注册了 `IObservationSource` 时注册。
- Host 组合根在启动前解析 `Persistence:DatabasePath` 并调用 `SqliteDatabase.EnsureCreated()`；`PersistenceOptions` 要求非空路径且非 `:memory:`。
- Host 绑定配置：`Runtime`（Phase 1）、`Persistence:DatabasePath`、`ObservationPolling:PollInterval`；CLI 支持 `--database`、`--poll-interval`，其余见 `--help`。
- FakeAdapter 作为单例 `IObservationSource`，同时注册 `IObservationNormalizer`（FakeWorldNormalizer）、`IGameStateSchema`（FakeWorldSchema）、`IDerivedStateProjector`（PortfolioScoreProjector）、`IStateProjector`（StateProjector）、`IObservationPipeline`（ObservationPipeline）、`IUnitOfWork`（SqliteUnitOfWork）。

**就绪语义未变**：`IRuntimeHealth.Ready` 仍是 Host 骨架就绪，Phase 2 尚未把“快照已加载/投影一致/恢复完成”纳入就绪门禁。若首个快照或数据库业务操作失败，轮询器会记录错误并重试，而不会把健康状态改为不就绪；这计划在 Phase 4 与 Recovery 一并收紧。

## 8. 未实现/后续阶段接口

- Phase 3：Action 契约、状态机、Decision Pipeline、排他槽位、执行器、Verification、完整 Fake 行动场景。
- Phase 4：Action 持久化、Inbox 回执、Recovery Manager、检查点、Replay、Scheduler、所有权锁与就绪门禁。
- 本阶段没有 `IObservationPipeline.IngestInboundAsync`、`IAuditRepository` 哈希链或 Outbox 后台派发；Outbox 目前仅是事务内待办事实。

