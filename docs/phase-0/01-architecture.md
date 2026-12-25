# 01 · 总体架构与依赖规则

> 状态：Phase 0 评审稿。本文描述“做什么边界、由谁负责、依赖指向哪里”；精确类型见 [02 · 数据契约](02-domain-contracts.md)，状态转换见 [03 · 状态机](03-state-machines.md)。

## 1. 范围与不可变约束

Synvanta 是自动化运行时内核，不是游戏策略库，也不是网络 SDK。它只理解以下概念：带类型的领域文档、外部观察、状态投影、行动建议、执行意图、验证证据、审计事件和调度触发。

| 外部层 | 允许依赖 | 禁止事项 |
| --- | --- | --- |
| Game Integration Layer | 实现框架契约、把协议原始载荷标准化、提供适配器和状态编解码 | 绕过 Observation Pipeline、直接改投影、直接把响应写进 Action 状态 |
| Strategy Layer | 读取 `StrategyContext`，返回 `ActionProposal` 列表 | 持有或调用 `IActionExecutor`、`IExternalSystemAdapter`、仓储写接口 |
| 基础设施实现 | 实现仓储、事务、时钟、适配器、日志等端口 | 让 Core 依赖 SQLite、HTTP、某个游戏数据模型 |

本阶段只定义接口和规则，不落任何真实游戏字段或规则。Fake Adapter 的 `AccountBalance`、`ItemCount`、`PlayerLevel` 只存在于模拟适配器、示例集成和测试中。

## 2. 架构原则如何落到结构上

| # | 原则 | 落地机制 | 主要守卫 |
| --- | --- | --- | --- |
| 1 | 外部系统是实际状态权威 | 本地只保存 `StateProjection`；远端变化必须由新观察覆盖 | State Core 冲突隔离；提交失败不假装成功 |
| 2 | 观察必须经过 Observation Pipeline | Adapter、行动响应只能产出 `RawObservationEnvelope`，统一进入 `ObservationIngress` | 架构测试禁止 Core 调用适配器 |
| 3 | 状态变化必须经过 State Core | 唯一投影写入者是 `StateCoordinator` + 纯 `IStateProjector` | `IStateRepository.SaveProjectionAsync` 仅由 State Core 调用 |
| 4 | 外部写必须经过 Action Runtime | 仅 `ActionDispatcher` 调用 `IActionExecutor`，其余模块只提交 Proposal | 依赖方向 + 架构测试 + Replay 不装配执行器 |
| 5 | 最多一个未解决外部行动 | 数据库唯一槽位 `action_slot(slot_id=1)`，从行动创建一直持有到已解决终态 | 并发准入测试、SQLite 主键竞争 |
| 6 | 发送成功不等于执行成功 | `DISPATCHED` 只是意图已落盘；确认只能由验证产生 `CONFIRMED` | 状态机测试禁止跳过验证 |
| 7 | 结果必须经过 Verification | 任何进入 `CONFIRMED/FAILED` 的路径先进入 `VERIFYING`，保存 `VerificationRecord` | 状态机属性测试 + 证据关联检查 |
| 8 | 不确定不能自动当失败或重试 | 超时、响应丢失、恢复中的 dispatched 行动进入 `INDETERMINATE`；不自动二次发送 | 故障注入、恢复测试、`attempt_count<=1` |
| 9 | Strategy 只提建议 | `IStrategy` 是纯提议函数，返回 `ActionProposal`；宿主交给 Decision Pipeline | Strategy 测试项目不引用写契约；API 不提供执行能力 |
| 10 | 关键变化可审计 | 业务变更、审计事件、Outbox 在同一事务提交；审计表 append-only | 事务故障注入测试、顺序检查 |
| 11 | 崩溃后可恢复并保留不确定状态 | 先写意图再调用外部；未解决行动默认收敛到 `INDETERMINATE` 并保留槽位 | 子进程强杀测试、恢复不变量 |
| 12 | 不假设版本、幂等键、连续事件流、exactly-once | `RemotePosition` 可为空；DELTA 必须声明精确基准；不做自动重发 | 缺位置、重复增量、乱序、丢失响应测试 |
| 13 | 本地接收时间不是远端顺序 | 只把 `ingest_sequence` 当本地提交顺序；`ReceivedAt` 仅作接收事实；DELTA 用显式 `RequiredBase` | 乱序 + 相同/倒拨时钟属性测试 |
| 14 | 不变量由自动化测试保护 | 每个核心不变量映射到测试，纳入各阶段门禁 | [05 · 测试方案](05-test-strategy.md) |

