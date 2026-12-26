# 03 · 状态机与判定规则

> 状态：Phase 0 评审稿。本文给出必须由实现和测试逐条兑现的判定表；任何未列出的行动转换都是非法转换。

## 1. 状态家族

| 状态机 | 取值 | 所有者 |
| --- | --- | --- |
| 投影一致性 | `Uninitialized → Consistent ⇄ RecalibrationRequired → Consistent` | State Core |
| 行动生命周期 | 11 个 `ActionStatus` | Action Core |
| 验证结论 | `Confirmed / Failed / NeedMoreEvidence / Indeterminate` | Verification Core |
| 运行时生命周期 | `Created → Starting → Recovering → Ready → Stopping → Stopped` | Runtime |
| 调度触发 | `Claimed → RefreshRequested → Proposing → Completed / Skipped / Expired` | Scheduler |
| 重校准 | 由 `ConsistencyStatus = RecalibrationRequired` 驱动，不是独立可变字段 | State Core + Outbox |

## 2. State Core 应用判定

### 2.1 更新语义

| 更新 | 含义 | 对投影的影响 |
| --- | --- | --- |
| `FullSnapshot` | 远端状态的完整、权威视图 | 只能单独作为状态更新；替换整个 `GameState` 与远端位置，并可初始化/解除重校准 |
| `AbsoluteSet` | 某路径的绝对新值 | 可直接覆盖该路径；若带 `ExpectedBasePosition`，基准必须等于当前提交位置 |
| `RelativeDelta` | 某路径相对某个精确基准的增减 | 仅当 `RequiredBase` 等于当前 `RemotePosition` 时按 schema 运算；否则隔离并重校准 |
| `EventUpdate` | 外部发生的事实/通知 | 不直接改投影，只持久化并作为验证/调度的观察证据 |

**绝对值优先**：同一路径只要出现至少一个绝对值（`FullSnapshot` 或 `AbsoluteSet`），该路径上的全部 `RelativeDelta` 都被标记为 `Suppressed(AbsoluteDominates)`，不校验其基准、不执行其运算、不再叠加到绝对值上。多个绝对值同路径：值相等则去重为一个；值不等则整批冲突。

### 2.2 `Decide(current, observation)` 判定顺序

1. **Schema 校验**：`observation.Schema` 必须等于当前投影 schema；未初始化时等于运行时注册的活动 schema。版本不一致不自动迁移，整批隔离并重校准。`FullSnapshot.State.Schema` 也必须一致。
2. **完整快照排他**：若更新中含 `FullSnapshot` 且还含任何 `AbsoluteSet`/`RelativeDelta`，整批无效并隔离（允许同时带 `EventUpdate`，事件单独记录）。
3. **有效状态更新集合为空**（仅事件）：观察照常持久化/审计/触发验证唤醒；投影完全不变，`Revision`、`LastObservationId` 不变，处理结果为 `AppliedNoChange`。若当前未初始化或处于重校准，仅事件不改变一致性。
4. **未初始化**：仅 `FullSnapshot` 可以初始化；其他状态更新整批隔离，不创建部分投影，并请求快照。
5. **当前为 `RecalibrationRequired`**：仅 `FullSnapshot` 可以恢复 `Consistent`；事件仍只记审计；其他状态更新整批隔离，保持重校准，不重复递增 revision、不重复请求快照。
6. **当前为 `Consistent` 且为完整快照**：校验通过后以快照整体替换 `GameState`、`RemotePosition = observation.ResultPosition`、`LastSnapshotId = LastObservationId = id`。
7. **普通批次的路径归并**：按 `StatePath` 归并；校验每条路径在活动 schema 中可写、类型正确。对每路径应用第 2.1 节的绝对值优先规则。
8. **剩余 DELTA 的基准**：每个未被抑制的 `RelativeDelta` 的 `RequiredBase` 必须非空且精确等于当前 `projection.RemotePosition`（当前值为 null 即无已知基准）；所有剩余 DELTA 的 `RequiredBase` 必须一致。任一不满足 → 整批冲突隔离。**绝不**用 `ReceivedAt`、本地 revision、观察序号推测基准。
9. **带声明基准的 ABS**：若 `AbsoluteSet.ExpectedBasePosition != null`，它必须精确等于当前 `projection.RemotePosition`；否则整批冲突隔离。未声明基准的 ABS 是“当前绝对事实”，在当前一致投影上覆盖。
10. **原子计算**：在 `GameState` 的不可变副本上，先写全部归并后的绝对值，再对无绝对值的路径依次执行受检 DELTA（schema 运算）。出现类型错误、溢出、路径不存在或任何失败 → 放弃整个副本，整批隔离。绝不允许部分路径写入。
11. **位置与结果**：只要有状态更新被接受，新 `RemotePosition = observation.ResultPosition`（可以为 null，表示与本地投影匹配的远端位置未知）。`LastObservationId = id`；若使用完整快照，`LastSnapshotId = id`。仅事件不会改 `RemotePosition`。
12. **无变化提交**：若第 10 步后的 `GameState`、`RemotePosition`、`Consistency` 均与旧投影相同（例如重复的同一绝对值、且 `ResultPosition` 未变），结果为 `AppliedNoChange`：不递增 `ProjectionRevision`，不改 `LastObservationId`，仍保留观察和审计。位置变化或状态变化都算投影变化。
13. **有变化提交**：`ProjectionRevision` 加 1；在同事务内从新 `GameState` 重算 `DerivedState`；原子保存下一投影。

