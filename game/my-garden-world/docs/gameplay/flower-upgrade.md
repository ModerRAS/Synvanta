# 花升级：玩法要求与限制

> 状态：部分纯规则（仅模式解析、默认门槛/设置校验与金币/精华保留线、次数/日金币部分门；无完整资格/状态投影/账本/发送/GameHost/实机）。依据：旧仓库（只读）`work/flower-upgrade-state.mjs`、`work/flower-upgrade-guard.mjs`、`work/flower-upgrade-guard-ledger.mjs`、`work/flower-upgrade-line.mjs`、`work/flower-upgrade-only-gate.mjs`、`work/flower-level-config.mjs` 及 `work/flower-upgrade-*.test.mjs`。旧文档/测试的实机结论属二手证据。通用底线见 `cross-cutting-rules.md`。

## 1. 玩法是什么

【旧行为】花升级是消耗金币（`gold`）与对应花的"精华"类道具（旧代码称 `elite`，按花的 `eliteId` 计）把一种花的培育等级提升一级，从而改变该花的产出/售价相关数值。同步源为 `cultivateTot.cultivateMap`（或 `cultivate.cultivateMap`、`cultivateMap`）下按 `flowerId` 的 `lvl/level/lv`。等级需求来自静态配置 `c_flowerLevel`（旧称；现存解码表名为 `c_flowerLvl`，由 `work/flower-level-config.mjs` 的 `loadFlowerLevelConfig`、`getFlowerUpgradeRequirement` 读取）。

旧程序把花升级视为**消耗金币与精华的付费性成长投资**，因此加了守卫（guard）：只在白名单花、库存/可下种、单步"每滴增产"、双口径回本天数、升级后仍守住金币/精华底线、轮/日额度全部成立时才升级一次。

## 2. 自动化范围与非目标

**范围内**：派生升级候选（当前等级、下一级费用 `gldCost`/`eliteCost`、可升级性）；在 guard 模式下执行至多一次升级并经权威观察确认。
**非目标**：
- 不买金币、不买精华、不卖花换金币来凑升级；不花元宝。
- 不做旧 `legacy`（无守卫）路径的自动升级——新实现**不得直接继承**旧路径。
- 不领取升级相关分享奖励（见分享文档）；不做花升级之外的任何培育/合成。

