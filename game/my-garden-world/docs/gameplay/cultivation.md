# 新花培育：玩法要求与限制

> 状态：Draft（需求基线；round121起有默认关闭纯规则，尚未接入引擎执行）。依据：旧仓库（只读）`work/cultivation-start-line.mjs`、`work/cultivation-start-state.mjs`、`work/cultivation-start-reward.mjs`、`work/cultivation-recv-line.mjs`、`work/cultivation-recv-state.mjs`、`work/cultivation-recv-reward.mjs`、`work/cultivation-share-state.mjs`、`work/cultivation-share-reward.mjs` 及对应 `*.test.mjs`。旧文档/测试的实机结论属二手证据。通用底线见 `cross-cutting-rules.md`；分享奖励机制总述见分享文档。

## 1. 玩法是什么

【旧行为】新花培育是花房/培育系统中"用材料培育出新花、培育完成后领取成果、首次分享可领一次分享奖励"的链条，旧代码拆为三条独立链：

1. **开始培育**（`gs.cultivate.cultivate { flowerId }`）：旧文件头称"订单驱动新花培育线"——按顾客订单缺少的新花需求，在培育材料足够时安全开种。默认**关闭**、旧标注"未经实机验证"。
2. **领取培育成果**（`gs.cultivate.recv { flowerId }`）：培育完成后领取新花奖励。旧默认开启并标注"已实机验证"（二手证据）。
3. **培育分享奖励**（`gs.usr.share`，`shareId = 7`）：对已领取/已获得的新花发起分享领取奖励；默认开启、旧标注已实机验证（二手证据）。奖励本身由分享域文档规定，本文只定边界。

## 2. 自动化范围与非目标

**范围内**：读取培育同步状态，识别"订单需要且材料足够"的新花并在日额度内开种一次；识别"可领取"的培育成果并在每轮上限内领取一次；分享链只在账本与门禁边界内触发一次分享请求。

**非目标**：
- 不购买培育材料、不加速培育、不花元宝、不自动选择付费道具；`cultivation-start-line.mjs` 明确"只调 `gs.cultivate.cultivate`；不买材料、不加速、不发 `recv`"。
- 不把不满足订单需求的新花拿去开种；不在结果不确定时重发。
- 不做分享奖励的通用机制（视频/CDKey 等）；培育成功/领取成功不自动触发分享，需要分享域独立门禁。

