# 等级布防：玩法要求与限制

> 状态：部分实现（无状态 decimal 阈值/设置/动作前判定、follow 安全阀纯分类及 follow 不可变纯状态转移/锁存/显式重布防已落地；持久存储/重载/版本、受信观察、protect 模式 practical ceiling 与完整联合状态机、估算/结算、Game/Host 接入或实机均未实现；未接入任何领取动作）。

> 只读基线：旧仓库 `xjskp-sync-multi`（只读研究副本），`main`，提交 `7766d68`；核对到旧代码版本 541.0.24。本文不运行旧程序、不访问游戏、不实现 C#。旧文档与旧测试只作线索，规则优先取自列出的源码。

## 1 玩法是什么

等级布防是**收益前的经验保护闸**，不是游戏玩法本身。玩家离升级越近，越不愿被高经验收益推过保护线；布防记住一个「不许被自动动作越过」的等级上界（ceiling），并拦截预测会越界的经验收益动作。它保护的是玩家的可控升级节奏，不是防封号保证。

- 【旧行为】默认 `protect` 模式、默认阈值 `0.5%`：以当前等级升级所需经验为分母，预留最后 0.5%（向上取整），任何可产生经验且预测上界触线的动作在发送前被阻止。
- 【旧行为】`follow` 是放宽档：仍记录等级上界，但阈值强制为 0，正常升级会跟进上界；异常跳级、异常经验增量、等级与经验矛盾会触发熔断并保持阻断。
- 经验结算是与布防配合的**估算与对账层**：先估计动作最大可能经验，再与当前等级账户经验比较；未知时失败关闭，而不是当作 0。

## 2 自动化范围与非目标

范围内：观察权威同步中的等级/经验、维护并持久化布防状态、估算各经验接口的最大收益、在动作发送前判定是否允许、对已发动作进行不确定/冲突结算并保留保护上界、人工重新布防。

非目标：不决定升哪一级最划算、不替玩家消费道具或补经验、不修改游戏经验表、不把 `follow` 当无限额开关、不将估算当服务端真实到账证明。

