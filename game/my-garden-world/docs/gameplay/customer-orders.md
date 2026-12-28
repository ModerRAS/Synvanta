# 顾客订单：玩法要求与限制

> 研究基线：旧仓库只读提交 `7766d68`（main），旧代码核对版本 541.0.24。本文只写玩法规格与验收要求，不实现代码、不连接真实游戏、不运行旧程序。旧 `docs/guides`、`docs/specs`、`*.test.mjs` 仅作二手线索，结论优先来自旧源码；未能核实处列入第 9 节。

## 1 玩法是什么

【旧行为】顾客订单是一组按 NPC 排列的花艺订单，数据位于 `orderCustomerTot.orderCustomer.orderMap`；每个订单要求一定数量的某花艺成品（需求花材配方来自 `c_flowerArt`，成品可由花材制作或直接使用背包/花架已有成品）。旧自动化可调用生成、制作、提交与拒绝四类接口（`work/customer-order.mjs`、`work/order-constants.mjs`）。

【旧行为】订单附加“花坊币收益”：按 `c_flowerArt[artId].cPrice` 中物品 `1002` 的基数乘以订单数量计算；旧代码默认允许收益 `1/2/3` 全部放行，不按收益高低只挑最高单。未放行收益的订单会被旧代码自动拒绝，以腾出生成额度（`work/customer-order-reward.mjs`、`work/order-constants.mjs`、`work/customer-order.mjs`）。

玩家侧还有每日生成上限、生成/刷新时间窗外的时间门控、双倍金币窗口，以及高价值订单优先/防饿死等策略痕迹（`work/customer-order-state.mjs`、`work/customer-order-scheduler.mjs`、`work/customer-order-noble-starvation.test.mjs`）。旧测试名只说明有相关研究，不证明规则正确。

## 2 自动化范围与非目标

