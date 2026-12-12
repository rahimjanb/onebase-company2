import {
  Activity,
  Archive,
  BrainCircuit,
  FileText,
  ArrowLeftRight,
  ChartLine,
  History,
  Network,
  UserRoundX,
  TrendingUp,
  TriangleAlert,
  Wallet,
  Receipt,
  Inbox,
  FlaskConical,
  SlidersHorizontal,
  ClipboardList,
  Building,
  Factory,
  CalendarClock,
  ChartColumn,
  DoorOpen,
  FileBarChart,
  FolderKanban,
  Gavel,
  Handshake,
  KanbanSquare,
  LayoutDashboard,
  LayoutGrid,
  ListChecks,
  PackageCheck,
  ScrollText,
  ShieldCheck,
  ShoppingBag,
  Sparkles,
  Table2,
  Truck,
  Tags,
  UserPlus,
  UserRound,
  Users,
  UsersRound,
  Warehouse,
  Package,
  Wrench,
  ClipboardCheck,
  Layers,
  Landmark,
  Target,
  Banknote,
  Ship,
  Boxes,
  Gauge,
  type LucideIcon,
} from "lucide-react";
import { activeSalesTab, salesTabs } from "@/components/sales/tabs";

/**
 * Кнопка раздела в верхней панели. short — подпись на телефоне и планшете, если полная длинная; permission — видна только с этим правом;
 * headsOnly — только руководителям отделов (Задачи).
 */
export type SectionTab = {
  key: string;
  label: string;
  short?: string;
  href: string;
  icon: LucideIcon;
  /** Право кнопки; список — достаточно любого из них. */
  permission?: string | string[];
  headsOnly?: boolean;
  /** Только роли «Директор» (Согласования) — признак из /api/procurement/nav, не право. */
  approverOnly?: boolean;
  /** Короткое пояснение — в меню «Ещё» и в поиске разделов. */
  description?: string;
  /** Редкий раздел — всегда в «Ещё», даже если в строке есть место (закреплённый пользователем — в строке). */
  rare?: boolean;
};

/**
 * Раздел с кнопками в верхней панели (как в «Продажах»): какие кнопки и какая из них открыта для адреса.
 * keepPeriod — переносить период и план между кнопками (только «Продажи»).
 */
export type SectionDef = {
  id: "sales" | "hr" | "tasks" | "requests" | "procurement" | "production" | "analytik" | "finance" | "crm" | "goods" | "service" | "manage";
  label: string;
  /** Название модуля в верхней панели: «Продажи», «HR»… */
  title: string;
  /** Кнопка «назад» слева от названия: «Продажи», «Снабжение» и HR открываются из «Отделов». */
  back?: { href: string; label: string };
  tabs: SectionTab[];
  active: (pathname: string) => string | null;
  keepPeriod?: boolean;
  /** Знак модуля перед названием на компьютере — квадрат с AI-градиентом и иконкой («Аналитик»). */
  mark?: LucideIcon;
};

const toDepartments = { href: "/departments", label: "Назад к отделам" };

const under = (pathname: string, href: string) => pathname === href || pathname.startsWith(`${href}/`);

// Данные Verifix — тем, у кого есть доступ к HR (hr.department — признак из /api/auth/me); заявки на сотрудника — руководителям отделов и HR
// (hr.requests); подбор — по праву «Подбор». «Заявки» раньше «Подбора»: путь /hr/recruitment/requests — вкладка заявок.
const hrData = ["hr.department"];
const hrTabs: SectionTab[] = [
  { key: "overview", label: "Обзор", href: "/hr", icon: LayoutGrid, permission: hrData, description: "сводка дня и посещаемость" },
  { key: "employees", label: "Сотрудники", href: "/hr/employees", icon: Users, permission: hrData, description: "список и карточки сотрудников" },
  { key: "org", label: "Оргструктура", href: "/hr/org", icon: Network, permission: ["hr.org"], description: "кто кому подчиняется, ставки и вакансии" },
  { key: "attendance", label: "Посещаемость", href: "/hr/attendance", icon: DoorOpen, permission: hrData, description: "приходы и уходы по дням" },
  { key: "deviations", label: "Опоздания и отсутствия", short: "Опоздания", href: "/hr/deviations", icon: CalendarClock, permission: hrData, description: "кто опоздал или не пришёл" },
  { key: "timesheets", label: "Табели", href: "/hr/timesheets", icon: Table2, permission: hrData, description: "рабочее время за период" },
  { key: "reports", label: "Отчёты", href: "/hr/reports", icon: ChartColumn, permission: hrData, description: "отчёты по дисциплине" },
  { key: "requests", label: "Заявки на сотрудника", short: "Заявки", href: "/hr/recruitment/requests", icon: ClipboardList, permission: ["hr.requests"], description: "вакансии оргструктуры и заявки отделов" },
  { key: "replacements", label: "Заявки на замену", short: "Замены", href: "/hr/replacements", icon: UserRoundX, permission: ["hr.requests", "hr.read"], description: "кого заменить: план ниже 30% или выбор руководителя" },
  { key: "recruitment", label: "Подбор", href: "/hr/recruitment", icon: UserPlus, permission: ["hr.recruitment.read", "hr.recruitment.manage"], description: "вакансии, кандидаты, Telegram, HH, собеседования" },
];

