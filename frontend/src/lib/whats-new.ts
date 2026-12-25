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
  | "sheetsImport"
  | "homeOverview"
  | "dealsBoard"
  | "saleLines"
  | "quoteUnits"
  | "serviceCycle"
  | "goodsStock"
  | "process"
  | "payments"
  | "procurementSetup"
  | "roles"
  | "financeAgent"
  | "dealScheme"
  | "dealFiles"
  | "dealQuotes"
  | "quoteInvoice"
  | "supplierPayments"
  | "warehouse"
  | "goodsOrders"
  | "goodsUnrecorded"
  | "goodsSales";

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
  // 26.12: «Товары» — заказано и заявка из плана, не списано в 1С и склад по категориям, продажи из файла и напоминания.
  version: "2026-12-26",
  date: "2026-12-26",
  forEveryone: true,
  steps: [
    {
      id: "goods-orders",
      title: "Заказано и заявка",
      tag: "new",
      icon: "goodsOrders",
      color: "accent",
      heading: "Заказано — план не просит заказать ещё раз",
      description:
        "В карточке товара и в «Плане закупок» — «Отметить заказ»: сколько заказали, у кого и когда ждём. Заказанное, но ещё не пришедшее, план вычитает, и позиция не попадает в «Заказать сейчас». Заказ закрывается сам, когда закупки 1С покроют его количество, или вручную — «Пришло». У поставщика в плане — «Заказ Excel» (бланк заказа для поставщика) и «Заявка»: новая заявка на закупку сразу с его позициями. Отмечать заказы и создавать заявку может тот, кто ведёт товары.",
      descriptionShort: "«Отметить заказ», бланк поставщику в Excel и заявка из плана.",
      bullets: [
        "Заказ закрывают закупки 1С или «Пришло»",
        "Заказ — целыми коробками",
        "Бланк заказа поставщику в Excel",
        "Заявка на закупку с позициями поставщика",
      ],
      path: ["Товары", "План закупок"],
      route: "/goods/plan",
      alt: "План закупок: позиции поставщика с отметкой «Заказано» и кнопки «Отметить заказ», «Заявка», «Заказ Excel»",
      need: { section: "/goods" },
    },
    {
      id: "goods-unrecorded",
      title: "Не списано в 1С",
      tag: "new",
      icon: "goodsUnrecorded",
      color: "warn",
      heading: "Фактический склад, недостача и лишний запас",
      description:
        "Недостача после пересчёта видна в «Не списано в 1С», пока её не спишут в 1С или не отметят «Учтено в 1С» в пересчёте. «Фактический склад» — запас без неё: от него считаются «Хватит на» и план. «Склад по категориям» — запас по группам 1С и их доля, «Лишний запас» — товары, которых хватит на 6 месяцев и больше, и сколько денег в них стоит. В карточке товара — позиция «Склада» с тем же артикулом. Маржу товара видят только те, кому открыта себестоимость.",
      descriptionShort: "Недостача до списания в 1С, склад по группам и лишний запас.",
      bullets: [
        "Плитка и вкладка «Не списано в 1С»",
        "«Учтено в 1С» в пересчёте",
        "Склад по группам 1С с долей",
        "Маржа — только с правом",
      ],
      path: ["Товары", "Остатки"],
      route: "/goods",
      alt: "Остатки: склад по категориям с долей групп и плитки «Фактический склад», «Не списано в 1С», «Лишний запас»",
      need: { section: "/goods" },
    },
    {
      id: "goods-sales",
      title: "Продажи и напоминания",
      tag: "improved",
      icon: "goodsSales",
      color: "ok",
      heading: "Продажи из Excel, страховой запас и напоминания",
      description:
        "Пока продажи не приходят из 1С, загрузите журнал продаж из Excel — расход, план и маржа посчитаются по нему. У товара — «Страховой запас, мес» (по умолчанию месяц): «срочно» — запаса меньше, чем на срок поставки плюс этот запас, и «В коробке, шт» — план заказывает целыми коробками. Каждое утро тем, кто ведёт товары, приходит уведомление о позициях, которые попали в «Заказать сейчас» или ниже минимума. «Остатки» и план скачиваются в Excel.",
      descriptionShort: "Продажи из Excel, страховой запас, коробки и утренние уведомления.",
      bullets: [
        "Журнал продаж 1С из Excel",
        "Страховой запас — по умолчанию месяц",
        "Уведомление «пора заказать»",
        "Остатки и план — в Excel",
      ],
      path: ["Товары", "Остатки"],
      route: "/goods",
      alt: "Загрузка продаж из Excel и уведомление «Товары: пора заказать»",
      need: { section: "/goods" },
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
