# 材料商店：玩法要求与限制

## 1 玩法是什么

【旧行为】材料商店（`work/material-shop-state.mjs` 的 `MATERIAL_SHOP_IFACES`）是花园周期商店：进入后看到若干材料行，用金币购买；午夜前还可刷新货架，按游戏配置前若干次免费，之后消耗元宝。旧实现分两部分：`work/garden-material-shop-line.mjs` 负责进店、购买和午夜刷新窗口；`work/material-shop-refresh.mjs` 负责纯计算的刷新资格与结果核对。

本文把金币采购与元宝刷新分开约束：前者消耗可再生的游戏金币，后者直接消耗付费货币元宝，风险等级不同。二者都改变服务端账本，免费刷新也不是只读操作。

## 2 自动化范围与非目标

- 【旧行为】可自动做：进入商店、按行用金币买可买项、在明确开启后的午夜前窗口刷新；刷新后重新读状态，最多 `MAX_MATERIAL_SHOP_REFRESH_ATTEMPTS_PER_CYCLE` 次尝试。
- 【新实现要求】默认关闭尚未经新程序实机验证的所有商店写请求，包括金币购买；不得以“金币不是付费货币”为由默认打开，也不得把旧的启用状态迁移为新默认真值。
- 非目标：不自动充值、不自动购买礼包、不用元宝购买材料行、不清空非金币行；不推断未下发的商品、不猜价格、不调用 `buyOneKey` 作整篮兜底。
- 【待实机确认】午夜刷新是否必须重进商店、重置时刻与本机时钟偏差、行 `action` 的全部字段。旧代码把本地 `Date` 当计划基准，新实现不能把它当服务端权威。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| MS-01 | 已知旧常量只登记 `gs.shopCultivate.enter`、`gs.shopCultivate.refresh`、`gs.shopCultivate.buy`、`gs.shopCultivate.buyOneKey` 四个接口；新实现只规划前三类中的必要调用，`buyOneKey` 不纳入默认写路径 | 必须 | `work/material-shop-state.mjs` 的 `MATERIAL_SHOP_IFACES`；【新实现要求】 |
| MS-02 | 购买按服务端下发的行逐行判断：仅 `canBuy` 行可买，用 `priceNum` 从金币预算扣减计划额；余额不足只跳过该行，不因一行买不起放弃其他可买行 | 必须 | `work/material-shop-state.mjs` 的 `planMaterialShopPurchases` |
| MS-03 | 购买行必须有明确金币计价和正整数价格；旧规划器把缺失/非数字价格回退为 `0`、把缺失金币回退为 `0`，新实现必须拒绝该行，不能用零价预算去下单价未知的商品 | 不得 | 【新实现不得直接继承】`work/material-shop-state.mjs` 的 `toNumber(row.priceNum, 0)`；`work/material-shop-config.mjs` 的数值回退函数 |
| MS-04 | 刷新默认关闭，`materialShopMidnightRefreshEnabled` 旧默认 `false`；这是唯一可直接继承的安全默认 | 必须 | `work/automation-settings-defaults.mjs` |
| MS-05 | 刷新资格须同时满足：显式开启、存在 `shopCultivate`、时间在有效窗口内、下一档费用不超上限；付费档（费用 `>0`）还须元宝余额明确且足够，未知余额不能当富余 | 必须 | `work/material-shop-refresh.mjs` 的 `getMaterialShopMidnightRefreshPlan`；【新实现要求】 |
| MS-06 | 默认窗口为本地 `23:50` 至 `24:00`，左闭右开；起点取设置或环境变量，终点仅取环境变量或默认；起止无效、起点不小于终点即不刷新 | 必须 | `work/material-shop-config.mjs` 的 `DEFAULT_MATERIAL_SHOP_REFRESH_WINDOW_START`、`DEFAULT_MATERIAL_SHOP_REFRESH_WINDOW_END`、`getRefreshWindowStatus` |
| MS-07 | 刷新费用上限默认 `4` 元宝、硬上限 `16`；旧设置选项为 `0,1,2,4,8,12,16`；上限必须为有限非负值且钳制到 `16`，不得以“无上限”或负数绕过；新实现只认账号设置这一个事实源 | 必须 | `work/material-shop-config.mjs`；`work/garden-material-shop-line.mjs` 的 `getMaterialShopMidnightRefreshOptions`；【新实现要求】 |
| MS-08 | 刷新费用只按已手动刷新次数 `mrCount` 计算：`mrCount<3` 为 `0`；`3..6` 为 `2^(mrCount-3)`；`>=7` 为 `min(4*mrCount-16,20)`；下一档超过自定上限就停，不能改成“再来一次” | 必须 | `work/material-shop-config.mjs` 的 `calculateMaterialShopRefreshCost`；`work/material-shop-refresh.mjs` 的 `refresh-cost-limit-reached` |
| MS-09 | 免费刷新余量按 `max(0, freeRefreshTimes - mrCount)`；仅余量 `>0` 才标 `free`，否则统一按付费档校验上限和余额。真实 `freeRefreshTimes` 只从配置读取，读取失败的默认值不是赠送额度 | 必须 | `work/material-shop-refresh.mjs` 的 `remainingFreeRefreshTimes`、`refreshKind`；`work/material-shop-config.mjs` 的 `freeRefreshTimes` |
| MS-10 | 旧常数每轮刷新尝试上限为 `16`；新实现必须保留为绝对上限，并以自定费用上限和“成功一次即止”的更严约束为准，不得因上限为 `16` 就花满 `16` 次 | 必须 | `work/automation-settings-defaults.mjs` 的 `MAX_MATERIAL_SHOP_REFRESH_ATTEMPTS_PER_CYCLE`；`work/garden-material-shop-line.mjs` |
| MS-11 | 有金币材料购买失败或结果未确认、仍有可买的金币材料、或存在未清除的非金币材料行时，不得进入刷新；停在本轮待确认，不用刷新掩盖失败 | 必须 | `work/garden-material-shop-line.mjs` 的 `safeForRefresh` 分支与停止原因 |
| MS-12 | 付费刷新成功一次后，新实现不得在同一轮继续追逐免费档或下一档；每轮至多一次付费刷新，之后必须等真实新周期和新授权 | 不得 | 【新实现要求】；旧行为见 `work/garden-material-shop-line.mjs` 刷新循环；`work/material-shop-refresh.mjs` |
| MS-13 | 免费或付费刷新是否确认只能由关联的刷新前后账本判断；元宝减少必须等于预期档位费用，`mrCount` 必须按预期推进，不接受“扣得少算赚、扣得多再看看” | 必须 | `work/material-shop-refresh.mjs` 的 `verifyMaterialShopRefreshOutcome` |

