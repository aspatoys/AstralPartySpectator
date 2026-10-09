import React from 'react'
import type { HandCard, Player } from '../api'
import { getHeroInfo } from '../heroes'
import { HandCardItem } from './HandCardItem'
import goldCoinImg from '../assets/UT_Item_Currency_1.png'
import cardBackImg from '../assets/cards/UT_CardBack_75001.png'

interface PlayerCardProps {
  player?: Player
  position: number
  cardArt: Record<string, string>
  heroArt: Record<string, string>
  onSelectCard: (card: HandCard, count: number, artUrl?: string) => void
  onCopyNick?: (nick: string) => void
}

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

export function PlayerCard({
  player,
  position,
  cardArt,
  heroArt,
  onSelectCard,
  onCopyNick
}: PlayerCardProps) {
  const slotIdx = ((position - 1) % 4) + 1
  const slotBorderClass = `slot-border-${slotIdx}`
  const slotBadgeClass = `slot-badge-${slotIdx}`

  const handKnown = player?.handKnown === true
  const heroInfo = getHeroInfo(player?.heroId)
  const heroAvatarKey = player?.heroId ? `./assets/heroes/UT_Item_Hero_${player.heroId}.png` : ''
  const avatarUrl = heroArt[heroAvatarKey]

  const hp = player?.hp ?? 0
  const maxHp = player?.maxHp ?? 10
  const hpPercent = maxHp > 0 ? Math.min(100, Math.max(0, (hp / maxHp) * 100)) : 0

  // Solid HP Bar Color
  const hpBgColor =
    hpPercent > 50 ? '#10b981' : hpPercent > 25 ? '#f59e0b' : '#ef4444'

  // If slot is waiting (no player queried)
  if (!player) {
    return (
      <article className="solid-panel rounded-xl p-3 sm:p-4 flex items-center justify-between gap-3 text-left opacity-70">
        <div className="flex items-center gap-2.5">
          <div
            className={`w-9 h-9 sm:w-11 sm:h-11 rounded-lg flex items-center justify-center font-mono font-black text-sm border ${slotBadgeClass}`}
          >
            P{position}
          </div>
          <div>
            <h3 className="text-xs sm:text-sm font-bold text-[var(--text-main)]">
              席位 {position} · 待命中
            </h3>
            <p className="text-[11px] text-[var(--text-muted)] mt-0.5">
              输入有效观战码查询后同步显示
            </p>
          </div>
        </div>
        <span className="text-xs px-2 py-0.5 rounded bg-[var(--badge-bg)] text-[var(--text-muted)] border border-[var(--border-subtle)]">
          待命
        </span>
      </article>
    )
  }

  const grouped = groupCards(player.cards ?? [])

  return (
    <article
      className={`solid-panel rounded-xl border-l-4 ${slotBorderClass} p-3 sm:p-4.5 transition-all flex flex-col gap-2.5 shadow-sm`}
      aria-label={`第 ${position} 席位: ${player.nick}`}
    >
      {/* Compact Header: Avatar + Identity + Status */}
      <div className="flex items-center justify-between gap-2.5">
        <div className="flex items-center gap-2.5 min-w-0 flex-1">
          {/* Avatar with slot badge */}
          <div className="relative flex-shrink-0">
            <div className="w-10 h-10 sm:w-12 sm:h-12 rounded-lg overflow-hidden bg-slate-800 border border-[var(--border-main)] shadow-sm">
              {avatarUrl ? (
                <img
                  src={avatarUrl}
                  alt={player.heroName || '头像'}
                  className="w-full h-full object-cover"
                />
              ) : (
                <div className="w-full h-full flex items-center justify-center text-slate-300 font-bold text-sm">
                  P{position}
                </div>
              )}
            </div>
            <span
              className={`absolute -bottom-1 -right-1 px-1.5 py-0.2 rounded text-[9px] font-mono font-black border shadow-sm ${slotBadgeClass}`}
            >
              P{player.slot ?? position}
            </span>
          </div>

          {/* Names and role */}
          <div className="min-w-0 flex-1">
            <div className="flex items-center gap-1.5">
              <h2
                className="text-sm sm:text-base font-bold text-[var(--text-main)] truncate cursor-pointer hover:underline"
                title={`点击复制: ${player.nick}`}
                onClick={() => onCopyNick?.(player.nick)}
              >
                {player.nick || `玩家 ${player.playerId}`}
              </h2>
              <button
                onClick={() => onCopyNick?.(player.nick)}
                className="text-[11px] text-[var(--text-muted)] hover:text-[var(--text-main)] p-0.5"
                title="复制昵称"
              >
                📋
              </button>
            </div>

            <div className="flex items-center gap-1.5 text-[11px] text-[var(--text-sub)] truncate">
              <span className="font-semibold text-cyan-600 dark:text-cyan-400 truncate">
                {heroInfo
                  ? `[${heroInfo.title}] ${heroInfo.name}`
                  : player.heroName || `角色 #${player.heroId ?? '?'}`}
              </span>
              <span className="opacity-40">·</span>
              <span className="font-mono text-[10px] text-[var(--text-muted)]">
                {player.playerId}
              </span>
            </div>
          </div>
        </div>

        {/* Sync Status Badge */}
        <div className="flex-shrink-0">
          {handKnown ? (
            <div className="flex items-center gap-1 px-2 py-0.5 rounded bg-emerald-500/15 text-emerald-600 dark:text-emerald-400 border border-emerald-500/30 text-[11px] font-semibold">
              <span className="w-1.5 h-1.5 rounded-full bg-emerald-500" />
              <span>同步</span>
            </div>
          ) : (
            <div className="flex items-center gap-1 px-2 py-0.5 rounded bg-[var(--badge-bg)] text-[var(--text-muted)] border border-[var(--border-subtle)] text-[11px] font-semibold">
              <span>🔒 遮蔽</span>
            </div>
          )}
        </div>
      </div>

      {/* Ultra-Dense Attributes Row (HP, Gold, ATK, DEF in 1 row) */}
      <div className="grid grid-cols-4 gap-1.5 text-center">
        {/* HP */}
        <div className="solid-inner rounded-lg p-1 sm:p-1.5 flex flex-col justify-between">
          <div className="flex items-center justify-between text-[10px] sm:text-[11px] text-[var(--text-muted)] px-0.5">
            <span>❤️血量</span>
            <span className="font-mono font-bold text-[var(--text-main)]">
              {player.hp != null ? `${player.hp}/${maxHp}` : '—'}
            </span>
          </div>
          <div className="w-full h-1.5 rounded-full bg-slate-700/30 overflow-hidden mt-1">
            <div
              className="h-full rounded-full transition-all duration-300"
              style={{ width: `${hpPercent}%`, backgroundColor: hpBgColor }}
            />
          </div>
        </div>

        {/* Gold */}
        <div className="solid-inner rounded-lg p-1 sm:p-1.5 flex items-center justify-between px-1.5">
          <div className="flex items-center gap-1">
            <img src={goldCoinImg} alt="星币" className="w-4 h-4 object-contain" />
            <span className="text-[10px] sm:text-[11px] text-[var(--text-muted)] hidden xs:inline">
              星币
            </span>
          </div>
          <span className="font-mono font-extrabold text-amber-500 text-xs sm:text-sm">
            {player.gold ?? '—'}
          </span>
        </div>

        {/* Attack */}
        <div className="solid-inner rounded-lg p-1 sm:p-1.5 flex items-center justify-between px-1.5">
          <span className="text-[10px] sm:text-[11px] text-[var(--text-muted)]">⚔️攻</span>
          <span className="font-mono font-extrabold text-orange-500 text-xs sm:text-sm">
            {player.attack ?? '—'}
          </span>
        </div>

        {/* Defense */}
        <div className="solid-inner rounded-lg p-1 sm:p-1.5 flex items-center justify-between px-1.5">
          <span className="text-[10px] sm:text-[11px] text-[var(--text-muted)]">🛡️防</span>
          <span className="font-mono font-extrabold text-cyan-600 dark:text-cyan-400 text-xs sm:text-sm">
            {player.defense ?? '—'}
          </span>
        </div>
      </div>

      {/* Hand Cards Area */}
      <div className="flex flex-col gap-1.5">
        <div className="flex items-center justify-between text-[11px] text-[var(--text-muted)] px-0.5">
          <div className="flex items-center gap-1.5">
            <span className="font-bold text-[var(--text-main)]">手牌</span>
            <span className="px-1.5 py-0.2 rounded bg-[var(--badge-bg)] text-[10px] font-mono font-bold">
              {player.handCount != null ? `${player.handCount}张` : '未知'}
            </span>
          </div>
          {handKnown && grouped.length > 0 && (
            <span className="text-[10px] text-[var(--text-muted)]">点击查看卡牌</span>
          )}
        </div>

        {/* Hand Cards Render */}
        {!handKnown ? (
          /* Obscured hand: compact card backs strip */
          <div className="solid-inner rounded-lg p-2 flex items-center justify-between gap-2">
            <div className="flex items-center -space-x-2 flex-shrink-0">
              {Array.from({ length: Math.min(5, Math.max(3, player.handCount ?? 3)) }).map(
                (_, i) => (
                  <div
                    key={i}
                    className="w-7 h-10 sm:w-8 sm:h-11 rounded overflow-hidden border border-slate-600 shadow-sm"
                    style={{ zIndex: i }}
                  >
                    <img src={cardBackImg} alt="卡背" className="w-full h-full object-cover" />
                  </div>
                )
              )}
            </div>
            <div className="text-right text-[11px] text-[var(--text-muted)] flex-1 min-w-0">
              <span className="font-semibold text-[var(--text-sub)]">手牌未公开</span>
              <p className="text-[10px] opacity-75 truncate">
                已安全遮蔽 ({player.handCount ?? '若干'} 张)
              </p>
            </div>
          </div>
        ) : player.cards.length === 0 ? (
          <div className="solid-inner rounded-lg p-2.5 text-center text-xs text-[var(--text-muted)]">
            {player.handCount === 0 ? '当前无手牌' : '等待手牌明细…'}
          </div>
        ) : (
          /* Compact Grid of Cards (5 cols on mobile, 5-6 on tablet/desktop) */
          <ul className="grid grid-cols-5 sm:grid-cols-5 md:grid-cols-6 gap-1.5">
            {grouped.map(({ card, count }) => {
              const cardIdStr = String(card.cardId)
              const fallbackId = cardIdStr === '21012' ? '20001' : cardIdStr
              const art =
                cardArt[`./assets/cards/UT_HandCard_${cardIdStr}.png`] ||
                cardArt[`./assets/cards/UT_HandCard_${fallbackId}.png`]
              return (
                <HandCardItem
                  key={String(card.cardId)}
                  card={card}
                  count={count}
                  artUrl={art}
                  onSelect={onSelectCard}
                />
              )
            })}
          </ul>
        )}
      </div>
    </article>
  )
}