## 3. 系统上下文与流程

```mermaid
flowchart LR
    subgraph External[外部世界（仅通过端口）]
        Game[具体游戏 / Fake Adapter]
        Strategy[Strategy Layer]
    end

    subgraph Runtime[Synvanta Runtime · 单进程]
        Poll[Observation Poller / Recovery Snapshot]
        Pipeline[Observation Pipeline]
        State[State Core]
        Verify[Verification Core]
        Scheduler[Scheduler]
        Decision[Decision Pipeline]
        Action[Action Core / Action Runtime]
        Recovery[Recovery Manager]
        Audit[Audit]
        Replay[Replay Engine]
        DB[(Contracts.Persistence → SQLite)]
    end

    Game -- 原始观察 --> Poll --> Pipeline
    Pipeline -- 标准化 --> State -- 原子投影/冲突隔离 --> DB
    State -- 已提交投影 / 领域事件 --> Decision
    Scheduler -- 触发 --> Poll
    Scheduler -- 新观察后的新上下文 --> Decision
    Strategy -- ActionProposal（仅数据） --> Decision --> Action
    Action -- 写意图落盘后单次调用 --> Game
    Game -- 行动响应（原始观察） --> Pipeline
    Pipeline -- 新观察通知 --> Verify --> Action
    Recovery -- 只读快照 --> Poll
    Recovery -- 行动对账 --> Verify
    Runtime -- 所有状态/审计/Outbox 同事务 --> DB
    DB -. 只读历史 .-> Replay
    Replay -- 纯策略比较，不装配执行器 --> Strategy
```

关键点：图中的“事件”是提交后的唤醒提示，不是事实来源。任何工作线程被唤醒后从数据库重新读取当前状态；内存通道丢失不会导致业务工作丢失。

## 4. 逻辑模块与唯一职责

| 模块 | 命名空间（Core 内） | 唯一职责 | 明确不做 |
| --- | --- | --- | --- |
| Contracts | `Synvanta.Automation.Contracts.*` | 强类型值对象、数据记录、端口接口、状态枚举 | 不实现算法，不依赖基础设施 |
| Runtime | `Synvanta.Automation.Runtime.*` | 启动/停止顺序、后台工作器、健康状态、取消传播、模式门禁 | 不裁决状态机，不直接写业务表 |
| Observation | `.Core.Observation` | 接收原始观察、分配 ID 与本地序号、调用标准化器、驱动 State Core、记录隔离/重校准请求 | 不信任本地时间作为远端顺序 |
| State | `.Core.State` | 原子应用、绝对值优先、基准检查、冲突隔离、派生状态重算、检查点 | 不定义任何游戏字段 |
| Action | `.Core.Actions` | 提案校验、排他槽位、状态机转换、写意图与单次派发、超时、生命周期 | 不把发送回执当最终成功，不自动重试 |
| Verification | `.Core.Verification` | 组织证据、调用可替换验证器、区分四类验证结论、映射行动状态 | 不包含具体游戏规则，不从相关变化直接声称因果 |
| Decision | `.Core.Decisions` | 完整性/基础状态/系统约束门禁，记录 Decision 并交给 Action Core | 不直接调用外部执行器 |
| Scheduler | `.Core.Scheduling` | 持久化定时/条件触发、占用与去重、崩溃后的触发恢复 | 不直接执行游戏操作；每次触发都重新取状态、重查条件、重生成建议 |
| Audit | `.Core.Auditing` | 追加式审计事件的领域模型与写入协调 | 不把文本日志当日志数据库 |
| Recovery | `.Core.Recovery` | 恢复阶段机、未完成行动识别、只读对账、恢复顺序 | 不重发未确认行动，不绕过验证 |
| Replay | `.Core.Replay` | 按提交顺序重放观察、重建投影、重放/比较策略决策 | 不接真实 Adapter，不写运营表，不执行行动 |

