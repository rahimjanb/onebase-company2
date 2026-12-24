"use client";

import { useId, useRef, useState } from "react";
import { CircleAlert, CircleCheck, Cog, FileUp, Loader2, Truck } from "lucide-react";
import { useT } from "@/i18n/client";
import { dateLabel } from "@/lib/crm";
import { groupedText, parseNum, unitLabel, type QuoteForm } from "@/lib/quote-form";
import {
  applyInvoice,
  inQuote,
  invoiceCurrency,
  invoiceDefaults,
  invoiceRef,
  isFee,
  totalMatches,
  type InvoiceChoice,
} from "@/lib/quote-invoice";
import { qtyText, type InvoiceLine, type QuoteInvoice } from "@/lib/quotes";
import { focusRing, KpSheet, money, primaryButton, secondaryButton, useQuote } from "./ui";

type Phase =
  | { kind: "pick" }
  | { kind: "busy"; name: string }
  | { kind: "error"; text: string }
  | { kind: "review"; inv: QuoteInvoice; choice: InvoiceChoice };

/** Сумма с копейками; закупка после скидки — до 4 знаков («3,525»). */
const amount = (v: number) => {
  const frac = String(v).split(".")[1]?.length ?? 0;
  return money(v, Math.min(4, Math.max(2, frac)));
};

const kindLabels: Record<string, string> = {
  Freight: "фрахт",
  Packing: "упаковка",
  Certificate: "сертификат",
  Fee: "сбор",
};

/**
 * «Из инвойса» (23.12.2026): PDF инвойса или предложения поставщика → проверка → строки КП «под заказ». Сервер только распознаёт
 * (POST crm/quotes/invoice), в КП попадает то, что отмечено, после «Добавить». На проверке: поставщик, номер, дата, итог документа против
 * суммы строк, строки с расхождением, позиции, которые уже есть в КП (не отмечены), группы по оборудованию — к единице клиента по серийному
 * номеру, расходы — в «Сертификат и логистика», русские названия из каталога и ссылка на инвойс в «Инвойс поставщика».
 */
