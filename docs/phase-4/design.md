# Phase 4 · 崩溃恢复、重启对账、只读重放与持久化调度：设计与接口

> 适用范围：Phase 4 实现基线。仅接入虚构的 Fake 世界；不包含真实游戏、网络服务、多主机集群或 Phase 5 的长稳/压测验收。

## 1. 目标与边界

Phase 4 在 Phase 3 的“至多一次派发 + 证据验证”之上补上四个运行时能力：

1. **单宿主排他**：同一数据库同一时刻只有一个 Synvanta Host 可以启动恢复和运行循环。
2. **确定性恢复与重启对账**：先建立排他租约，校验数据库和检查点，再把任何在途状态收敛到确定状态；恢复过程绝不再调用执行器，也绝不在就绪前运行策略、调度或验证回调。
3. **持久化调度器**：一次性、固定间隔、条件监视三类调度持久化到 SQLite；触发器只经策略与决策管线提出行动，不直接执行外部写。
4. **只读审计重放**：独立组合根只装配只读数据源、纯投影器和时钟；从已持久化的观察重算投影并核对检查点、决策、行动转换和验证记录，输出 JSON 报告。

非目标：不接入真实游戏；不提供跨主机分布式锁；不保证对绕过 Host 直接打开 SQLite 的进程隔离；不做历史数据保留/压缩；不重新执行策略来证明“当时应得同一决策”；不声称只读重放是操作系统层面的写保护沙箱。

## 2. 模块与依赖方向

| 层 | 新增或扩展 | 职责 |
| --- | --- | --- |
| Contracts | Recovery、Replay、Scheduling、CheckpointContracts、IRuntimeGate、Phase4PersistenceContracts | 纯数据契约与端口；没有 IO、SQLite、Host 或执行器依赖 |
| Core | RecoveryManager、ReplayEngine、SchedulerCore、StateCheckpointHasher、VerificationCoordinator 的显式恢复入口 | 状态编排与纯规则；重放只依赖 IReplayDataSource |
| Persistence.Sqlite | 0003 迁移、Phase4 仓储、SqliteHostLease、SqliteReplayDataSource | SQLite 持久化、只读适配、进程租约 |
| Simulation / FakeAdapter | FakeWorldConditionEvaluator、可注入快照失败/的应用源、既有假执行器 | 仍全部是虚构行为 |
| Runtime | RuntimeGate、RecoveryOptions、SchedulerOptions、SchedulerLoopService、RuntimeSupervisor | 生命周期门禁、失败重试、调度轮询、健康状态 |
| Host | HostApplication 租约与组合、LeasedHost、ReplayHost、ReplayCli、CLI | 唯一可执行入口；只读重放使用独立组合根 |

Core 仍然只引用 Contracts。ReplayHost 与正常运行用的 ServiceProvider 是两次独立构建：只读 provider 中没有执行器、适配器、可写工作单元、观察/决策/行动管线、调度器或门禁。

## 3. 宿主排他与启动顺序

- HostApplication.Build 在构建 DI 后先强制绑定并验证 Runtime、Persistence、ObservationPolling、ActionMaintenance、Recovery、Scheduler 的选项。
- 然后调用 SqliteHostLease.Acquire：路径取数据库绝对全路径，创建同目录，并以 FileMode.OpenOrCreate、FileAccess.ReadWrite、FileShare.None、WriteThrough 打开 **<db>.host.lock**。
- 第二个宿主或第二个进程取得同一租约会得到 HostLeaseUnavailableException（IOException 子类），HostCli 将其作为启动失败报告并非零退出。锁文件的存在本身不构成锁，进程退出或 Dispose 关闭句柄后即可重新获取；锁文件可以保留在磁盘上。
- 获取租约后才对另一 SqliteDatabase 实例执行 EnsureCreated：应用前向迁移到版本 3，并运行 PRAGMA integrity_check。Build 任一步失败都会先释放宿主与租约。
- Build 返回 LeasedHost 包装；Dispose 时先释放内部 IHost，再释放租约，避免内部后台服务仍访问数据库而下一个宿主已启动。
- 这是协作式单机租约：只约束同样走 HostApplication.Build/SqliteHostLease 的宿主，不是 SQLite 文件加密或跨机器锁。只读 Replay 不获取该租约。

