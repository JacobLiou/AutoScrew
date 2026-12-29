# 数据与追溯（占位 / 与实现对齐）

本文档为 [doc/Design.md](../doc/Design.md) 与上位机实现之间的**追溯字段锚点**。MES 最终字段以公司 IT 规范为准；变更时先更新本文再改 `IMesClient` / `LockJobResultPayload` / 出站队列表结构。

## 出站与幂等

- 出站表：`outbox_uploads`（`IdempotencyKey` = `{SerialNumber}:{CompletedAt:O}` 草案，可按 IT 要求替换为 GUID 或 MES 分配键）。
- 重传：后台 `OutboxMesRetryHostedService` 周期调用 `IMesClient.UploadResultAsync`。
- 数据库迁移：`dotnet ef database update --project src/AutoScrew.Infrastructure --startup-project src/AutoScrew.Hmi`（开发机）；首次运行 HMI 时 `InitializeAutoScrewDatabase` 会执行 `Migrate()`。

## 本地文件（PRD 草案对齐）

- 工作根：`%LocalAppData%\AutoScrew\work\{SN}\`（可通过 `AutoScrew:DataDirectory` 覆盖）。
- 曲线文件：`torque_curve_{positionIndex}_{timestamp}.csv`
- 锁附日志：`lock_log_{timestamp}.json`
- 可选网络镜像：`AutoScrew:OptionalNetworkArchiveRoot`（复制失败不阻塞产线；无凭证，兼容旧配置）。
- **局域网 SN 归档（ProductKey / Fusion / 无 MES）**：`mes-settings.json` 的 `LanShareRoot`（Mes 页可配）→ `{LanShareRoot}\{MAC}\{SN}\`，镜像本地 `work\{SN}`（曲线 CSV、`lock_log_*.json`）。`MAC` 为本机网卡地址规范化名（`AA-BB-CC-DD-EE-FF`）；取不到时用 `UNKNOWN-HOST`。服务账号与口令**不在 HMI 展示**：账号固定于代码；口令为 `AutoScrew:LanSharePasswordAes256`（`aes256:` 密文，用 `tools/EncryptMimsConnectionString` 生成）。连接用 `WNetUseConnection`；失败不阻塞产线。有 LAN 根即镜像，与是否 HTTP MES 无关。
- **产品模板库（V1.2）**：本机编辑工作区 `{HMI.exe 同级}/Templates/{PN}/`（`AutoScrew:TemplateDirectory`，默认 `Templates`）；含 v2 JSON 与背景图；脱机 SN 注册表 `Templates/local-recipes.json`（可选）。
- **ProductKey / 局域网螺钉模板发布（F-05）**：技术员在螺钉模板页「MES 同步」→ 发布到 `{processRoot}/{PN}/template/`（与工艺库 `screws/`、`sequences/` 同级；`processRoot` = `{LanShareRoot}\process` 或 `{DataDirectory}\process`）。扫码加载时本机缺失则从该目录物化到本机 `Templates/{PN}/`。Mock 模式不传送；LegacyHttp 走 `POST api/templates/{pn}/package`。

## 产线 OK/NG 与 Recipe 职责（2026-08-28）

- **ProductKey / 无完整 MES Recipe**：`GetRecipeAsync` 仅返回 PN + 作业台模板路径；**不含**螺钉扭矩工艺。工艺由工艺库 → IEMD-SD 拧紧参数/顺序/来源下发。
- **单钉 OK/NG**：以 IEMD-SD 周期 `IsOk`（`LockHardwareOutcome.DeviceOk`）为准；归档 `ScrewResultDto.Result` / `ErrorCode`（`DEVICE_*`）来自设备报告。
- **上位机 `LockCurveEvaluator`**：曲线 CSV 仍归档；规则不匹配时仅 Warning 日志（advisory），不触发 NgLocked。
- **`local-recipes.json` 的 `screws[]`**：Mock 脱机可选；不参与产线 OK/NG。

## SQLite 实体（Infrastructure）

- `lock_records` / `screw_details` / `error_logs`：表已建；**T-08**：作业完成时 [`SaveLockRecordAsync`](../src/AutoScrew.Application/Abstractions/ILockSessionRepository.cs) 写入 `lock_records` + `screw_details`（`PositionIndex` = 全局位号）。
- **`lock_records` 工位身份（T-25～T-27）**：`HostIp`、`HostMac`（与 `StationId` 一并落库）；历史回顾 Dashboard 只读本机 SQLite，无 HMI 删除。
- `session_checkpoints`：旧单槽断电 checkpoint（兼容迁移源）；新逻辑见 `SnJobMemories`。
- **`SnJobMemories`（按 SN 作业记忆）**：主键 `SerialNumber`；`Status`=`InProgress` / `NgPaused` / `Completed`；`PayloadJson` 复用原 checkpoint 结构（phase、面进度、螺钉状态）；`UpdatedAt` / `CompletedAt`。
  - 未完成或 NG：按 SN upsert 保留；复位会话挂起记忆、不删除。
  - 再扫同一 SN：确认框（阶段 + 已完成/总钉数）后恢复；取消则全新开工并覆盖记忆。
  - 全部成功：`Status=Completed` 保留成功记录，不再作为可恢复项。
  - 已完成 SN 再扫：本工位若 `SnJobMemories.Completed` 或 `lock_records` 命中该 SN，须警告确认；取消则不开工。仅本机 SQLite，跨工位依赖 MES。
  - 启动：提示最近一条可恢复记忆（非 Completed）；拒绝恢复不删记忆。
  - 活跃作业时扫其它 SN：弹框拦截，须先复位。
  - 不含 `_screwRecords` 扭矩/曲线路径（与原先 T-07 一致）。
- `outbox_uploads`：MES 上传重试队列。
- `user_audit_logs`：用户操作审计（仅追加 INSERT，HMI 无删除 API）。
- **`product_template_sync`（V1.2）**：PN、`LocalRelativePath`、`SyncState`（`LocalOnly` / `DownloadedFromMes` / `PendingUpload` / `Synced` / `Failed`）、`LocalFileHash`、`LastMesPullUtc` / `LastMesPushUtc`、`LastError`。

## 用户操作审计（操作员 / 技术员）

- **开关**：`AutoScrew:AuditLogEnabled`（默认 `true`）。
- **JSONL**：`{AuditDirectory}/user-audit-{yyyy-MM-dd}.jsonl`；`AuditDirectory` 为空时使用 `{DataDirectory}/audit`。
- **SQLite 表**：`user_audit_logs`（字段：`Timestamp`、`StationId`、`UserId`、`DisplayName`、`Role`、`Category`、`Action`、`Target`、`Detail`、`Success`、`SerialNumber`）。
- **采集**：登录/登出、页面导航、全局按钮点击、确认框、设置变更、作业台业务动作、技术员配置（模板/设备/拧紧参数）。
- **禁止写入**：口令明文、完整 Modbus 参数块。
- **保留**：现场按 IT 策略备份 `audit` 目录与 `autoscrew.db`；HMI 不提供审计删除入口。

## 作业活动日志（作业台）

- **用途**：作业台右侧「作业日志」——SN 加载、拧紧 OK/NG、翻面、解锁等**操作员可见**流水；与用户审计（`user-audit-*.jsonl`）分离。
- **内存/UI**：`AutoScrew:OperationActivityLogMaxInMemory`（默认 `200`）；新条目插入顶部，超出移除最旧项；`ListBox` 虚拟化渲染。
- **JSONL 全量落盘**：`{OperationActivityDirectory}/operation-activity-{yyyy-MM-dd}.jsonl`；`OperationActivityDirectory` 为空时使用 `{DataDirectory}/activity`。每行字段：`timestamp`、`stationId`、`serialNumber`、`message`。**落盘不受 200 条上限影响**。
- **会话复位**：`ClearRecent` 仅清空 UI 缓冲，已写入 JSONL 的条目保留可追溯。

## 多面产品模板（草案）

- **契约**：[MULTI_SURFACE_TEMPLATE.md](MULTI_SURFACE_TEMPLATE.md)（`schemaVersion: 2`、面 ID、全局/面内位号）。
- **HMI 线框**：[MULTI_SURFACE_UI_WIREFRAME.md](MULTI_SURFACE_UI_WIREFRAME.md)。
- **定稿后**须在本节增补：`screw_details.surface_id`、`local_index`、`global_index` 字段及曲线文件命名；`RecipeBundle` / `LockJobResultPayload` 与 MES 对齐后再改实现。
- **Phase 1（已实现）**：HMI 技术员侧 v2 整包编辑（左树 + 右画板）；`LoadProductAsync` 加载完整产品包。
- **Phase 2（已实现 · 作业台）**：
  - `OperatorSessionController` 多面 runtime（`ActiveSurfaceOrdinal`、按面 `SurfaceCheckpointSurface`）。
  - `SnJobMemories` / checkpoint JSON 含 `activeSurfaceOrdinal` + 每面 `surfaceId` / `progressState` / `screwStates`。
  - 曲线文件仍用 `torque_curve_{globalPositionIndex}_{timestamp}.csv`（global 按 `surfaceOrderThenLocalIndex`）。
  - **MES 待定稿**：`ScrewResultDto` 暂不增加 `surface_id` / `local_index` 上报字段；本地 checkpoint 与 `_screwRecords` 已按 `surfaceId` + `localIndex` 区分。
- **Phase 3（V1.2 · 已实现）**：
  - 本地库：`IProductTemplateLocalStore` → `{TemplateDirectory}/{PN}/{PN}.product-template.json`。
  - 扫码：`IRecipeProvisioningService` — MES recipe + `templatePackageUrl` 下载 zip → 失败则本地 fallback。
  - 技术员保存 → `product_template_sync.PendingUpload`；MES 下载成功 → `DownloadedFromMes`。

## 供料（PRD V1.4 — 手动，不上报）

- **现场手动取钉**；上位机不做程控供料驱动/调度（[FEEDER_CONTROL.md](FEEDER_CONTROL.md) 已作废）。
- MES 载荷**不要求** `feed_*` 字段；仿真路径残留的 `Operation.Feed*` / `FEED_*` 非产线验收项。

## HTTPS

- 生产环境 MES 基址使用 HTTPS（TLS 1.2+）。ProductKey 模式见 `ProductKeyHttp`（`SocketsHttpHandler`；现场非公有 CA 时可 `AcceptAnyServerCertificate=true`）。占位 REST 见 `MesHttpClient`。

## ProductKey / Opcenter SN→PN（现场路径）

> **说明**：与公司 Opcenter 容器查询对齐；实现见 [`MesProductApi`](../src/AutoScrew.Infrastructure/Mes/ProductKey/MesProductApi.cs) / [`ProductKeyMesClient`](../src/AutoScrew.Infrastructure/Mes/ProductKeyMesClient.cs)。**一期不做** MoveIn、工序校验、ATMS `GetProdTestTemplate`、TAS 结果上传。总方案见 [FusionTodo.md](FusionTodo.md)。

| 项 | 约定 |
|----|------|
| HTTP | `GET {BaseUrl}api/v2/container/query/getProductInfo?container={SN}` |
| 默认主机 | `https://zuhaip.molex.com:9607/` |
| 鉴权 | 无（接口本身不带 Basic/Bearer） |
| PN | 首个非空：`Product` / `OplinkPN` / `topPN` |
| Spec / WO / 工序 | `Spec`（经 ProcessNameMap）、`MfgOrder`、`Operation` 或 `Spec` |
| 可用 | `Status == "1"` 且 `IsOnHold` 不为 true |
| Recipe | 仅返回 PN；模板仍本地 `Templates/{PN}` |
| UploadResult | 不调 TAS；触发局域网 `{LanShareRoot}\{MAC}\{SN}` 归档 |