- 范围内：读取顾客订单、花艺配置与库存；计算花坊币收益与放行决策；按状态选单；在显式开启后生成订单、制作缺失花艺、提交可交订单；经单独开关放行的拒单；失败冷却、账本与状态展示。
- 非目标：直接改写游戏客户端、刷取或伪造奖励、绕过广告/平台校验、绕过每日上限；不把“自动拒绝低收益单”作为默认行为；不涵盖普通居民/丝绸/建材订单的提交排序，仅引用其库存与板面约束。
- 第一天完成并开始操作之前须保持真实写动作默认关闭（生成本身消耗服务端额度，也视为写动作）。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| C-01 | 新实现中订单生成、制作、提交、拒绝默认全部关闭；必须由显式开关逐项启用，规划/预览可在只读模式运行 | 必须 | 任务规则；旧 `AUTO_SUBMIT_CUSTOMER_ORDERS !== "0"` 只是旧默认值（`work/customer-order-line.mjs`、`work/automation-settings-readers.mjs`），无本次实机证据 |
| C-02 | 未确认花艺已激活、未确认库存、缺少配方、收益未知或收益配对歧义时不得提交或制作；只跳过受影响订单，不得据此提交其余猜测单 | 必须 | `work/customer-order.mjs`、`work/customer-order-reward.mjs` |
| C-03 | 收益只采信 `cPrice` 中恰好一条 `itemId=1002` 的配对，`收益 = 基数 × 订单数量`；配对缺失、重复或数量非正均视为未知并失败关闭 | 必须 | `work/customer-order-reward.mjs`、`work/order-constants.mjs` |
| C-04 | 放行列表只接受旧配置 `1/2/3` 及掩码；旧默认掩码 `7`（全部放行）。掩码为空时所有已知收益单保持待处理，不得自动拒绝或提交 | 必须 | `work/order-constants.mjs`、`work/customer-order-reward.mjs`、`work/automation-settings-defaults.mjs` |
| C-05 | 新实现不得默认自动拒绝任何订单；只有用户显式开启拒单并确认该单可拒（不属数据未知/等待同步/缺配方/未确认激活）后才可拒绝。拒单不可撤销 | 不得/必须 | `work/order-actions.mjs`、`work/customer-order-reward.mjs`；旧默认放行全部导致拒单路径少触发，不等于安全 |
| C-06 | 只有成品数量足够（`ready`）才提交订单；只有“花艺已激活且配方已知、所需花材充足、成品不足”的 `make-art-ready` 才制作缺失成品 | 必须 | `work/customer-order.mjs`、`work/order-actions.mjs` |
| C-07 | 同一轮制作成功后不得立刻用未同步的成品库存提交；需刷新/确认成品数足够后再提交。等待花艺库存同步期间不得提交或制作 | 必须 | `work/customer-order.mjs` 的 `waiting-art-sync`、`work/order-actions.mjs` 的两步结构 |
| C-08 | 同一 NPC 一轮最多执行一个终结动作（提交或拒绝）；制作动作不是终结动作，下一轮/刷新后再判定提交。`invalid` 订单不得动作 | 必须 | `work/order-actions.mjs`、`work/customer-order.mjs` |
| C-09 | 每日生成判断用 `cntMap[107].tdyCnt` 加未处理订单数对比 `c_orderCustomerNpc.npcMaxDay`；计数或上限未知时不得自行生成 | 必须 | `work/customer-order.mjs`、`work/order-constants.mjs` |
| C-10 | 生成时间未知或 `nextGenTimeMs` 非法时不得生成；等待窗口的重试间隔默认 `30s`，不得忙轮询 | 必须 | `work/customer-order-state.mjs`、`work/customer-order-line.mjs`、`work/customer-order-scheduler.mjs`、`work/automation-settings-readers.mjs` |
| C-11 | 自动拒绝失败后按“账号 + npcId”记冷却 `10` 分钟；同轮跳过该 NPC，其它 NPC 不受累。冷却记录必须持久化，账本不可写时不得继续自动拒单 | 必须 | `work/customer-order-reject-cooldown.mjs`、`work/customer-order-line.mjs`、`work/customer-order-flower-currency-history.mjs` |
| C-12 | 双倍金币门控未满足而处于等待状态时不得提交/制作/拒绝；不得为等双倍金币无限保留可安全提交的订单，须有明确超时策略 | 必须 | `work/customer-order.mjs` 的 `waiting-double-gold`、`work/order-shared.mjs`；窗口细节见第 9 节 |
| C-13 | 旧代码优先处理 `ready`，其次 `make-art-ready`，再到缺货/同步/未激活等状态（同状态按 `npcId` 升序）；新实现可改进，但排序必须确定性且不得越过安全状态 | 建议 | `work/customer-order.mjs`；属【旧行为】 |
| C-14 | 不得使用旧测试中的“高贵订单饿死”启发式作为默认必选规则；若需要高价值优先，必须作为显式策略并保留不永久饿死低价值可交单的可观测性 | 不得/建议 | `work/customer-order-noble-starvation.test.mjs` 仅证明旧项目研究过此风险；规则未在本次源码中核实 |
| C-15 | 会话过期、体验守卫、时间权威异常时必须中止本轮并上抛对应结构化错误；普通服务端失败只冻结相关动作/订单并记录原因 | 必须 | `work/customer-order-line.mjs`、`work/automation-errors.mjs` 的旧错误分类 |

## 4 协议与数据

| 动作 | 旧接口与参数（已核部分） | 说明 |
| --- | --- | --- |
| 生成 | `gs.orderCustomer.genOrder` | 具体参数未核对；属于消耗生成额度的写动作 |
| 制作花艺 | `gs.flowerArt.makeFlowerArt { vaseId, flowersIds, num }`，`num=missingArt` | `work/order-actions.mjs` |
| 提交 | `gs.orderCustomer.finishOrder { npcId }` | 提交成品、结算收益 |
| 拒绝 | `gs.orderCustomer.rejectOrder { npcId }` | 不可撤销，默认禁用（新实现） |

| 数据 | 来源 | 用途 |
| --- | --- | --- |
| 订单集合 | `orderCustomerTot.orderCustomer.orderMap`，条目含 `npcId/artId` 等 | 状态汇总、库存匹配；精确字段形态【待实机确认】 |
| 花艺配置 | `c_flowerArt[artId]`：`id/lvl/cOrder/wgt/vase/flowers/cPrice/createRwd` 等 | 配方、激活线、收益；`cOrder` 与 `cPrice` 不可混作收益凭据（`work/order-config.mjs`、`work/customer-order-reward.mjs`） |
| 花坊币 | 物品 `1002`，名称“花坊币” | 奖励身份；不能把基数写成奖励总额 |
| 每日计数 | `cntMap[107].tdyCnt` | 生成/完成额度 |
| NPC 配置 | `c_orderCustomerNpc` 的 `npcMaxDay` 等 | 每日上限；其它时间字段未核对 |
| 制作与成品 | 线下花艺配置/背包、`makeList`、花架拥有状态 | 成品判定与制作；花架占用规则见 `work/flower-rack-target-art-cycle.mjs`，未全量核实 |
| 放行设置 | 账号设置 `customerOrderFlowerCurrencyRewardReleaseMask`，默认 `7` | 旧放行列表 1/2/3；历史账本见 `work/customer-order-flower-currency-history.mjs`，历史如何影响选择仍需核对 |

