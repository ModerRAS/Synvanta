# 成就：玩法要求与限制

> 状态：部分实现（纯规则配置解析、只读扫描、受控单次领取规划与回执证据、默认禁用策略驱动的 Synvanta 游戏适配器与 SQLite 宿主闭环已落地；真实发送器、统一组合宿主、独立成就账本与实机验证未实现）。研究基线：旧仓库 `main`（提交 `7766d68`），旧代码核对版本 `541.0.24`。只读核对 `work/achievement-scan.mjs`、`work/achievement-claim-gate.mjs`；旧指南、旧测试及源码注释中转述的实机结果仅作待核线索。本次未运行旧程序、未联网、未连接真实游戏。

## 1 玩法是什么

- 成就是按分类累计的行为目标。旧源码以 `taskTot.ach.progress[group]` 表示某分类累计进度、`recvMap[group]` 表示该分类已领条数，`c_task_ach` 是任务/奖励配置表。

- 旧扫描把每类任务按任务 ID 排序，认定同组为一条顺序链：已领计数为 `n` 时下一项是 `10000*group+n+1`（旧配置每组 1 项）；当前分类进度达到下一项 `value` 时即达标。

- 本玩法自动化的仅是『已达标、奖励尚未领取』的免费成就领取，不代打目标、不购买成就、不观看激励视频、不消耗元宝完成付费类成就。

## 2 自动化范围与非目标

【旧行为】两条单向收紧的能力，不可混为自动循环：

- `work/achievement-scan.mjs`：`AUTO_ONLY=achievement-scan`，只读登录回包与静态配置，零业务请求、零文件/状态写入；返回已知/未知、逐组已领与达标/排除候选。是纯报告，不会自动领。

- `work/achievement-claim-gate.mjs`：`AUTO_ONLY=achievement-claim`，默认关、仅单次（once）的受控领取门。每个独立 once 最多 1 个白名单任务、1 次 `gs.taskAch.recv {id}`；不是通用成就轮询领取器。

【新项目非目标】不自动购买道具、看视频、消费元宝或付费充值来达成成就；不领排除组；不因接口可调用就全表扫领；不把普通日常循环默认接到成就写端；不凭红点/进度增长直接发多个请求。
- 不为了刷新成就扫描主动加同步；旧读端只使用已有回包。新实现若需要重读，也必须走有预算的只读观察通道，不增发无界 sync。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| A-01 | 写接口只允许 `gs.taskAch.recv`，参数只允许 `{id:<已批准任务 ID>}`；不得凭名称、索引或界面文字构造其他接口/参数。 | 必须 | `work/achievement-claim-gate.mjs` `ACHIEVEMENT_CLAIM_IFACE`、计划/校验与记录 `args:{id:selected}` |
| A-02 | 达标与可领定义为：配置分组/链明确、已领计数合法、进度为权威非负整数、下一任务存在且 `progress>=nextTask.value`、该分类不在付费/视频排除组。任一前提不明不领。 | 必须 | `work/achievement-scan.mjs` `buildAchievementScanReport`/配置解码；`work/achievement-claim-gate.mjs` `planAchievementClaim` |
| A-03 | 旧扫描排除分类 `4`（购买道具）、`10`（观看视频）、`14`/`15`/`16`（使用元宝）；这些组的任务只能进入 `excludedTaskIds`，永不入领取白名单。 | 不得 | `work/achievement-scan.mjs` `ACHIEVEMENT_SCAN_EXCLUDED_GROUPS`；`work/achievement-claim-gate.mjs` 顶部与 `ACHIEVEMENT_CLAIM_WHITELIST` |
| A-04 | 旧领取门的固定白名单为 `[10001,20001,30001,50001,60001,70001,80001,90001,110001,120001,130001,170001]`；白名单必须与当前版本配置交叉验证，不全存在则 preflight 阻断；不得把表外 ID 或排除组任务偷偷补入。 | 必须 | `work/achievement-claim-gate.mjs` `ACHIEVEMENT_CLAIM_WHITELIST`、`planAchievementClaim` 的 `whitelist-config-missing` |
| A-05 | 先取扫描可领集合与白名单交集，再按任务 ID 升序；只有该组 `recvMap` 计数明确为 0 才保留；多个候选也只选最小的 1 个。 | 必须 | `work/achievement-claim-gate.mjs` `planAchievementClaim` 的 `intersected`、`eligible.sort`、二次 `beforeRecvCount` 校验 |
| A-06 | 每次独立 once 最多 1 个白名单 `id`、最多 1 次领取请求；不得在同一 once 中循环发送第二个已达标任务。 | 必须 | `work/achievement-claim-gate.mjs` 顶部契约；【旧实现为受控单次闸，新项目不得扩成无限批量】 |
| A-07 | 扫描缺配置、同步非法、账本缺失、结构/类型异常、下一任务缺失、已领数大于任务数均为未知/无效；未知不能降格为『没有可领』后继续写。 | 必须 | `work/achievement-scan.mjs` `known`、reasons、ledgerValid/scanConfig；`work/achievement-claim-gate.mjs` `report.known` 门槛 |
| A-08 | 不继承『分类键缺失按 0』为无条件事实：旧扫描对缺省 `progress[group]`/`recvMap[group]` 用 0 是客户端兼容表观；新实现必须区分权威零值与缺失，缺失即未知并阻断，除非协议证据证明缺省等价于零且经过测试。 | 建议 | `work/achievement-scan.mjs` `recvMap[group]===undefined ? 0`、`progress[group]===undefined ? 0`；【新实现 fail-closed 要求】 |
| A-09 | 完成只能由服务端账本确认：旧门仅当回包新账本同组 `recvMap[group]` 相对发送前明确增 1 才 `confirmed`；仅请求成功、无变化、增多于 1、异组变化或账本不明都不得记为确认。 | 必须 | `work/achievement-claim-gate.mjs` `summarizeAchievementClaimResponse`、顶部确认规则 |
| A-10 | 领取前必须持久写尝试意图（旧阶段 pending→in-flight）；处于在途/投递未知等未终态时不得再次发送。 | 必须 | `work/achievement-claim-gate.mjs` `ACHIEVEMENT_CLAIM_PHASES`、`runAchievementClaimOnly` 顶部及记录写入；新项目采用更强耐久意图与未知阻断 |
| A-11 | 新项目默认关闭未验证成就写动作；只有显式配置/人工受控运行才可执行已批准白名单的一次动作，默认不启用自动成就领取。 | 必须 | `work/achievement-claim-gate.mjs` 顶部『默认关，仅 once』与 `AUTO_ONLY=achievement-claim`；新项目默认关闭约束 |
| A-12 | 状态/日志脱敏：账号引用、任务 ID 以外的账号 ID、昵称、token、cookie、凭据不得写入文档/日志/报告；状态只按稳定账号引用隔离。 | 不得 | 顶层约束；`work/achievement-claim-gate.mjs` 按 profileId 独立账本；本文不复述任何真实标识 |