### mes-settings.json（扩展）

| 字段 | 含义 |
|------|------|
| `MesMode` | `Mock` \| `LegacyHttp` \| `ProductKey`（优先于旧布尔） |
| `UseMockMes` | 兼容旧文件：`true` ↔ `MesMode=Mock` |
| `BaseUrl` | ProductKey / LegacyHttp 基址（以 `/` 结尾） |
| `AcceptAnyServerCertificate` | ProductKey 默认 `true` |
| `ApiKey` | 仅 LegacyHttp |
| `TimeoutSeconds` | 超时 |
| `ProbeSerialNumber` | Mes 页「测试连接」用的探测 SN（可空） |
| `LanShareRoot` | UNC 根（Mes 页可配）；凭证不在此文件 |

另见 `appsettings` → `AutoScrew:LanSharePasswordAes256`（密文）、可选 `LanShareDomain`（默认空）。

HMI **应用** 刷新内存快照；扫码走 `ConfigurableMesClient` → Mock / LegacyHttp / ProductKey。

## MES HTTP v1（占位 LegacyHttp）

> **说明**：正式 MES 规范未定稿；下列路径与 JSON 形状与 [`MesHttpClient`](../src/AutoScrew.Infrastructure/Mes/MesHttpClient.cs) 一致，供 FAT 与 `tools/MesMockServer` 联调。IT 定稿后先改本节再改实现。现场产线优先用上一节 **ProductKey**。

