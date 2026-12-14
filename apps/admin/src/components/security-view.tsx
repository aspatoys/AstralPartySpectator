"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import { toast } from "sonner";
import { Plus, RefreshCw, Save, Shield, Trash2, Zap } from "lucide-react";
import { adminApi, type IpRule, type SecurityConfig } from "@/lib/api";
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
} from "@/components/ui/primitives";

export function SecurityView() {
  const [config, setConfig] = useState<SecurityConfig | null>(null);
  const [rules, setRules] = useState<IpRule[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);

  // Form states
  const [rateLimitEnabled, setRateLimitEnabled] = useState(false);
  const [rateLimitPerMinute, setRateLimitPerMinute] = useState("60");
  const [blockEmptyUa, setBlockEmptyUa] = useState(true);
  const [uaFilterEnabled, setUaFilterEnabled] = useState(true);
  const [keepAliveMode, setKeepAliveMode] = useState<"default" | "on" | "off">("default");
  const [keepAliveIdle, setKeepAliveIdle] = useState("45");

  // Add IP rule modal
  const [ruleOpen, setRuleOpen] = useState(false);
  const [ruleIp, setRuleIp] = useState("");
  const [ruleKind, setRuleKind] = useState<"ban" | "allow">("ban");
  const [ruleReason, setRuleReason] = useState("");
  const [ruleHours, setRuleHours] = useState("24");

  const [reloadKey, setReloadKey] = useState(0);

  const load = useCallback(() => {
    setLoading(true);
    setReloadKey((k) => k + 1);
  }, []);

  useEffect(() => {
    let active = true;
    Promise.all([adminApi.getSecurity(), adminApi.getIpRules()])
      .then(([sec, ipRules]) => {
        if (!active) return;
        setConfig(sec);
        setRules(ipRules);
        setRateLimitEnabled(sec.rateLimitEnabled);
        setRateLimitPerMinute(String(sec.rateLimitPerMinute));
        setBlockEmptyUa(sec.blockEmptyUa);
        setUaFilterEnabled(sec.uaFilterEnabled);
        setKeepAliveMode(
          sec.keepAliveEnabledOverride === null ? "default" : sec.keepAliveEnabledOverride ? "on" : "off",
        );
        setKeepAliveIdle(String(sec.effectiveKeepAliveIdleSeconds));
      })
      .catch((e: unknown) => {
        if (active) toast.error(e instanceof Error ? e.message : "加载安全配置失败");
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [reloadKey]);

  async function saveConfig() {
    setSaving(true);
    try {
      const next = await adminApi.updateSecurity({
        rateLimitEnabled,
        rateLimitPerMinute: Number(rateLimitPerMinute) || 60,
        blockEmptyUa,
        uaFilterEnabled,
        keepAliveEnabledOverride: keepAliveMode === "default" ? null : keepAliveMode === "on",
        keepAliveIdleSecondsOverride: keepAliveMode === "default" ? null : Number(keepAliveIdle) || 45,
      });
      setConfig(next);
      toast.success("安全与连接配置已保存并热生效");
    } catch (e) {
      toast.error(e instanceof Error ? e.message : "保存失败");
    } finally {
      setSaving(false);
    }
  }

  async function addIpRule(e: FormEvent) {
    e.preventDefault();
    try {
      await adminApi.upsertIpRule({
        ip: ruleIp.trim(),
        kind: ruleKind,
        reason: ruleReason.trim(),
        durationHours: ruleKind === "ban" && ruleHours.trim() ? Number(ruleHours) : null,
      });
      toast.success(`已添加 IP 规则 ${ruleIp.trim()}`);
      setRuleOpen(false);
      setRuleIp("");
      setRuleReason("");
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "添加失败");
    }
  }

  async function removeIpRule(ip: string) {
    try {
      await adminApi.removeIpRule(ip);
      toast.success(`已移除 IP ${ip}`);
      void load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "移除失败");
    }
  }

  const bans = rules.filter((r) => r.kind === "ban");
  const allows = rules.filter((r) => r.kind === "allow");

  return (
    <div className="space-y-6">
      <PageHeader
        title="安全防护与连接模式"
        description="精简实用的公开端访问控制（单 IP 限流、UA 过滤、IP 黑白名单），以及面向自部署场景的可选 TCP 保活长连接开关。"
        actions={
          <>
            <Button variant="outline" onClick={() => void load()} disabled={loading}>
              <RefreshCw className={`size-3.5 ${loading ? "animate-spin" : ""}`} />
              <span>刷新</span>
            </Button>
            <Button onClick={() => void saveConfig()} disabled={saving}>
              <Save className="size-3.5" />
              <span>{saving ? "保存中…" : "保存配置"}</span>
            </Button>
          </>
        }
      />

      <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        {/* Keep-Alive Connection Mode */}
        <Card>
          <CardHeader
            title="官方连接模式（短连接 / 可选长连接）"
            description="多人公共站推荐默认短连接；个人自部署可开启短时保活长连接显著降低查牌延迟。"
            action={
              <Badge variant={config?.effectiveKeepAliveEnabled ? "info" : "neutral"}>
                <Zap className="size-3" />
                {config?.effectiveKeepAliveEnabled
                  ? `生效中：长连接 (${config.effectiveKeepAliveIdleSeconds}s)`
                  : "生效中：无状态短连接"}
              </Badge>
            }
          />
          <div className="space-y-4 p-5 text-xs">
            <div className="space-y-1.5">
              <label className="font-medium text-zinc-700">保活策略</label>
              <select
                value={keepAliveMode}
                onChange={(e) => setKeepAliveMode(e.target.value as "default" | "on" | "off")}
                className="h-9 w-full rounded-xl border border-zinc-200 bg-white px-3 text-xs text-zinc-900"
              >
                <option value="default">跟随环境变量（SPECTATOR_KEEP_ALIVE_ENABLED）</option>
                <option value="off">强制无状态短连接（每次查完立刻退出并关闭 TCP）</option>
                <option value="on">启用短时保活长连接（空闲自动断连，断线自动重连）</option>
              </select>
            </div>

            <div className="space-y-1.5">
              <label className="font-medium text-zinc-700">长连接空闲断连时间（秒，10–300）</label>
              <Input
                type="number"
                min={10}
                max={300}
                disabled={keepAliveMode !== "on"}
                value={keepAliveIdle}
                onChange={(e) => setKeepAliveIdle(e.target.value)}
              />
              <p className="text-[11px] text-zinc-500">
                开启长连接后，空闲超过设定秒数会自动关闭 TCP 连接释放账号；若与客户端同时登录仍可能互踢，切回短连接会立即回收所有长连接。
              </p>
            </div>
          </div>
        </Card>

        {/* Rate limit & UA filter */}
        <Card>
          <CardHeader title="基础防护与限流" description="轻量级公开端护栏，修改后立即热生效" />
          <div className="divide-y divide-zinc-100 text-xs">
            <div className="flex items-center justify-between gap-4 px-5 py-3.5">
              <div>
                <div className="font-medium text-zinc-900">单 IP 滑动窗口限流</div>
                <div className="text-[11px] text-zinc-500">白名单 IP 豁免；与账号 1 秒节拍相互独立</div>
              </div>
              <Switch checked={rateLimitEnabled} onCheckedChange={setRateLimitEnabled} ariaLabel="开启单 IP 限流" />
            </div>

            <div className="flex items-center justify-between gap-4 px-5 py-3.5">
              <label htmlFor="rl-limit" className="font-medium text-zinc-900">
                每 IP 每分钟最大请求数 (1–600)
              </label>
              <Input
                id="rl-limit"
                type="number"
                min={1}
                max={600}
                disabled={!rateLimitEnabled}
                value={rateLimitPerMinute}
                onChange={(e) => setRateLimitPerMinute(e.target.value)}
                className="w-28 text-right font-mono"
              />
            </div>

            <div className="flex items-center justify-between gap-4 px-5 py-3.5">
              <div>
                <div className="font-medium text-zinc-900">拦截空 User-Agent</div>
                <div className="text-[11px] text-zinc-500">要求调用方携带可识别的 User-Agent</div>
              </div>
              <Switch checked={blockEmptyUa} onCheckedChange={setBlockEmptyUa} ariaLabel="拦截空 UA" />
            </div>

            <div className="flex items-center justify-between gap-4 px-5 py-3.5">
              <div>
                <div className="font-medium text-zinc-900">拦截常见扫描器 User-Agent</div>
                <div className="text-[11px] text-zinc-500">阻断 sqlmap、nikto、nmap、nuclei 等常见扫描特征</div>
              </div>
              <Switch checked={uaFilterEnabled} onCheckedChange={setUaFilterEnabled} ariaLabel="拦截扫描器 UA" />
            </div>
          </div>
        </Card>
      </div>

      {/* IP Rules */}
      <Card>
        <CardHeader
          title="IP 黑名单与白名单"
          description={`当前封禁 ${bans.length} 条 · 白名单 ${allows.length} 条`}
          action={
            <Button size="sm" onClick={() => setRuleOpen(true)}>
              <Plus className="size-3.5" /> 添加 IP 规则
            </Button>
          }
        />
        <div className="divide-y divide-zinc-100">
          {rules.length > 0 ? (
            rules.map((r) => (
              <div key={r.ip} className="flex flex-wrap items-center justify-between gap-3 px-5 py-3 text-xs">
                <div className="flex flex-wrap items-center gap-2.5">
                  <Shield className="size-3.5 text-zinc-400" />
                  <span className="font-mono font-semibold text-zinc-900">{r.ip}</span>
                  <Badge variant={r.kind === "ban" ? "danger" : "success"}>
                    {r.kind === "ban" ? "黑名单封禁" : "免限流白名单"}
                  </Badge>
                  {r.reason && <span className="text-zinc-600">{r.reason}</span>}
                </div>
                <div className="flex items-center gap-3 text-[11px] text-zinc-500">
                  {r.kind === "ban" && (
                    <span>{r.expiresUtc ? `过期：${formatDateTime(r.expiresUtc)}` : "永久有效"}</span>
                  )}
                  <span>命中 {r.hitCount} 次</span>
                  <Button size="sm" variant="ghost" onClick={() => void removeIpRule(r.ip)}>
                    <Trash2 className="size-3.5 text-rose-600" />
                  </Button>
                </div>
              </div>
            ))
          ) : (
            <div className="px-5 py-10 text-center text-xs text-zinc-400">暂无 IP 规则</div>
          )}
        </div>
      </Card>

      <ModalDialog
        open={ruleOpen}
        onOpenChange={setRuleOpen}
        title="添加 IP 规则"
        description="支持 IPv4 与 IPv6 地址，保存后立即生效。"
      >
        <form onSubmit={addIpRule} className="space-y-3.5">
          <div className="space-y-1">
            <label className="text-xs font-medium text-zinc-700">IP 地址</label>
            <Input value={ruleIp} onChange={(e) => setRuleIp(e.target.value)} placeholder="203.0.113.10" required />
          </div>
          <div className="grid grid-cols-2 gap-3">
            <div className="space-y-1">
              <label className="text-xs font-medium text-zinc-700">类型</label>
              <select
                value={ruleKind}
                onChange={(e) => setRuleKind(e.target.value as "ban" | "allow")}
                className="h-9 w-full rounded-xl border border-zinc-200 bg-white px-2.5 text-xs"
              >
                <option value="ban">黑名单封禁</option>
                <option value="allow">白名单放行</option>
              </select>
            </div>
            {ruleKind === "ban" && (
              <div className="space-y-1">
                <label className="text-xs font-medium text-zinc-700">封禁小时（留空永久）</label>
                <Input type="number" min={1} max={8760} value={ruleHours} onChange={(e) => setRuleHours(e.target.value)} />
              </div>
            )}
          </div>
          <div className="space-y-1">
            <label className="text-xs font-medium text-zinc-700">备注 / 原因</label>
            <Input value={ruleReason} onChange={(e) => setRuleReason(e.target.value)} placeholder="异常高频探测" />
          </div>
          <div className="flex justify-end gap-2 pt-2">
            <Button variant="outline" onClick={() => setRuleOpen(false)}>取消</Button>
            <Button type="submit">保存</Button>
          </div>
        </form>
      </ModalDialog>
    </div>
  );
}
