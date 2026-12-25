# 04 · 持久化、恢复、调度与重放

> 状态：Phase 0 评审稿。本文冻结事务边界、SQLite 方案、崩溃恢复顺序和 Replay 隔离要求；具体 SQL 在 Phase 2 随迁移脚本一起落地。

## 1. 存储抽象原则

- Contracts 定义仓储端口和 `IUnitOfWork`；领域核心只认识 `IUnitOfWorkContext` 与仓储接口，不认识 `SqliteConnection`、SQL、表名或 `DbTransaction`。
- 每个业务用例恰好一个写事务。事务内完成所有领域变更、审计、Outbox；事务外才做网络调用、等待、读时钟或通知。
- 读取当前投影/行动时以数据库为准；Core 服务不缓存一份可写的“当前状态”。内存通道仅传递“可能有工作”的提示和命令，不是关键事实存储。
- 并发控制双重保险：进程内所有写命令进入单个有界串行通道；SQLite 写事务用 `BEGIN IMMEDIATE` 并以行版本/条件更新防止陈旧写入。
- 不使用通用 `IRepository<T>` 或把聚合序列化成单个大 JSON 行。状态投影是单行原子记录；行动/转换/证据/审计是规范化表，便于约束、查询和审计。内嵌值对象（参数、预期效果、`GameState`）以版本化、带类型标记的 JSON 列保存，并由 Contracts 显式转换器处理。

## 2. 首选实现：SQLite

选用 `Microsoft.Data.Sqlite` 直接实现 Contracts 端口（不使用 EF Core），原因：单进程、低运维、事务语义清晰、可用真实文件做崩溃与故障注入测试。

| 设置/机制 | 方案 | 目的 |
| --- | --- | --- |
| 日志模式 | WAL | 读写并发；观察轮询不被长时间读阻塞 |
| 持久性 | `PRAGMA synchronous = FULL`（可配置但默认且测试使用 FULL） | 已提交事务跨进程崩溃仍在 |
| 外键 | `PRAGMA foreign_keys = ON` | 证据、转换、槽位引用完整 |
| 写事务 | `BEGIN IMMEDIATE`，`busy_timeout=5000ms` | 单写者、快速失败/重试边界明确 |
| 进程所有权 | 启动前以 `FileShare.None` 独占 `<db>.host.lock`；拿不到锁退出启动 | 禁止两个 Host 同时写同一数据库 |
| Schema 迁移 | 版本化嵌入 SQL 脚本，`schema_migrations` 记录；启动时事务内按序迁移 | 可重现、可测试；不自动降级 |
| 事务完整性 | 关键表 `CHECK`/`UNIQUE`/部分唯一索引 + 外键 | 让不变量有数据库兜底而非只靠代码 |
| 测试 | 每个测试独立临时目录中的真实文件库 | 验证 WAL、回滚、进程强杀，不用 `:memory:` 代替 |

**明确限制**：只支持单 Host 进程。多进程高可用、网络文件系统上的 SQLite 和跨节点协调都不在范围内。

## 3. 表结构与约束