## 3. 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| U-01 | 只有`gs.cultivate.upgrade` 一个升级接口，参数 `{ flowerId }`；不得传等级、费用或次数 | 必须 | `work/flower-upgrade-only-gate.mjs`（`FLOWER_UPGRADE_ONLY_IFACE`）、`work/flower-upgrade-line.mjs` |
| U-02 | 升级候选必须读自权威同步 `cultivateMap`，下一级费用与需求来自配置表；配置缺失或候选不完整时不发请求（fail-closed） | 必须 | `work/flower-upgrade-state.mjs`、`work/flower-level-config.mjs` |
| U-03 | 总开关旧四态：未设置/空 = 旧路径（无守卫）；`"0"` = 全关；`"guard"` = 新闸门；其它值 = 未知模式，**fail-closed** 不发请求 | 必须 | `work/flower-upgrade-guard.mjs`（`classifyFlowerUpgradeGuardMode`） |
| U-04 | 【新实现要求】只实现 guard 语义且默认关闭；旧 `legacy` 默认放行与未知值回落均属【新实现不得直接继承】；新开关只有"关/开（guard）"两态，非法配置视为关 | 必须 | 旧默认 `legacy` 无守卫；通用规则 |
| U-05 | guard 默认门槛：保留金币 `minGold = 10000`、保留精华 `minEssence = 10`、每轮最多 `maxPerRun = 1`、每日最多 `maxPerDay = 1`、每日金币花费上限 `maxGoldPerDay = 10000`、最长回本 `maxPaybackDays = 3`、估算参数 `waterDropsPerDay = 720`、`sellPriceRate = 0.45` | 必须 | `work/flower-upgrade-guard.mjs`（`FLOWER_UPGRADE_GUARD_DEFAULTS`） |
| U-06 | 判定合取项：花在白名单 `FLOWER_UPGRADE_GUARD_WHITELIST` 内 ∩ 当前可下种（种子/解锁条件满足）∩ 单步每滴增产为正 ∩ 双口径回本天数合格（金币+精华成本按日产水滴、售价折算）∩ 升级后金币仍 >= `minGold`、精华仍 >= `minEssence` ∩ 轮额度、日额度、日金币上限均未满 | 必须 | `work/flower-upgrade-line.mjs` 注释与 `work/flower-upgrade-guard.mjs` |
| U-07 | 守卫拒绝（任一条件不满足）时产生 0 次写请求；拒绝原因可记录，不得"重试到通过" | 必须 | `work/flower-upgrade-guard.mjs`、`work/flower-upgrade-guard.test.mjs` |
| U-08 | 通过后走两阶段落盘（pending → dispatched/结果），**恰好发 1 次** `gs.cultivate.upgrade {flowerId}`；无论回包成功、业务拒绝还是结果未知，本次调用立即结束，**不回退旧候选循环**、不换下一个候选花再试 | 必须 | `work/flower-upgrade-line.mjs`（第 118–120 行注释）、`work/flower-upgrade-only-gate.mjs` |
| U-09 | 回包为业务拒绝（`errMsg`）后进入拒绝冷却，默认 `FLOWER_UPGRADE_REJECTION_BACKOFF_MS = 5 * 60 * 1000`（5 分钟，可被配置覆盖为 0）；冷却期内不发升级请求 | 必须 | `work/flower-upgrade-line.mjs` |
| U-10 | 结果不确定（超时/断线）时不得重发、不得换候选；只做权威回读/等待同步确认 | 必须 | 通用规则 |
| U-11 | 成功至少要有其一：等级上升（`afterLevel - beforeLevel > 0`）、金币扣减 >= `gldCost`、精华扣减 >= `eliteCost`；或单独权威回读确认等级提升。旧证据布尔为三者 OR，更严格新实现不得仅凭金币/精华扣减就认定升级成功（可能是其它消耗），须优先等级变化 | 必须（新实现更严） | `work/flower-upgrade-line.mjs`（`buildFlowerUpgradeEvidence`） |
| U-12 | 权威观察次数受限：旧 only-gate 说明"拒绝/异常/无成功壳零回读"，至多取 1 次权威 after（`gs.usr.lazySync`）；回读本身是读请求，受读取节流 | 必须 | `work/flower-upgrade-only-gate.mjs` 文件头注释 |
| U-13 | 日/轮计数台账必须有 pending 态与确认态，崩溃恢复只读账本与同步；pending 未被证实前占额度且阻塞重发 | 必须 | `work/flower-upgrade-guard-ledger.mjs`、`work/flower-upgrade-guard.test.mjs` |
| U-14 | 新实现默认关闭花升级（消耗金币+精华且旧默认路径无守卫）；完成新程序真实验证并通过产品确认后才开放 guard 模式 | 必须 | 通用规则；旧默认开启结论【待实机确认】 |

## 4. 协议与数据

| 用途 | 接口 | 参数 | 依据/验证 |
|---|---|---|---|
| 升级 | `gs.cultivate.upgrade` | `{ flowerId }`（正整数，来自候选） | `work/flower-upgrade-line.mjs`、`work/flower-upgrade-only-gate.mjs` |
| 权威回读（读） | `gs.usr.lazySync`（旧封装 `refreshLazySync`） | 无业务参数 | 仅 that-gate 流程使用，最多 1 次 |

