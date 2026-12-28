# 活动奖励：玩法要求与限制

> 状态：部分实现（仅为紫打call 的只读定位与默认禁用纯预检已落地；无耐久尝试账本、发送、到账确认、Game/Host 适配或实机验证）。只读基线：`xjskp-sync-multi` main `7766d68`（核对版本 541.0.24）。活动说明含旧手册的二手结论；生产代码只读核对，未实机验证。

## 1 玩法是什么

游戏的限时活动很多，但旧自动化**没有通用活动框架**。能确认接到自动领取的只有“为紫打call”（`tmpType=5801`）的每日免费道具：客户端进入面板会自动调用 `gs.actYzCall.dailyRecv`，旧程序等价地直接发 `{batchId}`。

旧手册/源码注释说每天可白拿 3 个荧光棒（道具 1034），当天不领作废；该奖励数量与物品来自手册口径，不是本次实机确认。`actTot.map` 只是当前在期实例清单，不能推导其他活动的入口、奖励或可领取性。

## 2 自动化范围与非目标

- **唯一在范围**：`work/act-yz-call-line.mjs` 的为紫打call每日领取及它的开关、活动定位、持久化与失败处理。

- **不在范围**：通用活动 enter/claim/recv 引擎、活动礼包、活动任务、抽奖、竞技、公会赛、限时商店、付费礼包、兑换、活动剧情；也不含名称相近但无关的宫殿/`garden-palace` 类玩法。旧手册列出它们只作背景，不是开放清单。

- **不做**：动态猜测接口名、扫描活动表后自动调未知 RPC、把“在期”当“可领”、为其他活动新建统一适配器。以后新增活动须单独需求、单独协议证据与验收。

- **新实现默认**：活动领取写动作随新项目总闸默认关闭。旧实际默认开的是为紫打call，它是唯一可作为后续“验证通过后按旧默认开启”候选的活动，不能据此自动打开其他活动。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| A01 | 只允许已登记的 `gs.actYzCall.dailyRecv {batchId}`；不得泛化到其他活动接口 | 必须 | `work/act-yz-call-line.mjs`、`work/automation-game-contract.mjs` |
| A02 | 只有显式开关为真、存在唯一可信在期 `tmpType=5801` 实例、batchId 有效且当日未尝试才可派发 | 必须 | `work/act-yz-call-line.mjs` 的定位/状态；唯一性为新加强 |
| A03 | 同一 `batchId` 同一自然日至多一次请求，成功、业务拒绝、普通错误、结果未知均算已尝试 | 必须 | `work/act-yz-call-line.mjs`、`work/act-yz-call-line.test.mjs` |
| A04 | 发送前耐久写当日尝试；写失败不得发送；重启、once 进程、重复调度均不能绕过 | 必须（新加强） | 旧落盘失败仅告警且先发后写，见 A06/A08 |
| A05 | 不凭本机时间宣布活动在期、不补领过去日期、不在跨日不确定时重发昨日请求 | 必须 | 旧仅本机时间匹配 `bms/ems`，新实现须受信时间/服务器周期 |
| A06 | 不得把失败后自动重试说成幂等；服务端幂等拒绝只说明最终可能不重复到账，不能防止异常高频请求 | 必须 | 旧代码注释称服务端幂等拒绝；用户“不重复发送”要求 |
| A07 | 会话过期、超时、经验保护停止等必须显式上报阻塞，不得吞后当成功 | 必须 | `work/act-yz-call-line.mjs` 的致命错误上抛语义、对应旧测试 |
| A08 | 新实现默认关闭；只为紫打call保留验证后开启路径，开关与运行同源 | 必须 | 旧默认开见 `work/automation-settings-defaults.mjs`；新项目默认关闭规则 |
| A09 | 不发付费/消耗资源请求，不领取需要充值、抽奖或真实社交的任务奖励 | 不得 | 范围边界；旧唯一入口为纯每日领取 |
| A10 | 日志不得输出 token、cookie、账号 ID、昵称；只保留活动类型、batchId 脱敏/内部编号或结果类别 | 不得 | 通用隐私约束 |

## 4 协议与数据

- **接口**：`gs.actYzCall.dailyRecv`；参数只有 `batchId`。`work/automation-game-contract.mjs` 将 `act-yz-call` 登记为该接口/J 参数白名单。`work/act-yz-call-line.mjs` 导出 `YZ_CALL_TMP_TYPE=5801`、`YZ_CALL_DAILY_RECV_IFACE`。

