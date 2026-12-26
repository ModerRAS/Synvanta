# Phase 3 · 行动执行与验证阶段报告

> 状态：**实现、测试与文档完成，等待用户审核进入 Phase 4**。尚未实现崩溃恢复、重放、调度器或真实游戏接入。

## 1. 阶段结论

Phase 3 已把“策略提出行动 → 决策门禁与原子准入 → 单次派发 → 回执与 Inbox → 观察/验证 → 终态或 INDETERMINATE”的闭环落到代码并在虚构 Fake 世界上跑通。核心保障：

- 全局严格串行：同一时刻最多一个非终态 Action；`INDETERMINATE` 仍占槽，不会自动失败或重发。
- 原子准入—派发边界：事务提交前不调用执行器；提交后最多调用一次；回执与 Inbox 在同一事务落库。
- 外部观察（包括行动回执中的响应）统一经 Observation Pipeline；响应按 `InboundObservationId` 幂等消费。
- `Confirmed` 只能由验证协调器在硬守卫全部通过时写入；仅有预期状态或验证器声称成功不够。
- 行为事实与规则仍是虚构的：`AccountBalance/ItemCount/PlayerLevel` 只在 FakeAdapter、Simulation 与测试出现。

## 2. 交付物

| 交付 | 位置 |
| --- | --- |
| 本阶段报告（范围、验证证据、已知问题、未完成项） | `docs/phase-3/README.md` |
| 设计与接口说明（状态机、事务边界、回执/Inbox、验证硬守卫、表结构、故障行为） | [design.md](design.md) |
| 行动/决策/验证/仓储/Inbox 契约 | `src/Synvanta.Automation.Contracts/`（`Actions/`、`Decisions/`、`Verification/`、`Persistence/ActionPersistenceContracts.cs` 等） |
| 行动状态机、请求哈希、审计助手 | `src/Synvanta.Automation.Core/Actions/` |
| 决策门禁与原子准入 | `src/Synvanta.Automation.Core/Decisions/DecisionPipeline.cs` |
| 单次派发与 Inbox 排空 | `src/Synvanta.Automation.Core/Actions/ActionDispatcher.cs` |
| 验证协调器与硬守卫 | `src/Synvanta.Automation.Core/Verification/VerificationCoordinator.cs` |
| SQLite 迁移 0002 与行动/决策/Inbox 仓储 | `src/Synvanta.Automation.Persistence.Sqlite/` |
| Fake 行动模拟与故障注入 | `src/Synvanta.Automation.FakeAdapter/FakeExternalSystem.cs`、`FakeActionBehavior.cs` |
| 虚构动作目录、前置条件、纯验证器、纯策略与提案工厂 | `src/Synvanta.Automation.Simulation/`（`FakeActionCatalog.cs`、`FakeActionProposalFactory.cs`、`FakeBalanceAtLeastEvaluator.cs`、`FakeGameStrategy.cs`、`FakeGameVerifier.cs`） |
| 行动维护/策略循环、Host DI 装配与 CLI 开关 | `src/Synvanta.Automation.Runtime/ActionMaintenance*.cs`、`StrategyLoopService.cs`、`src/Synvanta.Automation.Host/` |
| 本阶段测试 | `tests/Synvanta.Automation.Core.Tests/`、`tests/Synvanta.Automation.Persistence.Tests/`、`tests/Synvanta.Automation.Integration.Tests/`、`tests/Synvanta.Automation.Architecture.Tests/` |

## 3. 实际验证记录

所有命令在 Windows、.NET SDK 10.0.301 / 运行时 10.0.9、Release 配置下实际执行。

### 3.1 Clean build

```powershell
dotnet build Synvanta.Automation.slnx -c Release --no-incremental --nologo -v:q
```

结果：exit code 0；**0 warnings / 0 errors**。

### 3.2 全量测试

```powershell
dotnet test --solution Synvanta.Automation.slnx -c Release --no-build -v:q
```

结果：exit code 0；**140 通过 / 0 失败 / 0 跳过**（较 Phase 2 的 93 项新增 47 项）。

| 测试项目 | Phase 2 | Phase 3 | 结果 |
| --- | ---: | ---: | --- |
| Architecture.Tests | 9 | **10** | 通过 |
| Core.Tests | 22 | **41** | 通过 |
| Persistence.Tests | 8 | **8** | 通过 |
| Integration.Tests | 54 | **81** | 通过 |
| 合计 | 93 | **140** | 通过 |

各项目分别执行 `dotnet test tests/<项目>.csproj -c Release --no-build -v:q` 的计数如上表（架构 10、Core 41、持久化 8、集成 81）。

### 3.3 本阶段重点覆盖（均已通过）

