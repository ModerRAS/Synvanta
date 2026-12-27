# 开发分支与提交隔离规则

本规则适用于后续所有游戏脚本接入和引擎演进。核心目标：`main` 保持为可独立构建、验证的通用引擎基线；每个游戏使用自己的分支，该游戏内的脚本/功能都在这个游戏分支上演进；引擎改动与游戏脚本改动可以从历史中清楚分离并按需 cherry-pick。

## 1. 分支规则

- `main`：只保留通用引擎、共享测试/验收工具、示例 Fake 夹具和通用文档。默认不包含任何真实游戏脚本或游戏专属资源。
- **分支粒度是游戏，不是游戏里的功能或单个脚本。** 一个真实游戏使用一个独立分支，命名为 `game/<game-id>`。同一个游戏内的多个功能、多个脚本、策略、专属测试/资源/文档都放在该游戏的同一个分支上；不要为同一游戏的每个功能或子脚本另开分支，也不要使用 `game/<game-id>/<feature>` 之类的子分支。不同游戏不得共用同一游戏分支；同一分支不得混放多个游戏的脚本。
- 游戏分支从 `main` 或已确认的引擎基线创建；分支内可以继续合入/挑选后续的通用引擎修复。按需创建，不为尚未开始的脚本预建空分支。
- 不把 `game/<game-id>` 整支 merge 到 `main` 来夹带引擎改动，因为那会把游戏脚本一并带入；只挑选下文的“引擎 commit”。

## 2. 什么算引擎，什么算游戏脚本

| 类别 | 典型内容 | 归属 |
| --- | --- | --- |
| 引擎 / 通用层 | Contracts 协议、Core 状态机/决策/恢复/调度/Replay、Persistence、Runtime、Host、跨游戏通用适配基础、通用验证/安全守卫、共享测试基础设施与通用架构文档 | `main` 与游戏分支；必须在独立引擎 commit 中提交 |
| 游戏脚本 / 游戏专属层 | 某游戏的识别/状态映射规则、Normalizer 的专属字段、适配器协议细节、脚本/策略、专属行动与验证规则、游戏常量/资源/配置、对应专属测试与文档 | 仅 `game/<game-id>` 分支；必须在独立游戏 commit 中提交 |
| 虚构 Fake 夹具 | 现有 `Synvanta.Automation.FakeAdapter`、`Synvanta.Automation.Simulation` 及其验收测试/文档 | 属于引擎的演示与回归夹具，继续在 `main`；不得把真实游戏代码塞进这些项目冒充引擎 |

判断标准是“这项改动是否对所有游戏仍成立”。只有某游戏需要的名称、字段、规则、协议兼容代码、策略或资源都属于游戏专属层。

## 3. 提交拆分规则（强制）

1. **先分类，再暂存，再提交。** 同一工作区同时有引擎和脚本修改时，用分文件或 `git add -p` 分开暂存；禁止一次 `git add -A` 把两类改动合成一个 commit。
2. **一个 commit 只属于一类。**
   - 引擎 commit：只含通用引擎生产代码、引擎测试、共享工具和通用文档；不引用任何不存在的游戏专属类型/资源。
   - 游戏 commit：只含一个 `game/<game-id>` 的脚本、专属测试/资源/文档。可以依赖此前已经落地或同分支上先提交的引擎 commit，但不能夹带新的通用引擎实现。
3. **依赖顺序必须能落地。** 游戏脚本需要新引擎能力时，先做引擎 commit（通用接口、实现和引擎侧测试），再做使用它的游戏 commit。cherry-pick 引擎 commit 到 `main` 后，`main` 必须能独立构建并通过引擎测试，不能等游戏 commit 补齐必需代码。
4. **共用文件也要拆。** 若宿主/DI 等共享文件既要做引擎扩展又要注册某游戏脚本：引擎 commit 先提供通用扩展点或兼容的基础改动，游戏 commit 再做该游戏注册；不要用混合 commit。若无法清晰拆分，先调整边界，不要妥协提交历史。
5. 同一个游戏分支内可以按功能或子脚本拆多个游戏 commit，但它们仍在同一条按游戏划分的分支上，不是拆成多个分支；不要把不相关脚本重构与引擎修复混在一起。引擎测试与游戏专属测试随各自的代码提交，不混入对方 commit。
6. 新提交推荐用 scope 明示类别，方便筛选和审核：
   - 引擎：`feat(engine): ...`、`fix(engine): ...`、`test(engine): ...`、`docs(engine): ...`、`refactor(engine): ...`
   - 某游戏：`feat(game/<game-id>): ...`、`fix(game/<game-id>): ...`、`test(game/<game-id>): ...` 等。
   这条命名约定只约束新提交，不改写既有历史。分类以实际 diff 为准，不能只靠提交标题。

## 4. Cherry-pick 到 main 的流程

只 cherry-pick **自包含的引擎 commit**；游戏 commit 默认不进入 `main`。

```powershell
git switch main
git pull --ff-only
git show --stat <engine-sha>        # 再确认只含引擎/通用共享改动
git cherry-pick -x <engine-sha>     # 多个有依赖的提交按依赖顺序挑选；-x 记录来源
dotnet build Synvanta.Automation.slnx -c Release --no-incremental
dotnet test --solution Synvanta.Automation.slnx -c Release --no-build
git push origin main
```

- 多个引擎提交按依赖顺序逐个或成组 cherry-pick；若冲突，在独立集成分支或解析后继续，不 force-push `main`。
- 一个引擎 commit 若已被上游接受，再挑选同补丁可能为空或被 Git 跳过；用 `git log` / 测试结果确认，不把空挑选当新改动。
- 其他游戏分支需要相同引擎修复时，可以同样 cherry-pick 该引擎 commit；不要把不同游戏分支互相合并。
- 不因修引擎而把整个游戏分支并入 `main`；也不把脚本 commit cherry-pick 到 `main`，除非用户明确改变发布范围。

## 5. 每次提交前检查

1. `git status` 与 `git diff --cached --name-status`：确认暂存区没有同时出现引擎与游戏专属内容。
2. `git show --stat --oneline HEAD`：引擎提交是否自包含、是否误带脚本/资源/游戏测试。
3. 提交前执行受影响引擎 clean build 与相关测试；改动引擎公共行为时跑全量测试。游戏 commit 至少在对应游戏分支通过其专属验证，不把未验证的脚本描述为通过。
4. 需要回到 `main` 的只有引擎 commit；从提交拆分时起就让它具备被单独 cherry-pick 的条件。
