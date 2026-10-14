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

服务端不会长期监听房间，也不会为一次查询保留游戏连接。查询总时限为 75 秒（含排队与查询操作），TCP 建连时限为 10 秒；超时返回 `504`，HTTP 客户端可将超时设为 90 秒。API 同一时间只执行一个查询，避免同一账号建立多个连接互相踢下线。另允许最多两个查询等待，超过容量立即返回 `503`；等待超过 10 秒也返回 `503`。GET 和 POST 查询共用进程级硬限制：全体调用方连续两次被接纳的请求至少间隔 1 秒，过快返回 `429`。两种拒绝响应均带 `Retry-After`，调用方应稍后重试，避免立即循环重发。重启进程会重置限流状态；多实例部署时每个实例分别计时，要做到跨实例全局限制需共用限流存储，同一份游戏认证也不应未经验证地并行登录。

查询结果**只返回给发起该次请求的调用方**，服务端不保存、不共享最近一次结果；每次调用都重新连接官方服务器。

## 认证方式

`GET /query?id=<观战码>` 和 `POST /query` 是业务端口上的公开接口，不需要令牌。

公共端口的 `/status` 使用本次 API 进程的临时 Bearer token。浏览器或脚本可通过公共端口的引导接口获取令牌：

```http
GET /ui/config
X-Spectator-UI: 1
```

响应：

```json
{"token":"<随机令牌>"}
```

调用公共端口的 `/status` 时携带：

```http
Authorization: Bearer <token>
```

管理端口的 `/auth/import`、`/api/*` 和 `POST /logout` 使用管理员登录 Cookie，Bearer token 不授权这些接口。先向管理端口 `POST /login`，提交表单字段 `password`，之后通过同一 Web 会话携带 Cookie。根路径 `/` 和登录入口允许匿名访问，管理 API 未登录返回 `401`。

必须设置 `SPECTATOR_ADMIN_PASSWORD`，没有内置默认密码；缺失时拒绝启动。每次登录创建独立会话，服务端在 12 小时后绝对过期，`POST /logout` 撤销当前会话，重启进程撤销全部会话。Cookie 使用 `HttpOnly`、`SameSite=Strict`；HTTPS 请求（包括经过可信代理解析的 HTTPS）使用 `Secure`。浏览器跨源写请求会被拒绝。

`/health` 与 `/query` 不需要令牌。任何能访问公开查询地址的人都可以用服务端账号查询观战码；需要限制调用范围时，在安全组、防火墙或反向代理配置访问控制。不要把 token、Cookie、密码、认证缓存、`Sid`、`Extra` 或 `ConnectC2S` 内容写入日志。

## 双端口架构与接口分布

系统采用双端口路由隔离，网络绑定保持不变，均监听 `0.0.0.0`。管理端口由安全组/防火墙限制来源；端口隔离不替代接口鉴权。默认不强制仅限局域网，可在管理后台显式开启该策略。公共端口与管理端口配置为相同值时拒绝启动：

- **业务端口 (默认 18743)**：面向公开观战和客户端工具，承载 `/query`、`/health`、`/ui/config`、`/status`。**在该端口上访问管理路由一律返回 404**。
- **管理端口 (默认 18744)**：面向管理员，承载管理后台与统计、安全审计、凭据导入。**在该端口上禁止调用 `/query` 业务接口**。

