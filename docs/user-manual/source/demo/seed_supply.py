#!/usr/bin/env python3
"""Демо-данные глав «Снабжение и склад» (5.6) и «Товары» (5.7) — ТОЛЬКО для локальной демо-базы.

    cd source/demo && python3 seed_supply.py [supply|goods-file|goods|all]

supply      — поставщики, заявки (согласованы), «Куплено», тендеры, поставки, операции склада.
goods-file  — только вымышленный файл остатков для «Товары → Загрузить остатки» (DIR/goods-stock.xlsx).
goods       — загрузка этого файла, продажи из файла (DIR/goods-sales.xlsx), настройки товаров (с коробкой и страховым запасом),
              заказ поставщику, пересчёты.
all         — всё по порядку (по умолчанию — supply).

Повторный запуск ничего не задваивает: у всех операций постоянный ClientKey, поставщики и тендеры ищутся по названию.
Все компании, люди, номера, телефоны и суммы — вымышленные.
"""
from __future__ import annotations

import json
import sys
import uuid
from datetime import date, timedelta
from pathlib import Path

import seed_demo as S

NS = uuid.UUID("5a1e0000-0000-4000-8000-00000000c0de")


def key(name: str) -> str:
    """Постоянный ключ повтора формы: тот же запуск — та же операция."""
    return str(uuid.uuid5(NS, name))


def d(days: int) -> str:
    return (date.today() + timedelta(days=days)).isoformat()


# ---------------------------------------------------------------- поставщики
SUPPLIERS = [
    # название, юрлицо, ИНН, контакт, телефон, email, что поставляет, категории, срок, условия оплаты, адрес
    ("Клипс Трейд", "ООО «Клипс Трейд»", "309000121", "Джамшид Эргашев", "+998 90 000-71-01", "sales@clipstrade.example.uz",
     "Клипсы алюминиевые\nПетли подвесные", ["components"], 21, "50% предоплата, 50% по факту поставки", "г. Ташкент, Чиланзарский р-н, ул. Складская, 4"),
    ("Подшипник Сервис", "ООО «Подшипник Сервис»", "309000122", "Виктор Ли", "+998 91 000-72-02", "info@bearing.example.uz",
     "Подшипники\nУплотнители и манжеты", ["spare_parts"], 7, "Оплата по факту поставки", "г. Ташкент, Яшнабадский р-н, ул. Промышленная, 12"),
    ("Офис Маркет", "ЧП «Офис Маркет»", "309000123", "Гульнора Азимова", "+998 93 000-73-03", "order@officemarket.example.uz",
     "Бумага, папки, канцелярия\nПерчатки и хозтовары", ["stationery", "household"], 2, "100% предоплата", "г. Ташкент, Мирабадский р-н, ул. Торговая, 7"),
    ("Индустриал Партс", "ООО «Индустриал Партс Азия»", "309000124", "Сергей Пак", "+998 94 000-74-04", "parts@industrial.example.uz",
     "Ножи и поршни для куттеров\nИнструмент", ["spare_parts", "tools"], 30, "30% предоплата, 70% перед отгрузкой", "Ташкентская обл., г. Чирчик, ул. Заводская, 3"),
]


def seed_suppliers(cats: dict) -> dict:
    have = {s["name"]: s["id"] for s in S.call("GET", "/api/procurement/suppliers?pageSize=100", who="supply")["items"]}
    ids = {}
    for name, legal, inn, person, phone, email, products, cat_codes, lead, terms, addr in SUPPLIERS:
        if name in have:
            ids[name] = have[name]
            continue
        ids[name] = S.call("POST", "/api/procurement/suppliers", {
            "name": name, "legalName": legal, "inn": inn, "contactPerson": person, "phone": phone, "email": email, "address": addr,
            "bankName": "АКБ «Демо Банк»", "bankMfo": "00000", "bankAccount": "2020800000000000" + inn[-4:], "paymentTerms": terms,
            "leadTimeDays": lead, "notes": None, "categoryIds": [cats[c] for c in cat_codes], "isActive": True, "products": products,
        }, who="supply")["id"]
        print(f"  + поставщик {name}")
    return ids


