# Phase 2 · 状态基础设施阶段报告

> 状态：**实现、测试与文档完成，等待用户审核进入 Phase 3**。尚未实现行动、验证、恢复或重放。

## 1. 阶段结论

Phase 2 已把“外部观察 → 标准化 → 状态裁决 → SQLite 原子提交 → 审计/Outbox → 重新校准”的状态基础设施落地，并在虚构 FakeAdapter 上跑通。所有实现保持游戏无关：`AccountBalance/ItemCount/PlayerLevel` 只存在于 `FakeAdapter`/`Simulation` 及测试。

- 交付源码与测试：Contracts、Core、Persistence.Sqlite、FakeAdapter、Simulation、Runtime 轮询、Host 组合根。
- 只新增状态基础设施相关模块，没有行动/验证/恢复实现；没有修改任何真实游戏代码。
- 上阶段 54 项测试仍全部通过；本阶段新增后共 **93 项通过**。

## 2. 交付物

| 交付 | 位置 |
| --- | --- |
| 阶段报告（本文件）：范围、实际测试结果、已知问题、未完成事项 | `docs/phase-2/README.md` |
| 架构与接口说明 | [design.md](design.md) |
| 领域契约、值联合、观察/状态/审计/存储端口 | `src/Synvanta.Automation.Contracts/`（`DomainValues.cs`、`Identifiers.cs`、`Observation/`、`State/`、`Audit/`、`Persistence/`、`Adapters/`） |
| 纯状态判定与观察管道 | `src/Synvanta.Automation.Core/State/StateProjector.cs`、`src/Synvanta.Automation.Core/Observation/ObservationPipeline.cs` |
| SQLite 迁移、数据库、UnitOfWork、四个仓储 | `src/Synvanta.Automation.Persistence.Sqlite/`（`Migrations/0001_phase2.sql` 等） |
| 虚构外部系统、线格式构造器 | `src/Synvanta.Automation.FakeAdapter/` |
| 虚构 schema、Normalizer、派生状态 | `src/Synvanta.Automation.Simulation/` |
| 观察轮询、重校准取快照、Host 装配 | `src/Synvanta.Automation.Runtime/ObservationPollingService.cs`、`src/Synvanta.Automation.Host/` |
| 测试 | `tests/Synvanta.Automation.Core.Tests/`、`tests/Synvanta.Automation.Persistence.Tests/`、`tests/Synvanta.Automation.Integration.Tests/`、`tests/Synvanta.Automation.Architecture.Tests/` |

## 3. 实际验证结果（2026-12-26）

环境：.NET SDK `10.0.301`，Windows；`Release` 配置；未跳过任何测试。

| 检查 | 命令 | 实际结果 |
| --- | --- | --- |
| 干净重建 | `dotnet build Synvanta.Automation.slnx -c Release --no-incremental` | 成功，**0 警告 / 0 错误** |
| 全量测试 | `dotnet test --solution Synvanta.Automation.slnx -c Release --no-build` | **93 通过 / 0 失败 / 0 跳过** |
| 架构测试 | `dotnet test tests/Synvanta.Automation.Architecture.Tests/... -c Release --no-build` | 9 通过 |
| 核心状态测试 | `dotnet test tests/Synvanta.Automation.Core.Tests/... -c Release --no-build` | 22 通过（含 4 组 FsCheck 属性测试） |
| 持久化测试 | `dotnet test tests/Synvanta.Automation.Persistence.Tests/... -c Release --no-build` | 8 通过 |
| 集成/宿主/CLI 测试 | `dotnet test tests/Synvanta.Automation.Integration.Tests/... -c Release --no-build` | 54 通过（其中 9 项为 Phase 2 观察链路/并发/回滚） |
| Host 真实运行 | `dotnet src/Synvanta.Automation.Host/bin/Release/net10.0/Synvanta.Automation.Host.dll run --run-for 00:00:01.300 --poll-interval 00:00:00.200 --instance-name phase2-smoke --database artifacts/phase2-smoke.db` | 退出码 **0**；日志出现 `runtime.ready` → `observation.snapshot status=Applied sequence=1 revision=1 consistency=Consistent` → `runtime.stopping` → `runtime.stopped`；数据库文件与 WAL 生成 |

说明：Host 自动冒烟使用一次性临时数据库路径（`artifacts/` 已被忽略，不提交运行数据）；重复运行会重新生成。

**最终门禁（2026-12-26，提交前执行）**：`dotnet build Synvanta.Automation.slnx -c Release --no-incremental` 0 警告 / 0 错误；`dotnet test --solution Synvanta.Automation.slnx -c Release --no-build` 93 通过 / 0 失败 / 0 跳过（总耗时约 5.05 秒）；Host 手动冒烟退出码 0，`observation.snapshot` 日志显示 `status=Applied sequence=1 revision=1 consistency=Consistent`。

### 3.1 已覆盖的核心不变量

