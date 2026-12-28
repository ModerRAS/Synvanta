# 分享奖励：玩法要求与限制

> 状态：重写需求 Draft。只读基线：旧仓库 `xjskp-sync-multi` main `7766d68`（核对版本 541.0.24）。【旧行为】不等于新程序已验证；旧注释中的实机结论只作二手线索。

## 1 玩法是什么

游戏用“分享/看视频”按钮给三类额外收益：升级弹窗的等级提升分享（`shareId=4`）、首次做出某个花艺品的分享（`shareId=6`）、培育成功后的分享（`shareId=7`）。旧自动化不调用真实分享 SDK，而是直接发 `gs.usr.share`，旧实现自己也把它列为绕过广告/分享链路的风险行为。

三者不是同一份额度：4 按当前等级一次、另有本地每日 3 次硬上限；6 按 `artId` 终身一次、另有本地每日 5 次；7 按 `flowerId` 一次、每日 3 次、单轮 1 次、失败冷却 30 分钟。服务端账本是第一权威，本地账本用于防止“发过了还发”。

## 2 自动化范围与非目标

- **范围**：三种分享奖励的候选判定、额度、冷却、写前意图、失败恢复和新 C# 落点。

- **非目标**：普通居民/花束订单视频、花架币种释放、其他 `shareId`、自动点击分享面板、真实社交平台分享、伪造广告/分享证明。`work/video-reward.mjs` 的分享 ID 总表不是本线白名单。

- **新实现边界**：先做 Fake/回放和契约测试。没有平台许可及新程序真实验证，不启用直发 `gs.usr.share` 写动作；默认关闭，不能用旧默认 true 直接迁移。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| S01 | 【旧行为】三项在旧默认投影均为 true；【新实现】三项默认全部 false，显式开启且验证通过才可写 | 必须（新） | `work/automation-settings-defaults.mjs`、`work/system/profile-settings-defaults.mjs`；旧实现绕过分享风险 |
| S02 | 等级分享只在可信观测到等级上升沿时考虑，首次只建基线；跳级只针对当前等级一次，不遍历历史 | 必须 | `work/level-up-share-reward.mjs` 头注释与规划器 |
| S03 | 每级至多一次、等级分享每日至多 3 次；同等级重复同步、重启、金额变化均不得解锁再次发送 | 必须 | `work/level-up-share-reward.mjs`（`LEVEL_UP_SHARE_DAILY_LIMIT=3`） |
| S04 | 花艺品首次分享按 `artId` 去重；单轮至多 1 次、每日至多 5 次；`makeList` 未知不发 | 必须 | `work/flower-art-first-share-state.mjs`、`work/flower-art-first-share-reward.mjs`、`work/flower-art-first-share-ledger.mjs` |
| S05 | 花艺品候选必须为“已制作、服务端未领、本地未尝试”；不得把新花瓶或重复制作当作新 `artId` | 必须 | `work/flower-art-first-share-reward.mjs`、`work/flower-art-first-share-ledger.mjs` |
| S06 | 培育分享只取 `status=2` 且 `isRecvShareRwd=0` 的已培育花；单轮至多 1、日 3、失败冷却 30 分钟 | 必须 | `work/cultivation-share-reward.mjs`、`work/cultivation-share-state.mjs` |
| S07 | 任何写请求前先耐久写 pending；写入失败不得发送；已发但无确定回执按结果未知阻塞，绝不重发 | 必须 | 旧两阶段设计见三模块；旧落盘失败仍放行的缺口不得继承 |
| S08 | 有 `$usrTot` 仅是可观察的余额更新，不等于本次到账；无 `$usrTot` 也不能当失败重试 | 必须 | `work/level-up-share-reward.mjs`、`work/flower-art-first-share-ledger.mjs`、`work/cultivation-share-reward.mjs` 的 `is…Awarded` |
| S09 | 已成功、被静默忽略、请求失败、状态未知均消耗该目标的“至多一次”资格；只有明确证明未派发才可解除意图 | 必须（新加强） | 防止把失败当重试许可；依据旧 pending 恢复思想 |
| S10 | 日志、数据库、报错不得包含凭证、账号 ID、昵称、完整同步包 | 不得 | 隐私底线；旧实现只输出有限状态 |
| S11 | 【旧行为，不是新动作白名单】表中所列 `gs.usr.share {opType:1,…}` 是旧程序绕过广告/分享凭证的做法；新实现无平台允许的分享完成流程与凭证时三项都不得发送，不能把旧协议形态当作开启依据 | 不得 | `work/garden-share-reward-line.mjs` 等旧模块；`video-rewards.md`；新实现红线 |