export const taskTabs: SectionTab[] = [
  { key: "overview", label: "Обзор", href: "/tasks", icon: LayoutGrid, description: "сводка по задачам" },
  { key: "all", label: "Все задачи", short: "Все", href: "/tasks/all", icon: ListChecks, description: "все задачи, которые вам видны" },
  { key: "board", label: "Канбан", href: "/tasks/board", icon: KanbanSquare, description: "задачи по статусам" },
  { key: "my", label: "Мои задачи", short: "Мои", href: "/tasks/my", icon: UserRound, description: "назначенные вам" },
  { key: "department", label: "Задачи отдела", short: "Отдел", href: "/tasks/department", icon: UsersRound, description: "задачи вашего отдела" },
  { key: "archive", label: "Архив", href: "/tasks/archive", icon: Archive, description: "выполненные и отменённые" },
  { key: "suggestions", label: "Предложения AI", short: "AI", href: "/tasks/suggestions", icon: Sparkles, headsOnly: true, description: "задачи, которые предлагает AI" },
  { key: "projects", label: "Проекты", href: "/tasks/projects", icon: FolderKanban, description: "группы связанных задач" },
];

/**
 * «Заявки» (снабжение): обзор, все заявки — снабжению и директору (procurement.read), мои, заявки отдела — руководителям отделов,
 * категории — тем, кто их настраивает. Задачи снабжения — в «Задачах» (отдел «Снабжение»).
 */
export const requestTabs: SectionTab[] = [
  { key: "overview", label: "Обзор", href: "/requests", icon: LayoutGrid, description: "сводка по заявкам" },
  { key: "all", label: "Все заявки", short: "Все", href: "/requests/all", icon: ListChecks, permission: "procurement.read", description: "заявки всех отделов" },
  { key: "my", label: "Мои заявки", short: "Мои", href: "/requests/my", icon: UserRound, description: "ваши заявки на закупку" },
  { key: "department", label: "Заявки отдела", short: "Отдел", href: "/requests/department", icon: UsersRound, headsOnly: true, description: "заявки сотрудников отдела" },
  { key: "approvals", label: "Согласования", href: "/requests/approvals", icon: Gavel, approverOnly: true, description: "ждут вашего решения" },
  { key: "categories", label: "Настройки", href: "/requests/categories", icon: Tags, permission: "procurement.settings", description: "категории закупок" },
];

/**
 * «Снабжение»: к закупке (согласованные заявки — снабжение покупает и отмечает «Куплено»), тендеры (журнал закупок сырья через тендер) и
 * поставщики (снабжение, директор —
 * procurement.read), склад (остатки и каталог), заявки к выдаче, журнал движений, отчёты. Заказы поставщикам и приёмка — прежний путь:
 * в навигации их нет, старые заказы открываются по ссылкам.
 */