## 5 默认值、开关、依赖与排序

| 项 | 旧默认/数值 | 依据 | 新实现默认 |
| --- | --- | --- | --- |
| 顾客订单自动流程 | `AUTO_SUBMIT_CUSTOMER_ORDERS !== "0"` 时允许进入 | `work/customer-order-line.mjs`、`work/automation-settings-readers.mjs` | 关闭 |
| 花坊币放行掩码 | `7`（1、2、3 全放行）；`0` 全禁 | `work/order-constants.mjs`、`work/automation-settings-defaults.mjs` | 保留配置只读展示；自动拒绝仍关闭 |
| 收益取值 | 基数 `c_flowerArt.cPrice[1002]`，数量为订单需求数 | `work/customer-order-reward.mjs`、`work/order-constants.mjs` | 同公式，但未知即不动作 |
| 拒单失败冷却 | `10 × 60 × 1000 ms` | `work/customer-order-reject-cooldown.mjs` | 不得缩短；账本不可用则禁用自动拒单 |
| 每日计数类型 | `107` | `work/order-constants.mjs` | 沿用，字段仍需实机确认 |
| 每日上限 | `npcMaxDay`，旧源码未写死具体数字 | `work/customer-order.mjs` | 必须读配置，待核实 |
| 生成冷却 | 旧注释称 `$createCd=180~300s`（仅注释/文档线索） | `work/order-constants.mjs` | 不写死；以测试与实机抓包确认 |
| 等待重试 | 默认 `30s` | `CUSTOMER_ORDER_GEN_DURING_WAIT_RETRY_SECONDS`，`work/automation-settings-readers.mjs` | 不短于旧默认，可关闭 |
| 双倍金币门控 | 存在最小剩余 `60s` 常量，具体生效条件未核实 | `work/order-constants.mjs`、`work/order-shared.mjs` | 默认不依赖双倍金币做出写决策，待核实 |

排序：旧规划先产生拒绝动作（被选中但不在放行列表且可拒的订单），再产生已选收益单的动作；已选单中 `make-art-ready` 只制作，`ready` 才提交（`work/order-actions.mjs`）。新实现必须先做安全状态判定与收益判定，再做放行选择；制作与提交严格分轮/分刷新；拒单始终排在用户显式允许之后，且不得因拒单失败阻断已选单的提交。

## 6 失败、恢复、幂等

- **未知收益**：只跳过该单，不整批放弃；整批收益都未知时才整批不提交。未知单保持待处理，不自动拒绝、不制作（`work/customer-order-reward.mjs`）。
- **拒绝失败**：以服务端错误原因和失败分类记 10 分钟冷却，同轮不再尝试该 NPC；冷却账本失败时不得继续自动拒绝。成功拒绝后才从候选消失，随后刷新订单集（`work/customer-order-line.mjs`、`work/customer-order-reject-cooldown.mjs`）。
- **制作失败/提交失败**：只影响对应动作；不得凭本地减库存直接认定成功，需刷新权威库存与订单。经验守卫中断应中止本轮；服务端明确缺货只标记/冻结相关订单（旧字段与本地扣减方式需继续核对）。
- **响应丢失**：每个订单以“账号 + npcId + 订单指纹 + 动作类型”为幂等键，超时后先冻结并刷新，不得立即重发 `finishOrder`/`rejectOrder`/`makeFlowerArt`。刷新确认后端订单仍存在且未出现新库存迹象时，也须等待冷却门控结束才可重新计划。
- **跨日/跨轮**：历史账本与拒单冷却按账号持久化；不得把旧日计数、旧生成时间或旧放行决定直接用于新的一天。本地成功率/历史只作防重与可观测性，不能压过服务端状态。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- **领域模型**：`CustomerOrder`、`FlowerArtDefinition`、`FlowerArtStock`、`FlowerCurrencyReward`、`CustomerOrderQueueState`、`RejectCooldownRecord`、`CustomerOrderDecision`；数值与状态用强类型，金额/数量用不会溢出的整数或显式检查的算术。
- **纯策略**：`FlowerCurrencyRewardCalculator`（唯一 1002 配对、乘法与未知处理）、`CustomerOrderClassifier`（状态枚举与原因优先级）、`CustomerOrderSelector`（放行掩码与可选高价值策略）、`CustomerOrderQueuePolicy`（每日上限/生成门控/重试窗口）。所有时间、配置、库存作为输入显式传入。
- **规划器与执行器**：计划只输出“等待/制作/提交/拒绝 + 原因”；执行器先过统一写门禁与持久化幂等记录，再经抽象协议网关发请求；成功后合并权威快照并按动作刷新。
- **账本**：拒单失败冷却、生成/完成历史、pending 动作分开存储；账本不可写时关闭对应写功能。
- **投影与契约测试**：用 Fake 网关回放正常、未知收益、库存不足、缺货、双倍窗口、拒绝失败、超时等场景，断言请求清单而不是依赖旧 JS 函数调用。

