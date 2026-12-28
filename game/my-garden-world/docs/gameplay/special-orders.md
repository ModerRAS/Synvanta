# 特价订单与特殊订单：玩法要求与限制

> 研究基线：旧仓库只读提交 `7766d68`（main），旧代码核对版本 541.0.24。本文覆盖旧源码中的“特价/特殊订单”分支：丝绸订单、建材订单及其视频单领取；发现旧代码里单独命名的“特价订单”并不存在独立接口，统一落在订单板共创订单动作中，故以 `work/special-order.mjs`、`work/special-order-submit-line.mjs` 等为准。不实现代码、不连接游戏、不运行旧程序。

## 1 玩法是什么

【旧行为】丝绸订单（satin，订单类型 7，完成计数 `109`）与建材订单（decorate，订单类型 8，完成计数 `116`）是和普通居民订单同板的特殊交花单：玩家按需求交花，分别调用 `gs.orderFlower.finishSatinOrder` 与 `gs.orderFlower.finishDecorateOrder`；另有视频形态（`isVideo=1`）通过 `gs.usr.share` 领奖，分享 ID 为 `19/34`（`work/order-constants.mjs`、`work/special-order.mjs`、`work/order-actions.mjs`）。

【旧行为】旧代码还有“库存拒单标记”和“视频失败冷却”：服务端返回缺货后记录该订单指纹与缺花材，避免对同一订单反复提交；视频奖励失败则同一槽位/分享组合 5 分钟内不重试（`work/special-order.mjs`、`work/special-order-submit-line.mjs`、`work/garden-special-order-refresh.mjs`）。

【旧行为】`order-flower-art`（`work/order-flower-art.mjs`）是花艺成品库存的只读汇总/命名辅助，供订单判定使用，不是独立写动作；新实现应把它归入共享库存投影，不照搬为游戏动作。

## 2 自动化范围与非目标

