/**
 * Подбор: подписи без перевода на 05.12.2026 (аудит против «Полевого контроля», 79 строк кандидатов, исключений, настроек, Telegram HR,
 * HH-предохранителя и разбора резюме, плюс заголовки страниц). Отдельный файл — словарь подбора (recruitment.ts) параллельно правит работа
 * по HH; по смыслу это его продолжение.
 */
const recruitmentExtra: Record<string, string> = {
  // Кандидаты, согласия, дубли
  "зарплата": "maosh",
  "нужен к": "kerak sanasi",
  "Причина отказа (обязательно)": "Rad etish sababi (majburiy)",
  "Причина отказа (обязательно; кандидату не показывается)": "Rad etish sababi (majburiy; nomzodga ko'rsatilmaydi)",
  "Текст согласия (версия {n})": "Rozilik matni ({n}-versiya)",
  "текст v{n}": "matn v{n}",
  "Этот человек уже есть в базе — открыта его карточка.": "Bu odam bazada allaqachon bor — uning kartasi ochildi.",
  "Похоже на дубль: совпал контакт с другим кандидатом.": "Dublikatga o'xshaydi: boshqa nomzod bilan kontakt mos keldi.",
  "совпал контакт": "kontakt mos keldi",
  "Удалить все данные кандидата «{name}»: резюме, контакты, отклики, согласия? Это необратимо.":
    "«{name}» nomzodining barcha ma'lumotlari o'chirilsinmi: rezyume, kontaktlar, javoblar, roziliklar? Buni qaytarib bo'lmaydi.",
  "{date} — через {days} дн. после завершения подбора": "{date} — tanlov tugaganidan {days} kun o'tib",
  "не удаляются, пока идёт подбор": "tanlov davom etayotganda o'chirilmaydi",
  "Контактов нет.": "Kontaktlar yo'q.",
  "Согласия нет — AI-рекрутер этому кандидату не пишет.": "Rozilik yo'q — AI-rekruter bu nomzodga yozmaydi.",
  "Кандидат отозвал согласие? Все его данные будут удалены сразу.": "Nomzod rozilikni qaytarib oldimi? Uning barcha ma'lumotlari darhol o'chiriladi.",
  "Рассмотреть на вакансию…": "Bo'sh o'ringa ko'rib chiqish…",
  "кандидатов {n}, принято {h}": "nomzodlar {n}, qabul qilindi {h}",

  // Исключения
  "Здесь всё, где AI или служба остановилась и ждёт человека. Останавливается только этот диалог — остальные работают.":
    "Bu yerda AI yoki xizmat to'xtab, odamni kutayotgan hamma narsa. Faqat shu muloqot to'xtaydi — qolganlari ishlayveradi.",
  "диалог": "muloqot",
  "решено: {who}, {when}": "hal qilindi: {who}, {when}",
  "Что сделано (необязательно)": "Nima qilindi (ixtiyoriy)",

  // Настройки подбора
  "Как представляется и пишет, вопросы кандидатам, ограничения, рабочее время, напоминания и журнал ответов — в «Настройки → ИИ-агенты».":
    "Qanday tanishtiradi va yozadi, nomzodlarga savollar, cheklovlar, ish vaqti, eslatmalar va javoblar jurnali — «Sozlamalar → AI-agentlar»da.",
  "Оценивать резюме AI автоматически": "Rezyumeni AI avtomatik baholasin",
  "Иначе — по кнопке «Оценить AI» в карточке кандидата. Платные вызовы.": "Aks holda — nomzod kartasidagi «AI baholasin» tugmasi bilan. Pullik chaqiruvlar.",
  "Фото резюме (JPG, PNG, WEBP) и PDF без текстового слоя читает AI (Claude) — текст попадает в карточку кандидата, его видят оценка и AI-рекрутер. Паспорт и ID-карту AI не переписывает. Платный вызов на каждый такой файл.":
    "Rezyume rasmi (JPG, PNG, WEBP) va matn qatlamisiz PDF'ni AI (Claude) o'qiydi — matn nomzod kartasiga tushadi, uni baholash va AI-rekruter ko'radi. Pasport va ID-kartani AI ko'chirmaydi. Har bir bunday fayl uchun pullik chaqiruv.",
  "ФИО, контакты, опыт, образование, навыки и сводка — с цитатой из резюме; что не найдено в тексте, помечается «не подтверждено». Затем — оценка под вакансию. Выключено — из резюме берутся только телефон и почта. Платный вызов на каждое резюме.":
    "F.I.Sh., kontaktlar, tajriba, ta'lim, ko'nikmalar va xulosa — rezyumedan iqtibos bilan; matnda topilmagani «tasdiqlanmagan» deb belgilanadi. So'ng — bo'sh o'ringa baho. O'chirilgan bo'lsa — rezyumedan faqat telefon va pochta olinadi. Har bir rezyume uchun pullik chaqiruv.",
  "По умолчанию": "Standart",
  "Состояние на HH": "HH'dagi holati",

  // Telegram HR
  "Номер HR не подключён. Администратор подключает его в «Настройки → Telegram» и выбирает «Подразделения: HR».":
    "HR raqami ulanmagan. Administrator uni «Sozlamalar → Telegram»da ulaydi va «Bo'limlar: HR»ni tanlaydi.",
  "работает": "ishlayapti",
  "за сутки {n} из {limit}": "bir sutkada {limit} tadan {n}",
  "Группы, где состоит номер HR: посты «ищу работу» становятся лидами. Участники групп не выгружаются, незнакомым OneBase сам не пишет.":
    "HR raqami a'zo bo'lgan guruhlar: «ish qidiryapman» postlari lidga aylanadi. Guruh a'zolari yuklab olinmaydi, notanishlarga OneBase o'zi yozmaydi.",
  "лидов: {n}": "lidlar: {n}",
  "убрать": "olib tashlash",
  "Группа или канал…": "Guruh yoki kanal…",
  "Написать человеку — ваше решение: откройте его @username в Telegram. Лиды без решения удаляются по сроку хранения.":
    "Odamga yozish — sizning qaroringiz: uning @username'ini Telegram'da oching. Qarorsiz lidlar saqlash muddati tugagach o'chiriladi.",

  // Разбор и анализ резюме
  "Кандидат не рассматривается ни на одну вакансию — добавьте вакансию выше, чтобы AI оценил его под неё.":
    "Nomzod birorta bo'sh o'ringa ko'rib chiqilmayapti — AI uni baholashi uchun yuqorida bo'sh o'rin qo'shing.",
  "Резюме обрабатывается — анализ появится здесь через минуту-две.": "Rezyume qayta ishlanmoqda — tahlil bu yerda bir-ikki daqiqada paydo bo'ladi.",
  "Анализа ещё нет. Нажмите «Проанализировать» — AI оценит кандидата под вакансию по шести критериям.":
    "Tahlil hali yo'q. «Tahlil qilish»ni bosing — AI nomzodni bo'sh o'ringa olti mezon bo'yicha baholaydi.",
  "Анализа нет: у кандидата нет резюме. Загрузите файл в «Документах» ниже (с HH — откройте профиль на hh.uz и скачайте резюме).":
    "Tahlil yo'q: nomzodda rezyume yo'q. Faylni pastdagi «Hujjatlar»ga yuklang (HH'dan — hh.uz'da profilni ochib, rezyumeni yuklab oling).",
  "Кандидат появится в списке; резюме разберёт и проанализирует AI": "Nomzod ro'yxatda paydo bo'ladi; rezyumeni AI tahlil qiladi",
  "PDF, DOCX, DOC, RTF, ODT, TXT или фото — до 20 МБ; можно несколько": "PDF, DOCX, DOC, RTF, ODT, TXT yoki rasm — 20 MB gacha; bir nechtasi mumkin",
  "Загружайте только резюме, полученные законно (кандидат сам прислал или откликнулся). Импорт не для обхода ограничений HH. Разбор и анализ — платные вызовы AI.":
    "Faqat qonuniy olingan rezyumelarni yuklang (nomzod o'zi yuborgan yoki javob bergan). Import HH cheklovlarini chetlab o'tish uchun emas. Tahlil — AI'ning pullik chaqiruvlari.",
  "Оценка {n} из 100": "Baho: 100 dan {n}",
  "Балл ограничен половиной: нет подтверждения в резюме.": "Ball yarmi bilan cheklangan: rezyumeda tasdiq yo'q.",
  "Прежняя оценка — проанализируйте заново": "Eski baho — qaytadan tahlil qiling",
  "Доля веса критериев, подтверждённых цитатами из резюме.": "Rezyumedan iqtiboslar bilan tasdiqlangan mezonlar vaznining ulushi.",
  "Насколько модель уверена в оценке по полноте данных. На оценку не влияет.": "Ma'lumotlar to'liqligiga ko'ra model bahoga qanchalik ishonadi. Bahoga ta'sir qilmaydi.",
  "Совет для HR, не решение. AI не учитывает пол, возраст, национальность, религию, фото и семейное положение — такие сведения скрываются до анализа.":
    "HR uchun maslahat, qaror emas. AI jins, yosh, millat, din, rasm va oilaviy holatni hisobga olmaydi — bunday ma'lumotlar tahlildan oldin yashiriladi.",
  "Таблица — из анализов кандидатов; рекомендация AI — совет, решение принимает HR.": "Jadval — nomzodlar tahlillaridan; AI tavsiyasi — maslahat, qarorni HR qabul qiladi.",
  "Проанализировать ожидающих кандидатов ({n})? Каждый анализ — платный вызов AI; не больше 50 за раз.":
    "Kutayotgan nomzodlar tahlil qilinsinmi ({n})? Har bir tahlil — AI'ning pullik chaqiruvi; bir martada 50 tadan ko'p emas.",
  "Платные вызовы AI — только по кнопке": "AI'ning pullik chaqiruvlari — faqat tugma bilan",
  "Показаны первые {n} из {total} — уточните фильтры.": "{total} tadan birinchi {n} tasi ko'rsatildi — filtrlarni aniqlashtiring.",
  "Сравнить можно только проанализированных кандидатов одной вакансии.": "Faqat bitta bo'sh o'rinning tahlil qilingan nomzodlarini solishtirish mumkin.",
  "Выберите ещё кандидатов той же вакансии.": "Shu bo'sh o'rinning yana nomzodlarini tanlang.",
  "Анализировать (платный вызов AI)": "Tahlil qilish (AI'ning pullik chaqiruvi)",

  // HH: предохранитель и журнал запросов
  "Каждый запрос к HH проверяется до отправки. Бесплатные выполняются. Поиск по базе резюме, полное резюме найденного кандидата и открытие контактов — только по разрешению OneBase: в пределах суточных чисел из настроек, контакты — только кнопкой HR после подтверждения. Неподтверждённые операции блокируются. Резюме откликнувшихся через API по-прежнему не загружаются — HR открывает их на hh.uz и загружает файлом.":
    "HH'ga har bir so'rov yuborilishidan oldin tekshiriladi. Bepullari bajariladi. Rezyume bazasidan qidiruv, topilgan nomzodning to'liq rezyumesi va kontaktlarni ochish — faqat OneBase ruxsati bilan: sozlamalardagi sutkalik sonlar doirasida, kontaktlar — faqat tasdiqdan keyin HR tugmasi bilan. Tasdiqlanmagan amallar bloklanadi. Javob berganlarning rezyumelari API orqali hamon yuklanmaydi — HR ularni hh.uz'da ochib, fayl sifatida yuklaydi.",
  "предел OneBase — {n}": "OneBase chegarasi — {n}",
  "Предохранитель сработал": "Saqlagich ishga tushdi",
  "Автоматическая синхронизация остановлена.": "Avtomatik sinxronlash to'xtatildi.",
  "Предохранитель не срабатывал: HH не сообщал о платных услугах или исчерпанных лимитах.":
    "Saqlagich ishga tushmagan: HH pullik xizmatlar yoki tugagan limitlar haqida xabar bermagan.",
  "только авто": "faqat avto",
  "Скрыть журнал запросов": "So'rovlar jurnalini yashirish",
  "Журнал запросов к HH ({n})": "HH'ga so'rovlar jurnali ({n})",
  "Операция": "Amal",
  "Кто": "Kim",
  "Запросов ещё не было.": "Hali so'rovlar bo'lmagan.",
  "Запросы, которые не расходуют платные услуги и лимиты HH (список откликов, вакансии, вход). Это не доступ к базе резюме.":
    "HH'ning pullik xizmatlari va limitlarini sarflamaydigan so'rovlar (javoblar ro'yxati, bo'sh o'rinlar, kirish). Bu rezyume bazasiga kirish emas.",

  // Заголовки страниц
  "Подбор · HR · OneBase": "Xodim tanlash · HR · OneBase",
  "Кандидаты · Подбор · OneBase": "Nomzodlar · Xodim tanlash · OneBase",
  "Кандидат · Подбор · OneBase": "Nomzod · Xodim tanlash · OneBase",
  "Настройки подбора · HR · OneBase": "Xodim tanlash sozlamalari · HR · OneBase",
  "Публикации · Подбор · OneBase": "E'lonlar · Xodim tanlash · OneBase",
  "Исключения · Подбор · OneBase": "Istisnolar · Xodim tanlash · OneBase",
  "Заявки на сотрудника · HR · OneBase": "Xodimga arizalar · HR · OneBase",
  "Собеседования · Подбор · OneBase": "Suhbatlar · Xodim tanlash · OneBase",
  "Аналитика подбора · Подбор · OneBase": "Xodim tanlash tahlili · Xodim tanlash · OneBase",
  "Вакансия · Подбор · OneBase": "Bo'sh o'rin · Xodim tanlash · OneBase",
  // Публикации: список групп номера HR — когда загружен, «Обновить список групп» (07.12.2026)
  "можно писать: {n} из {total}": "yozish mumkin: {total} tadan {n}",
  "Обновить список групп": "Guruhlar ro'yxatini yangilash",
  "Загружаем группы и каналы номера из Telegram…": "Raqamning guruh va kanallarini Telegramdan yuklayapmiz…",
  "Список групп номера ещё не загружался из Telegram — нажмите «Обновить список групп».":
    "Raqamning guruhlar ro'yxati hali Telegramdan yuklanmagan — «Guruhlar ro'yxatini yangilash» tugmasini bosing.",
  "По данным Telegram на {when} номер HR не состоит ни в одной группе или канале. Вступили недавно — нажмите «Обновить список групп».":
    "Telegram ma'lumotlariga ko'ra {when} holatida HR raqami birorta guruh yoki kanalda yo'q. Yaqinda qo'shilgan bo'lsangiz — «Guruhlar ro'yxatini yangilash» tugmasini bosing.",
  "Список загружен из Telegram {when}.": "Ro'yxat Telegramdan yuklangan: {when}.",
  "Список ещё не загружался из Telegram.": "Ro'yxat hali Telegramdan yuklanmagan.",
  "Клиент Telegram этого номера сейчас не запущен — обновить список и опубликовать можно, когда он подключится.":
    "Bu raqamning Telegram mijozi hozir ishlamayapti — ro'yxatni yangilash va e'lon qilish u ulanganda mumkin bo'ladi.",
};

export default recruitmentExtra;
