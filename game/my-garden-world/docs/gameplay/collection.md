# 花艺图鉴收藏：玩法要求与限制

> 状态：部分实现（纯规则与 Synvanta 游戏适配器/宿主 SQLite 临时库闭环已落地；真实发送器、真实同步/回包、统一组合宿主、独立耐久账本与实机验证未实现）。依据：旧仓库（只读）`work/collection-config.mjs`、`work/collection-state.mjs`、`work/collection-scan.mjs`、`work/collection-status.mjs`、`work/collection-line.mjs` 及 `work/collection-*.test.mjs`。旧文档/测试的实机结论属二手证据。通用底线见 `cross-cutting-rules.md`。

## 1. 玩法是什么

【旧行为】收藏玩法在旧代码里称 "collection"（文件 `work/collection-*.mjs`），界面/协议层叫"领取收藏奖励"：游戏按三个成长线累计经验并设档位，每到一个新档位可领取对应奖励。

- 配置表：`c_flowerCollect`，`type 11` 花农线、`12` 收藏线、`13` 花艺创作线，**各 53 行（lvl 0..52）**。
- 奖励道具：`1` 元宝、`1001` 加速卡、`7` 水滴、`11` 金币、`957` 随机培育材料、`1002` 花坊币、称号 `7002..7055` / `7021..7058` / `7041..7147`；旧代码注释给出三线元宝合计 `7110`（旧配置版本数字，仅作对账参考，不得写死）。
- 接口：`gs.collectRwd.recv`，请求体 `{ type }`（**不是** `{ id }` 或 `{ tierId }`）；旧代码依据客户端 `G.CollectRwdMgr.recv(type) → request2("gs.collectRwd.recv",{type:t})` 与 `IArg_recv {type:0}` 取证。
- 服务端账本：`collectRwdTot.rwdMap[type]`（或 `$collectRwdTot.rwdMap[type]`）为 `ICollectRwd`，记录该线已领取档位的 `recvIds` 等字段。

旧程序只做"到档且未领"的当前档位领取，不遍历历史档、不猜配置外的 type。

## 2. 自动化范围与非目标

**范围内**：读取三线经验与已领账本；解析 `c_flowerCollect` 档位表；判定每条线是否存在"已到达档位（`tier.exp > 0` 且 `tier.exp <= 当前 exp`）且 `tier.id` 不在 `recvIds`"的可领取档；在额度内对可领取的 `type` 调用一次 `gs.collectRwd.recv { type }` 并核对账本。

**非目标**：
- 不领取未到档、`exp == 0` 的展示/占位行；不构造 `rwdMap` 中不存在的 `type` 或 14/15/16 等其它线（旧指纹逻辑对其它 type 只"报告存在"，不当可领取）。
- 不刷经验、不购买加速卡/道具冲档、不做与收藏无关的分享/视频奖励。
- 不因为配置里某档位存在就认定玩家已到达或已领取；一切以同步账本与经验为准。

