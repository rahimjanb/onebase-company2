#!/usr/bin/env python3
"""Схемы руководства OneBase → diagrams/*.svg. Только факты из аудита кода (source/audit).

    python3 diagrams.py            — все схемы
    python3 diagrams.py --png      — ещё и PNG для просмотра (.build/diagrams/*.png, нужен Chrome)

Цвета (легенда руководства): синий — действие пользователя, зелёный — успешное завершение, оранжевый — ожидание или согласование,
красный — ошибка или блокировка, серый — справочная информация. Белая карточка — раздел системы.
"""
from __future__ import annotations

import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from build import BUILD, DIAGRAMS  # noqa: E402
from diagram_lib import Diagram, legend  # noqa: E402

ALL: dict = {}


def diagram(fn):
    ALL[fn.__name__.replace("_", "-")] = fn
    return fn


# ---------------------------------------------------------------- 1. Архитектура

@diagram
def architecture():
    d = Diagram(820, 540)
    d.group(20, 16, 780, 104, "Сотрудники")
    d.node("pc", 40, 50, 360, 54, "Компьютер", "браузер: Chrome, Edge, Safari", kind="user", icon="monitor")
    d.node("ph", 420, 50, 360, 54, "Телефон", "приложение на экране «Домой» или браузер", kind="user", icon="smartphone")
    d.group(20, 150, 530, 370, "OneBase")
    d.node("web", 40, 186, 490, 60, "Веб-интерфейс OneBase", "меню, списки, формы — одно приложение для компьютера и телефона", icon="layout-grid")
    d.node("api", 40, 290, 490, 70, "Сервер OneBase", "проверяет права на каждом запросе, считает статусы, рассылает напоминания и уведомления", icon="server")
    d.node("db", 40, 410, 150, 84, "База данных", "все записи и история", kind="info", icon="database")
    d.node("fs", 210, 410, 150, 84, "Хранилище файлов", "документы и фото", kind="info", icon="folder")
    d.node("kb", 380, 410, 150, 84, "Знания AI", "поиск по документам базы знаний", kind="info", icon="brain")
    d.group(580, 150, 220, 370, "Внешние сервисы", tone="#F5F5F7", line="#D1D1D6")
    ext = [("c1", "1С:Бухгалтерия", "только чтение: деньги, остатки", "book-open"), ("tg", "Telegram", "сводки, рассылки, агенты", "send"),
           ("ai", "AI-провайдер", "ответы консультанта и аналитика", "sparkles"), ("pu", "Push-уведомления", "в браузере и на телефоне", "bell")]
    for i, (nid, t, sub, ic) in enumerate(ext):
        d.node(nid, 600, 186 + i * 82, 185, 66, t, sub, kind="info", icon=ic)
    d.edge("pc", "web", "вход по логину", "blue", ports=("b", "t"), t=(0.5, 0.367))
    d.edge("ph", "web", "вход по логину", "blue", ports=("b", "t"), t=(0.5, 0.755))
    d.edge("web", "api", "действия сотрудника", "blue", ports=("b", "t"))
    for nid, t in (("db", 0.153), ("fs", 0.5), ("kb", 0.847)):
        d.edge("api", nid, "", "gray", ports=("b", "t"), t=(t, 0.5))
    # Общая шина к внешним сервисам: 1С только отдаёт данные, остальным OneBase отправляет.
    d.line([(530, 325), (565, 325)])
    d.line([(565, 219), (565, 465)])
    d.arrow([(600, 219), (565, 219)], "", "gray")
    for y in (301, 383, 465):
        d.arrow([(565, y), (600, y)], "", "gray")
    return d


# ---------------------------------------------------------------- 2. Карта системы

