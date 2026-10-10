import React, { useState } from 'react'
import { SecuritySnapshot, ActiveBansResponse, WhitelistItem, SecurityIncident, SecuritySubTab } from '../types'
import { dateTime, timeAgo, severityTone, formatCategory } from '../utils'
import { Icon } from './Icon'

interface Props {
  security: SecuritySnapshot | null
  bans: ActiveBansResponse
  whitelist: WhitelistItem[]
  incidents: SecurityIncident[]
  rlEnabled: boolean
  setRlEnabled: (v: boolean) => void
  rlLimit: number
  setRlLimit: (v: number) => void
  autoJailEnabled: boolean
  setAutoJailEnabled: (v: boolean) => void
  autoJailMinutes: number
  setAutoJailMinutes: (v: number) => void
  uaFilterEnabled: boolean
  setUaFilterEnabled: (v: boolean) => void
  blockEmptyUa: boolean
  setBlockEmptyUa: (v: boolean) => void
  wafEnabled: boolean
  setWafEnabled: (v: boolean) => void
  adminLanOnly: boolean
  setAdminLanOnly: (v: boolean) => void
  secSaving: boolean
  secMessage: string | null
  onSave: () => void
  onBlockIp: (ip: string, reason: string, durationHours: number) => Promise<void>
  onUnblockIp: (ip: string) => Promise<void>
  onAddWhitelist: (ip: string, note: string) => Promise<void>
  onRemoveWhitelist: (ip: string) => Promise<void>
  onQuickBlockClick: (ip: string) => void
}

