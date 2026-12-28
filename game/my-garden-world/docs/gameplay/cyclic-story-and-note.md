# 轮回故事与轮回便签：玩法要求与限制

> 状态：重写需求 Draft。只读基线：`xjskp-sync-multi` main `7766d68`（核对版本 541.0.24）。故事/笔记的剧情语义、奖励数量多来自旧手册或代码注释；本任务未运行旧程序、未实机验证。

## 1 玩法是什么

轮回故事与轮回便签是两套限时活动，旧代码分别以 `tmpType/activityType=4003` 和 `4002` 识别，不是普通订单、签到或通用活动框架。

- **轮回故事**：活动期内有可提交的“故事订单”，接口名为 `gs.actCyclicStory.enter` 与 `gs.actCyclicStory.recvOrderRwd`。旧自动化只筛选已就绪订单，按订单经验额度与每轮上限提交/领奖；积分类道具 ID 为 1108。订单可能消耗花材，具体奖励与剧情规则在本次核对中不完整。

- **轮回便签**：活动期内最多 3 个任务槽与 `gs.actCyclicNote.enter` / `gs.actCyclicNote.recvTaskRwd`。旧自动化的目标是领取已满足条件的任务奖励，积分类道具 ID 为 1107。它另有一条“自然推进完成任务”的高风险分支，会进入其他种收/订单流程，不是单纯领奖。

旧源码中的命令名、类型常量和筛选规则可核实；奖励表、道具用途、故事订单怎样增加经验及便签任务如何完成【待实机/配置核对】。

## 2 自动化范围与非目标

- **旧实现研究范围**：`work/garden-cyclic-story-line.mjs`、`work/cyclic-story-*.mjs`、`work/cyclic-note-*.mjs`。只研究其活动识别、筛选、请求边界与失败语义。

- **新实现建议范围**：第一阶段**只读总结/候选诊断，两种活动写动作均关闭**。以后若要开，必须先单独验证活动实例、资格账本、奖励回执与写前落盘；不能把旧代码存在等同于验证通过。

- **非目标**：不解锁/不读取未验证剧情奖励，不自动选剧情分支，不用轮回便签自然推进来间接种花/收花/浇花/下订单/雇珍珠，不付费刷新或消耗元宝换任务，不把活动包装成通用活动框架。

- 旧 `autoSubmitCyclicStoryOrders=false`、`autoHandleCyclicNote=false`；新实现二者默认仍为关。它们不是每日必做奖励，而是可耗资源或触发其他写动作的复杂活动。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| C01 | 轮回故事提交与轮回便签处理默认关闭，只能逐项显式启用；未通过新验证不得写 | 必须 | `work/automation-settings-defaults.mjs`、`work/automation-settings-normalize.mjs`；新项目安全规则 |
| C02 | 不得用轮回便签“自然推进”作为无条件领奖或日常任务补完手段；只有纯领取证据充分才可能单独开放 | 不得直接继承 | `work/cyclic-note-line.mjs`、`work/cyclic-note-natural-completion.mjs` |
| C03 | 写请求前必须确认活动存在、处于执行阶段、batchId 合法、时间可信且目标来自当前权威快照；未知即零请求 | 必须 | `work/cyclic-story-state.mjs`、`work/cyclic-note-state.mjs`、`work/garden-cyclic-story-line.mjs` |
| C04 | 故事每轮最多提交 3 个；旧代码按 `min(3, 经验额度)` 收紧，额度为 0 停；仅选 ready 订单。新实现把经验额度未知也视为不得提交 | 必须 | `work/cyclic-story-config.mjs`、`work/cyclic-story-state.mjs`；未知不放行为新加强 |
| C05 | 故事“仅最高经验”开关默认 false；开启时最多 1 个，排除冷却中、剩余时间>0、经验未知的订单，按经验降序、orderIdx 升序取首 | 必须 | `work/automation-settings-defaults.mjs`、`work/automation-settings-readers.mjs`、`work/cyclic-story-state.mjs` |
| C06 | 便签只处理服务端权威任务槽与 `recvMap` 证明可领的任务，任务槽严格上限 3；演示/未知形状不猜 | 必须 | `work/cyclic-note-config.mjs`、`work/cyclic-note-task-slot.mjs`、`work/cyclic-note-state.mjs` |
| C07 | 不把进入活动接口当免费只读；enter 可能自然推进任务或触发其他业务，预算和副作用未证明前不得自动调用 | 必须（新保守要求） | `work/cyclic-note-line.mjs`、`work/cyclic-note-natural-completion.mjs` |
| C08 | 每个 `(活动实例, 日/周期, 目标任务或订单)` 至多一次意图；发出后结果不明不得重发，不得靠再次 enter 刷新成新机会 | 必须（新加强） | 旧实现靠再次 enter 确认，无完整耐久写前意图；见两模块 |
| C09 | 不绕过“已完成/可领”条件，不消耗未授权资源、付费刷新、随机抽选或为凑订单拿走低库存花材 | 不得 | 活动规则与通用收益边界；故事订单成本和便签自然推进风险 |
| C10 | 凭据、账号 ID、昵称、完整活动快照不得入日志 | 不得 | 隐私底线 |

## 4 协议与数据

### 4.1 轮回故事

- 常量：`CYCLIC_STORY_ACTIVITY_TYPE=4003`、`CYCLIC_STORY_SCORE_ITEM_ID=1108`、`CYCLIC_STORY_MAX_SUBMIT_PER_CYCLE=3`、活动阶段常量 `CYCLIC_STORY_PHASE_ACTIVE=2`。接口：`gs.actCyclicStory.enter {batchId}`、`gs.actCyclicStory.recvOrderRwd {batchId, orderIdx}`。见 `work/cyclic-story-config.mjs`、`work/automation-game-contract.mjs`。

- 活动期：官方 `bms/ems` 及 `duration_before/duration_after` 被归约为 0 预览前、1 预览、2 进行、3 结束后兑换、4 结束；只有进行阶段才自动提交。时间字段可由数值或字符串解析；缺失不应猜。见 `work/cyclic-story-config.mjs`、`work/cyclic-story-state.mjs`。

- 经验额度：`expOrderNum` 为已用经验订单数、`expOrderMax` 为还能给经验的订单次数上限；旧代码算剩余 `max-expOrderNum`。达到上限后仍可能允许提交但不再给经验，旧策略停止自动提交以免白耗花材。依据 `work/cyclic-story-config.mjs`。

- 候选动作：`getAutoSubmitCyclicStoryActions` 只取活动、phase=2、batchId 存在、ready 且 orderIdx 非空；普通模式按当前顺序切片至多 3；仅高经验模式排序取首；实际每轮循环再受 `min(3, 经验额度)` 与已尝试键去重。依据 `work/cyclic-story-state.mjs`、`work/garden-cyclic-story-line.mjs`。

### 4.2 轮回便签

- 常量：`CYCLIC_NOTE_ACTIVITY_TYPE=4002`、`CYCLIC_NOTE_SCORE_ITEM_ID=1107`、`CYCLIC_NOTE_MAX_TASK_SLOTS=3`、活动阶段 2。接口：`gs.actCyclicNote.enter {batchId}`、`gs.actCyclicNote.recvTaskRwd {batchId,taskId}`。见 `work/cyclic-note-config.mjs`、`work/automation-game-contract.mjs`。

- 旧处理要求服务器时间 `timeTrusted=true`、活动存在且 in-period、正的安全 batchId；每次 enter 后要求权威任务槽恰好 3 个并逐槽校验，以 `recvMap` 判断可领。领奖后旧代码再次 enter 查 `recvMap`，确认才记 `receivedActions`，否则 `recv-task-rwd-unconfirmed` 并停下。依据 `work/cyclic-note-state.mjs`、`work/cyclic-note-task-slot.mjs`、`work/cyclic-note-line.mjs`。

- 旧配置注释称存在 `$refreshCost:[[1,2]]` 的付费刷新点，但现有模块只登记 enter/recvTaskRwd，无刷新接口；这不能证明 enter 无成本或无自然推进副作用。该点未核实。

## 5 默认值、开关、依赖与排序

- **默认**：`work/automation-settings-defaults.mjs` 中 `autoSubmitCyclicStoryOrders:false`、`cyclicStoryOnlyHighestExperienceOrder:false`；`work/automation-settings-normalize.mjs` 也只接受显式 `===true`。`autoHandleCyclicNote` 未列在该默认对象，但规范化为显式 true 才开；`autoCompleteCyclicNoteHighestRewardTask` 同样默认 false。相关 UI 默认投影在 `work/system/profile-settings-defaults.mjs`。

- **轮回便签实际门控**：`autoHandleCyclicNote` 与 `autoCompleteCyclicNoteHighestRewardTask` 是两个不同开关。旧 `getCyclicNoteNaturalCompletionSetting` 要求配置 `autoHandleCyclicNote===true` 且运行环境 `AUTO_HANDLE_CYCLIC_NOTE!=="0"`；另选最高奖励任务由第二个开关控制。不要把两者混成一个“领奖开关”。依据 `work/automation-settings-readers.mjs`。

- **故事实际门控**：是否自动提交只读 `autoSubmitCyclicStoryOrders` 显式 true；仅最高经验是独立显式 true 的排序/上限模式，不自行开启提交。依据 `work/automation-settings-readers.mjs`。

- **旧循环**：`work/automation-settings-defaults.mjs` 列 `cyclicStory`/`cyclicNote` 间隔各 2 分钟；来源是账户调度常量，不能替代额度门控，也不意味着开启后每 2 分钟必须请求。