## 3. 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| C-01 | 开种只调用 `gs.cultivate.cultivate`，参数 `{ flowerId }`（正整数，来自同步与订单需求）；不传材料、数量或加速参数 | 必须 | `work/cultivation-start-state.mjs`、`work/cultivation-start-reward.mjs`、`work/cultivation-start-line.mjs` |
| C-02 | 开种是订单驱动：只在某 `flowerId` 是当前顾客订单缺少的新花需求、且该花培育所需材料在权威库存中足够时考虑；任一不成立不发请求 | 必须 | `work/cultivation-start-reward.mjs`（文件头、判定函数）、`work/cultivation-start-line.mjs` |
| C-03 | 开种额度：`CULTIVATION_START_MAX_PER_ROUND = 1`、`CULTIVATION_START_MAX_PER_DAY = 3`；达到任一上限不发请求 | 必须 | `work/cultivation-start-state.mjs` |
| C-04 | 开种失败冷却 `CULTIVATION_START_FAILURE_COOLDOWN_MS = 30 * 60 * 1000`（30 分钟），冷却期内同一账号不发开种请求；业务失败才进入冷却，不确定保持 pending 阻塞 | 必须 | `work/cultivation-start-state.mjs` |
| C-05 | 开种日期窗 `CULTIVATION_START_DAY_WINDOW_MS = 24 * 60 * 60 * 1000` 滚动 24 小时（或旧日键，待核实）；成熟安全边际 `CULTIVATION_START_MATURITY_SAFETY_MARGIN_MS = 2 * 60 * 1000`（2 分钟）用于时间估算，不得用其提前领取 | 必须 | `work/cultivation-start-state.mjs` |
| C-06 | 开种默认开关：环境键 `AUTO_ORDER_CULTIVATION`，`CULTIVATION_START_DEFAULT_ENABLED = false`、`CULTIVATION_START_REAL_MACHINE_VERIFIED = false`；新实现默认关闭，只能在新程序实机验证后开放 | 必须 | `work/cultivation-start-state.mjs`、通用规则 |
| C-07 | 领取只调用 `gs.cultivate.recv`，参数 `{ flowerId }`；只对同步状态显示"培育完成可领取"的新花发起，不对培育中/已领取/不存在的新花发起 | 必须 | `work/cultivation-recv-state.mjs`、`work/cultivation-recv-line.mjs`、`work/cultivation-recv-reward.mjs` |
| C-08 | 领取额度与开关：每轮最多 `CULTIVATION_RECV_MAX_PER_ROUND = 1`；失败冷却 `CULTIVATION_RECV_FAILURE_COOLDOWN_MS = 30 * 60 * 1000`；环境键 `AUTO_CULTIVATION_RECV`；旧默认 `CULTIVATION_RECV_DEFAULT_ENABLED = true` 且 `CULTIVATION_RECV_REAL_MACHINE_VERIFIED = true`；新实现仍默认关闭直到新程序实机验证 | 必须 | `work/cultivation-recv-state.mjs`、通用规则 |
| C-09 | 领取回包成功不等于到账：需观察到服务端培育状态变为已领取/槽位释放，且对应新花或奖励入账；仅在回包里看到奖励数值不确认 | 必须 | 通用规则；旧代码合并回包属【旧行为】 |
| C-10 | 开种/领取回包超时、断线、进程崩溃：保留 pending 不确定，重启只读同步，不重发；pending 计入额度 | 必须 | 通用规则；`work/cultivation-start-reward.mjs`（"崩溃恢复 pending"）、`work/cultivation-recv-reward.mjs` |
| C-11 | 本地尝试记录只作节流与证据，上限 `300` 条（`CULTIVATION_*_MAX_KEPT_ATTEMPTS`）只限制旧文件大小，不是业务额度 | 必须 | `work/cultivation-start-state.mjs`、`work/cultivation-recv-state.mjs` |
| C-12 | 三条链彼此独立：开种成功不自动调用领取；领取成功不自动发分享；旧适配层 "不买材料、不加速、不发 recv" | 必须 | `work/cultivation-start-line.mjs`、`work/cultivation-share-state.mjs` |
| C-13 | 分享状态边界：分享接口 `gs.usr.share`，`CULTIVATION_SHARE_ID = 7`、`ext = { opType: 1, id: flowerId }`、设置键 `claimCultivationShareReward`、每日上限 `3`、每轮最多 `1` 次、失败冷却 `30` 分钟、默认开启且旧标注已实机验证（二手证据）；新实现默认关闭，分享奖励领取规则由分享文档规定 | 必须 | `work/cultivation-share-state.mjs`、`work/cultivation-share-reward.mjs` |
| C-14 | 分享去重：同一新花当日已分享/已领奖、当日到 3 次上限、本轮已有 1 次、开关或设置关闭时不发 `gs.usr.share`；回包成功但奖励账本未确认时保持 pending，不重发 | 必须 | `work/cultivation-share-state.mjs`、`work/cultivation-share-reward.mjs` |
| C-15 | 时间与日切以服务端同步为准；时钟不可信时暂停开种/领取/分享写请求 | 必须 | 通用规则 |

## 4. 协议与数据

| 动作 | 接口 | 参数 | 成功证据 |
|---|---|---|---|
| 开始培育 | `gs.cultivate.cultivate` | `{ flowerId }` | 同步培育状态出现该花培育中，材料库存相应扣减 |
| 领取培育成果 | `gs.cultivate.recv` | `{ flowerId }` | 同步中该花领取状态变化（可领→已领/完成）、新花或奖励入账 |
| 培育分享奖励 | `gs.usr.share` | `{ shareId: 7, ext: { opType: 1, id: flowerId } }`（旧形态） | 奖励账本/领取状态以分享域文档为准 |

**同步与配置**：培育状态字段名、已完成可领取的判定字段见 `work/cultivation-recv-state.mjs`、`work/cultivation-recv-reward.mjs`；订单缺花需求来自订单同步（旧 `cultivation-start-reward.mjs` 读取订单状态与培育配置）；开种材料需求来自培育配置表。旧本地状态目录约定：`cultivation-recv-rewards/<profileId>.json` 等（见 `work/cultivation-recv-state.mjs`、`work/cultivation-first-share-*` 同类 注释）；环境变量 `AUTO_ORDER_CULTIVATION`、`AUTO_CULTIVATION_RECV`、`CULTIVATION_START_STATE_PATH`、`PROFILE_ID`、`PROFILE_SETTINGS_PATH`，以及分享设置键 `claimCultivationShareReward`。

