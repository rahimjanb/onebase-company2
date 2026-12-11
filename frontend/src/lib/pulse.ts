/**
 * «Пульс компании» (API /api/analytik/pulse): события дня по всем отделам — карусель в сайдбаре и страница «Аналитик → Пульс компании».
 * Цифры и тексты считает сервер; здесь — типы, порядок, фильтры и подписи времени (без React — проверяются node --test).
 */

export type PulseLevel = "critical" | "warning" | "good" | "info";

export type PulseVizPoint = { label: string; value: number; text?: string | null };
export type PulseVizValue = { value: number; text: string; label?: string | null };
export type PulseVizDots = { label: string; total: number; marked: number; icon: string; tone: PulseLevel };

/** Инфографика события: заполнены только поля своего типа. Нет или неизвестный тип — экран рисует крупную цифру события. */
export type PulseViz = {
  type: "trend_bars" | "compare_bars" | "compare_columns" | "waffle" | "ring" | "streak" | "people" | "segments" | "ranking" | string;
  points?: PulseVizPoint[] | null;
  unit?: string | null;
  prev?: PulseVizValue | null;
  curr?: PulseVizValue | null;
  delta?: string | null;
  dots?: PulseVizDots[] | null;
  note?: string | null;
  total?: number | null;
  marked?: number | null;
  caption?: string | null;
  badge?: string | null;
  percent?: number | null;
  prevPercent?: number | null;
  days?: string[] | null;
  count?: number | null;
  done?: number | null;
  near?: number | null;
  segmentSize?: number | null;
  headline?: string | null;
  legend?: string[] | null;
  items?: PulseVizPoint[] | null;
  footer?: string | null;
};

export type PulseEvent = {
  id: string;
  key: string;
  level: PulseLevel;
  department: string;
  departmentName: string;
  scope?: string | null;
  departmentIcon: string;
  title: string;
  metric: { value: string; delta?: string | null; deltaTone?: PulseLevel | null };
  description: string;
  reasons: string[];
  action?: { label: string; href: string } | null;
  viz?: PulseViz | null;
  occurredAt: string;
  isHero: boolean;
  /** Новость (впервые, изменилась, вернулась); false — то же, что было вчера. */
  fresh: boolean;
  /** Какой день подряд событие в пульсе. */
  streak: number;
  /** Добавлено в течение дня (новый критичный риск). */
  urgent: boolean;
  score: number;
  taskDepartment?: string | null;
};

export type PulsePlanItem = { text: string; eventId?: string | null };

export type PulseCounts = { critical: number; warning: number; good: number; info: number; total: number };

export type PulseView = {
  id: string;
  date: string;
  dataDay: string;
  label: string;
  dataLabel: string;
  generatedAt: string;
  trigger: string;
  summary: string;
  aiWritten: boolean;
  summaryByAi: boolean;
  aiNote?: string | null;
  counts: PulseCounts;
  events: PulseEvent[];
  plan: PulsePlanItem[];
  prev?: string | null;
  next?: string | null;
  partial: boolean;
  canRebuild: boolean;
  canSend: boolean;
  notes: string[];
};

export type PulseFeed = { id: string; date: string; label: string; generatedAt: string; total: number; hasCritical: boolean; aiWritten: boolean; events: PulseEvent[] };

export type PulseChat = { id: string; title: string; type: string };

export const LEVELS: PulseLevel[] = ["critical", "warning", "good", "info"];

export const LEVEL_LABEL: Record<PulseLevel, string> = { critical: "Критично", warning: "Внимание", good: "Хорошо", info: "Инфо" };

const RANK: Record<PulseLevel, number> = { critical: 4, warning: 3, good: 2, info: 1 };

export const levelRank = (level: string) => RANK[level as PulseLevel] ?? 1;

/** Отделы в порядке чипов (как на сервере). */
export const DEPARTMENTS: { code: string; name: string }[] = [
  { code: "sales", name: "Продажи" },
  { code: "production", name: "Производство" },
  { code: "warehouse", name: "Склад и снабжение" },
  { code: "hr", name: "HR" },
  { code: "finance", name: "Финансы" },
  { code: "tasks", name: "Задачи" },
];

export type PulseSort = "important" | "new";

/** Порядок «сначала важные»: critical → warning → good → info; внутри — срочные, новые, по весу. «Сначала новые» — по времени события. */
export function sortEvents(events: PulseEvent[], sort: PulseSort = "important"): PulseEvent[] {
  const list = [...events];
  if (sort === "new") {
    return list.sort((a, b) => Number(b.fresh) - Number(a.fresh) || Date.parse(b.occurredAt) - Date.parse(a.occurredAt) || levelRank(b.level) - levelRank(a.level));
  }
  return list.sort(
    (a, b) => levelRank(b.level) - levelRank(a.level) || Number(b.urgent) - Number(a.urgent) || Number(b.fresh) - Number(a.fresh) || b.score - a.score,
  );
}

