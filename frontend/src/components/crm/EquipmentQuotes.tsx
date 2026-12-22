"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { Loader2, Plus } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, type EquipmentRow } from "@/lib/crm";
import { qtyText, quoteStatusLabels, quoteStatusTone, sumText, type EquipmentQuotes } from "@/lib/quotes";
import { primary, secondary } from "./CrmKit";

const sum = (value: number) => sumText(value).replace(/ /g, " ");

/** Новое КП для единицы оборудования: клиент и эта единица уже выбраны. */
export const equipmentQuoteHref = (e: Pick<EquipmentRow, "id" | "client">) => `/crm/quotes/new?client=${e.client.id}&equipment=${e.id}`;

/**
 * История КП по единице оборудования (карточка клиента → «Оборудование у клиента»): КП для неё, кроме отменённых, новые — выше; позиции,
 * привязанные к единице, их сумма без НДС, для каких ещё единиц КП; «Новое КП» для этой единицы.
 */
export function EquipmentQuotesSheet({ equipment, onClose }: { equipment: EquipmentRow | null; onClose: () => void }) {
  const t = useT();
  const name = equipment ? [[equipment.manufacturer?.name, equipment.model].filter(Boolean).join(" "), equipment.serialNumber && `S/N ${equipment.serialNumber}`].filter(Boolean).join(" · ") : "";
  return (
    <Sheet open={equipment !== null} onClose={onClose} title={t("КП по оборудованию")} subtitle={name}
      footer={
        equipment ? (
          <div className="flex flex-wrap justify-between gap-2">
            <Link href={equipmentQuoteHref(equipment)} className={primary}>
              <Plus className="size-4" aria-hidden /> {t("Новое КП для этой единицы")}
            </Link>
            <button type="button" onClick={onClose} className={secondary}>
              {t("Закрыть")}
            </button>
          </div>
        ) : undefined
      }>
      {equipment && <History key={equipment.id} id={equipment.id} />}
    </Sheet>
  );
}

function History({ id }: { id: string }) {
  const t = useT();
  const [data, setData] = useState<EquipmentQuotes | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    let stale = false;
    bff<EquipmentQuotes>(`crm/quotes/equipment/${id}`)
      .then((d) => !stale && setData(d))
      .catch((e) => !stale && setError(e instanceof Error ? e.message : String(e)));
    return () => {
      stale = true;
    };
  }, [id]);

  if (error) return <p role="alert" className="rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad">{error}</p>;
  if (!data)
    return (
      <p className="flex items-center gap-2 text-sm text-ink-3">
        <Loader2 className="size-4 animate-spin" aria-hidden /> {t("Загрузка…")}
      </p>
    );
  if (data.quotes.length === 0) return <p className="text-sm text-ink-3">{t("Для этой единицы КП ещё не выставляли.")}</p>;
  return (
    <ul className="divide-y divide-line">
      {data.quotes.map((q) => (
        <li key={q.id} className="py-3 first:pt-0">
          <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
            <Link href={`/crm/quotes/${q.id}`} className="font-medium text-accent hover:underline">
              {t("КП № {n}", { n: q.number })}
            </Link>
            <span className="text-sm text-ink-3">{dateLabel(q.date)}</span>
            <span className={`inline-flex whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${q.expired ? "bg-warn-soft text-warn" : quoteStatusTone[q.status]}`}>
              {q.expired ? t("Срок истёк") : t(quoteStatusLabels[q.status])}
            </span>
            <span className="ml-auto whitespace-nowrap text-sm tabular-nums text-ink-2">{t("{v} сум с НДС", { v: sum(q.total) })}</span>
          </div>
          {q.items.length > 0 ? (
            <ul className="mt-2 space-y-1 text-sm" aria-label={t("Позиции для этой единицы")}>
              {q.items.map((l, i) => (
                <li key={i} className="flex gap-3">
                  <span className="min-w-0 flex-1 text-ink">
                    {l.article && <span className="text-ink-3">{l.article} · </span>}
                    {l.name}
                  </span>
                  <span className="shrink-0 whitespace-nowrap tabular-nums text-ink-3">
                    {qtyText(l.quantity)} {l.unit} · {sum(l.amount)}
                  </span>
                </li>
              ))}
            </ul>
          ) : (
            <p className="mt-1.5 text-xs text-ink-3">{t("КП для этой единицы, позиции к ней не привязаны")}</p>
          )}
          <p className="mt-1.5 text-xs text-ink-3">
            {[
              q.items.length > 0 ? t("для этой единицы {v} сум без НДС", { v: sum(q.amount) }) : null,
              t("позиций в КП: {n}", { n: q.lines }),
              q.others.length > 0 ? t("ещё для: {u}", { u: q.others.join(", ") }) : null,
            ]
              .filter(Boolean)
              .join(" · ")}
          </p>
        </li>
      ))}
    </ul>
  );
}
