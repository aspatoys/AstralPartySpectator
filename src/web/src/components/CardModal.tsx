import React, { useEffect } from 'react'
import type { HandCard } from '../api'

interface CardModalProps {
  card: HandCard | null
  count?: number
  artUrl?: string
  onClose: () => void
}

export function CardModal({ card, count = 1, artUrl, onClose }: CardModalProps) {
  useEffect(() => {
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', handleKeyDown)
    return () => window.removeEventListener('keydown', handleKeyDown)
  }, [onClose])

  if (!card) return null

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center p-3 sm:p-4 bg-[var(--modal-overlay)] backdrop-blur-sm"
      onClick={onClose}
    >
      <div
        className="relative max-w-lg w-full rounded-xl bg-[var(--modal-bg)] border border-[var(--border-main)] p-5 sm:p-6 shadow-xl text-[var(--text-main)] overflow-hidden"
        onClick={e => e.stopPropagation()}
      >
        {/* Close Button */}
        <button
          onClick={onClose}
          className="absolute top-3.5 right-3.5 z-10 w-8 h-8 rounded-lg bg-[var(--badge-bg)] hover:bg-[var(--bg-inner)] border border-[var(--border-main)] flex items-center justify-center text-[var(--text-muted)] hover:text-[var(--text-main)] transition-colors cursor-pointer"
          aria-label="关闭卡牌详情"
        >
          ✕
        </button>

        <div className="flex flex-col sm:flex-row gap-5 items-center sm:items-start">
          {/* Card Artwork */}
          <div className="relative w-40 h-40 sm:w-44 sm:h-44 flex-shrink-0 rounded-lg overflow-hidden border border-[var(--border-main)] bg-slate-900 shadow">
            {artUrl ? (
              <img
                src={artUrl}
                alt={card.name || `卡牌 ${card.cardId}`}
                className="w-full h-full object-cover"
              />
            ) : card.iconUrl ? (
              <img
                src={card.iconUrl}
                alt={card.name || `卡牌 ${card.cardId}`}
                className="w-full h-full object-cover"
              />
            ) : (
              <div className="w-full h-full flex flex-col items-center justify-center text-cyan-500 font-semibold p-4 text-center">
                <span className="text-3xl mb-1">✦</span>
                <span>卡牌 #{card.cardId}</span>
              </div>
            )}

            {/* Bold solid multiplier badge */}
            {count > 1 && (
              <div
                className="absolute top-2 right-2 px-2.5 py-0.5 rounded-md bg-[#f59e0b] text-black font-black text-sm tracking-tight shadow border border-amber-300 select-none"
                style={{ fontWeight: 900 }}
              >
                ×{count}
              </div>
            )}

            {card.battleCost != null && (
              <div className="absolute top-2 left-2 px-2 py-0.5 rounded-md bg-[#0284c7] text-white font-bold text-xs shadow border border-cyan-400">
                ⚡ 消耗 {card.battleCost}
              </div>
            )}
          </div>

          {/* Card Info */}
          <div className="flex-1 min-w-0 flex flex-col gap-2.5 text-left">
            <div>
              <div className="flex items-center gap-1.5 flex-wrap mb-1">
                <span className="text-xs px-2 py-0.5 rounded bg-[var(--badge-bg)] text-[var(--text-sub)] border border-[var(--border-main)] font-mono">
                  ID: {card.cardId}
                </span>
                {card.cardUid != null && (
                  <span className="text-xs px-2 py-0.5 rounded bg-[var(--badge-bg)] text-[var(--text-muted)] border border-[var(--border-main)] font-mono">
                    UID: {card.cardUid}
                  </span>
                )}
                {card.isTemp && (
                  <span className="text-xs px-2 py-0.5 rounded bg-amber-500 text-black font-bold">
                    临时卡
                  </span>
                )}
                {(card.purifyNum ?? 0) > 0 && (
                  <span className="text-xs px-2 py-0.5 rounded bg-emerald-600 text-white font-bold">
                    净化 +{card.purifyNum}
                  </span>
                )}
              </div>
              <h3 className="text-xl sm:text-2xl font-bold tracking-tight text-[var(--text-main)]">
                {card.name || `卡牌 #${card.cardId}`}
              </h3>
            </div>

            {/* Battle / Base Cost */}
            <div className="flex items-center gap-3 text-xs text-[var(--text-sub)] py-1.5 px-3 rounded-lg bg-[var(--bg-inner)] border border-[var(--border-main)]">
              <span>
                战斗消耗:{' '}
                <strong className="text-cyan-600 dark:text-cyan-400 font-mono text-sm">
                  {card.battleCost ?? '—'}
                </strong>
              </span>
              <span className="opacity-40">|</span>
              <span>
                基础消耗:{' '}
                <strong className="font-mono text-sm text-[var(--text-main)]">
                  {card.baseCost ?? '—'}
                </strong>
              </span>
            </div>

            {/* Description */}
            <div className="p-3 rounded-lg bg-[var(--bg-inner)] border border-[var(--border-main)] text-sm leading-relaxed text-[var(--text-sub)]">
              <p className="font-semibold text-xs text-[var(--text-muted)] mb-1 flex items-center gap-1">
                <span>◆</span> 卡牌效果说明
              </p>
              <p className="whitespace-pre-line text-[var(--text-main)] text-xs sm:text-sm">
                {card.description ? card.description : '该卡牌暂无额外文本描述。'}
              </p>
            </div>
          </div>
        </div>
      </div>
    </div>
  )
}
