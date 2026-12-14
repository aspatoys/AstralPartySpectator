import type { Metadata, Viewport } from "next";
import { Toaster } from "sonner";
import { AdminShell } from "@/components/admin-shell";
import "./globals.css";

export const metadata: Metadata = {
  title: {
    default: "概览 · 观战服务控制台",
    template: "%s · 观战服务控制台",
  },
  description: "吉星派对观战服务内部管理控制台。",
  robots: {
    index: false,
    follow: false,
  },
};

export const viewport: Viewport = {
  colorScheme: "light",
  themeColor: "#f4f4f5",
};

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="zh-CN">
      <body className="min-h-screen bg-zinc-100 font-sans text-zinc-900 antialiased">
        <AdminShell>{children}</AdminShell>
        <Toaster position="top-right" richColors closeButton />
      </body>
    </html>
  );
}
