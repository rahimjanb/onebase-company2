"use client";

import { Plus, Trash2 } from "lucide-react";
import { useT } from "@/i18n/client";
import type { T } from "@/i18n/core";
import { qty, sum, type StockItem } from "@/lib/crm";
import { computedSum, lineIssues, lineSum, numberText, parseNumber, stockMove, tidyNumber, type LineIssue, type SaleLine } from "@/lib/crm-sale";
import { ItemSearch } from "./SaleParts";
import styles from "./SaleDialog.module.css";

export type LinesProps = {
  lines: SaleLine[];
  attempted: boolean;
  /** Строка журнала до документов продаж: одна позиция, без добавления и удаления, склад не списывается. */
  legacy: boolean;
  flashKey: string | null;
  uid: string;
  clientId: string | null;
  originals: Record<string, number>;
  onChange: (key: string, patch: Partial<SaleLine>) => void;
  onRemove: (key: string) => void;
  onPick: (item: StockItem) => void;
  onPickArticle: (text: string) => void;
  onAdd: () => void;
  /** Enter в цене последней позиции — поиск новой. */
  onLastPriceEnter: () => void;
};

const unitOf = (line: SaleLine, t: T) => line.unit.trim() || t("шт");

/** Тексты ошибок позиции — у каждого поля свой id (aria-describedby). */
function messages(issue: LineIssue, unit: string, t: T) {
  const q = {
    empty: t("укажите количество"),
    number: t("количество — не число"),
    positive: t("количество должно быть больше нуля"),
    over: t("больше остатка на {n} {unit}", { n: qty(issue.over), unit }),
  };
  const p = { empty: t("укажите цену"), number: t("цена — не число"), negative: t("цена не может быть меньше нуля") };
  const a = { number: t("сумма — не число"), positive: t("сумма должна быть больше нуля") };
  return {
    name: issue.name ? t("укажите позицию") : null,
    quantity: issue.quantity ? q[issue.quantity] : null,
    price: issue.price ? p[issue.price] : null,
    amount: issue.amount ? a[issue.amount] : null,
  };
}

const ids = (uid: string, key: string) => ({ n: `${uid}-${key}-n`, q: `${uid}-${key}-q`, p: `${uid}-${key}-p`, a: `${uid}-${key}-a`, s: `${uid}-${key}-s` });

/** Строка остатка: «остаток 876 000 → 756 000 шт» (зелёным), без склада — серым; ошибки — красным, каждая со своим id. */
function LineNotes({ line, issue, legacy, uid, onRecalc }: { line: SaleLine; issue: LineIssue; legacy: boolean; uid: string; onRecalc: () => void }) {
  const t = useT();
  const unit = unitOf(line, t);
  const text = messages(issue, unit, t);
  const id = ids(uid, line.key);
  const move = legacy ? null : stockMove(line);
  const computed = computedSum(line);
  const manual = line.amount.trim() !== "" && computed != null && parseNumber(line.amount) !== computed;
  return (
    <div className="mt-0.5 space-y-0.5 text-[11.5px] leading-4">
      {text.quantity ? null : move ? (
        <p id={id.s} className="tabular-nums text-[var(--ov-ok-ink)]">
          {parseNumber(line.quantity) ? t("остаток {now} → {after} {unit}", { now: qty(move.now), after: qty(move.after), unit }) : t("остаток {now} {unit}", { now: qty(move.now), unit })}
        </p>
      ) : (
        <p id={id.s} className="text-ink-3">
          {legacy ? t("до учёта склада — склад не списывается") : line.itemId ? t("остаток уточняется…") : t("без склада — услуга, доставка")}
        </p>
      )}
      {(["name", "quantity", "price", "amount"] as const).map((f) =>
        text[f] ? (
          <p key={f} id={id[f === "name" ? "n" : f === "quantity" ? "q" : f === "price" ? "p" : "a"]} className="font-medium text-[var(--ov-bad-ink)]">
            {text[f]}
          </p>
        ) : null,
      )}
      {manual && !text.amount && (
        <p className="text-ink-3">
          {t("сумма введена вручную")} ·{" "}
          <button type="button" onClick={onRecalc} className="font-medium text-[var(--ov-link)] hover:underline">
            {t("пересчитать")}
          </button>
        </p>
      )}
    </div>
  );
}

