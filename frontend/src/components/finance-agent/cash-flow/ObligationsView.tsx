"use client";

import { useState } from "react";
import { Loader2, Plus, Search } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import {
  categoryLabel,
  day,
  directionLabel,
  money,
  obligationStatusLabel,
  obligationStatusTone,
  parseNumber,
  planCurrencies,
  todayTashkent,
  type CashFlowOptions,
  type Direction,
  type ObligationInput,
  type ObligationPage,
  type ObligationSearch,
} from "@/lib/cash-flow";
import { cashFlowApi } from "@/lib/cash-flow-api";
import { ObligationSheet } from "./ObligationSheet";
import { Badge, EntitySelect, ErrorText, errorText, ItemSelect, Labeled, Pills, Stat } from "./parts";

const pageSize = 50;
type Status = "open" | "partial" | "overdue" | "closed" | "all";

/**
 * Обязательства — плановые платежи платёжного календаря (и заказов поставщикам): к оплате и к получению, остаток после сверки с оплатами.
 * В отчёт ДДС входит только неоплаченный остаток; закрытые оплатами — уже в факте.
 */
export function ObligationsView({ options, initial, search: start }: { options: CashFlowOptions; initial: ObligationPage; search: ObligationSearch }) {
  const t = useT();
  const [page, setPage] = useState(initial);
  const [q, setQ] = useState<ObligationSearch>(start);
  const [text, setText] = useState(start.search ?? "");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [open, setOpen] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);

  async function load(next: Partial<ObligationSearch> = {}, more = false) {
    const s: ObligationSearch = { ...q, ...next };
    setQ(s);
    setBusy(true);
    setError(null);
    try {
      const clean = Object.fromEntries(Object.entries(s).filter(([, v]) => v !== undefined && v !== "")) as ObligationSearch;
      const result = await cashFlowApi.obligations({ ...clean, skip: more ? page.items.length : 0, take: pageSize });
      setPage(more ? { ...result, items: [...page.items, ...result.items] } : result);
      const params = new URLSearchParams(Object.entries(clean).filter(([k]) => k !== "skip" && k !== "take").map(([k, v]) => [k, String(v)]));
      window.history.replaceState(null, "", params.size ? `?${params}` : window.location.pathname);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
      <div className="grid grid-cols-2 gap-2 sm:gap-3 lg:grid-cols-3">
        <Stat label={t("К получению, сум")} value={money(page.remainingInUzs, 0)} tone="text-ok" hint={t("остаток по выбранным")} />
        <Stat label={t("К оплате, сум")} value={money(page.remainingOutUzs, 0)} hint={t("остаток по выбранным")} />
        <Stat label={t("Найдено")} value={String(page.total)} />
      </div>
      {page.missingRates.length > 0 && (
        <p className="text-sm text-warn">{t("Нет курса плана для {list} — эти суммы в итоги не вошли.", { list: page.missingRates.join(", ") })}</p>
      )}

      <section className="rounded-xl border border-line bg-surface">
        <div className="flex flex-wrap items-center gap-2 border-b border-line p-3">
          <form className="relative w-full sm:w-auto sm:min-w-[220px] sm:flex-1" onSubmit={(e) => { e.preventDefault(); void load({ search: text.trim() || undefined }); }}>
            <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" />
            <input className={`${field} pl-9`} value={text} onChange={(e) => setText(e.target.value)} placeholder={t("Контрагент, номер документа, комментарий")} />
          </form>
          <div className="w-full sm:w-56">
            <EntitySelect options={options} value={q.legalEntityId ?? ""} all={t("Все доступные")} onChange={(v) => load({ legalEntityId: v || undefined })} />
          </div>
          <div className="w-[calc(50%-4px)] sm:w-44">
            <select className={field} value={q.flow ?? ""} onChange={(e) => load({ flow: e.target.value || undefined })} aria-label={t("Направление")}>
              <option value="">{t("К оплате и к получению")}</option>
              <option value="out">{t("К оплате")}</option>
              <option value="in">{t("К получению")}</option>
            </select>
          </div>
          <div className="w-[calc(50%-4px)] sm:w-40"><input type="date" className={field} value={q.from ?? ""} onChange={(e) => load({ from: e.target.value || undefined })} aria-label={t("С даты")} /></div>
          <div className="w-[calc(50%-4px)] sm:w-40"><input type="date" className={field} value={q.to ?? ""} onChange={(e) => load({ to: e.target.value || undefined })} aria-label={t("По дату")} /></div>
          {busy && <Loader2 className="size-4 animate-spin text-ink-3" />}
          {options.canPlan && (
            <button type="button" className={`${primary} sm:ml-auto`} onClick={() => setCreating(true)}><Plus className="size-4" />{t("Обязательство")}</button>
          )}
        </div>
        <div className="border-b border-line px-3 py-2">
          <Pills<Status> value={(q.status ?? "open") as Status} onChange={(v) => load({ status: v === "open" ? undefined : v })} items={[
            { key: "open", label: t("Открытые") },
            { key: "overdue", label: t("Просроченные") },
            { key: "partial", label: t("Оплачены частично") },
            { key: "closed", label: t("Закрытые") },
            { key: "all", label: t("Все") },
          ]} />
        </div>
        <ErrorText error={error} />
        {page.items.length === 0 ? (
          <p className="p-6 text-center text-sm text-ink-3">{t("Обязательств нет.")}</p>
        ) : (
          <>
            <ul className="divide-y divide-line md:hidden">
              {page.items.map((o) => (
                <li key={o.id}>
                  <button type="button" onClick={() => setOpen(o.id)} className="flex w-full gap-3 px-4 py-3 text-left text-sm hover:bg-muted">
                    <div className="min-w-0 flex-1">
                      <div className="truncate font-medium">{o.counterparty ?? t(categoryLabel[o.category] ?? o.category)}</div>
                      <div className={`truncate text-xs ${o.overdue ? "text-bad" : "text-ink-3"}`}>{day(o.date)} · {o.legalEntityName ?? t("юрлицо не указано")}</div>
                      <div className="mt-1 flex flex-wrap gap-1.5"><Badge tone={obligationStatusTone[o.status]}>{t(obligationStatusLabel[o.status])}</Badge>{o.itemName && <span className="truncate text-xs text-ink-2">{o.itemName}</span>}</div>
                    </div>
                    <div className="shrink-0 text-right">
                      <div className={`font-medium tabular-nums ${o.flow === "in" ? "text-ok" : ""}`}>{o.flow === "in" ? "+" : "−"}{money(o.remaining)} {o.currency}</div>
                      {o.matchedAmount > 0 && <div className="text-xs text-ink-3">{t("из {sum}", { sum: money(o.amount) })}</div>}
                    </div>
                  </button>
                </li>
              ))}
            </ul>
            <div className="hidden overflow-x-auto md:block">
              <table className="w-full min-w-[900px] text-sm">
                <thead>
                  <tr className="border-b border-line text-left text-xs text-ink-3">
                    <th className="px-4 py-2 font-medium">{t("Дата")}</th>
                    <th className="px-2 py-2 font-medium">{t("Контрагент")}</th>
                    <th className="px-2 py-2 font-medium">{t("Юрлицо")}</th>
                    <th className="px-2 py-2 font-medium">{t("Статья")}</th>
                    <th className="px-2 py-2 text-right font-medium">{t("Сумма")}</th>
                    <th className="px-2 py-2 text-right font-medium">{t("Остаток")}</th>
                    <th className="px-4 py-2 font-medium">{t("Статус")}</th>
                  </tr>
                </thead>
                <tbody>
                  {page.items.map((o) => (
                    <tr key={o.id} onClick={() => setOpen(o.id)} className="cursor-pointer border-b border-line align-top last:border-0 hover:bg-muted">
                      <td className={`whitespace-nowrap px-4 py-2.5 ${o.overdue ? "text-bad" : ""}`}>{day(o.date)}</td>
                      <td className="max-w-[300px] px-2 py-2.5">
                        <div className="truncate font-medium">{o.counterparty ?? "—"}</div>
                        <div className="truncate text-xs text-ink-3">{t(categoryLabel[o.category] ?? o.category)}{o.documentNumber ? ` · №${o.documentNumber}` : ""}{o.note ? ` · ${o.note}` : ""}</div>
                      </td>
                      <td className="max-w-[180px] truncate px-2 py-2.5">{o.legalEntityName ?? <span className="text-ink-3">—</span>}</td>
                      <td className="max-w-[200px] truncate px-2 py-2.5 text-ink-2">{o.itemName ?? "—"}</td>
                      <td className="whitespace-nowrap px-2 py-2.5 text-right tabular-nums">{o.flow === "in" ? "+" : "−"}{money(o.amount)} {o.currency}</td>
                      <td className="whitespace-nowrap px-2 py-2.5 text-right font-medium tabular-nums">{money(o.remaining)}</td>
                      <td className="px-4 py-2.5">
                        <Badge tone={obligationStatusTone[o.status]}>{t(obligationStatusLabel[o.status])}</Badge>
                        {o.overdue && <div className="mt-0.5 text-xs text-bad">{t("просрочено")}</div>}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}
        {page.items.length < page.total && (
          <div className="border-t border-line p-3 text-center">
            <button type="button" className={button} onClick={() => load({}, true)} disabled={busy}>{t("Показать ещё ({n})", { n: page.total - page.items.length })}</button>
          </div>
        )}
      </section>

      {open && <ObligationSheet id={open} options={options} onClose={() => setOpen(null)} onChanged={() => load()} />}
      {creating && <ObligationForm options={options} defaultEntity={q.legalEntityId} onClose={() => setCreating(false)} onSaved={(id) => { setCreating(false); void load(); setOpen(id); }} />}
    </div>
  );
}

/** Новое обязательство — плановый платёж платёжного календаря (то же видно в «Финансы → План»). */
function ObligationForm({ options, defaultEntity, onClose, onSaved }: { options: CashFlowOptions; defaultEntity?: string; onClose: () => void; onSaved: (id: string) => void }) {
  const t = useT();
  const [entity, setEntity] = useState(defaultEntity ?? (options.legalEntities.length === 1 ? options.legalEntities[0].id : ""));
  const [date, setDate] = useState(todayTashkent());
  const [flow, setFlow] = useState<Direction>("out");
  const [amount, setAmount] = useState("");
  const [currency, setCurrency] = useState("UZS");
  const [item, setItem] = useState("");
  const [category, setCategory] = useState("supplier");
  const [counterparty, setCounterparty] = useState("");
  const [inn, setInn] = useState("");
  const [documentNumber, setDocumentNumber] = useState("");
  const [note, setNote] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function save() {
    const value = parseNumber(amount);
    if (value === null || value <= 0) return setError(t("Сумма должна быть больше нуля."));
    const input: ObligationInput = {
      legalEntityId: entity || null,
      date,
      flow,
      amount: value,
      currency,
      itemId: item || null,
      counterparty: counterparty.trim() || null,
      counterpartyInn: inn.trim() || null,
      documentNumber: documentNumber.trim() || null,
      note: note.trim() || null,
      category,
    };
    setBusy(true);
    setError(null);
    try {
      onSaved((await cashFlowApi.createObligation(input)).id);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Sheet open onClose={onClose} size="xl" title={t("Новое обязательство")} subtitle={t("Плановый платёж: попадёт в платёжный календарь и в ДДС как обязательство")}
      footer={
        <div className="flex flex-wrap items-center justify-end gap-2">
          <ErrorText error={error} />
          <button type="button" className={button} onClick={onClose}>{t("Отмена")}</button>
          <button type="button" className={primary} onClick={save} disabled={busy}>{t("Добавить")}</button>
        </div>
      }>
      <div className="grid gap-3 pb-2 sm:grid-cols-2">
        <Labeled label={t("Юрлицо")}>
          <EntitySelect options={options} value={entity} all={t("Не указано")} onChange={(v) => { setEntity(v); setItem(""); }} />
        </Labeled>
        <Labeled label={t("Дата платежа")}>
          <input type="date" className={field} value={date} onChange={(e) => setDate(e.target.value)} />
        </Labeled>
        <Labeled label={t("Направление")}>
          <div className="flex gap-2">
            {(["out", "in"] as Direction[]).map((d) => (
              <button key={d} type="button" onClick={() => { setFlow(d); setItem(""); setCategory(d === "in" ? "customer" : "supplier"); }}
                className={`h-10 flex-1 rounded-lg border text-sm ${flow === d ? "border-accent bg-accent/10 font-medium text-accent" : "border-line text-ink-2"}`}>
                {d === "out" ? t("К оплате") : t("К получению")}
              </button>
            ))}
          </div>
        </Labeled>
        <div className="grid grid-cols-[1fr_7rem] gap-2">
          <Labeled label={t("Сумма")}>
            <input className={field} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} placeholder="0" />
          </Labeled>
          <Labeled label={t("Валюта")}>
            <select className={field} value={currency} onChange={(e) => setCurrency(e.target.value)}>
              {planCurrencies.map((c) => (
                <option key={c} value={c}>{c}</option>
              ))}
            </select>
          </Labeled>
        </div>
        <Labeled label={t("Статья ДДС")}>
          <ItemSelect items={options.items} legalEntityId={entity || null} direction={flow} value={item} onChange={setItem} empty={t("Без статьи")} />
        </Labeled>
        <Labeled label={t("Статья календаря")}>
          <select className={field} value={category} onChange={(e) => setCategory(e.target.value)}>
            {Object.entries(categoryLabel).map(([k, v]) => (
              <option key={k} value={k}>{t(v)}</option>
            ))}
          </select>
        </Labeled>
        <Labeled label={t("Контрагент")}>
          <input className={field} value={counterparty} onChange={(e) => setCounterparty(e.target.value)} maxLength={300} />
        </Labeled>
        <Labeled label={t("ИНН контрагента")}>
          <input className={field} inputMode="numeric" value={inn} onChange={(e) => setInn(e.target.value)} maxLength={20} />
        </Labeled>
        <Labeled label={t("Номер документа")} hint={t("Счёт или договор — помогает найти оплату при сверке.")}>
          <input className={field} value={documentNumber} onChange={(e) => setDocumentNumber(e.target.value)} maxLength={100} />
        </Labeled>
        <Labeled label={t("Комментарий")}>
          <input className={field} value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} />
        </Labeled>
        <p className="text-xs text-ink-3 sm:col-span-2">{t(directionLabel[flow])}: {t("сумма в отчёте ДДС пересчитывается в сумы по курсу плана.")}</p>
      </div>
    </Sheet>
  );
}
