# 视频激励奖励：玩法要求与限制

> 状态：重写需求 Draft。只读基线：旧仓库 `xjskp-sync-multi` 的 main `7766d68`（最新核对版本 541.0.24）。下文【旧行为】来自源码与注释；【新实现要求】是 Synvanta 的契约，不是旧程序实机结论。

## 1 玩法是什么

游戏把一些每日收益放在“看视频/分享”按钮后。旧自动化把 7 个入口分别暴露成账号开关；其中 5 个直接发 `gs.usr.share`，2 个商城礼包走免费礼包领取。它**没有真的播放广告**：以“免视频月卡”分支的 `opType:1` 形状调用 RPC，绕过平台广告。旧源码明确写明这会绕过广告计费并可能被风控/封禁。

入口名与设置键只描述游戏里的领取点；新实现不得把“能发 RPC”等同于“获得了领奖资格”。

## 2 自动化范围与非目标

- **范围内（只读研究）**：7 个入口的开关、额度、冷却、重复领取防护与失败分类。

- **新实现范围（计划）**：先只做资料/模拟验收；通过新程序实机验证前全部写动作关闭。任何将开启的路径都必须有平台允许的获取凭证流程，不能复用旧绕过广告方式。

- **非目标**：播放/伪造广告、注入 token、自动完成平台分享 SDK、遍历其余视频 ID、领取订单加速等未列入 7 项的奖励。`video-reward.mjs` 的 `VIDEO_SHARE_IDS` 含其他 ID，不等于已授权开放。

- 不新增或改写任何游戏协议；不运行旧 Node 程序，不连接真实游戏，不提交。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| V01 | 【新实现】7 个入口默认全部关闭；仅显式启用且新程序验证通过后才可写 | 必须 | 旧绕过广告风险见 `work/video-reward.mjs`、`work/free-giftbag-line.mjs`；新项目默认关闭规则 |
| V02 | 【旧行为】设置缺省为开：`DEFAULT_PROFILE_SETTINGS` 与规范化投影均 true；解析优先级为布尔账号设置 > env=`1` > 默认开 | 不得直接继承 | `work/automation-settings-defaults.mjs`、`work/automation-settings-normalize.mjs`、`work/video-reward.mjs` |
| V03 | 每次领取前必须确认入口开关为真、活动/礼包在期且服务端账本允许；未知不得猜 | 必须 | `work/video-share-line.mjs`、`work/free-giftbag.mjs` |
| V04 | 同一 `shareId` 两次发送至少间隔 60 秒；两处调用共享节流状态 | 必须 | `work/automation-settings-readers.mjs`（`AUTO_CLAIM_SHARE_INTERVAL_MS` 缺省 60000）、`work/video-share-line.mjs` |
| V05 | 同一份额度只计一次成功领取；发送前持久化意图，回包不明确或进程崩溃不得重发 | 必须（新实现加强） | 旧仅内存缓存+部分终态账本，见 `work/video-share-line.mjs`；缺口列入 V22 |
| V06 | 双倍金币仅在无同步状态或剩余 buff 小于续期提前量时续；不得每轮无脑续 | 必须 | `work/automation-settings-readers.mjs`、`work/video-share-line.mjs` |
| V07 | 公会未加入、已领取、不可补领、未知错误都不能用固定周期无限重试 | 必须 | 拒绝分类见 `work/video-share-line.mjs` |
| V08 | 礼包剩余次数未知、账本缺失或仍在购买冷却时不得领取 | 必须 | `work/free-giftbag.mjs` 的 `claimable` 判定 |
| V09 | 日志只留入口、参数白名单、结果分类；不得输出 token、cookie、账号标识、昵称或完整同步包 | 不得 | 旧日志已用顶层键摘要；新实现隐私约束 |
| V10 | 不通过领奖请求消耗真钱、元宝或道具；不因“免费礼包”名义购买付费礼包 | 不得 | `work/free-giftbag.mjs` 只取 `type=1` 且 `shareId>0` 的礼包 |

