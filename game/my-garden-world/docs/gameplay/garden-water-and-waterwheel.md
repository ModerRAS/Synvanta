# 水滴与水车：玩法要求与限制

> 状态：需求重写完成，部分实现（纯规则、配置读取与独立免费水滴切片；完整自动化与实机未实现）。依据：旧仓库（只读）`work/free-water-state.mjs`、`work/garden-free-water-receive-line.mjs`、`work/water-drop-status.mjs`、`work/garden-waterdrop-authority.mjs`、`work/garden-resource-status.mjs`、`work/garden-plant-context.mjs`、`work/waterwheel-*.mjs`（state/bucket-line/bucket-state*/failure tests）与 `work/game-defaults.mjs`。旧文档与旧测试的实机结论属二手证据。通用底线见 `cross-cutting-rules.md`；水滴的花费去向（浇水/补种）见 `garden-land.md`。

## 1. 玩法是什么

【旧行为】花园里水滴（道具 `7`）是浇水的消耗资源，旧程序有两条免费/低成本补给链：

1. **免费水滴**：按游戏配置的时间段（`c_gameCfg` 的 `$freeWaterTime`，回退 `[[11,14],[17,21]]`）在每日固定时段可领一次，单次奖励取 `$freeWaterNum`（回退 `[7,30]` = 水滴 `30`）。同步包 `freeWater`（或 `freeWaterTot.freeWater`）给出 `rTime`、`recvIdx` 当日已领下标。
2. **水车水桶**：水车按配置（`c_waterwheel`：`bucketCreateCd`、`bucketExistMax`、`bucketGetMax`、`bucketWaterMin/Max`、`bucketShareId`）生成水桶，可收取为水滴；部分桶为"视频桶"，必须先跳过广告再领。旧代码注释明确：水桶每日 0 点重置，未领会被清空，临近重置时必须无条件领取。

另有**水滴权威**层：任何自动补水/消耗判断前，必须先确定余额来自服务端快照而不是本地推算。

## 2. 自动化范围与非目标

**范围内**：在须补水的时点（剩余水量低于阈值且确有待浇水/可补种目标）领取当前时段已开启且未领的免费水滴；水车桶收取（普通桶直接 `recv`，视频桶严格 `skip → recv`）；临近 0 点重置的强制清桶；领取后的权威水滴刷新与对账。

**非目标**：
- 不充值、不购买水滴、不用元宝/金币/道具兑换或补领；不自动看广告（只调用旧协议中已存在的 `skip` 跳过视频）。
- 不在不缺水时为了"顺手"领取（旧代码有 `isPlantWaterEnoughForRefill`/`logWaterEnoughNoReceive` 抑制），但**水车临近重置清桶**是例外。
- 不做分享视频发奖（分享奖励机制见对应文档），本文只到水滴入账。

