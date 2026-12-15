"use client";

import { useState } from "react";
import { toast } from "sonner";
import { Check, Copy, ExternalLink, Terminal } from "lucide-react";

const EXAMPLES = {
  curl: `curl -sS "http://127.0.0.1:18743/query?id=C15782F" \\
  -H "User-Agent: SpectatorClient/1.0"`,
  powershell: `$base = "http://127.0.0.1:18743"
$result = Invoke-RestMethod "$base/query?id=C15782F" \`
  -UserAgent "SpectatorClient/1.0" -TimeoutSec 60

$result.players | ForEach-Object {
  Write-Host "$($_.slot): $($_.nick) 手牌=$($_.handCount) 可见=$($_.handKnown)"
  $_.cards | Select-Object cardId, name, battleCost
}`,
  python: `import requests

resp = requests.get(
    "http://127.0.0.1:18743/query",
    params={"id": "C15782F"},
    headers={"User-Agent": "SpectatorClient/1.0"},
    timeout=60,
)
resp.raise_for_status()
data = resp.json()

for player in data["players"]:
    print(player["slot"], player["nick"], player["handKnown"])
    for card in player["cards"]:
        print(" ", card["cardId"], card.get("name"), card.get("battleCost"))`,
  post: `curl -sS -X POST "http://127.0.0.1:18743/query" \\
  -H "Content-Type: application/json" \\
  -H "User-Agent: SpectatorClient/1.0" \\
  -d '{"watchCode":"C15782F"}'`,
} as const;

const ERROR_ROWS = [
  { error: "invalid_watch_code", status: "400", desc: "缺少观战码，或包含控制字符 / 首尾空白" },
  { error: "invalid_region", status: "400", desc: "区服参数无效，仅支持 cn/china（国服）或 int/abroad（国际服）" },
  { error: "unsupported_mode", status: "409", desc: "仅支持官方多人 PVE 观战房间（MapType 4 / 12）" },
  { error: "server_rejected", status: "409", desc: "官方服务器拒绝（serverError 11081 无效/过期、11080 已结束、11079 未开始、11082 已满等）" },
  { error: "resource_version_unsupported", status: "409", desc: "游戏热更后服务端资源版本高于账号凭据，需要管理员同步版本或重新导出凭据" },
  { error: "credentials_expired", status: "409", desc: "当前区服账号的登录凭据已过期（国际服 JWT 有效期约 1 小时），需要重新导出凭据" },
  { error: "no_credentials / accounts_cooling_down", status: "409", desc: "服务端无可用账号或全部账号正在冷却（响应头含 Retry-After）" },
  { error: "rate_limited / client_version_rate_limited", status: "429", desc: "触发单 IP 限流或客户端版本限流（请按 Retry-After 退避）" },
  { error: "query_busy", status: "503", desc: "并发队列或账号节拍已满（响应头含 Retry-After）" },
  { error: "operation_timeout", status: "504", desc: "TCP 建连、RPC 或总查询超时" },
];

const SAMPLE_RESPONSE = `{
  "mode": "pve",
  "officialSpectating": true,
  "status": "ready",
  "reason": null,
  "sampledUtc": "2026-12-14T08:30:00.000Z",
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
      "cards": []
    }
  ]
}`;

