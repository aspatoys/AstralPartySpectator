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

## 访问统计与管理控制台 (独立端口)

管理后台全面升级为**现代化深色科技运维控制台**，并采用**双端口网络物理隔离**架构，两者均监听 `0.0.0.0`：

- **公开业务端口 (默认 18743)**：仅开放玩家公开观战页面、手牌查询与健康检查。**在该端口上访问管理路由一律返回 404**，外部扫描完全不可见。
- **独立管理端口 (默认 18744)**：专用于后台运维。访问 `http://<IP>:18744/` 即可直接进入管理控制台。**在该端口上禁止公开 `/query` 业务调用**。
- **请求具体内容审计**：全量持久化记录每个请求的具体内容（包括完整 Query String、POST Body 参数），支持在控制台内一键查看、复制完整载荷以及通过关键词/观战码全文检索。
- **精细化限流与白名单**：支持单 IP 滑动窗口限流（默认不开启），支持在管理页面即时切换开关与修改阈值。**游戏内官方工具模组（如 `AstralParty.Toys Mod` / `HandViewerMod`）自动列入受信任白名单，不受限流影响**。
- **安全拦截与防爆破**：自动拦截 `sqlmap`、`nmap` 等恶意扫描工具及空 UA；管理员登录接口具备暴力破解防护（连续输错自动锁定）。
- **密码**：环境变量 `SPECTATOR_ADMIN_PASSWORD`，未设置时默认 `hikariHIKARI666999`。生产环境务必改掉。
- **持久化**：设置 `SPECTATOR_STATS_FILE` 指向可写文件（Compose 默认 `/data/stats/stats.json`）。累计计数与 SQLite 请求历史数据库共存于该目录。

```powershell
$env:SPECTATOR_ADMIN_PASSWORD = "换成一个强密码"
# 可选：开启单 IP 限流（默认 false）
$env:SPECTATOR_RATE_LIMIT_ENABLED = "true"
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
