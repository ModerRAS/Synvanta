# 周活跃、成长之路与等级奖励：玩法要求与限制

> 研究基线：旧仓库 `main`（提交 `7766d68`），旧代码核对版本 `541.0.24`。只读核对 `work/task-extra-config.mjs`、`work/task-extra-progress.mjs`、`work/task-extra-state.mjs`、`work/task-extra-line.mjs`、`work/level-reward-config.mjs`、`work/level-reward-progress.mjs`、`work/level-reward-state.mjs`、`work/automation-settings-defaults.mjs`、`work/automation-settings-normalize.mjs`。本文不含花艺三线达档和商城 giftbag 礼包。

## 1 玩法是什么

本页覆盖四类『已有进度、只差点领取』的到达型奖励，彼此账本与接口独立：

- **周活跃任务**：`c_task_week` 的档位奖励；账号同步 `taskTot.week.progress[类型]` 表示当前周活跃分，`recvMap` 表示已领，达标后可领对应任务宝箱。

- **成长之路积分宝箱**：`c_task_roadGrow` 的 `$grade` 档；`roadGrow.score` 为成长积分，`gradeRecord` 为已领档下标；达到档位门槛才可领。

- **任务系统等级奖励**：`c_task_sys_lvl` 的等级档；读 `taskTot.sysMap[分类].lvl`、`lvlRwds`，达到等级且档位在客户端可见上限内可补领。

- **成长之路等级节点**：`c_task_roadGrow` 的节点奖励；`roadGrow.progress[2]`（缺省回退账号等级）和 `recvMap` 决定是否到达、是否已领。

这些都是『可领取』，不是自动把未达成条件变成达成。它们**不产生新收益、不改变养成步骤**；达成仍由玩家正常花园行为完成。旧代码注释称相关配置奖励不含经验道具 `2`，这是静态配置线索，不是到账实测。

## 2 自动化范围与非目标

【旧行为】存在多条实现，能力和启用口径并不一致：

- `work/task-extra-state.mjs`：一次领取轮先处理周活跃，再重读账本计算成长积分宝箱；`work/task-extra-line.mjs` 是旧接线。接口自称从未实机验证。

- `work/level-reward-state.mjs` / `work/level-reward-progress.mjs`：等级奖励与成长之路**节点**，两条写接口自称从未实机验证，默认关闭、只认显式 `true`。

- `work/automation-settings-defaults.mjs` 与 `work/automation-settings-normalize.mjs`：周活跃、宝箱中心默认却是 `true` / 非显式 `false` 即开，与领取模块的显式 `true` 存在冲突；见第 5 节。

【新项目非目标】不自动做任务、不购买/消耗资源刷活跃或积分、不领取节点外的成长之路其他入口、不处理花艺三线/花坊/商城礼包、不调用旧混淆方法探测接口、不把未到达的下一档提前领取。
- 不自动领取经验/随机奖励导致养成顺序变化：即使当前配置不含经验，也必须保留奖励到账证据要求，不能将注释当保证。

- 不为了重试而额外拉同步或反复探测；观察使用既有同步刷新预算。