- 范围内：读取丝绸/建材订单与视频标记；花材库存核对；在显式开启并满足安全前置后提交可交的非视频特殊单；在单独合规验收与开关后领取视频奖励；缺货指纹/冷却；共享订单板计数与停止点依赖；状态与原因展示。
- 非目标：组队订单、培育订单、普通居民订单本体（见 resident-orders.md）、顾客订单（见 customer-orders.md）；不实现或建议任何绕过广告、伪造 `ext.token`、直接调用分享接口刷奖的做法。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| S-01 | 所有真实写动作（交花提交、视频奖励领取、刷新若为写接口）在新实现中默认关闭；未通过实机合规与风控验收不得开启 | 必须 | 任务规则；旧默认仅作旧行为记录（`work/automation-settings-defaults.mjs`、`work/order-actions.mjs`） |
| S-02 | 非视频单只有 `canFinish=true` 且 `isVideo` 非真时才允许生成交花动作；视频单只能走单独的视频计划，不得用交花接口提交 | 必须 | `work/order-actions.mjs`、`work/special-order.mjs` |
| S-03 | 库存与需求未知、订单数据不完整、同步未确认时不得提交；提交前必须核对实际花材库存达到需求 | 必须 | `work/special-order.mjs`、`work/order-shared.mjs` |
| S-04 | 缺货错误只冻结指纹匹配的订单（需求花材集合＋npcId/dialogId/finishCnt/cTime）；只有当前观测库存仍不高于错误时观测值时才维持该拒单标记，库存回升或订单变化后必须解除 | 必须 | `work/special-order.mjs` 的 `resolveSpecialOrderStockRejection` |
| S-05 | 视频奖励失败后同一 `shareId` 与槽位/订单（旧键 `video:shareId:boxId或kind`）冷却 `5` 分钟；其它槽位/订单不因此被阻断 | 必须 | `work/special-order-submit-line.mjs`、`work/order-actions.mjs` |
| S-06 | 视频单每轮最多 `3` 个候选（旧默认），环境变量可改但上限被截到 `5`；且视频单同样推进居民订单板总数，必须受 `49/99` 停止点余量约束，不得只看每轮数量 | 必须 | `work/order-constants.mjs`、`work/order-actions.mjs`、`work/special-order-submit-line.mjs` |
| S-07 | 丝绸/建材同属“交花单”，受每日居民订单目标约束；视频单不占该交花额度。每日目标达上限后不得产生丝绸/建材交花动作，视频动作仍须受 S-01 与停止点约束 | 必须 | `work/order-actions.mjs`、`work/order-constants.mjs` |
| S-08 | 旧常量给丝绸、建材各设每日上限 `120`，并以当日完成计数 `109/116` 对比；新实现必须把该上限当可配置且待实机核实的门控，不能当作服务端真实上限或绕限依据 | 必须 | `work/order-constants.mjs`、`work/special-order.mjs`；120 仅旧常量 |
| S-09 | 视频奖励不得通过无广告/无分享校验的直接接口调用实现；旧注释“PC 端拉不起广告、服务端不校验 `ext.token`、直接提交即可”属高风险声称，新实现永久禁用该路径直至官方合规链路与实机证据齐备 | 不得 | `work/order-constants.mjs`、`work/order-actions.mjs`；属【新实现不得直接继承】 |
| S-10 | 提交前必须完成体验守卫/会话/时间权威检查；会话过期、WS 超时、体验守卫错误必须中止本轮，不得吞掉继续提交 | 必须 | `work/special-order-submit-line.mjs`、`work/order-actions.mjs` |
| S-11 | 体验动作被拦截（非普通错误）时旧循环停止后续提交；新实现必须同样停止本轮并保留已完成结果，不得换接口重试绕过 | 必须 | `work/special-order-submit-line.mjs` 的体验阻断分支旧语义；具体错误分类需核对 `work/automation-errors.mjs` |
| S-12 | 提交成功后才允许应用本地库存扣减/完成投影，且以服务端回包同步为权威；不得在请求前本地扣花材或标记完成 | 必须 | `work/special-order-submit-line.mjs`、`work/special-order.mjs` 的本地投影路径；新实现要求 |
| S-13 | 与普通单、视频单共享订单板计数与停止点时使用同一份计数/动作顺序，不得各自为政导致合计跨过停止点；并发写没有统一闸门时不得并行提交多槽位 | 必须 | `work/order-actions.mjs`、`work/order-constants.mjs`；并发模型【待实机确认】 |
| S-14 | 新实现不得自动把 `bypassSpecialOrderDailyLimit`（旧单样本验证旁的旁路标记）带入正式流程；任何绕过日上限的开关只允许测试夹具且必须编译/配置双重隔离 | 不得 | `work/automation-settings-readers.mjs` 旧单样本验证读法、`work/order-actions.mjs`；属【新实现不得直接继承】 |

## 4 协议与数据

| 对象 | 旧接口/字段 | 用途与核实程度 |
| --- | --- | --- |
| 丝绸交花 | `gs.orderFlower.finishSatinOrder`；`orderFlowerTot.orderFlower.orderSatin` | 提交与读取；请求参数形态未核对 |
| 建材交花 | `gs.orderFlower.finishDecorateOrder`；`orderFlowerTot.orderFlower.orderDecorate` | 提交与读取；请求参数形态未核对 |
| 订单板进入/刷新 | `gs.orderFlower.enter`（旧由 `refreshSpecialOrders*` 封装） | 获取订单与计数；`work/garden-special-order-refresh.mjs` |
| 库存真相刷新 | `refreshSpecialOrderStockTruth`、`refreshSpecialOrdersWhenRequired`（旧函数名，内部接口需继续核对） | 防止用旧库存重复提交；具体请求/响应【待实机确认】 |
| 视频领奖 | `gs.usr.share { shareId, ext }`；丝绸 `19`、建材 `34`，`ext={opType:1}` | 旧行为；合规性【待实机确认】、默认禁用 |
| 订单字段 | `flowers` 花材需求、`isVideo`、`finishCnt`、`npcId`、`dialogId`、`cTime`、`videoShareId`、`videoRwd` | 见 `work/special-order.mjs`、`work/order-actions.mjs`；字段完整形态待核对 |
| 拒单字段 | `$specialOrderStockRejections[kind] = { code, itemId, need, observedHave, confirmedAt, orderFingerprint }` | 本地同步投影；默认错误码回退 `301`，不是全局服务端错误表 |
| 完成计数 | `cntMap[109].tdyCnt` 丝绸、`cntMap[116].tdyCnt` 建材；备用统计 `orderSatinFinishNum/orderDecorateFinishNum` | 与居民板口径相关，详见 resident-orders.md |
| 花艺成品汇总 | `work/order-flower-art.mjs` 读 `c_flowerArt` 与背包 `bag` | 只读辅助；花材需求汇总为 `flowerId -> need`，不直接产生写动作 |