模块边界首先是**命名空间 + 依赖规则**，不是程序集数量。Observation、State、Action、Verification、Decision、Scheduler、Recovery、Replay 全在 `Synvanta.Automation.Core` 一个程序集内，通过纯决策函数、应用协调器和端口分离职责，避免“一个巨大服务类”和“为每个名词建一个项目”两个极端。

## 5. 程序集与依赖方向

```mermaid
flowchart TD
    Host[Synvanta.Automation.Host<br/>可执行 · 唯一组合根] --> Runtime
    Host --> Persistence[Synvanta.Automation.Persistence.Sqlite]
    Host --> Simulation[Synvanta.Automation.Simulation<br/>Fake 领域契约/Normalizer/Verifier/Strategy]
    Host --> Fake[Synvanta.Automation.FakeAdapter]
    Runtime[Synvanta.Automation.Runtime] --> Core[Synvanta.Automation.Core]
    Runtime --> Contracts[Synvanta.Automation.Contracts]
    Core --> Contracts
    Persistence --> Contracts
    Simulation --> Contracts
    Fake --> Contracts
    Tests[Core / Persistence / Integration / Architecture Tests] -. 仅测试 .-> Core
    Tests -. 仅测试 .-> Persistence
    Tests -. 仅测试 .-> Runtime
    Tests -. 仅测试 .-> Host
    Tests -. 仅测试 .-> Fake
    Tests -. 仅测试 .-> Simulation
```

依赖只沿箭头方向，禁止反向引用。Contracts 是唯一被所有层共享的程序集。

| 程序集 | 类型 | 引用 | 存在的理由 |
| --- | --- | --- | --- |
| `Synvanta.Automation.Contracts` | 类库 | 仅 BCL | 所有跨模块数据契约与端口；不引用任何包或实现程序集 |
| `Synvanta.Automation.Core` | 类库 | Contracts | 框架行为与不变量的唯一实现；不引用 SQLite、HTTP、DI 容器、Hosting、FakeAdapter |
| `Synvanta.Automation.Runtime` | 类库 | Contracts、Core，以及 BCL/Hosting 抽象包 | 组合后台工作器、生命周期与健康检查；不引用具体持久化实现或 Adapter |
| `Synvanta.Automation.Persistence.Sqlite` | 类库 | Contracts、Microsoft.Data.Sqlite | Contracts 中仓储/事务端口的 SQLite 实现、迁移 |
| `Synvanta.Automation.FakeAdapter` | 类库 | Contracts | 完全虚构的外部系统模拟器：只实现观察读取与单次派发；不引用 Core |
| `Synvanta.Automation.Simulation` | 类库 | Contracts | 虚构场景的领域契约、状态编解码、Normalizer、DerivedState、Verifier、Strategy、触发器条件；供 Host 演示与测试复用 |
| `Synvanta.Automation.Host` | 可执行 | 以上全部 | 唯一组合根：读配置、建容器、迁移、启动 Runtime；提供运行与只读回放入口 |

**为什么示例 Strategy 放在 Simulation 而不是测试项目**：Phase 5 需要独立可运行的模拟系统，生产 Host 也必须装配一个虚构 Strategy 才能演示闭环。Simulation 只引用 Contracts；其 Strategy 实现所在类型不依赖、不注入、不调用任何外部写接口。

**不新增 `Synvanta.Automation.Testing` 生产程序集**：测试构造器放在各测试项目共享的 `tests/TestSupport` 目录中编译链接，避免测试辅助代码污染发布产物。测试项目控制在四个：`Architecture.Tests`、`Core.Tests`、`Persistence.Tests`、`Integration.Tests`。

### 5.1 机制到模块的依赖约束

- 只有 `ActionDispatcher` 可以调用 `IActionExecutor`；`Decision Pipeline`、`Recovery Manager`、`Scheduler`、`Replay Engine` 的类型签名中不出现 `IActionExecutor`。
- Recovery 只注入 `IObservationSource`（读取能力），不注入 `IExternalSystemAdapter` 或 `IActionExecutor`。
- `IStateRepository.SaveProjectionAsync` 仅在 State 协调器路径使用；其他模块通过领域事件观察投影，不能自行写入。
- Adapter 实现位于 Contracts 之外，只依赖 Contracts。Core 无法在编译期知道 SQLite 或 FakeAdapter 的存在。
- Replay 不是给运行中 Host 的一个标志位分支；它是单独的只读组合，注册 `ReplayEngine` 所需的只读端口和纯策略，永不注册 `IActionExecutor` 和可写仓储。

