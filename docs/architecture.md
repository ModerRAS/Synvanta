# Synvanta 当前架构图与组件边界

> 当前态基线：Phase 5 已验收（虚构 Fake 世界），等待最终审核。本文与 [实现思路](implementation.md)、[真实游戏接入指南](integration-guide.md) 一起构成根级当前态文档；历史规划见 [docs/README.md](README.md)。当前没有真实游戏接入、插件发现或分布式部署。

## 1. 一句话架构

Synvanta 是一个**模块化单体、单机单宿主、单 SQLite 文件**的自动化运行时内核：观察进入后先保留原始事实并投影为类型化状态；纯策略提出行动建议，经确定性门禁和持久化状态机转成至多一个已派发行动；外部回执与后续权威观察经耐久 Inbox/验证器收敛到终态；恢复与只读 Replay 建立在同一份追加式历史之上。

- 通用规则在 Contracts/Core；SQLite、Runtime、Host 提供耐久与进程外壳；真实游戏未来只通过端口实现并由游戏侧组合根注入。
- FakeAdapter/Simulation 是可运行验收夹具，**不是游戏接口规范本身**。
- “确认成功”必须靠权威因果证据，不等于“派发请求发出去了”。

## 2. 系统上下文与运行时组件图

![Synvanta 当前运行架构总览：外部适配器、单宿主进程、观察/决策/执行/验证、SQLite 与只读 Replay](assets/synvanta-architecture.png)

> 上图为静态导出的架构总览，下面的 Mermaid 源与后续分图给出可维护细节；可直接点击/打开图片放大。

~~~mermaid
flowchart TB
    subgraph EXT["外部世界"]
        REAL["真实游戏适配器<br/>（尚未接入）"]
        FAKE["FakeExternalSystem<br/>仅引擎演示/验收"]
    end

    subgraph PROC["单宿主进程 · 独占 SQLite 文件锁 · RuntimeGate 门禁"]
        HOST["组合根 HostApplication / 游戏宿主<br/>配置校验 → 租约 → 迁移 → DI"]
        REC["RecoveryManager R0–R7<br/>只重读事实，不重派发"]

        subgraph OBS["观察与状态"]
            POLL["ObservationPollingService"]
            PIPE["ObservationPipeline"]
            STATE["Normalizer → StateProjector<br/>schema + derived"]
        end

        subgraph REASON["提案、决策与调度"]
            STRAT["IStrategy<br/>纯提案"]
            DEC["DecisionPipeline<br/>目录/前置条件/原子准入"]
            SCHED["SchedulerLoopService → SchedulerCore"]
        end

        subgraph VERIFY["证据收敛"]
            VER["VerificationCoordinator<br/>+ IActionVerifier 硬守卫"]
        end

        subgraph EXEC["行动出口"]
            WORK["ActionMaintenanceService<br/>ActionDispatcher"]
        end

        DB[("SQLite WAL · 迁移 0001–0004<br/>原始观察/投影/决策/行动/Inbox/证据/审计/Outbox/检查点/恢复/调度")]
    end

    REPLAY["独立只读 ReplayHost → ReplayEngine<br/>不取宿主锁 · 不重跑策略/执行"]

    REAL --> POLL
    FAKE --> POLL
    WORK -->|"IActionExecutor（唯一外部写出口）"| REAL
    WORK -->|"演示"| FAKE
    POLL -->|"原始信封"| PIPE --> STATE --> DB
    PIPE -->|"提交后回调"| VER
    DB -->|"重读观察/回执/证据"| VER
    VER -->|"合法转移/证据/终态/释放槽位"| DB
    SCHED -->|"刷新快照后重新摄取"| PIPE
    SCHED --> STRAT
    STRAT -->|"ActionProposal"| DEC --> DB
    DB -->|"到期 Accepted / 维护"| WORK -->|"回执 + 响应观察写入 Inbox"| PIPE
    REC -->|"R3 新全量快照 / R5 重读证据"| PIPE
    REC -->|"对账/取消未派发/过期/验证"| DB
    HOST --> REC
    DB -->|"只读连接"| REPLAY
~~~

读图要点：外部世界只通过端口与内核打交道；策略、调度器、验证器不直接执行动作；行动唯一的外部出口是 ActionDispatcher 调 IActionExecutor；Replay 是只读旁路，不在运行时写路径上。

