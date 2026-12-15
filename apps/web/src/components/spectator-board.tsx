"use client";

import { useEffect, useState, type FormEvent } from "react";
import { toast } from "sonner";
import {
  AlertCircle,
  CheckCircle2,
  Coins,
  Copy,
  EyeOff,
  Heart,
  Loader2,
  RefreshCw,
  Search,
  Shield,
  Sparkles,
  Swords,
} from "lucide-react";
import type { HandCard, PlayerHand, PublicSystemStatus, QueryErrorPayload, ServerRegion, SpectatorSnapshot } from "@/lib/types";
import { DEMO_SNAPSHOT } from "@/lib/demo-data";
import { getCardArtUrl, getHeroArtUrl, HERO_DATABASE } from "@/lib/heroes";
import { CardDetailDialog } from "@/components/card-detail-dialog";

interface GroupedCard {
  key: string;
  card: HandCard;
  count: number;
}

function groupHandCards(cards: HandCard[]): GroupedCard[] {
  const map = new Map<string, GroupedCard>();
  for (const card of cards) {
    const key = `${card.cardId}|${card.battleCost}|${card.purifyNum ?? 0}|${card.isTemp ? 1 : 0}`;
    const existing = map.get(key);
    if (existing) existing.count += 1;
    else map.set(key, { key, card, count: 1 });
  }
  return Array.from(map.values());
}