## 3. 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| W-01 | 水滴权威读取顺序：`$usrTot.data.bag[7]` → `data.itemMap[7]` → `usr.bag[7]` → `usr.itemMap[7]` → `bag[7]` → `itemMap[7]` → `oi.bd[7]` → `oi.bd[7]`；只认自有键（own property），取非负整数 | 必须 | `work/garden-waterdrop-authority.mjs`（`extractAuthoritativeWaterDropFromSync`） |
| W-02 | 服务端权威快照（`trust: "authoritative"`）与"客户端由服务端基线推算值"（`client-computed-server-baseline`）必须区分；后者不得当作领取成功证据，也不得用于解锁花费 | 必须 | `work/garden-waterdrop-authority.mjs` |
| W-03 | 任何改变水源的动作（浇水、领免费水滴、收桶、刷新等）之后，旧权威标记立即失效，不得把旧余额与新回包混算 | 必须 | `work/garden-waterdrop-authority.mjs`（`invalidateWaterDropAuthorityAfterWaterSourceDelta`） |
| W-04 | 免费水滴只在当前本地时间位于当日某个时段内（开始 <= now < 结束）、该下标不在当日 `recvIdx` 内、且水滴偏低（旧阈值默认 `16`，`AUTO_FREE_WATER_THRESHOLD`）时领取；`rTime` 与当前不是同一本地日时旧代码把 `recvIdx` 视为空 | 必须 | `work/free-water-state.mjs` |
| W-05 | 免费水滴接口 `gs.freeWater.recv`，参数 `{ idx }`（时段下标，0 起），下标只能取服务端配置/同步对应的已开启时段，不猜、不遍历全部时段硬试 | 必须 | `work/free-water-state.mjs`、`work/garden-free-water-receive-line.mjs` |
| W-06 | 免费水滴每日上限 = 配置中当日时段数（回退配置为 `2` 个时段、每时段 1 次）；同日已领下标不重发；本地记录只能作节流，不得当服务端已领凭据 | 必须 | `work/free-water-state.mjs`（`recvIdx`） |
| W-07 | 领取前若本地水滴权威不新，先按旧逻辑做一次刷新（`refreshAuthoritativeWaterDrop` / 必要时 `gs.usrLand.refresh`）；刷新本身也有读取节流 | 必须 | `work/garden-free-water-receive-line.mjs`、`work/garden-waterdrop-authority.mjs` |
| W-08 | 回包成功后必须看到权威水滴数量上升（或服务端 `recvIdx` 纳入该下标）才算到账；只收到 `ok` 记不确定 | 必须 | 通用规则；旧代码合并回包值属【旧行为】 |
| W-09 | 水车接口仅三个：`gs.waterwheel.enter`、`gs.waterwheel.recv`、`gs.waterwheel.skip`；不猜其它水车接口名 | 必须 | `work/waterwheel-state.mjs`（`WATERWHEEL_IFACES`） |
| W-10 | **顺序铁律**：视频桶必须先 `gs.waterwheel.skip` 再 `gs.waterwheel.recv`；`skip` 失败绝不 `recv` | 必须 | `work/waterwheel-bucket-line.mjs` 文件头注释与旧用例 `work/inspect-garden-cycle.waterwheel-video.test.mjs` |
| W-11 | 普通桶是否先 `skip` 由桶类型决定，新实现不得对所有桶统一跳过；视频桶开关旧默认关闭（`skipWaterwheelVideoBuckets: false`） | 必须 | `work/automation-settings-defaults.mjs`、`work/waterwheel-bucket-line.mjs` |
| W-12 | 旧默认 `autoReceiveWaterwheelBuckets: true`；阈值默认 `16`（`DEFAULT_WATERWHEEL_THRESHOLD`、`c_waterwheel`/`automation-settings-readers`）；不缺水时不收普通桶 | 记录（旧默认） | `work/automation-settings-defaults.mjs`、`work/waterwheel-state.mjs`、`work/waterwheel-bucket-line.mjs` |
| W-13 | 临近 0 点重置时进入强制清桶（`getWaterwheelMidnightFlushState`）：不受"水够就不领"抑制，"未领的会被清空，临近重置时必须无条件领取" | 必须（每日重置是否清空【待实机确认】） | `work/garden-action-time.mjs`、`work/waterwheel-bucket-line.mjs` 注释 |
| W-14 | 每轮收桶次数有上限（`getWaterwheelMaxReceivesPerCycle`）；强制清桶路径有独立额度；达到上限即停 | 必须 | `work/waterwheel-bucket-line.mjs`、`work/automation-settings-readers.mjs` |
| W-15 | 收桶失败按桶记录：失败计数 + 退避重试时间（`receiveFailureBucketNo`、`receiveFailureCount`、`receiveFailureRetryAfterMs`）；退避基值 `60000` ms，上限 `30` 分钟，同一桶最多 `3` 次失败后不再自动尝试（到当日重置/新桶才重新评估） | 必须 | `work/waterwheel-bucket-state-model.mjs`、`work/waterwheel-bucket-line.mjs`、`work/waterwheel-failure-backoff.test.mjs` |
| W-16 | 收桶回包不确定（超时/断线）时不得改走 `skip` 或重发 `recv`；等待同步或权威刷新确认，确认前该桶记为在途/不确定并阻塞后续收桶 | 必须 | 通用规则；旧代码 `waitForWaterwheelReceiveSync` 只等同步属【旧行为】 |
| W-17 | 旧代码一次 `recv` 带来的水滴增量超过 `bucketWaterMax` 视为异常（`isWaterwheelDeltaOutOfExpectedRange`），该次证据不得用于"到账确认"；只作旁证 | 必须 | `work/waterwheel-bucket-line.mjs`（`bucketWaterMax` 比较） |
| W-18 | 收桶是否成功以"收到同步/waitForWaterwheelReceiveSync 后水车状态为已应用（`isAppliedWaterwheelReceiveSyncState`）且水滴权威吻合"为准，不以本地乐观累加为准 | 必须 | `work/garden-waterwheel-state.mjs` |
| W-19 | 已收桶按日台账（`claimedBucketCount` / `claimedBucketDayKey`）只用于幂等与节流，不替代服务端状态；跨日自动归零靠日键翻转 | 必须 | `work/waterwheel-bucket-state-model.mjs`、`work/waterwheel-claimed-highwater.test.mjs` |
| W-20 | 新实现默认关闭所有补水写请求；只有完成新程序真实验证的子动作才可按本文"建议默认"重启，单一事实来源 | 必须 | 通用规则；旧默认开启结论全部【待实机确认】 |