## 4 协议与数据

### 4.1 七个入口

| 设置键 | 游戏入口 | 旧标识 | 旧协议路径 | 旧配置注释额度/收益 |
|---|---|---|---|---|
| `claimShopGiftbagYuanbaoVideo` | 商城礼包看视频免费领元宝 | `shareId=8` | 免费礼包逻辑，非普通 share 线 | `c_share[8].limit=20`/日；`ext.id=shopId` |
| `claimShopGiftbagWaterVideo` | 商城礼包看视频免费领水滴 | `shareId=15` | 同上 | `c_share[15].limit=10`/日；`ext.id=shopId` |
| `claimWaterwheelVideoReward` | 水车视频桶 | `shareId=9` | `gs.usr.share` | 6 次/日，水滴×30 |
| `claimPearlVideoReward` | 观看视频领珍珠 | `shareId=10` | `gs.usr.share` | 2 次/日，珍珠×500 |
| `claimDoubleGoldVideo` | 视频双倍金币 | `shareId=11` | `gs.usr.share` | 999 次/日；仅 4 小时 buff，无道具奖励 |
| `claimWaterSupplementVideo` | 中午/晚上水滴补领 | `shareId=13` | `gs.usr.share` | 3 次/日；`ext.id` 取档位 0 或 1 |
| `claimGuildVideoReward` | 公会视频建设 | `shareId=14` | `gs.usr.share` | 1 次/日；`ext.id=1`；注释记元宝×10 |

依据：`work/video-reward.mjs`、`work/free-giftbag-line.mjs`、`work/free-giftbag.mjs`、`work/share-quota.mjs`、`work/inspect-garden-dryrun.mjs` 的接线。额度是旧静态表及注释口径，并非本任务重新实机核验；礼包收益不能只看 `c_share`，还来自礼包物品。

### 4.2 请求形状与回包

- 普通分享：`gs.usr.share {shareId, ext}`。基线 `ext={opType:1}`；用水车/珍珠/双倍金币只加基线。分享 13 必须带 `id` 档位；旧源码称客户端为 0/1 各建一个按钮，默认生成两个候选（去重后每轮受限）。分享 14 必须带 `id:1`，只带 `opType` 会 `$argErr`。依据 `work/video-reward.mjs`。

- 商城礼包：`ext={opType:1,id:shopId}` 的同一分享接口；免费礼包行来自 `c_shop_giftbag.type===1`，同步对象 `gs.shopGiftbag.enter` 回包记账本 `dRecord/wRecord/mRecord/tRecord/buyTimeRecord`。旧代码指出 `contentList` 不在当前回包中，不能编造。依据 `work/free-giftbag.mjs`。

- 常见状态：`shareTot`/任务数据用于额度判断；成功领取的旧判据之一为响应新增 `$usrTot`，但**有 `$usrTot` 只说明有余额同步，不自动证明本次具体奖励到账**。`ok:true` 但无发奖数据是“已受理未发奖”，既不能记为到账，也不能作为再次尝试的理由。依据 `work/video-reward.mjs`、`work/level-up-share-reward.mjs` 的旧探测注释。

- 本地状态：`videoShareClaimCache`（同 ID 最近发送）、`videoShareClaimCooldownUntil`（拒绝冷却）；旧持久终态键形如 `video-share-terminal:v1:claimed:<本地日>:<shareId>`，目录 `video-share-terminal-claims`。礼包另有 `freeGiftbagClaimCache`。这些是节流/已尝试账本，不是服务器资产账本。

## 5 默认值、开关、依赖与排序

- **旧默认**：7 项全 true，来自 `work/automation-settings-defaults.mjs`；解析顺序账号布尔值 → env 兜底 → 默认 true，见 `work/video-reward.mjs`。`AUTO_CLAIM_VIDEO_SHARE` 是旧的整车 A 线开关；另有每入口 env，如 `AUTO_CLAIM_SHARE_WATERWHEEL`，只作兜底。

