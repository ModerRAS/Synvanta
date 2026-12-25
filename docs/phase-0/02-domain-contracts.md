# 02 · 核心数据契约与外部端口

> 状态：Phase 0 评审稿。以下 C# 是**契约草图**，用于冻结语义和依赖方向；编译期细节（构造校验、JSON 转换器、空值注解）在 Phase 1/2 落实，不改变这里的数据边界。

## 1. 建模约定

- 所有跨模块数据都是 `sealed record`、`readonly record struct` 或封闭联合（抽象 record + 私有/受控派生）；禁止 `dynamic`、`object` 字段、`JsonElement` / `JObject` 进入 Contracts 和 Core。
- 标识符一律强类型，不允许用裸 `Guid`/`string` 互换。时序控制 ID 由核心生成（`Guid.CreateVersion7()`），来源名、位置、策略 ID 由配置或适配器提供。
- 时间一律用 `UtcInstant`，只从 `IClock` 获取。纯函数接收时间参数，不读取系统时钟。
- 集合在构造时做防御性不可变拷贝并按稳定规则排序/去重；任何输入都不允许共享可变集合。
- 领域文档使用**带类型的值联合 + schema 限定**，而不是游戏专用字段，也不是任意 JSON：Core 不需要知道 `AccountBalance` 等字段，只通过 `IGameStateSchema` 校验路径、类型和增量运算。

```csharp
namespace Synvanta.Automation.Contracts;

public readonly record struct ObservationId(Guid Value);
public readonly record struct InboundObservationId(Guid Value);
public readonly record struct DecisionId(Guid Value);
public readonly record struct ActionId(Guid Value);
public readonly record struct VerificationId(Guid Value);
public readonly record struct CheckpointId(Guid Value);
public readonly record struct DispatchReceiptId(Guid Value);
public readonly record struct ScheduleId(Guid Value);
public readonly record struct TriggerFireId(Guid Value);
public readonly record struct ProjectionRevision(long Value); // 0 = 未初始化；提交任何投影变化后从 1 递增
public readonly record struct AuditSequence(long Value);       // 审计表本地单调序列
public readonly record struct SourceId(string Value);
public readonly record struct ActionType(string Value);
public readonly record struct UtcInstant(DateTimeOffset Value); // 构造时规范为 UTC、精度统一到微秒
```

### 1.1 可扩展的强类型值模型

```csharp
public sealed record StateSchemaRef(StateSchemaId Id, int Version);
public readonly record struct StateSchemaId(string Value);

public abstract record DomainValue;
public sealed record NullValue : DomainValue;
public sealed record BoolValue(bool Value) : DomainValue;
public sealed record IntegerValue(long Value) : DomainValue;        // 不使用 float/double 表示可计数或金额字段
public sealed record DecimalValue(decimal Value) : DomainValue;
public sealed record TextValue(string Value) : DomainValue;
public sealed record ListValue(IReadOnlyList<DomainValue> Items) : DomainValue;
public sealed record ObjectValue(IReadOnlyList<DomainField> Fields) : DomainValue;
public sealed record DomainField(string Name, DomainValue Value);

public sealed record DomainContractRef(string Id, int Version);
public sealed record DomainObject(DomainContractRef Contract, ObjectValue Values);

public abstract record StatePathSegment;
public sealed record FieldSegment(string Name) : StatePathSegment;
public sealed record IndexSegment(int Index) : StatePathSegment;
public sealed record StatePath(IReadOnlyList<StatePathSegment> Segments);

public sealed record GameState(StateSchemaRef Schema, ObjectValue Root);
public sealed record DerivedState(string ProjectorId, int ProjectorVersion,
    StateSchemaRef BasedOnSchema, DomainValue Root);
```

**边界说明**

- `AccountBalance`、`ItemCount`、`PlayerLevel` 只能作为 Simulation 中 `ContractRef`/schema 的注册项出现，不进入 Core。
- 具体集成可为自己的 schema 定义 `FakeGameState` 领域记录，并用编解码器在记录与 `GameState` 间转换；Core 状态机只搬运已校验的 `GameState`。
- `IGameStateSchema` 由上层注册：提供当前 schema 版本、路径和值类型校验、以及 `IntegerValue`/`DecimalValue` 的受检加减运算。它**不能**决定是否接受更新；是否应用、绝对/增量优先级、基准检查、冲突隔离全部由 Core 的 `StateProjector` 决定。
- 不提供通用规则表达式。`Precondition`、`ExpectedEffect`、`EventType` 的语义由其注册的纯评估器/验证器解释。

