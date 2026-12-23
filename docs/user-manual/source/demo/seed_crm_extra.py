#!/usr/bin/env python3
"""Демо-данные для глав «CRM: клиенты и сделки» и «CRM: КП, продажи и долги» — ТОЛЬКО локальная пустая демо-база.

    cd source/demo && python3 seed_crm_extra.py

Дополняет то, что сделал seed_demo.py (шаг crm): клиенты всех статусов, сделки «Отгрузка» и «Завершена», шаги, КП в разных
статусах (одно — с истёкшим сроком), отгрузки со склада за три месяца, оплаты (должник с просрочкой, клиент с авансом), запросы
на расходники, две поставки ВЭД с затратами и оплатами поставщику (одна — частично, остаток просрочен), выплата в «Плановых
платежах» без поставки, сделка по прямому договору с комиссией продавца, файлы договора и КП в сделке, партия сырья с фурами и
продажей, план KPI. Всё вымышлено. Повторный запуск ничего
не задваивает: каждая запись ищется по своему ключу (название, номер накладной, номер платёжки, номер договора…).
"""
from __future__ import annotations

import json
from datetime import date, timedelta
from urllib.parse import quote

import seed_demo as S
from seed_demo import d

OUT = S.init()
CID = json.loads((OUT / "clients.json").read_text())
DEALS = json.loads((OUT / "deals.json").read_text())
EQ = json.loads((OUT / "equipment.json").read_text())
ITEMS = json.loads((OUT / "items.json").read_text())

FORM = S.call("GET", "/api/crm/form", who="saleshead")
DIC: dict[str, dict[str, str]] = {}
for x in FORM["dictionary"]:
    DIC.setdefault(x["kind"], {})[x["name"]] = x["id"]
DIR = DIC["direction"]
MAN = DIC["manufacturer"]
USERS = {u["login"]: u["id"] for u in S.call("GET", "/api/users")["users"]}


def mgr(key: str) -> str:
    return USERS[f"demo.{key}"]


def items(r) -> list:
    return (r or {}).get("items", [])


# ---------------------------------------------------------------- клиенты: «Спящий», «Потерян», покупатель сырья
EXTRA_CLIENTS = [
    # ключ, название, юр. название, ИНН, статус, сегмент, регион, источник, менеджер, направления, отсрочка, контакт
    ("ptica", "Птица Трейд Андижан", "ООО «Птица Трейд Андижан»", "309000107", "Lead", "Дистрибьютор", "Андижанская обл.", "Повторное обращение",
     "saleshead", ["Курица"], 14, ("Шерзод Абдуллаев", "Директор", "+998 99 000-77-01")),
    ("baraka", "Мясная лавка «Барака»", "ЧП «Барака Савдо»", "309000108", "Sleeping", "Розница и HoReCa", "г. Ташкент", "Входящий звонок",
     "clips", ["Клипсы и петли"], 7, ("Гульнора Саидова", "Владелец", "+998 90 000-88-01")),
    ("jizzakh", "Джизак Гушт", "ООО «Джизак Гушт»", "309000109", "Lost", "Мясокомбинат", "Джизакская обл.", "Выставка",
     "equipment", ["Оборудование", "Запчасти"], 30, ("Рустам Эргашев", "Главный инженер", "+998 91 000-99-01")),
]


def seed_clients():
    have = {c["name"]: c["id"] for c in items(S.call("GET", "/api/crm/clients?pageSize=100&archived=false", who="saleshead"))}
    for key, name, legal, inn, status, seg, reg, src, m, dirs, pay, (cname, pos, phone) in EXTRA_CLIENTS:
        if name in have:
            CID[key] = have[name]
            continue
        CID[key] = S.call("POST", "/api/crm/clients", {
            "name": name, "legalName": legal, "inn": inn, "status": status, "segmentId": DIC["segment"][seg], "regionId": DIC["region"][reg],
            "sourceId": DIC["source"][src], "managerId": mgr(m), "phone": phone, "email": f"{key}@example.uz",
            "address": f"{reg}, ул. Демонстрационная, {len(name) + 3}", "website": None, "clipSupplier": None, "clipSizes": None,
            "notes": "Демо-клиент для руководства." if status != "Lost" else "Перешли на оборудование другого поставщика.",
            "directionIds": [DIR[x] for x in dirs], "paymentTermDays": pay,
        }, who="saleshead")["id"]
        S.call("POST", f"/api/crm/clients/{CID[key]}/contacts", {"name": cname, "position": pos, "phone": phone, "email": None, "notes": None,
                                                                "isPrimary": True}, who="saleshead")
        print(f"  + клиент {name}")