- **新要求**：默认 false，且账号显式设置是唯一运行事实来源；配置缺失、损坏、读取失败都视为关闭。env 不得偷偷开启生产写动作。是否保留兼容键由配置迁移决定，禁止界面显示关、运行却开。

- 时序：同步刷新/只读状态 → 判断平台凭证是否合法可得 → 开关 → 资格/额度/冷却 → 持久化意图 → 发送 → 分类回执 → 更新冷却/尝试账本。不得先写冷却再因自身逻辑失败误当成功；也不得因刷新失败清零账本。

- 双倍金币：`shouldClaimDoubleGoldVideo` 对无值时保守认为需一次；有值时只在 `remainingMs < DOUBLE_GOLD_RENEW_LEAD_MS` 才发。提前量默认 20 分钟，可由 `AUTO_DOUBLE_GOLD_RENEW_LEAD_SECONDS` 覆盖；旧注释称续满 4 小时、一天理论至多约 12 次。依据 `work/automation-settings-defaults.mjs`、`work/automation-settings-readers.mjs`。实际是否续满、能否叠时【待实机确认】。

- 礼包候选来自静态表与 `gs.shopGiftbag.enter` 账本交叉；冷却为购买/领取时间加行内 `cd` 秒，次数按日记录与跨日归零。依据 `work/free-giftbag.mjs`。

## 6 失败、恢复、幂等

- **旧拒绝分类**：文本命中 `waterwheel_tips1`、`freeWater_tips1/2`、`已领取`、`不可补领`、`code:12` → 记“已领取”到本地次日零点；命中 `$fml_notJoined` 或“未加入任何公会” → 同日至次日零点；其余 → 未知冷却 10 分钟。依据 `work/video-share-line.mjs`。这是基于错误文本的启发式，文案变化会落为未知，不能当成稳定错误码。

- **旧缺口**：冷却与最小间隔在内存；仅“claimed”终态持久化。发送前旧 `claimShareReward` 不写耐久 pending，崩溃/重启后可能再次尝试；礼包缓存也不等价于耐久账本。新实现不得依赖“重启后服务器会拒绝”。

- 【新实现要求】发送前以原子、耐久提交记录 `(入口, shareId, ext.id, 目标日/周期, 唯一尝试号)`；提交失败则不发。超时、断线、进程崩溃、回包解析失败统一为“结果未知”，禁止自动重发；恢复只读同步/回执。

- 【新实现要求】明确拒绝与未知分开：已领取/不可补领/未入公会等终止原因存入耐久账本至对应重置点；未知原因短期冷却并需只读证据解除。服务器的额度账本优先于本地计数；本地账本只做额外刹车，不能把本地次数少于上限当作可再领。

- 【新实现要求】重复同步、重复调度、两处触发同 ID、旧 A/A+ 两线、一次返回多个 `ext.id`，都只能产生至多一次派发。对 13 的 0/1 候选必须各自记录尝试，不能在同一未确认状态下试完两档。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- 资料层：将 `c_share`、`c_shop_giftbag` 静态行编译成版本化只读目录；无法解析的字段失败关闭并列入报告，不执行 JS。

- 契约/策略层：`VideoRewardPolicy` 输出仅观察、等待、禁止、可派发四类决策；输入是已校验同步快照、配置目录、显式配置、受信时间与耐久账本。

- 动作层：每个白名单命令只构造既有接口参数；真实获取广告/分享凭证属于独立合规适配器，未通过前生产组合不注册写动作。Fake 适配器仅用于账本/额度/幂等验收。

- 存储层：每账号 SQLite 保存配置版本、尝试意图、回执、终止与冷却；用唯一约束和事务保证同一目标至多一意图。对外状态显示“开关/旧资格/新验证状态”，不得把旧默认开显示成已启用。

## 8 验收要求

1. 默认全关：无配置/坏配置/各入口缺键均零请求；逐项显式开启时只影响对应入口。

2. 额度：按 20/10/6/2/999/3/1 表驱动验证；额度用尽、额度未知、跨日重置各有正反例。静态表缺行或非法值零请求。

