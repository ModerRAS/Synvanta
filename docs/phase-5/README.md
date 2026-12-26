# Phase 5 · 系统验收、长稳与压力测试最终报告

> 状态：**已完成并通过本轮验证，等待用户最终审核**。审核范围是 Synvanta 虚构运行时内核的工程验收；**没有接入真实游戏**，也未把虚构世界的结果表述为真实产品验收。

## 1. 本阶段完成了什么

1. 对照 Phase 0 测试策略、状态机、Phase 4 报告与既有测试盘点验收矩阵，补齐真实子进程崩溃、确定性高量行动/调度压力、升级迁移、调度重试和若干 Replay/恢复边界。
2. 独立只读代码审计与主线程复核发现并修复了两个此前全绿测试未覆盖的生产缺陷：预派发取消与 SQLite CHECK 冲突、OneShot 可重试失败被永久消耗。均有生产修复、回归测试和文档记录。
3. 执行 clean Release 构建、全量测试、独立进程崩溃验收、1000 行动恢复/重放、250 tick 调度压测、v3→v4 原位升级以及 Release Host 端到端演示 + 只读 Replay。
4. 更新当前项目状态、阶段报告与设计说明；历史 Phase 4 文档中被本轮修订的已知限制有明确交叉标注。未改历史迁移 0001–0003，未向生产项目加入故障开关或测试后门。

### 交付文件

| 类型 | 位置 |
| --- | --- |
| 本阶段最终报告 | [docs/phase-5/README.md](README.md) |
| 验收架构、故障修复设计与边界 | [docs/phase-5/design.md](design.md) |
| 测试专用耐久文件世界与可执行 harness | [tests/Tools/CrashTestHost/Program.cs](../../tests/Tools/CrashTestHost/Program.cs)、[项目文件](../../tests/Tools/CrashTestHost/CrashTestHost.csproj) |
| 真实崩溃重启验收 | [tests/Synvanta.Automation.Integration.Tests/Phase5CrashAcceptanceTests.cs](../../tests/Synvanta.Automation.Integration.Tests/Phase5CrashAcceptanceTests.cs) |
| 长稳/压力 | [Phase5StressTests.cs](../../tests/Synvanta.Automation.Integration.Tests/Phase5StressTests.cs) |
| 故障、恢复、Replay、调度边界 | [Phase5BoundaryTests.cs](../../tests/Synvanta.Automation.Integration.Tests/Phase5BoundaryTests.cs) |
| 预派发三态取消回归 | [Phase5RecoveryPersistenceTests.cs](../../tests/Synvanta.Automation.Integration.Tests/Phase5RecoveryPersistenceTests.cs) |
| OneShot 可重试回归 | [Phase5SchedulerRetryTests.cs](../../tests/Synvanta.Automation.Integration.Tests/Phase5SchedulerRetryTests.cs) |
| 旧库原位升级与不变量回归 | [tests/Synvanta.Automation.Persistence.Tests/Phase5MigrationTests.cs](../../tests/Synvanta.Automation.Persistence.Tests/Phase5MigrationTests.cs) |
| 修复 1：前向 schema 迁移 | [0004_phase5_actions_cancel_check.sql](../../src/Synvanta.Automation.Persistence.Sqlite/Migrations/0004_phase5_actions_cancel_check.sql)、[SqliteDatabase.cs](../../src/Synvanta.Automation.Persistence.Sqlite/SqliteDatabase.cs) |
| 修复 2：调度重试 | [SchedulerCore.cs](../../src/Synvanta.Automation.Core/Scheduling/SchedulerCore.cs) |
| 项目/测试图 | [Synvanta.Automation.slnx](../../Synvanta.Automation.slnx)、[ProjectGraphTests.cs](../../tests/Synvanta.Automation.Architecture.Tests/ProjectGraphTests.cs)、[Integration 测试项目](../../tests/Synvanta.Automation.Integration.Tests/Synvanta.Automation.Integration.Tests.csproj) |

## 2. 两个已修复缺陷

### 2.1 恢复时预派发取消无法落库

- **问题**：RecoveryManager R2 对持久化的 Proposed / Validating / Accepted 行动按 Phase 0 状态机合法转为 Cancelled 并释放槽位，但旧 actions 表 CHECK 要求所有 Cancelled 行都有 attempt=1、派发时间和派发意图，保存必然失败。正常准入不会自然留下中间态，所以不是普通回归能发现；它是数据遗留/恢复路径的真实失败。
- **修复**：新增 0004 前向迁移重建 actions 约束：Cancelled 可无派发证明（attempt=0 且时间和意图为空），也可有完整派发后证明（attempt=1 且两字段非空）；其他状态继续受严格约束，索引/删除触发器/子表外键保留。迁移执行器在迁移事务外关闭 FK、提交前执行完整 foreign_key_check，失败回滚，之后恢复 FK=ON。
- **实测**：Proposed、Validating、Accepted 三种由真实仓储保存的遗留分别恢复为 Cancelled/Cancelled、无派发回执/验证/槽位、历史含 RecoveryPreDispatchCancelled。带数据的版本 3 数据库原位升级后行和槽位保留，新的无派发取消可以保存，foreign_key_check=0、索引=2、触发器=1、迁移版本=4，再次 EnsureCreated 幂等。