### 3.1 费用与自定上限示例

| `mrCount` | `0` | `1` | `2` | `3` | `4` | `5` | `6` | `7` | `8` | `9` 及以上 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 下一档费用（元宝） | `0` | `0` | `0` | `1` | `2` | `4` | `8` | `12` | `16` | `20`，即 `min(4*mrCount-16,20)` |

- 默认上限 `4`：在自定上限门处，`mrCount=6` 的下一档 `8` 已超限，因此即使硬上限 `16` 也不得继续；默认策略不是“花到 4 后免费续杯”。
- 上限 `16`：`mrCount=8` 的下一档 `16` 可达，若成功就停止；`mrCount=9` 的下一档 `20` 超过硬上限，必然阻断。
- 配置值 `3` 非旧设置选项但代码允许有限非负值；新实现建议只开放已核实枚举或明确记录的账号设置，不能让环境变量覆盖用户上限。

### 3.2 规划与后果的边界

- 逐行扣减金币只是旧规划器的本地预算演算：计划成功不等于全部材料已到账，未派发的行也不能记作已花费。
- 一次付费刷新成功后的后果不只是元宝减少，还包括货架变化、刷新次数推进和可能的限购状态变化，因此必须以刷新后真实快照收尾。
- 免费档与付费档共享同一 `mrCount` 语义；新实现必须记录为什么被判断为免费或付费，不能只看本地余额没有变化就判定没有风险。
- 付费档若元宝余额或 `mrCount` 无法观测，计划应阻断；禁止把“读不到”回退成零费用或继续用免费逻辑。
- 商店写权限与同账号其他旧进程互斥，数据库锁不能约束旧程序；切换实现前必须先停旧进程。
- 以下失败归类为独立事实：服务端明确拒绝、客户端校验阻断、已发送但结果未知、回执已收但账本未收敛；不得合并成一个 `failed` 后自动重试。
- 【建议】首轮实机验证只选一个低额金币购买与一次明确免费刷新，逐项记录前后余额、刷新计数和停止原因；未取得证据前保持账号级总开关关闭。

## 4 协议与数据

