import React, { useEffect, useRef, useState } from 'react'
import { createRoot } from 'react-dom/client'
import {
  api,
  querySnapshot,
  type HandCard,
  type ServiceStatus,
  type Snapshot
} from './api'
import { DEMO_SNAPSHOT } from './demoData'
import { Navbar } from './components/Navbar'
import { QueryBar } from './components/QueryBar'
import { PlayerCard } from './components/PlayerCard'
import { CardModal } from './components/CardModal'
import { Toast } from './components/Toast'
import './style.css'

const cardArt = import.meta.glob('./assets/cards/UT_HandCard_*.png', {
  eager: true,
  query: '?url',
  import: 'default'
}) as Record<string, string>

const heroArt = import.meta.glob('./assets/heroes/UT_Item_Hero_*.png', {
  eager: true,
  query: '?url',
  import: 'default'
}) as Record<string, string>

const readableError = (error: unknown) =>
  error instanceof Error ? error.message : '连接服务失败，请重试。'

function App() {
  const [watchCode, setWatchCode] = useState('')
  const [service, setService] = useState<ServiceStatus | null>(null)
  const [snapshot, setSnapshot] = useState<Snapshot | null>(null)
  const [busy, setBusy] = useState(false)
  const [ready, setReady] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('输入观战码后查询')
  const [serviceNotice, setServiceNotice] = useState<string | null>(null)
  const [updatedAt, setUpdatedAt] = useState(0)
  const [isDemo, setIsDemo] = useState(false)
  const [toastMsg, setToastMsg] = useState<string | null>(null)

  // Card modal state
  const [inspectCard, setInspectCard] = useState<{
    card: HandCard
    count: number
    artUrl?: string
  } | null>(null)

  const busyRef = useRef(false)
  const toastTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null)

  const showToast = (msg: string) => {
    if (toastTimerRef.current) clearTimeout(toastTimerRef.current)
    setToastMsg(msg)
    toastTimerRef.current = setTimeout(() => {
      setToastMsg(null)
    }, 2400)
  }

  // Poll service status
  useEffect(() => {
    let disposed = false
    let timer: ReturnType<typeof setTimeout>

    async function poll() {
      try {
        const status = await api<ServiceStatus>('/status')
        if (!disposed) {
          setService(status)
          setReady(true)
          setServiceNotice(null)
        }
      } catch (err) {
        if (!disposed) {
          setReady(false)
          if (err instanceof Error) {
            setServiceNotice(err.message)
          }
        }
      }
      if (!disposed) timer = setTimeout(poll, 3000)
    }

    void poll()
    return () => {
      disposed = true
      clearTimeout(timer)
    }
  }, [])

  async function runQuery() {
    const code = watchCode.trim()
    if (busyRef.current || !code) return

    busyRef.current = true
    setBusy(true)
    setError('')
    setIsDemo(false)
    setSnapshot(null)
    setUpdatedAt(0)
    setNotice('正在连接官方观战通道…')

    try {
      const result = await querySnapshot<Snapshot>(code)
      setSnapshot(result)
      setUpdatedAt(Date.now())
      setNotice('查询完成，连接已释放')
      showToast('观战快照同步成功！')
    } catch (failure) {
      setError(readableError(failure))
      setNotice('查询未完成，请检查观战码后重试')
    } finally {
      busyRef.current = false
      setBusy(false)
    }
  }

  const handlePaste = async () => {
    try {
      const text = await navigator.clipboard.readText()
      if (text) {
        setWatchCode(text.trim())
        showToast('已从剪贴板粘贴')
      }
    } catch {
      showToast('无法读取剪贴板')
    }
  }

  const handleCopyText = (text: string, label: string) => {
    navigator.clipboard
      .writeText(text)
      .then(() => showToast(`已复制${label}: ${text}`))
      .catch(() => showToast('复制失败'))
  }

  const handleToggleDemo = () => {
    if (isDemo) {
      setIsDemo(false)
      setSnapshot(null)
      setUpdatedAt(0)
      setNotice('已退出演示模式')
      showToast('已关闭演示模式')
    } else {
      setIsDemo(true)
      setSnapshot(DEMO_SNAPSHOT)
      setUpdatedAt(Date.now())
      setError('')
      setNotice('已载入官方示例四人对局')
      showToast('已开启演示模式')
    }
  }

  const players = [...(snapshot?.players ?? [])].sort((a, b) => a.slot - b.slot).slice(0, 4)
  const roomId = snapshot?.roomId

  return (
    <div className="min-h-screen flex flex-col bg-[var(--bg-page)] text-[var(--text-main)] selection:bg-cyan-500/20 selection:text-cyan-800 dark:selection:text-cyan-200">
      {/* Compact Navbar */}
      <Navbar
        service={service}
        ready={ready}
        isDemo={isDemo}
        onToggleDemo={handleToggleDemo}
        onCopyText={handleCopyText}
      />

      {/* Service Maintenance Notice Banner */}
      {serviceNotice && (
        <div className="mx-auto max-w-7xl w-full px-2.5 pt-3 sm:px-6">
          <div className="p-3 sm:p-4 rounded-xl bg-rose-500/10 border border-rose-500/30 text-rose-300 text-xs sm:text-sm flex items-start gap-3 shadow-sm">
            <span className="text-lg">🚫</span>
            <div className="flex-1">
              <strong className="block font-bold text-rose-400 mb-1">网页端访问受限 / 服务提示:</strong>
              <div className="leading-relaxed" dangerouslySetInnerHTML={{ __html: serviceNotice }} />
            </div>
          </div>
        </div>
      )}

      {/* Main Content Area - Mobile Optimized Spacing */}
      <main className="flex-1 mx-auto max-w-7xl w-full px-2.5 py-3 sm:px-6 sm:py-5 flex flex-col gap-3 sm:gap-4">
        {/* Query & Control Bar */}
        <QueryBar
          watchCode={watchCode}
          busy={busy}
          error={error}
          notice={notice}
          roomId={roomId}
          updatedAt={updatedAt}
          onChangeCode={setWatchCode}
          onQuery={runQuery}
          onPaste={handlePaste}
          onLoadDemo={handleToggleDemo}
          isDemo={isDemo}
        />

        {/* Section Header */}
        <div className="flex items-center justify-between px-1 text-xs">
          <div className="flex items-center gap-2">
            <span className="font-bold text-[var(--text-main)] flex items-center gap-1.5">
              <span className="w-2 h-2 rounded-full bg-cyan-500" />
              <span>全员手牌与战场属性</span>
            </span>
            <span className="text-[11px] px-1.5 py-0.2 rounded bg-[var(--badge-bg)] text-[var(--text-muted)] border border-[var(--border-subtle)] font-mono">
              席位 1~4
            </span>
          </div>

          <div className="flex items-center gap-2 text-[11px] text-[var(--text-muted)]">
            {isDemo && (
              <span className="px-1.5 py-0.2 rounded bg-amber-500/15 text-amber-600 dark:text-amber-400 font-bold border border-amber-500/30">
                演示数据
              </span>
            )}
            <span>
              {snapshot ? `已同步 ${players.length} / 4 位玩家` : '等待输入观战码'}
            </span>
          </div>
        </div>

        {/* 4 Players Dense Responsive Grid */}
        <section
          className="grid items-start gap-2.5 sm:gap-4 grid-cols-1 lg:grid-cols-2"
          aria-label="四位玩家战场快照"
        >
          {Array.from({ length: 4 }, (_, index) => (
            <PlayerCard
              key={index}
              position={index + 1}
              player={players[index]}
              cardArt={cardArt}
              heroArt={heroArt}
              onSelectCard={(card, count, artUrl) => setInspectCard({ card, count, artUrl })}
              onCopyNick={nick => handleCopyText(nick, '昵称')}
            />
          ))}
        </section>

        {/* Compact Footer */}
        <footer className="mt-4 pt-3 border-t border-[var(--border-subtle)] flex flex-wrap items-center justify-between gap-2 text-[11px] text-[var(--text-muted)]">
          <div className="flex items-center gap-1.5 flex-wrap">
            <span>吉星派对官方 PVE 观战</span>
            <span>·</span>
            <span>单次连接即时释放</span>
            <span>·</span>
            <span>无任何凭据持久化</span>
          </div>

          <div className="flex items-center gap-3">
            <button
              onClick={() => handleCopyText('1078464597', 'QQ群号')}
              className="hover:text-cyan-600 dark:hover:text-cyan-400 transition-colors cursor-pointer"
            >
              反馈QQ群: 1078464597
            </button>
            <a
              href="https://github.com/higashitaniyume/AstralParty.Toys"
              target="_blank"
              rel="noopener noreferrer"
              className="hover:text-cyan-600 dark:hover:text-cyan-400 transition-colors"
            >
              AstralParty.Toys
            </a>
          </div>
        </footer>
      </main>

      {/* Card Detail Inspector Modal */}
      <CardModal
        card={inspectCard?.card ?? null}
        count={inspectCard?.count}
        artUrl={inspectCard?.artUrl}
        onClose={() => setInspectCard(null)}
      />

      {/* Toast Feedback */}
      <Toast message={toastMsg} />
    </div>
  )
}

createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <App />
  </React.StrictMode>
)