【新实现要求】纯 C# 侧先实现可回放的状态机、估算器和只读验收；**默认关闭任何会写游戏状态的自动化动作**，包括领邮件、领任务奖励、收订单、领团队奖励、收获。布防默认参数可沿用旧值，但不能据此把旧写动作默认打开；旧仓库里真正开启自动写动作的默认值仍须按模块另行确认。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| EG-01 | 默认模式 `protect`；非法模式回退默认，不得默认进入放宽档 | 必须 | `work/experience-guard-common.mjs`（`EXPERIENCE_GUARD_MODES`、`DEFAULT_EXPERIENCE_GUARD_MODE`）、`work/automation-settings-defaults.mjs` |
| EG-02 | 默认阈值 `0.5%`；可配置百分比须为有限数、不小于 0、精确到 `0.01` 个百分点，非法值不生效 | 必须 | `work/experience-settlement-threshold.mjs`（`DEFAULT_EXPERIENCE_GUARD_THRESHOLD_PERCENT=0.5`、`isValidExperienceGuardThresholdPercent`） |
| EG-03 | 设本级所需经验为 R，预留量 T=`ceil(R × 百分比 ÷ 100)`，保护上限 L=`R − T`；仅当百分比大于 0、最大经验收益大于 0 且 `当前经验 + 最大收益 ≥ L` 时按保护线拦截 | 必须 | `work/experience-settlement-threshold.mjs`、`work/experience-settlement.mjs`（`calculateExperienceGuardThreshold`、`evaluateExperienceAction`） |
| EG-04 | R 非正或缺失不得计算保护线为可用；账户经验未知、所需经验未知/非正、估算未知或最大收益为负，一律阻断经验动作 | 必须 | `work/experience-settlement.mjs`（`account-experience-unknown`、`experience-estimate-unknown`） |
| EG-05 | `follow` 下阈值强制为 0，不受账户百分比设置影响；等级上界自动跟进只适用于权威观察，且须继续经过安全阀 | 必须 | `work/experience-settlement-threshold.mjs`（`resolveExperienceGuardThresholdPercent`）、`work/experience-guard-state-follow-mode.mjs` |
| EG-06 | 自动跟进安全阀：一次观察等级上涨达到默认 5 级、单次动作经验达到当前等级所需经验 × 默认 10、或等级已升但观察经验仍 ≥ 当前等级所需经验，任一命中即熔断 | 必须 | `work/experience-guard-state-machine.mjs`、`work/experience-guard-state-follow-mode.mjs` |
| EG-07 | 安全阀比较用 `≥`；等级跳跃以相邻权威观察差值计；增量优先读 `actualExpDelta`，兼容旧 `deduplicatedDelta`；两个安全阀参数默认 5/10，只接受有限数值且 ≥1 | 必须 | `work/experience-guard-common.mjs`、`work/experience-guard-state-follow-mode.mjs` |
| EG-08 | 自动跟进熔断后不得由后续正常观察自动解除，只能人工重新布防；重新布防必须显式确认 | 必须 | `work/experience-guard-state-follow-mode.mjs`、`work/experience-guard-state.mjs`（`confirmed === true`） |
| EG-09 | 熔断、状态无效、状态读取/保护失败必须阻断，不得按未布防放行；仅 `enabled=false` 明确停用时才返回未阻断 | 必须 | `work/experience-guard-state-machine.mjs`（`getDecision`）、`work/team-order-runner-paid-renew.mjs`（`readPaidRenewExperienceGuard`） |
| EG-10 | 不能把 `follow` 的阈值 0 或 `blocked=false` 当作所有动作放行；`protect` 阈值线之外仍有权威刷新失败、证据冲突、同等级经验回退和团队订单协议保护 | 必须 | `work/account-command-gateway.mjs`、`work/account-command-gateway-protocol.mjs`、`work/experience-guard-state.mjs` |
| EG-11 | 布防估算未覆盖的经验接口不得直接归为无经验；未知应阻断，若为高价值功能需补估算器后再启用 | 必须 | `work/experience-settlement.mjs`、`work/experience-settlement-iface.mjs` |
| EG-12 | 旧默认 `protect`/`0.5%`、`teamOrderPaidRenewProtectionEnabled=true` 是旧实现默认；新实现参数可对齐，但真实游戏写动作默认关闭 | 必须 | `work/automation-settings-defaults.mjs`、`work/automation-settings-normalize.mjs`；新项目约束 |

## 4 协议与数据

### 4.1 接口分类（估算入口）

- 直接经验：`gs.usrLand.harvest`、`gs.usrLand.harvestOneKey`、`gs.orderFlower.finishOrder`、`gs.orderFlower.finishSatinOrder`、`gs.orderFlower.finishDecorateOrder`、`gs.orderCustomer.finishOrder`、`gs.orderPalace.finishOrder`、`gs.orderTeam.recvRwd`。依据 `work/experience-settlement-iface.mjs`。
- 条件经验：`gs.taskMain.recv`、`gs.taskDly.recv`、`gs.taskDly.recvBox`、`gs.actCyclicNote.recvTaskRwd`、`gs.actCyclicStory.recvOrderRwd`、`gs.mail.pick`、`gs.mail.pickOneKey`。依据同上。
- 无直接经验：登录、`gs.usr.lazySync`、心跳、地块刷新/种植/浇水/免费加速、花艺制作等清单；只对明确列入且无经验的道具返 `known(0)`。`harvestOneKey` 虽为直接经验，却要求逐地块估算，单独返回 `harvest-one-key-requires-per-land`，不能凭一键收获估算 0。
- 团队订单 `takeOrder`、`takeStoredOrder`、`submitOrder`、`refreshOrder`、`storeOrder` 是状态机请求，不是经验结算点；只有 `recvRwd` 是直接经验接口。旧 `PENDING_EXPERIENCE_IFACES` 已空，是兼容导出，不应当成待结算通道。依据 `work/experience-settlement-iface.mjs`、`work/account-command-gateway-protocol.mjs`。
- 其余接口走 `unsupported-experience-interface` 的未知结果；不得用前缀猜测经验为 0。

### 4.2 结果与状态

