# AstralPartySpectator

独立的吉星派对 PVE 官方观战网站项目：React 前端 + ASP.NET Core API + Docker Compose。它复用已经验证的独立 TCP/protobuf 观战客户端，网站只展示服务器实际提供的四名玩家手牌和公开属性。

## 目录

```text
AstralPartySpectator/
├── src/
│   ├── web/                 公开观战页面，React + TypeScript + Vite
│   ├── admin/               管理统计看板，独立 React 构建
│   └── api/                 ASP.NET Core .NET 8 MVC Controllers、服务、协议和状态机
├── scripts/query-load.py    有界的每秒一次观战查询检查
├── data/                    只读运行时输入（protocol/config），本机开发用
├── deploy/Dockerfile        React 构建 + API 发布镜像
├── docs/API.md              纯 HTTP 调用说明
├── docker-compose.yml       生产/单容器网站
└── docker-compose.dev.yml   前后端热更新开发环境
```

## 本机开发

仓库已经包含只读运行时输入：

- `data/protocol/`：游戏 protobuf/热更程序集
- `data/config/`：Card/Character 及中文文案配置
- `SPECTATOR_HANDOFF_DIR`：游戏 mod 的一次性认证交接目录（只提交空目录模板，不提交认证文件）

启动开发环境：

```powershell
$env:SPECTATOR_PROTOCOL_DIR = "..\extracted_dlls"
$env:SPECTATOR_DATA_DIR = "..\config_extract"
$env:SPECTATOR_HANDOFF_DIR = ".\runtime\handoff"
$env:SPECTATOR_ADMIN_PASSWORD = "换成一个强密码"
docker compose -f docker-compose.dev.yml up --build
```

打开 `http://127.0.0.1:5173`。开发环境由 Vite 将 API 请求代理到 `api:18743`。

也可以不用 Docker，使用已构建的 API：

```powershell
$env:SPECTATOR_ADMIN_PASSWORD = "换成一个强密码"
dotnet run --project src\api\SpectatorWeb.Api.csproj -c Release -- \
  --protocol ..\extracted_dlls \
  --handoff .\runtime\handoff \
  --data ..\config_extract \
  --web-root src\api\wwwroot
```

## 生产/部署镜像

```powershell
$env:SPECTATOR_PROTOCOL_DIR = "..\extracted_dlls"
$env:SPECTATOR_DATA_DIR = "..\config_extract"
$env:SPECTATOR_HANDOFF_DIR = ".\runtime\handoff"
$env:SPECTATOR_ADMIN_PASSWORD = "换成一个强密码"
docker compose build
docker compose up -d
```

打开 `http://127.0.0.1:18743`。生产镜像会先构建 React，再把 `dist` 放入 ASP.NET `wwwroot`，最终只运行一个 .NET 容器。

## 认证边界

容器不会把凭据编译进镜像。启用可选的“获取账号凭据”模组（`AccountCredentialMod`，位于工作区 `modding/workshopmods/AccountCredentialMod/`）后，在游戏内通过官方 TapTap 登录并进入主界面，Mod 自动生成 `AstralParty_ModLoader/usercredentials/<玩家 UID>/account.json`。在管理后台的账号页创建或选择账号，上传这一个 JSON 文件即可热更新，无需重启。每个服务端账号的凭据保存为 `/data/credentials/accounts/<账号 ID>/account.json`，由独立凭据挂载目录持久化。也可继续通过 `/auth/import` 使用显式的一次性认证交接。

`account.json` 是明文认证材料，包含 Base64 编码的登录请求；Base64 不是加密。请限制目录权限，仅通过受信任的 HTTPS 或本机管理入口上传，勿公开、同步或分享。使用观战服务前关闭同账号的游戏客户端，避免会话互踢。后台不会回显认证内容，公开网页不接收游戏凭据。

旧版 `account.auth` + `account.key` 仍支持读取和配对上传；上传后统一保存为 `account.json`，原文件不会自动删除。批量转换已有凭据可在私有凭据目录运行 `python3 scripts/convert-credentials.py <凭据目录>` 预览，再加 `--apply` 写入；需要 Python 的 `cryptography` 包。转换保留旧文件，拒绝覆盖内容不同的现有 JSON，新增 JSON 在 Linux 上仅所有者可读写。

不要把 `Sid`、`Extra`、ConnectS2C/ConnectC2S 原文、`account.json`、`.auth` 或 `.key` 文件提交到仓库。协议程序集和配置通过只读 volume 注入，不进入公开镜像源码。

## 观战范围