## 4. 协议与数据

| 动作 | 接口 | 参数 | 成功证据 |
|---|---|---|---|
| 免费水滴领取 | `gs.freeWater.recv` | `{ idx }` | 水滴权威计数增加（回退配置每份 `30`），同步 `freeWater.recvIdx` 纳入下标 |
| 水车进入/读取 | `gs.waterwheel.enter` | 旧调用点参数本文未逐项复核，列入待核实 | `waterwheel` 子状态 |
| 收普通桶 | `gs.waterwheel.recv` | 旧调用为空对象 `{}`（见 `work/waterwheel-bucket-line.mjs` 调用点） | 同步水车状态已应用 + 水滴权威增加，增量 <= `bucketWaterMax` |
| 跳过视频桶 | `gs.waterwheel.skip` | 旧调用点参数形式未逐项复核（列入待核实） | `skip` 成功（业务回包无异常）后才允许 `recv` |

**同步字段**：`freeWater.rTime`、`freeWater.recvIdx[]`（或 `freeWaterTot.freeWater`）；`waterwheel` 相关子状态与 `advList`（视频桶列表）经 `work/garden-waterwheel-state.mjs`/`work/waterwheel-state.mjs` 读取；水滴权威字段 `$usrTot` 各背包路径的 `[7]`；金币等资源由 `garden-resource-status.mjs` 汇总。配置：`c_gameCfg`（`$freeWaterTime`、`$freeWaterNum`、`$freeWaterDmd`——第三项旧代码只读取，用途与是否涉及付费【待核实】）、`c_waterwheel`（上列 7 个字段，默认全 `null` 直到从静态配置填充）。旧本地状态文件位置与格式：见 `work/waterwheel-bucket-state-persist.mjs`、`work/waterwheel-bucket-state.mjs`。

## 5. 默认值、开关、依赖与排序

