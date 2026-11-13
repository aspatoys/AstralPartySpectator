import { useEffect, useState } from 'react'
import { ROOT } from '../utils'
import './ClientActivityTab.css'

type Policy = { path: string; method: string; enabled: boolean; statusCode: number; message: string }

export function EndpointPoliciesTab({ onUnauthorized }: { onUnauthorized: () => void }) {
  const [rules, setRules] = useState<Policy[]>([])
  const [editing, setEditing] = useState<Policy | null>(null)
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [revision, setRevision] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    fetch(`${ROOT}/api/endpoint-policies`, { signal: controller.signal, cache: 'no-store' }).then(async response => {
      if (response.status === 401) { onUnauthorized(); return }
      if (!response.ok) throw new Error(`加载失败（HTTP ${response.status}）`)
      const data = await response.json() as { policies: Policy[] }
      if (!controller.signal.aborted) setRules(data.policies)
    }).catch(e => { if (!controller.signal.aborted) setNotice(String(e)) })
    return () => controller.abort()
  }, [onUnauthorized, revision])

  const save = async () => {
    if (!editing) return
    setBusy(true); setNotice('')
    try {
      const response = await fetch(`${ROOT}/api/endpoint-policies`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(editing),
        signal: AbortSignal.timeout(15000)
      })
      if (response.status === 401) { onUnauthorized(); return }
      const data = await response.json() as { policies: Policy[]; message?: string }
      if (!response.ok) throw new Error(data.message ?? `保存失败（HTTP ${response.status}）`)
      setRules(data.policies)
      setEditing(null)
      setNotice('接口与网页访问策略已保存并立即生效。')
    } catch (e) {
      setNotice(e instanceof Error ? e.message : '保存失败')
    } finally {
      setBusy(false)
    }
  }

  const webRule = rules.find(r => r.method === 'GET' && r.path === '/')

  return (
    <section className="dash-panel client-activity">
      <div className="panel-title-row">
        <div>
          <h2 className="panel-title">接口与网页访问开关</h2>
          <p className="panel-desc">按请求方法独立控制接口与公开网页访问。关闭后返回指定错误状态码和拒绝信息；恢复无需重启。</p>
        </div>
        <button className="ghost-btn" onClick={() => setRevision(v => v + 1)}>刷新</button>
      </div>

      {webRule && (
        <div className={`web-access-banner ${webRule.enabled ? '' : 'disabled'}`}>
          <div>
            <h3>
              <span>{webRule.enabled ? '🟢' : '🔴'}</span>
              <span>公开网页端访问: <strong>{webRule.enabled ? '已开启 (正常开放)' : '已关闭 (拦截并显示拒绝信息)'}</strong></span>
            </h3>
            <p>
              {webRule.enabled
                ? '所有访客均可正常通过浏览器访问吉星派对观战网页端首页。'
                : `已配置关闭拦截（HTTP ${webRule.statusCode}）。浏览器打开网页将渲染 HTML 拒绝信息。`}
            </p>
          </div>
          <button
            className="ghost-btn"
            onClick={() => {
              setEditing({ ...webRule })
              setNotice('')
            }}
          >
            {webRule.enabled ? '配置 / 关闭网页访问' : '配置 / 开启网页访问'}
          </button>
        </div>
      )}

      <p className="client-note">
        管理登录与策略管理接口不提供关闭选项，确保可以恢复服务。关闭 /health 会使外部健康检查失败。关闭公开网页访问（GET /）不会影响游戏 Mod 客户端的直接查询。通用安全检查仍优先执行。
      </p>

      {notice && <p role="status">{notice}</p>}

      <div className="table-responsive">
        <table className="data-table">
          <thead>
            <tr>
              <th>接口 / 服务</th>
              <th>说明</th>
              <th>状态</th>
              <th>关闭响应</th>
              <th>拒绝信息</th>
              <th>操作</th>
            </tr>
          </thead>
          <tbody>
            {rules.map(rule => {
              const isWeb = rule.method === 'GET' && rule.path === '/'
              const desc = isWeb
                ? '公开观战台前端网页 (HTML 渲染)'
                : rule.path.startsWith('/query')
                ? '观战数据查询接口'
                : rule.path.startsWith('/player')
                ? '玩家 UID 公开资料查询接口'
                : rule.path.startsWith('/health')
                ? '服务存活健康检查'
                : rule.path.startsWith('/status')
                ? '服务状态检查接口'
                : rule.path.startsWith('/auth')
                ? '游戏凭据交接导入'
                : 'API 接口'

              return (
                <tr key={`${rule.method} ${rule.path}`}>
                  <td>
                    <code>{rule.method} {rule.path}</code>
                    {isWeb && <span style={{ marginLeft: 6, fontSize: 11, padding: '1px 6px', borderRadius: 4, background: 'rgba(56,189,248,0.15)', color: '#38bdf8' }}>网页页面</span>}
                  </td>
                  <td style={{ fontSize: 12, color: 'var(--text-secondary, #a9b8ce)' }}>{desc}</td>
                  <td>
                    <span style={{ color: rule.enabled ? '#34d399' : '#f87171', fontWeight: 600 }}>
                      {rule.enabled ? '已开启' : '已关闭'}
                    </span>
                  </td>
                  <td>HTTP {rule.statusCode}</td>
                  <td style={{ maxWidth: 300, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }} title={rule.message}>
                    {rule.message}
                  </td>
                  <td>
                    <button
                      className="ghost-btn"
                      onClick={() => {
                        setEditing({ ...rule })
                        setNotice('')
                      }}
                    >
                      配置
                    </button>
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>

      {editing && (
        <form className="client-editor" onSubmit={e => { e.preventDefault(); void save() }}>
          <h3>
            {editing.method === 'GET' && editing.path === '/' ? '配置公开网页访问 (GET /)' : `配置接口 ${editing.method} ${editing.path}`}
          </h3>

          <label className="client-checkbox">
            <input
              type="checkbox"
              checked={editing.enabled}
              disabled={busy}
              onChange={e => setEditing({ ...editing, enabled: e.target.checked })}
            />
            {editing.method === 'GET' && editing.path === '/'
              ? '开启网页访问（勾选开放网页浏览，取消勾选将拦截网页并渲染拒绝信息）'
              : '开启接口'}
          </label>

          <div className="client-editor-grid">
            <label>
              关闭时响应 HTTP 状态码 (400–599)
              <input
                type="number"
                required
                min={400}
                max={599}
                disabled={busy}
                value={editing.statusCode}
                onChange={e => setEditing({ ...editing, statusCode: Number(e.target.value) })}
              />
            </label>
            <div className="client-wide">
              <label>
                关闭时拒绝信息 (支持直接输入 HTML)
                <textarea
                  rows={editing.method === 'GET' && editing.path === '/' ? 5 : 3}
                  required
                  maxLength={4000}
                  disabled={busy}
                  value={editing.message}
                  onChange={e => setEditing({ ...editing, message: e.target.value })}
                  placeholder="输入拒绝或维护信息，支持使用 <h3>, <p>, <a>, <b>, <span style=...> 等 HTML 标签。"
                />
              </label>
              <p className="client-note" style={{ margin: '6px 0 0 0' }}>
                {editing.method === 'GET' && editing.path === '/'
                  ? '网页端关闭后，浏览器访问将返回上述状态码并渲染此 HTML 页面。支持任意 HTML 标签与行内样式。'
                  : '建议维护用 503，停用用 403。API 接口关闭后将返回 JSON 格式拒绝错误。'}
              </p>
            </div>
          </div>

          {editing.method === 'GET' && editing.path === '/' && (
            <div className="html-preview-box">
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 12 }}>
                <strong style={{ fontSize: 13, color: '#38bdf8' }}>📄 网页拒绝信息 HTML 实时渲染预览:</strong>
                <span style={{ fontSize: 11, padding: '2px 8px', borderRadius: 9999, background: 'rgba(244,63,94,0.15)', color: '#f43f5e', border: '1px solid rgba(244,63,94,0.3)' }}>
                  HTTP {editing.statusCode} · 访问受限
                </span>
              </div>
              <div
                className="html-preview-content"
                dangerouslySetInnerHTML={{ __html: editing.message }}
              />
            </div>
          )}

          <div style={{ marginTop: 12 }}>
            <span style={{ fontSize: 12, color: 'var(--text-secondary, #a9b8ce)' }}>JSON API 响应预览:</span>
            <pre style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', marginTop: 4 }}>
              {JSON.stringify({ error: 'endpoint_disabled', message: editing.message }, null, 2)}
            </pre>
          </div>

          <div className="client-actions" style={{ marginTop: 16 }}>
            <button type="submit" className="ghost-btn" disabled={busy}>
              {busy ? '保存中…' : editing.enabled ? '保存并开启' : '保存并关闭'}
            </button>
            <button type="button" className="ghost-btn" disabled={busy} onClick={() => setEditing(null)}>
              取消
            </button>
          </div>
        </form>
      )}
    </section>
  )
}
