# 花架与花艺：玩法要求与限制

> 状态：Draft（重写需求，未实现）。依据：旧仓库（只读）`work/garden-flower-rack-line.mjs`、`work/flower-rack-constants.mjs`、`work/flower-rack-state.mjs`、`work/flower-rack-order-pressure.mjs`、`work/flower-rack-target-art.mjs`、`work/flower-rack-target-art-cycle.mjs`、`work/flower-rack-target-art-inventory.mjs`、`work/flower-rack-art-config.mjs`、`work/flower-rack-only-gate.mjs`、`work/flower-art-first-share-ledger.mjs`、`work/flower-art-first-share-state.mjs`、`work/flower-art-first-share-reward.mjs` 及 `work/flower-rack-*.test.mjs`。旧文档/测试的实机结论属二手证据。通用底线见 `cross-cutting-rules.md`。

## 1. 玩法是什么

【旧行为】花架玩法由旧花架线概括为"收成熟金币、自动选目标花艺、制作、上架"：

- **出售/收金币**：花架上有成熟的金币产出（金币道具 `11`），有单个出售 `gs.flowerRack.sell`、一键出售 `gs.flowerRack.sellOneKey`、领取出售金币 `gs.flowerRack.recvSellMoney`、一键领取 `gs.flowerRack.recvOneKey` 四类接口；存在"双倍金币"时段概念（`FLOWER_RACK_DOUBLE_GOLD_MIN_REMAINING_MS = 60 * 1000`，`FLOWER_RACK_ALLOW_DOUBLE_GOLD` 开关）。
- **制作花艺**：用花材（花朵）按配方制作花艺品 `gs.flowerArt.makeFlowerArt`；旧代码有受控目标花艺清单 `FLOWER_RACK_ALLOWED_TARGET_ART_IDS` 与预设 `FLOWER_RACK_ART_PRESETS`（配置来自 `flower-rack-art-config.mjs` 读取的静态配置）。
- **上架与成套进度**：花艺品上架到花架，旧常量 `FLOWER_RACK_GROUP_SIZE = 12`、`FLOWER_RACK_TARGET_GROUPS = 6`、`FLOWER_RACK_REQUIRED_ART_COUNT = 72`（12×6）描述目标进度；默认目标花艺 `TARGET_FLOWER_RACK_ART_ID = 301722`（"丹青瓷瓶：轻紫大花葱 + 蓝叶苏铁 + 粉鹤芋"）。
- **花艺首发分享**：花艺品首次制作/上架后的首次分享奖励由独立账本记录（`gs.usr.share`，`shareId = 6`，设置键 `claimFlowerArtFirstShareReward`，每日上限 `5`，每轮最多 `1` 次）。

## 2. 自动化范围与非目标

**范围内**：按受控目标花艺清单选择一种可制作花艺；在不饿死订单花材需求的前提下制作；在额度内上架/出售已成熟金币并收金币；花艺首发分享只维护账本与发起边界内的一次分享请求（奖励机制归分享文档）。

**非目标**：
- 不制作清单外的花艺，不自动购买花材/花架装饰/加速道具，不花元宝。
- 不为了做花艺耗尽顾客订单仍需的花材；不处理非花架类订单（订单玩法见订单文档）。
- 不实现分享奖励领取、视频/分享通用机制（见分享与视频文档），不重复领取已记录的首发分享。
- 新实现不启用旧仅花架实验门（`FLOWER_RACK_ONLY_PHASE` / `FLOWER_RACK_ALLOW_DOUBLE_GOLD`）下的特例路径，除非单独实机验证。

