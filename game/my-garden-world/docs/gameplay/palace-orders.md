# 花园宫殿订单与相关主线任务：玩法要求与限制

> 研究基线：旧仓库只读提交 `7766d68`（main），旧代码核对版本 541.0.24。本文覆盖花园宫殿订单（旧源码称“宫廷订单”，kind=`palace`）及与之相关的主线任务状态/领取（`work/main-task-state.mjs`）。不实现代码、不连接真实游戏、不运行旧程序。旧 specs/guides/tests 仅作线索，结论以旧源码为准，不足列第 9 节。

## 1 玩法是什么

【旧行为】花园宫殿订单在旧源码中的文案是“宫廷订单”：玩家交一种指定花朵，数量满足即可提交，每日可完成次数有限；订单状态在 `orderPalaceTot.orderPalace`（兼容多个同步路径），通过 `gs.orderPalace.enter` 进入/刷新，`gs.orderPalace.finishOrder` 提交，另有 `gs.orderPalace.refreshOrder` 接口常量（`work/palace-order.mjs`、`work/garden-palace-order-line.mjs`、`work/order-constants.mjs`）。

【旧行为】旧代码的默认策略是“不等双倍金币，凑齐花就交”，因为宫殿订单每天次数固定，等待窗口可能作废；设置 `PALACE_ORDER_REQUIRE_DOUBLE_GOLD=1` 才恢复“只在双倍金币剩余至少 1 分钟且库存足够时提交”（`work/palace-order.mjs`、`work/garden-palace-order-line.mjs`、`work/order-constants.mjs`）。这属于旧行为，不是新实现默认开启的依据。

【旧行为】主线任务读取 `taskTot/main` 等多条同步路径，当前任务配置来自主线任务配置表；当任务类型为居民订单主线（旧常量 `1009`、`3006`）或升级主线（类型 `2`）时，旧代码输出进度/可提交标记，并影响普通居民订单是否可用于推进主线。主线奖励领取接口为 `gs.taskMain.recv`（`work/main-task-state.mjs`、`work/garden-palace-order-line.mjs`、`work/order-actions.mjs`）。

## 2 自动化范围与非目标

