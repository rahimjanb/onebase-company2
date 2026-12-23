#!/usr/bin/env python3
"""Демо-данные глав «Финансы», «AI-финансист и ДДС», «AI-инструменты», «Рассылки» — ТОЛЬКО для локальной демо-базы (через API).

    cd source/demo && <python с openpyxl> seed_finance.py [--step finance|cashflow|comms|all]

Что создаётся (всё вымышленное):
- «Финансы»: кредит банка с графиком (три платежа оплачены), плановые платежи «Аренда» и «Зарплата» сериями на полгода,
  наличные расходы за ноябрь–декабрь, бюджет 2027 года по пяти статьям;
- «AI-финансист»: юрлица «ООО «Демо Техника»» и «ООО «Демо Сервис»» с доступом финансиста и бухгалтера; справочник статей ДДС
  из файла; счета и кассы; правила разнесения; выписки банка за ноябрь и 1–14 декабря (подтверждены и разнесены);
  ручные операции (подтверждённые, ждущая подтверждения, отклонённая); обязательства, одно — оплачено частично (сверка);
- файлы в $ONEBASE_MANUAL_DEMO/finance/: справочник статей и выписка за 15–22 декабря — её загружают
  в шагах скриншотов (screens/finance.json), а не здесь;
- «Рассылки»: аккаунт Telegram продаж без подключения (только название) и рассылка-черновик; ИИ-агент отдела финансов (выключен);
- пульс компании не собирается: он общий для всех экранов (карточка в меню), в главе снято пустое состояние.
Повторный запуск ничего не задваивает: записи ищутся по названию, номеру документа или файлу.
"""
from __future__ import annotations

import argparse
import json
import mimetypes
import sys
import urllib.parse
import urllib.request
import uuid
from datetime import date, timedelta
from pathlib import Path

import seed_demo as S

OUT = S.init()
FILES = OUT / "finance"
FILES.mkdir(exist_ok=True)
TODAY = date.today()

_users = S.call("GET", "/api/users")
USERS = {u["login"]: u["id"] for u in _users["users"]}
U = lambda key: USERS[f"demo.{key}"]  # noqa: E731

CF = "/api/finance-agent/cash-flow"
PLAN = "/api/finance/plan"


def q(s: str) -> str:
    return urllib.parse.quote(s)


def upload(path: str, file: Path, who: str, fields: dict | None = None):
    boundary = "----onebase" + uuid.uuid4().hex
    parts = b""
    for k, v in (fields or {}).items():
        parts += f"--{boundary}\r\nContent-Disposition: form-data; name=\"{k}\"\r\n\r\n{v}\r\n".encode()
    parts += (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{file.name}\"\r\n"
              f"Content-Type: {mimetypes.guess_type(file.name)[0] or 'application/octet-stream'}\r\n\r\n").encode()
    body = parts + file.read_bytes() + f"\r\n--{boundary}--\r\n".encode()
    req = urllib.request.Request(S.API + path, data=body, method="POST",
                                 headers={"Content-Type": f"multipart/form-data; boundary={boundary}", "Authorization": f"Bearer {S.TOKENS[who]}"})
    with urllib.request.urlopen(req) as r:
        return json.loads(r.read())


# ---------------------------------------------------------------- файлы (вымышленные)

ITEMS = [
    # Статья, Раздел, Тип, Когда использовать
    ("От покупателей: оборудование", "Операционная деятельность", "Поступление", "Оплаты клиентов по договорам на оборудование"),
    ("От покупателей: запчасти и расходники", "Операционная деятельность", "Поступление", "Клипсы, петли, запчасти, ножи"),
    ("От покупателей: сервис", "Операционная деятельность", "Поступление", "Ремонт и обслуживание по актам"),
    ("Поставщикам: оборудование", "Операционная деятельность", "Платёж", "Оплата производителям оборудования"),
    ("Поставщикам: товары и запчасти", "Операционная деятельность", "Платёж", "Клипсы, петли, запчасти для продажи"),
    ("Зарплата: сотрудники", "Операционная деятельность", "Платёж", "Зарплатный проект банка"),
    ("Налоги: НДС", "Операционная деятельность", "Платёж", None),
    ("Аренда: офис и склад", "Операционная деятельность", "Платёж", None),
    ("Логистика: доставка и таможня", "Операционная деятельность", "Платёж", "Перевозка, таможенное оформление"),
    ("Связь: интернет и телефония", "Операционная деятельность", "Платёж", None),
    ("Офис: хозяйственные расходы", "Операционная деятельность", "Платёж", "Канцтовары, вода, мелкий ремонт"),
    ("Банк: комиссии", "Операционная деятельность", "Платёж", None),
    ("Кредиты: погашение и проценты", "Финансовая деятельность", "Платёж", "Платежи по графику кредита"),
    ("Перемещение: между своими счетами", "Технические операции", "Перемещение", "Снятие в кассу, переводы между своими счетами"),
]