## 8 验收要求

| 编号 | 可执行验收条件 | 依据 |
| --- | --- | --- |
| A-01 | 默认配置运行完整轮次：网关写调用数＝0；只读状态可列出订单、收益与“未启用”原因 | C-01 |
| A-02 | 构造 `cPrice` 含唯一 `[1002,1]`、订单量 3 → 收益 3；缺 1002 或多条 1002 配对 → 状态未知，提交/制作/拒绝候选均为 0；同批另有已知单时已知单仍按规则处理 | C-02、C-03 |
| A-03 | 放行掩码 `7` 时收益 1/2/3 的已知单都能进入后续库存判定；掩码 `0` 时所有已知单均不提交、不拒绝；掩码只选 `3` 时收益 1/2 的已知且可拒单只在显式拒单开启后成为拒绝候选 | C-04、C-05 |
| A-04 | 成品 0、配方已知、花材足、花艺激活 → 仅生成 `makeFlowerArt(num=缺额)` 计划；同一快照不生成 `finishOrder`。执行制作成功但库存未同步 → 后续轮无提交动作；库存同步达到需求后才可提交 | C-06、C-07、C-08 |
| A-05 | 成品已达需求且订单状态 `ready` → 可提交候选只含 `{npcId}`；`inactive-art`、`missing-recipe`、`waiting-art-sync`、`invalid` 永不生成提交或拒绝候选 | C-02、C-08 |
| A-06 | `cntMap[107].tdyCnt=4`、未处理 2、上限 6 → 不生成；计数缺失或上限缺失 → 不生成；`nextGenTimeMs` 非法 → 不生成 | C-09、C-10 |
| A-07 | 对 NPC A 的 `rejectOrder` 返回失败后：同轮不再对 A 发请求；`now+9m59s` 不重试 A；`now+10m` 后才重新具备候选资格；NPC B 当轮照常可处理；冷却账本写失败时全批无自动拒绝 | C-11 |
| A-08 | 等待双倍金币状态不产生提交/制作/拒绝；门控打开并刷新后按库存重新选单；等待不得导致忙循环（重试间隔不小于 30s） | C-10、C-12 |
| A-09 | `finishOrder` 响应超时后同一 NPC 的下一轮动作数＝0，直到刷新确认且冷却满足；若刷新未见订单变化，仍不得在冷却内重复提交 | 第 6 节 |
| A-10 | 在 `c_flowerArt` 中注入额外干扰行与异常数量时，规划器不崩溃、不把未知当 0，原因可定位到 artId/字段 | C-02、C-03 |
| A-11 | 默认策略下对高低收益可交单均不永久跳过；若显式启用优先策略，测试须显示低收益单在窗口/轮次预算内仍可被处理或有明确饥饿告警 | C-14 |
| A-12 | 日志脱敏：不得输出账号真实 ID、昵称、Cookie、token；验收夹具用占位符 | 任务隐私要求 |

## 9 未验证与待确认