- 范围内：宫殿订单读取/状态判定、进入刷新、库存预留、在显式开关下提交、成功/失败/缺货后的投影与账本；主线任务状态读取、居民订单主线进度约束、在显式开关下领取成熟主线奖励（`gs.taskMain.recv`）。
- 非目标：把旧“宫廷”名称不经验证直接当官方术语；不实现与订单无关的升级主线（类型 2）的自动推进/领奖，只在状态投影中标注其与订单门控的关系；不涵盖队伍订单、培育订单；不尝试绕过每日次数、双倍金币窗口或体验限制。
- 宫殿订单与主线领取都是不可撤销的消耗/写动作，新实现默认关闭；只读状态与计划不受影响。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| P-01 | 新实现中宫殿订单自动提交默认关闭；`enter`/`refreshOrder` 是否产生服务端计数或时间窗口副作用未经核实前，自动刷新也只允许作为显式开启流程的一部分 | 必须 | 任务规则；旧 `autoSubmitPalaceOrders` 无账号默认开关而直接按策略执行（`work/garden-palace-order-line.mjs`），仅证明旧行为 |
| P-02 | 提交前必须刷新/进入宫殿订单并取得权威订单状态；订单不存在、订单字段不完整、需求数量非正、库存未知或不足时不得提交 | 必须 | `work/palace-order.mjs`、`work/garden-palace-order-line.mjs` |
| P-03 | 旧实现对多条未完成订单仅选第一条未完成（无未完成则取首条）评估；新实现必须固定“每日可完成订单”的选取规则并在状态中暴露订单标识/来源，不得混合多条订单的库存需求 | 必须 | `work/palace-order.mjs` 的 `unfinishedEntries[0] || entries[0]`、【旧行为】 |
| P-04 | 新实现必须把尚未完成的宫殿订单需求视为其他消费的预留库存，计算可自由使用的花材时先扣除该保留量；预留与提交动作必须在同一库存版本下原子结算，避免普通/特殊/顾客订单花掉已被预定的花朵 | 必须 | 旧 `work/palace-order.mjs`/`work/garden-state-palace.mjs` 的预留库存思路（具体调用链见第 9 节）；【新实现要求】 |
| P-05 | 默认不要求双倍金币窗口（旧默认忽略）；若显式配置要求双倍金币，必须同时满足“双倍金币激活且剩余不少于 `60s`”与库存足够才可提交，窗口不足时只观察不提交 | 必须 | `work/palace-order.mjs`、`work/garden-palace-order-line.mjs`、`work/order-constants.mjs`；60s 为旧最小剩余常量 |
| P-06 | 宫殿订单按日限量，不能假设多轮可无限补交；在无权威剩余次数/每日上限字段时不得根据本地计数推断仍可提交 | 必须 | `work/garden-palace-order-line.mjs` 旧注释“按日限量”；具体字段未核实 |
| P-07 | 提交请求成功回包/权威同步到达前，不得本地扣减花材或标记订单完成；旧代码在成功后合并同步、应用本地差值并置 `isFinish`，新实现只把服务端结果作为最终事实 | 必须 | `work/garden-palace-order-line.mjs` 的成功分支、`work/palace-order.mjs` |
| P-08 | 若服务端返回物品不足，必须记录缺货并刷新库存/订单，不得连续重试同一提交；缺货后仅在新同步显示库存回升或订单变化时再评估 | 必须 | `work/garden-palace-order-line.mjs` 的 `parseItemShortageError` 与缺口回填、`work/garden-item-utils.mjs` |
| P-09 | 会话过期、WS 超时、体验守卫错误必须中止本轮并上抛结构化错误；体验动作拦截必须停止后续写，不得换入口或重试绕过 | 必须 | `work/garden-palace-order-line.mjs` 错误分支、`work/automation-errors.mjs` 旧分类 |
| P-10 | 宫殿订单读取与主线任务读取都必须允许多来源兼容时先验证来源唯一性；来源冲突或配置缺失时标记未知并禁止动作，不得用别名拼出一个看似完整的订单/任务 | 必须 | `work/palace-order.mjs` 多路径收集、`work/main-task-state.mjs` 多路径合并；冲突策略为【新实现要求】 |
| P-11 | 主线任务仅在“未领取、目标值大于 0、当前进度不少于目标值”时可领；配置缺失、任务 ID 无法识别或进度未知时不得领取 | 必须 | `work/main-task-state.mjs` 的 `canReceive` 与配置缺失分支 |
| P-12 | 只有显式允许且经实机确认的主线类型可自动领取；旧升级主线类型 `2` 不属本文自动化范围，居民订单主线类型 `1009/3006` 只能作为普通居民订单选择的条件，不能凭此放宽订单库存/冷却/日常目标约束 | 必须 | `work/main-task-state.mjs`、`work/order-actions.mjs`、`work/ordinary-resident-order-line.mjs` |
| P-13 | 主线奖励领取每轮步数旧默认上限 `10`，环境变量可改但至少为 1；新实现必须有有限步数与幂等账本，按任务 ID 记录 pending/已领，日志不可写时不得请求 | 必须 | `work/garden-palace-order-line.mjs` 的 `MAIN_TASK_MAX_SUBMIT_PER_CYCLE` 默认值；账本为【新实现要求】 |
| P-14 | 新实现不得继承“只有第 1 条未完成订单可见即可忽略后续订单预留”的简化；任何多条未完成订单的库存预留必须逐条累加所需花材后再计算可用量 | 不得 | `work/palace-order.mjs` 仅取首条未完成的【旧行为】；属明确的库存风险，【待实机确认】线上是否会出现多条未完成 |
| P-15 | 所有写入需单一写入者/统一订单写闸门；与玩家手动提交、其它订单自动提交共享库存和每日次数时，检测外部变化即冻结并刷新，不并行抢跑 | 必须 | 新实现要求；旧代码无跨模块并发证明 |