### 2.3 冲突隔离

任何被拒绝/隔离的状态批次都遵守：

- **旧投影不污染**：`GameState`、`RemotePosition`、`LastSnapshotId`、`LastObservationId` 保持最近一次可信值；不得应用冲突批次的任何字段或位置。
- **标记不可信**：若原一致性为 `Consistent`，同事务改为 `RecalibrationRequired`，`Revision` 加 1（一致性变化也是投影变化）。如果已经是 `RecalibrationRequired` 或 `Uninitialized`，不再递增 revision。
- **保留证据**：原始载荷、标准化结果、`ProjectionConflict(Code, Message, Paths, ...)`、对应审计事件与观察记录必须提交；即使之后不再使用这些更新，重放/排障仍可见。
- **请求重校准**：当且仅当本次使投影进入 `RecalibrationRequired`（或未初始化时收到需要基准的更新）时，在同一事务写入一次 `RecalibrationRequested` Outbox。轮询继续；后续重复冲突不会造成请求风暴。
- **阻断策略**：策略评估和行动准入要求 `Consistency == Consistent`。重校准期间不得根据不可信投影提出或准入行动；未完成行动的验证等待快照，不自动失败。

### 2.4 为什么这些规则满足要求

| 情形 | 结果 |
| --- | --- |
| 重复 DELTA | 第一次把位置推进到 `P1`；第二次仍要求 `P0`，与当前 `P1` 不符 → 隔离、不二次应用、触发重校准 |
| 没有位置的 DELTA | 当前 `RemotePosition = null` → 未知基准 → 隔离，不应用 |
| 绝对值与增量同路径 | 绝对值生效，DELTA 被抑制，不重复应用 |
| 同批两个冲突绝对值 | 整批隔离，旧投影保持，触发重校准 |
| 旧基准 DELTA 乱序到达 | `RequiredBase != 当前 RemotePosition` → 隔离，不尝试“追上” |
| 重复完整快照 | 状态和位置相同则 `AppliedNoChange`；仍保存观察/审计 |
| 完整快照与增量混合 | 整批无效并隔离，避免歧义 |
| 观察只含事件 | 只进证据/审计，不改变状态或 revision |
| 无远端版本号 | 绝对值和完整快照仍能工作；DELTA 需要精确基准，否则请求完整快照。框架不编造版本 |