- **故事顺序**：先刷新权威状态 → active/phase/batch → 经验额度/每轮上限 → 普通 ready 切片或仅最高经验排序 → 逐单尝试 → 每次失败记录并避免同轮重复。**新顺序**：先恢复持久 pending/Unknown（若有）并阻断；只有无未决意图、无终止记录、资源预算允许时才写新意图。

- **便签顺序（新）**：只读当前权威快照 → 活动/时间/严格槽位 → 可领且未尝试 → 评估不会推进任务/不触发其他写 → 写意图 → `recvTaskRwd` → 用独立只读证据确认。不得以再 enter 作为常规确认副作用；若只能靠 enter 确认，则该流程暂不自动化。

## 6 失败、恢复、幂等

- 【旧故事】循环最多 3 次，以 `batchId:orderIdx` 本轮去重；成功后刷新状态再选下一单。失败分类/是否跨轮冷却需看完整调用方。**旧实现没有等价于分享奖励的耐久 pending 账本**；不能保证请求中崩溃、超时或回包丢失后不重发。

- 【旧便签】成功回包后依赖再次 enter 的 `recvMap` 确认；未确认记失败并停止。此机制在进程中断时没有持久 intent，重启后可能从同一个可领任务再次发起；自然推进分支还可能触发额外业务请求。两处均不能直接继承。

- 【新实现要求】不论故事还是便签，均须先在每账号耐久账本写 attempt（接口、batchId、orderIdx/taskId、周期、唯一尝试号），提交成功后才能发送。超时、断线、崩溃、不可解析回包保留 Unknown；同键唯一约束禁止重发，宁可少领一次。

- 【新实现要求】故事“成功”必须是可关联的奖励回执或后续权威状态显示该订单已提交/已领，不能只看 `ok`。记录消耗了哪些花材，资源变化绑定本次行动；若无法排除别的原因，则保持结果不确定并停止继续消耗。额度/经验是否到账同样以权威快照为准。

- 【新实现要求】便签只接受权威 `recvMap`/任务槽的已完成且已领变化作为确认；普通请求失败不重试。若服务端允许重复领但返回“已领”，仍按已尝试终止到下一周期；错误文本仅诊断，不作跨版本稳定码。

- 【新实现要求】扫描不越过已进入的下一阶段；故事结束兑换期不可自动领奖，便签时间不可信必须停。跨日/周期以服务器时间或明确周期标识解封，不能以本机时钟回拨/改日期清账本。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- 资产/模型：独立 `CyclicStoryActivity` 与 `CyclicNoteActivity` 资料模型；仅编译确认存在的配置表，保存版本和字段缺口。不要做能运行任意活动的通用解释器。

- 只读投影：由同步快照解析活动阶段、batchId、订单 ready/冷却/预计经验、经验额度、任务槽与 recvMap；形状不符生成诊断，不生成写命令。

- 策略：`StoryOrderPolicy` 默认 `Disabled`，显式启用后先检查额度与只读候选；`NoteRewardPolicy` 默认 `Disabled`，与“自然推进”分立为不同能力。自然推进不在 MVP 动作目录。

- 持久化/动作：SQLite 每账号存活动实例周期、意图、回执、终止与 Unknown；写前原子提交。Fake 世界用于验证 3 个订单/3 个槽边界和崩溃恢复；生产组合不注册写动作，直到单独实机验收。

## 8 验收要求

1. 默认关：缺设置、空设置、损坏设置、非布尔 true、环境关（便签）均零写请求；故事两个开关与便签两个开关互不串联误开。

2. 故事筛选：非进行期、非 4003、缺 batchId、非 ready、orderIdx 缺失不发；普通模式最多 3；经验剩余为 0 不发，为 1/2/3 时本轮上限分别收紧为 1/2/3；经验额度未知时新实现零提交；仅最高经验排除冷却/倒计时/经验未知，按经验降序再 orderIdx 升序取首。

3. 便签资格：活动非 4002、时间不可信、槽位不等于 3、重复任务 ID、recvMap 不可读或任务未可领，零请求；不得通过“自然完成”或付费刷新达成。

4. 幂等故障：在意图写入前/后、请求发送后回包前、回包确认后落盘前断电；两次启动与并发调度中，同订单/任务至多一次 RPC。Unknown 不因再次 enter 的可领快照被自动清除。

5. 副作用：便签在无可领任务时零 enter、零自然推进、零种收/浇/订单/雇佣请求；故事资源预算不足或经验额度为 0 时零提交，失败不自动换更便宜订单重复消耗。

6. 确认：仅 `ok` 不记成功；权威状态未显示目标已变必须显示“已派发/待确认”，不继续下一个消耗动作。日志不泄隐私。

7. 以上以 Fake 回放/契约测试验收；在完成真实协议、活动开放与到账核验前，两个活动均保持默认关闭。

## 9 未验证与待确认

- 两种活动当前是否在期、具体可领奖励数量、道具 1107/1108 的用途、故事订单所需花材及预计经验计算、便签任务类型与完成条件均未实机确认。

- 故事“自然结束/自动提交是否其实只是领奖”及 `recvOrderRwd` 是否同时提交并领奖，源码命名与注释不足以完全澄清；须以客户端协议与实机回执确认。

- 便签 `enter` 是否必然自然推进、触发哪些业务写操作、是否有资源成本、`$refreshCost` 是否可达均未确认；旧读码注释提示风险，不应当作正式规则。

- 便签“最高奖励任务”如何判定、是否仅按奖励价值且与普通任务共享次数未知；旧实现还依赖再次 enter 验证到账，可能引入额外副作用。

- 两个模块缺少分享类两阶段耐久账本；注释称用户要求防重不等同于当前实现已防住进程崩溃或超时。该缺口与自然推进分支【新实现不得直接继承】。

- 本文未补写旧手册的玩法/奖励结论；任何后续实机结论须保留版本、证据来源并区分旧实测与新验收。

## 当前实现进度（round176）

- 轮回故事已开始纯规则 `CyclicStoryOrderCandidateRules`：提交默认关闭，仅最高经验为独立flag且不能启用提交；要求显式活动存在且类型4003、活跃阶段2、可信时间、会话保护和资源保护允许、正batchId、经验额度已知未耗尽、订单表完整合法（无重复/非法值）。
- 普通模式按输入顺序最多`min(3,剩余额度)`，只取ready且本轮未attempted的订单；仅最高经验模式最多取1，另要求不冷却、剩余冷却精确0、经验已知非负，经验降序再orderIdx升序。所有结果为只读候选，不含实际库存/冷却/经验/活动解析。
- 4新Rules测试；本轮重建完整实跑Rules613+Game187=800，零警告错误。尚无耐久尝试账本、幂等/恢复/回执确认、轮回便签实现、enter/recvOrderRwd/recvTaskRwd发送或Host；默认关闭，候选不是授权。

## 当前实现进度（round177）

- 新增 `CyclicStoryAttemptRules` 纯内存故事订单奖励尝试账本：按显式BatchId、非空周期标签和OrderIdx定位目标，Pending→InFlight→明确Confirmed/BusinessRejected/Unknown。仅显式ResolveUnknown可解Unknown；任何未决全局阻断新预留，任何已记目标终态也不重试。
- 3新Rules测试；本轮重建完整实跑Rules616+Game187=803，零警告错误。仅内存值状态机，无codec/FileStore/协调器/恢复/回执；周期仅调用方不透明字符串，无权威防回拨绑定，未与Candidate/资源/冷却层组合，不调用enter或任何RPC，非授权。

## 当前实现进度（round178）

- 新增 `CyclicStoryAttemptCodec` 严格v1 JSON：精确version与entries，每条attemptId/batchId/periodKey/orderIdx/phase；PeriodKey作为不透明字符串保留大小写、空白和Unicode转义往返，结果按账本升序输出。
- 解码逐层拒空/坏JSON/schema/不支持版本/业务坏状态（包括空白period、重复目标、乱序id、多未决）；尝试/int/order/batch的long边界往返。4新Rules测试；本轮重建完整实跑Rules620+Game187=807，零警告错误。仅纯编解码，无FileStore/锁/协调器/回执/权威周期来源或发送，候选/可编码状态不是授权。

## 当前实现进度（round179）

- 新增 `CyclicStoryAttemptFileStore` 显式路径存储轮回故事尝试账本：Missing/Valid/Invalid读取，目录数据路径Invalid；Write经Codec验证、无BOM UTF8临时文件WriteThrough/flushToDisk/原子覆盖清tmp，不自动推进/清终态/改周期/改坏文件。可选非等待合作.lock不自动用于读写。
- 3新Game真实临时目录测试；本轮完整实跑Rules620+Game190=810，零警告错误。仅存储无协调器/回读确认/恢复/迁移/权威周期来源/回执/Host或发送；Valid不是动作授权或到账证明。

## 当前实现进度（round180）

- 新增 `CyclicStoryAttemptCoordinator`：合作租约下Inspect读取当前账本；Reserve/MarkInFlight/SettleInFlight/ResolveUnknown仅显式应用纯规则，写后结构值回读一致才Applied；拒绝不写，坏/占用不可用，写入IO失败PersistenceFailed，未核实分支单独状态。
- 不自动推进或跨周期重置，未知只能显式解决，同目标终态不重试；PeriodKey仍无权威来源。3新Game真实临时目录/只读故障测试；本轮完整实跑Rules620+Game193=813，零警告错误。仅本地协调无RPC/回执/Host，尚未接默认策略或候选层，非实机授权。

## 当前实现进度（round181）

