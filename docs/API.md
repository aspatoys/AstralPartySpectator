# AstralPartySpectator 纯 API 调用说明

本文说明如何不使用 React 页面，直接通过 HTTP 调用 ASP.NET API。API 只监听配置的服务地址；默认本机开发地址为 `http://127.0.0.1:18743`，远端 Compose 示例为 `http://192.168.31.2:18743`。

## 工作方式

当前推荐接口是一次性查询：

```text
POST /query
  ├─ 使用服务端认证文件创建临时 TCP 连接
  ├─ 登录官方服务器
  ├─ 提交观战码
  ├─ 获取官方 PVE 房间快照和四名玩家数据
  ├─ 请求退出观战
  └─ 关闭 TCP 连接并返回 JSON
```

服务端不会长期监听房间，也不会为一次查询保留游戏连接。API 同一时间只允许一个查询，避免同一账号建立多个连接互相踢下线。

查询结果会保存在服务进程内存中，可通过 `GET /state` 读取最近一次结果；服务重启后结果消失。

## 认证令牌

浏览器或脚本先通过同源引导接口获取本次 API 进程的临时 Bearer token：

```http
GET /ui/config
X-Spectator-UI: 1
```

响应：

```json
{"token":"<随机令牌>"}
```

之后所有数据接口都带：

```http
Authorization: Bearer <token>
```

`/health` 不需要令牌；生产部署建议只通过受信任的反向代理或局域网访问。不要把 token、认证缓存、`Sid`、`Extra` 或 `ConnectC2S` 内容写入日志。

## 接口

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

### 查询观战码

```http
POST /query
Authorization: Bearer <token>
Content-Type: application/json

{"watchCode":"C15782F"}
```

成功返回 HTTP `200`，响应包含四名玩家：

```json
{
  "mode": "pve",
  "officialSpectating": true,
  "status": "ready",
  "roomId": "733615",
  "playerId": "1744079",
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
      "handCount": 5,
      "handReason": "authoritative",
      "cards": [
        {
          "cardUid": 1,
          "cardId": 21012,
          "name": "对怪激光",
          "description": "卡牌描述",
          "purifyNum": 0,
          "isTemp": false,
          "battleCost": 0,
          "baseCost": 0
        }
      ]
    }
  ],
  "sampledUtc": "2026-10-07T13:22:03.942675Z"
}
```

`players` 最多四名，按 `slot` 排序。每名玩家的手牌独立判断：

- `handKnown=true`：服务器提供了经过校验的完整牌面，可以读取 `cards`；
- `handKnown=false`：服务器可能只提供了数量，或者牌面被掩码/数据不完整；此时 `cards=[]`，不要推断牌面；
- `handCount` 可以在 `handKnown=false` 时仍然有值；它只代表数量，不代表牌面可见；
- `handReason="server_masked_or_incomplete"` 表示牌面不可用；
- `cardUid` 是牌实例 ID，`cardId` 是卡牌定义 ID；不要用 `cardId` 去重。

### 最近一次查询结果

```http
GET /state
Authorization: Bearer <token>
```

成功返回最近一次 `/query` 的结果。没有查询结果时返回 HTTP `503`：

```json
{"error":"state_unavailable"}
```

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
{"status":"authentication_loaded","next":"Close the game before POST /login to avoid concurrent account sessions."}
```

认证交接文件包含敏感材料。它不会通过 HTTP 返回，也不应上传到 GitHub。认证文件只应由受信任的管理员导入。

### 验证认证连接

```http
POST /login
Authorization: Bearer <token>
Content-Type: application/json

{}
```

这一步只验证当前认证是否能够登录官方服务器；一次性 `/query` 会再次创建自己的临时连接。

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
- `400`：请求体或观战码格式错误；
- `401`：Bearer token 缺失或失效；
- `409`：官方拒绝操作或当前服务状态不适合操作；
- `503`：没有可用查询结果、连接不可用或状态过期。

## PowerShell 示例

```powershell
$base = "http://192.168.31.2:18743"
$token = (Invoke-RestMethod "$base/ui/config" -Headers @{
  "X-Spectator-UI" = "1"
}).token
$headers = @{ Authorization = "Bearer $token" }

$result = Invoke-RestMethod "$base/query" `
  -Method Post `
  -Headers $headers `
  -ContentType "application/json" `
  -Body (@{ watchCode = "C15782F" } | ConvertTo-Json)

$result.players | ForEach-Object {
  Write-Host "$($_.slot): $($_.nick), 手牌数量=$($_.handCount), 可见=$($_.handKnown)"
  $_.cards | Select-Object cardId,name,battleCost
}
```

## Python 示例

```python
import requests

base = "http://192.168.31.2:18743"
token = requests.get(
    base + "/ui/config",
    headers={"X-Spectator-UI": "1"},
    timeout=8,
).json()["token"]
headers = {"Authorization": f"Bearer {token}"}

response = requests.post(
    base + "/query",
    headers=headers,
    json={"watchCode": "C15782F"},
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