**能力边界（必须如实记录）**：如果远端不支持任何顺序/位置，后来才到达的旧绝对快照或旧 `AbsoluteSet` 在语义上与新绝对事实不可区分。Normalizer/Adapter 可给 `AbsoluteSet` 附带 `ExpectedBasePosition` 让 Core 拒绝过期值；否则周期校准/完整快照是唯一校正手段。这一风险见 [06 · 决策与风险](06-risks-decisions.md)。

### 2.5 一致性状态转换

```mermaid
stateDiagram-v2
    [*] --> Uninitialized
    Uninitialized --> Consistent: FullSnapshot 应用成功
    Consistent --> Consistent: 合法更新 / 无变化
    Consistent --> RecalibrationRequired: 任意冲突 / 无效状态批次 / 状态标准化失败
    RecalibrationRequired --> RecalibrationRequired: 非快照更新被隔离 / 仅事件
    RecalibrationRequired --> Consistent: 合法 FullSnapshot
```

## 3. Action 生命周期

### 3.1 总览

```mermaid
stateDiagram-v2
    [*] --> Proposed: 准入事务创建（已占唯一槽位）
    Proposed --> Validating: 开始前置条件/约束校验
    Proposed --> Cancelled: 派发前取消（无外部写）
    Validating --> Accepted: 全部前置条件满足
    Validating --> Rejected: 前置条件不满足/未知/基础过期
    Validating --> Cancelled: 派发前取消
    Accepted --> Dispatched: 写意图+行动槽位原子提交，随后单次调用
    Accepted --> Cancelled: 派发前取消（无外部写）
    Dispatched --> AwaitingObservation: 回执 Accepted
    Dispatched --> Indeterminate: 回执 Ambiguous/异常/超时/恢复发现遗留
    Dispatched --> Failed: 回执 NotExecuted（证明未执行且不会再执行）
    AwaitingObservation --> Verifying: 相关新观察/截止到达且验证器可用、投影一致
    AwaitingObservation --> Indeterminate: 截止到达但无法启动验证/恢复发现遗留
    Verifying --> Confirmed: 硬守卫满足的成功验证
    Verifying --> Failed: 失败证明成立
    Verifying --> AwaitingObservation: NeedMoreEvidence 且未到截止
    Verifying --> Cancelled: 已核实 NonExecutionProof 且人工取消
    Verifying --> Indeterminate: 无法确认/因果未证/证据冲突/截止/恢复发现遗留
    Indeterminate --> Verifying: 新证据或恢复对账，且验证器可用、投影一致
```

`Confirmed`、`Failed`、`Rejected`、`Cancelled` 是**已解决终态**，没有出边，不持有槽位。`Indeterminate` 是**未解决保留态**：没有自动出边，永远持有槽位，直到新证据把它送回 `Verifying`。所有边都必须由转换函数检查，不允许调用方直接赋值 `Status`。

### 3.2 合法转换表

