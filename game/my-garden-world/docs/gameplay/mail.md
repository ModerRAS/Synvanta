# 邮件：玩法要求与限制

> 状态：部分实现（本地字段结构清单、去重、只读排除、c_mail/c_rwd 模板投影、过期时间与道具 id 2 经验估算线索，另加默认禁用纯快照预检：过期升序、临期标记但不越权、无状态 ExperienceGuard 逐封 defer、8 封预算剪裁 ProposedRequests；尚无持久尝试/冷却、写前意图、发送/回执/到账确认、动态经验重查、Game/Host 或实机；纯预检不是派发许可，估算不是到账/升级保证）。

> 只读依据：旧仓库 `main`（提交 `7766d68`），旧代码核对版本 `541.0.24`。主要事实来自 `work/mail-state.mjs`、`work/mail-line.mjs`、`work/automation-settings-defaults.mjs`、`work/automation-settings-normalize.mjs`、`work/automation-settings-readers.mjs`、`work/claim-terminal-ledger.mjs`。旧指南、旧测试和注释中的实测陈述仅作线索。

## 1 玩法是什么

邮件是系统、补偿、活动结算的附件盒子。玩家可以领取附件；过期后服务端按旧注释会删除邮件，未领附件可能永久丢失。本玩法只处理普通邮件附件领取，不自动阅读、处理、删除邮件，不触发邮件里嵌的分享、视频或其他跳转按钮。

旧实现的完整链路是：从登录同步 `mailTot` 中提取列表，缺失时尝试补拉 `gs.mail.getList`；筛掉不可领邮件；估算附件经验并做等级保护判断；按过期时间近到远排序；每轮最多领 8 封；领取后刷新同步供下一轮取证。旧注释记录过一次实机观察：登录同步不带邮件列表，客户端打开邮件面板才拉列表，因此旧程序会补一次列表请求；这不是本次实测。

## 2 自动化范围与非目标

- 【旧行为】只写 `gs.mail.pick`，参数 `{msId, allId}`；只读 `gs.mail.getList {}`。`gs.mail.read`、`gs.mail.oper`、`gs.mail.del`、`gs.mail.delOneKey`、`gs.mail.pickOneKey` 不自动调用。

- 【旧行为】领取范围是所有『免费、仍存在、有附件、非退款类』的普通邮件，不仅限临期邮件；临期只用于优先排序与放宽等级保护。

- 【新实现非目标】不删除邮件，不自动阅读/标记、不操作一键领取，不领取付费/充值/负数附件/退款类邮件，不碰带视频按钮的奖励入口，不为测试触发视频或分享，不自动消耗资源。

