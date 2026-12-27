# AGENTS.md · Synvanta 编码代理与维护者须知

本文件是自动化编码代理及维护者在 Synvanta 仓库工作的强制约束。开始改动前先按 [docs/README.md](docs/README.md) 的阅读地图读当前态文档：本文件、[README.md](README.md)、[架构图与组件边界](docs/architecture.md)、[实现思路与不变量](docs/implementation.md)；涉及真实游戏接入必须读 [接入指南](docs/integration-guide.md)，再做暂存/提交/cherry-pick 时读 [CONTRIBUTING.md](CONTRIBUTING.md)。**不要每个 agent 都从零通读整个代码库**：先读当前态文档，再按任务查相关源码、契约与测试；需要行为依据时仍必须打开相关文件核实，不能只凭文档猜测。更完整的分类例子与流程以 CONTRIBUTING.md 为准。

## 项目与验证

- Synvanta 是 C#/.NET 10 单进程自动化运行时内核，目前只接入虚构 Fake 世界，未接入真实游戏。
- Release 构建：`dotnet build Synvanta.Automation.slnx -c Release --no-incremental --nologo -v:q`。
- 全量测试：`dotnet test --solution Synvanta.Automation.slnx -c Release --no-build -v:q`。
- 提交前至少验证受影响的引擎 clean build 与相关测试；改动引擎公共行为时跑全量测试。未实际运行的验证不得写成通过。
- 不提交 `.db`、临时报告、`artifacts/`、`bin/`、`obj/` 或密钥/凭证。

## 分支规则

- `main` 只保留通用引擎、共享测试/验收工具、FakeAdapter/Simulation 虚构验收夹具和通用文档；不混入真实游戏专属脚本或资源。
- **分支按游戏拆，不按游戏内功能或子脚本拆。** 每个游戏使用一个独立的 `game/<game-id>` 分支；该游戏的多个功能、多个脚本、策略、专属测试、资源和文档都提交在这同一个游戏分支上。不要为同一游戏内的某个功能或单个脚本另建分支（例如不要建 `game/<game-id>/<feature>` 或为同一游戏开多个 `game/<game-id>-*` 分支）。不同游戏不得共用分支，也不把多个游戏混在同一分支。按需创建，不预建空分支。
- 游戏分支从 `main` 或已确认的引擎基线创建，可将通用引擎 commit cherry-pick 到该游戏分支。不把不同游戏分支互相合并。
- 不把整个 `game/<game-id>` 分支直接 merge 到 `main`，否则会把游戏脚本一起带入。

## Commit 要求（强制）

1. **先分类、再暂存、再提交。** 工作区同时存在引擎和游戏脚本改动时，按文件或用 `git add -p` 分开暂存；禁止用一次 `git add -A` 把两类改动合成一个 commit。
2. **一个 commit 只能属于一类。**
   - **引擎 commit**：只含跨游戏通用生产代码（Contracts/Core/Persistence/Runtime/Host/通用适配基础/安全守卫）、引擎测试、共享验收工具和通用文档。必须自包含，在 `main` 上可独立 clean build 并通过引擎测试；不得引用只存在于游戏分支的类型、脚本或资源。
   - **游戏 commit**：只含某一个 `game/<game-id>` 的脚本、策略、游戏专属映射/动作/验证规则、常量/资源/配置、对应专属测试和文档。可以依赖先前的引擎 commit，但不能夹带新的通用引擎实现。一个游戏分支可以按功能或子脚本拆多个游戏 commit，这些 commit 仍属于同一个按游戏划分的分支，不是拆成多个分支；任何游戏 commit 都不得混入其他游戏。
   - **FakeAdapter / Simulation** 是引擎演示与回归夹具，属于引擎；不得把真实游戏专属代码塞入其中冒充通用引擎。
3. **依赖顺序：先引擎，后游戏。** 脚本需要新能力时，先提交通用接口/实现及引擎侧测试，再提交使用它的游戏脚本。把引擎 commit cherry-pick 到 `main` 后，`main` 不得依赖游戏 commit 才能编译或通过引擎测试。
4. **共用文件也拆。** Host/DI 等共享文件同时需要引擎扩展和某游戏注册时，引擎 commit 先提交通用扩展点或兼容改动，游戏 commit 再单独注册该游戏；不要提交混合 commit。
5. **测试和文档随归属拆分。** 引擎测试/通用文档进引擎 commit；某游戏专属测试/文档进该游戏 commit。提交标题推荐用 `feat(engine): ...`、`fix(engine): ...`、`test(engine): ...`、`docs(engine): ...`，游戏使用 `feat(game/<game-id>): ...` 等 scope；分类以实际 diff 为准，不能只改标题。
6. **只 cherry-pick 自包含的引擎 commit 到 `main`**：先 `git show --stat <sha>` 确认内容，再用 `git cherry-pick -x <sha>` 保留来源，并执行构建/测试。游戏脚本 commit 默认不进 `main`，除非用户明确改变发布范围。不 force-push `main`，不改写既有历史。
7. **提交前核对**：`git status`、`git diff --cached --name-status`、`git show --stat --oneline HEAD`，确认暂存区和提交都只含一种类别、引擎提交自包含且误带脚本/资源/游戏测试的情况不存在。

## 文档同步（强制）

- docs/architecture.md、docs/implementation.md、docs/integration-guide.md 与 docs/README.md 是当前态文档；docs/phase-0 到 phase-5 是历史阶段快照，发生冲突时以当前源码、契约/测试和当前态文档为准，不能把过期阶段规划当已实现能力。
- 改变了公开端口/状态机/持久化迁移/恢复/调度/Replay/宿主组合/接入流程，必须同步修改对应当前态文档、阅读地图或 AGENTS.md 的适用章节，并补/跑测试；文档更新属于对应归属的同一个引擎或游戏 commit，不能只改代码不改文档，也不能留给下一个人重新全库摸索。
- 根级通用文档随 docs(engine) 提交到 main；游戏专属协议/字段/脚本文档随该游戏 commit 留在 game/<game-id> 分支。不要在通用引擎文档或 Fake 夹具中写死某真实游戏。

## 阶段交付

- 用户要求阶段交付时，提供源码、测试、接口/架构文档、已知问题、未完成项、实际测试结果与 Git 提交；每个阶段结束停下汇报并等待审核。
- 当前停在 Phase 5 最终审核；未经用户批准，不自行接入真实游戏或开启后续阶段。