### 2.2 OneShot 在可重试 Skip 后被错误标为 Completed

- **问题**：运行期可恢复的刷新/门禁/投影/无新观察失败，本应由 TriggerOutcome 的 rearmOrRetry 标志保留意图；但 OneShot 分支无条件写 Completed/disabled/NextDueAt=null，之后永不重试，看起来却像正常完成。
- **修复**：可重试 Skip 时 occurrence 保留 Skipped 与原因证据，OneShot 保持 Active/Enabled 并得到新的重试到期时刻；若 now 等于刚跳过的时刻，retryDue=now+1 微秒以避开 unique(schedule_id,scheduled_for) 冲突。成功或非可重试失败才 Completed/disabled。
- **实测**：快照读取抛短暂异常后，第 1 个 occurrence 为 Skipped/RefreshUnavailable、无决策，调度仍 Active；恢复后新 occurrence 为 Completed/TriggerEvaluated，调度完成；共 2 个、无第 3 次。另一个 NoNewObservation 用例用陈旧 IngestResult 装饰器确定性复现同类保留与重试。暂停错过的 OneShot 仍直接完成不补发，恢复中未解决的 Claimed occurrence 仍过期不重触发。

设计与完整边界说明见 [design.md](design.md)。

## 3. 实际构建与测试结果

### 3.1 环境

- 日期：2026-12-27（本机，UTC+08:00）。
- Windows 11 专业工作站版 10.0.26300；AMD Ryzen 7 7840HS；16 个逻辑处理器；约 88 GB 内存。
- .NET SDK 10.0.301；C#/.NET 10；Microsoft.Data.Sqlite；xUnit v3。
- 构建：`dotnet build Synvanta.Automation.slnx -c Release --no-incremental --nologo -v:q`，最终结果 **0 警告、0 错误**。
- 全量测试：`dotnet test --solution Synvanta.Automation.slnx -c Release --no-build -v:q`，最终退出码 0。

### 3.2 全量测试：170 / 170 通过，0 失败，0 跳过

| 测试项目 | 通过 | 说明 |
| --- | ---: | --- |
| Synvanta.Automation.Architecture.Tests | 10 | 项目图允许新测试宿主，生产层仍无测试引用/依赖倒置 |
| Synvanta.Automation.Core.Tests | 41 | 状态机、恢复、决策、调度核心契约回归 |
| Synvanta.Automation.Persistence.Tests | 9 | 原 8 项 + v3→v4 含数据升级与约束验证 |
| Synvanta.Automation.Integration.Tests | 110 | 原 98 项 + Phase 5 的 12 个新测试用例 |
| **合计** | **170** | 相比 Phase 4 的 157 项净增 13 个用例 |

Phase 5 新增用例分布：真实崩溃 1；行动/调度压力 2；边界 4；预派发三态恢复 3（一个 Theory 的三组数据）；OneShot 重试 2；升级迁移 1。

### 3.3 真实进程硬杀与 Release Host 演示

- CrashTestHost 验收通过：操作系统杀死子进程后，文件世界已耐久扣款/加物品/推进位置；同库同世界重启后恢复不重派发，轮询权威证据后确认，Replay/再次恢复无重复。宿主脚本只位于测试目录，生产二进制不引用。
- 全新数据库 `artifacts/phase5-acceptance.db`（忽略提交）执行 Release Host `run --run-for 4s`，日志出现 `runtime.ready ... readiness=recovered`、4 次策略准入及对应行动周期派发；结束后数据库 **4 个行动全部 Confirmed**、4 条成功回执、4 个迁移版本、1 个恢复检查点，无未结束 Outbox。
- 随后独立进程执行 `replay --database ... --output artifacts/phase5-replay.json` 退出码 0；报告：`readOnly=true`、`observationsReplayed=5`、`decisionsChecked=4`、`decisionsMatched=4`、`actionsChecked=4`、`mismatches=0`，5 个投影 revision 全部 consistent=true。演示数据库/报告位于 gitignore 的 artifacts，不作为交付源码提交。

## 4. 压力/长稳实测基线

以下为最终代码下 Phase5StressTests 的一次 `--output detailed` 实跑输出。数字包含测试进程、真实临时 SQLite/WAL 与验证/审计成本；是一次本机观测值，不是硬性 SLA。

