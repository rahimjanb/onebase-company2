/** «AI-финансист»: бот Telegram принимает финансовые документы сотрудников. Токен бота сюда не приходит — только последние символы. */

export type FinAgentBot = {
  configured: boolean;
  tokenHint: string | null;
  botId: number | null;
  username: string | null;
  name: string | null;
  mode: "off" | "webhook" | "polling";
  webhookUrl: string | null;
  canReadAllGroupMessages: boolean;
  maxFileMb: number;
  allowedKinds: FileKind[];
  lastUpdateAt: string | null;
  lastError: string | null;
  lastErrorAt: string | null;
};

export type FinAgentOverview = {
  bot: FinAgentBot;
  groupsPending: number;
  groupsActive: number;
  linkedUsers: number;
  legalEntities: number;
  documentsToday: number;
  documentsTotal: number;
  documentsWaiting: number;
  updatesFailed: number;
};

export type FileKind = "pdf" | "docx" | "doc" | "xlsx" | "xls" | "image" | "voice" | "text";

export const fileKinds: { key: FileKind; label: string }[] = [
  { key: "pdf", label: "PDF" },
  { key: "docx", label: "Word (DOCX)" },
  { key: "doc", label: "Word (DOC)" },
  { key: "xlsx", label: "Excel (XLSX)" },
  { key: "xls", label: "Excel (XLS)" },
  { key: "image", label: "Фото и скриншоты" },
  { key: "voice", label: "Голосовые" },
  { key: "text", label: "Текст" },
];

export type GroupStatus = "pending" | "active" | "disabled" | "left";

export const groupStatusLabel: Record<GroupStatus, string> = {
  pending: "Ждёт подключения",
  active: "Работает",
  disabled: "Выключена",
  left: "Бот удалён из группы",
};

export type FinAgentGroupUser = { userId: string; name: string; canSubmit: boolean; canApprove: boolean };

export type FinAgentGroup = {
  id: string;
  chatId: number;
  title: string;
  chatType: string | null;
  status: GroupStatus;
  legalEntityId: string | null;
  legalEntityName: string | null;
  botIsAdmin: boolean;
  autoAnalyze: boolean;
  requireApproval: boolean;
  onlyListedUsers: boolean;
  allowedKinds: FileKind[];
  createdAt: string;
  lastMessageAt: string | null;
  documents: number;
  users: FinAgentGroupUser[];
};

export type FinAgentGroupInput = {
  status: "active" | "disabled" | "pending";
  legalEntityId: string | null;
  autoAnalyze: boolean;
  requireApproval: boolean;
  onlyListedUsers: boolean;
  kinds: FileKind[] | null;
  users: { userId: string; canSubmit: boolean; canApprove: boolean }[];
};

export type AccessLevel = "view" | "submit" | "approve";

export const accessLevelLabel: Record<AccessLevel, string> = {
  view: "Смотреть",
  submit: "Присылать документы",
  approve: "Подтверждать операции",
};

export type FinLegalEntity = {
  id: string;
  name: string;
  inn: string | null;
  oneCOrganizationId: string | null;
  active: boolean;
  sortOrder: number;
  groups: number;
  documents: number;
  access: { userId: string; name: string; level: AccessLevel }[];
};

export type FinLegalEntityInput = { name: string; inn: string | null; oneCOrganizationId: string | null; active: boolean; sortOrder: number };

export type DocumentStatus = "received" | "needs_legal_entity" | "processing" | "processed" | "failed";

export const documentStatusLabel: Record<DocumentStatus, string> = {
  received: "Принят",
  needs_legal_entity: "Ждёт выбора юрлица",
  processing: "Разбирается",
  processed: "Разобран",
  failed: "Ошибка разбора",
};

export type FinAgentDocument = {
  id: string;
  number: number;
  fileName: string;
  kind: FileKind;
  contentType: string;
  sizeBytes: number;
  status: DocumentStatus;
  statusText: string | null;
  legalEntityId: string | null;
  legalEntityName: string | null;
  groupTitle: string | null;
  fromPrivateChat: boolean;
  senderName: string | null;
  duplicateOfNumber: number | null;
  caption: string | null;
  createdAt: string;
};

export type FinAgentDocumentPage = { items: FinAgentDocument[]; total: number };

export type FinAgentMe = {
  botUsername: string | null;
  botReady: boolean;
  canManage: boolean;
  canApprove: boolean;
  links: { id: string; telegramUserId: number; username: string | null; name: string | null; linkedAt: string }[];
  legalEntities: { id: string; name: string; level: AccessLevel }[];
};

export type FinAgentLinkCode = { code: string; expiresAt: string; deepLink: string | null };

export type FinAgentLinkedUser = {
  id: string;
  telegramUserId: number;
  username: string | null;
  telegramName: string | null;
  userId: string;
  employeeName: string;
  userActive: boolean;
  linkedAt: string;
};

export type FinAgentUpdate = {
  updateId: number;
  kind: string;
  chatId: number | null;
  status: "received" | "processed" | "ignored" | "failed";
  attempts: number;
  error: string | null;
  createdAt: string;
  processedAt: string | null;
};

export type UserOption = { id: string; name: string; position: string | null };

const base = "finance-agent";

/** Скачать оригинал — только через API (с проверкой доступа). */
export const documentFileUrl = (id: string) => `/bff/api/${base}/documents/${id}/file`;

export function query(q: Record<string, string | number | undefined | null>): string {
  const parts = Object.entries(q)
    .filter(([, v]) => v !== undefined && v !== null && v !== "")
    .map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(String(v))}`);
  return parts.length > 0 ? `?${parts.join("&")}` : "";
}

/** Размер файла: Б, КБ, МБ (одна цифра после запятой). */
export function fileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} Б`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1).replace(".0", "").replace(".", ",")} КБ`;
  return `${(bytes / 1024 / 1024).toFixed(1).replace(".0", "").replace(".", ",")} МБ`;
}

/** Время по Ташкенту: «21.12.2026, 14:05». */
export function tashkentTime(iso: string | null): string {
  if (!iso) return "—";
  return new Intl.DateTimeFormat("ru-RU", { timeZone: "Asia/Tashkent", day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit" })
    .format(new Date(iso));
}

/**
 * Предупреждение про группы: без админа и с privacy mode бот не видит файлов в группе — только команды и ответы ему.
 */
export function groupBlindSpot(group: Pick<FinAgentGroup, "botIsAdmin" | "status">, bot: Pick<FinAgentBot, "canReadAllGroupMessages">): boolean {
  return group.status === "active" && !group.botIsAdmin && !bot.canReadAllGroupMessages;
}

/** Адрес сайта для webhook — https и не localhost; иначе подходит только режим «опрос». */
export function webhookReady(origin: string): boolean {
  try {
    const url = new URL(origin);
    return url.protocol === "https:" && url.hostname !== "localhost" && url.hostname !== "127.0.0.1";
  } catch {
    return false;
  }
}