## 4 协议与数据

### 4.1 三种分享

| 玩法 | 设置键 | 请求 | 奖励配置口径 | 服务端判据/本地键 |
|---|---|---|---|---|
| 升级弹窗 | `claimLevelUpShareReward` | `gs.usr.share {shareId:4, ext:{opType:1,id:当前等级}}` | 旧配置注释：`c_share[4]` 水滴 5、元宝 5、金币 1000，日均上限配置 50 | 响应 `$usrTot`；本地 `claims` 按等级、`pending` |
| 首次制作花艺品 | `claimFlowerArtFirstShareReward` | 同接口 `{shareId:6, ext:{opType:1,id:artId}}` | `c_share[6]`：水滴 5、元宝 5、金币 1000；配置 `limit:999` 只是兜底 | `flowerArtTot.flowerArt.makeList` 减 `sRecvList`；本地 attempts/pending |
| 培育成功 | `claimCultivationShareReward` | 同接口 `{shareId:7, ext:{opType:1,id:flowerId}}` | `c_flower[flowerId].shareRwd`，旧注释示例精华×1、元宝×5、金币×1000；以具体配置为准 | `cultivateTot.cultivateMap[flowerId].status/isRecvShareRwd`；本地 attempts/pending/cooldown |

依据：`work/level-up-share-reward.mjs`、`work/flower-art-first-share-state.mjs`、`work/cultivation-share-reward.mjs`、`work/cultivation-share-state.mjs`、`work/garden-share-reward-line.mjs`。`opType:1` 是旧 PC 把分享按钮转视频分支的形态；新实现不得把它包装成真实用户分享。

### 4.2 状态与账本

- 等级：`runtime/system/level-up-share-rewards/<profileId>.json`，含等级 claim 记录、pending、尝试时间/结果；旧状态版本 1。花艺：`runtime/system/flower-art-share/<profileId>.json`，按 `artId` 记已尝试，保留上限 `MAX_KEPT_ATTEMPTS=500`。培育：`runtime/system/cultivation-share-rewards/<profileId>.json`，按 `flowerId` 记已尝试、`pending`、`cooldownUntil`。路径解析均见各模块/状态文件，显式路径优先。

- 服务端账本：等级奖励由服务器按当前等级一次性处理，旧注释称历史等级与重复请求 `ok:true` 却无 `$usrTot`、不到账；花艺由 `sRecvList` 记录已领；培育由 `isRecvShareRwd` 记录。三者都不是“本地发过就算服务器已到账”。

- 规范化设置：旧 `claimLevelUpShareReward/claimFlowerArtFirstShareReward/claimCultivationShareReward` 缺省按 true；`work/system/profile-settings-merge.mjs` 接受显式布尔值。新实现须用单一默认表，缺省/损坏即关，UI 与决策同源。

## 5 默认值、开关、依赖与排序

- **旧实际默认**：`work/automation-settings-defaults.mjs` 三项 true；`work/system/profile-settings-defaults.mjs` 也 true，且进入默认开白名单。**新默认**：三项 false；逐项显式 opt-in。

- **旧文档冲突**：`work/level-up-share-reward.mjs` 文件头仍写“默认关闭（claimLevelUpShareReward=false）”，与真实默认表和投影 true 矛盾。属于注释过期，不能据此声称旧运行默认关；新实现不得复制双口径。

- 等级推荐顺序：读取受信当前等级与同步 → 若没有上轮基线只保存 → 只有上轮等级低于本轮才形成一次候选 → 每日上限/等级去重/开关 → 写 pending → 请求。客户端“升级弹窗刚关闭”无法由协议可靠证明，新实现不以它作为发奖前提；旧注释称升级 26 小时后仍可试。

- 花艺排序：先证明 `makeList` 与 `sRecvList` 可读，再做集合差和本地已尝试差；候选稳定排序（避免每次换目标绕过单轮限制），取首个。每日计数包含成功、失败与未知的已尝试，不因失败返还额度。

- 培育排序：先恢复 pending，再判开关、账本、失败冷却、候选、每日额度；取首个候选。每日计数按尝试而非成功计数，否则失败可无限刷。

- 额度优先级：服务器已领/不可领 > 本地 pending/未知 > 本地终止/冷却 > 每日上限 > 单轮上限 > 候选资格。任何一层不确定都不能降级成“换一个花/升级历史再试”。