- 【新实现边界】初次只读扫描；写动作仅在默认关闭的邮件领取开关经新真实环境证据批准后启用。扫描和领取均不绕过经验保护；旧程序临期自动放宽保护不得直接继承。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| M-01 | 正常领取只发 `gs.mail.pick {msId,allId}`；`allId` 非 0 时 `msId` 归零，两者不能同时为 0；参数来自列表邮件而不是截屏或猜测。 | 必须 | `work/mail-state.mjs` `MAIL_IFACES`、`classifyMail`；顶部协议注释 |
| M-02 | `isDel===true`、`isPick===true`、无附件、带任一付费字段、退款模板或附件数含负值一律跳过，不能发请求试探。 | 不得 | `work/mail-state.mjs` `decideSkip`、`PAYMENT_FIELDS`、`loadMailConfig` |
| M-03 | 列表来源必须明确为已成功观察到的邮件集合；读取失败、无 `mailTot`、同步缺失均本轮不领，不得把失败当空箱或写猜测参数。 | 必须 | `work/mail-state.mjs` `extractMailList`、`planMailClaims`、`buildUnknownPlan`；`work/mail-line.mjs` |
| M-04 | 同一邮件从 `list/map/mailAll` 重复出现只处理一次；动作身份由实际 `msId/allId` 决定，不能奖励文本或列表下标作身份。 | 必须 | `work/mail-state.mjs` `extractMailList` 的 `seen` 去重与 `mailKey` |
| M-05 | 【旧行为】每轮默认最多 8 封（配置至少夹到 1）；以 `getMailMaxActionsPerCycle` 的读取值为准，按过期时间升序，临期优先，过期时间未知排最后。 | 必须 | `work/mail-state.mjs` `DEFAULT_MAX_ACTIONS_PER_CYCLE=8`、`planMailClaims`；`work/mail-line.mjs` |
| M-06 | 领取前必须重查经验保护；开启时，保护已命中、剩余容量未知、或本封估算经验超过剩余容量，都不发该封领取。估算不能视为实际到账。 | 必须 | `work/mail-state.mjs` `decideClaim`、`estimateExperienceWithSource`；`work/automation-settings-defaults.mjs` 注释 |
| M-07 | 默认把『领取前二次核对经验保护』作为硬前置；这不是弹窗或用户二次确认，旧源码没有请求级人工确认流程。 | 必须 | `work/mail-state.mjs` `respectExperienceGuard`；`work/automation-settings-defaults.mjs` 的『二次确认』注释 |
| M-08 | 【新实现不得直接继承】旧程序对 ≤24 小时的临期邮件即使超过保护线也直接领；新实现不得自动跨越保护阈值，必须保持 defer 或由另行设计且有证据的人工确认放行，人工确认不得由临期推断。 | 不得 | `work/mail-state.mjs` `decideClaim` 的 `expiringSoon` 分支；`DEFAULT_EXPIRING_SOON_HOURS=24` |
| M-09 | 正常失败仅冷却该封；旧实现 10 分钟内不重试同一 `mailKey`；会话过期、请求超时、经验保护停止必须上抛停止，不能改记普通失败后循环。 | 必须 | `work/mail-line.mjs` `autoClaimMails` catch；`work/automation-settings-defaults.mjs` `MAIL_FAILURE_COOLDOWN_MS=10*60*1000` |
| M-10 | 【旧行为】只有确认终态才记入持久完成账本；仅存 SHA-256 哈希，不能存邮件 ID 明文。新实现同样不得用明文标识或隐私作日志/账本键。 | 必须 | `work/claim-terminal-ledger.mjs` `hashClaimTerminalKey`、`createTerminalClaimStore`、`appendClaimTerminalHash` |
| M-11 | 新实现任何写前必须先持久化意图；结果未知不得重发、不得继续绕过去领下一封可能改变经验的邮件；写前持久化失败停止。旧 `mail-line.mjs` 先发后记，不能照搬为可靠幂等。 | 必须 | 对照 `work/mail-line.mjs` 请求位置与终态记录位置；`cross-cutting-rules.md` |
| M-12 | 新实现默认关闭邮件领取写开关；旧中心默认值为 `true` 只能作为历史事实，不是新实现启用依据。 | 必须 | `work/automation-settings-defaults.mjs` `claimMailRewards:true`；`work/automation-settings-normalize.mjs` `!==false`；`work/mail-line.mjs` 仅 `===false` 跳过 |

## 4 协议与数据

- 写入：`gs.mail.pick`，入参 `{msId,allId}`，旧规则 `allId` 非 0 则 `msId=0`，否则保留 `msId`；二者为零/缺失不能领。旧测试只说明该实现期望，真实协议是否要求二选一仍待核实。

- 读取与探索：`gs.mail.getList {}` 仅用于补足缺失列表；`read`/`oper`/`del`/`delOneKey`/`pickOneKey` 只登记为已见协议名，不被自动化调用。

- 邮件主要字段：`msId/allId/tmpId/tmpKey/mode/items/[[itemId,count]]/cTime/eTime/rTime/readDelHours/isDel/isRead/isOper/isPick`，可能存在模板或跳转扩展字段；只接收列表证据中可确认的字段。

- 估算：按附件 `items` 汇总道具 ID，经验 `2`、元宝 `1`、珍珠 `1006`；计数须有效且大于 0 才相加。服务端附件经验为 0 时才回退 `c_rwd` 对应邮件分组的模板估算并标明来源，不能把回退值冒称实际。

- 过期：优先 `eTime`；其次已读且有正 `readDelHours` 时 `rTime + readDelHours×3600s`；否则 `c_mail` 模板 `hours` 对应 `cTime + hours×3600s`；秒/毫秒时间戳要统一到毫秒。时间未知不算临期，也不能伪造过期时间。

- 保护依据：`summarizeExperienceGuard` 从同步派生保护阈值与剩余 `remainingToProtectionExp`；保护配置模式影响取值，旧默认保护模式见等级/经验相关文档。列表与附件只用于估算，是否到账、是否触发升级以领取后的关联权威状态为准。