# ---------------------------------------------------------------- заявки (прежний маршрут, без типа)
def req_by_title(title: str):
    r = S.call("GET", "/api/procurement/requests?scope=all&pageSize=100&q=" + urlq(title), who="supply")
    for x in r["items"]:
        if x["title"] == title:
            return S.call("GET", f"/api/procurement/requests/{x['id']}", who="supply")
    return None


def urlq(s: str) -> str:
    from urllib.parse import quote
    return quote(s)


NAMES = {f"{first} {last}": k for k, _, first, last, _ in S.STAFF}


def approve_all(rid: str):
    """Проводит заявку по маршруту: согласует тот, кто стоит на текущем шаге (руководитель отдела, финансист, директор)."""
    for _ in range(6):
        r = S.call("GET", f"/api/procurement/requests/{rid}", who="supply")
        if r["status"] not in ("HeadApproval", "FinanceApproval", "DirectorApproval", "Submitted", "AnalystApproval", "SupplyApproval"):
            return r["status"]
        cur = next((x for x in r.get("route") or [] if x["state"] == "current"), None)
        who = next((NAMES[n] for n in (cur or {}).get("who", []) if n in NAMES), None)
        if who is None:
            raise RuntimeError(f"заявка {rid} ({r['status']}): не найден согласующий {cur}")
        S.call("POST", f"/api/procurement/requests/{rid}/approve", {"comment": "Согласовано"}, who=who)
    return S.call("GET", f"/api/procurement/requests/{rid}", who="supply")["status"]


def seed_requests(items: dict, cats: dict, deps: dict) -> dict:
    reqs = {}
    specs = [
        # ключ, автор, отдел, название, приоритет, к дате, причина, позиции
        ("rq-bearings", "engineer", "service", "Подшипники для планового ТО клиентов", "High", d(5),
         "Плановое ТО клипсаторов у двух клиентов в январе: на складе подшипников меньше минимума.",
         [{"itemId": items["SP-BR-62"], "quantity": 10, "estimatedPrice": 120000, "fromStock": 0,
           "purchaseReason": "Остаток 3 шт — неснижаемый запас для срочных ремонтов, его не трогаем."}]),
        ("rq-office", "employee", "marketing", "Канцелярия для отдела маркетинга", "Normal", d(10),
         "Подготовка раздаточных материалов к выставке.",
         [{"itemId": items["ST-A4"], "quantity": 10, "estimatedPrice": 52000, "fromStock": 10},
          {"name": "Папка-регистратор А4, 75 мм", "categoryId": cats["stationery"], "unitCode": "шт", "quantity": 12, "estimatedPrice": 28000},
          {"name": "Маркеры для флипчарта, набор 4 цвета", "categoryId": cats["stationery"], "unitCode": "шт", "quantity": 5, "estimatedPrice": 45000}]),
        ("rq-clips", "clips", "sales", "Клипсы 18-11 — пополнение склада", "Normal", d(3),
         "Остаток клипс 18-11 ниже минимума, в январе — отгрузки по годовым договорам.",
         [{"itemId": items["CL-18-11"], "quantity": 20, "estimatedPrice": 1320000, "fromStock": 0,
           "purchaseReason": "8 упаковок на складе уже обещаны клиентам."}]),
        ("rq-gloves", "servicehead", "service", "Перчатки для выездного сервиса", "Normal", None,
         "Выезды на ТО в январе.",
         [{"itemId": items["HH-GL-01"], "quantity": 4, "estimatedPrice": 85000, "fromStock": 4}]),
    ]
    for k, who, dep, title, prio, due, reason, lines in specs:
        body = {"title": title, "departmentId": deps[dep], "priority": prio, "desiredDate": due, "reason": reason, "comment": None,
                "items": [{"id": None, "name": ln.get("name"), "categoryId": ln.get("categoryId"), "unitCode": ln.get("unitCode"),
                           "quantity": ln["quantity"], "estimatedPrice": ln["estimatedPrice"], "comment": None, "itemId": ln.get("itemId"),
                           "fromStock": ln.get("fromStock", 0), "purchaseReason": ln.get("purchaseReason")} for ln in lines],
                "submit": True, "clientKey": key(k)}
        rid = S.call("POST", "/api/procurement/requests", body, who=who)["id"]
        st = approve_all(rid)
        reqs[k] = rid
        print(f"  заявка «{title}»: {st}")
    return reqs