| # | From → To | 触发/守卫 | 持久化副作用 |
| --- | --- | --- | --- |
| T1 | `PROPOSED → VALIDATING` | 已取得唯一槽位；行动目录识别 `ActionType`；开始校验 | 转换记录；枚举合法前置条件 |
| T2 | `PROPOSED → CANCELLED` | 未调用过执行器；宿主停止/人工撤销 | `FinalStatus=CANCELLED`；释放槽位 |
| T3 | `VALIDATING → ACCEPTED` | 所有前置条件评估为 `Satisfied`；模式允许；投影仍 `Consistent`；`BasedOnProjectionRevision` 与 `LastObservationId` 仍等于当前；槽位由本行动持有 | 转换记录；保存捕获的 `ActionBaseline` 与 `VerificationDeadline` |
| T4 | `VALIDATING → REJECTED` | 任一前置条件 `Unsatisfied/Unknown`、目录/参数不合法、模式不允许、基础过期或投影不一致 | `FinalStatus=REJECTED`；释放槽位；原因码 |
| T5 | `VALIDATING → CANCELLED` | 派发前取消/停止 | `FinalStatus=CANCELLED`；释放槽位 |
| T6 | `ACCEPTED → DISPATCHED` | 仍在 `Normal` 模式；槽位仍由本行动持有；基础 revision/observation 未变、前置条件仍满足；`DispatchAttemptCount=0`；持久化 `DispatchIntent` 与请求哈希；**先提交此转换** | `DispatchTime=now`；`DispatchAttemptCount=1`；审计事件 `ActionDispatchedIntent` |
| T7 | `ACCEPTED → CANCELLED` | 未调用执行器；基础过期/模式切换/停止/人工取消 | `FinalStatus=CANCELLED`；释放槽位 |
| T8 | `DISPATCHED → AWAITING_OBSERVATION` | 执行器返回 `DispatchReceiptKind.Accepted`；同一事务写 `DispatchReceiptRecord` + 响应观察入持久化 Inbox + 本转换；响应随后只经 Pipeline 消费 | 转换记录；`DispatchReceiptRecord` + Inbox 项 + 消费 Outbox；回执观察不能直接改状态 |
| T9 | `DISPATCHED → INDETERMINATE` | 回执 `Ambiguous`（同一事务写 `DispatchReceiptRecord`）；抛出超时/取消/任何传输异常（无回执记录）；或启动恢复发现停在此状态 | 有回执时写 `DispatchReceiptRecord`；转换记录；`FinalStatus=null`；**保留槽位** |
| T10 | `DISPATCHED → FAILED` | 回执 `NotExecuted`：适配器明确证明请求未生效且之后不可能生效；同一事务写 `DispatchReceiptRecord` | `FinalStatus=FAILED`；释放槽位；不重试 |
| T11 | `AWAITING_OBSERVATION → VERIFYING` | 收到相关观察（`IsRelevant`）或验证截止时间到达；行动类型已注册验证器且当前投影为 `Consistent` | 转换记录；汇集相关证据引用；在同一写事务内调用验证器并按 T13–T17 落结论 |
| T12 | `AWAITING_OBSERVATION → INDETERMINATE` | 启动恢复发现遗留 `AWAITING_OBSERVATION`；或截止到达但无法启动验证（无注册验证器/投影不一致） | 保留槽位；后续证据/恢复快照到达后按 T18 处理 |
| T13 | `VERIFYING → CONFIRMED` | 验证器返回 `Confirmed`；硬守卫：`ObservedEffects=ExpectedStateObserved` 且 `Causality ∈ {ProvenByAuthoritativeLink, ProvenByExplicitExclusion}`；无未解释的意外变化；投影为 `Consistent` | 保存 `VerificationRecord`；`FinalStatus=CONFIRMED`；释放槽位 |
| T14 | `VERIFYING → FAILED` | 验证器返回 `Failed` 并提供失败证明（如权威拒绝回执、无效果且不可能再发生）；不满足 T17 的显式取消 + `NonExecution` 证明组合 | 保存 `VerificationRecord`；`FinalStatus=FAILED`；释放槽位 |
| T15 | `VERIFYING → AWAITING_OBSERVATION` | 验证器返回 `NeedMoreEvidence` 且 `now < VerificationDeadline`；等待期间继续轮询 | 保存本轮 `VerificationRecord`；保留槽位 |
| T16 | `VERIFYING → INDETERMINATE` | 验证器返回 `Indeterminate`；或返回 `Confirmed` 但不满足硬守卫（降级并记违约审计）；或 `NeedMoreEvidence` 但截止已到 | 保存本轮 `VerificationRecord`（若有）；保留槽位 |
| T17 | `VERIFYING → CANCELLED` | 验证器给出并保存 `NonExecutionProof` 且存在操作员/运行时显式取消请求（与 T14 同时满足时优先 T17）；非执行证明与证据被记录 | `FinalStatus=CANCELLED`；释放槽位 |
| T18 | `INDETERMINATE → VERIFYING` | 新的相关观察（含迟到回执/恢复快照证据）到达，或恢复对账/操作员请求重新验证；行动类型已注册验证器且投影为 `Consistent` | 转换记录；**不**再次调用执行器；按 T13–T17 得出或保持结论 |
| T19 | `VERIFYING → INDETERMINATE` | 启动恢复发现遗留 `VERIFYING`（如扩展为分步/异步验证时持久化了该态）；本轮评估未提交，不得假设成功或失败 | 保留槽位；既有证据与尝试记录不清除；后续按 T18 重新验证 |

