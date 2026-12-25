"use client";

import Link from "next/link";
import { useEffect, useState, type ReactNode } from "react";
import { ArrowRight, Loader2 } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { qty } from "@/lib/crm";
import { goodsItemHref, grouped } from "@/lib/goods";
import { rowState, rowStateLabels, warehouseStockHref, type WarehouseCard } from "@/lib/warehouse";
import { linkClass, ToneBadge } from "@/components/goods/kit";

const td = "border-b border-[var(--gd-divider)] px-2 py-1.5 text-sm text-ink-2";
const num = `${td} whitespace-nowrap text-right tabular-nums`;
const head = "border-b border-line px-2 py-1.5 text-left text-xs font-medium text-ink-3";

function Info({ label, children }: { label: string; children: ReactNode }) {
  const t = useT();
  return (
    <div className="min-w-0 rounded-lg bg-[var(--gd-note)] px-3 py-2">
      <div className="text-xs text-ink-3">{t(label)}</div>
      <div className="mt-0.5 truncate text-sm font-medium text-ink">{children}</div>
    </div>
  );
}

/**
 * Карточка позиции «Склада» (шторка): item — позиция склада, part — деталь каталога без карточки склада. Остаток, резерв, доступно, минимум
 * и последняя закупка (если видна); по складам; детали каталога завода с этим артикулом; где стоит (модель, узел, позиция, сколько на машину).
 * seesStock — ссылка на «Остатки и операции» (приход, выдача); seesGoods — на товар 1С с тем же артикулом («Товары», если он есть).
 */
