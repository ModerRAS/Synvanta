# Synvanta 实现思路与关键不变量

> 当前态实现说明，对应 Phase 5 验收后的 main。先看 [架构图](architecture.md) 了解组件位置，再读本文理解为什么这样实现以及改代码时不能破坏什么。精确边界以源码、迁移和测试为准；历史取舍见阶段文档。

## 1. 总体取舍：先把不确定性变成可恢复的持久事实

Synvanta 的核心不是“调用一个游戏 API”，而是解决自动化中最容易出错的三件事：

1. **看到的不一定是真实/完整状态**：外部观察可能乱序、重复、缺失基线、投影冲突。因此先保留原始观察，再经游戏 Normalizer 和通用 StateProjector 得到显式一致性状态，不猜测补状态。
2. **发出请求不等于行动成功**：网络超时/进程崩溃时外部可能已经生效。因此“派发证明”“回执/观察”“效果验证”分开持久化与判断；有派发可能就不能盲目重发，证据不足必须保持不确定。
3. **成功/失败处理到一半进程可能死掉**：因此状态、审计、Outbox、回执 Inbox、调度认领先写 SQLite，再推进下一步；恢复通过重读持久事实收敛，而不是依赖内存回调或重启外部世界。

实现选择模块化单体 + 端口反转 + SQLite，而非微服务/分布式事务：当前目标单机单进程、依赖少、可确定性测试。代价是单机单槽、吞吐和可恢复性受一个 SQLite 文件与宿主锁约束，见 [Phase 5 报告](phase-5/README.md) 的已知边界。

## 2. 端口与纯规则分层

- **Contracts** 只含接口、值对象、枚举、DTO、错误原因常量。标识（ObservationId、DecisionId、ActionId、ScheduleId 等）和 UtcInstant（UTC 微秒精度）贯穿持久化与重放。
- **Core** 通过构造函数接收 IUnitOfWork、IClock、端口集合，不直接 new SQLite/网络/文件；纯规则（ActionStateMachine、策略/目录/验证器/条件评估器接口）可单测，不依赖宿主进程。
- **Persistence.Sqlite** 提供事务、CAS、唯一约束、不可变历史。不把调度、验证等业务判断放进 SQL 触发器；约束只守数据库不变量（例如终态一致、槽位、派发证明）。
- **Runtime** 负责何时调用 Core 用例（轮询/维护/策略/调度/恢复重试）和门禁，不自行决定动作结果。
- **Host** 仅默认组合根。当前默认把引擎与 Fake 一起注册，不代表游戏实现可以混入引擎，也不是动态插件系统。接入边界见 [integration-guide.md](integration-guide.md)。

改通用逻辑优先放 Core；改持久化不变量用前向迁移而非改旧迁移；不要为某游戏在 Runtime/Core/Host 加 if(gameId) 或引用游戏类型。

## 3. 观察与投影：原始事实与解释分开

数据形状（见 [ObservationContracts.cs](../src/Synvanta.Automation.Contracts/Observation/ObservationContracts.cs)、[StateContracts.cs](../src/Synvanta.Automation.Contracts/State/StateContracts.cs)）：

- 适配器产出 RawObservationEnvelope：来源 SourceId、可选协议版本/requestId/actionId、RemotePosition 和原始字节 payload。内核不解析真实游戏字节。
- IObservationNormalizer 按 SourceId 匹配，纯转换原始 envelope 为 NormalizedObservation（声明 schema、结果远端位置、NormalizerRef 和更新列表）。未知来源/坏协议/坏 JSON 抛 NormalizationException；管线将其作为无效归一化结果保留/隔离，不能把异常包装成猜测状态。
- 支持 NormalizedUpdate：FullSnapshot、AbsoluteSet、RelativeDelta（要求 RequiredBase 且 schema 允许）、EventUpdate。远端 position 是由适配器维护的协议游标；本地 revision/ingest sequence 由引擎权威递增，两者不能混为“时间戳”。
- IGameStateSchema 校验 GameState/StatePath/DomainValue 并应用类型化 delta；状态使用 DomainObject {ContractRef, ObjectValue}，因此引擎通用存储/比较/重放而无需知道游戏字段。

