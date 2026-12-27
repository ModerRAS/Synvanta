# Synvanta 真实游戏接入指南（当前态）

> **重要现状**：Phase 5 只验收了通用引擎 + Fake 虚构夹具，当前 main **尚未接入任何真实游戏**。本文给出基于现有端口/源码的接入路径、边界与清单；明确标注“尚需引擎 commit”的部分不是已存在 API。不要声称当前有插件加载/动态发现/游戏切换参数。

先读 [architecture.md](architecture.md) 和 [implementation.md](implementation.md)，以及 [CONTRIBUTING.md](../CONTRIBUTING.md) / [AGENTS.md](../AGENTS.md) 的分支与提交规则。

## 1. 先认清当前可以复用什么、不能假设什么

- **可复用的跨游戏引擎**：ObservationPipeline、StateProjector 框架、DecisionPipeline、ActionStateMachine/Repository 约束、ActionDispatcher、VerificationCoordinator、RecoveryManager、SchedulerCore 调度语义、SQLite 持久化/迁移、Runtime 门禁与 worker、只读 Replay。
- **游戏必须自己提供的语义**：协议读取/派发、字段映射与 schema、动作目录/前置条件、策略、验证规则、游戏配置/资源。
- **不能直接当生产接入的默认值**：默认的 [HostApplication.Build](../src/Synvanta.Automation.Host/HostApplication.cs) 仍固定装配 FakeExternalSystem、FakeWorldSchema、FakeWorldNormalizer、FakeActionCatalog、FakeBalanceAtLeastEvaluator、FakeGameVerifier、FakeGameStrategy、PortfolioScoreProjector、FakeWorldConditionEvaluator 等 Fake 组件，默认 run 命令运行虚构演示。真实游戏必须使用不注册这些组件的 `HostApplication.BuildWithGame(args, configureGame)`（见 §5.2）。
- **没有的能力**：没有 --game 选择、插件目录、反射扫描/程序集动态加载、游戏配置 provider。`HostApplication.Build(args, configure)` 仍是默认 Fake 宿主，其 configure 只是进程内编译期的最后回调，不能移除已注册的 Fake，不等于插件框架；`BuildWithGame` 是进程内显式组合入口，也不做自动发现。
- **Fake 只作契约行为参考**：不要复用 SourceId "fake-game"、Schema "fake.world"、FakeConditionContracts、FakeActionContracts（如 BuyItem/GainExperience/fake.*）、Fake 常量或 PortfolioScoreProjector 语义；不要将真实游戏代码塞进 FakeAdapter/Simulation。

## 2. 分支、目录与提交归属

- 一个实际游戏一条 game/<game-id> 分支，从已确认 main/引擎基线创建；**同游戏内多个功能/多个脚本/策略/专属测试共用这一条分支**，不建 game/<id>/<feature>，不预建空分支。不同游戏分支不互合。
- 建议把游戏全部内容放 game/<game-id>/ 下（当前仓库尚无 game/ 目录，这是组织建议）：例如 game/<game-id>/src/... 游戏实现/组合宿主、game/<game-id>/tests/... 专属测试、game/<game-id>/docs/... 游戏文档/接入说明、game/<game-id>/resources/... 非敏感配置/样例。不要改 FakeAdapter/Simulation 放游戏代码。
- 引擎/游戏 commit 强制分离：通用端口/实现/测试/文档是一个 docs(engine)/feat(engine)/fix(engine)/test(engine) commit；某游戏实现/测试/文档是 feat(game/<game-id>): ... 等游戏 commit。先引擎自包含 commit，再游戏 commit；只对引擎 commit cherry-pick -x 到 main，脚本默认不进 main，不整支 merge，详见 CONTRIBUTING.md。
- 例如新增 csproj、解决方案条目、架构测试项目图支持等会碰共享工程文件：先单独引擎 commit 提供通用规则/扩展点，游戏 commit 才加该游戏项目/注册，不能在游戏 commit 改引擎测试来“放行”。

## 3. 游戏需要实现的端口

以下签名来自 [Contracts](../src/Synvanta.Automation.Contracts)；实现时直接读对应接口文件，不必从 Host 全部代码猜。

### 3.1 核心必接端口

