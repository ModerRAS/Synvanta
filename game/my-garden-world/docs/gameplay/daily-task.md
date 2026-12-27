# 每日任务：玩法要求与限制

> 状态：部分实现（纯规则只读配置/扫描/单任务规划回证及 Synvanta 仅单任务游戏适配器/宿主 SQLite 临时库闭环已落地；未实现真实发送器、真实同步/回包、宝箱规划、自动 enter、独立耐久账本或实机验证，当前生产无真实写能力）。

> 只读研究基线：旧仓库 `main`（提交 `7766d68`），旧代码核对版本 `541.0.24`。核心证据是 `work/daily-task-config.mjs`、`work/daily-task-state-snapshot.mjs`、`work/daily-task-state.mjs`、`work/daily-task-line.mjs`、`work/daily-task-only-gate.mjs`、`work/automation-settings-normalize.mjs`、`work/automation-settings-defaults.mjs`。旧指南、旧测试及注释中的实测陈述只作交叉线索；本次未执行旧程序。

## 1 玩法是什么

- 每日任务是按游戏日刷新的活跃任务集合：玩家完成目标后领取单项任务奖励，累计活跃分达到档位再领取顶部活跃宝箱。达标是『可以领取』的资格，不代表奖励已经到账。

- 数据源是同步的 `taskTot.dly`：`taskMap`（每个任务的目标真值，如 `targetCnt`、可选 `taskId`/`status`）、`progress`（按任务 `type` 计数）、`recvMap`（已领标记）、`score`（活跃分）、`boxes`（已领宝箱索引）、`uTime`（刷新时间）。本地/登录包装路径由旧快照解析器兼容，新实现必须统一为已经验证的快照契约。

- 配置来自 `c_task_dly`：任务类型、目标、分值与奖励；`$boxes=[[score,giftId],...]` 为宝箱档位，`$refreshTime=[0]` 声明零点刷新。旧代码注释称任务奖励发放道具 `iid:17,count:score`，这是静态配置/客户端注释线索，不是本次到账实测。

## 2 自动化范围与非目标

【旧行为】`work/daily-task-line.mjs` 是普通轮，在开关未禁用时可能调用 `gs.taskDly.enter`、逐项 `gs.taskDly.recv {id}`、`gs.taskDly.recvBox {idx}` 并在每次领取后刷新同步再重算。`work/daily-task-only-gate.mjs` 是单独的单条受控首验路径，只领取已完成未领的普通任务，不进入、不领宝箱、不连续领。两者能力、限额与风险不同，不能把后者当成前者的完整实现。

【旧行为】普通轮：`AUTO_DAILY_TASKS==="0"` 才禁用；每轮动作预算从 `DAILY_TASK_MAX_ACTIONS_PER_CYCLE` 读取，默认 `12`，限制为至少 `1`；领取失败按动作冷却 `10` 分钟；列空或分数不足时不请求。