### 运行时配置

- 持久化文件：`{DataDirectory}/mes-settings.json`（HMI Mes 页 **保存**）。
- `MesMode=LegacyHttp` 时使用占位 REST：`BaseUrl`、`ApiKey`（可选）、`TimeoutSeconds`。
- 首次无文件时从 `appsettings` 的 `AutoScrew:UseMockMes`、`AutoScrew:MesBaseUrl` 种子（通常为 Mock）。
- 所有请求 query 带 `stationId`（`AutoScrew:StationId`）；`ApiKey` 非空时 Header `X-Api-Key`。

### 端点

| 方法 | 路径 | 说明 |
|------|------|------|
| GET | `api/health` | 连通测试（可选）；200 = OK |
| GET | `api/sn/validate?sn=&stationId=` | 响应 `{ valid, partNumber, message }` |
| GET | `api/recipe?sn=&pn=&stationId=` | 响应 `{ templateJsonPath, templatePackageUrl, productImageUrl, screws[] }`；`templatePackageUrl` 相对 MES 基址，GET 返回 zip（含 JSON + images/）；`screws[].index` 映射 `ScrewRecipeDto.PositionIndex` |
| GET | `api/templates/{pn}/package` | 模板工程整包 zip（含 `{PN}.product-template.json` 与 `images/` 等；FAT / MesMockServer） |
| GET | `api/templates?stationId=` | 远端模板目录：`[{ partNumber, contentHash, modifiedUtc, packageUrl }]`；`contentHash` 为 PN 文件夹整包指纹 |
| POST | `api/templates/{pn}/package` | Body = `application/zip`（整包上传）；响应 `{ accepted, revision, contentHash }` |
| POST | `api/results` | Body = [`LockJobResultPayload`](../src/AutoScrew.Application/Abstractions/IMesClient.cs)（含 `stationId`、`hostIp`、`hostMac`）；成功 2xx；MES 靠结果流聚合，上位机不做远程 Dashboard |