| 表 | 关键列 | 约束/说明 |
| --- | --- | --- |
| `schema_migrations` | `version PK, applied_at, checksum` | 迁移只能前进 |
| `observations` | `observation_id PK, ingest_sequence UNIQUE, inbound_id UNIQUE NULL, source, request_id, action_id, received_at, protocol_version, remote_position_json, raw_blob, raw_sha256, normalizer_id, normalizer_version, schema_json, normalized_json, normalized_missing, status, conflict_json` | 原始载荷与标准化结果不可变；`ingest_sequence` 用 `AUTOINCREMENT` 并在事务内取得，提交顺序即序号顺序；禁止 UPDATE 业务列/触发式只读保护；`inbound_id` 保证回执投递幂等 |
| `inbound_observations` | `inbound_id PK, action_id, stored_at, source, request_id, protocol_version, remote_position_json, raw_blob, raw_sha256, consumed_observation_id NULL, consumed_at NULL` | 持久化 Inbox：回执响应与行动转换同事务写入；只有 Observation Pipeline 可标记消费，消费后在 `observations` 留下不可变记录 |
| `dispatch_receipts` | `dispatch_receipt_id PK, action_id UNIQUE FK, kind, reason_code, recorded_at` | 只追加、不 UPDATE/DELETE；`action_id UNIQUE` + `actions` 的 `dispatch_attempt_count <= 1` 保证每次派发最多一个持久化回执 |
| `state_projections` | `scope_id PK CHECK(scope_id='default'), revision, remote_position_json, last_snapshot_id, last_observation_id, consistency, game_state_json, derived_state_json, schema_id, schema_version, projection_sha256, updated_at` | 单行；所有投影字段一次 UPDATE；`revision` 条件更新；`CHECK(consistency IN ...)` |
| `state_checkpoints` | `checkpoint_id PK, revision, through_ingest_sequence, projection_json, content_sha256, created_at, reason` | 只追加；内容带哈希；`(revision, through_ingest_sequence)` 索引 |
| `decisions` | `decision_id PK, proposal_json, based_on_observation_id, based_on_revision, policy_id, policy_version, deterministic_seed, trigger_json, prior_feedback_json, input_sha256, outcome, reasons_json, decided_at, action_id NULL UNIQUE` | 接受和拒绝均保留；不 UPDATE 内容，仅可追加后续引用（如 Action 结果通过 action 查询） |
| `actions` | `action_id PK, decision_id UNIQUE, action_type, parameters_json, based_on_observation_id, based_on_revision, preconditions_json, expected_effects_json, baseline_json, status, final_status, created_at, updated_at, accepted_at, dispatch_time, verification_deadline, dispatch_intent_json, dispatch_request_sha256, dispatch_attempt_count, latest_verification_id, row_version` | `CHECK(dispatch_attempt_count BETWEEN 0 AND 1)`；`CHECK(final_status IS NULL OR status = final_status)`；`CHECK(status NOT IN (terminal) OR final_status = status)`；`CHECK(final_status IS NULL OR final_status IN ('CONFIRMED','FAILED','REJECTED','CANCELLED'))` |
| `action_transitions` | `transition_id PK, action_id FK, sequence, from_status, to_status, occurred_at, reason_code, evidence_json` | `UNIQUE(action_id, sequence)`；只追加；触发器拒绝 UPDATE/DELETE |
| `action_evidence` | `action_id FK, observation_id FK, linked_at, PK(action_id, observation_id)` | 验证证据引用；只追加 |
| `verification_records` | `verification_id PK, action_id FK, verifier_id, verifier_version, evaluated_at, result_json` | 只追加；无 UPDATE/DELETE |
| `action_slot` | `slot_id INTEGER PK CHECK(slot_id=1), holder_action_id UNIQUE REFERENCES actions(action_id)` | 迁移时插入唯一行；`holder_action_id` 为空表示空闲 |
| `audit_events` | `sequence INTEGER PK AUTOINCREMENT, occurred_at, event_type, actor, correlation_id, observation_id, decision_id, action_id, payload_json` | 只追加；触发器拒绝 UPDATE/DELETE；`sequence` 是审计全序 |
| `schedules` | `schedule_id PK, kind, due_at, interval_ticks, condition_contract_json, condition_args_json, target_policy_id, target_policy_version, enabled, armed, next_due_at, version, created_at, updated_at` | 计划定义与状态 |
| `schedule_occurrences` | `occurrence_id PK, schedule_id FK, scheduled_for, status, claimed_at, watermark_ingest_sequence, decision_request_json, completed_at` | `UNIQUE(schedule_id, scheduled_for)`；`status` 检查枚举 |
| `recovery_runs` | `run_id PK, started_at, completed_at, phase_results_json, status` | 记录每次启动恢复，便于审计 |
| `outbox_events` | `event_id PK, sequence UNIQUE, event_type, payload_json, created_at, dispatched_at` | 与业务同事务写入；只作提交后唤醒/可观察通知；未发送可重扫 |

**原子投影行**：`RemotePosition`、`Revision`、`LastSnapshotId`、`LastObservationId`、`Consistency`、`GameState`、`DerivedState` 位于同一行且由同一个条件 UPDATE 写入，因此“投影与远端位置同事务提交”由结构本身保证。

**行动部分唯一索引**：可额外建立 `CREATE UNIQUE INDEX ux_actions_nonterminal ON actions((1)) WHERE final_status IS NULL`，使数据库直接拒绝第二个非终态行动；它与 `action_slot` 相互校验。

**投影哈希**：`projection_sha256` 是对规范序列化字段的哈希，恢复时用于发现部分损坏；若哈希不符则从最近有效检查点 + 观察日志重建，不能拿损坏行继续。