| 端口（源码位置） | 必须实现的行为 | 常见错误 |
| --- | --- | --- |
| [IExternalSystemAdapter / IObservationSource / IActionExecutor](../src/Synvanta.Automation.Contracts/Adapters/IExternalSystemAdapter.cs) | IExternalSystemAdapter 本身只是 IObservationSource + IActionExecutor 的组合标记，无新成员。实现 PullChangesAsync(knownPosition, ct) → IReadOnlyList<RawObservationEnvelope>（无变化返回空）；FetchSnapshotAsync(ct) → 权威全量原始信封；DispatchAsync(request, ct) → DispatchReceipt。 | 只注册 IExternalSystemAdapter 不覆盖 Host 按 IObservationSource/IActionExecutor 的解析；忽略游标/取消；把 Accepted 当成功验证；超时当 NotExecuted 重试。Fake 的队列和忽略游标只是虚构实现，不是真实游戏协议规范。 |
| [IObservationNormalizer](../src/Synvanta.Automation.Contracts/Observation/ObservationContracts.cs) | SourceId Source { get; }、NormalizerRef Normalizer { get; }、Normalize(RawObservationEnvelope) → NormalizedObservation(Schema, ResultPosition, Updates, Normalizer)。输出 FullSnapshot / AbsoluteSet / RelativeDelta / EventUpdate 等声明式更新。 | 用 Fake 的 source/normalizer ref；未知来源/非法内容类型/损坏或不支持版本时不拒绝而猜值；返回与 schema 不一致的数据。Normalizer 应纯、可重复。Host 的管线以 SourceId 建索引，重复来源冲突。 |
| [IGameStateSchema](../src/Synvanta.Automation.Contracts/State/StateContracts.cs) | StateSchemaRef Schema { get; }；TryValidateSnapshot(GameState, out message)；TryValidateValue(StatePath, DomainValue, out message)；TryApplyDelta(path,current,operator,operand,out updated,out message)。 | 返回 true 却未验证；把普通校验失败依赖抛异常；忽略整数溢出/负值/未知路径；SchemaRef 与 normalizer 声明不一致。 |
| [IActionCatalog](../src/Synvanta.Automation.Contracts/Actions/ActionContracts.cs) | TryGet(ActionType, out ActionTypeDefinition)；TryValidateParameters(ActionType, DomainObject, out reason)；TryValidateExpectedEffects(ActionType, ExpectedEffects, out reason)。ActionTypeDefinition 包含动作类型、VerificationTimeout、AllowedInNormalMode。 | 继续使用 Fake 的 BuyItem/GainExperience 或目录；不验证参数/效果；超时语义随意。 |
| [IStrategy](../src/Synvanta.Automation.Contracts/Decisions/DecisionContracts.cs) | PolicyRef Policy { get; }；ProposeAsync(StrategyContext, ct) → IReadOnlyList<ActionProposal>。StrategyContext 给 Projection、Now、DeterministicSeed，另有可空 Trigger；没有合适动作返回空。 | 在策略里直接调外部 API/写仓储绕过门禁/槽位；用不一致/非本游戏 schema 投影猜测；结果依赖随机/time.now 而不可重放。 |
| [IActionVerifier](../src/Synvanta.Automation.Contracts/Verification/VerificationContracts.cs) | PolicyRef Policy { get; }；DeclareAffectedPaths(ActionRecord) → IReadOnlyList<StatePath>；IsRelevant(ActionRecord, Observation, StateProjection)；Evaluate(VerificationContext) → VerificationResult。结果必须给 Verdict（Confirmed/Failed/NeedMoreEvidence/Indeterminate）、ObservedEffects、Causality、Reasons、UnexpectedPaths、SupportingObservationIds、Proofs 等。 | 看到预期状态变了就 Confirmed；无证据/投影不一致/已截止仍硬确认；漏声明受影响路径；把游戏回执“Accepted”直接当 VerificationVerdict.Confirmed。 |

核心调用方式：

