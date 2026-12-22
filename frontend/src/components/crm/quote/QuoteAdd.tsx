"use client";

import { useEffect, useId, useState } from "react";
import { BookOpen, Loader2, Search } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import type { StockItem } from "@/lib/crm";
import { groupedText, numText, parseNum, setLineUnit, unitLabel, type LineForm } from "@/lib/quote-form";
import { currencies, qtyText, type Currency, type LineSource, type QuoteCatalogItem } from "@/lib/quotes";
import { Chips, field, Field, focusRing, KpSheet, money, NumInput, primaryButton, secondaryButton, SourceChip, Suffixed, useQuote } from "./ui";

const currencySign: Record<Currency, string> = { UZS: "сум", EUR: "€", USD: "$" };

/**
 * Шторки добавления: «Со склада» — поиск товара с остатком и себестоимостью; «Под заказ» — каталог (оборудование, запчасти, справочник
 * закупок) или своя строка с закупкой и валютой; «Услуга» — себестоимость вручную. Без права «себестоимость» — вместо закупки цена клиенту.
 * Если в КП выбрано оборудование клиента — сверху «Для оборудования»: к какой единице привязать позицию (выбор запоминается).
 */
export function AddSheet({
  source,
  onClose,
  onAdd,
  unit,
  onUnit,
}: {
  source: LineSource | null;
  onClose: () => void;
  onAdd: (source: LineSource, patch: Partial<LineForm>) => void;
  unit: string | null;
  onUnit: (id: string | null) => void;
}) {
  const t = useT();
  const title = source === "Stock" ? t("Позиция со склада") : source === "Order" ? t("Позиция под заказ") : t("Работа или услуга");
  return (
    <KpSheet open={source !== null} onClose={onClose} title={title} size="md">
      <div className="space-y-4">
        <UnitPicker value={unit} onChange={onUnit} />
        {source === "Stock" && <StockSearch onPick={(patch) => onAdd("Stock", patch)} />}
        {source === "Order" && <OrderForm onAdd={(patch) => onAdd("Order", patch)} />}
        {source === "Manual" && <ServiceForm onAdd={(patch) => onAdd("Manual", patch)} />}
      </div>
    </KpSheet>
  );
}

/** «Для оборудования»: единицы КП по порядку и «Без привязки»; без выбранного в КП оборудования — не показывается. */
function UnitPicker({ value, onChange }: { value: string | null; onChange: (id: string | null) => void }) {
  const t = useT();
  const { form, equipment, editable, locked } = useQuote();
  if (form.equipmentIds.length === 0) return null;
  const items = [
    ...form.equipmentIds.map((id) => {
      const unit = equipment.find((e) => e.id === id);
      return { value: id, label: unit ? unitLabel(unit) : t("Оборудование") };
    }),
    { value: "", label: t("Без привязки") },
  ];
  return (
    <Field label={t("Для оборудования")} hint={locked ? t("КП по сервисной заявке — для оборудования заявки") : undefined}>
      <Chips label={t("Для оборудования")} value={value ?? ""} onChange={(v) => onChange(v || null)} items={items} disabled={!editable || locked} />
    </Field>
  );
}

function SearchInput({ value, onChange, placeholder, label }: { value: string; onChange: (v: string) => void; placeholder: string; label: string }) {
  return (
    <div className="relative">
      <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-[var(--kp-ink4)]" aria-hidden />
      <input value={value} onChange={(e) => onChange(e.target.value)} className={`${field} pl-9`} placeholder={placeholder} aria-label={label} autoFocus
        autoComplete="off" />
    </div>
  );
}

