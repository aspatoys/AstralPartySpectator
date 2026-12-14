"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { BookOpen, ExternalLink, Layers, Sparkles } from "lucide-react";

const navItems = [
  { href: "/", label: "观战查手牌", icon: Layers },
  { href: "/docs", label: "API 文档", icon: BookOpen },
];

export function SiteNav() {
  const pathname = usePathname();

  return (
    <header className="sticky top-0 z-30 border-b border-zinc-200/80 bg-white/85 backdrop-blur-md">
      <div className="mx-auto flex h-14 max-w-6xl items-center justify-between gap-4 px-4 sm:px-6">
        <Link href="/" className="flex items-center gap-2.5 text-zinc-900">
          <span className="flex size-8 items-center justify-center rounded-lg bg-zinc-900 text-white shadow-xs">
            <Sparkles className="size-4" />
          </span>
          <div className="leading-tight">
            <div className="text-sm font-semibold tracking-tight">吉星派对观战台</div>
            <div className="text-[11px] text-zinc-500">Official PVE Hand Spectator</div>
          </div>
        </Link>

        <nav aria-label="主导航" className="flex items-center gap-1">
          {navItems.map(({ href, label, icon: Icon }) => {
            const active = href === "/" ? pathname === "/" : pathname.startsWith(href);
            return (
              <Link
                key={href}
                href={href}
                aria-current={active ? "page" : undefined}
                className={`inline-flex items-center gap-1.5 rounded-lg px-3 py-1.5 text-sm font-medium transition-colors ${
                  active
                    ? "bg-zinc-900 text-white"
                    : "text-zinc-600 hover:bg-zinc-100 hover:text-zinc-900"
                }`}
              >
                <Icon className="size-4" aria-hidden="true" />
                <span>{label}</span>
              </Link>
            );
          })}

          <a
            href="/scalar/v1"
            target="_blank"
            rel="noreferrer"
            className="ml-1 hidden items-center gap-1 rounded-lg border border-zinc-200 px-2.5 py-1.5 text-xs font-medium text-zinc-600 transition-colors hover:bg-zinc-100 hover:text-zinc-900 sm:inline-flex"
          >
            <span>OpenAPI</span>
            <ExternalLink className="size-3.5" aria-hidden="true" />
          </a>
        </nav>
      </div>
    </header>
  );
}
