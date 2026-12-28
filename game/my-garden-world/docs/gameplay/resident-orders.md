# 普通居民订单与订单里程碑：玩法要求与限制

> 研究基线：旧仓库只读提交 `7766d68`（main），旧代码核对版本 541.0.24。本文只描述玩法规格与新实现要求，不实现代码、不连接真实游戏、不运行旧程序。接口与数值优先引用旧源码；旧注释、旧文档和旧测试只作线索。

## 1 玩法是什么

【旧行为】普通居民订单展示在居民订单板：居民按花材清单收购花朵，玩家凑齐后逐单交付，获得订单奖励并推进当日完成数。订单数据位于 `orderFlowerTot.orderFlower.orderMap`，提交走 `gs.orderFlower.finishOrder`（`work/order-constants.mjs`、`work/resident-order.mjs`）。

【旧行为】订单板还承载两类支线：丝绸订单、建材订单（见 special-orders.md）与视频单。视频单不是交花单：客户端以 `gs.usr.share` 领取 `videoRwd`，普通居民单分享 `shareId=5`、带 `boxId`，丝绸/建材为 `19/34`（`work/order-constants.mjs`、`work/order-actions.mjs`）。它们在旧代码中与普通单共用板面计数，但视频单的分享/广告合规性未经本次验证。

【旧行为】居民订单里程碑：当日完成数达到 `c_orderRwd.$targetNum` 的档位门槛且该档不在 `recvIds` 中时可领奖，调用 `gs.orderFlower.recvOrderRwd`，`target=1..4` 对应客户端门槛阵列索引；旧代码注释与仿真回退值称门槛为 `[15,30,45,60]`（`work/order-constants.mjs`、`work/order-milestone.mjs`、`work/order-config.mjs`、`work/benefit-sim-config.mjs`）。门槛必须以配置为准，不以回退常数代替。

## 2 自动化范围与非目标

