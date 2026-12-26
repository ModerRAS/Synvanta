# Phase 5 · 系统验收、长稳与压力测试设计

> 状态：**完成，等待用户最终审核**。范围是 Synvanta 虚构运行时内核的系统验收，不接入真实游戏。阶段报告、实测数字和剩余限制见 [README.md](README.md)。

## 1. 验收目标与原则

Phase 0–4 已分别验证契约、持久化、行动闭环、恢复/调度/Replay。Phase 5 不新增游戏能力，而是用独立证据检查这些能力组合后是否仍成立：

1. **故障窗口真实**：至少一个窗口由操作系统强杀独立子进程，而不是在同一个进程内抛异常模拟。
2. **状态可解释**：验收同时看业务终态、槽位、数据库计数、恢复结果和只读 Replay，不能只看进程退出码。
3. **可重复**：压力和长稳使用注入时钟与固定种子/固定数据，结果可重复，不靠真实等待数小时。
4. **缺陷闭环**：审计发现可复现缺陷时先修复生产代码，再补回归测试和升级路径；不通过删除约束或伪造字段绕过。
5. **不污染生产**：崩溃测试宿主和故障注入只在 tests/ 下；生产项目没有测试后门。唯一的生产变更来自两个已确认缺陷的修复。

## 2. 验收分层与证据

| 层 | 做法 | 代表测试/工具 |
| --- | --- | --- |
| 全量回归 | 每个阶段既有契约、状态机、仓储、宿主、架构约束继续通过 | 四个测试项目，见报告 |
| 真实崩溃 | 单独可执行进程写持久化外部世界，父进程在耐久生效后硬杀 | tests/Tools/CrashTestHost；Phase5CrashAcceptanceTests |
| 确定性长稳/压力 | 真实 SQLite 文件 + ManualClock + 逐次强不变量检查 | Phase5StressTests |
| 故障与恢复边界 | 快照故障、不可用检查点、未决认领过期、预派发三态清理 | Phase4RecoveryTests、Phase4RegressionTests、Phase5BoundaryTests、Phase5RecoveryPersistenceTests |
| 升级与持久化不变量 | 从 Phase 3 schema 含数据原位升级到最新；校验外键/索引/触发器 | Phase5MigrationTests |
| 调度边界与回臂 | OneShot 重试、暂停错过、取消固定间隔、条件监视布防、过期未决 | Phase5BoundaryTests、Phase5SchedulerRetryTests、Phase4SchedulerTests |
| Replay 边界 | 同时刻检查点取高 revision、空历史警告、反向窗口拒绝、长稳后全量校验 | Phase5BoundaryTests、Phase5StressTests、Phase4ReplayAndHostTests |
| 可运行闭环 | Release Host 启动真实进程、Fake 策略运行、SQLite 写库、独立只读 Replay | HostCliProcessTests；人工端到端演示 |

### 2.1 CrashTestHost：测试专用的耐久外部世界

[tests/Tools/CrashTestHost/Program.cs](../../tests/Tools/CrashTestHost/Program.cs) 是测试项目，不在生产源码中，也未被生产项目引用。它提供三个模式：

- live：正常启动 Fake 流程，用于调试测试宿主本身。
- crash-after-apply：测试用 DurableFileAdapter 把虚构世界变化写入文件 world.json（例如 BuyItem 扣款、加物品、推进位置），写 signal 文件后阻塞在“外部已生效、回执尚无返回”的窗口。
- recover：用同一个数据库再次启动，执行恢复、只读观察/对账、随后一次轮询及再次 Replay，输出 recover-result.json。

真实测试 [Phase5CrashAcceptanceTests](../../tests/Synvanta.Automation.Integration.Tests/Phase5CrashAcceptanceTests.cs) 启动独立 crash-after-apply 进程，确认 signal 已出现且子进程仍存活，再 Process.Kill(entireProcessTree: true) 并等待退出。此时检查 world 文件：AccountBalance 已从 1000 变为 990、ItemCount 从 3 变为 4、position=1，证明外部效果耐久；SQLite 中该次派发仍在已落盘状态，没有成功回执事务。再次启动 recover 进程，同一个数据库和 world 文件必须：

1. 恢复阶段把已派发行动收敛到不确定/待证据终态，不重新调用外部执行；
2. world.position 仍为 1，且没有第二次 BuyItem 生效；
3. Recovery 达到 Ready，行动尚未被无证据地 Confirmed；
4. 随后一次 poll 让权威 Fake 世界事件进入 Inbox/观察与验证路径，行动才按证据确认，槽位释放；
5. 再次恢复/Replay 不产生重复行动、成功回执或 mismatch。

这验证了“外部动作已发生但客户端不知道”的经典窗口，不是把 FakeExternalSystem 的内存世界重启回默认值当作成功。

