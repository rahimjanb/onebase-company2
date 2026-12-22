"use client";

import { useState } from "react";
import { FileUp, Pencil, Plus, Trash2 } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import {
  accountKindLabel,
  currencies,
  day,
  kindLabel,
  money,
  parseNumber,
  sectionLabel,
  type AccountInput,
  type AccountKind,
  type AccountView,
  type CashFlowOptions,
  type ItemInput,
  type ItemKind,
  type ItemsImportResult,
  type ItemView,
  type RuleView,
  type Section,
  type Thresholds,
} from "@/lib/cash-flow";
import { cashFlowApi } from "@/lib/cash-flow-api";
import { Badge, EntitySelect, ErrorText, errorText, Labeled, Pills } from "./parts";
import { RulesEditor } from "./RulesEditor";

export type DictionaryTab = "items" | "rules" | "accounts" | "settings";

/** Справочники ДДС: статьи (по разделам), правила разнесения, счета и кассы с остатками, пороги уверенности. Меняет сотрудник с правом «Финансы: план». */
export function DictionariesView({ options, items, rules, accounts, tab: start }: { options: CashFlowOptions; items: ItemView[]; rules: RuleView[]; accounts: AccountView[]; tab: DictionaryTab }) {
  const t = useT();
  const [tab, setTab] = useState<DictionaryTab>(start);
  const change = (next: DictionaryTab) => {
    setTab(next);
    window.history.replaceState(null, "", next === "items" ? window.location.pathname : `?tab=${next}`);
  };
  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-4">
      <Pills<DictionaryTab> value={tab} onChange={change} items={[
        { key: "items", label: t("Статьи ДДС"), count: items.length },
        { key: "rules", label: t("Правила разнесения"), count: rules.length },
        { key: "accounts", label: t("Счета и кассы"), count: accounts.length },
        { key: "settings", label: t("Пороги") },
      ]} />
      {!options.canPlan && <p className="text-sm text-ink-3">{t("Справочники меняет сотрудник с правом «Финансы: план». Вам — только просмотр.")}</p>}
      {tab === "items" && <ItemsEditor options={options} initial={items} />}
      {tab === "rules" && <RulesEditor options={options} initial={rules} />}
      {tab === "accounts" && <AccountsEditor options={options} initial={accounts} />}
      {tab === "settings" && <SettingsEditor options={options} />}
    </div>
  );
}

// ---------- Статьи ----------