## 3 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| W-01 | 周活跃只允许 `gs.taskWeek.recv {id}`，`id` 必须是配置中当前达标且未领的档位任务 ID；宝箱只允许 `gs.roadGrow.recvBox {idx}`，`idx` 是 `$grade` 的零基下标，不是门槛 10/25/60/100。 | 必须 | `work/task-extra-config.mjs` 顶部协议注释、`TASK_EXTRA_IFACES`；`work/task-extra-progress.mjs` `toWeekAction`/`toBoxAction` |
| W-02 | 周活跃必须同时满足：周账本明确、活跃值明确、开关开启、尚未领、`activity>=threshold`；任一未知不领。 | 必须 | `work/task-extra-progress.mjs` `buildWeekEntries` |
| W-03 | 周已领判定需同时防两种 `recvMap` 形态：按 `taskId` 精确命中，或按周活跃类型给出已领条数且 `tier.idx<=该条数`；无法判定均按已领保守处理，不得因字段形态偏差重领。 | 必须 | `work/task-extra-progress.mjs` `getTaskExtraProgress` 的 `claimedCountByType` 与 `buildWeekEntries` |
| W-04 | 周活跃跨周按周一 00:00（旧本地周口径）重置：新周 `progress` 按 0、`recvMap` 按空计算；旧周账本不得决定新周已领。跨周判定来源须可审计。 | 必须 | `work/task-extra-config.mjs` 顶部周重置注释与 `getLocalWeekStartMs`/`isSameLocalWeek`；`work/task-extra-progress.mjs` `resetByWeek` |
| W-05 | 成长积分宝箱必须同时满足：宝箱账本明确、积分明确、开关开启、`gradeRecord` 不含该 `idx`、`score>=门槛`；数组存在但空表示全未领，缺失或非法表示未知。 | 必须 | `work/task-extra-progress.mjs` `buildBoxEntries`、`getTaskExtraProgress` |
| W-06 | 宝箱应在该轮周活跃领取完成后，重新读取账本再计算；不得用领周活跃前的旧积分决定后续宝箱。 | 必须 | `work/task-extra-config.mjs` 顶部顺序注释；`work/task-extra-state.mjs` `runTaskExtraClaimRound` |
| W-07 | 任务系统等级奖励仅允许 `gs.taskSys.recvLvlRwd {classify,lvl}`；需 `lvlRwds` 明确、开关开启、档位未领、不超过 `maxLvl`，并已到达该等级。 | 必须 | `work/level-reward-config.mjs` `LEVEL_REWARD_IFACES`；`work/level-reward-progress.mjs` `buildSysEntries`、`toSysAction` |
| W-08 | 等级未知时旧实现只允许尝试『最小未领且不超过 maxLvl 的档位』，原因是客户端 tar 语义；这是推断式尝试，不是已证实可领，新实现默认应等待等级明确，除非有新的接口契约证据支持。 | 建议 | `work/level-reward-progress.mjs` `buildSysEntries`：`reached !== false` 与 `levelUnknownBlocked`；【新实现不得直接继承推断式领取】 |
| W-09 | 成长之路等级节点仅允许 `gs.roadGrow.recv {id}`；需 `recvMap` 明确、开关开启、节点未领、当前等级明确且 `node.level<=currentLevel`。节点与积分宝箱是两套开关/账本，不得串用。 | 必须 | `work/level-reward-config.mjs` `LEVEL_REWARD_IFACES`；`work/level-reward-progress.mjs` `buildRoadEntries`、`toRoadAction` |
| W-10 | 等级节点进度优先 `roadGrow.progress[2]`，缺失可回退账号等级；两者都无则未知不领。积分宝箱只认成长积分，不得用账号等级替代。 | 必须 | `work/level-reward-progress.mjs` `getLevelRewardProgress`；`work/task-extra-progress.mjs` `getTaskExtraProgress` |
| W-11 | 每轮限额与失败冷却必须逐动作生效；旧默认每轮 5 个、失败冷却 10 分钟。新实现不得以无限循环替代。 | 必须 | `work/task-extra-state.mjs` `DEFAULT_MAX_CLAIMS_PER_ROUND=5`、`TASK_EXTRA_FAILURE_COOLDOWN_MS=10*60*1000`；`work/level-reward-state.mjs` `DEFAULT_MAX_CLAIMS_PER_ROUND=5`、`LEVEL_REWARD_FAILURE_COOLDOWN_MS=10*60*1000` |
| W-12 | 新实现写前必须耐久记录意图；超时/会话不明/回执不能关联时保持未决，不重发，不继续领取下一项可能改变奖励或账本的动作。 | 必须 | `cross-cutting-rules.md`；对照 `work/task-extra-state.mjs`、`work/level-reward-state.mjs` 的旧请求流程【新实现不得直接继承先发后记】 |
| W-13 | 响应成功和本地 `claimed` 仅代表已发送/候选终态线索，不等于奖励已到账；必须有服务端新账本、回执或对账证据。 | 必须 | `cross-cutting-rules.md`；旧实现 `runActions`、`createActionTracker` 使用方式 |
| W-14 | 所有未验证写开关在新项目默认关闭、仅显式开启。旧中心默认 `true` 不能继承为新默认。 | 必须 | 顶层任务约束；`work/automation-settings-defaults.mjs` 与 `work/task-extra-state.mjs` `resolveTaskExtraSettings` 冲突 |

