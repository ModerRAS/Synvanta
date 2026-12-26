# Phase 4 · 崩溃恢复、重启对账、只读 Replay 与持久化调度阶段报告

> 状态：**实现、验证与文档完成，等待用户审核**。当前仅接入虚构 Fake 世界；不包含真实游戏、网络服务、多主机集群或 Phase 5 验收。Phase 4 审核通过前不开始 Phase 5。

## 1. 本阶段完成了什么

用更直白的话说，这一阶段给自动化内核补上了“断电重启后知道什么能信、什么不能重试”以及“按计划提出建议但不绕过安全守卫”的能力：

1. **同一数据库只准一个宿主管理**：启动时先抢独占锁文件，再迁移数据库；第二个宿主会明确失败，不会两个进程同时写。
2. **重启后先恢复、后营业**：R0–R7 依次检查检查点、处理上次没结束的行动、消费 Inbox、取权威全量快照、写新检查点、对账、清理过期调度。整个过程不调用假执行器、不重发旧行动；只有全部通过才打开运行门禁。未通过时主机保持 Recovering 并重试，观察/策略/派发/调度循环都不会运行。
3. **不确定的行动不猜**：上次已进入 Dispatched / AwaitingObservation / Verifying 但结果未定的行动先归为 Indeterminate（仍占用唯一行动槽）。只有真实持久化证据能把它变成 Confirmed 或 Failed；仅有快照里“状态看起来变了”不够。恢复还会重新审视已提交但没来得及执行提交后验证回调的观察回执。
4. **调度持久化且只提建议**：支持一次性、固定间隔、条件监视。认领与下一到期时间、唯一 occurrence 同一事务落库；触发时强制取新快照，再经策略与决策门禁提出行动，调度器本身绝不直接派发外部写。错过的固定间隔不补跑；条件监视必须看到更新的已提交观察才回臂或再次触发。
5. **只读重放独立装配**：专门组合根里没有执行器、适配器、可写工作单元、管线、调度器或门禁；SQLite 以只读模式打开已有库。重算投影并审计检查点、决策与行动历史，输出 JSON。重放不运行策略，因此它是历史一致性审计，不是“重新做一遍决策”。

## 2. 交付物

| 交付 | 位置 |
| --- | --- |
| 本阶段报告（范围、实测、已知问题、未完成项） | [docs/phase-4/README.md](README.md) |
| 设计与接口说明（R0–R7、租约、迁移、调度语义、重放限制） | [design.md](design.md) |
| 恢复/调度/重放/检查点/门禁契约与仓储端口 | `src/Synvanta.Automation.Contracts/` 的 `Recovery/`、`Scheduling/`、`Replay/`、`Runtime/IRuntimeGate.cs`、`State/CheckpointContracts.cs`、`Persistence/Phase4PersistenceContracts.cs` |
| 恢复管理器与检查点哈希 | `src/Synvanta.Automation.Core/Recovery/RecoveryManager.cs`、`src/Synvanta.Automation.Core/State/StateCheckpointHasher.cs` |
| 验证协调器门禁与恢复入口 | `src/Synvanta.Automation.Core/Verification/VerificationCoordinator.cs` |
| 持久化调度器实现 | `src/Synvanta.Automation.Core/Scheduling/SchedulerCore.cs`、`src/Synvanta.Automation.Simulation/FakeWorldConditionEvaluator.cs` |
| 只读重放引擎与契约 | `src/Synvanta.Automation.Core/Replay/ReplayEngine.cs`、`src/Synvanta.Automation.Contracts/Replay/ReplayContracts.cs` |
| SQLite 迁移 0003 与 Phase 4 仓储 | `src/Synvanta.Automation.Persistence.Sqlite/Migrations/0003_phase4.sql`、`SqlitePhase4Repositories.cs` |
| 宿主排他租约与只读连接 | `src/Synvanta.Automation.Persistence.Sqlite/SqliteHostLease.cs`、`SqliteReplayDataSource.cs` |
| 恢复门禁、监督重试与调度循环 | `src/Synvanta.Automation.Runtime/RuntimeGate.cs`、`RuntimeSupervisor.cs`、`RecoveryOptions.cs`、`SchedulerOptions.cs`、`SchedulerLoopService.cs` |
| Host 组装、租约包装、独立只读 Replay 组合根与 CLI | `src/Synvanta.Automation.Host/HostApplication.cs`、`LeasedHost.cs`、`ReplayHost.cs`、`ReplayCli.cs`、`HostCli.cs` |
| Phase 4 新增测试 | `tests/Synvanta.Automation.Integration.Tests/`：`Phase4TestHost.cs`、`Phase4RecoveryTests.cs`、`Phase4SchedulerTests.cs`、`Phase4HostTests.cs`、`Phase4RegressionTests.cs`、`Phase4ReplayAndHostTests.cs`；以及既有迁移版本断言更新 |