# ---------------------------------------------------------------- сделки: «Отгрузка» (для ВЭД) и «Завершена»
def deal_by_title(title: str):
    for r in items(S.call("GET", f"/api/crm/deals?q={quote(title)}&pageSize=100", who="saleshead")):
        if r["title"] == title:
            return r["id"]
    return None


def seed_deals():
    base = {"probability": None, "commissionPercent": None, "exchangeRate": None, "lossReasonId": None, "lossComment": None, "notes": None,
            "contractNumber": None, "prepaymentDate": None, "shipmentDate": None, "installationDate": None, "revenueMonth": None}
    plan = [
        ("dplus-filler", "Шприц вакуумный RVF-300 для колбасного цеха", "dplus", "Оборудование", "REX", 46000, "EUR", "equipment", "Shipment",
         {"contractDate": d(-60), "contractNumber": "Д-2026/097", "prepaymentDate": d(-50), "shipmentDate": d(-33), "expectedCloseDate": d(15),
          "commissionPercent": 5}),
        ("mdvor-repair", "Капремонт шприца RVF-500", "mdvor", "Сервис", "REX", 85_000_000, "UZS", "equipment", "Completed",
         {"contractDate": d(-120), "contractNumber": "Д-2026/061", "prepaymentDate": d(-115), "installationDate": d(-95), "expectedCloseDate": d(-95)}),
    ]
    for key, title, client, direction, manuf, amount, cur, m, stage, extra in plan:
        found = deal_by_title(title)
        if found:
            DEALS[key] = found
            continue
        body = {**base, "clientId": CID[client], "title": title, "directionId": DIR[direction], "manufacturerId": MAN[manuf], "stage": "Lead",
                "amount": amount, "currency": cur, "managerId": mgr(m), "expectedCloseDate": None}
        body.update(extra)
        DEALS[key] = S.call("POST", "/api/crm/deals", body, who="saleshead")["id"]
        S.call("POST", f"/api/crm/deals/{DEALS[key]}/stage", {"stage": stage}, who="saleshead")
        print(f"  + сделка {title}")
    # График оплат по сделке «Отгрузка»: предоплата оплачена, остаток — по сроку.
    card = S.call("GET", f"/api/crm/deals/{DEALS['dplus-filler']}", who="saleshead")
    if not card.get("payments"):
        S.call("POST", f"/api/crm/deals/{DEALS['dplus-filler']}/payments", {"dueDate": d(-52), "amount": 23000, "paidOn": d(-50), "paidAmount": 23000,
                                                                             "note": "Предоплата 50%"}, who="equipment")
        S.call("POST", f"/api/crm/deals/{DEALS['dplus-filler']}/payments", {"dueDate": d(12), "amount": 23000, "paidOn": None, "paidAmount": None,
                                                                             "note": "После поставки"}, who="equipment")


# ---------------------------------------------------------------- записи контактов: ещё два просроченных шага и шаг на сегодня
ACTIVITIES = [
    ("dplus", "dplus-parts", "Call", d(-8), "Уточнили, какие ножи нужны для куттера 40 л.", "Выставить повторное КП на ножи", d(-3), "parts"),
    ("hfs", None, "Message", d(-6), "Клиент просит петли 160 мм — сейчас их нет на складе.", "Сообщить срок поступления петель 160 мм", d(-1), "clips"),
    ("dplus", "dplus-filler", "Email", d(-3), "Перевозчик сообщил о задержке груза на границе.", "Уточнить новую дату прибытия", d(0), "equipment"),
    ("ptica", None, "Call", d(-2), "Напомнили об оплате за курицу по партии № 1.", "Получить оплату остатка за курицу", d(1), "saleshead"),
]


def seed_activities():
    have = {r["summary"] for r in items(S.call("GET", "/api/crm/activities?view=history&mine=false&pageSize=100", who="saleshead"))}
    for client, deal, kind, date_, summary, nxt, due, who in ACTIVITIES:
        if summary in have:
            continue
        S.call("POST", "/api/crm/activities", {"clientId": CID[client], "dealId": DEALS[deal] if deal else None, "kind": kind, "date": date_,
                                              "summary": summary, "nextStep": nxt, "nextStepDue": due}, who=who)
        print(f"  + контакт: {summary[:40]}")