export function ApiDocsView() {
  const [lang, setLang] = useState<keyof typeof EXAMPLES>("curl");
  const [copied, setCopied] = useState(false);

  function copyCode(text: string) {
    navigator.clipboard
      .writeText(text)
      .then(() => {
        setCopied(true);
        toast.success("已复制代码片段");
        setTimeout(() => setCopied(false), 1800);
      })
      .catch(() => toast.error("复制失败"));
  }

  return (
    <div className="space-y-6">
      <section className="rounded-2xl border border-zinc-200 bg-white p-6 shadow-xs">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <h1 className="text-xl font-semibold tracking-tight text-zinc-900">开放查手牌 API 文档</h1>
            <p className="mt-1 text-sm text-zinc-500">
              面向 HandViewerMod、工具脚本与第三方集成的无状态观战查询接口；无需令牌，请携带明确的 User-Agent。
            </p>
          </div>
          <div className="flex flex-wrap gap-2">
            <a
              href="/scalar/v1"
              target="_blank"
              rel="noreferrer"
              className="inline-flex items-center gap-1.5 rounded-xl bg-zinc-900 px-3.5 py-2 text-xs font-medium text-white hover:bg-zinc-800"
            >
              <span>打开 Scalar 交互调试</span>
              <ExternalLink className="size-3.5" aria-hidden="true" />
            </a>
            <a
              href="/openapi/v1.json"
              target="_blank"
              rel="noreferrer"
              className="inline-flex items-center gap-1.5 rounded-xl border border-zinc-200 bg-white px-3.5 py-2 text-xs font-medium text-zinc-700 hover:bg-zinc-50"
            >
              <span>OpenAPI JSON</span>
              <ExternalLink className="size-3.5" aria-hidden="true" />
            </a>
          </div>
        </div>
      </section>

      {/* Endpoints */}
      <section className="rounded-2xl border border-zinc-200 bg-white p-6 shadow-xs">
        <h2 className="text-base font-semibold text-zinc-900">接口列表</h2>
        <div tabIndex={0} role="region" aria-label="接口列表" className="mt-3 overflow-x-auto">
          <table className="w-full border-separate border-spacing-0 text-left text-sm">
            <thead>
              <tr className="border-b border-zinc-200 text-xs font-medium text-zinc-500">
                <th scope="col" className="border-b border-zinc-200 py-2.5 pr-4">方法</th>
                <th scope="col" className="border-b border-zinc-200 py-2.5 pr-4">路径</th>
                <th scope="col" className="border-b border-zinc-200 py-2.5">说明</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-zinc-100 text-zinc-700">
              <tr>
                <td className="py-3 pr-4"><span className="rounded bg-emerald-50 px-2 py-0.5 font-mono text-xs font-semibold text-emerald-700">GET</span></td>
                <td className="py-3 pr-4 font-mono text-xs">/query?id=&lt;观战码&gt;&amp;region=cn|int</td>
                <td className="py-3 text-xs">按观战码查询 PVE 房间四名玩家手牌（region 可选，默认 cn/china；国际服传 int/abroad；兼容 /api/query）</td>
              </tr>
              <tr>
                <td className="py-3 pr-4"><span className="rounded bg-blue-50 px-2 py-0.5 font-mono text-xs font-semibold text-blue-700">POST</span></td>
                <td className="py-3 pr-4 font-mono text-xs">/query</td>
                <td className="py-3 text-xs">同上，JSON 请求体 <code className="rounded bg-zinc-100 px-1 py-0.5">{`{"watchCode":"...","region":"cn|int"}`}</code>（region 可省略）</td>
              </tr>
              <tr>
                <td className="py-3 pr-4"><span className="rounded bg-emerald-50 px-2 py-0.5 font-mono text-xs font-semibold text-emerald-700">GET</span></td>
                <td className="py-3 pr-4 font-mono text-xs">/api/system</td>
                <td className="py-3 text-xs">公开服务健康度、可用账号数量与运行模式</td>
              </tr>
              <tr>
                <td className="py-3 pr-4"><span className="rounded bg-emerald-50 px-2 py-0.5 font-mono text-xs font-semibold text-emerald-700">GET</span></td>
                <td className="py-3 pr-4 font-mono text-xs">/health</td>
                <td className="py-3 text-xs">容器存活探针</td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>

      {/* Code Examples */}
      <section className="rounded-2xl border border-zinc-200 bg-white p-6 shadow-xs">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-2">
            <Terminal className="size-4 text-zinc-500" aria-hidden="true" />
            <h2 className="text-base font-semibold text-zinc-900">调用示例</h2>
          </div>

          <div className="flex items-center gap-1 rounded-lg bg-zinc-100 p-1">
            {(["curl", "post", "powershell", "python"] as const).map((k) => (
              <button
                key={k}
                type="button"
                onClick={() => setLang(k)}
                className={`rounded-md px-2.5 py-1 text-xs font-medium transition-colors ${
                  lang === k ? "bg-white text-zinc-900 shadow-2xs" : "text-zinc-600 hover:text-zinc-900"
                }`}
              >
                {k === "curl" ? "curl (GET)" : k === "post" ? "curl (POST)" : k === "powershell" ? "PowerShell" : "Python"}
              </button>
            ))}
          </div>
        </div>

        <div className="relative mt-4">
          <button
            type="button"
            onClick={() => copyCode(EXAMPLES[lang])}
            className="absolute top-3 right-3 inline-flex items-center gap-1 rounded-lg bg-zinc-800 px-2.5 py-1 text-xs text-zinc-200 hover:bg-zinc-700"
          >
            {copied ? <Check className="size-3.5 text-emerald-400" /> : <Copy className="size-3.5" />}
            <span>{copied ? "已复制" : "复制"}</span>
          </button>
          <pre className="overflow-x-auto rounded-xl bg-zinc-950 p-4 pr-24 font-mono text-xs leading-relaxed text-zinc-100">
            <code>{EXAMPLES[lang]}</code>
          </pre>
        </div>
      </section>

      {/* Response Sample & Rules */}
      <section className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        <div className="rounded-2xl border border-zinc-200 bg-white p-6 shadow-xs">
          <h2 className="text-base font-semibold text-zinc-900">响应示例（HTTP 200）</h2>
          <pre className="mt-3 max-h-96 overflow-auto rounded-xl bg-zinc-950 p-4 font-mono text-xs leading-relaxed text-zinc-100">
            <code>{SAMPLE_RESPONSE}</code>
          </pre>
        </div>

        <div className="rounded-2xl border border-zinc-200 bg-white p-6 shadow-xs">
          <h2 className="text-base font-semibold text-zinc-900">重要字段与协议约定</h2>
          <ul className="mt-3 space-y-2.5 text-xs leading-relaxed text-zinc-600">
            <li>
              <strong className="text-zinc-900">手牌可见性（handKnown）</strong>：每名玩家独立判定。仅当{" "}
              <code className="rounded bg-zinc-100 px-1 py-0.5">handKnown=true</code> 时读取{" "}
              <code className="rounded bg-zinc-100 px-1 py-0.5">cards</code>；为{" "}
              <code className="rounded bg-zinc-100 px-1 py-0.5">false</code> 时仅代表服务器下发了张数，服务端绝不猜测补牌。
            </li>
            <li>
              <strong className="text-zinc-900">卡牌实例 ID（cardUid）</strong>：同名卡牌可能存在多张，请按{" "}
              <code className="rounded bg-zinc-100 px-1 py-0.5">cardUid</code> 区分，不要用{" "}
              <code className="rounded bg-zinc-100 px-1 py-0.5">cardId</code> 去重。
            </li>
            <li>
              <strong className="text-zinc-900">并发合并与微缓存</strong>：同一观战码的并发请求自动合并为一次官方查询，结果附带约 1.5 秒微缓存（响应头{" "}
              <code className="rounded bg-zinc-100 px-1 py-0.5">X-Spectator-Cache: HIT/MISS</code>）。
            </li>
            <li>
              <strong className="text-zinc-900">客户端升级提示头</strong>：若管理员配置了版本升级建议，成功响应会附带{" "}
              <code className="rounded bg-zinc-100 px-1 py-0.5">X-Spectator-Upgrade-Message</code>、
              <code className="rounded bg-zinc-100 px-1 py-0.5">X-Spectator-Latest-Version</code> 与{" "}
              <code className="rounded bg-zinc-100 px-1 py-0.5">X-Spectator-Upgrade-Url</code>（URL 编码）。
            </li>
          </ul>
        </div>
      </section>

      {/* Error Codes */}
      <section className="rounded-2xl border border-zinc-200 bg-white p-6 shadow-xs">
        <h2 className="text-base font-semibold text-zinc-900">错误码对照</h2>
        <div tabIndex={0} role="region" aria-label="错误码对照表" className="mt-3 overflow-x-auto">
          <table className="w-full border-separate border-spacing-0 text-left text-xs">
            <thead>
              <tr className="text-zinc-500">
                <th scope="col" className="border-b border-zinc-200 py-2.5 pr-4 font-medium">error</th>
                <th scope="col" className="border-b border-zinc-200 py-2.5 pr-4 font-medium">HTTP</th>
                <th scope="col" className="border-b border-zinc-200 py-2.5 font-medium">含义</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-zinc-100 text-zinc-700">
              {ERROR_ROWS.map((row) => (
                <tr key={row.error}>
                  <td className="py-2.5 pr-4 font-mono text-zinc-900">{row.error}</td>
                  <td className="py-2.5 pr-4 font-mono text-zinc-600">{row.status}</td>
                  <td className="py-2.5">{row.desc}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </div>
  );
}