## 6 失败、恢复、幂等

- **等级**：旧探测注释称，同等级第二次、历史等级响应 `ok:true` 但只有任务/分享账本、无 `$usrTot`，视为静默不到账；不能把 `ok:true` 当成到账。旧注释说每级一次、跳级只领当前级、不遍历历史、每日最多 3、只发当前升级窗口。

- **花艺**：候选账本未知即零请求；无候选不写。首次发送前写 pending；成功后记 attempts 并清 pending；请求报错仍记该 `artId` 已尝试且清 pending，换其他候选受每日上限约束。启动发现 pending 转“已尝试、结果未知”，不重发。依据 `work/flower-art-first-share-reward.mjs`、`work/flower-art-first-share-ledger.mjs`。

- **培育**：同构两阶段；失败记冷却 30 分钟且该花仍算已尝试；pending 恢复优先于额度、开关和候选，不重发。依据 `work/cultivation-share-reward.mjs`。

- **不得直接继承的旧缺口**：旧代码存在只警告不拦截的落盘路径（尤其状态保存失败是否阻止请求、清理 pending 与记 attempts 是否在同一耐久提交中）。新实现必须把“建立唯一意图 + pending”做成同一原子耐久事务，提交成功才允许网络派发；结果提交失败保留 pending，重启后只阻塞。

- 【新实现要求】超时/断开/进程退出/无法关联回执都进入 `ResultUnknown`，不是 `FailedCanRetry`。同目标第二次动作必须在持久层被唯一键拒绝，即使上层策略错误也被数据库挡住。对同一个账号按跨游戏通用规则串行写，禁止并发双发。

- 【新实现要求】每日边界用受信游戏日，不以未校准的本机时间猜测。旧三模块使用本机日期键；跨时区/跨日重置需以同步周期标记或服务器时间为准。冷却是额外刹车，不能覆盖服务端已领状态。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- 资产：静态解析 `c_share`、`c_flower` 中奖励与额度，保留版本、来源哈希、未解析字段清单；不执行旧 JS。

- 领域模型：`ShareRewardKind { LevelUp, FlowerArtFirst, Cultivation }`，统一 `ShareTarget`（等级/artId/flowerId）；四种不可互换的账本来源：服务端快照、`attempts`、`pending`、`cooldown`。

- 纯决策函数：输入快照、上轮观测、设置、时间、耐久状态，输出 `Skip(reason)` 或 `Dispatch(Intent)`；不直接做 IO/网络，便于穷举单测。

- 持久化/动作：每账号 SQLite 保存观测、意图、回执、终态；意图插入与状态转换同事务。动作层为白名单 RPC；核实分享凭证前生产组合不注册写动作，仅 Fake 验证。

- UI/诊断：分别显示旧默认、新默认、是否验证、可观察的服务端账本、本地未知阻塞；不可把 `ok` 回包或本地 pending 显示成“已到账”。

## 8 验收要求

1. 默认/开关：三项默认零请求；单独开 4/6/7 只允许对应玩法；缺配置、损坏、非布尔不打开。

2. 等级：首次观测最高级仅存基线；N→N 不写；N→N+1 仅一次；跳两级仅当前级一次；历史等级不补；每日 3 次硬顶；未确认后再同步不写。

3. 花艺：无 `makeList`/`sRecvList` 不写；已领 artId、本地已尝试、重复制作排除；多个候选单轮只选稳定首个；跨 5 次停；失败也消耗尝试次数。

4. 培育：`status=1`、`isRecvShareRwd` 非 0/1 或缺失不写；日 3、单轮 1；第 1 次失败后 30 分钟内零请求，其他花也不能绕过冷却。

5. 幂等故障矩阵：写意图前崩溃、意图提交后崩溃、发送超时、回包丢失、`ok:true` 无 `$usrTot`、落盘失败、进程重启；各注入两次均至多一个网络请求，结果未知不自动解除。

6. 服务端已领优先：即便本地账本为空/丢失/回滚，只要权威同步标记已领就零请求；本地显示次数耗尽时即便服务器还有额度也不得自动再发。

7. Fake 集成覆盖跨日、跨时区、服务器时间不可信、设置热更新、重复调度、两处同时触发；验证无凭证/昵称/账号 ID 泄漏、无真实网络。未新实测前不宣称真到账。

## 8.1 已落地（round345）

