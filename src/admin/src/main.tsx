import React, { useCallback, useEffect, useMemo, useState } from 'react'
import { createRoot } from 'react-dom/client'
import './style.css'

const ROOT = '/admin666999'
const number = new Intl.NumberFormat('zh-CN')
type Count = { key: string; count: number }
type Entry = { time: string; ip: string; method: string; path: string; status: number; userAgent: string; external: boolean }
type Snapshot = {
  startedUtc: string; firstSeenUtc: string | null; uptimeSeconds: number; persisted: boolean; statsFile?: string | null
  totalRequests: number; externalRequests: number; lanRequests: number; uniqueIps: number; uniqueUserAgents: number
  byPath: Count[]; byIp: Count[]; byUserAgent: Count[]; byStatus: Count[]; byDay: Count[]; byHour: Count[]; recent: Entry[]
}
type SortKey = keyof Entry
type Source = 'all' | 'lan' | 'external'
const dateTime = (value: string | null) => value && !Number.isNaN(Date.parse(value))
  ? new Date(value).toLocaleString('zh-CN', { hour12: false }) : '暂无记录'
const duration = (seconds: number) => {
  const days = Math.floor(seconds / 86400)
  const hours = Math.floor(seconds % 86400 / 3600)
  const minutes = Math.floor(seconds % 3600 / 60)
  return `${days ? `${days} 天 ` : ''}${hours} 小时 ${minutes} 分`
}
const percent = (part: number, total: number) => total ? `${(part / total * 100).toFixed(1)}%` : '0%'
const statusTone = (status: number) => status >= 500 ? 'error' : status >= 400 ? 'warning' : status >= 300 ? 'info' : 'success'

function Icon({ name, size = 20 }: { name: 'spark' | 'refresh' | 'logout' | 'arrow' | 'search' | 'lock'; size?: number }) {
  const paths = {
    spark: <><path d="m12 2 1.9 6.1L20 10l-6.1 1.9L12 18l-1.9-6.1L4 10l6.1-1.9L12 2Z" /><path d="m20 17 .6 1.4L22 19l-1.4.6L20 21l-.6-1.4L18 19l1.4-.6L20 17Z" /></>,
    refresh: <><path d="M20 11a8 8 0 1 0-2.3 6.7" /><path d="M20 4v7h-7" /></>,
    logout: <><path d="M10 4H5a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h5" /><path d="m14 8 4 4-4 4M8 12h10" /></>,
    arrow: <><path d="M5 12h14m-6-6 6 6-6 6" /></>,
    search: <><circle cx="10.8" cy="10.8" r="6.5" /><path d="m16 16 5 5" /></>,
    lock: <><rect x="4" y="10" width="16" height="11" rx="2" /><path d="M8 10V7a4 4 0 0 1 8 0v3" /></>,
  }
  return <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[name]}</svg>
}

function Login({ failed }: { failed: boolean }) {
  return <main className="login-shell">
    <div className="login-glow" aria-hidden="true" />
    <div className="login-layout">
      <div className="login-intro">
        <div className="brand"><span className="brand-mark"><Icon name="spark" size={25} /></span><span>吉星派对 <strong>观战台</strong></span></div>
        <div className="login-kicker"><span className="live-dot" /> PRIVATE CONSOLE</div>
        <h1>每一次访问，<br /><span>都有迹可循。</span></h1>
        <p>掌握观战台的访问趋势、请求来源与实时动态。管理数据仅对授权人员开放。</p>
        <div className="login-orbit" aria-hidden="true"><span /><span /><span /><i /></div>
      </div>
      <section className="login-card" aria-labelledby="login-heading">
        <div className="login-lock"><Icon name="lock" size={24} /></div>
        <p className="eyebrow">ADMIN ACCESS / 管理入口</p>
        <h2 id="login-heading">欢迎回来</h2>
        <p className="muted">输入管理密码，进入访问统计控制台。</p>
        <form method="post" action={`${ROOT}/login`}>
          <label htmlFor="password">管理密码</label>
          <input id="password" name="password" type="password" autoComplete="current-password" required autoFocus placeholder="请输入管理密码" aria-invalid={failed} aria-describedby={failed ? 'login-error' : undefined} />
          {failed && <p id="login-error" className="form-error" role="alert">密码无效，请重试。</p>}
          <button className="primary-button login-button" type="submit">进入控制台 <Icon name="arrow" size={18} /></button>
        </form>
        <p className="login-footnote"><Icon name="lock" size={14} /> 受保护的管理页面</p>
      </section>
    </div>
  </main>
}

