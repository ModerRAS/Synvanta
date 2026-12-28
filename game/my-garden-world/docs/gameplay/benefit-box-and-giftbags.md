# 福利宝箱与免费礼包：玩法要求与限制

## 1 玩法是什么

本领域包含三种不同权益，必须拆开建模，不能因为它们都叫“免费领取”而共用一个无上限动作：

| 权益 | 旧代码做什么 | 资源边界 |
| --- | --- | --- |
| 福利宝箱 | 主界面福利面板按时间生成、逐个调用 `gs.benefitBox.draw {}` 领取 | 领取已有产出，不直接花元宝；奖励内容、是否含经验或限时道具未证实 |
| 商店免费礼包（现代入口） | `claimShopGiftbagYuanbaoVideo`、`claimShopGiftbagWaterVideo` 通过 `gs.usr.share` 以 `shareId` 8/15、`ext: { opType: 1 }` 领权益 | 名称含 Video，旧实现以分享协议模拟广告卡用户；不证明真实广告已完成 |
| 免费礼包旧线 | `work/free-giftbag-line.mjs` 在 `AUTO_CLAIM_FREE_GIFTBAG=1` 时从静态表选免费礼包，经 `gs.shopGiftbag.enter` 后逐个领取 | 受静态每日/周期限次、服务端记录、单包冷却制约；重启可绕过进程内防重 |

【旧行为】现代入口的默认真值来自 `work/automation-settings-defaults.mjs` 和 `work/video-reward.mjs` 的账号设置解析；旧线注释“默认关闭”只描述直接环境开关，不能外推到整个产品。用户设置与环境开关曾并存，新实现不得复制这种双事实源。

## 2 自动化范围与非目标

- 范围：只读观察宝箱生成时钟、礼包可领性和剩余额度；新程序真实验证后，才允许在授权会话中领取已有福利或免费礼包。
- 非目标：不购买礼包、不充值、不兑换、不消耗元宝/金币/道具换取礼包资格；不播放、不模拟、不伪造广告观看、分享完成或设备证明；不绕过地区、账号或平台风控。
- 【新实现要求】宝箱领取、现代礼包两条 share 线、旧免费礼包线分别默认关闭；旧测试、旧注释中的用户决定和“实解值”不等于新程序实机验证。
- 【待实机确认】PC 宿主能否合法取得广告权益、领取是否异步发奖、礼包是否含经验道具或付费权益、旧协议 `opType: 1` 是否仍被服务端接受，均未知。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
| --- | --- | --- | --- |
| BB-01 | 宝箱写入只允许已登记的 `gs.benefitBox.draw`，每次参数严格为 `{}`；其他宝箱/福利接口不在白名单 | 必须 | `work/benefit-box-state.mjs` 的 `BENEFIT_BOX_IFACES` |
| BB-02 | 计划领取前必须有已知 `drawCnt`、`resetCntTime` 和可判定可用数；字段缺失、时钟非法时不发请求 | 必须 | `work/benefit-box-state.mjs` 的摘要状态与 `boxes.known`；【新实现要求】 |
| BB-03 | 宝箱默认上限 `8`、生成间隔默认 `3600` 秒只是静态配置缺失/无效时的回退；真实生效值必须优先取 `c_benefitBox` 且记录来源 | 必须 | `work/benefit-box-state.mjs` 的 `DEFAULT_BOX_MAX`、`DEFAULT_BOX_CD_SECONDS`、`loadBenefitBoxConfig` |
| BB-04 | 单轮最多 `8` 个宝箱动作；动作数同时不得超过最近一次权威状态中的可领数，不得按旧的 `seq` 清单盲发 | 必须 | `work/benefit-box-line.mjs` 的 `BENEFIT_BOX_MAX_ACTIONS_PER_CYCLE` 回退值 `8`；【新实现要求】 |
| BB-05 | 失败冷却 `10` 分钟，按接口隔离；成功不能当作无代价刷新，每次成功必须刷新状态再判断下一次 | 必须 | `work/automation-settings-defaults.mjs` 的 `BENEFIT_BOX_FAILURE_COOLDOWN_MS`；`work/benefit-box-line.mjs` 的 `cooldownMs`/`cooldownKey` |
| BB-06 | 经验拦截是停止信号，不是领取接口故障：中断本轮且不写失败冷却；会话过期、超时或经验守卫错误向上交给停止路径 | 必须 | `work/benefit-box-line.mjs` 的 `shouldRethrow`、`isStopError` |
| GB-01 | 【旧行为，非新动作白名单】现代礼包旧路径发 `gs.usr.share`，`shareId` 为 `8`（元宝）或 `15`（水滴），`ext` 为 `{opType:1}`。该形态是绕过广告/分享凭证的旧做法，新实现不得直接复用它；没有平台允许的广告/分享完成凭证时零请求，也不得自行加 `id` 扩展参数。 | 不得 | `work/free-giftbag-line.mjs` 的 `enabledGiftbagShareIds`；`work/video-reward.mjs` 的 `base`；`video-rewards.md` |
| GB-02 | 新实现不得自动选择“看视频”来领资源；没有用户真实交互或平台广告完成证据时，这类写动作不得派发，只用只读额度预测 | 必须 | `work/free-giftbag-line.mjs` 注释承认模拟广告卡请求；【新实现不得直接继承】 |
| GB-03 | 礼包清单以静态 `c_shop_giftbag` 与真实记录为准，不把 `gs.shopGiftbag.enter` 返回误当清单；`enter` 本身也是请求，受额度与开关门控 | 必须 | `work/free-giftbag-line.mjs`、`work/automation-config-cache.mjs`、`work/free-giftbag.mjs` |
| GB-04 | 每次领取前重新核对该包每日/周期/总限次和已领次数；记录或上限无法解析时阻断该包，不把缺省当零消耗 | 必须 | `work/free-giftbag.mjs` 的 `pickLimitRule`、`parseRecordMap`；【新实现要求】 |
| GB-05 | `c_share[8].limit=20`、`c_share[15].limit=10` 和单包冷却回退 `7200` 秒只是旧静态表/注释声称，发布前须以目标版本实读确认；未知或额度用尽不发对应领取 | 必须 | `work/free-giftbag-line.mjs` 的额度门；`work/free-giftbag-line.mjs` 的 `cdSeconds || 7200`；【待实机确认】 |
| GB-06 | 旧进程内冷却表不是耐久幂等凭据，且它在请求前写入；新实现不得据此断言已领取，不得在丢失内存后重试未知结果 | 不得 | `work/free-giftbag-line.mjs` 的 `freeGiftbagCache`；【新实现不得直接继承】 |
| GB-07 | 同轮命中可用状态只发一次领取；成功、失败或超时后没有与本次动作关联的到账证据，保持未确认并停止重发 | 不得 | `work/free-giftbag-line.mjs` 的单次调用；【新实现要求】 |