export function InvoiceSheet({ open, onClose, onApplied }: {
  open: boolean;
  onClose: () => void;
  onApplied: (form: QuoteForm, added: number, overhead: number, currency: string) => void;
}) {
  const t = useT();
  const { form, equipment } = useQuote();
  const [phase, setPhase] = useState<Phase>({ kind: "pick" });
  const [problem, setProblem] = useState<string | null>(null);
  const [drag, setDrag] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const inputId = useId();

  const close = () => {
    setPhase({ kind: "pick" });
    setProblem(null);
    onClose();
  };

  const send = async (file: File) => {
    setProblem(null);
    if (!/\.pdf$/i.test(file.name) && file.type !== "application/pdf") {
      setPhase({ kind: "error", text: t("Нужен PDF инвойса поставщика.") });
      return;
    }
    setPhase({ kind: "busy", name: file.name });
    try {
      const body = new FormData();
      body.append("file", file);
      const response = await fetch("/bff/api/crm/quotes/invoice", { method: "POST", body });
      const json = await response.json().catch(() => ({}));
      if (!response.ok) throw new Error(json.error ? t(json.error) : t("Ошибка {status}", { status: response.status }));
      const inv = json as QuoteInvoice;
      setPhase({ kind: "review", inv, choice: invoiceDefaults(form, inv, equipment) });
    } catch (e) {
      setPhase({ kind: "error", text: e instanceof Error ? e.message : String(e) });
    }
  };

  const pick = (files: FileList | null) => {
    const file = files?.[0];
    if (file) void send(file);
    if (input.current) input.current.value = "";
  };

  const review = phase.kind === "review" ? phase : null;
  const setChoice = (patch: Partial<InvoiceChoice>) =>
    setPhase((p) => (p.kind === "review" ? { ...p, choice: { ...p.choice, ...patch } } : p));
  const toggle = (positions: number[], on: boolean) =>
    setPhase((p) => {
      if (p.kind !== "review") return p;
      const take = new Set(p.choice.take);
      for (const pos of positions) {
        if (on) take.add(pos);
        else take.delete(pos);
      }
      return { ...p, choice: { ...p.choice, take } };
    });

  const items = review ? review.inv.lines.filter((l) => !isFee(l) && review.choice.take.has(l.pos)).length : 0;
  const currency = review ? invoiceCurrency(review.inv) : null;

  const apply = () => {
    if (!review) return;
    const r = applyInvoice(form, review.inv, review.choice, equipment);
    if (!r.ok) {
      setProblem(t(r.error, r.params));
      return;
    }
    onApplied(r.form, r.added, r.overhead, currency ?? "");
    close();
  };

  const subtitle = review
    ? [review.inv.supplier, review.inv.number ? t("№ {n}", { n: review.inv.number }) : null, review.inv.date ? dateLabel(review.inv.date) : null]
        .filter(Boolean)
        .join(" · ")
    : t("PDF инвойса или предложения поставщика");

  const footer = review ? (
    <div className="flex flex-wrap items-center gap-2">
      {problem && <p className="w-full text-[12.5px] text-[var(--kp-bad-ink)]" role="alert">{problem}</p>}
      <button type="button" onClick={() => setPhase({ kind: "pick" })} className={secondaryButton}>
        {t("Другой файл")}
      </button>
      <button type="button" onClick={apply} disabled={!currency || (items === 0 && !review.inv.lines.some((l) => isFee(l) && review.choice.take.has(l.pos)))}
        className={`${primaryButton} ml-auto max-sm:flex-1`}>
        {items > 0 ? t("Добавить {n} поз. в КП", { n: items }) : t("Добавить в КП")}
      </button>
    </div>
  ) : undefined;

  return (
    <KpSheet open={open} onClose={close} title={t("Из инвойса поставщика")} subtitle={subtitle} size={review ? "xl" : "md"} footer={footer}>
      <input ref={input} id={inputId} type="file" accept="application/pdf,.pdf" className="sr-only" tabIndex={-1} onChange={(e) => pick(e.target.files)} />
      {phase.kind === "busy" ? (
        <div className="flex flex-col items-center gap-3 px-6 py-12 text-center text-[13.5px] text-[var(--kp-ink2)]" role="status">
          <Loader2 className="size-6 animate-spin text-[var(--kp-accent)]" aria-hidden />
          {t("Распознаём {name}…", { name: phase.name })}
        </div>
      ) : review ? (
        <Review review={review} onChoice={setChoice} onToggle={toggle} />
      ) : (
        <div className="space-y-4 p-4 md:p-5">
          <div
            onDragOver={(e) => {
              e.preventDefault();
              setDrag(true);
            }}
            onDragLeave={() => setDrag(false)}
            onDrop={(e) => {
              e.preventDefault();
              setDrag(false);
              pick(e.dataTransfer.files);
            }}
            className={`flex flex-col items-center rounded-xl border border-dashed px-6 py-8 text-center ${
              drag ? "border-[var(--kp-accent)] bg-[var(--kp-accent-soft)]" : "border-[var(--kp-border)] bg-[var(--kp-head)]"
            }`}>
            <span className="grid size-11 place-items-center rounded-xl bg-[var(--kp-plate)] text-[var(--kp-ink2)]" aria-hidden>
              <FileUp className="size-5" />
            </span>
            <p className="mt-3 text-[14.5px] font-semibold text-[var(--kp-ink)]">{t("Перетащите PDF сюда")}</p>
            <button type="button" onClick={() => input.current?.click()} className={`${primaryButton} mt-4`}>
              {t("Выбрать PDF")}
            </button>
          </div>
          {phase.kind === "error" && (
            <p className="flex gap-2 rounded-lg border border-[var(--kp-bad-border)] bg-[var(--kp-bad-field)] px-3 py-2.5 text-[13px] text-[var(--kp-bad-ink)]" role="alert">
              <CircleAlert className="mt-0.5 size-4 shrink-0" aria-hidden /> {phase.text}
            </p>
          )}
          <p className="text-[12.5px] leading-relaxed text-[var(--kp-ink3)]">
            {t("Распознаются PDF-предложения и инвойсы Tipper Tie (Quote) и REX-Technologie (Offer): позиции, цены со скидкой, оборудование, фрахт, упаковка и сертификат. Перед добавлением вы всё проверите — в КП попадёт только отмеченное.")}
          </p>
        </div>
      )}
    </KpSheet>
  );
}