## 3. 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| R-01 | 接口白名单仅限：`gs.flowerArt.makeFlowerArt`、`gs.flowerRack.sell`、`gs.flowerRack.sellOneKey`、`gs.flowerRack.recvSellMoney`、`gs.flowerRack.recvOneKey`；旧 only-gate 子路径只允许其中 `makeFlowerArt`、`sellOneKey`、`recvSellMoney` 三个 | 必须 | `work/flower-rack-constants.mjs`（`FLOWER_RACK_IFACES`）、`work/flower-rack-only-gate.mjs` 文件头 |
| R-02 | 目标花艺必须来自 `FLOWER_RACK_ALLOWED_TARGET_ART_IDS`（或旧花艺配置解析出的受控清单）且在制作前按当前配方重算花材消耗；清单外/配方不全不发请求 | 必须 | `work/flower-rack-constants.mjs`、`work/flower-rack-target-art.mjs`、`work/flower-rack-art-config.mjs` |
| R-03 | 制作前必须计算**订单压力**：某花材的压力 = 未来顾客订单仍要消耗该花材的**全额需求**（不是"缺口"）；即使当前库存够订单，拿去做花艺把库存压到需求线以下也算饿死订单，必须拦截 | 必须 | `work/flower-rack-order-pressure.mjs` 注释 |
| R-04 | 花材库存（含订单预留后）不足以支付配方时不发制作请求；不为补花材自动购买 | 必须 | 通用规则；`work/flower-rack-target-art-inventory.mjs` |
| R-05 | 目标花艺选择按预定周期/轮转与库存轮换（旧模块 `flower-rack-target-art-cycle.mjs`、`flower-rack-target-art-inventory.mjs`），同一轮只确定一个目标，不连续对同一失败目标重试 | 必须 | `work/flower-rack-target-art-cycle.mjs`、`work/flower-rack-state-auto-select.test.mjs` |
| R-06 | 旧默认目标 `301722`；旧仅花架实验门的唯一目标是 `300206`（与 `FLOWER_RACK_ONLY_PHASE` 绑定）；两者不可混用；新实现只把 `301722` 作参考默认，实际目标以配置清单与实机验证为准 | 必须 | `work/flower-rack-constants.mjs`、`work/flower-rack-only-gate.mjs` |
| R-07 | 进度常量：每组 `12` 件、目标 `6` 组、合计 `72` 件；旧推荐预览上限 `FLOWER_RACK_RECOMMENDATION_LIMIT = 5`；不得把这些常量当成"服务器已完成"的证据 | 必须 | `work/flower-rack-constants.mjs`；语义【待核实】 |
| R-08 | 双倍金币路径仅当剩余双倍时间不少于 `60 * 1000` ms 才可触发（`FLOWER_RACK_DOUBLE_GOLD_MIN_REMAINING_MS`），且需 `FLOWER_RACK_ALLOW_DOUBLE_GOLD` 开启；否则走普通单卖/一键卖 | 必须 | `work/flower-rack-constants.mjs`、`work/flower-rack-only-gate.mjs`、`work/flower-rack-state-non-double-gold.test.mjs` |
| R-09 | 旧常量 `FLOWER_RACK_SELL_SECONDS_PER_ITEM = 240` 描述每件出售耗时，仅用于时间估算/到期判断；不得用它推算服务器结算或当冷却去绕过写前检查 | 必须 | `work/flower-rack-constants.mjs`；确切用途【待核实】 |
| R-10 | 金币产物只认服务端状态中已成熟可收的金币（道具 `11`）；未成熟不发 `recvSellMoney`/`recvOneKey`，`sell` 也不对未成熟项发起 | 必须 | `work/garden-flower-rack-line.mjs`（"收成熟金币"）、`work/flower-rack-state.mjs` |
| R-11 | 出售/收金币成功必须由金币权威数量增加与花架状态更新共同确认；回包 `ok` 不等于到账 | 必须 | 通用规则；旧代码将响应值并入本地状态属【旧行为】 |
| R-12 | 制作回包成功只证明请求被收下：需观察到花材库存扣减与花艺品库存/上架状态增加才确认；超时/断线不得重发制作（可能已消耗花材） | 必须 | 通用规则 |
| R-13 | 每轮花架写动作（制作、上架/出售、收取各）必须逐项有上限；旧线由策略额度约束，新实现需显式配置（建议每轮制作至多 1 件、收取至多 1 次，实机确认后定稿） | 必须 | 通用规则；旧确切额度【待核实】 |
| R-14 | 总开关 `AUTO_HANDLE_FLOWER_RACK`：旧代码 `=== "0"` 关闭；新实现默认关闭整个花架写线，完成新程序真实验证后按子动作单独开放 | 必须 | `work/garden-flower-rack-line.mjs`、通用规则 |
| R-15 | 首发分享账本：`FLOWER_ART_FIRST_SHARE_IFACE = "gs.usr.share"`、`FLOWER_ART_FIRST_SHARE_ID = 6`、设置键 `claimFlowerArtFirstShareReward`、每日上限 `5`、每轮最多 `1` 次、状态版本 `1`；首次分享记录按日键与花艺来源去重 | 必须 | `work/flower-art-first-share-state.mjs`、`work/flower-art-first-share-reward.mjs` |
| R-16 | 首发分享只做"首次且当日额度内"的最多一次请求；已被共享账本/设置关闭时不发；分享成功奖励本身的领取规则以分享文档为准，本域不重复实现；账本上限 `500` 次尝试记录（`MAX_KEPT_ATTEMPTS`）达上限时 `Reserve` 失败关闭拒绝（`flower-art-first-share-attempt-ledger-full`），不截断丢弃既有 `Pending`/`LockedUnknown`/`Rejected` 锁，不构成额度 | 必须 | `work/flower-art-first-share-state.mjs`、`work/flower-art-first-share-ledger.mjs` |
| R-17 | 首发分享回包成功不等于奖励到账；账本不得把"请求已发"记成"已奖励"，需等待服务端奖励账本/权威状态确认；不确定时保持 pending，不重发 | 必须 | 通用规则；`work/flower-art-first-share-reward.mjs`（"最多发 1 个 gs.usr.share；两阶段落盘"） |
| R-18 | 停止/暂停后不再发制作、上架、出售、收取金币、首发分享请求；已派发只收尾 | 必须 | 通用规则 |

