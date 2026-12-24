"use client";

import { Fragment, useId, useRef, useState } from "react";
import { Cog, FileUp, GripVertical, ListOrdered, PackageSearch, Plus, RotateCcw, Trash2, Truck, Wrench } from "lucide-react";
import { useT } from "@/i18n/client";
import { costParts, groupedText, parseNum, unitHeads, unitLabel, type LineForm } from "@/lib/quote-form";
import { marginTone, priceAt, qtyText, shortMoney, type LineSource } from "@/lib/quotes";
import s from "./quote.module.css";
import { Card, fieldSm, focusRing, money, pct, secondaryButton, SourceChip, useQuote } from "./ui";

export type SpecActions = {
  onAdd: (source: LineSource) => void;
  /** «Из инвойса»: распознать PDF поставщика (только тому, кто видит себестоимость). */
  onInvoice?: () => void;
  onRemove: (key: string) => void;
  onMove: (key: string, to: number) => void;
  onEdit: (key: string) => void;
};

/**
 * Шаг 2 «Спецификация»: таблица (№ | Позиция | Источник | Кол-во | Себест. за ед. | Маржа | Цена за ед. | Сумма) на компьютере и карточки
 * позиций на телефоне; перетаскивание строк (и стрелки на ручке), удаление с «Отменить», добавление со склада, под заказ и услуги.
 * Порядок Tab в строке: количество → маржа → цена; Enter в цене последней строки — поиск по складу.
 */
export function QuoteSpec(actions: SpecActions) {
  const t = useT();
  const { form, calc, editable, locked, seesCost } = useQuote();
  const count = form.lines.length;
  const heads = unitHeads(form.lines);
  return (
    <Card
      icon={<ListOrdered className="size-4" />}
      title={t("Спецификация")}
      step={2}
      action={count > 0 ? <span className="text-[12.5px] text-[var(--kp-ink3)]">{t("{n} поз.", { n: count })}</span> : undefined}
      bodyClass="">
      {count === 0 ? (
        <EmptySpec {...actions} />
      ) : (
        <>
          <div className={`${s.spec} max-md:hidden`}>
            <div className={`${seesCost ? s.row : s.rowBlind} border-b border-[var(--kp-divider)] bg-[var(--kp-head)] px-5 py-2.5 text-[11.5px] font-medium uppercase tracking-[0.02em] text-[var(--kp-ink3)]`}
              aria-hidden>
              <span>№</span>
              <span>{t("Позиция")}</span>
              <span className={s.colSource}>{t("Источник")}</span>
              <span className="text-right">{t("Кол-во")}</span>
              {seesCost && <span className="text-right">{t("Себест. за ед.")}</span>}
              {seesCost && <span className="text-right">{t("Маржа")} ✎</span>}
              <span className="text-right">{t("Цена за ед.")} ✎</span>
              <span className="text-right">{t("Сумма")}</span>
              <span />
            </div>
            <ol aria-label={t("Позиции КП")}>
              {form.lines.map((line, i) => (
                <Fragment key={line.key}>
                  {heads[i] && <UnitHead index={i} />}
                  <SpecRow line={line} index={i} last={i === count - 1} {...actions} />
                </Fragment>
              ))}
            </ol>
          </div>
          <ol className="space-y-3 p-4 md:hidden" aria-label={t("Позиции КП")}>
            {form.lines.map((line, i) => (
              <Fragment key={line.key}>
                {heads[i] && <UnitHead index={i} mobile />}
                <SpecCard line={line} index={i} {...actions} />
              </Fragment>
            ))}
          </ol>
          <div className="flex flex-wrap items-start justify-between gap-4 border-t border-[var(--kp-divider)] px-4 py-4 md:px-5">
            {editable && !locked ? <AddButtons onAdd={actions.onAdd} onInvoice={actions.onInvoice} /> : <span />}
            <dl className="ml-auto min-w-[240px] space-y-1.5 text-[13.5px] max-md:hidden">
              <div className="flex justify-between gap-6">
                <dt className="text-[var(--kp-ink3)]">{t("Сумма без НДС")}</dt>
                <dd className="tabular-nums">{money(calc.subtotal)}</dd>
              </div>
              <div className="flex justify-between gap-6">
                <dt className="text-[var(--kp-ink3)]">{t("НДС {p} %", { p: form.vat || "0" })}</dt>
                <dd className="tabular-nums">{money(calc.vatAmount)}</dd>
              </div>
              <div className="flex justify-between gap-6 text-[15px] font-semibold">
                <dt>{t("Итого с НДС")}</dt>
                <dd className="tabular-nums">{t("{v} сум", { v: money(calc.total) })}</dd>
              </div>
            </dl>
          </div>
        </>
      )}
    </Card>
  );
}