## 4 协议与数据

| 对象 | 旧接口/字段 | 用途与核实程度 |
| --- | --- | --- |
| 进入/刷新宫殿 | `gs.orderPalace.enter`（无参旧调用） | 提交前拉取最新订单；回包合并进同步态 |
| 提交宫殿订单 | `gs.orderPalace.finishOrder` | 写动作；动作参数由 `getAutoSubmitPalaceOrderActions` 生成，本次未核对完整字段，【待协议样本】 |
| 刷新订单 | `gs.orderPalace.refreshOrder` | 仅见于接口常量表，旧提交线未调用；是否可主动刷新/消耗次数待核实 |
| 宫殿订单数据 | `orderPalaceTot.orderPalace`（兼容 `orderPalace` 等别名） | 订单清单、花朵需求、数量、完成标记；详见 `work/palace-order.mjs` 收集逻辑 |
| 订单候选字段 | 花朵标识可来自 `flowerId/flwId/...`，数量可来自 `num/need/...`，完成可来自 `isFinish/finished/...` | 旧解析器兼容多别名；新实现必须用核实后的规范字段并拒绝歧义（`work/palace-order.mjs`） |
| 库存 | 同步态背包中该花材数量 | 需求满足判定；宫殿订单预留需从可用库存中扣除（`work/palace-order.mjs`、`work/garden-state-palace.mjs`） |
| 双倍金币门控 | `customerDoubleGoldGate` 复用、`PALACE_DOUBLE_GOLD_MIN_REMAINING_MS=60_000` | 仅显式要求双倍时强制；旧默认不强制（`work/palace-order.mjs`、`work/order-shared.mjs`） |
| 主线任务状态 | `taskTot/main`、`taskTot/task`、`taskTot/mainTask`、`taskCtrl_main`、`mainTaskTot/...` 等别名；`curTaskId/taskId/...` | `work/main-task-state.mjs` 多路径读取，具体线上形态【待实机确认】 |
| 主线任务配置 | 主线任务配置表，任务项含 `value`（目标）与 `type`；`recvMap` 记录已领 | 静态配置由 `loadMainTaskConfig` 解码；具体配置文件格式/表名以 `work/main-task-state.mjs` 为准 |
| 主线领取 | `gs.taskMain.recv {}` | 仅有 `canReceive=true` 时调用；`work/main-task-state.mjs`、`work/garden-palace-order-line.mjs` |
| 主线任务类型常量 | 居民订单主线 `1009`、`3006`；升级主线 `2` | `work/main-task-state.mjs`；是否还有其它居民订单相关类型【待实机确认】 |

## 5 默认值、开关、依赖与排序

| 项 | 旧默认/数值 | 依据 | 新实现默认 |
| --- | --- | --- | --- |
| 宫殿订单自动提交 | 旧调用链进入后即按“凑齐就交”执行，无账号开关默认值可作新依据 | `work/garden-palace-order-line.mjs` | 关闭 |
| 是否等待双倍金币 | 旧默认忽略（`ignoreDoubleGold=true`）；`PALACE_ORDER_REQUIRE_DOUBLE_GOLD=1` 恢复等待 | `work/palace-order.mjs`、`work/garden-palace-order-line.mjs` | 不提交；开启后建议默认不等待（仅当显式配置要求时按 60s 门控），须实机确认 |
| 双倍金币最小剩余 | `60 × 1000 ms` | `work/order-constants.mjs` | 仅在显式启用等待策略时生效 |
| 主线任务自动领取 | 旧 `AUTO_SUBMIT_MAIN_TASKS === "0"` 时禁用（缺省进入执行） | `work/garden-palace-order-line.mjs` | 关闭；需实机确认后再开启 |
| 主线每轮最多领取 | `MAIN_TASK_MAX_SUBMIT_PER_CYCLE` 默认 `10`，最小 1 | `work/garden-palace-order-line.mjs` | 开启后仍受统一写闸门与有限步数限制 |
| 提交前刷新 | 旧先 `gs.orderPalace.enter` 再评估 | `work/garden-palace-order-line.mjs`、`work/palace-order.mjs` | 保留先刷新再决策，但刷新本身默认不自动触发 |
| 主线居民订单门槛 | 任务类型 `1009/3006`，未领取、目标正、当前进度未达目标时可推进普通居民订单 | `work/main-task-state.mjs`、`work/order-actions.mjs` | 只作为普通订单候选的额外约束，不放宽任何库存/冷却/目标限制 |