## 4. 事务边界

| 事务 | 原子写入内容 | 事务外动作 |
| --- | --- | --- |
| `TX-Observation` | 原始观察（含 blob）+ 标准化结果（或缺失原因）+ 新投影（或仅一致性标记）+ 审计 + Outbox（如 `RecalibrationRequested`）+ 验证唤醒标记 | 提交后通知验证协调器/触发协调器 |
| `TX-DecisionRejected` | `Decision(Rejected)` + 审计 | 无外部动作 |
| `TX-AdmitDispatch` | `Decision(Accepted)` + `Action(PROPOSED)` + 槽位占用 + 转换记录 `PROPOSED→VALIDATING→ACCEPTED→DISPATCHED` + 基线/截止时间 + `DispatchIntent` + 审计 + Outbox | 提交后由 `ActionDispatcher` 调用 `IActionExecutor` 一次 |
| `TX-ActionRejected` | `Decision(Accepted)`（若门禁已过）+ `Action` 创建与 `VALIDATING→REJECTED` + 槽位获取后立即释放（或门禁前拒绝不建 Action）+ 审计 | 无 |
| `TX-DispatchReceipt` | 回执对应的行动转换（T8/T9/T10）+ 若执行器实际返回了 `DispatchReceipt`，写 `DispatchReceiptRecord`（T8/T9/T10；抛异常/取消且无回执时 T9 不伪造回执）+ 回执摘要审计 + 回执附带的全部原始观察原样写入 `inbound_observations`（同一批次、同一 `action_id`）+ 消费 Outbox | 提交后 Inbox 消费器逐条调用 `ObservationPipeline.IngestInboundAsync`；每个 Pipeline 事务插入 `observations(inbound_id UNIQUE)`、标记 Inbox 已消费、应用投影、写审计 |
| `TX-Verification` | 由验证协调器在观察提交后开启单个事务：证据关联（`action_evidence`）+ 行动转换至 `VERIFYING`（T11/T18）+ 纯同步验证 + `VerificationRecord` + 结论转换（T13–T17，含终态槽位释放）+ 审计/Outbox。绝不把验证结果提前写进观察事务；本轮任何失败/异常整体回滚，行动保持进入前状态，下次重新评估 | 无外部动作；幂等重复唤醒直接跳过 |
| `TX-RecoveryAction` | 恢复阶段对未完成行动的 `INDETERMINATE`（T9/T12/T19）或派发前 `CANCELLED`（T2/T5/T7）转换、恢复审计、检查点（若需要） | 无；**禁止**调用执行器 |
| `TX-ScheduleClaim` | 占用 occurrence、推进 `NextDueAt`/`Armed`、审计、Outbox `DecisionRefreshRequested` | 后续请求快照/等待新观察 |
| `TX-Checkpoint` | 追加检查点 + 审计（可选同一事务顺带） | 无 |

**失败语义**：任何事务内异常/故障注入都回滚全部写入；服务不保留半更新对象，向上返回失败；调用方不得把未提交的内存变化发布给其它模块。观察接收失败时未提交事务中不消耗可见 `ingest_sequence`（SQLite AUTOINCREMENT 在回滚后可留空洞，但比较只依赖单调性，不要求连续）。

### 4.1 原子准入—派发与崩溃窗口

`TX-AdmitDispatch` 在同一次提交中完成三件事：取得槽位和创建行动、通过全部门禁/前置条件、写入 `DISPATCHED` 意图。随后才调用 `IActionExecutor.DispatchAsync`。这使任何时刻都只有以下可恢复窗口：

