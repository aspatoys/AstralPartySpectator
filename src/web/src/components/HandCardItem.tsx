import React from 'react'
import type { HandCard } from '../api'

interface HandCardItemProps {
  card: HandCard
  count: number
  artUrl?: string
  onSelect: (card: HandCard, count: number, artUrl?: string) => void
}

export function HandCardItem({ card, count, artUrl, onSelect }: HandCardItemProps) {
  const cardName = card.name || `卡牌 #${card.cardId}`
  const cost = card.battleCost != null ? card.battleCost : card.baseCost

  return (
    <li
      onClick={() => onSelect(card, count, artUrl)}
      className="hand-card-item group cursor-pointer relative rounded-lg overflow-hidden border border-[var(--border-main)] hover:border-cyan-500 bg-[var(--bg-inner)] select-none shadow-sm"
      title={`${cardName} - 点击查看详情`}
    >
      {/* Aspect Ratio container: Exactly 3:4 */}
      <div className="relative aspect-[3/4] w-full overflow-hidden bg-slate-900 flex flex-col justify-between">
        {/* Card Artwork */}
        {artUrl ? (
          <img
            src={artUrl}
            alt={cardName}
            loading="lazy"
            className="absolute inset-0 w-full h-full object-cover transition-transform duration-200 group-hover:scale-105"
          />
        ) : card.iconUrl ? (
          <img
            src={card.iconUrl}
            alt={cardName}
            loading="lazy"
            onError={e => {
              e.currentTarget.style.display = 'none'
            }}
            className="absolute inset-0 w-full h-full object-cover"
          />
        ) : (
          <div className="absolute inset-0 flex flex-col items-center justify-center p-1 text-center text-cyan-400 bg-slate-800">
            <span className="text-xl mb-0.5">✦</span>
            <span className="text-[10px] font-mono font-bold">#{card.cardId}</span>
          </div>
        )}

        {/* Top Badges: Energy & Multiplier */}
        <div className="relative z-10 flex items-center justify-between p-1 pointer-events-none">
          {/* Energy / Battle Cost Badge */}
          {cost != null ? (
            <div className="flex items-center justify-center w-4.5 h-4.5 sm:w-5 sm:h-5 rounded-md bg-[#0284c7] text-white font-mono font-black text-[10px] sm:text-[11px] shadow border border-cyan-400/50">
              {cost}
            </div>
          ) : (
            <div />
          )}

          {/* Multiplier / Quantity Badge - Solid Bold Gold */}
          {count > 1 && (
            <div
              className="flex items-center justify-center min-w-[20px] sm:min-w-[24px] h-4.5 sm:h-5.5 px-1 sm:px-1.5 rounded-md bg-[#f59e0b] text-black font-black text-[11px] sm:text-xs shadow border border-amber-300 scale-105"
              style={{ fontWeight: 900 }}
            >
              ×{count}
            </div>
          )}
        </div>

        {/* Bottom Card Plate - Solid semi-transparent dark plate */}
        <div className="relative z-10 px-1 py-1 bg-slate-950/85 pointer-events-none border-t border-white/10">
          {/* Tags */}
          {(card.isTemp || (card.purifyNum ?? 0) > 0) && (
            <div className="flex gap-0.5 mb-0.5 flex-wrap">
              {card.isTemp && (
                <span className="px-1 py-0.2 rounded text-[8px] sm:text-[9px] bg-amber-500 text-black font-bold leading-none">
                  临
                </span>
              )}
              {(card.purifyNum ?? 0) > 0 && (
                <span className="px-1 py-0.2 rounded text-[8px] sm:text-[9px] bg-emerald-600 text-white font-bold leading-none">
                  净+{card.purifyNum}
                </span>
              )}
            </div>
          )}
          <p className="text-[10px] sm:text-[11px] font-bold text-white truncate leading-tight">
            {cardName}
          </p>
        </div>
      </div>
    </li>
  )
}