ObservationPipeline 在一个 SQLite 工作单元中完成原始观察入库、调用 normalizer、请求 StateProjector 决策（ApplyProjection / NoProjectionChange / QuarantineObservation）、保存投影、证据/审计及需要的事务效果。提交后才调用 IObservationCommittedHandler（Host 注册 VerificationCoordinator），这样回调失败不会让已提交观察丢失，恢复 R5 能扫描重读。冲突会显式反映到投影 Consistency（例如 RecalibrationRequired），策略/调度/验证都不得把不一致投影当正常状态。

FakeWorldNormalizer/FakeWorldSchema/FakeWorldStateReader/FakeWirePayloads 是虚构值对象样例，不是真实游戏协议。游戏字段、schema ID、normalizer ref 必须独立（Game normalizer 的 Source 不得复用 "fake-game"）。

## 4. 决策门禁与行动串行状态机

### 4.1 纯策略只提议

IStrategy.ProposeAsync(StrategyContext) 接收投影、时钟 Now、确定性种子、可选 TriggerInfo，返回零个或多个 ActionProposal（动作类型、参数、基于哪次观察/revision、前置条件列表、预期效果）。策略不持有派发器或仓储写权限；不完整/不一致/不属于本游戏 schema 的投影应不提议。任何提案仍须过引擎门禁，策略自报“合法”不算数。

DecisionPipeline 使用 IActionCatalog 验证类型/参数/预期效果，用 IPreconditionEvaluator 对声明 contract 做结构化评估（Satisfied/Unsatisfied/Unknown），结合基线/一致性等门禁产生确定性 DecisionRecord（AcceptedForAction 或 Rejected + 原因）。每次决策追加审计。Id/时钟/种子写入记录，使 Replay 可核对记录结果与事实是否一致。

### 4.2 行动状态机是唯一状态变更入口

11 状态与合法边见 [架构图第 6 节](architecture.md)（行动状态机） 和 [ActionStateMachine.cs](../src/Synvanta.Automation.Core/Actions/ActionStateMachine.cs)。终态 Confirmed/Failed/Rejected/Cancelled；Indeterminate 是“结果未决但占槽”的活跃状态而不是终态。验证明确失败才 Failed；证据不足绝不能因为超时就假确认，截止后只是验证输入/裁决依据变化，行动按守卫合法终态或保持不确定。

保存行动（IActionRepository.SaveAsync）是 CAS：Expected row_version 匹配才可写入 Next；必须有合法转移/证据关联；首次插入 AcquireSlot，终态 ReleaseSlot。数据库还强制：至多一个 active_marker 行（唯一非终态槽），终态字段与 status 一致，dispatch_attempt_count 0/1，未派发状态不能带派发时间和意图，已派发证明写入后不能再次派发。不能通过 raw SQL 或“测试需要”伪造状态绕过合法转移/事务。

### 4.3 一次派发与不确定处理

DecisionPipeline 的接受路径在同一准入事务内把行动推进到 Dispatched、写槽位、DispatchIntent（含请求类型/参数/RequestSha256）、尝试计数=1 并写 Outbox；因此已提交的 Dispatched 行动就是唯一派发意图。之后 ActionMaintenanceService（仅 Gate Ready）调 ActionDispatcher.DispatchPendingAsync，Dispatcher 在事务外读取并确认持有者是 Dispatched 且派发证明完整，再在事务外调用 IActionExecutor.DispatchAsync；进程内 attempted 集合避免同一实例重复调用，结果事务失败/崩溃留给恢复，不自动重发。回执/异常映射：

