import type { Dict } from "../core";

/**
 * Процессы закупки (типы закупки, этапы, «Мои этапы»): форма заявки по типу, панель процесса в карточке, колонки и фильтры списка,
 * назначения. Ключ — русский текст интерфейса; шаблоны с {…} узнают и готовый текст (уровень, версия процесса).
 */
const dict: Dict = {
  // Форма заявки по типу
  "Тип закупки": "Xarid turi",
  "Без типа — прежний маршрут согласования": "Turisiz — avvalgi kelishuv yo'nalishi",
  "процесс не опубликован": "jarayon e'lon qilinmagan",
  "Обязательно для этого типа:": "Ushbu tur uchun majburiy:",
  "Заполните обязательные поля типа:": "Turning majburiy maydonlarini to'ldiring:",
  "Выберите оборудование": "Uskunani tanlang",
  "Гарантийный случай — без предоплаты клиента": "Kafolat holati — mijozning oldindan to'lovisiz",
  "После правки выполните этап доработки в карточке заявки — заявка пойдёт дальше по процессу.":
    "Tuzatgandan so'ng ariza kartasida qayta ishlash bosqichini bajaring — ariza jarayon bo'yicha davom etadi.",
  "Название или ИНН": "Nomi yoki STIR",
  "После отправки заявка пойдёт по этапам процесса этого типа закупки: исполнители и согласующие увидят её в «Моих этапах». Изменить заявку можно будет, только если её вернут на доработку.":
    "Yuborilgach, ariza ushbu xarid turi jarayonining bosqichlari bo'yicha o'tadi: ijrochilar va kelishuvchilar uni «Mening bosqichlarim»da ko'radi. Arizani faqat qayta ishlashga qaytarilsa, o'zgartirish mumkin bo'ladi.",
  "Убрать «{name}»": "«{name}»ni olib tashlash",
  "Желаемая дата": "Istalgan sana",
  "Ориентировочная цена позиций": "Pozitsiyalarning taxminiy narxi",
  "Файл или фото": "Fayl yoki rasm",

  // Сведения заявки по типу
  "Оплата поставщику": "Yetkazib beruvchiga to'lov",
  "Условия закреплены": "Shartlar qayd etilgan",
  "закрепятся при отправке": "yuborishda qayd etiladi",
  "да — без предоплаты клиента": "ha — mijozning oldindan to'lovisiz",
  "не выбран": "tanlanmagan",
  "Заявка сохранена черновиком, но не отправлена — проверьте обязательные поля в блоке «Процесс» и отправьте её оттуда.":
    "Ariza qoralama sifatida saqlandi, lekin yuborilmadi — «Jarayon» blokidagi majburiy maydonlarni tekshiring va u yerdan yuboring.",
  "Исправьте заявку и выполните этап доработки в блоке «Процесс».": "Arizani tuzating va «Jarayon» blokida qayta ishlash bosqichini bajaring.",

  // Панель процесса
  "Процесс «{name}»": "«{name}» jarayoni",
  "версия {n}": "{n}-versiya",
  "Заявка идёт по версии {n} процесса (сейчас опубликована {p})": "Ariza jarayonning {n}-versiyasi bo'yicha o'tmoqda (hozir {p}-versiya e'lon qilingan)",
  "Ход процесса": "Jarayon borishi",
  "Журнал процесса ({n})": "Jarayon jurnali ({n})",
  "Решения согласующих": "Kelishuvchilar qarorlari",
  "Заявка ещё не отправлена. После отправки она пойдёт по этапам процесса этого типа закупки.":
    "Ariza hali yuborilmagan. Yuborilgach, u ushbu xarid turi jarayonining bosqichlari bo'yicha o'tadi.",
  "Процесс начнётся, когда автор отправит заявку.": "Jarayon muallif arizani yuborganda boshlanadi.",
  "Отправить по процессу": "Jarayon bo'yicha yuborish",
  "Процесс остановлен ошибкой:": "Jarayon xato bilan to'xtadi:",
  "Процесс переходит к следующему этапу — обновите страницу.": "Jarayon keyingi bosqichga o'tmoqda — sahifani yangilang.",
  "Уровни — по правилу «{rule}»": "Darajalar — «{rule}» qoidasi bo'yicha",
  "уровень {a} из {b}": "{a}-daraja ({b} tadan)",
  "уровень {n}": "{n}-daraja",
  "Не хватает документов:": "Hujjatlar yetishmayapti:",
  "Ответ «{answer}»": "Javob «{answer}»",
  "Этап ждёт события — исполнители не нужны.": "Bosqich hodisani kutmoqda — ijrochilar kerak emas.",
  "Исполнитель не назначен — назначит сотрудник с правом «Назначать ответственных».":
    "Ijrochi tayinlanmagan — uni «Mas'ullarni tayinlash» huquqiga ega xodim tayinlaydi.",
  "Вы соисполнитель: отметится только ваша часть, этап закроет главный исполнитель.":
    "Siz hamijrochisiz: faqat sizning qismingiz belgilanadi, bosqichni asosiy ijrochi yopadi.",
  "Сменить исполнителя: {name}": "Ijrochini almashtirish: {name}",
  "Добавить исполнителя": "Ijrochi qo'shish",
  "Соисполнитель": "Hamijrochi",
  "соисполнитель": "hamijrochi",
  "замещающий": "o'rinbosar",
  "Выполнить": "Bajarish",
  "Отказать": "Rad etish",
  "Вернуть на этап…": "Bosqichga qaytarish…",
  "На какой этап вернуть": "Qaysi bosqichga qaytarish",
  "Возобновить процесс": "Jarayonni davom ettirish",
  "Передать": "Topshirish",
  "Имя сотрудника": "Xodim ismi",
  "Выберите сотрудника.": "Xodimni tanlang.",
  "Напишите комментарий — без него это действие не выполнить.": "Izoh yozing — usiz bu amalni bajarib bo'lmaydi.",
  "просрочен с {date}": "{date} dan beri muddati o'tgan",

  // Виды этапов, статусы, решения
  "этап::Ожидание": "Kutish",
  "Уведомление": "Bildirishnoma",
  "Завершение": "Yakunlash",
  "Завершён": "Yakunlangan",
  "Возвращён": "Qaytarildi",
  "Согласовано": "Tasdiqlandi",
  "Отказано": "Rad etildi",
  "Возвращено на доработку": "Qayta ishlashga qaytarildi",

  // Список заявок: колонки и фильтры
  "Клиент / поставщик": "Mijoz / yetkazib beruvchi",
  "Инициатор / отдел": "Tashabbuskor / bo'lim",
  "Этап процесса": "Jarayon bosqichi",
  "количество: {n}": "miqdori: {n}",
  "поставка к {date}": "yetkazib berish {date} gacha",
  "не отправлена": "yuborilmagan",
  "переходит к следующему этапу": "keyingi bosqichga o'tmoqda",
  "процесс завершён": "jarayon yakunlangan",
  "процесс отменён": "jarayon bekor qilingan",
  "процесс остановлен ошибкой": "jarayon xato bilan to'xtagan",
  "Этап просрочен": "Bosqich muddati o'tgan",
  "Просрочка": "Muddati o'tish",
  "От, сум": "Dan, so'm",
  "До, сум": "Gacha, so'm",

  // «Мои этапы» и главная
  "Мои этапы": "Mening bosqichlarim",
  "Мои этапы · OneBase": "Mening bosqichlarim · OneBase",
  "этапы процессов закупки, где вы исполнитель": "siz ijrochi bo'lgan xarid jarayonlari bosqichlari",
  "Этапы процессов закупки, где вы исполнитель или согласующий: просроченные — первыми":
    "Siz ijrochi yoki kelishuvchi bo'lgan xarid jarayonlari bosqichlari: muddati o'tganlar — birinchi",
  "Этапов, которые ждут вас, нет": "Sizni kutayotgan bosqichlar yo'q",
  "Этап появится здесь, когда заявка по процессу дойдёт до вас.": "Jarayon bo'yicha ariza sizga yetib kelganda bosqich shu yerda paydo bo'ladi.",
  "Ждут вас: {n}": "Sizni kutmoqda: {n}",
  "Нужно назначить": "Tayinlash kerak",
  "Этапы, где никого не нашлось по правилу, и работа отключённых сотрудников.":
    "Qoida bo'yicha hech kim topilmagan bosqichlar va o'chirilgan xodimlarning ishi.",
  "без исполнителя с {date}": "{date} dan beri ijrochisiz",
  "отключён · этапов: {n}": "o'chirilgan · bosqichlar: {n}",
  "назначен {date}": "{date} da tayinlangan",
  "Кому передать": "Kimga topshirish",
  "ФИО сотрудника": "Xodimning F.I.Sh.",
  "Передать всю работу": "Barcha ishni topshirish",
  "Передано этапов: {n}": "Topshirilgan bosqichlar: {n}",
  "Мои этапы закупок": "Xaridlardagi bosqichlarim",
};

export default dict;
