# 05 · 自动化测试方案

> 状态：Phase 0 评审稿。这里定义**将来必须存在并执行**的测试；Phase 0 本身没有可运行代码，因此没有测试通过数据。每阶段结束只汇报实际执行的命令与结果。

## 1. 测试目标与原则

测试不是验证“正常路径能跑通”，而是证明外部不确定、进程崩溃和故障下核心不变量仍成立。

- 领域不变量用属性测试探索输入空间，用固定种子重放失败用例；集成路径用真实文件和真实子进程。
- 时间全部经可注入 `IClock`；除极少数进程/超时测试外，不靠 `Thread.Sleep` 等待状态。并发测试用屏障、可控门和确定性写串行通道。
- 不使用内存队列或内存仓储替代关键持久化路径；不绕过 Observation Pipeline/State Core/Action Runtime/Verification 让测试“变绿”。
- 不 mock 领域规则再测试 mock；Fake Adapter 是独立维护的虚构外部世界，示例 Normalizer/Verifier/Strategy 按 Contracts 编写。
- 每个测试独立临时目录/数据库，结束后关闭连接并清理；失败保留临时目录路径便于取证。
- 断言同时看结果与证据：状态、`FinalStatus`、槽位、转换序列、`ingest_sequence`、审计事件、Outbox、Adapter 调用次数。

## 2. 测试项目与技术栈

| 项目 | 引用 | 关注点 |
| --- | --- | --- |
| `tests/Architecture.Tests` | 读取所有生产程序集元数据 | 项目依赖、类型引用、静态可变状态、Replay 组合、Strategy 无写能力 |
| `tests/Core.Tests` | Contracts、Core、Simulation 的纯部分 | State Projector、行动转换纯函数、验证硬守卫、门禁纯检查、触发条件；属性测试 |
| `tests/Persistence.Tests` | Contracts、Persistence.Sqlite | 迁移、约束、原子事务、条件更新、真实文件 WAL/重开、故障回滚 |
| `tests/Integration.Tests` | Host、Runtime、Core、Persistence.Sqlite、FakeAdapter、Simulation | 启动/停止、完整闭环、并发、故障注入、子进程崩溃、恢复、Replay、调度、长稳 |
| `tests/Tools/CrashTestHost` | 测试专用可执行 | 注册可控故障装饰器并配合父进程强杀；不含任何生产后门 |

测试框架：xUnit v3 作为执行器；FsCheck（xUnit 集成）用于属性测试与收缩；断言用 xUnit 内置或轻量辅助；不引入重型 mock 框架，故障装饰器/手写 Fake 更透明。包版本将在 Phase 1 restore 时固定到 `Directory.Packages.props`，并验证与 .NET 10 兼容。

测试标签（Trait）：`Category=Unit|Persistence|Integration|Fault|Crash|Replay|Architecture|Concurrency|Soak`；阶段门禁按标签/项目运行。默认 CI 命令：`dotnet test Synvanta.Automation.slnx -c Release --no-build`（解决方案文件名在 Phase 1 定稿）。

## 3. 分阶段门禁与退出标准

| 阶段 | 最小自动化门禁 | 退出标准 |
| --- | --- | --- |
| Phase 1 工程骨架 | 构建；Host 启动→健康→停止冒烟；配置校验；基础架构规则（Core 不引用基础设施） | Solution 可 `dotnet run`，退出码 0，日志含稳定生命周期事件；记录实际结果 |
| Phase 2 状态基础设施 | State Projector 单元/属性；观察到投影链路；SQLite 事务/回滚；重复 DELTA/绝对值优先/非法增量/冲突重校准 | 全部状态不变量和持久化原子性测试通过；无部分提交 |
| Phase 3 行动机制 | 转换矩阵每行/每非法边；槽位串行；门禁；验证四分类/硬守卫；超时/丢响应；完整 Fake 行动生命周期 | 正常成功、拒绝、失败、INDETERMINATE 全部可审计；验证不能在无守卫下确认 |
| Phase 4 恢复与重放 | 真实子进程崩溃后重启；12 类 Fake 场景；恢复不重发；Replay 零外部调用；调度重新取数/重查/去重/恢复 | 故障后所有不变量保持；Replay 只读隔离；调度不直接操作外部 |
| Phase 5 系统验证 | 全矩阵 + 架构依赖 + 并发压力 + 稳定性运行 + 最终验收场景 | 全量测试通过；实际运行报告；文档/已知问题/演示命令齐备 |

