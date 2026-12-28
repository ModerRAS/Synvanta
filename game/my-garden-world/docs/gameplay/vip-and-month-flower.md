# VIP 与月花：玩法要求与限制

## 1 玩法是什么

这里涉及一种可消耗权益和一件高价元宝商品，二者仅因时点耦合，不是同一个功能。

| 对象 | 【旧行为】 | 资源性质 |
| --- | --- | --- |
| 一日 VIP 特权卡 | 道具 `1008` 经 `gs.bag.use {iid:1008,num:1}` 使用；注释称立即激活约 24 小时 VIP | 消耗库存道具，可能来自活动、礼包或其他玩家持有时点选择；不是无成本开关 |
| 每日 VIP 礼包 | VIP 生效且今日未领时 `gs.rchgCard.recv {type:1}` | 有效期内每日权益；不买卡、不续费、不花元宝 |
| 月花只读扫描 | `planMonthFlowerScan` 从同步读取当前在售月度 VIP 花 | 只读，不产生业务请求 |
| 月花购买 | 专用 `gs.monthFlower.buy`，元宝购买当前档一粒种子 | 真实扣元宝且限购；旧默认价格上限 `168` 元宝，不能以单价理论值代替余额证据 |
| 立即激活型奖励的时点门 | `work/vip-flower-timing.mjs` 判断含 `1008` 的奖励何时可领；`work/vip-activation-bridge.mjs` 为实验接线 | 领奖会立刻占卡并可能用掉换档前旧花购买机会 |

【旧行为】`work/vip-timing-state.mjs` 明写 `VIP_TIMING_DEFAULT_ENABLED=false`、`VIP_TIMING_REAL_MACHINE_VERIFIED=false`；旧月花自动包装器也声明是未实机验证的显式测试开关。二者不属于默认开启的成熟功能，更不许当成新实现默认真值。

## 2 自动化范围与非目标