## 4 协议与数据

- 读数据（登录同步，旧模块称无需额外请求）：`taskTot.week.progress[3026]`、`taskTot.week.recvMap`、`taskTot.week.uTime`；`taskTot.sysMap[1].lvl/lvlRwds`；`roadGrow.score`、`gradeRecord`、`recvMap`、`progress[2]`、`uTime`、`cTime`。旧实现兼容 `$taskTot`/`$roadGrow` 包装。

- 周活跃写接口：`gs.taskWeek.recv`，参数 `{id}`；数据来自 `c_task_week` 的档位（注释示例 5 档，任务 ID 30260001..30260005，门槛依次 100/200/350/500/650，以实际配置为准）。

- 积分宝箱写接口：`gs.roadGrow.recvBox`，参数 `{idx}`；来自 `c_task_roadGrow` 的 `$grade=[10,25,60,100]` 示例与 `$gradeReward`；这些只是旧配置注释，h5 版本可变，必须读取已验签/已解码配置，不硬编码四档。

- 任务等级写接口：`gs.taskSys.recvLvlRwd`，参数 `{classify,lvl}`；旧默认分类 `1`、奖励列 `rwdO`、`$maxLvl` 缺省上限 `10`（注释称旧版客户端 11/17 档不可见）。表 `c_task_sys`、`c_task_sys_lvl`。

- 成长之路节点写接口：`gs.roadGrow.recv`，参数 `{id}`；表 `c_task_roadGrow`，等级进度的类型键默认 `2`。

- 奖励必须按解析后的当前配置与游戏权威账本核验；旧注释明确指出等级奖励从元宝变成金币等配置会演进，不能把元宝写死。奖励明细是否到账必须有服务端账本支持。

## 5 默认值、开关、依赖与排序

1. 【旧实现默认冲突】`resolveTaskExtraSettings` 对周活跃与宝箱均要求 `settings?.claimTaskWeekReward === true`、`settings?.claimRoadGrowBoxReward === true`；但中心默认值两键均为 `true`，normalize 对缺失按 `!==false` 生成 `true`。这会让『完全没配置』与『经中心补齐后』表现不同，读起来像关实际可能开。新实现只采纳一个事实来源，默认全部 `false`，配置加载/校验/展示必须一致。
2. 【旧实现等级奖励】`resolveLevelRewardSettings` 对 `claimLevelSysReward` 与 `claimRoadGrowReward` 均只认严格 `true`；中心默认与 normalize 也是 `false`/严格布尔。仍应在新实现统一配置管线，不能直接把旧代码当作已实现新默认开关。
3. 【旧实现禁用短路】`work/task-extra-state.mjs` 两开关都关时零请求、甚至不订阅同步刷新，只留诊断；新实现同样必须在任何网络或状态写入前完成门控。
4. 【旧实现限额】任务线 `maxPerRound` 缺省 5，先限制周活跃候选再限制宝箱候选，各自 `limitActions`；因此两阶段启用时单轮最多可发 `5+5=10` 个请求，而不是总计 5。等级奖励线缺省总上限 5，候选顺序为等级系统奖励再成长之路节点；已领或在 10 分钟冷却内的动作先剔除再截断。
5. 【新实现要求】默认周活跃、积分宝箱、任务系统等级、成长之路节点四个写开关全关；只读预览不产生网络写。开启任何一个都不得借用另一个的开关或账本；若要统一一个总开关，必须另立规格与测试，不隐式推断。
6. 【排序】旧任务线严格周活跃→刷新→积分宝箱；等级线按等级系统→成长节点，最终以配置顺序/节点顺序输出后截断。新实现继续保留依赖顺序，但遇到未决动作立即停止该依赖链，不跳过未决继续下一项。