# ---------------------------------------------------------------- «Куплено»
def buy(rid: str, k: str, supplier_id: str, ref: str, comment: str | None, delivery: str | None = None, only_sku: str | None = None):
    tb = S.call("GET", "/api/procurement/to-buy", who="supply")
    row = next((r for r in tb["requests"] if r["requestId"] == rid), None)
    if row is None:
        return None  # уже куплено
    lines = [{"requestItemId": ln["requestItemId"], "quantity": ln["left"], "price": ln["price"]} for ln in row["lines"]]
    return S.call("POST", f"/api/procurement/requests/{rid}/purchase", {
        "lines": lines, "supplierId": supplier_id, "supplierName": None, "reference": ref, "comment": comment, "clientKey": key(k),
        "deliveryDate": delivery, "warehouseId": None}, who="supply")


# ---------------------------------------------------------------- тендеры
def seed_tenders(items: dict, cats: dict, sup: dict) -> dict:
    have = {t["title"]: t["id"] for t in S.call("GET", "/api/procurement/tenders?pageSize=100", who="supply")["items"]}
    specs = [
        ("tn-loops", "Петли подвесные 120 мм на I квартал", "Т-2026/14", d(-14), "Клипс Трейд", "components", "Д-КТ/2026-31", 3, d(-1),
         [("LP-120", 20, 400000)]),
        ("tn-knives", "Ножи и поршни для куттеров", "Т-2026/15", d(-25), "Индустриал Партс", "spare_parts", "Д-ИП/2026-08", 4, d(-3),
         [("SP-KN-40", 3, 6500000), ("SP-PS-01", 2, 3300000)]),
    ]
    names = {sku: name for sku, name, *_ in S.ITEMS}
    ids = {}
    for k, title, no, tdate, winner, cat, contract, participants, delivery, lines in specs:
        if title in have:
            ids[k] = have[title]
            continue
        ids[k] = S.call("POST", "/api/procurement/tenders", {
            "title": title, "tenderNo": no, "tenderDate": tdate, "supplierId": sup[winner], "supplierName": None, "categoryId": cats[cat],
            "contractNo": contract, "participants": participants, "deliveryDate": delivery, "comment": None,
            "items": [{"name": names[sku], "unitCode": "шт", "quantity": q, "price": p, "itemId": items[sku]} for sku, q, p in lines],
            "clientKey": key(k), "requestId": None, "warehouseId": None}, who="supply")["id"]
        print(f"  + тендер «{title}»")
    return ids


# ---------------------------------------------------------------- поставки
def arrival(k: str, tender_id: str | None = None, order_id: str | None = None, vehicle="", driver="", ref=None, comment=None):
    exp = S.call("GET", "/api/procurement/arrivals/expected", who="storekeeper")
    rows = exp if isinstance(exp, list) else exp.get("items", [])
    row = next((r for r in rows if r["sourceId"] == (tender_id or order_id)), None)
    if row is None:
        return None
    lines = [{"lineId": ln["lineId"], "declared": ln["left"]} for ln in row["items"] if ln["left"] > 0]
    if not lines:
        return None
    return S.call("POST", "/api/procurement/arrivals", {
        "tenderId": tender_id, "orderId": order_id, "lines": lines, "warehouseId": None, "vehicleNo": vehicle, "driverName": driver,
        "reference": ref, "comment": comment, "clientKey": key(k)}, who="storekeeper")


