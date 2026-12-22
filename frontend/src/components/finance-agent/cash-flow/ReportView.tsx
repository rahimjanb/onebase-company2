"use client";

import { Fragment, useMemo, useState } from "react";
import Link from "next/link";
import { Loader2, TriangleAlert } from "lucide-react";
import { field } from "@/components/ai/form";
import { useT } from "@/i18n/client";
import {
  accountKindLabel,
  addMonths,
  cell,
  layerLabel,
  money,
  monthLabel,
  reportMoney,
  rowEmpty,
  rowTotal,
  scaleLabel,
  type CashFlowOptions,
  type CashFlowReport,
  type Layer,
  type ReportBlock,
  type ReportRow,
  type ReportSection,
  type Scale,
} from "@/lib/cash-flow";
import { cashFlowApi } from "@/lib/cash-flow-api";
import { EntitySelect, ErrorText, errorText } from "./parts";

type Values = Pick<ReportRow, "actual" | "committed" | "forecast">;

/** Строка таблицы отчёта: раздел, блок, группа статей, статья, итог. */
type Line = { key: string; kind: "section" | "block" | "group" | "row" | "net"; title: string; values: Values; row?: ReportRow; dim?: boolean };

const periods = [3, 6, 12, 24];

/**
 * Отчёт ДДС по месяцам: факт (подтверждённые операции), обязательства (неоплаченный остаток плановых платежей) и прогноз (сделки CRM).
 * Таблица с закреплённой первой колонкой на большом экране; на телефоне — выбор месяца и список.
 */
