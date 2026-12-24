import type { Dict } from "../core";

/** «Склад»: всё, что есть на складе, и все запчасти каталога завода; «Остатки и операции» — склад снабжения. */
const warehouse: Dict = {
  // Меню и вкладки
  "Разделы склада": "Ombor bo'limlari",
  "Остатки и операции": "Qoldiqlar va operatsiyalar",
  "Остатки и операции · Склад · OneBase": "Qoldiqlar va operatsiyalar · Ombor · OneBase",
  "всё на складе и все запчасти каталога завода": "ombordagi hamma narsa va zavod katalogidagi barcha ehtiyot qismlar",
  "остатки по складам, приход, выдача, списание, инвентаризация": "omborlar bo'yicha qoldiqlar, kirim, berish, hisobdan chiqarish, inventarizatsiya",

  // Экран
  "Всё, что есть на складе, и все запчасти каталога завода": "Ombordagi hamma narsa va zavod katalogidagi barcha ehtiyot qismlar",
  "Приход и выдача": "Kirim va berish",
  "Не удалось загрузить склад": "Omborni yuklab bo'lmadi",
  "Склад пуст": "Ombor bo'sh",
  "На складе нет позиций, и каталог запчастей завода не загружен. Каталог загружается в «CRM → Настройки → Перенос из Google-таблиц».":
    "Omborda pozitsiyalar yo'q, zavodning ehtiyot qismlar katalogi ham yuklanmagan. Katalog «CRM → Sozlamalar → Google-jadvallardan ko'chirish» bo'limida yuklanadi.",
  "Здесь всё, что есть на складе OneBase (остаток — по всем складам вместе), и все детали каталога завода, которых на складе нет.":
    "Bu yerda OneBase omboridagi hamma narsa (qoldiq — barcha omborlar bo'yicha birga) va zavod katalogidagi omborda yo'q barcha detallar.",
  "Позиция склада и деталь каталога — одна строка, если совпал артикул (без пробелов, дефисов, точек и регистра). Доступно — остаток без резерва заявок. «Подходит к» — модели оборудования по каталогу завода.":
    "Artikul mos kelsa (bo'sh joy, defis, nuqta va registrsiz), ombor pozitsiyasi va katalog detali bitta qatorda. Mavjud — arizalar zaxirasisiz qoldiq. «Mos keladi» — zavod katalogi bo'yicha uskuna modellari.",
  "Позиции склада": "Ombor pozitsiyalari",

  // Показатели и вкладки
  "запас по закупке {v} {unit}": "xarid narxida zaxira {v} {unit}",
  "позиций с остатком": "qoldig'i bor pozitsiyalar",
  "доступно меньше минимума": "mavjud miqdor minimumdan kam",
  "меньше минимума": "minimumdan kam",
  "Закончились": "Tugaganlar",
  "карточка на складе есть, остатка нет": "omborda kartochka bor, qoldiq yo'q",
  "остатка нет": "qoldiq yo'q",
  "Только в каталоге": "Faqat katalogda",
  "детали завода, которых на складе нет": "omborda yo'q zavod detallari",
  "на складе нет": "omborda yo'q",
  "деталь": "detal",
  "детали": "detal",
  "деталей": "detal",
  "Есть": "Bor",
  "Мало": "Kam",

  // Отборы и таблица
  "Артикул, название, по-русски": "Artikul, nomi, ruscha",
  "Производитель": "Ishlab chiqaruvchi",
  "Модель оборудования": "Uskuna modeli",
  "Все модели": "Barcha modellar",
  "Подходит к": "Mos keladi",
  "Ещё моделей: {n}": "Yana modellar: {n}",

  // Карточка
  "По каталогу завода: {name}": "Zavod katalogi bo'yicha: {name}",
  "Название завода: {name}": "Zavod nomi: {name}",
  "Последняя закупка, сум": "Oxirgi xarid, so'm",
  "Этой детали нет на складе: карточки склада с таким артикулом нет.": "Bu detal omborda yo'q: bunday artikulli ombor kartochkasi yo'q.",
  "Каталог завода": "Zavod katalogi",
  "Где стоит": "Qayerda o'rnatilgan",
  "В каталоге завода эта деталь не привязана к моделям оборудования.": "Zavod katalogida bu detal uskuna modellariga bog'lanmagan.",
  "Узел": "Uzel",
  "Поз.": "Poz.",
  "На машину": "Bir mashinaga",
  "Название в каталоге": "Katalogdagi nomi",
  "Показаны первые {n} из {total}": "{total} tadan birinchi {n} tasi ko'rsatilgan",
  "Приход, выдача и списание": "Kirim, berish va hisobdan chiqarish",
};

export default warehouse;
