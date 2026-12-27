# 签到：玩法要求与限制

> 研究基线：旧仓库 `main`（提交 `7766d68`），旧代码核对版本 `541.0.24`。本文只描述可核查的旧行为与新项目要求，不构成真实游戏接入或发请求授权。旧证据来自 `work/sign-state.mjs`、`work/sign-config.mjs`、`work/sign-scan.mjs`、`work/sign-claim.mjs`、`work/sign-line.mjs`、`work/sign-claim-gate.mjs`、`work/automation-settings-defaults.mjs`；旧指南和 `*.test.mjs` 只作交叉参考。

## 1 玩法是什么

- 每日签到（`gs.sign.sign`，免费正常签到参数只有 `patchDay: null`）和累计签到档（`gs.sign.recvGradeRwd`，参数 `gradeIdx`）。累计档是到达天数后可领的固定奖励，不是每日签到动作的附属回执。

- 累计天数来自同步账本 `$usrTot.sign`：`doneCount + patches.length`；`gradeRecord` 保存已领累计档下标（从 0 起）。签到档位、天数与奖励读取 `c_sign` / `c_signReward` 配置，不能硬编码档位数量或奖励。

- 解锁门槛：`c_open.sys_sign.cnd=[['$mainTask','320001']]`，旧注释称对应主线索引 32（累计培育 6 种花）。未解锁不能靠发请求试探，详见第 5 节【待实机确认】。

- 七日签到、渠道首签、带补签天数的签到属于别的玩法：`gs.sign.sign_seven`、`gs.signType.*` 及 `patchDay>0` 均不进入本玩法动作清单。

## 2 自动化范围与非目标

【旧行为】存在两条互不相同的实现路径：

- `work/sign-state.mjs`：纯状态摘要，产生「每日签到 + 已到达且未领累计档」候选，**没有发请求、限额或持久账本**。

- `work/sign-claim.mjs`：旧领取轮的开关、每轮上限、去重键、10 分钟失败冷却和入口门槛；`work/sign-line.mjs` 由旧运行器注入追踪器。默认开关与上限的实现见下。

- `work/sign-scan.mjs`：只读对账入口，`requestAttempted: false`；`work/sign-claim-gate.mjs`：收紧的 sign-only 写闸，一次只允许一个今日免费签到，不允许累计档。两者不可混称为同一条已验证领取线。

【新项目非目标】不自动补签、不消耗元宝或道具换天数、不点七日/渠道/活动入口、不为了补全状态主动调用 `gs.sign.enterSign` 或其他探索性接口；不把配置奖励直接入账为到账证据。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| S-01 | 只允许白名单动作：每日签到 `gs.sign.sign {patchDay:null}`、累计档 `gs.sign.recvGradeRwd {gradeIdx}`；参数只能来自协议枚举与状态账本。 | 不得 | `work/sign-state.mjs` `SIGN_IFACES`/`buildPendingActions`；`work/sign-claim.mjs` `FREE_DAILY_SIGN_ARGS`、`CLAIMABLE_SIGN_KINDS` |
| S-02 | 任何情况下不得下发 `patchDay>0`；付费补签不属于自动化。 | 不得 | `work/sign-state.mjs` 顶部注释、`work/sign-claim.mjs` |
| S-03 | 只有账本存在、配置可得、今日明确未签（`signedToday===false`）才可生成每日签到；今日已签或时间不明均不发写请求。 | 必须 | `work/sign-state.mjs` `buildPendingActions`；`work/sign-claim.mjs` 注释与 `planSignClaimActions` |
| S-04 | 累计档仅当配置可得、`gradeRecord` 明确、`totalSignDays>=tier.day` 且下标未领时才能生成；任一不明不得猜下标或扫描领取。 | 必须 | `work/sign-state.mjs` `buildGradeTiers` |
| S-05 | 已领档不得重复领取；新周期归零规则必须沿用或明确拒绝落险，不能把服务端旧 `gradeRecord` 直接用于新周期。 | 不得 | `work/sign-state.mjs` `applySignState`：`signDay===1` 时旧计数与 `gradeRecord` 在派生视图按零处理【待实机确认周期边界】 |
| S-06 | 新实现先按只读扫描（sign-scan）取证；领取走独立、默认关闭、仅支持白名单与持久账本的闸门。 | 必须 | `work/sign-scan.mjs` `requestAttempted:false`；`work/sign-claim.mjs` 默认关闭说明；`work/sign-claim-gate.mjs` |
| S-07 | 发写前持久化意图，每个逻辑动作至多派发一次；超时/未知结果进入未决态，不得在重启或下一轮无证据重发。 | 必须 | `work/sign-claim-gate.mjs` 未决尝试阻塞；`cross-cutting-rules.md` |
| S-08 | 旧领取轮每轮默认最多 5 个动作（可配置）；失败后同动作冷却 10 分钟；冷却不等于允许重发未知结果。 | 必须 | `work/sign-claim.mjs` `DEFAULT_MAX_SIGN_CLAIMS_PER_ROUND=5`、`SIGN_CLAIM_FAILURE_COOLDOWN_MS=10*60*1000` |
| S-09 | 收紧闸门一次仅允许恰好一个 `dailySign`，跨进程/跨天去重键必须含业务日；未决尝试不清除、不开启下一轮。 | 必须 | `work/sign-claim-gate.mjs` `assertSignClaimOnlyActions`、`isSafeSignClaimOnlyQueueSnapshot`、`runSignClaimOnly` |
| S-10 | 奖励到账必须核验本次动作关联后的权威游戏状态/奖励账本；响应 `ok` 不是 `Confirmed`。 | 必须 | `cross-cutting-rules.md` 回包规则；旧领取代码与测试只能证明流程候选，不等于服务端最终账本 |