**同步/配置字段**：`cultivateTot.cultivateMap[flowerId]` 的 `lvl`（旧兼容 `level`/`lv`）；金币来自 `garden-state.mjs` 的 `getGardenResourceStatus(sync).gold.count`；精华来自背包 `getItemCount(sync, eliteId)`；候选对象含 `flowerId, eliteId, gldCost, eliteCost` 及守卫计算所需产量/售价配置（`work/flower-upgrade-state.mjs`、`work/flower-upgrade-line.mjs`）。环境变量：`AUTO_HANDLE_FLOWER_UPGRADE`、`FLOWER_UPGRADE_GUARD_WHITELIST`、`FLOWER_UPGRADE_GUARD_MIN_GOLD`、`FLOWER_UPGRADE_GUARD_MIN_ESSENCE`、`FLOWER_UPGRADE_GUARD_MAX_PER_RUN`、`FLOWER_UPGRADE_GUARD_MAX_PER_DAY`、`FLOWER_UPGRADE_GUARD_MAX_GOLD_PER_DAY`、`FLOWER_UPGRADE_GUARD_MAX_PAYBACK_DAYS`、`FLOWER_UPGRADE_REJECTION_BACKOFF_MS`。

## 5. 默认值、开关、依赖与排序

- 旧总开关默认值：未设置 = `legacy`（无守卫自动升级，【新实现不得直接继承】）；`"guard"` 才启用上述门槛。默认门槛数值见 U-05。
- 轮/日金额计数以守卫账本为准（`work/flower-upgrade-guard-ledger.mjs`）；日切规则沿用旧账本的日键实现，具体日窗时区列入待核实。
- 候选来源：白名单在配置可用时优先；候选按旧 `getFlowerUpgradeCandidates` 枚举，但 guard 模式下**一次调用只评估到"首个通过"或"全部拒绝"为止，最多一次发送**。
- 排序依赖：先读权威同步与配置 → 成本与门槛估值（纯函数）→ 守卫判定 → 账本 pending → 发送 → 回读/同步确认 → 更新账本。花升级与分享奖励是两条独立链，升级成功不触发自动分享（分享另见文档）。

## 6. 失败、恢复、幂等

- **业务拒绝**：退出本次调用，记拒绝时间进入 5 分钟冷却；不尝试其它候选。
- **超时/断线/崩溃**：保留 pending/dispatched 不确定，不重发；重启后先读权威同步确认是否已升级及扣费，再决定解除阻塞；账本中未落定的 pending 计入当日额度。
- **重复同步**：等级已升且扣费已发生 → 记为已确认，不再次触发。
- **拒绝冷却**：仅业务拒绝进入；不确定不进入"冷却后重试"，而是保持不确定直到证据到位。
- **幂等键**：一次调用至多一个 `flowerId`，至多一个在途请求；不允许同轮改选其它花。

## 7. 在 Synvanta 里的纯 C# 落点（计划）

- 领域纯函数：`FlowerUpgradeCatalog`（读配置得到需求表）、`FlowerUpgradeCandidatePolicy`（候选枚举与可升级判断）、`FlowerUpgradeGuard`（门槛/回本/额度合取，返回允许或拒绝理由）、`FlowerUpgradeEvidence`（前后等级、金币、精华对比）。
- 协议：`gs.cultivate.upgrade` 请求 `{flowerId}` 与回包；读 `gs.usr.lazySync` 只用于确认。
- 动作：`UpgradeFlowerOnceAction`（两阶段意图 + 单次发送 + 可选一次权威回读）。
- 账本：`FlowerUpgradeDailyLedger`（日期键、轮/日计数、日金币、pending、拒绝冷却时间），迁移旧 JSON 仅作参考、不直接复用格式。
- 依赖：金币/精华资源读取器、时间权威、引擎动作槽、验证器。

## 8. 验收要求