- 范围内：读取居民订单与视频单状态；在显式开启且通过风控前置时选择并提交交花单；按明确策略领取视频单奖励（需另过广告/分享合规验收）；读取当日完成数与里程碑；进入居民订单面板；领取里程碑；失败冷却、补位等待、本地防重账本与状态投影。
- 非目标：组队/队伍订单、培育订单、纯数值模拟器、外挂式多开或抢单；不包含任何绕过广告校验、伪造分享令牌、修改客户端内存或直接重放加密流量的做法。
- 本文不覆盖丝绸/建材、顾客订单、花园宫殿订单本身；只在排序、共享计数器与停止点处记录依赖。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| R-01 | 新实现中一切真实写动作（提交、视频奖励领取、里程碑领取、进入面板若触发服务端状态变更）默认关闭；没有旧代码默认值＋旧实机证据两条依据时不得默认开启 | 必须 | 任务规则；`work/automation-settings-defaults.mjs` 仅可证明旧默认值，不能证明实机安全 |
| R-02 | 提交前必须取得同一权威库存与订单快照；库存、活跃花艺状态或订单归属未知时跳过，不得猜测或先提交后补账 | 必须 | `work/order-actions.mjs`、`work/automation-order-authority.mjs`、`work/order-milestone.mjs` 的未知即跳过口径 |
| R-03 | 旧代码把视频单归入居民订单动作，但 `gs.usr.share` 可绕过广告校验的说法只是旧注释；新实现不得直接继承“直接调用即可领奖” | 不得 | `work/order-constants.mjs`、`work/order-actions.mjs`；属【新实现不得直接继承】，见第 9 节 |
| R-04 | 每日居民订单目标默认 `200`，可配范围 `0..1000`，`0` 表示关闭；达到目标只停交花单，不据此停领视频奖励 | 必须 | `work/order-constants.mjs`、`work/automation-settings-defaults.mjs`、`work/automation-settings-readers.mjs`、`work/order-actions.mjs` |
| R-05 | 目标计数口径默认取居民订单板总完成数；`RESIDENT_ORDER_DAILY_TARGET_SCOPE=ordinary` 时只按普通单口径。新实现必须固定口径并可见，不得混用两套计数 | 必须 | `work/order-constants.mjs`、`work/order-actions.mjs`；口径细节见第 9 节【待实机确认】 |
| R-06 | 视频单每轮默认最多 `3` 单，环境变量可改但上限被截到 `5`；普通交花单每轮步数旧默认上限 `20`，不得无限循环 | 必须 | `work/order-constants.mjs`、`work/automation-settings-readers.mjs`、`work/ordinary-resident-order-line.mjs` |
| R-07 | 旧动作顺序是：领取可领视频单 → 若未达日目标再处理丝绸/建材与普通交花单；新实现可调整顺序，但必须稳定、可审计且保留视频单不占交花目标的语义 | 建议 | `work/order-actions.mjs`；顺序属【旧行为】 |
| R-08 | 订单板特价单停止点旧常量为完成数 `49/99`（由 `[50,100]` 触发点减一）；任何会推进订单板计数的交花单和视频单都不得盲目跨过停止点 | 必须 | `work/order-constants.mjs`、`work/resident-board.mjs`；触发后的队伍订单处理不属本文，实际服务端边界【待实机确认】 |
| R-09 | 刚提交成功的居民订单在服务端 `cdTime` 未到前视为补位中，不得对同一 `boxId` 重复提交；`cdTime` 由订单数据给出，不得写死补位秒数 | 必须 | `work/resident-order.mjs`、`work/ordinary-resident-order-line.mjs` |
| R-10 | 领取里程碑前必须进入居民订单面板并拿到同步后的 `cntMap` 与 `recvIds`；进入失败时本轮不得尝试领取 | 必须 | `work/order-milestone-line.mjs`；旧注释称未进入即领会给该档施加 10 分钟服务端冷却，需实机复核 |
| R-11 | 里程碑计数未知、配置门槛缺失、门槛非正或服务器未确认可领时必须跳过并保持待核实；不得用旧日缓存或本地猜测的计数否定今天 | 必须 | `work/order-milestone.mjs`、`work/order-milestone-line.mjs` |
| R-12 | 里程碑每轮最多尝试 `4` 个档位（环境变量可下调、不可超过 `4`）；同一档失败后进入 `10` 分钟本地冷却，同轮每档至多一次 | 必须 | `work/order-constants.mjs`、`work/automation-settings-defaults.mjs`、`work/order-milestone-line.mjs` |
| R-13 | 里程碑发奖是写动作：请求前必须持久化 pending，只有服务端成功或权威状态确认已领才记为已领；写账失败不得发请求 | 必须 | `work/order-milestone-ledger.mjs`、`work/order-milestone-line.mjs` |
| R-14 | 新实现不具备单一写入者保证时，不得与人工或另一实例并发提交同一订单/领取同一档位；发现外部变更应冻结本轮并刷新 | 必须 | `work/automation-order-authority.mjs` 的旧前检思路仅部分覆盖并发；属【新实现要求】，并发模型【待实机确认】 |
| R-15 | 所有奖励数值、消耗数值与库存变化以服务端同步为最终事实；本地投影只作展示/防重提示，不得累计成“必然到账” | 必须 | `work/resident-order.mjs`、`work/order-milestone-line.mjs`、`work/order-status-log.mjs` |

## 4 协议与数据