| 开关/常量 | 旧默认 | 依据 | 新实现默认 |
|---|---|---|---|
| `AUTO_HANDLE_FREE_WATER` | 开启（`=== "0"` 关闭） | `work/garden-free-water-receive-line.mjs` | 关闭，验证后开放 |
| `AUTO_FREE_WATER_THRESHOLD` | `16`（`DEFAULT_FREE_WATER_THRESHOLD`） | `work/free-water-state.mjs` | 验证后沿用 16 |
| `AUTO_WATERWHEEL`/`autoReceiveWaterwheelBuckets` | 开启（`true`） | `work/automation-settings-defaults.mjs` | 关闭，验证后开放 |
| `skipWaterwheelVideoBuckets` | 关闭（`false`） | `work/automation-settings-defaults.mjs` | 保持关闭；需单独实机验证 |
| `DEFAULT_WATERWHEEL_THRESHOLD` | `16` | `work/waterwheel-state.mjs` | 验证后 16 |
| 收桶失败退避 | 基值 `60` s、上限 `30` min、最多 `3` 次 | `work/waterwheel-bucket-state-model.mjs` | 原样保留 |
| 水车本地状态版本 | `WATERWHEEL_BUCKET_STATE_VERSION = 1` | `work/waterwheel-bucket-state-model.mjs` | 新实现不继承文件格式，仅继承语义 |

**依赖与排序**：观察同步 → 判断是否缺水或有待浇水/补种目标 → 免费水滴（时段内未领且低于阈值）→ 水车：先 `enter`/读取，再按桶顺序处理普通桶；视频桶严格 `skip` 成功后 `recv`，`skip` 失败该桶跳过；临近 0 点强制清桶优先于"水够不领"。每次领取后刷新权威水滴，再做土地侧花费。免费水滴阈值与土地侧 `PLANT_WATER_REFILL_THRESHOLD` / `AUTO_FREE_WATER_THRESHOLD` 在旧代码均为 16，新实现应只保留一处配置。

## 6. 失败、恢复、幂等

- **业务失败**（回包 `errMsg`）：记录原因，该桶/该时段本轮不再请求；水车桶进入失败计数与退避（W-15）；免费水滴若当日时段仍有效可下一轮按退避再判，不得紧循环重试。
- **超时/断线/崩溃**：动作处于不确定；重启后只读 `waterwheel` 状态与水滴权威，不重发 `recv`/`skip`；视频桶若 `skip` 结果未知，不得继续 `recv`。
- **会话过期**：旧代码用 `isSessionExpiredError` 识别为需重新登录，不计入桶失败次数（仅记录）。
- **幂等**：免费水滴以 `recvIdx` 与服务端余额为最终依据；水车以桶列表状态与当日已收台账为节流；本地乐观合并绝不能跨进程成为"已成功"证据。
- **跨日**：本地日键翻转清空当日计数，但必须重新以同步的 `recvIdx`/桶状态为准；本机时钟不可信时暂停写请求。

## 7. 在 Synvanta 里的纯 C# 落点（计划）

以下均为计划、未实现：
- 领域纯函数：`FreeWaterRules`（时段归一化、当日 `recvIdx` 过滤、可领下标选择）、`WaterwheelBucketRules`（桶分类、视频桶顺序、失败退避表、强制清桶判定）、`WaterDropAuthority`（多路径读取顺序、权威来源标记、失效规则）。
- 协议：`gs.freeWater.recv`、`gs.waterwheel.enter/recv/skip` 的 DTO 与回包解析；参数取值只来自同步。
- 动作：`ClaimFreeWaterAction`、`ReceiveWaterwheelBucketAction`、`SkipVideoBucketAction`；验证器核对水滴权威增量与同步状态。
- 依赖引擎：时间权威（服务器时间与本机日切）、耐久意图日志、错误分类（会话过期/业务失败/超时）。时间源当前在旧仓库 `work/time-authority.mjs`，新实现需引擎侧提供等价能力。

## 8. 验收要求