## 4. RuntimeSupervisor、门禁与健康

RuntimeSupervisor.StartAsync 的顺序：

1. 原子地关闭 RuntimeGate（IsReady=false、IsRecovering=true），健康状态置 Starting。
2. 启动心跳后台循环；调用 IRecoveryManager.TryRecoverAsync。
3. 只有 TryRecoverAsync 返回 true，才依次将 RuntimeGate 打开、健康状态置 Ready，并记录 runtime.ready。
4. 返回 false 或抛出非取消异常时，保持关闭门禁与 Recovering/Degraded 健康状态，并按 Recovery:RetryInterval 固定间隔重试；每次重试创建一条新的 recovery_runs 记录。异常不使宿主进程退出。
5. 停止时门禁重新关闭，取消重试，等待监督循环有序结束。

ObservationPollingService、StrategyLoopService、ActionMaintenanceService 与 SchedulerLoopService 在每轮工作前检查 IRuntimeGate.IsReady；未就绪直接跳过。普通观察提交后的验证回调也由 VerificationCoordinator 检查门禁。R5 使用显式的 VerifyForRecoveryAsync，因此可以在门禁关闭时依据恢复证据对账。

心跳只更新健康报告的观察时间，不会将 Recovering 改成 Ready。Recovery:RetryInterval 默认 1 秒，允许 100ms–1min；Scheduler:PollInterval 默认 1 秒，允许 50ms–1min。CLI 映射分别为 --recovery-interval 与 --scheduler-interval。

## 5. SQLite 迁移 0003_phase4.sql

| 表 | 关键约束 |
| --- | --- |
| state_checkpoints | checkpoint_id 主键；保存 revision、through_ingest_sequence、完整投影 JSON、SHA-256、创建时间与原因。UPDATE 和 DELETE 触发器拒绝修改，只能追加。 |
| recovery_runs | run_id 主键；保存开始/完成时间、Outcome（Recovering / Ready / NotReady）与阶段 JSON。允许更新以记录阶段进展；DELETE 触发器禁止删除。 |
| schedules | 保存种类、时间参数、条件、启用/状态、Armed、NextDueAt、RowVersion 与 EvaluationWatermarkSequence；禁止删除。 |
| schedule_occurrences | occurrence_id 主键；UNIQUE(schedule_id, scheduled_for) 是持久认领的去重依据；保存调度时间、认领时观察水位、状态、认领/解决时间、原因、刷新观察与决策 ID；禁止删除。仓储更新带原状态条件，已解决的记录不会被正常路径重写。 |

审计继续使用 append-only 审计表；调度认领成功同时在同一事务写 Outbox DecisionRefreshRequested。Outbox 当前只是持久化通知记录，没有新增外部动作或网络消费者。

## 6. RecoveryManager：R0–R7

IRecoveryManager.TryRecoverAsync 先保存 Outcome=Recovering 的 RecoveryRun 并写 RecoveryStarted 审计，然后按固定阶段推进；每完成一个阶段就把带最新阶段列表的 run 写回并记录 RecoveryPhaseCompleted。成功时 phases 含 R0 到 R7，Outcome=Ready 且写 RecoveryCompleted。任何业务不满足或异常都在当前阶段追加一条 NotReady 结果，run 以 Outcome=NotReady/CompletedAt 收束，并写 RecoveryAttemptFailed；TryRecoverAsync 返回 false。取消当前 token 会把 OperationCanceledException 向上抛出，不会当成恢复业务失败继续。

