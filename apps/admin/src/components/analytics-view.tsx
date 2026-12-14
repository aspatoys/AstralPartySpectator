"use client";

import { useCallback, useEffect, useMemo, useState } from "react";
import {
  flexRender,
  getCoreRowModel,
  getSortedRowModel,
  useReactTable,
  type ColumnDef,
  type SortingState,
} from "@tanstack/react-table";
import {
  Area,
  AreaChart,
  Bar,
  BarChart,
  CartesianGrid,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import { toast } from "sonner";
import {
  ArrowUpDown,
  Ban,
  ChevronLeft,
  ChevronRight,
  Download,
  Filter,
  RefreshCw,
  Search,
  X,
} from "lucide-react";
import {
  adminApi,
  KIND_LABELS,
  RESULT_LABELS,
  type AnalyticsOverview,
  type AnalyticsRequestItem,
  type AnalyticsRequestPage,
} from "@/lib/api";
import { formatDateTime, formatNumber } from "@/lib/cn";
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Input,
  PageHeader,
  SideSheet,
  Tabs,
} from "@/components/ui/primitives";

const RANGES = [
  { id: "15m", label: "15 分钟" },
  { id: "1h", label: "1 小时" },
  { id: "6h", label: "6 小时" },
  { id: "24h", label: "24 小时" },
  { id: "7d", label: "7 天" },
  { id: "30d", label: "30 天" },
] as const;

const TOOLTIP_STYLE = {
  borderRadius: 12,
  border: "1px solid #e4e4e7",
  fontSize: 12,
  boxShadow: "0 12px 30px rgba(24,24,27,0.08)",
};

function statusVariant(code: number): "success" | "warning" | "danger" | "neutral" {
  if (code >= 200 && code < 300) return "success";
  if (code >= 500) return "danger";
  if (code >= 400) return "warning";
  return "neutral";
}