function Review({ review, onChoice, onToggle }: {
  review: { inv: QuoteInvoice; choice: InvoiceChoice };
  onChoice: (patch: Partial<InvoiceChoice>) => void;
  onToggle: (positions: number[], on: boolean) => void;
}) {
  const t = useT();
  const { form, equipment } = useQuote();
  const { inv, choice } = review;
  const currency = invoiceCurrency(inv);
  const matches = totalMatches(inv);
  const items = inv.lines.filter((l) => !isFee(l));
  const fees = inv.lines.filter(isFee);
  const bad = inv.lines.filter((l) => l.mismatch).length;
  const dup = items.filter((l) => inQuote(form.lines, l)).length;
  const named = items.filter((l) => l.catalogName).length;
  const ref = invoiceRef(inv);
  const groups = [...inv.groups.map((g) => ({ index: g.index as number | null, title: g.serial ? `${g.label} · S/N ${g.serial}` : g.label })), { index: null, title: t("Без группы") }]
    .map((g) => ({ ...g, lines: items.filter((l) => l.group === g.index) }))
    .filter((g) => g.lines.length > 0);
  const feeSum = fees.filter((l) => choice.take.has(l.pos)).reduce((s, l) => s + l.total, 0);
  const overheadNow = parseNum(form.overhead) ?? 0;

  return (
    <div className="space-y-4 p-4 md:p-5">
      <dl className="grid grid-cols-2 gap-x-6 gap-y-3 rounded-xl border border-[var(--kp-border)] bg-[var(--kp-head)] p-4 text-[13px] md:grid-cols-4">
        <Fact label={t("Поставщик")} value={inv.supplier ?? "—"} />
        <Fact label={t("Документ")} value={[inv.number ? t("№ {n}", { n: inv.number }) : null, inv.date ? t("от {d}", { d: dateLabel(inv.date) }) : null].filter(Boolean).join(" ") || "—"} />
        <Fact label={t("Итог по документу")} value={inv.total === null ? "—" : `${amount(inv.total)} ${inv.currency ?? ""}`} />
        <Fact label={t("Условия поставщика")} value={[inv.paymentTerms, inv.deliveryTerms].filter(Boolean).join(" · ") || "—"} />
      </dl>

      <ul className="space-y-1.5 text-[13px]">
        {!currency && <Note tone="bad">{t("Валюта инвойса {c} не поддерживается в КП: только EUR, USD и сум.", { c: inv.currency ?? "—" })}</Note>}
        {matches === true && (
          <Note tone="ok">{t("Сумма {n} строк совпала с итогом документа: {v} {c}.", { n: inv.lines.length, v: amount(inv.linesTotal), c: inv.currency ?? "" })}</Note>
        )}
        {matches === false && (
          <Note tone="bad">
            {t("Сумма строк {v} не совпала с итогом документа {d} — часть строк могла не распознаться, сверьте с PDF.", {
              v: amount(inv.linesTotal),
              d: amount(inv.total ?? 0),
            })}
          </Note>
        )}
        {bad > 0 && <Note tone="warn">{t("В {n} стр. кол-во × цена со скидкой не равно сумме строки — отмечены «!», сверьте с PDF.", { n: bad })}</Note>}
        {dup > 0 && <Note tone="warn">{t("{n} поз. с такими артикулами уже есть в КП — не отмечены.", { n: dup })}</Note>}
      </ul>

      <div className="flex flex-col gap-2 text-[13px] text-[var(--kp-ink2)]">
        {named > 0 && (
          <Check checked={choice.russian} onChange={(v) => onChoice({ russian: v })}>
            {t("Названия на русском из каталога запчастей (нашлось {n} из {m})", { n: named, m: items.length })}
          </Check>
        )}
        {ref && (
          <Check checked={choice.reference} onChange={(v) => onChoice({ reference: v })}>
            {t("Записать «{r}» в «Инвойс поставщика» (для своих, в PDF не печатается)", { r: ref })}
          </Check>
        )}
      </div>

      {groups.map((g) => (
        <section key={g.index ?? "none"} className="overflow-hidden rounded-xl border border-[var(--kp-border)]">
          <GroupHead
            title={g.title}
            index={g.index}
            lines={g.lines}
            choice={choice}
            onToggle={onToggle}
            unit={g.index === null ? undefined : (choice.units[g.index] ?? null)}
            onUnit={g.index === null ? undefined : (id) => onChoice({ units: { ...choice.units, [g.index as number]: id } })}
            hasClient={equipment.length > 0}
          />
          <Lines lines={g.lines} choice={choice} onToggle={onToggle} />
        </section>
      ))}

      {fees.length > 0 && (
        <section className="overflow-hidden rounded-xl border border-[var(--kp-border)]">
          <header className="flex flex-wrap items-center gap-2 border-b border-[var(--kp-divider)] bg-[var(--kp-head)] px-4 py-2.5">
            <Truck className="size-4 text-[var(--kp-ink3)]" aria-hidden />
            <h3 className="text-[13.5px] font-semibold">{t("Расходы → «Сертификат и логистика»")}</h3>
            <span className="ml-auto text-[12.5px] tabular-nums text-[var(--kp-ink3)]">
              {overheadNow > 0
                ? t("сейчас {v} {c}, станет больше на {s} {k}", { v: groupedText(overheadNow), c: form.overheadCurrency, s: amount(feeSum), k: inv.currency ?? "" })
                : t("будет {s} {k}", { s: amount(feeSum), k: inv.currency ?? "" })}
            </span>
          </header>
          <ul>
            {fees.map((l) => (
              <li key={l.pos} className="flex items-center gap-3 border-b border-[var(--kp-divider)] px-4 py-2 text-[13px] last:border-b-0">
                <input type="checkbox" checked={choice.take.has(l.pos)} onChange={(e) => onToggle([l.pos], e.target.checked)}
                  aria-label={t("Расход: {name}", { name: l.name })} className="size-4 accent-[var(--kp-accent)]" />
                <span className="min-w-0 flex-1">
                  <span className="text-[var(--kp-ink)]">{l.name}</span>
                  <span className="ml-2 text-[12px] text-[var(--kp-ink3)]">{t(kindLabels[l.kind] ?? "сбор")}{l.note ? ` · ${l.note}` : ""}</span>
                </span>
                <span className="tabular-nums">{amount(l.total)}</span>
              </li>
            ))}
          </ul>
        </section>
      )}
    </div>
  );
}

