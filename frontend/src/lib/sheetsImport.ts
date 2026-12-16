/** Перенос из Google-таблиц (POST /api/crm/sheets-import/preview, /apply; GET …/runs): типы ответа и чистые функции экрана. */

export type SheetsImportKind = "Crm" | "Parts";

export type SheetsImportSection = {
  code: string;
  title: string;
  sheet: string;
  rows: number;
  new: number;
  changed: number;
  same: number;
  matched: number;
  skipped: number;
};

export type SheetsImportIssue = { sheet: string; row: number; text: string };

export type SheetsImportTotals = {
  clients: number;
  sales: number;
  repairs: number;
  products: number;
  errors: number;
  duplicates: number;
  unmatched: number;
};

export type SheetsImportStockLine = {
  name: string;
  category: string;
  unit: string;
  sheet: number;
  soldAfter: number;
  opening: number;
  unitCost: number | null;
  action: string;
};

export type SheetsImportResult = {
  runId: string | null;
  applied: boolean;
  kind: SheetsImportKind;
  fileName: string;
  fileHash: string;
  at: string;
  actor: string | null;
  totals: SheetsImportTotals;
  sections: SheetsImportSection[];
  errors: SheetsImportIssue[];
  duplicates: SheetsImportIssue[];
  unmatched: SheetsImportIssue[];
  missing: SheetsImportIssue[];
  warnings: SheetsImportIssue[];
  notes: SheetsImportIssue[];
  stock: SheetsImportStockLine[];
};

export type SheetsImportRun = { id: string; at: string; kind: SheetsImportKind; fileName: string; actor: string | null; totals: SheetsImportTotals };

export const kindLabels: Record<SheetsImportKind, string> = { Crm: "Таблица CRM", Parts: "Каталог запчастей" };

/** Плитки итогов: что найдено в файле и сколько проблем — по ТЗ на экране предпросмотра. Каталог — только детали и ошибки. */
export function totalsTiles(totals: SheetsImportTotals, kind: SheetsImportKind): { key: keyof SheetsImportTotals; label: string; value: number; tone: "plain" | "bad" | "warn" }[] {
  const tiles: { key: keyof SheetsImportTotals; label: string; tone: "plain" | "bad" | "warn" }[] =
    kind === "Parts"
      ? [
          { key: "products", label: "Деталей в каталоге", tone: "plain" },
          { key: "errors", label: "Ошибок", tone: "bad" },
        ]
      : [
          { key: "clients", label: "Клиентов", tone: "plain" },
          { key: "sales", label: "Продаж", tone: "plain" },
          { key: "repairs", label: "Ремонтов и работ сервиса", tone: "plain" },
          { key: "products", label: "Товаров на складе", tone: "plain" },
          { key: "errors", label: "Ошибок", tone: "bad" },
          { key: "duplicates", label: "Возможных дублей", tone: "warn" },
          { key: "unmatched", label: "Не удалось сопоставить", tone: "warn" },
        ];
  return tiles.map((tile) => ({ ...tile, value: totals[tile.key], tone: tile.tone !== "plain" && totals[tile.key] === 0 ? "plain" : tile.tone }));
}

/** Списки отчёта по порядку важности: ключ ответа, заголовок, раскрыт ли сразу. */
export const issueLists: { key: "errors" | "duplicates" | "unmatched" | "missing" | "warnings" | "notes"; title: string; open: boolean }[] = [
  { key: "errors", title: "Ошибки — строки не перенесены", open: true },
  { key: "unmatched", title: "Не удалось сопоставить", open: true },
  { key: "duplicates", title: "Возможные дубли", open: true },
  { key: "missing", title: "Перенесено раньше, но в файле этих строк больше нет", open: true },
  { key: "warnings", title: "Проверьте", open: false },
  { key: "notes", title: "Пояснения", open: false },
];

/** Где строка: «Клиенты, стр. 18»; лист целиком — «Клиенты»; без листа — пусто. */
export function issuePlace(issue: SheetsImportIssue, t: (s: string, p?: Record<string, string | number>) => string = (s, p) => fill(s, p)): string {
  if (!issue.sheet) return "";
  return issue.row > 0 ? t("{sheet}, стр. {row}", { sheet: issue.sheet, row: issue.row }) : issue.sheet;
}

/** Записать можно только предпросмотр, в котором что-то нашлось (пустой результат — нечего писать). */
export function canApply(result: SheetsImportResult): boolean {
  return !result.applied && result.sections.some((s) => s.rows > 0);
}

/** Сколько изменится: новых, исправленных и найденных в OneBase строк по всем разделам. */
export function changeCount(result: Pick<SheetsImportResult, "sections">): { created: number; changed: number; matched: number; same: number; skipped: number } {
  return result.sections.reduce(
    (a, s) => ({ created: a.created + s.new, changed: a.changed + s.changed, matched: a.matched + s.matched, same: a.same + s.same, skipped: a.skipped + s.skipped }),
    { created: 0, changed: 0, matched: 0, same: 0, skipped: 0 },
  );
}

/** Число в отчёте: «1 243 200», дробные — до 3 знаков. */
export const num = (value: number) => value.toLocaleString("ru-RU", { maximumFractionDigits: 3 });

function fill(text: string, params?: Record<string, string | number>): string {
  return params ? text.replace(/\{(\w+)\}/g, (m, k: string) => (k in params ? String(params[k]) : m)) : text;
}