# ---------------------------------------------------------------- КП
def stock(sku: str, qty, cost, margin=None):
    return {"itemId": ITEMS[sku], "source": "Stock", "article": sku, "name": None, "quantity": qty, "unit": "шт", "unitCost": cost,
            "costCurrency": "UZS", "marginPercent": margin, "priceOverride": None}


def order(article, name, qty, cost, cur="EUR", unit="шт"):
    return {"itemId": None, "source": "Order", "article": article, "name": name, "quantity": qty, "unit": unit, "unitCost": cost,
            "costCurrency": cur, "marginPercent": None, "priceOverride": None}


def service(name, qty, cost, unit="усл."):
    return {"itemId": None, "source": "Manual", "article": None, "name": name, "quantity": qty, "unit": unit, "unitCost": cost,
            "costCurrency": "UZS", "marginPercent": None, "priceOverride": None}


QUOTES = [
    # ключ, клиент, кто, дата, действует до, город, оборудование (единицы), текст оборудования, строки, логистика EUR, статусы, причина
    ("q-mdvor", "mdvor", "equipment", d(-20), d(-6), "г. Ташкент", [], "Клипсатор КА-300",
     [order("KA-300", "Клипсатор автоматический КА-300", 1, 26000), service("Пусконаладка и обучение персонала", 1, 3_500_000)], 1200,
     ["Sent", "Accepted"], None),
    ("q-fpg", "fpg", "equipment", d(-5), d(9), "Ташкентская обл.", [], "Линия наполнения и клипсования",
     [order("RVF-700", "Шприц вакуумный RVF-700", 1, 98000), order("KA-300", "Клипсатор автоматический КА-300", 1, 26000),
      service("Монтаж и пусконаладка линии", 1, 12_000_000, "компл.")], 4500, ["Sent"], None),
    ("q-dplus", "dplus", "parts", d(-25), d(-11), "Бухарская обл.", ["dplus-cut"], None,
     [stock("SP-KN-40", 2, 6_800_000), stock("SP-GS-12", 6, 95_000), service("Выезд инженера на замену ножей", 1, 600_000, "выезд")], 0,
     ["Sent"], None),
    ("q-amf", "amf", "saleshead", d(0), d(14), "Ферганская обл.", [], "Куттер 120 л",
     [order("UL-120", "Куттер вакуумный 120 л", 1, 56000), stock("SP-SN-05", 2, 780_000), service("Монтаж и пусконаладка", 1, 4_000_000, "компл.")],
     1800, [], None),
    ("q-ksam", "ksam", "clips", d(-15), d(-1), "Самаркандская обл.", ["ksam-clip"], None,
     [stock("CL-18-11", 6, 1_320_000), stock("LP-120", 4, 410_000)], 0, ["Sent", "Rejected"], "Клиент взял клипсы у другого поставщика"),
    # Ещё одно КП того же клиента — его можно привязать к сделке кнопкой «Привязать КП».
    ("q-mdvor-parts", "mdvor", "equipment", d(-1), d(13), "г. Ташкент", [], None, [stock("SP-KN-40", 1, 7_200_000)], 0, ["Sent"], None),
]


def seed_quotes():
    have = {(r["client"]["id"], r["date"]) for r in items(S.call("GET", "/api/crm/quotes?pageSize=50", who="saleshead"))}
    for key, client, who, date_, valid, city, units, eq_text, lines, overhead, statuses, reason in QUOTES:
        if (CID[client], date_) in have:
            continue
        q = S.call("POST", "/api/crm/quotes", {
            "clientId": CID[client], "equipmentId": None, "number": None, "date": date_, "validUntil": valid, "buyerName": None, "buyerCity": city,
            "equipmentText": eq_text, "vatPercent": 12, "marginPercent": 35, "dutyPercent": 10, "roundTo": 1000, "eurRate": 14500, "usdRate": 12800,
            "orderOverhead": overhead or None, "overheadCurrency": "EUR", "paymentTerms": "50% предоплата, 50% перед отгрузкой",
            "deliveryTime": "8–10 недель" if overhead else "3 рабочих дня со склада", "deliveryTerms": "DAP Ташкент" if overhead else "Склад покупателя",
            "notes": None, "lines": lines, "warranty": "12 месяцев с даты пусконаладки" if overhead else "6 месяцев",
            "remark": None, "equipmentIds": [EQ[u] for u in units],
        }, who=who)
        qid = q["id"] if isinstance(q, dict) else q
        for st in statuses:
            S.call("POST", f"/api/crm/quotes/{qid}/status", {"status": st, "reason": reason if st == "Rejected" else None}, who=who)
        print(f"  + КП {key} ({' → '.join(statuses) or 'черновик'})")


