# Phase 3 · 行动执行与验证：设计与接口

> 状态：实现、测试、文档完成，等待用户审核。范围仅覆盖 Phase 3；恢复、重放与调度仍属于后续阶段。

## 1. 目标与边界

Phase 3 在 Phase 2 的观察/投影基础设施之上补齐行动链路：

- 11 态行动状态机与 18 条允许转换（T1–T18）；非法转换直接拒绝。
- 纯策略提案 → 决策门禁 → 原子准入（占槽、基线、截止时间、派发意图）→ 提交后单次派发。
- 回执分类与持久化 Inbox：`Accepted` 只代表发送被接受；`NotExecuted` 才可判定失败；`Ambiguous`/异常/超时进入 `INDETERMINATE`。
- 可替换纯 `IActionVerifier`；Core 只负责收集证据、计算意外变化路径、执行硬守卫并原子提交状态/证据/验证记录。
- 虚构 Fake 世界提供 `BuyItem`、`GainExperience` 及故障注入，用于跑通成功、失败、不确定、超时、丢回执、无因果证据和活动加赠。

不在本阶段实现：Phase 4 的启动对账/崩溃恢复、Replay/检查点、Phase 5 的持久化调度与真实游戏接入。当前运行时仍标注 `readiness=host-skeleton`。

## 2. 模块与依赖方向

| 程序集 | Phase 3 新增/修改 | 职责 |
| --- | --- | --- |
| `Contracts` | `Actions/ActionContracts.cs`、`Decisions/DecisionContracts.cs`、`Verification/VerificationContracts.cs`、`Persistence/ActionPersistenceContracts.cs`、`Observation` 与 `Persistence` 增量 | 强类型行动/决策/验证/回执/回执记录/Inbox/策略与仓储端口；仅依赖 BCL |
| `Core` | `Actions/`（状态机、请求哈希、审计助手、派发器）、`Decisions/DecisionPipeline.cs`、`Verification/VerificationCoordinator.cs`、`Observation/ObservationPipeline.cs` | 纯判定、事务性准入、单次派发、Inbox 幂等消费、验证硬守卫与截止处理 |
| `Persistence.Sqlite` | `Migrations/0002_phase3.sql`、`SqliteActionRepository`、`SqliteDecisionRepository`、`SqliteInboundObservationStore` | 原子保存行动聚合、槽位唯一、只追加历史与证据、Inbox 消费标记 |
| `FakeAdapter` | `FakeExternalSystem.cs`、`FakeActionBehavior.cs` | 虚构外部系统实现 `IExternalSystemAdapter`（观察源 + 执行器）；仅用 BCL |
| `Simulation` | `FakeActionContracts`（位于 `FakeActionCatalog.cs`）、`FakeActionCatalog`、`FakeActionProposalFactory`、`FakeBalanceAtLeastEvaluator`、`FakeGameStrategy`、`FakeGameVerifier` | 虚构规则、参数/效果校验、纯验证器、纯策略和提案工厂；不引用 Adapter/Persistence |
| `Runtime` | `ActionMaintenanceOptions`、`ActionMaintenanceService`、`StrategyLoopService` | 周期性派发/排空 Inbox/截止扫描，以及调用纯策略和决策管线；只依赖端口 |
| `Host` | `HostApplication.cs`、`HostCli.cs`、`appsettings.json` | 组合根、DI 装配、CLI 开关、演示闭环 |

依赖规则保持不变：Core 不引用 SQLite、HTTP、DI；策略只能看到 `StrategyContext` 并返回 `ActionProposal` 数据，不持有执行器或写仓储；Fake 字段只出现在 FakeAdapter/Simulation/测试。

## 3. 行动状态与转换

`ActionStatus`：`Proposed → Validating → Accepted → Dispatched → AwaitingObservation → Verifying → Confirmed`，以及 `Rejected / Failed / Cancelled / Indeterminate`。

允许边（`ActionStateMachine`）：