【新实现要求与非目标】先只读每日任务扫描与快照对账；新写能力默认关闭，未完成 Fake 验收和真实环境证据前不自动领任务/宝箱，不自动为了重算状态调用 `enter`。不接付费刷新、不领到未达标档位、不修改任务数据、不以领取奖励为名完成任何订单或种植动作。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| D-01 | 写白名单仅允许 `gs.taskDly.recv {id}` 与 `gs.taskDly.recvBox {idx}`；`enter` 属于探索/刷新写请求，首发默认不得自动调用。 | 不得 | `work/daily-task-config.mjs` `DAILY_TASK_IFACES`；`work/daily-task-line.mjs`；`work/daily-task-only-gate.mjs` 头注释 |
| D-02 | 每日任务资格必须同时满足 `canReceive===true`、`complete===true`、`received===false`、`known===true`。 | 必须 | `work/daily-task-state.mjs` 候选过滤；`work/daily-task-only-gate.mjs` |
| D-03 | 单条受控领取还须正整数 `id/type`、正数且有限的 `targetCnt`、实际进度不小于目标、数值分值和分值不小于 0、原始任务类型/ID 与摘要一致；`taskMap[taskId].status` 存在时必须为 `1`；`progress[type]` 实际数值足够；`recvMap` 以 `type` 或 `id` 均未标记；奖励为非空合法 `[itemId,count]` 列表。任一缺失/类型错/不等即跳过，不『修数』或试领。 | 必须 | `work/daily-task-only-gate.mjs` 计划构造 |
| D-04 | 只处理脚本记录中的『已完成未领』每日任务（旧客户端状态 `1`；`2` 进行中、`3` 已领）；达标但账本不完整不得请求。 | 不得 | `work/daily-task-only-gate.mjs` 状态注释与字段校验；`work/daily-task-state.mjs` |
| D-05 | 活跃分 `score` 缺失时只允许用已经领取的 `c_task_dly.score` 之和计算可信下限并在 UI 标注估算值；该下限不能证明未知高分档已经可领。 | 建议 | `work/daily-task-config.mjs` `estimateDailyTaskScore`；`work/daily-task-state.mjs` |
| D-06 | 【旧行为】普通轮每轮最多 `12` 个任务/宝箱动作，且整轮包含 `enter` 尝试但不把进入算入动作循环预算；单条受控闸门只领排序后的第一条。 | 必须 | `work/daily-task-line.mjs` `maxSteps`；`work/daily-task-only-gate.mjs` 头注释；`work/automation-settings-defaults.mjs` 中 `DAILY_TASK_FAILURE_COOLDOWN_MS=10*60*1000`、`DAILY_TASK_ENTER_RETRY_MS=5*60*1000` |
| D-07 | 领取动作必须按动作键（同一口径与参数）在轮内只尝试一次，并在失败冷却内不重发；普通轮冷却 `10` 分钟，进入尝试重试间隔 `5` 分钟，失败不得伪装成功。 | 必须 | `work/daily-task-line.mjs`；`work/automation-settings-defaults.mjs` |
| D-08 | 普通轮与单条 gate 的写预算、开关、状态账本不得混用：受控 gate 只有 `AUTO_ONLY=daily-task`、`ACTION=auto-loop`、`MAX_CYCLES=1` 的说明路径可用，且一次只能一条 recv；该开关是旧只读研究事实，不授权新程序运行。 | 必须 | `work/daily-task-only-gate.mjs` 头注释 |
| D-09 | 发送前必须有耐久意图；任何非确认记录阻断后续领取；超时、会话过期、保护停止、持久化失败均不得以 catch 记日志后继续；未知结果不得重发。 | 必须 | `work/daily-task-only-gate.mjs` 头注释；`work/daily-task-line.mjs` 错误分类；`cross-cutting-rules.md` |
| D-10 | 领取成功必须由关联的权威状态证明；『单项或宝箱回包 ok』『分数增加』本身不是最终确认。 | 必须 | `cross-cutting-rules.md`；`work/daily-task-only-gate.mjs` 验证规则见第 6 节风险说明 |

## 4 协议与数据

- 同步读取 `taskTot.dly` 的以下业务字段：`taskMap`、`progress`、`recvMap`、`score`、`boxes`、`uTime`。`taskMap`、`progress`、`recvMap` 必须是对象；缺失、非对象或陈旧日期的账本不作为可领依据。

- 任务字段：`id`、`type`、`targetCnt`（可能别名 `targetValue` 仅经由已审计摘要）、`score`、`rewards`、`desc` 仅用于日志/诊断；客户端状态码见 D-04。不要把 `rewards` 的文案当唯一键或到账证据。

- 重要：`score` 来自同步 `taskTot.dly.score`；仅当不能读取时才使用已领任务 `score` 求和估计下限。`boxes` 是已领取索引集合，宝箱档位来自配置，不来自猜测。

- 旧入口接口 `gs.taskDly.enter`、任务 `gs.taskDly.recv`、宝箱 `gs.taskDly.recvBox`；新项目可先只实现只读接口与配置解析，不声明远程写能力已经可用。

## 5 默认值、开关、依赖与排序

- 【旧行为】普通轮由环境变量 `AUTO_DAILY_TASKS` 控制，只有值精确为字符串 `0` 才跳过；否则普通轮默认允许进入并领任务与宝箱。`DAILY_TASK_MAX_ACTIONS_PER_CYCLE` 旧默认 `12`，非法/低值会被夹到至少 `1`；该读取方式未校验上限。分流/自动调度还受 `AUTO_ONLY` 等外部条件限制，不能把旧普通轮等同于默认安全的受控 gate。

