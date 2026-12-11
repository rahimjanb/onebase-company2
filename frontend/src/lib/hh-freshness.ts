/**
 * «HeadHunter AI Search» — свежесть резюме и статус поиска работы (07.12.2026): сервер решает, можно ли открывать платные контакты (резюме
 * обновлялось не раньше срока из настроек, на HH не стоит «Не ищет работу»); здесь — подписи и цвет значков. Без React и запросов — node --test.
 */

/** fresh — можно; stale — резюме давно не обновлялось; not_looking — на HH «не ищет работу» (или статус не допущен); no_date — дата неизвестна. */
export type Freshness = "fresh" | "stale" | "not_looking" | "no_date";

export type FreshnessTone = "ok" | "warn" | "bad" | "neutral";

/** Статусы поиска работы HH (справочник job_search_statuses_employer). */
export const JOB_STATUS_LABEL: Record<string, string> = {
  active_search: "Активно ищет работу",
  looking_for_offers: "Рассматривает предложения",
  has_job_offer: "Предложили работу, решает",
  not_looking_for_job: "Не ищет работу",
  accepted_job_offer: "Вышел на новое место",
};

export const jobStatusLabel = (code: string | null | undefined) => (code ? JOB_STATUS_LABEL[code] ?? code : null);

export type Badge = { text: string; vars?: Record<string, string | number>; tone: FreshnessTone };

/** Значок свежести: «обновлено 12 дн. назад», «резюме устарело: 150 дн.», «не ищет работу», «дата обновления неизвестна». */
export function freshnessBadge(freshness: Freshness | string | null | undefined, ageDays: number | null | undefined, status?: string | null): Badge | null {
  switch (freshness) {
    case "fresh":
      return ageDays == null ? null : ageDays === 0 ? { text: "обновлено сегодня", tone: "ok" } : { text: "обновлено {n} дн. назад", vars: { n: ageDays }, tone: "ok" };
    case "stale":
      return { text: "резюме устарело: {n} дн.", vars: { n: ageDays ?? 0 }, tone: "bad" };
    case "not_looking":
      return { text: status === "not_looking_for_job" || status === "accepted_job_offer" ? JOB_STATUS_LABEL[status] : "статус «{s}» не допущен", vars: { s: jobStatusLabel(status) ?? "" }, tone: "bad" };
    case "no_date":
      return { text: "дата обновления неизвестна", tone: "warn" };
    default:
      return null;
  }
}

/** Значок статуса поиска работы рядом со свежестью (когда резюме свежее и HH статус сообщил): «Активно ищет работу» — зелёный, остальные — нейтральные. */
export function jobStatusBadge(freshness: Freshness | string | null | undefined, status: string | null | undefined): Badge | null {
  if (freshness !== "fresh" || !status) return null;
  return { text: jobStatusLabel(status)!, tone: status === "active_search" ? "ok" : "neutral" };
}