function Trend({ values, period }: { values: Count[]; period: 'hour' | 'day' }) {
  const width = 760, height = 220, left = 12, right = 12, top = 18, bottom = 30
  const max = Math.max(1, ...values.map(v => v.count))
  const x = (i: number) => left + i * (width - left - right) / Math.max(1, values.length - 1)
  const y = (value: number) => height - bottom - value / max * (height - top - bottom)
  const points = values.map((v, i) => `${x(i)},${y(v.count)}`).join(' ')
  const first = values[0], last = values[values.length - 1]
  const label = (key: string) => period === 'hour' ? key.slice(5) : key
  return <div className="trend-visual">
    {values.length === 0 ? <div className="empty-chart">暂无趋势数据，收到请求后将自动显示。</div> : <>
      <svg className="trend-svg" viewBox={`0 0 ${width} ${height}`} role="img" aria-labelledby="trend-title trend-desc" preserveAspectRatio="none">
        <title id="trend-title">{period === 'hour' ? '按小时' : '按天'}请求趋势</title>
        <desc id="trend-desc">从 {first.key} 至 {last.key}，共 {number.format(values.reduce((sum, v) => sum + v.count, 0))} 次请求，最高单期 {number.format(max)} 次。下方可展开完整数据表。</desc>
        <defs><linearGradient id="trend-fill" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor="#78bfae" stopOpacity=".3" /><stop offset="100%" stopColor="#78bfae" stopOpacity="0" /></linearGradient></defs>
        {[0, .5, 1].map(frac => <line key={frac} x1="0" y1={y(max * frac)} x2={width} y2={y(max * frac)} stroke="#dce6e3" strokeDasharray="4 6" />)}
        <polygon points={`${left},${height - bottom} ${points} ${x(values.length - 1)},${height - bottom}`} fill="url(#trend-fill)" />
        <polyline points={points} fill="none" stroke="#258c7d" strokeWidth="3" vectorEffect="non-scaling-stroke" strokeLinejoin="round" strokeLinecap="round" />
        {values.length === 1 && <circle cx={x(0)} cy={y(values[0].count)} r="5" fill="#258c7d" />}
      </svg>
      <div className="chart-axis"><span>{label(first.key)}</span><span>{label(last.key)}</span></div>
      <details className="chart-details"><summary>查看完整趋势数据</summary><div className="detail-scroll"><table><thead><tr><th scope="col">时间</th><th scope="col" className="num">请求数</th></tr></thead><tbody>{values.map(v => <tr key={v.key}><td>{v.key}</td><td className="num">{number.format(v.count)}</td></tr>)}</tbody></table></div></details>
    </>}
  </div>
}

function Ranked({ title, rows, total, color, limit = 6 }: { title: string; rows: Count[]; total: number; color: string; limit?: number }) {
  const [expanded, setExpanded] = useState(false)
  const shown = expanded ? rows : rows.slice(0, limit)
  return <section className="panel ranked-panel" aria-label={title}>
    <div className="panel-head"><div><p className="eyebrow">BREAKDOWN</p><h2>{title}</h2></div><span className="count-badge">{rows.length} 项</span></div>
    {rows.length === 0 ? <p className="empty-state">暂无记录</p> : <>
      <ol className="rank-list">{shown.map(row => <li key={row.key}>
        <div className="rank-info"><span className="rank-key" title={row.key}>{row.key}</span><span className="rank-value">{number.format(row.count)} <small>{percent(row.count, total)}</small></span></div>
        <div className="bar-track" aria-hidden="true"><span style={{ width: `${Math.min(100, row.count / Math.max(1, rows[0].count) * 100)}%`, background: color }} /></div>
      </li>)}</ol>
      {rows.length > limit && <button className="text-button" type="button" onClick={() => setExpanded(!expanded)} aria-expanded={expanded}>{expanded ? '收起' : `查看全部 ${rows.length} 项`}</button>}
    </>}
  </section>
}

