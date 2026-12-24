// «CRM → Сделки» (components/crm/deals): расчёты полосы этапов, колонок доски и мобильного списка. Функции чистые — проверяются в
// crm-deals.test.mjs. Итоги этапов — из /api/crm/deals/stages (все сделки этапа с отборами страницы), карточки — постранично по колонке.
import type { DealCard, DealRow, DealStage, Money, StageInfo } from "./crm.ts";

/** Итог этапа воронки: сделок, суммы по валютам (нулевые сервер не присылает), с учётом вероятности, разброс вероятности сделок. */
export type StageTotal = {
  stage: DealStage;
  deals: number;
  amount: Money[];
  weighted: Money[];
  minProbability: number | null;
  maxProbability: number | null;
};

/** Колонка доски: загруженные карточки, всего сделок этапа (из итогов) и сколько страниц загружено. */
export type Column = { stage: DealStage; items: DealRow[]; total: number; page: number };

/** Сколько карточек колонки грузится за раз. */
export const COLUMN_PAGE = 20;

/** Отборы страницы, которые действуют и на доску, и на итоги этапов, и на экспорт. */
export const FILTER_KEYS = ["q", "manager", "direction", "client", "mine", "year"] as const;

/** Параметр адреса с выбранным этапом (мобильный список и подсветка секции полосы этапов). */
export const STAGE_PARAM = "col";

const ORDER = ["EUR", "USD", "UZS"];
const rank = (c: string) => (ORDER.includes(c) ? ORDER.indexOf(c) : ORDER.length);

/**
 * Вероятность этапа для подписи: у сделок этапа одна — «40%», разные — «10–15%», сделок нет — вероятность этапа по умолчанию (из настроек
 * этапов), нет и её — пусто.
 */
export function probabilityLabel(total: Pick<StageTotal, "minProbability" | "maxProbability"> | undefined, fallback?: number | null): string {
  const min = total?.minProbability;
  const max = total?.maxProbability;
  if (min != null && max != null) return min === max ? `${min}%` : `${min}–${max}%`;
  return fallback != null ? `${fallback}%` : "";
}

/** Суммы без нулевых, валюты по порядку EUR, USD, UZS, затем прочие. */
export const nonZero = (list: Money[]) => list.filter((m) => m.amount !== 0).sort((a, b) => rank(a.currency) - rank(b.currency) || a.currency.localeCompare(b.currency));

/**
 * Сумма этапа для полосы и заголовка колонки: сделок нет — «—» (kind "none"), сделки есть, а сумм нет — «Сумма не указана» (kind "unset"),
 * иначе суммы по валютам через «·» (kind "money"; валюты не складываются).
 */
export function stageAmount(total: Pick<StageTotal, "deals" | "amount"> | undefined, format: (m: Money) => string): { kind: "none" | "unset" | "money"; text: string } {
  if (!total || total.deals === 0) return { kind: "none", text: "—" };
  const list = nonZero(total.amount);
  return list.length === 0 ? { kind: "unset", text: "" } : { kind: "money", text: list.map(format).join(" · ") };
}

/** Сумма сделки указана (0 и пусто — нет: «Сумма не указана»). */
export const hasAmount = (deal: Pick<DealRow, "amount">) => Number.isFinite(deal.amount) && deal.amount !== 0;

/** Выбранный этап мобильного списка: из адреса, если такой есть; иначе первый этап со сделками; иначе первый этап. */
export function pickStage(stages: DealStage[], totals: Pick<StageTotal, "stage" | "deals">[], requested: string | null | undefined): DealStage {
  const asked = stages.find((s) => s === requested);
  if (asked) return asked;
  return totals.find((t) => t.deals > 0 && stages.includes(t.stage))?.stage ?? stages[0];
}

/** Второй столбец итога этапа на телефоне: вторая валюта этапа, а если она одна — UZS (или EUR, если основная UZS). */
export function secondCurrency(amounts: Money[]): string {
  const list = nonZero(amounts);
  if (list.length > 1) return list[1].currency;
  return list[0]?.currency === "UZS" ? "EUR" : "UZS";
}

/** Сумма в валюте из списка (нет — 0). */
export const amountIn = (list: Money[], currency: string) => list.filter((m) => m.currency === currency).reduce((s, m) => s + m.amount, 0);

function addMoney(list: Money[], currency: string, delta: number): Money[] {
  if (delta === 0) return list;
  const found = list.some((m) => m.currency === currency);
  const next = found ? list.map((m) => (m.currency === currency ? { ...m, amount: m.amount + delta } : m)) : [...list, { currency, amount: delta }];
  return nonZero(next);
}

/**
 * Перенос сделки на другой этап — сразу на странице, до ответа сервера: карточка уходит из колонки этапа в начало новой колонки,
 * счётчики и суммы этапов (полоса и заголовки колонок) пересчитываются. Вероятность — по новому этапу (как делает сервер). Разброс
 * вероятности старого этапа остаётся до ответа сервера (страница перезапросит итоги).
 */