## 5 默认值、开关、依赖与排序

| 项 | 旧默认/数值 | 依据 | 新实现默认 |
| --- | --- | --- | --- |
| 订单自动入口 | 旧 `autoSubmitOrdinaryResidentOrdersForLevelUp=false`；但特殊单受旧总开关 `AUTO_SUBMIT_SPECIAL_ORDERS` 与 `AUTO_SUBMIT_ORDINARY_RESIDENT_ORDERS` 控制 | `work/automation-settings-defaults.mjs`、`work/automation-settings-readers.mjs` | 关闭 |
| 视频单自动领取 | 旧默认随自动处理开启，除非显式 `false` | `work/order-actions.mjs` | 关闭且需广告合规实机证据 |
| 每轮视频候选上限 | 默认 `3`，环境上限 `5` | `work/order-constants.mjs`、`work/automation-settings-readers.mjs` | 关闭；开启后不得大于旧安全默认 |
| 普通交花顺序 | 视频单先列，再丝绸、建材，再普通单；达到日目标则只剩视频候选 | `work/order-actions.mjs` | 新实现应显式排序并保持日目标语义，不照抄松散循环 |
| 特殊单日上限 | 丝绸 `120`、建材 `120`（旧常量） | `work/order-constants.mjs`、`work/special-order.mjs` | 仅作待核实门控，不写死为服务端事实 |
| 视频失败冷却 | `5 × 60 × 1000 ms` | `work/special-order-submit-line.mjs` | 不得缩短 |
| 体验守卫/会话 | 继承全局设置，订单模块不自设阈值 | `work/special-order-submit-line.mjs` | 由 Synvanta 统一门禁提供，订单模块只用结果 |

依赖排序：刷新订单/进入面板（取得权威订单与库存）→ 体验/会话/时间门控 → 计算共享板计数与日目标、停止点余量 → 分别筛出可交非视频单与可领视频单 → 过幂等账本和库存储备 → 逐项提交/领取 → 用回包合并快照并重算；与普通单同轮时，合计动作须共享同一预算与计数增量。

## 6 失败、恢复、幂等

- **缺货**：旧代码在服务端返回物品不足时把本地库存对应花材置零并写拒单指纹，后续同一指纹且观测库存不高于当时值就跳过；库存回升、订单内容变化或重新同步后指纹失效。新实现必须保留“指纹＋库存单调条件”，不得把一次缺货永久封死订单。
- **视频失败冷却**：同一槽位/分享组合 5 分钟不重试，其它动作不受影响；旧失败表由调用方注入状态，新实现须持久化到本轮/跨轮可恢复的账本，否则重启后可能重复撞限。
- **体验阻断**：体验动作被拦截时旧循环停止，不再执行后续写；会话过期/WS 超时/体验守卫错误向上抛出。新实现必须区分“阻断（stop）”与“单项可恢复失败（continue）”，不得将所有错误一视同仁地重试。
- **幂等键**：非视频特殊单以“账号 + 订单种类 + 订单指纹（需求/订单标识/时间）”去重；视频以“账号 + shareId + 槽位/订单”去重并叠加服务端每日分享次数。响应丢失后先冻结再刷新，禁止立即重提；成功回包到达才落完成。
- **数据竞争**：如果刷新得到的新订单指纹与在途请求不一致，废弃在途请求结果对状态的影响，不把旧回包套到新订单；共享板计数跨轮增量必须可重建，不得靠本地自增替代权威计数。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- **领域模型**：`SpecialOrder`（Kind=Satin/Decorate、`IsVideo`、需求花材、指纹、时间与完成数）、`SpecialOrderStockRejection`、`VideoRewardSlot`、`SpecialOrderPlan`、`SpecialOrderActionJournal`。
- **纯策略**：`SpecialOrderClassifier`（可用/缺货/视频/不完整）、`SpecialOrderStockPolicy`（指纹与库存条件）、`VideoSlotCooldownPolicy`（5 分钟键值与上限）、`SpecialBoardStopPolicy`（与普通/顾客共享计数输入）。时间、配置、计数全部显式注入。
- **闸门**：统一 `OrderWriteGate` 负责开关、体验守卫、会话、幂等预占与体验阻断（stop）；`SpecialOrderExecutor` 只通过抽象协议端口发出动作，不直接引用真实游戏协议细节。
- **账本与恢复**：缺货指纹、视频槽位冷却、在途请求分开持久化；部分损坏时最保守地关闭对应写功能，不影响只读投影。
- **合规隔离**：视频奖励端口先只提供 Fake/禁用实现，真实贴片需在单独评审和实机证据后接入；不复刻旧注释中“无广告直接调分享”的实现。

