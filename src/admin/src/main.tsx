import React, { useCallback, useEffect, useState } from 'react'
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
type RequestPage = { total: number; page: number; pageSize: number; rows: Entry[]; searchableTotal?: number; historyStartsUtc?: string | null }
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
const sourceLabel = (external: boolean) => external ? '外网' : '局域网'
const clientLabel = (agent: string) => {
  if (!agent) return '未知客户端'
  if (/Edg(?:e|A|iOS)?\//i.test(agent)) return 'Edge'
  if (/OPR\/|Opera\//i.test(agent)) return 'Opera'
  if (/Firefox\/|FxiOS\//i.test(agent)) return 'Firefox'
  if (/Chrome\/|CriOS\//i.test(agent)) return 'Chrome'
  if (/Safari\//i.test(agent)) return 'Safari'
  if (/curl\//i.test(agent)) return 'curl'
  if (/(?:bot|crawler|spider)/i.test(agent)) return '爬虫'
  return agent.split(/[\s/]/)[0] || '未知客户端'
}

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
  const width = 760, height = 220, left = 48, right = 20, top = 22, bottom = 22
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
        {[0, .5, 1].map(frac => <g key={frac}><line x1={left} y1={y(max * frac)} x2={width - right} y2={y(max * frac)} stroke="#dce6e3" strokeDasharray="4 6" /><text x={left - 8} y={y(max * frac) + 4} textAnchor="end" fontSize="12" fill="#536c76">{number.format(Math.round(max * frac))}</text></g>)}
        <polygon points={`${left},${height - bottom} ${points} ${x(values.length - 1)},${height - bottom}`} fill="url(#trend-fill)" />
        <polyline points={points} fill="none" stroke="#258c7d" strokeWidth="3" vectorEffect="non-scaling-stroke" strokeLinejoin="round" strokeLinecap="round" />
        {values.map((v, i) => <circle key={`${v.key}-${i}`} cx={x(i)} cy={y(v.count)} r={values.length > 48 ? 4 : 6} fill="transparent" stroke="transparent" strokeWidth="8"><title>{v.key}：{number.format(v.count)} 次请求</title></circle>)}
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
        <div className="rank-info"><span className="rank-key" title={row.key}>{row.key || '（空）'}</span><span className="rank-value">{number.format(row.count)} <small>{percent(row.count, total)}</small></span></div>
        <div className="bar-track" aria-hidden="true"><span style={{ width: `${Math.min(100, row.count / Math.max(1, rows[0].count) * 100)}%`, background: color }} /></div>
        {title === '客户端 User-Agent' && <details className="rank-detail"><summary>查看完整 User-Agent</summary><div>{row.key || '（空）'}</div></details>}
      </li>)}</ol>
      {rows.length > limit && <button className="text-button" type="button" onClick={() => setExpanded(!expanded)} aria-expanded={expanded}>{expanded ? '收起' : `查看全部 ${rows.length} 项`}</button>}
    </>}
  </section>
}

function StatusChart({ rows, total }: { rows: Count[]; total: number }) {
  return <section className="panel status-panel" aria-labelledby="status-heading">
    <div className="panel-head"><div><p className="eyebrow">RESPONSE MIX</p><h2 id="status-heading">状态分布</h2></div><span className="count-badge">{number.format(total)} 次请求</span></div>
    {rows.length === 0 ? <p className="empty-state">暂无状态数据</p> : <div className="status-chart" role="list" aria-label="按状态码统计的请求分布">{rows.map(row => <div className="status-chart-row" role="listitem" key={row.key} title={`${row.key}：${number.format(row.count)} 次，${percent(row.count, total)}`}>
      <span className={`status-pill ${statusTone(Number(row.key))}`}>{row.key}</span>
      <div className="status-bar" aria-hidden="true"><span className={statusTone(Number(row.key))} style={{ width: percent(row.count, total) }} /></div>
      <strong>{number.format(row.count)} <small>{percent(row.count, total)}</small></strong>
    </div>)}</div>}
  </section>
}

function Recent({ refreshKey }: { refreshKey: Snapshot }) {
  const [ip, setIp] = useState(''), [ua, setUa] = useState(''), [text, setText] = useState('')
  const [source, setSource] = useState<Source>('all'), [sort, setSort] = useState<SortKey>('time'), [desc, setDesc] = useState(true), [page, setPage] = useState(1)
  const [expandedRow, setExpandedRow] = useState<number | null>(null)
  const [result, setResult] = useState<RequestPage | null>(null)
  const [loading, setLoading] = useState(true), [error, setError] = useState<string | null>(null)
  const [retry, setRetry] = useState(0)
  const resetView = () => { setPage(1); setExpandedRow(null) }
  const clearFilters = () => { setText(''); setIp(''); setUa(''); setSource('all'); resetView() }
  const hasFilters = !!(text || ip || ua || source !== 'all')
  const changeSort = (key: SortKey) => { if (sort === key) setDesc(!desc); else { setSort(key); setDesc(key === 'time') }; resetView() }
  useEffect(() => {
    const controller = new AbortController()
    setLoading(true); setError(null); setResult(null)
    const timer = window.setTimeout(async () => {
      const params = new URLSearchParams({ query: text.trim(), ip: ip.trim(), ua: ua.trim(), source, sort, desc: String(desc), page: String(page), pageSize: '20' })
      try {
        const response = await fetch(`${ROOT}/api/requests?${params}`, { credentials: 'same-origin', cache: 'no-store', signal: controller.signal })
        if (!response.ok) throw new Error(`HTTP ${response.status}`)
        const next = await response.json() as RequestPage
        const lastPage = Math.max(1, Math.ceil(next.total / next.pageSize))
        if (page > lastPage) { setPage(lastPage); return }
        setResult(next)
      } catch (cause) {
        if (!controller.signal.aborted) setError(`请求记录加载失败：${cause instanceof Error ? cause.message : '网络异常'}`)
      } finally { if (!controller.signal.aborted) setLoading(false) }
    }, 250)
    return () => { controller.abort(); window.clearTimeout(timer) }
  }, [text, ip, ua, source, sort, desc, page, refreshKey, retry])
  const pages = Math.max(1, Math.ceil((result?.total ?? 0) / (result?.pageSize || 20)))
  const current = result?.page ?? page
  const visible = result?.rows ?? []
  const heading = (label: string, key: SortKey) => <button type="button" className="sort-button" onClick={() => changeSort(key)} aria-label={`按${label}排序${sort === key ? `，当前${desc ? '降序' : '升序'}` : ''}`}>{label}<span aria-hidden="true">{sort === key ? desc ? ' ↓' : ' ↑' : ' ↕'}</span></button>
  return <section className="panel recent-panel" aria-labelledby="recent-title">
    <div className="panel-head"><div><p className="eyebrow">REQUEST LOG</p><h2 id="recent-title">请求记录</h2></div><span className="count-badge" role="status" aria-live="polite">{loading ? '查询中…' : error ? '加载失败' : `${number.format(result?.total ?? 0)} 条匹配`}</span></div>
    <p className="section-note history-note">可检索 {result?.searchableTotal == null ? '已保存的' : `${number.format(result.searchableTotal)} 条`}请求记录；累计统计包含 {number.format(refreshKey.totalRequests)} 次请求。{result?.historyStartsUtc && ` 可检索记录始于 ${dateTime(result.historyStartsUtc)}。`}早期未保存的请求无法回溯检索。</p>
    <div className="filter-toolbar"><label className="main-search">搜索请求<div className="search-field"><Icon name="search" size={16} /><input type="search" value={text} onChange={e => { setText(e.target.value); resetView() }} placeholder="搜索 IP、User-Agent、方法、路径、状态或来源" /></div></label><button className="clear-button" type="button" disabled={!hasFilters} onClick={clearFilters}>清除筛选</button></div>
    <details className="advanced-filters"><summary>高级筛选{hasFilters && (ip || ua || source !== 'all') ? ' · 已启用' : ''}</summary><div className="filters">
      <label>IP 地址<input type="search" value={ip} onChange={e => { setIp(e.target.value); resetView() }} placeholder="筛选 IP" /></label>
      <label>User-Agent<input type="search" value={ua} onChange={e => { setUa(e.target.value); resetView() }} placeholder="筛选完整 UA" /></label>
      <label>来源<select value={source} onChange={e => { setSource(e.target.value as Source); resetView() }}><option value="all">全部来源</option><option value="lan">局域网</option><option value="external">外网</option></select></label>
    </div></details>
    <p className="table-hint">表格可横向滚动；点击“详情”查看完整请求信息。</p>
    <div className="table-scroll"><table className="request-table"><thead><tr>
      <th scope="col" aria-sort={sort === 'time' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('时间', 'time')}</th>
      <th scope="col" aria-sort={sort === 'external' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('来源', 'external')}</th>
      <th scope="col" aria-sort={sort === 'ip' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('IP', 'ip')}</th>
      <th scope="col" aria-sort={sort === 'method' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('方法', 'method')}</th>
      <th scope="col" aria-sort={sort === 'path' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('路径', 'path')}</th>
      <th scope="col" aria-sort={sort === 'status' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('状态', 'status')}</th>
      <th scope="col" aria-sort={sort === 'userAgent' ? desc ? 'descending' : 'ascending' : 'none'}>{heading('User-Agent', 'userAgent')}</th>
      <th scope="col">详情</th>
    </tr></thead><tbody>{visible.map((row, index) => <React.Fragment key={`${current}-${index}-${row.time}-${row.ip}`}><tr>
      <td className="nowrap">{dateTime(row.time)}</td><td><span className={`source-pill ${row.external ? 'external' : 'lan'}`}>{sourceLabel(row.external)}</span></td>
      <td className="mono">{row.ip}</td><td className="mono">{row.method}</td><td className="mono path-cell" title={row.path}>{row.path}</td>
      <td><span className={`status-pill ${statusTone(row.status)}`}>{row.status}</span></td><td className="ua-cell" title={row.userAgent}><strong>{clientLabel(row.userAgent)}</strong><span>{row.userAgent || '（空）'}</span></td>
      <td><button type="button" className="detail-button" aria-expanded={expandedRow === index} aria-label={`${dateTime(row.time)} ${row.ip} 请求详情`} onClick={() => setExpandedRow(expandedRow === index ? null : index)}>{expandedRow === index ? '收起' : '详情'}</button></td>
    </tr>{expandedRow === index && <tr className="expanded-request"><td colSpan={8}><dl><div><dt>时间</dt><dd>{dateTime(row.time)}</dd></div><div><dt>来源 / IP</dt><dd>{sourceLabel(row.external)} · {row.ip}</dd></div><div><dt>方法 / 状态</dt><dd>{row.method} · {row.status}</dd></div><div><dt>完整路径</dt><dd className="mono">{row.path || '（空）'}</dd></div><div><dt>完整 User-Agent</dt><dd className="mono">{row.userAgent || '（空）'}</dd></div></dl></td></tr>}</React.Fragment>)}</tbody></table>
    </div>
    {loading ? <p className="empty-state" role="status">正在查询请求记录…</p> : error ? <div className="request-error" role="alert">{error} <button type="button" onClick={() => setRetry(value => value + 1)}>重试</button></div> : visible.length === 0 ? <p className="empty-state">{hasFilters ? '没有符合筛选条件的请求，请调整搜索或清除筛选。' : '暂无请求记录。'}</p> : null}
    <div className="pagination"><span>第 {current} / {pages} 页 · 每页 {result?.pageSize ?? 20} 条 · 共 {number.format(result?.total ?? 0)} 条</span><div><button type="button" disabled={loading || !!error || current <= 1} onClick={() => { setPage(current - 1); setExpandedRow(null) }}>上一页</button><button type="button" disabled={loading || !!error || current >= pages} onClick={() => { setPage(current + 1); setExpandedRow(null) }}>下一页</button></div></div>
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
      <StatusChart rows={data.byStatus} total={data.totalRequests} />
      <div className="breakdown-grid"><Ranked title="热门路径" rows={data.byPath} total={data.totalRequests} color="#258c7d" /><Ranked title="访问 IP" rows={data.byIp} total={data.totalRequests} color="#d29360" /><Ranked title="客户端 User-Agent" rows={data.byUserAgent} total={data.totalRequests} color="#9c78ae" /></div>
      <Recent refreshKey={data} />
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
