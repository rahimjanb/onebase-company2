"use client";

import Link from "next/link";
import { Empty, Panel, td, th } from "@/components/crm/CrmKit";
import { useT } from "@/i18n/client";
import { dateLabel, qty, sum } from "@/lib/crm";
import {
  eventKindLabels,
  momentTimeLabel,
  serviceStatusLabels,
  type ServiceEvent,
  type ServiceMoney,
  type ServicePurchase,
  type ServiceStatus,
  type ServiceSupply,
} from "@/lib/service";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

const money = (list: ServiceMoney[]) => list.map((m) => `${sum(m.amount)} ${m.currency}`).join(" + ");

/**
 * Блок «Закупки и инвойсы» (только чтение — ведёт снабжение): поставщик, позиции заявки и количество, инвойс, оплата поставщику, затраты
 * (таможня, пошлина, фрахт), доставка, приходы на склад.
 */
export function PurchasesPanel({ purchases, supply }: { purchases: ServicePurchase[]; supply: ServiceSupply[] }) {
  const t = useT();
  return (
    <Panel title="Закупки и инвойсы">
      {purchases.length === 0 && supply.length > 0 ? (
        <p className="py-6 text-center text-sm text-ink-3">
          {t("Снабжение ещё не выбрало поставщика: нет предложения и заказа по заявке снабжения")}{" "}
          {supply.map((s, i) => (
            <span key={s.id}>
              {i > 0 && ", "}
              <Link href={`/requests/${s.id}`} className="text-accent hover:underline">
                {s.number}
              </Link>
            </span>
          ))}
          .
        </p>
      ) : purchases.length === 0 ? (
        <Empty text="Закупок по заявке нет: всё со склада или запчасти ещё не переданы в снабжение." />
      ) : (
        <div className="space-y-4">
          {purchases.map((p) => (
            <div key={`${p.kind}-${p.id}`} className="rounded-lg border border-line p-3">
              <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm">
                <Link href={p.kind === "Order" ? `/procurement/orders/${p.id}` : `/requests/${p.requestId}`} className="font-semibold text-accent hover:underline">
                  {p.kind === "Order" ? t("Заказ {n}", { n: p.number ?? "" }) : t("Предложение поставщика")}
                </Link>
                <span className="text-ink">{p.supplier}</span>
                <span className="rounded-full bg-muted px-2 py-0.5 text-xs text-ink-2">{t(p.statusLabel)}</span>
                <span className="text-xs text-ink-3">{t("заявка снабжения {n}", { n: p.requestNumber })}</span>
              </div>
              <dl className="mt-2 grid gap-x-6 gap-y-1 text-sm sm:grid-cols-2 lg:grid-cols-3">
                <Item label="Инвойс">
                  {p.invoiceNumber
                    ? `№ ${p.invoiceNumber}${p.invoiceDate ? ` ${t("от {d}", { d: dateLabel(p.invoiceDate) })}` : ""}${p.invoiceAmount !== null ? ` · ${sum(p.invoiceAmount)} ${p.invoiceCurrency ?? ""}` : ""}`
                    : null}
                </Item>
                <Item label="Оплачено поставщику">{p.paid.length ? money(p.paid) : null}</Item>
                <Item label="К оплате поставщику">{p.unpaid.length ? money(p.unpaid) : null}</Item>
                <Item label="Затраты в себестоимости">{p.costsUzs ? `${sum(p.costsUzs)} ${t("сум")}` : null}</Item>
                <Item label="Доставка">{t(p.delivery)}</Item>
                <Item label="ГТД">{p.customsDeclaration}</Item>
                <Item label="Срок">
                  {p.expectedDate ? t("ожидается {d}", { d: dateLabel(p.expectedDate) }) : p.deliveryDays ? t("{n} дн.", { n: p.deliveryDays }) : null}
                </Item>
                <Item label="Приход на склад">{p.receipts.length ? p.receipts.join(", ") : null}</Item>
              </dl>
              {(p.costs?.length ?? 0) > 0 && (
                <div className="mt-2 text-xs text-ink-2">
                  {t("Затраты")}:{" "}
                  {p.costs!.map((c) => `${c.label} ${sum(c.amount)} ${c.currency}${c.paidOn ? ` (${t("оплачено {d}", { d: dateLabel(c.paidOn) })})` : ""}`).join("; ")}
                </div>
              )}
              <table className="mt-2 w-full border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Артикул")}</th>
                    <th className={th}>{t("Наименование")}</th>
                    <th className={numTh}>{t("Кол-во")}</th>
                    <th className={numTh}>{t("Цена за ед., сум")}</th>
                    <th className={numTh}>{t("Принято")}</th>
                  </tr>
                </thead>
                <tbody>
                  {p.lines.map((l, i) => (
                    <tr key={i}>
                      <td className={`${td} text-ink-2`}>{l.article ?? "—"}</td>
                      <td className={td}>{l.name}</td>
                      <td className={num}>{qty(l.quantity)}</td>
                      <td className={num}>{sum(l.unitPrice)}</td>
                      <td className={num}>{qty(l.received)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ))}
        </div>
      )}
    </Panel>
  );
}

function Item({ label, children }: { label: string; children: React.ReactNode }) {
  const t = useT();
  return (
    <div className="flex gap-2">
      <dt className="shrink-0 text-ink-3">{t(label)}:</dt>
      <dd className="min-w-0 text-ink">{children ?? "—"}</dd>
    </div>
  );
}

/** Блок «История заявки»: статусы, выезды, диагностика, согласования, заказы, поступления, выдачи, оплаты, закрытие — новые сверху. */
export function HistoryPanel({ events }: { events: ServiceEvent[] }) {
  const t = useT();
  const rows = [...events].sort((a, b) => b.at.localeCompare(a.at));
  return (
    <Panel title="История заявки">
      {rows.length === 0 ? (
        <Empty text="Истории пока нет." />
      ) : (
        <ol className="space-y-2.5">
          {rows.map((e) => (
            <li key={e.id} className="flex gap-3 text-sm">
              <div className="w-32 shrink-0 text-xs text-ink-3">{momentTimeLabel(e.at)}</div>
              <div className="min-w-0 flex-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="rounded-full bg-muted px-2 py-0.5 text-xs font-medium text-ink-2">{t(eventKindLabels[e.kind] ?? e.kind)}</span>
                  {e.toStatus && (
                    <span className="text-xs text-ink-3">
                      {e.fromStatus ? `${t(serviceStatusLabels[e.fromStatus as ServiceStatus] ?? e.fromStatus)} → ` : ""}
                      {t(serviceStatusLabels[e.toStatus as ServiceStatus] ?? e.toStatus)}
                    </span>
                  )}
                  {e.actor && <span className="text-xs text-ink-3">· {e.actor}</span>}
                </div>
                <div className="mt-0.5 whitespace-pre-line break-words text-ink">{e.text}</div>
              </div>
            </li>
          ))}
        </ol>
      )}
    </Panel>
  );
}
