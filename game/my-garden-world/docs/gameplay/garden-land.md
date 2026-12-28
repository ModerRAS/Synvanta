# 土地：玩法要求与限制

> 状态：Draft（重写需求，未实现）。依据：旧仓库（只读）`work/garden-land-plant-line.mjs`、`work/garden-plant-fill.mjs`、`work/garden-plant-land-group.mjs`、`work/garden-plant-context.mjs`、`work/garden-land-refresh-line.mjs`、`work/garden-state-items.mjs`、`work/garden-state.mjs`、`work/garden-state-merge-world.mjs`、`work/fml-land-state.mjs` 及 `work/garden-state.plant.test.mjs` 等旧测试。旧文档/测试的实机结论一律视为二手证据。通用底线见同目录 `cross-cutting-rules.md`。本文只写土地资产本身；水滴来源见 `garden-water-and-waterwheel.md`，分享/领奖见对应文档。

## 1. 玩法是什么

【旧行为】花园的土地是 gardening 的基础资源：空地播种（消耗花种与水/浇水成本）、对已播土地浇水、成熟后收获（获得花与经验等），以及为公会/家族玩法中的土地（`fmlLand`）单独成熟收获、在配置窗口内刷新土地状态。旧程序把土地相关逻辑拆成一条主循环线：

- `work/garden-land-plant-line.mjs`：收获（单块/批量、含经验守卫）、免费催熟、浇水（单块/批量/整组）、播种（单块/批量、整组、立即补空）。
- `work/garden-land-refresh-line.mjs`：显式刷新土地与 `fmlLand` 状态快照。
- `work/garden-state-items.mjs` 的 `summarizeLand`：从同步包派生行、空/熟/生长中集合；`work/garden-state.mjs` 汇总成推荐（`harvestLandIds`、`emptyLandIds` 等）。
- `work/fml-land-state.mjs`：公会土地的等级/数量/成熟判定辅助（界面与心跳线共用）。

## 2. 自动化范围与非目标

**范围内（新实现计划）**：依据服务端同步包派生可收获、可浇水、可补种的土地；成熟收获（受单轮上限与经验守卫约束）；给已播种未浇水的土地浇水；空地上补种自有无库存缺口的花种；公会土地在扫描到期后拉取状态并对已确认成熟的地块发起收获。

**非目标**：
- 不计算、不加速游戏过程，不改本地时钟伪造成熟；成熟只认同步包字段与本机时间对 `nextTime` 的比较，且时间不可信时只读。
- 不做付费催熟、付费刷新、道具加速（旧"免费催熟"是否真免费【待实机确认】，见第 5 节）。
- 不自动购买花种、不消耗金币/元宝/水滴以外的付费资源来补库存（购买属于商店玩法，本文只消费已有花种库存）。
- 不做偷菜、访客、公会捐献等外围玩法；不读写奖励分享（见分享/视频文档）。

## 3. 要求与限制