## 5. 默认值、开关、依赖与排序

| 项 | 开种（cultivate） | 领取（recv） | 分享（share） |
|---|---|---|---|
| 接口 | `gs.cultivate.cultivate` | `gs.cultivate.recv` | `gs.usr.share`（shareId 7） |
| 环境键 | `AUTO_ORDER_CULTIVATION` | `AUTO_CULTIVATION_RECV` | 设置键 `claimCultivationShareReward` |
| 旧默认 | 关闭（`false`） | 开启（`true`） | 开启（`true`，旧标注实机验证） |
| 每轮上限 | 1 | 1 | 1 |
| 每日上限 | 3 | 旧状态未列出日上限→以 `work/cultivation-recv-state.mjs` 实读为准【待核实】 | 3 |
| 失败冷却 | 30 分钟 | 30 分钟 | 30 分钟 |
| 状态版本 | 1 | 1 | 见 `work/cultivation-share-state.mjs` |
| 新实现默认 | 关闭 | 关闭（验证后按旧默认开启） | 关闭（奖励规则见分享文档） |

**依赖与排序**：先读订单与培育同步（只读）→ 开种判定（订单缺花 + 材料足 + 额度/冷却）→ 领取判定（可领取 + 额度/冷却）→ 分享判定（已获得可分享新花 + 日额度/去重）。开种与领取在旧代码是两条独立入口（开种线不调用 `recv`），新实现同样解耦。

## 6. 失败、恢复、幂等

- **业务失败**：进入该链 30 分钟失败冷却，期间不发该链写请求；不影响其它链。
- **超时/断线/崩溃**：保留 pending，不重发；重启只读同步；pending 占用当轮/当日额度；不确定不转化为失败冷却后的自动重试。
- **重复同步**：培育状态已是"培育中/已领取"时不再触发开种/领取；奖励已确认则分享账本保持已结算。
- **幂等键**：开种与领取以 `flowerId` 为自然键，同一 `flowerId` 同一状态不重复请求；分享以当日 + `flowerId` 去重，每日最多 3 次。
- **无回读循环**：旧实现每轮最多 1 次请求 + 两阶段落盘；新实现同样单轮单次。

## 7. 在 Synvanta 里的纯 C# 落点（计划）

- 领域纯函数：`CultivationStartPolicy`（订单缺花需求 × 材料库存 × 额度 × 冷却）、`CultivationRecvPolicy`（可领取判定与额度）、`CultivationSharePolicy`（去重、日额度 3、每轮 1）。
- 协议：`gs.cultivate.cultivate`/`gs.cultivate.recv` 的 `{flowerId}` DTO；分享参数由分享域提供构造器。
- 动作：`StartCultivationAction`、`ReceiveCultivationRewardAction`；分享动作归分享域，本域只提供"培育来源事件"。
- 账本：三条链各自独立的日额度/冷却/pending 台账（不合并、不继承旧 JSON 格式）。
- 依赖：订单域只读需求、背包/材料读取器、时间权威、引擎动作槽与意图日志。

## 8. 验收要求

1. **开种订单驱动**：构造无订单缺花需求、材料不足、或非缺花新花时，开种请求数为 0；仅当缺花且材料足时才允许。
2. **开种额度**：同轮第 2 次开种被拒；当日已开种 3 次后第 4 次被拒；30 分钟失败冷却内请求数为 0。
3. **开种默认关闭**：新实现默认配置下即使条件全满足也发 0 次 `gs.cultivate.cultivate`。
4. **领取门禁**：培育未完成/已领取/不存在时 `gs.cultivate.recv` 请求数为 0；单轮最多 1 次；失败后 30 分钟内不再发。
5. **到账确认**：领取回包成功但同步状态未变时保持不确定、不记成功；观察到状态变化与奖励入账才确认。
6. **崩溃不重发**：发送后记账前崩溃，重启只读同步，对该 `flowerId` 零重发，pending 计入额度。
7. **链间解耦**：开种成功后同轮不自动调用 `recv`；领取成功后未通过分享门禁时不发 `gs.usr.share`。
8. **分享边界**：当日同一花已分享、当日满 3 次、本轮已有 1 次、或设置关闭时 `gs.usr.share` 请求数为 0；分享参数 `shareId = 7`、`ext.opType = 1`、`ext.id = flowerId` 与旧状态模块一致。
9. **分享默认关闭与奖励归属**：新实现分享默认关闭；奖励确认以分享域验收为准，本域不重复实现发放。
10. **数值单测**：开种 `1/3/30min/2min/24h/300`、领取 `1/30min/300`、分享 `1/3/30min` 与旧源码常量一致。