function Recent({ entries }: { entries: Entry[] }) {
  const [ip, setIp] = useState(''), [ua, setUa] = useState(''), [text, setText] = useState('')
  const [source, setSource] = useState<Source>('all'), [sort, setSort] = useState<SortKey>('time'), [desc, setDesc] = useState(true), [page, setPage] = useState(1)
  const filtered = useMemo(() => entries.filter(row =>
    row.ip.toLocaleLowerCase().includes(ip.trim().toLocaleLowerCase()) &&
    row.userAgent.toLocaleLowerCase().includes(ua.trim().toLocaleLowerCase()) &&
    (source === 'all' || (source === 'external') === row.external) &&
    (`${row.status} ${row.path}`).toLocaleLowerCase().includes(text.trim().toLocaleLowerCase())
  ).sort((a, b) => {
    const av = a[sort], bv = b[sort]
    const comparison = typeof av === 'number' && typeof bv === 'number' ? av - bv : String(av).localeCompare(String(bv), 'zh-CN', { numeric: true })
    return desc ? -comparison : comparison
  }), [entries, ip, ua, source, text, sort, desc])
  const perPage = 10, pages = Math.max(1, Math.ceil(filtered.length / perPage))
  const current = Math.min(page, pages)
  const visible = filtered.slice((current - 1) * perPage, current * perPage)
  const changeSort = (key: SortKey) => { if (sort === key) setDesc(!desc); else { setSort(key); setDesc(key === 'time') }; setPage(1) }
  const heading = (label: string, key: SortKey) => <button type="button" className="sort-button" onClick={() => changeSort(key)} aria-label={`按${label}排序${sort === key ? `，当前${desc ? '降序' : '升序'}` : ''}`}>{label}<span aria-hidden="true">{sort === key ? desc ? ' ↓' : ' ↑' : ' ↕'}</span></button>
  return <section className="panel recent-panel" aria-labelledby="recent-title">
    <div className="panel-head"><div><p className="eyebrow">REQUEST LOG</p><h2 id="recent-title">最近请求</h2></div><span className="count-badge">{filtered.length} / {entries.length} 条</span></div>
    <p className="section-note">仅筛选与排序快照中的最近 {entries.length} 条请求；顶部统计、趋势和分布为全量累计数据。</p>
    <div className="filters">
      <label>IP 地址<input type="search" value={ip} onChange={e => { setIp(e.target.value); setPage(1) }} placeholder="筛选 IP" /></label>
      <label>User-Agent<input type="search" value={ua} onChange={e => { setUa(e.target.value); setPage(1) }} placeholder="筛选设备或浏览器" /></label>
      <label>来源<select value={source} onChange={e => { setSource(e.target.value as Source); setPage(1) }}><option value="all">全部来源</option><option value="lan">局域网</option><option value="external">外网</option></select></label>
      <label>状态 / 路径<div className="search-field"><Icon name="search" size={16} /><input type="search" value={text} onChange={e => { setText(e.target.value); setPage(1) }} placeholder="如 404 或 /api" /></div></label>
    </div>
    <div className="table-scroll"><table className="request-table"><thead><tr>
      <th scope="col" aria-sort={sort === 'time' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('时间', 'time')}</th>
      <th scope="col" aria-sort={sort === 'external' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('来源', 'external')}</th>
      <th scope="col" aria-sort={sort === 'ip' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('IP', 'ip')}</th>
      <th scope="col" aria-sort={sort === 'method' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('方法', 'method')}</th>
      <th scope="col" aria-sort={sort === 'path' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('路径', 'path')}</th>
      <th scope="col" aria-sort={sort === 'status' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('状态', 'status')}</th>
      <th scope="col" aria-sort={sort === 'userAgent' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('User-Agent', 'userAgent')}</th>
    </tr></thead><tbody>{visible.map((row, index) => <tr key={`${row.time}-${row.ip}-${row.path}-${(current - 1) * perPage + index}`}>
      <td className="nowrap">{dateTime(row.time)}</td><td><span className={`source-pill ${row.external ? 'external' : 'lan'}`}>{row.external ? '外网' : '局域网'}</span></td>
      <td className="mono">{row.ip}</td><td className="mono">{row.method}</td><td className="mono path-cell" title={row.path}>{row.path}</td>
      <td><span className={`status-pill ${statusTone(row.status)}`}>{row.status}</span></td><td className="ua-cell" title={row.userAgent}>{row.userAgent}</td>
    </tr>)}</tbody></table>
      {filtered.length === 0 && <p className="empty-state">没有符合筛选条件的请求。</p>}
    </div>
    <div className="pagination"><span>第 {current} / {pages} 页 · 每页 {perPage} 条</span><div><button type="button" disabled={current <= 1} onClick={() => setPage(current - 1)}>上一页</button><button type="button" disabled={current >= pages} onClick={() => setPage(current + 1)}>下一页</button></div></div>
  </section>
}

