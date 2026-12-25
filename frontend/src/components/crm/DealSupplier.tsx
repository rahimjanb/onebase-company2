"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, money, sum } from "@/lib/crm";
import { dealSupplierPath, supplierLink, type DealSupplierSummary } from "@/lib/supplier-payments";

const box = "block rounded-xl border border-line bg-surface p-4";

/** Сумма без валюты в том же формате, что money(): «11 730». */
const amountOnly = (amount: number, currency: string) => money(amount, currency).slice(0, -(currency.length + 1));

/**
 * Плитка «Поставщику» в ряду сумм сделки (только при договоре «Через нас» — поставщику платим мы): оплачено нами заводу из всего (инвойсы
 * поставок), ближайший платёж или просрочка, «получили от клиента − заплатили поставщику» в сумах: «у нас остаётся» или, если меньше нуля,
 * «доплатили из своих». По нажатию — поставка (или список поставок сделки).
 * Данные — из api/crm/deals/{id}/supplier; без права на суммы поставщика сервер отвечает 204 — плитки нет. Пока грузится — заглушка той же высоты.
 */
export function DealSupplierTile({ dealId }: { dealId: string }) {
  const t = useT();
  const [data, setData] = useState<DealSupplierSummary | null | undefined>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    let stale = false;
    bff<DealSupplierSummary | undefined>(dealSupplierPath(dealId))
      .then((result) => !stale && setData(result))
      .catch(() => !stale && setFailed(true));
    return () => {
      stale = true;
    };
  }, [dealId]);

  if (data === undefined || failed) return null;
  if (data === null) {
    return (
      <div className={box} aria-busy="true">
        <div className="text-xs font-medium text-ink-3">{t("Поставщику")}</div>
        <div className="mt-2 h-5 w-32 animate-pulse rounded bg-line" />
        <div className="mt-2 h-3 w-24 animate-pulse rounded bg-line" />
      </div>
    );
  }

  const href = supplierLink(dealId, data.shipments) ?? `/crm/shipments?deal=${dealId}&stage=all`;
  const [main, ...rest] = data.totals;
  const overdue = data.totals.filter((l) => l.overdue > 0);
  const diff = data.differenceUzs;
  return (
    <Link href={href} className={`${box} transition hover:border-accent`} title={t("Оплаты поставщику — в карточке поставки")}>
      <div className="text-xs font-medium text-ink-3">{t("Поставщику")}</div>
      {main ? (
        <div className="mt-1 text-lg font-semibold tabular-nums text-ink">
          {t("{paid} из {total}", { paid: amountOnly(main.paid, main.currency), total: money(main.total, main.currency) })}
        </div>
      ) : (
        <div className="mt-1 text-lg font-semibold text-ink">—</div>
      )}
      {rest.map((l) => (
        <div key={l.currency} className="text-xs tabular-nums text-ink-2">
          {t("{paid} из {total}", { paid: amountOnly(l.paid, l.currency), total: money(l.total, l.currency) })}
        </div>
      ))}
      <div className="mt-0.5 space-y-0.5 text-xs">
        {!main && <div className="text-ink-3">{t(data.shipments.length ? "график оплат не заведён" : "поставок нет — заведите в ВЭД")}</div>}
        {overdue.map((l) => <div key={l.currency} className="text-bad">{t("просрочено {v}", { v: money(l.overdue, l.currency) })}</div>)}
        {data.next && overdue.length === 0 && (
          <div className="text-ink-3">{t("следующий платёж {date}", { date: dateLabel(data.next.date) })}</div>
        )}
        {diff != null && (diff !== 0 || main) && (
          <div className={diff < 0 ? "text-bad" : "text-ink-3"} title={t("Получили от клиента минус заплатили поставщику, в сумах")}>
            {t(diff < 0 ? "доплатили из своих" : "у нас остаётся")}:{" "}
            <span className="whitespace-nowrap">{t("{v} сум", { v: sum(Math.abs(diff)) })}</span>
          </div>
        )}
        {diff == null && data.missingRates.length > 0 && (
          <div className="text-warn">{t("нет курса: {list}", { list: data.missingRates.join(", ") })}</div>
        )}
      </div>
    </Link>
  );
}
