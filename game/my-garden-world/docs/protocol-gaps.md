# 协议缺口清单（Phase 1 只读同步）

> 状态：**blocked**。下列每一项都缺少可核实的证据；生产代码对它们一律 fail-closed（恒抛 `ProtocolGapException`，退出码 4），不得猜测字段、默认值或形状。`sync` 仅在假服务器 harness 中可验证，不能连接真实游戏服务器。

## 网关登录（`UnverifiedGatewayLoginClient`）

- `gw.index.login` 请求体：渠道/账号标识字段与请求体形状。
- `gw.index.getGsInfoList` 请求体与 `gsInfoList` 条目形状。
- 网关响应中的 token 字段名与过期语义。
- WebSocket 端点选择：由网关响应按区服索引推导 host/port 的规则。

## `gs.index.login`（`UnverifiedLoginArgumentFactory`）

- 参数字段：`gsInfo` 形状、`aid`、`device info`。
- `session1` 的生成规则。
- `pack/init` uuid 的签发与生命周期。

## `gs.usr.lazySync`

- 解码所依赖的 schema：仅当 schema 文件已编译且 `expectedProtocolVersion` 恰为 `mygarden.sync.v1` 时才放行；未知 schema、非对象解码值一律 `UnsupportedSchema`，不写快照。

## `lastGsIdx`

- 区服索引取自网关登录返回的 `acc.lastGsIdx`；缺失或非正数必须拒绝启动，不得以默认 730 猜测。

## 历史依据

- 旧仓库 `xjskp-sync-multi` 本地无副本（未找到），无法以旧源码核实上述形状；保持 blocked 直到有确证证据。

## 解除条件

每项缺口需要来自真实服务器的抓包或可核实字段证据，逐项补证后单独改生产实现并加 harness 测试；在此之前 `sync` 的生产路径恒以协议缺口退出。