BANK = "Демо Банк UZS"
BANK_EUR = "Демо Банк EUR"
CASH = "Касса офиса"
LOAN_CONTRACT = "КД-2026/045"


def items_file() -> Path:
    from openpyxl import Workbook
    path = FILES / "Статьи ДДС (демо).xlsx"
    wb = Workbook()
    ws = wb.active
    ws.title = "Статьи"
    ws.append(["Статья", "Раздел", "Тип", "Когда использовать"])
    for row in ITEMS:
        ws.append(list(row))
    for col, w in zip("ABCD", (40, 30, 14, 44)):
        ws.column_dimensions[col].width = w
    wb.save(path)
    return path


def statement_file(name: str, title: str, rows: list[tuple]) -> Path:
    """Выписка банка: шапка с периодом, затем таблица. Строка: дата, номер, контрагент, ИНН, назначение, приход, расход."""
    from openpyxl import Workbook
    path = FILES / name
    wb = Workbook()
    ws = wb.active
    ws.title = "Выписка"
    ws.append([title])
    ws.append(["Счёт 20208000000000000001 · АКБ «Демо Банк» · данные вымышлены"])
    ws.append([])
    ws.append(["Дата", "Номер документа", "Контрагент", "ИНН", "Назначение платежа", "Приход", "Расход", "Счёт"])
    for dt, num, who, inn, purpose, inc, exp in rows:
        ws.append([dt.strftime("%d.%m.%Y"), num, who, inn, purpose, inc, exp, BANK])
    for col, w in zip("ABCDEFGH", (12, 10, 30, 12, 60, 14, 14, 16)):
        ws.column_dimensions[col].width = w
    wb.save(path)
    return path


def loan_payment_amount(month: int, year: int = 2026) -> int:
    """Сумма платежа по кредиту из графика (основной долг + проценты) на 15-е число месяца."""
    loan = find_loan()
    if not loan:
        return 56_150_000
    card = S.call("GET", f"{PLAN}/loans/{loan['id']}", who="finance")
    for p in card["payments"]:
        if p["dueDate"] == date(year, month, 15).isoformat():
            return int(round(p["total"]))
    return 56_150_000


def november_rows():
    D = lambda d: date(2026, 11, d)  # noqa: E731
    return [
        (D(3), "1101", "ООО «Мясной двор»", "309000101", "Оплата по договору Д-2026/097 за шприц вакуумный, окончательный расчёт", 186_000_000, None),
        (D(5), "412", "ООО «Демо Недвижимость»", "309000162", "Аренда офиса и склада за ноябрь 2026 по договору № 12/2026", None, 18_000_000),
        (D(6), "413", "ООО «Клип Систем Трейд»", "309000153", "Оплата за клипсы алюминиевые по счёту № 377", None, 64_000_000),
        (D(10), "414", "АКБ «Демо Банк»", "309000163", "Перечисление заработной платы за октябрь 2026, зарплатный проект", None, 138_000_000),
        (D(12), "1102", "ЧП «Колбасный цех Самарканд»", "309000102", "Оплата за клипсы и петли по счёту № 2611", 18_600_000, None),
        (D(14), "415", "ООО «Демо Логистик»", "309000164", "Доставка оборудования из Ташкента в Фергану, ТТН № 5512", None, 6_800_000),
        (D(15), "416", "АКБ «Демо Банк»", "309000163", f"Погашение кредита и процентов по договору {LOAN_CONTRACT}", None, loan_payment_amount(11)),
        (D(18), "417", "ООО «Евро Парт Сервис»", "309000152", "Оплата за запчасти к куттеру по счёту № 5521", None, 21_300_000),
        (D(20), "1103", "ООО «Деликатес Плюс»", "309000104", "Оплата за ножи куттера по счёту № 2598", 7_400_000, None),
        (D(25), "418", "Бюджет (налоги)", None, "НДС за октябрь 2026", None, 41_000_000),
        (D(26), "1104", "ООО «Фуд Продакт Групп»", "309000103", "Сервисное обслуживание шприца, акт № 77", 12_500_000, None),
        (D(30), "419", "АКБ «Демо Банк»", "309000163", "Комиссия банка за ведение счёта, ноябрь 2026", None, 450_000),
    ]