- 新增 `CyclicStoryOrderAdmissionRules`：先默认关候选选择，后校验合法尝试账本与非空周期标签；任一Pending/InFlight/Unknown全局阻，所有拟议目标中任一已被同BatchId/不透明周期/OrderIdx记录（无论终态）则整计划拒绝零候选，全无冲突才返回进一步候选。
- 不预留、不写账本、不改已有状态；周期一致性仅调用方标签。4新Rules测试；本轮重建完整实跑Rules624+Game193=817，零警告错误。未接Game读文件/协调器/原子预留、真实证据/Host/RPC；Eligible仅内部候选，不是授权。

## 当前实现进度（round182）

- 新增 `CyclicStoryOrderAdmissionFilePreflight` 只读文件预检：先纯默认关候选选择，选择失败不触盘；有候选才经协调器租约读取真实尝试账本并调用Admission。坏/占用为AttemptStateUnavailable；真实未决或拟议目标冲突为Rejected零候选并带回实际快照；全过仅返回进一步候选。
- 3新Game真实临时目录测试；本轮重建完整实跑Rules624+Game196=820，零警告错误。不写不预留不RPC；与后续Reserve非原子同租约，无真实活动/库存/周期权威/回执/Host，Candidate不是授权。

## 当前实现进度（round183）

- `CyclicStoryAttemptCoordinator`新增`AdmitAndReserveFirst`：同一合作租约内读取真实账本→完整纯Admission→仅合格计划取第一个候选构造目标Key→Reserve为Pending→写入并结构读回确认。被拒不写，坏/忙不可用，只读IO失败不Applied。
- 仅预留一个候选，不自动连续预留；旧模型含已完成目标会整计划拒，调用方必须以可信尝试事实更新AlreadyAttempted过滤后再预留下一目标。3新Game真实临时目录测试；本轮重建完整实跑Rules624+Game199=823，零警告错误。仍仅本地意图，无真实资源/周期/回执/RPC/Host或授权。

## 当前实现进度（round184）

- 开始轮回便签 `CyclicNoteRewardCandidateRules` 纯奖励候选：独立策略仅一个默认关闭的RewardClaimEnabled，不提供自然推进或最高奖励开关。要求显式活动存在且类型4002、phase2、正batchId、可信时间、会话/guard允许、权威快照确认、无自然推进或其他写副作用确认、recvMap可读。
- 权威槽必须恰好3个、TaskId正且唯一、Fact枚举合法；只把Completed Yes、RecvMapClaimable Yes、AlreadyClaimed No的槽按原顺序列为候选，不猜Unknown。任何未知/不合格不会生成请求。4新Rules测试；本轮重建完整实跑Rules628+Game199=827，零警告错误。不读取真实recvMap、不调用enter/付费刷新/自然完成/recvTaskRwd、无写账本/回执/Host；纯候选不是授权。

## 当前实现进度（round185）

- 新增 `CyclicNoteAttemptRules` 纯内存便签奖励尝试账本：独立BatchId/不透明周期/TaskId键、AttemptId有序，Pending→InFlight→Confirmed/BusinessRejected/Unknown；仅显式ResolveUnknown可解，未决全阻，已记目标终态不重试。
- 3新Rules测试；本轮重建完整实跑Rules631+Game199=830，零警告错误。仅状态机无codec/文件/协调器/持久恢复/真实回执/周期权威；未与奖励候选组合，无enter/自然推进/付费刷新/RPC/Host，不是授权。

## 当前实现进度（round186）

- 新增 `CyclicNoteAttemptCodec` 严格v1 JSON：精确version与entries，每条attemptId/batchId/periodKey/taskId/phase；周期字符串不透明大小写/空白/Unicode保真，按AttemptId升序。
- 解码拒空/坏JSON/schema/不支持版本/溢出/坏状态（含空白周期、重复目标、乱序或重复ID、两未决），失败不部分返回。4新Rules测试；本轮重建完整实跑Rules635+Game199=834，零警告错误。仅编解码无文件存储/协调器/恢复/回执/权威周期或奖励，不调用enter/recvTaskRwd/自然推进/RPC/Host；非授权。

## 当前实现进度（round187）

- 新增 `CyclicNoteAttemptFileStore` 显式路径存储便签奖励尝试账本：Missing/Valid/Invalid读取、目录数据路径Invalid；Write经Codec严格验证、无BOM UTF8临时文件WriteThrough/flushToDisk/原子Move覆盖并清tmp，周期字符串保真；可选非等待合作.lock不自动用于读写。
- 不自动推进状态/清终态/改周期/改坏文件。3新Game真实临时目录测试；本轮重建完整实跑Rules635+Game202=837，零警告错误。仅存储无协调器/回读确认/恢复/迁移/真实recvMap/自然推进/奖励回执/RPC/Host，不是领取授权。

## 当前实现进度（round188）

- 新增 `CyclicNoteAttemptCoordinator`：合作租约下Inspect只读账本；Reserve/MarkInFlight/SettleInFlight/ResolveUnknown显式应用纯规则，写后结构读回一致才Applied；拒原账本不写，坏/占用Unavailable，IO失败PersistenceFailed，Unknown仅显式解决、同目标终态不重试。
- 不提供自然完成/enter/最高奖励方法，不自动推进或改周期。3新Game真实临时目录/只读故障测试；本轮重建完整实跑Rules635+Game205=840，零警告错误。仅本地协调，未接便签奖励候选或真实recvMap/账本发送/Host/RPC；非领取授权或到账。

## 当前实现进度（round189）

- 新增 `CyclicNoteRewardAdmissionRules` 纯组合：先沿用默认关的便签奖励候选选择；通过后才验证独立尝试账本和显式不透明周期。任一未决全局阻断；任一拟领任务同批次/周期已在账本终态则整批拒零候选；无碰撞返回原候选顺序与further-checks，不预留不写文件。
- 新增4项Rules测试；本轮Release重建完整实跑Rules639+Game205=844，零警告错误。仍无真实recvMap/奖励回执、自然推进、最高奖励选择、付费刷新、协调器候选接线、RPC/Host；通过仅可进入更多检查，不是领取授权或到账。

## 当前实现进度（round190）

- 新增`CyclicNoteRewardAdmissionFilePreflight`只读预检：默认关或候选选择失败不访问存储，保留原拒绝原因和null账本；有候选才由协调器合作租约Inspect真实本地账本，再用回读快照执行纯准入。返回Candidate/Rejected/AttemptStateUnavailable，携带实际ObservedLedger与零或原序候选。
- 真实临时目录验证缺失不创建、坏/占用不可用、真实Confirmed碰撞整批拒绝、其他批次周期与非候选终态放行、实际Pending/Unknown阻断、显式解决后重新可候选；只读文件允许成功读取但预检从不预留/写文件/发送。3新Game测试；本轮完整实跑Rules639+Game208=847，零警告错误。仍只是本地只读进一步检查，不保证可领取/到账，无真实recvMap/周期/奖励回执/自然完成/最高奖励/付费刷新/RPC/Host。

## 当前实现进度（round191）

- `CyclicNoteAttemptCoordinator`新增`AdmitAndReserveFirst`：同一合作租约内读实际账本→默认关候选与纯准入→仅在通过时把首候选以本地Pending写入并经结构回读核实。准入或规则拒绝保留当前账本且不写；占用/坏账本不可用，策略检查晚于真实状态读取；IO失败不伪报Pending。未改原四操作语义。
- 3新Game真实临时目录测试验证仅首候选预留并跨新实例读回、原候选计划在终态后拒绝须调用方更新模型、实际状态读取先于策略检查、真实外租约busy、ReadOnly实际写失败保持已存Confirmed且恢复重试成功。本轮完整实跑Rules639+Game211=850，零警告错误。仍仅本地Pending不自动推进或发送，非奖励到账或领取授权；无真实recvMap/自然/最高奖励/付费刷新/RPC/Host。

## 当前实现进度（round192）

- 新增`CyclicNoteRewardConfirmationRules.Evaluate`纯确认规则：仅对InFlight尝试，以同批次前后两态可信快照核对目标前态已完成/可领/未领、后态已完成/已领，并按TaskId独立于槽序匹配；后态可领字段消失不阻止已领确认。独立只读证据、排他归因与两态无自然/其他写为显式前提，不采用错误文本，不把未确认当业务拒绝。
- 4新Rules测试及本轮重建完整实跑Rules643+Game211=854零警告。仍为纯分类未接协调器/真实只读管线，不自动Settle或Resolve Unknown；无真实周期、权威回执或奖励到账证明，非重试许可或授权。

## 当前实现进度（round193）

- `CyclicNoteAttemptCoordinator`新增`ConfirmInFlightFromEvidence`：同一合作租约内读实际账本→纯确认规则；仅真实InFlight且完整正向证据才写为Confirmed并经结构回读核实，成功`cyclic-note-attempt-confirmed`。未证实Rejected保留原InFlight和原文，不写也不推断业务拒绝；不确认Pending/Unknown/终态、不自动Resolve、不发送或自然推进。
- 3新Game真实临时目录测试验证真实Admit→InFlight→证据Confirmed闭环、确认后旧模型整批碰撞而纠正模型可预检下一候选、缺证保InFlight、租约占用、缺失/仅Pending不确认、真实ReadOnly写失败不伪Confirmed且恢复重试成功、坏账本不可用。本轮重建完整实跑Rules643+Game214=857零警告错误。仍仅本地证据确认，无真实独立只读管线/权威回执/奖励到账，非重试许可或授权。

## 当前实现进度（round194）