- 状态机：全部 11×11 状态对的允许/拒绝与合法边矩阵；终态无出边；至少 `Accepted` 基线/未来截止、`Dispatched` 唯一尝试与意图、验证结果验证 ID 守卫。
- 生命周期：`Successful_buy_item_completes_full_serial_lifecycle` 验证完整转换序列、单次派发、状态 990/4、审计与验证记录；`Host_fake_strategy_completes_four_serial_actions_and_reaches_goal` 验证 Host 自动策略四条行动后为 980/5/3、全部 Confirmed、槽位释放。
- 串行与竞争：`Strict_serial_rejects_proposals_while_action_is_dispatched_or_indeterminate`；并发提案测试只有一个获准，其余 `ActionSlotBusy` 或基准过期。
- 门禁：过期基准、非法参数、未知行动类型均只留下被拒 Decision，不创建 Action；前置条件不满足则 Action 进入 `Rejected`、槽位释放且执行器调用次数为 0。
- 回执：明确 `NotExecuted` → `Failed` 且不重试；`Accepted` 后由 Inbox 观察驱动验证；`Accepted` + 执行后权威拒绝 → `Failed` 且状态不变。
- 不确定与超时：丢回执/执行后超时先进入 `INDETERMINATE` 并占槽，轮询得到权威证据后经 `INDETERMINATE→VERIFYING→CONFIRMED` 且执行器只调用一次；无证据超时即使过了截止也保持 `INDETERMINATE`、不自动失败、不重派。
- 验证硬守卫：仅状态观察到预期效果但无因果证据不得确认（`CausalityUnproven`），槽位持续保留；协调器将不满足硬守卫的 `Confirmed` 降级为 `Indeterminate`；超时且无证据不会确认；意外路径变化阻止确认。
- Inbox：回执响应只在 Pipeline 消费后进入投影/证据；重复 `IngestInboundAsync` 返回同一 Observation，不新增观察行且不重复触发状态副作用；`Throwing_precondition_rolls_back_the_entire_admission` 验证求值器抛异常时整个准入事务回滚，不留 Decision、Action 或槽位占用。
- 加赠：`Explained_bonus_is_confirmed_and_recorded_as_deviation` 验证权威促销解释下多到账可以确认并记录解释偏差；无权威解释的超额到账保持 `Indeterminate`。

### 3.4 Host 端到端冒烟

```powershell
dotnet src/Synvanta.Automation.Host/bin/Release/net10.0/Synvanta.Automation.Host.dll run --run-for 00:00:04 --poll-interval 00:00:00.200 --action-interval 00:00:00.200 --strategy-interval 00:00:00.200 --instance-name phase3-smoke --database artifacts/phase3-smoke.db
```

实际结果：exit code 0；日志依次出现 `runtime.starting`、`runtime.ready`、初始 `observation.snapshot`、四条 `decision.admitted`（BuyItem×2、GainExperience×2）及对应 `action.cycle dispatched=1`，随后按 `--run-for` 自动停止。实际查询该次冒烟数据库：4 条 Action 均为 `Confirmed`、`dispatch_attempt_count=1`，槽位为空，虚构世界为 Balance=980、Items=5、Level=3，共写入 5 条 Observation（初始快照 + 4 条行动响应）与 51 条审计事件。自动集成测试在同一 Host 装配下复核了同样的结果。

## 4. 设计落实与关键约束

- **严格串行**：`action_slot` 单行 + `actions` 部分唯一索引双保险；任何非终态（除门禁被拒未创建）都占槽；释放仅发生在 `Confirmed/Failed/Rejected/Cancelled` 的同一事务里。
- **原子准入与单次派发**：`DecisionPipeline` 在任何执行器调用之前提交行动为 `Dispatched`；`ActionDispatcher` 只读取 `Dispatched` 槽位持有者，执行器调用在事务外，异常/超时映射为 `Ambiguous`，绝不自动重发。
- **回执与 Inbox**：`ActionSaveRequest` 将 receipt、Inbox 原始 envelope、行动转换与审计一并提交；`IngestInboundAsync` 原样走 `IObservationNormalizer` 和 `StateProjector`，不会直接改状态。
- **验证可替换、核心守门**：`IActionVerifier` 只做纯判定（相关性、受影响路径、评估）；Core 独立计算意外路径并在硬守卫不通过时降级或转不确定。
- **策略无写权**：`IStrategy` 只接收投影/时间/种子并返回提案列表；Simulation 不引用 FakeAdapter、SQLite、Persistence 或执行器，架构测试强制该隔离。
- **已解释偏差**：`VerificationResult.ExplainedDeviations` 记录 `ExplainedDeviation` 原因与详情；Fake 世界 `SucceedWithBonus` + `promotionId`/`bonusItems` 提供权威解释。无解释超预期不确认。