1. **免费水滴可领判定**：给定时段与 `recvIdx`，时段外/已领下标/水滴高于阈值（且非强制场景）时请求数为 0；时段内且未领且低于阈值时最多 1 次 `gs.freeWater.recv`，`idx` 必为该已开启未领取下标。
2. **跨日重置**：`rTime` 为前一日时旧 `recvIdx` 不阻止当日领取；`rTime` 为当日时已领下标阻止重发。
3. **到账确认**：回包成功但权威余额未增（或 `recvIdx` 未纳入）时动作停在不确定，不记成功、不重试；权威余额增加恰好一份奖励才确认。
4. **视频桶顺序**：对视频桶构造 `skip` 成功 → 才允许发出 `recv`；构造 `skip` 业务失败或超时 → `recv` 请求数为 0。开关 `skipWaterwheelVideoBuckets=false` 时视频桶不被 `skip` 也不被 `recv`。
5. **失败退避**：同一桶连续业务失败时，第 1 次后至少等 60 秒、第 2 次后至少等更长时间（不超过 30 分钟上限），第 3 次失败后不再自动尝试；退避期内该桶请求数为 0。
6. **重置清桶**：处于 0 点前强制窗口时，即使水滴充足也允许对未领桶发请求；非强制窗口且水滴充足时普通桶请求数为 0。
7. **异常增量**：模拟一次收桶回包后权威水滴增量大于 `bucketWaterMax`，该证据判为异常，不确认到账。
8. **权威失效**：浇水或收桶成功后旧权威标记被清除；使用旧值解锁花费的路径产生 0 个写请求。
9. **崩溃恢复**：发送后、记账前崩溃，重启实例只读状态，不重发 `recv`/`skip`。
10. **默认关闭**：新程序未完成实机验证前免费水滴与水车写动作默认关闭，配置唯一事实来源。

## 8.1 当前实现进度（纯规则与独立免费水滴 Game/Host 切片）