- PullChangesAsync 是轮询增量入口；FetchSnapshotAsync 用于恢复 R3 与调度刷新，必须是可独立建立权威一致基线的完整状态，不是伪造的“应该变化后状态”。
- DispatchAsync 返回 DispatchReceipt(Kind, ReasonCode, ResponseObservations)。Kind 仅 Accepted/NotExecuted/Ambiguous；请求含 ActionId、ActionType、Parameters、RequestSha256。ResponseObservations 附带可归属的原始回执/事件信封，引擎落 Inbox/观察后交验证器按证据判断。网络断开/超时通常属于 Ambiguous，除非协议能明确证明未执行。
- ObservationPipeline 负责摄取、持久化、投影与提交后通知；不要自行写 SQLite 业务表或调用 VerificationCoordinator 特判。
- StateProjector 将拒绝/隔离的投影显式标不一致；策略、调度器和验证器都要尊重该状态。

### 3.2 按游戏需要实现的可选/扩展端口

| 端口 | 所需成员与用途 | 说明 |
| --- | --- | --- |
| [IPreconditionEvaluator](../src/Synvanta.Automation.Contracts/Actions/ActionContracts.cs) | DomainContractRef Contract { get; }；Evaluate(DomainObject arguments, StateProjection) → PreconditionEvaluation(Status, Code, Detail)。 | 声明动作前置条件 contract 的评估器；返回 Satisfied/Unsatisfied/Unknown。以 DomainContractRef 索引，不要用 Fake 的 contract 引用。 |
| [ITriggerConditionEvaluator](../src/Synvanta.Automation.Contracts/Scheduling/SchedulingContracts.cs) | DomainContractRef Contract { get; }；ConditionTruth Evaluate(DomainObject arguments, StateProjection)。 | ConditionWatch 条件 contract 的纯评估器；不用该调度类型可不实现；未注册对应 contract 时 AddAsync 会拒绝。 |
| [IDerivedStateProjector](../src/Synvanta.Automation.Contracts/State/StateContracts.cs) | string ProjectorId { get; }、int ProjectorVersion { get; }、DerivedState Project(GameState)。 | 可选派生值（通用状态投影可带 DerivedState）；Host 默认仍注册虚构 PortfolioScoreProjector，生产组合必须移除或换成真实派生投影/明确不需要，不能让虚构分混入真实投影。 |
| [IObservationCommittedHandler](../src/Synvanta.Automation.Contracts/Observation/ObservationContracts.cs) | ValueTask OnObservationCommittedAsync(IngestResult, ct)。 | 引擎用来在观察提交后触发 VerificationCoordinator（Host 已注册）；通常不是游戏端口，不要接管协调器。若确需通用审计扩展，应通过引擎设计的组合扩展点并单独测试。 |

### 3.3 引擎职责，不要为了“接游戏”重写

IUnitOfWork/各仓储、ObservationPipeline、DecisionPipeline、ActionDispatcher、VerificationCoordinator、IScheduler/RecoveryManager、只读 IReplayDataSource 的实现属于引擎通用语义。游戏不应替换 SQLite 持久化或这些协调器来绕过门禁/槽位/约束。只有确认是跨游戏通用的能力缺口时，才在独立引擎 commit 修改 Contracts/Core/引擎测试，由游戏 commit 使用；游戏状态本身用 DomainValue/GameState 表示，通常不需要为每个游戏改 SQLite schema。

## 4. Fake 参考实现怎么用（以及不要复制什么）

| 关注点 | 参考位置 | 只学行为，不复制业务 |
| --- | --- | --- |
| 原始信封/全量快照/事件、回执三种形状 | src/Synvanta.Automation.FakeAdapter/FakeExternalSystem.cs、FakeWirePayloads.cs | Fake 是内存队列、忽略 knownPosition、支持故障注入；真实协议游标/重试/取消须自行严谨实现，不能照搬内存重启状态。 |
| 协议数据 → 声明式更新 | src/Synvanta.Automation.Simulation/FakeWorldNormalizer.cs | 展示来源匹配、内容类型/JSON 失败抛 NormalizationException；真实字段/版本/标识不同。 |
| schema/读取/派生 | FakeWorldSchema.cs、FakeWorldStateReader.cs、FakeWorldNames.cs、PortfolioScoreProjector.cs | fake.world/fake-game/AccountBalance/ItemCount/PlayerLevel/虚构分值全部仅用于演示，真实游戏不得复用或留在生产组合。 |
| 动作目录/参数/前置条件 | FakeActionCatalog.cs、FakeBalanceAtLeastEvaluator.cs、FakeActionProposalFactory.cs | 仅展示 TryGet/TryValidate/结构化 PreconditionEvaluation；真实动作集合/超时/契约独立。 |
| 策略与调度触发 | FakeGameStrategy.cs、FakeWorldConditionEvaluator.cs | 策略纯读投影、无提案返回空；TriggerInfo 只是触发上下文，不代表固定业务。 |
| 验证证明/意外路径/截止 | FakeGameVerifier.cs + VerificationCoordinatorTests 等测试 | 展示权威成功/拒绝证据、NeedMoreEvidence/Indeterminate 和硬守卫；真实游戏必须根据自身权威事件/回执建立因果证明，不能仅看数值变了。 |

