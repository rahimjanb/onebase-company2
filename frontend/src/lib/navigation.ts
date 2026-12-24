/**
 * Какие разделы меню кому видны. Пункт показывается, если у пользователя есть хотя бы одно из прав пункта;
 * без списка прав — всем. Используется и в меню (Sidebar, MobileNav), и на страницах, чтобы не открывать скрытый раздел по ссылке.
 */

/** Общие разделы компании (Обзор, Отделы, Задачи, Отчёты): сотрудники отделов, директор, администратор. */
export const workspacePermissions = ["ai.agents.run", "sales.read", "finance.read", "work.tasks"];

export const navPermissions: Record<string, string[]> = {
  "/": workspacePermissions,
  // «Отделы» — вход в разделы отделов: виден, если открывается хотя бы один отдел (departments.open — признак, см. screenPermissions).
  "/departments": ["departments.open"],
  // «Продажи» OneBase — право «Продажи».
  "/sales": ["sales.read"],
  // CRM: клиенты, сделки, оборудование у клиентов, шаги — право crm.use; crm.manage без него раздел не открывает (API CRM — по crm.use).
  "/crm": ["crm.use"],
  // «Товары»: остатки по 1С, когда заказать, план закупок, пересчёт склада — право goods.read (вести — goods.manage, вместе с ним).
  "/goods": ["goods.read"],
  // «Склад»: всё, что есть на складе, и все запчасти каталога завода — продажам, сервису, «Товарам» и складу снабжения (что видно — решает backend).
  "/warehouse": ["crm.use", "service.use", "goods.read", "procurement.warehouse", "procurement.read", "procurement.manage", "quality.check"],
  // «Сервис»: заявки по оборудованию, выезды, плановое ТО — право service.use (инженер и руководитель сервиса — вместе с ним).
  "/service": ["service.use"],
  // «Управление»: вопросы руководства и утренняя сводка — право issues.use (все вопросы и закрытие — issues.manage, вместе с ним).
  "/manage": ["issues.use"],
  // Задачи — раздел пользователя (галочка «Задачи» в «Пользователях»); что из задач видно, решает backend.
  "/tasks": ["work.tasks"],
  // Заявки на закупку: свои — у всех ролей отделов; все — снабжению и директору; что видно, решает backend.
  "/requests": ["procurement.request", "procurement.read", "procurement.manage", "procurement.settings", "procurement.warehouse", "procurement.finance"],
  // Склад снабжения: кладовщик, снабжение, директор; склад и партии смотрит и лаборатория.
  "/procurement": ["procurement.warehouse", "procurement.read", "procurement.manage", "quality.check"],
  "/reports": workspacePermissions,
  "/base": ["files.read"],
  "/consultant": ["ai.agents.run"],
  // «Финансы»: факт из 1С:Бухгалтерии — право «Финансы» (finance.read).
  "/finance": ["finance.read"],
  // «Аналитик» (OneBase Intelligence): раздел по праву analytik.use; данные внутри — по остальным правам (решает backend).
  "/analytik": ["analytik.use"],
  "/data-manager": ["ai.data.manage"],
  // «AI-финансист»: документы через бота Telegram — право finagent.use (бот, группы, юрлица — finagent.manage, вместе с ним).
  "/finance-agent": ["finagent.use"],
  "/campaigns": ["telegram.campaigns"],
};

/** Порядок разделов в меню — по нему выбирается стартовая страница, если «Обзор» недоступен. */
const order = ["/", "/manage", "/crm", "/goods", "/service", "/departments", "/tasks", "/base", "/consultant", "/analytik", "/data-manager", "/finance-agent", "/campaigns", "/requests", "/procurement", "/warehouse"];

/** Метка страницы выключенного модуля в правах экрана (см. screenPermissions). */
const offMark = (href: string) => `module.off:${href}`;

export function canOpen(href: string, permissions: readonly string[]): boolean {
  if (permissions.includes(offMark(href))) return false;
  const need = navPermissions[href];
  return !need || need.some((p) => permissions.includes(p));
}

/** Свой раздел отдела в OneBase (продажи — CRM, сервис — заявки сервиса); у остальных отделов рабочий раздел — их задачи. */
const departmentSections: Record<string, string> = { sales: "/crm", service: "/service", supply: "/procurement", finance: "/finance" };

/**
 * Куда ведёт кнопка отдела: свой раздел (CRM, «Сервис», «Снабжение», «Финансы»), иначе задачи отдела; нет доступа — следующий доступный, и только в крайнем случае —
 * файлы отдела в «Общей базе».
 */
export function departmentHref(code: string, permissions: readonly string[]): string {
  const own = departmentSections[code];
  if (own && canOpen(own, permissions)) return own;
  if (canOpen("/tasks", permissions)) return `/tasks/${code}`;
  return canOpen("/base", permissions) ? `/base/${code}` : (own ?? "/departments");
}

/** Отделы раздела «Отделы» — в порядке карточек. */
export const departmentCodes = ["sales", "service", "supply", "finance", "marketing"] as const;

/**
 * Отдел доступен пользователю: открывается свой раздел отдела («Продажи», «Снабжение», «Финансы») или задачи отдела — свой отдел,
 * отдел, которым руководит, у руководства — все (departments — коды из /api/auth/me). Недоступные отделы нигде не показываются.
 */
export function departmentOpen(code: string, permissions: readonly string[], departments: readonly string[] | null | undefined): boolean {
  const own = departmentSections[code];
  return (own !== undefined && canOpen(own, permissions)) || (departments ?? []).includes(code);
}

/** Что из /api/auth/me меню и страницы проверяют как права. */
export type MeAccess = {
  permissions: readonly string[];
  departments?: readonly string[] | null;
  /** Страницы выключенных модулей (Modules:Disabled на сервере): не показываются и не открываются, даже без отдельного права. */
  offPages?: readonly string[] | null;
};

/**
 * Права экрана: права пользователя и признаки из /api/auth/me — departments.open (открывается хотя бы один отдел — пункт «Отделы»),
 * module.off:… (страницы выключенных модулей).
 */
export function screenPermissions(me: MeAccess): string[] {
  const base = [
    ...me.permissions,
    ...(me.offPages ?? []).map(offMark),
  ];
  return departmentCodes.some((code) => departmentOpen(code, base, me.departments)) ? [...base, "departments.open"] : base;
}

/** Первый доступный раздел — куда вести с главной у ролей без общих разделов (например, «Админ 2» → «Файлы»). */
export function homeFor(permissions: readonly string[]): string {
  return order.find((href) => canOpen(href, permissions)) ?? (permissions.length > 0 ? "/settings" : "/no-access");
}