- round44 新增 `WaterwheelBucketFailureRules`：显式时区本地日+同桶累计失败，默认1/2/3档退避60s、120s、第3次耗尽；跨日或换桶重置，状态不可变、坏输入/坏状态 fail-closed，全程只内存推导。
- round45 新增 `FreeWaterEligibilityPlanner` 默认禁用纯资格预检：显式时区/显式时段默认 [11,14)/[17,21)，canonical 账本/显式 rTime 本地日决定是否尊重 recvIdx，显式权威水量 < 阈值16 且唯一活动时段下标未领才给出一个 `gs.freeWater.recv {idx}` 建议；blocked 保留已领诊断，不读取真实配置/余额、不发送或确认到账。
- round46 新增 `WaterDropAuthorityReader`：按 W-01 的8条服务端路径顺序自有键读取严格非负整数，首坏不回退；拒绝客户端推算或猜值；返回余额/来源/原因。
- round47 新增 `WaterAuthorityState` 不可变信任标签：只服务端已知快照为 ServerAuthoritative；客户端基线推算为 ClientComputedFromServerBaseline 且不可授权/确认回执；水源变化后失效、非法/溢出归 Invalidated。`PlanWithAuthority` 仅接受 ServerAuthoritative 数量。
- round48 新增 `FreeWaterReceiptVerifier` 无状态纯回执：仅 ready 基线计划 idx，后续可信服务端余额严格增加或当日有效 recvIdx 含 idx 才 Confirmed；客户端推算/同额/其他idx/旧日/坏账本不确认，ok 文本不作输入。
- round49 新增独立 `Game/FreeWater` 与 `Host` 工厂：完整快照严格投影权威水量和原始账本；策略/前置用注入时钟、显式时区和明确启用策略重算；动作参数只有 idx、期望效应只有基线与方案；验证器只认可关联本动作完整快照的权威余额严格增加或当日 recvIdx 含 idx。4适配器+3真实引擎SQLite临时库测试通过（确认一次重启不重发/禁用零派发/Accepted无证据跨重启不重发）；仍独立宿主不能与既有切片同 DI 共用。
- round50 新增 `FreeWaterConfigReader.Load/Create` 严格只读 `c_gameCfg`：唯一 id=-1 元数据，显式且不重叠的整数时段 `[start,end)` 0..24，奖励严格道具7正数量；坏值无默认回退。历史17份旧只读快照实际读取17/17 Available，均为窗口11-14/17-21、奖励7×30；此为该批历史解码数据证据，非实机到账。17项配置测试；Rules完整274项通过。round51 已把严格配置接到独立 Host 工厂：仅配置 Available 且调用方显式 enabled 才启用并使用配置窗口；无效配置强制禁用且使用不可接受空窗口，不回退默认值。真实引擎 SQLite 临时库确认配置窗口 [10,12) 在默认窗口之外可自动启用一次且重启不重发，配置无效时即使 enabled=true 也零派发；Game 完整63项、Rules274项共337项通过。RewardCount 仍只作诊断，不验证到账。
- round52 新增水车只读基线：`WaterwheelConfigReader` 严格读取 c_waterwheel 正整秒生成时间/上限及道具7奖励档（实读17/17历史解码配置均30秒/8/60、3..7各权重2000，未验证概率/到账）；`WaterwheelServerStateReader` 要求完整一致的 count 非负整数与 advList 正整数视频序号；`WaterwheelQuotaPlanner` 只按服务端 count/config 算剩余和下一序号视频标记，固定不写入/本地无桶未知，不是领取候选或许可。Rules完整290+Game63共353通过。
- round53 新增不可变本地水桶懒生成估算：显式时区本地日、显式剩余可领额度与严格 config，容量 min(存在上限,剩余额度)，按30秒节拍到期生成/截断/满额停表/扩容重起；跨本地日清零，回拨原状态不生成；坏输入不产出状态。仍纯内存且不证明服务端有桶，无抽奖/领取/skip/授权。Rules296+Game63=359通过。
- round54 新增无状态保守收桶证据：严格配置与完整前后状态必需，claim恰+1且前后水滴权威增加1..配置最大奖励才 Confirmed；claim+1但水滴未增/权威不可用 Pending；水滴增加但claim未恰+1不确认；权威水差超过配置最大奖励即使claim+1也标异常不确认；仅调用方证据分类，无动作关联/持久/授权。5新测试，Rules301+Game63=364通过。
- round55 新增默认禁用普通低水桶纯预检：严格配置/完整服务端count+advList/配额/本地生成下一状态/退避状态/水滴权威全部通过且显式启用普通桶、水滴严格低于显式阈值，才给至多一个 gs.waterwheel.recv 线索（BucketNo非已证协议参数）；视频桶无合法skip永久阻断不回退recv；不强制午夜、不发送不持久。6测试，Rules307+Game63=370通过。
- round56 新增午夜临期窗口纯时间规则：显式时区计算下一本地零点，剩余<=窗口分钟×60000（默认90，本地22:30含边界）才Active；0显式关闭，坏窗口/时钟fail-closed；只是观察，不检查桶/权威/退避，不跳过视频、不清桶、不发送，未接入预检/GameHost；未验证夏令时特殊切换。5测试，Rules312+Game63=375通过。
- round57 将午夜窗口接入普通桶预检：策略显式 AllowOrdinaryMidnightFlush 默认false；启用后活动午夜窗口仅免除水够不领的抑制，仍要求普通桶开关/可信水滴余额/本地估算桶/配额且不解除退避；报告可带FlushWindow诊断。视频桶午夜仍阻断，坏窗口fail-closed；策略关闭时忽略窗口参数。2综合测试，Rules314+Game63=377通过；仅只读线索，不发送不持久。
- round58 预检增加每轮尝试上限：策略MaxReceivesPerCycle默认8、FlushMinimumReceivesPerCycle默认60，Plan接受显式attemptsTakenThisCycle；普通用Max，显式午夜活动用max(Max,FlushMin)，attempts>=上限阻断cycle-receive-limit-reached。0/负配置或负计数fail-closed；计数仅调用方提供无状态检查，不自动递增/不持久化/不区分失败，并非耐久预算。1综合测试，Rules315+Game63=378通过。
- 未实现：快照新鲜度时效/来源验证、动作后自动失效接线、刷新节流/补领、免费奖励额度精确校验、真实参数发送/请求传输/线上关联、统一耐久意图与持久到账确认、本地生成状态持久化/重载/服务端对账、奖励随机选择与实际到账额度、视频桶凭证与skip、enter及视频强制清桶、持久循环预算对象/在途锁、Game/Host/统一宿主或实机。

