import type { Dict } from "../core";

/**
 * «Настройки → ИИ-агенты»: агенты отделов, их вкладки (основное, как пишет, ограничения, когда отвечает, готовые ответы, ответы, диалоги,
 * проверка), агент продаж в разделе. Основные подписи и кнопки; длинные пояснения без перевода — по-русски.
 */
const dict: Dict = {
  // ---------- Раздел ----------
  "ИИ-агенты": "AI-agentlar",
  "ИИ-агент": "AI-agent",
  "ИИ-агенты · Настройки · OneBase": "AI-agentlar · Sozlamalar · OneBase",
  "ИИ-агент · Настройки · OneBase": "AI-agent · Sozlamalar · OneBase",
  "Агенты отделов: переписка в Telegram от имени отдела, их настройки, ограничения и ответы":
    "Bo'lim agentlari: bo'lim nomidan Telegramdagi yozishmalar, sozlamalar, cheklovlar va javoblar",
  "Новый агент": "Yangi agent",
  "Создать": "Yaratish",
  "Название": "Nomi",
  "Рекрутер": "Rekruter",
  "Помощник отдела": "Bo'lim yordamchisi",
  "Агент продаж": "Savdo agenti",
  "включён": "yoqilgan",
  "выключен": "o'chirilgan",
  "по умолчанию": "standart",
  "с проверкой": "tekshiruv bilan",
  "черновиков: {n}": "qoralamalar: {n}",
  "остановлено: {n}": "to'xtatilgan: {n}",
  "ответов за сутки: {n}": "sutkadagi javoblar: {n}",
  "Нет отделов, агентами которых вы управляете.": "Siz boshqaradigan agentli bo'limlar yo'q.",
  "Агентов пока нет. Без агента на сообщения отвечают сотрудники отдела.": "Hozircha agentlar yo'q. Agent bo'lmasa, xabarlarga bo'lim xodimlari javob beradi.",
  "Новый агент выключен: сначала настройте его и проверьте во вкладке «Проверка».":
    "Yangi agent o'chirilgan: avval uni sozlang va «Tekshiruv» bo'limida sinab ko'ring.",
  "ИИ-агент отдела «{department}»": "«{department}» bo'limining AI-agenti",

  // ---------- Вкладки ----------
  "Основное": "Asosiy",
  "Как пишет": "Qanday yozadi",
  "Ограничения": "Cheklovlar",
  "Когда отвечает": "Qachon javob beradi",
  "Готовые ответы": "Tayyor javoblar",
  "Ответы": "Javoblar",
  "Диалоги": "Suhbatlar",
  "Проверка": "Tekshiruv",

  // ---------- Основное ----------
  "Название в OneBase": "OneBase'dagi nomi",
  "Модель": "Model",
  "Основная": "Asosiy",
  "Агент включён": "Agent yoqilgan",
  "Как отправляет ответы": "Javoblarni qanday yuboradi",
  "Отвечает сам": "O'zi javob beradi",
  "С проверкой": "Tekshiruv bilan",
  "Сделать агентом отдела по умолчанию": "Bo'limning standart agenti qilish",
  "Удалить агента": "Agentni o'chirish",
  "агент отдела по умолчанию": "bo'limning standart agenti",
  "у отдела нет номера Telegram": "bo'limda Telegram raqami yo'q",

  // ---------- Как пишет ----------
  "Имя в переписке": "Yozishmadagi ismi",
  "Кем представляется": "Kim sifatida tanishtiradi",
  "Тон": "Ohang",
  "Дружелюбный": "Do'stona",
  "Спокойный, по делу": "Xotirjam, aniq",
  "Официальный": "Rasmiy",
  "Язык": "Til",
  "Как пишет собеседник (русский или узбекский)": "Suhbatdosh qanday yozsa (rus yoki o'zbek)",
  "Длина ответов": "Javoblar uzunligi",
  "Коротко, как в мессенджере": "Qisqa, messenjerdagidek",
  "Обычно, 2–4 предложения": "Odatiy, 2–4 gap",
  "Подробно": "Batafsil",
  "Несколько коротких сообщений вместо одного длинного (до трёх)": "Bitta uzun xabar o'rniga bir nechta qisqa xabar (uchtagacha)",
  "Уместные эмодзи (не больше одного)": "O'rinli emoji (bittadan ko'p emas)",
  "Инструкция: миссия и как работать": "Ko'rsatma: vazifa va qanday ishlash",

  // ---------- Ограничения ----------
  "О чём можно говорить": "Nima haqida gapirish mumkin",
  "Запрещённые темы": "Taqiqlangan mavzular",
  "Запрещённые слова и фразы в ответе": "Javobdagi taqiqlangan so'z va iboralar",
  "Сразу к сотруднику, если собеседник пишет": "Suhbatdosh shunday yozsa — darhol xodimga",
  "Что сказать, передавая сотруднику": "Xodimga topshirayotganda nima deyish",
  "Длина ответа, не больше (символов)": "Javob uzunligi, ko'pi bilan (belgi)",
  "Ответов одному в час": "Bir kishiga soatiga javoblar",
  "в сутки": "sutkasiga",

  // ---------- Когда отвечает ----------
  "Рабочее время: с": "Ish vaqti: dan",
  "до": "gacha",
  "Рабочие дни": "Ish kunlari",
  "Есть несохранённые изменения.": "Saqlanmagan o'zgarishlar bor.",

  // ---------- Готовые ответы и журнал ----------
  "Вопрос (как его обычно задают)": "Savol (odatda qanday so'raladi)",
  "Ответ": "Javob",
  "Добавить ответ": "Javob qo'shish",
  "Действует": "Amalda",
  "Изменить": "O'zgartirish",
  "Ответы агента": "Agent javoblari",
  "Все": "Hammasi",
  "Ждут проверки": "Tekshiruvni kutmoqda",
  "Остановлены": "To'xtatilgan",
  "Плохие": "Yomon",
  "Ответов нет.": "Javoblar yo'q.",
  "Отправлен": "Yuborildi",
  "Ждёт проверки": "Tekshiruvni kutmoqda",
  "Одобрен и отправлен": "Ma'qullandi va yuborildi",
  "Отклонён": "Rad etildi",
  "Остановлен ограничением": "Cheklov bilan to'xtatildi",
  "Заменён новым": "Yangisi bilan almashtirildi",
  "Передал сотруднику": "Xodimga topshirdi",
  "Просьба о согласии (раньше)": "Rozilik so'rovi (avval)",
  "Агент отвечает сразу — без паузы, в любое время. Рабочее время он учитывает в словах («коллеги ответят утром»).": "Agent darhol javob beradi — pauzasiz, istalgan vaqtda. Ish vaqtini u javoblarida hisobga oladi («hamkasblar ertalab javob berishadi»).",
  "Подтверждение записи": "Yozilishni tasdiqlash",
  "Отправить": "Yuborish",
  "Отправить с правкой": "Tuzatish bilan yuborish",
  "Не отправлять": "Yubormaslik",
  "Хороший ответ": "Yaxshi javob",
  "Плохой — исправить": "Yomon — tuzatish",
  "Как надо было ответить": "Qanday javob berish kerak edi",
  "Как надо было": "Qanday bo'lishi kerak edi",
  "Добавить в готовые ответы — дальше агент будет отвечать так": "Tayyor javoblarga qo'shish — keyin agent shunday javob beradi",
  "Обновить": "Yangilash",

  // ---------- Диалоги и проверка ----------
  "Диалоги отдела": "Bo'lim suhbatlari",
  "Диалогов пока нет.": "Hozircha suhbatlar yo'q.",
  "ждёт ответа": "javob kutmoqda",
  "Ответ…": "Javob…",
  "Проверка агента": "Agentni tekshirish",
  "Начать заново": "Qaytadan boshlash",
  "Сообщение собеседника…": "Suhbatdosh xabari…",
  "Действие": "Harakat",
  "токенов": "token",

  // ---------- Агент продаж ----------
  "Настройки агента": "Agent sozlamalari",
  "Кому отвечает": "Kimga javob beradi",
  "Журнал ответов": "Javoblar jurnali",
  "Агент продаж · Настройки · OneBase": "Savdo agenti · Sozlamalar · OneBase",

  // ---------- Подбор: агент и резюме ----------
  "Ответ AI остановлен ограничением": "AI javobi cheklov bilan to'xtatildi",

  // ---------- Номер Telegram у агента ----------
  "Номер Telegram": "Telegram raqami",
  "Любой номер отдела": "Bo'limning istalgan raqami",
  "Сохранить номер": "Raqamni saqlash",
  "Сохраняю…": "Saqlanmoqda…",
  "не подключён": "ulanmagan",
  "ждёт код": "kod kutilmoqda",
  "ждёт пароль": "parol kutilmoqda",
  "отключён": "uzilgan",
  "ошибка подключения": "ulanish xatosi",
  "у агента «{name}»": "«{name}» agentida",
  "не работает на отдел": "bo'lim uchun ishlamaydi",
  "номер: {name}": "raqam: {name}",
  "не распределён": "taqsimlanmagan",

  // ---------- Почему агент может не отвечать ----------
  "Почему агент может не отвечать": "Agent nega javob bermasligi mumkin",
  "Проверить": "Tekshirish",
  "Проверяю…": "Tekshirilmoqda…",
  "Агент сейчас не ответит — причин: {count}": "Agent hozir javob bermaydi — sabablar: {count}",
  "Агент ответит, но есть замечания": "Agent javob beradi, lekin e'tiborga oling",
  "Всё готово: агент отвечает": "Hammasi tayyor: agent javob beradi",
  "Последние диалоги номера": "Raqamdagi so'nggi suhbatlar",
  "в порядке": "joyida",
  "для сведения": "ma'lumot uchun",
  "внимание": "diqqat",
  "мешает ответу": "javobga xalaqit beradi",
  // Общие подписи и тексты сервера, которые раньше переводились только в словарях удалённых разделов.
  "Диалог": "Muloqot",
  "Выберите диалог слева.": "Chapdan suhbatni tanlang.",
  "Взять на себя (AI не отвечает)": "O'zimga olish (AI javob bermaydi)",
  "Вернуть AI": "AI ga qaytarish",
  "с телефона": "telefondan",
  "в очереди": "navbatda",
  "не отправлено": "yuborilmadi",
};

export default dict;
