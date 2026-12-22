import { bff } from "@/lib/bff";
import { tNow } from "@/i18n/client";
import { query } from "@/lib/finance-agent";
import type {
  AccountInput,
  AccountView,
  ApplyResult,
  CashFlowOptions,
  CashFlowReport,
  ImportOptions,
  ImportPreview,
  ImportResult,
  ImportView,
  ItemInput,
  ItemsImportResult,
  ItemView,
  ObligationCard,
  ObligationInput,
  ObligationPage,
  ObligationSearch,
  OperationCard,
  OperationInput,
  OperationPage,
  OperationSearch,
  RuleCandidate,
  RuleChange,
  RuleInput,
  RuleView,
  Thresholds,
} from "@/lib/cash-flow";

/** Запросы ДДС к API (через /bff — токен в httpOnly-cookie). */
const base = "finance-agent/cash-flow";
const json = (value: unknown) => JSON.stringify(value);

/** Отправка файла (multipart): заголовок Content-Type ставит браузер, ошибки — как у bff. */
async function upload<T>(path: string, file: File, fields: Record<string, string | boolean | null | undefined>): Promise<T> {
  const form = new FormData();
  form.append("file", file, file.name);
  for (const [key, value] of Object.entries(fields)) {
    if (value !== null && value !== undefined && value !== "") form.append(key, String(value));
  }

  let response: Response;
  try {
    response = await fetch(`/bff/api/${base}/${path}`, { method: "POST", body: form });
  } catch {
    throw new Error(tNow("Нет связи с сервером OneBase — файл не загружен."));
  }

  if (!response.ok) {
    if (response.status === 413) throw new Error(tNow("Файл слишком большой для загрузки через сайт."));
    if (response.status === 403) throw new Error(tNow("Недостаточно прав."));
    const text = await response.text();
    let message = text;
    try {
      const body = JSON.parse(text);
      message = body.error ?? body.detail ?? body.title ?? text;
    } catch {
      // не JSON
    }
    throw new Error(message ? tNow(message) : tNow("Ошибка {status}", { status: response.status }));
  }

  return (await response.json()) as T;
}

export const cashFlowApi = {
  options: () => bff<CashFlowOptions>(`${base}/options`),
  report: (q: { legalEntityId?: string; from?: string; months?: number }) => bff<CashFlowReport>(`${base}/report${query(q)}`),

  items: () => bff<ItemView[]>(`${base}/items`),
  createItem: (input: ItemInput) => bff<{ id: string }>(`${base}/items`, { method: "POST", body: json(input) }),
  updateItem: (id: string, input: ItemInput) => bff<void>(`${base}/items/${id}`, { method: "PUT", body: json(input) }),
  deleteItem: (id: string) => bff<void>(`${base}/items/${id}`, { method: "DELETE" }),
  importItems: (file: File, legalEntityId: string | null) => upload<ItemsImportResult>("items/import", file, { legalEntityId }),

  accounts: () => bff<AccountView[]>(`${base}/accounts`),
  createAccount: (input: AccountInput) => bff<{ id: string }>(`${base}/accounts`, { method: "POST", body: json(input) }),
  updateAccount: (id: string, input: AccountInput) => bff<void>(`${base}/accounts/${id}`, { method: "PUT", body: json(input) }),
  deleteAccount: (id: string) => bff<void>(`${base}/accounts/${id}`, { method: "DELETE" }),
  saveSettings: (input: Thresholds) => bff<Thresholds>(`${base}/settings`, { method: "PUT", body: json(input) }),

  operations: (q: OperationSearch) => bff<OperationPage>(`${base}/operations${query(q)}`),
  operation: (id: string) => bff<OperationCard>(`${base}/operations/${id}`),
  createOperation: (input: OperationInput) => bff<{ id: string }>(`${base}/operations`, { method: "POST", body: json(input) }),
  updateOperation: (id: string, input: OperationInput) => bff<void>(`${base}/operations/${id}`, { method: "PUT", body: json(input) }),
  setStatus: (id: string, status: string, version: number) => bff<void>(`${base}/operations/${id}/status`, { method: "POST", body: json({ status, version }) }),
  classify: (id: string, input: { itemId: string; projectId: string | null; version: number; remember: boolean; rememberWords: string | null }) =>
    bff<void>(`${base}/operations/${id}/classify`, { method: "POST", body: json(input) }),
  deleteOperation: (id: string, version: number) => bff<void>(`${base}/operations/${id}?version=${version}`, { method: "DELETE" }),
  applyRules: (legalEntityId?: string) => bff<ApplyResult>(`${base}/operations/apply-rules${query({ legalEntityId })}`, { method: "POST" }),

  previewImport: (file: File, options: ImportOptions) => upload<ImportPreview>("imports/preview", file, options),
  import: (file: File, options: ImportOptions) => upload<ImportResult>("imports", file, options),
  imports: (legalEntityId?: string) => bff<ImportView[]>(`${base}/imports${query({ legalEntityId })}`),
  confirmImport: (id: string) => bff<{ count: number }>(`${base}/imports/${id}/confirm`, { method: "POST" }),

  rules: () => bff<RuleView[]>(`${base}/rules`),
  createRule: (input: RuleInput) => bff<{ id: string }>(`${base}/rules`, { method: "POST", body: json(input) }),
  updateRule: (id: string, input: RuleInput) => bff<void>(`${base}/rules/${id}`, { method: "PUT", body: json(input) }),
  setRuleEnabled: (id: string, enabled: boolean, version: number) => bff<void>(`${base}/rules/${id}/enabled`, { method: "PUT", body: json({ enabled, version }) }),
  ruleHistory: (id: string) => bff<RuleChange[]>(`${base}/rules/${id}/history`),
  ruleCandidates: (legalEntityId?: string) => bff<RuleCandidate[]>(`${base}/rules/candidates${query({ legalEntityId })}`),

  obligations: (q: ObligationSearch) => bff<ObligationPage>(`${base}/obligations${query(q)}`),
  obligation: (id: string) => bff<ObligationCard>(`${base}/obligations/${id}`),
  createObligation: (input: ObligationInput) => bff<{ id: string }>(`${base}/obligations`, { method: "POST", body: json(input) }),
  setObligationDetails: (id: string, input: { legalEntityId: string | null; itemId: string | null; counterpartyInn: string | null }) =>
    bff<void>(`${base}/obligations/${id}/details`, { method: "PUT", body: json(input) }),
  match: (input: { plannedPaymentId: string; operationId: string; amount: number | null; operationAmount: number | null }) =>
    bff<{ id: string }>(`${base}/matches`, { method: "POST", body: json(input) }),
  unmatch: (id: string) => bff<void>(`${base}/matches/${id}`, { method: "DELETE" }),
};
