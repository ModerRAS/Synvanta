# Synvanta · 独立游戏自动化运行时内核

> 当前阶段：**Phase 2 状态基础设施已完成，等待审核进入 Phase 3**。尚未实现行动、验证、恢复、重放或真实游戏接入。

## 项目目标

构建一个与具体游戏无关、单进程、模块化的自动化运行时框架。框架把外部观察、状态投影、策略决策、行动执行、结果验证、持久化、崩溃恢复和可审计重放组织成一条可靠闭环。

- 技术栈：C#、.NET 10。
- 当前实现范围：Runtime 生命周期骨架；Observation Pipeline、类型化 Normalizer、State Projector、SQLite 状态/观察/审计/Outbox 仓储；FakeAdapter 与虚构 schema/派生状态。
- 不做：接入真实游戏、迁移旧代码、实现具体游戏规则。

## 快速开始

```powershell
dotnet build Synvanta.Automation.slnx -c Release --no-incremental
dotnet test --solution Synvanta.Automation.slnx -c Release --no-build

# 运行约 2 秒：启动时从 FakeAdapter 取完整快照，随后轮询模拟变更
dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- run `
  --run-for 00:00:02 --poll-interval 00:00:00.200 --database artifacts/demo.db
```

需要 .NET SDK 10.0.301（见 `global.json`）。退出码：0 成功，1 运行失败，2 配置无效，64 命令用法错误。

## 阶段文档

1. [Phase 0 · 架构设计评审包](docs/phase-0/README.md)
2. [Phase 1 · 工程骨架阶段报告](docs/phase-1/README.md) / [Runtime 架构与接口](docs/phase-1/runtime-design.md)
3. [Phase 2 · 状态基础设施阶段报告](docs/phase-2/README.md) / [设计与接口](docs/phase-2/design.md)

每个阶段完成后暂停并等待审核；当前停在 Phase 2，下一步是 Phase 3：行动、验证与决策流水线。
