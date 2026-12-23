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
  | "financeAgent";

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
  version: "2026-12-23",
  date: "2026-12-23",
  forEveryone: true,
  steps: [
    {
      id: "home",
      title: "Новый «Обзор»",
      tag: "improved",
      icon: "homeOverview",
      color: "accent",
      heading: "Главное за день — на одном экране",
      description:
        "«Обзор» собран заново для компьютера и телефона: «Требует внимания», показатели со сравнением с прошлым месяцем, продажи, деньги (когда подключена 1С), операции, люди и задачи, вопросы руководства и лента дня. Каждый блок загружается сам и обновляется раз в 5 минут; блоков без ваших прав нет.",
      descriptionShort: "«Требует внимания», показатели и блоки разделов — обновляются сами.",
      bullets: [
        "«Требует внимания» — первым",
        "Сравнение с прошлым месяцем",
        "Ошибка в блоке — «Повторить» только для него",
        "Экспорт сводки в Excel или PDF",
      ],
      path: ["Обзор"],
      route: "/",
      alt: "Обзор: требует внимания, показатели и блоки разделов",
      need: { section: "/" },
    },
    {
      id: "crm-deals",
      title: "Обзор CRM и «Сделки»",
      tag: "new",
      icon: "dealsBoard",
      color: "violet",
      heading: "Обзор CRM и воронка сделок на доске",
      description:
        "«Обзор CRM» — показатели за год с выбором года, долги клиентов с долей просрочки, воронка открытых сделок по валютам, причины проигрыша, оплаты, гарантия и менеджеры. «Сделки» — доска по этапам: у каждого этапа число сделок и сумма, в том числе с учётом вероятности. Новую сделку можно создать сразу на нужном этапе.",
      descriptionShort: "Показатели CRM за год и доска сделок по этапам.",
      bullets: [
        "Год — переключателем",
        "Итоги этапа по валютам и с вероятностью",
        "Сделка создаётся сразу на этапе",
        "«Экспорт» обзора и сделок в Excel",
      ],
      path: ["CRM", "Сделки"],
      route: "/crm/deals",
      alt: "Доска сделок: этапы с итогами и карточки сделок",
      need: { section: "/crm" },
    },
    {
      id: "sale-lines",
      title: "Отгрузка и накладная",
      tag: "improved",
      icon: "saleLines",
      color: "ok",
      heading: "Несколько позиций в одной отгрузке и накладная",
      description:
        "В «Новой отгрузке» — несколько позиций одной продажей: у каждой видно остаток «сейчас → после», больше остатка сохранить нельзя. В окне — долг и просрочка клиента, срок оплаты ставится по отсрочке. По любой проведённой продаже — «Накладная»: бланк «Накладной лист» в Excel с реквизитами из настроек КП.",
      descriptionShort: "Несколько позиций, долг клиента в окне, накладная в Excel.",
      bullets: [
        "Остаток «сейчас → после» у каждой позиции",
        "Долг и просрочка клиента — в окне",
        "Срок оплаты — по отсрочке или договору",
        "«Накладная» по продаже — Excel",
      ],
      path: ["CRM", "Продажи", "Новая отгрузка"],
      route: "/crm/sales",
      alt: "Отгрузка: позиции с остатком до и после, кнопка «Накладная»",
      need: { section: "/crm" },
    },
    {
      id: "quote-units",
      title: "Новое КП",
      tag: "improved",
      icon: "quoteUnits",
      color: "violet",
      heading: "КП: маржа у строки и оборудование клиента",
      description:
        "Экран КП собран заново: у каждой строки своя маржа, в итоге — выручка, себестоимость, прибыль, маржа и наценка. Курс ЦБ — на дату КП, черновик сохраняется сам. В КП можно выбрать несколько единиц оборудования клиента и привязать позиции к своей единице: в PDF они идут группами, а в карточке клиента у единицы — история КП.",
      descriptionShort: "Маржа у строки, курс ЦБ, позиции по единицам оборудования.",
      bullets: [
        "Своя маржа у строки, итоговая маржа",
        "Курс ЦБ на дату КП",
        "Позиции — по единицам оборудования",
        "Себестоимость видна только с правом",
      ],
      path: ["CRM", "КП"],
      route: "/crm/quotes",
      alt: "КП: позиции по единицам оборудования, маржа и курс ЦБ",
      need: { section: "/crm" },
    },
    {
      id: "service-cycle",
      title: "Сервис: полный цикл",
      tag: "new",
      icon: "serviceCycle",
      color: "warn",
      heading: "Заявка сервиса — от обращения до закрытия",
      description:
        "Гарантия и платный ремонт ведутся в одной заявке: диагноз, выезды, запчасти со склада и под заказ, КП из заявки, предоплата и счёт. Чего нет на складе, уходит заявкой в снабжение. Наличные инженера проходят через кассу сервиса. Выполнить заявку можно, только когда закрыты все обязательные операции.",
      descriptionShort: "Гарантия и ремонт, запчасти, КП, оплаты и касса — в одной заявке.",
      bullets: [
        "Гарантия — списание без продажи",
        "КП, предоплата и счёт из заявки",
        "Наличные инженера — через кассу",
        "Возврат запчастей без двойного списания",
      ],
      path: ["Сервис", "Заявки"],
      route: "/service",
      alt: "Заявка сервиса: этапы от обращения до закрытия",
      need: { section: "/service" },
    },
    {
      id: "goods-stock",
      title: "Остатки и план закупок",
      tag: "improved",
      icon: "goodsStock",
      color: "cyan",
      heading: "Остатки по срочности и план по поставщикам",
      description:
        "«Остатки» сразу показывают, что заканчивается: сортировка по срочности, полоса «Хватит на» с отметкой срока поставки и свежесть данных 1С. «План закупок» собран по поставщикам — с суммой в их валюте и заказом в CSV. Пока 1С не подключена, остатки можно загрузить из файла ведомости.",
      descriptionShort: "Что заканчивается, что заказать и у кого.",
      bullets: [
        "«Хватит на» со сроком поставки",
        "План по поставщикам, «Заказ CSV»",
        "Остатки из файла, пока нет 1С",
        "Ошибка в файле — не загружается ничего",
      ],
      path: ["Товары", "Остатки"],
      route: "/goods",
      alt: "Остатки: товары с полосой «Хватит на» и сроком поставки",
      need: { section: "/goods" },
    },
    {
      id: "procurement-process",
      title: "Заявки по этапам",
      tag: "new",
      icon: "process",
      color: "accent",
      heading: "Заявка на закупку идёт по этапам процесса",
      description:
        "У каждого типа закупки свой процесс: согласования, КП поставщика, оплаты, заказ, приёмка и выдача. В карточке заявки видно, на каком она этапе, кто исполнитель и не просрочен ли этап. Этапы, где исполнитель вы, собраны в «Мои этапы»; уведомления приходят в колокольчик и на телефон. AI-консультант снабжения подскажет, где застряла заявка, но ничего в ней не меняет.",
      descriptionShort: "Этапы, исполнители и просрочка — в карточке, свои этапы — в «Мои этапы».",
      bullets: [
        "Этапы и исполнители — в карточке заявки",
        "«Мои этапы» — что ждёт вас",
        "Журнал процесса: кто и когда",
        "Уведомления в колокольчик и на телефон",
      ],
      path: ["Заявки", "Мои этапы"],
      route: "/requests/steps",
      alt: "Процесс заявки: пройденные этапы, текущий и следующие",
      need: { section: "/requests" },
    },
    {
      id: "procurement-payments",
      title: "Финансы закупок",
      tag: "new",
      icon: "payments",
      color: "ok",
      heading: "Платежи по графику и «Финансы закупок»",
      description:
        "График платежей строится сам по условиям оплаты: предоплата клиента, оплаты поставщику, сроки от событий заявки. Оплаченным платёж считается только по выписке банка или по отметке финансов — после отметки процесс сразу идёт дальше. «Финансы закупок» показывают закупку, продажу, прибыль, просроченные и ближайшие платежи.",
      descriptionShort: "График из условий оплаты, «оплачено» — по выписке или отметке финансов.",
      bullets: [
        "График — из условий оплаты",
        "«Оплачено» — только выписка или финансы",
        "Просроченные и ближайшие платежи",
        "Прибыль — по заявкам с закупкой",
      ],
      path: ["Заявки", "Финансы закупок"],
      route: "/requests/finance",
      alt: "Платежи заявки: оплачено, ожидает оплаты, просрочка оплаты",
      need: { section: "/requests", anyOf: ["procurement.finance", "finance.plan"] },
    },
    {
      id: "procurement-setup",
      title: "Настройки закупок",
      tag: "new_section",
      icon: "procurementSetup",
      color: "violet",
      heading: "Процессы закупок, уведомления и автоматизация",
      description:
        "Для каждого типа закупки — свой процесс на схеме: этапы, кто согласует, сроки и условия перехода. Здесь же условия оплаты, поставщики, ответственные, документы и календарь. Уведомления «Скоро платёж» и «Просрочка оплаты» уже созданы, а правила «Если → Тогда» собираются из готовых событий и действий — без кода. Правила ничего не согласуют и не оплачивают сами.",
      descriptionShort: "Схема процесса, условия оплаты, уведомления и правила «Если → Тогда».",
      bullets: [
        "Схема этапов для каждого типа",
        "Условия оплаты и ответственные",
        "Уведомления о платежах — уже созданы",
        "Правило срабатывает по заявке один раз",
      ],
      path: ["Настройки", "Закупки"],
      route: "/settings/procurement",
      alt: "Конструктор процесса: этапы на схеме и правило «Если → Тогда»",
      need: { anyOf: ["procurement.workflow", "procurement.terms", "procurement.settings"] },
    },
    {
      id: "roles",
      title: "Роли и права",
      tag: "new",
      icon: "roles",
      color: "warn",
      heading: "Свои роли и права — галочками",
      description:
        "На вкладке «Роли» — все роли: системные и свои, отдел, сотрудники и права по группам. Создайте роль или измените права галочками — права сотрудников с этой ролью пересчитываются сразу. Выдать роли можно только те права, что есть у вас; каждое изменение пишется в журнал аудита.",
      descriptionShort: "Роли и права галочками, изменения — в журнале аудита.",
      bullets: [
        "Права по группам, галочками",
        "Выдать можно только свои права",
        "Роль с сотрудниками не удаляется",
        "Изменения — в журнале аудита",
      ],
      path: ["Настройки", "Пользователи и роли", "Роли"],
      route: "/settings/users/roles",
      alt: "Роли: права по группам галочками",
      need: { anyOf: ["users.manage"] },
    },
    {
      id: "finance-agent",
      title: "AI-финансист",
      tag: "new_section",
      icon: "financeAgent",
      color: "cyan",
      heading: "Документы через Telegram и движение денег",
      description:
        "Присылайте боту в Telegram счета, договоры, фото и выписки — в личку или в группу своего юрлица: бот проверяет файл, не принимает повторы и сохраняет оригинал. ДДС показывает движение денег по юрлицам и месяцам: факт — только подтверждённые операции, обязательства — неоплаченное в платёжном календаре, прогноз — графики оплат сделок CRM.",
      descriptionShort: "Документы — боту в Telegram, ДДС: факт, обязательства, прогноз.",
      bullets: [
        "Привязка Telegram — по коду со страницы",
        "Повторы и опасные файлы не принимаются",
        "Выписки Excel и CSV, статья — по правилам",
        "Оплата сверяется с обязательством",
      ],
      path: ["AI-финансист", "ДДС"],
      route: "/finance-agent/cash-flow",
      alt: "AI-финансист: документ из Telegram и ДДС по месяцам",
      need: { section: "/finance-agent" },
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