def seed_supply():
    S.init()
    out = S.DEMO_DIR
    cats = {c["code"]: c["id"] for c in S.call("GET", "/api/procurement/categories")}
    items = json.loads((out / "items.json").read_text())
    deps = {x["code"]: x["id"] for x in S.call("GET", "/api/procurement/warehouses", who="admin")["departments"]}
    print("[поставщики]")
    sup = seed_suppliers(cats)
    print("[заявки]")
    reqs = seed_requests(items, cats, deps)
    print("[куплено]")
    r = buy(reqs["rq-bearings"], "buy-bearings", sup["Подшипник Сервис"], "Чек № 004512", "Купили в магазине поставщика, забрали сами.")
    print("  подшипники:", r)
    r = buy(reqs["rq-clips"], "buy-clips", sup["Клипс Трейд"], "Счёт № КТ-2412", "Поставщик привезёт сам.", delivery=d(0))
    print("  клипсы (доставка):", r)
    print("[тендеры]")
    tn = seed_tenders(items, cats, sup)
    print("[поставки]")
    a = arrival("ar-loops", tender_id=tn["tn-loops"], vehicle="01 A 000 BA", driver="Ильхом Расулов", ref="ТТН-5512")
    print("  петли — машина приехала:", a)
    for row in S.call("GET", f"/api/procurement/arrivals?status=all&source={tn['tn-loops']}", who="storekeeper")["items"]:
        det = S.call("GET", f"/api/procurement/arrivals/{row['id']}", who="storekeeper")
        if det["can"].get("accept"):
            r = S.call("POST", f"/api/procurement/arrivals/{row['id']}/accept", {
                "lines": [{"lineId": ln["id"], "quantity": ln["declared"], "weight": None, "comment": None} for ln in det["lines"]],
                "comment": "Принято без замечаний", "version": det["version"]}, who="storekeeper")
            print("  петли — принято на склад:", r)
    a = arrival("ar-knives", tender_id=tn["tn-knives"], vehicle="10 B 000 CD", driver="Отабек Насыров", ref="ТТН-0389",
                comment="Ножи в заводской упаковке, поршни — в ящике.")
    print("  ножи — машина приехала:", a)
    print("[склад]")
    ops = [
        ("receipt", "op-receipt-paper", {"lines": [{"itemId": items["ST-A4"], "quantity": 20, "unitCost": 52000}], "comment": "Канцтовары на I квартал",
                                         "reference": "НАК-0457", "supplierId": sup["Офис Маркет"]}),
        ("issue", "op-issue-tools", {"lines": [{"itemId": items["TL-SET-1"], "quantity": 1}], "comment": "Комплект для выездных работ",
                                     "departmentId": deps["service"], "receiver": "Сардор Алиев"}),
        ("write-off", "op-writeoff-seal", {"lines": [{"itemId": items["SP-GS-12"], "quantity": 2}], "comment": "Брак: трещина уплотнителя при монтаже"}),
        ("inventory", "op-inventory-sensor", {"lines": [{"itemId": items["SP-SN-05"], "quantity": 5}], "comment": "Пересчёт стеллажа запчастей"}),
    ]
    for path, k, body in ops:
        r = S.call("POST", f"/api/procurement/stock/{path}", {**body, "clientKey": key(k)}, who="storekeeper")
        print(f"  {path}: {r}")
    print("[выдача по заявке]")
    to_issue = S.call("GET", "/api/procurement/stock/to-issue", who="storekeeper")
    row = next((x for x in to_issue if (x.get("requestId") or x.get("id")) == reqs["rq-gloves"]), None)
    if row:
        det = S.call("GET", f"/api/procurement/requests/{reqs['rq-gloves']}", who="storekeeper")
        lines = [{"requestItemId": it["id"], "quantity": it["reservedLeft"]} for it in det["items"] if it["reservedLeft"] > 0]
        r = S.call("POST", f"/api/procurement/requests/{reqs['rq-gloves']}/issue", {"lines": lines, "receiver": "Бахтиёр Назаров",
                                                                                    "comment": None, "clientKey": key("issue-gloves")}, who="storekeeper")
        print("  перчатки выданы:", r)
    (out / "supply.json").write_text(json.dumps({"suppliers": sup, "requests": reqs, "tenders": tn}, ensure_ascii=False, indent=1))