**非法转换（示例，测试必须逐一断言拒绝）**：任何终态出边；跳过验证直接 `→ CONFIRMED`；`DISPATCHED → ACCEPTED/PROPOSED`；`INDETERMINATE → FAILED/REJECTED/CANCELLED/AWAITING_OBSERVATION`；`AWAITING_OBSERVATION → CONFIRMED/FAILED`；`DISPATCHED → CANCELLED`；`ACCEPTED → REJECTED/FAILED`；同一行动第二次 `ACCEPTED → DISPATCHED`。

**验证事务性**：正常实现中 T11/T18 的“进入 `VERIFYING` → 纯验证 → T13–T17 结论”在一个写事务内完成；验证器抛错/写库失败整体回滚，行动保持原状态，不会留下半评估的 `VERIFYING`。T19 是对未来异步/分步验证或恢复发现遗留态的保守兜底；任何已持久化的 `VERIFYING` 在重启后只能变 `INDETERMINATE`。

### 3.3 槽位与串行

- 槽位是持久化单行 `action_slot(slot_id = 1, holder_action_id)`；唯一且可为空。
- `Action` 创建（`PROPOSED`）与取得槽位、`Decision` 记录、审计、Outbox 在同一事务。槽位已被占用时门禁以 `ActionSlotBusy` 拒绝，记录 `Rejected` 决策，不创建行动。
- 只有 T2/T4/T5/T7/T10/T13/T14/T17 进入已解决终态时，在同一事务中验证 `holder_action_id == 本行动` 并清空槽位。`INDETERMINATE` 绝不清槽。
- 因此最强的全局不变量是：**任意时刻最多存在一个非终态行动**，所以也必然最多一个未解决外部行动。这里不保留待执行行动队列；有行动未解决时新 Proposal 一律拒绝，由 Strategy/Scheduler 之后重新观察、重新提议。
- `AttemptNumber/DispatchAttemptCount` 是数据库约束（`CHECK (dispatch_attempt_count BETWEEN 0 AND 1)`），没有重置路径。

### 3.4 派发回执映射

`NotExecuted` 是执行器对**未生效且之后不可能生效**的派发前拒绝证明（请求未执行，不是行动执行结果）；它按 T10 直接进入 `FAILED`，不产生验证器结论。任何已经执行、可能已执行或结果未知的请求，都只能经观察 + `VERIFYING` 得出 `CONFIRMED/FAILED/INDETERMINATE`，不存在从回执 `Accepted/Ambiguous` 直接成功或失败的路径。

```mermaid
flowchart LR
    A[ActionDispatcher<br/>读取 DISPATCHED 且已提交意图] --> B{调用 IActionExecutor 一次}
    B -- Accepted --> C[AWAITING_OBSERVATION]
    B -- NotExecuted 证明 --> D[FAILED]
    B -- Ambiguous --> E[INDETERMINATE]
    B -- Timeout / OCE / 任意异常 --> E
    E --> F[继续轮询 + 新证据 → VERIFYING]
```

