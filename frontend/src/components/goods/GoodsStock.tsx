"use client";

import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useState } from "react";
import { Info as InfoIcon, Loader2 } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { FileImport, ImportColumns, ImportErrors } from "@/components/procurement/FileImport";
import { card, Field, FormFooter, Info, input, json, numOrNull, orNull, td, th, useCrmAction, area } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { FilterSelect, Pager, SearchBox, Toggle } from "@/components/crm/CrmLists";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, monthLabel, qty, sum } from "@/lib/crm";
import {
  coverLabel,
  daysUntil,
  goodsPlanHref,
  goodsStatusLabels,
  goodsStatusTone,
  type GoodsImportResult,
  type GoodsItemCard,
  type GoodsOptions,
  type GoodsPage,
  type GoodsRow,
  type GoodsStatus,
} from "@/lib/goods";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

export function GoodsStatusBadge({ status }: { status: GoodsStatus }) {
  const t = useT();
  return <span className={`inline-flex whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${goodsStatusTone[status]}`}>{t(goodsStatusLabels[status])}</span>;
}

/** Цена за единицу: «1,75 EUR»; нет — «—». */
export const price = (value: number | null, currency: string | null) =>
  value === null ? "—" : `${new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 2 }).format(value).replace(/ /g, " ")} ${currency ?? ""}`.trim();

/** «Заказать до»: дата и сколько дней осталось (прошло — красным). */
function OrderBy({ row, today }: { row: GoodsRow; today: string }) {
  const t = useT();
  const days = daysUntil(row.orderBy, today);
  if (days === null) return <span className="text-ink-3">—</span>;
  return (
    <>
      <div className={days <= 0 ? "font-medium text-bad" : days <= 30 ? "text-warn" : "text-ink-2"}>{dateLabel(row.orderBy)}</div>
      <div className="text-xs text-ink-3">{days <= 0 ? t("уже пора") : t("через {n} дн.", { n: days })}</div>
    </>
  );
}

