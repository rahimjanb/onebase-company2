"use client";

import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { Ban, ExternalLink, Loader2, PackageCheck, Truck } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { FileImport, ImportColumns, ImportErrors } from "@/components/procurement/FileImport";
import { Field, FormFooter, Info, input, json, numOrNull, orNull, td, th, useCrmAction, area } from "@/components/crm/CrmKit";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, monthLabel, qty, sum } from "@/lib/crm";
import {
  actualQty,
  coverLabel,
  exactSum,
  goodsCountHref,
  goodsStatusLabels,
  goodsStatusTone,
  salesImportReady,
  stockImportReady,
  type GoodsImportResult,
  type GoodsItemCard,
  type GoodsOptions,
  type GoodsSalesImportResult,
  type GoodsStatus,
  type GoodsStockImportResult,
} from "@/lib/goods";
import { todayInTashkent } from "@/lib/tasks";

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
 * Карточка товара: показатели, заказы поставщику («Заказано»), последний пересчёт и «не списано в 1С», склад OneBase с тем же артикулом,
 * продажи и закупки по месяцам, остаток по складам, последние закупки, настройки (goods.manage). Маржа — тому, кто её видит.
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
            {(r.unrecorded ?? 0) > 0 && (
              <Info label="Фактически">
                {qty(actualQty(r))} <span className="text-xs text-[var(--gd-bad)]">{t("не списано {n}", { n: qty(r.unrecorded!) })}</span>
              </Info>
            )}
            <Info label="Себестоимость, сум">{sum(r.value)}</Info>
            <Info label="Расход в месяц">{r.perMonth ? qty(r.perMonth) : "—"}</Info>
            <Info label="Хватит, мес">{coverLabel(r.coverMonths)}</Info>
            <Info label="Страховой запас">
              {r.safetyQty ? `${qty(r.safetyQty)} ${r.unit ?? ""}` : "—"}{" "}
              <span className="text-xs text-ink-3">{r.safetySet ? t("{n} мес.", { n: qty(r.safetyMonths ?? 0) }) : t("{n} мес. по умолчанию", { n: qty(r.safetyMonths ?? 1) })}</span>
            </Info>
            <Info label="Закончится">{dateLabel(r.runOut)}</Info>
            <Info label="Заказать до">{dateLabel(r.orderBy)}</Info>
            {(r.onOrder ?? 0) > 0 && <Info label="Заказано">{`${qty(r.onOrder!)} ${r.unit ?? ""}${r.onOrderBy ? ` · ${t("ждём {date}", { date: dateLabel(r.onOrderBy) })}` : ""}`}</Info>}
            {r.packQty ? <Info label="В коробке">{`${qty(r.packQty)} ${r.unit ?? ""}`}</Info> : null}
            {(r.excess ?? 0) > 0 && <Info label="Лишний запас">{`${qty(r.excess!)} ${r.unit ?? ""} · ${sum(r.excessValue ?? 0)}`}</Info>}
            <Info label="Последняя продажа">{dateLabel(r.lastSale)}</Info>
            <Info label="Последняя закупка">{dateLabel(r.lastPurchase)}</Info>
            <Info label="Поставщик">{r.supplier ?? "—"}</Info>
            {shown.seesMargin && (
              <>
                <Info label="Цена продажи, сум">{r.salePrice != null ? sum(r.salePrice) : "—"}</Info>
                <Info label="Маржа">
                  {r.margin != null ? (
                    <span className={r.margin < 0 ? "font-semibold text-[var(--gd-bad)]" : ""}>{`${qty(r.margin)}%`}</span>
                  ) : (
                    "—"
                  )}
                  {r.marginSum != null && <span className="text-xs text-ink-3"> · {t("{sum} сум за период", { sum: sum(r.marginSum) })}</span>}
                </Info>
              </>
            )}
          </div>
          <GoodsOrders card={shown} manages={manages && shown.canEdit} onChanged={() => setVersion((v) => v + 1)} />
          {shown.lastCount && <LastCount card={shown} manages={manages && shown.canEdit} onChanged={() => setVersion((v) => v + 1)} />}
          {shown.store && shown.store.length > 0 && (
            <section>
              <h3 className="mb-1.5 text-xs font-semibold text-ink-3">{t("Склад OneBase — тот же артикул")}</h3>
              <table className="w-full border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Позиция")}</th>
                    <th className={numTh}>{t("На складе")}</th>
                    <th className={numTh}>{t("Резерв")}</th>
                    <th className={numTh}>{t("Доступно")}</th>
                  </tr>
                </thead>
                <tbody>
                  {shown.store.map((x) => (
                    <tr key={x.id}>
                      <td className={td}>
                        <Link href={`/warehouse?item=${encodeURIComponent(x.id)}`} className="inline-flex items-center gap-1 text-accent hover:underline">
                          {x.name} <ExternalLink className="size-3.5" aria-hidden />
                        </Link>
                        <span className="block text-xs text-ink-3">{x.sku}</span>
                      </td>
                      <td className={num}>{qty(x.onHand)}</td>
                      <td className={num}>{x.reserved ? qty(x.reserved) : "—"}</td>
                      <td className={num}>{qty(x.available)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}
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
    packQty: s?.packQty?.toString() ?? "",
    safetyMonths: s?.safetyMonths?.toString() ?? "",
  });
  const [run, busy, error, setError] = useCrmAction();
  const set = (patch: Partial<typeof state>) => setState((x) => ({ ...x, ...patch }));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = [["Закупочная цена", state.purchasePrice], ["Срок поставки", state.leadTimeDays], ["Минимальный остаток", state.minQty], ["В коробке", state.packQty],
      ["Страховой запас", state.safetyMonths]].find(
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
      packQty: numOrNull(state.packQty),
      safetyMonths: numOrNull(state.safetyMonths),
    }));
    if (ok) onSaved();
  };
  return (
    <form id="crm-form" onSubmit={submit} className="space-y-3 rounded-xl border border-line p-3">
      <h3 className="text-sm font-semibold text-ink">{t("Настройки товара")}</h3>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Минимальный остаток" hint={t("ниже — заказать сразу")}>
          <input className={input} inputMode="decimal" value={state.minQty} onChange={(e) => set({ minQty: e.target.value })} />
        </Field>
        <Field label="Страховой запас, мес" hint={t("сверх срока поставки; пусто — {n} мес.", { n: 1 })}>
          <input className={input} inputMode="decimal" value={state.safetyMonths} onChange={(e) => set({ safetyMonths: e.target.value })} />
        </Field>
        <Field label="В коробке, шт" hint={t("заказ — целыми коробками; пусто — поштучно")}>
          <input className={input} inputMode="decimal" value={state.packQty} onChange={(e) => set({ packQty: e.target.value })} />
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
        packQty: s?.packQty?.toString() ?? "", safetyMonths: s?.safetyMonths?.toString() ?? "",
      })} label="Сохранить настройки" />
      {s?.updatedBy && <p className="text-xs text-ink-3">{t("Изменил: {name}", { name: s.updatedBy.name })}</p>}
    </form>
  );
}