- 【旧行为】协议网关统一 `requestSync(ws, gsToken, iface, args, message)`；进店与刷新参数为空对象 `{}`；购买参数从行计划取得的 `action` 转发，本文不编造未核实的字段构造。
- 【旧行为】同步状态 `sync.shopCultivate` 中有手动刷新计数 `mrCount` 与可购买行；行字段使用 `canBuy`、`priceNum`、`action`。刷新计划使用 `getGardenResourceStatus(sync).yuanbao.count`，购买预算取单独传入的金币余额。
- 配置：`work/material-shop-config.mjs` 读取静态表 `c_shop_cultivate`；`safeLoadMaterialShopConfig` 返回的 `freeRefreshTimes` 来自 `$frTimes`。缺配置、读取异常或字段缺失的回退不是游戏真实配置，新实现不得把回退免费次数当既定额度。
- 结果核对：`verifyMaterialShopRefreshOutcome` 比较刷新前后元宝与 `mrCount`，并接受刷新后快照；原因码包括 `manual-refresh-count-not-confirmed`、`paid-balance-not-confirmed`、`yuanbao-delta-invalid`、`yuanbao-cost-mismatch`，以及旧代码已确认的 `paid-refresh-confirmed`、`free-refresh-confirmed`、`extra-free-refresh-confirmed`。
- 【新实现要求】账本至少保留动作 ID、接口、参数白名单、计划花费、刷新档位、派发前快照摘要、回执、刷新后快照摘要、实际差额、核对结论和停止原因；不含凭据、账号标识原文或原始回包全文。

## 5 默认值、开关、依赖与排序

- 默认值来自 `work/automation-settings-defaults.mjs`：`materialShopMidnightRefreshEnabled: false`，窗口起点与上限引用 `work/material-shop-config.mjs` 的默认值；旧代码还读取环境 `MATERIAL_SHOP_REFRESH_WINDOW_START`、`MATERIAL_SHOP_REFRESH_WINDOW_END`、`MATERIAL_SHOP_REFRESH_MAX_COST_YUANBAO`。新实现只保留账号设置唯一事实源。
- 旧开关：`AUTO_HANDLE_MATERIAL_SHOP=0` 整条线跳过；但它不控制主观收入，金币购买是否另有独立默认未完全确认。`AUTO_REFRESH_MATERIAL_SHOP_BEFORE_MIDNIGHT` 仅在显式设值且等于 `1` 时覆盖启用，其他值按关闭；若不设则读账号设置。旧 `MATERIAL_SHOP_REFRESH_MAX_COST_EXCLUSIVE` 仅兼容读取，新实现不继承该名称。
- 排序：【旧行为】进入商店后按计划购买并核对；`safeForRefresh` 允许后才计算午夜刷新；每次刷新后重进商店并重算，不沿用上一轮快照。
- 【新实现要求】重排为：账号写锁与停止旗标 → 功能授权与预算 → 进店观察 → 逐行核价、扣计划额并单次购买 → 入账核对 → 安全门 → 至多一次刷新 → 重读与核对 → 停止。刷新资格禁用、窗口外或无余额时不发刷新请求。
- 依赖：新鲜的金币与元宝余额、`shopCultivate`、可用的静态配置、可信本地时钟。任一项缺失时不得以缺省值继续写；金币行预算在本地逐行扣减只是规划，不代表服务器已接受全部订单。

## 6 失败、恢复、幂等

- 【旧行为】进店、购买或刷新失败会计入失败数并停止刷新，详见 `work/garden-material-shop-line.mjs`；超时、会话过期、经验守卫错误按该线策略重抛或终止。
- 【新实现要求】每次写前耐久记录意图，一次动作最多派发一次；回包失败或连接中断后只做只读查询，不重发 `refresh` 或 `buy`。结果不明时保持未决，不得改写为成功或免费。
- 免费刷新也改变服务端状态，同样需要前后计数核对；不能因为费用为 `0` 就跳过幂等保护。
- 【待实机确认】旧代码的元宝差额检验没有排除同窗口其他消费、奖励或另一进程造成的并发变化；新实现看到差额不符应标记不确定并停写，而不是重试或归因给自己。
- 重启后从持久化动作与账本恢复：已确认的刷新保持已确认，仅重读状态；未确认的保持待确认。计划余额与服务器实际扣款分开保存，拒绝、等待、已发未决、已确认不可混成一个布尔值。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- 领域模型：材料行、金币预算、刷新档位状态、刷新窗口、费用上限、计划与拒绝原因；费用计算与窗口判断是无 I/O 的纯函数。
- 策略：逐行购买规划器、刷新资格评估器、结果核对器；仅依赖传入快照和时钟，不读环境变量、不读文件、不访问网络。
- 运行时：动作目录登记接口及参数白名单；执行器只负责持久化意图、单次派发与事实回填；时钟、配置与日志脱敏由接口注入。
- 持久化：动作记录与核对结果分离保存，禁止用 UI 设置值替代运行策略输入；真实商店适配器不是本文交付。