## 2. Observation 契约

外部系统的通信协议版本 `ProtocolVersion` 与本地状态 schema 版本 `StateSchemaRef.Version` 是两个独立字段；`RemotePosition` 只表示远端自报的位置/版本，Core 只做相等比较，不把 `ProjectionRevision` 当作远端版本。

```csharp
public sealed record RemotePosition(string Namespace, string Token); // 对 Core 不透明；可空表示不支持/未知
public sealed record RawPayload(string ContentType, ReadOnlyMemory<byte> Bytes);

// Adapter → Observation Pipeline 的唯一输入形状；ReceivedAt/ObservationId 由 Pipeline 生成
public sealed record RawObservationEnvelope(
    SourceId Source,
    string? ProtocolVersion,
    string? RequestId,
    ActionId? ActionId,
    RemotePosition? RemotePosition,
    RawPayload Payload);

public enum ObservationProcessingStatus { Applied, AppliedNoChange, Quarantined, InvalidNormalization }

public sealed record Observation(
    ObservationId Id,
    long IngestSequence,                   // 本地提交全序；重放的唯一顺序依据
    InboundObservationId? InboundId,       // 由行动回执持久化 Inbox 投递时非空，用于幂等消费
    SourceId Source,
    string? RequestId,
    ActionId? ActionId,
    UtcInstant ReceivedAt,
    string? ProtocolVersion,
    RemotePosition? RemotePosition,
    RawPayload RawPayload,
    NormalizerRef? Normalizer,
    StateSchemaRef Schema,
    IReadOnlyList<NormalizedUpdate> NormalizedUpdates,
    ObservationProcessingStatus Status,
    ProjectionConflict? Conflict);

public sealed record NormalizerRef(string Id, int Version);

public abstract record NormalizedUpdate;
public sealed record FullSnapshot(GameState State) : NormalizedUpdate;
public sealed record AbsoluteSet(StatePath Path, DomainValue Value,
    RemotePosition? ExpectedBasePosition = null) : NormalizedUpdate;
public enum DeltaOperator { Add, Subtract }
public sealed record RelativeDelta(StatePath Path, DeltaOperator Operator,
    DomainValue Operand, RemotePosition RequiredBase) : NormalizedUpdate;
public sealed record EventUpdate(string EventType, DomainContractRef Contract,
    DomainObject Payload) : NormalizedUpdate;

public sealed record NormalizedObservation(
    StateSchemaRef Schema,
    RemotePosition? ResultPosition,        // 本批更新完成后的远端位置；未知时为 null
    IReadOnlyList<NormalizedUpdate> Updates,
    NormalizerRef Normalizer);

// 由 TX-DispatchReceipt 在同一事务写入的持久化 Inbox 项；只由 Observation Pipeline 消费
public sealed record InboundObservation(
    InboundObservationId Id,
    RawObservationEnvelope Envelope,
    UtcInstant StoredAt);

public sealed record ProjectionConflict(
    string Code,                           // 稳定原因码，便于审计/重放比较
    string Message,
    IReadOnlyList<StatePath>? Paths,
    bool QuarantinedForRecalibration);

public sealed record ConflictRecord(ProjectionConflict Conflict, bool ProjectionWasMismatched);
```

`RawObservationEnvelope` 中的 `ActionId`/`RequestId` 只是关联提示，不是因果证明；是否采信由验证器规则决定。`Payload` 原样持久化（含内容类型、长度与 SHA-256），即使标准化失败或被隔离也保留。`IngestSequence` 由持久化层在事务提交时分配，`ReceivedAt` 只是本地接收事实，二者互不替代。

**Normalizer 的职责**：逐字节码原始载荷，产出完整的 `NormalizedObservation`；纯函数，不得访问仓储、时钟（`NormalizationContext` 给出必要元数据）或外部系统。支持 SET/DELTA 的适配器才产生对应更新，不支持时只产生 `EventUpdate` 或完整快照。抛出已知 `NormalizationException` → `InvalidNormalization`；任何路径/值/schema 失败由 State Core 隔离，不允许部分应用。

## 3. State Core 契约