@diagram
def system_map():
    d = Diagram(1240, 690)
    d.node("home", 420, 12, 400, 46, "Обзор · Мой день · Рабочий стол", "главная: «Требует внимания» из всех разделов", kind="dark", icon="layout-grid")
    cols = (20, 435, 850)
    W = 370

    def column(x, y, title, items, h):
        d.group(x, y, W, h, title)
        for i, (nid, t, icon) in enumerate(items):
            d.node(nid, x + 14, y + 34 + i * 40, W - 28, 34, t, icon=icon)

    column(cols[0], 92, "Продажи и клиенты (CRM)", [
        ("c-cl", "Клиенты, контакты, оборудование", "users"), ("c-dl", "Сделки и шаги", "handshake"), ("c-kp", "Коммерческие предложения (КП)", "file-text"),
        ("c-tr", "ВЭД и партии сырья", "ship"), ("c-sl", "Продажи, оплаты и долги", "receipt")], 248)
    column(cols[1], 92, "Сервис", [
        ("s-tk", "Сервисные заявки", "wrench"), ("s-vs", "Выезды и диагноз", "map-pin"), ("s-pt", "Запчасти по заявке", "package"),
        ("s-kp", "КП и оплаты по заявке", "file-text"), ("s-cs", "Касса сервиса", "wallet")], 248)
    column(cols[2], 92, "Закупки и склад", [
        ("p-rq", "Заявки на закупку и этапы", "clipboard-list"), ("p-sp", "Снабжение: поставщики, тендеры", "truck"),
        ("p-ar", "Поставки и приёмка", "package-check"), ("p-st", "Склад OneBase", "warehouse"), ("p-gd", "Товары (данные 1С)", "boxes")], 248)
    column(cols[0], 388, "Работа команды", [
        ("w-tk", "Задачи, проекты, «Мой день»", "list-checks"), ("w-is", "Управление: вопросы", "flag"), ("w-cl", "Календарь и уведомления", "calendar"),
        ("w-fl", "Файлы и отделы", "folder")], 208)
    column(cols[1], 388, "Финансы", [
        ("f-pl", "Платёжный календарь и план", "calendar-clock"), ("f-ag", "AI-финансист и ДДС", "bot"), ("f-pr", "Финансы закупок", "banknote")], 208)
    column(cols[2], 388, "Интеллект и рассылки", [
        ("a-an", "Аналитик и пульс компании", "chart-line"), ("a-co", "AI-консультант", "message-circle"), ("a-dm", "AI Data Manager", "database"),
        ("a-cm", "Рассылки", "send")], 208)
    d.group(20, 614, 1200, 66, "Настройки", tone="#F5F5F7", line="#D1D1D6")
    x = 170
    for i, (t, w) in enumerate((("Пользователи и роли", 190), ("Отделы", 100), ("Настройки закупок", 180), ("Интеграция 1С", 150), ("Telegram", 118),
                                ("AI и ИИ-агенты", 150))):
        d.node(f"adm{i}", x, 630, w, 34, t, kind="info")
        x += w + 12
    d.arrow([(205, 92), (205, 35), (420, 35)], "", "gray", dashed=True)
    d.arrow([(620, 92), (620, 58)], "", "gray", dashed=True)
    d.arrow([(1035, 92), (1035, 35), (820, 35)], "", "gray", dashed=True)
    d.arrow([(390, 150), (435, 150)], "#1", "blue", both=True)
    d.arrow([(805, 230), (850, 230)], "#2", "blue", both=True)
    d.arrow([(330, 340), (330, 354), (910, 354), (910, 340)], "#3", "blue", both=True)
    d.arrow([(250, 340), (250, 372), (560, 372), (560, 388)], "#4", "green")
    d.arrow([(1110, 340), (1110, 372), (680, 372), (680, 388)], "#5", "green")
    return d


# ---------------------------------------------------------------- 3. Порядок первоначальной настройки

@diagram
def setup_order():
    steps = [
        ("Сервер и первый администратор", "ИТ-специалист: установка, вход администратора", "info", None),
        ("Подключить AI", "Настройки → AI → Провайдеры", "user", "без ключа не работают AI-консультант, «Фокус дня», AI-план"),
        ("Создать пользователей", "Настройки → Пользователи и роли: директор, финансы, руководители, сотрудники", "user",
         "без сотрудника «Финансы» заявки ждут финансиста"),
        ("Назначить руководителей отделов", "Настройки → Отделы → отдел → «Руководители отдела»", "user",
         "без руководителя заявки отдела сразу идут финансисту"),
        ("Маршрут заявок и склады", "Отделы → «Снабжение»: финансист, директор, лимит. Настройки → Закупки: типы и процессы", "user",
         "без опубликованного процесса тип нельзя выбрать в заявке"),
        ("Подключить 1С", "Настройки → Интеграции → «Финансы» → «1С:Бухгалтерия»", "user",
         "до этого пусты «Финансы», «Товары», блок «Деньги»"),
        ("Telegram — по желанию", "Настройки → Telegram: аккаунт, агент, пользователи", "user", "без него нельзя «Привязать Telegram»"),
        ("CRM: реквизиты КП, курсы плана", "CRM → Настройки; Финансы → «Курсы плана»", "user", "без реквизитов КП не выставить и не напечатать"),
        ("Выдать доступы сотрудникам", "логин и пароль, включить уведомления", "ok", None),
    ]
    d = Diagram(820, 20 + len(steps) * 80)
    for i, (t, sub, kind, note) in enumerate(steps):
        y = 16 + i * 80
        d.node(f"s{i}", 20, y, 470, 60, t, sub, kind=kind, num=str(i + 1))
        if i:
            d.edge(f"s{i - 1}", f"s{i}", "", "blue", ports=("b", "t"), t=(0.12, 0.12))
        if note:
            d.node(f"n{i}", 530, y + 4, 270, 52, note, kind="wait")
            d.edge(f"s{i}", f"n{i}", "", "orange", ports=("r", "l"), dashed=True)
    return d


