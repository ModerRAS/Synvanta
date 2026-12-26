# Synvanta · 独立游戏自动化运行时内核

> 当前阶段：**Phase 3 行动执行与验证已完成，等待用户审核**。已实现策略提案、决策门禁、严格串行行动槽、单次派发、持久化 Inbox、可替换验证器与 Fake 闭环；尚未实现崩溃恢复、重放、调度器或真实游戏接入。

## 项目目标

构建一个与具体游戏无关、单进程、模块化的自动化运行时框架。框架把外部观察、状态投影、策略决策、行动执行、结果验证、持久化、崩溃恢复和可审计重放组织成一条可靠闭环。

- 技术栈：C#、.NET 10。
- 当前实现范围：Runtime 生命周期骨架；Observation Pipeline、类型化 Normalizer、State Projector、SQLite 状态/观察/审计/Outbox 仓储；行动状态机、决策门禁与原子准入、严格串行槽位、单次派发与回执、持久化 Inbox、可替换验证器与硬守卫；FakeAdapter 虚构世界/行动故障注入/纯验证器/示例策略。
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

需要 .NET SDK 10.0.301（见 `global.json`）。退出码：0 成功，1 运行失败，2 配置无效，64 命令用法错误。

## 阶段文档

1. [Phase 0 · 架构设计评审包](docs/phase-0/README.md)
2. [Phase 1 · 工程骨架阶段报告](docs/phase-1/README.md) / [Runtime 架构与接口](docs/phase-1/runtime-design.md)
3. [Phase 2 · 状态基础设施阶段报告](docs/phase-2/README.md) / [设计与接口](docs/phase-2/design.md)
4. [Phase 3 · 行动执行与验证阶段报告](docs/phase-3/README.md) / [设计与接口](docs/phase-3/design.md)

每个阶段完成后暂停并等待审核；当前停在 Phase 3，下一步（需用户批准后）才是 Phase 4：崩溃恢复、对账、重放与就绪闸门。
