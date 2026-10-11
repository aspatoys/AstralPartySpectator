import React, { useEffect, useState } from 'react'
import { Entry, RequestPage } from '../types'
import { ROOT, dateTime, timeAgo, statusTone } from '../utils'
import { Icon } from './Icon'

interface Props {
  entry: Entry
  copied: boolean
  onClose: () => void
  onCopy: (text: string) => void
  onBlockIp: (ip: string) => void
  refreshInterval: number
}

export function RequestInspectorModal({ entry: initialEntry, copied, onClose, onCopy, onBlockIp, refreshInterval }: Props) {
  const [entry, setEntry] = useState(initialEntry)
  const [followLatest, setFollowLatest] = useState(false)
  const [refreshError, setRefreshError] = useState('')
  useEffect(() => { setEntry(initialEntry); setFollowLatest(false); setRefreshError('') }, [initialEntry])
  useEffect(() => {
    if (!followLatest || refreshInterval <= 0) return
    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout> | undefined
    const refresh = async () => {
      try {
        const params = new URLSearchParams({ ip: initialEntry.ip, path: initialEntry.path, method: initialEntry.method, pageSize: '100', sort: 'time', desc: 'true' })
        const response = await fetch(`${ROOT}/api/requests?${params}`, { cache: 'no-store', signal: controller.signal })
        if (!response.ok) throw new Error(`刷新失败（HTTP ${response.status}）`)
        const data = await response.json() as RequestPage
        const latest = data.rows.find(row => row.ip === initialEntry.ip && row.path === initialEntry.path && row.method === initialEntry.method)
        if (!controller.signal.aborted) { if (latest) setEntry(latest); setRefreshError('') }
      } catch (e) { if (!controller.signal.aborted) setRefreshError(e instanceof Error ? e.message : '刷新失败') }
      if (!controller.signal.aborted) timer = setTimeout(refresh, refreshInterval * 1000)
    }
    void refresh()
    return () => { controller.abort(); if (timer) clearTimeout(timer) }
  }, [initialEntry, followLatest, refreshInterval])
  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="modal-box" onClick={e => e.stopPropagation()}>
        <div className="modal-header">
          <div className="modal-title">
            <Icon name="code" size={20} />
            <h3>请求具体内容详情 (Request Inspector)</h3>
          </div>
          <button className="icon-btn close-btn" onClick={onClose}>
            <Icon name="x" size={18} />
          </button>
        </div>

        <div className="modal-body">
          <label style={{ display: 'block', marginBottom: 16 }}><input type="checkbox" checked={followLatest} onChange={e => setFollowLatest(e.target.checked)} /> 跟随此 IP 对同一接口的最新请求（{refreshInterval > 0 ? `${refreshInterval} 秒刷新` : '全局刷新已关闭'}）</label>
          {refreshError && <p role="alert">{refreshError}</p>}
          <div className="inspect-grid">
            <div className="inspect-item">
              <span className="inspect-label">请求时间</span>
              <span className="inspect-value">{dateTime(entry.time)} ({timeAgo(entry.time)})</span>
            </div>
            <div className="inspect-item">
              <span className="inspect-label">来源与 IP</span>
              <span className="inspect-value">
                <span className={`source-badge ${entry.external ? 'ext' : 'lan'}`}>
                  {entry.external ? '外网' : '局域网'}
                </span>
                <code className="code-tag">{entry.ip}</code>
              </span>
            </div>
            <div className="inspect-item">
              <span className="inspect-label">请求方法与路径</span>
              <span className="inspect-value">
                <span className="method-pill">{entry.method}</span>
                <code className="path-text">{entry.path}</code>
              </span>
            </div>
            <div className="inspect-item">
              <span className="inspect-label">响应状态码</span>
              <span className="inspect-value">
                <span className={`status-pill ${statusTone(entry.status)}`}>{entry.status}</span>
              </span>
            </div>
          </div>

          {/* Exact Request Content */}
          <div className="content-section">
            <div className="content-head">
              <span className="content-title">
                <Icon name="code" size={16} /> 请求的具体内容 (Query Parameters / Request Body):
              </span>
              {entry.content && (
                <button
                  className="copy-btn"
                  onClick={() => onCopy(entry.content || '')}
                >
                  <Icon name="copy" size={14} /> {copied ? '已复制！' : '复制内容'}
                </button>
              )}
            </div>

            <div className="content-preview-box">
              {entry.content ? (
                <pre className="content-pre">{entry.content}</pre>
              ) : (
                <div className="content-empty">未记录可展示的请求字段（仅保留允许审计的观战码，不记录密码和任意请求体）。</div>
              )}
            </div>
          </div>

          {/* Full User Agent */}
          <div className="content-section">
            <div className="content-head">
              <span className="content-title">
                <Icon name="server" size={16} /> 客户端完整 User-Agent:
              </span>
            </div>
            <div className="ua-preview-box">
              <code>{entry.userAgent || '(空 User-Agent)'}</code>
            </div>
          </div>
        </div>

        <div className="modal-footer modal-footer-split">
          <button
            className="danger-btn"
            onClick={() => onBlockIp(entry.ip)}
          >
            <Icon name="ban" size={14} /> 一键封禁此 IP
          </button>
          <button className="primary-btn" onClick={onClose}>
            关闭详情
          </button>
        </div>
      </div>
    </div>
  )
}