## 8 验收要求

- 费用表：对 `mrCount=0..12` 的纯函数结果依次为 `0,0,0,1,2,4,8,12,16,20,20,20,20`；`mrCount` 缺失或负值不能绕过服务端权威校验。
- 上限：上限 `0/1/2/4/8/12/16` 各档只在下一档费用不高于上限时允许；默认 `4` 时 `mrCount=6`、`cost=8` 必须阻断；超过硬上限的配置被拒绝或限制到 `16`；负数/非数字不变成无上限。
- 窗口：默认在 `23:50:00` 可刷新，`23:49:59`、`24:00:00` 与次日 `00:00` 不可；起点等于或晚于终点、格式错误一律拒绝；窗口仅是计划资格，不作为服务端重置已发生的证据。
- 购买：两行金币材料余额只够第二行时，第二行仍被计划；余额不足的行被跳过；余额为负/缺失或价格缺失/为零/非整数时新规划器不产生该行动作；`canBuy=false` 的行永不进入计划。
- 核对：元宝未扣、扣额不符、`mrCount` 未变时均不得判已确认；确认免费/付费必须来自关联快照而非本地 `expectedCost`。付款费用为 `0` 的刷新也必须看到关联的额度/计数证据。
- 失败注入：派发后超时、回包错误、重进失败各一次，断言仅一次写派发、无自动重试、停止原因与持久化状态正确；旧循环的“成功后再刷下一档”不进入新验收用例的允许路径。
- 开关与额度回归：金币购买、付费刷新默认均关闭；显式只开刷新不能自动打开购买；环境覆盖上限的旧测试不应取代新账号设置测试。

## 8.1 当前实现进度（仅刷新费用与只读报价纯规则）

- round34 新增 `MaterialShopRefreshRules` / `MaterialShopRefreshQuotePlanner`：mrCount 费用表严格负数阻断，max默认4/硬夹16，免费额度须显式非负配置，付费档需成本不超上限且元宝余额足够；显式 enabled/windowOpen/shopLedgerKnown 输入，仅输出 eligible-readonly 报价或 blocked 原因。
- round35 新增 `MaterialShopRefreshWindowRules`：默认本地23:50:00–24:00:00、显式 TimeZoneInfo、严格HH:mm（24:00仅终点）、左闭右开，无效配置/时钟不开放。WindowValid/IsOpen 仍由调用方显式传给报价，不是持久授权。
- round36 新增 `MaterialShopPurchasePlanner` 默认禁用纯预检：输入调用方已提取的行记录，严格正 ShopId/唯一行、canBuy、金币 itemId11、正整数价格与显式非负整数金币余额；贪心按输入序购买，缺钱仅跳行、不丢后续可负担项；坏价/缺价/非金币/重复不扣预算。只输出 ShopId/价格候选与剩余额，不构造真实 action 参数。
- round37 新增 `MaterialShopConfigReader` 严格只读 c_shop_cultivate：元数据 $frTimes/$autoRefreshCd 非负整数（缺失/坏/重复不捏造额度，FreeRefreshTimes=null）；正唯一 shopId 行、奖励/金币成本正数、bLimit只接受非负整数文本或数值、可选 unlock_lvl/sort非负。坏行整体 invalid。17份历史解码配置只读核对17/17成功（各63行、免费3、自动刷新9000秒；临时探针未入库）。
- round38 新增 `MaterialShopBoardReader`：只读 canonical shopCultivate.infoMap/bRecord，按静态配置验证店铺/限购，显式实时成本不 fallback；坏行隔离并记原因，CanBuy 由剩余量>0、金币11与正价派生；输出行可直接交给默认禁用购买预检。
- round39 新增 `MaterialShopResourceReader`：仅 canonical $usrTot.data.gld/dmd 非负整数（或显式属性缺失时 data.bag[11]/[1] 非负整数回退），非法显式值不回退/不归零；输出余额/来源/问题原因，可显式传入购买预检与刷新报价。
- round40 新增 `MaterialShopCyclePlanner.Preflight`：默认关闭的总策略输入，显式分线开关；只在启用时组合静态配置/动态货架/余额/显式时区窗口/购买贪心预检/刷新只读报价并返回各子报告与关键原因。顶层 ready 仅代表有只读候选，固定不写入，无进入/刷新/购买动作执行。
- 未实现：账号/环境设置事实源、数据新鲜度/账号绑定校验、进店/购买发送/库存更新/回执/停止、失败冷却/耐久意图、refresh 发送/账本确认/预算执行/成功后重读、实机。