估算结果至少含 `known`、`maxExp`、原因与来源；已知为 0 才可携带经验 0。判定至少含 `blocked`、`reason`、`currentExp`、`requiredExp`、`remainingExp`、`remainingToProtectionExp`、`maxExp`、`projectedExp` 及阈值三元组 `thresholdPercent`/`thresholdRemainingExp`/`protectionLimitExp`。依据 `work/experience-settlement-common.mjs`、`work/experience-settlement.mjs`、`work/experience-settlement-threshold.mjs`。

持久状态按档案区分，文件状态路径、重新布防路径、结算恢复路径分别解析；另见 `.initialized.json`、`.settlement-pending.json`。状态中需保留等级上界、是否熔断、熔断证据、自动跟进计数/最近记录、人工重新布防期望修订等。不得把运行档案 ID、UID、昵称、令牌写进文档样例；本文一律用占位符。依据 `work/experience-guard-state-machine.mjs`、`work/experience-guard-paths.mjs`、`work/experience-guard-state.mjs`。

### 4.3 经验结算 estimators（旧行为）

估算器的共同契约：能证明上界才返回 `known:true` 与 `maxExp`；缺失所需状态、配置或无法保守估算时返回 `unknown`，由上层阻断。`known:true` 不代表有直接经验，也不代表实机已核验。依据 `work/experience-settlement-estimators-*.mjs`、`work/experience-settlement-common.mjs`。

- **mail（邮件）**：`estimateMailPick` 按 `msId`（优先）或 `allId` 找目标邮件；服务端附件中道具 ID `2` 的正数量求和得 `serverExp`；同一 `tmpId` 的 `c_rwd` 邮件模板多行分组经验数量全部相加得 `configExp`；取两者最大值作为上界，来源分别记 `mail-items`、`c_rwd-mail-group`。列表不可用、ID 缺失、邮件找不到返回 unknown。依据 `work/experience-settlement-estimators-mail.mjs`、`work/mail-state.mjs`。
- **mail 的一键领取**：`estimateMailPickOneKey` 遍历可领邮件逐封取上界后求和；任一封无法估算则整体 unknown，不把未估部分当 0。旧注释明确本工程不实现一键领取，仅给契约保守上界。依据同上。
- **mail 的危险分支【新实现不得直接继承】**：单封估算在 `serverExp` 与 `configExp` 都为 0 时返回 `known(0)`，包括模板缺失或加载异常被吞掉的情况；这与同文件「本地包不能证否线上附件、必须估上界」的注释矛盾。新实现须把模板/附件证据缺失与确证无经验分开，不能复制该 0 放行。
- **order（居民订单）**：普通、缎带、装饰订单分别按接口定位；逐花需求取 `baseExp` 与花艺技能值，有技能时 `skillExp=max(round(baseExp×skillValue/(1+nobleAdd)),1)`，小计 `(baseExp+skillExp)×数量`，最终 `round(小计×(1+nobleAdd))`。缺订单、缺花需求返回 unknown；花配置缺失时按同色最高已知花经验或全表最高已知经验乘未知花系数（默认 `2`，环境变量 `RESIDENT_ORDER_UNKNOWN_FLOWER_EXP_FACTOR` 可覆盖为 ≥1）估上界，仍无上限则 unknown。依据 `work/experience-settlement-estimators-order.mjs`。
- **order（居民订单）的疑点【待实机确认】**：技能经验先除 `(1+nobleAdd)`，汇总又乘回 `(1+nobleAdd)`，对已知花两者抵消；未知花上界却不除而直接再乘贵族加成，可能偏保守或偏离真实发奖。不能仅凭旧公式声称精确。
- **order（顾客/宫廷）**：顾客订单要求贵族状态已知（未知返 `customer-order-noble-state-unknown`），按 `baseExp`、技能经验、数量、贵族加成 `round((baseExp+skillExp)×quantity×(1+nobleAdd))`；宫廷订单另核套装触发配置与有效状态，配置/证据缺失返 unknown，不能按 0。依据 `work/experience-settlement-estimators-order.mjs`。
- **task（收获）**：`estimateHarvest` 按地块定位花与等级，经验取精确花×等级、花基础、等级配置的回退；`minExp=round(baseExp×(1+花技能加成))`，`maxExp=ceil(minExp×(1+贵族加成))`。缺地块/花/等级/配置返 unknown；`harvestOneKey` 不适用整块单次估算。依据 `work/experience-settlement-estimators-task.mjs`。
- **task（团队订单奖励）**：`estimateTeamOrderReward` 从当前团队订单、配置基数、订单倍率与待领奖励估算；`total=round(round((baseExp+pendingExp)×(1+nobleAdd))×magnification÷100)`。缺订单/编号/配置基数或倍率返 unknown。依据同上；它是估算器，不改变团队 `recvRwd` 的协议保护。
- **task（任务与活动）**：`gs.taskDly.recv`/`recvBox` 不信任配置中的经验奖励，统一以每日任务经验额度作上界，默认 `30000`，环境变量 `DAILY_TASK_EXP_ALLOWANCE` 可为 ≥0 的有限数并向下取整，来源 `daily-task-exp-allowance`。主线、周期笔记、周期故事另有领取/完成判定与配置估算，缺失任务或配置返 unknown。依据 `work/experience-settlement-estimators-task.mjs`。默认 30000 的「实测」依据只是旧源码注释，本文未实测，标【待实机确认】。
- **noble（贵族/月卡）**：状态存于会话字段 `$nobleState`，取值 `unknown`、`known-none`、`known-card-map`。`rchgTot.cardMap` 为非空对象记已知有卡，空对象记已知无卡，缺失对象未知；只有 `authoritativeComplete:true` 的完整权威同步才可把缺失卡图记为已知无卡。合并时显式非 unknown 状态优先，其次更新卡图，再次完整权威，否则保留旧状态。经验加成由卡配置、有效期限和 `nowMs` 计算，过期不计；无卡为 0。顾客订单等需先判「已知」而非仅看加成是否 0。依据 `work/experience-settlement-noble.mjs`、`work/experience-settlement-estimators-order.mjs`。