# ---------------------------------------------------------------- 4. Карта зависимостей сущностей

@diagram
def entity_map():
    """Слева направо: что нужно раньше → что появляется позже. Стрелка «A → B»: B не создать без A."""
    d = Diagram(1240, 600)
    X = [20, 262, 504, 746, 990]
    W = 210
    Y = lambda r: 44 + r * 76  # noqa: E731
    H = 58
    for i, h in enumerate(["1 · Настроить", "2 · Основа", "3 · Записи по клиенту", "4 · Документы", "5 · Результат"]):
        d.text(X[i] + 2, 24, h.upper(), size=12, weight=700, color="#5B6B82")

    def n(id, col, row, title, sub, kind="module", rows=1):
        d.node(id, X[col], Y(row), W if col < 4 else 230, H + (rows - 1) * 76, title, sub, kind=kind)

    n("users", 0, 0, "Пользователи и роли", "делается первым", "info")
    n("dict", 0, 1, "Справочники CRM", "создаются сами", "info")
    n("cat", 0, 4, "Категории и единицы", "создаются сами", "info")
    n("dep", 0, 5, "Отделы и руководители", "руководители — вручную", "info")
    n("typ", 0, 6, "Типы закупок", "процесс опубликован", "info")
    n("client", 1, 0, "Клиент", "нужно: менеджер. От клиента — всё, что справа", rows=4)
    n("item", 1, 4, "Позиция склада", "нужно: категория, единица")
    n("deal", 2, 0, "Сделка", "нужно: клиент, направление")
    n("equip", 2, 1, "Оборудование клиента", "нужно: клиент")
    n("kp", 2, 2, "КП", "нужно: клиент, позиции")
    n("sale", 2, 3, "Отгрузка", "нужно: клиент, направление, остаток")
    n("task", 2, 5, "Задача", "нужно: отдел; проект — по желанию")
    n("sched", 3, 0, "График оплат", "по сделке", "wait")
    n("ticket", 3, 1, "Сервисная заявка", "запчасти → заявка на закупку")
    n("req", 3, 2, "Реквизиты КП и курсы", "CRM → Настройки, «Курсы плана»", "info")
    n("debt", 3, 3, "Долг и оплаты", "из отгрузок и оплат", "wait")
    n("preq", 3, 6, "Заявка на закупку", "нужно: отдел, позиции")
    n("cal", 4, 0, "Платёжный календарь", "графики сделок, долги клиентов, платежи по заявкам", "ok", rows=4)
    n("stock", 4, 5, "Остаток склада", "приход, резерв под заявки, выдача, отгрузка", "ok", rows=2)
    b, g, gr = "blue", "gray", "green"
    d.edge("users", "client", "", g, ports=("r", "l"), t=(0.5, 0.5 * H / (H + 228)))
    d.edge("dict", "client", "", g, ports=("r", "l"), t=(0.5, (76 + H / 2) / (H + 228)))
    for i, nid in enumerate(("deal", "equip", "kp", "sale")):
        d.edge("client", nid, "", b, ports=("r", "l"), t=((i * 76 + H / 2) / (H + 228), 0.5))
    d.edge("deal", "sched", "", b)
    d.edge("sched", "cal", "", gr, ports=("r", "l"), t=(0.5, (H / 2) / (H + 228)))
    d.edge("equip", "ticket", "", b)
    d.edge("req", "kp", "", g, ports=("l", "r"))
    d.edge("sale", "debt", "", b)
    d.edge("debt", "cal", "", gr, ports=("r", "l"), t=(0.5, (228 + H / 2) / (H + 228)))
    d.edge("cat", "item", "", g)
    d.arrow([(472, Y(4) + 20), (488, Y(4) + 20), (488, Y(3) + 44), (504, Y(3) + 44)], "", g)
    d.arrow([(472, Y(4) + 44), (1105, Y(4) + 44), (1105, Y(5))], "приход и отгрузка меняют остаток", g, label_seg=0, label_at=0.62)
    d.edge("dep", "task", "", g)
    d.arrow([(230, Y(5) + 44), (246, Y(5) + 44), (246, Y(6) + 18), (746, Y(6) + 18)], "", g)
    d.arrow([(230, Y(6) + 40), (746, Y(6) + 40)], "", g)
    d.edge("preq", "stock", "", b, ports=("r", "l"), t=(0.5, (76 + H / 2) / (H + 76)))
    return d