## 3. 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| K-01 | 只允许 `gs.collectRwd.recv`，参数只带 `{ type }`；`type` 只能是 `DEFAULT_COLLECTION_TYPES = [11, 12, 13]` 且必须来自同步/配置证据，不得传档位 id、不得传数组、不得遍历未知 type | 必须 | `work/collection-config.mjs`（`FLOWER_COLLECT_IFACES.recv`、`DEFAULT_COLLECTION_TYPES`） |
| K-02 | 账本只信任 `collectRwdTot.rwdMap` 与 `$collectRwdTot.rwdMap` 两个根路径；同步包缺失任一可信根时视为"账本未知"，**一个请求都不发**（fail-closed） | 必须 | `work/collection-config.mjs` 的受控字段 `["collectRwdTot","rwdMap"]`、`["$collectRwdTot","rwdMap"]` |
| K-03 | 可领取只能来自两处交叉验证：配置中该 `type` 下 `tier.exp > 0` 的档位、`tier.exp <= 当前该线经验`（已到达）、`tier.id` 不在该 `type` 账本的 `recvIds`（未领取）；任一不满足不领 | 必须 | `work/collection-config.mjs`（`claimableTierCount` 只计 `exp > 0` 的档位）、`work/collection-state.mjs` |
| K-04 | 不遍历历史：只针对"当前已到达且未领"的档位发起；旧服务端可能一次结算可达的连续档位，但请求参数仍然只有 `type`，新实现不得为了拿旧档逐个循环请求或拼接档位 id | 必须 | 通用规则第 4.6 条；`work/collection-config.mjs`、`work/collection-line.mjs` |
| K-05 | 每条线每轮至多 1 次领取请求；整轮领取请求数有上限（旧 `collection-line.mjs` 是对传入的可领取类型逐个尝试还是每轮一个，未逐行核对，新实现必须显式设定正整数上限，建议每条线每轮 1 次、整轮不超过 3 次，实机确认后定稿） | 必须 | 通用规则"单轮上限"；旧确切额度【待核实】 |
| K-06 | 领取成功必须由服务端账本 `rwdMap[type].recvIds` 新增对应档位（或经验/奖励入账的权威变化）确认；回包 `errMsg`/业务拒绝对应的档位不重试到成功，回包超时保持不确定不重发 | 必须 | 通用规则；`work/collection-line.mjs`、`work/collection-status.mjs` |
| K-07 | 除 11/12/13 外的其它 `type` 只可用于状态报告（旧指纹逻辑"只报告存在"），不得生成领取动作 | 必须 | `work/collection-config.mjs`、`work/collection-state.test.mjs` |
| K-08 | 档位表来自静态配置 `c_flowerCollect`，解析其表结构（旧代码经 `findConfigTable`/`decodeConfigRows`）；配置缺失、某 `type` 无档位或行字段不可解析时不领该线（fail-closed） | 必须 | `work/collection-config.mjs`、`work/flower-level-config.mjs` |
| K-09 | 档位行按 `lvl` 升序、再按 `id` 升序排序；只取 `exp > 0` 的行作为可领取档；`exp == 0` 的行只用于展示统计 | 必须 | `work/collection-config.mjs` |
| K-10 | 奖励入账是确定性领取，不消耗资源；但旧代码默认是否自动领取与旧实测需核实（见第 5 节），新实现默认关闭直到新程序验证 | 必须 | 通用规则；`work/collection-line.mjs` |
| K-11 | 停止/暂停后不再发领取请求；同一账号同一时刻至多一个在途写动作 | 必须 | 通用规则 |
| K-12 | 读取扫描（`collection-scan.mjs`）只读同步与配置并受读取节流；不得每轮强制刷新或请求完整背包来推账本 | 必须 | 通用规则；`work/collection-scan.mjs` |

## 4. 协议与数据

| 用途 | 接口 | 参数 | 回包/结果 |
|---|---|---|---|
| 领取收藏奖励 | `gs.collectRwd.recv` | `{ type: 11 | 12 | 13 }`（来自 `IArg_recv`） | 以账本 `recvIds` 新增与服务端状态为准；不因 `ok` 直接记成功 |

**同步结构**：`collectRwdTot.rwdMap[type]`（或 `$collectRwdTot.rwdMap[type]`）为 `ICollectRwd`。只读核对 `collection-state.mjs`/`collection-status.mjs`：旧判定直接读取同一条账本 entry 的 `exp`（有限非负数字，当前该线经验）与 `recvIds`（已领档位 id 列表）；旧 JS 对非数字 id 是过滤，新规则改为任何非法/重复项使整轮账本 unknown 的 fail-closed。裸 `rwdMap` 旧文件曾列入 fallback，但本需求 K-02 明确不信任；新规则在两条受信根同时存在时必须深相等，否则账本 unknown。

**配置结构**：`c_flowerCollect` 行解码后含 `{ id, type, lvl, exp, items, name }`（`work/collection-config.mjs` 的归一化结果）：`type` ∈ {11,12,13}，每线 53 行 `lvl 0..52`；`exp` 为该档累计经验门槛；`items` 为 `[itemId, count]` 列表；`name` 可为空。道具名表（旧代码注释）：`1 元宝, 2 经验, 7 水滴, 11 金币, 957 随机培育材料, 1001 加速卡, 1002 花坊币`，称号 7002.. 段。静态配置路径由 `getDefaultStaticConfigPath()` 决定；旧配置版本为 541.0.24（二手基线）。