## 当前实现进度（round363）

- 免费水滴领取尝试持久化链：`FreeWaterAttemptRules`（每 (dayKey, slotIndex) 至多一次尝试，slotIndex 为 `gs.freeWater.recv` 的时段下标；Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；拒绝分类 ServerRejected/EvidenceInsufficient/AlreadyReceived；达上限 500 时 Reserve 失败关闭拒绝 `free-water-attempt-ledger-full`，不截断丢锁）+ `FreeWaterAttemptCodec`（严格 v1 JSON，6 字段）+ `FreeWaterAttemptFileStore`（原子写/ExclusiveLease，错误 free-water-attempt-file-lock-busy/unavailable）+ `FreeWaterAttemptCoordinator`（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，Missing 按 Empty、租约忙/Invalid Unavailable，写后回读序列化等值验证）+ Host 组合 `FreeWaterAttemptHostComposition`（仅配置与存储单例，不注册 IStrategy/执行器/传输/发送）。14 新测试；完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1656 通过/0 失败。仍不发送，确认只接受调用方声明的权威水滴/recvIdx 证据。

## 当前实现进度（round360）

- 水车收桶尝试持久化链：`WaterwheelBucketAttemptRules`（每 (dayKey, bucketNo) 至多一次尝试；Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；拒绝分类 ServerRejected/EvidenceInsufficient/BackoffExhausted；达上限 500 时 Reserve 失败关闭拒绝 `waterwheel-bucket-attempt-ledger-full`，不截断丢锁）+ `WaterwheelBucketAttemptCodec`（严格 v1 JSON，6 字段）+ `WaterwheelBucketAttemptFileStore`（原子写/ExclusiveLease，错误 waterwheel-bucket-attempt-file-lock-busy/unavailable）+ `WaterwheelBucketAttemptCoordinator`（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，租约忙 Unavailable，写后回读序列化等值验证）+ Host 组合 `WaterwheelBucketAttemptHostComposition`（仅配置与存储单例，不注册 IStrategy/执行器/传输/发送）。17 新测试；完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1609 通过/0 失败。仍不发送，确认只接受调用方声明的权威水滴证据。

## 9. 未验证与待确认

- **免费水滴的时段/数量配置**：`[[11,14],[17,21]]` 与 `30` 只是旧代码回退常量；实际线上值来自 `c_gameCfg`（`$freeWaterTime`、`$freeWaterNum`），版本 541.0.24 的真实值与是否有额外限制【待实机确认】。
- **`$freeWaterDmd`（补领/补签成本）**：旧状态模块读取但本文未发现使用点；是否涉及付费【待核实】，新实现不得使用。
- **`gs.waterwheel.enter` 与 `gs.waterwheel.skip` 的精确参数**：仅确认接口名与 recv 空对象调用；参数形式待逐行复核。
- **每轮收桶上限与强制清桶额度数值**：读取自 `getWaterwheelMaxReceivesPerCycle` 与设置读取器，本文未取得确切默认数字【待核实】。
- **失败退避公式**：确认基值 60 秒、上限 30 分钟、最多 3 次；是否严格指数翻倍（60s→120s→…）未逐行核对【待核实】。
- **水桶 0 点清空**：来自旧源码注释与旧实测声称，服务端是否绝对清空【待实机确认】。
- **旧默认开启结论**（免费水滴、自动收桶）：仅为旧代码默认值与旧测试，新程序未验证，全部默认关闭。
