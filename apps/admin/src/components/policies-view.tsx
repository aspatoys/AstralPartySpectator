"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import { toast } from "sonner";
import { Edit3, Plus, RefreshCw, Trash2 } from "lucide-react";
import { adminApi, type ClientPolicy, type EndpointSwitch } from "@/lib/api";
import { formatDateTime } from "@/lib/cn";
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Input,
  ModalDialog,
  PageHeader,
  Switch,
  Tabs,
} from "@/components/ui/primitives";

export function PoliciesView() {
  const [endpoints, setEndpoints] = useState<EndpointSwitch[]>([]);
  const [clients, setClients] = useState<ClientPolicy[]>([]);
  const [loading, setLoading] = useState(true);

  const [editSwitch, setEditSwitch] = useState<EndpointSwitch | null>(null);
  const [swCode, setSwCode] = useState("503");
  const [swMessage, setSwMessage] = useState("");

  const [policyOpen, setPolicyOpen] = useState(false);
  const [pClient, setPClient] = useState("AstralParty.Toys");
  const [pVersion, setPVersion] = useState("");
  const [pBlocked, setPBlocked] = useState(false);
  const [pRateLimit, setPRateLimit] = useState("");
  const [pMessage, setPMessage] = useState("");
  const [pLatest, setPLatest] = useState("");
  const [pUrl, setPUrl] = useState("");

  const [reloadKey, setReloadKey] = useState(0);

  const load = useCallback(() => {
    setLoading(true);
    setReloadKey((k) => k + 1);
  }, []);

  useEffect(() => {
    let active = true;
    Promise.all([adminApi.getEndpoints(), adminApi.getClientPolicies()])
      .then(([eps, cls]) => {
        if (!active) return;
        setEndpoints(eps);
        setClients(cls);
      })
      .catch((e: unknown) => {
        if (active) toast.error(e instanceof Error ? e.message : "加载策略失败");
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [reloadKey]);

  async function toggleSwitch(sw: EndpointSwitch, enabled: boolean) {
    try {
      await adminApi.updateEndpoint(sw.key, {
        enabled,
        statusCode: sw.statusCode,
        message: sw.message,
      });
      toast.success(`${sw.label} 已${enabled ? "开启" : "关闭"}`);
      void load();
    } catch (e) {
      toast.error(e instanceof Error ? e.message : "保存失败");
    }
  }

  async function saveSwitchModal(e: FormEvent) {
    e.preventDefault();
    if (!editSwitch) return;
    try {
      await adminApi.updateEndpoint(editSwitch.key, {
        enabled: editSwitch.enabled,
        statusCode: Number(swCode),
        message: swMessage,
      });
      toast.success(`已更新 ${editSwitch.label} 的维护提示`);
      setEditSwitch(null);
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "保存失败");
    }
  }

  function openNewPolicy() {
    setPClient("AstralParty.Toys");
    setPVersion("");
    setPBlocked(false);
    setPRateLimit("");
    setPMessage("");
    setPLatest("");
    setPUrl("");
    setPolicyOpen(true);
  }

  function openEditPolicy(p: ClientPolicy) {
    setPClient(p.client);
    setPVersion(p.version);
    setPBlocked(p.blocked);
    setPRateLimit(p.rateLimitPerMinute ? String(p.rateLimitPerMinute) : "");
    setPMessage(p.upgradeMessage ?? "");
    setPLatest(p.latestVersion ?? "");
    setPUrl(p.upgradeUrl ?? "");
    setPolicyOpen(true);
  }

  async function saveClientPolicy(e: FormEvent) {
    e.preventDefault();
    try {
      await adminApi.upsertClientPolicy({
        client: pClient,
        version: pVersion.trim(),
        blocked: pBlocked,
        rateLimitPerMinute: pRateLimit.trim() ? Number(pRateLimit) : null,
        upgradeMessage: pMessage.trim() || null,
        latestVersion: pLatest.trim() || null,
        upgradeUrl: pUrl.trim() || null,
      });
      toast.success(`已保存 ${pClient} ${pVersion.trim()} 版本策略`);
      setPolicyOpen(false);
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "保存失败");
    }
  }

  async function deleteClientPolicy(p: ClientPolicy) {
    try {
      await adminApi.removeClientPolicy(p.client, p.version);
      toast.success(`已移除 ${p.client} ${p.version}`);
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "移除失败");
    }
  }

  return (
    <div className="space-y-6">
      <PageHeader
        title="运行开关与客户端版本策略"
        description="逐接口/页面独立控制公共端可用性（类似 Forge 运行开关），并按客户端版本下发限流、禁用或升级提示。"
        actions={
          <Button variant="outline" onClick={() => void load()} disabled={loading}>
            <RefreshCw className={`size-3.5 ${loading ? "animate-spin" : ""}`} />
            <span>刷新</span>
          </Button>
        }
      />

      <Tabs.Root defaultValue="endpoints" className="space-y-4">
        <Tabs.List className="inline-flex rounded-xl border border-zinc-200 bg-white p-1">
          <Tabs.Trigger
            value="endpoints"
            className="rounded-lg px-3.5 py-1.5 text-xs font-medium text-zinc-600 data-[state=active]:bg-zinc-900 data-[state=active]:text-white"
          >
            接口与网页开关 ({endpoints.length})
          </Tabs.Trigger>
          <Tabs.Trigger
            value="clients"
            className="rounded-lg px-3.5 py-1.5 text-xs font-medium text-zinc-600 data-[state=active]:bg-zinc-900 data-[state=active]:text-white"
          >
            客户端版本策略 ({clients.length})
          </Tabs.Trigger>
        </Tabs.List>

        <Tabs.Content value="endpoints">
          <Card>
            <CardHeader
              title="公共端逐项开关"
              description="关闭网页（/）只影响浏览器访问，不影响 HandViewerMod 直接调用 /query；所有改动 2 秒内自动生效。"
            />
            <div className="divide-y divide-zinc-100">
              {endpoints.map((sw) => (
                <div key={sw.key} className="flex flex-wrap items-center justify-between gap-4 px-5 py-3.5 text-xs">
                  <div className="min-w-0 space-y-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <Badge variant="neutral">{sw.group}</Badge>
                      <span className="font-semibold text-zinc-900">{sw.label}</span>
                      <span className="font-mono text-zinc-500">
                        {sw.method} {sw.path}
                      </span>
                      <Badge variant={sw.enabled ? "success" : "danger"}>
                        {sw.enabled ? "开启" : `已关闭 (${sw.statusCode})`}
                      </Badge>
                    </div>
                    <p className="truncate text-zinc-500">
                      关闭提示：{sw.message}
                    </p>
                  </div>

                  <div className="flex items-center gap-3">
                    <Button
                      size="sm"
                      variant="outline"
                      onClick={() => {
                        setEditSwitch(sw);
                        setSwCode(String(sw.statusCode));
                        setSwMessage(sw.message);
                      }}
                    >
                      <Edit3 className="size-3.5" /> 提示文案
                    </Button>
                    <Switch
                      checked={sw.enabled}
                      onCheckedChange={(v) => void toggleSwitch(sw, v)}
                      ariaLabel={`开关 ${sw.label}`}
                    />
                  </div>
                </div>
              ))}
            </div>
          </Card>
        </Tabs.Content>

        <Tabs.Content value="clients">
          <Card>
            <CardHeader
              title="Mod 客户端版本策略"
              description="针对特定版本设置封禁、每 IP 附加限流或通过响应头下发非强制升级提示。"
              action={
                <Button size="sm" onClick={openNewPolicy}>
                  <Plus className="size-3.5" /> 新增规则
                </Button>
              }
            />
            <div className="divide-y divide-zinc-100">
              {clients.length > 0 ? (
                clients.map((p) => (
                  <div key={`${p.client}:${p.version}`} className="flex flex-wrap items-center justify-between gap-3 px-5 py-3.5 text-xs">
                    <div className="space-y-1">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="font-semibold text-zinc-900">{p.client}</span>
                        <span className="rounded bg-zinc-100 px-1.5 py-0.5 font-mono text-zinc-700">{p.version}</span>
                        {p.blocked ? <Badge variant="danger">已封禁 (403)</Badge> : <Badge variant="success">允许访问</Badge>}
                        {p.rateLimitPerMinute && <Badge variant="warning">限流 {p.rateLimitPerMinute}/分</Badge>}
                        {p.latestVersion && <Badge variant="info">推荐 {p.latestVersion}</Badge>}
                      </div>
                      {(p.upgradeMessage || p.upgradeUrl) && (
                        <div className="text-zinc-500">
                          {p.upgradeMessage} {p.upgradeUrl ? `(${p.upgradeUrl})` : ""}
                        </div>
                      )}
                      <div className="text-[11px] text-zinc-400">更新于 {formatDateTime(p.updatedUtc)}</div>
                    </div>

                    <div className="flex items-center gap-2">
                      <Button size="sm" variant="outline" onClick={() => openEditPolicy(p)}>
                        <Edit3 className="size-3.5" /> 编辑
                      </Button>
                      <Button size="sm" variant="ghost" onClick={() => void deleteClientPolicy(p)}>
                        <Trash2 className="size-3.5 text-rose-600" />
                      </Button>
                    </div>
                  </div>
                ))
              ) : (
                <div className="px-5 py-10 text-center text-xs text-zinc-400">
                  暂无客户端版本策略，点击右上角「新增规则」添加。
                </div>
              )}
            </div>
          </Card>
        </Tabs.Content>
      </Tabs.Root>

      {/* Edit Switch Message Dialog */}
      <ModalDialog
        open={editSwitch !== null}
        onOpenChange={(o) => !o && setEditSwitch(null)}
        title={`编辑关闭响应 · ${editSwitch?.label ?? ""}`}
        description="页面类开关支持 HTML 标签；API 类开关将以 JSON message 字段返回。"
      >
        <form onSubmit={saveSwitchModal} className="space-y-4">
          <div className="space-y-1.5">
            <label className="text-xs font-medium text-zinc-700">HTTP 状态码 (400–599)</label>
            <Input type="number" min={400} max={599} value={swCode} onChange={(e) => setSwCode(e.target.value)} required />
          </div>
          <div className="space-y-1.5">
            <label className="text-xs font-medium text-zinc-700">提示内容</label>
            <textarea
              rows={4}
              value={swMessage}
              onChange={(e) => setSwMessage(e.target.value)}
              required
              className="w-full rounded-xl border border-zinc-200 p-3 text-xs text-zinc-900 focus:border-zinc-900 focus:outline-none"
            />
          </div>
          <div className="flex justify-end gap-2">
            <Button variant="outline" onClick={() => setEditSwitch(null)}>取消</Button>
            <Button type="submit">保存</Button>
          </div>
        </form>
      </ModalDialog>

      {/* Client Policy Dialog */}
      <ModalDialog
        open={policyOpen}
        onOpenChange={setPolicyOpen}
        title="配置客户端版本策略"
        description="版本号需为 3 或 4 段数字（如 1.0.7）。"
      >
        <form onSubmit={saveClientPolicy} className="space-y-3.5">
          <div className="grid grid-cols-2 gap-3">
            <div className="space-y-1">
              <label className="text-xs font-medium text-zinc-700">客户端</label>
              <select
                value={pClient}
                onChange={(e) => setPClient(e.target.value)}
                className="h-9 w-full rounded-xl border border-zinc-200 bg-white px-2.5 text-xs"
              >
                <option value="AstralParty.Toys">AstralParty.Toys</option>
                <option value="HandViewerMod">HandViewerMod</option>
              </select>
            </div>
            <div className="space-y-1">
              <label className="text-xs font-medium text-zinc-700">版本号</label>
              <Input value={pVersion} onChange={(e) => setPVersion(e.target.value)} placeholder="1.0.7" required />
            </div>
          </div>

          <div className="flex items-center justify-between rounded-xl border border-zinc-200 px-3.5 py-2.5">
            <div>
              <div className="text-xs font-medium text-zinc-900">封禁此版本</div>
              <div className="text-[11px] text-zinc-500">开启后返回 HTTP 403 client_version_blocked</div>
            </div>
            <Switch checked={pBlocked} onCheckedChange={setPBlocked} ariaLabel="封禁此版本" />
          </div>

          <div className="grid grid-cols-2 gap-3">
            <div className="space-y-1">
              <label className="text-xs font-medium text-zinc-700">每分钟限流（可选，1–600）</label>
              <Input type="number" min={1} max={600} value={pRateLimit} onChange={(e) => setPRateLimit(e.target.value)} placeholder="留空不限" />
            </div>
            <div className="space-y-1">
              <label className="text-xs font-medium text-zinc-700">推荐最新版本（可选）</label>
              <Input value={pLatest} onChange={(e) => setPLatest(e.target.value)} placeholder="1.1.0" />
            </div>
          </div>

          <div className="space-y-1">
            <label className="text-xs font-medium text-zinc-700">升级提示文案（可选）</label>
            <Input value={pMessage} onChange={(e) => setPMessage(e.target.value)} placeholder="建议升级至最新版本以获得更好体验" />
          </div>

          <div className="space-y-1">
            <label className="text-xs font-medium text-zinc-700">HTTPS 下载链接（可选）</label>
            <Input type="url" value={pUrl} onChange={(e) => setPUrl(e.target.value)} placeholder="https://forge.hiynet.com/mods/HandViewerMod" />
          </div>

          <div className="flex justify-end gap-2 pt-2">
            <Button variant="outline" onClick={() => setPolicyOpen(false)}>取消</Button>
            <Button type="submit">保存策略</Button>
          </div>
        </form>
      </ModalDialog>
    </div>
  );
}