- 纯确认规则新增`EvaluateUnknown`，仅真实Unknown共用相同独立只读证据、排他归因、可信前后态及已完成/已领变化门槛；原`Evaluate`仍只处理InFlight。协调器新增`ResolveUnknownFromEvidence`，同一合作租约读实际账本，只有正向证据才ResolveUnknown为Confirmed并结构回读成功`cyclic-note-attempt-unknown-resolved-confirmed`；负证据保留Unknown，不推断业务拒绝、不重发、不动其他阶段。
- 2新Rules+3新Game真实临时目录测试覆盖Unknown正证、错误入口不越界、坏/缺证/占用/只读失败保持原Unknown、恢复后重试确认及确认后旧模型碰撞纠正后候选33。最终重建完整实跑Rules645+Game217=862，零警告错误。仍仅本地显式确认，无真实独立只读采集/权威回执/到账证明，非重试许可或授权。

## 当前实现进度（round195）

- 新增纯`CyclicNoteRewardDispatchRules.Evaluate`派发前资格复核：实际账本须有效且有指定Pending；仅为复核在内存剔除自身Pending后重跑默认关候选和纯准入，保留其他终端冲突，再要求当前Batch、原精确不透明周期及原目标仍为可领候选（不要求仍排首位）。Ready仅允许本地转换，原账本不变。
- 协调器新增`MarkInFlightIfStillEligible`：同一合作租约读实际账本→纯门禁；拒则Rejected原原因保留真实Pending不写，过才MarkInFlight→共享Persist结构回读→Applied `cyclic-note-attempt-inflight`；坏/占用不可用，IO失败保持原Pending。原低级MarkInFlight仍在，本入口不发送、不自动调用。3新Rules+3新Game真实临时目录测试覆盖重排、错批周期、陈旧目标、其他终端冲突、外部租约、ReadOnly失败及恢复后成功，并验证门后仍可证据确认。最终完整实跑Rules648+Game220=868，零警告错误。没有真实Host/发送；门拒Pending仍阻断且无取消API，不是奖励或授权。

## 当前实现进度（round196）

- 新增纯`CyclicNoteRewardClaimPreparationRules.Evaluate`，复用派发资格复核但仅接受真实InFlight；通过后从实际条目Key返回惰性`CyclicNoteRewardClaimRequest(AttemptId,BatchId,TaskId,PeriodKey)`，不是JSON线协议、发送命令或授权令牌。协调器新增只读`PrepareRewardClaimRequest`，同一合作租约读实际账本返回Prepared/Rejected/Unavailable（相应Request与当前Ledger）；不写盘不改状态不发送。
- 3新Rules+3新Game真实临时目录测试：正证精确字段且重复调用/新实例无副作用、默认关/陈旧目标/错批周期/null/坏账/外租约/Pending/终态全不生请求、ReadOnly仍可准备但真实确认写失败保持InFlight且恢复后才Confirmed。最终重建完整实跑Rules651+Game223=874零警告错误。仍只是短暂只读准备视图，可重复取得，不是一次性发送证明；无真实Host/RPC/签名/回执或奖励到账。

## 当前实现进度（round197）

- 新增纯`CyclicNoteRewardClaimWireRules.BuildArgument`，复用准备资格，仅实际可领InFlight生成惰性接口名`gs.actCyclicNote.recvTaskRwd`及紧凑参数JSON，恰含batchId/taskId两整数键；本地AttemptId与PeriodKey不写入、不签名不加token、不发送不写盘。协调器`PrepareRewardClaimArgument`同合作租约只读实际账本返回Ready/Rejected/Unavailable及相应Ledger/本地Request/接口/参数，失败无接口或参数泄漏。
- 3新Rules+3新Game真实临时目录测试覆盖精确JSON形状、重排、全部负例/外租约/坏账/Pending/终态不输出，以及ReadOnly可读出精确参数但真实证据确认仍写失败且恢复后才Confirmed。最终Release重建完整实跑Rules654+Game226=880，零警告错误。仍仅本地文档形状视图，不是签名请求帧或发送证明；无真实Host/RPC/响应/回执/到账，无授权。

## 当前实现进度（round198）

- 尝试账本新增终态`Abandoned=6`（round198初稿曾用v1写phase6；经round199版本修正为含Abandoned用v2，v1明确拒绝它。无自动迁移，旧构建不识别v2，不能直接回滚兼容）。纯`AbandonPending`仅对真实Pending且调用方明确确认neverDispatchedConfirmed=true才单向写终态；不是未决、不参与Outcome/Settle/Resolve，同Key永久粘滞，不可撤回可能已派发意图或清Unknown。协调器`AbandonPending`合作租约实际读→规则→写回读；拒绝保留原Pending，真实ReadOnly失败不伪终态，恢复后重试成功。
- 准入仍对Confirmed/BusinessRejected碰撞整批拒绝，但永久过滤显式Abandoned目标；全候选被过滤则`no-unattempted-candidate`拒绝，其他批次周期不变，因此其他同批候选仍可门禁准备（但Abandoned自身永不复活）。3新Rules+3新Game真实临时目录测试覆盖phase6持久回读、无重新激活、过滤后实际协调器预留id8/task33、只读失败及坏账占用。最终完整实跑Rules657+Game229=886，零警告错误。仍只是显式本地放弃，不自动发生、不撤回外部请求，无Host/RPC/到账或授权。

## 当前实现进度（round199）

- 账本Codec版本化修正取代round198初稿：无Abandoned的旧状态保持原v1精确编码；含Abandoned一律写v2（version2、phase6）。解码只接受1或2，其他报version-unsupported；v1夹带Abandoned报state-invalid，v2只接受合法阶段1至6，phase7仍invalid。v2仅旧阶段读回后canonical写回v1。
- 2新Rules版本测试更新原Codec/Abandonment探针；本轮Release重建完整实跑Rules659+Game229=888，零警告错误。无自动迁移/降级兼容或跨进程持久性增强，仍仅本地账本格式纠偏，不改变奖励/发送/Host/RPC/授权。

## 当前实现进度（round200）

- 新增`CyclicNoteRewardClaimEvidence`及`CyclicNoteRewardClaimEvidenceCodec`：前者是(AttemptId,Key,Before,After,独立证据声明,排他归因声明)不可变本地规范化证据包；后者v1 canonical JSON无损编码九键（含嵌套前后快照）。只校验结构、键正、批次绑定、恰三合法槽等，不要求可信标志为true、不验证来源/独立/归因、不决定确认；无效输入返回空结果并区分json/schema/version/state原因。
- 3新Rules测试覆盖特殊字符周期与false/true声明/不受信事实往返、所有主要坏结构与版本/事实/重复槽拒绝、反射仅两Codec方法。最终Release重建完整实跑Rules662+Game229=891，零警告错误。尚无证据FileStore/租约/协调器审计接线或原始服务端采集；保存成功不是可信证据、到账、重试许可或权限。

## 当前实现进度（round201）

- 新增`CyclicNoteRewardEvidenceFileStore`：显式路径规范化证据旁车单文件；Read/Missing/Valid/Invalid，坏文件不修；Write经Codec结构验证、无BOM UTF8写临时文件WriteThrough/Flush/覆盖Move/清tmp，失败保留旧包且无锁自动取得。可选`.lock`合作租约非等待不强制，与尝试账本锁分开，不构成跨文件事务。只存结构证据，不验证真实性、不改账本、不决定确认/授权。
- 3新Game真实临时目录测试覆盖无BOM规范往返与新实例回读、无效输入/坏文件/版本/目录目标拒且不修原文、真实外租约占/释放及ReadOnly失败保旧包恢复后成功。最终完整实跑Rules662+Game232=894，零警告错误。仍无Coordinator审计接线/历史/与账本原子提交，编码或保存成功不等于可信证据/到账/重试许可。

## 当前实现进度（round202）

- 新增纯`CyclicNoteRewardClaimEvidenceRules.Evaluate(ledger,evidence)`：证据须结构有效且AttemptId存在，完整Key（Batch/原不透明Period/Task）与实际条目相等；仅真实InFlight用Evaluate、真实Unknown用EvaluateUnknown，其他阶段不确认。严格证据门槛全部复用、不改账本不自动结算。
- 协调器新增只读`ReviewRewardClaimEvidence(evidence)`：同合作租约读实际账本→纯评审返回Confirmed/NotConfirmed并携带实际Ledger与传入Evidence，或Unavailable原因/null；不写账本/证据、不自动读旁车或确认。3新Rules+3新Game真实目录测试覆盖真实InFlight、Unknown、错键/阶段、旁车往返证据评审、只读、缺/坏/租约占。最终Release重建完整实跑Rules665+Game235=900，零警告错误。Confirmed仅本地证据评审，不是独立验证、到账、发送许可或授权；仍无真实采集/Host/RPC。

## 当前实现进度（round203）

- 协调器新增`ConfirmInFlightFromEvidence(CyclicNoteRewardClaimEvidence?)`重载：同一合作租约读实际账本→纯证据关联评审，仅结构有效且AttemptId与完整Key匹配真实InFlight、门槛全过才Settle为Confirmed并写盘结构回读Applied confirmed。未证Rejected原原因保原态；坏/占用Unavailable；真实ReadOnly写失败PersistenceFailed/null保持InFlight恢复后重试成功；不确认Pending/Unknown/终态、不解决Unknown、不自动归档/读旁车。
- 3新Game真实目录测试：真实旁车解码bundle确认仅一次且旁车不变、重复终态拒保持原文；无效bundle/错键/门槛/缺id/Pending全拒不改实际InFlight；外租约/坏账/缺失/ReadOnly失败及恢复重试。本轮完整重跑Rules665+Game238=903，零警告错误。Confirmed仅本地传入证据评审后的状态写入，不验证真实来源也不代表奖励到账或授权；无Host/RPC。

## 当前实现进度（round204）