## 5 默认值、开关、依赖与排序

- 旧默认（历史证据）：`claimMailRewards: true`、`mailClaimRespectExperienceGuard: true`；规范化对两者使用 `!==false`，旧 `mail-line.mjs` 仅显式 `false` 关闭领取。注释说邮件默认开启来自旧用户要求并称接口有实测；这不是新默认授权。

- 【新实现要求】邮件写开关默认关闭，只有显式 `true` 才可进入写流程。开启领取时，保护默认开启且必须启用；是否允许用户关闭保护、以及人工确认放行协议，须在真实游戏验证前单独定稿，不能默默沿用旧 `!==false` 错配。

- 列表补拉：登录同步没有列表时，旧实现允许补一次 `gs.mail.getList`；失败后 10 分钟内不重试，但列表请求是网络读取，新实现也必须计入读节流和预算，不能视作免费。超时/过期/经验保护错误上抛。

- 【旧行为】每轮上限来自配置读取函数（默认 8）；同一封失败冷却 10 分钟；动作按过期时间升序，未知时间最后。领取成功会清理该封失败冷却；读取后重新做一次同步和计划刷新。

- 依赖顺序：账号锁与登录有效 → 经验保护配置可用 → 邮件列表观察（必要时只读补拉）→ 筛选/估算/排序 → 耐久意图与预算校验 → 单封领取 → 回执/游戏状态核对 → 账本终态 → 剩余动作重新评估保护与限额。

## 6 失败、恢复、幂等

- 【旧行为】普通失败 `markFailure(mailKey, Date.now())` 并继续下一封；`isMailAlreadyPickedError` 匹配到 `mail_hasPicked` 被视为已领终态，写哈希账本并永久去重。若持久账本损坏/不可写，旧实现仅告警并用内存终态兜底，还继续领取；新实现视为不可靠状态，不能冒称已持久化。

- 【旧行为】`isExperienceActionBlockedError` 表示请求前被经验保护拦下：记失败清单、停止该轮，不记失败冷却。超时则上抛，不记录普通冷却，也不保存未决动作——这是恢复缺口。

- 终态账本缺省无路径时旧实现是 disabled，仍可领取；目录、文件有效性和哈希格式错误有 invalid/unreadable/path-invalid 等状态。新实现必须在启用写之前验证持久存储可用；未配置或失败 ⇒ 禁止领取，不以内存兜底。

- 邮件 ID 可能复用或同 ID 出现在新周期；新实现账本身份必须含稳定账号引用、邮件实际身份及足以区分复用的事实，不能用纯显示文本或跨账号共用『已领』。旧永久终态键只是线索，过期重发语义待实机确认。

- 【新实现恢复】成功回执或关联状态证明已领 ⇒ 持久记终态；普通可重试错误 ⇒ 记冷却且保持可观察；超时/无回应/进程中断 ⇒ 保持 Dispatched/Unknown，不自动重发，只重新读邮件列表与同步；确证未被领取后也必须经专门对账流程才可解除未决，不能定时器到期自动解除。

- 确认口径：请求函数成功仅证明收到响应；旧代码把 `requestSync` 成功放进 `claimedActions`，随后仅以同步刷新展示。新实现必须有明确奖励/附件状态或邮件已领字段的权威变化，排除并发他端领取后记录；无法确认则不明，不能把合并回包或估算经验当到账。

## 7 在 Synvanta 里的纯 C# 落点（计划）

> 实现进度（2026-12-27）：`MyGardenWorld.Rules/Mail/MailInventory.cs` 已落地纯只读 `MailInventoryScanner.Scan`：合并 `mailTot/$mailTot` 的 list/mailAll/map，规范化 msId/allId 身份并去重，按本地可证字段排除 deleted/picked/无附件/非法项/负附件/付费字段/refund 关键字，报告固定 `ClaimEligibilitySupported=false`、`WritesSupported=false`、`RequestAttempted=false`；3 项测试通过。仅结构清单，**没有 c_mail/c_rwd 退款模板/有效期、临期排序、经验估算/保护、每轮8封预算/冷却、领取计划/回执/持久账、Game/Host、发送或实机**；未排除本地字段绝非可领取或授权。

- 规则层：`MailEligibility`（跳过分类/付费与退款负值防御）、`MailIdentity`（ID 组合及稳定脱敏键）、`ExperienceEstimate`（附件和配置回退来源）、`ExpiryResolver`、`MailClaimPlanner`（经验保护裁决与确定性排序），全部为纯函数/纯值对象。