## 4 协议与数据

- 接口（只读/写区分参考旧常量）：`gs.sign.enterSign`、`gs.sign.sign`、`gs.sign.recvGradeRwd`、`gs.sign.sign_seven`、`gs.signType.enter`、`gs.signType.recv`；同步读取 `gs.usr.lazySync` 的 `$usrTot.sign`。后四者不得生成新自动化写动作。

- 状态键：同步 `$usrTot.sign`，旧实现也兼容 `usrTot.sign`、`$usrTot.usr.sign`、`usrTot.usr.sign` 包装路径；字段 `doneCount`、`patches`、`lTime`、`gradeRecord`、`cycle`、`bTime_cycle`、`ext.signMap`、`ext.signIds`。

- 派生：`signDay = doneCount + patches.length + 1`；`rawTotal = doneCount + patches.length`；展示/到达判断使用 `totalSignDays`。`signedToday` 为 `lTime` 对应的业务日与当前业务日相同；旧注释称客户端口径为本地自然日。

- 配置：`c_sign`、`c_signReward`、`c_signType`；配置缺失时只能只读报告，不能臆造档位。累计档旧文档注释示例为 `[7,14,21,28]` 天，但具体档位以读取的配置为准。

- 奖励不含经验道具 `2` 是旧源码注释中的配置归类结论，属于静态配置结论，不是到账实测；不得据此免除奖励账本的回归核对。

## 5 默认值、开关、依赖与排序

- 【旧代码开关】`work/sign-claim.mjs` 的 `resolveSignSettings`：`claimDailySignReward` 只有显式布尔 `true` 才开；累计档 `claimSignGradeReward` 跟随主开关，并只有显式 `false` 才关（主开关关时它强制关）。默认关闭，注释明确理由是接口未实机验证。

- 【旧实现冲突】`work/automation-settings-defaults.mjs` 把 `claimDailySignReward` 与 `claimSignGradeReward` 都列为 `true`，但 `work/sign-claim.mjs` 仍只认显式 `true`。这说明中心默认 UI 与引擎消费结果可能不一致，**不能只用 UI 默认值推断会发请求，也不能把旧 `true` 当批准开启**。旧 `dailySign` 周期是 `30 * 60 * 1000` 毫秒，注释称已签/已领会零请求早退。

- 【新实现要求】默认关闭两个领取写开关；扫描只读可用。开启累计档不得绕过每日主开关；UI、配置校验和消费端使用同一个投影。增加真实游戏适配、无写操作预检与新的实机证据后才可逐开关开放。

- 依赖：完整足够的登录同步签到账本、可用配置、已知账号/业务日、已持久化动作账本；旧领取轮另依赖主线解锁门槛 `320001`。旧 sign-only 闸门的同步与配置文件缺失即禁发。

- 排序【旧代码】：`work/sign-state.mjs` 先生成每日签到，再按配置档顺序生成累计档；`work/sign-claim.mjs` 按固定 `dailySign` 优先、`gradeReward` 次之并截断上限。新实现每日签到优先，累计档只在每日动作有明确终态或本轮不触发它时处理；每日结果未知时不得凭排名跳过而改领累计档。

## 6 失败、恢复、幂等

