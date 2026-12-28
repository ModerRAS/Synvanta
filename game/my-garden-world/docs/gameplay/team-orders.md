# 团队订单：玩法要求与限制

> 只读基线：旧仓库 `xjskp-sync-multi`（只读研究副本），`main`，提交 `7766d68`；旧代码核对版本 541.0.24。依据均为旧 Node 源码的静态核对，不代表实机验证；不运行旧程序、不联网、不实现代码。

## 1 玩法是什么

团队订单（组团订单）是花园里的限时协作订单：接取后按配置消耗指定花卉、推进轮次，完成后领取奖励；次数用尽时游戏可能提供消耗元宝的付费续开，到期未完成可暂存、之后取回。自动化负责接单、提交、刷新、领奖、存取和续期，但这些都是**会改变账号状态的写动作**，必须经过保护闸。

【旧行为】核心模块提供六种接口，默认保护团队触发与付费续期；【新实现要求】先以纯 C# 复刻判定、阶段机与恢复语义，在完成真实证据核对前默认关闭全部自动写动作，不把旧默认保护误读为「允许自动花元宝」。

## 2 自动化范围与非目标

范围内：识别有效状态、接单、库存满足时提交、库存不足时受刷新频率限制刷新、到期领奖、完成结算、暂存单取回、付费续期保护与失败锁定、运行记录归档。

非目标：不保证完成限时订单、不承诺刷新出目标花、不自动充值或绕过元宝不足、不把付费续期当默认收益策略、不把归档成功当服务端发奖成功、不替玩家选择高价值花的花费。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| TO-01 | 旧实现能力报告 `realValidated:false`；未完成实机核对前所有团队写动作默认关闭，不得声称已实机验证 | 必须 | `work/garden-team-order-runtime.mjs`（`realValidated: false`）；新项目约束 |
| TO-02 | 团队触发保护旧默认开启；开启时一律不自动触发，返回 `trigger-protection-enabled` 并强制保护，不读取历史放行 | 必须 | `work/automation-settings-defaults.mjs`、`work/team-order-experience-history.mjs`（`evaluateTeamOrderTrigger`） |
| TO-03 | 仅当触发保护被显式关闭后才评估经验空间；历史损坏或历史最大经验缺失/非正一律阻断，不当作 0 | 必须 | `work/team-order-experience-history.mjs`（`team-history-invalid`） |
| TO-04 | 经验守卫倍数默认 `2`，合法范围 `0` 到 `10`（含端点），须为有限数且精确到 `0.01`；非法值回退默认 2 | 必须 | `work/experience-settlement-threshold.mjs`、`work/team-order-experience-history.mjs`、`work/automation-settings-normalize.mjs` |
| TO-05 | 计算 `团队守卫经验 = 账户历史单次最大团队经验 × 有效倍数`；`所需空间 = 当前保护线最低余量 + 触发居民订单最大经验 + 团队守卫经验`；当前升级余量 `≤` 所需空间即阻断，等于也阻断 | 必须 | `work/team-order-experience-history.mjs`、`work/garden-team-order-runtime.mjs` |
| TO-06 | 历史样本只接受已完成、结算状态为 `completed` 且经验增量为正的团队奖励，按账号隔离、取历史最大值单调累积；失败/不确定/零增量不得当成功样本 | 必须 | `work/team-order-experience-history.mjs`（`recordTeamOrderExperience` 等） |
| TO-07 | 冷启动绕过必须同时满足：触发保护关闭、无历史记录、决策为未阻断且 `coldStartBypass:true`、原因 `cold-start-user-authorized`、有非空 `teamOrderReservationId`；请求还须是三种居民订单完成接口之一且居民订单计数 `49→50` 或 `99→100` | 必须 | `work/team-order-experience-history.mjs`、`work/automation-experience-guard-line.mjs`（`isAuthorizedTeamColdStartRequest`） |
| TO-08 | 团队订单协议六接口一旦获准入，普通经验预检不得中途打断；但【新实现要求】触发准入、付费续期和 `recvRwd` 经验奖励须各自设显式检查点。旧网关对六接口整体跳过预检，包括 `recvRwd`，【新实现不得直接继承】 | 必须 | `work/account-command-gateway-protocol.mjs`（`UNINTERRUPTIBLE_TEAM_ORDER_IFACES`）、`work/account-command-gateway.mjs`（不可中断分支先返回） |
| TO-09 | 付费续期保护旧默认开启；仅显式关闭才可能续期；读取开关或经验守卫状态异常均按保护阻断 | 必须 | `work/team-order-runner-paid-renew.mjs`、`work/automation-settings-defaults.mjs` |
| TO-10 | 续期前须有剩余付费次数、未尝试过、经验守卫未阻断、成本为合法元宝正整数且余额足够、无外部停止原因；任何不满足都不购买 | 必须 | `work/team-order-runner-paid-renew.mjs`（`handlePaidRenewAfterSettlement`） |
| TO-11 | 付费续期只允许在结算后按保护流程评估；一次挑战生命周期最多自动尝试一次，成功后重置为已确认；未知结果后锁定为未确认，不得自动重买或重试 | 必须 | `work/team-order-runner-paid-renew.mjs`（`resetSafetyForPaidChallenge`、`lockPaidRenewAfterUnknownResult`、`confirmPaidRenewTruth`） |
| TO-12 | 续期成功须服务端确认：有效状态为 2 或 3，且剩余次数下降或元宝余额恰减少成本，至少一项确认证据；仅请求返回成功不足 | 必须 | `work/team-order-runner-paid-renew.mjs`（`paidRenewConfirmation`、`recordPaidRenewSuccess`） |
| TO-13 | 服务端明确拒绝续期时记录并停止，不重试；拒绝通知本身未确认时也停止且不重试 | 必须 | `work/team-order-runner-paid-renew.mjs`（`declinePaidRenew`） |
| TO-14 | 单次运行安全上限：请求数 `400`，连续/累计未知状态上限 `8`，安全余量 `0ms`；触限停止，不无限重试 | 必须 | `work/team-order-runner-support.mjs`（`TEAM_ORDER_LIMITS`）、`work/team-order-runner-request-ops.mjs` |
| TO-15 | 曼珠沙华、伯利恒之星只刷新不提交；其他可提交花库存不足时不得提交，记录缺货并走刷新频率限制 | 必须 | `work/team-order-state.mjs`（`TEAM_ORDER_REFRESH_ONLY_FLOWER_NAMES`）、`work/team-order-runner-phases.mjs` |
| TO-16 | 状态或配置缺失不得猜：未知状态停止，缺订单配置停止，接单后状态未变化不得声称成功；发后无权威状态证据按结果未知对账 | 必须 | `work/team-order-runner-phases.mjs`、`work/team-order-runner-settlement-ops.mjs` |