export function ReportView({ options, initial }: { options: CashFlowOptions; initial: CashFlowReport }) {
  const t = useT();
  const [report, setReport] = useState(initial);
  const [entity, setEntity] = useState(initial.legalEntityId ?? "");
  const [from, setFrom] = useState(initial.months[0] ? `${initial.months[0]}-01` : "");
  const [months, setMonths] = useState(initial.months.length || 12);
  const [layer, setLayer] = useState<Layer>("all");
  const [scale, setScale] = useState<Scale>(1000);
  const [showEmpty, setShowEmpty] = useState(false);
  const [mobileMonth, setMobileMonth] = useState(Math.max(initial.currentMonth, 0));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function load(next: { entity?: string; from?: string; months?: number }) {
    const e = next.entity ?? entity;
    const f = next.from ?? from;
    const m = next.months ?? months;
    setBusy(true);
    setError(null);
    try {
      const result = await cashFlowApi.report({ legalEntityId: e || undefined, from: f || undefined, months: m });
      setReport(result);
      setMobileMonth(Math.max(result.currentMonth, 0));
      // Адрес страницы — под выбранный отчёт: обновление и ссылка открывают его же.
      const params = new URLSearchParams();
      if (e) params.set("legalEntityId", e);
      if (f) params.set("from", f);
      params.set("months", String(m));
      window.history.replaceState(null, "", `?${params}`);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  const lines = useMemo(() => buildLines(report, layer, showEmpty), [report, layer, showEmpty]);
  const periodEnd = report.months.length ? endOfMonth(report.months[report.months.length - 1]) : "";
  const periodStart = report.months.length ? `${report.months[0]}-01` : "";
  const operationsHref = (row: ReportRow) =>
    `/finance-agent/operations?${new URLSearchParams({ itemId: row.itemId ?? "", from: periodStart, to: periodEnd, status: "confirmed", ...(report.legalEntityId ? { legalEntityId: report.legalEntityId } : {}) })}`;

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
      <section className="flex flex-wrap items-end gap-2 rounded-xl border border-line bg-surface p-3">
        <label className="grid w-full gap-1 text-xs text-ink-3 sm:w-56">
          {t("Юрлицо")}
          <EntitySelect options={options} value={entity} all={t("Все мои юрлица")} onChange={(v) => { setEntity(v); void load({ entity: v }); }} />
        </label>
        <label className="grid w-[calc(50%-4px)] gap-1 text-xs text-ink-3 sm:w-40">
          {t("С месяца")}
          <input type="month" className={field} value={from.slice(0, 7)} onChange={(e) => { if (!e.target.value) return; const v = `${e.target.value}-01`; setFrom(v); void load({ from: v }); }} />
        </label>
        <label className="grid w-[calc(50%-4px)] gap-1 text-xs text-ink-3 sm:w-32">
          {t("Период")}
          <select className={field} value={months} onChange={(e) => { const v = Number(e.target.value); setMonths(v); void load({ months: v }); }}>
            {periods.map((p) => (
              <option key={p} value={p}>{t("{n} мес.", { n: p })}</option>
            ))}
          </select>
        </label>
        <label className="grid w-[calc(50%-4px)] gap-1 text-xs text-ink-3 sm:w-48">
          {t("Показать")}
          <select className={field} value={layer} onChange={(e) => setLayer(e.target.value as Layer)}>
            {(Object.keys(layerLabel) as Layer[]).map((l) => (
              <option key={l} value={l}>{t(layerLabel[l])}</option>
            ))}
          </select>
        </label>
        <label className="grid w-[calc(50%-4px)] gap-1 text-xs text-ink-3 sm:w-32">
          {t("Суммы в")}
          <select className={field} value={scale} onChange={(e) => setScale(Number(e.target.value) as Scale)}>
            {([1, 1000, 1_000_000] as Scale[]).map((s) => (
              <option key={s} value={s}>{t(scaleLabel[s])}</option>
            ))}
          </select>
        </label>
        <div className="flex h-10 items-center gap-3">
          <label className="flex items-center gap-2 text-sm text-ink-2">
            <input type="checkbox" checked={showEmpty} onChange={(e) => setShowEmpty(e.target.checked)} className="size-4" />
            {t("Пустые строки")}
          </label>
          <button type="button" className="text-sm text-accent hover:underline" onClick={() => { const v = addMonths(from || `${report.months[0]}-01`, -months); setFrom(v); void load({ from: v }); }}>
            ← {t("Раньше")}
          </button>
          <button type="button" className="text-sm text-accent hover:underline" onClick={() => { const v = addMonths(from || `${report.months[0]}-01`, months); setFrom(v); void load({ from: v }); }}>
            {t("Позже")} →
          </button>
          {busy && <Loader2 className="size-4 animate-spin text-ink-3" />}
        </div>
      </section>

      <ErrorText error={error} />

      {report.warnings.length > 0 && (
        <ul className="grid gap-1 rounded-xl border border-warn/30 bg-warn-soft/40 p-3 text-sm text-ink-2">
          {report.warnings.map((w) => (
            <li key={w} className="flex gap-2">
              <TriangleAlert className="mt-0.5 size-4 shrink-0 text-warn" />
              <span>{t(w)}</span>
            </li>
          ))}
        </ul>
      )}

      <p className="text-xs text-ink-3">
        {t("Факт — только подтверждённые операции. Обязательства — неоплаченный остаток плановых платежей, прогноз — графики оплат сделок; план показан серым.")}{" "}
        {t("Суммы в {scale}, поступления со знаком +, платежи со знаком −.", { scale: t(scaleLabel[scale]) })}
      </p>

      {/* Большой экран: таблица, первая колонка закреплена, прокрутка — внутри таблицы. */}
      <section className="hidden overflow-hidden rounded-xl border border-line bg-surface-solid md:block">
        <div className="max-h-[75vh] overflow-auto">
          <table className="w-full border-separate border-spacing-0 text-sm">
            <thead className="sticky top-0 z-20">
              <tr className="text-xs text-ink-3">
                <th className="sticky left-0 z-30 min-w-[280px] border-b border-line bg-surface-solid px-4 py-2 text-left font-medium">{t("Статья")}</th>
                {report.months.map((m, i) => (
                  <th key={m} className={`whitespace-nowrap border-b border-line bg-surface-solid px-3 py-2 text-right font-medium ${i === report.currentMonth ? "text-accent" : ""}`}>
                    {monthLabel(m, t)}
                  </th>
                ))}
                <th className="whitespace-nowrap border-b border-line bg-surface-solid px-4 py-2 text-right font-medium">{t("Итого")}</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((line) => (
                <tr key={line.key} className={lineTone(line)}>
                  <td className={`sticky left-0 z-10 max-w-[360px] border-b border-line px-4 py-1.5 ${stickyTone(line)}`}>
                    <LineTitle line={line} href={line.row?.itemId ? operationsHref(line.row) : undefined} />
                  </td>
                  {report.months.map((m, i) => {
                    const c = cell(line.values, i, report.currentMonth, layer);
                    return (
                      <td key={m} className={`whitespace-nowrap border-b border-line px-3 py-1.5 text-right tabular-nums ${c.planned ? "italic text-ink-3" : ""} ${i === report.currentMonth ? "bg-accent/5" : ""}`}>
                        {reportMoney(c.value, scale)}
                      </td>
                    );
                  })}
                  <td className="whitespace-nowrap border-b border-line px-4 py-1.5 text-right font-medium tabular-nums">{reportMoney(rowTotal(line.values, layer), scale)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      {/* Телефон: месяц — лентой, строки — списком. */}
      <section className="grid grid-cols-[minmax(0,1fr)] gap-3 md:hidden">
        <div className="-mx-1 flex gap-1 overflow-x-auto px-1 pb-1">
          {report.months.map((m, i) => (
            <button key={m} type="button" onClick={() => setMobileMonth(i)}
              className={`shrink-0 rounded-full border px-3 py-1 text-sm ${mobileMonth === i ? "border-accent bg-accent/10 font-medium text-accent" : "border-line text-ink-2"}`}>
              {monthLabel(m, t)}
            </button>
          ))}
        </div>
        <ul className="divide-y divide-line rounded-xl border border-line bg-surface">
          {lines.map((line) => {
            const c = cell(line.values, mobileMonth, report.currentMonth, layer);
            if (line.kind === "row" && !showEmpty && Math.abs(c.value) < 0.005) return null;
            return (
              <li key={line.key} className={`flex items-baseline gap-3 px-3 py-2 ${lineTone(line)}`}>
                <div className="min-w-0 flex-1"><LineTitle line={line} href={line.row?.itemId ? operationsHref(line.row) : undefined} /></div>
                <span className={`shrink-0 tabular-nums ${c.planned ? "italic text-ink-3" : ""}`}>{reportMoney(c.value, scale) || "—"}</span>
              </li>
            );
          })}
        </ul>
      </section>

      {report.accounts.length > 0 && (
        <section className="rounded-xl border border-line bg-surface">
          <h2 className="border-b border-line px-4 py-2.5 text-sm font-semibold">{t("Остатки на счетах")}</h2>
          <ul className="grid gap-x-6 divide-y divide-line sm:grid-cols-2 sm:divide-y-0 lg:grid-cols-3">
            {report.accounts.map((a) => (
              <li key={a.id} className="flex items-baseline gap-3 px-4 py-2 text-sm">
                <div className="min-w-0 flex-1">
                  <div className="truncate font-medium">{a.name}</div>
                  <div className="truncate text-xs text-ink-3">{a.legalEntityName}</div>
                </div>
                <div className="shrink-0 text-right">
                  <div className="tabular-nums">{a.balance === null ? "—" : `${money(a.balance)} ${a.currency}`}</div>
                  {a.missingOpening && <div className="text-xs text-warn">{t("нет начального остатка")}</div>}
                </div>
              </li>
            ))}
          </ul>
          <p className="border-t border-line px-4 py-2 text-xs text-ink-3">
            {t("Остаток = начальный остаток + подтверждённые операции по счёту.")} <Link href="/finance-agent/dictionaries?tab=accounts" className="text-accent hover:underline">{t("Счета")}</Link>
          </p>
        </section>
      )}
      {report.accounts.length === 0 && (
        <p className="text-sm text-ink-3">
          {t("Счета не заведены — остатков нет.")} <Link href="/finance-agent/dictionaries?tab=accounts" className="text-accent hover:underline">{t("Добавить счёт")}</Link>
          {" · "}
          <span>{t(accountKindLabel.bank)}, {t(accountKindLabel.card).toLowerCase()}, {t(accountKindLabel.cash).toLowerCase()}</span>
        </p>
      )}
    </div>
  );
}

/** Названия статей и групп — из справочника, как есть; разделы, блоки и строки календаря — фиксированные тексты сервера, переводятся. */
function LineTitle({ line, href }: { line: Line; href?: string }) {
  const t = useT();
  const fromDirectory = (line.kind === "row" && line.row?.itemId !== null) || line.kind === "group";
  const title = fromDirectory ? line.title : t(line.title);
  if (!href) return <span className="block truncate" title={title}>{title}</span>;
  return (
    <Link href={href} className="block truncate hover:text-accent hover:underline" title={t("Операции по статье за период")}>
      {title}
    </Link>
  );
}

function lineTone(line: Line): string {
  switch (line.kind) {
    case "net":
      return "bg-accent-soft font-semibold";
    case "section":
      return "bg-muted-solid font-semibold";
    case "block":
      return "font-medium";
    case "group":
      return "text-ink-2";
    default:
      return line.dim ? "text-ink-3" : "";
  }
}

/** Фон закреплённой колонки — непрозрачный, иначе под ней видны прокрученные ячейки. */
function stickyTone(line: Line): string {
  const pad = line.kind === "row" ? (line.dim ? "pl-10" : "pl-7") : line.kind === "group" ? "pl-7" : line.kind === "block" ? "pl-5" : "";
  const bg = line.kind === "net" ? "bg-accent-soft" : line.kind === "section" ? "bg-muted-solid" : "bg-surface-solid";
  return `${pad} ${bg}`;
}

function endOfMonth(key: string): string {
  const [y, m] = key.split("-").map(Number);
  const last = new Date(Date.UTC(y, m, 0)).getUTCDate();
  return `${key}-${String(last).padStart(2, "0")}`;
}

/** Строки отчёта: раздел (итог), блоки (если их несколько), группы статей «Группа: подстатья» (если в группе больше одной строки), статьи; чистый поток. */
function buildLines(report: CashFlowReport, layer: Layer, showEmpty: boolean): Line[] {
  const lines: Line[] = [];
  const visible = (rows: ReportRow[]) => rows.filter((r) => showEmpty || !rowEmpty(r, layer));

  const addBlock = (section: ReportSection, block: ReportBlock, many: boolean) => {
    const rows = visible(block.rows);
    if (rows.length === 0 && !showEmpty) return;
    if (many) lines.push({ key: `b:${block.key}`, kind: "block", title: block.title, values: block });
    for (let i = 0; i < rows.length; ) {
      const group = rows[i].sub ? rows[i].group : null;
      let j = i + 1;
      while (group && j < rows.length && rows[j].group === group && rows[j].sub) j++;
      if (group && j - i > 1) {
        const members = rows.slice(i, j);
        lines.push({ key: `g:${block.key}:${group}:${i}`, kind: "group", title: group, values: sum(members, report.months.length) });
        for (const r of members) lines.push({ key: `r:${section.code}:${r.key}`, kind: "row", title: r.sub ?? r.title, values: r, row: r, dim: true });
      } else {
        for (const r of rows.slice(i, j)) lines.push({ key: `r:${section.code}:${r.key}`, kind: "row", title: r.title, values: r, row: r });
      }
      i = j;
    }
  };

  for (const section of report.sections) {
    const anyRows = section.blocks.some((b) => visible(b.rows).length > 0);
    if (!anyRows && !showEmpty) continue;
    lines.push({ key: `s:${section.code}`, kind: "section", title: section.title, values: section });
    for (const block of section.blocks) addBlock(section, block, section.blocks.length > 1);
  }

  lines.push({ key: "net", kind: "net", title: "Чистый денежный поток (без перемещений)", values: { actual: report.netActual, committed: report.netCommitted, forecast: report.netForecast } });
  return lines;
}

function sum(rows: Values[], months: number): Values {
  const add = (pick: (r: Values) => number[]) => Array.from({ length: months }, (_, i) => rows.reduce((s, r) => s + (pick(r)[i] ?? 0), 0));
  return { actual: add((r) => r.actual), committed: add((r) => r.committed), forecast: add((r) => r.forecast) };
}
