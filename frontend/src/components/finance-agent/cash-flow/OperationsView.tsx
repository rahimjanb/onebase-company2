"use client";

import { useState } from "react";
import { Check, Download, FileUp, History, ListFilter, Loader2, Plus, Search, Wand2, X } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { tashkentTime } from "@/lib/finance-agent";
import {
  can,
  day,
  directionLabel,
  importFileUrl,
  money,
  signed,
  statusLabel,
  statusTone,
  type CashFlowOptions,
  type ImportView,
  type OperationFilter,
  type OperationPage,
  type OperationSearch,
  type OperationView,
} from "@/lib/cash-flow";
import { cashFlowApi } from "@/lib/cash-flow-api";
import { ImportWizard } from "./ImportWizard";
import { OperationForm } from "./OperationForm";
import { OperationSheet } from "./OperationSheet";
import { Badge, EntitySelect, ErrorText, errorText, ItemSelect, Pills, Stat } from "./parts";

const pageSize = 50;

type Status = "" | "pending" | "confirmed" | "rejected" | "all";

/**
 * Лента операций ДДС: поиск и фильтры (юрлицо, счёт, период, направление, статья), статусы, «без статьи», «есть предложение», «не сверены»,
 * «нет курса»; итоги в сумах — по подтверждённым. Новая операция, загрузка выписки, применение правил, список загрузок.
 */