export function SpectatorBoard() {
  const [watchCode, setWatchCode] = useState("");
  const [region, setRegion] = useState<ServerRegion>("china");
  const [status, setStatus] = useState<PublicSystemStatus | null>(null);
  const [snapshot, setSnapshot] = useState<SpectatorSnapshot | null>(null);
  const [isDemo, setIsDemo] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [cacheHit, setCacheHit] = useState<boolean | null>(null);
  const [elapsedMs, setElapsedMs] = useState<number | null>(null);
  const [inspectCard, setInspectCard] = useState<{ card: HandCard; count: number } | null>(null);

  useEffect(() => {
    let active = true;
    fetch("/api/system", { cache: "no-store" })
      .then((res) => (res.ok ? res.json() : null))
      .then((data: PublicSystemStatus | null) => {
        if (active && data) setStatus(data);
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, []);

  async function runQuery(codeInput?: string) {
    const code = (codeInput ?? watchCode).trim();
    if (!code || loading) return;

    setLoading(true);
    setError(null);
    setIsDemo(false);
    const start = performance.now();

    try {
      const qs = new URLSearchParams({ id: code });
      if (region === "abroad") qs.set("region", "abroad");
      const res = await fetch(`/query?${qs.toString()}`, { cache: "no-store" });
      const elapsed = Math.round(performance.now() - start);
      const body = await res.json().catch(() => null);

      if (!res.ok) {
        const errBody = body as QueryErrorPayload | null;
        const msg = errBody?.serverMessage || errBody?.message || `请求失败（HTTP ${res.status}）`;
        setError(msg);
        setSnapshot(null);
        setElapsedMs(elapsed);
        toast.error(msg);
        return;
      }

      setSnapshot(body as SpectatorSnapshot);
      setCacheHit(res.headers.get("X-Spectator-Cache") === "HIT");
      setElapsedMs(elapsed);
      toast.success("已同步最新手牌快照");
    } catch {
      const msg = "无法连接观战服务，请稍后重试。";
      setError(msg);
      toast.error(msg);
    } finally {
      setLoading(false);
    }
  }

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    void runQuery();
  }

  function loadDemo() {
    setError(null);
    setIsDemo(true);
    setCacheHit(null);
    setElapsedMs(null);
    setSnapshot({ ...DEMO_SNAPSHOT, sampledUtc: new Date().toISOString() });
  }

  function copyJson() {
    if (!snapshot) return;
    navigator.clipboard
      .writeText(JSON.stringify(snapshot, null, 2))
      .then(() => toast.success("已复制快照 JSON"))
      .catch(() => toast.error("复制失败"));
  }

  const regionStatus = status?.regions?.[region];
  const ready = regionStatus ? regionStatus.ready : status?.ready ?? false;
  const availableAccounts = regionStatus ? regionStatus.availableAccounts : status?.availableAccounts ?? 0;
  const totalAccounts = regionStatus ? regionStatus.totalAccounts : status?.totalAccounts ?? 0;

  return (
    <div className="space-y-6">
      {/* Query Hero Card */}
      <section className="rounded-2xl border border-zinc-200/90 bg-white p-6 shadow-xs">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <h1 className="text-xl font-semibold tracking-tight text-zinc-900">
              官方 PVE 观战手牌查询
            </h1>
            <p className="mt-1 text-sm text-zinc-500">
              输入对局观战码即可一次性拉取四名玩家当前公开属性与手牌，支持国服与国际服查询及 HandViewerMod 同款接口。
            </p>
          </div>

          {status && (
            <div className="inline-flex items-center gap-2 rounded-full border border-zinc-200 bg-zinc-50 px-3 py-1 text-xs">
              <span
                className={`size-2 rounded-full ${ready ? "bg-emerald-500" : "bg-amber-500"}`}
                aria-hidden="true"
              />
              <span className="font-medium text-zinc-700">
                {region === "abroad" ? "国际服" : "国服"} · {ready ? "服务就绪" : "暂无可用账号"}
              </span>
              <span className="font-mono text-zinc-400">
                {availableAccounts}/{totalAccounts}
              </span>
            </div>
          )}
        </div>

        <form onSubmit={onSubmit} className="mt-5 flex flex-col gap-2.5 sm:flex-row">
          <div
            role="group"
            aria-label="选择游戏区服"
            className="inline-flex h-11 shrink-0 items-center rounded-xl border border-zinc-200 bg-zinc-50 p-1"
          >
            {(
              [
                { value: "china", label: "国服" },
                { value: "abroad", label: "国际服" },
              ] as const
            ).map((opt) => (
              <button
                key={opt.value}
                type="button"
                aria-pressed={region === opt.value}
                onClick={() => setRegion(opt.value)}
                className={`h-9 rounded-lg px-3.5 text-xs font-medium transition-colors ${
                  region === opt.value
                    ? "bg-white text-zinc-900 shadow-xs"
                    : "text-zinc-500 hover:text-zinc-900"
                }`}
              >
                {opt.label}
              </button>
            ))}
          </div>

          <div className="relative flex-1">
            <Search
              className="pointer-events-none absolute top-1/2 left-3.5 size-4 -translate-y-1/2 text-zinc-400"
              aria-hidden="true"
            />
            <input
              type="text"
              value={watchCode}
              onChange={(e) => setWatchCode(e.target.value)}
              placeholder="输入 PVE 观战码，例如 C15782F"
              autoComplete="off"
              spellCheck={false}
              maxLength={128}
              className="h-11 w-full rounded-xl border border-zinc-300 bg-white pr-4 pl-10 font-mono text-sm text-zinc-900 placeholder:font-sans placeholder:text-zinc-400 focus:border-zinc-900 focus:outline-none"
            />
          </div>

          <div className="flex gap-2">
            <button
              type="submit"
              disabled={loading || !watchCode.trim()}
              className="inline-flex h-11 items-center justify-center gap-2 rounded-xl bg-zinc-900 px-5 text-sm font-medium text-white transition-colors hover:bg-zinc-800 disabled:cursor-not-allowed disabled:opacity-50"
            >
              {loading ? (
                <>
                  <Loader2 className="size-4 animate-spin" aria-hidden="true" />
                  <span>查询中…</span>
                </>
              ) : (
                <>
                  <Search className="size-4" aria-hidden="true" />
                  <span>立即查牌</span>
                </>
              )}
            </button>

            <button
              type="button"
              onClick={loadDemo}
              className="inline-flex h-11 items-center justify-center gap-1.5 rounded-xl border border-zinc-200 bg-white px-4 text-sm font-medium text-zinc-700 transition-colors hover:bg-zinc-50"
            >
              <Sparkles className="size-4 text-amber-500" aria-hidden="true" />
              <span>示例</span>
            </button>
          </div>
        </form>

        {error && (
          <div
            role="alert"
            className="mt-4 flex items-start gap-2.5 rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-800"
          >
            <AlertCircle className="mt-0.5 size-4 shrink-0 text-rose-600" aria-hidden="true" />
            <div>
              <div className="font-medium">查询未完成</div>
              <div className="mt-0.5 text-rose-700">{error}</div>
            </div>
          </div>
        )}
      </section>

      {/* Snapshot Metadata Bar */}
      {snapshot && (
        <section className="space-y-4">
          <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-zinc-200 bg-white px-4 py-3 text-xs text-zinc-600">
            <div className="flex flex-wrap items-center gap-3">
              <span className="inline-flex items-center gap-1.5 font-medium text-zinc-900">
                <CheckCircle2 className="size-4 text-emerald-600" aria-hidden="true" />
                {isDemo ? "示例演示数据" : `房间 #${snapshot.roomId}`}
              </span>
              <span className="text-zinc-300">|</span>
              <span>采样时间：{new Date(snapshot.sampledUtc).toLocaleTimeString("zh-CN")}</span>
              {elapsedMs != null && (
                <>
                  <span className="text-zinc-300">|</span>
                  <span className="font-mono">耗时 {elapsedMs} ms</span>
                </>
              )}
              {cacheHit !== null && (
                <span
                  className={`rounded-md px-1.5 py-0.5 font-mono text-[11px] font-medium ${
                    cacheHit ? "bg-emerald-50 text-emerald-700" : "bg-zinc-100 text-zinc-600"
                  }`}
                >
                  {cacheHit ? "CACHE HIT" : "LIVE"}
                </span>
              )}
            </div>

            <div className="flex items-center gap-2">
              {!isDemo && watchCode.trim() && (
                <button
                  type="button"
                  onClick={() => void runQuery()}
                  disabled={loading}
                  className="inline-flex items-center gap-1 rounded-lg border border-zinc-200 px-2.5 py-1 text-xs font-medium text-zinc-700 hover:bg-zinc-50 disabled:opacity-50"
                >
                  <RefreshCw className={`size-3.5 ${loading ? "animate-spin" : ""}`} aria-hidden="true" />
                  <span>刷新</span>
                </button>
              )}
              <button
                type="button"
                onClick={copyJson}
                className="inline-flex items-center gap-1 rounded-lg border border-zinc-200 px-2.5 py-1 text-xs font-medium text-zinc-700 hover:bg-zinc-50"
              >
                <Copy className="size-3.5" aria-hidden="true" />
                <span>复制 JSON</span>
              </button>
            </div>
          </div>

          {/* 4-Player Grid */}
          <div className="grid grid-cols-1 gap-4 lg:grid-cols-2">
            {snapshot.players.map((player) => (
              <PlayerPanel
                key={player.playerId}
                player={player}
                onInspect={(card, count) => setInspectCard({ card, count })}
              />
            ))}
          </div>
        </section>
      )}

      {/* Empty State */}
      {!snapshot && !error && (
        <section className="rounded-2xl border border-dashed border-zinc-300 bg-white/60 px-6 py-14 text-center">
          <p className="text-sm font-medium text-zinc-700">输入观战码后将在此展示四名玩家的实时手牌</p>
          <p className="mt-1.5 text-xs text-zinc-500">
            只展示官方 PVE 房间实际下发的权威手牌；被服务器遮蔽的牌面不会猜测补齐。
          </p>
        </section>
      )}

      <CardDetailDialog card={inspectCard} onClose={() => setInspectCard(null)} />
    </div>
  );
}

function PlayerPanel({
  player,
  onInspect,
}: {
  player: PlayerHand;
  onInspect: (card: HandCard, count: number) => void;
}) {
  const heroFallback = player.heroId ? HERO_DATABASE[player.heroId] : undefined;
  const heroName = player.heroName || heroFallback?.name || (player.heroId ? `角色 ${player.heroId}` : "未知角色");
  const heroArt = getHeroArtUrl(player.heroId);
  const hpPct =
    player.hp != null && player.maxHp != null && player.maxHp > 0
      ? Math.max(0, Math.min(100, Math.round((player.hp / player.maxHp) * 100)))
      : null;
  const grouped = groupHandCards(player.cards);

  return (
    <article className="flex flex-col rounded-2xl border border-zinc-200/90 bg-white p-5 shadow-xs">
      <div className="flex items-center justify-between gap-3">
        <div className="flex min-w-0 items-center gap-3">
          <div className="relative size-12 shrink-0 overflow-hidden rounded-xl border border-zinc-200 bg-zinc-100">
            {heroArt ? (
              /* eslint-disable-next-line @next/next/no-img-element */
              <img
                src={heroArt}
                alt={heroName}
                onError={(e) => {
                  (e.currentTarget as HTMLImageElement).style.display = "none";
                }}
                className="size-full object-cover"
              />
            ) : (
              <div className="flex size-full items-center justify-center text-xs font-semibold text-zinc-400">
                P{player.slot + 1}
              </div>
            )}
          </div>
          <div className="min-w-0">
            <div className="flex items-center gap-2">
              <h2 className="truncate text-base font-semibold text-zinc-900">
                {player.nick || `玩家 ${player.playerId}`}
              </h2>
              <span className="shrink-0 rounded bg-zinc-100 px-1.5 py-0.5 text-[11px] font-medium text-zinc-600">
                {heroName}
              </span>
            </div>
            <div className="mt-1 flex flex-wrap items-center gap-3 text-xs text-zinc-600">
              {player.hp != null && (
                <span className="inline-flex items-center gap-1 font-medium text-rose-600">
                  <Heart className="size-3.5" aria-hidden="true" />
                  {player.hp}
                  {player.maxHp != null ? `/${player.maxHp}` : ""}
                </span>
              )}
              {player.gold != null && (
                <span className="inline-flex items-center gap-1 font-medium text-amber-600">
                  <Coins className="size-3.5" aria-hidden="true" />
                  {player.gold} 星币
                </span>
              )}
              {player.attack != null && (
                <span className="inline-flex items-center gap-1 text-zinc-600">
                  <Swords className="size-3.5 text-zinc-400" aria-hidden="true" />
                  {player.attack}
                </span>
              )}
              {player.defense != null && (
                <span className="inline-flex items-center gap-1 text-zinc-600">
                  <Shield className="size-3.5 text-zinc-400" aria-hidden="true" />
                  {player.defense}
                </span>
              )}
            </div>
          </div>
        </div>

        <span className="shrink-0 rounded-full border border-zinc-200 bg-zinc-50 px-2.5 py-1 text-xs font-medium text-zinc-700">
          手牌 {player.handCount ?? player.cards.length}
        </span>
      </div>

      {hpPct !== null && (
        <div className="mt-3 h-1.5 w-full overflow-hidden rounded-full bg-zinc-100">
          <div
            className={`h-full rounded-full transition-all ${
              hpPct <= 30 ? "bg-rose-500" : hpPct <= 60 ? "bg-amber-500" : "bg-emerald-500"
            }`}
            style={{ width: `${hpPct}%` }}
          />
        </div>
      )}

      <div className="mt-4 flex-1">
        {!player.handKnown ? (
          <div className="flex items-center gap-2 rounded-xl border border-amber-200/80 bg-amber-50/70 px-3.5 py-3 text-xs text-amber-900">
            <EyeOff className="size-4 shrink-0 text-amber-600" aria-hidden="true" />
            <span>
              服务器只提供数量（{player.handCount ?? 0} 张），牌面被遮蔽，不进行猜测补全。
            </span>
          </div>
        ) : grouped.length === 0 ? (
          <div className="rounded-xl border border-dashed border-zinc-200 px-3.5 py-4 text-center text-xs text-zinc-400">
            当前没有手牌
          </div>
        ) : (
          <div className="grid grid-cols-3 gap-2.5 sm:grid-cols-4">
            {grouped.map((g) => (
              <button
                key={g.key}
                type="button"
                onClick={() => onInspect(g.card, g.count)}
                className="group relative flex flex-col overflow-hidden rounded-xl border border-zinc-200 bg-zinc-50 text-left transition-all hover:-translate-y-0.5 hover:border-zinc-400 hover:shadow-sm"
              >
                <div className="relative aspect-[3/4] w-full overflow-hidden bg-zinc-200/60">
                  {/* eslint-disable-next-line @next/next/no-img-element */}
                  <img
                    src={getCardArtUrl(g.card.cardId)}
                    alt={g.card.name || `卡牌 ${g.card.cardId}`}
                    loading="lazy"
                    onError={(e) => {
                      (e.currentTarget as HTMLImageElement).src = "/assets/cards/UT_CardBack_75001.png";
                    }}
                    className="size-full object-cover transition-transform duration-200 group-hover:scale-105"
                  />
                  <span className="absolute top-1 left-1 rounded bg-zinc-900/85 px-1.5 py-0.5 font-mono text-[10px] font-semibold text-amber-300">
                    {g.card.battleCost}
                  </span>
                  {g.count > 1 && (
                    <span className="absolute right-1 bottom-1 rounded bg-blue-600 px-1.5 py-0.5 font-mono text-[10px] font-bold text-white shadow-xs">
                      ×{g.count}
                    </span>
                  )}
                  {g.card.isTemp && (
                    <span className="absolute top-1 right-1 rounded bg-purple-600/90 px-1 py-0.5 text-[9px] font-medium text-white">
                      临
                    </span>
                  )}
                </div>
                <div className="truncate px-2 py-1.5 text-[11px] font-medium text-zinc-800">
                  {g.card.name || `#${g.card.cardId}`}
                </div>
              </button>
            ))}
          </div>
        )}
      </div>
    </article>
  );
}
