import type { Dict } from "../core";

/**
 * «Заявки на сотрудника» → «Вакансии оргструктуры» (свободные ставки штатного расписания, заявка по ставке, открытие вакансии HR) и итог
 * проверки на вкладке «Заявки на замену». Длинный шаблон стоит раньше короткого с тем же началом.
 */
const dict: Dict = {
  "Вакансии оргструктуры и заявки отделов — HR одобряет и открывает вакансию": "Tashkiliy tuzilma vakansiyalari va bo'lim arizalari — HR tasdiqlaydi va vakansiya ochadi",
  "вакансии оргструктуры и заявки отделов": "tashkiliy tuzilma vakansiyalari va bo'lim arizalari",
  "Вакансии оргструктуры видят HR и руководители отделов.": "Tashkiliy tuzilma vakansiyalarini HR va bo'lim rahbarlari ko'radi.",
  "Вакансии оргструктуры": "Tashkiliy tuzilma vakansiyalari",
  "Заявки отделов": "Bo'lim arizalari",
  "Вакансия оргструктуры": "Tashkiliy tuzilma vakansiyasi",
  "Вакансий в расписании": "Jadvaldagi vakansiyalar",
  "Ветка: {name}": "Tarmoq: {name}",
  "показать все": "hammasini ko'rsatish",
  "узел без вакансий": "vakansiyasiz bo'g'in",
  "Регион, роль, PM": "Hudud, lavozim, PM",
  "Все вакансии оргструктуры уже в заявках.": "Tashkiliy tuzilmaning barcha vakansiyalari allaqachon arizalarda.",
  "В оргструктуре нет вакансий. Вакансии ставит HR в «Оргструктуре» — у узла поле «Вакансии».":
    "Tashkiliy tuzilmada vakansiya yo'q. Vakansiyalarni HR «Tashkiliy tuzilma»da belgilaydi — bo'g'inda «Vakansiyalar» maydoni.",
  "СВР {name}": "SVR {name}",
  "Без заявки: {n}": "Arizasiz: {n}",
  "№ {n} ждёт HR": "№ {n} HRni kutmoqda",
  "Уже в работе": "Allaqachon ishda",
  "Замена: {name}": "Almashtirish: {name}",
  "{n} чел.": "{n} kishi",
  "в «Подборе»": "«Tanlov»da",
  "Заявка № {n} отправлена в HR — решение придёт уведомлением.": "№ {n} ariza HRga yuborildi — qaror bildirishnoma bilan keladi.",
  "Все вакансии узла уже в работе — новая заявка не нужна.": "Bo'g'inning barcha vakansiyalari allaqachon ishda — yangi ariza kerak emas.",
  "Заявку по этой ставке подаёт руководитель отдела «{name}» или HR.": "Bu shtat birligi bo'yicha arizani «{name}» bo'limi rahbari yoki HR beradi.",
  "Заявка в HR": "HRga ariza",
  "Комментарий к заявке": "Arizaga izoh",
  "Новые маршруты, рост объёма…": "Yangi marshrutlar, hajm o'sishi…",
  "Свободно ставок: {n}.": "Bo'sh shtat birliklari: {n}.",
  "Нет доступа.": "Ruxsat yo'q.",

  // ---------- «Заявки на замену»: что проверил OneBase ----------
  "{from} — {to}: проверено ТП с планом Linko — {evaluated}; ниже 30% все три месяца — {failed}; ниже 30% в одном или двух месяцах — {some}; без плана хотя бы в одном месяце (не оцениваются) — {noPlan}.":
    "{from} — {to}: Linko rejasi bor SA tekshirildi — {evaluated}; uch oy davomida 30% dan past — {failed}; bir yoki ikki oyda 30% dan past — {some}; kamida bir oyda rejasiz (baholanmaydi) — {noPlan}.",
};

export default dict;