export function SecurityTab({
  security,
  bans,
  whitelist,
  incidents,
  rlEnabled,
  setRlEnabled,
  rlLimit,
  setRlLimit,
  autoJailEnabled,
  setAutoJailEnabled,
  autoJailMinutes,
  setAutoJailMinutes,
  uaFilterEnabled,
  setUaFilterEnabled,
  blockEmptyUa,
  setBlockEmptyUa,
  wafEnabled,
  setWafEnabled,
  adminLanOnly,
  setAdminLanOnly,
  secSaving,
  secMessage,
  onSave,
  onBlockIp,
  onUnblockIp,
  onAddWhitelist,
  onRemoveWhitelist,
  onQuickBlockClick
}: Props) {
  const [subTab, setSubTab] = useState<SecuritySubTab>('policies')

  // Manual Blacklist Form
  const [manualIp, setManualIp] = useState('')
  const [manualReason, setManualReason] = useState('')
  const [manualHours, setManualHours] = useState(24)
  const [manualSubmitting, setManualSubmitting] = useState(false)

  // Manual Whitelist Form
  const [wlIp, setWlIp] = useState('')
  const [wlNote, setWlNote] = useState('')
  const [wlSubmitting, setWlSubmitting] = useState(false)

  const handleManualBlock = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!manualIp.trim()) return
    setManualSubmitting(true)
    try {
      await onBlockIp(manualIp.trim(), manualReason.trim() || '手动封禁', manualHours)
      setManualIp('')
      setManualReason('')
    } finally {
      setManualSubmitting(false)
    }
  }

  const handleManualWhitelist = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!wlIp.trim()) return
    setWlSubmitting(true)
    try {
      await onAddWhitelist(wlIp.trim(), wlNote.trim() || '受信任设备')
      setWlIp('')
      setWlNote('')
    } finally {
      setWlSubmitting(false)
    }
  }

  const totalActiveBans = (bans.blacklist?.length ?? 0) + (bans.jailed?.length ?? 0) + (bans.loginLocked?.length ?? 0)

  return (
    <div className="security-container">
      {/* Sub Navigation */}
      <div className="security-subnav">
        <button
          className={`sec-subnav-btn ${subTab === 'policies' ? 'active' : ''}`}
          onClick={() => setSubTab('policies')}
        >
          <Icon name="shield" size={16} /> 策略与防御规则配置
        </button>
        <button
          className={`sec-subnav-btn ${subTab === 'bans' ? 'active' : ''}`}
          onClick={() => setSubTab('bans')}
        >
          <Icon name="ban" size={16} /> 封禁与小黑屋名单
          {totalActiveBans > 0 && <span className="subnav-badge badge-rose">{totalActiveBans}</span>}
        </button>
        <button
          className={`sec-subnav-btn ${subTab === 'whitelist' ? 'active' : ''}`}
          onClick={() => setSubTab('whitelist')}
        >
          <Icon name="check" size={16} /> IP 白名单管理
          {(whitelist?.length ?? 0) > 0 && <span className="subnav-badge badge-emerald">{whitelist.length}</span>}
        </button>
        <button
          className={`sec-subnav-btn ${subTab === 'incidents' ? 'active' : ''}`}
          onClick={() => setSubTab('incidents')}
        >
          <Icon name="alert" size={16} /> 实时安全拦截日志
          {(incidents?.length ?? 0) > 0 && <span className="subnav-badge badge-amber">{incidents.length}</span>}
        </button>
      </div>

      {/* SubTab 1: Policies */}
      {subTab === 'policies' && (
        <div className="sec-subtab-content">
          {/* Dual Port Architecture */}
          <section className="dash-panel">
            <div className="panel-title-row">
              <div>
                <h2 className="panel-title">网络与端口安全架构 (Dual-Port Architecture)</h2>
                <span className="panel-desc">业务数据面与管理控制面彻底物理隔离</span>
              </div>
              <span className="chip chip-public"><Icon name="shield" size={14} /> 架构隔离已就绪</span>
            </div>

            <div className="arch-cards-row">
              <div className="arch-card">
                <div className="arch-card-head">
                  <span className="arch-title">公开业务端口</span>
                  <span className="port-badge">:18743</span>
                </div>
                <div className="arch-listen">监听: <strong>0.0.0.0:18743</strong></div>
                <p className="arch-desc">
                  承载玩家公开观战页面、手牌查询接口（<code>/query</code>）和健康探针。
                </p>
                <div className="arch-security-note safe">
                  <Icon name="check" size={14} /> 严禁访问管理后台：在业务端口上访问任何后台路径均返回 <strong>404 Not Found</strong>。
                </div>
              </div>

              <div className="arch-card">
                <div className="arch-card-head">
                  <span className="arch-title">独立管理后台端口</span>
                  <span className="port-badge">:{security?.adminPort ?? 18744}</span>
                </div>
                <div className="arch-listen">监听: <strong>0.0.0.0:{security?.adminPort ?? 18744}</strong></div>
                <p className="arch-desc">
                  专用于后台管理、实时访问统计、请求具体内容审查及安全风控策略控制。
                </p>
                <div className="arch-security-note safe">
                  <Icon name="check" size={14} /> 物理隔离：管理端口不对外响应 <code>/query</code> 观战请求，具备防爆破锁定。
                </div>
              </div>
            </div>
          </section>

          {/* Policy Settings Grid */}
          <section className="dash-panel">
            <div className="panel-title-row">
              <div>
                <h2 className="panel-title">安全风控与防火墙策略开关</h2>
                <span className="panel-desc">即时调整速率限制、WAF 规则、Auto-Jail 惩罚与管理端口访问策略</span>
              </div>
            </div>

            <div className="policy-grid-2col">
              {/* Rate Limit */}
              <div className="policy-card">
                <div className="policy-card-head">
                  <div>
                    <div className="policy-title">单 IP 速率限制 (Rate Limiting)</div>
                    <div className="policy-sub">滑动窗口算法，防止单个客户端 IP 高频刷取 /query 接口</div>
                  </div>
                  <label className="switch">
                    <input
                      type="checkbox"
                      checked={rlEnabled}
                      onChange={e => setRlEnabled(e.target.checked)}
                    />
                    <span className="slider round" />
                  </label>
                </div>
                {rlEnabled && (
                  <div className="policy-setting-row">
                    <label>单 IP 限制阈值:</label>
                    <input
                      type="number"
                      min={1}
                      max={600}
                      className="number-input-sm"
                      value={rlLimit}
                      onChange={e => setRlLimit(Number(e.target.value))}
                    />
                    <span className="unit-label">次 / 分钟</span>
                  </div>
                )}
              </div>

              {/* Auto Jail */}
              <div className="policy-card">
                <div className="policy-card-head">
                  <div>
                    <div className="policy-title">自动临时关小黑屋 (Auto-Jail)</div>
                    <div className="policy-sub">短时间内连续超限触发 429 的恶意脚本，自动封禁隔离</div>
                  </div>
                  <label className="switch">
                    <input
                      type="checkbox"
                      checked={autoJailEnabled}
                      onChange={e => setAutoJailEnabled(e.target.checked)}
                    />
                    <span className="slider round" />
                  </label>
                </div>
                {autoJailEnabled && (
                  <div className="policy-setting-row">
                    <label>惩罚封禁时长:</label>
                    <input
                      type="number"
                      min={1}
                      max={1440}
                      className="number-input-sm"
                      value={autoJailMinutes}
                      onChange={e => setAutoJailMinutes(Number(e.target.value))}
                    />
                    <span className="unit-label">分钟</span>
                  </div>
                )}
              </div>

              {/* WAF Attack Detection */}
              <div className="policy-card">
                <div className="policy-card-head">
                  <div>
                    <div className="policy-title">基础 WAF 应用防火墙</div>
                    <div className="policy-sub">深度检测请求参数与 Body，过滤 SQL 注入、路径穿越、XSS 与 RCE 探针</div>
                  </div>
                  <label className="switch">
                    <input
                      type="checkbox"
                      checked={wafEnabled}
                      onChange={e => setWafEnabled(e.target.checked)}
                    />
                    <span className="slider round" />
                  </label>
                </div>
                <div className="policy-status-text">
                  特征库: SQLi, Path Traversal (../), XSS, RCE
                </div>
              </div>

              {/* User-Agent Scanner Filter */}
              <div className="policy-card">
                <div className="policy-card-head">
                  <div>
                    <div className="policy-title">恶意扫描器 User-Agent 拦截</div>
                    <div className="policy-sub">自动封杀 sqlmap, nikto, masscan, nmap, nuclei 等扫描工具</div>
                  </div>
                  <label className="switch">
                    <input
                      type="checkbox"
                      checked={uaFilterEnabled}
                      onChange={e => setUaFilterEnabled(e.target.checked)}
                    />
                    <span className="slider round" />
                  </label>
                </div>
                <div className="policy-status-text">
                  永久受信任白名单: <code>AstralParty.Toys Mod</code> 与 <code>HandViewerMod</code>
                </div>
              </div>

              {/* Empty UA Block */}
              <div className="policy-card">
                <div className="policy-card-head">
                  <div>
                    <div className="policy-title">拦截空白 User-Agent</div>
                    <div className="policy-sub">绝大多数浏览器和合规客户端均携带 UA，拦截未传 UA 的伪造脚本</div>
                  </div>
                  <label className="switch">
                    <input
                      type="checkbox"
                      checked={blockEmptyUa}
                      onChange={e => setBlockEmptyUa(e.target.checked)}
                    />
                    <span className="slider round" />
                  </label>
                </div>
                <div className="policy-status-text">
                  状态: {blockEmptyUa ? '开启 (拒绝空 UA)' : '放行空 UA'}
                </div>
              </div>

              {/* Admin LAN Only */}
              <div className="policy-card">
                <div className="policy-card-head">
                  <div>
                    <div className="policy-title">管理端仅限局域网访问 (LAN Only)</div>
                    <div className="policy-sub">开启后彻底阻断外网/穿透隧道对管理端口访问，杜绝公网暴露风险</div>
                  </div>
                  <label className="switch">
                    <input
                      type="checkbox"
                      checked={adminLanOnly}
                      onChange={e => setAdminLanOnly(e.target.checked)}
                    />
                    <span className="slider round" />
                  </label>
                </div>
                <div className="policy-status-text">
                  范围: 允许 127.0.0.1, 192.168.x.x, 10.x.x.x, 172.16~31.x.x
                </div>
              </div>
            </div>

            <div className="policy-actions-bar">
              {secMessage && (
                <div className="alert-box success">
                  <Icon name="check" size={16} /> {secMessage}
                </div>
              )}
              <button
                className="primary-btn save-policy-btn"
                disabled={secSaving}
                onClick={onSave}
              >
                <Icon name="check" size={16} /> {secSaving ? '正在保存策略…' : '应用全部风控配置并即时生效'}
              </button>
            </div>
          </section>
        </div>
      )}

      {/* SubTab 2: Bans & Jail */}
      {subTab === 'bans' && (
        <div className="sec-subtab-content">
          {/* Manual Add Ban Panel */}
          <section className="dash-panel">
            <div className="panel-title-row">
              <div>
                <h2 className="panel-title">添加 IP 黑名单</h2>
                <span className="panel-desc">手动封禁指定恶意 IP，拒绝其所有访问请求</span>
              </div>
            </div>

            <form onSubmit={handleManualBlock} className="sec-inline-form">
              <div className="form-item">
                <label>目标 IP 地址</label>
                <input
                  type="text"
                  required
                  placeholder="例如: 114.5.1.4"
                  className="text-input"
                  value={manualIp}
                  onChange={e => setManualIp(e.target.value)}
                />
              </div>

              <div className="form-item">
                <label>封禁时长</label>
                <select
                  className="select-input"
                  value={manualHours}
                  onChange={e => setManualHours(Number(e.target.value))}
                >
                  <option value={1}>1 小时</option>
                  <option value={24}>24 小时 (1 天)</option>
                  <option value={168}>7 天 (1 周)</option>
                  <option value={720}>30 天 (1 个月)</option>
                  <option value={0}>永久封禁</option>
                </select>
              </div>

              <div className="form-item grow">
                <label>封禁原因 / 审计备注</label>
                <input
                  type="text"
                  placeholder="例如: 抓包嗅探 / 暴力撞库"
                  className="text-input"
                  value={manualReason}
                  onChange={e => setManualReason(e.target.value)}
                />
              </div>

              <button type="submit" className="danger-btn submit-sec-btn" disabled={manualSubmitting}>
                <Icon name="ban" size={16} /> {manualSubmitting ? '正在添加…' : '加入黑名单'}
              </button>
            </form>
          </section>

          {/* Active Blacklist Table */}
          <section className="dash-panel">
            <div className="panel-title-row">
              <div>
                <h2 className="panel-title">生效中的黑名单 IP ({bans.blacklist?.length ?? 0})</h2>
                <span className="panel-desc">被手动封禁的客户端列表</span>
              </div>
            </div>

            <div className="table-responsive">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>封禁 IP</th>
                    <th>封禁理由</th>
                    <th>添加时间</th>
                    <th>到期时间</th>
                    <th>拦截命中数</th>
                    <th>操作</th>
                  </tr>
                </thead>
                <tbody>
                  {(bans.blacklist?.length ?? 0) === 0 && (
                    <tr>
                      <td colSpan={6} className="table-msg">当前没有被黑名单封禁的 IP</td>
                    </tr>
                  )}
                  {bans.blacklist?.map(b => (
                    <tr key={b.ip}>
                      <td><code className="ip-code">{b.ip}</code></td>
                      <td>{b.reason || '手动封禁'}</td>
                      <td>{dateTime(b.addedUtc)} ({timeAgo(b.addedUtc)})</td>
                      <td>
                        {b.isPermanent ? (
                          <span className="chip chip-admin">永久有效</span>
                        ) : (
                          <span>{dateTime(b.expiresUtc)}</span>
                        )}
                      </td>
                      <td><strong className="text-amber">{b.hitCount}</strong> 次</td>
                      <td>
                        <button
                          className="ghost-btn-sm"
                          onClick={() => onUnblockIp(b.ip)}
                        >
                          解除封禁
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>

          {/* Auto-Jailed IPs */}
          <section className="dash-panel">
            <div className="panel-title-row">
              <div>
                <h2 className="panel-title">速率超限临时小黑屋 ({bans.jailed?.length ?? 0})</h2>
                <span className="panel-desc">由于短时间内高频超限被系统自动惩罚隔离的 IP</span>
              </div>
            </div>

            <div className="table-responsive">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>隔离 IP</th>
                    <th>惩罚原因</th>
                    <th>解封倒计时</th>
                    <th>操作</th>
                  </tr>
                </thead>
                <tbody>
                  {(bans.jailed?.length ?? 0) === 0 && (
                    <tr>
                      <td colSpan={4} className="table-msg">当前小黑屋空闲，无被隔离 IP</td>
                    </tr>
                  )}
                  {bans.jailed?.map(j => (
                    <tr key={j.ip}>
                      <td><code className="ip-code">{j.ip}</code></td>
                      <td><span className="text-amber">{j.reason}</span></td>
                      <td>
                        <span className="chip chip-public">
                          <Icon name="clock" size={12} /> 剩余约 {Math.ceil(j.remainingSeconds / 60)} 分钟
                        </span>
                      </td>
                      <td>
                        <button
                          className="ghost-btn-sm"
                          onClick={() => onUnblockIp(j.ip)}
                        >
                          提前释放
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>

          {/* Login Locked IPs */}
          {(bans.loginLocked?.length ?? 0) > 0 && (
            <section className="dash-panel">
              <div className="panel-title-row">
                <div>
                  <h2 className="panel-title">登录爆破锁定名单 ({bans.loginLocked.length})</h2>
                  <span className="panel-desc">连续密码输入错误超过 5 次的 IP</span>
                </div>
              </div>

              <div className="table-responsive">
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>客户端 IP</th>
                      <th>失败次数</th>
                      <th>最后尝试时间</th>
                      <th>操作</th>
                    </tr>
                  </thead>
                  <tbody>
                    {bans.loginLocked.map(l => (
                      <tr key={l.ip}>
                        <td><code className="ip-code">{l.ip}</code></td>
                        <td><strong className="text-rose">{l.failures} 次失败</strong></td>
                        <td>{dateTime(l.lastAttemptUtc)} ({timeAgo(l.lastAttemptUtc)})</td>
                        <td>
                          <button
                            className="ghost-btn-sm"
                            onClick={() => onUnblockIp(l.ip)}
                          >
                            解锁 IP
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </section>
          )}
        </div>
      )}

      {/* SubTab 3: Whitelist */}
      {subTab === 'whitelist' && (
        <div className="sec-subtab-content">
          <section className="dash-panel">
            <div className="panel-title-row">
              <div>
                <h2 className="panel-title">添加受信任 IP 白名单</h2>
                <span className="panel-desc">白名单 IP 将完全免除单 IP 限流、扫描器拦截与 WAF 检查</span>
              </div>
            </div>

            <form onSubmit={handleManualWhitelist} className="sec-inline-form">
              <div className="form-item">
                <label>受信任 IP 地址</label>
                <input
                  type="text"
                  required
                  placeholder="例如: 192.168.1.100"
                  className="text-input"
                  value={wlIp}
                  onChange={e => setWlIp(e.target.value)}
                />
              </div>

              <div className="form-item grow">
                <label>设备备注说明</label>
                <input
                  type="text"
                  placeholder="例如: 房主专用主机 / 内部运维机器"
                  className="text-input"
                  value={wlNote}
                  onChange={e => setWlNote(e.target.value)}
                />
              </div>

              <button type="submit" className="primary-btn submit-sec-btn" disabled={wlSubmitting}>
                <Icon name="plus" size={16} /> {wlSubmitting ? '正在添加…' : '加入白名单'}
              </button>
            </form>
          </section>

          <section className="dash-panel">
            <div className="panel-title-row">
              <div>
                <h2 className="panel-title">已配置的 IP 白名单 ({whitelist?.length ?? 0})</h2>
                <span className="panel-desc">信任列表中的设备请求将完全畅通无阻</span>
              </div>
            </div>

            <div className="table-responsive">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>信任 IP</th>
                    <th>设备备注</th>
                    <th>添加时间</th>
                    <th>操作</th>
                  </tr>
                </thead>
                <tbody>
                  {(whitelist?.length ?? 0) === 0 && (
                    <tr>
                      <td colSpan={4} className="table-msg">当前尚未添加任何自定义 IP 白名单</td>
                    </tr>
                  )}
                  {whitelist?.map(w => (
                    <tr key={w.ip}>
                      <td><code className="ip-code text-emerald">{w.ip}</code></td>
                      <td>{w.note || '受信任设备'}</td>
                      <td>{dateTime(w.addedUtc)} ({timeAgo(w.addedUtc)})</td>
                      <td>
                        <button
                          className="ghost-btn-sm text-rose"
                          onClick={() => onRemoveWhitelist(w.ip)}
                        >
                          移除白名单
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>

          <section className="dash-panel">
            <div className="rule-box trusted-box">
              <div className="rule-title">
                <span className="dot dot-emerald" /> 内置受信任工具白名单 (永久生效)
              </div>
              <p className="rule-desc">以下游戏内客户端工具已被底层核心引擎信任，不受限流影响：</p>
              <ul className="rule-list">
                <li><code>AstralParty.Toys Mod/*</code> (吉星派对官方模组)</li>
                <li><code>HandViewerMod</code> (吉星派对手牌查看器)</li>
              </ul>
            </div>
          </section>
        </div>
      )}

      {/* SubTab 4: Incidents Stream */}
      {subTab === 'incidents' && (
        <div className="sec-subtab-content">
          <section className="dash-panel">
            <div className="panel-title-row">
              <div>
                <h2 className="panel-title">实时安全拦截事件审计流 ({incidents?.length ?? 0})</h2>
                <span className="panel-desc">最近触发 WAF 规则、扫描器拦截、限流惩罚的请求流水</span>
              </div>
            </div>

            <div className="table-responsive">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>时间</th>
                    <th>等级</th>
                    <th>拦截规则 / 类别</th>
                    <th>客户端 IP</th>
                    <th>方法与路径</th>
                    <th>User-Agent</th>
                    <th>违规特征载荷</th>
                    <th>处置</th>
                  </tr>
                </thead>
                <tbody>
                  {(incidents?.length ?? 0) === 0 && (
                    <tr>
                      <td colSpan={8} className="table-msg">暂无安全拦截事件，系统运行稳定平稳</td>
                    </tr>
                  )}
                  {incidents?.map((inc, idx) => {
                    const sev = severityTone(inc.severity)
                    return (
                      <tr key={`${inc.time}-${idx}`}>
                        <td className="time-cell" title={dateTime(inc.time)}>{timeAgo(inc.time)}</td>
                        <td><span className={`chip ${sev.cls}`}>{sev.label}</span></td>
                        <td><strong>{formatCategory(inc.category)}</strong></td>
                        <td>
                          <span className={`source-badge ${inc.external ? 'ext' : 'lan'}`}>
                            {inc.external ? '外网' : '局域网'}
                          </span>
                          <code className="ip-code">{inc.ip}</code>
                        </td>
                        <td>
                          <span className="method-pill">{inc.method}</span>
                          <code className="path-code">{inc.path}</code>
                        </td>
                        <td className="ua-cell" title={inc.userAgent}>
                          <span className="text-dim-ua">{inc.userAgent || '(空 UA)'}</span>
                        </td>
                        <td className="detail-cell">
                          {inc.detail ? <code>{inc.detail}</code> : <span className="text-dim">-</span>}
                        </td>
                        <td>
                          <button
                            className="ghost-btn-sm text-rose"
                            onClick={() => onQuickBlockClick(inc.ip)}
                            title="将此 IP 加入黑名单"
                          >
                            封禁 IP
                          </button>
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          </section>
        </div>
      )}
    </div>
  )
}
