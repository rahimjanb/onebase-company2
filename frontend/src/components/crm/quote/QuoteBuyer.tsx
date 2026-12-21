"use client";

import Link from "next/link";
import { useEffect, useId, useRef, useState } from "react";
import { Building2, Loader2, Search } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { clientStatusLabels, dateLabel, type ClientRow, type ClientStatus, type Page } from "@/lib/crm";
import { equipmentPrint } from "@/lib/quote-form";
import type { QuoteClientCard } from "@/lib/quotes";
import { Card, field, Field, focusRing, ghostButton, useProblem, useQuote } from "./ui";

const initials = (name: string) =>
  name
    .replace(/[«»"'()]/g, " ")
    .split(/\s+/)
    .filter((w) => w && !/^(ООО|ОАО|ЗАО|АО|ИП|ЧП|СП|МЧЖ|ХК|OOO|MCHJ)$/i.test(w))
    .slice(0, 2)
    .map((w) => w[0]!.toUpperCase())
    .join("") || "—";

/**
 * Шаг 1 «Покупатель»: клиент поиском по названию или ИНН → карточка клиента (инициалы, название, «город · статус · N единиц оборудования ·
 * последнее КП», «Сменить» — пока КП не сохранено); «Покупатель в КП» и «Город»; оборудование «модель · S/N» заполняет «Оборудование в КП»
 * (тип и модель), если поле пустое.
 */
export function QuoteBuyer({
  card,
  cardLoading,
  canChangeClient,
  onPick,
  onClear,
}: {
  card: QuoteClientCard | null;
  cardLoading: boolean;
  canChangeClient: boolean;
  onPick: (client: ClientRow) => void;
  onClear: () => void;
}) {
  const t = useT();
  const { form, set, editable } = useQuote();
  const clientError = useProblem("client");
  const ids = { buyer: useId(), city: useId(), equipment: useId(), print: useId() };
  const equipment = card?.equipment ?? [];

  return (
    <Card icon={<Building2 className="size-4" />} title={t("Покупатель")} step={1}>
      <div className="space-y-4">
        {form.client ? (
          <ClientCard card={card} fallback={form.client.name} loading={cardLoading} canChange={canChangeClient && editable} onClear={onClear} />
        ) : (
          <ClientSearch onPick={onPick} error={clientError} />
        )}

        <div className="grid gap-4 sm:grid-cols-[minmax(0,1.4fr)_minmax(0,1fr)]">
          <Field label={t("Покупатель в КП")} htmlFor={ids.buyer} hint={t("Как в договоре: печатается в КП")}>
            <input id={ids.buyer} value={form.buyerName} onChange={(e) => set({ buyerName: e.target.value })} className={field} maxLength={300} disabled={!editable}
              placeholder={form.client?.name ?? t("ООО «…»")} />
          </Field>
          <Field label={t("Город")} htmlFor={ids.city}>
            <input id={ids.city} value={form.buyerCity} onChange={(e) => set({ buyerCity: e.target.value })} className={field} maxLength={300} disabled={!editable}
              placeholder={t("г. Ташкент")} />
          </Field>
        </div>

        <div className="grid gap-4 sm:grid-cols-[minmax(0,1fr)_minmax(0,1.4fr)]">
          <Field label={t("Оборудование клиента")} htmlFor={ids.equipment}
            hint={form.client && !cardLoading && equipment.length === 0 ? t("У клиента нет оборудования в CRM") : undefined}>
            <select
              id={ids.equipment}
              value={form.equipmentId ?? ""}
              disabled={!editable || equipment.length === 0}
              onChange={(e) => {
                const found = equipment.find((x) => x.id === e.target.value) ?? null;
                set({
                  equipmentId: found?.id ?? null,
                  // «Оборудование в КП» заполняется, только если оно пустое: введённое вручную не теряется.
                  ...(found && !form.equipmentText.trim() ? { equipmentText: equipmentPrint(found) } : {}),
                });
              }}
              className={`${field} pr-8`}>
              <option value="">{t("Не выбрано")}</option>
              {equipment.map((x) => (
                <option key={x.id} value={x.id}>
                  {x.label ?? x.text}
                </option>
              ))}
            </select>
          </Field>
          <Field label={t("Оборудование в КП")} htmlFor={ids.print} hint={t("Печатается после «Оборудование:»")}>
            <input id={ids.print} value={form.equipmentText} onChange={(e) => set({ equipmentText: e.target.value })} className={field} maxLength={500}
              disabled={!editable} placeholder={t("Куттер K 204")} />
          </Field>
        </div>
      </div>
    </Card>
  );
}

function ClientCard({ card, fallback, loading, canChange, onClear }: { card: QuoteClientCard | null; fallback: string; loading: boolean; canChange: boolean; onClear: () => void }) {
  const t = useT();
  const name = card?.name ?? fallback;
  const facts = card
    ? [
        card.city,
        t(clientStatusLabels[card.status as ClientStatus] ?? card.status),
        t("{n} ед. оборудования", { n: card.equipmentCount }),
        card.lastQuote ? t("последнее КП {d}", { d: dateLabel(card.lastQuote) }) : t("КП ещё не было"),
      ].filter(Boolean)
    : [];
  return (
    <div className="flex items-center gap-3 rounded-[10px] border border-[var(--kp-border)] bg-[var(--kp-head)] p-3">
      <span className="grid size-10 shrink-0 place-items-center rounded-full bg-[var(--kp-accent-soft)] text-[13px] font-semibold text-[var(--kp-accent-ink)]" aria-hidden>
        {initials(name)}
      </span>
      <div className="min-w-0 flex-1">
        {card ? (
          <Link href={`/crm/clients/${card.id}`} className={`block truncate rounded text-[14.5px] font-semibold text-[var(--kp-ink)] hover:text-[var(--kp-accent-ink)] ${focusRing}`}>
            {name}
          </Link>
        ) : (
          <p className="truncate text-[14.5px] font-semibold text-[var(--kp-ink)]">{name}</p>
        )}
        <p className="mt-0.5 truncate text-[12.5px] text-[var(--kp-ink3)]">
          {loading ? (
            <span className="inline-flex items-center gap-1.5">
              <Loader2 className="size-3 animate-spin" aria-hidden /> {t("Загрузка…")}
            </span>
          ) : (
            facts.join(" · ")
          )}
          {card?.inn && !loading ? ` · ${t("ИНН {inn}", { inn: card.inn })}` : ""}
        </p>
      </div>
      {canChange && (
        <button type="button" onClick={onClear} className={`${ghostButton} shrink-0 px-1 py-1`}>
          {t("Сменить")}
        </button>
      )}
    </div>
  );
}

/** Поиск клиента: название или ИНН; ↑↓ и Enter — по списку (combobox). */
function ClientSearch({ onPick, error }: { onPick: (client: ClientRow) => void; error: string | null }) {
  const t = useT();
  const [query, setQuery] = useState("");
  const [found, setFound] = useState<ClientRow[] | null>(null);
  const [active, setActive] = useState(0);
  const [open, setOpen] = useState(false);
  const listId = useId();
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (!open) return;
    let stale = false;
    const timer = setTimeout(() => {
      bff<Page<ClientRow>>(`crm/clients?${new URLSearchParams({ q: query.trim(), pageSize: "8" })}`)
        .then((page) => {
          if (stale) return;
          setFound(page.items);
          setActive(0);
        })
        .catch(() => !stale && setFound([]));
    }, 220);
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  }, [query, open]);

  const pick = (c: ClientRow) => {
    setOpen(false);
    onPick(c);
  };

  return (
    <Field label={t("Клиент")} error={error} htmlFor={`${listId}-input`}>
      <div className="relative">
        <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-[var(--kp-ink4)]" aria-hidden />
        <input
          id={`${listId}-input`}
          ref={inputRef}
          role="combobox"
          aria-expanded={open}
          aria-controls={listId}
          aria-autocomplete="list"
          aria-activedescendant={open && found?.[active] ? `${listId}-${active}` : undefined}
          value={query}
          onChange={(e) => {
            setQuery(e.target.value);
            setOpen(true);
          }}
          onFocus={() => setOpen(true)}
          onBlur={() => setTimeout(() => setOpen(false), 150)}
          onKeyDown={(e) => {
            if (!found || found.length === 0) return;
            if (e.key === "ArrowDown") {
              e.preventDefault();
              setActive((a) => Math.min(found.length - 1, a + 1));
            } else if (e.key === "ArrowUp") {
              e.preventDefault();
              setActive((a) => Math.max(0, a - 1));
            } else if (e.key === "Enter" && open) {
              e.preventDefault();
              pick(found[active]);
            } else if (e.key === "Escape") setOpen(false);
          }}
          className={`${field} pl-9 ${error ? "border-[var(--kp-bad)]" : ""}`}
          placeholder={t("Название клиента или ИНН")}
          autoComplete="off"
        />
        {open && (
          <ul id={listId} role="listbox" className="absolute inset-x-0 top-[calc(100%+4px)] z-30 max-h-72 overflow-y-auto rounded-[10px] border border-[var(--kp-border)] bg-[var(--kp-card)] py-1 shadow-[var(--kp-shadow-pop)]">
            {found === null ? (
              <li className="flex items-center gap-2 px-3 py-2.5 text-sm text-[var(--kp-ink3)]">
                <Loader2 className="size-3.5 animate-spin" aria-hidden /> {t("Поиск…")}
              </li>
            ) : found.length === 0 ? (
              <li className="px-3 py-2.5 text-sm text-[var(--kp-ink3)]">{t("Клиент не найден")}</li>
            ) : (
              found.map((c, i) => (
                <li
                  key={c.id}
                  id={`${listId}-${i}`}
                  role="option"
                  aria-selected={i === active}
                  onMouseDown={(e) => e.preventDefault()}
                  onMouseEnter={() => setActive(i)}
                  onClick={() => pick(c)}
                  className={`flex cursor-pointer items-center gap-3 px-3 py-2 ${i === active ? "bg-[var(--kp-head)]" : ""}`}>
                  <span className="grid size-8 shrink-0 place-items-center rounded-full bg-[var(--kp-plate)] text-[11.5px] font-semibold text-[var(--kp-ink2)]" aria-hidden>
                    {initials(c.name)}
                  </span>
                  <span className="min-w-0 flex-1">
                    <span className="block truncate text-sm font-medium text-[var(--kp-ink)]">{c.name}</span>
                    <span className="block truncate text-[12px] text-[var(--kp-ink3)]">
                      {[c.inn ? t("ИНН {inn}", { inn: c.inn }) : null, c.region?.name, t(clientStatusLabels[c.status])].filter(Boolean).join(" · ")}
                    </span>
                  </span>
                </li>
              ))
            )}
          </ul>
        )}
      </div>
    </Field>
  );
}
