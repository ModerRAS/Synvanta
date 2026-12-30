# 排除账本归档设计提案（待 lead 评审，未批准不实现）

状态：**提案稿**。本文件只记录核实事实与待决设计，不改变任何生产代码、JSON v1 字段或业务语义。
背景：A 组 8 本、B 组 2 本、C 组 YzCallAttempt 已按 lead 决定落地月分片归档（HEAD dcc9894，3859/3859）。
以下 7 本账本按 lead 2026-12-30 决定继续排除自动归档、保留 live 500 fail-closed；本提案回答
"若以后要归档，须先单独设计可信业务周期截止信号/显式归档日期字段的模型与迁移"这一步。

## 1. 逐本核实事实（源码行号）

| 账本 | Entry 字段 | 相位 | 业务键 | 日期/周期字段 | MaxKeptAttempts |
|---|---|---|---|---|---|
| WeeklyRewardClaimAttempt | AttemptId, WeekKey, Family, ClaimKey, SentUnixMs, Phase, Rejection（Rules L30） | Reserved/Pending/Confirmed/LockedUnknown/Rejected（L13-20） | (WeekKey, ClaimKey) 全局唯一（IsValid L85-95，Reserve L109） | WeekKey 仅非空不透明串（IsValid L89）；无周起始日期；测试存在 week-1 | 500（L77） |
| MailAttempt | AttemptId, Key(MsId, AllId), Phase（L5、L13） | Reserved/Attempted（L7-11） | (MsId, AllId) 全局唯一、at-most-once forever（L57-60） | 无任何日期/时间字段 | 500（L64） |
| SpecialOrderHandinAttempt | AttemptId, Kind, Fingerprint, Phase（L9） | Pending/InFlight/Confirmed/BusinessRejected/Unknown（L5） | Kind + Fingerprint（永不重复预留，L48-51） | 无日期；Fingerprint 为库存要求集合 | 500（L55） |
| PearlHireAttempt | AttemptId, CycleId, CandidateUid, Phase（L12） | Reserved/Attempted/Confirmed（L5-10） | (CycleId, CandidateUid)（cycle 至多一次，L59-60） | 无日期；CycleId 不透明 | 500 |
| TeamOrderPaidRenewAttempt | AttemptId, ChallengeKey, CostYuanbao, SentUnixMs, Phase, Rejection（L19） | Reserved/Pending/Confirmed/LockedUnknown/Rejected（L5-12） | ChallengeKey 不透明串 | 无日期；SentUnixMs 仅发送时间戳、非周期边界 | 500 |
| CyclicNoteAttempt | AttemptId, Key(BatchId, PeriodKey, TaskId), Phase（L6、L12） | Pending/InFlight/Confirmed/BusinessRejected/Unknown/Abandoned（L8） | (BatchId, PeriodKey, TaskId) 唯一（L50-52） | PeriodKey 为调用方提供的权威周期标签；不透明、不推断日期 | 500（L56） |
| CyclicStoryAttempt | AttemptId, Key(BatchId, PeriodKey, OrderIdx), Phase（L6、L12） | Pending/InFlight/Confirmed/BusinessRejected/Unknown（L8） | (BatchId, PeriodKey, OrderIdx) 唯一（L49-52） | PeriodKey 注释：opaque and never inferred（L5） | 500（L56） |

共同现状：7 本均无 HostComposition 归档入口；均无 DayKey/Period(DateOnly)；
SentUnixMs 仅 WeeklyRewardClaim 与 TeamOrderPaidRenew 拥有，且只表示预留时的发送时间，不是周期截止信号。

## 2. 不可放宽的安全边界（沿用 lead 决定）

1. 不得从 BatchId、MsId、AllId、CycleId、ChallengeKey、PeriodKey、Fingerprint 或接收时间猜测日期/周/月。
2. 不得为归档临时加 created-at 字段或按条数截断/轮转；不得把本地时钟当作业务周期边界。
3. 不得临时假定 WeekKey 为 yyyy-MM-dd 或周数，否则会误归档或使旧账本变 Invalid。
4. Pending/InFlight/Unknown（SpecialOrderHandin/CyclicNote/CyclicStory）与 Reserved 永不归档；
   Attempted（Mail/PearlHire）是已尝试、结果未知，不是确认成功，不得改称 Confirmed。
