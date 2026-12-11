import type { Dict } from "../core";

/**
 * HR → «Оргструктура»: панель узла (OrgPanel / OrgDrawer) — штат, «Где нужны люди», «Без вакансий», руководство региона, история и меню «⋯».
 * Длинный шаблон стоит раньше короткого с тем же началом.
 */
const dict: Dict = {
  // ---------- Шапка ----------
  "Регион · {pm}": "Hudud · {pm}",
  "Подчиняется: {role}": "Bo'ysunadi: {role}",
  "Назад: {name}": "Orqaga: {name}",
  "Открыть в HR": "HR'da ochish",
  "СВР не назначен — регион ведёт «общий»": "SVR tayinlanmagan — hududni «umumiy» olib boradi",
  "{n} без СВР": "{n} ta SVRsiz",
  "{n} PM": "{n} ta PM",

  // ---------- Штат ----------
  "Штат": "Shtat",
  "Собственных ставок нет — все {positions} у подчинённых подразделений.": "O'z shtat birliklari yo'q — barcha {positions} bo'ysunuvchi bo'linmalarda.",
  "Свои: {positions} · {filled} занято. Остальное — подчинённые.": "O'ziniki: {positions} · {filled} ta band. Qolgani — bo'ysunuvchilarda.",

  // ---------- Где нужны люди / Без вакансий ----------
  "Где нужны люди": "Qayerda odam kerak",
  "свои ставки": "o'z shtat birliklari",
  "СВР вакансия": "SVR vakansiya",
  "Без вакансий": "Vakansiyasiz",
  "Регионов пока нет": "Hozircha hududlar yo'q",
  "Регионы без СВР": "SVRsiz hududlar",
  "{n} подчинённый": "{n} ta bo'ysunuvchi",
  "{n} подчинённых": "{n} ta bo'ysunuvchi",
  "{n} вакансия": "{n} ta vakansiya",
  "{n} вакансии": "{n} ta vakansiya",
  "{n} вакансий": "{n} ta vakansiya",

  // ---------- Регион ----------
  "{vacancies} в работе у HR, ещё {free} без открытой вакансии.": "{vacancies} HR ishida, yana {free} uchun vakansiya ochilmagan.",
  "{vacancies} в работе у HR.": "{vacancies} HR ishida.",
  "Вакансии не открыты: {free}.": "Vakansiyalar ochilmagan: {free}.",
  "В регионе никого нет": "Hududda hech kim yo'q",
  "Занято 0 из {positions}.": "{positions}dan 0 tasi band.",
  "Руководство": "Rahbariyat",
  "Супервайзер (СВР)": "Supervayzer (SVR)",
  "Замещает": "O'rnini bosadi",
  "«общий»": "«umumiy»",

  // ---------- Директор без структуры ----------
  "Структура отдела не заполнена": "Bo'lim tuzilmasi to'ldirilmagan",
  "Добавьте подразделения и ставки — здесь появятся укомплектованность, вакансии и подчинённые.":
    "Bo'linmalar va shtat birliklarini qo'shing — bu yerda bandlik, vakansiyalar va bo'ysunuvchilar paydo bo'ladi.",
  "Заполнить структуру": "Tuzilmani to'ldirish",

  // ---------- История ----------
  "Ставка добавлена в расписание": "Shtat birligi jadvalga qo'shildi",
  "Ставка удалена": "Shtat birligi o'chirildi",
  "Назначен СВР: {name}": "SVR tayinlandi: {name}",
  "Назначен: {name}": "Tayinlandi: {name}",
  "СВР снят: {name}": "SVR olib tashlandi: {name}",
  "Ставка освобождена: {name}": "Shtat birligi bo'shadi: {name}",
  "СВР: {from} → {to}": "SVR: {from} → {to}",
  "Сотрудник: {from} → {to}": "Xodim: {from} → {to}",
  "Открыта вакансия · {from} → {to}": "Vakansiya ochildi · {from} → {to}",
  "Вакансий {from} → {to}": "Vakansiyalar {from} → {to}",
  "Ставок {from} → {to}": "Shtat birliklari {from} → {to}",
  "Занято {from} → {to}": "Band {from} → {to}",
  "Руководитель: {from} → {to}": "Rahbar: {from} → {to}",
  "Не удалось загрузить данные": "Ma'lumotlarni yuklab bo'lmadi",
  "Изменений пока не было": "Hozircha o'zgarishlar bo'lmagan",
  "Показаны данные стартового штатного расписания": "Boshlang'ich shtat jadvali ma'lumotlari ko'rsatilgan",
  "Вся история": "Butun tarix",

  // ---------- Действия ----------
  "Открыть {n} вакансию": "{n} ta vakansiya ochish",
  "Открыть {n} вакансии": "{n} ta vakansiya ochish",
  "Открыть {n} вакансий": "{n} ta vakansiya ochish",
  "Ещё действия": "Boshqa amallar",
  "Скопировать ссылку": "Havolani nusxalash",
  "Точно удалить ставку?": "Shtat birligini rostdan o'chirasizmi?",
  "Удалить ставку": "Shtat birligini o'chirish",
  "Сначала удалите или переподчините подчинённых": "Avval bo'ysunuvchilarni o'chiring yoki boshqa rahbarga o'tkazing",
  "Нажмите ещё раз — история изменений останется в журнале": "Yana bosing — o'zgarishlar tarixi jurnalda qoladi",
};

export default dict;
