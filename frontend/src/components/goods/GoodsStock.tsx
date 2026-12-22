"use client";

import { useEffect, useRef, useState } from "react";
import { Loader2 } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { FileImport, ImportColumns, ImportErrors } from "@/components/procurement/FileImport";
import { Field, FormFooter, Info, input, json, numOrNull, orNull, td, th, useCrmAction, area } from "@/components/crm/CrmKit";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, monthLabel, qty, sum } from "@/lib/crm";
import {
  coverLabel,
  exactSum,
  goodsStatusLabels,
  goodsStatusTone,
  stockImportReady,
  type GoodsImportResult,
  type GoodsItemCard,
  type GoodsOptions,
  type GoodsStatus,
  type GoodsStockImportResult,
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

/**
 * Карточка товара: показатели, продажи и закупки по месяцам, остаток по складам, последние закупки, настройки (goods.manage).
 * focusPrice — открыта из плана закупок по «Нет цены — задать»: поле закупочной цены сразу в фокусе.
 */
export function GoodsItemSheet({ itemId, months, options, onClose, manages, focusPrice = false }: {
  itemId: string | null;
  months: number;
  options: GoodsOptions;
  onClose: () => void;
  manages: boolean;
  focusPrice?: boolean;
}) {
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
            <GoodsSettingsForm card={shown} options={options} onSaved={() => setVersion((v) => v + 1)} focusPrice={focusPrice} />
          ) : (
            shown.settings?.notes && <Info label="Примечание">{shown.settings.notes}</Info>
          )}
        </div>
      )}
    </Sheet>
  );
}

function GoodsSettingsForm({ card, options, onSaved, focusPrice }: { card: GoodsItemCard; options: GoodsOptions; onSaved: () => void; focusPrice: boolean }) {
  const t = useT();
  const s = card.settings;
  const priceRef = useRef<HTMLInputElement>(null);
  useEffect(() => {
    if (!focusPrice) return;
    priceRef.current?.scrollIntoView({ block: "center" });
    priceRef.current?.focus({ preventScroll: true });
  }, [focusPrice]);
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
            <input ref={priceRef} className={input} inputMode="decimal" value={state.purchasePrice} onChange={(e) => set({ purchasePrice: e.target.value })} />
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

const stockImportHint =
  "Остатки склада на дату, пока 1С не подключена. Над таблицей — строка «Остатки на ДД.ММ.ГГГГ» (или заголовок ведомости 1С «… за 01.01.2025 - 22.12.2026»); столбцы «Номенклатура», «Количество», «Сумма» и при желании «Артикул», «Группа», «Счёт» (по умолчанию 2910), «Единица». Файл заменяет остатки своего месяца; повторная загрузка ничего не задваивает. Когда остатки начнут приходить из 1С, файл учитываться перестанет.";

/** «Загрузить остатки» — остатки склада из файла ведомости 1С, пока 1С не подключена (goods.manage). Ошибка в файле — загрузка закрыта. */
export function GoodsStockImportButton() {
  return (
    <FileImport<GoodsStockImportResult>
      endpoint="/bff/api/goods/stock-import"
      label="Загрузить остатки"
      checkTitle="Проверка файла остатков"
      doneTitle="Загрузка остатков"
      hint={stockImportHint}
      ready={stockImportReady}
      report={(r) => <GoodsStockImportReport result={r} />}
    />
  );
}

function GoodsStockImportReport({ result: r }: { result: GoodsStockImportResult }) {
  const t = useT();
  const changes = r.created + r.updated + r.removed;
  return (
    <div className="space-y-3 text-sm">
      <p className="text-ink-2">
        {t("Лист «{name}»", { name: r.sheet })} · <b className="text-ink">{t("Остатки на {date}", { date: dateLabel(r.date) })}</b>
      </p>
      <dl className="grid grid-cols-2 gap-2 sm:grid-cols-3">
        {[
          { label: "Позиций с остатком", value: qty(r.positions) },
          { label: "Количество, всего", value: qty(r.quantity) },
          { label: "Сумма, сум", value: exactSum(r.amount) },
        ].map((x) => (
          <div key={x.label} className="min-w-0 rounded-xl bg-muted px-3 py-2">
            <dt className="truncate text-xs text-ink-3">{t(x.label)}</dt>
            <dd className="truncate font-semibold tabular-nums text-ink">{x.value}</dd>
          </div>
        ))}
      </dl>
      <p className="text-ink-2">
        {t("Строк: {n}", { n: r.rows })} · {t("нулевых пропущено: {n}", { n: r.zero })}
        {r.merged > 0 && <> · {t("повторы сложены: {n}", { n: r.merged })}</>}
      </p>
      {r.errors.length === 0 && (
        <p className="text-ink-2">
          {r.dryRun ? t("будет добавлено") : t("добавлено")}: <b className="text-ink">{r.created}</b> · {r.dryRun ? t("будет изменено") : t("изменено")}:{" "}
          <b className="text-ink">{r.updated}</b> · {r.dryRun ? t("будет убрано") : t("убрано")}: <b className="text-ink">{r.removed}</b> ·{" "}
          {t("без изменений: {n}", { n: r.unchanged })} · {t("новых товаров: {n}", { n: r.newItems })}
        </p>
      )}
      {r.replaces && (
        <p className="rounded-xl bg-[var(--gd-warn-soft)] px-3 py-2 text-[var(--gd-warn-ink)]">
          {r.dryRun
            ? t("Остатки на {date} этого месяца заменятся: позиций, которых нет в файле, на складе не останется.", { date: dateLabel(r.replaces) })
            : t("Остатки на {date} заменены.", { date: dateLabel(r.replaces) })}
        </p>
      )}
      {r.errors.length === 0 && r.dryRun && changes === 0 && r.positions > 0 && <p className="text-ink-2">{t("Эти остатки уже загружены — менять нечего.")}</p>}
      <ImportColumns columns={r.columns} />
      {r.errors.length > 0 && (
        <p className="font-medium text-[var(--gd-bad-ink)]">{t("В файле ошибки — пока их не исправить, остатки не загрузятся: неполные остатки хуже никаких.")}</p>
      )}
      <ImportErrors errors={r.errors} />
    </div>
  );
}
