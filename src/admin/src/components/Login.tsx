import React from 'react'
import { Icon } from './Icon'
import { ROOT } from '../utils'

export function Login({ failed }: { failed: boolean }) {
  return (
    <main className="login-shell">
      <div className="login-glow-orb" />
      <div className="login-card">
        <div className="login-header">
          <div className="brand-badge">
            <span className="brand-icon"><Icon name="shield" size={24} /></span>
            <div className="brand-text">
              <h2>吉星派对 <strong>观战台</strong></h2>
              <span className="brand-subtitle">独立端口管理控制台</span>
            </div>
          </div>
          <div className="status-chip-row">
            <span className="status-chip active"><span className="pulse-dot" /> 监听 0.0.0.0</span>
            <span className="status-chip">独立端口隔离</span>
          </div>
        </div>

        <p className="login-desc">
          当前管理面板运行于隔离网络端口，对公网/外部隐匿观战查询。请输入管理员凭据进入。
        </p>

        <form method="post" action={`${ROOT}/login`} className="login-form">
          <div className="field-group">
            <label htmlFor="password">访问凭证密码</label>
            <div className="input-wrap">
              <span className="input-icon"><Icon name="lock" size={18} /></span>
              <input
                id="password"
                name="password"
                type="password"
                autoComplete="current-password"
                required
                autoFocus
                placeholder="请输入管理密码"
              />
            </div>
          </div>
          {failed && (
            <div className="alert-box error" role="alert">
              <Icon name="x" size={16} /> 密码错误或失败次数过多，请确认后重试
            </div>
          )}
          <button className="primary-btn submit-btn" type="submit">
            进入系统控制台 <Icon name="arrow" size={18} />
          </button>
        </form>

        <div className="login-footer">
          <Icon name="shield" size={14} /> 受保护的会话 · 自动限制暴力破解
        </div>
      </div>
    </main>
  )
}