const cell = (invalid: boolean, mobile = false) =>
  `${mobile ? "h-[42px] text-[16px]" : "h-9 text-[13.5px]"} w-full min-w-0 rounded-[8px] border bg-surface px-2.5 text-right tabular-nums text-ink outline-none transition-colors focus:border-accent focus:ring-[3px] focus:ring-accent/15 ${
    invalid ? "border-bad" : "border-line hover:border-line-strong"}`;

/** Поля позиции: количество с единицей, цена, сумма (тоже поле: можно ввести вручную, Tab её пропускает). */
function useLineFields(line: SaleLine, props: LinesProps, last: boolean, mobile: boolean) {
  const t = useT();
  const issue = lineIssues(line, props.attempted);
  const id = ids(props.uid, line.key);
  const unit = unitOf(line, t);
  const computed = computedSum(line);
  const manual = line.amount.trim() !== "";
  const focusNext = (from: HTMLElement, selector: string) =>
    from.closest("[data-lines]")?.querySelector<HTMLInputElement>(selector)?.focus();
  const describe = (own: string | null, ownId: string) => [own ? ownId : null, id.s].filter(Boolean).join(" ");
  const quantity = (
    <div className="relative min-w-0">
      <input data-focus={`${line.key}:qty`} value={line.quantity} onChange={(e) => props.onChange(line.key, { quantity: e.target.value })}
        onBlur={(e) => props.onChange(line.key, { quantity: tidyNumber(e.target.value) })} inputMode="decimal" autoComplete="off"
        aria-label={t("Количество: {name}", { name: line.name })} aria-invalid={issue.quantity ? true : undefined}
        aria-describedby={describe(issue.quantity, id.q)} className={cell(issue.quantity != null, mobile)} style={{ paddingRight: 14 + unit.length * 7.5 }}
        onKeyDown={(e) => {
          if (e.key !== "Enter") return;
          e.preventDefault();
          focusNext(e.currentTarget, `[data-focus="${line.key}:price"]`);
        }} />
      <span className="pointer-events-none absolute right-2.5 top-1/2 -translate-y-1/2 text-[12px] text-ink-3">{unit}</span>
    </div>
  );
  const price = (
    <input data-focus={`${line.key}:price`} value={line.price} onChange={(e) => props.onChange(line.key, { price: e.target.value })}
      onBlur={(e) => props.onChange(line.key, { price: tidyNumber(e.target.value) })} inputMode="decimal" autoComplete="off"
      aria-label={t("Цена, сум: {name}", { name: line.name })} aria-invalid={issue.price ? true : undefined} aria-describedby={describe(issue.price, id.p)}
      className={cell(issue.price != null, mobile)} placeholder={mobile ? t("цена") : undefined}
      onKeyDown={(e) => {
        if (e.key !== "Enter") return;
        e.preventDefault();
        if (last) props.onLastPriceEnter();
        else {
          const next = props.lines[props.lines.findIndex((l) => l.key === line.key) + 1];
          if (next) focusNext(e.currentTarget, `[data-focus="${next.key}:${next.draft ? "search" : "qty"}"]`);
        }
      }} />
  );
  const amount = (
    <input value={manual ? line.amount : computed != null ? numberText(computed) : ""} placeholder="—" tabIndex={-1} inputMode="decimal" autoComplete="off"
      onChange={(e) => props.onChange(line.key, { amount: e.target.value })}
      onBlur={(e) => {
        const n = parseNumber(e.target.value);
        props.onChange(line.key, { amount: e.target.value.trim() === "" || (n != null && n === computed) ? "" : tidyNumber(e.target.value) });
      }}
      aria-label={t("Сумма, сум: {name}", { name: line.name })} aria-invalid={issue.amount ? true : undefined} aria-describedby={issue.amount ? id.a : undefined}
      title={t("Количество × цена. Можно ввести вручную; пусто — снова количество × цена.")}
      className={`h-9 w-full min-w-0 rounded-[8px] border bg-transparent px-2 text-right text-[13.5px] font-semibold tabular-nums outline-none transition-colors focus:border-accent focus:bg-surface ${
        issue.amount ? "border-bad" : "border-transparent hover:border-line"} ${manual ? "text-[var(--ov-link)]" : "text-ink"}`} />
  );
  return { issue, quantity, price, amount };
}