每阶段报告只写实际运行的命令、通过/失败/跳过数量、耗时和证据位置；未运行项明确写“未运行”，不就绪的功能不写成通过。

## 4. State Core 与属性测试

### 4.1 独立参考模型

测试内写一个仅供测试的简单参考模型（只支持 Fake schema 的整数字段），对随机观察序列计算期望：每个路径是否被绝对值覆盖、DELTA 基准是否满足、整批是否隔离、位置与一致性是否变化。用相同输入调用生产 `StateProjector`，比较完整 `StateProjection`（含 revision、位置、ID、一致性、GameState），而非只比较几个字段。

### 4.2 属性清单

| 属性 | 生成器 | 必须成立 |
| --- | --- | --- |
| `P-AtomicDelta` | 随机当前投影 + 合法/非法路径、类型、溢出边界、多路径批次 | 要么全部合法更新应用到不可变副本，要么投影除一致性标记外完全不变；无部分路径 |
| `P-AbsoluteDominates` | 同批随机混合 `AbsoluteSet`/`RelativeDelta`（同路径/跨路径、重复/冲突绝对值） | 同路径有绝对值时 DELTA 永不生效；多个不同绝对值导致整批隔离；同值绝对值去重；绝不重复应用 |
| `P-DeltaBaseRequired` | 随机位置（含 null/不同 token/空串）、RequiredBase | 仅当当前 `RemotePosition` 等于 `RequiredBase` 才应用相对更新；否则隔离并重校准，状态不动 |
| `P-RevisionMonotone` | 任意观察序列 | revision 不下降；无任何字段变化不递增；任何可信字段/位置/一致性变化恰好 +1；`LastObservationId` 与状态更新一致 |
| `P-PositionAtomic` | 应用/隔离/无变化/事件混合 | 成功状态更新后位置完全等于 `ResultPosition`；隔离后旧 GameState 与旧位置保持；事件不改变位置 |
| `P-Recalibration` | 冲突注入 + 后续随机更新 | 一次变为 `RecalibrationRequired` 只触发一个请求；非完整快照不能离开；事件不改变它；合法完整快照恢复 `Consistent` 并替换全状态 |
| `P-EventNoMutation` | 仅事件批 / 事件+状态批 | 仅事件不改 revision/位置/GameState；混合批次事件部分只记录证据 |
| `P-Deterministic` | 同当前投影 + 同标准化观察重复调用 | 决策完全相等（用于 Replay） |

对 DELTA 重复应用：属性 `apply(delta)` 到生成前状态，再尝试同一 `NormalizedObservation`，若第一步推进了位置则第二步必须隔离且状态等于第一步之后的值；若 DELTA 数值为零、`ResultPosition` 等于 `RequiredBase` 导致位置未变，允许为 `AppliedNoChange` 但不得再次改变数值（测试显式覆盖）。没有位置元数据的策略不在此列。

## 5. 行动状态机与验证测试

### 5.1 转换矩阵测试