# ---------------------------------------------------------------- отгрузки со склада и оплаты
SALES = [
    # № накладной, клиент, дата, направление, срок оплаты (дней), строки: (артикул, кол-во, цена) — артикул без склада: (None, текст, кол-во, цена)
    ("РТ-004101", "ksam", d(-70), "Клипсы и петли", 14, [("CL-15-01", 3, 1_480_000), ("LP-120", 2, 540_000)]),
    ("РТ-004118", "mdvor", d(-62), "Клипсы и петли", 30, [("CL-15-01", 2, 1_480_000), ("LP-120", 1, 540_000)]),
    ("РТ-004156", "ksam", d(-48), "Клипсы и петли", 14, [("CL-15-01", 3, 1_480_000)]),
    ("РТ-004170", "dplus", d(-40), "Запчасти", 30, [("SP-KN-40", 1, 8_900_000), ("SP-GS-12", 4, 140_000)]),
    ("РТ-004192", "hfs", d(-30), "Клипсы и петли", 14, [("LP-120", 2, 540_000), ("CL-15-01", 1, 1_480_000)]),
    ("РТ-004215", "mdvor", d(-18), "Клипсы и петли", 30, [("CL-15-01", 2, 1_480_000), ("LP-120", 2, 540_000)]),
    ("РТ-004233", "fpg", d(-9), "Запчасти", 45, [("SP-SN-05", 1, 1_050_000), (None, "Доставка в Ташкентскую обл.", 1, 250_000)]),
    ("РТ-004248", "ksam", d(-4), "Клипсы и петли", 14, [("CL-15-01", 2, 1_480_000), ("LP-120", 1, 540_000)]),
]

RECEIPTS = [
    # № документа, клиент, дата, сумма, способ, направление, примечание
    ("п/п 1187", "ksam", d(-50), 3_000_000, "Bank", None, "Частичная оплата по РТ-004101"),
    ("п/п 1203", "mdvor", d(-35), 3_500_000, "Bank", None, None),
    ("п/п 1240", "hfs", d(-32), 4_000_000, "Bank", "Клипсы и петли", "Предоплата за петли и клипсы"),
    ("п/п 1291", "dplus", d(-12), 9_460_000, "Bank", "Запчасти", None),
    ("ПКО-0412", "mdvor", d(-5), 2_000_000, "Cash", None, "Оплата в кассу"),
]


def seed_sales():
    for num, client, date_, direction, term, lines in SALES:
        if items(S.call("GET", f"/api/crm/sales?q={quote(num)}", who="saleshead")):
            continue
        body_lines = []
        for ln in lines:
            if ln[0] is None:
                body_lines.append({"itemId": None, "article": ln[1], "quantity": ln[2], "unit": "усл.", "price": ln[3], "amount": None})
            else:
                body_lines.append({"itemId": ITEMS[ln[0]], "article": None, "quantity": ln[1], "unit": None, "price": ln[2], "amount": None})
        due = (date.fromisoformat(date_) + timedelta(days=term)).isoformat()
        S.call("POST", "/api/crm/sale-documents", {"clientId": CID[client], "date": date_, "dueDate": due, "directionId": DIR[direction],
                                                   "managerId": None, "documentNumber": num, "notes": None, "lines": body_lines}, who="saleshead")
        print(f"  + отгрузка {num}")
    for num, client, date_, amount, method, direction, notes in RECEIPTS:
        if items(S.call("GET", f"/api/crm/receipts?q={quote(num)}", who="saleshead")):
            continue
        S.call("POST", "/api/crm/receipts", {"clientId": CID[client], "directionId": DIR[direction] if direction else None, "date": date_,
                                             "amount": amount, "method": method, "documentNumber": num, "notes": notes}, who="saleshead")
        print(f"  + оплата {num}")


