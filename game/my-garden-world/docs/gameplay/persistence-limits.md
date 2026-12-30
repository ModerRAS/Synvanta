# 持久化边界（单文件 1 MiB / JSON 深度 8）

> 状态：已落地的边界保证，不是全程序 JSON 的全局上限。只描述走下列明确入口的账本/冷却文件；
> 非账本 JSON 入口（观察/回执规范化、配置与数据表解码、状态页等）不在本保证范围内，
> 它们各自的解析深度与体积上限以对应模块代码为准，不得据此文档外推。

## 1. 单文件上限：1 MiB（按 UTF-8 字节计）

- 上限值：`1_048_576` 字节（1 MiB），是单个账本文件的上限，不是目录总量。
- 适用入口：`FileSystemLedgerStorage.TryWriteTextAtomic` 与 `TryReadText`
  （`game/my-garden-world/src/MyGardenWorld.Game/Persistence/FileSystemLedgerStorage.cs`）。
  只有经该存储读写的文件才受此保证；直接 `File.ReadAllText` 等旁路不适用。
- 写：写前按 `Utf8NoBom.GetByteCount(text)`（UTF-8 字节数，不是字符数）检查；
  超过上限直接返回 `false`，不创建临时文件、不改动已有目标文件；恰好 1 MiB 可写。
- 读：从流最多读取 `上限 + 1` 字节（`ReadBoundedText`），不信任文件长度、也不用
  `ReadToEnd` 无界读；读到上限以上即判 `Invalid`。写后回读验证走同一有界读取。
  恰好 1 MiB 可读；1 MiB + 1 字节判 `Invalid`。
- 多字节字符按字节计：例如 U+00E9 是 2 字节、U+1F600 是 4 字节，
  字符数不足 1 MiB 但字节数超限的文本同样被拒绝。

## 2. JSON 深度上限：8（根值算第 1 层）

- 深度按 `JsonDocumentOptions.MaxDepth` 的语义计数：根值是第 1 层；
  深度 8 的文档可解析，深度 9 在解析时抛 `JsonException`（失败关闭）。
- 共享常量：`StrictJsonDocumentOptions.DocumentOptions`
  （`game/my-garden-world/src/MyGardenWorld.Game/Persistence/StrictJsonDocumentOptions.cs`），
  `MaxDepth = 8`，并禁止尾逗号与注释。当前直接使用它的文件存储为：
  `FlowerUpgradeGuardCooldownFileStore` 与 `ShareRewardCultivationCooldownFileStore`。
- 严格 v1 Codec（如 `FlowerRackSellAttemptCodec`）各自内联相同的
  `MaxDepth = 8` + 禁尾逗号/注释选项：深度 9 映射为该 Codec 的 `json-invalid` 错误；
  深度 8 解析成功后由结构/类型校验决定（如未知字段为 `schema-invalid`）。
  内联选项与共享常量目前是两处写法，数值与严格性一致，但共享常量尚未被全部 Codec 引用。
- 深度上限只在解析时生效：解析通过不代表结构合法，结构/版本/状态校验仍独立进行；
  超限文档不会被“修复”后接受。

## 3. 不在本保证范围内的入口

- 非账本 JSON 入口：`*ObservationNormalizer`、`*ReceiptNormalizer`、
  `GameDataTableDecoder`、配置读取、状态页 JSON 等使用默认 `JsonDocument.Parse`
  （默认深度 64）或其他解析路径的入口，不受深度 8 保证。
- 任何不经 `FileSystemLedgerStorage` 的文件读写不受 1 MiB 保证。
- `JsonSerializer` 默认反序列化入口不受深度 8 保证，除非该入口显式设置了同样的选项。

## 4. 验收证据

- 边界测试：`FileSystemLedgerStorageTests`（恰好 1 MiB 可读写、1 MiB + 1 写失败且原文件不变、
  多字节按字节计、读回上限）与 `FlowerRackSellAttemptCodecTests` /
  `FlowerRackSellAttemptCodecDepthTests`（深度 8 解析成功但类型拒绝、深度 9 精确 `json-invalid`、
  尾逗号/注释拒绝）。JSON v1 语义未改变。

## 5. BenefitBox 归档限制（仅结构完整性）

- 归档入口：`BenefitBoxDrawAttemptLocalEntry` 是默认关闭的显式本地入口（`Archive` /
  `ReserveNext`），Host 只注册、不自动调用；不接真实会话/传输，不发送任何请求。
  触发方式由调用方显式选择（Manual / CrossDay / BeforeReserve / CapacityPressure）。
  `BenefitBoxDrawAttemptArchiveTrigger` 仅为调用方标签：`Archive` 忽略该参数，
  所有触发值产生完全相同的归档内容、结果与是否写盘；它只供调用方在自身日志中
  记录调用原因，不门控、不跳过、不改变归档行为。