/** Заголовок группы позиций одной единицы оборудования: «Для: модель · S/N», сколько позиций и на какую сумму. */
function UnitHead({ index, mobile = false }: { index: number; mobile?: boolean }) {
  const t = useT();
  const { form, calc, equipment } = useQuote();
  const id = form.lines[index].equipmentId;
  let end = index;
  while (end + 1 < form.lines.length && form.lines[end + 1].equipmentId === id) end++;
  const sum = calc.lines.slice(index, end + 1).reduce((acc, r) => acc + (r?.amount ?? 0), 0);
  const unit = id ? equipment.find((e) => e.id === id) : null;
  const name = id ? t("Для: {u}", { u: unit ? unitLabel(unit) : t("оборудование") }) : t("Без привязки к оборудованию");
  const facts = `${t("{n} поз.", { n: end - index + 1 })}${sum > 0 ? ` · ${money(sum)}` : ""}`;
  return (
    <li role="presentation"
      className={mobile
        ? "flex items-baseline gap-2 pt-1 text-[12.5px]"
        : "flex items-center gap-2 border-b border-[var(--kp-divider)] bg-[var(--kp-head)] px-5 py-2 text-[12.5px]"}>
      {id ? <Cog className="size-3.5 shrink-0 self-center text-[var(--kp-accent-ink)]" aria-hidden /> : null}
      <span className={`min-w-0 flex-1 truncate font-semibold ${id ? "text-[var(--kp-ink)]" : "text-[var(--kp-ink3)]"}`}>{name}</span>
      <span className="shrink-0 tabular-nums text-[var(--kp-ink3)]">{facts}</span>
    </li>
  );
}

function EmptySpec({ onAdd, onInvoice }: SpecActions) {
  const t = useT();
  const { editable, locked } = useQuote();
  return (
    <div className="flex flex-col items-center px-6 py-10 text-center">
      <span className="grid size-11 place-items-center rounded-xl bg-[var(--kp-plate)] text-[var(--kp-ink2)]" aria-hidden>
        <PackageSearch className="size-5" />
      </span>
      <p className="mt-3 text-[15px] font-semibold">{t("Добавьте первую позицию")}</p>
      <p className="mt-1 max-w-[420px] text-[13px] leading-relaxed text-[var(--kp-ink3)]">
        {t("Товар со склада, запчасть или оборудование под заказ, работы и услуги — цена считается по марже, её можно поставить вручную.")}
      </p>
      {editable && !locked && (
        <div className="mt-5">
          <AddButtons onAdd={onAdd} onInvoice={onInvoice} />
        </div>
      )}
    </div>
  );
}

export function AddButtons({ onAdd, onInvoice, compact = false }: { onAdd: (source: LineSource) => void; onInvoice?: () => void; compact?: boolean }) {
  const t = useT();
  const cls = `${secondaryButton} max-md:h-[42px] max-md:flex-1 max-md:px-2`;
  return (
    <div className="flex w-full flex-wrap gap-2 md:w-auto">
      <button type="button" onClick={() => onAdd("Stock")} className={cls}>
        <Plus className="size-4" aria-hidden /> {compact ? t("Склад") : <><span className="md:hidden">{t("Склад")}</span><span className="max-md:hidden">{t("Со склада")}</span></>}
      </button>
      <button type="button" onClick={() => onAdd("Order")} className={cls}>
        <Plus className="size-4" aria-hidden /> {compact ? t("Заказ") : <><span className="md:hidden">{t("Заказ")}</span><span className="max-md:hidden">{t("Под заказ")}</span></>}
      </button>
      <button type="button" onClick={() => onAdd("Manual")} className={cls}>
        <Plus className="size-4" aria-hidden /> {t("Услуга")}
      </button>
      {onInvoice && (
        <button type="button" onClick={onInvoice} className={`${cls} max-md:basis-full`}>
          <FileUp className="size-4" aria-hidden /> {t("Из инвойса")}
        </button>
      )}
    </div>
  );
}