【新实现要求】把各估算器的输入字段、上界公式、默认系数、环境变量覆盖与「已知 0／未知」分开建模并逐项验收；尤其禁止继承邮件双零返回已知 0 的漏洞。任何 estimator 尚无测试覆盖或公式存疑的写动作保持关闭。

## 5 默认值、开关、依赖与排序

### 5.1 默认值

| 项 | 旧默认 | 依据 |
| --- | --- | --- |
| `experienceGuardMode` | `protect` | `work/experience-guard-common.mjs`、`work/automation-settings-defaults.mjs` |
| `experienceGuardThresholdPercent` | `0.5` | `work/experience-settlement-threshold.mjs`、`work/automation-settings-defaults.mjs` |
| 自动跟进最大等级跳跃 | `5` 级 | `work/experience-guard-common.mjs` |
| 自动跟进最大经验倍数 | `10` 倍 | `work/experience-guard-common.mjs` |
| 付费续期保护 | `true` | `work/automation-settings-defaults.mjs`、`work/automation-settings-normalize.mjs` |

旧设置的阈值合法性检查失败时，归一化回退默认；模式非法回退 `protect`。付费续期保护只有显式 `false` 才关；上下文读取异常按 `true` 处理。新实现保留这些默认与失败方向，但账户设置加载、权限和真实游戏写开关由独立策略决定，不从旧文件直接继承「允许发写请求」。

### 5.2 执行顺序（经验动作）

1. 先读取有效模式与阈值：`protect` 用合法账户百分比或默认 0.5；`follow` 用 0。参考 `work/experience-settlement-threshold.mjs`、`work/automation-settings-readers.mjs`。
2. 需要经验保护的请求先做发送前权威刷新（`gs.usr.lazySync`）并观察新证据；旧实现把同等级经验回退、经验证据冲突、刷新失败当作独立阻断，不冒充「保护线命中」。参考 `work/account-command-gateway.mjs`。
3. 检查持久布防决定：停用、无效、熔断、待处理重新布防/结算恢复各自判定；异常向上阻断。
4. 按接口估算最大经验并判定保护线；未知阻断。
5. 放行后发送与结算对账。团队订单六接口在旧网关属不可中断协议集合，见 `team-orders.md`；旧代码对这些接口跳过经验预检，故【新实现要求】把「团队流程已准入」与「经验奖励准入」拆成两个显式检查点：前者一旦通过不拦腰截断，后者在 `recvRwd` 前必须检查，不能沿用旧实现的整体跳过。