- `MyGardenWorld.Host/ShareRewardAttemptHostComposition.cs`：分享奖励尝试账本 Host 组合，仅注册配置与 `ShareRewardAttemptFileStore` 单例；不注册 IStrategy/执行器/传输/回执发送，不发送。

## 9 未验证与待确认

- 本任务只读旧源码/注释，未运行旧测试或程序，未连接真实游戏；旧注释中的 9905/2026-12-21 实测不代替新验收。

- 等级分享当前等级是否仍可领、服务器按账号/等级/活动期哪一维去重；跳级后当前级奖励的具体含义【待实机确认】。

- 花艺本地日上限 5 与远端注释 `limit:999` 并非同值；新实现保留更严格的本地 5，是否需运营配置化以及跨日时点待确认。

- 培育 `shareRwd` 是否所有花一致、状态 2 的精确含义、30 分钟失败冷却是否造成跨日公平性影响未实测；不可把示例奖励写死为常量。

- 三模块是否都使用 `$usrTot` 作为发奖唯一可观察信号、是否存在只部分发奖/异步到账，旧代码证据不足【待实机确认】。

- 直发分享/看视频绕过平台流程【新实现不得直接继承】；旧文件对风险、默认值的描述有自相矛盾处，本文以实际默认表与决策代码为准，冲突留待上游修正。

## 10 当前实现进度（round84）