- Accepted：写入回执与 Inbound/响应观察，行动转 AwaitingObservation；随后 DrainPendingInboundAsync 摄取并触发效果证据验证。回执 Accepted 不是 Confirmed。
- NotExecuted：外部明确未执行，回执落库时行动转 Failed（终态并释放槽位），不盲目重发。
- Ambiguous、空回执、超时/取消或其他异常、未知 kind：规范化/回落为 Ambiguous，行动转 Indeterminate 保留不确定，绝不自动再派发。

即使进程在“外部已生效、回执未写入”窗口崩溃，持久化派发证明仍使恢复知道可能已发出，不能重发。Phase 5 CrashTestHost 以文件耐久世界真实硬杀验证该窗口。真实游戏适配器必须诚实区分回执类别，不能把网络超时都当未执行。

## 5. 证据验证：比“看起来变了”更严格

IActionVerifier 声明受影响路径 DeclareAffectedPaths、判断新观察是否相关 IsRelevant、基于 VerificationContext（action、基线、投影、相关观察、意外变化路径、时间/截止标志）给 VerificationResult。通用 VerificationCoordinator 做硬守卫；游戏验证器负责理解自己协议的权威成功/拒绝证明和业务允许偏差。

关键思想：确认必须是权威因果证明（例如游戏回执+对应事件、带 actionId 的权威结果，或明确排除因果的未执行证明），不能仅因为数值碰巧变化、某个状态后来变成预期值就确认是这次动作造成。意外变化默认阻止 Confirmed；带解释的 over-delivery/奖励只能在因果权威且解释充分时接受。证据不足 NeedMoreEvidence、未知 Indeterminate；投影不一致或关联不上不得硬确认。已有/缺失回执、已消费 Inbox、已持久观察但未执行回调等窗口由恢复 R3/R5 重读处理。

验证记录/证据/转移与释放槽位在事务中一致提交；进程死在派发后/验证前不会留下“终态已确认但槽位仍占用”或相反的内存态。细节见 [Phase 3 设计](phase-3/design.md)、[Phase 4 设计](phase-4/design.md) 与 [VerificationCoordinator.cs](../src/Synvanta.Automation.Core/Verification/VerificationCoordinator.cs)。

## 6. 恢复实现思路：读事实，不重演副作用

RuntimeSupervisor 启动时 Gate 未 Ready。RecoveryManager.TryRecoverAsync 每次新 Run 写 recovery_runs 阶段记录；失败则保持未就绪由 supervisor 定时重试。八个阶段 R0–R7 见 [架构图第 7 节](architecture.md)（恢复门禁）。实现要点：

- R1 检查最新检查点（revision/sequence/hash）；较新检查点内容不一致是错误信号，拒绝恢复而不是拿来覆盖状态。检查点只是完整性与加速的一致性记录，不是签名、也不用于回滚投影。
- R2 只对账非终态行动与槽位：由非终态数量推导期望持有者（多于一个即损坏不变量并失败），必要时用恢复专用 RepairSlotAsync 修槽；对 Dispatched/AwaitingObservation/Verifying 等可能已有外部影响的行动转 Indeterminate（不重发），不在此阶段消费 Inbox。Phase 5 迁移后，持久化 Proposed/Validating/Accepted 这种可证明未派发的遗留也可合法 Cancelled 并释放槽位。
- R3 先处理未消费 Inbox，再取得新的**全量快照**并走正常 ObservationPipeline，确保投影一致。Fake 内存世界重启回默认不是权威持久世界；真实适配器必须能从游戏重新取得全量权威基线。快照不可用/不一致即失败关闭。
- R4 写新检查点（revision、throughIngestSequence、内容 SHA-256），由最新有效投影与观察序列构成。
- R5 分页重读历史候选观察并重验证未终态/待证据行动；不重跑 normalizer/策略/执行器。O(历史观察数) 成本是已知边界，无归档。
- R6 将 Claimed 后崩溃未解决 occurrence 标 Expired 并重算布防/调度元数据；不执行旧触发。可重试 OneShot 的普通 Skip 与崩溃未决不同，前者在 Phase 5 后保留意图重试。
- R7 验证投影一致、无非法多占槽/未终态不一致等不变量；通过后 Ready，worker 才运行。