## 4. 协议与数据

| 用途 | 接口 | 参数 | 依据 |
|---|---|---|---|
| 向花架出售单个花艺/金币产物 | `gs.flowerRack.sell` | 旧调用点参数本文未逐项复核（`work/flower-rack-constants.mjs` 只有接口名）【待核实】 | `work/flower-rack-constants.mjs` |
| 一键出售 | `gs.flowerRack.sellOneKey` | 旧调用点参数未逐项复核【待核实】 | 同上 |
| 领取出售金币 | `gs.flowerRack.recvSellMoney` | 旧调用点参数未逐项复核【待核实】 | 同上 |
| 一键领取 | `gs.flowerRack.recvOneKey` | 旧调用点参数未逐项复核【待核实】 | 同上 |
| 制作花艺 | `gs.flowerArt.makeFlowerArt` | 旧调用点参数未逐项复核；旧 only-gate 注释提及花艺 `id`、花瓶 `vaseId`、花材数组、`makeCount`、花架 `rackId` 等语义，本文未逐字段核对【待核实】 | `work/flower-rack-only-gate.mjs`、`work/garden-flower-rack-line.mjs` |
| 花艺首发分享 | `gs.usr.share` | `{ shareId: 6, ext: { opType: 1, id: flowerArtId } }`（旧注释所示形态；具体以 `work/flower-art-first-share-*` 为准） | `work/flower-art-first-share-state.mjs`、`work/flower-art-first-share-reward.mjs` |

**同步/配置字段**：花架状态（成熟金币、可收数量、双倍剩余时间、花架槽位）由 `work/flower-rack-state.mjs`/`work/garden-flower-rack-line.mjs` 从同步包读取；花材库存来自背包；订单需求来自订单同步（`work/flower-rack-order-pressure.mjs` 的输入）；花艺配方来自静态配置（`flower-rack-art-config.mjs`）；金币道具 id `11`；首发分享账本文件位置见 `LEDGER_HOLDER_PATHS`（`work/flower-art-first-share-state.mjs`）。旧代码还使用环境变量 `FLOWER_RACK_ONLY_PHASE`、`FLOWER_RACK_ALLOW_DOUBLE_GOLD`、`AUTO_HANDLE_FLOWER_RACK` 与设置键 `claimFlowerArtFirstShareReward`。

## 5. 默认值、开关、依赖与排序

- `AUTO_HANDLE_FLOWER_RACK`：旧代码仅 `=== "0"` 时关闭（即旧默认开启）；新实现默认关闭。
- `FLOWER_RACK_ALLOW_DOUBLE_GOLD`：旧仅花架实验门开关，具体默认值未逐行核对【待核实】；新实现默认关闭双倍路径。
- 旧主流程顺序（`work/garden-flower-rack-line.mjs` 摘要）：读花架状态与订单需求 → 收成熟金币（额度内）→ 按目标花艺选择算法选目标 → 计算订单压力与花材库存 → 制作（额度内）→ 上架/出售（成熟到期，双倍时点判断）→ 首发分享账本处理。
- 依赖：金币/花材库存权威读取、订单同步与订单压力计算、静态花艺配置、时间权威（双倍剩余时间）、本地账本持久化。
- 首发分享依赖制作/上架成功后的花艺来源；与"分享奖励机制"的分界：本域只负责"是否首次、额度、单次请求、账本去重"，奖励内容、领取接口、分享奖励账本与视频/分享通用规则不在本域。