| 端口 | 方法 | 路径 | 认证方式 | 说明 |
|---|---|---|---|---|
| **:18743** | `GET` | `/health` | 否 | 进程存活检查 |
| **:18743** | `GET` | `/query?id=<观战码>` | 否 | 查询观战码，单次返回结果（支持工具/Mod） |
| **:18743** | `POST` | `/query` | 否 | 同上，请求体 `{"watchCode":"..."}` |
| **:18743** | `GET` | `/ui/config` | 需 `X-Spectator-UI: 1` 头 | 返回本次进程的临时令牌 |
| **:18743** | `GET` | `/status` | Bearer 令牌 | 认证与服务状态 |
| **:18744** | `GET` | `/` | 否 | 管理页面入口；未登录显示登录表单 |
| **:18744** | `GET` | `/login` | 否 | 重定向到根路径登录页面 |
| **:18744** | `POST` | `/login` | 表单密码 | 登录管理后台（带防爆破保护） |
| **:18744** | `POST` | `/logout` | 管理员 Cookie | 撤销当前后台会话；GET 不支持 |
| **:18744** | `GET` | `/api/stats` | 管理员 Cookie | 访问趋势与状态分布统计 |
| **:18744** | `GET` | `/api/requests` | 管理员 Cookie | 请求历史明细（含请求具体内容/参数搜索） |
| **:18744** | `GET` | `/api/security` | 管理员 Cookie | 安全状态与风控配置快照 |
| **:18744** | `GET` | `/api/security/events` | 管理员 Cookie | 实时拦截安全事件审计日志 |
| **:18744** | `GET` | `/api/security/bans` | 管理员 Cookie | 当前黑名单、小黑屋与爆破封禁列表 |
| **:18744** | `GET` | `/api/security/whitelist` | 管理员 Cookie | IP 授信白名单列表 |
| **:18744** | `POST` | `/api/security/config` | 管理员 Cookie | 综合风控策略更新 (限流/WAF/小黑屋/局域网) |
| **:18744** | `POST` | `/api/security/ip/block` | 管理员 Cookie | 手动封禁 IP (支持指定时长与原因) |
| **:18744** | `POST` | `/api/security/ip/unblock` | 管理员 Cookie | 解封 IP |
| **:18744** | `POST` | `/api/security/ip/whitelist` | 管理员 Cookie | 添加 IP 至免检授信白名单 |
| **:18744** | `POST` | `/api/security/ip/unwhitelist` | 管理员 Cookie | 移除 IP 白名单 |
| **:18744** | `GET` | `/api/security/custom-ua` | 管理员 Cookie | 自定义 UA 拦截规则 |
| **:18744** | `POST` | `/api/security/ratelimit` | 管理员 Cookie | 更新单 IP 限流开关和阈值 |
| **:18744** | `POST` | `/api/security/ua/block` | 管理员 Cookie | 添加 UA 拦截关键词 |
| **:18744** | `POST` | `/api/security/ua/unblock` | 管理员 Cookie | 移除 UA 拦截关键词 |
| **:18744** | `POST` | `/auth/import` | 管理员 Cookie | 触发认证交接；不接受 Bearer 令牌代替登录 |

**安全与限流说明**：

1. 单 IP 滑动窗口限流默认关闭，可通过 `SPECTATOR_RATE_LIMIT_ENABLED=true` 或管理控制台开启，默认阈值为每分钟 60 次，可用 `SPECTATOR_RATE_LIMIT_PER_MINUTE` 配置。它与始终生效的全局每秒一次查询限制独立。
2. `AstralParty.Toys Mod`、`HandViewerMod` 与浏览器同样受限，User-Agent 不授予豁免。管理员显式添加的 IP 白名单仍有效；动态安全状态有容量上限，满载时拒绝新的待跟踪来源。
3. 配置的扫描器 UA（如 `sqlmap`、`nmap`、`nikto`）以及空 UA 会被拦截（`403`）。脚本应发送明确的 User-Agent；UA/WAF 是辅助检查，不能替代认证和输入校验。
4. 审计仅保留请求元数据和 `/query` 的观战码字段 `watchCode`（GET 从 `id` 提取，POST 从 `watchCode` 提取，最多 128 个字符）。不记录完整 Query String、任意 POST Body、密码或 Cookie。

### 可信代理

默认忽略客户端提交的转发 IP/协议头，使用 TCP 对端地址。通过逗号分隔的 `SPECTATOR_TRUSTED_PROXIES` 指定**直接连接 API 的代理 IP** 后，仅从这些代理接受最右一跳 `X-Forwarded-For` 和对应的 `X-Forwarded-Proto`，不会直接采用转发链最左侧值。

代理必须清理或正确追加来源信息；`CF-Connecting-IP` 和 `CF-Ray` 不参与 IP 判定或授权。Cloudflare Tunnel 也需要配置实际 cloudflared 对端 IP，并验证转发链。IP 限流、白名单、登录失败锁定及内外网分类均使用解析后的来源地址。HTTPS 代理需传递可信的 `X-Forwarded-Proto`，才能让登录 Cookie 带上 `Secure`。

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