| 对象 | 旧接口/字段 | 可见用途 | 核实程度 |
| --- | --- | --- | --- |
| 普通交花 | `gs.orderFlower.finishOrder`；`orderFlowerTot.orderFlower.orderMap[boxId]` | 订单需求、NPC、视频标记、时间与补位字段 | 接口名已核实；请求参数形态未逐字段核对，见第 9 节 |
| 面板进入/刷新 | `gs.orderFlower.enter`（由旧 `refreshSpecialOrders` 封装发起） | 触发 `cntMap[105/109/116]`、`recvIds` 等下发 | 接口名与调用点见 `work/garden-special-order-refresh.mjs`、`work/order-milestone-line.mjs` |
| 视频奖励 | `gs.usr.share { shareId, ext }`；普通单 `shareId=5`、`ext={opType:1,id:boxId}` | 领取订单视频奖励 | 旧行为；合规性【待实机确认】 |
| 里程碑领取 | `gs.orderFlower.recvOrderRwd { target }`，`target=1..4` | 领取对应门槛档位 | 接口与参数见 `work/order-constants.mjs`、`work/order-milestone-line.mjs` |
| 里程碑配置 | `c_orderRwd` 全局行 `$targetNum` | 各档完成数门槛 | `work/order-config.mjs`；线上版本取值【待实机确认】 |
| 计数与领取状态 | `cntMap[105]` 普通、`cntMap[109]` 丝绸、`cntMap[116]` 建材；`orderFlowerTot.orderFlower.recvIds` | 里程碑与订单板进度 | `work/order-constants.mjs`、`work/resident-board.mjs` |
| 备用统计 | `statisticsTot.statisticsMap[today].orderFlowerFinishNum/orderSatinFinishNum/orderDecorateFinishNum` | 仅弹窗计数缺失时回退，不得用订单 `finishCnt` 自增替代 | `work/resident-board.mjs`、`work/order-shared.mjs` |

【旧行为】里程碑当日完成数按客户端真实映射：`cntMap[105].tdyCnt + max(cntMap[109].tdyCnt - 1, 0) + max(cntMap[116].tdyCnt - 1, 0)`；普通档不减，丝绸与建材各减一后下限为零（`work/order-constants.mjs`、`work/resident-board.mjs`）。该式为何要减一依赖旧客户端实现，未在真机逐项复核。

## 5 默认值、开关、依赖与排序

| 项 | 旧默认/上限 | 开关或依据 | 新实现默认 |
| --- | --- | --- | --- |
| 普通居民自动提交 | `false` | `DEFAULT_PROFILE_SETTINGS.autoSubmitOrdinaryResidentOrdersForLevelUp`；运行开关 `AUTO_SUBMIT_ORDINARY_RESIDENT_ORDERS=0` 或旧总开关 `AUTO_SUBMIT_SPECIAL_ORDERS=0` 强制关闭（`work/automation-settings-defaults.mjs`、`work/automation-settings-readers.mjs`） | 关闭 |
| 视频单领取 | 旧默认随自动处理开启，单轮 `3`、上限 `5` | `options.autoSubmitEnabled !== false`；`VIDEO_ORDER_MAX_PER_CYCLE`（`work/order-actions.mjs`、`work/automation-settings-readers.mjs`） | 关闭，待广告/分享合规实机验收 |
| 每日居民订单目标 | `200`，范围 `0..1000`，`0` 关闭 | `RESIDENT_ORDER_DAILY_TARGET`、`RESIDENT_ORDER_DAILY_TARGET_SCOPE=ordinary`（`work/order-constants.mjs`、`work/automation-settings-readers.mjs`） | 保留安全上限值作策略配置，但提交总开关关闭 |
| 普通交花每轮步数 | `20` | `ORDINARY_RESIDENT_ORDER_MAX_STEPS_PER_CYCLE`，至少 1（`work/ordinary-resident-order-line.mjs`） | 建议保留有限步数，不照搬旧执行循环 |
| 里程碑自动领取 | 旧默认开启，`AUTO_ORDER_MILESTONE=0` 关闭 | `work/order-milestone-line.mjs` | 关闭；无本轮实机证据 |
| 里程碑每轮最多动作 | `4`，可在 `1..4` 内下调 | `ORDER_MILESTONE_MAX_ACTIONS_PER_CYCLE`（`work/automation-settings-defaults.mjs`、`work/automation-settings-readers.mjs`） | 开启后不超过 4 |
| 里程碑失败冷却 | 每档 `10` 分钟 | `ORDER_MILESTONE_FAILURE_COOLDOWN_MS`（`work/automation-settings-defaults.mjs`） | 不得缩短 |
| 里程碑门槛 | 配置值；旧注释/仿真为 `15/30/45/60` | `c_orderRwd.$targetNum`（`work/order-constants.mjs`、`work/order-config.mjs`） | 只读配置，不写死 |