// ---------- Общее для строки и карточки ----------

/** Сведения строки для полей: расчёт, тон маржи, расчётная цена, ошибки. */
function useLine(line: LineForm, index: number) {
  const ctx = useQuote();
  const { form, calc, plan, problems, showErrors } = ctx;
  const r = calc.lines[index] ?? null;
  const manual = parseNum(line.price) !== null;
  const ownMargin = parseNum(line.margin) ?? plan;
  const shownMargin = manual ? (r?.margin ?? null) : ownMargin;
  const tone = marginTone(shownMargin, plan);
  const auto = r?.landedCost !== null && r?.landedCost !== undefined ? priceAt(r.landedCost, ownMargin, parseNum(form.roundTo) ?? 0) : null;
  const issues = showErrors ? problems.filter((p) => p.line === line.key) : [];
  const qty = parseNum(line.quantity);
  const overStock = line.source === "Stock" && line.available !== null && qty !== null && qty > line.available;
  const parts = costParts(form, line, r?.landedCost ?? null);
  return { ...ctx, r, manual, shownMargin, tone, auto, issues, overStock, parts, error: (f: string) => issues.find((p) => p.field === f)?.text ?? null };
}

const toneClass = { ok: s.marginOk, warn: s.marginWarn, bad: s.marginBad } as const;

function QtyInput({ line, index, id }: { line: LineForm; index: number; id?: string }) {
  const t = useT();
  const { setLine, editable, locked, overStock, error } = useLine(line, index);
  const err = error("quantity");
  const lockedQty = locked && line.source !== "Manual";
  return (
    <input
      id={id}
      value={line.quantity}
      onChange={(e) => setLine(line.key, { quantity: e.target.value })}
      inputMode="decimal"
      disabled={!editable || lockedQty}
      aria-label={t("Количество, строка {n}", { n: index + 1 })}
      aria-invalid={!!err || overStock}
      title={lockedQty ? t("Количество запчастей меняется в сервисной заявке") : undefined}
      className={`${fieldSm} ${s.num} ${err || overStock ? s.fieldInvalid : ""}`}
    />
  );
}

function MarginInput({ line, index, id }: { line: LineForm; index: number; id?: string }) {
  const t = useT();
  const { setLine, editable, manual, shownMargin, tone, plan, error } = useLine(line, index);
  const hintId = useId();
  const err = error("margin");
  // Цена вручную: в поле — маржа от цены; правка маржи возвращает расчётную цену с введённой маржой (своя маржа строки до правки не меняется).
  const value = manual ? (shownMargin === null ? "" : pct(shownMargin)) : line.margin;
  const note =
    tone === "bad" ? t("в убыток") : tone === "warn" ? t("ниже плана {p} %", { p: pct(plan) }) : tone === "ok" ? t("не ниже плана {p} %", { p: pct(plan) }) : "";
  return (
    <div>
      <div className="relative">
        <input
          id={id}
          value={value}
          onFocus={(e) => requestAnimationFrame(() => e.target.select())}
          onChange={(e) => setLine(line.key, { margin: e.target.value.replace("−", "-"), price: "" })}
          inputMode="decimal"
          disabled={!editable}
          aria-label={t("Маржа, %, строка {n}", { n: index + 1 })}
          aria-describedby={hintId}
          aria-invalid={!!err}
          className={`${fieldSm} ${s.num} pr-6 font-medium ${err ? s.fieldInvalid : tone ? toneClass[tone] : ""}`}
        />
        <span className="pointer-events-none absolute inset-y-0 right-2 flex items-center text-[12px] opacity-70" aria-hidden>
          %
        </span>
      </div>
      <span id={hintId} className={tone === "bad" ? "mt-1 block text-right text-[11px] font-medium text-[var(--kp-bad-ink)]" : "sr-only"}>
        {err ?? note}
      </span>
    </div>
  );
}