/** Название позиции: у товара склада — как на складе, у позиции без склада — поле (можно исправить). */
function LineName({ line, props, issue, mobile }: { line: SaleLine; props: LinesProps; issue: LineIssue; mobile: boolean }) {
  const t = useT();
  const id = ids(props.uid, line.key);
  const size = mobile ? "text-[14px]" : "text-[13.5px]";
  if (line.itemId)
    return (
      <>
        <p className={`line-clamp-2 ${size} font-semibold leading-[18px] text-ink`}>{line.name}</p>
        {line.code && <p className="truncate text-[11.5px] leading-4 text-ink-3">{line.code}</p>}
      </>
    );
  return (
    <input value={line.name} onChange={(e) => props.onChange(line.key, { name: e.target.value })} maxLength={200} aria-label={t("Позиция")}
      aria-invalid={issue.name ? true : undefined} aria-describedby={issue.name ? id.n : undefined}
      className={`-mx-1.5 w-[calc(100%+12px)] rounded-md border bg-transparent px-1.5 py-0.5 ${size} font-semibold text-ink outline-none hover:border-line focus:border-accent focus:bg-surface ${
        issue.name ? "border-bad" : "border-transparent"}`} />
  );
}

function RemoveButton({ line, onRemove, size = "size-7" }: { line: SaleLine; onRemove: (key: string) => void; size?: string }) {
  const t = useT();
  return (
    <button type="button" onClick={() => onRemove(line.key)}
      aria-label={line.draft ? t("Убрать пустую строку") : t("Удалить позицию {name}", { name: line.name })}
      className={`grid ${size} shrink-0 place-items-center rounded-md text-ink-3 transition-colors hover:bg-bad-soft hover:text-bad`}>
      <Trash2 className="size-4" aria-hidden />
    </button>
  );
}

const grid = "grid grid-cols-[minmax(0,1fr)_120px_96px_112px_28px] items-start gap-x-2.5 px-3";

function DesktopRow({ line, props, last }: { line: SaleLine; props: LinesProps; last: boolean }) {
  const { issue, quantity, price, amount } = useLineFields(line, props, last, false);
  return (
    <div data-line={line.key} className={`${grid} border-b border-[var(--ov-divider)] py-2.5 ${props.flashKey === line.key ? styles.flash : ""}`}>
      <div className="min-w-0 pt-px">
        <LineName line={line} props={props} issue={issue} mobile={false} />
        <LineNotes line={line} issue={issue} legacy={props.legacy} uid={props.uid} onRecalc={() => props.onChange(line.key, { amount: "" })} />
      </div>
      {quantity}
      {price}
      {amount}
      <div className="pt-1">{props.legacy ? null : <RemoveButton line={line} onRemove={props.onRemove} />}</div>
    </div>
  );
}

function DraftRow({ line, props, alone }: { line: SaleLine; props: LinesProps; alone: boolean }) {
  return (
    <div data-line={line.key} className="grid grid-cols-[minmax(0,1fr)_28px] items-start gap-x-2.5 border-b border-[var(--ov-divider)] px-3 py-2.5">
      <ItemSearch clientId={props.clientId} originals={props.originals} added={new Set(props.lines.flatMap((l) => (l.itemId && !l.draft ? [l.itemId] : [])))}
        onPick={props.onPick} onPickArticle={props.onPickArticle} onClose={alone ? null : () => props.onRemove(line.key)} fullScreen={false} focusKey={`${line.key}:search`} />
      <div className="pt-1">{alone ? null : <RemoveButton line={line} onRemove={props.onRemove} />}</div>
    </div>
  );
}