## 3. 项目依赖图（源码真实引用）

~~~mermaid
flowchart LR
    C["Contracts<br/>端口、值对象、DTO"]
    CORE["Core<br/>纯引擎逻辑"]
    RUNTIME["Runtime<br/>后台服务、门禁、选项"]
    DB["Persistence.Sqlite<br/>SQLite 仓储/迁移/锁"]
    FA["FakeAdapter<br/>虚构外部世界"]
    SIM["Simulation<br/>虚构 schema/策略/验证器"]
    HOST["Host<br/>组合根、CLI、LeasedHost"]

    CORE --> C
    RUNTIME --> C
    RUNTIME --> CORE
    DB --> C
    FA --> C
    SIM --> C
    HOST --> C
    HOST --> CORE
    HOST --> RUNTIME
    HOST --> DB
    HOST --> FA
    HOST --> SIM

    GAME["未来真实游戏实现/宿主（game/&lt;id&gt; 分支）<br/>只允许作为组合侧依赖引擎，引擎不反向引用它"]
    GAME -.->|"依赖端口；如需 Host 也只是组合侧"| C
    GAME -.-> HOST
~~~

| 项目 | 职责 | 明确不做 |
| --- | --- | --- |
| [Contracts](../src/Synvanta.Automation.Contracts) | 公开接口、枚举、typed values、DTO；零引擎实现依赖 | 不访问 DB、网络或游戏实现 |
| [Core](../src/Synvanta.Automation.Core) | 归一化管线、投影、决策门禁、行动状态机/派发/验证协调、恢复、调度、Replay | 不引用 Host、Runtime、SQLite、Fake |
| [Persistence.Sqlite](../src/Synvanta.Automation.Persistence.Sqlite) | 事务性仓储、追加式表约束/触发器、SQLite WAL、迁移、宿主文件租约、只读数据源 | 不理解游戏规则，不派发 |
| [Runtime](../src/Synvanta.Automation.Runtime) | 轮询/行动/策略/调度后台服务、RuntimeSupervisor、RuntimeGate、健康与选项校验 | 不直接写业务规则，不硬编码游戏 |
| [Host](../src/Synvanta.Automation.Host) | 默认 Fake 演示装配、BuildWithGame 无 Fake 通用生产组合、租约/迁移生命周期、run/replay CLI | 默认 Build 仍硬编码 Fake；BuildWithGame 只登记显式传入的游戏端口，不是插件加载器 |
| [FakeAdapter](../src/Synvanta.Automation.FakeAdapter) | 内存虚构外部系统、故障注入、虚构世界读取 | 不属于任何真实游戏 |
| [Simulation](../src/Synvanta.Automation.Simulation) | Fake schema/normalizer/策略/目录/评估器/验证器/纯提案工厂 | 不属于通用游戏规则；真实游戏不得复用其契约 ID |
| tests | 契约/核心/持久化/集成/架构约束、真实崩溃宿主、压力验收 | CrashTestHost 仅 tests/Tools，不被生产引用 |

架构测试 [ProjectGraphTests.cs](../tests/Synvanta.Automation.Architecture.Tests/ProjectGraphTests.cs) 校验引擎项目清单和依赖边界，并通用地允许 `game/<game-id>/src/<project>/<project>.csproj` 与 `game/<game-id>/tests/<project>/<project>.csproj`。游戏项目只可引用 Contracts、Host 和同游戏项目；引擎/Fake/测试项目不能引用游戏项目。每个游戏项目必须列入 `game/<game-id>/` 下的游戏 `.slnx`，不能进入根引擎解决方案。游戏源码项目目前不允许 PackageReference，游戏测试项目只允许 `xunit.v3`。游戏 commit 只需新增符合规则的项目，不改引擎测试来放行。

## 4. 运行时装配与生命周期

[HostApplication.cs](../src/Synvanta.Automation.Host/HostApplication.cs) 的默认 Build 顺序：

