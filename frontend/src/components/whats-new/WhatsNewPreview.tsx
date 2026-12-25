"use client";

import {
  Activity,
  Award,
  TriangleAlert,
  ChartColumn,
  Factory,
  FileSpreadsheet,
  HeartPulse,
  RefreshCw,
  TrendingUp,
  Truck,
  CalendarDays,
  Clock,
  ListChecks,
  ChartLine,
  Flag,
  Gift,
  Image as ImageIcon,
  Layers,
  LayoutGrid,
  Lock,
  MapPin,
  Maximize2,
  Moon,
  Repeat,
  Route,
  Send,
  Shapes,
  Store,
  Target,
  Users,
  Wallet,
  FileText,
  Package,
  History,
  Building2,
  Download,
  Printer,
  Ban,
  ShieldCheck,
  Undo2,
  TrendingDown,
  KanbanSquare,
  Plus,
  Receipt,
  ArrowRight,
  Check,
  Wrench,
  Banknote,
  Upload,
  Workflow,
  CircleCheck,
  CircleDot,
  Circle,
  UserRound,
  Bell,
  Landmark,
  Zap,
  UserCog,
  ReceiptText,
  Handshake,
  Paperclip,
  Link2,
  FileInput,
  HandCoins,
  Percent,
  Warehouse,
  PackageCheck,
  ClipboardList,
  BookCheck,
  Boxes,
  ShieldPlus,
  type LucideIcon,
} from "lucide-react";
import { Fragment } from "react";
import { useT } from "@/i18n/client";
import type { WhatsNewColor, WhatsNewIcon } from "@/lib/whats-new";

export const STEP_ICON: Record<WhatsNewIcon, LucideIcon> = {
  battle: Flag,
  salesData: Layers,
  agentDay: Route,
  assortment: LayoutGrid,
  forecast: ChartLine,
  recipients: Send,
  shipments: Truck,
  skuDmp: ChartColumn,
  outstock: Activity,
  agentsKpi: TriangleAlert,
  pulse: HeartPulse,
  weeklyPdf: FileText,
  stockSale: Package,
  corrections: History,
  quotes: FileText,
  quoteSettings: Building2,
  sheetsImport: FileSpreadsheet,
  homeOverview: LayoutGrid,
  dealsBoard: KanbanSquare,
  saleLines: Receipt,
  quoteUnits: FileText,
  serviceCycle: Wrench,
  goodsStock: Package,
  process: Workflow,
  payments: Wallet,
  procurementSetup: Workflow,
  roles: UserCog,
  financeAgent: ReceiptText,
  dealScheme: Handshake,
  dealFiles: Paperclip,
  dealQuotes: Link2,
  quoteInvoice: FileInput,
  supplierPayments: HandCoins,
  warehouse: Warehouse,
  goodsOrders: PackageCheck,
  goodsUnrecorded: BookCheck,
  goodsSales: FileSpreadsheet,
};

/** Цвет шага: текст и мягкий фон метки, переменная для свечения превью. */
export const COLOR: Record<WhatsNewColor, { text: string; soft: string; dot: string; border: string; glow: string }> = {
  violet: { text: "text-violet", soft: "bg-violet/15", dot: "bg-violet", border: "border-violet/60", glow: "var(--color-violet)" },
  accent: { text: "text-accent", soft: "bg-accent/15", dot: "bg-accent", border: "border-accent/60", glow: "var(--color-accent)" },
  ok: { text: "text-ok", soft: "bg-ok/15", dot: "bg-ok", border: "border-ok/60", glow: "var(--color-ok)" },
  warn: { text: "text-warn", soft: "bg-warn/15", dot: "bg-warn", border: "border-warn/60", glow: "var(--color-warn)" },
  cyan: { text: "text-accent-light", soft: "bg-accent-light/15", dot: "bg-accent-light", border: "border-accent-light/60", glow: "var(--color-accent-light)" },
};

/** Плашка без текста — место строки или числа: превью ничего не показывает из данных. */
function Line({ w, className = "" }: { w: string; className?: string }) {
  return <span aria-hidden className={`block h-2 rounded-full bg-line-strong ${className}`} style={{ width: w }} />;
}

function Chip({ icon: Icon, children, tone = "text-ink-2" }: { icon?: LucideIcon; children: React.ReactNode; tone?: string }) {
  return (
    <span className="inline-flex shrink-0 items-center gap-1.5 rounded-lg border border-line bg-muted px-2.5 py-1.5 text-[12px] font-medium text-ink-2 max-md:px-2 max-md:text-[11px]">
      {Icon && <Icon aria-hidden className={`size-[14px] ${tone}`} />}
      {children}
    </span>
  );
}

function Card({ icon: Icon, color, title, badge, children }: { icon: LucideIcon; color: WhatsNewColor; title: string; badge?: string; children: React.ReactNode }) {
  const c = COLOR[color];
  return (
    <div className="w-full max-w-[460px] rounded-[14px] border border-line-strong bg-surface-solid p-4 text-left shadow-[0_16px_40px_rgb(0_0_0/0.28)] max-md:max-w-[340px] max-md:p-3.5">
      <div className="flex items-center gap-2">
        <Icon aria-hidden className={`size-[17px] shrink-0 ${c.text}`} />
        <span className="min-w-0 flex-1 truncate text-[14px] font-semibold text-ink">{title}</span>
        {badge && (
          <span className={`inline-flex shrink-0 items-center gap-1.5 rounded-full px-2 py-0.5 text-[11px] font-semibold ${c.soft} ${c.text}`}>
            <span aria-hidden className={`size-1.5 rounded-full ${c.dot}`} />
            {badge}
          </span>
        )}
      </div>
      <div className="mt-3 flex flex-col gap-2.5">{children}</div>
    </div>
  );
}