1. **候选与门槛**：金币 `9999`（< 10000）或精华 `9`（< 10）时请求数为 0；升级后金币或精华会跌破底线的候选被拒；`maxPerRun`/`maxPerDay`/`maxGoldPerDay` 任一已满时请求数为 0；白名单外、不可下种、每滴增产非正、回本超 3 天的候选被拒（逐项用例）。
2. **单次发送**：构造多个可升级候选，单次调用只发 1 次请求；首个候选业务拒绝后不再尝试第二个。
3. **未知模式 fail-closed**：总开关为非法字符串（如 `"true"`）时请求数为 0；`"0"` 时请求数为 0；新实现无 `legacy` 放行分支。
4. **拒绝冷却**：业务拒绝后 5 分钟内再次调用，请求数为 0；不传/传 0 覆盖时按配置生效。
5. **成功确认**：回包成功但前后等级、金币、精华都无变化 → 不记成功，保持不确定并以 0 次额外写请求等待同步；等级 +1 或扣减达标但有其它模棱两可变化时，新实现以等级变化为确认依据。
6. **不重发**：模拟超时后重启，只读同步不重发；账本 pending 计入额度。
7. **回读上限**：guard 拒绝或异常路径不产生任何回读；允许路径至多 1 次权威回读。
8. **默认关闭**：新程序未验证前开关默认关且唯一事实来源。
9. **数值单测**：默认门槛常量与旧源码一致（10000/10/1/1/10000/3/720/0.45），5 分钟拒绝冷却常量一致。

## 8.1 当前实现进度（部分 SpendingGate、严格费用配置与只读成本连接）