## 6. 失败、恢复、幂等

- **制作失败/不确定**：业务失败记原因并进入下一轮重选；不确定保留 pending，不重发、不换目标补做。
- **收取金币失败**：业务失败跳过该轮；不确定只读同步确认，不重发。
- **双倍窗口**：剩余时间不足 60 秒不走双倍路径；窗口判断使用时间权威，时钟不可信时只走普通路径或跳过。
- **订单压力变化**：每轮重算订单需求，上一轮通过不代表本轮可做；同步缺失订单数据时 fail-closed 不制作。
- **崩溃恢复**：写前落盘意图；重启只读花架/库存/账本，不重放未确认请求。首发分享账本 pending 不视为已奖励，阻塞重复分享。
- **幂等**：对已收金币、已制作目标、已记录首发分享的花艺不重复发请求；同一轮只允许一个在途写动作。

## 7. 在 Synvanta 里的纯 C# 落点（计划）

- 领域纯函数：`FlowerRackConfig`（允许目标清单、配方、耗材）、`OrderPressurePolicy`（按全额需求计算预留）、`TargetArtSelectionPolicy`（轮转/库存选择）、`DoubleGoldWindowPolicy`、`FirstShareLedgerPolicy`。
- 协议：花架与花艺五个接口的 DTO；`gs.usr.share` 的首发分享参数构造；解析金币、花材与花艺品同步。
- 动作：`CollectRackGoldAction`、`MakeFlowerArtAction`、`ListOrSellFlowerArtAction`、`FirstShareFlowerArtAction`；验证器核对库存/花艺品/金币变化。
- 账本：花艺首发分享按日/按花艺去重与 pending 状态，不继承旧 JSON 文件格式。
- 依赖：订单域（只读需求）、资源读取器、引擎动作槽与意图日志。

## 8. 验收要求

1. **白名单**：构造任何不在五接口或旧三接口清单中的调用尝试均被拒绝；不动态拼接口名。
2. **订单压力**：库存正好等于未来订单全额需求时，制作消耗该花材的请求数为 0；即使缺口为 0 也必须拦截（全额需求口径）。库存高于需求线且预留后仍够配方时才允许。
3. **花材不足**：花材库存不足以支付配方时请求数为 0，且不产生任何购买请求。
4. **受控目标**：目标花艺不在允许清单或配方缺失时请求数为 0；旧默认 `301722` 与实验目标 `300206` 不混用；不出现清单外花艺请求。
5. **双倍窗口**：双倍剩余时间 `< 60000` ms 时不走双倍出售路径；开关关闭时恒走普通路径。
6. **未成熟不领**：花架上无成熟金币时 `recvSellMoney`/`recvOneKey` 请求数为 0。
7. **单次与本轮上限**：每个写动作单轮请求数不超过配置上限（建议制作 1、收取 1，实机确认后定稿）；制作超时后不重发。
8. **到账确认**：收金币回包成功但金币未增、或制作回包成功但花材未扣/花艺品未增时保持不确定，不计成功。
9. **首发分享边界**：同一花艺当日已成功首发分享后不再发 `gs.usr.share`；当日已发满 5 次或本轮已有 1 次时不再发；开关关闭时不发；分享回包成功但奖励未确认时账本为 pending，不标已奖励；`gs.usr.share` 仅以 `shareId = 6` 和正确花艺 id 发起。
10. **默认关闭与串行**：新程序未验证前花架写线默认关闭；同一账号任意时刻至多一个在途写动作；停止后无新写请求。

## 8.1 已落地纯规则（round328）