export function AnalyticsView() {
  const [range, setRange] = useState<string>("24h");
  const [overview, setOverview] = useState<AnalyticsOverview | null>(null);
  const [loadingOverview, setLoadingOverview] = useState(true);

  // Table filter state
  const [search, setSearch] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [kindFilter, setKindFilter] = useState("");
  const [ipFilter, setIpFilter] = useState("");
  const [watchCodeFilter, setWatchCodeFilter] = useState("");
  const [page, setPage] = useState(1);
  const [logs, setLogs] = useState<AnalyticsRequestPage | null>(null);
  const [loadingLogs, setLoadingLogs] = useState(true);
  const [sorting, setSorting] = useState<SortingState>([]);
  const [selectedRow, setSelectedRow] = useState<AnalyticsRequestItem | null>(null);

  const [overviewKey, setOverviewKey] = useState(0);
  const [logsKey, setLogsKey] = useState(0);

  const loadOverview = useCallback(() => {
    setLoadingOverview(true);
    setOverviewKey((k) => k + 1);
  }, []);

  const queryParams = useMemo(
    () => ({
      search: search.trim() || undefined,
      status: statusFilter || undefined,
      kind: kindFilter || undefined,
      excludeKind: kindFilter ? undefined : "asset",
      ip: ipFilter.trim() || undefined,
      watchCode: watchCodeFilter.trim() || undefined,
      page,
      pageSize: 25,
    }),
    [search, statusFilter, kindFilter, ipFilter, watchCodeFilter, page],
  );

  const loadLogs = useCallback(() => {
    setLoadingLogs(true);
    setLogsKey((k) => k + 1);
  }, []);

  useEffect(() => {
    let active = true;
    adminApi
      .getAnalyticsOverview(range)
      .then((res) => {
        if (active) setOverview(res);
      })
      .catch((e: unknown) => {
        if (active) toast.error(e instanceof Error ? e.message : "加载统计失败");
      })
      .finally(() => {
        if (active) setLoadingOverview(false);
      });
    return () => {
      active = false;
    };
  }, [range, overviewKey]);

  useEffect(() => {
    let active = true;
    adminApi
      .getRequests(queryParams)
      .then((res) => {
        if (active) setLogs(res);
      })
      .catch((e: unknown) => {
        if (active) toast.error(e instanceof Error ? e.message : "加载日志失败");
      })
      .finally(() => {
        if (active) setLoadingLogs(false);
      });
    return () => {
      active = false;
    };
  }, [queryParams, logsKey]);

  const columns = useMemo<ColumnDef<AnalyticsRequestItem>[]>(
    () => [
      {
        accessorKey: "timestampUtc",
        header: "时间",
        cell: ({ row }) => (
          <span className="font-mono text-[11px] whitespace-nowrap text-zinc-600">
            {formatDateTime(row.original.timestampUtc)}
          </span>
        ),
      },
      {
        accessorKey: "statusCode",
        header: "状态",
        cell: ({ row }) => (
          <Badge variant={statusVariant(row.original.statusCode)}>{row.original.statusCode}</Badge>
        ),
      },
      {
        accessorKey: "kind",
        header: "类型 / 归因",
        cell: ({ row }) => (
          <div className="flex flex-wrap items-center gap-1.5">
            <Badge variant="neutral">{KIND_LABELS[row.original.kind] ?? row.original.kind}</Badge>
            <span className="text-[11px] text-zinc-600">
              {RESULT_LABELS[row.original.resultCategory] ?? row.original.resultCategory}
            </span>
          </div>
        ),
      },
      {
        accessorKey: "path",
        header: "路径 / 观战码",
        cell: ({ row }) => (
          <div className="max-w-[220px] truncate font-mono text-[11px] text-zinc-800">
            <span className="mr-1.5 text-zinc-400">{row.original.method}</span>
            {row.original.path}
            {row.original.watchCode && (
              <span className="ml-1.5 rounded bg-blue-50 px-1.5 py-0.5 text-blue-700">
                {row.original.watchCode}
              </span>
            )}
          </div>
        ),
      },
      {
        accessorKey: "clientIp",
        header: "来源 IP",
        cell: ({ row }) => <span className="font-mono text-[11px] text-zinc-700">{row.original.clientIp}</span>,
      },
      {
        accessorKey: "clientName",
        header: "客户端",
        cell: ({ row }) => (
          <span className="text-[11px] whitespace-nowrap text-zinc-600">
            {row.original.clientName}
            {row.original.clientVersion !== "unknown" && row.original.clientVersion !== "web"
              ? `/${row.original.clientVersion}`
              : ""}
          </span>
        ),
      },
      {
        accessorKey: "durationMs",
        header: "耗时",
        cell: ({ row }) => (
          <span className="font-mono text-[11px] whitespace-nowrap text-zinc-600">
            {row.original.durationMs} ms
          </span>
        ),
      },
    ],
    [],
  );

  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({
    data: logs?.items ?? [],
    columns,
    state: { sorting },
    onSortingChange: setSorting,
    getCoreRowModel: getCoreRowModel(),
    getSortedRowModel: getSortedRowModel(),
  });

  function applyDrillDown(next: { ip?: string; watchCode?: string; path?: string; status?: string }) {
    if (next.ip !== undefined) setIpFilter(next.ip);
    if (next.watchCode !== undefined) setWatchCodeFilter(next.watchCode);
    if (next.path !== undefined) setSearch(next.path);
    if (next.status !== undefined) setStatusFilter(next.status);
    setPage(1);
    toast.info("已下钻筛选请求日志");
  }

  function clearFilters() {
    setSearch("");
    setStatusFilter("");
    setKindFilter("");
    setIpFilter("");
    setWatchCodeFilter("");
    setPage(1);
  }

  async function quickBanIp(ip: string) {
    try {
      await adminApi.upsertIpRule({ ip, kind: "ban", reason: "控制台日志快捷封禁", durationHours: 24 });
      toast.success(`已封禁 IP ${ip}（24 小时）`);
    } catch (e) {
      toast.error(e instanceof Error ? e.message : "封禁失败");
    }
  }

  const totalPages = logs ? Math.max(1, Math.ceil(logs.total / logs.pageSize)) : 1;

  return (
    <div className="space-y-6">
      <PageHeader
        title="访问统计与审计日志"
        description="基于 SQLite WAL 的多维访问统计、客户端版本分布、异常探测与可下钻请求日志。"
        actions={
          <div className="flex flex-wrap items-center gap-2">
            <div className="flex items-center rounded-xl border border-zinc-200 bg-white p-0.5">
              {RANGES.map((r) => (
                <button
                  key={r.id}
                  type="button"
                  onClick={() => setRange(r.id)}
                  className={`rounded-lg px-2.5 py-1 text-xs font-medium transition-colors ${
                    range === r.id ? "bg-zinc-900 text-white" : "text-zinc-600 hover:text-zinc-900"
                  }`}
                >
                  {r.label}
                </button>
              ))}
            </div>
            <Button
              variant="outline"
              onClick={() => {
                void loadOverview();
                void loadLogs();
              }}
              disabled={loadingOverview || loadingLogs}
            >
              <RefreshCw className={`size-3.5 ${loadingOverview ? "animate-spin" : ""}`} />
              <span>刷新</span>
            </Button>
          </div>
        }
      />

      {/* Compact KPI Strip */}
      {overview && (
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6">
          {[
            { label: "查手牌次数", value: formatNumber(overview.kpi.totalQueries) },
            { label: "成功率", value: `${overview.kpi.successRate.toFixed(1)}%` },
            { label: "缓存命中率", value: `${overview.kpi.cacheHitRate.toFixed(1)}%` },
            { label: "P50 / P95", value: `${overview.kpi.p50QueryMs} / ${overview.kpi.p95QueryMs}ms` },
            { label: "独立 IP", value: formatNumber(overview.kpi.uniqueIps) },
            { label: "限流 / 拦截", value: `${overview.kpi.rateLimitedRequests} / ${overview.kpi.blockedRequests}` },
          ].map((k) => (
            <Card key={k.label} className="px-4 py-3">
              <div className="text-[11px] text-zinc-500">{k.label}</div>
              <div className="mt-1 font-mono text-base font-semibold text-zinc-900">{k.value}</div>
            </Card>
          ))}
        </div>
      )}

      {/* Multi-view Analytics Tabs */}
      <Tabs.Root defaultValue="trends" className="space-y-4">
        <Tabs.List className="inline-flex rounded-xl border border-zinc-200 bg-white p-1">
          {[
            { value: "trends", label: "趋势与耗时" },
            { value: "clients", label: "客户端版本" },
            { value: "hotspots", label: "热点 IP / 观战码" },
            { value: "probes", label: "异常扫描探测" },
          ].map((t) => (
            <Tabs.Trigger
              key={t.value}
              value={t.value}
              className="rounded-lg px-3 py-1.5 text-xs font-medium text-zinc-600 transition-colors data-[state=active]:bg-zinc-900 data-[state=active]:text-white"
            >
              {t.label}
            </Tabs.Trigger>
          ))}
        </Tabs.List>

        <Tabs.Content value="trends" className="grid grid-cols-1 gap-6 lg:grid-cols-3">
          <Card className="lg:col-span-2">
            <CardHeader title="流量与缓存命中趋势" description={`当前粒度：${overview?.granularity ?? "hour"}`} />
            <div className="h-64 p-4">
              {overview && overview.series.length > 0 ? (
                <ResponsiveContainer width="100%" height="100%">
                  <AreaChart data={overview.series}>
                    <CartesianGrid strokeDasharray="3 3" stroke="#f4f4f5" />
                    <XAxis
                      dataKey="bucket"
                      tick={{ fontSize: 11, fill: "#71717a" }}
                      tickFormatter={(v: string) => (v.length >= 16 ? v.slice(11, 16) : v.slice(5))}
                    />
                    <YAxis tick={{ fontSize: 11, fill: "#71717a" }} allowDecimals={false} />
                    <Tooltip contentStyle={TOOLTIP_STYLE} />
                    <Area type="monotone" dataKey="queries" name="查手牌" stroke="#18181b" fill="#18181b" fillOpacity={0.12} strokeWidth={2} />
                    <Area type="monotone" dataKey="cacheHits" name="缓存命中" stroke="#10b981" fill="#10b981" fillOpacity={0.14} strokeWidth={2} />
                    <Area type="monotone" dataKey="errors" name="异常" stroke="#ef4444" fill="none" strokeWidth={1.5} />
                  </AreaChart>
                </ResponsiveContainer>
              ) : (
                <div className="flex h-full items-center justify-center text-xs text-zinc-400">暂无趋势数据</div>
              )}
            </div>
          </Card>

          <Card>
            <CardHeader title="HTTP 状态码分布" description="非静态资源请求状态码" />
            <div className="h-64 p-4">
              {overview && overview.statusDistribution.length > 0 ? (
                <ResponsiveContainer width="100%" height="100%">
                  <BarChart data={overview.statusDistribution} layout="vertical">
                    <CartesianGrid strokeDasharray="3 3" stroke="#f4f4f5" horizontal={false} />
                    <XAxis type="number" tick={{ fontSize: 11, fill: "#71717a" }} allowDecimals={false} />
                    <YAxis dataKey="label" type="category" tick={{ fontSize: 11, fill: "#18181b" }} width={40} />
                    <Tooltip contentStyle={TOOLTIP_STYLE} />
                    <Bar dataKey="count" name="请求数" fill="#18181b" radius={[0, 6, 6, 0]} />
                  </BarChart>
                </ResponsiveContainer>
              ) : (
                <div className="flex h-full items-center justify-center text-xs text-zinc-400">暂无状态分布</div>
              )}
            </div>
          </Card>
        </Tabs.Content>

        <Tabs.Content value="clients">
          <Card>
            <CardHeader title="客户端与 Mod 版本分布" description="识别 HandViewerMod / AstralParty.Toys / 浏览器与脚本" />
            <div tabIndex={0} role="region" aria-label="客户端版本分布表" className="overflow-x-auto">
              <table className="w-full border-separate border-spacing-0 text-left text-xs">
                <thead className="sticky top-0 bg-zinc-50 text-zinc-500">
                  <tr>
                    <th scope="col" className="border-b border-zinc-200 px-5 py-2.5 font-medium">客户端</th>
                    <th scope="col" className="border-b border-zinc-200 px-4 py-2.5 font-medium">版本</th>
                    <th scope="col" className="border-b border-zinc-200 px-4 py-2.5 font-medium">查牌次数</th>
                    <th scope="col" className="border-b border-zinc-200 px-4 py-2.5 font-medium">总请求</th>
                    <th scope="col" className="border-b border-zinc-200 px-4 py-2.5 font-medium">独立 IP</th>
                    <th scope="col" className="border-b border-zinc-200 px-5 py-2.5 font-medium">最近活跃</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-zinc-100">
                  {overview?.clientVersions.length ? (
                    overview.clientVersions.map((c) => (
                      <tr key={`${c.client}:${c.version}`} className="hover:bg-zinc-50">
                        <td className="px-5 py-2.5 font-medium text-zinc-900">{c.client}</td>
                        <td className="px-4 py-2.5 font-mono text-zinc-700">{c.version}</td>
                        <td className="px-4 py-2.5 font-mono">{formatNumber(c.queries)}</td>
                        <td className="px-4 py-2.5 font-mono text-zinc-500">{formatNumber(c.requests)}</td>
                        <td className="px-4 py-2.5 font-mono">{formatNumber(c.uniqueIps)}</td>
                        <td className="px-5 py-2.5 text-zinc-500">{formatDateTime(c.lastSeenUtc)}</td>
                      </tr>
                    ))
                  ) : (
                    <tr>
                      <td colSpan={6} className="px-5 py-8 text-center text-zinc-400">暂无客户端记录</td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </Card>
        </Tabs.Content>

        <Tabs.Content value="hotspots" className="grid grid-cols-1 gap-6 lg:grid-cols-2">
          <Card>
            <CardHeader title="高频来源 IP" description="点击任意 IP 直接筛选下方审计日志" />
            <div className="divide-y divide-zinc-100">
              {overview?.topIps.length ? (
                overview.topIps.map((item) => (
                  <button
                    key={item.ip}
                    type="button"
                    onClick={() => applyDrillDown({ ip: item.ip })}
                    className="flex w-full items-center justify-between gap-3 px-5 py-2.5 text-left text-xs transition-colors hover:bg-zinc-50"
                  >
                    <div>
                      <div className="font-mono font-medium text-zinc-900">{item.ip}</div>
                      <div className="text-[11px] text-zinc-500">
                        {item.latestClient} · 观战码 {item.uniqueWatchCodes} 个
                      </div>
                    </div>
                    <div className="flex items-center gap-2 font-mono">
                      <span>{formatNumber(item.queries)} 查牌</span>
                      {item.errors > 0 && <Badge variant="warning">{item.errors} 错</Badge>}
                    </div>
                  </button>
                ))
              ) : (
                <div className="px-5 py-8 text-center text-xs text-zinc-400">暂无数据</div>
              )}
            </div>
          </Card>

          <Card>
            <CardHeader title="热门观战码" description="点击观战码筛选对应查询流水" />
            <div className="divide-y divide-zinc-100">
              {overview?.topWatchCodes.length ? (
                overview.topWatchCodes.map((wc) => (
                  <button
                    key={wc.watchCode}
                    type="button"
                    onClick={() => applyDrillDown({ watchCode: wc.watchCode })}
                    className="flex w-full items-center justify-between gap-3 px-5 py-2.5 text-left text-xs transition-colors hover:bg-zinc-50"
                  >
                    <div>
                      <div className="font-mono font-semibold text-zinc-900">{wc.watchCode}</div>
                      <div className="text-[11px] text-zinc-500">
                        独立 IP {wc.uniqueIps} · 最近 {formatDateTime(wc.lastSeenUtc)}
                      </div>
                    </div>
                    <div className="flex items-center gap-2 font-mono">
                      <span>{formatNumber(wc.queries)} 次</span>
                      {wc.cacheHits > 0 && <Badge variant="success">{wc.cacheHits} 缓存</Badge>}
                    </div>
                  </button>
                ))
              ) : (
                <div className="px-5 py-8 text-center text-xs text-zinc-400">暂无观战码记录</div>
              )}
            </div>
          </Card>
        </Tabs.Content>

        <Tabs.Content value="probes" className="grid grid-cols-1 gap-6 lg:grid-cols-2">
          <Card>
            <CardHeader title="异常 Top 路径 (≥400)" description="点击下钻排查目录扫描或报错路由" />
            <div className="divide-y divide-zinc-100">
              {overview?.probePaths.length ? (
                overview.probePaths.map((p) => (
                  <button
                    key={p.target}
                    type="button"
                    onClick={() => applyDrillDown({ path: p.target, status: "error" })}
                    className="flex w-full items-center justify-between gap-3 px-5 py-2.5 text-left text-xs hover:bg-zinc-50"
                  >
                    <span className="truncate font-mono text-zinc-800">{p.target}</span>
                    <div className="flex shrink-0 items-center gap-2">
                      <Badge variant={statusVariant(p.topStatusCode)}>{p.topStatusCode}</Badge>
                      <span className="font-mono font-semibold">{formatNumber(p.count)}</span>
                    </div>
                  </button>
                ))
              ) : (
                <div className="px-5 py-8 text-center text-xs text-zinc-400">无异常路径</div>
              )}
            </div>
          </Card>

          <Card>
            <CardHeader title="异常 Top 来源 IP (≥400)" description="点击按 IP 筛选并可在抽屉中一键封禁" />
            <div className="divide-y divide-zinc-100">
              {overview?.probeIps.length ? (
                overview.probeIps.map((p) => (
                  <button
                    key={p.target}
                    type="button"
                    onClick={() => applyDrillDown({ ip: p.target, status: "error" })}
                    className="flex w-full items-center justify-between gap-3 px-5 py-2.5 text-left text-xs hover:bg-zinc-50"
                  >
                    <span className="font-mono font-medium text-zinc-900">{p.target}</span>
                    <div className="flex shrink-0 items-center gap-2">
                      <Badge variant={statusVariant(p.topStatusCode)}>{p.topStatusCode}</Badge>
                      <span className="font-mono font-semibold">{formatNumber(p.count)} 次</span>
                    </div>
                  </button>
                ))
              ) : (
                <div className="px-5 py-8 text-center text-xs text-zinc-400">无异常来源</div>
              )}
            </div>
          </Card>
        </Tabs.Content>
      </Tabs.Root>

      {/* Request Audit Table (@tanstack/react-table) */}
      <Card>
        <CardHeader
          title="请求审计日志"
          description={`共匹配 ${formatNumber(logs?.total ?? 0)} 条记录 · 点击任意行查看详情`}
          action={
            <a
              href={adminApi.exportRequestsUrl(queryParams)}
              className="inline-flex h-8 items-center gap-1.5 rounded-lg border border-zinc-200 bg-white px-2.5 text-xs font-medium text-zinc-700 hover:bg-zinc-50"
            >
              <Download className="size-3.5" aria-hidden="true" />
              <span>导出 CSV</span>
            </a>
          }
        />

        {/* Filter Bar */}
        <div className="flex flex-wrap items-center gap-2 border-b border-zinc-100 bg-zinc-50/70 px-5 py-3">
          <div className="relative min-w-[180px] flex-1">
            <Search className="pointer-events-none absolute top-1/2 left-2.5 size-3.5 -translate-y-1/2 text-zinc-400" />
            <Input
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                setPage(1);
              }}
              placeholder="搜索路径 / UA / 关键词…"
              className="pl-8"
            />
          </div>
          <Input
            value={watchCodeFilter}
            onChange={(e) => {
              setWatchCodeFilter(e.target.value);
              setPage(1);
            }}
            placeholder="观战码"
            className="w-32 font-mono"
          />
          <Input
            value={ipFilter}
            onChange={(e) => {
              setIpFilter(e.target.value);
              setPage(1);
            }}
            placeholder="精确 IP"
            className="w-36 font-mono"
          />
          <select
            aria-label="筛选请求类型"
            value={kindFilter}
            onChange={(e) => {
              setKindFilter(e.target.value);
              setPage(1);
            }}
            className="h-9 rounded-xl border border-zinc-200 bg-white px-2.5 text-xs text-zinc-700"
          >
            <option value="">全部类型（不含静态）</option>
            <option value="query">仅查手牌</option>
            <option value="page">公开网页</option>
            <option value="docs">API 文档</option>
            <option value="ops">运维/探针</option>
            <option value="unknown">未知探测</option>
          </select>
          <select
            aria-label="筛选状态码"
            value={statusFilter}
            onChange={(e) => {
              setStatusFilter(e.target.value);
              setPage(1);
            }}
            className="h-9 rounded-xl border border-zinc-200 bg-white px-2.5 text-xs text-zinc-700"
          >
            <option value="">全部状态</option>
            <option value="2xx">2xx 成功</option>
            <option value="error">仅异常 (≥400)</option>
            <option value="409">409 拒绝</option>
            <option value="429">429 限流</option>
            <option value="403">403 拦截</option>
            <option value="404">404 不存在</option>
            <option value="5xx">5xx 错误</option>
          </select>
          {(search || statusFilter || kindFilter || ipFilter || watchCodeFilter) && (
            <Button variant="ghost" size="sm" onClick={clearFilters}>
              <X className="size-3.5" />
              <span>清空</span>
            </Button>
          )}
        </div>

        <div tabIndex={0} role="region" aria-label="请求审计明细表" className="overflow-x-auto">
          <table className="w-full min-w-[760px] border-separate border-spacing-0 text-left text-xs">
            <thead className="sticky top-0 z-10 bg-zinc-50 text-zinc-500">
              {table.getHeaderGroups().map((hg) => (
                <tr key={hg.id}>
                  {hg.headers.map((header) => {
                    const sorted = header.column.getIsSorted();
                    return (
                      <th
                        key={header.id}
                        scope="col"
                        aria-sort={sorted === "asc" ? "ascending" : sorted === "desc" ? "descending" : undefined}
                        className="border-b border-zinc-200 p-0 font-medium"
                      >
                        {/* eslint-disable-next-line jsx-a11y/role-supports-aria-props */}
                        <button
                          type="button"
                          aria-description="Sortable"
                          onClick={header.column.getToggleSortingHandler()}
                          className="flex w-full items-center gap-1 px-4 py-2.5 text-left hover:text-zinc-900"
                        >
                          {flexRender(header.column.columnDef.header, header.getContext())}
                          <ArrowUpDown className="size-3 text-zinc-400" aria-hidden="true" />
                        </button>
                      </th>
                    );
                  })}
                </tr>
              ))}
            </thead>
            <tbody className="divide-y divide-zinc-100">
              {table.getRowModel().rows.length > 0 ? (
                table.getRowModel().rows.map((row) => (
                  <tr
                    key={row.id}
                    onClick={() => setSelectedRow(row.original)}
                    className="cursor-pointer transition-colors hover:bg-zinc-50"
                  >
                    {row.getVisibleCells().map((cell) => (
                      <td key={cell.id} className="px-4 py-2.5">
                        {flexRender(cell.column.columnDef.cell, cell.getContext())}
                      </td>
                    ))}
                  </tr>
                ))
              ) : (
                <tr>
                  <td colSpan={columns.length} className="px-4 py-10 text-center text-zinc-400">
                    {loadingLogs ? "正在加载日志…" : "没有匹配的请求记录"}
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>

        {/* Pagination */}
        <div className="flex items-center justify-between border-t border-zinc-100 px-5 py-3 text-xs text-zinc-500">
          <span>
            第 {page} / {totalPages} 页 · 共 {formatNumber(logs?.total ?? 0)} 条
          </span>
          <div className="flex items-center gap-1.5">
            <Button size="sm" variant="outline" disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>
              <ChevronLeft className="size-3.5" /> 上一页
            </Button>
            <Button size="sm" variant="outline" disabled={page >= totalPages} onClick={() => setPage((p) => p + 1)}>
              下一页 <ChevronRight className="size-3.5" />
            </Button>
          </div>
        </div>
      </Card>

      {/* Detail SideSheet */}
      <SideSheet
        open={selectedRow !== null}
        onOpenChange={(open) => {
          if (!open) setSelectedRow(null);
        }}
        title={selectedRow ? `请求 #${selectedRow.id}` : "请求详情"}
        description={selectedRow ? formatDateTime(selectedRow.timestampUtc) : undefined}
      >
        {selectedRow && (
          <div className="space-y-4 text-xs">
            <div className="flex flex-wrap gap-2">
              <Badge variant={statusVariant(selectedRow.statusCode)}>HTTP {selectedRow.statusCode}</Badge>
              <Badge variant="neutral">{KIND_LABELS[selectedRow.kind] ?? selectedRow.kind}</Badge>
              <Badge variant="info">
                {RESULT_LABELS[selectedRow.resultCategory] ?? selectedRow.resultCategory}
              </Badge>
              {selectedRow.serverErrorCode && (
                <Badge variant="danger">官方码 {selectedRow.serverErrorCode}</Badge>
              )}
            </div>

            <dl className="divide-y divide-zinc-100 rounded-xl border border-zinc-200 bg-zinc-50/50">
              {[
                ["方法与路径", `${selectedRow.method} ${selectedRow.path}`],
                ["观战码", selectedRow.watchCode || "—"],
                ["客户端 IP", selectedRow.clientIp],
                ["TCP 对端 IP", selectedRow.remoteIp],
                ["耗时", `${selectedRow.durationMs} ms`],
                ["识别客户端", `${selectedRow.clientName} (${selectedRow.clientVersion})`],
                ["User-Agent", selectedRow.userAgent || "(空)"],
              ].map(([k, v]) => (
                <div key={k} className="grid grid-cols-3 gap-2 px-3.5 py-2.5">
                  <dt className="font-medium text-zinc-500">{k}</dt>
                  <dd className="col-span-2 break-all font-mono text-zinc-900">{v}</dd>
                </div>
              ))}
            </dl>

            <div className="flex flex-wrap gap-2 pt-2">
              <Button
                variant="outline"
                size="sm"
                onClick={() => {
                  applyDrillDown({ ip: selectedRow.clientIp });
                  setSelectedRow(null);
                }}
              >
                <Filter className="size-3.5" /> 筛选此 IP
              </Button>
              {selectedRow.watchCode && (
                <Button
                  variant="outline"
                  size="sm"
                  onClick={() => {
                    applyDrillDown({ watchCode: selectedRow.watchCode! });
                    setSelectedRow(null);
                  }}
                >
                  <Filter className="size-3.5" /> 筛选此观战码
                </Button>
              )}
              <Button
                variant="danger"
                size="sm"
                onClick={() => void quickBanIp(selectedRow.clientIp)}
              >
                <Ban className="size-3.5" /> 封禁此 IP (24h)
              </Button>
            </div>
          </div>
        )}
      </SideSheet>
    </div>
  );
}