## 8 验收要求

| 编号 | 可执行验收条件 | 依据 |
| --- | --- | --- |
| A-01 | 默认配置下：丝绸/建材 `finish*` 写调用数＝0，视频 `share` 调用数＝0；只读状态列明未启用 | S-01、S-09 |
| A-02 | 非视频丝绸状态 `canFinish=true, isVideo=false` 且开关开启、库存足 → 仅一个 `finishSatinOrder` 候选；`isVideo=true` 或 `canFinish=false` 时非视频候选为 0 | S-02 |
| A-03 | 需求需 3 朵、库存 2 时不得产生提交；库存未知或订单 `flowers` 缺失同样不产生提交 | S-03 |
| A-04 | 对指纹 F 报缺货且观测库存为 1 后：同一指纹且库存 0/1 的业务轮跳过；订单需求、标识或 `cTime` 改变为 F2 后恢复评估；库存同步回升到 2 以上也恢复评估 | S-04 |
| A-05 | 同一视频槽位失败后 `now+4m59s` 不重试，`now+5m` 才可再候选；另一 shareId 或另一 boxId 当轮不受累 | S-05 |
| A-06 | 一次快照有 6 个可领视频单且开关开启：旧默认每轮至多 3 个；配置请求 9 个时至多 5 个；若共享板计数为 49/99 或本批合计会跨停止点，则候选被截断/拒绝并给出原因 | S-06、S-13 |
| A-07 | 日目标 200 已达成：丝绸/建材交花候选数＝0；显式开启且合规的视频候选是否产生仅由视频开关、冷却与停止点决定；不得把视频单计入交花 200 额度 | S-07 |
| A-08 | 当日计数已达配置上限（旧常量 120）时对应非视频特殊单无候选；上限未知时按保守策略无候选 | S-08 |
| A-09 | 注入体验拦截：该动作之后的提交数＝0、无换接口重试；注入会话过期/超时：本轮异常终止并带结构化分类 | S-10、S-11 |
| A-10 | 请求超时后再次运行：刷新前同幂等键不产生第二次提交；刷新确认未完成后冷却未到仍不重试；成功后本地花材只在成功回包/权威同步体现 | S-12、第 6 节 |
| A-11 | `order-flower-art` 汇总只读；调用它不产生任何网关写调用，且缺失配置时不崩溃、输出未知状态 | 第 1 节、第 4 节 |
| A-12 | 任何构建或配置均无法在正式运行中启用 `bypassSpecialOrderDailyLimit`；测试专用注入不出现在发布配置 schema | S-14 |

## 8.1 已落地（round343）

- `MyGardenWorld.Host/SpecialOrderHandinAttemptHostComposition.cs`：特价单非视频交花尝试账本 Host 组合，仅注册配置与 `SpecialOrderHandinAttemptFileStore` 单例；不注册 IStrategy/执行器/传输/回执发送，不发送。

## 9 未验证与待确认