/** Таблица позиций на компьютере: товар · количество · цена · сумма · удалить; под ней — «+ Добавить позицию». */
export function DesktopLines(props: LinesProps) {
  const t = useT();
  const filled = props.lines.filter((l) => !l.draft);
  const lastKey = filled[filled.length - 1]?.key;
  return (
    <div data-lines className="rounded-xl border border-line">
      <div className={`${grid} rounded-t-xl border-b border-line bg-[var(--ov-head)] py-2 text-[11.5px] font-medium text-ink-3`} aria-hidden>
        <span>{t("Товар со склада")}</span>
        <span>{t("Количество")}</span>
        <span>{t("Цена, сум")}</span>
        <span className="text-right">{t("Сумма, сум")}</span>
        <span />
      </div>
      {props.lines.map((line) =>
        line.draft ? (
          <DraftRow key={line.key} line={line} props={props} alone={filled.length === 0} />
        ) : (
          <DesktopRow key={line.key} line={line} props={props} last={line.key === lastKey} />
        ),
      )}
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1 rounded-b-xl bg-[var(--ov-head)] px-3 py-2.5">
        <button type="button" onClick={props.onAdd} disabled={props.legacy} data-focus="add"
          className="inline-flex h-8 items-center gap-1.5 rounded-lg bg-accent-soft px-3 text-[13px] font-semibold text-accent-strong transition-colors hover:bg-accent-soft/70 disabled:cursor-not-allowed disabled:opacity-50">
          <Plus className="size-4" aria-hidden />
          {t("Добавить позицию")}
        </button>
        <span className="text-[11.5px] text-ink-3">
          {props.legacy ? t("Отгрузка до учёта склада — одна позиция; новые позиции — в новой отгрузке") : t("поиск по названию, коду или артикулу")}
        </span>
      </div>
    </div>
  );
}

function MobileCard({ line, props, last }: { line: SaleLine; props: LinesProps; last: boolean }) {
  const { issue, quantity, price } = useLineFields(line, props, last, true);
  const total = lineSum(line);
  return (
    <div data-line={line.key} className={`rounded-xl border border-line p-3 ${props.flashKey === line.key ? styles.flash : ""}`}>
      <div className="flex items-start gap-2">
        <div className="min-w-0 flex-1">
          <LineName line={line} props={props} issue={issue} mobile />
          <LineNotes line={line} issue={issue} legacy={props.legacy} uid={props.uid} onRecalc={() => props.onChange(line.key, { amount: "" })} />
        </div>
        {!props.legacy && <RemoveButton line={line} onRemove={props.onRemove} size="size-9 -mr-1.5 -mt-1.5" />}
      </div>
      <div className="mt-2.5 flex items-center gap-1.5">
        <div className="min-w-0 flex-[1.15]">{quantity}</div>
        <span className="text-[13px] text-ink-3" aria-hidden>
          ×
        </span>
        <div className="min-w-0 flex-1">{price}</div>
        <span className="text-[13px] text-ink-3" aria-hidden>
          =
        </span>
        <span className={`shrink-0 text-right text-[14px] font-semibold tabular-nums ${line.amount.trim() ? "text-[var(--ov-link)]" : "text-ink"}`}>
          {total != null ? sum(total) : "—"}
        </span>
      </div>
    </div>
  );
}

/** Позиции на телефоне — карточками; «+ Добавить позицию» открывает поиск на весь экран. */
export function MobileLines(props: LinesProps) {
  const t = useT();
  const filled = props.lines.filter((l) => !l.draft);
  const lastKey = filled[filled.length - 1]?.key;
  return (
    <div data-lines className="space-y-2.5">
      {filled.length === 0 && (
        <p className="rounded-xl border border-dashed border-line px-3 py-4 text-center text-[13px] text-ink-3">{t("Пока нет позиций — добавьте товар со склада")}</p>
      )}
      {filled.map((line) => (
        <MobileCard key={line.key} line={line} props={props} last={line.key === lastKey} />
      ))}
      <button type="button" onClick={props.onAdd} disabled={props.legacy} data-focus="add"
        className="flex h-[46px] w-full items-center justify-center gap-1.5 rounded-xl bg-accent-soft text-[14px] font-semibold text-accent-strong disabled:opacity-50">
        <Plus className="size-4" aria-hidden />
        {t("Добавить позицию")}
      </button>
      {props.legacy && <p className="text-[11.5px] text-ink-3">{t("Отгрузка до учёта склада — одна позиция; новые позиции — в новой отгрузке")}</p>}
    </div>
  );
}
