"use client";

import { useState } from "react";
import { History, Lightbulb, Pencil, Plus } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import { tashkentTime } from "@/lib/finance-agent";
import {
  directionLabel,
  ruleActionLabel,
  type CashFlowOptions,
  type Direction,
  type RuleCandidate,
  type RuleChange,
  type RuleInput,
  type RuleView,
} from "@/lib/cash-flow";
import { cashFlowApi } from "@/lib/cash-flow-api";
import { Badge, EntitySelect, ErrorText, errorText, ItemSelect, Labeled, ProjectSelect } from "./parts";

type Draft = Partial<RuleInput> & { id?: string };

/**
 * Правила разнесения: условия (юрлицо, направление, счёт, ИНН, контрагент, слова назначения) → статья и проект; приоритет решает при
 * нескольких подходящих. Правило с теми же условиями и другой статьёй сервер не сохранит (конфликт). Кандидаты — контрагенты, которых
 * не меньше трёх раз разнесли вручную одинаково: из них правило создаётся одним нажатием (с проверкой человеком).
 */
export function RulesEditor({ options, initial }: { options: CashFlowOptions; initial: RuleView[] }) {
  const t = useT();
  const [rules, setRules] = useState(initial);
  const [editing, setEditing] = useState<Draft | null>(null);
  const [history, setHistory] = useState<{ rule: RuleView; changes: RuleChange[] } | null>(null);
  const [candidates, setCandidates] = useState<RuleCandidate[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function reload() {
    setRules(await cashFlowApi.rules());
  }

  async function toggle(rule: RuleView) {
    setBusy(true);
    setError(null);
    try {
      await cashFlowApi.setRuleEnabled(rule.id, !rule.enabled, rule.version);
      await reload();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function showHistory(rule: RuleView) {
    setError(null);
    try {
      setHistory({ rule, changes: await cashFlowApi.ruleHistory(rule.id) });
    } catch (err) {
      setError(errorText(err));
    }
  }

  async function showCandidates() {
    setError(null);
    try {
      setCandidates(await cashFlowApi.ruleCandidates());
    } catch (err) {
      setError(errorText(err));
    }
  }

  return (
    <section className="rounded-xl border border-line bg-surface">
      <div className="flex flex-wrap items-center gap-2 border-b border-line p-3">
        <p className="min-w-0 flex-1 text-sm text-ink-3">{t("Правило разносит операцию само, только если условия совпали однозначно; остальное — предложением, которое принимает человек.")}</p>
        {options.canPlan && (
          <>
            <button type="button" className={button} onClick={showCandidates}><Lightbulb className="size-4" />{t("Подсказать правила")}</button>
            <button type="button" className={primary} onClick={() => setEditing({ priority: 0, enabled: true })}><Plus className="size-4" />{t("Правило")}</button>
          </>
        )}
      </div>
      <ErrorText error={error} />
      {rules.length === 0 ? (
        <p className="p-6 text-center text-sm text-ink-3">{t("Правил пока нет. Их создают здесь или галочкой «Запомнить правило» при разнесении операции.")}</p>
      ) : (
        <ul className="divide-y divide-line">
          {rules.map((r) => (
            <li key={r.id} className="flex flex-wrap items-start gap-x-4 gap-y-2 px-4 py-3 text-sm">
              <div className="min-w-0 flex-1">
                <div className="flex flex-wrap items-baseline gap-x-2">
                  <span className="font-medium">{r.itemName}</span>
                  {r.projectName && <span className="text-ink-3">· {r.projectName}</span>}
                  {!r.enabled && <Badge tone="bg-muted text-ink-3">{t("выключено")}</Badge>}
                  {r.priority !== 0 && <span className="text-xs text-ink-3">{t("приоритет {n}", { n: r.priority })}</span>}
                </div>
                <div className="break-words text-ink-2">{r.description}</div>
                <div className="text-xs text-ink-3">
                  {r.legalEntityName ?? t("все юрлица")} · {t("применено: {n}", { n: r.applied })}{r.note ? ` · ${r.note}` : ""}
                </div>
              </div>
              <div className="flex gap-2">
                <button type="button" className={button} onClick={() => showHistory(r)} title={t("История")}><History className="size-4" /></button>
                {options.canPlan && (
                  <>
                    <button type="button" className={button} onClick={() => setEditing({ ...r, id: r.id })} title={t("Изменить")}><Pencil className="size-4" /></button>
                    <button type="button" className={button} disabled={busy} onClick={() => toggle(r)}>{r.enabled ? t("Выключить") : t("Включить")}</button>
                  </>
                )}
              </div>
            </li>
          ))}
        </ul>
      )}

      {editing && <RuleForm options={options} draft={editing} onClose={() => setEditing(null)} onSaved={async () => { setEditing(null); await reload(); }} />}
      {history && (
        <Sheet open onClose={() => setHistory(null)} title={t("История правила")} subtitle={history.rule.itemName}>
          <ol className="grid gap-3 pb-2 text-sm">
            {history.changes.map((c, i) => (
              <li key={i}>
                <div><span className="text-xs text-ink-3">{tashkentTime(c.at)}</span> · {c.userName ?? "—"} · <span className="font-medium">{t(ruleActionLabel[c.action] ?? c.action)}</span></div>
                <pre className="mt-1 overflow-x-auto whitespace-pre-wrap break-words rounded-lg bg-muted p-2 text-xs text-ink-2">{pretty(c.snapshot)}</pre>
              </li>
            ))}
          </ol>
        </Sheet>
      )}
      {candidates && (
        <Sheet open onClose={() => setCandidates(null)} size="xl" title={t("Подсказки правил")} subtitle={t("Контрагенты, которых не меньше трёх раз разнесли вручную")}>
          {candidates.length === 0 ? (
            <p className="p-6 text-center text-sm text-ink-3">{t("Подсказок нет: нужно хотя бы три подтверждённые операции одного контрагента, разнесённые человеком.")}</p>
          ) : (
            <ul className="divide-y divide-line pb-2">
              {candidates.map((c, i) => (
                <li key={i} className="flex flex-wrap items-center gap-x-4 gap-y-2 py-3 text-sm">
                  <div className="min-w-0 flex-1">
                    <div className="font-medium">{c.counterparty}{c.counterpartyInn ? ` · ${t("ИНН")} ${c.counterpartyInn}` : ""}</div>
                    <div className="text-xs text-ink-3">{c.legalEntityName} · {t(directionLabel[c.direction])} · {t("операций: {n}", { n: c.operations })}</div>
                    <div className="text-ink-2">{c.ambiguous ? t("Разные статьи: {list}", { list: c.items.join(", ") }) : `→ ${c.itemName}`}</div>
                  </div>
                  {c.ruleExists ? (
                    <Badge tone="bg-muted text-ink-3">{t("правило есть")}</Badge>
                  ) : (
                    <button type="button" className={button} onClick={() => { setCandidates(null); setEditing({ legalEntityId: c.legalEntityId, direction: c.direction, counterparty: c.counterpartyInn ? null : c.counterparty, counterpartyInn: c.counterpartyInn, itemId: c.ambiguous ? undefined : (c.itemId ?? undefined), priority: 0, enabled: true }); }}>
                      {t("Создать правило")}
                    </button>
                  )}
                </li>
              ))}
            </ul>
          )}
        </Sheet>
      )}
    </section>
  );
}

function pretty(snapshot: string): string {
  try {
    return JSON.stringify(JSON.parse(snapshot), null, 2);
  } catch {
    return snapshot;
  }
}

function RuleForm({ options, draft, onClose, onSaved }: { options: CashFlowOptions; draft: Draft; onClose: () => void; onSaved: () => void }) {
  const t = useT();
  const [entity, setEntity] = useState(draft.legalEntityId ?? "");
  const [direction, setDirection] = useState<Direction | "">(draft.direction ?? "");
  const [account, setAccount] = useState(draft.accountId ?? "");
  const [inn, setInn] = useState(draft.counterpartyInn ?? "");
  const [counterparty, setCounterparty] = useState(draft.counterparty ?? "");
  const [words, setWords] = useState(draft.purposeWords ?? "");
  const [item, setItem] = useState(draft.itemId ?? "");
  const [project, setProject] = useState(draft.projectId ?? "");
  const [priority, setPriority] = useState(String(draft.priority ?? 0));
  const [enabled, setEnabled] = useState(draft.enabled ?? true);
  const [note, setNote] = useState(draft.note ?? "");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const accounts = options.accounts.filter((a) => !entity || a.legalEntityId === entity);

  async function save() {
    if (!item) return setError(t("Выберите статью."));
    const p = Number(priority);
    if (!Number.isInteger(p)) return setError(t("Приоритет — целое число."));
    const input: RuleInput = {
      itemId: item,
      legalEntityId: entity || null,
      direction: direction || null,
      accountId: account || null,
      counterpartyInn: inn.trim() || null,
      counterparty: counterparty.trim() || null,
      purposeWords: words.trim() || null,
      projectId: project || null,
      priority: p,
      enabled,
      note: note.trim() || null,
      version: draft.id ? (draft.version ?? null) : null,
    };
    setBusy(true);
    setError(null);
    try {
      if (draft.id) await cashFlowApi.updateRule(draft.id, input);
      else await cashFlowApi.createRule(input);
      onSaved();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Sheet open onClose={onClose} size="xl" title={draft.id ? t("Изменить правило") : t("Новое правило")} subtitle={t("Нужно хотя бы одно условие: ИНН, контрагент, слова назначения или счёт")}
      footer={
        <div className="flex flex-wrap items-center justify-end gap-2">
          <ErrorText error={error} />
          <button type="button" className={button} onClick={onClose}>{t("Отмена")}</button>
          <button type="button" className={primary} onClick={save} disabled={busy}>{t("Сохранить")}</button>
        </div>
      }>
      <div className="grid gap-3 pb-2 sm:grid-cols-2">
        <Labeled label={t("Юрлицо")}>
          <EntitySelect options={options} value={entity} all={t("Все юрлица")} onChange={(v) => { setEntity(v); setAccount(""); }} />
        </Labeled>
        <Labeled label={t("Направление")}>
          <select className={field} value={direction} onChange={(e) => { setDirection(e.target.value as Direction | ""); setItem(""); }}>
            <option value="">{t("Любое")}</option>
            <option value="in">{t(directionLabel.in)}</option>
            <option value="out">{t(directionLabel.out)}</option>
          </select>
        </Labeled>
        <Labeled label={t("ИНН контрагента")} hint={t("Самое надёжное условие.")}>
          <input className={field} inputMode="numeric" value={inn} onChange={(e) => setInn(e.target.value)} maxLength={20} />
        </Labeled>
        <Labeled label={t("Контрагент")} hint={t("Название без учёта кавычек, регистра и формы (ООО, МЧЖ).")}>
          <input className={field} value={counterparty} onChange={(e) => setCounterparty(e.target.value)} maxLength={300} />
        </Labeled>
        <Labeled label={t("Слова назначения")} hint={t("Через пробел или запятую; в назначении должны встретиться все слова.")}>
          <input className={field} value={words} onChange={(e) => setWords(e.target.value)} maxLength={300} />
        </Labeled>
        <Labeled label={t("Счёт")}>
          <select className={field} value={account} onChange={(e) => setAccount(e.target.value)}>
            <option value="">{t("Любой")}</option>
            {accounts.map((a) => (
              <option key={a.id} value={a.id}>{a.name} · {a.currency}</option>
            ))}
          </select>
        </Labeled>
        <Labeled label={t("Статья ДДС")}>
          <ItemSelect items={options.items} legalEntityId={entity || null} direction={direction || null} value={item} onChange={setItem} empty={t("Выберите статью…")} />
        </Labeled>
        <Labeled label={t("Проект")}>
          <ProjectSelect options={options} value={project} onChange={setProject} />
        </Labeled>
        <Labeled label={t("Приоритет")} hint={t("От −1000 до 1000: больше — важнее, если подошло несколько правил.")}>
          <input className={field} inputMode="numeric" value={priority} onChange={(e) => setPriority(e.target.value)} />
        </Labeled>
        <Labeled label={t("Комментарий")}>
          <input className={field} value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} />
        </Labeled>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" className="size-4" checked={enabled} onChange={(e) => setEnabled(e.target.checked)} />
          {t("Правило включено")}
        </label>
      </div>
    </Sheet>
  );
}