- 协调器新增`ConfirmInFlightFromEvidenceAndArchive(evidence,evidenceStore)`：先整包绑定评审并持久确认账本；仅Applied后才写规范化证据旁车并Read规范字节核实，成功Archived。拒绝/不可用/账本写失败不触归档；真实ReadOnly旁车导致已确认但归档失败时单独ConfirmedArchiveFailed并保留已Confirmed Ledger与旧旁车，不回滚不自动重试，恢复后可直接归档。两文件顺序编排非原子。
- 3新Game真实目录测试：Archived后重调Rejected不重建旁车，无效/错键/门槛/Pending不建归档，外租约/attempts只读不归档，旁车只读真实部分成功+恢复写入。最终完整Rules665重跑+Game241=906，零警告错误。仍仅本地证据与归档，不验证权威/到账/授权，无Host/RPC。

## 当前实现进度（round205）

- 纯证据关联规则新增`EvaluateUnknown(ledger,evidence)`：结构有效证据须AttemptId与完整Key（Batch/不透明Period/Task）匹配实际Unknown，否则not-unknown；只对真实Unknown沿用原严格确认门槛与原因，原Evaluate评审保持。协调器新增`ResolveUnknownFromEvidence(CyclicNoteRewardClaimEvidence?)`重载，同合作租约读实际账本→纯规则，仅正证才ResolveUnknown为Confirmed写盘回读Applied unknown-resolved-confirmed；未证拒绝保原Unknown，坏/占用不可用，只读失败保Unknown恢复重试成功。不确认InFlight/Pending/终态、不自动归档旁车。
- 2新Rules+3新Game真实目录测试覆盖Unknown正证/错阶段/错键/无效bundle/门槛、旁车解码实际解决且旁车不变、重复终态拒、真实InFlight/Pending不误用及ReadOnly失败恢复。最终Release重建完整Rules667+Game244=911，零警告错误。仍本地调用方证据，不是独立验证、到账或授权，无Host/RPC。

## 当前实现进度（round206）

- 协调器新增`ResolveUnknownFromEvidenceAndArchive(evidence,evidenceStore)`：仅真实Unknown整包绑定解决并写回读Confirmed后再写规范化旁车并Read核实，成功Archived。非Applied映射原状态且不触归档；真实旁车只读导致已解决但未归档单列ConfirmedArchiveFailed，升级后直接补归档即可，不回滚不重试；重复/终态调用Rejected且不重建旁车。仍为两阶段非原子、不验证来源权威。
- 3新Game真实目录测试：Unknown正证Archived且删除旁车后重调不重建；null store/无效证据/错键/flags/InFlight/外租约均拒或不建归档；attempts只读无归档、旁车只读真实Confirmed+旧包保留且恢复直接写入成功。最终Release重建完整Rules667重跑+Game247=914，零警告错误。仍仅本地证据与归档，不到账、不授权，无Host/RPC。

## 当前实现进度（round207）

- 纯证据规则新增`EvaluateConfirmed`：仅结构有效、AttemptId/完整Key匹配真实Confirmed条目，通过仅在内存将该条投影为InFlight再复用原正证门槛（真实账本绝不回退）。协调器新增`ArchiveConfirmedEvidence(evidence,evidenceStore)`只读实际已Confirmed账本，核对后仅写旁车并读回规范值；成功Archived，其他阶段/错证拒绝不建归档，旁车失败ConfirmedArchiveFailed且不回滚已确认账本。只修归档，不重新确认、不恢复历史。
- 2新Rules+3新Game真实目录测试：Confirmed正证/各阶段与门槛；真实部分失败后恢复权限调用修复成功且账本bytes不变；未确认/无效/错键/缺id/外租约/坏账不建归档；旁车只读真实失败保旧包，恢复重试更新副本。本轮完整Rules669+Game250=919，零警告错误。仍本地非原子审计副本，不验证真实来源/不授权，无Host/RPC。

## 当前实现进度（round208）

- 公开既有证据Codec结构校验供Game复用，新增纯`CyclicNoteRewardEvidenceArchivePolicy.Evaluate`：空位可写；规范值相同则AlreadyExact不写；已有损坏包无论consent永不覆盖；已有不同有效包默认拒绝，仅显式allowOverwriteExistingDifferentEvidence=true才允许替换。
- `ArchiveConfirmedEvidence`默认套用该策略：不同/损坏旧旁车→ConfirmedArchiveFailed且不写，账本Confirmed和旧包保持；相同即使旁车ReadOnly也Archived no-op；仅空位、相同或明确同意替换可能写。其他归档编排入口未改变。2新Game策略与真实验证测试、更新修复测试显式同意；最终完整Rules669+Game252=921，零警告错误。仍本地非原子副本保护，无历史/防篡改/Host/RPC/授权。

## 当前实现进度（round209）

- 将覆盖策略推广至`ConfirmInFlightFromEvidenceAndArchive`和`ResolveUnknownFromEvidenceAndArchive`，两者增可选`allowOverwriteExistingDifferentEvidence=false`并与`ArchiveConfirmedEvidence`共用私有持久化尾部。默认拒绝不同有效旧包或损坏旧包，保留旧旁车bytes；相同包只读旁车仍Archived no-op；仅显式同意才替换有效不同包。
- 确认/解决账本先持久，归档被策略拒绝返回ConfirmedArchiveFailed但不回滚Confirmed；重复有序入口被阶段规则拒绝，恢复用已确认修复入口/人工处置。低层store.Write仍无条件写原语。2新Game工作流测试（两入口，覆盖默认保护、同意覆盖、只读同包no-op）及旧回归更新；最终完整Rules669+Game254=923，零警告错误。仍本地非原子保护，无历史/防篡改/Host/RPC/授权。

## 当前实现进度（round210）

- 三条归档编排入口共享尾部现在从策略读取到可选写入及回读核实全程持有证据旁车可选独占兄弟租约，串行化协作调用者。租约忙/不可用返回ConfirmedArchiveFailed（lock-busy/lock-unavailable）且不写；有序入口账本已Confirmed不回退，释放租约后可经ArchiveConfirmedEvidence恢复；低层store直接读写仍不参与锁。
- 新1项真实目录租约占用/释放恢复测试循环confirm/unknown与修复入口；最终完整Rules669+Game255=924，零警告错误。仍可选协作锁，非跨文件事务/强制锁/历史或真实性证明/授权。

## 当前实现进度（round211）

- 确认后/Unknown后归档在账本转换前只读复核证据；若旁车目录已存在且证据合格，先取得证据可选独占租约，忙/不可用返回Unavailable/lock-busy或lock-unavailable且实际账本保持InFlight/Unknown、无旁车写入；持有后贯穿账本转换与归档尾部复用，释放后可重试。目录缺失或验证失败保持原路径，避免持久化失败创建目录。
- ArchiveConfirmedEvidence仍先验证Confirmed后尝试证据租约，忙/不可用返回ConfirmedArchiveFailed但账本已Confirmed不回滚。更新租约占用/恢复测试并修复无目录副作用的既有断言；最终完整Rules669+Game255=924零警告错误。仍可选协作锁、目录预检与取得非原子，非跨文件事务/强制锁/授权。

## 当前实现进度（round212）

- 证据旁车store新增显式`QuarantineInvalid(destinationPath)`：持可选证据协作租约，只对解析失败等已确认损坏源执行不覆盖目标（overwrite:false）的File.Move到调用者指定新路径；SourceNotInvalid/DestinationOccupied/Unavailable/Failed原状保留，副本bytes不变、账本不变。人工隔离后可用真实Confirmed的ArchiveConfirmedEvidence归档到空位。
- 新1项Game真实目录测试覆盖锁忙、目标占用、非法参数、成功隔离与随后修复、有效/缺失源拒绝；最终完整Rules669+Game256=925，零警告错误。仍显式维护非自动恢复，不跨文件系统/跨文件原子/防篡改，无Host/RPC/授权。

## 当前实现进度（round213）

- 轮回故事协调器新增`MarkInFlightIfStillEligible(attemptId,policy,model,periodKey)`：同一账本协作锁下把唯一Pending条目投影移除后复用默认关闭的候选选择与尝试准入，要求该目标仍在候选、模型BatchId与原不透明Period精确匹配，才将Pending受保护转为InFlight并持久回读。
- 无效id/非Pending/禁用或不合格模型/错key/目标不在候选/其他准入失败均Rejected且账本bytes不变。2项新Game真实目录测试覆盖成功一次、重复拒及各拒绝分支；最终完整Rules669+Game258=927，零警告错误。仍只本地意图守卫，无发送/回执/到账/授权。

## 当前实现进度（round214）

- 轮回故事抽取共享私有InFlightEligibilityGate，受保护的Pending→InFlight与新增只读`ReviewInFlightEligibility`复用同一候选/准入/key门槛。Review在账本协作租约下返回CyclicStoryInFlightEligibilityReview(Eligible,Reason,Ledger)，不写账本；锁忙或坏账本Ledger null，读到账本则附实际快照（即使不合格）。
- 新1项Game真实目录测试：Pending时Review合格/原bytes不变、默认关false、持租约Review lock-busy/null Ledger、释放Mark成功再Review not-pending。最终完整Rules669+Game259=928，零警告错误。仍本地资格只读视图，非授权或真实服务端证明；无Host/RPC/到账。

## 当前实现进度（round215）

- 轮回故事新增惰性`PrepareRewardClaimArgument(attemptId)`与结果`CyclicStoryRewardClaimArgumentStatus`/`CyclicStoryRewardClaimArgument(BatchId,OrderIdx)`；只读协作账本锁内仅对实际InFlight条目返回Ready和文档recvOrderRwd两字段及实际账本快照。Pending/终态/不存在/非法id均Rejected，锁忙或坏账Unavailable且无参数；不改文件、不签名不发送。
- 2项Game真实临时目录测试覆盖Ready字段/零写、各拒绝原因、租约忙/释放及终态后拒绝；最终完整Rules669+Game261=930，零警告错误。仍仅本地惰性视图，无当前活动真实性/库存/额度验证，无Host/RPC/到账/授权。