如果服务端尚未有加密认证文件，可以在游戏正常登录、管理员通过管理端口登录后显式触发。以下请求发送到管理端口（默认 `18744`），不需要请求体：

```http
POST /auth/import
Cookie: spectator_admin=<登录响应设置的会话 Cookie>
```

该接口必须使用管理员 Cookie。未登录返回 `401`，在公共端口访问返回 `404`；公共端口 `/ui/config` 返回的 Bearer token 不能授权导入。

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

### 访问统计看板（管理端口）

以下路径均使用管理端口，默认 `http://<服务地址>:18744`：

```text
GET  /               # React 管理页；匿名可访问，未登录显示登录表单
GET  /login          # 重定向到根路径登录页面
POST /login          # 表单字段 password，成功后设置独立会话 Cookie
GET  /api/stats      # 累计统计和 audit 健康指标，未登录返回 401
GET  /api/requests   # 可筛选和分页的请求历史，需登录
GET  /api/security   # 安全策略与状态，需登录
POST /logout         # 撤销当前会话并删除 Cookie，需登录
```

管理端口继续由安全组/防火墙保护，默认不强制仅限局域网。显式开启 `adminLanOnly` 后，不符合来源策略的请求返回 `403`，不是重定向。仅伪造转发头不会改变来源判断。管理密码必须通过 `SPECTATOR_ADMIN_PASSWORD` 配置；旧会话在升级重启后需要重新登录。

React 后台从 `/api/stats` 读取累计统计，从 `/api/requests` 分页查询明细。IP、UA、来源、状态、路径和通用搜索由服务端在分页前筛选；累计汇总不受明细筛选影响。小时趋势只保留最近 72 小时，自动淘汰旧小时。

**持久化与保留策略**：设置 `SPECTATOR_STATS_FILE` 指向可写文件（Compose 默认 `/data/stats/stats.json`）后，累计统计在启动时载入，每 30 秒以及进程退出时原子写入（先写 `.tmp` 再改名）。请求明细保存在同目录的 `stats.requests.sqlite`，通过有界队列在后台批量写入；新请求不会同步等待 SQLite 写盘，历史查询可能有短暂延迟。

| 环境变量 | 默认值 | 含义 |
|---|---:|---|
| `SPECTATOR_AUDIT_RETENTION_DAYS` | `30` | 明细保留天数 |
| `SPECTATOR_AUDIT_MAX_ROWS` | `100000` | 最多保留的明细行数 |
| `SPECTATOR_AUDIT_QUEUE_CAPACITY` | `2048` | 等待后台写入的队列容量 |
| `SPECTATOR_AUDIT_FLUSH_TIMEOUT_SECONDS` | `5` | 停机排空等操作的最长等待秒数 |

时间与行数限制同时生效；队列满时丢弃新审计记录，业务请求不等待空位。存储失败会计数，后续批次继续尝试写入。未配置持久化或初始化失败时，明细查询回退到最多 300 条的内存队列。首次升级会迁移旧统计文件仍保留的最近最多 300 条明细，然后应用保留策略；更早的单条请求无法从旧文件恢复，累计计数独立保留。

`GET /api/stats` 的 `audit` 对象包含：

| 字段 | 含义 |
|---|---|
| `enabled` | 是否建立后台审计队列 |
| `queueCapacity`、`pending` | 队列容量、已接纳但尚未处理的记录数 |
| `dropped` | 队列满、存储未初始化或关闭时等原因丢弃的记录数 |
| `writeFailures`、`failedEntries` | 存储失败次数、写入失败的批次记录数 |
| `flushTimeouts` | 排空超时或停机等待被中断的次数 |
| `retentionDays`、`maxRows` | 当前明细保留上限 |

保留策略不是磁盘字节配额。删除旧行会让 SQLite 复用空闲页，但不会自动缩小已经很大的数据库文件；需要回收历史磁盘占用时，应停服务、备份，再离线执行 SQLite `VACUUM`。

统计内容：