- **【待实机确认】生产默认与实机证据**：旧 `AUTO_SUBMIT_CUSTOMER_ORDERS` 默认放行仅来自旧代码，本次未核对旧实机验收记录；故新实现全部写动作默认关闭。
- **【待实机确认】旧自动拒单风险**：非放行收益单被自动 `rejectOrder` 是否真的“提高单位收益率”与是否会损失生成额度，旧注释自身就有“不会提高单位收益率、只浪费额度”的反驳；该策略依赖配置与账号状态，**新实现不得直接继承**，只能显式启用。
- **【待实机确认】放行历史账本作用**：`customer-order-flower-currency-history.mjs`、`customer-order-flower-currency-runtime.test.mjs` 涉及跨轮/每日收益历史与强制要求历史账本的规则，本次未逐行核对；第 6 节仅写通用幂等/失败原则，具体历史门槛需补核实。
- **【待实机确认】价格单位与数字**：`c_flowerArt.cPrice` 中 1002 的基数为 1、放行值 1/2/3 等源自旧源码常量/注释，541.0.24 配置必须实际解码核对；收益字段与最终结算到账的差额（税费、加成、双倍）未知。
- **【待实机确认】每日上限、生成冷却与时间窗口**：`npcMaxDay` 实际数值、`$createCd=180~300s`、刷新/生成时间窗、调度器健康检查间隔（`CUSTOMER_ORDER_HEALTH_CHECK_INTERVAL_MS`）、`nextGenTimeMs` 字段形态均未在本轮完整核对。
- **【待实机确认】双倍金币门控**：`customerDoubleGoldGate` 的激活条件、最小剩余时间是否默认强制、双倍金币对花坊币/金币收益的影响，以及“等待双倍金币”是否值得都要实机确认。
- **【待实机确认】花架/花瓶所有权**：`flower-rack-target-art-cycle.mjs`、`customer-order-vase-ownership.test.mjs`、`customer-order-t4.test.mjs` 提示成品库存受花架上架/花瓶归属影响，未在源码中逐条核对；新实现库存必须区分背包成品与已上架/占用成品。
- **【待实机确认】高价值优先与贵族饿死**：`customer-order-noble-starvation.test.mjs` 文件名与测试本身不是规则依据，是否存在线上可验证的“ nobles/高价值 NPC”规则、其阈值与饿死保护窗口均待查。
- **【待实机确认】失败后的通知与并发**：拒单/提交失败的服务端错误码表、是否返回最新订单列表、玩家同时手动操作时的冲突行为未知；新实现以单写者、账本先行的保守方式处理。
- 旧 `work/customer-order-scheduler-helpers.mjs`、`work/customer-order-refresh.mjs`、`work/customer-order-line.mjs` 后半段（约 500 行之后）在本轮未逐行读完，相关刷新后回填与队列快照细节未验证。

## 当前实现进度（round97）

- 新增纯Rules `CustomerOrderRewardRules`：仅对调用方提供的已解码价格对和正订单数量计算顾客订单的货币奖励，唯一itemId=1002有效正价对时checked乘法；未知集合/缺失/重复/非正价或数量/溢出均fail-closed且返回0奖励。3项测试；本轮Rules464+Game109实际通过=573。
- 未实现：真实cPrice配置/同步读取、订单匹配与接受/交付条件、货物成本/库存/上限/经验守卫、结果/到账验证、任何动作请求或发送、持久账本/Game/Host/实机。此处仅建立安全算术起点，不表示顾客订单玩法已可运行。
- round98 增补：新增纯 `CustomerOrderReleasePolicyRules`，默认AutoFlowEnabled=false（保留旧Mask7也不得自动执行），只对调用方给的已知档1/2/3按显式掩码位返回可进下一步库存检查；空/未置位为待处理非自动拒绝，坏掩码/未知档/缺策略fail-closed，ParseMask仅0..7。3新测试；本轮完整Rules467+Game109实际通过=576。未实现真实设置/订单/库存读取、拒单、提交动作、耐久账本、回执/冷却、GameHost或实机，MayProceed仅内部下一步筛选。
- round99 增补：纯 `CustomerOrderFulfillmentRules` 以三态事实分类订单：已放行且有效、新鲜已知成品>=正需求才ReadySubmitCandidate；成品不足仅激活/配方/材料都明确Yes才MakeArtCandidate，材料不足等材料、未知或未同步等相应信息，不自动动作。3新Rules测试；本轮完整Rules470+Game109实际通过=579。仍调用方提供事实，未读库存/配方/同步，不提交/制作/拒绝，无意图/回执/冷却/经验守卫/GameHost/实机，候选不是授权。
- round100 增补：纯 `CustomerOrderRejectCooldownRules` 账号内按NpcId保存自动拒单调用失败冷却快照，显式Empty/仅显式失败记录10分钟max饱和延长，单NPC互不牵连；null/无效快照不会初始化为空且IsBlocked fail-closed，截止恰到不阻。2新Rules测试；本轮完整Rules472+Game109实际通过=581。仅内存快照，无持久化/实际拒单调用/失败分类/自动调用/策略Host/发送，不表示已启用自动拒单。

