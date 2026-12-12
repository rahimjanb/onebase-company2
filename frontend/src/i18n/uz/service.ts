import type { Dict } from "../core";

/** «Сервис»: заявки по оборудованию, выезды, запчасти, плановое ТО, загрузка инженеров; роли и сообщения сервера. */
const dict: Dict = {
  // Раздел и навигация
  "Сервис": "Servis",
  "Разделы сервиса": "Servis bo'limlari",
  "Сервис · OneBase": "Servis · OneBase",
  "Заявка · Сервис · OneBase": "Ariza · Servis · OneBase",
  "Плановое ТО · Сервис · OneBase": "Rejali TX · Servis · OneBase",
  "Загрузка инженеров · Сервис · OneBase": "Muhandislar bandligi · Servis · OneBase",
  "Заявки клиентов: ремонт, ТО, гарантия, пусконаладка": "Mijozlar arizalari: ta'mirlash, TX, kafolat, ishga tushirish",
  "заявки клиентов: ремонт, ТО, гарантия, пусконаладка": "mijozlar arizalari: ta'mirlash, TX, kafolat, ishga tushirish",
  "Следующее обслуживание оборудования клиентов по интервалу": "Mijozlar uskunasining interval bo'yicha keyingi xizmati",
  "когда обслуживать оборудование клиентов": "mijozlar uskunasiga qachon xizmat ko'rsatish",
  "выезды, часы и работы инженеров за период": "davr uchun muhandislarning chiqishlari, soatlari va ishlari",
  "Загрузка инженеров": "Muhandislar bandligi",
  "Выезды, часы и работы за период": "Davr uchun chiqishlar, soatlar va ishlar",
  "Инженеры": "Muhandislar",
  "Плановое ТО": "Rejali TX",
  "ТО": "TX",
  "Сервис: заявки и план ТО": "Servis: arizalar va TX rejasi",
  "Сервис: инженер (свои заявки и выезды)": "Servis: muhandis (o'z arizalari va chiqishlari)",
  "Сервис: все заявки, инженеры, интервалы ТО": "Servis: barcha arizalar, muhandislar, TX intervallari",
  "Заявки клиентов по оборудованию: пусконаладка, ТО, ремонт, гарантия; выезды инженеров, запчасти, плановое ТО.":
    "Uskuna bo'yicha mijozlar arizalari: ishga tushirish, TX, ta'mirlash, kafolat; muhandislar chiqishlari, ehtiyot qismlar, rejali TX.",
  "Клиенты, контакты, оборудование у клиентов, сделки, история и следующие шаги.":
    "Mijozlar, kontaktlar, mijozlardagi uskunalar, bitimlar, tarix va keyingi qadamlar.",
  "CRM: все клиенты, менеджеры и справочники": "CRM: barcha mijozlar, menejerlar va ma'lumotnomalar",

  // Роли
  "Сервисный инженер": "Servis muhandisi",
  "Руководитель сервиса": "Servis rahbari",
  "Сервисный инженер: свои заявки, выезды и запчасти, заявки без инженера; план ТО, остатки товаров, консультант, файлы.":
    "Servis muhandisi: o'z arizalari, chiqishlari va ehtiyot qismlari, muhandissiz arizalar; TX rejasi, tovar qoldiqlari, maslahatchi, fayllar.",
  "Руководитель сервиса: все сервисные заявки, назначение инженеров, выезды и запчасти, плановое ТО оборудования; CRM (клиенты и оборудование), остатки товаров, вопросы руководства, консультант, файлы.":
    "Servis rahbari: barcha servis arizalari, muhandislarni tayinlash, chiqishlar va ehtiyot qismlar, uskunalarning rejali TXsi; CRM (mijozlar va uskunalar), tovar qoldiqlari, rahbariyat masalalari, maslahatchi, fayllar.",
  "Сотрудник отдела продаж: CRM (свои клиенты и сделки), остатки товаров, сервисные заявки клиентов, раздел «Продажи», консультант, файлы.":
    "Savdo bo'limi xodimi: CRM (o'z mijozlari va bitimlari), tovar qoldiqlari, mijozlarning servis arizalari, «Savdo» bo'limi, maslahatchi, fayllar.",
  "Сотрудник снабжения: все заявки на закупку и их обработка, товары (остатки, закупочные цены, минимумы, план закупок, пересчёт склада), консультант, файлы.":
    "Ta'minot xodimi: barcha xarid arizalari va ularni ishlash, tovarlar (qoldiqlar, xarid narxlari, minimumlar, xarid rejasi, ombor sanog'i), maslahatchi, fayllar.",
  "Руководитель продаж: CRM целиком — все клиенты и сделки, назначение менеджеров, справочники CRM, KPI и планы менеджеров; товары и план закупок; сервисные заявки; вопросы руководства; раздел «Продажи», консультант, файлы.":
    "Savdo rahbari: CRM to'liq — barcha mijozlar va bitimlar, menejerlarni tayinlash, CRM ma'lumotnomalari, menejerlar KPI va rejalari; tovarlar va xarid rejasi; servis arizalari; rahbariyat masalalari; «Savdo» bo'limi, maslahatchi, fayllar.",

  // Виды, срочность, статусы
  "Пусконаладка": "Ishga tushirish",
  "Ремонт": "Ta'mirlash",
  "Консультация": "Maslahat",
  "Авария": "Avariya",
  "Выезд запланирован": "Chiqish rejalashtirilgan",
  "Ждём запчасти": "Ehtiyot qism kutilmoqda",
  "ТО просрочено": "TX muddati o'tgan",
  "ТО скоро": "TX yaqinda",
  "Заявка открыта": "Ariza ochiq",
  "Интервал не задан": "Interval belgilanmagan",

  // Список заявок
  "Без инженера": "Muhandissiz",
  "без инженера: {n}": "muhandissiz: {n}",
  "все с инженером": "hammasida muhandis bor",
  "линия стоит": "liniya to'xtagan",
  "срок прошёл": "muddat o'tgan",
  "{n} ч выездов": "chiqishlar {n} soat",
  "Заявок нет.": "Arizalar yo'q.",
  "Срочность": "Shoshilinchlik",
  "Любая срочность": "Har qanday shoshilinchlik",
  "Все инженеры": "Barcha muhandislar",
  "выезд {date}": "chiqish {date}",
  "№, клиент, суть, модель, серийный №": "№, mijoz, mazmun, model, seriya №",
  "Инженер": "Muhandis",
  "Часы": "Soatlar",

  // Форма заявки
  "Суть обращения": "Murojaat mazmuni",
  "Не режет клипсатор": "Klipsator kesmayapti",
  "Кто обратился": "Kim murojaat qildi",
  "имя и телефон у клиента": "mijoz tomonidagi ism va telefon",
  "Дата обращения": "Murojaat sanasi",
  "Дата выезда": "Chiqish sanasi",
  "Платная для клиента": "Mijoz uchun pullik",
  "Вид работ": "Ish turi",

  // Карточка заявки
  "Удалить заявку {n}?": "{n} arizasi o'chirilsinmi?",
  "Заявка {n}": "{n} ariza",
  "платная": "pullik",
  "бесплатно для клиента": "mijoz uchun bepul",
  "(кончилась)": "(tugagan)",
  "Обращение": "Murojaat",
  "Принял": "Qabul qildi",
  "Клиент и оборудование": "Mijoz va uskuna",
  "Серийный №": "Seriya №",
  "Выезды": "Chiqishlar",
  "Выездов ещё не было.": "Hali chiqishlar bo'lmagan.",
  "Выезд": "Chiqish",
  "Запчасти": "Ehtiyot qismlar",
  "Запчастей нет.": "Ehtiyot qismlar yo'q.",
  "Запчасть": "Ehtiyot qism",
  "Всего для клиента, сум": "Mijoz uchun jami, so'm",
  "Расходы на выезды, сум": "Chiqish xarajatlari, so'm",
  "Работы, сум": "Ishlar, so'm",
  "Расходы, сум": "Xarajatlar, so'm",
  "Запчасти, сум": "Ehtiyot qismlar, so'm",
  "Дата закрытия": "Yopilish sanasi",
  "стоимость для клиента": "mijoz uchun narx",
  "дорога, проживание, командировочные": "yo'l, yashash, xizmat safari",
  "{field} — не число.": "{field} — son emas.",
  "Удалить выезд?": "Chiqish o'chirilsinmi?",
  "Удалить запчасть?": "Ehtiyot qism o'chirilsinmi?",
  "Позиция 1С": "1C pozitsiyasi",
  "Без 1С": "1Csiz",
  "найдите по названию, коду или артикулу — или впишите название ниже": "nomi, kodi yoki artikuli bo'yicha toping — yoki nomini quyida yozing",
  "пусто — количество × цена": "bo'sh — miqdor × narx",

  // Плановое ТО
  "задайте его в таблице": "uni jadvalda belgilang",
  "задаёт руководитель сервиса": "servis rahbari belgilaydi",
  "Пора обслуживать": "Xizmat vaqti keldi",
  "Оборудования нет. Оборудование клиентов ведётся в CRM.": "Uskuna yo'q. Mijozlar uskunasi CRMda yuritiladi.",
  "Интервал, мес.": "Interval, oy",
  "Следующее ТО": "Keyingi TX",
  "гарантия до {date}": "kafolat {date} gacha",
  "установлено {date}": "o'rnatilgan {date}",
  "Заявка на ТО": "TX arizasi",
  "Заявка на плановое ТО": "Rejali TX arizasi",
  "Следующее ТО — последний сервис (или установка) плюс интервал. Выполненная заявка по оборудованию сдвигает дату последнего сервиса.":
    "Keyingi TX — oxirgi servis (yoki o'rnatish) plyus interval. Uskuna bo'yicha bajarilgan ariza oxirgi servis sanasini suradi.",
  "ТО в ближайшие 30 дней": "Yaqin 30 kundagi TX",
  "Заявка уже открыта": "Ariza allaqachon ochiq",
  "Клиент, модель, серийный №": "Mijoz, model, seriya №",
  "можно назначить позже": "keyinroq tayinlash mumkin",

  // Загрузка инженеров
  "по выездам периода": "davrdagi chiqishlar bo'yicha",
  "по выполненным заявкам": "bajarilgan arizalar bo'yicha",
  "от обращения до закрытия": "murojaatdan yopilishgacha",
  "Выездов": "Chiqishlar",
  "Открыто сейчас": "Hozir ochiq",
  "За период выездов не было.": "Davrda chiqishlar bo'lmagan.",
  "Обращений": "Murojaatlar",
  "Часы выездов": "Chiqish soatlari",
  "Среднее время выполнения": "O'rtacha bajarish vaqti",

  // Сообщения сервера
  "Заявку ведёт другой инженер — изменить может он, автор заявки или руководитель сервиса.":
    "Arizani boshqa muhandis yuritadi — uni o'zi, ariza muallifi yoki servis rahbari o'zgartirishi mumkin.",
  "Это может руководитель сервиса.": "Buni servis rahbari qila oladi.",
  "Заявка закрыта — сначала верните её в работу.": "Ariza yopilgan — avval uni ishga qaytaring.",
  "Инженер не найден или у него нет права вести сервисные заявки.": "Muhandis topilmadi yoki unda servis arizalarini yuritish huquqi yo'q.",
  "Инженер указан неверно.": "Muhandis noto'g'ri ko'rsatilgan.",
  "Выберите статус.": "Holatni tanlang.",
  "Удалить заявку с выездами или запчастями (или чужую) может руководитель сервиса.":
    "Chiqishlar yoki ehtiyot qismlari bor (yoki boshqaning) arizasini servis rahbari o'chira oladi.",
  "Оборудование не найдено у этого клиента.": "Bu mijozda uskuna topilmadi.",
  "Дата обращения не может быть в будущем.": "Murojaat sanasi kelajakda bo'lishi mumkin emas.",
  "Срок не может быть раньше обращения.": "Muddat murojaatdan oldin bo'lishi mumkin emas.",
  "Дата выезда не может быть раньше обращения.": "Chiqish sanasi murojaatdan oldin bo'lishi mumkin emas.",
  "Назначить заявку на другого инженера может руководитель сервиса.": "Arizani boshqa muhandisga servis rahbari tayinlay oladi.",
  "Опишите, что сделано.": "Nima qilinganini yozing.",
  "Дата закрытия — от даты обращения до сегодня.": "Yopilish sanasi — murojaat sanasidan bugungacha.",
  "Выезд не найден.": "Chiqish topilmadi.",
  "Выезд записывается после него — дата не может быть в будущем. Запланированный выезд — дата выезда в заявке.":
    "Chiqish undan keyin yoziladi — sana kelajakda bo'lishi mumkin emas. Rejalashtirilgan chiqish — arizadagi chiqish sanasi.",
  "Выезд не может быть раньше обращения.": "Chiqish murojaatdan oldin bo'lishi mumkin emas.",
  "Часы — от 0 до 500.": "Soatlar — 0 dan 500 gacha.",
  "Стоимость работ указана неверно.": "Ishlar narxi noto'g'ri ko'rsatilgan.",
  "Расходы указаны неверно.": "Xarajatlar noto'g'ri ko'rsatilgan.",
  "Запчасть не найдена.": "Ehtiyot qism topilmadi.",
  "Позиция 1С не найдена.": "1C pozitsiyasi topilmadi.",
  "Выберите позицию 1С или укажите название.": "1C pozitsiyasini tanlang yoki nomini kiriting.",
  "Сумма указана неверно.": "Summa noto'g'ri ko'rsatilgan.",
  "Интервал ТО — от 1 до 60 месяцев.": "TX intervali — 1 dan 60 oygacha.",
  "По этому оборудованию уже открыта заявка №{number}.": "Bu uskuna bo'yicha №{number} ariza allaqachon ochiq.",
  "Период — от одного дня до года.": "Davr — bir kundan bir yilgacha.",
};

export default dict;