| 编号 | 要求或限制 | 级别 | 依据 |
|---|---|---|---|
| L-01 | 土地状态只从同步包派生：`state === 3`，或 `state === 2` 且 `nextTime` 可解析且不晚于当前时刻，才算成熟；无条目、空对象、`state` 缺失或 `0` 算空地；其余为非空生长中 | 必须 | `work/garden-state-items.mjs`（`summarizeLand`） |
| L-02 | 行按 `landId` 数值升序排列；集合成员来自权威同步，不从本地缓存补出不存在的土地 | 必须 | `work/garden-state-items.mjs`、`work/garden-state.mjs` |
| L-03 | 收获目标只取当前权威状态的成熟地块列表（`recommendation.harvestLandIds`），不收获未成熟地块、不凭 `flowerId` 猜测成熟 | 必须 | `work/garden-land-plant-line.mjs`（`harvestMatureLands`） |
| L-04 | 【旧行为】收获逐块调用 `gs.usrLand.harvest { landId }`；`options.maxHarvestCount` 存在时取成熟列表前 `floor(maxHarvestCount)` 个，`0` 则一块也不收；未传时旧实现会收完全部成熟地块 | 记录 | `work/garden-land-plant-line.mjs` |
| L-05 | 【新实现要求】每轮收获必须有调用方传入的正整数上限，不得沿用"不传即全部"；默认单轮上限由新实现配置给出并在实机验证后定稿（初值不超过 16） | 必须 | 通用规则"单轮上限"；旧默认无上限属【新实现不得直接继承】 |
| L-06 | 收获前必须先通过经验动作守卫（传入土地快照作为 `experienceActionEvidence.land`）；守卫拒绝时立即停止本轮后续收获，不再发任何收获请求 | 必须 | `work/garden-land-plant-line.mjs`；经验守卫细则见经验域文档 |
| L-07 | 单块失败（业务 `errMsg`）只跳过该块并记录，不重复请求同一块；异常分类按引擎错误分类重试/停 | 必须 | `work/garden-land-plant-line.mjs` |
| L-08 | 浇水只面向已播种未成熟的地块（旧代码以 `state === 1` 判定待浇水）；空地、已熟地不浇水 | 必须 | `work/garden-land-plant-line.mjs`（`waterSeededLands`、`isSeededLandRow` 类判定） |
| L-09 | 浇水优先批量接口 `gs.usrLand.water { landIds }`；批量业务失败时降级为逐块 `gs.usrLand.water { landId }`，同轮不重复对同一块调用两次 | 必须 | `work/garden-land-plant-line.mjs` |
| L-10 | 浇水/播种前必须确认水滴余额足够且为预留浇水留出余量；余额不足只等待补水（`waiting-water-for-fill`/`no-water-for-plant`），不发请求 | 必须 | `work/garden-plant-context.mjs`、`work/garden-plant-fill.mjs` |
| L-11 | 播种只使用已有花种库存（按 itemId 计数的背包同步），库存为 0 的候选不种；不得自动购买种子 | 必须 | `work/garden-plant-fill.mjs`、`work/garden-plant-land-group.mjs` |
| L-12 | 批量播种走 `gs.usrLand.plant { landIds, flowerId }`，单块走 `gs.usrLand.plant { landId, flowerId }`；同一组土地目标花必须一致，出现 `mixed-land-group-flower` 时跳过补种 | 必须 | `work/garden-plant-land-group.mjs`、`work/garden-land-plant-line.mjs` |
| L-13 | 同组补种受"同熟窗口"约束：窗口 `60000` ms（60 秒），超出窗口（已有或预测的成熟时间跨度）时跳过补种，理由 `existing-land-group-mature-window-exceeded` / `predicted-land-group-mature-window-exceeded` | 必须 | `work/garden-plant-land-group.mjs` |
| L-14 | 分组尺寸为 `16`，固定编号起始 `1001`（`landId >= 1001` 按编号段分组，否则按排序后的行下标每 16 个一组） | 建议（规则本身记录） | `work/garden-plant-land-group.mjs`（`PLANT_LAND_GROUP_SIZE`、`PLANT_LAND_GROUP_BASE_ID`） |
| L-15 | 立即补空（`PLANT_FILL_EMPTY_IMMEDIATE`）只对已空出的地补种，且水滴预算为 `floor(water / 2)`，另一半保留给现有在种地块浇水；不满足则等待补水 | 必须 | `work/garden-plant-fill.mjs`、`work/garden-plant-context.mjs` |
| L-16 | 免费催熟只调用 `gs.usrLand.speedUpFree {}`（无参数），且仅在 `state === 2`、`0 < nextTime - now <= 阈值`（默认 `59000` ms，上限 `60000`）时触发；`AUTO_SPEEDUP_FREE=0` 可关闭 | 必须 | `work/garden-plant-land-group.mjs`（`getFreeSpeedUpThresholdMs`）、`work/game-defaults.mjs` |
| L-17 | 【待实机确认】"免费催熟"名称只能证明接口名与无参调用；其是否有每日次数、是否消耗道具、是否受经验守卫限制，新实现未验证前不得默认开启 | 不得（默认开启） | 旧源码仅见接口名；新规则"新实现默认关闭未验证写动作" |
| L-18 | 公会土地收获只对已确认成熟的地块发 `gs.fmlLand.harvest { landIds }`；进入公会土地用 `gs.fml.enter`；扫描间隔不短于 `900000` ms（15 分钟，`AUTO_FML_LAND_SCAN_INTERVAL_SECONDS`） | 必须 | `work/game-defaults.mjs`、`work/fml-land-state.mjs`、`work/automation-game-contract.mjs` |
| L-19 | 公会土地估算成熟（依据 `work/fml-land-state.mjs` 的等级/时间配置）在未与服务器计数核对前不得单凭估算发收获；`gs.fmlLand.harvestAll` 已声明但旧土地线优先使用 `harvest { landIds }`，新实现不默认启用 `harvestAll` | 必须 | `work/automation-game-contract.mjs`、`work/garden-land-refresh-line.mjs` |
| L-20 | 显式刷新 `gs.usrLand.refresh {}` 只在需要判断"刷新能否补水/补资产"时发起（旧代码 `shouldRefreshLandForPotentialWaterAuthority`），不是每次轮询无条件调用；刷新受读取节流与最小间隔约束 | 必须 | `work/garden-land-refresh-line.mjs` |
| L-21 | 任何写回包不能直接整包覆盖本地状态：同步合并按土地 `landMap` 与公会 `fmlLand` 子字段增量合并（稀疏更新不得清空未出现的地块） | 必须 | `work/garden-state-merge-base.mjs`、`work/garden-state-merge-world.mjs`、`work/garden-state.sparse-sync.test.mjs` |
| L-22 | 收获/浇水/播种回包必须经回执关联并观察到权威状态变化（对应地块状态/数量/库存变化）才可记 `Confirmed`；回包 `ok` 或本地合并值变化不等于最终成功 | 必须 | 通用规则第 5 节；旧代码仅合并响应值属【旧行为】 |
| L-23 | 停止/暂停后不再发新的种植、浇水、收获、刷新写请求；已派发的只做回执与观察收尾 | 必须 | 通用规则 |
| L-24 | 读取轮询不得按旧 `FML_LAND_SCAN_INTERVAL_SECONDS` 之外更短间隔外推为生产值；首次扫描（无 `lastScanAtMs`）视为到期是旧行为，新实现需保留读取节流 | 必须 | `work/fml-land-state.mjs`、`work/heartbeat-line.mjs` |