架构测试在 `Architecture.Tests` 中通过程序集元数据和类型反射检查上述规则；任何违例使构建失败。详细测试见 [05 · 测试方案](05-test-strategy.md)。

## 6. 运行时结构与并发模型

### 6.1 启动与停止

运行时状态：`Created → Starting → Recovering → Ready → Stopping → Stopped`。

- `Ready` 的必要条件：恢复流程完成、适配器可读、投影 `Consistent`、数据库可用。
- `Recovering` 和任何 `ConsistencyStatus.Recovering` 之外的不一致状态都使就绪探针失败；`/health` 区分 `Live` 与 `Ready`。
- 当策略可用但投影进入 `RecalibrationRequired`，运行时进入降级状态：不接受到新行动，继续轮询、观察、隔离与请求完整快照。
- 优雅停止顺序：停止新策略评估与调度触发 → 停止派发新行动 → 取消等待并让在途数据库事务回滚/提交完整 → 停止观察循环 → 关闭数据库。停止期间不能把未收到回执的 `DISPATCHED` 行动改成 `FAILED`。
- `CancellationToken` 从宿主生命周期向全部工作器传播。`OperationCanceledException` 只有在确认尚未进入写意图边界时才可用于取消；一旦 `DISPATCHED` 已提交，取消只表示本地停止等待，下次启动仍按不确定处理。

### 6.2 后台任务

| 工作器 | 数量 | 输入/唤醒 | 事实来源 | 说明 |
| --- | --- | --- | --- | --- |
| RecoveryCoordinator | 1 | 启动 | 数据库 | 先于其它工作器完成；期间关闭 Decision/派发/调度 |
| ObservationPoller | 每源 1 | 定时 + 重校准请求 | 数据库 + 只读 Source | 行动等待期间继续运行；有界退避 |
| ObservationIngress | 由写串行队列串行化 | Adapter 原始观察、行动响应中的原始观察 | 数据库 | 从原始载荷到提交投影的唯一入口 |
| ActionDispatcher | 1 | 准入事务返回的待派发 ActionId | 数据库 | 同一时刻只有一个；调用前意图已提交 |
| VerificationCoordinator | 观察提交后串行唤醒 | Outbox/提交事件 | 数据库 | 读取证据并调用纯验证器 |
| SchedulerWorker | 1 | 定时 | 数据库中的计划与触发 | 只生成触发请求，不直接写外部 |
| TriggerProposalCoordinator | 串行 | 触发请求 | 数据库 + 新观察 | 重新取状态、查条件、生成新 Proposal |
| OutboxDispatcher | 1 | 定时/提交后唤醒 | Outbox 表 | 只做进程内唤醒/观测；丢失可重扫 |

**写串行化**：单进程内所有领域写命令经一个有界串行命令通道进入 `IUnitOfWork`；SQLite 端另用 `BEGIN IMMEDIATE` 和单写连接兜底。这样“观察应用、准入、行动转换、调度占用”拥有确定的全序，内存队列只调度命令，不保存权威状态。

### 6.3 并发决策：原子准入—派发边界

这是保证新鲜度与“最多一次自动发送”的关键：

1. Strategy 产出 Proposal（仅数据）。
2. 单个写事务中依次执行：Decision Pipeline 门禁 → 创建 `Decision` → 创建 `Action(PROPOSED)` → `VALIDATING`（检查前置条件）→ `ACCEPTED` → 取得唯一行动槽位 → 重新确认基础状态仍是当前投影 → `DISPATCHED`（写意图落盘）→ 审计与 Outbox。
3. **提交成功后**，才在事务外调用一次 `IActionExecutor.DispatchAsync`。
4. 提交前崩溃：没有任何调用发生，整个事务回滚。提交后任意时刻崩溃：数据库里一定有 `DISPATCHED`，恢复时进入 `INDETERMINATE`，绝不补发。

因此 `PROPOSED/VALIDATING/ACCEPTED` 是合法且可审计的中间状态；在自动派发路径上，它们通常在同一原子事务中连续完成，不会在外部可见地停住。未来若加入人工审批，可以停在 `ACCEPTED`，但任何恢复都不能把该状态当成已发送。

