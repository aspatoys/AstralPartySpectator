# AstralPartySpectator API 文档

本文说明公共端与管理端的 HTTP 接口约定。实时权威 OpenAPI 契约位于两侧的 `/openapi/v1.json` 与 `/scalar/v1`。

## 公共端接口（默认 `:18743`）

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| `GET` | `/query?id=<观战码>&region=cn\|int` | 按观战码查询官方 PVE 房间四名玩家手牌（`region` 可选，默认 `cn`/`china`，国际服传 `int`/`abroad`；兼容 `/api/query` 与 `HandViewerMod`） |
| `POST` | `/query` | 同上，JSON 请求体 `{"watchCode":"...","region":"cn\|int"}`（`region` 可省略） |
| `GET` | `/api/system` | 公开服务就绪状态、分区服可用账号数与连接模式 |
| `GET` | `/health` | 容器存活探针 |
| `GET` | `/docs` | 在线 API 文档页面 |
| `GET` | `/scalar/v1` | Scalar OpenAPI 调试界面 |

### 查询特性与约束

- 仅支持官方多人 PVE 观战房间（`MapType` 4 / 12）；
- 每名玩家手牌独立判断：`handKnown=true` 时可读取 `cards`，`handKnown=false` 时服务端只返回 `handCount` 且 `cards=[]`，绝不推测补牌；
- 同观战码并发请求自动合并（Single-Flight），附带约 1.5 秒正向微缓存（响应头 `X-Spectator-Cache: HIT | MISS`）与房间无效/结束负向缓存；
- 响应状态码与错误字段与旧版保持兼容：`400 invalid_watch_code`、`403 ip_blocked / client_version_blocked`、`409 server_rejected / unsupported_mode / resource_version_unsupported / no_credentials / accounts_cooling_down`、`429 rate_limited / client_version_rate_limited`、`503 query_busy / endpoint_disabled`、`504 operation_timeout`。

## 管理端接口（默认 `127.0.0.1:18744`）

管理端默认绑定回环地址，面向内网/SSH 隧道运维，无内置密码认证。

| 分组 | 方法与路径 | 说明 |
| --- | --- | --- |
| 系统 | `GET /api/admin/system` | 管理端、公共端实时诊断与 SQLite 审计库状态 |
| 统计 | `GET /api/admin/analytics/overview?range=24h` | 多维概览（`15m`/`1h`/`6h`/`24h`/`7d`/`30d`）：KPI、趋势、状态分布、客户端版本、热点与探测 |
| 日志 | `GET /api/admin/analytics/requests` | 组合筛选分页审计日志 |
| 日志 | `GET /api/admin/analytics/requests/export` | 按同样筛选条件导出 CSV |
| 账号 | `GET / POST /api/admin/accounts` | 查看账号池实时状态 / 创建账号 |
| 账号 | `PATCH / DELETE /api/admin/accounts/{id}` | 修改名称、启停或删除账号 |
| 账号 | `POST /api/admin/accounts/{id}/credentials` | 上传 `account.json`（或兼容旧版 `auth` + `key`）并热重载 |
| 账号 | `POST /api/admin/accounts/{id}/resource-version` | 同步账号接受的资源版本 `version1`/`version2` |
| 账号 | `POST /api/admin/accounts/{id}/test` | 触发公共端实时登录测试 |
| 开关 | `GET /api/admin/policies/endpoints` | 列出可控接口与页面开关 |
| 开关 | `PUT /api/admin/policies/endpoints/{key}` | 更新指定开关状态、状态码与提示文案 |
| 版本 | `GET / PUT / DELETE /api/admin/policies/clients` | 管理 `AstralParty.Toys` / `HandViewerMod` 版本封禁、限流与升级提示 |
| 安全 | `GET / PUT /api/admin/security` | 单 IP 限流、UA 过滤与保活长连接实时开关 |
| 安全 | `GET / POST / DELETE /api/admin/security/ip-rules` | 管理 IP 黑名单与白名单 |