# ---------------------------------------------------------------- «Товары»: файл остатков (вымышленный), настройки, пересчёты
GOODS = [
    # номенклатура, артикул, группа, счёт, ед., количество, сумма (сум)
    ("Клипса алюминиевая 15-01, уп. 10 000 шт", "KA-1501", "Клипсы", "2910", "уп", 42, 48_300_000),
    ("Клипса алюминиевая 15-02, уп. 10 000 шт", "KA-1502", "Клипсы", "2910", "уп", 6, 7_080_000),
    ("Клипса алюминиевая 18-11, уп. 8 000 шт", "KA-1811", "Клипсы", "2910", "уп", 3, 3_960_000),
    ("Клипса алюминиевая 18-13, уп. 8 000 шт", "KA-1813", "Клипсы", "2910", "уп", 18, 24_120_000),
    ("Петля подвесная 120 мм, бобина", "PL-120", "Петли", "2910", "шт", 55, 22_000_000),
    ("Петля подвесная 160 мм, бобина", "PL-160", "Петли", "2910", "шт", 4, 1_800_000),
    ("Петля с узлом 200 мм, бобина", "PL-200U", "Петли", "2910", "шт", 12, 6_600_000),
    ("Нож куттера 40 л, комплект", "NK-40", "Запчасти", "2910", "компл", 2, 13_600_000),
    ("Нож куттера 120 л, комплект", "NK-120", "Запчасти", "2910", "компл", 1, 11_200_000),
    ("Уплотнитель шприца d=12 мм", "US-12", "Запчасти", "2910", "шт", 30, 2_850_000),
    ("Подшипник 6205-2RS", "BR-6205", "Запчасти", "2910", "шт", 16, 1_920_000),
    ("Поршень дозатора стальной", "PD-01", "Запчасти", "2910", "шт", 3, 10_200_000),
    ("Датчик индуктивный M12", "DI-M12", "Запчасти", "2910", "шт", 9, 7_020_000),
    ("Оболочка полиамидная 45 мм, бухта", "OB-PA45", "Оболочка", "2910", "шт", 25, 18_750_000),
    ("Оболочка полиамидная 60 мм, бухта", "OB-PA60", "Оболочка", "2910", "шт", 7, 6_300_000),
    ("Шпагат вискозный, катушка", "SH-V01", "Расходные материалы", "1010", "шт", 40, 2_400_000),
]

# Настройки товара (снабжение): артикул → минимум, срок поставки, закупочная цена, валюта, поставщик (производитель CRM), износная деталь.
GOODS_SETTINGS = {
    "KA-1811": (5, 45, 115, "EUR", "ТехноКлип", False),
    "KA-1502": (10, 45, 112, "EUR", "ТехноКлип", False),
    "PL-160": (8, 30, 34, "EUR", "ТехноКлип", False),
    "NK-40": (2, 60, 520, "EUR", "ULMA", True),
    "NK-120": (2, 60, 860, "EUR", "ULMA", True),
    "PD-01": (4, 75, 3_400_000, "UZS", None, True),
    "US-12": (10, 30, None, None, None, True),
}


def goods_file() -> Path:
    """Вымышленная ведомость остатков на вчера: над таблицей «Остатки на ДД.ММ.ГГГГ», столбцы как в ведомости 1С."""
    import openpyxl
    from openpyxl.styles import Font
    path = S.DEMO_DIR / "goods-stock.xlsx"
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.title = "Остатки"
    day = date.today() - timedelta(days=1)
    ws.append([f"Остатки на {day:%d.%m.%Y}"])
    ws["A1"].font = Font(bold=True, size=12)
    ws.append(["Демо-данные для руководства OneBase: все названия и суммы вымышленные."])
    ws.append([])
    ws.append(["Номенклатура", "Артикул", "Группа", "Счёт", "Единица", "Количество", "Сумма"])
    for c in ws[4]:
        c.font = Font(bold=True)
    for row in GOODS:
        ws.append(list(row))
    for col, w in zip("ABCDEFG", (44, 12, 20, 8, 10, 12, 16)):
        ws.column_dimensions[col].width = w
    wb.save(path)
    return path