function Dashboard({ data, refresh, refreshing, warning }: { data: Snapshot; refresh: () => void; refreshing: boolean; warning: string | null }) {
  const [period, setPeriod] = useState<'hour' | 'day'>('hour')
  const cards = [
    { label: '累计请求', value: number.format(data.totalRequests), detail: '所有时间的请求', accent: 'mint' },
    { label: '独立 IP', value: number.format(data.uniqueIps), detail: '累计识别地址', accent: 'blue' },
    { label: '独立 User-Agent', value: number.format(data.uniqueUserAgents), detail: '累计识别客户端', accent: 'violet' },
    { label: '运行时长', value: duration(data.uptimeSeconds), detail: `启动于 ${dateTime(data.startedUtc)}`, accent: 'amber' },
  ]
  return <div className="app-shell">
    <header className="topbar"><div className="topbar-inner"><div className="brand"><span className="brand-mark"><Icon name="spark" size={23} /></span><span>吉星派对 <strong>观战台</strong></span><span className="brand-divider" /> <span className="brand-subtitle">管理控制台</span></div><div className="header-actions"><span className="header-private"><span className="live-dot" /> 管理视图</span><form method="post" action={`${ROOT}/logout`}><button className="outline-button" type="submit"><Icon name="logout" size={17} /> 退出登录</button></form></div></div></header>
    <main className="dashboard"><div className="page-heading"><div><p className="eyebrow">ANALYTICS / 访问分析</p><h1>访问统计<span className="heading-star" aria-hidden="true">✦</span></h1><p>观战台请求概览与实时访问记录</p></div><button className="refresh-button" type="button" onClick={refresh} disabled={refreshing}><Icon name="refresh" size={18} />{refreshing ? '更新中…' : '刷新数据'}</button></div>
      {warning && <div className="alert" role="alert">{warning} <button type="button" onClick={refresh}>重试</button></div>}
      <div className="metrics">{cards.map(card => <article className={`metric-card ${card.accent}`} key={card.label}><span className="metric-label">{card.label}</span><strong>{card.value}</strong><small>{card.detail}</small></article>)}</div>
      <div className="main-grid"><section className="panel trend-panel" aria-labelledby="trend-heading"><div className="panel-head"><div><p className="eyebrow">TRAFFIC OVER TIME</p><h2 id="trend-heading">请求趋势</h2></div><div className="segmented" role="group" aria-label="趋势周期"><button type="button" className={period === 'hour' ? 'active' : ''} aria-pressed={period === 'hour'} onClick={() => setPeriod('hour')}>按小时</button><button type="button" className={period === 'day' ? 'active' : ''} aria-pressed={period === 'day'} onClick={() => setPeriod('day')}>按天</button></div></div><Trend values={period === 'hour' ? data.byHour : data.byDay} period={period} /><p className="section-note">小时趋势显示最近最多 72 个有记录的时段；无请求的时段不会出现在数据中。</p></section>
      <section className="panel source-panel" aria-labelledby="source-heading"><div className="panel-head"><div><p className="eyebrow">TRAFFIC SOURCE</p><h2 id="source-heading">访问来源</h2></div></div><div className="source-total">{number.format(data.totalRequests)}<span>总请求</span></div><div className="source-meter" role="img" aria-label={`局域网 ${number.format(data.lanRequests)} 次，占 ${percent(data.lanRequests, data.totalRequests)}；外网 ${number.format(data.externalRequests)} 次，占 ${percent(data.externalRequests, data.totalRequests)}`}><span style={{ width: percent(data.lanRequests, data.totalRequests) }} /><span style={{ width: percent(data.externalRequests, data.totalRequests) }} /></div><div className="source-rows"><div><span><i className="legend-dot lan-dot" />局域网</span><strong>{number.format(data.lanRequests)} <small>{percent(data.lanRequests, data.totalRequests)}</small></strong></div><div><span><i className="legend-dot external-dot" />外网</span><strong>{number.format(data.externalRequests)} <small>{percent(data.externalRequests, data.totalRequests)}</small></strong></div></div></section></div>
      <div className="breakdown-grid"><Ranked title="热门路径" rows={data.byPath} total={data.totalRequests} color="#258c7d" /><Ranked title="响应状态" rows={data.byStatus} total={data.totalRequests} color="#6579bf" /><Ranked title="访问 IP" rows={data.byIp} total={data.totalRequests} color="#d29360" /><Ranked title="客户端 User-Agent" rows={data.byUserAgent} total={data.totalRequests} color="#9c78ae" /></div>
      <Recent entries={data.recent} />
      <footer className="page-footer"><span>数据始于 {dateTime(data.firstSeenUtc)} · {data.persisted ? '统计已持久化' : '仅保存在内存，重启后清零'}</span><span>吉星派对 · 观战台</span></footer>
    </main>
  </div>
}

