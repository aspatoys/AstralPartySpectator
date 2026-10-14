import React, { useState, useEffect } from 'react'

interface QueryBarProps {
  watchCode: string
  busy: boolean
  error: string
  notice: string
  roomId?: string | number
  updatedAt: number
  onChangeCode: (code: string) => void
  onQuery: () => void
  onPaste: () => void
  onLoadDemo?: () => void
  isDemo?: boolean
}

const STORAGE_KEY = 'astral_spectator_recent_codes'

export function QueryBar({
  watchCode,
  busy,
  error,
  notice,
  roomId,
  updatedAt,
  onChangeCode,
  onQuery,
  onPaste,
  onLoadDemo,
  isDemo
}: QueryBarProps) {
  const [recents, setRecents] = useState<string[]>([])

  useEffect(() => {
    try {
      const saved = localStorage.getItem(STORAGE_KEY)
      if (saved) setRecents(JSON.parse(saved))
    } catch {
      // ignore
    }
  }, [])

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault()
    if (!watchCode.trim() || busy) return
    const code = watchCode.trim()
    const next = [code, ...recents.filter(c => c !== code)].slice(0, 5)
    setRecents(next)
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(next))
    } catch {
      // ignore
    }
    onQuery()
  }

  return (
    <section className="solid-panel rounded-xl p-3 sm:p-5 shadow-sm">
      <form onSubmit={handleSubmit} className="flex flex-col gap-2.5">
        <div className="flex flex-col sm:flex-row items-stretch sm:items-center gap-2">
          {/* Input Field */}
          <div className="relative flex-1">
            <div className="absolute inset-y-0 left-0 pl-3 flex items-center pointer-events-none text-[var(--text-muted)]">
              <span className="text-sm">🔍</span>
            </div>

            <input
              id="watch-code"
              type="text"
              autoComplete="off"
              value={watchCode}
              onChange={e => onChangeCode(e.target.value)}
              placeholder="输入房间官方观战码"
              disabled={busy}
              maxLength={128}
              className="w-full pl-8.5 pr-20 py-2 sm:py-2.5 rounded-lg bg-[var(--input-bg)] border border-[var(--input-border)] text-[var(--text-main)] placeholder-[var(--text-muted)] text-xs sm:text-sm outline-none focus:border-cyan-500 transition-colors"
            />

            {/* In-input quick buttons */}
            <div className="absolute inset-y-0 right-0 pr-1.5 flex items-center gap-1">
              {watchCode && !busy && (
                <button
                  type="button"
                  onClick={() => onChangeCode('')}
                  className="px-1.5 py-0.5 text-xs text-[var(--text-muted)] hover:text-[var(--text-main)] rounded cursor-pointer"
                  title="清空"
                >
                  ✕
                </button>
              )}
              <button
                type="button"
                onClick={onPaste}
                disabled={busy}
                className="px-2 py-0.5 text-[11px] font-semibold rounded bg-[var(--badge-bg)] text-[var(--text-sub)] border border-[var(--border-subtle)] hover:text-cyan-600 transition-colors cursor-pointer"
                title="粘贴观战码"
              >
                粘贴
              </button>
            </div>
          </div>

          {/* Action button */}
          <div className="flex items-center gap-2">
            <button
              type="submit"
              disabled={busy || !watchCode.trim()}
              className="solid-btn-primary flex-1 sm:flex-initial px-5 py-2 sm:py-2.5 rounded-lg font-bold text-xs sm:text-sm flex items-center justify-center gap-1.5 cursor-pointer disabled:opacity-50 disabled:cursor-not-allowed select-none shadow-sm"
            >
              {busy ? (
                <>
                  <svg
                    className="animate-spin h-3.5 w-3.5 text-white"
                    fill="none"
                    viewBox="0 0 24 24"
                  >
                    <circle
                      className="opacity-25"
                      cx="12"
                      cy="12"
                      r="10"
                      stroke="currentColor"
                      strokeWidth="4"
                    />
                    <path
                      className="opacity-75"
                      fill="currentColor"
                      d="M4 12a8 8 0 018-8V0C5.373 0 0 5.373 0 12h4zm2 5.291A7.962 7.962 0 014 12H0c0 3.042 1.135 5.824 3 7.938l3-2.647z"
                    />
                  </svg>
                  <span>查询中…</span>
                </>
              ) : error ? (
                <span>重试查询</span>
              ) : (
                <span>查询观战</span>
              )}
            </button>

            {/* Optional Demo Button if snapshot is empty */}
            {onLoadDemo && !isDemo && (
              <button
                type="button"
                onClick={onLoadDemo}
                className="solid-btn-subtle px-2.5 py-2 sm:py-2.5 rounded-lg text-xs font-semibold cursor-pointer whitespace-nowrap"
                title="没有观战码时，可点击快速体验"
              >
                示例对局
              </button>
            )}
          </div>
        </div>

        {/* History Pills */}
        {recents.length > 0 && (
          <div className="flex items-center gap-1.5 flex-wrap text-xs text-[var(--text-muted)]">
            <span className="text-[10px]">历史:</span>
            {recents.map(code => (
              <button
                key={code}
                type="button"
                onClick={() => onChangeCode(code)}
                className="px-2 py-0.5 rounded bg-[var(--badge-bg)] text-[var(--text-sub)] hover:text-cyan-600 border border-[var(--border-subtle)] text-[10px] font-mono transition-colors cursor-pointer max-w-[130px] truncate"
                title={code}
              >
                {code}
              </button>
            ))}
          </div>
        )}

        {/* Room status & footer ticker */}
        <div className="pt-2 border-t border-[var(--border-subtle)] flex flex-wrap items-center justify-between gap-2 text-[11px] text-[var(--text-muted)]">
          <div className="flex items-center gap-2 flex-wrap">
            <span>
              房间:{' '}
              <strong className="text-[var(--text-main)] font-mono">
                {roomId != null && String(roomId) !== '0' ? String(roomId) : '未查询'}
              </strong>
            </span>
            {updatedAt > 0 && (
              <>
                <span className="opacity-40">|</span>
                <span>
                  更新于{' '}
                  <strong className="font-mono text-[var(--text-sub)]">
                    {new Date(updatedAt).toLocaleTimeString('zh-CN', { hour12: false })}
                  </strong>
                </span>
              </>
            )}
            <span className="opacity-40">|</span>
            <span>{notice}</span>
          </div>
        </div>
      </form>

      {/* Error alert */}
      {error && (
        <div className="mt-2.5 p-2.5 rounded-lg bg-rose-500/10 border border-rose-500/30 text-rose-600 dark:text-rose-400 text-xs flex items-start gap-2">
          <span>⚠️</span>
          <div className="flex-1">
            <strong>查询失败: </strong>
            <span dangerouslySetInnerHTML={{ __html: error }} />
          </div>
        </div>
      )}
    </section>
  )
}