function StockSearch({ onPick }: { onPick: (patch: Partial<LineForm>) => void }) {
  const t = useT();
  const { seesCost, form } = useQuote();
  const [query, setQuery] = useState("");
  const [items, setItems] = useState<StockItem[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    let stale = false;
    const timer = setTimeout(() => {
      bff<StockItem[]>(`crm/quotes/stock?${new URLSearchParams({ q: query.trim() })}`)
        .then((list) => {
          if (stale) return;
          setItems(list);
          setError(null);
        })
        .catch((e) => !stale && (setItems([]), setError(e instanceof Error ? e.message : String(e))));
    }, 200);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  }, [query]);
  const inQuote = new Set(form.lines.map((l) => l.itemId).filter(Boolean));
  return (
    <div className="space-y-3">
      <SearchInput value={query} onChange={setQuery} placeholder={t("Название или артикул")} label={t("Поиск по складу")} />
      {error && <p className="text-sm text-[var(--kp-bad-ink)]">{error}</p>}
      <ul className="-mx-1 max-h-[min(420px,55vh)] overflow-y-auto" aria-label={t("Товары склада")}>
        {items === null ? (
          <li className="flex items-center gap-2 px-2 py-3 text-sm text-[var(--kp-ink3)]">
            <Loader2 className="size-4 animate-spin" aria-hidden /> {t("Поиск…")}
          </li>
        ) : items.length === 0 ? (
          <li className="px-2 py-3 text-sm text-[var(--kp-ink3)]">{t("На складе ничего не найдено")}</li>
        ) : (
          items.map((item) => (
            <li key={item.id}>
              <button
                type="button"
                onClick={() =>
                  onPick({
                    itemId: item.id,
                    sku: item.sku,
                    article: item.sku,
                    name: item.name,
                    unit: item.unit,
                    unitCost: seesCost ? numText(item.unitCost ?? null) : "",
                    costCurrency: "UZS",
                    available: item.available,
                  })
                }
                className={`flex w-full items-start gap-3 rounded-lg px-2 py-2.5 text-left hover:bg-[var(--kp-head)] ${focusRing}`}>
                <span className="min-w-0 flex-1">
                  <span className="block text-sm font-medium text-[var(--kp-ink)]">{item.name}</span>
                  <span className="mt-0.5 block text-[12px] text-[var(--kp-ink3)]">
                    {[item.sku, inQuote.has(item.id) ? t("уже в КП") : null].filter(Boolean).join(" · ")}
                  </span>
                </span>
                <span className="shrink-0 text-right text-[12px]">
                  <span className={`block font-medium ${item.available > 0 ? "text-[var(--kp-ok-ink)]" : "text-[var(--kp-bad-ink)]"}`}>
                    {t("на складе {n}", { n: `${qtyText(item.available)} ${item.unit}` })}
                  </span>
                  {seesCost && item.unitCost !== null && item.unitCost !== undefined ? (
                    <span className="mt-0.5 block tabular-nums text-[var(--kp-ink3)]">{t("себест. {v}", { v: money(item.unitCost) })}</span>
                  ) : !seesCost && item.lastPrice !== null ? (
                    <span className="mt-0.5 block tabular-nums text-[var(--kp-ink3)]">{t("продавали по {v}", { v: money(item.lastPrice) })}</span>
                  ) : null}
                </span>
              </button>
            </li>
          ))
        )}
      </ul>
    </div>
  );
}

const kindLabels: Record<QuoteCatalogItem["kind"], string> = { model: "Оборудование", part: "Запчасть", item: "Справочник закупок" };