# ---------------------------------------------------------------- запросы на расходники
REQUESTS = [
    ("ksam", d(-10), "Tipper Tie", "Клипсы", "Клипсы 18-11, 20 упаковок по 8 000 шт", 20, 1_650_000, "UZS", d(-2), "Quoted", "clips",
     "Ждут цену с доставкой до Самарканда"),
    ("hfs", d(-3), None, "Петли", "Петля подвесная 160 мм, 6 бобин", 6, None, None, d(12), "New", "clips", None),
    ("mdvor", d(-15), None, "Оболочка", "Оболочка полиамидная 60 мм, 5 000 м", 5000, 1.05, "USD", d(20), "Ordered", "equipment",
     "Заказано у поставщика, поставка двумя партиями"),
    ("dplus", d(-30), None, "Запчасти", "Уплотнитель шприца d=12 мм, 4 шт", 4, 140_000, "UZS", d(-25), "Done", "parts", "Отгружено РТ-004170"),
]


def seed_requests():
    have = {r["text"] for r in items(S.call("GET", "/api/crm/requests?status=all&pageSize=100", who="saleshead"))}
    for client, date_, manuf, product, text, qty, price, cur, need, status, m, comment in REQUESTS:
        if text in have:
            continue
        S.call("POST", "/api/crm/requests", {"clientId": CID[client], "date": date_, "manufacturerId": MAN[manuf] if manuf else None,
                                             "product": product, "text": text, "quantity": qty, "price": price, "currency": cur, "neededBy": need,
                                             "status": status, "managerId": mgr(m), "comment": comment}, who="saleshead")
        print(f"  + запрос: {text}")


# ---------------------------------------------------------------- ВЭД: две поставки с затратами
SHIPMENTS = [
    ("dplus-filler", "Шприц вакуумный RVF-300, 1 шт", "INV-RX-26-0418", 31500, "EUR", "FCA", "ООО «Демо Логистик»", "CMR 0045871", None,
     d(-55), d(-35), d(-33), d(-3), None, None, d(5), None,
     [("Freight", 2800, "EUR", d(-33), "Авто: завод — Ташкент"), ("Insurance", 310, "EUR", d(-33), "Страховка груза")]),
    ("mdvor-clip", "Клипсатор КА-300, 1 шт", "TK-PF-1187", 26000, "EUR", "CPT", "ООО «Демо Логистик»", None, None,
     d(-5), d(15), None, d(35), None, None, d(45), None,
     [("Certification", 4_800_000, "UZS", d(-2), "Сертификат соответствия")]),
]


def seed_shipments():
    have = {r["invoiceNumber"]: r["id"] for r in items(S.call("GET", "/api/crm/shipments?stage=all&pageSize=50", who="saleshead"))}
    for (deal, title, inv, amount, cur, inco, carrier, track, gtd, ordered, ship_p, shipped, arr_p, arrived, cleared, deliv_p, delivered,
         costs) in SHIPMENTS:
        if inv in have:
            continue
        sid = S.call("POST", "/api/crm/shipments", {
            "dealId": DEALS[deal], "title": title, "invoiceNumber": inv, "invoiceAmount": amount, "invoiceCurrency": cur, "incoterms": inco,
            "carrier": carrier, "trackingNumber": track, "customsDeclaration": gtd, "orderedOn": ordered, "shipPlanned": ship_p, "shippedOn": shipped,
            "arrivalPlanned": arr_p, "arrivedOn": arrived, "clearedOn": cleared, "deliveryPlanned": deliv_p, "deliveredOn": delivered,
            "cancelled": False, "notes": None}, who="equipment")["id"]
        for kind, camount, ccur, cdate, note in costs:
            S.call("POST", f"/api/crm/shipments/{sid}/costs", {"kind": kind, "amount": camount, "currency": ccur, "date": cdate, "note": note},
                   who="equipment")
        print(f"  + поставка ВЭД {title}")


