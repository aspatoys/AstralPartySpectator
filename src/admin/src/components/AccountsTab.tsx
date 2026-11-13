import { useCallback, useEffect, useRef, useState } from 'react'
import type { AccountStatus } from '../types'
import { ROOT, dateTime } from '../utils'
import './ClientActivityTab.css'

export function AccountsTab({ onUnauthorized }: { onUnauthorized: () => void }) {
  const [accounts, setAccounts] = useState<AccountStatus[]>([])
  const [total, setTotal] = useState(0)
  const [available, setAvailable] = useState(0)
  const [notice, setNotice] = useState('')
  const [loading, setLoading] = useState(false)
  const [newId, setNewId] = useState('')
  const [newLabel, setNewLabel] = useState('')
  const [uploadTarget, setUploadTarget] = useState<string | null>(null)
  const fileInputRef = useRef<HTMLInputElement>(null)
  const [pending, setPending] = useState<{ id: string; action: string } | null>(null)

  const load = useCallback(async () => {
    setLoading(true)
    try {
      const res = await fetch(`${ROOT}/api/admin/accounts`, { credentials: 'same-origin', cache: 'no-store' })
      if (res.status === 401) { onUnauthorized(); return }
      if (!res.ok) throw new Error(`加载失败 (HTTP ${res.status})`)
      const data = (await res.json()) as { accounts: AccountStatus[]; total: number; available: number }
      setAccounts(data.accounts); setTotal(data.total); setAvailable(data.available)
    } catch (e) { setNotice(e instanceof Error ? e.message : '加载失败') }
    finally { setLoading(false) }
  }, [onUnauthorized])

  useEffect(() => { void load() }, [load])

  const say = (msg: string) => setNotice(msg)

  const create = async () => {
    if (!newId.trim()) { say('请输入账号 ID（a-z/0-9/_/-，1-32 字符）'); return }
    setPending({ id: newId.trim(), action: 'create' })
    try {
      const res = await fetch(`${ROOT}/api/admin/accounts`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, credentials: 'same-origin', body: JSON.stringify({ id: newId.trim(), label: newLabel.trim() || newId.trim() }) })
      if (res.status === 401) { onUnauthorized(); return }
      if (!res.ok) throw new Error((await res.json().catch(() => ({})))?.message ?? `创建失败 (HTTP ${res.status})`)
      setNewId(''); setNewLabel(''); say('账号已创建，请立刻上传凭据文件'); await load()
    } catch (e) { say(e instanceof Error ? e.message : '创建失败') } finally { setPending(null) }
  }

  const toggle = async (acc: AccountStatus) => {
    setPending({ id: acc.id, action: 'toggle' })
    try {
      const res = await fetch(`${ROOT}/api/admin/accounts/${encodeURIComponent(acc.id)}`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, credentials: 'same-origin', body: JSON.stringify({ enabled: !acc.enabled }) })
      if (res.status === 401) { onUnauthorized(); return }
      if (!res.ok) throw new Error(`操作失败 (HTTP ${res.status})`)
      say(acc.enabled ? '账号已禁用' : '账号已启用'); await load()
    } catch (e) { say(e instanceof Error ? e.message : '操作失败') } finally { setPending(null) }
  }

  const test = async (acc: AccountStatus) => {
    setPending({ id: acc.id, action: 'test' })
    try {
      const res = await fetch(`${ROOT}/api/admin/accounts/${encodeURIComponent(acc.id)}/test`, { method: 'POST', credentials: 'same-origin' })
      if (res.status === 401) { onUnauthorized(); return }
      const data = (await res.json().catch(() => ({}))) as { ok?: boolean; message?: string; error?: string }
      say(res.ok ? '登录测试通过 ✓' : `登录测试失败：${data.message ?? data.error ?? res.status}`)
      await load()
    } catch (e) { say(e instanceof Error ? e.message : '测试失败') } finally { setPending(null) }
  }

  const syncResourceVersion = async (acc: AccountStatus) => {
    setPending({ id: acc.id, action: 'sync-version' })
    try {
      const res = await fetch(`${ROOT}/api/admin/accounts/${encodeURIComponent(acc.id)}/resource-version`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' }, credentials: 'same-origin',
        body: JSON.stringify({ version1: acc.serverVersion1, version2: acc.serverVersion2 })
      })
      if (res.status === 401) { onUnauthorized(); return }
      const data = (await res.json().catch(() => ({}))) as { message?: string; error?: string }
      if (!res.ok) throw new Error(data.message ?? data.error ?? `同步失败 (HTTP ${res.status})`)
      say(`账号 ${acc.id} 的资源版本已同步到 ${acc.serverVersion1}.${acc.serverVersion2}，可立即查询`)
      await load()
    } catch (e) { say(e instanceof Error ? e.message : '同步失败') } finally { setPending(null) }
  }

  const remove = async (acc: AccountStatus) => {
    if (!window.confirm(`确认删除账号 ${acc.label} (${acc.id})？凭据文件将一并删除。`)) return
    setPending({ id: acc.id, action: 'delete' })
    try {
      const res = await fetch(`${ROOT}/api/admin/accounts/${encodeURIComponent(acc.id)}`, { method: 'DELETE', credentials: 'same-origin' })
      if (res.status === 401) { onUnauthorized(); return }
      if (!res.ok) throw new Error(`删除失败 (HTTP ${res.status})`)
      say('账号已删除'); await load()
    } catch (e) { say(e instanceof Error ? e.message : '删除失败') } finally { setPending(null) }
  }

  const onFiles = async (files: FileList | null) => {
    if (!uploadTarget || !files || files.length === 0) { say('请选择 account.json，或旧版 account.auth 与 account.key'); return }
    const arr = Array.from(files)
    const jsonF = arr.length === 1 && /\.json$/i.test(arr[0].name) ? arr[0] : null
    const authF = arr.find(f => /\.auth$/i.test(f.name))
    const keyF = arr.find(f => /\.key$/i.test(f.name))
    if (!jsonF && (arr.length !== 2 || !authF || !keyF)) { say('请选择一个 account.json，或同时选择旧版 account.auth 与 account.key'); return }
    if (arr.some(f => f.size > 131072)) { say('凭据文件不能超过 128 KB'); return }
    setPending({ id: uploadTarget, action: 'upload' })
    try {
      const fd = new FormData()
      if (jsonF) fd.append('credential', jsonF)
      else { fd.append('auth', authF!); fd.append('key', keyF!) }
      const res = await fetch(`${ROOT}/api/admin/accounts/${encodeURIComponent(uploadTarget)}/credentials/files`, { method: 'POST', credentials: 'same-origin', body: fd })
      if (res.status === 401) { onUnauthorized(); return }
      const data = (await res.json().catch(() => ({}))) as { message?: string; error?: string }
      if (!res.ok) throw new Error(data.message ?? data.error ?? `上传失败 (HTTP ${res.status})`)
      say(`账号 ${uploadTarget} 凭据已热更新，可直接查询（无需重启）`)
      setUploadTarget(null); await load()
    } catch (e) { say(e instanceof Error ? e.message : '上传失败') } finally { setPending(null); if (fileInputRef.current) fileInputRef.current.value = '' }
  }

  return (
    <section className="dash-panel client-activity">
      <div className="panel-title-row">
        <div>
          <h2 className="panel-title">官方账号池</h2>
          <p className="panel-desc">上传 Mod 生成的 <code>account.json</code> 即热更新，无需重启；也兼容旧版 <code>account.auth</code> + <code>account.key</code>。JSON 包含可用于登录的明文凭据，请仅通过受信任的 HTTPS 或本机管理入口上传。</p>
        </div>
        <button className="ghost-btn" onClick={() => void load()} disabled={loading}>{loading ? '刷新中…' : '刷新'}</button>
      </div>
      <div className="client-metrics">
        <div><strong>{total}</strong><span>账号总数</span></div>
        <div><strong>{available}</strong><span>当前可用</span></div>
        <div><strong>{accounts.reduce((n, a) => n + a.successCount, 0)}</strong><span>成功查询</span></div>
        <div><strong>{accounts.reduce((n, a) => n + a.kickCount, 0)}</strong><span>踢线次数</span></div>
      </div>

      <div className="client-filters">
        <label>新账号 ID<input value={newId} onChange={e => setNewId(e.target.value)} placeholder="acc-2" maxLength={32} /></label>
        <label>显示名<input value={newLabel} onChange={e => setNewLabel(e.target.value)} placeholder="小号-2（可选）" maxLength={64} /></label>
        <button className="ghost-btn" onClick={() => void create()} disabled={pending?.action === 'create'}>创建账号</button>
        <span className="client-note">ID 规则：<code>^[A-Za-z0-9_-]{`{1,32}`}$</code></span>
      </div>

      {notice && <p role="status" className="client-note">{notice}</p>}

      <div className="table-responsive">
        <table className="data-table">
          <thead><tr><th>账号</th><th>状态</th><th>凭据</th><th>成功 / 失败</th><th>最近成功</th><th>操作</th></tr></thead>
          <tbody>
            {accounts.length === 0 && <tr><td colSpan={6} className="table-msg">暂无账号。</td></tr>}
            {accounts.map(a => (
              <tr key={a.id}>
                <td><strong>{a.label}</strong><br /><code>{a.id}</code>{a.host && <small className="client-sub">{a.host}:{a.port}</small>}</td>
                <td>
                  <span style={{ color: a.isAvailable ? '#34d399' : a.enabled ? '#f59e0b' : '#64748b', fontWeight: 600 }}>
                    {a.isAvailable ? '可用' : !a.enabled ? '已禁用' : !a.hasCredentials ? '未上传凭据' : '冷却中'}
                  </span>
                  {a.cooldownUntilUtc && <small className="client-sub">冷却至 {dateTime(a.cooldownUntilUtc)}</small>}
                  {a.lastError && <small className="client-sub">最后错误：{a.lastError}</small>}
                </td>
                <td>{a.hasCredentials ? <span>已上传</span> : <span style={{ color: '#f59e0b' }}>缺失</span>}<small className="client-sub">上次检测 {dateTime(a.lastTestUtc)}</small><small className="client-sub">接受资源版本 {a.acceptedVersion1}.{a.acceptedVersion2}{a.serverVersion1 > 0 ? ` · 服务端 ${a.serverVersion1}.${a.serverVersion2}` : ''}</small></td>
                <td>{a.successCount} / {a.failureCount}<small className="client-sub">连续失败 {a.consecutiveFailures} · 踢线 {a.kickCount}</small></td>
                <td>{dateTime(a.lastSuccessUtc)}</td>
                <td>
                  <div className="client-actions">
                    <button className="ghost-btn" disabled={!!pending} onClick={() => { setUploadTarget(a.id); fileInputRef.current?.click() }}>上传凭据</button>
                    <button className="ghost-btn" disabled={!!pending || !a.hasCredentials} onClick={() => void test(a)}>测试登录</button>
                    {a.serverVersion1 > 0 && (a.serverVersion1 > a.acceptedVersion1 || a.serverVersion2 > a.acceptedVersion2) &&
                      <button className="ghost-btn" disabled={!!pending} onClick={() => void syncResourceVersion(a)}>同步资源版本</button>}
                    <button className="ghost-btn" disabled={!!pending} onClick={() => void toggle(a)}>{a.enabled ? '禁用' : '启用'}</button>
                    <button className="ghost-btn" disabled={!!pending} onClick={() => void remove(a)}>删除</button>
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <input ref={fileInputRef} aria-label="上传 account.json 或旧版凭据文件" type="file" multiple accept=".json,.auth,.key" style={{ display: 'none' }} onChange={e => void onFiles(e.target.files)} />
      <p className="client-note">上传后服务端立即热更新：正在执行的查询不受影响，下一请求使用新凭据。踢线 / 高频拦截会自动冷却该账号，其余账号继续服务。</p>
    </section>
  )
}
