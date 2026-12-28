# 珍珠：玩法要求与限制

> 实现状态：仅珍珠每日免费纯规则落点（默认禁用单动作预检）；无持久尝试账本、Game/Host、发送/回执、雇佣/地块收取/视频实现。

本文覆盖珍珠收取、珍珠雇佣、每日免费珍珠、探索免费雇佣与 video 入口的边界。

## 1 玩法是什么

珍珠是花园里的稀缺资源，旧代码中至少有四条彼此独立、不能混为一谈的入口：

| 入口 | 做什么 | 旧代码位置 | 资源性质 |
| --- | --- | --- | --- |
| 珍珠地块产出收取 | 珍珠地块可收时一次性收取 | `work/pearl-state.mjs` 的 `recvOneKey`；`work/garden-pearl-line.mjs` | 收取自己的产出，不直接花付费货币 |
| 每日免费雇佣道具 | 服务端账本显示今日尚未领时领取一次 | `work/garden-pearl-line.mjs`；受控单条门 `work/pearl-daily-free-gate.mjs` | 零支付领取，但仍是写请求 |
| 世界推荐雇佣 | 在推荐玩家中挑选对象，消耗「珍珠雇佣书」 | `work/pearl-state.mjs` 的 `getAutoPearlActions`；`work/garden-pearl-line.mjs` | 消耗库存道具；书可由付费/活动获得，不能当无限免费 |
| 看视频领珍珠 | 独立的视频/分享入口，声称观看后领固定珍珠 | `work/video-reward.mjs`、`work/video-reward-interfaces.mjs` | 外部广告权益，是否成功、额度与是否消耗均未经本次核实 |

【旧行为】`PEARL_IFACES` 共七个接口：`recvDailyFree`、`getRecommendList`、`getHireStateByUids`、`refresh`、`gs.pearlPlace.hire`、`gs.pearlPlace.recv`、`gs.pearlPlace.recvOneKey`。`refresh` 是刷新珍珠雇佣状态，不是视频入口，也不是花费元宝的商店刷新。

【新实现要求】先做只读状态与账本，再讨论写；珍珠视频、每日免费、雇佣三条写线分别设开关，不能因同属「珍珠」共用一个粗粒度开关。

## 2 自动化范围与非目标