### LockJobResultPayload 工位字段

| 字段 | 说明 |
|------|------|
| `stationId` | 配置 `AutoScrew:StationId` |
| `hostIp` | 本机首选 IPv4（可空） |
| `hostMac` | 本机 MAC，规范化 `AA-BB-CC-DD-EE-FF`（可空） |

### 本地 Mock

```bash
dotnet run --project tools/MesMockServer
```

默认 `http://localhost:5080/`；Mes 页关 Mock 并填该基址即可测试连接与扫码流程。

## 控制器条码（T-03）

- SN MES 校验成功后，若 `AutoScrew:WriteSnToController=true` 且非仿真硬件，经 [`IemdSdControllerTraceService`](../src/AutoScrew.Infrastructure/Hardware/IemdSdControllerTraceService.cs) 写 IEMD-SD `#401`（`WriteBarcodeAsync`）。
- `StrictSnToController=false`（默认）：写失败仅日志，不阻断配方加载；`true` 时抛错拒绝作业。

## 供料失败码（历史仿真 · T-06b 已作废）

| 错误码 | 含义 | 说明 |
|--------|------|------|
| `FEED_TIMEOUT` / `FEED_EMPTY` / `FEED_JAM` | 原程控供料仿真 | **非 α 验收**；Development 仿真仍可能触发 |

- 产线：手动供料，无上位机供料失败验收义务。

## 无真机仿真（Development）

- `AutoScrew:UseSimulatedHardware=true` + `UseMockMes=true`：完整操作员流程（扫码 → 自动取钉拧紧 → 曲线）。
- `AutoScrew:Simulation`：`FeedFailureMode`（`None|Timeout|Empty|Jam`）、`FeedFailureOnScrewIndex`（1-based，0=关，-1=每颗）、`TighteningProfile`（`Ok|FloatLock|OverTorque`）。

## MIMS MySQL 登录（只读）

- `Authentication:Mode` = `MimsMySql` 时使用 [`MimsMySqlAuthenticationService`](../src/AutoScrew.Infrastructure/Authentication/MimsMySqlAuthenticationService.cs)：仅 `SELECT` `mims_person` + `mims_role`；口令算法见 [`MimsPasswordHasher`](../src/AutoScrew.Infrastructure/Authentication/MimsPasswordHasher.cs)。
- **连接串配置**：见 [CONNECTION_STRING_ENCRYPTION.md](CONNECTION_STRING_ENCRYPTION.md)（部署必读）。
  - `Authentication:Mims:ConnectionString`：明文连接串（User Secrets / 环境变量；开发仅用）。
  - `Authentication:Mims:ConnectionStringDpapiBase64`：加密连接串（推荐生产环境使用）。
- 角色映射（二元）：[`MimsRoleMapper`](../src/AutoScrew.Infrastructure/Authentication/MimsRoleMapper.cs) 读取 `mims_role.name`——名称**含「操作员」**（如 `操作员`、`七分厂操作员`、`单步权限操作员`）→ `Operator`（仅作业）；**其余**（技术员、工程师、Super Admin、生产管理员等）→ `Technician`（模板配置、解锁 NG）。现场 `mims_role.type` 常为 0，**不可**用于授权。`Authentication:Mims:RoleMap` / `UnmappedRoleBehavior` 已废弃，仅保留配置键兼容。
- **连接失败回退（演示/FAT）**：`Authentication:FallbackToMockAccountsOnMimsFailure`（默认 `false`）。为 `true` 且已配置 MIMS 连接时，优先连真库；仅 **Open 失败/超时/未配置连接** 时回退 `Authentication:Accounts` 演示账号。**用户名/口令错误不回退**（避免绕过真实认证）。回退成功审计 `Auth.LoginMockFallback`；`LoginResult.UsedMockAccountFallback=true`。生产默认关闭；演示机可临时打开并配置 `Accounts`（如 `operator/demo`）。
