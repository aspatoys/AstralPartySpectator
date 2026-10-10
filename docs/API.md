# AstralPartySpectator 纯 API 调用说明

本文说明如何不使用 React 页面，直接通过 HTTP 调用 ASP.NET API。API 只监听配置的服务地址；默认本机开发地址为 `http://127.0.0.1:18743`，远端 Compose 示例为 `http://192.168.31.2:18743`。

## 工作方式

当前推荐接口是无状态一次性查询，单次请求即返回完整结果：

```text
GET /query?id=<观战码>
  ├─ 使用服务端认证文件创建临时 TCP 连接
  ├─ 登录官方服务器
  ├─ 提交观战码
  ├─ 获取官方 PVE 房间快照和四名玩家数据
  ├─ 请求退出观战
  └─ 关闭 TCP 连接并返回 JSON
```

服务端不会长期监听房间，也不会为一次查询保留游戏连接。API 同一时间只执行一个查询，避免同一账号建立多个连接互相踢下线。另允许最多两个查询等待，超过容量立即返回 `503`；等待超过 10 秒也返回 `503`。GET 和 POST 查询共用进程级硬限制：全体调用方连续两次被接纳的请求至少间隔 1 秒，过快返回 `429`。两种拒绝响应均带 `Retry-After`，调用方应稍后重试，避免立即循环重发。重启进程会重置限流状态；多实例部署时每个实例分别计时，要做到跨实例全局限制需共用限流存储，同一份游戏认证也不应未经验证地并行登录。

查询结果**只返回给发起该次请求的调用方**，服务端不保存、不共享最近一次结果；每次调用都重新连接官方服务器。

## 认证令牌

`GET /query?id=<观战码>` 是公开接口，调用时不需要令牌，直接返回结果。

其余接口（`/status`、`/auth/import` 等）需要临时 Bearer token。浏览器或脚本先通过同源引导接口获取本次 API 进程的临时令牌：

```http
GET /ui/config
X-Spectator-UI: 1
```

响应：

```json
{"token":"<随机令牌>"}
```

之后需要令牌的接口都带：

```http
Authorization: Bearer <token>
```

`/health` 与 `/query` 不需要令牌；生产部署建议只通过受信任的反向代理或局域网访问。`/query` 公开后任何能访问该地址的人都可以用服务端账号查询观战码，因此不要把服务直接暴露到公网。不要把 token、认证缓存、`Sid`、`Extra` 或 `ConnectC2S` 内容写入日志。

## 双端口架构与接口分布

系统采用**数据平面与控制平面双端口隔离架构**，均监听 `0.0.0.0`：

- **业务端口 (默认 18743)**：面向公开观战和客户端工具，承载 `/query`、`/health`、`/ui/config`、`/status`。**在该端口上访问管理路由一律返回 404**。
- **管理端口 (默认 18744)**：面向管理员，承载管理后台与统计、安全审计、凭据导入。**在该端口上禁止调用 `/query` 业务接口**。

| 端口 | 方法 | 路径 | 认证方式 | 说明 |
|---|---|---|---|---|
| **:18743** | `GET` | `/health` | 否 | 进程存活检查 |
| **:18743** | `GET` | `/query?id=<观战码>` | 否 | 查询观战码，单次返回结果（支持工具/Mod） |
| **:18743** | `POST` | `/query` | 否 | 同上，请求体 `{"watchCode":"..."}` |
| **:18743** | `GET` | `/ui/config` | 需 `X-Spectator-UI: 1` 头 | 返回本次进程的临时令牌 |
| **:18743** | `GET` | `/status` | Bearer 令牌 | 认证与服务状态 |
| **:18744** | `GET` | `/` | 密码 Cookie | 现代化访问监控与管理控制台 |
| **:18744** | `POST` | `/login` | 表单密码 | 登录管理后台（带防爆破保护） |
| **:18744** | `GET` | `/logout` | 密码 Cookie | 退出管理后台会话 |
| **:18744** | `GET` | `/api/stats` | 密码 Cookie | 访问趋势与状态分布统计 |
| **:18744** | `GET` | `/api/requests` | 密码 Cookie | 请求历史明细（含请求具体内容/参数搜索） |
| **:18744** | `GET` | `/api/security` | 密码 Cookie | 安全状态与风控配置快照 |
| **:18744** | `GET` | `/api/security/events` | 密码 Cookie | 实时拦截安全事件审计日志 |
| **:18744** | `GET` | `/api/security/bans` | 密码 Cookie | 当前黑名单、小黑屋与爆破封禁列表 |
| **:18744** | `GET` | `/api/security/whitelist` | 密码 Cookie | IP 授信白名单列表 |
| **:18744** | `POST` | `/api/security/config` | 密码 Cookie | 综合风控策略更新 (限流/WAF/小黑屋/局域网) |
| **:18744** | `POST` | `/api/security/ip/block` | 密码 Cookie | 手动封禁 IP (支持指定时长与原因) |
| **:18744** | `POST` | `/api/security/ip/unblock` | 密码 Cookie | 解封 IP |
| **:18744** | `POST` | `/api/security/ip/whitelist` | 密码 Cookie | 添加 IP 至免检授信白名单 |
| **:18744** | `POST` | `/api/security/ip/unwhitelist` | 密码 Cookie | 移除 IP 白名单 |
| **:18744** | `POST` | `/auth/import` | Bearer 令牌 | 触发认证交接（管理员） |