def december1_rows():
    D = lambda d: date(2026, 12, d)  # noqa: E731
    return [
        (D(1), "420", "ООО «Демо Техника»", "300000001", "Получение наличных в кассу на хозяйственные расходы", None, 10_000_000),
        (D(3), "1105", "ООО «Деликатес Плюс»", "309000104", "Оплата за уплотнители шприца по счёту № 2621", 5_700_000, None),
        (D(4), "1106", "ООО «Халяль Фуд Сервис»", "309000106", "Оплата за петли подвесные по счёту № 2630", 3_900_000, None),
        (D(5), "421", "ООО «Демо Недвижимость»", "309000162", "Аренда офиса и склада за декабрь 2026 по договору № 12/2026", None, 18_000_000),
        (D(9), "1107", "ЧП «Колбасный цех Самарканд»", "309000102", "Оплата за клипсы по счёту № 2644", 24_000_000, None),
        (D(10), "422", "АКБ «Демо Банк»", "309000163", "Перечисление заработной платы за ноябрь 2026, зарплатный проект", None, 141_500_000),
        (D(12), "423", "ООО «Клип Систем Трейд»", "309000153", "Частичная оплата по счёту № 418 за клипсы", None, 48_000_000),
        (D(14), "424", "ООО «Демо Логистик»", "309000164", "Таможенное оформление запчастей, ГТД № 0412", None, 4_200_000),
    ]


def december2_rows():
    """Выписка 15–22 декабря — её загружают в интерфейсе (скриншоты мастера загрузки)."""
    D = lambda d: date(2026, 12, d)  # noqa: E731
    return [
        (D(15), "425", "АКБ «Демо Банк»", "309000163", f"Погашение кредита и процентов по договору {LOAN_CONTRACT}", None, loan_payment_amount(12)),
        (D(15), "426", "АКБ «Демо Банк»", "309000163", "Комиссия банка за ведение счёта, декабрь 2026", None, 450_000),
        (D(16), "1108", "ООО «Деликатес Плюс»", "309000104", "Оплата за подшипники и датчики по счёту № 2648", 31_500_000, None),
        (D(18), "427", "ИП Рахматов Б.", "309000166", "Аренда дополнительного склада за декабрь 2026, доп. соглашение № 3", None, 9_500_000),
        (D(19), "428", "ООО «Демо Телеком»", "309000165", "Интернет и телефония за декабрь 2026", None, 1_200_000),
        (D(20), "1109", "ООО «Халяль Фуд Сервис»", "309000106", "Оплата за клипсы по счёту № 2655", 9_800_000, None),
        (D(22), "429", "ЧП «Офис Маркет»", "309000123", "Канцтовары и вода для офиса", None, 2_400_000),
    ]


NOV_FILE = "Выписка Демо Банк, ноябрь 2026.xlsx"
DEC1_FILE = "Выписка Демо Банк, 01–14.12.2026.xlsx"
DEC2_FILE = "Выписка Демо Банк, 15–22.12.2026.xlsx"

# Статья для строк выписок, которые правила не разнесли (разносит финансист вручную), — по номеру документа.
MANUAL_ITEMS = {
    "1102": "От покупателей: запчасти и расходники", "415": "Логистика: доставка и таможня", "417": "Поставщикам: товары и запчасти",
    "1103": "От покупателей: запчасти и расходники", "1104": "От покупателей: сервис", "420": "Перемещение: между своими счетами",
    "1105": "От покупателей: запчасти и расходники", "1106": "От покупателей: запчасти и расходники", "1107": "От покупателей: запчасти и расходники",
    "424": "Логистика: доставка и таможня", "418": "Налоги: НДС",
}


# ---------------------------------------------------------------- «Финансы»: кредит, плановые платежи, наличные, бюджет