- 范围：VIP 仅观察卡片库存和 `cardMap` 的生效状态；旧实现可在显式开启后用一张已有卡、再领当日礼包。月花仅观察报价、限购、余额和时点；获得授权并验证后才考虑购买当期一粒。
- 非目标：不充值、不买 VIP 卡、不买返场花、不买其他商品、不购买多粒、不续费、不代领 1008 后直接套现、不绕过实名/地区/支付限制，不进行任何真实网络调用。
- 【新实现要求】用卡、领 VIP 礼包、买月花分别默认关闭且各有独立审计；只读扫描可开发验证，但不得被当成自动购买已启用。激活奖励桥是实验路径，不是新实现默认能力。
- 【待实机确认】“立即激活”的具体时长、起算时刻、到期边界、领奖发道具还是直接发权益、旧花是否仍可买，都必须实机取证；本地常量只是旧代码假设。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| VT-01 | VIP 线写接口只允许 `gs.bag.use`（`iid:1008`、`num:1`）和 `gs.rchgCard.recv`（`type:1`）；不得改数量或类型探测 | 必须 | `work/vip-timing-line.mjs` 头注释；`work/vip-timing-state.mjs` 常量 |
| VT-02 | 用卡须同时满足：开关显式开启、背包明确 `1008` 数量 `>0`、服务端 `cardMap` 明确无生效 VIP；任一未知不得用“大概过期了”推断 | 必须 | `work/vip-timing-state.mjs` 的用卡规则；`extractVipLedger` |
| VT-03 | 默认用卡窗口为本地 `20:00`（含）至 `23:00`（不含），可用开始/结束分钟环境键覆盖；配置非法必须阻断而非回退后照常发 | 必须 | `work/vip-timing-state.mjs` 的 `VIP_TIMING_DEFAULT_WINDOW_START_MINUTE`、`VIP_TIMING_DEFAULT_WINDOW_END_MINUTE`、`resolveVipTimingUseWindow` |
| VT-04 | VIP 每日礼包只发给权威状态明确生效且 `receiveTime` 可判定不在本地今天的账号；生效未知、已领、当日字段无法解析均零请求 | 必须 | `work/vip-timing-state.mjs` 头注释与礼包规则；【新实现要求】 |
| VT-05 | 单轮最多 `1` 次 VIP 请求；同轮优先用卡，用卡成功后同轮不得并发或紧接着领礼包，必须下一轮取得新账本再判定 | 必须 | `work/vip-timing-line.mjs` 头注释与分派逻辑 |
| VT-06 | 失败冷却 `30` 分钟；持久状态为 `use`、`gift` 分别记录未决、成功日、冷却至；留存的尝试记录上限 `50` 不是每日可用次数 | 必须 | `work/vip-timing-state.mjs` 的 `VIP_TIMING_FAILURE_COOLDOWN_MS`、`VIP_TIMING_MAX_ATTEMPTS_KEPT`、`createEmptyVipTimingState` |
| VT-07 | 发前必须成功写入 `pending`；写盘失败不发。崩溃遗留 `pending` 只能恢复成未知并进入冷却，不能当失败重发 | 必须 | `work/vip-timing-line.mjs` 的 `executePlan`；`work/vip-timing-state.mjs` 的 `recoverVipTimingPending` |
| VT-08 | 不得把本地保存的“24 小时有效”当作服务端到期事实；卡生效后以服务端权威状态判断礼包，持续未知就持续跳过 | 必须 | `work/vip-timing-state.mjs` 未实机声明；【新实现要求】 |
| VT-09 | 用卡是不可逆时点选择；若另一条线正在等可为月花换档提供 VIP 的奖励，必须先做跨功能机会成本门，不能让两条线各自决定后同时消耗持有时点 | 必须 | `work/vip-flower-timing.mjs` 的事故约束；【新实现要求】 |
| VT-10 | `vip-gift-only` 只能领礼包，不能调用用卡或其他 `gs.bag.use`；它仍要求显式 `AUTO_VIP_TIMING` 开启，并非默认安全外挂入口 | 必须 | `work/automation-settings-readers.mjs` 的 `resolveVipGiftOnlyAutoLoop`；【新实现不得直接继承宽松环境入口】 |
| MF-01 | 月度花购买只允许专用 `gs.monthFlower.buy`；不携带其他商品、返场、多颗或自行构造的购买数量字段 | 必须 | `work/month-flower-gate.mjs` 的 `MONTH_FLOWER_BUY_IFACE`、`MONTH_FLOWER_MAX_PURCHASES` 与头注释 |
| MF-02 | 仅当币种是元宝、报价在含上限内、商品在售、当前 `buyCount===0`、VIP 明确生效、元宝余额明确且不少于报价时才可买；可选期望商品 ID 不匹配即阻断 | 必须 | `work/month-flower-gate.mjs` 的 `planMonthFlowerBuy`、`MONTH_FLOWER_YUANBAO_ITEM_ID` |
| MF-03 | 每个决策周期至多 `1` 次尝试；旧默认价上限 `168` 元宝。期望 ID 和价格上限环境键是旧测试配置，不是用户可无视的扣费授权 | 必须 | `work/month-flower-gate.mjs` 的 `MONTH_FLOWER_DEFAULT_MAX_PRICE`、`MONTH_FLOWER_MAX_PRICE`、`MONTH_FLOWER_EXPECTED_ID` |
| MF-04 | 独立账本已确认当前 `flowerId` 不重买；任何非 `confirmed` 残留、锁忙或状态损坏时零请求 | 必须 | `work/month-flower-auto.mjs` 头注释；`work/month-flower-gate.mjs` 的 `MONTH_FLOWER_PHASES` |
| MF-05 | 自动规划只接受调用方明确标记 `snapshotFresh=true` 的新登录完整同步，不能读旧循环合并值；规划输入为真实 `flowerId`、结束时间、`buyCount`、VIP、余额与上限 | 必须 | `work/month-flower-auto-plan.mjs` 头注释与输入约束；`work/month-flower-auto.mjs` |
| MF-06 | 1008 立即激活安全门：当前档真实结束时间前 `4` 小时（含）到前 `30` 分钟（含）、VIP 明确未激活、假定 `24` 小时生效后至少覆盖换档后 `30` 分钟；任一字段缺失或非法跳过 | 必须 | `work/vip-flower-timing.mjs` 的 `VIP_FLOWER_WINDOW_BEFORE_END_MS`、`VIP_FLOWER_MIN_POST_SWITCH_MS`、`VIP_FLOWER_ACTIVATION_DURATION_MS` |
| MF-07 | 该时点门只是必要非充分条件；实验激活桥还必须经月花自动规划、既有奖励资格门和独立幂等账本，同一 `windowEndMs` 至多一次激活尝试，不因等待改道购买其他商品 | 必须 | `work/vip-activation-bridge.mjs` 头注释；【待实机确认】接线是否启用 |

