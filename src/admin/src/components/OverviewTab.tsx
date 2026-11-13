import React from 'react'
import { Snapshot, SecuritySnapshot, Entry } from '../types'
import { number, percent, statusTone, clientBadge, timeAgo, dateTime } from '../utils'
import { TrendBarChart } from './TrendBarChart'
import { Icon } from './Icon'

export interface OverviewTabProps {
  snapshot: Snapshot
  security: SecuritySnapshot | null
  onInspect: (entry: Entry) => void
  onQuickBlockClick: (ip: string) => void
  onNavigateToRequests: () => void
  onNavigateToSecurity: () => void
}

function isPrivateIp(ip: string): boolean {
  if (!ip) return false
  return ip.startsWith('192.168.') || ip.startsWith('10.') || ip.startsWith('172.16.') ||
         ip.startsWith('172.17.') || ip.startsWith('172.18.') || ip.startsWith('172.19.') ||
         ip.startsWith('172.2') || ip.startsWith('172.3') || ip === '127.0.0.1' ||
         ip === '::1' || ip === 'localhost'
}

function isTrustedClient(ua: string): boolean {
  if (!ua) return false
  return ua.includes('AstralParty.Toys') || ua.includes('HandViewerMod')
}

function getPathDescription(path: string): string {
  if (!path) return '未知路径'
  if (path.startsWith('/query')) return '观战手牌数据查询 (核心业务)'
  if (path.startsWith('/player')) return '玩家 UID 公开资料查询'
  if (path.startsWith('/health')) return '容器/进程存活心跳健康检查'
  if (path.startsWith('/ui/config')) return '观战网页前端凭据配置'
  if (path.startsWith('/status')) return '后台服务运行状态检查'
  if (path === '/' || path === '/index.html') return '公开观战台前端首页'
  if (path.startsWith('/assets/')) return '前端静态资源与脚本文件'
  if (path.startsWith('/api/stats')) return '访问统计指标拉取'
  if (path.startsWith('/api/security')) return '安全风控策略与规则管理'
  if (path.startsWith('/api/requests')) return '请求明细历史检索查询'
  if (path === '/login') return '管理员身份验证登录'
  if (path === '/logout') return '管理员会话注销'
  return '业务接口 / 静态资源'
}

function getStatusDescription(code: number): { category: string; desc: string } {
  switch (code) {
    case 200: return { category: '2xx 成功', desc: '正常响应 / 业务查询成功' }
    case 302: return { category: '3xx 重定向', desc: '页面或登录重定向跳转' }
    case 304: return { category: '3xx 缓存有效', desc: '协商缓存命中 (Not Modified)' }
    case 400: return { category: '4xx 客户端错误', desc: '参数错误 / WAF 恶意载荷过滤拦截' }
    case 401: return { category: '4xx 未授权', desc: '管理员 Cookie 缺失或无效' }
    case 403: return { category: '4xx 拒绝访问', desc: 'IP 黑名单 / 扫描器拦截 / 端口越权' }
    case 404: return { category: '4xx 未找到', desc: '观战码不存在 / 路由未匹配' }
    case 429: return { category: '4xx 请求超频', desc: '触发滑动窗口限流惩罚 (Rate Limited)' }
    case 500: return { category: '5xx 服务端错误', desc: '服务端未处理异常' }
    default:
      if (code >= 200 && code < 300) return { category: '2xx 成功', desc: 'HTTP 成功请求' }
      if (code >= 300 && code < 400) return { category: '3xx 重定向', desc: 'HTTP 重定向' }
      if (code >= 400 && code < 500) return { category: '4xx 客户端错误', desc: 'HTTP 客户端错误' }
      if (code >= 500) return { category: '5xx 服务端错误', desc: 'HTTP 服务端错误' }
      return { category: '其他', desc: 'HTTP 响应' }
  }
}

