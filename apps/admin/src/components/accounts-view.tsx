"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import { toast } from "sonner";
import {
  AlertTriangle,
  CheckCircle2,
  KeyRound,
  Loader2,
  Play,
  Plus,
  RefreshCw,
  Trash2,
  Upload,
  Wrench,
} from "lucide-react";
import { adminApi, type AccountPoolSummary, type AccountStatus } from "@/lib/api";
import { formatDateTime, formatNumber } from "@/lib/cn";
import {
  Badge,
  Button,
  Card,
  CardHeader,
  Input,
  ModalDialog,
  PageHeader,
  Switch,
} from "@/components/ui/primitives";

export function AccountsView() {
  const [pool, setPool] = useState<AccountPoolSummary | null>(null);
  const [loading, setLoading] = useState(true);
  const [testingId, setTestingId] = useState<string | null>(null);

  // Modals
  const [createOpen, setCreateOpen] = useState(false);
  const [newId, setNewId] = useState("");
  const [newLabel, setNewLabel] = useState("");

  const [uploadTarget, setUploadTarget] = useState<AccountStatus | null>(null);
  const [credFile, setCredFile] = useState<File | null>(null);
  const [uploading, setUploading] = useState(false);

  const [syncTarget, setSyncTarget] = useState<AccountStatus | null>(null);
  const [syncV1, setSyncV1] = useState("2");
  const [syncV2, setSyncV2] = useState("0");

  const [reloadKey, setReloadKey] = useState(0);

  const load = useCallback(() => {
    setLoading(true);
    setReloadKey((k) => k + 1);
  }, []);

  useEffect(() => {
    let active = true;
    adminApi
      .getAccounts()
      .then((data) => {
        if (active) setPool(data);
      })
      .catch((e: unknown) => {
        if (active) toast.error(e instanceof Error ? e.message : "加载账号池失败");
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [reloadKey]);

  async function handleCreate(e: FormEvent) {
    e.preventDefault();
    try {
      await adminApi.createAccount(newId.trim(), newLabel.trim());
      toast.success(`已创建账号 ${newId.trim()}`);
      setCreateOpen(false);
      setNewId("");
      setNewLabel("");
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "创建失败");
    }
  }

  async function handleToggle(acc: AccountStatus, enabled: boolean) {
    try {
      await adminApi.updateAccount(acc.id, { enabled });
      toast.success(`${acc.label} 已${enabled ? "启用" : "停用"}`);
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "更新失败");
    }
  }

  async function handleDelete(acc: AccountStatus) {
    if (!window.confirm(`确定删除账号「${acc.label} (${acc.id})」及其凭据文件吗？`)) return;
    try {
      await adminApi.deleteAccount(acc.id);
      toast.success(`已删除账号 ${acc.id}`);
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "删除失败");
    }
  }

  async function handleUpload(e: FormEvent) {
    e.preventDefault();
    if (!uploadTarget || !credFile) return;
    setUploading(true);
    try {
      const fd = new FormData();
      fd.append("credential", credFile);
      await adminApi.uploadAccountCredentials(uploadTarget.id, fd);
      toast.success(`已热更新 ${uploadTarget.label} 的凭据`);
      setUploadTarget(null);
      setCredFile(null);
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "上传失败");
    } finally {
      setUploading(false);
    }
  }

  async function handleTest(acc: AccountStatus) {
    setTestingId(acc.id);
    try {
      const res = await adminApi.testAccount(acc.id);
      if (res.ok) toast.success(res.message);
      else toast.error(res.message);
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "测试失败");
    } finally {
      setTestingId(null);
    }
  }

  async function handleSyncVersion(e: FormEvent) {
    e.preventDefault();
    if (!syncTarget) return;
    try {
      await adminApi.syncResourceVersion(syncTarget.id, Number(syncV1), Number(syncV2));
      toast.success(`已同步 ${syncTarget.label} 资源版本至 ${syncV1}.${syncV2}`);
      setSyncTarget(null);
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "同步失败");
    }
  }

  return (
    <div className="space-y-6">
      <PageHeader
        title="官方账号池"
        description="支持国服（China）与国际服（Abroad）凭据。上传由 AccountCredentialMod 导出的 account.json 即可自动识别区服并热更新，无需重启；使用前请关闭同账号游戏客户端避免互踢。"
        actions={
          <>
            <Button variant="outline" onClick={() => void load()} disabled={loading}>
              <RefreshCw className={`size-3.5 ${loading ? "animate-spin" : ""}`} />
              <span>刷新</span>
            </Button>
            <Button onClick={() => setCreateOpen(true)}>
              <Plus className="size-3.5" />
              <span>新增账号</span>
            </Button>
          </>
        }
      />

      {pool && (pool.observedServerVersion1 > 0 || pool.observedServerVersion2 > 0) && (
        <div className="flex items-center gap-2.5 rounded-2xl border border-amber-300 bg-amber-50 px-5 py-3.5 text-xs text-amber-950">
          <AlertTriangle className="size-4 shrink-0 text-amber-600" />
          <span>
            最近观测到官方服务器资源版本为{" "}
            <strong className="font-mono">
              {pool.observedServerVersion1}.{pool.observedServerVersion2}
            </strong>
            ，请对版本落后的账号点击「同步版本」或重新上传最新凭据。
          </span>
        </div>
      )}

      {pool && (
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
          <Card className="px-4 py-3.5">
            <div className="text-[11px] text-zinc-500">可用账号 / 总计</div>
            <div className="mt-1 font-mono text-xl font-semibold text-zinc-900">
              {pool.availableAccounts} / {pool.totalAccounts}
            </div>
          </Card>
          <Card className="px-4 py-3.5">
            <div className="text-[11px] text-zinc-500">连接模式</div>
            <div className="mt-1 flex items-center gap-2">
              <span className="text-sm font-semibold text-zinc-900">
                {pool.keepAliveEnabled ? "短时保活长连接" : "无状态短连接"}
              </span>
              {pool.keepAliveEnabled && (
                <Badge variant="info">空闲 {pool.keepAliveIdleSeconds}s 自动断连</Badge>
              )}
            </div>
          </Card>
          <Card className="px-4 py-3.5">
            <div className="text-[11px] text-zinc-500">凭据导出方式</div>
            <div className="mt-1 text-xs text-zinc-600">
              启用 <code className="rounded bg-zinc-100 px-1 py-0.5">AccountCredentialMod</code> 导出{" "}
              <code className="rounded bg-zinc-100 px-1 py-0.5">account.json</code>
            </div>
          </Card>
        </div>
      )}

      <Card>
        <CardHeader title="账号列表" description="各账号独立串行闸门与 1 秒冷却节拍，多账号可自动并行与故障转移" />
        <div className="divide-y divide-zinc-100">
          {pool?.accounts.map((acc) => {
            const staleVersion =
              (acc.serverVersion1 > 0 && acc.serverVersion1 > acc.acceptedVersion1) ||
              (acc.serverVersion2 > 0 && acc.serverVersion2 > acc.acceptedVersion2);
            return (
              <div key={acc.id} className="flex flex-col gap-4 px-5 py-4 lg:flex-row lg:items-center lg:justify-between">
                <div className="min-w-0 space-y-1.5">
                  <div className="flex flex-wrap items-center gap-2">
                    <KeyRound className="size-4 text-zinc-400" aria-hidden="true" />
                    <span className="text-sm font-semibold text-zinc-900">{acc.label}</span>
                    <span className="rounded bg-zinc-100 px-1.5 py-0.5 font-mono text-[11px] text-zinc-600">
                      {acc.id}
                    </span>
                    {acc.region && (
                      <Badge variant={acc.region === "abroad" ? "info" : "neutral"}>
                        {acc.region === "abroad" ? "国际服 (INT)" : "国服 (CN)"}
                      </Badge>
                    )}
                    <Badge variant={acc.isAvailable ? "success" : acc.tokenExpired && !acc.keepAliveConnected ? "danger" : acc.hasCredentials ? "warning" : "neutral"}>
                      {acc.isAvailable ? (
                        <>
                          <CheckCircle2 className="size-3" /> 就绪可用
                        </>
                      ) : !acc.hasCredentials ? (
                        "待上传凭据"
                      ) : !acc.enabled ? (
                        "已停用"
                      ) : acc.tokenExpired && !acc.keepAliveConnected ? (
                        "凭据已过期"
                      ) : (
                        "冷却中"
                      )}
                    </Badge>
                    {acc.keepAliveConnected && <Badge variant="info">长连接已建立</Badge>}
                    {acc.inFlight > 0 && <Badge variant="info">查询中 ({acc.inFlight})</Badge>}
                    {staleVersion && <Badge variant="danger">资源版本落后</Badge>}
                    {acc.tokenExpiresUtc && !acc.tokenExpired && (
                      <Badge variant="warning">JWT 有效至 {formatDateTime(acc.tokenExpiresUtc)}</Badge>
                    )}
                    {acc.tokenExpired && acc.keepAliveConnected && (
                      <Badge variant="warning">JWT 已过期（长连维持中）</Badge>
                    )}
                  </div>

                  <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-zinc-500">
                    <span>服务器：{acc.host ? `${acc.host}:${acc.port}` : "—"}</span>
                    <span>
                      资源版本：<strong className="font-mono text-zinc-700">{acc.acceptedVersion1}.{acc.acceptedVersion2}</strong>
                    </span>
                    <span>
                      成功/失败/被踢：<strong className="font-mono text-zinc-700">{formatNumber(acc.successCount)} / {formatNumber(acc.failureCount)} / {formatNumber(acc.kickCount)}</strong>
                    </span>
                    <span>最近成功：{formatDateTime(acc.lastSuccessUtc)}</span>
                  </div>

                  {acc.lastError && (
                    <div className="text-xs text-rose-600">
                      最近错误：<span className="font-mono">{acc.lastError}</span>
                      {acc.cooldownUntilUtc && ` · 冷却至 ${formatDateTime(acc.cooldownUntilUtc)}`}
                    </div>
                  )}
                </div>

                <div className="flex flex-wrap items-center gap-2">
                  <Switch
                    checked={acc.enabled}
                    onCheckedChange={(v) => void handleToggle(acc, v)}
                    ariaLabel={`启用或停用账号 ${acc.label}`}
                  />
                  <Button
                    size="sm"
                    variant="outline"
                    onClick={() => {
                      setUploadTarget(acc);
                      setCredFile(null);
                    }}
                  >
                    <Upload className="size-3.5" /> 上传凭据
                  </Button>
                  <Button
                    size="sm"
                    variant="outline"
                    disabled={!acc.hasCredentials || testingId === acc.id}
                    onClick={() => void handleTest(acc)}
                  >
                    {testingId === acc.id ? (
                      <Loader2 className="size-3.5 animate-spin" />
                    ) : (
                      <Play className="size-3.5" />
                    )}
                    测试登录
                  </Button>
                  <Button
                    size="sm"
                    variant="outline"
                    disabled={!acc.hasCredentials}
                    onClick={() => {
                      setSyncTarget(acc);
                      setSyncV1(String(acc.serverVersion1 > 0 ? acc.serverVersion1 : acc.acceptedVersion1));
                      setSyncV2(String(acc.serverVersion2 > 0 ? acc.serverVersion2 : acc.acceptedVersion2));
                    }}
                  >
                    <Wrench className="size-3.5" /> 同步版本
                  </Button>
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={(pool?.totalAccounts ?? 0) <= 1}
                    onClick={() => void handleDelete(acc)}
                    aria-label={`删除账号 ${acc.label}`}
                  >
                    <Trash2 className="size-3.5 text-rose-600" />
                  </Button>
                </div>
              </div>
            );
          })}
        </div>
      </Card>

      {/* Create Dialog */}
      <ModalDialog
        open={createOpen}
        onOpenChange={setCreateOpen}
        title="新增查询账号"
        description="账号 ID 仅支持字母、数字、下划线和短横线（1–32 字符）。"
      >
        <form onSubmit={handleCreate} className="space-y-4">
          <div className="space-y-1.5">
            <label className="text-xs font-medium text-zinc-700">账号 ID</label>
            <Input value={newId} onChange={(e) => setNewId(e.target.value)} placeholder="例如 acc-2" required />
          </div>
          <div className="space-y-1.5">
            <label className="text-xs font-medium text-zinc-700">显示名称</label>
            <Input value={newLabel} onChange={(e) => setNewLabel(e.target.value)} placeholder="例如 备用查牌号 2" />
          </div>
          <div className="flex justify-end gap-2 pt-2">
            <Button variant="outline" onClick={() => setCreateOpen(false)}>取消</Button>
            <Button type="submit">创建</Button>
          </div>
        </form>
      </ModalDialog>

      {/* Upload Credential Dialog */}
      <ModalDialog
        open={uploadTarget !== null}
        onOpenChange={(o) => !o && setUploadTarget(null)}
        title={`上传凭据 · ${uploadTarget?.label ?? ""}`}
        description="选择由 AccountCredentialMod 导出的 account.json 文件（最大 128 KB），上传后立即生效。"
      >
        <form onSubmit={handleUpload} className="space-y-4">
          <label className="flex cursor-pointer flex-col items-center justify-center rounded-xl border-2 border-dashed border-zinc-300 bg-zinc-50 px-4 py-8 text-center transition-colors hover:border-zinc-500">
            <Upload className="size-6 text-zinc-400" />
            <span className="mt-2 text-xs font-medium text-zinc-700">
              {credFile ? credFile.name : "点击选择 account.json"}
            </span>
            <span className="mt-1 text-[11px] text-zinc-400">明文凭据仅存服务端，不回显、不入日志</span>
            <input
              type="file"
              accept=".json,application/json"
              className="hidden"
              onChange={(e) => setCredFile(e.target.files?.[0] ?? null)}
            />
          </label>
          <div className="flex justify-end gap-2">
            <Button variant="outline" onClick={() => setUploadTarget(null)}>取消</Button>
            <Button type="submit" disabled={!credFile || uploading}>
              {uploading ? "上传中…" : "确认上传"}
            </Button>
          </div>
        </form>
      </ModalDialog>

      {/* Sync Resource Version Dialog */}
      <ModalDialog
        open={syncTarget !== null}
        onOpenChange={(o) => !o && setSyncTarget(null)}
        title={`同步资源版本 · ${syncTarget?.label ?? ""}`}
        description="游戏热更后服务端帧头 VER1/VER2 会升高，同步后立即解除版本拒绝。"
      >
        <form onSubmit={handleSyncVersion} className="space-y-4">
          <div className="grid grid-cols-2 gap-3">
            <div className="space-y-1.5">
              <label className="text-xs font-medium text-zinc-700">Version 1 (0–255)</label>
              <Input type="number" min={0} max={255} value={syncV1} onChange={(e) => setSyncV1(e.target.value)} required />
            </div>
            <div className="space-y-1.5">
              <label className="text-xs font-medium text-zinc-700">Version 2 (0–255)</label>
              <Input type="number" min={0} max={255} value={syncV2} onChange={(e) => setSyncV2(e.target.value)} required />
            </div>
          </div>
          <div className="flex justify-end gap-2">
            <Button variant="outline" onClick={() => setSyncTarget(null)}>取消</Button>
            <Button type="submit">保存并重载</Button>
          </div>
        </form>
      </ModalDialog>
    </div>
  );
}