## 4 协议与数据

- 宝箱：读取同步中的 `benefitBoxTot.benefitBox`（兼容路径还包括 `$benefitBoxTot.benefitBox`、`benefitBox`），核心字段 `drawCnt`、`resetCntTime`；静态表 `c_benefitBox` 给出 `$boxMax`、`$boxCd`、`$rwdType`。只保存解析后的数值、枚举和观测时间，不保存原始同步包。
- 礼包：`gs.shopGiftbag.enter {}` 只用于进入/读取；`gs.usr.share` 的请求参数是 `shareId` 与嵌套 `ext`。`claimShopGiftbagYuanbaoVideo`、`claimShopGiftbagWaterVideo` 是旧账号设置键；`claimPearlVideoReward` 等其余五项是另外的权益，不因本线开启而自动开启。
- 上限选择：旧 `pickLimitRule` 按 `dRecord/dLimit`、`wRecord/wLimit`、`mRecord/mLimit`、`tRecord/tLimit` 顺序取首个非空规则；新实现必须同时保存规则来源和周期，不得只记一个布尔“今天领过”。
- 【新实现要求】持久记录仅含账号占位符、功能、动作键、接口、参数白名单、观察值、请求前状态、结果分类和关联验证证据；不记录 Cookie、令牌、账号标识原文、昵称或原始回包全文。

## 5 默认值、开关、依赖与排序

| 项目 | 【旧行为】 | 【新实现要求】 |
| --- | --- | --- |
| 宝箱领取 | `AUTO_BENEFIT_BOX` 不等于 `0` 即执行；缺省没有账号级新开关证据 | 默认关闭，账号级唯一开关，显式开启且完成当前账号验证才可写 |
| 宝箱每轮动作数 | `Math.max(1, Number(BENEFIT_BOX_MAX_ACTIONS_PER_CYCLE || 8))`；非法串可能产生 `NaN` | 严格校验 `1..8` 的整数，缺省 `8`，非法拒绝运行而不是放大预算 |
| 现代两条礼包 | 旧默认对象把两项都置 `true`，真实解析转交 `video-reward.mjs` | 默认关闭；元宝、水滴分开授权，不继承旧用户决定作为新默认 |
| 旧免费礼包线 | 仅 `AUTO_CLAIM_FREE_GIFTBAG === "1"` 走兜底，且可绕过现代 quota 预门 | 不设隐式兼容入口；旧持久状态不能自动迁移成已确认 |
| 宝箱失败冷却 | `10` 分钟 | 沿用为建议初值，最终值以新实测为准；未知结果冷却不得短于确认失败冷却 |

