"use client";

import { useCallback, useEffect, useState } from "react";
import { toast } from "sonner";
import { Database, ExternalLink, RefreshCw, Server } from "lucide-react";
import { adminApi, type SystemOverview } from "@/lib/api";
import { formatBytes, formatDateTime, formatDuration, formatNumber } from "@/lib/cn";
import { Badge, Button, Card, CardHeader, PageHeader } from "@/components/ui/primitives";

export function SystemView() {
  const [data, setData] = useState<SystemOverview | null>(null);
  const [loading, setLoading] = useState(true);

  const [reloadKey, setReloadKey] = useState(0);

  const load = useCallback(() => {
    setLoading(true);
    setReloadKey((k) => k + 1);
  }, []);

  useEffect(() => {
    let active = true;
    adminApi
      .getSystem()
      .then((res) => {
        if (active) setData(res);
      })
      .catch((e: unknown) => {
        if (active) toast.error(e instanceof Error ? e.message : "加载系统信息失败");
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [reloadKey]);

  return (
    <div className="space-y-6">
      <PageHeader
        title="系统与存储诊断"
        description="查看公共端协议程序集、卡牌/角色配表、SQLite 审计库容量及运行环境。"
        actions={
          <Button variant="outline" onClick={() => void load()} disabled={loading}>
            <RefreshCw className={`size-3.5 ${loading ? "animate-spin" : ""}`} />
            <span>刷新</span>
          </Button>
        }
      />

      <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        <Card>
          <CardHeader
            title="公共端 API (Spectator.Api)"
            description="负责游戏协议解析、TCP 会话与查手牌接口"
            action={
              <Badge variant={data?.publicApiOnline ? "success" : "danger"}>
                {data?.publicApiOnline ? "在线" : "不可达"}
              </Badge>
            }
          />
          <dl className="divide-y divide-zinc-100 text-xs">
            {[
              ["服务标识", data?.publicApi?.service ?? "—"],
              ["运行时", data?.publicApi?.framework ?? "—"],
              ["运行时长", data?.publicApi ? formatDuration(data.publicApi.uptimeSeconds) : "—"],
              ["协议程序集已加载", data?.publicApi?.protocolLoaded ? "是" : "按需加载中"],
              ["协议版本 / MVID", data?.publicApi?.protocolMvid ? `${data.publicApi.protocolAssemblyVersion ?? ""} (${data.publicApi.protocolMvid.slice(0, 8)}…)` : "—"],
              ["卡牌 / 角色配表", data?.publicApi ? `${formatNumber(data.publicApi.cardCount)} 张卡牌 · ${formatNumber(data.publicApi.heroCount)} 名角色` : "—"],
              ["活跃长连接会话", data?.publicApi ? `${data.publicApi.activeKeepAliveSessions} 条 (${data.publicApi.keepAliveEnabled ? "已启用" : "未启用"})` : "—"],
            ].map(([k, v]) => (
              <div key={k} className="grid grid-cols-3 gap-2 px-5 py-3">
                <dt className="text-zinc-500">{k}</dt>
                <dd className="col-span-2 font-mono text-zinc-900">{v}</dd>
              </div>
            ))}
          </dl>
        </Card>

        <Card>
          <CardHeader
            title="管理端 API 与 SQLite 审计库"
            description="轻量无协议加载，直接聚合读取 analytics.db"
            action={
              <a
                href="/scalar/v1"
                target="_blank"
                rel="noreferrer"
                className="inline-flex items-center gap-1 text-xs font-medium text-zinc-600 hover:text-zinc-900"
              >
                <Server className="size-3.5" />
                <span>Scalar</span>
                <ExternalLink className="size-3" />
              </a>
            }
          />
          <dl className="divide-y divide-zinc-100 text-xs">
            {[
              ["管理服务", data?.admin.service ?? "—"],
              ["运行时", data?.admin.framework ?? "—"],
              ["启动时间", formatDateTime(data?.admin.startedAtUtc)],
              ["审计库总行数", formatNumber(data?.analytics.totalStoredRows)],
              ["审计库体积", data ? formatBytes(data.analytics.databaseBytes) : "—"],
              ["保留周期", data ? (data.analytics.retentionDays === 0 ? "永久保留" : `${data.analytics.retentionDays} 天`) : "—"],
              ["队列状态", data ? `容量 ${data.analytics.queueCapacity} · 丢弃 ${data.analytics.droppedCount} · 失败 ${data.analytics.writeFailures}` : "—"],
            ].map(([k, v]) => (
              <div key={k} className="grid grid-cols-3 gap-2 px-5 py-3">
                <dt className="flex items-center gap-1.5 text-zinc-500">
                  {k.includes("审计库") && <Database className="size-3 text-zinc-400" />}
                  {k}
                </dt>
                <dd className="col-span-2 font-mono text-zinc-900">{v}</dd>
              </div>
            ))}
          </dl>
        </Card>
      </div>
    </div>
  );
}