Fake 项目属于 main 的引擎夹具（CONTRIBUTING.md），不得在其中添加真实游戏专属代码、测试或资源。真实游戏程序和测试放在 game/<game-id>/ 并由游戏 commit 维护。

## 5. 装配现状与推荐落地方式

### 5.1 当前 Host 的真实行为

HostApplication.Build(args, configure) 顺序：Host.CreateApplicationBuilder + 配置/CLI 映射 → ConfigureRuntime（选项/DB/UoW/worker/runtime）→ ConfigureEngineServices（只注册通用引擎服务）+ ConfigureFakeGameIntegration（Fake 端口、schema、normalizer、动作目录/验证/策略与派生投影）→ configure?.Invoke(builder) → 校验/构建 Host → 取独占租约 → EnsureCreated → 返回 IHost。默认 Program/HostCli run 使用固定 Fake 装配，没有选择游戏的参数。

因此：

- configure 回调是现有的最后注入点；单实例端口“最后注册胜出”只是 DI 机制，Fake 描述符并未消失；多实例端口（IObservationNormalizer、IPreconditionEvaluator、ITriggerConditionEvaluator 等）会把所有注册组成集合，Fake 可能残留/冲突；PortfolioScoreProjector 等默认派生行为也会继续生效。
- 不要只在 configure 中 Add 真实 IStrategy 就宣称接入完成；不要假定默认 run 会为某游戏自动切换。

### 5.2 已提供：无 Fake 的通用生产组合入口 BuildWithGame

**已实现（引擎提交，main 可独立 cherry-pick）**：`HostApplication.BuildWithGame(string[] args, Action<HostApplicationBuilder> configureGame)` 先调用 ConfigureRuntime 与 ConfigureEngineServices，再调用显式传入的 configureGame(builder)，最后校验选项、构建 Host、获取独占租约并确保数据库结构。默认 Fake 步骤完全不执行；没有 --game 选择或自动发现。

- 引擎先注册且不让游戏覆盖的通用服务：StateProjector、ObservationPipeline、DecisionPipeline、ActionDispatcher、VerificationCoordinator、SchedulerCore、RecoveryManager 及它们的公开端口。
- 游戏回调必须自己绑定游戏配置，并注册玩法所需的 `IObservationSource`、`IActionExecutor`、`IGameStateSchema`、`IObservationNormalizer`、`IActionCatalog`、`IPreconditionEvaluator`、`IActionVerifier`、`IStrategy`。`IDerivedStateProjector` 与 `ITriggerConditionEvaluator` 是可选集合，没注册时不会被 Fake 顶替。
- 缺少必需端口、游戏回调抛错或选项非法时，启动失败并释放宿主租约；不会回退到 Fake。组合回归在 `tests/Synvanta.Automation.Integration.Tests/GameCompositionTests.cs`：只注册游戏端口的宿主可构建/启停，且容器中没有 Fake 的派生投影与条件评估器。
- 默认的 `HostApplication.Build(args, configure)` 与 `Program/HostCli` 行为仍保留为 Fake 演示，`configure` 不能用于干净的正式游戏组合。

接入按以下顺序进行：