export function WarehouseCardSheet({ item, part, seesStock, seesGoods = false, onClose }: { item: string | null; part: string | null; seesStock: boolean; seesGoods?: boolean; onClose: () => void }) {
  const t = useT();
  const query = item ? `item=${encodeURIComponent(item)}` : part ? `part=${encodeURIComponent(part)}` : null;
  const [card, setCard] = useState<WarehouseCard | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    if (!query) return;
    let live = true;
    setError(null);
    bff<WarehouseCard>(`warehouse/card?${query}`)
      .then((c) => live && setCard(c))
      .catch((e) => live && setError(e instanceof Error ? e.message : String(e)));
    return () => {
      live = false;
    };
  }, [query]);
  const shown = card && ((item && card.row.itemId === item) || (!item && part && card.row.partId === part)) ? card : null;
  const r = shown?.row;
  const state = r ? rowStateLabels[rowState(r)] : null;
  const unit = r?.unit ? ` ${r.unit}` : "";
  return (
    <Sheet open={query !== null} onClose={onClose} title={r?.name ?? t("Позиция")} subtitle={r ? [r.article, r.maker].filter(Boolean).join(" · ") : undefined} size="xl">
      {error && (
        <p role="alert" className="rounded-lg border border-[var(--gd-bad-line)] bg-[var(--gd-bad-soft)] px-3 py-2 text-sm text-[var(--gd-bad-ink)]">
          {error}
        </p>
      )}
      {!shown || !r || !state ? (
        !error && (
          <p className="flex items-center gap-2 py-6 text-sm text-ink-3">
            <Loader2 className="size-4 animate-spin" aria-hidden /> {t("Загрузка…")}
          </p>
        )
      ) : (
        <div className="space-y-5">
          <div className="flex flex-wrap items-center gap-2">
            <ToneBadge tone={state.tone}>{t(state.full)}</ToneBadge>
            {r.partType && <span className="rounded-full bg-accent-soft px-2 py-0.5 text-xs font-medium text-accent">{r.partType}</span>}
            {r.category && <span className="rounded-full bg-[var(--gd-track)] px-2 py-0.5 text-xs font-medium text-ink-2">{r.category}</span>}
          </div>
          {(r.catalogName || r.original) && (
            <p className="text-sm text-ink-2">
              {r.catalogName ? t("По каталогу завода: {name}", { name: r.catalogName }) : t("Название завода: {name}", { name: r.original ?? "" })}
            </p>
          )}

          {r.itemId ? (
            <div className="grid gap-3 sm:grid-cols-3">
              <Info label="Остаток">{`${qty(r.onHand ?? 0)}${unit}`}</Info>
              <Info label="Резерв">{r.reserved ? `${qty(r.reserved)}${unit}` : "—"}</Info>
              <Info label="Доступно">{`${qty(r.available ?? 0)}${unit}`}</Info>
              <Info label="Минимум">{r.minQty === null ? "—" : `${qty(r.minQty)}${unit}`}</Info>
              {r.unitCost !== null && <Info label="Последняя закупка, сум">{grouped(r.unitCost)}</Info>}
            </div>
          ) : (
            <p className="rounded-lg bg-[var(--gd-note)] px-3 py-2.5 text-sm text-ink-2">{t("Этой детали нет на складе: карточки склада с таким артикулом нет.")}</p>
          )}

          {shown.warehouses.length > 0 && (
            <section>
              <h3 className="mb-1.5 text-xs font-semibold text-ink-3">{t("По складам")}</h3>
              <table className="w-full border-collapse">
                <thead>
                  <tr>
                    <th className={head}>{t("Склад")}</th>
                    <th className={`${head} text-right`}>{t("Остаток")}</th>
                    <th className={`${head} text-right`}>{t("Резерв")}</th>
                  </tr>
                </thead>
                <tbody>
                  {shown.warehouses.map((w) => (
                    <tr key={w.warehouse}>
                      <td className={td}>{w.warehouse}</td>
                      <td className={num}>{qty(w.onHand)}</td>
                      <td className={num}>{w.reserved ? qty(w.reserved) : "—"}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}

          {shown.parts.length > 0 && (
            <section>
              <h3 className="mb-1.5 text-xs font-semibold text-ink-3">{t("Каталог завода")}</h3>
              <ul className="space-y-2">
                {shown.parts.map((p) => (
                  <li key={p.id} className="rounded-lg border border-line px-3 py-2 text-sm">
                    <div className="font-medium text-ink">{p.nameRu ?? p.name ?? p.article}</div>
                    <div className="mt-0.5 text-xs text-ink-3">{[p.maker, p.article, p.nameRu && p.name !== p.nameRu ? p.name : null, p.partType].filter(Boolean).join(" · ")}</div>
                    {p.comment && <div className="mt-1 text-xs text-ink-2">{p.comment}</div>}
                  </li>
                ))}
              </ul>
            </section>
          )}

          <section>
            <h3 className="mb-1.5 text-xs font-semibold text-ink-3">{t("Где стоит")}</h3>
            {shown.usages.length === 0 ? (
              <p className="text-sm text-ink-3">{t("В каталоге завода эта деталь не привязана к моделям оборудования.")}</p>
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full min-w-[520px] border-collapse">
                  <thead>
                    <tr>
                      <th className={head}>{t("Модель")}</th>
                      <th className={head}>{t("Узел")}</th>
                      <th className={`${head} text-right`}>{t("Поз.")}</th>
                      <th className={`${head} text-right`}>{t("На машину")}</th>
                      <th className={head}>{t("Название в каталоге")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {shown.usages.map((u, i) => (
                      <tr key={`${u.model}-${u.node}-${u.position}-${i}`}>
                        <td className={`${td} whitespace-nowrap`}>{[u.maker, u.model].filter(Boolean).join(" · ")}</td>
                        <td className={td}>{u.node}</td>
                        <td className={num}>{u.position || "—"}</td>
                        <td className={num}>{u.quantity === null ? "—" : qty(u.quantity)}</td>
                        <td className={td}>{u.name ?? "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                {shown.usagesTotal > shown.usages.length && (
                  <p className="mt-2 text-xs text-ink-3">{t("Показаны первые {n} из {total}", { n: grouped(shown.usages.length), total: grouped(shown.usagesTotal) })}</p>
                )}
              </div>
            )}
          </section>

          {((seesStock && r.itemId) || (seesGoods && shown.goodsItemId)) && (
            <div className="flex flex-wrap gap-x-5 gap-y-2">
              {seesStock && r.itemId && (
                <Link href={`${warehouseStockHref}?q=${encodeURIComponent(r.article)}`} className={`inline-flex items-center gap-1 text-sm font-medium ${linkClass}`}>
                  {t("Приход, выдача и списание")} <ArrowRight className="size-3.5" aria-hidden />
                </Link>
              )}
              {seesGoods && shown.goodsItemId && (
                <Link href={goodsItemHref(shown.goodsItemId)} className={`inline-flex items-center gap-1 text-sm font-medium ${linkClass}`}>
                  {t("Товар в 1С: остаток, расход, план")} <ArrowRight className="size-3.5" aria-hidden />
                </Link>
              )}
            </div>
          )}
        </div>
      )}
    </Sheet>
  );
}
