"use client";

import {
  Activity,
  Award,
  TriangleAlert,
  Archive,
  Briefcase,
  ChartColumn,
  Factory,
  FileSpreadsheet,
  FileUser,
  HeartPulse,
  RefreshCw,
  TrendingUp,
  Truck,
  Ban,
  CalendarDays,
  CirclePause,
  Clock,
  Gauge,
  IdCard,
  ListChecks,
  MessagesSquare,
  SearchCheck,
  SlidersHorizontal,
  UserPlus,
  ChartLine,
  CircleCheck,
  CircleDot,
  Flag,
  Gift,
  Image as ImageIcon,
  Layers,
  LayoutGrid,
  Lock,
  MapPin,
  Maximize2,
  Moon,
  Quote,
  Repeat,
  Route,
  ScanSearch,
  Send,
  Shapes,
  ShieldCheck,
  Store,
  Target,
  Users,
  Wallet,
  Bot,
  CalendarClock,
  ClipboardList,
  FileText,
  Network,
  UserRoundX,
  type LucideIcon,
} from "lucide-react";
import { useT } from "@/i18n/client";
import type { WhatsNewColor, WhatsNewIcon } from "@/lib/whats-new";

export const STEP_ICON: Record<WhatsNewIcon, LucideIcon> = {
  battle: Flag,
  salesData: Layers,
  agentDay: Route,
  assortment: LayoutGrid,
  forecast: ChartLine,
  screening: ScanSearch,
  recipients: Send,
  hhSearch: SearchCheck,
  matchScore: Gauge,
  hhCard: IdCard,
  contacts: Lock,
  questions: ListChecks,
  interview: MessagesSquare,
  intents: Ban,
  shipments: Truck,
  skuDmp: ChartColumn,
  outstock: Activity,
  agentsKpi: TriangleAlert,
  vacancySync: Briefcase,
  resume: FileUser,
  pulse: HeartPulse,
  orgStructure: Network,
  replacements: UserRoundX,
  orgVacancies: ClipboardList,
  staffing: Users,
  hhRefresh: RefreshCw,
  freshness: CalendarClock,
  telegramHr: Bot,
  weeklyPdf: FileText,
};