1. 游戏分支从 main 取到该引擎提交并确认引擎测试通过。
2. **项目图规则已提供（引擎提交）**：ProjectGraphTests 通用地接受 `game/<game-id>/src/<project>/<project>.csproj` 与 `game/<game-id>/tests/<project>/<project>.csproj`；游戏项目只能引用 Contracts、Host 和同游戏项目，引擎/Fake/测试项目不得引用游戏项目；游戏项目必须列入 `game/<game-id>/` 下的 `.slnx`，不能进入根引擎解决方案；游戏源码项目目前不允许 PackageReference，游戏测试只允许 `xunit.v3`。ActionBoundaryTests 仍以 FakeGameStrategy 为唯一样本；游戏纯策略的只读边界要在游戏自己测试中验证，不改引擎测试。
3. **游戏 commit**：在 game/<game-id>/ 新建游戏实现项目（纯规则优先只依赖 Contracts；宿主/适配器若需 Host/DI 则是组合侧依赖），用编译期显式引用的可执行宿主调用 BuildWithGame 并注册自己的实现。真实配置单独绑定、密钥不落库不进 Git/Wiki；运行输出明确是哪一个 game profile，不默默回退 Fake。
4. **游戏验证与文档 commit**：实现端口/场景测试与最小运行说明；只含该游戏。通用文档只写接入方法/已实现通用能力；游戏专属协议/字段/脚本写游戏自己的 docs。

### 5.3 组合实现验收最低要求

- 解析 IObservationSource、IActionExecutor、IGameStateSchema、IActionCatalog、IActionVerifier、IStrategy 等全部为目标游戏实现；所有多实例集合只包含所需真实 normalizer/evaluator/projector/condition evaluator，不残留 Fake 的 source/schema/action/contract ID 或 PortfolioScoreProjector。
- 不改变引擎 R0–R7、单槽串行、DispatchIntent 一次派发、验证硬守卫、只读 Replay 的任何语义；不需要也不应新建游戏专用 DB 表或放宽 0004 CHECK。
- 新游戏宿主/适配器异常不会让默认 Fake 装配假装成功；启动日志/健康信息明确模式/配置，秘密不写日志或数据库 raw payload 之外明文凭证（最好从一开始就不把凭证入信封）。

## 6. 配置、持久化与运行注意

- 通用 CLI/配置映射：--instance-name、--run-for、--health-interval、--shutdown-timeout、--database、--poll-interval、--action-interval、--strategy-interval、--recovery-interval、--scheduler-interval（HostApplication.cs）。选项段 Runtime/Persistence/ObservationPolling/Actions/Recovery/Scheduler 已校验；默认 poll 1s、action maintenance/strategy 1s、recovery retry 1s。真实游戏速度/超时策略按游戏验证，不用测试专用极短间隔充当生产 SLA。
- 游戏专属配置属于游戏项目/游戏 commit：在游戏组合里绑定到自己 section/选项类型或注入常量；若确需引擎通用选项，先单独引擎 commit。不要把某游戏字段加到 RuntimeOptions 或 FakeOptions。
- 内核 SQLite schema 已足够保存通用状态/观察/行动/证据/调度/审计：真实游戏字段通过 DomainObject/GameState JSON 表达，不需要每游戏改数据库。若确需通用存储能力，先设计版本化前向迁移、旧库升级、CHECK/FK/触发器/回放/测试，属于独立引擎 commit。
- 原始 payload/参数/原因等可能进库、日志与 Replay；不存密码/token/私密密钥。真实协议认证材料由游戏侧安全配置/环境提供，不入仓库、文档、测试夹具或 issue。
- Host 当前没有生产 deployment/打包能力；游戏分支若新增独立宿主 exe，先以引擎已测试组合入口为准并补游戏启动/关闭/租约测试。

## 7. 真实游戏接入测试清单（游戏分支必须按风险编写并实际执行）

### 7.1 纯端口单测（不碰真实账号）

- [ ] Adapter：PullChanges 正确使用游标、空增量、取消传播、重连后快照；Dispatch 对 Accepted/NotExecuted/Ambiguous 的分类由协议明确证据决定；不存在“超时即确定未执行”的错误假设。
- [ ] Normalizer：代表样本与损坏/未知来源/非法 content-type/不支持版本；输出 schema/position/updates 与预期一致；异常属于 NormalizationException/约定失败路径，不猜值。
- [ ] Schema：非法快照/非法值/未知路径/delta 溢出或负值被拒并给 message；合法快照与正反 delta 正确；契约版本明确。
- [ ] Catalog/前置条件：未知动作、非法参数、非法 expected effects、Satisfied/Unsatisfied/Unknown 的确定性结果。
- [ ] Strategy：不一致/错误 schema 投影不提议；同一 Projection/Now/Seed/Trigger 得到同一提案；不同触发/状态按规则变化；纯无外部调用。
- [ ] Verifier：权威成功/拒绝、仅数值巧合变化不确认、证据不足/未知、超时截止、意外路径、有解释奖励/over-delivery、投影不一致不硬确认；覆盖 Invariant/守卫测试。