| 阶段 | 行为 | 失败/边界 |
| --- | --- | --- |
| R0 | 接受宿主组合的前置条件：排他租约已持有、数据库已打开并完成完整性与迁移检查。Manager 自己不重新取锁。 | Host 之外的直接调用者必须自行保证这些前提。 |
| R1 | 读取最新检查点和当前投影；若投影存在且检查点存在，重算检查点内投影的规范 SHA-256，并要求存储哈希一致、检查点 revision 不大于实时投影 revision。 | 哈希不符或检查点 revision 更新于实时投影则 NotReady。没有投影或尚无检查点视为可初始化/升级；有检查点但无投影仍允许 R3 全量快照引导。检查点用于完整性与重放核对，R1 不从检查点回滚状态。 |
| R2 | 在一个事务中读取所有非终态 Action 和槽位持有者。对非终态多于一个的损坏不变量抛错并 NotReady。唯一非终态为 Dispatched、AwaitingObservation 或 Verifying 时转为 Indeterminate（不同原因码）；为 Accepted、Validating 或 Proposed 时，因尚无持久 DispatchIntent，证实未派发，转为 Cancelled 并释放槽位。Indeterminate 保留。必要时修复槽位。 | 绝不调用 IActionExecutor，绝不重新派发，也不把不确定结果直接判成功或失败。其他意外状态导致 NotReady。 |
| R3 | 循环分批读取并消费待处理 Inbound（每批最多 1000，直到取空）；通过 ObservationPipeline 提交，恢复期间普通验证回调被门禁挡住。随后从 IObservationSource.FetchSnapshotAsync 取全量权威快照并提交。 | 必须产生新的 FullSnapshot 观察，状态为 Applied 或 AppliedNoChange，且重放后的投影一致；否则 NotReady。读取、摄取异常由顶层捕获为当前阶段 NotReady。 |
| R4 | 以 R3 快照之后的当前投影追加 StateCheckpoint；通过观察序列是快照观察的 IngestSequence，哈希用 StateCheckpointHasher 对投影内容计算。 | 甚至 AppliedNoChange 也生成新序列和检查点。无状态修复回滚。 |
| R5 | 候选证据包含 R3 消费的 Inbound 观察、快照观察，以及分页重读的所有已持久化观察（补上“观察事务已提交但提交后验证回调尚未运行就崩溃”的窗口，此时 Inbound 已被标记消费，不会出现在 R3 重读中）。去重后逐个显式调用 VerificationCoordinator.VerifyForRecoveryAsync。协调器只考察当前槽位持有者；若证据相关则并入证据并走既有硬守卫与原子状态转换。 | 只有真实证据满足验证器才可确认；无关观察不改状态。R2 的 Indeterminate 经 R5 重新验证仍证据不足且未到截止时，既有验证路径可经 Verifying 合法回到 AwaitingObservation；这仍是占用槽位的非终态，不重新开放派发，只有满足守卫才转 Confirmed/Failed。此扫描会随历史观察数增长，Phase 4 未实现增量索引或保留策略。 |
| R6 | 调用 IScheduler.RecoverAsync(now)：过期未解决的 Claimed occurrence，推进错过的固定间隔与一次性调度，保留条件监视布防信息。 | R6 只修复调度元数据，不触发策略、不派发行动。 |
| R7 | 读取最终投影、非终态行动与槽位：投影必须 Consistent；非终态最多 1 个；0 个时槽位为空，1 个时槽位正指向该 Action。 | 不满足则 NotReady。注意 Indeterminate 与证据不足时回到的 AwaitingObservation 都是非终态，可持有槽位并使 R7 通过；之后只能靠证据收敛为终态，不能自动重发或释放。 |

恢复不承诺“回到崩溃前的精确投影 revision”：R3 摄取新快照会自然推进投影/序列；它保证的是权威基线一致、历史不重写、未知行动不重发且门禁只在完整流程成功后打开。哈希是未加盐/未带密钥的内容校验，用于发现损坏或意外偏差，不防拥有数据库写权限的对手同时重算哈希。

## 7. 验证与恢复证据

VerificationCoordinator 仍负责唯一允许的 Confirmed/Failed 等转换：硬守卫、证据关联、最新验证记录与终态原子提交都复用 Phase 3 路径。构造函数新增可选 IRuntimeGate，普通 OnObservationCommitted 在门禁关闭时直接返回；新增的 IVerificationCoordinator.VerifyForRecoveryAsync 只在门禁关闭时供 R5 显式调用，仍检查槽位和证据，不放松守卫。