依赖与排序：①账号写锁与停止旗标；②新开关与验证资格；③只读权威状态；④额度/时钟纯判定；⑤耐久意图；⑥单次派发；⑦刷新状态与回执归类；⑧仍可领才允许下一次。礼包优先级低于确定可得的宝箱和纯到达型权益；不因“能调用”就提前领未知奖励的礼包。

### 5.1 分享与广告边界

- 【旧行为】名字含 `Video` 的设置把广告权益接入写线；只读余额、静态次数或广告 SDK 的可用回调，都不等于本条线已获得观看权益。
- 【新实现要求】平台交互必须由用户真实完成；程序仅能记录结果和领取免费权益，不能代替用户点击、伪造完成信号或把分享回包当广告完成。
- 【建议】把“可看广告”的只读性与“请求发奖”的写入性拆成两个能力；确认广告尚不可用或用户拒绝时不再调用 `gs.usr.share`。
- 【待实机确认】分享和广告入口是否共用同一服务端发奖条件、叫停后额度是否退回、领取失败能否恢复，旧代码没有真实回包证据。

## 6 失败、恢复、幂等

1. 发前必须落盘动作键、请求体摘要、观察基线与唯一尝试序号；持久化失败则零请求。连接超时、进程崩溃、只收到 `ok` 而未收敛账本，都归为 `Unknown`，恢复只做观察，不重派。
2. 宝箱以新的 `drawCnt`/生成时钟和可领数判断状态；若服务端只给财富总量变化，不能自动归因于本动作，需排除其他进程、其他奖励入口后才能确认。
3. 礼包成功至少需要服务端领取记录、额度计数或明确的权益到账与本次动作关联；只有 `ok`、请求 promise 完成、进程内缓存更新时间都不够。无法关联时保留待核对，不把额度硬减成事实。
4. 超时后禁止用“冷却已过”作为重试许可；重启必须恢复未决意图。只有服务端账本、领取记录证明未发生，且新授权尝试可区分时，才可由显式恢复流程重开额度。
5. 停止后不发新写请求；未知、已确认、明确失败分别保留审计结果。日志用固定字段和错误码，不拼接原始异常对象中的会话信息。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- 领域层：`BenefitBoxLedger`（服务器计数与生成时钟）、`GiftbagOffer`/`GiftbagQuota`、`RewardClaimIntent` 值对象；仅纯计算，不引用网络或数据库。
- 应用层：纯规划器输入只读快照、开关、时钟和未决状态，输出 `Blocked`/`Wait`/`Eligible` 与稳定原因码；执行器由接口注入，负责先持久化后派发。
- 基础设施计划：耐久意图仓库、单账号写互斥、可注入时钟与网关回执分类。真实福利/礼包适配器不是本次交付；没有真实证据前仅保留 Fake 场景。
- 与 VIP、月花的边界：VIP 每日礼包走独立账本；立刻激活型奖励道具 1008 可能消耗月花换档机会，见 VIP 文档，不得把福利宝箱一律归类为“无价权益”。

### 7.1 非目标与既有能力隔离

- 纯 C# 领域测试只证明规则，不会取得广告资格或真实奖励；结果接口区分“规则允许领取”与“平台已确认可发奖”。
- 旧宝箱失败冷却存放在运行状态对象中，重启即失；新实现以耐久动作账本为幂等依据，进程内冷却只能作附加节流。
- 不把宝箱 `rewardTypes` 静态枚举当实际发奖清单，不把一次宝箱领取成功外推为所有礼包都可自动打开。
- 福利宝箱、VIP 每日礼包、免费礼包任意两个入口若可能给同一权益，只以服务端账本判定是否已获得，不以本机不同缓存各自记成功。

## 8 验收要求

