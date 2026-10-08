# 观战台管理界面

独立的 React + TypeScript + Vite 应用。所有源文件、依赖锁文件与构建配置位于 `src/admin/`。

## 构建

```sh
cd src/admin
pnpm install --frozen-lockfile
pnpm run build
```

构建产物为 `src/admin/dist/index.html` 和 `src/admin/dist/assets/`。将 `dist/` 的**内容**复制到 API 的 `wwwroot/admin666999/`（使 `wwwroot/admin666999/index.html` 存在），由服务端分别把 HTML 映射到 `/admin666999` 与 `/admin666999/`，把静态资源映射到 `/admin666999/assets/*`。Vite `base` 固定为 `/admin666999/`，无需改写生成的资源 URL。不要把 `node_modules` 或源码发布到服务器。

## 后端接口

- `GET /admin666999/api/stats`：带同源 Cookie 请求。未登录返回 401；成功返回 `StatsCollector.Snapshot()` JSON。
- `POST /admin666999/login`：原生表单字段 `password`；服务器登录后设置 Cookie 并跳转。密码错误可跳转 `/admin666999?error=1`。
- `POST /admin666999/logout`：清除会话并跳转。页面使用原生表单提交。

登录或退出依赖服务器重定向；页面通过 stats API 的 401 判定未登录，不在浏览器存储管理凭据。刷新按钮再次获取统计快照。请求表通过 `/admin666999/api/requests` 在服务端筛选并分页，可搜索已保存的历史记录；页面分别展示可检索数量和累计数量。首次升级仅能迁移旧版保留的最多 300 条明细，更早的请求无法恢复。顶部累计数字、排行及趋势不受筛选影响。趋势小时桶最多为 72 个有记录的时段，缺失时段不补零。

## 验证

`pnpm run build` 同时执行 TypeScript 检查和 Vite 生产构建。集成后请分别验证未登录访问显示登录框、正确密码后统计显示、错误密码提示、API 401 时回到登录框，以及退出后 Cookie 被服务端清除。移动端可用浏览器设备模式检查 375px 宽度，最近请求表允许横向滚动。