依赖关系：面板进入/刷新 → 订单与计数可用 → 读取库存与日目标 → 生成候选计划 → 写动作前权威前检/台账 → 提交 → 服务端同步 → 重算状态。旧代码同轮每单成功后刷新状态再算下一动作；里程碑领奖是动态循环，每领一档后按回包重算剩余可领档（`work/order-milestone-line.mjs`）。

## 6 失败、恢复、幂等

- **未知状态**：计数缺失、配置缺失、库存未知、同步超时都不产生写动作。旧里程碑在“进入失败”时直接返回而不领取，避免服务端冷却惩罚；新实现必须保留这一保守行为。
- **补位等待**：提交成功后旧代码按回包补位时间在本地占位，`cdTime` 未到前同一订单位不再作为候选；恢复后以重新进入/刷新得到的真实订单替换占位（`work/resident-order.mjs`、`work/order-actions.mjs`）。占位不是已到账证明。
- **里程碑失败**：单档失败记入每档冷却 `10` 分钟；其他档不受累。旧账本在进行中请求前落盘 pending，完成后与服务器 `recvIds` 对账；跨日切换时不得把昨日领取记录套到今日（`work/order-milestone-ledger.mjs`、`work/order-milestone-line.mjs`）。
- **幂等键**：里程碑用“服务器日 + target + 账号”；普通订单用“账号 + boxId/订单指纹 + 服务端 cTime/补位状态”；视频奖励另行考虑 shareId 的每日次数（旧注释称 `c_share.limit=5`，【待实机确认】）。
- **响应丢失**：不得因超时立即重试写请求；先冻结该键并刷新权威状态，确认未成功且不在冷却后才允许重新计划。会话过期、体验守卫等错误按旧分类上抛并停止本轮（`work/ordinary-resident-order-line.mjs`、`work/order-milestone-line.mjs`）。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- **领域模型（纯 C#）**：`ResidentOrderSnapshot`（订单项、需求花材、视频标记、补位时间）、`ResidentBoardCounts`、`OrderMilestoneConfig`、`MilestoneProgress`、`ResidentOrderJournal`。只存强类型数据，不引用游戏脚本、JS 运行时或 UI。
- **策略（纯函数）**：完成数归一、日目标判定、停止点余量判定、普通单/视频单候选排序、里程碑可领档位计算。输入时间与配置显式注入，禁止读系统时钟或隐式全局环境。
- **计划与闸门**：`ResidentOrderPlanner` 输出“不动作/原因/待执行动作”；预检由统一写门禁负责账号互斥、开关、库存版本与幂等键。旧 `automation-order-authority` 等只能作协议线索，不照搬为 C# 架构依据。
- **协议适配（可替换）**：抽象网关方法对应进入面板、提交、领取里程碑、领取视频奖励；真实游戏适配器未验证前仅存在 Fake/回放适配器，默认关闭真实写。
- **持久化与恢复**：独立的里程碑/订单日志存储，事务写 pending 后再发请求，响应和刷新按账号、服务器日、订单指纹对账。日志损坏或不可写时 fail-closed。
- **投影/诊断**：产出状态文档所需计数来源、日目标余量、冷却、待核实项；与写路径共用纯策略，避免显示口径与执行口径分叉。

## 8 验收要求