### 2.2 确定性压力/长稳

[Phase5StressTests](../../tests/Synvanta.Automation.Integration.Tests/Phase5StressTests.cs) 使用真实临时 SQLite 文件/WAL 和 ManualClock。所谓“长稳”是加速的确定性状态演化，不是真实挂机数小时。

**行动 soak：1000 次严格串行 GainExperience。**

- 每次检查等级精确等于初始值加已确认次数；
- 每次生成提案、通过真实决策门禁与 SQLite 准入，只派发一次；验证协调器在回执观察摄入后完成验证，最终必须是 Confirmed/Confirmed、DispatchAttemptCount=1、槽位为空；
- 1000 轮后检查行动表、成功回执、Accepted 决策、Dispatched 转移各恰好 1000；没有其他状态/attempt 的行动；FakeExternalSystem 实际 DispatchCount=1000；SQLite PRAGMA integrity_check=ok；
- 随后关闭门禁执行真实 Recovery：Ready、R0–R7 八个阶段全部 Completed；
- 用独立只读 ReplayHost 重放：ReadOnly=true、DecisionsChecked=Matched=ActionsChecked=1000、Mismatches=0、无 Error finding、投影观察重放数 1002；
- 记录 action 循环、恢复、重放耗时，以及主库/WAL 文件大小。

**固定间隔调度 soak：250 个对齐 tick。**

- 使用 NoProposalStrategy，只验证调度本身不制造行动；间隔 1 秒，从 runAt 起逐 tick 调 RunAsync(due)，每个 tick 第一次必须认领 1，第二次同 due 必须认领 0。
- 最终 occurrence 恰好 250 个、scheduledFor 各不相同且等于对齐刻度、全部 Completed/TriggerEvaluated，DecisionIds 为空；调度仍 Active，NextDueAt 是下一个未来刻度；
- 观察数=初始快照 1 + 每 tick 刷新快照 250 = 251；actions=0、槽位为空、DispatchCount=0；
- 记录吞吐。没有对 1000 个并行宿主或大规模真实网络延迟做承诺。

### 2.3 故障、恢复与 Replay 边界

除阶段 4 已有的“快照不可用关闭 Ready 后重试成功”“较新检查点内容哈希不符拒绝恢复”“已提交回执观察但回调未运行可从持久化证据重收敛”等，Phase 5 新覆盖：

- 同时刻创建的两个检查点由 Replay 按 revision 取较新者；空历史给出 checkpoint 警告；反向时间窗在查询前被拒绝。
- 暂停期间错过的 OneShot 在恢复启用时直接 Completed/Enabled=false 且没有 occurrence/触发；取消的固定间隔不能再次认领。
- 恢复将已认领但未解决的 OneShot 与 disarmed ConditionWatch 标 Expired，不用旧触发重新布防或触发。
- 恢复对数据库里合法持久化的 Proposed/Validating/Accepted 三态行动均可取消并释放槽位；详见第 3 节。
- 从真实 Phase 3 schema（迁移版本 3，含 observation/projection/decision/action/slot）原位升级，不丢行。

## 3. 发现并修复的生产缺陷

### 3.1 预派发取消与 SQLite CHECK 冲突（数据层缺陷）

**位置**：RecoveryManager.TryRecoverAsync 的 R2 预派发清理；旧 0002_phase3.sql 的 actions 派发检查。

**原因**：Phase 0 状态机明确 Proposed→Cancelled、Validating→Cancelled、Accepted→Cancelled 是合法派发前取消，FinalStatus=Cancelled、释放槽位，不应有外部写。R2 也按此实现。但旧 actions CHECK 把 Cancelled 与 Dispatched/Indeterminate 等放入同一组，要求 dispatch_attempt_count=1、dispatch_time 非空、dispatch_intent_json 非空。正常 Phase 3 准入在同一事务内从 Proposed 到 Dispatched，不会自然留下中间行，因此 Phase 4 全绿也未暴露；一旦数据库中确实存在待清理的派发前行动，R2 保存 Cancelled 会违反 CHECK，行动与槽位清理失败。

**修复**：新增前向迁移 [0004_phase5_actions_cancel_check.sql](../../src/Synvanta.Automation.Persistence.Sqlite/Migrations/0004_phase5_actions_cancel_check.sql)，在单事务内按 SQLite 表重建流程创建新 actions、复制全部显式列、重建两个索引和 no-delete 触发器。新 CHECK：

- 非 Cancelled 的派发后状态仍必须有且只有一次派发和完整派发证明；
- Proposed/Validating/Accepted/Rejected 必须 attempt=0、dispatch_time 和 dispatch_intent 为空；
- Cancelled 只允许两种形状：未派发（attempt=0 且两字段空）或已派发（attempt=1 且两字段非空）；半套证明仍被数据库拒绝；
- 继续强制 FinalStatus 与终态一致、唯一 active action 和 append-only 删除保护。