## 4 协议与数据

- VIP 请求：`gs.bag.use` 的 `iid=1008`、`num=1`；`gs.rchgCard.recv` 的 `type=1`。可观察字段是背包道具数和 `cardMap`（旧代码把 `isMain` 或 `invalidTime > now` 视为生效）；每日领取相关 `receiveTime` 只用于判定本地日，不把原始时间线落入日志。
- VIP 账本：`use` 与 `gift` 两个桶分别有 `attempts`、`pending`、`lastSuccessDay`、`cooldownUntil`，状态版本 `1`。默认目录信息见 `work/vip-timing-state.mjs` 的 `VIP_TIMING_STATE_DIR`；日志只写动作、原因码、时间、结果类别和响应字段名，不写凭据。
- 月花数据：同步中的 `monthFlower.flowerId`、`buyCount`、VIP 账本、元宝余额；在售与结束时间来自 `openMap.shop_item_5.ext` 的当前档报价。规划摘要保留阶段、原因码、价格上限、起止时点、所需 VIP 覆盖截止；不保存原始同步包。
- 月花账本阶段为 `pending`、`in-flight`、`confirmed`、`rejected`、`delivery-unknown`；独立账本还可能附带白名单自动计划摘要和实验激活尝试，所有写入须保持现有字段并原子持久化。
- 时间：VIP 窗口和 `lastSuccessDay` 使用本机本地时间；月花购买资格优先取登录同步的服务器毫秒 `$other.ms`，缺失才用调用方时间并标明来源；`resolveMonthFlowerEndTime` 只认当前档真实 Unix 起始/结束秒。服务端日切、活动档期与服务器时钟是否和本机一致未实测，新实现必须分清本地日程与服务器截止时间。

## 5 默认值、开关、依赖与排序

| 项目 | 【旧行为】 | 【新实现要求】 |
| --- | --- | --- |
| VIP 用卡与礼包 | `work/vip-timing-state.mjs` 默认 `false`；只有 `AUTO_VIP_TIMING` 为 `1/true/on/yes` 才开 | 默认关闭；账号设置唯一事实源，显式同意后才验证性开启 |
| VIP 窗口与冷却 | 默认 `20:00–23:00`、冷却 `30` 分钟；开始/结束分钟可经环境覆盖 | 窗口是建议初值不是实机事实；非法配置阻断，不静默回退 |
| 月花独立扫描 | `AUTO_ONLY=month-flower-scan` 且 `ACTION=auto-loop`、`MAX_CYCLES=1`；否则未启用，非单轮直接拒绝 | 只读诊断可保留同等严格边界，不生成任何写意图 |
| 月花自动购买 | `MONTH_FLOWER_AUTO_ENABLED === "1"` 的验证期开关；默认关闭 | 默认关闭且用统一账号设置；旧验证环境变量不能开启新写路径 |
| 月花价格上限 | 常量默认 `168` 元宝；环境键可覆盖，可选期望 ID | 新账号配置建议沿用 `168` 为硬上限初值，必须实读当前价与余额；提高上限属于新授权 |
| 实验激活桥 | 依赖月花自动包装器显式 `MONTH_FLOWER_AUTO_ENABLED=1`、新登录快照和现有奖励账本 | 默认不接线；先验证同档不重复领与跨功能互斥，再单独评审 |

依赖与顺序：账号写锁/停止旗标 → 总开关与资源预算 → 只读状态与时钟 → 跨功能时点门（若有 1008 奖励）→ 纯规则规划 → 耐久意图 → 单次请求 → 回执/刷新验证 → 结案。VIP 线先用卡或先领礼包不可并行决定；月花必须知道其他线是否刚消耗或即将领取 1008。实验奖励桥还依赖既有宝箱线账本，不能用本文件新增一套平行重复领取入口。

### 5.1 关键默认值解读