export const procurementTabs: SectionTab[] = [
  { key: "overview", label: "Обзор", href: "/procurement", icon: LayoutDashboard, description: "путь закупки и показатели" },
  { key: "buy", label: "К закупке", href: "/procurement/buy", icon: ShoppingBag, permission: "procurement.read", description: "согласованные заявки" },
  // Тендеры видит и кладовщик: принимает поставку по тендеру на склад.
  {
    key: "tenders",
    label: "Тендеры",
    href: "/procurement/tenders",
    icon: ScrollText,
    permission: ["procurement.read", "procurement.warehouse"],
    description: "журнал тендерных закупок",
  },
  // Поставки — приезд машин по тендерам: кладовщик отмечает и принимает, лаборатория проверяет, снабжение и аналитик следят.
  {
    key: "arrivals",
    label: "Поставки",
    href: "/procurement/arrivals",
    icon: Truck,
    permission: ["procurement.read", "procurement.warehouse", "quality.check"],
    description: "машины: качество, взвешивание, приёмка",
  },
  { key: "suppliers", label: "Поставщики", href: "/procurement/suppliers", icon: Building, permission: "procurement.read", description: "реестр и рейтинг" },
  { key: "stock", label: "Склад", href: "/procurement/stock", icon: Warehouse, description: "остатки и каталог" },
  { key: "batches", label: "Партии", href: "/procurement/batches", icon: CalendarClock, description: "сроки годности и остатки партий" },
  { key: "issue", label: "К выдаче", href: "/procurement/issue", icon: PackageCheck, description: "выдача со склада по заявкам" },
  { key: "movements", label: "Движения", href: "/procurement/movements", icon: ArrowLeftRight, description: "журнал прихода и расхода" },
  { key: "reports", label: "Отчёты", href: "/procurement/reports", icon: FileBarChart, permission: "procurement.read", description: "выгрузки по снабжению" },
];

/** Кто видит производство (рецептуры, задания, аналитику): производство, технолог, кладовщик, снабжение, директор, лаборатория. */
const productionViewers = ["production.read", "production.manage", "production.recipes", "production.operate", "procurement.warehouse", "procurement.read", "procurement.manage", "quality.check"];

/**
 * «Производство» (D5): обзор сырья и производства, задания на выпуск (выдача и возврат сырья по партиям, закрытие со сверкой нормы),
 * рецептуры с версиями, контроль качества сырья, отчёты.
 */
export const productionTabs: SectionTab[] = [
  { key: "overview", label: "Обзор", href: "/production", icon: LayoutDashboard, permission: productionViewers, description: "сырьё и производство на сегодня" },
  { key: "orders", label: "Задания", href: "/production/orders", icon: Factory, permission: productionViewers, description: "задания на выпуск и расход сырья" },
  { key: "recipes", label: "Технолог", href: "/production/technologist", icon: FlaskConical, permission: productionViewers, description: "техкарты, этапы, брак и расчёт сырья" },
  { key: "shifts", label: "Смены", href: "/production/shifts", icon: ClipboardList, permission: productionViewers, description: "сменные отчёты: замесы, выпечка, брак, упаковка" },
  { key: "quality", label: "Качество", href: "/production/quality", icon: ShieldCheck, description: "контроль качества партий сырья" },
  { key: "reports", label: "Отчёты", href: "/production/reports", icon: FileBarChart, permission: productionViewers, description: "партии, качество, расход и норма" },
];

/**
 * «Аналитик» (OneBase Intelligence): обзор и AI-аналитик — всем с правом раздела; разделы отделов — тем, кто видит данные отдела (без права
 * раздел пустой: данные решает backend); «Карта данных», прогнозы, риски, отчёты и история — всем с правом раздела.
 */