- 范围：读取珍珠总览、地块状态、雇佣书数量；在明确开启并确认账本后收取已成熟珍珠、领每日免费、按预算雇佣推荐对象。
- 非目标：不自动兑换、不自动购买雇佣书、不重建世界推荐列表、不自动点击或模拟观看广告、不伪造广告完成凭据、不发任何网络请求。
- 【新实现要求】默认关闭所有珍珠写动作，包括 `recvOneKey`、`recvDailyFree`、`hire` 与视频领取；只有对应玩法完成新程序实机验证后才允许开启。
- 【待实机确认】视频入口与游戏内直接收珍珠是否互斥、是否计入每日次数、是否要求真实广告 SDK 回调；旧注释与规格均不足以证明 PC 端可成功领取。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| PL-01 | 白名单只列 `PEARL_IFACES` 七项；新实现写路径只准使用 `gs.pearl.recvDailyFree`、`gs.pearlPlace.recvOneKey`、`gs.pearlPlace.recv`、`gs.pearlPlace.hire`、`gs.pearl.refresh` 中已逐项验证者，读接口不得产生副作用 | 必须 | `work/pearl-state.mjs` 的 `PEARL_IFACES` |
| PL-02 | 收取前必须服务端状态显示存在可收珍珠（`canRecvNum > 0`）；领取数量只用于记账，不能凭本地估算认定到账 | 必须 | `work/garden-pearl-line.mjs` 的 `recvOneKey` 条件；【新实现要求】 |
| PL-03 | 每日免费仅当珍珠账本存在、`canRecvDailyFree === true`、`recvDailyDate` 可解析且不是本地今天三个条件同时成立时才可计划；缺字段、空值、非法日期一律不领 | 必须 | `work/pearl-state.mjs` 的 `summarizePearlStatus`；`work/pearl-daily-free-gate.mjs` |
| PL-04 | 受控每日免费门每次运行最多领 `1` 次；仅允许单一接口 `gs.pearl.recvDailyFree {}`，成功后最多一次配对的 `gs.usr.lazySync` 核验，不得循环重试 | 必须 | `work/pearl-daily-free-gate.mjs` 的 `PEARL_DAILY_FREE_ONLY_MAX_CLAIMS_PER_RUN`、`PEARL_DAILY_FREE_ONLY_ALLOWED_IFACES`、`PEARL_DAILY_FREE_ONLY_PAIRED_SYNC_IFACE` |
| PL-05 | 雇佣只能以世界推荐列表中的候选为对象；没有推荐列表时旧代码会调用推荐拉取，新实现不得在未确认该拉取只是只读前自动调用，更不得自行构造候选 UID | 必须 | `work/garden-pearl-line.mjs`；`work/pearl-state.mjs` 的 `getAutoPearlActions` |
| PL-06 | 已处于雇佣中或休息期（其他雇佣结束时间加配置休息秒数仍晚于当前）的候选必须排除；本地时间不可信时不雇佣 | 必须 | `work/pearl-state.mjs` 的 `buildUnavailableRecommendUids`；`summarizePearlStatus` |
| PL-07 | 雇佣书数量必须已知；已知数量小于或等于保留数时停止。保留数默认 `5`，由设置 `pearlHireItemReserveCount` 提供，旧环境兜底同为 `5` | 必须 | `work/automation-settings-defaults.mjs`；`work/pearl-state.mjs` 的 `DEFAULT_PEARL_HIRE_ITEM_RESERVE_COUNT` |
| PL-08 | 雇佣书数量未知（缺失/非有限数）时禁止雇佣；不得沿用旧代码「数量为空则跳过保留判断」的宽松分支 | 不得 | 【新实现不得直接继承】`work/garden-pearl-line.mjs` 只在 `hireItemCount != null` 时判断保留 |
| PL-09 | 每轮雇佣次数默认上限 `4`，可由 `PEARL_MAX_HIRES_PER_CYCLE` 给出非负整数覆盖；新实现不得取消上限，也不得把判定为 `submitted` 的派发从消耗额度中扣除 | 必须 | `work/automation-settings-readers.mjs` 的 `getPearlMaxHiresPerCycle`；【新实现要求】 |
| PL-10 | 每次只规划一次雇佣；派发后结果不明、失败或「等待服务端刷新」时立即停止本轮，不继续换候选消耗雇佣书 | 必须 | 【新实现不得直接继承】旧 `while` 在 `submitted`/`failed` 且次数未满时会继续；`work/garden-pearl-line.mjs` |
| PL-11 | 只有能证明本次对象的 `laborUid === dstUid` 或权威账本明确扣书并进入雇佣，才可记成功；旧代码「只要有 `laborUid` 与 `laborEndTime` 即 hired」不足以归因 | 必须 | 【新实现不得直接继承】`work/garden-pearl-line.mjs` 的 `hired` 判定 |
| PL-12 | 不得以本地把书数减一代替服务端扣书；请求回包后旧代码即使 `failed`/`amulet-blocked` 也会本地减一，导致后续预算偏保守或失真 | 不得 | `work/garden-pearl-line.mjs` 派发后 `setLocalBagItemCount`；【新实现要求】 |
| PL-13 | 服务端报雇佣书不足时本轮停止，只允许重读库存，不得继续尝试其他候选 | 必须 | `work/garden-pearl-line.mjs` 的 `server-hire-item-shortage` 分支 |
| PL-14 | 视频领珍珠与每日免费、雇佣互不替代；视频领取必须独立开关、独立额度记录、独立核验；不能把视频入口的「观看成功」直接当珍珠到账 | 必须 | `work/video-reward.mjs` 的 `VIDEO_REWARD_SETTING_ENTRIES.claimPearlVideoReward`；【新实现要求】 |
| PL-15 | 旧默认值 `claimPearlVideoReward: true` 不得继承为新默认开启；本次只核实到旧默认值，未核实到可继承的旧实测证据与频道/SDK 能力证明 | 不得 | `work/automation-settings-defaults.mjs`；【新实现不得直接继承】 |