- 【旧行为】旧领取轮有按动作生成的去重键：动作类型、参数、业务日及签到状态摘要共同区分，目标是避免跨轮/跨周期误杀，也避免同轮重复。`claimed` 账本由调用方注入，是普通内存对象；只有调用方保存了状态才跨轮存在。不能把该注释直接当成跨进程持久化保证。

- 【旧行为】失败动作进入冷却至 10 分钟后，可用动作继续；session 过期、请求超时、经验保护停止与会话异常属于必须上抛/停止的情形，不能吞成『空结果再试』。成功口径需查看回执关联或权威状态，不能把发送当作已签。

- 【旧行为】收紧闸门使用独立持久状态目录 `sign-claim-gate`、状态版本 `1`：状态损坏、无路径、invalid profile、已有未 `CONFIRMED` 尝试均 `state-blocked` 且不发写；正常已签为 `skipped`，证据不足为 `blocked`。具体恢复人工处置方式未在本次读证中验证。

- 【新实现要求】动作账本以稳定账号引用 + 逻辑动作键隔离，先耐久落盘再发送；响应丢失进入 `Unknown`，只重读状态/回执。服务端已签则核对是否可收敛为本动作结果；无法关联时保持未决并阻断相关自动重试。冷却到期不把未知变成可重发。

- 【未知/异常】同步缺失、配置缺失、时间不可信、重复不一致、`gradeRecord` 缺失均 fail-closed；显示诊断原因，不写游戏。奖到账但回包缺失时不能仅由余额变化归因；没有幂等键证据禁止盲重放。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- 领域层：`SignRules`（纯函数先生成候选与拒绝原因）、`SignConfig`（奖励与档位解析/校验）、`BusinessTime`（业务日由时间权威提供，禁止散落本地时钟）。动作模型使用通用 `GameAction`/白名单声明与风险评估，不把游戏协议塞入通用引擎。

- 应用层：只读 `SignScanner` 消费观察快照；写侧 `SignClaimWorkflow` 只编排已批准动作、前置校验、持久意图、单次派发和证据归并；`SignLedger` 契约以稳定引用与动作键去重，存储放在游戏专属适配层。

- 依赖方向：玩法规则不依赖网络/数据库驱动；真实协议映射、时区、UUID、日志只在适配层。先用 Fake 夹具验证状态机；真实游戏写端默认禁用，直到完成下面验收与按规则记录的实机证据。

## 8 验收要求

1. **规则表驱动**：给定同步快照/业务日/配置，断言唯一允许动作集合、参数与拒绝原因；覆盖账本缺失、配置缺失、已签、未签、时间不明、未知 `gradeRecord`、已达/未达、已领/未领、新周期首日边界。
2. **付费保护**：穷举恶意输入（数字/字符串/对象/数组/null/缺字段）尝试构造补签参数，所有路径被拒绝，发送器调用计数恒为 0；七日/渠道入口永不生成动作。
3. **默认关闭**：空配置、`{}`、`false`、字符串等所有非显式开启输入下零写请求；单独开累计档而主开关关也零请求；UI 投影与实际消费一致。
4. **限额/冷却**：用可注入时钟与发送器证明每轮最多 5、失败后同动作 10 分钟内零重发、其他已就绪动作不被不相关冷却误杀；收紧闸门只接收恰好一个免费每日动作。
5. **持久意图/崩溃恢复**：发送前崩溃→重启不发送；发送后回执丢失→重启不重发，保持未决；回包失败/过期/成功但总额未变均不能伪造确认；持久化失败必须停止写。
6. **单轮停止**：关闭开关、达到条数/时间预算、看门狗或用户暂停后不再发起新写；只允许在预算内做只读对账，未知不回退成重试。
7. **不得复制旧矛盾的默认值**：新增测试明确拒绝『中心默认 true 但引擎只认显式 true』的双口径；以新实现唯一来源为准。

## 9 未验证与待确认

- 【未验证】签到领取接口 `gs.sign.sign`、`gs.sign.recvGradeRwd` 的实机可用性、请求频率/风控容忍、无幂等键情况下的服务端行为；旧源码亦称未实机验证。本次没有运行旧程序、没有联网、没有真实游戏调用。

- 【待实机确认】业务日权威来源、服务器/客户端时区与跨零点；旧状态机注释要求走 time-authority，但 `sameLocalDay` 的表观实现用本地 Date 字段，二者差异的具体生产表现未验证。

- 【待实机确认】新周期首日归零、`patches` 对累计天数和服务端奖励资格的实际影响、`lTime` 的时区及单位在真实回包中的变体。旧源码写了归零与毫秒归一化，不代表已全部实机确认。