export const analytikTabs: SectionTab[] = [
  { key: "overview", label: "Обзор", href: "/analytik", icon: LayoutGrid, description: "состояние компании, показатели, риски и рекомендации" },
  { key: "chat", label: "AI-аналитик", short: "AI", href: "/analytik/chat", icon: Sparkles, description: "вопросы о любых данных OneBase на обычном языке" },
  { key: "pulse", label: "Пульс компании", short: "Пульс", href: "/analytik/pulse", icon: Activity, description: "главные события дня по всем отделам" },
  { key: "sales", label: "Продажи", href: "/analytik/sales", icon: ChartLine, permission: "sales.read", description: "выручка, план и прогноз, регионы" },
  { key: "production", label: "Производство", href: "/analytik/production", icon: Factory, permission: ["production.read", "production.manage", "procurement.read", "procurement.manage"], description: "план и факт, расход и норма, сколько можно произвести" },
  { key: "warehouse", label: "Склад", href: "/analytik/warehouse", icon: Warehouse, permission: ["procurement.read", "procurement.manage", "procurement.warehouse", "production.read", "production.manage"], description: "остатки сырья, расход, дни запаса, дефицит" },
  { key: "procurement", label: "Снабжение", href: "/analytik/procurement", icon: Truck, permission: ["procurement.read", "procurement.manage", "procurement.warehouse", "production.read", "production.manage"], description: "что, сколько и когда закупить" },
  { key: "finance", label: "Финансы", href: "/analytik/finance", icon: Wallet, permission: "finance.read", description: "оплаты, расходы на закупки" },
  { key: "hr", label: "Персонал", href: "/analytik/hr", icon: Users, permission: ["hr.read", "analytik.manage"], description: "посещаемость, отклонения, задачи отделов" },
  { key: "forecasts", label: "Прогнозы", href: "/analytik/forecasts", icon: TrendingUp, description: "прогнозы со сценариями и точностью" },
  { key: "risks", label: "Риски", href: "/analytik/risks", icon: TriangleAlert, description: "риски, отклонения, качество данных", rare: true },
  { key: "reports", label: "Отчёты", href: "/analytik/reports", icon: FileText, description: "управленческие отчёты Excel и PDF", rare: true },
  { key: "explore", label: "Срезы", href: "/analytik/explore", icon: Table2, description: "любой показатель по дням, регионам, товарным группам, агентам и точкам", rare: true },
  { key: "simulator", label: "Симулятор", href: "/analytik/simulator", icon: SlidersHorizontal, description: "сценарии «что если»: продажи, производство, сырьё, закупки, деньги", rare: true },
  { key: "data", label: "Карта данных", short: "Данные", href: "/analytik/data", icon: Network, description: "каталог всей базы: таблицы, связи, смысл", rare: true },
  { key: "history", label: "История", href: "/analytik/history", icon: History, description: "исследования и журнал запросов", rare: true },
];

/** «Финансы»: факт из 1С:Бухгалтерии — обзор, доходы и расходы, деньги, расчёты, счета, проводки, продажи и склад, отклонения. */
export const financeTabs: SectionTab[] = [
  { key: "overview", label: "Обзор", href: "/finance", icon: LayoutGrid, description: "выручка, прибыль, деньги, долги, запасы" },
  { key: "pnl", label: "Доходы и расходы", short: "P&L", href: "/finance/pnl", icon: ChartColumn, description: "отчёт о финансовых результатах по месяцам" },
  { key: "cash", label: "Деньги", href: "/finance/cash", icon: Wallet, description: "поступления, выплаты, остатки на счетах" },
  { key: "settlements", label: "Расчёты", href: "/finance/settlements", icon: Users, description: "дебиторка, кредиторка, просрочка" },
  { key: "accounts", label: "Счета", href: "/finance/accounts", icon: Table2, description: "оборотно-сальдовая ведомость" },
  { key: "operations", label: "Продажи и склад", short: "Продажи", href: "/finance/operations", icon: Factory, description: "продажи, закупки, себестоимость, запасы, производство" },
  { key: "directions", label: "Направления", href: "/finance/directions", icon: Layers, description: "выручка и валовая прибыль по направлениям бизнеса" },
  { key: "calendar", label: "Платёжный календарь", short: "Календарь", href: "/finance/calendar", icon: CalendarClock, description: "поступления и выплаты по неделям, разрывы" },
  { key: "loans", label: "Кредиты", href: "/finance/loans", icon: Landmark, description: "кредиты, займы, лизинг: график и остаток долга" },
  { key: "budget", label: "Бюджет", href: "/finance/budget", icon: Target, description: "план по статьям и факт из 1С по месяцам" },
  { key: "cashbook", label: "Наличные", href: "/finance/cashbook", icon: Banknote, description: "расходы наличными вне 1С", rare: true },
  { key: "entries", label: "Проводки", href: "/finance/entries", icon: ListChecks, description: "проводки и документы 1С", rare: true },
  { key: "anomalies", label: "Отклонения", href: "/finance/anomalies", icon: TriangleAlert, description: "что проверить: рост расходов, крупные и исправленные проводки", rare: true },
];