## 4 协议与数据

- 读取：推荐列表 `gs.pearl.getRecommendList {}`；按 UID 查雇佣状态 `gs.pearl.getHireStateByUids { uids }`，`uids` 仅来自当前推荐列表。旧线在缺少推荐列表时请求前者；两者是否绝对无副作用需实机确认。
- 每日免费：请求 `gs.pearl.recvDailyFree {}`；核验可配对一次 `gs.usr.lazySync`。门状态含阶段、基线、`recvDailyDateMs`、`hireItemId`、`hireItemCountBefore`、`rewardItemId`、奖励增量、配对接口、是否确认及领后 `canRecvDailyFree`，持久化目录名为 `pearl-daily-free-gate`，状态版本 `1`。
- 珍珠总览：`sync.pearlTot`；地块表 `placeMap` 由静态配置与账本合并。可收字段 `canRecvNum`，雇佣书 `hireItemId`、`hireItemCount`，每日免费字段 `canRecvDailyFree`、`recvDailyDate`。
- 雇佣动作由 `getAutoPearlActions` 生成，类型 `hire`，接口 `gs.pearlPlace.hire`；具体参数键以现有动作构造为准，本文只确认动作含 `placeId`、`dstUid`、`iface`、`args`，不据二手规格补字段。
- 视频：`VIDEO_REWARD_SETTING_ENTRIES.claimPearlVideoReward` 标识 `kind: share`、`shareId: 10`、设置键 `claimPearlVideoReward`、旧环境键 `AUTO_CLAIM_SHARE_PEARL`。它与商城礼包视频的 `kind: giftbag` 分属不同机制。
- 【待实机确认】旧注释声称入口 10 为「珍珠×500，日 2」；本次只在源码注释读到，未用真实游戏、旧测试或权威服务端回包验证，不能当新实现额度常量直接使用。
- 【新实现要求】持久化动作须含候选来源、雇佣前书数、保留数、名额、回执、前后地块与库存证据、结论与停止原因；不保存账号标识、昵称或令牌到文档与日志样例。

## 5 默认值、开关、依赖与排序

- 账号设置默认值：`pearlHireItemReserveCount: 5`、`claimPearlVideoReward: true`（仅旧默认，见 PL-15）；默认值唯一来源是 `work/automation-settings-defaults.mjs`。
- 旧总开关：`garden-pearl-line.mjs` 当 `AUTO_HANDLE_PEARL=0` 时跳过整条珍珠线；环境变量缺省时旧线可执行。新实现所有珍珠写动作默认关闭，采用明确的规范化设置项。
- 旧节奏：`pearl: 5 * 60 * 1000` 毫秒出现在默认调度表中；这是旧调度间隔，不是游戏规定的刷新冷却，新实现不得据此求最大轮询频率。
- 旧受控每日免费门仅限 `AUTO_ONLY=pearl-daily-free`、`ACTION=auto-loop`、`MAX_CYCLES=1`，并要求显式安全队列环境；队列检查下限 `3000` 毫秒、剩余槽位要求 `4`、队列上限范围 `7..8`。这些是旧运行器护栏，不是游戏限制；新实现应吸收「单次受控运行、先检查其它写队列」的原则。
- 旧特殊模式 `cyclicNoteTargetOnly` 把每轮雇佣上限改为推荐列表长度、保留数改为 `0`；【新实现不得直接继承】这绕过了默认 `4` 次与保留 `5` 张的保守边界，若业务确需支持须单独立项实测。
- 建议顺序：刷新/读取总览 → 若当日未领且门通过，领取每日免费并等待确认 → 收取已确认可收珍珠 → 最后才考虑雇佣。雇佣不得排在确认库存之前；视频领取独立调度，不插入本条自动序列。

