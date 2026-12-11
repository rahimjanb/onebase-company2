namespace OneBase.Infrastructure.Telegram.Reports;

public sealed partial class WeeklyPdfRenderer
{
    /// <summary>Узбекские подписи (латиница) страниц РОП и РМ, ДМП и новых строк страниц СВ и карточек ТП; кириллица — FromUz.</summary>
    private static readonly Dictionary<string, string> UzGroup = new()
    {
        // Страницы РОП и РМ: заголовки
        ["Итоги продаж"] = "Savdo yakunlari",
        ["Неделя и месяц по регионам: план, факт, прогноз"] = "Hududlar bo'yicha hafta va oy: reja, fakt, prognoz",
        ["Регионы и СВР"] = "Hududlar va SVR",
        ["Кто выполняет, у кого ТП в красной зоне, какие категории отстают"] = "Kim bajarmoqda, kimning TP lari qizil zonada, qaysi toifalar orqada",
        ["Остатки дилеров и потери"] = "Diler qoldiqlari va yo'qotishlar",
        ["Чего не хватает у дилеров и сколько продаж упущено из-за аутстока"] = "Dilerlarda nima yetishmaydi va autstok tufayli qancha savdo boy berildi",
        ["Что отгрузить дилерам"] = "Dilerlarga nima jo'natish kerak",
        ["Приоритетные SKU и категории: Twizos, Могул, Кекс, Бамбук"] = "Ustuvor SKU va toifalar: Twizos, Mogul, Keks, Bambuk",
        ["Акции по СВР и ТП"] = "SVR va TP bo'yicha aksiyalar",
        ["Как двигаются акции: участие по неделям, затраты, лучшие и отстающие ТП"] = "Aksiyalar qanday borayapti: haftalar bo'yicha ishtirok, xarajatlar, eng yaxshi va orqada qolgan TP",
        ["DSO и деньги дилеров"] = "DSO va dilerlar pullari",
        ["Долг, просрочка, оборачиваемость к норме"] = "Qarz, muddati o'tgan, me'yorga nisbatan aylanma",
        ["Спящие клиенты"] = "Uxlayotgan mijozlar",
        ["Кто не заказывает 15–30 и больше 30 дней — по регионам и СВР"] = "Kim 15–30 va 30 kundan ortiq buyurtma bermayapti — hududlar va SVR bo'yicha",
        ["Установка по регионам и закупы Twizos в ТТ со стеллажом"] = "Hududlar bo'yicha o'rnatish va stellajli SN larda Twizos xaridi",
        ["По регионам и СВР: продажи по категориям, АКБ, акции, спящие клиенты, ДМП"] = "Hududlar va SVR bo'yicha: toifalar bo'yicha savdo, AKB, aksiyalar, uxlayotgan mijozlar, DMP",
        ["Команда и решения"] = "Jamoa va qarorlar",
        ["Задачи РМ"] = "RM vazifalari",
        ["Что делаем на неделе {0}"] = "{0} haftasida nima qilamiz",
        ["{0} регионов"] = "{0} ta hudud",

        // Итоги и группы
        ["ИТОГО"] = "JAMI",
        ["Итого {0}"] = "Jami {0}",
        ["вакансия"] = "vakansiya",
        ["Первичка, кг"] = "Birlamchi savdo, kg",
        ["плана первички нет"] = "birlamchi savdo rejasi yo'q",
        ["к пр. мес."] = "o'tgan oyga",
        ["к пр. мес. по кг"] = "o'tgan oyga kg bo'yicha",

        // Регионы и СВР
        ["КПУ СВР, объём"] = "SVR KPU, hajm",
        ["Премия СВР, тыс."] = "SVR mukofoti, ming",
        ["ТП в красной зоне*"] = "Qizil zonadagi TP*",
        ["ТП в красной зоне"] = "Qizil zonadagi TP",
        ["Премии ТП, млн"] = "TP mukofotlari, mln",
        ["* ТП с выполнением плана ниже {0} (80% от темпа месяца). Категории — % плана месяца: столбцы — категории с планом."] =
            "* Reja bajarilishi {0} dan past TP (oy sur'atining 80%). Toifalar — oy rejasining % i: ustunlar — rejasi bor toifalar.",
        ["Без СВР: {0}."] = "SVR siz: {0}.",
        ["Планов по категориям нет ни в одном регионе — столбцов категорий нет."] = "Hech bir hududda toifalar bo'yicha reja yo'q — toifa ustunlari yo'q.",
        ["Кекс / Nillio"] = "Keks / Nillio",
        ["Twizos"] = "Twizos",

        // Остатки и отгрузка
        ["Запас {0}, дн."] = "{0} zaxirasi, kun",
        ["Упущено {0}, кг"] = "{0} boy berildi, kg",
        ["Главная потеря (дней без товара)"] = "Asosiy yo'qotish (tovarsiz kunlar)",
        ["{0} · {1} дн."] = "{0} · {1} kun",
        ["склад {0}"] = "{0} ombori",
        ["* SKU с продажами от 1 кг в день, которых нет на складе дилера. Запас = остаток ÷ продажи в день («Остатки» OneBase): красный — меньше 7 дней, жёлтый — меньше 14. Остатки на {0}. Упущено — оценка по дням без товара."] =
            "* Kuniga 1 kg dan savdosi bor, diler omborida yo'q SKU. Zaxira = qoldiq ÷ kunlik savdo (OneBase «Qoldiqlar»): qizil — 7 kundan kam, sariq — 14 dan kam. Qoldiqlar {0} holatiga. Boy berilgan — tovarsiz kunlar bo'yicha baho.",
        ["Рекомендованная отгрузка до запаса, кг"] = "Zaxiragacha tavsiya etilgan jo'natma, kg",
        ["Всего"] = "Jami",
        ["Отгрузить = продажи в день × дни запаса − остаток, по SKU с продажами от 1 кг в день («Остатки» OneBase). Сверить с долгом дилера (стр. 6) до отгрузки. Twizos — новинка: база продаж мала, заказ Twizos сверять с продажами месяца."] =
            "Jo'natish = kunlik savdo × zaxira kunlari − qoldiq, kuniga 1 kg dan savdosi bor SKU bo'yicha (OneBase «Qoldiqlar»). Jo'natishdan oldin diler qarzi bilan solishtiring (6-sahifa). Twizos — yangilik: savdo bazasi kichik, Twizos buyurtmasini oy savdosi bilan solishtiring.",
        ["Приоритетные SKU — отгрузить в первую очередь"] = "Ustuvor SKU — birinchi navbatda jo'nating",
        ["Отгружать до запаса нечего — у дилеров всё есть."] = "Zaxiragacha jo'natadigan narsa yo'q — dilerlarda hammasi bor.",
        ["Продажи в день"] = "Kunlik savdo",
        ["Отгрузить, кг"] = "Jo'natish, kg",

        // Акции
        ["Лучший ТП (ТТ)"] = "Eng yaxshi TP (SN)",
        ["Отстающий ТП (ТТ)"] = "Orqada qolgan TP (SN)",
        ["ТТ по акции — уникальные ТТ с заказом по любой акции (в т.ч. ручная скидка). Регион без строк акций — проверить, заведены ли акции у дилера."] =
            "Aksiya bo'yicha SN — istalgan aksiya bo'yicha buyurtmasi bor noyob SN (qo'lda chegirma ham). Aksiya qatorlari yo'q hudud — dilerda aksiyalar kiritilganini tekshiring.",

        // DSO
        ["Нет данных DSO — сверить названия дилеров в реестре оплат."] = "DSO ma'lumoti yo'q — to'lovlar reyestridagi diler nomlarini solishtiring.",
        ["нет данных DSO (сверить название дилера)"] = "DSO ma'lumoti yo'q (diler nomini solishtiring)",
        ["Норма, дн."] = "Me'yor, kun",
        ["Оплачено / отгружено в мес., млн"] = "Oyda to'langan / jo'natilgan, mln",
        ["Посл. оплата"] = "Oxirgi to'lov",
        ["просрочка"] = "muddati o'tgan",
        ["выше нормы"] = "me'yordan yuqori",
        ["в норме"] = "me'yorda",
        ["Просрочка — открытые отгрузки со сроком оплаты до {0}."] = "Muddati o'tgan — to'lov muddati {0} gacha bo'lgan yopilmagan jo'natmalar.",
        ["Отгрузки дилерам с просрочкой — только после оплаты: {0}."] = "Muddati o'tgan dilerlarga jo'natma — faqat to'lovdan keyin: {0}.",

        // Спящие
        ["База {0}"] = "Baza {0}",
        ["Спят 15–30 дн."] = "15–30 kun uxlaydi",
        ["Спят 30+ дн."] = "30+ kun uxlaydi",
        ["Доля клиентов*"] = "Mijozlar ulushi*",
        ["Спят 15–30 — последний заказ 15–30 дней назад; 30+ — брали в прошлом месяце, в этом нет. * Доля от клиентов прошлого месяца и новых этого месяца."] =
            "15–30 uxlaydi — oxirgi buyurtma 15–30 kun oldin; 30+ — o'tgan oy olgan, bu oy yo'q. * O'tgan oy mijozlari va bu oy yangilaridan ulush.",
        ["Топ-{0} спящих ТТ по объёму"] = "Hajm bo'yicha top-{0} uxlayotgan SN",
        ["Спящих ТТ нет."] = "Uxlayotgan SN yo'q.",

        // ДМП
        ["Получено стеллажей"] = "Olingan stellajlar",
        ["Установлено"] = "O'rnatilgan",
        ["{0} от полученных"] = "olinganlardan {0}",
        ["Установить"] = "O'rnatish",
        ["на складах дилеров"] = "dilerlar omborlarida",
        ["Без заказа после установки"] = "O'rnatilgandan keyin buyurtmasiz",
        ["ТТ со стеллажом"] = "Stellajli SN",
        ["{0} в ТТ со стеллажом"] = "Stellajli SN larda {0}",
        ["Получено"] = "Olindi",
        ["Осталось"] = "Qoldi",
        ["% установки"] = "O'rnatish %",
        ["Нет заказа после установки"] = "O'rnatilgandan keyin buyurtma yo'q",
        ["Нужен дозаказ (7+ дн.)"] = "Qo'shimcha buyurtma kerak (7+ kun)",
        ["{0} {1}, кг"] = "{0} {1}, kg",
        ["не поступали"] = "kelmagan",
        ["ДМП на {0}: стеллажи — из раздела «ДМП» (приход с завода, установка заказом магазина). Дозаказ — 7+ дней без заказа."] =
            "DMP {0} holatiga: stellajlar — «DMP» bo'limidan (zavoddan kirim, do'kon buyurtmasi bilan o'rnatish). Qo'shimcha buyurtma — 7+ kun buyurtmasiz.",
        ["Стеллажей TWIZOS в справочнике Linko нет: товар-стеллаж (тип «Оборудование») не заведён или не указан в настройках ДМП. Когда стеллажи появятся, здесь будут установка по ТТ, дозаказы и кандидаты на новые стеллажи."] =
            "Linko ma'lumotnomasida TWIZOS stellajlari yo'q: stellaj-tovar («Uskuna» turi) kiritilmagan yoki DMP sozlamalarida ko'rsatilmagan. Stellajlar paydo bo'lganda bu yerda SN bo'yicha o'rnatish, qo'shimcha buyurtmalar va yangi stellajlar uchun nomzodlar bo'ladi.",
        ["Установить на неделе"] = "Haftada o'rnatish",
        ["на складе дилера · адреса — ниже"] = "diler omborida · manzillar — pastda",
        ["все стеллажи стоят"] = "barcha stellajlar o'rnatilgan",
        ["Закуп {0} в ТТ со стеллажом"] = "Stellajli SN larda {0} xaridi",
        ["{0} · {1} кг на ТТ"] = "{0} · SN ga {1} kg",
        ["Нужен дозаказ"] = "Qo'shimcha buyurtma kerak",
        ["ТТ без заказа 7+ дней"] = "7+ kun buyurtmasiz SN",
        ["Закупы по ДМП: ТТ со стеллажом"] = "DMP bo'yicha xaridlar: stellajli SN",
        ["Стеллажей в магазинах области ещё нет."] = "Hudud do'konlarida hali stellajlar yo'q.",
        ["Установлен"] = "O'rnatilgan",
        ["Заказов после"] = "Keyingi buyurtmalar",
        ["Дней без заказа"] = "Buyurtmasiz kunlar",
        ["Показаны 12 из {0}: сначала без заказа после установки, затем дозаказ."] = "{0} tadan 12 tasi ko'rsatilgan: avval o'rnatilgandan keyin buyurtmasizlar, keyin qo'shimcha buyurtma.",
        ["Установка на неделе {0}"] = "{0} haftasida o'rnatish",
        ["Нет ТТ с закупом {0} без стеллажа — подобрать адреса с СВР."] = "{0} xaridi bor stellajsiz SN yo'q — manzillarni SVR bilan tanlang.",
        ["На складе стеллажей нет — ставить нечего."] = "Omborda stellaj yo'q — o'rnatadigan narsa yo'q.",
        ["ТТ-кандидат"] = "Nomzod SN",
        ["Всё {0}, кг"] = "Hammasi {0}, kg",
        ["Кандидат — ТТ без стеллажа с наибольшим закупом {0} в этом месяце; кандидатов столько, сколько стеллажей на складе. После установки — первый заказ {0} в тот же визит."] =
            "Nomzod — bu oy {0} ni eng ko'p xarid qilgan stellajsiz SN; nomzodlar omborda nechta stellaj bo'lsa, shuncha. O'rnatilgandan keyin — o'sha tashrifda birinchi {0} buyurtmasi.",
        ["нет заказа после установки"] = "o'rnatilgandan keyin buyurtma yo'q",
        ["нужен дозаказ"] = "qo'shimcha buyurtma kerak",
        ["берёт"] = "oladi",

        // Цели
        ["Командные цели и цели каждому ТП: продажи, АКБ, акции, спящие клиенты, ДМП"] = "Jamoa maqsadlari va har bir TP maqsadlari: savdo, AKB, aksiyalar, uxlayotgan mijozlar, DMP",
        ["установить + дозаказ {0}"] = "o'rnatish + {0} qo'shimcha buyurtmasi",
        ["Установить ДМП"] = "DMP o'rnatish",
        ["Дозаказ в ТТ с ДМП"] = "DMP li SN ga qo'shimcha buyurtma",
        ["ДМП: установить {0} стеллажа и дозаказ в {1} ТТ со стеллажом (стр. «ДМП»)."] = "DMP: {0} ta stellaj o'rnatish va {1} ta stellajli SN ga qo'shimcha buyurtma («DMP» sahifasi).",
        ["ДМП: установить + дозаказ"] = "DMP: o'rnatish + qo'shimcha buyurtma",
        ["план следующего месяца"] = "keyingi oy rejasi",
        ["* Продажи — цели ТП: план месяца ÷ {0} рабочих дней × {1}{2}. Категории — план категории ÷ рабочие дни × {1} (есть только у категорий с планом). АКБ = уникальные ТТ прошлой полной недели × {3}; ТТ по акциям × {4}; вернуть {5} спящих 15–30 дней и {6} спящих 30+; ДМП — все неустановленные стеллажи + дозаказ в ТТ без заказа 7+ дней. Цели по ТП — в PDF СВР."] =
            "* Savdo — TP maqsadlari: oy rejasi ÷ {0} ish kuni × {1}{2}. Toifalar — toifa rejasi ÷ ish kunlari × {1} (faqat rejasi bor toifalarda). AKB = o'tgan to'liq hafta noyob SN × {3}; aksiyalar bo'yicha SN × {4}; 15–30 kun uxlayotganlarning {5} i va 30+ dagilarning {6} ini qaytarish; DMP — barcha o'rnatilmagan stellajlar + 7+ kun buyurtmasiz SN ga qo'shimcha buyurtma. TP bo'yicha maqsadlar — SVR PDF ida.",

        // Задачи
        ["Задачи РМ на неделю"] = "Haftalik RM vazifalari",
        ["Отгрузки дилерам по стр. 4: {0}."] = "4-sahifa bo'yicha dilerlarga jo'natmalar: {0}.",
        ["Зоны риска (прогноз ниже всех): {0} — план действий с СВР до среды."] = "Xavf zonalari (prognozi eng past): {0} — chorshanbagacha SVR bilan harakat rejasi.",
        ["Просрочка DSO: {0} — отгрузка только после оплаты."] = "DSO muddati o'tgan: {0} — jo'natma faqat to'lovdan keyin.",
        ["Спящие клиенты: вернуть {0} ТТ за неделю (стр. 7, 9)."] = "Uxlayotgan mijozlar: haftada {0} SN ni qaytarish (7, 9-sahifalar).",
        ["ДМП: установить {0} стеллажей, больше всего на складах: {1}."] = "DMP: {0} ta stellaj o'rnatish, omborlarda eng ko'pi: {1}.",
        ["Вакансии СВР: {0}."] = "SVR vakansiyalari: {0}.",
        ["Срочных задач по цифрам недели нет."] = "Hafta raqamlari bo'yicha shoshilinch vazifalar yo'q.",
        ["Команда по РМ"] = "RM bo'yicha jamoa",
        ["РМ не заданы: нет направлений в «Настройках продаж» и пользователей с ролью РМ и регионами."] =
            "RM berilmagan: «Savdo sozlamalari»da yo'nalishlar va RM roli hamda hududlari bor foydalanuvchilar yo'q.",
        ["Первичка месяца: {0} кг из {1} ({2})"] = "Oy birlamchi savdosi: {1} dan {0} kg ({2})",
        ["Первичка месяца: {0} кг (плана первички нет)"] = "Oy birlamchi savdosi: {0} kg (birlamchi savdo rejasi yo'q)",
        ["к тем же дням прошлого месяца {0}"] = "o'tgan oyning shu kunlariga {0}",
        ["Решения на неделю"] = "Haftalik qarorlar",

        // Карточки ТП
        ["Поставить стеллаж: {0}"] = "Stellaj qo'yish: {0}",
        ["{0} за месяц · {1} кг"] = "oyda {0} · {1} kg",
        ["Дозаказ: {0}"] = "Qo'shimcha buyurtma: {0}",
        ["{0} дн. без заказа"] = "{0} kun buyurtmasiz",
        ["заказов не было"] = "buyurtmalar bo'lmagan",
        ["стеллажи стоят, все берут — дозаказ не нужен"] = "stellajlar o'rnatilgan, hammasi oladi — qo'shimcha buyurtma kerak emas",
        ["стеллажей Twizos в Linko нет"] = "Linko da Twizos stellajlari yo'q",
    };
}