- 旧月花自动规划的 `168` 是价格上限而不是目标消费额；实际请求金额只能来自服务端报价。环境覆盖和期望 ID 是验证工具，不是给用户的默认推荐。
- 旧 VIP 每日礼包顺延/窗口假设涉及立即激活卡，两个写动作间的新鲜读取是必要条件；不能因同一轮没有别的动作就复用陈旧余额。
- 新实现的实际开关、时钟、授权与网关均由宿主注入以便 Fake 验证；默认关闭时纯状态展示仍可运行，但必须显示与运行行为一致。

## 6 失败、恢复、幂等

1. VIP 写前先落 `pending`；请求回包后写 `accepted/成功日` 或确认失败冷却。网络超时、进程退出、仅收到接受回执均不等于成功；恢复的遗留 `pending` 只标未知并冷却，禁止自动重卡或重领礼包。
2. 用卡确认至少需要 `1008` 扣减与服务端生效状态变化相互印证；礼包确认需要当日领取状态或权益账本变化与本次动作关联。总量变化可能来自其他进程或奖励，不能单独归因。
3. 月花购买使用共享锁和独立账本，先 `pending` 再 `in-flight`；明确拒绝才可结案为 `rejected`，超时或无法归因记 `delivery-unknown`，保留未决，任何非 `confirmed` 残留都阻断后续购买。不得用本地减元宝代替服务器扣款验证。
4. 只有服务端权威证据证明未扣款、未得花或未收礼，且经过显式恢复处理，才可重新具备尝试资格；冷却到期、新周期开始、重启均不自动等于允许重试。
5. 停止后不发新写请求。对账日志以占位符账号、动作 ID、白名单字段和原因码关联，绝不输出卡号、凭据、原始同步包或隐私标识。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- VIP：`VipEntitlement`、`VipCardInventory`、`VipUseWindow` 与 `VipActionPlanner` 纯函数；输入权威账本、开关、可注入时钟、持久未决状态，输出用卡/礼包/等待/阻断。礼包与用卡共享单轮预算对象。
- 月花：`MonthFlowerOffer`、`MonthFlowerSnapshotFreshness`、`PurchaseAllowance`、`VipActivationWindow`、`MonthFlowerBuyPlanner`；纯计算只输出计划与原因，不读文件、不取系统时间。
- 应用/持久化计划：`PurchaseIntentJournal` 用原子写与唯一尝试键实现两阶段落盘，锁与授权由宿主注入；`IReceiptClassifier` 把接受、明确失败、未知分开，未经关联验证不产生 `Confirmed`。
- 跨功能协调：由同一账号的权益预算/时点协调器持有“近期是否可能消耗 1008”的事实，VIP 线与月花线均只读该协调状态，实际算法待实机建模。

## 8 验收要求

- VIP 用卡 Fake 时钟：本地 `19:59:59`、`23:00:00` 零请求，`20:00:00` 仅在显式开启、库存 `>0`、明确未激活时得到一次 `gs.bag.use`；开始与结束分钟非法时不回退执行。
- Fake 状态依次为生效未知、已生效且今日未领、今日已领：分别得到零请求、至多一次 `gs.rchgCard.recv`、零请求；同轮用卡成功后不能再出现礼包请求，下一轮新快照才重新规划。
- 注入写盘失败、回包前进程终止、超时三种故障：均无第二次用卡或礼包请求；重启读取到未知残留并冷却 `30` 分钟，未知取消或过期不能直接恢复写权限。
- 月花规划表驱动覆盖：非元宝、价格 `169>168`、报价 `168` 且余额足够、`buyCount=1`、VIP 未激活/未知、余额未知、停售、期望 ID 不符；仅在全部允许时产生一个预算为 `1` 的购买计划，默认上限是 `168`。
- 月花账本已有当前档 `confirmed`、任意非确认残留、锁忙、未标记新鲜快照时，网关收到的请求数为零；`pending` 写盘失败不发；发送后超时保留未知且不重发。
- 1008 时点门在 `end-4h`、`end-30m` 边界、提前 1 毫秒、过晚 1 毫秒、已激活、结束时间非法、覆盖不足换档后 `30` 分钟时给出预期结果；激活桥同一 `windowEndMs` 并发两次只有一次尝试。
- 单元/Fake 测试证明各写开关默认关闭、无法由只读扫描或另一个功能的开关激活；真实 VIP 时长、扣款与到账未经真实环境验证前，不把 Fake 通过写成旧游戏实测通过。