| 从 | 到 | 说明 |
| --- | --- | --- |
| Proposed | Validating, Cancelled | T1、T2 |
| Validating | Accepted, Rejected, Cancelled | T3、T4、T5 |
| Accepted | Dispatched, Cancelled | T6、T7 |
| Dispatched | AwaitingObservation, Indeterminate, Failed | T8、T9、T10 |
| AwaitingObservation | Verifying, Indeterminate | T11、T12 |
| Verifying | Confirmed, Failed, AwaitingObservation, Indeterminate, Cancelled | T13–T17 |
| Indeterminate | Verifying | T18（有新相关证据时） |

终态 `Confirmed/Failed/Rejected/Cancelled` 没有出边。`Indeterminate` 不是终态、不写 `FinalStatus`、持续占槽、不自动失败、不自动重试。状态机守卫：进入 `Accepted` 必须有基线且截止时间晚于当前时间；进入 `Dispatched` 必须有身份匹配的非空派发意图且 `DispatchAttemptCount == 0`；每次成功转换版本号 +1、转换序号递增；`Confirmed/Failed` 由 `Verifying` 进入时必须携带 `VerificationId`。非法转换抛出 `InvalidActionTransitionException`，不写任何行。

## 4. 决策门禁与原子准入

`IDecisionPipeline.SubmitAsync(proposal, policy, deterministicSeed)` 在单个 SQLite 写事务内完成：

1. 提案完整性：类型非空、参数/预期效果/前置条件列表非 null、基准观察 ID 非空。
2. 目录检查：`IActionCatalog` 识别行动类型、`AllowedInNormalMode`、参数契约与预期效果契约。
3. 当前投影存在且 `Consistency == Consistent`。
4. 基准最新：`Revision` 与 `LastObservationId` 同时等于当前投影。
5. 全局行动槽空闲（`action_slot.holder_action_id IS NULL`）。
6. 前置条件由注册的 `IPreconditionEvaluator` 求值；缺失求值器或 `Unknown` 不视为满足。

门禁不通过：只写入一条 `DecisionRecord(Outcome=Rejected)` 与 `DecisionRecorded` 审计，不创建 Action。门禁通过但前置条件不满足：在同一事务中创建 Action 并记录 `Proposed→Validating→Rejected` 转换，释放槽位，决策仍记录为 `AcceptedForAction` 并关联 `ActionId`；返回后可查询 Action 得知最终被拒绝。

准入成功时，同一事务写入：`DecisionRecord`、Action 最终为 `Dispatched`、转换 `Proposed→Validating→Accepted→Dispatched`、槽位占用、`ActionBaseline`（投影版本、位置、最后快照/观察、游戏状态）、`VerificationDeadline = 现在 + 行动目录声明的超时`、`DispatchIntent`（请求 SHA-256 与创建时间）与审计事件。事务提交之前不调用执行器；提交前崩溃等于没有发送。

## 5. 派发、回执与持久化 Inbox

`ActionDispatcher.DispatchPendingAsync`：读取槽位持有者；仅当它处于 `Dispatched`、`DispatchAttemptCount == 1`、存在派发意图且请求哈希来自该意图时，才在事务外调用一次 `IActionExecutor.DispatchAsync`。一次准入最多产生一次执行器调用；`Dispatched` 行动永不重新派发。

| 执行器结果 | 状态转换 | 槽位 | 说明 |
| --- | --- | --- | --- |
| `Accepted` | `Dispatched→AwaitingObservation`（T8） | 保留 | 发送被接受不等于执行成功 |
| `NotExecuted` | `Dispatched→Failed`（T10） | 释放 | 仅明确证明未执行且之后也不会执行 |
| `Ambiguous`、超时异常、取消、其他异常 | `Dispatched→Indeterminate`（T9） | 保留 | 原因码保留，异常类型不吞为失败 |