- 【旧配置默认】`work/automation-settings-defaults.mjs` 中与每日任务相关的周期配置 `dailyTask: 2 * 60 * 1000`（毫秒轮询周期）；这是旧命名默认，不等于每轮动作上限，也不证明真实风控可用。旧中心默认没有独立的明确每日任务领取开关可依赖，运行时用环境变量；新实现必须仅有一个定义明确、默认关闭的写入开关。

- 【新实现】默认只读扫描；任务写与宝箱写建议拆成独立开关，便于先验证保守的单项领取。任何默认开启都必须另有新环境真实证据；本次没有此类证据，所以新写开关默认 `false`，非显式布尔 `true` 均视为关。

- 依赖：可信登录、同步任务账本与配置、可验证的业务日与刷新时间、持久化动作账本、经验/等级守卫与停止信号；没有账本、或 `uTime` 不属于同一自然日、或日期解析失败时，普通轮可能仍走 `enter`，新实现不得继承这种『不明就刷新试探』，必须零写并解释原因。

- 【旧行为】普通轮优先执行 `enter`（满足冷却/状态要求时），再动态循环领取任务与宝箱；候选先生成任务动作再生成宝箱动作。单条 gate 只按 `taskId` 升序取第一条已完成未领任务；不同路径不能声称同序。

## 6 失败、恢复、幂等

- 【旧普通轮】进入尝试只记时间戳，失败时除会话过期/超时/保护错误外可能记录后继续；领取动作失败进入冷却，冷却期间过滤该动作键；超时、会话过期、经验保护停止会抛出。旧错误文案可能含动态数据，新实现日志只应记类别/短码，不记录账号标识、token、昵称或原始回包。

- 【旧单条 gate】头注释规则：候选先做纯账本检查；启动同步后只在完整账本、同日、配置可得、资格明确、无未决尝试且经过必要确认闸门时，才可发出恰好一次 `recv`，随后做一次配对 `gs.usr.lazySync`。任何非 confirmed 记录都阻断后续，不自动重发；保护停止记 `rejected` 且不重试。

- 【风险，不得直接继承】旧单条 gate 的验证若仅凭『分数增加』或『已领数量增加』确认，无法排除并发行为或另一动作造成的变化；本次未取得足够验证细节证据，因此新实现不得把这种推断当最终确认。必须要求与动作键/任务 id 关联的权威回执或明确的服务端账本变化，并保存原始证据引用（脱敏）。

- 【新实现】先落盘『计划动作身份、参数、前置观察版本、业务日』意图，再至多派发一次；超时/回包丢失为未知，重启只重读并归并证据。成功后刷新同步，再用权威账本确认已领不再候选；失败可按类别重试，但仅限明确未派发且允许的失败；预算耗尽、同动作未知与保护停止必须保留停止态。

## 7 在 Synvanta 里的纯 C# 落点（计划）

> 实现进度（2026-12-27）：`MyGardenWorld.Rules/DailyTasks/` 的配置/快照/只读扫描/默认禁用单任务规划与 `SummarizeResponse` 已落地（9 项纯规则测试；旧 JS 对 17 份历史配置 187 任务/51 宝箱哈希一致，临时工具已删）。`MyGardenWorld.Game/DailyTasks/` 与宿主新增 canonical `taskTot.dly` 全快照 schema/归一化（坏单任务条目过滤，共享账本畸形拒绝）、仅 `mygarden.dailytask.recv{taskId}` 动作（无 recvBox/enter catalog）、耐久 expected effect 记录 taskId/type/targetCount、注入 IClock + 显式 TimeZoneInfo 决策时重算、以及仅同 ActionId/同业务日/任务目标未变且 recvMap 新增 id/type 的因果 verifier。真实 Synvanta 引擎+SQLite 临时库验证：启用策略确认一次重启不重发、禁用零派发、Accepted 无关联证据在途动作跨重启仍阻断（新增 6 项测试）。耐久意图复用 ActionRecord/单槽，不是每日任务专属账本。**仍没有真实发送器/同步/回包提取与 ActionId 关联、宝箱开关/动作/预算、失败冷却、分数估算、普通轮或自动 enter、统一多玩法宿主、凭据与实机验证**；生产仅默认关闭的本地引擎夹具，不能视为可上线。