## 5. 已知问题与限制

1. **没有 Phase 4 恢复**：进程在 `DISPATCHED` 提交之后、回执处理之前崩溃时，数据库中会保留 `DISPATCHED` 占槽；当前没有启动对账把它标为 `INDETERMINATE`，也没有恢复重驱动。`ActionMaintenanceService` 不会重派 `DISPATCHED`，所以不会重复发送，但在 Phase 4 前需要人工处理遗留槽位。
2. **验证处理器崩溃窗口**：观察提交与 `IObservationCommittedHandler` 调用不是同一事务。若进程在两者之间崩溃，观察已持久化但本次验证未运行；Phase 4 恢复需重新驱动未终态行动的证据处理。当前截止扫描只处理 `AWAITING_OBSERVATION`，且不会替 `INDETERMINATE` 自动转态。
3. **Fake 故障只在单进程内存模拟**：丢回执/超时是 Adapter 在内存队列留下待轮询证据，不是杀进程后的真实重启对账；重启后 Fake 世界状态和待轮询队列都会重置。真实崩溃恢复测试属于 Phase 4。
4. **Ready 仍是 host-skeleton**：Runtime Supervisor 的就绪不以首次快照、行动恢复对账或 Inbox 清空为闸门；`ObservationPolling` 失败仍仅记日志重试。不能将当前运行状态视为生产就绪。
5. **无人工取消入口**：状态机允许 `Cancelled` 边（含 `Verifying→Cancelled` 的 NonExecutionProof 规则预留在设计层），但 Phase 3 没有对外取消 API/CLI，也没有持久化取消请求流；自动流程会产生 `Rejected`（准入前）或验证 `Failed`，不会自动走 Cancelled。
6. **行动类型目录/超时由集成层提供固定值**：`FakeActionCatalog` 默认 5s（Host 注册的是固定值，改为 `FakeActionCatalog(TimeSpan.FromSeconds(3))` 等需在组合根调整）；尚无每行动类型的配置化超时或真实系统能力探测。
7. **无调度器/触发持久化**：`StrategyLoopService` 只是 Host 内的虚构演示策略循环，每次唤醒重读投影并尝试提案，不是 Phase 5 的持久化 Scheduler/Trigger；`--run-for` 是运维冒烟计时，不是调度。
8. **无 Replay/检查点**：未实现事件回放、确定性重跑或检查点恢复；这些属于后续阶段。
9. **无真实游戏/旧项目接入**：所有动作、规则、验证器和故障注入都是虚构 Fake 行为；真实 Game Integration 必须自行实现 `IExternalSystemAdapter`/`IActionExecutor`、动作目录、前置条件求值器与 `IActionVerifier` 并遵循相同契约。
10. **工程边界与实现限制**：StrategyLoopService 是演示用的轮询策略循环，不保证“观察到变化后立即”触发；调度器、恢复就绪闸门、审计/Outbox 分发和真实游戏集成都尚未实现。`ActionStateMachine` 只验证边与结构守卫；业务语义守卫分散在 DecisionPipeline、ActionDispatcher 和 VerificationCoordinator，并通过测试锁定。

## 6. 未完成项（后续阶段）

- **Phase 4（恢复、核对、重放）**：启动恢复扫描把未完成/滞留的 `DISPATCHED` 与中断的验证流转为 `INDETERMINATE`；对未消费 Inbox 的幂等恢复；基于快照/查询/操作历史的对账；恢复后重新驱动验证；崩溃子进程、强杀、重放与检查点测试；就绪闸门与恢复审计。
- **Phase 5（调度与真实接入）**：持久化 Scheduler/Trigger、时间推进与占用、跨重启计划状态；真实 Game Integration 的适配器/规则包、策略隔离边界下的生产级能力声明、运维与可观测性完善。
- 本轮未修改真实现有游戏项目，也未进行任何版本发布之外的部署操作。

## 7. 提交与仓库状态

- 实现提交：`6706e416f384dbe6b1fcaf6bb8f64674fca03deb`（`feat: implement phase 3 action execution and verification`）。
- 属性测试加强提交：`460c841`（`test: strengthen action state machine properties`）。
- 阶段报告与文档更新提交：`3b4d593`（`docs: record phase 3 verification evidence`）；其后的仅文档提交记录最终交付 HEAD。
- 分支：`main`（跟踪 `origin/main`），已推送至公开仓库 `https://github.com/ModerRAS/Synvanta`。
- 前序：`6c52f77`（Phase 2 文档收尾）、`fdb28e1`（Phase 2 实现）、`a40c288`（Phase 1）、`32ad988`（Phase 0 评审收尾）。
- 当前停在 Phase 3 等待用户审核；未开始 Phase 4。