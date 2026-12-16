// Окно «Что нового» после обновления 1Base: содержимое релиза и правила показа. Тексты — по-русски, перевод — словарь i18n/uz/whatsNew.ts
// (интерфейс переводит их через t). Окно — components/whats-new/WhatsNew.tsx; отметку «просмотрено» хранит сервер (POST /api/auth/whats-new).
// Тест: node --test src/lib/whats-new.test.mjs.
import { canOpen } from "./navigation.ts";
import type { SalesScopeLevel } from "./sales/access.ts";

export type WhatsNewTag = "new_section" | "new" | "improved";
export type WhatsNewColor = "violet" | "accent" | "ok" | "warn" | "cyan";
export type WhatsNewIcon =
  | "battle"
  | "salesData"
  | "agentDay"
  | "assortment"
  | "forecast"
  | "recipients"
  | "shipments"
  | "skuDmp"
  | "outstock"
  | "agentsKpi"
  | "pulse"
  | "weeklyPdf"
  | "stockSale"
  | "corrections"
  | "quotes"
  | "quoteSettings"
  | "sheetsImport";

/**
 * Кому видна карточка: раздел меню (canOpen), любое из прав, «ИИ-агенты» (отделы, агентами которых управляет пользователь) и уровень охвата
 * «Продаж» (salesLevels; нет охвата — «Organization»: вся организация). Охват нужен, чтобы РМ и ТП не видели карточек страниц, закрытых им.
 */
export type WhatsNewNeed = { section?: string; anyOf?: string[]; agents?: boolean; salesLevels?: SalesScopeLevel[] };

export type WhatsNewStep = {
  id: string;
  /** Короткое имя — список шагов слева. */
  title: string;
  tag: WhatsNewTag;
  /** Иконка шага и схема превью (без данных: только подписи и формы). */
  icon: WhatsNewIcon;
  color: WhatsNewColor;
  heading: string;
  description: string;
  /** Описание на телефоне — короче. */
  descriptionShort: string;
  bullets: string[];
  /** «Где найти»: последний чип — ссылка на route. */
  path: string[];
  route: string;
  /** Подпись превью для экранного диктора. */
  alt: string;
  need: WhatsNewNeed;
};

export type WhatsNewRelease = {
  /** Ключ «показано / не показано»: дата релиза, второе обновление за день — «2026-11-13.2» (сервер: WhatsNew.Normalize). */
  version: string;
  /** День релиза (Ташкент): пользователям, созданным с этого дня, окно не показывается — для них всё и так новое (кроме forEveryone). */
  date: string;
  /** Показать и тем, кого завели после релиза: карточки — короткая инструкция к разделам для новых сотрудников. */
  forEveryone?: boolean;
  steps: WhatsNewStep[];
};

export const TAG_LABEL: Record<WhatsNewTag, string> = { new_section: "Новый раздел", new: "Новое", improved: "Улучшено" };

/** Текущий релиз. Новый релиз — новая версия и свои шаги: окно появится у всех ещё раз. Прошлые релизы — в docs/whats-new.md. */
export const CURRENT_RELEASE: WhatsNewRelease = {
  version: "2026-12-17",
  date: "2026-12-17",
  forEveryone: true,
  steps: [
    {
      id: "stock-sale",
      title: "Продажа со склада",
      tag: "new",
      icon: "stockSale",
      color: "accent",
      heading: "Отгрузка сразу списывает товар со склада",
      description:
        "В «Новой отгрузке» выберите товар склада — рядом видно, сколько его доступно. Продажа и списание со склада проводятся одной операцией с номером SL-…: если товара не хватает, не записывается ничего.",
      descriptionShort: "Продажа и списание со склада — одной операцией.",
      bullets: [
        "Остаток товара виден прямо в форме",
        "Не хватает товара — продажа не проводится",
        "Двойное нажатие не создаёт вторую продажу",
        "Одновременные продажи не уводят склад в минус",
      ],
      path: ["CRM", "Продажи", "Новая отгрузка"],
      route: "/crm/sales",
      alt: "Форма отгрузки: товар склада с доступным остатком",
      need: { section: "/crm" },
    },
    {
      id: "corrections",
      title: "Отмена и исправление",
      tag: "improved",
      icon: "corrections",
      color: "warn",
      heading: "Ничего не удаляется: отмена и исправление с причиной",
      description:
        "Продажу и оплату больше нельзя удалить — только отменить или исправить с причиной. Отменённая продажа возвращает товар на склад, исправление пишется в журнал: что было, что стало, кто и когда. Долги и сводки пересчитываются сами.",
      descriptionShort: "Отмена и исправление продаж и оплат — с причиной и журналом.",
      bullets: [
        "Отмена продажи возвращает товар на склад",
        "Исправление — с причиной, «было → стало»",
        "Оплату тоже можно отменить или исправить",
        "Долги и сводки пересчитываются сами",
      ],
      path: ["CRM", "Продажи", "Отгрузки"],
      route: "/crm/sales?view=journal",
      alt: "Журнал исправлений: было и стало, причина",
      need: { section: "/crm" },
    },
    {
      id: "quotes",
      title: "Коммерческие предложения",
      tag: "new_section",
      icon: "quotes",
      color: "violet",
      heading: "КП с ценой по марже и PDF",
      description:
        "КП собирается из позиций «в наличии», «под заказ» и «работа». Цена считается от себестоимости по марже: 40 % — доля в цене, не наценка; у строки можно задать свою. Под заказ — с долей сертификата, логистики и пошлиной, НДС 12 % сверху. Готовое КП — PDF по вашему образцу.",
      descriptionShort: "Цена по марже, под заказ — с логистикой и пошлиной, PDF.",
      bullets: [
        "Маржа 40 % по умолчанию, у строки — своя",
        "Под заказ: сертификат, логистика и пошлина",
        "Черновик → выставлено → принято или отказ",
        "«Скачать PDF» и «Открыть PDF» для печати",
      ],
      path: ["CRM", "КП"],
      route: "/crm/quotes",
      alt: "КП: позиции, маржа, итог с НДС и кнопка PDF",
      need: { section: "/crm" },
    },
    {
      id: "quote-settings",
      title: "Реквизиты для КП",
      tag: "new",
      icon: "quoteSettings",
      color: "cyan",
      heading: "Реквизиты, логотип и условия КП",
      description:
        "Заполните реквизиты компании, логотип и цвет — они попадут в шапку, подпись и подвал PDF. Здесь же — маржа, НДС, пошлина, округление, условия оплаты и поставки по умолчанию. Пока не указано название поставщика, кнопки PDF в КП неактивны.",
      descriptionShort: "Реквизиты, логотип и значения КП по умолчанию.",
      bullets: [
        "Реквизиты, логотип и цвет для PDF",
        "Маржа, НДС, пошлина и округление по умолчанию",
        "Без названия поставщика PDF не формируется",
      ],
      path: ["CRM", "Настройки", "Коммерческие предложения (КП)"],
      route: "/crm/settings",
      alt: "Настройки КП: реквизиты, логотип, маржа и НДС",
      need: { section: "/crm", anyOf: ["crm.manage"] },
    },
    {
      id: "sheets-import",
      title: "Перенос из Google-таблиц",
      tag: "new",
      icon: "sheetsImport",
      color: "ok",
      heading: "Все данные из Google-таблиц — в OneBase",
      description:
        "Скачайте таблицу CRM или каталог запчастей в Excel (.xlsx) и загрузите сюда. Сначала предпросмотр: сколько клиентов, продаж, ремонтов и товаров, ошибки, возможные дубли и строки без пары — в базе ничего не меняется. Записывается только после подтверждения, отчёт хранится.",
      descriptionShort: "Предпросмотр, запись после подтверждения, отчёт.",
      bullets: [
        "Клиенты, сделки, история, сервис, продажи, оплаты, склад",
        "Каталог запчастей: 13 тыс. деталей по моделям",
        "Повторная загрузка не задваивает",
        "Правки в таблице — исправления с журналом",
      ],
      path: ["CRM", "Настройки", "Перенос из Google-таблиц"],
      route: "/crm/settings/sheets-import",
      alt: "Предпросмотр переноса: клиенты, продажи, ремонты, товары, ошибки",
      need: { section: "/crm", anyOf: ["crm.manage"] },
    },
  ],
};