**迁移执行器**：[SqliteDatabase.cs](../../src/Synvanta.Automation.Persistence.Sqlite/SqliteDatabase.cs) 在迁移期间于事务外关闭 foreign_keys（SQLite 不允许在事务中切换），事务内执行前向迁移与完整性检查，提交前运行 PRAGMA foreign_key_check，只要有引用不一致就抛错回滚，finally 恢复 foreign_keys=ON。这样引用 actions 的子表无需关闭外键运行期或伪造数据。未修改历史迁移 0001–0003，旧库与全新库都向前到版本 4。

**验证**：Phase5RecoveryPersistenceTests 用合法 ActionStateMachine 转换和仓储写入三种真实持久化遗留，R2 后全部 Cancelled、attempt=0、无派发时间/意图、无验证/回执、槽位释放、历史含 RecoveryPreDispatchCancelled。Phase5MigrationTests 手工创建版本 3 数据库并写入真实 observation/projection/decision/Proposed action/slot，再从 provider EnsureCreated：行与槽位保留，随后可通过仓储保存 Cancelled；foreign_key_check=0、索引 2 个、触发器 1 个、schema_migrations=4、再次升级幂等且删除仍被触发器拒绝。

### 3.2 OneShot 可重试 Skip 被错误永久消耗（调度缺陷）

**位置**：SchedulerCore.ProcessClaimedAsync 解决事务。

**原因**：TriggerAsync 的 TriggerOutcome.Skipped 携带 rearmOrRetry 标志，用于区分“基础设施/刷新失败，本次没走到策略评估”和真实评估完成/不可重试异常。ConditionWatch 使用了该信息，但 OneShot 分支仅判断 Kind，把任何结果都写成 Completed/Enabled=false/NextDueAt=null。一次可恢复的门禁暂失、快照抓取失败、刷新被拒、投影不一致、未产生新序列等都会让已到期的 OneShot 永远消失，并对外伪装成正常完成。这是独立只读代码审计发现的高置信路径。

**修复**：仅当 outcome.Completed 或非可重试时，OneShot 才终态 Completed/disabled。可重试 Skip 时原 occurrence 保持 Skipped/原因码/空决策作为审计记录，调度保持 Active/Enabled 并设置新的下次到期时间，重试由新 occurrence 表示。若 now 等于刚跳过的 scheduledFor，则 retryDue 设为 now+1 微秒，避免 UNIQUE(schedule_id,scheduled_for) 让同一时刻重试永远插不进；否则 retryDue=now。策略/决策异常返回的可重试 Skip 也走该路径；TriggerException 等非可重试 Skip 仍结束。

**没有改变的安全边界**：未认领且暂停错过的 OneShot 仍不补发；已认领后进程崩溃未解决的 occurrence 仍由 R6 标 Expired、不自动再触发；重试不绕过策略/决策门禁、不直接派发外部写。可重试 OneShot 保持 Active 时会持续在后续周期重试，当前没有最大尝试次数、退避或运维告警；可暂停/取消终止。这是有意的可用性修复，也是残余边界。

**验证**：Phase5SchedulerRetryTests 两个用例。快照源抛短暂异常：第 1 次认领后调度仍 Active、NextDueAt 严格晚于同 due，occurrence 为 Skipped/RefreshUnavailable 且无决策；恢复源并推进时钟后新 occurrence Completed/TriggerEvaluated，调度 Completed/disabled；同 due 再跑不重复，共 2 个 occurrence。另一用例用可切换的 StaleObservationPipeline 装饰器让第一次 Ingest 返回旧 IngestResult，验证 NoNewObservation 同样保留意图并由真正新的摄取完成。原暂停错过/取消/未决过期用例继续通过。

## 4. 验收结论边界

- 通过的是虚构 Fake 适配器、单机单宿主协作租约、单 SQLite 文件上的工程验收；不是对真实游戏协议、真实网络延迟、反检测或分布式部署的认证。
- 崩溃证据是进程被操作系统强杀（非正常 shutdown、非同进程抛异常），不是断电、磁盘损坏或内核崩溃；只验证了 post-apply 窗口及后续恢复/轮询幂等。
- 压力证据是可重复加速测试，未做 24 小时以上真实挂机、GC/原生堆长时间泄漏曲线、跨机器吞吐对比或容量规划；报告数字只是一次环境实跑。
- 故障矩阵覆盖了代码明确处理的高价值路径，不是乱序/损坏输入的全组合穷举或形式化证明。
- 没有新增真实游戏接入、多主机锁、归档压缩、Cron/时区调度或 Replay 再执行；详见报告“已知问题与未完成项”。