## 4 协议与数据

- 读：`taskTot.ach.progress`（按分类的进度映射）、`taskTot.ach.recvMap`（按分类的已领条数映射）。旧扫描接受 `syncValue.taskTot.ach`，两者必须为普通对象（非数组/null），各值为非负安全整数；否则 `achievement-progress-invalid` / `achievement-recv-map-invalid`。

- 配置：`c_task_ach`，旧扫描读取 `id=-1` 的分类元数据 `$classifications`（非空数组的数组，分类键为正安全整数）、任务行 `group`/`id`/`value` 等；配置异常返回 `config-classifications-invalid` 等空配置，不进行推断。具体奖励列与发放值本次未全文核对，不在此编造。

- 写：领取 `gs.taskAch.recv`，旧门参数 `{id:<selectedTaskId>}`；单次仅一个。不要使用其他 `gs.taskAch.*`、不要以旧注释的『已实机 confirmed』作为协议返回字段保证。

- 反馈：回包携带新任务账本，旧实现比较 `taskTot.ach.recvMap[group]` 前后；组由 `floor(id/10000)` 推导，旧白名单每组只有一个任务。通用实现不应假设固定除法永远成立，须以配置中任务到分组映射验证一致性。

- 旧扫描自动排除组：`4,10,14,15,16`；旧固定任务排除 ID 为 `[40001,100001,140001,150001,160001]`（排除组中每条链的下一项示例，不表示可领）。这些是版本相关旧证据，新支持新配置必须重审白名单与排除组，不得盲从旧表。

## 5 默认值、开关、依赖与排序

- 【旧行为】扫描由 `AUTO_ONLY=achievement-scan` 选择，零写；写端由独立 `AUTO_ONLY=achievement-claim` 选择，顶部声明默认关、仅 once。旧门只导出函数并依赖调用方，不证明主日常循环会自动启用它。

- 【未在旧普通设置发现】核对范围内未见 `claimAchievement*` 通用布尔开关；旧写端控制是 AUTO_ONLY 与独立账本门，不应声称有已验证的常驻自动领取默认值。