/** «Товары → Остатки»: товары по 1С с расходом, сколько хватит, когда заказать, что залежалось; карточка товара — в боковой панели. */
export function GoodsStockView({ data, options, manages }: { data: GoodsPage; options: GoodsOptions; manages: boolean }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const opened = params.get("item");
  const open = (id: string | null) => {
    const next = new URLSearchParams(params.toString());
    if (id) next.set("item", id);
    else next.delete("item");
    router.push(`${pathname}${next.size ? `?${next}` : ""}`, { scroll: false });
  };
  const totals = data.totals;
  return (
    <div className="space-y-4">
      {!data.hasData ? (
        <p className={`${card} flex items-start gap-2 px-4 py-3 text-sm text-ink-2`}>
          <InfoIcon className="mt-0.5 size-4 shrink-0 text-accent" aria-hidden />
          {t("Данных 1С пока нет: остатки, продажи и закупки товаров берутся из 1С. Подключение — «Настройки → Интеграции → Финансы → 1С».")}
        </p>
      ) : data.balancesMonth === null ? (
        <p className={`${card} px-4 py-3 text-sm text-ink-2`}>{t("Оборотно-сальдовой ведомости 1С нет — остатки посчитаны только по проводкам.")}</p>
      ) : null}
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Товар, код, артикул, группа" />
        <FilterSelect name="status" label="Состояние" all="Все товары"
          items={[
            { value: "order", label: t("Заказать") },
            { value: "soon", label: t("Скоро заказать") },
            { value: "belowmin", label: t("Ниже минимума") },
            { value: "stale", label: t("Залежалось") },
            { value: "ok", label: t("Хватает") },
            { value: "none", label: t("Нет движения") },
          ]} />
        <FilterSelect name="direction" label="Направление" all="Все направления" items={options.directions.map((d) => ({ value: d.id, label: d.name }))} />
        {options.warehouses.length > 1 && (
          <FilterSelect name="warehouse" label="Склад" all="Все склады" items={options.warehouses.map((w) => ({ value: w.id, label: w.name }))} />
        )}
        <FilterSelect name="months" label="Расход за" all="Расход за 6 мес"
          items={[3, 12, 24].map((m) => ({ value: String(m), label: t("Расход за {n} мес", { n: m }) }))} />
        <FilterSelect name="sort" label="Сортировка" all="По названию"
          items={[
            { value: "status", label: t("По срочности") },
            { value: "orderBy", label: t("По дате заказа") },
            { value: "value", label: t("По стоимости запаса") },
            { value: "cover", label: t("По запасу в месяцах") },
            { value: "sold", label: t("По продажам") },
            { value: "lastSale", label: t("По последней продаже") },
          ]} />
        <Toggle name="wear" label="Износные детали" />
      </div>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Kpi label="Запас по себестоимости, сум" value={sum(totals.value)} note={t("позиций: {n}", { n: totals.items })} />
        <Kpi label="Заказать сейчас" value={String(totals.toOrder)} note={totals.belowMin ? t("ниже минимума: {n}", { n: totals.belowMin }) : t("пора заказывать")}
          tone={totals.toOrder > 0 ? "bad" : undefined} />
        <Kpi label="Скоро заказать" value={String(totals.soon)} note={t("в ближайшие 30 дней")} />
        <Kpi label="Залежалось, сум" value={sum(totals.staleValue)} note={t("позиций: {n} · без продаж и закупок {d} дн.", { n: totals.stale, d: data.staleDays })} />
      </div>
      {data.items.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Товаров не найдено.")}</p>
      ) : (
        <div className={`${card} overflow-x-auto`}>
          <table className="w-full min-w-[1150px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Товар")}</th>
                <th className={numTh}>{t("Остаток")}</th>
                <th className={numTh}>{t("Себестоимость, сум")}</th>
                <th className={numTh}>{t("Расход в мес")}</th>
                <th className={numTh}>{t("Хватит, мес")}</th>
                <th className={numTh}>{t("Минимум")}</th>
                <th className={th}>{t("Заказать до")}</th>
                <th className={th}>{t("Последняя продажа")}</th>
                <th className={numTh}>{t("Закупочная цена")}</th>
                <th className={th}>{t("Состояние")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((r) => (
                <tr key={r.itemId} className="cursor-pointer hover:bg-muted/40" onClick={() => open(r.itemId)}>
                  <td className={td}>
                    <button type="button" className="text-left font-medium text-ink hover:text-accent">
                      {r.name}
                    </button>
                    <div className="text-xs text-ink-3">
                      {[r.code, r.article, r.group, r.direction?.name, r.wearPart ? t("износная") : null].filter(Boolean).join(" · ")}
                    </div>
                  </td>
                  <td className={`${num} font-medium ${r.qty < 0 ? "text-bad" : ""}`}>
                    {qty(r.qty)} <span className="text-xs font-normal text-ink-3">{r.unit ?? ""}</span>
                  </td>
                  <td className={num}>{r.value ? sum(r.value) : "—"}</td>
                  <td className={num}>{r.perMonth ? qty(r.perMonth) : "—"}</td>
                  <td className={`${num} ${r.coverMonths !== null && r.coverMonths < 1 ? "text-bad" : ""}`}>{coverLabel(r.coverMonths)}</td>
                  <td className={`${num} ${r.minQty && r.qty <= r.minQty ? "font-medium text-bad" : "text-ink-2"}`}>{r.minQty ? qty(r.minQty) : "—"}</td>
                  <td className={`${td} whitespace-nowrap`}>
                    <OrderBy row={r} today={data.date} />
                  </td>
                  <td className={`${td} whitespace-nowrap text-ink-2`}>{dateLabel(r.lastSale)}</td>
                  <td className={num}>
                    {price(r.purchasePrice, r.currency)}
                    {r.priceFrom1C && <div className="text-xs text-ink-3">{t("из 1С")}</div>}
                  </td>
                  <td className={td}>
                    <GoodsStatusBadge status={r.status} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
      <p className="text-xs text-ink-3">
        {t("Остатки — по 1С на {date} (ведомость за {month} и проводки после неё). Расход — продажи 1С за {n} мес. без возвратов. Срок поставки не задан — {lead} дн.", {
          date: dateLabel(data.date),
          month: monthLabel(data.balancesMonth),
          n: data.months,
          lead: data.defaultLeadDays,
        })}{" "}
        <Link href={goodsPlanHref} className="text-accent hover:underline">
          {t("План закупок")}
        </Link>
      </p>
      <GoodsItemSheet itemId={opened} months={data.months} options={options} onClose={() => open(null)} manages={manages} />
    </div>
  );
}

/** Карточка товара: показатели, продажи и закупки по месяцам, остаток по складам, последние закупки, настройки (goods.manage). */
function GoodsItemSheet({ itemId, months, options, onClose, manages }: { itemId: string | null; months: number; options: GoodsOptions; onClose: () => void; manages: boolean }) {
  const t = useT();
  const [card, setCard] = useState<GoodsItemCard | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [version, setVersion] = useState(0);
  useEffect(() => {
    if (!itemId) return;
    let live = true;
    setError(null);
    bff<GoodsItemCard>(`goods/item?id=${encodeURIComponent(itemId)}&months=${months}`)
      .then((c) => live && setCard(c))
      .catch((e) => live && setError(e instanceof Error ? e.message : String(e)));
    return () => {
      live = false;
    };
  }, [itemId, months, version]);
  const shown = card && card.row.itemId === itemId ? card : null;
  const r = shown?.row;
  return (
    <Sheet open={itemId !== null} onClose={onClose} title={r?.name ?? t("Товар")} subtitle={r ? [r.code, r.article, r.group].filter(Boolean).join(" · ") : undefined} size="xl">
      {error && <ErrorNote text={error} />}
      {!shown || !r ? (
        !error && (
          <p className="flex items-center gap-2 py-6 text-sm text-ink-3">
            <Loader2 className="size-4 animate-spin" aria-hidden /> {t("Загрузка…")}
          </p>
        )
      ) : (
        <div className="space-y-5">
          <div className="flex flex-wrap items-center gap-2">
            <GoodsStatusBadge status={r.status} />
            {r.wearPart && <span className="rounded-full bg-accent-soft px-2 py-0.5 text-xs font-medium text-accent">{t("Износная деталь")}</span>}
          </div>
          <div className="grid gap-3 sm:grid-cols-3">
            <Info label="Остаток">{`${qty(r.qty)} ${r.unit ?? ""}`}</Info>
            <Info label="Себестоимость, сум">{sum(r.value)}</Info>
            <Info label="Расход в месяц">{r.perMonth ? qty(r.perMonth) : "—"}</Info>
            <Info label="Хватит, мес">{coverLabel(r.coverMonths)}</Info>
            <Info label="Закончится">{dateLabel(r.runOut)}</Info>
            <Info label="Заказать до">{dateLabel(r.orderBy)}</Info>
            <Info label="Последняя продажа">{dateLabel(r.lastSale)}</Info>
            <Info label="Последняя закупка">{dateLabel(r.lastPurchase)}</Info>
            <Info label="Поставщик">{r.supplier ?? "—"}</Info>
          </div>
          {shown.warehouses.length > 0 && (
            <section>
              <h3 className="mb-1.5 text-xs font-semibold text-ink-3">{t("По складам")}</h3>
              <table className="w-full border-collapse">
                <tbody>
                  {shown.warehouses.map((w) => (
                    <tr key={w.warehouseId ?? "none"}>
                      <td className={td}>{t(w.warehouse)}</td>
                      <td className={num}>{qty(w.qty)}</td>
                      <td className={num}>{sum(w.value)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}
          <section>
            <h3 className="mb-1.5 text-xs font-semibold text-ink-3">{t("По месяцам за год")}</h3>
            <div className="overflow-x-auto">
              <table className="w-full min-w-[480px] border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Месяц")}</th>
                    <th className={numTh}>{t("Продано")}</th>
                    <th className={numTh}>{t("Выручка, сум")}</th>
                    <th className={numTh}>{t("Закуплено")}</th>
                  </tr>
                </thead>
                <tbody>
                  {shown.months.map((m) => (
                    <tr key={m.month}>
                      <td className={td}>{monthLabel(m.month)}</td>
                      <td className={num}>{m.sold ? qty(m.sold) : "—"}</td>
                      <td className={num}>{m.revenue ? sum(m.revenue) : "—"}</td>
                      <td className={num}>{m.purchased ? qty(m.purchased) : "—"}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
          {shown.purchases.length > 0 && (
            <section>
              <h3 className="mb-1.5 text-xs font-semibold text-ink-3">{t("Последние закупки в 1С")}</h3>
              <table className="w-full border-collapse">
                <tbody>
                  {shown.purchases.map((p, i) => (
                    <tr key={`${p.number}-${i}`}>
                      <td className={`${td} whitespace-nowrap`}>{dateLabel(p.date)}</td>
                      <td className={td}>
                        {p.supplier ?? "—"} <span className="text-xs text-ink-3">№ {p.number}</span>
                      </td>
                      <td className={num}>{qty(p.quantity)}</td>
                      <td className={num}>{price(p.price, p.currency)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}
          {shown.canEdit && manages ? (
            <GoodsSettingsForm card={shown} options={options} onSaved={() => setVersion((v) => v + 1)} />
          ) : (
            shown.settings?.notes && <Info label="Примечание">{shown.settings.notes}</Info>
          )}
        </div>
      )}
    </Sheet>
  );
}

function GoodsSettingsForm({ card, options, onSaved }: { card: GoodsItemCard; options: GoodsOptions; onSaved: () => void }) {
  const t = useT();
  const s = card.settings;
  const [state, setState] = useState({
    directionId: s?.directionId ?? "",
    supplierId: s?.supplierId ?? "",
    purchasePrice: s?.purchasePrice?.toString() ?? "",
    currency: s?.currency ?? "EUR",
    leadTimeDays: s?.leadTimeDays?.toString() ?? "",
    minQty: s?.minQty?.toString() ?? "",
    wearPart: s?.wearPart ?? false,
    notes: s?.notes ?? "",
  });
  const [run, busy, error, setError] = useCrmAction();
  const set = (patch: Partial<typeof state>) => setState((x) => ({ ...x, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = [["Закупочная цена", state.purchasePrice], ["Срок поставки", state.leadTimeDays], ["Минимальный остаток", state.minQty]].find(
      ([, v]) => v.trim() !== "" && numOrNull(v) === null,
    );
    if (bad) {
      setError(t("{field}: нужно число.", { field: t(bad[0]) }));
      return;
    }
    const ok = await run(`goods/item?id=${encodeURIComponent(card.row.itemId)}`, json("PUT", {
      directionId: orNull(state.directionId),
      supplierId: orNull(state.supplierId),
      purchasePrice: numOrNull(state.purchasePrice),
      currency: state.currency,
      leadTimeDays: numOrNull(state.leadTimeDays),
      minQty: numOrNull(state.minQty),
      wearPart: state.wearPart,
      notes: orNull(state.notes),
    }));
    if (ok) onSaved();
  };
  return (
    <form id="crm-form" onSubmit={submit} className="space-y-3 rounded-xl border border-line p-3">
      <h3 className="text-sm font-semibold text-ink">{t("Настройки товара")}</h3>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Минимальный остаток" hint={t("страховой запас: ниже — заказать сразу")}>
          <input className={input} inputMode="decimal" value={state.minQty} onChange={(e) => set({ minQty: e.target.value })} />
        </Field>
        <Field label="Срок поставки, дней" hint={t("от заказа до прихода; пусто — {n}", { n: card.row.leadTimeSet ? card.row.leadTimeDays : 60 })}>
          <input className={input} inputMode="numeric" value={state.leadTimeDays} onChange={(e) => set({ leadTimeDays: e.target.value })} />
        </Field>
        <Field label="Закупочная цена" hint={t("пусто — цена последней закупки в 1С")}>
          <div className="flex gap-2">
            <input className={input} inputMode="decimal" value={state.purchasePrice} onChange={(e) => set({ purchasePrice: e.target.value })} />
            <select className={`${input} w-24`} value={state.currency} onChange={(e) => set({ currency: e.target.value })} aria-label={t("Валюта")}>
              {options.currencies.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
          </div>
        </Field>
        <Field label="Поставщик" hint={t("пусто — поставщик последней закупки в 1С")}>
          <select className={input} value={state.supplierId} onChange={(e) => set({ supplierId: e.target.value })}>
            <option value="">—</option>
            {options.suppliers.map((d) => (
              <option key={d.id} value={d.id}>
                {d.name}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Направление">
          <select className={input} value={state.directionId} onChange={(e) => set({ directionId: e.target.value })}>
            <option value="">—</option>
            {options.directions.map((d) => (
              <option key={d.id} value={d.id}>
                {d.name}
              </option>
            ))}
          </select>
        </Field>
        <label className="flex items-center gap-2 self-end pb-2 text-sm text-ink-2">
          <input type="checkbox" checked={state.wearPart} onChange={(e) => set({ wearPart: e.target.checked })} className="size-4 accent-[var(--color-accent)]" />
          {t("Износная деталь")}
        </label>
        <Field label="Примечание" wide>
          <textarea className={area} value={state.notes} onChange={(e) => set({ notes: e.target.value })} />
        </Field>
      </div>
      <FormFooter busy={busy} error={error} onCancel={() => setState({
        directionId: s?.directionId ?? "", supplierId: s?.supplierId ?? "", purchasePrice: s?.purchasePrice?.toString() ?? "", currency: s?.currency ?? "EUR",
        leadTimeDays: s?.leadTimeDays?.toString() ?? "", minQty: s?.minQty?.toString() ?? "", wearPart: s?.wearPart ?? false, notes: s?.notes ?? "",
      })} label="Сохранить настройки" />
      {s?.updatedBy && <p className="text-xs text-ink-3">{t("Изменил: {name}", { name: s.updatedBy.name })}</p>}
    </form>
  );
}

const importHint =
  "Таблица с товарами и настройками: столбец товара («Код», «Артикул» или «Наименование» — как в 1С) и любые из «Минимум», «Срок поставки, дней», «Закупочная цена», «Валюта», «Поставщик», «Направление», «Износная деталь» (да / +), «Примечание». Пустая ячейка настройку не стирает. Повторная загрузка ничего не задваивает.";

/** «Загрузить настройки» — минимумы, сроки, цены и поставщиков товаров из таблицы (goods.manage). */
export function GoodsImportButton() {
  return (
    <FileImport<GoodsImportResult>
      endpoint="/bff/api/goods/import"
      label="Загрузить настройки"
      checkTitle="Проверка файла"
      doneTitle="Загрузка настроек товаров"
      hint={importHint}
      ready={(r) => r.updated > 0}
      report={(r) => <GoodsImportReport result={r} />}
    />
  );
}

function GoodsImportReport({ result }: { result: GoodsImportResult }) {
  const t = useT();
  return (
    <div className="space-y-3 text-sm">
      <p className="text-ink-2">
        {t("Лист «{name}»", { name: result.sheet })} · {t("Строк: {n}", { n: result.rows })} · {t("найдено в 1С: {n}", { n: result.matched })} ·{" "}
        {result.dryRun ? t("будет изменено") : t("изменено")}: <b className="text-ink">{result.updated}</b> · {t("без изменений: {n}", { n: result.unchanged })}
      </p>
      <ImportColumns columns={result.columns} />
      {result.notFound.length > 0 && (
        <section>
          <h3 className="mb-1.5 text-xs font-semibold text-ink-3">{t("Не найдены в 1С ({n})", { n: result.notFound.length })}</h3>
          <ImportErrors errors={result.notFound} />
        </section>
      )}
      <ImportErrors errors={result.errors} />
    </div>
  );
}