## 当前实现进度（round216）

- 奖励参数新增4参数新鲜资格重载`PrepareRewardClaimArgument(attemptId,policy,model,periodKey)`：只读协作租约内仅实际InFlight，复用当前候选/准入（投影移出本条）与原Batch/Period精确匹配才Ready返回文档BatchId/OrderIdx和实际账本；默认关、非候选、错key、非InFlight均Rejected附实际账本/null参数，锁忙或坏账Unavailable/null。仍零写不签名不发送不结算，原单参数惰性视图不变。
- 新1项Game真实目录测试覆盖Ready零写、Pending/禁用/剔除/错Period/Batch/id/锁忙拒绝且bytes不变；最终完整Rules669+Game262=931零警告错误。仍本地调用方模型视图，非权威/库存/授权或到账。

## 当前实现进度（round217）

- 故事新增只读`ReviewInFlightContinuation(attemptId,policy,model,periodKey)`返回`CyclicStoryInFlightContinuationReview(Eligible,Reason,Ledger)`：协作账本锁内仅实际本地InFlight且候选、移除本条后的准入、原Batch与不透明Period精确匹配才Eligible，始终不写文件；不合格附实际账本，忙或坏账Ledger null。四参数奖励参数视图复用同判定，原行为/原因不变。
- 1项新Game真实目录测试覆盖Pending、InFlight合格、默认关闭、错周期、不存在id、租约忙及bytes不变；最终完整Rules669+Game263=932，零警告错误。仍只读本地资格，不是签名发送/库存权威/授权或到账。

## 当前实现进度（round218）

- 无生产逻辑变更；为故事在途延续只读复核补边界回归：实际InFlight错Batch、目标被候选剔除、null模型均Eligible=false并附真实账本；实际Confirmed终态记not-inflight；真实损坏JSON账本false/null Ledger/原因，各路径bytes保持、无lock/tmp。
- 本轮Release重建零警告错误；完整Rules669+Game264=933通过。仍仅本地只读资格，无Host/RPC/发送/授权/到账。

## 当前实现进度（round219）

- 惰性奖励参数`CyclicStoryRewardClaimArgument`新增`ToDocumentedArgumentJson()`，用System.Text.Json仅输出文档recvOrderRwd两字段紧凑JSON（如`{"batchId":99,"orderIdx":0}`）；不加签名或协议额外字段，不读写文件/不签名/不入队/不发送，不改变任何Ready门槛。既有两参数测试补精确JSON断言。
- 本轮Release重建Game零警告；完整Rules669+Game264=933通过。仍本地规范表示，不证明真实服务端接受，无Host/RPC/回执/授权或到账。

## 当前实现进度（round220）

- 无生产规则变更；新增1项真实临时目录测试：真实预留/受保护InFlight的OrderIdx=1后，4参数新鲜参数Ready且惰性JSON精确为`{"batchId":99,"orderIdx":1}`，原单参数视图同参数、账本bytes不变且无lock/tmp，证明投影取实际Key非硬编码。
- 本轮Release重建Game零警告；完整Rules669+Game265=934通过。仍本地惰性文本，无签名/发送/授权或到账。

## 当前实现进度（round221）

- 新增纯本地`CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson`：严格解析仅两字段的惰性参数JSON对象，batchId必须正整数、orderIdx非负整数，属性可重排；空白/语法错/非对象/缺字段/额外字段/重复字段/错类型/越界分别返回false、null参数和稳定原因，不读写文件不发送不授权。
- 1项Game真实测试覆盖合法重排roundtrip及10种坏输入；实现初测发现字符串数值需先查JsonValueKind后已修正重跑。最终完整Rules669+Game266=935，零警告错误。仍仅本地惰性codec，非真实服务端接受证明；无Host/RPC/签名/发送/到账。

## 当前实现进度（round222）

- 无生产代码变更；新增1项JSON解析边界回归：最低有效batchId1/orderIdx0（含空白与属性重排）和long.MaxValue两字段可本地解析；负batchId、order超Int64、小数、尾随垃圾、尾逗号均false/null参数/稳定原因。
- 本轮Release重建Game零警告；完整Rules669+Game267=936通过。只是本地惰性结构边界，不证明真实协议接受或授权，无Host/RPC/发送/到账。

## 当前实现进度（round223）

- 惰性`CyclicStoryRewardClaimArgument`改为显式构造和带校验init属性/私有后备字段：`BatchId>0`、`OrderIdx>=0`在new及with更新均强制，非法值抛ArgumentOutOfRangeException；有效record相等、规范化JSON及严格解析兼容不变。修正了自动属性初始化只护构造却被with绕过的缺口。
- 新1项Game Fact覆盖有效/最大边界构造、三种非法构造、with非法赋值及解析器正例；最终完整Rules669+Game268=937零警告错误。仍本地惰性数据不变量，非真实协议授权，无Host/RPC/发送或到账。

## 当前实现进度（round224）

- 新增只读`ReviewDocumentedArgumentJson(attemptId,json)`：账本协作锁内先要求实际有效账本及条目InFlight，再严格解析既有JSON Codec；仅两字段精确匹配真实条目的BatchId/OrderIdx才Ready/matched返回解析Argument与原Ledger。值不符mismatch，parse错保留原稳定原因，Pending/缺失/非法id拒绝附实际账本，锁忙或坏账Unavailable/null。全程零写不签名不发送。
- 1项Game真实目录测试覆盖重排合法JSON匹配、错order/batch、坏JSON/额外字段、Pending/不存在id/非法id、持真实租约与bytes保持；最终完整Rules669+Game269=938，零警告错误。仍本地结构/Key匹配，非服务器协议接受/授权或到账，无Host/RPC。

## 当前实现进度（round225）

- 新增只读5参数重载`ReviewDocumentedArgumentJson(attemptId,json,policy,model,periodKey)`：同账本协作租约下要求有效账本、实际InFlight、严格JSON解析成功且两字段精确等于真实Key，再复用InFlightContinuationGate验证当前候选/移除本条后准入/原Batch与Period；全过才Ready/matched返回解析参数及实际账本，其余分别parse/mismatch/stale原因或Unavailable/null。
- 1项Game真实目录测试覆盖Pending not-inflight、真实InFlight匹配Ready零写、错周期/默认关/目标非候选/mismatch/坏JSON及租约忙恢复，全程bytes不变。最终完整Rules669+Game270=939，零警告错误。仍本地交叉校验，不授权/签名/发送或到账，无Host/RPC。

## 当前实现进度（round226）

- 无生产变更；新1项Game真实目录Fact锁定5参数JSON复核错误顺序：默认关闭策略下坏JSON仍invalid、错order仍mismatch（parse/Key先于政策）；不存在id99→not-found、id0→id-invalid均附真实InFlight/零写；真实Confirmed终态后合法JSON→not-inflight/null参数/实际终态且bytes不变。
- 本轮Release重建Game零警告；完整Rules669+Game271=940通过。仍只读本地校验，不证明服务器权威/库存或授权，无Host/RPC/发送/到账。

## 当前实现进度（round227）

- 故事惰性参数JSON Codec新增公开上限常量4096 UTF-16字符；TryParse在解析前先拒超长输入（false/null参数/cyclic-story-argument-json-too-long），不进入JsonDocument.Parse，上限内仍严格结构/整型/范围。新1项Game测试精确验证4096有效、4097拒绝。
- 本轮Release重建Game零警告；完整Rules669+Game272=941通过。仅本地解析资源边界，不代表真实协议限制或授权；无Host/RPC/发送/到账。

## 当前实现进度（round228）

- 无生产变更；1项Game真实目录测试验证长度限制经2参数及5参数只读JSON复核入口均返回Rejected/too-long/null参数/实际InFlight账本且bytes不变；合法JSON补空白恰4096时新鲜复核Ready/matched且bytes不变。
- 本轮Release重建Game零警告；完整Rules669+Game273=942通过。仍本地受限解析与只读行为，非真实协议/权威/授权，无Host/RPC/发送到账。

## 当前实现进度（round229）

- 惰性参数JSON序列化集中至`CyclicStoryRewardClaimArgumentCodec.SerializeDocumentedArgumentJson`，record.ToDocumentedArgumentJson委托它；null抛ArgumentNullException，仅输出规范batchId/orderIdx紧凑字段，无格式/行为变化。既有非零订单测试补序列化一致/null守卫。
- 本轮Release重建Game零警告，Game273+Rules669分开重跑全部通过（合并进程挂起已取消）；合计942，无写入/发送/授权变化。

## 当前实现进度（round230）

- 无生产变更；新增1项JSON规范化幂等与有效record with更新回归：重排带空白JSON→规范紧凑JSON→再解析同值/再序列化同串；with OrderIdx=13产生有效新记录、原记录不变，与独立构造同值Equal/GetHashCode相同。
- 本轮Release重建Game零警告；完整Rules669+Game274=943通过。仅本地惰性结构回归，无Host/RPC/发送/授权或到账。

## 当前实现进度（round231）

- 故事惰性参数Codec新增`TryNormalizeDocumentedArgumentJson(json,out normalized,out error)`：复用受限严格解析与规范序列化；成功返回规范紧凑JSON/error null，失败normalized null并原样传播parser稳定原因（含4096上限）。不改已有解析/序列化/Ready行为，不触文件网络不发送不授权。
- 1项新Game测试覆盖空白重排规范化、再次规范化幂等及null/坏JSON/数组/额外字段/负order/超长错误传播；最终完整Rules669+Game275=944零警告错误。仍本地惰性codec，无Host/RPC/签名发送/到账。

