"use client";

import { useEffect, useId, useRef, useState } from "react";
import { Banknote, ChevronDown, ChevronRight, FileDown, FileText, Landmark, Loader2, Percent, Plus, ScrollText, Truck } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import Link from "next/link";
import { dateLabel, stageLabels, type DealStage } from "@/lib/crm";
import { addDays, daysBetween, groupedText, numText, parseNum } from "@/lib/quote-form";
import { currencies, shortMoney, type Currency, type QuoteRates, type QuoteTerms } from "@/lib/quotes";
import s from "./quote.module.css";
import { Card, Chips, field, Field, focusRing, ghostButton, KpSheet, money, NumInput, pct, secondaryButton, Suffixed, useQuote } from "./ui";

// ---------- Документ ----------

/** Номер (пусто — следующий за день), дата, «Действует до» и быстрые сроки 10/14/30 дней, сделка клиента, инвойс поставщика. */
export function DocFields({ autoNumber }: { autoNumber: string | null }) {
  const t = useT();
  const { form, set, editable, problems } = useQuote();
  const ids = { number: useId(), date: useId(), until: useId(), invoice: useId() };
  const days = form.date && form.validUntil ? daysBetween(form.date, form.validUntil) : null;
  const untilError = problems.find((p) => p.field === "validUntil")?.text ?? null;
  return (
    <div className="space-y-4">
      <Field label={t("Номер")} htmlFor={ids.number}
        hint={form.number.trim() ? t("Свой номер: уникальный в пределах даты") : autoNumber ? t("Будет {n}", { n: autoNumber }) : undefined}>
        <input id={ids.number} value={form.number} onChange={(e) => set({ number: e.target.value })} className={field} maxLength={32} disabled={!editable}
          placeholder={t("Авто: следующий за день")} />
      </Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label={t("Дата")} htmlFor={ids.date}>
          <input id={ids.date} type="date" value={form.date} onChange={(e) => set({ date: e.target.value })} className={field} disabled={!editable} />
        </Field>
        <Field label={t("Действует до")} htmlFor={ids.until} error={untilError}>
          <input id={ids.until} type="date" value={form.validUntil} min={form.date} onChange={(e) => set({ validUntil: e.target.value })}
            className={`${field} ${untilError ? s.fieldInvalid : ""}`} disabled={!editable} />
        </Field>
      </div>
      <Chips
        label={t("Срок действия")}
        disabled={!editable || !form.date}
        value={days === 10 || days === 14 || days === 30 ? days : null}
        onChange={(n) => set({ validUntil: addDays(form.date, n) })}
        items={[10, 14, 30].map((n) => ({ value: n, label: t("{n} дн.", { n }) }))}
      />
      <DealField />
      <Field label={t("Инвойс поставщика")} htmlFor={ids.invoice} hint={t("Для своих — в PDF не печатается; по нему можно найти КП")}>
        <input id={ids.invoice} value={form.supplierInvoice} onChange={(e) => set({ supplierInvoice: e.target.value })} className={field} maxLength={500}
          disabled={!editable} placeholder={t("№ и дата инвойса поставщика")} />
      </Field>
    </div>
  );
}

/**
 * «Сделка»: сделка клиента, в ходе которой КП, — КП и его события видны в карточке и истории сделки. Открытые сделки — выше, завершённые и
 * проигранные — в группе «Закрытые». Меняется и у выставленного КП (это не правка документа), кроме отменённого.
 */