## 6 失败、恢复、幂等

- 【旧行为】`runTaskExtraClaimRound` 注入 `request/log/mergeSync/tracker/terminalStore`，会话过期、请求超时通过 `shouldThrow` 上抛，其他普通失败记冷却。`work/level-reward-state.mjs` 使用同一 `action-executor` 家族：`claimed` 与 `cooldownUntil` 都是内存 tracker 查询，未注入 tracker 时不可依赖跨轮去重。

- 【旧行为】周活跃线索里有终态哈希持久化目录 `task-week-terminal-claims`：用 `hashClaimTerminalKey`，确认后尝试落盘并写 `persisted`，失败仍放进程内哈希集合并如实标 `persisted:false`。这是确认后的补充记忆，不是发送前的耐久意图；是否涵盖宝箱/等级奖励本次未完全核实，不能假设全链持久。

- 【旧行为】任务线存在 `taskMission_\d+ 已领取` 的错误文本匹配与已领终态处理；这类文本匹配脆弱，新实现不得只靠错误文案判最终成功。

- 【新实现要求】每个动作独立稳定身份：周活跃按业务周+任务 ID，宝箱按 `idx`，等级档按分类+档位，节点按节点 ID；账号间隔离。发送前持久落盘；结果不明保持未决，只重读权威状态并尝试关联，不自动重发、不凭超时到期解除。

- 【新实现要求】周跨期时旧周未决动作不得带入新周自动重发；先结算旧动作的证据或明确保留人工待核对，再单独开始新周。宝箱与节点同属 `roadGrow` 但写入不同，需防止并发写把积分/等级推进后造成推断错位；未决时不得凭别的领取改变账本冒认本动作成功。

- 【失败关闭】同步缺失、字段类型异常、`gradeRecord`/`recvMap`/`lvlRwds` 缺失、进度未知、配置缺失、权限/会话异常、落盘失败均不写。已有普通失败冷却到期只是再次允许评估，不代表上次未知结果可以重发。

## 7 在 Synvanta 里的纯 C# 落点（计划）

- 领域模型：`WeeklyActivityRules`、`RoadGrowRewardRules`、`LevelRewardRules`，输入为不可变观察快照、配置视图、开关、时钟/周期事实，输出候选动作与逐项拒绝原因；规则不读写文件。

- 配置层：游戏专属 `GrowthRewardCatalog` 把 `c_task_week`、`c_task_roadGrow`、`c_task_sys(_lvl)` 解码为已校验 DTO；明确 `weeklyType`、分类、上限、奖励列约定，配置变更不得硬编码成常量。

- 应用层：`ClaimWorkflow` 按『计划→耐久意图→单次派发→证据/账本→下一阶段』编排；周活跃与成长积分宝箱为有依赖的两阶段，等级奖励和节点为独立动作族；阶段之间只重读已有权威观察或通过受预算限制的刷新。

- 适配层：独立协议映射、权威时间/本地周边界实现、持久动作账本与脱敏日志；在真实协议证据不足前仅 Fake 适配器。

## 8 验收要求

