using StandaloneSpectator.Services;

namespace StandaloneSpectator;

public static class EndpointPolicyResponse
{
    public static async Task WriteAsync(HttpContext context, EndpointPolicy policy)
    {
        context.Response.StatusCode = policy.StatusCode;
        var path = context.Request.Path.Value ?? "";
        bool isWebPage = path == "" || path == "/" || path.Equals("/index.html", StringComparison.OrdinalIgnoreCase);
        string accept = context.Request.Headers.Accept.ToString();
        bool acceptsHtml = accept.Contains("text/html");
        bool prefersJson = accept.Contains("application/json") && !acceptsHtml;

        if ((isWebPage || acceptsHtml) && !prefersJson)
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync(RenderHtml(policy.StatusCode, policy.Message));
        }
        else
        {
            await context.Response.WriteAsJsonAsync(new { error = "endpoint_disabled", message = policy.Message });
        }
    }

    public static string RenderHtml(int statusCode, string message)
    {
        string bodyContent = (message ?? "").Trim();
        if (!bodyContent.Contains('<') || !bodyContent.Contains('>'))
        {
            bodyContent = System.Net.WebUtility.HtmlEncode(bodyContent).Replace("\n", "<br />");
        }

        return $$"""
        <!DOCTYPE html>
        <html lang="zh-CN">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1.0">
          <title>服务提示 - 吉星派对 观战台</title>
          <style>
            :root {
              --bg: #090d16;
              --card-bg: rgba(15, 23, 42, 0.88);
              --border: rgba(56, 189, 248, 0.22);
              --text: #f1f5f9;
              --text-muted: #94a3b8;
              --accent: #06b6d4;
              --accent-glow: rgba(6, 182, 212, 0.16);
              --rose: #f43f5e;
              --rose-bg: rgba(244, 63, 94, 0.12);
              --rose-border: rgba(244, 63, 94, 0.35);
            }
            * { box-sizing: border-box; margin: 0; padding: 0; }
            body {
              min-height: 100vh;
              display: flex;
              align-items: center;
              justify-content: center;
              background: var(--bg);
              background-image: radial-gradient(circle at 50% 25%, rgba(6, 182, 212, 0.08), transparent 70%);
              font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, "PingFang SC", "Hiragino Sans GB", "Microsoft YaHei", sans-serif;
              color: var(--text);
              padding: 20px;
            }
            .card {
              max-width: 580px;
              width: 100%;
              background: var(--card-bg);
              border: 1px solid var(--border);
              border-radius: 16px;
              padding: 32px 28px;
              box-shadow: 0 20px 40px -15px rgba(0, 0, 0, 0.6), 0 0 35px var(--accent-glow);
              backdrop-filter: blur(16px);
              text-align: center;
            }
            .badge {
              display: inline-flex;
              align-items: center;
              gap: 6px;
              padding: 4px 14px;
              border-radius: 9999px;
              font-size: 12px;
              font-weight: 600;
              font-family: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
              background: var(--rose-bg);
              color: var(--rose);
              border: 1px solid var(--rose-border);
              margin-bottom: 20px;
            }
            .badge-dot {
              width: 8px;
              height: 8px;
              border-radius: 50%;
              background: currentColor;
            }
            .title {
              font-size: 22px;
              font-weight: 700;
              color: var(--text);
              letter-spacing: -0.02em;
              margin-bottom: 8px;
            }
            .subtitle {
              font-size: 13px;
              color: var(--text-muted);
              margin-bottom: 24px;
            }
            .divider {
              height: 1px;
              background: var(--border);
              margin-bottom: 24px;
            }
            .content-box {
              background: rgba(2, 6, 23, 0.55);
              border: 1px solid rgba(255, 255, 255, 0.08);
              border-radius: 12px;
              padding: 20px;
              text-align: left;
              font-size: 14px;
              line-height: 1.75;
              color: #cbd5e1;
              word-break: break-word;
            }
            .content-box a {
              color: var(--accent);
              text-decoration: underline;
              transition: color 0.15s;
            }
            .content-box a:hover {
              color: #67e8f9;
            }
            .content-box p {
              margin-bottom: 12px;
            }
            .content-box p:last-child {
              margin-bottom: 0;
            }
            .content-box h1, .content-box h2, .content-box h3, .content-box h4 {
              color: #fff;
              margin: 14px 0 8px 0;
            }
            .content-box h1:first-child, .content-box h2:first-child, .content-box h3:first-child {
              margin-top: 0;
            }
            .content-box ul, .content-box ol {
              margin: 8px 0 12px 20px;
            }
            .footer {
              margin-top: 24px;
              font-size: 12px;
              color: var(--text-muted);
            }
          </style>
        </head>
        <body>
          <div class="card">
            <div class="badge">
              <span class="badge-dot"></span>
              <span>HTTP {{statusCode}} · 访问受限</span>
            </div>
            <h1 class="title">网页访问已关闭</h1>
            <p class="subtitle">吉星派对 官方 PVE 观战台</p>
            <div class="divider"></div>
            <div class="content-box">
              {{bodyContent}}
            </div>
            <p class="footer">如需使用观战功能，可尝试使用游戏 Mod 客户端直接查询。</p>
          </div>
        </body>
        </html>
        """;
    }
}