export function applyMove(
  columns: Column[],
  totals: StageTotal[],
  dealId: string,
  to: DealStage,
  probabilityOf: (stage: DealStage) => number | undefined,
): { columns: Column[]; totals: StageTotal[] } | null {
  const from = columns.find((c) => c.items.some((d) => d.id === dealId));
  const deal = from?.items.find((d) => d.id === dealId);
  if (!from || !deal || from.stage === to) return null;
  const probability = probabilityOf(to) ?? deal.probability;
  const moved: DealRow = { ...deal, stage: to, probability };
  const nextColumns = columns.map((c) =>
    c.stage === from.stage
      ? { ...c, items: c.items.filter((d) => d.id !== dealId), total: Math.max(0, c.total - 1) }
      : c.stage === to
        ? { ...c, items: [moved, ...c.items], total: c.total + 1 }
        : c,
  );
  const nextTotals = totals.map((t) => {
    if (t.stage === from.stage) {
      const deals = Math.max(0, t.deals - 1);
      return {
        ...t,
        deals,
        amount: addMoney(t.amount, deal.currency, -deal.amount),
        weighted: addMoney(t.weighted, deal.currency, -((deal.amount * deal.probability) / 100)),
        ...(deals === 0 ? { minProbability: null, maxProbability: null } : {}),
      };
    }
    if (t.stage === to) {
      return {
        ...t,
        deals: t.deals + 1,
        amount: addMoney(t.amount, deal.currency, deal.amount),
        weighted: addMoney(t.weighted, deal.currency, (deal.amount * probability) / 100),
        minProbability: t.minProbability == null ? probability : Math.min(t.minProbability, probability),
        maxProbability: t.maxProbability == null ? probability : Math.max(t.maxProbability, probability),
      };
    }
    return t;
  });
  return { columns: nextColumns, totals: nextTotals };
}

/** Колонки доски из итогов и первых страниц: всего — из итогов (все сделки этапа), карточки — загруженные. */
export function buildColumns(stages: DealStage[], totals: StageTotal[], pages: Partial<Record<DealStage, DealRow[]>>): Column[] {
  return stages.map((stage) => {
    const items = pages[stage] ?? [];
    const total = totals.find((t) => t.stage === stage)?.deals ?? items.length;
    return { stage, items, total: Math.max(total, items.length), page: items.length > 0 ? Math.ceil(items.length / COLUMN_PAGE) : 0 };
  });
}

/** Догрузка колонки: новые карточки в конец, без повторов (сделку могли перенести, пока шла загрузка). */
export function appendPage(column: Column, items: DealRow[], total: number): Column {
  const seen = new Set(column.items.map((d) => d.id));
  return { ...column, items: [...column.items, ...items.filter((d) => !seen.has(d.id))], total: Math.max(total, column.items.length), page: column.page + 1 };
}

/** Есть ли активные отборы (для «Ничего не найдено» и точки на кнопке фильтров). */
export const hasFilters = (params: { get(name: string): string | null }) => FILTER_KEYS.some((k) => !!params.get(k));

/** Отборы из адреса — в запрос API (пустые не передаются). */
export function filterQuery(params: { get(name: string): string | null }, extra: Record<string, string | number | null | undefined> = {}): string {
  const q = new URLSearchParams();
  for (const k of [...FILTER_KEYS, "sort", "desc"]) {
    const v = params.get(k);
    if (v) q.set(k, v);
  }
  for (const [k, v] of Object.entries(extra)) if (v != null && v !== "") q.set(k, String(v));
  return q.toString();
}

/**
 * Тело PUT /api/crm/deals/{id} из карточки сделки с изменениями (например, менеджер): все поля — как сохранены, чтобы правка одного поля не
 * стёрла остальные.
 */
export function dealInput(card: DealCard, patch: Partial<{ managerId: string | null; stage: DealStage }> = {}) {
  return {
    clientId: card.client.id,
    title: card.title,
    directionId: card.direction?.id ?? null,
    manufacturerId: card.manufacturer?.id ?? null,
    stage: patch.stage ?? card.stage,
    probability: card.probability,
    amount: card.amount,
    currency: card.currency,
    scheme: card.scheme,
    commissionPercent: card.commissionPercent,
    exchangeRate: card.exchangeRate,
    managerId: "managerId" in patch ? (patch.managerId ?? null) : (card.manager?.id ?? null),
    expectedCloseDate: card.expectedCloseDate,
    contractDate: card.contractDate,
    contractNumber: card.contractNumber,
    prepaymentDate: card.prepaymentDate,
    shipmentDate: card.shipmentDate,
    installationDate: card.installationDate,
    revenueMonth: card.revenueMonth,
    lossReasonId: card.lossReason?.id ?? null,
    lossComment: card.lossComment,
    notes: card.notes,
  };
}

/** Вероятность этапа по умолчанию из настроек этапов (форма CRM). */
export const stageProbability = (stages: StageInfo[], stage: DealStage) => stages.find((s) => s.stage === stage)?.probability;