回执在单个事务内持久化为 `dispatch_receipts` 行、行动转换与审计 `DispatchReceiptRecorded`；回执携带的原始响应观察使用新 `InboundObservationId` 原样写入 `inbound_observations`，**只写原始数据，不直接改投影**。事务提交后派发器对每个 Inbound 调用 `IObservationPipeline.IngestInboundAsync`。派发器也提供 `DrainPendingInboundAsync` 供维护循环重试尚未消费的 Inbox。

`ObservationPipeline.IngestInboundAsync(inboundId)`：

- 同一写事务读取 Inbound。若已消费，返回关联的原 Observation 与当前投影，不生成第二条 Observation，不重复写审计。
- 若未消费，按正常观察处理（Normalizer → StateProjector → 插入 Observation → 审计/Outbox → 保存投影），并在提交前写 `consumed_observation_id` / `consumed_at` 与 `InboundObservationConsumed` 审计。
- 事务提交后依次调用已注册的 `IObservationCommittedHandler`；验证协调器就是其中一个。处理器失败不回滚已提交的观察，可由后续派发/截止或维护循环再驱动。
- Inbox 行与 `consumed_observation_id` 的 CHECK 约束保证消费状态成对写入。

## 6. 验证与硬守卫

`IObservationCommittedHandler.OnObservationCommittedAsync` 是所有观察（轮询或 Inbox）提交后的统一入口。`VerificationCoordinator`：

1. 只检查槽位持有者；只有 `AwaitingObservation` 或 `Indeterminate` 才参与验证；终态与 `Dispatched` 不处理。
2. 调用纯 `IActionVerifier.IsRelevant(action, observation, current)` 判断新观察是否相关；相关时把它与已链接证据合并。
3. 在写事务内重新读取行动、当前投影与证据 Observation（按持久化顺序）；计算 `deadlineReached = now >= action.VerificationDeadline`。
4. 计算意外变化：比较基线 `GameState` 与当前 `GameState`，排除 `IActionVerifier.DeclareAffectedPaths(action)` 声明的路径，得到 `UnexpectedlyChangedPaths`。
5. 调用纯 `Evaluate(VerificationContext)`；验证器抛异常时协调器记录合成 `Indeterminate` 结果（原因 `VerifierException`），不使行动卡死或误确认。
6. 执行硬守卫并映射到状态：

`Confirmed` 必要条件（缺一即降级为 `Indeterminate`，原因码 `VerificationContractViolation`）：

- `ObservedEffects == ExpectedStateObserved`；
- `Causality ∈ { ProvenByAuthoritativeLink, ProvenByExplicitExclusion }`；
- 验证器与 Core 计算的意外路径集合为空；
- 当前投影 `Consistency == Consistent`。

`Failed` 必须至少带一个 `AuthoritativeRejection` 或 `NonExecution` 证明（`Proofs`）；否则降级为 `Indeterminate`。`NeedMoreEvidence`：未到截止回到 `AwaitingObservation`；已到截止只进入 `Indeterminate`。其他情况进入 `Indeterminate`。

每次验证都追加一条 `VerificationRecord`（含验证器策略、结果、原因、支持证据、证明、解释偏差），并记录 `Awaiting/Indeterminate → Verifying → 目标` 两次转换、证据链接、审计 `VerificationRecorded`；终态（`Confirmed/Failed`）同一事务释放槽位。`Confirmed` 仅由验证协调器产生，不能由派发回执直接产生。

`IVerificationCoordinator.ProcessDueDeadlinesAsync`：扫描非终态行动，对已过截止的 `AwaitingObservation` 使用已有证据并带 `DeadlineReached=true` 运行验证；超时最多进入 `Indeterminate`，不会自动变成 `Failed`。`Indeterminate` 没有自动转换路径，只有新观察触发 T18 验证后才能改变。

### 已解释偏差与活动加赠

`VerificationResult.ExplainedDeviations` 是可选的已解释偏差列表（来源、原因码、说明、细节）。Fake 验证器支持 `BuyItem` 的虚构促销：权威 `actionSucceeded` 事件带 `bonusItems` 和 `promotionId`，且实际 Items 变化等于 `quantity + bonusItems`、Balance 扣款等于 `10 * quantity` 时，可以 `Confirmed` 并附 `ExplainedDeviation(ReasonCode=ExplainedDeviation)`；没有权威解释的多余到账保持 `Indeterminate`（原因 `UnexplainedDeviation` / `CausalityUnproven`），不会冒认成功。该机制只落在虚构 Fake 验证器，Core 只验证因果、效果与无意外路径。

