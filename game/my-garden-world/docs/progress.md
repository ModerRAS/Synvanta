# 《我的花园世界》纯 C# 重写进度

> 本文只记真实落地的代码和实际执行过的检查；本节日期均为 2026-12-27。未列出的玩法尚未开始实现，需求仍在 [docs/gameplay/README.md](gameplay/README.md)。未完成实机验证前，任何写动作都不会进入生产默认开启。

## 已落地

> 2026-12-27 本轮新增：游戏适配器项目 `MyGardenWorld.Game` 与 15 项适配/集成测试；`BuildWithGame` + 真实引擎 SQLite 在测试用内存签到世界中确认一次每日签到，重启后不重发。测试世界不是游戏传输层，未连接真实游戏。

| 范围 | 位置 | 实际验证 | 未完成 |
| --- | --- | --- | --- |
| 引擎通用生产组合 `HostApplication.BuildWithGame` | engine main `7c9b0fc`，已 cherry-pick 到游戏分支 `ba68474` | 引擎 Release clean build；全量 173 项通过（此提交后）；新 GameCompositionTests 3 项 | 真实游戏宿主还没接入；默认 `Build` 仍是 Fake 演示 |
| 游戏项目图通用规则 | engine main `c008d54`/`74b7e0f`，已 cherry-pick 到游戏分支 `7096610`/`fa61a0f` | 架构测试 12 项；加入游戏项目后引擎全量 175 项通过 | — |
| 玩法要求与索引：27 个领域 + 跨玩法规则 + 索引 | `docs/gameplay/`，游戏提交 `7a62d16` | 文档结构/标题/索引链接只读检查；未连接游戏 | 各篇第 9 节未验证项保持未验证 |
| 协议 schema 资料编译器（纯 C#） | `src/MyGardenWorld.Rules/Protocol/` | 4 项单测通过；另用临时工具对旧仓库 `work/game-pkg-latest/tar/game.js` 实测编译出 1,594 个 `mo.DS.setSingle` schema（约 12 ms），核对 `IArg_sign` 的 `patchDay:0`、`IArg_recvGradeRwd` 的 `gradeIdx:0`，临时工具已删除，未入库 | 真正的响应解码器、静态配置表解码、版本/兼容审计尚未实现 |
| 签到纯规则层、同步账本解析与 Synvanta 适配器切片（第一项玩法） | `src/MyGardenWorld.Rules/SignIn/`、`src/MyGardenWorld.Game/SignIn/` | `dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release -v:q`：78 项通过（规则 63 + 适配/闭环 15）；引擎全量 175 项通过 | 真实会话/字段白名单适配、官方配置编译、生产宿主/控制台、真实崩溃进程测试、实机验证未做 |

## 下一步

1. 签到：规则、账本解析、引擎端口与内存夹具闭环已通过；下一步是官方配置编译、真实会话/同步字段接入、生产宿主与实机只读基线（实机写入另行按预算批准）。
2. 再按总索引顺序逐项实现；每项先写测试，完成后在本表追加真实命令与结果。

## 本轮新增（goal round 2）

- 新增 `ProtocolSchemaCompiler` 与只解析字面量的解析器：不执行 JavaScript、不调用 Node，只接受对象/数组/字符串/数字/布尔/null 字面量；不支持的声明跳过。合成测试 4 项通过。
- 用旧仓库真实 `game.js` 做了只读开发核对：编译 1,594 个 schema，与旧 JS 收集器的数量一致；此核对没有留在自动化测试里，因为旧仓库不在新分支的构建依赖中。

## 已知边界

- 目前只有纯规则项目 `MyGardenWorld.Rules` 与测试项目；没有可运行的游戏宿主、网络会话或控制台，没有发过任何真实游戏请求。
- 没有长期运行的进程、没有运行中服务；所有测试都是本地短进程单元测试。