因此，如果派发后的回执/观察已持久化在 Inbox 但尚未消费，R3 会消费并应用它，R5 能据此完成验证；如果回执与 Inbound 事务已提交、观察也已应用，但提交后的验证回调在进程崩溃前没有运行，Inbound 已消费使它不在 R3 待处理列表中，R5 对已持久化观察的重读仍能找到该回执并确认。相反，如果客户端只从快照看到状态变化、却没有行动成功证据，FakeGameVerifier 不会把“结果看起来变了”当作成功因果证明，Action 不会终态确认；它会占用槽位并保持非终态（可能是 Indeterminate 或证据不足时的 AwaitingObservation），直到后续相关权威证据到来。

## 8. SchedulerCore：持久化调度

### 8.1 数据模型与创建规则

- ScheduleKind：OneShot、FixedInterval、ConditionWatch。ScheduleState：Active、Paused、Completed、Cancelled。Occurrence 状态：Claimed、Completed、Skipped、Expired。
- OneShot：必须有 RunAt 与 Armed=true，无 Interval/Condition。
- FixedInterval：必须有 RunAt、正 Interval，无 Condition。Armed 对固定间隔无门禁意义。
- ConditionWatch：必须有 Condition 且不能有 Interval；Condition 是 DomainContractRef + DomainObject 参数。AddAsync 必须能在已注册 ITriggerConditionEvaluator 中找到同一 Contract，否则在写库前抛 ArgumentException。
- AddAsync 忽略调用者的运行态字段：RowVersion 从 1 开始，EvaluationWatermarkSequence 从 0 开始；Enabled=true 规范为 Active，Enabled=false 规范为 Paused 和 NextDueAt=null。条件监视初始 Armed=true 时默认 NextDueAt=CreatedAt（首次到点会刷新快照再判断），Armed=false 时 NextDueAt=null。
- AddAsync、SetEnabledAsync、CancelAsync、ResumeAsync、认领结果更新及调度定义变更都写持久化状态与 ScheduleDefinitionChanged/相应审计。Completed/Cancelled 不能再启用；暂停/恢复保留 Armed；一次性任务若恢复时已错过 RunAt，直接规范为 Completed 而不补发。

### 8.2 RunAsync 的两段式流程

1. 若门禁存在且未 Ready，直接返回 0。
2. **条件重评**：只考察 Active、Enabled、已是 ConditionWatch、NextDueAt=null 的定义。要求投影 Consistent 且含 GameState、有对应 evaluator、ObservationStore.GetMaxIngestSequenceAsync 返回的已持久化观察水位严格大于该定义的 EvaluationWatermarkSequence。评估后：
   - 当前 Armed=false（一次触发尝试后待回臂）：只有新观察的 ConditionTruth.False 才令 Armed=true；True 或 Unknown 保持未布防，并把水位推进到新观察序列，等待未来新鲜证据。NextDueAt 保持 null。
   - 当前 Armed=true 且等待条件：只有新观察 Truth=True 才设置 NextDueAt=now（同一轮后续阶段可认领）；False/Unknown 只推进水位并保持 Armed=true 等待，不立即触发。
   - 每次这种评估推进 RowVersion 并写对应 schedule.condition-* 原因审计。仅重评不会计为一次认领。
