# AstralPartySpectator

独立的吉星派对官方 PVE 观战查手牌服务：**ASP.NET Core 10** 后端 + **Next.js 16 (SSR)** 前端，分为公共端与管理端，两侧各由 ASP.NET Core 入口托管静态资源并通过 YARP 转发 SSR，**Docker Compose** 一键部署。

- 公共端：<http://localhost:18743> —— 查手牌网页、在线 API 文档与 `/query` 接口（兼容 `HandViewerMod`）
- 管理端：<http://127.0.0.1:18744> —— 访问统计看板、审计日志、账号池、运行开关与连接模式管理

## 项目结构

```text
AstralPartySpectator/
├─ apps/
│  ├─ web/                      # 公共端前端（Next.js 16 + React 19 + TS + Tailwind v4）
│  └─ admin/                    # 管理端前端（Next.js 16 + Radix UI + Recharts + TanStack Table）
├─ server/
│  ├─ Spectator.Shared/         # 共享基础设施：WebIngress、ServiceDefaults、SQLite 存储与分析引擎
│  ├─ Spectator.Api/            # 公共端后端（.NET 10）：协议引擎、账号池、查询调度、/query 与公开入口
│  ├─ Spectator.Admin.Api/      # 管理端后端（.NET 10）：统计聚合、日志检索、账号与策略管理
│  └─ Spectator.Tests/          # xUnit 单元测试
├─ data/                        # 只读游戏协议（protocol/）与配表（config/）
├─ docker/Dockerfile            # 单文件 4 目标镜像：api / web / admin-api / admin-web
├─ compose.yaml                 # Docker Compose 生产编排
└─ Spectator.slnx
```

## 快速启动（Docker Compose）

```bash
cp .env.example .env
docker compose up --build -d
docker compose ps
```

启动后访问：
- 公共查手牌页面：`http://localhost:18743`
- 公共 API 文档页：`http://localhost:18743/docs`（交互式 OpenAPI：`http://localhost:18743/scalar/v1`）
- 管理控制台：`http://127.0.0.1:18744`（默认仅绑定回环地址，推荐通过 SSH 隧道或内网访问，勿直接暴露公网）

## 本地开发

环境要求：`.NET 10 SDK`、`Node.js 24+`、`pnpm 11+`。

```bash
pnpm install
dotnet restore Spectator.slnx

# 终端 1：公共端 API (http://localhost:5163)
dotnet run --project server/Spectator.Api

# 终端 2：管理端 API (http://localhost:5164)
dotnet run --project server/Spectator.Admin.Api

# 终端 3：公共端 Next.js (http://localhost:3000)
pnpm dev:web

# 终端 4：管理端 Next.js (http://localhost:3002)
pnpm dev:admin
```

## 账号凭据与连接模式

- 启用 `AccountCredentialMod` 登录游戏主界面，导出 `account.json`，在管理端「官方账号池」上传即可热生效，无需重启。使用前请关闭同账号游戏客户端避免会话互踢。
- 凭据与数据库统一保存在 `SPECTATOR_DATA_DIR`（默认 `./runtime/data`，容器内 `/data`）：
  - `spectator.db`：账号元数据、运行开关、客户端版本策略、限流与 IP 黑白名单；
  - `analytics.db`：请求审计与访问统计（公共端异步批量写入，管理端只读查询）；
  - `credentials/<accountId>/account.json`：账号凭据（不入库、不进日志、不进镜像）。
- **连接模式**：默认无状态短连接（每次查完立刻退出并关闭 TCP）；个人/自部署场景可在环境变量设置 `SPECTATOR_KEEP_ALIVE_ENABLED=true`（或在管理端「安全与连接模式」实时切换）启用按账号短时保活长连接，空闲超过 `SPECTATOR_KEEP_ALIVE_IDLE_SECONDS`（默认 45 秒）自动断连。

## 主要配置项

| 变量 | 默认值 | 说明 |
| --- | --- | --- |
| `APP_PORT` | `18743` | 公共端端口 |
| `ADMIN_BIND_HOST` / `ADMIN_PORT` | `127.0.0.1` / `18744` | 管理端监听地址与端口 |
| `SPECTATOR_DATA_DIR` | `./runtime/data` | 持久化数据目录 |
| `SPECTATOR_KEEP_ALIVE_ENABLED` | `false` | 是否默认开启账号 TCP 短时保活长连接 |
| `SPECTATOR_KEEP_ALIVE_IDLE_SECONDS` | `45` | 长连接空闲自动断开秒数（10–300） |
| `ANALYTICS_RETENTION_DAYS` | `30` | 审计日志保留天数（0 为永久） |
| `SPECTATOR_TRUSTED_PROXIES` | 空 | 可信反向代理 IP（逗号分隔）；留空忽略转发头 |

详细接口说明见 [docs/API.md](docs/API.md) 或公共端 `/docs` 与 `/scalar/v1`。