## 4. 协议与数据

| 用途 | 接口 | 参数（来自旧源码） | 回包处理 |
|---|---|---|---|
| 空地播种（单块） | `gs.usrLand.plant` | `{ landId, flowerId }`，均为正整数 | 合并土地/背包同步；以权威观察确认 |
| 空地播种（批量） | `gs.usrLand.plant` | `{ landIds: number[], flowerId }` | 同上；业务失败降级单块 |
| 浇水（单块） | `gs.usrLand.water` | `{ landId }` | 合并；水滴计数以权威刷新为准（见水文档） |
| 浇水（批量） | `gs.usrLand.water` | `{ landIds: number[] }` | 同上 |
| 收获 | `gs.usrLand.harvest` | `{ landId }`，附带经验动作证据快照 | 合并；经验守卫拒绝即停 |
| 免费催熟 | `gs.usrLand.speedUpFree` | `{}`（无参） | 合并；免费性待确认 |
| 刷新土地 | `gs.usrLand.refresh` | `{}` | 回包视为一次服务端快照（可照亮水滴权威规则） |
| 进入公会土地 | `gs.fml.enter` | 无业务参数（字面量接口） | 合并 `fmlLand` 子状态 |
| 公会土地收获 | `gs.fmlLand.harvest` | `{ landIds: number[] }` | 合并 `fmlTot` 子字段 |
| 公会土地一键收获（未启用） | `gs.fmlLand.harvestAll` | 已在接口表声明 | 新实现不默认调用 |

**关键同步字段**（旧源码消费）：`usrLandTot.usrLand.landMap[landId]` 下 `state`、`flowerId`、`lvl`、`harvestCnt`、`nextTime`（ISO 时间字符串）；`usrTot`（或 `$usrTot`）的 `data.bag`/`data.itemMap`/`usr.bag`/`usr.itemMap`/`bag`/`itemMap` 作为背包与花种库存来源；公会侧 `fmlLand` 相关 `landMap`/`chgLandMap` 字段经 `work/garden-state-merge-world.mjs` 合并。`work/garden-state-items.mjs` 的 `getBag`/`getItemCount` 给出旧读取优先级。

