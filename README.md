# SpectatorWeb

独立的吉星派对 PVE 官方观战网站项目：React 前端 + ASP.NET Core API + Docker Compose。它复用已经验证的独立 TCP/protobuf 观战客户端，网站只展示服务器实际提供的四名玩家手牌和公开属性。

## 目录

```text
SpectatorWeb/
├── src/
│   ├── web/                 React + TypeScript + Vite + Tailwind
│   └── api/                 ASP.NET Core .NET 8 API、协议和状态机
├── tests/                   后续迁移的协议/状态测试
├── deploy/Dockerfile        React 构建 + API 发布镜像
├── docker-compose.yml       生产/单容器网站
└── docker-compose.dev.yml   前后端热更新开发环境
```

## 本机开发

宿主机开发时，先准备工作区已经提取的只读输入：

- `../extracted_dlls/`：游戏 protobuf/热更程序集
- `../config_extract/`：Card/Character 及中文文案配置
- `SPECTATOR_HANDOFF_DIR`：游戏 mod 的一次性认证交接目录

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

只接受官方 PVE 观战；每个玩家单独维护手牌可用性。服务器只提供手牌数量、没有牌面时，网站显示“服务器只提供数量，牌面被遮蔽”，不会用旧快照或猜测补牌。状态过期超过 5 秒会清空前端数据。

当前独立客户端一个进程只有一个账号连接。实测同一账号同时开启多个连接会互相踢下线；多房间服务需要多个账号/独立认证会话，不能只靠 Compose 扩容解决。

## 验证

前端在原临时项目中已通过 TypeScript、Vite 构建和 Chrome 冒烟；迁移后应运行：

```powershell
dotnet build src\api\SpectatorWeb.Api.csproj -c Release
corepack pnpm --dir src\web install --frozen-lockfile
corepack pnpm --dir src\web run check
corepack pnpm --dir src\web run build
docker compose config
```