function PriceInput({ line, index, last, onEnterLast, id }: { line: LineForm; index: number; last: boolean; onEnterLast: () => void; id?: string }) {
  const t = useT();
  const { setLine, editable, manual, r, auto, form, seesCost, error } = useLine(line, index);
  const [focused, setFocused] = useState(false);
  const hintId = useId();
  const err = error("price");
  const step = parseNum(form.roundTo) ?? 0;
  const value = manual ? (focused ? line.price : groupedText(parseNum(line.price))) : groupedText(r?.price ?? (seesCost ? null : line.savedPrice));
  const tooltip = seesCost
    ? step > 0
      ? t("Цена = себестоимость ÷ (1 − маржа), округлено до {n} сум", { n: groupedText(step) })
      : t("Цена = себестоимость ÷ (1 − маржа), до сума")
    : line.priceFloor !== null
      ? t("Цена не ниже {n} сум", { n: groupedText(line.priceFloor) })
      : undefined;
  return (
    <div>
      <div className="relative">
        <input
          id={id}
          value={value}
          onFocus={(e) => {
            setFocused(true);
            requestAnimationFrame(() => e.target.select());
          }}
          onBlur={() => {
            setFocused(false);
            // Ввели ровно расчётную цену — это не «вручную».
            if (manual && auto !== null && parseNum(line.price) === auto) setLine(line.key, { price: "" });
          }}
          onChange={(e) => setLine(line.key, { price: e.target.value })}
          onKeyDown={(e) => {
            if (e.key === "Enter" && last) {
              e.preventDefault();
              onEnterLast();
            }
          }}
          inputMode="numeric"
          disabled={!editable}
          title={!manual ? tooltip : undefined}
          aria-label={t("Цена за единицу, сум, строка {n}", { n: index + 1 })}
          aria-describedby={hintId}
          aria-invalid={!!err}
          placeholder={seesCost ? undefined : t("после сохранения")}
          className={`${fieldSm} ${s.num} ${manual ? `${s.priceManual} pr-7` : ""} ${err ? s.fieldInvalid : ""}`}
        />
        {manual && editable && (
          <button
            type="button"
            onClick={() => setLine(line.key, { price: "" })}
            title={t("Вернуть расчётную цену")}
            aria-label={t("Вернуть расчётную цену, строка {n}", { n: index + 1 })}
            className={`absolute inset-y-0 right-1 my-auto grid size-6 place-items-center rounded text-[var(--kp-accent-ink)] hover:bg-[var(--kp-accent-soft)] ${focusRing}`}>
            <RotateCcw className="size-3.5" aria-hidden />
          </button>
        )}
      </div>
      <span id={hintId} className={`mt-1 block text-right text-[11px] ${err ? "font-medium text-[var(--kp-bad-ink)]" : "text-[var(--kp-accent-ink)]"} ${!err && !manual ? "sr-only" : ""}`}>
        {err ?? (manual ? t("цена вручную") : tooltip)}
      </span>
    </div>
  );
}

/** Себестоимость единицы и разбивка: закупка, пошлина, логистика (под заказ); склад — приход; услуга — вручную. */
function CostCell({ line, index, onEdit }: { line: LineForm; index: number; onEdit: () => void }) {
  const t = useT();
  const { r, parts, error } = useLine(line, index);
  const err = error("cost");
  const landed = r?.landedCost ?? null;
  const foreign = line.costCurrency !== "UZS" && parseNum(line.unitCost) !== null ? `${groupedText(parseNum(line.unitCost))} ${line.costCurrency === "EUR" ? "€" : "$"}` : null;
  // Под заказ: закупка видна по цене в валюте, ниже — надбавки (пошлина, доля логистики); полная раскладка — во всплывающей подсказке.
  const order = parts && line.source === "Order";
  const extras = order
    ? [parts.duty ? `+${t("пошл.")} ${shortMoney(parts.duty)}` : null, parts.logistics ? `+${t("лог.")} ${shortMoney(parts.logistics)}` : null].filter((v): v is string => !!v)
    : [];
  const segments = [foreign ?? (parts && !order ? (line.source === "Stock" ? t("цена прихода") : t("вручную")) : null), ...extras].filter((v): v is string => !!v);
  const full = order
    ? [`${t("закуп.")} ${money(parts.purchase)}`, parts.duty ? `${t("пошл.")} ${money(parts.duty)}` : null, parts.logistics ? `${t("лог.")} ${money(parts.logistics)}` : null]
        .filter(Boolean)
        .join(" + ")
    : null;
  return (
    <button type="button" tabIndex={-1} onClick={onEdit} className="block w-full rounded-md py-1.5 text-right hover:bg-[var(--kp-head)]"
      title={full ? `${full}\n${t("Изменить себестоимость")}` : t("Изменить себестоимость")}>
      {landed !== null ? (
        <>
          <span className="block text-[13.5px] tabular-nums text-[var(--kp-ink)]">{money(landed)}</span>
          {segments.length > 0 && (
            <span className="mt-0.5 block text-[11px] leading-snug text-[var(--kp-ink3)]">
              {segments.map((v, i) => (
                <Fragment key={i}>
                  {i > 0 && " "}
                  <span className="whitespace-nowrap">{v}</span>
                </Fragment>
              ))}
            </span>
          )}
        </>
      ) : (
        <span className={`block text-[12.5px] ${err ? "font-medium text-[var(--kp-bad-ink)]" : "text-[var(--kp-ink3)]"}`}>{err ? t("указать") : "—"}</span>
      )}
    </button>
  );
}