## 8.1 已落地（round347）

- `MyGardenWorld.Host/CultivationAttemptHostComposition.cs`：培育尝试账本 Host 组合，仅注册配置与 `CultivationAttemptFileStore` 单例；不注册 IStrategy/执行器/传输/回执发送，不发送。

## 9. 未验证与待确认

- **开种判定细则**：订单"缺花"的具体口径（哪类订单、需求缺口计算、是否考虑已有培育中同花）、材料需求字段与"足够"的阈值来自 `work/cultivation-start-reward.mjs`，本文未逐行复核【待核实】。
- **领取的可领判定字段与每日上限**：`work/cultivation-recv-state.mjs` 常量中未见日上限，旧实现可能只限每轮 1 次；需逐行复核【待核实】；培育奖励内容（是否含随机物）【待实机确认】。
- **成熟安全边际 2 分钟的用途**：旧状态模块常量，本文未确认它用于开种展示估算、领取预判还是冷却；不得据此提前领取。
- **日窗语义**：`CULTIVATION_START_DAY_WINDOW_MS = 24h` 是否滑动窗口还是日键换算，【待核实】。
- **分享奖励机制**：`gs.usr.share` 的 `ext` 精确结构、`CULTIVATION_SHARE_DAILY_LIMIT = 3`、冷却与默认值的完整实现见 `work/cultivation-share-*.mjs` 与分享文档；本文只取状态模块暴露常量，奖励领取本身不在本文范围。
- **"已实机验证"标注**（领取、分享的 `REAL_MACHINE_VERIFIED = true`）：只是旧源码/旧测试声明，属二手证据【待实机确认】，不构成新实现的验证结论。
- **旧默认开启结论**：新实现全部默认关闭。

## 当前实现进度（round121）

- 已落地仅纯Rules：`CultivationStartEligibilityRules`与`CultivationRecvEligibilityRules`，各自Policy默认关闭；显式开仅返回内部further-checks-candidate，不发请求。开种显式订单需缺新花、材料足够、新鲜快照/受信钟、本轮<1/今日<3、无未决与失败冷却边界；接取需快照/受信钟/服务观察明确Ready、本轮<1、无未决/失败冷却边界。
- 3新Rules测试，本轮重建后完整实跑Rules515+Game123=638通过。无订单/材料/同步真实读取、无耐久账本/跨轮协调/配置、无Game/Host策略、无发送或到账验证；培育分享仍只另有通用ShareRewards纯边界，未接入本域。

### round122 增补

- 新增纯 `CultivationFailureCooldownRules`：按链独立 `CultivationFailureCooldown` 值；仅显式RecordBusinessRejection把30分钟饱和until取较晚，Unknown不能调用；过期IsBlocked不再阻但不自动清，仅RecordAuthoritativeSuccess清。错误值/非正钟fail-closed。3新Rules测试；本轮重建完整实跑Rules518+Game123=641。无耐久存储/真实结果分类/自动接线或发送，Start/Recv资格仍由调用方显式给冷却事实。

### round123 增补

- 纯 `CultivationCooldownCodec`/`CultivationCooldownLedger(Start,Recv)`：v1严格三字段JSON，两条独立链冷却；empty/语法/形状/版本/语义分类拒，仅有效值可Serialize。3新Rules测试；本轮重建完整实跑Rules521+Game123=644。仅编解码，无Store/持久锁/恢复/证据分类/自动资格接线/发送。

### round124 增补

- Game纯存储 `CultivationCooldownFileStore`：显式路径读Missing/Valid/Invalid（codec错误保留，坏文件不覆盖），Write严格验证+CreateNew临时文件WriteThrough/Flush(true)后Move，可选合作.lock租约（Write不自动取锁/不强制互斥）。2新Game真实临时目录测试；本轮Game完整125实跑通过，Rules521未改未重跑（上轮实跑），总646。无自动协调/业务分类/资格接线/Host/发送或真实拒绝证据。

### round125 增补