/** Схема раздела над текстом шага: подписи разделов и формы, без имён и чисел (в 1Base нет выдуманных данных). */
export function WhatsNewPreview({ icon, color }: { icon: WhatsNewIcon; color: WhatsNewColor }) {
  const t = useT();
  const c = COLOR[color];
  switch (icon) {
    case "battle":
      return (
        <Card icon={Flag} color={color} title={t("Маршрут дня")} badge="RU · UZ">
          {[
            { goal: t("Могул"), icon: Moon, w: "52%" },
            { goal: "Twizos", icon: Gift, w: "40%" },
            { goal: t("Стойка"), icon: Store, w: "60%" },
          ].map((row) => (
            <div key={row.goal} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <span aria-hidden className="grid size-6 shrink-0 place-items-center rounded-full bg-line-strong/70">
                <MapPin className="size-3 text-ink-3" />
              </span>
              <Line w={row.w} className="flex-1" />
              <span className={`inline-flex shrink-0 items-center gap-1.5 rounded-full px-2 py-0.5 text-[11px] font-semibold ${c.soft} ${c.text}`}>
                <row.icon aria-hidden className="size-3" />
                {row.goal}
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Wallet} tone={c.text}>{t("Кешбек Могул")}</Chip>
            <Chip icon={Wallet} tone={c.text}>{t("Кешбек Twizos")}</Chip>
          </div>
        </Card>
      );
    case "salesData":
      return (
        <Card icon={Layers} color={color} title={t("Из чего складывается объём")} badge="Linko">
          {[
            { name: "Придзел", w: "72%" },
            { name: "Помадка", w: "54%" },
            { name: "Cripzel", w: "30%", own: true },
          ].map((row) => (
            <div key={row.name} className="flex items-center gap-3">
              <span className="flex w-[112px] shrink-0 items-center gap-1.5 truncate text-[12px] text-ink-2 max-md:w-[96px] max-md:text-[11px]">
                {row.name}
                {row.own && <span className={`rounded-full px-1.5 text-[10px] font-semibold ${c.soft} ${c.text}`}>{t("отдельно")}</span>}
              </span>
              <span className="relative h-1.5 flex-1 rounded-full bg-line-strong">
                <span aria-hidden className={`absolute inset-y-0 left-0 rounded-full ${c.dot}`} style={{ width: row.w }} />
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Target} tone={c.text}>{t("План АКБ")}</Chip>
            <Chip icon={Lock} tone={c.text}>{t("Бронь — подтверждённые")}</Chip>
          </div>
        </Card>
      );
    case "agentDay":
      return (
        <Card icon={Route} color={color} title={t("День ТП")}>
          <ol className="flex flex-col">
            {[
              { status: t("визит"), tone: "bg-ok/15 text-ok", w: "50%" },
              { status: t("визит"), tone: "bg-ok/15 text-ok", w: "38%" },
              { status: t("не посетил"), tone: "bg-bad/15 text-bad", w: "56%" },
              { status: t("заказ без визита"), tone: "bg-warn/15 text-warn", w: "44%" },
            ].map((row, i, rows) => (
              <li key={i} className="relative flex items-center gap-3 py-1.5">
                {i < rows.length - 1 && <span aria-hidden className="absolute left-[11px] top-[calc(50%+12px)] h-[calc(100%-12px)] w-px bg-line-strong" />}
                <span aria-hidden className={`grid size-6 shrink-0 place-items-center rounded-full border text-[11px] font-semibold ${i === 0 ? `${c.border} ${c.soft} ${c.text}` : "border-line-strong text-ink-3"}`}>
                  {i + 1}
                </span>
                <Line w={row.w} className="flex-1" />
                <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.tone}`}>{row.status}</span>
              </li>
            ))}
          </ol>
          <span className="flex items-center gap-1.5 text-[12px] text-ink-3 max-md:text-[11px]">
            <Repeat aria-hidden className="size-3.5" />
            {t("Какой визит после прошлого заказа")}
          </span>
        </Card>
      );
    case "assortment":
      return (
        <Card icon={LayoutGrid} color={color} title={t("Категория")}>
          <div className="flex w-fit rounded-lg border border-line bg-muted p-0.5 text-[11px] font-medium">
            <span className="rounded-md px-2.5 py-1 text-ink-3">{t("Таблица")}</span>
            <span className={`rounded-md px-2.5 py-1 ${c.soft} ${c.text}`}>{t("Карточки")}</span>
          </div>
          <div className="grid grid-cols-3 gap-2">
            {["62%", "48%", "56%"].map((w, i) => (
              <span key={i} className="flex flex-col gap-1.5 rounded-[10px] border border-line p-1.5">
                <span aria-hidden className="grid h-14 place-items-center rounded-md bg-line-strong/50 max-md:h-12">
                  <ImageIcon className="size-5 text-ink-3" />
                </span>
                <Line w={w} />
                <Line w="34%" className="opacity-60" />
              </span>
            ))}
          </div>
          <span className="flex items-center gap-1.5 text-[12px] text-ink-3 max-md:text-[11px]">
            <Maximize2 aria-hidden className="size-3.5" />
            {t("Фото на весь экран по нажатию")}
          </span>
        </Card>
      );
    case "forecast":
      return (
        <Card icon={ChartLine} color={color} title={t("Прогноз")} badge="P10 · P50 · P90">
          <svg viewBox="0 0 300 96" className="h-[104px] w-full max-md:h-[84px]" role="presentation" aria-hidden>
            {[24, 48, 72].map((y) => (
              <line key={y} x1="0" x2="300" y1={y} y2={y} stroke="var(--color-line)" strokeWidth="1" />
            ))}
            <path d="M170 52 L200 40 L230 44 L260 30 L300 34 L300 70 L260 66 L230 74 L200 66 L170 58 Z" fill={c.glow} opacity="0.2" />
            <path d="M0 70 L30 62 L60 66 L90 54 L120 58 L150 48 L170 55" fill="none" stroke="var(--color-ink-3)" strokeWidth="2" strokeLinejoin="round" strokeLinecap="round" />
            <path d="M170 55 L200 53 L230 59 L260 48 L300 52" fill="none" stroke={c.glow} strokeWidth="2" strokeDasharray="5 4" strokeLinejoin="round" strokeLinecap="round" />
            <line x1="170" x2="170" y1="8" y2="92" stroke="var(--color-line-strong)" strokeWidth="1.5" />
          </svg>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={CalendarDays} tone={c.text}>{t("Сегодня")}</Chip>
            <Chip icon={Target} tone={c.text}>{t("Точность прошлых месяцев")}</Chip>
          </div>
        </Card>
      );
    case "recipients":
      return (
        <Card icon={Send} color={color} title={t("Получатели")}>
          {[
            { on: [1, 1, 0, 1], off: false },
            { on: [1, 0, 1, 1], off: false },
            { on: [0, 0, 0, 0], off: true },
          ].map((row, i) => (
            <div key={i} className={`flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2 ${row.off ? "opacity-70" : ""}`}>
              <span aria-hidden className="grid size-7 shrink-0 place-items-center rounded-full bg-line-strong/70">
                <Users className="size-3.5 text-ink-3" />
              </span>
              <Line w="34%" className="flex-1" />
              {row.off ? (
                <span className="shrink-0 rounded-full bg-warn/15 px-2 py-0.5 text-[11px] font-semibold text-warn">{t("Нет чата")}</span>
              ) : (
                <span aria-hidden className="flex shrink-0 gap-1">
                  {row.on.map((on, j) => (
                    <span key={j} className={`size-3.5 rounded-[4px] ${on ? c.dot : "border border-line-strong"}`} />
                  ))}
                </span>
              )}
            </div>
          ))}
          <span className="flex items-center gap-1.5 text-[12px] text-ink-3 max-md:text-[11px]">
            <Shapes aria-hidden className="size-3.5" />
            {t("Итоги дня по категориям")}
          </span>
        </Card>
      );
    case "shipments": {
      // Клетки календаря: факт — зелёная, рейс по графику — серая, сорвался — красная.
      const cell = { fact: "bg-ok/35", plan: "bg-line-strong", missed: "bg-bad/30", none: "bg-muted" } as const;
      const rows: { w: string; cells: (keyof typeof cell)[] }[] = [
        { w: "70%", cells: ["fact", "none", "plan", "none", "plan", "none"] },
        { w: "54%", cells: ["missed", "none", "none", "plan", "none", "plan"] },
        { w: "62%", cells: ["none", "fact", "none", "plan", "none", "none"] },
      ];
      return (
        <Card icon={Truck} color={color} title={t("Календарь отгрузок")}>
          {rows.map((row, i) => (
            <div key={i} className="flex items-center gap-3">
              <span className="w-[84px] shrink-0 max-md:w-[64px]">
                <Line w={row.w} />
              </span>
              <span aria-hidden className="grid flex-1 grid-cols-6 gap-1">
                {row.cells.map((k, j) => (
                  <span key={j} className={`h-5 rounded-[5px] ${cell[k]}`} />
                ))}
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={FileSpreadsheet} tone={c.text}>{t("Акт Excel")}</Chip>
            <Chip icon={Factory} tone={c.text}>{t("Нужно произвести")}</Chip>
          </div>
        </Card>
      );
    }
    case "skuDmp":
      return (
        <Card icon={ChartColumn} color={color} title={t("Динамика по месяцам")}>
          <svg viewBox="0 0 300 96" className="h-[104px] w-full max-md:h-[84px]" role="presentation" aria-hidden>
            {[24, 48, 72].map((y) => (
              <line key={y} x1="0" x2="300" y1={y} y2={y} stroke="var(--color-line)" strokeWidth="1" />
            ))}
            {[54, 62, 48, 70, 76, 40].map((h, i) => (
              <rect
                key={i}
                x={12 + i * 48}
                y={92 - h}
                width="30"
                height={h}
                rx="4"
                fill={c.glow}
                opacity={i === 5 ? 0.35 : 0.85}
                strokeDasharray={i === 5 ? "4 3" : undefined}
                stroke={i === 5 ? c.glow : undefined}
              />
            ))}
          </svg>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={TrendingUp} tone={c.text}>{t("К прош. периоду")}</Chip>
            <Chip icon={Route} tone={c.text}>{t("ДМП на маршруте")}</Chip>
          </div>
        </Card>
      );
    case "outstock":
      return (
        <Card icon={Activity} color={color} title={t("Аутсток")} badge={t("меньше 10 кг")}>
          {[
            [1, 1, 0, 0, 1, 1, 1, 0, 1, 1, 1, 1],
            [1, 1, 1, 1, 0, 0, 0, 1, 1, 1, 0, 1],
          ].map((days, i) => (
            <div key={i} className="flex items-center gap-3">
              <span className="w-[84px] shrink-0 max-md:w-[64px]">
                <Line w={i ? "60%" : "78%"} />
              </span>
              <span aria-hidden className="grid flex-1 grid-cols-12 gap-[3px]">
                {days.map((on, j) => (
                  <span key={j} className={`h-4 rounded-[4px] ${on ? "bg-line-strong" : "bg-bad/35"}`} />
                ))}
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Factory} tone={c.text}>{t("Завод")}</Chip>
            <Chip icon={Store} tone={c.text}>{t("Дилер")}</Chip>
            <Chip icon={Clock} tone={c.text}>{t("Утренний снимок")}</Chip>
          </div>
        </Card>
      );
    case "agentsKpi":
      return (
        <Card icon={TriangleAlert} color={color} title={t("Проблемные агенты")}>
          {[
            { flag: t("Заказов больше визитов"), tone: "bg-bad/15 text-bad", w: "40%" },
            { flag: t("Узкий ассортимент"), tone: "bg-warn/15 text-warn", w: "52%" },
          ].map((row) => (
            <div key={row.flag} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
              <span aria-hidden className="grid size-6 shrink-0 place-items-center rounded-full bg-line-strong/70">
                <Users className="size-3 text-ink-3" />
              </span>
              <Line w={row.w} className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.tone}`}>{row.flag}</span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Award} tone={c.text}>KPI</Chip>
          </div>
        </Card>
      );
    case "weeklyPdf":
      return (
        <Card icon={FileText} color={color} title={t("Недельный отчёт РОП")} badge={t("10 страниц")}>
          <div className="flex gap-2">
            {[0, 1, 2, 3, 4].map((i) => (
              <span key={i} aria-hidden className="flex aspect-[1.4] min-w-0 flex-1 flex-col gap-1 rounded-md border border-line bg-muted p-1.5">
                <span className={`h-1.5 w-3/5 rounded-full ${i === 0 ? c.dot : "bg-line-strong"}`} />
                <span className="h-1 w-full rounded-full bg-line-strong opacity-70" />
                <span className="h-1 w-4/5 rounded-full bg-line-strong opacity-70" />
                <span className="mt-auto flex items-end gap-0.5">
                  {[40, 70, 55].map((h, k) => (
                    <span key={k} className="flex-1 rounded-t-[2px] bg-line-strong" style={{ height: `${h / 8}px` }} />
                  ))}
                </span>
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={MapPin} tone={c.text}>{t("Регионы и СВР")}</Chip>
            <Chip icon={Store} tone={c.text}>{t("ДМП")}</Chip>
            <Chip icon={Target} tone={c.text}>{t("Цели")}</Chip>
          </div>
        </Card>
      );
    case "stockSale":
      // Форма отгрузки: позиции склада с доступным остатком; последней не хватает — продажа не проводится.
      return (
        <Card icon={Package} color={color} title={t("Новая отгрузка")} badge="SL-…">
          {[
            { w: "58%", ok: true },
            { w: "44%", ok: true },
            { w: "50%", ok: false },
          ].map((row, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <span aria-hidden className="grid size-6 shrink-0 place-items-center rounded-md bg-line-strong/70">
                <Package className="size-3 text-ink-3" />
              </span>
              <Line w={row.w} className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.ok ? "bg-ok/15 text-ok" : "bg-bad/15 text-bad"}`}>
                {row.ok ? t("доступно") : t("не хватает")}
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={ShieldCheck} tone={c.text}>{t("Одна операция")}</Chip>
            <Chip icon={Lock} tone={c.text}>{t("Без минуса")}</Chip>
          </div>
        </Card>
      );
    case "corrections":
      // Журнал исправлений: было (зачёркнуто) → стало, причина; отмена со сторно.
      return (
        <Card icon={History} color={color} title={t("Журнал исправлений")} badge={t("с причиной")}>
          {[0, 1].map((i) => (
            <div key={i} className="flex flex-col gap-1.5 rounded-[10px] bg-muted px-3 py-2">
              <span className="flex items-center gap-2">
                <span className="w-12 shrink-0 text-[11px] text-ink-3">{t("Было")}</span>
                <span aria-hidden className="relative block h-2 rounded-full bg-line-strong opacity-60" style={{ width: i ? "36%" : "48%" }}>
                  <span className="absolute inset-x-0 top-1/2 h-px bg-ink-3" />
                </span>
              </span>
              <span className="flex items-center gap-2">
                <span className={`w-12 shrink-0 text-[11px] font-semibold ${c.text}`}>{t("Стало")}</span>
                <span aria-hidden className={`block h-2 rounded-full ${c.dot}`} style={{ width: i ? "42%" : "54%" }} />
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Ban} tone={c.text}>{t("Отмена")}</Chip>
            <Chip icon={Undo2} tone={c.text}>{t("Возврат на склад")}</Chip>
          </div>
        </Card>
      );
    case "quotes":
      // КП: позиции трёх видов, итог с НДС, кнопки PDF.
      return (
        <Card icon={FileText} color={color} title={t("Коммерческое предложение")} badge={t("Маржа 40 %")}>
          {[
            { label: t("в наличии"), w: "52%" },
            { label: t("под заказ"), w: "60%" },
            { label: t("работа"), w: "40%" },
          ].map((row) => (
            <div key={row.label} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${c.soft} ${c.text}`}>{row.label}</span>
              <Line w={row.w} className="flex-1" />
              <Line w="16%" />
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Download} tone={c.text}>{t("Скачать PDF")}</Chip>
            <Chip icon={Printer} tone={c.text}>{t("Открыть PDF")}</Chip>
            <Chip>{t("НДС 12 %")}</Chip>
          </div>
        </Card>
      );
    case "quoteSettings":
      // Настройки КП: логотип и реквизиты (плашки без текста), значения по умолчанию.
      return (
        <Card icon={Building2} color={color} title={t("Реквизиты для КП")} badge="PDF">
          <div className="flex gap-3 rounded-[10px] bg-muted p-3">
            <span aria-hidden className={`grid size-12 shrink-0 place-items-center rounded-lg border ${c.border} ${c.soft}`}>
              <ImageIcon className={`size-5 ${c.text}`} />
            </span>
            <span className="flex min-w-0 flex-1 flex-col justify-center gap-1.5">
              <Line w="70%" />
              <Line w="54%" />
              <Line w="62%" />
            </span>
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={ImageIcon} tone={c.text}>{t("Логотип")}</Chip>
            <Chip tone={c.text}>{t("Маржа")}</Chip>
            <Chip tone={c.text}>{t("НДС")}</Chip>
            <Chip tone={c.text}>{t("Пошлина")}</Chip>
          </div>
        </Card>
      );
    case "sheetsImport":
      // Предпросмотр переноса: четыре плитки (без чисел), списки проверки, запись после подтверждения.
      return (
        <Card icon={FileSpreadsheet} color={color} title={t("Предпросмотр переноса")} badge=".xlsx">
          <div className="grid grid-cols-4 gap-2 max-md:grid-cols-2">
            {[t("Клиенты"), t("Продажи"), t("Ремонты"), t("Товары")].map((label) => (
              <span key={label} className="flex flex-col gap-1.5 rounded-[10px] bg-muted px-2.5 py-2">
                <span className="truncate text-[11px] text-ink-3">{label}</span>
                <span aria-hidden className={`block h-2.5 w-3/5 rounded-full ${c.dot}`} />
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={TriangleAlert} tone="text-warn">{t("Ошибки и дубли")}</Chip>
            <Chip icon={Users} tone={c.text}>{t("Строки без пары")}</Chip>
            <Chip icon={ShieldCheck} tone={c.text}>{t("Запись после подтверждения")}</Chip>
          </div>
        </Card>
      );
    case "homeOverview":
      // «Обзор»: строка «Требует внимания», плитки показателей со сравнением с прошлым месяцем, блоки разделов.
      return (
        <Card icon={LayoutGrid} color={color} title={t("Обзор")} badge={t("каждые 5 мин")}>
          <div className="flex items-center gap-2.5 rounded-[10px] bg-warn/10 px-3 py-2">
            <TriangleAlert aria-hidden className="size-4 shrink-0 text-warn" />
            <span className="shrink-0 text-[12px] font-semibold text-warn">{t("Требует внимания")}</span>
            <Line w="30%" className="flex-1 opacity-70" />
          </div>
          <div className="grid grid-cols-3 gap-2 max-md:grid-cols-2">
            {[
              { w: "62%", up: true },
              { w: "48%", up: false },
              { w: "56%", up: true },
            ].map((tile, i) => (
              <span key={i} className={`flex min-w-0 flex-col gap-1.5 rounded-[10px] bg-muted px-2.5 py-2 ${i === 2 ? "max-md:hidden" : ""}`}>
                <Line w="54%" className="opacity-60" />
                <span aria-hidden className={`block h-2.5 rounded-full ${c.dot}`} style={{ width: tile.w }} />
                <span className={`flex min-w-0 items-center gap-1 text-[10px] font-semibold ${tile.up ? "text-ok" : "text-bad"}`}>
                  {tile.up ? <TrendingUp aria-hidden className="size-3 shrink-0" /> : <TrendingDown aria-hidden className="size-3 shrink-0" />}
                  <span className="truncate">{t("к прош. месяцу")}</span>
                </span>
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={ChartLine} tone={c.text}>{t("Продажи")}</Chip>
            <Chip icon={Wallet} tone={c.text}>{t("Деньги")}</Chip>
            <Chip icon={Truck} tone={c.text}>{t("Операции")}</Chip>
            <Chip icon={Users} tone={c.text}>{t("Люди и задачи")}</Chip>
          </div>
        </Card>
      );
    case "dealsBoard": {
      // Доска сделок: этапы с итогом (плашкой, без чисел) и карточками; «+» — новая сделка сразу на этапе.
      const columns = [
        { stage: t("Лид"), cards: ["62%", "48%"] },
        { stage: t("КП отправлено"), cards: ["54%", "70%"] },
        { stage: t("Переговоры"), cards: ["58%"] },
      ];
      return (
        <Card icon={KanbanSquare} color={color} title={t("Сделки")} badge="Excel">
          <div className="grid grid-cols-3 gap-2 max-md:grid-cols-2">
            {columns.map((col, i) => (
              <span key={col.stage} className={`flex min-w-0 flex-col gap-1.5 rounded-[10px] bg-muted p-2 ${i === 2 ? "max-md:hidden" : ""}`}>
                <span className="flex items-center justify-between gap-1">
                  <span className="truncate text-[11px] font-semibold text-ink-2">{col.stage}</span>
                  <Plus aria-hidden className={`size-3 shrink-0 ${c.text}`} />
                </span>
                <span aria-hidden className={`block h-2 w-3/5 rounded-full ${c.dot}`} />
                {col.cards.map((w, j) => (
                  <span key={j} aria-hidden className="flex flex-col gap-1 rounded-md border border-line bg-surface-solid p-1.5">
                    <Line w={w} />
                    <Line w="40%" className="opacity-60" />
                  </span>
                ))}
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Target} tone={c.text}>{t("С учётом вероятности")}</Chip>
            <Chip icon={Wallet} tone={c.text}>{t("По валютам")}</Chip>
          </div>
        </Card>
      );
    }
    case "saleLines":
      // Отгрузка: долг клиента с просрочкой, позиции с остатком «сейчас → после», накладная и отсрочка.
      return (
        <Card icon={Receipt} color={color} title={t("Новая отгрузка")} badge={t("несколько позиций")}>
          <div className="flex items-center gap-2.5 rounded-[10px] bg-warn/10 px-3 py-1.5">
            <Wallet aria-hidden className="size-3.5 shrink-0 text-warn" />
            <Line w="34%" className="flex-1" />
            <span className="shrink-0 rounded-full bg-warn/15 px-2 py-0.5 text-[11px] font-semibold text-warn">{t("просрочка")}</span>
          </div>
          {["56%", "44%"].map((w, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <span aria-hidden className="grid size-6 shrink-0 place-items-center rounded-md bg-line-strong/70">
                <Package className="size-3 text-ink-3" />
              </span>
              <Line w={w} className="flex-1" />
              <span className="flex shrink-0 items-center gap-1 text-[11px] text-ink-3">
                {t("сейчас")}
                <ArrowRight aria-hidden className="size-3" />
                <span className={`font-semibold ${c.text}`}>{t("после")}</span>
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={FileSpreadsheet} tone={c.text}>{t("Накладная")}</Chip>
            <Chip icon={CalendarDays} tone={c.text}>{t("Отсрочка")}</Chip>
          </div>
        </Card>
      );
    case "quoteUnits":
      // КП по единицам оборудования: группа «Для оборудования» с позициями и маржой строки; курс ЦБ, итоговая маржа, история единицы.
      return (
        <Card icon={FileText} color={color} title={t("Коммерческое предложение")} badge={t("Курс ЦБ")}>
          {[["52%", "40%"], ["58%"]].map((rows, i) => (
            <div key={i} className="flex flex-col gap-1.5 rounded-[10px] bg-muted px-3 py-2">
              <span className="flex items-center gap-2">
                <Factory aria-hidden className={`size-3.5 shrink-0 ${c.text}`} />
                <span className={`shrink-0 text-[11px] font-semibold ${c.text}`}>{t("Для оборудования")}</span>
                <Line w="30%" className="opacity-60" />
              </span>
              {rows.map((w, j) => (
                <span key={j} className="flex items-center gap-3">
                  <Line w={w} className="flex-1" />
                  <span className="shrink-0 rounded-full bg-line-strong/60 px-2 py-0.5 text-[10px] font-semibold text-ink-2">{t("маржа")}</span>
                </span>
              ))}
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Target} tone={c.text}>{t("Итоговая маржа")}</Chip>
            <Chip icon={History} tone={c.text}>{t("История единицы")}</Chip>
          </div>
        </Card>
      );
    case "serviceCycle": {
      // Заявка сервиса: путь от обращения до выполнения — пройденные галочкой, текущий цветом; гарантия и платный ремонт.
      const steps = [t("Обращение"), t("Запчасти"), t("Оплата"), t("Выполнена")];
      return (
        <Card icon={Wrench} color={color} title={t("Заявка сервиса")}>
          <ol className="flex items-start">
            {steps.map((label, i) => {
              const state = i < 1 ? "done" : i === 1 ? "current" : "next";
              return (
                <li key={label} className="relative flex min-w-0 flex-1 flex-col items-center gap-1.5">
                  {i < steps.length - 1 && <span aria-hidden className={`absolute left-1/2 top-3 h-px w-full ${i < 1 ? "bg-ok/60" : "bg-line-strong"}`} />}
                  <span aria-hidden className="relative rounded-full bg-surface-solid">
                    <span
                      className={`grid size-6 place-items-center rounded-full border text-[11px] font-semibold ${
                        state === "done" ? "border-ok/50 bg-ok/15 text-ok" : state === "current" ? `${c.border} ${c.soft} ${c.text}` : "border-line-strong text-ink-3"
                      }`}
                    >
                      {state === "done" ? <Check className="size-3" /> : i + 1}
                    </span>
                  </span>
                  <span className={`w-full truncate px-0.5 text-center text-[10px] ${state === "current" ? `font-semibold ${c.text}` : "text-ink-3"}`}>{label}</span>
                </li>
              );
            })}
          </ol>
          <div className="grid grid-cols-2 gap-2">
            {[
              { label: t("Гарантия"), icon: ShieldCheck },
              { label: t("Платный ремонт"), icon: Wallet },
            ].map((x) => (
              <span key={x.label} className="flex min-w-0 items-center gap-2 rounded-[10px] bg-muted px-2.5 py-2">
                <x.icon aria-hidden className={`size-3.5 shrink-0 ${c.text}`} />
                <span className="truncate text-[11px] font-medium text-ink-2">{x.label}</span>
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={FileText} tone={c.text}>{t("КП из заявки")}</Chip>
            <Chip icon={Banknote} tone={c.text}>{t("Касса")}</Chip>
            <Chip icon={Package} tone={c.text}>{t("Склад")}</Chip>
          </div>
        </Card>
      );
    }
    case "goodsStock": {
      // «Остатки»: полоса «Хватит на» с риской срока поставки — запаса меньше срока, значит пора заказывать.
      const rows = [
        { w: "34%", fill: "22%", bar: "bg-bad/60", label: t("Заказать сейчас"), tone: "bg-bad/15 text-bad" },
        { w: "26%", fill: "52%", bar: "bg-warn/60", label: t("Скоро заказать"), tone: "bg-warn/15 text-warn" },
        { w: "30%", fill: "86%", bar: "bg-ok/60", label: t("В норме"), tone: "bg-ok/15 text-ok" },
      ];
      return (
        <Card icon={Package} color={color} title={t("Остатки")} badge="1С">
          {rows.map((row, i) => (
            <div key={i} className="flex flex-col gap-1.5">
              <span className="flex items-center justify-between gap-3">
                <Line w={row.w} />
                <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.tone}`}>{row.label}</span>
              </span>
              <span aria-hidden className="relative h-2 rounded-full bg-line-strong">
                <span className={`absolute inset-y-0 left-0 rounded-full ${row.bar}`} style={{ width: row.fill }} />
                <span className="absolute -top-1 h-4 w-0.5 rounded-full bg-ink-3" style={{ left: "40%" }} />
              </span>
            </div>
          ))}
          <span className="flex items-center gap-1.5 text-[12px] text-ink-3 max-md:text-[11px]">
            <span aria-hidden className="h-3 w-0.5 rounded-full bg-ink-3" />
            {t("Срок поставки")}
          </span>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Truck} tone={c.text}>{t("План закупок")}</Chip>
            <Chip icon={Download} tone={c.text}>{t("Заказ CSV")}</Chip>
            <Chip icon={Upload} tone={c.text}>{t("Остатки из файла")}</Chip>
          </div>
        </Card>
      );
    }
    case "process": {
      // Ход процесса заявки «Запчасти»: пройденные этапы, текущий и следующие — названия этапов процесса по умолчанию.
      const steps = [
        { name: t("Запрос и КП поставщика"), state: "done" },
        { name: t("Предоплата клиента"), state: "done" },
        { name: t("Согласование директора"), state: "current" },
        { name: t("Заказ поставщику"), state: "next" },
        { name: t("Приёмка на склад"), state: "next" },
      ] as const;
      return (
        <Card icon={Workflow} color={color} title={t("Ход процесса")}>
          <ol className="flex flex-col">
            {steps.map((s, i) => (
              <li key={s.name} className="relative flex items-center gap-3 py-[5px]">
                {i < steps.length - 1 && <span aria-hidden className="absolute left-[9px] top-[calc(50%+10px)] h-[calc(100%-10px)] w-px bg-line-strong" />}
                {s.state === "done" ? (
                  <CircleCheck aria-hidden className="size-[18px] shrink-0 text-ok" />
                ) : s.state === "current" ? (
                  <CircleDot aria-hidden className={`size-[18px] shrink-0 ${c.text}`} />
                ) : (
                  <Circle aria-hidden className="size-[18px] shrink-0 text-ink-4" />
                )}
                <span className={`min-w-0 flex-1 truncate text-[12px] ${s.state === "current" ? "font-semibold text-ink" : s.state === "done" ? "text-ink-2" : "text-ink-3"}`}>{s.name}</span>
                {s.state === "current" && <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${c.soft} ${c.text}`}>{t("Идёт")}</span>}
              </li>
            ))}
          </ol>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={UserRound} tone={c.text}>{t("Мои этапы")}</Chip>
            <Chip icon={Bell} tone={c.text}>{t("Уведомления")}</Chip>
          </div>
        </Card>
      );
    }
    case "payments":
      // Платежи заявки: строки графика со статусами; «оплачено» — по выписке банка или отметке финансов.
      return (
        <Card icon={Wallet} color={color} title={t("Платежи")} badge={t("по графику")}>
          {[
            { party: t("Клиент"), status: t("оплачено"), tone: "bg-ok/15 text-ok" },
            { party: t("Поставщик"), status: t("ожидается"), tone: "bg-line-strong/60 text-ink-2" },
            { party: t("Поставщик"), status: t("просрочено"), tone: "bg-bad/15 text-bad" },
          ].map((row, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <span className="w-[76px] shrink-0 truncate text-[12px] text-ink-2 max-md:w-[64px]">{row.party}</span>
              <Line w="30%" className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.tone}`}>{row.status}</span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={ShieldCheck} tone={c.text}>{t("Отметка финансов")}</Chip>
            <Chip icon={Landmark} tone={c.text}>{t("Выписка банка")}</Chip>
          </div>
        </Card>
      );
    case "procurementSetup":
      // Конструктор: этапы процесса на схеме; ниже — правило «Если → Тогда» из готовых событий и действий.
      return (
        <Card icon={Workflow} color={color} title={t("Типы и процессы")}>
          <div aria-hidden className="flex items-center gap-1.5">
            {[0, 1, 2, 3].map((i) => (
              <Fragment key={i}>
                {i > 0 && <ArrowRight className="size-3.5 shrink-0 text-ink-4" />}
                <span className={`flex h-10 min-w-0 flex-1 flex-col justify-center gap-1 rounded-lg border px-2 ${i === 1 ? `${c.border} ${c.soft}` : "border-line bg-muted"}`}>
                  <Line w="70%" />
                  <Line w="44%" className="opacity-60" />
                </span>
              </Fragment>
            ))}
          </div>
          <div className="flex items-center gap-2 rounded-[10px] bg-muted px-3 py-2 text-[11px] font-semibold">
            <Zap aria-hidden className={`size-3.5 shrink-0 ${c.text}`} />
            <span className={`shrink-0 ${c.text}`}>{t("Если")}</span>
            <Line w="22%" className="flex-1" />
            <ArrowRight aria-hidden className="size-3 shrink-0 text-ink-4" />
            <span className={`shrink-0 ${c.text}`}>{t("Тогда")}</span>
            <Line w="22%" className="flex-1" />
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={CalendarDays} tone={c.text}>{t("Условия оплаты")}</Chip>
            <Chip icon={Users} tone={c.text}>{t("Ответственные")}</Chip>
            <Chip icon={Bell} tone={c.text}>{t("Уведомления")}</Chip>
          </div>
        </Card>
      );
    case "roles":
      // Роли: системная и свои, права галочками; выдать можно только свои права, изменения — в журнал аудита.
      return (
        <Card icon={UserCog} color={color} title={t("Роли")} badge={t("журнал аудита")}>
          {[
            { kind: t("системная"), on: [1, 1, 0, 1, 0] },
            { kind: t("своя"), on: [1, 0, 0, 1, 1] },
            { kind: t("своя"), on: [0, 1, 1, 0, 0] },
          ].map((row, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <span aria-hidden className="grid size-6 shrink-0 place-items-center rounded-full bg-line-strong/70">
                <Users className="size-3 text-ink-3" />
              </span>
              <span className="flex min-w-0 flex-1 items-center gap-2">
                <Line w="44%" />
                <span className="shrink-0 rounded-full bg-line-strong/60 px-1.5 text-[10px] font-semibold text-ink-3">{row.kind}</span>
              </span>
              <span aria-hidden className="flex shrink-0 gap-1">
                {row.on.map((on, j) => (
                  <span key={j} className={`grid size-3.5 place-items-center rounded-[4px] ${on ? c.dot : "border border-line-strong"}`}>
                    {on ? <Check className="size-2.5 text-white" /> : null}
                  </span>
                ))}
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={ListChecks} tone={c.text}>{t("Права по группам")}</Chip>
            <Chip icon={Lock} tone={c.text}>{t("Только свои права")}</Chip>
          </div>
        </Card>
      );
    case "financeAgent":
      // Документ из Telegram попадает в «Документы»; ДДС по месяцам: прошлые — только факт, с текущего — обязательства и прогноз.
      return (
        <Card icon={ReceiptText} color={color} title={t("AI-финансист")} badge="Telegram">
          <div className="flex items-center gap-2">
            <span className="flex min-w-0 flex-1 items-center gap-2 rounded-[10px] rounded-bl-sm bg-muted px-3 py-2">
              <FileText aria-hidden className={`size-4 shrink-0 ${c.text}`} />
              <Line w="60%" />
            </span>
            <ArrowRight aria-hidden className="size-4 shrink-0 text-ink-4" />
            <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${c.soft} ${c.text}`}>{t("Документы")}</span>
          </div>
          <div aria-hidden className="flex h-16 items-end gap-3 rounded-[10px] bg-muted px-3 pb-2 pt-3 max-md:h-14">
            {[
              [72, 0, 0],
              [58, 0, 0],
              [40, 32, 22],
              [0, 46, 34],
            ].map((month, i) => (
              <span key={i} className="flex h-full flex-1 items-end gap-1">
                {month.map((h, k) => (
                  <span key={k} className={`flex-1 rounded-t-[3px] ${k === 0 ? c.dot : k === 1 ? "bg-warn/60" : "bg-line-strong"}`} style={{ height: `${h}%` }} />
                ))}
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip>
              <span aria-hidden className={`size-2 rounded-full ${c.dot}`} />
              {t("Факт")}
            </Chip>
            <Chip>
              <span aria-hidden className="size-2 rounded-full bg-warn/60" />
              {t("Обязательства")}
            </Chip>
            <Chip>
              <span aria-hidden className="size-2 rounded-full bg-line-strong" />
              {t("Прогноз")}
            </Chip>
          </div>
        </Card>
      );
    case "dealScheme":
      // Тип договора сделки: «Через нас» или «Прямой договор» (выбран); у прямого — плитка «Комиссия продавца».
      return (
        <Card icon={Handshake} color={color} title={t("Тип договора")}>
          <div className="grid grid-cols-2 gap-2">
            {[
              { label: t("Через нас"), on: false },
              { label: t("Прямой договор"), on: true },
            ].map((x) => (
              <span
                key={x.label}
                className={`flex min-w-0 items-center gap-2 rounded-[10px] border px-2.5 py-2 ${x.on ? `${c.border} ${c.soft}` : "border-line bg-muted"}`}
              >
                <span aria-hidden className={`grid size-3.5 shrink-0 place-items-center rounded-full border ${x.on ? c.border : "border-line-strong"}`}>
                  {x.on && <span className={`size-1.5 rounded-full ${c.dot}`} />}
                </span>
                <span className={`truncate text-[11px] font-medium ${x.on ? c.text : "text-ink-2"}`}>{x.label}</span>
              </span>
            ))}
          </div>
          <div className="grid grid-cols-3 gap-2">
            {["52%", "44%", "60%"].map((w, i) => (
              <span key={i} className={`flex flex-col gap-1.5 rounded-[10px] px-2.5 py-2 ${i === 2 ? c.soft : "bg-muted"}`}>
                {i === 2 ? (
                  <span className={`flex items-center gap-1 truncate text-[10px] font-semibold ${c.text}`}>
                    <Percent aria-hidden className="size-3 shrink-0" />
                    {t("Комиссия продавца")}
                  </span>
                ) : (
                  <Line w="70%" className="opacity-60" />
                )}
                <Line w={w} />
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={KanbanSquare} tone={c.text}>{t("Сделки")}</Chip>
            <Chip icon={FileSpreadsheet} tone={c.text}>Excel</Chip>
          </div>
        </Card>
      );
    case "dealFiles":
      // Блок «Файлы договора»: файлы со строкой «размер · кто · когда», скачать и удалить; «Прикрепить» — до 5 МБ.
      return (
        <Card icon={Paperclip} color={color} title={t("Файлы договора")} badge={t("до 5 МБ")}>
          {["58%", "46%"].map((w, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
              <FileText aria-hidden className={`size-4 shrink-0 ${c.text}`} />
              <span className="flex min-w-0 flex-1 flex-col gap-1.5">
                <Line w={w} />
                <Line w="36%" className="opacity-60" />
              </span>
              <Download aria-hidden className="size-3.5 shrink-0 text-ink-3" />
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Paperclip} tone={c.text}>{t("Прикрепить")}</Chip>
            <Chip>PDF · Word · JPG · PNG</Chip>
          </div>
        </Card>
      );
    case "dealQuotes":
      // «КП по сделке»: строки КП со статусом; ниже «История по сделке» с событиями КП; «Новое КП» и «Привязать КП».
      return (
        <Card icon={Link2} color={color} title={t("КП по сделке")}>
          {[
            { w: "40%", status: t("Принято"), tone: "bg-ok/15 text-ok" },
            { w: "34%", status: t("Выставлено"), tone: "bg-line-strong/60 text-ink-2" },
          ].map((row, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <FileText aria-hidden className={`size-3.5 shrink-0 ${c.text}`} />
              <Line w={row.w} className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.tone}`}>{row.status}</span>
            </div>
          ))}
          <div className="flex flex-col gap-1.5 rounded-[10px] border border-line px-3 py-2">
            <span className="flex items-center gap-2 text-[11px] font-semibold text-ink-2">
              <History aria-hidden className={`size-3.5 shrink-0 ${c.text}`} />
              {t("История по сделке")}
            </span>
            {["64%", "48%"].map((w, i) => (
              <span key={i} className="flex items-center gap-2">
                <span className={`shrink-0 rounded px-1.5 py-px text-[10px] font-semibold ${c.soft} ${c.text}`}>{t("КП")}</span>
                <Line w={w} />
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Plus} tone={c.text}>{t("Новое КП")}</Chip>
            <Chip icon={Link2} tone={c.text}>{t("Привязать КП")}</Chip>
          </div>
        </Card>
      );
    case "quoteInvoice":
      // «Из инвойса поставщика»: распознанные строки PDF с галочками встают «Под заказ»; сумма строк сверена с итогом документа.
      return (
        <Card icon={FileInput} color={color} title={t("Из инвойса поставщика")} badge="PDF">
          {["54%", "42%", "48%"].map((w, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <span aria-hidden className={`grid size-4 shrink-0 place-items-center rounded ${i < 2 ? `${c.soft} ${c.text}` : "border border-line-strong"}`}>
                {i < 2 && <Check className="size-3" />}
              </span>
              <Line w={w} className="flex-1" />
              <span className="shrink-0 rounded-full bg-line-strong/60 px-2 py-0.5 text-[10px] font-semibold text-ink-2">{t("Под заказ")}</span>
            </div>
          ))}
          <span className="flex items-center gap-2 text-[12px] text-ink-2 max-md:text-[11px]">
            <CircleCheck aria-hidden className="size-3.5 shrink-0 text-ok" />
            {t("Сумма строк совпала с итогом")}
          </span>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Truck} tone={c.text}>{t("Сертификат и логистика")}</Chip>
            <Chip icon={ListChecks} tone={c.text}>{t("Каталог запчастей")}</Chip>
          </div>
        </Card>
      );
    case "supplierPayments":
      // «Оплаты поставщику» в поставке ВЭД: строки графика со статусами; «Из календаря» и плитка «Поставщику» в сделке.
      return (
        <Card icon={HandCoins} color={color} title={t("Оплаты поставщику")} badge={t("ВЭД")}>
          {[
            { status: t("Оплачено"), tone: "bg-ok/15 text-ok" },
            { status: t("Просрочено"), tone: "bg-bad/15 text-bad" },
            { status: t("К оплате"), tone: "bg-line-strong/60 text-ink-2" },
          ].map((row, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <CalendarDays aria-hidden className="size-3.5 shrink-0 text-ink-3" />
              <Line w="34%" className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.tone}`}>{row.status}</span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={CalendarDays} tone={c.text}>{t("Из календаря")}</Chip>
            <Chip icon={Handshake} tone={c.text}>{t("Поставщику")}</Chip>
          </div>
        </Card>
      );
    case "goodsOrders":
      // «План закупок»: поставщик — позиции с «заказано» и коробками, кнопки «Отметить заказ», «Заявка», «Заказ Excel».
      return (
        <Card icon={Truck} color={color} title={t("План закупок")}>
          {[
            { w: "44%", order: true },
            { w: "36%", order: false },
            { w: "40%", order: false },
          ].map((row, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <Line w={row.w} className="flex-1" />
              {row.order ? (
                <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${c.soft} ${c.text}`}>{t("Заказано")}</span>
              ) : (
                <span className="flex shrink-0 items-center gap-1 text-[11px] font-medium text-ink-3">
                  <Boxes aria-hidden className="size-3.5" />
                  {t("Коробок")}
                </span>
              )}
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={PackageCheck} tone={c.text}>{t("Отметить заказ")}</Chip>
            <Chip icon={ClipboardList} tone={c.text}>{t("Заявка")}</Chip>
            <Chip icon={FileSpreadsheet} tone={c.text}>{t("Заказ Excel")}</Chip>
          </div>
        </Card>
      );
    case "goodsUnrecorded":
      // «Склад по категориям»: доли групп полосами, красный кусок — не списано в 1С; плитки фактического склада и лишнего запаса.
      return (
        <Card icon={Layers} color={color} title={t("Склад по категориям")}>
          {[
            { w: "40%", share: "72%", bad: "10%" },
            { w: "32%", share: "48%", bad: "0%" },
            { w: "36%", share: "26%", bad: "6%" },
          ].map((row, i) => (
            <div key={i} className="flex flex-col gap-1.5">
              <Line w={row.w} />
              <span aria-hidden className="relative flex h-2 overflow-hidden rounded-full bg-line-strong">
                <span className={`h-full ${c.dot} opacity-70`} style={{ width: row.share }} />
                <span className="h-full bg-bad/70" style={{ width: row.bad }} />
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Package} tone={c.text}>{t("Фактический склад")}</Chip>
            <Chip icon={BookCheck} tone="text-bad">{t("Не списано в 1С")}</Chip>
            <Chip icon={TrendingDown} tone={c.text}>{t("Лишний запас")}</Chip>
          </div>
        </Card>
      );
    case "goodsSales":
      // Продажи из Excel, утреннее уведомление «пора заказать», страховой запас и коробки.
      return (
        <Card icon={FileSpreadsheet} color={color} title={t("Продажи из файла")} badge="Excel">
          <div className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
            <Upload aria-hidden className={`size-4 shrink-0 ${c.text}`} />
            <Line w="58%" className="flex-1" />
            <CircleCheck aria-hidden className="size-4 shrink-0 text-ok" />
          </div>
          <div className="flex items-start gap-3 rounded-[10px] border border-line bg-surface-solid px-3 py-2">
            <Bell aria-hidden className={`mt-0.5 size-4 shrink-0 ${c.text}`} />
            <span className="flex min-w-0 flex-1 flex-col gap-1.5">
              <span className="text-[12px] font-semibold text-ink">{t("Товары: пора заказать")}</span>
              <Line w="70%" />
            </span>
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={ShieldPlus} tone={c.text}>{t("Страховой запас")}</Chip>
            <Chip icon={Boxes} tone={c.text}>{t("В коробке")}</Chip>
          </div>
        </Card>
      );
    case "warehouse":
      // «Склад»: строки позиций со статусами — есть на складе, ниже минимума, только в каталоге завода; «Где стоит» и операции.
      return (
        <Card icon={Warehouse} color={color} title={t("Склад")}>
          {[
            { w: "46%", status: t("На складе"), tone: "bg-ok/15 text-ok" },
            { w: "38%", status: t("Ниже минимума"), tone: "bg-warn/15 text-warn" },
            { w: "42%", status: t("Только в каталоге"), tone: "bg-line-strong/60 text-ink-2" },
          ].map((row, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-1.5">
              <Package aria-hidden className={`size-3.5 shrink-0 ${c.text}`} />
              <Line w={row.w} className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.tone}`}>{row.status}</span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Factory} tone={c.text}>{t("Каталог завода")}</Chip>
            <Chip icon={MapPin} tone={c.text}>{t("Где стоит")}</Chip>
            <Chip icon={Repeat} tone={c.text}>{t("Остатки и операции")}</Chip>
          </div>
        </Card>
      );
    case "pulse":
      // Как карусель «Пульса»: полоски прогресса и два события — проблема и успех со столбиками (формы, без чисел).
      return (
        <Card icon={HeartPulse} color={color} title={t("Пульс компании")} badge={t("за день")}>
          <span aria-hidden className="flex gap-1">
            {[1, 0.55, 0, 0, 0].map((f, i) => (
              <span key={i} className="h-1 flex-1 overflow-hidden rounded-full bg-line-strong">
                <span className={`block h-full ${c.dot}`} style={{ width: `${f * 100}%` }} />
              </span>
            ))}
          </span>
          <div className="flex gap-2.5">
            {[
              { label: t("Критично"), tone: "bg-bad/15 text-bad", bar: "bg-bad/60", bars: [70, 74, 66, 72, 68, 34] },
              { label: t("Хорошо"), tone: "bg-ok/15 text-ok", bar: "bg-ok/60", bars: [38, 42, 40, 48, 52, 80] },
            ].map((ev) => (
              <span key={ev.label} className="flex min-w-0 flex-1 flex-col gap-2 rounded-[10px] bg-muted p-2.5">
                <span className={`self-start rounded-full px-2 py-0.5 text-[11px] font-semibold ${ev.tone}`}>{ev.label}</span>
                <span aria-hidden className="flex h-10 items-end gap-1 max-md:h-8">
                  {ev.bars.map((h, i) => (
                    <span key={i} className={`flex-1 rounded-t-[3px] ${i === ev.bars.length - 1 ? ev.bar : "bg-line-strong"}`} style={{ height: `${h}%` }} />
                  ))}
                </span>
                <Line w="78%" />
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={RefreshCw} tone={c.text}>{t("Без повторов")}</Chip>
            <Chip icon={ListChecks} tone={c.text}>{t("План на день")}</Chip>
          </div>
        </Card>
      );
  }
}