- 汇总：总请求数、局域网/外网请求数、独立 IP/UA 分组数、进程启动时间、首次记录时间与运行时长；
- 分组计数：按路径、IP、User-Agent、状态码、天及最近 72 小时；除滚动小时桶外，分组字典最多保留 2000 个普通键，超出归入 `(other)`；
- 最近请求明细：时间、来源、IP、方法、路径、状态码、截断 UA，以及允许记录的观战码字段；不保留游戏查询结果、密码、Cookie 或任意请求体。

## 客户端活动、版本策略和接口开关

以下管理 API 均要求管理端口及管理员 Cookie，公共端口返回 404，未登录返回 401。

| 方法与路径 | 用途 |
|---|---|
| `GET /api/client-activity?minutes=60&client=&version=&ip=&page=1&pageSize=20` | 最近查询活动；minutes 支持 15/60/360/1440，IP 和版本精确筛选，pageSize 1–100 |
| `GET /api/client-policies` | 返回 `{ "policies": [...] }` 版本规则 |
| `POST /api/client-policies` | 按 client/version 新增或覆盖完整规则 |
| `POST /api/client-policies/remove` | 请求体 `{ "client":"AstralParty.Toys", "version":"1.0.7" }` 移除规则 |
| `GET /api/endpoint-policies` | 列出可控接口和开关状态 |
| `POST /api/endpoint-policies` | 保存指定 method/path 的完整开关规则 |

活动响应包含 `totalRequests`、`uniqueIps`、`uniqueWatchCodes`、版本概览 `versions`、按 IP 聚合的 `ips`（含 `watchCodes` 和版本）、分页 `rows`、`total/page/pageSize`，以及 `source/truncated/limitation/fromUtc/toUtc`。版本概览不受 IP/版本筛选影响，其他计数与明细受筛选影响。计数包括失败请求，不代表成功次数；未获取观战码时为 null。SQLite 只扫描窗口内最近 50,000 条，最多展示 500 个版本、100 个 IP、每 IP 30 个观战码；达到展示/扫描上限时 `truncated=true`。内存模式限最近 300 条，界面必须展示 `limitation`。

版本规则示例：

```json
{
  "client": "AstralParty.Toys",
  "version": "1.0.7",
  "blocked": false,
  "rateLimitPerMinute": 30,
  "upgradeMessage": "建议升级至 1.0.8",
  "latestVersion": "1.0.8",
  "upgradeUrl": "https://example.com/mod"
}
```

`client` 只允许 `AstralParty.Toys` 或 `HandViewerMod`；版本为三段或四段数字，每段 0–65535。`rateLimitPerMinute=null` 表示无附加版本限流，否则 1–600；与通用 IP/全局限制叠加。规则匹配客户端自报 UA，例如 `AstralParty.Toys Mod/1.0.7 (HandViewerMod)`，不提供防伪身份保证。最多保存 1024 条规则，每个版本限流服务最多跟踪 4096 个 IP/版本组合，满载拒绝新组合，过期后释放容量。升级消息最多 300 字，链接只允许 HTTPS。

禁用返回 `403` / `error=client_version_blocked`，版本频率超限返回 `429` / `error=client_version_rate_limited` 并带 `Retry-After`；JSON 同时含 `message/client/version/upgradeMessage/latestVersion/upgradeUrl`。成功查询的响应 JSON 不变，通过以下响应头传递非强制升级提示：

- `X-Spectator-Upgrade-Message`：URL 编码的 UTF-8 提示；客户端需解码。
- `X-Spectator-Latest-Version`：推荐版本。
- `X-Spectator-Upgrade-Url`：URL 编码的 HTTPS 升级链接；客户端需解码。

旧 Mod 未读取这些字段时不会自动弹窗；设置提示本身不拦截查询。

接口开关示例：

```json
{ "path": "/", "method": "GET", "enabled": false, "statusCode": 503, "message": "<h3>网站维护中</h3><p>公开观战网页端暂时关闭，请稍后访问或使用 Mod 客户端。</p>" }
```