3. **到期认领与处理**：读取 Active、Enabled、NextDueAt 非空且 <= now 的定义（条件监视还必须 Armed=true），逐个先执行 TryClaimAsync 的独立事务，再在事务外刷新/决策，最后执行解决事务：
   - 认领事务重新读取并校验到期/状态；scheduledFor=NextDueAt；watermark=当前最大观察序列。插入 Claimed occurrence；UNIQUE(schedule_id, scheduled_for) 冲突视作已认领，返回 null，不产生第二次触发。
   - 同一认领事务推进定义：OneShot 清空 NextDueAt；FixedInterval 的下一到期 = AdvancePast(interval, scheduledFor, now)，即严格晚于 now 的第一个对齐刻度，错过的刻度不补；ConditionWatch 清空 NextDueAt、Armed=false，并把 EvaluationWatermarkSequence 设为本次认领水位。RowVersion 增加，写 ScheduleOccurrenceClaimed 审计和 DecisionRefreshRequested Outbox。
   - RunAsync 的返回值是**本次新认领的 occurrence 数**，不包含条件重评只改 Armed/NextDue 的次数。
   - 触发处理在认领提交之后：先再检查门禁；从 IObservationSource.FetchSnapshotAsync 取新快照，经 ObservationPipeline.IngestAsync 提交。要求新观察 IngestSequence 大于 occurrence 认领水位，归一化为 FullSnapshot，处理状态为 Applied 或 AppliedNoChange，投影 Consistent 且有 GameState，门禁仍 Ready。
   - ConditionWatch 在刚刷新的投影上再次评估：False → Skipped/ConditionFalse（不产生策略建议）；Unknown → Skipped/ConditionUnknown；True 继续。
   - 构造带 Trigger=TriggerInfo(occurrenceId, scheduleId, scheduledFor, refreshObservationId) 的 StrategyContext，调用 IStrategy.ProposeAsync；每个非空 ActionProposal 依次经 IDecisionPipeline.SubmitAsync（策略 Policy、由 occurrence ID 派生的确定性种子）提交。调度器不直接调用行动派发器或外部执行器。
   - 解决事务重新确认 occurrence 仍为 Claimed 且 ID 匹配，原子更新 occurrence 为 Completed 或 Skipped（含解决时间、原因码、刷新观察、已准入决策 IDs），再更新定义并写 ScheduleOccurrenceCompleted/ScheduleOccurrenceSkipped 审计。OneShot 成功或不可重试失败才规范为 Completed/Enabled=false；可重试的基础设施/刷新/策略前 Skip 在 Phase 5 验收中修正为保留 Active/Enabled 并由新 occurrence 重试（见 [Phase 5 设计](../phase-5/design.md)），不再消耗一次性意图。

### 8.3 触发失败与条件监视状态

| 情况 | occurrence | 条件监视定义在该次尝试后 |
| --- | --- | --- |
| 成功刷新并评估，策略/决策处理成功（可产生 0 个提案，只要无异常） | Completed，ReasonCode=TriggerEvaluated | Armed=false，NextDueAt=null，EvaluationWatermarkSequence=刷新观察序列，等待未来“新鲜假观察”回臂 |
| 已产生新鲜观察，但 ConditionFalse | Skipped | Armed=true，NextDueAt=null，水位=刷新观察序列，等待未来真观察 |
| 已产生新鲜观察，但 ConditionUnknown | Skipped | Armed=true，NextDueAt=null，水位=刷新观察序列，等待未来真观察 |
| 已产生新鲜观察，但投影不一致/门禁期间变关/策略或决策异常 | Skipped | Armed=false，NextDueAt=null，水位=刷新观察序列；不立即重试，需未来新鲜假观察回臂后再等真观察 |
| 尚未获得新鲜观察：刷新源异常、摄取拒绝、非全量快照、状态未应用、无新序列或策略前异常等 | Skipped | Armed=true，NextDueAt=now，保留认领时水位；门禁 Ready 时下一次调度轮询/时钟推进后再次尝试，不立即在异常点重发 |

条件重评与认领之间不是同一全局事务：认领事务提交后、触发刷新前崩溃会留下 Claimed occurrence，R6 将其标记 Expired 并保留/重算布防元数据；不会把它改成 Completed 或伪造决策。固定间隔认领已把 NextDueAt 推进到未来，因此崩溃恢复后不会重复同一刻度；若在触发处理中抛出未取消异常，会尽力写 Skipped 结果并返回，只有取消会中断解决事务。

### 8.4 RecoverAsync（R6）

在一个事务中：