function OrderForm({ onAdd }: { onAdd: (patch: Partial<LineForm>) => void }) {
  const t = useT();
  const { seesCost } = useQuote();
  const ids = { name: useId(), article: useId(), qty: useId(), cost: useId(), price: useId() };
  const [query, setQuery] = useState("");
  const [found, setFound] = useState<QuoteCatalogItem[] | null>(null);
  const [line, setLine] = useState({ itemId: null as string | null, name: "", article: "", unit: "шт.", quantity: "1", unitCost: "", costCurrency: "EUR" as Currency, price: "" });
  const [tried, setTried] = useState(false);
  useEffect(() => {
    if (query.trim().length < 2) {
      setFound(null);
      return;
    }
    let stale = false;
    const timer = setTimeout(() => {
      bff<QuoteCatalogItem[]>(`crm/quotes/catalog?${new URLSearchParams({ q: query.trim() })}`)
        .then((list) => !stale && setFound(list))
        .catch(() => !stale && setFound([]));
    }, 220);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  }, [query]);
  const qty = parseNum(line.quantity);
  const cost = parseNum(line.unitCost);
  const price = parseNum(line.price);
  const errors = {
    name: !line.name.trim() ? t("Укажите наименование") : null,
    qty: qty === null || qty <= 0 ? t("Укажите количество") : null,
    cost: seesCost && (cost === null || cost <= 0) ? t("Укажите закупочную цену") : null,
    price: !seesCost && (price === null || price <= 0) ? t("Укажите цену клиенту") : null,
  };
  const valid = !Object.values(errors).some(Boolean);
  const add = () => {
    setTried(true);
    if (!valid) return;
    onAdd({
      itemId: line.itemId,
      name: line.name.trim(),
      article: line.article.trim(),
      unit: line.unit.trim() || "шт.",
      quantity: line.quantity,
      unitCost: seesCost ? line.unitCost : "",
      costCurrency: line.costCurrency,
      price: seesCost ? "" : line.price,
    });
  };
  return (
    <div className="space-y-4">
      <div className="space-y-2">
        <SearchInput value={query} onChange={setQuery} placeholder={t("Каталог: модель, артикул, название")} label={t("Поиск в каталоге")} />
        {found !== null && (
          <ul className="max-h-56 overflow-y-auto rounded-lg border border-[var(--kp-border)]" aria-label={t("Каталог")}>
            {found.length === 0 ? (
              <li className="px-3 py-2.5 text-sm text-[var(--kp-ink3)]">{t("В каталоге не найдено — заполните строку ниже")}</li>
            ) : (
              found.map((c, i) => (
                <li key={`${c.kind}-${c.itemId ?? c.article ?? c.name}-${i}`}>
                  <button
                    type="button"
                    onClick={() => {
                      setLine((l) => ({
                        ...l,
                        itemId: c.itemId,
                        name: c.name,
                        article: c.article ?? "",
                        unit: c.unit ?? l.unit,
                        unitCost: c.purchasePrice !== null ? numText(c.purchasePrice) : l.unitCost,
                        costCurrency: (currencies as string[]).includes(c.currency ?? "") ? (c.currency as Currency) : l.costCurrency,
                      }));
                      setQuery("");
                    }}
                    className={`flex w-full items-start gap-3 px-3 py-2 text-left hover:bg-[var(--kp-head)] ${focusRing}`}>
                    <BookOpen className="mt-0.5 size-4 shrink-0 text-[var(--kp-ink4)]" aria-hidden />
                    <span className="min-w-0 flex-1">
                      <span className="block text-sm text-[var(--kp-ink)]">{c.name}</span>
                      <span className="block text-[12px] text-[var(--kp-ink3)]">{[t(kindLabels[c.kind]), c.article, c.note].filter(Boolean).join(" · ")}</span>
                    </span>
                    {seesCost && c.purchasePrice !== null && (
                      <span className="shrink-0 text-[12px] tabular-nums text-[var(--kp-ink2)]">
                        {groupedText(c.purchasePrice)} {currencySign[(c.currency as Currency) ?? "EUR"] ?? c.currency}
                      </span>
                    )}
                  </button>
                </li>
              ))
            )}
          </ul>
        )}
      </div>
      <div className="grid gap-3 sm:grid-cols-[minmax(0,1fr)_140px]">
        <Field label={t("Наименование")} htmlFor={ids.name} error={tried ? errors.name : null}>
          <input id={ids.name} value={line.name} onChange={(e) => setLine({ ...line, name: e.target.value })} className={field} maxLength={500} />
        </Field>
        <Field label={t("Артикул")} htmlFor={ids.article}>
          <input id={ids.article} value={line.article} onChange={(e) => setLine({ ...line, article: e.target.value })} className={field} maxLength={100} />
        </Field>
      </div>
      <div className="grid grid-cols-[90px_minmax(0,1fr)] gap-3">
        <Field label={t("Кол-во")} htmlFor={ids.qty} error={tried ? errors.qty : null}>
          <input id={ids.qty} value={line.quantity} onChange={(e) => setLine({ ...line, quantity: e.target.value })} className={`${field} text-right`} inputMode="decimal" />
        </Field>
        {seesCost ? (
          <Field label={t("Закупка за ед.")} htmlFor={ids.cost} error={tried ? errors.cost : null}
            hint={t("Себестоимость = закупка × курс + пошлина + доля логистики")}>
            <div className="flex gap-2">
              <NumInput id={ids.cost} value={line.unitCost} onChange={(e) => setLine({ ...line, unitCost: e.target.value })} className={`${field} text-right`} />
              <select value={line.costCurrency} onChange={(e) => setLine({ ...line, costCurrency: e.target.value as Currency })} className={`${field} w-24`}
                aria-label={t("Валюта закупки")}>
                {currencies.map((c) => (
                  <option key={c} value={c}>
                    {c}
                  </option>
                ))}
              </select>
            </div>
          </Field>
        ) : (
          <Field label={t("Цена клиенту за ед.")} htmlFor={ids.price} error={tried ? errors.price : null}>
            <Suffixed suffix={t("сум")}>
              <input id={ids.price} value={line.price} onChange={(e) => setLine({ ...line, price: e.target.value })} className={`${field} pr-12 text-right`}
                inputMode="numeric" />
            </Suffixed>
          </Field>
        )}
      </div>
      <div className="flex justify-end">
        <button type="button" onClick={add} className={primaryButton}>
          {t("Добавить позицию")}
        </button>
      </div>
    </div>
  );
}