## 8.1 已落地（round346）

- `MyGardenWorld.Host/MonthFlowerAttemptHostComposition.cs`：月花尝试账本 Host 组合，仅注册配置与 `MonthFlowerAttemptFileStore` 单例；不注册 IStrategy/执行器/传输/回执发送，不发送。

## 9 未验证与待确认

- 【待实机确认】使用 `1008` 后即时激活还是延迟生效、真实到期时间与到期边界、与已生效 VIP 叠加规则、设备时区对每日礼包的影响。
- 【待实机确认】`gs.bag.use` 对已生效 VIP 是拒绝还是顺延、超时后服务端是否已消耗卡、同步 `cardMap` 何时收敛；旧代码只是按未实测注释防护。
- 【待实机确认】月花 `168` 元宝默认上限、实际当前报价和限购、VIP 是否购买的硬性前置、返场/换档时序、旧花是否只能在成为旧款前购买，以及发奖是种子还是其他权益。
- 【待实机确认】奖励道具 `1008` 的宝箱资格、发奖是否即时改变背包或 VIP、试点门假设的精确 `24` 小时和换档后 `30` 分钟余量是否与服务器一致；实验激活桥未完成真实闭环验证。
- 【待确认】旧计划/笔记中的事故复盘与用户决定是二手资料，旧测试验证的是规则实现而非生产行为；在授权实机验证前全部保持关闭。

## 当前实现进度（round108）

