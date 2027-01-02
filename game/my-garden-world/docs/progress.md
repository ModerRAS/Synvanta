# 《我的花园世界》纯 C# 重写进度

> 本文只记真实落地的代码和实际执行过的检查；本节日期均为 2026-12-27。未列出的玩法尚未开始实现，需求仍在 [docs/gameplay/README.md](gameplay/README.md)。未完成实机验证前，任何写动作都不会进入生产默认开启。

## 已落地

> 2026-12-31（显式关闭周期集合归档）按 lead 决定落地 `WeeklyRewardClaimAttempt`、`CyclicNoteAttempt`、`CyclicStoryAttempt` 三本不透明周期键归档：周期键原值不解释为日期、JSON v1 字段不变；`Archive(closedWeekKeys/closedPeriodKeys)` 显式接收关闭集合（null/坏键→`Unavailable` 零写，空集合或无可归档条目→`NoArchivableEntries` 零写，重复去重），仅关闭集合内周期且终态可归档（Weekly `Confirmed`/`Rejected`；CyclicNote `Confirmed`/`BusinessRejected`/`Abandoned`，`Abandoned` 保持原相位终态；CyclicStory `Confirmed`/`BusinessRejected`），`Pending`/`InFlight`/`Unknown`（及 Weekly 的 `Reserved`/`LockedUnknown`）永留 live；分片名 `live stem + "-archive-" + 周期键 UTF-8 小写十六进制 + 原扩展名`（周期键 UTF-8 字节 1..64，解码非法→`Unavailable` 零写）；每周期独立 `MaxArchivedAttemptsPerPeriod=500`，live 仍 500；`Archive` 先 live 租约后目标分片按解码键 Ordinal 升序租约、全预检后写分片回读再裁剪 live，`ReserveNext` 持 live+全部已知分片租约、跨分片高水位、拒绝 live/归档已有业务键；Host：Weekly 增 resolver+LocalEntry，CyclicNote/CyclicStory 新增最小组合仅注册 live store+resolver+LocalEntry（默认关闭、无自动调用、无策略/执行器）。完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 4096 通过/0 失败；Synvanta.Automation.slnx Release 构建 0 警告 0 错误、全测试 175 通过/0 失败。仍不发送。
>
> 2026-12-30（每日审计整改）修复：`0b8455d` Make 归档解析器以 live 路径为基（`KnownMonthKeys` 不再双重 `-archive` 前缀），真实文件集成测试 5/5；`BenefitBox` `ReserveNext` 拒绝 live/归档分片已存在 `(DayKey, DrawNo)`；`GoldCollect` `TryMergeArchive` 对 existing 同样要求终态，三店 `ReserveNext` 统一 live/分片 `IsValid`+分片终态单遍校验；`LedgerStatusWebServer` 活跃任务完成即移除、503 处理器独立有界槽。完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 3070 通过/0 失败。仍不发送。
>
> 2026-12-31（A 组 8 本月分片归档）按 lead 决定落地 `FlowerArtFirstShare`、`GardenLandAction`、`GardenLandHarvest`、`FreeWater`、`MaterialShopPurchase`、`MaterialShopRefresh`（无 AttemptId：`TryReserveChecked` 特例）、`PearlDailyFree`、`ResidentOrderSubmit` 八个账本的月分片归档：仅 `Confirmed`/`Rejected` 且 `DayKey` 严格早于显式 `currentDayKey` 可归档；每店独立月分片 `MaxArchivedAttemptsPerMonth=500`、live 仍 500；`Archive` 先 live 租约后目标分片按月升序租约、全预检后写分片回读再裁剪 live；`ReserveNext`/`TryReserveChecked` 在 live+全已知分片租约内只读一次校验、跨全部分片高水位并拒绝已归档业务键（MaterialShopRefresh 键 `(DayKey, RefreshNo)`、PearlDailyFree 键 `DayKey`）；八店 `DayKey` 全部收紧为 canonical `yyyy-MM-dd`；Host 保留 live 注册并增 `ArchiveStorePathForMonth`/resolver/LocalEntry（默认关闭、无自动调用）；共享填充测试 `AttemptLedgerFullFailClosedTests` 三处非规范填充键改为规范日期，`FileStoreContractTests`/`LedgerContractRegistryTests` 登记 8 个新 `*ArchiveFileStore`。完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 3591 通过/0 失败。仍不发送。
>
> 2026-12-29（花架三店月分片归档）按 lead 决定落地 `FlowerRack{Make,GoldCollect,Sell}Attempt` 月分片归档：仅 `Confirmed`/`Rejected` 且 `DayKey` 严格早于当日可归档，`Reserved`/`Pending`/`LockedUnknown` 永不归档；每店独立月分片 `MaxArchivedAttemptsPerMonth=500`；默认关闭 `*LocalEntry`（`Archive`/`ReserveNext` 租约内高水位）；三店 `DayKey` 统一强制 canonical `yyyy-MM-dd`；动态分片不入 `LedgerCatalog`。完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 3025 通过/0 失败。仍不发送。

> 2026-12-28（单实例归属探测）`LedgerStatusWebServer.IsOurServerRunningAsync`：启动前以 1 秒超时探测 `GET /api/status`，须 HTTP 200 且响应含 `summary` 才认定端口上的既有实例归属本服务；`Console serve` 探测到已有实例时报 `already running` 并退出 1，而非并行开第二套监听（对应 C-02）。1 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1838 通过/0 失败。仍只读、不写文件、不发游戏请求。
>
> 2026-12-28（本机回环只读状态页）`LedgerStatusWebServer`（Host，`HttpListener` 仅绑定 `127.0.0.1:43722`，端口占用不回退到其他地址；`GET /` HTML 表格 + `GET /api/status` JSON 每次现扫 `LedgerStatusScanner`，非回环 Host→403、非 GET→405、未知路径→404；取消令牌 Stop 监听器以释放 `GetContext` 阻塞）+ `MyGardenWorld.Console serve <state-directory> [--port N]`。3 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1837 通过/0 失败。仍只读、不写文件、不发游戏请求；账号/凭据/设置写面未接入。

> 2026-12-28（只读控制台）`MyGardenWorld.Console`（`status <state-directory>`，退出码 0/1/2，只读不写文件、不发请求）+ `MyGardenWorld.Host` 的 `LedgerStatusScanner`：43 条 Catalog 显式 `Name`/`FileName`，反射实例化后只调无参 `Read()`，无 `Read()` 的存储回退 `TryRead(out ledger)`（`Ok`→`Valid`、Missing/Invalid 直透），异常→`Error`。5 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1834 通过/0 失败。仍不发送。
>
> 2026-12-28（审计整改第四批）账本校验与容量下沉：20 个条目账本的 `IsValid` 下沉 `MaxKeptAttempts=500` 上限与业务键唯一校验，`Reserve` 满额失败关闭拒绝（`*attempt-ledger-full`），`CustomerOrderSubmit`/`WaterwheelBucket` 沿用 `MaxRetainedEntries` 仅补 `IsValid` 上限；`FlowerArtFirstShare` 补 `LockedUnknown`/`Rejected` 终态与 `Rejection` 分类字段（Codec 升 5 字段，`Reserve` 增 `IsValid(next)` 守卫，Coordinator 增终态方法）。完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1820 通过/0 失败。仍不发送。

> 2026-12-28（审计整改第一批）边界审计 P1/P2 修复：CyclicStory/CyclicNote verifier 改为与 Confirmation 共用唯一合法转移校验（当前账本 InFlight/Unknown→Confirmed、非法/删除/回退/插入/错目标 Indeterminate；冲突按 Outcome/ReceiptId/LedgerJson 判，同回执多观测确认）；TeamOrderPaidRenew 确认要求四计数/余额非负且 `balanceBefore>=cost && balanceBefore-cost==balanceAfter` 精确扣减；MaterialShopPurchase/ResidentOrderSubmit Reserve 拒绝非递增 ID 且 Append 后 IsValid 守卫；PearlHire 候选逐元素校验 null/uid<=0、重复冲突拒绝、Planner SelectedUid>0 防御；NormalizeMultiplier 有限超大 double 回落 2；ExperienceGuardFollowStateCodec 改 JsonDocument+HashSet 重复键拒绝；FlowerUpgradeGuardCooldownFileStore 目录→Invalid 且 Update 写后回读验证；E2E/HostComposition 测试改用一致的 InFlight 基线与当前投影。完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1736 通过/0 失败。
>
> 2026-12-28（审计整改第二批）边界审计 P1/P2 修复：20 个 *AttemptRules 的 Reserve 拒绝非递增 attemptId 且 Append 后以 IsValid(next) 守卫，17 个 Coordinator 映射新增 IdNotIncreasing；FlowerRackGoldReceiptRules.Evaluate 先验所有计数 >=0，负值 Indeterminate；43 个 *FileStore 的 Read 改为打开优先（仅 FileNotFound/DirectoryNotFound→Missing，Unauthorized/IO→Invalid），Write 写后持锁回读验证、目录目标失败；WaterwheelBucketFailureCoordinator.CheckPending 三态（Pending/NotPending/Unavailable）；Host 9 对成对组合改用 RegisterFileStoreOnce（同路径 no-op、不同路径抛错）；并发 Reserve 测试按递增顺序门控。完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1820 通过/0 失败。仍不发送。
>
> 2026-12-28（审计整改第三批）Coordinator 预期异常契约统一：全部 28 个 *Coordinator.cs 的 43 个 Write 路径 catch 站点统一为四类（IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException），此前约半数只接 IOException/UnauthorizedAccessException，FileStore.Write 抛出的 ArgumentException（状态非法）与 InvalidOperationException（租约未持有）会逃逸协调器失败关闭路径。FileStore 的 FileNotFound/DirectoryNotFound 打开优先语义与 Codec 的 Json/Format 语义未动。完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1829 通过/0 失败。仍不发送。
>
> 2026-12-28（round364）材料商店刷新尝试持久化链：`MaterialShopRefreshAttemptRules` + `MaterialShopRefreshAttemptCodec`（严格 v1 JSON，6 字段）+ `MaterialShopRefreshAttemptFileStore`（原子写/ExclusiveLease）+ `MaterialShopRefreshAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，Missing 按 Empty，租约忙/Invalid Unavailable，写后回读验证）+ Host 组合 `MaterialShopRefreshAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, refreshNo) 至多一次尝试，拒绝/未知锁定不重试当日，满 500 失败关闭。25 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1681 通过/0 失败。仍不发送，确认只接受关联账本证据（MS-13）。
>
> 2026-12-28（round363）免费水滴领取尝试持久化链：`FreeWaterAttemptRules` + `FreeWaterAttemptCodec`（严格 v1 JSON，6 字段）+ `FreeWaterAttemptFileStore`（原子写/ExclusiveLease）+ `FreeWaterAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，Missing 按 Empty，租约忙/Invalid Unavailable，写后回读验证）+ Host 组合 `FreeWaterAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, slotIndex) 至多一次尝试，拒绝/未知锁定不重试当日，满 500 失败关闭。14 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1656 通过/0 失败。仍不发送。
>
> 2026-12-28（round362）福利宝箱 draw 领取尝试持久化链：`BenefitBoxDrawAttemptRules` + `BenefitBoxDrawAttemptCodec`（严格 v1 JSON，6 字段）+ `BenefitBoxDrawAttemptFileStore`（原子写/ExclusiveLease）+ `BenefitBoxDrawAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，Missing 按 Empty，租约忙 Unavailable，写后回读验证）+ Host 组合 `BenefitBoxDrawAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, drawNo) 至多一次尝试，拒绝/未知锁定不重试当日，满 500 失败关闭。17 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1642 通过/0 失败。仍不发送。
>
> 2026-12-28（round361）pearl 每日免费领取尝试持久化链：`PearlDailyFreeAttemptRules` + `PearlDailyFreeAttemptCodec`（严格 v1 JSON，5 字段）+ `PearlDailyFreeAttemptFileStore`（原子写/ExclusiveLease）+ `PearlDailyFreeAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，Missing 按 Empty，租约忙 Unavailable，写后回读验证）+ Host 组合 `PearlDailyFreeAttemptHostComposition`（仅配置与存储单例）；每 dayKey 至多一次尝试，拒绝/未知锁定不重试当日，满 500 失败关闭。16 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1625 通过/0 失败。仍不发送。
>
> 2026-12-28（round360）waterwheel 收桶尝试持久化链：`WaterwheelBucketAttemptRules` + `WaterwheelBucketAttemptCodec`（严格 v1 JSON，6 字段）+ `WaterwheelBucketAttemptFileStore`（原子写/ExclusiveLease）+ `WaterwheelBucketAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `WaterwheelBucketAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, bucketNo) 至多一次尝试，拒绝/未知锁定不重试当日，满 500 失败关闭。17 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1609 通过/0 失败。仍不发送。
>
> 2026-12-28（round359）customer-orders 提交尝试持久化链：`CustomerOrderSubmitAttemptRules` + `CustomerOrderSubmitAttemptCodec`（严格 v1 JSON，7 字段）+ `CustomerOrderSubmitAttemptFileStore`（原子写/ExclusiveLease）+ `CustomerOrderSubmitAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `CustomerOrderSubmitAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, npcId, orderFingerprint) 至多一次尝试，拒绝/未知锁定不重试当日，满 500 失败关闭。17 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1592 通过/0 失败。仍不发送。
>
> 2026-12-28（round358 审计整改）P0-1/P1：`ReceiptProofBinding` 移除 `IsBound`，`BindingDescription` 降为描述性签发标签；`CyclicStoryReceiptConfirmation`/`CyclicNoteReceiptConfirmation` 与两个 `*ReceiptAdoptionStore` 改为从原始 `Observation` 重验（`Applied`/`AppliedNoChange` + `ActionId` 链接 + 恰一不同严格回执 + `granted` + 唯一合法确认转移），`CyclicStoryVerifier`/`CyclicNoteVerifier` 以 `BindingDescription` 签发 proof 并与采纳兼容（新增 verifier→adoption 端到端测试与伪造拒绝测试）。P1：12 条 `*AttemptRules` 的 `Reserve` 达 `MaxKeptAttempts=500` 时失败关闭拒绝（`*attempt-ledger-full`），不再截断丢锁；`CustomerOrderSubmitAttemptRules` 漏网 `RemoveRange` 同步修复；新增 `AttemptLedgerFullFailClosedTests` 23 个。完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1575 通过/0 失败。仍为本地声明模型，无受信任签发者、真实授权/发送/到账。
>
> 2026-12-28（round357）flower-rack 出售尝试持久化链：`FlowerRackSellAttemptRules` + Codec（严格 v1 JSON，7 字段）+ `FlowerRackSellAttemptFileStore`（原子写/ExclusiveLease）+ `FlowerRackSellAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `FlowerRackSellAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, sellKey) 至多一次尝试，拒绝/未知锁定不重试当日。17 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1556 通过/0 失败/0 跳过（1539+17）。仍不发送。
>
> 2026-12-28（round356）flower-rack 金币收取尝试持久化链：`FlowerRackGoldCollectAttemptRules` + Codec（严格 v1 JSON，7 字段）+ `FlowerRackGoldCollectAttemptFileStore`（原子写/ExclusiveLease）+ `FlowerRackGoldCollectAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `FlowerRackGoldCollectAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, collectKey) 至多一次尝试，拒绝/未知锁定不重试当日。17 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1539 通过/0 失败/0 跳过（1522+17）。仍不发送。
>
> 2026-12-28（round355）flower-rack make 尝试持久化链：`FlowerRackMakeAttemptRules` + Codec（严格 v1 JSON，6 字段）+ `FlowerRackMakeAttemptFileStore`（原子写/ExclusiveLease）+ `FlowerRackMakeAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `FlowerRackMakeAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, artId) 至多一次尝试，拒绝/未知锁定不重试当日。17 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1522 通过/0 失败/0 跳过（1505+17）。仍不发送。
>
> 2026-12-28（round354）resident-orders 提交尝试持久化链：`ResidentOrderSubmitAttemptRules` + Codec（严格 v1 JSON，7 字段）+ `ResidentOrderSubmitAttemptFileStore`（原子写/ExclusiveLease）+ `ResidentOrderSubmitAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `ResidentOrderSubmitAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, boxId, orderId) 至多一次尝试，补位新 orderId 可再尝试。17 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1505 通过/0 失败/0 跳过（1488+17）。仍不发送。
>
> 2026-12-28（round353）garden-land 浇水/播种/免费催熟尝试持久化链：`GardenLandActionAttemptRules`（Water/Plant/SpeedUpFree 三动作统一账本）+ Codec（严格 v1 JSON，8 字段）+ `GardenLandActionAttemptFileStore`（原子写/ExclusiveLease）+ `GardenLandActionAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `GardenLandActionAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, action, landId) 至多一次尝试。17 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1488 通过/0 失败/0 跳过（1471+17）。仍不发送。
>
> 2026-12-28（round352）weekly-and-growth-rewards 领取尝试持久化链：`WeeklyRewardClaimAttemptRules`（四族统一账本）+ Codec（严格 v1 JSON，7 字段）+ `WeeklyRewardClaimAttemptFileStore`（原子写/ExclusiveLease）+ `WeeklyRewardClaimAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `WeeklyRewardClaimAttemptHostComposition`（仅配置与存储单例）；每 (weekKey, claimKey) 至多一次尝试。17 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1471 通过/0 失败/0 跳过（1454+17）。仍不发送。
>
> 2026-12-28（round351）garden-land 收获尝试持久化链：`GardenLandHarvestAttemptRules` + Codec（严格 v1 JSON，6 字段）+ `GardenLandHarvestAttemptFileStore`（原子写/ExclusiveLease）+ `GardenLandHarvestAttemptCoordinator`（Reserve→Pending→Confirmed/LockedUnknown/Rejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `GardenLandHarvestAttemptHostComposition`（仅配置与存储单例）；每 (dayKey, landId) 至多一次尝试，拒绝/未知锁定不重试当日。18 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1454 通过/0 失败/0 跳过（1436+18）。仍不发送。
>
> 2026-12-28（round350）邮件尝试 Host 组合：`MailAttemptHostComposition` 仅注册配置与 `MailAttemptFileStore` 单例，不注册 IStrategy/执行器/传输/回执发送；2 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1436 通过/0 失败/0 跳过（1434+2）。仍不发送。
>
> 2026-12-28（round349）为紫打call尝试 Host 组合：`YzCallAttemptHostComposition` 仅注册配置与 `YzCallAttemptFileStore` 单例，不注册 IStrategy/执行器/传输/回执发送；2 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1434 通过/0 失败/0 跳过（1432+2）。仍不发送。
>
> 2026-12-28（round348）主线任务奖励尝试 Host 组合：`MainTaskRewardAttemptHostComposition` 仅注册配置与 `MainTaskRewardAttemptFileStore` 单例，不注册 IStrategy/执行器/传输/回执发送；2 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1432 通过/0 失败/0 跳过（1430+2）。仍不发送。
>
> 2026-12-28（round347）培育尝试 Host 组合：`CultivationAttemptHostComposition` 仅注册配置与 `CultivationAttemptFileStore` 单例，不注册 IStrategy/执行器/传输/回执发送；2 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1430 通过/0 失败/0 跳过（1428+2）。仍不发送。
>
> 2026-12-28（round346）月花尝试 Host 组合：`MonthFlowerAttemptHostComposition` 仅注册配置与 `MonthFlowerAttemptFileStore` 单例，不注册 IStrategy/执行器/传输/回执发送；2 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1428 通过/0 失败/0 跳过（1426+2）。仍不发送。
>
> 2026-12-28（round345）分享奖励尝试 Host 组合：`ShareRewardAttemptHostComposition` 仅注册配置与 `ShareRewardAttemptFileStore` 单例，不注册 IStrategy/执行器/传输/回执发送；2 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1426 通过/0 失败/0 跳过（1424+2）。仍不发送。
>
> 2026-12-28（round344）珍珠雇佣尝试 Host 组合：`PearlHireAttemptHostComposition` 仅注册配置与 `PearlHireAttemptFileStore` 单例，不注册 IStrategy/执行器/传输/回执发送；2 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1424 通过/0 失败/0 跳过（1422+2）。仍不发送。
>
> 2026-12-28（round343）特价单交花尝试 Host 组合：`SpecialOrderHandinAttemptHostComposition` 仅注册配置与 `SpecialOrderHandinAttemptFileStore` 单例，不注册 IStrategy/执行器/传输/回执发送；2 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1422 通过/0 失败/0 跳过（1420+2）。仍不发送。
>
> 2026-12-28（round342）材料商店购买尝试持久化链：Rules `MaterialShopPurchaseAttemptRules`（Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；每 (dayKey,shopId) 至多一次尝试，拒绝/未知锁定不重试当日；IsValid 严格递增 ID、shopId>0、goldCost>0、sent>=0；MaxKept 500）+ Game Codec（严格 v1 JSON，7 字段）+ FileStore（原子写/ExclusiveLease；租约忙 `material-shop-purchase-attempt-file-lock-busy`、不可用 `material-shop-purchase-attempt-file-lock-unavailable`）+ Coordinator（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，租约忙 Unavailable、写后回读验证）+ Host 组合（仅配置与存储单例）。14 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1420 通过/0 失败/0 跳过（1406+14）。仍不发送：确认只接受权威证据。
>
> 2026-12-28（round341）队伍订单付费续期尝试持久化链：Rules `TeamOrderPaidRenewAttemptRules`（Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；每 challengeKey 至多一次尝试，拒绝/未知锁定均不重试；IsValid 严格递增 ID、cost>0、sent>=0；MaxKept 500）+ Game Codec（严格 v1 JSON，6 字段）+ FileStore（原子写/ExclusiveLease；租约忙 `team-order-paid-renew-attempt-file-lock-busy`、不可用 `team-order-paid-renew-attempt-file-lock-unavailable`）+ Coordinator（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，租约忙 Unavailable、写后回读验证）+ Host 组合（仅配置与存储单例）。18 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1406 通过/0 失败/0 跳过（1388+18）。仍不发送：确认只接受权威证据。
>
> 2026-12-28（round268）回执确认账本采纳决策：Game 新增 CyclicStoryReceiptConfirmation/CyclicNoteReceiptConfirmation（纯决策、无 IO）：仅 Verifier 结果 Confirmed 且含 AuthoritativeSuccess proof、回执 TryRead 严格匹配目标且 outcome=granted 时才采纳回执账本（与当前账本内容相等 → AlreadyAdopted，否则 Adopt）；Failed/无 proof/rejected/目标不符一律 Reject。8 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1005 通过/0 失败/0 跳过（997+8）。仍决策-only：不写文件/账本，不发送，持久化由调用方决定。
>
> 2026-12-28（round267）回执归一化接入 Host 组合：CyclicStory/CyclicNoteEvaluationHostComposition 各注册 ReceiptNormalizer（位于账本 Normalizer 之前，GetRequiredService 仍返回账本归一化器）；新增 2 个 Host 端到端测试——DI 解析 ReceiptNormalizer 归一化原始回执 JSON、构造 Applied 关联观测后用 DI 解析的 IActionVerifier 判定 Confirmed（AuthoritativeSuccess），且无 IStrategy。聚焦 12 通过，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 997 通过/0 失败/0 跳过（995+2）。仍评价-only：不注册执行器/传输/协调器，不发送、不写账本，真实回包未实机。
>
> 2026-12-28（round266）故事/便签回执原始 JSON 归一化：Game 新增 CyclicStoryReceiptNormalizer/CyclicNoteReceiptNormalizer（IObservationNormalizer，ReceiptNormalizer 引用 v1），严格要求 application/json、UTF-8、JSON 对象恰 6 个唯一字段且整数/字符串类型严格，再经 CreateEventUpdate 复核 outcome 与 canonical ledgerJson，畸形/重复/越界/坏 outcome 一律 NormalizationException；归一化输出单条 EventUpdate，可直接进入 round265 Verifier 判定。18 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 995 通过/0 失败/0 跳过（977+18）。仍评价-only：归一化仅把原始回执字节转为观测证据，不注册执行器/传输，不发送、不写账本，真实回包形状未实机验证。
>
> 2026-12-28（round265）故事/便签权威回执证据模型：Game 新增 CyclicStoryRewardReceipt/CyclicNoteRewardReceipt（回执建模为引擎 EventUpdate，合同 `mygarden.cyclicstory/note.ledger.receipt` v1、恰 6 个唯一字段且 batchId/periodKey/taskId|orderIdx/outcome/receiptId/ledgerJson 严格匹配动作参数、ledgerJson 须 canonical），CyclicStoryVerifier/CyclicNoteVerifier 仅在同 ActionId、Applied/AppliedNoChange、回执账本等于当前账本且 granted 时账本已离开基线时返回 Confirmed（AuthoritativeSuccess proof），rejected 且账本仍为基线时返回 Failed（AuthoritativeRejection proof）；畸形/冲突/陈旧回执 Indeterminate，未关联或隔离回执不确认，本地账本变化仍 NeedMoreEvidence。20 新测试（聚焦 30 通过），完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 977 通过/0 失败/0 跳过。仍评价-only：回执只是观测内的权威事件证据，非真实服务器回包/传输/会话，无发送、无账本写回、无真实奖励到账。
>
> 2026-12-28（round264）CyclicNote 评价-only Host 接线：Game 新增 CyclicNoteEvaluationContracts/Values/State/ObservationNormalizer/ActionCatalog/PreconditionEvaluator/Verifier（严格 canonical v1/v2 账本整快照、仅 `mygarden.cyclicnote.ledger.evaluate`、Verifier 永不 Confirmed），Host 新增 CyclicNoteEvaluationHostComposition 仅注册 Schema/Normalizer/Catalog/Precondition/Verifier（无 IStrategy/执行器/传输/协调器/文件存储）；5 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 957 通过/0 失败/0 跳过。无发送、无账本写回、无奖励确认，真实传输/会话/回执仍缺。
>
> 2026-12-28（round263）CyclicStory 评价-only Host 接线：Game 新增 CyclicStoryEvaluationContracts/Values/State/ObservationNormalizer/ActionCatalog/PreconditionEvaluator/Verifier，Host 新增 CyclicStoryEvaluationHostComposition 仅注册 Schema/Normalizer/Catalog/Precondition/Verifier（无 IStrategy/执行器/传输/协调器/文件存储）；5 新测试，完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 952 通过/0 失败/0 跳过。Verifier 永不 Confirmed，本地账本变化非权威回执。
>
> 2026-12-28（round251）当前HEAD e5ad240重新构建与947全测复核：无源码变更，实际dotnet build MyGardenWorld.slnx -c Release --no-restore --no-incremental完整Rules/Game/Host/Cli成功0警告0错误约6.84秒；从新产物dotnet test同解决方案-c Release --no-build两测试程序集通过汇总947成功/0失败/0跳过约7.49秒。工作树仅本轮文档记录。仍仅本地游戏级验证，真实Host/RPC/发送/授权/到账及其他玩法缺口未完成，goal active。

| 范围 | 位置 | 实际验证 | 未完成 |
| --- | --- | --- | --- |
| 引擎通用生产组合 `HostApplication.BuildWithGame` | engine main `7c9b0fc`，已 cherry-pick 到游戏分支 `ba68474` | 引擎 Release clean build；全量 173 项通过（此提交后）；新 GameCompositionTests 3 项 | 真实游戏宿主还没接入；默认 `Build` 仍是 Fake 演示 |
| 游戏项目图通用规则 | engine main `c008d54`/`74b7e0f`，已 cherry-pick 到游戏分支 `7096610`/`fa61a0f` | 架构测试 12 项；加入游戏项目后引擎全量 175 项通过 | — |
| 玩法要求与索引：27 个领域 + 跨玩法规则 + 索引 | `docs/gameplay/`，游戏提交 `7a62d16` | 文档结构/标题/索引链接只读检查；未连接游戏 | 各篇第 9 节未验证项保持未验证 |
| 协议 schema 资料编译器（纯 C#） | `src/MyGardenWorld.Rules/Protocol/` | 4 项单测通过；另用临时工具对旧仓库 `work/game-pkg-latest/tar/game.js` 实测编译出 1,594 个 `mo.DS.setSingle` schema（约 12 ms），核对 `IArg_sign` 的 `patchDay:0`、`IArg_recvGradeRwd` 的 `gradeIdx:0`，临时工具已删除，未入库 | 版本/兼容审计尚未实现 |
| 协议响应解码器（纯 C#） | `src/MyGardenWorld.Rules/Protocol/ProtocolResponseDecoder.cs`、`GameTextCodec.cs` | 新增 15 项测试，规则项目累计 85 项。覆盖嵌套类型解析、Date 毫秒到 ISO、map/数组、未知类型保持、`d` 混淆字段、仿 `G.ISign` 实际声明形状；文本编解码与旧 JS 参考向量一致 | 只用合成数据/实际 schema 声明核对，未用真实网络响应；响应错误语义与登录会话未接 |
| 静态配置表解码器（纯 C#） | `src/MyGardenWorld.Rules/Configuration/GameDataTableDecoder.cs` | 7 项测试；游戏方案全量 100 项通过（规则 85 + 适配/闭环 15）。另用临时工具与旧 JS 逐值对照旧仓库全部 17 份 `work/g-data.*.text`：5,375 张表、10,182,554 个叶子值，0 差异；临时工具/输出已删除，未入库 | 配置版本选择与真实文件来源尚未接入新程序 |
| 签到静态配置读取器（纯 C#） | `src/MyGardenWorld.Rules/SignIn/SignStaticConfig.cs` | 新增 12 项测试；游戏方案全量 112 项通过（规则 97 + 适配/闭环 15）。与旧 JS 对旧仓库全部 17 份配置逐项对比：每日/累计档与元数据一致，含 3,400 个数值叶，0 差异；临时工具已删除。缺失配置返回空，存在但 GRADE 元数据无效时规划配置失败关闭；补签开关恒为 false | 宿主尚未从官方文件装载配置，也未固定配置版本/哈希；奖励字段只作只读资料，渠道/七日/补签均不进入动作 |
| 协议请求签名与帧编码（纯 C#） | `src/MyGardenWorld.Rules/Protocol/GameRequestSigner.cs`、`GameTextCodec.cs` | 新增 11 项测试（9 个旧 JS `gameParam` 向量、WebSocket 分帧文本、非 BMP 编码）；游戏方案全量 123 项通过（规则 108 + 适配/闭环 15）。签名和编码结果与旧 JS 逐字节一致 | 只构造 `a/sign` 与 request 帧文本，不含网络、登录、计时或重试；未向真实服务器发送 |
| 协议入站分帧与连接关联核心（纯 C#） | `src/MyGardenWorld.Rules/Protocol/GameWebSocketProtocol.cs`、`GameWsConnectionCore.cs` | 新增 5 项测试；游戏方案全量 132 项通过（规则 117 + 适配/闭环 15）。覆盖多段 `$#|#$` 帧、坏/非对象分块计数、未知/重复/串连接回包分类、最短 1 秒超时阈值、超时后迟到回包、断线返回待定请求、重连序号重置与旧轮次回包隔离 | 只做内存关联状态机，无真实 Socket/计时器/自动重连；没有登录握手、账号凭据或生产宿主 |
| 游戏宿主组合（`MyGardenWorld.Host`） | `src/MyGardenWorld.Host/MyGardenWorldHostComposition.cs`、`MyGardenWorld.slnx` | 新增 3 项游戏测试并改造 SQLite 闭环：`CreateSignConfiguration` 从原始静态配置得到规划配置；`AddMyGardenWorldSign` 注册 6 个签到端口；`BuildSignHost` 调 `HostApplication.BuildWithGame`。成功用例经真实引擎确认一次签到且重启不重发；缺配置用例即使开关全开也派发 0 次。游戏方案 135 项通过（规则 117 + 适配/宿主 18）；引擎全量 175 项和架构规则 12 项通过 | 仍由测试世界注入 `IObservationSource`/`IActionExecutor`；没有真实传输/登录、可执行 CLI/控制台、配置文件来源验证与凭据管理 |
| 离线诊断 CLI 与资料检查器 | `src/MyGardenWorld.Cli/`、`src/MyGardenWorld.Host/Diagnostics/` | 实际 Release 构建 0 警告 0 错误；4 项命令测试通过。真实运行 `inspect-config` 对旧 `g-data.69b61.text` 退出 0，报告有 60 个每日档、4 个累计档（7/14/21/28）、补签关闭；真实运行 `inspect-schema` 对旧 `game.js` 退出 0，报 1,594 个 schema，并正确显示签到动作参数与 `G.ISign` 字段。只读离线，无网络/凭据/写入 | 不是游戏运行控制台；没有登录、同步、领取命令或凭据管理 |
| WebSocket 文本连接封装 | `src/MyGardenWorld.Rules/Protocol/GameWebSocketConnection.cs` | 新增 4 项测试；游戏方案 143 项通过（规则 121 + 适配/宿主/CLI 22）。内存回环覆盖分片 UTF-8 重组、并发发送串行化、对端关闭返回 null、超长/二进制拒绝及非法 UTF-8 由底层 WebSocket 拒绝 | 仅连接封装，不含异步收包泵/请求任务表/重连/登录；`ClientWebSocket.ConnectAsync` 连接真实地址未执行；无网络实机验证 |
| 异步请求会话与收包泵 | `src/MyGardenWorld.Rules/Protocol/GameWsRequestSession.cs` | 新增 7 项回环测试；游戏方案 150 项通过（规则 128 + 适配/宿主/CLI 22），规则测试重复运行通过。覆盖签名帧发送与回包解析、并发乱序回包、1 秒超时与迟到回包计数、下一次请求新 key、对端关闭、坏分块计数、发送前取消不占 key、停止时未决请求返回 Disconnected 且不重发 | 只对内存回环 WebSocket 验证；`ClientWebSocket` 真实连接、TLS/DNS、登录握手、同步状态接入与真实服务端错误语义未验证；会话不拥有底层连接，调用方需关闭它 |
| 成就只读配置与扫描（纯规则） | `src/MyGardenWorld.Rules/Achievements/AchievementScan.cs`、`docs/gameplay/achievements.md` | 新增 17 项测试；游戏方案 167 项通过（规则 145 + 适配/宿主/CLI 22）。另与旧 JS 对 17 份历史静态配置逐项一致（17/17 可得，任务/分组/值相同；临时工具已删除）。严格校验 `$classifications` 嵌套分组、ID 链连续性、值域；扫描报告只读，缺 progress/recvMap 分类键直接 unknown，排除组只进 excluded | 只做只读扫描报告；成就领取规划、白名单策略、耐久账本、游戏接口适配、引擎端口与任何实机验证未做 |
| 成就受控单次领取规划与回执证据（纯规则） | `src/MyGardenWorld.Rules/Achievements/AchievementClaim.cs` | 新增 7 项测试；游戏方案 174 项通过（规则 152 + 适配/宿主/CLI 22）。覆盖默认禁用、显式白名单交叉校验、排除组阻断、多候选升序只选最小一个、组 recvMap 非零纵深拦截、扫描未知阻断；回执证据要求同组 recvMap 恰为 before+1，拒绝/缺失/不变/+2/小数/负数等均不确认 | 仍只是纯决策与证据函数；无耐久意图账本、无发送器/游戏适配器、无崩溃恢复或实机验证 |
| 成就游戏适配器与宿主组合 | `src/MyGardenWorld.Game/Achievements/`、`src/MyGardenWorld.Host/MyGardenWorldHostComposition.cs` | 新增 3 项适配器测试 + 3 项真实引擎 SQLite 临时库测试（合计 6 项）。严格全快照 `progress`/`recvMap` 解析、唯一动作 `mygarden.achievements.recv`、参数只含 `taskId`（未来线缆只编码 `{id}`）、expected effect 记录同组 before=0、前置条件按当前投影重算、只有同 ActionId 的完整快照同组恰为 1 才确认。真实引擎测试覆盖显式策略确认一次后重启不重发、策略禁用零派发、Accepted 但无关联证据的在途动作重启仍不重发；未联网 | 仍由测试世界注入观察源/执行器，没有发送器、真实同步/登录或实机验证；无独立成就账本，复用引擎动作记录与单槽持久化；同一宿主尚不能同时注册签到与成就切片 |
| 花艺图鉴收藏达档规则（纯规则，第三项玩法） | `src/MyGardenWorld.Rules/Collection/` | 新增 9 项测试；游戏方案全量 189 项通过（规则 161 + 适配/宿主/CLI 28）。严格解析 `c_flowerCollect`：仅跳过 `id=-1` 元数据行，`type/id/lvl/exp` 严格数值，支持表解码器产生的 long/int/double 等价整数 backing；每组按 lvl 再 id 排序，其他 type 只报告。另用临时 C# 探针与旧 JS 只读对 17 份历史配置：17/17 可得，三线各 53 行、52 个 `exp>0`，合计 2,703 个 `(type,id,lvl,exp)` 键 SHA-256 全部一致；临时工具与输出已删除。 | 仅纯规则；无游戏适配器/引擎接入、耐久意图与发送器；无真实配置来源装载/签名/联网/实机。 |
| 收藏游戏适配器与宿主组合（第三项玩法） | `src/MyGardenWorld.Game/Collection/`、`src/MyGardenWorld.Host/MyGardenWorldHostComposition.cs` | 新增 3 项适配器测试 + 3 项真实引擎 SQLite 临时库测试（合计 6 项）；完整游戏方案 195 项通过（规则 161 + 适配/宿主/CLI 34）。严格三线 `line11/12/13` 全快照 schema（exp 必须 DecimalValue 在范围内、recvIds 严格递增正整数，不接受 delta）、仅全三线合法账本才归一化；动作只含 `type`，expected effect 记录 `type` 与候选档位证据；前置条件重算纯规划；verifier 仅同 ActionId 完整快照同线保留旧 recvIds 并新增至少一个候选档位才 Confirmed。真实 SQLite 引擎测试覆盖确认一次重启不重发、策略禁用零派发、Accepted 但无关联证据的在途动作跨重启不重发 | 仍由测试世界注入观察源/执行器，无真实同步/回包/发送器/登录；无独立收藏账本，复用引擎 ActionRecord/单槽；真实 `{type}` 线缆编码与回包 error 提取未接；同一宿主不能同时注册三个玩法 |
| 每日任务只读配置与扫描（纯规则，第四项玩法） | `src/MyGardenWorld.Rules/DailyTasks/`、`docs/gameplay/daily-task.md` | 新增 5 项测试；完整游戏方案 200 项通过（规则 166 + 适配/宿主/CLI 34）。`DailyTaskStaticConfigReader` 严格解析 `c_task_dly` 的真实 11 个任务（id/type/score/rewards）与 id=-1 元数据行 `$boxes`/`$refreshTime`；临时探针与旧 JS 对 17 份历史配置的 187 个任务、51 个宝箱及刷新字段哈希全部一致，临时工具已删除。`DailyTaskSnapshotReader` 仅接受 canonical `taskTot.dly` 的 taskMap/progress/recvMap/score/uTime，任务条目坏字段逐项保留拒绝原因、共享账本畸形整轮阻断。`DailyTaskScanPlanner.Scan` 显式接收业务日与 `TimeZoneInfo`，输出 ScanOnly/RequestAttempted=false/WritesSupported=false；候选按 taskId 升序，需合格配置、目标/实际进度/分值、status（缺省推导；存在必须1）、type/id 均未领、非空合法奖励；不生成任何请求、不领宝箱 | 仅只读扫描；无每日任务 Game 适配器/宿主、任务或宝箱规划/发送、分数估算、失败冷却、耐久意图或实机验证；快照包装别名/时间单位仍待验证，当前 canonical 形状仅来自旧代码证据 |
| 每日任务受控单任务规划与回执证据（纯规则） | `src/MyGardenWorld.Rules/DailyTasks/DailyTaskClaim.cs` | 新增 4 项测试；完整游戏方案 204 项通过（规则 170 + 适配/宿主/CLI 34）。`DailyTaskClaimPolicy.AllowTaskClaim` 默认 false/null/false 都 zero requests；启用后复用只读 scan，scan blocked→preflight-blocked、无候选→no-eligible；候选按 taskId 升序只选最小一条，唯一请求形状 `DailyTaskPlannedRequest(Id)` 仅表达 `{id}`，不规划宝箱/enter。`SummarizeResponse` 业务错误→Rejected；解析失败→LedgerKnown false；要求 after taskMap 条目仍有效（目标等于计划值、taskId 相符、status 非2/非法）、after recvMap 含该 id 或 type、且基线未领才 Confirmed；仅分数上升、无关键、已领基线、改目标、矛盾 status、删条目均不确认 | 仅无状态纯规则/证据函数；尚无持久阻断、Game 适配器/认证关联、引擎动作、冷却/预算/宝箱计划、分数估算与实机验证；不能把本证据函数当成已接线的到账确认 |
| 每日任务游戏适配器与宿主组合（第四项玩法） | `src/MyGardenWorld.Game/DailyTasks/`、`src/MyGardenWorld.Host/MyGardenWorldHostComposition.cs` | 新增 3 项适配器测试 + 3 项真实引擎 SQLite 临时库测试（合计 6 项）；完整游戏方案 210 项通过（规则 170 + 适配/宿主/CLI 40）。严格 canonical `taskTot.dly` 全快照 schema 含 taskMap/progress/recvMap/score/uTime（仅 DecimalValue/IntegerValue/Null/Bool 领域形状，不接受 delta）；归一化过滤坏单任务条目、共享账本畸形拒绝。动作只有 `mygarden.dailytask.recv`，参数仅 `taskId`，耐久 expected effect 记录 taskId/type/targetCount；无 `recvBox`/`enter` catalog。precondition 用注入 IClock + 显式 TimeZoneInfo 重算；verifier 只认同 ActionId、Applied 完整快照、同业务日、基线目标/进度/未领有效、after taskMap 条目目标未变且 recvMap 新增 id/type 的 pure 证据，分数上升/无关键/改目标/矛盾 status/新日不确认。真实引擎+SQLite 测试覆盖确认一次重启不重发、禁用零派发、Accepted 无关联证据在途跨重启不重发 | 仍由内存测试世界注入；无真实发送器/同步/回包错误提取/凭据，无宝箱规划/开关、普通轮预算或自动 enter；无独立每日任务耐久账本（复用 ActionRecord/单槽）；未实机；四玩法不能共宿 |
| 为紫打call 活动只读定位与默认禁用预检（纯规则，第五项玩法） | `src/MyGardenWorld.Rules/ActivityRewards/YzCallDaily.cs`、`docs/gameplay/activity-rewards.md` | 新增 4 项测试；完整游戏方案 214 项通过（规则 174 + 适配/宿主/CLI 40）。仅扫描 `actTot.map` 中数值 `tmpType=5801` 的行；bms/ems 须正有限且 bms<ems、当前受信毫秒时间满足 bms≤now<ems；batchId 优先明确正安全整数否则 canonical 正整数键；其它活动忽略，匹配 5801 的坏 period/batchId 记入 scan Reasons 并使预检阻断，不静默当无活动。`YzCallDailyPolicy.Enabled` 默认关；启用还要求显式 trustedPeriod（服务器/受信活动日，非本机推日期）、now>0、map 可读且无匹配脏行、唯一活跃实例、尝试状态明确 NotAttempted。未知/Attempted/无活跃/多活跃分别 preflight-blocked/already-attempted/no-active/ambiguous-active 且零请求；eligible 只规划 1 个 `YzCallDailyPlannedRequest(batchId)`，接口常量仅 `gs.actYzCall.dailyRecv`，`CanPlanSingleRequest` 明确不是持久授权或派发 | 仅纯预检/请求形状；没有持久 Attempt 账本、原子写前意图/跨进程防重、发送器、回包解析/到账确认或 Game/Host 适配；不能因 pure eligible 实际发送；默认关、无实机 |
| 经验保护阈值与动作前判定（纯规则，跨玩法前置闸） | `src/MyGardenWorld.Rules/ExperienceGuard/ExperienceGuardRules.cs`、`docs/gameplay/experience-guard.md` | 新增 4 项测试；完整游戏方案 218 项通过（规则 178 + 适配/宿主/CLI 40）。`ExperienceGuardPolicy` 默认 protect/0.5%；非法/缺失模式回落 protect，负数/非 0.01 百分点精度/溢出值阈值不生效回落 0.5，零阈值有效；`follow` 的 EffectiveThresholdPercent 恒 0。`TryCalculateThreshold` 全 decimal：R>0 且阈值合法，`Reserved=ceil(R×p/100)`、`Limit=R−Reserved`（示例 R=1000,p=.5→5/995）。`Evaluate` 对账户经验 null/负→account-experience-unknown，R null/≤0→required-experience-unknown，收益 null→experience-estimate-unknown，负收益→experience-estimate-invalid；仅 p>0 且 gain>0 且 projected≥Limit 阻断；p=0 不按阈值阻断但未知/负值仍阻断；current+gain decimal 溢出也阻断；输出模式/有效百分比/保留量/上限/预测 | 仅无状态阈值与单动作判定；没有持久 ceiling/state，无 follow 权威观察自动跟进、等级跳变/单次经验/矛盾观察安全阀与熔断人工重置，无经验估算器/结算/冲突归并/状态读取失败阻断，无 Game/Host 接入或真实发送；默认未接入任何业务动作，不能声称全局经验保护已生效 |
| 经验保护 follow 自动跟进安全阀（纯规则） | `src/MyGardenWorld.Rules/ExperienceGuard/ExperienceGuardFollow.cs` | 新增 4 项测试；完整游戏方案 222 项通过（规则 182 + 适配/宿主/CLI 40）。`ExperienceGuardFollowPolicy` 默认 MaxLevelJump=5、MaxExpMultiplier=10，非法 jump<1/null 回落5、multiplier<1/null回落10，构造值在 Evaluate 再次归一化。`ExperienceGuardFollowSafety.Evaluate(previousLevel,observedLevel,ceilingLevel,currentExp,requiredExp,actualExpDelta,deduplicatedDelta,policy?)` 仅对 observed>ceiling 判定：previous 缺失 jump=0，否则相邻差；jump≥max→BreachedLevelJump；单次 gain（优先合法 actual，否则合法 dedup）≥required×multiplier→BreachedExpGain（乘法溢出 fail-closed同码）；随后 current≥required>0→BreachedExpLevelMismatch；否则 SafeToFollow。达到 ceiling 不前进。缺失/负 current/required/gain 不凭空判 anomaly，也不代表动作获准。输出 ShouldFollow/Breached/Jump/ExpGain/Reason；无状态变更 | 仅无状态异常分类；没有持久 ceiling/breached 状态、自动跟进写入、熔断后禁止自动解除或人工重布防、等级/经验观察/结算/确切估算、经验保护状态机读取失败阻断、Game/Host 或任何动作接入；不能把 SafeToFollow 当发送许可 |
| 经验保护 follow 不可变状态转移与人工重布防（纯规则） | `src/MyGardenWorld.Rules/ExperienceGuard/ExperienceGuardFollowState.cs` | 新增 4 项测试；规则项目 186 项、Game 项目 40 项分别通过（合计 226）。`ExperienceGuardFollowState(ceiling,breached,reason,lastLevel,lastExp)` 不可变；`ApplyAuthoritativeObservation` 校验负等级/经验无效不变，已 breach→AlreadyBreached原样返回；ceiling缺失→NoCeiling；observed≤ceiling只记录最后有效level/exp；更高时调用 FollowSafety 纯分类，Breached 则锁存 breached/reason并记录最后值，SafeToFollow 则 ceiling=observed、记录last、保持未breach；`TryManualRearm(confirmed=false/ceiling<0)`不改，confirmed true 才清 breached/reason并重置 last、设置新ceiling。无任何 I/O/时间/账号/持久版本/加密字段 | 仅纯内存记录与转换；无持久化存储/重载/状态版本/写入失败阻断、无只读同步观察服务、无 protect 模式的常规超 ceiling 布防/阈值+ceiling 联合决策/breached 全模式、无结算/经验估算/人工确认界面/GameHost/任何动作接入；StateOutcome.InvalidObservation也用于重布防失败，非完整状态机 API |
| 邮件本地字段结构清单（纯只读规则，第六项玩法） | `src/MyGardenWorld.Rules/Mail/MailInventory.cs`、`docs/gameplay/mail.md` | 新增 3 项测试；Rules 项目独立完整189项通过 + Game项目40项通过（合计229）。只读 `mailTot`/`$mailTot`（两存必须深相等），支持 tot 数组或对象 list/mailAll/map；身份 allId>0 归一 msId=0，否则 msId>0，否则 identity-invalid；同一身份只保留首次。仅检查邮件对象本地字段：isDel/isPick、非空 items、数值项、负数量、七个付费字段存在非null、tmpKey含refund（不区分大小写）；无本地排除原因只记 inspect-only 与 LocallyNotExcludedIdentities 供后续审查。报告固定 ScanOnly=true、RequestAttempted=false、WritesSupported=false、ClaimEligibilitySupported=false | 仍未读取/校验 c_mail 模板退款、c_rwd、hours/eTime 临期排序、经验估算/保护、8封预算/冷却；无任何 Mail Game/Host/发送/到账证据/持久账或实机；本地未排除并非可领取 |
| 签到纯规则层、同步账本解析与 Synvanta 适配器切片（第一项玩法） | `src/MyGardenWorld.Rules/SignIn/`、`src/MyGardenWorld.Game/SignIn/` | `dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release -v:q`：174 项通过（规则 152 + 适配/宿主/CLI 22）；架构规则 12 项通过；引擎全量上次 175 项通过 | 真实会话/字段白名单适配、官方配置装载、生产宿主/控制台、真实崩溃进程测试、实机验证未做 |
| Phase 1 只读同步运行宿主（单账号、只读、假服务器端到端） | `src/MyGardenWorld.Host/Runner/`（配置加载、凭据、网关登录门禁、会话服务、同步服务、意图恢复、单实例锁、日志、命令行）、`src/MyGardenWorld.Console/Program.cs`（`sync`/`run` 入口）、`tests/MyGardenWorld.Game.Tests/Runner/` | 游戏全量 4181 项通过（Runner 59 项）；构建 0 警告 0 错误。`sync` 只登录/初始同步/`gs.usr.lazySync`，凭据经环境变量或 DPAPI 文件（`System.Security.Cryptography.ProtectedData`，CurrentUser），schema/版本门禁在任何网络前（`d` 缺失/畸形/未编译 schema 一律 `UnsupportedSchema` 零写），区服取网关 `lastGsIdx` 且不默认 730；`run` 默认 fail-closed，Phase 1 无写动作执行器。生产网关登录与 `gs.index.login` 参数形状未证实，恒抛 `ProtocolGapException`，不猜测；未连真实服务器、未真实发送。缺口清单见 `docs/protocol-gaps.md`（blocked）。引擎白名单已批准并单独提交：`MyGardenWorld.Host` 仅允许 `System.Security.Cryptography.ProtectedData`，引擎架构 12/12 通过 |

## 下一步

1. 签到：规则、账本解析、静态配置读取器、请求签名、连接关联核心、WebSocket 文本封装、异步请求会话、宿主组合、离线资料 CLI 与真实引擎 SQLite 闭环已通过；下一步是真实连接重连/登录握手、同步状态接入、可交互控制台/凭据管理及授权后的实机只读基线（联网与写入须另行明确批准）。
2. 成就：纯规则配置/扫描、显式策略单次领取规划/证据、游戏适配器与引擎 SQLite 临时库闭环已通过；下一步是单一组合宿主（与签到共用同步投影和动作路由）、仅 `{id}` 的发送器、真实同步观察接入、独立证据账本/更多崩溃矩阵及授权后的实机验证（默认关闭，未实机验证）。
3. 收藏：纯规则配置/账本扫描/规划/证据、游戏适配器与引擎 SQLite 临时库闭环已通过；下一步是只编码 `{type}` 的发送器、真实同步/回包接入、完整失败/超时/重启矩阵、统一组合宿主与授权后的实机验证（默认关闭，未实机验证）。
4. 每日任务：只读配置/快照/扫描、默认禁用的纯规则单任务规划/回证、Game 适配器与引擎 SQLite 临时库闭环已通过；下一步是真实发送器的 `{id}` 线缆编码与回包错误提取、普通轮预算与失败冷却、独立宝箱开关/动作/证据（未设计实现）、分数估算、统一多玩法宿主及授权后的实机验证；不得继承旧普通轮自动 `enter`（当前默认关闭，未实机验证）。
5. 活动奖励（仅为紫打call）：只读定位与默认禁用预检纯规则已落地（4 项测试）；下一步必须先设计每账号耐久尝试表（batchId、活动实例、受信日键、attemptId、Dispatched/Unknown/终态唯一约束）与先落盘后发送的门、再谈 Game/Host 与唯一白名单动作；当前无发送/写前意图/到账证据，禁止把 pure eligible 当授权。
6. 经验保护：decimal 阈值/无状态判定、follow 安全阀分类、follow 不可变状态转移/锁存 breach/显式重布防纯规则已落地（累计12项测试）；下一步必须实现持久状态存储与版本/损坏/读写失败阻断、受信只读观察接入、protect/follow 完整联合决策和结算/重布防控制台，再接经验估算与业务线保护；当前纯内存记录未接入任何动作，默认 protect/未breach 不构成动作许可或全局保护。
7. 邮件：仅本地字段结构清单/去重/身份/只读跳过纯规则已落地（3项测试）；下一步必须先实现严格 c_mail/c_rwd 退款模板与有效期配置投影、临期排序、经验估算与经验保护联合判定、默认禁用的单封规划/证据、耐久与冷却，再谈 Game/Host；当前零发送且未判可领。
8. 再按总索引顺序逐项实现；每项先写测试，完成后在本表追加真实命令与结果。

## 本轮新增（goal round 2）

- 新增 `ProtocolSchemaCompiler` 与只解析字面量的解析器：不执行 JavaScript、不调用 Node，只接受对象/数组/字符串/数字/布尔/null 字面量；不支持的声明跳过。合成测试 4 项通过。
- 用旧仓库真实 `game.js` 做了只读开发核对：编译 1,594 个 schema，与旧 JS 收集器的数量一致；此核对没有留在自动化测试里，因为旧仓库不在新分支的构建依赖中。

## 本轮新增（goal round 3）

- 新增纯 C# `ProtocolResponseDecoder`：按编译出的 schema 还原响应字段名、递归解码子 schema、映射/数组/Date，未声明或不支持的字段原样保留；`GameTextCodec` 用旧 key `smallaitt` 还原响应的 `d` 字段。
- 新增 15 项测试，含旧 JS 参考编码向量、非对象/缺失 schema 保持、`G.ISign` 字段形状。完整游戏方案 93 项全部通过。
- `DecodeFrame` 只产生解码数据对象，不含网络发送、请求签名、登录或重试行为。
- 新增纯 C# `GameDataTableDecoder`：解密表名/列映射/字段，按行 ID 与列哈希做反向差值还原，处理数组/对象递归、默认值块、负行号公式标记和 1/3/4 列类型；不读取旧仓库、不发网络请求。
- 静态配置解码器新增 7 项测试；完整游戏方案 100 项通过。对旧仓库 17 份历史配置与旧 JS 逐值对比：5,375 张表、10,182,554 个叶子值，0 差异；发现并修复了非数字行 ID 误用数字前缀作为行差值的问题（旧实现回退为 0），已补回归测试。

## 本轮新增（goal round 4）

- 新增 `SignStaticConfigReader`：读取解码后的 `c_sign`，解析每日档、累计档天数与奖励、周期元数据；`ToPlannerConfig` 对缺失表返回 null，对存在但 `$grade` 缺失/重复/递减/非正整数/非数字的表返回无效 `SignConfig`，不会静默丢弃坏档位后继续写。渠道首签、七日签到和付费补签不生成动作。
- 读取器新增 12 项测试；与旧 JS 对旧仓库 17 份历史配置逐项比较 0 差异（含 3,400 个数值叶），临时工具与输出已删除。
- 新增 `GameRequestSigner`：纯函数生成旧协议 `{sign, a}` 与 GameWs `$#|#$` 分帧请求文本。`GameTextCodec.Encode` 修正为与旧 JS `Array.from` 一致的 code point 遍历（非 BMP 只用前导代理），并保留 JSON key 枚举顺序/转义。新增 11 项测试，含旧 JS 精确签名向量（签到两个动作、数字键顺序、中文/表情/反斜杠/换行）。当前游戏方案 123 项测试通过。

## 本轮新增（goal round 5）

- 新增 `GameWebSocketProtocol`：按旧 `$#|#$` 分隔符解析入站文本，忽略空段/坏 JSON/非对象块并分别计数；只提取 `e=response` 且 `d.k` 为字符串的原始回包，延迟到后续层解码，不把网络文本当成功证据。
- 新增 `GameWsConnectionCore`：连接轮次递增值、连接内请求序号、待定回包关联；超时或断线把未决请求返回给调用方按未知结果处理，绝不自动重发。观测计数覆盖匹配回包、坏/非对象分块、未知 key、迟到/重复回包、旧连接帧、超时和断线遗留。
- 新增 5 项测试（连接核心 4 + 分块诊断 1），当前游戏方案 132 项测试通过。仍为纯内存，无真实 Socket 或计时器。

## 本轮新增（goal round 6）

- 新增游戏专属宿主组合项目 `src/MyGardenWorld.Host`（只引用同游戏 Game 与引擎 Host，不引入新包），并纳入游戏解决方案。
- `CreateSignConfiguration` 串起原始静态配置 JSON → `SignStaticConfigReader` → 规划用 `SignConfig`；缺表或坏档位时传入无效配置而不是伪造档位。`AddMyGardenWorldSign` 只注册签到所需端口与显式传入的时钟/日历/规则设置，不注册 Fake。`BuildSignHost` 固定走 `HostApplication.BuildWithGame`，由调用方提供世界端口（当前仍为测试世界）。
- 原 SQLite 闭环测试改为通过宿主组合构建，仅由测试世界实现观察源与动作执行器；新增加载成功/缺配置/DI 注册测试，以及“配置缺失但开关全开仍零派发”的真实引擎测试。135 项游戏测试、175 项引擎测试、12 项架构测试全部通过。

## 本轮新增（goal round 7）

- 新增游戏项目 `src/MyGardenWorld.Cli`（可执行）与宿主项目中的 `ArtifactInspector`/`OfflineCommandLine`。提供 `inspect-config <路径>` 和 `inspect-schema <game.js 路径> [schema ...]`，JSON 输出，退出码 0 有效 / 2 用法或不可读 / 3 资料无效或缺失。命令只有本地文件读取与纯解析，不打开 Socket、不读凭据、不生成写动作。
- 4 项新测试覆盖命令输出、退出码、坏输入与缺失 schema；游戏方案现为 139 项测试全部通过，架构规则 12 项通过。
- 实际构建并运行 CLI：对旧仓库 `g-data.69b61.text` 输出 available=true、gradeDays=[7,14,21,28]、60 个每日档、4 个累计档、patchEnables=false，退出 0；对旧 `game.js` 报 1,594 个 schema，列出 `G.GS.signIface.IArg_sign`、`IArg_recvGradeRwd` 与 `G.ISign` 字段，退出 0。只用于离线核对，不构成实机验证。

## 本轮新增（goal round 8）

- 新增 `GameWebSocketConnection`：对单个 WebSocket 提供 UTF-8 文本消息收发；循环读取直到 `EndOfMessage` 重组分片（含多字节字符跨片），默认消息上限 16 MiB；二进制帧抛 `InvalidDataException`，超长帧显式拒绝，非法 UTF-8 由底层 WebSocket 拒绝；发送用信号量串行化；收到关闭帧回 CloseOutput 并返回 null。提供 `ConnectAsync` 用 `ClientWebSocket` 与默认 TLS 校验连接，未添加任何认证/绕过。
- 新增 4 项回环测试，在 `System.IO.Pipelines` 内存管道上经 `WebSocket.CreateFromStream` 真实跑 WebSocket 帧收发；测试不打开网络 Socket。游戏方案现为 143 项通过。`ConnectAsync` 真实连接未执行，异步请求泵/登录未实现。

## 本轮新增（goal round 9）

- 新增 `GameWsRequestSession`：接收泵在后台读取 `GameWebSocketConnection` 文本，发送前登记连接内序号与等待者，接收后按 key 完成等待者；发送期间到达的入站文本先排队，待发送结束再关联，避免未发送 key 被抢答。结果分为 `Completed`、`TimedOut`、`Disconnected`、`TransportError`、`CancelledBeforeSend`；只有 `Completed` 携带响应载荷。
- 超时、对端关闭、发送失败或停止会话均将未决请求以未知类结果交回调用方并清理等待者，不重试、不补发；发送前已取消的 token 不占用 key 也不写连接。会话不拥有底层 `GameWebSocketConnection`，结束时由调用方关闭/释放。
- 新增 7 项内存管道回环测试，覆盖单请求签名/回包解析、并发乱序、超时后迟到回包、对端关闭、坏分块、取消不占 key、停止未决请求。游戏方案 150 项通过（规则 128 + 适配/宿主/CLI 22），规则项目重复运行 128 项通过。

## 本轮新增（goal round 10）

- 第二项玩法的纯规则只读部分落地：`AchievementScanConfigReader.Load` 读取解码后的 `c_task_ach`，严格解析 `$classifications`、正分类键、任务 ID 链（组*10000+i+1）、数值范围；畸形配置返回旧错误码，不做猜测。`AchievementScanPlanner.Scan` 纯函数生成只读报告，不发送请求也不含写端口。
- 按新要求 A-08 收紧旧行为：`progress[group]` 或 `recvMap[group]` 缺失即 unknown 并阻断扫描，不隐式按 0；旧实现该处按 0，本实现不复刻。排除组 `4,10,14,15,16` 的达标候选只进 `ExcludedTaskIds`，不入 `EligibleTaskIds`。
- 新增 17 项测试；游戏方案 167 项通过（规则 145 + 适配/宿主/CLI 22）。另用临时工具对旧仓库 17 份历史配置与旧 JS `loadAchievementScanConfig` 比对：17 份均可得且任务/分组/数值完全一致，临时工具已删除。
- `docs/gameplay/achievements.md` 已标部分实现；成就领取规划、白名单/耐久账本、游戏适配器、引擎动作与实机验证均未做。

## 本轮新增（goal round 11）

- 新增 `AchievementClaimPolicy`/`AchievementClaimDecision` 与 `AchievementClaimPlanner.Plan`：默认禁用；启用时必须显式提供批准任务 ID 列表，并与当前配置及排除组（基线 `4/10/14/15/16` 加策略附加组）交叉验证；取扫描可领集合与白名单交集升序，逐个确认该组 `recvMap` 明确为 0，最多给出 1 个 `SelectedTaskId` 与 before 值，不持久化、不发送。
- 新增 `AchievementClaimPlanner.SummarizeResponse`：服务器错误标 `Rejected`；只有回包 `taskTot.ach.recvMap[group]` 可读且等于发送前值恰好 +1 才 `Confirmed`；无变化、+2、异组、缺失、负数、小数、字符串均不确认。
- 新增 7 项测试；游戏方案 174 项通过（规则 152 + 适配/宿主/CLI 22）。`achievements.md` 与 `progress.md` 已同步；尚无成就耐久账本/发送适配器或真实写入。

## 本轮新增（goal round 12）

- 新增 `MyGardenWorld.Game/Achievements`：严格二字段 `progress`/`recvMap` 投影 schema（全快照、不接受 delta）、仅接受完整合法数 map 的观察归一化、单动作 catalog（参数严格一个 `taskId`；expected effect 仅接受 `taskId`、推导组和 `beforeRecvCount=0`）、决策时重算纯规划的前置条件、默认禁用策略驱动的 strategy、以及只以同 ActionId 的完整快照同组 count 恰为 before+1 才 `Confirmed` 的 verifier。纯规划未知/缺键/非法值阻断前不回退到配置文件默认值。
- 宿主新增 `CreateAchievementConfiguration`/`AddMyGardenWorldAchievements`/`BuildAchievementHost`，经由 `HostApplication.BuildWithGame` 注册。耐久意图由引擎持久化的 ActionRecord（含参数和 expected effect）与持久 `action_slot` 承担：策略只从当前投影提议；在途动作尚未终结时槽不释放，重启恢复后仍不能再提议。未做独立成就账本。
- 新增 `AchievementGameAdapterTests`（归一化往返与畸形输入、动作参数/效果 catalog 形状、同组 +1 且关联才确认、无关快照不确认）和 `AchievementHostIntegrationTests`（真实引擎 + SQLite 临时库：显式策略确认一次且重启不重发；默认禁用零派发；Accepted 但无证据的在途动作重启后仍只派发一次）。
- 完整游戏方案 180 项通过（规则 152 + 适配/宿主/CLI 28）。真实运行命令仍只访问本机临时 SQLite 与内存测试世界，没有 Socket/登录/真实服务请求。已知限制：签到与成就注册都提供单一 `IGameStateSchema`/`IStrategy` 等，不能在同一容器里同时声明；需要后续统一投影和组合策略。

## 本轮新增（goal round 13）

- 新增 `MyGardenWorld.Rules/Collection/CollectionConfig.cs`：`CollectionStaticConfigReader.Load/Create` 解析解码后的 `c_flowerCollect`。真实旧配置表含 `{id:-1}` 元数据行、支持线 11/12/13 各 53 行（lvl 0..52，lvl0 的 exp=0 只展示）、以及只报告的 14/15/16 其它线行；严格校验不会把 malformed 行静默当默认值。发现并覆盖资料表解码器数值可能以 long/int/double-backed `JsonValue` 出现，统一按安全整数/有限实数读取。
- 新增 `CollectionLedgerReader`：只从 `collectRwdTot.rwdMap` 或 `$collectRwdTot.rwdMap` 读取；两者同时存在必须深相等，裸 `rwdMap` 不信任。三线都要求严格 entry：有限非负 `exp` 与唯一正整数 `recvIds`；任一缺失/非法/冲突使全轮账本 unknown，候选清空。
- 新增 `CollectionScanPlanner`：只读报告 `collectionOnlyScan`，不包含 requester/写端口；每线按配置 lvl/id 顺序列出已领与“exp>0、门槛≤账本经验、未领”的全部可达档。只有 type 11/12/13 的配置/账本参与动作；其他 type 仅出现在 `OtherTypes`。
- 新增 `CollectionClaimPlanner`：`CollectionClaimPolicy.Enabled` 默认 false（null/Disabled/未启用均零请求）；启用且扫描已知时按 11→12→13 只选一个 type，规划至多 1 个请求，候选档位只作证据，不进入请求。`SummarizeResponse` 的错误信息→Rejected；只有同线 `recvIds` 保留所有 before 且新增至少一个预期候选档才算 Confirmed，经验单独变化/不变/只加无关档位/缺前值均不确认。
- 新增 `CollectionRulesTests` 9 项并通过；完整游戏方案 189 项通过（规则 161 + 适配/宿主/CLI 28）。仅运行本机测试与只读静态配置对照；没有运行真实游戏、没有网络请求。

## 本轮新增（goal round 14）

- 新增 `MyGardenWorld.Game/Collection`：`CollectionGameSchema`/`CollectionGameStateMapper` 将三线严格账本映射为 `line11/12/13` 全快照（每条含 DecimalValue `exp` 与严格递增正整数 `recvIds`，拒绝 delta/畸形/缺失），`CollectionObservationNormalizer` 仅在纯账本三线已知时产出 full snapshot；`CollectionGameValues`/`CollectionActionCatalog` 仅接受参数 `type`，expected effect 只记录 `type` 与非空唯一候选档位列表作为证据。`CollectionPreconditionEvaluator` 决策时重算 `CollectionClaimPlanner.Plan`；`CollectionStrategy` 从规划生成唯一 `mygarden.collection.recv` 提议；`CollectionVerifier` 只对同 ActionId 的 Applied 完整快照用 pure `SummarizeResponse` 确认同线新增候选且旧 recvIds 不丢。
- `MyGardenWorldHostComposition` 新增 `CollectionHostConfiguration`、`CreateCollectionConfiguration`（默认 Disabled）、`AddMyGardenWorldCollection`、`BuildCollectionHost`，经 `HostApplication.BuildWithGame` 注册六个通用端口。耐久意图仍复用引擎持久 ActionRecord（含类型及候选证据）与 action_slot。
- 新增 `CollectionGameAdapterTests` 3 项：归一化合法/畸形、目录 action/参数/证据形状、verifier 同线关联确认与无关/错误线/删旧档位不确认。新增 `CollectionHostIntegrationTests` 3 项：真实引擎 + SQLite 临时库确认一次且重启不重发、禁用零派发、Accepted 无关联证据的在途动作跨重启仍只派发一次；均由内存测试世界响应，无 Socket。
- 完整游戏方案 195 项通过（规则 161 + 适配/宿主/CLI 34）。仍缺真实发送器/同步/回包错误映射/凭据授权/实机验证与统一多玩法宿主；不得将本结果表述为线上可用。

## 本轮新增（goal round 15）

- 新增 `MyGardenWorld.Rules/DailyTasks/DailyTaskConfig.cs`：`DailyTaskStaticConfigReader.Load/Create` 读取 `c_task_dly` 真实 11 任务与 id=-1 元数据行；严格 id/type/score/rewards 及 `$boxes`/`$refreshTime`，保留宝箱原下标并按 target/idx 排序；奖励内容只读不作身份。发现并兼容实际表解码器的多数值 backing；没有写权限或出口。
- 新增 `DailyTaskSnapshot.cs`：仅 canonical `taskTot.dly`，taskMap/progress/recvMap 必须对象，正整数 canonical key；taskMap 条目 targetCnt 必须正有限数、taskId 缺失或相等、status 缺失或1..3，否则该条带 error 码保留并拒绝候选；共享 progress/recvMap/score/uTime 畸形使整轮账本未知。uTime 示例契约支持正数秒/毫秒（按旧千位阈值）与带明确时区的 ISO；不读取旧代码的包装/登录别名。
- 新增 `DailyTaskScan.cs`：`DailyTaskScanPlanner.Scan(sync, config, businessDay, timeZone)` 纯只读；显式日期不取环境时钟/时区。资格要求 config task、entry 有效、raw status 缺省或1、progress≥target、recvMap 未按 type 或 id 命中、奖励合法；已领、进行中、未达标、缺进度、缺配置等逐项给出原因。输出 `WritesSupported=false`，不规划宝箱或任何请求。
- 新增 `DailyTaskRulesTests` 5 项并通过；临时 C# 探针与旧 JS `loadDailyTaskConfig` 对 17 份旧 `g-data` 的 11 任务/3 宝箱字段 SHA-256 全部一致（187 任务、51 宝箱），临时工具已删除。完整游戏方案 200 项通过（规则 166 + 适配/宿主/CLI 34）。仅本机只读配置与合成快照测试；没有真实同步、真实时钟、网络或实机证据。

## 本轮新增（goal round 16）

- 新增 `DailyTaskClaimPolicy(bool AllowTaskClaim)`（默认 Disabled）、`DailyTaskClaimPlanner.Plan`、`DailyTaskPlannedRequest(long Id)` 与 `DailyTaskClaimResponseEvidence`。规划复用只读 `DailyTaskScanPlanner`：禁用先返回 disabled（ScanKnown 保留）；启用但 scan blocked→preflight-blocked（原因继承）；无候选→no-eligible；否则取 candidateTaskIds 首项（扫描已按 taskId 升序），最多 1 个 recv 请求形状；不规划宝箱、不调用或表示 `enter`/刷新。
- `SummarizeResponse` 只用新权威快照 `taskTot.dly`：错误信息/空白→Rejected；共享账本或快照解析失败→LedgerKnown false；after taskMap 的该任务必须存在、目标值等于计划 target、taskId 相符或缺失、status 为缺失或1/3（2 与已领 recvMap 矛盾时不确认）；after recvMap 命中 taskId 或 type 且 wasReceivedBefore=false 才 Confirmed。仅分数提升、进度变化、无关 recv 键、删旧标记/任务条目、改目标或发送前已领均不确认。
- 新增 `DailyTaskClaimTests` 4 项并通过；完整游戏方案 204 项通过（规则 170 + 适配/宿主/CLI 34）。仍没有每日任务 Game/Host 端口、耐久意图/阻断、引擎调度、成功证据关联 ActionId 或任何真实同步/写入；策略是无状态函数，不能声称具备持久非确认阻断。

## 本轮新增（goal round 17）

- 新增 `MyGardenWorld.Game/DailyTasks`：严格 canonical snapshot → `taskTot.dly` 领域全快照 `taskMap/progress/recvMap/score/uTime`；`TryFromSync` 仅保留无 error 的单任务条目（坏条目等同拒绝候选），共享 progress/recvMap/score/uTime 畸形仍归一化失败。`DailyTaskGameValues` 参数仅一个正整数 `taskId`；expected effect 严格记录 taskId/type/targetCount 作为耐久证据，非线缆字段。`DailyTaskObservationNormalizer`/`DailyTaskActionCatalog` 仅注册唯一 `mygarden.dailytask.recv`；无 recvBox/enter 类型。
- `DailyTaskStrategy` 与 `DailyTaskPreconditionEvaluator` 使用显式 `TimeZoneInfo`；策略用 StrategyContext.Now、前置条件用注入 IClock 重算只读纯规划并确认同任务。`DailyTaskVerifier` 仅对同 ActionId 的 Applied 完整快照，要求同一业务日（基于动作 DispatchTime/评估时刻+显式时区）、基线目标/进度/未领有效、after 任务 ledger 仍有效且 recvMap 新命中 id 或 type 才 Confirmed；仅分数上升、无关键、目标变化、矛盾 status 或新日快照不确认。声明受影响路径 taskMap/recvMap/score，不声称支持宝箱/enter。
- Host 新增 `DailyTaskHostConfiguration(Config, Policy, TimeZone, Clock)`、`CreateDailyTaskConfiguration`（policy null 默认 Disabled）、`AddMyGardenWorldDailyTasks`、`BuildDailyTaskHost`；复用引擎持久 ActionRecord（taskId/type/target 证据）与 action_slot 作为在途阻断，不是每日任务专属账本。
- 新增 `DailyTaskGameAdapterTests` 3 项（归一化/过滤/畸形、catalog 无 enter/box、verifier 同 ActionId 同业务日证据及否定用例）与 `DailyTaskHostIntegrationTests` 3 项（真实 Synvanta 引擎+SQLite 临时库：启用确认一次重启不重发、禁用零派发、Accepted 无关联证据在途跨重启不重发；内存测试世界，无 Socket）。完整游戏方案 210 项通过（规则 170 + 适配/宿主/CLI 40）。

## 本轮新增（goal round 18）

- 新增 `MyGardenWorld.Rules/ActivityRewards/YzCallDaily.cs`：`YzCallDailyPlanner.Scan(sync,nowUnixMs)` 只查 `actTot.map` 的数值 tmpType 5801 行，严格 bms/ems 正有限且 bms<ems、batchId 明确正安全整数或 canonical 正整数键；周期无效/批次无效记 scan Reasons；其它类型不参与。`YzCallDailyPlanner.Plan` 需 policy.Enabled、非 null 可信活动日、now>0；scan map 不可读/匹配脏行/无活跃/多活跃/尝试 Unknown 或 Attempted 逐一阻断；只有唯一有效活跃实例且 NotAttempted 输出一个 `dailyRecv` 预检请求形状，不构造其它活动接口、不调用本机时钟/网络、不读取账号/凭据。
- 新增 `YzCallDailyRulesTests` 4 项并通过（默认关、可信日/时间、唯一定位与脏行、歧义、尝试状态、请求形状）。完整游戏方案 214 项通过（规则 174 + 适配/宿主/CLI 40）。没有验证任何真实回包/到账字段，没有修改/替换旧程序。
- 明确的剩余缺口：没有每账号 SQLite 耐久尝试表、无原子先写意图后发送、无跨进程去重/unknown 阻断、无发送器/回包/奖励确认、无 Game/Host 适配或真实活动同步；仅纯预检，`CanPlanSingleRequest` 非持久授权。

## 本轮新增（goal round 19）

- 新增 `MyGardenWorld.Rules/ExperienceGuard/ExperienceGuardRules.cs`：`ExperienceGuardMode` Protect/Follow、`ExperienceGuardPolicy` 默认 0.5/Protect，`NormalizeMode/NormalizeThreshold/Normalize`，验证百分比如实为有限 decimal 且不小于0、乘100为整数（溢出非法）；follow 有效0。`TryCalculateThreshold` 与 `Evaluate` 均用 decimal，未用 double。
- 动作前 `Evaluate(policy?, currentExp?, requiredExp?, maxGainExp?)` 返回 Verdict/Reason/有效设置/Projection/Reserved/Limit；当前或等级经验未知/非正、收益未知/负值任何模式下阻断；保护线仅对 p>0、gain>0 且 current+gain≥L 拦截；阈值 0（显式 protect 0 或 follow）不按阈值拦截，但仍阻断未知/负值。Decimal 加减/乘法溢出 catch 后 fail-closed（阈值计算失败按 required unknown，预测溢出按 estimate invalid）。
- 新增 `ExperienceGuardRulesTests` 4 项并通过（decimal ceiling与保留边界、允许/等于/越过保护线、零收益/显式0、未知与负值全阻断、归一化回退/follow强制0）。完整游戏方案 218 项通过（规则 178 + 适配/宿主/CLI 40）。未与旧 JS 二进制浮点逐值对照；新公式按需求文档采用 decimal 精确语义。
- 明确的剩余缺口：没有持久 ceiling 状态机、无只读观察/等级升级自动跟进、无 follow 的等级跳变/单次经验倍数/观察矛盾安全阀或熔断后人工重布防，无经验收益估算器/实际增量结算/人工确认流程，无 Game/Host 适配或任何领取动作接入；不得将本纯函数存在表述为全局保护已上线。

## 本轮新增（goal round 20）

- 新增 `ExperienceGuardFollowPolicy` 与 `ExperienceGuardFollowSafety.Evaluate`/`ResolveEvidenceExpGain`：默认 jump5/multiplier10；Normalize 非法回落默认；Evaluate 内再次归一化直接构造的非法策略。仅当 ceiling 存在且 observed>ceiling 才考虑跟进；jump 为与上一权威等级差（previous缺失→0）。
- 按旧只读代码顺序判三种异常：先 `jump>=MaxLevelJump`→`experience-guard-auto-follow-level-jump`；否则单次证据 gain（actualExpDelta合法非负优先，否则合法非负 deduplicatedDelta）>=required×MaxExpMultiplier→`...-exp-gain-anomaly`，decimal 乘法溢出也按该异常阻断；否则 currentExp>=requiredExp>0→`...-exp-level-mismatch`；均不命中→SafeToFollow；观察不高于 ceiling→NoAdvance。缺失/负账户、所需经验或证据不判 anomaly，但该纯分类不构成动作放行。
- 新增 `ExperienceGuardFollowTests` 4 项并通过（策略归一化、jump4安全/jump5熔断、actual优先与legacy回退及倍数边界/溢出、经验与等级矛盾/缺失不推断）。完整游戏方案 222 项通过（规则182 + 适配/宿主/CLI40）；一次全套命令因执行环境超时后以 `--no-restore` 重跑通过，不把超时当测试失败。
- 仍无持久 ceiling/breached 状态、状态机转换、权威观察、自动跟进写入、熔断保持与人工重布防、估算/结算或任何业务线接入；`SafeToFollow` 仅为后续状态机允许跟进的条件，不是发送许可，也不是全局经验保护已上线。

## 本轮新增（goal round 21）

- 新增 `ExperienceGuardFollowState`、`FollowStateOutcome`、`FollowStateTransition` 与 `ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation/TryManualRearm`。仅 follow 模式不可变状态切片；不包含账号ID、版本、时间戳、加密/存储信息。
- 状态转移：负观察值→InvalidObservation状态不变；已 Breached→AlreadyBreached且原样返回（安全阀不会随后续正常观察解除）；Ceiling缺失→NoCeiling；observed≤ceiling→NotAboveCeiling并更新 lastLevel/lastExp；更高时调用 follow 安全阀：异常→Breached并锁存 breachReason及最后值、ceiling不动；SafeToFollow→Followed、ceiling推进到observed并更新最后值。显式 `TryManualRearm(confirmed:true, ceiling>=0)` 才清 breached/reason并重置last；未确认或负ceiling保持不变。
- 新增 `ExperienceGuardFollowStateTests` 4 项并通过（安全跟进/无历史、锁存后不自动解除、各异常锁存、未超ceiling/缺ceiling/非法观察、仅确认重布防可清）。规则项目独立运行186项通过、Game项目独立运行40项通过（合计226）；本轮 solution 级并行运行曾挂起并被终止，未把挂起当失败，随后两个项目各自完整运行成功。
- 仍仅纯内存状态转移：没有持久化或重载、无状态版本/损坏/写入失败阻断、无同步观察服务、无 protect 模式常规ceiling超限与阈值联合判定、无经验估算/结算、无人确认界面/计费版本/业务动作接入或 Game/Host。不得将 Followed/未breached 当成发送许可。

## 本轮新增（goal round 22）

- 新增 `MailInventoryScanner.Scan(sync?)`、`MailInventoryReport`、`MailScanItem`、`MailActionIdentity`。只读 `mailTot` 或 `$mailTot`（同时存在 DeepEquals，否则 conflict）；tot 数组或对象 list/mailAll/map（至少一源）；list/map/entry 类型畸形扫为 blocked，空数组是已知空列表。

## 本轮新增（goal round 112）

- 新增 `VipTiming/VipActivationTimingRules.cs`：`VipActivationTimingPolicy(bool Enabled=false)`、`VipActivationTimingEvidence(long NowUnixMs,long WindowEndUnixMs,VipFactState VipActive)`、`VipActivationTimingEligibility(Eligible,Reason,RemainingBeforeEndMs?)`。常量 PostSwitchCoverage=30分钟、MinBeforeEnd=30分钟、MaxBeforeEnd=4小时、假定激活时长=24小时（仅时间门假设，不是服务端保证）。
- Evaluate顺序：policy null→missing；disabled→disabled；evidence null→missing；已生效→already-active；非精确未生效（含Unknown/非法枚举）→state-unknown；时间非正→time-invalid；结束<=现在→window-ended-or-invalid；余量不在[30分钟,4小时]→outside-window并返余量；now+24h或end+30m溢出long→coverage-unknown；假定覆盖不足→assumed-coverage-insufficient；全部过才necessary-gate-candidate。
- 此门只对实验性激活桥给出必要时间前提：明确非生效状态、明确当前档结束、余量窗内可证明假定24小时激活覆盖换档后30分钟。不检查1008、真实档位/结束来源、时钟来源、到期/续期、区服差、实际激活时长、其他实验条件/开关接通、跨玩法机会/冷却/单轮优先或奖励；未构造或执行 `gs.bag.use`。
- 新增3项Rules测试：默认关/null policy或evidence/已生效/Unknown或非法枚举；30分钟与4小时边界含及下方/上方余量；零负时间、已结束/反向窗口、最大值附近加法溢出无法证明覆盖。修正测试fixture后实际完整Rules503项、Game112项全部通过，共615项本轮实跑，0警告0错误。
- 限制：纯默认关规则，不从环境/旧booleans开启、不读真实时间/windowEnd/cardMap/背包、不接线Host/Game、不写持久意图或验证到账；实验桥与真实服务端行为未验证，资格不授权用卡。
- 动作身份：allId>0 时归一为(0,allId)，否则要求 msId>0；同身份去重保持首条。仅本地结构排除：坏 flags、isDel true、isPick true、items非非空数组、付费七字段存在非null、项非法、负数量、tmpKey含refund；无排除原因仅 inspect-only 并进 LocallyNotExcludedIdentities。无 Request 类型、无计划接口、无真实发送器；报告明确 ClaimEligibilitySupported=false。
- 新增 `MailInventoryTests` 3 项并通过。本轮 solution 级并行运行曾不稳定，使用项目独立完整运行：Rules 189 + Game40 = 229通过，0失败。未执行真实游戏/网络/实机，未运行旧 JS 对照。
- 明确缺口：c_mail/c_rwd 模板退款判定、default hours/eTime 临期排序、7→8封上限/冷却、经验估算与 ExperienceGuard 联合、规划/回执/持久化/GameHost 均未实现；不得把 inspect-only 当领取动作可用。

## 本轮新增（goal round 23）

- 新增 `MyGardenWorld.Rules/Mail/MailTemplateConfig.cs`：`MailTemplateConfigReader.Load/Create` 只读严格解析 `c_mail`；跳过 `id=-1` 元数据，正模板 ID 不得重复，统计 TemplateCount，hours 仅有限正数写入映射、其余记 0，key 含 refund（忽略大小写）的模板 ID 升序输出。缺失表、读取失败、空表、非法/重复 ID 均返回 Available=false 并带错误码；不读 c_rwd、不修改邮件、不接触网络。
- `MailInventoryScanner.Scan(sync, config?)` 增加可选模板配置。仅 `config.Available` 时启用模板退款检查：报告 `TemplateRefundCheckApplied=true`，邮件缺/非法 `tmpId` 记 `mail-template-unknown`，匹配退款模板记 `mail-refund-or-negative`；普通模板继续保持 inspect-only。未传/不可用配置时报告 applied=false，不能将旧关键字的通过误当模板已核验。
- 新增 `MailTemplateConfigTests` 2 项（严格解析与重复/缺表/坏 ID；带模板时退款、普通、缺模板 ID 与无配置对照）。Rules 项目完整 191 项通过（原 189 + 2），本轮另运行 Game 无新变更、未作为本轮新增结果；没有真实网络/游戏请求。
- 明确缺口：模板 hours 尚未用于 default 过期计算，eTime 解析、readDelHours 优先级、临期排序、7→8 封预算/冷却、c_rwd 附件经验估算、ExperienceGuard 联合、领计划/回执/持久化/GameHost 均未实现。

## 本轮新增（goal round 24）

- `MailTemplateConfig` 扩展 `TemplateItems`：`MailTemplateConfigReader.Load/Create` 只读 `c_rwd` 中带正 `mail` 分组的 items，忽略无 mail 行；有效正 itemId/count 保留，多行同组按序汇总；非整数/非正 mail、非数组 items、坏条目或负 count 失败关闭（`mail-reward-config-row-invalid` / `mail-reward-config-item-invalid`）。仅投影附件，不判可领。3 项新测试使用合成夹具；17 份历史解码配置只读核验 17/17 可解析（临时探针未入库）。
- 新增 `MailExpiryResolver.Resolve`：优先有效服务端 eTime（数值秒/毫秒或 ISO 时间），其次 `isRead=true` 时 `rTime + readDelHours*1h`，最后 `cTime + c_mail.hours*1h`；缺证据返回 unknown。显式 eTime 存在但非法返回 `mail-expiry-server-time-invalid`，不回退猜测；溢出失败关闭。无网络、无时区本地化，只输出 UTC 毫秒。
- 新增 `MailExperienceEstimator.Estimate`：只累加有效正数道具 id 2，先 mail.items（`mail-items`），无正经验再由 c_rwd 模板同组累加（`c_rwd-mail-group`），否则 0/`none`。c_rwd 178 行无 [2,*] 只是旧注释；新实现按当次配置实际值估算，不声称服务端必发经验，不接 ExperienceGuard。
- 新增 `MailReadHintsTests` 3 项（模板分组严格解析；过期优先级/显式非法时间/未知；内联与模板经验估算）；Rules 完整 194 项通过。Game 未改。仍未实现临期阈值/排序、单轮预算、冷却、经验保护联合、领取计划/回执/持久化/GameHost；全部纯规则/合成夹具。

## 本轮新增（goal round 25）

- 新增 `MailClaimPreflight.cs`：`MailClaimPreflightPolicy` 默认 Disabled，MaxActionsPerCycle 仅正数有效并上限 8（其余回退 8），ExpiringSoonHours 仅有限非负采用否则 24。`Plan(sync, config, policy, guardPolicy, currentExp, requiredExp, nowUnixMs)` 禁用优先零输出；模板不可用、时钟<=0、清单未知/结构坏、提取不一致一律 preflight-blocked。不生成真实请求，固定 PreflightOnly=true/WritesSupported=false/DurableIntentSupported=false/ClaimPermitSupported=false。
- 仅对本地排除通过的清单逐封使用 expiry + experience estimate，按 expiresAt 升序、未知最后、同序稳定排序；临期≤阈值仅记录 ExpiringSoon/SecondsLeft，绝不跳过 ExperienceGuard。Guard Allowed 才标记 preflight-claimable；Blocked 标 defer/mail-experience-guard-deferred 并保留 Guard 原因（账户/需求未知也阻断）。ProposedRequests 只取已过 guard 的前 EffectiveMaxActionsPerCycle 条，且注明不是持久授权或发送计划。expiringSoonHours=0 仅到期剩余0秒算临期；过去到期时间 secondsLeft 归零且仅元数据，不自动判定可领/删过期邮件。
- 新增 `MailClaimPreflightTests` 3 项：默认禁用/配置/时钟/清单阻断；排序（服务端 eTime、模板 hours、未知）、guard 允许/阻断、临期阻断不被放行、预算剪裁与 allId 归一；缺经验上下文让包括临期在内全部 defer 且 phase idle。Rules 完整 197 项、Game 重新构建 40 项，共 237 项通过。Game 无新适配。
- 仍缺：每封/全局失败冷却与持久尝试、写前耐久意图、发送/回执/终态确认、经验保护动态重查/剩余容量结算、临期自动确认（明确非目标）、Game/Host。预检的输入经验与 now 由调用方提供，本次没有真实游戏状态或网络请求。

## 本轮新增（goal round 26）

- 新增 `MyGardenWorld.Rules/Pearl/PearlDailyFree.cs`，开启第七个玩法领域。`PearlDailyFreePolicy(bool Enabled)` 默认关闭；`PearlDailyFreePlanner.Plan(sync, policy, nowUnixMs, TimeZoneInfo)` 禁用或时钟非法零动作；只认 `pearlTot.pearl.recvDailyDate` 的规范账本，缺失/坏结构 ledger-missing；日期缺/空/纯数字字符串/无显式时区 ISO/日期不含时刻/坏数字/<=0/小数均 ledger-date-unknown。
- 有效日期支持带 Z/显式偏移 ISO 或正安全整数级 Unix 毫秒；由显式 TimeZoneInfo 把账本时间与 now 都换算为本地日（不依赖机器时区）。同本地日返回 `pearl-daily-free-already-received-today`；非今日返回 ready 且只含一个 `PearlDailyFreePlannedRequest("gs.pearl.recvDailyFree", {})`，固定 WritesSupported=false/DurableIntentSupported=false，只属预检建议而非可派发动作。
- 语义说明：旧同步 `pearlTot.pearl` 没有原始 canRecvDailyFree 字段，旧 summarize 用账本存在且日期不在本地今日派生该值。新实现直接实现该派生语义并额外要求日期可显式解析、返回 ReceivedLocalDay/NowLocalDay，不声称读到独立布尔。
- 新增 `PearlDailyFreeTests` 3 项（默认禁用/坏时钟、跨 UTC 与 UTC+8 本地日边界/偏移 ISO/数值毫秒、缺失/坏日期/坏账本零动作）。Rules 完整 200 项；Game 重新构建 40 项，共 240 项通过。未新增 Game/Host；未处理珍珠地块收取、雇佣、视频、预算冷却、持久尝试/意图、回执/lazySync 验证、库存到账或实机。
- 同步刷新 `docs/gameplay/README.md` 中邮件与珍珠的落地状态；珍珠文档新增 8.1 当前进度，明确仅每日免费纯预检，未开始其余三写线。

## 本轮新增（goal round 27）

- 新增 `MyGardenWorld.Rules/Pearl/PearlDailyFreeReceipt.cs`：`PearlDailyFreeReceiptVerifier.Verify(baselinePlan, afterSync, timeZone)` 仅做无状态 after 账本回执证据核验。要求基线是 ready 且含上日 recvDailyDate Unix ms 与派发本地日；after 必须存在 `pearlTot.pearl.recvDailyDate` 且显式可解析。只有 after 本地日等于基线 `NowLocalDay` 且 after 时间严格晚于基线日期才 Confirmed（`receipt-confirmed-ledger-day-advanced`）。
- 非确认原因细分：无效/非 ready 基线 `receipt-invalid-baseline`；after 账本缺失 `receipt-pending-ledger-unavailable`；after 日期坏 `receipt-pending-ledger-date-unknown`；after 本地日本地不等于基线派发日 `receipt-pending-ledger-day-not-expected`（包括同日未变或次日）；同派发日但时间未严格前进 `receipt-pending-ledger-date-not-advanced`。无异常泄漏到调用方。
- 回执固定 `RewardEvidenceEvaluated=false`：本轮不读取珍珠配置奖励或背包库存差，不证明到账/经验，不从奖励增量单独确认，不更新账本/尝试/冷却或重试状态。日期以基线派发本地日而非验证时本机日比较，防跨日误判；仍需未来接入请求关联与配对 lazySync 拉取。
- 新增 `PearlDailyFreeReceiptTests` 3 项：确认路径与字段；同日/次日/未推进不确认；缺账本/坏 after 日期/禁用基线不确认且不抛。Rules 完整 203 项、Game 重新构建 40 项，共 243 项通过。Game/Host 无新接入，无真实请求。
- 同步珍珠文档 8.1 与 README：只落纯账本日期回执证据，仍无持久防重发、奖励增量、冷却、发送、持久化或实机，其他珍珠写线未开始。

## 本轮新增（goal round 28）

- 开始把珍珠每日免费接入引擎：Game 新增 `PearlDailyFreeContracts`、`PearlDailyFreeGameState`、`PearlDailyFreeGameValues`、`PearlDailyFreeObservationNormalizer`、`PearlDailyFreeActionCatalog`、`PearlDailyFreePreconditionEvaluator`、`PearlDailyFreeStrategy`、`PearlDailyFreeVerifier`。状态只投影 canonical pearlTot.pearl.recvDailyDate；唯一动作 `mygarden.pearl.dailyfree {}`，预期效果含基线日期与派发本地日；策略/前置用 context.Now/injected IClock 与显式时区；verifier 只认同 ActionId 的 Applied/AppliedNoChange 完整状态且日期前进到基线派发本地日。
- Host 新增 `PearlDailyFreeHostConfiguration`、`CreatePearlDailyFreeConfiguration`、`AddMyGardenWorldPearlDailyFree`、`BuildPearlDailyFreeHost`，默认禁用，注册独立 schema/normalizer/catalog/precondition/verifier/strategy。未新增 hire/place/video/refresh 动作；五切片仍不能共宿。
- 验证：Game/Host Release build 0 警告；Rules 203、既有 Game 40 项通过（无新增测试）。**新 Game 适配器/Host 无专属测试，未验证 DI 解析、默认禁用零派发、SQLite闭环或跨重启，不能声称该切片已验证或完成**。

## 本轮新增（goal round 29）

- 新增 `PearlDailyFreeGameAdapterTests` 4 项：normalizer 只收 canonical `pearlTot.pearl.recvDailyDate` 显式日期并拒绝坏结构/无时区；动作目录仅空参数 `mygarden.pearl.dailyfree {}`、拒绝多余字段/空 expected effects/其他动作；前置用注入时钟与 UTC+8 重算，默认禁用或同本地日均 Unsatisfied；verifier 仅同 ActionId Applied 完整快照且账本日期严格前进到预期派发本地日才 Confirmed，未关联但预期可见仅 NeedMoreEvidence/Unproven，同日不变 NotObserved，次本地日不确认，基线自相矛盾 Indeterminate。
- 新增 `PearlDailyFreeHostIntegrationTests` 3 项，使用真实 Synvanta Host + 临时 SQLite + 内存测试世界（无网络）：开启时确认一次并重启不重发；策略禁用零派发；OmitConfirmation 的 Accepted 在途无证据跨重启保持不重发。确认路径的真实 mock 快照记录 after 日期并关联 action id，没有真实游戏请求。
- 实际验证：新测试先单项运行通过；Game 完整 47 项（原 40 + 4 adapter + 3 host）通过；完成本轮后重新运行 Rules 完整 203 项通过。合计 250 项。Game/Host Release build 0 警告。
- 边界未变：仍是单玩法独立 Host 注册，不能与签到/成就/收藏/每日任务/邮件同容器；无持久独立尝试/冷却、奖励库存估值、配对 lazySync、真实传输、执行权限或实机。

## 本轮新增（goal round 30）

- 新增 `MyGardenWorld.Rules/BenefitBox/BenefitBox.cs`：`BenefitBoxConfigReader.Load/Create` 只读 `c_benefitBox`，识别带 `$boxMax` 或 `$rwdType` 的 meta 行；`$boxMax/$boxCd` 正有限数向下取整至少1，否则分别回退 8/3600；`$rwdType` 有限数保留；缺失表/无 meta Available=false；实际旧配置临时探针可加载（未入库）。
- 新增 `BenefitBoxStatus.cs`：`BenefitBoxStatusReader.Read(sync, config, nowUnixMs)` 只信 `benefitBoxTot.benefitBox.drawCnt/resetCntTime`，时间复用显式数值/ISO解析；非法时钟、账本缺失、drawCnt 非非负整数、reset 缺失坏值均 unknown 原因明确。按旧生成公式以显式 now 纯推算 available=min(drawCnt+floor(elapsed/cd), boxMax)，满箱不积累；报告有效 ResetAtUnixMs、NextBoxAtUnixMs、SecondsToNextBox、CappedAtMax。溢出/坏账本失败关闭，不改写同步 JSON。
- 新增 `BenefitBoxRulesTests` 3 项（配置优先/默认回退；150秒积累2并封顶；缺坏账本/时钟零动作读报告）；Rules 完整 206 项通过；Game 重新构建 47 项通过，共 253 项。无 Benefit Box 计划、冷却、串行发送、持久意图、Game/Host 或礼包实现。

## 本轮新增（goal round 31）

- 新增 `BenefitBoxClaim.cs`：`BenefitBoxClaimPolicy` 默认 Disabled；round32 纠正：MaxActionsPerCycle 必须 1..8，否则 `benefit-box-policy-invalid` 阻断（round31 的无效回退/夹取不符合 BB-05 及验收，已替换）。`Plan(sync, config, now, policy, cooldownUntilUnixMs?)` 禁用先零输出，未知/坏账本阻断，调用方给定未来冷却截止时间>now 阻断 `benefit-box-failure-cooldown`，过去/null 只表示该输入不阻断，不代表无持久冷却。
- 可用箱数>0 且允许时 phase preflight-ready，产生 min(Status.AvailableCount, EffectiveMaxActionsPerCycle) 条 `BenefitBoxPlannedDraw("gs.benefitBox.draw")` 空参数预检候选；无可用 phase idle。固定 PreflightOnly=true/WritesSupported=false/DurableIntentSupported=false；只是串行领取前的候选上限，不是批量授权，不修改同步，不经验保护，不持久冷却/意图/回执。
- 新增 `BenefitBoxClaimTests`（round31 3项，round32 改预算断言并新增1项）：默认禁用及合法上限；按可用数/满箱/上限剪裁；未知状态、活跃冷却、无箱零候选；不可变冷却记录与显式 now。round32 后 Rules 完整 210 项，Game 重新构建 47 项，共 257 项通过。
- 尚未实现：每接口失败冷却状态的持久记录/重启恢复、成功后逐次刷新与串行派发、经验保护/奖励估值、耐久意图/回执、Game/Host、现代视频礼包与旧免费礼包；无真实网络请求。

## 本轮新增（goal round 32）

- 纠正预算安全缺陷：`BenefitBoxClaimPolicy.MaxActionsPerCycle` 不再对非法值回退8或夹到8；合法范围整数 1..8，`IsValidMaxActionsPerCycle` 和 Effective 明确，动态策略在禁用检查后先验证预算，非法返回 blocked/`benefit-box-policy-invalid` 零候选。测试同步改为断言 0/99 非法、8 为合法最大。
- 新增不可变 `BenefitBoxFailureCooldown(long? BlockedUntilUnixMs)` 纯内存记录：`RecordOrdinaryFailure(now>0)` 取 now+10分钟（溢出 long.MaxValue）并与已有更晚截止取最大；`RecordAuthoritativeSuccess()` 清空；`IsBlocked(now)` 只在正 now 且截止>now 时为真；非法时钟不生成窗口。保留原记录不变。planner 的 cooldown 输入仍由调用方显式给出，未自动接入。
- 明确不是完整失败分类器：不区分超时/会话过期/经验保护停止信号，不记录每接口映射/审计/写前失败，不持久化/重载/重启恢复，不把成功冷却清除当作刷新完成；无 Game/Host、发送/回执/经验/礼包实现。
- 新增/调整 1 项测试使 BenefitBoxClaimTests 共4项；Rules完整210、Game47共257通过。文档中 round31 的无效预算回退描述已注明纠正并替换，避免将旧不安全行为误记为新要求。

## 本轮新增（goal round 33）

- 规则层 `BenefitBoxStatusReader` 抽取 `TryReadLedger`/`BenefitBoxLedgerSnapshot` 与 `ToSyncValue` 供 Game 复用；仅 canonical benefitBoxTot.benefitBox 且 drawCnt 非负整数、reset 有效正时间的完整快照。
- 新增 `MyGardenWorld.Game/BenefitBox/`：状态 schema（drawCnt/resetCntTime）、normalizer、空参数 `mygarden.benefitbox.draw` 动作目录、expected effects 记 previousDrawCnt/previousResetAtUnixMs、策略/注入 IClock 前置、ActionVerifier。策略每 tick 最多一个动作；只有原始 drawCnt>0 才提出，纯时间累积出的可用量即使 planner ready 也不自动发起（待回执模型实机确认）。
- 保守回执模型：同 ActionId 且 Applied/AppliedNoChange 的完整快照 `afterDraw == previousDraw-1` 且 `afterReset >= previousReset` 才 Confirmed；无关联当前可见只 NeedMoreEvidence/Unproven，不变/降2/重置回退不确认，基线不符 Indeterminate。它假设一次 draw 恰好消费一个原始 drawCnt 且 reset 不回退，**不是已实机证实**；没有奖励/经验/背包核对。
- Host 新增 `BenefitBoxHostConfiguration`、`CreateBenefitBoxConfiguration(raw, policy?, clock)`、`AddMyGardenWorldBenefitBox`、`BuildBenefitBoxHost`；只注册宝箱 draw，不注册礼包。
- 新增 `BenefitBoxGameAdapterTests` 4 项与 `BenefitBoxHostIntegrationTests` 3 项：规范化/目录/默认禁用/clock 前置/原始量限制/确认与未关联/异常快照；真实引擎临时 SQLite 确认一次重启不重发、禁用零派发、Accepted 无证据在途跨重启不重发。Game 完整 54 项（原47+7），Rules 重新构建 210 项，共264项通过。
- 仍无持久冷却接线、跨 tick/重启后继续消费剩余量的完整验证（本轮 Host 夹具仅1个原始箱验证清零后不重发）、重试/错误停止分类、经验保护/奖励估值、真实发送权限/传输/回执实证或现代/旧礼包；不能与该独立 Host 外其他切片共宿。

## 本轮新增（goal round 34）

- 新增 `MyGardenWorld.Rules/MaterialShop/MaterialShopRefreshRules.cs`，第九个玩法领域。`TryNextRefreshCost(mrCount)` 严格拒绝负数；0/1/2→0；3..6→1<<(n-3)（1,2,4,8）；7→12；8→16；>=9→20（旧线性公式饱和20，不溢出）。`NormalizeMaxYuanbaoCost` 对缺失/NaN/∞/负数回退4，有限非负向下取整并夹到16。`TryRemainingFreeRefreshes` 要求显式非负整数免费配置和合法 mrCount，否则 unknown。
- 新增 `MaterialShopRefreshQuotePlanner.Quote(enabled, windowOpen, shopLedgerKnown, mrCount, configuredFreeRefreshTimes, configuredMaxYuanbaoCost, yuanbaoBalance)`：默认调用方禁用；依次阻断 disabled/outside-window/ledger-unknown/负次数/quota未知；有免费次数给 free 报价不查余额；免费额度耗尽后付费档必须费用不超有效上限且元宝余额明确足够，否则 blocked；返回 NextCost/RemainingFree/Kind，仅 ready-readonly 报价，不写入、不执行刷价、不验商店货架/响应/持久意图。
- 未实现：窗口 23:50–24:00 的显式时区/秒边界、真正账号单一设置源、c_shop_cultivate/shopCultivate 账本投影、购买行/金币、刷新返回或账本核对、付费预算/每轮1次成功后再刷新/未确认阻断、冷却、持久账、Game/Host 或网络。
- 新增 `MaterialShopRefreshRulesTests` 3 项：费用表/大数饱和/负数；上限默认回退/夹16/阈值；免费与付费报价及 disabled/window/ledger/negative/quota/over-limit/missing-or-insufficient balance 各阻断。Rules 完整 213 项通过；Game 重新构建 54 项通过，共 267 项。

## 本轮新增（goal round 35）

- 新增 `MaterialShopRefreshWindow.cs`：`TryParseClock` 只接受严格 HH:mm，00..23分钟00..59或仅24:00；`TryResolve` null start/end分别默认23:50/24:00，显式无效或 start>=end 整体 invalid。`Evaluate(nowMs,timeZone,start?,end?)` 用显式 TimeZoneInfo 将正 Unix ms转本地，按本地 TimeOfDay的 [start,end) 判断，无跨午夜窗口；默认窗口23:50:00含、23:59:59含、本地00:00:00不含。
- 返回 `MaterialShopRefreshWindowReport(WindowValid,IsOpen,Reason,LocalDate,LocalTimeOfDay,StartMinuteOfDay,EndMinuteOfDay)`；无效配置/非法时钟不开放，outside 仅表示窗口外非坏配置。仅字符串输入，不读取环境变量或机器时区；仅判断，不触发 refresh。
- 新增 `MaterialShopRefreshWindowTests` 3 项：默认窗口边界/延时到本地午夜；显式UTC+8避免UTC误判、左闭右开；缺省/null与非法格式/24:00起/起>=止/非法时钟不开放。Rules完整216项（本轮新增3）；Game重新构建54项，共270项通过。
- 未实现：账号单一事实源/环境读取、c_shopCultivate/shopCultivate账本投影、购买/刷新发送、窗口结束时仍需重验/等待结果、每轮预算/成本确认、Game/Host或实机。

## 本轮新增（goal round 36）

- 新增 `MaterialShopPurchasePlanner` 与 `MaterialShopPurchaseRow(ShopId,CanBuy,PriceItemId,PriceNum?)`：纯输入为调用方已提取的行证据，PreflightOnly/WritesSupported=false。默认 bool enabled=false；余额 null/负或 rows null 整轮阻断；空/无候选 idle。
- 行级规则：ShopId<=0 拒绝；重复 ShopId 后续拒绝；CanBuy=false 跳过；货币必须显式为金币 itemId11，缺失/非11拒绝；PriceNum 必须显式>0；价格>剩余余额仅跳过该行，继续后续行；余额/花费用 long 不产生负数。输出 PlannedRows(ShopId,PriceNum)、SkippedRows(ShopId?,reason)、PlannedGoldCost、RemainingGold；**不伪造或转发 action/wire 参数**，不写金币/库存。
- 新增 `MaterialShopPurchasePlannerTests` 3 项：默认禁用/余额与行未知；余额40按序跳过50与20后买30与10，零价/已不可买/重复/其他货币均不扣预算；坏 ShopId、缺/零/负价与未知/非金币货币零候选。
- 验证：新过滤 3 项通过；完整 Rules 首次进程运行超过90秒无输出被取消（已知偶发挂起，不记作失败），随后 --no-build 重跑完整 219 项通过；Game 重新构建 54 项通过，共273项。临时挂起 job 已请求取消；无真实网络。
- 未实现：c_shop_cultivate 静态配置、shopCultivate.infoMap/bRecord/剩余限购与 action 的真正解析、金币余额/元宝余额同步投影、进店 enter、购买串行/更新库存/回执/停止、失败冷却/耐久意图、Refresh Planner接入窗口时区、Game/Host或实机。

## 本轮新增（goal round 37）

- 新增 `MaterialShopConfig.cs`：`MaterialShopConfigReader.Load(raw)` 只读 c_shop_cultivate，`Create(rows)` 严格投影 `MaterialShopStaticConfig(Available,Error,FreeRefreshTimes?,AutoRefreshSeconds,Rows)`。meta `id=-1` 唯一，`$frTimes`/`$autoRefreshCd` 必须显式非负整数（frTimes 不超 int），缺/坏/重复 meta 整体 invalid，FreeRefreshTimes=null 而非旧0回退。
- 每个正 shopId 唯一；items取首对内层 [rewardItemId,rewardCount] 正数；costs为 [priceItemId,basePriceNum] 正数；bLimit[0] 仅非负十进制字符串或非负整数；unlock_lvl/sort 若存在须非负整数，否则默认0仅用于排序展示。任一坏行/重复ID/零ID整体 invalid；输出按 Sort/ShopId 排序，不修改配置。
- 数值解析对 decode 后 double-backed JSON、int/long 及 JsonElement 字符串兼容（首版只按 long/int 失败，探针实际发现 double backing 后修复）。临时只读探针逐一核对旧仓库17份 g-data：17/17 Available，均63个商品行、freeRefreshTimes=3、autoRefreshSeconds=9000；探针不入库。
- 新增 `MaterialShopConfigTests` 3项（元数据/价格/限购/排序；缺失坏 meta 不捏造额度；坏奖励/价格/限购/排序/零ID/重复ID整体拒绝）。Rules完整222项通过；Game重新构建54项通过，共276项。
- 未实现/未接线：静态奖励的语义/刷新奖品结果、shopCultivate.infoMap/bRecord/限购剩余量、动态金币/元宝、将 FreeRefreshTimes 自动传入 Quote、购买真实action构造、进店/购买/刷新写入与结果核对、持久意图/冷却、Game/Host/实机。

## 本轮新增（goal round 38）

- 新增 `MaterialShopBoardReader.Read(sync, config)`：静态配置必须 Available；仅接受 canonical `shopCultivate` 对象，`infoMap`、`bRecord` 都必须对象，否则整体 unknown 带原因；可选 mrCount 若存在必须非负整数，否则 MrCount=null 且 Issue。
- 每个 infoMap 键必须正 shopId 且存在于静态配置，否则该行跳过记 issue；成本显式从实时 `[priceItemId,priceNum]` 或嵌套首对内层读取，整数（兼容 double-backed）解析；缺失/坏成本、bRecord 负/非整数不捏造 fallback，逐行拒绝并记 issue；其他健康行仍可进入预检。bRecord 缺键视为0已购。
- 行 CanBuy 仅当剩余 limit-bought>0 且价格货币为金币11且价格>0；静态价格不回填缺失实时成本，旧 canBuyAll 未移植；行只输出 MaterialShopPurchaseRow 供已默认禁用的 `MaterialShopPurchasePlanner` 选择候选，不构造真实 action，不读取金币/元宝，不写。
- 新增 `MaterialShopBoardReaderTests` 3 项：实时货币/成本与已买记录投影→购买预检、嵌套成本/已购跳过；坏整体映射 unknown 及行级隔离原因；非金币/零价/小数价不买且不回退静态价。Rules 完整 225 项通过；Game 重新构建 54 项通过，共 279 项。
- 未实现：金币/元宝余额真实同步投影、实际 enter/buy/refresh 参数构造或发送、动态货架刷新结果核对、账本/回执/持久意图/冷却、窗口和 Quote/购买真正串成策略、Game/Host 或实机。

## 本轮新增（goal round 39）

- 新增 `MaterialShopResourceReader.Read(sync)`：要求 `$usrTot.data` 对象，否则两种余额 unknown + `material-shop-user-data-missing`。优先读 data.gld（金币）/data.dmd（元宝），必须非负整数（double-backed 整数值或纯数字字符串允许，负/小数/空白/其他类型 invalid）。显式属性存在但非法时记 `<resource>-balance-invalid`，绝不再回退 bag，也不误作0。
- 显式属性缺失(null/absent)才尝试 data.bag 的 `"11"`/`"1"` 非负整数回退并记来源；缺/坏记原因 unknown。结果 `MaterialShopResourceBalances(GoldKnown,Gold,GoldSource,YuanbaoKnown,Yuanbao,YuanbaoSource,Issues)` 不保留账号标识或原始同步。
- 独立测试证明可把 Balance 显式传给 `MaterialShopPurchasePlanner`/`MaterialShopRefreshQuotePlanner`；没有自动串联为策略或授权。新增 `MaterialShopResourceReaderTests` 3 项（canonical 正/零值；bag fallback；非法显式值不回退及坏根 unknown）；Rules完整228项通过。
- 未实现：数据新鲜度/账号绑定/快照一致性检查、data.usr或其它旧别名兼容、进店/购买/刷新实际发送、扣预算或回滚、付费/免费结果账本核对、持久意图/冷却、Game/Host/实机。

## 本轮新增（goal round 40）

- 新增 `MaterialShopCyclePolicy(Enabled,PurchasesEnabled,RefreshEnabled,MaxYuanbaoCost,WindowStart?,WindowEnd?)` 与 `MaterialShopCyclePlanner.Preflight(sync,config,policy,now,tz)`。总开关默认调用方关闭；配置不可用/关闭返回 cycle-blocked 且不做分量投影。
- 启用后仅读一次静态配置、动态货架、余额/显式时区窗口，并在各自显式 PurchasesEnabled/RefreshEnabled 下调用默认禁用购买预检/刷新只读报价。Purchases禁用显式 blocked purchase-disabled；Refresh禁用显式 blocked refresh-disabled；窗口无效直接 blocked 原因保留；Refresh启用时把 Board.MrCount（无效按-1阻断）、config.FreeRefreshTimes、余额/上限传入 Quote，不捏造额度。
- 顶层 cycle-preflight-ready 仅当任一启用子项有购买候选或报价 eligible；无候选但账本已知 idle；账本未知 blocked。保留 Board/Balances/Window/Purchases/Refresh 原报告及顶层关键 reasons；固定 PreflightOnly=true/WritesSupported=false。候选只是贪心预览，不进入窗口时间竞态校验或每轮一次执行。
- 新增 `MaterialShopCyclePlannerTests` 3 项：总开关禁用/坏配置零投影；完整快照7400金币购买两行+免费刷新报价/开放窗口；禁用购买、无效窗口以及余额4000只买首行/未启用刷新 blocked。Rules 完整 231 项通过；Game 重新构建 54 项通过，共 285 项。
- 未实现：任何真实 enter/buy/refresh 参数构造或发送、逐动作耐久意图/预算串行/刷新后重读与结果核对、未知结果停止、异常分类/冷却、窗口到期重验、账号设置单一事实源、Game/Host/一致快照新鲜度或实机。

## 本轮新增（goal round 41）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeSpendingGate.cs`，第十个玩法领域。`ParseMode` 仅精确 guard→Guard，其余 legacy/0/空/大小写变体/未知→Disabled；`FlowerUpgradeGuardSettings.Default` 记录文档常量 minGold10000/minEssence10/maxPerRun1/maxPerDay1/maxGoldPerDay10000/maxPaybackDays3/waterDropsPerDay720/sellPriceRate0.45/rejectionCooldown300000ms；`IsValid` 要求门槛非负、run/day>=1、回本天数/水滴>0、费率(0..1]、冷却>=0。
- `FlowerUpgradeSpendingGate.Evaluate(rawMode,settings,currentGold,currentEssence,goldCost,essenceCost,upgradesThisRun,upgradesToday,goldSpentToday)` 仅部分 guard：guard 且设置合法且输入非负；先拒绝金币/精华不足，再投影扣费后检查保留金币/精华线、本轮/本日次数，最后 checked 日金币花费不超上限（溢出失败）；返回明确原因与投影值，不修改余额/账本。
- **明确非完整花升级资格**：未读取 cultivateMap/c_flowerLevel，不检查白名单、可下种/库存、每滴增产、双口径回本；settings 的 payback/water/rate 仅常量校验不参与决策；无拒绝冷却状态机（仅默认毫秒值）、无原子预算/耐久账、无请求/动作/Game/Host。
- 新增 `FlowerUpgradeSpendingGateTests` 4 项：模式关闭/默认值；允许与边界；保留/次数/日金币明确拒绝；非法设置/负输入/溢出失败关闭。Rules 完整 235 项通过；Game 重新构建 54 项通过，共 289 项。

## 本轮新增（goal round 42）

- 新增 `FlowerUpgradeRejectionCooldown(BlockedUntilUnixMs?)`：Empty；IsBlocked 仅正 now 且 until>now；`RecordBusinessRejection(now>0,cooldownMs>=0)` 以 now+ms 并保留已有更晚截止（溢出 long.Max），非法时钟/负窗口不变，0覆盖不新增/不清已有窗口；`RecordUnknownOrPending` 原样返回；`RecordAuthoritativeSuccess` 清空；原值不可变。
- `FlowerUpgradeSpendingGate.EvaluateWithCooldown(...cooldown,now)`：仅当显式传入冷却 IsBlocked(now) 时先返回 blocked `flower-upgrade-rejection-cooldown` 且无投影；否则复用原部分 SpendingGate。仍由调用方负责只在业务拒绝时调用 RecordBusinessRejection；引擎错误类型/停止错误/未决结果的分类未实现，未知结果没有被错误记入冷却。
- 明确边界：这是纯内存记录，不持久化/重载/版本/时钟持久化，不按日清理、不原子写，不自动把成功/拒绝/未决接入状态机；冷却到期不自动重试或核验；未新增 Game/Host 或发送。
- 新增 `FlowerUpgradeRejectionCooldownTests` 3 项：5分钟即时/边界、0覆盖与未知/成功、非法输入及显式门阻断。Rules 完整 238 项通过；Game 重新构建 54 项通过，共 292 项。

## 本轮新增（goal round 43）

- 新增 `FlowerCultivateLevelReader.Read(sync)` → `FlowerCultivateMapReport(MapKnown,Error,Flowers,Issues)`。仅接受 `cultivateTot.cultivateMap` canonical 对象；其他旧别名 cultivate.cultivateMap/cultivateMap 不静默合并，缺/非对象 unknown+`flower-upgrade-cultivate-map-unavailable`；空 canonical map known-empty。
- map 键必须正十进制花ID且规范数字不重复（01 与1等判重复）；行必须对象；若 flowerId 字段存在必须正且等于键。lvl/level/lv 可取同义等级，存在值必须正整数（double-backed整值兼容）；缺失/非法或同义字段互相矛盾该行拒绝并记 `...-level-invalid:<id>`，其他健康行保留；按 FlowerId 升序输出 `FlowerCultivateLevel(FlowerId,Level)`。不读费用、库存或命令。
- 新增 `FlowerCultivateLevelReaderTests` 3项（等级同义/排序/双精度整数；坏花ID/矛盾或非法等级/坏行/重复/坏键隔离；缺非canonical unknown及空map known）。Rules 完整 241 项通过；Game 重新构建 54 项通过，共 295 项。
- 未实现：c_flowerLevel 费用/精华ID/最大等级/解锁要求、库存与金币精华关联、白名单/可下种/增产/回本、候选/动作/Game/Host；无效行不会 silently 从候选列表消失而影响资格（尚无候选链）。

## 本轮新增（goal round 44）

- 新增 `Rules/GardenWater/WaterwheelBucketFailureRules.cs`，第十一个领域。常量 BASE60,000ms / MAX30分钟 / MaxAttempts3。`TryDayKey(now>0,tz)` 用显式 TimeZoneInfo 生成本地 yyyy-MM-dd（不依赖机器或UTC日）。
- `Record(previous?,bucketNo>0,now,tz)`：非法桶/时钟返回 recorded=false 原状态不变；previous 非法结构/范围 fail-closed invalid-state 不变；同一本地日且同桶从 previous.FailureCount 累加，否则从0；count=min(3,prev+1)，1→now+60s，2→now+120s，3→RetryAfter=null exhausted；now+delay 溢出 saturate long.Max。
- `IsPending(state,bucketNo,now,tz)` 仅合法 state 同日同桶且 count==3 或 now<RetryAfter 为真；非法状态/跨日/换桶 false。第三桶耗尽当日持续 pending，次日/换桶可重新从1计数。记录不可变，无写入/重载/跨进程持久化。
- 新增 `WaterwheelBucketFailureRulesTests` 3项（60/120/耗尽与到期边界；显式UTC+8日界/换桶重置；坏状态/桶/时钟不变）；Rules完整244项；Game重新构建54项，共298项通过。
- 未实现：水车状态/配置/桶生成与领取、skip/recv顺序或视频桶、普通与失败结果分类、免费水滴余额/时段/阈值、任何耐久状态文件、动作/回执/Game/Host/实机；本状态不是发送许可。

## 本轮新增（goal round 45）

- 新增 `FreeWaterEligibility.cs`：FreeWaterWindow(startHour,endHour)，默认 [11,14)/[17,21)；Plan(sync,windows?,enabled,authoritativeWaterCount?,threshold=16,now,tz)。默认禁用；阈值负、显式权威水量 null/负、显式 windows 空/越界/起>=止均阻断，无配置表读取；显式权威水量>=阈值阻断 not-low（等于16不领）。
- 账本仅 canonical freeWater 或 freeWaterTot.freeWater；两存都有须 DeepEquals 否则 conflict，坏形状 shape-invalid，缺 missing。rTime 必须有显式时区有效时间；按注入时区的本地日比较，与当前不同则忽略 recvIdx（旧日下标不阻止今日索引），同日则 recvIdx 必须非负整数数组、坏值阻断。只有当前活动时段下标未领才 ready，blocked already-received 时仍保留 active 与 receivedTodayIndices 诊断。
- ready 输出唯一 FreeWaterPlannedRequest("gs.freeWater.recv", idx) 与 PreflightOnly=true/WritesSupported=false；idx 为显式时段配置顺序下标，不猜不遍历。未实现权威水量读取、刷新节流、参数真实发送、余额/recvIdx到账确认、每日上限执行、阈值来源设置/免费奖励额度。
- 新增 `FreeWaterEligibilityTests` 4 项（默认时区时段/默认禁用/阈值边界；同日 recvIdx 尊重与旧日忽略/坏下标；显式窗口左闭右开与坏配置；缺冲突坏账本/坏时钟）。Rules 完整 248 项通过；Game 重新构建 54 项通过，共 302 项。

## 本轮新增（goal round 46）

- 新增 `GardenWater/WaterDropAuthorityReader.cs`：严格按顺序路径 $usrTot.data.bag[7]、$usrTot.data.itemMap[7]、$usrTot.usr.bag[7]、$usrTot.usr.itemMap[7]、$usrTot.bag[7]、$usrTot.itemMap[7]、$usrTot.oi.bd[7]、oi.bd[7] 查自有键 `"7"`。仅接受非负整数（double-backed整值/纯数字字符串/非负long/int），不取 floor、不把负数归零；空字符串/负/小数/空白字符串/null/bool invalid。
- 返回 `WaterDropAuthorityReport(Known,Count?,SourcePath?,Issue?)`；首个存在键若坏则 Unknown 带路径且不继续后续路径；路径容器非对象记 `water-drop-map-shape-invalid:<path>`；无任何候选 key 为 unavailable。仅读取服务端同步快照，不接受/模拟 client-computed-server-baseline 信任类别；无失效标记函数。
- 可把 Known 的 Count 显式传给 FreeWaterEligibilityPlanner；未自动从同步串联进策略。新增 `WaterDropAuthorityReaderTests` 3项（优先级；全部7+1路径与零/字符串整数；坏值不回退、坏形状、缺路径、非7键）。Rules 完整 251 项通过；Game 重新构建 54 项通过，共 305 项。
- 未实现：来源快照新鲜度/观测时间戳、权威 vs 客户端推算信任状态机、每次水源动作后失效、刷新节流、免费水滴领取及到账核对、持久化、动作/Game/Host 或实机。

## 本轮新增（goal round 47）

- 新增 `GardenWater/WaterAuthorityTrust.cs`：WaterAuthorityKind Invalidated/ServerAuthoritative/ClientComputedFromServerBaseline；WaterAuthorityState(Kind,Count?,SourcePath?,ObservedAtUnixMs?)。FromServerSnapshot 仅 Known 非负 count 且 observedAt>0 => Authoritative，否则 Invalidated；CanAuthorizeSpend/CanConfirmReceipt 仅 ServerAuthoritative。
- `ComputeClientFromServerBaseline(delta,observedAt>0)` 只能从 ServerAuthoritative 基线做 checked 加减，结果非负才得 ClientComputedFromServerBaseline（保留来源/观测时间），否则 Invalidated；客户端推算不能再链式作为基线；不可能把推算当回执或花费依据。`AfterWaterSourceDelta()` 对非 Invalidated 返回 Invalidated 静态实例，对已失效返回自身；原记录不可变。
- `FreeWaterEligibilityPlanner.PlanWithAuthority(...,WaterAuthorityState? authority,...)` 只当 Kind=ServerAuthoritative 时传 Count 给既有 Plan；ClientComputed/Invalidated/null 全按 authority-unknown 阻断。测试覆盖服务端低水可由权威值进入 ready、客户端扣减或失效值不能进入。
- 明确边界：ObservedAtUnixMs 仅存储，不自动判定新鲜/年龄；无观测时间/来源一致性验证、后台刷新、动作后自动接线或持久化；无发送/到账/GameHost/实机。
- 新增 `WaterAuthorityTrustTests` 3项（服务端/未知；客户端推算不授权且不链式/不下溢；失效不可变与免费水滴门拒绝客户端推算）。Rules完整254项；Game重新构建54项，共308项通过。

## 本轮新增（goal round 48）

- 新增 `GardenWater/FreeWaterReceipt.cs`：FreeWaterReceiptVerifier.Verify(baselineReadyReport,beforeServerBalance>=0,afterSync,afterAuthority?,now,tz)。基线必须 ready 且 PlannedRequest.Idx==ActiveSlotIndex；否则 invalid baseline。未把 ok/errMsg 文本作为确认输入。
- 证据1：afterAuthority Kind=ServerAuthoritative 且 count>=0 并严格大于 before -> balance increase；ClientComputed/Invalidated/null 绝不计为余额增加，AfterServerBalance=null。证据2：after canonical或一致嵌套账本的显式 rTime 换到注入时区为当前本地日、recvIdx 完整有效且含基线计划 idx -> indexObserved；旧日/其他idx/坏账本不确认。
- 两者任一共存分别原因 balance-increase/index/both；均无 reason evidence-not-observed。不修改 baseline 或 authority；无尝试/请求 id 关联，调用方给的 after 快照不是自动权威刷新。
- 新增 `FreeWaterReceiptVerifierTests` 3项（余额增加/索引/两者；客户端推算与同日同额/其他idx/旧日/坏账本；无效基线/负前值/无证据）Rules 完整257项通过；Game重新构建54项通过，共311项。
- 未实现：真实发送/回执请求关联、刷新节流、确认后的持久完成账本/防重发、同轮二次领取、失败分类、Game/Host或实机；自动将服务端快照标权威仍由调用方负责。

## 本轮新增（goal round 49）

- 新增 `Game/FreeWater/` 独立切片：StateSchema `mygarden.freewater` v1 保存原样权威水量 `water`、`rTime` Unix ms、`recvIdx` 非负整数数组完整快照。Normalizer 仅接受 canonical `freeWater`/`freeWaterTot.freeWater` 一致且 `rTime` 显式有效、recvIdx 非负整数的账本，以及 WaterDropAuthorityReader 的已知非负服务端余额；缺权威/冲突/坏账本拒绝。只为把账本原样投给策略而将规则 `TryLedger` 公开（仍只做结构核对）。
- `FreeWaterGamePolicy` 默认禁用（显式 Enabled + threshold，默认16、可显式 Windows，否则规则默认 [11,14)/[17,21)）；Strategy 从观察的 count 形成当次 ServerAuthoritative 标签后 PlanWithAuthority，就绪至多一个 `mygarden.freewater.recv {idx}`；Precondition 用注入 IClock 与显式时区当前投影重算，阈值/已领/禁用/窗口/不一致全拒绝。round49时未接线配置表；无真实刷新节流或免费奖励额度验证（配置纯读取见round50）。
- 参数/期望效应严格一字段；验证器对基线 plan 必须 ready 且 idx/前值一致，仅关联本动作的 Applied 完整快照的权威水量严格增加或同日有效 recvIdx 含 idx 才 Confirmed。无关联/次日仅索引/前值矛盾/未知全部不确认；不信任 ok 文本，不验证奖励额度；基线 plan 在动作 DispatchTime（缺省 EvaluatedAt）重算。
- `MyGardenWorld.Host` 新增独立 `FreeWaterHostConfiguration`、CreateFreeWaterConfiguration、AddMyGardenWorldFreeWater、BuildFreeWaterHost；不并入六个既有独立宿主，均不能同 DI 共用。四适配器测试 + 三真实引擎 SQLite 内存夹具测试通过：确认一次重启不重发；默认禁用零派发；Accepted 无证据在途跨重启不重发（测试世界已变化但持久动作仍阻止新派发）。
- Rules 完整257项、Game 完整61项，共318项通过。无真实网络请求/登录/凭据/实机；无统一多玩法宿主或交互控制台。

## 本轮新增（goal round 50）

- 新增 `Rules/GardenWater/FreeWaterConfig.cs`：`FreeWaterConfigReader.Load(raw)` 只通过现有 GameDataTableDecoder 读取解码后的 `c_gameCfg`，`Create(rows)` 严格要求每行有整数 id，恰一 id=-1 元数据行（多/缺拒绝）；`$freeWaterTime` 显式非空两整数数组，0<=start<end<=24，且时段不得重叠（不取首个、不猜测并列）；`$freeWaterNum` 严格为 `[7,正数量]`，不是道具7/零/负/小数/额外元素都 invalid。坏表/坏值无默认窗口或默认奖励，错误稳定为 `free-water-config-*`；不读取/推导元宝补领或自动消费。
- 新增17项纯配置测试（合法/双精度整值、行ID与缺表、缺坏/小数/越界/重叠窗口、缺/错道具/非正/非整/额外奖励元素）；Rules 完整274项通过。未重新运行Game（本轮无Game改动，上一轮Game61）。
- 另用临时系统外探针（不入库、不执行旧 JS/Node）对旧仓库只读17份 `work/g-data.*.text` 实际调用新 Reader：17/17 Available，全部窗口 `[11-14],[17-21]`、奖励 `7:30`；其余字段不进入本切片。该数字是历史解码快照读取结果，不代表线上现行配置或真实奖励到账。
- 未实现：将配置自动接入策略（目前仍需显式传 Windows/阈值/Enable）、奖励到账额度校验、refresh节流、水桶完整状态机、发送/传输/持久确认、实机。

## 本轮新增（goal round 51）

- `FreeWaterHostConfiguration` 增加可选 `StaticConfig` 诊断引用；保留原有显式 `FreeWaterGamePolicy` 工厂。新增两个 Host 工厂重载：从原始 `JsonNode` 经严格 Reader 读取，或直接接收已验证 `FreeWaterStaticConfig`；额外 `enabled` 必须由调用方显式给出，`threshold` 负数参数拒绝。
- 仅当 `StaticConfig.Available && enabled` 启用策略并用严格配置的 `Windows` 覆盖显式策略窗口；枚举仍由 FreeWaterEligibilityPlanner 执行 `[start,end)`、阈值、本地日、recvIdx 与权威规则。配置无效/缺失时 policy.Enabled=false 且 windows 为非接受空集合（不回退默认窗口）；仅读取 schedule 自动接线，RewardCount 仅保存在诊断配置中，不用于回执或到账校验。
- 扩展测试：首条真实 SQLite 宿主测试改用 `FreeWaterConfigReader.Create` 得到的 `[10,12)` 配置与本地时钟10:30（在默认窗口外）自动启用、确认一次且重启不重发；新工厂单测合法/无效/缺表；新增真实 SQLite 宿主测试：显式 enabled=true 但配置 invalid 时状态仍禁用且零派发。
- 实际验证：Rules 完整274项、Game 完整63项（新增2项），共337项通过。无真实网络/配置热更新/奖励额度校验；仍独立单玩法宿主。

## 本轮新增（goal round 52）

- 新增 `Rules/GardenWater/WaterwheelConfig.cs`：严格只读 `c_waterwheel`，每行整数 id、唯一 id=-1 元数据；`$bucketCreateCd` 正整秒（另给 checked 毫秒）、`$bucketExistMax` 与 `$bucketGetMax` 正整数；`$bucketWaterNum` 非空，每项必须正好 `[7,正数量,正权重]`，不允许错道具/非整/重复数量或权重和溢出。Available 才暴露 min/max 奖励量与权重和，invalid 全零/无档位且无默认配置；`$bucketAdvRate` 语义未知不用于逻辑，`$bucketShareId` 亦未进入自动视频流程。
- 新增 `WaterwheelServerStateReader.Read`：只接受完整 `waterwheel` 或 `waterwheelTot.waterwheel`（两者同时存在须 DeepEquals）；count 必须非负整数，advList 必须为数组且每个项为 <=int.Max 的正整数序号，规范化排序去重。缺状态/坏容器/缺字段/负或小数 count/坏视频序号/冲突均 Known=false 带稳定原因，不把缺省当0或空；不解析合并增量或旧账本。
- 新增 `WaterwheelQuotaPlanner.Evaluate`：仅在配置 Available 且服务端状态 Known 时返回服务端配额只读：Remaining=max(0,GetMax-count)，有余量才给 NextClaimOrdinalCandidate=count+1，并按规范化 advList 标明候选是否为视频桶；超额只归零剩余。固定 PreflightOnly=true、WritesSupported=false、LocalStoredBucketKnown=false，不是本地有桶证明也不是发送许可。未实现本地桶数/生成时间/每日0点重置/持久化、奖励随机抽取或到账额度、普通/视频桶动作顺序、失败分类/回执、Game/Host/实机。
- 新增16项纯规则测试（配置合法/双精度整值/坏上下限/坏奖励档/权重溢出/缺失重复元数据/缺表；完整状态/别名一致/缺坏字段/视频序号；配额/耗尽/超额/下一序号视频/未知）。Rules 完整290项、Game 仍63项，共353项通过。
- 临时系统外探针（不入库、不执行旧 JS）对旧仓库17份解码快照实际调用新 `WaterwheelConfigReader.Load`：17/17 Available，均 createCd=30秒、existMax=8、getMax=60、奖励档3/4/5/6/7各权重2000总权重10000。仅为历史解码数据核对，不代表当前线上或概率/到账已验证。

## 本轮新增（goal round 53）

- 新增 `Rules/GardenWater/WaterwheelBucketGeneration.cs`：`WaterwheelBucketGenerationState(DayKey,StoredBucketCount,NextGenerationAtUnixMs?,LastObservedAtUnixMs)` 为不可变纯内存估算状态；`Plan(previous?, remainingDailyClaimCount, config, nowUnixMs, timeZone)` 显式传可信配额与时间。仅 config Available、剩余在0..BucketGetMax、正整数时钟、合法状态才可推进；容量=min(BucketExistMax,剩余可领)，enabled/写入无授权。
- 懒生成规则：首次或新显式时区本地日重置 stored=0、从 now+生成间隔起表（容量0则无下时点）；到期按 floor((now-next)/interval)+1 计算应生成，再按容量余量截断；到满额 next=null，后续剩余容量增大且未满则从当前观察重新起表。每次成功观察推进 lastObserved=now；生成数受限制，不创造状态副作用。
- 安全边界：时钟回拨 now<lastObserved 返回原状态引用、generated=0、ClockRolledBack=true、Changed=false，不裁剪不生成；跨日不继承旧日本地桶。坏 config/remaining/now/state 均 Valid=false,State=null 且无变更。算术 checked，溢出 fail-closed。状态没有 profile/账户绑定、持久化、重载、同步对账或失败冷却字段（失败退避仍独立不可变规则）。
- 设计差异：相对于只读旧参考的机器本地日，本实现强制注入 TimeZoneInfo（测试UTC+8跨日与UTC仍同日）；按已记录每日重置语义清零本地存储估算，旧实现是否跨日保留本地计数未被本实现继承。此为纯确定性本地计时模型，不证明服务端实际有桶、不抽奖励、不发 `enter/recv/skip`、不与策略/GameHost 接线。
- 新增6项测试：首次/未到期；到期边界/长间隔按容量截断/重复观察不重复计；封顶/剩余容量扩容/裁剪；显式时区跨日与UTC对照；回拨不改状态；坏配置/额度/时钟/旧状态失败关闭。Rules 完整296项、Game 完整63项，共359项通过。

## 本轮新增（goal round 54）

- 新增 `Rules/GardenWater/WaterwheelReceiveEvidence.cs`：`WaterwheelReceiveEvidenceEvaluator.Evaluate(before,after,beforeAuthority,afterAuthority,config)` 先验严格配置 Available 与前后完整服务端状态 Known，否则 Unavailable，不产生证据。计算 claim 差与权威水滴差；客户端推算/失效/null 权威不计作差值。
- 保守证据规则：仅 claimAfter-claimBefore==1、前后水滴权威都 CanConfirmReceipt、水滴差>0 且<=c_waterwheel 配置最大奖励（WaterRewards max）才 `Confirmed`，同时携带 StateAdvancedExactlyOne/两种差值/abnormal=false。任一侧权威不可用仍可保留 StateAdvancedExactlyOne=true，但 PendingWaterSync 且 WaterDelta=null，不确认。
- `PendingWaterSync`：claim恰+1但权威水滴未增（0/负/不可用），稳定区分 before/after 不可用与未增原因。`WaterIncreasedWithoutClaimApplication`：权威水滴增加但 claim 未恰+1（同数或跳变），不确认。claim 减少/重置为 NotObserved(regressed-or-reset)，跳变未增为 NotObserved(jumped)，同数同水为 NotObserved(unchanged)。
- W-17异常：只要两权威可信且水滴差>配置最大奖励，优先 `OutOfRangeWaterDelta`、IsAbnormalWaterDelta=true，不确认，即使 claim恰+1；此超限只作旁证。没有最低奖励/精确奖励额度验证（自然恢复可叠加），没有新发送/冷却/重试。
- 明确边界：该函数仅比较调用方提供的状态，不提供动作/请求关联、snapshot链接、权威新鲜度、持久尝试或在途锁；Confirmed只是观察证据分类，不是发送回执/持久到账/实机证明。无 Game/Host 或接口参数生成。
- 新增5项测试：精确+1且水滴正增量/边界max确认；未增/客户端推算/失效/无基线/下降留Pend；仅水增/claim跳变/回退/不变不确认；超配置max即使+1也异常；缺配置或不可用状态Unavailable。Rules完整301项、Game完整63项（无Game源码改动，提交前重跑），共364项通过。

## 本轮新增（goal round 55）

- 新增 `Rules/GardenWater/WaterwheelPreflight.cs`：`WaterwheelPreflightPolicy(Enabled=false, WaterThreshold=16, AllowOrdinaryBucketReceive=false)` 默认关闭；报告固定 PreflightOnly=true/WritesSupported=false，PhaseBlocked/Ready 与稳定原因。`WaterwheelPreflightPlanner.Plan(sync, previousLocalState?, config, authority, failureState?, policy?, now, tz)` 不修改输入、不发送。
- 组合顺序：禁用即返回且无投影；非法负阈值；严格 c_waterwheel Available；完整服务端状态 Known；配额 Known；本地生成 Plan 合法（其结果 NextLocalState 即使后续阻塞也保留供调用方显式持久化，规则本身不保存）；服务端日配额>0；本地估算桶>0；坏失败退避状态（新公开 `WaterwheelBucketFailureRules.IsValidState`）或同桶退避中阻断；视频桶永远 `waterwheel-video-bucket-skip-not-implemented`（无合法 skip/凭证实现，不回退 recv）；未显式启用普通桶阻断；水滴须可信 ServerAuthoritative 且 count>=0；仅 count < 显式阈值才可 Ready。
- Ready 至多给 `WaterwheelPlannedRequest("gs.waterwheel.recv", BucketNo)`：BucketNo 是本次自称量 count+1 的关联线索，并非已确证协议参数；旧 recv 空参数。范围仅普通低水桶预检；未实现临近本地午夜强制清桶/免低水抑制、循环次数上限、刷新、失败/回执接入。水滴不满足/权威未知/客户端推算阻断。
- 明确边界：本地 stored>0 是配置与时钟的确定性估算而非服务端真实桶证据；单次 PreflightOnly 输出不是写许可，不产生耐久 intent/在途锁/持久化/冷却记录或实际派发。无新增 c_gameCfg 接线到该水车 planner（调用方显式传 strict config）。无 Game/Host/实机。
- 新增6项纯规则测试（禁用无投影；Ready/阈值严格小于/本地下一状态；缺或客户端权威/不允许普通/负阈值；视频桶阻断且未来普通桶可Ready；退避/耗尽/过期/坏退避状态/无本地桶/日配额耗尽；坏配置/缺失冲突服务端/坏时钟），Rules完整307项、Game完整63项共370项通过（Game仅兼容重跑）。

## 本轮新增（goal round 56）

- 新增 `Rules/GardenWater/WaterwheelMidnightFlush.cs`：`WaterwheelMidnightFlushRules.Evaluate(nowUnixMs,timeZone,windowMinutes=90)` 返回不可变窗口观察 Valid/Active/Reason/WindowMinutes/LocalDayKey/MillisecondsUntilReset；固定 PreflightOnly=true、WritesSupported=false 常量。显式 TimeZoneInfo 必需，不依赖机器本地时区。
- 使用现有 TryDayKey 验证正时钟/本地日；本地日期 AddDays(1) 后按注入时区 ConvertTimeToUtc 得下一本地零点；剩余毫秒非负且 <= checked(windowMinutes*60000) 才 Active（起边界含）。窗口0 为显式禁用 Valid=true Active=false reason flush-disabled，剩余null；负数或乘毫秒溢出窗口 invalid-window。坏 now、越界日期、无效/歧义转换异常均 fail-closed clock-invalid（不含猜测回退或默认开启）。
- 范围严格仅时间窗资格：不检查本地是否生成/存储桶、服务端 count/advList、水滴权威或退避；不意味着强制清桶、可跳过视频/广告、可绕凭证或可发送；round56时尚未接入；round57见下，仅以显式普通桶选项接入预检，仍非自动发送/视频清桶。
- 新增5项测试：默认窗口UTC+8本地22:30含边界/前1ms不活动/内1ms活动；0关闭/负/超大窗口；同一瞬间UTC+8已跨日本地零点而UTC仍12/31且后续窗口；自定义窗口边界含；坏时钟0/负/long.Max 全部 fail-closed。未测试夏令时特殊切换并声明未验证。Rules完整312项、Game完整63项共375项通过（Game仅兼容重跑）。

## 本轮新增（goal round 57）

- `WaterwheelPreflightPolicy` 末尾向后兼容追加 `AllowOrdinaryMidnightFlush=false` 与 `FlushBeforeResetMinutes=90`。`WaterwheelPreflightReport` 末尾追加可空 `FlushWindow`，只在策略明确启用午夜分支后才评估/返回，便于诊断；原策略/报告调用不改变默认禁用与低水行为。
- 仍按原顺序先检查配置/完整服务端状态/配额/本地生成/日配额/本地估算桶/退避/视频阻断/显式普通桶开关/可信水滴权威；随后若显式启用午夜分支，调用 strict WaterwheelMidnightFlushRules 用同一注入 now、时区与显式窗口；窗口无效 fail-closed `waterwheel-flush-window-invalid`，不给请求。
- 窗口 Active 时仅免除低水抑制（即使权威余额>=阈值也可 Ready）；仍不解除退避、不绕过普通桶显式开关、不需要低水但必须有可信 ServerAuthoritative 水滴余额、本地估算桶与服务端配额。窗口关闭(0)/未到窗口且水够维持原 water-sufficient，水低仍正常低水预检；策略关闭时不评估/不使用窗口，即使传入负分钟也不影响旧行为。
- 范围刻意收窄：只有普通低水桶的强制清桶例外。视频桶仍 `waterwheel-video-bucket-skip-not-implemented`，即使午夜也不 skip/不回退 recv；不看服务端是否有真实桶，不执行循环次数上限、在途阻断、刷新、持久化或实际发送。Ready仍固定 PreflightOnly=true/WritesSupported=false，`BucketNo`仍仅关联线索。
- 新增2项综合测试（活动窗口包含边界/前1ms、高水普通可Ready、窗外高水阻断/水低Ready、0禁用；视频午夜阻断、普通未开、权威缺失、坏窗口、关闭功能忽略坏窗口）；Rules完整314项、Game完整63项共377项通过。

## 本轮新增（goal round 58）

- `WaterwheelPreflightPolicy` 末尾追加 `MaxReceivesPerCycle=8`、`FlushMinimumReceivesPerCycle=60`；`WaterwheelPreflightPlanner.Plan(..., timeZone, int attemptsTakenThisCycle=0)` 增加调用方计数参数，保持原调用兼容。计数是调用方声明的本轮收桶尝试占用（应保守包括已派发/结果未知，不仅成功），本规则不自动递增、不区分失败/成功、不持久化。
- 早停校验：Enabled 先于其他；负阈值旧规则后新增 attempts<0 或 Max<1 或 FlushMinimum<1 即 `waterwheel-policy-cycle-budget-invalid` 无投影（不夹逼成8/1，不默许0）。有效上限普通=`MaxReceivesPerCycle`；只有显式 `AllowOrdinaryMidnightFlush` 且严格窗口 Valid+Active 时=`max(Max,FlushMinimum)`；策略关闭午夜时即便本地处于22:30+也不提高。
- 上限只在配置/服务端/本地生成/桶/退避/视频/普通开关/权威/水位抑制/午夜资格全部通过后检查：`attempts >= effectiveLimit` 阻断 `waterwheel-cycle-receive-limit-reached` 且无 PlannedRequest；attempts==limit-1 可 Ready，计入边界前检查。仍只输出只读线索，不自行 consume/advance 计数，不创建耐久预算或在途锁。没有把失败退避算作计数，也不因失败重置计数（调用方可更保守）；未实现跨tick独立预算对象/强制阶段其他规则。
- 新增1项综合边界测试覆盖普通7允许/8阻断、午夜活动高水 attempts8与59允许/60阻断、午夜外8阻断、高水抑制优先、显式较小Max3/FlushMin5活动允许4阻断5及普通允许2阻断3、负attempts与0上限 fail-closed。Rules完整315项、Game完整63项共378项通过。

## 本轮新增（goal round 59）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeCostConfig.cs`：`FlowerUpgradeCostConfigReader.Load(raw)` 用现有 `GameDataTableDecoder` 实际读取 `c_flowerLvl`；`Create(rows)` 返回 MaxLevel 与确定性排序（FlowerId,CurrentLevel）的不可变费用行 `FlowerUpgradeCostRow(FlowerId,CurrentLevel,GoldCost,EliteItemId,EliteCost)`。`TryGetUpgradeCost` 仅在配置 Available、正花ID与1<=current<max精确命中返回，否则 false，无 generic levelCfg/基础行回退。
- 严格结构：每行 id 必须整数；恰一 id=-1 元数据，`$lvlMax` 整数1..99（2位级别键上限），重复/缺失/超界 fail-closed。详细行须含 fLvl 整数1..max；id%100==fLvl、id/100>0，花ID+两位级别唯一，重复拒绝；id 超 long/100 拒绝。级别<max：gldCost必须正整数，lvlUpCost必须恰两整数 [正精华ID,正数量]；max档：gldCost必须0且不得有lvlUpCost属性。仅读升级成本，cd 等生长数值不纳入，不验证概率/库存/解锁/白名单/回本。
- 实际历史解码表包含无 fLvl 的旧3字段基础行（id,gldCost,cd），不是逐级升级费用：只允许恰好3个键、gldCost/cd非负整数，通过后忽略，不把它当指定花/等级成本；其他无 fLvl 形状/额外键/坏数值全部 `flower-cost-config-legacy-base-invalid`。所有坏行使整配置 Invalid/空费用行，不继续用健康行。错误稳定 `flower-cost-config-*`，不做旧默认20回退。
- 新增26项测试：逐花精确读取/满级不返费用/基础行不混用/未知花；整数double-backed与排序；$lvlMax缺坏重复；行ID/fLvl不一致/重复/级别越界；非法或缺失金币精华成本/满级行污染；旧基础行只允许精确形状。Rules 完整341项、Game 完整63项（仅兼容重跑）共404项通过。
- 另用系统外临时探针对旧仓库17份 `work/g-data.*.text` 实际调用新Reader：17/17 Available，全部 MaxLevel=20、UpgradeRows=5415、Distinct FlowerId=285；实读例：花23001 lvl1→金币80/精华(22001,1)，lvl19→金币60000/精华(22001,15000)，lvl20无升级行；花23319 lvl19→金币1125000/精华(22319,15000)。仅为历史解码快照，不代表线上现行或实机升级结果。

## 本轮新增（goal round 60）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeCostProjection.cs`：`FlowerUpgradeCostProjector.Project(FlowerCultivateMapReport? levels,FlowerUpgradeCostConfig? costs)` 只做纯查询连接。地图 Known 且费用配置 Available 才 CostsProjectable=true；否则 Error 取对应严格原因且空候选/空issues，不伪造成本。不消费原始JSON或自行放宽读取器规则。
- 对权威等级映射中的健康行（坏行已由LevelReader隔离并保留issues）按 FlowerId/CurrentLevel：level==MaxLevel -> MaxLevelReached（无需成本，不读满级0金币档）；level>MaxLevel -> LevelOutsideConfiguredMaximum（越界不猜）；1<=level<max且 `costs.TryGetUpgradeCost` 精确命中 -> UpgradableCostResolved携带Cost；否则 CostMissing。保留地图 issues 原顺序；不把费用表中未持有的花补进候选。
- `FlowerUpgradeCostCandidate` 明确仅描述成本查询：UpgradableCostResolved 不代表当前余额够、库存有精华、白名单、可下种、增产正、回本<=3天、金币/精华保留线通过、账本允许或受控发送。未读取金币/精华余额或库存、未实现真实候选筛选/守卫/耐久动作/GameHost。
- 新增3项测试：健康等级+坏行隔离→按ID排序精确成本/满级/越界/缺费用及issues保留；缺地图/坏费用配置/null输入不产候选；Known空地图与全坏地图不视为连接错误且不产候选。Rules完整344项、Game完整63项（仅兼容重跑）共407项通过。

## 本轮新增（goal round 61）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeInventory.cs`：`FlowerUpgradeInventoryReader.Read(syncValue,IEnumerable<long> eliteItemIds)` 返回不可变 `FlowerUpgradeInventoryReport(GoldKnown,Gold?,GoldSourcePath?,GoldError?,BagKnown,BagSourcePath?,BagError?,ItemCounts,UnresolvedItemIds,RequestError?)`。仅读取显式请求的精英道具及金币回退道具11，重复ID去重排序；无效ID(<=0)整体未知 `flower-upgrade-item-id-invalid`。
- 用户容器严格优先 `$usrTot.data` 非null对象，其次 `.usr`，否则 `$usrTot` 自身；疑似容器存在但非对象、$usrTot缺失/非对象整体未知，不回退其它。金币优先选定用户容器自有 `gld` 非null：非负整数（兼容double-backed整值）即成功并记来源；显式存在但负数/小数/字符串/布尔等 `flower-upgrade-gold-invalid`，绝不回退背包。
- 金币 gld 缺失或null才回退背包道具11（已纳入读取）；背包严格按选中用户容器 bag→itemMap，再 usrTot本身 bag→itemMap，第一个非null值须为对象，若坏则 `flower-upgrade-bag-shape-invalid` 或容器不可用，不继续后来的备用源；空对象也是已选权威空背包，不越级。金币无gld且背包无有效11则 GoldKnown=false unresolved，不猜0。
- 精英道具按选中背包的自有字符串键读取；显式0有效；缺键/null/负/小数/字符串/布尔均未知并列入UnresolvedItemIds，不夹逼、不默认0、不会从未选中的背包回退。结构不可用时 BagKnown=false,空 counts/全请求未解；坏值仍保留其它健康道具。报告仅快照读取，不验证新鲜度/账号绑定/真实服务端来源，不与费用/保留线/库存可用性合取。
- 新增14项测试（直接金币+显式零/缺项；gld缺失/null回退11与三种用户容器路径+排序去重；坏直接金币不回退；背包装包优先级/空对象/坏容器不跨源；值类型严格；坏ID与缺坏容器全未知）。Rules完整358项、Game完整63项（仅兼容重跑）共421项通过。未读取真实账号库存，测试仅合成同步输入。

## 本轮新增（goal round 62）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeAffordability.cs`：`FlowerUpgradeAffordabilityProjector.Project(sync,costs)` 自动从费用候选收集去重正精华ID读库存；另有 `Project(costs,inventory)` 纯粹连接。`FlowerUpgradeAffordabilityReport(Evaluated,Error,Candidates,MapIssues)` 保留成本投影的MapIssues；不可用成本投影/空inventory/无效item-id请求整体 Evaluated=false、无候选。
- 对每个成本候选保留 FlowerId/CurrentLevel/CostStatus，并输出状态：非 UpgradableCostResolved 一律 NotPriced（沿用成本原因 CostMissing/MaxLevelReached/越界等，即使库存未知也不混作余额不足）；已定价者金币未知或该精华ID未在所选背包解析为 BalanceUnknown（细因 gold-and-elite/gold/elite-balance-unknown），不猜0。两者已知才比较名义余额与费用：金币不足、精华不足、双不足或 AffordableOnly。数值诊断仅余额/不足原因，不计算扣款后的Projected或回本。
- 明确不是 SpendingGate：不检查模式Guard、保留下限MinGold/MinEssence、每轮/每日次数、日金币上限、冷却/持久账、白名单、可下种、增产/回本；余额/fee恰好相等可为 AffordableOnly，即使默认保留10000/10也足够，仍可能被真正守卫拒绝。未调用真实写入，只消费已有声明权威库存；不验证账号/新鲜度/来源，不把合成输入当线上数据。
- 新增4项测试：覆盖金不足/双不足/可负担/精华不足/缺成本/满级与issues传播；精华单独不足及余额==费用边界仍仅名义；无金币/坏直接金币/无背包/指定精华缺项均BalanceUnknown且非定价候选仍NotPriced；坏成本投影/null库存/无效请求无候选。Rules完整362项、Game完整63项（仅兼容重跑）共425项通过。

## 本轮新增（goal round 63）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeSpendingPrecheck.cs`：`FlowerUpgradeSpendingPrecheck.Evaluate(costs,affordability,rawMode,settings,upgradesThisRun,upgradesToday,goldSpentToday,cooldown?,nowMs)` 纯只读组合 Round60-62投影与既有 SpendingGate。固定 PreflightOnly=true/WritesSupported=false；不调用RecordBusinessRejection等任何变更。
- 预检先验成本投影与可负担报告 Available/Evaluated，之后全局面严格只认 `rawMode=="guard"`（null/空/0/true/大小写/带空格全 `flower-upgrade-guard-disabled` 无候选）；null设置用既有Default，非法设置 `settings-invalid`，负计数/负花费 `input-invalid` 无候选。保留MapIssues。
- 候选映射：NotPriced与BalanceUnknown/NominalAffordabilityFailed保持各自原因，不调用SpendingGate、不混作可消费；AffordableOnly才从成本投影按(FlowerId,CurrentLevel)取精确Cost并传金币/精华余额到既有 EvaluateWithCooldown（含默认金币>=10000、精华>=10保留、轮/日次数、日金币上限溢出/拒绝冷却）。若两个上游报告矛盾缺少Cost/余额则拒绝 `cost-or-balance-reconciliation-failed`，不通过。
- SpendingGate拒绝保持原稳定原因（如 gold-reserve/essence-reserve/per-run-limit/per-day-limit/daily-gold-limit/rejection-cooldown）；允许仅 `SpendingPreconditionsPassOnly` 携ProjectedGold/ProjectedEssence/DailyGoldAfter。仍不检查白名单、可下种、库存增产、双口径回本、完整联合守卫、真实账本、耐久意图/在途锁；通过不写账/不冷却/不发送、不构成实机许可。
- 新增3项测试：默认保留边界恰好通过仅preconditions-pass且缺费用候选仍NotPriced；金币/精华低1、轮/日计数、日金币超1/相等边界、冷却中/过期、自定义门槛放行；全部关闭模式变体/非法设置/负计数/名义不足/余额未知/缺可负担报告均不通过。Rules完整365项、Game完整63项（仅兼容重跑）共428项通过。

## 本轮新增（goal round 64）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeGuardWhitelist.cs`：`FlowerUpgradeGuardWhitelistParser.Parse(string? raw)` 只解析显式原始字符串（不读环境变量）；null/空白为合法空列表（后续全拒）；按逗号split后trim token，只接受ASCII数字且首字符1..9、正long、无符号/小数点/星号/字母，空token（尾逗号/连续逗号）非法。重复ID去重并保留首次顺序，不排序不猜测范围；任何坏token整组IsValid=false/空ID/错误whitelist-invalid，合法空白名单IsValid=true/空ID。
- 严格Long范围而非旧JS安全整数限制，正long.Max合法。`Contains`仅IsValid且精确包含。没有通配符支持；`*`非法全拒。未读取任何进程环境，调用方须显式提供。
- 既有 `FlowerUpgradeSpendingPrecheck.Evaluate` 末尾追加可选 `FlowerUpgradeGuardWhitelist? whitelist=null`，但null/非法对象视为 `flower-upgrade-whitelist-invalid` 整报告不可用（不是开放）。顺序仍先验投影、精确guard模式、设置、非负计数，再验白名单；已有调用未显式传白名单现在fail-closed，需由Parser.Parse得到。
- 合法空白名单：报告Evaluated=true但全部候选 `WhitelistDenied`/`whitelist-empty`，不调用SpendingGate。合法非空：先按候选FlowerId精确匹配，未命中一律 `WhitelistDenied`/`whitelist-miss`（包括本来NotPriced/BalanceUnknown者也不得通过）；命中后才走既有NotPriced/BalanceUnknown/名义不足/SpendingGate拒绝或仅PreconditionsPassOnly。仍固定PreflightOnly=true/WritesSupported=false，不改账/冷却、不发送。
- 测试：新增3项Theory(空白变体) + 1项非法token Theory（11样本）+1项合法trim/dedupe/精确成员与候选miss集成；既有预检测试全部改为显式白名单。Rules完整380项、Game完整63项（仅兼容重跑）共443项通过。仍不检查可下种/单步增产/回本、白名单外的其他完整守卫/持久账/在途锁，无GameHost/实机。

## 本轮新增（goal round 65）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeProductionConfig.cs`：`FlowerUpgradeProductionConfigReader.Load(raw)` 用现有解码器读取同一 `c_flowerLvl` 与 `c_flower`；`Create(levelRows,flowerRows)` 先复用 `FlowerUpgradeCostConfigReader.Create` 全部结构与费用校验，失败原样传播；合法后再投影所有 fLvl详情的生产量/频率/周期与花基础金币。
- `FlowerProductionLevel(FlowerId,Level,CropGets,FrequencyCount,CycleSeconds)`：cropGets/frequencys/cd必须均存在正整数值（double-backed整值接受），否则整配置 `flower-production-config-metric-invalid` 空结果；包括满级行因为计算到顶前一级的next指标需要。旧无fLvl基础行不当作逐级生产。`TryGetLevel` 只对Available且精确正ID/1..max命中返回，否则null/false。
- `BaseGoldByFlower`/`TryGetBaseGold`：c_flower每行id须非零整数，仅id=-1元数据跳过（不要求其gld）；其余正id必须唯一且gld正整数，否则 `flower-production-config-gold-invalid`/`flower-production-config-flower-id-invalid`整配置拒绝。不取c_flower其他大量字段、不读c_flowerLvlCfg回退；缺表/解码异常稳定 fail-closed。为后续增产/回本公式提供严格输入，本Reader本身不计算收益、回本期或支出。
- 新增19项测试：合法生产三档/满级/未知花与基础金映射/meta隔离；坏缺失/零负/小数/字符串生产量整拒；坏缺失/非正/非整/字符串/重复花gold/坏id整拒；费用结构失败传播及缺表。Rules完整399项、Game完整63项（仅兼容重跑）共462项通过。
- 系统外临时探针实际调用新Reader读取旧仓库17份历史解码g-data：17/17 Available，均MaxLevel20、5700条逐级生产行、285个生产花；基础金币映射随版本为497..730条（非生产花也可有基础金）。历史样本：花23001 lvl1 cropGets2/frequencys1/cd55、lvl20 5/5/32，基础gld18；花23319 lvl19 4/5/875。仅历史配置证据，不说明线上现行值、收益或到账。

## 本轮新增（goal round 66）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradePaybackGuard.cs`：`FlowerUpgradePaybackGuard.Evaluate(production,costs,flowerId,currentLevel,settings?)` 纯公式守卫。先验设置 IsValid（默认沿用Default720滴/0.45售价/3天）、生产配置Available、费用配置Available且MaxLevel一致、精确当级费用与current/next生产行、正基础gld；失败分别 settings-invalid/production-config-unavailable/cost-unavailable/production-level-missing/base-gold-missing，无任何写入或状态修改。
- 增产规则：perDropNet=cropGets×frequencys−1，必须next严格大于current，否则 `flower-upgrade-no-yield-increment`（仅提速、加seed/left等不算；本规则也不读这些字段）。卖价=decimal.Ceiling(baseGold×settings.SellPriceRate)，使用c_flower基础gld与设置中的整数金价；不把精华计入名义回本、不估算精华掉率。
- 回本公式严格忠实旧口径：单地块日净花=86400×(cropGets×frequencys−1)/(cd×frequencys)，比较next−current；720滴口径日净花=waterDropsPerDay×(nextPerDrop−currentPerDrop)。两者增益必须>0且卖价>0，否则 `flower-upgrade-payback-unavailable`。回本期=当前需付gldCost/(日净花增量×卖价)，两种口径都必须 <= MaxPaybackDays，否则 `flower-upgrade-payback-too-slow`；通过仅 `flower-upgrade-payback-preconditions-pass`。
- 精确性：内部使用 BigInteger 有理数交叉相乘，卖价为整数，避免浮点/循环小数在边界误放行；报告的净花增益/回本天数为decimal近似诊断，判定的等号边界仍精确。溢出/不可转换 fail-closed `flower-upgrade-payback-metric-overflow`。示例边界：720增量、售价50、MaxDays3时gldCost108000恰通过，108001双口径即拒绝；配置卖价不是固定常量而按设置计算。
- 明确未实现/未结合：库存够不够种子与当前是否种着、解锁/可下种、完整Guard合取、名义/实际余额、白名单/冷却/轮日额度/持久账/在途锁、动作参数/发送/回执/GameHost/实机。用户可另用本轮输出作为更多前置，但当前SpendingPrecheck并未自动调用此PaybackGuard。
- 新增4项测试：标准花两口径与诊断；精确边界108000通过/108001慢；next每滴不升与单地块增益为负，缺设置/费用/层/基础金不产出通过。Rules完整403项、Game完整63项（仅兼容重跑）共466项通过；全为合成配置，未实机。

## 本轮新增（goal round 67）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradePlantingGuard.cs`：`FlowerUpgradePlantingGuard.Evaluate(sync,flowerId,currentLevel)` 返回 `FlowerUpgradePlantingGuardReport(Passed,Reason,StockKnown,StockCount?,EnoughStock,PlantedKnown,Planted)`。正花ID/正等级否则 input-invalid。库存只读复用严格 `FlowerUpgradeInventoryReader.Read(sync,[flowerId])` 的所选背包自有键；显式正数才够，0不足，缺失/坏背包/坏值未知（不把缺项猜0）。
- 1级：严格旧规则要求该花种子库存>=1，即使土地已知种着仍拒绝；缺/坏库存 `stock-unknown`，有值0 `stock-insufficient`。更高级：库存>=1即通过，不再依赖土地状态；库存不足或未知时读取已种植状态，只有明确已知种着该花才通过，否则库存不足拒绝；无法判定种植状态 `flower-upgrade-planted-state-unknown`，不假装未种。通过仅 `flower-upgrade-planting-stock-preconditions-pass`。
- 土地只读规范 `$usrLandTot.usrLand.landMap`；缺失/坏容器/坏行类型=>状态未知。各土地行 state 缺失/null或0视为空；正整 state 活跃，按 `flowerId→flwId→iid` 首个非null别名取正ID；活跃行缺/坏正ID（含0、小数、字符串）、负/非整 state、非对象坏行整体未知，不跳过已坏活跃行。状态>1接受，别名优先级不混合；空 landMap 为已知未种。库存充足时保留诊断即使土地坏也不影响通过。
- 明确边界：只判种子库存和已种植，不扣库存、不改变种植、不计算增产/回本、不看金币/精华/白名单/冷却/日账；尚未接入 FlowerUpgradeSpendingPrecheck/PaybackGuard，仍非完整守卫或写许可。未读取真实账号土地，所有测试为合成同步。
- 新增10项测试（1级显式正/0/缺/坏包且已种植仍拒；2/3级库存或已种植择一、库存充足忽略坏土地、已知其他花/空地图拒绝、缺土地未知；7类活跃坏行全未知；空state忽略/alias后备及优先级/负等级ID）。Rules完整413项、Game完整63项（仅兼容重跑）共476项通过。

## 本轮新增（goal round 68）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeGuardPreconditions.cs`：`Evaluate(sync,levels,costConfig,productionConfig,rawMode,settings,whitelist,upgradesThisRun,upgradesToday,goldSpentToday,cooldown?,now)` 组合已实现纯守卫。先投影成本/名义余额/部分SpendingGate；任一总体不可用即 Evaluated=false/Error、空候选；否则返回全部成本候选及最终 Passed/Reason/SpendingStatus/可选Planting/Payback诊断。固定 PreflightOnly=true、WritesSupported=false。
- 合取：先要求 SpendingPrecheck结果 SpendingPreconditionsPassOnly（已含白名单命中、精确guard模式/有效设置/非负计数、名义可负担、保留下限/轮日额度/日金上限/可选冷却）。未到该状态保留其原Reason/状态，不运行后续组件不通过。到达后对同一花/等级运行 PlantingGuard（1级种子正库存；高级正种子或规范土地明确在种）和 PaybackGuard（逐级生产与基础金配置、next每滴净增、精确双口径<=MaxPaybackDays）。两者皆Passed才 Passed=true Reason=flower-upgrade-preconditions-pass；否则按 planting先于payback 的原失败原因，两个诊断均保留供审计。
- 明确所有测试的Passed仅意味着：调用方提供的权威快照/配置/设置/账计数通过当前实现的前置。它不验证快照新鲜度/真实服务端来源/账号绑定，不生成候选排序、不选择首个、不消耗计数/冷却，不建立耐久pending/dispatched或防重、不构造/发送 `gs.cultivate.upgrade {flowerId}`，也不确认回执。仍未接 Game/Host/实机；真实验证前保持默认关闭。
- 新增3项测试：全通过只读报告与诊断；白名单miss/关闭模式/保留不足/余额未知均阻断且不到后续组件；spending通过后缺种子未知、次级无增产、缺坏生产配置分别由对应组件拒绝，组件诊断保留。Rules完整416项、Game完整63项（仅兼容重跑）共479项通过。

## 本轮新增（goal round 69）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeGuardSelector.cs`：`FlowerUpgradeGuardSelector.Select(report?)` 仅消费 `FlowerUpgradeGuardPreconditions` 报告，返回 `FlowerUpgradeGuardSelection(Selected,Reason,Candidate?,PassedFlowerIdsInOrder,RejectedFlowerIdsInOrder)`；常量 ReadOnlySelection=true、DispatcherInvoked=false。
- report null/未Evaluated → 不选且保留原Error（缺省 preconditions-unavailable）。已评估报告先验每个候选正ID/正等级/花ID唯一；声明 Passed=true 的候选必须同时 SpendingStatus=SpendingPreconditionsPassOnly、Planting.Passed=true、Payback.Passed=true，否则整报告 inconsistent 不选；重复/坏ID整报告 invalid 不选，不信任单独布尔。
- 排序按当前等级升序再花ID升序（旧候选 lvl asc→flowerId asc）；全部满足的候选按这个确定顺序列出，至多 Selected=true 取第一个。若多个都满足只返回首候选并保留余下全部通过ID；若没有满足返回 Selected=false/NoCandidateReason、Candidate=null、保留已拒绝花ID。未通过候选不会因排序先而被选中；报告生成仍已评估全部候选，无早停副作用。
- 明确边界：只是从已满足前置的候选做确定性只读选择，不构造 `gs.cultivate.upgrade` 参数/协议、不创建pending/dispatched任务、不写日/轮计数或冷却、不预留预算、不防并发/重入或在途、不发送或确认回执；无 Game/Host/实机。通过 Selected=true 仍不是写许可。
- 新增3项测试：多通过候选等级优先/同级花ID优先且只选一个；全拒/空报告/未评估不选；重复ID、Planting或Payback假Passed、SpendingStatus非通过、非正候选ID等不一致或坏报告全不选。Rules完整419项、Game完整63项（仅兼容重跑）共482项通过。

## 本轮新增（goal round 70）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeEvidence.cs`：`FlowerUpgradeEvidenceEvaluator.Evaluate(beforeLevel,afterLevel,beforeGold?,afterGold?,beforeEssence?,afterEssence?,cost?)` 返回 `FlowerUpgradeEvidence(Confirmed,Kind,Reason,LevelDelta,GoldDelta?,EssenceDelta?,GoldDeductionMeetsCost,EssenceDeductionMeetsCost)`。纯数值比较，无时钟/账号/权威标签/请求/action关联或持久化。
- 输入防护：前后等级必须>0，cost非null且FlowerId>0/CurrentLevel>=1/GoldCost>0/EliteItemId>0/EliteCost>0，否则 Unavailable/evidence-input-invalid，不确认。金币差/精华差仅在前后余额都显式非负已知时计算 before-after；任一未知/null/负值则该差为null且不算扣减达标，不按0修补。
- 等级优先确认：LevelDelta>0 才 Confirmed/ConfirmedLevelIncrease/reason level-increased；即使余额未知也成立，仅证明数值等级上升，不验证权威/来源。LevelDelta<0 为 LevelRegressed 永不确认，大额扣减只是诊断。LevelDelta==0：金币差>=GoldCost 或精华差>=EliteCost（相等也算）则 DeductionsWithoutLevelIncrease，明确不确认（无法排除其它消耗，即便扣减超费用）；否则 NotObserved。
- 明确限制：没有多快照/等级/余额的服务器权威性验证、经验证Action关联、在途/per-action比较、重复观察处理或耐久账；扣除旁证不会转成确认或更新冷却/计数；无发送/回执接线/GameHost/实机。
- 新增4项测试：等级+1/+2确认含余额未知；仅金币/仅精华/更大无关扣减均 collateral；不足/未知/负余额不确认；等级回退与坏输入不确认。Rules完整423项、Game完整63项（仅兼容重跑）共486项通过。

## 本轮新增（goal round 71）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeAttemptRules.cs`：不可变 `FlowerUpgradeAttempt(AttemptId,FlowerId,FromLevel,Cost,Phase,DispatchedAtUnixMs?)` 与 `FlowerUpgradeAttemptPhase` Pending/Dispatched/Uncertain/Confirmed/BusinessRejected；`Create`严格正尝试ID/花ID/起始等级、正费用行且花ID/CurrentLevel一致，否则 invalid 不产状态。
- 单次派发：只有 Pending 且显式正派发时间能 MarkDispatched 一次，记录派发时间并返回新状态，原Pending不变；Dispatched/Uncertain/Confirmed/BusinessRejected再次派发拒绝原状态。MarkOutcomeUnknown只允许 Dispatched→Uncertain（重复Unknown拒绝）；RecordBusinessRejection只允许已明确 Dispatched→BusinessRejected（Uncertain不当作明确拒绝、已终态拒绝）。
- 确认规则：仅 Dispatched 或 Uncertain 可观察；只有 `FlowerUpgradeEvidence { Confirmed:true, Kind:ConfirmedLevelIncrease }` 同时成立才转 Confirmed。扣费旁证/未变化/伪造Confirmed但Kind非等级上升等均返回 accepted观察但状态引用不变，保持原在途相位，不重派发、不清空不确定。Pending不能直接确认，Confirmed/BusinessRejected终态拒绝后续观察/拒绝/派发。
- 明确边界：纯内存转换，不负责真正落盘、启动恢复、并发/多个尝试互斥、每轮/日计数或冷却写账；注释明确“先持久再发送”由调用方保证，但本模块没有任何I/O/发送器/时钟读取/服务端响应来源。不能据此声称已在引擎中防重发或已接耐久行动。无Game/Host/实机。
- 新增4项测试：创建输入/身份一致；单次派发/不确定/终态不能再次派发；只有等级上升确认且观察不确认保持Dispatched或Uncertain、伪造证据不确认；BusinessRejected只从Dispatched且终态封闭。Rules完整427项、Game完整63项（仅兼容重跑）共490项通过。

## 本轮新增（goal round 72）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeGuardLedgerRules.cs`：不可变 `FlowerUpgradeGuardLedgerState(DayKey,AttemptsToday,GoldSpentToday,Pending?)`、`FlowerUpgradeLedgerPending(FlowerId,Level,GoldCost,EliteItemId,EliteCost,Phase)` 与 Pending/InFlight/Confirmed/Failed/Unknown；所有转换返回 Accepted/Reason/State（拒绝保留原引用），不修改输入。
- `ReadDay(state?,now,tz)`：显式时区本地日，空账建立今日零计数；同本地日原样；跨本地日清空 attempts/gold/pending（包括此前在途阻断）返回day-rolled。坏时钟/坏计数拒绝；同instant在UTC与UTC+8可分别同日/跨日，不依赖机器时区。
- `Prepare(state,now,tz,cost)` 先读日，再验费用行正ID/等级/费用；若今日已有任何 Pending/InFlight/Failed/Unknown（仅Confirmed不算）`pending-blocks` 拒绝；否则 checked attempts+1、GoldSpent+GoldCost 并写Pending；int/long溢出拒绝。即预留发生在派发前（调用方必须先保存状态再调用派发，但本模块不做I/O/原子性保证）。
- `MarkInFlight` 仅Pending→InFlight；`Settle(outcome)` 仅InFlight可→Confirmed/Failed/Unknown；不能Pending直接结算、不能终态再结算。`IsBlocked` 仅当同显式时区本地日且Pending相位非Confirmed。Confirmed保留当日计数/费用并允许后续Prepare累计（新Pending替换）；Failed/Unknown继续阻断至跨日。未执行成功证据验证或冷却落账。
- 明确未实现：任何 JSON/SQLite/文件或引擎动作账本序列化、原子写前派发、崩溃恢复/重启读回、跨进程互斥、真实计时自动触发；没有动作/协议发送/回执来源，不能声称已自动防重发或已接Game/Host。
- 新增4项测试：先预留一次与原状态不变/只能一次InFlight；Pending与Failed/Unknown阻断且不改计数；Confirmed解除并可二次累计；UTC+8跨日清零/UTC同日仍阻断、坏状态/时钟/费用/溢出拒绝。Rules完整431项、Game完整63项（仅兼容重跑）共494项通过。

## 本轮新增（goal round 73）

- 新增 `Rules/FlowerUpgrade/FlowerUpgradeGuardLedgerCodec.cs`：`Serialize(state)` 输出version1固定JSON（dayKey、attemptsToday、goldSpentToday、pending null或含flowerId/level/goldCost/eliteItemId/eliteCost/phase的精确6字段）；`TryDeserialize(json,out state,out error)` 严格读取。仅纯内存字符串，不创建文件/数据库/路径，不写盘或重启加载。
- 复用并公开 `FlowerUpgradeGuardLedgerRules.IsValidState`：日期yyyy-MM-dd合法、非负计数、pending可空或正花ID/等级/金币费用/精华ID/精华费用与枚举5相位；序列化坏状态抛ArgumentException不输出。相位文本精确pending/inFlight/confirmed/failed/unknown。
- 反序列化严格：root精确5字段且version1整数；dayKey合法日期；attempts整数gold整数；pending null或对象精确6字段，正数值且phase已知，未知/额外字段/缺字段/错误类型/负计数/小数/坏日期全部统一json-invalid；空字符串empty，版本不符version-invalid，输出null/error不产部分状态。JSON往返相等且可继续 InFlight/Confirmed 纯转换。
- 边界：只是可持久化编码基础，仍未接文件/数据库/引擎存储，未实现原子替换/fsync/锁/损坏恢复策略、不自动写前派发、不实际发送或证明重启不重发；无Game/Host/实机。
- 新增14项测试：空pending/五种pending相位roundtrip与编码稳定、反序列化后继续转换；空/坏版本/非法可序列化state拒绝；12种坏JSON（非JSON、null、额外/缺根字段、坏日期、负计数、小数、未知相位、0费用、0等级、额外pending、缺pending字段）全拒绝。Rules完整445项、Game完整63项（仅兼容重跑）共508项通过。

## 本轮新增（goal round 74）

- 新增 `Game/FlowerUpgrade/FlowerUpgradeGuardLedgerFileStore.cs`：必须显式非空文件路径（Path.GetFullPath，无隐式默认路径）；`Read()` 返回 `FlowerUpgradeLedgerFileStatus Missing/Valid/Invalid` 与 State/Error。不存在为Missing/null/null；存在读UTF8文本后只用strict Codec，坏JSON/读取IO错误为Invalid/State null，不删除/修复原文件。
- `Write(state)` 在锁外先codec.Serialize验证并生成字符串，坏状态直接ArgumentException且不创建目录/临时文件；随后建父目录、写同目录唯一隐藏临时文件（UTF8无BOM），再 `File.Move(temp,target,overwrite:true)` 覆盖，finally清理遗留临时文件。仅同实例lock串行化方法；不同实例/进程不互斥，未fsync/写穿磁盘，因此是原子替换式文件写法，不保证断电后耐久或跨进程一致。
- 新增3项Game测试用真实临时目录（finally清理）：Missing与空状态区分、写入嵌套目录往返相等且无临时文件；空/日账Prepare及InFlight通过新store实例读回保持、阻断与Confirmed更新可覆盖；预置坏文件Read为Invalid且不修改，坏state写入抛ArgumentException不触碰原文件/不建目录，有效state可显式覆盖恢复。未连接引擎SQLite/持久化动作、不启动后台写入或自动派发。
- 边界与未实现：只是纯日账的显式JSON文件存储，未接Game/Host策略或选择器，重启未自动Read恢复/对账、无跨进程锁/fsync/损坏自动修复、失败/在途对外响应未接、无动作参数/发送/回执来源/实机。游戏测试由63增至66（+3），Rules仍445，共511项通过。

## 本轮新增（goal round 75）

- 新增 `Game/FlowerUpgrade/FlowerUpgradeGuardLedgerCoordinator.cs`：显式文件存储上的协调器，`Read` 只读日切投影，`Reserve` 调用严格规则 Prepare 并在接受时先把新日账写入文件，`MarkInFlight`/`Settle` 先读文件并按显式时区日切，再从纯状态转移落盘。每次操作仅协调器实例内互斥；无守护线程、自动恢复轮询或发送器。
- 实际 I/O 异常时返回 `Accepted=false, reason=flower-upgrade-ledger-write-failed, State=null`，不把未确认落盘的候选当耐久结果。损坏文件返回解析错误且不覆盖；缺失文件 Read 保持缺失，只有 Reserve 成功才写盘。无效/缺文件上的生命周期操作拒绝。
- 真实临时目录新增 3 项 Game 测试：跨四个协调器实例读回 Pending→InFlight→Unknown 的阻断，次日新预留后 InFlight 与 Confirmed；损坏文件 Read/Reserve/MarkInFlight/Settle 全部失败且原字节保留；目标路径为目录致写入失败返回 write-failed/State=null 且无临时文件残留。Game 69 项通过（+3）；未改 Rules，沿用上轮 Rules 445 项通过，合计 514 项通过。
- 仍仅显式文件上的操作编排；未接引擎数据库/先持久后真实发送、fsync、跨进程锁、独立版本比较、未知写结果回查、自动重启修复或人工恢复接口，无真实动作/回执；不得宣称已自动防重发或实机可用。

## 本轮新增（goal round 76）

- `FlowerUpgradeGuardLedgerFileStore` 新增显式 `TryAcquireExclusiveLease(out error)` 与一次性 `FlowerUpgradeLedgerFileLease`：创建父目录并独占打开同路径 `.lock` 兄弟文件（`FileShare.None`, `DeleteOnClose`），释放或进程退出时 OS 回收；不等待、不抢过期租约、不把锁文件当账本。IO 争用/路径错误为 `lock-busy`，无权限为 `lock-unavailable`，均返回 null 非抛异常。
- `FlowerUpgradeGuardLedgerCoordinator` 的 Reserve/MarkInFlight/Settle 在实例门内先取得租约，全程覆盖读取、日切/纯转移和文件替换写，结束释放。拿不到租约返回 `Accepted=false, State=null`，不读/不写目标账本。`Read` 不取得写租约，仍可看到原子替换前或后的完整文件；直接调用 store.Write 不自动持租约，只有通过协调器变更是受锁保护的。
- 真实临时目录新增 2 项 Game 测试：同 store 第二租约及另一 store 的协调器均 lock-busy、不产生账本，释放后 `.lock` 消失且新协调器预留成功；24 个各自新 store/协调器经共同起跑事件并发预留，恰 1 个 Accepted，其余仅为 lock-busy 或 pending-blocks（前者无 State，后者保留尝试1/未持久新账），磁盘最终严格 Valid、attempts=1/gold=80/Pending。测试为本机同进程多句柄争用，未单独跑多进程。
- Game 完整 71 项通过（69+2）；本轮未改 Rules（沿用上轮 445 项完整通过记录），合计 516 项已有通过证据。仍仅显式本机文件协调：有可选 OS 文件租约，但未经过多进程/网络文件系统验证，无 fsync、引擎 SQLite 写入/恢复接线、先持久后真实发送、自动清残留临时/锁恢复、未知写结果回查或人工恢复流程，无真实派发/实机；不能宣称完整防重发。

## 本轮新增（goal round 77）

- 新增 `Game/FlowerUpgrade/FlowerUpgradeGuardGameContracts.cs`：仅声明引擎观察状态面 `Source=my-garden-world`、StateSchema `mygarden.flower-upgrade.guard` v1、Normalizer v1、SyncPath 与协议/内容类型；没有声明可执行 ActionType 或生产策略。
- 新增 `FlowerUpgradeGuardGameState.cs`：`FlowerUpgradeGuardSyncProjection` 仅含一份规范紧凑 JSON 字符串；mapper 将 JSON 根对象编码为单字段 GameState，并严格反向解码；`FlowerUpgradeGuardGameSchema` 实现 IGameStateSchema，只接受单 sync 字段/正确 schema/可重解析且与原字符串完全相等的规范 JSON，拒绝额外字段、非对象、非规范空格、重复/嵌套重复属性、错误值类型；TryValidateValue/TryApplyDelta 全部只读拒绝。此处不判断 sync 中游戏字段是否有效、不补值、不判断花/成本/余额资格。
- 新增 `FlowerUpgradeGuardObservationNormalizer.cs`：实现 IObservationNormalizer，只接受匹配来源/协议与 application/json；解析根必须是 JSON 对象且任何嵌套对象不得重复属性，随后规范化为紧凑文本并产出整快照观察。错误抛出 NormalizationException，缺省协议版本接受；无账号、凭据、时钟、网络、文件或发送行为。
- 新增3项Game测试：结构值及非ASCII规范化后可逆/整快照schema有效（非ASCII当前由System.Text.Json转成定长转义），数组/标量根拒绝；手动构造的非规范空格、缺值、额外字段、Integer sync、数组文本、重复键均被schema拒绝且delta/单值更新拒绝；normalizer接受空白JSON并规范化，拒绝错source/version/content-type、根/嵌套/数组内重复键、坏JSON、数组与null根。本轮Game完整74项通过（71+3），Rules未改沿用上轮445项完整通过记录，共518项已有通过证据。
- 限制：仅引擎 IGameStateSchema/IObservationNormalizer 两个接口的独立适配类与合成单元测试，尚未在 Host DI 注册，无 IStrategy/IPreconditionEvaluator/IActionVerifier、无动作类型/发送器/账本接线/真实验证；规范化仅是完整快照传输投影，不等于权威或可执行资格。

## 本轮新增（goal round 78）

- `FlowerUpgradeGuardGameContracts` 新增 ArgumentContract `mygarden.flower-upgrade.guard.arguments` v1 与 PreconditionContract `mygarden.flower-upgrade.guard.preconditions` v1；仍不声明 ActionType、ExpectedEffects 或派发契约。
- 新增 `FlowerUpgradeGuardPreconditionEvaluator : IPreconditionEvaluator`、`FlowerUpgradeGuardEngineInputs`（由调用方给严格关卡/成本/生产快照与 rawMode/settings/whitelist）、`FlowerUpgradeGuardRuntimeState` 与只读 `IFlowerUpgradeGuardStateSource`。`Evaluate` 只针对唯一的正 `flowerId` 参数执行，不枚举/选择其它候选。
- 评估顺序：精确参数合同/正 ID；rawMode 仅精确 `"guard"`（其余包含 legacy/大小写/空白为 Unsatisfied `FlowerUpgradeGuardPolicyDisabled`）；再验一致投影、合法白名单、可读时钟、只读运行状态。运行状态必须带有效 ledger，且 ledger 日期等于显式时区的当前本地日、attemptsToday/goldSpent 与 ledger 完全一致、run计数不超今日计数、冷却时刻非负；不自动日切或修复。当前日非 Confirmed pending 一律 Unsatisfied `FlowerUpgradeGuardLedgerPendingBlocks`，不调用规则写动作。
- 规则报告不可评估、投影/参数/状态/时钟/白名单/状态源失败一律 Unknown 或参数 Unsatisfied；已评估报告找不到请求花为 Unsatisfied CandidateUnavailable；候选通过才 `Satisfied / FlowerUpgradeGuardPreconditionsPass`，失败为 Unsatisfied GuardRejected 并保留候选原因。只读、无副作用；不预留耐久尝试，不提供发送授权。
- 新增3项合成 Game 测试（真实引擎契约对象与状态投影，无真实网络/文件）：通过+严格参数合同/正ID；状态源异常/空/无效ledger/非guard计数/坏冷却/过期日/不一致计数 fail closed，Pending与InFlight同日阻断；坏投影、坏白名单、零时钟、非guard模式、未知花逐一拒绝。完整 Game 77项通过（74+3），Rules 未改沿用上轮445项，共522项已有通过证据。
- 限制：Evaluation仅接口适配类，尚未 Host DI 注册；没有 IStrategy、动作/预期效果、命令执行器、IActionVerifier、持久状态源实现接线、Host SQLite 测试或发送器。真实来源/账本一致性由调用方契约承担，本类不能证明传入状态真实。

## 本轮新增（goal round 79）

- Contracts 增内部 `UpgradeAction = mygarden.flower.upgrade`、EffectContract `mygarden.flower-upgrade.guard.effects` v1、VerifierPolicy `mygarden.flower-upgrade.guard.verifier` v1 与 EffectKind `mygarden.flower.upgrade.level-evidence`。这是引擎内部名，不声明实际 `gs.cultivate.upgrade` 路由/传输适配器或请求可执行。
- 新增 `FlowerUpgradeGuardGameValues`：参数精确合同和唯一正 `flowerId`；ExpectedEffects 精确一个 level-evidence，DomainObject 恰含五个互异正整字段 flowerId/beforeLevel/goldCost/eliteItemId/eliteCost（拒绝重复字段而不抛异常）。Cost 字段来自未来提案的成本投影，不是已发生扣款证据。
- 新增 `FlowerUpgradeGuardActionCatalog : IActionCatalog`：仅内部UpgradeAction，VerificationTimeout 60秒；参数/预期效果任一错误合同、类型、额外/重复字段、零负均拒绝并给原因；未知动作拒绝。没有注册参数编解码器或协议实现。
- 新增 `FlowerUpgradeGuardVerifier : IActionVerifier`：DeclareAffectedPaths 仅 SyncPath；IsRelevant 认同ActionId或本schema FullSnapshot或SyncPath AbsoluteSet。Evaluate 先严验动作/参数/效果形状、同花绑定、beforeLevel可表示，再从基线规范状态严格读取花地图：MapKnown/无Issues且目标花恰一条才可用，基线等级必须等于预期；基线不可用/矛盾均 Indeterminate。构造的FlowerUpgradeCostRow仅供纯等级证据规则校验成本形状，不使用余额或扣费来确认。
- 已验证 Semantics：只有 ActionId 与动作一致、ObservationProcessingStatus Applied/AppliedNoChange 的整快照，且严格地图中目标花等级严格上升，才 Confirmed / ExpectedStateObserved / ProvenByAuthoritativeLink / AuthoritativeSuccess proof携该观察ID；同目标在多花地图中可确认。未关联但当前投影显示更高只 NeedMoreEvidence（截止后 Indeterminate）且 Causality=Unproven；等级不变/回退、隔离观察、未知schema不确认。无其他副作用。
- 新增3项合成Game测试（真实引擎契约对象/动作/观察/投影，无网络/文件/真实发送），完整Game 80项通过（77+3）；Rules未改沿用上轮445项完整通过记录，共525项已有通过证据。
- 限制：无 IStrategy/候选枚举、无命令执行器或适配器接线、无 Host DI 注册、无真实协议请求或状态源持久实现。验证只证明引擎提供的已关联规范快照目标等级严格上升；不能证明真实服务器到账、扣款原因、费用/余额正确、实际网络回包或防重发，更未实机。

## 本轮新增（goal round 80）

- 新增 Game `FlowerUpgradeGuardFileStateSource`（只读 `IFlowerUpgradeGuardStateSource`）通过注入的显式时钟/时区调用 `FlowerUpgradeGuardLedgerCoordinator.Read`，接受时把投影的 AttemptsToday/GoldSpentToday 与本轮计数、冷却组成引擎运行态。文件缺失投影是当前日空账；协调器拒绝（损坏/IO等）直接返回 null 让前置 Unknown，不创建文件、不预留、不结算、不写/修复账本。
- 新增 `IFlowerUpgradeGuardRunEvidenceSource` 由未来运行监督者提供 `ReadUpgradesThisRun` 与 `ReadCooldown`。本轮计数与冷却不由此适配器持久化/推断/重置；null冷却按当前无阻断冷却契约解释，持久拒绝冷却未实现，调用方不得在未知时用 null 冒充已知无冷却。
- 真实临时目录与引擎接口新增3项测试：缺失文件空日账 Satisfied 且不建文件；现存 Pending 经新源/新评估器返回 Unsatisfied LedgerPendingBlocks，且未合法推进时不能 Settle；Reserve→MarkInFlight→Settle Confirmed 的耐久 attempts=1/gold=80 经 Multi(2/日) 设置 Satisfied，调用方给冷却使 GuardRejected detail=flower-upgrade-rejection-cooldown，不一致 run=2 为 Unknown Invalid。损坏文件经源 Unknown RuntimeStateInvalid；跨本地日后只读得到清零投影而不改原文件、随后显式 Reserve 才写新日；非零run在日切时仍会被不一致校验拒绝。
- 完整 Game 83项通过（80+3），Rules未改沿用上轮445项完整通过记录，共528项已有通过证据。
- 限制：已把真实显式文件账本读数接到引擎前置，但仍无 IStrategy/候选提案、无通用命令执行器/动作调度、无 Host DI 注册或真实 SQLite/协议适配、无发送/回包/验证接线；没有持久冷却/业务拒绝分类器/轮边界监督器或自动日切写盘。前置通过仍非发送许可，未实机。

## 本轮新增（goal round 81）

- 新增 Game `FlowerUpgradeGuardCooldownFileStore`：必须显式非空路径；Read Missing/Valid/Invalid；version1 仅允许 `version=1` 与 `blockedUntilUnixMs`（正整或 null），拒绝重复/额外/错类型/错版本/坏JSON/坏UTF8，序列化无效冷却前先抛且不建目录/文件。写同目录唯一临时文件UTF8无BOM、`File.Move(overwrite:true)`，finally清理临时文件；无fsync/跨进程实测/自动损坏修复。
- 显式 `RecordBusinessRejection(now, configuredMs)`：仅当 now>0 且 configuredMs>=0，取同路径 `.lock` 独占文件租约，读缺失为已知无冷却、损坏直接拒绝不改文件；已有正冷却与纯规则新值取较大（含 now+ms 饱和）。配置0/已知无需变更不写且unchanged；参数坏拒绝不触碰。`RecordAuthoritativeSuccess` 仅明确清除阳性冷却，不推断、不自动调用、不重试发送。锁争用/无权限/写失败返回 Accepted=false 且 State=无（具体原因），不假成功；只由该存储显式变更持租约，直接Write不自动持租约。
- `AsReader()` 产出 `IFlowerUpgradeGuardCooldownReader`：缺失为 `FlowerUpgradeRejectionCooldown.Empty`，有效返回持久冷却；Invalid/IO错误抛异常，不作空冷却回退。可注入上一轮 `IFlowerUpgradeGuardRunEvidenceSource`，真实文件冷却值进入引擎前置；这补了持久冷却读取，但轮次数仍由调用方提供。
- 新增4项真实临时目录测试：新实例读回、单调最大值、0ms/重复清除 unchanged、显式权威成功清空；损坏 JSON无效读写不覆盖且无效 Write 不建目录，非法参数无文件；外部持OS lock时记录 lock-busy不创建账本，释放成功；持久账本 Confirmed 后文件缺失冷却仍 Satisfied，真实 Record 写入使新 store/源令引擎前置 Unsatisfied detail=flower-upgrade-rejection-cooldown，新实例 RecordAuthoritativeSuccess 后恢复 Satisfied。完整Game87项通过（83+4），Rules未改沿用上轮445项完整通过，共532项已有通过证据。
- 限制：冷却文件与日账是分开的文件，无跨文件原子事务；保存成功不等于已发送或业务拒绝分类正确。仍无业务拒绝分类器/真实回包接线/自动记录或清除、无持久 run-boundary 计数、无 IStrategy/候选提案/调度执行/Host DI注册/真实传输或回包/实机。未验证多进程或网络FS，不保证断电耐久或自动防重发。

## 本轮新增（goal round 82）

- 新增 Host `FlowerUpgradeGuardHostComposition.cs`：`FlowerUpgradeGuardHostAdapterConfiguration(Inputs, StateSource, Clock, TimeZone)` 与 `IServiceCollection.AddMyGardenWorldFlowerUpgradeGuardAdapters`。仅用于显式选择该适配器集合；不自动挂到现有任何 HostBuilder/`Build...Host` 工厂。
- 注册：configuration 单例、IGameStateSchema→FlowerUpgradeGuardGameSchema、IObservationNormalizer→ObservationNormalizer、IActionCatalog→ActionCatalog、IPreconditionEvaluator→使用配置依赖新建PreconditionEvaluator（容器单例工厂）、IActionVerifier→FlowerUpgradeGuardVerifier。校验 services/config/Inputs/StateSource/Clock/TimeZone 非null，bad call 不先污染集合。
- 刻意不注册：IStrategy、动作/provider提案、命令执行器、传输适配器、账本或冷却写操作、业务拒绝分类器、后台HostedService、计时器/调度器；没有 `Build...Host` 或运行。因此这是显式可选评估组件装配，不是可实际执行花升级的完整游戏宿主。
- 新增2项 DI/Game 测试（一个 Fact 内多场景）：独立ServiceCollection注册后返回同集合；解析到各确切实现、前置为单例；IStrategy解析为空；未配置模式的真实前置Evaluate在空投影上明确PolicyDisabled；目录校验真实参数成功；normalizer规范化空JSON投影。null services/config及各必需依赖抛ArgumentNullException且集合保持空。测试仅DI容器与合成契约，不启动真实Runtime/DB/网络。
- Game完整89项通过（87+2），Rules未改沿用上轮445项完整通过记录，共534项已有通过证据。
- 限制：注册是适配器集合的局部容器契约测试，未接入既有游戏Host工厂、统一多玩法宿主或引擎运行循环；与其它单玩法共宿/多schema解析冲突未解决也未验证。无策略/动作提案/执行/Host SQLite生命周期/真实协议回包/实机；通过前置或验证器不等于可发送。

## 本轮新增（goal round 83）

- 新增 `FlowerUpgradeGuardRunCounter`：纯内存int计数，Volatile读取；`TryRecordAttempt(maxPerRun)` 非正上限拒绝，循环CAS只在不超上限时增一，溢出由上限约束；`ResetForNewRun()` Interlocked显式置0，调用方必须在无上一轮动作在途时调用。不自动随引擎动作、账本预留或回包增减，不落盘，不提供真实轮生命周期监督。
- 新增 `FlowerUpgradeGuardRunEvidenceSource : IFlowerUpgradeGuardRunEvidenceSource`：构造要求各自非空，ReadUpgradesThisRun读内存counter，ReadCooldown委托给注入 `IFlowerUpgradeGuardCooldownReader`（可接真实显式文件存储AsReader；缺失为空、无效抛异常）。只组合读取，不记录/清除冷却、不重置计数。
- 新增2项测试：单线程cap0/-1拒绝、达2后拒第三、显式Reset再记录；32 Task同起跑争cap3，恰3接受且Value=3。组合源对接真实临时冷却文件：缺文件返回空冷却，真实显式记录拒绝后读到同一正截止值，无文件/参数null抛ArgumentNullException。完整Game91项通过（89+2），Rules未改沿用上轮445项完整通过记录，共536项已有通过证据。
- 限制：运行计数仍在内存且完全手动，不自动在耐久预留/派发时加一，不自动在重启/取消/结果分类时重置；误用可在预留前虚耗预算或新轮计数未清零（后者被引擎一致性检查拦）或跨轮提前重置。无策略提案/动作调度/执行器/真实回包分类/Host运行循环接线或实机，不能据此类宣称已完整执行MaxPerRun或防重发。

## 本轮新增（goal round 84）

- 新开规则域 `MyGardenWorld.Rules.ShareRewards`，先只实现安全默认与可信等级观测纯规则，不实现任何 `gs.usr.share` 请求或绕过广告/分享凭证。
- `ShareRewardSettings`（LevelUpEnabled/FlowerArtFirstEnabled/CultivationEnabled 默认皆 false，AllDisabled 同；IsEnabled 仅对应已知枚举，未知/0 false）。无旧默认 true、无字符串宽松解析；独立显式 true 仅表示对应线可进入后续评估，不是发送授权。
- `LevelUpShareObservationRules.Observe(previousBaselineLevel?, observedLevel?)` 纯返回报告：首次有效正等级仅建立基线不报候选；相等无候选基线不变；严格更高产生唯一 CandidateLevel=observed 并推进 NextBaseline 到 observed（跳级只当前级不枚举中间级）；回退不产生候选且不降基线；null/非正观测或非正既有基线 fail closed无候选。无持久化、去重账本、每日3次/响应校验/待发送意图或动作。
- 新增 `ShareRewardPolicyTests` 3项：默认三线全关及独立已知线开启/未知枚举关；首观测基线/同级/单级升/重复/跳级只当前；回退保持基线、坏观测与坏基线无候选。Rules完整448项通过（445+3）；重新构建并跑Game完整91项通过；共539项本轮实际通过。
- 限制：仅计划文档中设置与等级观测一小部分；花艺首次/培育候选、配置读取、日上限/轮上限/冷却持久、服务端已领判断、pending意图、未知阻塞、结果分类、平台合法分享流程、Game/Host/发送器/实机皆未实现。明确不自动调用或模拟广告/分享，旧直接分享风险线没有新动作。

## 本轮新增（goal round 85）

- `ShareRewardSettingsParser.Parse(JsonNode?)`：null/非对象/已知三键任一非JSON布尔（含字符串true/false、数字、null、object）整组 invalid 且返回 AllDisabled；缺键默认false，未知键忽略，空对象有效全关，仅显式布尔true开对应已知线。纯解析，不读文件/账号/同步。
- `LevelUpShareEligibilityRules.Evaluate(settings?, previousBaseline, observed, attemptsToday, locallyAttemptedLevels?, pendingState, cooldownBlocked)`：仅精确LevelUp设置开；负计数、未知pending枚举、null已尝试集合、非正/重复已尝试等级fail closed；任何Pending或未知pending（非None）阻断、调用方冷却阻断；调用已实现的观测规则，只有严格升高目标当前级且未本地尝试且今日次数<3才 Eligible/CandidateLevel。其余给出稳定Blocked原因；不返回请求参数、不证明服务端可领。
- 本轮新增2项Rules测试（覆盖strict parser各坏输入全关/显式独立开，资格默认关/未知关/首观测/重复/已尝试/日3上限/pending未知/冷却/坏状态）。完整Rules本轮实际450项通过（448+2），并重新构建跑Game91项通过，共541项本轮实际通过。
- 限制仍严格：尚未实现配置源文件读取、可信同步字段解析、花艺首次/培育资格、服务端sRecvList/isRecvShareRwd/cultivateMap/status读取、每日/每轮/按目标耐久账本、观察基线持久、自动消耗尝试、pending写入/恢复或冷却记录；未接Game/Host或任何发送器，没有平台合法分享凭证流程。禁止直接分享、模拟广告或绕过；这些纯函数存在不表示任何分享奖励可运行或实机可用。

## 本轮新增（goal round 86）

- 新增纯 `FlowerArtFirstShareEligibilityRules.Evaluate(settings?, madeArtIds?, serverReceivedArtIds?, locallyAttemptedArtIds?, pendingState, attemptsThisRun, attemptsToday)`：精确 Art 线开关；负次数/未知pending枚举拒绝，Pending/Unknown阻断；null集合按未知拒绝，重复或非正ID按invalid拒绝（不再混同未知）；超单轮1或日5阻断；仅made中不在serverReceived且不在locallyAttempted的最小ID输出Eligible CandidateTargetId，无候选/坏集合有明确原因。仅输入调用方提供的已解码ID集合，不读取makeList/sRecvList、不证明服务端可领、失败后不自动计次。
- 新增纯 `CultivationShareEligibilityRules.Evaluate(settings?, cultivatedFlowers?, locallyAttemptedFlowerIds?, pendingState, attemptsThisRun, attemptsToday, failureCooldownBlocked)`：精确 Cultivation 线开关；负次数/未知pending枚举拒绝，Pending/Unknown/调用方冷却bool阻断；null观察或尝试集合拒绝，尝试重复/非正、观察空/非正花ID/重复花ID invalid；超单轮1/日3阻断；仅 status精确2、isRecvShareRwd精确0、未本地尝试的最小flowerId为候选；公开 `FailureCooldownMilliseconds=30*60*1000` 常量，未实现时间窗/跨日/冷却记账。
- 新增3项Rules测试：花艺稳定最小未领候选、必需集合空/未知/invalid、单轮与日限、pending、负计数；培育 exact status/isRecv字段筛选、最低候选且已尝试排除、冷却/轮/日/pending、null与坏行；重复/零ID与冷却常量。本轮完整Rules453项通过（450+3），并重新构建跑Game91项通过，共544项本轮实际通过。
- 限制：两个资格函数只在已解析的内存输入上运行；尚未实现真实同步字段提取、c3配置、服务端已领/状态/类型严格解析、耐久账本或每目标去重、attempts自动增加、pending写入/恢复、失败分类或冷却计时、平台合法分享凭证/流程、Game/Host/发送器/实机。禁止直接分享、模拟广告或绕过；有候选不构成发送授权。

## 本轮新增（goal round 87）

- 新增纯 `ShareRewardAttemptRules`（Rules/ShareRewards）：`ShareRewardAttemptLedger(Kind,DayKey,AttemptsToday,ConsumedTargetIds,PendingTargetId?,PendingPhase)` 与 Transition报告；`CreateEmpty`仅初始建账，kind必须已知（LevelUp日上限3、FlowerArtFirst5、Cultivation3），day严格yyyy-MM-dd。IsValid检查kind/day/count/cap/正唯一Consumed/pending指向已消耗，pending为null时规范相位Pending；IsBlocked仅有效且未决。
- `Reserve(state?, kind, day, targetId)` 要求有效账本、kind/day相同、target正且未在终身Consumed、无pending、未到日上限，接受时把target加入Consumed并增AttemptsToday且置Pending；同目标重复或满额/错日/kinds拒绝，状态不会改变；预留即消耗，不等待实际派发/成功。`MarkInFlight`仅Pending一次；`Settle`仅InFlight，outcome只能Confirmed/BusinessRejected/Unknown。Confirmed/BusinessRejected清Pending（规范相位Pending）但保留已消耗target与今日次数；Unknown保留pending相位Unknown，后续Reserve/MarkInFlight/Settle均阻。未验证任何成功/拒绝证据。
- `RollToDay(state?, newDayKey)` 仅有效状态、有效严格递增日、无pending才接受：仅将DayKey前移并将AttemptsToday置0，ConsumedTargetIds终身在内存表示保留；旧/同日回滚及Pending/Unknown rollover拒绝。CreateEmpty不能用于伪装跨日而丢掉历史，无自动时钟日切/持久恢复。
- 新增3项Rules测试：预留即计次、pending阻再次/满cap拒/kind错；仅InFlight可结算、非法outcome拒、BusinessRejected后同target仍used而其它target可用、Unknown阻塞并拒rollover；显式rollover保留目标但清零日计数、新日新target可用、回退/同日拒，坏state/count/重复ID/坏日期/未知kind fail closed。完整 Rules456本轮通过（453+3），重新构建跑Game91通过，共547项本轮实际通过。
- 限制：纯内存不可变状态，无编解码/文件/SQLite/时钟/原子落盘/进程重启恢复或原语自动调用/自动消耗次数；由调用方信任传入终态，不能区分静默忽略/业务拒绝/回包未知；与之前资格/观测纯规则尚未连接、无pending跨日人工恢复入口、无配置/服务端权威读取、Game/Host/策略/发送器。禁止直接分享、模拟广告或无凭证调用；本账本原语存在不表示任何分享线可运行或可自动防重发。

## 本轮新增（goal round 88）

- 新增纯 `ShareRewardAttemptCodec`（Rules/ShareRewards，仅字符串与 System.Text.Json）：Serialize要求ShareRewardAttemptRules.IsValid，固定输出version=1/kind（levelUp、flowerArtFirst、cultivation）/dayKey/attemptsToday/consumedTargetIds整数数组/pendingTargetId整数或null/pendingPhase（pending、inFlight、confirmed、businessRejected、unknown）。无效state（负计数、pending无对应Consumed等）抛ArgumentException/ArgumentNullException，不规范化修复。
- TryDeserialize严格JSON对象：拒绝空空白/share-attempt-json-empty；仅version整数1否则version-invalid；其余缺/额外/重复属性、错类型、坏日期/不在cap的计数/非正或重复Consumed/pending目标不在Consumed、无pending却非pending相位、未知kind/phase均返回share-attempt-json-invalid state=null。显式检查ValueKind避免字符串数值造成异常；不信任/不修复源字节，不修改文件。Unknown保留pending目标及相位是合法状态，与无pending unknown区分。
- 新增2项Rules测试：三kind与Pending/InFlight/Unknown/终态规范化往返可再序列化同JSON，unknown带pending，显式RollToDay后保留双Consumed并新日计数1；非法state禁止Serialize；空/错类型/额外缺字段/重复键/version/未知kind或phase/坏日/重复consumed/pending错配套等逐项拒绝无异常。本轮完整Rules458项通过（456+2），重建并实际跑Game91项通过，共549项本轮通过。
- 限制：仅纯文本编解码；无文件/SQLite读写、路径/锁/原子替换/fsync、自动从磁盘恢复或日切写盘、时钟/结果分类、Journal关联、与资格规则串联、Host接线或实际发送。编码成功不代表已预留、已派发或可重发保护；仍禁止直接分享/模拟广告，无平台凭证。

## 本轮新增（goal round 89）

- 新增 Game `ShareRewards/ShareRewardAttemptFileStore.cs`（MyGardenWorld.Game.ShareRewards）：显式非空路径Path.GetFullPath，无默认路径；Read缺失→Missing/null/null；存在按ShareRewardAttemptCodec严格解析，坏JSON/字段不符返回Invalid/error且不删除/修复；IO/无权限为Invalid read-failed。
- Write在锁外先codec.Serialize校验，坏state抛异常且不建目录/临时文件/不触碰已有文件；随后同目录唯一隐藏临时文件写UTF8无BOM，File.Move(temp,target,overwrite:true)，finally清理遗留temp。仅同store实例lock，无fsync或断电保证。
- 可选 `TryAcquireExclusiveLease` 独占同路径 `.lock` 兄弟（FileShare.None/DeleteOnClose/不等待），IO争用为share-attempt-ledger-lock-busy，无权限unavailable，返回null；释放后删除、可再取。Write/Read不自动持租约，租约只约束主动协作调用方；未建读→转移→写协调器或跨文件原子事务。
- 新增3项真实临时目录测试：缺文件与Valid区分、写后新store实例重载Pending→InFlight→BusinessRejected→显式RollToDay后仍保留Consumed且计数0、同目标不可再预留、无tmp/.lock残留；预置坏文件Read Invalid保留原字节、无效state写异常不建新目录不改旧文件、有效显式覆盖可恢复、空白路径拒绝；首store持租约时同/另一store再取busy，释放后可取。
- 完整Game94项本轮通过（91+3）；Rules未改，沿用上轮完整458项通过记录，合计552项已有通过证据。测试仅本机同进程真实临时文件。
- 限制：没有文件账本的名称/路径由策略决定、业务拒绝分类、结果恢复、自动调用状态转移、自动预留/派发、共享存储协调器或防重发接线；与纯资格/观察规则未连接，无Game策略/Host/分享SDK合法凭证或任何发送动作。文件存在/租约成功/编码成功都不是授权，仍禁止直接分享、模拟广告或绕过平台流程。

## 本轮新增（goal round 90）

- 新增 Game `ShareRewardAttemptCoordinator`（显式构造ShareRewardAttemptFileStore）：`Read()`缺失 accepted=true reason=missing State null、Valid返回state、Invalid false/error/null；不创建文件。Reserve kind/day非法在租约前拒绝；否则在独占.lock租约内读（缺失按CreateEmpty初始，Valid用原状态）→ShareRewardAttemptRules.Reserve→仅Accepted才Write，未接受返回原状态/原因不写。
- MarkInFlight/Settle/RollToDay 均全程持租约：缺文件返回Accepted=false unavailable；损坏返回codec错误；纯规则拒绝不写；接受才把新状态写盘并返回。IO写失败返回共享 `share-attempt-ledger-write-failed`/State=null，不假成功；租约busy/unavailable返回false/null。故读→转换→替换写在同一文件租约范围内，但无fsync/断电耐久或跨文件事务。
- 新协调器/新store从磁盘重载验证：Reserve后Pending持久，另一实例Reserve被pending-blocks且原计数1；推进InFlight，再Settle BusinessRejected只清pending且保留Consumed与AttemptsToday；同目标再次预留target-used，第二目标可预留。第二个Unknown场景：持久保留PendingTargetPhaseUnknown，新协调器RollToDay拒pending-blocks-rollover，Reserve拒outcome-unknown，Settle/MarkInFlight拒绝且文件字节不变。
- 损坏文件上Reserve/MarkInFlight失败不覆盖；缺文件MarkInFlight unavail不建文件；非法kind/日期/零目标不写盘；持有store租约时coordinator真实预留lock-busy/State=null且无目标文件，释放后可正常初始化/持久。终态规范化由Rules/文件已有保证。
- 完整Game97项本轮通过（94+3）；Rules未改沿用上轮完整458项，合计555项已有证据。测试真实临时目录同进程，无多进程/网络FS实测。
- 限制：协调器信任调用方给的phase结果，不是回包验证器/业务拒绝分类器/成功证据检查；无自动派发/自动状态变化/定时器/恢复服务/时钟日切、无平台凭证或分享请求、无Game/Host策略及防重发端到端接入。文件租约与协调器成功落盘仅为内部状态记账，不是分享授权，仍禁止直接分享或广告绕过。

## 本轮新增（goal round 91）

- 新增 Rules `ShareRewardCultivationCooldown(long? BlockedUntilUnixMs)` 不可变记录与常量 FailureBackoffMilliseconds=30*60*1000；Empty null，IsValid null或正值。IsBlocked(now) 对无效记录或now<=0返回true fail-closed；有效则 only Until>now 阻断（now等于截止已过期）。
- `RecordBusinessRejection(now)` 仅显式分类后调用：自身无效或now<=0原样返回；新截止=now+30分钟， checked 饱和long.MaxValue，再与既有取较大（不缩短）；`RecordUnknownOrPending()` 恒原样，不初始化冷却/不解除；`RecordAuthoritativeSuccess()` 仅自身有效且当前阳性时显式清空，不因过期自动清、无效记录不修复。皆纯值，无时钟读取/异步/持久化/惩罚推断。
- 新增2项Rules测试：默认/常数/未知不更改/拒绝设置精确截止和边界（now阻断，截止时刻不阻断）/较晚拒绝延长/更早时钟的较小新候选不缩短既有截止→ 权威成功清空且原值不变；非正时钟、invalid记录不变/始终阻塞、long.MaxValue饱和不回绕。
- 本轮实际完整Rules460项通过（458+2），重建并实际跑Game97项通过，共557项本轮通过。
- 限制：仅培育线冷却值原语，尚未接入培育资格/尝试账本（`failureCooldownBlocked`仍人工bool）、无业务拒绝/成功分类器或回执、无计时器/自动调用、无文件或SQLite存储/编解码/恢复、无Game/Host策略或发送器。不会自动重试、重置或发分享请求；无平台凭证，不绕广告/分享。

## 本轮新增（goal round 92）

- 新增 Game `ShareRewardCultivationCooldownFileStore`（Game/ShareRewards）：显式非空路径Path.GetFullPath；Read Missing/Valid/Invalid。验证version1精确两字段：version整数=1，blockedUntilUnixMs为null或正int64；重复/额外/错类型/坏JSON/空均Invalid不删除/修复；IO或无权限Invalid read-failed。
- Write先验证ShareRewardCultivationCooldown有效（仅null或正）并构造JSON，无效抛ArgumentException不建目录/临时/不碰旧文件；同目录唯一隐藏tmp UTF8无BOM，Move(temp,target,overwrite:true)，finally清tmp。无fsync/断电保证/自动修复。
- RecordBusinessRejection(now) 对now<=0显式Accepted=false arguments-invalid/Cooldown=null不写。有效now取独立 `.lock` FileShare.None独占租约，读缺失=Empty/有效原值/Invalid拒绝；调用纯ShareRewardCultivationCooldown.RecordBusinessRejection，若值未变（如更早now候选不大于原截止）返回unchanged不写；变更才Write。争用/无权限/写失败Accepted=false Cooldown=null原因明确，不假成功。RecordAuthoritativeSuccess同样受租约保护，缺失或Empty unchanged无写入，阳性清空；Write直接调用不自动持租约。
- 新增3项真实临时目录测试：Missing已知Empty、Record后新store Valid读回30分钟截止、后来拒绝延长、较小候选unchanged、权威成功清除且重复unchanged；预置坏JSON读写拒绝原字节保留、no时钟/负/无效Write拒绝不建目录、有效显式覆盖恢复；外部持OS lock令Record lock-busy且不创建目标，释放后成功。
- 完整Game100项本轮通过（97+3）；Rules未改沿用上轮完整460项，共560项已有通过证据。仅本机同进程真实文件测试。
- 限制：冷却文件独立于分享尝试账本/资格规则，无跨文件事务、自动日切清冷却、业务拒绝/成功分类器、回执证据、计时器或自动调用。仍未接入ShareRewardAttemptRules/Coordinator或培育资格failureCooldownBlocked，无策略/Game宿主/SDK合法凭证或发送动作。文件持久化只记内部冷却，不是分享授权；禁止直接分享/模拟广告/绕过平台。

## 本轮新增（goal round 93）

- `CultivationShareEligibilityRules` 增纯重载 `Evaluate(settings?, cultivatedFlowers?, locallyAttemptedFlowerIds?, pendingState, attemptsThisRun, attemptsToday, ShareRewardCultivationCooldown? cooldown, long nowUnixMs)`。优先验证精确培育线开启（关闭总是share-cultivation-disabled，即使冷却未知）；开启时冷却缺失或IsValid=false返回share-cultivation-cooldown-unknown，now<=0返回share-cultivation-clock-invalid；否则调用已有完整资格合取并传入 `cooldown.IsBlocked(now)`。不修改cooldown值，不读取时钟/文件。旧传bool重载尚未删除，保留现有纯测试用途；新调用应优先显式cooldown值，防止调用方把未知压成false。
- 新增1项Rules测试：关闭线+null仍disabled；培育开启null/无效冷却unknown且不回退空；空冷却now0 clock-invalid；Empty有效now正 Eligible候选10；真实记录30分钟阻断now+1及截止前1毫秒，恰截止时刻视为可再次评估且只读不改原until。原bool重载测试保持通过。
- 本轮完整Rules461项通过（460+1）；重新构建并完整运行Game100项通过，共561项本轮实际通过。
- 限制：此重载只把已存在纯值接入纯资格，不读取round92冷却文件、不调用Record/清除，不连接ShareRewardAttemptCoordinator/账本、不做业务拒绝/成功分类、不自动计时/触发状态变化、不涉及资格与账本串联或实际结果。无IStrategy/Host动作/SDK凭证/分享发送；候选和冷却过期仅表示纯评估条件成立，不表示平台允许或已奖励，继续禁直接分享和广告绕过。

## 本轮新增（goal round 94）

- 新增 Game `ShareRewardCultivationPrecheck`（静态纯读取组合）：若settings null或未开培育线立即Disabled（不读文件/不写）；attemptsThisRun负拒绝；显式now<=0或时区转换异常为clock-invalid。无默认时钟/时区/路径。
- `ledger.Read()`使用round90协调器：Invalid/unavailable返回ledger-unavailable；状态须IsValid且Kind=Cultivation否则ledger-invalid；有效账本DayKey必须等于显式时区当前日，否则ledger-stale。缺失视作当前无历史但只在当日gating中；attemptsThisRun>ledger.AttemptsToday拒绝run-count-inconsistent。用账本已消耗目标、AttemptsToday与pending相位（Unknown→unknown，其它非空→pending）作为纯资格输入。
- `cooldownFileStore.Read()`：Invalid返回cooldown-unknown，不回退空；Missing视作纯Empty，Valid用值。交给round93显式冷却重载，不再经人工bool。整个预检只读，不Reserve/Settle/RollToDay/Record，不创建/修改/修复文件；两个文件各读一次不是同一原子快照、未持跨文件租约，外部协作者可于其间改变状态，结果仅为该次读取的纯预检。
- 新增3项真实临时目录Game测试：关闭/null不读不建文件、缺失账本/冷却按Empty且Eligible候选10、负run/零时钟拒；Reserve→Pending阻断→InFlight→BusinessRejected后同轮run-limit阻断，新run=0按持久Consumed跳过10返30且不自动生成cooldown文件，显式RecordBusinessRejection后才阻断，截止前1ms阻断、恰截止Eligible且不改until，run2>today1不一致；Confirmed后新run读持久账本返10，跨日未滚动stale、显式RollToDay后返10且把now调回旧日stale，level-kind账本invalid，坏账本unavailable，坏冷却unknown。
- 本轮完整Game103项通过（100+3）；Rules未改沿用上轮完整461项，共564项已有通过证据。仅本机合成行/真实临时文件，无真实账号/同步/平台。
- 限制：纯只读联查不是已可运行分享流程；输入行仍由调用方提供，未解析真实cultivateMap/status/isRecvShareRwd，不调用Record/清除冷却、不运行新审批或计时、不自动日切、不写pending/回执、不接策略/执行器/Host/SDK合法凭证/发送器。无跨文件锁/事务/fsync/恢复；预检通过不是平台允许/奖励到账或发送授权，禁直接分享/模拟广告/绕过。

## 本轮新增（goal round 95）

- 新增 Game `ShareRewardFlowerArtPrecheck`（只读静态组合）：settings null或未显式开Art线最早返回share-art-disabled，不读文件不写；attemptsThisRun<0为attempt-count-invalid；now<=0或时区转换失败clock-invalid。显式now/时区，无隐式本机时钟/路径。
- 通过ledger.Read读round90尝试协调器：Invalid/unavailable→share-art-ledger-unavailable；状态有值须IsValid且Kind=FlowerArtFirst否则invalid；DayKey须显式时区当前日为stale；attemptsThisRun>ledger.AttemptsToday→run-count-inconsistent；用持久化ConsumedTargetIds作为本地已尝试，缺失时为空；pending映射None/Pending/Unknown。再调纯FlowerArtFirstShareEligibilityRules，madeArtIds/serverReceivedArtIds仍由调用方给原始集合，必须已知且非负重复/非正优先由纯规则阻断；不读取真实makeList/sRecvList、不证明服务端可领。
- 只读联查无Reserve/Mark/Settle/RollToWrite/清除/修复；两个输入集合仍非权威验证。返回Eligible仅候选ArtId或Blocked原因，无请求/SDK/操作分享UI。
- 新增3项真实临时目录Game测试：关闭/null优先不读不建、缺失账本空候选4、null received/made重复/invalid run负/now0/run>today拒；Reserve→pending对任何run阻断，InFlight→BusinessRejected后consumed账簿保留，同run=1触发art-run-limit，新协调器新run=0返次低9；Confirmed后新实例新run返9，次日未滚动stale且文件字节不变，显式RollToDay后新run返9旧now stale，Cultivation错kind ledger-invalid，坏账本unavailable。
- 本轮完整Game106项通过（103+3）；Rules未改沿用上轮完整461项，共567项已有通过证据。测试仅本机合成输入与真实临时文件。
- 限制：单文件只读预检不是耐久防重发完整链路；made/received是调用方证据未由真实同步验证，raw makeList/sRecvList未解析，无配置奖励/服务端字段级判定；不自动预留/结果消费/日切、无业务成败分类/回执验证/跨文件事务、无策略/执行器/Host/SDK合法凭证或分享发送。预检Eligible不是平台允许、奖励可领或发送授权，仍禁直接分享、模拟广告或绕过。

## 本轮新增（goal round 96）

- 新增 Game `ShareRewardLevelUpPrecheck`（只读静态组合）：settings null或未开LevelUp最早返回share-level-disabled，不读文件；now<=0/转换失败share-level-clock-invalid；显式now/时区无默认。ledger.Read Invalid/unavailable→share-level-ledger-unavailable；state有值须IsValid且Kind=LevelUp否则ledger-invalid；DayKey不等于显式时区当前日→ledger-stale。
- 读取持久state后把AttemptsToday、ConsumedTargetIds（作为已尝试等级）、PendingTargetId/Phase映射None/Pending/Unknown传给既有`LevelUpShareEligibilityRules`（cooldownBlocked固定false，该线计划冷却未实现）。previousBaselineLevel/observedLevel由调用方输入，不是权威同步读取，未持久保存基线；纯观测首次只建基线不产候选，现只用账本的尝试计数/集合保证同日不重发已消耗等级及日上限3。无attemptsThisRun参数/每轮上限包装。
- 预检全程只读：不Reserve/Settle/Roll/Write，不写基线、不创建账本、不读配置或平台。返回Eligible仅候选当前Level或原Blocked原因。
- 新增3项真实临时目录Game测试：关闭/null最早短路不读不建、缺失账本按空候选6/首次只建基线/同级不变/观测非正拒/零时钟拒；Reserve6后Pending阻断，Confirmed后新协调器读持久Consumed拒already-attempted，确认7后观测6→8可Eligible8，再确认8后AttemptsToday=3/Consumed[6,7,8]，观测8→9 daily-limit且6仍already-attempted；Unknown持久pending阻断且RollToDay拒，次日本地日stale；另一Confirmed账本显式RollToDay次日清日计数但Consumed保留，观测5→6仍attempted而基线6→7 Eligible；FlowerArtFirst错kind invalid、坏JSON unavailable。
- 完整Game109项本轮通过（106+3）；Rules未改沿用上轮461项，共570项已有通过证据。测试仅本机临时文件与调用方合成等级输入。
- 限制：仅只读单账本组合，不保存观测基线/等级历史，不证明真实等级上升或从同步提取；无自动预留/成功/拒绝结果消费、回执验证/业务分类、每日时区日期由调用方now显式传、日切需手动RollToDay、无轮次计数包装/配置解析。无策略/命令执行/Host/SDK合法分享凭证/发送；Eligible不是平台允许或到账，继续禁止直接分享、广告模拟或绕过。

## 本轮新增（goal round 97）

- 新开 `Rules/CustomerOrders/CustomerOrderRewardRules.cs`：`CustomerOrderPricePair(ItemId, BasePrice)`、`CustomerOrderRewardResult(Known, Reason, OrderQuantity, RewardAmount)`、`CurrencyItemId=1002`。Evaluate(orderQuantity, pricePairs?) 纯读取已给内存对，不解析JSON/配置/同步，不判订单是否可接受/完成。
- 算法：orderQuantity<=0 unknown quantity-invalid；pricePairs null unknown price-pairs-unknown；遍历遇null pair invalid；仅看itemId1002，多过一个重复duplicate，无则missing，非正base invalid；仅有效唯一正价对执行checked(basePrice×orderQuantity)，成功Known=true reason customer-order-reward-known并返回乘积；溢出unknown amount-overflow RewardAmount=0。其它itemId对被忽略，不默认替代1002。
- 新增3项Rules测试：其它项忽略/7×25=175/最小与近long.Max边界；零负数量/null/空/缺币种/重复/零负base/溢出；所有unknown RewardAmount=0且不抛异常。本轮Rules完整464项通过（461+3），重建并实际运行Game109项通过，共573项本轮实际通过。
- 限制：仅对已解码的顾客订单货币奖励做纯算术；未实现cPrice真实配置发现/字段校验、订单池/货物需求/星级/时间窗口/接受或交付资格、库存/奖励上限/经验保护/奖励到账或回执、耐久意图/请求/发送、Game/Host/实机。没有将其接入任何动作或宣称可自动完成订单；Known只表示算术可确定，不是订单可做或奖励承诺。

## 本轮新增（goal round 98）

- 新增 `CustomerOrderReleasePolicy`/`CustomerOrderReleasePolicyRules`：`CustomerOrderRewardMask` Flags None0/Tier1=1/Tier2=2/Tier3=4/All7；Policy(AutoFlowEnabled=false, ReleaseMask=All)及Decision(MayProceedToInventoryChecks,Reason)。不包含拒绝或提交动作字段/实现，默认自动流程关闭是必须来源；7仅旧放行掩码白名单不表示新程序自动启用。
- `Evaluate(policy?, rewardTier?)` 先拒绝null策略、未知位/负数掩码；AutoFlowEnabled=false最早返回auto-flow-disabled（无论tier/掩码）。显式开时仅tier精确1/2/3映射位；null/0/4/负/其它为reward-tier-unknown且保持待处理；该位未置返回not-released（包括Mask0），不转自动拒绝或提交。允许位才 true/released-for-inventory-checks，仅表示可进下一步库存等检查，不是提交/拒绝授权。rewardTier由调用方给配置档，不把RewardAmount或金额直接当档。
- `ParseMask(raw long)` 只接受0..7（各自保留bits，0/1/2...7），负/8+/极值invalid返回None/error，无宽松字符串/默认7回退。
- 新增3项Rules测试：默认flow关即便All对已知/未知档也disabled、null policy/未知Enum Bits invalid；显式Mask3只tier1/2可进下一步tier3 not-released，Mask0全known not-released，坏tier unknown且false，Tier3 singular可进但仍仅内部检查；Parse所有0..7及多坏值。本轮Rules完整467项通过（464+3），重建并实际跑Game109项通过，共576项本轮实际通过。
- 限制：仅放行位筛选，不读取真实设置/配置/订单；无cPrice/奖励到账整合、订单接受/交付、自动拒单（未建模且默认不具备）、库存/配方/激活/金币双倍/经验守卫、请求生成/发送、耐久账本/回执/重试/冷却、Game/Host/实机。MayProceed字段绝不等于可对真实游戏执行任何操作。

## 本轮新增（goal round 99）

- 新增 Rules `CustomerOrderTriState Unknown=0/No=1/Yes=2`、`CustomerOrderFulfillmentStatus` 与 `CustomerOrderFulfillmentInputs`/Decision。输入仅有释放筛选bool、OrderValidity三态、RequiredQuantity、FinishedInventoryFresh三态、FinishedQuantity?,及默认Unknown的ArtActivated/ArtRecipeKnown/MaterialsSufficient。Evaluate全纯，不读写IO/同步/库存，不构造动作或命令。
- 分类顺序：null或未放行→NoAction/not-released；订单有效性仅精确Yes继续，精确No→invalid-no-action，其它未知枚举→WaitingForUnknownInformation；需求<=0→等未知信息；成品新鲜非Yes或数量null→WaitingForInventorySync；负成品数→等同步；已知新鲜且成品>=需求→ReadySubmitCandidate；不足时激活No→NoAction not-activated、激活未知→等未知；配方No→NoAction recipe-unavailable、配方未知→等未知；材料No→WaitingForMaterials、未知→等未知；三者均Yes才MakeArtCandidate。等待/候选皆不是提交、制作或拒绝动作。
- 新事实缺省Unknown，未知枚举按不产候选处理；只有显式三态Yes才通过对应门。FinishedInventoryFresh必须显式Yes，因此调用方可把制作后尚未同步的库存置Unknown以等待（本模块不自动记录制作或同步，不检测调用方误用）。
- 新增3项Rules测试：null/未放行、有效性unknown/invalid、非正需求、坏/未确认/CD新成品数量、刚制作未知新鲜等待、足够候选；不足时激活no/unknown、配方no/unknown、材料no/unknown及三Yes only MakeArtCandidate；默认未知永不产候选、未知枚举有效态不误放行。本轮Rules完整470项通过（467+3），重建并跑Game109项通过，共579项本轮实际通过。
- 限制：仅为给定事实的纯分类；未解析真实订单/库存/配方/激活/同步，无输入真实性验证、自动制作/提交/拒绝、订单终结每NPC单次、金币双倍/冷却/经验守卫/库存回读/意图账本/回执/重试/失败分类、Game/Host/策略/实机。ReadySubmitCandidate/MakeArtCandidate只是内部候选，不是服务器接受或可执行授权。

## 本轮新增（goal round 100）

- 新增 Rules `CustomerOrderRejectCooldownEntry(NpcId,BlockedUntilUnixMs)`、`CustomerOrderRejectCooldownSnapshot(Entries)`（调用方按账号隔离拥有，无account字段/身份猜测）、Update(Accepted,Reason,Snapshot?)与静态 `CustomerOrderRejectCooldownRules`。FailureCooldownMilliseconds=600000；Empty显式空快照。IsValid要求Entries非null、每项非null正npc/正until、NpcId唯一，不要求排序/无过期项。
- `IsBlocked(snapshot?,npcId,now)`：npc/now非正或快照null/invalid均true fail-closed；有效时仅存在同npc且BlockedUntilUnixMs>now阻断（恰截止不阻），其它NPC不受累。没有自动删除过期条目/清冷却。
- `RecordRejectCallFailure(snapshot?,npcId,now)`：参数非正false arguments-invalid返回原快照；snapshot null false snapshot-missing/返回null，不把未知当Empty；invalid false snapshot-invalid不修复；有效则新until=饱和now+10min，同npc取max(existing,new)不缩短，替换该条/保留其它npc并排序NpcId返回Accepted=true recorded。只有调用方明确分类自动拒单调用失败后才应调用；未知、待处理、成功或未尝试不能混用此方法。
- 新增2项Rules测试（含第二轮补充）：显式空快照记录、按NPC隔离/边界/延长不缩短/排序/其它条保留、null不猜空、重复/零或负项无效、坏参数不变、饱和、无效快照IsBlocked全部true。本轮完整Rules472项通过（470+2），重建并实际跑Game109项通过，共581项本轮通过。构建测试曾遇MSBuild节点复用超时，确认无测试进程后以独立节点重新编译/运行并通过，未写成跳过或失败结论。
- 限制：纯内存快照，无文件/SQLite持久化/编解码/锁/fsync/恢复、无实际自动拒单实现（此前的放行政策明确未实现拒绝）、无错误分类器/回执/手动结果识别/自动调用、无消费者把冷却接入订单资格、无策略/Host/发送或实机。冷却纯原语存在不表示任何订单会被自动拒绝或可执行，不授权真实动作。

## 本轮新增（goal round 101）

- 新开 `Rules/GardenLand/GardenLandStateRules.cs`：`GardenLandInputRow(LandId, State?, NextTimeUnixMs?)`、`GardenLandStateRow(LandId,State,NextTimeUnixMs,Mature,Empty)`、`GardenLandSummary(Evaluated,Error,Rows,MatureLandIds,EmptyLandIds,GrowingLandIds,Total)`。State null表示缺失/null字段，NextTimeUnixMs null表示缺失或调用方无法解析；均为已解码数值，不经JSON/时间文本解析。
- Summarize(rows?,nowUnixMs)：rows null整结果unknown；now<=0整结果clock-invalid；任何null行、LandId非正、重复LandId、State负/未知负数、state2的NextTimeUnixMs为负数均row-invalid整失败，不返回部分集合。按LandId数值升序规范输出：state3成熟；state2仅NextTimeUnixMs有值且<=now成熟（等于边界成熟）；null/0为Empty；其余（包括state1、state2未来/时间缺失、其它正state）为Growing。Mature优先，输出Rows与三个互斥ID列表原始顺序稳定。
- 新增3项Rules测试：多行乱序输入排序及成熟/空/生长分类（state2恰等于now成熟、晚1ms不成熟、null time生长、null/0 state空、state3成熟、未知正state生长）；null rows/零负时钟/非正ID/负state/负时间/重复ID/null行 invalid且无部分输出、空rows有效空；state2到期前不熟、恰到期熟、long.Max未来不熟。常量 GrowingState1/TimedState2/MatureState3。
- 本轮完整Rules475项通过（472+3），重建并实际运行Game109项通过，共584项本轮实际通过。
- 限制：仅是已解码数值行的纯状态分类；未读真实同步/`$usrLandTot.usrLand.landMap`、未解析ISO nextTime文本/时区、未验证字段freshness/服务器时钟，调用方负责把缺失与坏值明确映射。无权威推荐列表、收获上限/经验守卫/浇水/播种/补空/冷却/重试/账本/意图/回执/策略/Host/发送器或实机；分类不是土地动作授权。

## 本轮新增（goal round 102）

- 新增 `GardenLandSelectionRules`（Rules/GardenLand）及 `GardenLandTargetSelection(Accepted,Reason,LandIds)`。`MaxSupportedHarvestCount=16` 仅本轮初值/纯上限，不是实机定稿或生产开关。
- `SelectHarvest(summary?, maxHarvestCount)`：仅当summary非null、Evaluated=true、Error=null、MatureLandIds非null继续；否则Accepted=false summary-unavailable空IDs。上限仅接受1..16，0/负/>16/int.Max等返回harvest-limit-invalid空，不钳制或借用默认全收。接受时取报告中成熟ID原稳定顺序的前min(上限,成熟数)，不足上限不会补生长地；无成熟返回Accepted=true/no-mature空列表，只有候选IDs不构造请求。
- `SelectWater(summary?)`：有效汇总后仅原始Rows中State精确1、Mature=false、Empty=false的LandId；排除成熟、空、state2未来/未知时间、其它状态；坏/缺汇总summary-unavailable。无水滴余额、预留、库存、批量/单块降级或结果处理。
- 新增2项Rules测试：乱序汇总成熟[2,5]及state1 [1,4]，上限1/2/16边界前缀，0/-1/17/intMax拒绝空；无成熟accepted空；水只选精确state1 [1,4]排除未来时点/缺失时间/成熟/空/未知正state，空报告无目标，null/未评估/坏报告两方法拒。
- 本轮完整Rules477项通过（475+2），重建并实际跑Game109项通过，共586项本轮实际通过。
- 限制：只对调用方已有有效内存汇总的纯子集筛选，不验证汇总由本轮Summarize生成、不读真实权威同步/经验可用性/水滴余额/库存，不检查收获或浇水的经验动作守卫与回读。无收获/浇水命令、请求预算执行、每块失败跳过/重试、持久意图/结果确认、策略/Host/发送或实机；Accepted/LandIds仅内部候选，不是动作或服务器接受授权。

## 本轮新增（goal round 103）

- 新增 Rules `GardenLandSyncInputReader.Read(JsonNode? sync)`→`GardenLandInputRead(Known,Error,Rows)`：仅接受root `$usrLandTot`对象→`usrLand`对象→`landMap`对象；缺失/别名/坏容器map-unavailable无行。可交给既有Summarize与纯选择规则做候选；本读取不执行任何动作。
- landMap键须NumberStyles.None可解析正long且Invariant canonical十进制等于原键（零/负/前导0/字母拒）；每值须对象；任何坏行或重复键（JsonNode已解析层，本读取不查原始JSON重复）整Read失败row-invalid并返回空Rows。空map已知空有效。
- state字段缺失或null→输入State=null（分类为空）；已有值必须是有限整数值非负（long/int/double整数范围转换；字符串"1"、布尔、数组、null以外非法类型、负数、非整小数皆整表拒绝）。仅state精确2时读取nextTime：仅字符串用`DateTimeOffset.TryParse` Invariant/AssumeUniversal/AdjustToUniversal转Unix ms；缺失/null/数字/空/坏/超范围→NextTime=null让分类为未到期生长而非推断到期或整表失败。非state2的nextTime忽略。
- 新增3项Rules测试：嵌套大JSON含3/2到点与+08偏移/ms边界、state2坏或缺失/数字nextTime、state0/缺失/1/字符串state阻断场景、未知正state照生长；多种root/alias/null/array及坏键/行类型/负/小数/字符串/数组state全失败空行；空map已知空、ISO时间恰等于now成熟而now-1毫秒不熟且毫秒精度保持。最终代码重新构建并完整通过Rules。
- 本轮完整Rules480项通过（477+3），重建并跑Game109项通过，共589项本轮实际通过。
- 限制：只解析已经物化JsonNode，没有原始UTF8/重复属性检测或完整同步schema/新鲜度；`TryParse`的Invariant宽松ISO类语义/UTC假设仅近似，未确认与旧JS/服务器时间/时区完全一致，也非可信时间权威。没有实际玩家账号/同步读取、推荐/经验/水滴/库存接线，无收获/浇水/播种命令、重试/冷却/意图/回执/策略/Host/发送或实机；读取或分类/选择成功均不是动作授权。

## 本轮新增（goal round 104）

- 新增 `GardenLandHarvestGuardedSelectionRules.Select(summary?, maxHarvestCount, Func<long,ExperienceGuardDecision?>? evaluateGuard)` 与结果 `GardenLandHarvestGuardedSelection(Accepted,Reason,LandIds,StoppedAtLandId?,GuardReason?)`。仅纯内存组合Round102候选与既有ExperienceGuardDecision verdict；本方法不调用ExperienceGuardRules估算、不取得账号/等级/土地经验证据，也不执行收获。
- 先调用纯SelectHarvest：无效summary/上限0负>16返回false对应原因且不调用guard；无成熟时返回true no-mature空不调用guard；evaluateGuard null false experience-guard-unavailable；每个有序候选至多调用一次。异常捕获为false experience-guard-exception空候选/停在该id无GuardReason；返回null false experience-guard-unavailable空候选/停在该id，均不保留部分。
- 只有 `decision.Verdict == ExperienceGuardVerdict.Allowed` 才加入候选并继续；任何Blocked或未知枚举值都作为停止点：Accepted=true/reason guarded-stopped，LandIds仅为此前Allowed候选，StoppedAtLandId为当前，GuardReason=decision.Reason或兜底；不会调用更后的地块。全部Allows返回true guarded candidates及全部选定IDs，Stopped null。Accepted表示评估完成而非授权，返回Reason/Stopped供调用方停止本轮后续收获；错误路径无候选。
- 新增3项Rules测试：上限2/16按排序成熟[2,3,5]且仅检查limit内、无成熟不调guard；第二候选Blocked只保留第一并停止在3，后续5不调用，第一Blocked空，未知Verdict停止；null evaluator返回null/抛异常整体失败空候选，坏上限不调用guard。测试用显式ExperienceGuardDecision对象，非实际经验估算或真实动作。
- 本轮完整Rules483项通过（480+3），重新构建并实际跑Game109项通过，共592项本轮实际通过。
- 限制：guard只是调用方提供的每块回调，没有真实账号经验/等级/收益估算、服务器快照或土地evidence接线，也没有完整harvest预算执行、单块失败跳过/重试/错误分类/回执/确认/意图耐久/冷却或Host策略发送。回调返回Allowed不证明真实经验安全；Stopped与候选都不是动作授权，不能视为收获或防重发已上线。

## 本轮新增（goal round 105）

- `GardenLandSyncInputReader` 增 `ReadJson(string? json)`：空白/空格→false garden-land-json-empty；JsonDocument.Parse坏语法/尾随内容等抛JsonException→false json-invalid空Rows；解析成功后递归枚举对象/数组，任意深度重复属性名（Ordinal大小写敏感）→false json-duplicate空Rows；无重复则从document重新物化JsonNode并调用既有Read得到map-unavailable/row-invalid或有效InputRead。不猜值、不清洗、不返回部分。
- 纯字符串入口补的是已有JsonNode读层不能发现的重复键；仍只处理已经解码的string而非原始UTF8 bytes/字节BOM/重复字节表示差异，不证明原始网络/持久化证据完整性。
- 新增2项Rules测试：有效canonical JSON与node入口同landId/state3；根/嵌套row/数组对象/两个$usrLandTot重复全部json-duplicate；null/空/空白、坏语法、尾随、注释拒绝为empty/invalid且空Rows，合法JSON但错shape→map-unavailable或row-invalid空Rows。原有3测试仍通过。
- 本轮完整Rules485项通过（483+2），重新构建并实际跑Game109项通过，共594项本轮实际通过。
- 限制：仅是土地输入格式硬化，不接触真实账号/网络/同步可信度/服务器时钟，不执行任何收获/浇水/播种/经验/预算/回执/冷却/策略/Host/发送；格式通过/分类 Eligible均不是动作授权。

## 本轮新增（goal round 106）

- 新增 Rules `GardenLandFreeSpeedUpPolicy(bool Enabled=false,long ThresholdMilliseconds=59000)`、`GardenLandFreeSpeedUpDecision(Eligible,Reason,RemainingMilliseconds?)` 与`GardenLandFreeSpeedUpRules.Evaluate(policy?,row?,nowUnixMs)`。DefaultThreshold59000/Max60000与文档L16常量一致；默认关闭，未读取任何旧配置或服务器。
- 顺序：policy null或阈值<=0/>60000→policy-invalid/false；Enabled=false→disabled/false早拒（即使窗口内）；now<=0→clock-invalid；row null或LandId<=0→row-invalid；State不精确2或Mature=true→not-timed-growing；NextTime null/<=0→next-time-unknown；NextTime<=now→not-within-window；否则remaining=next-now，剩余<=阈值→Eligible true/timing-candidate/remaining，超过→not-within-window/false/remaining仅诊断。无溢出：next>now>0差值安全；全局默认不读时钟。
- 新增3项Rules测试：默认策略窗口内仍disabled、null/零/负/60001阈值invalid（包括disabled也先策略invalid）、1与60000允许；显式开默认阈值remaining1/59000可、59001拒，自定义60000在60000可/60001拒，恰now或过去/Mature true不候选；state1/3/9、null/0/负NextTime、零LandId/null行、now0拒，正future仅候选。
- 本轮完整Rules488项通过（485+3），重建并实际跑Game109项通过，共597项本轮实际通过。
- 限制：仅为调用方已解码行与原子的时机布尔候选，不验证时间来源、服务器权威/nextTime语义或真实同步；Enabled仅是纯策略字段不是生产已开启。接口叫speedUpFree/无参不等于真的免费，未验证每日次数、道具消耗、经验守卫、冷却、平台/版本、结果到账；没有构造/发送`speedUpFree`、无意图/回执/重试/策略/Host/实机。Eligible不是动作授权，继续默认关闭。

## 本轮新增（goal round 107）

- 新增 Game `GardenLand/GardenLandHarvestPreflight.cs` 与只读结果 `GardenLandHarvestPreflightResult(Evaluated,Reason,Error,Summary?,Selection?)`。Evaluate(rawSyncJson?, nowUnixMs, maxHarvestCount, evaluateExperienceGuard?) 依次调用Round105 ReadJson → Round101 Summarize → Round102/104 guarded selection；不读时钟/文件/账号，不写状态不发请求。
- 语义：ReadJson失败→Evaluated=false/Reason=Error原错误/Summary=null/Selection=null；输入有效但Summarize拒绝（如now<=0）→false/Reason=Error summary错误/保留失败Summary/Selection=null；Summary有效后即使maxHarvestCount=0/>16或guard缺失/失败，Evaluated=true/Error null并保留Summary、Selection及其Accepted=false原因（或guard stopped accepted true带Stopped）。Reason为最终selection.Reason（successful evaluated）。没有新增规则或放宽验证。
- 新增3项Game合成测试：有效raw JSON含state3及state2到期、state1生长、空对象→rows排序、Empty[4]/Mature[2,5]，上限2通过调用方Allowed返[2,5]仅回调2次；guard第二块Blocked只[2]/停3且后续5不调用；max0不回调保留Mature[2,3,5]但Selection拒；null guard拒；坏JSON/重复键/missing map/坏行/零时钟在评估或选择前失败无候选且guard不调用。
- 本轮完整Game112项通过（109+3）；Rules未改，沿用上轮实际完整488项，共600项已有通过证据。测试仅合成raw字符串/显式整型时间/手造ExperienceGuardDecision，不是实机/网络/配置。
- 限制：仍是只读合成函数链，仅已解码字符串非原始字节，时间ISO近似与可信度未确认；调用方给的经验决策不是实际经验估算/服务器证据，guard回调可任意构造。无真实账号同步适配、IStrategy/Host运行循环、收获命令/预算执行/结果确认/错误重试/意图耐久/回执/冷却/实机。Evaluated表示内部完成评估、Selection候选/Allowed均不是动作或游戏授权。

## 本轮新增（goal round 108）

- 新开 `Rules/VipTiming/VipTimingWindowRules.cs`：`VipTimingUseCardPolicy(bool Enabled=false,int WindowStartMinute=1200,int WindowEndMinute=1380)`、`VipTimingWindowDecision(InConfiguredWindow,EnabledForFurtherChecks,Reason)`与常量DefaultStart1200/DefaultEnd1380/MinutesPerDay1440。对应文档VT-03默认本地20:00含至23:00不含。
- Evaluate先验policy null、Start<0、End>1440或Start>=End→window-policy-invalid（即使Enabled=false也先拒坏配置，不静默回退默认）；再验localMinuteOfDay 0..1439否则local-minute-invalid；Enabled=false→use-card-disabled且两个bool false；显式开才判断 local>=Start && local<End，窗内true/true/inside-window-for-further-checks，窗外false/false/outside-window。纯整数分钟，不解析环境变量/字符串、不读取真实时钟/时区。
- 新增3项Rules测试：默认Disabled与常量、null/负/超1440/空或反向窗口invalid（含disabled坏配置优先）、负/1440/极值分钟invalid；显式Enabled默认窗口1200/1379为真、1199/1380/0为假，窗内仍只是进一步检查线索；自定义0..1440仅配置边界有效、单分钟[10,11)左闭右开、disabled即便合法窗口仍false。
- 本轮完整Rules491项通过（488+3），重建并实际运行Game112项通过，共603项本轮实际通过。
- 限制：仅VIP用卡的纯本地窗口时机，不能单独证明可用卡；未实现开关/窗口原始设置读取与验证标记、背包1008数量明确>0、服务端cardMap明确无生效VIP、其他线机会成本/实时时钟、未知/冷却/pending/持久账本/恢复、赠礼规则/单轮1次/失败30分钟、月花扫描购买或任何Game/Host/请求/发送/实机。Enabled字段不是生产开关，窗内true不授权用卡或任何VIP动作；默认关闭。

## 本轮新增（goal round 109）

- 新增 `VipTiming/VipUseCardEligibilityRules.cs`：`VipFactState Unknown0/No1/Yes2`、`VipUseCardEvidence(LocalMinuteOfDay, Bag1008Quantity?, ServerHasActiveVip, RequestsThisRun, PendingOrCooldownBlocks, CrossFeatureOpportunityCleared)`默认全部未知/零；`VipUseCardCandidateDecision(Eligible,Reason)`。纯合取，无读取、推断、证据验证或状态转换。
- Evaluate evidence null→evidence-missing；先复用VipTimingWindowRules窗口评估，策略坏/默认关闭/窗外按原因拒；RequestsThisRun<0或>=1→run-limit；Bag1008Quantity null→inventory-unknown、<=0→no-card；ServerHasActiveVip=Yes→already-active、非No（Unknown/未知枚举）→active-state-unknown；PendingOrCooldownBlocks true→pending-or-cooldown；CrossFeatureOpportunityCleared不精确Yes（Unknown/No/未知枚举）→cross-feature-opportunity-uncleared；全明确通过才Eligible true/further-checks-candidate。没有从本地时间推断到期、不把本地24小时当服务端事实。
- 新增3项Rules测试：默认策略disabled、窗外、坏窗口、evidence null、请求次数1/-1拒；库存null/0、已生效/未知或非法VipFact、pending-block拒；机会成本Unknown/No/未知枚举即使其它全过也拒。仅明确事实组合才候选。本轮规则约定机会成本布尔由调用方负责真实判断，不在本模块或跨功能账本内验证。
- 本轮完整Rules494项通过（491+3），重新构建并实际运行Game112项通过，共606项本轮实际通过。
- 限制：仅纯facts资格；未实现背包/服务端cardMap真实解析、其他VIP/花奖励在途检查、跨功能机会成本计算、持久pending/冷却/回执分类/恢复/每日礼包/月花购买、Game/Host/体征验/传输。Eligible与窗内不是想到、已用卡或可领礼包的证据，仍默认关闭且不构造请求/不发送。

## 本轮新增（goal round 110）

- 新增 `VipTiming/VipDailyGiftEligibilityRules.cs`：`VipGiftClaimHistory Unknown0/NeverClaimed1/ClaimedOnDate2`、`VipDailyGiftPolicy(bool Enabled=false)`、`VipDailyGiftEvidence(DateOnly LocalToday,VipFactState AuthoritativeVipActive,VipGiftClaimHistory ClaimHistory,DateOnly? ReceivedLocalDate,bool PendingOrCooldownBlocks)`、`VipDailyGiftEligibility(Eligible,Reason)`。纯判定不读系统时间/时区/同步，DayOnly由调用方按明确本地日给，不验证来源。
- Evaluate先policy null或未开→vip-gift-disabled（最早无论证据）；evidence null→missing；AuthoritativeVipActive必须精确Yes，否则No→not-active/Unknown或非法枚举→active-state-unknown；历史Unknown拒；ClaimedOnDate要求日期有值/不晚于LocalToday/不等于今日，null→receive-date-unknown、未来→invalid、今日→already-claimed-today，早于今日任意日可候选；NeverClaimed必须ReceivedLocalDate null，否则invalid；其它枚举invalid；最后PendingOrCooldownBlocks true→pending-or-cooldown，全过Eligible true further-checks-candidate。
- 不使用本地保存的24小时有效期来推断服务端生效；不以回包/本地余额推断，不调用赠礼接口/留账本。
- 新增3项Rules测试：默认策略关/ null disabled；开启后证据缺/权威No与Unknown或非法枚举拒；NeverClaimed无日期与上一日claimed均候选；今日/未来/缺日期/Unknown历史/NeverClaimed带日期/非法历史拒；pending/冷却阻即使有效，且极大DateOnly仅显式日期比较候选不读实际时钟。
- 本轮完整Rules497项通过（494+3），重新构建并实际运行Game112项通过，共609项本轮实际通过。
- 限制：仅调用方facts纯检查；未解析服务端cardMap/receiveTime/本地日时区/历史账本，不验证“未领”或权威生效来源；无持久pending/冷却、回执/结果分类/重试、用卡跨轮优先/每日礼包只可gift-only设置/机会成本/月花、Game/Host/真实请求或发送。Eligible只是内部进一步检查候选，不是可以领礼包或到账证明；功能默认关闭。

## 本轮新增（goal round 111）

- 新增 `VipTiming/MonthFlowerPurchaseEligibilityRules.cs`：`MonthFlowerPurchasePolicy(bool Enabled=false,long MaxPriceYuanbao=168,long? ExpectedFlowerId=null)`、`InitialHardPriceLimit=168`；`MonthFlowerLedgerStatus Unknown/Clean/ConfirmedOtherFlower/ConfirmedCurrentFlower/Pending/InFlight/Rejected/DeliveryUnknown/LockBusy/Corrupt`；`MonthFlowerPurchaseEvidence`（SnapshotFresh,FlowerId?,OfferPriceYuanbao?,OfferInSale,CurrencyIsYuanbao,BuyCount?,VipActive,YuanbaoBalance?,AttemptsThisCycle,LedgerStatus）与Eligibility。纯检查，不读设置/同步/价格/账本。
- Evaluate先policy null或上限<=0/>168或期望ID<=0→policy-invalid（即使disabled坏策略先拒）；未开→purchase-disabled。开启需：SnapshotFresh精确true；FlowerId正；可选ExpectedFlowerId精确匹配；OfferPrice正且<=调用MaxPrice（168含）与正元宝余额足够（等于可）；OfferInSale精确Yes；CurrencyIsYuanbao精确Yes；BuyCount非null精确0；VipActive精确Yes；余额非null/非负且>=price；AttemptsThisCycle精确0（负也拒）→further-checks-candidate。缺/未知/不符对应原因；不添加数量字段/多颗/其他商品。
- 账本门：Clean或ConfirmedOtherFlower允许继续内部资格；ConfirmedCurrentFlower→already-confirmed-current阻再买；Unknown/Pending/InFlight/Rejected/DeliveryUnknown/LockBusy/Corrupt/非法枚举都归ledger-not-clean-or-confirmed-other拒。Trust调用方给的账本枚举，不实际读锁/账本，不写pending。
- 新增3项Rules测试：默认关闭、null/零负上限/>168/期望ID非正invalid、关闭也先拒坏策略；证据缺/旧快照/null ID/价格零/余额缺/负；全部事实通过、168价与168余额等于可通过、高于调用上限/未售/非元宝/buyCount1或null/VIP未知/余额99/非法本周期次数逐一阻断；仅Clean/ConfirmedOther可候、ConfirmedCurrent专属原因，其它枚举全部阻断。本轮Rules完整500项通过（497+3），重建并实际跑Game112项通过，共612项本轮实际通过。
- 限制：仅调用方facts纯资格，不证明snapshotFresh来源或真实报价/币种/在售/VIP/余额/账本；不实现结束时间、换档/权益、价格配置动态上限（168为初始硬限）、购买数量/到账、月花自动规划/持久pending/锁/恢复/Host/真实 `gs.monthFlower.buy` 请求或发送。Eligible不是购买、扣费或到账授权，继续默认关闭。

## 已知边界

- `MyGardenWorld.Game` 是适配器项目，尚无生产宿主、真实网络会话、控制台入口；没有发过任何真实游戏请求。
- 没有长期运行的进程、没有运行中服务；所有测试都是本地短进程单元测试。
- 收藏已有纯规则 + `Game` 适配器 + `Host` 本地 SQLite 临时库测试；仍无真实发送器/同步经验与回包接入、独立耐久账本或实机验证，且三个单玩法注册尚不能共宿同一容器。
- 每日任务已有纯规则 + 仅单任务的 Game 适配器 + Host 本地 SQLite 临时库测试（默认禁用）；仍无真实发送/同步/回包错误提取、宝箱开关/动作、普通轮预算/冷却、独立分数估算或每日任务耐久账本；canonical 快照包装、uTime 时区/刷新语义与服务端真实回包仍待验证，四玩法注册不能共宿。
- 活动奖励仅有为紫打call 的只读扫描/默认禁用纯预检，没有任何持久尝试、发送、回包/到账、Game/Host 或实机；显式 trustedPeriod/attempt state 由调用方给出，纯函数无法保证它们真实可信。
- 经验保护仅有 decimal 阈值/无状态动作前判定、follow 安全阀纯分类与 follow 不可变状态转移/锁存/显式重布防纯记录；未接入任何业务线，也没有持久存储/重载、受信观察服务、protect/follow 完整联合状态机或估算/结算。默认 protect 0.5%、SafeToFollow、Followed 或未 breached 均不是运行时动作放行或全局保护已上线。
- 邮件目前有本地字段结构清单、只读排除、c_mail/c_rwd 模板投影、过期/估算线索与默认禁用纯快照预检（排序、无状态经验保护、预算剪裁）；仍不默认开启且不是派发许可：没有每封/全局失败冷却、持久尝试、写入前意图、发送/回执/到账确认、动态经验重查、Game/Host 或实机。
- 珍珠目前有每日免费的默认禁用纯预检（显式时区/日期、至多一个空参数建议）与无状态纯账本日期回执核验；无持久尝试/防重发、发送/配对 lazySync 流程、奖励库存核对、冷却、Game/Host 或实机，地块收取/雇佣/视频三条写线均未实现。

## 本轮新增（goal round 113）

- 新增 `VipTiming/MonthFlowerAttemptRules.cs`：`MonthFlowerPendingPhase None/Pending/InFlight/Unknown`；`MonthFlowerAttemptOutcome Confirmed/BusinessRejected/Unknown`；`MonthFlowerAttemptState(AttemptsThisCycle,ConfirmedFlowerId?,PendingFlowerId?,PendingPhase)`；`Transition(Accepted,Reason,State)`与静态`Empty`。仅纯内存状态机，不发送/不证明任何服务端事实。
- IsValid：次数非负；ConfirmedFlowerId null或正；无pending时phase必须None；有pending须正ID、AttemptsThisCycle精确1且phase Pending/InFlight/Unknown。不验证ConfirmedFlowerId与原本pending的因果，由调用方提供可信结果。
- Reserve：有效/正花ID，先PendingPhase阻（pending-blocks）再次数精确0阻（cycle-limit），已确认同花阻（already-confirmed-current）；ConfirmedOther允许下一花并保留Confirmed至新结果；消费一次并写Pending目标。MarkInFlight仅Pending→InFlight。Settle仅InFlight且合法结果：Confirmed置该Pending为ConfirmedFlowerId/清pending；BusinessRejected清pending但保留次数1与旧确认；Unknown保留目标与次数改phase Unknown；非法outcome拒且原state不变。
- RollToNextCycle：仅有效且无pending/phase None才Accepted清空为该模块Empty，可释放上周期确认与次数；Pending/InFlight/Unknown一律pending-prevents-roll。坏状态各入口state-invalid；空态MarkInFlight/非InFlight Settle均拒。所有失败返回Accepted=false与未改变的state（null以Empty呈现）。
- 3新Rules测试覆盖空态有效/Confirmed清pending/同周期阻/显式滚周期可再买；BusinessRejected消费保留但可滚，Unknown无论Reserve/Mark/Settle/Roll都阻；非法targets/次序/inconsistent pending/非法outcome与确认换花。本轮重建并实际完整通过Rules506（503+3）+Game112=618，0警告0错误。
- 限制：仍未实现真实月花请求/发送意图、证据读取与结果分类、耐久账本/独占锁/崩溃恢复或跨设备并发、时间周期来源与刷新重置、确认后实际到账/价格/VIP校验。Unknown是保守残留，不自动清理；内存Reserve不是发送授权。

## 本轮新增（goal round 114）

- 新增 `VipTiming/MonthFlowerAttemptCodec.cs`：`Serialize(MonthFlowerAttemptState?)→string`、`TryDeserialize(string?,out state,out error)`。v1确定性JSON仅5字段：version=1、attemptsThisCycle整数、confirmedFlowerId null/整数、pendingFlowerId null/整数、pendingPhase整数枚举；仅格式和内存状态，不证明回执。
- Serialize先调用MonthFlowerAttemptRules.IsValid；null/非法态抛ArgumentException，不输出看似有效JSON。TryDeserialize空白→json-empty；JsonDocument.Parse语法失败或数字超出可表示范围→json-invalid；根非对象、缺/多/未知/重复字段、整数字段错类型（字符串/小数）→schema-invalid；version可解析但非1→version-unsupported；pendingPhase范围必须0..3；然后调用IsValid，负次数、零确认/待处理ID、pending与次数/phase不一致→state-invalid。失败时state null、不抛。
- 新增3项Rules测试：五字段序列化精确文本与Empty/Pending/InFlight/Confirmed/BusinessRejected/Unknown往返；空/null/坏JSON/根类型/缺多重复未知字段/错类型；版本0/2/-1及超范围、语义非法次数/ID/pending形状和phase超范围；无效Serialize拒绝。修正fixture按语法/形状/语义错误分组。本轮重建并实际完整通过Rules509（506+3）+Game112=621，0警告0错误。
- 限制：仅纯编解码；未实现文件Store/显式路径/temp+Move/独占租约/版式升级或并发、不一致JSON的分类隔离/备份恢复；不读取也不印证真实到账/尝试/确认，无Game/Host接线或发送；消费和确认仍只存在调用方内存。

## 本轮新增（goal round 115）

- 新增 `Game/VipTiming/MonthFlowerAttemptFileStore.cs`：`MonthFlowerAttemptFileStatus Missing/Valid/Invalid`、`MonthFlowerAttemptFileRead(Status,State?,Error?)`、`MonthFlowerAttemptFileStore(string path)`与`TryAcquireExclusiveLease(out error)`、`MonthFlowerAttemptFileLease : IDisposable`。仅月花尝试内存JSON显式路径存储，不发送或分类真实回执。
- 构造拒绝空白路径并Path.GetFullPath保存；实例内lock保护Read/Write/租约。Read：File.Exists缺→Missing/null/null；成功严格codec→Valid/state/null；codec错→Invalid/null/真实错误码（如schema-invalid）；IO/权限异常→Invalid/null/read-failed。不把invalid当Missing/Empty，不自动覆盖坏数据。
- Write先ArgumentNull/严格Serialize验证（非法状态在创建目录/文件前抛ArgumentException），通过后创建父目录，以唯一同目录临时文件UTF8无BOM写、Move overwrite:true；finally尝试清临时文件；无fsync、同卷保证或崩溃自动恢复。Write本身不取得独占租约；可选`TryAcquireExclusiveLease`打开同路径+“.lock”的FileShare.None/DeleteOnClose并在dispose释放；合作者忙→null/lock-busy，权限→lock-unavailable。无等待/stale接管/跨主机锁；Read/Write不受租约强制拒绝。
- 新增2项Game真实临时目录测试：Missing/null、Reserve写入→新实例Valid reload、InFlight→Confirmed经文件重建阻止同周期再买、显式Roll→Empty→下周期Unknown残留阻止；第二：破坏JSON仍invalid且拒绝写不改原坏文本；非法状态在目录不存在时前抛；持有lease时同/另一实例再取均busy，释放后可取且无.lock/.tmp残留。
- 本轮构建并实际完整跑Game114项通过（新2项+原112）；仅Game变化，Rules509未改动也未重跑（上轮实跑通过），合并上轮后的当前测试集合为623。0警告0错误。
- 限制：缺Read→Decide→Write的独占租约协调器/对写后读验证/CAS重试；无fsync/断电后保证、跨进程真实竞态/锁失效恢复；无真实月花结果证据授权、自动证据分类或重试策略；无Game/Host组合、真实传输或发送。存储确认/未知不证明服务端到账，仍默认关闭。

## 本轮新增（goal round 116）

- 新增 `Game/VipTiming/MonthFlowerAttemptCoordinator.cs`：状态 `Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified` 结果含Status/Reason/State?。构造须具体store；公开Reserve(long)、MarkInFlight、Settle(outcome)、RollToNextCycle，复用Rules转移不重写规则。无请求构造/调度/发送。
- 每操作经`TryAcquireExclusiveLease`：取不到→Unavailable原锁错误/State null；Read Invalid→Unavailable codec错误/State null，绝不当Missing覆写；Missing→纯Empty，Valid需再次IsValid。纯转移拒绝→Rejected含原持久state，不写；Accepted→store.Write并再Read；仅回读Valid且Equals目标才Applied返回目标。
- Write IO/Unauthorized→PersistenceFailed `month-flower-attempt-persist-failed`、State null；写后回读异常/无效/不等→PersistenceUnverified `month-flower-attempt-persist-unverified`、State null；不自动重试，不宣称已持久。异常/未验证不算成功，调用方须先读回/处理而不能作发请求授权。
- 可选租约仅约束合作调用者，Read/Write不自动续锁/验证所有权；无fsync/掉电原子持久保证、锁超时/接管/失窃处理或高并发/跨进程压测。IO失败和回读失败分支只实现，未注入故障验证。
- 新增3项Game真实临时目录测试：持续跨新实例Reserve→阻挡再Reserve/Roll→InFlight→Confirmed→同周期限→显式Roll Empty→下周期再Reserve且无.lock/.tmp；Unknown重启后所有推进均Rejected且原state不变；无效版本坏文件Unavailable且原文本不变、非法目标/outcome不写、外部持租约时合作者Unavailable busy、释放后可Reserve。
- 本轮实际完整跑Game117通过（新3+原114）；Rules509未改动未重跑（上轮实跑），当前测试集合626；构建0警告0错误。
- 限制：仍仅本地尝试账本协调，未读取或印证真实`gs.monthFlower.buy`报价/余额/VIP/到货/回执，无证据→结果分类、自动恢复/崩溃扫描、锁租约超时、Host/Game实际注册、发送器或生产启用；默认关闭/不会把Reserve或Applied当发送/到账授权。

## 本轮新增（goal round 117）

- 新增 `VipTiming/MonthFlowerLedgerProjectionRules.cs`：`Project(MonthFlowerAttemptState? state, long? candidateFlowerId)→MonthFlowerLedgerStatus`。它只做已验证本地尝试状态到购买资格账本枚举间确定性映射，不读文件或真实服务器。
- 顺序：IsValid(state)失败（null、负次数、零确认、pending形状/ID/次数或枚举不一致）或候选ID null/非正→Unknown。Pending/InFlight/Unknown（DeliveryUnknown）按未决分类保留，不会压成Clean/Rejected；None相位后次数>1→Unknown。有ConfirmedFlowerId时与正候选相同→ConfirmedCurrentFlower，否则ConfirmedOtherFlower（次数0或1均如此）；无确认且次数0→Clean、次数1→Rejected。None相位次数>1未知。
- 结果只供资格判断：Pinning/InFlight/DeliveryUnknown/Rejected等经既有`MonthFlowerPurchaseEligibilityRules`仍阻断；ConfirmedCurrent专属阻断；Clean或ConfirmedOther才可能继续。不从本地确认推导服务器到账，不消除未知。
- 新增3项Rules测试：坏态/非法候选 Unknown；空→Clean、业务拒绝保留Rejected、确认同/异花映射；次数>1/无Pending却次数1确认未知；Pending/InFlight/Unknown不塌缩并接入购买资格阻断。本轮重建后分别完整实跑Rules512（509+3）、Game117（含协调器等原117）共629，0警告0错误。
- 限制：仅纯投影，不是证据分类器或权威状态读取；没有按时间/新登录/刷新规则解释真实结果或升级旧格式、没有撤销/失效/到账核验。不修改持久文件，不集成Game预检/旧规则自动接线、Host或发送；资格候选仍不是授权。

## 本轮新增（goal round 118）

- 新增 `Game/VipTiming/MonthFlowerPurchaseFilePreflight.cs`：`MonthFlowerPurchasePreflightResult(bool Evaluated,string? Error,MonthFlowerLedgerStatus LedgerStatus,MonthFlowerPurchaseEligibility? Eligibility)`与静态`Evaluate(policy,evidence,store)`。只读组合显式attempt文件与默认关闭购买资格；无写入/发送。
- store null→Evaluated false/`month-flower-attempt-store-missing`/Unknown/null。调用`store.Read()`：Invalid→false/codec错误/Unknown/null，不写不覆盖；Missing用Empty，Valid加载state并校验IsValid；唯一可信账本输入来自加载态+`evidence?.FlowerId`经`MonthFlowerLedgerProjectionRules.Project`。调用方提供的`evidence.LedgerStatus`完全被投影覆盖，伪造Clean不绕过已确认/未决，伪造坏也不无故阻断（仅使用投影）。
- 随后在证据副本写投影并调用既有`MonthFlowerPurchaseEligibilityRules.Evaluate`：缺少证据/默认关/旧快照/政策无效等由纯规则正常返回；Enabled false仍先返回purchase-disabled。Evaluated=true仅表示文件可读并完成纯资格判断（Eligibility可false），不是可以购买。Error仅文件/存储层不可评估；无证据时LedgerStatus=Unknown。
- 新增3项Game真实临时目录测试：Missing→投影Clean但默认仍disabled、显式开并通过、旧快照仍阻；持久Confirmed201对同花→ConfirmedCurrent阻、对其它202→ConfirmedOther且可候选、调用方标Clean或Corrupt不改变投影；坏shape→false/schema-invalid/Unknown/null/原文件保留、预留/在途/Unknown依次投影并阻断，null证据Unknown、Enabled true missing-evidence、默认disabled优先、store null不评估。修正类型名和null候选预期。
- 本轮构建并实际完整跑Game120通过（新3+原117）。Rules512未改动未重跑（上轮实跑），当前集合632；0警告0错误。
- 限制：无租约读取，可能与协调器写并发产生单次旧/新快照；文件读和纯判断及后续预留不原子，不预留库存、不保存资格结果/过期时间；不验证真实报价/币种/VIP/余额/快照来源。无真实回执/自动证据分类/恢复、无Game/Host实际策略注册或购买发送，默认关闭且候选非授权。

## 本轮新增（goal round 119）

- 新增 `Game/VipTiming/MonthFlowerGuardedReservation.cs`：`MonthFlowerReservationStatus Reserved/Ineligible/Unavailable/PersistenceFailed/PersistenceUnverified`，结果`MonthFlowerReservationResult(Status,Reason,State?,Eligibility?,ProjectedLedgerStatus)`；静态`Reserve(policy,evidence?,store?)`。仅默认关闭纯资格通过后才写一个pending预留；不发请求。
- 预检短路：policy null/无效上限/非正期望→Ineligible policy-invalid；disabled→purchase-disabled；evidence null→missing。对非null证据先把LedgerStatus置Unknown跑纯规则，其非ledger失败（旧快照/价格/余额/VIP等）均直接Ineligible而不取锁/不创建目录，保留对应Eligibility；仅ledger阻挡时才继续检查store并取租约。Enabled/坏证据不偷写。
- 防护路径：store null→Unavailable store-missing；TryAcquireExclusiveLease失败→Unavailable lock-busy/unavailable；Read Invalid→Unavailable具体codec错误不覆盖；Missing Empty、Valid IsValid。以evidence.FlowerId经Project推导（忽略调用方LedgerStatus），完整纯Evaluate；不Eligible→Ineligible返回加载state和原eligibility。后调用纯Reserve（仍可能因不变量拒绝→Ineligible）。
- 写阶段：仅接受转移写store，然后严格Read且状态Equals才→Reserved(reason reserved-in-memory,新Pending state,eligible,原投影Clean/ConfirmedOther)。IOException/Unauthorized→PersistenceFailed/null state；回读无效或不等→PersistenceUnverified/null；两者不自动重试不称成功。租约在整个读→判→写→回读保持并退出释放；其他合作者被拒。
- 新增3项Game真实临时目录测试：默认关/旧快照零目录文件；显式开+168价格/余额等值+调用方伪造Clean/Corrupt仍按实际Clean→Reserved且文件Pending、二次Ineligible Pending保持；持久InFlight/Unknown/Confirmed当前均覆盖调用方声明拒绝且文件字节不变；坏价格/余额/VIP/售卖/Count/快照/期望ID均不写；evidence/store null、坏版本文件不变、外部持锁busy不写、释放后本守卫Reserved且协调器可InFlight。
- 本轮重建并实际完整Game123通过（新3+原120）；Rules512未改动未重跑（上轮实跑），当前集合635；0警告0错误。
- 限制：Store Write没有fsync/掉电保证；未注入真实IO失败/回读失败故障测试，守卫仅合作者锁而非强制跨进程互斥；无真实报价/币种/VIP/余额/快照来源验证，不预留真实库存或保证扣费，无证据分类/自动恢复/Host注册/创建gs.monthFlower.buy或发送器。成功Reserved只是本地持久pending，绝非请求授权/到账，默认关。

## 本轮加固（goal round 120）

- `MonthFlowerAttemptRules.IsValid`收紧：AttemptsThisCycle只允许0或1；存在ConfirmedFlowerId必须次数1且ID正；存在pending必须次数1、ID正、phase为Pending/InFlight/Unknown；无pending时phase必须None。不再把次数2或“0次却已确认”视为合法内存态/可载入态。码仍保留次数>1投影Unknown作为保守兜底，但正常规则入口已拒绝此类状态。
- Reserve次序：无效态→花ID非正→pending阻→已确认同一花专属already-confirmed-current→其它次数非0 cycle-limit（确认其它花也是已消费周期，不能同周期重复尝试）→置Pending次数1。原Round113 fixture使用0次已确认其它花可继续Reserve，不符合一次/周期语义，已改为确认态1次并断言Reserve其它花cycle-limit；Round112及以后边界仍涵盖确认/拒绝/未知。
- 集成不信任调用方次数：`MonthFlowerPurchaseFilePreflight`与`MonthFlowerGuardedReservation`在把加载态投影为LedgerStatus的同时覆盖evidence.AttemptsThisCycle=state.AttemptsThisCycle。实际持久已消费1次（Confirmed其它花也如此）不再能凭伪造attempts=0候选；纯规则单独调用保持原先事实输入接口，只作纯分类。购买资格先周期次数再账本门，实际拒绝reason可由专属已确认变为cycle-attempt-limit，均不写。
- 显式文件Store写耐久加固：临时文件改FileStream `FileMode.CreateNew`+`FileOptions.WriteThrough`，写UTF8无BOM字节后`Flush(flushToDisk:true)`，再同目录Move替换；finally清理tmp。无目录fsync/掉电恢复保证、无跨平台掉电实测，不改读/租约/容错分类，仍仅合作调用者锁。
- 验证：修改Rules/Game生产代码后重建并分别完整实跑Rules512、Game123，共635项全通过，0警告0错误。本轮无新增Fact方法；扩展既有异常状态样例含Attempts=2与0次已确认，修正Preflight/Guarded测试期望为已消费周期的拒绝原因；真实临时目录/文件测试继续通过。
- 限制不变：仍非真实游戏读取/授权/传输；无证据分类、未验证扣费/到账、无请求构造或Host/发送器，无IO失败/掉电注入验证。收益是持久态更严格单调、调用方不能把已消费周期改回可用，不是实机证明；默认关。

## 本轮新增（goal round 121）

- 新域开始：`Cultivation/CultivationStartEligibilityRules.cs`与`CultivationRecvEligibilityRules.cs`及`CultivationFact Unknown/No/Yes`。独立默认关闭策略`CultivationStartPolicy(Enabled=false)`/`CultivationRecvPolicy(Enabled=false)`，`CultivationGateDecision(Eligible,Reason)`。只做调用方明确事实的纯候选检查，无配置读取/旧开关继承/请求。
- 开种费据`CultivationStartEvidence(FlowerId?,OrderRequiresMissingNewFlower,MaterialsSufficient,SnapshotFresh,ClockTrusted,NowUnixMs,AttemptsThisRound,AttemptsToday,PendingOrUnknownAttemptBlocks,FailureBlockedUntilUnixMs?)`。已公布旧数值常量为每轮1、每日3、失败冷却30分钟、滚动日窗24小时、成熟安全边际2分钟；这些仅常量/候选边界，不把理论成熟时间当实际成熟。
- 开种Evaluate顺序：policy null/disabled；evidence null；正flowerId；SnapshotFresh精确Yes；ClockTrusted精确Yes；订单明确缺少新花精确Yes；材料明确足够精确Yes；未决bool为真阻；次数负invalid；本轮>=1阻；今日>=3阻（等于2可候）；Now>0；blockedUntil非null须>0（0负unknown阻）；仍>now则失败冷却阻，等于now已解禁可通过；全过candidate。未知/No/非法枚举一律不当作满足。
- 接取`CultivationRecvEvidence(FlowerId?,SnapshotFresh,ServerObservedReadyToRecv,ClockTrusted,NowUnixMs,AttemptsThisRound,PendingOrUnknownAttemptBlocks,FailureBlockedUntilUnixMs?)`。默认关；需正ID、新鲜同步、受信钟、服务同步明确Ready精确Yes、无未决、次数非负且<1、正now、有效冷却且未阻塞；全过further-checks-candidate。未凭空设置未写入文档的每日接取额度/冷却数值，仅每轮1及30分钟失败冷却文档常量。
- 新增3项Rules测试：开种默认/缺值/坏ID/旧快照/未信钟/订单·材料No或Unknown；每轮/每日上下界、负次数、pending、0负冷却、冷却前阻/等于或已过可候、合法候选；接取默认/缺值/坏ID/三事实No或Unknown、未决/负次数/本轮上限/钟/冷却边界与候选。
- 本轮重建并分别完整实跑Rules515（512+3）与Game123，共638，0警告0错误。
- 限制：仅two条纯事实资格，不读取订单/同步/材料/时钟/账本；无配置/策略/持久尝试/跨轮预算/冷却落盘/业务结果分类/重试/待处理恢复。开种候选不证明订单缺少/材料足够，接取候选不证明成熟或到账；尚未实现培育Game/Host策略、命令执行器、真实`gs.cultivate.cultivate`/`gs.cultivate.recv`、或培育分享奖励写路径。游戏默认关，不能视为实机授权。

## 本轮新增（goal round 122）

- 新增 `Cultivation/CultivationFailureCooldownRules.cs`：`CultivationChainKind Start/Recv`仅用于说明两条链各自保存独立值（类型化值，无共享静态状态）；`CultivationFailureCooldown(long? BlockedUntilUnixMs)`、`CultivationCooldownTransition(Accepted,Reason,State)`。不包含真实时钟/配置/持久/网络。
- `Empty=null`有效；`IsValid`非null且until为null或正（0负非法）；`IsBlocked(cooldown?,now)`对null/非法值或now<=0一律true；有效时仅until>now阻，等于now视为到期不阻。纯查询不自动把旧until改null，留作诊断/证据。
- `RecordBusinessRejection(cooldown,now)`：仅有效状态且now>0接受；错误状态/时钟分别拒且State为原有效值或Empty兜底（非法值不以非法值冒充合法）。接受则now+30分钟与now加法溢出饱和long.MaxValue，并与已有until取更晚（重复拒延长，不允许缩短）。调用语义只限明确业务拒绝，不能用于Unknown/超时/成功。
- `RecordAuthoritativeSuccess(cooldown)`：有效值→Accepted/cleared/Empty；非法值→false/state-invalid/Empty。仅明确权威成功才清；过期本身不清，迟到成功可由调用方显式传成功。Start/Recv为各自独立实例，一方拒不影响另一方。
- 新增3项Rules测试：常量30分钟、null/零负/极小负非法、空态valid、无可靠时钟/非法状态阻、until前中后边界；首次/重复延长/更早now不回退/最大值饱和/坏钟不写/非法状态拒；过期保留、陈旧值不缩短、坏值成功拒绝、权威成功清空、Start/Recv独立。修正测试对无效值兜底State的期望。
- 本轮重建并分别实际完整跑Rules518（515+3）与Game123，共641，0警告0错误。
- 限制：仅纯值+显式调用规则；未实现Start/Recv耐久账本、两链分离存储/活动归属/账号身份校验、实际业务错误码分类器、回执证据确认；不会因Unknown自动进入冷却也不自动清理/重发，无持久原子写/恢复/Game/Host策略/发送。CultivationStart/Recv资格中调用方仍显式给FailureBlockedUntil；尚未自动接入此冷却值或账本，默认关，候选非授权。

## 本轮新增（goal round 123）

- 新增 `Cultivation/CultivationCooldownCodec.cs`：`CultivationCooldownLedger(CultivationFailureCooldown Start,CultivationFailureCooldown Recv)`、`IsValid`、`Serialize(ledger?)`、`TryDeserialize(json?,out ledger,out error)`。两条链独立值，所有验证仅格式/值不变量，不证业务拒绝/成功或实际时钟。
- v1 JSON严格3字段：version=1整数、startBlockedUntilUnixMs与recvBlockedUntilUnixMs各null或正long。Serialize先IsValid两链；null/任一零负→ArgumentException不输出。TryDeserialize空白→json-empty；JsonDocument语法错→json-invalid；根非对象、缺多未知重复字段、version非整数可表示、两个截止非null/整数范围→schema-invalid（超long整数字面量是可解析JSON数但TryGetInt64失败，因此归schema而不归语法）；version整数非1→version-unsupported；形态通过但零负截止→state-invalid；失败ledger null不抛。有效max long可往返。
- 新增3项Rules测试：空两链精确v1文本及非空往返/三字段；null/空/坏JSON/根类型/缺多未知重复字段/错类型/浮点/布尔/version1.0或字符串→形状报错；version0/2/-1拒、version溢出与截断值溢出形状拒、start/recv零负state-invalid、max long边界、无效Serialize拒。修正溢出期望归schema。
- 本轮重建并分别完整实际跑Rules521（518+3）与Game123，共644，0警告0错误。
- 限制：只纯编解码/两链值对象；无文件Store/显式路径/tmp+Move/独占锁/fsync/恢复、无账本状态转移或活动归属/账号验证、无实际冷却读取或自动接入Start/Recv资格、无真实业务失败/权威成功分类证据、无Game/Host策略/请求发送。默认关，不当作授权。

## 本轮新增（goal round 124）

- 新增 `Game/Cultivation/CultivationCooldownFileStore.cs`：`CultivationCooldownFileStatus Missing/Valid/Invalid`、`CultivationCooldownFileRead(Status,Ledger?,Error?)`、`CultivationCooldownFileStore(string path)`、`CultivationCooldownFileLease : IDisposable`与`TryAcquireExclusiveLease(out error)`。只显式存储两链纯冷却值，不读真实时钟/判定业务结果/发送。
- 构造拒绝空白路径，保存Path.GetFullPath；实例lock保护。Read Missing→null/无错误；Valid→严格codec账本；codec失败→Invalid/null/具体错误；IO/Unauthorized→Invalid/null/cultivation-cooldown-file-read-failed。不把Invalid当Missing/Empty，不自动清理/覆盖坏文件。
- Write先ArgumentNull+codec严格Serialize验证（无效在创建目录/文件前抛ArgumentException）；通过则创建父目录，`FileMode.CreateNew`临时文件同目录，WriteThrough+UTF8无BOM字节+Flush(flushToDisk:true)，再Move overwrite；finally清tmp。无目录fsync/掉电恢复实测、无自动回读验证。
- 可选TryAcquireExclusiveLease在同路径+“.lock”上FileMode.OpenOrCreate/FileShare.None/DeleteOnClose，成功返回lease，Dispose释放；同路径忙→null/lock-busy，权限→lock-unavailable。仅合作调用者，无等待/stale接管/强制拒绝Read/Write。写操作不自动获租约；没有读改写协调器。
- 新增2项Game真实临时目录测试：Missing独立域、仅Start保存/两链读回一致、权威清Start的解耦值写回读仍保留Recv；second坏版本Invalid具体错误不覆盖，非法Write在不存在时零目录/已有坏内容时原字节不变，空白路径拒；持lock时同/新实例busy、释放可取、Write在持锁期间依然能替换且有效，无.tmp/.lock残留。
- 本轮构建并实际完整跑Game125通过（新2+原123）。Rules521未改动未重跑（上轮实跑），当前集合646；0警告0错误。
- 限制：仅单文件冷却值存储；无双链独立锁/账本原子更新/掉电恢复/真实IO失败或并发压测；未接入CultivationCooldownRules业务拒/成功自动应用、实际业务错误提取或资格/冷却自动接线，无账号回归/证据、无GameHost策略/请求发送。文件里已有未来冷却仅是调用方保存的值，不代表真实业务拒绝。

## 本轮新增（goal round 125）

- 新增 `Game/Cultivation/CultivationCooldownCoordinator.cs`：状态`Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified`；`CultivationCooldownCoordinatorResult(Status,Reason,Ledger?)`；构造需具体FileStore。公开RecordBusinessRejection(CultivationChainKind,long now)/RecordAuthoritativeSuccess(chain)。只显式业务失败/权威成功调用，不读取回包自动分类/不选钟/不重试/不发送。
- 链非法（不在Start/Recv，含转型非法值）先Rejected chain-invalid/null无租约/无目录；其余用store可选TryAcquireExclusiveLease，失败Unavailable保留busy/unavailable且Ledger null。租约内Read：Invalid→Unavailable codec错误/null不覆盖；Missing→两条Empty；Valid用ledger再IsValid（cooldown-codec.IsValid），不合法不评估不写。选指定链current调用纯Rules转移。
- 纯拒绝（例如非正钟）→Rejected原因、Ledger为加载/Empty原值，不Write；接受后只替换该链，另一链/其他字段保持。next与ledger Equals（如缺失或已清空时幂等成功）→Applied原因且不写，不留临时文件/不创建账本；有变化才Write→Read并须Status Valid且完整账本Equals next才Applied(changed.State原因，next ledger)。
- Store IOException/Unauthorized→PersistenceFailed `cultivation-cooldown-persist-failed`/null ledger；写后Read Invalid/异常/不等→PersistenceUnverified `cultivation-cooldown-persist-unverified`/null ledger。均不自动重试，不宣称持久成功。退出释放租约；无fsync目录/掉电保证或自动恢复；IO失败/回读不符未注入真实故障测试。
- 新增3项Game真实临时目录测试：跨新实例Start拒写→Recv拒写互不影响→Start更晚当前钟延长但不缩短→Recv到期查询不阻且原值保留→显式清Recv只清该链并回读一致；非法链无目录，钟0不写Missing，幂等Start成功不建文件，已写拒后显式成功会清且重写；坏版本两个操作均Unavailable保留原字节，缺文件时持外部租约busy不写，释放后可写Recv并经新Store回读。修正测试“更晚”时间值以匹配取更长时间规则。
- 本轮重建并实际完整跑Game128通过（新3+原125）。Rules521未改动未重跑（上轮实跑），当前集合649；0警告0错误。
- 限制：仅单文件两链冷却值协调，不实现按账号/活动命名空间、两独立账本并发调度或崩溃恢复；仅合作调用者锁和最佳effort Flush(true)，无掉电持久保证/高并发压力/IO故障注入。没有真实业务错误/权威成功证据提取或映射，不根据超时/Unknown更新冷却；未将冷却值自动注入Start/Recv资格，无持久尝试/每日窗口账本、GameHost策略、请求签发或发送。人工提供业务拒绝/成功仍需真实来源验证，Applied只是本地操作，不是真实结果或授权。

## 本轮新增（goal round 126）

- 新增 `Game/Cultivation/CultivationCooldownReadOnlyPreflight.cs`：`CultivationCooldownPreflightResult(Evaluated,Error?,Chain,EffectiveCooldown?,Decision?)`、静态`EvaluateStart(policy,evidence?,store?)`与`EvaluateRecv(policy,evidence?,store?)`。只读组合显式双链冷却文件与默认关纯资格，不写、不取锁、不发送。
- store null→Evaluated false/Error cultivation-cooldown-store-missing/Chain命名/无冷却与Decision。store.Read Invalid→false保留codec具体错误（如state-invalid），不覆写文件；Missing→两链Empty；Valid再Codec.IsValid兜底。以所命名链EffectiveCooldown为实际冷却值。
- 对nonnull证据将FailureBlockedUntilUnixMs完全替换为Effective.BlockedUntilUnixMs（null=无历史冷却），调用既有Start/Recv纯资格；调用方伪造0/未来值不能改变持久冷却。Missing且幂等空不建目录/文件/.lock。policy默认关闭仍先由纯资格返回disabled；evidence null时传递null由纯资格missing。有效期/到期/显式权威成功清空按现有纯规则与协调器。
- 新增3项Game真实临时FS测试：Missing时默认关disabled、伪造未来冷却在启用后忽略为空且仍候选、Recv同理、无目录无.lock；持久Start业务拒按正确截止（999000+1800000=2799000）挡Start即便调用方null，Recv不相关并忽略其伪造0→候选，等于截止到期不阻且文件原值保留，显式成功清Start后两链空且候选；坏语义文件state-invalid Start/Recv不评估且原字节不变、store null不可评估、缺证据仍Evaluated true/Effective空/evidence-missing不建文件。修正截止算术与其它链空值断言。
- 本轮构建并实际完整跑Game131通过（新3+原128）；Rules521未改动未重跑（上轮实跑，仍为521），当前集合652；0警告0错误。
- 限制：不持租约读取，可能与协调器更新并发产生单次旧/新快照；只读资格与后续尝试/预算/待处理持久动作仍不原子，无自动预留或请求签发。仅读取本地人工保存的冷却值，不证明真实业务拒绝/权威成功；不验证快照/订单/材料/成熟/时钟的权威来源，无每日开种窗口/每轮跨调用账本、无自动冷却成功应用、证据分类、恢复、GameHost策略或发送。默认关，候选非授权。

## 本轮新增（goal round 127）

- 新增 `Cultivation/CultivationAttemptRules.cs`：`CultivationAttemptPhase Idle/Pending/InFlight/Confirmed/BusinessRejected/Unknown`；`CultivationAttemptOutcome Confirmed/BusinessRejected/Unknown`；`CultivationAttemptState(Kind,AttemptsToday,AttemptsThisRound,PendingFlowerId?,Phase)`、Transition(Accepted,Reason,State)与`Empty(kind)`。仅每条链/账号一个内存态，非跨链共享、非持久、不证回包真实。
- IsValid：Kind仅Start/Recv；今日/本轮次数非负；本轮0/1且<=今日；Start今日<=3；合法phase；Idle须本轮0且无pending；非Idle须本轮1；Pending/InFlight/Unknown须正pending花ID；Confirmed/BusinessRejected须pending null。拒绝null/非法Kind/计数/phase/pending形状。
- Reserve：有效且正花ID、Idle（任何终端/未决不能同轮再试）；Start今日>=3→daily-limit；今日int.MaxValue避免溢出→count-overflow；接受消费今日与本轮各1、置目标pending/phase Pending。MarkInFlight仅Pending→InFlight。Settle仅InFlight且合法outcome：Confirmed清pending留Confirmed；BusinessRejected清pending留BusinessRejected；两者保留本轮1/今日计数；Unknown留目标改Unknown；非法outcome拒且state不变。
- RollRound：仅有效且Idle/Confirmed/BusinessRejected且无pending→清本轮0与pending/phase Idle，保留今日数；Pending/InFlight/Unknown及BusinessRejected以外未决均unresolved-prevents-roll。RollDay：仅有效Idle且无pending→今日0/本轮0/Idle，保留Kind。终端状态须先RollRound。Unknown下Reserve/Mark/Settle/RollRound/RollDay全部拒绝且原态不变（不自动清理或重发）。
- 接取没有文档明确的每日上限，因此Recv仍计数但仅本轮至多1，不杜撰每日次数；开种按已记录旧常量每日3。没有基于实际时钟/滚动24小时自动判定：RollRound/RollDay是调用方显式声明，不能证明日期/周期真实，不把本地翻转当服务端重置。未实现按花去重/历史确认花列表/300条上限。
- 新增3项Rules测试：开种三轮模拟每天/轮消费及终态阻止重复→RollRound→第三天后daily-limit→RollDay可重新开种；业务拒留本轮占额且不可RollDay可RollRound，Unknown五项操作全阻并保值；接取连续五周期无杜撰每日限、无效目标/重复Mark/非在途Settle/非法outcome、十类非法状态结构与次数边界。修正测试参数/枚举定义后完整通过。
- 本轮重建并分别实际完整跑Rules524（521+3）与Game131，共655，0警告0错误。
- 限制：纯状态非持久/无codec文件Store锁/崩溃恢复；无真实时间源/账号/活动/周期边界，未自动接Start/Recv资格或冷却、无证据分类、无真实回执到账/发奖核验。开种待处理/确认未绑定订单或材料、接取未证明服务观察Ready；未实现Game/Host策略/请求构造/发送。Reserve/Confirmed仅本地，不是真实游戏授权。

## 本轮新增（goal round 128）

- 新增 `Cultivation/CultivationAttemptCodec.cs`：`Serialize(CultivationAttemptState?)→string`、`TryDeserialize(string?,out CultivationAttemptState? state,out string? error)`。v1确定性JSON仅6字段：version=1、kind整数、attemptsToday整数、attemptsThisRound整数、pendingFlowerId null/long整数、phase整数；只证JSON形状和AttemptRules.IsValid不变量，不证实际账号/周期/回执/到账。
- Serialize先IsValid；null/非法Kind/计数/phase/pending形→ArgumentException，不输出看似有效状态。TryDeserialize空白→cultivation-attempt-json-empty；JsonDocument语法错→-json-invalid；根非对象、缺/多/未知/重复字段、任何非整数（字符串/小数/布尔）、超出int32的version/kind/attempts/round/phase、pendingFlowerId非null/long整数、kind非0或1、phase非0..5→-schema-invalid；整数version非1→-version-unsupported；形状通过再CultivationAttemptRules.IsValid，负次数、本轮1超过今日、开种今日>3、Idle有本轮次数/有pending、非Idle本轮非1、未决phase无正pending、终态有pending等→-state-invalid。失败state null不抛。
- 新增3项Rules测试：两链全部六种相位及确认/拒/未知/显式RollRound往返、6字段计数/kind/phase和精确空/Recv InFlight JSON；空白/坏语法/根类型/缺多未知重复/错类型（字符串小数布尔）/越界枚举→schema分类；version0/2/-1版本拒，version溢出/浮点/整数值超int→schema拒，语义无效各种次数/pending/phase，Start今日3边界、Recv大合法today边界、超大pending整数拒、Serialize无效抛；修正测试表达式类型错误。
- 本轮重建并分别实际完整跑Rules527（524+3）与Game131，共658，0警告0错误。
- 限制：纯编解码，无显式路径文件Store/tmp+Move/独占锁/fsync/恢复/迁移；无尝试协调器/自动证据→结果映射/自动RollRound或RollDay、无账号与活动命名空间/时间源/订单材料同步读取；未把该状态接入Start/Recv资格或冷却。无GameHost策略/请求发送/到账确认，所有状态仍本地/默认关闭。

## 本轮新增（goal round 129）

- 新增 `Game/Cultivation/CultivationAttemptFileStore.cs`：`CultivationAttemptFileStatus Missing/Valid/Invalid`、`CultivationAttemptFileRead(Status,State?,Error?)`、`CultivationAttemptFileStore(string path)`、`CultivationAttemptFileLease : IDisposable`及TryAcquireExclusiveLease。仅显式尝试态文件存储，不推进/发请求/读时钟或证据。
- 构造拒绝空白路径并保存FullPath；实例lock保护。Read Missing→null/无错，Valid→codec State，Invalid→具体codec错误/`cultivation-attempt-file-invalid`；IO/Unauthorized→Invalid/null/`cultivation-attempt-file-read-failed`，不自动清理坏文件。Write先null校验+codec Strict Serialize（语义非法在创建目录前抛ArgumentException），通过再创建父目录、唯一tmp CreateNew/WriteThrough/UTF8无BOM/Flush(true)后Move overwrite，finally清理tmp。无目录级fsync/掉电实测/自动回读。
- TryAcquireExclusiveLease在同一路径+“.lock”上OpenOrCreate/FileShare.None/DeleteOnClose；同路径或新实例合作者忙→null/`cultivation-attempt-lock-busy`，权限→lock-unavailable；Dispose释放，无等待/stale接管。Read/Write不自动拿锁；无并发协调器。
- 新增2项Game真实临时目录测试：Missing、Start Reserve→File读回→InFlight→Confirmed读回保留占额阻再Reserve→RollRound→另轮Reserve/Unknown读回保留目标与今日2并阻Roll；非法空白/非法起始态在不存在目录时前抛，缺字段坏JSON Invalid schema-invalid/null不覆盖；带pending非法写不改坏字节；持有lease时同/新实例busy且Write仍可被调用并读回（不强制互斥），释放后新实例可获lease且无.lock/.tmp；Recv写读回计数1/1（不设日上限）。修正lease err断言。
- 本轮构建并实际完整跑Game133通过（新2+原131）；Rules527未改动未重跑（上轮实跑），当前集合660，0警告0错误。
- 限制：无尝试协调器/租约自动获取/写后回读/掉电恢复/故障注入；无真实账号/活动命名空间或时间源；无自动结算/回滚/证据分类，无把attempt接入资格或冷却、无GameHost策略或请求发送。文件记录仅是本地调用方保存态，不应拿它证明到账/权限；默认关闭。

## 本轮新增（goal round 130）

- 新增 `Game/Cultivation/CultivationAttemptCoordinator.cs`：状态Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified，结果Status/Reason/State?；构造需具体FileStore。公开Reserve(kind,flowerId)、MarkInFlight(kind)、Settle(kind,outcome)、RollRound(kind)、RollDay(kind)，复用AttemptRules不重写。仅每文件一链状态且Kind绑定，不自动发请求或分类回包。
- 非法Kind先Rejected kind-invalid/State null无目录无锁；其它用store可选OS独占租约。租约内Read：Invalid→Unavailable具体codec错误/null不覆盖；Missing按所请求kind的Empty；Valid要IsValid且state.Kind==kind，否则Unavailable kind-mismatch/State null（不能拿Recv操作Start文件）。
- 调用纯转移：拒绝→Rejected原因为纯原因、State为加载/Empty原值，不写（如缺文件MarkInFlight、未结算RollRound、非法目标/outcome）。接受且next.State Equals原state→Applied纯原因/原state，不写不建文件（缺失Empty的RollRound/RollDay幂等成功不创建）。改变才store.Write→Read并须Valid且Equals next.State才Applied返回next；IO异常→PersistenceFailed(persist-failed,null)，写后回读无效/不等→PersistenceUnverified(persist-unverified,null)，不重试不宣称成功。退出释放租约。
- 新增3项Game真实临时目录测试：Start Missing Reserve→新实例再次Reserve/Pending阻、Recv kind mismatch不可用且原文件不变→Mark/Confirmed→RollRound（今日保留1、本轮0）→第二轮Reserve/Confirmed→RollRound→RollDay今日0→新Store回读一致；Unknown五项操作全拒原state与文件内容不变；Recv Reserve→Confirmed?业务拒绝终态保占额、RollDay拒、RollRound→下轮Reserve今日2；非法kind零目录、空文件Mark拒不创建、Empty RollRound Applied不建文件、坏版本Unavailable原字节、busy不写释放后可Reserve且无.lock/.tmp。修正第二周期fixture需先MarkInFlight再Settle。
- 本轮构建并实际完整跑Game136通过（新3+原133）。Rules527未改动未重跑（上轮实跑），当前集合663；0警告0错误。
- 限制：无真实账号作用域/多链共文件/跨文件原子事务；RollRound/RollDay仍是调用方声明非时钟自动流转，不证真实服务端周期。无fsync目录/掉电持久化保证、真实IO故障/回读失败注入；仅合作者锁。没有真实回执证据→结果分类器、不自动接资格/冷却、无冲突恢复、GameHost策略/请求构造/发送器。本地确认/业务拒绝状态不代表真实到账或官方拒绝，默认关，不可当作发请求授权。

## 本轮新增（goal round 131）

- 新增 `Game/Cultivation/CultivationAttemptReadOnlyPreflight.cs`：`CultivationAttemptPreflightResult(bool Evaluated,string? Error,CultivationChainKind Chain,CultivationAttemptState? State,CultivationGateDecision? Decision)`，静态EvaluateStart(policy,evidence?,store?)与EvaluateRecv。只读组合显式尝试文件与已有默认关闭纯资格，不写/不预订/不取锁/不发送。
- store null→Evaluated false/`cultivation-attempt-store-missing`/无State或Decision；Invalid→false具体codec错误不覆写；Missing→对应kind的AttemptRules.Empty；Valid需IsValid且Kind匹配，否则Unavailable式not evaluated/`cultivation-attempt-kind-mismatch`。状态保持原样供诊断。
- 对nonnull证据覆盖AttemptsThisRound=state.AttemptsThisRound，PendingOrUnknownAttemptBlocks=(state.PendingFlowerId is not null)；Start另覆盖AttemptsToday=state.AttemptsToday（Recv不设每日上限仍保留证据原有无用today字段）。其余如订单/材料/新鲜快照/受信钟/失败冷却仍由调用方证据输入→本模块并未自动组合冷却文件或权威同步。策略默认关闭由纯资格返回disabled；Evidence null时传null（仍可完成文件读取Evaluated但missing）。
- 文件缺失为空Idle时调用方伪造Attempts=1/Today3/pending=true均被覆盖，因此可进入纯候选（但不发送、不预留）；持久Pending或InFlight的pending ID非null→pending-blocks；持久Confirmed清pending但本轮1→round-limit；RollRound后本轮0、今日保留1→可候选；Unknown持久→pending-blocks且RollRound仍被Attempt Coordinator拒绝。
- 新增3项Game真实临时目录测试：Missing默认关disabled、启用伪造次数/pending被忽略候选、Recv同理且无目录锁；Start/Recv持久生命周期覆盖调用方伪0→pending阻→Confirmed轮限→RollRound后候选（今日1）及Unknown阻；坏JSON Evaluated false/不覆盖、Kind mismatch不评估、store null、证据null仍读态并missing。修正fixture目标ID期望。
- 本轮构建并实际完整跑Game139通过（新3+原136）；Rules527未改动未重跑（上轮实跑），当前集合666；0警告0错误。
- 限制：读取不持租约，可能与协调器写并发形成旧快照；读取→资格→未来预留/冷却更新不原子、不自动预留/不签发请求。只读本地持久尝试不能证明真实账号/时钟/回执；RollDay/RollRound仍调用方声明不自动触发。失败冷却仍由调用方显式给，不自动合并冷却文件预检；无真实证据分类/到账、每日滚动24h自动计算、账号命名空间、故障注入/掉电恢复、GameHost接线或发送。默认关候选非授权。

## 本轮新增（goal round 132）

- 新增 `Game/Cultivation/CultivationComposedReadOnlyPreflight.cs`：`CultivationComposedPreflightResult(bool Evaluated,string? Error,Chain,AttemptState?,EffectiveCooldown?,Decision?)`、静态EvaluateStart/Recv(policy,evidence?,attemptStore?,cooldownStore?)。只读顺序组合两份显式文件与既有默认关纯资格；不写、不取锁、不预留、不发送。
- Start流程：先`CultivationCooldownReadOnlyPreflight.EvaluateStart`读取冷却，失败则立即false保留具体Error，attempt/effective/decision均null，不继续读取attempt。成功则不论policy关闭与否以EffectiveCooldown替换证据FailureBlockedUntilUnixMs，再调用`CultivationAttemptReadOnlyPreflight.EvaluateStart`（它按加载态覆盖本轮/今日次数与pending）。attempt失败则false具体Error/null AttemptState/Decision，但保留已验证EffectiveCooldown供诊断。均成功true/null/链/AttemptState/EffectiveCooldown/Decision。Recv对称独立取Recv链冷却与Recv尝试。
- 因此调用方不能凭伪造旧冷却或零次数候选；默认关闭仍disabled，缺失冷却=null、损坏不含糊；Start冷却仅挡Start不挡Recv；期限等于now已过期即不阻；Confirmed占本轮，RollRound后清本轮但今日仍1、每日上限仍生效。两份读取顺序非原子，可能混合两个时点状态；未预留任何库存/请求。
- 新增3项Game真实临时目录测试：双缺失+调用方伪造次数/未决/冷却、默认关与显式开候选、Recv候选，零目录文件；持久Start冷却2_799_000仅Start阻，Recv忽略其伪造未来可候；持久Start Confirmed且到期时round-limit，RollRound后候选且今日1；坏冷却state-invalid最先停不读attempt，坏attempt schema-invalid保留冷却但无决策且不覆写，Kind不匹配、attemptStore null、cooldownStore null各自Error。修正冷却最终截止算术期望。
- 本轮构建并实际完整跑Game142通过（新3+原139）；Rules527未改动未重跑（上轮实跑），当前集合669；0警告0错误。
- 限制：两文件/两文件间无共同租约或原子快照，另一调用者可在读取间隙更新；仅合作者锁、无自动预留/写回/签发。冷却与尝试仅本地显式保存值，不证明真实业务拒绝/权威成功/同步Ready或到账；无自动证据分类、自动周期/冷却变更、高并发压力/IO故障/掉电恢复、账号活动作用域、GameHost策略/请求或发送。默认关，候选非授权。

## 本轮新增（goal round 133）

- 开始新域 `Rules/WeeklyRewards/WeeklyGrowthRewardEligibilityRules.cs`：`WeeklyRewardFact Unknown/No/Yes`、四个独立默认关Policy（WeeklyActivityRewardPolicy/ScoreBoxRewardPolicy/SysLevelRewardPolicy/RoadNodeRewardPolicy Enabled=false）、各独立Evidence与`WeeklyRewardDecision(Eligible,Reason)`。只纯调用方事实检查，不读同步/配置/时钟/账本，不发送。
- 四族顺序均policy null→policy-invalid/missing（各族policy-missing）、未启用→disabled、evidence null→missing；显式开启后目标ID或GradeIndex正/非负、阈值正；ConfigKnown与LedgerKnown必须精确Yes（未知/No/非法枚举拒）；AlreadyClaimed必须精确No（Yes/Unknown/非法拒）；PendingBlocks=true阻；未达阈值/等级阻。
- 周活跃：正TaskId、正Threshold、Activity非null非负；Activity>=Threshold含边界才候。积分宝箱：GradeIndex是零基下标，0合法，负/null拒；正Threshold、Score非负且>=Threshold才候；未用其它族值替代。系统等级：ClassId/LevelThreshold/MaxLevel正、CurrentLevel明确非负，先验threshold<=MaxLevel，再CurrentLevel>=threshold且MaxLevel为正，未知CurrentLevel拒；不推断等级或客户端外档。成长节点：NodeId/NodeLevel正；显式RoadProgress与AccountLevel任一出现负值即invalid；优先RoadProgress，只有为null才回退非null AccountLevel，两者皆null→progress-unknown；current>=NodeLevel含边界才候。
- 新增4项Rules测试：每周默认/缺值/ID阈值活动边界/配置账本未知/已领/未领未知/pending；宝箱零Index合法/负null拒/阈值分数边界/类型事实/pending；等级等于门槛及max合法、CurrentLevel缺或负拒、低于或高于max拒、目标ID与配置/账本/已领/pending；节点回退账号、优先road低分挡、两源未知拒、任一负拒、边界/已领/pending。
- 本轮重建后分别实际完整跑Rules531（527+4）与Game142，共673，0警告0错误。
- 限制：仅到达型领取的纯事实门；无真实配置表/同步字段结构解析、无响应账本、被领记录/数组语义验证/周重置边界/等级可见来源校验/奖励内容或经验排除的真实检查。无持久pending/回执到账验证、无冷却/顺序队列/跨族共享账本，无Game/Host策略、命令/发送器。Candidates不构造`gs.taskWeek.recv`/`gs.roadGrow.recvBox`/等级请求，四族默认关非实机授权；未修改其它通用文档。

## 本轮新增（goal round 134）

- 新增 `WeeklyRewards/WeeklyRewardActionIdentityRules.cs`（文件内类型WeeklyRewardActionIdentity/Kind）：`WeeklyRewardActionKind WeeklyActivity/ScoreBox/SysLevel/RoadNode`；身份字段`Kind,AccountScope,WeeklyTaskId?,BusinessWeekKey?,GradeIndex?,Classify?,Level?,RoadNodeId?`；唯一静态IsValid。结构记录相等供未来账本作键，不产生请求字段或发送。
- IsValid：identity非null且AccountScope非null/非空白（不trim、不推断规范化）；Kind合法且严格仅对应族字段非null，其余全部null。WeeklyActivity：WeeklyTaskId>0与BusinessWeekKey非空白；ScoreBox：GradeIndex>=0（0合法零基）；SysLevel：Classify>0且Level>0（两字段正，绝不拿index/门槛混用）；RoadNode：RoadNodeId>0。无效null/空/空白/未知枚举/缺字段/跨族多余字段都false。
- AccountScope与BusinessWeekKey是调用方不透明命名空间：IsValid不认证账号、不生成/解析本地周、不校验长宽上限或Unicode规范化；仅按原值区分字符串（ANo deny:前导/尾随空白账户只要非全部空白也接受并作为不同key）。分类Classify正整型；Level为文档意义等级数。此身份本身不证明配置/进度/未领或授权，仍须与前面纯资格组合由未来调用方保证。
- 新增3项Rules测试：四族合法形状与0索引/字段值/相等性/不互等；null与空白账号、未知/负Kind、各正字段缺失零负、空白周键、跨族注入字段（周任务ID/周键/Classify/Level/RoadNodeId等）全拒；同账号不同周/任务/分类等级/节点ID、不同账号、opaque范围空白差别形成不同身份，重复构造记录相等。
- 本轮重建后分别实际完整跑Rules534（531+3）与Game142，共676，0警告错误。
- 限制：仅纯结构身份校验/值相等，不是防碰撞序列化编码、CRC/哈希、严格字段解析器或持久store codec；未实现data-driven account scope来源/认证、本地周一零点周算法/跨周失效审计、scoreBox轮后重读顺序、四族耐久账本/尝试防重/原子翻转、真实已领recvMap/gradeRecord/lvlRwds配置/账本证据核验、奖励内容经验门、GameHost策略或任何gs请求构造/发送。默认关闭状态未变，身份通过绝非授权。

## 本轮新增（goal round 135）

- 新增 `WeeklyRewards/WeeklyRewardActionCooldownRules.cs`：`WeeklyRewardActionCooldown(WeeklyRewardActionIdentity Identity,long? BlockedUntilUnixMs)`、`WeeklyRewardCooldownTransition(Accepted,Reason,State?)`、`Empty(identity)`（null抛ArgumentNullException，不核对合法；IsValid才核对）。常量`MaxClaimsPerRound=5`、`FailureCooldownMs=600000`（10分钟，来自文档W-11；本轮只定义常量，无轮预算状态机）。
- IsValid＝非null冷却、Identity有效（结构身份规则全检查）、until null或正。IsBlocked：非法冷却/null/now<=0一律true；有效时until>now才阻，等于now到期不阻。查询不改值不自动清。本值仅一个账号内一个具体动作身份；Start/Recv式跨动作独立由调用方保存多个值，不跨任务/类型/账号继承。
- RecordBusinessRejection：非法状态→false/state-invalid/null（不复制非法态）；非正now→false/clock-invalid保留有效原值。有效则now+600000饱和long.MaxValue并与已有until取更晚，不改Identity，接受返回新值。仅明确业务拒绝才能调用，不能把超时/Unknown/成功当拒绝。未知应保持其他pending机制，本轮没有实现该持久pending。
- RecordAuthoritativeSuccess：有效冷却→true/cleared返回同Identity且until null；非法→false/state-invalid/null。过期本身不自动清，仍须显式权威成功；丢弃该动作cooldown值由未来存储/查询决定，本模块不删除。
- 新增3项Rules测试：常量/null/合法身份与正until/坏身份/零负until/坏钟/阻断前中后；首次10分钟、重复取晚延长、更早now不回退、饱和max、坏钟不写、坏状态拒绝null；过期原值保留、显式成功清同Identity含box身份、不同任务及类型值互不相等独立。修正box合法成功预期。
- 本轮重建后分别实际完整跑Rules537（534+3）与Game142，共679，0警告0错误。
- 限制：仅纯逐动作冷却值；未实现每轮全局5次预算状态/原子计数、全动作账本/持久映射、真实时钟/账号/业务错误分类或权威成功证据自动提取；不计入其它享益/冷却或冲突动作。无codec/FileStore/协调器、无自动接入四族资格、无真实回包证据/到账/经验内容保护、无GameHost策略/发送。默认关，冷却值非授权。

## 本轮新增（goal round 136）

- 新增 `WeeklyRewards/WeeklyRewardRoundBudgetRules.cs`：`WeeklyRewardRoundPhase Ready/Pending/InFlight/Unknown`、`WeeklyRewardRoundOutcome Confirmed/BusinessRejected/Unknown`、`WeeklyRewardRoundState(AttemptsStarted,ActiveAction?,Phase)`、Transition与静态Empty。仅单个账号轮内纯内存预算，不含账号字段/时间范围/持久。
- IsValid：次数0..5；合法phase；Ready须active null（次数0空态或已用若干格）；Pending/InFlight/Unknown须次数>0且ActiveAction通过结构身份规则。非法null/次数越界/enum/phase与active不匹配/坏身份无效。拒绝辅助对无效state返回Empty，不把坏态当结果；有效state拒绝原样返回。
- Reserve：有效状态+有效动作身份，仅Ready且active null（Pending/InFlight/Unknown→pending-or-unknown-blocks），次数>=5→round-limit；接受次数+1、记录该action、Pending。MarkInFlight仅Pending→InFlight。Settle仅InFlight且合法outcome：Confirmed或BusinessRejected清active为null、Phase Ready、保留已消费次数（业务拒绝不返还额度）；Unknown保留action/次数仅改Unknown。非法outcome→outcome-invalid原有效状态不变。
- Pending/InFlight/Unknown不能再Reserve；Unknown下Mark/Settle/Roll皆拒且保值，不自动重试/清空。RollToNextRound仅有效Ready且active null→Empty；满载5次仍Ready显式滚新轮才清0，不基于时间自动判断。失败冷却10分钟/身份独立未自动合并在本状态，调用方另用ActionCooldown等规则；同轮业务拒后是否可同身份再试须由外部冷却/真实证据约束，状态机本身只计次数不记已试集合。
- 新增3项Rules测试：交替确认/业务拒消耗5格（A/B/C/D/另一A任务）每步Reserve/Mark/Settle，次数到5拒绝、显式Roll后可再Reserve；pending阻新Reserve/Roll、只Pending可Mark、只InFlight可Settle、未知保留原action阻四项推进、非法outcome原样拒；null/无效动作Reserve不耗预算、empty各操作拒、重复Mark/非InFlight、十类坏状态拒且Roll返回Empty、满5 Ready可Roll。修正测试构造与拒绝坏态归一。
- 本轮重建后分别实际完整跑Rules540（537+3）与Game142，共682，0警告0错误。
- 限制：仅纯轮内状态，无持久/原子并发存储/codec、无跨调用真实轮来源/账号锁和重置审计、无账号内多动作真实映射。不自动查询四族资格或失败冷却，不实现W-06周活跃后重读再算顺序的实际编排；无证据分类/被拒冷却自动应用/到账确认、无真实帐本或奖励经验检查、无GameHost策略/请求发送。本地Confirmed只清预算pending，不代表服务端或到账；Reserve不是授权。

## 本轮新增（goal round 137）

- 新增 `WeeklyRewards/WeeklyRewardRoundBudgetCodec.cs`：`Serialize(WeeklyRewardRoundState?)`、`TryDeserialize(string?,out state,out error)`。v1 JSON仅4外层字段：version=1、attemptsStarted整数、phase整数0..3、activeAction null或8字段结构身份对象（kind整数0..3、accountScope string/null、weeklyTaskId/classify/level/roadNodeId long/null、businessWeekKey string/null、gradeIndex int/null）。仅形状/内存不变量，无实际账号/轮/到账/权限证据。
- Serialize先RoundBudgetRules.IsValid；null/非法态抛ArgumentException。字符串用JsonSerializer转义，数字用InvariantCulture，activeAction null时字面null。TryDeserialize空白→weekly-round-json-empty；语法错→-json-invalid；根非对象/缺多重复未知字段、外层类型错/越界phase、嵌套异步对象任缺多未知重复错类型（字符串当数字/null当字符串规则）或结构身份IsValid失败→-schema-invalid（因此嵌套跨族字段/空白账号/零任务等是schema，不是外层state）；整数version非1→-version-unsupported；最后RoundBudgetRules.IsValid失败（负次数、>5、Ready带action、非Ready空action/次数0、外体phase与active不一致）→-state-invalid。失败state null不抛。
- 新增3项Rules测试：Empty/四种phase/待处理身份精确4外层/8内层字段往返与确定性文本（Empty/Pending）；空白/坏语法/根类型/缺多重复/错类型/嵌套未知重复/跨字段长度/gradeIndex bool等schema；版本0/2/-1/溢出/浮点，外层未达状态与嵌套不合法分schema/状态；Serialize null/负次数/Ready带Pending身份抛。修正测试数组语法、跨族fixture重复字段及嵌套identity错误分类。
- 本轮重建后分别实际完整跑Rules543（540+3）与Game142，共685，0警告0错误。
- 限制：纯编解码，无显式路径FileStore/tmp+Move/独占锁/fsync/恢复、无持久轮账本/跨调用实际账号；identity嵌套资源路径字符串仅数据不认证来源，不证明周范围/授权。无自动预算/冷却/资格联动、真实回执证据或到账、GameHost策略/请求发送。默认关，解码成功非授权。

## 本轮新增（goal round 138）

- 新增 `Game/WeeklyRewards/WeeklyRewardRoundBudgetFileStore.cs`：`WeeklyRewardRoundBudgetFileStatus Missing/Valid/Invalid`、`WeeklyRewardRoundBudgetFileRead(Status,State?,Error?)`、显式构造路径、`TryAcquireExclusiveLease(out error)`与`WeeklyRewardRoundBudgetFileLease : IDisposable`。仅轮预算纯状态文件存储，不推进阶段/不写入动作结果/不发送。
- 构造拒空白并保存FullPath；实例lock保护。Read Missing→null无错；Valid→BudgetCodec严格状态；codec错→Invalid具体错误（例如json-invalid）不覆写；IO/Unauthorized→Invalid/null/`weekly-round-file-read-failed`。不把Invalid当Empty或自动删清。
- Write先ArgumentNull+Codec.Serialize校验（Bad状态在创建目录之前抛ArgumentException）；有变才写一般语义：无效不写，有效甚至Equals仍可重写（无幂等优化）。通过创建父目录，同目录`.filename.Guid.tmp`用FileMode.CreateNew/FileOptions.WriteThrough写UTF8无BOM字节并Flush(flushToDisk:true)，Move overwrite；finally清tmp。无目录fsync、掉电恢复实测、自动回读。租约（同路径+“.lock”/OpenOrCreate/FileShare.None/DeleteOnClose）合作调用者互斥，忙→lock-busy、权限→lock-unavailable；无等待/stale接管，Read/Write不受其强制规范，Write不自动取锁。
- 新增2项Game真实临时目录测试：Missing→Ready Empty写读；Reserve(A任务周身份)经新实例读回→MarkInFlight→Unknown保存/回读保留1次active原身份且Reserve别的积分箱与Roll拒绝；经仍在途状态结算BusinessRejected读回保留1次/active null→写入5次Ready上限读回并Reserve拒；无.tmp/.lock残留。空白路径/非法次数6/Pending无active/Ready带action分别被拒且不建目录改坏内容；有坏JSON后缀extra读回json-invalid则不覆；持有lease同/新实例busy且合作Write仍可替换并读回，释放后可获取且无.lock/.tmp。
- 本轮构建并实际完整跑Game144通过（新2+原142）；Rules543未改动未重跑（上轮实跑），当前集合687；0警告0错误。
- 限制：只显式路径单文件预算存储，未实现协调器/租约自动获取/写后回读/跨轮锁恢复/原子账号注册；无真实轮开始/周一零点账号校验、无实际轮结束自动Roll、无持久多动作/冷却账本、无真实回执或到账证据、无自动决策/资格/预算接线、无GameHost策略/请求发送。BudgetCodec shape/身份值合法不代表真实账号/轮/权限，默认关。

## 本轮新增（goal round 139）

- 新增 `Game/WeeklyRewards/WeeklyRewardRoundBudgetCoordinator.cs`：状态`WeeklyRewardBudgetCoordinatorStatus Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified`、`WeeklyRewardBudgetCoordinatorResult(Status,Reason,State?)`；构造需具体FileStore。公开Reserve(action?)、MarkInFlight()、Settle(outcome)、RollToNextRound()，只显式调用纯状态规则，不读时钟/证据/发请求。
- 每操作TryAcquireExclusiveLease（忙/unavailable→Unavailable原因/null state）；租约内Read Invalid→Unavailable具体codec错误/null不覆盖；Missing→Empty；Valid需IsValid。纯转移拒绝→Rejected纯原因、State加载/Empty原值不改文件。接受且next State Equals current→Applied原因/原state不写，不创建预算文件（Missing Empty的RollToNextRound幂等成功）。只有有变化才Write→Read并须Valid且Equals next才Applied返回next。

## 本轮新增（goal round 140）

- 新增 `WeeklyRewards/WeeklyRewardActionCooldownCodec.cs`：`Serialize(WeeklyRewardActionCooldown?)`、`TryDeserialize(string?,out cooldown,out error)`。归属单个有效结构身份（四族字段与opaqueAccountScope/BusinessWeekKey）和其失败冷却截止；仅编解码不证明真实拒绝或权限。
- v1严格3外层字段version=1整数、blockedUntilUnixMs null或正long整数、activeAction必为8字段结构身份对象（kind0..3、accountScope、weeklyTaskId、businessWeekKey、gradeIndex、classify、level、roadNodeId）。JsonSerializer转义字符串保留原opaque值/Unicode，数字Invariant，Identity规定字段可为null但最终结构IsValid。

## 本轮新增（goal round 141）

- 新增 `Game/WeeklyRewards/WeeklyRewardActionCooldownFileStore.cs`：`WeeklyRewardActionCooldownFileStatus Missing/Valid/Invalid`、`WeeklyRewardActionCooldownFileRead(Status,Cooldown?,Error?)`与显式构造、`TryAcquireExclusiveLease(out error)`、`WeeklyRewardActionCooldownFileLease : IDisposable`。仅单个结构身份绑定的逐动作冷却值持久容器，不追加多动作集合/不调用业务规则、不读取真实时钟。
- 构造拒绝空白保存FullPath，实例lock保护。Read Missing null/无错；Valid严格Codec解析冷却；Invalid保留具体codec错（本测syntax后缀→json-invalid）不覆写；IO/Unauthorized→Invalid/null/`weekly-cooldown-file-read-failed`，不当Missing/Empty自动清理。

## 本轮新增（goal round 142）

- 新增 `Game/WeeklyRewards/WeeklyRewardActionCooldownCoordinator.cs`：状态`WeeklyRewardCooldownCoordinatorStatus Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified`，`WeeklyRewardCooldownCoordinatorResult(Status,Reason,Cooldown?)`。构造(store, expectedIdentity)：store null抛ArgumentNullException，无效/null身份抛ArgumentException；单文件只协调一个期望身份。
- 方法RecordBusinessRejection(nowUnixMs)、RecordAuthoritativeSuccess()，均先取得store可选OS独占租约；忙→Unavailable锁原因/null；Read Invalid→Unavailable具体codec错误/null不覆写；Missing→该期望身份Empty，Valid需ActionCooldownRules.IsValid；随后Cooldown.Identity必须结构Equals期望Identity否则Unavailable `weekly-cooldown-identity-mismatch`/null，不能拿别的任务/类型/账号周文件写。

## 本轮新增（goal round 143）

- 新增 `WeeklyRewards/WeeklyRewardAdmissionRules.cs`：`WeeklyRewardAdmissionDecision(bool Admissible,string Reason)`与静态Evaluate(action?,budget?,cooldown?,long nowUnixMs,eligibility?)。纯最后候选门，联合已有四族Eligibility、该动作冷却值、轮预算和可信时间；不读取文件/时钟、不写、不预留、不构造请求。
- 检查顺序：动作结构身份有效→冷却规则有效→冷却Identity与动作记录精确相等（不同任务/类型/账号或opaque周键均mismatch）→预算规则有效→now>0→ActionCooldownRules.IsBlocked（非法已前置，until>now阻、等于now不阻）→预算必须Ready且ActiveAction null（Pending/InFlight/Unknown均阻）→已启动次数<5→eligibility非null→Eligibility.Eligible精确true。全部才Admissible further-checks-candidate，否则各专属reason。

## 本轮新增（goal round 144）

- 新增 `WeeklyRewards/WeeklyRewardActionBindingRules.cs`：四个纯静态MatchesWeeklyActivity/MatchesScoreBox/MatchesSysLevel/MatchesRoadNode(action?,evidence?)返回bool。将动作身份映射到对应到达型奖励证据的目标字段；绑定不是资格或请求权限。
- 共同条件evidence非null、action经结构身份规则有效、Kind对应族；周活动要求evidence.TaskId>0且action.WeeklyTaskId==TaskId；积分箱evidence.GradeIndex>=0且action.GradeIndex==GradeIndex（0合法）；系统等级要求evidence.ClassId/LevelThreshold均>0且action.Classify==ClassId、action.Level==LevelThreshold两字段分别匹配；节点evidence.NodeId>0且action.RoadNodeId==NodeId。

## 本轮新增（goal round 145）

- 新增 `Game/WeeklyRewards/WeeklyRewardAdmissionFilePreflight.cs`：`WeeklyRewardAdmissionFilePreflightResult(bool Evaluated,string? Error,Budget?,Cooldown?,Eligibility?,Admission?)`与静态EvaluateWeeklyActivity/EvaluateScoreBox/EvaluateSysLevel/EvaluateRoadNode(policy,evidence?,action?,now,budgetStore?,cooldownStore?)。只读组合四族之一纯Eligibility+ActionBinding+预算文件+冷却文件+显式now→纯AdmissionRules。无写/取锁/预留/发送。
- 每方法先算对应Eligibility。若evidence非null，调用该族Matches验证action绑定其正目标，不匹配→false/`weekly-admission-action-evidence-mismatch`/无Budget或Cooldown/无Admission但保留Eligibility（False也可返），在文件读取前即停。evidence null无法绑定不检查，继续文件路径，Admission最终eligibility-missing/无效不候选。action仍由调用方提供，不认证opaque账号/业务周。

## 本轮新增（goal round 146）

- 新域开始 `Rules/PalaceOrders/MainTaskRewardEligibilityRules.cs`：`MainTaskRewardFact Unknown/No/Yes`；`MainTaskRewardPolicy(bool Enabled=false,long? ExplicitVerifiedTypeId=null)`；`MainTaskRewardEvidence(TaskId?,TypeId?,CurrentProgress?,TargetValue?,ConfigKnown,LedgerKnown,AlreadyClaimed,PendingBlocks)`；`MainTaskRewardDecision(Eligible,Reason)`。仅纯主任务领取资格，宫殿订单enter/finish/refresh与奖励接口均未实现/不发送。
- 常量ResidentOrderType1009、ResidentOrderVariantType3006、LegacyUpgradeType2；IsSupportedResidentType仅1009或3006，显式拒绝升级类型2及未知类型。新实现没有继承旧推断式尝试；只有调用方显式验证的单一居民订单主线类型可开，旧升级主线不在自动领取范围。

## 本轮新增（goal round 147）

- 新增 `PalaceOrders/MainTaskRewardRoundRules.cs`：`MainTaskRewardRoundPhase Ready/Pending/InFlight/Unknown`、`MainTaskRewardRoundOutcome Confirmed/BusinessRejected/Unknown`、`MainTaskRewardRoundState(AttemptsStarted,ActiveTaskId?,Phase)`、Transition与静态Empty。`DefaultMaxClaimsPerRound=10`来自宫殿主线奖励轮有限预算要求；纯内存预算，不请求领奖。
- IsValid：次数0..10；合法phase；Ready须active null（次数可0..10），其它phase须次数>0且ActiveTaskId正。坏null、越界次数、非法枚举、Ready带active、非Ready空/非正/次数0无效。拒绝辅助对无效state返Empty，不把坏态当结果；有效state拒保持原值。

## 本轮新增（goal round 148）

- 新增 `PalaceOrders/MainTaskRewardAttemptRules.cs`：`MainTaskAttemptPhase Pending/InFlight/Confirmed/BusinessRejected/Unknown`、`MainTaskAttemptEntry(TaskId,Phase)`、`MainTaskRewardAttemptLedgerState(ImmutableArray<MainTaskAttemptEntry> Entries)`静态Empty、Transition与Reserve/MarkInFlight/Settle/RollToNextRound。使用.NET共享框架System.Collections.Immutable，未新增PackageReference。
- 目的补足前轮单active纯预算未记逐TaskId历史：本轮账本每条最多一次TaskId，同轮Confirmed/BusinessRejected/Unknown任何已记录ID均拒再次Reserve；最多10条总尝试（与文档默认每轮10一致）；等TaskId间升序保证结构比较/未来codec可预测。仍纯内存，不验证真实轮来源。

## 本轮新增（goal round 149）

- 新增 `PalaceOrders/MainTaskRewardAttemptCodec.cs`：`Serialize(MainTaskRewardAttemptLedgerState?)`、`TryDeserialize(string?,out state,out error)`。v1 JSON外层2字段`version:1`、`entries`数组；每项严格2字段整数`taskId`与`phase`；有序唯一输入由后续Rules.IsValid验证，仅形状和纯内存不变量，不是实际轮/回执证据。
- Serialize先MainTaskRewardAttemptRules.IsValid（空数组合法），null/非法default/坏entry抛ArgumentException；用InvariantCulture按现有排序输出紧凑JSON、无额外字段。TryDeserialize空白→main-task-attempt-json-empty；JsonDocument语法错→-json-invalid；根非对象/外层缺多未知重复/错类型、entries非数组、条目非对象/缺多未知重复字段、taskId非long整数或phase非int整数→-schema-invalid；整数version非1→-version-unsupported。

## 本轮新增（goal round 150）

- 新增 `Game/PalaceOrders/MainTaskRewardAttemptFileStore.cs`：`MainTaskAttemptLedgerFileStatus Missing/Valid/Invalid`、`MainTaskAttemptLedgerFileRead(Status,State?,Error?)`、显式构造路径、`TryAcquireExclusiveLease(out error)`与`MainTaskAttemptLedgerFileLease : IDisposable`。只显式保存有序逐TaskID账本，不尝试领奖、不推进相位/不验证账本来源。
- 构造拒空白FullPath；实例lock。Read Missing null/无错；Valid严格Codec账本；Invalid具体codec/IO错误不覆写不当作Empty；IO/Unauthorized→Invalid/null/main-task-attempt-file-read-failed。Write先ArgumentNull/Codec.Serialize校验（非法default/乱序/重复/多未决/零ID等在创建目录前抛）再建父目录，写同目录唯一tmp CreateNew/WriteThrough/UTF8无BOM/Flush(true)后Move覆盖，finally清tmp。无目录fsync/掉电恢复实测/自动回读/幂等写优化。

## 本轮新增（goal round 151）

- 新增 `Game/PalaceOrders/MainTaskRewardAttemptCoordinator.cs`：`MainTaskAttemptCoordinatorStatus Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified`、`MainTaskAttemptCoordinatorResult(Status,Reason,State?)`；构造需具体FileStore(null→ArgumentNullException)。公开Reserve(long taskId)/MarkInFlight()/Settle(MainTaskRewardRoundOutcome outcome)/RollToNextRound()，仅调用纯账本规则，不领奖/不发送。
- 每操作通过TryAcquireExclusiveLease；忙/unavailable→Unavailable具体锁原因/null state。租约内Read Invalid→Unavailable codec错误/null不覆；Missing→Empty；Valid需AttemptRules.IsValid。纯转移拒绝→Rejected纯原因、原加载/Empty state，不写文件；接受且next.State Equals current（值相等已修复）→Applied原因/原state不写不创建文件（Missing Empty的空Roll幂等）。有变化Write→Read并须Valid且Equals next.State才Applied返回next。

## 本轮新增（goal round 152）

- 新增 `PalaceOrders/PalaceOrderSubmissionEligibilityRules.cs`：`PalaceOrderFact Unknown/No/Yes`；`PalaceOrderSubmissionPolicy(bool Enabled=false,bool RequireDoubleGoldWindow=false)`；`PalaceOrderSubmissionEvidence(AuthoritativeAfterEnterRefresh,OrderId?,OrderFieldsComplete,RequiredQuantity?,AvailableInventory?,DailyAllowanceAuthoritative,RemainingDailyCompletions?,DoubleGoldActive,DoubleGoldRemainingMs?,PendingOrConflictBlocks)`；`PalaceOrderSubmissionDecision(Eligible,Reason)`。纯默认关宫殿提交候选，不调用enter/finish/预留/发送。
- 常量`MinimumDoubleGoldRemainingMs=60000`；默认Policy不要求双倍金币（旧默认忽略；新默认关）。Evaluate：policy null/missing；disabled即使坏证据也先拒；evidence null/missing；AuthoritativeAfterEnterRefresh必须true否则not-authorized-by-enter-refresh；OrderFieldsComplete精确Yes；正OrderId、正RequiredQuantity；AvailableInventory非null非负；DailyAllowanceAuthoritative精确Yes；RemainingDailyCompletions非null非负且>=1（0→daily-limit）；PendingOrConflictBlocks true阻；仅RequireDoubleGoldWindow=true时验证DoubleGoldActive精确Yes与Remaining非null非负>=60000ms（59999/0→window-too-short，未知→对应未知/invalid）；最后AvailableInventory>=RequiredQuantity含相等才candidate。

## 本轮新增（goal round 153）

- 新增 `PalaceOrders/PalaceOrderShortageRecoveryRules.cs`：`PalaceOrderShortageRecord(OrderId,InventoryAtShortage)`、`PalaceOrderRecoveryObservation(FreshAuthoritativeSync,ObservedOrderId?,ObservedInventory?,PendingOrRefreshIncomplete)`、`PalaceOrderShortageReevaluationDecision(MayReevaluate,Reason)`；TryRecordShortage(orderId,inventory)/IsValid/Evaluate。仅缺货之后“允许重新评估”的纯门，绝不重试提交或证明已到到账。
- TryRecordShortage仅正orderId且inventory>=0接受（库存0合法）返回record，否则null不抛。IsValid record非null/ID正/库存非负。记录须来自真实业务缺货语义由调用方保证；本规则不做错误文本/码解析，不自动将未知/超时/失败归缺货。

## 本轮新增（goal round 154）

- 新增 `PalaceOrders/PalaceOrderInventoryReservationRules.cs`：`PalaceInventoryReservation(OrderId,Quantity,InventoryVersion)`；TryReserve/TryRecord projection、IsValid、IsIntact、AvailableForOtherUse。纯预留投影，让其他消费以AvailableForOtherUse为库存计算界；不真正扣库存/锁定/提交。
- TryReserve(orderId,requiredQuantity,inventoryQuantity,inventoryVersion)：订单ID、需求、版本必须>0，库存数量>=0且>=需求，返回record；否则null。边界等于可预留；inventory0/负面/未知/不足拒；只记快照所需量，不改变任何实际库存或预留集合。

## 本轮新增（goal round 155）

- 新增 `PalaceOrders/PalaceOrderSelectionRules.cs`：`PalaceOrderSelectionCandidate(OrderId,SourceKey?,RequiredQuantity,FieldsComplete,Completed,DailyCompletable)`使用PalaceOrderFact三态；`PalaceOrderSelectionStatus Selected/NoneEligible/Unknown`、Decision(Status,Reason,Selected?)、静态SelectForDailyCompletion(candidates?)。纯读选择器，不读取真实源、不预留/提交，与旧(first unfinished else first)行为不继承。
- 固定新选择规则：首先验证整个明确候选列表：null列表→candidates-missing/Unknown；任一条目null、OrderId<=0、RequiredQuantity<=0、SourceKey null/空白或源值不透明无效→candidate-invalid/Unknown；任何重复OrderId（即使来源不同或一条本会被忽略）→duplicate-order-id/Unknown不任取；FieldsComplete必须精确Yes（Unknown/No拒）；Completed与DailyCompletable不得Unknown/非法枚举；未知/坏条目哪怕另有合法候选也整表Unknown不跳过，避免混合/误选。


- 全表已知且无冲突时过滤Completed==No且DailyCompletable==Yes，以OrderId升序（升序唯一ID无并列）固定选择最小正ID；返回原候选含SourceKey/需求/事实值，供上层保留身份/来源。无满足→NoneEligible no-daily-candidate/null。Completed=Yes或DailyCompletable=No的合法条目可忽略；它们Fields未知/坏ID仍整表Unknown。SourceKey仅为调用方不透明命名空间不认证真实同步路径或唯一来源。
- 输出仅选择线索，不验证与实际服务多来源唯一性/配置映射/真实daily上限，不重排/修改输入，不与库存预留/提交资格合并；被选候选仍需所有其他纯资格与到账真实证据。没有自动完成/进入刷新/选中风险解除。
- 新增3项Rules测试：多候选乱序选择最小801而非最前802/忽略非daily803与完成800；SourceKey保留、770多源最小100、全部不daily/完成→None、空安全None非Selected；null列表/null条目/Fields No或Unknown/Daily Unknown/Completed Unknown/非法枚举→Unknown null且坏条目阻其他合法候选，逐理由断言；不同源或相同重复ID甚至被忽略条目重复→Unknown duplicate，null/空白Source/零负ID或需求整表Unknown且不选合法2，最大long正需求候选可选。
- 本轮重建后分别实际完整跑Rules576（573+3）与Game160，共736，0警告0错误。
- 限制：仅纯选择规则不等于实际多源同步解析/唯一性/ref稳定；SourceKey与三态事实调用方给，无需真实可做次数/刷新计数证据。无库存原子预留/提交状态机/持久账本、缺货回归再到账证据、经验奖励保护、失败冷却或GameHost策略/请求发送。选最小ID为非旧数组优先的新固定契约，未经实机批准不据此开写。默认关，Selected不是授权。
- IsValid：reservation非null且OrderId/Quantity/InventoryVersion均>0。IsIntact(reservation?,orderId,requiredQuantity,inventoryQuantity,inventoryVersion)：有效reservation、目标参数合法，reservation.OrderId==目标订单、Quantity==目标需求、InventoryVersion==当前明确版本，且inventoryQuantity>=reserved.Quantity；任一不匹配/库存变化/未知返回false说明预留不适用于此提交快照。
- AvailableForOtherUse(inventoryQuantity,inventoryVersion,reservation?)→long?：库存非负、版本>0否则null；无预留返回原库存；有预留须IsValid且reservation.InventoryVersion==版本且库存>=reservation.Quantity，返inventory-reserved；旧版本/短缺小于预留/坏reservation返null不猜可自由量。只纯投影可自由使用界，不扣其他消费、不释放/自动滚动预留；无真实原子结算。
- 新增3项Rules测试：TryReserve相等/大库存/极值，订单/需求/版本零负/极小负、库存负/min/少于需求/零均null；Available=库存-预留边界0，无预留原库存，跨版本/负库存/坏版本/小于预留null，空OrderId/Quantity/Version的坏reservation不计算；IsValid/IsIntact同订单需求版本与库存>=预留；错订单/需求/旧版本/库存不足/空/目标ID零需求零库存负版本零false；确认输入record不被修改（纯投影，非真实写）。
- 本轮重建后分别实际完整跑Rules573（570+3）与Game160，共733，0警告0错误。
- 限制：仅纯值/投影函数，未实现真实库存预留账本、跨消费原子CAS/同版本锁、与普通/特殊/顾客订单的扣减事务、网关库存读取或写回；无版本变更自动重验/释放/到期/持久恢复。没有真实订单选定/提交/缺货到账或经验保护证据、无失败冷却/GameHost策略/发送。即使Available=0/IsIntact=true也非提交权限，默认关。
- Evaluate：record非法→invalid；observation null→missing；FreshAuthoritativeSync false→not-fresh-authoritative；PendingOrRefreshIncomplete true→refresh-or-pending-incomplete（先刷新/缺货回填未完成不查）；ObservedOrderId nonnull正否则observed-order-unknown；若观察订单≠旧订单→MayReevaluate true（order-changed，库存未知/负/低仍仅重新评估）；同订单时ObservedInventory必须非null非负否则observed-inventory-unknown-or-invalid；必须严格大于记录InventoryAtShortage才inventory-recovered；等于或更低→inventory-not-recovered。
- 输出仅布尔可再评估，不转成PalaceOrderSubmissionEligibility；后续仍须满足提交完整纯资格、实际库存预留/原子版本、真实订单选择与到账等未实现条件。没有时间退避/冷却、没有自动等待缺货回升或定时再查、没有把同订单库存回升当作可提交授权。
- 新增3项Rules测试：记录正/零库存/ID零负/库存负/nests；非法record三值均阻，null观察/旧同步/未完成刷新均阻；同订单等/低/零库存阻、未知负库存阻、严格高/极大库存可再查；订单改变即便库存0/null/负可再查、新订单null/0/负阻、非新鲜或pending即使订单变化仍阻、另一合法record回看回升；全部只MayReevaluate非提交。
- 本轮重建后分别实际完整跑Rules570（567+3）与Game160，共730，0警告0错误。
- 限制：仅纯缺货后重评估判断，无真实缺货响应识别/缺货记录持久/跨轮存储、无真实同步来源认证或库存回升因果证明、无冷却/重试次数/到账与经验保护证据、无订单切换提交/预留结算、无GameHost策略或gs.orderPalace.*发送。默认关，MayReevaluate仅线索非授权。
- 双倍金币关闭时完全忽略金币Active/Remaining（含Unknown/负）；是显式配置门，不把默认要求加上。金币活动/余额/库存/订单字段均调用方不可信事实，无真实来源校验；没有订单标识/来源选择规则、orderPalace多源唯一性、字段结构解析、真实每日计数/上限字段验证。
- Pending/Conflict bool只能由调用方声明；本层未实现P-03固定订单选取/来源暴露，P-04同库存版本预留及原子结算，P-07/08成功前不扣减、缺货记录，P-09错误分类，以及真实双倍窗口时间。因此通过仅是必要纯条件候选，甚至不是完整安全提交权限。
- 新增3项Rules测试：默认关闭/false金币门槛/常量、启用with ready候选、库存等于需求通过低于/0阻、未刷新权威/字段Unknown或No或非法枚举、ID/需求null零负、库存null负、pending阻；每日允许事实Unknown/No/非法、剩余null负、0阻与≥1通过及极大long；默认模式忽略金币Unknown/负；Gold模式Yes+60000/60001通过、Active其他值阻、Remaining null负阻、59999/0 window-too-short。
- 本轮重建后分别实际完整跑Rules567（564+3）与Game160，共727，0警告0错误。
- 限制：仅纯提交资格候选，无真实同步/配置/库存每日次数来源、无订单选择或预留原子结算、无可用花材扣减/其他消费保护、无耐久意图/失败缺货缺货回升证据/冷却、无奖励到账或经验收益保护、无GameHost策略/请求构造/发送。默认关非授权；未知不推断。
- IO/Unauthorized→PersistenceFailed `main-task-attempt-persist-failed`/null；回读Invalid或不等→PersistenceUnverified `main-task-attempt-persist-unverified`/null，不重试不宣称成功。退出租约。无目录fsync/掉电恢复保证/真实故障注入。Reserve非法task/坏outcome等非变更操作仍先取合作租约（可能建目录）但无ledger/.lock残留。
- 新增3项Game真实临时目录测试：跨新实例Reserve30→同30 already-recorded、其他5 pending-blocks、Roll unresolved→MarkInFlight→Confirmed→仍拒同30→Reserve5→Mark→业务拒保留[5,30]→已拒5拒绝→显式Roll清空Empty读回、文件改短、无.tmp/.lock；Unknown一次保留501全阻Reserve同/别/Mark/Settle/Roll且文件字节不变；非法ID0拒/Mark非pending/Settle非inflight不写、空Roll Applied不创建、坏version Unavailable原字节、外持有lease busy无文件、释放后Reserve可写、null store构造抛。
- 本轮构建并实际完整跑Game160通过（新3+原157）；Rules564未改动未重跑（上轮实跑），当前集合724，0警告0错误。
- 限制：仅单文件主任务尝试账本协调，无实际账号/轮来源与重置审计、多账号隔离或真实并发/故障注入；roll/确认/业务拒绝均为调用方显式声明，不证服务端事实。无逐动作失败冷却联动、奖励到账/经验收益证据分类、真实主线配置/同步/已领图/round预算替代或统一编排，无GameHost策略/gs.taskMain.recv或宫殿订单enter/refresh/finish/预留/发送。Applied/Reserve非真实领奖授权。
- 可选OS独占兄弟.lock（OpenOrCreate/FileShare.None/DeleteOnClose）仅规范合作调用者；忙→main-task-attempt-file-lock-busy、权限→unavailable、Dispose释放；无等待/stale takeover，Read/Write不自动取锁。完整Content字节不是身份认证；未做coordinator。
- 同步修复Round148类型缺陷：ImmutableArray默认record相等比较底层数组引用，写→重读同内容却值不等。`MainTaskRewardAttemptLedgerState`现重写Equals(MainTaskRewardAttemptLedgerState?)按Entries顺序/entry值结构比较（default与default相等、default与非default不等），GetHashCode按HashCode聚合非default entries与Equals一致。保留原IsValid/default行为；使store roundtrip比较与未来缓存/协调器结构值语义可靠。
- 新增2项Game真实临时目录测试：Missing；30确认/5业务拒绝后按5,30排序写读值相等；Reserve7插入[5,7,30]Pending读回，确认30及已存在防重仍；MarkInFlight/Unknown留相位持久，相同内容值相等；满10（已有5,30再加未占用1,2,3,4,6,7,8,9）读回10条，再写Empty读回空；无tmp/.lock。空白路径/null→ArgNull/default或乱序或多未决或零ID写抛且不建目录，坏语法读Invalid json-invalid不覆；持有租约同/新实例busy、合作Write仍可替换且读出、释放可取无残留。修正xUnit集合断言、满额fixture勿重复已存在ID。
- 本轮修改Rules+Game后分别重建并实际完整跑Rules564、Game157，共721，0警告0错误。
- 限制：尚无尝试协调器/租约自动获取/写后回读核对或真实并发压力，无fsync目录/掉电/故障注入保证。无实际轮来源/账号绑定、真实主线配置/同步/已领证据、奖励到账或经验核验、逐动作失败冷却接线、无自动资格编排、无GameHost策略或`gs.taskMain.recv`/宫殿订单发送。默认关，文件仅调用方本地声明非授权。
- 对entries长度>10先直接state-invalid（避免构造超额）；JsonDocument超long taskId在TryGetInt64失败归schema；>int phase归schema；phase整数超0..4、taskId零负、重复/非严格升序、pending/inflight/unknown多于1个等由Rules.IsValid统一→-state-invalid；失败state null不抛。包含Json数组顺序不得重排静默修复。
- 新增3项Rules测试：空精确文本往返；业务拒30/确认5已按5,30排序输出/回读Entries.SequenceEqual；单条confirmed/rejected及7 pending/inflight/unknown各相位roundtrip并查2外层与条目2字段；空白/语法/根类型/缺多未知重复字段/错类型/浮点/字符串、entries null/非对象/null元素/缺字段/重复taskId或phase/未知字段→schema；version0/2/-1版本拒、version溢出schema；phase99/-1、零负ID、重复5、乱序30/5、多pending、多未知、11条→state；超long schema；Serialize null/default/双未决抛。修正测试变量名遮蔽。
- 本轮重建后分别实际完整跑Rules564（561+3）与Game155，共719，0警告0错误。
- 限制：仅纯编解码；无显式路径FileStore/tmp+Move/独占锁/fsync/恢复、无持久轮账本/幂等协调器或账号作用域认证；未自动与MainTaskRewardEligibility/RoundRules组合、无真实main配置账本进度证据、冷却/奖励到账/经验验证、无GameHost策略或请求发送。空账本/有效JSON不是请求/授权。
- IsValid：非null/非default ImmutableArray/长度<=10；entry非null；TaskId>0且严格递增（故唯一排序）；phase合法枚举；Pending/InFlight/Unknown至多1条。有效空数组合法；不把可变数组引用或恶意重复/乱序当有效。拒绝辅助无效state返Empty，有效原样。
- Reserve：有效状态→正TaskId→同ID已有任何相位条目→already-recorded-this-round；否则若有Pending/InFlight/Unknown→pending-or-unknown-blocks；否则长度>=10→round-limit；接受插入排序Pending。MarkInFlight仅唯一Pending→InFlight。Settle仅唯一InFlight且outcome合法：Confirmed/BusinessRejected/Unknown改该条phase保留ID与总数；非法outcome→outcome-invalid原态不变。Unknown保持active未决，阻新Reserve、Mark、Settle、Roll，后续人工恢复未实现。Roll仅所有条目为终态Confirmed/BusinessRejected（或无条目）→Empty；任何未决阻，不清也不允许自动过期。
- 已确认/业务拒绝都保留同轮已记录ID；因此业务拒绝后即使冷却结束也须到下一轮显式Roll才能再次尝试同任务，较保守。新轮Roll清空所有TaskId历史；失败冷却模块和本账本尚未自动联动。Confirmed不代表奖励到账，仍仅调用方声明。
- 新增3项Rules测试：同任务30确认后拒再次、Active pending时别的20阻、确认30后添加20业务拒、20拒后仍拒同ID，继续至10条（5,20及1..8）占满拒999、显式Roll清空后30可Reserve；排序5,7,10与Unknown保条目/次数、ID7 again专属拒/ID8 pending阻、Unknown四项操作拒原态、已确认10仍拒；空/非法ID0负/min、非法outcome99/-1原态、重复Pending/非InFlight、九类坏结构（default数组/null entry/重复/乱序/坏phase/双未决/超10）拒归一Empty，空Roll/终态后not-inflight、合法Confirmed单条valid。
- 修正测试类型名/ImmutableArray重载后先因一次合并build-test后台卡住无testhost，取消job并分开跑稳定。最终重建并分别实际完整跑Rules561（558+3）与Game155，共716，0警告0错误。
- 限制：New ledger纯内存、无可变映射/持久codec文件锁恢复；不自动清除terminal记录、不按真实时间Roll/跨账号；仅10硬上限，无冷却/重启扫描/回执证据分类或到账及经验收益检查；未与MainTaskRewardEligibilityRules/RoundRules合并编排，无Game实际读取真实主线配置/账本/进度或Host发送。默认关，账本记录不是真实请求/奖励凭证。
- Reserve：有效状态且正TaskId；仅Ready（Pending/InFlight/Unknown→pending-or-unknown-blocks）且次数<10→round-limit；接受次数+1/active task/phase Pending。Mark仅Pending。Settle仅InFlight合法outcome：Confirmed/BusinessRejected清active为Ready保留次数（拒占额）；Unknown保留active与次数改Unknown。非法outcome/重复Mark/非in-flight拒保留有效原态。
- Pending/InFlight/Unknown均阻后续Reserve/Roll，Unknown还要阻推进/结算直到人工处理；仅Ready显式RollToNextRound→Empty，达到10次后也须显式Roll。无时间自动清/真实账号轮来源，无逐TaskId已试集合：Confirmed清active后同一任务在本内存状态可再Reserve，若须防重领仍需外部已领eligibility/未来耐久账本。这是主任务纯资格+轮预算，不是完整幂等领取账本。
- 新增3项Rules测试：10轮交替确认/业务拒绝真实消耗十格、每步保留次数/状态，10次后拒绝、显式Roll Empty后可再Reserve；pending阻Reserve/Roll、只Pending可Mark、只InFlight可Settle、Unknown留task501/次数1阻Reserve/Mark/Settle/Roll；非法TaskId0负/长期值、非法outcome99/-1保原态、重复Mark/非InFlightSettle、十类坏结构、满10 Ready可Roll、10 Unknown有效非法拒归一Empty。
- 本轮重建后分别实际完整跑Rules558（555+3）与Game155，共713，0警告0错误。
- 限制：仅纯主任务轮预算状态，不是完整领取账本/逐TaskId pending或confirmed集合，不保证同任务不重发；无持久/codec/FileStore/锁/恢复或真实冷却/跨轮预算执行。无main任务真实配置同步来源、类型/账本/进度证据校验、奖励到账或经验证据；无`gs.taskMain.recv`构造/发送、无宫殿订单enter/refresh/finish/预留、无Game/Host策略。默认关，Reserve非授权。
- Evaluate顺序：policy null→policy-missing；ExplicitVerifiedTypeId非null但不是1009/3006→policy-invalid（即使disabled也先拒坏策略）；Enabled为true但ExplicitVerifiedTypeId null→policy-invalid；!Enabled→reward-disabled；evidence null→missing；TaskId正；evidence.TypeId只支持1009/3006否则type-not-supported；与policy显式验证type不等→type-not-explicitly-verified；ConfigKnown与LedgerKnown精确Yes；AlreadyClaimed精确No；PendingBlocks false；TargetValue>0；CurrentProgress非null非负；CurrentProgress>=TargetValue才further-checks-candidate。
- 未知/否定/非法枚举任一阻；无进度推断、无经验奖励内容检查、没有主任务/居民订单状态结构解析。Ids上限仅long范围，进度比较不加法无溢出；max long边界事实上可过纯比较但不代表真实任务进度合法。
- 新增3项Rules测试：默认关/空策略/常量与支持类型/启用缺验证类型与非法类型坏策略（关闭也拒）；1009/3006各自候选、错配阻、等于门槛/远大于/低于门槛/极值比较；空坏ID、不支持或未验证Type、配置账本Unknown/No/非法枚举、claimed未知/已领/非法、pending、目标null零负、进度null负、最大long任务ID候选。
- 本轮重建后分别实际完整跑Rules555（552+3）与Game155，共710，0警告0错误。
- 限制：仅居民主线奖励纯候选；未实现main任务配置/同步投影、任务类型1009/3006真实来源验证、账本/冷却/耐久pending、经验估算/奖励到账证据、领取优先或居民订单gate联动。无宫殿订单选择/预留/enter/refresh/finish，无Game/Host策略或任何gs.taskMain.recv/gs.orderPalace.*发送；默认关非授权。
- budgetStore null→false/store-missing；Read Budget Invalid→false具体codec错误/无Budget，不覆写。Missing预算=Empty，Valid用state；cooldownStore null→false/store-missing但保留已读Budget；Cooldown Read Invalid→false具体codec错误/Budget保留/Cooldown null不覆写。Cooldown Missing：action结构有效→Empty(action)，否则null；Valid保留实际CoolDown（可能身份不符让Admission拒绝）。最后调用AdmissionRules。
- Evaluated=true仅文件可读并已完成Admission判断（Admission可false，例如cooldown身份不符/截止严格未来/clock非正/预算pend或5次/EligibilityFalse）；Evaluated=false仅无法绑定或存储不可评估，Error具体、Admission null。顺序读预算→冷却非原子无共同租约，无写/提前预留；成功Admissible只进一步候选，非授权。
- 新增3项Game真实临时目录测试：双缺失四族各合法证据/动作+now1000→Evaluated/Admissible真、冷却Empty同动作、无目录/.lock，默认关false；持久预算Reserve(A)→Pending且冷却业务拒601000→Admission cooldown-blocked；显式成功清冷却→Admission pending-blocks；预算MarkInFlight→业务拒后Ready次数1→eligibility真→Admissible，文件未写入/预算冷却回读原值；ScoreBox用同预算但冷却周任务A→Evaluated真/cooldown-identity-mismatch/Budget retain；错任务/错Classify族证据失配false错误且Eligibility真；缺budget/缺cooldown store错误、坏version Budget Error保留原字节/不读cd，坏schema冷却保留Budget/不覆原字节；移除cd后缺证据Evaluated真但Admission eligibility-not-eligible/Empty(D)冷却，无目录意外写入。修正预算结算fixture需先InFlight、缺失证据前删坏冷却。
- 本轮构建并实际完整跑Game155通过（新3+原152）；Rules552未改动未重跑（上轮实跑），当前集合707，0警告0错误。
- 限制：无租约双文件快照、两文件间可被另一writer更新，不预留预算/不原子创建冷却；无实际账号/周/轮时间验证，调用方Action opaque范围未认证；无真实配置/同步/已领账本到Eligibility来源验证、真实回执/到账或经验保护证明、无自动证据分类/失败冷却写回/后置重读宝箱编排、无恢复与GameHost策略/请求发送。错误/成功都不授权，四族默认关。
- 仅绑定目标键：周门槛/activity/claim事实不纳入、宝箱threshold/score、等级CurrentLevel/MaxLeverl、节点NodeLevel/进度均与身份绑定无关；错误进度不会使正确目标的绑定false。动作的opaque AccountScope/BusinessWeekKey不与证据比较（证据无account/week），也不认证账号或周期。证据坏其他字段不阻止绑定，但真实资格与准入仍须另判。
- 新增3项Rules测试：四族合法目标true，改变阈值/进度/配置对绑定不影响；null/坏动作/错族/null证据/目标ID空零负/错目标false；Box0边界；系统等级分类或等级任一不匹配false（尽管绑定两值均正）；节点NodeLevel999不影响ID绑定True、坏身份跨字段false、动作Scope换账号周仍结构绑定true。修正对节点阈值绑定的测试期望。
- 本轮重建后分别实际完整跑Rules552（549+3）与Game152，共704，0警告错误。
- 限制：仅纯布尔绑定不返回原因/身份不构造候选；不证明Eligibility与动作一致以外的全部条件，也不认证实际账号或业务周。尚无Game把action+四族evidence+两文件预算冷却+now联合起来的预检、无读双文件/一致性审计/真实原子Reserve或发送。无真实配置同步/已领记录/奖励经验内容证据、无回执分类/Host策略，默认关非授权。
- 它明确不证明传入Eligibility.Eligible对应同一动作身份：只把eligibility当调用方已由四族纯规则得到的结论；正确候选证据→动作字段映射需下一层Game组合/调用方保证。也不认证账号/业务周/当前轮、不证明到达型奖励真实可领或经验内容安全。
- 新增3项Rules测试：空预算+无冷却阻断+有效Eligibility True→admissible；4次仍可、5次round-limit；Pending/InFlight/Unknown预算阻；null/坏次数/Ready带active预算invalid；冷却截止1001>now1000阻、等于/过期可、null/零until/坏身份invalid、冷却另一任务或积分箱身份mismatch、now0负非法；坏/空动作、缺失/False eligibility拒；确认输入预算/冷却不被更改（To价值快照/原null），仅产新值。修正预算fixture与冷却优先级。
- 本轮重建并分别实际完整跑Rules549（546+3）与Game152，共701，0警告0错误。
- 限制：纯联合规则，尚无Game从显式预算文件/冷却文件读状态并验证候选证据映射的只读预检，无持久原子Reserve/写意图、真实回包/到账证据分类、自动冷却/预算更新或重放恢复。未接四族真实配置/同步/已领数组，无经验保护核验，无GameHost策略或发送；Admissible仅为非变更候选诊断，不是授权。
- 纯转移拒绝（如坏钟clock-invalid）→Rejected原因、有效原Cooldown，不写；接受后next Equals cooldown（例如Missing空上幂等权威成功、空态已清）→Applied原因/原cooldown不写不创建文件；改变才Write→Read并须Valid且Equals next才Applied返回next。IO/Unauthorized→PersistenceFailed `weekly-cooldown-persist-failed`/null；回读失败/不等→PersistenceUnverified `weekly-cooldown-persist-unverified`/null，不重试不宣称成功。退出释放租约。
- 新增3项Game真实临时目录测试：显式业务拒2000→持久602000→新实例再来3000取晚603000→更早50不缩短→到期查询不阻且原值保留→显式权威成功清空并读回同身份、无.tmp/.lock；坏钟1000前→Rejected保留Empty不建文件→空上成功Applied不建文件→写业务拒后换期望任务A2→Unavailable mismatch原文件值不变、null store/identity抛和非法身份拒；坏JSON version-only空字段→Unavailable schema-invalid原字节不覆，外持租约busy无文件，释放后业务拒Applied持久，成功Applied清。修正null期望身份异常类型。
- 本轮构建并实际完整跑Game152通过（新3+原149）；Rules546未改动未重跑（上轮实跑），当前集合698，0警告0错误。
- 限制：仅单文件单身份显式冷却协调，无多动作集合/索引原子账本、无真实任务类型/账号/活动范围验证或跨周自动清除；期望Identity是调用方声明非认证。无过期自动清/时钟来源/自动业务失败或权威成功证据分类，无真实回包/到账或奖励经验校验；未自动接轮预算/四族资格形成授权、无GameHost策略/发送。值持久化与Applied不是业务事实或许可；失败/回读分支未故障注入、无掉电保证。
- Write先ArgumentNull（null→ArgumentNullException）/Codec.Serialize验证（坏身份/零负until抛ArgumentException，在创建目录之前）再创建父目录，写同目录唯一临时文件CreateNew/WriteThrough/UTF8无BOM/Flush(true)后Move overwrite，finally清tmp。无目录fsync/自动回读/掉电恢复实测。重复有效值可能仍写文件；不优等。
- 可选合作TryAcquireExclusiveLease在同路径+“.lock”上OpenOrCreate/FileShare.None/DeleteOnClose，合作者忙→weekly-cooldown-file-lock-busy，权限不可用→lock-unavailable，Dispose释放；无等待/stale接管。Read/Write不自动拿锁也不受强制互斥。
- 新增2项Game真实临时目录测试：Missing；空冷却写读；业务拒算到602000（now2000+600000）经新实例读回；等于截止IsBlocked不阻但值仍保存（不自动清）；纯调用显式权威成功清后写回空；另一任务身份值替换验证身份opaque保留；无tmp/.lock。空白构造、null写入（Assert.Throws精确类型）、until0/坏身份不建目录；坏语法JSON invalid具体codec错不覆，until-1写拒原字节保留；持有lease同/新实例busy但Write仍可合作替换/读回，释放后可取无tmp/lock。修正异常类型与坏JSON预期（不完整version fixture归schema而非version）。
- 本轮构建并实际完整跑Game149通过（新2+原147）；Rules546未改动未重跑（上轮实跑），当前集合695，0警告0错误。
- 限制：仅显式单身份冷却值文件Store；无多身份集合账本/索引、时间过期自动清理、单身份锁绑定约束或读写协调器/回读确认/IO故障/掉电恢复实测；无实际业务拒绝/权威成功证据提取或分类、无账号周范围认证/周期结束。未自动接入轮预算或四族资格、无真实到账/经验收益证据、无GameHost策略/请求发送。值合法只是本地形状，不能作为授权。
- Serialize先ActionCooldownRules.IsValid，null/坏身份/零负until抛ArgumentException。TryDeserialize空白→weekly-cooldown-json-empty；语法→-json-invalid；根非对象、缺多未知重复字段、错误类型、数字越界、activeAction null或非对象、嵌套缺多未知重复错类型或结构身份无效→-schema-invalid；version整数非1→-version-unsupported；until=0或负→-state-invalid；失败out null不抛。
- 新增3项Rules测试：空冷却精确JSON、四族身份（含Unicode转义）与null/1/601000/max long往返、3外层8内层字段；空白/语法/根类型/缺多重复未知/错类型/嵌套形状/非法身份归schema；版本0/2/-1拒、溢出/小数schema、until0负state，Serialize null/until0/坏身份抛。测试覆盖可读。
- 本轮重建后分别实际完整跑Rules546（543+3）与Game147，共693，0警告0错误。
- 限制：纯编解码；无FileStore显式路径/临时文件Move/独占锁/掉电恢复/迁移，无逐动作账本映射/多动作持久集合/协调器。无真实账号/身份认证、周期边界、业务失败/权威成功证据分类或实际时钟；未自动接入轮预算或四族资格、无自动清理过期冷却、无GameHost策略/请求发送。编码合法仅是调用方保存值形状，非许可。
- IO/Unauthorized→PersistenceFailed `weekly-round-persist-failed`/null；回读Invalid或不等→PersistenceUnverified `weekly-round-persist-unverified`/null，不重试不宣称成功。退出释放租约。无fsync目录/掉电恢复保证，失败分支未注入真实故障。Reserve非法action/Mark非Pending/Settle非InFlight仍会先获取合作租约（可能在父目录留下空目录），但只Rejected原态不写预算；测试以无ledger/lock残留约束，不误称零目录。
- 新增3项Game真实临时目录测试：跨新实例Reserve周任务→Pending阻Reserve其它箱与Roll→MarkInFlight→Confirmed预算次数保留1/active null/Ready回读→显式Roll清空并读回→新轮Reserve零基积分箱，无.lock/.tmp；业务拒消耗1且Ready可Roll、未结算Mark/Settle拒不改字节，第二轮Reserve→Unknown保留2次active阻Reserve/Mark/Settle/Roll保持文件，独立新文件空Roll Applied不建预算；非法action/null与Settle在Ready非法outcome先not-inflight、坏版本Unavailable原字节，busy无预算，释放可Reserve，null store构造抛。清理错误测试helper/断言、修正结果顺序与目录预期。
- 本轮构建并实际完整跑Game147通过（新3+原144）；Rules543未改动未重跑（上轮实跑），当前集合690，0警告0错误。
- 限制：只本地单文件预算协调，不含账号/轮身份额外校验（codec仅结构）、无轮时钟自动滚动/真实周一零点审计、无多文件或冷却原子事务；没有每动作冷却自动查询/应用、四族资格候选自动编排、W-06重读后算箱顺序、真实回包/到账证据或分类、经验保护核验，无GameHost策略/请求构造/发送。Roll/Confirmed/BusinessRejected均是显式调用声明，不是真实服务端事实或授权。

## 本轮新增（goal round 156）

- 新域开始 `Rules/SpecialOrders/SpecialOrderSubmissionEligibilityRules.cs`：`SpecialOrderKind Satin=7/Decorate=8`；`SpecialOrderSubmissionPolicy(bool Enabled=false)`；`SpecialOrderSubmissionEvidence(Kind,ConfirmedFreshSync,FieldsComplete,CanFinish,IsVideo,RequiredQuantity?,AvailableInventory?,StockRejectionFreezeActive,SharedOrderBoardBudgetAllows,SessionAndExperienceGuardAllows,PendingBlocks)`复用PalaceOrderFact三态；`SpecialOrderSubmissionDecision(Eligible,Reason)`。仅非视频交花资格，不实现视频奖励领取/分享/SDK。
- Evaluate：policy null/missing；!Enabled先disabled；evidence null/missing；Kind只有Satin或Decorate；ConfirmedFreshSync必须true；FieldsComplete精确Yes；CanFinish精确Yes（未知/No阻）；IsVideo必须精确No（Yes/未知/非法枚举不当作交花，绝不路由到视频）；RequiredQuantity正；AvailableInventory非null非负；Inventory>=需求含相等；StockRejectionFreezeActive true阻；SharedOrderBoardBudgetAllows false阻；SessionAndExperienceGuardAllows false阻；PendingBlocks true阻；全过candidate。
- 阻塞布尔/新鲜度/共享板预算均调用方显式事实：本层不计算49/99停止点余量、真实共享订单板计数、库存冻结指纹/回升、视频候选3/5、冷却5分钟或经验估算，不解析服务端回包/缺货码，不验证经验实际收益。Video=Yes时即CanFinish真也不生成交花资格；没有任何视频奖励计划或gs.usr.share路径。
- 新增3项Rules测试：默认关闭/策略缺失/证据缺失、Kind非法、同步未确认、Fields/CanFinish各Unknown/No/非法枚举、合法两族仅候选；IsVideo Yes/Unknown/非法全阻；CanFinish优先先拒（与Video同时坏时原因）；库存等/多通过、少于需求、坏数量null零负、库存null负；库存冻结/共享预算false/会话与经验guard false/pending分别专属阻；max long相等通过。
- 本轮重建后分别实际完整跑Rules579（576+3）与Game160，共739，0警告错误。合并build-test一次卡住无testhost已取消并用分开build/test实际完成。
- 限制：仅纯特殊交花候选；无真实订单字段/同步/库存/共享板计数/保护来源、无共享库存原子预留扣减/待处理耐久/缺货冻结账本/视频冷却失败状态的实现、无到账或经验证据、无冷却账本/恢复、无GameHost策略或gs.orderFlower.finishSatinOrder/finishDecorateOrder发送。默认关非授权，不接视频或串普通居民订单。

## 本轮新增（goal round 157）

- 新 `Rules/SpecialOrders/SpecialOrderStockFreezeRules.cs`：`SpecialOrderFingerprint(NpcId,DialogId,FinishCount,CTimeUtcMs,RequiredFlowerIds)`、`SpecialOrderStockFreeze(Fingerprint,MissingFlowerId,ObservedInventoryAtError)`、`SpecialOrderStockFreezeDecision(FreezeActive,Reason)`。只表示显式传入的库存拒绝事实，不读取服务回包/错误码，不自行分类库存不足。
- `TryCreateFingerprint`要求npcId/dialogId>0、finishCount>=0、cTimeUtcMs>0、花朵ID全正，去重升序复制为ImmutableArray；`IsValidFingerprint`拒绝default/空、非严格递增/重复正ID。`TryRecordShortage`仅接受合法指纹、属于需求集合的缺失花ID且错误库存>=0，观察库存可0。`Matches`按全部身份/时间/完成次数及需求ID序列比较（不依赖含ImmutableArray记录的引用Equals）。
- `EvaluateFreeze`：无记录→不冻结no-freeze-recorded；记录或当前观察非法→保守冻结；当前指纹无法核验或任一分量/数量集合变化→不沿用旧冻结；同指纹当前缺失花库存未知/负→保守冻结；<=错误时库存（含相等、0、long零边界）→维持冻结；仅严格更高库存→释放。快照仅是显式观察，未知不谎称回升，列表任意变化不沿用旧冻结。
- 新增3项Rules Facts覆盖构造校验/去重排序/非法越界；记录归属/非负与损坏记录拒绝；各指纹分量分别改变、旧库存相等/更低/仅高1回升/未知负值、非法记录/未知当前；long.MaxValue边界。
- 本轮构建并实际完整跑Rules582（579+3）和Game160，总计742，0警告0错误。
- 限制：纯内存函数值，无冷却存储/版本迁移/缺货冻结耐久账本/恢复、无真实库存快照与原子预留或后续扣减、无服务响应/缺货码分类、无视频冷却、无共享板或经验证据；尚未组合进交花资格或Host，仍无发送/授权/到账。

## 本轮新增（goal round 158）

- 新 `Rules/SpecialOrders/SpecialOrderSharedBoardRules.cs`：`SpecialOrderSharedBoardFacts(BoardCompletedCount,FlowerOrdersCompletedToday,VideoCandidatesUsedThisRound,SatinCompletedToday,DecorateCompletedToday,SatinDailyLimit=120,DecorateDailyLimit=120,FlowerDailyTarget=200,VideoCandidateCap=3)`；返回三族各自`CandidateAllowed`与原因，只有全部明示事实，不读真实状态。
- 明示输入校验：五个计数非负、kind限额非负、FlowerDailyTarget仅0..1000、VideoCandidateCap仅0..5且used不大于cap；null/坏/不一致三族全拒`shared-board-facts-invalid`。默认限额/目标/视频轮上限是待核实可配置规划门控，不是服务端事实，不构成绕过。
- 共享停止点：板完成计数仅恰49或99时三族均拒`shared-board-stop-point`；48/50/98/100等不因该纯规则冻结（不推断此前如何到达、更不补偿外部跨点）。该检查优先，视频预算也受它约束，不只看每轮上限。
- 花类目标与天花板：FlowerDailyTarget=0关闭花单日目标；否则FlowerOrdersCompletedToday>=目标时仅拒Satin7/Decorate8并`flower-daily-target-reached`；各限额=0表示该种被配置禁用（disabled），否则各自Completed>=对应Limit只拒该种（satin/decorate-daily-limit-reached）；未达上限且未被日目标约束为该类further-checks。
- 视频仅预算：used>=cap拒绝`video-round-cap-reached`（cap0同样只阻视频），else `video-candidate-further-checks`。视频不占花单目标/kind完成额度，花单日目标或kind限额达界也不自动阻视频预算。这个布尔不实现、不启用任何视频奖励/分享路径，视频动作仍无合规实现。
- 新3项Rules测试：默认与板恰49/99全阻、48/50/98/100边邻及long边界；花目标200/199/0、satin/decorate 120/119/0分别阻断、视频used0..5与cap0及花/视频隔离、long上限邻界；null与各负值/目标1001/视频cap6/used>cap全阻。
- 本轮重建后分别实际完整跑Rules585（582+3）和Game160，总计745，0警告0错误。
- 限制：仅纯函数评估单次调用方快照，无每日重置/时序、真实cntMap或订单板来源、真实服务端上限核对；不保留/推进计数、不跨并发统一预留或记账、不保证多个候选顺序执行合计不跨点；无视频冷却/分享/奖励，无连接交花资格/Host/耐久账本/发送/到账。

## 本轮新增（goal round 159）

- 新 `Rules/SpecialOrders/SpecialOrderHandinPrecheckRules.cs`：`Evaluate(policy,evidence,freeze,currentFingerprint,observedMissingInventory,boardFacts)`返回`SpecialOrderHandinPrecheckDecision(Eligible,Reason)`，纯组合已落地三个规则，无副作用。
- 固定顺序：先`SpecialOrderSubmissionEligibilityRules.Evaluate`，失败或默认关直接返回其原理由；通过后即使evidence.StockRejectionFreezeActive=false/SharedOrderBoardBudgetAllows=true，仍调用`SpecialOrderStockFreezeRules.EvaluateFreeze`对显式当前指纹/缺失花库存求值，若仍冻结则返回其原理由；最后重新调用`SpecialOrderSharedBoardRules.Evaluate(boardFacts)`，仅按已验证Kind=7 Satin取SatinCandidateAllowed/Reason、Kind=8 Decorate取DecorateCandidateAllowed/Reason；失败原样返回；全过才`special-order-handin-precheck-further-checks-candidate`。
- 因此前面布尔仅额外前置，不能绕过当前冻结值或明确板预算事实；库存恢复/订单指纹变化可释放旧冻结，但同指纹低/等/未知库存仍阻。Satin已满时Decorate事实可过，Decorate仍只受自己预算；视频used达到cap不影响交花；非交花视频证据仍先被资格门拒。事实null/坏配置（含仅视频参数坏）仍由板规则全阻。
- 新3项Rules测试：两Kind全绿仅候选；默认关/null策略/证据/Video Yes+Unknown/CanFinish Unknown/库存不足/冻结true/预算false/guardfalse/pending 的原顺序理由；证据无冻结仍被当前同指纹等于/低于/未知库存阻断、仅高库存或指纹改可过；kind各自达到限额/target/stop；视频cap满不阻Satin；null板/bad视频配置阻断。
- 本轮重建并实际完整跑Rules588（585+3）与Game160，总计748，0警告0错误。
- 限制：纯函数组合一次快照，无真实订单同步/stock truth/字段完整性来源/权威时钟，无耐久缺货冻结、待处理意图、库存原子预留或服务回执到账，无共享板计数推进或并发闸门；未接入Game/Host/Cli/传输，不能生成实际请求或发送gs.orderFlower.finishSatinOrder/finishDecorateOrder，更没有任何视频奖励/分享/SDK。候选仍非授权。

## 本轮新增（goal round 160）

- 新 `Rules/SpecialOrders/SpecialOrderVideoFailureCooldownRules.cs`：`SpecialOrderVideoCooldownScope Kind=1/Box=2`；原始类型记录键`SpecialOrderVideoCooldownKey(ShareId,Scope,ScopeId)`；决策`CoolingDown,UntilMs?,Reason`；更新`Applied,Failures?,Reason`；`FailureCooldownMs=300000`。纯阻断/失败投影，不是视频奖励领取或任何发送实现。
- `TryCreateKey(shareId,kind,boxId?)`：只接受正shareId、已定义Satin7/Decorate8；有boxId用Box+正boxId，否则Kind+(long)kind，复现旧`video:shareId:boxId ?? kind`范围。同share/box跨kind旧键本来相同故也同键；不同share、box与kind均在不同 canonical Scope/ScopeId。`IsValid`拒绝未知scope/id等损坏键。
- `Evaluate(failures,key,nowMs)`：坏键→保守阻；now<0→保守阻；null账本→保守阻state-missing；任一条目坏键/until<300000→state-invalid全阻保守；无该键→不阻no-entry；until>now→阻active并回原until；until<=now→不阻expired（截止时刻等于即不阻、条目不自动删）。仅查canonical键，其它键不会误阻。
- `RecordExplicitFailure(failures,key,failedAt)`：仅调用方显式传入的失败事实，不解析服务错误/不判断广告或分享；缺失可空账本按Empty起，坏键/时间<0/now超出long.Max-300000溢出/已有损坏账本拒更新并返回原值；SetItem生成新不可变字典，原账本不变，until=failedAt+300000，同键重复显式失败覆盖更晚until。
- `ClearAfterExplicitConfirmedSuccess(failures,key)`：仅显式确认成功线索清一个canonical键，保留其他键且不修改原字典；无账本/坏状态/坏键不伪装清除。没有确认成功采集、回包解析或自动清除。
- 新增3项Rules Facts：canonical键、同box跨kind同键与不同share/kind隔离、非法kind/share/box；1000失败至301000，1000/300999仍阻、301000/301001放行，其他键不受阻，box独立，刷新失败覆盖，不可变；null/未知key/负now/坏键坏until ledger保守；record非法/overflow邻界/最大值直到边界、清一个键保留其余、坏状态不清。
- 本轮重建后实际完整跑Rules591（588+3）与Game160，总计751，0警告0错误。
- 限制：只纯内存不可变投影，无FileStore/版本编解码/迁移/掉电恢复/时钟来源/原子写；未组合进任何视频流程，且本项目无合规广告/分享凭证，仍不实现视频奖励、`gs.usr.share`或SDK，不把该冷却线索当作视频可执行授权；对非视频交花无影响，无Host/发送/到账。

## 本轮新增（goal round 161）

- 新 `Rules/SpecialOrders/SpecialOrderVideoFailureCooldownCodec.cs`：pure projection不可变字典`ImmutableDictionary<SpecialOrderVideoCooldownKey,long>`的严格v1 JSON编解码；失败/成功事实证明、持久化、时钟、清理、视频动作均不涉及。
- Serialize只接受非null且每项key合法、until>=300000的账本；null/坏键/坏until抛ArgumentException。输出确定性`{"version":1,"entries":[...]}`，entry精确`shareId,scope,scopeId,untilUnixMs`四数值；按shareId/scope枚举数值/scopeId升序，空字典输出`{"version":1,"entries":[]}`，long.Max及非负范围；负值、枚举范围错误/小数文本拒绝。
- TryDeserialize：null/空白→json-empty；语法错误（含尾随文本）／JsonException→json-invalid；根必须object且精确version+entries，每个entry必须object精确四数值字段且全为Number并用TryGetInt64/Int32（非数字或小数/字符串不抛而是schema-invalid）；缺/重/未知/错字段类型/entries非数组→schema-invalid；version非1（0/2/-1）→version-unsupported（超出int→schema-invalid）。
- 结构通过后验证所有键canonical合法（正share、scope Kind1仅id7/8、scope Box2仅id>0）及until>=300000，重复规范键拒绝（包括同share/box跨kind规范重合）；任一失败state-invalid绝不返回部分账本。仅编码结构，不证明真实冷却/未过期/失败来源；不自动理过期项（由纯Evaluate明确），不执行清除。
- 新增3项Rules Facts：空/精确JSON、5项混合scope与long.Max往返及排序、原账本结构保留；null/空白/坏JSON归empty/invalid，root/缺重未知/错类型/小数/嵌套额外字段/重复内部字段分类；版本0/2/-1/越int、until0/299999/负、坏share0/scope0或99/kindid9/scopeId0、重复canonical、超出long数值、非法Serialize输入均拒。
- 本轮分别重建并实际完整跑Rules594（591+3）与Game160，总计754，0警告0错误。一次复合build-test工具进程卡住已取消，分开build/test完整实跑成功。
- 限制：仅编解码，无FileStore/路径语义/锁/原子替换/回读/掉电迁移/版本升级，无真实失败或确认成功来源、自动清理过期项、时钟/账号范围或实际冷却接线；更无视频奖励/广告/分享/SDK/凭证/发送，不是授权。

## 本轮新增（goal round 162）

- 新 `Game/SpecialOrders/SpecialOrderVideoFailureCooldownFileStore.cs`：`SpecialOrderVideoFailureCooldownFileStatus Missing=0/Valid=1/Invalid=2`；`SpecialOrderVideoFailureCooldownFileRead(Status,Failures?,Error)`，Failures为Rules不可变字典。仅显式路径存储/读出冷却阻断线索，不新增视频动作。
- 构造拒绝null/空白/whitespace路径并抛ArgumentException，Path.GetFullPath；FullPath暴露规范路径；非文件缺失Read→Missing/null/error null且不创文件。存在文件用UTF8读→Codec TryDeserialize：成功Valid+字典+error null，编解码失败Invalid+null+codec error（fallback）；IOException/UnauthorizedAccessException→Invalid/null/`special-video-cooldown-file-read-failed`。只读不改文件，不自动清过期，不认为Valid=真实发生失败。
- Write先ArgumentNullException null，再Codec.Serialize验证完整字典（坏键/until<300000抛ArgumentException且尚未建目录）；lock内建父目录，同目录唯一隐藏 `.tmp` FileMode.CreateNew/Share.None/WriteThrough，无BOM UTF8写完整JSON，Flush(flushToDisk:true)，Move(temp,path,overwrite:true)替换；只finally清自己的临时文件；IO/权限写异常不吞不外宣已持久化。Write不自动拿租约，不清理过期条目不隐式修改坏文件。
- `TryAcquireExclusiveLease(out error)`只在选定`.lock`同路径创建OpenOrCreate/ReadWrite/FileShare.None/DeleteOnClose文件流；合作者持有→null/`special-video-cooldown-file-lock-busy`，权限失败→unavailable；返回IDisposable租约，重复Dispose安全释放；不等待/不抢锁/不提供公平性。试验证明持有租约时写仍可发生，租约纯可选合作协调。
- 新增3项Game真实系统临时目录测试：缺失→写空精确JSON→新实例Valid+空，写两类规范键/过期保留/清除单键保留另一键/回写空、无残tmp或lock；构造空白/null Write/坏值/坏键Argument且不建目录，损坏文件Read Invalid分类且非法Write不覆盖，之后有效Write恢复；可选租约两实例互斥/错误码/同实例重入拒绝/持有中Write不被自动锁阻/Dispose释放可再取。
- 本轮分别实际完整跑Rules594（上轮后无规则改动、本轮重跑）与Game163（160+3真实临时目录），总计757，0警告0错误。
- 限制：只单文件显式路径与进程内锁保护，原子Move fsync为尽力，不做目录fsync/掉电恢复实测/跨进程公平锁/事务协调器/回读确认/迁移/temp遗留自动恢复；无真实失败/成功采集、自动过期清理、时钟/账号范围；未接入任何视频流程或分享/广告/SDK/发送，存储通过不等于奖励可领或动作授权。

## 本轮新增（goal round 163）

- 新 `Game/SpecialOrders/SpecialOrderVideoFailureCooldownCoordinator.cs`：状态Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified/Evaluated；结果`(Status,Reason,Failures?,CoolingDown?,UntilMs?)`；行为仅显式键冷却存储协调，不是视频领取/发送。
- 构造要求非null store和Rules合法canonical expectedKey（share正、Kind7/8或Box正）；每实例只操作这一键，保留同文件其它键状态。`RecordExplicitFailure(failedAtMs)`与`ClearAfterExplicitConfirmedSuccess()`固定：取非等待可选独占租约；失败Unavailable lock busy/unavailable无状态变更；读Missing按Empty，Invalid→Unavailable保留原文件；Rules非法/拒绝→Rejected原状态；未变化→Applied不写；变化则_store.Write→IO/Unauthorized→PersistenceFailed null；再_store.Read仅Valid且逐项键/until结构相同才Applied返回next，否则PersistenceUnverified null（不宣称写入或成功证据）。
- `Inspect(nowMs)`持有同合作租约只读：Missing空账本，Invalid Unavailable，合法则Rules.Evaluate(_expectedKey,now)；返回Evaluated+CoolingDown/UntilMs/原因和当前不可变字典，不删除过期条目不写文件。负now由规则保守阻但结果附时间无效原因；协调器无权跨Scope选择/移键。
- 修复 `SpecialOrderVideoFailureCooldownFileStore.Read`：`Directory.Exists(_path)`先判Invalid `special-video-cooldown-file-read-failed`，不再被File.Exists目录=false误归类Missing导致Inspect假报无冷却。真实测试用只读现有有效账本触发Write失败，而非目录冒充缺失；FileStore测试追加目录目标分类。
- 新增3项Game真实临时目录测试：新建→Inspect Missing Evaluated no-entry；显式失败持久化/新实例Inspect起点/截止即过期但仍留条目；不同kind键独立写不互扰；刷新延长；显式成功仅清绑定Satin保留Decorate/再次清空操作Applied；释放租约/无tmp。null store/坏key构造；负时间Rejected且不写文件；坏until账本三操作Unavailable不覆盖。持有租约三操作Unavailable busy不改状态；只读有效账本写失败PersistenceFailed+理由/无tmp/lease释放/原状态仍读出；无变更清空不写仍Applied。
- 本轮实际完整跑Rules594（无规则改动、重跑）和Game166（163+3，重建），总计760，0警告0错误。`PersistenceUnverified`分支已实现但未做确定性故障注入实测，不宣称覆盖。
- 限制：单文件单键绑定的显式协调器，无统一多键/交易/回滚、无目录fsync掉电保证、租约仅合作最佳努力、无自动过期清理/真实失败或成功证据来源/时钟；无GameHost策略/真实传输/到账，不接入视频奖励/分享/广告/SDK，该Inspect仅冷却阻断线索不是动作授权。

## 本轮新增（goal round 164）

- 新 `Rules/SpecialOrders/SpecialOrderHandinAttemptRules.cs` 仅非视频交花显式内存尝试账本：`SpecialOrderHandinAttemptPhase Pending=1/InFlight=2/Confirmed=3/BusinessRejected=4/Unknown=5`；`SpecialOrderHandinOutcome Confirmed=1/BusinessRejected=2/Unknown=3`；`SpecialOrderHandinAttemptEntry(AttemptId,Kind,Fingerprint,Phase)`；`SpecialOrderHandinAttemptLedger(ImmutableArray entries)` Empty及结构值Equals/GetHashCode（逐条按AttemptId/Kind/Phase/指纹全部字段+有序需求ID，不依赖ImmutableArray引用）；`Transition(Accepted,Reason,State)`。这是纯状态，不发送任何请求也不预留真实库存。
- `IsValid`：state/entries非default、所有entry非null、AttemptId严格递增正（故唯一）、Kind精确7/8、指纹合法、Phase枚举1..5；同Kind+指纹不可重复（Matches按身份/时间/完成次数/有序需求ID全集）；未决=Pending/InFlight/Unknown全局最多一个。Reserve拒绝坏状态/零负AttemptId/未知Kind/坏指纹/重复AttemptId/已记同Kind+指纹/存在任何未决，成功仅插入Pending并按AttemptId排序。invalid输入的拒绝态归一Empty，合法拒绝返回原state不变。
- `MarkInFlight(state,attemptId)`仅Pending→InFlight；`SettleInFlight`仅InFlight按调用方明确结果Confirmed/BusinessRejected/Unknown进入相应终态/未知；非法枚举/不存在/错误相位明确拒。`ResolveUnknown`仅Unknown→Confirmed或BusinessRejected，再次Unknown/其他相位/Settle已终态都拒绝，不自动推断成功或到账。
- 保守粘性：任何Confirmed/BusinessRejected/Unknown即使已终态也不会从账本清掉；同Kind+指纹以后永远不能Reserve新尝试，BusinessRejected也不自动重试；同指纹新尝试需要独立显式恢复/对账设计（尚未实现）。存在Unknown全阻新预留；InFlight/Pending同样全局串行阻断；尚未接入资格证据PendingBlocks、冻结/板预算或Host。
- 新增3项Rules Facts：空合法/Reserve→Pending/未决阻其它/重复ID或同Kind+指纹/非法构造输入；Pending→InFlight→Confirmed、未知处理/仅显式ResolveConfirmed或BusinessRejected、错误来源/目标相位/outcome/ID全部拒、同指纹永不再Reserve而不同Kind或新指纹在已结清后可；坏状态null/default/乱序/重复ID、两未决+重复指纹、重复规范键、非法Kind/id/0/null指纹/枚举、坏state四入口归一Empty，Reserve同输入结构相等及哈希相同、重建指纹拷贝值Equal。
- 本轮重建并实际完整跑Rules597（594+3）与Game166（重跑），总计763，0警告0错误。测试期间修正了fixtures的错误预期（Pending首条需要先结清才能作为后续预留起点；错误相位按实现明示，规范reason使用business-rejected连字符），未改变上述安全语义。
- 限制：仅内存不可变状态机，无严格codec/FileStore/耐久落盘/崩溃恢复/自动对账/手动Reopen/重试回滚；未验证真实回执、幂等或到账；无原子库存预留、冷却存证、实际presence/当前有效同步，无GameHost策略/发送/到账，不实现视频或分享路径。Reserve/MarkInFlight都是调用方给事实的纯线索，不是实机授权。

## 本轮新增（goal round 165）

- 新 `Rules/SpecialOrders/SpecialOrderHandinAttemptCodec.cs`：非视频交花尝试账本的严格v1规范JSON编解码。Serialize仅接受Rules.IsValid ledger，否则ArgumentException（null/default/乱序/非法指纹等）；精确输出`{"version":1,"entries":[...]}`不插空白、按ledger已升序AttemptId；条目8字段`attemptId,kind,npcId,dialogId,finishCount,cTimeUtcMs,requiredFlowerIds:[...],phase`全数值，全long/Int按InvariantCulture；空账本`entries:[]`。
- TryDeserialize：null/空白→`special-handin-attempt-json-empty`；JsonException（语法/尾随）→`...-json-invalid`；根非object或字段名/数不是精确version+entries、重复/未知/缺失/类型非整数→`...-schema-invalid`；version非1→`...-version-unsupported`（越int为schema-invalid）；entry精确8字段，requiredFlowerIds必须数组且每项整数，任一重复/未知/缺失/错值类型→schema-invalid不部分返回。数值读取先确认JsonElement.Number避免错类型异常泄漏。
- 解码候选后必须经`SpecialOrderHandinAttemptRules.IsValid`才返回：正且严格升序AttemptId、Kind7/8、Phase1..5、指纹身份/时间/数量与严格递增全正需求ID、同Kind+指纹规范唯一、全局未决<=1；坏业务字段/空需求数组/未排序或重复的需求ID/重复键/两Pending一律`...-state-invalid`、ledger null。输出拒绝仅为结构与状态校验，不证明任何真实发送/成功/库存或回执。
- 新增3项Rules Facts：空往返；含Confirmed与唯一Pending的两条混合Kind、finish=0、身份/时间/需求ID long.Max边界，精确JSON断言、结构值Equal/同哈希、重复需求值与重建独立数组序列核对；null空白/坏语法/根/重复/未知/缺字段/字符串/小数/null数组元素/错类型等完整分类不返回部分；版本0/2/-1/越int；非法AttemptId0/乱序/重复id同键/坏Kind/Phase0或6/坏npc/空未排序重复IDs/多未决均state-invalid；超long数值schema-invalid；Serialize null/default/非法状态ArgumentException。
- 本轮重建后分别实际完整跑Rules600（597+3）与Game166（重跑），总计766，0警告0错误。
- 限制：严格编解码只保证已给定合法内存账本结构，不观察真实结果；无FileStore/临时写/锁/回读/掉电或恢复、无自动推进/对账/未知解决证据；未接入资格或Host、无库存预留或发送、无视频/分享/SDK路径，候选或可编码状态均非授权。

## 本轮新增（goal round 166）

- 新 `Game/SpecialOrders/SpecialOrderHandinAttemptFileStore.cs`：`SpecialOrderHandinAttemptFileStatus Missing=0/Valid=1/Invalid=2`；`SpecialOrderHandinAttemptFileRead(Status,Ledger?,Error)`；账本为Rules不可变有序尝试状态。仅显式路径存储，不拥有网络/同步来源或自动状态推进。
- 构造拒绝null/空白/whitespace并抛ArgumentException，Path.GetFullPath和FullPath；Read先Directory.Exists(_path)判Invalid `special-handin-attempt-file-read-failed`，不把目录目标误报Missing；仅无文件Missing/null/null且不创文件；有效文件UTF8读取经Codec.TryDeserialize，Valid返回结构值账本/error null，解码失败Invalid/null/codec原始错误（fallback），IOException/Unauthorized→Invalid/null/read-failed。Read只读，不自动推进、不对账Unknown、不删已终态、不改坏文件。
- Write先ArgumentNullException null、Codec.Serialize验证完整合法账本（default/非法条目抛ArgumentException）后才建目录；lock内同父目录唯一隐藏tmp CreateNew/Share.None/WriteThrough，无BOM UTF8写规范JSON，Flush(flushToDisk:true)，File.Move(temp,path,overwrite:true)替换，finally清自己的tmp；写IO/权限异常外抛不宣称持久化。合法重写才覆盖原状态，不自动获取租约。
- 可选`TryAcquireExclusiveLease(out error)`建立.lock同路径OpenOrCreate/ReadWrite/Share.None/DeleteOnClose合作流；被占→null/`special-handin-attempt-file-lock-busy`；IO权限→unavailable；IDisposable幂等释放不等待/不强制；Read/Write不自动持租约，测试确认持有期间仍可写。
- 新增3项Game真实系统临时目录测试：缺失不创文件→Write Empty精确JSON、新实例Valid空账本；Reserve后写Pending→新实例值Equal/真实Pending，仍不能同键再预留；写经InFlight→Confirmed加第二Pending（id4 Decorate）→读回两条有序阶段且原pending对象未变/未决阻断；无tmp/lock残。构造空白/Write null/default/bad绑定state异常且不建目录；坏JSON文件Read Invalid schema并保持内容，非法Write不覆盖，之后合法Write恢复；数据路径目录Invalid read-failed。租约同/跨实例互斥、持有仍可Write、Dispose可重取、lock清除。
- 本轮分别实际完整跑Rules600（无规则改动重跑）和Game169（166+3真实临时目录），总计769，0警告0错误。
- 限制：仅单文件显式存储/进程内门保护，可选租约不自动读写保护；fsync/rename尽力，无目录fsync、掉电恢复、版本迁移、多键事务或协调器/回读确认；无自动推进/Unverified/Unknown对账、真实回执/库存预留/授权来源/时钟；未接Host或发送，仍不实现视频/广告/分享/SDK。存储成功仅说明写入了结构合法状态，不代表发送或到账。

## 本轮新增（goal round 167）

- 新 `Game/SpecialOrders/SpecialOrderHandinAttemptCoordinator.cs`：状态Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified/Observed；结果`(Status,Reason,Ledger?)`。构造要求非null FileStore，不绑定网络、账号、时间或真实动作；只持久化调用方显式状态的纯生命周期，不是库存预留或发送。
- `Inspect()`合作租约→_store.Read；Missing按Empty、Invalid→Unavailable原因/null；Valid结构校验IsValid；成功Observed+reason observed+当前账本，不写/不推进/不对账/不清终态。
- 四个显式写操作：`Reserve(attemptId,kind,fingerprint)`、`MarkInFlight(attemptId)`、`SettleInFlight(attemptId,outcome)`、`ResolveUnknown(attemptId,outcome)`。每项均租约→读→Rules transition→若拒绝返回Rejected+原因+原当前state不写；若未变化Applied不写；否则_store.Write(next)（IO/权限→PersistenceFailed reason persist-failed/null）；再_store.Read必须Valid+结构Equals next才Applied原因与next，否则PersistenceUnverified persist-unverified/null，不声称持久化成功。
- 未自动推断任何结果：Unknown只能调用方用显式ResolveUnknown解决（Confirmed/BusinessRejected），不会自动重试；同键Confirmed或BusinessRejected后永远不再Reserve，未决继续全局阻；正常陈旧调用错误相位被拒且账本不变。无库存实扣/缺货三态/自动确认到账，仍不发送或接入视频。
- 新增3项Game真实临时目录测试：空文件缺失→Inspect Observed空；Reserve Pending持久化→新协调器仍见，第二Reserve未决拒绝且文件不变；MarkInFlight/Confirmed持久化，陈旧Mark拒绝且不变，同键不同ID仍order-already-recorded；新指纹Decorate第二尝试可Reserve但未决阻第三；转Unknown显示与第一Confirmed共存，显式BusinessRejected解决后新协调器读回resolved；错误Resolve/重复键均不写，无tmp或lock残留。
- 无效构造null store ArgumentNull；invalid id/kind/null指纹由Rules拒且不创建数据文件；不存在id的操作拒；坏JSON账本Inspect与四写皆Unavailable+codec原因/null且原文件不变，空文件json-empty不覆盖。持有外租约期间Inspect/各写Unavailable lock-busy；已持久Pending后把合法文件设只读，MarkInFlight真实IO权限失败→PersistenceFailed/null，Inspect仍Pending且无tmp/lease，恢复权限再Mark成功。
- 本轮重建并完整实跑Rules600（无规则改动重跑）和Game172（169+3），总计772，0警告0错误。PersistenceUnverified分支已实现，尚无确定性故障注入实测，不宣称覆盖。
- 限制：单账本文件合作协调，租约可选且仍非跨进程强制锁/多文件事务，无目录fsync掉电实测/版本迁移/回读Unverified恢复；没有真实发送、请求幂等、超时处理、回执分类、Unknown自动对账/重试恢复、真实库存预留/冻结、经验或共享板权威来源、GameHost/策略接线；全过程纯本地状态。任何Applied只表示本地状态写入核实，不是已发送/到账/授权。

## 本轮新增（goal round 168）

- 新 `Rules/SpecialOrders/SpecialOrderHandinAdmissionRules.cs`：`Evaluate(policy,evidence,freeze,currentFingerprint,observedMissingInventory,boardFacts,ledger)`返回`SpecialOrderHandinAdmissionDecision(Eligible,Reason)`。只做纯内存准入组合，不调用Coordinator/FileStore、不Reserve、不发送，不把绿结果当授权。
- 顺序：先调用既有`SpecialOrderHandinPrecheckRules.Evaluate`；不合格保留原资格/冻结/板预算原因，不再依赖ledger或currentFingerprint。预检通过后：坏ledger/null/default/规则不合法→`special-handin-attempt-state-invalid`；`currentFingerprint`缺失或Rules指纹非法→`special-handin-admission-fingerprint-invalid`；已有任意条同Kind(evidence.Kind)且`Matches`全指纹（无论Pending/InFlight/Confirmed/BusinessRejected/Unknown）→`special-handin-attempt-order-already-recorded`；任意条Pending/InFlight/Unknown→`special-handin-attempt-unresolved-blocks`；全过才`special-handin-admission-further-checks-candidate`。
- 必须显式有效当前订单指纹：发现测试初版传null current导致Matches不匹配而错误放行已记录Satin；已把缺/无效current在ledger之后保守拒，并增加两用例，同Kind终态/未决绝不再准入。不同Kind或不同完整指纹、且无其它未决时仍可候选；Unknown显式Resolve为BusinessRejected只解除全局未决，该Satin历史指纹仍不再准入，但同fingerprint的Decorate或另一指纹可候选。
- 仍未自动预留或推进：准入绿只说明此刻纯输入满足，调用者必须单独显式Reserve得到持久Pending并有真实发送门才可能写；Reserve与Inspect之间无原子事务，本层不保证并发或多快照线性化。evidence.PendingBlocks=true仍在预检先阻，不能用账本空绕过。
- 新增3项Rules Facts：空ledger绿候选；同指纹各Kind终态Confirmed/BusinessRejected/Pending/Unknown同kind不再录；不同Kind/不同Npc指纹confirmed可候选；Pending/InFlight/Unknown全阻其它kind/fp，显式解析后限制解除；null/default/坏entry ledger全拒；禁用策略/Video Unknown/证据pending/blocks先于无效ledger；缺/坏current指纹拒，冻结指纹变化+库存回升且有效ledger绿、原指纹仍服冻结或库存不足；板停止点/satin达界先阻；绿不写账本。
- 本轮重建后分别实际完整跑Rules603（600+3）与Game172（重跑），总计775，0警告0错误。
- 限制：仅纯Rules，未接Game层/Coordinator/FileStore/真实同步或库存；无原子Reserve+发送、真实回执/发送/到账、自动Unknown对账/重试恢复、耐久冻结/预算事实来源或Host策略。仍不实现视频奖励/广告分享/SDK，所有绿均非实机授权。

## 本轮新增（goal round 169）

- 新 `Game/SpecialOrders/SpecialOrderHandinAdmissionFilePreflight.cs`：状态`SpecialOrderHandinAdmissionFileStatus Candidate=0/Rejected=1/AttemptStateUnavailable=2`；结果`(Status,Reason,Ledger?)`；构造store null用ArgumentNullException.ThrowIfNull，内部建立同store的`SpecialOrderHandinAttemptCoordinator`。仅只读预检，不创建新意图/不写账本/不发送。
- `Evaluate(policy,evidence,freeze,currentFingerprint,observedMissingInventory,boardFacts)`每次先调用coordinator.Inspect()：仅当Observed且有账本才继续，否则AttemptStateUnavailable+Inspect原因+Ledger null。故租约被占、数据路径坏、空/坏JSON/schema/状态无效均先于输入资格失败，即使policy默认关也不会绕过不可读账本检查。Observed后用该真实读回ledger调用`SpecialOrderHandinAdmissionRules.Evaluate`：Candidate仅当Eligible true，Rejected直接保留纯规则原因，返回当次ledger快照。
- 读操作会经可选合作租约短暂建立/删除.lock和父目录，但不创建或重写数据文件；Candidate/Rejected都不Reserve、不Mark、不推进、不清除旧账本。只读文件可被Evaluate读取并Candidate；与另一显式写入之间没有跨文件/跨调用锁，结果只是快照非原子授权。
- 新增3项Game真实临时目录测试：缺失账本green Candidate且无数据文件/lock→Coordinator显式Reserve Satin Pending→同指纹预检Rejected order-already-recorded带Pending快照，另一Kind+新指纹Rejected unresolved-blocks；显式转BusinessRejected后同指纹仍Rejected order-already-recorded，其它Kind或新指纹Candidate且文件账本保持原样；候选与拒绝均不改状态。
- 输入门：默认关→disabled，Video Yes→video-guard，PendingBlocks证据true→pending-blocks，库存不足、当前指纹null→admission-fingerprint-invalid（Rejected）、缺货冻结同指纹低库存拒、板49拒；合法原账本PENDING不被这些预检修改。坏store测试：持外租约期间Candidate及默认关输入均Unavailable lock-busy；settled账本设只读后Inspect仍Candidate且文件字节不变、无lock；覆写坏JSON/空文件分别Unavailable schema-invalid/json-empty且占位原样不修复。
- 本轮分别重跑实际完整Rules603（无规则改动）和Game175（172+3，重建），总计778，0警告0错误。
- 限制：只读纯本地文件预检，仍由调用方提供真实资格/冻结/库存/预算事实；无网络/同步读取/时钟/库存预留、无操作与读取之间的原子保护、无自动Reserve/持久意图调用串联、无回执/结果证据/reconcile/恢复/未核实重试；未接GameHost/Cli/真实传输，不实现视频奖励/分享/SDK。Candidate仍需后续显式Reserve并对接真实合规发送，当前不是实机授权。

## 本轮新增（goal round 170）

- 在已有 `Game/SpecialOrders/SpecialOrderHandinAttemptCoordinator.cs` 增加`AdmitAndReserve(attemptId,policy,evidence,freeze,currentFingerprint,observedMissingInventory,boardFacts)`并抽取已有写后校验为Persist helper（原Reserve/Mark/Settle/Resolve行为与测试保持）。方法不另建文件，不是新发送器。
- 同一`TryAcquireExclusiveLease`合作租约内：读取账本（Missing→Empty、Invalid→Unavailable原因/null）→用本次真实读回ledger调用`SpecialOrderHandinAdmissionRules.Evaluate`；若拒则Rejected+纯Admission原因+当前ledger且不写→通过后以`evidence.Kind`和有效`currentFingerprint`调用`SpecialOrderHandinAttemptRules.Reserve`；id非法/未知等Reserve拒绝也Rejected原ledger不写→Reserve仅生成pending，调用已有Persist：合法后_store.Write(next)→再_store.Read结构Equals才Applied，反之IO失败PersistenceFailed/null或未核实Unverified/null。
- 将上次只读预检与预留之间竞态缩小到同一文件合作租约内串行：AdmitAndReserve不先返回scoped Candidate再另起租约；但资格证据/库存/冻结/预算均为外部调用方内存事实，不是实时权威读取；租约仅合作且Read/Write API仍可绕过，不保证外部并发或强制锁，跨文件/跨服务非原子。
- Applied仅说明本地已合法持久化出一条Pending意图（reason仍是Rules reserved-in-memory），不标记InFlight、不调用任何发送、不占真实花材、不确认到账。Pending按既有规则全阻任何新Reserve；无实际调度器和Dispatcher时它是供未来受控发送前使用的占位，必须显式推进/对账，不能误当已发送。
- 新增3项Game真实临时目录测试：全新路径green预留→Applied+Pending id7，重新实例Inspect读回相同ledger仍Pending；再Reserve同id7/同key→Rejected order-already-recorded，另一Kind+新指纹→Rejected unresolved-blocks且文件保持原样，未自动MarkInFlight，无tmp/lock。
- 无效/失败：默认关/视频Yes/null当前指纹/板49/冻结库存不足均Rejected原理由；attemptId0虽输入green亦Rejected id-invalid且不写数据文件。首个意图显式InFlight→BusinessRejected后，同Kind+指纹新id8仍order-already-recorded，只有其它指纹npc9的新id8可Applied产生两条有序记录（第一终态、第二Pending）并被新实例读回；无tmp/lock。
- 可用性/IO：已持久Empty账本被外部租约占用时AdmitAndReserve→Unavailable lock-busy/null，释放后仍Empty；覆盖为坏JSON schema→Unavailable schema-invalid/null、文件原文不变；合法Empty文件设只读后green预留真实写失败→PersistenceFailed persist-failed/null且Inspect仍Empty无Pending无tmp/lock，恢复可写后同id11预留成功为Pending。
- 本轮重建并实际完整跑Rules603（无规则改动、重跑）与Game178（175+3），总计781，0警告0错误。PersistenceUnverified分支沿用既有实现，仍未确定性故障注入实测。
- 限制：仅本地单文件合作预留状态，无强锁/真正的全局原子、无耐久服务端幂等键/回执证据/真实库存与缺货源、无到期回收/自动推进/自动重试/Unknown对账或掉电恢复实测；未接GameHost/真实传输/CLI/调度。不实现视频奖励/广告/分享/SDK，受保护通过/Applied/Pending均不是实机授权、请求成功或到账。

## 本轮新增（goal round 171）

- 开始顾客订单拒单冷却持久化切片，新 `Rules/CustomerOrders/CustomerOrderRejectCooldownCodec.cs`：为既有`CustomerOrderRejectCooldownSnapshot(IReadOnlyList<CustomerOrderRejectCooldownEntry(NpcId,BlockedUntilUnixMs)>)`提供严格v1规范JSON编解码；仍是账号范围纯快照，不观察失败/不执行自动拒单。
- Serialize先CustomerOrderRejectCooldownRules.IsValid：null/nonvalid快照抛ArgumentException；输出精确`{"version":1,"entries":[{"npcId":...,"blockedUntilUnixMs":...},...]}`无空白，按NpcId升序，空快照固定`entries:[]`。保留任意正NPC及正until（包括long.MaxValue、过期值不自动删），不会发明只允许10min固定until的额外约束。
- TryDeserialize：null/空白→`customer-order-cooldown-json-empty`；JsonException/尾随→`customer-order-cooldown-json-invalid`；根/字段精确version+entries、entries数组、每项精确npcId+blockedUntilUnixMs且必须Number并可TryGetInt64/32→否则`customer-order-cooldown-schema-invalid`不部分返回；version非1→`customer-order-cooldown-version-unsupported`（非int/越int为schema）。先检查ValueKind再读数值避免错类型异常。
- 解析后按NpcId升序规范化成候选快照并验证既有Rules有效（npcId/until均为正且NpcId唯一）；重复NPC（无论同值或不同until）/零负id或until/坏条目→`customer-order-cooldown-state-invalid`、snapshot null。输入顺序可不同但输出规范升序，重复仍拒；仅有结构值，不证明失败发生/拒单已发送/冷却应启用。
- 新增3项Rules Facts：空精确JSON及合法性；无序4条含long.Max NPC/until往返排序/精确值、Rules.IsBlocked到截止不阻；null/空白/坏语法/根/重未知缺字段/字符串小数null/非数组；版本0/2/-1越int、npc0/-2、until0/-1、重复NPC、超long边界、Serialize null/坏数组/非正/重复条全拒。
- 本轮重建后分别实际完整跑Rules606（603+3）与Game178（重跑），总计784，0警告0错误。
- 限制：仅严格编解码；尚无CustomerOrders FileStore/租约/写回读/协调器、账号实际持久路径/时间来源/失败分类、重复记录/到期清理策略，不自动拒单、不调用订单API/不发送；未接Host或真实同步，保留默认关闭与人工授权边界。

## 本轮新增（goal round 172）

- 新 `Game/CustomerOrders/CustomerOrderRejectCooldownFileStore.cs`：`CustomerOrderRejectCooldownFileStatus Missing=0/Valid=1/Invalid=2`；`CustomerOrderRejectCooldownFileRead(Status,Snapshot?,Error)`；显式路径存储顾客订单自动拒单失败冷却快照。仅存储/读取，不拥有实际失败分类、账号认证或时间源，不执行自动拒单。
- 构造拒绝null/空白/whitespace并抛ArgumentException，Path.GetFullPath；Read先Directory.Exists目标判Invalid `customer-order-cooldown-file-read-failed`不误报缺失；无文件Missing/null/null不创建；有效读UTF8经Codec：Valid返回规范化Snapshot/error null，codec失败Invalid/null/原codec错误（fallback file-invalid），IOException/Unauthorized→Invalid/null/read-failed。Read只读不记录失败、不执行拒绝、不自动删过期NPC条目、不改坏文件。
- Write先验证参数：null抛ArgumentNullException，非null不合法Snapshot（规则非法/重复NPC/非正）Codec抛ArgumentException且尚未创建目录；验证后lock内建父目录、同目录唯一隐藏tmp CreateNew/Share.None/WriteThrough无BOM UTF8规范JSON、Flush(flushToDisk:true)、Move(temp,path,overwrite:true)，finally删自己tmp；写IO/权限异常外抛不宣称持久化。合法输入无序快照按顾客ID规则还是同一快照但落盘为升序canonical，回读按升序。
- 可选`TryAcquireExclusiveLease(out error)`打开`.lock`同路径OpenOrCreate/ReadWrite/Share.None/DeleteOnClose；持有者互斥返回null/`customer-order-cooldown-file-lock-busy`，IO权限错误unavailable；IDisposable幂等释放、不等待不抢锁；Read/Write不自动获取，持有租约仍可写，纯合作可选。
- 新增3项Game真实临时目录测试：缺失不建文件→Empty精确JSON→新实例Valid空；规则记录NPC5失败→读回blockedUntil Now+600000，截止恰不阻；随后延长NPC5并新增NPC2，回读分别为Now+600000与Now+601000，较早失败不缩短截止，原failed5未变、回读两条有序截止值；手工无序快照写后规范文件精确JSON及读回按NpcId[3,9]；无tmp或lock。
- 非法输入：构造空白/null Write/bad Snapshot/重复NPC/非正NPC或until抛异常且不建目录；坏JSON账本Read Invalid/null schema并保留原文，后续非法Write不覆盖；覆盖为not-json再读json-invalid保留原样；合法Write Empty恢复Valid；数据路径目录Invalid read-failed；无tmp。租约两实例互斥/同实例重复拒绝/持有期间仍可写正确快照/Dispose幂等释放可重取/lock删除。
- 本轮分别实际完整跑Rules606（无规则改动、重跑）与Game181（178+3真实临时目录），总计787，0警告0错误。
- 限制：单文件显式路径与进程内门，原子tmp/fsync/Move尽力无目录fsync掉电恢复实测/迁移；可选租约无自动读保护；无协调器/回读确认/账号账本绑定/真实10分钟失败来源/重复调用分类/自动过期清理策略；未接任何自动拒单流程/订单API/主机发送，默认关闭。Valid或Recorded不是失败发生或动作授权。

## 本轮新增（goal round 173）

- 新 `Game/CustomerOrders/CustomerOrderRejectCooldownCoordinator.cs`：状态Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified/Inspected；结果`(Status,Reason,Snapshot?,Blocked?)`。构造store null用ArgumentNullException.ThrowIfNull。仅单文件显式路径协调冷却快照，不做账号认证/实际账号范围隔离（由调用方选择对应路径）。
- `Inspect(npcId,nowUnixMs)`在TryAcquireExclusiveLease租约下只读Read；Missing→Rules.Empty、Invalid→Unavailable(codec原因)/null、结构校验通过后调用既有`IsBlocked(snapshot,npcId,now)`。正npc和正now时blocked→Inspected/`customer-order-reject-cooldown-blocked`，否则not-blocked；对零负参数仍conservative Blocked true并返`...arguments-invalid-conservative`不抛不写。过期条目只判不阻不删；其它npc互不阻断（租约会在缺失路径创建瞬态父目录/.lock，不写数据文件）。
- `RecordExplicitRejectCallFailure(npcId,nowUnixMs)`只接收调用方明确输入，不解析错误/不推断调用失败、不执行拒单：租约读Missing→Empty，非法/损坏→Unavailable原文件不动；验证通过后调`CustomerOrderRejectCooldownRules.RecordRejectCallFailure`。参数无效返回Rejected+`customer-order-reject-cooldown-arguments-invalid`+原快照、不写；Accepted后新/更新NPC直到now+600000ms饱和，绝不缩短该NPC旧until，其它NPC保留，按NPC升序。结构比较Same逐条目NpcId/until相等；相同则Applied recorded不写，变化才_store.Write(next)，IO/权限→PersistenceFailed reason `customer-order-reject-cooldown-persist-failed`/Snapshot null/Blocked null；回读Valid且Same才Applied recorded+next，否则PersistenceUnverified null。
- 删除/清理策略、真实账号范围/时间源、失败分类、自动拒单调用与成功回执、策略默认开关接线均未实现；Blocked仅为调用方快照读取，不是对其他NPC请求放行或允许拒单的授权。
- 新增3项Game真实临时目录测试：缺失Inspect Inspected空/不阻断不建数据文件→显式失败NPC5 Now持久Now+600000且Blocked null；新实例Now+599999阻/Now+600000不阻仍保留值，别NPC不阻；加NPC2按ID有序，NPC5较早失败不减旧until，较晚失败延长至Now+601000；双NPC写回新实例仍各自正确、无tmp/lock。
- 无效：null store构造ArgumentNull；npc0/-1或now0/-1 Record Rejected arguments-invalid原快照不写；Inspect同参数conservative Blocked true arguments-invalid-conservative。覆盖坏JSON只读Unavailable schema-invalid/nulls原样，空文件json-empty不覆盖无tmp/lock。租约持有期间两操作Unavailable lock-busy nulls且释放后Empty；合法Empty设只读后真实Record→PersistenceFailed/null，只读Inspect仍不阻且Empty不修改无tmp/lock，恢复可写后Record Applied正确until。
- 本轮分别实际完整跑Rules606（无规则改动重跑）与Game184（181+3），总计790，0警告0错误。PersistenceUnverified分支沿用模式，尚无确定性故障注入实测。
- 限制：仅单文件合作协调，租约非强制；无跨文件/多NPC原子事务、目录fsync/掉电恢复/迁移；无真实账号绑定/API失败分类/自动拒单/发送/Host策略。冷却记录/Blocked/Applied均本地状态事实，不代表实际拒单发生、成功或授权。

## 本轮新增（goal round 174）

- 新 `Rules/CustomerOrders/CustomerOrderRejectAdmissionRules.cs`：独立于只读奖励ReleasePolicy的默认关拒单策略`CustomerOrderRejectPolicy(bool AutoRejectEnabled=false,bool UserExplicitlyConfirmedIrreversibleReject=false)`；显式证据`CustomerOrderRejectEvidence(NpcId,NowUnixMs,CanSafelyRejectConfirmed,PendingOrUncertainAttemptBlocks,SessionAndGuardAllow,CooldownLedgerWritableConfirmed,Cooldowns)`复用CustomerOrderTriState与冷却快照；结果`CustomerOrderRejectAdmissionDecision(Eligible,Reason)`。
- 拒绝顺序：policy null→policy-missing；!AutoRejectEnabled→customer-order-reject-disabled（即使其它字段坏也先关）；!UserConfirmed→not-explicitly-confirmed；evidence null→evidence-missing；NpcId<=0或Now<=0→arguments-invalid；!SessionAndGuardAllow→session-or-guard-blocks；CanSafelyRejectConfirmed非精确Yes（No/Unknown/非法枚举）→safety-unconfirmed；PendingOrUncertainAttemptBlocks true→pending-or-uncertain-blocks；!CooldownLedgerWritableConfirmed→cooldown-ledger-not-writable；Cooldowns null/非法→cooldown-unavailable；IsBlocked true→cooldown-active；全过才Eligible true further-checks-candidate。
- 安全边界：CanSafelyRejectConfirmed只是调用方汇总事实，本层不实现订单分类/服务错误源码，不把未知/等待同步/缺配方或未确认激活猜成可拒；WritableConfirmed只是调用方声明，本层不测试或写入文件系统；Cooldowns必须显式合法快照，Empty有效，过期值到截止不阻但不删。独立RejectPolicy不等于修改旧ReleasePolicy.AutoFlowEnabled，也不启用任何自动动作。
- 新增3项Rules测试：默认双false，null policy/关闭/未确认/证据null，全明确通过候选；零负npc/now、guard false、安全Unknown/No/非法枚举、pending true、writable false均原因为对应阻断；真实由Rules生成的冷却快照仅对应NPC在截止前阻，到截止或其它NPC可候选；with null及重复NPC非法快照unavailable；long.MaxValue饱和失败截止，在max-1受阻，max时刻不阻，Empty不修改。
- 本轮重建并分别实际完整跑Rules609（606+3）与Game184（重跑），总计793，0警告0错误。所有逻辑仅纯Rules，无真实拒绝/写账本/网络/回执。
- 限制：尚无Game读文件预检把真实冷却文件接此Rule、无真实策略配置/用户不可逆确认采集/可拒分类器/账本可写性实测、无pending/不确定性持久源/会话/经验保护来源；不调用拒单接口、不写冷却、不发送、无Host接线。Candidate只是进一步内部候选，不是拒单、到账或实机授权；默认关闭。

## 本轮新增（goal round 175）

- 新 `Game/CustomerOrders/CustomerOrderRejectAdmissionFilePreflight.cs`：`CustomerOrderRejectAdmissionFileStatus Candidate=0/Rejected=1/CooldownStateUnavailable=2`；结果`(Status,Reason,ObservedSnapshot?)`。构造store null用ArgumentNullException.ThrowIfNull，内部建同store的RejectCooldownCoordinator与保存路径。只读预检未来候选，不写文件/不记录失败/不拒单/不发送。
- 默认关先行：policy null、AutoRejectEnabled false、UserExplicitlyConfirmedIrreversibleReject false或evidence null直接调用纯Admission仅取拒绝原因，返回Rejected+原因+ObservedSnapshot null，不触碰store/不创建目录或lock（因此不会因关闭态查询损坏账本）。仅启用且明确不可逆确认且有evidence才进入真实冷却读取。
- 启用后先`coordinator.Inspect(evidence.NpcId,evidence.NowUnixMs)`在合作租约下读取实际文件：仅Inspected+Snapshot非null才继续，否则CooldownStateUnavailable+coordinator原因+null（租约忙、坏/空账本等）。随后`evidence with { Cooldowns = inspected.Snapshot }`覆盖调用方提供的Cooldowns，调用纯RejectAdmissionRules；调用方谎报Empty不能绕过真实已记录的该NPC冷却，调用方谎报active也不能压制实际到期。返回真实ObservedSnapshot。
- 其它安全/guard/pending/writable声明和纯准入顺序不变：纯拒绝直接返回Rejected原因+实际快照。纯通过后额外检查：若数据文件已存在且FileAttributes.ReadOnly标志被设置，返回Rejected `customer-order-reject-cooldown-file-readonly`+实际快照（不再Candidate）；GetAttributes IO/权限异常→CooldownStateUnavailable `customer-order-reject-cooldown-file-attributes-unavailable`保留已读快照；文件不存在则不做属性读取（不对缺失文件调用File.GetAttributes），由调用方声明可写继续。
- 测试过程发现初版只信调用方Writable声明：真实只读合法账本+调用方true仍Candidate；已加固为上述ReadOnly属性直接阻断并调整测试，绝不将该场景称可写。此检查仍只是明确只读属性负向线索，不测试创建临时文件/rename/ACL/剩余空间/掉电，不能证明可写；WritableConfirmed仍是调用方必须提供的显式事实，缺失false一律拒。文件缺失且父目录不可写仍可能被标Candidate，调用方必须负责实际写闸门与写失败停止。
- 新增3项Game真实临时目录测试：默认关/未显式确认/policy null/启用且已确认时的evidence null；缺省关闭无任何目录；enabled confirmed无文件返回Candidate+Observed empty且无data/lock。Coordinator先记录NPC5失败后调用方仍传Empty被Rejected cooldown-active带实际until；到截止或NPC6变Candidate且原JSON不变/无lock。
- 无效/不可用：enabled后npc0/now0→arguments-invalid（实际已读empty），guard false/safetyUnknown/pending true/writable false→对应Reasons且无data文件；真实有效NPC5已冷却、外部租约占住→CooldownStateUnavailable lock-busy/null原文件不变；合法文件设ReadOnly后writable true→Rejected file-readonly实际Snapshot保留值且原字节不变，writable false→ledger-not-writable；恢复可写再覆写坏JSON，enabled→Unavailable schema-invalid/null不覆盖；默认关即使坏文件仍Rejected disabled。
- 本轮分别实际完整跑Rules609（无规则改动重跑）与Game187（184+3），总计796，0警告0错误。
- 限制：纯本地只读候选检查+负向只读属性线索，无真实拒单分类器/不可逆确认采集/策略配置来源/会话与保护权威/账本可写性实测，无原子读判与后续写入，无自动拒单/冷却记录/成功回执/Host发送；Candidate不是动作授权，Blocked/CooldownStateUnavailable均只是只读视图。

## 本轮新增（goal round 176）

- 开始新域 `Rules/CyclicStory/CyclicStoryOrderCandidateRules.cs`（只做轮回故事纯读模型选候选；轮回便签尚无代码）。`CyclicStoryFact Unknown0/No1/Yes2`；`CyclicStoryOrderPolicy(SubmitEnabled=false,OnlyHighestExperience=false)`两者独立且高经验模式不能越权开启；常量ActivityType4003/ActivePhase2/MaxCandidatesPerCycle3。仅返回候选非授权。
- 纯输入`CyclicStoryOrderReadModel(ActivityExists,ActivityType,Phase,BatchId?,ServerTimeTrusted,SessionAndGuardAllows,MaterialAndResourceGuardAllows,ExpOrderNum?,ExpOrderMax?,ImmutableArray<CyclicStoryOrderSnapshot> Orders)`；订单显式`(OrderIdx,Ready,CoolingDown,RemainingCooldownMs?,EstimatedExperience?,AlreadyAttemptedThisCycle)`。不解析同步/不读资源实际库存、不推断经验到账、不观察冷却；所有事实调用方提供。
- 默认关及门顺序：policy null→missing；!SubmitEnabled→submit-disabled（OnlyHighest true也不能开）；model null→missing；!ActivityExists→activity-missing；type!=4003→activity-type-invalid；phase!=2→phase-not-active；!ServerTimeTrusted→time-untrusted；!SessionAndGuardAllows→session-or-guard-blocks；!MaterialAndResourceGuardAllows→resource-guard-blocks；BatchId null/<=0→batch-invalid；ExpOrderNum/ExpOrderMax null/负或used>max→experience-quota-unknown；两值有效且相减=0→experience-quota-exhausted。仅正剩余继续。
- 订单模型 fail-closed：Orders default/条目null/OrderIdx<0/重复OrderIdx/Fact非法枚举/RemainingCooldownMs负/EstimatedExperience负均整表拒绝`order-model-invalid`零候选；Orders空是合法模型但无候选。普通模式只取Ready==Yes且AlreadyAttemptedThisCycle=false，按输入顺序Take(min(3,remQuota))，不因冷却/经验未知而自行推断额外过滤；保留EstimatedExperience可空。仅高经验模式只取Ready Yes、未attempted、CoolingDown精确No、RemainingCooldownMs精确0、EstimatedExperience非null非负，经验降序再OrderIdx升序取1；无合格→no-highest-experience-eligible-order。普通空→no-eligible-order；成功仅Candidates线索不写入不扣资源。
- 新增4项Rules Facts：默认双false与高模式不启用、null策略/模型、活动假/类型4002等/各非2 phase/不可信时间/会话guard/资源guard/batch null0负、Batch max边界；额度used/max null负/used>max/equal耗尽，rem1/2/3上限收紧与>3仍3、原顺序、不ready/attempted/冷却/经验null过滤、空无候选；高模式过滤冷却Unknown/剩余正或null/attempted/不ready/经验null，经验同值OrderIdx升序（9优先30），全0经验合法允许选小idx，remQuota1不影响最高值选择，经验负整表invalid；重复/负idx/坏Fact枚举/负余时/负预计经验/default数组/null条目；正常green单候选。
- 本轮重建后分别实际完整跑Rules613（609+4）与Game187（重跑），总计800，0警告0错误。测试初版fixtures两处预期错误已按规则更正：剩余额度循环需同时设已用=0；高经验模式额度1仍先选经验最高50而非idx2。
- 限制：仅轮回故事候选选择纯模型，无真实活动/batch解析、资源库存/冷却/经验权威来源；AlreadyAttemptedThisCycle仅是调用方布尔，无耐久尝试账本/同键幂等/回执/Unknown/恢复。无轮回便签任何实现（自然推进/纯领/recvMap/槽位验证/enter风险都未触碰），无活动enter或recvOrderRwd/recvTaskRwd/分享/广告/SDK/网络/Host。候选不是动作授权，活动仍默认关且无发送器。

## 本轮新增（goal round 177）

- 新 `Rules/CyclicStory/CyclicStoryAttemptRules.cs`：纯内存轮回故事订单奖励尝试账本，不读写存储/不发送。`CyclicStoryAttemptKey(BatchId,PeriodKey,OrderIdx)`：BatchId>0、OrderIdx>=0、PeriodKey必须非null/非空白且视为不透明字符串（ordinal记录相等，大小写/前后空格不自动归一）；BatchId是调用方batch/实例标签，PeriodKey是显式周期标签，二者均未从真实同步验证。
- `CyclicStoryAttemptPhase Pending=1/InFlight=2/Confirmed=3/BusinessRejected=4/Unknown=5`；`Outcome Confirmed=1/BusinessRejected=2/Unknown=3`；`Entry(AttemptId,Key,Phase)`；`Ledger(ImmutableArray entries)`带Empty与结构值Equals/GetHashCode（逐AttemptId/Phase/Key，绕过不可变数组引用相等）。
- `IsValid`要求entries非default、条目非null、AttemptId正且严格升序（唯一）、Key合法、Phase枚举1..5、Key在整个账本唯一、Pending/InFlight/Unknown未决全局最多一个。`Reserve(state,attemptId,key)`按坏state→id非法→key非法→id已记→同Key已记（任何阶段含终态）→存在未决的顺序拒；仅全通过插入Pending并按AttemptId升序。坏输入/坏state返回原合法state或归一Empty，不部分修改。
- `MarkInFlight`仅Pending→InFlight；`SettleInFlight`仅InFlight接收明确Outcome→Confirmed/BusinessRejected/Unknown；非法outcome/不存在/相位不对拒。`ResolveUnknown`仅Unknown→Confirmed或BusinessRejected；再次Unknown/其他outcome/非Unknown相位拒。无自动推断、自动回滚、删除终态、把BusinessRejected重开或新增恢复API；同Key以后永远无法Reserve，其他未记Key在无未决时方可Reserve（必须另有受信周期来源；见限制）。
- 安全性：任一未决全局阻断并发新预留（即使不同目标）；Unknown只能调用方显式权威对账，未对账前全阻；P1 default policy仍由上一轮CandidateRules管，本账本自身无Enable开关，必须由未来策略层仅在明确候选后才调用Reserve，当前无该接线/发送。
- 新增3项Rules Facts：空合法/单Pending可预留；非法id/key batch/order/period空白/null；重复id、同目标任何阶段、未决阻断其它目标；Pending→InFlight→Confirmed序列/严格相位/非法outcome/不存在；sent BusinessRejected/Unknown终态同键不可重试而其它order/period在新一轮可再记；Unknown阻断新键至显式ResolveConfirmed或BusinessRejected；错误解账本/phase一律拒且原Unknown保留；坏state多种default/null/乱序/重复id/两未决/重复目标/坏phase/null key/白space；坏state四入口都归一Empty；重放同Reserve值相等同哈希，Key字符串副本重建/InFlight两路径值哈希一致，终态不等同。
- 本轮重建后分别实际完整跑Rules616（613+3）与Game187（重跑），总计803，0警告0错误。
- 限制：仅内存值状态机，无codec/FileStore/版本迁移/掉电恢复/锁/协调器/Host。无Activity实例独立认证、无服务端周期来源或反回拨；若调用方错误/本机回拨传入新PeriodKey，纯账本会当成新目标允许Reserve，所以绝不能凭此实现跨周期解封。AlreadyAttemptedThisCycle尚未由本账本派生/整合，活动额度/资源/冷却门未组合；无enter/recvOrderRwd/分享/SDK/网络/奖励到账证据。Reserved/Applied仅为本地纯状态线索，非动作授权或成功回执。

## 本轮新增（goal round 178）

- 新 `Rules/CyclicStory/CyclicStoryAttemptCodec.cs`：对轮回故事尝试账本提供严格v1规范JSON编解码。Serialize先Rules.IsValid，否则ArgumentException（null/default/乱序/重复/坏key等）；输出精确`{"version":1,"entries":[...]}`无空白、按账本已有升序AttemptId，每项5字段`attemptId`数值、`batchId`数值、`periodKey`由JsonSerializer.Serialize生成的JSON字符串、`orderIdx`数值、`phase`数值。PeriodKey文字原样不透明：保留大小写、前后空格、Unicode、换行/制表等经JSON转义往返；不归一化。
- TryDeserialize：null/空白→`cyclic-story-attempt-json-empty`；JsonException（坏语法/尾随/字符串内未转义控制字符）→`cyclic-story-attempt-json-invalid`；根必须object且精确version+entries、entries必须array、每条必须object精确五字段且重复/未知/缺失/错类型（含periodKey非字符串/null、数值为字符串/小数、bool等）→`cyclic-story-attempt-schema-invalid`；version非1→`cyclic-story-attempt-version-unsupported`（非int/越int schema-invalid）。整数先ValueKind.Number并TryGetInt64/32，periodKey先String再GetString并捕获InvalidOperationException（实际上不会对String抛，防御保留）。
- 结构解析后构建`CyclicStoryAttemptLedger`并调用IsValid：AttemptId正严格升序、BatchId>0、PeriodKey非null/非空白（仅Unicode空白也无效）、OrderIdx>=0、Phase1..5、目标唯一、未决<=1。任一坏业务值/重复ID/同目标重复/乱序/两Pending → `cyclic-story-attempt-state-invalid`、ledger null，不部分返回。JSON合法但period空白先过schema再由state-invalid拒。字符串规范化仅发生在Codec跨JSON转义，语义仍应逐字符相同。
- 新增4项Rules Facts：空精确JSON；Confirmed id1 + Pending id5不同batch/period/order精确JSON与结构Equal/哈希Equal、long.MaxValue attempt/batch和带空格period往返、JsonDocument顶层精确；中文/emoji/换行/制表的Opaque period往返、DAY-1大小写区分、空字符串/空格/tab/NBSP状态无效，带前后空格有效且不裁剪；null/空白/坏JSON/根/重未知缺字段/数值错类型/period null或数字/越long分类；版本、坏id/batch/order/phase/顺序/重复/多未决/坏state，Serialize null/default/非法状态ArgumentException。
- 本轮重建后分别实际完整跑Rules620（616+4）与Game187（重跑），总计807，0警告0错误。测试期间修正测试fixture：原JSON字符串中的tab需以`\t`转义，否则是合法拒绝的json-invalid而非state-invalid；未改生产codec语义。
- 限制：纯编解码不证明账本/周期真实；无FileStore/临时写/锁/回读/恢复/迁移/协调器，无到达/确认回执；PeriodKey仍仅调用方不透明标签，本层不验证服务器周期或防本机回拨，Codec往返/合法≠可跨周期解封或授权。未与Candidate/资源/防重整合，未接Host、便签或任何RPC。

## 本轮新增（goal round 179）

- 新 `Game/CyclicStory/CyclicStoryAttemptFileStore.cs`：`CyclicStoryAttemptFileStatus Missing=0/Valid=1/Invalid=2`；`CyclicStoryAttemptFileRead(Status,Ledger?,Error)`；显式路径保存轮回故事订单奖励尝试账本（Rules不可变有序类型）。只存储/读取，不进入活动或观察发奖结果，不改变PeriodKey或阶段。
- 构造null/空白/whitespace路径抛ArgumentException，Path.GetFullPath与FullPath；Read先Directory.Exists数据路径→Invalid `cyclic-story-attempt-file-read-failed`不误报缺失；无文件Missing/null/null不创建；有效UTF8读→Codec.TryDeserialize：Valid+ledger+error null，codec错误Invalid/null/原codec原因（fallback file-invalid）；IOException/Unauthorized→Invalid/null/read-failed。Read不改坏文件、不自动推进、不清历史/终态/不切周期。
- Write：null→ArgumentNullException；Codec.Serialize验证合法整账本，否则ArgumentException且不建目录；lock内建父目录、唯一隐藏tmp CreateNew/Share.None/WriteThrough、无BOM UTF8规范JSON、Flush(flushToDisk:true)、File.Move(temp,path,overwrite:true)原子替换；finally只删自己的tmp。IO/权限异常外抛不冒充保存成功。PeriodKey经Codec JSON转义保存保真，不做大小写或空白归一化（原样保存）。
- 可选`TryAcquireExclusiveLease(out error)`在数据路径+`.lock`建OpenOrCreate/ReadWrite/Share.None/DeleteOnClose合作流；占用→null/`cyclic-story-attempt-file-lock-busy`；权限/IO→unavailable；返回IDisposable幂等释放不等待/不抢锁。显式说明Read/Write不自动获取租约，持有租约时仍可写（纯合作可选）；不提供跨文件/账号/服务端权威周期保护。
- 新增3项Game真实临时目录测试：缺失不建文件→Empty精确JSON新实例Valid空→Rules.Reserve创建Pending(id1 batch99 period day-1 order0)写→新实例Valid值Equal/真实Pending且同目标再Reserve被拒，原内存pending未变；显式MarkInFlight→Confirmed加第二Pending(id4 batch100 day-2 order2)写→新实例两有序条目[1 Confirmed,4 Pending]正确，不自动推进，未有未决策略仍阻新key5，无tmp/lock。
- 非法输入：构造null空白抛ArgumentException、Write null ArgumentNullException、default ledger/AttemptId0/period空白/重复id等ArgumentException且不创建目录。覆盖坏schema JSON→Read Invalid schema-invalid/null，原字节不变且非法Write不覆盖；坏语法not-json→json-invalid保持；写合法pending恢复Valid；数据路径实际目录→Invalid read-failed；无tmp残留。
- 租约测试：同store与不同store实例再取均busy/null，持有中Write后Read仍值Equal（合作非强制），Dispose两次幂等lock删除，之后可重取并释放lock删除。
- 本轮分别实际完整跑Rules620（无规则改动、重跑）与Game190（187+3真实临时目录），总计810，0警告0错误。
- 限制：仅显式单文件存储+进程内门+可选合作租约；fsync/rename尽力无目录fsync/掉电恢复实测/跨进程强制锁/版本迁移/临时文件恢复。无协调器/回读确认/账号范围认证/真实服务端周期防回拨；没有enter/recvOrderRwd/回执/奖励到账证据/Host/发送。存储Valid仅结构可读，非尝试或动作授权，不能独立证明奖励已到账。

## 本轮新增（goal round 180）

- 新 `Game/CyclicStory/CyclicStoryAttemptCoordinator.cs`：状态`Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified/Observed`；结果`(Status,Reason,Ledger?)`；构造store null用ArgumentNullException.ThrowIfNull。仅显式文件上的纯生命周期协调，不做活动进入、发送、真实周期切换、回执或奖励到账。
- `Inspect()`在TryAcquireExclusiveLease租约下_store.Read：Missing按Rules.Empty、Invalid→Unavailable原因/null、结构校验IsValid后→Observed reason state-observed+当前账本；只读不推进、不清终态、不改PeriodKey、不尝试unlock未知。
- 四写操作`Reserve(attemptId,key)`、`MarkInFlight(attemptId)`、`SettleInFlight(attemptId,outcome)`、`ResolveUnknown(attemptId,outcome)`：租约→读→Rules transition；拒返回Rejected+规则原因+原state不写；next.Equals(current)返回Applied不写；变化则_store.Write(next)，IOException/Unauthorized→PersistenceFailed `cyclic-story-attempt-persist-failed`/null；再_store.Read必须Valid且结构Equals next才Applied原因+next，否则PersistenceUnverified `cyclic-story-attempt-persist-unverified`/null。
- 本协调器自身不检查活动默认开关或候选选择，只服从调用方显式调用；尚未接入CyclicStoryOrderCandidateRules或任何发送器。调用Reserve只会把本地Pending写入，需显式MarkInFlight→结果；未知需显式ResolveUnknown为Confirmed/BusinessRejected，任何已记录的同目标不会重开。PeriodKey仍原样不透明，不验证真实服务器周期，也不会自动跨期重置，调用方不得用本机时钟生成未经信任的新周期。
- 新增3项Game真实临时目录测试：缺失Inspect Observed空无文件→Reserve id1 batch99 day-1 order0 Applied reserved-in-memory/Pending→新实例值Equal仍Pending；同目标id2 Rejected target-already-recorded不改文件，其他订单id2 Rejected unresolved-blocks；显式MarkInFlight成功，再次Mark Rejected not-pending原状态不动；Confirmed同目标仍不可再记，新batch/period/order的id4可Pending形成[1 Confirmed,4 Pending]；id4 MarkInFlight→Unknown后新目标拒unresolved，explicit ResolveUnknown BusinessRejected后新实例读回一致/错误再解not-unknown/同目标终态不可重试；无tmp/lock。
- 无效/不可用：null store ArgumentNull；id0/坏key null或batch0/order负/空或tab周期由Rules拒不创建数据文件；不存在id各操作not-found；inFlight非法Outcome99 outcome-invalid原InFlight保持不变；覆盖坏账本schema→Inspect与全部写Unavailable schema-invalid/null原文不动；空文件json-empty保持。
- 租约与IO：持有外部有效.lock时Inspect/Mark/Reserve均Unavailable lock-busy/null释放后状态仍旧；合法Pending文件设只读后真实Mark写失败PersistenceFailed persist-failed/null，Inspect仍Pending原字节未变无tmp/lock，恢复可写后Mark Applied。PersistenceUnverified仍仅实现，无确定性故障注入实测。
- 本轮重建后分别实际完整跑Rules620（无规则改动重跑）与Game193（190+3），总计813，0警告0错误。
- 限制：本地单账本合作协调，无强制锁、跨文件或多进程事务、目录fsync/掉电恢复/迁移；无真实周期认证/结果分类/奖励回执/自动推进/对账/重试/Host。所有状态只代表本地记录；Applied不是请求已发、奖励到账或动作授权，便签和任何RPC仍未实现。

## 本轮新增（goal round 181）

- 新 `Rules/CyclicStory/CyclicStoryOrderAdmissionRules.cs`：`CyclicStoryOrderAdmissionDecision(bool Eligible,string Reason,ImmutableArray<CyclicStoryOrderCandidate> Candidates)`；`Evaluate(policy,model,ledger,periodKey)`把默认关的纯候选选择与显式尝试账本快照组合，仍是只读纯Rules，未调用Coordinator/写任何文件或预留。
- 先调用`CyclicStoryOrderCandidateRules.Evaluate(policy,model)`：候选为空时直接Eligible false+原选择原因+Candidates空（覆盖policy null/关闭、model坏、活动/阶段/额度/订单/冷却高经验空等，均在账本校验之前）。仅非空候选成功路径继续。
- 再要求`CyclicStoryAttemptRules.IsValid(ledger)`否则Eligible false `cyclic-story-attempt-state-invalid`+空候选；`periodKey`为null/空/whitespace否则`cyclic-story-admission-period-invalid`+空候选。随后任一账本条目阶段Pending/InFlight/Unknown→`cyclic-story-attempt-unresolved-blocks`+空候选，不比较目标是否相同（全局串行）。
- 最后将所有拟议候选与账本已有条目严格匹配：Entry.Key.BatchId==model.BatchId、Entry.Key.PeriodKey==periodKey（ordinal精确，含大小写/前后空格）、Entry.Key.OrderIdx==candidate.OrderIdx；只要存在任一条目无论已Conf​irmed或BusinessRejected（或其他），拒绝整个计划 `cyclic-story-admission-target-already-recorded`+空Candidates，绝不返回部分计划。全部无冲突才Eligible true + reason `cyclic-story-admission-further-checks-candidates` +原候选列表。不修改ledger/model/候选。
- 范围边界：调用方已有`AlreadyAttemptedThisCycle`过滤只见于候选选择，本层不依赖它代替账本责任；若它漏标使已记目标进入候选，则出现该目标即整计划拒（可能保守拒绝其它未记候选），不会悄悄提交冲突项。其它batch/其它period或范围外订单的历史终态不阻断本轮；全局未决则全阻。periodKey仍只是调用方不透明标签，与BatchId/Entry中的周期一致不证明服务端权威或防回拨。
- 新增4项Rules Facts：空账本/无关终态仍全过原3候选；其它batch或仅大小写/前导空格不同的period不冲突；已经attempted标记跳过后新候选可过；默认关闭先于null/坏账本，各种选择失败优先，ledger null/default/坏条目→state-invalid（直接Evaluate保留null不经过helper合并），null/空/空白tab period无效；pending/unknown全局阻、unknown显式转Confirmed后其它目标重可过、terminal BusinessRejected不阻无关目标，但候选0/1/2任一个与同batch+period记录冲突就整计划零候选，pending同目标先给unresolved-blocks；最高经验按现规则选idx2 exp100，同目标确认记录拒而仅id7已记录不冲突，所有高模式候选rem正而无冷却归零；通过返回原候选且ledger.Entries内容保持。
- 本轮重建后分别实际完整跑Rules624（620+4）与Game193（重跑），总计817，0警告0错误。测试fixture两处已更正：invalid ledger循环直接调Evaluate避免helper把显式null合并为Empty；高经验无合格fixture让所有候选RemainingCooldownMs为正。未修改规则安全语义。
- 限制：纯Rules一次性快照组合，无Game文件读取/协调器Reserve/写后回读/原子跨读取操作，准入到后续预留间有竞态；无真实同步/活动/库存/冷却/经验/权威周期防回拨或ActualAttempted派生；无回执/到账/自动推进/重试/Unknown对账/Host/RPC。Eligible/Candidates仅进一步内部候选，非授权、非提交或到账证明；便签仍全未实现。

## 本轮新增（goal round 182）

- 新 `Game/CyclicStory/CyclicStoryOrderAdmissionFilePreflight.cs`：`CyclicStoryOrderAdmissionFileStatus Candidate=0/Rejected=1/AttemptStateUnavailable=2`；结果`(Status,Reason,ObservedLedger?,ImmutableArray<CyclicStoryOrderCandidate> Candidates)`。构造store null用ArgumentNullException.ThrowIfNull并建立同store的CyclicStoryAttemptCoordinator。仅只读预检，不进入活动/不发送。
- `Evaluate(policy,model,periodKey)`先纯`CyclicStoryOrderCandidateRules.Evaluate`：Candidates为空→Rejected+原选择原因+ObservedLedger null+Candidates空，不创建目录/文件（默认关闭，包括仅开启最高经验但未开提交，以及null policy/model、phase/quota/no eligible等）。仅选择有候选才经协调器Inspect取得真实账本；Inspect非Observed/null→AttemptStateUnavailable+协调器原因（租约busy/坏/空JSON等）+null账本+空候选。
- Inspected后用绝对真实读回ledger调用`CyclicStoryOrderAdmissionRules.Evaluate(policy,model,observed,periodKey)`：拒绝则Rejected+纯原因+ObservedLedger实际快照+空Candidates（包括空白周期、任一未决、任一拟议目标在账本任何阶段有记录）；全过Candidate+further-checks原因+ObservedLedger实际快照+原候选列表。故默认关/选择失败不会因坏文件变成不可用，但一旦有候选，坏账本或真实未决/冲突优先阻断并可见。周期标签仍原样精确匹配，无权威来源。
- 新增3项Game真实临时目录测试：默认关闭返回disabled null快照且无目录；null policy、null model、phase3、quota耗尽、无eligible等选择失败无I/O；绿色missing账本→Candidate observed Empty原3候选且无数据文件/lock；空白period→Rejected admission-period-invalid observed Empty候选空。
- 真实写入后：Coordinator确认order1→预检[0,1,2]同batch/period冲突返回Rejected target-already-recorded+实际Confirmed快照+空候选，原文件字节不变；换周期/换BatchId或选择不含order1的[3,4,5]则Candidate并返回同账本快照。再持久化order8 Pending→全局Rejected unresolved-blocks保留实际[Confirmed,Pending]快照、空候选；显式MarkInFlight→Unknown仍unresolved；显式ResolveUnknown为Confirmed后[3,4,5]变回Candidate且observed账本[Confirmed order1,Confirmed order8]。
- 坏/忙/只读：覆盖坏schema JSON后enabled候选→AttemptStateUnavailable schema-invalid observed null候选空原字节保持，default policy仍Rejected disabled且不读；写Empty后持外部租约→Unavailable lock-busy/null候选空。写入两条Confirmed，最高经验模式bestModel选idx2（exp100同分idx2小）加另一period→Candidate只含idx2且observed两条真实确认，原文件设ReadOnly仍只读Candidate不改字节；相同Period→实际目标idx2冲突Rejected target-already-recorded observed完整、候选空，文件保持且无tmp/lock。
- 本轮分别实际完整跑Rules624（无规则改动、重跑）与Game196（193+3），总计820，0警告0错误。
- 限制：只读单次文件快照，随后协调器Reserve并未在同一租约内执行，从预检到实际写入存在窗口；无真正库存/冷却/经验/权威周期读取，候选资源guard等仍调用方声明。无耐久自动推进/回执/到账/重试/恢复/Host/RPC；便签全未实现。Candidate仅进一步检查候选，不是发送/预留/授权，文件只读也不代表未来写入会成功。

## 本轮新增（goal round 183）

- 在`Game/CyclicStory/CyclicStoryAttemptCoordinator.cs`新增`AdmitAndReserveFirst(long attemptId,CyclicStoryOrderPolicy? policy,CyclicStoryOrderReadModel? model,string? periodKey)`并抽取Persist helper（原Inspect/Reserve/Mark/Settle/Resolve行为与测试保持）。仍仅显式本地尝试账本，不是RPC/奖励/资源执行器。
- 该方法自身先取合作TryAcquireExclusiveLease，再ReadState，因此即使policy默认关，只要账本坏/占用会先Unavailable（与只读preflight关闭不触盘不同，调用方不应在关闭时调用此写意图方法）。读取Missing→Empty/Invalid→Unavailable；随后用该实际current ledger调用CyclicStoryOrderAdmissionRules.Evaluate(policy,model,current,periodKey)。
- Admission非Eligible→Rejected+原理由+current不写（默认关、模型/额度/冷却高经验/空白period/任一未决/任一拟议目标冲突均在写前拒）。仅Eligible才取`admission.Candidates[0]`，用已验证`model.BatchId.Value`+原样periodKey+candidate.OrderIdx构造期望Key，调Rules.Reserve(current,attemptId,key)；attemptId非法等Reserve拒绝→Rejected原因+current不写；成功→Persist：写后结构Equals才Applied reason reserved-in-memory+next Pending，IO权限失败PersistenceFailed/未核实Unverified null。
- 一次调用只持久化首个拟议候选，绝不在Pending后自动连续预留其余候选。Pending全局阻后续调用；同一模型在首目标Confirmed后再次调用，因Candidates仍含旧目标，Admission会保守整计划拒target-already-recorded；调用方必须提供正确AlreadyAttemptedThisCycle已尝试事实（本层仍未从账本自动派生该bool）使选择[1,...]后，方可在同账本追加下一Pending。这是安全串行设计，不代表自动改选其他最高经验目标。
- 新增3项Game真实临时目录测试：missing空账本green→AdmitFirst id7 Applied reserved-in-memory单Pending key(batch99,day key,order0)，新实例Inspect值Equal仍Pending；未结算再id8→Rejected unresolved-blocks原ledger/file；显式Mark id7→Confirmed后旧Green模型id8→Rejected target-already-recorded原Confirmed不变；模型把order0标记attempted后重选[1,2]→id8 Applied，结果两有序条目[7 Confirmed,8 Pending key order1]，原Confirmed快照不变无tmp/lock。
- 拒绝/选中：默认新策略false→Rejected submit-disabled、空ledger且无数据文件；null policy/model/phase3/空白period/无高经验合格→对应规则原因不写；attemptId0在green admission后由Reserve拒id-invalid且不建data文件。独立best.json最高经验模式最佳候选idx2(exp100优于idx3 50、排除remaining1 exp999及exp null)→仅持久key order2 Pending(id5)，新实例读回Equal；未结算二次id6拒unresolved原账本不变。
- 可用/IO：覆盖坏schema账本后green及disabled调用均Unavailable schema-invalid/null原文不动/无覆盖；有效Empty持有外租约时AdmitFirst→Unavailable lock-busy/null；释放后Empty未变；合法Empty文件设只读后green真实写失败→PersistenceFailed persist-failed/null且Inspect仍Empty无Pending无tmp/lock，恢复可写后同id9成功Pending key order0。PersistenceUnverified仍仅实现，无确定性故障注入实测。
- 本轮重建后分别实际完整跑Rules624（无规则改动重跑）与Game199（196+3），总计823，0警告0错误。测试fixture中高经验必拒用例改为所有候选无资格，避免初版Green实际合格造成误预期；未改生产语义。
- 限制：单文件合作租约仅本地，无强制锁/跨文件事务/掉电恢复/迁移；仅缩小到该次预留的同租约原子序，其后发送/确认尚未实现，Pending无实际调度器将一直阻断；周期/活动/库存/冷却/经验/资源仍调用方声明，无权威防回拨、真实回执/到账/自动推进/自动重选/重试/对账/Host/RPC。Applied仅本地Pending落盘核实，非授权或发送到账证明。便签仍全未实现。

## 本轮新增（goal round 184）

- 开始轮回便签纯奖励候选 `Rules/CyclicStory/CyclicNoteRewardCandidateRules.cs`，仍同namespace但独立类型/策略不借用故事开关。`CyclicNoteFact Unknown=0/No=1/Yes=2`；`CyclicNoteRewardPolicy(bool RewardClaimEnabled=false)`只有这一个能力位，无自然推进/最高奖励模式字段（这些非仅奖励能力默认，旧最高奖励语义未核实故不实现）；常量ActivityType4002/ScoreItemId1107/ActivePhase2/MaxTaskSlots3。
- 显式读模型`CyclicNoteTaskSlot(TaskId,Completed,RecvMapClaimable,AlreadyClaimed)`；`CyclicNoteRewardReadModel(ActivityExists,ActivityType,Phase,BatchId?,ServerTimeTrusted,SessionAndGuardAllows,AuthoritativeSnapshotConfirmed,NoNaturalProgressionOrOtherWritesConfirmed,RecvMapReadable,ImmutableArray<CyclicNoteTaskSlot> Slots)`。全部是调用方给的当前事实，不实际读recvMap/任务/奖励/自然进度。
- 默认及门顺序：policy null→policy-missing；!RewardClaimEnabled→disabled；model null→model-missing；!ActivityExists→activity-missing；type!=4002→activity-type-invalid；phase!=2→phase-not-active；BatchId null/<=0→batch-invalid；!ServerTimeTrusted→time-untrusted；!SessionAndGuardAllows→session-or-guard-blocks；!AuthoritativeSnapshotConfirmed→snapshot-not-authoritative；!NoNaturalProgressionOrOtherWritesConfirmed→natural-or-other-effects-not-excluded；!RecvMapReadable→recv-map-unreadable。全拒返回Eligible false/原因/空候选。
- `Slots` default或Length!=3→task-slot-shape-invalid（0/2/4/默认都拒整表）；条目null/TaskId<=0/重复TaskId/三种Fact非法枚举→task-slot-model-invalid（整表零候选）。仅Completed==Yes且RecvMapClaimable==Yes且AlreadyClaimed==No的槽入候选，按权威槽原顺序；Unknown/No不猜，任一字段非合格该槽跳过不生成写。无候选→no-claimable-task；有则Eligible true/reason further-checks-candidates/ candidates仅TaskId线索。
- 只支持纯奖励领取路径：不建模自然完成任务、不调用enter（避免潜在推进/成本副作用）或付费刷新、不选最高奖励（语义未知），不写回执/账本、不检查到账、不消费资源。`NoNaturalProgressionOrOtherWritesConfirmed`仅调用方确认事实，Rules不执行验证；即使true也不授予权限。
- 新增4项Rules Facts：策略默认/关闭/null/与故事开关解耦；模型缺失/活动存在类型4002/非2阶段/批次null0负/时或会话或权威或排除自然副作用或recvMap不可读各拒，green仅返回Completed+Claimable+未领id11；槽0/2/4/default、null条目/非正/重复id/坏Fact均整拒，全部不合格/Unknown无候选，long.Max正TaskId可候选；合格/不合格混合只输出合格槽并按输入顺序，unknown/claimedYes/skipped，空/无claimable reason；反射验证策略仅一个public属性且无Natural/Complete能力位、关闭时即使模型green零候选、故事与便签活动类型不同且故事开关不能启便签。
- 本轮重建后分别实际完整跑Rules628（624+4）与Game199（重跑），总计827，0警告0错误。
- 限制：仅纯只读单快照选择；无真实并权威快照/recvMap读取、任务完成自然进度评估、活动enter的副作用/成本验证、收益价值未知、最高奖励选择未实现。无持久尝试账本/回执确认/防重/恢复/自动推进/Host/RPC或发送；candidate不是可领、已领、授权或到账证明。便签自然推进仍明确不做。

## 本轮新增（goal round 185）

- 新 `Rules/CyclicStory/CyclicNoteAttemptRules.cs`：轮回便签纯奖励尝试的独立内存账本（不复用故事类型/键，避免order/task语义混用）。`CyclicNoteAttemptKey(long BatchId,string PeriodKey,long TaskId)`要求BatchId>0/TaskId>0/PeriodKey非空白不透明（大小写和空白原样、不验证服务端周期）；`Phase Pending1/InFlight2/Confirmed3/BusinessRejected4/Unknown5`；`Outcome Confirmed1/BusinessRejected2/Unknown3`；Entry(AttemptId,Key,Phase)；Ledger ImmutableArray自定义Empty及结构值Equals/GetHashCode（逐Id/Phase/Key，字符串值语义）。
- IsValid：entries非default/条目非null/AttemptId正且严格升序、Key合法、Phase1..5、全账本Key唯一、任一Pending/InFlight/Unknown全局最多一个。Reserve先验state→attemptId>0→key合法→id未重复→同Key任何阶段未记→无未决；接受仅插入Pending按AttemptId升序，拒绝返原state或坏输入归一Empty。MarkInFlight仅Pending→InFlight；SettleInFlight仅InFlight→明确Outcome终态；ResolveUnknown仅Unknown→Confirmed或BusinessRejected（不能再次Unknown），其他相位/不存在/非法outcome拒。
- 粘性/串行安全：任何未决全局阻断新任务；Confirmed/BusinessRejected/Unknown条目均不自动清除，同BatchId+PeriodKey+TaskId以后永不Reserve（安全失败不重试）；不同taskId、区分大小写period或新batch仅在没有未决时可记，但PeriodKey仍信任调用方。无自动标记InFlight、无推断、无回执、无到期/跨周期roll、无重开API；纯账本自身不检查CyclicNoteRewardPolicy或是否来自recvMap候选，须未来策略层只在明确候选后调用（当前未接线）。不实现自然推进。
- 新增3项Rules Facts：空有效/Reserve→Pending/重复id/同目标/未决跨task全阻/零负id/坏key null、batch/task零负、period空tabnull；Pending→InFlight→Confirmed严格相位、非法outcome99/不存在/错误相位；BusinessRejected粘性、不同task/period在新无未决时可记；Unknown全阻、只显式Resolve为Confirmed/BusinessRejected、错误再次Unknown/错误相位/非法id均拒且原Unknown不变；default/null/乱序/重复id/坏phase/null或空白key/重复目标/两未决均invalid四操作归一Empty；重放值Equal哈希Equal、字符串副本与Clone key结构Equal、InFlight两路径一致、终态不等。
- 本轮重建后分别实际完整跑Rules631（628+3）与Game199（重跑），总计830，0警告0错误。测试fixture显式null密钥直接交Rules避免helper合并；未改变生产规则。
- 限制：仅纯内存状态机，无codec/FileStore/租约/协调器/持久恢复；无真实recvMap/自然完成/奖励到账/权威周期验证。便签自然推进、最高奖励选择、付费刷新、enter、recvTaskRwd、分享/SDK/网络/Host全部未实现；纯状态不是可领取或动作授权。

## 本轮新增（goal round 186）

- 新 `Rules/CyclicStory/CyclicNoteAttemptCodec.cs`：对独立便签奖励尝试账本`CyclicNoteAttemptLedger`严格v1规范JSON编解码。Serialize先CyclicNoteAttemptRules.IsValid否则ArgumentException（null/default/乱序/重复/坏key/phase非法等）；输出精确`{"version":1,"entries":[...]}`无空白、按账本升序AttemptId，每条五字段`attemptId`数值、`batchId`数值、`periodKey`由JsonSerializer.Serialize生成JSON字符串、`taskId`数值、`phase`数值。周期标签不透明：大小写、前后空格、中文emoji换行tabs经JSON转义保真往返，不裁剪归一。
- TryDeserialize：null/空白→`cyclic-note-attempt-json-empty`；JsonException（坏语法/尾随/未转义控制字符）→`cyclic-note-attempt-json-invalid`；根必须object且精确version+entries，entries必须array，每条精确五字段，重复/未知/缺失/错类型（periodKey null数字非字符串、整数字段为字符串小数bool等）→`cyclic-note-attempt-schema-invalid`；version非1→`cyclic-note-attempt-version-unsupported`（非int/越int schema）。数值读取先ValueKind.Number再TryGetInt64或TryGetInt32；periodKey先String后GetString捕获InvalidOperationException。
- 结构分析后构造Ledger并调用CyclicNoteAttemptRules.IsValid：AttemptId正严格升序、BatchId>0、TaskId>0、PeriodKey非null/非空白（含tab/NBSP空白）、Phase1..5、目标唯一、未决<=1。坏业务/重复目标/重复或乱序ID/两Pending→`cyclic-note-attempt-state-invalid`+null不部分返回。该Codec与故事Type/Reason/字段完全独立。
- 新增4项Rules Facts：空精确JSON；已确认id1+待处理id5不同batch/period/task的正规精确JSON/Equal/哈希Equal，long.MaxValue AttemptId/BatchId/TaskId和带空格period往返、JsonDocument结构；Unicode含emoji换行tab周期Opaque往返/DAY-1大小写保留/前后空格保留、空/空格/tab/NBSP period经state-invalid；null空白/坏JSON/根/重未知缺错字段/类型、版本0/2/-1/越int；状态坏id0/batch0/task0/phase0或6/重复尝试/确认+同id/两Pending/重复目标/倒序、overflow int/long→schema，Serialize null/default/非法id/phase/key均ArgumentException。
- 本轮重建后分别实际完整跑Rules635（631+4）与Game199（重跑），总计834，0警告0错误。
- 限制：仅纯编解码，无FileStore/租约/回写读/恢复/迁移/协调器/Host。周期仍调用方Opaque字符串，不能证明服务端周期或防回拨；测试仅JSON转义往返非权威周期。未与便签候选/自然进度/奖励到账/权威recvMap组合，不调用enter/recvTaskRwd/付费刷新/分享/SDK，不是领取或动作授权。

## 本轮新增（goal round 187）

- 新 `Game/CyclicStory/CyclicNoteAttemptFileStore.cs`：`CyclicNoteAttemptFileStatus Missing=0/Valid=1/Invalid=2`；`CyclicNoteAttemptFileRead(Status,Ledger?,Error)`；显式路径存储独立便签奖励尝试账本（Rules不可变有序类型）。只读写状态，不自动标记InFlight、不清Unknown/终态、不改周期、不调用enter或recvTaskRwd。
- 构造拒绝null/空白/whitespace路径并抛ArgumentException，Path.GetFullPath与FullPath；Read先Directory.Exists(_path)→Invalid/read-failed不误报缺失；不存在→Missing/null/null不建数据文件；有效UTF8经CyclicNoteAttemptCodec.TryDeserialize→Valid+ledger或Invalid/null+codec原因（fallback file-invalid）；IOException/Unauthorized→Invalid/read-failed。Read不改坏文件、不自动推进/清历史/换周期。
- Write null→ArgumentNullException；先Codec.Serialize验证完整账本，非法/default/重复目标/坏key等抛ArgumentException且不建目录；验证后lock内建父目录、唯一隐藏tmp CreateNew/Share.None/WriteThrough无BOM UTF8规范JSON、Flush(flushToDisk:true)、File.Move(temp,path,overwrite:true)原子替换，finally清自己的tmp；写IO/权限异常外抛不冒充已持久化。周期标签按Codec JSON转义保真，不做大小写或空白归一化。
- 可选TryAcquireExclusiveLease(out error)开数据路径+`.lock`的OpenOrCreate/ReadWrite/Share.None/DeleteOnClose合作流；持有→null/`cyclic-note-attempt-file-lock-busy`；IO权限→unavailable；IDisposable释放幂等不等待不强制。Read/Write不自动取得租约，持有租约仍可写（纯合作可选）；非账号/服务端权威周期与并发保护。
- 新增3项Game真实临时目录测试：缺失不建文件→Empty精确JSON新实例Valid空→Rules.Reserve id1 batch99 day-1 task11 Pending写→新实例Valid结构Equal/单Pending；同目标再Reserve被拒无副作用原内存pending未变；显式MarkInFlight→Confirmed后 Reserve id4 batch100 day-2 task22 Pending写→新实例Two entries[1 Confirmed,4 Pending]正确；未决存在新id5 task33阻unresolved；不自动推进，无tmp/lock。
- 非法输入：构造空白抛ArgumentException、Write null ArgumentNullException、default/bad id0/period空白/重复目标ArgumentException且不建目录；坏schema JSON读取Invalid schema-invalid/null原字节不变且非法Write不覆盖；坏语法not-json→json-invalid保持；写合法Pending恢复Valid；数据目录目标Invalid read-failed；无tmp残留。
- 租约测试：同store/另一store实例再次获取busy/null；持有租约期间Write和Read正常值Equal；Dispose两次幂等lock消失；释放后可重取再释放lock消失。
- 本轮重建后分别实际完整跑Rules635（无规则改动、重跑）与Game202（199+3），总计837，0警告0错误。
- 限制：仅显式单文件存储/进程内门/可选合作租约，无协调器/回读确认/强制锁/目录fsync掉电恢复实测/迁移/临时文件恢复；无真实recvMap/自然推进/最高奖励/付费刷新/回执到账/真实周期防回拨/Host/RPC。Valid仅结构合法，不是奖励领取或动作授权。

## 本轮新增（goal round 188）

- 新 `Game/CyclicStory/CyclicNoteAttemptCoordinator.cs`：状态Applied/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified/Observed；结果`(Status,Reason,Ledger?)`；store null用ArgumentNullException.ThrowIfNull。只协调独立便签奖励尝试账本文件，不进入活动、不调用enter/recvTaskRwd、不做自然推进或奖励观察。
- `Inspect()`在TryAcquireExclusiveLease合作租约下_store.Read：Missing→CyclicNoteAttemptLedger.Empty、Invalid→Unavailable原因/null、有效结构校验后Observed reason state-observed+ledger。只读不推进、不改周期、不删除Unknown或终态、不执行自然完成。
- 四显式写操作`Reserve(attemptId,key)`、`MarkInFlight(attemptId)`、`SettleInFlight(attemptId,outcome)`、`ResolveUnknown(attemptId,outcome)`：租约→读→CyclicNoteAttemptRules transition→拒则Rejected规则原因+原current不写→next.Equals current则Applied不写→_store.Write(next)（IO/权限→PersistenceFailed `cyclic-note-attempt-persist-failed`/null）→再_store.Read Valid且结构Equals next才Applied原因+next，否则PersistenceUnverified `cyclic-note-attempt-persist-unverified`/null。
- 明确不实现自然完成/最高奖励/付费刷新/recvMap解析；测试反射确认公开方法不含Natural/Enter/Complete。协调器自身不检查CyclicNoteRewardPolicy或候选真实性，仅按显式调用工作，尚未接候选层与任何发送。目标Key仍调用方BatchId+Opaque PeriodKey+TaskId，不防本机回拨或证明真实周期。
- 新增3项Game真实临时目录测试：缺失Inspect Observed空无data文件→Reserve id1 K(batch99,day-1,task11) Applied reserved-in-memory Pending→新实例读回Equal仍Pending；同目标id2拒target-already-recorded、无改文件；id2另一task22拒unresolved-blocks；MarkInFlight Applied/重复Mark not-pending原样；Confirmed后同目标仍永不可再记，新batch100/day-2/task22 id4 Pending形成[1 Confirmed,4 Pending]；id4 Mark→Unknown阻断新task33，ResolveUnknown显式BusinessRejected后新协调器读回一致，错误再解not-unknown、同目标终态仍拒；无tmp/lock。
- 无效：null store ArgumentNull；attemptId0或key null/batch0负/task0负/period空或tab由Rules拒且不建数据文件；不存在id各操作not-found；InFlight非法Outcome99 outcome-invalid原InFlight保持不变；坏schema账本Inspect/写全Unavailable schema-invalid/null原文不变，空文件json-empty保持，不修坏文件。持有外部有效租约时Inspect/Mark/Reserve均Unavailable lock-busy/null，释放后Pending仍在原文件。
- 只读权限真实失败：合法Pending文件SetAttributes ReadOnly后MarkInFlight→PersistenceFailed persist-failed/null；Inspect仍Pending（不自动推进）文件原内容不变，无tmp/lock；恢复Normal后Mark Applied。PersistenceUnverified仍仅实现未确定性故障注入。
- 本轮实际完整跑Rules635（无规则改动重跑；首轮工具进程卡住已取消，新进程实跑通过）与Game205（202+3，重建），总计840，0警告0错误。
- 限制：单文件合作协调，可选租约非强制；无强制锁/跨文件多进程事务/目录fsync掉电恢复实测/迁移；无真实recvMap/最高奖励/自然/付费刷新/奖励到账/权威周期；无候选协调接线/Host/RPC。Applied仅本地状态落盘核实，不是可领取、成功奖励或动作授权。

## 本轮新增（goal round 189）

- 新 `Rules/CyclicStory/CyclicNoteRewardAdmissionRules.cs`：不可变`CyclicNoteRewardAdmissionDecision(bool Eligible, string Reason, ImmutableArray<CyclicNoteRewardCandidate> Candidates)`及纯静态`Evaluate(policy, model, ledger, periodKey)`。没有状态、存储或发送能力；不调用活动enter、recvTaskRwd、自然推进、付费刷新或奖励确认。
- 组合顺序：先调用`CyclicNoteRewardCandidateRules.Evaluate(policy,model)`；默认关、模型/阶段/batch/可信标志/槽形/事实非法或无可领任务等任一连带原拒绝原因且零候选，不先检查账本或周期。只有候选选择通过才检查：账本null或以`CyclicNoteAttemptRules.IsValid`判非法→`cyclic-note-attempt-state-invalid`；periodKey null/空白→`cyclic-note-admission-period-invalid`。
- 全局未决限制：有效账本中任一条目Pending/InFlight/Unknown，无论目标是否在当前候选或批次/周期内，均拒`cyclic-note-attempt-unresolved-blocks`零候选。已显式解决的Confirmed/BusinessRejected为终态不阻塞无关任务；不自动清理或解决Unknown。
- 已记录目标不得再次拟领：任何当前拟领候选的TaskId与账本同BatchId、同不透明PeriodKey条目（任何终态，含Confirmed或BusinessRejected）发生目标碰撞，则整批拒`cyclic-note-admission-target-already-recorded`零候选。不是仅过滤那一项。其他批次/其他周期/非拟领任务的终态不算碰撞；periodKey精确保留前后空白和大小写语义，本轮不定义真实周期来源。
- 通过仅返回Eligible true、`cyclic-note-admission-further-checks-candidates`及候选选择的原不可变候选，保留声明槽顺序。Eligible不是发放授权、奖励到账、自然完成或可成功预留的保证；调用方仍需反映已记录任务并重新选择新候选、真实周期与权威奖励回执验证。
- 新增4项Rules测试：空账本/无关终态放行，单候选仅11而账本仅有任务22终态时仍放行，不把非候选误判为碰撞，三候选[11,22,33]保序；默认关与各种候选选择失败先于null/坏账本和空白周期；合法绿却null/结构非法账本、空或tab周期拒；Pending/Unknown全局阻断，显式解决Unknown后可放行；任一拟领任务11/22/33存在Confirmed或BusinessRejected记录时均使整批零候选，错误批次/周期无碰撞；实际终态字节结构不变，纯规则无Reserve/Send/Natural/Enter方法，奖励策略仍默认关仅单RewardClaimEnabled属性无自然/最高奖励。
- 本轮实际完整跑Rules639（635+4，Release重建）与Game205（仅重建重跑，无Game测试新增），总计844，零警告零错误。未新增或更改Game生产文件。
- 限制：仅纯Rules快照组合，无周期解析/权威证明、无真实recvMap/奖励回执、无最高奖励选择、无自然完成/付费刷新、无候选到协调器接线、无预留/写文件/RPC/Host或实机验证。独立候选可能过时、调用方声明事实不因通过就被证明；终态碰撞只防本账本重试不防回拨或外部已完成，不能当作授权。

## 本轮新增（goal round 190）

- 新 `Game/CyclicStory/CyclicNoteRewardAdmissionFilePreflight.cs`：枚举`CyclicNoteRewardAdmissionFileStatus`值Candidate/Rejected/AttemptStateUnavailable；不可变结果`(Status, Reason, CyclicNoteAttemptLedger? ObservedLedger, ImmutableArray<CyclicNoteRewardCandidate> Candidates)`；构造接CyclicNoteAttemptFileStore，null用ArgumentNullException.ThrowIfNull，内部只建CyclicNoteAttemptCoordinator。
- `Evaluate(policy,model,periodKey)`先纯调用`CyclicNoteRewardCandidateRules.Evaluate`；若!Eligible立刻Rejected保留选择原原因、ObservedLedger为null、零候选，候选筛选失败或默认关闭均不访问存储或租约。只有有候选才`_coordinator.Inspect()`；Inspect非Observed或ledger null返回AttemptStateUnavailable及检查原因/null/零候选，非Observed或ledger为null时返回AttemptStateUnavailable并保留检查原因、null账本、零候选，实际覆盖损坏、语义非法或合作租约占用等；缺失账本按Observed空账本继续准入，不修坏文件也不强行拿锁。
- Inspect成功后以实际回读的账本快照调用`CyclicNoteRewardAdmissionRules.Evaluate`，不信任调用方账本：纯准入拒绝→Rejected其原因+该ObservedLedger+零候选（如空白周期、任何未决、拟领目标已记录）；通过→Candidate、`cyclic-note-admission-further-checks-candidates`、实际ObservedLedger和原序候选。只读取，不Reserve、不Settle、不写/创建路径、不删Unknown、不自然完成、不enter/recvTaskRwd。
- 新`CyclicNoteRewardAdmissionFilePreflightTests`共3项真实临时目录测试（Game205→208）。测试一：null构造抛ArgumentNull；默认关、null policy/model、非活动phase、不可读recvMap或无可领任务等拒绝原因前置且临时目录都不创建；Green三候选[11,22,33]缺失账本时Inspect得到Observed与空账本，结果Candidate保留三候选且不创建账本或lock；空白周期在实际读到的合法空账本上Rejected period-invalid，保留Observed空账本且不写文件；磁盘已有坏schema时默认关仍先于读取Rejected disabled、null账本，坏原文不动。
- 测试二：真实协调器持久Confirmed id1(task22)后预检Green三候选→Rejected target-already-recorded且Observed等于confirmed、零候选、文件原文不变；将不透明周期改为other-day或批次改为100→Candidate三条原序、Observed仍confirmed；仅候选11的模型→Candidate11，终态22不是拟领任务，不构成碰撞；新增真实Pending id2(task88)→全局unresolved-blocks，Observed两有序条目Confirmed+Pending且原文件不变；MarkInFlight id2→Settle Unknown→仍unresolved-blocks；显式ResolveUnknown id2 Confirmed写入后才Candidate（仅候选33）Observed为两Confirmed已解决值，之后无lock，不自动清理或标记。
- 测试三：坏schema读回AttemptStateUnavailable schema-invalid及null/零候选原文不变；外部真实持有有效合作租约时Inspect busy→AttemptStateUnavailable `cyclic-note-attempt-file-lock-busy` null/零候选；释放后写入真实Confirmed task88，把文件设ReadOnly，合法One候选11绿→Candidate单11且Observed=confirmed、原文不变；Green候选11/22/33不因非候选88终态拒而Candidate三条；仅拟领88的合法三槽模型候选→Rejected target-already-recorded并Observed confirmed、零候选原文不变；恢复属性后store.Read.Read等值且无tmp/lock。这验证预检在ReadOnly真实文件上仍可只读通过；预检不尝试写入，故不据此声称可写或发生写入失败。
- 本轮实际Release重建Game并完整跑Game208（205+3全部通过），未改Rules重跑Rules639，总计847，零警告零错误。测试夹具使用合法三槽、无可领任务槽与候选碰撞组合，经实际运行通过。
- 限制：只读本地预检不预留/不写，Candidate仅表示可进一步检查，不是领取授权或到账；不改已有账本权限、不阻止外部并发写；Inspect合作租约不是强制锁，TOCTOU下需后续写协调器再验，但Candidate本身不调用写。仍无真实recvMap/奖励回执/权威周期/最高奖励选择/自然完成/付费刷新/资源验证/RPC/Host/实机；无跨文件事务/掉电恢复。

## 本轮新增（goal round 191）

- 扩展`Game/CyclicStory/CyclicNoteAttemptCoordinator.cs`：新增`AdmitAndReserveFirst(long attemptId, CyclicNoteRewardPolicy? policy, CyclicNoteRewardReadModel? model, string? periodKey)`返回既有协调结果。原Reserve/MarkInFlight/SettleInFlight/ResolveUnknown与Inspect行为保持，抽取私有Persist共享原写盘/异常/回读核实流程，新方法也在同一合作租约内完成读→准入→Reserve→Persist，不提前释放或另取锁。未改Rules。
- 新方法先TryAcquireExclusiveLease与ReadState实际账本；因此它是受保护写路径：租约占用或实际账本坏/结构非法先Unavailable，缺失则Observed Empty。默认关或模型/槽/事实/周期等候选选择失败在其后Rejected原原因+当前已读账本，不写任何状态。通过后调用CyclicNoteRewardAdmissionRules实际账本快照；拒绝（含未决全局阻断、真实终态目标碰撞、空白周期）返回Rejected原因+该快照，不修改任何条目。
- 只有纯准入Eligible才取Candidates[0]，用model.BatchId.Value、原样periodKey、首候选TaskId构造Key调CyclicNoteAttemptRules.Reserve，仅预占这一个候选为本地Pending；不继续预订其余候选。Reserve拒绝（如attemptId非正、id已记录等）返回Rejected规则原因+实际current、不写；接受则Persist：无用next.Equals current提前成功分支保留，Write异常IO/权限PersistenceFailed persist-failed/null，回读Valid且Equals next才Applied reserved-in-memory/next，否则PersistenceUnverified/null。未有自动MarkInFlight/Settle/Resolve，无自动重试、续选、自然完成、enter/recvTaskRwd、付费刷新、奖励观察或发送。
- 新`CyclicNoteGuardedReservationTests`共3项真实临时目录Game测试（208→211）。测试一：真实Green三候选[11,22,33]写首个Pending id7、Key(99," note day ",11)，实际只一条且回读预检Observed该Pending却因未决Rejected零候选，原文不变；新store/协调器Inspect同值；并行计划id8 Green→unresolved-blocks原值保持；真实MarkInFlight id7、Settle Confirmed后过期Green仍把11声明为可领→整计划target-already-recorded且终态原样；调用方纠正模型Only33（槽1 AlreadyClaimed=Yes不计候选，槽2未完成，槽3可领）→id8 Applied，实际列表[7 Confirmed key11,8 Pending key33]，证明首候选才预留；id9同Only33受未决id8阻unresolved-blocks；目录只有attempts.json无lock/tmp。
- 测试二：新建协调器先读实际缺失为空后，默认关Rejected disabled/Ledger Empty；null policy/model、非活动phase、不可读recvMap、无可领任务、空白Tab周期period-invalid、attemptId0 id-invalid皆Rejected相应原因且无数据文件、无lock/tmp。随后磁盘写坏schema，默认关先读Invalid返回Unavailable schema-invalid/null，On也同；坏原文与字节不动，不自动修坏账本。这是写协调器先保本地状态安全再判政策的顺序，区别于round190只读预检可在访问存储前因默认关直接返回Rejected。
- 测试三：真实外部持有TryAcquireExclusiveLease时调用→Unavailable lock-busy/null且无任何文件；释放后用原协调器正常Reserve/MarkInFlight/Settle Confirmed预置id3(task88)，文件设ReadOnly；合法Only33候选33、终态88非当前候选，准入绿但写失败→PersistenceFailed persist-failed/null；原文件字节不变且store.Read仍仅Confirmed id3，只有attempts.json无tmp/lock，未错误记录id4 Pending。恢复属性重试同id4成功Applied为两条[3 Confirmed task88,4 Pending task33]；id5再调仍unresolved-blocks且原文不变；随后既有API MarkInFlight4→Settle Unknown→ResolveUnknown BusinessRejected最终两终态无Pending。PersistenceUnverified仍为共享流程分支、未确定性故障注入。
- 本轮实际Release重建Game完整跑Rules639（--no-build未改规则重跑）与Game211（208+3全部通过），总计850，零警告零错误。
- 限制：仍是以单文件可选合作租约保护的本机显式意图，不强制锁、无多文件事务/掉电恢复实测。`Applied`只表明这一条Pending按结构回读落盘，不代表真实服务器接受、任务完成、奖励到账或可领授权。成功仅预留第一候选，不自动推进后续阶段；调用方声明事实未被本层鉴真，仍无真实recvMap、权威周期、奖励回执、最高奖励选择、自然推进、付费刷新、真实资源校验、Host/RPC或实机。

## 本轮新增（goal round 192）

- 新 `Rules/CyclicStory/CyclicNoteRewardConfirmationRules.cs`：不可变`CyclicNoteRewardConfirmationDecision(bool Confirmed, string Reason)`；纯静态`Evaluate(ledger, attemptId, before, after, evidenceIndependentOfClaim, attributionExclusiveToThisAttempt)`。只分类确认证据，不修改账本、不调用协调器写API、不发送请求；不接收错误文本，不产出BusinessRejected或任何自动重试决策。
- 判定顺序：账本必须CyclicNoteAttemptRules.IsValid→否则`cyclic-note-confirmation-attempt-state-invalid`；attemptId须存在→`cyclic-note-confirmation-attempt-not-found`；仅接受InFlight→Pending、Confirmed、BusinessRejected或Unknown均`cyclic-note-confirmation-attempt-not-inflight`。独立只读证据false→`cyclic-note-confirmation-evidence-not-independent`；排他归因false→`cyclic-note-confirmation-attribution-unproven`。两态任一非可信→`cyclic-note-confirmation-snapshot-not-trusted`；任一BatchId不等于账本条目Key.BatchId→`cyclic-note-confirmation-batch-mismatch`；任一快照无该TaskId→`cyclic-note-confirmation-target-missing`。
- 可信快照条件：存在、ActivityExists、类型4002、Phase2、BatchId>0、ServerTimeTrusted、AuthoritativeSnapshotConfirmed、NoNaturalProgressionOrOtherWritesConfirmed、RecvMapReadable均true；Slots为非默认恰3槽且各TaskId正、互异、三种Fact枚举合法。确认不要求SessionAndGuardAllows为true（阻止新写不等于不能核实已发尝试），但两态都明确要求无自然推进或其他写。证据独立、归因排他由调用方明确声明，本纯规则不验证真实采集来源，也不把false推定业务拒绝。
- 目标按TaskId匹配，不按槽位置；与前后其他槽位顺序/状态变化无关。前态目标必须Completed=Yes、RecvMapClaimable=Yes、AlreadyClaimed=No，否则`cyclic-note-confirmation-baseline-not-claimable`。后态Completed必须=Yes否则`cyclic-note-confirmation-completion-unconfirmed`，AlreadyClaimed必须=Yes否则`cyclic-note-confirmation-claimed-state-unconfirmed`；后态是否仍可领/RecvMapClaimable取No或Unknown不阻止已领确认。全部满足才Confirmed=true、原因`cyclic-note-confirmation-evidence-observed`；失败仅表示尚不能确认，不推断对方业务拒绝。
- 新4项纯Rules测试：①InFlight且前态目标可领未领→可信后态完成且已领返回Confirmed、账本仍原InFlight；后态可领No/Unknown仍确认，其他槽位改变及顺序变化无影响，后态No/Unknown未领不确认。②null/结构非法账本、缺失尝试、Pending、Confirmed、BusinessRejected与Unknown终态不确认，只有实际InFlight可进入确认。③独立证据或排他归因各自false有对应原因；null及活动缺失/错类型/错阶段/缺batch/0batch/时间不可信/非权威快照/未排除自然或其他写/recvMap不可读/槽数非3/重复ID/非法Fact等前后态均snapshot-not-trusted；BatchId不匹配无论前后均batch-mismatch；仅SessionAndGuardAllows false（其他可信）仍可确认。④前态目标已领、未完成或不可领→baseline-not-claimable，前后任一缺目标→target-missing，后态未完成/未知→completion-unconfirmed，未领/未知→claimed-state-unconfirmed，无变化不确认；检查负例未改账本；反射确认规则仅一个声明静态方法Evaluate，无Send/Settle方法，结果仅Confirmed与Reason。
- 本轮实际Release重建最终Rules与Game二进制：完整Rules643项（639+4）与Game211项全过，共854项，零警告零错误。测试期间修正空账本辅助参数的默认值覆盖、前后态无效矩阵的批次字段覆盖及CA1861分析器触发的数组写法；最终全通过。
- 限制：仅纯规则，尚未接入Coordinator/Game预检/回执观察管线；不会把Confirmed自动Settle或把Unknown自动Resolve。尚无真实独立只读采集、前后态持久基线、奖励回执、真实周期与凭证验证；前后模型只证明规则要求的声明形状。调用方必须真实采集并保证evidenceIndependent与attributionExclusive属实，不能把本决策当奖励到账证明、业务拒绝码、重试许可或领取授权。

## 本轮新增（goal round 193）

- 扩展`Game/CyclicStory/CyclicNoteAttemptCoordinator.cs`：新增`ConfirmInFlightFromEvidence(long attemptId, CyclicNoteRewardReadModel? before, CyclicNoteRewardReadModel? after, bool evidenceIndependentOfClaim, bool attributionExclusiveToThisAttempt)`返回既有协调结果。没有调用方账本参数：方法在同一合作租约内TryAcquireExclusiveLease→ReadState实际账本，调用`CyclicNoteRewardConfirmationRules.Evaluate`对该实际账本与调用方证据分类；不释放租约另取锁。
- 仅纯确认返回Confirmed=true时调用CyclicNoteAttemptRules.SettleInFlight(current,attemptId,Confirmed)，再走共享Persist写盘与结构等值回读，成功Applied原因`cyclic-note-attempt-confirmed`、Ledger为唯一确认后的next。任何未证实（原因沿用`cyclic-note-confirmation-*`）返回Rejected+该原因+实际未变current，不写盘；未确认不是业务拒绝、不推断Unknown。该API仅真实InFlight可被确认，Pending、Unknown、Confirmed、BusinessRejected均不转换；不自动Resolve Unknown、不自动重发或续选、不改周期、无自然/enter/recvTaskRwd/奖励观察/发送。
- 坏/结构非法实际账本或合作租约占用原本在ReadState/拿租约阶段返回Unavailable/null，不进入证据确认，不修改坏文件。已确认项重调仅Rejected not-inflight并原样返回；证据不足在写入前拒绝，不能绕过实际持久状态。写盘IO/权限失败仍PersistenceFailed persist-failed/null，不返回伪Confirmed；回读Valid且结构值Equals next才成功，未确定性故障注入的PersistenceUnverified分支沿用共享Persist。
- 新`CyclicNoteEvidenceConfirmationCoordinatorTests`共3项真实临时目录Game测试（211→214）。测试一：从缺失账本经真实`AdmitAndReserveFirst(7,On,Before,Period)`→MarkInFlight得id7 Pending→InFlight，前态候选[11,33]只预留11；调用ConfirmInFlightFromEvidence(7,正向前后态,true,true)→Applied `cyclic-note-attempt-confirmed`，唯一id7条目Key(99,Period,11)终态Confirmed；新store/协调器Inspect回读Observed值相同。已Confirmed再调有效证据→Rejected confirmation-attempt-not-inflight，返回done且原文不变；旧Before模型仍将已领11声明可领，实际预检→Rejected target-already-recorded零候选并保留done观测；纠正为After模型排除已领11后→Candidate仅33并观测done，原文不变，只attempts.json无lock/tmp。
- 测试二：真实InFlight文件先快照原文，再顺序以未领After=Before→claimed-state-unconfirmed、后态Completed No→completion-unconfirmed、独立证据false→evidence-not-independent、排他false→attribution-unproven、前态null→snapshot-not-trusted、前态BatchId100→batch-mismatch、不存在id8→attempt-not-found、实际id7但前态无目标11的可信快照→target-missing、前态已领After作前态→baseline-not-claimable，全Rejected并返回实际InFlight；文件原文与Inspect仍InFlight不变。真实外部持有租约时→Unavailable lock-busy/null原文不变，释放后仍InFlight。另一missing.json缺失账本正向证据→Rejected attempt-not-found、Ledger Empty且不创建文件。另建pending.json仅Reserve id1 Pending后传正向证据→Rejected confirmation-attempt-not-inflight并保留Pending原文；最终仅attempts.json与pending.json，无lock/tmp。
- 测试三：真实InFlight文件SetAttributes ReadOnly后正向调用→PersistenceFailed persist-failed/null，原文保持、store.Read仍Valid且等于InFlight、目录仅attempts.json无lock/tmp，不伪记成功；恢复Normal同参数重试→Applied confirmed唯一条目Confirmed。另将坏schema写入broken.json后以正向证据调用→Unavailable schema-invalid/null，坏原文不变、无lock/tmp。未强制制造回读时另一内容失败。
- 本轮实际Release重建Game并完整跑Game214（211+3全过），未改Rules重跑643全过，总计857，零警告零错误。夹具修正：不存在的尝试应期望attempt-not-found，而目标缺失须用真实InFlight配合可信但不含目标11的前态；最终测试全通过。
- 限制：仅本地证据分类到Confirmed的显式接线，仍需调用方主动提供真实独立只读观察与真实排他归因；规则并不验证这些声明来源或前后态确实来自两次独立采集。无权威服务器回执/period证明、无真实recvMap/奖励到账，不自动写业务拒绝、不解决Unknown、不自动续选或在途回滚。Applied仅本地结构确认，不是奖励已到账、任务真实完成、可重试许可或授权；无Host/RPC/实机。

## 本轮新增（goal round 194）

- `Rules/CyclicStory/CyclicNoteRewardConfirmationRules.cs`扩展：原`Evaluate`语义保持严格仅InFlight；新增`EvaluateUnknown(ledger,attemptId,before,after,evidenceIndependentOfClaim,attributionExclusiveToThisAttempt)`，仅真实Unknown可进入与InFlight相同的私有证据校验。无效/null账本→confirmation-attempt-state-invalid；缺失或id0→confirmation-attempt-not-found；合法非Unknown条目（Pending、InFlight、Confirmed、BusinessRejected）→新原因`cyclic-note-confirmation-attempt-not-unknown`。共享校验与成功原因`cyclic-note-confirmation-evidence-observed`不变，仍不产业务拒绝/不自动重试/不写发送。
- `Game/CyclicStory/CyclicNoteAttemptCoordinator.cs`新增`ResolveUnknownFromEvidence(attemptId,before,after,evidenceIndependentOfClaim,attributionExclusiveToThisAttempt)`：同一合作租约TryAcquire→ReadState实际账本再调用EvaluateUnknown，不接收外部账本。仅在 Confirmed=true 时调用CyclicNoteAttemptRules.ResolveUnknown(current,attemptId,Confirmed)（不是Settle InFlight）经共享Persist；成功Applied原因`cyclic-note-attempt-unknown-resolved-confirmed`、Ledger唯一原id/key改为Confirmed。任何负证据Rejected原因+实际未变Unknown不写；实际非Unknown经纯规则仅Rejected confirmation-attempt-not-unknown。此方法不会把Unknown改为BusinessRejected或将其他阶段确认，不自动调用、不重发、不改变Key/周期、不自动续选。
- 规则测试新增`CyclicNoteUnknownRewardConfirmationRulesTests`2项（Rules643→645）：①从真实纯账本态生成Unknown，EvaluateUnknown正证→Confirmed同evidence-observed且原账本仍Unknown；旧Evaluate对Unknown仍confirmation-attempt-not-inflight；EvaluateUnknown对InFlight→not-unknown，而旧Evaluate对同InFlight仍正证；对Pending及已ResolveUnknown成Confirmed/BusinessRejected终态→not-unknown；null账本state-invalid，缺失id not-found。②共享门槛完整性：独立证据false→evidence-not-independent；排他false→attribution-unproven；前后任一null或无自然/其他写为false、或After权威标记false→snapshot-not-trusted；前/后BatchId100→batch-mismatch；After当前已领作baseline→baseline-not-claimable；After未完成→completion-unconfirmed；After未领→claimed-state-unconfirmed；前态可信无目标11→target-missing；After可领字段Unknown仍正证，仅SessionAndGuardAllows=false仍正证；负例未改账本。上一轮纯规则反射测试更新为确有Evaluate与EvaluateUnknown两公开声明静态方法，仍无Send/Settle，Decision仅Confirmed与Reason。
- 新增`CyclicNoteUnknownEvidenceResolutionTests`3项真实临时目录Game测试（Game214→217）。测试一：真实AdmitAndReserveFirst(7,On,Before,Period)→MarkInFlight→Settle Unknown预置真实Unknown后，旧ConfirmInFlightFromEvidence(正向)→Rejected confirmation-attempt-not-inflight原Unknown/原文不变；ResolveUnknownFromEvidence(正向)→Applied unknown-resolved-confirmed，唯一id7/key(99,Period,11)/Confirmed；新store读Inspect一致。再次ResolveUnknownFromEvidence正证→Rejected confirmation-attempt-not-unknown、返回done原文不变；实际预检旧Before→target-already-recorded零候选Observed done，纠正After→Candidate仅33且Observed done；仅attempts.json无lock/tmp。
- 测试二：对实际Unknown按顺序传未领After=Before、未完成After(done:No)、independent=false、exclusive=false、before=null、Before.BatchId100、有效无目标11前态、已领After作baseline、不存在id8；全部Rejected对应confirmation原因（claimed-state-unconfirmed、completion-unconfirmed、evidence-not-independent、attribution-unproven、snapshot-not-trusted、batch-mismatch、target-missing、baseline-not-claimable、attempt-not-found），每条Ledger等于实际Unknown、原文与Inspect仍Unknown。真实外部合作租约占用→Unavailable lock-busy/null原文不变，释放仍Unknown。另missing.json正向→Rejected confirmation-attempt-not-found、Ledger Empty不建文件；另pending.json仅Reserve id1 Pending→ResolveUnknownFromEvidence正向→Rejected confirmation-attempt-not-unknown保留Pending原文；最终两文件attempts.json/pending.json无lock/tmp。
- 测试三：真实Unknown文件ReadOnly→ResolveUnknownFromEvidence正向得PersistenceFailed persist-failed/null，原文不变、store.Read Valid等于Unknown、只attempts.json无tmp/lock，不伪报解决；恢复Normal重试同参数→Applied unknown-resolved-confirmed且唯一Confirmed。另broken.json坏schema+正向→Unavailable schema-invalid/null、坏原文不变、无lock/tmp。PersistenceUnverified沿用共享流程、未确定性故障注入。
- 本轮实际Release重建完整Rules645（643+2新增）与Game217（214+3新增），共862项全部通过，零警告零错误。
- 限制：仍为纯规则与本地协调器的显式证据解决，EvaluateUnknown仅扩大合法入口到真实Unknown，所有独立证据声明、前后可信态、无自然/其他写、排他归因仍由调用方如实提供，未经真实独立只读采集管线或服务端回执验证。未确认不推断业务拒绝，不自动将Unknown解为BusinessRejected或重发；仅正向证据可主动解为Confirmed。Applied只核实本地Confirmed结构与原文，仍不等于实际奖励到账、任务真实完成、可重试或授权；无权威周期、真实recvMap、Host/RPC/实机。

## 本轮新增（goal round 195）

- 新`Rules/CyclicStory/CyclicNoteRewardDispatchRules.cs`：不可变`CyclicNoteRewardDispatchDecision(bool Ready, string Reason)`及纯静态`Evaluate(ledger,attemptId,policy,model,periodKey)`。先CyclicNoteAttemptRules.IsValid否则`cyclic-note-dispatch-attempt-state-invalid`；按实际AttemptId定位，缺失（含id0）→`cyclic-note-dispatch-attempt-not-found`；真实条目非Pending（InFlight或任何终态、已解决Unknown）→`cyclic-note-dispatch-attempt-not-pending`。不修改实际ledger，无发送/自然/enter/RPC调用。
- 复核核心：仅在内存中派生`withoutPending = ledger with { Entries = ledger.Entries.RemoveAt(index) }`，再对其调用CyclicNoteRewardAdmissionRules.Evaluate(policy,model,withoutPending,periodKey)。剔除只为避免把已存在的自身Pending误当其他未决阻断；默认关、缺失/null策略或模型、非活动/不可读时间等候选失败、空白周期、其他已记录终端目标碰撞或任何其他未决等沿用纯准入原原因并Ready=false。派生账本不落盘、不清理真实Unknown/终态，其他条目完全保留。
- 准入Eligible后仍须同时满足：model非空BatchId.Value等于该Pending.Key.BatchId、periodKey按StringComparison.Ordinal等于该Pending.Key.PeriodKey（不透明精确保留空白/大小写）→否则`cyclic-note-dispatch-target-mismatch`；该Pending.Key.TaskId出现在准入原序Candidates中→否则`cyclic-note-dispatch-target-not-claimable`。目标可领即可，不要求仍是首候选；如槽序[33,11,22]时候选[33,11]仍可Ready原目标11。全部通过才Ready=true、原因`cyclic-note-dispatch-still-eligible`。纯规则不检查调用方声明真实性、不请求服务端。
- `Game/CyclicStory/CyclicNoteAttemptCoordinator.cs`新增`MarkInFlightIfStillEligible(attemptId,policy,model,periodKey)`：同一合作租约TryAcquire→ReadState实际账本→CyclicNoteRewardDispatchRules.Evaluate；Ready=false返回Rejected原原因+实际未变当前账本，不写。Ready=true才用既有CyclicNoteAttemptRules.MarkInFlight(current,attemptId)并经共享Persist；成功Applied原因`cyclic-note-attempt-inflight`、结构回读等值后Ledger为InFlight。损坏/结构非法或占用在读写前返回Unavailable/null，IO失败PersistenceFailed/null保持原Pending。原无门禁MarkInFlight及既有证据确认API保持，本方法只提供可选受保护转换，不会自动发送或在发送后自动调用；Host尚未强制仅用此入口。
- 新`CyclicNoteRewardDispatchRulesTests`3项（Rules645→648）：①真实Pending7(task11)对新鲜Eligible模型Ready、原Pending未改；候选重排[33,11]仍Ready，默认关策略→cyclic-note-reward-disabled。②null/结构非法账本→state-invalid，空账本/不存在id→not-found，InFlight、Settle为Confirmed/BusinessRejected/Unknown及ResolveUnknown后均→dispatch-attempt-not-pending，原Pending保持Pending。③默认关/null策略、null模型、phase1、recvMap不可读、空白Tab周期等门拒原纯原因；BatchId100或other-day→target-mismatch；After已领或目标未完成→target-not-claimable；另以真Confirmed task22+新Pending id7 task11结构，Green候选含22被整批target-already-recorded拒，而剔除22的非候选模型仍Ready；原实际与派生输入条目值均未修改。
- 新`CyclicNoteGuardedDispatchTests`3项真实临时目录Game测试（217→220）。测试一举真实AdmitAndReserveFirst id7 On Before Period Pending→MarkInFlightIfStillEligible On Before Period→Applied、原因精确为`cyclic-note-attempt-inflight`且唯一id7/原Key/InFlight写入，新store协调器Inspect为InFlight；再次同参数→Rejected dispatch-attempt-not-pending同InFlight原文不变；之后真实ConfirmInFlightFromEvidence正向→Applied confirmed，证明未发送的本地链能接到证据确认；只attempts.json无lock/tmp。
- 测试二对真实Pending7原文先快照，逐项调用受保护转换：new(false)→reward-disabled；null策略→reward-policy-missing；null模型→reward-model-missing；Phase1→phase-not-active；RecvMapReadable false→recv-map-unreadable；Tab周期→admission-period-invalid；BatchId100或other-day→dispatch-target-mismatch；After已领或After(done:No)未完成→dispatch-target-not-claimable；不存在id8→dispatch-attempt-not-found；均Rejected、Ledger等于实际Pending且原文/Inspect保持Pending。外部真实持有租约→Unavailable lock-busy/null原文不变，释放仍Pending。另missing.json正向→Rejected dispatch-attempt-not-found、Ledger Empty且不创建；只attempts.json无lock。
- 测试三真实Pending文件ReadOnly→受保护转换正向→PersistenceFailed persist-failed/null，原文件保持Pending原字节，store.Read Valid等于原Pending，只attempts.json无tmp/lock，没有伪InFlight；恢复Normal重试→Applied cyclic-note-attempt-inflight且唯一InFlight。另写broken.json坏schema后正向→Unavailable schema-invalid/null坏原文不改无lock/tmp。PersistenceUnverified继承共享流程未确定性注入。
- 最终实际Release重建完整Rules648与Game220全部通过，共868项，零警告零错误。一次合并构建测试命令曾卡住已终止；分开构建及完整测试均实际通过。
- 限制：`Ready`和`Applied InFlight`仅是本地状态转换，不代表已发送RPC、已进入服务端在途、任务完成或奖励到账/可领；本层不调用任何Host/网络。尚无真实权威新鲜快照/周期验证或真实发送器，也不自动派发。若复核拒绝，真实Pending按设计保持且仍阻后续候选；没有取消/放弃Pending、回滚InFlight或强制清账API。无自然推进/enter/付费刷新/最高奖励/RPC/授权。

## 本轮新增（goal round 196）

- 重构纯粹共享：`CyclicNoteRewardDispatchRules`新增internal static `EvaluateStoredEligibility(ledger,index,entry,policy,model,periodKey)`容纳既有默认关候选/准入与自身Batch/Ordinal周期/目标可领复核；原公开Evaluate仍先验证账本/存在/Pending后调用它，语义未变，原3测试仍通过。新`Rules/CyclicStory/CyclicNoteRewardClaimPreparationRules.cs`仅在同程序集复用它，不自行发送或改状态。
- 新纯数据类型：`CyclicNoteRewardClaimRequest(long AttemptId,long BatchId,long TaskId,string PeriodKey)`是从真实条目Key派生的惰性本地关联字段；`CyclicNoteRewardClaimPreparation(bool Ready,string Reason,CyclicNoteRewardClaimRequest? Request)`。无JSON/UTF-8线格式、接口名、签名、会话或I/O；PeriodKey与AttemptId为本地关联而非已核实的线上字段。成功`cyclic-note-claim-request-ready`、原因`Ready=true`且Request非null。
- `CyclicNoteRewardClaimPreparationRules.Evaluate(ledger,attemptId,policy,model,periodKey)`顺序：账本无效→`cyclic-note-claim-request-attempt-state-invalid`；不存在id（含0）→`cyclic-note-claim-request-attempt-not-found`；真实阶段非InFlight（Pending、Unknown、Confirmed、BusinessRejected及已解决Unknown）→`cyclic-note-claim-request-attempt-not-inflight`。仅真实InFlight进入共享资格复核：默认关/缺失策略模型等用原原因；在内存投影剔除自身后不保留自身Unresolved误阻，其他终态冲突仍阻；当前BatchId、原不透明PeriodKey Ordinal及原Key.TaskId仍可领（不要求首位）均满足才返回。原账本不写不改阶段不自动Mark。
- Game新增`CyclicNoteRewardClaimPreparationResult.cs`：枚举Prepared/Rejected/Unavailable；不可变结果(Status,Reason,CyclicNoteRewardClaimRequest? Request,CyclicNoteAttemptLedger? Ledger)。协调器新增只读`PrepareRewardClaimRequest(attemptId,policy,model,periodKey)`：同合作租约TryAcquire→ReadState实际账本→纯准备规则；租约/读取不可用返回Unavailable/null Request/null Ledger；纯拒返回Rejected原因/null Request/实际current Ledger；通过返回Prepared/准备规则request/实际current Ledger（仍InFlight）。从不调用Persist、Reserve、MarkInFlight、Settle或Resolve，不发送不承诺。
- 新`CyclicNoteRewardClaimPreparationRulesTests`3项（Rules→651）：①真实InFlight7对新鲜Eligible正证Ready并精确要求AttemptId7/Batch99/Task11/Period原串，原账本仍InFlight；候选重排[33,11]仍得同一request；反射仅声明静态公开方法Evaluate，Request仅四属性。②null/结构非法→state-invalid，空/不存在id99→not-found，Pending及Settled Confirmed/BusinessRejected/Unknown、ResolveUnknown成Confirmed→not-inflight且InFlight原样。③默认关、null策略/模型、Phase1、RecvMap不可读、Tab周期、Batch100或other-day、After已领或未完成、真实Confirmed task22+InFlight task11时Green碰撞拒而排除非候选22的模型Ready皆验证；所有负例保原账本，冲突账本仍两原始条目。
- 新`CyclicNoteRewardClaimPreparationTests`3项真实临时目录Game测试（Game→223）：①经真实AdmitAndReserveFirst+受保护门得InFlight7后Prepare→Prepared精确request与当前InFlight，重复调用与新store协调器Prepare同值，原bytes和InFlight状态不变，只attempts.json无lock/tmp。②真实InFlight原文快照后逐项传默认关、null策略/模型、Phase1、RecvMap不可读、Tab周期、Batch100、other-day、After已领及不存在id8均Rejected对应原因/Request null/Ledger实际InFlight且原文保持；真实外租约占用→Unavailable lock-busy/null Request/null Ledger原bytes不变，释放仍InFlight。missing.json→Rejected claim-request-attempt-not-found/request null/Empty ledger不建文件；另一pending.json真实Pending→Rejected claim-request-attempt-not-inflight/Request null/原Pending及原文，只attempts.json与pending.json无lock。③真实InFlight文件ReadOnly仍能Prepare成功返回精确request且原文/Ledger不变；同只读文件ConfirmInFlightFromEvidence实际写失败PersistenceFailed persist-failed/null保持InFlight（准备视图不等于持久化），恢复后证据确认成功变Confirmed，再Prepare→Rejected not-inflight/request null/终态ledger。坏schema文件→Unavailable schema-invalid/request null/ledger null坏原文不变、无lock/tmp。
- 最终本轮Release重建完整Rules651（648+3新增）与Game223（220+3新增），全部实跑通过，共874项零警告零错误。
- 限制：`Prepared`只是短暂合作租约内观察到的只读描述，锁在方法返回前释放；它不是一次性令牌、已持久化出站命令或发送许可，且同一InFlight可取多次相同描述。尚未实现真实发送/预先持久化外部派发、唯一发送保证、收据或Host强制；无签名/会话/RPC/线协议编解码/实机。调用方仍须提供真实的模型与声明，低级MarkInFlight未受强制。无真实奖励到账、可领取、自然推进、付费刷新或授权。

## 本轮新增（goal round 197）

- 新`Rules/CyclicStory/CyclicNoteRewardClaimWireRules.cs`：不可变`CyclicNoteRewardClaimWireView(bool Ready,string Reason,CyclicNoteRewardClaimRequest? Request,string? InterfaceName,string? ArgumentJson)`及公开常量`InterfaceName = "gs.actCyclicNote.recvTaskRwd"`。这对应玩法文档4.2已登记接口与参数；未引入旧仓库代码或真实会话/凭证。纯静态`BuildArgument(ledger,attemptId,policy,model,periodKey)`先复用CyclicNoteRewardClaimPreparationRules.Evaluate，因此原账本无效/缺失/非InFlight、所有默认关/模型/资格/批次/周期/目标拒绝原因和边界完全相同。
- 仅preparation.Ready且Request非空才生成`System.Text.Json.Nodes.JsonObject`，仅加入batchId=Request.BatchId、taskId=Request.TaskId两个整数键，ToJsonString()返回紧凑无空白的`cyclic-note-claim-wire-argument-ready`视图。接口名放在单独InterfaceName字段不是JSON键；Request中的AttemptId与PeriodKey仅本地关联，不写入ArgumentJson，不添加sign、token、uid或任何额外键。Ready视图同时含本地Request、接口名、JSON参数文本。拒绝时Ready=false、保留原Reason，Request/InterfaceName/ArgumentJson均null。无文件或网络I/O、无签名/令牌获取/封装发送/响应解析，无自然/enter/RPC调用。
- Game新增`CyclicNoteRewardClaimArgumentResult.cs`：`CyclicNoteRewardClaimWireStatus`值Ready/Rejected/Unavailable；结果(Status,Reason,InterfaceName? , ArgumentJson? , Request? , Ledger?)。协调器新增只读`PrepareRewardClaimArgument(attemptId,policy,model,periodKey)`：合作租约TryAcquire→ReadState实际账本→纯BuildArgument；租约或实际读取坏→Unavailable原因/null所有输出与Ledger；纯拒→Rejected原原因/null InterfaceName/ArgumentJson/Request、Ledger=实际current；通过→Ready、接口名、精确JSON、本地Request与仍InFlight的实际Ledger。不调用Persist，不改任何字节或阶段；原PrepareRewardClaimRequest等保持。
- 新`CyclicNoteRewardClaimWireRulesTests`3项（Rules651→654）：①真实InFlight7/On/Eligible生成Ready，InterfaceName与公开常量同精确名称；ArgumentJson等于`{"batchId":99,"taskId":11}`；JsonDocument解析恰两属性、顺序batchId/taskId且值为整数99/11；本地Request仍含AttemptId7/Batch99/Task11/原Period；原账本条目值仍InFlight；槽序重排仍得等值视图。②无效/null账本、缺失id、Pending/Confirmed/BusinessRejected/Unknown、默认关/null策略/模型、Phase1/不可读recvMap/Tab周期/错Batch或period/已领目标全拒绝并返回同一原因、无接口/JSON/请求；原账本不变。③JSON无attemptId/periodKey/sign/token/周期明文，重复Build值相等且不改变原账本，失败无泄漏；反射仅BuildArgument一个公开声明静态方法无Send/Sign/Enter；View恰五属性。
- 新`CyclicNoteRewardClaimArgumentTests`3项真实临时目录Game测试（Game223→226）：①经真实AdmitAndReserveFirst+受保护门得InFlight7，PrepareRewardClaimArgument→Ready精确接口和两字段参数、Request含本地关联、Ledger实际InFlight；原bytes不改，新store协调器重复调用结果值相等，Inspect仍InFlight；只attempts.json无lock/tmp，JSON无sign/token/本地ID/period。②真实InFlight原文快照后传默认关、null策略/模型、Phase1、recvMap不可读、Tab周期、Batch100、other-day、After已领、不存在id8→全Rejected对应原因/无接口/JSON/Request但Ledger=原InFlight原文不变；外部真实租约→Unavailable lock-busy/无任何输出或Ledger原bytes不变，释放后仍InFlight。missing.json→Rejected claim-request-attempt-not-found/无输出/Empty不建文件；pending.json真实Pending→Rejected not-inflight/无接口/JSON/Request并保持pending原bytes；broken.json坏schema→Unavailable schema-invalid/无输出与Ledger，坏原文不动无lock/tmp。③真实InFlight文件设ReadOnly仍可PrepareRewardClaimArgument Ready得到精确参数视图、原bytes与InFlight不变；同一文件ConfirmInFlightFromEvidence真实写入→PersistenceFailed persist-failed/null保持InFlight，恢复后可证据确认Confirmed；随后再PrepareRewardClaimArgument→Rejected not-inflight/无接口/JSON/Request并返回已确认Ledger；只attempts.json无lock/tmp。
- 本轮实际Release重建最终Rules654（651+3）与Game226（223+3），全部完整通过，共880项，零警告零错误。
- 限制：这是依据玩法文档确认的接口名及字段形状生成的本地只读参数视图，尚未对真实服务端验证线格式/字段类型，不是完整签名请求帧。未使用现有GameRequestSigner/会话/凭证，不添加签名字段，不发网络，不持久化出站命令，不生成一次性nonce/幂等键。接口名和JSON可重复读取形成同样文本；Ready不表示获得发送许可、已发送、服务器受理或奖励到账；Rejected也不表示业务拒绝。无Host动作接线、真实回执、响应解码、重试或实机验证，不自动自然推进/enter/付费刷新。

## 本轮新增（goal round 198）

- `Rules/CyclicStory/CyclicNoteAttemptRules.cs`扩展：`CyclicNoteAttemptPhase`新增`Abandoned=6`；IsValid阶段上限扩至Abandoned，仍要求正且严格升序尝试号、Key合法唯一、最多一个Pending/InFlight/Unknown未决。Abandoned是终态且不计未决。未加Outcome枚举成员或自动映射，原有Settle/Resolve/Outcome语义不变。
- 新纯转移`AbandonPending(state,attemptId,neverDispatchedConfirmed)`：先IsValid→state-invalid、attemptId<=0→id-invalid、未找到→not-found、真实阶段必须Pending→not-pending；之后`neverDispatchedConfirmed=false`→`cyclic-note-attempt-abandon-dispatch-unconfirmed`拒绝原样；true→Accepted原因`cyclic-note-attempt-abandoned`，只把该条目Phase改Abandoned，id/key/顺序/其他条目不变。调用方确认只是声明，本规则无法证明外部从未发送；禁止将已可能派发的意图当未派发来放弃。
- 持久格式（round199修正）：round198初稿曾把新终态phase6写入v1；round199改为含Abandoned的账本使用v2，v1明确拒绝Abandoned。无自动迁移；旧构建不识别v2会报version-unsupported，因此不能以新编码回滚到旧二进制。见round199版本规则。
- `CyclicNoteRewardAdmissionRules.Evaluate`针对真实显式Abandoned更新：此前非未决终态仅Confirmed/BusinessRejected；现在Confirmed/BusinessRejected候选仍触发原整批target-already-recorded零候选，不放松。Abandoned条目不再当作碰撞，而是从候选输出永久排除（该账本属于单账号范围且条目不存账号字段；匹配同BatchId、精确不透明PeriodKey、TaskId即可）。若选择原候选全部被排除→Eligible=false、原因`cyclic-note-admission-no-unattempted-candidate`、零候选，不让选出已放弃目标。其他Batch/Period不受该条目影响。无未决且仍有未尝试可领候选时返回原further-checks及剩余原序候选。
- 下游自动生效且不复活：Abandoned不是Pending不能被派发门、不是InFlight/Unknown不能被证据确认、不是未知不能被EvaluateUnknown、不是InFlight不能被准备请求。它仍是同Key永久粘滞记录，阻止再Reserve。准入过滤只为可继续处理同计划中的其他目标；新Pending id更大、原Abandoned保留在真实账本排序。完成其他目标后再次规划仍不重选已放弃TaskId。
- `CyclicNoteAttemptCoordinator`新增`AbandonPending(attemptId,neverDispatchedConfirmed)`经既有Execute：同合作租约实际读→纯转移→拒原原因+实际current不写→接受写Abandoned并Valid结构等值回读Applied。坏/结构非法/租约占用→Unavailable/null保原文件；ReadOnly或其他IO/权限写失败→PersistenceFailed persist-failed/null仍保留真实Pending，不伪报Abandoned。不会自动放弃，没有撤回已派发、清除InFlight/Unknown、重置或重新开启同Key方法。
- 新`CyclicNoteAttemptAbandonmentTests`3项（Rules654→657）：①false确认拒绝原Pending未变；true只转实际Pending id1/key/task11为Abandoned，Codec含phase6并成功Load等值，原账本Pending不变；再放弃已Abandoned拒绝not-pending。②null/默认/非法Phase7→state-invalid、id0/id99、InFlight及各Outcome终态、Unknown经Resolve后的终态全部not-pending或对应原因且原态不变。③真实Abandoned task11对Eligible候选[11,33]只输出33；仅候选11时no-unattempted-candidate；其他period/batch不排除；Confirmed task22+Abandoned task11混合模型仍有Green碰撞整批拒；原始Reserve后新增Pending id2 task33可通过派发门，真实转InFlight后准备请求精确AttemptId2/Batch99/Task33/Period，Abandoned条目不成为InFlight/确认对象。
- 新`CyclicNoteAbandonmentCoordinatorTests`3项真实临时目录Game测试（Game226→229）：①真实Admit Pending id7→Abandon false拒绝原bytes/Pending不变；true→Applied abandoned，新store协调器Inspect回读phase6；重调放弃、受保护门、正向证据确认均拒not-pending/not-inflight并保原文；预检实际观测Abandoned但候选只剩33；协调器实际AdmitAndReserveFirst id8再从当前账本预留33为Pending，两条[7 Abandoned/11,8 Pending/33]，只attempts.json无lock/tmp。②真实Pending id0/id99拒保持原Pending；通过门变真实InFlight及Unknown后Abandon true均Rejected not-pending并保各自原文；再把Unknown显式解决BusinessRejected终态后Abandon仍拒且终态不变。③真实Pending持外租约→Unavailable lock-busy/null原bytes；ReadOnly Abandon true→PersistenceFailed persist-failed/null原Pending与原文不变，恢复后重试Applied abandoned；missing→Rejected not-found/Empty不建；broken schema→Unavailable schema-invalid/null坏原文不变无lock/tmp。
- 最终Release重建完整Rules657（654+3）与Game229（226+3）全通过，共886项，零警告零错误。
- 限制：仅对真实Pending且调用方明确承诺neverDispatchedConfirmed=true的本地显式单向终结；不会自动或按时间放弃，不适用于可能已送出的InFlight或Unknown，更不撤回外部请求。声明无法防止绕过状态机的外部乱用。Abandoned永不开新尝试同Key，仍可能阻止该服务器的首候选；只有其他未尝试候选能继续。未新增跨周期清账、历史删除、迁移/旧工程兼容、真正Host/RPC或奖励动作；仍不证明任务实际未完成/未领或已领，不是授权。

## 本轮新增（goal round 199）

- 修正round198 schema：`Rules/CyclicStory/CyclicNoteAttemptCodec.cs`不再把Abandoned写入v1。Serialize先检查合法ledger，仅当Entries任一条Phase=Abandoned时version=2，否则继续version=1；原五字段、顺序、紧凑JSON、数字与period转义完全不变。因此空、Pending、InFlight、Confirmed、BusinessRejected、Unknown既有账本输出仍原v1字节；含Abandoned输出`{"version":2,..."phase":6...}`。
- TryDeserialize版本门：精确整数version仅接受1或2，其余（0、-1、3、2147483648等）保持`cyclic-note-attempt-version-unsupported`且ledger null；两版本均先严格解析原字段与值类型并整账本IsValid。随后显式规定v1含Abandoned→`cyclic-note-attempt-state-invalid`/null，不把旧v1当可带phase6；v2允许旧合法阶段与Abandoned。全局IsValid仍只认1..6，v2 phase7照旧失败域校验（state-invalid），未知phase不因版本升级放宽。
- 新解码后重序列化canonical：v1旧状态无Abandoned保持v1；v2文件若只含旧阶段读回后Serialize按内容选择v1（canonical写回旧格式，不需新语义）。FileStore读时使用codec，Abandoned真实临时目录写读在Game全套重跑保持通过。
- 测试更新：round198的Abandonment roundtrip断言由v1改为明确StartsWith`{"version":2,`且含phase6，读回等值、序列化同v2；既有Codec非法阶段探针恢复用v1 phase6预期state-invalid；既有“不支持版本”数组把已受2支持的2移出，改探3保持other cases；既有v1精确roundtrip与unknown-phase边界保持不变。
- 新`CyclicNoteAttemptCodecVersioningTests`2项（Rules657→659）：①Pending、InFlight、Confirmed各自Serialize均StartsWith v1，读回Entries等值且重序列化字节同；Abandoned序列化v2含phase6，解码后条目等值且Abandoned，再序列化同字节。②手工v1 phase6被拒state-invalid/null；v2 phase6接受为Abandoned；v2 phase1接受并canonical写回v1；v2 phase7拒state-invalid/null；v3拒version-unsupported/null。
- 本轮实际Release重建完整Rules659（657+2）与Game229（Game无新增测试，重建重跑验证FileStore经v2协议仍全通过），共888项，零警告零错误。
- 限制：仅Codec版本规则纠偏，无自动迁移器/备份/降级工具；round198历史临时文件若以v1 phase6保存，本轮会按state-invalid拒读（该初稿未作为稳定发行格式，正式文件输出已统一v2）。旧二进制不识别v2将按unsupported拒绝，不能降级兼容。FileStore仍单文件合作租约，无更强跨进程锁/掉电恢复/目录事务；未触及奖励语义或Host/RPC/授权，所有Abandoned仍仅显式本地终态。

## 本轮新增（goal round 200）

- 新`Rules/CyclicStory/CyclicNoteRewardClaimEvidenceCodec.cs`同时定义不可变`CyclicNoteRewardClaimEvidence(long AttemptId,CyclicNoteAttemptKey Key,CyclicNoteRewardReadModel Before,CyclicNoteRewardReadModel After,bool EvidenceIndependentOfClaim,bool AttributionExclusiveToThisAttempt)`与静态`CyclicNoteRewardClaimEvidenceCodec`。只是本地规范化证据包结构/编码，供未来耐久审计接线；不是真实抓取器、可信时间戳、签名收据或独立验证，不改变账本/确认/Unknown解决。
- 结构谓词：AttemptId>0、Key非null且BatchId/TaskId>0、PeriodKey非空白（原不透明字符串保真，含引号/换行/Unicode）；Before/After均非null且各自BatchId为正且恰等于Key.BatchId；各自Slots非default、恰3、各槽非null/TaskId正且互异/Completed、RecvMapClaimable、AlreadyClaimed皆为合法CyclicNoteFact枚举。不要求活动存在、4002、Phase2、任何可信标志为true、无障碍或归因排他；false标志与不可信快照如实存储供审计，绝不能因此当作正向证据。
- `Serialize(evidence)`对null或结构不满足抛ArgumentException；有效包输出`JsonObject.ToJsonString()`紧凑canonical：根version1及attemptId/batchId/periodKey/taskId/evidenceIndependentOfClaim/attributionExclusiveToThisAttempt/before/after九键；每快照十键activityExists/activityType/phase/batchId/serverTimeTrusted/sessionAndGuardAllows/authoritativeSnapshotConfirmed/noNaturalProgressionOrOtherWritesConfirmed/recvMapReadable/slots，槽四键taskId/completed/recvMapClaimable/alreadyClaimed（枚举为整数）。轮次读取依据未改变。
- `TryDeserialize(json,out evidence,out error)`失败不部分返回：空白/空白字符→cyclic-note-evidence-json-empty；JsonDocument解析JsonException→cyclic-note-evidence-json-invalid；根非对象、非精确十/九/四键、未知/重复/缺失键、类型不符（字符串冒充数字/布尔、小数、越界等）→cyclic-note-evidence-schema-invalid；version非精确整数1→cyclic-note-evidence-version-unsupported；合法结构但键/批次绑定不成立或重复TaskId等整体校验失败→cyclic-note-evidence-state-invalid。成功则回读原字段/空值/Unicode，重序列化同canonical字节。
- 新`CyclicNoteRewardClaimEvidenceCodecTests`3项（Rules659→662）：①含引号、换行和中文的周期字符串及前后受信/不受信事实经Serialize→TryDeserialize→重Serialize字节相同，AttemptId/Key/flags/各槽事实及false权限、可信标记精确保留；独立证据false/排他true也可编码，不把false解释为业务拒绝。②null/零id/坏Key/错Before批次/单槽等结构非法序列化抛ArgumentException；null/空白/无效JSON/根null/数值冒充/布尔string/重复键/额外槽字段/小数Phase/taskId string等全部失败并null/error精确。③version2拒unsupported；AttemptId0、根BatchId100与快照绑定不符、非法Fact99、重复任务ID等拒；反射限Serialize/TryDeserialize两公开声明静态方法，无Verify/Confirm/Send/Save成员。
- 本轮Release重建Rules完整662（659+3）全过；重建Game完整229（无新Game测试或生产改动，依赖仅引用新Rule类型）全过，共891项，零警告零错误。测试草稿修正了JSON转义书写假设（改为读取解析后的periodKey等值）以及根batch替换只改根键；最终通过。
- 限制：仅纯Rules规范化本地证据包及Codec，无对应FileStore/租约/协调器自动写入或读取连线，不自动决定确认/拒绝，不进真实审计日志。前后快照由调用方提供且flags仍只是声明；编码成功/结构合法不代表独立、可信、归因正确、服务期真实或奖励到账。无原始协议响应解析/服务端时间戳/请求关联ID/数字签名或防篡改，不能替代原始证据保留或安全审计。JSON包含活动任务状态，应按账号私有资料处理，不写日志或泄露账户凭据；无Host/RPC/实机。

## 本轮新增（goal round 201）

- 新`Game/CyclicStory/CyclicNoteRewardEvidenceFileStore.cs`：枚举`CyclicNoteRewardEvidenceFileStatus`值Missing/Valid/Invalid；不可变读取结果(Status, CyclicNoteRewardClaimEvidence? Evidence, string? Error)；显式路径构造非null/空白否则ArgumentException，保存FullPath=GetFullPath，仅单文件。另有可选合作租约`TryAcquireExclusiveLease(out string? error)`与IDisposable `CyclicNoteRewardEvidenceFileLease`。
- Read不自动拿锁：路径为目录→Invalid/null/error `cyclic-note-evidence-file-read-failed`；文件不存在（含父目录不存在）→Missing/null/null且不创建目录；存在则UTF8读文并交CyclicNoteRewardClaimEvidenceCodec，结构有效→Valid+evidence/null error，否则→Invalid/null+原Codec原因（json-empty/json-invalid/schema-invalid/version-unsupported/state-invalid），不修复或覆盖坏原文。捕获IOException/UnauthorizedAccessException→Invalid读失败。无自动验证真实性、确认或改账本。
- Write先ArgumentNullException.ThrowIfNull，再调用Codec.Serialize验证（无效证据→ArgumentException，未触文件系统不写）；在进程内门内创建父目录，同目录随机点tmp临时文件用FileMode.CreateNew、FileAccess.Write、FileShare.None、WriteThrough，UTF8无BOM写canonical字节，Flush(flushToDisk:true)，File.Move(tmp,path,overwrite:true)。finally尽力删除残留tmp（清理自身也捕IO/权限）；移动前的异常保持旧文件不动且传播调用者，包括真实ReadOnly导致IOException/UnauthorizedAccessException。无锁自动取得、无写后读回验证、无目录fsync/多文件事务/加密/访问控制。
- 可选租约：TryAcquire只创建一个`_path+".lock"`的FileStream（父目录按需创建，OpenOrCreate、ReadWrite、FileShare.None、DeleteOnClose、非等待）；IO冲突→null/error`cyclic-note-evidence-file-lock-busy`，权限/不可用→null/`cyclic-note-evidence-file-lock-unavailable`。没有等待/超时/强抢；Dispose经Interlocked交换释放，正常关闭后不残留lock。它只是合作约定：Read/Write不检测也不自动持有它，且与尝试账本FileStore的`.lock`/文件互不阻塞，不组成跨文件原子事务。
- 新`CyclicNoteRewardEvidenceFileStoreTests`3项真实临时目录（Game229→232）：①父目录未存在时Read Missing不创建；Write含引号/换行/中文周期、false/true声明及受信/不受信前后快照的证据包创建父目录，原字节=Codec.Serialize，无BOM、canonical且无明文换行；Read Valid Exact同字节、新store实例同结果；目录仅evidence.json无*.tmp无.lock。②null/空白路径ArgumentException；Write(null)ArgNull、AttemptId0/单槽证据ArgumentException且无文件生成；已有无效JSON、version3、空白文本分别Invalid/json-invalid、version-unsupported、json-empty且原文不被修复；目录目标Invalid read-failed；无tmp/lock。③取得真实租约后第二个请求null/lock-busy，但Read仍可Valid（不自动锁）；Dispose后再取成功，释放后.lock不存在。ReadOnly真实Write失败（捕IO/权限）原文及Valid旧bundle保持；目录仅evidence.json，无tmp/lock；恢复Normal写第二包成功，字节更新、Valid回读等于第二包、无残留。
- 本轮Release重建Game（生产与测试）0警告错误，完整Game232（229+3）与未改Rules完整重跑662皆通过，共894项。
- 限制：证据旁车存储仅保存调用方提供的规范化结构，不验证独立来源/归因/可信标志/真实周期，也不自动决定Confirmation或Unknown解决；尚无Coordinator审计接线、无历史多版本/追加日志（覆盖单文件）、无证据与账本原子提交/回滚，两者租约互不协调，可能一写成功一写失败。Write失败保持旧文件不证明新证据未写；未提供写入确认/回读/签名防篡改。包含活动状态，调用方须按账号私有数据保护；无真实采集、Host、RPC、到账或授权。

## 本轮新增（goal round 202）

- `CyclicNoteRewardClaimEvidenceCodec.IsStructurallyValid`仅由private改为internal供同程序集复用，公开Codec仍只有Serialize/TryDeserialize；结构定义/flags不验证等均未变。新`Rules/CyclicStory/CyclicNoteRewardClaimEvidenceRules.cs`：不可变`CyclicNoteRewardEvidenceAssessment(bool Confirmed,string Reason)`及纯静态`Evaluate(ledger,evidence)`，不写不自动确认或拒绝。
- 纯关联顺序：账本无效（含null/default）→`cyclic-note-evidence-attempt-state-invalid`；evidence非null且通过Codec结构谓词→否则`cyclic-note-evidence-bundle-invalid`；按evidence.AttemptId在实际ledger找到条目→否则`cyclic-note-evidence-attempt-not-found`；entry.Key须等于evidence.Key（BatchId、不透明PeriodKey、TaskId全部值相等）→否则`cyclic-note-evidence-key-mismatch`。之后真实Phase=InFlight才调用CyclicNoteRewardConfirmationRules.Evaluate；真实Phase=Unknown才调用EvaluateUnknown；Pending、Confirmed、BusinessRejected、Abandoned均→`cyclic-note-evidence-attempt-not-awaiting-confirmation`。
- 评审仍复用既有严格正向门槛：独立只读证据、排他归因、同批次可信前后态、无自然/其他写、前态已完成可领未领、后态已完成已领；不新增放宽或错误文本分类。返回Confirmed=原decision.Confirmed、Reason=原原因（正证`cyclic-note-confirmation-evidence-observed`，负证保原confirmation原因）。仅读取实际账本与传入快照，原态不变、不自动Settle/Resolve Unknown/掉Abandoned记录。
- Game新`CyclicNoteRewardClaimEvidenceReviewResult.cs`：`CyclicNoteRewardEvidenceReviewStatus`值Confirmed/NotConfirmed/Unavailable及结果(Status,Reason,CyclicNoteAttemptLedger? Ledger,CyclicNoteRewardClaimEvidence? Evidence)。协调器新增只读`ReviewRewardClaimEvidence(evidence)`：合作租约TryAcquire→ReadState实际账本→纯关联评审。租约/读取/校验不可用→Unavailable原因/null Ledger/null Evidence；可用时Confirmed或NotConfirmed按评审判定，保留实际current Ledger和传入evidence（含invalid bundle）以解释。无Persist调用，不自动读/写旁车证据文件，不结算。
- 新`CyclicNoteRewardClaimEvidenceRulesTests`3项（Rules662→665）：①结构绑定正证对真实InFlight及真实Unknown均Confirmed/evidence-observed，二者条目与阶段保持；反射该规则仅一个公开声明静态方法。②null/default ledger invalid；evidence null、AttemptId0、错误Batch快照、空Period结构非法→bundle-invalid；缺id8→not-found；分别改Evidence.Key Batch100/周期other-day/任务33且保持结构合法→key-mismatch；Empty/Absent→not-found；Pending及Confirmed/BusinessRejected终态与真实Abandoned→not-awaiting；实际InFlight未变。③evidence独立声明false、归因false、After非权威或无自然/其他写、After未完成、After仍未领→各自原confirmation原因；Before/After仅SessionAndGuardAllows false仍Confirmed且实际仍InFlight。
- 新`CyclicNoteRewardEvidenceReviewTests`3项真实临时目录Game测试（Game232→235）：①真实Admit+受保护门→InFlight；Evidence FileStore真实Write→Read Valid decoded bundle→Review→Confirmed/evidence-observed、Ledger=InFlight、Evidence重新Serialize同旁车原文；账本与旁车原bytes unchanged且Inspect仍InFlight。随后显式ConfirmInFlightFromEvidence才Applied持久Confirmed；同证据再Review→NotConfirmed/not-awaiting并返回终态Ledger，不修改旁车。②真实InFlight原bytes快照后Review独立false、After未领、Key错period、AttemptId8、AttemptId0→NotConfirmed对应原因且返回真实InFlight；外租约占用→Unavailable lock-busy/null Ledger/null Evidence且原bytes不变；missing→NotConfirmed evidence-attempt-not-found/Empty不建文件；另一Pending→NotConfirmed not-awaiting/Pending原bytes；broken坏schema→Unavailable schema-invalid/null且坏原文不变；无lock/tmp。③真实InFlight文件ReadOnly，Review结构正证→Confirmed/evidence-observed且原bytes/InFlight不改；同文件显式Confirm写盘→PersistenceFailed/null保持InFlight；恢复Normal后Confirm→Applied Confirmed；终态再Review→NotConfirmed/not-awaiting，无lock/tmp。
- 本轮最终Release重建完整Rules665（662+3）与Game235（232+3）全部通过，共900项，零警告零错误。
- 限制：评审输入仍是调用方提供的规范化证据包，可由FileStore解码或手工构造；结构有效+键一致仅保证本地关联形状，不证明独立采集、归因真实、周期权威或奖励到账。旁车文件不自动送入评审，评审也不存档/追加审计日志；若文件或账本在取证据后变化须由调用方重读。存在跨文件非原子与TOCTOU，没有统一跨账本/证据锁或强制锁。Review结果Confirmed只是本地规则认可的正向证据，不持久改状态、不授权RPC、不代替独立验证/签名/回执；Unknown仍需显式解决办法。无Host/RPC/真实采集或实机。

## 本轮新增（goal round 203）

- 扩展`Game/CyclicStory/CyclicNoteAttemptCoordinator.cs`：新增既有同名重载`ConfirmInFlightFromEvidence(CyclicNoteRewardClaimEvidence? evidence)`；原(long attemptId,before,after,independent,exclusive)入口与Review/Prepare等均保持。本轮无Rules行为修改，完整重跑验证。
- 新重载流程：同一合作租约TryAcquire→ReadState实际账本（坏/结构非法或租约占用→Unavailable/null，不进入评审）→`CyclicNoteRewardClaimEvidenceRules.Evaluate(current,evidence)`。若!Confirmed返回Rejected+原原因+实际未变current（包含bundle-invalid、attempt-not-found、key-mismatch、not-awaiting-confirmation及所有confirmation门槛原因），一律不写，也不推断业务拒绝。仅Confirmed=true才取evidence.AttemptId调用CyclicNoteAttemptRules.SettleInFlight(current,id,Confirmed)并用共享Persist写盘Valid结构值Equals回读；成功Applied原因`cyclic-note-attempt-confirmed`、Ledger为唯一真实原Key已Confirmed。评审与写在同一合作租约内，不存在先Review释放再Confirm的窗口。
- 持久失败区分：坏/占用在ReadState/拿租约返回Unavailable/null不动坏文件；真实ReadOnly等Write IO/权限异常→PersistenceFailed persist-failed/null，保留原InFlight不伪报Confirmed；PersistenceUnverified继承既有未确定性故障注入分支。缺失账本读取为合法Empty后纯评审→Rejected evidence-attempt-not-found、Ledger Empty、不创建文件。不调用ResolveUnknown，不处理Pending/Unknown/终态为确认；Abandoned也不能复活。
- 仅写尝试账本，不读写证据旁车文件、不自动归档/追加审计日志；即使bundle由CyclicNoteRewardEvidenceFileStore解码而来也不回写其文件。成功确认后旁车原文完全不变；旁车可能另被删除或过时也不影响已合法传入的不可变bundle。无跨文件事务/锁、无凭证签名或来源真实性验证。
- 新`CyclicNoteEvidenceBundleConfirmationTests`3项真实临时目录Game测试（Game235→238）：①真实Admit+受保护门得InFlight；Evidence FileStore真实写旁车→Read Valid成decoded→调新重载→Applied confirmed，唯一id7/原Key/Confirmed；新store协调器Inspect Observed同终态且旁车原bytes不变。再以同一decoded重调→Rejected evidence-attempt-not-awaiting-confirmation返回done、ledger原bytes不变；无lock/tmp。②真实InFlight原bytes快照后逐项传null、AttemptId0、单槽坏Before→bundle-invalid；错周期other-day或错任务33→key-mismatch；AttemptId8→attempt-not-found；独立声明false→evidence-not-independent；排他false→attribution-unproven；After非权威→snapshot-not-trusted；After仍未领→claimed-state-unconfirmed，全Rejected对应原因并返回实际InFlight且账本bytes/Inspect保持。另pending.json真实Pending以有效bundle→Rejected not-awaiting返回Pending且原bytes不变，目录仅attempts.json/pending.json无lock/tmp。③真实InFlight被外部租约占→Unavailable lock-busy/null原bytes保持；ReadOnly后新重载正bundle→PersistenceFailed persist-failed/null原bytes/store.Read Valid仍InFlight；恢复Normal重试才Applied Confirmed。missing→Rejected evidence-attempt-not-found/Empty不创建；broken坏schema→Unavailable schema-invalid/null坏原文不变，无tmp。
- 本轮无Rules改动，Release重建Game并完整跑Game238（235+3）全过，Rules完整重跑665全过，共903项，零警告零错误。测试草稿修正了对目录文件数的单数断言（实际两预期文件）并移除无意义路径断言；最终通过。
- 限制：仍只是以调用方提供的规范化证据包绑定实际InFlight后做本地状态确认；新重载不验证证据真实独立性/排他归因/权威周期或奖励到账，也不将bundle当作可信回执。无自动旁车归档、无与账本的原子提交、无独立第三方审计/加密/防篡改；成功仅本地Confirmed写入，若旁车保存失败或未调用保存不影响确认但缺审计副本，需另行妥善处理。无真实采集/Host/RPC/自动重试/奖励到账或授权。

## 本轮新增（goal round 204）

- 新`Game/CyclicStory/CyclicNoteRewardEvidenceArchiveResult.cs`：`CyclicNoteRewardEvidenceArchiveStatus`值Archived/Rejected/Unavailable/PersistenceFailed/PersistenceUnverified/ConfirmedArchiveFailed；不可变结果(Status,Reason,CyclicNoteAttemptLedger? Ledger,CyclicNoteRewardClaimEvidence? Evidence)。明确独立状态表达“确认账本已持久但归档未核实”，不把部分失败误报全失败或已归档。
- 协调器新增`ConfirmInFlightFromEvidenceAndArchive(evidence,CyclicNoteRewardEvidenceFileStore evidenceStore)`：先ArgumentNullException.ThrowIfNull(evidenceStore)（在本轮账本写入前），继而调用round203整包重载ConfirmInFlightFromEvidence(evidence)完成同租约实际关联评审与持久确认。若该结果非Applied，按Rejected/Unavailable/PersistenceFailed/PersistenceUnverified一一映射并保留原Reason、原Ledger（Unavailable/Unverified为null）和所传Evidence，不调用证据Store任何方法、不创建归档目录/文件。
- 仅账本确认Applied后顺序第二阶段：写入调用方显式传入的规范化证据旁车Store.Write(evidence)（无BOM UTF8、验证结构、WriteThrough/Flush/覆盖Move/清tmp），再Read核实Status=Valid、Evidence非null且两canonical编码字节相同。两阶段成功返回Archived、原因`cyclic-note-evidence-archived`、Ledger为已Confirmed实际回读状态、Evidence为同传入包。这一阶段与第一阶段不在同一租约/事务内，没有跨文件原子提交。
- 归档阶段若Store.Write抛IOException或UnauthorizedAccessException，账本已持久Confirmed，返回ConfirmedArchiveFailed原因`cyclic-note-evidence-archive-failed`及已确认Ledger与实际传入Evidence；若Write未抛但Read非Valid/空/或回编码不相等，同样ConfirmedArchiveFailed原因`cyclic-note-evidence-archive-unverified`。不尝试回滚账本、不自动重试归档、不改回InFlight/Unknown，不发送或给奖励。其他未捕异常不冒充归档确认成功。
- 重要恢复语义：若返回ConfirmedArchiveFailed，账本已确认，同一证据重调整体方法会走Confirm得到Rejected not-awaiting并映射Rejected，不会再写旁车（这是有意避免把归档绑定到未执行确认）。调用方应先处理归档IO/权限，再直接对同一显式证据Store执行写入或独立归档补救；本轮Game测试演示恢复权限后直接evidenceStore.Write成功。归档为单文件覆盖，可能覆盖旧包而失去旧历史；不提供多版本审计。
- 新`CyclicNoteEvidenceArchiveTests`3项真实临时目录Game测试（Game238→241）：①真实InFlight+规范化Evidence，ConfirmAndArchive→Archived/原因archived/实际Ledger唯一id7原Key Confirmed/Evidence同包，新协调器Inspect与store读一致；旁车Valid且序列化同证据原文，账本已变Confirmed。随后同证据重调→Rejected evidence-attempt-not-awaiting-confirmation、Ledger终态、旁车bytes不变；删除旁车文件后重调仍Rejected且不重建文件；无lock/tmp。②null store参数先抛ArgumentNull且真实InFlight与bytes不变；null bundle→Rejected bundle-invalid；AttemptId0→bundle-invalid；错Period→key-mismatch；独立false→evidence-not-independent；After未领→claimed-state-unconfirmed；各返回同实际InFlight且旁车目标父目录未创建。另真实Pending有效bundle→Rejected not-awaiting/Pending原bytes且无归档目录。③真实外租约→Unavailable lock-busy/Ledger null/证据返回且未建归档；attempts文件ReadOnly调→PersistenceFailed persist-failed/null，未建归档目录且账本仍InFlight。再预写不同旧证据包并把旁车文件ReadOnly，固定实际调用→Confirm阶段先把账本持久Confirmed，归档替换失败→ConfirmedArchiveFailed/archive-failed、Ledger已Confirmed且store.Read一致，旧旁车原文/Value保持；恢复Normal后直接归档新Evidence成功，实际账本仍Confirmed，无lock/tmp。
- 本轮无Rules改动；Release重建Game生产与测试并完整跑Game241（238+3）全过，Rules完整重跑665全过，共906项，零警告零错误。测试草稿修正了故意删除旁车后仍预期文件存在的错误断言，最终全通过。
- 限制：该编排只是方便地顺序连接本地确认与本地规范化证据归档；仍不验证证据来源、独立性、排他归因、真实周期或奖励到账；Archived只表示两处本地状态/归档已核实，不是权威审计或防篡改证明。无跨文件事务/租约统一/回滚/自动重试/幂等归档锁/历史，ConfirmedArchiveFailed必须由调用方明确处理且不可因此重试已确认领取。旁车为单文件可覆盖，不保证长期保留；包含活动状态应按私有资料保护。无真实Host/RPC/响应或授权。

## 本轮新增（goal round 205）

- `Rules/CyclicStory/CyclicNoteRewardClaimEvidenceRules.cs`新增纯静态`EvaluateUnknown(ledger,evidence)`返回现有`CyclicNoteRewardEvidenceAssessment`；原`Evaluate`仍接受真实InFlight或Unknown两类评审且未改语义。新方法顺序：无效账本→state-invalid；evidence null/非结构有效→bundle-invalid；按AttemptId找不到→attempt-not-found；完整Key不等（Batch/原opaque Period/Task）→key-mismatch；实际Phase不是Unknown（InFlight、Pending、Confirmed、BusinessRejected、Abandoned或已解决终态）→`cyclic-note-evidence-attempt-not-unknown`；仅真实Unknown调用原CyclicNoteRewardConfirmationRules.EvaluateUnknown并原样返回Confirmed/Reason。无写入或自动Resolve。纯规则反射测试更新为两公开声明静态方法Evaluate/EvaluateUnknown。
- 新`CyclicNoteRewardUnknownEvidenceAssociationTests`2项（Rules665→667）：①真实Unknown正证→Confirmed/evidence-observed且账本entries/阶段保持；通用Evaluate对同Unknown也正证；EvaluateUnknown对真实InFlight、Pending、Confirmed、BusinessRejected、真实Abandoned、ResolveUnknown后的终态全部not-unknown；InFlight未受损。②null/default ledger→state-invalid；bundle null、AttemptId0、After批次100结构失配→bundle-invalid；AttemptId8→not-found；Key改Batch100（快照随键）、period other-day、task33且其余结构有效→key-mismatch；独立false/归因false、Before时间不可信、After未排除其他写→保原confirmation原因；After未完成→completion-unconfirmed；After仍未领→claimed-state-unconfirmed；After已领作baseline→baseline-not-claimable；Before仅SessionAndGuardAllows false仍正证；最终Unknown未改。
- `Game/CyclicStory/CyclicNoteAttemptCoordinator.cs`新增同名重载`ResolveUnknownFromEvidence(CyclicNoteRewardClaimEvidence? evidence)`；原(long attemptId,before,after,independent,exclusive)入口保持。同合作租约TryAcquire→ReadState实际账本（坏/占用Unavailable/null）→纯EvaluateUnknown(current,evidence)；未Confirmed则Rejected原原因+实际未变current不写，不把门槛失败业务拒绝。仅Confirmed=true才调用CyclicNoteAttemptRules.ResolveUnknown(current,evidence.AttemptId,Confirmed)并经共享Persist Valid结构Equals回读，成功Applied、原因`cyclic-note-attempt-unknown-resolved-confirmed`、Ledger唯一真实条目已Confirmed；不调用SettleInFlight或确认InFlight/Pending/终态。
- 只写尝试账本，不读取/写入旁车、不归档证据、不自动重试或发送；bad bundle/错键/门槛/缺attempt/阶段不符全不会修改真实文件。真实ReadOnly等写入IO/权限失败→PersistenceFailed persist-failed/null保留原Unknown，不伪报解决；恢复后同参数重试可成功。PersistenceUnverified仍沿用未确定性故障注入的共享分支。
- 新`CyclicNoteUnknownBundleResolutionTests`3项真实临时目录Game测试（Game241→244）：①真实Admit→受保护门InFlight→Settle Unknown；Evidence FileStore写旁车→Read Valid decoded→新重载→Applied unknown-resolved-confirmed、唯一id7原Key/Confirmed；旁车原bytes完全不变，新store协调器Inspect Observed=done；同decoded重调→Rejected evidence-attempt-not-unknown并返回done/账本原bytes不变；无lock/tmp。②真实Unknown原文快照后传null、AttemptId0、单槽坏Before→bundle-invalid；错period→key-mismatch；AttemptId8→attempt-not-found；独立false、排他false、After recvMap不可读、After未领→各自原confirmation原因；全部Rejected、返回实际Unknown且原bytes/Inspect保持。外部租约占用→Unavailable lock-busy/null原bytes保持；另inflight.json真实InFlight及pending.json真实Pending以有效bundle→Rejected evidence-attempt-not-unknown且各自原文保持；broken.json坏schema→Unavailable schema-invalid/null坏原文不变，无tmp。③真实Unknown文件ReadOnly，新重载正证→PersistenceFailed persist-failed/null，原bytes/store.Read Valid且值相等，仍为Unknown；恢复Normal重试→Applied unknown-resolved-confirmed/唯一Confirmed/回读一致，只attempts.json无lock/tmp。
- 本轮Release重建完整Rules667（665+2新增）与Game244（241+3新增），全部实际通过，共911项，零警告零错误。夹具草稿移除测试类末尾多余逗号后编译通过，最终全部通过。
- 限制：仍为调用方提供规范化证据包的本地关联与确认，不是独立采集、可信周期或奖励到账证明。新重载只解决真实Unknown，不确认InFlight（须对应Confirm入口），其他入口未改；不自动写旁车归档，若要保存证据须另行调用EvidenceFileStore；无跨账本/证据事务、无自动重试/重发或状态回滚。Confirmed仅本地已写盘核实，不构成Host/RPC授权或领取成功。

## 本轮新增（goal round 206）

- `Game/CyclicStory/CyclicNoteAttemptCoordinator.cs`新增`ResolveUnknownFromEvidenceAndArchive(CyclicNoteRewardClaimEvidence? evidence,CyclicNoteRewardEvidenceFileStore evidenceStore)`，是对round205 Unknown整包解决与round201证据旁车的显式顺序编排，无Rules更改。先ArgumentNullException.ThrowIfNull(evidenceStore)（早于任何状态写入）。
- 第一阶段调用round205重载`ResolveUnknownFromEvidence(evidence)`：同一合作租约读实际账本→纯EvaluateUnknown要求结构有效完整Key与真实Unknown匹配且原Unknown确认门槛全过→ResolveUnknown为Confirmed→共享Persist写回读Applied unknown-resolved-confirmed。若结果非Applied，原样映射到暂存结果枚举（Rejected/Unavailable/PersistenceFailed/PersistenceUnverified）、保留原Reason、Ledger（原态或null）及传入Evidence；不调用旁车Store，不创建归档目录，不把实际InFlight/Pending/终态误用为Unknown。
- 仅第一阶段的Applied后第二阶段调用evidenceStore.Write(evidence)，随后Read检查Valid、非null且规范编码与同一evidence相等。成功返回Archived、原因`cyclic-note-evidence-archived`、已Confirmed实际Ledger与原Evidence。写抛IOException/UnauthorizedAccessException→ConfirmedArchiveFailed/原因`cyclic-note-evidence-archive-failed`；回读未核实→ConfirmedArchiveFailed/原因`cyclic-note-evidence-archive-unverified`。沿用同一结果类型/枚举，ConfirmedArchiveFailed在本题也表示Unknown解决已持久Confirmed但归档未核实，不回滚、不改Unknown、不自动重试归档、不把失败当未解决。
- 两阶段没有共享租约或跨文件事务；只有实际Confirmed后才会尝试归档，镜像round204 InFlight路径但不把两者混为同一入口。重复调用同证据时，因实际条目已Confirmed→纯EvaluateUnknown not-unknown→映射Rejected，绝不重写旁车或重建已删除的归档；如需部分失败恢复，先修正旁车权限/状态后直接对同一显式证据Store写入，不需要也不得重发领取。
- 新`CyclicNoteUnknownEvidenceArchiveTests`3项真实临时目录Game测试（Game244→247）：①真实Unknown+正证据→Archived/原因archived/Ledger唯一id7原Key Confirmed/同Evidence；新协调器Inspect确认done，旁车Valid且规范编码同证据；同证据重复→Rejected evidence-attempt-not-unknown、终态与旁车原bytes不变；删除旁车后再调仍Rejected且不重建文件；只attempts.json无lock/tmp。②null store先抛ArgumentNull且真实Unknown/原bytes不变；bundle null/AttemptId0→Rejected bundle-invalid，错period→key-mismatch，独立false→evidence-not-independent，After未领→claimed-state-unconfirmed，各保留实际Unknown且目标归档父目录未创建；外部租约占→Unavailable lock-busy/null Ledger/同Evidence，原文不变且无归档目录，释放后仍Unknown；另inflight.json真实InFlight有效bundle→Rejected evidence-attempt-not-unknown保持InFlight原bytes且不建归档；目录仅attempts/inflight。③attempts ReadOnly→第一阶段PersistenceFailed persist-failed/null，不创建旁车目录且Unknown原bytes保持；再预写不同旧证据包并把旁车ReadOnly，真实调用Unknown解决先持久Confirmed，归档替换失败→ConfirmedArchiveFailed/archive-failed、Ledger已Confirmed且store.Read一致、旁车旧包原文/值保持；恢复Normal直接evidenceStore.Write(new evidence)成功，账本仍Confirmed，仅attempts.json与archive/bundle.json无lock/tmp。
- 本轮无Rules改动；Release重建Game生产与测试并完整跑Game247（244+3）全过，Rules完整重跑667全过，共914项，零警告零错误。
- 限制：仅显式顺序调用的本地Unknown解决+规范化旁车归档，非原子事务、不统一跨文件租约、无回滚/自动重试/幂等归档历史；ConfirmedArchiveFailed需调用方识别部分状态并恢复归档，不得重试已确认领取。仍由调用方提供证据包，不验证独立真实来源/可信周期/排他归因/奖励到账；归档非防篡改或第三方审计。无真实发送过、Host/RPC/实机验证，不是可领取或动作授权。

## 本轮新增（goal round 207）

- `Rules/CyclicStory/CyclicNoteRewardClaimEvidenceRules.cs`新增纯静态`EvaluateConfirmed(ledger,evidence)`返回现有Assessment；原Evaluate/EvaluateUnknown语义未改，纯规则反射测试更新为Evaluate/EvaluateConfirmed/EvaluateUnknown三个公开声明静态方法。用途仅归档恢复核对，不表示重新确认或增加原确认路径。
- EvaluateConfirmed顺序：无效账本→evidence-attempt-state-invalid；Codec结构有效→否则bundle-invalid；按AttemptId实际找→not-found；完整Key（Batch/原不透明Period/Task）相等→否则key-mismatch；真实Phase必须Confirmed→否则`cyclic-note-evidence-attempt-not-confirmed`。通过后仅在内存用with/SetItem把该索引副本条目的Phase改InFlight，调用原CyclicNoteRewardConfirmationRules.Evaluate(projected,id,evidence.Before,evidence.After,independence,attribution)检查同样正证门槛与原因并返回；真实ledger完全不变、不写不重新Settle。通用Evaluate对Confirmed仍返回not-awaiting-confirmation，只有本恢复规则可检查已确认关联。
- `Game/CyclicStory/CyclicNoteAttemptCoordinator.cs`新增`ArchiveConfirmedEvidence(evidence,evidenceStore)`：先ThrowIfNull store；同一合作租约TryAcquire→ReadState实际账本（坏/占用→Unavailable原因/null Ledger/同Evidence）→EvaluateConfirmed(current,evidence)。未Confirmed→Rejected原原因+实际未变current+同Evidence，不调用旁车Store、不建目录。仅Confirmed才evidenceStore.Write(evidence)+Read核实Valid、非null、规范编码相同；成功Archived/`cyclic-note-evidence-archived`/实际已Confirmed current/同Evidence。
- 新方法不调用Confirm/Settle/Persist、不修改尝试账本任何字节或阶段；它明示仅负责归档恢复。读写旁车时仍持有尝试合作租约，但旁车有自己的可选锁且Write不自动锁，两者不构成跨文件事务。旁车IO/权限→ConfirmedArchiveFailed/`cyclic-note-evidence-archive-failed`/已确认Ledger/同Evidence；回读不Valid或不等→同状态原因`cyclic-note-evidence-archive-unverified`；旧旁车保持或部分状态按真实结果，账本始终已确认不撤销。成功可能覆盖先前旧证据包；对同一合格证据重复调用会再写同字节并Archived，无一次性token或历史保留。
- 新`CyclicNoteRewardConfirmedEvidenceAssociationTests`2项（Rules667→669）：①真实Confirmed账本+正证→Confirmed/evidence-observed且entries值/阶段保持，原通用Evaluate仍拒not-awaiting；InFlight、Unknown、Pending、BusinessRejected、Abandoned全not-confirmed；null/default ledger invalid、evidence null bundle-invalid、AttemptId8/Empty not-found、错周期或Batch100（结构随键）key-mismatch。②Confirmed正证下独立false、排他false、Before非权威、After未排除其他写、After未完成、After未领、After作baseline分别沿原confirmation原因拒；AttemptId0 bundle-invalid；Before或After仅SessionAndGuardAllows=false仍Confirmed；实际Confirmed条目/阶段全程不变。
- 新`CyclicNoteConfirmedEvidenceArchiveRepairTests`3项真实临时目录Game测试（Game247→250）：①真实InFlight→预写旧证据旁车→只读旁车使ConfirmAndArchive实际部分成功ConfirmedArchiveFailed、账本已Confirmed旧旁车保留；恢复属性后ArchiveConfirmedEvidence(新evidence)→Archived/证据读回同新包/实际账本原bytes完全不变；再调仍Archived同字节/终态账本保持，只attempts.json与archive/bundle.json无lock/tmp。②真实InFlight调修复→Rejected evidence-attempt-not-confirmed、同InFlight原文且不建归档目录；随后实际确认后传独立false、After未领、错period、AttemptId8→Rejected对应原因/当前done/同Evidence且不建归档；真实外租约占→Unavailable lock-busy/null Ledger/同Evidence且不创建归档；missing→Rejected evidence-attempt-not-found/Empty不建文件；broken坏schema→Unavailable schema-invalid/null Ledger/同Evidence坏原文不变；账本原bytes保持。③真实Confirmed（Seed phase2经新重载持久）预写不同旧旁车并设ReadOnly，ArchiveConfirmedEvidence正包→ConfirmedArchiveFailed archive-failed/实际Ledger已Confirmed/store.Read一致，旧旁车原文及账本原bytes保持；恢复Normal再调→Archived，旁车规范值换成新证据，账本仍Confirmed原bytes不动，仅尝试文件与归档文件无lock/tmp。
- 本轮Release重建完整Rules669（667+2）与Game250（247+3），全部实际通过，共919项，零警告零错误。
- 限制：仅本地归档修复，不重新评估外部权威、不证明当初确认使用了同一证据；任何满足同确认条目门槛的绑定证据包都可覆盖旁车，因此不是不可篡改原始审计。尝试账本已经Confirmed且不回滚、不再发请求/重领；归档失败仅影响旁车副本，应修复权限后重试本方法，不可重发领取。无自动选择证据包/自动恢复、无历史多版本、无跨文件原子或备份保留；仍无真实Host/RPC/响应/授权。

## 本轮新增（goal round 208）

- `Rules/CyclicStory/CyclicNoteRewardClaimEvidenceCodec.IsStructurallyValid`由internal改为public，供Game策略复用，不改变其结构验证条件/错误原因；Codec公开静态方法现为Serialize/TryDeserialize/IsStructurallyValid三个，EvidenceRules仍Evaluate/EvaluateConfirmed/EvaluateUnknown三个。两处反射测试同步为真实数量与名称并通过。
- 新`Game/CyclicStory/CyclicNoteRewardEvidenceArchivePolicy.cs`：`CyclicNoteRewardEvidenceArchiveDisposition`值WriteVacant/AlreadyExact/OverwriteWithConsent/PreserveInvalidExisting/RejectDifferentExisting/RejectInvalidProposed；不可变决策(Allowed,NeedsWrite,Disposition,Reason)及纯`Evaluate(proposed,existing,allowOverwriteExistingDifferentEvidence=false)`。只比较本地结构与规范字节，不验证真实性不执行IO。
- 策略顺序：proposed非结构有效→Allowed=false/NeedsWrite=false/RejectInvalidProposed/`cyclic-note-evidence-archive-proposed-invalid`；existing为null→ArgumentNullException；existing.Status=Missing→允许写、NeedsWrite=true、WriteVacant/`cyclic-note-evidence-archive-target-vacant`；existing无效（Invalid或Evidence null）→永不写，PreserveInvalidExisting/`cyclic-note-evidence-archive-invalid-existing-preserved`，即使显式同意也不覆盖损坏审计副本；existing有效且规范编码与proposed相同→Allowed=true、NeedsWrite=false、AlreadyExact/`cyclic-note-evidence-archive-already-exact`；有效但不同→默认RejectDifferentExisting/`cyclic-note-evidence-archive-different-existing`，只有显式allowOverwriteExistingDifferentEvidence=true才Allowed/NeedsWrite=true、OverwriteWithConsent/`cyclic-note-evidence-archive-overwrite-consented`。
- `ArchiveConfirmedEvidence`增可选参数`bool allowOverwriteExistingDifferentEvidence=false`（原3参数调用仍编译，默认更保守）。在EvaluateConfirmed通过后先Read现有旁车并调用纯策略：策略不允许→返回ConfirmedArchiveFailed+策略原因（different-existing或invalid-existing-preserved），保留实际Confirmed Ledger/同proposed Evidence且不Write；NeedsWrite=false且AlreadyExact→直接Archived/evidence-archived且不写（因此只读目标已完全相同时仍成功不改字节）；允许写才进入原Write+Read核实成功Archived或IO/Read失败ConfirmedArchiveFailed。空位首次归档和不符门槛拒绝路径不变，不修改账本。
- 本轮只收紧ArchiveConfirmedEvidence修复入口；round204/206确认后归档和Unknown解决后归档原行为仍显式写入/覆盖（其归档前默认旁车为调用方选择路径），未额外套用本策略，文档不可混称所有归档方法都默认防覆盖。
- 更新`CyclicNoteConfirmedEvidenceArchiveRepairTests`中两处有意用新合格证据替换旧不同旁车的修复步骤显式传allowOverwriteExistingDifferentEvidence:true；第二次相同证据仍默认Archived no-op；其它拒绝/失败测试未改。新`CyclicNoteEvidenceArchivePolicyTests`2项Game测试（250→252）：①纯策略逐项验证Missing/AlreadyExact/Invalid即使consent仍拒/不同默认拒/不同consent允许、坏proposed三例、existing null ArgNull、反射仅一公开声明静态方法。②真实已Confirmed账本和真实旁车：首次空位归档成功；设置旁车ReadOnly后同证据默认修复→Archived no-op不改bytes（证明未尝试写）；ReadOnly下不同但合格证据默认→ConfirmedArchiveFailed/different-existing，同旧包与真实Confirmed账本原bytes保持；恢复属性并显式同意→Archived覆盖为新包；另真实已有非JSON损坏旁车即使consent=true→ConfirmedArchiveFailed/invalid-existing-preserved且损坏原文未动，账本仍Confirmed，无lock/tmp。
- 本轮最终Release重建Rules669与Game252全部完整通过（Rules反射修正后重跑；Game原有2测试已更新，新增2测试），共921项，零警告零错误。一次Rules工具测试进程卡住已取消，新进程完整实际通过。
- 限制：仅纯本地覆盖保护，不改确认/解决/归档两阶段非原子语义，不是防篡改审计或历史版本系统。同证据幂等仅规范内容相等；显式同意可覆盖旧有效包且不保留旧版，损坏包永不覆盖须由调用方显式另存/人工处置才能重新归档；策略不验证proposed是否法律/来源真实，仍需原规则和审计程序。无Host/RPC/到账/授权。

## 本轮新增（goal round 209）

- 把round208的归档覆盖保护推广到其余两条有序归档编排入口：`ConfirmInFlightFromEvidenceAndArchive`（InFlight→Confirmed再归档）与`ResolveUnknownFromEvidenceAndArchive`（Unknown→Confirmed再归档）均新增可选`bool allowOverwriteExistingDifferentEvidence = false`，原两参数源级调用仍可编译但默认不再覆盖已有不同有效旁车或损坏旁车。
- 抽取私有共享尾部`PersistPolicyGuardedArchive(evidence,evidenceStore,ledger,allowOverwriteExistingDifferentEvidence)`：对传入已持久终态账本+传入证据读当前旁车→`CyclicNoteRewardEvidenceArchivePolicy.Evaluate`。拒绝→ConfirmedArchiveFailed+策略原因（different-existing或invalid-existing-preserved），返回终态账本和同evidence引用且不写，旧旁车bytes不变；Allowed但NeedsWrite=false→Archived/evidence-archived且不写；允许写→原Write+Read规范值核实，IO/权限异常仍archive-failed，回读缺失/不等仍archive-unverified，成功Archived。`ArchiveConfirmedEvidence`也改调同一私有尾部，round208行为/状态码不变；三条归档编排入口现共用策略。Rules不变。
- 必须区分低层`CyclicNoteRewardEvidenceFileStore.Write`仍是显式无条件写存储原语，不自行检查策略；只有协调器三个归档入口保护。策略在真实账本状态写入已完成后执行，没有跨文件原子性也不回滚Confirmed。有序入口若因策略拒写，返回ConfirmedArchiveFailed但实际账本已Confirmed；同方法重试先被证据阶段规则拒绝（confirm路径`cyclic-note-evidence-attempt-not-awaiting-confirmation`、unknown路径`cyclic-note-evidence-attempt-not-unknown`）不会自动覆盖。后续只能按实际账本用`ArchiveConfirmedEvidence`：有效不同包可显式同意后归档；损坏包仍须操作者先人工另存/移走损坏文件再让修复读到空位，绝不能静默覆盖。
- 更新既有真实目录回归：`CyclicNoteEvidenceArchiveTests`与`CyclicNoteUnknownEvidenceArchiveTests`中先放有效不同旧包再只为验证只读写失败的调用显式传true，以仍到达Write权限失败分支（archive-failed）；恢复属性后不再用低层store.Write模拟恢复，而调用`ArchiveConfirmedEvidence(evidence, evidenceStore, allowOverwriteExistingDifferentEvidence: true)`并断言Archived，保留原归档修复真实路径覆盖。其余拒绝/重试断言保留。
- 新`CyclicNoteArchivePolicyWorkflowTests`2项Game工作流测试（重复循环覆盖confirm/unknown两入口及多分支）：①默认保护4组合（入口×已有有效不同旧包/损坏非JSON旧包）：返回ConfirmedArchiveFailed与对应different-existing/invalid-existing-preserved，结果和实际store账本均为真实Confirmed，旧包原bytes保持不变；随后即使传true重试也被阶段拒绝（not-awaiting-confirmation/not-unknown），账本与旧包均不变，只存在账本与旁车文件，无lock。②显式true面对有效不同旧包→Archived并实际写入新包，账本Confirmed持久；另将相同证据旁车设ReadOnly后以默认调用两入口→Archived no-op，原bytes与Confirmed账本正确证明未写。
- 本轮Release重建Game零警告零错误；完整Rules669全部通过（未改Rules，回归重跑）+完整Game254全部通过（252→254，两新Fact），合计923，无失败跳过。
- 限制：三条入口仍仅纯本地内容保护，Read→Evaluate→Write非跨文件原子/非保留文件描述符锁定，无法阻止外部并发写者；不是防篡改审计、历史版本或真实性验证。终端有序入口失败后的恢复依赖已确认账本与显式同意的修复入口/人工处置损坏文件，不可通过重复原领取动作自动重试。无Host/RPC、真实账号、发送重发授权或奖励到账声明。

## 本轮新增（goal round 210）

- 加固round208/209归档保护的真实并发协调边界：证据旁车store已有可选`TryAcquireExclusiveLease`此前只被存储自身测试使用，三个归档编排入口均未持有。现在共享尾部`PersistPolicyGuardedArchive`在任何策略Read前通过`using var evidenceLease = evidenceStore.TryAcquireExclusiveLease(out var evidenceLeaseError)`取得同一旁车的可选独占兄弟锁，并持有至策略读取/判断、可选写入、回读核实全部完成再释放；AlreadyExact不写也需先取得租约，策略拒绝同样在租约内，避免与协作写入者交叉。TryAcquire不等待。
- 租约忙（`cyclic-note-evidence-file-lock-busy`）或不可用（`cyclic-note-evidence-file-lock-unavailable`）时共享尾部在策略/写入之前返回ConfirmedArchiveFailed+该原因，保留传入终态账本/证据且不写旁车。有序确认/Unknown解决入口的确认或解决账本已先持久，故锁忙仍是ConfirmedArchiveFailed且实际账本Confirmed不回退；调用方/操作者释放旁车租约后可用ArchiveConfirmedEvidence按真实已确认账本归档（空位→Archived）。ArchiveConfirmedEvidence遇到租约忙也返回ConfirmedArchiveFailed/lock-busy（而非Unavailable），它是只读账本检查后的旁车持久化结果，账本/旧旁车不动。
- 低层store.Read/Write仍不自动加锁，直接调用store者不参与协作，仍可有外部写者；锁只覆盖归档协调器的Check/Write序列，账本兄弟锁和证据兄弟锁并非跨文件事务，均非阻塞式并发保护（失败可重试/恢复），不提供强制访问控制或防篡改历史。
- `CyclicNoteArchivePolicyWorkflowTests`新增1项真实目录Fact（Game由254增至255：Round209两Fact加本轮1，现总255），循环confirm与unknown两入口：先由测试真实持有旁车独占租约→调用有序归档返回ConfirmedArchiveFailed/lock-busy、证据旁车仍不存在、结果和store账本已Confirmed且相同；释放租约后ArchiveConfirmedEvidence(evidence,archive)成功Archived并读回规范证据，无遗留lock/tmp；再对已手动确认但未归档的实际账本持租约调用ArchiveConfirmedEvidence→ConfirmedArchiveFailed/lock-busy、账本原bytes和空位旁车不变；释放后默认ArchiveConfirmedEvidence→Archived且账本bytes不变。未改既有测试断言。
- 本轮Release重建Game零警告零错误；完整Rules669（未改Rules，回归重跑）+完整Game255全部通过，合计924，无失败跳过。
- 限制：可选协作文件租约依赖所有写入方自觉参与，直写store或不加锁外部工具仍可能绕过；操作中途崩溃后依赖操作系统释放文件句柄但无租约恢复协议，需要调用方重新观察真实账本/旁车；仍不触Host/RPC、不重发、不授权、不到账、不验证真实来源，不是生产审计锁。

## 本轮新增（goal round 211）

- 两条有序归档入口在账本转换前前置证据租约：null store检查后先调用只读`ReviewRewardClaimEvidence(evidence)`；仅当复核Confirmed且`Directory.Exists(Path.GetDirectoryName(evidenceStore.FullPath))`时先`TryAcquireExclusiveLease`。若租约忙或不可用，返回Unavailable+`cyclic-note-evidence-file-lock-busy`/`cyclic-note-evidence-file-lock-unavailable`、Ledger=null、原样evidence，实际文件账本保持InFlight或Unknown，旁车无写入；这是锁占用时不先确认/解决的部分状态消除。调用方释放租约后可直接重试同一有序入口。
- 持有前置租约时，实际ConfirmInFlightFromEvidence/ResolveUnknownFromEvidence照旧自行取得账本协作锁并持久转换，归档共享尾部`PersistPolicyGuardedArchive`新增私有`evidenceLeaseHeld`参数为true则复用外层租约不再二次加锁，直到方法返回using释放。任一步Rejected/Unavailable/PersistenceFailed均不会调用归档写入，外层using立即释放已取租约。
- 为避免破坏“账本只读导致PersistenceFailed时不创建旁车目录/文件”，仅当旁车父目录已经存在才前置取证据租约；若目录不存在仍先转换账本、成功后再由尾部取租约（若此时锁异常，遵循round210：返回ConfirmedArchiveFailed但已Confirmed不回退）。目录存在性预检与随后取得不是原子动作，外部并发创建/删除目录存在竞态；此优化只针对已预存在目录的协作调用者。
- `ArchiveConfirmedEvidence`保持原流程：账本协作锁→只读验证实际Confirmed与证据门槛→策略尾部尝试证据租约；忙/不可用仍返回ConfirmedArchiveFailed+lock-busy/unavailable，不回滚也不写旁车，释放后可用同入口恢复空位。低层store直接读写仍不参与租约。
- 更新`CyclicNoteArchivePolicyWorkflowTests`原新增Fact（测试总数不变）名及断言：持旁车租约调用有序入口→Unavailable/lock-busy、Ledger为null、实际账本仍InFlight或Unknown、旁车不存在且无tmp；释放后同一有序入口→Archived写入新包且账本Confirmed。已手动确认后持租约占位调用ArchiveConfirmedEvidence仍未变：ConfirmedArchiveFailed/lock-busy、账本bytes不变、无旁车；释放后Archive成功。为保留无目录副作用还修复了首轮实现误建空目录导致3个既有断言失败：限制前置租约只在目录已存在时取后全部通过。
- 本轮最终Release重建零警告零错误；完整Rules669+Game255=924全部通过，无失败跳过（Game测试数不变，Rules未改回归重跑）。
- 限制：仅本机可选协作租约前置，不保证外部直接写者/删目录者合作，目录预检与取得间有TOCTOU；账本与旁车仍是两个文件，后续策略拒绝、IO失败、回读失败发生在账本已持久之后仍不回滚；无真实Host/RPC、重发、授权或到账。

## 本轮新增（goal round 212）

- `CyclicNoteRewardEvidenceFileStore.cs`新增枚举`CyclicNoteRewardEvidenceQuarantineStatus`（Quarantined/SourceNotInvalid/DestinationOccupied/Unavailable/Failed）与结果record`CyclicNoteRewardEvidenceQuarantineResult(Status,Reason)`，以及显式维护方法`QuarantineInvalid(string destinationPath)`：不是自动恢复，不清空证据，不改账本，不接受空白或与源相同的目标路径（ArgumentException）。
- 方法先取得证据store的可选协作独占租约，再在store锁内Read当前旁车：仅Status=Invalid且不是`cyclic-note-evidence-file-read-failed`（即文件内容解析失败等已确认的损坏）才可移动；Missing/Valid/不可读源均SourceNotInvalid/`cyclic-note-evidence-quarantine-source-not-invalid`且不动文件。目标文件或目录已存在→DestinationOccupied/`...-destination-occupied`，不覆盖不删除目标，损坏源保持原位。租约忙/不可用→Unavailable及原租约错误（`cyclic-note-evidence-file-lock-busy`等）。
- 仅当源已确认损坏且目标空缺才在锁内创建目标父目录并`File.Move(source,destination,overwrite:false)`原样移动损坏字节（同盘原子重命名；跨卷/权限/IO失败catch为Failed/`cyclic-note-evidence-quarantine-failed`，源仍未修改；异盘不同文件系统由File.Move语义决定可能失败，不保证跨卷）。成功Quarantined/`cyclic-note-evidence-quarantined`，原路径空缺、隔离副本bytes保持，租约释放后原路径可被ArchiveConfirmedEvidence归档新合格包。目的地需由操作者显式选择，仅移动损坏副本不推断来源或真实性。
- 新增于`CyclicNoteArchivePolicyWorkflowTests`的1项Game真实目录Fact（Game 255→256）：先真实Confirmed账本且旁车写坏→持store租约时QuarantineInvalid→Unavailable/lock-busy源不动；目标已存在哨兵文件→DestinationOccupied双方bytes不变；空路径和同路径抛ArgumentException；释放锁后隔离→Quarantined、损坏源原bytes迁至新路径、原路径缺失、账本bytes不变、无遗留lock；随后默认ArchiveConfirmedEvidence→Archived写入合格证据，隔离副本/账本仍不变；对有效旁车及缺失路径调用→SourceNotInvalid且有效包/空缺保持，无tmp。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game256=925通过，无失败跳过。
- 限制：这是操作者显式维护原语，不自动在归档失败时调用，不删除损坏文件只是搬到调用者指定目的地；仍仅本地可选协作锁，直接写者可绕过；File.Move不提供跨文件系统保证，Failed结果仍是原状而未验证回滚；不授权/不验证真实性/不触Host或RPC。

## 本轮新增（goal round 213）

- `Game/CyclicStory/CyclicStoryAttemptCoordinator.cs`新增`MarkInFlightIfStillEligible(long attemptId,CyclicStoryOrderPolicy? policy,CyclicStoryOrderReadModel? model,string? periodKey)`。与note对应的守卫方法：一个`_store.TryAcquireExclusiveLease`内读取实际账本；缺失/无效账本Unavailable；先调用纯`CyclicStoryAttemptRules.MarkInFlight(current,attemptId)`仅作内存校验（无效id/不存在/非Pending得Rejected、当前账本返回）；不写文件。
- 校验Pending条目的Key后，先`CyclicStoryOrderCandidateRules.Evaluate(policy,model)`：无候选→Rejected+原纯原因（含默认关闭、模型不可用等）；候选非空但本条OrderIdx不在其中→Rejected/`cyclic-story-attempt-target-not-current-candidate`。再要求model非null且BatchId==条目Key.BatchId、periodKey逐序等于条目Key.PeriodKey，否则Rejected/`cyclic-story-attempt-key-not-current`。候选选择与key皆基于调用方给定的调用时模型/不透明周期，绝不使用本机时钟生成或验证真实周期。
- 投影`projected=current with Entries=Remove(本条entry)`后调用纯`CyclicStoryOrderAdmissionRules.Evaluate(policy,model,projected,periodKey)`，使守卫能验证这条待执行意图在新计划下仍被准入，又不因它自己仍是唯一Pending而被“未解决尝试”自阻断；其他未决/重复已记录目标仍由原准入规则拒绝。准入失败Rejected+原原因并返回原current。全部通过才`Persist(current,change)`写InFlight原子替换+回读，成功Applied；重复调用/已脱Pending→Rejected/cyclic-story-attempt-not-pending且bytes不变。
- 新增`CyclicStoryGuardedInFlightTests`2项Game真实临时目录Fact：①答应准入的Pending(7,order0,batch99,period原样)→合法新计划/原period→Applied InFlight、账本真实读回，二次同调用Rejected not-pending且文件bytes不变、无lock/tmp；②7种拒绝：默认关policy、模型活动不存在、错period、错batch、目标未被当前候选包含、null model、不存在id；均Rejected、结果与原Pending账本同值、实际文件仍Pending原bytes。断言含自有key/target/not-found原因。
- 原`Reserve/MarkInFlight/SettleInFlight/ResolveUnknown`未变，仍是显式低层原语；新方法只是调用方显式触发的额外资格门，不自动发请求、不证明服务端已派发/确认/到账，也不改变AdmitAndReserveFirst。未改Rules。
- 最终Release重建Game零警告零错误；完整Rules669（回归重跑）+Game258（256→258）=927通过，无失败跳过。
- 限制：资格输入仍是调用方提供模型/周期，不独立证明服务器权威/新鲜度；投影校验后到持久化期间均在同一账本协作锁，外部直接写者仍可绕过可选锁。成功只记录InFlight本地意图，无Host/RPC/真实发送回执或奖励；没有引入持久证据归档。

## 本轮新增（goal round 214）

- `CyclicStoryAttemptCoordinator.cs`抽取私有静态`InFlightEligibilityGate(current,attemptId,policy,model,periodKey)`返回(Eligible,Reason)：复用CyclicStoryAttemptRules.MarkInFlight作内存状态门槛，再复选候选/目标/原Batch与原Period/把本条Pending投影移出后的CyclicStoryOrderAdmissionRules准入。不IO不持久不验证服务端真实性。`MarkInFlightIfStillEligible`改调该共享门后仅在Eligible时Persist；行为/状态码/原因保持round213，已通过原两项与回归。
- 新增公开记录`CyclicStoryInFlightEligibilityReview(bool Eligible,string Reason,CyclicStoryAttemptLedger? Ledger)`与`ReviewInFlightEligibility(long attemptId,CyclicStoryOrderPolicy? policy,CyclicStoryOrderReadModel? model,string? periodKey)`：在与Mark相同的可选账本独占协作租约内读实际文件；租约忙/不可用返回Eligible=false/null Ledger/租约原因；账本缺失或无效同样false/null Ledger。读到有效账本即返回同一门槛结论和实际Ledger快照（即使false有账本），不触发任何Save/Write/transition，也不取其他锁。
- `CyclicStoryGuardedInFlightTests`新增1项Game真实临时目录Fact（Game258→259）：Pending(7)时Review合格→true/`cyclic-story-attempt-inflight`/同实际Pending/账本文件bytes不变；policy默认关→false/同Pending/bytes不变；测试真实持store租约时Review→false/`cyclic-story-attempt-file-lock-busy`/Ledger null，释放后照常Mark Applied→Review再查→false/`cyclic-story-attempt-not-pending`/同InFlight。原Mark两测试与已有story协调回归均通过。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game259=928全部通过，无失败跳过。
- 限制：Review只是同一纯本地资格门的只读视图，不是授权、可用库存或服务端在期证明；模型/周期仍调用方提供，锁为可选协作，外部直接写者仍能绕过。未新增Host/RPC/发送/回执/奖励确认。

## 本轮新增（goal round 215）

- 新`Game/CyclicStory/CyclicStoryRewardClaimArgumentResult.cs`：`CyclicStoryRewardClaimArgumentStatus`（Ready/Rejected/Unavailable），记录`CyclicStoryRewardClaimArgument(long BatchId,long OrderIdx)`（仅文档已确认的recvOrderRwd参数，无其他字段），以及结果`(Status,Reason,Argument,Ledger)`。
- `CyclicStoryAttemptCoordinator`新增只读`PrepareRewardClaimArgument(long attemptId)`：取可选账本独占协作租约；忙/不可用→Unavailable+原租约原因、Argument/Ledger null；账本缺失/无效→Unavailable+原错误、null。有效账本时attemptId<=0→Rejected/`cyclic-story-attempt-id-invalid`并附账本；找不到→Rejected/`cyclic-story-attempt-not-found`；不是实际InFlight（Pending、Confirmed、BusinessRejected、Unknown）→Rejected/`cyclic-story-attempt-not-inflight`并附实际账本；实际InFlight→Ready/`cyclic-story-reward-claim-argument-ready`，Argument由该条目真实Key的BatchId与OrderIdx构造，Ledger为原实际快照。
- 方法仅本地读取并在返回记录中投影两个整型字段，不写账本/旁车，不签名、不组装出站命令、不调用enter/recvOrderRwd、不结算、不验证当前活动期/库存/奖励额度/服务器真实性。Ready只表示有本地InFlight意图及对应文档参数视图，不是发送或到账授权。
- `CyclicStoryGuardedInFlightTests`新增2项Game真实临时目录Fact（Game259→261）：①Admit→MarkInFlight后Prepare→Ready、BatchId99/OrderIdx0、Ledger等于实际InFlight、原账本bytes不变、只一个attempts文件且无lock/tmp；②Pending→not-inflight附Pending；不存在99→not-found；0→id-invalid；持真实store租约→Unavailable/lock-busy/null Ledger；释放后MarkInFlight→Ready；显式Settle Confirmed终态后再Prepare→not-inflight/null Argument/同终态账本/bytes不变。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game261=930通过，无失败跳过。
- 限制：只本地惰性字段视图，不是实际RPC参数已发送/被服务器接受或授权；不证明key真实/活动仍权威/资源足够；可选协作锁不阻止直接写者。无Host/RPC/回执/到账确认。

## 本轮新增（goal round 216）

- `CyclicStoryAttemptCoordinator`为奖励参数增加4参数新鲜资格重载`PrepareRewardClaimArgument(long attemptId,CyclicStoryOrderPolicy? policy,CyclicStoryOrderReadModel? model,string? periodKey)`，原无资格单参数惰性视图保持Round215行为。重载同样在可选账本独占协作租约内只读实际账本，锁忙/坏账Unavailable/null参数与账本。
- 重载按顺序校验：id正、真实条目存在、实际Phase=InFlight（Pending或终态→Rejected/not-inflight）；再以私有`InFlightContinuationGate`复用`CyclicStoryOrderCandidateRules.Evaluate`要求候选非空且含该条目OrderIdx（否则候选纯原因或`cyclic-story-attempt-target-not-current-candidate`），model.BatchId==entry.Key.BatchId且period逐字符Ordinal等于原PeriodKey（否则`cyclic-story-attempt-key-not-current`），最后将实际同一条目从current投影移除后调用`CyclicStoryOrderAdmissionRules.Evaluate`，其他未决/冲突规则仍生效。全部通过才Ready/cyclic-story-reward-claim-argument-ready并返回相同文档BatchId/OrderIdx和实际账本快照。
- 新重载只读不变量：不加写、不签名不组包不发送不结算；拒绝仍返回实际账本供审查，Argument null；租约忙Unavailable Ledger null。无新Rules文件/未改纯规则。前轮Review仅验证Pending→InFlight门槛，本重载则针对实际InFlight参数的新鲜条件。
- `CyclicStoryGuardedInFlightTests`新增1项Game真实目录Fact（Game261→262）：Pending用重载→Rejected/not-inflight原bytes不变；真实MarkInFlight后重载→Ready/Batch99/OrderIdx0/同实际账本且bytes不变；原单参数仍Ready；默认关策略→Rejected、目标被新候选剔除→target-not-current-candidate、错Period/错Batch→key-not-current、不存在id/非法id各对应原因；真实持store租约→Unavailable/lock-busy/null参数/Ledger；所有路径后文件bytes保持且只有attempts.json。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game262=931通过，无失败跳过。
- 限制：只是把调用方给定资格模型用于本地无副作用参数视图，仍非服务端库存/在期/奖励权威或发送授权；可选协作锁不阻止直接写者；无Host/RPC/真实签名或到账。

## 本轮新增（goal round 217）

- `CyclicStoryAttemptCoordinator.cs`新增公开记录`CyclicStoryInFlightContinuationReview(bool Eligible,string Reason,CyclicStoryAttemptLedger? Ledger)`与只读`ReviewInFlightContinuation(long attemptId,CyclicStoryOrderPolicy? policy,CyclicStoryOrderReadModel? model,string? periodKey)`。可选账本独占协作租约忙/不可用或账本缺失无效→Eligible=false+原原因+Ledger null；有效账本→共享私有`EvaluateInFlightContinuation`返回判定及实际账本快照（即使不合格）。不写文件不结算不取其他锁。
- 抽取的纯判定依次：attemptId>0否则id-invalid；真实条目存在否则not-found；实际Phase必须InFlight否则not-inflight；复用InFlightContinuationGate（候选非空且含该目标，模型BatchId与原Key.BatchId相等、periodKey与Key.PeriodKey逐序Ordinal相等，移除本条后CyclicStoryOrderAdmissionRules通过）→Eligible=true/`cyclic-story-attempt-inflight-fresh`，否则false/原原因。四参数新鲜奖励参数重载改调此判定保持Ready/not-inflight/key等既有行为，原无参数门槛单参数惰性视图与其他方法不变。
- `CyclicStoryGuardedInFlightTests`新增1项Game真实目录Fact（Game262→263）：Pending时Review→Eligible=false/not-inflight/实际Pending/bytes不变；Mark InFlight后→true/inflight-fresh/同实际账本/bytes不变；默认关闭→false/同账本；错period→false/key-not-current/同账本；不存在id→false/not-found/同账本；真实持store租约→false/lock-busy/null Ledger；释放后仍同bytes且仅attempts.json。测试首次误拿转换前bytes作转换后基准失败，已修正在真实Mark成功后重取基准，全部重编译/重跑通过。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game263=932通过，无失败跳过。
- 限制：Review仅只读本地资格判断，不产生参数/签名/发送或改变状态，不证明库存/活动期/服务器权威；调用方模型可为过期或虚假，可选协作锁不阻止直接写者；无Host/RPC/回执或到账。

## 本轮新增（goal round 218）

- 生产代码不变，不新增规则。为`CyclicStoryAttemptCoordinator.ReviewInFlightContinuation`补1项Game真实临时目录边界回归Fact（Game263→264），验证前一Round217只读复核在更多坏输入下不写账本：
- 实际InFlight时错Batch(100与Key99)→Eligible=false/`cyclic-story-attempt-key-not-current`/附实际InFlight；当前候选取O(1),O(2)剔除目标O(0)→false/`cyclic-story-attempt-target-not-current-candidate`/附实际InFlight；model=null→false/附实际InFlight。每步后账本原bytes不变。
- 随后用真实显式SettleInFlight(Confirmed)进入终态，再Review→false/`cyclic-story-attempt-not-inflight`/附真实终态Ledger/终态bytes不变。最后将真实账本文件写为{broken损坏JSON，再Review→false、Ledger null、非空错误原因，损坏文件bytes不变且无遗留lock。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game264=933通过，无失败跳过；docs与测试同步，无新增生产接口或规则。
- 限制沿前一Round：Review只读资格非授权；损坏账本只报告Unavailable式合格=false/无Ledger，不修复不覆盖不猜测旧账本。

## 本轮新增（goal round 219）

- `CyclicStoryRewardClaimArgumentResult.cs`的`CyclicStoryRewardClaimArgument(long BatchId,long OrderIdx)`新增实例方法`ToDocumentedArgumentJson()`：使用System.Text.Json仅投影匿名对象`{ batchId = BatchId, orderIdx = OrderIdx }`，紧凑输出如`{"batchId":99,"orderIdx":0}`。它只格式化已经构造的惰性视图两字段，不添加活动类型/签名/时间/会话/序列号等，不改变BatchId/OrderIdx。
- 方法不获取任何文件或网络句柄，不读写账本、不写文件、不发送、不签名、不入命令队列、不调用任何游戏接口；字符串仅是文档字段的本地规范表示，不是服务器接受或授权凭证。既有Prepare重载的校验/Ready/错误/账本快照契约不变。
- 测试未新增Fact（Game仍264）：①单参数惰性Ready的argument精确等于`{"batchId":99,"orderIdx":0}`；②真实InFlight四参数新鲜Ready的Argument同样精确序列化，继续验证无文件改动。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game264=933通过，无失败跳过。
- 限制：仅序列化文本，不证明协议编码可被真实服务端接受、不提供发送/传输/回执/授权或到账；System.Text.Json输出为本地测试断言格式，未来若接入真实传输需单独协议核对。

## 本轮新增（goal round 220）

- 无生产代码与规则变更；为规范化惰性参数JSON补1项Game真实临时目录Fact（Game264→265）。模型只提供O(1),O(2),O(3)（未给O0），真实AdmitAndReserveFirst成功预留首个候选OrderIdx=1并受保护MarkInFlightIfStillEligible成功。
- 随后4参数新鲜PrepareRewardClaimArgument→Ready，Argument的BatchId=99、OrderIdx=1，ToDocumentedArgumentJson精确输出`{"batchId":99,"orderIdx":1}`；原单参数惰性视图也返回相同参数。两调用前后账本原bytes不变、只存在attempts.json且无lock。该回归证明JSON来自真实账本Key字段而非常量0样例。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game265=934通过，无失败跳过。
- 限制沿用前一Round：只本地惰性参数文本，不验证真实协议额外字段或服务器接受，不签名/入队/发送/结算；无Host/RPC/回执/授权或到账。

## 本轮新增（goal round 221）

- 新`Game/CyclicStory/CyclicStoryRewardClaimArgumentCodec.cs`：纯静态`TryParseDocumentedArgumentJson(string? json,out CyclicStoryRewardClaimArgument? argument,out string? error)`。只接受单一JSON对象、仅batchId与orderIdx两字段、各恰一次且值必须JsonValueKind.Number并可TryGetInt64；batchId>0、orderIdx>=0；允许属性顺序互换，成功后build同一惰性record并error=null。
- 失败稳定原因（argument=null）：空白null/空串→`cyclic-story-argument-json-empty`；语法坏JsonException含尾逗号/注释关闭→`cyclic-story-argument-json-invalid`；非Object→`...-object-required`；batch字段重复或非数值/非整数/≤0→`...-batch-invalid`；order字段重复或非数值/非整数/<0→`...-order-invalid`；未知字段→`...-unexpected-field`；缺任一键→`...-field-missing`。仅本地解析，不反向调用游戏/不改账本/不签名/不入队/不发送/不验证服务器授权。
- 测试在CyclicStoryGuardedInFlightTests新增1 Fact（Game265→266）：合法重排属性`{"orderIdx":1,"batchId":99}`→record(99,1)/error null且序列化回规范`{"batchId":99,"orderIdx":1}`；10种坏输入null/空白/坏JSON/数组/缺order/额外字段/重复batchId/order字符串/batch0/order-1均false/null argument/精确原因。实现首轮对字符串order用TryGetInt64抛InvalidOperationException被测试捕获，已加JsonValueKind.Number检查并重跑全部通过。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game266=935通过，无失败跳过。
- 限制：仅局部惰性参数结构解析，不证明真实服务器字段/范围/额外签名字段或实际协议接受；输出只可用于本地校验/后续待审设计，当前没有调用方会据此发送；无Host/RPC或到账。

## 本轮新增（goal round 222）

- 生产规则/解析代码未变；为`CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson`新增1项Game Fact（Game266→267）边界回归：
- 接受带外围空白及属性间空白的`{ "batchId" : 1 , "orderIdx" : 0 }`→(1,0)/error null；接受两字段均为Int64.MaxValue→(long.MaxValue,long.MaxValue)/error null（仅结构范围，不表示真实BatchId或订单号可能达到该值）。
- 拒绝batchId=-1→batch-invalid；orderIdx=9223372036854775808超Int64→order-invalid；1.0小数batch→batch-invalid；0.5小数order→order-invalid；合法对象后trailing垃圾→invalid；对象尾逗号→invalid；全部false/argument null/精确原因。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game267=936通过，无失败跳过。
- 限制：只验证本地惰性JSON形状与Int64整数边界，不声明服务器会接受最大值/空白/排列，不读写游戏或文件、不签名不发送不授权，无Host/RPC或到账。

## 本轮新增（goal round 223）

- `CyclicStoryRewardClaimArgumentResult.cs`的惰性record不再暴露可带任意值的自动属性：显式构造`(long batchId,long orderIdx)`先用`ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchId)`/`ThrowIfNegative(orderIdx)`校验，再存私有后备字段；公开正/零初始化`BatchId`/`OrderIdx`的init访问器分别用ThrowIfNegativeOrZero/ThrowIfNegative校验value再写后备字段。故正常new边界有效，无意new(0,0)/new(-1,0)/new(1,-1)以及`valid with { BatchId=0 }`/`valid with { OrderIdx=-1 }`都被拒绝，原有效对象不被修改。
- 保持record值相等、ToDocumentedArgumentJson规范输出、Codec.TryParseDocumentedArgumentJson成功构建及所有Prepare重载返回类型/Ready门槛不变。开发中最初试的紧凑构造/自动属性初始化只约束直接构造，with表达式可绕过导致新增断言失败；改用显式init访问器强制校验后重编译通过。Rules无改。
- `CyclicStoryGuardedInFlightTests`新增1 Fact（Game267→268）：new(1,0)值相等、new(long.MaxValue,long.MaxValue)边界可构造；new(0,0)、new(-1,0)、new(1,-1)抛ArgumentOutOfRangeException；valid with非法BatchId或OrderIdx也抛异常且valid保持(1,0)；Codec合法JSON batch7/order2解析出对应值。既有JSON/就绪/拒绝/零写测试全部仍通过。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game268=937通过，无失败跳过。
- 限制：仅本地惰性参数record的值域不变量，不代表服务器允许这些边界值/真实库存或收费；不改变网络/签名/发送/授权/到账缺失。

## 本轮新增（goal round 224）

- `CyclicStoryAttemptCoordinator`新增只读`ReviewDocumentedArgumentJson(long attemptId,string? json)`，返回既有CyclicStoryRewardClaimArgumentResult。在可选账本独占协作租约下读取实际有效账本：id<=0→Rejected/id-invalid附账本；找不到→not-found；非真实InFlight→not-inflight（均Argument null/原实际Ledger）。租约忙/不可用或坏账→Unavailable+原原因+null Argument/Ledger。
- 实际InFlight时调用`CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson`，解析失败→Rejected+原稳定parse原因/null Argument/实际Ledger；解析成功但BatchId或OrderIdx任一不等于真实条目的Key.BatchId/OrderIdx→Rejected/`cyclic-story-reward-claim-argument-mismatch`/null Argument/实际Ledger。两者精确相等→Ready/`cyclic-story-reward-claim-argument-matched`/解析后的惰性Argument/实际Ledger。支持属性重排和外围空白由Codec既定规则决定。所有分支不写账本不签名不入队不发送不改变阶段。
- `CyclicStoryGuardedInFlightTests`新增1项Game真实临时目录Fact（Game268→269）：Pending时合法JSON→not-inflight原bytes不变；真实MarkInFlight后属性重排合法JSON→Ready/matched/(99,0)/实际InFlight且bytes不变；order变1或batch变100→mismatch/null Argument/附实际账本；坏JSON→invalid；额外字段→unexpected-field；不存在id99→not-found；id0→id-invalid；真实持store租约→Unavailable/lock-busy/null Argument与Ledger；结束后bytes仍不变仅attempts.json。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game269=938通过，无失败跳过。
- 限制：仅证明传入字符串符合本地严格两字段结构并匹配实际本地InFlight条目Key，不验证字符串来源/真实性/完整服务端协议或当前活动库存额度；不提供签名发送授权或到账，可选协作锁不防直接写者。

## 本轮新增（goal round 225）

- `CyclicStoryAttemptCoordinator`新增只读5参数重载`ReviewDocumentedArgumentJson(long attemptId,string? json,CyclicStoryOrderPolicy? policy,CyclicStoryOrderReadModel? model,string? periodKey)`，原2参数只验证形状/实际Key的版本不变。重载在同一次可选账本独占协作租约内依次判断：租约忙/坏账Unavailable/null Argument/Ledger；id/缺失/Pending或终态→原Rejected原因/null Argument附实际Ledger；严格Codec解析失败→原parse原因；解析成功但任意字段不等于实际Key→mismatch；最后复用InFlightContinuationGate（默认关闭/候选非空含目标/移除本条后准入通过/模型BatchId与原Opaque Period精确）否则返回其原原因/null Argument/实际Ledger；全过才Ready/`cyclic-story-reward-claim-argument-matched`返回解析Argument/同实际Ledger。
- 全程只读不写账/不签名/不入队/不发送/不结算；不验证JSON来源/签名或服务器权威。结构/Key不匹配优先于新鲜资格检查；parse错误优先于模型拒绝，按上述顺序。
- `CyclicStoryGuardedInFlightTests`新增1项Game真实临时目录Fact（269→270）：Pending合法JSON(99,0)重载→not-inflight；真实MarkInFlight后用valid JSON/On/Green/原Period→Ready/matched/解析值/实际InFlight且bytes不变；错Period→key-not-current/null Argument/附账本；默认关policy→Rejected/nil arg/同账本；模型O1,O2剔除目标→target-not-current-candidate；order改1→mismatch；坏JSON→invalid并附账本；真实持store租约→Unavailable/lock-busy/null Argument与Ledger；全程bytes不变仅attempts.json。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game270=939通过，无失败跳过。
- 限制：仅本地解析结果+实际Key+调用方模型资格组合校验，不证明实际服务端协议/当前在期库存/奖励额度或授权；可选协作锁不防直接写者，无Host/RPC/签名发送/回执/到账。

## 本轮新增（goal round 226）

- 生产代码与解析/规则未改；新增1项Game真实临时目录Fact（Game270→271）锁定5参数`ReviewDocumentedArgumentJson(attemptId,json,policy,model,periodKey)`的验证顺序，避免重构错报：在真实InFlight账本上，故意传默认关闭policy但坏JSON→仍Rejected/`cyclic-story-argument-json-invalid`/null Argument/实际InFlight账本；默认关闭policy但orderIdx=1错值→仍mismatch/null Argument/同实际账本；说明parse与Key匹配先于资格模型检查。
- 该InFlight状态传不存在attemptId99+关闭策略/null模型/错period→优先not-found/null Argument/附实际InFlight；传id0+坏JSON→优先id-invalid/null Argument/附实际InFlight。前后账本bytes不变。最后显式SettleInFlight(Confirmed)得到真实终态，再传合法JSON+On/Green/原Period→Rejected/not-inflight/null Argument/附实际终态Ledger，终态bytes不变。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game271=940通过，无失败跳过。
- 限制：只固定本地验证层级/拒绝原因与实际文件只读结果，不证明服务端协议接受、来源真实性、库存或授权；无Host/RPC/签名发送/到账。

## 本轮新增（goal round 227）

- `CyclicStoryRewardClaimArgumentCodec`新增`public const int MaxDocumentedArgumentJsonLength = 4096`；`TryParseDocumentedArgumentJson`在argument=null后、空白检查/String解析前检查`json is not null && json.Length > Max...`→error=`cyclic-story-argument-json-too-long`并false/argument null。超限输入不进入JsonDocument.Parse；UTF-16 code unit长度计数，null不触发长度失败而走empty。4096及以下沿用Round221/222严格对象/字段/范围规则。仅本地惰性codec资源上限，不修改Prepare/Review/写账/网络。
- `CyclicStoryGuardedInFlightTests`新增1 Fact（Game271→272）：合法紧凑JSON尾部补空格到4096→true、record(1,0)、error null；补到4097→false/null argument/too-long；公开上限常量断言4096。全Game/Rules实跑通过。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game272=941通过，无失败跳过。
- 限制：4096只是调用方给本地纯解析器的资源上限，不是真实服务端协议最大包/签名输入约束；未验证生产报文或真实Host/RPC，不产生授权/发送/到账。

## 本轮新增（goal round 228）

- 生产代码/规则未改；新增1项Game真实临时目录Fact（Game272→273）验证Round227长度门槛经协调器两套只读入口行为：真实Admit→MarkInFlight后，把合法99/0 JSON补空格到超4096一字符，传2参数ReviewDocumentedArgumentJson→Rejected/`cyclic-story-argument-json-too-long`/null Argument/实际InFlight Ledger/bytes不变；传5参数版本带On/Green/原Period→同样too-long/null Argument/实际InFlight/bytes不变（最前parse前门槛先行，无写入）。
- 将测试输入截到恰4096字符（合法JSON+空白）再传5参数新鲜版本→Ready/matched返回(99,0)与实际InFlight，账本bytes仍不变。证明限制在两条只读Review入口同样生效且不改变账本。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game273=942通过，无失败跳过。
- 限制：仍只是本地JSON解析输入上限和只读调用结果，不声明真实协议限制/服务器接受/授权，无Host/RPC/签名发送/回执/到账。

## 本轮新增（goal round 229）

- `CyclicStoryRewardClaimArgumentCodec`新增公开静态`SerializeDocumentedArgumentJson(CyclicStoryRewardClaimArgument argument)`：ArgumentNullException.ThrowIfNull后System.Text.Json序列化匿名{batchId,orderIdx}，输出仍紧凑文档两字段；record的`ToDocumentedArgumentJson()`不再自己序列化而委托该Codec方法。唯一规范实现，避免record直出与parser Codec 的格式漂移。
- 无JSON语法/值域/长度门槛变化；不触文件/网络/签名/命令，不改变Ready门槛或授权含义。测试在既有非零订单Fact补：Codec.Serialize与record.ToDocumentedArgumentJson精确相等且同`{"batchId":99,"orderIdx":1}`，传null抛ArgumentNullException（Game数仍273）。
- 本轮Release重建Game零警告零错误；完整Game273和Rules669分开重跑全通过，合计942。其中一个合并运行命令被工具promoted后挂起无输出，已job_kill确认killed，再用独立新进程分别完整通过；未把卡住作业当通过。
- 限制：纯本地惰性规范序列化，非真实协议签名/发送授权或到账；无Host/RPC。

## 本轮新增（goal round 230）

- 生产代码未改；新增1项Game纯内存Fact（Game273→274）验证惰性参数JSON及有效record更新：解析带空白重排`{ "orderIdx" : 12 , "batchId" : 345 }`→parsed(345,12)/error null；Serialize得到紧凑`{"batchId":345,"orderIdx":12}`；重新解析canonical得Equal记录/errornull且再次ToDocumentedArgumentJson同串（幂等）。
- `parsed with { OrderIdx = 13 }`→有效(345,13)，原(345,12)不改变；独立`new(345,13)`与with结果相等且GetHashCode相同（显式构造+init校验record的值相等保持）；序列化更新后JSON为`{"batchId":345,"orderIdx":13}`。初次编译在parsed可空流分析处报CS8602，补`parsed! with`后零警告重建并通过。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game274=943通过，无失败跳过。
- 限制：仅本地惰性数据结构/序列化幂等与相等性回归，无文件/网络/游戏写入，不证明服务端协议或授权，无Host/RPC/发送/到账。

## 本轮新增（goal round 231）

- `CyclicStoryRewardClaimArgumentCodec`新增公开静态`TryNormalizeDocumentedArgumentJson(string? json,out string? normalized,out string? error)`：先置normalized=null，调用既有TryParseDocumentedArgumentJson（保持4096上限及所有严格规则）；失败直接返回false并由out error传播原稳定parser原因；成功用SerializeDocumentedArgumentJson(argument!)输出规范紧凑JSON并true。不改变现有TryParse/Serialize/ToDocumentedArgumentJson或协调器Ready/Review门槛。
- 仅本地字符串处理，不触文件/账本/网络/签名/命令队列/游戏接口，未引入授权或发送。校验顺序/原因与parser一致。
- `CyclicStoryGuardedInFlightTests`新增1 Fact（Game274→275）：带空白重排JSON→true/normalized=`{"batchId":345,"orderIdx":12}`/error null；规范化结果再次normalize→true且同串；null/坏JSON/数组/额外字段/order=-1/超4096分别false、normalized null、对应empty/invalid/object-required/unexpected-field/order-invalid/too-long原因。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game275=944通过，无失败跳过。
- 限制：只输出本地规范惰性字段字符串，非真实协议签名/编码接受/发送授权；无Host/RPC/回执/到账。

## 本轮新增（goal round 232）

- 生产代码未改；扩展既有TryNormalizeDocumentedArgumentJson的Game Fact（测试总数仍275）：将合法紧凑JSON左侧用ASCII空白补到恰好4096字符→true、normalized=规范紧凑`{"batchId":1,"orderIdx":0}`、error null，验证上限内仍解析并收紧输出；补到4097→false、normalized null、error `cyclic-story-argument-json-too-long`。
- 原该Fact的重排/外围空白规范化、再次normalize幂等、null/坏JSON/数组/额外字段/负order/超长原错误传播断言保持。未新增接口或行为。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game275=944通过，无失败跳过。
- 限制：仅本地受4096字符上限的惰性JSON规范化边界，不证明真实服务器协议/签名/发送授权，无Host/RPC或到账。

## 本轮新增（goal round 233）

- `CyclicStoryRewardClaimArgument`补回显式`Deconstruct(out long batchId,out long orderIdx)`：分别从带校验的公开`BatchId`/`OrderIdx`属性输出。Round223将位置record改为显式构造+校验init属性时遗漏了原自动生成的解构API，本轮恢复兼容；不改变构造/init值域校验、record相等/哈希、属性名、ToDocumentedArgumentJson或Codec。
- `CyclicStoryGuardedInFlightTests`新增1 Fact（Game275→276）：new(99,7)的tuple解构及显式out为99/7且等于公开属性；有效with OrderIdx=8得到(99,8)解构正确而原argument.OrderIdx仍7。仅本地内存值语义无IO/网络/发送。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game276=945通过，无失败跳过。
- 限制：解构仅暴露已校验本地惰性参数，不证明服务器协议/库存/授权，无Host/RPC/签名发送/回执到账。

## 本轮新增（goal round 235）

- `CyclicStoryAttemptCoordinator.cs`删除两套ReviewDocumentedArgumentJson重载内重复的id/存在/实际InFlight/严格Codec/精确Key校验，抽取私有纯静态`MatchDocumentedArgumentJson(current,attemptId,json)`：同一顺序校验后成功返回Ready/cyclic-story-reward-claim-argument-matched/解析Argument/实际current；失败返回原Rejected原因/null Argument/current。
- 2参数版本仍在协作账本锁/坏账Unavailable/null后直接返回共享核心结果；5参数新鲜版本先取同核心，仅Status==Ready才找实际entry并调用既有InFlightContinuationGate，不合格返回原gate.Reason/null Argument/实际current，合格保留同matched结果。保留Round226验证优先级（id/缺失/阶段/parse/mismatch前于模型资格）及Round227-228 4096上限传播，不写账本/不签名/不发送/不授权。规则未改。
- 既有20项CyclicStoryGuardedInFlightTests（含两套复核重排/错误顺序/超长/终态/租约忙）全部通过，说明重构行为等价。本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game276（计数不变）=945通过，无失败跳过。
- 限制仍：只读本地结构/Key/调用方模型资格组合校验，不证明真实服务端协议或库存/授权，无Host/RPC/签名发送/对账到账。

## 本轮新增（goal round 236）

- 生产代码未改；扩展CyclicStoryGuardedInFlightTests的TryParse拒绝表（Game计数仍276），增加3种坏形状：重复orderIdx→`cyclic-story-argument-json-order-invalid`；batchId为JSON boolean→`cyclic-story-argument-json-batch-invalid`；orderIdx为JSON null→`cyclic-story-argument-json-order-invalid`。既有方法继续返回false/null参数/精确稳定原因，沿用已有严格Codec逻辑，无新规则。
- 既有合法属性重排roundtrip、缺字段/额外字段/重复batch等坏输入断言保持并通过。纯内存codec测试不读写游戏/账本/网络。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game276=945通过，无失败跳过。
- 限制：仅本地惰性JSON形状严格性覆盖，不声明真实服务端协议字段/类型/授权或到账；无Host/RPC/签名发送。

## 本轮新增（goal round 237）

- 生产代码未改；新增`CyclicStoryGuardedInFlightTests`第1项端到端本地流程Fact（Game276→277），真实临时目录串起已有纯规则与协调器：AdmitAndReserveFirst→MarkInFlightIfStillEligible成功；4参数新鲜PrepareRewardClaimArgument→Ready、Argument(99,0)、规范JSON精确`{"batchId":99,"orderIdx":0}`；5参数ReviewDocumentedArgumentJson用该JSON→Ready/matched、解析Argument等于prepared、附实际InFlight；TryNormalize加外围空白→同一规范串且再Review仍Ready；此前所有只读/查看步骤后文件原bytes不变。
- 随后SettleInFlight(99,Confirmed)不存在尝试→Rejected且bytes不变；显式SettleInFlight(7,Confirmed)是调用方声明结果原语，→Applied生成真实Confirmed账本终态，持久bytes变化且Inspect返回同终态。此后ReviewInFlightContinuation→false/not-inflight/附终态，4参数Prepare→Rejected/not-inflight（不再Ready），终态bytes不变；仅attempts.json无lock/tmp。
- 测试首次把显式SettleInFlight(7,BusinessRejected)误期望Rejected，但该纯原语本就允许显式BusinessRejected结果（Applied），故移除错误假设，改用不存在attemptId99验证只读拒绝不改bytes；该事实不证明真实业务结果，仅为调用方显式本地结算API语义。修正后重编译与全套重跑通过。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game277=946通过，无失败跳过。
- 限制：端到端仅本地文件/纯规则流程，无实际发送、库存消耗、服务器回执或到账确认，未接Host/RPC；成功Ready仅本地资格/匹配。

## 本轮新增（goal round 238）

- 生产代码未改；在既有TryParseDocumentedArgumentJson拒绝表扩展3个JSON字面边界（Game计数仍277）：①Unicode NBSP(U+00A0)在对象前的空白→`cyclic-story-argument-json-invalid`（仅JSON标准ASCII空白允许）；②batchId=1e2指数数字→`cyclic-story-argument-json-batch-invalid`；③orderIdx=0.0零值小数→`cyclic-story-argument-json-order-invalid`。显式说明严格整数形状不按数值等价放宽整数token形式。
- 既有合法重排/外围ASCII空白roundtrip、其他坏输入、TryNormalize和协调器复核均未改并通过。纯内存测试。
- 本轮Release重建Game零警告零错误（构建耗时较长仍成功）；完整Rules669（未改回归重跑）+Game277=946通过，无失败跳过。
- 限制：仅本地惰性参数严格JSON字面规则覆盖，不声称真实服务器会接受或拒绝同类报文/不授权不发送无Host或到账。

## 本轮新增（goal round 239）

- 生产代码未改；扩展既有TryNormalizeDocumentedArgumentJson的Game Fact（Game仍277）：输入顺序重排`{"orderIdx":9223372036854775807,"batchId":9223372036854775807}`→true、error null，输出规范紧凑`{"batchId":9223372036854775807,"orderIdx":9223372036854775807}`，两字段精确long.MaxValue，无溢出、指数化或浮点舍入。
- 既有一致性/4096边界/错误原因和全部故事测试保持通过。纯内存本地字符串。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game277=946通过，无失败跳过。
- 限制：仅本地Int64最大整数规范序列化测试，不声明真实服务器接受这些最大Key，不授权/签名/发送/到账，无Host/RPC。

## 本轮新增（goal round 240）

- `CyclicStoryRewardClaimArgumentCodec`严格JsonDocumentOptions新增`MaxDepth = 4`（此前默认64）。输入上限仍MaxDocumentedArgumentJsonLength=4096字符；单一对象根+标量整数两字段远未达4，合法已有JSON行为不变。限制本地嵌套结构复杂度，超深输入在JsonDocument.Parse抛JsonException由既有catch→false/null argument/error `cyclic-story-argument-json-invalid`，资源读取已有4096上界。
- 非生产规则改，TryParse仍只接受唯一对象batchId/orderIdx整数字段范围/严格ASCII空白/无多余字符；TryNormalize复用同样限制。测试未新增Fact（Game仍277），在既有拒绝表增2例：{"batchId":[[[[1]]]],"orderIdx":0}四层嵌套批值→解析期invalid；带未知extra字段值为浅对象数组仍由字段白名单→unexpected-field（根与extra嵌套总深3内允许解析但未知键拒）。既有全部合法/坏输入/协调器复核保持。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game277=946通过，无失败跳过。
- 限制：MaxDepth=4只是本地惰性参数解析器防御上界，不是服务器协议或JSON库通用默认；不证明真实服务端接受/授权，无Host/RPC/签名发送/到账。

## 本轮新增（goal round 241）

- 生产代码未改；扩展严格JSON拒绝表（Game仍277）锁定MaxDepth=4包含边界：batchId为两层数组[[1]]及三层数组[[[1]]]时对象在深度上界内成功解析，随后因字段非JsonValueKind.Number由字段类型检查拒为`cyclic-story-argument-json-batch-invalid`；此前四层数组[[[[1]]]]仍由JsonDocument.Parse超深→`cyclic-story-argument-json-invalid`。
- 首跑误把三层数组也预期invalid，实际为batch-invalid，证明边界是允许解析到该层后类型拒绝；按真实System.Text.Json行为只修正测试期望，无生产代码更改。既有无嵌套拒绝/合法往返保持。
- 本轮Release重建Game零警告零错误；完整Rules669（未改回归重跑）+Game277=946通过，无失败跳过。
- 限制：该边界仅是本地惰性codec的MaxDepth行为，不是真实协议或安全认证；无需/不授权/不发送，无Host/RPC或到账。

## 本轮新增（goal round 242）

- 本轮未修改源码、测试、规则或用户行为，只进行完整游戏解决方案的阶段构建与测试核验并记录。此前逐轮主要对Game.Tests/Rules.Tests项目分开构建测试；本轮显式覆盖所有游戏级项目：`MyGardenWorld.Rules`、`MyGardenWorld.Game`、`MyGardenWorld.Host`、`MyGardenWorld.Cli`。
- 实际执行`dotnet build game/my-garden-world/MyGardenWorld.slnx -c Release --no-restore --no-incremental -v:q -nodeReuse:false /m:1`：成功，实际0个警告、0个错误，耗时约7.56秒。这是完整增量绕过构建，不含通用引擎解决方案全仓。
- 实际执行`dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release --no-build -v:q`：工具输出Game.Tests与Rules.Tests两个程序集均“已通过”，测试运行摘要已通过，总计946、失败0、成功946、已跳过0，耗时约7.43秒。游戏解决方案的946项与最近逐项目实跑一致，未以历史代替本轮。
- 范围事实：通过构建的Host/Cli存在不等于CyclicStory/CyclicNote已接入真实Host/RPC/实机；仍需真实传输、账号权威模拟/实际观察、奖励到账确认和完整统一宿主接线，目标未完成。
- 结果仅为本地构建与自动测试验证，无真实游戏连接或写入、无新授权。

## 本轮新增（goal round 243）

- `CyclicStoryRewardClaimArgumentCodec`新增公开`public const int MaxDocumentedArgumentJsonDepth = 4`，JsonDocumentOptions.MaxDepth改用该常量，与公开MaxDocumentedArgumentJsonLength=4096并列可被调用方/测试引用；值与原Round240上界相同，无解析接受/拒绝行为变化。
- 既有边界Fact补断言常量==4；直接TryParse三层嵌套数组batchId→解析在界内再由类型检查batch-invalid，四层→解析超深invalid，与Round241实跑一致。Game计数仍277。
- 本轮实际执行完整游戏解决方案`dotnet build game/my-garden-world/MyGardenWorld.slnx -c Release --no-restore --no-incremental -v:q -nodeReuse:false /m:1`：成功0警告0错误（Rules/Game/Host/Cli）；随后`dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release --no-build -v:q`：Game.Tests/Rules.Tests两程序集均通过，汇总总计946/失败0/成功946/已跳过0。范围仍仅游戏级解决方案，不含通用引擎全仓，不表示真实Host接入。
- 限制：公开常量只是本地惰性解析器嵌套防御上界，不是真实服务端协议/认证，不授权/签名/发送或到账；目标仍active。

## 本轮新增（goal round 244）

- 生产代码未改；扩展既有toLong传播的协调器级Fact（Game总数仍277），真实Admit→受保护InFlight后5参数ReviewDocumentedArgumentJson(inflight, 深层JSON, On, Green, 原Period)：batchId三层嵌套数组[[[1]]]→解析深度内但类型不对，Rejected/`cyclic-story-argument-json-batch-invalid`/null Argument/实际InFlight Ledger；四层嵌套[[[[1]]]]→JsonDocument.Parse上界，Rejected/`cyclic-story-argument-json-invalid`/null Argument/实际InFlight Ledger。
- 原有超4096→too-long/截到4096合法→Ready matched及全程账本bytes不变的断言保持；说明Codec的MaxDepth=4与长度4096保护通过上层复核正确传播，且拒绝不写。仍仅本地惰性JSON/只读复核，无网络/文件写入。
- 本轮实际`dotnet build game/my-garden-world/MyGardenWorld.slnx -c Release --no-restore`成功；随后`dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release --no-build -v:q`两测试程序集均通过，汇总946/失败0/成功946/跳过0。
- 限制：仅本地Codec/协调器只读校验传播，不声明真实服务端协议/认证/库存或授权，不签名不入队不发送，无Host/RPC/回执/到账。

## 本轮新增（goal round 245）

- 生产代码未改；在既有Round244深度传播Fact内补2参数`ReviewDocumentedArgumentJson(7,json)`断言（Game总数仍277）：真实本地InFlight上，三层嵌套数组batchId→Rejected/`cyclic-story-argument-json-batch-invalid`/null Argument/实际InFlight Ledger；四层嵌套数组→Rejected/`cyclic-story-argument-json-invalid`/null Argument/实际InFlight Ledger。与已存的5参数断言成对，说明两套只读入口都经共享MatchDocumentedArgumentJson/Codec正确传播类型/解析深度拒绝，且SDK字节保持。
- 既有超长too-long、截断到4096合法Ready matched及全程bytes不变断言保持。无文件/网络写入。
- 本轮实际执行`dotnet build game/my-garden-world/MyGardenWorld.slnx -c Release --no-restore -v:q -nodeReuse:false /m:1`：成功0警告0错误（完整四项目）；随后`dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release --no-build -v:q`：Game.Tests/Rules.Tests均通过，汇总946成功/0失败/0跳过。
- 限制：只是本地惰性JSON解析边界和只读复核传播行为，不声明真实协议/认证/库存/授权，无Host/RPC/签名发送/回执到账。

## 阶段交接与剩余缺口（goal round 246，commit 91f21e3 后）

- 当前分支/工作树：game/my-garden-world；基线最近提交04a6555（游戏级文档、专用测试与实现均只在该分支）。整体goal仍active，尚未完成“全部旧玩法文档逐项实现并真正接入Synvanta引擎”。
- 本阶段主要加固轮回故事与轮回便签的本地规则/协调器：故事有默认关候选/准入预检、受保护Pending→InFlight、只读Pending资格与InFlight延续复核、惰性recvOrderRwd两字段视图/严格JSON Codec/匹配/规范化、显式结算本地原语；便签有默认关候选/准入预检、在途/确认/Unknown解决、绑定证据确认/解决、Confirmed归档修复、只读归档覆盖策略、可选证据协作租约及损坏旁车显式不覆盖隔离。详见各round记录与gameplay专题。
- 交接记录时的真实总体验证（Round249构建与947全测）：MyGardenWorld.slnx在Release no-restore重建Rules/Game/Host/Cli为0警告0错误；随后dotnet test该解决方案-c Release --no-build两个测试程序集均过，947成功/失败0/跳过0。此数字只包括游戏级项目，不是Synvanta通用引擎全仓测试，也不等于实机。
- 未完成的关键：真实账号/会话/传输与同步证据接线、Game/Host真实引擎动作目录/前置判定/验证器组合接入、服务器权威回执和跨重启持久对账、奖励额度/库存校验与真实到账证据；故事奖励回执证据仍缺；其他玩法仍有各自文档列明的缺口。当前任何Ready/Archived/Confirmed均为本地调用方证据/声明/文件状态语义，不授权真实请求或证明到账。
- 重启规则：默认禁用、不实机登录或发送真实请求；如之后允许真实传输，必须先补独立权威证据/未知结果恢复/明确授权与实机核验流程，不能直接把当前惰性JSON视图当作已接受请求。

## 本轮新增（goal round 247）

- 生产代码未改；新增1项Game纯内存Fact（Game277→278，游戏总测试946→947）验证TryNormalizeDocumentedArgumentJson正确传播严格解析/白名单拒绝且无输出：batchId三层嵌套数组[[[1]]]→false/normalized null/error `cyclic-story-argument-json-batch-invalid`；四层嵌套[[[[1]]]]→false/null/`cyclic-story-argument-json-invalid`；含浅extra对象数组→false/null/`cyclic-story-argument-json-unexpected-field`；带外围空白和属性重排的合法(99,4)JSON→true/normalized规范紧凑`{"batchId":99,"orderIdx":4}`/error null。
- 本轮实际完整游戏解决方案`dotnet build game/my-garden-world/MyGardenWorld.slnx -c Release --no-restore -v:q -nodeReuse:false /m:1`成功0警告0错误（Rules/Game/Host/Cli）；随后`dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release --no-build -v:q`两程序集Game.Tests/Rules.Tests均通过，汇总总计947成功947失败0跳过0。
- 限制：只验证本地惰性JSON规范化传播边界，不证明真实服务端协议/认证/库存或授权，无Host/RPC/签名发送/到账。

## 本轮新增（goal round 248）

- 生产代码未改；在既有TryParseDocumentedArgumentJson拒绝表新增1坏输入（Game计数仍278，总游戏测试947）：合法batchId99/orderIdx0但额外字段extra为四层嵌套数组[[[[1]]]]→JsonDocument.Parse在深度检查阶段抛错，由Codec→false/null argument/error `cyclic-story-argument-json-invalid`，说明过深结构先于字段白名单拒绝。浅extra对象数组仍能解析后unknown key→unexpected-field；既有全部合法/拒绝/传播保持。
- 本轮实际`dotnet build game/my-garden-world/MyGardenWorld.slnx -c Release --no-restore -v:q -nodeReuse:false /m:1`成功0警告0错误覆盖Rules/Game/Host/Cli；随后`dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release --no-build -v:q`两程序集Game.Tests/Rules.Tests均通过，汇总947成功/失败0/跳过0。
- 限制：仅本地惰性JSON结构解析的深度/字段优先级回归，不证明真实服务端报文/认证/授权，无Host/RPC/签名发送/回执到账。

## 本轮新增（goal round 249）

- 生产代码未改；既有TryNormalizeDocumentedArgumentJson的Game Fact补断言（Game仍278/总947）：batchId99、orderIdx0合法但未知extra值为四层嵌套数组[[[[1]]]]→false、normalized null、error `cyclic-story-argument-json-invalid`（JsonDocument.Parse深度先于白名单）；既有浅extra对象数组→false/null/unexpected-field、三层已声明数组→batch-invalid及合法重排空白输入→true收紧规范(99,4)保持。
- 本轮实际`dotnet build game/my-garden-world/MyGardenWorld.slnx -c Release --no-restore -v:q -nodeReuse:false /m:1`成功0警告0错误覆盖Rules/Game/Host/Cli；随后`dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release --no-build -v:q`Game.Tests与Rules.Tests均通过，总计947成功/失败0/跳过0。
- 限制：只验证本地惰性JSON规范化错误传播/优先级，不证明真实服务端协议/认证/库存或授权，无Host/RPC/签名发送/回执到账。

### Round250 交接校准

- 最近实际构建/测试提交04a6555（Round249）：完整游戏解决方案Release重建0警告0错误；两测试程序集汇总947通过/0失败/0跳过。Round250仅同步交接记录，没有改代码或重跑测试。
- 最新HEAD随后将前进一个只改progress文档的提交；代码/测试内容仍与04a6555相同。目标仍active：真实Host/RPC接入、权威证据与到账确认等缺口未解决，不能把本地946→947测试数增长当作这些缺口完成。

## 本轮新增（goal round 251）

- 本轮未改源码/测试/规则；在Round250文档HEAD `e5ad240`（代码/测试同Round249 `04a6555`）执行全新完整验证。开始前git status为空、HEAD e5ad240。
- 实际`dotnet build game/my-garden-world/MyGardenWorld.slnx -c Release --no-restore --no-incremental -v:q -nodeReuse:false /m:1`：成功0警告0错误，约6.84秒，这次绕过增量覆盖Rules/Game/Host/Cli全部四项目。
- 随后从新产物实际`dotnet test game/my-garden-world/MyGardenWorld.slnx -c Release --no-build -v:q`：Game.Tests与Rules.Tests两程序集均“已通过”，测试运行摘要已通过，总计947/失败0/成功947/已跳过0约7.49秒。与Round249记录一致，没有靠旧二进制结果。
- 范围仍只游戏级解决方案本地测试，不含Synvanta引擎全仓/实机；无真实账号/传输/游戏写。目标未完成仍active：真实Host/RPC动作接线、权威服务器回执、额度库存与到账证据、故事回执及全部玩法剩余缺口未解决，不能因947通过标记整体complete。

### Round252 交接校准（未完成，保持 active）

- 截至本轮，最近真实验证提交为0e63d43（Round251）：在代码/测试同04a6555的e5ad240上实际执行完整MyGardenWorld.slnx Release免还原非增量构建0警告0错误；从新产物执行解决方案全测，两个测试程序集通过，947成功/0失败/0跳过。0e63d43和其后若仅文档的提交不改变代码/测试事实，仍以04a6555为最后源码测试改动基线。
- 本轮只更新交接说明，无代码/测试变更、未重跑测试，不把文档提交当新功能或真实接入。已实现范围仍是本地纯Rules/Game规则、账本、只读资格与JSON视图/Codec、证据归档保护、协作租约和人工隔离等；尚未实现真实账号会话传输与同步证据、CyclicStory/CyclicNote Host/RPC真实动作接线、服务器权威回执与跨重启对账、库存额度奖励到账确认、故事奖励回执证据及其他玩法缺口。
- 后续接续须先读gameplay专题/实现文档及源码事实；默认禁用、不登录真实账号、不发送真实请求、不把本地Ready/Confirmed/Archived当真实授权或到账。若仍允许继续当前本地安全范围，优先实际引擎Host接线设计评审和权威证据模型，而不是继续声称全部完成。
> 2026-12-28（round269）回执采纳持久化：Game 新增 CyclicStoryReceiptAdoptionStore/CyclicNoteReceiptAdoptionStore（仅本地账簿）：读文件账本（Missing 按 Empty；Invalid 或 IO 失败 → Unavailable 不写），经 round268 决策 Adopt 时原子写回并读回内容校验（成功 Adopted），相等 AlreadyAdopted、拒收 Rejected，均不写。6 新真实临时目录测试，全测试 1011 通过（1005+6）。仍不发送、不执行、不接传输/会话。

> 2026-12-28（round270）为紫打 call 耐久尝试账本（默认禁用、不发送）：Rules 新增 YzCallAttemptRules（(batchId,period) 键至多记录一次、严格递增 attemptId；Reserve 占位、MarkAttempted 仅 Reserved→Attempted；Lookup 无效/缺失→Unknown、已记录→Attempted 阻止重规划）+ 严格 v1 canonical Codec；Game 新增 YzCallAttemptFileStore（原子写）与 YzCallAttemptCoordinator（先写意图：读→Reserve→写回校验，重复 AlreadyRecorded，坏状态/IO 失败 Unavailable 不写；MarkAttempted 仅 Reserved）。8 新测试，全测试 1019 通过（1011+8）。不发送、不确认到账；Planner 的 attemptState 现可由 Lookup 供给。

> 2026-12-28（round271）YzCall 只读预检接账本：Game 新增 YzCallDailyPreflight.Evaluate（读 YzCallAttemptFileStore：Missing→按 Empty、Invalid→Unknown 并报告 StoreError；唯一活跃时以账本 Lookup 供给 Planner 的 attemptState；永不写预留/发送/确认到账）。3 新测试（全新账本规划单请求且不写文件；已预留→already-attempted-today；禁用策略→yzcall-daily-claim-disabled）；全量 1022 通过（1019+3）。仍需显式 Reserve 后才可能进入未来派发决策。

> 2026-12-28（round272）YzCall 回执评价纯规则（不发送）：Rules 新增 YzCallReceiptRules（严格 v1 回执 JSON：version/batchId/period/outcome/receiptId 恰 5 字段、outcome 仅 granted/rejected、period 严格 yyyy-MM-dd；Serialize 往返）；Evaluate 仅对账本已记录 (batchId,period) 评价：granted→Confirmed、rejected→Failed，未记录→Indeterminate、账本/回执无效→Invalid。3 新测试，全量 1025 通过（1022+3）。回执形状未实机验证；仍不发送、不 MarkAttempted。

> 2026-12-28（round273）YzCall 回执评价器：Game 新增 YzCallReceiptEvaluator（只读：解码回执→读账本文件→YzCallReceiptRules.Evaluate；Missing→按 Empty 评价、Invalid 存储→Indeterminate 并带错误；永不写/不 MarkAttempted/不发送）。2 新测试（granted 确认且文件内容不变、rejected Failed、新存储 Indeterminate、坏 JSON Invalid）；全量 1027 通过（1025+2）。仍不发送、不确认真实到账。

> 2026-12-28（round274）YzCall 本地全链路集成测试：预检（全新→eligible 单请求）→Reserve→预检 already-attempted→MarkAttempted→granted 回执 Confirmed；rejected 回执 Failed。2 新测试，全量 1029 通过（1027+2）。纯本地、无发送、无真实到账确认。

> 2026-12-28（round275）YzCall Host 注册：Host 新增 YzCallActivityHostComposition（仅注册 YzCallAttemptFileStore 单例（显式路径）与配置；不注册 IStrategy/执行器/传输/发送器）。2 新测试（DI 解析存储与配置→预检规划单请求、IStrategy 空；null/空白路径拒绝且不添加服务）；全量 1031 通过（1029+2）。仍不发送、不确认真实到账。

> 2026-12-28（round276）经验保护 follow 状态持久化（不观察/不发送）：Game/ExperienceGuard 新增 ExperienceGuardFollowStateCodec（严格 v1 JSON：6 字段、可空整数/十进制/原因、breached 须有原因）、ExperienceGuardFollowStateStore（原子写）与 ExperienceGuardFollowStateCoordinator（仅状态变化时写+读回校验；Missing→Initial；Invalid/IO 失败 Unavailable 不写）。3 新测试，全量 1034 通过（1031+3）。

> 2026-12-28（round277）Cyclic 评价-only 独立安全边界复核：生产代码无缺口（Host 仅注册 normalizer/catalog/precondition/verifier；verifier/normalizer/precondition 为纯函数），新增 CyclicEvaluationSafetyBoundaryTests 7 个：Story/Note Host 无 IStrategy/IActionExecutor/IExternalSystemAdapter、catalog 仅认识 evaluate、跨动作回执不确认、快照-only 变化不确认、Story 前置条件纯函数可重复且投影不变。全量 1041 通过（1034+7）。更正：本轮“生产代码无缺口”结论过满——回执采纳（round268/269）当时未把证明绑定到被采纳的回执、允许回执账本整体替换、且采纳与协调路径未持单租约；见 round301 整改条目。

> 2026-12-28（round278）邮件本地持久尝试账本（不发送/不写意图/不确认到账）：Rules/Mail 新增 MailAttemptRules（键 MailAttemptKey(MsId, AllId)、Reserved/Attempted、IsValid/Reserve/MarkAttempted/Lookup 预留即阻止重规划）与严格 v1 MailAttemptCodec；Game/Mail 新增 MailAttemptFileStore（原子写）与 MailAttemptCoordinator（Invalid Unavailable 不写、重复 AlreadyRecorded）。5 Rules + 3 Game 新测试，全量 1049 通过（1041+8）。

> 2026-12-28（round279）邮件只读预检接账本（不写预留/不发送/不确认到账）：Game/Mail 新增 MailClaimPreflight 只读包装——运行 MailClaimPreflightPlanner.Plan 后按 MailAttemptRules.Lookup 过滤 ProposedRequests（仅 NotAttempted 保留，全部被记则 PhaseReady→PhaseIdle）；attempt 文件 Invalid 时 fail-closed 丢弃全部提案并报告 StoreError；预检永不写文件。4 新测试，全量 1053 通过（1049+4）。

> 2026-12-28（round280）邮件本地全链路集成测试（纯本地、不发送、不确认到账）：MailDailyLocalFlowTests 2 个——预检两封全提案→预留 msId 1→预检只剩 msId 2→MarkAttempted→再预留 msId 2→预检 PhaseIdle 空提案；重复预留 AlreadyRecorded。全量 1055 通过（1053+2）。

> 2026-12-28（round279）邮件回执评价纯规则与只读评价器（不发送/不确认到账）：Rules/Mail 新增 MailReceiptRules（MailReceipt(msId/allId/outcome/receiptId)、granted/rejected、严格 v1 JSON 恰 5 字段、身份至少一正；Evaluate：已记录 granted→Confirmed、rejected→Failed、未记录→Indeterminate、无效→Invalid）；Game/Mail 新增 MailReceiptEvaluator（解码→读存储→评价；Missing 按 Empty、Invalid→Indeterminate；永不写/不 MarkAttempted/不发送）。5 新测试（Rules 3 + Game 2），全量 1060 通过（1055+5）。

> 2026-12-28（round280）邮件 Host 注册（仅本地存储与配置，不发送）：Host 新增 MailActivityHostComposition（MailActivityHostConfiguration：策略 + 显式尝试存储路径；仅注册配置单例与 MailAttemptFileStore 单例，不注册 IStrategy/执行器/传输/发送器；null/空白路径拒绝）。2 新测试：DI 解析存储与配置→预检规划 2 封且不写文件、GetServices<IStrategy> 为空；null/空白路径拒绝且 services 为空。全量 1062 通过（1060+2）。

> 2026-12-28（round281）福利宝箱失败冷却持久化（不分类失败/不发送）：Game/BenefitBox 新增 BenefitBoxFailureCooldownCodec（严格 v1 JSON：2 字段、blockedUntilUnixMs 可空非负整数）、BenefitBoxFailureCooldownStore（原子写）与 BenefitBoxFailureCooldownCoordinator（RecordOrdinaryFailure/RecordAuthoritativeSuccess 仅状态变化时写+读回校验；Missing→Empty；Invalid/IO 失败 Unavailable 不写）。3 新测试，全量 1065 通过（1062+3）。

> 2026-12-28（round282）水车桶失败退避持久化（不分类失败/不发送）：Game/Waterwheel 新增 WaterwheelBucketFailureCodec（严格 v1 JSON：entries 按 (dayKey,bucketNo) 唯一、逐条 IsValidState 校验）、WaterwheelBucketFailureStore（原子写）与 WaterwheelBucketFailureCoordinator（RecordFailure 仅写纯规则退避结果+读回 SequenceEqual 校验；IsPending 只读；Invalid/IO 失败 Unavailable 不写）。3 新测试，全量 1068 通过（1065+3）。
> 2026-12-28（round283）：主线轮次预算持久化（Game/PalaceOrders：MainTaskRewardRoundCodec 严格 v1 JSON 含 IsValid 校验、MainTaskRewardRoundFileStore 原子写、MainTaskRewardRoundCoordinator 仅 Accepted 转换写+读回校验，Invalid/Unavailable 不写，不发送/不确认奖励）。3 新测试；全量 1071 通过（1068+3）。
> 2026-12-28（round284）：特殊订单缺货冻结持久化（Game/SpecialOrders：SpecialOrderStockFreezeCodec 严格 v1 JSON（含指纹+缺货花+错误时库存，IsValid 校验）、原子 FileStore、Coordinator RecordShortage 仅经 TryRecordShortage 且读回 Matches 逐字段校验、EvaluateFreeze 只读且存储不可用时保守冻结，不提交订单/不确认交花）。3 新测试；全量 1074 通过（1071+3）。
> 2026-12-28（round285）：水车桶生成计时持久化（Game/Waterwheel：WaterwheelBucketGenerationCodec 严格 v1 JSON 含 DayKey 与 next>lastObserved 校验、原子 FileStore、Coordinator PlanAndPersist 仅经纯 Plan 且仅 Valid+Changed 写+读回相等校验，Invalid/Unavailable 不写，不领取桶/不选奖励）。3 新测试；全量 1077 通过（1074+3）。
> 2026-12-28（round286）：宫殿缺货恢复记录持久化（Game/PalaceOrders：PalaceOrderShortageCodec 严格 v1 JSON 含 TryRecordShortage 校验、原子 FileStore、Coordinator RecordShortage 仅经纯规则且写+读回相等校验、Evaluate 只读且存储不可用时保守不可重评，Invalid/Unavailable 不写，不提交订单/不重试）。3 新测试；全量 1080 通过（1077+3）。
> 2026-12-28（round287）：宫殿库存预留持久化（Game/PalaceOrders：PalaceOrderReservationCodec 严格 v1 JSON、原子 FileStore、Coordinator Reserve 仅经纯 TryReserve 且写+读回相等校验、Evaluate 只读经 IsIntact/AvailableForOtherUse 按库存版本复核，Invalid/Unavailable 不写，不扣库存/不提交订单）。3 新测试；全量 1083 通过（1080+3）。
> 2026-12-28（round288）：花升级尝试持久化（Game/FlowerUpgrade：FlowerUpgradeAttemptCodec 严格 v1 JSON 含 phase/dispatched 一致性校验、原子 FileStore、Coordinator Create/MarkDispatched/MarkOutcomeUnknown/RecordBusinessRejection/Observe 仅经纯规则且仅 Accepted 写+读回相等校验，Create 在已有尝试时拒绝、Invalid/Unavailable 不写，不发送/不自确认）。3 新测试；全量 1086 通过（1083+3）。
> 2026-12-28（round289）：花升级尝试 Host 注册（Host/FlowerUpgradeAttemptHostComposition：仅注册配置单例与 FlowerUpgradeAttemptFileStore 单例（显式路径），不注册 IStrategy/执行器/传输/发送器；null/空白路径拒绝）。2 新测试；全量 1088 通过（1086+2）。仍无发送/确认真实升级。
> 2026-12-28（round290）：Cultivation 本地尝试与冷却 Host 注册（Host/CultivationActivityHostComposition：仅注册配置与 CultivationAttemptFileStore/CultivationCooldownFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1090 通过（1088+2）。仍无发送/真实到账确认。
> 2026-12-28（round291）：月花尝试 Host 注册（Host/MonthFlowerActivityHostComposition：仅注册配置与 MonthFlowerAttemptFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1092 通过（1090+2）。仍无发送/真实到账确认。
> 2026-12-28（round292）：主线任务奖励尝试与轮次 Host 注册（Host/MainTaskRewardHostComposition：仅注册配置与 MainTaskRewardAttemptFileStore/MainTaskRewardRoundFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1094 通过（1092+2）。仍无发送/真实到账确认。
> 2026-12-28（round293）：特殊订单与顾客订单持久状态 Host 注册（Host/SpecialOrderHostComposition：仅注册配置与 SpecialOrderHandinAttemptFileStore/SpecialOrderVideoFailureCooldownFileStore/SpecialOrderStockFreezeFileStore/CustomerOrderRejectCooldownFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1096 通过（1094+2）。仍无发送/真实交花确认。
> 2026-12-28（round294）：分享与周奖励持久状态 Host 注册（Host/ShareWeeklyRewardHostComposition：仅注册配置与 ShareRewardAttemptFileStore/ShareRewardCultivationCooldownFileStore/WeeklyRewardActionCooldownFileStore/WeeklyRewardRoundBudgetFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1098 通过（1096+2）。仍无发送/真实到账确认。
> 2026-12-28（round295）：水车桶失败退避与生成计时 Host 注册（Host/WaterwheelHostComposition：仅注册配置与 WaterwheelBucketFailureStore/WaterwheelBucketGenerationFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1100 通过（1098+2）。仍无领取/奖励选择。
> 2026-12-28（round296）：福利宝箱失败冷却 Host 注册（Host/BenefitBoxFailureCooldownHostComposition：仅注册配置与 BenefitBoxFailureCooldownStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1102 通过（1100+2）。与主宿主 BenefitBox 适配器注册区分，仍无失败分类/发送。
> 2026-12-28（round297）：经验保护 follow 状态 Host 注册（Host/ExperienceGuardFollowStateHostComposition：仅注册配置与 ExperienceGuardFollowStateStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1104 通过（1102+2）。仍无观察源/protect 模式/结算/发送。
> 2026-12-28（round298）：花升级守卫持久化 Host 注册（Host/FlowerUpgradeGuardPersistenceHostComposition：仅注册配置与 FlowerUpgradeGuardLedgerFileStore/FlowerUpgradeGuardCooldownFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1106 通过（1104+2）。与评价-only 守卫适配器注册区分，仍无发送/拒绝记录。
> 2026-12-28（round299）：宫廷订单库存预留/缺货 Host 注册（Host/PalaceOrderInventoryHostComposition：仅注册配置与 PalaceOrderReservationFileStore/PalaceOrderShortageFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1108 通过（1106+2）。仍无订单提交/交单确认。
> 2026-12-28（round300）：CyclicNote 奖励证据旁车 Host 注册（Host/CyclicNoteRewardEvidenceHostComposition：仅注册配置与 CyclicNoteRewardEvidenceFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1110 通过（1108+2）。证据旁车不判定结果、不验证真值、不确认领取。

> 2026-12-28（round301）Cyclic 回执采纳整改（P0-1/P0-2/P1）：新增 `ReceiptProofBinding`（证明 Description 携带版本化绑定串：kind/批/周期/目标/receiptId/账本 SHA256 摘要，proof ObservationIds 须为 SupportingObservationIds 子集；契约类型不变，信任边界见 XML 文档）；`CyclicStory/NoteReceiptConfirmation.Evaluate` 改为仅在绑定证明 + 回执账本是当前账本经 `SettleInFlight`/`ResolveUnknown` 的唯一合法确认转移时采纳，相等仅当目标已 Confirmed 才 `AlreadyAdopted`，其余一律 `Reject`；`CyclicStory/NoteReceiptAdoptionStore` 与 `YzCallAttemptCoordinator`/`MailAttemptCoordinator`/`ExperienceGuardFollowStateCoordinator` 及 `YzCallReceiptEvaluator`/`MailReceiptEvaluator` 改为同一存储合作独占租约内读→评→写/读回，租约忙→`Unavailable`（只读评价器→`Indeterminate`）；`YzCallAttemptFileStore`/`MailAttemptFileStore`/`ExperienceGuardFollowStateStore` 新增 `TryAcquireExclusiveLease`。新增独立 `CyclicReceiptRemediationNegativeTests` 35 个（错批/周期/目标、错 receiptId、账本摘要不符、proof 观测非子集、缺证明、Failed/Indeterminate、删条目/回退终态/插 AttemptId/未确认相等/Pending 目标、租约持有阻塞与释放后成功、并发至多一成功且不丢其他条目），并改写 4 个既有正向测试改用绑定证明与 InFlight/Unknown 起点。Release 构建 0 警告 0 错误；全量 1147 通过（1110+37）。仍默认关、不发送、不确认真实到账。
> 2026-12-28（round302）：Cyclic 尝试账本 Host 注册（Host/CyclicAttemptHostComposition：仅注册配置与 CyclicStoryAttemptFileStore/CyclicNoteAttemptFileStore 单例，不注册 IStrategy/执行器/传输；空白路径拒绝）。2 新测试；全量 1149 通过（1147+2）。仍无发送/真实到账确认。
> 2026-12-28（round303）：双文件组合预检单租约变体（WeeklyRewardAdmissionFilePreflight 新增四族 Evaluate*UnderLease：固定顺序取预算+冷却双租约后读两文件，租约忙不评估；CultivationComposedReadOnlyPreflight 新增 EvaluateStart/RecvUnderLease：固定顺序取冷却+尝试双租约后读两文件，子预检抽取 LoadFromRead 共享校验）。5 新测试（缺失评估/租约忙关停/首租约释放/坏文件不覆写/持久化组合）；全量 1154 通过（1149+5）。仍只读、不发送、不确认真实到账。
> 2026-12-28（round304）：MonthFlowerPurchaseFilePreflight 与 MailClaimPreflight 补 EvaluateUnderLease：租约内读，共享 FinishFromRead 尾；租约忙时不评估/失败关闭（邮件丢弃全部提案）。6 新测试；全量 1160 通过（1154+6）。仍无发送/真实到账确认。
> 2026-12-28（round305）：YzCall 每日预检租约变体（YzCallDailyPreflight.EvaluateUnderLease：租约内读取尝试账本，与 Evaluate 共享 FinishFromRead；租约忙时尝试状态 Unknown、报告 yzcall-attempt-file-lock-busy，规划自然阻塞）。3 新测试；全量 1163 通过（1160+3）。仍无发送/真实到账确认。
> 2026-12-28（round306）：Share 尝试账本与 Cultivation 冷却租约（ShareRewardAttemptFileStore/ShareRewardCultivationCooldownFileStore 新增 TryAcquireExclusiveLease；ShareRewardAttemptCoordinator 全部方法单租约；ShareRewardFlowerArtPrecheck/ShareRewardLevelUpPrecheck/ShareRewardCultivationPrecheck 新增 EvaluateUnderLease，租约忙失败关闭）。3 新测试；全量 1166 通过（1163+3）。仍无发送/真实到账确认。
> 2026-12-28（round307）：Palace 订单库存预留租约（PalaceOrderReservationFileStore 新增 TryAcquireExclusiveLease；PalaceOrderReservationCoordinator 的 Reserve/Evaluate 单租约，租约忙 Unavailable/StoreUnavailable）。1 新测试；全量 1167 通过（1166+1）。仍不扣库存/不提交订单。
> 2026-12-28（round308）：Palace 订单缺货记录租约（PalaceOrderShortageFileStore 新增 TryAcquireExclusiveLease；PalaceOrderShortageCoordinator 的 RecordShortage/Evaluate 单租约，租约忙 Unavailable/保守失败关闭）。1 新测试；全量 1168 通过（1167+1）。仍不提交订单/不重试。
> 2026-12-28（round309）：主任务奖励轮次预算租约（MainTaskRewardRoundFileStore 新增 TryAcquireExclusiveLease；MainTaskRewardRoundCoordinator 的 Apply 单租约覆盖 Reserve/MarkInFlight/Settle/RollToNextRound，租约忙 Unavailable）。1 新测试；全量 1169 通过（1168+1）。仍不发送领取/不确认奖励。
> 2026-12-28（round310）：花升级尝试租约（FlowerUpgradeAttemptFileStore 新增 TryAcquireExclusiveLease；FlowerUpgradeAttemptCoordinator 的 Create/MarkDispatched/MarkOutcomeUnknown/RecordBusinessRejection/Observe 单租约覆盖读→写→读回，租约忙 Unavailable）。1 新测试；全量 1170 通过（1169+1）。仍不派发/不观察/不确认升级。
> 2026-12-28（round311）：特殊订单库存冻结租约（SpecialOrderStockFreezeFileStore 新增 TryAcquireExclusiveLease；SpecialOrderStockFreezeCoordinator 的 RecordShortage/EvaluateFreeze 单租约，租约忙 Unavailable/保守冻结）。1 新测试；全量 1171 通过（1170+1）。仍不提交订单/不确认交花。
> 2026-12-28（round312）：WaterwheelBucketGenerationFileStore 补 TryAcquireExclusiveLease（.lock/FileShare.None/DeleteOnClose；busy/unavailable 错误）；WaterwheelBucketGenerationCoordinator.PlanAndPersist 读前取单租约，忙时返回 lock-unavailable + Unavailable。1 新测试；全量 1172 通过（1171+1）。仍无发送/真实到账确认。
> 2026-12-28（round313）：WaterwheelBucketFailureStore 补 TryAcquireExclusiveLease（.lock/FileShare.None/DeleteOnClose；busy/unavailable 错误）；WaterwheelBucketFailureCoordinator.RecordFailure/IsPending 读前取单租约，忙时 RecordFailure 返回 Unavailable、IsPending 保守返回 false。1 新测试；全量 1173 通过（1172+1）。仍无发送/真实到账确认。
> 2026-12-28（round314）：BenefitBoxFailureCooldownStore 补 TryAcquireExclusiveLease（.lock/FileShare.None/DeleteOnClose；busy/unavailable 错误）；BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure/RecordAuthoritativeSuccess 读前取单租约，忙时返回 Unavailable。1 新测试；全量 1174 通过（1173+1）。至此全部 24 个 FileStore 已租约化。仍无发送/真实到账确认。
> 2026-12-28（round315）：CultivationAttemptReadOnlyPreflight 与 CultivationCooldownReadOnlyPreflight 各补 EvaluateStartUnderLease/EvaluateRecvUnderLease（租约内读，共享 LoadFromRead；租约忙失败关闭返回 *-lock-busy）。2 新测试；全量 1176 通过（1174+2）。仍只读预检，无发送/真实到账确认。
> 2026-12-28（round316）：花升级只读路径补租约：FlowerUpgradeGuardLedgerCoordinator.Read 读前取单租约（忙时 lock-busy 拒绝），FlowerUpgradeGuardCooldownFileStore.AsReader().Read 读前取单租约（忙时抛 lock-busy）。2 新测试；全量 1178 通过（1176+2）。仍无发送/真实到账确认。
> 2026-12-28（round317）：FlowerUpgradeGuardFileStateSource 租约忙失败关闭覆盖（持有账本租约时评估 Unknown/FlowerUpgradeGuardRuntimeStateInvalid，释放后恢复 Satisfied）+ 修正过时文档（持久化拒绝冷却读取器已存在）。1 新测试；全量 1179 通过（1178+1）。仍无发送/真实到账确认。
> 2026-12-28（round318）：YzCall/Mail 回执评估器租约忙失败关闭覆盖（持有租约时 Granted 回执 Indeterminate + *-attempt-file-lock-busy，释放后恢复 Confirmed；评估器不写文件）。2 新测试；全量 1181 通过（1179+2）。仍无发送/真实到账确认。
> 2026-12-28（round318）：补协调器租约忙失败关闭测试（YzCallAttemptCoordinator/MailAttemptCoordinator/FlowerUpgradeGuardLedgerCoordinator：持有租约时 Reserve/MarkAttempted/Read/Reserve 均失败关闭且不写文件，释放后恢复）。3 新测试；全量 1184 通过（1181+3）。仍无发送/真实到账确认。
> 2026-12-28（round319）：新建 BenefitBoxFailureCooldownCoordinatorTests 与 ExperienceGuardFollowStateCoordinatorTests（此前无协调器测试）：持有租约时 RecordOrdinaryFailure/RecordAuthoritativeSuccess 与 ApplyAuthoritativeObservation/TryManualRearm 均 Unavailable 且不写文件，释放后恢复。2 新测试；全量 1186 通过（1184+2）。仍无发送/真实到账确认。
> 2026-12-28（round321）：材料商店 Host 注册（Host/MaterialShopHostComposition：仅注册 MaterialShopCyclePolicy 单例，不注册 IStrategy/执行器/传输/写路径；null 策略拒绝；默认禁用策略经 Preflight 仍为 cycle-blocked/material-shop-disabled 且不投影）。2 新测试。仍无 enter/buy/refresh 发送/回执/实机。
> 2026-12-28（round322）：珍珠雇佣预算纯规则 PearlHireBudgetRules（保留数默认 5、每轮上限默认 4；库存未知/<=保留数/达到上限/负数或超规划输入均阻断，只决定可否规划一次雇佣，不读快照、不派发、不本地扣书）。6 新测试。仍无候选过滤/派发/回执确认/实机。
> 2026-12-28（round323）：珍珠雇佣候选过滤纯规则 PearlHireCandidateRules（PL-05/PL-06：仅推荐列表 UID 为候选；雇佣中/休息期/状态未知排除，重复 UID 只计一次；时间不可信或负数输入阻断；只选第一个可用候选，不拉取、不构造 UID、不派发）。7 新测试。仍无预算+候选串联规划/派发/回执确认/实机。
> 2026-12-28（round324）：珍珠雇佣单次规划器 PearlHirePlanner（开关→预算门→候选门串联；预算失败不评估候选，关闭不评估任何门；最多规划一次，不派发、不扣书、不拉取）。7 新测试。仍无回执确认/发送/实机。
> 2026-12-28（round325）：珍珠雇佣回执纯评估 PearlHireReceiptRules（PL-10/PL-11/PL-13：laborUid 匹配规划 UID 且结束时间正，或账本扣书恰好 -1 且进入雇佣才确认；不足/不匹配/未进入/计数未知/非恰好 -1 不确认且停止本轮；不发送、不本地扣书、不重试）。9 新测试。仍无发送/实机确认。
> 2026-12-28（round326）：珍珠雇佣耐久尝试链：Rules PearlHireAttemptRules+Codec（每周期至多一条，Reserved/Attempted/Confirmed，Lookup 按周期）+ Game PearlHireAttemptFileStore（原子写+租约）+ PearlHireAttemptCoordinator（租约内 Reserve/MarkAttempted/MarkConfirmed，写后回读校验，忙时 Unavailable）+ Host PearlHireHostComposition（仅注册配置与存储单例，不注册 IStrategy/执行器/传输）。13 新测试；全量 1230 通过。仍无发送/派发/实机确认。
> 2026-12-28（round327）：珍珠收取纯规则：PearlHarvestRules（PL-02 默认禁用门，仅 canRecvNum>0 规划至多一次 recvOneKey，数量仅记账）+ PearlHarvestReceiptRules（仅 canRecvNum 严格减小且非负才确认，其余不确认）。8 新测试；全量 1238 通过。仍无发送/派发/实机确认。
> 2026-12-28（round328）：花架纯规则：FlowerRackMakeEligibilityRules（R-02/R-03/R-04 受控清单+配方+全额订单压力门）+ FlowerRackDoubleGoldWindowRules（R-08 双倍窗口门）。10 新测试；全量 1251 通过。仍无花架状态读取/接口参数/发送/实机确认。
> 2026-12-28（round329）：花架金币收取纯规则：FlowerRackGoldCollectRules（R-10 默认禁用门，仅成熟金币>0 规划至多一次）+ FlowerRackGoldReceiptRules（R-11 金币权威增加且成熟金币减少双证据才确认）。12 新测试；全量 1263 通过。仍无花架状态读取/接口参数/发送/实机确认。
> 2026-12-28（round330）：花架制作回执纯规则 FlowerRackMakeReceiptRules（R-12：每种花材按配方精确扣减且花艺品库存增加才确认，其余待确认；业务失败唯一明确失败判定）。7 新测试；全量 1270 通过。仍无花架状态读取/接口参数/发送/实机确认。
> 2026-12-28（round331）：花艺首发分享账本纯规则 FlowerArtFirstShareRules（R-15/R-16/R-17：按日+花艺去重、日上限 5、每轮至多 1、预留→pending→确认三阶段，保留上限 500）。7 新测试；全量 1277 通过。仍无持久化/协调器/Host/发送/实机确认。
> 2026-12-28（round332）：花艺首发分享持久化链：FlowerArtFirstShareCodec（严格 v1 JSON）+ FileStore（原子写/租约）+ Coordinator（预留→pending→确认，租约忙 Unavailable）+ Host 注册（仅配置与存储单例）。12 新测试；全量 1289 通过。仍无发送/实机确认。
> 2026-12-28（round333）：居民订单里程碑纯规则：ResidentOrderMilestoneRules（R-10/R-11/R-12 客户端完成数映射、配置门槛、面板进入/未知/已领/冷却/每轮上限 4）+ ResidentOrderBoardRules（R-04/R-08 日目标默认 200 范围 0..1000、停止点 49/99）。11 新测试；全量 1302 通过。仍无发送/进入面板/实机确认。
> 2026-12-28（round334）：居民订单补位 cdTime 候选门 ResidentOrderRefillRules（R-09：cdTime 仅取订单数据，cdTime 未到/未知均排除，重复/非正 boxId 阻断整批）。3 新测试；全量 1305 通过。仍无发送/实机确认。
> 2026-12-28（round335）：居民订单里程碑发奖持久化链（R-13）：ResidentMilestoneAttemptRules（每档至多一次，预留→pending→确认）+ Codec（严格 v1 JSON）+ FileStore（原子写/租约）+ Coordinator（租约忙 Unavailable）+ Host 注册（仅配置与存储单例）。7 新测试；全量 1312 通过。仍无发送/实机确认。
> 2026-12-28（round336）：视频奖励纯规则（不派发）：VideoRewardCatalogRules（V01/V03 七入口目录+额度门、V06 双倍金币续期门）+ VideoRewardThrottleRules（V04 60 秒节流、V07 拒绝分类终态/未知 10 分钟冷却）。11 新测试；全量 1323 通过。仍无广告凭证/发送/实机确认。
> 2026-12-28（round337）：组队订单纯规则：TeamOrderTriggerGuardRules（TO-02~TO-05 触发守卫+倍数归一化+TO-07 冷启动八项）+ TeamOrderPaidRenewRules（TO-09~TO-13 续期门+确认证据）+ TeamOrderSubmitGateRules（TO-14/TO-15 提交门与上限）。19 新测试；全量 1342 通过。仅判定不发送；状态机/发送/实机未做。
> 2026-12-28（round338）：会话与同步纯规则 SessionSyncRules（S-01 区服索引门无全局默认、S-02 登录+全量同步后才写、快照账号/区服/代号绑定、S-08 发送结果三分与未知在途阻断）+ LazySyncMergeRules 合并审计（按路径合并、缺失不覆盖、未知字段与 null 只跳过告警、旧 epoch/身份不符整批丢弃）。17 新测试；全量 1359 通过。仅判定不连接/不发送。
> 2026-12-28（round339）：视频奖励尝试持久化链：VideoRewardAttemptRules（预留→pending→确认/拒绝四阶段、同日 shareId 非拒绝尝试按目录日限封顶、拒绝不占额度）+ VideoRewardAttemptCodec（严格 v1 JSON）+ VideoRewardAttemptFileStore（原子写/租约）+ VideoRewardAttemptCoordinator（租约忙 Unavailable）+ Host 注册（仅配置与存储单例）。17 新测试；全量 1376 通过。仍无广告凭证/发送/实机确认。
> 2026-12-28（round340）：居民订单里程碑发奖尝试账本增强（R-13）：ResidentMilestoneAttemptRules 条目增 dayKey/sentUnixMs/拒绝分类、预留→pending→确认/拒绝四阶段、(dayKey,target) 至多一个非拒绝尝试、拒绝不占每轮上限、最多保留 500 条；Codec 严格 v1 JSON；FileStore 原子写/租约；Coordinator 租约忙 Unavailable；Host 注册仅配置与存储单例。12 新测试；全量 1388 通过。仍无发送/实机确认。
> 2026-12-28（audit2）：账本上限与卫生整改。20 个条目账本下沉 MaxKeptAttempts=500（CustomerOrderSubmit/WaterwheelBucket 沿用 MaxRetainedEntries），IsValid 补长度上限与业务键唯一，Reserve 满额拒绝 <prefix>-attempt-ledger-full。FlowerArtFirstShare 补 LockedUnknown/Rejected 终态与 Rejection 分类（Entry 默认 -1 保兼容），Codec 升 5 字段，Coordinator 补终态方法并统一四类 catch；Attempted*ForDay 无效账本空集与 CustomerOrder 命名经核查属既有设计未改。9 新测试；游戏全量 1829 通过。
> 2026-12-31（B组）：ResidentMilestoneAttempt 与 VideoRewardAttempt 月分片归档。两店四相位（无 LockedUnknown），仅 Confirmed/Rejected 且 DayKey 严格早于显式 currentDayKey 可归档；DayKey/月键收紧 canonical yyyy-MM-dd（DateOnly 回读相等），旧非规范文件变 Invalid 不迁移；月分片 MaxArchivedAttemptsPerMonth=500，live 仍 500。ResidentMilestone 合并校验每 (DayKey,Target) 至多一个 Confirmed、Rejected 同键可重复、AttemptId 唯一递增，ReserveNext 仅 Confirmed 键阻断；VideoReward 合并与 ReserveNext 按 DailyLimit 计数（仅 Confirmed/非 Rejected），Rejected 不占额度。Archive/ReserveNext 全程持有 live 与全部分片租约至写回读完成、finally 逆序释放，expected 异常统一 Unavailable 零写。Host 仅注册 resolver+LocalEntry（默认关闭、无自动调用、不进 LedgerCatalog）。新增 Rules/Game 归档测试与真实文件端到端/故障注入；完整 Release 构建 0 警告 0 错误，全量 3806 通过。仍无发送/到账确认。
> 2026-12-31（C 组）：YzCallAttempt 月分片归档。仅 Reserved/Attempted 两相位，Reserved 永不归档；Attempted 是终态（已尝试、结果可能未知，不映射为 Confirmed/成功），仅 Key.Period 严格早于显式 DateOnly currentDay 可归档，同日/未来留 live。月分片键取 Period 的 yyyy-MM，MaxArchivedAttemptsPerMonth=500，live 500 不变；业务键 (BatchId,Period) 与 AttemptId 全局唯一，合并只允许 Attempted、完全相同条目幂等、冲突拒绝。Archive 先 live 后目标分片升序租约、全预检后写分片回读再裁剪 live 回读；ReserveNext 无时间字段（batchId, period），持 live+全部分片租约至写回读完成，live 或任一分片同键即永久拒绝、跨历史 max+1。Host 仅注册 resolver+LocalEntry（默认关闭、无自动调用、不进 LedgerCatalog），JSON v1 不变。新增 Rules/Game 归档测试与真实文件端到端/故障注入/WriteProbe 租约持有测试；完整 Release 构建 0 警告 0 错误，全量 3859 通过（3806+53 新增，含注册表新增断言）。仍无发送/到账确认。

- 2026-12-31（模型 A 第 1 店）：WeeklyRewardClaimAttempt 显式关闭周期集合归档。WeekKey 保持不透明原值、JSON v1 不变；Archive(closedWeekKeys) 仅归档关闭集合内 Confirmed/Rejected，Reserved/Pending/LockedUnknown 永留 live；关闭集合 null/坏键整次 Unavailable 零写，空集合或无可归档条目 NoArchivableEntries 零写。分片名 stem-archive-<WeekKey UTF-8 小写 hex> + 原扩展名（键 UTF-8 字节 1..64），每周期独立 MaxArchivedAttemptsPerPeriod=500。Archive 先取 live 再按 WeekKey Ordinal 升序取分片租约、预检后写分片回读再裁剪 live 回读、finally 逆序释放；ReserveNext 持 live 与全部已知分片租约跨分片取 max AttemptId+1，归档键永久拒绝。Host 仅注册 resolver+LocalEntry（默认关闭、无自动调用、不进 LedgerCatalog）。新增 Rules/Game 归档测试与真实文件端到端/故障注入/WriteProbe 租约持有测试；完整 Release 构建 0 警告 0 错误，全量 3931/3931 通过。CyclicNote/CyclicStory 尚未接入；Mail/SpecialOrderHandin/PearlHire/TeamOrderPaidRenew 继续排除。

- 2026-12-31（模型 A 第 2 店）：CyclicNoteAttempt 显式关闭周期集合归档。PeriodKey 保持不透明原值、归档复用现有 Codec 字段不变；Archive(closedPeriodKeys) 仅归档关闭集合内 Confirmed/BusinessRejected/Abandoned，Pending/InFlight/Unknown 永留 live，Abandoned 原相位终态不计确认；关闭集合 null/坏键整次 Unavailable 零写，空集合或无可归档条目 NoArchivableEntries 零写。分片名 stem-archive-<PeriodKey UTF-8 小写 hex> + 原扩展名（键 UTF-8 字节 1..64），每周期独立 MaxArchivedAttemptsPerPeriod=500。Archive 先取 live 再按 PeriodKey Ordinal 升序取分片租约、预检后写分片回读再裁剪 live 回读、finally 逆序释放；ReserveNext 持 live 与全部已知分片租约跨分片取 max AttemptId+1，(BatchId,PeriodKey,TaskId) 归档键永久拒绝。第二未解决条目（unresolved<=1）仍拒绝。新增最小 Host 组合仅注册 live store+resolver+LocalEntry（默认关闭、无自动调用、不进 LedgerCatalog）。新增 Rules/Game 归档测试与真实文件端到端/故障注入/WriteProbe 租约持有测试。CyclicStory 尚未接入；Mail/SpecialOrderHandin/PearlHire/TeamOrderPaidRenew 继续排除。

- 2026-12-31（模型 A 第 3 店）：CyclicStoryAttempt 显式关闭周期集合归档。PeriodKey 保持不透明原值、归档复用现有 Codec 字段不变；Archive(closedPeriodKeys) 仅归档关闭集合内 Confirmed/BusinessRejected，Pending/InFlight/Unknown 永留 live；关闭集合 null/坏键整次 Unavailable 零写，空集合或无可归档条目 NoArchivableEntries 零写。分片名 stem-archive-<PeriodKey UTF-8 小写 hex> + 原扩展名（键 UTF-8 字节 1..64），每周期独立 MaxArchivedAttemptsPerPeriod=500。Archive 先取 live 再按 PeriodKey Ordinal 升序取分片租约、预检后写分片回读再裁剪 live 回读、finally 逆序释放；ReserveNext 持 live 与全部已知分片租约跨分片取 max AttemptId+1，(BatchId,PeriodKey,OrderIdx) 归档键永久拒绝。第二未解决条目（unresolved<=1）仍拒绝。新增最小 Host 组合仅注册 live store+resolver+LocalEntry（默认关闭、无自动调用、不进 LedgerCatalog）。新增 Rules/Game 归档测试与真实文件端到端/故障注入/WriteProbe 租约持有测试；完整 Release 构建 0 警告 0 错误，全量 4096/4096 通过；Synvanta.Automation 175/175 通过。至此模型 A 批准的三本全部落地；Mail/SpecialOrderHandin/PearlHire/TeamOrderPaidRenew 继续排除。

- 2026-12-31（玩法文档状态核实同步）：对照实际代码核实 docs/gameplay/README.md 27 篇状态。27 个玩法领域均有 Rules+Game 代码、50 个 Host 组合；修正 experience-guard（follow 状态持久化链已落地，protect 持久化未做）、mail（持久尝试链与 Host 注册已落地）、activity-rewards（YzCall 耐久尝试链与月分片归档已落地）、cyclic-story-and-note（尝试账本与 Host 注册已落地）四处过时状态；§5 Phase 5 快照更新为 2026-12-31、4096/0/0 与 Synvanta 175/0，并补 A/B/C 与模型 A 归档批次说明。docs-only 变更，无代码改动。