/** Кольцо процента без числа — форма, а не данные. */
function Ring({ share, color }: { share: number; color: string }) {
  const c = 2 * Math.PI * 15;
  return (
    <svg aria-hidden viewBox="0 0 36 36" className="size-9 shrink-0 -rotate-90">
      <circle cx="18" cy="18" r="15" fill="none" stroke="var(--color-line-strong)" strokeWidth="4" />
      <circle cx="18" cy="18" r="15" fill="none" stroke={color} strokeWidth="4" strokeLinecap="round" strokeDasharray={`${c * share} ${c}`} />
    </svg>
  );
}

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
    case "screening":
      return (
        <Card icon={ScanSearch} color={color} title={t("AI-скрининг")} badge={t("Подходит")}>
          {[
            { name: t("Опыт"), w: "78%", met: true },
            { name: t("Навыки"), w: "56%", met: false },
          ].map((row) => (
            <div key={row.name} className="flex items-center gap-3">
              <span className="w-[88px] shrink-0 truncate text-[12px] text-ink-2 max-md:w-[72px] max-md:text-[11px]">{row.name}</span>
              <span className="relative h-1.5 flex-1 rounded-full bg-line-strong">
                <span aria-hidden className={`absolute inset-y-0 left-0 rounded-full ${c.dot}`} style={{ width: row.w }} />
              </span>
              {row.met ? <CircleCheck aria-hidden className="size-4 shrink-0 text-ok" /> : <CircleDot aria-hidden className="size-4 shrink-0 text-warn" />}
            </div>
          ))}
          <div className={`flex gap-2.5 rounded-[10px] border-l-2 bg-muted px-3 py-2.5 ${c.border}`}>
            <Quote aria-hidden className={`size-3.5 shrink-0 ${c.text}`} />
            <span className="flex min-w-0 flex-1 flex-col gap-1.5">
              <Line w="88%" />
              <Line w="62%" className="opacity-60" />
            </span>
          </div>
          <span className="flex items-center gap-1.5 text-[12px] text-ink-3 max-md:text-[11px]">
            <ShieldCheck aria-hidden className="size-3.5" />
            {t("Подтверждено фактами")}
          </span>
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
    case "hhSearch":
      return (
        <Card icon={SearchCheck} color={color} title={t("HeadHunter AI Search")} badge={t("Каждый час")}>
          {[0.92, 0.76, 0.61].map((share, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
              <Ring share={share} color={c.glow} />
              <span className="flex min-w-0 flex-1 flex-col gap-1.5">
                <Line w={`${70 - i * 12}%`} />
                <Line w={`${48 - i * 6}%`} className="opacity-60" />
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Clock} tone={c.text}>{t("Каждый час")}</Chip>
            <Chip icon={SlidersHorizontal} tone={c.text}>{t("Фильтры")}</Chip>
          </div>
        </Card>
      );
    case "matchScore":
      return (
        <Card icon={Gauge} color={color} title={t("AI Match Score")}>
          {[
            { name: t("Навыки"), w: "92%", met: true },
            { name: t("Опыт"), w: "88%", met: true },
            { name: t("Обязанности"), w: "50%", met: false },
            { name: t("Практика"), w: "70%", met: true },
          ].map((row) => (
            <div key={row.name} className="flex items-center gap-3">
              <span className="w-[96px] shrink-0 truncate text-[12px] text-ink-2 max-md:w-[80px] max-md:text-[11px]">{row.name}</span>
              <span className="relative h-1.5 flex-1 rounded-full bg-line-strong">
                <span aria-hidden className={`absolute inset-y-0 left-0 rounded-full ${row.met ? c.dot : "bg-ink-4"}`} style={{ width: row.w }} />
              </span>
              {row.met ? <CircleCheck aria-hidden className="size-4 shrink-0 text-ok" /> : <CircleDot aria-hidden className="size-4 shrink-0 text-ink-4" />}
            </div>
          ))}
          <span className="flex items-center gap-1.5 text-[12px] text-ink-3 max-md:text-[11px]">
            <ShieldCheck aria-hidden className="size-3.5" />
            {t("Полнота анализа")}
          </span>
        </Card>
      );
    case "hhCard":
      return (
        <Card icon={IdCard} color={color} title={t("Карточка кандидата")}>
          <div className="flex items-center gap-3">
            <Ring share={0.87} color={c.glow} />
            <span className="flex min-w-0 flex-1 flex-col gap-1.5">
              <Line w="64%" />
              <Line w="40%" className="opacity-60" />
            </span>
          </div>
          <div className="flex flex-wrap gap-1.5">
            {[t("Обзор"), t("Опыт работы"), t("Навыки"), t("AI-анализ")].map((x, i) => (
              <span key={x} className={`rounded-lg px-2 py-1 text-[11px] font-medium ${i === 3 ? `${c.soft} ${c.text}` : "bg-muted text-ink-2"}`}>{x}</span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={UserPlus} tone={c.text}>{t("В базу OneBase")}</Chip>
          </div>
        </Card>
      );
    case "contacts":
      return (
        <Card icon={Lock} color={color} title={t("Открыть контакты HeadHunter?")} badge={t("Платно")}>
          <span className="flex flex-col gap-1.5">
            <Line w="72%" />
            <Line w="54%" className="opacity-60" />
            <Line w="66%" className="opacity-60" />
          </span>
          <div className="flex items-center justify-end gap-1.5">
            <Chip>{t("Отмена")}</Chip>
            <span className={`inline-flex items-center rounded-lg px-2.5 py-1.5 text-[12px] font-semibold ${c.soft} ${c.text}`}>{t("Подтвердить")}</span>
          </div>
          <span className="flex items-center gap-1.5 text-[12px] text-ink-3 max-md:text-[11px]">
            <ShieldCheck aria-hidden className="size-3.5" />
            {t("Один раз на резюме")}
          </span>
        </Card>
      );
    case "questions":
      return (
        <Card icon={ListChecks} color={color} title={t("AI-вопросы")} badge={t("Версия")}>
          {[t("Общие"), t("Профессиональные"), t("Практические ситуации")].map((cat, i) => (
            <div key={cat} className="flex items-center gap-3">
              <span className={`w-[132px] shrink-0 truncate rounded-md px-2 py-0.5 text-[11px] font-medium max-md:w-[110px] ${c.soft} ${c.text}`}>{cat}</span>
              <Line w={`${62 - i * 10}%`} className="flex-1" />
              {i < 2 ? <CircleCheck aria-hidden className="size-4 shrink-0 text-ok" /> : <CircleDot aria-hidden className="size-4 shrink-0 text-ink-4" />}
            </div>
          ))}
        </Card>
      );
    case "interview":
      return (
        <Card icon={MessagesSquare} color={color} title={t("AI-интервью")}>
          {[0.9, 0.4].map((share, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
              <MessagesSquare aria-hidden className={`size-4 shrink-0 ${c.text}`} />
              <span className="flex min-w-0 flex-1 flex-col gap-1.5">
                <Line w="78%" />
                <Line w="52%" className="opacity-60" />
              </span>
              <span className="relative h-1.5 w-12 shrink-0 rounded-full bg-line-strong">
                <span aria-hidden className={`absolute inset-y-0 left-0 rounded-full ${share > 0.6 ? "bg-ok" : "bg-warn"}`} style={{ width: `${share * 100}%` }} />
              </span>
            </div>
          ))}
          <span className="flex items-center gap-1.5 text-[12px] text-ink-3 max-md:text-[11px]">
            <ListChecks aria-hidden className="size-3.5" />
            {t("Итоговый отчёт")}
          </span>
        </Card>
      );
    case "intents":
      return (
        <Card icon={Ban} color={color} title={t("Связь с кандидатом")} badge={t("Не писать")}>
          {[
            { icon: Ban, label: t("Запрет связи") },
            { icon: CirclePause, label: t("Пауза") },
          ].map((row) => (
            <div key={row.label} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
              <row.icon aria-hidden className={`size-4 shrink-0 ${c.text}`} />
              <span className="w-[96px] shrink-0 text-[12px] font-medium text-ink-2 max-md:text-[11px]">{row.label}</span>
              <Line w="46%" className="flex-1" />
            </div>
          ))}
          <span className="flex items-center gap-1.5 text-[12px] text-ink-3 max-md:text-[11px]">
            <ShieldCheck aria-hidden className="size-3.5" />
            {t("Журнал намерений")}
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
    case "vacancySync":
      return (
        <Card icon={Briefcase} color={color} title={t("Вакансии")}>
          {[
            { source: "OneBase", w: "58%" },
            { source: "HeadHunter", w: "66%" },
            { source: "HeadHunter", w: "48%", archived: true },
          ].map((row, i) => (
            <div key={i} className={`flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2 ${row.archived ? "opacity-70" : ""}`}>
              <Briefcase aria-hidden className="size-3.5 shrink-0 text-ink-3" />
              <Line w={row.w} className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.source === "HeadHunter" ? `${c.soft} ${c.text}` : "bg-line-strong/60 text-ink-2"}`}>
                {row.source}
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={RefreshCw} tone={c.text}>{t("Синхронизация")}</Chip>
            <Chip icon={Archive} tone={c.text}>{t("Архив")}</Chip>
          </div>
        </Card>
      );
    case "orgStructure":
      // Дерево: директор сверху, под ним три уровня с полосой укомплектованности (зелёная, оранжевая, красная) — формы, без чисел.
      return (
        <Card icon={Network} color={color} title={t("Оргструктура")}>
          <span className="flex justify-center">
            <span className={`rounded-lg px-3 py-1.5 text-[12px] font-semibold ${c.soft} ${c.text}`}>{t("Директор")}</span>
          </span>
          <span aria-hidden className="mx-auto h-3 w-px bg-line-strong" />
          <div className="flex gap-2">
            {[
              { bar: "bg-ok", fill: 0.9 },
              { bar: "bg-warn", fill: 0.62 },
              { bar: "bg-bad", fill: 0.38 },
            ].map((n, i) => (
              <span key={i} className="flex min-w-0 flex-1 flex-col gap-1.5 rounded-[10px] bg-muted p-2.5">
                <Line w="70%" />
                <Line w="50%" className="opacity-60" />
                <span aria-hidden className="h-1.5 overflow-hidden rounded-full bg-line-strong">
                  <span className={`block h-full ${n.bar}`} style={{ width: `${n.fill * 100}%` }} />
                </span>
              </span>
            ))}
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Users} tone={c.text}>{t("Ставки")}</Chip>
            <Chip icon={UserRoundX} tone="text-warn">{t("Без СВР")}</Chip>
          </div>
        </Card>
      );
    case "replacements":
    case "staffing": {
      // Строки ТП: аватар, имя (полоса) и три низких столбика месяцев; у «Кадров» сверху — плитки показателей.
      const staffing = icon === "staffing";
      return (
        <Card icon={staffing ? Users : UserRoundX} color={color} title={staffing ? t("Кадры: нехватка и замены") : t("Заявки на замену")}>
          {staffing && (
            <div className="flex gap-2">
              {["text-bad", "text-ink", "text-warn"].map((tone, i) => (
                <span key={i} className="flex flex-1 flex-col gap-1.5 rounded-[10px] bg-muted p-2.5">
                  <Line w="64%" className="opacity-60" />
                  <span aria-hidden className={`h-3 w-8 rounded bg-current opacity-70 ${tone}`} />
                </span>
              ))}
            </div>
          )}
          {[0, 1].map((i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
              <span aria-hidden className={`size-6 shrink-0 rounded-full ${COLOR.violet.soft}`} />
              <Line w="42%" className="flex-1" />
              <span aria-hidden className="flex items-end gap-1">
                {[0.22, 0.14, 0.26].map((h, k) => (
                  <span key={k} className="relative h-5 w-2.5 overflow-hidden rounded-[3px] bg-line-strong">
                    <span className="absolute inset-x-0 bottom-0 bg-bad" style={{ height: `${h * 100 + i * 4}%` }} />
                  </span>
                ))}
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={CalendarDays} tone={c.text}>{t("3 месяца < 30%")}</Chip>
            <Chip icon={UserPlus} tone={c.text}>{t("Заявка на замену")}</Chip>
          </div>
        </Card>
      );
    }
    case "orgVacancies":
      return (
        <Card icon={ClipboardList} color={color} title={t("Вакансии оргструктуры")}>
          {[
            { w: "54%", state: "request" },
            { w: "62%", state: "free" },
            { w: "46%", state: "free" },
          ].map((row, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
              <Network aria-hidden className="size-3.5 shrink-0 text-ink-3" />
              <Line w={row.w} className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.state === "request" ? `${c.soft} ${c.text}` : "bg-warn/15 text-warn"}`}>
                {row.state === "request" ? t("в заявке") : t("свободно")}
              </span>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Briefcase} tone={c.text}>{t("Открыть вакансию")}</Chip>
            <Chip icon={SearchCheck} tone={c.text}>{t("Поиск на HeadHunter")}</Chip>
          </div>
        </Card>
      );
    case "hhRefresh":
      return (
        <Card icon={Briefcase} color={color} title={t("Вакансии")}>
          <span className={`inline-flex items-center gap-2 self-start rounded-[10px] border border-line-strong px-3 py-1.5 text-[12px] font-semibold text-ink`}>
            <RefreshCw aria-hidden className={`size-3.5 ${c.text}`} />
            {t("Обновить из HH")}
          </span>
          {[
            { w: "60%", archived: false },
            { w: "52%", archived: false },
            { w: "44%", archived: true },
          ].map((row, i) => (
            <div key={i} className={`flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2 ${row.archived ? "opacity-70" : ""}`}>
              <Briefcase aria-hidden className="size-3.5 shrink-0 text-ink-3" />
              <Line w={row.w} className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.archived ? "bg-line-strong/60 text-ink-2" : `${c.soft} ${c.text}`}`}>
                {row.archived ? t("Архив") : "HeadHunter"}
              </span>
            </div>
          ))}
        </Card>
      );
    case "freshness":
      return (
        <Card icon={CalendarClock} color={color} title={t("HeadHunter AI Search")}>
          {[
            { label: t("обновлено недавно"), tone: "bg-ok/15 text-ok", locked: false },
            { label: t("резюме устарело"), tone: "bg-bad/15 text-bad", locked: true },
            { label: t("Не ищет работу"), tone: "bg-bad/15 text-bad", locked: true },
          ].map((row, i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
              <span aria-hidden className="size-6 shrink-0 rounded-full bg-line-strong" />
              <Line w={`${56 - i * 6}%`} className="flex-1" />
              <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${row.tone}`}>{row.label}</span>
              {row.locked && <Lock aria-hidden className="size-3.5 shrink-0 text-ink-3" />}
            </div>
          ))}
        </Card>
      );
    case "telegramHr":
      return (
        <Card icon={MessagesSquare} color={color} title={t("Диалоги Telegram")}>
          {[0, 1].map((i) => (
            <div key={i} className="flex items-center gap-3 rounded-[10px] bg-muted px-3 py-2">
              <span aria-hidden className={`size-6 shrink-0 rounded-full ${c.soft}`} />
              <Line w={`${58 - i * 12}%`} className="flex-1" />
            </div>
          ))}
          <div className="flex items-center gap-3 rounded-[10px] border border-dashed border-line-strong px-3 py-2 opacity-70">
            <Bot aria-hidden className="size-4 shrink-0 text-ink-3" />
            <Line w="40%" className="flex-1" />
            <Ban aria-hidden className="size-3.5 shrink-0 text-bad" />
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={RefreshCw} tone={c.text}>{t("Обновить список групп")}</Chip>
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
    case "resume":
      return (
        <Card icon={FileUser} color={color} title={t("Резюме")}>
          <div className="flex gap-3">
            <span className="flex min-w-0 flex-1 flex-col gap-2.5">
              {[0, 1].map((i) => (
                <span key={i} className="flex flex-col gap-1.5">
                  <Line w={`${62 - i * 10}%`} />
                  <Line w="88%" className="opacity-60" />
                  <Line w={`${70 - i * 14}%`} className="opacity-60" />
                </span>
              ))}
            </span>
            <span className="flex w-[104px] shrink-0 flex-col items-center gap-1.5 rounded-[10px] border border-line bg-muted px-2 py-2.5 max-md:w-[88px]">
              <Ring share={0.84} color={c.glow} />
              <span className="text-center text-[11px] font-medium leading-tight text-ink-2">{t("Оценка OneBase")}</span>
            </span>
          </div>
          <div className="flex flex-wrap items-center gap-1.5">
            <Chip icon={Layers} tone={c.text}>{t("Отраслевой анализ")}</Chip>
          </div>
        </Card>
      );
  }
}