1. 列出全部未解决（正常路径只有 Claimed）的 occurrence，逐个改为 Expired、ResolvedAt=now、ReasonCode=RecoveryExpiredAfterClaim，并写 ScheduleOccurrenceExpired 审计。若所属定义 Active：OneShot 置 Completed/Enabled=false；FixedInterval 以 owner.NextDueAt 优先、否则 occurrence.ScheduledFor 为基准推进到第一个晚于 now 的对齐刻度；ConditionWatch 若仍 Armed 则 NextDueAt=now，否则 null。已 Paused/Cancelled 的定义保持原状态，不暗中触发。
2. 再处理没有未解决认领的 Active 定义：错过时间的一次性任务直接 Completed；FixedInterval 的 NextDueAt 若 <= now，推进到严格晚于 now 的下一对齐刻度；ConditionWatch 不在 R6 重评估或触发。
3. 返回修复次数：过期（或清理相关）的 occurrence 数，加上第二轮因无认领而单独推进的到期调度数；不是执行触发次数，也不为已随 occurrence 过期而一并推进的所属调度重复计数。整个 R6 不调用策略、决策管线或执行器；后续认领仍需门禁打开。

## 9. 只读 Replay

### 9.1 独立组合根与数据访问

ReplayHost.Build(databasePath) 只注册：SqliteDatabase、IReplayDataSource（SqliteReplayDataSource）、FakeWorldSchema 作为 IGameStateSchema、PortfolioScoreProjector、StateProjector、ReplayClock 和 ReplayEngine。它不是 HostApplication 的过滤版本，而是专门的只读组合。

SqliteReplayDataSource 先要求数据库文件已存在（否则 FileNotFoundException），随后以 Microsoft.Data.Sqlite 的 Mode=ReadOnly、Pooling=false 打开同一文件；实现接口只提供 List 方法：观察到投影演进所需全部事实、指定时间窗内的决策、行动、行动转换、验证记录、检查点。它不调用 EnsureCreated、不迁移、不获取排他租约，也不暴露任何写方法。

CLI：dotnet ...Synvanta.Automation.Host.dll replay --database <existing-db> [--from <iso-8601>] [--to <iso-8601>] [--output <json-path>]。未给 --output 时向 stdout 输出 camelCase、缩进、枚举为字符串、时间为 ISO-8601 字符串（UTC 偏移、去除无意义的尾随小数秒）的 JSON。0 成功；1 重放失败（缺失数据库、损坏/旧结构、IO 等）；2 参数配置无效（缺少数据库、非法/颠倒时间）；64 用法错误（未知选项、缺选项值）；帮助返回 0。

### 9.2 重放算法与报告

1. 校验 From <= To（若两者均提供）。加载观察、决策（可按 From/To 过滤 decided_at）、全部行动、全部转换、全部验证与检查点。
2. 按 IngestSequence 顺序重放观察：跳过 InvalidNormalization 或缺少规范化数据的观察；在内存中把已持久化的 NormalizedUpdates 交给纯 IStateProjector.Decide，依次应用 ApplyProjection 或 QuarantineObservation.NextProjection。不重新归一化原始载荷，也不重新调用策略、决策门禁、验证器或执行器。为每个可重放观察生成 ReplayedProjection（当前 revision、观察序列、规范化哈希、是否一致）。
3. 检查最新检查点（revision 最新，平手取创建时间最新）：通过其 through_ingest_sequence 找到重放前缀的投影，重算哈希并核对 revision。没有检查点时给 Warning；序列缺失或内容偏差给 Error。
4. 审计已记录决策：Rejected 决策必须有至少一个原因且不得关联 Action；Accepted 决策必须关联已持久化 Action，重放投影中存在其 BasedOnProjectionRevision 且当时一致，并且 Action 的 DecisionId、ActionType、BasedOnRevision、BasedOnObservationId 与该提案一致。这里验证的是历史记录一致性，不重新评估策略、前置条件或种子是否会产生同一提案。
5. 审计行动：按行动聚合转换，逐一核对合法状态转换、从 Proposed 开始、Sequence 从 1 连续、上一步终态等于下一步起点、终态之后不再转换、历史最终 To 等于持久化状态、只有一个 Dispatched 历史项且等于 DispatchAttemptCount；Confirmed/Failed 必须有持久化验证记录且 LatestVerificationId 指向存在记录，确认的验证结果须为 Confirmed、观察效果 ExpectedStateObserved、因果为 ProvenByAuthoritativeLink 或 ProvenByExplicitExclusion 且无意外路径；Failed 的结果须为 Failed 且有 AuthoritativeRejection 或 NonExecution 证明。其他终态不再追加验证硬守卫。该审计不重新运行验证器。
6. 报告字段：ReplayId、GeneratedAt、From、To、ReadOnly、ObservationsReplayed、DecisionsChecked、DecisionsMatched、ActionsChecked、Mismatches、Projections、Decisions、Findings。Mismatches 只统计 Severity=Error 的发现项；Warning（例如尚无检查点）不使 Mismatches 非零但仍是 Findings。重放调用没有写入端口；ReplayId 与 GeneratedAt 每次不同，其余内容来自持久事实与纯投影，可重复比较。

