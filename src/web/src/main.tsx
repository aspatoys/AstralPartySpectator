import React, { useEffect, useRef, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { api, querySnapshot, ApiError, type HandCard, type Player, type ServiceStatus, type Snapshot } from './api'
import logo from './assets/UT_Item_PlayerPhoto_70902.png'
import './style.css'

const cardArt = import.meta.glob('./assets/cards/UT_HandCard_*.png', { eager: true, query: '?url', import: 'default' }) as Record<string, string>

function groupCards(cards: HandCard[]) {
  const groups = new Map<string, { card: HandCard; count: number }>()
  for (const card of cards) {
    const id = String(card.cardId)
    const group = groups.get(id)
    if (group) group.count++
    else groups.set(id, { card, count: 1 })
  }
  return [...groups.values()]
}

const readableError = (error: unknown) => error instanceof Error ? error.message : '连接失败，请重试。'

function PlayerPanel({ player, position }: { player?: Player; position: number }) {
  const handKnown = player?.handKnown === true
  const stats = [
    ['生命', player?.hp != null ? `${player.hp}${player.maxHp != null ? ` / ${player.maxHp}` : ''}` : '—'],
    ['星币', player?.gold ?? '—'], ['攻击', player?.attack ?? '—'], ['防御', player?.defense ?? '—'],
  ]
  return <article className="player-panel" aria-label={`第 ${position} 位玩家`}>
    <div className="flex items-start gap-4">
      <div className="seat-badge" aria-hidden="true">{String(position).padStart(2, '0')}</div>
      <div className="min-w-0 flex-1">
        <p className="eyebrow">玩家席位 {player?.slot ?? position}</p>
        <h2 className="mt-1 truncate text-xl font-bold" title={player?.nick}>{player?.nick || (player ? `玩家 ${player.playerId}` : '等待玩家')}</h2>
        <p className="mt-1 text-sm text-muted">{player ? `${player.heroName || (player.heroId != null ? `角色 #${player.heroId}` : '角色信息未提供')} · 玩家 ${player.playerId}` : '查询后显示角色与公开属性'}</p>
      </div>
      <span className={`tag ${handKnown ? 'tag-teal' : ''}`}>{player ? handKnown ? '手牌已同步' : '手牌不可见' : '等待查询'}</span>
    </div>
    <dl className="mt-6 grid grid-cols-4 gap-2 rounded-xl bg-paper px-3 py-4">
      {stats.map(([label, value]) => <div key={label} className="text-center"><dt className="text-xs text-muted">{label}</dt><dd className="mt-1 text-lg font-semibold tabular-nums">{value}</dd></div>)}
    </dl>
    <div className="mb-3 mt-6 flex items-center justify-between"><h3 className="text-sm font-semibold">手牌</h3><span className="text-xs text-muted">{player?.handCount != null ? `${player.handCount} 张` : '数量未知'}</span></div>
    {!handKnown ? <div className="empty-hand"><span aria-hidden="true" className="empty-symbol">◇</span><p>{player ? '服务器未提供这位玩家的手牌' : '尚未收到玩家数据'}</p><p className="mt-1 text-xs">{player ? '手牌被遮蔽或暂时不可用' : '不会用示例卡牌填充'}</p></div>
      : player.cards.length === 0 ? <div className="empty-hand"><p>{player.handCount === 0 ? '当前没有手牌' : '等待手牌明细'}</p></div>
      : <ul className="grid gap-3 grid-cols-2 sm:grid-cols-3">{groupCards(player.cards).map(({ card, count }) => {
        const art = cardArt[`./assets/cards/UT_HandCard_${card.cardId}.png`]
        return <li key={String(card.cardId)} className="hand-card" aria-label={`${card.name || `卡牌 ${card.cardId}`}，${count} 张`}>
          <div className="card-face">
            {art ? <img className="card-art" src={art} alt="" loading="lazy" />
              : card.iconUrl ? <img className="card-art" src={card.iconUrl} alt="" loading="lazy" onError={event => { event.currentTarget.style.display = 'none' }} />
              : <span className="card-art-missing" aria-hidden="true">卡牌 #{card.cardId}</span>}
            {count > 1 && <span className="card-count" aria-label={`${count} 张`}>×{count}</span>}
            <div className="card-face-label"><strong>{card.name || `卡牌 #${card.cardId}`}</strong></div>
          </div>
          <div className="card-details">
            <p className="text-xs text-muted">ID {card.cardId}{card.battleCost != null ? ` · 战斗消耗 ${card.battleCost}` : ''}</p>
            {card.description && <p className="mt-2 whitespace-pre-line text-xs leading-relaxed text-muted">{card.description}</p>}
            {(card.isTemp || (card.purifyNum ?? 0) > 0) && <div className="mt-2 flex flex-wrap gap-2 text-xs text-teal">{card.isTemp && <span>临时卡</span>}{(card.purifyNum ?? 0) > 0 && <span>净化 {card.purifyNum}</span>}</div>}
          </div>
        </li>
      })}</ul>}
  </article>
}

function App() {
  const [watchCode, setWatchCode] = useState('')
  const [service, setService] = useState<ServiceStatus | null>(null)
  const [snapshot, setSnapshot] = useState<Snapshot | null>(null)
  const [busy, setBusy] = useState(false)
  const [ready, setReady] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('输入观战码后查询。')
  const [updatedAt, setUpdatedAt] = useState(0)
  const busyRef = useRef(false)

  useEffect(() => {
    let disposed = false
    let timer: ReturnType<typeof setTimeout>
    async function poll() {
      try { const status = await api<ServiceStatus>('/status'); if (!disposed) { setService(status); setReady(true) } }
      catch { if (!disposed) setReady(false) }
      if (!disposed) timer = setTimeout(poll, 3000)
    }
    void poll()
    return () => { disposed = true; clearTimeout(timer) }
  }, [])

  async function runQuery() {
    const code = watchCode.trim()
    if (busyRef.current || !code) return
    busyRef.current = true; setBusy(true); setError('')
    // A new room must never retain the previous room's handcards.
    setSnapshot(null); setUpdatedAt(0)
    setNotice('正在查询观战码，连接完成后会自动关闭…')
    try {
      const result = await querySnapshot<Snapshot>(code)
      setSnapshot(result); setUpdatedAt(Date.now())
      setNotice('查询完成；服务器连接已关闭')
    } catch (failure) {
      setError(readableError(failure)); setNotice('查询未完成，请检查观战码后重试')
    } finally { busyRef.current = false; setBusy(false) }
  }

  const players = [...(snapshot?.players ?? [])].sort((a, b) => a.slot - b.slot).slice(0, 4)
  const roomId = snapshot?.roomId
  return <main className="mx-auto max-w-7xl px-5 py-8 sm:px-8 sm:py-12">
    <header className="mb-9 flex flex-wrap items-start justify-between gap-5">
      <div className="flex items-center gap-4"><img className="site-logo" src={logo} alt="" /><div><p className="eyebrow mb-3 text-teal">ASTRAL PARTY / LIVE SPECTATOR</p><h1 className="text-3xl font-bold tracking-tight sm:text-4xl">吉星派对 <span className="text-teal">·</span> 观战台</h1><p className="mt-3 text-sm text-muted">输入观战码，直接查询四人手牌与公开属性。</p></div></div>
      <div className="flex flex-col gap-3 sm:items-end">
        <nav aria-label="联系与项目链接" className="flex flex-wrap items-center gap-x-4 gap-y-2 text-sm">
          <span className="text-muted">反馈QQ群：<span className="font-semibold text-teal">1078464597</span></span>
          <a className="font-semibold text-teal underline-offset-4 hover:underline focus-visible:underline" href="https://github.com/higashitaniyume/AstralParty.Toys" target="_blank" rel="noopener noreferrer" aria-label="AstralParty.Toys工具 GitHub 仓库（新窗口打开）">AstralParty.Toys工具</a>
        </nav>
        <div className="flex items-center gap-2 text-xs text-muted"><span className="status-dot" />官方 PVE 观战</div>
      </div>
    </header>
    <section className="control-panel" aria-label="查询观战房间">
      <form className="flex flex-wrap items-end gap-3" onSubmit={event => { event.preventDefault(); void runQuery() }}>
        <div className="min-w-48 flex-1"><label className="mb-2 block text-sm font-semibold" htmlFor="watch-code">官方观战码</label><input id="watch-code" name="watchCode" autoComplete="off" placeholder="输入房间的观战码" value={watchCode} onChange={event => setWatchCode(event.target.value)} maxLength={128} disabled={busy} aria-describedby="watch-help" /></div>
        <button className="button-primary" disabled={busy || !watchCode.trim()} type="submit">{busy ? '查询中…' : error ? '重试查询' : '查询'}</button>
      </form>
      <p id="watch-help" className="mt-3 text-xs text-muted">每次查询创建临时官方观战连接，获取四名玩家数据后自动退出并关闭连接；结果只返回给本次请求。</p>
      <div className="mt-5 flex flex-wrap items-center gap-x-6 gap-y-2 border-t border-line pt-4 text-xs">
        <span className="flex items-center gap-2"><span className={`status-dot ${ready ? 'is-online' : ''}`} />本地服务{ready ? '已连接' : '连接中'}</span>
        <span>登录：{service?.authenticated ? '已认证' : service ? '未认证' : '检查中'}</span>
        <span>房间：{roomId != null && String(roomId) !== '0' ? String(roomId) : '未查询'}</span>
        {updatedAt > 0 && snapshot && <span className="text-muted">更新于 {new Date(updatedAt).toLocaleTimeString('zh-CN', { hour12: false })}</span>}
      </div>
      {error && <p role="alert" className="error-message mt-4">{error}</p>}
    </section>
    <div className="mb-5 mt-8 flex flex-wrap items-center justify-between gap-3"><h2 className="text-sm font-semibold">全员手牌 <span className="ml-2 text-xs font-normal text-muted">按席位排列</span></h2><p role="status" aria-live="polite" className="text-xs text-muted">{notice}</p></div>
    <section className="grid items-start gap-5 lg:grid-cols-2" aria-label="四位玩家">
      {Array.from({ length: 4 }, (_, index) => <PlayerPanel key={index} player={players[index]} position={index + 1} />)}
    </section>
    <footer className="mt-7 flex flex-wrap justify-between gap-2 text-xs leading-relaxed text-muted"><p>只展示官方观战服务实际提供的数据。缺失卡牌名称时显示真实 ID。</p><p>每次查询都是独立请求，不保留上一次结果。</p></footer>
  </main>
}

createRoot(document.getElementById('root')!).render(<React.StrictMode><App /></React.StrictMode>)