- **活动实例**：从同步包 `actTot.map` 找 `row.tmpType===5801`；`bms` 为开始、`ems` 为结束，旧判定 `bms <= now < ems`；开始/结束缺失或非正数跳过；`batchId` 取 `row.batchId ?? 条目键`。旧代码返回遍历到的第一个匹配项。

- **奖励线索**：`work/act-yz-call-line.mjs` 头注释引用 `docs/specs/2026-12-09-gameplay-handbook/activities.md`：免费道具每天 3 个、道具 1034，过期作废。奖励是否由 `dailyRecv` 回包直接置位、回包形状与到账证据【未从源码验证】。

- **旧本地状态**：内存 `state.yzCallDailyLedger`（`Map<batchId,{dayKey,ok,atMs}>`）；持久账本文件名 `yz-call-daily.json`，位于 `TEAM_ORDER_STOP_PATH` 同目录，单对象仅保留最近一次领取记录（不是多账号/全历史表）。`ledgerPath:null` 仅测试时内存模式。依据 `work/act-yz-call-line.mjs`。

- **旧日键**：固定 UTC+8 后取 `YYYY-MM-DD`，按上海零点跨日。不是服务器日键；新实现应优先用受信服务器周期/时间，无法确认则不发。

## 5 默认值、开关、依赖与排序

- **旧实际默认**：`work/automation-settings-defaults.mjs`、`work/system/profile-settings-defaults.mjs` 的 `claimYzCallDailyRewards: true`；`work/automation-settings-normalize.mjs` 与 `work/system/profile-settings-merge.mjs` 采用 `!== false`，所以缺键仍开。它是旧默认开启的活动。

- **旧注释/测试与实现不一致**：`work/act-yz-call-line.mjs` 头注释写“默认关、仅显式 true”，旧测试第一条也传空设置断言默认关；但生产规范化后的空设置实际为 true。注释/该单测不能证明旧运行默认关。新实现不得保留这种双口径。

- **新默认**：所有写动作初始 false；`claimYzCallDailyRewards` 是唯一有旧默认真实开依据的候选。只有新模式通过后，才可按产品决定把这一项单独改成默认 true；其他活动没有开关。开启后该布尔项必须是唯一运行来源。

- 决策顺序：开关 → 时间可信 → 存在且唯一在期 5801 → batchId 合法 → 状态/终止记录 → 每日已尝试 → 原子写意图 → RPC → 保存结果。任何前置未知均零请求。

- 旧代码只考虑单个实例；新实现遇到同一时间多个 5801 实例应 `ambiguous-active` 跳过，不能沿用遍历首项。活动未来日期/时钟偏差不得靠等待或改系统时间修正。

## 6 失败、恢复、幂等

- **旧行为**：每调用最多一个请求；同 batchId 同上海日本地账本已记则跳过；成功后记录；普通请求失败也记已尝试；会话过期/超时/经验保护等致命错误上抛。跨进程由 JSON 账本防重，`once` 模式每次新进程。

- **旧缺口（不得继承）**：先发请求后写账本；写账本失败仅告警继续；账本读取损坏当无记录；只保留最近一天/一个 batch 的结构在跨日或活动换期时容易丢去重信息。旧实测注释明确出现过同一天第二次 `once` 又发一次，说明仅内存不可靠。

- **新要求**：在动作槽内先写 `Attempt(batchId, activityId, periodKey, attemptId, state=Dispatched)` 并耐久落盘，再发送；写失败零请求。收到明确业务回执后更新终态；超时/断线/崩溃/无法解析保持 Unknown，重启不重发。

- **新要求**：成功、拒绝、Unknown均可占用当日额度；只有服务端权威回执证明请求在服务端未生效且产品明确允许“同日一次重试”时才可重试，但默认策略仍是宁可漏一次。跨日解除需受信时间或服务器新周期；不是把本机日期字符串改一下就重来。

- **新要求**：账本损坏/版本不支持/读写错误均关闭领取并告警，不以空账本继续。每条尝试有唯一键（账号、活动实例、日键）阻止重复插入；不得仅靠内存 Map。

- 回包仅 `ok:1`/收到响应不证明具体奖励到账。旧代码没有在本次核对中给出可验证“领取成功”字段；新动作先以“已派发/已接受/结果未知”记事实，服务端账本或权威回执确认后再记已领。

## 7 在 Synvanta 里的纯 C# 落点（计划）