1. 创建 .NET Host builder，映射 CLI 参数（`--database`、`--poll-interval`、`--action-interval`、`--strategy-interval`、`--recovery-interval`、`--scheduler-interval` 等）。
2. ConfigureRuntime：绑定并校验 Runtime/Persistence/ObservationPolling/Actions/Recovery/Scheduler 选项；注册 SqliteDatabase/SqliteUnitOfWork；注册轮询、行动、Runtime core 后台 worker。
3. ConfigureEngineServices 注册通用引擎服务：StateProjector、ObservationPipeline、DecisionPipeline、ActionDispatcher、VerificationCoordinator、SchedulerCore、RecoveryManager 及其公开端口；随后 ConfigureFakeGameIntegration 只注册 Fake 端口、Fake schema/normalizer/action catalog/preconditions/verifier/strategy、PortfolioScoreProjector 与 Fake 条件评估器。
4. 调用可选 configure(builder) 回调；之后强制校验选项、构建容器。
5. Build 在返回 IHost 前获取 SQLite 独占宿主锁并 EnsureCreated（迁移+完整性检查）；失败释放容器/锁。返回的 LeasedHost 保证租约随 IHost.Dispose 释放。

**真实游戏生产组合入口 `HostApplication.BuildWithGame(args, configureGame)`** 不运行 Fake 步骤：在 ConfigureRuntime 后只调用 ConfigureEngineServices，再调用游戏的 configureGame(builder) 注册该游戏自己的端口（IObservationSource/IActionExecutor/IGameStateSchema/IObservationNormalizer/IActionCatalog/IPreconditionEvaluator/IActionVerifier/IStrategy，以及按需的派生投影/条件评估器），随后同样校验、构建、取租约。缺少必需端口或游戏回调抛错时启动失败并释放租约，不会回退 Fake。它不提供多余的 configure 回调，也没有 --game/动态发现；游戏可执行宿主编译期显式调用。组合回归见 `tests/Synvanta.Automation.Integration.Tests/GameCompositionTests.cs`。
6. 启动后 RuntimeSupervisor 先不 Ready；完成恢复后 RuntimeGate.MarkReady，worker 才可工作。RuntimeSupervisor 启动失败保持未就绪并按 Recovery.RetryInterval 重试；HostCli 将 run 退出码 0/1/2/64 映射为成功/运行失败/配置无效/用法错误。

后台服务默认周期（均可配置/校验）：ObservationPolling.PollInterval=1s；Actions.MaintenanceInterval=1s、StrategyInterval=1s；Recovery.RetryInterval=1s；Scheduler.PollInterval 见选项源码。真实游戏接入时**不可假定默认 Host 是生产组合**：默认始终注册 Fake；现无 --game、插件发现、动态程序集加载或游戏配置 provider。详见 [接入指南](integration-guide.md)。

## 5. 主流程：一次观察 → 一个动作 → 证据确认

~~~mermaid
sequenceDiagram
    autonumber
    participant SRC as 外部系统/适配器
    participant PIPE as ObservationPipeline
    participant NORM as Normalizer + StateProjector
    participant DB as SQLite 事实存储
    participant VER as VerificationCoordinator
    participant SL as StrategyLoopService
    participant STR as IStrategy / DecisionPipeline
    participant WORK as ActionMaintenanceService
    participant DISP as ActionDispatcher
    participant EXEC as IActionExecutor

    SRC->>PIPE: 原始 envelope（轮询/快照/回执响应）
    PIPE->>NORM: Normalize → 声明式更新 → 校验/投影决策
    NORM-->>PIPE: Next projection / conflict / quarantine
    PIPE->>DB: 单事务：observation、normalized updates、projection、audit/outbox
    DB-->>PIPE: 已提交 IngestResult
    PIPE->>VER: 提交后回调（可能失败/崩溃，恢复会重读证据）
    Note over SL,DB: StrategyLoopService 与 SchedulerCore 两条提案入口，都只拿到纯策略建议
    SL->>STR: StrategyContext(Projection, Now, Seed[, Trigger]) → ProposeAsync
    STR-->>SL: 0..N 个 ActionProposal
    SL->>DB: DecisionPipeline：目录/前置条件/门禁；接受则原子写槽位、Dispatched、唯一 DispatchIntent、Outbox
    Note over WORK,DB: ActionMaintenanceService 就绪时运行；另处理到期验证/回执 Inbox
    WORK->>DISP: DispatchPendingAsync（读持久 Dispatched 持有者）
    DISP->>EXEC: 事务外 DispatchAsync(ActionDispatchRequest)，本进程至多一次
    EXEC-->>DISP: DispatchReceipt + ResponseObservations（异常/超时/null→Ambiguous）
    DISP->>DB: 新事务：回执 + Inbound/响应观察；Accepted→AwaitingObservation，NotExecuted→Failed，Ambiguous→Indeterminate
    DISP->>PIPE: DrainPendingInboundAsync：摄取耐久 Inbound，提交后触发验证
    PIPE->>DB: 原始观察、投影、关联证据
    VER->>DB: 重读 action/receipt/inbox/observations/projection
    VER->>DB: 调 IActionVerifier.Evaluate；合法转移/证据/终态；必要时释放槽位