依赖排序：开启宫殿流程 → `enter` 刷新 → 解析唯一订单/来源 → 读取库存并扣除其它订单占用与宫殿预留 → 体验/会话/时间门控 → （如启用）双倍金币门控 → 生成一个提交计划 → 幂等账本预占 → `finishOrder` → 合并回包、应用成功结果、刷新状态。主线领取独立：读取权威任务状态与配置 → 判定 `canReceive` → 幂等预占 → `gs.taskMain.recv` → 刷新已领标记与居民订单主线门槛。

## 6 失败、恢复、幂等

- **进入/刷新失败**：本轮不得尝试提交宫殿订单，状态标记未知并保留上次只读快照但标注过期；不得用旧库存直接提交。
- **提交失败**：物品不足时记录缺货、刷新库存与订单（旧实现会把本地对应物品计数置 0 并加入失败动作），不计成功；体验拦截/会话过期/超时按第 3 节中止；其它单次失败只进入失败列表与原因展示，是否重试须走冷却，禁止紧循环重试。
- **主线失败/超时**：该任务保持未领取并记录失败原因；禁止立即重发 `gs.taskMain.recv`，先刷新确认 `recvMap`/进度和错误分类。若服务端已发奖但回包丢失，刷新后应看到已领，不得重复发请求或本地自行记为已领。
- **幂等键**：宫殿提交用“账号 + 订单种类 palace + 订单指纹（花朵/数量/订单标识/时间）+ 服务器日”；主线领取用“账号 + 服务器日/任务周期 + taskId”。旧源码未提供宫殿专用持久账本，这是新实现要求，也是与旧行为的关键差异。
- **恢复**：启动/重连后先读只读状态与未决账本，再决定是否进入；pending 超时只进入“待核实”而非自动重试。日切时清空仅属于昨日的短期门控；永久冷却/未决请求的清理须有服务端确认依据。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- **领域模型**：`PalaceOrderSnapshot`、`PalaceOrderEntry`、`PalaceOrderRequirement`、`PalaceOrderReservation`、`PalaceSubmissionPlan`、`PalaceActionJournal`；`MainTaskSnapshot`、`MainTaskConfig`、`MainTaskClaimPlan`、`MainTaskClaimJournal`。
- **纯策略**：`PalaceOrderSelector`（未完成优先/来源唯一性/订单指纹）、`PalaceReservationPolicy`（占用与可用库存）、`PalaceDoubleGoldPolicy`（可关闭的 60s 门控）、`MainTaskEligibilityPolicy`（只读 `canReceive` 与类型约束）、`ResidentOrderMainTaskGate`。禁止静态全局时钟/环境读取，时间、开关、配置作为参数。
- **写闸门与协议端口**：`PalaceOrderExecutor` 和 `MainTaskClaimExecutor` 统一经订单写闸门与幂等账本，只调用抽象端口；真实游戏适配未验证前无真实注册，只有 Fake/回放适配器。
- **库存预留服务（纯内存/可持久化）**：其它订单的可花库存视图由“库存快照 − 已完成/保留占用 − 宫殿预留 − 其他预留”计算，任何写成功或权威刷新后重算，不使用陈旧可变全局。
- **投影**：明确区分“订单可交但未开启”“等双倍”“缺货”“账本不可写”“主线待实机核实”等原因，供状态文档和 UI 读取。