export function OverviewTab({
  snapshot,
  security,
  onInspect,
  onQuickBlockClick,
  onNavigateToRequests,
  onNavigateToSecurity
}: OverviewTabProps) {
  const maxDayCount = Math.max(...snapshot.byDay.map(d => d.count), 1)

  return (
    <div className="overview-container">
      {/* 24h Trend Chart */}
      <section className="dash-panel trend-panel">
        <div className="panel-title-row">
          <div>
            <h2 className="panel-title">24小时请求量趋势</h2>
            <span className="panel-desc">按小时统计流量走势，展示全天峰值与波动分布</span>
          </div>
          <span className="trend-summary">
            近72小时累计: <strong>{number.format(snapshot.byHour.reduce((a, b) => a + b.count, 0))}</strong> 次
          </span>
        </div>

        <div className="chart-canvas-wrap">
          <TrendBarChart values={snapshot.byHour.slice(-24)} />
        </div>
      </section>

      {/* Table 1: Dual-Port Physical Architecture Table */}
      <section className="dash-panel">
        <div className="panel-title-row">
          <div>
            <h2 className="panel-title">网络拓扑与物理隔离架构</h2>
            <span className="panel-desc">业务数据面与运维控制面物理双端口隔离运行状态</span>
          </div>
          <button className="ghost-btn" onClick={onNavigateToSecurity}>
            <Icon name="shield" size={14} /> 策略中心配置 →
          </button>
        </div>
        <div className="table-responsive">
          <table className="data-table table-compact">
            <thead>
              <tr>
                <th>服务平面</th>
                <th>监听端口</th>
                <th>绑定地址</th>
                <th>开放职责与核心路由</th>
                <th>安全防护与隔离策略</th>
                <th>当前状态</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td><strong style={{ color: '#38bdf8' }}>业务数据平面</strong></td>
                <td><code className="ip-code">:{security?.publicPort ?? 18743}</code></td>
                <td><code>0.0.0.0</code></td>
                <td>玩家公开观战、<code>/query</code> 查询、<code>/health</code> 健康检查</td>
                <td>管理路由返回 404 · 所有客户端执行统一限流策略</td>
                <td><span className="status-pill tone-success">运行中</span></td>
              </tr>
              <tr>
                <td><strong style={{ color: '#34d399' }}>控制与管理平面</strong></td>
                <td><code className="ip-code">:{security?.adminPort ?? 18744}</code></td>
                <td><code>0.0.0.0</code></td>
                <td>控制台仪表盘、安全风控、请求审计、凭据导入</td>
                <td>物理端口隔离 · 严格阻断 <code>/query</code> 业务调用 · 防暴力破解</td>
                <td><span className="status-pill tone-success">独立守护</span></td>
              </tr>
              <tr>
                <td><strong style={{ color: '#c084fc' }}>数据持久化存储</strong></td>
                <td>-</td>
                <td>磁盘持久化卷</td>
                <td>累计统计计数 (JSON) + 有保留期限的请求历史 (SQLite 数据库)</td>
                <td>掉电保护 · 容器重启历史无缝续存 · 自动规则存盘</td>
                <td><span className="status-pill tone-info">{snapshot.persisted ? '已持久化' : '内存实时模式'}</span></td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>

      {/* Table 2: Recent Real-Time Activity Table */}
      <section className="dash-panel">
        <div className="panel-title-row">
          <div>
            <h2 className="panel-title">最新实时请求流 (Top 10)</h2>
            <span className="panel-desc">实时捕获的最新进站请求流量明细与载荷快照</span>
          </div>
          <button className="ghost-btn" onClick={onNavigateToRequests}>
            <Icon name="list" size={14} /> 查看保留期内请求日志 ({number.format(snapshot.totalRequests)}) →
          </button>
        </div>
        <div className="table-responsive">
          <table className="data-table table-compact">
            <thead>
              <tr>
                <th>发生时间</th>
                <th>网络属性</th>
                <th>客户端 IP</th>
                <th>方法与请求路径</th>
                <th>状态码</th>
                <th>客户端分类</th>
                <th>请求载荷 / 内容摘要</th>
                <th style={{ textAlign: 'right' }}>操作</th>
              </tr>
            </thead>
            <tbody>
              {snapshot.recent.slice(0, 10).map((req, idx) => {
                const badge = clientBadge(req.userAgent)
                return (
                  <tr key={`${req.time}-${idx}`} className="table-row">
                    <td className="time-cell" title={dateTime(req.time)}>
                      {timeAgo(req.time)}
                    </td>
                    <td>
                      <span className={`source-badge ${req.external ? 'ext' : 'lan'}`}>
                        {req.external ? '公网外网' : '局域网'}
                      </span>
                    </td>
                    <td>
                      <code className="ip-code">{req.ip}</code>
                    </td>
                    <td>
                      <span className="table-truncate-text" title={req.path}>
                        <span className={`method-pill method-${req.method.toLowerCase()}`}>{req.method}</span>{' '}
                        <code>{req.path}</code>
                      </span>
                    </td>
                    <td>
                      <span className={`status-pill ${statusTone(req.status)}`}>
                        {req.status}
                      </span>
                    </td>
                    <td>
                      <span className={`client-chip ${badge.tone}`} title={req.userAgent}>
                        {badge.label}
                      </span>
                    </td>
                    <td>
                      {req.content ? (
                        <span className="table-truncate-payload" title={req.content}>
                          {req.content}
                        </span>
                      ) : (
                        <span style={{ color: 'var(--text-dim)', fontSize: '0.75rem' }}>-</span>
                      )}
                    </td>
                    <td style={{ textAlign: 'right' }}>
                      <div className="table-action-group" style={{ justifyContent: 'flex-end' }}>
                        <button
                          className="btn-table-action"
                          onClick={() => onInspect(req)}
                          title="查看完整请求详情与载荷"
                        >
                          <Icon name="eye" size={13} /> 详情
                        </button>
                        <button
                          className="btn-table-action danger"
                          onClick={() => onQuickBlockClick(req.ip)}
                          title="快捷封禁此 IP"
                        >
                          <Icon name="ban" size={13} /> 封禁
                        </button>
                      </div>
                    </td>
                  </tr>
                )
              })}
              {snapshot.recent.length === 0 && (
                <tr>
                  <td colSpan={8} className="table-msg">暂无实时请求记录</td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </section>

      {/* Grid 1: Top IPs & Top Paths Tables */}
      <div className="overview-tables-grid">
        {/* Table 3: Top IPs Table */}
        <section className="dash-panel">
          <div className="panel-title-row">
            <div>
              <h2 className="panel-title">Top 来源 IP 统计排名</h2>
              <span className="panel-desc">请求频次最高的客户端地址分布</span>
            </div>
            <span className="trend-summary">独立 IP: <strong>{number.format(snapshot.uniqueIps)}</strong></span>
          </div>
          <div className="table-responsive">
            <table className="data-table table-compact">
              <thead>
                <tr>
                  <th style={{ width: '40px' }}>排名</th>
                  <th>客户端 IP</th>
                  <th>网络属性</th>
                  <th>累计请求量</th>
                  <th>流量占比</th>
                  <th style={{ textAlign: 'right' }}>快捷操作</th>
                </tr>
              </thead>
              <tbody>
                {snapshot.byIp.slice(0, 10).map((ip, idx) => {
                  const pct = percent(ip.count, snapshot.totalRequests)
                  const isLan = isPrivateIp(ip.key)
                  return (
                    <tr key={ip.key} className="table-row">
                      <td style={{ color: 'var(--text-dim)', fontFamily: 'var(--font-mono)' }}>
                        #{idx + 1}
                      </td>
                      <td>
                        <code className="ip-code">{ip.key}</code>
                      </td>
                      <td>
                        <span className={`source-badge ${isLan ? 'lan' : 'ext'}`}>
                          {isLan ? '私有局域网' : '外网公网'}
                        </span>
                      </td>
                      <td style={{ fontFamily: 'var(--font-mono)' }}>
                        <strong>{number.format(ip.count)}</strong> 次
                      </td>
                      <td>
                        <div className="table-progress-cell">
                          <div className="mini-bar-bg">
                            <div className="mini-bar-fill" style={{ width: pct }} />
                          </div>
                          <span style={{ fontSize: '0.75rem', fontFamily: 'var(--font-mono)' }}>{pct}</span>
                        </div>
                      </td>
                      <td style={{ textAlign: 'right' }}>
                        <button
                          className="btn-table-action danger"
                          onClick={() => onQuickBlockClick(ip.key)}
                          title="封禁此 IP"
                        >
                          <Icon name="ban" size={13} /> 封禁
                        </button>
                      </td>
                    </tr>
                  )
                })}
                {snapshot.byIp.length === 0 && (
                  <tr>
                    <td colSpan={6} className="table-msg">暂无 IP 统计</td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </section>

        {/* Table 4: Top Paths Table */}
        <section className="dash-panel">
          <div className="panel-title-row">
            <div>
              <h2 className="panel-title">Top 访问接口与资源路径</h2>
              <span className="panel-desc">最频繁被请求的服务端路由接口</span>
            </div>
            <span className="trend-summary">路由数: <strong>{snapshot.byPath.length}</strong></span>
          </div>
          <div className="table-responsive">
            <table className="data-table table-compact">
              <thead>
                <tr>
                  <th style={{ width: '40px' }}>排名</th>
                  <th>访问路径</th>
                  <th>功能说明</th>
                  <th>累计请求量</th>
                  <th>流量占比</th>
                </tr>
              </thead>
              <tbody>
                {snapshot.byPath.slice(0, 10).map((p, idx) => {
                  const pct = percent(p.count, snapshot.totalRequests)
                  return (
                    <tr key={p.key} className="table-row">
                      <td style={{ color: 'var(--text-dim)', fontFamily: 'var(--font-mono)' }}>
                        #{idx + 1}
                      </td>
                      <td>
                        <code style={{ color: '#38bdf8' }}>{p.key}</code>
                      </td>
                      <td>
                        <span style={{ fontSize: '0.78rem', color: 'var(--text-muted)' }}>
                          {getPathDescription(p.key)}
                        </span>
                      </td>
                      <td style={{ fontFamily: 'var(--font-mono)' }}>
                        <strong>{number.format(p.count)}</strong> 次
                      </td>
                      <td>
                        <div className="table-progress-cell">
                          <div className="mini-bar-bg">
                            <div className="mini-bar-fill emerald" style={{ width: pct }} />
                          </div>
                          <span style={{ fontSize: '0.75rem', fontFamily: 'var(--font-mono)' }}>{pct}</span>
                        </div>
                      </td>
                    </tr>
                  )
                })}
                {snapshot.byPath.length === 0 && (
                  <tr>
                    <td colSpan={5} className="table-msg">暂无路径统计</td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </section>
      </div>

      {/* Grid 2: Top User-Agents & HTTP Status Tables */}
      <div className="overview-tables-grid">
        {/* Table 5: Top User-Agents Table */}
        <section className="dash-panel">
          <div className="panel-title-row">
            <div>
              <h2 className="panel-title">Top 客户端 User-Agent 分布</h2>
              <span className="panel-desc">访问来源工具、模组与浏览器分布</span>
            </div>
            <span className="trend-summary">独立 UA: <strong>{number.format(snapshot.uniqueUserAgents)}</strong></span>
          </div>
          <div className="table-responsive">
            <table className="data-table table-compact">
              <thead>
                <tr>
                  <th style={{ width: '40px' }}>排名</th>
                  <th>客户端分类</th>
                  <th>User-Agent 详细标识</th>
                  <th>授信状态</th>
                  <th>请求次数</th>
                  <th>占比</th>
                </tr>
              </thead>
              <tbody>
                {snapshot.byUserAgent.slice(0, 10).map((ua, idx) => {
                  const badge = clientBadge(ua.key)
                  const trusted = isTrustedClient(ua.key)
                  const pct = percent(ua.count, snapshot.totalRequests)
                  return (
                    <tr key={ua.key} className="table-row">
                      <td style={{ color: 'var(--text-dim)', fontFamily: 'var(--font-mono)' }}>
                        #{idx + 1}
                      </td>
                      <td>
                        <span className={`client-chip ${badge.tone}`}>{badge.label}</span>
                      </td>
                      <td>
                        <span className="table-truncate-text" title={ua.key}>
                          {ua.key || '<空 User-Agent>'}
                        </span>
                      </td>
                      <td>
                        {trusted ? (
                          <span className="badge-trusted">
                            <Icon name="check" size={12} /> 永久免检
                          </span>
                        ) : (
                          <span className="badge-normal">常规审计</span>
                        )}
                      </td>
                      <td style={{ fontFamily: 'var(--font-mono)' }}>
                        <strong>{number.format(ua.count)}</strong>
                      </td>
                      <td>
                        <div className="table-progress-cell">
                          <div className="mini-bar-bg">
                            <div className="mini-bar-fill" style={{ width: pct }} />
                          </div>
                          <span style={{ fontSize: '0.75rem', fontFamily: 'var(--font-mono)' }}>{pct}</span>
                        </div>
                      </td>
                    </tr>
                  )
                })}
                {snapshot.byUserAgent.length === 0 && (
                  <tr>
                    <td colSpan={6} className="table-msg">暂无 User-Agent 统计</td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </section>

        {/* Table 6: HTTP Status Breakdown Table */}
        <section className="dash-panel">
          <div className="panel-title-row">
            <div>
              <h2 className="panel-title">HTTP 状态码分布与业务审计</h2>
              <span className="panel-desc">请求处理结果与错误健康度审计</span>
            </div>
            <span className="trend-summary">状态码类别: <strong>{snapshot.byStatus.length}</strong></span>
          </div>
          <div className="table-responsive">
            <table className="data-table table-compact">
              <thead>
                <tr>
                  <th>状态码</th>
                  <th>分类</th>
                  <th>语义与典型场景说明</th>
                  <th>请求总计</th>
                  <th>占比份额</th>
                </tr>
              </thead>
              <tbody>
                {snapshot.byStatus.map(s => {
                  const code = Number(s.key)
                  const info = getStatusDescription(code)
                  const pct = percent(s.count, snapshot.totalRequests)
                  return (
                    <tr key={s.key} className="table-row">
                      <td>
                        <span className={`status-pill ${statusTone(code)}`}>{s.key}</span>
                      </td>
                      <td style={{ fontWeight: 500 }}>{info.category}</td>
                      <td>
                        <span style={{ fontSize: '0.78rem', color: 'var(--text-muted)' }}>{info.desc}</span>
                      </td>
                      <td style={{ fontFamily: 'var(--font-mono)' }}>
                        <strong>{number.format(s.count)}</strong> 次
                      </td>
                      <td>
                        <div className="table-progress-cell">
                          <div className="mini-bar-bg">
                            <div
                              className={`mini-bar-fill ${code === 200 ? 'emerald' : code >= 400 && code < 500 ? 'amber' : code >= 500 ? 'rose' : ''}`}
                              style={{ width: pct }}
                            />
                          </div>
                          <span style={{ fontSize: '0.75rem', fontFamily: 'var(--font-mono)' }}>{pct}</span>
                        </div>
                      </td>
                    </tr>
                  )
                })}
                {snapshot.byStatus.length === 0 && (
                  <tr>
                    <td colSpan={5} className="table-msg">暂无状态码统计</td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </section>
      </div>

      {/* Table 7: Daily Traffic History Table */}
      {snapshot.byDay.length > 0 && (
        <section className="dash-panel">
          <div className="panel-title-row">
            <div>
              <h2 className="panel-title">每日历史累计流量走势汇总</h2>
              <span className="panel-desc">按自然日归档的每日访问请求统计与峰值对比</span>
            </div>
            <span className="trend-summary">记录天数: <strong>{snapshot.byDay.length}</strong> 天</span>
          </div>
          <div className="table-responsive">
            <table className="data-table table-compact">
              <thead>
                <tr>
                  <th style={{ width: '140px' }}>日期 (UTC)</th>
                  <th>当日请求总量</th>
                  <th>相对峰值走势对比</th>
                  <th style={{ textAlign: 'right' }}>全周期总体占比</th>
                </tr>
              </thead>
              <tbody>
                {snapshot.byDay.slice(-14).reverse().map(day => {
                  const relPct = percent(day.count, maxDayCount)
                  const totalPct = percent(day.count, snapshot.totalRequests)
                  return (
                    <tr key={day.key} className="table-row">
                      <td>
                        <code style={{ color: '#7dd3fc', fontWeight: 500 }}>{day.key}</code>
                      </td>
                      <td style={{ fontFamily: 'var(--font-mono)' }}>
                        <strong>{number.format(day.count)}</strong> 次请求
                      </td>
                      <td>
                        <div className="table-progress-cell">
                          <div className="mini-bar-bg" style={{ maxWidth: '240px' }}>
                            <div className="mini-bar-fill emerald" style={{ width: relPct }} />
                          </div>
                          <span style={{ fontSize: '0.75rem', color: 'var(--text-dim)', fontFamily: 'var(--font-mono)' }}>
                            峰值比: {relPct}
                          </span>
                        </div>
                      </td>
                      <td style={{ textAlign: 'right', fontFamily: 'var(--font-mono)', color: 'var(--text-muted)' }}>
                        {totalPct}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        </section>
      )}
    </div>
  )
}
