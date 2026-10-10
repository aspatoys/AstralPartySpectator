import React from 'react'
import { Entry } from '../types'
import { dateTime, timeAgo, statusTone } from '../utils'
import { Icon } from './Icon'

interface Props {
  entry: Entry
  copied: boolean
  onClose: () => void
  onCopy: (text: string) => void
  onBlockIp: (ip: string) => void
}

export function RequestInspectorModal({ entry, copied, onClose, onCopy, onBlockIp }: Props) {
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
                <div className="content-empty">该请求未携带 Query String 或 Body 参数（常规静态或无参请求）</div>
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