function AmountCell({ line, index }: { line: LineForm; index: number }) {
  const t = useT();
  const { r, seesCost } = useLine(line, index);
  return (
    <div className="py-1.5 text-right">
      <span className="block text-[13.5px] font-semibold tabular-nums">{r ? money(r.amount) : "—"}</span>
      {seesCost && r?.profit !== null && r?.profit !== undefined && (
        <span className={`mt-0.5 block text-[11px] tabular-nums ${r.profit < 0 ? "text-[var(--kp-bad-ink)]" : "text-[var(--kp-ok-ink)]"}`}>
          {r.profit < 0 ? t("убыток {v}", { v: shortMoney(-r.profit) }) : t("прибыль {v}", { v: shortMoney(r.profit) })}
        </span>
      )}
    </div>
  );
}

function NameCell({ line, index, onEdit, chip = true }: { line: LineForm; index: number; onEdit: () => void; chip?: boolean }) {
  const t = useT();
  const { overStock, error } = useLine(line, index);
  const err = error("name");
  const sub = [line.article || line.sku, line.source === "Stock" && line.available !== null ? t("на складе {n}", { n: qtyText(line.available) }) : null];
  return (
    <div className="min-w-0 py-1">
      <button type="button" onClick={onEdit} className={`block max-w-full rounded text-left text-[13.5px] font-medium leading-snug text-[var(--kp-ink)] hover:text-[var(--kp-accent-ink)] ${focusRing}`}
        aria-label={t("Позиция {n}: {name} — изменить", { n: index + 1, name: line.name || t("без названия") })}>
        <span className="line-clamp-2">{line.name || <span className={err ? "text-[var(--kp-bad-ink)]" : "text-[var(--kp-ink3)]"}>{t("Без названия")}</span>}</span>
      </button>
      <div className="mt-1 flex flex-wrap items-center gap-x-2 gap-y-1 text-[11.5px] text-[var(--kp-ink3)]">
        {chip && <SourceChip source={line.source} className={`${s.nameSource} h-5 px-1.5 text-[11px]`} />}
        {sub[0] && <span className="truncate">{sub[0]}</span>}
        {sub[1] && <span className={overStock ? "font-medium text-[var(--kp-bad-ink)]" : ""}>{sub[1]}</span>}
      </div>
    </div>
  );
}

// ---------- Строка таблицы ----------

let dragging: string | null = null;

