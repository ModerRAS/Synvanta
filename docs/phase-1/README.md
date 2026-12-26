# Phase 1 · 工程骨架阶段报告

> 状态：**已完成，等待审核**。Phase 2（Observation / State 基础设施）尚未开始。

## 1. 阶段结论

已建立可运行、可测试、可优雅停止的 .NET 10 Solution 骨架，并为后续 Observation、State、Action 等模块保留清晰且受测试保护的依赖边界。本阶段没有实现状态投影、观察、行动或持久化行为，也没有接入任何真实游戏。

## 2. 交付物

| 交付 | 位置 |
| --- | --- |
| 架构与接口说明 | [runtime-design.md](runtime-design.md) |
| Solution、构建与包版本 | `Synvanta.Automation.slnx`、`global.json`、`Directory.Build.props`、`Directory.Packages.props`、`.editorconfig` |
| Contracts（时间、时钟、生命周期与健康） | `src/Synvanta.Automation.Contracts/` |
| Runtime（选项校验、健康监控、监督器、后台任务、取消传播） | `src/Synvanta.Automation.Runtime/` |
| Host（DI 组合根、配置、日志、CLI） | `src/Synvanta.Automation.Host/` |
| 其余模块骨架（仅项目边界，无业务代码） | `src/Synvanta.Automation.Core/`、`src/Synvanta.Automation.Persistence.Sqlite/`、`src/Synvanta.Automation.FakeAdapter/`、`src/Synvanta.Automation.Simulation/` |
| 架构测试 | `tests/Synvanta.Automation.Architecture.Tests/` |
| 集成与基础测试 | `tests/Synvanta.Automation.Integration.Tests/` |
| 共享测试辅助 | `tests/TestSupport/RepositoryRoot.cs` |

## 3. 如何运行

环境：.NET SDK `10.0.301`（`global.json` 固定；本机 `dotnet --version` 为 10.0.301）。以下命令均在仓库根目录执行。

```powershell
# 构建（Release；警告视为错误）
dotnet build Synvanta.Automation.slnx -c Release --no-incremental

# 全量测试（Debug/Release 均可；--no-build 要求先构建对应配置）
dotnet test Synvanta.Automation.slnx -c Release --no-build

# 启动、就绪、运行 0.5 秒后优雅停止（便于脚本/冒烟验证）
dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- run --run-for 00:00:00.500 --health-interval 00:00:00.100

# 默认运行到 Ctrl+C / SIGTERM；查看帮助与版本
dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- run
dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- --help
dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- --version
```

退出码：`0` 优雅结束；`1` 运行失败；`2` 配置无效；`64` 命令用法错误。配置项、别名、配置优先级和日志事件见 [runtime-design.md](runtime-design.md) 的 §5–§6。

## 4. 实际验证结果（2026-12-26，Release）

| 检查 | 命令 | 实际结果 |
| --- | --- | --- |
| 环境 | `dotnet --version`、`dotnet --list-runtimes` | SDK `10.0.301`；可用的 .NET 10 运行时包含 `10.0.1`、`10.0.9` |
| 干净构建 | `dotnet clean Synvanta.Automation.slnx -c Release` 后执行 `dotnet build Synvanta.Automation.slnx -c Release --no-incremental` | **成功**，`0` 个警告、`0` 个错误；9 个项目全部编译（7 生产 + 2 测试） |
| 全量测试 | `dotnet test --solution Synvanta.Automation.slnx -c Release --no-build` | **54 通过 / 0 失败 / 0 跳过**；Architecture.Tests `9`、Integration.Tests `45`（含 FsCheck 属性测试） |
| CLI 冒烟 | `dotnet run --project src/Synvanta.Automation.Host -c Release --no-build -- run --run-for 00:00:00.500 --health-interval 00:00:00.100 --instance-name phase1-smoke` | **退出码 0**；stdout 依次出现 `runtime.starting`、`runtime.ready`、`runtime.auto-stop`、`runtime.stopping`、`runtime.stopped` |
| 配置失败路径 | Integration.Tests 中非法健康周期/实例名/格式错误时长；CLI 进程用例 | 在启动前抛出 `OptionsValidationException`；CLI 返回 **2**，stderr 列出字段错误 |
| 手工配置冒烟 | 从仓库根目录启动 Host：环境变量 `Runtime__InstanceName=cwd-env-test`；`--Runtime:InstanceName=colon-style --run-for ...` | 两者均 **退出码 0**，日志中的实例名与配置一致，且不依赖当前工作目录查找 `appsettings.json` |
| 文档链接 | 相对链接与页内锚点静态检查 | 全部有效（结果记录在提交前的静态检查中） |

测试覆盖的具体行为：