function ItemsEditor({ options, initial }: { options: CashFlowOptions; initial: ItemView[] }) {
  const t = useT();
  const [items, setItems] = useState(initial);
  const [editing, setEditing] = useState<ItemView | "new" | null>(null);
  const [importing, setImporting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const reload = async () => setItems(await cashFlowApi.items());

  async function remove(item: ItemView) {
    if (!window.confirm(t("Удалить статью «{name}»?", { name: item.name }))) return;
    setError(null);
    try {
      await cashFlowApi.deleteItem(item.id);
      await reload();
    } catch (err) {
      setError(errorText(err));
    }
  }

  return (
    <section className="rounded-xl border border-line bg-surface">
      <div className="flex flex-wrap items-center gap-2 border-b border-line p-3">
        <p className="min-w-0 flex-1 text-sm text-ink-3">{t("Статьи как в своде финансового отдела. «Группа: подстатья» — подстатьи собираются под группой в отчёте. Перемещения между своими счетами в чистый поток не входят.")}</p>
        {options.canPlan && (
          <>
            <button type="button" className={button} onClick={() => setImporting(true)}><FileUp className="size-4" />{t("Из файла")}</button>
            <button type="button" className={primary} onClick={() => setEditing("new")}><Plus className="size-4" />{t("Статья")}</button>
          </>
        )}
      </div>
      <ErrorText error={error} />
      {items.length === 0 ? (
        <p className="p-6 text-center text-sm text-ink-3">{t("Статей пока нет. Загрузите справочник из файла (лист со статьями и разделами) или добавьте вручную.")}</p>
      ) : (
        (Object.keys(sectionLabel) as Section[]).map((s) => {
          const list = items.filter((i) => i.section === s);
          if (list.length === 0) return null;
          return (
            <div key={s} className="border-b border-line last:border-0">
              <h3 className="bg-muted-solid px-4 py-2 text-sm font-semibold">{t(sectionLabel[s])}</h3>
              <ul className="divide-y divide-line">
                {list.map((i) => (
                  <li key={i.id} className="flex flex-wrap items-center gap-x-4 gap-y-1 px-4 py-2 text-sm">
                    <div className="min-w-0 flex-1">
                      <div className="flex flex-wrap items-baseline gap-x-2">
                        <span className={i.active ? "font-medium" : "text-ink-3 line-through"}>{i.name}</span>
                        <Badge tone={i.kind === "inflow" ? "bg-ok-soft text-ok" : i.kind === "transfer" ? "bg-muted text-ink-2" : "bg-bad-soft text-bad"}>{t(kindLabel[i.kind])}</Badge>
                        {i.legalEntityName && <span className="text-xs text-ink-3">{i.legalEntityName}</span>}
                      </div>
                      {i.hint && <div className="truncate text-xs text-ink-3">{i.hint}</div>}
                    </div>
                    <span className="text-xs text-ink-3">{t("операций: {n}, правил: {r}", { n: i.operations, r: i.rules })}</span>
                    {options.canPlan && (
                      <div className="flex gap-1">
                        <button type="button" className="rounded-md p-2 text-ink-3 hover:bg-muted hover:text-ink" onClick={() => setEditing(i)} title={t("Изменить")}><Pencil className="size-4" /></button>
                        {i.operations === 0 && i.rules === 0 && (
                          <button type="button" className="rounded-md p-2 text-ink-3 hover:bg-bad-soft hover:text-bad" onClick={() => remove(i)} title={t("Удалить")}><Trash2 className="size-4" /></button>
                        )}
                      </div>
                    )}
                  </li>
                ))}
              </ul>
            </div>
          );
        })
      )}
      {editing && <ItemForm options={options} item={editing === "new" ? null : editing} onClose={() => setEditing(null)} onSaved={async () => { setEditing(null); await reload(); }} />}
      {importing && <ItemsImport options={options} onClose={() => setImporting(false)} onDone={reload} />}
    </section>
  );
}

function ItemForm({ options, item, onClose, onSaved }: { options: CashFlowOptions; item: ItemView | null; onClose: () => void; onSaved: () => void }) {
  const t = useT();
  const [name, setName] = useState(item?.name ?? "");
  const [section, setSection] = useState<Section>(item?.section ?? "operating");
  const [kind, setKind] = useState<ItemKind>(item?.kind ?? "outflow");
  const [hint, setHint] = useState(item?.hint ?? "");
  const [entity, setEntity] = useState(item?.legalEntityId ?? "");
  const [oneC, setOneC] = useState(item?.oneCItemId ?? "");
  const [active, setActive] = useState(item?.active ?? true);
  const [sortOrder, setSortOrder] = useState(String(item?.sortOrder ?? 0));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const used = (item?.operations ?? 0) > 0;

  async function save() {
    const input: ItemInput = {
      name: name.trim(),
      section: kind === "transfer" ? "technical" : section,
      kind,
      hint: hint.trim() || null,
      legalEntityId: entity || null,
      oneCItemId: oneC.trim() || null,
      active,
      sortOrder: Number.parseInt(sortOrder, 10) || 0,
    };
    setBusy(true);
    setError(null);
    try {
      if (item) await cashFlowApi.updateItem(item.id, input);
      else await cashFlowApi.createItem(input);
      onSaved();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Sheet open onClose={onClose} title={item ? t("Изменить статью") : t("Новая статья")} subtitle={used ? t("По статье есть операции: вид и юрлицо не меняются") : undefined}
      footer={
        <div className="flex flex-wrap items-center justify-end gap-2">
          <ErrorText error={error} />
          <button type="button" className={button} onClick={onClose}>{t("Отмена")}</button>
          <button type="button" className={primary} onClick={save} disabled={busy}>{t("Сохранить")}</button>
        </div>
      }>
      <div className="grid gap-3 pb-2">
        <Labeled label={t("Название")} hint={t("«Группа: подстатья», например «От покупателей: запчасти».")}>
          <input className={field} value={name} onChange={(e) => setName(e.target.value)} maxLength={200} autoFocus />
        </Labeled>
        <Labeled label={t("Вид")}>
          <select className={field} value={kind} disabled={used} onChange={(e) => setKind(e.target.value as ItemKind)}>
            {(Object.keys(kindLabel) as ItemKind[]).map((k) => (
              <option key={k} value={k}>{t(kindLabel[k])}</option>
            ))}
          </select>
        </Labeled>
        <Labeled label={t("Раздел")}>
          <select className={field} value={kind === "transfer" ? "technical" : section} disabled={kind === "transfer"} onChange={(e) => setSection(e.target.value as Section)}>
            {(Object.keys(sectionLabel) as Section[]).filter((s) => kind === "transfer" || s !== "technical").map((s) => (
              <option key={s} value={s}>{t(sectionLabel[s])}</option>
            ))}
          </select>
        </Labeled>
        <Labeled label={t("Юрлицо")} hint={t("Пусто — статья общая для всех юрлиц.")}>
          <EntitySelect options={options} value={entity} all={t("Все юрлица")} disabled={used} onChange={setEntity} />
        </Labeled>
        <Labeled label={t("Подсказка")} hint={t("Что относить к статье — видно при разнесении.")}>
          <input className={field} value={hint} onChange={(e) => setHint(e.target.value)} maxLength={500} />
        </Labeled>
        <div className="grid grid-cols-2 gap-3">
          <Labeled label={t("Код статьи в 1С")}>
            <input className={field} value={oneC} onChange={(e) => setOneC(e.target.value)} maxLength={100} />
          </Labeled>
          <Labeled label={t("Порядок")}>
            <input className={field} inputMode="numeric" value={sortOrder} onChange={(e) => setSortOrder(e.target.value)} />
          </Labeled>
        </div>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" className="size-4" checked={active} onChange={(e) => setActive(e.target.checked)} />
          {t("Статья действует")}
        </label>
      </div>
    </Sheet>
  );
}

function ItemsImport({ options, onClose, onDone }: { options: CashFlowOptions; onClose: () => void; onDone: () => Promise<void> }) {
  const t = useT();
  const [file, setFile] = useState<File | null>(null);
  const [entity, setEntity] = useState("");
  const [result, setResult] = useState<ItemsImportResult | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function run() {
    if (!file) return setError(t("Выберите файл."));
    setBusy(true);
    setError(null);
    try {
      setResult(await cashFlowApi.importItems(file, entity || null));
      await onDone();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Sheet open onClose={onClose} title={t("Статьи из файла")} subtitle={t("Лист с колонками «Статья», «Раздел», «Тип» (.xlsx или .csv)")}
      footer={
        <div className="flex flex-wrap items-center justify-end gap-2">
          <ErrorText error={error} />
          <button type="button" className={button} onClick={onClose}>{result ? t("Закрыть") : t("Отмена")}</button>
          {!result && <button type="button" className={primary} onClick={run} disabled={busy || !file}>{t("Загрузить")}</button>}
        </div>
      }>
      {result ? (
        <div className="grid gap-2 pb-2 text-sm">
          <p>{t("Создано: {created}, уже были: {existing}, расходятся с имеющимися (не изменены): {conflicts}.", { created: result.created, existing: result.existing, conflicts: result.conflicts })}</p>
          {result.messages.length > 0 && (
            <ul className="max-h-60 overflow-y-auto rounded-lg bg-muted p-2 text-xs text-ink-2">
              {result.messages.map((m, i) => (
                <li key={i}>{m}</li>
              ))}
            </ul>
          )}
        </div>
      ) : (
        <div className="grid gap-3 pb-2">
          <Labeled label={t("Юрлицо")} hint={t("Пусто — статьи общие для всех юрлиц.")}>
            <EntitySelect options={options} value={entity} all={t("Все юрлица")} onChange={setEntity} />
          </Labeled>
          <Labeled label={t("Файл")}>
            <input type="file" accept=".xlsx,.xlsm,.csv,.txt" className="text-sm file:mr-3 file:h-9 file:rounded-lg file:border file:border-line file:bg-surface file:px-3 file:text-sm" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
          </Labeled>
          <p className="text-xs text-ink-3">{t("Уже существующие статьи не меняются; строки групп (без типа) пропускаются.")}</p>
        </div>
      )}
    </Sheet>
  );
}

// ---------- Счета ----------

function AccountsEditor({ options, initial }: { options: CashFlowOptions; initial: AccountView[] }) {
  const t = useT();
  const [accounts, setAccounts] = useState(initial);
  const [editing, setEditing] = useState<AccountView | "new" | null>(null);
  const [error, setError] = useState<string | null>(null);
  const reload = async () => setAccounts(await cashFlowApi.accounts());

  async function remove(a: AccountView) {
    if (!window.confirm(t("Удалить счёт «{name}»?", { name: a.name }))) return;
    setError(null);
    try {
      await cashFlowApi.deleteAccount(a.id);
      await reload();
    } catch (err) {
      setError(errorText(err));
    }
  }

  return (
    <section className="rounded-xl border border-line bg-surface">
      <div className="flex flex-wrap items-center gap-2 border-b border-line p-3">
        <p className="min-w-0 flex-1 text-sm text-ink-3">{t("Остаток = начальный остаток на дату + подтверждённые операции по счёту после неё.")}</p>
        {options.canPlan && <button type="button" className={primary} onClick={() => setEditing("new")}><Plus className="size-4" />{t("Счёт")}</button>}
      </div>
      <ErrorText error={error} />
      {accounts.length === 0 ? (
        <p className="p-6 text-center text-sm text-ink-3">{t("Счетов пока нет. Их можно завести здесь или при загрузке выписки.")}</p>
      ) : (
        <ul className="divide-y divide-line">
          {accounts.map((a) => (
            <li key={a.id} className="flex flex-wrap items-center gap-x-4 gap-y-1 px-4 py-3 text-sm">
              <div className="min-w-0 flex-1">
                <div className="flex flex-wrap items-baseline gap-x-2">
                  <span className={a.active ? "font-medium" : "text-ink-3 line-through"}>{a.name}</span>
                  <span className="text-xs text-ink-3">{t(accountKindLabel[a.kind])} · {a.currency}</span>
                </div>
                <div className="truncate text-xs text-ink-3">{a.legalEntityName}{a.bank ? ` · ${a.bank}` : ""}{a.number ? ` · ${a.number}` : ""}</div>
              </div>
              <div className="text-right">
                <div className="tabular-nums">{a.balance === null ? "—" : `${money(a.balance)} ${a.currency}`}</div>
                <div className="text-xs text-ink-3">
                  {a.openingDate ? t("с {date}, начальный {sum}", { date: day(a.openingDate), sum: money(a.openingBalance ?? 0) }) : t("нет начального остатка")} · {t("операций: {n}", { n: a.operations })}
                </div>
              </div>
              {options.canPlan && (
                <div className="flex gap-1">
                  <button type="button" className="rounded-md p-2 text-ink-3 hover:bg-muted hover:text-ink" onClick={() => setEditing(a)} title={t("Изменить")}><Pencil className="size-4" /></button>
                  {a.operations === 0 && <button type="button" className="rounded-md p-2 text-ink-3 hover:bg-bad-soft hover:text-bad" onClick={() => remove(a)} title={t("Удалить")}><Trash2 className="size-4" /></button>}
                </div>
              )}
            </li>
          ))}
        </ul>
      )}
      {editing && <AccountForm options={options} account={editing === "new" ? null : editing} onClose={() => setEditing(null)} onSaved={async () => { setEditing(null); await reload(); }} />}
    </section>
  );
}

function AccountForm({ options, account, onClose, onSaved }: { options: CashFlowOptions; account: AccountView | null; onClose: () => void; onSaved: () => void }) {
  const t = useT();
  const [entity, setEntity] = useState(account?.legalEntityId ?? (options.legalEntities.length === 1 ? options.legalEntities[0].id : ""));
  const [name, setName] = useState(account?.name ?? "");
  const [kind, setKind] = useState<AccountKind>(account?.kind ?? "bank");
  const [currency, setCurrency] = useState(account?.currency ?? "UZS");
  const [bank, setBank] = useState(account?.bank ?? "");
  const [number, setNumber] = useState(account?.number ?? "");
  const [opening, setOpening] = useState(account?.openingBalance === null || account?.openingBalance === undefined ? "" : String(account.openingBalance));
  const [openingDate, setOpeningDate] = useState(account?.openingDate ?? "");
  const [active, setActive] = useState(account?.active ?? true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const used = (account?.operations ?? 0) > 0;

  async function save() {
    if (!entity) return setError(t("Выберите юрлицо."));
    const balance = opening.trim() === "" ? null : parseNumber(opening);
    if (opening.trim() !== "" && balance === null) return setError(t("Начальный остаток — число."));
    if ((balance === null) !== (openingDate === "")) return setError(t("Начальный остаток и его дату указывают вместе."));
    const input: AccountInput = {
      legalEntityId: entity,
      name: name.trim(),
      kind,
      currency,
      bank: bank.trim() || null,
      number: number.trim() || null,
      openingBalance: balance,
      openingDate: openingDate || null,
      active,
      sortOrder: account?.sortOrder ?? 0,
    };
    setBusy(true);
    setError(null);
    try {
      if (account) await cashFlowApi.updateAccount(account.id, input);
      else await cashFlowApi.createAccount(input);
      onSaved();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Sheet open onClose={onClose} title={account ? t("Изменить счёт") : t("Новый счёт")} subtitle={used ? t("По счёту есть операции: юрлицо и валюта не меняются") : undefined}
      footer={
        <div className="flex flex-wrap items-center justify-end gap-2">
          <ErrorText error={error} />
          <button type="button" className={button} onClick={onClose}>{t("Отмена")}</button>
          <button type="button" className={primary} onClick={save} disabled={busy}>{t("Сохранить")}</button>
        </div>
      }>
      <div className="grid gap-3 pb-2">
        <Labeled label={t("Юрлицо")}>
          <EntitySelect options={options} value={entity} disabled={used} onChange={setEntity} />
        </Labeled>
        <Labeled label={t("Название")} hint={t("Как в выписке или реестре — по нему загрузка находит счёт.")}>
          <input className={field} value={name} onChange={(e) => setName(e.target.value)} maxLength={200} autoFocus />
        </Labeled>
        <div className="grid grid-cols-2 gap-3">
          <Labeled label={t("Вид")}>
            <select className={field} value={kind} onChange={(e) => setKind(e.target.value as AccountKind)}>
              {(Object.keys(accountKindLabel) as AccountKind[]).map((k) => (
                <option key={k} value={k}>{t(accountKindLabel[k])}</option>
              ))}
            </select>
          </Labeled>
          <Labeled label={t("Валюта")}>
            <select className={field} value={currency} disabled={used} onChange={(e) => setCurrency(e.target.value)}>
              {currencies.map((c) => (
                <option key={c} value={c}>{c}</option>
              ))}
            </select>
          </Labeled>
          <Labeled label={t("Банк")}>
            <input className={field} value={bank} onChange={(e) => setBank(e.target.value)} maxLength={200} />
          </Labeled>
          <Labeled label={t("Номер счёта")}>
            <input className={field} value={number} onChange={(e) => setNumber(e.target.value)} maxLength={50} />
          </Labeled>
          <Labeled label={t("Начальный остаток")}>
            <input className={field} inputMode="decimal" value={opening} onChange={(e) => setOpening(e.target.value)} />
          </Labeled>
          <Labeled label={t("На дату")}>
            <input type="date" className={field} value={openingDate} onChange={(e) => setOpeningDate(e.target.value)} />
          </Labeled>
        </div>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" className="size-4" checked={active} onChange={(e) => setActive(e.target.checked)} />
          {t("Счёт действует")}
        </label>
      </div>
    </Sheet>
  );
}

// ---------- Пороги ----------

function SettingsEditor({ options }: { options: CashFlowOptions }) {
  const t = useT();
  const [auto, setAuto] = useState(String(options.settings.autoThreshold));
  const [review, setReview] = useState(String(options.settings.reviewThreshold));
  const [saved, setSaved] = useState<Thresholds>(options.settings);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [ok, setOk] = useState(false);

  async function save() {
    const a = Number(auto);
    const r = Number(review);
    if (!Number.isInteger(a) || !Number.isInteger(r) || r < 50 || a > 100 || r > a) return setError(t("Пороги — целые числа: 50 ≤ «предложить» ≤ «разнести сразу» ≤ 100."));
    setBusy(true);
    setError(null);
    setOk(false);
    try {
      setSaved(await cashFlowApi.saveSettings({ autoThreshold: a, reviewThreshold: r }));
      setOk(true);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="grid max-w-xl gap-3 rounded-xl border border-line bg-surface p-4">
      <p className="text-sm text-ink-2">{t("Уверенность разнесения (0–100): правило с контрагентом и словами назначения — 99, только с контрагентом — 97 (85, если у контрагента разные статьи), без контрагента — 90; по истории — до 85 и всегда только предложением. Подтверждённые операции автоматически не меняются.")}</p>
      <div className="grid grid-cols-2 gap-3">
        <Labeled label={t("Разносить сразу — от")} hint={t("Сейчас: {n}", { n: saved.autoThreshold })}>
          <input className={field} inputMode="numeric" value={auto} disabled={!options.canPlan} onChange={(e) => setAuto(e.target.value)} />
        </Labeled>
        <Labeled label={t("Предлагать — от")} hint={t("Сейчас: {n}; ниже — ручное разнесение", { n: saved.reviewThreshold })}>
          <input className={field} inputMode="numeric" value={review} disabled={!options.canPlan} onChange={(e) => setReview(e.target.value)} />
        </Labeled>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        {options.canPlan && <button type="button" className={primary} onClick={save} disabled={busy}>{t("Сохранить")}</button>}
        {ok && <span className="text-sm text-ok">{t("Сохранено")}</span>}
        <ErrorText error={error} />
      </div>
      <p className="text-xs text-ink-3">{t("Пример: 95 и 75 — от 95 статья ставится сама, от 75 до 94 — предложением, ниже 75 — вручную.")}</p>
    </section>
  );
}