| 编号 | 可执行验收条件 | 依据 |
| --- | --- | --- |
| A-01 | 新配置为空/默认时，Fake 适配器收到 0 个提交、0 个视频领取、0 个里程碑领取；只允许只读查询 | R-01 |
| A-02 | 注入目标 `200`：完成计数 `199` 时普通交花候选仍产生、`200` 时交花候选清空；目标 `0` 时上限关闭 | R-04、`work/order-constants.mjs` |
| A-03 | 同一快照同时存在普通单、丝绸、建材、3 个视频单：视频候选至多 3 个；环境配置请求 9 个时仍截为 5；普通/丝绸/建材仍各受自身规则约束 | R-06、R-07 |
| A-04 | 日目标已达但存在可领视频单：旧语义下仅视频候选可产生，交花候选为 0 | R-04、R-07 |
| A-05 | 订单板计数为 `49` 或 `99` 且下一单会推进板计数：规划器必须拒绝跨点并输出原因；`48` 时允许的单按旧停止点规则放行 | R-08 |
| A-06 | 刚提交 `boxId=X`、`cdTime=now+30s`：`now+29s` 的候选不含 X，`now+30s` 后也需等到刷新替换占位才可重新出现；不同 `boxId` 不受累 | R-09 |
| A-07 | 里程碑计数不足、门槛缺失/为 0、`recvIds` 已含该档、计数未知四类输入分别返回不可领且原因可区分；不得抛异常后继续发请求 | R-10、R-11 |
| A-08 | 同一轮 4 档均“可领”且服务器均成功：最多发起 4 次；第 1 档失败时该档 10 分钟内不再尝试，但其余档仍可各尝试一次（旧动态循环语义） | R-12、`work/order-milestone-line.mjs` |
| A-09 | 注入进入面板失败：本轮里程碑领取请求数为 0；注入 pending 写盘失败：请求数同样为 0 | R-10、R-13 |
| A-10 | 响应超时后再次运行：在刷新确认前同一幂等键不产生第二次写；刷新显示未成功且冷却未到时也不重试；跨服务器日不会沿用前日 pending 阻断新日档位 | R-13、第 6 节 |
| A-11 | 配置门槛改为非默认值时，可领判定随配置变化而不依赖写死的 15/30/45/60 | R-11 |
| A-12 | 日志不得出现 Cookie、token、账号 ID、昵称、真实 boxId 隐私映射；测试夹具全用占位符 | 任务隐私要求 |

## 8.2 提交尝试持久化链（round354）

- `MyGardenWorld.Rules/ResidentOrders/ResidentOrderSubmitAttemptRules`（Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；每 (dayKey, boxId, orderId) 至多一次尝试，拒绝/未知锁定不重交当日订单实例，补位后新 orderId 可再尝试；严格递增 ID、dayKey/orderId 非空、boxId>0、sent>=0；上限 500（达上限时 Reserve 失败关闭拒绝，不截断丢弃既有锁））+ `ResidentOrderSubmitAttemptCodec`（严格 v1 JSON，7 字段）+ `MyGardenWorld.Game/ResidentOrders/ResidentOrderSubmitAttemptFileStore`（原子写/ExclusiveLease，错误 resident-order-submit-attempt-file-lock-busy/unavailable）+ `ResidentOrderSubmitAttemptCoordinator`（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `ResidentOrderSubmitAttemptHostComposition`（仅配置与存储单例）。17 新测试；完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1505 通过/0 失败。满足 R-13/R-02 提交写前耐久意图；确认只接受调用方声明的权威订单板证据。仍不发送。

## 8.1 已落地纯规则（round333）