## 7. 契约与端口速查

| 契约 | 位置 | 用途 |
| --- | --- | --- |
| `ActionType`、`ActionStatus`、`Precondition`、`ExpectedEffects`、`ActionProposal`、`ActionBaseline`、`DispatchIntent`、`ActionRecord`、`ActionTransition` | `Contracts/Actions/ActionContracts.cs` | 行动领域的不可变数据 |
| `DispatchReceiptKind`、`DispatchReceipt`、`ActionDispatchRequest`、`IActionExecutor` | 同上 | 派发请求与执行器回执 |
| `ActionTypeDefinition`、`IActionCatalog`、`PreconditionEvaluation`、`IPreconditionEvaluator` | 同上 | 目录、参数/效果校验与前置条件端口 |
| `PolicyRef`、`DecisionGateOutcome`、`DecisionReason`、`DecisionRecord`、`StrategyContext`、`IStrategy` | `Contracts/Decisions/DecisionContracts.cs` | 决策审计与纯策略端口 |
| `VerificationVerdict`、`EffectObservation`、`CausalityAssessment`、`VerificationProof`、`ExplainedDeviation`、`VerificationResult`、`VerificationContext`、`VerificationRecord`、`IActionVerifier` | `Contracts/Verification/VerificationContracts.cs` | 可替换验证器与验证证据 |
| `InboundObservation`、`IObservationCommittedHandler`、`IObservationPipeline.IngestInboundAsync` | `Contracts/Observation/ObservationContracts.cs` | 持久化 Inbox 与提交后观察钩子 |
| `ActionSaveRequest`、`IActionRepository`、`IDecisionRepository`、`IInboundObservationStore` | `Contracts/Persistence/ActionPersistenceContracts.cs` | 行动聚合持久化、查询与 Inbox 消费端口 |
| `IExternalSystemAdapter` | `Contracts/Adapters/IExternalSystemAdapter.cs` | 同时实现 `IObservationSource` 与 `IActionExecutor` 的外部系统标记端口 |

`ActionSaveRequest` 是行动持久化的唯一写入口：一次调用原子写入/更新 Action、追加转换、链接新证据、验证记录、回执、Inbox、占用/释放槽位。更新使用 `WHERE action_id = ? AND row_version = ?` 的乐观并发；写入返 0 行抛 `PersistenceConcurrencyException`。

## 8. SQLite 迁移 `0002_phase3.sql`

在 Phase 2 表之上新增（不修改 0001）：

| 表 | 关键内容与约束 |
| --- | --- |
| `decisions` | 决策 ID 主键、提案/策略/原因 JSON、outcome、时间、可空唯一 `action_id`；禁止 UPDATE/DELETE（触发器） |
| `actions` | 最终行动行；`final_status` 与终态状态成对 CHECK；`dispatch_attempt_count BETWEEN 0 AND 1`；一个部分唯一索引保证至多一个 `final_status IS NULL` 的非终态行动 |
| `action_transitions` | `(action_id, sequence)` 主键、from/to/reason/evidence JSON；只追加 |
| `action_evidence` | `(action_id, observation_id)` 主键外键到 `observations`；只追加 |
| `action_slot` | 单行 `slot_id = 1 CHECK` 的 `holder_action_id`，可空外键到 actions；初始为空 |
| `dispatch_receipts` | 每个行动最多一条回执（`action_id UNIQUE`），kind CHECK；只追加 |
| `inbound_observations` | 自增顺序、唯一 `inbound_id`、原始 envelope JSON、`consumed_observation_id` 与 `consumed_at` 成对 CHECK；只追加 envelope，仅允许写入消费列 |
| `verification_records` | 验证 ID 主键、行动外键、验证器 ID/版本、结果 JSON；只追加 |