**派生模型**：`summarizeLand(sync, nowMs)` → `{ total, empty[], mature[], growing[], rows[] }`；`rows[]` 每项含 `landId, flowerId, state, lvl, harvestCnt, nextTime, mature, empty`。上层推荐对象含 `harvestLandIds`、`emptyLandIds`（见 `work/garden-state.mjs`）。时间来源：`work/garden-action-time.mjs`/`work/garden-state-time-status.mjs` 提供本机时间与时间权威快照。

## 5. 默认值、开关、依赖与排序

| 开关/常量 | 旧默认 | 位置 | 新实现默认 |
|---|---|---|---|
| `AUTO_HANDLE_FML_LAND` | 开启（`!== "0"` 才启用） | `work/heartbeat-line.mjs`、`work/garden-land-refresh-line.mjs` | 关闭，待实机与清零验证后开放 |
| `FML_LAND_SCAN_INTERVAL_SECONDS` | `900`（最小 `60`） | `work/game-defaults.mjs`、`work/fml-land-state.mjs` | 保留 900；只影响扫描调用频率 |
| `AUTO_WATER` | 开启（`=== "0"` 关闭） | `work/garden-land-plant-line.mjs` | 关闭，验证后按水位门限开启 |
| `AUTO_SPEEDUP_FREE` | 开启（`=== "0"` 关闭） | `work/garden-land-plant-line.mjs` | 关闭（免费性未证，见 L-17） |
| `FREE_SPEEDUP_SECONDS` | `59`（范围 `1..60`，默认阈值 = 59×1000 ms） | `work/game-defaults.mjs`（`getFreeSpeedUpThresholdMs`） | 验证后取 59，且不得大于 60 |
| `PLANT_FILL_EMPTY_IMMEDIATE` | 开启（`DEFAULT = true`） | `work/game-defaults.mjs` | 验证后决定；开启时强制半水预算 |
| `PLANT_WATER_REFILL_THRESHOLD` | `16`（最小 `1`，旧用于判断水滴补充阈值） | `work/game-defaults.mjs` | 与水滴文档的阈值保持单一事实来源 |
| 同组成熟窗口 | `60000` ms | `work/garden-plant-land-group.mjs` | 保留 |
| 单轮收获上限 | 旧：可选，不传=全部；每轮 `HARVEST_MATURE_MAX_COUNT` 未见硬上限 | `work/garden-land-plant-line.mjs` | 新实现必须显式上限（见 L-05） |

**依赖与排序**（旧主循环中的相对顺序，`work/garden-land-plant-line.mjs` 及相关行）：先做水滴/资产权威刷新（`garden-land-refresh-line.mjs`、`garden-waterdrop-authority.mjs`，见水文档）→ 经验守卫检查 → 收获成熟地（收益最高，先释放空地与可能的水滴）→ 空地播种/补种 → 给未浇水地浇水（或按旧行内顺序浇水后补种；不同入口顺序不同，新实现需统一为：收获 → 浇水 → 补种，并在计划中写明）→ 临近成熟走免费催熟判定。种子选择：旧立即补空按自有库存与推荐花优先级挑种；同组已有在种花优先沿用（`existing-land-group`），否则缓存/目标/推荐依次回退（`work/garden-plant-land-group.mjs` 的 `resolvePlantLandGroupFlower`）。

## 6. 失败、恢复、幂等