## 3. 实际验证记录（2026-12-26，Windows / .NET SDK 10.0.301 / .NET 运行时 10.0.9，Release）

```powershell
dotnet build Synvanta.Automation.slnx -c Release --no-incremental --nologo -v:q
# 退出码 0；0 个警告，0 个错误。

dotnet test --solution Synvanta.Automation.slnx -c Release --no-build -v:q
# 退出码 0；总计 157 / 成功 157 / 失败 0。
```

各测试项目实测：

| 项目 | 通过 | 失败 |
| --- | ---: | ---: |
| Architecture | 10 | 0 |
| Core | 41 | 0 |
| Persistence | 8 | 0 |
| Integration | 98 | 0 |
| **合计** | **157** | **0** |

新增集成测试 17 项分布在五个 Phase 4 测试文件（另有共用的 Phase4TestHost 夹具，不计为测试）：

- **Phase4RecoveryTests（4）**：持久化 Dispatched 行动经 R2 转 Indeterminate 且不重派发；回执与 Inbound 已提交、观察已应用但验证回调未运行的情况下，R5 凭已持久化观察确认且执行次数仍为 1；快照源失败时 NotReady、恢复源后重试 Ready；追加错误内容哈希的检查点后 R1 失败关闭。
- **Phase4SchedulerTests（3）**：固定间隔错过多个刻度时只认领原到期刻度一次且下一刻度严格在未来（不补触发）；ConditionWatch 初始真触发一次，之后需要新的已提交观察：仍为真时保持未布防，新观察为假才重新布防，再来新观察为真才第二次触发；R6 将遗留 Claimed 固定间隔 occurrence 标为 Expired 并重算下一未来刻度，恢复期间无触发。
- **Phase4HostTests（2）**：同进程第二次 HostApplication.Build / SqliteHostLease.Acquire 被独占租约拒绝，Dispose 后可重新获取；注入先失败后成功的恢复管理器，RuntimeSupervisor 在失败时保持门禁关闭与 Recovering 健康状态，按 100ms 重试成功后 Ready，停止后门禁关闭。
- **Phase4RegressionTests（3）**：已有检查点的第二次恢复接受未变化世界的权威快照 AppliedNoChange；AddAsync 在写入前拒绝没有已注册求值器的条件监视；AddAsync 规范新定义并确认 RunAsync 只把本次新认领计为返回数。
- **Phase4ReplayAndHostTests（5）**：ReplayHost 组合根不含任何运行时/写服务；对含已确认行动历史的数据库重放得到零不匹配且主库 SHA-256 与所有业务表行数不变；Replay CLI 写 JSON、时间窗过滤与 ISO-8601 时间字符串；CLI 非法参数/缺失库/缺选项值/未知选项返回非零且不创建数据库；真实 Host 进程 4 秒运行（R0–R7 全 Completed、runtime.ready、四个行动各一次派发且 Confirmed、第二宿主并发启动被拒绝且第一个继续运行、退出后只读重放零不匹配）。

## 4. 实际演示记录

使用上述 Release 构建与虚构世界，不接真实游戏。

```powershell
dotnet src/Synvanta.Automation.Host/bin/Release/net10.0/Synvanta.Automation.Host.dll run `
  --run-for 00:00:04 --poll-interval 00:00:00.200 `
  --action-interval 00:00:00.200 --strategy-interval 00:00:00.200 `
  --scheduler-interval 00:00:00.200 `
  --instance-name phase4-demo --database artifacts/phase4-demo.db

# 退出码 0：先 runtime.starting，恢复后输出 runtime.ready ... readiness=recovered，再运行并自动停止。
# 数据库：recovery_runs 1 条 Ready；state_checkpoints 1 条；schedule_occurrences 0 条；
# actions 4 条全部 Confirmed/Confirmed、DispatchAttemptCount=1：2×BuyItem、2×GainExperience。

dotnet src/Synvanta.Automation.Host/bin/Release/net10.0/Synvanta.Automation.Host.dll replay `
  --database artifacts/phase4-demo.db --output artifacts/phase4-demo-replay.json
# 退出码 0；readOnly=true，observationsReplayed=5，decisionsChecked=4，
# decisionsMatched=4，actionsChecked=4，mismatches=0，findings=0。
```

随后用同一数据库再启动一次宿主（新的虚构外部世界实例）：

```powershell
dotnet src/Synvanta.Automation.Host/bin/Release/net10.0/Synvanta.Automation.Host.dll run `
  --run-for 00:00:04 --poll-interval 00:00:00.200 `
  --action-interval 00:00:00.200 --strategy-interval 00:00:00.200 `
  --scheduler-interval 00:00:00.200 `
  --instance-name phase4-demo-restart --database artifacts/phase4-demo.db
# 退出码 0；再次 runtime.ready ... readiness=recovered 并正常停止。
# recovery_runs：Ready 2 条；state_checkpoints：2 条（revision 1 与 6）；
# Confirmed 且单次派发的 actions 共 8 条（重启后的虚构世界从默认初值开始，
# 新的全量快照成为权威并重置投影；第二轮又产生并确认 4 条行动）。