function SpecRow({ line, index, last, onAdd, onRemove, onMove, onEdit }: { line: LineForm; index: number; last: boolean } & SpecActions) {
  const t = useT();
  const { editable, locked, seesCost, issues, flash, form } = useLine(line, index);
  const rowRef = useRef<HTMLLIElement>(null);
  const [drop, setDrop] = useState<"before" | "after" | null>(null);
  const [isDragging, setIsDragging] = useState(false);
  const canMove = editable && !locked;
  const count = form.lines.length;
  return (
    <li
      ref={rowRef}
      id={`kp-line-${line.key}`}
      className={`${seesCost ? s.row : s.rowBlind} border-b border-[var(--kp-divider)] px-5 py-2.5 last:border-b-0 ${issues.length ? s.rowError : ""} ${flash === line.key ? s.rowFlash : ""} ${
        isDragging ? s.dragging : ""
      } ${drop === "before" ? s.dropBefore : drop === "after" ? s.dropAfter : ""}`}
      onDragOver={(e) => {
        if (!dragging || dragging === line.key) return;
        e.preventDefault();
        const box = e.currentTarget.getBoundingClientRect();
        setDrop(e.clientY < box.top + box.height / 2 ? "before" : "after");
      }}
      onDragLeave={() => setDrop(null)}
      onDrop={(e) => {
        e.preventDefault();
        const from = dragging;
        const where = drop;
        setDrop(null);
        if (!from || from === line.key) return;
        const fromIndex = form.lines.findIndex((l) => l.key === from);
        let to = where === "after" ? index + 1 : index;
        if (fromIndex < to) to -= 1;
        onMove(from, to);
      }}>
      <div className="pt-2">
        {canMove ? (
          <button
            type="button"
            draggable
            onDragStart={(e) => {
              dragging = line.key;
              setIsDragging(true);
              e.dataTransfer.effectAllowed = "move";
              e.dataTransfer.setData("text/plain", line.key);
              if (rowRef.current) e.dataTransfer.setDragImage(rowRef.current, 24, 20);
            }}
            onDragEnd={() => {
              dragging = null;
              setIsDragging(false);
            }}
            onKeyDown={(e) => {
              if (e.key === "ArrowUp" && index > 0) {
                e.preventDefault();
                onMove(line.key, index - 1);
              } else if (e.key === "ArrowDown" && index < count - 1) {
                e.preventDefault();
                onMove(line.key, index + 1);
              }
            }}
            aria-label={t("Позиция {n}: переместить стрелками вверх и вниз", { n: index + 1 })}
            className={`group relative grid h-5 w-[18px] cursor-grab place-items-center rounded text-[12.5px] tabular-nums text-[var(--kp-ink3)] active:cursor-grabbing ${focusRing}`}>
            <span className="group-hover:invisible group-focus-visible:invisible">{index + 1}</span>
            <GripVertical className="invisible absolute size-4 text-[var(--kp-ink4)] group-hover:visible group-focus-visible:visible" aria-hidden />
          </button>
        ) : (
          <span className="block text-[12.5px] tabular-nums text-[var(--kp-ink3)]">{index + 1}</span>
        )}
      </div>
      <NameCell line={line} index={index} onEdit={() => onEdit(line.key)} />
      <div className={`${s.colSource} pt-1.5`}>
        <SourceChip source={line.source} />
      </div>
      <div className="pt-0.5">
        <QtyInput line={line} index={index} />
        {line.unit && <span className="mt-1 block text-right text-[11px] text-[var(--kp-ink3)]">{line.unit}</span>}
      </div>
      {seesCost && <CostCell line={line} index={index} onEdit={() => onEdit(line.key)} />}
      {seesCost && (
        <div className="pt-0.5">
          <MarginInput line={line} index={index} />
        </div>
      )}
      <div className="pt-0.5">
        <PriceInput line={line} index={index} last={last} onEnterLast={() => onAdd("Stock")} />
      </div>
      <AmountCell line={line} index={index} />
      <div className="pt-2">
        {editable && !locked && (
          <button type="button" onClick={() => onRemove(line.key)} aria-label={t("Удалить позицию {n}", { n: index + 1 })} title={t("Удалить")}
            className={`grid size-[18px] place-items-center rounded text-[var(--kp-ink4)] hover:text-[var(--kp-bad)] ${focusRing}`}>
            <Trash2 className="size-4" aria-hidden />
          </button>
        )}
      </div>
    </li>
  );
}

// ---------- Карточка позиции на телефоне ----------