# Продажи из файла (вымышленные): артикул → продано в месяц, цена продажи за единицу, сум. Нет в списке — продаж не было.
GOODS_SALES = {
    "KA-1501": (5, 1_500_000), "KA-1502": (4, 1_540_000), "KA-1811": (2, 1_720_000), "KA-1813": (3, 1_740_000),
    "PL-120": (10, 520_000), "PL-160": (3, 590_000), "PL-200U": (2, 720_000), "NK-40": (0.5, 8_900_000),
    "US-12": (6, 125_000), "BR-6205": (2, 160_000), "OB-PA45": (4, 980_000), "OB-PA60": (2, 1_150_000), "SH-V01": (5, 78_000),
}
BUYERS = ["ООО «Мясной двор»", "ИП «Колбасный цех»", "ООО «Деликатес-Сервис»"]
# Коробка и страховой запас (месяцев сверх срока поставки): артикул → (в коробке, страховой запас).
GOODS_PACK = {"KA-1502": (5, None), "PL-160": (4, None), "NK-40": (None, 2)}


def goods_sales_file() -> Path:
    """Вымышленный журнал продаж за 190 дней до вчера: «Дата», «Документ», «Покупатель», «Номенклатура», «Артикул», «Количество», «Сумма»."""
    import openpyxl
    from openpyxl.styles import Font
    path = S.DEMO_DIR / "goods-sales.xlsx"
    names = {row[1]: row[0] for row in GOODS}
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.title = "Продажи"
    ws.append(["Дата", "Документ", "Покупатель", "Номенклатура", "Артикул", "Количество", "Сумма"])
    for c in ws[1]:
        c.font = Font(bold=True)
    today = date.today()
    n = 0
    for month in range(7):
        for i, (art, (per_month, price)) in enumerate(GOODS_SALES.items()):
            qty = per_month if per_month >= 1 else (1 if month % 2 == 0 else 0)
            if not qty:
                continue
            day = today - timedelta(days=190 - month * 27 - (i % 9) * 2)
            if day >= today:
                continue
            n += 1
            ws.append([f"{day:%d.%m.%Y}", f"РТ-{n:05d}", BUYERS[(i + month) % len(BUYERS)], names[art], art, qty, qty * price])
    for col, w in zip("ABCDEFG", (12, 12, 26, 44, 12, 12, 16)):
        ws.column_dimensions[col].width = w
    wb.save(path)
    return path


def upload(path: str, file: Path, who: str):
    import mimetypes
    import urllib.request
    boundary = "----onebase" + uuid.uuid4().hex
    data = file.read_bytes()
    body = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{file.name}\"\r\n"
            f"Content-Type: {mimetypes.guess_type(file.name)[0] or 'application/octet-stream'}\r\n\r\n").encode() + data + f"\r\n--{boundary}--\r\n".encode()
    req = urllib.request.Request(S.API + path, data=body, method="POST",
                                 headers={"Content-Type": f"multipart/form-data; boundary={boundary}", "Authorization": f"Bearer {S.TOKENS[who]}"})
    with urllib.request.urlopen(req) as r:
        return json.loads(r.read())