- `DailyTaskRules`：纯函数解析快照、校验配置、计算资格/分数估算/排序与拒绝原因；不依赖 JSON 驱动或网络。`DailyTaskConfig` 只读配置投影，保留原始奖励表用于核验。

- `DailyTaskScanService`：读观察快照生成只读报告。`DailyTaskClaimWorkflow`：编排前置校验、预算、动作意图、唯一派发与证据归并；`IDailyTaskLedger` 持久化稳定账号引用下动作状态，适配层不得把昵称/token 写入账本。

- 游戏协议适配与真实时钟/业务日由 Fake/后期真实适配注入；通用运行时只提供调度、限额和存储抽象。为测试可注入种子、时钟、故障；生产不暴露直接调用旧脚本或切环境的开关。

## 8 验收要求

1. **资格单测/表驱动**：对合格、未达标、已领、进度缺失、目标矛盾、type/id 不匹配、status 为 `2/3`、奖励为空/非法、已领标记命中任一键等输入断言候选与拒绝码；覆盖所有支持的分值/目标边界（0、负数、小数、字符串、NaN/Infinity 不得误判）。
2. **默认关闭**：空设置/缺字段/关闭/错误类型下写发送计数为 0；仅打开宝箱开关不得领任务，仅打开任务开关不得领未授权的宝箱；普通轮与 gate 不能因同时启用扩大额度。
3. **上限与顺序**：普通轮最多 `12` 个领取动作（加独立进入尝试），达到预算立即停止；任务优先再宝箱；受控 gate 按 `taskId` 升序只派发一条，超时/拒绝/未确认不进入第二条。用可注入时钟验证失败后 `10` 分钟冷却和进入 `5` 分钟间隔。
4. **写入耐久性与幂等**：发送前崩溃→重启零写；发送后回执丢失→重启仍零重写并显示未知；失败但已确认未派发→只按策略允许重试；同日重复唤醒不得重复领已领项；跨日仅在权威刷新证据建立后产生新业务日候选。
5. **确认不可误归因**：分数被其他动作提升、回包 ok 但账本未标已领、已领数增长但任务 id 不匹配，均不得 `Confirmed`；必须保持候选/未决或报告证据不足。刷新同步失败不得把发送成功写成到账。
6. **异常/停止**：会话过期、请求超时、经验保护停止、账本损坏、时钟不明、持久化失败均不得继续；用户停止/看门狗触发后不再新写，重启不绕过；日志脱敏且有可审计原因。
7. **非目标边界**：不调用 `enter`、不领取未达分宝箱、不自动刷新、不调用任何未列入白名单的接口，并有恶意参数/脏配置穷举测试。

## 9 未验证与待确认

- 【未验证】`gs.taskDly.recv`、`gs.taskDly.recvBox`、`gs.taskDly.enter` 的实机可用性与频率限制；旧 `work/daily-task-only-gate.mjs` 注释称仅首验入口，并未证明生产可用。本次没有运行旧程序或真实请求。

- 【未验证】真实同步中 `taskTot.dly` 的包装路径、`uTime` 的单位/时区/刷新解析、任务 type 与 recvMap 键的实际形态、客户端 `status` 是否总存在。旧解析器兼容多路径不代表全部实测；新实现应以验证过的契约 fail-closed。

- 【待实机确认】分数来源何时由服务端下发或需估算、宝箱档位与奖励是否变化、完成/领取后同步延迟、错误码与重复领取响应表现；旧测试或指南未作为本次实测证据。

- 【待实机确认】旧普通轮默认开启、`enter` 作为自动探索写请求、仅记日志后继续、单条 gate 的分数/计数推断确认属于高风险旧行为；新实现不得直接继承，需先取得真实环境证据并明确默认关闭的范围。

- 【未验证】旧指南、`*.test.mjs` 与源码注释中关于完整检查、已确认或实机可用的说法，本次均未执行复现；它们不是新实现的验收通过证据。

- 【待补】新实现需在独立契约中明确任务动作与宝箱动作各自的开关投影、逐动作上限/总轮预算、未决状态处置与人工核对入口；在这些未定稿前只做只读扫描和 Fake 状态机验收。

- 【数据保护】任何真实账号、昵称、会话凭据、cookie 或完整邮件/任务回包都不得进入示例、报告或日志；本文只使用接口名、字段名和占位说明。