dotnet src/Synvanta.Automation.Host/bin/Release/net10.0/Synvanta.Automation.Host.dll replay `
  --database artifacts/phase4-demo.db --output artifacts/phase4-demo-restart-replay.json
# 退出码 0；readOnly=true，observationsReplayed=10，decisionsChecked=8，decisionsMatched=8，
# actionsChecked=8，mismatches=0，findings=0。
```

演示产物在 `.gitignore` 忽略的 `artifacts/` 下，不提交数据库、锁文件或临时报告。日志时间、数据库路径和临时报告不是源码契约的一部分。

## 5. 已知问题、边界与未完成项

### 5.1 明确的非目标与限制

- **只有虚构世界**：FakeExternalSystem 在内存中，进程重启后其世界回到默认初值；这份“外部真相”由 R3 新快照覆盖投影，操作历史仍保留。它不是持久化游戏服务器，也不代表真实适配器已通过验收。
- **单机协作式宿主租约**：锁由 .NET FileShare.None 持有，依赖操作系统句柄语义；只挡住同样通过 HostApplication / SqliteHostLease 的宿主。不是分布式锁，也不阻止任意直接打开 SQLite 的程序。锁文件本身可以保留。
- **恢复失败不自动修复一切**：门禁关闭并固定间隔重试，无重试次数上限、无告警/运维端点。检查点只做内容完整性校验，不是 HMAC/签名认证，也不用于回滚；恢复依靠 R3 全量快照取得一致基线。快照长期不可用或多于一个非终态行动等损坏不变量会持续 NotReady。
- **恢复成本随历史增长**：R5 会分页重读全部持久化观察来关闭“观察已提交但验证回调未运行”的窗口；这是 O(历史观察数) 扫描，没有增量索引、归档或保留/压缩策略。
- **R2 预派发清理（Phase 5 已补测并修复）**：正常 Phase 3 准入不会自然持久化 Proposed/Validating/Accepted，但一旦数据库确有这些遗留，R2 清理原会与旧 actions CHECK 冲突。Phase 5 新增 0004 迁移修正约束，新增三态真实持久化取消回归与 v3→v4 原位升级测试；详见 [Phase 5 最终报告](../phase-5/README.md) 与 [验收设计](../phase-5/design.md)。
- **行动不确定时的最终状态**：经 R5 后，证据不足且未到截止时间的行动可能从 Indeterminate 合法转回 AwaitingObservation；它仍占唯一槽位、不能重派发，只有证据满足硬守卫才到 Confirmed/Failed。截止后的 Indeterminate 等行为沿用 Phase 3 验证/维护语义。
- **调度范围有限**：只有 OneShot / FixedInterval / ConditionWatch；不支持日历/Cron/时区规则/优先级/并发多槽。错过的固定间隔不补跑；一次性调度暂停期间错过或恢复中未决认领过期仍不补发，但 Phase 5 修正了已认领后遇到可重试刷新/门禁失败仍永久消耗的缺陷：保留 Active 并由新 occurrence 重试，直至成功/取消/暂停或不可重试失败（重试当前无次数上限/退避，见 [Phase 5 报告](../phase-5/README.md)）；条件监视的失败分支与布防规则见设计文档，不会用旧投影无限重触发。当前演示策略 FakeGameStrategy 仍按库存/等级给通用提案，没有专门“定时动作”；TriggerInfo 已放入 StrategyContext 供可替换策略使用。
- **Replay 是审计而不是再执行**：不重新归一化原始载荷、不重新运行策略/准入/验证器/执行器；不证明当时策略必然提出同一提案。From/To 只筛决策列表；逐表读取不是跨表单事务快照，并发运行时重放可能与即时提交交错；报告 GeneratedAt/ReplayId 每次变化。大库观察/行动全部载入内存，无流式/分页重放。
- **旧库/缺失库**：Replay 不创建、不迁移数据库；旧 schema 或损坏库会作为重放失败返回非零退出码，不自动升级。
- **Phase 4 时尚未进行 Phase 5（后已在 Phase 5 完成）**：Phase 5 已补真实子进程硬杀、确定性 1000 行动/250 tick 压测、故障/升级边界及最终验收；它是加速确定性压力而非数天真实挂机，仍不含真实游戏协议/适配器、发布打包或分布式验证。详见 [Phase 5 最终报告](../phase-5/README.md)。

### 5.2 本阶段有意不做

- 不开始 Phase 5，不接任何真实游戏字段/协议/密钥。
- 不扩展调度执行权限：调度器仍只能经策略→决策门禁→行动派发链路，保持单一串行槽位的既有安全边界。
- 不把只读重放做成写工具、修复工具或数据库迁移入口。

## 6. 阶段闸门

Phase 4 到此完成并停下等待审核；审核通过前不开始 Phase 5。