- **单块失败**：业务回包带 `errMsg` 时旧代码记录并继续下一块；新实现记该块本轮失败，不重发，下一次轮次依据新的权威状态重新判定。
- **批量失败降级**：`water`/`plant` 批量业务失败才降级单块；若批量结果不确定（超时/断线），不得降级重发（可能已执行），转不确定并只观察。
- **经验守卫阻断**：遇到经验动作阻断错误立即停止当轮剩余收获，保留未完成目标，等守卫恢复后下一轮重新评估。
- **回包缺失**：旧代码在 `rsp.value` 缺失时只累加计数并返回，不改本地状态；新实现必须停在 `Uncertain/Dispatched`，等下一次同步/刷新证实，绝不以计数当成功。
- **崩溃恢复**：写前落盘意图；重启后只读同步与账本，不重放未确认请求；同账号只允许一个写者。
- **幂等**：成熟收获天然按 `landId` 一次性；重复收到同一成熟列表时若权威尚未更新，不发第二次收获。浇水/播种同理：仅在权威状态仍显示"未浇水/空地"且无在途动作时发起。
- **稀疏同步**：合并器不能把未出现的土地当成空地或删除；空判定以服务器明确给出的空对象/缺 `state` 为准，缓存陈旧时先刷新。

## 7. 在 Synvanta 里的纯 C# 落点（计划）

以下均为**计划**，当前尚未实现：

- `MyGardenWorld.Domain`（游戏工程内纯 C# 模块）：`LandRow`、`LandState` 枚举（Empty/Growing/Mature）、`LandBoard` 纯函数派生（等价 `summarizeLand`）；`PlantGroupPolicy`（16 块/60 秒窗口/同花约束/`floor(water/2)` 预算）；`SeedChoicePolicy`。
- `MyGardenWorld.Protocol`：土地读写接口的请求/响应 DTO 与编解码；接口名白名单常量（上表逐一登记）。
- `MyGardenWorld.Actions`：`HarvestMatureLandsAction`、`WaterSeededLandsAction`、`PlantEmptyLandsAction`（含立即补空策略）、`SpeedUpFreeAction`、`FmlLandHarvestAction`；每个动作声明前置条件、参数来源、受影响路径、验证规则。
- `MyGardenWorld.Verifiers`：`HarvestVerifier`（目标 `landMap[landId]` 状态从成熟变为空/新态且数量或背包变化）、`WaterVerifier`、`PlantVerifier`（地块 `flowerId` 与状态变化、种子库存扣减）。
- 依赖引擎侧（尚在引擎规划）：动作槽、耐久意图日志、验证器注册、错误分类。不得为土地私改引擎核心。
- 测试：移植 `work/garden-state.plant.test.mjs`、`work/garden-state.sparse-sync.test.mjs` 的边界（空对象、缺 `state`、`state===2` 且到期即成熟、时钟回拨）为纯函数单测。

## 8. 验收要求

以下为**新实现**的验收条目（可测试，不引用旧函数调用）：

1. **派生正确性**：给定同步样例，`state=3` 为成熟；`state=2` 且 `nextTime <= now` 为成熟；`state=2` 且未来 `nextTime` 为生长中；无条目/空对象/`state` 缺失或 0 为空地；`flowerId` 缺失按 0 且不猜测。
2. **不越权**：成熟集合为空时收获动作不产生任何请求；空地或已熟地不进入浇水目标；未通过经验守卫时收获请求数为 0。
3. **单轮上限**：传入 `maxHarvestCount=N`（或新配置上限）时，单轮收获请求数不超过 `N`，且严格按 `landId` 升序处理。
4. **批量降级**：构造批量浇水业务失败回包 → 恰好转为逐块请求且每块最多一次；构造批量超时 → 不产生任何单块补发请求，动作停在不确定。
5. **同组窗口**：同组在种花的预计成熟时间跨度超过 60 秒时，不产生补种请求，记录对应窗口阻断理由；混合目标花同组不发请求。
6. **水预算**：水滴为 0 或不足（浇水预留后）时，播种请求数为 0；立即补空时新播种花费不超过 `floor(water/2)`。
7. **免费催熟阈值**：`nextTime - now` 为 0、负数或大于阈值（默认 59000 ms / 配置 60 秒内）时均不发 `gs.usrLand.speedUpFree`；新实现默认关闭该动作，开关关闭时请求数为 0。
8. **稀疏合并**：只含单块更新的同步包合并后，其它土地行保持不变；不新增不存在的行。
9. **公会土地**：未到扫描间隔不调用 `gs.fml.enter`；没有确认成熟的地块不发 `gs.fmlLand.harvest`；默认不调用 `gs.fmlLand.harvestAll`。
10. **失败与恢复**：模拟回包丢失后进程重启，新进程只读状态、不重发该收获；写入意图日志在发送前已耐久落盘。
11. **串行与停止**：同一账号任意时刻至多一个在途写动作；停止标志落盘后重启不发起新种植/浇水/收获。
12. **默认关闭**：未完成新程序真实验证前，所有土地方位写动作默认关闭，开关只有一个事实来源且控制台显示与运行行为一致。

