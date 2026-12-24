// КП в сделке (карточка сделки → «КП по сделке» и «История по сделке»): общая лента истории и текст событий КП. Без React — проверяется
// node --test src/lib/deal-quotes.test.mjs.
import type { ActivityRow } from "./crm.ts";
import type { DealQuoteEvent, DealQuoteEventKind } from "./quotes.ts";

export type TimelineItem = { type: "activity"; key: string; activity: ActivityRow } | { type: "quote"; key: string; event: DealQuoteEvent };

/** День события по Ташкенту (UTC+5), YYYY-MM-DD. */
export const eventDay = (iso: string) => new Date(Date.parse(iso) + 5 * 3600_000).toISOString().slice(0, 10);

/** Время события по Ташкенту, «14:05». */
export const eventTime = (iso: string) => new Date(Date.parse(iso) + 5 * 3600_000).toISOString().slice(11, 16);

/**
 * История сделки одной лентой: записи о контактах (у них только дата) и события КП (с временем), новые — выше. В один день события КП —
 * над записями: у них есть время, у записей — нет; порядок записей внутри дня — как пришёл с сервера.
 */
export function dealTimeline(activities: ActivityRow[], events: DealQuoteEvent[]): TimelineItem[] {
  const items = [
    ...events.map((event, i) => ({ item: { type: "quote", key: `q-${event.quoteId}-${event.kind}-${event.at}`, event } as TimelineItem, day: eventDay(event.at), at: event.at, i })),
    ...activities.map((activity, i) => ({ item: { type: "activity", key: `a-${activity.id}`, activity } as TimelineItem, day: activity.date, at: "", i: events.length + i })),
  ];
  items.sort((a, b) => (a.day !== b.day ? (a.day < b.day ? 1 : -1) : a.at !== b.at ? (a.at < b.at ? 1 : -1) : a.i - b.i));
  return items.map((x) => x.item);
}

/** Что случилось с КП — ключ перевода с {n} (номер КП); у копии — с {m} (номер исходного КП). */
export function eventTitle(e: DealQuoteEvent): { key: string; params: Record<string, string> } {
  const n = e.number;
  const keys: Record<DealQuoteEventKind, string> = {
    created: "КП № {n} создано",
    sent: "КП № {n} выставлено клиенту",
    accepted: "Клиент принял КП № {n}",
    rejected: "Клиент отказался от КП № {n}",
    draft: "КП № {n} возвращено в черновик",
    cancelled: "КП № {n} отменено",
    updated: "КП № {n} исправлено",
    linked: "КП № {n} привязано к сделке",
    unlinked: "КП № {n} отвязано от сделки",
  };
  if (e.kind === "created" && e.reason) return { key: "КП № {n} создано копией КП № {m}", params: { n, m: e.reason } };
  return { key: keys[e.kind] ?? "КП № {n}", params: { n } };
}

/** Причины по умолчанию из журнала КП — в истории не повторяются (заголовок говорит то же). */
const plainReasons = new Set(["Выставлено клиенту", "Клиент принял КП"]);

/**
 * Причина под событием: отказ, возврат в черновик, отмена, исправление — всегда; выставление и «принято» — если написали свою; привязка
 * и отвязка — только перенос между сделками («Перенесено из сделки … в сделку …»): иначе заголовок говорит то же; у создания — нет.
 */
export function eventReason(e: DealQuoteEvent): string | null {
  const reason = e.reason?.trim() || null;
  if (!reason) return null;
  switch (e.kind) {
    case "rejected":
    case "draft":
    case "cancelled":
    case "updated":
      return reason;
    case "sent":
    case "accepted":
      return plainReasons.has(reason) ? null : reason;
    case "linked":
    case "unlinked":
      return reason.startsWith("Перенесено") ? reason : null;
    default:
      return null;
  }
}

const movePattern = /^Перенесено из сделки «(.*)» в сделку «(.*)»$/s;

/** Перенос КП между сделками (журнал пишет его по-русски): откуда и куда — чтобы показать на языке интерфейса; не перенос — null. */
export function eventMove(e: DealQuoteEvent): { a: string; b: string } | null {
  if (e.kind !== "linked" && e.kind !== "unlinked") return null;
  const m = movePattern.exec(e.reason?.trim() ?? "");
  return m ? { a: m[1], b: m[2] } : null;
}

/** Оттенок события: принято — хорошо, отказ и отмена — плохо, остальное — нейтрально. */
export const eventTone = (kind: DealQuoteEventKind): "ok" | "bad" | "plain" => (kind === "accepted" ? "ok" : kind === "rejected" || kind === "cancelled" ? "bad" : "plain");