## 当前实现进度（round232）

- 无生产变更；扩展normalizer测试验证空白补齐至恰4096的合法JSON可规范化并收紧为紧凑串，4097立即false/null/too-long；原幂等/错误传播保持。Game仍275，Rules669完整重跑共944，零警告错误。仍本地受限惰性字符串处理，无文件/网络/授权/发送/到账。

## 当前实现进度（round233）

- 恢复惰性`CyclicStoryRewardClaimArgument.Deconstruct(out batchId,out orderIdx)`兼容API（Round223显式构造改造时遗漏）；映射自身带校验属性，有效with后解构新值且原值不变。构造/init校验、相等及JSON等不变。
- 1项新Game内存Fact验证tuple/显式解构与with更新；最终完整Rules669+Game276=945零警告错误。仅本地惰性值语义，不授权/发送/到账，无Host/RPC。

## 当前实现进度（round235）

- 重构去重：两套只读ReviewDocumentedArgumentJson共用私有MatchDocumentedArgumentJson核心（id/存在/InFlight/严格解析/精确Key），5参数版仅在核心Ready后追加InFlightContinuationGate。拒绝优先级、原因、参数null/实际账本、零写及4096上限传播保持；20项故事守卫测试全部通过。
- 本轮Release重建Game零警告；完整Rules669+Game276=945通过。仅本地只读校验重构，不新增发送/授权/到账或真实Host/RPC。

## 当前实现进度（round236）

- 无生产变更；扩展惰性参数JSON解析拒绝回归：重复orderIdx→order-invalid、boolean batchId→batch-invalid、null orderIdx→order-invalid，均false/null参数/稳定原因；既有成功与其他拒绝保持。Game仍276。
- 本轮Release重建Game零警告；完整Rules669+Game276=945通过。仅本地结构校验覆盖，不证明协议/授权，无Host/RPC/发送/到账。

## 当前实现进度（round237）

- 无生产变更；新增1项真实临时目录端到端本地流程测试：受保护进入InFlight→新鲜参数Ready与规范JSON→JSON复核Ready/matched→空白规范化同串再复核→不存在id结算拒绝bytes不变→显式结算Confirmed真实持久终态→终态后延续Review及Prepare均not-inflight且bytes不变；此前只读/参数步骤不变文件。
- 修正测试误把显式BusinessRejected当拒绝的假设，改用不存在id探针；最终Release重建零警告，完整Rules669+Game277=946通过。仅本地流程，不代表真实发送/库存/到账/授权，无Host/RPC。

## 当前实现进度（round238）

- 无生产变更；严格JSON拒绝表新增NBSP前缀→invalid、batchId指数1e2→batch-invalid、orderIdx=0.0小数→order-invalid，确认整数token严格形状不因数值等价放宽；既有合法和错误路径保持。
- 本轮Release重建Game零警告；完整Rules669+Game277=946通过。仍仅本地惰性codec结构测试，不证明真实协议/授权，无Host/RPC/发送/到账。

## 当前实现进度（round239）

- 无生产变更；normalizer既有Fact补整数最大边界：重排JSON两字段均9223372036854775807→true/error null/规范紧凑顺序batchId、orderIdx且完整十进制无指数或精度漂移。既有4096/错误原因/一致性保持。
- 本轮Release重建Game零警告；完整Rules669+Game277=946通过。仅本地惰性JSON表示，不证明真实服务器接受或授权，无Host/RPC/发送/到账。

## 当前实现进度（round240）

- 严格惰性参数JSON Codec增JsonDocumentOptions.MaxDepth=4（原默认64），与4096字符上限/唯一两标量整数字段共同约束输入；合法既有JSON行为保持，超深嵌套如四层数组值→invalid/null参数/error。新增深嵌套拒及浅额外对象字段仍unexpected-field测试，Game仍277。
- 本轮Release重建Game零警告；完整Rules669+Game277=946通过。仅本地解析防御上界，不代表真实服务端协议、授权或到账，无Host/RPC/发送。

## 当前实现进度（round241）

- 无生产变更；扩展MaxDepth=4边界回归：两层/三层嵌套数组字段在解析深度内，由类型检查拒为batch-invalid；四层嵌套数组由解析深度拒绝invalid。首跑误期三层invalid已按实际行为修正测试，既有合法/拒绝路径保持。
- 本轮Release重建Game零警告；完整Rules669+Game277=946通过。仅本地惰性codec深度语义测试，不证明协议/授权，无Host/RPC/发送/到账。

## 当前实现进度（round242）

- 无源码/测试变更；本轮对完整游戏解决方案MyGardenWorld.slnx（Rules/Game/Host/Cli）实际no-restore/no-incremental Release构建0警告0错误，随后dotnet test --no-build全解决方案汇总946通过/0失败/0跳过、两测试程序集均通过，与最近逐项目结果一致。
- 仅本地阶段核验；Host/Cli可构建不等于故事/便签已接真实传输/Host/RPC或实机到账。目标仍active，未完成。

## 当前实现进度（round243）

- 故事参数Codec公开MaxDocumentedArgumentJsonDepth=4并作为JsonDocumentOptions.MaxDepth的唯一常量来源（与4096字符上限并列）。既有边界测试补常量==4及三层数组类型拒绝batch-invalid/四层解析拒绝invalid，行为不变。
- 本轮对完整游戏解决方案实际no-incremental Release重建Rules/Game/Host/Cli零警告错误，随后dotnet test --no-build汇总946通过/0失败/0跳过。仍本地惰性解析上界，非真实协议/授权/发送到账，无Host/RPC接入证据。

## 当前实现进度（round244）

- 无生产变更；扩展协调器级JSON复核Fact在真实本地InFlight上验证深度边界传播：三层嵌套数组batchId→batch-invalid/null参数/附实际账本，四层→invalid/null参数/附实际账本；既有too-long/4096 valid和bytes不变保持。
- 本轮完整游戏解决方案Release构建成功、全测试汇总946通过/0失败/0跳过。仍本地只读惰性结构校验，不证明真实协议/授权，无Host/RPC/发送/到账。

## 当前实现进度（round245）

- 无生产变更；深度错误传播Fact补齐2参数复核：真实InFlight上三层嵌套数组batchId→batch-invalid/null参数/实际账本，四层→invalid/null参数/实际账本，bytes保持；5参数既有断言与too-long/4096合法Ready保持。
- 本轮实际完整游戏解决方案Release构建Rules/Game/Host/Cli零警告，全测试汇总946通过0失败0跳过。仍本地只读结构复核，不证明真实协议/授权，无Host/RPC/发送/到账。

## 当前实现进度（round247）

- 无生产变更；新增1项Game Fact验证TryNormalizeDocumentedArgumentJson：三层嵌套数组batchId→false/null/batch-invalid，四层→false/null/invalid，浅extra对象数组→unexpected-field；重排带空白合法JSON→true(99,4)规范紧凑。
- 本轮实际完整游戏解决方案Release重建Rules/Game/Host/Cli零警告，全测试汇总947通过0失败0跳过。仍本地惰性codec测试，无真实协议/授权/发送到账或Host/RPC。

## 当前实现进度（round248）

- 无生产变更；严格TryParse拒绝表补：合法两字段外extra为四层嵌套数组→解析阶段超深invalid（先于未知字段）；此前浅extra对象数组仍unexpected-field，其他合法/拒绝/传播保持。Game仍278。
- 本轮实际完整游戏解决方案Release重建Rules/Game/Host/Cli零警告错误，全测试947通过0失败0跳过。仍本地惰性codec结构边界，不证明真实协议/授权，无Host/RPC/发送/到账。

## 当前实现进度（round249）

- 无生产变更；normalizer既有Fact补过深未知extra四层数组→false/null/invalid（深度先于白名单）断言，浅extra仍unexpected-field，其余边界/合法规范化保持。Game仍278。
- 本轮实际完整游戏解决方案Release重建Rules/Game/Host/Cli零警告错误，全测试947通过0失败0跳过。仍本地惰性codec结构/错误传播，不证明真实协议/授权，无Host/RPC/发送/到账。

## 当前实现进度（round263）

- 新增评价-only Host 接线 `MyGardenWorld.Game.CyclicStory` + `MyGardenWorld.Host.CyclicStoryEvaluationHostComposition`：严格 canonical 账本整快照 Schema/Mapper、canonical JSON 载荷 Normalizer、仅 `mygarden.cyclicstory.ledger.evaluate` 的 Catalog、基于当前投影账本与注入 policy/read model/periodKey 的 PreconditionEvaluator、永不 Confirmed 的 Verifier。Host 组合仅注册配置/Schema/Normalizer/Catalog/Precondition/Verifier，**不注册 IStrategy、执行器、传输、协调器或文件存储**。
- 5 新 Host/Game 测试覆盖注册无策略、null/空白配置拒绝、Normalizer canonical 拒绝、Precondition 候选/禁用、Verifier 账本变化仍 NeedMoreEvidence。完整游戏解决方案 Release 构建 0 警告 0 错误，全测试 952 通过/0 失败/0 跳过（947+5）。仅评价接线，不发送、不写账本、不确认奖励；无真实传输/会话/回执/到账证据。

## 当前实现进度（round264）