- 已落地纯 Rules：`ShareRewardSettings` 三线独立显式开关默认全 false，未知枚举不开启；`LevelUpShareObservationRules` 只依据可信等级观测建模首次基线、严格升高仅当前级一次、重复/回跳不产候选、回退不降基线、非法值 fail closed。3项新规则测试，完整 Rules 448 + Game 91 = 539 项本轮通过。
- 未落地：本模块不解析配置、不读取真实同步、无本地/服务端账本、无花艺/培育候选、无 pending/日上限/冷却/回执分类、无 Game/Host 接线或发送器。尤其没有真实分享 SDK 或凭证验证，仍禁止直接分享/广告绕过；当前不得视为任何一条分享奖励已可运行或实机可用。
- round85 增补：纯 `ShareRewardSettingsParser` 只接受缺键/JSON布尔，三键任一坏类型整组 invalid 且全关；纯 `LevelUpShareEligibilityRules` 组合显式开启、严格等级观测、今日计数<3、已知非重复本地已尝试集合、无pending/冷却，全部满足仅输出 Eligible+CandidateLevel，不构造请求或动作。新增2测试；完整 Rules 450 + Game 91 = 541 本轮实际通过。状态与计数仍由调用方提供；配置加载/权威同步解析/持久账本/自动计数与落盘/回执/GameHost/平台凭证/发送仍缺，未把纯规则当授权。
- round86 增补：纯花艺首次资格与培育资格按调用方提供集合/已解码字段评估；花艺要求 made/serverReceived/locallyAttempted三集合已知，合法候选为未领未尝试的最小ID，单轮1/日5；培育仅精确status=2且isRecvShareRwd=0、未尝试的最小flowerId，单轮1/日3/失败冷却30分钟常量，pending/未知/坏集合fail closed。3新测试；本轮完整 Rules 453 + Game 91 = 544 实际通过。尚未解析真实makeList/sRecvList/cultivateMap或写持久账本，自动消耗尝试/恢复/冷却/回执、GameHost、平台凭证与发送全缺，仍不调用任何分享或广告流程。
- round87 增补：纯内存 `ShareRewardAttemptRules`/`ShareRewardAttemptLedger` 建模预留即消耗目标及日预算、Pending→InFlight→已知终态或Unknown；成功/业务拒绝不返还，Unknown保持阻塞；`RollToDay` 显式只前移无pending账本并仅清今日次数，保留内存终身Consumed目标。3新测试；本轮完整 Rules 456 + Game 91 = 547 实际通过。无编解码/文件/SQLite/时钟/自动转移/证据验证/资格串联/Host/平台凭证/发送；CreateEmpty仅初始用，Unknown无自动跨日放行，仍未持久防重发或实机可用。
- round88 增补：`ShareRewardAttemptCodec` 对账本做严格version1字符串编解码，精确字段/整数/kind/phase/Consumed唯一/pending归属校验，坏类型与坏状态拒绝不抛解码异常、不修复；2新测试；本轮完整 Rules 458 + Game 91 = 549 实际通过。仍无文件/SQLite、锁/原子写/fsync、恢复、自动日期/状态转换、证据分类、Host或发送接线；序列化不是可运行授权。
- round89 增补：Game `ShareRewardAttemptFileStore` 显式路径经严格codec读写、缺失/有效/损坏三态，Write先验坏状态不碰文件、同目录临时文件+Move覆盖、finally清理；可选独占 `.lock` FileShare.None 租约需调用方自行全程持有，Write不自动取得。3项真实临时目录测试跨store重载/显式滚动保留Consumed、损坏不改/坏状态不建目录、租约争用/释放。本轮完整Game94通过+上轮Rules458证据=552。仍无持久协调器/事务/自动状态变化/fsync/策略/Host/凭证/发送，租约/存储不是授权或实机防重发。
- round90 增补：`ShareRewardAttemptCoordinator`显式文件上在独占租约内合取Read→既有纯转移→Write；Reserve缺失初始化，终态/Unknown/日滚持久跨新协调器读回，业务拒绝消耗资格但释放pending，Unknown阻塞且拒RollToDay；租约争用/损坏/非法输入不写，写失败State=null。3组真实临时目录测试；本轮完整Game97通过+上轮Rules458证据=555。仍不验证结果证据、不自动转移/派发、无Host/凭证/分享发送；记录的尝试不等于平台分享完成或许可。
- round91 增补：纯 `ShareRewardCultivationCooldown` 值记录，仅显式业务拒绝按固定30分钟延长 max 截止（饱和）；Unknown/Pending保持，权威成功才清空；过期只影响 IsBlocked 不改值，无效记录/非正时钟 fail-closed。2新Rules测试；本轮完整 Rules460+Game97实际=557。未接入尝试账本/资格bool、无持久编解码、自动分类/调用、Host或发送，仍不解除平台凭证禁令。
- round92 增补：Game `ShareRewardCultivationCooldownFileStore` 显式路径严格两字段version1 JSON，Read三态，Write坏值不碰文件/临时替换；显式RecordBusinessRejection(now>0)经.lock独占租约持久max+30min，RecordAuthoritativeSuccess清晰清空，争用/损坏/写失败不假成功且不改原文件；3项真实临时目录测试跨新实例边界/延长/清空/坏文件/锁。本轮完整Game100通过+上轮Rules460证据=560。仍与账本/资格分开无事务，无自动分类/调用/凭证/发送，记录成功仅是内部冷却。
- round93 增补：培育资格新增纯重载直接接收ShareRewardCultivationCooldown?与now；开启时冷却缺失/无效unknown、now非正clock-invalid，有效用IsBlocked并保留过期边界不改存储值。旧人工bool重载仅兼容保留。1新Rules测试；本轮完整Rules461+Game100实际=561。重载尚不读round92文件/不接账本协调器/不自动清冷却或派发，纯评估不等于平台允许。
- round94 增补：Game `ShareRewardCultivationPrecheck`只读组合显式尝试账本协调器与冷却文件到培育纯资格：验证开启/时钟、账本kind/day/计数、冷却损坏未知；Pending、已消耗目标、业务拒绝后冷却显式文件、过期边界、跨日必须显式RollToDay均用3项真实临时文件测试验证；本轮完整Game103通过+上轮Rules461证据=564。不持跨文件租约/非一致快照，不自动写状态/清除冷却/解析真实同步/策略Host/凭证/发送；预检通过仍不授权。
- round95 增补：Game `ShareRewardFlowerArtPrecheck`只读组合持久尝试账本和调用方给的made/received集合到花艺首次纯资格；验证开关/时钟/账本kind-day-run/Pending-Unknown，已消耗目标来自账本，Pending或业务拒绝后的目标不能再选，同run1限与显式RollToDay，缺失为空/坏账本阻断。3项真实临时文件测试；本轮完整Game106通过+上轮Rules461证据=567。无真实同步解析/自动预留或回执/分类/调度/Host/合法凭证/发送，候选不是平台许可。
- round96 增补：Game `ShareRewardLevelUpPrecheck`只读组合持久账本与等级纯观测/资格，账本Consumed作已尝试等级，AttemptsToday与Pending/Unknown参与；基线/观测仍调用方输入不持久。3项真实临时文件测试覆盖缺失空账、确认消耗与新run、第3次日限、Unknown拒滚、显式RollToDay保留历史、错kind/坏账本；本轮完整Game109通过+上轮Rules461证据=570。无自动基线/回执/分类/调度/Host/凭证/发送，候选不授权。