1. **周活跃表驱动**：门槛以下零动作、恰好等于门槛可领；活动未知、promise/类型非法、账本缺失零动作；按 taskId 与按 type 的两种 recvMap 均已领时绝不重复；同周多次运行只发一次；跨周清零后可领而不会受上一周已领影响。
2. **周期边界**：以可注入时钟覆盖周日→周一 00:00 前后、UTC 与本地日不一致、`uTime` 缺失/畸形；周期归属必须来自明确时区策略并可解释，不能直接散落系统本地时间。实质服务端重置时刻仍列为待实机确认。
3. **积分宝箱**：使用固定伪数据验证 `idx` 从 0 开始而非门槛值；分数达到/差 1、已领/未领、`gradeRecord` 缺失/类型错均走正确分支；先周活跃后重读、不可用旧快照算宝箱。
4. **开关一致性**：空设置、缺键、`false` 对四个新写开关全部零派发；中心 UI、配置规范化、规则消费三处投影一致；单独启用一个开关不会带起另外三个。
5. **限额与冷却**：每轮按动作族上限截断且排序稳定（复现旧 `5+5` 语义）；10 分钟冷却内同动作零写、其他未冷却候选不受影响；限额后余项留给下一轮而非记为完成。
6. **等级边界**：等级奖励 `lvl>maxLvl` 永不发；等级未知时新实现等待明确而不来自信探测；节点等级回退仅在主进度缺失时发生；节点已领、等级不足、进度缺失不生成动作；配置奖励列切换时只按当前配置生成并核验。
7. **故障/幂等**：注入每个阶段的崩溃、超时、拒绝、过期、成功但回执无账本变化、成功且计数或等级账本吻合等情形，断言先写意图、至多一次派发、未知阻断后续依赖、重启零自动重发、只有确证终态才能进入完成账本；哈希账本落盘失败必须暴露且不得假装持久。
8. **无危险继承**：不得复制旧中心默认开启与引擎严格 true 的双口径；不得只凭响应成功标确认；不得因冷却结束或新周期自动清掉未知；测试日志不含账号 ID、昵称、token、cookie 等隐私。

## 9 未验证与待确认

- 【从未实机验证-旧源码自述】`gs.taskWeek.recv`、`gs.roadGrow.recvBox`、`gs.taskSys.<等级接口>`、`gs.roadGrow.recv` 的真实返回体、幂等语义、失败码与频率/风控均无本次可确认的运行时证据；本任务禁止联网与真实游戏调用，故未做实测。

- 【待实机确认】旧注释虽有 2026-12-16『默认开启』记载，但领取模块仍只认显式 true；没有本次可核验的端到端门禁证据证明四键全部安全启用。新实现一律默认关闭，实机通过并记录请求/账本前后/花费/回滚证据后才可逐项讨论开放。

- 【待实机确认】周活跃重置是客户端本地 MONDAY 00:00 推断还是服务端权威切换，时区、延迟跨点、`uTime` 对应范围；`recvMap` 真实键是 taskId 还是活跃类型（旧源码明确承认 schema 与客户端索引不一致），按双形态保守判定可能少领，新实现需确认权威表示。

- 【待实机确认】宝箱 `$grade` 与奖励列的真实上线版本、是否含经验/随机道具、宝箱领取是否即时改变 `score`、领取周活跃是否即时改变 `score`；旧注释的 5 档/4 档/无经验只是旧配置线索。

- 【待实机确认】任务系统等级未知时尝试最小未领档是否安全、`$maxLvl` 截断真实行为、等级奖励从 rwdO 变更后的到账；`gs.taskSys.<混淆方法>`具体运行时名称仅能由受控映射证据确认，不能猜拼。

- 【未完全核实】周活跃终态账本是否只覆盖周任务、是否覆盖宝箱和等级奖励；各位点旧代码先发后记还是暂存内存、失败冷却表持久性；正常奖励的实际到账字段与账本递增形态。统一按『只有证据可确认，写前必须持久意图』的新要求处理，不继承旧测试声称。

- 【新实现不继承】默认开启/双口径配置、无 tracker 的隐式内存去重、先发后记、仅凭错误文本或 `ok` 判成功、等级未知时推断式领取、缺少稳定周期与账号隔离的哈希键、把配置无经验当作永远不会影响养成。

## 8.1 领取尝试持久化链（round352）