- 应用层：`MailReadWorkflow` 只编排同步提取和受预算约束的补拉；`MailClaimWorkflow` 编排单次意图、经验保护重查、发送、关联确认、账本和停止。`IClaimLedger`、`IGameMailGateway`、`IBusinessClock` 由 Host 注入，规则层不读文件、不写日志、不发网络。

- 数据保护：完成账本只保留脱敏哈希与最小审计字段，严禁明文账号标识、凭证、cookie/token/昵称；真实协议和哈希版本属于适配层，未来演进须版本化隔离。先 Fake 契约与状态机测试，真实写端默认关闭。

## 8 验收要求

1. **白名单与参数安全**：覆盖 allId 非 0、仅 msId、二者 0、负数/小数/字符串、缺字段、超长 ID 等输入；只有合法组合可生成唯一 `pick`，永不生成删除/阅读/一键领取请求。
2. **筛选正确**：分别输入已删除、已领、无附件、含任一付费字段、refund 模板键/配置 ID、附件计数为负或零/非法；全部走跳过或异常，发送计数为 0。重复列表条目不产生重复动作。
3. **失败关闭与预算**：同步无列表、列表为空、列表读取失败、列表响应畸形时必须区分『确定空箱』与『未知』，未知零写；每轮最多 8，超过时只取过期时间最早的 8 封，未知时间最后，断言动作身份与顺序。
4. **保护闸门**：保护命中、剩余容量为 null/负数/零、估算恰好等于容量、超过容量、关闭保护配置等参数化案例；按新策略只允许确定安全的动作。明确断言临期邮件不自动突破保护。附件估算失败不得当零风险。
5. **二次核对与到账**：发送前最后一次保护重查发现风险则零发送；保护报错中止该轮且不记普通冷却；回包成功但邮件/奖励无权威变化不生成 Confirmed；余额或经验变化与其他并发来源并存时不得归于本动作。
6. **意图/幂等/重启**：在意图持久化前、发送前、发送后回执前、确认持久化前注入崩溃与超时；重启后对未知不重发、持久写失败不领取、哈希账本不存明文。已明确领过的邮件不再作为动作；普通失败冷却期内不重试。
7. **可观测与脱敏**：记录动作类型、稳定脱敏邮件引用、业务阶段、原因/限额/冷却与确认结果，不输出完整账号或凭证；日志/快照序列化检查不泄漏。所有测试以 Fake 夹具与注入时钟完成，不要求连接真实游戏。

## 8.1 已落地（round350）

- `MyGardenWorld.Host/MailAttemptHostComposition.cs`：邮件尝试账本 Host 组合，仅注册配置与 `MailAttemptFileStore` 单例；不注册 IStrategy/执行器/传输/回执发送，不发送。

## 9 未验证与待确认

- 【未验证】`gs.mail.getList` 与 `gs.mail.pick` 的真实兼容性、二选一参数约束、服务端幂等/重复领取错误码全集、异常字符串与 HTTP/WebSocket 错误映射；旧的 `mail_hasPicked` 匹配是源码防御，不是本次实机证明。

- 【待实机确认】邮件过期确切删除时点、模板 hours 与 eTime/readDelHours 的优先级是否与服务端一致、时间戳单位/时区、领取后返回结构；旧注释的 168/720 小时与一次列表实机补充均未在本次运行验证。

- 【待实机确认】经验估算与实际到账误差、升级与保护阈值口径、临期邮件是否存在绝对安全余量；不能因旧注释允许临期越线就判为安全。

- 【新实现要求待评审】『经验保护二次确认』在旧代码指发送前再次判断保护，不是用户确认弹窗。新实现若需人工确认超阈值领取，审批入口、超时与失效、单封绑定、审计与禁止批量批准尚无旧代码事实依据，禁止伪装成已验证旧行为。

- 【待实机确认】终态账本缺失/损坏导致旧实现继续领取的风险边界、哈希键是否会误杀同 ID 新邮件、旧完成账本与冷却状态是否足以解释真实到账。

- 【新实现不得直接继承】旧的默认开启与 `!==false` 宽松规范化、临期自动跨越经验保护、发送前不落耐久意图、成功回包直接算领取成功、持久账本故障时继续写、普通失败/超时混为一类。