function Fact({ label, value }: { label: string; value: string }) {
  return (
    <div className="min-w-0">
      <dt className="text-[11.5px] font-medium uppercase tracking-[0.02em] text-[var(--kp-ink3)]">{label}</dt>
      <dd className="mt-0.5 break-words font-medium text-[var(--kp-ink)]">{value}</dd>
    </div>
  );
}

function Note({ tone, children }: { tone: "ok" | "warn" | "bad"; children: React.ReactNode }) {
  const cls = {
    ok: "text-[var(--kp-ok-ink)]",
    warn: "text-[var(--kp-warn-ink)]",
    bad: "text-[var(--kp-bad-ink)]",
  }[tone];
  return (
    <li className={`flex gap-2 ${cls}`}>
      {tone === "ok" ? <CircleCheck className="mt-0.5 size-4 shrink-0" aria-hidden /> : <CircleAlert className="mt-0.5 size-4 shrink-0" aria-hidden />}
      <span>{children}</span>
    </li>
  );
}

function Check({ checked, onChange, children }: { checked: boolean; onChange: (v: boolean) => void; children: React.ReactNode }) {
  return (
    <label className="flex cursor-pointer items-start gap-2">
      <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} className="mt-0.5 size-4 shrink-0 accent-[var(--kp-accent)]" />
      <span>{children}</span>
    </label>
  );
}

/** Заголовок группы: отметить все её позиции, оборудование из инвойса и единица клиента, к которой привязать позиции. */
function GroupHead({ title, index, lines, choice, onToggle, unit, onUnit, hasClient }: {
  title: string;
  index: number | null;
  lines: InvoiceLine[];
  choice: InvoiceChoice;
  onToggle: (positions: number[], on: boolean) => void;
  unit?: string | null;
  onUnit?: (id: string | null) => void;
  hasClient: boolean;
}) {
  const t = useT();
  const { equipment } = useQuote();
  const selectId = useId();
  const taken = lines.filter((l) => choice.take.has(l.pos)).length;
  return (
    <header className="flex flex-wrap items-center gap-x-3 gap-y-2 border-b border-[var(--kp-divider)] bg-[var(--kp-head)] px-4 py-2.5">
      <input
        type="checkbox"
        checked={taken === lines.length}
        ref={(el) => {
          if (el) el.indeterminate = taken > 0 && taken < lines.length;
        }}
        onChange={(e) => onToggle(lines.map((l) => l.pos), e.target.checked)}
        aria-label={t("Все позиции группы «{g}»", { g: title })}
        className="size-4 accent-[var(--kp-accent)]"
      />
      {index !== null && <Cog className="size-4 text-[var(--kp-accent-ink)]" aria-hidden />}
      <h3 className="min-w-0 text-[13.5px] font-semibold">{title}</h3>
      <span className="text-[12.5px] text-[var(--kp-ink3)]">{t("{a} из {b}", { a: taken, b: lines.length })}</span>
      {onUnit && (
        <span className="flex items-center gap-2 text-[12.5px] md:ml-auto">
          <label htmlFor={selectId} className="text-[var(--kp-ink3)]">{t("Для оборудования")}</label>
          {hasClient ? (
            <select id={selectId} value={unit ?? ""} onChange={(e) => onUnit(e.target.value || null)}
              className={`h-8 max-w-[260px] rounded-lg border border-[var(--kp-border)] bg-[var(--kp-card)] px-2 text-[12.5px] ${focusRing}`}>
              <option value="">{t("Без привязки")}</option>
              {equipment.map((e) => (
                <option key={e.id} value={e.id}>{unitLabel(e)}</option>
              ))}
            </select>
          ) : (
            <span id={selectId} className="text-[var(--kp-ink3)]">{t("выберите клиента в КП")}</span>
          )}
        </span>
      )}
    </header>
  );
}