# ---------------------------------------------------------------- партия сырья: две фуры (одна в пути) и продажа
def seed_lot():
    lots = items(S.call("GET", "/api/crm/lots?status=all&pageSize=50", who="saleshead"))
    lot = next((x for x in lots if x.get("contractNumber") == "К-2026/31"), None)
    if lot:
        return
    lid = S.call("POST", "/api/crm/lots", {
        "product": "Курица: тушка замороженная", "supplier": "ТОО «Демо Агро Экспорт»", "country": "Казахстан", "contractNumber": "К-2026/31",
        "directionId": DIR["Курица"], "managerId": mgr("saleshead"), "currency": "USD", "pricePerKg": 2.1, "exchangeRate": None,
        "contractKg": 40000, "orderedOn": d(-40), "closed": False, "notes": "Две фуры по 20 т"}, who="saleshead")["id"]
    S.call("POST", f"/api/crm/lots/{lid}/trucks", {"plate": "01 777 DMA", "kg": 20000, "departedOn": d(-32), "arrivedOn": d(-27), "freight": 16_000_000,
                                                   "customs": 9_500_000, "otherCosts": 1_200_000, "note": None}, who="saleshead")
    S.call("POST", f"/api/crm/lots/{lid}/trucks", {"plate": "10 555 DMB", "kg": 19800, "departedOn": d(-3), "arrivedOn": None, "freight": 16_000_000,
                                                   "customs": None, "otherCosts": None, "note": "В пути"}, who="saleshead")
    S.call("POST", f"/api/crm/lots/{lid}/sales", {"clientId": CID["ptica"], "date": d(-20), "kg": 6000, "pricePerKg": 31_500, "dueDate": d(-6),
                                                  "documentNumber": "РТ-004201", "notes": None}, who="saleshead")
    S.call("POST", "/api/crm/receipts", {"clientId": CID["ptica"], "directionId": DIR["Курица"], "date": d(-8), "amount": 150_000_000, "method": "Bank",
                                         "documentNumber": "п/п 0377", "notes": "Частичная оплата за курицу"}, who="saleshead")
    print("  + партия № 1: 2 фуры, продажа 6 000 кг")


# ---------------------------------------------------------------- план KPI на текущий месяц
def seed_kpi():
    month = S.TODAY.replace(day=1).isoformat()
    S.call("PUT", "/api/crm/kpi/targets", {"userId": mgr("equipment"), "month": month, "wonUzs": 550_000_000, "salesUzs": 15_000_000,
                                           "receiptsUzs": 10_000_000, "activities": 20}, who="saleshead")
    S.call("PUT", "/api/crm/kpi/targets", {"userId": mgr("clips"), "month": month, "wonUzs": None, "salesUzs": 20_000_000,
                                           "receiptsUzs": 15_000_000, "activities": 25}, who="saleshead")
    print("  план KPI: Тимур Рахимов, Шахзод Умаров")


# ---------------------------------------------------------------- оборудование: гарантия кончается в ближайшие 60 дней
def seed_equipment():
    rows = S.call("GET", f"/api/crm/equipment?q={quote('TT-1815')}", who="saleshead")
    rows = rows.get("items", rows) if isinstance(rows, dict) else rows
    if any(r.get("serialNumber") == "TT-1815-0042" for r in rows or []):
        return
    S.call("POST", "/api/crm/equipment", {"clientId": CID["fpg"], "manufacturerId": MAN["Tipper Tie"], "model": "Клипсатор двойной TT-1815 (демо)",
                                          "serialNumber": "TT-1815-0042", "year": 2025, "installedOn": d(-330), "warrantyUntil": d(35),
                                          "lastServiceOn": d(-60), "dealId": None, "inUse": True, "notes": None}, who="saleshead")
    print("  + оборудование: гарантия кончается через 35 дней")


# ---------------------------------------------------------------- файл для «Загрузить из таблицы → Проверка файла» (вымышленный)
def write_import_file():
    from openpyxl import Workbook

    wb = Workbook()
    ws = wb.active
    ws.title = "Клиенты"
    ws.append(["№", "Клиент", "ИНН", "Статус", "Направления", "Сегмент", "Регион", "Менеджер", "Телефон", "Контактное лицо", "Должность", "Примечание"])
    ws.append([1, "Мясной двор", "309000101", "Действующий", "Оборудование", "Мясокомбинат", "г. Ташкент", "Тимур Рахимов", "+998 90 000-11-01",
               "Анвар Саидов", "Главный технолог", "Сайт: myasnoy-dvor.example.uz"])
    ws.append([2, "Самарканд Колбаса Сервис", "309000121", "Потенциальный", "Клипсы и петли", "Колбасный цех", "Самаркандская обл.", "Шахзод Умаров",
               "+998 91 000-21-21", "Акмаль Норматов", "Технолог", None])
    ws.append([3, "Ташкент Деликатес", "309000122", "Потенциальный", "Запчасти", "Мясокомбинат", "г. Ташкент", "Олег Ким", "+998 90 000-21-22",
               "Лола Ахмедова", "Закупщик", None])
    ws.append([4, "Нукус Мит", "12345", "Потенциальный", "Оборудование", "Мясокомбинат", "Республика Каракалпакстан", "Тимур Рахимов",
               "+998 61 000-21-23", None, None, "ИНН с ошибкой — для примера"])
    ws.append([5, "Хорезм Гушт Савдо", "309000124", "Потенциальный", "Клипсы и петли", "Кулинария", "Хорезмская обл.", "Сергей Петров",
               "+998 62 000-21-24", "Бахром Атаев", "Директор", None])
    for col, width in zip("ABCDEFGHIJKL", (5, 28, 12, 15, 18, 16, 26, 18, 18, 18, 18, 30)):
        ws.column_dimensions[col].width = width
    path = OUT / "crm-import-demo.xlsx"
    wb.save(path)
    print(f"  файл {path.name}")