- **【待实机确认】“特价订单”术语**：旧源码未发现独立 `special-price`/`特价订单` 模块；若线上 UI 有超值/打折单，很可能复用丝绸/建材/普通单字段。需核对官方客户端文本与协议后再命名，本文只以旧 `special-order*` 源码为边界。
- **【待实机确认】视频奖励合规性**：`work/order-constants.mjs`、`work/order-actions.mjs` 的注释声称普通视频单 PC 端广告失败 909007、服务端不校验 `ext.token`、直接提交即可。此说法未经本轮实机验证，且**新实现不得直接继承**；在官方正常广告/分享流程、授权边界与风控明确前永久关闭。
- **【待实机确认】每日上限 120 的真实性**：`SPECIAL_ORDER_DAILY_LIMITS={satin:120,decorate:120}` 是旧源码常量，是否来自服务端配置、超过后服务端如何回错、是否与 `c_share.limit=5` 有关系均未知；不得将其当作可绕过的软限制。
- **【待实机确认】`isVideo` 判定形态**：旧代码用真值判断 `isVideo`，实际字段可能是数字/布尔；`videoShareId` 与 `boxId` 缺失时旧逻辑跳过，新实现需要协议样本确认字段名与类型。
- **【待实机确认】刷新与库存真相接口**：`garden-special-order-refresh.mjs` 的具体刷新频率、是否条件发 `enter`、是否消费服务端次数/时间窗口，本轮未逐行核对；`refreshOrder` 类接口在订单板上的效果也需实测。
- **【待实机确认】停止点与体验阻断耦合**：49/99 停止点、`[50,100]` 触发点、视频单是否计入板总计、体验被拦截时是否仍有服务端部分成功，均只由旧常量/旧代码推断，需在 541.0.24 实机复核。
- **【待实机确认】旧实机验收证据**：本次未读取到特殊单/视频单的旧实机通过记录，因此新实现不因“旧默认开启”而默认开启任何写动作。
- **未全部核对文件**：`work/garden-special-order-refresh.mjs`、`work/order-shared.mjs` 完整实现、`work/special-order-submit-line.mjs` 后半段的刷新合并细节未逐行读完；涉及库存扣减精确时机、回包字段以第 4 节标注为准并列入补查。

## 当前实现进度（round156）

- 已落地仅纯Rules `SpecialOrderSubmissionEligibilityRules`：特殊订单交花默认关，只允许确立非视频（IsVideo=No）且CanFinish Yes的丝绸7/建材8候选；要求明确新鲜同步/完整字段/正需求非负足够库存，并由调用方声明无缺货冻结、共享板预算允许、会话与经验门允许、无pending。3新Rules测试；本轮重建完整实跑Rules579+Game160=739，0警告错误。
- 仅纯事实候选非实机授权：无真实同步/订单/库存/共享计数/冻结指纹状态、无原子预留提交/耐久意图/到账或经验证据/Host发送；完全未实现视频奖励（不读取凭证、不调用share/SDK）或冷却账本，也不改普通居民/顾客订单。

## 当前实现进度（round157）

- 新增 `SpecialOrderStockFreezeRules` 纯内存缺货指纹门：显式记录订单身份/完成次数/时间/需求花ID集合与缺货花错误观察库存。同指纹且库存不高于错误值维持冻结；库存未知保守冻结；仅库存严格回升或指纹改变释放。需求ID有序去重，未知/非法字段保守处理。
- 3新Rules测试；本轮重建实际完整跑Rules582+Game160=742，0警告错误。仍无耐久冻结/冷却存储、恢复、真实回包解析、库存预留扣减、视频奖励或Host发送，未组合到交花资格；默认关候选不是授权。

## 当前实现进度（round158）

- 新增 `SpecialOrderSharedBoardRules` 纯预算门：调用方分别给共享板已完成数、花订单今日完成数、视频本轮已用候选、丝绸/建材今日完成数与显式可配限额（默认120）、花单日目标（默认200，0关）、视频轮上限（默认3，仅允许0..5）。
- 板完成计数恰为49或99时三族预算全部阻断；花单日目标或各kind限额达界只阻断对应花单；视频used达到轮上限只阻断视频预算，不占花单额度。null/负值/越界/used>cap全拒。
- 3新Rules测试；本轮重建后实际完整跑Rules585+Game160=745，0警告错误。此层只评估一份明确事实快照，无真实计数/自动推进/跨动作或并发原子预算/每日重置；未组合进交花资格或Host。`VideoCandidateAllowed`只是预算线索，不是视频奖励授权，亦无任何视频/分享/SDK执行路径。