# ---------------------------------------------------------------- 5. Потоки данных

@diagram
def data_flows():
    d = Diagram(1240, 640)
    d.text(20, 40, "КТО ВВОДИТ", size=12, weight=700, color="#5B6B82")
    d.group(262, 20, 966, 486, "Разделы OneBase")
    for nid, y, t, sub in (("p1", 60, "Менеджеры продаж", "клиенты, сделки, продажи"), ("p2", 230, "Сервис", "руководитель и инженеры"),
                           ("p3", 400, "Сотрудники отделов", "и снабжение")):
        d.node(nid, 20, y, 210, 74, t, sub, kind="user", icon="user")
    d.node("crm", 290, 60, 240, 74, "CRM", "сделки, КП, отгрузки, оплаты", icon="handshake")
    d.node("svc", 290, 230, 240, 74, "Сервис", "заявки, выезды, диагноз", icon="wrench")
    d.node("req", 290, 400, 240, 74, "Заявки на закупку", "позиции, этапы, платежи", icon="clipboard-list")
    d.node("stk", 660, 230, 230, 74, "Склад OneBase", "приход, резерв, выдача", icon="warehouse")
    d.node("fin", 965, 60, 240, 74, "Финансы", "платёжный календарь, план, факт", icon="calendar-clock")
    d.node("c1", 965, 220, 160, 60, "1С", "только чтение", kind="info", icon="book-open")
    d.node("gds", 965, 320, 160, 64, "Товары", "остатки для продажи", icon="boxes")
    for a, b2 in (("p1", "crm"), ("p2", "svc"), ("p3", "req")):
        d.edge(a, b2, "", "blue")
    d.edge("crm", "fin", "графики оплат, долги клиентов", "green")
    d.arrow([(530, 123), (775, 123), (775, 230)], "отгрузка списывает", "blue", label_seg=1)
    d.edge("svc", "stk", "резерв и выдача\nзапчастей", "blue")
    d.arrow([(530, 415), (735, 415), (735, 304)], "приход, резерв,\nвыдача", "blue", label_seg=0)
    d.arrow([(530, 448), (1170, 448), (1170, 134)], "платежи поставщикам", "orange", label_seg=0, label_at=0.6)
    d.edge("svc", "crm", "КП, последнее обслуживание", "blue", ports=("t", "b"))
    d.edge("svc", "req", "«Запчасти для сервиса»", "orange", ports=("b", "t"))
    d.arrow([(1010, 220), (1010, 134)], "деньги, факт", "gray")
    d.arrow([(1045, 280), (1045, 320)], "", "gray")
    # Куда попадают
    d.text(20, 528, "КУДА ПОПАДАЮТ", size=12, weight=700, color="#5B6B82")
    d.arrow([(745, 506), (745, 542)], "", "green")
    d.line([(130, 542), (1110, 542)], "green")
    outs = [("Обзор", "«Требует внимания»", "layout-grid"), ("Уведомления", "колокольчик и push", "bell"), ("AI-консультант, Аналитик", "читают по правам", "sparkles"),
            ("Утренняя сводка", "в Telegram, пн–сб", "send"), ("Excel и PDF", "выгрузки и сводки", "file-down")]
    for i, (t, sub, ic) in enumerate(outs):
        x = 20 + i * 245
        d.node(f"o{i}", x, 564, 220, 64, t, sub, kind="ok", icon=ic)
        d.arrow([(x + 110, 542), (x + 110, 564)], "", "green")
    return d


# ---------------------------------------------------------------- 6. Сквозные процессы

class Proc:
    """Процесс по дорожкам (роли сверху вниз) и шагам (колонки слева направо)."""

    def __init__(self, lanes, cols, width=1300, lane_h=104, w=168, h=66):
        self.lane_h, self.w, self.h = lane_h, w, h
        self.step = (width - 50 - w) / (cols - 1)
        self.d = Diagram(width, 14 + len(lanes) * lane_h)
        for i, nm in enumerate(lanes):
            y = 10 + i * lane_h
            self.d.parts_bg.append(f'<rect x="12" y="{y}" width="{width - 24}" height="{lane_h - 6}" rx="14" fill="{"#EEF3FA" if i % 2 == 0 else "#F7F8FB"}" stroke="#E3E8F0"/>')
            self.d.text(26, y + 17, nm.upper(), size=10.5, weight=700, color="#5B6B82")

    def at(self, col, lane):
        return 30 + col * self.step, 10 + lane * self.lane_h + 24

    def n(self, id, col, lane, title, sub="", kind="user", num=None):
        x, y = self.at(col, lane)
        self.d.node(id, x, y, self.w, self.h, title, sub, kind=kind, num=num)