# ---------------------------------------------------------------- прямой договор: комиссия продавца платит завод
def seed_direct_deal():
    title = "Термоформер ТФ-420 (прямой договор с заводом)"
    found = deal_by_title(title)
    if found:
        DEALS["fpg-direct"] = found
        return
    DEALS["fpg-direct"] = S.call("POST", "/api/crm/deals", {
        "clientId": CID["fpg"], "title": title, "directionId": DIR["Оборудование"], "manufacturerId": MAN["REX"], "stage": "Lead",
        "probability": None, "amount": 48936, "currency": "EUR", "scheme": "Direct", "commissionPercent": 7.5, "exchangeRate": None,
        "managerId": mgr("equipment"), "expectedCloseDate": d(30), "lossReasonId": None, "lossComment": None, "notes": None,
        "contractDate": d(-7), "contractNumber": "П-2026/014", "prepaymentDate": None, "shipmentDate": None, "installationDate": None,
        "revenueMonth": None}, who="saleshead")["id"]
    S.call("POST", f"/api/crm/deals/{DEALS['fpg-direct']}/stage", {"stage": "Contract"}, who="saleshead")
    print(f"  + сделка {title}")


# ---------------------------------------------------------------- файлы договора у сделки «Второй клипсатор КА-300»
def demo_pdf(text: str) -> bytes:
    """Одностраничный PDF с одной строкой латиницей — только чтобы файл был настоящим PDF (сервер проверяет подпись файла)."""
    stream = f"BT /F1 14 Tf 72 760 Td ({text}) Tj ET".encode()
    objs = [b"<< /Type /Catalog /Pages 2 0 R >>", b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            b"<< /Length " + str(len(stream)).encode() + b" >>\nstream\n" + stream + b"\nendstream",
            b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    out, offsets = b"%PDF-1.4\n", []
    for i, body in enumerate(objs, 1):
        offsets.append(len(out))
        out += f"{i} 0 obj\n".encode() + body + b"\nendobj\n"
    xref = len(out)
    out += f"xref\n0 {len(objs) + 1}\n0000000000 65535 f \n".encode() + b"".join(f"{o:010d} 00000 n \n".encode() for o in offsets)
    return out + f"trailer\n<< /Size {len(objs) + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n".encode()


def upload_bytes(path: str, name: str, data: bytes, mime: str, who: str):
    import urllib.request
    import uuid
    boundary = "----onebase" + uuid.uuid4().hex
    body = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {mime}\r\n\r\n").encode()
    body += data + f"\r\n--{boundary}--\r\n".encode()
    req = urllib.request.Request(S.API + path, data=body, method="POST",
                                 headers={"Content-Type": f"multipart/form-data; boundary={boundary}", "Authorization": f"Bearer {S.TOKENS[who]}"})
    with urllib.request.urlopen(req) as r:
        return json.loads(r.read())


DEAL_FILES = [("Договор Д-2026-112 (подписан).pdf", "Demo contract D-2026-112"), ("Спецификация 1 к договору.pdf", "Demo specification 1")]


def seed_deal_files():
    deal = DEALS.get("mdvor-clip") or deal_by_title("Второй клипсатор КА-300")
    have = {f["fileName"] for f in S.call("GET", f"/api/crm/deals/{deal}/files", who="equipment")}
    for name, text in DEAL_FILES:
        if name in have:
            continue
        upload_bytes(f"/api/crm/deals/{deal}/files", name, demo_pdf(text), "application/pdf", "equipment")
        print(f"  + файл договора {name}")


# ---------------------------------------------------------------- КП «Клипсатор КА-300» — в сделке «Второй клипсатор КА-300»
def seed_deal_quotes():
    deal = DEALS.get("mdvor-clip") or deal_by_title("Второй клипсатор КА-300")
    linked = S.call("GET", f"/api/crm/deals/{deal}/quotes", who="equipment")
    if linked.get("quotes") or linked.get("items"):
        return
    for r in items(S.call("GET", "/api/crm/quotes?pageSize=50", who="saleshead")):
        if r["client"]["id"] == CID["mdvor"] and r["date"] == d(-20):
            S.call("PUT", f"/api/crm/quotes/{r['id']}/deal", {"dealId": deal}, who="equipment")
            print("  + КП привязано к сделке «Второй клипсатор КА-300»")
            return


# ---------------------------------------------------------------- оплаты поставщику по поставкам ВЭД (строки «Плановых платежей»)
SUPPLIER_PAYMENTS = [
    # № инвойса поставки, срок, сумма EUR, примечание, оплачено (дата, сумма, курс) или None
    ("INV-RX-26-0418", d(-56), 9450, "Аванс 30% при заказе", (d(-54), 9450, 14_380)),
    ("INV-RX-26-0418", d(-34), 18900, "60% перед отгрузкой с завода", (d(-34), 12000, 14_420)),  # частично: остаток 6 900 — просрочен
    ("INV-RX-26-0418", d(20), 3150, "10% после пусконаладки", None),
    ("TK-PF-1187", d(-4), 7800, "Аванс 30% при заказе", (d(-4), 7800, 14_450)),
    ("TK-PF-1187", d(12), 18200, "70% перед отгрузкой с завода", None),
]


def seed_supplier_payments():
    ships = {r["invoiceNumber"]: r["id"] for r in items(S.call("GET", "/api/crm/shipments?stage=all&pageSize=50", who="saleshead"))}
    done = {inv: S.call("GET", f"/api/crm/shipments/{sid}/payments", who="saleshead")["items"] for inv, sid in ships.items()}
    for inv, due, amount, note, paid in SUPPLIER_PAYMENTS:
        if any(p.get("note") == note for p in done.get(inv, [])):
            continue
        pid = S.call("POST", f"/api/crm/shipments/{ships[inv]}/payments", {
            "date": due, "amount": amount, "currency": "EUR", "counterparty": None, "documentNumber": None, "note": note, "rate": None},
            who="equipment")["id"]
        if paid:
            S.call("POST", f"/api/crm/shipment-payments/{pid}/pay", {"paidOn": paid[0], "amount": paid[1], "rate": paid[2]}, who="saleshead")
        print(f"  + оплата поставщику {inv}: {note}")
    # Выплата из «Плановых платежей» без поставки — её привязывают кнопкой «Из календаря».
    plan = items(S.call("GET", "/api/finance/plan/payments?flow=Out&pageSize=100", who="finance"))
    if not any(p.get("documentNumber") == "PF-RX-0419" for p in plan):
        S.call("POST", "/api/finance/plan/payments", {
            "date": d(6), "flow": "Out", "category": "Supplier", "amount": 640, "currency": "EUR", "counterparty": "REX",
            "documentNumber": "PF-RX-0419", "note": "Комплект ножей к шприцу", "paidOn": None, "repeatUntil": None}, who="finance")
        print("  + плановая выплата PF-RX-0419 без поставки")


if __name__ == "__main__":
    for name, fn in [("клиенты", seed_clients), ("сделки", seed_deals), ("контакты", seed_activities), ("КП", seed_quotes),
                     ("продажи", seed_sales), ("запросы", seed_requests), ("ВЭД", seed_shipments), ("партии", seed_lot), ("KPI", seed_kpi),
                     ("оборудование", seed_equipment), ("прямой договор", seed_direct_deal), ("файлы договора", seed_deal_files),
                     ("КП в сделке", seed_deal_quotes), ("оплаты поставщику", seed_supplier_payments), ("файл загрузки", write_import_file)]:
        print(f"[{name}]")
        fn()
    # Свои id — в отдельный файл (clients.json и deals.json общего шага не трогаем).
    (OUT / "crm_extra.json").write_text(json.dumps({"clients": CID, "deals": DEALS}, ensure_ascii=False, indent=1))