- **生命周期与健康**：构建后为 `Created`；`StartAsync` 后为 `Ready/Healthy` 且 `IsLive=true, IsReady=true`；`StopAsync` 后为 `Stopped/Unhealthy` 且 `IsLive=false, IsReady=false`；状态事件顺序 `Starting → Ready → Stopping → Stopped`；任意就绪检查未通过时不会伪造 `IsReady`。
- **后台心跳与取消**：`Background_heartbeat_uses_injected_clock_and_stops_on_cancellation` 用 `ManualClock` 验证心跳只经 `IClock`、停止后不再产生更新。
- **运行时长自动停止**：`Host_with_run_duration_stops_automatically` 与 CLI 子进程用例验证到期调用 `StopApplication` 并正常退出 0。
- **配置校验**：`RuntimeOptionsValidator` 的默认值/边界/非法值测试；`FsCheck.Xunit.v3` 属性 `Shutdown_timeouts_in_valid_whole_second_range_are_accepted`（MaxTest=200）验证 1–300 秒任意整秒值通过；非法绑定在启动前失败。
- **CLI**：`HostCliProcessTests` 以独立 `dotnet` 子进程验证 `run --run-for` 的退出码与生命周期日志、`--help`/`run --version` 与 `--version`、非法配置退出码 2、未知命令退出 64。
- **架构**：项目图、包白名单、唯一 Exe、程序集引用边界、无松散类型/游戏字段、无可变静态状态（测试位于 `tests/Synvanta.Automation.Architecture.Tests/`）。

测试套件通过 Microsoft Testing Platform 运行（xUnit v3 4.0.4）；`dotnet test Synvanta.Automation.slnx ...` 与 `dotnet test --solution Synvanta.Automation.slnx ...` 两种写法均实测可用。

## 5. 已知问题与限制

1. **骨架就绪不是业务就绪**：当前 `IRuntimeHealth` 只有 `host.lifecycle` 一项就绪检查。没有数据库、状态一致性、恢复完成检查；Phase 4 前不得把它当作生产就绪探针。
2. **核心模块尚为空**：`Core`、`Persistence.Sqlite`、`FakeAdapter`、`Simulation` 只有项目骨架；没有 Observation/State/Action/Verification、SQLite schema、Fake 世界、Recovery、Scheduler 或 Replay 实现。
3. **没有真正的业务后台任务**：仅有健康心跳与运行时长计时；没有轮询、命令串行队列、出站请求、Outbox 或审计写入。
4. **操作系统信号未做端到端自动化**：Ctrl+C / SIGTERM 依赖 Generic Host 控制台生命周期；自动化覆盖的是 `IHost.StartAsync/StopAsync`、`StopApplication` 与 `RunDurationService` 同一停止路径。Windows 控制台 Ctrl+C 的真实信号注入未单列测试。
5. **测试项目未全部建立**：目前 `Architecture.Tests` 与 `Integration.Tests`；`Core.Tests`、`Persistence.Tests` 在出现对应代码的 Phase 2 建立，避免空测试项目。
6. **运行时长选项不是调度器**：`--run-for` 只用于可重复的运行冒烟；不保存计划、不恢复，不实现定时触发或重复触发保护。
7. **Host 的配置启动校验与 DI 校验有意重复**：首轮读取用于在构建前快速失败并绑定 `HostOptions.ShutdownTimeout` 的配置校验；`HostOptions.ShutdownTimeout` 最终由 DI 中的 `IOptions<RuntimeOptions>` 配置，构建后的 `IOptions<RuntimeOptions>` 与 `ValidateOnStart` 再经 DI 校验，以确保后续替换配置源时仍受保护。
8. **阶段内对 Phase 0 测试技术栈的调整**：xUnit v3 4.0.4 采用 Microsoft Testing Platform，不再需要 VSTest runner 包；`Microsoft.NET.Test.Sdk`、`xunit.runner.visualstudio` 未列入实际依赖。这是工具链落地差异，不影响测试目标。
9. **未识别的 CLI 开关不会报错**：配置系统把未知 `--key` 当作普通配置项保存并忽略；误拼参数可能静默回到默认值。当前可通过 `--help` 核对选项；更严格的选项白名单将在 CLI 扩展时评估。

## 6. 未完成事项

- Phase 2：Observation Pipeline、Normalizer、State Core、State Repository、SQLite 事务、Audit。
- Phase 3：Action 状态机、Action Runtime、严格串行槽位、Preconditions、Verification 与 Fake 完整生命周期。
- Phase 4：Recovery Manager、Checkpoint、Replay、Scheduler、真实子进程崩溃与故障注入测试。
- Phase 5：系统级验证、全量架构依赖检查、并发压力、长稳运行与最终验收演示。
- 以上均未提前实现；Phase 1 结束等待用户审核后再进入 Phase 2。