def find_loan():
    rows = S.call("GET", f"{PLAN}/loans", who="finance")["items"]
    return next((r for r in rows if r.get("contractNumber") == LOAN_CONTRACT), None)


def seed_finance():
    print("[финансы]")
    loan = find_loan()
    if not loan:
        lid = S.call("POST", f"{PLAN}/loans", {"kind": "BankCredit", "lender": "АКБ «Демо Банк»", "contractNumber": LOAN_CONTRACT, "currency": "UZS",
                                               "principal": 600_000_000, "ratePercent": 22, "startDate": "2026-09-15", "endDate": "2027-09-15",
                                               "notes": "Пополнение оборотных средств (демо)", "schedule": "annuity"}, who="finance")["id"]
        print("  + кредит АКБ «Демо Банк»")
        loan = {"id": lid}
    card = S.call("GET", f"{PLAN}/loans/{loan['id']}", who="finance")
    for p in card["payments"]:
        if p["dueDate"] <= "2026-12-15" and not p["paidOn"]:
            S.call("POST", f"{PLAN}/loan-payments/{p['id']}/paid", {"paid": True, "paidOn": p["dueDate"]}, who="finance")
    # Плановые платежи сериями (аренда и зарплата на полгода).
    have = S.call("GET", f"{PLAN}/payments?pageSize=200", who="finance")["items"]
    notes = {(r["category"], r["note"]) for r in have}
    for cat, amount, day, who_, doc, note in [
        ("Rent", 18_000_000, 5, "ООО «Демо Недвижимость»", "Договор № 12/2026", "Аренда офиса и склада"),
        ("Payroll", 145_000_000, 10, "Сотрудники (зарплатный проект)", None, "Зарплата за предыдущий месяц"),
    ]:
        if (cat, note) in notes:
            continue
        S.call("POST", f"{PLAN}/payments", {"date": f"2027-01-{day:02d}", "flow": "Out", "category": cat, "amount": amount, "currency": "UZS",
                                            "counterparty": who_, "documentNumber": doc, "note": note, "paidOn": None,
                                            "repeatUntil": f"2027-06-{day:02d}"}, who="finance")
        print(f"  + серия плановых платежей «{note}»")
    # Наличные расходы вне 1С.
    dirs = {d["name"]: d["id"] for d in S.call("GET", f"{PLAN}/options", who="finance")["directions"]}
    cash = S.call("GET", f"{PLAN}/cash?pageSize=200", who="finance")["items"]
    have_notes = {c["note"] for c in cash}
    for dt, amount, cat, dname, who_, note in [
        ("2026-11-20", 3_200_000, "Командировки", "Оборудование", "Тимур Рахимов", "Командировка в Фергану: гостиница и суточные"),
        ("2026-12-02", 850_000, "Транспорт и топливо", "Сервис", "Сардор Алиев", "Бензин — выезд к клиенту в Самарканд"),
        ("2026-12-05", 420_000, "Хозяйственные", None, "Жасур Хамидов", "Вода и канцтовары для офиса"),
        ("2026-12-11", 1_600_000, "Представительские", "Оборудование", "Дилноза Юсупова", "Обед с клиентом после переговоров"),
        ("2026-12-16", 2_300_000, "Таможня и логистика", "Запчасти", "Нигора Хасанова", "Грузчики и доставка запчастей со станции"),
        ("2026-12-19", 300_000, "Связь и интернет", None, "Жасур Хамидов", "Пополнение мобильных номеров офиса"),
    ]:
        if note in have_notes:
            continue
        S.call("POST", f"{PLAN}/cash", {"date": dt, "amount": amount, "category": cat, "directionId": dirs.get(dname) if dname else None,
                                        "paidBy": who_, "note": note}, who="finance")
        print(f"  + наличный расход «{note}»")
    # Бюджет 2027 года.
    budget = S.call("GET", f"{PLAN}/budget?year=2027", who="finance")
    if not budget["hasPlan"]:
        for code, monthly in [("revenue", 3_500_000_000), ("cost_of_sales", 2_450_000_000), ("selling", 95_000_000),
                              ("administrative", 215_000_000), ("cash_expenses", 9_000_000)]:
            S.call("PUT", f"{PLAN}/budget", {"year": 2027, "article": code, "months": [monthly] * 12}, who="finance")
        print("  + бюджет 2027: 5 статей")


# ---------------------------------------------------------------- «AI-финансист»: юрлица, справочники, операции, обязательства

