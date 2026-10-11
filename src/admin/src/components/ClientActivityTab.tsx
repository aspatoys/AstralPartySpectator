import { useCallback, useEffect, useState } from 'react'
import { ROOT } from '../utils'
import './ClientActivityTab.css'

type Identity = { client: string; version: string }
type Rule = Identity & { blocked: boolean; rateLimitPerMinute: number | null; upgradeMessage: string; latestVersion: string; upgradeUrl: string }
type Version = Identity & { requests: number; uniqueIps: number; uniqueWatchCodes: number; lastSeenUtc: string }
type Activity = {
  totalRequests: number; uniqueIps: number; uniqueWatchCodes: number; limitation: string; source: string; truncated: boolean
  versions: Version[]
  ips: { ip: string; requests: number; uniqueWatchCodes: number; lastSeenUtc: string; versions: Identity[]; watchCodes: { watchCode: string; requests: number }[] }[]
  rows: (Identity & { time: string; ip: string; watchCode: string | null; status: number; method: string })[]
  total: number; page: number; pageSize: number
}
const fresh = (identity: Identity = { client: 'AstralParty.Toys', version: '' }): Rule => ({ ...identity, blocked: false, rateLimitPerMinute: null, upgradeMessage: '', latestVersion: '', upgradeUrl: '' })
const key = (item: Identity) => `${item.client}|${item.version}`
const label = (item: Identity) => `${item.client === 'unknown' ? '其他客户端' : item.client} · ${item.version === 'unknown' ? '未知版本' : item.version}`
const date = (value: string) => new Date(value).toLocaleString()

