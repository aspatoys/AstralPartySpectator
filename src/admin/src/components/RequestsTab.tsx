import React, { useCallback, useEffect, useState } from 'react'
import { Entry, RequestPage, Source } from '../types'
import { ROOT, dateTime, timeAgo, number, statusTone, clientBadge } from '../utils'
import { Icon } from './Icon'

export function RequestsTab({ onInspect, refreshInterval, onUnauthorized }: { onInspect: (entry: Entry) => void; refreshInterval: number; onUnauthorized: () => void }) {
  const [text, setText] = useState('')
  const [source, setSource] = useState<Source>('all')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [loading, setLoading] = useState(false)
  const [fetchError, setFetchError] = useState<string | null>(null)
  const [data, setData] = useState<RequestPage | null>(null)

  const [autoRefresh, setAutoRefresh] = useState(true)
  const [lastUpdated, setLastUpdated] = useState('')
  const [revision, setRevision] = useState(0)
  const fetchRequests = useCallback(async (signal: AbortSignal) => {
    try {
      setLoading(true)
      setFetchError(null)
      const params = new URLSearchParams({
        query: text.trim(),
        source,
        sort: 'time',
        desc: 'true',
        page: String(page),
        pageSize: String(pageSize)
      })
      const res = await fetch(`${ROOT}/api/requests?${params}`, {
        credentials: 'same-origin',
        cache: 'no-store', signal
      })
      if (res.status === 401) { onUnauthorized(); return }
      if (!res.ok) throw new Error(`HTTP ${res.status}`)
      const next = await res.json() as RequestPage
      if (!signal.aborted) { setData(next); setLastUpdated(new Date().toLocaleTimeString()) }
    } catch (err: any) {
      if (!signal.aborted) setFetchError(err?.message || '请求日志获取失败')
    } finally {
      if (!signal.aborted) setLoading(false)
    }
  }, [text, source, page, pageSize, onUnauthorized])

  useEffect(() => {
    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout>
    const run = async () => {
      await fetchRequests(controller.signal)
      if (!controller.signal.aborted && autoRefresh && refreshInterval > 0)
        timer = setTimeout(run, refreshInterval * 1000)
    }
    timer = setTimeout(run, 200)
    return () => { controller.abort(); clearTimeout(timer) }
  }, [fetchRequests, autoRefresh, refreshInterval, revision])

  const totalPages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1

  return (
    <div className="dash-panel requests-panel">
      <div className="filter-toolbar">
        <label><input type="checkbox" checked={autoRefresh} onChange={e => setAutoRefresh(e.target.checked)} /> 自动刷新日志与内容</label>
        <span className="filter-label">{autoRefresh && refreshInterval > 0 ? `每 ${refreshInterval} 秒刷新当前页` : '已暂停'}{lastUpdated && ` · 更新于 ${lastUpdated}`}</span>
        <button className="ghost-btn" disabled={loading} onClick={() => setRevision(v => v + 1)}>立即刷新</button>
      </div>
      {/* Filter Toolbar */}
      <div className="filter-toolbar">
        <div className="search-input-wrap">
          <span className="search-icon"><Icon name="search" size={16} /></span>
          <input
            type="text"
            className="search-input"
            placeholder="搜索 IP、路径、UA 或请求具体内容（如观战码/Body）…"
            value={text}
            onChange={e => { setText(e.target.value); setPage(1) }}
          />
          {text && (
            <button className="clear-search-btn" onClick={() => { setText(''); setPage(1) }}>
              <Icon name="x" size={14} />
            </button>
          )}
        </div>

        <div className="filter-group">
          <span className="filter-label">来源:</span>
          <button
            className={`filter-btn ${source === 'all' ? 'active' : ''}`}
            onClick={() => { setSource('all'); setPage(1) }}
          >
            全部
          </button>
          <button
            className={`filter-btn ${source === 'external' ? 'active' : ''}`}
            onClick={() => { setSource('external'); setPage(1) }}
          >
            外网
          </button>
          <button
            className={`filter-btn ${source === 'lan' ? 'active' : ''}`}
            onClick={() => { setSource('lan'); setPage(1) }}
          >
            局域网
          </button>
        </div>

        <div className="page-size-wrap">
          <span className="filter-label">每页:</span>
          <select
            className="page-size-select"
            value={pageSize}
            onChange={e => { setPageSize(Number(e.target.value)); setPage(1) }}
          >
            <option value={20}>20条</option>
            <option value={50}>50条</option>
            <option value={100}>100条</option>
          </select>
        </div>
      </div>

      {/* Requests Table */}
      <div className="table-responsive">
        <table className="data-table">
          <thead>
            <tr>
              <th>时间</th>
              <th>来源</th>
              <th>客户端 IP</th>
              <th>请求类型</th>
              <th>路径</th>
              <th>请求具体内容 (参数 / Body)</th>
              <th>状态</th>
              <th>客户端</th>
              <th>操作</th>
            </tr>
          </thead>
          <tbody>
            {loading && !data && (
              <tr>
                <td colSpan={9} className="table-msg">正在加载请求记录…</td>
              </tr>
            )}
            {fetchError && !loading && (
              <tr>
                <td colSpan={9} className="table-msg text-amber">
                  加载请求日志异常（{fetchError}），请检查网络或刷新重试
                </td>
              </tr>
            )}
            {!loading && !fetchError && data?.rows.length === 0 && (
              <tr>
                <td colSpan={9} className="table-msg">
                  {data?.limitation ? `未匹配到任何请求记录 · ${data.limitation}` : '未匹配到任何请求记录'}
                </td>
              </tr>
            )}
            {data?.rows.map((row, idx) => {
              const badge = clientBadge(row.userAgent)
              const hasContent = Boolean(row.content)
              return (
                <tr key={`${row.time}-${idx}`} className="table-row" onClick={() => onInspect(row)}>
                  <td className="time-cell" title={dateTime(row.time)}>
                    {timeAgo(row.time)}
                  </td>
                  <td>
                    <span className={`source-badge ${row.external ? 'ext' : 'lan'}`}>
                      {row.external ? '外网' : '局域网'}
                    </span>
                  </td>
                  <td>
                    <code className="ip-code">{row.ip}</code>
                  </td>
                  <td>
                    <span className="method-pill">{row.method}</span>
                  </td>
                  <td className="path-cell" title={row.path}>
                    <code className="path-code">{row.path}</code>
                  </td>
                  <td className="content-cell">
                    {hasContent ? (
                      <span className="content-tag" title={row.content}>
                        <Icon name="code" size={12} /> {row.content}
                      </span>
                    ) : (
                      <span className="content-none">-</span>
                    )}
                  </td>
                  <td>
                    <span className={`status-pill ${statusTone(row.status)}`}>{row.status}</span>
                  </td>
                  <td>
                    <span className={`client-chip ${badge.tone}`}>{badge.label}</span>
                  </td>
                  <td>
                    <button
                      className="view-detail-btn"
                      onClick={e => { e.stopPropagation(); onInspect(row) }}
                    >
                      详情
                    </button>
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>

      {/* Pagination Footer */}
      <div className="table-pagination">
        <div className="page-info">
          共 <strong>{number.format(data?.total ?? 0)}</strong> 条记录
          {data?.searchableTotal != null && data.searchableTotal !== data.total && (
            <span>（库内累计 {number.format(data.searchableTotal)} 条）</span>
          )}
          {data?.limitation && (
            <span className="limitation-badge" title={data.limitation}>
              <Icon name="info" size={12} /> {data.limitation}
            </span>
          )}
        </div>
        <div className="pagination-actions">
          <button
            className="page-btn"
            disabled={page <= 1}
            onClick={() => setPage(p => Math.max(1, p - 1))}
          >
            上一页
          </button>
          <span className="page-cur">第 {page} / {totalPages} 页</span>
          <button
            className="page-btn"
            disabled={page >= totalPages}
            onClick={() => setPage(p => Math.min(totalPages, p + 1))}
          >
            下一页
          </button>
        </div>
      </div>
    </div>
  )
}