| 崩溃发生点 | 数据库事实 | 重启后的处理 | 是否可能重复外部写 |
| --- | --- | --- | --- |
| 准入事务提交前任意时刻 | 无行动/槽位/决策（整事务回滚） | 无未完成行动 | 否：执行器尚未被调用 |
| 意图提交后，调用执行器前 | `DISPATCHED`，槽位被持有，`attempt_count=1` | 标 `INDETERMINATE`；只读快照 + 验证；不重发 | 否 |
| 请求已到远端并生效，但进程在记录回执前崩溃 | `DISPATCHED`，槽位被持有 | `INDETERMINATE`；快照对账；验证器可凭权威证据 `CONFIRMED` | 否 |
| 回执 `Accepted` 已写库（含 `dispatch_receipts` 与 Inbox），之后崩溃 | `AWAITING_OBSERVATION` + 待消费 Inbox | 恢复先按 T12 转 `INDETERMINATE`；Inbox 仍逐条经 Pipeline 消费（不丢原始载荷）；再用新快照按 T18 验证 | 否 |
| 单事务验证/取消在提交前崩溃 | 仍为非终态（`AWAITING_OBSERVATION`/`INDETERMINATE`；若扩展为分步提交留下 `VERIFYING`，R2 按 T19 收敛） | 保持槽位；R3 新快照后 R5 重新验证 | 否 |
| 终态事务已提交 | `CONFIRMED/FAILED/CANCELLED`，`holder=null` | 不重复处理；已解决终态不可离开 | 不适用 |

**最多一次自动发送**由此保证；**恰好一次执行**不被声称，因为远端可能执行后未留下任何可读取证据，此时行动保持 `INDETERMINATE` 并永久挡住后续行动，直到获得可验证证据。

**回执与 Inbox 原子性**：执行器返回后，`DispatchReceiptRecord`、对应的 T8/T9/T10 转换、回执内全部原始观察写入 `inbound_observations`、审计在同一 `TX-DispatchReceipt` 提交；抛出超时/取消/异常而无回执时，只提交对应的 T9 转换与异常摘要审计，不伪造回执或 Inbox 项。不存在“状态已更新但响应载荷只留在内存”或“Inbox 只写一半”的提交。该事务失败时整项回滚、行动仍为 `DISPATCHED`（已落盘意图），恢复按 T9 处理；进程若在回执写入前崩溃同理。Inbox 消费不反向修改回执事实。

## 5. Recovery Manager 启动恢复

### 5.1 阶段与顺序

```mermaid
flowchart TD
    R0[占锁 / 打开库 / 完整性检查 / 迁移] --> R1[加载最近有效检查点并校验当前投影]
    R1 --> R2[识别全部未完成行动与槽位不变量]
    R2 --> R3[排空 Inbox，再通过只读 Source 请求最新完整快照<br/>均经 Observation Pipeline 提交]
    R3 --> R4[对账远端快照与本地投影 / 重建检查点]
    R4 --> R5[用新观察经 Verification 处理未完成行动]
    R5 --> R6[恢复 Scheduler：过期未完成触发、算下一时刻]
    R6 --> R7{快照一致且不变量健康?}
    R7 -- 否 --> R3
    R7 -- 是 --> READY[恢复正常运行<br/>未解决行动继续占槽]
```

每个阶段结果写入 `recovery_runs.phase_results_json` 与审计；重启后从 R0 重跑，不假设上次恢复进行到哪一步。

**R0 打开与排他**：取得 `<db>.host.lock` 独占句柄；打开 SQLite；检查 `PRAGMA integrity_check`；只向前执行迁移。失败则 `Starting → Stopped` 并报告健康错误。

**R1 检查点与前滚**：读取 revision 最大的有效检查点（`content_sha256` 正确、schema 兼容），并读取 `state_projections`。若当前投影哈希有效且 `current.revision >= checkpoint.revision`，当前行是包含最新已提交变化的权威行，检查点作为可验证基线保留；若当前行无效或更旧，从该检查点出发按 `ingest_sequence` 重放观察恢复投影（不调用 Adapter，不写运营表，先计算校验）；若检查点本身无效则尝试更早检查点；无任何有效基线时投影置为需要完整快照。绝不把校验失败的检查点当状态。

**R2 未完成行动**：在写事务中找出所有 `final_status IS NULL` 行动与槽位持有者。

- 若发现多于一个未解决行动、槽位与行动不一致或 `dispatch_attempt_count > 1`：判定持久层不变量损坏，**拒绝就绪**，写 `RecoveryInvariantViolation` 审计并要求人工处理；不自动修槽/释放，以免重复写。
- `DISPATCHED`：T9 → `INDETERMINATE`；`AWAITING_OBSERVATION`：T12 → `INDETERMINATE`；`VERIFYING`：T19 → `INDETERMINATE`；已是 `INDETERMINATE` 则只记阶段发现。**均保留槽位**；不把尚未完成的验证当成功或失败。
- `PROPOSED`/`VALIDATING`/`ACCEPTED`：意图从未提交，执行器不可能被调用；按 T2/T5/T7 → `CANCELLED`，释放槽位。

