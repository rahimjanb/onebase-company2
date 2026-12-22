import { bff } from "@/lib/bff";
import {
  query,
  type FinAgentMe,
  type FinAgentLinkCode,
  type FinAgentDocumentPage,
  type FinAgentOverview,
  type FinAgentBot,
  type FileKind,
  type FinAgentGroup,
  type FinAgentGroupInput,
  type FinLegalEntity,
  type FinLegalEntityInput,
  type AccessLevel,
  type FinAgentLinkedUser,
  type UserOption,
  type FinAgentUpdate,
} from "@/lib/finance-agent";

/** Запросы раздела «AI-финансист» к API (через /bff — токен в httpOnly-cookie). */
const base = "finance-agent";
const json = (value: unknown) => JSON.stringify(value);

export const financeAgentApi = {
  me: () => bff<FinAgentMe>(`${base}/me`),
  linkCode: () => bff<FinAgentLinkCode>(`${base}/me/link-code`, { method: "POST" }),
  unlink: (id: string) => bff<void>(`${base}/links/${id}`, { method: "DELETE" }),
  documents: (q: { legalEntityId?: string; status?: string; search?: string; skip?: number; take?: number }) =>
    bff<FinAgentDocumentPage>(`${base}/documents${query(q)}`),
  overview: () => bff<FinAgentOverview>(`${base}/overview`),
  setToken: (token: string) => bff<FinAgentBot>(`${base}/bot/token`, { method: "PUT", body: json({ token }) }),
  removeToken: () => bff<void>(`${base}/bot/token`, { method: "DELETE" }),
  setMode: (mode: FinAgentBot["mode"], baseUrl: string | null) => bff<FinAgentBot>(`${base}/bot/mode`, { method: "PUT", body: json({ mode, baseUrl }) }),
  setLimits: (maxFileMb: number, kinds: FileKind[] | null) => bff<FinAgentBot>(`${base}/bot/limits`, { method: "PUT", body: json({ maxFileMb, kinds }) }),
  groups: () => bff<FinAgentGroup[]>(`${base}/groups`),
  saveGroup: (id: string, input: FinAgentGroupInput) => bff<void>(`${base}/groups/${id}`, { method: "PUT", body: json(input) }),
  entities: () => bff<FinLegalEntity[]>(`${base}/legal-entities`),
  createEntity: (input: FinLegalEntityInput) => bff<{ id: string }>(`${base}/legal-entities`, { method: "POST", body: json(input) }),
  updateEntity: (id: string, input: FinLegalEntityInput) => bff<void>(`${base}/legal-entities/${id}`, { method: "PUT", body: json(input) }),
  setAccess: (id: string, userId: string, level: AccessLevel | null) =>
    bff<void>(`${base}/legal-entities/${id}/access`, { method: "PUT", body: json({ userId, level }) }),
  linkedUsers: () => bff<FinAgentLinkedUser[]>(`${base}/users`),
  userOptions: () => bff<UserOption[]>(`${base}/user-options`),
  updates: (status = "") => bff<FinAgentUpdate[]>(`${base}/updates?status=${encodeURIComponent(status)}&take=100`),
  retryUpdates: () => bff<{ count: number }>(`${base}/updates/retry`, { method: "POST" }),
};