- round41 新增 `FlowerUpgradeSpendingGate`：只允许精确 guard 开启，legacy/未知/空关闭；默认门槛常量与设置合法性校验；Evaluate 只评估当前金币/精华、扣费后保留线、本轮/本日次数、每日金币累计及溢出，返回原因和投影，不写余额。
- round42 新增 `FlowerUpgradeRejectionCooldown` 不可变内存记录与 `EvaluateWithCooldown` 显式前置：默认常量 now+5分钟，0覆盖不新增，未知/未决原样不写/不清，成功清空，非法时钟不变，溢出饱和；这只是状态转换原语，不分类真实错误/不持久化/不自动重试。
- round43 新增 `FlowerCultivateLevelReader` 严格只读 canonical cultivateTot.cultivateMap：正花ID/对象行/等级同义字段一致正整数；坏行隔离并记原因，空map known，缺/别名map unknown不回退。
- round59 新增严格 `FlowerUpgradeCostConfigReader`：实际读取解码 `c_flowerLvl`，唯一元数据 `$lvlMax`1..99；逐花逐级精确行须 fLvl 与id后两位一致，扣前为花ID且不重复；未满级须正金币与 [正精华ID,正数量]，满级行必须金币0且无 lvlUpCost；旧3字段基础行只校验并忽略，不用于升级。`TryGetUpgradeCost`仅精确命中返回，缺/坏不回退。26新测试，Rules341+Game63=404通过；旧仓库17/17历史解码快照实读 Available，均max20/5415费用行/285花（历史配置读取证据，非实机）。
- round60 新增 FlowerUpgradeCostProjector：只把权威cultivateMap健康等级行与严格c_flowerLvl费用按花/级精确连接，状态明确为 UpgradableCostResolved/MaxLevelReached/LevelOutsideConfiguredMaximum/CostMissing 并保留MapIssues；地图或费用配置不可用整投影不给成本，不把未持有花补入。3测试，Rules344+Game63=407通过。UpgradableCostResolved仅表示查到成本，不是余额/库存/白名单/增产/回本/守卫通过，更非发送许可。
- round61 新增 FlowerUpgradeInventoryReader：严格按data→usr→$usrTot用户容器，金币优先非空own gld，缺失/null才回退背包11；背包按bag→itemMap优先级选首个非空对象，选中坏包不跨源，精英按指定正ID own键非负整数，缺项/坏值未知不猜0；坏直接金币不回退。14测试，Rules358+Game63=421通过。仅合成输入、只读余额；未证明真实库存/新鲜度/账号，不与成本/保留门合取。
- round62 新增 FlowerUpgradeAffordabilityProjector：连接成本投影与严格库存，按候选给出 AffordableOnly/InsufficientGold/Elite/Both/BalanceUnknown/NotPriced；只有非满级且精确费用行才定价，缺坏金币或指定精华未知不猜0，保留MapIssues。AffordableOnly仅是名义费用可负担（相等也算），不涉及保留线/模式/轮日额度/冷却/白名单/增产/回本，非守卫许可。4测试，Rules362+Game63=425通过。
- round63 新增 FlowerUpgradeSpendingPrecheck：将名义可负担与既有部分SpendingGate组合，仅精确guard模式/有效设置/非负计数且AffordableOnly才检查保留/轮日/日金/可选冷却，通过仅SpendingPreconditionsPassOnly并携投影余额，拒绝沿用原原因；不修改冷却或计数。3测试，Rules365+Game63=428通过。
- round64 新增显式白名单守卫解析并接入SpendingPrecheck：逗号正十进制ID/trim/dedupe，null空白合法空列表全拒，`*`与前导0/符号/小数/空token等非法整组拒绝；预检须传有效白名单对象，空→全部whitelist-empty；非空须精确命中否则whitelist-miss（在成本/余额/spending之前），命中才继续原路径。15新增测试，Rules380+Game63=443通过。仍不读环境变量、不检查可下种/增产/回本、不持久/不发送。
- round65 新增 FlowerUpgradeProductionConfigReader：复用严格费用结构读取c_flowerLvl逐级正整生产指标与c_flower正基础gld（仅id=-1元数据跳过），缺坏整配置拒绝；TryGetLevel/BaseGold仅精确已知返回。历史17/17解码快照实读Available，均5700生产行/285花/基础金映射497..730条。19测试，Rules399+Game63=462通过。仅为后续增产/回本提供严格输入，未计算或放行。
- round66 新增 FlowerUpgradePaybackGuard：next 每滴净花必须严格大于current；按ceil(baseGold×SellPriceRate)与两种日净花增益，用BigInteger精确有理数判定两口径回本期均<=MaxPaybackDays，诊断小数不代表判定精度。边界108000通过/108001慢；未结合库存/可下种/白名单/余额/持久账。4测试，Rules403+Game63=466通过。
- round67 新增 FlowerUpgradePlantingGuard：1级必须背包正种子库存（已种植仍不够），更高级正库存或规范landMap已知种着该花即可；活跃行缺坏state/花ID/坏容器皆未知拒绝，缺库存不猜0、空行state0忽略。只读前置，尚未与增产/回本/SpendingPrecheck合取。10测试，Rules413+Game63=476通过。
- round68 新增 FlowerUpgradeGuardPreconditions：组合白名单/SpendingPrecheck/种植库存/增产回本，全部实现前置通过才 Passed=true，否则保留组件原因；整报告关闭默认且不选择/发送。3测试，Rules416+Game63=479通过。验证前仍默认关闭；Passed不是发送许可。
- round69 新增 FlowerUpgradeGuardSelector：仅消费前置合取报告，先校验无重复ID/假Passed/伪造通过状态，再按当前等级升序、花ID升序至多选第一个通过候选，输出全部通过/拒绝ID；全拒/未评估不选。仅只读选择，不写意图/预算/冷却、不调用派发、不防在途。3测试，Rules419+Game63=482通过。
- round70 新增 FlowerUpgradeEvidenceEvaluator：仅等级上升Confirmed；等级不变时金币或精华扣减>=费用只记DeductionsWithoutLevelIncrease旁证不确认；回退/未知/负余额/不足不确认，坏输入Unavailable。4测试，Rules423+Game63=486通过。纯数值，无权威标签/请求关联/持久确认。
- round71 新增 FlowerUpgradeAttemptRules 不可变单次尝试生命周期：Pending仅一次→Dispatched→Uncertain/BusinessRejected，仅Dispatched/Uncertain经显式ConfirmedLevelIncrease证据→Confirmed，其余观察保持原相位；终态/重复派发/跳步确认拒绝。纯内存，无持久化/并发锁/自动防重发保证。4测试，Rules427+Game63=490通过。
- round72 新增不可变纯内存日账规则：显式时区同日/日切清零、Prepare先累计attempts/gold并Pending、非Confirmed pending阻塞、仅InFlight可Settle、Confirmed解除。4测试，Rules431+Game63=494通过。无序列化/原子写前派发/恢复/互斥/自动落账，不构成真实耐久或防重发。
- round73 新增 FlowerUpgradeGuardLedgerCodec：version1/精确字段集严格JSON编解码，五种pending相位/计数/费用roundtrip，坏JSON/重复缺字段/错version/非整负零/未知相位拒绝。纯字符串，不文件IO/数据库/恢复接线。14测试，Rules445+Game63=508通过。
- round74 新增 Game层FlowerUpgradeGuardLedgerFileStore：显式路径严格JSON读取Missing/Valid/Invalid、临时文件同目录+File.Move覆盖写入、坏state不触碰文件；真实临时目录3测试跨新store实例读回Pending/InFlight。仅同实例lock无fsync/跨进程锁/自动恢复接线，未接引擎策略/发送。Game66+Rules445=511通过。