- 回执中的 `ResponseObservations` 不在 ActionRuntime 中解析或直接应用；它们与回执事实在同一事务原样写入 `inbound_observations`（持久化 Inbox）并提交状态转换。
- 提交后 Inbox 消费器调用 `IObservationPipeline.IngestInboundAsync`，在 Pipeline 事务里新建观察（`inbound_id` 唯一）、标记 Inbox 已消费并交给 State Core 应用。崩溃后未消费 Inbox 重新投递，已消费重试幂等返回原观察，不重复新建或应用；回执写库失败时行动仍为 `DISPATCHED`。
- 若回执已返回但写库失败/进程崩溃：状态仍是 `DISPATCHED`，下次恢复按 T9 进入 `INDETERMINATE`，唯一正确性依靠后续完整快照/验证。
- `OperationCanceledException` 只有在调用前就能证明未发送时才算“取消”；调用一旦发生，默认 `Ambiguous → INDETERMINATE`。
- Adapter 可选择实现远端幂等能力，但框架不假设、不利用它自动重发。

### 3.5 超时与截止

- `VerificationDeadline` 在 `ACCEPTED` 时由 `IClock + ActionTypeDefinition.VerificationTimeout` 设定，写入行动记录。
- 到达截止且验证器已注册、投影一致：`AWAITING_OBSERVATION → VERIFYING`（T11）；验证器看到 `DeadlineReached=true`，即便没有新证据也必须评估一次。结果只能是 `Confirmed/Failed`（有充分证据）或 `Indeterminate`；`NeedMoreEvidence` 被映射为 `Indeterminate`（T16）。若截止时无法启动验证（验证器缺失/投影不一致）则按 T12 进入 `INDETERMINATE`。**截止绝不直接映射 `FAILED`**。
- 截止后到达的新观察仍可把 `INDETERMINATE` 送回 `VERIFYING`；这不会发新请求。

### 3.6 状态转换命令的形状

Core 暴露纯函数 `ActionTransitionDecider.Decide(ActionRecord action, ActionCommand command)`，返回 `TransitionPlan` 或 `InvalidTransition`。`ActionRuntime` 只按计划调用仓储与审计，绝不在命令外直接改状态。属性测试将随机生成命令，检查：(a) 非终态行动数 + 槽位持有者总是一致；(b) 无终态出边；(c) 每次转换恰应用于当前行版本；(d) `DISPATCHED` 次数 ≤ 1。

## 4. Decision Pipeline 准入流程

```mermaid
flowchart TD
    S[Strategy 返回 ActionProposal] --> G[Decision Pipeline 门禁]
    G -->|不完整/未知类型/参数契约不符/无预期效果| R[记录 Rejected Decision + 审计]
    G -->|基础 revision 或 LastObservationId 非当前| R
    G -->|投影非 Consistent / 非 Normal 模式 / 槽位忙| R
    G -->|通过| A[同一事务：Decision + Action PROPOSED + 槽位]
    A --> V{Action Core 校验前置条件}
    V -->|Unsatisfied / Unknown| X[Action REJECTED，释放槽位，审计]
    V -->|Satisfied| B[ACCEPTED + 捕获 Baseline/Deadline]
    B --> C[BASED 仍为当前 → DISPATCHED 意图落盘]
    C --> T[提交事务] --> E[事务外调用执行器一次]
```

门禁检查顺序固定：Proposal 结构完整 → `ActionType` 已注册且当前模式允许 → 参数/前置条件/预期效果契约已注册 → `BasedOnProjectionRevision == current.Revision` 且 `BasedOnObservationId == current.LastObservationId` → `current.Consistency == Consistent` → 运行时 `Normal` → 无未解决行动（槽位空闲）。所有拒绝原因写入 `DecisionRecord.Reasons` 与审计；拒绝也保留原始 Proposal 内容。

门禁在写事务中运行；`VALIDATING` 和 `ACCEPTED` 也在此事务内用最新投影评估；`DISPATCHED` 前再次确认基础未变。事务提交后不会再有“已准入但尚未发送、基础却已变化”的窗口。若将来自动路径拆开（人工审批），则 T6 的守卫会在审批后重新检查，过期只能 `CANCELLED`，不能发送。