def seed_cashflow():
    print("[ДДС]")
    ents = {e["name"]: e for e in S.call("GET", "/api/finance-agent/legal-entities", who="director")}
    for name, inn, order in [("ООО «Демо Техника»", "300000001", 1), ("ООО «Демо Сервис»", "309000161", 2)]:
        if name not in ents:
            S.call("POST", "/api/finance-agent/legal-entities", {"name": name, "inn": inn, "oneCOrganizationId": None, "active": True, "sortOrder": order},
                   who="director")
            print(f"  + юрлицо {name}")
    ents = {e["name"]: e for e in S.call("GET", "/api/finance-agent/legal-entities", who="director")}
    main, service = ents["ООО «Демо Техника»"]["id"], ents["ООО «Демо Сервис»"]["id"]
    for eid, key, level in [(main, "finance", "approve"), (service, "finance", "approve"), (main, "accountant", "submit")]:
        S.call("PUT", f"/api/finance-agent/legal-entities/{eid}/access", {"userId": U(key), "level": level}, who="director")

    opts = S.call("GET", f"{CF}/options", who="finance")
    if len(opts["items"]) < len(ITEMS):
        r = upload(f"{CF}/items/import", items_file(), "finance")
        print(f"  статьи из файла: создано {r['created']}, уже были {r['existing']}")
    else:
        items_file()
    items = {i["name"]: i["id"] for i in S.call("GET", f"{CF}/options", who="finance")["items"]}

    accounts = {a["name"]: a["id"] for a in S.call("GET", f"{CF}/accounts", who="finance")}
    for eid, name, kind, cur, bank, number, opening in [
        (main, BANK, "bank", "UZS", "АКБ «Демо Банк»", "20208000000000000001", 640_000_000),
        (main, BANK_EUR, "bank", "EUR", "АКБ «Демо Банк»", "20214978000000000001", 25_000),
        (main, CASH, "cash", "UZS", None, None, 8_500_000),
        (service, "Демо Банк UZS (сервис)", "bank", "UZS", "АКБ «Демо Банк»", "20208000000000000002", 95_000_000),
    ]:
        if name in accounts:
            continue
        S.call("POST", f"{CF}/accounts", {"legalEntityId": eid, "name": name, "kind": kind, "currency": cur, "bank": bank, "number": number,
                                          "openingBalance": opening, "openingDate": "2026-10-31", "active": True, "sortOrder": 0}, who="finance")
        print(f"  + счёт {name}")
    accounts = {a["name"]: a["id"] for a in S.call("GET", f"{CF}/accounts", who="finance")}

    rules = S.call("GET", f"{CF}/rules", who="finance")
    rules = rules.get("items", rules) if isinstance(rules, dict) else rules
    have_rules = {r.get("note") for r in rules}
    for item, inn, who_, words, note in [
        ("От покупателей: оборудование", "309000101", None, None, "Мясной двор платит только за оборудование"),
        ("Поставщикам: товары и запчасти", "309000153", None, None, "Клип Систем Трейд — поставщик клипс"),
        ("Аренда: офис и склад", "309000162", None, None, "Арендодатель офиса и склада"),
        ("Банк: комиссии", None, "АКБ «Демо Банк»", "комиссия", "Комиссии банка"),
        ("Кредиты: погашение и проценты", None, "АКБ «Демо Банк»", "кредита", "Платежи по кредиту"),
        ("Зарплата: сотрудники", None, "АКБ «Демо Банк»", "заработной платы", "Зарплатный проект"),
        ("Аренда: офис и склад", None, None, "аренда", "Любая аренда — предложением"),
        ("Налоги: НДС", None, "Бюджет (налоги)", "НДС", "НДС в бюджет"),
    ]:
        if note in have_rules:
            continue
        S.call("POST", f"{CF}/rules", {"itemId": items[item], "legalEntityId": main, "direction": None, "accountId": None, "counterpartyInn": inn,
                                       "counterparty": who_, "purposeWords": words, "projectId": None, "priority": 0, "enabled": True, "note": note},
               who="finance")
        print(f"  + правило «{note}»")

    # Выписки за ноябрь и 1–14 декабря: загружены и подтверждены сразу.
    imports = {i["fileName"] for i in S.call("GET", f"{CF}/imports", who="finance")}
    for name, title, rows in [(NOV_FILE, "Выписка по счёту за 01.11.2026 – 30.11.2026", november_rows()),
                              (DEC1_FILE, "Выписка по счёту за 01.12.2026 – 14.12.2026", december1_rows())]:
        f = statement_file(name, title, rows)
        if name in imports:
            continue
        r = upload(f"{CF}/imports", f, "finance", {"LegalEntityId": main, "CreateAccounts": "false", "IncludePossibleDuplicates": "false", "Confirm": "true"})
        print(f"  выписка «{name}»: добавлено {r['created']}, разнесено {r['classified']}")
    statement_file(DEC2_FILE, "Выписка по счёту за 15.12.2026 – 22.12.2026", december2_rows())

    def ops(**params):
        query = "&".join(f"{k}={q(str(v))}" for k, v in params.items())
        return S.call("GET", f"{CF}/operations?take=200&{query}", who="finance")["items"]

    # Строки выписок без статьи — разносит финансист (так набирается история контрагентов).
    for op in ops(legalEntityId=main, status="all"):
        item = MANUAL_ITEMS.get(op.get("documentNumber") or "")
        if item and not op["itemId"] and op["status"] != "rejected":
            S.call("POST", f"{CF}/operations/{op['id']}/classify", {"itemId": items[item], "projectId": None, "version": op["version"]}, who="finance")

    # Ручные операции: касса, валютный счёт, отклонённая и ждущая подтверждения.
    manual = [
        # номер, кто вносит, счёт, дата, направление, сумма, валюта, контрагент, ИНН, назначение, статья, итог
        ("ПКО-0012", "finance", CASH, "2026-12-01", "in", 10_000_000, "UZS", "ООО «Демо Техника»", None, "Получение наличных из банка",
         "Перемещение: между своими счетами", "confirmed"),
        ("РКО-0031", "finance", CASH, "2026-12-08", "out", 1_300_000, "UZS", "Мастер Климат", None, "Ремонт кондиционера в офисе",
         "Офис: хозяйственные расходы", "confirmed"),
        ("1107-Р", "accountant", BANK, "2026-12-09", "in", 24_000_000, "UZS", "ЧП «Колбасный цех Самарканд»", "309000102",
         "Оплата за клипсы (внесено вручную до выписки)", None, "rejected"),
        ("Т-1218", "accountant", BANK, "2026-12-18", "out", 1_200_000, "UZS", "ООО «Демо Телеком»", "309000165", "Интернет и телефония за декабрь 2026",
         "Связь: интернет и телефония", "pending"),
        ("EUR-0021", "finance", BANK_EUR, "2026-12-21", "in", 19_250, "EUR", "ООО «Мясной двор»", "309000101",
         "Предоплата 50% по договору Д-2026/118 за клипсатор КА-300", "От покупателей: оборудование", "confirmed"),
    ]
    for num, who_, acc, dt, direction, amount, cur, cp, inn, purpose, item, status in manual:
        if any(o["documentNumber"] == num for o in ops(legalEntityId=main, status="all")):
            continue
        oid = S.call("POST", f"{CF}/operations", {"legalEntityId": main, "accountId": accounts[acc], "date": dt, "direction": direction, "amount": amount,
                                                  "currency": cur, "amountUzs": None, "counterparty": cp, "counterpartyInn": inn, "projectId": None,
                                                  "purpose": purpose, "documentNumber": num, "bankReference": None,
                                                  "itemId": items[item] if item else None, "confirm": status == "confirmed"}, who=who_)["id"]
        if status == "rejected":
            card = S.call("GET", f"{CF}/operations/{oid}", who="finance")
            version = card.get("operation", card).get("version")
            S.call("POST", f"{CF}/operations/{oid}/status", {"status": "rejected", "version": version}, who="finance")
        print(f"  + операция {num} ({status})")

    # Обязательства (плановые платежи с юрлицом и статьёй ДДС).
    planned = S.call("GET", f"{PLAN}/payments?pageSize=200", who="finance")["items"]
    docs = {p["documentNumber"] for p in planned}
    obligations = [
        ("Out", "2026-12-15", 96_000_000, "UZS", "Поставщикам: товары и запчасти", "ООО «Клип Систем Трейд»", "309000153", "Счёт № 418",
         "Клипсы алюминиевые, партия на I квартал", "Supplier"),
        ("Out", "2026-12-25", 46_000_000, "UZS", "Налоги: НДС", "Бюджет (налоги)", None, "НДС-11/2026", "НДС за ноябрь 2026", "Tax"),
        ("In", "2026-12-28", 14_200_000, "UZS", "От покупателей: сервис", "ООО «Фуд Продакт Групп»", "309000103", "Акт № 81",
         "Сервис: замена уплотнителей шприца", "Customer"),
        ("Out", "2027-01-12", 23_000, "EUR", "Поставщикам: оборудование", "ТехноКлип (производитель, демо)", None, "Инвойс TK-2026-311",
         "Предоплата производителю за клипсатор КА-300 по сделке «Мясной двор»", "Supplier"),
    ]
    for flow, dt, amount, cur, item, cp, inn, doc, note, cat in obligations:
        if doc in docs:
            continue
        S.call("POST", f"{CF}/obligations", {"legalEntityId": main, "date": dt, "flow": flow, "amount": amount, "currency": cur, "itemId": items[item],
                                             "counterparty": cp, "counterpartyInn": inn, "documentNumber": doc, "note": note, "category": cat},
               who="finance")
        print(f"  + обязательство {doc}")
    # Серии аренды и зарплаты — тоже обязательства юрлица со статьёй.
    for p in S.call("GET", f"{PLAN}/payments?pageSize=200", who="finance")["items"]:
        item = {"Аренда офиса и склада": "Аренда: офис и склад", "Зарплата за предыдущий месяц": "Зарплата: сотрудники"}.get(p["note"] or "")
        if item:
            S.call("PUT", f"{CF}/obligations/{p['id']}/details", {"legalEntityId": main, "itemId": items[item],
                                                                   "counterpartyInn": "309000162" if "Аренда" in item else None}, who="finance")
    # Сверка: оплата 12.12 на 48 млн закрывает половину счёта № 418.
    planned = S.call("GET", f"{PLAN}/payments?pageSize=200", who="finance")["items"]
    o418 = next(p for p in planned if p["documentNumber"] == "Счёт № 418")
    if not o418["matchedAmount"]:
        pay = next(o for o in ops(legalEntityId=main, status="all") if o["documentNumber"] == "423")
        S.call("POST", f"{CF}/matches", {"plannedPaymentId": o418["id"], "operationId": pay["id"], "amount": None, "operationAmount": None}, who="finance")
        print("  сверка: счёт № 418 оплачен частично")


