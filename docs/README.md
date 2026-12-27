# Synvanta 文档入口与阅读地图

> 面向后续编码代理、维护者和接入某款真实游戏的开发者。**先读当前态文档，再按任务读相关源码/阶段记录，不需要每个 agent 从零通读整个仓库。** 当前实现基线：Phase 5 验收通过并等待最终审核；仅 Fake 世界，不含真实游戏接入。

## 1. 当前态文档（优先阅读）

| 文档 | 回答什么 | 什么时候读 |
| --- | --- | --- |
| [AGENTS.md](../AGENTS.md) | 代理工作约束、分支/commit 拆分、交付要求 | 任何任务开始前 |
| [README.md](../README.md) | 项目目标、快速开始、当前阶段、验证命令 | 任何任务开始前 |
| [架构图与组件边界](architecture.md) | 进程/组件图、项目依赖、主流程、状态机、恢复/调度/Replay 总览 | 改引擎或接入前 |
| [实现思路与不变量](implementation.md) | 为什么这样分层、数据如何流动、耐久/幂等/证据/失败关闭如何实现 | 修改行为、排查一致性、设计新游戏适配 |
| [真实游戏接入指南](integration-guide.md) | 需要实现哪些端口、Fake 如何作参考、Host 装配现状与拆分方式、测试/验收清单 | 开始任何 game/<game-id> 分支前 |
| [CONTRIBUTING.md](../CONTRIBUTING.md) | 分支粒度、引擎/游戏 commit 拆分、cherry-pick 流程 | 任何暂存/提交/cherry-pick 前 |

三份根级当前态文档（architecture / implementation / integration-guide）描述的是**当前代码真实能力**，不是尚未实现的插件系统。接入方法如依赖未来引擎改动，会明确标注“尚需引擎 commit/尚未实现”。

## 2. 按任务阅读

- **改通用引擎**：AGENTS → README → architecture → implementation → 对应模块源码/测试；涉及恢复、调度、Replay 时再读 Phase 4/5 设计。改公共行为后跑全量测试。
- **开始真实游戏脚本**：AGENTS → CONTRIBUTING → architecture → implementation → integration-guide → 表中与你要实现的端口对应的 Contracts/Fake 参考实现；不需要先读历史每个阶段的全部报告。
- **排查恢复/调度/Replay**：[Phase 4 设计](phase-4/design.md) 与 [Phase 5 修复/验收设计](phase-5/design.md) 补充根文档的细节；源码和回归测试是最终依据。
- **看某阶段交付与实测证据**：下方阶段快照。它们是历史记录，不应覆盖当前态事实。

## 3. 源码速查（按职责，不必全库通读）

- 端口/值对象：[src/Synvanta.Automation.Contracts](../src/Synvanta.Automation.Contracts)（按领域子目录）。
- 纯引擎逻辑：[src/Synvanta.Automation.Core](../src/Synvanta.Automation.Core)（Observation、State、Decisions、Actions、Verification、Recovery、Scheduling、Replay）。
- SQLite 实现与迁移：[src/Synvanta.Automation.Persistence.Sqlite](../src/Synvanta.Automation.Persistence.Sqlite)。
- 后台服务/门禁/装配扩展：[src/Synvanta.Automation.Runtime](../src/Synvanta.Automation.Runtime)。
- 默认可运行宿主与 CLI：[src/Synvanta.Automation.Host](../src/Synvanta.Automation.Host)。
- Fake 接入参考（只属于引擎验收夹具）：[FakeAdapter](../src/Synvanta.Automation.FakeAdapter)、[Simulation](../src/Synvanta.Automation.Simulation)。
- 测试和真实崩溃宿主：[tests](../tests)。

## 4. 文档同步责任（与代码同一引擎 commit）

| 如果改了…… | 必须同步 |
| --- | --- |
| 公开端口、状态机、持久化 schema/迁移、恢复阶段、调度/重试语义、Replay 语义 | architecture 和/或 implementation 的对应章节；相关测试；必要时修订旧阶段文档中的“已被后续修订”标注 |
| 接入端口、DI/Host 组合、游戏注册流程 | integration-guide；必要时 architecture 的组件图 |
| 阅读顺序或代理约束 | AGENTS.md / 本页 |
| 仅某游戏专属字段、脚本、资源、测试 | 该 game/<game-id> 分支自己的专属文档；不要写进通用引擎入口冒充跨游戏规则 |

文档改动属于通用引擎 docs(engine) commit；游戏专属文档属于游戏 commit。发现文档与当前源码不一致时，先确认源码/测试事实，在同一改动中修正当前态文档，并在交付中说明；不要静默保留过期描述或把历史阶段报告改写成另一段历史。

## 5. 历史阶段快照与最终验收

1. [Phase 0 · 架构设计评审包](phase-0/README.md)
2. [Phase 1 · 工程骨架阶段报告](phase-1/README.md) / [Runtime 架构与接口](phase-1/runtime-design.md)
3. [Phase 2 · 状态基础设施阶段报告](phase-2/README.md) / [设计与接口](phase-2/design.md)
4. [Phase 3 · 行动执行与验证阶段报告](phase-3/README.md) / [设计与接口](phase-3/design.md)
5. [Phase 4 · 崩溃恢复、只读 Replay 与持久化调度阶段报告](phase-4/README.md) / [设计与接口](phase-4/design.md)
6. [Phase 5 · 系统验收、长稳与压力测试最终报告](phase-5/README.md) / [验收与缺陷修复设计](phase-5/design.md)

当前停在 Phase 5 最终审核。后续游戏分支的开发规范从 [CONTRIBUTING.md](../CONTRIBUTING.md) 开始；不要因为预读历史阶段而默认这些阶段规划已全部实现。