## 8 验收要求

| 编号 | 可执行验收条件 | 依据 |
| --- | --- | --- |
| A-01 | 默认配置运行：宫殿 `enter`/`finishOrder`/`refreshOrder` 调用数＝0，`gs.taskMain.recv` 调用数＝0；只读状态可显示订单、需求、预留与关闭原因 | P-01、P-11 |
| A-02 | 显式开启后，快照有 1 条未完成订单且所需花材库存恰好等于需求 → 规划恰有 1 个 `finishOrder` 候选；库存少 1 → 无候选；库存未知/订单不完整 → 无候选并给原因 | P-02 |
| A-03 | 构造两条未完成宫殿订单，需求分别为花 A×2、花 B×3，库存 A=2、B=3：其它订单可花库存中 A、B 均被预留为 0；提交一条成功后仅扣减对应预留，另一条仍保留 | P-04、P-14 |
| A-04 | 旧默认策略且库存足：不要求双倍金币窗口即可成为候选；配置要求双倍后，窗口未激活、或激活但剩余 `59.999s` 时无提交候选，剩余 `60s` 且有库存时才有候选 | P-05 |
| A-05 | 缺货错误后本轮不重复提交同一订单；记录失败与原因；库存/订单刷新变化前不再生成该订单提交候选；刷新后库存回升可重新评估 | P-08 |
| A-06 | 注入会话过期、WS 超时、体验守卫错误 → 本轮抛结构化错误且后续无写请求；注入体验动作拦截 → 停止后续写，不换入口重试 | P-09 |
| A-07 | 同步快照含互相矛盾的重复宫殿订单来源 → 状态为未知/冲突，提交候选数＝0；主线任务别名路径给出不同 taskId 或不同进度时同样不领取 | P-10 |
| A-08 | 主线任务：`curValue=10,targetValue=10,received=false` → 恰有 1 个 `{taskId}` 的领取候选；`curValue=9`、`received=true`、`targetValue<=0`、任务配置缺失任一条件均无候选 | P-11 |
| A-09 | 主线任务类型 `2`（升级主线）不产生本文自动化领取动作；类型 `1009/3006` 且未领取未达目标时只影响普通居民订单候选约束，不产生宫殿订单或放宽普通订单限制 | P-12、P-15 |
| A-10 | 领取请求超时后刷新前同 `taskId` 不产生第二次请求；刷新显示 `recvMap[taskId]` 已置位时不再请求且标记已领；仍显示未领时在冷却/待核实状态中不自动重复发送 | P-13、第 6 节 |
| A-11 | 一轮存在超过 10 个可领主线任务：默认候选/执行不超过 10 个，环境配置值非法时回退默认 10，配置为 0 或负数也至少有下限保护 | P-13 |
| A-12 | 所有验收夹具用占位符，日志不含账号真实 ID、昵称、Cookie、token | 任务隐私要求 |

## 8.1 已落地（round348）

- `MyGardenWorld.Host/MainTaskRewardAttemptHostComposition.cs`：主线任务奖励尝试账本 Host 组合，仅注册配置与 `MainTaskRewardAttemptFileStore` 单例；不注册 IStrategy/执行器/传输/回执发送，不发送。

## 9 未验证与待确认