# ---------------------------------------------------------------- рассылка-черновик и ИИ-агент отдела

def seed_comms():
    print("[рассылки и агенты]")
    tg = S.call("GET", "/api/settings/telegram", who="admin")
    acc = next((a for a in tg["accounts"] if a["name"] == "Продажи — основной номер"), None)
    if not acc:
        acc = S.call("POST", "/api/settings/telegram/accounts", {"name": "Продажи — основной номер"}, who="admin")
        print("  + аккаунт Telegram «Продажи — основной номер» (не подключён)")
    camps = S.call("GET", "/api/telegram/campaigns", who="admin")
    if not any(c["name"] == "Поздравление клиентов с Новым годом" for c in camps):
        S.call("POST", "/api/telegram/campaigns", {
            "accountId": acc["id"], "name": "Поздравление клиентов с Новым годом", "description": None,
            "text": "Уважаемые партнёры! Команда «Демо Техника» поздравляет вас с наступающим 2027 годом. Спасибо за доверие и совместную работу. "
                    "В январе сервис работает по обычному графику: заявки на ремонт принимаем со 2 января.",
            "formatted": False, "scheduledAt": None, "delaySeconds": 10}, who="admin")
        print("  + рассылка-черновик")
    deps = {d["code"]: d for d in S.call("GET", "/api/agents/departments", who="admin")}
    if not deps["finance"]["agents"]:
        S.call("POST", "/api/agents", {"department": "finance", "kind": "assistant", "name": "Помощник отдела финансов"}, who="admin")
        print("  + ИИ-агент «Помощник отдела финансов» (выключен)")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--step", default="all", choices=["finance", "cashflow", "comms", "all"])
    a = ap.parse_args()
    if a.step in ("finance", "all"):
        seed_finance()
    if a.step in ("cashflow", "all"):
        seed_cashflow()
    if a.step in ("comms", "all"):
        seed_comms()


if __name__ == "__main__":
    main()