/** Фильтр страницы: отдел (null — все) и уровень (null — все). Главное событие показывается отдельно — в списке его нет. */
export function filterEvents(events: PulseEvent[], department: string | null, level: PulseLevel | null): PulseEvent[] {
  return events.filter((e) => (department === null || e.department === department) && (level === null || e.level === level));
}

/** Число событий по отделам — для чипов (только отделы, где события есть, в порядке DEPARTMENTS; неизвестные — в конце). */
export function departmentCounts(events: PulseEvent[]): { code: string; name: string; count: number }[] {
  const counts = new Map<string, { name: string; count: number }>();
  for (const e of events) {
    const row = counts.get(e.department) ?? { name: e.departmentName, count: 0 };
    row.count += 1;
    counts.set(e.department, row);
  }
  const known = DEPARTMENTS.filter((d) => counts.has(d.code)).map((d) => ({ code: d.code, name: counts.get(d.code)!.name, count: counts.get(d.code)!.count }));
  const other = [...counts.entries()].filter(([code]) => !DEPARTMENTS.some((d) => d.code === code)).map(([code, v]) => ({ code, ...v }));
  return [...known, ...other];
}

/** Счётчики уровней по списку событий. */
export function levelCounts(events: PulseEvent[]): PulseCounts {
  const c = { critical: 0, warning: 0, good: 0, info: 0, total: events.length };
  for (const e of events) c[e.level] += 1;
  return c;
}

/** Ташкент (UTC+5) — день и время события для подписи. */
function tashkent(iso: string): { day: string; time: string } {
  const d = new Date(Date.parse(iso) + 5 * 3600_000);
  const day = d.toISOString().slice(0, 10);
  return { day, time: d.toISOString().slice(11, 16) };
}

/** Подпись времени события: «сегодня, 08:00», «вчера, 17:40», иначе «05.12, 08:00». now — сейчас (ISO), для проверки. */
export function whenLabel(iso: string, now: string = new Date().toISOString()): { kind: "today" | "yesterday" | "date"; time: string; date: string } {
  const at = tashkent(iso);
  const today = tashkent(now).day;
  const yesterday = new Date(Date.parse(`${today}T00:00:00Z`) - 86_400_000).toISOString().slice(0, 10);
  const date = `${at.day.slice(8, 10)}.${at.day.slice(5, 7)}`;
  return { kind: at.day === today ? "today" : at.day === yesterday ? "yesterday" : "date", time: at.time, date };
}

/** Форма слова после числа: 1 событие, 2 события, 5 событий → "one" | "few" | "many". */
export function pluralForm(n: number): "one" | "few" | "many" {
  const mod10 = Math.abs(n) % 10;
  const mod100 = Math.abs(n) % 100;
  if (mod100 >= 11 && mod100 <= 14) return "many";
  if (mod10 === 1) return "one";
  return mod10 >= 2 && mod10 <= 4 ? "few" : "many";
}

/** Следующий слайд карусели по кругу (шаг ±1). */
export const nextIndex = (index: number, count: number, step = 1) => (count <= 0 ? 0 : (((index + step) % count) + count) % count);

/** Вопрос AI-аналитику «Обсудить с AI»: день, «день в двух словах» и события (не длиннее limit символов). */
export function discussQuestion(view: Pick<PulseView, "label" | "dataLabel" | "summary" | "events">, limit = 1800): string {
  const head = `Разбери «Пульс компании» за ${view.label} (данные за ${view.dataLabel}). Кратко: ${view.summary}`;
  const lines: string[] = [];
  let length = head.length + 60;
  for (const [i, e] of view.events.entries()) {
    const line = `${i + 1}) ${LEVEL_LABEL[e.level]} · ${e.departmentName}: ${e.title} — ${e.metric.value}${e.metric.delta ? ` (${e.metric.delta})` : ""}`;
    if (length + line.length > limit) break;
    lines.push(line);
    length += line.length + 1;
  }
  return `${head}\nСобытия:\n${lines.join("\n")}\nЧто из этого важнее всего и что сделать сегодня? Проверь причины по данным.`;
}

/** Отдел задачи для события: отдел события, если в нём можно создавать задачи, иначе — свой отдел пользователя, иначе первый доступный. */
export function taskDepartmentFor(event: Pick<PulseEvent, "taskDepartment"> | null, creatable: { code: string; isMine: boolean }[]): string | null {
  if (event?.taskDepartment && creatable.some((d) => d.code === event.taskDepartment)) return event.taskDepartment;
  return creatable.find((d) => d.isMine)?.code ?? creatable[0]?.code ?? null;
}
