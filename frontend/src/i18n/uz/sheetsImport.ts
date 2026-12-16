import type { Dict } from "../core";

/** «CRM → Настройки → Перенос из Google-таблиц»: предпросмотр, запись, отчёт загрузки. */
const dict: Dict = {
  "{sheet}, стр. {row}": "{sheet}, {row}-qator",
  "Будет новых записей: {created} · исправлено: {changed} · найдено в OneBase и связано: {matched} · без изменений: {same} · пропущено: {skipped}":
    "Yangi yozuvlar: {created} · tuzatiladi: {changed} · OneBase'da topilib bog'lanadi: {matched} · o'zgarishsiz: {same} · o'tkazib yuboriladi: {skipped}",
  "Новых записей: {created} · исправлено: {changed} · найдено в OneBase и связано: {matched} · без изменений: {same} · пропущено: {skipped}":
    "Yangi yozuvlar: {created} · tuzatildi: {changed} · OneBase'da topilib bog'landi: {matched} · o'zgarishsiz: {same} · o'tkazib yuborildi: {skipped}",
  "Возможные дубли": "Ehtimoliy takrorlar",
  "Возможных дублей": "Ehtimoliy takrorlar",
  "Выбрать файл и проверить": "Faylni tanlash va tekshirish",
  "Деталей в каталоге": "Katalogdagi detallar",
  Загрузки: "Yuklashlar",
  "Загрузок ещё не было.": "Hali yuklashlar bo'lmagan.",
  "Записано в OneBase {at}{who}": "OneBase'ga yozildi {at}{who}",
  "Записать в OneBase": "OneBase'ga yozish",
  Исправлено: "Tuzatildi",
  Итоги: "Natijalar",
  "Каталог запчастей": "Ehtiyot qismlar katalogi",
  Клиентов: "Mijozlar",
  "Найдено в OneBase": "OneBase'da topildi",
  "Начальный остаток": "Boshlang'ich qoldiq",
  "Не удалось сопоставить": "Moslashtirib bo'lmadi",
  "Остаток = по листу «СТОК» (ОСВ 1С) минус продажи из журналов таблицы после даты ОСВ. Вводится один раз приходом на основной склад; дальше склад ведётся в OneBase.":
    "Qoldiq = «СТОК» varag'i (1C AQV) bo'yicha, AQV sanasidan keyingi jadval jurnallaridagi sotuvlar ayirilgan holda. Asosiy omborga bir marta kirim sifatida kiritiladi; keyin ombor OneBase'da yuritiladi.",
  "Отчёт загрузки": "Yuklash hisoboti",
  "Ошибки — строки не перенесены": "Xatolar — qatorlar ko'chirilmadi",
  "Перенесено раньше, но в файле этих строк больше нет": "Avval ko'chirilgan, lekin faylda bu qatorlar endi yo'q",
  "Перенос из Google-таблиц": "Google-jadvallardan ko'chirish",
  "Перенос из Google-таблиц · CRM · OneBase": "Google-jadvallardan ko'chirish · CRM · OneBase",
  "Перенос из Google-таблиц компании: таблица CRM (клиенты, сделки, история, оборудование, сервис, продажи и оплаты, склад) и каталог запчастей — с предпросмотром, подтверждением и отчётом; повторная загрузка не задваивает.":
    "Kompaniya Google-jadvallaridan ko'chirish: CRM jadvali (mijozlar, bitimlar, tarix, uskunalar, servis, sotuvlar va to'lovlar, ombor) va ehtiyot qismlar katalogi — oldindan ko'rish, tasdiqlash va hisobot bilan; qayta yuklash takrorlamaydi.",
  "По ОСВ": "AQV bo'yicha",
  Пояснения: "Izohlar",
  "Предпросмотр: в OneBase ничего не изменено. Проверьте списки ниже и подтвердите запись.":
    "Oldindan ko'rish: OneBase'da hech narsa o'zgarmadi. Quyidagi ro'yxatlarni tekshiring va yozishni tasdiqlang.",
  Проверьте: "Tekshiring",
  Продаж: "Sotuvlar",
  "Продано после": "Keyin sotilgan",
  "Ремонтов и работ сервиса": "Ta'mirlash va servis ishlari",
  "Себестоимость за ед.": "Birlik tannarxi",
  "Скачайте таблицу целиком: в Google Таблицах — «Файл → Скачать → Microsoft Excel (.xlsx)». Загружаются два файла: таблица CRM (клиенты, сделки, история, оборудование, сервис, заявки на запчасти, продажи и оплаты клипс, запчастей и курицы, склад) и каталог запчастей завода.":
    "Jadvalni to'liq yuklab oling: Google Jadvallarda — «Fayl → Yuklab olish → Microsoft Excel (.xlsx)». Ikki fayl yuklanadi: CRM jadvali (mijozlar, bitimlar, tarix, uskunalar, servis, ehtiyot qismlarga arizalar, klipsa, ehtiyot qism va tovuq sotuvlari hamda to'lovlari, ombor) va zavodning ehtiyot qismlar katalogi.",
  "Склад: начальные остатки": "Ombor: boshlang'ich qoldiqlar",
  "Сначала — предпросмотр: что будет новым, что исправится, что уже есть в OneBase, ошибки, возможные дубли и строки, которые не удалось сопоставить. В базе при этом ничего не меняется. Записывается только после подтверждения, одной операцией. Повторная загрузка того же или обновлённого файла ничего не задваивает: исправленные строки обновляют записи, изменения видны в истории записи.":
    "Avval — oldindan ko'rish: nima yangi bo'ladi, nima tuzatiladi, OneBase'da nima allaqachon bor, xatolar, ehtimoliy takrorlar va moslashtirib bo'lmagan qatorlar. Bunda bazada hech narsa o'zgarmaydi. Faqat tasdiqlangandan keyin, bitta amal bilan yoziladi. Shu yoki yangilangan faylni qayta yuklash takrorlamaydi: tuzatilgan qatorlar yozuvlarni yangilaydi, o'zgarishlar yozuv tarixida ko'rinadi.",
  "Сопоставления ID (CSV)": "ID moslashtirishlari (CSV)",
  "Таблица CRM": "CRM jadvali",
  "Таблица CRM и каталог запчастей: предпросмотр, подтверждение, отчёт": "CRM jadvali va ehtiyot qismlar katalogi: oldindan ko'rish, tasdiqlash, hisobot",
  "Товаров на складе": "Ombordagi tovarlar",
  "Читаем и проверяем файл…": "Fayl o'qilmoqda va tekshirilmoqda…",
  Что: "Nima",
  "деталей {n}": "detallar {n}",
  "клиентов {c}, продаж {s}, сервис {r}, товаров {p}": "mijozlar {c}, sotuvlar {s}, servis {r}, tovarlar {p}",
  "ошибок {e}, дублей {d}, не сопоставлено {u}": "xatolar {e}, takrorlar {d}, moslashtirilmagan {u}",
};

export default dict;