| 要求 | 自动化证据 |
| --- | --- |
| 完整快照初始化投影并同事务记录观察/审计 | Core 初始快照用例；Integration `Full_snapshot_initializes_projection_and_persists_observation_audit` |
| SET/DELTA 正确应用并推进本地版本和远端位置 | Core 单元/属性测试；Integration `Set_and_delta_updates_apply_with_monotonic_revisions_and_positions` |
| 重复 DELTA 不二次应用 | Core `Duplicate_delta_is_not_applied_twice`；Integration `Duplicate_delta_is_quarantined_without_double_apply_and_requests_one_recalibration`（状态值不再变化，仅一次重校准请求） |
| 绝对值优先、同路径 DELTA 被抑制 | Core `Absolute_dominates_delta_on_the_same_path`；FsCheck `Absolute_value_always_dominates_a_delta_on_the_same_path` |
| 未知基准/错误基准 DELTA 不应用 | Core `Delta_without_known_base...`、`Mismatched_delta_base...`；FsCheck `Matching_delta_applies...` |
| 非法增量不污染投影 | Core `Invalid_delta_quarantines_whole_batch_without_partial_update`；FsCheck 原子性属性；Integration 乱序/混合批 |
| 冲突整批隔离并请求重校准 | Core 冲突用例；Integration `Mixed_snapshot_and_delta_batch...`、`Out_of_order_deltas...`、`Invalid_normalization...` |
| 重新校准只由完整快照恢复 | Core `Recalibration_blocks_incremental_updates_until_a_full_snapshot_recovers`；Integration 重复/混合/乱序场景的快照恢复 |
| 原始观察与标准化结果保留 | Core 冲突决策；Persistence `Observation_round_trips_raw_payload_schema_updates_and_sequence`；Integration 断言冲突后存储含原始字节与冲突码 |
| 投影与远端位置原子保存 | Persistence `Projection_and_remote_position_round_trip_while_stale_revision_is_rejected`；Integration 投影/位置修订一致 |
| 持久化失败不产生部分提交 | Persistence `Transaction_rolls_back...`、`Audit_write_failure_rolls_back_every_earlier_write...`；Integration 审计失败/并发测试 |
| 观察、审计、Outbox 同事务；表不可篡改 | Persistence `Audit_and_observation_tables_reject_updates_and_deletes`、`Outbox_lists_pending...`；Pipeline 审计顺序断言 |
| 单写者事务串行、无丢失更新 | Integration `Parallel_absolute_observations_serialize_without_lost_updates`（25 个并发观察，revision/计数/审计一致） |
| 架构依赖规则 | Architecture 9 项：项目图、包白名单、Core/Contracts 无基础设施引用、无游戏字段/松散 JSON、无可变静态字段 |
| Host 接入与配置 | Integration 既有 Phase 1 测试适配临时数据库后全部通过；新增宿主 Fake 更新轮询/重校准用例 |

## 4. 如何运行

```powershell
dotnet build Synvanta.Automation.slnx -c Release --no-incremental
dotnet test --solution Synvanta.Automation.slnx -c Release --no-build

# 运行约 2 秒：启动后先取 Fake 完整快照，再每 200ms 轮询；退出时保留 SQLite 数据
dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- run `
  --run-for 00:00:02 --poll-interval 00:00:00.200 --database artifacts/demo.db
```

成功时会看到 `observation.snapshot status=Applied ... consistency=Consistent`；之后在正常生命周期日志中停止。测试使用独立临时目录数据库并在结束后清理，不依赖真实游戏或网络。

## 5. 已知问题与限制

1. **就绪语义尚未覆盖状态**：`IRuntimeHealth.Ready` 仍只代表 Host 骨架就绪；首个快照失败或投影处于 `RecalibrationRequired` 时轮询器只记录错误并重试，`IsReady` 可能仍为 true。将在 Phase 4 Recovery/就绪门禁中修复。
2. **单进程假设**：只有进程内 `SemaphoreSlim` 写串行；尚未实现独占所有权锁文件，不能防止两个 Host 同时运行并轮询同一个 Fake 世界/数据库。SQLite 仍保证事务，但业务上不推荐/不支持双 Host。
3. **同一状态域**：`scope_id='default'` 单投影，不支持多账号/多世界并行。
4. **Host 默认会启动 FakeAdapter**：当前仅用于框架自动验证；正式接入真实游戏前，Phase 4/后续集成需要按部署模式替换 Adapter 与策略。
5. **没有自动快照轮询以外的恢复**：重启后若已有 `RecalibrationRequired`，轮询器会自动取快照；若已有 `Consistent` 投影，则直接续拉增量。命令队列中未消费的旧增量可能被新快照后的校准自然隔离，此行为在持久化调度/恢复前仍不完整。
6. **`RecalibrationRequested` 只是持久化 Outbox 记录**：尚无后台派发器消费；当前重校准由 `ObservationPollingService` 检查投影状态触发。
7. **数据保留/归档/检查点/审计防篡改哈希链未实现**；当前只保护行不可变和投影内容哈希。
8. **Fake 线格式仅测试用**：`FakeExternalSystem` 的 `knownPosition` 过滤未实现（拉取返回全部队列）；不代表未来真实适配器的增量能力。
9. **Schema 仅 `fake.world` v1**：不支持 schema 升级/迁移；不匹配即隔离并请求完整快照。

## 6. 未完成事项（后续阶段）

- Phase 3：行动状态机、Decision Pipeline、唯一行动槽位、执行器、Verification、Fake 行动场景。
- Phase 4：Action/Observation 持久化扩展、回执 Inbox、Recovery Manager、检查点、Replay、持久化 Scheduler、所有权锁、就绪门禁。
- Phase 5：全系统验收、长稳/并发压力与最终文档。
- 以上均未提前实现。

## 7. Git 提交

- 阶段实现与文档提交：`fdb28e17017426d0458414516edc9a5292a1816d`（`feat: implement phase 2 observation and state core`，52 个文件，+5135/-64），已推送 `origin/main`。
- 本报告随后补充了“最终门禁”和提交号记录，最终 HEAD 以 `git log -1` 为准。
- 前序：`a40c288`（Phase 1）、`32ad988`（Phase 0 评审收尾）。
- 未修改真实游戏或旧项目代码；当前工作区在最终文档提交后保持干净。