```csharp
public enum ConsistencyStatus { Uninitialized, Consistent, RecalibrationRequired }

public sealed record StateProjection(
    ProjectionRevision Revision,           // 本地版本，只增不减
    RemotePosition? RemotePosition,        // 与当前投影匹配的远端位置，未知为 null
    ObservationId? LastSnapshotId,
    ObservationId? LastObservationId,      // 最近一次实际改变 GameState/位置的已应用观察；事件与冲突标记不改变它
    ConsistencyStatus Consistency,
    GameState? GameState,
    DerivedState? DerivedState);

public abstract record ProjectionDecision;
public sealed record ApplyProjection(StateProjection Next, IReadOnlyList<StatePath> AppliedPaths,
    IReadOnlyList<SuppressedUpdate> Suppressed, bool ChangedState, bool ChangedPosition) : ProjectionDecision;
public sealed record SuppressedUpdate(NormalizedUpdate Update, string ReasonCode);
public sealed record QuarantineObservation(ProjectionConflict Conflict, bool RequiresRecalibration,
    StateProjection? NextProjection) : ProjectionDecision; // NextProjection 仅在需要把一致性改为 RecalibrationRequired 时非空

public interface IStateProjector {
    ProjectionDecision Decide(StateProjection? current, NormalizedObservation observation);
}
```