## 4 协议与数据

接口常量均在 `work/team-order-state.mjs`：`takeOrder=gs.orderTeam.takeOrder`、`submitOrder=gs.orderTeam.submitOrder`、`refreshOrder=gs.orderTeam.refreshOrder`、`recvRwd=gs.orderTeam.recvRwd`、`storeOrder=gs.orderTeam.storeOrder`、`takeStoredOrder=gs.orderTeam.takeStoredOrder`。同文件列有对应 `IArg_*` 契约名，但本文不把它们当作已验证的完整线上 schema。

- 同步源：`orderTeamTot.orderTeam`，含 `status`、`startTime`、`orderNum`、`flowerId`、`remainingNum`、`rwd` 等字段（字段用途见 `work/team-order-state.mjs`、`work/team-order-runner-paid-renew.mjs`）。
- 接单：`takeOrder` 带 `{ isAgree: true, isCost: false }`；付费续期同接口带 `{ isAgree: true, isCost: true }`。两者不能混为一次调用。依据 `work/team-order-runner-phases.mjs`、`work/team-order-runner-paid-renew.mjs`。
- 取回暂存单：`takeStoredOrder` 带 `{ npcId: <占位符> }`，暂存单来自同步状态中最早到期者；恢复只在当前有效状态为 0 时选择。依据 `work/team-order-runner-phases.mjs`、`work/team-order-state.mjs`。
- 刷新：`refreshOrder`；提交：`submitOrder`。两者在网关团队动作锁集合内，旧默认动作锁时长 `300ms`（`DEFAULT_TEAM_ORDER_ACTION_LOCK_MS`）。依据 `work/account-command-gateway-protocol.mjs`。
- 奖励：`recvRwd` 是唯一直接经验接口，属于不可中断团队协议；奖励结算估算使用团队订单配置，结果应记录基数、倍率、贵族经验加成/有效状态等依据。详见 `experience-guard.md`。
- 配置表 `c_orderTeam`：`id=-1` 全局行读取 `$orderNeed`（触发计数）、`$orderTeamTime`（持续秒）、`$orderMax`（最大订单编号）、`$orderMaxSecond`（刷新频率相关）、`$storeTime`（暂存秒）、`$orderTeamBuyCost`（续期成本）、`$orderRwdBase`（奖励基数）；正 id 行为各订单花数、倍率与展示倍率。`c_monthCard` 的 `$expAdd/10000` 为贵族经验加成。依据 `work/team-order-state.mjs`（`loadTeamOrderConfig`）。实际表值以所读静态包为准，本文不凭旧测试硬编码。

