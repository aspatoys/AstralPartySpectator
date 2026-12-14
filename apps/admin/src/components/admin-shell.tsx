"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useState, type ReactNode } from "react";
import {
  Activity,
  BarChart3,
  ExternalLink,
  KeyRound,
  LayoutDashboard,
  Menu,
  Server,
  Shield,
  SlidersHorizontal,
  X,
} from "lucide-react";
import { cn } from "@/lib/cn";

const NAV_ITEMS = [
  { href: "/", label: "总览仪表盘", icon: LayoutDashboard },
  { href: "/analytics", label: "访问统计与日志", icon: BarChart3 },
  { href: "/accounts", label: "官方账号池", icon: KeyRound },
  { href: "/policies", label: "开关与版本策略", icon: SlidersHorizontal },
  { href: "/security", label: "安全与连接模式", icon: Shield },
  { href: "/system", label: "系统诊断", icon: Server },
] as const;

export function AdminShell({ children }: { children: ReactNode }) {
  const pathname = usePathname();
  const [mobileOpen, setMobileOpen] = useState(false);

  const navContent = (
    <div className="flex h-full flex-col">
      <div className="flex h-14 items-center gap-2.5 border-b border-zinc-200/80 px-4">
        <span className="flex size-8 items-center justify-center rounded-lg bg-zinc-900 text-white">
          <Activity className="size-4" aria-hidden="true" />
        </span>
        <div className="leading-tight">
          <div className="text-sm font-semibold text-zinc-900">观战控制台</div>
          <div className="text-[11px] text-zinc-500">Spectator Admin v2</div>
        </div>
      </div>

      <nav aria-label="后台导航" className="flex-1 space-y-1 p-3">
        {NAV_ITEMS.map(({ href, label, icon: Icon }) => {
          const active = href === "/" ? pathname === "/" : pathname.startsWith(href);
          return (
            <Link
              key={href}
              href={href}
              onClick={() => setMobileOpen(false)}
              aria-current={active ? "page" : undefined}
              className={cn(
                "flex items-center gap-2.5 rounded-xl px-3 py-2 text-xs font-medium transition-colors",
                active
                  ? "bg-zinc-900 text-white shadow-2xs"
                  : "text-zinc-600 hover:bg-zinc-100 hover:text-zinc-900",
              )}
            >
              <Icon className="size-4 shrink-0" aria-hidden="true" />
              <span>{label}</span>
            </Link>
          );
        })}
      </nav>

      <div className="border-t border-zinc-200/80 p-3">
        <a
          href="/scalar/v1"
          target="_blank"
          rel="noreferrer"
          className="flex items-center justify-between rounded-xl border border-zinc-200 bg-zinc-50 px-3 py-2 text-xs font-medium text-zinc-700 hover:bg-zinc-100"
        >
          <span>管理端 OpenAPI</span>
          <ExternalLink className="size-3.5 text-zinc-400" aria-hidden="true" />
        </a>
        <p className="mt-2 px-1 text-[10px] text-zinc-400">
          内网独占管理端 · 请勿直接暴露公网
        </p>
      </div>
    </div>
  );

  return (
    <div className="flex min-h-screen">
      {/* Desktop Sidebar */}
      <aside className="sticky top-0 hidden h-screen w-60 shrink-0 border-r border-zinc-200/90 bg-white lg:block">
        {navContent}
      </aside>

      {/* Mobile Drawer */}
      {mobileOpen && (
        <div className="fixed inset-0 z-50 flex lg:hidden">
          <div className="fixed inset-0 bg-zinc-950/40" onClick={() => setMobileOpen(false)} />
          <aside className="relative z-10 w-64 bg-white shadow-2xl">
            <button
              type="button"
              aria-label="关闭菜单"
              onClick={() => setMobileOpen(false)}
              className="absolute top-3.5 right-3 rounded-lg p-1 text-zinc-500 hover:bg-zinc-100"
            >
              <X className="size-4" aria-hidden="true" />
            </button>
            {navContent}
          </aside>
        </div>
      )}

      {/* Main Content */}
      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-30 flex h-14 items-center justify-between border-b border-zinc-200/80 bg-white/90 px-4 backdrop-blur-sm lg:hidden">
          <div className="flex items-center gap-2">
            <button
              type="button"
              aria-label="打开菜单"
              onClick={() => setMobileOpen(true)}
              className="rounded-lg p-1.5 text-zinc-700 hover:bg-zinc-100"
            >
              <Menu className="size-5" aria-hidden="true" />
            </button>
            <span className="text-sm font-semibold text-zinc-900">观战控制台</span>
          </div>
        </header>

        <main className="mx-auto w-full max-w-7xl flex-1 p-4 sm:p-6 lg:p-8">{children}</main>
      </div>
    </div>
  );
}