@diagram
def proc_equipment():
    p = Proc(["Менеджер по оборудованию", "Клиент", "Сервис"], 7, w=156, h=80, lane_h=118)
    p.n("a1", 0, 0, "Сделка", "клиент, этапы «Лид» и «Квалификация»", num="1")
    p.n("a3", 1, 0, "КП", "собрать и выставить", num="2")
    p.n("b1", 2, 1, "Решение", "«КП отправлено», «Переговоры»", "wait", num="3")
    p.n("a5", 3, 0, "Договор", "номер, дата, график оплат", num="4")
    p.n("lost", 3, 1, "Проиграна", "причина или комментарий", "error")
    p.n("b2", 4, 1, "Предоплата", "отметка в графике оплат", "wait", num="5")
    p.n("a7", 5, 0, "Поставка", "ВЭД, этап «Отгрузка»", num="6")
    p.n("s1", 5, 2, "Монтаж и запуск", "заявка «Пусконаладка»", num="7")
    p.n("ok", 6, 2, "Завершена", "100 %", "ok")
    d = p.d
    d.edge("a1", "a3", "", "blue")
    d.edge("a3", "b1", "", "blue", ports=("r", "t"), t=(0.5, 0.3))
    d.edge("b1", "a5", "согласен", "green", ports=("t", "l"), t=(0.75, 0.5))
    d.edge("b1", "lost", "", "red")
    d.edge("a5", "b2", "", "orange", ports=("r", "t"), t=(0.5, 0.5))
    d.edge("b2", "a7", "", "green", ports=("r", "l"), t=(0.5, 0.75))
    d.edge("a7", "s1", "", "blue", ports=("b", "t"))
    d.edge("s1", "ok", "", "green")
    return d


@diagram
def proc_consumables():
    p = Proc(["Менеджер по расходникам", "Клиент", "Склад и финансы"], 7, w=156, h=80, lane_h=118)
    p.n("q", 0, 0, "Запрос клиента", "«Новый» → «Цена отправлена»", num="1")
    p.n("s", 1, 0, "Отгрузка", "товар со склада, срок оплаты", num="2")
    p.n("w", 2, 0, "Накладная", "Excel-бланк для клиента", num="3")
    p.n("st", 1, 2, "Остаток склада", "уменьшился", "info")
    p.n("db", 3, 1, "Долг клиента", "срок не наступил", "wait", num="4")
    p.n("od", 4, 1, "Просрочка", "видна во вкладке «Долги»", "error")
    p.n("p", 5, 1, "Оплата клиента", "менеджер вносит оплату", num="5")
    p.n("ok", 6, 1, "Долга нет", "или аванс", "ok")
    p.n("cal", 3, 2, "Платёжный календарь", "план поступлений", "info")
    d = p.d
    d.edge("q", "s", "", "blue")
    d.edge("s", "w", "", "blue")
    d.edge("s", "st", "списание", "gray", ports=("b", "t"))
    d.edge("w", "db", "", "orange", ports=("r", "t"), t=(0.5, 0.5))
    d.edge("db", "od", "", "red")
    d.edge("od", "p", "", "blue")
    d.edge("p", "ok", "", "green")
    d.edge("db", "cal", "", "gray", ports=("b", "t"))
    (x3, y1), (x5, _) = p.at(3, 1), p.at(5, 1)
    d.arrow([(x3 + p.w * 0.75, y1), (x3 + p.w * 0.75, y1 - 14), (x5 + p.w * 0.25, y1 - 14), (x5 + p.w * 0.25, y1)],
            "оплата в срок", "green", dashed=True)
    return d