## 5 默认值、开关、依赖与排序

| 设置 | 旧默认 | 说明/依据 |
| --- | --- | --- |
| `teamOrderTriggerProtectionEnabled` | `true` | 开启时禁止自动触发；`work/automation-settings-defaults.mjs`、`work/team-order-experience-history.mjs` |
| `teamOrderPaidRenewProtectionEnabled` | `true` | 仅显式 `false` 关；`work/automation-settings-defaults.mjs`、`work/automation-settings-normalize.mjs` |
| `teamOrderGuardMultiplier` | `2` | 合法 0–10、最多两位小数；`work/experience-settlement-threshold.mjs`、`work/automation-settings-defaults.mjs` |
| 自动跟进安全阀（经验保护共用） | 等级跳 `5`、经验倍 `10` | `work/experience-guard-common.mjs`；阈值线之外仍生效 |
| 团队请求上限 / 未知状态上限 | `400` / `8` | `work/team-order-runner-support.mjs` |
| 归档单次调用超时 / 启动尝试 | `2000ms` / `2` | `work/team-order-runner.mjs` |
| 界面等待 | 对话框就绪 `200ms`、下一动作 `300ms`、完成最长 `600ms`、奖励就绪 `1300ms` | `work/team-order-runner.mjs`（`TEAM_ORDER_UI_TIMINGS`）；旧 UI 实测口径，新实现只作等待参考，不保证时序 |

### 5.1 阶段与触发顺序

1. **外部停止与截止时间**：每轮先看停止信号，再以服务端时间/截止约束摘要；有效状态 0 结束（有动作记 `server-ended`，无动作记 `idle`）。依据 `work/team-order-runner-phases.mjs`。
2. **恢复**：若上次结果未知，先保留不确定状态并权威刷新；刷新失败停在 `result-in-doubt`，不得盲目续发。若有暂存单且当前无活动订单，先取回。依据同上。
3. **状态 1 接单**：发 `takeOrder(isAgree=true,isCost=false)`；确认状态推进后才继续，未确认记 `accept-unconfirmed`。
4. **状态 2 进行**：有订单配置且可提交则 `submitOrder`；否则刷新。受保护花仅刷新；缺货先记录再按 `refreshLimiter` 获取刷新许可，限流未获许可则停止。状态推进到 3 或继续下一轮。
5. **状态 3 奖励**：先等待奖励界面/迟到变更结算，再快照订单奖励并 `recvRwd`；若待结算未清返回 `settlement-pending`，不得重复领奖。
6. **结算后续期**：状态 3 的结算及保护完成后才评估付费续期。自动续期成功才继续新一轮；关闭保护、守卫阻断、次数/成本/余额不满足、已尝试、停止信号均走拒绝/跳过分支，不无限循环。
7. **终止归档**：收尾发布最终状态并归档；结果未知、缺配置、未知状态、外部停止、限额都可终止，但原因必须可区分。

## 6 失败、恢复、幂等