- 【新实现要求】扫描模式可独立只读使用；写模式默认关，需新实现显式的模式/授权且仍仅单次动作。不因旧注释『首轮 4 项 confirmed』或任何旧实测宣称就默认开启，也不把 UI 显示默认当运行默认；控制台/配置/执行必须同一事实来源。

- 依赖顺序：有效同步及成就账本、已解码且通过的配置、策略批准白名单、独立耐久状态路径（旧目录名 `achievement-claim-gate`、版本 `1`、后缀 `.claims.json`，按 profileId 分文件）可用；任何依赖缺失预检阻断。先读报告→选唯一任务→写意图→至多一次写→基于新账本收敛。

- 选择顺序：候选 ID 升序取最小，非按奖励金额、红点、截至时间或扫描列表出现顺序；成功/拒绝后的下一次动作必须在新的独立 once、新证据下重新预检，不能靠旧 once 快照连发。

## 6 失败、恢复、幂等

- 【旧行为】状态阶段含 `pending`、`in-flight`、`confirmed`、`rejected`、`delivery-unknown`；正常路径发送前写 pending，准备派发时更新 in-flight，只有回包账本计数明确增加 1 才 confirmed；其他响应一律占位阻断，防止下一次覆盖未决。

- 【旧行为/局限】旧门是单次受控闸，不宣称具备生产级自动恢复、并发独占、完整错误码分类或全场景幂等。代码注释提到的历史实机结果属于旧日志/自述，本次未重新实测。

- 【新实现要求】发送前耐久保存账号引用、任务 ID、组、动作 ID、前值、阶段与时间；持久化失败零发送。请求发出后进程崩溃或回执丢失，重启只读状态与该意图，不自动重发。

- 【新实现恢复】若新账本同组计数等于前值+1，可结合动作唯一性、无并发写入者等证据收敛为成功；若不变或不明保持 `delivery-unknown` 并阻断同组/同门后续写，不因为冷却结束、换进程、新一天或再次扫描到同一可达任务而清除。仅重读同步/账本不能认账本变化属于本动作时，要查清其他来源或保留人工核对。

- 【新实现失败】明确拒绝可记录 `rejected` 并保留任务 ID/原因供审计，是否允许下一次受控尝试须作为新决策，不能自动 as once loop；超时、会话过期、无回包、持久化失败、未知异常不再当成普通拒绝。禁止并发任务领取、人工与自动同时写同一账号成就。

- 【幂等边界】任务 ID 是业务身份，但如果服务端复用 ID、周期性重置或不同账号同表，新账本键须包含稳定账号引用及足以区分复用/周期的证据；旧门每 profile 分文件是必要线索，不直接等于已验证跨版本幂等。

## 7 在 Synvanta 里的纯 C# 落点（计划）

> 实现进度（2026-12-27）：`AchievementScanConfigReader`/`AchievementScanPlanner` 实现 `c_task_ach` 严格解析与只读扫描；`AchievementClaimPlanner` 实现禁用默认的显式策略、白名单交集升序取一、组 recvMap 明确为 0 的纵深校验与 `AchievementClaimResponseEvidence` 同组 +1 才确认。缺失分类键按 A-08 视为未知并阻断。`MyGardenWorld.Game/Achievements` 与 `MyGardenWorld.Host` 已提供完整快照投影、单任务参数/同组 +1 expected effect、决策时重算前置条件、策略和因果 verifier；真实 Synvanta 引擎 + SQLite 临时库测试验证单次确认、重启不重发、在途未确认跨重启阻断。耐久意图由通用引擎动作记录/单槽持久化承担，尚无成就专属账本；没有真实发送器/同步装载，宿主中签到和成就切片尚不能同时注册，未实机验证，不能据此称成就写功能可上线。

- 领域层：`AchievementCatalog`（版本化配置、分组链、任务 ID 映射、白名单/排除组的显式策略）、`AchievementScanRules`（纯函数由带来源的逐字段观察值生成报告；区分缺失/非法/零值）、`AchievementClaimPlanner`（单候选与逐项拒绝原因）。

- 应用层：`AchievementScanOnly` 只消费既有观察快照，不注入写发送器；`AchievementClaimOnceWorkflow` 显式依赖耐久账本、单次发送端口、证据归并器；默认禁用且不注册到自动循环。

- 数据层：`IAchievementClaimLedger` 以稳定账号引用隔离，保存前值/组/任务/阶段/动作 ID；真实游戏专属适配映射 `gs.taskAch.recv`，通用引擎仅见动作契约和持久状态机。先用 Fake 夹具验收，未实机通过前不接真实写。