可控制公开网页访问 `GET /` 以及 `GET/POST /query`、`GET /health`、`GET /status`、`POST /auth/import`。关闭公开网页访问（`GET /`）后，通过浏览器访问网页将返回指定的 400–599 状态码，并以 `text/html` 直接渲染 HTML 拒绝信息（支持任意 HTML 标签与样式），同时阻断网页端引导凭据获取（`/ui/config`），但不影响游戏 Mod 客户端直接调用 `/query`；关闭 API 接口后返回 `{ "error":"endpoint_disabled", "message":"..." }`。消息限制为 1–4000 字且支持换行与 HTML，开启后恢复原行为。通用安全与版本策略先执行，授权要求不受开关影响。登录和管理策略接口不能关闭。关闭 `/health` 会影响外部健康检查。两个策略文件与统计文件同目录，保存后立即生效并跨重启保留；请求体校验失败返回 400，持久化失败返回错误且不应用新规则。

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
- `401`：公共 `/status` 缺失或使用失效的 Bearer token，或管理接口未登录/会话已失效（`/query` 不需要令牌）；
- `403`：来源/IP/UA 策略拒绝，或管理端口浏览器跨源写请求被拒绝；
- `404`：在错误端口访问隔离的接口，或路径不存在；
- `405`：方法不支持，例如 `GET /logout`；
- `409`：官方拒绝操作或当前服务状态不适合操作；
- `429`：全局查询间隔、单 IP 限流、登录失败锁定等限制生效；
- `503`：查询队列已满、排队超时、连接不可用或查询失败；
- `504`：查询总时限、TCP 建连或 RPC 操作超时。

## PowerShell 示例

直接查询，无需令牌：

```powershell
$base = "http://192.168.31.2:18743"
$result = Invoke-RestMethod "$base/query?id=C15782F" -UserAgent "SpectatorApiClient/1.0" -TimeoutSec 90

$result.players | ForEach-Object {
  Write-Host "$($_.slot): $($_.nick), 手牌数量=$($_.handCount), 可见=$($_.handKnown)"
  $_.cards | Select-Object cardId,name,battleCost
}
```

管理员登录并导入游戏认证（先在游戏中正常登录）。以下 PowerShell 7 示例从交互提示读取密码，Cookie 仅保存在内存 Web 会话中，不写入密码或 Cookie 文件：

```powershell
$adminBase = "http://127.0.0.1:18744"
$adminSession = $null
$securePassword = Read-Host "管理员密码" -AsSecureString
$loginForm = @{
  password = [System.Net.NetworkCredential]::new("", $securePassword).Password
}
try {
  Invoke-WebRequest "$adminBase/login" -Method Post `
    -ContentType "application/x-www-form-urlencoded" -Body $loginForm `
    -UserAgent "SpectatorAdminClient/1.0" -SessionVariable adminSession | Out-Null

  # 密码错误也会重定向，所以用受保护的 API 确认登录成功。
  Invoke-RestMethod "$adminBase/api/stats" -WebSession $adminSession `
    -UserAgent "SpectatorAdminClient/1.0" | Out-Null

  Invoke-RestMethod "$adminBase/auth/import" -Method Post `
    -WebSession $adminSession -UserAgent "SpectatorAdminClient/1.0" -TimeoutSec 30
} finally {
  $loginForm.Clear()
  $securePassword.Dispose()
  if ($null -ne $adminSession) {
    Invoke-WebRequest "$adminBase/logout" -Method Post -WebSession $adminSession `
      -UserAgent "SpectatorAdminClient/1.0" -ErrorAction SilentlyContinue | Out-Null
    Remove-Variable adminSession -ErrorAction SilentlyContinue
  }
}
```

远端使用时将 `$adminBase` 替换为受控管理入口；HTTPS 反向代理应按前文配置可信代理和协议头。导入成功后按响应提示关闭游戏，避免同一账号并发会话。

## Python 示例

```python
import requests

base = "http://192.168.31.2:18743"
response = requests.get(
    base + "/query",
    params={"id": "C15782F"},
    headers={"User-Agent": "SpectatorApiClient/1.0"},
    timeout=90,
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

`GET /query` 和 `POST /query` 为公开接口，任何能访问业务端口的人都可以用服务端账号发起查询。要限制使用范围，请在反向代理、防火墙或安全组中配置访问控制。管理端口保持原有网络绑定，由安全组/防火墙限制来源，并通过管理员 Cookie 授权敏感操作。
