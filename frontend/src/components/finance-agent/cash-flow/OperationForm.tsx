"use client";

import { useState } from "react";
import { button, field, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { useT } from "@/i18n/client";
import {
  can,
  currencies,
  directionLabel,
  money,
  parseNumber,
  todayTashkent,
  type CashFlowOptions,
  type Direction,
  type OperationInput,
  type OperationView,
} from "@/lib/cash-flow";
import { cashFlowApi } from "@/lib/cash-flow-api";
import { EntitySelect, ErrorText, errorText, ItemSelect, Labeled, ProjectSelect } from "./parts";

const text = (value: string) => (value.trim() === "" ? null : value.trim());
const num = (value: number | null) => (value === null ? "" : String(value));

/**
 * Новая операция или правка: юрлицо, дата, направление, сумма и валюта (по счёту), сумма в сумах для валюты, контрагент, назначение,
 * статья и проект. Сверенную с обязательствами операцию нельзя менять по сумме, валюте и направлению (так же проверяет сервер).
 */
export function OperationForm({
  options,
  operation,
  defaultEntity,
  onClose,
  onSaved,
}: {
  options: CashFlowOptions;
  operation?: OperationView;
  defaultEntity?: string;
  onClose: () => void;
  onSaved: (id: string) => void;
}) {
  const t = useT();
  const entities = { ...options, legalEntities: options.legalEntities.filter((e) => can(options.legalEntities, e.id, "submit") || e.id === operation?.legalEntityId) };
  const firstEntity = defaultEntity && can(options.legalEntities, defaultEntity, "submit") ? defaultEntity : entities.legalEntities.length === 1 ? entities.legalEntities[0].id : "";
  const [entity, setEntity] = useState(operation?.legalEntityId ?? firstEntity);
  const [date, setDate] = useState(operation?.date ?? todayTashkent());
  const [direction, setDirection] = useState<Direction>(operation?.direction ?? "out");
  const [amount, setAmount] = useState(num(operation?.amount ?? null));
  const [currency, setCurrency] = useState(operation?.currency ?? "UZS");
  const [account, setAccount] = useState(operation?.accountId ?? "");
  const [amountUzs, setAmountUzs] = useState(operation && operation.currency !== "UZS" && operation.rateSource === "manual" ? num(operation.amountUzs) : "");
  const [counterparty, setCounterparty] = useState(operation?.counterparty ?? "");
  const [inn, setInn] = useState(operation?.counterpartyInn ?? "");
  const [purpose, setPurpose] = useState(operation?.purpose ?? "");
  const [documentNumber, setDocumentNumber] = useState(operation?.documentNumber ?? "");
  const [bankReference, setBankReference] = useState(operation?.bankReference ?? "");
  const [item, setItem] = useState(operation?.itemId ?? "");
  const [project, setProject] = useState(operation?.projectId ?? "");
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const matched = (operation?.matchedAmount ?? 0) > 0;
  const accounts = options.accounts.filter((a) => a.legalEntityId === entity && (a.active || a.id === account));
  const accountCurrency = options.accounts.find((a) => a.id === account)?.currency;
  const canConfirm = entity !== "" && options.canApprove && can(options.legalEntities, entity, "approve") && operation?.status !== "confirmed";

  async function save() {
    const value = parseNumber(amount);
    if (!entity) return setError(t("Выберите юрлицо."));
    if (value === null || value <= 0) return setError(t("Сумма должна быть больше нуля."));
    const uzs = currency === "UZS" ? null : parseNumber(amountUzs);
    if (currency !== "UZS" && amountUzs.trim() !== "" && (uzs === null || uzs <= 0)) return setError(t("Сумма в сумах — положительное число или пусто."));
    const input: OperationInput = {
      legalEntityId: entity,
      accountId: account || null,
      date,
      direction,
      amount: value,
      currency,
      amountUzs: uzs,
      counterparty: text(counterparty),
      counterpartyInn: text(inn),
      projectId: project || null,
      purpose: text(purpose),
      documentNumber: text(documentNumber),
      bankReference: text(bankReference),
      itemId: item || null,
      confirm: canConfirm && confirm,
      version: operation?.version ?? null,
    };
    setBusy(true);
    setError(null);
    try {
      if (operation) {
        await cashFlowApi.updateOperation(operation.id, input);
        onSaved(operation.id);
      } else {
        onSaved((await cashFlowApi.createOperation(input)).id);
      }
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Sheet
      open
      onClose={onClose}
      size="xl"
      title={operation ? t("Изменить операцию") : t("Новая операция")}
      subtitle={operation ? `${operation.legalEntityName} · ${money(operation.amount)} ${operation.currency}` : t("Факт — только после подтверждения")}
      footer={
        <div className="flex flex-wrap items-center justify-end gap-2">
          <ErrorText error={error} />
          <button type="button" className={button} onClick={onClose}>{t("Отмена")}</button>
          <button type="button" className={primary} onClick={save} disabled={busy}>{operation ? t("Сохранить") : t("Добавить")}</button>
        </div>
      }
    >
      <div className="grid gap-3 p-4 sm:grid-cols-2">
        <Labeled label={t("Юрлицо")}>
          <EntitySelect options={entities} value={entity} disabled={!!operation} onChange={(v) => { setEntity(v); setAccount(""); setItem(""); }} />
        </Labeled>
        <Labeled label={t("Дата оплаты")}>
          <input type="date" className={field} value={date} max={todayTashkent()} onChange={(e) => setDate(e.target.value)} />
        </Labeled>
        <Labeled label={t("Направление")} hint={matched ? t("Операция сверена с обязательствами — сумму, валюту и направление не меняют.") : undefined}>
          <div className="flex gap-2">
            {(["in", "out"] as Direction[]).map((d) => (
              <button key={d} type="button" disabled={matched}
                onClick={() => { setDirection(d); setItem(""); }}
                className={`h-10 flex-1 rounded-lg border text-sm ${direction === d ? (d === "in" ? "border-ok bg-ok-soft font-medium text-ok" : "border-bad bg-bad-soft font-medium text-bad") : "border-line text-ink-2"} disabled:opacity-60`}>
                {t(directionLabel[d])}
              </button>
            ))}
          </div>
        </Labeled>
        <Labeled label={t("Счёт")} hint={accounts.length === 0 && entity ? t("У юрлица нет счетов — их заводят в «Справочниках».") : undefined}>
          <select className={field} value={account} disabled={matched && !!accountCurrency && accountCurrency !== currency}
            onChange={(e) => { setAccount(e.target.value); const c = options.accounts.find((a) => a.id === e.target.value)?.currency; if (c && !matched) setCurrency(c); }}>
            <option value="">{t("Без счёта")}</option>
            {accounts.map((a) => (
              <option key={a.id} value={a.id}>{a.name} · {a.currency}</option>
            ))}
          </select>
        </Labeled>
        <div className="grid grid-cols-[1fr_7rem] gap-2">
          <Labeled label={t("Сумма")}>
            <input className={field} inputMode="decimal" value={amount} disabled={matched} onChange={(e) => setAmount(e.target.value)} placeholder="0" />
          </Labeled>
          <Labeled label={t("Валюта")}>
            <select className={field} value={currency} disabled={matched || !!accountCurrency} onChange={(e) => setCurrency(e.target.value)}>
              {currencies.map((c) => (
                <option key={c} value={c}>{c}</option>
              ))}
            </select>
          </Labeled>
        </div>
        {currency !== "UZS" ? (
          <Labeled label={t("Сумма в сумах")} hint={t("Пусто — по курсу 1С на дату оплаты, нет его — по курсу плана.")}>
            <input className={field} inputMode="decimal" value={amountUzs} onChange={(e) => setAmountUzs(e.target.value)} placeholder={t("по курсу")} />
          </Labeled>
        ) : (
          <div className="hidden sm:block" />
        )}
        <Labeled label={t("Контрагент")}>
          <input className={field} value={counterparty} onChange={(e) => setCounterparty(e.target.value)} maxLength={300} />
        </Labeled>
        <Labeled label={t("ИНН контрагента")}>
          <input className={field} inputMode="numeric" value={inn} onChange={(e) => setInn(e.target.value)} maxLength={20} />
        </Labeled>
        <Labeled label={t("Назначение платежа")} className="sm:col-span-2">
          <textarea className={`${field} h-20 py-2`} value={purpose} onChange={(e) => setPurpose(e.target.value)} maxLength={1000} />
        </Labeled>
        <Labeled label={t("Номер документа")}>
          <input className={field} value={documentNumber} onChange={(e) => setDocumentNumber(e.target.value)} maxLength={100} />
        </Labeled>
        <Labeled label={t("Номер в банке")}>
          <input className={field} value={bankReference} onChange={(e) => setBankReference(e.target.value)} maxLength={100} />
        </Labeled>
        <Labeled label={t("Статья ДДС")}>
          <ItemSelect items={options.items} legalEntityId={entity || null} direction={direction} value={item} onChange={setItem} empty={t("Без статьи — разнести позже")} />
        </Labeled>
        <Labeled label={t("Проект")}>
          <ProjectSelect options={options} value={project} onChange={setProject} />
        </Labeled>
        {canConfirm && (
          <label className="flex items-start gap-2 text-sm sm:col-span-2">
            <input type="checkbox" className="mt-0.5 size-4" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} />
            <span>
              {t("Подтвердить сразу")}
              <span className="block text-xs text-ink-3">{t("Подтверждённая операция попадает в факт ДДС. Не отмечайте, если оплата ещё не прошла по банку или кассе.")}</span>
            </span>
          </label>
        )}
      </div>
    </Sheet>
  );
}