- 参数化测试遍历全部 11×11 状态对：只有 [03 · 状态机](03-state-machines.md#32-合法转换表) 的 19 条边允许；所有终态出边、跳过验证、`INDETERMINATE` 自动转 `FAILED` 等全部拒绝且不写任何变化。
- 对每条合法边分别测每个守卫的通过/不通过版本：槽位不属于本行动、基础 revision 过期、投影不一致、模式非 Normal、截止未到/已到、回执类型错误、硬守卫不满足、`attempt_count=1`、验证器缺失、恢复发现遗留态（T12/T19）；`DISPATCHED → INDETERMINATE` 无论来自超时、异常还是恢复均保留槽位，T19 不得把遗留验证当作成功/失败。
- 属性测试 `P-ActionStateMachine`：从 `PROPOSED` 起随机生成命令序列，检查 (a) 任意时刻至多一个非终态行动；(b) 槽位持有者与唯一非终态行动一致；(c) 终态不再变化；(d) `DISPATCHED` 次数 ≤ 1；(e) `FinalStatus` 仅在四个已解决终态出现且与当前状态一致。
- 崩溃插入：在每类转换的提交前/后强制中断，重开后按恢复规则检查。

### 5.2 门禁与策略权限

- 每个门禁失败原因单独测试：缺失字段/空集合、未知 ActionType、未注册参数/前置条件/效果契约、revision 过期、observation 不是当前、投影不一致、Recovery/Replay 模式、槽位忙。拒绝仍保留 `DecisionRecord` 与审计。
- 并发提交多份有效 Proposal（屏障同时释放）：恰好一份进入准入与槽位，其余 `Rejected(ActionSlotBusy)`；准确记录每份结果。
- `IActionExecutor` 的计数装饰器在拒绝路径断言调用次数 0。
- 架构测试扫描 Simulation/Tests 中 Strategy 类型的字段、构造参数、方法签名及 IL 引用，不得出现 `IActionExecutor`、`IExternalSystemAdapter`、`IObservationSource`、写仓储或 `IServiceProvider.GetService`（不允许服务定位器）。说明：这是受信任代码的结构约束，不是防恶意代码的沙箱。

### 5.3 验证测试

| 验证器返回（或测试替身投喂） | 期望 |
| --- | --- |
| `Confirmed` + 观察到预期状态 + 权威因果证明 + 无未解释意外变化 | `CONFIRMED`，保存 `VerificationRecord`，释放槽位 |
| `Confirmed` 但因果为 `Unproven/NotAssessed` | 硬守卫降级 `INDETERMINATE`，记 `VerificationContractViolation`，不释放槽位 |
| `Confirmed` 但有未解释意外路径 | 不确认；忽略违约结论并降级 `INDETERMINATE`，记 `VerificationContractViolation`，槽位不释放；后续证据仍可按 T18 重验 |
| 截止时投影不一致或验证器未注册，无法启动验证 | 不确认也不失败；按 T12 进入 `INDETERMINATE`；投影恢复一致且有新证据时按 T18 重验 |
| `ExpectedStateObserved` + `Unproven`（对应“相关变化但无法证明因果”） | `INDETERMINATE` |
| `ObservedEffects=Unknown` + `Indeterminate` | `INDETERMINATE` |
| `NeedMoreEvidence` 且截止未到 | 保存本轮记录，回 `AWAITING_OBSERVATION`，槽位保留 |
| `NeedMoreEvidence` 且截止已到 | `INDETERMINATE`，不是 `FAILED` |
| `Failed` 带失败证明 | `FAILED`，释放槽位，证据可查询 |
| `Failed` 无任何失败证明 | 视为 `Indeterminate` |
| `NonExecutionProof` + 显式取消 | 仅经 `VERIFYING → CANCELLED`，保存证明与证据 |

验证器与协调器解耦：纯验证器用表驱动测试；协调器用假验证器（测试项目自建）验证硬守卫与状态映射，不依赖 Fake 游戏规则。

## 6. 并发、故障与持久化事务测试

### 6.1 并发

1. 并行观察：多生产者经 `ObservationPipeline` 并发提交固定数量的观察，屏障释放；每个提交获得唯一且递增的 `ingest_sequence`；最终投影等于按该序号顺序依次应用的结果；无丢失更新/跳号（允许回滚留洞，但已提交序号严格递增）。
2. 并行观察 + 行动：槽位被未解决行动占用时，轮询/观察持续成功提交；验证可继续；新 Proposal 全部因槽位忙拒绝；解决终态与竞争 Proposal 只有一个先成功，不出现两个非终态行动。
3. 同刻调度：多个并发唤醒尝试占用同一 `(schedule, time)` 只成功一次；时钟回拨/重复唤醒不产生第二次触发。
4. 取消竞争：派发意图提交与取消令牌同时触发，断言若 `DispatchAttemptCount=1` 则只能进入等待/不确定，不能取消为无效果；取消前中断才可无效果取消。
5. 条件触发：同一持续为真的条件在等待新观察和 `Armed` 约束下最多触发一次，直到条件在新观察中为假再为真。

### 6.2 持久化事务与故障注入

- 注入点覆盖 `TX-Observation` 的每条写入之后（观察 blob、投影、审计、Outbox、检查点）抛错/触发 `RAISE(ABORT)`，最终连接检查：五类表要么全部反映该事务，要么全部没有；随后合法观察仍可提交且不出现隔离/槽位漂移。
- 注入审计插入失败、Outbox 插入失败、槽位获取失败、行动终态释放槽位失败，验证各自整个事务回滚。
- 回执原子性：在 `TX-DispatchReceipt` 的 `dispatch_receipts`、行动转换、各条 `inbound_observations`、审计写入之后注入失败，断言全部回滚、行动仍为 `DISPATCHED`，无孤立回执/半批 Inbox；重开后恢复按 T9 处理且不调用执行器。
- Inbox 只经 Pipeline 生效：回执提交后、Inbox 消费前，断言投影不因响应观察改变；消费同一 `InboundObservationId` 两次只产生一条 `observations`、一个 `ingest_sequence`、一次状态应用/审计，第二次幂等返回原观察。
- Inbox 消费事务故障：在新建观察/更新投影/标记已消费/写审计之间注入失败，断言观察、投影、消费标记与审计全部回滚且 Inbox 项仍待消费；恢复重试后恰好应用一次。Normalizer 明确拒绝/抛出 `NormalizationException` 时，则已提交 `InvalidNormalization` 观察并标记消费，不得无限重试。
- 重新打开同一真实 SQLite 文件后读取，确认已提交数据与 WAL 持久化；验证外键和 `CHECK`（重复槽位持有者、第二个非终态行动、`attempt_count=2`、非法终态）被数据库拒绝。
- 故障恢复测试使用真实写串行队列，而不是绕过 `IUnitOfWork` 直写仓储；否则不能证明业务事务边界。

### 6.3 故障注入技术

- `FakeClock`：可手动推进、可暂停；验证截止时间不靠真实等待。
- `FaultingObservationSource` / `FaultingActionExecutor` 装饰器：在下一次调用抛超时、丢回执、延迟到门、重复发送观察、乱序、返回各回执类型；记录调用次数/参数。
- `FaultingUnitOfWork`：在指定 SQL 操作前后抛指定异常；只用于事务测试。
- 独立的 `CrashTestHost`：通过命名管道/事件句柄与父测试同步（子进程到达指定点→写信号→等待被杀），父进程 `Process.Kill(entireProcessTree: true)` 强杀后重新启动正常 Host/恢复驱动，使用同一临时数据库。

## 7. Fake Adapter 虚构世界与 12 类模拟

### 7.1 虚构模型边界

`FakeAdapter` 只模拟一个外部世界，全部位于 `Synvanta.Automation.FakeAdapter` 与 `Simulation`，Core 不引用它们：

- 状态字段（仅 Simulation 注册 schema）：`AccountBalance: Integer`（虚构代币，整数，不叫真实货币）、`ItemCount: Integer`、`PlayerLevel: Integer`。
- 操作类型：`BuyItem`（参数商品数量；效果：余额减少、物品增加）、`GainExperience`（参数经验值；效果：经验/等级按虚构规则增加——仅用于让预期效果可观察，不是项目业务规则）。
- 外部世界使用独立整数/JSON 线格式；`FakeGameNormalizer` 将响应/轮询载荷映射为 `GameState`/更新；`FakeGameVerifier` 解释虚构 `ExpectedEffects` 并返回四类判断；`FakeGameStrategy` 是纯策略示例。
- 测试验证的是框架不变量：是否通过 Pipeline、是否原子、是否串行、是否验证、是否持久化、是否重发；不对虚构游戏平衡性/最佳策略做断言。
- Fake Adapter 可模拟两类不同能力的远端：一类提供权威操作回执（带远端操作关联证据），一类不提供任何因果关联；后者用来证明系统在没有远端保证时保守地停在 `INDETERMINATE`。
- **补充验证语义（不属于 12 类故障）——活动加赠/超预期到账**：`BuyItem`/`GainExperience` 的虚构验证规则可以声明“成功条件为领取成功且到账不少于应得数量”。当限时活动加赠使预期 +1 的物品实际 +3 时，测试断言投影记录真实 +3、`VerificationRecord` 给出 `Confirmed` 并记录实际变化量与已解释偏差、槽位释放；不误判为失败或 `INDETERMINATE`。反向用例：多出的数量没有任何回执/活动规则可解释时，不得 `Confirmed`；由业务规则决定是否进入 `INDETERMINATE` 或告警复核。该场景保护“预期效果是验证条件，不是 Core 固定差量”的语义。

### 7.2 12 类场景

| # | 场景 | Fake Adapter / 注入方式 | 期望框架行为 | 对应测试标签 |
| --- | --- | --- | --- | --- |
| 1 | 正常完整快照 | 启动/轮询返回完整 JSON，含可选位置 | 经 Pipeline 标准化并初始化 `Consistent`；保存原始载荷 | Integration |
| 2 | SET 更新 | 外部状态变化后用 `AbsoluteSet` 通知（可带 ExpectedBase） | 绝对值覆盖路径；更新位置（有声明时）；审计 Applied | Unit + Integration |
| 3 | DELTA 更新 | 带精确 `RequiredBase`、`ResultPosition` 的增量；schema 整数加减 | 基准匹配才原子应用；位置推进 | Unit + Integration |
| 4 | 操作成功 | 远端修改独立状态，返回回执并在后续/响应观察中给出权威证据 | `CONFIRMED` 仅经 `VERIFYING`；状态投影反映；槽位释放 | Integration |
| 5 | 操作失败 | 远端明确拒绝且证明未生效/不会再发生 | `FAILED`（或派发前 `NotExecuted`），带证明；槽位释放；不重试 | Integration |
| 6 | 成功但响应丢失 | 远端已生效，Adapter 丢弃响应/断开；后续轮询拿到状态/权威回执 | 先 `INDETERMINATE`；后续证据经验证 → `CONFIRMED`；仅 1 次派发调用 | Fault + Integration |
| 7 | 重复增量 | Adapter 重发同一 DELTA（同 RequiredBase） | 二次不应用；隔离并请求重校准；完整快照后恢复；数值只变化一次 | Integration |
| 8 | 快照与增量冲突 | 同一观察混入 FullSnapshot+DELTA；或同批冲突绝对值/过期基准绝对增量 | 整批隔离、旧投影不动、重校准；保存原始观察；快照恢复 | Unit + Persistence + Integration |
| 9 | 观察乱序 | 先提交 P2 更新，再投递依赖 P0/P1 的旧增量（及带旧 ExpectedBase 的旧 SET） | 旧增量被隔离，旧 SET 带声明基准时被隔离；不按接收时间猜测；请求快照 | Integration |
| 10 | 网络超时 | 分两种：明确未发送（`NotExecuted`）与已发送无回执（`Ambiguous`/超时） | 前者 `FAILED` 无效果；后者 `INDETERMINATE`，不盲目重发 | Fault |
| 11 | 执行过程中程序崩溃 | 子进程在意图提交后/远端已执行后/收到回执前被强杀 | 重启识别未完成行动，标 `INDETERMINATE` 并保留槽位；不自动二次发送；快照对账后验证 | Crash + Recovery |
| 12 | 恢复时发现行动已在远端生效 | 远端状态已改变且快照提供权威操作回执/关联证据 | 恢复先取新完整快照，再经验证转 `CONFIRMED`，释放槽位；执行器调用计数仍为 1 或恢复后 0 次新增 | Crash + Recovery |

补充负向场景：恢复快照只显示“预期状态”但验证器判断因果未证 → 保持 `INDETERMINATE`；恢复时适配器不可用 → 停留 `Recovering`，禁用策略/派发/调度，健康不就绪；远端既无回执也无法排除未执行 → 永久占槽直到有证据（测试不伪造强制清槽）。

## 8. Replay、Scheduler 与系统级验收测试

### 8.1 Replay

- 无写隔离：Replay 组合中尝试解析 `IActionExecutor`/`IExternalSystemAdapter`/可写 `IUnitOfWork` 必须失败；对正常 Host 注入的 Spy Adapter 在 Replay 运行前后计数 0；运营数据库文件哈希/行数不变。
- 重建等价：对多段观察（含事件、隔离、重校准、完整快照）运行 Replay，最终投影与线上记录逐字段相等，中间每步结果相等；按 `ingest_sequence` 而非篡改 `ReceivedAt` 时钟乱序。
- 缺失种子/缺失标准化结果/缺失历史策略版本均产生 `Incomplete` 原因，不返回虚假成功。
- 决策重放：策略纯且种子固定时输出与历史一致；构造 `V2` 只改一个提案参数，报告只列对应 `Added/Removed/Changed`，原记录不变。
- 原始观察保留：隔离/标准化失败/重放后的所有原始载荷字节与哈希均可读回相等。

### 8.2 Scheduler

- 固定间隔/一次性/条件触发；取消后不再触发；应用时钟手动推进，不真实等待。
- 触发时断言：(a) 先产生一次新的观察提交（序号大于触发水位）并更新投影；(b) 条件在新投影上重算；(c) 策略用新 `BasedOnProjectionRevision` 生成新 Proposal；(d) 取数失败/超时/条件不满足不调用策略或产生行动。
- 槽位忙时触发不会缓存待执行操作；审计为跳过/拒绝，后续需新观察新决策。
- 重启：未完成 occurrence 变 `Expired`，错过时刻不补发，下一未来时刻正常；重复唤醒/并发占用只执行一次。

### 8.3 最终验收演练（Phase 5）

一条可重复的 `Host` 模拟场景脚本：启动 → Fake Adapter 完整快照 → 初始投影 `Consistent` → 策略提出 `BuyItem` → 串行执行 → 观察验证 `CONFIRMED` → `GainExperience` 正常完成 → 注入响应丢失 → 轮询观察验证成功 → 注入重复 DELTA/乱序 → 隔离并重校准 → 新快照恢复 → 注入下一次行动期间崩溃 → 重启恢复识别未完成 → 取快照 → 验证远端已生效 → 确认并释放槽位。全过程在 SQLite 中可查询 Observation→Decision→Action→Verification→Audit 链路；Replay 重放一致且外部调用为 0。

### 8.4 长时间运行

Phase 5 运行模拟循环（目标至少 10,000 次“观察/准入尝试/完成/验证”周期，另配定期故障与重校准），通过可注入时钟/循环驱动在合理墙钟时间内完成。记录：完成/拒绝/不确定/隔离计数、槽位泄漏 0、未完成意外行动 0、最大修订延迟、托管内存趋势（在预热后采样，设合理阈值避免抖动误杀）。若真实时长较长，走单独 `Category=Soak`，每阶段报告单列实际时长与结果。

## 9. 架构依赖测试

| 规则 | 测试方式 |
| --- | --- |
| 项目引用只沿 [01 · 架构](01-architecture.md#5-程序集与依赖方向) 方向 | 测试读取 `Assembly.GetReferencedAssemblies()` 与项目引用图快照比较 |
| Core/Contracts 不引用 SQLite、Http、DI/Hosting、FakeAdapter、Simulation | 禁止引用程序集名单 + 类型引用扫描（方法签名、字段、基类、接口、IL 成员引用） |
| 只有 `ActionDispatcher` 的类型引用 `IActionExecutor` | 扫描 Core 所有类型/方法/IL 对 `IActionExecutor` 与执行方法的引用并断言声明类型唯一 |
| Recovery 不持有写能力 | 构造参数/字段/方法签名无 `IActionExecutor`、`IExternalSystemAdapter`；只允许 `IObservationSource` 与必要只读端口 |
| Strategy 与示意集成不引用写能力 | 扫描 Simulation 中策略/条件/验证器类型签名与 IL，禁止执行器/Adapter/写仓储/服务定位器 |
| Replay 组合无写能力 | 解析 Replay 服务注册清单：无 `IActionExecutor`、`IExternalSystemAdapter`、可写 `IUnitOfWork`、`IHostedService`；类型扫描 Core.Replay 不引用执行器 |
| Contracts/Core 无动态类型/基础设施/游戏字段 | 禁止 `dynamic`、`JsonElement/JsonDocument/JObject` 作为领域字段；禁止类型/命名空间出现 `HttpClient`/`Sqlite`/`AccountBalance`/`ItemCount`/`PlayerLevel` |
| 无静态可变状态 | Core/Contracts/Runtime 的静态字段必须 `readonly` 且类型不可变或纯缓存；无 `static` 可变集合/服务定位器 |
| 强类型 ID | 公开接口/领域记录不使用裸 `Guid` 作为实体标识参数；ID 是不同值类型 |

架构测试尽量用 `System.Reflection.Metadata` 读编译产物 IL，避免仅凭命名约定自欺。

## 10. 需求到测试追踪矩阵

| 要求/不变量 | 主要测试 |
| --- | --- |
| 外部观察只经 Observation Pipeline | 架构：Core 不引用 Adapter；动作回执的响应观察仅持久化 Inbox，断言由 `ObservationPipeline.IngestInboundAsync` 消费后才改投影；原始载荷可读回 |
| 增量原子提交 | `P-AtomicDelta`、`P-AbsoluteDominates`、事务故障注入 |
| 绝对值优先、不重复应用 | `P-AbsoluteDominates`、场景 8、混合批次用例 |
| 未知基准 DELTA 不应用 | `P-DeltaBaseRequired`、场景 3/9；位置缺失/迟到旧 DELTA |
| 冲突保留原始观察并重校准 | 冲突事务测试、场景 7/8/9、审计与 Outbox 检查 |
| 投影与 RemotePosition 同事务 | `P-PositionAtomic`、`state_projections` 单行更新/回滚测试 |
| 本地 revision 不冒充远端版本 | 属性：不同 `RemotePosition` + revision 独立；无位置场景测试 |
| 行动严格串行 | 转换属性、并发准入、槽位唯一约束、场景完整闭环 |
| 未完成验证的行动阻止下一个 | 槽位忙在 `DISPATCHED/AWAITING_OBSERVATION/INDETERMINATE` 分别做集成测试；`PROPOSED/VALIDATING/ACCEPTED/VERIFYING` 用转换纯函数属性测试断言其占槽且禁止后续准入，并覆盖恢复留下的 `VERIFYING` 经 T19 收敛 |
| 发送成功≠成功 | DISPATCHED/AWAITING 不确认；跳过验证的转换非法；场景 4 |
| 结果必须验证、四类区分 | 第 5.3 节完整表 + 硬守卫测试 |
| 超预期到账（如活动加赠）不被误判 | 第 7.1 节活动加赠补充用例：实际到账 +3、预期条件“至少 +1”、权威回执解释 → `CONFIRMED` 并记录已解释偏差；无证据的超额不得 `CONFIRMED` |
| 超时/丢响应不盲目重发 | 场景 6/10；执行器调用计数 ≤1；`INDETERMINATE` 出边测试 |
| Strategy 不能直接外部写 | 架构 + 门禁拒绝 + 执行器计数 0；纯策略输出测试 |
| 初始快照/重校准/检查点 | 场景 1/7/8/12；检查点哈希损坏恢复测试 |
| 完整可审计链路 | 验收演练按 correlation 查询 Observation→Decision→Action→Verification→Audit；事务回滚不丢审计/不孤儿审计 |
| 崩溃后保留不确定并恢复 | 场景 11/12 子进程强杀；恢复步骤顺序/读写能力断言 |
| 恢复不绕过验证 | 场景 12 断言必须 `VerificationRecord` 才 `CONFIRMED`；未证时保持 `INDETERMINATE` |
| 不假设版本/幂等/连续流/exactly-once | 无位置/无因果证据模式；旧位置/乱序/重复；`attempt_count<=1` |
| 本地时间不作远端顺序 | 时钟倒拨/相同时间属性；按 `ingest_sequence` 重放测试 |
| Replay 禁止真实外部写 | 架构、Spy 零调用、数据库只读、缺失版本不完整报告 |
| Replay 重放状态/决策/比较策略 | 第 8.1 节测试 |
| 调度重新取状态/重查/重生成 | 第 8.2 节测试；调度器无执行器架构测试 |
| 持久化失败无部分提交 | 第 6.2 节逐写入点故障注入 |
| 可替换基础设施 | 除 SQLite 实现外，Core 测试用纯内存实现 `IStateRepository`/`IUnitOfWork` 运行；同一 Core 测试套件不引用 SQLite；手动时钟；架构依赖 |
| 核心不依赖具体游戏 | 类型/命名空间禁令 + Core 测试项目不引用 FakeAdapter |

## 11. 测试本身的质量控制

- 任何修 bug 必须先补一个能在修复前失败的回归测试；禁用/跳过测试需在阶段报告列明原因与恢复条件。
- 属性测试记录失败种子；CI 使用固定基础种子+额外随机种子轮次。
- 并发/崩溃测试用明确超时（如 30s）防止 CI 挂死，但超时本身视为失败并保存诊断，不自动重试掩盖不稳定。
- 断言失败消息包含关键 ID/序号/阶段；DB 测试失败时输出表快照摘要。
- 禁止无断言测试；禁止用 `Assert.True(true)` 占位计入结果。