def seed_goods():
    S.init()
    f = goods_file()
    print(f"[товары] файл остатков: {f}")
    r = upload("/api/goods/stock-import?dryRun=false", f, "supply")
    print(f"  загружено: позиций {r['positions']}, новых {r['newItems']}, создано {r['created']}, изменено {r['updated']}, ошибки {r['errors']}")
    opts = S.call("GET", "/api/goods/options", who="supply")
    makers = {m["name"]: m["id"] for m in opts["suppliers"]}
    dirs = {m["name"]: m["id"] for m in opts["directions"]}
    goods = S.call("GET", "/api/goods?pageSize=100", who="supply")
    by_article = {g.get("article"): g for g in goods["items"]}
    for art, (mn, lead, price, cur, maker, wear) in GOODS_SETTINGS.items():
        g = by_article.get(art)
        if not g:
            print(f"  нет товара {art}")
            continue
        direction = "Запчасти" if art[:2] in ("NK", "PD", "US", "BR", "DI") else "Клипсы и петли"
        pack, safety = GOODS_PACK.get(art, (None, None))
        S.call("PUT", "/api/goods/item?id=" + urlq(g["itemId"]), {"directionId": dirs.get(direction), "supplierId": makers.get(maker) if maker else None,
                                                             "purchasePrice": price, "currency": cur, "leadTimeDays": lead, "minQty": mn,
                                                             "wearPart": wear, "notes": None, "packQty": pack, "safetyMonths": safety},
               who="supply")
    print(f"  настройки товаров: {len(GOODS_SETTINGS)}")
    sales = goods_sales_file()
    r = upload("/api/goods/sales-import?dryRun=false", sales, "supply")
    print(f"  продажи из файла: строк {r['lines']}, период {r['from']} – {r['to']}, ошибки {r['errors']}")
    # Заказ поставщику: клипсы 15-02 заказаны, едут (ждём через 35 дней) — план и «Заказать сейчас» их учитывают.
    row = next((x for x in S.call("GET", "/api/goods?pageSize=100&q=KA-1502", who="supply")["items"] if x.get("article") == "KA-1502"), None)
    if row and not row.get("onOrder"):
        S.call("POST", "/api/goods/orders", {"lines": [{"itemId": row["itemId"], "quantity": 10, "supplier": "ТехноКлип", "expectedOn": d(35),
                                                        "note": "Счёт ТК-2041"}]}, who="supply")
        print("  заказ поставщику: KA-1502 × 10")
    counts = S.call("GET", "/api/goods/counts?pageSize=50", who="storekeeper")["items"]
    comments = {c.get("comment") for c in counts}
    done_c, draft_c = "Пересчёт стеллажа клипс и петель", "Пересчёт запчастей"
    if done_c not in comments:
        cid = S.call("POST", "/api/goods/counts", {"date": d(-1), "warehouseId": None, "comment": done_c, "fill": False}, who="storekeeper")["id"]
        lines = [("KA-1501", 42, None), ("KA-1502", 6, None), ("KA-1811", 2, "Одна упаковка вскрыта и списана в брак"), ("PL-120", 55, None),
                 ("PL-160", 4, None)]
        S.call("PUT", f"/api/goods/counts/{cid}", {"lines": [{"itemId": by_article[a]["itemId"], "counted": q, "note": n} for a, q, n in lines]},
               who="storekeeper")
        S.call("POST", f"/api/goods/counts/{cid}/complete", {}, who="storekeeper")
        print("  пересчёт проведён")
    if draft_c not in comments:
        cid = S.call("POST", "/api/goods/counts", {"date": d(0), "warehouseId": None, "comment": draft_c, "fill": False}, who="storekeeper")["id"]
        lines = [("NK-40", 2, None), ("US-12", 28, "Две штуки не нашли — уточнить у сервиса"), ("BR-6205", 16, None), ("DI-M12", None, None)]
        S.call("PUT", f"/api/goods/counts/{cid}", {"lines": [{"itemId": by_article[a]["itemId"], "counted": q, "note": n} for a, q, n in lines]},
               who="storekeeper")
        print("  пересчёт-черновик")


if __name__ == "__main__":
    step = sys.argv[1] if len(sys.argv) > 1 else "supply"
    if step in ("supply", "all"):
        seed_supply()
    if step == "goods-file":
        S.init()
        print(goods_file())
    if step in ("goods", "all"):
        seed_goods()
