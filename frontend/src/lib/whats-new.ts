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
  | "screening"
  | "recipients"
  | "hhSearch"
  | "matchScore"
  | "hhCard"
  | "contacts"
  | "questions"
  | "interview"
  | "intents"
  | "shipments"
  | "skuDmp"
  | "outstock"
  | "agentsKpi"
  | "vacancySync"
  | "resume"
  | "pulse"
  | "orgStructure"
  | "replacements"
  | "orgVacancies"
  | "staffing"
  | "hhRefresh"
  | "freshness"
  | "telegramHr"
  | "weeklyPdf";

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
  /** День релиза (Ташкент): пользователям, созданным с этого дня, окно не показывается — для них всё и так новое. */
  date: string;
  steps: WhatsNewStep[];
};

export const TAG_LABEL: Record<WhatsNewTag, string> = { new_section: "Новый раздел", new: "Новое", improved: "Улучшено" };

/** Текущий релиз. Новый релиз — новая версия и свои шаги: окно появится у всех ещё раз. Прошлые релизы — в docs/whats-new.md. */
export const CURRENT_RELEASE: WhatsNewRelease = {
  version: "2026-12-08",
  date: "2026-12-08",
  steps: [
    {
      id: "org-structure",
      title: "Оргструктура",
      tag: "new_section",
      icon: "orgStructure",
      color: "accent",
      heading: "Штатное расписание — в OneBase",
      description:
        "Кто кому подчиняется — от директоров до регионов и их СВР. На каждом уровне видно, сколько ставок, сколько занято и сколько вакансий, итоги сходятся сами. Каждое изменение сохраняется в истории.",
      descriptionShort: "Дерево отделов: ставки, занятые места и вакансии на каждом уровне.",
      bullets: [
        "Цвет полосы — насколько укомплектован уровень",
        "Поиск по ФИО, роли и региону, фильтр «Без СВР»",
        "У региона — его ТП и выполнение плана",
        "Excel и PDF дерева",
      ],
      path: ["HR", "Оргструктура"],
      route: "/hr/org",
      alt: "Дерево оргструктуры: директор, РОП, PM и регионы со ставками",
      need: { anyOf: ["hr.org"] },
    },
    {
      id: "replacements",
      title: "Заявки на замену",
      tag: "new",
      icon: "replacements",
      color: "violet",
      heading: "Кого заменить — подскажет OneBase",
      description:
        "OneBase предлагает ТП, которые три закрытых месяца подряд выполнили план меньше чем на 30%. HR подтверждает замену или оставляет агента с причиной, руководитель может выдвинуть своего. Заявка становится вакансией с поиском на HeadHunter.",
      descriptionShort: "ТП ниже 30% плана три месяца подряд — заявка на замену в один клик.",
      bullets: [
        "План и факт по месяцам — как в «Продажах»",
        "«Оставить» — до следующего закрытого месяца",
        "Задача СВР или PM прямо из карточки агента",
        "«+1 вакансия» в штатном расписании",
      ],
      path: ["HR", "Заявки на замену"],
      route: "/hr/replacements",
      alt: "Список ТП на замену с выполнением плана по трём месяцам",
      need: { anyOf: ["hr.read", "hr.requests"] },
    },
    {
      id: "org-vacancies",
      title: "Вакансии оргструктуры",
      tag: "new",
      icon: "orgVacancies",
      color: "accent",
      heading: "Заявка на сотрудника — по ставке",
      description:
        "В «Заявках на сотрудника» — все ставки с вакансиями из оргструктуры: сколько уже в заявках и сколько свободно. Руководитель подаёт заявку по своей ветке, HR сразу открывает вакансию и запускает поиск на HeadHunter.",
      descriptionShort: "Ставки с вакансиями из оргструктуры: заявка и вакансия в один шаг.",
      bullets: [
        "Людей в заявке — не больше свободных ставок",
        "Руководитель видит только свою ветку",
        "Заявки отделов — на второй вкладке",
      ],
      path: ["HR", "Заявки на сотрудника"],
      route: "/hr/recruitment/requests",
      alt: "Ставки оргструктуры с вакансиями: в заявке и свободно",
      need: { anyOf: ["hr.requests"] },
    },
    {
      id: "staffing",
      title: "Кадры на «Обзоре»",
      tag: "new",
      icon: "staffing",
      color: "warn",
      heading: "Сколько людей не хватает — на главной",
      description:
        "На главном экране под показателями — блок «Кадры: нехватка и замены»: сколько ставок свободно и сколько из них уже ищут, где не хватает людей больше всего, регионы без СВР и ТП на замену.",
      descriptionShort: "Нехватка людей, вакансии и замены — сразу на главном экране.",
      bullets: [
        "«Без вакансии» — ставки, на которые HR ещё не открыл поиск",
        "Клик по строке — нужное место в оргструктуре",
        "«Подобрать замену» — заявка в HR в один клик",
      ],
      path: ["Обзор"],
      route: "/",
      alt: "Блок «Кадры»: пять показателей, нехватка по подразделениям и ТП на замену",
      need: { anyOf: ["hr.org"] },
    },
    {
      id: "hh-refresh",
      title: "Обновить из HH",
      tag: "improved",
      icon: "hhRefresh",
      color: "accent",
      heading: "Все вакансии hh.uz — одной кнопкой",
      description:
        "Кнопка «Обновить из HH» в списке вакансий загружает все вакансии компании на hh.uz: опубликованные — свои и коллег, к чьим вакансиям есть доступ, — и архив. Повторное нажатие дублей не создаёт.",
      descriptionShort: "Все вакансии компании с hh.uz, включая архив, — без дублей.",
      bullets: [
        "Вакансию, заведённую вручную, связывает с HH",
        "Закрытые на HH — сразу в «Архивных»",
        "Итог: сколько новых, связанных и уже было",
      ],
      path: ["HR", "Подбор", "Вакансии"],
      route: "/hr/recruitment",
      alt: "Список вакансий с кнопкой «Обновить из HH»",
      need: { anyOf: ["hr.recruitment.manage"] },
    },
    {
      id: "resume-freshness",
      title: "Только ищущие работу",
      tag: "improved",
      icon: "freshness",
      color: "ok",
      heading: "Контакты — только тех, кто ищет работу",
      description:
        "HeadHunter AI Search ищет резюме, обновлённые за последние 60 дней, и не открывает платные контакты, если на hh.uz стоит «Не ищет работу» или резюме давно не обновлялось. Ничего не списывается, причина видна сразу.",
      descriptionShort: "Свежие резюме и статус «ищет работу» — до платного контакта.",
      bullets: [
        "Срок свежести и статусы — в настройках поиска",
        "В списке: дата обновления и статус кандидата",
        "«Вышел на новое место» — тоже не открываем",
      ],
      path: ["HR", "Подбор", "HeadHunter AI Search"],
      route: "/hr/recruitment/hh-search",
      alt: "Кандидаты из HH со значками «обновлено» и «Не ищет работу»",
      need: { anyOf: ["hr.recruitment.read", "hr.recruitment.manage"] },
    },
    {
      id: "telegram-hr",
      title: "Telegram-подбор",
      tag: "improved",
      icon: "telegramHr",
      color: "cyan",
      heading: "Рекрутер в Telegram пишет только людям",
      description:
        "AI-рекрутер отвечает только кандидатам в личных сообщениях: служебные чаты Telegram и боты в «Диалоги Telegram» больше не попадают. В «Публикациях» видно, когда загружался список групп номера HR, и его можно обновить кнопкой.",
      descriptionShort: "Без ботов и служебных чатов; список групп обновляется кнопкой.",
      bullets: [
        "Служебные сообщения Telegram не открывают диалог",
        "«Обновить список групп» — без ожидания",
        "Ошибка загрузки групп видна сразу",
      ],
      path: ["HR", "Подбор", "Публикации"],
      route: "/hr/recruitment/publications",
      alt: "Диалоги Telegram только с кандидатами, без ботов",
      need: { anyOf: ["hr.recruitment.read", "hr.recruitment.manage"] },
    },
    {
      id: "weekly-pdf",
      title: "Недельные PDF-отчёты",
      tag: "improved",
      icon: "weeklyPdf",
      color: "violet",
      heading: "Недельный отчёт РОП и РМ — 10 страниц",
      description:
        "Недельные PDF для РОП и РМ — 10 страниц: итоги, регионы и СВР по РМ, остатки и отгрузка дилеров, акции, DSO, спящие клиенты, ДМП, цели и решения. В отчётах СВ и ТП — ДМП: где поставить стеллаж и куда нужен дозаказ.",
      descriptionShort: "РОП и РМ — 10 страниц; ДМП и цели в отчётах СВ и ТП.",
      bullets: [
        "СВР региона — по плану KPI, нет — «вакансия»",
        "% плана — только по регионам с планом",
        "Имена без служебных пометок Linko",
      ],
      path: ["Настройки", "Telegram", "Автоотчёты", "Отчёты PDF"],
      route: "/settings/telegram/reports?tab=pdf",
      alt: "Страницы недельного PDF-отчёта РОП",
      need: { section: "/sales", anyOf: ["telegram.manage"] },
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
 * этом браузере (запрос мог не дойти — повторно окно не показывается), и пользователь пришёл до дня релиза (по Ташкенту).
 */
export function shouldShow(release: WhatsNewRelease, user: WhatsNewUser, localSeen: string | null, steps: number): boolean {
  if (steps === 0 || seenRelease(user.whatsNewSeen, release.version) || seenRelease(localSeen, release.version)) return false;
  return !user.createdAt || new Date(user.createdAt).getTime() < new Date(`${release.date}T00:00:00+05:00`).getTime();
}

/** Русское склонение: pluralRu(7, ["нововведение", "нововведения", "нововведений"]) → «нововведений»; по-узбекски форма одна (словарь). */
export function pluralRu(n: number, forms: [string, string, string]): string {
  const mod10 = n % 10;
  const mod100 = n % 100;
  if (mod10 === 1 && mod100 !== 11) return forms[0];
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return forms[1];
  return forms[2];
}