- `MyGardenWorld.Rules/FlowerRack/FlowerRackMakeEligibilityRules.cs`：制作门（R-02/R-03/R-04）：目标须在受控清单、配方非空、订单需求已知；支付配方后每种花材剩余须覆盖未来订单**全额**需求（库存恰等于全额需求即拦截，缺口口径不放行）；库存不足/重复配方/负数输入均阻断；不构造、不发送请求。
- `MyGardenWorld.Rules/FlowerRack/FlowerRackDoubleGoldWindowRules.cs`：双倍窗口门（R-08）：需显式开关开启、时间可信、剩余不少于 `60000` ms，否则回落普通路径；不发送。
- `MyGardenWorld.Rules/FlowerRack/FlowerRackGoldCollectRules.cs`：成熟金币收取门（R-10）+ 收取回执评估（R-11）：默认禁用，仅服务端成熟金币 `> 0` 规划至多一次收取；确认需金币权威数量增加且成熟金币减少双证据，单证据/未知/反向均不确认。
- `MyGardenWorld.Rules/FlowerRack/FlowerRackMakeReceiptRules.cs`：制作回执评估（R-12）：仅每种花材按配方精确扣减且目标花艺品库存增加才确认；单证据/部分扣减/未知均待确认（不重发）；业务失败为唯一明确失败判定。
- `MyGardenWorld.Rules/FlowerRack/FlowerArtFirstShareRules.cs` + `FlowerArtFirstShareCodec.cs`：首发分享尝试账本纯规则（R-15/R-16/R-17）与严格 v1 JSON 编解码。
- `MyGardenWorld.Game/FlowerRack/FlowerArtFirstShareFileStore.cs` + `FlowerArtFirstShareCoordinator.cs`：原子文件存储（租约化）与写意图优先本地协调器（预留→pending→确认；租约忙/状态无效均 Unavailable，不写）。
- `MyGardenWorld.Host/FlowerArtFirstShareHostComposition.cs`：仅注册配置与存储单例，不注册 IStrategy/执行器/传输/发送；不发送。
- `MyGardenWorld.Rules/FlowerRack/FlowerRackMakeAttemptRules.cs` + `FlowerRackMakeAttemptCodec.cs`（round355）：制作尝试账本纯规则与严格 v1 JSON 编解码（6 字段）；每 (dayKey, artId) 至多一次尝试，拒绝/未知锁定不重试当日。
- `MyGardenWorld.Game/FlowerRack/FlowerRackMakeAttemptFileStore.cs` + `FlowerRackMakeAttemptCoordinator.cs`（round355）：原子文件存储（ExclusiveLease）与写意图优先本地协调器（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）。
- `MyGardenWorld.Host/FlowerRackMakeAttemptHostComposition.cs`（round355）：仅注册配置与存储单例，不注册 IStrategy/执行器/传输/发送；不发送。
- `MyGardenWorld.Rules/FlowerRack/FlowerRackGoldCollectAttemptRules.cs` + `FlowerRackGoldCollectAttemptCodec.cs`（round356）：成熟金币收取尝试账本纯规则与严格 v1 JSON 编解码（7 字段）；每 (dayKey, collectKey) 至多一次尝试，拒绝/未知锁定不重试当日，确认需金币权威增加与成熟金币减少双证据（`FlowerRackGoldReceiptRules`）。
- `MyGardenWorld.Game/FlowerRack/FlowerRackGoldCollectAttemptFileStore.cs` + `FlowerRackGoldCollectAttemptCoordinator.cs`（round356）：原子文件存储（ExclusiveLease）与写意图优先本地协调器（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）。
- `MyGardenWorld.Host/FlowerRackGoldCollectAttemptHostComposition.cs`（round356）：仅注册配置与存储单例，不注册 IStrategy/执行器/传输/发送；不发送。
- `MyGardenWorld.Rules/FlowerRack/FlowerRackSellAttemptRules.cs` + `FlowerRackSellAttemptCodec.cs`（round357）：花架出售尝试账本纯规则与严格 v1 JSON 编解码（7 字段）；每 (dayKey, sellKey) 至多一次尝试，拒绝/未知锁定不重试当日，确认仅由调用方在金币权威增加与花架状态更新双证据后声明。
- `MyGardenWorld.Game/FlowerRack/FlowerRackSellAttemptFileStore.cs` + `FlowerRackSellAttemptCoordinator.cs`（round357）：原子文件存储（ExclusiveLease）与写意图优先本地协调器（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）。
- `MyGardenWorld.Host/FlowerRackSellAttemptHostComposition.cs`（round357）：仅注册配置与存储单例，不注册 IStrategy/执行器/传输/发送；不发送。

## 8.2 三店月分片归档（2026-12-29，lead 决定）

三店（Make/GoldCollect/Sell）各新增月分片归档，解决 live 账本 `MaxKeptAttempts=500` 撞满停摆；业务语义不变，JSON v1 字段形状不变，不接发送：