> **安全与限流说明**：
> 1. 限流功能（滑动窗口）默认关闭，可通过环境变量 `SPECTATOR_RATE_LIMIT_ENABLED=true` 或在管理控制台一键开启。
> 2. `AstralParty.Toys Mod` (如 `AstralParty.Toys Mod/1.0.5 (HandViewerMod)`) 已加入天然信任白名单，不受限流阻碍。
> 3. 恶意扫描工具（如 `sqlmap`, `nmap`, `nikto` 等）以及空 UA 将被自动拦截（403）。
> 4. 所有请求的具体内容（Query 参数及 Request Body）均会自动记录并持久化，支持在控制台进行实时审查和关键词检索。

### 健康检查

```http
GET /health
```

响应：

```json
{"status":"ok","implementation":"standalone_tcp","unityRuntimeLoaded":false}
```

这只代表 API 进程存活，不代表账号已经登录。

### 服务状态

```http
GET /status
Authorization: Bearer <token>
```

典型响应：

```json
{
  "status": "ready_for_query",
  "authenticated": true,
  "connected": false,
  "oneShot": true
}
```

`connected=false` 是正常的：一次性查询模式只有在 `/query` 执行期间才建立官方 TCP 连接。

### 查询观战码（无状态直接查询）

```http
GET /query?id=C15782F
```

不需要令牌，单次请求直接返回结果。也支持 POST 形式，同样不需要令牌：

```http
POST /query
Content-Type: application/json

{"watchCode":"C15782F"}
```

成功返回 HTTP `200`，响应同时包含被查询玩家自己的 `playerId`/`cards`/`handCount` 以及全部四名玩家的 `players`。忙碌时返回 `503 {"error":"query_busy"}`（`Retry-After: 2`）；距离上一条已接纳查询不足 1 秒时返回 `429 {"error":"rate_limited"}`（`Retry-After: 1`）。首页不缓存，带指纹的 `/assets/` 卡面、Logo、脚本及样式可以缓存一年：

```json
{
  "mode": "pve",
  "officialSpectating": true,
  "status": "ready",
  "reason": null,
  "sampledUtc": "2026-10-08T03:24:21.9145855Z",
  "roomId": "943222",
  "playerId": "1744079",
  "handCount": 4,
  "cards": [
    {
      "cardUid": 1,
      "cardId": 20006,
      "purifyNum": 0,
      "isTemp": false,
      "battleCost": 0,
      "name": "以毒攻毒",
      "description": "自身立刻失去2点生命",
      "baseCost": 0
    }
  ],
  "players": [
    {
      "playerId": "1744079",
      "slot": 0,
      "nick": "玩家名",
      "heroId": 102,
      "heroName": "芬妮",
      "hp": 9,
      "maxHp": 12,
      "gold": 14,
      "attack": 1,
      "defense": 2,
      "handKnown": true,
      "handCount": 4,
      "handReason": "authoritative",
      "cards": [
        {
          "cardUid": 1,
          "cardId": 20006,
          "purifyNum": 0,
          "isTemp": false,
          "battleCost": 0,
          "name": "以毒攻毒",
          "description": "自身立刻失去2点生命",
          "baseCost": 0
        }
      ]
    }
  ]
}
```

`players` 最多四名，按 `slot` 排序。每名玩家的手牌独立判断：

- `handKnown=true`：服务器提供了经过校验的完整牌面（`handReason="authoritative"`），可以读取 `cards`；
- `handKnown=false`：服务器可能只提供了数量，或者牌面被掩码/数据不完整；此时 `cards=[]`，不要推断牌面；
- `handCount` 可以在 `handKnown=false` 时仍然有值；它只代表数量，不代表牌面可见；
- `handReason="server_masked_or_incomplete"` 表示牌面不可用；
- `cardUid` 是牌实例 ID，`cardId` 是卡牌定义 ID；不要用 `cardId` 去重。

### 认证交接

如果服务端尚未有加密认证文件，可以在游戏正常登录后显式触发：

```http
POST /auth/import
Authorization: Bearer <token>
Content-Type: application/json

{}
```

服务端会在交接目录写入一次性 nonce 请求，读取游戏 mod 返回的认证参数后，保存为服务端 AES-GCM 文件：

```text
/data/credentials/account.auth
/data/credentials/account.key
```

响应：

```json
{"status":"authentication_loaded","next":"Close the game to avoid concurrent account sessions."}
```