const importHint =
  "Таблица с товарами и настройками: столбец товара («Код», «Артикул» или «Наименование» — как в 1С) и любые из «Минимум», «Срок поставки, дней», «Закупочная цена», «Валюта», «Поставщик», «Направление», «Износная деталь» (да / +), «Примечание», «В коробке», «Страховой запас, мес». Пустая ячейка настройку не стирает. Повторная загрузка ничего не задваивает.";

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

const orderStatusLabels: Record<string, string> = { Open: "Едет", Received: "Пришло", Cancelled: "Отменён" };

/**
 * «Заказано»: заказы поставщику по товару — сколько, сколько ещё едет (закупки 1С после даты заказа гасят), когда ждём; «Пришло» и
 * «Отменить» у открытых; форма «Отметить заказ» (goods.manage).
 */
function GoodsOrders({ card, manages, onChanged }: { card: GoodsItemCard; manages: boolean; onChanged: () => void }) {
  const t = useT();
  const r = card.row;
  const orders = card.orders ?? [];
  const [form, setForm] = useState<{ quantity: string; expectedOn: string; supplier: string; note: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const post = async (path: string, body?: unknown) => {
    setBusy(true);
    setError(null);
    try {
      await bff(path, { method: "POST", body: body === undefined ? undefined : JSON.stringify(body) });
      setForm(null);
      onChanged();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!form) return;
    const quantity = numOrNull(form.quantity);
    if (quantity === null || quantity <= 0) {
      setError(t("Заказано: количество больше нуля."));
      return;
    }
    void post("goods/orders", { lines: [{ itemId: r.itemId, quantity, expectedOn: orNull(form.expectedOn), supplier: orNull(form.supplier), note: orNull(form.note) }] });
  };
  if (orders.length === 0 && !manages) return null;
  return (
    <section>
      <div className="mb-1.5 flex items-center justify-between gap-2">
        <h3 className="text-xs font-semibold text-ink-3">{t("Заказано поставщику")}</h3>
        {manages && !form && (
          <button type="button" onClick={() => setForm({ quantity: "", expectedOn: "", supplier: r.supplier ?? "", note: "" })}
            className="inline-flex items-center gap-1 text-sm font-medium text-accent hover:underline">
            <Truck className="size-4" aria-hidden /> {t("Отметить заказ")}
          </button>
        )}
      </div>
      {form && (
        <form onSubmit={submit} className="mb-3 grid gap-2 rounded-xl border border-line p-3 sm:grid-cols-2">
          <Field label="Сколько заказали">
            <input className={input} inputMode="decimal" value={form.quantity} onChange={(e) => setForm({ ...form, quantity: e.target.value })} autoFocus />
          </Field>
          <Field label="Ждём" hint={t("пусто — сегодня + срок поставки ({n} дн.)", { n: r.leadTimeDays })}>
            <input type="date" className={input} min={todayInTashkent()} value={form.expectedOn} onChange={(e) => setForm({ ...form, expectedOn: e.target.value })} />
          </Field>
          <Field label="Поставщик">
            <input className={input} value={form.supplier} onChange={(e) => setForm({ ...form, supplier: e.target.value })} />
          </Field>
          <Field label="Примечание">
            <input className={input} value={form.note} onChange={(e) => setForm({ ...form, note: e.target.value })} placeholder={t("счёт, номер заказа")} />
          </Field>
          <div className="flex justify-end gap-2 sm:col-span-2">
            <button type="button" onClick={() => setForm(null)} className="h-9 rounded-lg border border-line px-3 text-sm">
              {t("Отмена")}
            </button>
            <button type="submit" disabled={busy} className="inline-flex h-9 items-center gap-1.5 rounded-lg bg-accent px-3 text-sm font-semibold text-white disabled:opacity-50">
              {busy && <Loader2 className="size-4 animate-spin" aria-hidden />}
              {t("Отметить заказ")}
            </button>
          </div>
        </form>
      )}
      <ErrorNote text={error} />
      {orders.length === 0 ? (
        <p className="text-sm text-ink-3">{t("Открытых заказов нет. Отметьте заказ — план закупок и «Заказать сейчас» его учтут.")}</p>
      ) : (
        <table className="w-full border-collapse">
          <tbody>
            {orders.map((o) => (
              <tr key={o.id}>
                <td className={`${td} whitespace-nowrap`}>{dateLabel(o.orderedOn)}</td>
                <td className={td}>
                  {o.supplier ?? "—"}
                  {o.note && <span className="block text-xs text-ink-3">{o.note}</span>}
                </td>
                <td className={num}>
                  {qty(o.quantity)}
                  {o.status === "Open" && o.outstanding < o.quantity && <span className="block text-xs text-ink-3">{t("едет {n}", { n: qty(o.outstanding) })}</span>}
                </td>
                <td className={`${td} whitespace-nowrap text-xs`}>
                  <span className={o.status === "Open" ? "text-[var(--gd-link)]" : "text-ink-3"}>{t(orderStatusLabels[o.status] ?? o.status)}</span>
                  {o.status === "Open" && o.expectedOn && <span className="block text-ink-3">{t("ждём {date}", { date: dateLabel(o.expectedOn) })}</span>}
                </td>
                <td className={`${td} whitespace-nowrap text-right`}>
                  {manages && o.status === "Open" && (
                    <span className="inline-flex gap-1">
                      <button type="button" disabled={busy} onClick={() => post(`goods/orders/${o.id}/received`)} title={t("Пришло")} aria-label={t("Пришло")}
                        className="grid size-8 place-items-center rounded-lg text-ink-2 hover:bg-muted hover:text-ok">
                        <PackageCheck className="size-4" aria-hidden />
                      </button>
                      <button type="button" disabled={busy} onClick={() => post(`goods/orders/${o.id}/cancel`)} title={t("Отменить заказ")} aria-label={t("Отменить заказ")}
                        className="grid size-8 place-items-center rounded-lg text-ink-2 hover:bg-muted hover:text-bad">
                        <Ban className="size-4" aria-hidden />
                      </button>
                    </span>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

/** Последний проведённый пересчёт: посчитано и по 1С, недостача, уже списано в 1С; «Учтено в 1С» — недостача больше не показывается. */
function LastCount({ card, manages, onChanged }: { card: GoodsItemCard; manages: boolean; onChanged: () => void }) {
  const t = useT();
  const c = card.lastCount!;
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const left = card.row.unrecorded ?? 0;
  const mark = async (value: boolean) => {
    setBusy(true);
    setError(null);
    try {
      await bff(`goods/counts/${c.id}/recorded?value=${value}`, { method: "POST" });
      onChanged();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <section className={`rounded-xl border p-3 ${left > 0 ? "border-[var(--gd-bad-line)] bg-[var(--gd-bad-soft)]" : "border-line"}`}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-xs font-semibold text-ink-3">
          <Link href={goodsCountHref(c.id)} className="hover:underline">
            {t("Пересчёт {date}", { date: dateLabel(c.date) })}
          </Link>
        </h3>
        {manages && c.shortage > 0 && (
          <button type="button" disabled={busy} onClick={() => mark(!c.recorded)} className="text-sm font-medium text-accent hover:underline disabled:opacity-50">
            {c.recorded ? t("Снять «Учтено в 1С»") : t("Учтено в 1С")}
          </button>
        )}
      </div>
      <p className="mt-1 text-sm text-ink-2">
        {t("Посчитано {counted}, по 1С {book}", { counted: qty(c.counted), book: qty(c.book) })}
        {c.shortage > 0 && <> · {t("недостача {n}", { n: qty(c.shortage) })}</>}
        {c.writtenOff > 0 && <> · {t("1С списала {n}", { n: qty(c.writtenOff) })}</>}
      </p>
      {left > 0 && (
        <p className="mt-1 text-sm font-medium text-[var(--gd-bad-ink)]">
          {t("Не списано в 1С: {n} на {sum} сум — «Хватит на» и план считают без них.", { n: qty(left), sum: sum(card.row.unrecordedValue ?? 0) })}
        </p>
      )}
      {c.recorded && <p className="mt-1 text-xs text-ink-3">{t("Отмечено «Учтено в 1С».")}</p>}
      <ErrorNote text={error} />
    </section>
  );
}

const salesImportHint =
  "Продажи из файла, пока в 1С их нет: журнал продаж или отчёт «Продажи» из 1С в Excel. Столбцы «Дата», «Количество» и товар («Номенклатура», «Код» или «Артикул»), можно ещё «Сумма» (выручка, сум), «Документ», «Покупатель», «Группа». Возврат — количество с минусом. Файл заменяет продажи прежних файлов за свой период. Когда продажи начнут приходить из 1С, файл учитываться перестанет.";

/** «Загрузить продажи» — продажи из файла для расхода и плана, пока продаж из 1С нет (goods.manage). Ошибка в файле — загрузка закрыта. */
export function GoodsSalesImportButton() {
  return (
    <FileImport<GoodsSalesImportResult>
      endpoint="/bff/api/goods/sales-import"
      label="Загрузить продажи"
      checkTitle="Проверка файла продаж"
      doneTitle="Загрузка продаж"
      hint={salesImportHint}
      ready={salesImportReady}
      report={(r) => <GoodsSalesImportReport result={r} />}
    />
  );
}

function GoodsSalesImportReport({ result: r }: { result: GoodsSalesImportResult }) {
  const t = useT();
  return (
    <div className="space-y-3 text-sm">
      <p className="text-ink-2">
        {t("Лист «{name}»", { name: r.sheet })}
        {r.from && r.to && (
          <>
            {" "}
            · <b className="text-ink">{t("Продажи за {from} – {to}", { from: dateLabel(r.from), to: dateLabel(r.to) })}</b>
          </>
        )}
      </p>
      <dl className="grid grid-cols-2 gap-2 sm:grid-cols-3">
        {[
          { label: "Строк с продажами", value: qty(r.lines) },
          { label: "Количество, всего", value: qty(r.quantity) },
          { label: "Выручка, сум", value: exactSum(r.revenue) },
        ].map((x) => (
          <div key={x.label} className="min-w-0 rounded-xl bg-muted px-3 py-2">
            <dt className="truncate text-xs text-ink-3">{t(x.label)}</dt>
            <dd className="truncate font-semibold tabular-nums text-ink">{x.value}</dd>
          </div>
        ))}
      </dl>
      <p className="text-ink-2">
        {t("Строк: {n}", { n: r.rows })} · {t("товаров найдено: {n}", { n: r.matched })} · {t("новых товаров: {n}", { n: r.newItems })}
      </p>
      {r.replaced > 0 && (
        <p className="rounded-xl bg-[var(--gd-warn-soft)] px-3 py-2 text-[var(--gd-warn-ink)]">
          {r.dryRun
            ? t("Продажи прежних файлов за этот период ({n} строк) заменятся.", { n: r.replaced })
            : t("Продажи прежних файлов за этот период заменены ({n} строк).", { n: r.replaced })}
        </p>
      )}
      <ImportColumns columns={r.columns} />
      {r.errors.length > 0 && <p className="font-medium text-[var(--gd-bad-ink)]">{t("В файле ошибки — пока их не исправить, продажи не загрузятся.")}</p>}
      <ImportErrors errors={r.errors} />
    </div>
  );
}