5. 旧文件不自动迁移：任何新增字段/规范化一旦使旧 JSON 变 Invalid，必须显式 fail-closed 并由 lead 批准迁移。

## 3. 待 lead 决定的通用模型（两案）

### 模型 A：显式已关闭周期集合（推荐用于 PeriodKey 类：CyclicNote/CyclicStory）

- 调用方（游戏侧、权威状态来源）显式提供 Archive(IReadOnlyCollection<string> closedPeriodKeys)：
  声明哪些 PeriodKey 已被服务端/玩法状态关闭。归档只移动终态条目且其 PeriodKey 在显式集合内；
  未声明的周期永留 live。归档判定不依赖任何日期解析。
- 分片键改用 PeriodKey 本身（文件 stem-archive-<PeriodKey>，PeriodKey 字符集限 [A-Za-z0-9._-]，其余拒绝），
  每周期分片上限 500。
- ReserveNext 持 live + 全部已知周期分片租约，拒绝 live 或任一分片已存在相同业务键；高水位取全历史 max+1。
- 缺点：PeriodKey 集合无排序；KnownPeriodKeys 扫描依赖文件命名；调用方必须持续提供关闭信号，
  否则分片永远不增长（fail-closed 正确，但不自驱动）。

### 模型 B：显式归档日期字段（推荐用于 WeeklyRewardClaim）

- 契约迁移：Reserve 增加显式 DateOnly archiveBoundary（调用方提供的权威业务周起始日，不是本地时钟）；
  Entry/JSON v2 新增该字段。旧 v1 文件在新规则下变 Invalid，不自动迁移（需 lead 批准一次性迁移工具）。
- WeekKey 规范化为 yyyy-MM-dd（周起始日，DateOnly 回读相等）；归档以 archiveBoundary 严格早于显式
  currentDay（DateOnly）为准；分片按 archiveBoundary 的 yyyy-MM。
- 仅 Confirmed/Rejected 可归档；(WeekKey, ClaimKey) 唯一与高水位规则同 A/B 组。
- 缺点：需要 v2 迁移与旧账本失效处理；archiveBoundary 的权威性完全依赖调用方声明。

### 无周期字段账本（Mail / SpecialOrderHandin / PearlHire / TeamOrderPaidRenew）

- 两模型均不直接适用：它们没有周期概念，只有全局唯一键。归档只能依赖键已关闭的显式信号：
  建议 Archive(IReadOnlyCollection<业务键> closedKeys)，调用方声明哪些键已被权威状态关闭，
  终态条目按显式集合归档；分片按键哈希分桶（需 lead 批准桶数与命名），ReserveNext 须跨全部桶校验唯一键。
- 备选：维持排除（当前状态），仅保留 live 500 fail-closed；等游戏侧出现可信批次关闭事件后再设计。
  默认推荐：维持排除，因为没有任何现成权威关闭信号可接。

## 4. 每本推荐（待 lead 拍板）

| 账本 | 推荐模型 | 前置条件 |
|---|---|---|
| WeeklyRewardClaimAttempt | 模型 B（周起始日期契约 + v2 迁移） | lead 批准 WeekKey 规范化与旧文件 Invalid 策略 |
| CyclicNoteAttempt / CyclicStoryAttempt | 模型 A（显式关闭 PeriodKey 集合） | lead 批准分片键改为 PeriodKey 与命名规范 |
| MailAttempt / PearlHireAttempt / SpecialOrderHandinAttempt / TeamOrderPaidRenewAttempt | 维持排除 | 除非出现可信关闭信号，否则不设计 |

## 5. 验收标准（若 lead 批准某模型后）

- 逐本独立提交；真实文件端到端 + 故障注入 + 租约持有期间写入探测；相位×信号矩阵；
  非法/缺失关闭信号零写；分片 499/500/501；高水位跨多分片；DI 无自动副作用；DIP 守卫；
  完整 Release --no-restore --no-incremental 构建 + 全量测试。

## 6. 当前状态

本提案未改任何代码。7 本账本维持 live 500 fail-closed、排除自动归档。等待 lead 评审第 3-4 节。