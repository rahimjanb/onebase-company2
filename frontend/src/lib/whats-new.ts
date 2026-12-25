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
  | "warehouse";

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
  // Второе обновление 24.12: раздел «Склад» и карточки CRM этого же дня — их увидит и тот, кто ещё не открывал окно утром.
  version: "2026-12-24.2",
  date: "2026-12-24",
  forEveryone: true,
  steps: [
    {
      id: "warehouse",
      title: "Склад",
      tag: "new_section",
      icon: "warehouse",
      color: "cyan",
      heading: "Склад: всё, что есть, и все запчасти завода",
      description:
        "Новый раздел «Склад» в меню слева. В одной таблице — всё, что лежит на складе, и все запчасти из каталога завода, даже те, которых на складе нет. Ищите по артикулу, названию или русскому названию из каталога, отбирайте по категории, производителю и модели оборудования. В карточке позиции — остатки по складам, название в каталоге завода и на какие модели и узлы ставится деталь. Приход, выдача и списание — во вкладке «Остатки и операции».",
      descriptionShort: "Склад и каталог запчастей завода — в одной таблице.",
      bullets: [
        "Остаток, резерв, доступно и минимум",
        "Запчасти каталога, которых нет на складе",
        "На какие модели и узлы ставится деталь",
        "Цена закупки — только с правом",
      ],
      path: ["Склад"],
      route: "/warehouse",
      alt: "Склад: позиции со статусами «На складе», «Ниже минимума», «Только в каталоге»",
      need: { section: "/warehouse" },
    },
    {
      id: "deal-scheme",
      title: "Прямой договор",
      tag: "new",
      icon: "dealScheme",
      color: "violet",
      heading: "Прямой договор с заводом и комиссия продавца",
      description:
        "У сделки появился тип договора. «Через нас» — клиент покупает у нас, а мы у завода. «Прямой договор» — клиент заключает договор с заводом, а завод платит нам комиссию продавца: свой процент у каждой сделки. Комиссия видна плиткой в карточке сделки, в списке с пометкой «прямой договор», в выгрузке Excel и в обзоре CRM.",
      descriptionShort: "Тип договора у сделки и комиссия завода по прямым договорам.",
      bullets: [
        "«Через нас» или «Прямой договор»",
        "Комиссия — свой процент у сделки",
        "Сделки с комиссией стали прямыми",
        "Тип и комиссия — в выгрузке Excel",
      ],
      path: ["CRM", "Сделки"],
      route: "/crm/deals",
      alt: "Сделка: тип договора и плитка «Комиссия продавца»",
      need: { section: "/crm" },
    },
    {
      id: "deal-files",
      title: "Файлы договора",
      tag: "new",
      icon: "dealFiles",
      color: "accent",
      heading: "Договор — прямо в карточке сделки",
      description:
        "В карточке сделки — блок «Файлы договора»: подписанный договор, спецификации и сканы. Подходят PDF, Word, JPG и PNG до 5 МБ, до 10 файлов на сделку; формат проверяется по содержимому файла. Прикрепляет и удаляет менеджер сделки или руководитель продаж, скачать может любой сотрудник с доступом к CRM.",
      descriptionShort: "PDF, Word или фото договора — в карточке сделки.",
      bullets: [
        "PDF, Word, JPG, PNG — до 5 МБ",
        "До 10 файлов на сделку",
        "Видно, кто и когда загрузил",
        "Нажмите название — файл скачается",
      ],
      path: ["CRM", "Сделки", "Файлы договора"],
      route: "/crm/deals",
      alt: "Карточка сделки: блок «Файлы договора» со списком файлов",
      need: { section: "/crm" },
    },
    {
      id: "deal-quotes",
      title: "КП в сделке",
      tag: "new",
      icon: "dealQuotes",
      color: "cyan",
      heading: "КП по сделке и их история",
      description:
        "Блок «КП по сделке» в карточке сделки собирает её коммерческие предложения: «Новое КП» открывает КП с уже выбранными клиентом и сделкой, «Привязать КП» добавляет выставленное раньше. Сделку можно выбрать и в самом КП — поле «Сделка» в блоке «Документ». В «Истории по сделке» видны события КП: создано, выставлено, принято, отказ, перенос из другой сделки.",
      descriptionShort: "КП сделки — в её карточке, события КП — в истории.",
      bullets: [
        "«Новое КП» — клиент и сделка уже выбраны",
        "«Привязать КП» — уже выставленное",
        "Поле «Сделка» в самом КП",
        "События КП — в истории сделки",
      ],
      path: ["CRM", "Сделки", "КП по сделке"],
      route: "/crm/deals",
      alt: "Карточка сделки: КП по сделке и события КП в истории",
      need: { section: "/crm" },
    },
    {
      id: "quote-invoice",
      title: "КП из инвойса",
      tag: "new",
      icon: "quoteInvoice",
      color: "ok",
      heading: "Позиции КП — из PDF поставщика",
      description:
        "Кнопка «Из инвойса» в спецификации КП читает PDF-предложение или инвойс завода (Tipper Tie, REX-Technologie): артикулы, количество, цены со скидкой, оборудование, фрахт и сертификат. Отмеченные строки встают позициями «Под заказ» с русскими названиями из каталога запчастей, а фрахт и сертификат — в «Сертификат и логистика». Сумма строк сверяется с итогом документа.",
      descriptionShort: "PDF завода → позиции «Под заказ» со сверкой сумм.",
      bullets: [
        "PDF до 15 МБ и 50 страниц",
        "Русские названия из каталога запчастей",
        "Сверка суммы строк с итогом",
        "По «Инвойсу поставщика» КП находится поиском",
      ],
      path: ["CRM", "КП", "Из инвойса"],
      route: "/crm/quotes",
      alt: "Окно «Из инвойса поставщика»: распознанные позиции с галочками",
      need: { section: "/crm", anyOf: ["crm.cost"] },
    },
    {
      id: "supplier-payments",
      title: "Оплаты поставщику",
      tag: "new",
      icon: "supplierPayments",
      color: "warn",
      heading: "График оплат заводу по поставке ВЭД",
      description:
        "В карточке поставки ВЭД — блок «Оплаты поставщику»: строки графика со сроком и суммой, статусы «Оплачено», «Просрочено», «К оплате», итог «Оплачено … из …» и ближайший платёж. Заплатили не всё — остаток станет новой строкой с тем же сроком. Это те же строки, что в «Плановых платежах» и платёжном календаре. В сделке с договором «Через нас» — плитка «Поставщику»: сколько мы оплатили заводу и сколько у нас остаётся в сумах (получили от клиента − заплатили поставщику).",
      descriptionShort: "График оплат заводу, статусы и плитка «Поставщику» в сделке.",
      bullets: [
        "Отметка оплаты с курсом к суму",
        "Остаток — новой строкой с тем же сроком",
        "Платёж из календаря — «Из календаря»",
        "Суммы поставщика — только с правом",
      ],
      path: ["CRM", "ВЭД", "Оплаты поставщику"],
      route: "/crm/shipments",
      alt: "Поставка: оплаты поставщику со статусами и плитка «Поставщику»",
      need: { section: "/crm", anyOf: ["crm.cost", "finance.plan"] },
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