function ServiceForm({ onAdd }: { onAdd: (patch: Partial<LineForm>) => void }) {
  const t = useT();
  const { seesCost } = useQuote();
  const ids = { name: useId(), qty: useId(), cost: useId() };
  const [line, setLine] = useState({ name: "", quantity: "1", unit: "усл.", value: "" });
  const [tried, setTried] = useState(false);
  const qty = parseNum(line.quantity);
  const value = parseNum(line.value);
  const errors = {
    name: !line.name.trim() ? t("Укажите, что за работа") : null,
    qty: qty === null || qty <= 0 ? t("Укажите количество") : null,
    value: value === null || value <= 0 ? (seesCost ? t("Укажите себестоимость") : t("Укажите цену клиенту")) : null,
  };
  const add = () => {
    setTried(true);
    if (Object.values(errors).some(Boolean)) return;
    onAdd({
      name: line.name.trim(),
      quantity: line.quantity,
      unit: line.unit,
      unitCost: seesCost ? line.value : "",
      costCurrency: "UZS",
      price: seesCost ? "" : line.value,
    });
  };
  return (
    <div className="space-y-4">
      <Field label={t("Работа, услуга")} htmlFor={ids.name} error={tried ? errors.name : null}>
        <input id={ids.name} value={line.name} onChange={(e) => setLine({ ...line, name: e.target.value })} className={field} maxLength={500} autoFocus
          placeholder={t("Выезд инженера, монтаж, пусконаладка")} />
      </Field>
      <div className="grid grid-cols-[90px_minmax(0,1fr)] gap-3">
        <Field label={t("Кол-во")} htmlFor={ids.qty} error={tried ? errors.qty : null}>
          <input id={ids.qty} value={line.quantity} onChange={(e) => setLine({ ...line, quantity: e.target.value })} className={`${field} text-right`} inputMode="decimal" />
        </Field>
        <Field label={seesCost ? t("Себестоимость за ед.") : t("Цена клиенту за ед.")} htmlFor={ids.cost} error={tried ? errors.value : null}
          hint={seesCost ? t("Цена посчитается по марже КП") : undefined}>
          <Suffixed suffix={t("сум")}>
            <input id={ids.cost} value={line.value} onChange={(e) => setLine({ ...line, value: e.target.value })} className={`${field} pr-12 text-right`}
              inputMode="numeric" />
          </Suffixed>
        </Field>
      </div>
      <Field label={t("Единица")}>
        <Chips
          label={t("Единица")}
          value={line.unit}
          onChange={(unit) => setLine({ ...line, unit })}
          items={[
            { value: "усл.", label: t("усл.") },
            { value: "ч", label: t("ч") },
            { value: "выезд", label: t("выезд") },
            { value: "компл.", label: t("компл.") },
          ]}
        />
      </Field>
      <div className="flex justify-end">
        <button type="button" onClick={add} className={primaryButton}>
          {t("Добавить услугу")}
        </button>
      </div>
    </div>
  );
}