## 6 失败、恢复、幂等

- 每次写前落盘动作 ID、接口、参数、派发前书数/可收数、计划依据；一次动作最多派发一次。超时或连接断开不能证明未发出，只能保持 `Pending` 并只读核验。
- 免费领取：幂等键可按本地日与账号作用域生成，但服务端可能跨零点、跨时区；最终以 `canRecvDailyFree` 与 `recvDailyDate` 收敛为准。本地日期不明时宁可不领，不重复尝试。
- 雇佣：拒绝理由与结果分开记录；`amulet-blocked`、`failed`、`submitted` 都不是已雇佣，也不能自动变为下一次尝试的许可。重启用新快照重新判断，但不重发旧派发。
- 库存核验：旧代码在雇佣书不足时刷新库存并人为把本地书数设零；新实现只重读，不篡改权威快照。若重读仍显示有书但回包称不足，应记为来源冲突并停写。
- 【待实机确认】护符拦截是否仍扣书、失败是否返还书、雇佣扣书发生在派发时还是结算时；未见真实账本前不得按任何假设自动补偿或重试。
- 视频：外部播放、回调、发奖是多个阶段；播放中断或回包不明时不重播、不重领，记录到待确认。若新实现无法确认广告状态，则不实现该写路径。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- 领域值对象：珍珠总览、地块雇佣状态、每日免费资格、雇佣书库存、保留数与轮次预算；解析与资格判断为无 I/O 纯函数。
- 策略：雇佣候选过滤与授权、保守结果分类器（成功/拒绝/待确认）、每日免费单次计划器；不读取环境变量或系统时间，一律由注入的时钟与设置提供。
- 运行时：动作目录按接口分组限制参数形状；通用单次派发器负责耐久意图与回执；核验器只读关联快照。
- 持久化：珍珠线、每日免费门、视频权益各自独立记录，共用审计事件格式；重启恢复只做核验与重新规划，不自动重放旧派发。
- 边界：视频广告能力若无法在纯 C# 中可靠核验，应保持在计划/未启用，不得用模拟点击或猜测回调替代。

## 8 验收要求

- 每日免费：`canRecvDailyFree` 为 `false`、缺失或非布尔，或 `recvDailyDate` 为空、非法、等于本地今日时，计划器均返回零动作与具体拒绝原因；满足条件时一运行最多生成一个 `recvDailyFree {}`。
- 每日免费失败注入：派发后超时只做一次配对核验、不重发；奖励增量无法与账本关联时不标确认；跨本地日重启不重复领取同一服务端已领日期。
- 雇佣预算：库存 `6`、保留 `5` 时零动作；库存缺失/非数字零动作；库存 `10` 保留 `5` 最多计划不超过 `4` 次且实际只派发一次，后续必须等待核验。
- 候选：推荐列表为空、候选均在休息期、候选已在雇佣中时零动作；本地时钟缺失时不进入雇佣。
- 结果：`laborUid` 不是本次对象、仅出现任意 `laborUid` 与 `laborEndTime`、回包无字段三种情形都必须判待确认或失败，不能记成功；`submitted` 后本轮不再发第二次雇佣。
- 费用与库存：模拟失败、护符拦截、书不足均不得改动权威快照中的库存；不得生成补偿、再次雇佣或别的候选计划。
- 视频分界：关闭视频步骤时，每日免费与雇佣计划不受影响且不生成视频请求；打开视频开关但无可信广告状态时仍不产生写请求。

## 8.1 当前实现进度（纯规则）

