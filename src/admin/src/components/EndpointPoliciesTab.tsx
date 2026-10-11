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
      const response = await fetch(`${ROOT}/api/endpoint-policies`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(editing), signal: AbortSignal.timeout(15000) })
      if (response.status === 401) { onUnauthorized(); return }
      const data = await response.json() as { policies: Policy[]; message?: string }
      if (!response.ok) throw new Error(data.message ?? `保存失败（HTTP ${response.status}）`)
      setRules(data.policies); setEditing(null); setNotice('接口策略已保存并立即生效。')
    } catch (e) { setNotice(e instanceof Error ? e.message : '保存失败') }
    finally { setBusy(false) }
  }
  return <section className="dash-panel client-activity"><div className="panel-title-row"><div><h2 className="panel-title">接口开关</h2><p className="panel-desc">按请求方法独立控制接口。关闭后返回指定错误状态码和 JSON 消息；恢复不需要重启。</p></div><button className="ghost-btn" onClick={() => setRevision(v => v + 1)}>刷新</button></div>
    <p className="client-note">管理登录与策略管理接口不提供关闭选项，确保可以恢复服务。关闭 /health 会使健康检查失败。通用安全检查仍优先执行。</p>
    {notice && <p role="status">{notice}</p>}
    <div className="table-responsive"><table className="data-table"><thead><tr><th>接口</th><th>状态</th><th>关闭响应</th><th>消息</th><th>操作</th></tr></thead><tbody>{rules.map(rule => <tr key={`${rule.method} ${rule.path}`}><td><code>{rule.method} {rule.path}</code></td><td>{rule.enabled ? '已开启' : '已关闭'}</td><td>{rule.statusCode}</td><td>{rule.message}</td><td><button className="ghost-btn" onClick={() => { setEditing({ ...rule }); setNotice('') }}>配置</button></td></tr>)}</tbody></table></div>
    {editing && <form className="client-editor" onSubmit={e => { e.preventDefault(); void save() }}><h3>{editing.method} {editing.path}</h3><label className="client-checkbox"><input type="checkbox" checked={editing.enabled} disabled={busy} onChange={e => setEditing({ ...editing, enabled: e.target.checked })} />开启接口</label><div className="client-editor-grid"><label>关闭时状态码<input type="number" required min={400} max={599} disabled={busy} value={editing.statusCode} onChange={e => setEditing({ ...editing, statusCode: Number(e.target.value) })} /></label><label>关闭时消息<input required maxLength={500} disabled={busy} value={editing.message} onChange={e => setEditing({ ...editing, message: e.target.value })} /></label></div><p className="client-note">建议维护用 503，停用用 403。只允许 400–599，保证返回有消息体的错误响应。</p><pre style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{JSON.stringify({ error: 'endpoint_disabled', message: editing.message }, null, 2)}</pre><div className="client-actions"><button type="submit" className="ghost-btn" disabled={busy}>{busy ? '保存中…' : editing.enabled ? '保存并开启' : '保存并关闭'}</button><button type="button" className="ghost-btn" disabled={busy} onClick={() => setEditing(null)}>取消</button></div></form>}
  </section>
}