- `MyGardenWorld.Rules/WeeklyRewards/WeeklyRewardClaimAttemptRules`（四族统一账本：WeeklyActivity/ScoreBox/SysLevel/RoadNode；Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；每 (weekKey, claimKey) 至多一次尝试，拒绝/未知锁定不重试当周；严格递增 ID、weekKey/claimKey 非空、sent>=0；保留 500）+ `WeeklyRewardClaimAttemptCodec`（严格 v1 JSON，7 字段）+ `MyGardenWorld.Game/WeeklyRewards/WeeklyRewardClaimAttemptFileStore`（原子写/ExclusiveLease，错误 weekly-reward-claim-attempt-file-lock-busy/unavailable）+ `WeeklyRewardClaimAttemptCoordinator`（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `WeeklyRewardClaimAttemptHostComposition`（仅配置与存储单例）。17 新测试；完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1471 通过/0 失败。满足 W-12 写前耐久意图；确认只接受调用方声明的权威账本证据（W-13）。仍不发送。

## 当前实现进度（round133）

- 已落地仅纯Rules `WeeklyGrowthRewardEligibilityRules`：周活跃、成长积分宝箱、系统等级、成长之路节点四族独立默认关Policy/Evidence/Decision；需配置账本明确已知、明确未领、无pending、当前值达正阈值且目标正/索引合法；等级CurrentLevel明确且不得超过客户端MaxLevel，节点优先显式road进度否则账号等级回退，未知拒。
- 4新Rules测试，本轮重建完整实跑Rules531+Game142=673通过，0警告错误。仅纯事实候选非实机授权；无同步/配置解析、真实已领数组/周重置、耐久意图/回执到账证据、冷却/跨族协调/Game/Host策略或请求发送。

### round134 增补

- 新增纯 `WeeklyRewardActionIdentity`：四族结构身份含不透明AccountScope与族专属精确字段；周活动需正TaskId+非空白BusinessWeekKey，积分箱GradeIndex非负0合法，SysLevel分类与等级正，节点ID正；跨族字段/未知枚举/空账号拒。不派生周、不认证范围，仅结构相等可作未来账本键。3新Rules测试；本轮重建完整实跑Rules534+Game142=676，0警告错误。仅身份非防碰撞序列化/耐久防重/证据/请求或授权。

### round135 增补

- 纯 `WeeklyRewardActionCooldownRules`/`WeeklyRewardActionCooldown(Identity,Until?)`：每动作身份绑定失败冷却值，仅显式业务拒写10分钟（饱和取晚不缩短），过期查询不阻但不自动清，仅显式权威成功清同一身份；坏身份/坏钟failclosed。每轮5仅常量，未实现预算计数。3新Rules测试；本轮重建完整实跑Rules537+Game142=679，0警告错误。纯值无持久/证据分类/自动资格接入/Host发送，非授权。

### round136 增补

- 纯内存 `WeeklyRewardRoundBudgetRules`：每账号独立轮状态，五次Started含业务拒占额，Reserve置Pending、MarkInFlight、Settle仅InFlight；Confirmed/拒清pending留次数，Unknown保留active阻所有推进；仅Ready显式RollToNextRound清空，坏态归一Empty。3新Rules测试；本轮重建完整实跑Rules540+Game142=682，0警告错误。无持久/自动时钟或证据/冷却组合/实际四族编排/Host发送，非授权。

### round137 增补

- 纯 `WeeklyRewardRoundBudgetCodec` v1严格4外层字段version/attemptsStarted/phase/activeAction（null或精确8字段结构身份）；区分空白/语法/schema（含嵌套无效身份）/非1版本/外层状态语义错误，只有有效状态可Serialize。3新Rules测试；本轮重建完整实跑Rules543+Game142=685，0警告错误。仅编解码，无文件Store锁恢复/真实账号轮证据/自动联动/Host发送，非授权。

### round138 增补

- Game `WeeklyRewardRoundBudgetFileStore`显式路径Read三态（坏codec保留错误不覆写）；Write严格BudgetCodec验证后CreateNew临时文件WriteThrough/Flush(true)+Move，可选合作.lock租约互斥（Write不自动取锁/不强规范）。2新Game真实临时FS测试；本轮Game完整144实跑通过，Rules543未改未重跑（上轮实跑）总687，0警告错误。无协调器/自动回读/真实轮账号证据/自动资格冷却/Host发送，非授权。