- `MyGardenWorld.Rules/Pearl/PearlDailyFree.cs`：`PearlDailyFreePlanner.Plan(sync, policy, nowUnixMs, timeZone)` 默认禁用；仅读取 `pearlTot.pearl.recvDailyDate`。显式时区换算本地日后，日期缺失/非显式偏移/坏数字/与本地今日同日均阻断；只有有效历史日期且非今日生成唯一 `gs.pearl.recvDailyFree {}` 建议。
- 说明：旧同步账本没有原始 `canRecvDailyFree` 字段；旧 `summarizePearlStatus` 由账本存在且 `recvDailyDate` 不在本地今日算出该布尔。新实现保持同一派生含义并要求日期可解析；零动作/单动作上限成立，但不持久化尝试、不发请求、不确认到账。
- `MyGardenWorld.Rules/Pearl/PearlDailyFreeReceipt.cs`：`PearlDailyFreeReceiptVerifier.Verify(baseline, afterSync, timeZone)` 为无状态纯账本日期证据。仅 after `recvDailyDate` 显式有效、严格晚于基线日期、且换算到显式时区后等于基线派发本地日才 `Confirmed`；同日/次日/未推进/坏日期/无效基线均不确认。它不核奖励库存、不持久化、不拉配对 `lazySync`、不触发重试或发请求。
- `MyGardenWorld.Rules/Pearl/PearlHireBudgetRules.cs`：雇佣预算纯门（PL-07~PL-09）：保留数默认 `5`、每轮上限默认 `4`；库存未知一律阻断，库存 `<=` 保留数阻断，已规划数达到上限阻断，负数或超规划输入无效。只决定是否可规划一次雇佣，不读快照、不派发、不本地扣书。
- `MyGardenWorld.Rules/Pearl/PearlHireCandidateRules.cs`：雇佣候选过滤纯规则（PL-05/PL-06）：仅以传入的推荐列表 UID 为候选；雇佣中、休息期（上一雇佣结束时间加休息秒数仍晚于当前）或状态未知者排除，重复 UID 只计一次；本地时间不可信（`nowUnixSeconds` 缺失/负数）或休息秒数负数时阻断；只选第一个可用候选，不拉取推荐列表、不构造 UID、不派发。
- `MyGardenWorld.Rules/Pearl/PearlHireReceiptRules.cs`：雇佣回执纯评估（PL-10/PL-11/PL-13）：仅 `laborUid` 匹配规划 UID 且结束时间正，或权威账本扣书恰好 −1 且进入雇佣，才确认；不足信号、不匹配、未进入、计数未知或非恰好 −1 均不确认且停止本轮；不发送、不本地扣书、不重试。
- `MyGardenWorld.Rules/Pearl/PearlHireAttemptRules.cs` / `PearlHireAttemptCodec.cs`：雇佣尝试账本纯规则与严格 v1 JSON（每周期至多一条、Reserved→Attempted→Confirmed；Lookup 按周期报阶段）。
- `MyGardenWorld.Game/Pearl/PearlHireAttemptFileStore.cs`：显式路径原子写 + 租约（`.lock`/FileShare.None/DeleteOnClose）。
- `MyGardenWorld.Game/Pearl/PearlHireAttemptCoordinator.cs`：租约内 Reserve/MarkAttempted/MarkConfirmed，写后回读校验；租约忙/状态无效 Unavailable，不写。
- `MyGardenWorld.Host/PearlHireHostComposition.cs`：仅注册配置与 `PearlHireAttemptFileStore` 单例，不注册 IStrategy/执行器/传输；空白路径拒绝。
- `MyGardenWorld.Host/PearlHireAttemptHostComposition.cs`（round344）：`AddMyGardenWorldPearlHireAttempt` 仅注册配置与 `PearlHireAttemptFileStore` 单例，不注册 IStrategy/执行器/传输/回执发送，不发送。
- `MyGardenWorld.Rules/Pearl/PearlHirePlanner.cs`：雇佣单次规划串联（PL-04 式默认禁用思路、PL-10）：先看显式开关，再预算门，再候选门；预算失败不评估候选，开关关闭不评估任何门；最多规划一次雇佣，不派发、不扣书、不拉取推荐列表。
- `MyGardenWorld.Rules/Pearl/PearlHarvestRules.cs`：收取规划门（PL-02）：默认禁用；仅当服务端总览 `canRecvNum > 0` 才规划至多一次 `recvOneKey`，缺失/未知/非正均阻断；规划数量仅记账，不证明到账。
- `MyGardenWorld.Rules/Pearl/PearlHarvestReceiptRules.cs`：收取回执纯评估（PL-02）：仅派发后 `canRecvNum` 严格减小且非负才确认；不变/增大/负数/未知均不确认；无可收时判定失败；不发送、不重试。
- round28/29 已新增 `MyGardenWorld.Game/Pearl/` 最小 recvDailyDate 状态投影、唯一 `mygarden.pearl.dailyfree {}` 目录、策略/注入时钟前置、关联快照 verifier，以及 Host 独立配置/注册/构建工厂。4 项 Game 适配测试与 3 项真实引擎 Host SQLite 测试通过：确认一次重启不重发、默认禁用零派发、Accepted 无证据在途跨重启不重发；均为本机内存测试世界，不是实机。
- 未实现或未验证：独立耐久尝试/冷却、奖励库存核对、配对 lazySync 拉取、真实传输与控制台、统一多玩法宿主与所有其他珍珠线；引擎既有耐久意图/动作账本用于状态机，不表示新增了每日免费专属持久账。