> 实现进度（2026-12-27）：已落地 `MyGardenWorld.Rules/ActivityRewards/YzCallDaily.cs`：`Scan` 只读 `actTot.map` 数值 `tmpType=5801` 行（bms/ems 正有限且 bms<ems、batchId 正安全整数或 canonical 正整数键；匹配脏行进 Reasons）；`Plan(sync, nowUnixMs, trustedPeriod, attemptState, policy)` 默认禁用的纯预检，启用时要求显式可信活动日、正受信时间、map 干净、唯一在期实例与明确 `NotAttempted`；只有全通过才输出至多一个 `YzCallDailyPlannedRequest(batchId)`（接口常量唯一 `gs.actYzCall.dailyRecv`）。4 项纯规则测试通过。**没有耐久 Attempt 账本、写前持久化、跨进程防重、Unknown 阻断的存储实现、发送器、回包/到账确认、Game/Host 适配或实机验证；`CanPlanSingleRequest` 不是持久授权。** 本节计划的 `ActivityPolicy/ActivityAttemptStore/YzCallDailyClaimHandler` 中只有预检规则命名落地，其余未实现。

- `ActivityPolicy`（暂仅命名 YzCallDailyPolicy）：读取版本化 `ActivitySnapshot` 与设置，输出 Skip/Dispatch 及原因；不调用其他活动通用派发。

- `ActivityAttemptStore`：每账号 SQLite 表保存活动类型、实例/批次、日键、尝试号、状态、回执摘要、时间来源；唯一约束防同目标重复。

- `YzCallDailyClaimHandler`：白名单命令，仅构造 `gs.actYzCall.dailyRecv`；先 PrepareAndPersist，再由引擎行动槽派发，最后 ApplyReceipt。模型/网络超时归类为 Unknown。

- 生产组合默认不注册该写动作；模拟器可注入时钟/回执验证。等新程序实机验证、平台边界确认后单独启用，绝不顺便搭出通用活动框架。

## 8 验收要求

1. 开关默认关：缺键、空对象、损坏配置、显式 false 均零请求；只有明确启用且验证放行时进入后续判定。

2. 范围：表中无 5801、类型不符、bms/ems 缺失或到界外、无 batchId、batchId 非法、多个活动同时匹配，均零请求；不得对 4301、5802 或猜测接口发请求。

3. 一次：同 batchId 同日成功后再调用、模拟第二次进程启动、并发两次唤醒、重复同步包，都只能存在一个派发意图和一个 RPC。

4. 失败：请求报错、超时、拒绝、崩溃恢复后同日不重发；账本写失败零请求；损坏账本零请求而非清空；致命错误可见并阻塞而不是成功。

5. 时间：上海日界/服务器日界分别造用例；时间来源不可信时零请求；跨日且新活动实例、新 batchId、账本正常时才允许下一次。

6. 隐私/副作用：日志无凭证和个人标识；Fake 回放中只有一次白名单请求，无任何其他活动或资源消耗。

7. 如果产品未来主张“默认开为紫打call”，单独验收新程序实机领取与跨进程不重发；未通过前保持默认关，不以旧默认表替代验收。

## 8.1 已落地（round349）

- `MyGardenWorld.Host/YzCallAttemptHostComposition.cs`：为紫打call尝试账本 Host 组合，仅注册配置与 `YzCallAttemptFileStore` 单例；不注册 IStrategy/执行器/传输/回执发送，不发送。

## 9 未验证与待确认

- `dailyRecv` 的完整回包、成功字段、3 个道具 1034 的到账方式仅见旧注释/手册，未实机确认；奖励可能随活动版本变化。

- 服务端是否真的对重复 `dailyRecv` 幂等拒绝、是否返回明确“已领”错误码，旧代码只是声称；新实现不得依赖服务端兜底防重。

- 活动实例在同步包缺字段、重复实例、跨日提前/延后刷新时如何处理未核实；当前旧代码采用本机 `Date.now()` 与遍历首项，不能作为新规范。

- 旧源码头注释与旧测试说默认关，但实际默认表为开；本文以实际默认链为准并标冲突。新默认关是安全策略，不声称旧程序曾经默认关。

- 旧 JSON 账本具体保留窗口/覆盖语义由单对象写入，源码结构清楚；多账号是否共享目录及并行 `once` 的竞争风险未实测，新实现必须每账号独立事务库。

- 其他活动（含活动礼包/任务/公会赛/节日剧情）只有旧手册或逆向零散记载，未登记为可自动化；任何“顺手支持通用活动”的提议【新实现不得直接继承】。