## 6 失败、恢复、幂等

- 失败关闭：权威刷新失败、经验估算未知、状态文件损坏/无法解析、回调读取保护状态异常都不得变成「可以领经验」。旧代码对状态无效返回阻断，对事件回调异常则只忽略日志异常，两者不能混同。依据 `work/experience-guard-state-machine.mjs`、`work/experience-guard-state-observe.mjs`。
- 冲突与回退：发送前发现同等级经验回退保留保护上界并阻断；证据冲突同样阻断。结算时区分明确业务拒绝、会话失效、传输未知、用户停止；不能把所有失败都当成功或都可重试。依据 `work/account-command-gateway.mjs`、`work/account-command-gateway-settlement-pipeline.mjs`。
- 不确定结算：经验动作进入「结算中」后须记录待结算意图与恢复材料；结果未知时不得清除保护、不得直接重领；恢复后依据权威证据核对，存在冲突保留上界并等待人工。具体恢复分支以 `work/experience-guard-state-settlement-actions.mjs`、`work/experience-guard-state.mjs` 及结算管线为准。
- 人工重新布防：显式确认、绑定档案与预期状态修订，不能靠重复点击或普通同步自动解除；重复/过期请求不得重放成第二次授权。依据 `work/experience-guard-state.mjs`（`createExperienceGuardRearmRequest`、`EXPERIENCE_GUARD_REARM_CONFIRMATION_REQUIRED`）。
- 幂等：同一结算动作只对账一次；旧经验字段兼容读入不意味着可重复累计；团队奖励与普通经验动作共用保护状态时，不得两条路径各自解除熔断。依据 `work/experience-settlement-common.mjs`、`work/account-command-gateway.mjs`、`work/experience-guard-state-settlement-actions.mjs`。

## 7 在 Synvanta 里的纯 C# 落点（计划）

> 补充进度（2026-12-27，goal round 21）：新增 `ExperienceGuardFollowState`/`ExperienceGuardFollowStateMachine` 纯不可变 follow 状态转换：安全升级推进 ceiling/last 值；安全阀异常锁存 Breached（后续正常观察为 AlreadyBreached且不变）；只有 `TryManualRearm(confirmed:true,ceiling>=0)` 才清熔断并重置历史。4 项新测试通过（规则186 + Game40 分别通过，合计226）。**仅纯内存记录，无持久化/重载/版本/写入失败阻断、无同步观察、无 protect 模式 ceiling 常规超限/阈值联合状态机、无估算/结算、无界面/Game/Host/业务接入。** 不得把 Followed/未 breached 或重布防成功当作真实动作许可。

> 补充进度（2026-12-27）：新增 `ExperienceGuardFollowPolicy` 与 `ExperienceGuardFollowSafety.Evaluate` 纯异常分类：默认相邻等级跳变≥5、单次动作经验≥当前所需×10、等级已升但观察经验≥当前所需任一命中为 Breached；证据优先 actualExpDelta 否则合法 deduplicatedDelta；仅 observed>ceiling 时判断，不高于 ceiling 为 NoAdvance，均不命中为 SafeToFollow。4 项新测试通过（游戏方案合计 222）。此函数不持久化、不写 ceiling、不清除熔断、不观察同步，也不放行动作；状态机、人工重布防及安全阀接入仍未实现。

> 实现进度（2026-12-27）：`MyGardenWorld.Rules/ExperienceGuard/ExperienceGuardRules.cs` 已落地 `ExperienceGuardMode`、`ExperienceGuardPolicy` 归一化（非法模式回落 protect、非法阈值回落 0.5、follow 有效阈值为 0）与 `ExperienceGuardRules.TryCalculateThreshold/Evaluate`（全 decimal 的保留量/保护线公式；未知或负收益、未知/负账户经验、缺失/非正所需经验全阻断；仅在 protect/正阈值且正收益预测达到或越过保护线时按阈值阻断）。4 项纯规则测试通过。**仅无状态纯函数，没有持久等级上界、权威观察自动跟进、follow 安全阀/熔断锁定或人工重布防、经验收益估算/实际增量结算、状态读取失败处理、Game/Host 适配或任何领取线接入；不能把纯函数存在表述成全局保护已上线。**

