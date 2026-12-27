# 《我的花园世界》纯 C# 重写进度

> 本文只记真实落地的代码和实际执行过的检查；本节日期均为 2026-12-27。未列出的玩法尚未开始实现，需求仍在 [docs/gameplay/README.md](gameplay/README.md)。未完成实机验证前，任何写动作都不会进入生产默认开启。

## 已落地

> 2026-12-27 本轮新增：协议 schema 编译器、schema 驱动的响应解码器（含文本混淆还原）。响应解码器有合成/仿真实字段测试，仍未连接真实游戏。

| 范围 | 位置 | 实际验证 | 未完成 |
| --- | --- | --- | --- |
| 引擎通用生产组合 `HostApplication.BuildWithGame` | engine main `7c9b0fc`，已 cherry-pick 到游戏分支 `ba68474` | 引擎 Release clean build；全量 173 项通过（此提交后）；新 GameCompositionTests 3 项 | 真实游戏宿主还没接入；默认 `Build` 仍是 Fake 演示 |
| 游戏项目图通用规则 | engine main `c008d54`/`74b7e0f`，已 cherry-pick 到游戏分支 `7096610`/`fa61a0f` | 架构测试 12 项；加入游戏项目后引擎全量 175 项通过 | — |
| 玩法要求与索引：27 个领域 + 跨玩法规则 + 索引 | `docs/gameplay/`，游戏提交 `7a62d16` | 文档结构/标题/索引链接只读检查；未连接游戏 | 各篇第 9 节未验证项保持未验证 |
| 协议 schema 资料编译器（纯 C#） | `src/MyGardenWorld.Rules/Protocol/` | 4 项单测通过；另用临时工具对旧仓库 `work/game-pkg-latest/tar/game.js` 实测编译出 1,594 个 `mo.DS.setSingle` schema（约 12 ms），核对 `IArg_sign` 的 `patchDay:0`、`IArg_recvGradeRwd` 的 `gradeIdx:0`，临时工具已删除，未入库 | 版本/兼容审计尚未实现 |
| 协议响应解码器（纯 C#） | `src/MyGardenWorld.Rules/Protocol/ProtocolResponseDecoder.cs`、`GameTextCodec.cs` | 新增 15 项测试；规则项目 78 项、游戏方案全量 93 项通过。覆盖嵌套类型解析、Date 毫秒到 ISO、map/数组、未知类型保持、`d` 混淆字段、仿 `G.ISign` 实际声明形状；文本编解码与旧 JS 参考向量一致 | 只用合成数据/实际 schema 声明核对，未用真实网络响应；响应错误语义、配置解码与登录会话未接 |
| 签到纯规则层、同步账本解析与 Synvanta 适配器切片（第一项玩法） | `src/MyGardenWorld.Rules/SignIn/`、`src/MyGardenWorld.Game/SignIn/` | `dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release -v:q`：93 项通过（规则 78 + 适配/闭环 15）；引擎全量 175 项通过（加入响应解码器后未改引擎/包引用） | 真实会话/字段白名单适配、官方配置编译、生产宿主/控制台、真实崩溃进程测试、实机验证未做 |

## 下一步

1. 签到：规则、账本解析、引擎端口与内存夹具闭环已通过；下一步是官方配置编译、真实会话/同步字段接入、生产宿主与实机只读基线（实机写入另行按预算批准）。
2. 再按总索引顺序逐项实现；每项先写测试，完成后在本表追加真实命令与结果。

## 本轮新增（goal round 2）

- 新增 `ProtocolSchemaCompiler` 与只解析字面量的解析器：不执行 JavaScript、不调用 Node，只接受对象/数组/字符串/数字/布尔/null 字面量；不支持的声明跳过。合成测试 4 项通过。
- 用旧仓库真实 `game.js` 做了只读开发核对：编译 1,594 个 schema，与旧 JS 收集器的数量一致；此核对没有留在自动化测试里，因为旧仓库不在新分支的构建依赖中。

## 本轮新增（goal round 3）

- 新增纯 C# `ProtocolResponseDecoder`：按编译出的 schema 还原响应字段名、递归解码子 schema、映射/数组/Date，未声明或不支持的字段原样保留；`GameTextCodec` 用旧 key `smallaitt` 还原响应的 `d` 字段。
- 新增 15 项测试，含旧 JS 参考编码向量、非对象/缺失 schema 保持、`G.ISign` 字段形状。完整游戏方案 93 项全部通过。
- `DecodeFrame` 只产生解码数据对象，不含网络发送、请求签名、登录或重试行为。

## 已知边界

- `MyGardenWorld.Game` 是适配器项目，尚无生产宿主、真实网络会话、控制台入口；没有发过任何真实游戏请求。
- 没有长期运行的进程、没有运行中服务；所有测试都是本地短进程单元测试。
