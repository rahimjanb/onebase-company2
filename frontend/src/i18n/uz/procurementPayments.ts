import type { Dict } from "../core";

/**
 * Платежи заявок по типам и «Финансы закупок» (этап 6): блок «Платежи» в карточке заявки, отметка оплаты в списке, страница финансов
 * закупок, выбор типа для запчастей сервиса. Ключ — русский текст интерфейса.
 */
const dict: Dict = {
  // Блок «Платежи» в карточке заявки
  "часть графика — когда наступят события": "jadvalning bir qismi — hodisalar yuz berganda",
  "Оплата клиента за запчасти — по КП и оплатам сервисной заявки.": "Mijoz ehtiyot qismlar uchun servis arizasining TT va to'lovlari bo'yicha to'laydi.",
  "Части условий": "Shart qismlari",
  "Создать график": "Jadval yaratish",
  "Досоздать график": "Jadvalni to'ldirish",
  "Продажа клиенту": "Mijozga sotuv",
  "Сумма продажи клиенту": "Mijozga sotuv summasi",
  "Предоплата клиента": "Mijoz oldindan to'lovi",
  "нужна: {n} %": "kerak: {n} %",
  "Строк графика пока нет: даты появятся, когда наступят события условий.": "Jadval qatorlari hali yo'q: sanalar shartlardagi hodisalar yuz berganda paydo bo'ladi.",
  "Графика пока нет.": "Jadval hali yo'q.",
  "оплачено {date}": "{date} to'langan",
  "сверено {sum}": "{sum} solishtirilgan",
  "сверено с выпиской": "ko'chirma bilan solishtirilgan",
  "отметка финансов": "moliya belgisi",
  "сверено частично": "qisman solishtirilgan",
  "ожидается": "kutilmoqda",
  "Условия оплаты не закреплены.": "To'lov shartlari biriktirilmagan.",
  "часть {n}": "{n}-qism",
  "Части не заданы — задайте их в сделке.": "Qismlar berilmagan — ularni bitimda bering.",
  "Сумма продажи — основа графика оплаты клиента (проценты условий считаются от неё).":
    "Sotuv summasi — mijoz to'lov jadvalining asosi (shartlardagi foizlar undan hisoblanadi).",
  "Снять сумму": "Summani olib tashlash",
  "Условия сделки с клиентом": "Mijoz bilan bitim shartlari",
  "Условия сделки с поставщиком": "Yetkazib beruvchi bilan bitim shartlari",
  "«{name}» — индивидуальные условия: части задаются в этой заявке и действуют только для неё. Шаблон в настройках не меняется.":
    "«{name}» — individual shartlar: qismlar shu arizada beriladi va faqat unga amal qiladi. Sozlamalardagi shablon o'zgarmaydi.",
  "Примечание к части": "Qismga izoh",
  "Сохранить условия": "Shartlarni saqlash",
  "Снять отметку об оплате": "To'lov belgisini olib tashlash",
  "от {date}": "{date} dagi",
  "Не в будущем. Отметка финансов; сверка с выпиской — в «AI-финансисте».": "Kelajakdagi sana emas. Moliya belgisi; ko'chirma bilan solishtirish — «AI-moliyachi»da.",
  "Платёж снова станет «к оплате» (или просроченным), этапы оплаты в процессе будут ждать.":
    "To'lov yana «to'lanadigan» (yoki muddati o'tgan) bo'ladi, jarayondagi to'lov bosqichlari kutadi.",
  "Дата вручную": "Qo'lda sana",

  // Список заявок
  "ожидает оплаты": "to'lov kutilmoqda",
  "просрочка оплаты": "to'lov muddati o'tgan",

  // «Финансы закупок»
  "Финансы закупок": "Xaridlar moliyasi",
  "Финансы закупок · OneBase": "Xaridlar moliyasi · OneBase",
  "закупка, продажа, предоплаты и просрочки по заявкам": "arizalar bo'yicha xarid, sotuv, oldindan to'lovlar va kechikishlar",
  "Закупка, продажа, предоплаты и оплаты по заявкам по типам — в сумах": "Turli arizalar bo'yicha xarid, sotuv, oldindan to'lovlar va to'lovlar — so'mda",
  "закупка + затраты заказов «в себестоимость»": "xarid + buyurtmalarning «tannarxga» xarajatlari",
  "по заявкам, где уже есть закупка": "xaridi allaqachon bor arizalar bo‘yicha",
  "Предоплаты клиентов": "Mijozlar oldindan to'lovlari",
  "Предоплаты поставщикам": "Yetkazib beruvchilarga oldindan to'lovlar",
  "Заявок: {n}. Оплата считается выполненной только по выписке банка или отметке финансов.":
    "Arizalar: {n}. To'lov faqat bank ko'chirmasi yoki moliya belgisi bo'yicha bajarilgan hisoblanadi.",
  "Без курса валюты — {n} (их суммы в валюте не вошли в итог).": "Valyuta kursisiz — {n} (ularning valyutadagi summalari jamiga kirmadi).",
  "По заявкам": "Arizalar bo'yicha",
  "За период заявок по типам нет.": "Davr uchun turli arizalar yo'q.",
  "Поставщику: оплачено / долг": "Yetkazib beruvchiga: to'langan / qarz",
  "От клиента: получено / долг": "Mijozdan: olingan / qarz",
  "есть суммы без курса": "kurssiz summalar bor",
  "предоплата {sum}": "oldindan to'lov {sum}",
  "Просроченные платежи": "Muddati o'tgan to'lovlar",
  "Просроченных платежей нет.": "Muddati o'tgan to'lovlar yo'q.",
  "Ближайшие платежи (14 дней)": "Yaqin to'lovlar (14 kun)",
  "Ближайших платежей нет.": "Yaqin to'lovlar yo'q.",
  "от клиента": "mijozdan",
  "поставщику": "yetkazib beruvchiga",

  // Настройки: тип для запчастей сервиса
  "Запчасти сервисных заявок": "Servis arizalari ehtiyot qismlari",
  "Заявки снабжения из сервиса идут процессом выбранного типа. Пусто — прежний путь без процесса; уже идущие заявки доходят своим путём.":
    "Servisdan ta'minot arizalari tanlangan tur jarayoni bo'yicha boradi. Bo'sh — jarayonsiz avvalgi yo'l; boshlangan arizalar o'z yo'li bilan tugaydi.",
  "Тип для запчастей сервиса": "Servis ehtiyot qismlari uchun tur",
  "Без процесса (прежний путь)": "Jarayonsiz (avvalgi yo'l)",
  // Настройки: уведомления и автоматизация (этап 7)
  "Уведомления · Закупки · Настройки · OneBase": "Bildirishnomalar · Xaridlar · Sozlamalar · OneBase",
  "Автоматизация · Закупки · Настройки · OneBase": "Avtomatlashtirish · Xaridlar · Sozlamalar · OneBase",
  "Кому и о чём сообщать по событиям закупок — в OneBase и на устройство": "Xarid hodisalari bo'yicha kimga va nima haqida xabar berish — OneBase'da va qurilmada",
  "Правила «ЕСЛИ событие и условие → ТО действия» для процессов закупок": "Xarid jarayonlari uchun «AGAR hodisa va shart → UNDA amallar» qoidalari",
  "Уведомления приходят в OneBase и на устройство (push). По заявке каждое срабатывает один раз; сроки — по каждой дате платежа или этапа. Проверка — раз в минуту.":
    "Bildirishnomalar OneBase'ga va qurilmaga (push) keladi. Ariza bo'yicha har biri bir marta ishlaydi; muddatlar — har bir to'lov yoki bosqich sanasi bo'yicha. Tekshiruv — daqiqada bir marta.",
  "Новое уведомление": "Yangi bildirishnoma",
  "Уведомлений нет.": "Bildirishnomalar yo'q.",
  "Уведомление действует": "Bildirishnoma amal qiladi",
  "Кому:": "Kimga:",
  "сдвиг {n} дн.": "siljish {n} kun",
  "все типы": "barcha turlar",
  "— все типы —": "— barcha turlar —",
  "Удалить?": "O'chirilsinmi?",
  "Уже отправленное не отзывается. Удалённое можно вернуть из истории настроек.": "Yuborilgani qaytarib olinmaydi. O'chirilganini sozlamalar tarixidan qaytarish mumkin.",
  "За сколько дней до платежа": "To'lovdan necha kun oldin",
  "Через сколько дней просрочки": "Muddat o'tgandan necha kun keyin",
  "Через сколько дней после срока этапа": "Bosqich muddatidan necha kun keyin",
  "Пусто — за 3 дня.": "Bo'sh — 3 kun oldin.",
  "0 или пусто — на следующий день после даты платежа.": "0 yoki bo'sh — to'lov sanasidan keyingi kuni.",
  "0 или пусто — сразу после срока.": "0 yoki bo'sh — muddatdan so'ng darhol.",
  "Под текстом — заявка и подробности события (сумма и дата платежа, этап, заказ).": "Matn ostida — ariza va hodisa tafsilotlari (to'lov summasi va sanasi, bosqich, buyurtma).",
  "ЕСЛИ случилось событие и выполнено условие — ТО выполнить действия. По заявке правило срабатывает один раз; правила не согласуют и не оплачивают.":
    "AGAR hodisa yuz bersa va shart bajarilsa — UNDA amallarni bajarish. Ariza bo'yicha qoida bir marta ishlaydi; qoidalar kelishmaydi va to'lamaydi.",
  "Правил нет.": "Qoidalar yo'q.",
  "Если:": "Agar:",
  "Тогда:": "Unda:",
  "и условие": "va shart",
  "Если — событие": "Agar — hodisa",
  "И условие": "Va shart",
  "Пусто — без условия.": "Bo'sh — shartsiz.",
  "Тогда — действия": "Unda — amallar",
};

export default dict;