只接受官方 PVE 观战；每个玩家单独维护手牌可用性。服务器只提供手牌数量、没有牌面时，网站显示“服务器只提供数量，牌面被遮蔽”，不会用旧快照或猜测补牌。页面不再轮询房间快照，每次查询都重新发起独立请求。

当前网站使用无状态一次性查询：每次 `GET /query?id=<观战码>` 创建临时账号连接，拿到四名玩家结果后自动退出并关闭 TCP，结果只返回给该次请求，服务进程不保存、不长期监听房间。`/query` 是公开接口（不需要 Bearer token）；公共端口的 `/status` 使用进程令牌；管理端口的 `/auth/import` 和管理 API 必须使用已登录的管理员 Cookie。查询总时限为 75 秒，TCP 建连时限为 10 秒。同一时间只允许一个查询，另外最多两个请求等待（不超过 10 秒）；全体用户的查询至少间隔 1 秒，过快返回 `429`。多房间并行需要多个账号/独立认证会话，不能只靠 Compose 扩容解决。API 路由放在 `src/api/Controllers/`，认证、查询队列和统计持久化放在服务/中间件中，`Program.cs` 只负责配置和注册。

## 玩家 UID 查询

公开业务端口支持按 UID 查询玩家在官方服务器上公开的资料：

```http
GET /player?id=565379
```

返回玩家昵称、等级、头像与背景、在线状态、最近离线时间，以及服务器下发的个人主页数据，例如常用角色、对战场次、近期战绩、点赞数、四名参与者明细（升星、星币、角色、排位）与展示成就名称。字段以官方实际返回为准，未返回的部分留空，不使用缓存或推测补齐。`POST /player` 接受 `{"playerId":"565379"}`。该接口与观战查询共用同一套一次性官方会话、查询队列和全局 1 秒间隔，并同样受版本策略、限流和接口开关管理。

## 访问统计与管理控制台 (独立端口)

管理后台采用双端口路由隔离，两者均监听 `0.0.0.0`。管理端口应继续由安全组/防火墙限制来源；端口分离不替代接口鉴权。启动时拒绝公共端口与管理端口相同的配置。

- **公开业务端口 (默认 18743)**：仅开放玩家公开观战页面、手牌查询与健康检查。**在该端口上访问管理路由一律返回 404**，外部扫描完全不可见。
- **独立管理端口 (默认 18744)**：专用于后台运维。访问 `http://<IP>:18744/` 即可直接进入管理控制台。**在该端口上禁止公开 `/query` 业务调用**。
- **请求审计**：保留时间、IP、方法、路径、状态、截断 UA；请求内容只记录 `/query` 的观战码字段，不记录完整 Query String、任意 POST Body、密码或 Cookie。可按观战码检索。
- **限流与白名单**：支持单 IP 滑动窗口限流（默认不开启）；游戏 Mod 与浏览器同样受限，User-Agent 不授予任何豁免。显式配置的 IP 白名单仍有效。动态安全状态有容量上限，满载时拒绝新的待跟踪来源。
- **安全拦截与防爆破**：拦截配置的扫描器 UA 与空 UA；连续登录失败锁定。UA/WAF 是辅助检查，不能替代认证和输入校验。
- **密码与会话**：必须设置 `SPECTATOR_ADMIN_PASSWORD`，没有内置默认密码。每次登录创建独立会话，服务端 12 小时绝对过期；`POST /logout` 撤销当前会话，旧 Cookie 不能重放。进程重启会撤销所有会话。浏览器跨源写请求会被拒绝。
- **持久化**：设置 `SPECTATOR_STATS_FILE`（Compose 默认 `/data/stats/stats.json`）。SQLite 在后台批量写入，默认保留 30 天且最多 100,000 条请求，队列最多 2,048 条；超载丢弃的新记录和写入失败在 `/api/stats` 的 `audit` 中计数。查询明细可能有短暂延迟；累计统计独立保留，小时趋势只保留最近 72 小时。
- **可信代理**：默认忽略所有客户端转发 IP 头。通过逗号分隔的 `SPECTATOR_TRUSTED_PROXIES` 指定直接连接 API 的代理 IP 后，只接受该代理的最右一跳 `X-Forwarded-For` 和 `X-Forwarded-Proto`。代理必须清理或正确追加来源信息；`CF-Connecting-IP`/`CF-Ray` 不参与授权。Cloudflare Tunnel 同样需配置实际的 cloudflared 对端 IP，并验证它传递的转发链。HTTPS 代理还需传递可信的协议头，才能设置 Secure Cookie。

```powershell
$env:SPECTATOR_ADMIN_PASSWORD = "换成一个强密码"
# 可选：开启单 IP 限流（默认 false）
$env:SPECTATOR_RATE_LIMIT_ENABLED = "true"
docker compose up -d
```