### 7.2 游戏分支集成/恢复/运行验收

- [ ] 用测试专用假/回放游戏协议（或官方允许的沙箱）跑完整接入：新库启动 → 恢复 Ready（无旧数据时仍安全）→ 观察投影 → 提案经门禁 → 单次派发 → 回执 Inbox → 权威观察验证 → 终态释放；确认无 Fake 服务解析/残留。
- [ ] 验证并发唤醒/重复轮询/重复回执不重复派发；响应丢失/超时/Ambiguous 后 killed/restart 不重发，靠后续证据收敛；不把测试崩溃注入代码放生产。
- [ ] 规则条件触发/固定间隔/OneShot 仅用该游戏策略/评估器覆盖，不依赖 fake.* contract；若不需要某些调度类型要显式测试不误触发。
- [ ] 真实库副本只读 Replay 或游戏测试库跑 Replay：readOnly、0 mismatch、无 Error finding；若游戏专属 verifier 无法审计历史记录，在游戏文档明确边界。
- [ ] 游戏项目可独立 clean build；引擎 main 仍可 clean build + 全量引擎测试（证明主分支没被游戏引用污染）；按 CONTRIBUTING 只提交 game/<id> 游戏 commit，不夹引擎实现；所需引擎 commit 已独立在 main 并有测试证据。
- [ ] 交付真实测试命令/结果和已知限制，不能把 Fake 170 项通过当作真实游戏已验收；未运行真实游戏时如实说明验证到了哪层/使用何种沙箱或回放。

## 8. 最小落地顺序（建议照此做）

1. **确认当前基线/创建分支**：记录 main SHA → git switch -c game/<game-id>（若已存在则切回，不预建空分支）；读本文/架构/实现，只按需深入相关 Contracts/Core 测试。
2. **列端口实现清单**：adapter、schema、normalizer、catalog、strategy、verifier，必选先全；precondition/condition/derived 按游戏真实需要。避免先写通用 hooks 再倒塞进引擎。
3. **先引擎缺口（如有）**：生产组合/Fake 分离、项目图支持、通用接口能力等 → 测试 → 独立引擎 commit（main 基线自包含）→ cherry-pick -x 到游戏分支。
4. **游戏代码按层实现并提交**：适配器/连接/配置 → schema/normalizer → catalog/preconditions/strategy → verifier → host composition → tests/docs；可拆多个游戏 commit，全部只属该 game/<game-id> 分支，不夹引擎实现。
5. **从纯规则到端到端**逐层验证，再考虑受控真实环境；定时/自动持续运行前先验证单次闭环、崩溃恢复与可取消/停止。
6. **交付**：游戏分支 commit 列表、实际测试命令/结果、已知限制、接入的引擎 SHA；不自行将脚本 commit 推向 main，不整支 merge，后续引擎修复 cherry-pick 回来。

## 9. 常见反例（发现即停）

- 把真实游戏类/常量/资源加进 Synvanta.Automation.FakeAdapter、Simulation、Core、Runtime、Host 的 main 装配；或在一份 commit 同时提交引擎新 hook 与游戏注册。
- 在游戏分支为同一游戏再开 feature 子分支，或把多个游戏脚本塞进一条分支 —— 分支只按游戏拆，分支内部用多个游戏 commit 组织功能。
- 把 FakeWorldSchema/FakeActionCatalog/FakeGameVerifier/FakeGameStrategy 的 ID、规则或派生分直接带进真实策略/生产配置。
- 未清理 Fake 多实例注册/派生投影就启动，看到日志 Ready 就认为接入完成；默认仍跑假世界。
- 用 Accepted 回执/数值变化硬判成功、失败/超时自动重派发、为了过测试删数据库 CHECK/CAS/验证硬守卫。
- 声称“现在可以放个 DLL/加 --game 插件”，或把本次文档当真实游戏已接入/已验收证据。