### 9.3 范围限制

- From/To 只筛选决策列表，不裁剪观察、行动、转换、验证与检查点；投影检查点核对始终针对完整观察前缀。
- 报告是逐表读取的一致性审计，不是跨所有表同一 SQLite 快照事务的报告；若同时对运行中的宿主重放，期间提交的新历史可能使不同列表处于不同时点。建议对已停宿主数据库做正式归档重放。
- 重放不执行策略与准入，所以“DecisionsMatched”不表示策略在重放时必然再次提出同样提案；它表示已记录决策满足当前实现的投影/元数据一致性检查。
- 不检查真实游戏服务器，不检验摘要密码学真实性，不替代备份/恢复或长期日志留存方案。

## 10. 契约与文件速查

| 主题 | 主要位置 |
| --- | --- |
| 恢复契约与实现 | Contracts/Recovery/RecoveryContracts.cs；Core/Recovery/RecoveryManager.cs |
| 调度契约与实现 | Contracts/Scheduling/SchedulingContracts.cs；Core/Scheduling/SchedulerCore.cs；Simulation/FakeWorldConditionEvaluator.cs |
| 重放契约与引擎 | Contracts/Replay/ReplayContracts.cs；Core/Replay/ReplayEngine.cs |
| 检查点 | Contracts/State/CheckpointContracts.cs；Core/State/StateCheckpointHasher.cs；SqlitePhase4Repositories.cs |
| 只读重放数据源与组合 | Persistence.Sqlite/SqliteReplayDataSource.cs；Host/ReplayHost.cs、ReplayCli.cs |
| 租约与 Host | Persistence.Sqlite/SqliteHostLease.cs；Host/HostApplication.cs、LeasedHost.cs |
| 门禁、监督与循环 | Contracts/Runtime/IRuntimeGate.cs；Runtime/RuntimeGate.cs、RuntimeSupervisor.cs、RecoveryOptions.cs、SchedulerOptions.cs、SchedulerLoopService.cs |
| 迁移 | Persistence.Sqlite/Migrations/0003_phase4.sql |

## 11. 测试映射（详细数量见阶段报告实测记录）

- Phase4RecoveryTests：R0–R7 阶段与持久化、行动遗留转换/不重派发、Inbox 与已提交观察证据对账、快照失败与重试、检查点篡改。
- Phase4RegressionTests：未变化全量快照的再次恢复、未注册条件评估器拒绝、调度返回值只计新认领。
- Phase4SchedulerTests：FixedInterval 无追赶推进、ConditionWatch 需要新鲜已提交观察才重评/回臂/再触发、R6 过期 Claimed 且不触发。
- Phase4HostTests：同进程 Host 排他租约互斥与释放、RuntimeSupervisor 在恢复失败时保持门禁并按间隔重试成功。
- Phase4ReplayAndHostTests：只读组合隔离、重放不改写数据库、检查点/决策/行动一致性、Replay CLI 输出与错误码、真实 Host 进程自动运行/第二宿主拒绝/重启后重放。
- 原有 Architecture/Core/Persistence/Integration 回归继续运行。Fake 条件动作/状态名称只存在于 Simulation、FakeAdapter 与测试，不进入 Core 或 Contracts。