- **【待实机确认】名称与范围**：旧源码写“宫廷订单”，任务描述写“花园宫殿订单”；两者是否同一玩法、是否还存在独立宫殿/花园宫殿订单入口，需核对 541.0.24 官方客户端文本与协议。
- **【待实机确认】提交请求字段与回包**：`getAutoSubmitPalaceOrderActions` 生成的 `args` 字段、`gs.orderPalace.finishOrder` 回包结构、`enter/refreshOrder` 是否消耗次数或改变服务端可接单状态，本轮未读全，不得凭旧函数名臆测。
- **【待实机确认】每日次数与重复接单**：旧代码未给出宫殿订单每日上限/剩余次数具体字段，只称“按日限量”；同一 `finishOrder` 连续成功是否受服务端拒绝、提交后是否自动补位，均需实机验证。
- **【待实机确认】库存预留的实际覆盖范围**：旧 `palace-order.mjs`、`garden-state-palace.mjs` 存在预留库存思路，但其它订单是否都正确扣除、多条未完成订单是否会被遗漏（P-03/P-14 风险）、旧代码是否只取首条导致少算，需对照原函数与实机验证。
- **【待实机确认】默认不等双倍金币**：旧代码默认尽快交是性能/收益经验结论，并非绝对安全规则；新实现默认关闭提交。开启后是否采用等待双倍、等待是否会使订单在重置前作废，需 541.0.24 实机证据决定。
- **【待实机确认】主线任务类型与影响**：`RESIDENT_ORDER_MAIN_TASK_TYPES={1009,3006}`、`LEVEL_UP_MAIN_TASK_TYPE=2` 来自旧常量；其它任务类型是否也消耗/推进居民订单、主线任务是否有每日/时效窗口、是否有自动领取的旧实机通过记录，均未验证；主线任务多路径字段别名与线上真实字段待抓包确认。
- **【待实机确认】主线领取是否会与宫殿订单/其它任务共享次数或互斥**：旧代码未见说明，必须实机/官方协议确认后再启用自动领取。
- **【待实机确认】旧实机证据缺位**：本轮未读取旧实测记录，故新实现中宫殿提交、主线领取默认关闭；旧默认开启不构成默认开启依据。
- **未读全的部分**：`work/garden-state-palace.mjs` 全量、`work/palace-order.mjs` 的字段别名/多订单收集全量、`work/garden-palace-order-line.mjs` 主线领取循环后半段（仅看到步数默认值与入口）未逐行核对；本文只记录已确认接口/流程，其余列为待补。

## 当前实现进度（round146）

- 已落地仅纯Rules `MainTaskRewardEligibilityRules`：主任务奖励资格默认关闭，显式验证类型仅居民订单主线1009或3006，严禁升级类型2/未知/未验证；需正TaskId、配置与账本明确已知、明确未领、无pending、当前进度非负且达正目标。3新Rules测试；本轮重建完整实跑Rules555+Game155=710，0警告错误。
- 仅纯资格，无main任务/居民订单状态配置解析、真实类型/账本来源验证、耐久意图/冷却/到账或经验证据、无宫殿订单选择/预留/刷新/提交实现、无Game/Host策略或发送；候选非实机授权。

### round147 增补

- 纯 `MainTaskRewardRoundRules`主任务奖励轮预算：默认最多10次已启动含业务拒占额，Ready/Pending/InFlight/Unknown；Reserve置Pending、Mark仅Pending、Settle仅InFlight，Confirmed/拒清active留次数，Unknown保留阻所有推进；仅Ready显式Roll清空，坏态归一Empty。仅计数当前active，不跟踪逐TaskId已确认/已试历史。3新Rules测试；本轮重建完整实跑Rules558+Game155=713，0警告错误。无日预算/持久防重/真实账本证据/自动领奖或发送，非授权。

### round148 增补

- 纯 `MainTaskRewardAttemptRules`逐TaskId轮账本（ImmutableArray有序条目）：最多10条/至多1未决；同ID任何相位已记录不能同轮再Reserve，终态保留防重，仅唯一Pending可Mark/唯一InFlight可Settle，Unknown全阻，所有终态或空才显式Roll到Empty。3新Rules测试；本轮重建完整实跑Rules561+Game155=716，0警告错误。仅纯内存保守防重，无持久/真实时间轮/回执到账证据/自动冷却联动/Host发送，非授权。