## 5. Verification 判定规则

### 5.1 触发与证据

- 行动在 `DISPATCHED` 之后，所有通过 Observation Pipeline 提交的观察都会通知 `VerificationCoordinator`。
- 协调器只对当前未解决行动调用注册的 `IActionVerifier.IsRelevant(action, observation, current)`；相关观察 ID 追加到 `ActionRecord.VerificationObservationIds`（幂等、按 `IngestSequence` 排序），原始载荷永不复制/改写。
- 恢复模式（`Recovering`）暂停正常验证；Inbox 消费只应用投影/保留证据，待 R3/R4 最新快照提交后的 R5 再统一验证，不允许用旧投影先宣告结果。
- 若 `IsRelevant` 为真，在正常模式下按 T11（`AWAITING_OBSERVATION → VERIFYING`）或 T18（`INDETERMINATE → VERIFYING`）进入验证并调用 `Evaluate`；进入前要求投影 `Consistent` 且验证器已注册，否则保持等待，截止时按 T12/T16 收敛。一次评估的证据是截至该时点的全部相关观察引用 + 当前投影 + 行动基线与预期效果。
- `VERIFYING` 中不会并发执行同一行动的下一次验证；写串行队列保证同一行动转换有确定顺序。

### 5.2 结果映射与硬守卫

| 验证器 `Verdict` | 附加条件 | 行动转换 | 说明 |
| --- | --- | --- | --- |
| `Confirmed` | 同时 `ExpectedStateObserved`、`Causality` 为两类证明之一、无未解释意外变化、投影一致 | `CONFIRMED`（T13） | 其他情况硬守卫降级 `INDETERMINATE`（T16）并记 `VerificationContractViolation` |
| `Failed` | 失败证明非空（原因码 + 证据引用）；无需 `ObservedEffects=NotObserved` 才能失败（已执行但被远端拒绝也属失败证明） | `FAILED`（T14） | 无证明的“失败”视为 `Indeterminate` |
| `NeedMoreEvidence` | 截止未到且投影一致 | `AWAITING_OBSERVATION`（T15） | 不释放槽位；等待新观察/截止 |
| `NeedMoreEvidence` | 截止已到（投影不一致时按 T12，不进入本表） | `INDETERMINATE`（T16） | 不是失败 |
| `Indeterminate` | 任意 | `INDETERMINATE`（T16） | 保留证据与槽位 |

`VerificationResult.Proofs` 中的 `NonExecution` 证明（附证据引用）是 T17 的必需条件，同时必须存在显式取消请求；没有它不能把已派发行动取消为无效果。若验证器返回 `Failed` 且证明类型是 `NonExecution` 并有取消请求，优先走 T17 `CANCELLED`；否则走 T14 `FAILED`。没有 `Proofs` 的 `Failed` 降级为 `INDETERMINATE`。

### 5.3 预期外变化

1. Core 计算 `Baseline.GameState` 与当前 `GameState` 的差异路径，得到自派发以来观察到的全部变化。
2. 验证器/行动契约声明该行动允许解释的路径范围（例如余额和物品数）；未声明的变化路径全部列为 `UnexpectedlyChangedPaths`。
3. 验证器必须在 `VerificationResult` 中解释或带回这些路径。存在未解释的意外变化时，Core 不允许 `Confirmed`，结果降级/保持 `INDETERMINATE`。
4. 观察到的意外变化**不回滚投影**，因为外部系统才是权威；它阻止的是“把行动宣称为已确认成功”。

### 5.4 超预期到账与活动加赠