~~~

- 外部动作只由 ActionDispatcher 经 IActionExecutor 发出；调度器和策略**没有**执行器引用。
- 回执 Accepted 仅代表派发被接受，不等于 Confirmed：Accepted→AwaitingObservation；NotExecuted（明确未执行）→Failed；Ambiguous/超时/异常/null→Indeterminate。有派发证明后绝不自动重发，避免重复外部副作用。
- 验证器输出不是布尔“看着像成功”：必须提供证据、因果评估、原因和证明；Core 硬守卫拒绝不一致/无因果的确认，接受有解释的 over-delivery 时仍要求无未解释变化。核验细节/边界见 [Phase 3 设计](phase-3/design.md) 与 [实现思路](implementation.md)。

## 6. 行动状态机（11 状态）

~~~mermaid
stateDiagram-v2
    [*] --> Proposed
    Proposed --> Validating: 准入开始
    Proposed --> Cancelled: 派发前取消
    Validating --> Accepted
    Validating --> Rejected
    Validating --> Cancelled
    Accepted --> Dispatched: 写派发意图
    Accepted --> Cancelled: 派发前取消
    Dispatched --> AwaitingObservation
    Dispatched --> Indeterminate
    Dispatched --> Failed
    AwaitingObservation --> Verifying
    AwaitingObservation --> Indeterminate
    Verifying --> AwaitingObservation: 需更多证据
    Verifying --> Confirmed
    Verifying --> Failed
    Verifying --> Cancelled
    Verifying --> Indeterminate
    Indeterminate --> Verifying
    Confirmed --> [*]
    Rejected --> [*]
    Failed --> [*]
    Cancelled --> [*]
~~~

Constraints in code/persistence:
- 状态转移仅 ActionStateMachine.Apply 的合法边；每个 action 的 row_version/transition sequence 递增，状态变更与证据在仓储事务内校验 CAS。
- 至多一个非终态行动占用唯一槽位（生成列 active_marker + 唯一索引）；终态释放槽位，未终态持有者用于恢复/并发守卫。
- dispatch_attempt_count ∈ {0,1}；DispatchIntent 及各派发字段一旦写入不能重新派发。Phase 5 迁移后 Cancelled 可为“未派发 attempt=0 且派发字段全空”或“已派发 attempt=1 且派发证明完整”，半套证明仍被 CHECK 拒绝。
- 决策与行动记录、验证记录、证据、派发回执、转移历史按追加式证据保存；对应 UPDATE/DELETE/触发器约束防篡改。详细列与索引见 [0002_phase3.sql](../src/Synvanta.Automation.Persistence.Sqlite/Migrations/0002_phase3.sql)、[0003_phase4.sql](../src/Synvanta.Automation.Persistence.Sqlite/Migrations/0003_phase4.sql)、[0004_phase5_actions_cancel_check.sql](../src/Synvanta.Automation.Persistence.Sqlite/Migrations/0004_phase5_actions_cancel_check.sql)。

## 7. 恢复门禁 R0–R7