恢复逻辑和调度/验证协调是协作而非各自写一套状态：共享仓储事务、RuntimeGate、同一完整投影。新增恢复行为必须先回答“崩溃在写前/后各留下什么事实？重读能否收敛且不重发？”。

## 7. 调度实现：认领先持久化，触发经同一门禁

SchedulerCore 三类定义：OneShot/RunAt；FixedInterval/RunAt+正 Interval；ConditionWatch/已注册 evaluator 的 Condition。AddAsync 规范运行态并写 ScheduleDefinitionChanged 审计；Completed/Cancelled 不可重新启用。

每次 RunAsync：若 Gate 未 Ready 返回 0 → 先对已布防/待回臂条件用新鲜已提交观察重评（不直接触发）→ 对到期 Active/Enabled 定义逐个 TryClaimAsync 独立事务。认领事务写 Claimed occurrence（UNIQUE scheduleId+scheduledFor，重复唤醒不重复认领）、推进定义 NextDueAt/Armed/水位、RowVersion+1、审计和 DecisionRefreshRequested Outbox。认领提交后才在事务外刷新快照、摄入新全量 Applied 投影、再调用策略和 DecisionPipeline；解决事务确认 occurrence 仍 Claimed 且 ID 匹配后才写结果/定义。

- FixedInterval AdvancePast 到严格晚于 now 的第一个对齐刻度；停机/落后不补错过 tick。
- ConditionWatch 只有新观察 False 才从 disarmed 回臂；True 才在 armed 时到期；条件不满足/不确定不会用旧投影紧循环。未注册 evaluator 在 AddAsync 写库前拒绝。
- OneShot 正常完成/不可重试失败消耗为 Completed/disabled；暂停期间错过在重新启用时直接 Completed 不补发；恢复未决认领 Expired 不重发。Phase 5 修复：尚在 Active 时因 RuntimeNotReady、RefreshUnavailable、RefreshRejected、NonFullSnapshot/NotApplied、ProjectionNotConsistent、NoNewObservation、评估器缺失或策略/决策前异常等可重试 Skip，保留原 Skipped occurrence 作审计，定义仍 Active/Enabled 并安排新到期时刻（若 now 恰等于刚跳过的 scheduledFor，排到 now+1 微秒以避开唯一键）。重试通过新 occurrence，当前无最大次数/退避；可暂停/取消停止。
- 调度器只建议，不直接派发外部效果。真实游戏的定时策略在 StrategyContext.Trigger 中识别，引擎不硬编码业务动作。

精确分支/审计表见 [Phase 4 设计](phase-4/design.md)、[Phase 5 设计](phase-5/design.md) 和 [SchedulerCore.cs](../src/Synvanta.Automation.Core/Scheduling/SchedulerCore.cs)。

## 8. 只读 Replay：审计记录，不是重新执行

ReplayHost 用单独 ServiceCollection 只注册只读 SQLite 数据源、纯投影器与 ReplayEngine（不取写租约）。它校验：用持久化 normalized updates 重放后的投影一致性/哈希；记录的决策与持久事实的一致性（如接受决策对应行动/基线/投影关联，拒绝决策的原因）；行动记录的状态/终态/证据/回执关联；输出 readOnly=true、projections、decisions、actions、findings、mismatches。ReplayEngine 只依赖 IReplayDataSource、IStateProjector、IClock，不注入 IStrategy、IActionCatalog、前置条件评估器、执行器或 RuntimeGate；所以它不重新生成策略/重跑完整决策门禁/重新执行动作。RunAsync 接受 ReplayRequest（From/To 只用于筛决策）；空历史返回检查点警告，反向窗口直接拒绝。大库全量载入内存且不是跨表快照，适合审计而非并发在线查询。不要把 Replay 改成修库/迁移/重新派发入口。

