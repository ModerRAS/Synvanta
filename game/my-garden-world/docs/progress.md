# 《我的花园世界》纯 C# 重写进度

> 本文只记真实落地的代码和实际执行过的检查；本节日期均为 2026-12-27。未列出的玩法尚未开始实现，需求仍在 [docs/gameplay/README.md](gameplay/README.md)。未完成实机验证前，任何写动作都不会进入生产默认开启。

## 已落地

| 范围 | 位置 | 实际验证 | 未完成 |
| --- | --- | --- | --- |
| 引擎通用生产组合 `HostApplication.BuildWithGame` | engine main `7c9b0fc`，已 cherry-pick 到游戏分支 `ba68474` | 引擎 Release clean build；全量 173 项通过（此提交后）；新 GameCompositionTests 3 项 | 真实游戏宿主还没接入；默认 `Build` 仍是 Fake 演示 |
| 游戏项目图通用规则 | engine main `c008d54`/`74b7e0f`，已 cherry-pick 到游戏分支 `7096610`/`fa61a0f` | 架构测试 12 项；加入游戏项目后引擎全量 175 项通过 | — |
| 玩法要求与索引：27 个领域 + 跨玩法规则 + 索引 | `docs/gameplay/`，游戏提交 `7a62d16` | 文档结构/标题/索引链接只读检查；未连接游戏 | 各篇第 9 节未验证项保持未验证 |
| 签到纯规则层与同步账本解析（第一项玩法） | `src/MyGardenWorld.Rules/SignIn/` | `dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release -v:q`：59 项通过 | 官方配置编译、引擎适配器、持久意图/派发/对账、实机验证全部未做 |

## 下一步

1. 签到：同步账本解析与严格校验已实现；再接入 Synvanta 端口（观察归一化、动作目录、策略、验证器）、持久派发与崩溃测试。实机验证另行按预算批准。
2. 再按总索引顺序逐项实现；每项先写测试，完成后在本表追加真实命令与结果。

## 已知边界

- 目前只有纯规则项目 `MyGardenWorld.Rules` 与测试项目；没有可运行的游戏宿主、网络会话或控制台，没有发过任何真实游戏请求。
- 没有长期运行的进程、没有运行中服务；所有测试都是本地短进程单元测试。