/** Позиции группы: на компьютере — таблица, на телефоне — карточки. */
function Lines({ lines, choice, onToggle }: { lines: InvoiceLine[]; choice: InvoiceChoice; onToggle: (positions: number[], on: boolean) => void }) {
  const t = useT();
  const { form } = useQuote();
  const grid = "grid grid-cols-[20px_36px_120px_minmax(0,1fr)_72px_84px_56px_92px_92px] items-start gap-x-3";
  return (
    <>
      <div className={`${grid} border-b border-[var(--kp-divider)] px-4 py-2 text-[11px] font-medium uppercase tracking-[0.02em] text-[var(--kp-ink3)] max-md:hidden`} aria-hidden>
        <span />
        <span>№</span>
        <span>{t("Артикул")}</span>
        <span>{t("Название")}</span>
        <span className="text-right">{t("Кол-во")}</span>
        <span className="text-right">{t("Цена")}</span>
        <span className="text-right">{t("Скидка")}</span>
        <span className="text-right">{t("Закупка за ед.")}</span>
        <span className="text-right">{t("Сумма")}</span>
      </div>
      <ul>
        {lines.map((l) => {
          const name = choice.russian && l.catalogName ? l.catalogName : l.name;
          const other = name === l.name ? l.catalogName : l.name;
          const dup = inQuote(form.lines, l);
          const on = choice.take.has(l.pos);
          const label = t("Позиция {n}: {name}", { n: l.pos, name });
          return (
            <li key={l.pos} className={`border-b border-[var(--kp-divider)] px-4 py-2 text-[13px] last:border-b-0 ${on ? "" : "opacity-60"}`}>
              <label className={`${grid} max-md:hidden`}>
                <input type="checkbox" checked={on} onChange={(e) => onToggle([l.pos], e.target.checked)} aria-label={label} className="mt-0.5 size-4 accent-[var(--kp-accent)]" />
                <span className="tabular-nums text-[var(--kp-ink3)]">{l.pos}</span>
                <span className="break-all tabular-nums text-[var(--kp-ink2)]">{l.article ?? "—"}</span>
                <span className="min-w-0">
                  <span className="block text-[var(--kp-ink)]">{name}</span>
                  {(other || l.note || dup) && (
                    <span className="block text-[12px] text-[var(--kp-ink3)]">
                      {[other, l.note, dup ? t("уже в КП") : null].filter(Boolean).join(" · ")}
                    </span>
                  )}
                </span>
                <span className="text-right tabular-nums">{qtyText(l.quantity)} {l.unit}</span>
                <span className="text-right tabular-nums">{amount(l.unitPrice)}</span>
                <span className="text-right tabular-nums text-[var(--kp-ink3)]">{l.discount ? `−${qtyText(l.discount)} %` : "—"}</span>
                <span className="text-right font-medium tabular-nums">{amount(l.unitCost)}</span>
                <span className={`text-right tabular-nums ${l.mismatch ? "font-semibold text-[var(--kp-bad-ink)]" : ""}`}
                  title={l.mismatch ? t("Кол-во × цена со скидкой не равно сумме строки") : undefined}>
                  {l.mismatch ? "! " : ""}{amount(l.total)}
                </span>
              </label>
              <label className="flex gap-3 md:hidden">
                <input type="checkbox" checked={on} onChange={(e) => onToggle([l.pos], e.target.checked)} aria-label={label} className="mt-0.5 size-4 shrink-0 accent-[var(--kp-accent)]" />
                <span className="min-w-0 flex-1">
                  <span className="block text-[var(--kp-ink)]">{l.pos}. {name}</span>
                  <span className="block text-[12px] text-[var(--kp-ink3)]">
                    {[l.article, other, l.note, dup ? t("уже в КП") : null].filter(Boolean).join(" · ")}
                  </span>
                  <span className={`mt-0.5 block tabular-nums text-[12.5px] ${l.mismatch ? "text-[var(--kp-bad-ink)]" : "text-[var(--kp-ink2)]"}`}>
                    {qtyText(l.quantity)} {l.unit} × {amount(l.unitCost)} = {l.mismatch ? "! " : ""}{amount(l.total)}
                    {l.discount ? ` · ${t("скидка {d} %", { d: qtyText(l.discount) })}` : ""}
                  </span>
                </span>
              </label>
            </li>
          );
        })}
      </ul>
    </>
  );
}
