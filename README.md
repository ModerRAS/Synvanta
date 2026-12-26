# Synvanta · 独立游戏自动化运行时内核

> 当前阶段：**Phase 1 工程骨架已完成，等待审核**。尚未实现 Observation/State/Action/Recovery，不接入真实游戏。

## 项目目标

构建一个与具体游戏无关、单进程、模块化的自动化运行时框架。框架把外部观察、状态投影、策略决策、行动执行、结果验证、持久化、崩溃恢复和可审计重放组织成一条可靠闭环。

- 技术栈：C#、.NET 10。
- 当前实现范围：可构建、可启动、可健康检查、可优雅停止的 Runtime 骨架；状态与行动逻辑仍待后续阶段。
- 不做：接入真实游戏、迁移旧代码、实现具体游戏规则。

## 快速开始

```powershell
dotnet build Synvanta.Automation.slnx -c Release --no-incremental
dotnet test Synvanta.Automation.slnx -c Release --no-build
dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- run --run-for 00:00:00.500 --health-interval 00:00:00.100
```

需要 .NET SDK 10.0.301（见 `global.json`）。退出码：0 成功，1 运行失败，2 配置无效，64 命令用法错误。

## 阶段文档

1. [Phase 0 · 架构设计评审包](docs/phase-0/README.md)
2. [Phase 1 · 阶段报告与实际验证](docs/phase-1/README.md)
3. [Phase 1 · Runtime 架构与接口](docs/phase-1/runtime-design.md)

每个阶段完成后暂停并等待审核；当前停在 Phase 1，下一步是 Phase 2：Observation Pipeline、State Core 与 SQLite 基础设施。