- **发送未知**：请求报错或回包不含团队状态时进入 `result-in-doubt`，保留动作前快照、当前同步与安全状态，先查外部停止，再权威刷新一次对账；刷新失败保留不确定，不重发写请求。依据 `work/team-order-runner-request-ops.mjs`、`work/team-order-runner-settlement-ops.mjs`。
- **迟到回包**：旧实现把服务端窗口结束后仍在途的提交/刷新记为待处理，后续仅在底层操作已结算且回包成功、含团队状态时合并；错误/拒绝/缺状态只记失败，不重复合并。依据 `work/team-order-runner-settlement-ops.mjs`（`consumePendingMutationIfSettled`）。
- **奖励幂等**：`recvRwd` 前保存订单与奖励快照；重复领取/已领取的明确业务结果不得当新发奖，也不得累计第二次经验。团队奖励经验样本只在成功且结算确认后写入。依据 `work/team-order-runner-settlement-ops.mjs`、`work/team-order-experience-history.mjs`。
- **续期不确定**：尝试前即置 `paidRenewAttempted`；传输错误后锁 `paidRenewConfirmed=false`，等待/查询权威确认而非再次购买；服务端明确拒绝停止，不重试。依据 `work/team-order-runner-paid-renew.mjs`。
- **库存对账**：确认提交可按服务端证据扣减本地库存；明确因库存拒绝时恢复/保留原库存上界；无证据不凭猜测改库存。具体分支见 `work/team-order-runner-inventory.mjs`。
- **归档失败隔离**：归档是旁路审计，不是发奖/扣费真相。单次归档调用超时 `2000ms`、最多尝试启动 `2` 次；出现未结算并发/超时会隔离后续归档写入并记录错误，不能反过来重发游戏写请求或把归档成功写成服务端成功。依据 `work/team-order-runner.mjs`、`work/team-order-runner-archive-ops.mjs`、`work/team-order-archive.mjs`。
- **归档安全**：运行身份由运行 ID、档案、账号与服务器标识绑定，恢复时核对身份，不匹配即拒绝；写入前脱敏，不把令牌、Cookie、账号 ID、昵称原样输出到文档/验收日志。归档含 JSON 账本与 HTML 展示，需原子写入与修订/恢复语义；详见 `work/team-order-archive.mjs`、`work/team-order-archive-sanitize.mjs`、`work/team-order-archive-identity.mjs`。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- `TeamOrderPolicy`：触发保护、续期保护、经验守卫倍数、上限常量与显式写动作开关；默认所有真实写动作关闭。
- `TeamOrderTriggerGuard`：纯函数输入剩余升级经验、最低保护余量、触发居民订单最大经验、历史样本、开关与倍数；输出阻断/冷启动/所需空间及原因。冷启动授权作为独立强类型凭据，不能由普通 `blocked=false` 冒充。
- `TeamOrderStateMachine`：状态 0/1/2/3、未知状态、阶段选择与停止原因；把协议发送抽象为端口，持久化待处理动作/结果未知/结算恢复。`PaidRenewPolicy` 独立处理一次尝试、确认证据、未知锁定与人工介入。
- 库存与奖励对账：以不可变证据和明确前后值处理，不依赖旧 JS 隐式类型转换；金额与成本用整数，倍率/贵族加成用十进制并定义取整。
- 审计归档端口：JSON/HTML 仅作可选旁路，脱敏与身份校验在写入边界强制；核心结算不依赖归档成功。真实游戏适配器未接入前仅 Fake/回放。

## 8 验收要求

1. 触发保护默认开启时即使经验充足、历史存在也阻断，原因 `trigger-protection-enabled`；关闭后分别构造无历史、历史损坏、最大经验缺失，仅无历史允许受控冷启动，其余阻断。
2. 倍数边界：0、0.5、2、10 合法，负数、10.01、无穷、NaN、超过两位小数非法并回退 2。历史最大 100、倍数 2 得守卫经验 200；最低余量 50、触发订单最大 80 时所需空间 330；当前余量 330 阻断、331 放行。
3. 冷启动八项条件逐项缺失均不绕过；居民计数 49→50、99→100 可匹配，48→49 或 49→51 不可；只有三种居民完成接口可触发该绕过。
4. 新实现中，已获准入的团队协议六接口不被普通经验阈值拦腰阻断；`recvRwd` 前设独立奖励准入，经验估算未知必须阻断，不得借「不可中断」跳过。旧网关源码却对六接口整体绕过预检（`recvRwd` 的奖励分支因此不可达），这是须修复的旧缺陷，不写成旧行为已保护。
5. 续期保护默认开时 `takeOrder(isCost=true)` 一次都不发；保护关但经验守卫阻断、成本非法、余额不足、剩余次数非正、已有尝试或停止信号时同样不发。
6. 续期成功证据：状态非 2/3 不确认；次数未降且余额未恰扣成本不确认；任一确认证据存在才记录成功；成功后重置允许下一挑战一次尝试。传输未知后即使余额看似未变也不得自动重买。
7. 请求计数到 400 或未知状态计数到 8 停止；服务端明确拒绝不重试；迟到回包不重复计数或发奖；`recvRwd` 重放不重复累计经验。
8. 曼珠沙华/伯利恒之星永不提交；缺货不提交；未知状态/缺配置不猜；归档超时只隔离归档、不触发写重试；日志不含秘密或个人标识。