- 归档内容：仅 `Confirmed` 终态条目；`Pending` / `Reserved` / `LockedUnknown` / `Rejected`
  不得进入归档。归档只校验结构完整性（字段、阶段、唯一 AttemptId），不防本地篡改：
  本地文件被改动后仍可能通过结构校验，归档不是可信历史证据。
- 分片与容量：按 `DayKey` 的 `yyyy-MM` 月分片（`…-archive-yyyy-MM.json`），每分片独立
  `MaxArchivedAttemptsPerMonth = 500`，与实时账本的 `MaxKeptAttempts = 500` 分离；
  分片满时归档该月返回 `Unavailable`，不跨月合并、不轮转旧分片。
- DayKey 契约：`DayKey` 强制 `yyyy-MM-dd` 真实日历日期；拼错的键会在 `IsValid` 层被拒绝，
  不会把其它日的 Confirmed 条目误归档。
- 尝试编号：归档后实时账本清空时，`ReserveNext` 读实时账本与全部月分片取 `max + 1`，
  杜绝归档后编号复用；调用方自编 AttemptId 仍须全局单调。
  并发保证：`IBenefitBoxDrawAttemptStore` 的租约只覆盖单个存储（单个文件路径），
  没有跨 live 与分片的单一租约令牌。`ReserveNext` 先取 live 租约、再按月键升序取
  全部已知分片租约，并在持有全部租约期间读全历史 max 与内联预留（分片集合只在
  live 租约持有后枚举）；拿不到 live 或任一分片租约时返回 `Unavailable` 且不写盘，
  释放后重试会重新读 max，安全且不产生重复 AttemptId（不依赖读与预留分离时
  两个并发调用同取 `max + 1` 的失败）。JSON v1 与业务语义不变。
- `(DayKey, DrawNo)` 全历史唯一：`ReserveNext` 在持有 live 与全部已知分片租约期间保留
  分片账本并与实时账本一起检查 `(DayKey, DrawNo)`；若实时账本或任一分片已存在该
  `(DayKey, DrawNo)` 条目，返回 `DrawDayAlreadyAttempted`、attemptId 为 0 且实时账本
  零写（检查先于任何写盘），不得以 `max + 1` 重新预留。不同日同 `DrawNo` 正常通过；
  拒绝不消耗编号，下一次合法预留仍取全历史 `max + 1`。
- 归档账本非终态/无效拒绝：归档分片只接受 `Confirmed` 终态条目。`TryMergeArchive` 在
  写入前拒绝非 `Confirmed` 的待归档条目或已存分片条目、结构无效输入与重复 AttemptId，
  归档返回 `Unavailable` 且不写分片；`ReserveNext` 同样在写盘前拒绝无效分片读取、
  超 `MaxArchivedAttemptsPerMonth` 的分片账本或含非 `Confirmed` 条目的分片账本
  （返回 `Unavailable`），不以实时账本单独 `max` 绕过检查。
- 自定义路径：归档路径由 `IBenefitBoxDrawAttemptArchiveResolver.ForMonth` 生成，
  保留实时账本的父目录；自定义路径不在 Host 默认组合内，须显式注册解析器。

## 6. A 组 8 个账本月分片归档（2026-12-31）

- 适用账本：`FlowerArtFirstShareAttempt`、`GardenLandActionAttempt`、
  `GardenLandHarvestAttempt`、`FreeWaterAttempt`、`MaterialShopPurchaseAttempt`、
  `MaterialShopRefreshAttempt`、`PearlDailyFreeAttempt`、`ResidentOrderSubmitAttempt`。
  结构与 `FlowerRack` 三店一致：每店独立 `*ArchiveFileStore` / `*ArchiveResolver` /
  `*ArchiveCoordinator` / `*LocalEntry`；Host 保留 live 注册，增
  `ArchiveStorePathForMonth`、resolver 与 LocalEntry 注册（默认关闭、无自动调用），
  动态月分片不进 `LedgerCatalog` / Console / Web。
- 归档内容：仅 `Confirmed` / `Rejected` 且 `DayKey` 严格早于显式 `currentDayKey`；
  `Reserved` / `Pending` / `LockedUnknown`、当日与未来日永不归档。
- 租约与重试：`Archive(currentDayKey)` 先取 live 租约、再按月份升序取目标分片租约，
  全部预检（缺失分片视为空；坏/非法/超 500/超 1 MiB/锁忙 → `Unavailable` 零写）后才写
  分片并回读，再写裁剪后的 live 并回读；失败时 live 保持原状，重试完全相同条目幂等跳过。
