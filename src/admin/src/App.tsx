import React, { useCallback, useEffect, useState } from 'react'
import {
  Snapshot,
  SecuritySnapshot,
  Entry,
  Tab,
  ActiveBansResponse,
  WhitelistItem,
  SecurityIncident
} from './types'
import { ROOT, duration, percent, number } from './utils'
import { Icon } from './components/Icon'
import { Login } from './components/Login'
import { OverviewTab } from './components/OverviewTab'
import { RequestsTab } from './components/RequestsTab'
import { SecurityTab } from './components/SecurityTab'
import { RequestInspectorModal } from './components/RequestInspectorModal'
import { QuickBlockModal } from './components/QuickBlockModal'
import { ClientActivityTab } from './components/ClientActivityTab'
import { EndpointPoliciesTab } from './components/EndpointPoliciesTab'
import { AccountsTab } from './components/AccountsTab'

export function App() {
  const [snapshot, setSnapshot] = useState<Snapshot | null>(null)
  const [security, setSecurity] = useState<SecuritySnapshot | null>(null)
  const [activeTab, setActiveTab] = useState<Tab>('overview')
  const [unauthorized, setUnauthorized] = useState(false)
  const handleUnauthorized = useCallback(() => setUnauthorized(true), [])
  const [refreshInterval, setRefreshInterval] = useState<number>(5)
  const [refreshing, setRefreshing] = useState(false)
  const [, setLastRefreshed] = useState<Date>(new Date())

  // Security Policies State
  const [rlEnabled, setRlEnabled] = useState(false)
  const [rlLimit, setRlLimit] = useState(60)
  const [autoJailEnabled, setAutoJailEnabled] = useState(true)
  const [autoJailMinutes, setAutoJailMinutes] = useState(15)
  const [uaFilterEnabled, setUaFilterEnabled] = useState(true)
  const [blockEmptyUa, setBlockEmptyUa] = useState(true)
  const [wafEnabled, setWafEnabled] = useState(true)
  const [adminLanOnly, setAdminLanOnly] = useState(false)
  const [secSaving, setSecSaving] = useState(false)
  const [secMessage, setSecMessage] = useState<string | null>(null)

  // Security Incident Events & Bans State
  const [incidents, setIncidents] = useState<SecurityIncident[]>([])
  const [bans, setBans] = useState<ActiveBansResponse>({ blacklist: [], jailed: [], loginLocked: [] })
  const [whitelist, setWhitelist] = useState<WhitelistItem[]>([])

  // Modal states
  const [inspectEntry, setInspectEntry] = useState<Entry | null>(null)
  const [copied, setCopied] = useState(false)
  const [quickBlockIp, setQuickBlockIp] = useState<string | null>(null)

  const copyToClipboard = (text: string) => {
    navigator.clipboard.writeText(text).then(() => {
      setCopied(true)
      setTimeout(() => setCopied(false), 2000)
    })
  }

  const loadData = useCallback(async () => {
    try {
      setRefreshing(true)
      const [resStats, resSec, resBans, resWl, resEvents] = await Promise.all([
        fetch(`${ROOT}/api/stats`, { credentials: 'same-origin', cache: 'no-store' }),
        fetch(`${ROOT}/api/security`, { credentials: 'same-origin', cache: 'no-store' }).catch(() => null),
        fetch(`${ROOT}/api/security/bans`, { credentials: 'same-origin', cache: 'no-store' }).catch(() => null),
        fetch(`${ROOT}/api/security/whitelist`, { credentials: 'same-origin', cache: 'no-store' }).catch(() => null),
        fetch(`${ROOT}/api/security/events?max=100`, { credentials: 'same-origin', cache: 'no-store' }).catch(() => null)
      ])

      if (resStats.status === 401) {
        setUnauthorized(true)
        return
      }
      if (!resStats.ok) throw new Error(`HTTP ${resStats.status}`)

      const snap = await resStats.json() as Snapshot
      setSnapshot(snap)
      setUnauthorized(false)
      setLastRefreshed(new Date())

      if (resSec && resSec.ok) {
        const sec = await resSec.json() as SecuritySnapshot
        setSecurity(sec)
        setRlEnabled(sec.rateLimitEnabled)
        setRlLimit(sec.rateLimitPerMinute)
        setAutoJailEnabled(sec.autoJailEnabled)
        setAutoJailMinutes(sec.autoJailMinutes)
        setUaFilterEnabled(sec.uaFilterEnabled)
        setBlockEmptyUa(sec.blockEmptyUa)
        setWafEnabled(sec.wafAttackDetectionEnabled)
        setAdminLanOnly(sec.adminLanOnly)
      }

      if (resBans && resBans.ok) {
        const b = await resBans.json() as ActiveBansResponse
        setBans(b)
      }

      if (resWl && resWl.ok) {
        const wl = await resWl.json() as WhitelistItem[]
        setWhitelist(wl)
      }

      if (resEvents && resEvents.ok) {
        const ev = await resEvents.json() as SecurityIncident[]
        setIncidents(ev)
      }
    } catch {
      // transient network error
    } finally {
      setRefreshing(false)
    }
  }, [])

  useEffect(() => {
    loadData()
  }, [loadData])

  useEffect(() => {
    if (refreshInterval <= 0) return
    const timer = setInterval(loadData, refreshInterval * 1000)
    return () => clearInterval(timer)
  }, [refreshInterval, loadData])

  const saveSecurityConfig = async () => {
    try {
      setSecSaving(true)
      setSecMessage(null)
      const res = await fetch(`${ROOT}/api/security/config`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          rateLimitEnabled: rlEnabled,
          rateLimitPerMinute: Number(rlLimit),
          autoJailEnabled,
          autoJailMinutes: Number(autoJailMinutes),
          uaFilterEnabled,
          blockEmptyUa,
          wafAttackDetectionEnabled: wafEnabled,
          adminLanOnly
        }),
        credentials: 'same-origin'
      })
      if (!res.ok) {
        if (res.status === 401) {
          throw new Error('登录凭据已失效 (401)，请刷新页面重新登录')
        }
        const errText = await res.text().catch(() => '')
        throw new Error(`保存失败 (HTTP ${res.status}): ${errText || '服务未响应'}`)
      }
      const updated = await res.json() as SecuritySnapshot
      setSecurity(updated)
      setSecMessage('安全风控与防火墙策略已即时生效！')
      setTimeout(() => setSecMessage(null), 3000)
    } catch (err: any) {
      setSecMessage(err?.message || '保存策略失败，请重试')
    } finally {
      setSecSaving(false)
    }
  }

  const blockIp = async (ip: string, reason: string, durationHours: number) => {
    try {
      const res = await fetch(`${ROOT}/api/security/ip/block`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ip, reason, durationHours }),
        credentials: 'same-origin'
      })
      if (res.ok) {
        const nextBans = await res.json() as ActiveBansResponse
        setBans(nextBans)
        loadData()
      }
    } catch { }
  }

  const unblockIp = async (ip: string) => {
    try {
      const res = await fetch(`${ROOT}/api/security/ip/unblock`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ip }),
        credentials: 'same-origin'
      })
      if (res.ok) {
        const nextBans = await res.json() as ActiveBansResponse
        setBans(nextBans)
        loadData()
      }
    } catch { }
  }

  const addWhitelist = async (ip: string, note: string) => {
    try {
      const res = await fetch(`${ROOT}/api/security/ip/whitelist`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ip, note }),
        credentials: 'same-origin'
      })
      if (res.ok) {
        const nextWl = await res.json() as WhitelistItem[]
        setWhitelist(nextWl)
        loadData()
      }
    } catch { }
  }

  const removeWhitelist = async (ip: string) => {
    try {
      const res = await fetch(`${ROOT}/api/security/ip/unwhitelist`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ ip }),
        credentials: 'same-origin'
      })
      if (res.ok) {
        const nextWl = await res.json() as WhitelistItem[]
        setWhitelist(nextWl)
        loadData()
      }
    } catch { }
  }

  if (unauthorized) {
    const failed = window.location.search.includes('error=1')
    return <Login failed={failed} />
  }

  if (!snapshot) {
    return (
      <div className="init-screen">
        <div className="spinner" />
        <p>正在连接控制台服务…</p>
      </div>
    )
  }

  const totalSecurityBlocks = (security?.blockedUaCount ?? 0)
    + (security?.rateLimitedCount ?? 0)
    + (security?.wafBlockedCount ?? 0)
    + (security?.blacklistBlockedCount ?? 0)
    + (security?.autoJailCount ?? 0)
    + (security?.adminLanBlockedCount ?? 0)

  return (
    <div className="dashboard-root">
      {/* Top Header */}
      <header className="dash-header">
        <div className="header-left">
          <div className="logo-group">
            <span className="logo-icon"><Icon name="shield" size={20} /></span>
            <div>
              <h1 className="logo-title">吉星派对 <strong>观战台控制台</strong></h1>
              <div className="port-chips">
                <span className="chip chip-public" title="公开观战与静态网页端口">
                  <span className="dot dot-sky" /> 业务端 :18743 (0.0.0.0)
                </span>
                <span className="chip chip-admin" title="独立管理后台与控制API端口">
                  <span className="dot dot-emerald" /> 管理端 :{security?.adminPort ?? 18744} (0.0.0.0)
                </span>
              </div>
            </div>
          </div>
        </div>

        <div className="header-right">
          <div className="refresh-control">
            <span className="refresh-label">自动刷新:</span>
            <select
              className="refresh-select"
              value={refreshInterval}
              onChange={e => setRefreshInterval(Number(e.target.value))}
            >
              <option value={0}>关闭</option>
              <option value={3}>3秒</option>
              <option value={5}>5秒</option>
              <option value={10}>10秒</option>
            </select>
            <button
              className={`icon-btn ${refreshing ? 'spinning' : ''}`}
              onClick={loadData}
              title="立即刷新"
            >
              <Icon name="refresh" size={16} />
            </button>
          </div>

          <form action={`${ROOT}/logout`} method="post">
            <button type="submit" className="ghost-btn logout-btn" title="退出登录">
              <Icon name="logout" size={16} /> <span>退出</span>
            </button>
          </form>
        </div>
      </header>

      {/* KPI Bento Grid */}
      <section className="kpi-grid">
        <div className="kpi-card">
          <div className="kpi-head">
            <span className="kpi-title">累计请求总量</span>
            <span className="kpi-badge"><Icon name="activity" size={14} /> 运行中</span>
          </div>
          <div className="kpi-val">{number.format(snapshot.totalRequests)}</div>
          <div className="kpi-sub">
            已持续稳定运行 <strong>{duration(snapshot.uptimeSeconds)}</strong>
          </div>
        </div>

        <div className="kpi-card">
          <div className="kpi-head">
            <span className="kpi-title">流量分布 (外网 / 局域网)</span>
            <span className="kpi-badge"><Icon name="globe" size={14} /> 来源</span>
          </div>
          <div className="kpi-val-row">
            <div>
              <span className="source-dot ext-dot" /> 外网: <strong>{number.format(snapshot.externalRequests)}</strong> ({percent(snapshot.externalRequests, snapshot.totalRequests)})
            </div>
            <div>
              <span className="source-dot lan-dot" /> 局域网: <strong>{number.format(snapshot.lanRequests)}</strong> ({percent(snapshot.lanRequests, snapshot.totalRequests)})
            </div>
          </div>
          <div className="dual-progress-bar">
            <div className="prog-ext" style={{ width: percent(snapshot.externalRequests, snapshot.totalRequests) }} />
            <div className="prog-lan" style={{ width: percent(snapshot.lanRequests, snapshot.totalRequests) }} />
          </div>
        </div>

        <div className="kpi-card">
          <div className="kpi-head">
            <span className="kpi-title">唯一访客画像</span>
            <span className="kpi-badge"><Icon name="server" size={14} /> 独立指标</span>
          </div>
          <div className="kpi-val-row">
            <div>
              独立 IP 数: <strong>{number.format(snapshot.uniqueIps)}</strong>
            </div>
            <div>
              独立 UA 数: <strong>{number.format(snapshot.uniqueUserAgents)}</strong>
            </div>
          </div>
          <div className="kpi-sub">
            数据存储: <strong>{snapshot.persisted ? '持久化运行' : '内存实时模式'}</strong>
          </div>
        </div>

        <div className="kpi-card">
          <div className="kpi-head">
            <span className="kpi-title">安全风控与防火墙</span>
            <span className={`kpi-badge ${security?.rateLimitEnabled || security?.wafAttackDetectionEnabled ? 'badge-on' : 'badge-off'}`}>
              <Icon name="shield" size={14} /> {security?.rateLimitEnabled || security?.wafAttackDetectionEnabled ? '主动防御中' : '基础防护'}
            </span>
          </div>
          <div className="kpi-val-row">
            <div>
              拦截事件: <strong className="text-amber">{totalSecurityBlocks} 次</strong>
            </div>
            <div>
              黑名单 IP: <strong className="text-rose">{security?.activeBlacklistedCount ?? 0}</strong>
            </div>
          </div>
          <div className="kpi-sub">
            WAF: {security?.wafAttackDetectionEnabled ? '开启' : '关闭'} · 限流: {security?.rateLimitEnabled ? `${security.rateLimitPerMinute}/分` : '关闭'} · 局域网管理: {security?.adminLanOnly ? '严格限制' : '开放'}
          </div>
        </div>
      </section>

      {/* Tab Navigation */}
      <nav className="tab-nav">
        <button
          className={`tab-btn ${activeTab === 'overview' ? 'active' : ''}`}
          onClick={() => setActiveTab('overview')}
        >
          <Icon name="activity" size={16} /> 访问趋势与分布
        </button>
        <button
          className={`tab-btn ${activeTab === 'requests' ? 'active' : ''}`}
          onClick={() => setActiveTab('requests')}
        >
          <Icon name="list" size={16} /> 请求日志与具体内容
        </button>
        <button
          className={`tab-btn ${activeTab === 'security' ? 'active' : ''}`}
          onClick={() => setActiveTab('security')}
        >
          <Icon name="shield" size={16} /> 安全风控与 WAF 防护
          {totalSecurityBlocks > 0 && <span className="tab-pill-badge">{totalSecurityBlocks}</span>}
        </button>
        <button className={`tab-btn ${activeTab === 'accounts' ? 'active' : ''}`} onClick={() => setActiveTab('accounts')}>官方账号池</button>
        <button className={`tab-btn ${activeTab === 'clients' ? 'active' : ''}`} onClick={() => setActiveTab('clients')}>客户端与查询活动</button>
        <button className={`tab-btn ${activeTab === 'endpoints' ? 'active' : ''}`} onClick={() => setActiveTab('endpoints')}>接口开关</button>
      </nav>

      {/* Main Tab Views */}
      <main className="tab-content">
        {activeTab === 'accounts' && <AccountsTab onUnauthorized={handleUnauthorized} />}
        {activeTab === 'clients' && <ClientActivityTab refreshInterval={refreshInterval} onUnauthorized={handleUnauthorized} />}
        {activeTab === 'endpoints' && <EndpointPoliciesTab onUnauthorized={handleUnauthorized} />}
        {activeTab === 'overview' && (
          <OverviewTab
            snapshot={snapshot}
            security={security}
            onInspect={setInspectEntry}
            onQuickBlockClick={ip => setQuickBlockIp(ip)}
            onNavigateToRequests={() => setActiveTab('requests')}
            onNavigateToSecurity={() => setActiveTab('security')}
          />
        )}

        {activeTab === 'requests' && (
          <RequestsTab onInspect={setInspectEntry} refreshInterval={refreshInterval} onUnauthorized={handleUnauthorized} />
        )}

        {activeTab === 'security' && (
          <SecurityTab
            security={security}
            bans={bans}
            whitelist={whitelist}
            incidents={incidents}
            rlEnabled={rlEnabled}
            setRlEnabled={setRlEnabled}
            rlLimit={rlLimit}
            setRlLimit={setRlLimit}
            autoJailEnabled={autoJailEnabled}
            setAutoJailEnabled={setAutoJailEnabled}
            autoJailMinutes={autoJailMinutes}
            setAutoJailMinutes={setAutoJailMinutes}
            uaFilterEnabled={uaFilterEnabled}
            setUaFilterEnabled={setUaFilterEnabled}
            blockEmptyUa={blockEmptyUa}
            setBlockEmptyUa={setBlockEmptyUa}
            wafEnabled={wafEnabled}
            setWafEnabled={setWafEnabled}
            adminLanOnly={adminLanOnly}
            setAdminLanOnly={setAdminLanOnly}
            secSaving={secSaving}
            secMessage={secMessage}
            onSave={saveSecurityConfig}
            onBlockIp={blockIp}
            onUnblockIp={unblockIp}
            onAddWhitelist={addWhitelist}
            onRemoveWhitelist={removeWhitelist}
            onQuickBlockClick={ip => setQuickBlockIp(ip)}
          />
        )}
      </main>

      {/* Request Inspection Modal */}
      {inspectEntry && (
        <RequestInspectorModal
          refreshInterval={refreshInterval}
          entry={inspectEntry}
          copied={copied}
          onClose={() => setInspectEntry(null)}
          onCopy={copyToClipboard}
          onBlockIp={ip => {
            setQuickBlockIp(ip)
            setInspectEntry(null)
          }}
        />
      )}

      {/* Quick Block IP Modal */}
      {quickBlockIp && (
        <QuickBlockModal
          ip={quickBlockIp}
          onClose={() => setQuickBlockIp(null)}
          onConfirm={blockIp}
        />
      )}
    </div>
  )
}