function DealField() {
  const t = useT();
  const { form, deals, canLinkDeal, dealBusy, chooseDeal } = useQuote();
  const id = useId();
  const label = (d: { title: string; stage: string }) => (d.stage in stageLabels ? `${d.title} · ${t(stageLabels[d.stage as DealStage])}` : d.title);
  const open = deals.filter((d) => !d.closed);
  const closed = deals.filter((d) => d.closed);
  const hint = !form.client
    ? t("Сначала выберите клиента")
    : deals.length === 0
      ? t("У клиента нет сделок")
      : t("КП и его события будут видны в карточке и истории сделки");
  return (
    <Field label={t("Сделка")} htmlFor={id}
      hint={
        form.dealId ? (
          <Link href={`/crm/deals/${form.dealId}`} className="font-medium text-[var(--kp-accent)] hover:underline">
            {t("Открыть сделку")}
          </Link>
        ) : (
          hint
        )
      }>
      <div className="relative">
        <select id={id} value={form.dealId ?? ""} onChange={(e) => chooseDeal(e.target.value || null)} className={field}
          disabled={!canLinkDeal || dealBusy || (deals.length === 0 && !form.dealId)}>
          <option value="">{t("Без сделки")}</option>
          {open.map((d) => (
            <option key={d.id} value={d.id}>
              {label(d)}
            </option>
          ))}
          {closed.length > 0 && (
            <optgroup label={t("Закрытые")}>
              {closed.map((d) => (
                <option key={d.id} value={d.id}>
                  {label(d)}
                </option>
              ))}
            </optgroup>
          )}
        </select>
        {dealBusy && <Loader2 className="absolute right-8 top-1/2 size-4 -translate-y-1/2 animate-spin text-[var(--kp-ink3)]" aria-hidden />}
      </div>
    </Field>
  );
}

// ---------- Ценообразование ----------

/**
 * Маржа КП (план и маржа новых позиций), НДС, пошлина; формула; округление. Смена маржи КП спрашивает, применить ли её к позициям с прежней
 * маржой («Да» / «Только для новых»). Без права «себестоимость» — только НДС.
 */
export function PricingFields() {
  const t = useT();
  const { form, set, editable, seesCost, problems } = useQuote();
  const ids = { margin: useId(), vat: useId(), duty: useId(), ask: useId() };
  const started = useRef<string | null>(null);
  const [ask, setAsk] = useState<{ from: string; to: string; keys: string[] } | null>(null);
  const marginError = problems.find((p) => p.field === "margin" && !p.line)?.text ?? null;
  const vatError = problems.find((p) => p.field === "vat")?.text ?? null;
  const round = parseNum(form.roundTo) ?? 0;

  const commit = () => {
    const from = started.current;
    started.current = null;
    if (from === null || parseNum(from) === parseNum(form.margin) || parseNum(form.margin) === null) return;
    const keys = form.lines.filter((l) => parseNum(l.price) === null && parseNum(l.margin) === parseNum(from)).map((l) => l.key);
    if (keys.length > 0) setAsk({ from, to: form.margin, keys });
  };

  return (
    <div className="space-y-4">
      <div className={`grid gap-3 ${seesCost ? "grid-cols-3" : "grid-cols-1"}`}>
        {seesCost && (
          <Field label={t("Маржа КП")} htmlFor={ids.margin} error={marginError}>
            <Suffixed suffix="%">
              <input id={ids.margin} value={form.margin} inputMode="decimal" disabled={!editable}
                onFocus={() => (started.current ??= form.margin)}
                onChange={(e) => set({ margin: e.target.value })}
                onBlur={commit}
                onKeyDown={(e) => e.key === "Enter" && commit()}
                aria-describedby={ask ? ids.ask : undefined}
                className={`${field} pr-7 text-right ${marginError ? s.fieldInvalid : ""}`} />
            </Suffixed>
          </Field>
        )}
        <Field label={t("НДС")} htmlFor={ids.vat} error={vatError}>
          <Suffixed suffix="%">
            <input id={ids.vat} value={form.vat} onChange={(e) => set({ vat: e.target.value })} inputMode="decimal" disabled={!editable}
              className={`${field} pr-7 text-right ${vatError ? s.fieldInvalid : ""}`} />
          </Suffixed>
        </Field>
        {seesCost && (
          <Field label={t("Пошлина")} htmlFor={ids.duty}>
            <Suffixed suffix="%">
              <input id={ids.duty} value={form.duty} onChange={(e) => set({ duty: e.target.value })} inputMode="decimal" disabled={!editable}
                className={`${field} pr-7 text-right`} />
            </Suffixed>
          </Field>
        )}
      </div>
      {ask && (
        <div id={ids.ask} role="alertdialog" aria-label={t("Применить маржу к позициям")}
          className="rounded-[10px] border border-[var(--kp-accent)] bg-[var(--kp-manual)] p-3 text-[13px]">
          <p className="text-[var(--kp-ink)]">
            {t("Применить {to} % к позициям с маржой {from} %? ({n} поз.)", { to: ask.to, from: ask.from, n: ask.keys.length })}
          </p>
          <div className="mt-2.5 flex flex-wrap gap-2">
            <button type="button" autoFocus
              onClick={() => {
                const keys = new Set(ask.keys);
                set({ lines: form.lines.map((l) => (keys.has(l.key) ? { ...l, margin: ask.to } : l)) });
                setAsk(null);
              }}
              className={`${secondaryButton} h-8 border-[var(--kp-accent)] text-[var(--kp-accent-ink)]`}>
              {t("Да")}
            </button>
            <button type="button" onClick={() => setAsk(null)} className={`${secondaryButton} h-8`}>
              {t("Только для новых")}
            </button>
          </div>
        </div>
      )}
      {seesCost && (
        <>
          <div className="rounded-[10px] bg-[var(--kp-head)] px-3 py-2.5 text-[12.5px] leading-relaxed text-[var(--kp-ink2)]">
            <p className="font-medium text-[var(--kp-ink)]">{t("Цена = себестоимость ÷ (1 − маржа)")}</p>
            <p className="mt-0.5">
              {t("Под заказ: себестоимость = закупка × курс + пошлина {d} % от закупки + доля сертификата и логистики.", { d: form.duty || "0" })}
            </p>
          </div>
          <Field label={t("Округление цены вверх")}>
            <Chips
              label={t("Округление цены вверх")}
              disabled={!editable}
              value={[0, 100, 1000, 10000].includes(round) ? round : null}
              onChange={(n) => set({ roundTo: String(n) })}
              items={[
                { value: 0, label: t("Нет") },
                { value: 100, label: "100" },
                { value: 1000, label: "1 000" },
                { value: 10000, label: "10 000" },
              ]}
            />
          </Field>
        </>
      )}
    </div>
  );
}