@diagram
def proc_service():
    p = Proc(["Руководитель сервиса", "Инженер", "Клиент и касса", "Склад и снабжение"], 7)
    p.n("n", 0, 0, "Новая заявка", "клиент, вид работ, срочность", num="1")
    p.n("e", 1, 0, "Инженер", "назначить, дата выезда", num="2")
    p.n("cn", 0, 1, "Отменена", "из любого статуса, с причиной", "error")
    p.n("v", 1, 1, "Выезд", "проведён → «В работе»", num="3")
    p.n("dg", 2, 1, "Диагноз", "гарантия или платно", num="4")
    p.n("kp", 3, 2, "КП клиенту", "«Ожидает согласования КП»", "wait", num="5")
    p.n("pay", 4, 2, "Оплата", "«Ожидает оплаты» → «Оплачено»", "wait", num="6")
    p.n("pt", 3, 3, "Запчасти", "резерв со склада или закупка", "wait", num="7")
    p.n("rd", 5, 3, "Готово к выдаче", "выдать запчасти", "ok")
    p.n("rp", 5, 1, "Ремонт завершён", "что сделано", num="8")
    p.n("done", 6, 0, "Выполнена", "закрыть заявку", "ok")
    d = p.d
    d.edge("n", "e", "", "blue")
    d.edge("e", "v", "", "blue", ports=("b", "t"))
    d.edge("n", "cn", "", "red", ports=("b", "t"), dashed=True)
    d.edge("v", "dg", "", "blue")
    d.edge("dg", "kp", "платно", "orange", ports=("r", "t"), t=(0.5, 0.3))
    d.edge("dg", "pt", "гарантия", "green", ports=("b", "l"), t=(0.5, 0.5))
    d.edge("kp", "pay", "", "orange")
    d.edge("pay", "pt", "", "orange", ports=("b", "t"), t=(0.5, 0.75))
    d.edge("pt", "rd", "", "green")
    d.edge("rd", "rp", "", "blue", ports=("t", "b"))
    d.edge("rp", "done", "", "green", ports=("r", "b"), t=(0.5, 0.5))
    return d


@diagram
def proc_procurement():
    p = Proc(["Сотрудник отдела", "Согласующие", "Снабжение", "Кладовщик"], 7)
    p.n("rq", 0, 0, "Заявка", "позиции, причина, срок", num="1")
    p.n("rw", 2, 0, "Доработка", "комментарий обязателен", "wait")
    p.n("rj", 3, 0, "Отклонена", "с причиной", "error")
    p.n("hd", 1, 1, "Руководитель отдела", "первый шаг", "wait", num="2")
    p.n("fn", 2, 1, "Финансист", "«Ожидает финансиста»", "wait", num="3")
    p.n("dr", 3, 1, "Директор", "если сумма выше лимита", "wait", num="4")
    p.n("ap", 4, 1, "Утверждена", "передана в снабжение", "ok")
    p.n("st", 0, 3, "Всё есть на складе", "финансист и директор не нужны", "ok")
    p.n("bt", 4, 2, "Закупка", "«Куплено», заказ, поставка", num="5")
    p.n("in", 5, 3, "Приход и резерв", "приёмка на склад", num="6")
    p.n("is", 6, 3, "Выдача", "«Выдать со склада»", num="7")
    p.n("ok", 6, 0, "Выполнена", "всё выдано", "ok")
    d = p.d
    d.edge("rq", "hd", "", "blue", ports=("r", "t"), t=(0.5, 0.3))
    d.edge("hd", "fn", "", "orange")
    d.edge("fn", "dr", "", "orange")
    d.edge("dr", "ap", "", "green")
    d.arrow([(p.at(2, 1)[0] + 75, p.at(2, 1)[1] + 66), (p.at(2, 1)[0] + 75, p.at(2, 1)[1] + 80), (p.at(4, 1)[0] + 40, p.at(2, 1)[1] + 80),
             (p.at(4, 1)[0] + 40, p.at(2, 1)[1] + 66)], "в пределах лимита", "green", label_seg=1)
    d.edge("ap", "bt", "", "green", ports=("b", "t"))
    d.edge("bt", "in", "", "blue", ports=("r", "t"))
    d.edge("in", "is", "", "blue")
    d.edge("is", "ok", "", "green", ports=("t", "b"))
    d.edge("hd", "rw", "вернуть", "orange", ports=("t", "b"), t=(0.5, 0.3), bend=113)
    d.edge("fn", "rj", "отклонить", "red", ports=("t", "b"), t=(0.8, 0.5), bend=125)
    d.edge("rq", "st", "", "green", ports=("b", "t"), t=(0.85, 0.85))
    d.text(p.at(0, 1)[0] + 134, p.at(0, 1)[1] + 40, "всё со склада", size=10.5, weight=600, color="#34C759", anchor="end")
    return d


# ---------------------------------------------------------------- 7. Жизненные циклы

def chain(d, items, y, x0=20, w=148, gap=22, h=58, color="blue"):
    prev = None
    for i, (nid, t, s, kind) in enumerate(items):
        d.node(nid, x0 + i * (w + gap), y, w, h, t, s, kind=kind)
        if prev:
            d.edge(prev, nid, "", color)
        prev = nid