### round139 增补

- Game `WeeklyRewardRoundBudgetCoordinator`五?四显式操作Reserve/MarkInFlight/Settle/Roll在可选合作.lock内Read→纯转移→必要时Write→回读校验；Missing Empty、Invalid不覆、layout busy unavailable、无效转移Rejected原态，无变化不建文件，IO/回读失败不宣称成功不重试。3新Game真实临时FS测试；本轮Game完整147实跑通过，Rules543未改未重跑（上轮通过）总690，0警告错误。无真实轮/账号证据/自动冷却资格联动/Host发送，非授权。

### round140 增补

- 纯 `WeeklyRewardActionCooldownCodec` v1严格3外层（version受支持、until null/正long、activeAction精确8字段结构身份）；分空白/语法/schema（含嵌套非法身份与类型）/版本/state错误，Serialize仅有效冷却。3新Rules测试；本轮重建完整实跑Rules546+Game147=693，0警告错误。仅编解码，无FileStore锁恢复/真实业务失败证据/自动冷却预算资格联动/Host发送，非授权。

### round141 增补

- Game `WeeklyRewardActionCooldownFileStore`显式路径保存单身份绑定冷却值，Read Missing/Valid/Invalid不覆坏；Write严格Codec验证后CreateNew临时文件WriteThrough/Flush(true)+Move，可选合作.lock租约互斥但Write不自动获锁。2新Game真实临时FS测试；本轮Game完整149实跑通过，Rules546未改未重跑（上轮通过）总695，0警告错误。无多动作协调账本/实际失败证据/自动到期或资格联动/Host发送，非授权。

### round142 增补

- `WeeklyRewardActionCooldownCoordinator`构造绑定单文件期望结构身份，可选合作.lock内Read→身份匹配→仅显式业务拒/权威成功→必要Write→回读Equal才Applied；Invalid/忙/身份不符Unavailable不覆，拒/坏钟不写，空成功幂等不建文件，IO/回读失败不宣称成功。3新Game真实临时FS测试；本轮Game完整152实跑通过，Rules546未改未重跑（上轮通过）总698，0警告错误。仅手工声明/记录非真实证据/自动分类/资格预算授权/Host发送，无掉电保证。

### round143 增补

- 纯 `WeeklyRewardAdmissionRules.Evaluate(action,budget,cooldown,now,eligibility)`：结构有效/冷却身份精确匹配真实动作、正时间、冷却未阻、预算Ready无active且<5次、Eligibility非null且true才admissible候选；不写不预留，不证明Eligibility对应此动作或真实来源。3新Rules测试；本轮重建完整实跑Rules549+Game152=701，0警告错误。未接双文件预检/真实证据/Host发送，非授权。

### round144 增补

- 纯 `WeeklyRewardActionBindingRules`：四族动作身份与证据目标字段绑定，仅Kind/目标键匹配有效，忽略阈值/进度/奖励事实与opaque账号周；只结构绑定非资格/授权。3新Rules测试；本轮重建完整实跑Rules552+Game152=704，0警告错误。尚未Game联合双文件预检/真实证据/原子预留/Host发送。

### round145 增补

- Game `WeeklyRewardAdmissionFilePreflight`四族Evaluate只读组合纯Eligibility→证据非null动作目标绑定→预算文件→冷却文件→AdmissionRules；绑定失配false不读文件但返Eligibility；文件Invalid不评估不覆，Missing预算Empty冷却按有效动作Empty，缺store/坏codec有错误不写；Evaluated真仅完成判断（可不可准入），无租约顺序读非原子无预留。3新Game真实FS测试；本轮Game完整155实跑通过，Rules552未改未重跑（上轮通过）总707，0警告错误。无真实账号周/配置同步到Eligibility证据/自动记录拒绝或到账/Host发送，非授权。