### round149 增补

- 纯 `MainTaskRewardAttemptCodec` v1严格2外层version+entries，每项2字段taskId/phase；序列化仅有效有序唯一最多10条至多1未决账本，保持原排序。读分empty/invalid/schema/version/state（含重复乱序/多未决/超10/非法phase/ID），超long schema。3新Rules测试；本轮重建完整实跑Rules564+Game155=719，0警告错误。仅编解码，无FileStore锁恢复/真实轮回执证据/自动资格冷却/Host发送，非授权。

### round150 增补

- Game `MainTaskRewardAttemptFileStore`显式路径Read三态保留具体codec/IO错误不覆坏；Write严格Codec验证后CreateNew临时文件WriteThrough/无BOM/Flush(true)+Move，可选合作.lock租约互斥（Read/Write不自动取锁/不强制）。ImmutableArray账本State补结构Equals/GetHashCode，修复同内容重读不等。2新Game真实临时FS测试；本轮重建完整实跑Rules564+Game157=721，0警告错误。无协调器/回读核对/掉电保证/真实同步领奖证据/Host发送，非授权。

### round151 增补

- Game `MainTaskRewardAttemptCoordinator`四操作Reserve/MarkInFlight/Settle/Roll在可选合作.lock内Read→AttemptRules→必要Write→回读结构相等才Applied；Missing Empty/Invalid不覆、忙Unavailable、纯拒原态不写、空Roll幂等不建文件，IO/回读失败不宣称成功不重试。3新Game真实临时FS测试；本轮Game完整160实跑通过，Rules564未改未重跑（上轮通过）总724，0警告错误。仅本地显式账本协调，无真实轮账号/证据分类/冷却资格联动/Host领奖发送，非授权。

### round152 增补

- 纯 `PalaceOrderSubmissionEligibilityRules`默认关提交候选：需调用方显式进入/刷新权威态、完整订单字段、正ID/需求、非负库存足够、明确权威剩余每日次数>=1、无pending/冲突；双倍金币仅显式RequireDoubleGoldWindow才需明确Active且余量>=60000ms。3新Rules测试；本轮重建完整实跑Rules567+Game160=727，0警告错误。仅必要纯候选，无真实订单选择/预留原子或每日次数来源/缺货回执到账/耐久冷却/Host发送，非授权。

### round153 增补

- 纯 `PalaceOrderShortageRecoveryRules`：显式TryRecordShortage记正订单ID与非负当时库存；后续仅新鲜权威同步且无刷新/pending未完成时，订单变化或同订单库存严格更高才MayReevaluate true，相等更低未知阻。仅重新评估线索，不解析真实缺货、不重试提交、不授权；无持久/冷却/证据分类/Host发送。3新Rules测试；本轮重建完整实跑Rules570+Game160=730，0警告错误。

### round154 增补

- 纯 `PalaceOrderInventoryReservationRules`/PalaceInventoryReservation：TryReserve有效正订单需求版本且非负库存足够记快照量；IsIntact同订单/需求/版本且库存覆盖；AvailableForOtherUse无预留返库存，有预留仅有效同版本且库存足够返库存-预留否则未知null。3新Rules测试；本轮重建完整实跑Rules573+Game160=733，0警告错误。仅库存扣除界纯投影，无真实预留写/跨消费原子结算/版本重验释放/提交授权/Host发送。

### round155 增补

- 纯 `PalaceOrderSelectionRules`：验证整份明确候选（非空源键不透明、唯一正OrderId、正需求、Fields/Done/Daily无Unknown且完整），任一坏/未知/重复整表Unknown不跳过；固定从明确未完成且Daily=Yes中取最小OrderId，保留SourceKey供来源标识；无候选None。3新Rules测试；本轮重建完整实跑Rules576+Game160=736，0警告错误。仅确定性选取线索，不读真实同步/不认证来源/不预留提交/Host发送，非授权。