/** «CRM»: обзор, клиенты, сделки, шаги, оборудование у клиентов; справочники — руководителю продаж. */
export const crmTabs: SectionTab[] = [
  { key: "overview", label: "Обзор", href: "/crm", icon: LayoutGrid, description: "воронка, выручка, менеджеры, шаги" },
  { key: "clients", label: "Клиенты", href: "/crm/clients", icon: Building, description: "карточки клиентов, контакты, история" },
  { key: "deals", label: "Сделки", href: "/crm/deals", icon: KanbanSquare, description: "воронка продаж, договоры, графики платежей" },
  { key: "sales", label: "Продажи", href: "/crm/sales", icon: Receipt, description: "отгрузки расходников, оплаты, сводка, сверка с 1С" },
  { key: "debts", label: "Долги", href: "/crm/debts", icon: Wallet, description: "долги клиентов и просрочка оплаты" },
  { key: "requests", label: "Запросы", href: "/crm/requests", icon: Inbox, description: "запросы клиентов на расходники" },
  { key: "shipments", label: "ВЭД", href: "/crm/shipments", icon: Ship, description: "поставки оборудования: завод, путь, таможня, доставка, затраты" },
  { key: "lots", label: "Партии сырья", short: "Партии", href: "/crm/lots", icon: Boxes, description: "партии сырья: фуры, остаток, себестоимость кг, продажи и долги" },
  { key: "activities", label: "Шаги", href: "/crm/activities", icon: ListChecks, description: "следующие шаги и история контактов" },
  { key: "kpi", label: "KPI менеджеров", short: "KPI", href: "/crm/kpi", icon: Gauge, description: "сделки, продажи, деньги и контакты менеджеров за месяц, план" },
  { key: "equipment", label: "Оборудование", href: "/crm/equipment", icon: Factory, description: "оборудование у клиентов: гарантия, обслуживание" },
  { key: "settings", label: "Настройки", href: "/crm/settings", icon: SlidersHorizontal, permission: "crm.manage", description: "справочники CRM", rare: true },
];

export const goodsTabs: SectionTab[] = [
  { key: "stock", label: "Остатки", href: "/goods", icon: Package, description: "остатки по 1С, сколько хватит, когда заказать, что залежалось" },
  { key: "plan", label: "План закупок", short: "План", href: "/goods/plan", icon: Truck, description: "что и сколько заказать у поставщиков" },
  { key: "counts", label: "Пересчёт", href: "/goods/counts", icon: ClipboardCheck, description: "пересчёт склада и расхождения с 1С" },
];

export const serviceTabs: SectionTab[] = [
  { key: "tickets", label: "Заявки", href: "/service", icon: Wrench, description: "заявки клиентов: ремонт, ТО, гарантия, пусконаладка" },
  { key: "plan", label: "Плановое ТО", short: "ТО", href: "/service/plan", icon: CalendarClock, description: "когда обслуживать оборудование клиентов" },
  { key: "report", label: "Инженеры", href: "/service/report", icon: ChartColumn, description: "выезды, часы и работы инженеров за период" },
];

/** «Управление»: вопросы руководства и сводка по разделам (то же — утром в Telegram). */
export const manageTabs: SectionTab[] = [
  { key: "issues", label: "Вопросы", href: "/manage", icon: ClipboardList, description: "что решить: срочность, сфера, ответственный, срок, решение" },
  { key: "summary", label: "Сводка", href: "/manage/summary", icon: LayoutDashboard, description: "главное по разделам на сегодня и утренняя сводка в Telegram" },
];