## 当前实现进度（round361）

- 每日免费领取尝试持久化链：`PearlDailyFreeAttemptRules`（每 dayKey 至多一次；Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；拒绝分类 ServerRejected/EvidenceInsufficient/AlreadyReceived；达上限 500 时 Reserve 失败关闭拒绝 `pearl-daily-free-attempt-ledger-full`，不截断丢锁）+ `PearlDailyFreeAttemptCodec`（严格 v1 JSON，5 字段）+ `PearlDailyFreeAttemptFileStore`（原子写/ExclusiveLease，错误 pearl-daily-free-attempt-file-lock-busy/unavailable）+ `PearlDailyFreeAttemptCoordinator`（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，Missing 按 Empty，租约忙 Unavailable，写后回读序列化等值验证）+ Host 组合 `PearlDailyFreeAttemptHostComposition`（仅配置与存储单例，不注册 IStrategy/执行器/传输/发送）。16 新测试；完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1625 通过/0 失败。仍不发送；确认只接受调用方声明的权威账本日证据。

## 9 未验证与待确认

- 【待实机确认】`gs.pearl.getRecommendList` 与 `getHireStateByUids` 是否完全只读；拉取推荐是否会消耗次数或改写推荐池。
- 【待实机确认】休息期配置 `restTimeSeconds` 的实际数值与跨日算法；旧实现用本机毫秒比较，时钟偏差可能误判可雇佣。
- 【待实机确认】雇佣成功/护符/扣书时序、失败是否返书、旧代码把任意 `laborUid && laborEndTime` 当成功是否会在实机误判。
- 【待实机确认】每日免费的真实重置时区、`recvDailyDate` 的编码与跨零点行为、`recvDailyFree` 回包到 `lazySync` 可见之间延迟。
- 【待实机确认】视频入口 `shareId: 10` 的「珍珠×500，日 2」仅见旧注释与规格，实际可用性、奖励、次数、广告与月卡权益影响均未验证。
- 【未核实】`gs.pearl.refresh` 的精确用途和是否有代价，本次仅确认它列在接口表；新实现不启用该调用。
- 【未核实】`gs.pearlPlace.recv` 与 `recvOneKey` 的全部适用边界；旧线主路径只确认使用 `recvOneKey`，新实现不从枚举存在推导可以调用。