认证交接文件包含敏感材料。它不会通过 HTTP 返回，也不应上传到 GitHub。认证文件只应由受信任的管理员导入。

### 访问统计看板（仅局域网）

```http
GET  /admin666999            # React 管理页；未登录显示登录表单
POST /admin666999/login      # 表单字段 password，成功后设置会话 Cookie
GET  /admin666999/api/stats     # 累计统计 JSON，未登录返回 401
GET  /admin666999/api/requests  # 可筛选和分页的请求历史，需登录
POST /admin666999/logout     # 清除会话 Cookie
```

- **仅限局域网**：请求带 `CF-Connecting-IP` / `CF-Ray` / `X-Forwarded-For`（即经 Cloudflare Tunnel）或来源 IP 不是私有地址时，直接 `302` 重定向到主页 `/`。
- **密码**：由环境变量 `SPECTATOR_ADMIN_PASSWORD` 配置，未设置时默认 `hikariHIKARI666999`（**请在生产中改掉**）。
- 登录成功后在浏览器写入 `HttpOnly`、`SameSite=Strict`、有效期 12 小时的会话 Cookie。
- React 后台从 `/admin666999/api/stats` 读取累计统计，从 `/admin666999/api/requests` 分页查询明细；未登录均返回 `401`，界面显示登录表单。`GET /admin666999?format=json` 和旧版表单提交/退出链接仍可使用。IP、UA、来源、状态、路径和通用搜索由服务端在分页前筛选；趋势与汇总仍为全量累计计数，不受明细筛选影响。

**持久化**：设置环境变量 `SPECTATOR_STATS_FILE` 指向一个可写文件（如 `/data/stats/stats.json`）后，累计统计会在启动时载入、每 30 秒以及进程退出时原子写入（先写 `.tmp` 再改名）；请求明细保存在同一挂载目录下的独立数据库，供管理页筛选与分页。首次升级时会导入旧统计文件仍保留的最近最多 300 条明细，更早的单条请求已不在旧文件中，无法恢复；原有累计计数保留。

统计内容：

- 汇总：总请求数、局域网/外网请求数、独立 IP 数、独立 UA 数、进程启动时间、首次记录时间与运行时长；
- 分组计数：按路径、按 IP、按 User-Agent、按状态码、按天及最近 72 小时；
- 最近请求明细：时间、来源（局域网/外网）、IP、方法、路径、状态码、UA。

客户端真实 IP 优先取 `CF-Connecting-IP`，其次 `X-Forwarded-For` 首项，最后取 TCP 对端地址。为避免内存无限增长，各分组字典最多保留 2000 个键，超出归入 `(other)`。

## 错误响应

错误通常包含：

```json
{
  "error": "operation_failed",
  "category": "OfficialRpcException",
  "serverError": 11081,
  "serverMessage": "观战码无效、已过期，或对应房间当前不可观战。"
}
```

常见官方错误：

| 错误码 | 含义 |
|---:|---|
| 11001 | 房间无法加入，请重试 |
| 11079 | 房间尚未开始 |
| 11080 | 房间已经结束 |
| 11081 | 观战码无效、已过期，或房间当前不可观战 |
| 11082 | 观战人数已满 |
| 11083 | 房间内有玩家离线，暂时无法观战 |

HTTP 状态：

- `200`：查询成功；
- `400`：请求体或观战码格式错误（如缺少 `id`/`watchCode`）；
- `401`：需要令牌的接口缺失或令牌失效（`/query` 不需要令牌）；
- `409`：官方拒绝操作或当前服务状态不适合操作；
- `503`：连接不可用或查询失败。

## PowerShell 示例

直接查询，无需令牌：

```powershell
$base = "http://192.168.31.2:18743"
$result = Invoke-RestMethod "$base/query?id=C15782F"

$result.players | ForEach-Object {
  Write-Host "$($_.slot): $($_.nick), 手牌数量=$($_.handCount), 可见=$($_.handKnown)"
  $_.cards | Select-Object cardId,name,battleCost
}
```

## Python 示例

```python
import requests

base = "http://192.168.31.2:18743"
response = requests.get(
    base + "/query",
    params={"id": "C15782F"},
    timeout=45,
)
response.raise_for_status()
result = response.json()

for player in result["players"]:
    print(player["slot"], player["nick"], player["handKnown"])
    for card in player["cards"]:
        print("  ", card["cardId"], card.get("name"), card.get("battleCost"))
```

## 安全边界

纯 API 调用不会绕过服务器权限。只返回官方观战连接实际下发并通过状态机校验的数据；服务器没有提供牌面时，API 不会从旧状态、行动提示或卡牌数量推断手牌。个人认证文件和密钥不得上传到 GitHub、Docker 镜像或前端。

`GET /query` 为公开接口，任何能访问服务地址的人都可以用服务端账号发起查询。要限制使用范围，请在反向代理或防火墙层做访问控制，不要把服务直接暴露到公网。