## 9. 持久化与迁移实现要点

- SQLite WAL，写连接 synchronous=FULL、FK ON、busy_timeout 5s；读连接 Mode=ReadOnly、FK ON。同进程仓储同一 UnitOfWork 写事务串行，CAS 例外映射 PersistenceConcurrencyException。
- schema_migrations 记录已应用版本；迁移 SQL 为嵌入资源按版本升序执行。0001→观察/状态/审计/Outbox；0002→决策/行动/转移/证据/槽位/回执/Inbound；0003→状态检查点/恢复运行/调度/occurrence；0004→重建 actions 修正 Cancelled 派发证明 CHECK（见下）。
- SQLite 重建被其他表外键引用的父表需特殊顺序：迁移执行器在事务外 pragma foreign_keys=OFF，事务内执行迁移并运行 foreign_key_check，异常回滚，finally 恢复 ON；运行期连接从不关闭外键。不得修改已发布旧迁移来修 schema（旧库不会重跑），必须新前向迁移并测旧版含数据升级。
- 0004 CHECK：非 Cancelled 派发后状态需 attempt=1+time+intent；未派发 Proposed/Validating/Accepted/Rejected 需 attempt=0+time/intent 空；Cancelled 允许这两种完整形状但不允许半套证明。保留 final_status 一致/terminal 校验、active_marker 唯一索引、actions 防删除触发器和子表引用。测试 [Phase5MigrationTests.cs](../tests/Synvanta.Automation.Persistence.Tests/Phase5MigrationTests.cs) 从真实 v3 schema 带 action/decision/observation/slot 升级。
- 追加式/不可变表通过 before update/delete 触发器保护；数据库事务保证行动状态、验证、回执/Inbox 关联原子。业务校验仍在 Core/仓储；不要把业务规则下沉成难迁移的触发器。
- artifacts、.db、bin/obj 不进 Git。不要为了测试手工改生产 DB 约束；种子状态用合法仓储/迁移测试显式构造，并在文档/测试命名说明是遗留注入。

Phase 5 的两个实证教训：合法状态机边必须也有持久化形状与真实遗留测试（预派发取消）；“失败/Skipped”不能一律等同完成（OneShot 重试）。将来新增状态/终态/派发或调度语义时同时补状态机、仓储 CHECK/CAS、恢复、Replay、迁移与压力回归。

## 10. 改动定位速查

| 要改的内容 | 先看哪里 | 必须同时考虑 |
| --- | --- | --- |
| 观察/状态投影/schema | Contracts Observation/State；Core Observation/State；Phase 2 design | 幂等、冲突隔离、Replay 哈希、Fake 回归 |
| 决策/行动/验证 | Contracts Actions/Verification/Decisions；Core Actions/Decisions/Verification；Phase 3 design | 11 状态合法边、槽位、CAS、派发证明、硬守卫、回放 |
| 恢复/检查点/调度/Replay | Core Recovery/Scheduling/Replay；Runtime Supervisor；Phase 4/5 design | R0–R7 失败关闭、不重派发、OneShot/固定/条件、只读连接 |
| SQLite 约束/迁移 | Persistence.Sqlite SqliteDatabase/Repositories/Migrations | 旧库带数据升级、FK/索引/触发器、幂等、回滚安全 |
| worker/装配/CLI | Runtime 扩展与 Options；HostApplication/HostCli；integration-guide | 门禁、关闭超时、默认仍 Fake、不要在游戏 commit 改引擎 |
| 游戏协议/策略/动作 | integration-guide；Contracts 端口；Fake 仅作参考 | 游戏专属只进 game/<id> 分支与游戏 commit，不复用 fake.*，不直接借 Fake 夹具冒充引擎 |
