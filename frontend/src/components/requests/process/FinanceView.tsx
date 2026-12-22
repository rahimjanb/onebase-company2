"use client";

import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { AlarmClock, AlertTriangle, CalendarClock } from "lucide-react";
import { useT } from "@/i18n/client";
import { dateRu, money } from "@/lib/procurement";
import { statusLook, type FinanceRow, type PaymentRow, type ProcurementFinance } from "@/lib/procurement-payments";
import type { Lookup } from "@/lib/procurement-process";
import { LookupPicker } from "./LookupPicker";

const card = "rounded-2xl border border-line bg-surface p-4 sm:p-5";
const input =
  "h-10 w-full rounded-[10px] border border-line bg-surface px-3 text-sm text-ink focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/25";

/** Итоги, фильтры (в адресе страницы), таблица заявок, просроченные и ближайшие платежи. Суммы в сумах; без курса — отметка. */
export function FinanceView({ data, types }: { data: ProcurementFinance; types: Lookup[] }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const apply = (patch: Record<string, string | null>) => {
    const next = new URLSearchParams(params.toString());
    for (const [k, v] of Object.entries(patch)) {
      if (v) next.set(k, v);
      else next.delete(k);
    }
    router.push(`${pathname}${next.size ? `?${next}` : ""}`);
  };
  const client = params.get("clientId") ? { id: params.get("clientId")!, name: params.get("cn") ?? "—", hint: null } : null;
  const supplier = params.get("supplierId") ? { id: params.get("supplierId")!, name: params.get("sn") ?? "—", hint: null } : null;
  const overdue = params.get("overdue") === "1" || params.get("overdue") === "true";
  const x = data.totals;

  const tiles: { label: string; value: number | null; tone?: string; hint?: string }[] = [
    { label: "Закупка", value: x.purchase },
    { label: "Себестоимость", value: x.cost, hint: "закупка + затраты заказов «в себестоимость»" },
    { label: "Продажа", value: x.sale },
    // Без закупки себестоимость неизвестна: прибыль не «0» и не «вся продажа», а «—».
    { label: "Валовая прибыль", value: x.purchase > 0 ? x.grossProfit : null, tone: x.grossProfit < 0 ? "text-bad" : "text-ok", hint: "по заявкам, где уже есть закупка" },
    { label: "Предоплаты клиентов", value: x.clientPrepaid },
    { label: "Предоплаты поставщикам", value: x.supplierPrepaid },
    { label: "Оплачено", value: x.paid, tone: "text-ok" },
    { label: "Просрочено", value: x.overdue, tone: x.overdue > 0 ? "text-bad" : undefined },
    { label: "Ожидается", value: x.expected },
  ];

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end gap-2.5">
        <label className="grid gap-1 text-xs text-ink-3">
          {t("С")}
          <input type="date" className={input} value={params.get("from") ?? data.from} onChange={(e) => apply({ from: e.target.value || null })} />
        </label>
        <label className="grid gap-1 text-xs text-ink-3">
          {t("По")}
          <input type="date" className={input} value={params.get("to") ?? data.to} onChange={(e) => apply({ to: e.target.value || null })} />
        </label>
        {types.length > 0 && (
          <label className="grid gap-1 text-xs text-ink-3">
            {t("Тип закупки")}
            <select className={input} value={params.get("typeId") ?? ""} onChange={(e) => apply({ typeId: e.target.value || null })}>
              <option value="">{t("Все типы")}</option>
              {types.map((ty) => (
                <option key={ty.id} value={ty.id}>
                  {ty.name}
                </option>
              ))}
            </select>
          </label>
        )}
        <div className="w-56">
          <LookupPicker
            path="procurement/process/lookup/clients"
            value={client}
            onChange={(v) => apply({ clientId: v?.id ?? null, cn: v?.name ?? null })}
            label={t("Клиент")}
            placeholder={t("Клиент")}
          />
        </div>
        <div className="w-56">
          <LookupPicker
            path="procurement/process/lookup/suppliers"
            value={supplier}
            onChange={(v) => apply({ supplierId: v?.id ?? null, sn: v?.name ?? null })}
            label={t("Поставщик")}
            placeholder={t("Поставщик")}
          />
        </div>
        <button
          type="button"
          aria-pressed={overdue}
          onClick={() => apply({ overdue: overdue ? null : "true" })}
          className={`inline-flex h-10 items-center gap-1.5 rounded-[10px] border px-3 text-sm font-medium ${overdue ? "border-bad/40 bg-bad-soft text-bad" : "border-line bg-surface text-ink-2 hover:text-ink"}`}
        >
          <AlarmClock className="size-4" aria-hidden /> {t("С просрочкой")}
        </button>
      </div>

      <div className="grid grid-cols-2 gap-2.5 sm:grid-cols-3 lg:grid-cols-5 xl:grid-cols-9">
        {tiles.map((tile) => (
          <div key={tile.label} className="rounded-xl border border-line bg-surface px-3 py-2.5" title={tile.hint ? t(tile.hint) : undefined}>
            <div className="text-xs text-ink-3">{t(tile.label)}</div>
            <div className={`mt-0.5 text-base font-semibold tabular-nums ${tile.tone ?? "text-ink"}`}>{tile.value === null ? <span className="text-ink-3">—</span> : money(tile.value)}</div>
          </div>
        ))}
      </div>
      <p className="text-xs text-ink-3">
        {t("Заявок: {n}. Оплата считается выполненной только по выписке банка или отметке финансов.", { n: x.requests })}
        {x.withoutRate > 0 && <span className="ml-1 text-warn">{t("Без курса валюты — {n} (их суммы в валюте не вошли в итог).", { n: x.withoutRate })}</span>}
      </p>

      <section className={card}>
        <h2 className="mb-3 text-base font-semibold text-ink">{t("По заявкам")}</h2>
        {data.rows.length === 0 ? (
          <p className="text-sm text-ink-3">{t("За период заявок по типам нет.")}</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[1000px] text-sm">
              <thead>
                <tr className="border-b border-line text-left text-[11px] uppercase tracking-wide text-ink-3">
                  <th className="px-2 py-2 font-semibold">{t("Заявка")}</th>
                  <th className="px-2 py-2 text-right font-semibold">{t("Закупка")}</th>
                  <th className="px-2 py-2 text-right font-semibold">{t("Себестоимость")}</th>
                  <th className="px-2 py-2 text-right font-semibold">{t("Продажа")}</th>
                  <th className="px-2 py-2 text-right font-semibold">{t("Валовая прибыль")}</th>
                  <th className="px-2 py-2 text-right font-semibold">{t("Поставщику: оплачено / долг")}</th>
                  <th className="px-2 py-2 text-right font-semibold">{t("От клиента: получено / долг")}</th>
                </tr>
              </thead>
              <tbody>
                {data.rows.map((r) => (
                  <Row key={r.requestId} row={r} />
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <div className="grid gap-4 lg:grid-cols-2">
        <Payments title="Просроченные платежи" icon={<AlertTriangle className="size-4 text-bad" aria-hidden />} rows={data.overdue} empty="Просроченных платежей нет." />
        <Payments title="Ближайшие платежи (14 дней)" icon={<CalendarClock className="size-4 text-accent-strong" aria-hidden />} rows={data.upcoming} empty="Ближайших платежей нет." />
      </div>
    </div>
  );
}

function Row({ row }: { row: FinanceRow }) {
  const t = useT();
  return (
    <tr className="border-b border-line last:border-0 align-top">
      <td className="max-w-72 px-2 py-2">
        <Link href={`/requests/${row.requestId}`} className="block hover:underline">
          <span className="block text-xs tabular-nums text-ink-3">
            {row.number} · {t(row.status)}
          </span>
          <span className="block truncate font-medium text-ink">{row.title}</span>
        </Link>
        <span className="block truncate text-xs text-ink-3">{[row.typeName, row.clientName].filter(Boolean).join(" · ")}</span>
        {row.missingRate && <span className="block text-xs text-warn">{t("есть суммы без курса")}</span>}
      </td>
      <td className="px-2 py-2 text-right tabular-nums">{money(row.purchase)}</td>
      <td className="px-2 py-2 text-right tabular-nums">{money(row.cost)}</td>
      <td className="px-2 py-2 text-right tabular-nums">{row.sale === null ? <span className="text-ink-3">—</span> : money(row.sale)}</td>
      <td className={`px-2 py-2 text-right tabular-nums ${row.grossProfit !== null && row.grossProfit < 0 ? "text-bad" : ""}`}>
        {row.grossProfit === null ? <span className="text-ink-3">—</span> : money(row.grossProfit)}
      </td>
      <td className="px-2 py-2 text-right tabular-nums">
        <span className="text-ok">{money(row.outPaid)}</span> / {money(row.outUnpaid)}
        {row.outOverdue > 0 && <span className="block text-xs font-semibold text-bad">{t("просрочено {sum}", { sum: money(row.outOverdue) })}</span>}
        {row.supplierPrepaid > 0 && <span className="block text-xs text-ink-3">{t("предоплата {sum}", { sum: money(row.supplierPrepaid) })}</span>}
      </td>
      <td className="px-2 py-2 text-right tabular-nums">
        <span className="text-ok">{money(row.inPaid)}</span> / {money(row.inUnpaid)}
        {row.inOverdue > 0 && <span className="block text-xs font-semibold text-bad">{t("просрочено {sum}", { sum: money(row.inOverdue) })}</span>}
        {row.clientPrepaid > 0 && <span className="block text-xs text-ink-3">{t("предоплата {sum}", { sum: money(row.clientPrepaid) })}</span>}
      </td>
    </tr>
  );
}

function Payments({ title, icon, rows, empty }: { title: string; icon: React.ReactNode; rows: PaymentRow[]; empty: string }) {
  const t = useT();
  return (
    <section className={card}>
      <h2 className="mb-2 flex items-center gap-2 text-base font-semibold text-ink">
        {icon} {t(title)}
      </h2>
      {rows.length === 0 ? (
        <p className="text-sm text-ink-3">{t(empty)}</p>
      ) : (
        <ul className="divide-y divide-line">
          {rows.map((p) => (
            <li key={p.id} className="flex items-start justify-between gap-3 py-2 text-sm">
              <div className="min-w-0">
                <div className="flex items-center gap-2">
                  <span className="tabular-nums text-ink">{dateRu(p.date)}</span>
                  <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${statusLook[p.status].tone}`}>{t(statusLook[p.status].label)}</span>
                  <span className="text-xs text-ink-3">{t(p.party === "client" ? "от клиента" : "поставщику")}</span>
                </div>
                <p className="truncate text-xs text-ink-3">{[p.counterparty, p.note].filter(Boolean).join(" · ")}</p>
              </div>
              <span className="whitespace-nowrap font-medium tabular-nums text-ink">
                {money(p.amount)} {p.currency}
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