- 配置缺失、`drawCnt` 为负、时间为空/未来异常、配置读取失败时，宝箱计划为零动作且没有网关调用；有明确可领状态时最多产生 `8` 条串行候选。
- 用 Fake 时钟验证 `$boxMax`/`$boxCd` 配置优先，缺失时回退 `8`/`3600`；满箱不生成超额领取，下一次成功调用后必须更新快照。
- Fake 网关对第 1 次宝箱请求返回明确失败，后续 `10` 分钟内对同一接口零请求，其他接口状态不被该冷却错误阻断；注入经验拦截错误时不记失败冷却且整轮停止。
- 礼包 `shareId` 只出现 `8`、`15` 或旧线静态配置明确给出的值；ext 不含未登记字段。未授权、额度已满、记录不可解析时 `enter` 与 `share` 都为零请求。
- Fake 重放“持久化失败”“发送前崩溃”“已发送后超时”“服务端已扣额度但响应丢失”四类故障：无重复权益请求，未知状态恢复后只有读；错误日志不含秘密或标识原文。
- 静态/单元测试必须证明三项写功能默认关闭、账号级开关唯一、旧环境变量不会隐式打开新实现。真实广告完成与到账闭环不在纯 C# 单测冒充，列作实机门。

## 8.1 当前实现进度（仅宝箱只读纯规则）

- round30 新增 `BenefitBoxConfigReader` 与 `BenefitBoxStatusReader`（Rules/BenefitBox）：c_benefitBox meta 读取上限/间隔/奖励类型，缺坏配置回退 8/3600；仅 canonical `benefitBoxTot.benefitBox`、非负整数 drawCnt 与有效 resetCntTime、正 now 才输出 known 报告。以内存公式计算可积累数、封顶与下一箱时间，不写回同步。
- round31 新增 `BenefitBoxClaimPlanner` 默认禁用纯快照预检：只有已知可用箱才产生 min(可用数,有效上限) 条空参数 `gs.benefitBox.draw` 预检候选，有效上限默认8且必须为1..8，round32 纠正为非法预算直接阻断 `benefit-box-policy-invalid`（不回退/夹取）；显式未来冷却截止时间阻断，未知状态/禁用/空闲零候选。固定非写入无非耐久意图；另有不可变内存失败冷却记录（普通失败10分钟、成功清空、显式时间），但不分类异常/停止信号、不持久化。候选不是批量发送许可，每次成功后必须刷新状态再判断。
- round33 新增 `MyGardenWorld.Game/BenefitBox/` 最小全快照状态/归一化、唯一 `mygarden.benefitbox.draw {}` 目录、策略/注入时钟前置/关联快照 verifier 与 Host 独立配置/注册/构建工厂。每 tick 最多一个，仅原始 drawCnt>0 发起（不从纯累积量发起）；4适配器+3真实引擎 SQLite测试通过：确认一次重启不重发、默认禁用零派发、Accepted无证据在途跨重启不重发。
- 回执是保守模型假设：同 ActionId 完整快照需 drawCnt 恰减1且 reset 不回退才确认；尚未有真实服务端证据。
- 未实现：持久每接口失败冷却接线、剩余量/刷新后连续多次成功流程的完整验证、重试/错误停止分类、经验保护/奖励库存估值、真实传输/回执实证或统一宿主；现代视频礼包与旧免费礼包均未开始。
- round362 新增宝箱领取尝试持久化链（不发送）：`BenefitBoxDrawAttemptRules`（每 (dayKey, drawNo) 至多一次尝试；Reserved→Pending→Confirmed/LockedUnknown/Rejected；拒绝分类 ServerRejected/EvidenceInsufficient/ExperienceGuard，经验守卫为停止信号而非失败冷却；满 500 失败关闭不截断）+ `BenefitBoxDrawAttemptCodec`（严格 v1 JSON，6 字段）+ `BenefitBoxDrawAttemptFileStore`（原子写/ExclusiveLease）+ `BenefitBoxDrawAttemptCoordinator`（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，Missing 按 Empty，租约忙 Unavailable，写后回读验证）+ Host 组合 `BenefitBoxDrawAttemptHostComposition`（仅配置与存储单例，不注册执行器/传输）。17 新测试，全量 1642 通过。确认仅接受调用方声明的权威证据。

## 9 未验证与待确认

- 【待实机确认】`gs.benefitBox.draw {}` 的奖励明细、经验影响、是否受背包上限影响、满箱后时间是否继续积累、回包与同步的精确字段。
- 【待实机确认】`shareId` 8/15 每日额度、重置时区、分享协议是否在有/无广告 SDK 时都发奖，以及未真实观看而请求是否违反平台或用户授权。
- 【待实机确认】旧免费礼包 `isFreeGiftbag` 的真实行集、各包 `shopId`/`shareId` 映射、`7200` 秒冷却是否单位为秒及服务端是否还有更长冷却。
- 【待确认】旧测试只覆盖注入请求和伪造时间，不能证明 541.0.24 游戏服务器行为；旧规格、注释与“实解值”均为二手依据，真实账号验证留待获授权的独立阶段。