- **可归档**：仅 `Confirmed`/`Rejected` 且 `DayKey` 严格早于 `currentDayKey`（`DateOnly` 严格比较，最小 1 日历日）；`Reserved`/`Pending`/`LockedUnknown` 永不归档；当日/未来终态留在 live。`Rejected` 仅保证当日不重试，次日失去当日锁意义故可归档；`LockedUnknown` 为需后续处置的未决锁，永不自动遗忘。归档前先 `IsValid`，无效账本一律 `Unavailable` 零写。
- **分片与容量**：每店独立月分片（键 `yyyy-MM`），`MaxArchivedAttemptsPerMonth=500`，互不共享额度；分片文件为 live 文件同目录、同扩展名、`stem+"-archive-"+yyyy-MM`。合并仅接受 `Confirmed`/`Rejected`，拒绝脏相位/非法 `Rejection`/冲突 `AttemptId`/冲突业务键（Make `(DayKey,ArtId)`、GoldCollect `(DayKey,CollectKey)`、Sell `(DayKey,SellKey)`）；完全相同条目已在分片则幂等跳过；满月分片需再写即 `Unavailable`，不截断、不自动轮转。缺失分片视为空可新建；损坏/无效/超容量/超 1MiB/锁忙→`Unavailable` 零写。
- **入口**：每店默认关闭的 `*LocalEntry`（仅显式调用，无自动定时器、无 Host 启动调用）。`Archive(currentDayKey)`：先取 live 租约、按月份升序取目标分片租约，预检全部通过才写分片+回读验证、全部成功后写裁剪 live+回读。写调用返回失败/抛异常且未改动 live 时 live 保持原状；但若 live 已写入而写后回读不一致，live 可能已是裁剪后状态——此时分片已含条目、重试幂等，以回读失败返回 `Unavailable`、可能已生效，需重新读取确认，不得笼统承诺 live 原状。`ReserveNext`：持有 live + 全部已知分片租约期间读 live+全部分片取最大 `AttemptId+1`（`long.MaxValue`→`Unavailable`），拒绝已存在于 live 或任一分片的相同业务键；不自动先归档，live 满 500 按原规则拒绝。
- **DayKey**：三店统一强制 canonical `yyyy-MM-dd`（精确格式 + 回读相等，Invariant）；非 canonical 读取为 `Invalid` fail-closed，不宽松兼容、不自动迁移。
- **Host/诊断**：三店 `HostComposition` 保留 live 注册，新增 `ArchiveStorePathForMonth` 与由 `IAtomicLedgerStorage` 单例创建的 archive resolver 及 `LocalEntry`（可解析但绝不自动调用）。动态月分片**不加入 `LedgerCatalog`**，Console/Web/Scanner 状态只显示 live，不宣称监控归档。
- **限制**：归档仅结构完整性校验，不防本地篡改；满月分片/坏分片 `Unavailable` 需人工处置；归档是只读/本地结构操作，不构成真实到账证据。

## 9. 未验证与待确认

- **各接口精确参数与回包字段**：`sell`、`sellOneKey`、`recvSellMoney`、`recvOneKey`、`makeFlowerArt` 的调用点参数本文只确认接口名与部分语义字段，未逐行复核【待核实】；新实现前必须逐个补全。
- **`FLOWER_RACK_GROUP_SIZE=12`、`TARGET_GROUPS=6`、`REQUIRED_ART_COUNT=72` 的语义**：是否代表花架 6 组各 12 件、是否为订单/图鉴进度或推荐展示，未逐行核对【待核实】。
- **`FLOWER_RACK_SELL_SECONDS_PER_ITEM=240`** 的用途与是否与服务器出售冷却有关【待核实】。
- **双倍金币机制**：是否由服务端活动时段决定、`FLOWER_RACK_ALLOW_DOUBLE_GOLD` 默认值、`sellOneKey` 与 `recvSellMoney` 在双倍下的实际调用关系【待实机确认】；旧测试 `work/flower-rack-state-non-double-gold.test.mjs` 只能证明旧逻辑分支。
- **目标花艺选择算法**（周期轮转顺序、库存阈值、缓存）在 `work/flower-rack-target-art-cycle.mjs` 中未逐行核对【待核实】。
- **每轮写额度**：旧主循环的实际额度来自设置读取器，本文未取得确切数字【待核实】。
- **首发分享账本细节**：`LEDGER_HOLDER_PATHS` 的完整清单、`ext` 的具体字段、奖励确认所读的服务端账本字段未逐行核对【待核实】；奖励机制本身交给分享文档。
- **旧默认开启与实测结论**：均属旧代码/旧文档二手证据，新程序未验证，默认关闭。