审计配置可通过环境变量覆盖：`SPECTATOR_AUDIT_RETENTION_DAYS=30`、`SPECTATOR_AUDIT_MAX_ROWS=100000`、`SPECTATOR_AUDIT_QUEUE_CAPACITY=2048`、`SPECTATOR_AUDIT_FLUSH_TIMEOUT_SECONDS=5`。保留策略按行数和时间限制数据，不是磁盘字节配额；删除旧记录会复用 SQLite 空闲页，但不会自动缩小已有大文件。如需回收旧数据库占用，应先停服务、备份，再离线执行 SQLite `VACUUM`。

升级后需重新登录管理后台；脚本调用 `/auth/import` 应先向管理端口 `POST /login`，保存 Cookie，再发起导入。旧的 Bearer token 不再授权该接口。纯 HTTP 调用方式见 [`docs/API.md`](docs/API.md)。

## 客户端活动与接口控制

管理后台的“客户端与查询活动”默认显示最近 1 小时，可切换 15 分钟、6 小时、24 小时。它按 IP 展示请求数、不同观战码、版本和最近活动，并提供版本筛选及分页明细。`AstralParty.Toys Mod/1.0.7 (HandViewerMod)` 识别为 `AstralParty.Toys` 的 `1.0.7`；未知客户端和未知版本单独归组。统计包括失败请求，未捕获的观战码显示为空；数据受审计保留策略、后台写入延迟及容量限制影响。SQLite 最多读取当前范围内最近 50,000 条，页面最多列出 500 个版本、100 个 IP、每 IP 最近 30 个观战码；达到上限会显示提示。未启用持久化时只使用最近 300 条内存记录。

版本策略支持禁用/恢复、每 IP 每分钟 1–600 次的附加限流，以及升级提示、推荐版本和 HTTPS 下载链接。策略对显式 IP 白名单同样生效，不能绕过原有限流。UA 是客户端自报信息，不能防止恶意伪装。成功响应保留原有 JSON，通过 `X-Spectator-Upgrade-Message`（URL 编码 UTF-8）、`X-Spectator-Latest-Version`、`X-Spectator-Upgrade-Url`（URL 编码）传递提示，需 Mod 适配后显示；禁用/版本限流返回 403/429，JSON 包含升级字段。

“接口与网页访问开关”可分别控制公开网页访问 `GET /` 以及 `GET /query`、`POST /query`、`GET /player`、`POST /player`、`GET /health`、`GET /status`、`POST /auth/import`。关闭公开网页访问（`GET /`）后，浏览器访问网页将返回指定的 400–599 状态码并直接渲染 HTML 拒绝信息（支持 HTML 标签与样式），且不影响游戏 Mod 的接口查询；API 接口关闭后返回 JSON 消息。关闭响应可设置 400–599 状态码和 1–4000 字消息。通用安全和版本检查仍优先执行，受保护接口仍先验证身份。登录和策略管理接口不可关闭，避免锁死后台。策略保存为统计目录下的 `client-policies.json` 和 `endpoint-policies.json`，重启保留，保存失败不会应用未持久化的新规则。

请求日志页支持自动刷新当前筛选与页码，沿用顶部刷新间隔并可独立暂停。请求详情默认固定在选中记录，可勾选“跟随此 IP 对同一接口的最新请求”自动更新内容；关闭顶部全局刷新也会暂停跟随。

## 验证

前端在原临时项目中已通过 TypeScript、Vite 构建和 Chrome 冒烟；迁移后应运行：

```powershell
dotnet build src\api\SpectatorWeb.Api.csproj -c Release
dotnet run --project tests\HistorySmoke\HistorySmoke.csproj
dotnet run --project tests\AuditSmoke\AuditSmoke.csproj
dotnet run --project tests\SecurityUnitSmoke\SecurityUnitSmoke.csproj
dotnet run --project tests\SecurityHttpSmoke\SecurityHttpSmoke.csproj
dotnet run --project tests\ClientPolicySmoke\ClientPolicySmoke.csproj
corepack pnpm --dir src\web install --frozen-lockfile
corepack pnpm --dir src\web run check
corepack pnpm --dir src\web run build
corepack pnpm --dir src\admin install --frozen-lockfile
corepack pnpm --dir src\admin run build
docker compose config
```

已认证的实例可用 `python scripts/query-load.py --url http://127.0.0.1:18743 --code <观战码> --count 8` 做有界的每秒一次检查；脚本只打印响应状态、耗时和结果类别，不打印玩家快照。
