import type { Dict } from "../core";

/** HR → «Подбор» → «Вакансии»: источник OneBase / HeadHunter, синхронизация статусов с HH, архив; «Интеграции → HR → HH.uz». */
const dict: Dict = {
  "ещё не сверялась с HH": "HH bilan hali solishtirilmagan",
  "ещё не сверялась": "hali solishtirilmagan",
  "Закрыть вакансию?": "Vakansiya yopilsinmi?",
  "Кандидаты в работе ({n}) получат отказ «вакансия закрыта». История вакансии и кандидатов сохранится.":
    "Ishdagi nomzodlar ({n}) «vakansiya yopildi» rad javobini oladi. Vakansiya va nomzodlar tarixi saqlanadi.",
  "Вакансия перестанет быть активной. История вакансии и кандидатов сохранится.": "Vakansiya faol bo'lmaydi. Vakansiya va nomzodlar tarixi saqlanadi.",
  "Закрыть и на HH": "HH da ham yopish",
  "Закрыть здесь и на HH": "Bu yerda va HH da yopish",
  "Вакансия уйдёт в архив hh.uz и перестанет принимать отклики. Вернуть её на HH можно только повторной публикацией на hh.ru (платно).":
    "Vakansiya hh.uz arxiviga o'tadi va javob qabul qilmaydi. Uni HH ga faqat hh.ru da qayta e'lon qilib qaytarish mumkin (pullik).",
  "Записей пока нет.": "Hozircha yozuvlar yo'q.",
  "Закрыть на HH": "HH da yopish",
  "Из архива": "Arxivdan chiqarish",
  "Импортирована из hh.uz: название, город, зарплату и описание берём из HH, когда они там меняются. Отдел, рекрутер и AI-настройки — поля OneBase.":
    "hh.uz dan import qilingan: nomi, shahar, maosh va tavsif HH da o'zgarganda HH dan olinadi. Bo'lim, rekruter va AI sozlamalari — OneBase maydonlari.",
  "Создана в OneBase. На HH сама не публикуется.": "OneBase da yaratilgan. HH ga o'zi e'lon qilinmaydi.",
  "Вакансия на HH": "HH dagi vakansiya",
  "с {when} — кандидаты, отклики и история сохранены": "{when} dan — nomzodlar, javoblar va tarix saqlangan",
  "В OneBase вакансия открыта, а на hh.uz — в архиве: отклики с HH не придут. Вернуть её на HH можно только повторной публикацией на hh.ru (платно).":
    "OneBase da vakansiya ochiq, hh.uz da esa arxivda: HH dan javoblar kelmaydi. Uni HH ga faqat hh.ru da qayta e'lon qilib qaytarish mumkin (pullik).",
  "Чтобы брать отклики с HH, свяжите вакансию с вакансией hh.uz в": "HH dan javoblarni olish uchun vakansiyani hh.uz vakansiyasi bilan bog'lang:",
  "настройках HH.uz": "HH.uz sozlamalari",
  "в работе {n}": "ishda {n}",
  "HH: сверено {when}": "HH: solishtirildi {when}",
  "На hh.uz вакансия в архиве: вернуть её туда можно только повторной публикацией на hh.ru (платно). Открыть вакансию в OneBase?":
    "hh.uz da vakansiya arxivda: uni u yerga faqat hh.ru da qayta e'lon qilib qaytarish mumkin (pullik). Vakansiya OneBase da ochilsinmi?",
  "Архивные": "Arxivdagilar",
  "Связать с hh.uz": "hh.uz bilan bog'lash",
  "Источник и HeadHunter": "Manba va HeadHunter",
  "Вакансии HH в общем списке OneBase": "HH vakansiyalari OneBase umumiy ro'yxatida",
  "Журнал синхронизации вакансий": "Vakansiyalar sinxronizatsiyasi jurnali",
  "Отдел для импортированных вакансий": "Import qilingan vakansiyalar bo'limi",
  "Потом отдел можно поменять у каждой вакансии — синхронизация его не перезапишет.":
    "Keyin har bir vakansiyada bo'limni o'zgartirish mumkin — sinxronizatsiya uni qayta yozmaydi.",
  "Вакансия закрыта.": "Vakansiya yopildi.",
  "Вакансия закрыта в OneBase.": "Vakansiya OneBase da yopildi.",
  "HH не подтвердил закрытие: {error}": "HH yopilishni tasdiqlamadi: {error}",
  "Вакансия закрыта в OneBase. На HH она остаётся опубликованной.": "Vakansiya OneBase da yopildi. HH da u e'lon qilingan holda qoladi.",
  "Вакансия в архиве: её кандидаты и история сохранены.": "Vakansiya arxivda: uning nomzodlari va tarixi saqlangan.",
  "Вакансия возвращена из архива (закрыта).": "Vakansiya arxivdan qaytarildi (yopiq).",
  "HH подтвердил: вакансия закрыта и перенесена в архив hh.uz.": "HH tasdiqladi: vakansiya yopildi va hh.uz arxiviga o'tkazildi.",
  "Импортировать новые вакансии из HH автоматически": "HH dan yangi vakansiyalarni avtomatik import qilish",
  "По умолчанию — HR": "Standart — HR",
  "Импортировано из HH: {n}": "HH dan import qilingan: {n}",
  "При каждой синхронизации (раз в 15 минут и кнопкой) опубликованные вакансии HH — подключённого менеджера и тех, к чьим вакансиям у него есть доступ, — появляются в «Подбор → Вакансии» с источником HeadHunter — по одной записи на вакансию HH, без дублей. Закрыли или удалили вакансию на HH — в OneBase она закрывается и уходит в архив; кандидаты и история сохраняются.":
    "Har bir sinxronizatsiyada (15 daqiqada bir marta va tugma bilan) HH ning e'lon qilingan vakansiyalari — ulangan menejer va uning kirish huquqi bor menejerlarniki — «Xodim tanlash → Vakansiyalar» bo'limida HeadHunter manbasi bilan paydo bo'ladi — har bir HH vakansiyasi uchun bitta yozuv, takrorlarsiz. HH da vakansiya yopilsa yoki o'chirilsa — OneBase da u yopiladi va arxivga o'tadi; nomzodlar va tarix saqlanadi.",
  "Кнопка «Обновить из HH» в «Подбор → Вакансии» загружает все вакансии компании сразу — и опубликованные, и архив — даже при выключенном автоимпорте. Вакансию, которую уже завели в OneBase вручную с тем же названием и городом, она связывает с HH, а не повторяет.":
    "«Xodim tanlash → Vakansiyalar» dagi «HH dan yangilash» tugmasi kompaniyaning barcha vakansiyalarini birdaniga yuklaydi — e'lon qilinganlarini ham, arxivni ham — avtoimport o'chirilgan bo'lsa ham. OneBase da qo'lda xuddi shu nom va shahar bilan yaratilgan vakansiyani u takrorlamaydi, balki HH bilan bog'laydi.",
  "опубликована на HH": "HH da e'lon qilingan",
  "на HH закрыта для откликов": "HH da javoblar uchun yopiq",
  "на HH в архиве": "HH da arxivda",
  "удалена на HH": "HH da o'chirilgan",
  "не найдена на HH": "HH da topilmadi",
  "Город, занятость": "Shahar, bandlik",
  "Подключено: {name}. Отклики по связанным вакансиям загружаются раз в 15 минут.":
    "Ulangan: {name}. Bog'langan vakansiyalar bo'yicha javoblar 15 daqiqada bir marta yuklanadi.",
  "Работодатель регистрирует приложение на dev.hh.ru и указывает в нём redirect_uri ниже. Список откликов на свои вакансии в API HH бесплатный; резюме через API не загружаются — просмотр расходует лимит HH.":
    "Ish beruvchi dev.hh.ru da ilovani ro'yxatdan o'tkazadi va unda quyidagi redirect_uri ni ko'rsatadi. HH API da o'z vakansiyalariga javoblar ro'yxati bepul; rezyumelar API orqali yuklanmaydi — ko'rish HH limitini sarflaydi.",
  "Последняя синхронизация {when}: {message}": "Oxirgi sinxronizatsiya {when}: {message}",
  "По умолчанию выключено: соглашение разработчика HH (п. 4.6) запрещает передавать данные, полученные через сервис, третьим сервисам. Включайте после подтверждения юриста. Резюме, загруженные файлом, — не про это.":
    "Standart bo'yicha o'chirilgan: HH dasturchi kelishuvi (4.6-band) xizmat orqali olingan ma'lumotlarni uchinchi xizmatlarga berishni taqiqlaydi. Yurist tasdiqlagandan keyin yoqing. Fayl bilan yuklangan rezyumelar bunga kirmaydi.",
  "Завершаем подключение…": "Ulanish yakunlanmoqda…",
  "HH.uz подключён: {name}.": "HH.uz ulandi: {name}.",
  // «Обновить из HH» в списке вакансий
  "Обновить из HH": "HH dan yangilash",
  "Обновляем из HH…": "HH dan yangilanmoqda…",
  "Загрузить все вакансии компании с hh.uz — опубликованные и архив. Уже загруженные не повторяются.":
    "Kompaniyaning barcha vakansiyalarini hh.uz dan yuklash — e'lon qilinganlari va arxiv. Avval yuklanganlari takrorlanmaydi.",
  "На HH нет вакансий, доступных подключённому аккаунту.": "HH da ulangan akkauntga ochiq vakansiyalar yo'q.",
  "Вакансий на HH: {n} — все уже в OneBase, новых нет.": "HH dagi vakansiyalar: {n} — hammasi OneBase da bor, yangilari yo'q.",
  "Вакансий на HH: {n}.": "HH dagi vakansiyalar: {n}.",
  "Новых: {n}, из них закрытых на HH: {closed} — они в «Архивных».": "Yangilari: {n}, shundan HH da yopilganlari: {closed} — ular «Arxivdagilar» da.",
  "Новых: {n}.": "Yangilari: {n}.",
  "Связано с вакансиями, уже заведёнными в OneBase (то же название и город): {n}.":
    "OneBase da allaqachon yaratilgan vakansiyalar bilan bog'landi (nomi va shahri bir xil): {n}.",
  "Уже были в OneBase: {n}.": "OneBase da avvaldan bor edi: {n}.",
  "Обновлено из HH: {n}.": "HH dan yangilandi: {n}.",
  "Не импортированы: {n} — в OneBase уже есть похожие, и неясно, какая из них та же. Свяжите нужную с HH в карточке вакансии: {titles}.":
    "Import qilinmadi: {n} — OneBase da o'xshashlari bor va qaysi biri aynan shu ekani noaniq. Keraklisini vakansiya kartasida HH bilan bog'lang: {titles}.",
  "Ошибок: {n} — {error} Журнал — в «Настройки → Интеграции → HR → HH.uz».": "Xatolar: {n} — {error} Jurnal — «Sozlamalar → Integratsiyalar → HR → HH.uz» da.",
};

export default dict;