function SpecCard({ line, index, onRemove, onMove, onEdit, onAdd }: { line: LineForm; index: number } & SpecActions) {
  const t = useT();
  const { editable, locked, seesCost, issues, flash, form } = useLine(line, index);
  const ids = { qty: useId(), margin: useId(), price: useId() };
  const count = form.lines.length;
  return (
    <li id={`kp-card-${line.key}`} className={`rounded-xl border border-[var(--kp-border)] p-3 ${issues.length ? s.rowError : ""} ${flash === line.key ? s.rowFlash : ""}`}>
      <div className="flex items-start gap-2.5">
        <span className="mt-0.5 grid size-6 shrink-0 place-items-center rounded-md bg-[var(--kp-plate)] text-[12px] font-semibold tabular-nums text-[var(--kp-ink2)]">{index + 1}</span>
        <div className="min-w-0 flex-1">
          <NameCell line={line} index={index} onEdit={() => onEdit(line.key)} chip={false} />
        </div>
        <SourceChip source={line.source} className="mt-1" />
        {editable && !locked && (
          <button type="button" onClick={() => onRemove(line.key)} aria-label={t("Удалить позицию {n}", { n: index + 1 })}
            className={`-mr-1 grid size-8 shrink-0 place-items-center rounded-lg text-[var(--kp-ink3)] hover:text-[var(--kp-bad)] ${focusRing}`}>
            <Trash2 className="size-4" aria-hidden />
          </button>
        )}
      </div>
      <div className={`mt-3 grid gap-2.5 ${seesCost ? "grid-cols-2" : "grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)]"}`}>
        <label className="min-w-0" htmlFor={ids.qty}>
          <span className="mb-1 block text-[11.5px] font-medium text-[var(--kp-ink3)]">{t("Кол-во, {u}", { u: line.unit || t("шт.") })}</span>
          <QtyInput line={line} index={index} id={ids.qty} />
        </label>
        {seesCost ? (
          <div className="min-w-0">
            <span className="mb-1 block text-[11.5px] font-medium text-[var(--kp-ink3)]">{t("Себест. за ед.")}</span>
            <CostCell line={line} index={index} onEdit={() => onEdit(line.key)} />
          </div>
        ) : (
          <label className="min-w-0" htmlFor={ids.price}>
            <span className="mb-1 block text-[11.5px] font-medium text-[var(--kp-ink3)]">{t("Цена за ед.")}</span>
            <PriceInput line={line} index={index} last={index === count - 1} onEnterLast={() => onAdd("Stock")} id={ids.price} />
          </label>
        )}
        {seesCost && (
          <>
            <label className="min-w-0" htmlFor={ids.margin}>
              <span className="mb-1 block text-[11.5px] font-medium text-[var(--kp-ink3)]">{t("Маржа, %")}</span>
              <MarginInput line={line} index={index} id={ids.margin} />
            </label>
            <label className="min-w-0" htmlFor={ids.price}>
              <span className="mb-1 block text-[11.5px] font-medium text-[var(--kp-ink3)]">{t("Цена за ед.")}</span>
              <PriceInput line={line} index={index} last={index === count - 1} onEnterLast={() => onAdd("Stock")} id={ids.price} />
            </label>
          </>
        )}
      </div>
      <div className="mt-2.5 flex items-end justify-between gap-3 border-t border-[var(--kp-divider)] pt-2.5">
        {editable && !locked && count > 1 ? (
          <div className="flex gap-1">
            <button type="button" disabled={index === 0} onClick={() => onMove(line.key, index - 1)} aria-label={t("Позиция {n}: выше", { n: index + 1 })}
              className={`grid size-8 place-items-center rounded-lg border border-[var(--kp-border)] text-[var(--kp-ink2)] disabled:opacity-40 ${focusRing}`}>
              ↑
            </button>
            <button type="button" disabled={index === count - 1} onClick={() => onMove(line.key, index + 1)} aria-label={t("Позиция {n}: ниже", { n: index + 1 })}
              className={`grid size-8 place-items-center rounded-lg border border-[var(--kp-border)] text-[var(--kp-ink2)] disabled:opacity-40 ${focusRing}`}>
              ↓
            </button>
          </div>
        ) : (
          <span />
        )}
        <div className="text-right">
          <span className="block text-[11.5px] text-[var(--kp-ink3)]">{t("Сумма")}</span>
          <AmountCell line={line} index={index} />
        </div>
      </div>
    </li>
  );
}

/** Значки источников — для шторок добавления. */
export const sourceIcons: Record<LineSource, React.ReactNode> = {
  Stock: <PackageSearch className="size-4" />,
  Order: <Truck className="size-4" />,
  Manual: <Wrench className="size-4" />,
};
