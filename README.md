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
docker compose -f docker-compose.dev.yml up --build
```

打开 `http://127.0.0.1:5173`。开发环境由 Vite 将 API 请求代理到 `api:18743`。

也可以不用 Docker，使用已构建的 API：

```powershell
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
docker compose build
docker compose up -d
```

打开 `http://127.0.0.1:18743`。生产镜像会先构建 React，再把 `dist` 放入 ASP.NET `wwwroot`，最终只运行一个 .NET 容器。

## 认证边界

容器不会把凭据编译进镜像。当前认证流程仍然是：游戏内用官方 TapTap 登录 → 用户明确触发 `/auth/import` → 一次性读取游戏生成的认证交接 → 独立观战客户端登录。认证缓存现在是跨平台 AES-GCM 文件：`/data/credentials/account.auth`，密钥单独存放在 `/data/credentials/account.key`，两者都由 Compose 私有 volume 持久化。Base64 交接内容不会进入镜像、前端或日志；应限制 volume 权限，不要把 `.auth` 或 `.key` 提交到仓库。

不要把 `Sid`、`Extra`、ConnectS2C/ConnectC2S 原文、`.auth` 或 `.key` 文件提交到仓库。协议程序集和配置通过只读 volume 注入，不进入公开镜像源码。

## 观战范围

只接受官方 PVE 观战；每个玩家单独维护手牌可用性。服务器只提供手牌数量、没有牌面时，网站显示“服务器只提供数量，牌面被遮蔽”，不会用旧快照或猜测补牌。页面不再轮询房间快照，每次查询都重新发起独立请求。

当前网站使用无状态一次性查询：每次 `GET /query?id=<观战码>` 创建临时账号连接，拿到四名玩家结果后自动退出并关闭 TCP，结果只返回给该次请求，服务进程不保存、不长期监听房间。`/query` 是公开接口（不需要 Bearer token）；`/status`、`/auth/import` 等管理接口仍需进程令牌。同一时间只允许一个查询，另外最多两个请求等待（不超过 10 秒）；全体用户的查询至少间隔 1 秒，过快返回 `429`。多房间并行需要多个账号/独立认证会话，不能只靠 Compose 扩容解决。API 路由放在 `src/api/Controllers/`，认证、查询队列和统计持久化放在服务/中间件中，`Program.cs` 只负责配置和注册。

## 访问统计与管理页

`/admin666999` 是独立构建的 React 访问统计看板，可查看趋势曲线、来源比例、路径和状态分布，并对持久化请求历史按 IP、UA、外网/局域网等条件搜索与分页；无需在 C# 中维护 HTML。登录后通过 `/admin666999/api/stats` 读取累计统计、`/admin666999/api/requests` 查询明细，需要密码：

- **仅限局域网**：请求经 Cloudflare Tunnel（带 `CF-Connecting-IP` / `CF-Ray` / `X-Forwarded-For`）或来源 IP 非私有地址时，直接 `302` 回主页 `/`；只有局域网直连才能打开。
- **密码**：环境变量 `SPECTATOR_ADMIN_PASSWORD`，未设置时默认 `hikariHIKARI666999`。生产环境务必改掉。
- **持久化**：独立运行 API 时，设置 `SPECTATOR_STATS_FILE` 指向可写文件；不设置则仅存于内存。Compose 已设置为 `/data/stats/stats.json`，并挂载 `spectator-stats` 卷。累计计数定期落盘，请求明细另存于同目录的可搜索数据库。首次升级可迁移旧文件保留的最多 300 条请求；更早的明细无法从旧版累计计数还原。

```powershell
$env:SPECTATOR_ADMIN_PASSWORD = "换成一个强密码"
docker compose up -d
```

纯 HTTP 调用方式见 [`docs/API.md`](docs/API.md)。

## 验证

前端在原临时项目中已通过 TypeScript、Vite 构建和 Chrome 冒烟；迁移后应运行：

```powershell
dotnet build src\api\SpectatorWeb.Api.csproj -c Release
corepack pnpm --dir src\web install --frozen-lockfile
corepack pnpm --dir src\web run check
corepack pnpm --dir src\web run build
corepack pnpm --dir src\admin install --frozen-lockfile
corepack pnpm --dir src\admin run build
docker compose config
```

已认证的实例可用 `python scripts/query-load.py --url http://127.0.0.1:18743 --code <观战码> --count 8` 做有界的每秒一次检查；脚本只打印响应状态、耗时和结果类别，不打印玩家快照。