~~~mermaid
flowchart LR
    START["启动"] --> R0["R0 宿主前提<br/>独占租约、DB 打开/迁移"]
    R0 --> R1["R1 检查点检查<br/>损坏/较新不一致则失败关闭"]
    R1 --> R2["R2 未终态行动/槽位对账<br/>预派发→Cancelled；不确定不重发"]
    R2 --> R3["R3 待处理 Inbox + 新全量快照<br/>经 Pipeline 建一致基线"]
    R3 --> R4["R4 写状态检查点<br/>revision/sequence/内容哈希"]
    R4 --> R5["R5 重读权威证据候选并重验证<br/>不重跑策略/执行/归一化"]
    R5 --> R6["R6 过期未解决 occurrence<br/>对账调度/布防，不执行旧触发"]
    R6 --> R7["R7 不变量/串行槽/最新投影检查"]
    R7 -->|通过| READY["RuntimeGate.MarkReady<br/>worker 放行"]
    R1 -.->|失败| FAIL["Run/阶段失败；Gate 保持未就绪"]
    R3 -.->|快照不可用/不一致| FAIL
    R7 -.->|不一致| FAIL
    FAIL -.->|按 Recovery.RetryInterval 重试| R0
~~~

RuntimeSupervisor 在恢复期间令 RuntimeGate 未 Ready；轮询、策略、调度、维护/验证 worker 都先检查门禁（RuntimeGate 是标志位，不是锁）。恢复成功后才开放门禁。恢复是**重读事实并收敛**，不是重新执行策略或动作；无法证明的已派发行动保持不确定，绝不重发。具体分支、证据候选规则与检查点哈希见 [Phase 1 Runtime 设计](phase-1/runtime-design.md) 与 [Phase 4 设计](phase-4/design.md)。

## 8. 调度、只读 Replay 与存储

- **SchedulerCore**：OneShot / FixedInterval / ConditionWatch。认领事务先持久化 Claimed occurrence、推进定义并写 Outbox，随后在事务外刷新全量快照、再经策略→决策门禁。UNIQUE(schedule_id, scheduled_for) 与 scheduled tick 对齐防重复。固定间隔错过不补；OneShot 暂停错过/恢复中未决过期不补发，但 Phase 5 起可重试的刷新/门禁 Skip 保留 Active 并以新 occurrence 重试；条件监视回臂见 [Phase 4 设计](phase-4/design.md) 与 [Phase 5 设计](phase-5/design.md)。
- **只读 Replay**：ReplayHost 独立 DI/只读 SQLite 连接，不抢宿主锁、不写业务表、不调用策略/执行器/验证器重跑；用只读 IReplayDataSource 与纯 StateProjector 重建历史投影并核对持久化记录一致性（投影、记录的决策/行动关联、终态/证据/回执等），输出 JSON findings/mismatches。RunAsync 构造仅依赖数据源、投影器、时钟，不注入策略/目录/前置条件评估器/执行器/门禁；它不重跑决策门禁或外部执行。From/To 只筛决策；不是跨表单事务快照。
- **SQLite WAL**：写连接外键 ON、busy_timeout=5s、synchronous=FULL；读连接只读+外键 ON。EnsureCreated 逐版本执行嵌入 SQL 并记 schema_migrations，迁移期间 FK OFF、提交前 foreign_key_check、finally 恢复 ON；当前最新版本 4。检查点哈希是完整性而非签名；R5 全历史扫描 O(历史观察数)，无归档/保留策略。

## 9. 架构不变量（修改前先守住）

1. **单一外部写出口**：只有 ActionDispatcher 调 IActionExecutor；策略/验证器/调度不可直接写外部。
2. **单槽串行与一次派发**：未终态占槽；有派发证明的行动绝不重发；不确定时保留不确定性而非乐观确认。
3. **事实先于副作用后验证**：观察/决定/意图/回执/证据持久化；回调可丢，恢复可从持久库重读。
4. **门禁失败关闭**：恢复/健康检查失败或投影不一致时阻止不安全推进；不得自动修成“全绿”。
5. **纯规则/适配隔离**：Core 不引用 SQLite、Runtime、Host、Fake/真实游戏项目；Fake 是引擎验收夹具；真实游戏只在实际 game/<id> 分支以游戏 commit 加入。
6. **证据不可伪造**：验证器结论必须受 Core 守卫复核，数据库约束继续拒绝半套派发证明/非法终态；不能为让测试变绿删约束或伪造字段。
7. **文档与代码同归属同步**：改动跨游戏成立的架构/契约/接入方式时更新本文/implementation/integration-guide，随引擎 commit 提交；游戏专属细节写游戏文档，不进通用引擎文档冒充通用能力。