## 8.2 购买尝试持久化链（round342）

- `MyGardenWorld.Rules/MaterialShop/MaterialShopPurchaseAttemptRules.cs`：购买尝试账本纯规则：Reserved→Pending→Confirmed / LockedUnknown / Rejected 五阶段；每 `(dayKey,shopId)` 至多一次尝试，拒绝与未知锁定不重试当日；`IsValid` 要求 attemptId 严格递增、shopId>0、goldCost>0、sentUnixMs>=0；满 500 条时 Reserve 失败关闭拒绝（`material-shop-purchase-attempt-ledger-full`），不截断丢弃既有锁。
- `MyGardenWorld.Game/MaterialShop/MaterialShopPurchaseAttemptCodec.cs` + `MaterialShopPurchaseAttemptFileStore.cs`：严格 v1 JSON 编解码（恰 7 字段）+ 租约文件存储（原子写、ExclusiveLease；租约忙 `material-shop-purchase-attempt-file-lock-busy`、不可用 `material-shop-purchase-attempt-file-lock-unavailable`）。
- `MyGardenWorld.Game/MaterialShop/MaterialShopPurchaseAttemptCoordinator.cs`：Reserve→Pending→Confirmed / LockedUnknown / Rejected；租约忙或内容无效返回 Unavailable 且不改文件；写后回读验证。
- `MyGardenWorld.Host/MaterialShopPurchaseAttemptHostComposition.cs`：仅注册配置与存储单例，不注册策略/执行器/传输/写路径。仍不发送，确认只接受权威证据。

## 8.3 刷新尝试持久化链（round364）

- `MyGardenWorld.Rules/MaterialShop/MaterialShopRefreshAttemptRules.cs`：刷新尝试账本纯规则：Reserved→Pending→Confirmed / LockedUnknown / Rejected 五阶段；每 `(dayKey, refreshNo)` 至多一次尝试（refreshNo 为调用方分配的刷新序号，MS-10 每轮上限 16 的计数由调用方在序号上实现），拒绝与未知锁定不重试当日；`IsValid` 要求 dayKey 为 `yyyy-MM-dd`、refreshNo>=1、expectedCostYuanbao>=0、expectedMrCountAfter>=0；满 500 失败关闭 `material-shop-refresh-attempt-ledger-full`，不截断丢锁。
- `MyGardenWorld.Rules/MaterialShop/MaterialShopRefreshAttemptCodec.cs`：严格 v1 JSON 编解码（恰 6 字段：dayKey、refreshNo、expectedCostYuanbao、expectedMrCountAfter、phase、rejection），枚举按名解析。
- `MyGardenWorld.Game/MaterialShop/MaterialShopRefreshAttemptFileStore.cs`：原子写 + ExclusiveLease；读区分 Missing/Invalid。
- `MyGardenWorld.Game/MaterialShop/MaterialShopRefreshAttemptCoordinator.cs`：Reserve→Pending→Confirmed / LockedUnknown / Rejected；Missing 按 Empty、Invalid/租约忙 Unavailable；写后回读验证。
- `MyGardenWorld.Host/MaterialShopRefreshAttemptHostComposition.cs`：仅注册配置与存储单例，不注册执行器/传输/发送。仍不发送，确认只接受调用方声明的关联刷新前后账本证据（MS-13：元宝扣额等于预期档位费用且 mrCount 按预期推进）。

## 9 未验证与待确认

- 【待实机确认】`c_shop_cultivate` 真实配置的 `$frTimes`/费用表是否与旧代码一致；费用表是客户端侧计算，服务端是否按同一表扣款尚未验证。
- 【待实机确认】午夜刷新是否依赖自然跨日重置、进店是否必然重置计数、网速或本机时钟偏差导致窗口边缘跨日的行为，以及免费刷新是否会被服务端额外赠送。
- 【待实机确认】`verifyMaterialShopRefreshOutcome` 细节是否覆盖其他并发元宝变动、延迟同步造成的假不符；需要实机账本样本，而不是旧测试伪造快照。
- 【待实机确认】旧每轮 `16` 次尝试常量的全部循环分支与成功一次即停精确条件此前仅核对到常量及部分分支；新实现不得据此放宽为连续 16 次付费刷新。
- 【未核实】材料行 `action` 的全部字段形态、是否可能含元宝支付行、`canBuy` 是否足以证明计价币种；新实现必须显式拒绝非金币行并实地确认字段。
- 【新实现不得直接继承】用环境变量临时覆盖元宝上限、把旧设置显示值等同实际生效值、价格未知回退零；必须单一事实来源，并默认关闭全部写请求直到新程序实测通过。
