import React from 'react'
import logo from '../assets/UT_Item_PlayerPhoto_70902.png'
import type { ServiceStatus } from '../api'

interface NavbarProps {
  service: ServiceStatus | null
  ready: boolean
  isDemo: boolean
  onToggleDemo: () => void
  onCopyText: (text: string, label: string) => void
}

export function Navbar({ service, ready, isDemo, onToggleDemo, onCopyText }: NavbarProps) {
  const isAuth = service?.authenticated === true

  return (
    <header className="relative z-20 border-b border-[var(--border-main)] bg-[var(--bg-card)] px-3 py-2 sm:px-6 sm:py-2.5">
      <div className="mx-auto max-w-7xl flex items-center justify-between gap-2.5">
        {/* Brand & Logo */}
        <div className="flex items-center gap-2 sm:gap-3">
          <div className="w-8 h-8 sm:w-9 sm:h-9 rounded-lg bg-[var(--bg-inner)] border border-[var(--border-main)] p-0.5 flex items-center justify-center flex-shrink-0">
            <img src={logo} alt="吉星派对" className="w-full h-full object-contain" />
          </div>
          <div>
            <div className="flex items-center gap-1.5 leading-none">
              <h1 className="text-sm sm:text-base font-extrabold text-[var(--text-main)]">
                吉星派对 <span className="text-cyan-600 dark:text-cyan-400">·</span> 观战台
              </h1>
              <span className="hidden sm:inline-block px-1.5 py-0.2 rounded text-[10px] bg-[var(--badge-bg)] text-[var(--text-muted)] border border-[var(--border-subtle)] font-mono">
                PVE
              </span>
            </div>
            <p className="hidden sm:block text-[11px] text-[var(--text-muted)] mt-0.5">
              官方实时观战 · 四人手牌与公开属性监控
            </p>
          </div>
        </div>

        {/* Status Indicators & Links */}
        <div className="flex items-center gap-2 text-xs">
          {/* Demo Mode Button (Only if user explicitly wants to preview, else hidden/inactive) */}
          {isDemo && (
            <button
              onClick={onToggleDemo}
              className="px-2 py-1 rounded-md text-[11px] font-bold bg-amber-500 text-black border border-amber-600 transition-colors cursor-pointer"
              title="点击退出演示模式"
            >
              ★ 演示中 (点击关闭)
            </button>
          )}

          {/* Local Service Status */}
          <div
            className={`flex items-center gap-1.5 px-2 py-1 rounded-md border text-[11px] font-medium ${
              ready
                ? 'bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 border-emerald-500/30'
                : 'bg-rose-500/10 text-rose-600 dark:text-rose-400 border-rose-500/30'
            }`}
            title={ready ? '本地 18743 接口正常' : '本地 18743 接口未连接'}
          >
            <span
              className={`w-1.5 h-1.5 rounded-full ${
                ready ? 'bg-emerald-500 animate-pulse' : 'bg-rose-500'
              }`}
            />
            <span className="hidden xs:inline">{ready ? '服务正常' : '服务离线'}</span>
          </div>

          {/* Auth Status */}
          <div className="hidden md:flex items-center gap-1 px-2 py-1 rounded-md border border-[var(--border-subtle)] bg-[var(--bg-inner)] text-[11px] text-[var(--text-muted)]">
            <span>{isAuth ? '已认证' : '未认证'}</span>
          </div>

          {/* QQ Group Chip */}
          <button
            onClick={() => onCopyText('1078464597', 'QQ群号')}
            className="hidden sm:flex items-center gap-1 px-2 py-1 rounded-md bg-[var(--badge-bg)] border border-[var(--border-subtle)] hover:border-cyan-500 text-[11px] text-[var(--text-sub)] transition-colors cursor-pointer"
            title="点击复制反馈QQ群"
          >
            <span>QQ群:</span>
            <span className="font-mono font-bold text-cyan-600 dark:text-cyan-400">1078464597</span>
          </button>

          {/* GitHub link */}
          <a
            href="https://github.com/higashitaniyume/AstralParty.Toys"
            target="_blank"
            rel="noopener noreferrer"
            className="p-1 rounded-md text-[var(--text-muted)] hover:text-[var(--text-main)] transition-colors"
            title="GitHub 仓库"
          >
            <svg className="w-4 h-4 fill-current" viewBox="0 0 24 24">
              <path d="M12 0C5.37 0 0 5.37 0 12c0 5.31 3.435 9.795 8.205 11.385.6.105.825-.255.825-.57 0-.285-.015-1.23-.015-2.235-3.015.555-3.795-.735-4.035-1.41-.135-.345-.72-1.41-1.23-1.695-.42-.225-1.02-.78-.015-.795.945-.015 1.62.87 1.845 1.23 1.08 1.815 2.805 1.305 3.495.99.105-.78.42-1.305.765-1.605-2.67-.3-5.46-1.335-5.46-5.925 0-1.305.465-2.385 1.23-3.225-.12-.3-.54-1.53.12-3.18 0 0 1.005-.315 3.3 1.23.96-.27 1.98-.405 3-.405s2.04.135 3 .405c2.295-1.56 3.3-1.23 3.3-1.23.66 1.65.24 2.88.12 3.18.765.84 1.23 1.905 1.23 3.225 0 4.605-2.805 5.625-5.475 5.925.435.375.81 1.095.81 2.22 0 1.605-.015 2.895-.015 3.3 0 .315.225.69.825.57A12.02 12.02 0 0024 12c0-6.63-5.37-12-12-12z" />
            </svg>
          </a>
        </div>
      </div>
    </header>
  )
}
