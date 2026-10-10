import React, { useState } from 'react'
import { Icon } from './Icon'

interface Props {
  ip: string
  onClose: () => void
  onConfirm: (ip: string, reason: string, durationHours: number) => Promise<void>
}

export function QuickBlockModal({ ip, onClose, onConfirm }: Props) {
  const [reason, setReason] = useState('高频异常请求 / 疑似扫描脚本')
  const [hours, setHours] = useState(24)
  const [submitting, setSubmitting] = useState(false)

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    setSubmitting(true)
    try {
      await onConfirm(ip, reason, hours)
      onClose()
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="modal-box modal-box-sm" onClick={e => e.stopPropagation()}>
        <div className="modal-header">
          <div className="modal-title">
            <Icon name="ban" size={20} />
            <h3>快速封禁 IP 地址</h3>
          </div>
          <button className="icon-btn close-btn" onClick={onClose}>
            <Icon name="x" size={18} />
          </button>
        </div>

        <form onSubmit={handleSubmit}>
          <div className="modal-body">
            <div className="form-group-block">
              <label>目标 IP 地址</label>
              <input className="text-input" type="text" readOnly value={ip} />
            </div>

            <div className="form-group-block">
              <label>封禁时长</label>
              <select
                className="select-input"
                value={hours}
                onChange={e => setHours(Number(e.target.value))}
              >
                <option value={1}>1 小时</option>
                <option value={24}>24 小时 (1 天)</option>
                <option value={168}>7 天 (1 周)</option>
                <option value={720}>30 天 (1 个月)</option>
                <option value={0}>永久封禁 (直至手动解封)</option>
              </select>
            </div>

            <div className="form-group-block">
              <label>封禁理由 / 审计备注</label>
              <input
                className="text-input"
                type="text"
                required
                value={reason}
                onChange={e => setReason(e.target.value)}
                placeholder="请输入封禁理由…"
              />
            </div>
          </div>

          <div className="modal-footer">
            <button type="button" className="ghost-btn" onClick={onClose}>
              取消
            </button>
            <button type="submit" className="danger-btn" disabled={submitting}>
              {submitting ? '正在封禁…' : '确认加入黑名单'}
            </button>
          </div>
        </form>
      </div>
    </div>
  )
}