**R3 排空 Inbox 并强制最新快照**：禁用策略/派发/调度；先按 `inbound_id`/入库顺序把 `inbound_observations` 中未消费项全部经 `ObservationPipeline.IngestInboundAsync` 消费（已消费项只校验 `consumed_observation_id` 关联观察存在，不重复应用）；恢复模式暂停验证器，消费只更新投影/证据，不产生 `CONFIRMED`/`FAILED` 结论，再通过注入的 `IObservationSource.FetchSnapshotAsync`（只读能力）请求完整快照，原始信封进入正常 `ObservationPipeline.IngestAsync`，必须被 State Core 接受为 `FullSnapshot`、结果 `Consistent`。单项 Pipeline 消费在一个事务内插入 `observations(inbound_id UNIQUE)`、标记 Inbox 已消费、应用投影并写审计：若在提交前崩溃/写失败，该项仍待消费且旧投影不变；若提交后崩溃，重试按 `inbound_id` 检测到已消费并返回原 `Observation`，不再新建/再次应用。只有正常完成并消费了 Inbox 项（或正常记录为 `InvalidNormalization`/`Quarantined` 的已提交观察）才视为该项完成；数据库/事务故障使其保持待消费并重试，不能跳过。Adapter 不可用、超时、快照标准化失败或被隔离时保持 `Recovering`，按有界退避重试并报告健康降级，不开始派发。若启动时投影已经是 `Consistent`，仍必须成功完成一次新的完整快照，不能拿上次遗留投影跳过恢复。

**R4 对账**：把快照应用前可信投影、检查点与快照后投影的差异写入 `RecoveryReconciliationRecorded` 审计（记录哪些路径变化，不把它们当失败）。必要时写入恢复检查点。快照是新的权威基线；旧观察日志仍在，供重放。

**R5 未完成行动验证**（仅在 R3/R4 的最新快照已提交且 `Consistent` 后）：对每个因 R2 保留的未解决行动，把新快照观察及所有已有相关观察（含 R3 消费/隔离的 Inbox 观察）交给验证协调器（纯验证器 + 硬守卫），路径一律经 `VERIFYING`：

- 快照/权威回执足以证明预期效果且因果成立 → `CONFIRMED`，释放槽位；
- 证明从未执行且现在不可能执行（例如适配器可证明启动期间根本没有发出该请求的会话状态，或远端权威回执明确拒绝）→ `FAILED` 或经验证的非执行取消；
- 仅看到预期状态但无法证明因果、或行动可能已执行/可能尚未执行 → 保持 `INDETERMINATE` 并继续占槽。

**恢复过程绝不调用 `IActionExecutor`**；恢复器类型签名中没有该依赖。Fake 场景“恢复时发现行动已经在远端生效”应通过虚构快照中的权威处理回执/行动关联证据使验证器确认，或验证器明确报告“仅观察到状态，因果未证”而保持不确定；测试两者都覆盖。

**R6 调度恢复**：把所有未完成 `schedule_occurrences` 标 `Expired` 并审计；根据 `IClock.UtcNow` 计算下一未来到期；清除过期的临时 `Claimed/Proposing` 状态；保留 `Armed` 标志用于条件触发。默认不补跑停机期间错过的触发。

**R7 恢复运行**：仅当新快照已提交且 `Consistent`、持久层不变量健康、调度状态已恢复，才进入宿主 `Ready`。若仍有 `INDETERMINATE` 行动，轮询/观察/验证/恢复后的调度继续，行动准入因槽位被占而自动拒绝（`ActionSlotBusy`）；健康报告 `Degraded` 并标示阻塞行动。没有强行清槽的 API。

### 5.2 恢复期间允许/禁止

| 能力 | Recovering |
| --- | --- |
| `IObservationSource.FetchSnapshotAsync/PullChangesAsync` 经 Pipeline 入库 | 允许 |
| State Core 应用快照/隔离冲突 | 允许 |
| 验证未完成行动 | 仅允许在 R3/R4 最新快照提交后的 R5（纯验证 + 写运营验证结果）；R2 的归并与 R3 的 Inbox 消费不调用验证器 |
| Strategy 评估 | 禁止 |
| Decision 准入 / Action 派发 | 禁止 |
| Scheduler 触发 | 禁止；仅恢复元数据 |
| Replay | 独立只读进程/组合，不属于恢复 |

