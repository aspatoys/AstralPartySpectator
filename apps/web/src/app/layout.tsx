import type { Metadata, Viewport } from "next";
import { Toaster } from "sonner";
import { SiteNav } from "@/components/site-nav";
import "./globals.css";

export const metadata: Metadata = {
  title: {
    default: "吉星派对 · 官方 PVE 观战查手牌",
    template: "%s · 吉星派对观战台",
  },
  description: "独立的吉星派对官方 PVE 观战查手牌服务与开放 API 文档。",
};

export const viewport: Viewport = {
  colorScheme: "light",
  themeColor: "#fafafa",
};

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="zh-CN">
      <body className="min-h-screen bg-zinc-50 font-sans text-zinc-900 antialiased">
        <div className="flex min-h-screen flex-col">
          <SiteNav />
          <main className="mx-auto w-full max-w-6xl flex-1 px-4 py-8 sm:px-6">
            {children}
          </main>
          <footer className="border-t border-zinc-200/80 bg-white/70 py-5 text-center text-xs text-zinc-500">
            <div className="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-2 px-4 sm:px-6">
              <span>吉星派对官方 PVE 观战查手牌服务 · 仅展示服务器实际下发的公开数据</span>
              <span className="font-mono text-zinc-400">Next.js 16 + ASP.NET Core 10</span>
            </div>
          </footer>
        </div>
        <Toaster position="top-right" richColors closeButton />
      </body>
    </html>
  );
}