**派生状态**：`work/collection-state.mjs` 产出每条线的经验、已领 id 集合、可达未领档位列表与可领取线；`work/collection-status.mjs` 汇总为展示/决策状态；`work/collection-scan.mjs` 为只读扫描入口；`work/collection-line.mjs`（46 行）是写动作薄线。

## 5. 默认值、开关、依赖与排序

- 受支持领取线：`DEFAULT_COLLECTION_TYPES = [11, 12, 13]`（花农线 / 收藏线 / 花艺创作线）。
- 档位规模（旧配置）：每线 `53` 行，`lvl 0..52`；可领取档以 `exp > 0` 计数。
- 自动领取开关：旧代码在 `work/collection-line.mjs` 中是否受环境变量/设置开关控制、默认开或关，本文未逐行核对【待核实】；新实现默认关闭，验证后开放。
- 依赖：`c_flowerCollect` 静态配置（由游戏包编译）、三条成长线的经验同步、`collectRwdTot.rwdMap` 账本、时间权威（日切/活动期如涉及）。
- 排序：按 `type` 顺序 11 → 12 → 13 逐线判定；每条线只取"当前已到达且未领"档位；先读配置与账本，再决定是否发请求，发送后以账本确认。不存在跨线共享额度（旧代码按 `type` 独立记账）。
- 与其它域的分界：收藏奖励是纯到达型确定性领取，不消耗资源、不影响花架/土地状态；它发的不是 `gs.usr.share` 或 `gs.flowerArt.*`，也不领分享/视频奖励。

## 6. 失败、恢复、幂等

- **账本缺失/不可解析**：视为账本未知，本轮不领；等下一次权威同步，不凭配置猜已领。
- **业务失败**（回包 `errMsg`）：该线本轮不重试；记录原因，下一轮重新按账本判定。是否需要失败冷却由新实现配置（旧 `collection-line.mjs` 未见冷却常量，【待核实】）；至少不得在同一轮内紧循环重试。
- **超时/断线/崩溃**：保持 pending 不确定，不重发；重启只读同步账本，若 `recvIds` 已包含该档位则记已确认，否则等待/阻塞。
- **幂等**：`recvIds` 是服务端幂等凭据；同一 `type` 在已到达未领档集合为空时请求数为 0；重复同步不会触发重复领取。
- **回包只部分确认**：若一次请求结算多档，以账本新增集合为准，不按配置推测具体发了哪些道具。

## 7. 在 Synvanta 里的纯 C# 落点（计划）

> 实现进度（2026-12-27）：`MyGardenWorld.Rules/Collection/` 已落地 `CollectionStaticConfigReader`、`CollectionLedgerReader`、`CollectionScanPlanner`、`CollectionClaimPlanner`（含显式策略与 `SummarizeResponse`）；`MyGardenWorld.Game/Collection/` 与宿主已落地严格三线全快照 schema/归一化、仅 `{type}` 的动作参数与候选档位 expected-effect 证据、决策时重算前置条件、默认禁用策略、仅同 ActionId 快照同线新增候选且旧 recvIds 保留的因果 verifier。真实 Synvanta 引擎 + SQLite 临时库测试覆盖启用后确认一次且重启不重发、默认禁用零派发、Accepted 但无关联证据的在途动作跨重启仍阻断。与旧 JS 对 17 份历史静态配置读取的 159 个支持线档位逐值 SHA-256 一致（临时工具已删除）。真实 `c_flowerCollect` 含 `{id:-1}` 元数据行及 14/15/16 其它线，新解析器仅跳过元数据行并把其它线列在 `OtherTypes`，绝不产生动作。耐久意图复用通用引擎 ActionRecord/单槽，不是收藏专属账本；没有真实发送器/同步/回包提取、没有实机验证，三个玩法切片尚不能共宿同一宿主。