### 5.3 优雅停止与强制终止

- 优雅停止：先阻止新触发/策略/准入，再等待写命令通道排空到安全边界（不打断进行中的写事务）；取消空闲等待与轮询。已提交 `DISPATCHED` 但未收到回执时，停止不写 `FAILED`，保留 `DISPATCHED`，由下次启动按 R2 处理。
- 强制终止：任何事务要么已提交、要么回滚；恢复不依赖内存状态。
- SQLite 连接关闭前执行 WAL checkpoint（TRUNCATE，best effort）；失败不影响已提交事实。

## 6. Audit 与 Outbox

### 6.1 审计链路

审计不是文本日志，而是 `audit_events` 中的追加式领域事实，与对应变更同一事务提交。闭环链路可按 `correlation_id` 串起：

`ObservationReceived → ObservationApplied/Quarantined → RecalibrationRequested/Completed → DecisionRecorded(Proposal + gate reasons) → ActionProposed/Validated/Admitted → DispatchIntentCommitted → DispatchReceiptRecorded → (ResponseObservationReceived → ObservationApplied → VerificationRecorded) → ActionConfirmed/Failed/Cancelled/Indeterminate`

补充事件：`ActionSlotAcquired/Released`、`ScheduleClaimed/Skipped/Completed/Expired`、`RecoveryStarted/PhaseCompleted/ReconciliationRecorded/Completed/InvariantViolation`、`ProjectionCheckpointCreated`。未完成验证的 `INDETERMINATE` 与每次重新验证都保留历史，不覆盖先前验证结论。

文本日志（`ILogger`）记录诊断和异常堆栈，可用同一 correlation/ID 字段帮助排障，但**任何恢复、重放、状态判断都不读文本日志**。

### 6.2 Outbox

Outbox 是事务内写出的提交后通知/唤醒记录（如 `RecalibrationRequested`、`ActionDispatched`、`VerificationRequested`、`DecisionRefreshRequested`）。工作器可定时重扫未处理记录，处理成功只置 `dispatched_at`；消费者处理必须是幂等的重新读取数据库。Outbox 丢失/重复不影响事实，因为核心表本身保存所有待办状态。

审计事件列明确包含 `observation_id/decision_id/action_id/correlation_id`，`payload_json` 是类型化载荷的规范序列化；核心不把可变业务字段藏在无类型 `object` 中。

## 7. Scheduler 持久化与触发流程

- `schedules` 保存定义与状态；`schedule_occurrences` 以 `(schedule_id, scheduled_for)` 唯一约束保证同一计划同一时刻只占用一次。
- `TX-ScheduleClaim` 原子完成：插入 `Claimed` occurrence（冲突即忽略重复唤醒）、推进 `NextDueAt`（固定间隔下一个未来时刻 / one-shot 结束）、若条件触发则更新 `Armed`、写审计和 `DecisionRefreshRequested` Outbox。
- 触发协调器收到请求后**不直接用旧投影调用策略**：先发起/等待新观察（通过正常 `IObservationSource` 与 `ObservationPipeline`），要求提交序号大于 `watermark_ingest_sequence`；然后重新检查 `Consistent`、条件（`ITriggerCondition` 纯函数）与运行时模式；再调用 `IStrategy.ProposeAsync` 得到全新 Proposal（其 `BasedOnProjectionRevision/LastObservationId` 必须是当前值）；最后交 `IDecisionPipeline.SubmitAsync`。任一步失败/过期 → `Skipped` 并审计，不发送外部写。
- 行动槽位忙时，触发记录仍可 `Completed` 于“已重查并得到新建议”，但该建议会在 Decision 门禁被 `ActionSlotBusy` 拒绝并审计；不会排队等待发送。
- `IScheduler` 的公开操作至少包括：添加/启用/取消计划、占用到期触发、完成/跳过占用、恢复计划、查询状态。`RunAsync` 仅推进触发管线，不持有 `IActionExecutor` 或 `IObservationSource` 写方法。
- `ConditionWatch` 持久化 `armed`，触发后取消待发状态直到新观察证明条件为假；避免同一条件长真反复触发。轮询周期是候选评估节奏，不等于远端事件顺序。

## 8. Replay

### 8.1 隔离模型

Replay 不是 `Ready` 运行时里的一个 `if (replay)` 分支，而是独立宿主入口与独立 DI 组合：