- CyclicNote 评价-only Host 接线与 CyclicStory 对称：`MyGardenWorld.Game.CyclicStory` 新增 `CyclicNoteEvaluationContracts/Values/State/ObservationNormalizer/ActionCatalog/PreconditionEvaluator/Verifier`，`MyGardenWorld.Host.CyclicNoteEvaluationHostComposition` 仅注册配置/Schema/Normalizer/Catalog/Precondition/Verifier。账本投影用严格 canonical `CyclicNoteAttemptCodec`（v1/v2），参数为 `batchId/periodKey/taskId`，Precondition 基于当前投影账本与注入 `CyclicNoteRewardPolicy`/`CyclicNoteRewardReadModel`/periodKey 重新准入，Verifier 永不 Confirmed。**不注册 IStrategy、执行器、传输、协调器或文件存储**。
- 5 新 Host/Game 测试覆盖注册无策略、null/空白配置拒绝、Normalizer canonical 拒绝（含空账本 v2 非 canonical）、Precondition 候选/禁用、Verifier 关联账本变化仍 NeedMoreEvidence。完整游戏解决方案 Release 构建 0 警告 0 错误，全测试 957 通过/0 失败/0 跳过（952+5）。仅评价接线，不发送、不写账本、不确认奖励；真实传输/会话/回执/到账证据仍缺。

## 当前实现进度（round265）

- 权威回执证据模型（评价-only）：`CyclicStoryRewardReceipt`/`CyclicNoteRewardReceipt` 把回执建模为引擎 `EventUpdate`（事件 `mygarden.cyclicstory.ledger.reward-receipt` / `mygarden.cyclicnote.ledger.reward-receipt`，合同 v1）。Payload 恰 6 个唯一字段：`batchId`（>0）、`periodKey`（非空白）、`taskId`（便签，>0）或 `orderIdx`（故事，≥0）、`outcome`（`granted`/`rejected`）、`receiptId`（非空白）、`ledgerJson`（canonical 账本），且必须与被评价动作参数逐项一致。
- Verifier 判定：仅同 `ActionId`、观测 `Applied`/`AppliedNoChange` 的严格回执可确认；`granted` 须回执账本等于当前账本且已离开基线 → `Confirmed` + `AuthoritativeSuccess` proof；`rejected` 须回执账本等于基线且等于当前账本 → `Failed` + `AuthoritativeRejection` proof。畸形/冲突（granted 与 rejected 并存）/陈旧（回执账本不等于当前）/未关联/隔离的回执均不确认；本地账本变化仍只是 `NeedMoreEvidence`。`UnexpectedlyChangedPaths` 非空时回执不确认。
- 20 新测试（聚焦 CyclicNote/CyclicStory 30 通过），完整游戏解决方案 Release 构建 0 警告 0 错误，全测试 977 通过/0 失败/0 跳过（957+20）。**回执只是观测内事件证据，不是真实服务器回包**：仍无传输、会话、发送、账本写回或真实奖励到账；不注册 IStrategy/执行器。

## 当前实现进度（round266）

- 回执原始 JSON 归一化（评价-only）：`CyclicStoryReceiptNormalizer`/`CyclicNoteReceiptNormalizer` 实现 `IObservationNormalizer`（`ReceiptNormalizer` 引用 v1），把原始回执 JSON 归一化为单条严格 `EventUpdate`：要求 `application/json`、严格 UTF-8、JSON 对象恰 6 个唯一字段（`batchId`/`periodKey`/`orderIdx` 或 `taskId`/`outcome`/`receiptId`/`ledgerJson`），整数字段须为 JSON 整数、字符串字段须为 JSON 字符串，再经 `CreateEventUpdate` 复核 outcome 与 canonical `ledgerJson`；畸形 JSON、重复/缺失/额外字段、坏 outcome、非 canonical 账本一律抛 `NormalizationException`，不做修复。归一化输出可直接进入 round265 Verifier 的回执判定。
- 18 新测试，完整游戏解决方案 Release 构建 0 警告 0 错误，全测试 995 通过/0 失败/0 跳过（977+18）。仍仅评价-only：真实服务器回包形状未实机验证；归一化不发送、不写账本、不注册执行器/传输。

## 当前实现进度（round267）

- Host 接入（评价-only）：`CyclicStoryEvaluationHostComposition`/`CyclicNoteEvaluationHostComposition` 各注册 ReceiptNormalizer（位于账本 Normalizer 之前，`GetRequiredService<IObservationNormalizer>` 仍返回账本归一化器）。2 个 Host 端到端测试：DI 解析 ReceiptNormalizer 归一化原始回执 JSON → 构造 `Applied`、同 `ActionId` 的观测 → DI 解析的 `IActionVerifier` 判定 `Confirmed`（`AuthoritativeSuccess` proof）；组合仍无 `IStrategy`/执行器/传输/协调器。聚焦 12 通过，全测试 997 通过/0 失败/0 跳过（995+2）。仍无发送、账本写回或真实回包验证。

## 当前实现进度（round268）

- 回执确认账本采纳决策（纯决策、无 IO）：`CyclicStoryReceiptConfirmation`/`CyclicNoteReceiptConfirmation` 仅在 Verifier 结果 `Confirmed` 且含 `AuthoritativeSuccess` proof、回执 `TryRead` 严格匹配被评价目标且 `outcome=granted` 时采纳回执账本：回执账本与当前账本内容相等 → `AlreadyAdopted`，否则 → `Adopt`；`Failed`/无 proof/`rejected`/目标不符一律 `Reject`。该决策不写文件、不改账本，持久化由调用方决定。8 新测试，全测试 1005 通过/0 失败/0 跳过（997+8）。

## 当前实现进度（round269）

- 回执采纳持久化（仅本地账簿）：`CyclicStoryReceiptAdoptionStore`/`CyclicNoteReceiptAdoptionStore` 读文件账本（`Missing` 按 `Empty`；`Invalid` 或 IO 失败 → `Unavailable` 不写），经 round268 决策 `Adopt` 时经现有 `AttemptFileStore` 原子写回并读回内容校验（成功 `Adopted`），相等 `AlreadyAdopted`、拒收 `Rejected` 均不写。6 新真实临时目录测试，全测试 1011 通过/0 失败/0 跳过（1005+6）。仍不发送、不执行、不接传输/会话；不注册 IStrategy。

## 当前实现进度（round301 整改）

- 回执采纳整改（修正 round268/269 的采纳语义）：`CyclicStoryReceiptConfirmation`/`CyclicNoteReceiptConfirmation` 不再只看 `Confirmed` + 任一 `AuthoritativeSuccess` proof。新增 `ReceiptProofBinding`：证明须以版本化绑定串（`cyclic-receipt-binding:v1`，含 kind/批/周期/目标/receiptId/回执账本 SHA256 摘要）精确绑定被采纳回执，且 proof `ObservationIds` 非空并为结果 `SupportingObservationIds` 子集；契约类型不变，信任边界见 `ReceiptProofBinding` XML 文档。回执账本须为当前账本经 `SettleInFlight`/`ResolveUnknown` 到 `Confirmed` 的唯一合法转移（仅目标条目允许变化），相等账本仅当目标已 `Confirmed` 才 `AlreadyAdopted`，删除/回退/插条目/未确认相等/Pending 或 BusinessRejected 目标一律 `Reject`。
- `CyclicStoryReceiptAdoptionStore`/`CyclicNoteReceiptAdoptionStore` 改为同一合作独占租约内读→评→写/读回，租约忙→`Unavailable` 不写；`YzCallAttemptCoordinator`/`MailAttemptCoordinator`/`ExperienceGuardFollowStateCoordinator` 与只读 `YzCallReceiptEvaluator`/`MailReceiptEvaluator` 同样持单租约，`YzCallAttemptFileStore`/`MailAttemptFileStore`/`ExperienceGuardFollowStateStore` 新增 `TryAcquireExclusiveLease`。租约忙只读评价→`Indeterminate`。
- 独立负向测试 `CyclicReceiptRemediationNegativeTests` 35 个 + 4 个既有正向测试改写为绑定证明与 InFlight/Unknown 起点；Release 构建 0 警告 0 错误，全量 1147 通过（1110+37）。仍默认关、不发送、不确认真实到账。

## 当前实现进度（round358 审计整改）

- 信任边界（真实）：`ReceiptProofBinding.BindingDescription` 仅是验证器签发的描述性标签，调用方可公开计算，**不再作为采纳信任依据**（`IsBound` 已移除）。`CyclicStoryReceiptConfirmation`/`CyclicNoteReceiptConfirmation` 与 `CyclicStoryReceiptAdoptionStore`/`CyclicNoteReceiptAdoptionStore` 采纳时从原始 `Observation` 重验：`Applied`/`AppliedNoChange` + `ActionId` 链接 + 恰一不同严格回执 + `granted` + 回执账本为当前账本经 `SettleInFlight`/`ResolveUnknown` 到 `Confirmed` 的唯一合法转移；伪造的 `VerificationResult`/proof 不被采纳。`CyclicStoryVerifier`/`CyclicNoteVerifier` 以 `BindingDescription` 签发 `AuthoritativeSuccess`/`AuthoritativeRejection` proof，与采纳兼容（verifier→adoption 端到端测试）。**仍为本地声明模型**：无受信任签发者/真实授权、无发送、无真实到账确认；残余限制见 round358 审计整改结论。
- P1 账本上限：全部 `*AttemptRules` 的 `Reserve` 在条目达 `MaxKeptAttempts=500` 时失败关闭拒绝（`*attempt-ledger-full`），不再 `RemoveAt(0)`/`RemoveRange` 截断丢弃 `Pending`/`LockedUnknown`/`Rejected` 锁；满额时既有锁与 Pending 仍可结算，`AttemptLedgerFullFailClosedTests` 23 个覆盖。Release 构建 0 警告 0 错误，全量 1575 通过/0 失败。