3. 冷却：同 ID 60 秒内第二次零请求；双倍金币剩余大于 20 分钟零请求、不足才决策，未知状态无受信策略时不得猜。

4. 终态：对 9/10/11/13/14 分别注入已领取、未入公会、未知拒绝；重启后终止类仍被拦住，未知类不自动重发。

5. 故障注入：在意图写入失败、写入后崩溃、发送超时、回包丢失、回包成功但无 `$usrTot` 五个点，均不得产生第二次派发或“已到账”错误状态。

6. 礼包：账本未知、次数用尽、冷却未到、非 `type=1` 行均不发；相同 `shopId` 重复唤醒只一次。

7. 合规检查：生产组合不存在绕过广告自动领奖的默认路径；纯 C# 测试不联网。以上测试只证明需求，不代表已实机到账。

## 9 已落地纯规则（round336）

- `MyGardenWorld.Rules/VideoRewards/VideoRewardCatalogRules.cs`：7 入口目录（shareId/日限 20/10/6/2/999/3/1、是否需 `ext.id`）与额度门（V01/V03：默认禁用、未知入口、负数计数、额度用尽均阻断）；双倍金币续期门（V06：无同步状态或剩余 < 20 分钟提前量才续）。
- `MyGardenWorld.Rules/VideoRewards/VideoRewardThrottleRules.cs`：同 shareId 60 秒节流（V04）与拒绝分类（V07：已领取/未入公会为终态至次日，`CooldownMs=-1` 表示非毫秒冷却；未知 10 分钟冷却）。
- 仅资格判定，不构造、不发送任何 `gs.usr.share`，不绕过广告/分享凭证；耐久尝试账本与发送路径未落地。

## 10 已落地尝试账本（round339）

- `MyGardenWorld.Rules/VideoRewards/VideoRewardAttemptRules.cs`：尝试账本纯规则（V04/V05/V07）：预留→pending→确认/拒绝四阶段；同 (日, shareId) 非拒绝尝试按目录日限封顶（拒绝不占额度）；拒绝仅从 pending 且记录分类（已领取/未入公会/未知）；提供 ConfirmedCount 与 LastSentUnixMs 供额度/节流判定。
- `VideoRewardAttemptCodec.cs`：严格 v1 JSON（attemptId/dayKey/shareId/sentUnixMs/phase/rejection 六字段、未知 shareId/相位拒绝）。
- `MyGardenWorld.Game/VideoRewards/VideoRewardAttemptFileStore.cs` + `VideoRewardAttemptCoordinator.cs`：显式路径原子写 + 独占租约；协调器租约内预留/pending/确认/拒绝并写后回读校验，租约忙或损坏状态失败关闭为 Unavailable，不写文件。
- `MyGardenWorld.Host/VideoRewardAttemptHostComposition.cs`：仅注册配置与存储单例，不注册 IStrategy/执行器/传输/回执发送。
- 仅本地耐久意图记录，不构造、不发送任何 `gs.usr.share`，不绕过广告/分享凭证；回执证据与发送路径未落地。

## 9 未验证与待确认

- 本任务未运行旧程序、未发网络请求、未实机验证；旧文件提及的 9905 实测只作注释证据，不能当作新程序证据。

- 7 个入口当前线上是否仍在期、奖励数量和额度是否随版本变化，以及精灵动画/广告凭证的正确获取方式均未验证。

- 13 的 0/1 档位与 14 的 `ext.id=1` 来自逆向注释/客户端证据；哪个档位在什么时段可领、两档是否共享每日 3 次【待实机确认】。

- 双倍金币的 4 小时 buff、续期叠算、是否和免广告卡/礼包收益互斥【待实机确认】。

- 旧 `claimShareReward` 仅按请求抛错判失败；`ok:true` 静默拒绝并不能被它识别。新实现需要真实回执/状态证据，具体字段待协议样本确认。

- 广告绕过和高频直领【新实现不得直接继承】；旧源码对此有明确合规风险警告。