@diagram
def life_deal():
    d = Diagram(820, 300)
    d.text(20, 18, "ОТКРЫТЫЕ ЭТАПЫ", size=11.5, weight=700, color="#5B6B82")
    chain(d, [("l", "Лид", "10 %", "user"), ("q", "Квалификация", "20 %", "user"), ("p", "КП отправлено", "40 %", "wait"),
              ("n", "Переговоры", "60 %", "wait")], 28, w=170, gap=40)
    d.text(20, 142, "ВЫИГРАННЫЕ ЭТАПЫ — ДАТЫ СТАВЯТСЯ САМИ", size=11.5, weight=700, color="#5B6B82")
    chain(d, [("c", "Договор", "90 %", "ok"), ("pp", "Предоплата", "", "ok"), ("sh", "Отгрузка", "", "ok"), ("in", "Монтаж и запуск", "", "ok"),
              ("dn", "Завершена", "100 %", "ok")], 152, w=136, gap=25, color="green")
    nx = d.nodes["n"].cx
    cx = d.nodes["c"].cx
    d.arrow([(nx, 86), (nx, 112), (cx, 112), (cx, 152)], "договор подписан", "green", label_seg=1)
    d.node("any", 20, 236, 300, 52, "Любой этап", "переходы свободные: вперёд, назад, через этапы", kind="info")
    d.node("lost", 560, 236, 240, 52, "Проиграна", "0 % · причина или комментарий", kind="error")
    d.edge("any", "lost", "«Сделка проиграна»", "red", dashed=True)
    return d


@diagram
def life_quote():
    d = Diagram(820, 250)
    d.node("dr", 20, 40, 170, 60, "Черновик", "правится, автосохранение", "user")
    d.node("sn", 240, 40, 180, 60, "Выставлено", "реквизиты зафиксированы", "wait")
    d.node("ac", 480, 10, 150, 52, "Принято", "клиент согласен", "ok")
    d.node("rj", 480, 80, 150, 52, "Отказ", "причина обязательна", "error")
    d.node("fx", 660, 10, 140, 122, "«Исправить» с причиной", "так правят выставленное, принятое и отказ; «было → стало» в журнале", "info")
    d.node("cn", 240, 176, 180, 56, "Отменено", "не правится", "error")
    d.node("cp", 560, 176, 240, 56, "Копия КП", "новый черновик", "info")
    d.edge("dr", "sn", "выставить", "blue")
    d.edge("sn", "ac", "", "green", ports=("r", "l"), t=(0.3, 0.5))
    d.edge("sn", "rj", "", "red", ports=("r", "l"), t=(0.7, 0.5))
    d.arrow([(290, 100), (290, 140), (105, 140), (105, 100)], "вернуть в черновик + причина", "orange", label_seg=1)
    d.edge("sn", "cn", "отменить", "red", ports=("b", "t"), t=(0.78, 0.78), dashed=True)
    d.edge("cn", "cp", "создать копию", "gray")
    return d


@diagram
def life_service():
    d = Diagram(820, 520)
    groups = [
        ("Приём", ["Новая", "Назначен инженер", "Запланирован выезд"], "user"),
        ("Диагностика", ["В работе", "Ожидает повторного выезда", "Диагностика завершена"], "user"),
        ("Согласование", ["Ожидает согласования КП", "КП согласовано", "Ожидает оплаты", "Оплачено"], "wait"),
        ("Запчасти", ["Ожидает инвойс", "Ожидает поступления запчастей", "Запчасти поступили", "Готово к выдаче", "Запчасти выданы"], "wait"),
        ("Завершение", ["Ремонт завершён", "Выполнена"], "ok"),
    ]
    W = 148
    for gi, (title, sts, kind) in enumerate(groups):
        gx = 20 + gi * 160
        d.group(gx, 14, W + 4, 440, title)
        for i, st in enumerate(sts):
            k = "ok" if st in ("Готово к выдаче", "Запчасти выданы") else kind
            d.node(f"g{gi}{i}", gx + 8, 50 + i * 78, W - 12, 56, st, kind=k)
        if gi:
            d.arrow([(gx - 8, 236), (gx + 2, 236)], "", "blue")
    d.node("cn", 20, 466, 300, 44, "Отменена — из любого статуса, с причиной", kind="error")
    d.node("auto", 340, 466, 460, 44, "Статус не выбирают вручную: он пересчитывается после каждого действия", kind="info")
    return d