- 纯领域层：`ExperienceGuardMode`（Protect/Follow）、不可变 `ExperienceGuardPolicy`（阈值、跳跃/倍数安全阀）、经验接口分类与估算结果值对象、保护线计算纯函数。金额/经验用整数或明确十进制，不用二进制浮点复刻取整误差。
- 状态机与持久化端口：布防状态、熔断证据、人工重布防、待结算/恢复记录分别建模；持久化通过接口注入，文件/数据库适配留到宿主层。写前比较预期修订，写入原子化。
- 估算器端口：邮件、居民/顾客/宫廷订单、主线/日常/活动任务、贵族状态分别可替换；输入为已裁剪的同步快照与静态配置表，不直接访问网络或文件。`Follow` 自动跟进必须由权威观察事件驱动，不能由预测结果推动。
- 网关：在任何经验写动作发送前调用统一策略；返回 Allow/Block 及机器可读原因，结算后回写权威证据。真实游戏适配器未接入前只接 Fake/回放。

## 8 验收要求

1. 阈值边界：R=1000、0.5% 时 T=5、L=995；当前 990、最大收益 5 被拦；收益 4 允许；收益 0 不因保护线被拦。R=101 时 T 向上取整为 1。R=0/缺失/非正阻断。依据 `work/experience-settlement-threshold.mjs`、`work/experience-settlement.mjs` 及 `work/experience-settlement.threshold.test.mjs`。
2. 配置：模式缺省/非法得到 `protect`；百分比负数、非有限、超过两位小数百分点被拒或归一回退；`follow` 即使配置 0.5 也按 0 判定。依据 `work/experience-settlement-threshold.mjs`、`work/automation-settings-normalize.mjs`。
3. 未知关闭：账户经验缺失、所需经验非正、估算 `known=false`、`maxExp` 缺失/负数、未支持接口均阻断，原因可区分；明确无经验接口才返回已知 0。
4. 安全阀：相邻权威等级 1→5（+4）正常跟进；1→6（+5）熔断；实际增量恰为所需经验 10 倍熔断；升级后观察经验仍 ≥ 所需经验熔断；后续正常同步不解除，仅显式人工重布防解除。
5. 持久与恢复：重启后熔断仍有效；损坏状态失败关闭；待结算未知时不清保护；过期重新布防请求被拒；同一请求重放不产生第二次授权。
6. 网关：刷新失败与保护线命中原因分开；同等级经验回退/证据冲突阻断；`follow` 下安全阀仍生效；`enabled=false` 才返回停用原因。团队流程通过准入后不中途拦截，但奖励领取前必须独立过经验闸；旧网关整体跳过 `recvRwd` 的行为列为缺陷，不得作为验收通过依据。
7. 新项目验收：所有真实写动作默认关闭；打开任一写动作前必须通过对应估算器、未知接口阻断、团队订单不可中断与人工解除测试。仅静态单测通过不等于实机可开。

## 9 未验证与待确认

- 【待实机确认】以上行为是旧 Node 源码与旧测试的约定，未连接真实游戏验证协议回包、经验到账、同步时序与封禁风险；不得写成已实测结论。
- 【待实机确认】经验表与实时快照错位、同等级回退是否由服务端跨会话回写造成，源码注释是解释而非实机证据；`follow` 跟进及人工重布防后的服务端表现未验证。
- 【待实机确认】邮件经验道具 ID 2 的到账、邮件列表与附件上界、任务/订单/贵族配置在线上版本的适用性；旧源码注释明确本地配置不能证明线上附件，只能按上界估算。
- 【待实机确认】`work/account-command-gateway.mjs` 中不可中断集合先于奖励分支判定，`activeTeamOrderReward` 分支在旧实现中是否可达、是否存在双路径冲突；新实现不得依赖死分支放行奖励。
- 【未验证】经验估算模块对宫廷订单、贵族有效期的全部公式与静态配置版本差异，以及旧测试之外异常输入；需逐项对照估算器源码与配置表后补验收。
- 【未验证】待结算/恢复的完整持久字段、原子写入与崩溃窗口仅做了接口级核对；新实现需另行设计 C# 持久化契约并测试崩溃恢复。
