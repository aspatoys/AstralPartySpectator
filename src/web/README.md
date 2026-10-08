# 吉星派对 · 观战台

React + TypeScript + Vite + Tailwind CSS 的本地临时观战页面，展示官方 PVE 观战快照中的四位玩家、公开属性和实际可见的手牌。不会生成示例手牌。星币采用游戏正式名称。

## 构建

```powershell
pnpm install
pnpm check
pnpm build
```

生产产物写入 `dist/`，由 StandaloneSpectator 的 ASP.NET 服务在 `http://127.0.0.1:18743/` 同源提供（Docker 镜像会把 `dist` 复制进 `wwwroot`）。仓库中的 `src/api/wwwroot/` 是本地直接运行 API 时使用的已构建页面；修改前端后也要将新的 `dist/` 内容同步到这里。构建不会启动常驻服务器。开发时可运行 `pnpm dev`，Vite 会把 API 请求代理到 18743；正式使用应打开 ASP.NET 服务的地址。

卡面源文件保存在 `src/assets/cards/`，来自 `StarEngine/Grouped/卡面`；页面按 `UT_HandCard_<卡牌 ID>.png` 匹配并合并同 ID 的手牌，缺图时使用服务提供的图标或 ID。页眉图片保存在 `src/assets/UT_Item_PlayerPhoto_70902.png`。

## API 约定

- `GET /query?id=<观战码>`：公开接口，无需令牌，单次请求直接返回查询结果。玩家按 `slot` 排列，至多四人。
- `GET /ui/config`：请求头 `X-Spectator-UI: 1`，返回 `{ token }`。令牌只存在页面内存，不写入浏览器持久存储。
- 其余 API 使用 `Authorization: Bearer <token>`。
- `GET /status`：至少提供 `authenticated`，房间 ID 可以来自 `spectator.roomId` 或 `roomId`；可提供 `loginAttempted`。
- 查询结果字段：`{ mode, officialSpectating, status, reason, sampledUtc, roomId, playerId, handCount, cards, players }`；顶层 `playerId`/`cards`/`handCount` 是被查询玩家自己的视图。玩家字段为 `playerId, slot, nick, heroId?, heroName?, hp?, maxHp?, gold?, attack?, defense?, handKnown, handCount?, cards`。
- 卡牌字段为 `cardUid, cardId, purifyNum?, isTemp?, battleCost?, name?, description?, baseCost?, iconUrl?`。本地化字段与图标 URL 可由服务的目录表提供；缺失时保留真实 ID，不猜测名称。图标不是必须字段。

输入观战码后点击查询，页面调用 `GET /query?id=...` 并在本次响应中直接显示结果；每次查询都是独立请求，不保留上一次结果。定时只轮询 `/status` 显示本地服务与认证状态。`handKnown: false` 时即使包含卡牌数组也不显示，避免把被遮蔽的数据误作可见手牌。页面不接收或保存游戏账号凭据。