- 预留：`ReserveNext`（`MaterialShopRefreshAttempt` 无 AttemptId，改用
  `TryReserveChecked`）先取 live 租约、再按月份升序取全部已知分片租约，每分片只读一次并
  校验 `IsValid` 与终态；拒绝 live 或任一分片已存在的相同业务键（见各店唯一键：
  `(DayKey, FlowerArtId)`、`(DayKey, Action, LandId)`、`(DayKey, LandId)`、
  `(DayKey, SlotIndex)`、`(DayKey, ShopId)`、`(DayKey, RefreshNo)`、`DayKey`、
  `(DayKey, BoxId, OrderId)`）；编号取 live 与全部分片 `max AttemptId + 1`。
- `DayKey` 全部收紧为 canonical `yyyy-MM-dd`（`DateOnly` 解析后回读相等），旧非规范文件
  变 `Invalid` 且不自动迁移；JSON v1 字段与业务语义不变。

## 7. 显式关闭周期集合归档：WeeklyRewardClaim / CyclicNote / CyclicStory（2026-12-31）

- 适用账本：`WeeklyRewardClaimAttempt`（`WeekKey` 为不透明原始字符串，不做日期解析
  或规范化，JSON v1 字段不变）、`CyclicNoteAttempt` 与 `CyclicStoryAttempt`
  （`PeriodKey` 同样不透明，归档复用现有 Codec，JSON 字段不变）。三本均已按显式
  关闭周期集合模型接入：`CyclicNoteAttempt` 归档终态仅 `Confirmed` /
  `BusinessRejected` / `Abandoned`，业务键 `(BatchId, PeriodKey, TaskId)`；
  `CyclicStoryAttempt` 归档终态仅 `Confirmed` / `BusinessRejected`，业务键
  `(BatchId, PeriodKey, OrderIdx)`；两本的 `Pending` / `InFlight` / `Unknown` 永留
  live，`Abandoned` 归档后保持原相位终态，不计为确认。`CyclicNoteAttempt` 的归档入口为
  `CyclicNoteAttemptLocalEntry.Archive(closedPeriodKeys)`；关闭集合校验、终态
  （仅 `Confirmed` / `BusinessRejected` / `Abandoned`，`Pending` / `InFlight` / `Unknown`
  永留 live）、分片命名与每周期 `MaxArchivedAttemptsPerPeriod = 500`、租约与
  `ReserveNext` 语义与 WeeklyRewardClaim 一致，业务键为
  `(BatchId, PeriodKey, TaskId)`；`Abandoned` 归档后保持原相位终态，不计为确认。
  `CyclicStoryAttempt` 归档入口为 `CyclicStoryAttemptLocalEntry.Archive(closedPeriodKeys)`，
  关闭集合校验、分片命名、每周期 `MaxArchivedAttemptsPerPeriod = 500`、租约与
  `ReserveNext` 语义同样与 WeeklyRewardClaim 一致。两本均新增最小 Host 组合仅注册
  live store、resolver 与默认关闭 LocalEntry，不接策略、执行器或后台任务。
- 归档入口：`WeeklyRewardClaimAttemptLocalEntry.Archive(closedWeekKeys)` 无 Trigger、
  默认关闭，Host 只注册 resolver 与 LocalEntry，不自动调用、不接真实会话/传输。
  `closedWeekKeys` 由调用方显式声明关闭的周期集合；集合为 `null` 或含 `null` / 空串 /
  超长（UTF-8 字节不在 1..64）键 → 整次 `Unavailable` 零写；空集合或无可归档条目 →
  `NoArchivableEntries` 零写；重复键去重。未声明关闭的周期永不归档，不用系统时钟、
  发送时间戳或条数阈值推断关闭。
- 归档内容：仅 `Confirmed` / `Rejected` 且 `WeekKey` 在关闭集合中的条目；
  `Reserved` / `Pending` / `LockedUnknown` 即使 `WeekKey` 已关闭也永留 live。
- 分片命名：`live stem + "-archive-" + WeekKey 的 UTF-8 小写十六进制 + 原扩展名`，
  单射且不把原始键拼入路径；解码时非法 hex / 非法 UTF-8 / 超限名称 → `Unavailable`
  零写，不静默忽略隐藏分片。
- 容量：每 `WeekKey` 独立分片，`MaxArchivedAttemptsPerPeriod = 500`，不跨周期共享，
  live 仍 500；分片写入后超 500 → `Unavailable`，不截断、不轮转。
- 租约：`Archive` 先取 live 租约、再按解码后 `WeekKey` 的 `StringComparer.Ordinal` 升序
  取目标分片租约，预检通过后写分片并回读，再裁剪 live 并回读，`finally` 逆序释放；
  `ReserveNext` 持 live 与全部已知分片租约直至写入回读完成，跨分片取 `max AttemptId + 1`，
  live 或任一分片已有的 `(WeekKey, ClaimKey)` 永久拒绝（attemptId=0、零写）。