// ---------- Курсы ----------

/** Курсы EUR и USD на дату КП; «Подставить курс ЦБ на дату КП» — архив cbu.uz. Нужен курс и он пуст — красная рамка. */
export function RatesFields() {
  const t = useT();
  const { form, set, editable, problems } = useQuote();
  const ids = { eur: useId(), usd: useId() };
  const [busy, setBusy] = useState(false);
  const [note, setNote] = useState<{ text: string; bad: boolean } | null>(null);
  const eurError = problems.find((p) => p.field === "eur")?.text ?? null;
  const usdError = problems.find((p) => p.field === "usd")?.text ?? null;
  const fetchRates = async () => {
    setBusy(true);
    setNote(null);
    try {
      const r = await bff<QuoteRates>(`crm/quotes/rates?date=${form.date}`);
      set({ ...(r.eur ? { eur: numText(r.eur.rate) } : {}), ...(r.usd ? { usd: numText(r.usd.rate) } : {}) });
      const dates = [...new Set([r.eur?.date, r.usd?.date].filter(Boolean) as string[])];
      setNote({
        text: !r.eur && !r.usd ? t("ЦБ не дал курс на эту дату — укажите вручную.") : t("Курс ЦБ на {d}", { d: dates.map(dateLabel).join(", ") }),
        bad: !r.eur && !r.usd,
      });
    } catch (e) {
      setNote({ text: e instanceof Error ? e.message : String(e), bad: true });
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="space-y-3">
      <div className="grid grid-cols-2 gap-3">
        <Field label="EUR" htmlFor={ids.eur} error={eurError}>
          <Suffixed suffix={t("сум")}>
            <NumInput id={ids.eur} value={form.eur} onChange={(e) => set({ eur: e.target.value })} disabled={!editable}
              className={`${field} pr-11 text-right ${eurError ? s.fieldInvalid : ""}`} aria-invalid={!!eurError} />
          </Suffixed>
        </Field>
        <Field label="USD" htmlFor={ids.usd} error={usdError}>
          <Suffixed suffix={t("сум")}>
            <NumInput id={ids.usd} value={form.usd} onChange={(e) => set({ usd: e.target.value })} disabled={!editable}
              className={`${field} pr-11 text-right ${usdError ? s.fieldInvalid : ""}`} aria-invalid={!!usdError} />
          </Suffixed>
        </Field>
      </div>
      {editable && (
        <button type="button" onClick={() => void fetchRates()} disabled={busy || !form.date} className={`${ghostButton} text-[13px]`}>
          {busy ? <Loader2 className="size-3.5 animate-spin" aria-hidden /> : <Landmark className="size-3.5" aria-hidden />}
          {t("Подставить курс ЦБ на дату КП")}
        </button>
      )}
      {note && (
        <p role="status" className={`text-[11.5px] ${note.bad ? "text-[var(--kp-bad-ink)]" : "text-[var(--kp-ink3)]"}`}>
          {note.text}
        </p>
      )}
    </div>
  );
}

// ---------- Сертификат и логистика ----------

/** Общая сумма сертификата и логистики: делится между позициями под заказ пропорционально закупке; доли — списком. */
export function LogisticsFields() {
  const t = useT();
  const { form, set, editable, calc, seesCost, problems } = useQuote();
  const id = useId();
  const error = problems.find((p) => p.field === "overhead")?.text ?? null;
  const shares = form.lines.flatMap((l, i) => {
    if (l.source !== "Order") return [];
    const r = calc.lines[i];
    const cost = parseNum(l.unitCost);
    const rate = l.costCurrency === "UZS" ? 1 : parseNum(l.costCurrency === "EUR" ? form.eur : form.usd);
    if (!r || r.landedCost === null || cost === null || !rate) return [];
    const purchase = cost * rate;
    const per = r.landedCost - purchase - (purchase * (parseNum(form.duty) ?? 0)) / 100;
    const qty = parseNum(l.quantity) ?? 0;
    return per > 0.5 ? [{ key: l.key, n: i + 1, name: l.name || t("Позиция {n}", { n: i + 1 }), total: per * qty }] : [];
  });
  if (!seesCost) return <p className="text-[13px] text-[var(--kp-ink3)]">{t("Входит в себестоимость позиций под заказ.")}</p>;
  return (
    <div className="space-y-3">
      <Field label={t("Сумма на всё КП")} htmlFor={id} error={error} hint={error ? undefined : t("Делится на позиции под заказ пропорционально закупке")}>
        <div className="flex gap-2">
          <NumInput id={id} value={form.overhead} onChange={(e) => set({ overhead: e.target.value })} disabled={!editable} placeholder="0"
            className={`${field} text-right ${error ? s.fieldInvalid : ""}`} />
          <select value={form.overheadCurrency} onChange={(e) => set({ overheadCurrency: e.target.value as Currency })} disabled={!editable}
            className={`${field} w-24`} aria-label={t("Валюта")}>
            {currencies.map((c) => (
              <option key={c} value={c}>
                {c}
              </option>
            ))}
          </select>
        </div>
      </Field>
      {shares.length > 0 && (
        <ul className="space-y-1 text-[12.5px]">
          {shares.map((x) => (
            <li key={x.key} className="flex justify-between gap-3 text-[var(--kp-ink2)]">
              <span className="truncate">
                {x.n}. {x.name}
              </span>
              <span className="shrink-0 tabular-nums">{money(x.total)}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

// ---------- Условия ----------

/** Поле со справочником и свободным вводом: список вариантов по стрелке, набор — фильтрует. */
function Combo({ label, value, onChange, options, disabled, placeholder }: { label: string; value: string; onChange: (v: string) => void; options: string[]; disabled: boolean; placeholder?: string }) {
  const t = useT();
  const id = useId();
  const [open, setOpen] = useState(false);
  const [typed, setTyped] = useState(false);
  const [active, setActive] = useState(-1);
  const list = (typed && value.trim() ? options.filter((o) => o.toLowerCase().includes(value.trim().toLowerCase())) : options).filter((o) => o !== value).slice(0, 8);
  const choose = (v: string) => {
    onChange(v);
    setOpen(false);
    setTyped(false);
  };
  return (
    <Field label={label} htmlFor={`${id}-input`}>
      <div className="relative">
        <input
          id={`${id}-input`}
          role="combobox"
          aria-expanded={open && list.length > 0}
          aria-controls={`${id}-list`}
          aria-autocomplete="list"
          aria-activedescendant={open && active >= 0 ? `${id}-${active}` : undefined}
          value={value}
          disabled={disabled}
          placeholder={placeholder}
          maxLength={500}
          onChange={(e) => {
            onChange(e.target.value);
            setTyped(true);
            setOpen(true);
            setActive(-1);
          }}
          onBlur={() => setTimeout(() => setOpen(false), 120)}
          onKeyDown={(e) => {
            if (e.key === "ArrowDown") {
              e.preventDefault();
              setOpen(true);
              setActive((a) => Math.min(list.length - 1, a + 1));
            } else if (e.key === "ArrowUp") {
              e.preventDefault();
              setActive((a) => Math.max(0, a - 1));
            } else if (e.key === "Enter" && open && active >= 0 && list[active]) {
              e.preventDefault();
              choose(list[active]);
            } else if (e.key === "Escape") setOpen(false);
          }}
          className={`${field} pr-9`}
        />
        {!disabled && options.length > 0 && (
          <button type="button" tabIndex={-1} onMouseDown={(e) => e.preventDefault()} onClick={() => (setTyped(false), setOpen((o) => !o))}
            aria-label={t("Варианты")} className="absolute inset-y-0 right-1 my-auto grid size-8 place-items-center rounded-md text-[var(--kp-ink3)] hover:bg-[var(--kp-head)]">
            <ChevronDown className="size-4" aria-hidden />
          </button>
        )}
        {open && list.length > 0 && (
          <ul id={`${id}-list`} role="listbox" className="absolute inset-x-0 top-[calc(100%+4px)] z-30 max-h-60 overflow-y-auto rounded-[10px] border border-[var(--kp-border)] bg-[var(--kp-card)] py-1 shadow-[var(--kp-shadow-pop)]">
            {list.map((o, i) => (
              <li key={o} id={`${id}-${i}`} role="option" aria-selected={i === active} onMouseDown={(e) => e.preventDefault()} onClick={() => choose(o)}
                onMouseEnter={() => setActive(i)} className={`cursor-pointer px-3 py-2 text-[13.5px] ${i === active ? "bg-[var(--kp-head)]" : ""}`}>
                {o}
              </li>
            ))}
          </ul>
        )}
      </div>
    </Field>
  );
}

let termsCache: Promise<QuoteTerms> | null = null;

/** «Условия»: оплата, срок поставки, гарантия (справочник и свободный ввод), условия поставки; примечание к КП (печатается) и заметка для своих. */
export function TermsFields() {
  const t = useT();
  const { form, set, editable } = useQuote();
  const [terms, setTerms] = useState<QuoteTerms>({ payment: [], delivery: [], deliveryTerms: [], warranty: [] });
  const [remarkOpen, setRemarkOpen] = useState(!!form.remark.trim());
  const ids = { remark: useId(), notes: useId() };
  useEffect(() => {
    let stale = false;
    termsCache ??= bff<QuoteTerms>("crm/quotes/terms").catch((e) => {
      termsCache = null;
      throw e;
    });
    termsCache.then((x) => !stale && setTerms(x)).catch(() => {});
    return () => {
      stale = true;
    };
  }, []);
  return (
    <div className="space-y-4">
      <div className="grid gap-4 sm:grid-cols-3">
        <Combo label={t("Оплата")} value={form.paymentTerms} onChange={(v) => set({ paymentTerms: v })} options={terms.payment} disabled={!editable} />
        <Combo label={t("Срок поставки")} value={form.deliveryTime} onChange={(v) => set({ deliveryTime: v })} options={terms.delivery} disabled={!editable} />
        <Combo label={t("Гарантия")} value={form.warranty} onChange={(v) => set({ warranty: v })} options={terms.warranty} disabled={!editable} />
      </div>
      <Combo label={t("Условия поставки")} value={form.deliveryTerms} onChange={(v) => set({ deliveryTerms: v })} options={terms.deliveryTerms} disabled={!editable}
        placeholder={t("До склада покупателя")} />
      {remarkOpen || form.remark.trim() ? (
        <Field label={t("Примечание к КП")} htmlFor={ids.remark} hint={t("Печатается в КП в «Условиях»")}>
          <textarea id={ids.remark} value={form.remark} onChange={(e) => set({ remark: e.target.value })} disabled={!editable} maxLength={2000} rows={2}
            className={`${field} h-auto min-h-[64px] py-2.5`} autoFocus={remarkOpen && !form.remark} />
        </Field>
      ) : (
        editable && (
          <button type="button" onClick={() => setRemarkOpen(true)} className={`${ghostButton} text-[13px]`}>
            <Plus className="size-3.5" aria-hidden /> {t("Добавить примечание к КП")}
          </button>
        )
      )}
      <Field label={t("Заметка для своих")} htmlFor={ids.notes} hint={t("Не печатается и клиенту не видна")}>
        <textarea id={ids.notes} value={form.notes} onChange={(e) => set({ notes: e.target.value })} disabled={!editable} maxLength={2000} rows={2}
          className={`${field} h-auto min-h-[64px] py-2.5`} />
      </Field>
    </div>
  );
}

export function TermsCard() {
  const t = useT();
  return (
    <Card icon={<ScrollText className="size-4" />} title={t("Условия")}>
      <TermsFields />
    </Card>
  );
}

// ---------- Правая колонка ----------

export function AsideCards({ autoNumber }: { autoNumber: string | null }) {
  const t = useT();
  const { form, seesCost } = useQuote();
  return (
    <>
      <Card icon={<FileText className="size-4" />} title={t("Документ")}>
        <DocFields autoNumber={autoNumber} />
      </Card>
      <Card icon={<Percent className="size-4" />} title={t("Ценообразование")}>
        <PricingFields />
      </Card>
      <Card icon={<Banknote className="size-4" />} title={form.date ? t("Курсы на {d}", { d: dateLabel(form.date) }) : t("Курсы")}>
        <RatesFields />
      </Card>
      {seesCost && (
        <Card icon={<Truck className="size-4" />} title={t("Сертификат и логистика")}>
          <LogisticsFields />
        </Card>
      )}
    </>
  );
}

// ---------- Итог ----------

export type TotalActions = { onSave: () => void; onPdf: () => void; saving: boolean; pdfBusy: boolean; saveLabel: string; canSave: boolean };

/** Тёмная карточка итога: итого с НДС, строки, прибыль, «Сохранить КП», «Скачать PDF». */
export function TotalCard({ onSave, onPdf, saving, pdfBusy, saveLabel, canSave }: TotalActions) {
  const t = useT();
  const { calc, form, seesCost } = useQuote();
  return (
    <section aria-label={t("Итог КП")} className={`${s.total} rounded-xl p-5`}>
      <p className={`text-[12.5px] font-medium ${s.totalMuted}`}>{t("Итого с НДС")}</p>
      <p className="mt-1 text-[26px] font-bold leading-tight tracking-[-0.4px] tabular-nums" aria-live="polite">
        {money(calc.total)} <span className={`text-[15px] font-medium ${s.totalMuted}`}>{t("сум")}</span>
      </p>
      <dl className={`mt-4 space-y-2 border-t pt-4 text-[13px] ${s.totalLine}`}>
        <div className="flex justify-between gap-4">
          <dt className={s.totalMuted}>{t("Сумма без НДС")}</dt>
          <dd className="tabular-nums">{money(calc.subtotal)}</dd>
        </div>
        <div className="flex justify-between gap-4">
          <dt className={s.totalMuted}>{t("НДС {p} %", { p: form.vat || "0" })}</dt>
          <dd className="tabular-nums">{money(calc.vatAmount)}</dd>
        </div>
        {seesCost && (
          <>
            <div className="flex justify-between gap-4">
              <dt className={s.totalMuted}>{t("Себестоимость")}</dt>
              <dd className="tabular-nums">{money(calc.costTotal)}</dd>
            </div>
            <div className="flex justify-between gap-4">
              <dt className={s.totalMuted}>{t("Прибыль")}</dt>
              <dd className={`font-semibold tabular-nums ${s.totalProfit}`}>
                {money(calc.profit)}
                {calc.margin !== null && <span className="font-normal"> · {pct(calc.margin)} %</span>}
              </dd>
            </div>
          </>
        )}
      </dl>
      <div className="mt-5 grid gap-2">
        {/* Только просмотр (выставленное, отменённое, чужое КП) — без «Сохранить»: менять нечего. */}
        {canSave && (
          <button type="button" onClick={onSave} disabled={saving} className={`${s.totalButton} inline-flex h-11 items-center justify-center gap-2 rounded-lg text-sm font-semibold disabled:opacity-60 ${focusRing}`}>
            {saving && <Loader2 className="size-4 animate-spin" aria-hidden />}
            {saveLabel}
          </button>
        )}
        <button type="button" onClick={onPdf} disabled={pdfBusy} className={`${s.totalGhost} inline-flex h-10 items-center justify-center gap-2 rounded-lg text-sm font-medium disabled:opacity-60 ${focusRing}`}>
          {pdfBusy ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <FileDown className="size-4" aria-hidden />}
          {t("Скачать PDF")}
        </button>
      </div>
    </section>
  );
}

/** Уже 1000px содержимого (и шире телефона): итог — нижней закреплённой панелью. */
export function TotalBar({ onSave, onPdf, saving, pdfBusy, saveLabel, canSave }: TotalActions) {
  const t = useT();
  const { calc, seesCost } = useQuote();
  return (
    <div className={`${s.bar} -mx-8 mt-4 px-8 pb-4 max-md:hidden`}>
      <div className={`${s.total} flex items-center gap-5 rounded-xl px-5 py-3`}>
        <div className="min-w-0 flex-1">
          <p className={`text-[12px] ${s.totalMuted}`}>{t("Итого с НДС")}</p>
          <p className="text-[20px] font-bold tabular-nums" aria-live="polite">
            {money(calc.total)} <span className={`text-[13px] font-medium ${s.totalMuted}`}>{t("сум")}</span>
          </p>
        </div>
        {seesCost && calc.profit !== null && (
          <p className="text-right text-[12.5px]">
            <span className={s.totalMuted}>{t("Прибыль")}</span>
            <span className={`block font-semibold tabular-nums ${s.totalProfit}`}>
              {shortMoney(calc.profit)} · {pct(calc.margin ?? 0)} %
            </span>
          </p>
        )}
        <button type="button" onClick={onPdf} disabled={pdfBusy} aria-label={t("Скачать PDF")}
          className={`${s.totalGhost} grid size-11 shrink-0 place-items-center rounded-lg disabled:opacity-60 ${focusRing}`}>
          {pdfBusy ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <FileDown className="size-4" aria-hidden />}
        </button>
        {canSave && (
          <button type="button" onClick={onSave} disabled={saving} className={`${s.totalButton} inline-flex h-11 shrink-0 items-center gap-2 rounded-lg px-5 text-sm font-semibold disabled:opacity-60 ${focusRing}`}>
            {saving && <Loader2 className="size-4 animate-spin" aria-hidden />}
            {saveLabel}
          </button>
        )}
      </div>
    </div>
  );
}

/** Телефон: закреплённый подвал — «Итого с НДС», прибыль и маржа, сумма 18px, PDF 50×50, «Сохранить КП». */
export function MobileFooter({ onSave, onPdf, saving, pdfBusy, saveLabel, canSave }: TotalActions) {
  const t = useT();
  const { calc, seesCost } = useQuote();
  return (
    <div className="sticky bottom-0 z-20 -mx-4 mt-4 border-t border-[var(--kp-border)] bg-[var(--kp-card)] px-4 pb-[calc(env(safe-area-inset-bottom)+10px)] pt-3 md:hidden">
      <div className="flex items-end justify-between gap-3">
        <div className="min-w-0">
          <p className="text-[12px] text-[var(--kp-ink3)]">{t("Итого с НДС")}</p>
          <p className="text-[18px] font-bold tabular-nums" aria-live="polite">
            {money(calc.total)} <span className="text-[12px] font-medium text-[var(--kp-ink3)]">{t("сум")}</span>
          </p>
        </div>
        {seesCost && calc.profit !== null && (
          <p className="text-right text-[12px] text-[var(--kp-ink3)]">
            {t("прибыль {p}", { p: shortMoney(calc.profit) })} · <span className="font-semibold text-[var(--kp-ok-ink)]">{pct(calc.margin ?? 0)} %</span>
          </p>
        )}
      </div>
      <div className="mt-2.5 flex gap-2">
        {canSave ? (
          <>
            <button type="button" onClick={onPdf} disabled={pdfBusy} aria-label={t("Скачать PDF")}
              className={`grid size-[50px] shrink-0 place-items-center rounded-xl border border-[var(--kp-border)] text-[var(--kp-ink)] disabled:opacity-60 ${focusRing}`}>
              {pdfBusy ? <Loader2 className="size-5 animate-spin" aria-hidden /> : <FileDown className="size-5" aria-hidden />}
            </button>
            <button type="button" onClick={onSave} disabled={saving}
              className={`inline-flex h-[50px] flex-1 items-center justify-center gap-2 rounded-xl bg-[var(--kp-accent)] text-[15px] font-semibold text-white disabled:opacity-60 ${focusRing}`}>
              {saving && <Loader2 className="size-4 animate-spin" aria-hidden />}
              {saveLabel}
            </button>
          </>
        ) : (
          <button type="button" onClick={onPdf} disabled={pdfBusy}
            className={`inline-flex h-[50px] flex-1 items-center justify-center gap-2 rounded-xl border border-[var(--kp-border)] text-[15px] font-semibold text-[var(--kp-ink)] disabled:opacity-60 ${focusRing}`}>
            {pdfBusy ? <Loader2 className="size-5 animate-spin" aria-hidden /> : <FileDown className="size-5" aria-hidden />}
            {t("Скачать PDF")}
          </button>
        )}
      </div>
    </div>
  );
}

// ---------- Телефон: «Параметры КП» ----------

type ParamKey = "doc" | "pricing" | "rates" | "logistics" | "terms";

/** Шаг 4 «Параметры КП»: свёрнутые строки, каждая открывает шторку с полями. */
export function MobileParams({ autoNumber }: { autoNumber: string | null }) {
  const t = useT();
  const { form, seesCost, problems } = useQuote();
  const [open, setOpen] = useState<ParamKey | null>(null);
  const bad = (fields: string[]) => problems.some((p) => !p.line && fields.includes(p.field));
  const rows: { key: ParamKey; title: string; value: string; error: boolean }[] = [
    {
      key: "doc",
      title: t("Документ"),
      value: `${form.number.trim() || autoNumber || t("авто")} · ${t("до {d}", { d: form.validUntil ? dateLabel(form.validUntil) : "—" })}`,
      error: bad(["validUntil", "date"]),
    },
    {
      key: "pricing",
      title: t("Ценообразование"),
      value: seesCost
        ? t("маржа {m} % · НДС {v} % · пошлина {d} %", { m: form.margin || "0", v: form.vat || "0", d: form.duty || "0" })
        : t("НДС {v} %", { v: form.vat || "0" }),
      error: bad(["margin", "vat"]),
    },
    { key: "rates", title: t("Курсы"), value: `EUR ${groupedText(parseNum(form.eur)) || "—"} · USD ${groupedText(parseNum(form.usd)) || "—"}`, error: bad(["eur", "usd"]) },
    ...(seesCost
      ? [{ key: "logistics" as ParamKey, title: t("Сертификат и логистика"), value: parseNum(form.overhead) ? `${groupedText(parseNum(form.overhead))} ${form.overheadCurrency}` : t("нет"), error: bad(["overhead"]) }]
      : []),
    { key: "terms", title: t("Условия"), value: [form.paymentTerms, form.deliveryTime, form.warranty].filter((x) => x.trim()).join(" · ") || t("не заполнены"), error: false },
  ];
  const current = rows.find((r) => r.key === open);
  return (
    <Card icon={<Percent className="size-4" />} title={t("Параметры КП")} step={4} bodyClass="" className="md:hidden">
      <ul>
        {rows.map((r) => (
          <li key={r.key} className="border-b border-[var(--kp-divider)] last:border-b-0">
            <button type="button" onClick={() => setOpen(r.key)} className={`flex min-h-[56px] w-full items-center gap-3 px-4 py-2.5 text-left ${focusRing}`}>
              <span className="min-w-0 flex-1">
                <span className="block text-[14px] font-medium text-[var(--kp-ink)]">{r.title}</span>
                <span className={`block truncate text-[12.5px] ${r.error ? "text-[var(--kp-bad-ink)]" : "text-[var(--kp-ink3)]"}`}>{r.value}</span>
              </span>
              <ChevronRight className="size-4 shrink-0 text-[var(--kp-ink4)]" aria-hidden />
            </button>
          </li>
        ))}
      </ul>
      <KpSheet open={open !== null} onClose={() => setOpen(null)} title={current?.title ?? ""}
        footer={
          <button type="button" onClick={() => setOpen(null)} className={`${secondaryButton} w-full`}>
            {t("Готово")}
          </button>
        }>
        {open === "doc" && <DocFields autoNumber={autoNumber} />}
        {open === "pricing" && <PricingFields />}
        {open === "rates" && <RatesFields />}
        {open === "logistics" && <LogisticsFields />}
        {open === "terms" && <TermsFields />}
      </KpSheet>
    </Card>
  );
}