- 已落地纯Rules `VipTimingWindowRules`：仅判断默认关闭的VIP用卡本地窗口，默认[20:00,23:00)，左闭右开；显式开且在窗内仅进入后续检查线索，坏策略/日分钟fail-closed，不读取环境或真实时钟。3项Rules测试；本轮完整Rules491+Game112实际通过=603。
- 未实现：配置/环境读取与热更新、背包1008明确库存、cardMap权威VIP生效/到期/今日礼包领取证据、机会成本门/月花扫描购买、冷却/pending持久意图/恢复/单轮调度、Action/Host/真实传输/实机。此窗口单独绝不代表可用卡、可领礼包或任何写动作授权，全部生产默认关。
- round109 增补：纯 `VipUseCardEligibilityRules` 在默认关窗口基础上要求调用方明确事实：本轮次数0、1008库存明确>0、服务端明确无生效VIP、无pending/冷却且跨功能机会成本已清关；任一未知/已生效/有阻则拒，全过仅内部候选。3新Rules测试；本轮完整Rules494+Game112实际通过=606。仍无库存/状态解析、跨功能真实确认、持久意图/回执/冷却/赠礼/月花/Host发送或实机，候选不是用卡授权。
- round110 增补：纯 `VipDailyGiftEligibilityRules` 默认独立关闭；显式开也须权威生效精确Yes、领取历史明确（未领或曾领于明确非未来非今日本地日）、无pending/冷却才内部候选；未知/不生效/今日已领/坏日期/矛盾历史fail-closed。3新Rules测试；本轮完整Rules497+Game112实际通过=609。仅显式本地DateOnly与facts，无真实receiveTime/时区/账本或24h推断，不读时钟/同步/礼包请求/Host发送，Eligible非授权。
- round111 增补：纯 `MonthFlowerPurchaseEligibilityRules` 默认独立关闭；显式开且新鲜快照、正目标ID/可选期望匹配、正价<=策略上限<=168、在售、元宝币种、buyCount精确0、VIP明确Yet、余额明确足够、本周期0次、账本Clean或ConfirmedOther才内部候选。未知/超价/余额不足/已确认当前/残留/锁忙/坏枚举failclosed。3新Rules测试；本轮完整Rules500+Game112实际通过=612。无真实同步/报价/账本持久/自动规划/购买请求/Host发送；候选非授权。
- round112 增补：纯 `VipActivationTimingRules` 默认独立关闭，仅实验激活时点的必要候选检查。需显式开、明确无VIP、正未结束时间窗；距结束含30分钟至含4小时，假定24小时覆盖换档后30分钟且不溢出才候选。任何未知/窗内外/过期/溢出拒。3新Rules测试；本轮完整Rules503+Game112实际通过=615。仅纯时间门，无真实时钟/档期/权益证明/桥/Host/请求/发送；不代表允许激活或月花自动开启。
- round113 增补：纯内存 `MonthFlowerAttemptRules`：Reserve一周期一次并置pending；仅可InFlight化后结算；显式Confirmed记当前、BusinessRejected保留消费可滚周期、Unknown残留阻再Reserve/推进/滚动。非法状态/outcome不改变原状态，仅无pending才显式Roll清空。3新Rules测试，本轮完整Rules506+Game112实跑=618。无持久化/证据/结果自动分类/恢复/发送，非授权。
- round114 增补：纯 `MonthFlowerAttemptCodec` v1严格JSON（仅5字段version/attemptsThisCycle/confirmedFlowerId/pendingFlowerId/pendingPhase），区分空白/语法/形状/版本/语义错误，往返精确；Serialize只输出IsValid状态，无效抛ArgumentException。3新Rules测试，本轮Rules完整509+Game112实跑=621，零警告错误。仅编解码，无文件锁/持久/升级/恢复/来源证据/发送。
- round115 增补：Game纯显式路径 `MonthFlowerAttemptFileStore`：Read Missing/Valid/Invalid且坏文件不自动覆盖；Write先codec验证、临时文件同目录Move覆盖、可选OS独占.lock且释放；不自动持租约/协调/fsync。2新Game真实临时目录测试。本轮完整Game114实际通过，Rules509未改未重跑，共623测试；无真实回执/自动分类/恢复/Host/发送。
- round116 增补：`MonthFlowerAttemptCoordinator`在可选store独占租约内Read→纯转移→Write→回读；Missing=Empty、Invalid不覆写、忙/坏Unavailable、拒绝Rejected原态；IO失败/回读不符不宣称成功且不自动重试。3新Game临时文件测试；本轮Game117实际完整通过，Rules509未改沿用上轮，共626。无真实回连证据/结果分类、fsync/掉电保证/锁超时恢复/并发压测、Host或发送；仍默认关，非授权。
- round117 增补：纯 `MonthFlowerLedgerProjectionRules.Project(attemptState?,candidateFlowerId?)` 把IsValid内存态映射到既有购买资格账本分类（Clean/Rejected/确认当前或其它/Pending/InFlight/DeliveryUnknown），坏态/非正候选/异常次数→Unknown；与购买规则组合仍阻未决。3新Rules测试；本轮分别完整实跑Rules512+Game117=629。仅投影非权威证据/自动预检接线，无发送，不改持久文件。
- round118 增补：`Game.VipTiming.MonthFlowerPurchaseFilePreflight.Evaluate(policy,evidence?,store?)`只读显式attempt文件：Missing=Empty、Invalid不评估不覆写；以候选花ID投影加载态并覆盖调用方不可信LedgerStatus，再调用默认关购买资格。默认/坏事实/未决仍阻，Evaluated只是完成判断。3新Game真实文件测试；本轮完整Game120实跑，Rules512未改未重跑（上轮通过），总632。无租约/原子预留/真实证据/Host/发送到账，非授权。
- round119 增补：`Game.VipTiming.MonthFlowerGuardedReservation.Reserve`组合默认关纯资格/账本投影/OS独占.lock/显式attempt文件，只在全部Eligible后留下一个pending；Disabled/非ledger事实失败不进锁不建文件，实际账本覆盖调用方声明，Ineligible不写、坏/忙Unavailable不覆盖，持久失败/回读不符不宣称成功。3新Game真实临时FS测试；本轮完整Game123实跑，Rules512未改未重跑（上轮通过），总635。租约合作者限定、写无fsync/掉电保证、失败分支无注入验证；无真实证据/Host/请求/发送，本地pending非授权。
- round120 加固：AttemptRules.IsValid次数仅0/1、确认与pending须1次；Reserve已确认同花专属拒绝，已确认其它花同周期也cycle-limit。FilePreflight/GuardedReservation由加载态覆盖AttemptsThisCycle，调用方不能伪装未消费周期；ConfirmedOther实际态会因已消费1次被纯资格阻。FileStore临时写入WriteThrough+Flush(true)后Move，仍无目录fsync/掉电实测。重建完整实跑Rules512+Game123=635通过，0警告错误，无新Fact/发送或授权。