- 行动的“预期效果”是**验证器解释的成功条件**，不是 Core 写死的固定差量。例如领奖/购买行动的条件可以是“服务端确认领取成功，且实际到账不少于应得数量”，不要求每个数字恰好相等。
- 若限时活动导致领取 1 个实际到账 3 个：投影必须按外部真实状态记录实际值；验证器在看到权威回执/活动明细并核验行动基线后，可以返回 `Confirmed`，同时记录实际变化量、加赠来源与 `ExplainedDeviation` 原因码。这是已解释的正常超预期，不进入 `INDETERMINATE`。
- 同一路径上超出预期的数量只有被验证规则和证据（回执、活动说明或可验证规则）解释后才可确认；多出的字段变化或超出规则允许范围的异常仍按 §5.3 作为意外变化处理。无法归因、无权威证据或超出业务容忍范围时，默认保守策略不得 `Confirmed`，可按行动验证规则进入 `INDETERMINATE` 或要求复核；**更多绝不自动等于失败，也不自动等于成功**。
- 哪些超额是正常活动、哪些是异常属于具体游戏/活动的验证规则与风险策略，由 Integration/Strategy 注册，不进入 Core。

## 6. 运行时与恢复状态

```mermaid
stateDiagram-v2
    [*] --> Created
    Created --> Starting: Host 启动
    Starting --> Recovering: 迁移/所有权锁成功
    Recovering --> Ready: 恢复清单全部完成且投影 Consistent
    Recovering --> Recovering: 快照不可用/仍不一致（重试，禁用策略与派发）
    Recovering --> Stopping: 停止请求
    Ready --> Ready: 正常轮询/行动/验证；投影冲突时健康降级但不退出 Ready 宿主生命周期
    Ready --> Stopping: 优雅停止/宿主取消
    Starting --> Stopped: 启动失败
    Stopping --> Stopped
```

`Ready` 是宿主生命周期阶段；健康报告另有 `IsReady`，只有在投影 `Consistent`、恢复完成、数据库可写且调度的策略/适配器可用时才为真。冲突导致 `IsReady=false` 并停止接单，但轮询/重校准继续。恢复阶段禁止策略评估、决策准入、派发和调度触发；允许通过只读适配器观察入库、对账，以及在 R3/R4 最新快照提交后于 R5 运行纯验证器，并写恢复/验证审计。详细步骤见 [04 · 持久化、恢复与重放](04-persistence-recovery-replay.md)。

## 7. 调度触发状态

```mermaid
stateDiagram-v2
    [*] --> Claimed: 到期/条件候选，事务内占用 occurrence
    Claimed --> RefreshRequested: 占用时同步写 Outbox 请求刷新
    RefreshRequested --> Proposing: 提交序号 > 触发水位的新观察已提交、投影 Consistent、条件通过
    RefreshRequested --> Skipped: 刷新失败/超时/条件不满足/投影不可信/策略不产生建议/行动槽位忙
    Proposing --> Completed: 新 Proposal 已送 Decision Pipeline（接受或拒绝均算完成）
    Proposing --> Skipped: 策略抛错或基础再次过期（不会直接发外部请求）
    Claimed --> Expired: 崩溃恢复发现该占用尚未完成
    RefreshRequested --> Expired: 崩溃恢复
    Proposing --> Expired: 崩溃恢复
```

- occurrence 主键 `(schedule_id, scheduled_for)`；同一计划同一时刻最多占用一次。`Claimed` 与推进 `NextDueAt`/写审计/写 Outbox 在同一事务。
- 触发后必须观察到 `IngestSequence > RefreshWatermarkSequence` 的新提交，才可评估条件与调用策略；上次遗留的旧状态不算“重新取状态”。
- 条件触发（`ConditionWatch`）额外持久化 `Armed` 状态：触发一次后 `Armed=false`，直到在新观察上条件为假才重新 `Armed=true`，避免同一持续条件反复触发。
- 恢复时所有未完成 occurrence 标为 `Expired` 并审计；默认不补跑停机期间错过的时刻，只计算下一个未来时刻（`OneShot` 错过则不再触发）。不自动从旧触发派发行动。
