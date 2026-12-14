"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import {
  Area,
  AreaChart,
  CartesianGrid,
  Cell,
  Pie,
  PieChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import {
  Activity,
  AlertTriangle,
  ArrowRight,
  CheckCircle2,
  Gauge,
  KeyRound,
  RefreshCw,
  ShieldAlert,
  Zap,
} from "lucide-react";
import {
  adminApi,
  RESULT_LABELS,
  type AccountPoolSummary,
  type AnalyticsOverview,
  type SystemOverview,
} from "@/lib/api";
import { formatDateTime, formatDuration, formatNumber } from "@/lib/cn";
import { Badge, Button, Card, CardHeader, PageHeader, Skeleton } from "@/components/ui/primitives";

const PIE_COLORS = ["#10b981", "#3b82f6", "#f59e0b", "#ef4444", "#8b5cf6", "#64748b"];

const TOOLTIP_STYLE = {
  borderRadius: 12,
  border: "1px solid #e4e4e7",
  fontSize: 12,
  boxShadow: "0 12px 30px rgba(24,24,27,0.08)",
};

export function OverviewView() {
  const [analytics, setAnalytics] = useState<AnalyticsOverview | null>(null);
  const [accounts, setAccounts] = useState<AccountPoolSummary | null>(null);
  const [system, setSystem] = useState<SystemOverview | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [reloadKey, setReloadKey] = useState(0);

  const refresh = useCallback(() => {
    setLoading(true);
    setError(null);
    setReloadKey((k) => k + 1);
  }, []);

  useEffect(() => {
    let active = true;
    Promise.all([
      adminApi.getAnalyticsOverview("24h"),
      adminApi.getAccounts(),
      adminApi.getSystem(),
    ])
      .then(([a, acc, sys]) => {
        if (!active) return;
        setAnalytics(a);
        setAccounts(acc);
        setSystem(sys);
        setError(null);
      })
      .catch((e: unknown) => {
        if (active) setError(e instanceof Error ? e.message : "加载总览失败");
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [reloadKey]);

  const versionMismatch =
    accounts && (accounts.observedServerVersion1 > 0 || accounts.observedServerVersion2 > 0);

  return (
    <div className="space-y-6">
      <PageHeader
        title="运行总览"
        description="近 24 小时查手牌吞吐、缓存命中、延迟分位与官方账号池实时状态。"
        actions={
          <Button variant="outline" onClick={refresh} disabled={loading}>
            <RefreshCw className={`size-3.5 ${loading ? "animate-spin" : ""}`} aria-hidden="true" />
            <span>刷新</span>
          </Button>
        }
      />

      {error && (
        <div className="rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-xs text-rose-800">
          {error}
        </div>
      )}

      {versionMismatch && (
        <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-amber-300 bg-amber-50 px-5 py-3.5 text-xs text-amber-950">
          <div className="flex items-center gap-2.5">
            <AlertTriangle className="size-4 shrink-0 text-amber-600" aria-hidden="true" />
            <span>
              检测到官方服务器资源版本已升至{" "}
              <strong className="font-mono">
                {accounts.observedServerVersion1}.{accounts.observedServerVersion2}
              </strong>
              ，请前往账号池一键同步资源版本或重新上传凭据。
            </span>
          </div>
          <Link
            href="/accounts"
            className="inline-flex items-center gap-1 rounded-lg bg-amber-900 px-3 py-1.5 font-medium text-white hover:bg-amber-800"
          >
            <span>前往处理</span>
            <ArrowRight className="size-3.5" aria-hidden="true" />
          </Link>
        </div>
      )}

      {/* KPI Cards */}
      {loading && !analytics ? (
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
          {[0, 1, 2, 3].map((i) => (
            <Skeleton key={i} className="h-28" />
          ))}
        </div>
      ) : (
        <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <Card className="p-5">
            <div className="flex items-center justify-between text-xs text-zinc-500">
              <span>24h 查手牌请求</span>
              <Activity className="size-4 text-zinc-400" aria-hidden="true" />
            </div>
            <div className="mt-2 text-2xl font-semibold tracking-tight text-zinc-900">
              {formatNumber(analytics?.kpi.totalQueries)}
            </div>
            <div className="mt-2 flex items-center gap-2 text-xs text-zinc-500">
              <span>总请求 {formatNumber(analytics?.kpi.totalRequests)}</span>
              <span>·</span>
              <span>独立观战码 {formatNumber(analytics?.kpi.uniqueWatchCodes)}</span>
            </div>
          </Card>

          <Card className="p-5">
            <div className="flex items-center justify-between text-xs text-zinc-500">
              <span>查询成功率 / 缓存命中</span>
              <Zap className="size-4 text-emerald-500" aria-hidden="true" />
            </div>
            <div className="mt-2 flex items-baseline gap-2">
              <span className="text-2xl font-semibold tracking-tight text-zinc-900">
                {analytics?.kpi.successRate.toFixed(1) ?? "0.0"}%
              </span>
              <Badge variant="success">缓存 {analytics?.kpi.cacheHitRate.toFixed(1) ?? "0.0"}%</Badge>
            </div>
            <div className="mt-2 text-xs text-zinc-500">
              独立 IP {formatNumber(analytics?.kpi.uniqueIps)} · 异常 {formatNumber(analytics?.kpi.errorRequests)}
            </div>
          </Card>

          <Card className="p-5">
            <div className="flex items-center justify-between text-xs text-zinc-500">
              <span>查牌延迟 (P50 / P95)</span>
              <Gauge className="size-4 text-blue-500" aria-hidden="true" />
            </div>
            <div className="mt-2 flex items-baseline gap-2">
              <span className="text-2xl font-semibold tracking-tight text-zinc-900">
                {analytics?.kpi.p50QueryMs ?? 0} ms
              </span>
              <span className="font-mono text-xs text-zinc-500">
                P95: {analytics?.kpi.p95QueryMs ?? 0} ms
              </span>
            </div>
            <div className="mt-2 text-xs text-zinc-500">
              平均 {analytics?.kpi.avgQueryMs ?? 0} ms ·{" "}
              {accounts?.keepAliveEnabled ? `长连接 (${accounts.keepAliveIdleSeconds}s)` : "短连接模式"}
            </div>
          </Card>

          <Card className="p-5">
            <div className="flex items-center justify-between text-xs text-zinc-500">
              <span>官方账号池与公共端</span>
              <KeyRound className="size-4 text-zinc-400" aria-hidden="true" />
            </div>
            <div className="mt-2 flex items-baseline gap-2">
              <span className="text-2xl font-semibold tracking-tight text-zinc-900">
                {accounts?.availableAccounts ?? 0} / {accounts?.totalAccounts ?? 0}
              </span>
              <Badge variant={system?.publicApiOnline ? "success" : "danger"}>
                {system?.publicApiOnline ? "公共端在线" : "公共端离线"}
              </Badge>
            </div>
            <div className="mt-2 text-xs text-zinc-500">
              公共端运行 {system?.publicApi ? formatDuration(system.publicApi.uptimeSeconds) : "—"}
            </div>
          </Card>
        </section>
      )}

      {/* Charts Row */}
      <section className="grid grid-cols-1 gap-6 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader
            title="近 24 小时请求与查询趋势"
            description="每小时聚合：查手牌量、缓存命中与异常请求数"
            action={
              <Link
                href="/analytics"
                className="inline-flex items-center gap-1 text-xs font-medium text-zinc-600 hover:text-zinc-900"
              >
                <span>详细分析</span>
                <ArrowRight className="size-3.5" aria-hidden="true" />
              </Link>
            }
          />
          <div className="h-72 p-4">
            {analytics && analytics.series.length > 0 ? (
              <ResponsiveContainer width="100%" height="100%">
                <AreaChart data={analytics.series}>
                  <defs>
                    <linearGradient id="ovQueries" x1="0" y1="0" x2="0" y2="1">
                      <stop offset="5%" stopColor="#18181b" stopOpacity={0.22} />
                      <stop offset="95%" stopColor="#18181b" stopOpacity={0} />
                    </linearGradient>
                    <linearGradient id="ovCache" x1="0" y1="0" x2="0" y2="1">
                      <stop offset="5%" stopColor="#10b981" stopOpacity={0.25} />
                      <stop offset="95%" stopColor="#10b981" stopOpacity={0} />
                    </linearGradient>
                  </defs>
                  <CartesianGrid strokeDasharray="3 3" stroke="#f4f4f5" />
                  <XAxis
                    dataKey="bucket"
                    tick={{ fontSize: 11, fill: "#71717a" }}
                    tickFormatter={(v: string) => (v.length >= 16 ? v.slice(11, 16) : v)}
                  />
                  <YAxis tick={{ fontSize: 11, fill: "#71717a" }} allowDecimals={false} />
                  <Tooltip contentStyle={TOOLTIP_STYLE} />
                  <Area type="monotone" dataKey="queries" name="查手牌" stroke="#18181b" strokeWidth={2} fill="url(#ovQueries)" />
                  <Area type="monotone" dataKey="cacheHits" name="缓存命中" stroke="#10b981" strokeWidth={2} fill="url(#ovCache)" />
                  <Area type="monotone" dataKey="errors" name="异常" stroke="#ef4444" strokeWidth={1.5} fill="none" />
                </AreaChart>
              </ResponsiveContainer>
            ) : (
              <div className="flex h-full items-center justify-center text-xs text-zinc-400">
                近 24 小时暂无查询数据
              </div>
            )}
          </div>
        </Card>

        <Card>
          <CardHeader title="查询结果归因" description="近 24 小时 /query 请求结果分布" />
          <div className="p-4">
            {analytics && analytics.resultCategories.length > 0 ? (
              <>
                <div className="h-44">
                  <ResponsiveContainer width="100%" height="100%">
                    <PieChart>
                      <Pie
                        data={analytics.resultCategories}
                        dataKey="count"
                        nameKey="label"
                        innerRadius={44}
                        outerRadius={70}
                        paddingAngle={2}
                      >
                        {analytics.resultCategories.map((entry, idx) => (
                          <Cell key={entry.label} fill={PIE_COLORS[idx % PIE_COLORS.length]} />
                        ))}
                      </Pie>
                      <Tooltip
                        contentStyle={TOOLTIP_STYLE}
                        formatter={(value, name) => [
                          formatNumber(Number(value)),
                          RESULT_LABELS[String(name)] ?? String(name),
                        ]}
                      />
                    </PieChart>
                  </ResponsiveContainer>
                </div>
                <div className="mt-2 space-y-1.5">
                  {analytics.resultCategories.slice(0, 6).map((item, idx) => (
                    <div key={item.label} className="flex items-center justify-between text-xs">
                      <span className="flex items-center gap-2 text-zinc-700">
                        <span
                          className="size-2.5 rounded-full"
                          style={{ backgroundColor: PIE_COLORS[idx % PIE_COLORS.length] }}
                        />
                        {RESULT_LABELS[item.label] ?? item.label}
                      </span>
                      <span className="font-mono font-medium text-zinc-900">{formatNumber(item.count)}</span>
                    </div>
                  ))}
                </div>
              </>
            ) : (
              <div className="flex h-60 items-center justify-center text-xs text-zinc-400">暂无分布数据</div>
            )}
          </div>
        </Card>
      </section>

      {/* Bottom Row: Accounts & Recent Probes */}
      <section className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        <Card>
          <CardHeader
            title="账号池健康状态"
            description="各官方查询账号当前可用性与统计"
            action={
              <Link href="/accounts" className="text-xs font-medium text-zinc-600 hover:text-zinc-900">
                管理账号 →
              </Link>
            }
          />
          <div className="divide-y divide-zinc-100">
            {accounts?.accounts.length ? (
              accounts.accounts.map((acc) => (
                <div key={acc.id} className="flex items-center justify-between gap-3 px-5 py-3 text-xs">
                  <div className="min-w-0">
                    <div className="flex items-center gap-2">
                      <span className="font-semibold text-zinc-900">{acc.label}</span>
                      <span className="font-mono text-zinc-400">{acc.id}</span>
                      {acc.keepAliveConnected && <Badge variant="info">长连接活跃</Badge>}
                    </div>
                    <div className="mt-0.5 text-zinc-500">
                      成功 {formatNumber(acc.successCount)} · 失败 {formatNumber(acc.failureCount)}
                      {acc.lastError ? ` · 最近错误: ${acc.lastError}` : ""}
                    </div>
                  </div>
                  <Badge variant={acc.isAvailable ? "success" : acc.hasCredentials ? "warning" : "neutral"}>
                    {acc.isAvailable ? (
                      <>
                        <CheckCircle2 className="size-3" /> 可用
                      </>
                    ) : !acc.hasCredentials ? (
                      "未传凭据"
                    ) : !acc.enabled ? (
                      "已停用"
                    ) : (
                      "冷却中"
                    )}
                  </Badge>
                </div>
              ))
            ) : (
              <div className="px-5 py-8 text-center text-xs text-zinc-400">暂无账号</div>
            )}
          </div>
        </Card>

        <Card>
          <CardHeader
            title="异常路径与扫描探测 (4xx / 5xx)"
            description="点击「访问统计」可按路径或 IP 下钻日志"
            action={
              <Link href="/analytics" className="text-xs font-medium text-zinc-600 hover:text-zinc-900">
                查看日志 →
              </Link>
            }
          />
          <div className="divide-y divide-zinc-100">
            {analytics?.probePaths.length ? (
              analytics.probePaths.slice(0, 6).map((p) => (
                <div key={p.target} className="flex items-center justify-between gap-3 px-5 py-3 text-xs">
                  <div className="flex min-w-0 items-center gap-2">
                    <ShieldAlert className="size-3.5 shrink-0 text-amber-500" aria-hidden="true" />
                    <span className="truncate font-mono text-zinc-800">{p.target}</span>
                  </div>
                  <div className="flex shrink-0 items-center gap-2">
                    <Badge variant={p.topStatusCode >= 500 ? "danger" : "warning"}>{p.topStatusCode}</Badge>
                    <span className="font-mono font-semibold text-zinc-900">{formatNumber(p.count)}</span>
                    <span className="hidden text-zinc-400 sm:inline">{formatDateTime(p.lastSeenUtc)}</span>
                  </div>
                </div>
              ))
            ) : (
              <div className="px-5 py-8 text-center text-xs text-zinc-400">近 24 小时无异常探测记录</div>
            )}
          </div>
        </Card>
      </section>
    </div>
  );
}