- 以 SQLite `Mode=ReadOnly` 打开运营数据库，或先复制数据库快照；不打开写连接。
- 组合中只注册只读仓储适配器、`StateProjector`、注册的纯 `IStrategy` 版本、可选的纯 Normalizer/Verifier、`ReplayEngine`、只读时钟（每个决策时刻作为输入）。
- **不注册** `IObservationSource`/`IExternalSystemAdapter`/`IActionExecutor`、`DecisionPipeline` 写路径、`ActionRuntime`、`Scheduler` 写路径或后台工作器。
- Replay 产物写到独立目录或单独的 `ReplayReport` 返回值，不写运营表、不发 Outbox、不占行动槽位。无需“禁用发送开关”，因为写能力根本不存在于组合中。

### 8.2 重放状态投影

输入 `ReplayRequest`：起始/结束 `IngestSequence`、可选种子检查点、验证模式、可选 Normalizer 版本替代、策略比较列表。

1. 选择不晚于起始点的最近有效检查点，或从第一条 `FullSnapshot` 的已提交观察开始。没有可用种子则返回 `Incomplete(MissingSeed)`，不伪造空状态。
2. 按 `ingest_sequence` 升序逐条读取 `observations`（不是 `received_at` 排序）；默认复用已持久化的标准化结果，`NormalizedMissing` 时报告不可重放。可选择使用历史原始载荷 + 指定 Normalizer 版本重新标准化（用于比较 Normalizer 变更）。
3. 每条调用与线上相同的纯 `StateProjector`，在不可变副本上得到 `Applied/AppliedNoChange/Quarantined`，推进本地 revision 与一致性。重放不请求 Adapter、不轮询、不写检查点。
4. 每应用一条持久化观察，核对重建结果与线上记录的投影摘要/检查点摘要（若存在）；任何分歧写入 `ReplayReport.Divergences`，不静默修正线上记录。
5. 输出最终投影摘要、每一步结果摘要、各一致性转换点与比较结果。

**原始数据要求**：默认重放依赖持久化的标准化结果，因此 Normalizer 版本升级不会破坏历史重放；需要验证 Normalizer 新版本时显式选择重新标准化。原始载荷永久保留是重放和排查的底线（Phase 4 不做自动清理）。

### 8.3 重放历史决策与比较策略

- 每个线上 `decisions` 记录持久化了足以重建输入的字段：`DecisionRecord`、提案、策略/版本、基础 observation/revision、确定性种子、触发上下文、先前反馈和输入摘要（见 [02 · 数据契约](02-domain-contracts.md)）。
- 对每个记录：通过第 8.2 节状态重放得到 `BasedOnProjectionRevision` 时的投影（必须 `Consistent`），用 `DecidedAt` 固定 `StrategyContext.Now`、相同种子/触发/反馈构造历史 `StrategyContext`；核对输入摘要；调用对应版本 `IStrategy.ProposeAsync`（纯函数）。
- 重放历史门禁：从候选列表中找到与记录完全一致（按规范化比较）的提案，或显示记录提案的生成来源缺失/规则已变；再以纯函数重新计算门禁结果，与 `Decision.Outcome` 比较。这里不调用真实 `DecisionPipeline.SubmitAsync`，不创建 Action。
- 比较不同版本策略：对同一组历史上下文依次调用每个注册的 `PolicyRef`，把提案按稳定键（ActionType + 参数规范序列化 + 前置条件 + 预期效果）规范化排序后输出 `Added / Removed / Changed / Unchanged` 与数量；未注册某历史版本 → `Incomplete(MissingPolicy)`，绝不悄悄替换成最新版本。
- 策略是受信任的确定性纯函数；若抛异常/超时（以重放预算取消）→ 记录 `StrategyFailed` 并继续/终止按请求配置，不触发任何外部影响。
- Replay 不验证新策略的“成功”，只报告提案与门禁差异；是否需要真实验证仍由后续正常闭环决定。

### 8.4 重放报告与测试

`ReplayReport` 包含：请求参数、种子、处理观察数/序号范围、最终投影摘要、检查点/线上摘要比较、分歧列表、各决策重放结果（Matched/Diff/MissingInput）、策略比较差异、完整完成标记与缺失原因。测试直接断言：重建投影与线上一致；变更策略只改报告不改运营库；Adapter 与执行器调用次数为 0；缺失版本被明确报告。