| 场景 | 实测值 | 同轮核对的不变量 |
| --- | --- | --- |
| 1000 次串行 GainExperience | **3870.9 ms，258.3 actions/s** | 最终等级精确 +1000；Server.DispatchCount=1000；1000 个 Confirmed/Confirmed、attempt=1；1000 成功回执、1000 Accepted 决策、1000 条 Dispatched 转移；无非终态/占槽；SQLite integrity_check=ok |
| soak 后恢复 | **80.3 ms** | Ready；8 个阶段全部 Completed；不重派发 |
| soak 后只读 Replay | **176.0 ms** | readOnly=true；DecisionsChecked=Matched=ActionsChecked=1000；mismatches=0；无 Error finding；observationsReplayed=1002 |
| soak 库规模（测试结束点） | **数据库 18,014,208 bytes；WAL 4,247,752 bytes** | 真实 WAL 下快照/动作/证据/审计积累；不代表归档/压缩后的长期磁盘占用 |
| 250 个对齐固定间隔 tick | **432.3 ms，578.2 ticks/s** | 每 tick 首跑认领 1、同 due 重跑 0；250 个不同 aligned occurrence 全 Completed/TriggerEvaluated；当前 NextDue 指向下一未来 tick；观察=251（初始+刷新）；actions=0、调度无派发、无占槽 |

### 长稳含义与解释限制

这里的“长稳”是**确定性加速压力**：ManualClock 驱动 1000 次连续串行状态演化与 250 个固定间隔周期，不是让真实进程挂机 24 小时，也没有测真实网络、电源/硬盘或数天资源泄漏。测试执行期间持续断言每次行动/每 tick 的不变量并在末尾恢复、重放与查库，所以可以证明这条固定工作负载的可重复性质，但不能外推为任意负载或长期 SLA。

## 5. 已知问题、限制与未完成项

### 5.1 当前仍存在的边界

- **只有虚构世界**：Fake 内存世界/文件耐久测试世界都不是真实游戏。没有真实协议适配器、真实网络重试/延迟、真实账号/凭证或反检测验收。
- **单机、单进程、单槽**：宿主锁是同一机器同一文件系统上的 .NET 文件句柄排他租约，不挡绕过该锁直接打开 DB 的程序，不是分布式锁；严格一次只允许一个非终态行动。没有多槽并发或多节点性能结论。
- **崩溃与故障覆盖不是穷举**：真实验收强杀一个外部生效后、回执未返回的独立进程窗口，并检查重启、后续 poll、再次恢复/重放；没有在每个提交点逐一注入掉电、内核崩溃、磁盘位翻转、存储丢失或并发恶意写入。其他故障多为确定性抛错/损坏样本/状态种子，不是完整 fuzz 或形式化证明。
- **OneShot 重试没有上限/退避/告警**：可重试失败后只要调度保持 Active 会继续尝试；暂停/取消可以停止。非可重试 TriggerException、暂停期间错过、崩溃恢复中已 Claimed 未解决而 Expired 的 OneShot 不会补发；这是当前有意边界。固定间隔仍不补错过的刻度。
- **迁移只验证向前 3→4**：历史迁移 0001–0003 不变；没有回滚脚本、自动修复损坏库或在线零停机迁移。升级测试证明带真实持久化行动/槽位可原位保留且外键一致，未测超大库升级耗时。
- **恢复代价与自愈范围**：R5 为关闭回调丢失窗口会扫描历史观察，随历史线性增长；无归档/分段索引/保留策略。门禁失败持续重试但无退避上限或运维告警；检查点只做内容哈希完整性，不是 HMAC/签名，不用于回滚；损坏不变量不会自动修复。
- **Replay 只审计不重跑**：不重新归一化、不重跑策略/准入/验证/派发，只核对持久化事实与记录；From/To 只筛决策；逐表读取非跨表事务快照，并发写入时可能交错；大库全载入内存，无流式/分页。演示与压力后的 Replay 是空载/低并发场景，不是并发压力证明。
- **性能数字环境特定**：报告是一次本机结果，没有多种硬件采样、方差分析、火焰图或容量模型；soak 后磁盘指标只是测试点观测，不是内存泄漏或长期资源泄漏曲线。

### 5.2 本阶段未做（超出已批准范围）

未接入真实游戏、真实协议/适配器、真实账号、远程控制 API、游戏特定策略/验证规则；未做多主机协调、分布式队列、高可用故障转移、数据库集群、压缩归档/数据保留策略、Cron/时区日历、优先级/多槽调度、Replay 可视化/修库、部署打包、发布流水线、鉴权与运维监控。上述是明确的后续范围，不是声称已完成的能力。

## 6. 阶段状态

Phase 5 范围内工程验收、缺陷修复、文档与 Git 提交已完成。**停在 Phase 5 等待用户最终审核；审核前不自行推进真实游戏接入或其他阶段。**
