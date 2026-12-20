import type { Dict } from "../core";

/** «CRM → Сделки» (components/crm/deals): полоса этапов, доска, мобильный список, меню сделки, отборы. */
const dict: Dict = {
  "Этапы": "Bosqichlar",
  "Этапы воронки": "Voronka bosqichlari",
  "Текущий этап": "Joriy bosqich",
  "Сменить этап": "Bosqichni o'zgartirish",
  "Назначить менеджера": "Menejer tayinlash",
  "Открыть сделку": "Bitimni ochish",
  "Действия со сделкой «{name}»": "«{name}» bitimi bilan amallar",
  "Новая сделка на этапе «{stage}»": "«{stage}» bosqichida yangi bitim",
  "Сумма не указана": "Summa ko'rsatilmagan",
  "Сумма этапа «{stage}»": "«{stage}» bosqichi summasi",
  "В {currency}": "{currency} hisobida",
  "вер. {p}": "ehtim. {p}",
  "Перетащите сделку сюда": "Bitimni shu yerga sudrang",
  "Перетащите карточку в другую колонку, чтобы сменить этап, или выберите «Сменить этап» в меню карточки.":
    "Bosqichni o'zgartirish uchun kartochkani boshqa ustunga sudrang yoki kartochka menyusida «Bosqichni o'zgartirish»ni tanlang.",
  "На этом этапе сделок нет.": "Bu bosqichda bitimlar yo'q.",
  "По сумме": "Summa bo'yicha",
  "По сроку закрытия": "Yopilish muddati bo'yicha",
  "Недавно изменённые": "Yaqinda o'zgartirilganlar",
  "Фильтры (есть отборы)": "Filtrlar (tanlanganlari bor)",
  "Экспорт в Excel": "Excelga eksport",
  "По заданным отборам сделок нет. Измените поиск или сбросьте фильтры.":
    "Tanlangan filtrlar bo'yicha bitimlar yo'q. Qidiruvni o'zgartiring yoki filtrlarni tozalang.",
  "Не удалось перенести «{name}»: {error}": "«{name}» bitimini ko'chirib bo'lmadi: {error}",
  "Не удалось загрузить сделки": "Bitimlarni yuklab bo'lmadi",
};

export default dict;