## 当前实现进度（round159）

- 新增 `SpecialOrderHandinPrecheckRules` 纯组合：按资格门→显式缺货冻结值→对应Kind共享板预算顺序评估，任一阻断保留对应理由；全过仅返回further-checks候选。
- 即使资格证据布尔声明无冻结/板预算允许，仍独立检查传入的当前指纹与缺失花库存及板预算事实；视频资格仍被拒，视频轮预算已满不额外阻交花。
- 3新Rules测试；本轮重建完整实跑Rules588+Game160=748，零警告错误。仍是纯函数单快照，无真实同步/库存证据、耐久预留/意图/冷却、板计数推进、并发原子性、Game/Host发送或到账，未实现视频奖励或分享。

## 当前实现进度（round160）

- 新增 `SpecialOrderVideoFailureCooldownRules` 纯内存不可变冷却投影：键只按shareId与boxId（存在时）或Kind构造，显式失败记录now+300000ms；仅同键且until>now阻断，截止即放行；仅显式确认成功可清除指定键，不改原账本；缺/坏状态保守阻断。
- 3新Rules测试；本轮重建完整实跑Rules591+Game160=751，零警告错误。未做持久化/编解码、真实失败或成功采集、自动过时清理、视频动作或奖励链路；本项目无合规视频凭证，仍不实现分享广告SDK，冷却投影不授权领取视频奖励。

## 当前实现进度（round161）

- 新增 `SpecialOrderVideoFailureCooldownCodec` 严格v1 JSON编解码：仅version与entries，每条四种数值字段；确定性排序、空账本、long边界往返；拒绝重复/未知/整数越界、坏键、until不足300000或重复规范键，不返回部分状态。
- 3新Rules测试；本轮分别重建并实际完整跑Rules594+Game160=754，零警告错误。仍无文件存储/锁/原子替换/回读/迁移/真实证据采集/自动淘汰，也未接任何视频流程；编解码成功不是失败或成功证明，不是视频奖励授权，不改变默认关闭与不实现视频分享路径。

## 当前实现进度（round162）

- 新增 `SpecialOrderVideoFailureCooldownFileStore` 显式路径存储：Missing/Valid/Invalid区分，已验证账本确定性JSON经同目录临时文件写出、flushToDisk与原子覆盖；不自动清过期、不改写损坏文件。可选合作`.lock`租约，不等待、不自动用于Write，Dispose释放。
- 3新Game真实临时目录测试；本轮分别完整实跑Rules594+Game163=757，零警告错误。仍无协调器/回读确认、真实证据或时钟、自动清理/迁移/掉电恢复实测；纯阻断账本存储未接入任何视频或分享/SDK动作，非执行授权。

## 当前实现进度（round163）

- 新增 `SpecialOrderVideoFailureCooldownCoordinator` 绑定单规范键，在合作租约下显式记录失败或确认成功清除：读→纯规则→写→回读结构等值才Applied；写入IO失败PersistenceFailed，不可用/拒绝单独区分。`Inspect`只读评估该键是否阻断，未自动清过期。
- FileStore对数据路径为目录明确返回Invalid读取失败。3新Game真实文件测试；本轮完整实跑Rules594+Game166=760，零警告错误。PersistenceUnverified仅实现未确定性故障注入；仍无真实证据/时钟、多键事务、视频动作/奖励或Host发送，非授权。

## 当前实现进度（round164）

- 新增 `SpecialOrderHandinAttemptRules` 纯内存非视频交花尝试账本：按AttemptId有序保存Kind+完整订单指纹与阶段；Reserve→Pending、显式MarkInFlight、仅InFlight可Settle为Confirmed/BusinessRejected/Unknown；Unknown只能显式Resolve为确认或明确业务拒绝。
- 任何Pending/InFlight/Unknown未决全局阻断新预留；同Kind+指纹终生只允许一条尝试，明确业务拒绝也不自动重试；账本值相等与哈希按内容而非数组引用。
- 3新Rules测试；本轮重建完整实跑Rules597+Game166=763，零警告错误。仅内存状态，无codec/持久化/崩溃恢复/对账、真实回执或库存预留/发送；尚未结合资格或Host，不实现视频奖励或分享路径，不是授权。