/** Шторка позиции: наименование, артикул, единица, источник, закупка и валюта (видит себестоимость); правки — сразу в форме. */
export function LineSheet({ lineKey, onClose }: { lineKey: string | null; onClose: () => void }) {
  const t = useT();
  const { form, set, setLine, editable, locked, seesCost, calc } = useQuote();
  const index = form.lines.findIndex((l) => l.key === lineKey);
  const line = index >= 0 ? form.lines[index] : null;
  const ids = { name: useId(), article: useId(), unit: useId(), cost: useId() };
  return (
    <KpSheet
      open={line !== null}
      onClose={onClose}
      title={line ? t("Позиция {n}", { n: index + 1 }) : ""}
      subtitle={line?.name}
      footer={
        <div className="flex justify-end">
          <button type="button" onClick={onClose} className={secondaryButton}>
            {t("Готово")}
          </button>
        </div>
      }>
      {line && (
        <div className="space-y-4">
          <UnitPicker value={line.equipmentId} onChange={(id) => set({ lines: setLineUnit(form, line.key, id) })} />
          <Field label={t("Наименование")} htmlFor={ids.name}>
            <input id={ids.name} value={line.name} onChange={(e) => setLine(line.key, { name: e.target.value })} className={field} maxLength={500}
              disabled={!editable || locked} />
          </Field>
          <div className="grid grid-cols-[minmax(0,1fr)_110px] gap-3">
            <Field label={t("Артикул")} htmlFor={ids.article}>
              <input id={ids.article} value={line.article} onChange={(e) => setLine(line.key, { article: e.target.value })} className={field} maxLength={100}
                disabled={!editable} />
            </Field>
            <Field label={t("Ед.")} htmlFor={ids.unit}>
              <input id={ids.unit} value={line.unit} onChange={(e) => setLine(line.key, { unit: e.target.value })} className={field} maxLength={16} disabled={!editable} />
            </Field>
          </div>
          <Field label={t("Источник")}>
            {editable && !locked && !line.itemId ? (
              <Chips
                label={t("Источник")}
                value={line.source}
                onChange={(source) => setLine(line.key, { source, ...(source === "Order" && line.costCurrency === "UZS" && !line.unitCost ? { costCurrency: "EUR" as Currency } : {}) })}
                items={[
                  { value: "Order" as LineSource, label: t("Под заказ") },
                  { value: "Manual" as LineSource, label: t("Услуга") },
                ]}
              />
            ) : (
              <SourceChip source={line.source} />
            )}
          </Field>
          {seesCost && (
            <Field
              label={line.source === "Order" ? t("Закупка за ед.") : t("Себестоимость за ед.")}
              htmlFor={ids.cost}
              hint={
                line.source === "Order"
                  ? t("Под заказ: себестоимость = закупка × курс + пошлина {d} % + доля сертификата и логистики", { d: form.duty || "0" })
                  : line.source === "Stock"
                    ? t("Последняя цена прихода на склад; можно поправить")
                    : undefined
              }>
              <div className="flex gap-2">
                <NumInput id={ids.cost} value={line.unitCost} onChange={(e) => setLine(line.key, { unitCost: e.target.value })} className={`${field} text-right`}
                  disabled={!editable} />
                <select value={line.costCurrency} onChange={(e) => setLine(line.key, { costCurrency: e.target.value as Currency })} className={`${field} w-24`}
                  aria-label={t("Валюта")} disabled={!editable}>
                  {currencies.map((c) => (
                    <option key={c} value={c}>
                      {c}
                    </option>
                  ))}
                </select>
              </div>
            </Field>
          )}
          {seesCost && calc.lines[index]?.landedCost != null && (
            <p className="rounded-lg bg-[var(--kp-head)] px-3 py-2.5 text-[12.5px] text-[var(--kp-ink2)]">
              {t("Себестоимость единицы: {v} сум", { v: money(calc.lines[index]!.landedCost) })}
            </p>
          )}
          {line.source === "Stock" && line.available !== null && (
            <p className="text-[12.5px] text-[var(--kp-ink3)]">{t("На складе доступно: {n} {u}", { n: qtyText(line.available), u: line.unit })}</p>
          )}
        </div>
      )}
    </KpSheet>
  );
}