- round83 新增内存线程安全 FlowerUpgradeGuardRunCounter(TryRecordAttempt显式限额/ResetForNewRun显式重置)与FlowerUpgradeGuardRunEvidenceSource(组合内存run计数和真实冷却文件reader)。2测试含32并发cap3恰3、Reset、真实冷却读回；Game91+上轮Rules445=536证据。仍纯手动无持久/自动动作生命周期，未策略/执行/Host运行循环/发送。
- round82 新增 Host 显式可选 DI 注册 AddMyGardenWorldFlowerUpgradeGuardAdapters：只装配观察schema/normalizer、动作目录、前置评估器、验证器；不注册策略/执行器/传输/写状态/后台服务，未接Host工厂或Runtime循环。2项独立容器测试解析/单例/无策略/参数保护；Game89+上轮Rules445=534证据，不能视为完整可运行游戏宿主或发送许可。
- round81 新增 Game 显式文件拒绝冷却存储与 IFlowerUpgradeGuardCooldownReader：严格 JSON version1，显式 RecordBusinessRejection/RecordAuthoritativeSuccess 才持租约原子替换写，缺失为空/损坏抛异常不回退；接入 round80 文件状态源与引擎前置。4真实临时文件测试含新实例读回、损坏/锁阻断、引擎前置阻塞与清除恢复；Game87+上轮Rules445=532已有证据。账本与冷却分开非原子，无自动分类/成功接收接线/策略/执行器/Host/发送/实机。
- round80 新增 Game 只读 FlowerUpgradeGuardFileStateSource 接协调器文件日账到 IFlowerUpgradeGuardStateSource：真实时钟+时区读取，缺失为空、损坏null Unknown、pending阻断、Confirmed计数入纯前置；当轮次数/冷却由调用方 IFlowerUpgradeGuardRunEvidenceSource 提供，无写入或持久冷却。3真实文件合成测试，Game83+上轮Rules445=528已有证据；仍无策略提案/执行器/Host注册/协议发送或持久冷却实现。
- round79 新增内部ActionType mygarden.flower.upgrade、精确参数/预期等级与成本证据合同、IActionCatalog适配器及只读IActionVerifier：仅同ActionId且已处理整快照中严格健康花地图目标等级升高才确认，扣费不作成功证据；多花地图可定位唯一目标。3合成引擎对象测试，Game80+上轮Rules445=525已有证据；无策略/枚举/执行器/传输/Host注册/真实回包/实机，不证明扣款或到账。
- round78 新增引擎 IPreconditionEvaluator 适配器 FlowerUpgradeGuardPreconditionEvaluator：参数仅正 flowerId，精确 guard 模式、严格配置/白名单、一致规范投影，调用方只读状态源必须给与显式时区今日一致的耐久 ledger 与计数/冷却；Pending/InFlight、规则拒绝或策略关闭为 Unsatisfied，坏状态/时钟/投影/来源为 Unknown。3合成Game测试，Game77+上轮Rules445=522已有证据；仅只读评估，未Host注册/动作/策略/验证/预留/状态源接线/发送。
- round77 新增 Game 层引擎观察投影：FlowerUpgradeGuardGameContracts/Schema/Mapper/IObservationNormalizer 将完整 JSON sync 对象规范为单字段只读 GameState；拒绝重复键、非对象、错误来源/协议/类型、非规范文本及所有delta，反向可逆。仅引擎接口适配与3合成测试，Game 74+上轮Rules445=518已有通过证据；未Host注册、无策略/前置/验证/动作/发送或游戏字段资格验证。
- round76 新增可选独占 OS 文件租约：store.TryAcquireExclusiveLease 独占兄弟 .lock（FileShare.None/DeleteOnClose），协调器 Reserve/MarkInFlight/Settle 全程持租约，争用或不可用返回 lock-busy/lock-unavailable 且 State=null 不写账；释放后可预留。2真实临时目录测试覆盖持租约阻断/释放与24个新协调器并发预留恰1 Accepted、其余无部分写入、最终账本一致。Game 71+上轮Rules445=516已有通过证据；只验证本机同进程多句柄争用，未多进程/网络FS实测，无 fsync/自动恢复/引擎DB/先持久后派发/实机。
- round75 新增 Game 层 `FlowerUpgradeGuardLedgerCoordinator`：在通过显式路径构造的文件存储上协调日账读取、Prepare 预留、InFlight 推进和结算；显式时区日切，接受写入才返回成功，真实 I/O 异常返回 write-failed/State=null，损坏/缺失文件按严格状态拒绝或初始化。真实临时目录3测试跨四个新实例验证跨“重启”读回、Unknown 阻断、次日清零新预留、损坏文件不被覆盖和写入失败不假成功且清临时文件；Game 69+Rules 445=514 通过。当时仅实例内串行，round76补可选文件租约，未接引擎数据库/发送器、无 fsync/跨进程锁/自动恢复/真实派发。
- 未实现：账本/尝试写入引擎数据库并自动重启恢复、fsync/跨进程锁、原子“先持久后发送”接线、真实失败冷却落账、权威关联回执确认/重复观察处理、每轮计数持久化、动作参数构造/真实发送、Game/Host 或实机。

## 9. 未验证与待确认

- **回本天数"双口径"的具体公式**（金币口径与水滴口径、`sellPriceRate 0.45`、`waterDropsPerDay 720` 如何折算）未逐行核对【待核实】；新实现须在配方文档化后再启用。
- **"可下种"判定的具体来源**（种子库存、解锁等级还是配置表字段）未逐行核对【待核实】。
- **旧 `legacy` 默认路径**的确切选择规则（是否升级全部候选、是否有其它默认上限）未逐行核对；它无守卫、属【新实现不得直接继承】。
- **升级后实际收益/产出关系**：仅知旧守卫以配置估算；服务端是否还有其他升级前置（任务、道具种类）【待实机确认】。
- **旧证据 OR 判定**（扣费或等级任一为真）可能把其它消耗误判为升级成功，属旧实现缺陷倾向，新实现已收紧为等级变化优先。
- **日切时区**：旧守卫账本的日键实现未核对，【待实机确认】。
- **旧默认启用/实机验证状态**：旧文档/测试可能声称实测通过，属二手证据；新程序未验证，默认关闭。