## 8.1 已落地纯规则（round337）

- `MyGardenWorld.Rules/TeamOrders/TeamOrderTriggerGuardRules.cs`：触发守卫（TO-02~TO-05）+ 冷启动（TO-07）：保护开启一律阻断；历史损坏/缺失/非正阻断；倍数合法 0~10 且最多两位小数，否则回退 2；所需空间 = 最低余量 + 触发最大经验 + 历史最大 × 倍数，余量 ≤ 所需空间阻断（等于也阻断）；冷启动八项条件全部满足才授权（计数恰 49→50 或 99→100）。
- `MyGardenWorld.Rules/TeamOrders/TeamOrderPaidRenewRules.cs`：付费续期（TO-09~TO-13）：保护/守卫/已尝试/停止/剩余次数/成本/余额任一不满足不尝试；确认需状态 2/3 且次数下降或余额恰扣成本；未知锁定不重买。
- `MyGardenWorld.Rules/TeamOrders/TeamOrderSubmitGateRules.cs`：提交门（TO-15）与运行上限（TO-14）：曼珠沙华/伯利恒之星只刷新不提交；库存未知/不足不提交；请求 400、未知状态 8 触限停止。纯规则不发送。

## 8.2 付费续期尝试持久化链（round341）

- `MyGardenWorld.Rules/TeamOrders/TeamOrderPaidRenewAttemptRules.cs`：尝试账本纯规则（TO-09~TO-13）：Reserved→Pending→Confirmed / LockedUnknown / Rejected 五阶段；每 `challengeKey` 至多一次尝试（拒绝与未知锁定均不重试）；`IsValid` 要求 attemptId 严格递增、cost>0、sentUnixMs>=0；满 500 条时 Reserve 失败关闭拒绝（`team-order-paid-renew-attempt-ledger-full`），不截断丢弃既有锁。
- `MyGardenWorld.Game/TeamOrders/TeamOrderPaidRenewAttemptCodec.cs` + `TeamOrderPaidRenewAttemptFileStore.cs`：严格 v1 JSON 编解码（恰 6 字段）+ 租约文件存储（原子写、ExclusiveLease；租约忙 `team-order-paid-renew-attempt-file-lock-busy`、不可用 `team-order-paid-renew-attempt-file-lock-unavailable`）。
- `MyGardenWorld.Game/TeamOrders/TeamOrderPaidRenewAttemptCoordinator.cs`：Reserve→Pending→Confirmed / LockedUnknown / Rejected；租约忙或内容无效返回 Unavailable 且不改文件；写后回读验证。
- `MyGardenWorld.Host/TeamOrderPaidRenewAttemptHostComposition.cs`：仅注册配置与存储单例，不注册策略/执行器/传输/写路径。仍不发送，确认只接受权威证据。

## 9 未验证与待确认

- 【待实机确认】能力报告明确 `realValidated:false`；六接口真实回包结构、状态/截止时间/暂存/奖励字段、刷新限流与付费续期实际效果均未在真实游戏验证。
- 【待实机确认】`c_orderTeam` 与 `c_monthCard` 的实际配置值、静态包版本 541.0.24 与线上是否一致；触发计数、持续/暂存秒、刷新频率、最大编号、续期成本与奖励基数必须从实包核对，不沿用旧文档声称。
- 【待实机确认】经验守卫倍数 2 与公式的旧测试覆盖不等于线上安全边界；`历史最大团队经验 × 倍数` 是保守估算口径，真实奖励是否受贵族、活动、等级影响须核对。
- 【待实机确认】触发计数 49/99 的居民订单总数来源、冷启动用户授权如何取得、守卫关闭是否经真实用户明确操作；源码只定义判定，不证明操作合规。
- 【未验证】旧 UI 等待毫秒数是时序参考，不能证明跨设备/网络稳定；归档恢复、崩溃窗口与 HTML 展示仅静态核对，新 C# 需另做崩溃恢复验收。
- 【待实机确认】旧代码 `work/account-command-gateway.mjs` 先对不可中断集合整体返回，后文 `activeTeamOrderReward` 分支不可达；源码静态可证该路径绕过，但线上是否由其他入口补保护未知。新实现必须用显式准入阶段测试固定唯一路径，不继承该缺陷。
