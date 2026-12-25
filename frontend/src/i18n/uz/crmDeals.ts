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

  // Файлы договора сделки (components/crm/DealFiles.tsx) и ответы сервера (Application/Crm/CrmService.DealFiles.cs).
  "Файлы договора": "Shartnoma fayllari",
  "Договор не прикреплён.": "Shartnoma biriktirilmagan.",
  "Договор не прикреплён. «Прикрепить» — PDF, Word, JPG или PNG, до 5 МБ.": "Shartnoma biriktirilmagan. «Biriktirish» — PDF, Word, JPG yoki PNG, 5 MB gacha.",
  "PDF, Word, JPG или PNG, до 5 МБ, не больше {n} файлов.": "PDF, Word, JPG yoki PNG, 5 MB gacha, ko'pi bilan {n} ta fayl.",
  "Удалить файл «{name}»?": "«{name}» faylini o'chirasizmi?",
  "Удалить файл «{name}»": "«{name}» faylini o'chirish",
  "У сделки — не больше {n} файлов договора. Удалите лишние или выберите меньше.":
    "Bitimda ko'pi bilan {n} ta shartnoma fayli bo'ladi. Ortiqchasini o'chiring yoki kamroq tanlang.",
  "Нет связи с сервером OneBase — файл «{name}» не загрузился.": "OneBase serveri bilan aloqa yo'q — «{name}» fayli yuklanmadi.",
  "Файл «{name}» не загрузился ({status}).": "«{name}» fayli yuklanmadi ({status}).",
  "Договор — PDF, Word (DOC, DOCX) или фото (JPG, PNG).": "Shartnoma — PDF, Word (DOC, DOCX) yoki rasm (JPG, PNG).",
  "Файл больше 5 МБ — сожмите скан или сохраните PDF меньшего размера.": "Fayl 5 MB dan katta — skanni siqing yoki PDF ni kichikroq hajmda saqlang.",
  "У сделки уже {n} файлов договора — удалите лишний.": "Bitimda allaqachon {n} ta shartnoma fayli bor — ortiqchasini o'chiring.",
  "Файл «{name}» не похож на {format} — проверьте его и загрузите снова.": "«{name}» fayli {format} ga o'xshamaydi — uni tekshirib, qayta yuklang.",
  "Выберите файл договора.": "Shartnoma faylini tanlang.",
  // Плитка «Поставщику» в карточке сделки
  "Оплаты поставщику — в карточке поставки": "Yetkazib beruvchiga to'lovlar — yetkazib berish kartasida",
  "{paid} из {total}": "{total} dan {paid}",
  "следующий платёж {date}": "keyingi to'lov {date}",
  "у нас остаётся": "bizda qoladi",
  "доплатили из своих": "o'zimizdan qo'shib to'ladik",
  "Получили от клиента минус заплатили поставщику, в сумах": "Mijozdan olganimiz minus yetkazib beruvchiga to'laganimiz, so'mda",
  "график оплат не заведён": "to'lov jadvali kiritilmagan",
  "поставок нет — заведите в ВЭД": "yetkazib berishlar yo'q — TIFda kiriting",
};

export default dict;