- 领域纯函数：`FlowerCollectCatalog`（解析 `c_flowerCollect` 得到三线档位表）、`CollectRewardState`（经验、`recvIds`、可达未领档、可领取类型）、`CollectRewardGuard`（可信账本根、已到达、未领、类型白名单）。
- 协议：`gs.collectRwd.recv` 请求 `{type}` 与回包；只读解析 `collectRwdTot.rwdMap` / `$collectRwdTot.rwdMap`。
- 动作：`ClaimCollectRewardsAction`（按类型逐线、每轮有上限、单次发送、账本确认）。
- 依赖：资料编译器（静态配置 `c_flowerCollect` 的 C# 解析，不执行 JS）、账本读取器、引擎动作槽与意图日志。
- 测试：移植 `work/collection-config.test.mjs`、`work/collection-state.test.mjs`、`work/collection-scan.test.mjs`、`work/collection-line.test.mjs` 的边界（缺账本根、`exp == 0` 行、未到档、已领、未知 type）为纯函数单测。

## 8. 验收要求

1. **接口与参数**：领取请求恒为 `gs.collectRwd.recv` 且请求体只含 `type ∈ {11,12,13}`；任何以档位 id、`recvIds` 元素或其它 type 发请求的路径在单测中请求数为 0。
2. **账本缺失 fail-closed**：同步包不含 `collectRwdTot.rwdMap` 也不含 `$collectRwdTot.rwdMap` 时，即使配置有档位且经验满足，三类领取请求数均为 0。
3. **到档判定**：某线当前经验低于所有 `exp > 0` 档的 `exp` 时不发该线请求；等于门槛时视为到达；`exp == 0` 的行永不作为可领档。
4. **已领去重**：`recvIds` 包含所有已到达档位 id 时该线请求数为 0；只少领一个时允许发 1 次该线请求。
5. **不遍历历史**：同一轮同一 `type` 最多 1 次请求，整轮请求数不超过配置上限；不会为多个已到达未领档对同一 `type` 发多次请求。
6. **确认规则**：回包成功但 `recvIds` 未新增、奖励未入账时保持不确定，不记成功、不重发；`recvIds` 新增后记确认并停止对该档请求。
7. **未知 type**：同步 `rwdMap` 出现 14/15/16 等 type 时只出现在状态报告中，不产生任何领取请求。
8. **配置缺失**：`c_flowerCollect` 不可用或某线无档位时，对应线请求数为 0，程序 fail-closed 不出错继续发其它请求。
9. **崩溃恢复**：发送后、记账前崩溃，重启只读同步账本，零重发。
10. **默认关闭/停止**：新程序未实机验证前默认关闭；停止标志落盘后无新写请求；同一账号单写者在途。
11. **配置对账（只读）**：旧注释中的三线元宝合计 `7110` 仅可用于核对配置解析是否完整，不得写成运行时断言或奖励承诺。

## 9. 未验证与待确认

- **当前经验字段与账本 `ICollectRwd` 的完整字段**：已只读确认旧 `getCollectionLedger` 直接消费 `rwdMap[type].exp` 与 `recvIds`，新纯规则同样只使用这两字段；其余 `uid/lvl/uTime/cTime/artCreateRwdList` 等继续不参与决策，服务端实际完整回包形状仍待实机确认。
- **`work/collection-line.mjs` 的开关、默认值与每轮额度**：已只读确认旧状态默认 `claimCollectionTierReward !== false` 风格只是注释线索；新规则显式设为默认禁用，且每次规划至多 1 个 `type` 请求（`MaxRequestsPerPlanningCall=1`），这是新实现的安全上限而非旧源码常量。旧线上默认/额度与失败冷却服务端行为仍待实机确认。
- **一次 `recv {type}` 服务端结算几档**：本文按"请求只带 type、服务端自行决定结算可达档位"表述，属根据参数形态的推断，【待实机确认】。
- **奖励道具与称号表、三线 53 行、元宝合计 7110**：来自旧代码注释引用的旧配置/旧规范（二手），线上版本 541.0.24 配置是否一致【待实机确认】。
- **是否存在每日领取次数上限/冷却**：旧 `collection-config.mjs`/`collection-state.mjs` 未见相关常量，不代表服务端没有【待实机确认】；新实现需实机验证后设定。
- **旧默认开启与实测结论**：属旧代码/旧文档二手证据，新程序未验证，默认关闭。