`schema_migrations` 将已有数据库从版本 1 推进到版本 2；`0002` 嵌入程序集并在 `EnsureCreated` 时执行一次。

## 9. Fake 世界与故障注入（仅虚构场景）

- `BuyItem(quantity)`：`quantity` 为整数且 1..目录上限；单价 10；成功实际变化 `AccountBalance -= 10 * quantity`、`ItemCount += quantity`；前置条件 `BalanceAtLeast(minimum=10*quantity)`；声明受影响路径 Balance/ItemCount。
- `GainExperience(amount)`：`amount` 为正整数；成功实际变化 `PlayerLevel += amount`；声明受影响路径 PlayerLevel。
- `FakeActionProposalFactory` 从当前投影生成基准正确的提案；`FakeGameStrategy`：Items < 5 且 Balance ≥ 10 时买 1 件，否则 Level < 3 时升 1 级，否则空提案。Host 默认初始为 Balance=1000、Items=3、Level=1，因此闭环应为 2 次 BuyItem + 2 次 GainExperience，最终 980/5/3。
- `FakeExternalSystem.DispatchAsync` 支持 `FakeActionBehavior`：`Succeed`、`RejectWithoutEffect`、`ExecuteButReject`、`LoseResponseAfterApply`、`TimeoutAfterApply`、`TimeoutWithoutApplying`、`SucceedWithoutCausalProof`、`EventOnlyThenState`、`SucceedWithBonus`。`NextActionBehavior` 在测试中设置；默认 `Succeed`。
- 故障行为仍只在内存 Fake 世界中模拟：丢回执/执行后超时的响应被放入 Adapter 的待轮询队列，供后续 `PullChangesAsync` 观察；这不是进程崩溃恢复。`SucceedWithoutCausalProof` 只产生无 ActionId 的状态观察，用来验证“看到预期状态但因果未证不能 Confirmed”。

## 10. 运行时装配与 CLI

`HostApplication.ConfigureRuntime` 绑定 `Actions` 配置节（`MaintenanceInterval`、`StrategyInterval`，均在 50ms–1min）并注册两个 hosted service：

- `ActionMaintenanceService`：按维护周期调用派发待发行动、排空 Inbox、处理到期验证截止；异常仅记日志并在下个周期重试。
- `StrategyLoopService`：槽位空闲且投影一致时调用 `IStrategy.ProposeAsync`，把提案交给 `IDecisionPipeline`；被门禁拒绝的提案记录拒绝日志，不抛错。

新增 CLI 开关：`--action-interval <hh:mm:ss>` → `Actions:MaintenanceInterval`，`--strategy-interval <hh:mm:ss>` → `Actions:StrategyInterval`。默认 `appsettings.json` 为 1s；演示可覆盖为 200ms。

## 11. 测试映射摘要

- `Core.Tests`：状态机全 11×11 转换矩阵、终态无出边、派发至多一次、守护条件；Fake 验证器的四类判定、因果不足、意外变化路径、加赠解释、截止边界。
- `Persistence.Tests`：迁移版本推进到 2、表存在、外键与只追加约束；原有 SQLite 并发/回滚守卫保持通过。
- `Integration.Tests`：真实 SQLite + FakeAdapter + Pipeline + Coordinator 全链路，包括成功、前置条件拒绝、门禁拒绝、明确失败、丢回执/执行后超时后经轮询确认、无证据超时保持不确定且不重派、执行后权威拒绝、预期状态无因果不确认、截止转不确定、并发提案只有一个获准、Inbox 只消费一次、加赠确认/无解释不确认、协调器将违规 Confirmed 降级，以及 Host 假策略四条行动闭环。
- `Architecture.Tests`：新增策略隔离守卫——Simulation 不得引用执行器/写仓储/FakeAdapter/SQLite；Core/Contracts 不得出现虚构字段名；无动态/宽松 JSON 字段类型与可变静态状态。