## 9. 未验证与待确认

- **"免费催熟"的真实代价与次数上限**：旧代码只证明接口名 `gs.usrLand.speedUpFree` 无参调用与 59 秒阈值；是否免费、每日几次、是否与经验守卫交互均【待实机确认】。未验证前新实现不得默认开启。
- **浇水成本的具体数值**：旧代码以同步包的水滴余额与预留规则判定"够不够"，但单次浇水/播种消耗量的静态配置未在本文核对；上线前须以权威包中余额变化确认每次扣减量。
- **成熟判定的服务器时钟**：`nextTime` 与本机 `now` 比较依赖时钟可信；旧实现有 `time-authority.mjs` 提供快照，新实现如何消费时间权威待引擎侧设计确认。
- **`gs.fmlLand.harvestAll`**：接口在旧表声明，但土地线是否曾在任何开关下调用、服务端是否要求全部成熟，未核实；新实现默认不调用。
- **公会土地估算逻辑**：`work/fml-land-state.mjs` 的估算成熟计数与服务器 `matureFlwCnt` 的优先关系仅部分核对，阈值与等级表来自游戏配置包，版本 541.0.24 的配置是否一致【待实机确认】。
- **旧主循环中浇水与播种的确定顺序**：不同入口（常规轮询与立即补空）旧实现顺序不完全一致，新实现统一顺序为本文第 5 节的计划，需产品/测试确认。
- **旧实现所有默认开启结论（`AUTO_WATER`、`AUTO_SPEEDUP_FREE`、`PLANT_FILL_EMPTY_IMMEDIATE`、`AUTO_HANDLE_FML_LAND`）**：只是旧代码默认值与旧测试/旧文档声称，新程序未实机验证，全部【待实机确认】且新实现默认关闭。

## 8.2 浇水/播种/免费催熟尝试持久化链（round353）

- `MyGardenWorld.Rules/GardenLand/GardenLandActionAttemptRules`（Water/Plant/SpeedUpFree 三动作统一账本；Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；每 (dayKey, action, landId) 至多一次尝试，拒绝/未知锁定不重试当日；播种记录 flowerId、浇水/免费催熟 flowerId=0；上限 500（达上限时 Reserve 失败关闭拒绝，不截断丢弃既有锁））+ `GardenLandActionAttemptCodec`（严格 v1 JSON，8 字段）+ `MyGardenWorld.Game/GardenLand/GardenLandActionAttemptFileStore`（原子写/ExclusiveLease，错误 garden-land-action-attempt-file-lock-busy/unavailable）+ `GardenLandActionAttemptCoordinator`（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `GardenLandActionAttemptHostComposition`（仅配置与存储单例）。17 新测试；完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1488 通过/0 失败。满足 L-09/L-12/L-16 写前耐久意图；确认只接受调用方声明的权威土地状态证据（L-15）。仍不发送。

## 8.1 收获尝试持久化链（round351）

- `MyGardenWorld.Rules/GardenLand/GardenLandHarvestAttemptRules`（Reserved→Pending→Confirmed/LockedUnknown/Rejected 五阶段；每 (dayKey, landId) 至多一次尝试，拒绝/未知锁定不重试当日；严格递增 ID、landId>0、sent>=0；上限 500（达上限时 Reserve 失败关闭拒绝，不截断丢弃既有锁））+ `GardenLandHarvestAttemptCodec`（严格 v1 JSON，6 字段）+ `MyGardenWorld.Game/GardenLand/GardenLandHarvestAttemptFileStore`（原子写/ExclusiveLease，错误 garden-land-harvest-attempt-file-lock-busy/unavailable）+ `GardenLandHarvestAttemptCoordinator`（Reserve/MarkPending/MarkConfirmed/MarkLockedUnknown/MarkRejected，租约忙 Unavailable，写后回读验证）+ Host 组合 `GardenLandHarvestAttemptHostComposition`（仅配置与存储单例）。18 新测试；完整 MyGardenWorld.slnx Release 构建 0 警告 0 错误、全测试 1454 通过/0 失败。仍不发送：确认只接受调用方声明的权威土地状态变化（L-22），拒绝分类含 GuardBlocked（L-06）与 LandNotMature（L-03）。