## 当前实现进度（round165）

- 新增 `SpecialOrderHandinAttemptCodec` 严格v1 JSON：精确version与entries，每条8数值字段及有序需求花ID数组，无空白确定性序列化；空账本、混合阶段/Pending上限及long边界往返。
- 解码逐层区分空JSON/语法/schema/版本与状态无效；重复/未知/缺失/非整数/越界、非法Kind/Phase/指纹、重复键、未排序尝试ID或多未决一律拒绝且不返回部分账本。
- 3新Rules测试；本轮重建完整实跑Rules600+Game166=766，零警告错误。仅纯编解码，无持久化/锁/恢复/真实证据/对账或发送；不是交花或视频授权，不实现视频奖励/分享/SDK。

## 当前实现进度（round166）

- 新增 `SpecialOrderHandinAttemptFileStore` 显式路径存储交花尝试账本：Missing/Valid/Invalid读取，目录目标Invalid；Write验证后同目录临时文件fsync与原子覆盖，不自动推进/对账/删终态/改坏文件；可选非等待合作.lock租约不自动参与读写。
- 3新Game真实临时目录测试；本轮完整实跑Rules600+Game169=769，零警告错误。仅存储尚无自动推进协调器、回读确认、掉电恢复/迁移、真实证据、库存预留、Host或发送；不是交花或视频授权。

## 当前实现进度（round167）

- 新增 `SpecialOrderHandinAttemptCoordinator`：在合作租约下Inspect只读当前账本，Reserve/MarkInFlight/SettleInFlight/ResolveUnknown显式应用纯状态规则，写后回读结构等值才Applied；拒绝不写，IO失败PersistenceFailed，未核实PersistenceUnverified。
- 无自动状态推进、回执推断、重试或发送；Unknown仅显式解决，同键不重试。3新Game真实临时目录/只读故障测试；本轮完整实跑Rules600+Game172=772，零警告错误。PersistenceUnverified未确定性注入实测；无掉电恢复/迁移、真实证据/库存预留/Host/发送，不是到账或动作授权。

## 当前实现进度（round168）

- 新增 `SpecialOrderHandinAdmissionRules` 纯Rules准入：沿用资格/缺货冻结/共享板预检，并额外要求合法尝试账本和有效当前订单指纹；同Kind+指纹任何阶段不再准入，任一未决全局阻断其它候选，缺/坏当前指纹保守拒绝。
- 3新Rules测试；本轮重建完整实跑Rules603+Game172=775，零警告错误。仅纯准入，不调用FileStore/Coordinator、不Reserve、不发送，无原子跨文件事务/真实证据/回执；绿仅是进一步内部候选，绝非交花或视频授权。

## 当前实现进度（round169）

- 新增 `SpecialOrderHandinAdmissionFilePreflight` 只读文件预检：经协调器合作租约读取真实尝试账本，Observed才调用纯Admission；不可读/占用/损坏返回AttemptStateUnavailable，其余Candidate/Rejected保留原因和读回快照。
- 不Reserve、不写账本、不推进阶段、不发送；候选仅快照，与后续显式预留之间存在竞态窗口。3新Game真实临时目录测试；本轮完整实跑Rules603+Game175=778，零警告错误。仍无网络/同步/真实证据/回执/库存预留/Host/自动串联或视频路径，不是动作授权。

## 当前实现进度（round170）

- `SpecialOrderHandinAttemptCoordinator`新增`AdmitAndReserve`：同一合作账本租约内读取→Admission用该账本评估→仅合格且有效AttemptId才Reserve为Pending→持久化和结构读回确认。拒绝不改账本；不可用/写入失败/未核实不冒充成功。
- 3新Game真实临时目录测试；本轮完整实跑Rules603+Game178=781，零警告错误。仅本地Pending意图，不实扣库存、不标记已发送、不调用网络；Pending全阻新预留。无强制锁/跨文件事务、真实权威证据/回执/自动推进或恢复，未接Host/发送，非实机授权。