- 【待实机确认】主线门槛时点、`c_open` 缺表/未登录时是否会错误地只签每日；旧 `sign-state.mjs` 只需账本和配置，而旧领取轮另有门槛，二者不一致。新实现必须先统一门槛来源并有证据，不默认套用注释中的主线进度。

- 【未验证】奖励到账关联字段、异常错误码全集、过期响应与成功回执形态；旧 `*.test.mjs`、指南或历史实测声称不等于本次已复核。

- 【新实现不得直接继承】付费补签能力、七日/渠道/活动签到写请求、默认开启、循环无限尝试、无耐久账本的重试、把余额变动当确认、用 `Date.now()`/操作系统本地时区直接判跨天。

## 10 新 C# 重写进度（2026-12-27）

- **已实现：纯规则层（第一步）**。`game/my-garden-world/src/MyGardenWorld.Rules/SignIn/` 定义 `SignClaimPlanner`、`SignCommand`、`SignLedgerSnapshot`、`SignConfig`、`SignClaimSettings`。默认关闭；显式开启每日后才生成每日与累计候选；每日优先，累计档只取已到达且未领且下标合法者；单轮默认 5 的上限先截断累计档，保留每日优先级；账本/配置/业务日/历史签到日不明确均不生成写动作。`SignCommand` 只有两个私有构造工厂，无法表示带 `patchDay>0` 的请求；序列化参数固定为 `{"patchDay":null}` 或 `{"gradeIdx":N}`。
- **测试**：`game/my-garden-world/tests/MyGardenWorld.Rules.Tests/` 59 个纯规则用例已运行通过（`dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release -v:q`，2026-12-27）。`SignClaimPlannerTests` 覆盖默认关闭、只开累计无效、已签/未签/昨日已签、未知最后签到时间、未知/越界累计账本、配置非法、账本缺失、时间不明确、未来时间、到达/未达/已领、去重不重复、单轮 5 条截断与私有构造白名单；`SignLedgerJsonReaderTests` 覆盖 `$usrTot.sign`/`usrTot.sign` 等历史路径、毫秒/秒/ISO 时间、数字字符串、缺字段/错误类型/负数/非法时间一律不补零，以及累计账本缺失或损坏只降级为未知、与规则层联调。
- **已实现：同步包签到账本解析**。`SignLedgerJsonReader` 只读 JSON 元素、无 I/O；按旧路径定位并严格校验 `doneCount`、`patches`、`lTime`、`gradeRecord`，不给缺失字段补零；缺失 `lTime` 留下可诊断的未知状态并由规划器阻断写动作。它不解析完整同步包之外的其他字段，也不负责官方配置表编译。
- **已实现：Synvanta 引擎端口层（2026-12-27）**。`src/MyGardenWorld.Game/SignIn/` 注册窄范围 schema（四字段全量快照，不支持增量）、观察归一化（白名单 JSON 到 `FullSnapshot`）、动作目录（仅两种动作与对应 expected effects）、决策时前置条件复核、纯提案策略，以及验证器。验证器只在“观察信封的 ActionId 正是本行动”且该相关观察的全量快照证明预期签到状态转移（基线未签/未领 → 当前已签/已领）时给 `Confirmed`；无关快照即使显示已签也只给 `NeedMoreEvidence`，到期为 `Indeterminate`。固定 UTC 偏移日历只是显式配置的纯函数，偏移是否等于服务器业务日仍未获实机确认。
- **已运行：引擎真实闭环 + 回执相关证据（测试夹具）**。`MyGardenWorld.Game.Tests/SignHostIntegrationTests.cs` 使用 `HostApplication.BuildWithGame` 和真正的 Synvanta SQLite 运行时，配合**仅测试用**的内存签到世界：初始未签 → 策略提案 → 决策门禁 → 恰好一次派发 → 回执里的相关全量快照 → 验证到 `Confirmed` → 同库重启且状态已签后不再派发。该测试实际运行通过（游戏方案 74 项全部通过：规则 59 + 适配/闭环 15）。
- **尚未实现（因此不能算完成）**：官方配置与资料编译、真实登录/会话传输与字段白名单适配器（当前只有测试用内存世界，不是游戏客户端）、真实运行宿主可执行文件与控制台、真实账号的只读采集、真实写入后的到账核对、真实崩溃进程测试和任何实机验收。本轮没有连接真实游戏，也没有发任何真实请求；不能把内存夹具与规则测试通过当作游戏里已经签到成功。