`IStateProjector` 的 Core 实现是纯决策函数；持久化由 `StateCoordinator` 在同一事务中完成。完整判定表见 [03 · 状态机](03-state-machines.md#2-state-core-应用判定)。投影字段中的 `DerivedState` 由注册的 `IDerivedStateProjector` 在同一事务内从新 `GameState` 重算并一起保存。

```csharp
public sealed record StateCheckpoint(
    CheckpointId Id, ProjectionRevision Revision, long ThroughIngestSequence, StateProjection Projection,
    string ContentSha256, UtcInstant CreatedAt, string Reason);
```

## 4. Decision 与 Action 契约

```csharp
public sealed record Precondition(DomainContractRef Contract, DomainObject Arguments);
public sealed record ExpectedEffect(string Kind, DomainObject Arguments);
public sealed record ExpectedEffects(DomainContractRef Contract, IReadOnlyList<ExpectedEffect> Effects);

public sealed record ActionProposal(
    ActionType ActionType,
    DomainObject Parameters,               // 参数契约由 Action Catalog 注册校验
    ObservationId BasedOnObservationId,
    ProjectionRevision BasedOnProjectionRevision,
    IReadOnlyList<Precondition> Preconditions,
    ExpectedEffects ExpectedEffects);

public sealed record PolicyRef(string StrategyId, int Version);
public enum DecisionGateOutcome { AcceptedForAction, Rejected }
public sealed record DecisionReason(string Code, string Message, DomainObject? Data = null);

public sealed record DecisionRecord(
    DecisionId Id,
    ActionProposal Proposal,
    PolicyRef Policy,
    int DeterministicSeed,                 // 由运行环境输入并持久化，供 Replay 固定策略随机性
    TriggerContext? Trigger,               // 触发来源；非调度触发的策略决策为 null
    IReadOnlyList<DecisionReason> PriorFeedback, // 宿主在调用策略前传入的纯数据反馈快照
    string InputSha256,                    // 调用策略时使用的 StrategyContext 输入摘要，Replay 校验重建一致性
    DecisionGateOutcome Outcome,
    IReadOnlyList<DecisionReason> Reasons,
    UtcInstant DecidedAt,
    ActionId? ActionId);                   // 仅 AcceptedForAction 时存在

public enum ActionStatus
{
    Proposed, Validating, Accepted, Dispatched, AwaitingObservation,
    Verifying, Confirmed, Rejected, Failed, Cancelled, Indeterminate
}

public sealed record ActionBaseline(
    ProjectionRevision Revision, RemotePosition? RemotePosition,
    ObservationId? LastSnapshotId, ObservationId? LastObservationId,
    GameState GameState);

public sealed record DispatchIntent(
    ActionId ActionId, ActionType ActionType, DomainObject Parameters,
    string RequestSha256, UtcInstant CreatedAt);

public sealed record ActionRecord(
    ActionId Id,
    DecisionId DecisionId,
    ActionType ActionType,
    DomainObject Parameters,
    ObservationId BasedOnObservationId,
    ProjectionRevision BasedOnProjectionRevision,
    IReadOnlyList<Precondition> Preconditions,
    ExpectedEffects ExpectedEffects,
    ActionBaseline Baseline,
    ActionStatus Status,
    ActionStatus? FinalStatus,             // 仅在 CONFIRMED/FAILED/REJECTED/CANCELLED 时非空
    UtcInstant CreatedAt,
    UtcInstant UpdatedAt,
    UtcInstant? DispatchTime,              // 进入 DISPATCHED 的提交时间
    UtcInstant? VerificationDeadline,
    VerificationId? LatestVerificationId,
    IReadOnlyList<ObservationId> VerificationObservationIds,
    DispatchReceiptId? LatestDispatchReceiptId, // 唯一派发尝试的回执；未收到时为 null
    int DispatchAttemptCount,              // 自动路径恒为 0 或 1；约束 attempt_count <= 1
    long RowVersion);

public sealed record ActionTransition(
    ActionId ActionId, long Sequence, ActionStatus From, ActionStatus To,
    UtcInstant OccurredAt, string ReasonCode, DomainObject Evidence);
```

`ActionRecord` 包含任务要求的全部字段；`DispatchIntent` 与 `Baseline` 是支持恢复/验证的补充不可变字段。`BasedOnProjectionRevision` 保留决策时基础；`Baseline` 是派发前原子捕获的凭据，恢复验证使用它。两者不混用。

### 4.1 前置条件与行动目录

```csharp
public enum PreconditionResult { Satisfied, Unsatisfied, Unknown }
public interface IPreconditionEvaluator {
    string ContractId { get; }
    int ContractVersion { get; }
    PreconditionResult Evaluate(DomainObject arguments, StateProjection projection);
}

public sealed record ActionTypeDefinition(
    ActionType ActionType, DomainContractRef ParameterContract,
    TimeSpan VerificationTimeout, bool AllowedInNormalMode, bool RequiresNormalMode);
public interface IActionCatalog {
    bool TryGet(ActionType type, out ActionTypeDefinition definition);
    bool TryGetPreconditionEvaluator(DomainContractRef contract, out IPreconditionEvaluator evaluator);
}
```

`Unknown` 与 `Unsatisfied` 都不能准入派发。`ActionTypeDefinition` 不包含任何行动执行逻辑；执行只通过 `IActionExecutor`。

## 5. Verification 契约

```csharp
public sealed record VerificationContext(
    ActionRecord Action,
    ActionBaseline Baseline,
    StateProjection Current,
    IReadOnlyList<Observation> Evidence,   // 按 IngestSequence 升序，含原始载荷引用
    DispatchReceiptRecord? Receipt,        // 该行动唯一派发尝试的持久化回执（若有）
    IReadOnlyList<StatePath> UnexpectedlyChangedPaths,
    UtcInstant EvaluatedAt,
    bool DeadlineReached);

public enum EffectObservation { ExpectedStateObserved, PartiallyObserved, NotObserved, Conflicting, Unknown }
public enum CausalityAssessment
{
    ProvenByAuthoritativeLink,     // 可信远端回执/相关 ID 等直接证据
    ProvenByExplicitExclusion,     // 按注册规则排除了其它原因（如独占控制下的完整证据）
    Unproven,                      // 观察到相关变化，但无法证明由该行动引起
    Excluded,
    NotAssessed
}
public enum VerificationVerdict { Confirmed, Failed, NeedMoreEvidence, Indeterminate }

public sealed record VerificationResult(
    VerificationVerdict Verdict,
    EffectObservation ObservedEffects,
    CausalityAssessment Causality,
    IReadOnlyList<VerificationProof> Proofs, // Failed 需有失败证明；NonExecution 用于经验证的取消
    IReadOnlyList<DecisionReason> Reasons,
    IReadOnlyList<StatePath> UnexpectedPaths,
    IReadOnlyList<ObservationId> SupportingObservationIds);

public enum VerificationProofKind { ExecutionFailure, NonExecution }
public abstract record EvidenceRef;
public sealed record ObservationEvidence(ObservationId Id) : EvidenceRef;
public sealed record DispatchReceiptEvidence(DispatchReceiptId Id) : EvidenceRef;
public sealed record VerificationProof(
    VerificationProofKind Kind, IReadOnlyList<EvidenceRef> Evidence, DomainObject Data);

public sealed record VerificationRecord(
    VerificationId Id, ActionId ActionId, PolicyRef Verifier,
    VerificationResult Result, UtcInstant EvaluatedAt);

public interface IActionVerifier {
    PolicyRef Policy { get; }
    bool IsRelevant(ActionRecord action, Observation observation, StateProjection current);
    VerificationResult Evaluate(VerificationContext context);
}
```

### 5.1 四种必须区分的判断

| 判断 | 结构化表达 | 默认状态结果 |
| --- | --- | --- |
| 观察到预期状态 | `ObservedEffects = ExpectedStateObserved`，但 `Causality = Unproven/NotAssessed` | 不得直接 `CONFIRMED`；进入 `INDETERMINATE`（除非验证器给出因果证明/失败证明） |
| 确认行动成功 | `Verdict = Confirmed`，同时 `ObservedEffects = ExpectedStateObserved` 且 `Causality` 为 `ProvenByAuthoritativeLink` 或 `ProvenByExplicitExclusion` | `CONFIRMED` |
| 观察到相关变化但无法证明因果 | `ObservedEffects` 为 `ExpectedStateObserved/PartiallyObserved`，`Causality = Unproven` | `INDETERMINATE` |
| 结果无法确定（证据不足/冲突） | `Verdict = Indeterminate`；`ObservedEffects = Unknown/Conflicting` 或 `DeadlineReached` | `INDETERMINATE` |

**Core 的硬守卫**：协调器拒绝把“只观察到预期状态但没有因果依据”的结果提升为 `CONFIRMED`；非法组合按 `Indeterminate` 处理并记录 `VerificationContractViolation` 审计（验证器实现错误不能变成错误的成功结论）。`NeedMoreEvidence` 仅在未到截止时间时回到 `AWAITING_OBSERVATION`。`Failed` 只能来自验证器给出的失败证明（例如权威回执明确拒绝且确认无效果，或观察到效果不可能再发生）；仅超时不是失败证明。若已持久化的 `Receipt.Kind = NotExecuted`，任何 `Confirmed` 都与“适配器明确保证未执行且不会再执行”矛盾：硬守卫降级为 `INDETERMINATE` 并记违约，除非先取得可核验的相反权威证据。

验证器是可替换的纯逻辑：只读 `VerificationContext`，不可调用 Adapter/仓储/时钟。`UnexpectedlyChangedPaths` 由 Core 比较 `Baseline.GameState` 与当前投影并排除行动声明的可观察作用域（若契约提供了作用域）后得到；验证器必须在结果中解释或列为未解决。未解释的意外变化不能确认成功。

## 6. 调度与审计契约

```csharp
public enum ScheduleKind { OneShot, FixedInterval, ConditionWatch }
public enum TriggerFireStatus { Claimed, RefreshRequested, Proposing, Completed, Skipped, Expired }
public sealed record ScheduleDefinition(
    ScheduleId Id, ScheduleKind Kind, UtcInstant? DueAt, TimeSpan? Interval,
    DomainContractRef? ConditionContract, PolicyRef TargetPolicy,
    bool Enabled, long Version);

public sealed record TriggerFire(
    TriggerFireId Id, ScheduleId ScheduleId, UtcInstant ScheduledFor,
    UtcInstant ClaimedAt, TriggerFireStatus Status,
    long RefreshWatermarkSequence, ActionId? ActionId);

public sealed record TriggerFireOutcome(
    TriggerFireId Id, TriggerFireStatus Status, long? RefreshObservationSequence,
    ActionId? ActionId, DecisionId? DecisionId, IReadOnlyList<DecisionReason> Reasons);

public interface ITriggerCondition {
    DomainContractRef Contract { get; }
    bool IsSatisfied(StateProjection projection, DomainObject arguments);
}

public interface IScheduler {
    ValueTask<ScheduleId> AddAsync(ScheduleDefinition definition, CancellationToken ct);
    ValueTask CancelAsync(ScheduleId id, CancellationToken ct);
    ValueTask<IReadOnlyList<TriggerFire>> ClaimDueAsync(UtcInstant now, CancellationToken ct);
    ValueTask CompleteFireAsync(TriggerFireOutcome outcome, CancellationToken ct);
    ValueTask RestoreAsync(UtcInstant now, CancellationToken ct); // 过期未完成项、算下一未来时刻
}

public sealed record AuditEvent(
    AuditSequence Sequence, UtcInstant OccurredAt, string EventType,
    string Actor, string? CorrelationId,
    ObservationId? ObservationId, DecisionId? DecisionId, ActionId? ActionId,
    DomainObject Payload);

public interface IAuditRepository {
    ValueTask AppendAsync(AuditEventDraft draft, CancellationToken ct);
    IAsyncEnumerable<AuditEvent> ReadAsync(AuditSequence after, CancellationToken ct);
}
```

`RefreshWatermarkSequence` 是触发时已提交观察的最大序号，之后必须出现更大的提交序号才能评估条件/调用策略。每次触发都通过 Observation Pipeline 拉取/请求新观察，重新检查条件，再由 `IStrategy` 返回新 Proposal。`IScheduler` 不注入 `IActionExecutor`；完成触发只记录结果，不执行行动。

## 7. 外部端口与内部端口

```csharp
public interface IClock {
    UtcInstant UtcNow { get; }
    Task DelayAsync(TimeSpan delay, CancellationToken ct);
}

public interface IObservationSource {
    ValueTask<IReadOnlyList<RawObservationEnvelope>> PullChangesAsync(
        RemotePosition? knownPosition, CancellationToken ct);
    ValueTask<RawObservationEnvelope> FetchSnapshotAsync(CancellationToken ct);
}

public enum DispatchReceiptKind { Accepted, NotExecuted, Ambiguous }
public sealed record DispatchReceipt(
    DispatchReceiptKind Kind, string ReasonCode,
    IReadOnlyList<RawObservationEnvelope> ResponseObservations);

// TX-DispatchReceipt 持久化的回执事实；每个行动最多一条，供验证与恢复使用
public sealed record DispatchReceiptRecord(
    DispatchReceiptId Id, ActionId ActionId, DispatchReceiptKind Kind,
    string ReasonCode, UtcInstant RecordedAt);

public sealed record ActionDispatchRequest(
    ActionId ActionId, ActionType ActionType, DomainObject Parameters,
    string RequestSha256);

public interface IActionExecutor {
    ValueTask<DispatchReceipt> DispatchAsync(ActionDispatchRequest request, CancellationToken ct);
}

// 组合根只用于把同一实例绑定到两个窄端口；Core 模块不得注入此组合接口
public interface IExternalSystemAdapter : IObservationSource, IActionExecutor { }

public interface IStateRepository {
    ValueTask<StateProjection?> GetCurrentAsync(CancellationToken ct);
    ValueTask SaveProjectionAsync(StateProjection expectedOrNull, StateProjection next, CancellationToken ct);
    ValueTask SaveCheckpointAsync(StateCheckpoint checkpoint, CancellationToken ct);
    ValueTask<StateCheckpoint?> GetLatestValidCheckpointAsync(CancellationToken ct);
}

public interface IActionRepository {
    ValueTask<ActionRecord?> GetAsync(ActionId id, CancellationToken ct);
    ValueTask<IReadOnlyList<ActionRecord>> GetNonTerminalAsync(CancellationToken ct);
    ValueTask<ActionId?> GetSlotHolderAsync(CancellationToken ct);
    // AddAsync / TryAcquireSlotAsync / AppendTransitionAsync / LinkEvidenceAsync 等在同一 UnitOfWork 中使用
}

public interface IActionVerifierRegistry {
    bool TryGet(ActionType type, out IActionVerifier verifier);
}

public interface IStrategy {
    PolicyRef Policy { get; }
    ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(StrategyContext context, CancellationToken ct);
}
public sealed record StrategyContext(
    StateProjection Projection, UtcInstant Now, int DeterministicSeed,
    TriggerContext? Trigger, IReadOnlyList<DecisionReason>? PriorFeedback);
public sealed record TriggerContext(TriggerFireId FireId, ScheduleId ScheduleId, UtcInstant ScheduledFor);
```

`IStrategy` 签名中没有任何仓储、Adapter、执行器或服务定位器；StrategyContext 只包含当前一致投影、时间、确定性种子和可选触发信息。需要策略看到的历史/配置必须在宿主调用前作为纯数据快照传入（扩展时只加数据字段，不加能力接口）。

### 7.1 事务与存储端口

```csharp
public interface IUnitOfWork {
    ValueTask<T> ExecuteAsync<T>(
        Func<IUnitOfWorkContext, CancellationToken, ValueTask<T>> work, CancellationToken ct);
    ValueTask<T> ReadAsync<T>(
        Func<IUnitOfWorkContext, CancellationToken, ValueTask<T>> work, CancellationToken ct);
}

public interface IUnitOfWorkContext {
    IObservationStore Observations { get; }
    IStateRepository States { get; }
    IActionRepository Actions { get; }
    IDecisionRepository Decisions { get; }
    IAuditRepository Audit { get; }
    IScheduleRepository Schedules { get; }
    IOutboxRepository Outbox { get; }
}
```

仓储接口只返回领域类型，不暴露 `DbConnection`/`DbTransaction`/`DbContext`；持久化实现负责 SQL、映射和并发条件更新。完整方法与 SQLite 表映射见 [04 · 持久化、恢复与重放](04-persistence-recovery-replay.md)。

### 7.2 其它必要接口

| 接口 | 所在边界 | 说明 |
| --- | --- | --- |
| `IObservationPipeline.IngestAsync(RawObservationEnvelope, CancellationToken)` | Core.Observation | 所有观察唯一入口；返回已提交结果（应用/无变化/隔离/无效） |
| `IObservationPipeline.IngestInboundAsync(InboundObservationId, CancellationToken)` | Core.Observation | 消费持久化 Inbox；同一 InboundId 重复调用幂等返回已提交观察，不再新建观察/再次应用 |
| `IDecisionPipeline.SubmitAsync(ActionProposal, PolicyRef, int seed, CancellationToken)` | Core.Decisions | 执行门禁并在同一事务触发 Action Core 的原子准入 |
| `IActionRuntime` / `ActionDispatcher` | Core.Actions | 管理行动生命周期；只有 `ActionDispatcher` 持有 `IActionExecutor` |
| `IVerificationCoordinator` | Core.Verification | 在观察提交或截止时间到达后执行验证并落库 |
| `IRecoveryManager.RecoverAsync(CancellationToken)` | Core.Recovery | 启动恢复阶段机；只读 Adapter + 证据验证 |
| `IReplayEngine.RunAsync(ReplayRequest, CancellationToken)` | Core.Replay | 独立只读组合；输出 `ReplayReport`，不写运营表 |
| `IGameStateSchema` | Contracts.State | schema 版本/路径/类型校验和受检增量运算 |
| `IDerivedStateProjector` | Contracts.State | 纯函数：`GameState → DerivedState` |
| `IObservationIngress` | Core.Observation | 供 Runtime/恢复/派发回执送入原始观察的窄入口，不暴露状态写方法 |

## 8. 契约级不变量

这些不变量必须由类型、数据库约束和自动化测试共同保护：

1. `Observation.RawPayload` 不可变；任何处理失败都保留原观察与原因。
2. `ProjectionRevision` 只在投影实际变化时递增 1；`RemotePosition` 与 `Revision`/`GameState`/`LastSnapshotId`/`LastObservationId`/`Consistency` 同事务保存。
2a. 由回执得到的原始响应先作为 `InboundObservation` 与行动回执转换同事务落盘，再经 Observation Pipeline 消费；不存在绕过 Pipeline 的回执状态字段写入，也不会在转换提交后因进程退出丢掉已收到的响应。
3. 只有 `FullSnapshot` 能把 `Uninitialized` 或 `RecalibrationRequired` 变回 `Consistent`。
4. `RelativeDelta.RequiredBase` 必须与当前已提交 `RemotePosition` 精确相等；不存在“按接收时间猜基准”。
5. 行动槽位从 `PROPOSED` 持有到 `CONFIRMED/FAILED/REJECTED/CANCELLED`；`INDETERMINATE` 不放槽。
6. 每个行动最多一次 `ACCEPTED → DISPATCHED`，`DispatchAttemptCount <= 1`；`DISPATCHED` 提交前绝不调用执行器。
7. `FinalStatus` 只能取四个已解决终态；终态不可离开；`INDETERMINATE` 不是终态，也不等于失败。
8. `CONFIRMED` 必经 `VERIFYING`，并有一个满足硬守卫的 `VerificationRecord`。
9. Replay 组合中不存在 `IActionExecutor`、Adapter 写路径或可写仓储的注册。
10. Core 与 Contracts 中不出现 `HttpClient`、`DbConnection`、`SqliteConnection`、`dynamic`、`JsonElement` 或任何游戏字段名。
