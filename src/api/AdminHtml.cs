using System.Text.Json;

namespace StandaloneSpectator;

public static class AdminHtml
{
    private const string AdminPath="/admin666999";

    public static string AdminLoginHtml(bool error)=>$$"""
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>观战台 · 管理</title>
<style>
:root{color-scheme:dark}
body{margin:0;min-height:100vh;display:grid;place-items:center;font:15px/1.6 -apple-system,Segoe UI,Roboto,"Microsoft YaHei",sans-serif;background:#0d1117;color:#e6edf3}
form{background:#161b22;border:1px solid #21262d;border-radius:14px;padding:28px;width:min(90vw,340px)}
h1{font-size:18px;margin:0 0 6px}
p{color:#8b949e;margin:0 0 16px;font-size:13px}
input,button{width:100%;box-sizing:border-box;font:inherit;border-radius:8px}
input{padding:10px 12px;background:#0d1117;border:1px solid #30363d;color:#e6edf3;margin-bottom:12px}
button{padding:10px 12px;background:#238636;border:1px solid #2ea043;color:#fff;font-weight:600;cursor:pointer}
.err{color:#ff7b72;font-size:13px;min-height:18px;margin:0 0 8px}
</style>
</head>
<body>
<form method="post" action="{{AdminPath}}">
<h1>观战台管理</h1>
<p>仅限局域网访问。请输入管理密码。</p>
<div class="err">{{(error?"密码错误，请重试。":"")}}</div>
<input type="password" name="password" autocomplete="current-password" placeholder="管理密码" autofocus required>
<button type="submit">进入</button>
</form>
</body>
</html>
""";

    public static string AdminStatsHtml(StatsCollector stats)
    {
        const string template = """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>观战台 · 访问统计</title>
<style>
:root{color-scheme:dark}
*{box-sizing:border-box}
body{margin:0;font:14px/1.5 -apple-system,Segoe UI,Roboto,"Microsoft YaHei",sans-serif;background:#0d1117;color:#e6edf3}
header{padding:16px 22px;border-bottom:1px solid #21262d;display:flex;flex-wrap:wrap;gap:12px;align-items:baseline;justify-content:space-between;position:sticky;top:0;background:#0d1117;z-index:2}
h1{font-size:17px;margin:0}
h2{font-size:13px;color:#8b949e;text-transform:uppercase;letter-spacing:.06em;margin:0 0 8px}
a{color:#58a6ff;text-decoration:none}
a:hover{text-decoration:underline}
.wrap{padding:18px 22px;max-width:1200px;margin:0 auto}
.cards{display:grid;grid-template-columns:repeat(auto-fill,minmax(140px,1fr));gap:12px;margin-bottom:20px}
.card{background:#161b22;border:1px solid #21262d;border-radius:10px;padding:12px 14px}
.card .v{font-size:22px;font-weight:700}
.card .k{color:#8b949e;font-size:12px;margin-top:2px}
section{margin:0 0 24px}
table{border-collapse:collapse;width:100%;font-size:13px}
th,td{text-align:left;padding:6px 10px;border-bottom:1px solid #21262d;vertical-align:top}
th{color:#8b949e;font-weight:600;position:sticky;top:0;background:#161b22}
td.n,th.n{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}
.mono{font-family:ui-monospace,SFMono-Regular,Consolas,monospace;font-size:12px;word-break:break-all}
.tag{font-size:11px;padding:1px 7px;border-radius:6px;white-space:nowrap}
.tag.ext{background:#3d1d1d;color:#ff7b72}
.tag.lan{background:#12331d;color:#3fb950}
.scroll{max-height:420px;overflow:auto;border:1px solid #21262d;border-radius:10px}
.grid2{display:grid;grid-template-columns:1fr 1fr;gap:20px}
@media(max-width:760px){.grid2{grid-template-columns:1fr}}
</style>
</head>
<body>
<header>
<h1>观战台 · 访问统计</h1>
<div><a href="?format=json">JSON</a> · <a href="?logout=1">退出</a></div>
</header>
<div class="wrap" id="app"></div>
<script>
const D = /*DATA*/;
const since = t => new Date(t).toLocaleString('zh-CN',{hour12:false});
const esc = s => String(s).replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
const kv = (title,rows) => `<section><h2>${title}</h2><div class="scroll"><table><tbody>${rows.map(r=>`<tr><td class="mono">${esc(r.key)}</td><td class="n">${r.count}</td></tr>`).join('')}</tbody></table></div></section>`;
const recentRows = D.recent.map(r=>`<tr><td>${since(r.time)}</td><td><span class="tag ${r.external?'ext':'lan'}">${r.external?'外网':'局域网'}</span></td><td class="mono">${esc(r.ip)}</td><td>${esc(r.method)}</td><td class="mono">${esc(r.path)}</td><td class="n">${r.status}</td><td class="mono">${esc(r.userAgent)}</td></tr>`).join('');
document.getElementById('app').innerHTML = `
<div class="cards">
<div class="card"><div class="v">${D.totalRequests}</div><div class="k">总请求</div></div>
<div class="card"><div class="v">${D.uniqueIps}</div><div class="k">独立 IP</div></div>
<div class="card"><div class="v">${D.uniqueUserAgents}</div><div class="k">独立 UA</div></div>
<div class="card"><div class="v">${D.lanRequests}</div><div class="k">局域网请求</div></div>
<div class="card"><div class="v">${D.externalRequests}</div><div class="k">外网请求</div></div>
<div class="card"><div class="v">${Math.floor(D.uptimeSeconds/3600)}h${Math.floor(D.uptimeSeconds%3600/60)}m</div><div class="k">运行时长</div></div>
</div>
<p style="color:#8b949e;font-size:12px">启动于 ${since(D.startedUtc)}${D.firstSeenUtc?' · 数据始于 '+since(D.firstSeenUtc):''} · ${D.persisted?'已持久化到 '+esc(D.statsFile):'仅内存，重启清零'}</p>
<div class="grid2">${kv('按路径',D.byPath)}${kv('按 IP',D.byIp)}</div>
<div class="grid2">${kv('按 User-Agent',D.byUserAgent)}${kv('按状态码',D.byStatus)}</div>
${kv('按天',D.byDay)}
<section><h2>最近请求</h2><div class="scroll"><table><thead><tr><th>时间</th><th>来源</th><th>IP</th><th>方法</th><th>路径</th><th class="n">状态</th><th>User-Agent</th></tr></thead><tbody>${recentRows}</tbody></table></div></section>`;
</script>
</body>
</html>
""";
        return template.Replace("/*DATA*/",JsonSerializer.Serialize(stats.Snapshot()));
    }
}