## 当前实现进度（round171）

- 新增 `CustomerOrderRejectCooldownCodec` 对自动拒单失败冷却快照提供严格v1 JSON：精确version与entries，每项正npcId/blockedUntilUnixMs，输出按NPC升序确定；空快照、无序输入规范化和long边界往返通过。
- 3新Rules测试；本轮重建完整实跑Rules606+Game178=784，零警告错误。仅编解码，尚无文件持久化/锁/协调器/真实10分钟失败记录来源或自动拒单，不发送任何请求；仍默认禁用，编码成功不是执行或到账证明。

## 当前实现进度（round172）

- 新增 `CustomerOrderRejectCooldownFileStore` 显式路径存储顾客拒单失败冷却快照：Missing/Valid/Invalid，目录数据路径Invalid；Write经Codec验证、临时UTF8无BOM/flushToDisk/原子覆盖并清临时，按NPC升序规范JSON。可选非等待合作.lock租约不自动参与读写。
- 3新Game真实临时目录测试；本轮完整实跑Rules606+Game181=787，零警告错误。仍无持久协调器/账号绑定/真实失败或10min时间源/自动过期清理，不自动拒单或发请求；存储成功不等于发生过拒单失败或动作授权。

## 当前实现进度（round173）

- 新增 `CustomerOrderRejectCooldownCoordinator`：合作租约下Inspect按NPC与显式now只读判断阻断；RecordExplicitRejectCallFailure只记录调用方明确失败事实，沿用10分钟max饱和不缩短规则，写后结构值回读等值才Applied；无效拒、损坏/占用不可用、IO失败PersistenceFailed，不自动删过期。
- 3新Game真实临时目录测试；本轮完整实跑Rules606+Game184=790，零警告错误。仅本地冷却协调，无真实失败采集/自动拒单/账号认证/回执/发送/Host策略；Recorded/Blocked/Applied不是执行或授权证明。

## 当前实现进度（round174）

- 新增 `CustomerOrderRejectAdmissionRules`：独立拒单策略默认双关闭，需显式启用且用户确认不可逆；再要求会话/保护允许、安全可拒精确为是、无pending或不确定尝试、调用方声明冷却账本可写、真实合法冷却快照且当前NPC不在冷却中。任何未知/坏输入拒绝，全过仅further-checks候选。
- 3新Rules测试；本轮重建完整实跑Rules609+Game184=793，零警告错误。纯规则无真实分类/不可逆确认UI/文件可写性测试/自动拒单/冷却记录/发送；候选不是拒单或实机授权。

## 当前实现进度（round175）

- 新增 `CustomerOrderRejectAdmissionFilePreflight` 只读预检：策略未启用/未确认/无证据时先拒且不访问文件；启用后在实际冷却文件租约下读取快照，强制覆盖调用方提供的Cooldowns再跑纯拒单准入。坏/忙状态CooldownStateUnavailable。
- 纯准入通过后额外拒绝已存在且ReadOnly属性的数据文件；文件缺失或其它可写性未实测，声明可写仍是调用方事实，不能把Candidate当可执行授权。3新Game真实临时目录测试；本轮完整实跑Rules609+Game187=796，零警告错误。不写冷却、不执行拒单、不发送；无真实证据/分类/Host。

## 当前实现进度（round359）

- 顾客订单提交尝试持久化链：`CustomerOrderSubmitAttemptRules`（每 (dayKey, npcId, orderFingerprint) 至多一次；Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；拒绝分类 StockInsufficient/OrderNotReady/DoubleGoldGate/ExperienceGuard；达上限 500 时 Reserve 失败关闭拒绝 `customer-order-submit-attempt-ledger-full`，不截断丢锁）+ `CustomerOrderSubmitAttemptCodec`（严格 v1 JSON，7 字段）+ `CustomerOrderSubmitAttemptFileStore`（原子写/ExclusiveLease，错误 customer-order-submit-attempt-file-lock-busy/unavailable）+ `CustomerOrderSubmitAttemptCoordinator`（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，租约忙 Unavailable，写后回读序列化等值验证）+ Host 组合 `CustomerOrderSubmitAttemptHostComposition`（仅配置与存储单例，不注册 IStrategy/执行器/传输/发送）。17 新测试；完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1592 通过/0 失败。仍不发送；确认只接受调用方声明的权威订单板证据。