/** Права экрана (screenPermissions — с признаками из /api/auth/me), отделы ИИ-агентов и уровень охвата «Продаж» (null — вся организация). */
export type WhatsNewAccess = { permissions: readonly string[]; agentDepartments?: readonly string[] | null; salesLevel?: SalesScopeLevel | null };

/** Карточка открыта пользователю: нет доступа к разделу — её нет в окне, нумерация шагов пересчитывается. */
export function stepOpen(step: WhatsNewStep, access: WhatsNewAccess): boolean {
  const { section, anyOf, agents, salesLevels } = step.need;
  if (section && !canOpen(section, access.permissions)) return false;
  if (anyOf && !anyOf.some((p) => access.permissions.includes(p))) return false;
  if (agents && !(access.agentDepartments?.length ?? 0)) return false;
  if (salesLevels && !salesLevels.includes(access.salesLevel ?? "Organization")) return false;
  return true;
}

export const visibleSteps = (release: WhatsNewRelease, access: WhatsNewAccess): WhatsNewStep[] => release.steps.filter((s) => stepOpen(s, access));

/** Как на сервере (WhatsNew.Compare): по дню, затем по номеру за день («2026-11-13.2» после «2026-11-13»). */
export function compareVersions(a: string, b: string): number {
  const [dayA, partA = "0"] = a.split(".");
  const [dayB, partB = "0"] = b.split(".");
  return dayA !== dayB ? (dayA < dayB ? -1 : 1) : Number(partA) - Number(partB);
}

/** Окно этой версии уже закрыто (на сервере или в этом браузере; закрыто более новое — тоже). */
export const seenRelease = (seen: string | null | undefined, version: string): boolean => !!seen && compareVersions(seen, version) >= 0;

/** Ключ браузера: свой у каждого пользователя (в одном браузере могут работать двое). */
export const seenKey = (userId: string) => `onebase.whatsNew.seen.${userId}`;

export type WhatsNewUser = { whatsNewSeen?: string | null; createdAt?: string | null };

/**
 * Показать окно самому (не по «Профиль → Что нового»): есть хоть одна открытая пользователю карточка, версия не закрыта ни на сервере, ни в
 * этом браузере (запрос мог не дойти — повторно окно не показывается), и пользователь пришёл до дня релиза (по Ташкенту) или релиз — для всех.
 */
export function shouldShow(release: WhatsNewRelease, user: WhatsNewUser, localSeen: string | null, steps: number): boolean {
  if (steps === 0 || seenRelease(user.whatsNewSeen, release.version) || seenRelease(localSeen, release.version)) return false;
  return !!release.forEveryone || !user.createdAt || new Date(user.createdAt).getTime() < new Date(`${release.date}T00:00:00+05:00`).getTime();
}

/** Русское склонение: pluralRu(7, ["нововведение", "нововведения", "нововведений"]) → «нововведений»; по-узбекски форма одна (словарь). */
export function pluralRu(n: number, forms: [string, string, string]): string {
  const mod10 = n % 10;
  const mod100 = n % 100;
  if (mod10 === 1 && mod100 !== 11) return forms[0];
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return forms[1];
  return forms[2];
}