## 当前实现进度（round101）

- 已落地纯Rules `GardenLandStateRules.Summarize`（只针对调用方解码的数值状态/到期毫秒）：state3或state2且到期<=now为成熟；null/0为空；其它/未来/时间未知为生长；unknown rows或无效行/时钟整结果fail-closed，输出按landId升序与互斥成熟/空/生长集合。3新测试；本轮完整Rules475+Game109实际通过=584。
- 未实现：raw同步字段/ISO时间解析、权威推荐/新鲜度、收获预算/经验守卫/服务端结果、浇水/播种/补空/分组/窗口/水滴库存、冷却/重试/账本/意图/回执/Game/Host/发送器/实机。仅有只读分类起点，不表示任何土地动作可执行或授权。
- round102 增补：纯 `GardenLandSelectionRules`：收获需调用方显式上限1..16且有效成熟汇总才取前N候选（无成熟为accepted空，坏上限/汇总拒）；浇水仅State精确1的原始行，排除未来/时间未知/熟/空。2新测试；本轮Rules完整477+Game109实际通过=586。16为初始纯上限非实机定稿，不执行经验守卫/水滴余额/请求/冷却/重试/账本/Host/发送，不是动作授权。
- round103 增补：`GardenLandSyncInputReader.Read(JsonNode?)` 严格只读canonical `$usrLandTot.usrLand.landMap`，数值状态/正规范landId/state缺失null作空，坏行整失败；仅state2的字符串nextTime按Invariant/UTC假设尝试ISO类解析，未解析/非字符串不推断到期。3新Rules测试；本轮完整Rules480+Game109实际通过=589。仅已物化JsonNode、非原始JSON重复键检查、ISO近似语义和时钟可信未实机确认；不授权动作，经验/水滴/请求/持久/Host发送仍全缺。
- round104 增补：纯 `GardenLandHarvestGuardedSelectionRules` 在有序有限候选上逐块消费调用方给的ExperienceGuardDecision：仅精确Allowed继续，首次Blocked/未知值立刻停后续并保留之前允许候选及Stopped/GuardReason；guard缺失/返回null/异常或坏上限/汇总整体失败空候选。3新Rules测试；本轮完整Rules483+Game109实际通过=592。未估经验/取真实evidence/执行收获或预算；Accepted/候选不是授权，无Host发送。
- round105 增补：`GardenLandSyncInputReader.ReadJson(string?)` 在物化前递归拒重复属性（json-duplicate），空白/坏语法/错shape严格失败空行，再复用canonical Read。2新Rules测试；本轮完整Rules485+Game109实际通过=594。仅已解码string不验证原始字节/网络完整性，仍无真实时钟权威/经验/土地动作/持久意图/Host发送。
- round106 增补：纯 `GardenLandFreeSpeedUpRules` 默认关闭/阈值59000最大60000，仅显式开启且有效state2未熟行、正NextTime、now>0、0<剩余<=阈值时给时机候选，not eligible不自动请求；3新Rules测试；本轮完整Rules488+Game109实际通过=597。不证明免费或每日次数/道具/经验/到账，无实际speedUpFree动作/账本/回执/Host/发送，默认仍关闭。
- round107 增补：Game 只读 `GardenLandHarvestPreflight` 串联严格raw JSON输入、数值到期分类与显式上限/调用方经验决策筛选，输出分开的Evaluated/Summary/Selection；坏输入/时钟不评估，guard拒绝只保留此前候选并停后续，Evaluated不等于可收获。3新Game测试；本轮完整Game112通过（109+3）+上轮Rules488证据=600。仅合成组合，无真实同步/经验证据/实际收获/Host发送或账本。