export const sections: SectionDef[] = [
  {
    id: "manage",
    label: "Разделы управления",
    title: "Управление",
    mark: Gavel,
    tabs: manageTabs,
    // Карточка вопроса (/manage/issues/{id}) — во вкладке «Вопросы».
    active: (pathname) => (under(pathname, "/manage/summary") ? "summary" : under(pathname, "/manage") ? "issues" : null),
  },
  {
    id: "service",
    label: "Разделы сервиса",
    title: "Сервис",
    mark: Wrench,
    tabs: serviceTabs,
    // Карточка заявки (/service/{id}) — во вкладке «Заявки».
    active: (pathname) =>
      serviceTabs.find((t) => t.key !== "tickets" && under(pathname, t.href))?.key ?? (pathname === "/service" || pathname.startsWith("/service/") ? "tickets" : null),
  },
  {
    id: "goods",
    label: "Разделы товаров",
    title: "Товары",
    mark: Package,
    tabs: goodsTabs,
    active: (pathname) => (pathname === "/goods" ? "stock" : (goodsTabs.find((t) => t.key !== "stock" && under(pathname, t.href))?.key ?? null)),
  },
  {
    id: "crm",
    label: "Разделы CRM",
    title: "CRM",
    mark: Handshake,
    tabs: crmTabs,
    // Карточка клиента — «Клиенты», карточка сделки — «Сделки».
    active: (pathname) => (pathname === "/crm" ? "overview" : (crmTabs.find((t) => t.key !== "overview" && under(pathname, t.href))?.key ?? null)),
  },
  { id: "sales", label: "Разделы продаж", title: "Продажи", back: toDepartments, tabs: salesTabs, active: activeSalesTab, keepPeriod: true },
  {
    id: "hr",
    label: "Разделы HR",
    title: "HR",
    back: toDepartments,
    tabs: hrTabs,
    // Карточка сотрудника — «Сотрудники».
    active: (pathname) => (pathname === "/hr" ? "overview" : hrTabs.find((t) => t.key !== "overview" && under(pathname, t.href))?.key ?? null),
  },
  {
    id: "tasks",
    label: "Разделы задач",
    title: "Задачи",
    tabs: taskTabs,
    // Карточка задачи — «Все задачи» (ModuleNav подсвечивает список, откуда её открыли); страница отдела (/tasks/{код}) — «Задачи отдела».
    active: (pathname) => {
      if (pathname === "/tasks") return "overview";
      if (pathname.startsWith("/tasks/task/")) return "all";
      const fixed = taskTabs.find((t) => t.key !== "overview" && under(pathname, t.href));
      return fixed?.key ?? (pathname.startsWith("/tasks/") ? "department" : null);
    },
  },
  {
    id: "requests",
    label: "Разделы заявок",
    title: "Заявки",
    tabs: requestTabs,
    // Новая заявка — «Мои заявки»; карточка заявки — без подсветки (открывают из любого списка и из уведомления).
    active: (pathname) => {
      if (pathname === "/requests") return "overview";
      if (pathname === "/requests/new") return "my";
      return requestTabs.find((t) => t.key !== "overview" && under(pathname, t.href))?.key ?? null;
    },
  },
  {
    id: "procurement",
    label: "Разделы снабжения",
    title: "Снабжение",
    back: toDepartments,
    tabs: procurementTabs,
    // «Обзор» — сама страница раздела и журнал сводок; остальные — по началу адреса.
    active: (pathname) =>
      pathname === "/procurement" || under(pathname, "/procurement/digests") ? "overview" : (procurementTabs.find((t) => t.key !== "overview" && under(pathname, t.href))?.key ?? null),
  },
  {
    id: "production",
    label: "Разделы производства",
    title: "Производство",
    back: toDepartments,
    tabs: productionTabs,
    // Техкарты (/production/recipes) — внутри «Технолога».
    active: (pathname) =>
      pathname === "/production" ? "overview" : under(pathname, "/production/recipes") ? "recipes" : (productionTabs.find((t) => t.key !== "overview" && under(pathname, t.href))?.key ?? null),
  },
  {
    id: "finance",
    label: "Разделы финансов",
    title: "Финансы",
    back: toDepartments,
    tabs: financeTabs,
    // Карточка счёта — «Счета», документ — «Проводки».
    active: (pathname) =>
      pathname === "/finance" ? "overview" : under(pathname, "/finance/documents") ? "entries" : (financeTabs.find((t) => t.key !== "overview" && under(pathname, t.href))?.key ?? null),
  },
  {
    id: "analytik",
    label: "Разделы Аналитика",
    title: "Аналитик",
    mark: BrainCircuit,
    tabs: analytikTabs,
    // Чат (и его история), карточка таблицы и отчёта — внутри своих вкладок.
    active: (pathname) => (pathname === "/analytik" ? "overview" : (analytikTabs.find((t) => t.key !== "overview" && under(pathname, t.href))?.key ?? null)),
  },
];

const sectionBase: Record<SectionDef["id"], string> = {
  manage: "/manage",
  crm: "/crm",
  goods: "/goods",
  service: "/service",
  analytik: "/analytik",
  finance: "/finance",
  sales: "/sales",
  hr: "/hr",
  tasks: "/tasks",
  requests: "/requests",
  procurement: "/procurement",
  production: "/production",
};

/** Раздел страницы: «Продажи», «HR», «Задачи», «Заявки», «Снабжение», «Производство» — или null (в остальных разделах кнопок в шапке нет). */
export const sectionOf = (pathname: string): SectionDef | null =>
  sections.find((s) => (s.id === "sales" ? pathname.startsWith("/sales") : under(pathname, sectionBase[s.id]))) ?? null;
