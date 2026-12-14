"use client";

import { useEffect, useId, useRef } from "react";
import { Sparkles, X } from "lucide-react";
import type { HandCard } from "@/lib/types";
import { getCardArtUrl } from "@/lib/heroes";

interface CardDetailDialogProps {
  card: { card: HandCard; count: number } | null;
  onClose: () => void;
}

export function CardDetailDialog({ card, onClose }: CardDetailDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;

    if (card && !dialog.open) {
      dialog.showModal();
    } else if (!card && dialog.open) {
      dialog.close();
    }
  }, [card]);

  // Progressive fallback for browsers without native <dialog closedby="any">
  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog || "closedBy" in HTMLDialogElement.prototype) return;

    const isOutside = (e: PointerEvent) => {
      const r = dialog.getBoundingClientRect();
      return e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom;
    };

    let pressedOutside = false;
    const onDown = (e: PointerEvent) => {
      pressedOutside = isOutside(e);
    };
    const onUp = (e: PointerEvent) => {
      if (pressedOutside && isOutside(e)) dialog.close();
      pressedOutside = false;
    };

    dialog.addEventListener("pointerdown", onDown);
    dialog.addEventListener("pointerup", onUp);
    return () => {
      dialog.removeEventListener("pointerdown", onDown);
      dialog.removeEventListener("pointerup", onUp);
    };
  }, []);

  return (
    <dialog
      ref={dialogRef}
      aria-labelledby={titleId}
      onClose={() => {
        if (dialogRef.current) dialogRef.current.returnValue = "";
        onClose();
      }}
      {...({ closedby: "any" } as Record<string, string>)}
      className="m-auto w-full max-w-md rounded-2xl border border-zinc-200 bg-white p-0 text-zinc-900 shadow-2xl"
    >
      {card && (
        <div className="p-5">
          <div className="flex items-start justify-between gap-3">
            <div>
              <h1 id={titleId} className="text-lg font-semibold text-zinc-900">
                {card.card.name || `卡牌 #${card.card.cardId}`}
              </h1>
              <div className="mt-1 flex flex-wrap items-center gap-1.5 text-xs text-zinc-500">
                <span className="rounded bg-zinc-100 px-1.5 py-0.5 font-mono">ID {card.card.cardId}</span>
                <span className="rounded bg-amber-50 px-1.5 py-0.5 font-medium text-amber-800">
                  费用 {card.card.battleCost}
                </span>
                {card.count > 1 && (
                  <span className="rounded bg-blue-50 px-1.5 py-0.5 font-medium text-blue-700">
                    持有 ×{card.count}
                  </span>
                )}
                {card.card.isTemp && (
                  <span className="rounded bg-purple-50 px-1.5 py-0.5 font-medium text-purple-700">临时牌</span>
                )}
                {(card.card.purifyNum ?? 0) > 0 && (
                  <span className="inline-flex items-center gap-0.5 rounded bg-emerald-50 px-1.5 py-0.5 font-medium text-emerald-700">
                    <Sparkles className="size-3" aria-hidden="true" />
                    强化 +{card.card.purifyNum}
                  </span>
                )}
              </div>
            </div>

            <form method="dialog">
              <button
                type="submit"
                aria-label="关闭弹窗"
                className="rounded-lg p-1.5 text-zinc-400 transition-colors hover:bg-zinc-100 hover:text-zinc-700"
              >
                <X className="size-4" aria-hidden="true" />
              </button>
            </form>
          </div>

          <div className="mt-4 flex flex-col items-center gap-4 sm:flex-row sm:items-start">
            <div className="h-44 w-32 shrink-0 overflow-hidden rounded-xl border border-zinc-200 bg-zinc-100">
              {/* eslint-disable-next-line @next/next/no-img-element */}
              <img
                src={getCardArtUrl(card.card.cardId)}
                alt={card.card.name || `卡牌 ${card.card.cardId}`}
                onError={(e) => {
                  (e.currentTarget as HTMLImageElement).src = "/assets/cards/UT_CardBack_75001.png";
                }}
                className="h-full w-full object-cover"
              />
            </div>
            <div className="flex-1 text-sm leading-relaxed text-zinc-700">
              {card.card.description ? (
                <p className="whitespace-pre-line">{card.card.description}</p>
              ) : (
                <p className="text-zinc-400">暂无该卡牌的文字说明。</p>
              )}
              {card.card.baseCost != null && card.card.baseCost !== card.card.battleCost && (
                <p className="mt-3 text-xs text-zinc-500">基础费用：{card.card.baseCost}</p>
              )}
            </div>
          </div>
        </div>
      )}
    </dialog>
  );
}