function App() {
  const [data, setData] = useState<Snapshot | null>(null)
  const [loading, setLoading] = useState(true), [refreshing, setRefreshing] = useState(false)
  const [unauthorized, setUnauthorized] = useState(false), [warning, setWarning] = useState<string | null>(null)
  const fetchStats = useCallback(async (signal?: AbortSignal) => {
    setRefreshing(true)
    try {
      const response = await fetch(`${ROOT}/api/stats`, { credentials: 'same-origin', cache: 'no-store', signal })
      if (response.status === 401) { setUnauthorized(true); setData(null); setWarning(null); return }
      if (!response.ok) throw new Error(`HTTP ${response.status}`)
      const snapshot = await response.json() as Snapshot
      setData(snapshot); setUnauthorized(false); setWarning(null)
    } catch (error) {
      if (signal?.aborted) return
      setWarning(`获取统计数据失败：${error instanceof Error ? error.message : '网络异常'}`)
    } finally { if (!signal?.aborted) { setLoading(false); setRefreshing(false) } }
  }, [])
  useEffect(() => { const controller = new AbortController(); void fetchStats(controller.signal); return () => controller.abort() }, [fetchStats])
  if (loading) return <main className="loading-screen" role="status" aria-live="polite"><span className="brand-mark"><Icon name="spark" size={28} /></span><p>正在连接观战台…</p></main>
  if (unauthorized) return <Login failed={new URLSearchParams(location.search).has('error')} />
  if (data) return <Dashboard data={data} refresh={() => void fetchStats()} refreshing={refreshing} warning={warning} />
  return <main className="loading-screen error-screen" role="alert"><h1>暂时无法加载管理控制台</h1><p>{warning}</p><button className="primary-button" type="button" onClick={() => void fetchStats()}>重试连接</button></main>
}

createRoot(document.getElementById('root')!).render(<React.StrictMode><App /></React.StrictMode>)