@diagram
def life_request():
    d = Diagram(820, 352)
    chain(d, [("dr", "Черновик", "не отправлена", "user"), ("hd", "Ожидает руководителя", "", "wait"), ("fn", "Ожидает финансиста", "", "wait"),
              ("di", "Ожидает директора", "сумма выше лимита", "wait")], 20, w=176, gap=24, h=62, color="orange")
    chain(d, [("ap", "Утверждена", "можно закупать", "ok"), ("pt", "Частично выполнена", "выдана часть", "ok"), ("dn", "Выполнена", "всё выдано", "ok")],
          150, w=176, gap=24, h=62, color="green")
    fx, dx, ax = d.nodes["fn"].cx, d.nodes["di"].cx, d.nodes["ap"].cx
    d.line([(dx, 82), (dx, 114), (fx, 114)], "green")
    d.arrow([(fx, 82), (fx, 114), (ax, 114), (ax, 150)], "согласовано", "green", label_seg=1)
    d.node("st", 620, 150, 180, 62, "Всё есть на складе", "без финансиста и директора", "info")
    d.text(20, 248, "НА ЛЮБОМ ШАГЕ «ОЖИДАЕТ…»", size=11.5, weight=700, color="#5B6B82")
    d.node("rw", 20, 260, 240, 62, "Требуется доработка", "«Вернуть на доработку» + что исправить", "wait")
    d.node("rj", 290, 260, 240, 62, "Отклонена", "«Отклонить» + почему", "error")
    d.node("cn", 560, 260, 240, 62, "Отменена", "автор — до утверждения", "error")
    d.text(20, 340, "После доработки автор отправляет заявку снова — она идёт по маршруту заново.", size=11, color="#636366")
    return d


@diagram
def life_task():
    d = Diagram(820, 250)
    chain(d, [("n", "Новая", "", "user"), ("w", "В работе", "«Взять в работу»", "user"), ("r", "На проверке", "«Отправить на проверку»", "wait"),
              ("d", "Выполнена", "«Принять результат»", "ok")], 30, w=170, gap=34, h=62)
    rx, wx = d.nodes["r"].cx, d.nodes["w"].cx
    d.arrow([(rx, 92), (rx, 122), (wx, 122), (wx, 92)], "вернуть на доработку", "orange", label_seg=1)
    d.node("c", 20, 170, 230, 56, "Отменена", "причина — по желанию", "error")
    d.node("b", 290, 170, 240, 56, "Заблокирована", "метка, не статус: «что мешает»", "error")
    d.node("a", 570, 170, 230, 56, "Архив", "выполненные и отменённые", "info")
    return d


@diagram
def life_issue():
    d = Diagram(820, 190)
    chain(d, [("o", "Открыт", "при создании", "user"), ("w", "В работе", "", "wait")], 40, w=190, gap=50, h=62)
    d.node("r", 520, 10, 280, 56, "Решён", "нужно «Решение»", "ok")
    d.node("s", 520, 86, 280, 56, "Снят", "нужно «Почему снят»", "info")
    d.edge("w", "r", "", "green", ports=("r", "l"), t=(0.3, 0.5))
    d.edge("w", "s", "", "gray", ports=("r", "l"), t=(0.7, 0.5))
    d.text(20, 160, "Состояние меняют автор, ответственный или руководство через «Изменить или решить».", size=11.5, color="#636366")
    d.text(20, 178, "Возврат в «Открыт» или «В работе» снимает дату закрытия.", size=11.5, color="#636366")
    return d


@diagram
def legend_strip():
    d = Diagram(820, 34)
    legend(d, 6, 10)
    return d


def to_png(paths: list[Path]) -> None:
    out = BUILD / "diagrams"
    out.mkdir(parents=True, exist_ok=True)
    chrome = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
    for p in paths:
        svg = p.read_text()
        import re  # noqa: PLC0415
        m = re.search(r'viewBox="0 0 ([\d.]+) ([\d.]+)"', svg)
        w, h = int(float(m.group(1))), int(float(m.group(2)))
        page = out / f"{p.stem}.html"
        page.write_text(f'<html><head><link rel="stylesheet" href="{(BUILD.parent.parent / "assets/fonts/fonts.css").as_uri()}">'
                        f'<style>body{{margin:0;background:#F5F5F7}} svg{{width:{w}px;height:{h}px;display:block}}</style></head><body>{svg}</body></html>')
        subprocess.run([chrome, "--headless=new", "--hide-scrollbars", f"--window-size={w},{h}", "--force-device-scale-factor=1.5",
                        f"--screenshot={out / (p.stem + '.png')}", page.as_uri()], check=True, capture_output=True)
    print(f"PNG: {out}")


if __name__ == "__main__":
    only = [a for a in sys.argv[1:] if not a.startswith("--")]
    made = []
    for name, fn in ALL.items():
        if only and name not in only:
            continue
        path = DIAGRAMS / f"{name}.svg"
        fn().save(path)
        made.append(path)
    print(f"схем: {len(made)} → {DIAGRAMS}")
    if "--png" in sys.argv:
        to_png(made)