export function ClientActivityTab({ refreshInterval, onUnauthorized }: { refreshInterval: number; onUnauthorized: () => void }) {
  const [minutes, setMinutes] = useState(60)
  const [selected, setSelected] = useState('')
  const [ip, setIp] = useState('')
  const [ipInput, setIpInput] = useState('')
  const [page, setPage] = useState(1)
  const [activity, setActivity] = useState<Activity | null>(null)
  const [policies, setPolicies] = useState<Rule[]>([])
  const [editor, setEditor] = useState<Rule | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [loading, setLoading] = useState(false)
  const [revision, setRevision] = useState(0)
  const [deleteConfirm, setDeleteConfirm] = useState(false)

  const load = useCallback(async (signal: AbortSignal) => {
    const [client = '', version = ''] = selected.split('|')
    const query = new URLSearchParams({ minutes: String(minutes), client, version, ip, page: String(page), pageSize: '20' })
    setLoading(true)
    try {
      const responses = await Promise.all([
        fetch(`${ROOT}/api/client-activity?${query}`, { signal, cache: 'no-store' }),
        fetch(`${ROOT}/api/client-policies`, { signal, cache: 'no-store' })
      ])
      if (responses.some(r => r.status === 401)) { onUnauthorized(); return }
      if (responses.some(r => !r.ok)) throw new Error('加载失败，请稍后重试。')
      const [data, rules] = await Promise.all([responses[0].json(), responses[1].json()]) as [Activity, { policies: Rule[] }]
      if (!signal.aborted) { setActivity(data); setPolicies(rules.policies); setError('') }
    } catch (e) { if (!signal.aborted) setError(e instanceof Error ? e.message : '加载失败') }
    finally { if (!signal.aborted) setLoading(false) }
  }, [minutes, selected, ip, page, onUnauthorized])

  useEffect(() => {
    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout> | undefined
    const run = async () => {
      await load(controller.signal)
      if (!controller.signal.aborted && refreshInterval > 0) timer = setTimeout(run, refreshInterval * 1000)
    }
    void run()
    return () => { controller.abort(); if (timer) clearTimeout(timer) }
  }, [load, refreshInterval, revision])

  const edit = (identity?: Identity) => {
    setEditor(identity ? { ...(policies.find(p => key(p) === key(identity)) ?? fresh(identity)) } : fresh())
    setNotice(''); setDeleteConfirm(false)
  }
  const mutate = async (remove = false) => {
    if (!editor) return
    setBusy(true); setNotice('')
    try {
      const response = await fetch(`${ROOT}/api/client-policies${remove ? '/remove' : ''}`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(remove ? { client: editor.client, version: editor.version } : editor), signal: AbortSignal.timeout(15000)
      })
      if (response.status === 401) { onUnauthorized(); return }
      const data = await response.json() as { policies?: Rule[]; message?: string }
      if (!response.ok) throw new Error(data.message ?? `保存失败（HTTP ${response.status}）`)
      setPolicies(data.policies ?? []); setEditor(null); setRevision(v => v + 1)
      setNotice(remove ? '策略已移除，该版本恢复通用规则。' : '版本策略已保存并生效。')
    } catch (e) { setNotice(e instanceof Error ? e.message : '操作失败') }
    finally { setBusy(false); setDeleteConfirm(false) }
  }
  const versions = [...(activity?.versions ?? [])]
  for (const policy of policies) if (!versions.some(v => key(v) === key(policy))) versions.push({ ...policy, requests: 0, uniqueIps: 0, uniqueWatchCodes: 0, lastSeenUtc: '' })

  return <div className="client-activity">
    <section className="dash-panel">
      <div className="panel-title-row"><div><h2 className="panel-title">客户端与查询活动</h2><p className="panel-desc">按 IP 查看观战码，按 Mod 版本管理查询策略。次数包含成功与失败请求。</p></div><button className="ghost-btn" onClick={() => setRevision(v => v + 1)} disabled={loading}>{loading ? '刷新中…' : '刷新'}</button></div>
      <div className="client-filters">
        <label>时间范围<select value={minutes} onChange={e => { setMinutes(Number(e.target.value)); setPage(1) }}><option value={15}>最近 15 分钟</option><option value={60}>最近 1 小时</option><option value={360}>最近 6 小时</option><option value={1440}>最近 24 小时</option></select></label>
        <label>客户端版本<select value={selected} onChange={e => { setSelected(e.target.value); setPage(1) }}><option value="">全部版本</option>{versions.map(v => <option key={key(v)} value={key(v)}>{label(v)}</option>)}</select></label>
        <form onSubmit={e => { e.preventDefault(); setIp(ipInput.trim()); setPage(1) }}><label>IP 精确筛选<input value={ipInput} onChange={e => setIpInput(e.target.value)} placeholder="输入 IP" maxLength={64} /></label><button className="ghost-btn" type="submit">筛选</button></form>
        <button className="ghost-btn" onClick={() => { setSelected(''); setIp(''); setIpInput(''); setPage(1) }}>清除筛选</button>
      </div>
      {error && <p role="alert" className="client-error">{error} {activity && '下方保留上次成功加载的数据。'}</p>}
      <div className="client-metrics"><div><strong>{activity?.uniqueIps ?? '—'}</strong><span>活跃 IP</span></div><div><strong>{activity?.uniqueWatchCodes ?? '—'}</strong><span>不同观战码</span></div><div><strong>{activity?.totalRequests ?? '—'}</strong><span>查询请求</span></div></div>
      {activity && <p className="client-note">{activity.limitation}</p>}
    </section>

    <section className="dash-panel"><div className="panel-title-row"><div><h2 className="panel-title">Mod 版本分布与策略</h2><p className="panel-desc">版本分布覆盖所选时间范围，不受下方 IP 筛选影响。UA 可自行修改，版本策略不替代身份认证。</p></div><button className="ghost-btn" onClick={() => edit()}>新增版本策略</button></div>
      <div className="table-responsive"><table className="data-table"><thead><tr><th>客户端 / 版本</th><th>活跃 IP</th><th>请求数</th><th>观战码</th><th>当前策略</th><th>操作</th></tr></thead><tbody>
        {versions.length === 0 && <tr><td colSpan={6} className="table-msg">所选时间内暂无查询，也未配置版本策略。</td></tr>}
        {versions.map(v => { const rule = policies.find(p => key(p) === key(v)); return <tr key={key(v)}><td><strong>{label(v)}</strong>{v.lastSeenUtc && <small className="client-sub">最近 {date(v.lastSeenUtc)}</small>}</td><td>{v.uniqueIps}</td><td>{v.requests}</td><td>{v.uniqueWatchCodes}</td><td>{rule?.blocked ? '已禁用' : '允许查询'}<small className="client-sub">{rule?.rateLimitPerMinute ? `${rule.rateLimitPerMinute} 次 / IP / 分钟` : '无额外版本限流'}{rule?.upgradeMessage && ' · 已配置升级提示'}</small></td><td><div className="client-actions"><button className="ghost-btn" onClick={() => { setSelected(key(v)); setIp(''); setIpInput(''); setPage(1) }}>查看活动</button>{v.client !== 'unknown' && v.version !== 'unknown' && <button className="ghost-btn" onClick={() => edit(v)}>配置策略</button>}</div></td></tr> })}
      </tbody></table></div>
      <p className="client-note">升级提示通过 API 响应头返回，Mod 需适配后才能显示；仅提示升级不会阻止查询。版本规则对 IP 白名单也生效，并叠加通用限流。</p>
      {notice && <p role="status" className="client-note">{notice}</p>}
      {editor && <form className="client-editor" onSubmit={e => { e.preventDefault(); void mutate() }}>
        <h3>版本策略</h3><div className="client-editor-grid">
          <label>客户端<select value={editor.client} disabled={busy} onChange={e => setEditor({ ...editor, client: e.target.value })}><option>AstralParty.Toys</option><option>HandViewerMod</option></select></label>
          <label>目标版本<input required pattern="[0-9]+\.[0-9]+\.[0-9]+(\.[0-9]+)?" placeholder="1.0.7" value={editor.version} disabled={busy} onChange={e => setEditor({ ...editor, version: e.target.value })} /></label>
          <label>每 IP 每分钟上限<input type="number" min={1} max={600} placeholder="留空：无额外限制" value={editor.rateLimitPerMinute ?? ''} disabled={busy} onChange={e => setEditor({ ...editor, rateLimitPerMinute: e.target.value === '' ? null : Number(e.target.value) })} /></label>
          <label>推荐升级版本<input placeholder="1.0.8（可选）" value={editor.latestVersion} disabled={busy} onChange={e => setEditor({ ...editor, latestVersion: e.target.value })} /></label>
          <label className="client-wide">升级提示<input maxLength={300} placeholder="当前版本已更新，建议升级至 1.0.8" value={editor.upgradeMessage} disabled={busy} onChange={e => setEditor({ ...editor, upgradeMessage: e.target.value })} /></label>
          <label className="client-wide">升级链接（HTTPS，可选）<input type="url" pattern="https://.*" maxLength={500} value={editor.upgradeUrl} disabled={busy} onChange={e => setEditor({ ...editor, upgradeUrl: e.target.value })} /></label>
        </div><label className="client-checkbox"><input type="checkbox" checked={editor.blocked} disabled={busy} onChange={e => setEditor({ ...editor, blocked: e.target.checked })} />禁用该版本的查询（保存后立即返回 403）</label>
        <div className="client-actions"><button className="ghost-btn" type="submit" disabled={busy}>{busy ? '处理中…' : '保存策略'}</button><button className="ghost-btn" type="button" disabled={busy} onClick={() => setEditor(null)}>取消</button>{policies.some(p => key(p) === key(editor)) && <button className="ghost-btn" type="button" disabled={busy} onClick={() => setDeleteConfirm(true)}>移除策略</button>}</div>
        {deleteConfirm && <div role="alert" className="client-note">移除后，该版本恢复通用访问规则。<button type="button" className="ghost-btn" disabled={busy} onClick={() => void mutate(true)}>确认移除</button><button type="button" className="ghost-btn" disabled={busy} onClick={() => setDeleteConfirm(false)}>保留</button></div>}
      </form>}
    </section>

    <section className="dash-panel"><h2 className="panel-title">IP 查询概览</h2><div className="table-responsive"><table className="data-table"><thead><tr><th>IP / 最近查询</th><th>客户端版本</th><th>请求数</th><th>查询过的观战码</th></tr></thead><tbody>
      {!activity?.ips.length && <tr><td colSpan={4} className="table-msg">当前筛选条件下没有查询记录。</td></tr>}
      {activity?.ips.map(item => <tr key={item.ip}><td><button className="ghost-btn" onClick={() => { setIp(item.ip); setIpInput(item.ip); setPage(1) }}>{item.ip}</button><small className="client-sub">{date(item.lastSeenUtc)}</small></td><td>{item.versions.map(v => <div key={key(v)}>{label(v)}</div>)}</td><td>{item.requests}</td><td><div className="client-codes">{item.watchCodes.length ? item.watchCodes.map(c => <code key={c.watchCode}>{c.watchCode} ×{c.requests}</code>) : '未捕获观战码'}</div><small className="client-sub">共 {item.uniqueWatchCodes} 个不同观战码</small></td></tr>)}
    </tbody></table></div></section>

    <section className="dash-panel"><h2 className="panel-title">查询明细</h2><div className="table-responsive"><table className="data-table"><thead><tr><th>时间</th><th>IP</th><th>版本</th><th>观战码</th><th>结果</th></tr></thead><tbody>
      {!activity?.rows.length && <tr><td colSpan={5} className="table-msg">暂无记录。</td></tr>}
      {activity?.rows.map((row, index) => <tr key={`${row.time}-${index}`}><td>{date(row.time)}</td><td>{row.ip}</td><td>{label(row)}</td><td><code>{row.watchCode ?? '未捕获'}</code></td><td><span className={`status-pill ${row.status >= 200 && row.status < 300 ? 'tone-success' : 'tone-warning'}`}>{row.status}</span></td></tr>)}
    </tbody></table></div><div className="client-actions client-pagination"><button className="ghost-btn" disabled={page <= 1 || loading} onClick={() => setPage(p => p - 1)}>上一页</button><span>第 {page} 页 · 共 {activity?.total ?? 0} 条</span><button className="ghost-btn" disabled={!activity || page * 20 >= activity.total || loading} onClick={() => setPage(p => p + 1)}>下一页</button></div></section>
  </div>
}
