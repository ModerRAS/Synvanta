# Synvanta · 独立游戏自动化运行时内核

> 当前阶段：**Phase 5 系统验收、长稳与压力测试已完成，等待用户最终审核**。在 Phase 4 的恢复/调度/只读 Replay 与 Fake 闭环上，补齐真实子进程崩溃重启、确定性压力与故障边界验收，修复两个生产缺陷；当前只验收虚构运行时内核，仍未接入真实游戏。

## 当前态文档（先读）

- [文档入口与按任务阅读地图](docs/README.md)
- [架构图、组件边界、状态机与恢复/调度/Replay 总览](docs/architecture.md)
- [实现思路与关键不变量](docs/implementation.md)
- [真实游戏接入指南（端口、Host 现状、拆分步骤与验收清单）](docs/integration-guide.md)
- [AGENTS.md](AGENTS.md) / [CONTRIBUTING.md](CONTRIBUTING.md)：代理职责、按游戏分支及引擎/游戏 commit 隔离规则

后续代理先按阅读地图查当前态文档与相关模块，不必每次从零通读全库；改变引擎契约、行为或接入方式时同步维护文档。

## 项目目标

构建一个与具体游戏无关、单进程、模块化的自动化运行时框架。框架把外部观察、状态投影、策略决策、行动执行、结果验证、持久化、崩溃恢复和可审计重放组织成一条可靠闭环。

- 技术栈：C#、.NET 10。
- 当前实现范围：Runtime 生命周期骨架；Observation Pipeline、类型化 Normalizer、State Projector、SQLite 状态/观察/审计/Outbox 仓储；行动状态机、决策门禁与原子准入、严格串行槽位、单次派发与回执、持久化 Inbox、可替换验证器与硬守卫；宿主排他锁与 SQLite 前向迁移 0001–0004、R0–R7 恢复和状态检查点、持久化调度器（OneShot / FixedInterval / ConditionWatch）、只读独立 Replay 组合与 JSON 报告；FakeAdapter 虚构世界/行动故障注入/纯验证器/示例策略。Phase 5 仅补验收、迁移与两处缺陷修复，不新增真实接入；测试专用崩溃宿主位于 tests/，不属于生产组件。
- 不做：接入真实游戏、迁移旧代码、实现具体游戏规则。

## 快速开始

```powershell
dotnet build Synvanta.Automation.slnx -c Release --no-incremental
dotnet test --solution Synvanta.Automation.slnx -c Release --no-build

# 运行自动演示：从 Fake 快照开始，虚构策略依次买 2 件物品、升 2 级，
# 每次行动经决策门禁、单次派发、Inbox 观察与验证确认后才会释放槽位。
dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- run `
  --run-for 00:00:04 --poll-interval 00:00:00.200 `
  --action-interval 00:00:00.200 --strategy-interval 00:00:00.200 `
  --database artifacts/demo.db
```

演示结束后虚构世界为 AccountBalance=980、ItemCount=5、PlayerLevel=3，四个行动均为 `Confirmed`；可用同一 SQLite 数据库检查 `actions`、`action_transitions`、`action_evidence`、`verification_records`、`dispatch_receipts` 与 `inbound_observations`。

Phase 4 中同一演示先经过恢复（`runtime.ready ... readiness=recovered`），并在数据库保存 `recovery_runs` 与 `state_checkpoints`。停止后可直接只读重放（不获取宿主锁、不写业务表）：

```powershell
dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- replay `
  --database artifacts/demo.db --output artifacts/replay.json
```

演示数据库的四条行动全部确认时，报告为 `readOnly=true`、`mismatches=0`。Phase 5 最终验证：Release clean build 0 警告/0 错误，**170/170** 测试通过；真实子进程硬杀后重启不重派发并由后续权威证据确认；1000 次串行行动与 250 tick 固定间隔调度的确定性压力、恢复和 Replay 全通过。完整实测、发现并修复的两个缺陷、已知边界与未完成项见 [Phase 5 最终报告](docs/phase-5/README.md)。Phase 4 的历史记录见 [Phase 4 阶段报告](docs/phase-4/README.md)。

需要 .NET SDK 10.0.301（见 `global.json`）。退出码：0 成功，1 运行失败，2 配置无效，64 命令用法错误。

## 开发分支与提交规则

- `main` 只保留通用引擎、共享测试和通用文档；**分支按游戏拆**：每个真实游戏使用一个独立的 `game/<game-id>` 分支，同游戏内的多个功能/脚本共用这条分支，不按功能或单个脚本再拆分支，也不混放多个游戏。完整仓库约束见 [AGENTS.md](AGENTS.md)。
- 同一分支上**游戏脚本改动与引擎改动必须拆成不同 commit**：引擎 commit 只含自包含的通用改动和引擎测试，游戏 commit 只含该游戏的脚本/专属测试/文档。
- 只把自包含的引擎 commit 用 `git cherry-pick -x` 挑选到 `main`；不要把整个游戏分支 merge 进 `main`。现有 FakeAdapter/Simulation 是引擎验收夹具，不属于真实游戏脚本。
- 完整分类、提交前检查与 cherry-pick 流程见 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 历史阶段文档与验收证据

1. [Phase 0 · 架构设计评审包](docs/phase-0/README.md)
2. [Phase 1 · 工程骨架阶段报告](docs/phase-1/README.md) / [Runtime 架构与接口](docs/phase-1/runtime-design.md)
3. [Phase 2 · 状态基础设施阶段报告](docs/phase-2/README.md) / [设计与接口](docs/phase-2/design.md)
4. [Phase 3 · 行动执行与验证阶段报告](docs/phase-3/README.md) / [设计与接口](docs/phase-3/design.md)
5. [Phase 4 · 崩溃恢复、只读 Replay 与持久化调度阶段报告](docs/phase-4/README.md) / [设计与接口](docs/phase-4/design.md)
6. [Phase 5 · 系统验收、长稳与压力测试最终报告](docs/phase-5/README.md) / [验收与缺陷修复设计](docs/phase-5/design.md)

每个阶段完成后暂停并等待审核；**当前停在 Phase 5，等待用户最终审核**。未自行推进真实游戏接入或其他阶段。