export function OperationsView({ options, initial, search: start }: { options: CashFlowOptions; initial: OperationPage; search: OperationSearch }) {
  const t = useT();
  const [page, setPage] = useState(initial);
  const [q, setQ] = useState<OperationSearch>(start);
  const [text, setText] = useState(start.search ?? "");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [open, setOpen] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const [importing, setImporting] = useState(false);
  const [imports, setImports] = useState<ImportView[] | null>(null);
  const [showFilters, setShowFilters] = useState(!!(start.accountId || start.itemId || start.direction || start.from || start.to));

  const canSubmit = options.legalEntities.some((e) => e.level !== "view");

  async function load(next: Partial<OperationSearch> = {}, more = false) {
    const s: OperationSearch = { ...q, ...next };
    setQ(s);
    setBusy(true);
    setError(null);
    try {
      const clean = Object.fromEntries(Object.entries(s).filter(([, v]) => v !== undefined && v !== "" && v !== null)) as OperationSearch;
      const result = await cashFlowApi.operations({ ...clean, skip: more ? page.items.length : 0, take: pageSize });
      setPage(more ? { ...result, items: [...page.items, ...result.items] } : result);
      const params = new URLSearchParams(Object.entries(clean).filter(([k]) => k !== "skip" && k !== "take").map(([k, v]) => [k, String(v)]));
      window.history.replaceState(null, "", params.size ? `?${params}` : window.location.pathname);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  const refresh = () => load({}, false);

  async function applyRules() {
    setBusy(true);
    setError(null);
    try {
      const r = await cashFlowApi.applyRules(q.legalEntityId || undefined);
      setNotice(t("Проверено операций: {checked}, разнесено: {classified}, с предложением статьи: {suggested}.", { checked: r.checked, classified: r.classified, suggested: r.suggested }));
      await load();
    } catch (err) {
      setError(errorText(err));
      setBusy(false);
    }
  }

  async function showImports() {
    setError(null);
    try {
      setImports(await cashFlowApi.imports(q.legalEntityId || undefined));
    } catch (err) {
      setError(errorText(err));
    }
  }

  const accounts = options.accounts.filter((a) => !q.legalEntityId || a.legalEntityId === q.legalEntityId);
  const totals = page.totals;

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
      <div className="grid grid-cols-2 gap-2 sm:gap-3 lg:grid-cols-4">
        <Stat label={t("Поступления (подтверждённые), сум")} value={money(totals.inUzs, 0)} tone="text-ok" />
        <Stat label={t("Списания (подтверждённые), сум")} value={money(totals.outUzs, 0)} />
        <Stat label={t("Ждут подтверждения")} value={String(totals.pending)} tone={totals.pending > 0 ? "text-warn" : ""} />
        <Stat label={t("Без статьи")} value={String(totals.unclassified)} tone={totals.unclassified > 0 ? "text-bad" : ""} hint={totals.suggested > 0 ? t("с предложением: {n}", { n: totals.suggested }) : undefined} />
      </div>

      <section className="rounded-xl border border-line bg-surface">
        <div className="flex flex-wrap items-center gap-2 border-b border-line p-3">
          <form className="relative w-full sm:w-auto sm:min-w-[220px] sm:flex-1" onSubmit={(e) => { e.preventDefault(); void load({ search: text.trim() || undefined }); }}>
            <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" />
            <input className={`${field} pl-9`} value={text} onChange={(e) => setText(e.target.value)} placeholder={t("Контрагент, ИНН, назначение, номер")} />
          </form>
          <div className="w-full sm:w-56">
            <EntitySelect options={options} value={q.legalEntityId ?? ""} all={t("Все мои юрлица")} onChange={(v) => load({ legalEntityId: v || undefined, accountId: undefined })} />
          </div>
          <button type="button" className={button} onClick={() => setShowFilters((v) => !v)}><ListFilter className="size-4" />{t("Фильтры")}</button>
          <div className="flex flex-wrap gap-2 sm:ml-auto">
            {canSubmit && <button type="button" className={primary} onClick={() => setImporting(true)}><FileUp className="size-4" />{t("Загрузить выписку")}</button>}
            {canSubmit && <button type="button" className={button} onClick={() => setCreating(true)}><Plus className="size-4" />{t("Операция")}</button>}
            {canSubmit && <button type="button" className={button} onClick={applyRules} disabled={busy} title={t("Разнести операции без статьи по правилам и истории")}><Wand2 className="size-4" />{t("Применить правила")}</button>}
            <button type="button" className={button} onClick={showImports}><History className="size-4" />{t("Загрузки")}</button>
          </div>
        </div>
        {showFilters && (
          <div className="grid gap-2 border-b border-line p-3 sm:grid-cols-2 lg:grid-cols-5">
            <select className={field} value={q.accountId ?? ""} onChange={(e) => load({ accountId: e.target.value || undefined })} aria-label={t("Счёт")}>
              <option value="">{t("Все счета")}</option>
              {accounts.map((a) => (
                <option key={a.id} value={a.id}>{a.name} · {a.currency}</option>
              ))}
            </select>
            <select className={field} value={q.direction ?? ""} onChange={(e) => load({ direction: e.target.value || undefined })} aria-label={t("Направление")}>
              <option value="">{t("Поступления и списания")}</option>
              <option value="in">{t(directionLabel.in)}</option>
              <option value="out">{t(directionLabel.out)}</option>
            </select>
            <ItemSelect items={options.items} legalEntityId={q.legalEntityId ?? null} direction={null} value={q.itemId ?? ""} onChange={(v) => load({ itemId: v || undefined })} empty={t("Все статьи")} />
            <input type="date" className={field} value={q.from ?? ""} onChange={(e) => load({ from: e.target.value || undefined })} aria-label={t("С даты")} />
            <input type="date" className={field} value={q.to ?? ""} onChange={(e) => load({ to: e.target.value || undefined })} aria-label={t("По дату")} />
          </div>
        )}
        <div className="grid gap-2 border-b border-line px-3 py-2">
          <Pills<Status> value={(q.status ?? "") as Status} onChange={(v) => load({ status: v || undefined })} items={[
            { key: "", label: t("Действующие") },
            { key: "pending", label: t("Ждут подтверждения"), count: totals.pending },
            { key: "confirmed", label: t("Подтверждённые") },
            { key: "rejected", label: t("Отклонённые") },
          ]} />
          <Pills<OperationFilter> value={q.filter ?? ""} onChange={(v) => load({ filter: v || undefined })} items={[
            { key: "", label: t("Все") },
            { key: "unclassified", label: t("Без статьи"), count: totals.unclassified },
            { key: "suggested", label: t("Есть предложение"), count: totals.suggested },
            { key: "unmatched", label: t("Не сверены с обязательствами") },
            { key: "missing_rate", label: t("Нет курса"), count: totals.missingRate },
          ]} />
          {q.importId && (
            <div className="flex items-center gap-2 text-sm">
              <Badge tone="bg-accent/10 text-accent">{t("Только из одной загрузки")}</Badge>
              <button type="button" className="text-ink-3 hover:text-ink" onClick={() => load({ importId: undefined })} aria-label={t("Сбросить")}><X className="size-4" /></button>
            </div>
          )}
        </div>
        {(error || notice) && (
          <div className="px-4 pt-3">
            <ErrorText error={error} />
            {notice && <p className="text-sm text-ok">{notice}</p>}
          </div>
        )}
        {busy && page.items.length === 0 ? (
          <div className="grid place-items-center p-8"><Loader2 className="size-5 animate-spin text-ink-3" /></div>
        ) : page.items.length === 0 ? (
          <p className="p-6 text-center text-sm text-ink-3">{t("Операций нет. Загрузите выписку или добавьте операцию вручную.")}</p>
        ) : (
          <>
            <ul className="divide-y divide-line md:hidden">
              {page.items.map((o) => (
                <li key={o.id}>
                  <button type="button" onClick={() => setOpen(o.id)} className="flex w-full gap-3 px-4 py-3 text-left text-sm hover:bg-muted">
                    <div className="min-w-0 flex-1">
                      <div className="truncate font-medium">{o.counterparty ?? o.purpose ?? "—"}</div>
                      <div className="truncate text-xs text-ink-3">{day(o.date)} · {o.legalEntityName}{o.accountName ? ` · ${o.accountName}` : ""}</div>
                      <div className="mt-1 flex flex-wrap items-center gap-1.5"><ItemCell op={o} /><Badge tone={statusTone[o.status]}>{t(statusLabel[o.status])}</Badge></div>
                    </div>
                    <Amount op={o} />
                  </button>
                </li>
              ))}
            </ul>
            <div className="hidden overflow-x-auto md:block">
              <table className="w-full min-w-[900px] text-sm">
                <thead>
                  <tr className="border-b border-line text-left text-xs text-ink-3">
                    <th className="px-4 py-2 font-medium">{t("Дата")}</th>
                    <th className="px-2 py-2 font-medium">{t("Юрлицо, счёт")}</th>
                    <th className="px-2 py-2 font-medium">{t("Контрагент / назначение")}</th>
                    <th className="px-2 py-2 font-medium">{t("Статья")}</th>
                    <th className="px-2 py-2 text-right font-medium">{t("Сумма")}</th>
                    <th className="px-4 py-2 font-medium">{t("Статус")}</th>
                  </tr>
                </thead>
                <tbody>
                  {page.items.map((o) => (
                    <tr key={o.id} onClick={() => setOpen(o.id)} className="cursor-pointer border-b border-line align-top last:border-0 hover:bg-muted">
                      <td className="whitespace-nowrap px-4 py-2.5">{day(o.date)}</td>
                      <td className="max-w-[200px] px-2 py-2.5">
                        <div className="truncate">{o.legalEntityName}</div>
                        <div className="truncate text-xs text-ink-3">{o.accountName ?? "—"}</div>
                      </td>
                      <td className="max-w-[340px] px-2 py-2.5">
                        <div className="truncate font-medium">{o.counterparty ?? "—"}</div>
                        {o.purpose && <div className="truncate text-xs text-ink-3" title={o.purpose}>{o.purpose}</div>}
                      </td>
                      <td className="max-w-[240px] px-2 py-2.5"><ItemCell op={o} /></td>
                      <td className="whitespace-nowrap px-2 py-2.5 text-right"><Amount op={o} /></td>
                      <td className="px-4 py-2.5">
                        <Badge tone={statusTone[o.status]}>{t(statusLabel[o.status])}</Badge>
                        {o.matchedAmount > 0 && <div className="mt-0.5 text-xs text-ok">{o.matchedAmount >= o.amount ? t("сверена") : t("сверена частично")}</div>}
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

      {open && <OperationSheet id={open} options={options} onClose={() => setOpen(null)} onChanged={refresh} onOpen={setOpen} />}
      {creating && (
        <OperationForm options={options} defaultEntity={q.legalEntityId} onClose={() => setCreating(false)}
          onSaved={(id) => { setCreating(false); void refresh(); setOpen(id); }} />
      )}
      {importing && (
        <ImportWizard options={options} defaultEntity={q.legalEntityId} onClose={() => setImporting(false)}
          onDone={(r) => { setImporting(false); setNotice(null); void load({ importId: r.importId, status: "all", filter: undefined, search: undefined }); setText(""); }} />
      )}
      {imports && (
        <Imports items={imports} options={options} onClose={() => setImports(null)} onShow={(id) => { setImports(null); setText(""); void load({ importId: id, status: "all", filter: undefined, search: undefined }); }}
          onChanged={() => { void showImports(); void refresh(); }} />
      )}
    </div>
  );
}

function Amount({ op }: { op: OperationView }) {
  return (
    <div className="shrink-0 text-right">
      <div className={`font-medium tabular-nums ${op.direction === "in" ? "text-ok" : ""}`}>{signed(op.amount, op.direction)} {op.currency}</div>
      {op.currency !== "UZS" && <div className="text-xs tabular-nums text-ink-3">{op.amountUzs === null ? "—" : `${money(op.amountUzs, 0)} UZS`}</div>}
    </div>
  );
}

function ItemCell({ op }: { op: OperationView }) {
  const t = useT();
  if (op.itemName) return <span className="block truncate" title={op.itemName}>{op.itemName}</span>;
  if (op.suggestedItemName)
    return (
      <span className="block truncate text-accent" title={t("Предложение — примите или выберите статью в карточке")}>
        → {op.suggestedItemName}{op.confidence !== null ? ` · ${op.confidence}%` : ""}
      </span>
    );
  return <span className="text-bad">{t("Без статьи")}</span>;
}

/** Загрузки файлов: кто, когда, сколько строк; оригинал — скачать; ждущие подтверждения — подтвердить все разом (право подтверждения). */
function Imports({ items, options, onClose, onShow, onChanged }: { items: ImportView[]; options: CashFlowOptions; onClose: () => void; onShow: (id: string) => void; onChanged: () => void }) {
  const t = useT();
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function confirmAll(item: ImportView) {
    if (!window.confirm(t("Подтвердить все {n} операций загрузки «{file}»? Они попадут в факт ДДС.", { n: item.pending, file: item.fileName }))) return;
    setBusy(item.id);
    setError(null);
    try {
      await cashFlowApi.confirmImport(item.id);
      onChanged();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  return (
    <Sheet open onClose={onClose} size="xl" title={t("Загрузки файлов")} subtitle={t("Последние загрузки выписок и реестров")}>
      <ErrorText error={error} />
      {items.length === 0 ? (
        <p className="p-6 text-center text-sm text-ink-3">{t("Загрузок пока не было.")}</p>
      ) : (
        <ul className="divide-y divide-line">
          {items.map((i) => (
            <li key={i.id} className="flex flex-wrap items-center gap-x-4 gap-y-2 py-3 text-sm">
              <div className="min-w-0 flex-1">
                <div className="truncate font-medium" title={i.fileName}>{i.fileName}</div>
                <div className="truncate text-xs text-ink-3">{i.legalEntityName} · {i.createdByName ?? "—"} · {tashkentTime(i.createdAt)}</div>
                <div className="text-xs text-ink-2">
                  {t("строк {total}: добавлено {created}, пропущено {skipped}, с ошибками {failed}", { total: i.rowsTotal, created: i.rowsCreated, skipped: i.rowsSkipped, failed: i.rowsFailed })}
                  {i.pending > 0 && <span className="text-warn"> · {t("ждут подтверждения: {n}", { n: i.pending })}</span>}
                </div>
              </div>
              <div className="flex flex-wrap gap-2">
                <button type="button" className={button} onClick={() => onShow(i.id)}>{t("Операции")}</button>
                {i.pending > 0 && options.canApprove && can(options.legalEntities, i.legalEntityId, "approve") && (
                  <button type="button" className={primary} disabled={busy === i.id} onClick={() => confirmAll(i)}><Check className="size-4" />{t("Подтвердить все")}</button>
                )}
                {i.hasFile && (
                  <a href={importFileUrl(i.id)} className={button} download title={t("Скачать оригинал")}><Download className="size-4" /></a>
                )}
              </div>
            </li>
          ))}
        </ul>
      )}
    </Sheet>
  );
}