- `CultivationCooldownCoordinator`显式调用业务拒/权威成功：可选OS独占.lock内读Missing=两空/Valid/Invalid不覆，按Start或Recv仅改指定链，纯拒绝不写，无变化不建文件，有变化Write→Readback完全相等才Applied；IO失败/回读不符Unavailable以外的不宣称成功状态，不重试。非法链无目录，忙/坏文件不写，过期不自清、仅显式成功清。3新Game真实临时FS测试；本轮Game完整128实跑通过，Rules521未改未重跑（上轮实跑）总649，零警告错误。仅显式调用非自动证据分类/资格接线/Host/发送；无掉电保证/故障注入。

### round126 增补

- Game `CultivationCooldownReadOnlyPreflight.EvaluateStart/EvaluateRecv`只读组合显式双链冷却文件与默认关纯资格：Missing两空、Invalid不评估不覆写，以命名链持久值覆盖调用方失败冷却声明；各链独立，到期不自动清、显式权威成功才清。3新Game真实临时FS测试；本轮Game完整131实跑通过，Rules521未改未重跑（上轮通过）总652。读取不持锁非原子，仅本地保存值非真实业务事实；无自动预留/预算/证据分类/Host发送，候选非授权。

### round127 增补

- 纯内存 `CultivationAttemptRules`：链独立状态含本轮/今日次数、pending目标/phase；Reserve消费一次，仅InFlight可结算，Confirmed/BusinessRejected留占额，Unknown残留阻止所有操作；显式RollRound仅无未决终端后清本轮保今日，RollDay仅Idle清日。开种每日3，接取不擅自设每日限。3新Rules测试；本轮重建完整实跑Rules524+Game131=655通过，零警告错误。仅本地状态，无持久/真实时钟翻转/证据/自动资格接线/Host发送，非授权。

### round128 增补

- 纯 `CultivationAttemptCodec` v1严格6字段JSON（version/kind/attemptsToday/attemptsThisRound/pendingFlowerId/phase），两链六相位往返；分json-empty/invalid、schema（含未知重复、类型、范围）、version-unsupported、state-invalid语义错误，Serialize仅有效态。3新Rules测试；本轮重建完整实跑Rules527+Game131=658，0警告错误。仅编解码，无文件Store/锁恢复/真实时间或证据/自动资格接线/Host发送，非授权。

### round129 增补

- Game `CultivationAttemptFileStore`显式路径Read三态（坏JSON保留具体错误不覆写），Write先AttemptRules/Codec验证再CreateNew临时文件WriteThrough/Flush(true)后Move，可选合作.lock租约互斥。2新Game真实临时FS测试；本轮Game完整133实跑通过，Rules527未改未重跑（上轮实跑）总660，0警告错误。无自动协调/回读/试验证据/资格接线/Host发送，非授权。

### round130 增补

- Game `CultivationAttemptCoordinator`：五个显式操作按Kind绑定，在可选合作.lock内Read→AttemptRules→Write→回读；Invalid不覆、Kind不匹配Unavailable、纯拒不写，无变化幂等不建文件，写失败/回读不相等不宣称成功。3新Game真实临时FS测试；本轮Game完整136实跑通过，Rules527未改未重跑（上轮通过）总663，0警告错误。无真实时间翻转/账号/证据分类/自动资格冷却接线/Host发送，roll仍显式声明非授权。

### round131 增补

- Game `CultivationAttemptReadOnlyPreflight.EvaluateStart/EvaluateRecv`只读组合显式尝试文件与默认关资格：Missing为对应链Empty/Invalid不评估不覆写/Kind不匹配不评估；加载态次数与pending存在覆盖调用方尝试声明，持久Pending/Unknown阻、Confirmed占本轮、RollRound清本轮保今日。3新Game真实临时FS测试；本轮Game完整139实跑通过，Rules527未改未重跑（上轮通过）总666，0警告错误。只读无租约非原子，未自动接冷却/证据分类/预留/Host发送，非授权。

### round132 增补

- `CultivationComposedReadOnlyPreflight`按命名链顺序只读组合冷却文件与尝试文件，分别覆盖失败冷却与尝试次数/pending后调用默认关纯资格；任一坏文件不评估不覆写，Start/Recv互不串链，缺失为空，默认禁/轮次/冷却边界仍生效。3新Game真实临时FS测试；本轮Game完整142实跑通过，Rules527未改未重跑（上轮通过）总669，0警告错误。两份读取非原子且无共同租约/预留/证据分类/Host发送，非授权。