- `MyGardenWorld.Rules/ResidentOrders/ResidentOrderMilestoneRules.cs`：里程碑资格纯规则（R-10/R-11/R-12）：完成数按客户端映射 `cntMap[105] + max(cntMap[109]-1, 0) + max(cntMap[116]-1, 0)`；门槛仅取注入配置，`target=1..4`；未进入面板、计数未知、配置缺失/无效、已在 `recvIds`、未达门槛、单档 10 分钟失败冷却均阻断；每轮至多 4 次尝试并按剩余名额截断。
- `MyGardenWorld.Rules/ResidentOrders/ResidentOrderBoardRules.cs`：日目标与订单板停止点纯门（R-04/R-08）：日目标默认 200、范围 0..1000（0 关闭），达标只停普通交花单；订单板计数 49/99 为停止点，推进动作阻断。
- `MyGardenWorld.Rules/ResidentOrders/ResidentOrderRefillRules.cs`：补位 `cdTime` 候选门（R-09）：`cdTime` 仅取订单数据、不写死补位秒数；`cdTime` 未到或未知均排除该 `boxId`，重复/非正 `boxId` 阻断整批。仅资格判定，不发送。
- `MyGardenWorld.Rules/ResidentOrders/ResidentMilestoneAttemptRules.cs` + `ResidentMilestoneAttemptCodec.cs`：里程碑发奖尝试账本（R-13，round340 增强）：条目带 `dayKey`/`sentUnixMs`/拒绝分类；预留→pending→确认/拒绝四阶段（回包成功只进 pending，拒绝带 AlreadyReceived/PanelNotEntered/Unknown 分类），同一 `(dayKey, target)` 至多一个非拒绝尝试、拒绝不占每轮上限、上限 500 条（达上限时 Reserve 失败关闭拒绝，不截断丢弃既有锁），严格 v1 JSON 编解码。
- `MyGardenWorld.Game/ResidentOrders/ResidentMilestoneAttemptFileStore.cs` + `ResidentMilestoneAttemptCoordinator.cs`：原子文件存储（租约化）与写意图优先协调器（租约忙/状态无效均 Unavailable，不写）。
- `MyGardenWorld.Host/ResidentMilestoneAttemptHostComposition.cs`：仅注册配置与存储单例，不注册 IStrategy/执行器/传输/发送；不发送。

## 9 未验证与待确认

- **【待实机确认】视频奖励合规性与服务端校验**：旧注释称 PC 端广告失败、`gs.usr.share` 可直接提交且不校验 `ext.token`（`work/order-constants.mjs`）。这是明显绕过激励广告的风险点，新实现不得直接继承；必须确认官方客户端正常领奖链路与授权边界，未确认前永久关闭。
- **【待实机确认】各接口请求/响应字段**：`finishOrder` 的具体参数、订单 `orderMap` 视频标识/奖励字段的线上形态、`recvOrderRwd` 回包与 `recvIds` 更新时机仅经旧源码间接核对，仍需抓包/官方客户端断点核实。
- **【待实机确认】日目标计数口径**：旧注释一面称按居民订单板总数（普通＋丝绸＋建材），一面实现计数公式对丝绸/建材各减一，视频单是否计入板总数、目标与实际板完成数是否一致存在歧义；不得据此以为已达目标。
- **【待实机确认】停止点与队伍订单耦合**：`49/99` 与 `[50,100]` 是旧客户端常量，服务端是否硬性限制、跨过后是否浪费机会、是否需“双倍金币剩余超过 3 分钟”才能跨过，均属旧代码/实测声称，需实机复核；组队订单本身不在本文实现范围。
- **【待实机确认】里程碑门槛与当天重开**：`[15,30,45,60]` 是旧代码默认/回退，541.0.24 的线上 `c_orderRwd.$targetNum` 必须读取确认；服务端日切时区、`recvIds` 重置规则与未进入面板就领会否冷却 10 分钟需验证。
- **【待实机确认】里程碑自动领取的旧实机证据**：旧代码默认开启不构成新实现默认开启的依据；本次未读取到针对该动作的旧实机验收记录，新实现默认关闭。
- **【待实机确认】普通单失败冷却数值与响应丢失语义**：本次只确认了里程碑 10 分钟与视频奖励 5 分钟冷却；普通单服务端拒绝后的具体冷却、旧代码如何记账需继续核对 `work/ordinary-resident-order-line.mjs` 全文与旧账本测试. 
- **【待实机确认】并发与幂等**：账号被人工登录顶号、玩家同时手点订单、另一自动化实例并发时的服务端行为未知；新实现以单一写入者和写前刷新为准，不能把旧本地占位当作并发锁。
- 未纳入本文：组队订单、培育订单的实现细节，以及旧 `docs/guides`、`docs/specs`、`*.test.mjs` 中与本结论冲突的二手描述。