Observation 可以与该事务竞争写串行队列：如果观察先提交，门禁会因基础 revision 过期而拒绝；如果准入先提交，随后观察成为新证据并继续重校准/验证。不存在“读到旧 revision、稍后仍发送”的窗口。

### 6.4 依赖装配、配置、日志

- 组合根只有 `Host`。使用 `Microsoft.Extensions.DependencyInjection`、`Hosting`、`Configuration`、`Options`、`Logging`（均由 Host/Runtime 引用，Core 不引用）。
- 领域服务无状态、单例；每次事务由 `IUnitOfWork` 创建仓储作用域；禁止静态可变状态和服务定位器。
- 配置用强类型 `RuntimeOptions`：数据库路径、模式、轮询间隔、行动验证截止时间、恢复快照超时、停止超时、Outbox 间隔等；启动时 `ValidateOnStart`，非法配置直接启动失败。
- `IClock` 是唯一时间来源：领域时间戳、截止时间、调度都从它取得。测试用可控 `ManualClock`，避免依赖 `Task.Delay` 的实际时间。
- 结构化文本日志只作诊断，不承担审计/恢复依据。审计事实在 `audit_events` 表，与领域变更同事务提交。

## 7. 外部端口与能力边界

请求中列出的抽象在本设计中全部保留或映射：

| 端口 | 所在层 | 作用 |
| --- | --- | --- |
| `IObservationSource` | Contracts.Observation | 拉取增量/观察批次、拉取完整快照，只返回原始信封 |
| `IObservationNormalizer` | Contracts.Observation | 把某来源的原始信封转成 `NormalizedObservation`；按 `NormalizerId + Version` 注册 |
| `IStateProjector` | Contracts.State | 纯函数：当前投影 + 标准化观察 → 应用或隔离决定 |
| `IStateRepository` | Contracts.Persistence | 读取/条件保存投影与检查点 |
| `IActionExecutor` | Contracts.Actions | 单次派发一个已落盘意图，返回强类型回执 |
| `IActionVerifier` | Contracts.Verification | 纯函数：行动、基线、当前投影、相关观察 → 验证结果 |
| `IActionRepository` | Contracts.Persistence | 行动聚合、转换、槽位、证据关联 |
| `IAuditRepository` | Contracts.Persistence | 追加并读取审计事件 |
| `IScheduler` | Contracts.Scheduling | 计划、取消、占用到期触发、恢复；只触发决策流程 |
| `IClock` | Contracts.Runtime | 领域时间与可取消等待 |
| `IExternalSystemAdapter` | Contracts.Adapters | 组合接口：`IObservationSource + IActionExecutor`，供组合根绑定；框架模块只依赖所需窄端口 |

额外的必要端口只有：`IObservationStore`、`IDecisionRepository`、`IScheduleRepository`、`IOutboxRepository`、`IUnitOfWork`、`IStrategy`、`ITriggerCondition`、`IPreconditionEvaluator`、`IActionCatalog`、`IDerivedStateProjector`。每个端口都对应真实的数据所有权或替换点，不建通用 `IRepository<T>`。

**Adapter 只做协议与传输**：可以内部使用 HTTP/WebSocket、账号会话或重试读取请求，但不得在 Core 中泄露这些类型。读请求可以安全重试；行动派发只接受 Action Runtime 传入的一次意图，Adapter 自身也不得自动重试写操作。

## 8. 明确非目标（当前阶段）

- 不实现多租户或多个并发状态域；一个 Runtime 实例只管理一个 `scope_id = 'default'` 的投影。
- 不实现跨节点高可用、分布式锁或多写者；同一数据库文件只允许一个 Host 进程持有。
- 不提供针对恶意 Strategy 插件的安全沙箱；Strategy 是受信任代码，约束是结构性依赖规则，不是权限沙箱。
- 不提供通用游戏规则 DSL。`Precondition`、`ExpectedEffect`、触发条件由上层注册的纯评估器/验证器解释。
- 不实现行动重试队列、远程幂等键协议或 exactly-once 承诺。
- 不实现反事实行动执行模拟；Replay 只重建历史、重放和比较提议/决策。
- 不实现数据保留清理策略、压缩或归档；Phase 4 起预留元数据，清理会破坏重放，必须在后续单独设计。