## 8 验收要求

1. **只读门禁**：`AUTO_ONLY=achievement-scan` 等价只读模式注入会失败的请求器和写入器，成功产出报告且两者调用数均严格 0；缺同步、缺 `taskTot.ach`、缺 progress/recvMap、数组/字符串/null/负数/小数/超安全整数、缺配置或 `$classifications` 畸形均为 unknown/无效且零动作。
2. **资格与顺序**：构造分类进度恰好 `value-1`/`value`/`value+1`、已领计数 0 到满额、下一任务缺失、每类多任务链等表驱动用例，断言只有达标未领且已批准的下一项出现；多候选只选最小 ID；不按奖励或旧白名单越界。
3. **危险组零写**：分类 4/10/14/15/16 无论进度多少均不得成为可领动作；未知/新增组、未入白名单的任务即使进度达标也只报告不领；白名单不完整或配置版本不匹配时 preflight 拒绝且发送计数为 0。
4. **默认关闭与单次上限**：空设置/普通自动模式/无显式授权时零写；一次受控执行即便有 12 个可领候选也至多 1 轮、1 个 ID、1 次请求、固定参数 `{id}`；第二次必须重新观察证据且不能从旧快照直接连发。
5. **确认规则**：模拟响应成功但计数不变、计数增加 2、换到另一分类、账本缺失、回包畸形，均不得 confirmed；只有同组计数恰好前值+1 才成功。响应 `ok` 本身不通过，估算或日志文本不认定到账。
6. **持久化/崩溃矩阵**：在写意图前、pending 落盘后、in-flight 后发送前、发送后回执前、回执后账本前各注入崩溃与重读；断言发送前意图耐久、每动作至多一次写、重启对 pending/in-flight/delivery-unknown 零重发、持久化失败零发送、`rejected` 不自动循环。
7. **并发/未知**：并发第二个执行者不得在同一账号写；人工/其他来源先领取到账只能报告冲突证据，不能归因为本动作成功；未知状态阻断同门后续，直到有权威证据与受控处置。
8. **可观测与隐私**：日志可还原选择原因、前值、阶段、限额/授权、证据和结果；扫描序列化、状态账本（脱敏测试快照）、错误信息不得出现 token/cookie/账号隐私；示例统一占位符。
9. **禁止拿旧实测自述代替验收**：旧头部『首轮 4 项 confirmed / 新达标 110001』等文字仅作为故事线索，新实现必须由自己的 Fake 状态机测试逐项通过；实机开启另走真实环境验证与记录。

## 9 未验证与待确认

- 【旧源码自述待实机核实】旧写门头部称 2026-12-26 实机 `achievement-scan known=true`、首轮 4 项 confirmed 后出现新达标 110001；本次只读研究无法确认其日志、请求次数、回执结构、账号范围或是否同版本，不得据此宣称新实现已验证。

- 【待实机确认】`gs.taskAch.recv` 实机返回体的确切账本路径、递增语义、拒绝/重复错误码、超时后实际是否到账、服务端是否天然幂等、风控和频率限制；旧注释的『回包 `recvMap[group]` 增 1』是旧实现假定，不是本次实测。

- 【待实机确认】缺省 `progress[group]`/`recvMap[group]` 是否真的等价于 0、数组是否可能含稀疏或序列化差异、0-based 与 1-based group 的精确表示、`floor(id/10000)` 对全部新配置是否成立。新实现缺失即未知，不复制宽容默认。

- 【待实机确认】`c_task_ach` 全表是否仍为 17 组各 1 项、排除组定义是否随版本变化、其他组是否含隐性消费/广告/充值条件、各任务 `value` 的真实单位与进度是否单调；固定 12 个白名单仅针对旧核对版本，不能泛化。

- 【未完全核实】旧门 `runAchievementClaimOnly` 所有持久化写入时序、失败返回与异常分支、`ledgerSettled` 为 false 时的后续行为，本次只核对了常量、规划、确认规则与关键记录片段；新实现以更严格的『发送前耐久意图、未知不重发』为准，不声称旧实现已经满足全部要求。

- 【未发现/待设计】旧普通设置中没有经核实的成就领取默认开关；新项目如何显式授权一次性成就领取、人工确认界面及超时失效、白名单更新流程与审计尚未实现。未验证前默认关；不伪装为旧行为，不直接继承任何默认开启、连续扫描领取或仅凭 ATO_ONLY 即安全可用的假设。
