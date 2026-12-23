#!/usr/bin/env python3
"""Демо-данные главы «Заявки на закупку и настройка процессов» — ТОЛЬКО для локальной демо-базы (через API, как пользователи).

    cd source/demo && python3 seed_requests.py [--step config|legacy|typed|setup|all]

Что создаётся (всё вымышленное):
- руководители отделов «Продажи» и «Сервис», финансист и директор маршрута в «Отделы → Снабжение»;
- 3 поставщика; условия клиента «Мясной двор» и поставщика «Клип Систем Трейд»; нерабочие дни; правило автоматизации;
- заявки без типа (прежний маршрут) во всех состояниях: черновик, у руководителя, у финансиста, у директора, утверждена,
  на доработке, отклонена, утверждена со склада (резерв);
- заявки по типам: «Оборудование» с графиком платежей (оплачено / просрочено / ожидается), «Клипсы» у директора,
  «Обычная закупка» у руководителя и возвращённая на доработку, черновик «Запчасти».
Заявку «Запчасти» для «Деликатес Плюс» проводят по этапам в шагах скриншотов (screens/requests.json), а не здесь.
Повторный запуск ничего не задваивает: заявки ищутся по названию, поставщики — по ИНН.
"""
from __future__ import annotations

import argparse
import json
import sys
import time
from datetime import date, timedelta

import seed_demo as S

TODAY = date.today()


def d(days: int) -> str:
    return (TODAY + timedelta(days=days)).isoformat()


OUT = S.init()
CLIENTS = json.loads((OUT / "clients.json").read_text())
EQUIP = json.loads((OUT / "equipment.json").read_text())
ITEMS = json.loads((OUT / "items.json").read_text())

_users = S.call("GET", "/api/users")
USERS = {u["login"]: u["id"] for u in _users["users"]}
DEPTS = {x["code"]: x["id"] for x in _users["departments"]}
U = lambda key: USERS[f"demo.{key}"]  # noqa: E731

_form = S.call("GET", "/api/procurement/form", who="admin")
CATS = {c["code"]: c["id"] for c in _form["categories"]}


# ---------------------------------------------------------------- помощники

def find_request(title: str, author: str | None = None):
    """Заявка по названию: среди всех (черновики видит только автор — их ищем в «Моих заявках» автора)."""
    for who, scope in (("admin", "all"), (author, "my")):
        if not who:
            continue
        rows = S.call("GET", f"/api/procurement/requests?scope={scope}&pageSize=50&q=" + _q(title), who=who)["items"]
        hit = next((r for r in rows if r["title"] == title), None)
        if hit:
            return hit
    return None


def _q(s: str) -> str:
    from urllib.parse import quote
    return quote(s)


def item(name, cat, qty, price, unit="шт", sku=None, from_stock=0, reason=None, comment=None):
    return {"id": None, "name": name, "categoryId": CATS[cat], "unitCode": unit, "quantity": qty, "estimatedPrice": price,
            "comment": comment, "itemId": ITEMS.get(sku) if sku else None, "fromStock": from_stock, "purchaseReason": reason}


def new_request(who, title, items, *, dept=None, priority="Normal", desired=None, reason=None, comment=None, submit=False,
                type_id=None, kind=None, client=None, equipment=None, supplier=None, warranty=None):
    body = {"title": title, "departmentId": dept, "priority": priority, "desiredDate": desired, "reason": reason, "comment": comment,
            "items": items, "submit": submit if not type_id else False, "clientKey": None, "version": None, "kind": kind,
            "typeId": type_id, "clientId": client, "equipmentId": equipment, "supplierId": supplier, "warranty": warranty}
    path = "/api/procurement/process/requests" if type_id else "/api/procurement/requests"
    rid = S.call("POST", path, body, who=who)["id"]
    print(f"  + заявка «{title}»")
    return rid


def detail(rid, who="admin"):
    return S.call("GET", f"/api/procurement/requests/{rid}", who=who)


def process(rid, who="admin"):
    return S.call("GET", f"/api/procurement/process/requests/{rid}", who=who)


def current(rid, who="admin"):
    p = process(rid, who)["process"]
    step = next((s for s in p["steps"] if s["id"] == p["currentStepId"]), None) if p else None
    return p, step


def wait_step(rid, name, who="admin", tries=40):
    """Дождаться этапа (движок переходит сразу, ожидания и графики — фоновой проверкой раз в минуту)."""
    for _ in range(tries):
        p, step = current(rid, who)
        if step and step["name"] == name:
            return p, step
        if p:
            S.call("POST", f"/api/procurement/process/requests/{rid}/check", who="admin", ok=(200, 204, 409, 400))
        time.sleep(3)
    raise RuntimeError(f"не дошли до этапа «{name}»: сейчас «{step and step['name']}»")


def decide(rid, who, decision, comment=None):
    p, step = current(rid, who)
    S.call("POST", f"/api/procurement/process/requests/{rid}/steps/{step['id']}/decide",
           {"decision": decision, "comment": comment, "version": p["version"]}, who=who)
    print(f"    {step['name']}: {decision} ({who})")


def complete(rid, who, comment=None):
    p, step = current(rid, who)
    S.call("POST", f"/api/procurement/process/requests/{rid}/steps/{step['id']}/complete",
           {"comment": comment, "version": p["version"]}, who=who)
    print(f"    {step['name']}: выполнен ({who})")


def types():
    return {t["code"]: t["id"] for t in S.call("GET", "/api/procurement/process/types", who="admin")}


# ---------------------------------------------------------------- настройки маршрута и справочники

SUPPLIERS = [
    # ИНН, название, юр. название, контакт, телефон, что поставляет, категории, срок поставки
    ("309000151", "Мит Машинери Импорт", "ООО «Мит Машинери Импорт»", "Шерзод Абдуллаев", "+998 90 000-71-01",
     "Оборудование для мясопереработки: шприцы, куттеры, клипсаторы", ["equipment"], 45),
    ("309000152", "Евро Парт Сервис", "ООО «Евро Парт Сервис»", "Алишер Каримов", "+998 93 000-72-01",
     "Запасные части и ножи для куттеров, шприцев и волчков", ["spare_parts", "tools"], 14),
    ("309000153", "Клип Систем Трейд", "ООО «Клип Систем Трейд»", "Ольга Ли", "+998 97 000-73-01",
     "Клипсы алюминиевые и петли подвесные", ["components"], 21),
]


def seed_config():
    heads = {x["code"]: x["heads"] for x in S.call("GET", "/api/settings/departments", who="admin")["departments"]}
    for code, key in (("sales", "saleshead"), ("service", "servicehead")):
        if not heads.get(code):
            S.call("PUT", f"/api/settings/departments/{code}/heads", {"userIds": [U(key)]}, who="admin")
            print(f"  руководитель отдела {code}: demo.{key}")
    st = S.call("GET", "/api/procurement/settings", who="director")
    if not st.get("financeApproverId") or not st.get("directorApproverId"):
        st["financeApproverId"] = st.get("financeApproverId") or U("finance")
        st["directorApproverId"] = st.get("directorApproverId") or U("director")
        S.call("PUT", "/api/procurement/settings", st, who="director")
        print("  маршрут: финансист — demo.finance, директор — demo.director")
    have = S.call("GET", "/api/procurement/suppliers?pageSize=200", who="supply")["items"]
    by_inn = {s.get("inn"): s["id"] for s in have}
    for inn, name, legal, person, phone, products, cats, lead in SUPPLIERS:
        if inn in by_inn or any(s["name"] == name for s in have):
            continue
        S.call("POST", "/api/procurement/suppliers", {
            "name": name, "inn": inn, "contactPerson": person, "phone": phone, "email": None, "address": "г. Ташкент",
            "bankName": None, "bankMfo": None, "bankAccount": None, "paymentTerms": None, "leadTimeDays": lead,
            "notes": "Демо-поставщик для руководства.", "categoryIds": [CATS[c] for c in cats], "isActive": True,
            "legalName": legal, "products": products}, who="supply")
        print(f"  + поставщик {name}")


def supplier_id(name):
    rows = S.call("GET", "/api/procurement/suppliers?pageSize=200", who="supply")["items"]
    return next(s["id"] for s in rows if s["name"] == name)


# ---------------------------------------------------------------- прежний маршрут (без типа)

def seed_legacy():
    # 1. Черновик — офис-менеджер (отдел «Маркетинг», руководителя нет).
    if not find_request("Канцелярия для офиса на январь", "employee"):
        new_request("employee", "Канцелярия для офиса на январь", [
            item("Ручка шариковая синяя", "stationery", 50, 2_500),
            item("Папка-регистратор А4, 75 мм", "stationery", 20, 28_000),
            item("Стикеры 76×76 мм, блок 100 л.", "stationery", 30, 9_000),
        ], desired=d(14), reason="Запас канцелярии на январь для офиса и переговорной.")

    # 2. Ожидает руководителя — менеджер по оборудованию, отдел «Продажи».
    if not find_request("Ноутбук для выездных презентаций", "equipment"):
        new_request("equipment", "Ноутбук для выездных презентаций", [
            item("Ноутбук 15,6\", 16 ГБ ОЗУ, SSD 512 ГБ", "it_equipment", 1, 9_800_000),
            item("Сумка для ноутбука", "it_equipment", 1, 350_000),
        ], priority="High", desired=d(10),
            reason="Показываем клиентам видео и расчёты линий на выездах; старый ноутбук не тянет презентации.", submit=True)

    # 3. Ожидает финансиста — офис-менеджер (руководителя в отделе нет — сразу финансисту).
    if not find_request("Картриджи для офисного принтера", "employee"):
        new_request("employee", "Картриджи для офисного принтера", [
            item("Картридж лазерный чёрный, ресурс 3 000 стр.", "office_equipment", 4, 450_000),
        ], desired=d(5), reason="Картридж в принтере закончился, запасных нет.", submit=True)

    # 4. Ожидает директора — сумма выше лимита (5 000 000 сум): руководитель продаж и финансист уже согласовали.
    rid = find_request("Стенд для проверки дозаторов", "parts")
    if not rid:
        rid = new_request("parts", "Стенд для проверки дозаторов", [
            item("Стенд проверки дозаторов шприца, настольный", "tools", 1, 14_500_000),
        ], priority="High", desired=d(30),
            reason="Сейчас дозаторы клиентов проверяем на их производстве; стенд позволит проверять у себя и продавать ремонт.", submit=True)
        S.call("POST", f"/api/procurement/requests/{rid}/approve", {"comment": "Поддерживаю: окупится на ремонтах за полгода.", "prices": None}, who="saleshead")
        S.call("POST", f"/api/procurement/requests/{rid}/approve", {"comment": "Деньги есть в бюджете I квартала.", "prices": None}, who="finance")

    # 5. Утверждена — руководитель сервиса (сам руководитель — сразу финансисту), сумма в пределах лимита.
    rid = find_request("Спецодежда для сервисных инженеров", "servicehead")
    if not rid:
        rid = new_request("servicehead", "Спецодежда для сервисных инженеров", [
            item("Комбинезон рабочий, размеры 50–54", "household", 4, 380_000),
            item("Ботинки защитные с металлическим подноском", "household", 4, 520_000),
        ], desired=d(12), reason="Спецодежда инженеров износилась; нужна для выездов на производство клиентов.", submit=True)
        S.call("POST", f"/api/procurement/requests/{rid}/approve", {"comment": None, "prices": None}, who="finance")

    # 6. Требуется доработка — сервисный инженер, вернул руководитель сервиса.
    rid = find_request("Мультиметр и токовые клещи", "engineer")
    if not rid:
        rid = new_request("engineer", "Мультиметр и токовые клещи", [
            item("Мультиметр цифровой", "tools", 1, 650_000),
            item("Клещи токовые", "tools", 1, 900_000),
        ], desired=d(7), reason="Для диагностики электрики клипсаторов на выездах.", submit=True)
        S.call("POST", f"/api/procurement/requests/{rid}/return",
               {"comment": "Уточните модели и приложите счёт поставщика — сравним цены. Клещи нужны с измерением постоянного тока."},
               who="servicehead")

    # 7. Отклонена — маркетолог, отказал финансист.
    rid = find_request("Брендированные термокружки для клиентов", "marketing")
    if not rid:
        rid = new_request("marketing", "Брендированные термокружки для клиентов", [
            item("Термокружка 350 мл с логотипом", "marketing", 100, 85_000),
        ], desired=d(20), reason="Подарки ключевым клиентам к Новому году.", submit=True)
        S.call("POST", f"/api/procurement/requests/{rid}/reject",
               {"comment": "Не в бюджете маркетинга на этот квартал — вернёмся к вопросу во II квартале."}, who="finance")

    # 8. Всё есть на складе — утверждена без согласования, товар в резерве (кладовщик выдаёт).
    if not find_request("Бумага А4 для офиса", "employee"):
        new_request("employee", "Бумага А4 для офиса", [
            item("Бумага А4, пачка 500 листов", "stationery", 10, 52_000, sku="ST-A4", from_stock=10),
        ], desired=d(2), reason="Бумага для принтера в офисе на месяц.", submit=True)


# ---------------------------------------------------------------- заявки по типам закупки (процесс)

def seed_typed():
    T = types()
    s_equip, s_parts, s_clips = supplier_id("Мит Машинери Импорт"), supplier_id("Евро Парт Сервис"), supplier_id("Клип Систем Трейд")

    # «Оборудование» для клиента: условия сделки → директор → график клиента → заказ → платежи поставщику → ждём отгрузку.
    title = "Вакуумный шприц для «Колбасного цеха Самарканд»"
    r = find_request(title, "equipment")
    rid = r["id"] if r else new_request(
        "equipment", title, [item("Шприц вакуумный VF-300 с порционированием (демо)", "equipment", 1, 360_000_000)],
        priority="High", desired=d(60), type_id=T["equipment"], kind="Equipment", client=CLIENTS["ksam"], supplier=s_equip,
        reason="Клиент расширяет цех: договор поставки подписан, нужна закупка у поставщика под заказ клиента.")
    if not process(rid, "equipment")["process"]:
        S.call("POST", f"/api/procurement/process/requests/{rid}/start", who="equipment")
    p, step = current(rid)
    if step and step["name"] == "Условия сделки":
        S.call("PUT", f"/api/procurement/process/requests/{rid}/terms/supplier", {"parts": [
            {"percent": 30, "amount": None, "base": "OrderDate", "offsetDays": 0, "note": "предоплата"},
            {"percent": 40, "amount": None, "base": "OrderDate", "offsetDays": 14, "note": "перед отгрузкой"},
            {"percent": 30, "amount": None, "base": "SupplierShipment", "offsetDays": 10, "note": "после отгрузки"},
        ], "version": None}, who="supply")
        S.call("PUT", f"/api/procurement/process/requests/{rid}/terms/client", {"parts": [
            {"percent": 50, "amount": None, "base": "Approval", "offsetDays": 0, "note": "предоплата по договору"},
            {"percent": 50, "amount": None, "base": "ClientShipment", "offsetDays": 0, "note": "после поставки"},
        ], "version": None}, who="supply")
        S.call("PUT", f"/api/procurement/process/requests/{rid}/sale", {"amount": 520_000_000, "currency": "UZS", "version": None}, who="equipment")
        complete(rid, "supply", "Условия согласованы с поставщиком и клиентом: поставщику 30/40/30, клиент 50/50.")
    p, step = current(rid)
    if step and step["name"] == "Согласование директора":
        decide(rid, "director", "Approved", "Согласовано: маржа устраивает, предоплата клиента 50 %.")
    p, step = wait_step(rid, "Заказ поставщику") if step and step["name"] != "Отгрузка поставщиком" else (p, step)
    if step["name"] == "Заказ поставщику":
        det = detail(rid, "supply")
        line = det["items"][0]
        oid = S.call("POST", "/api/procurement/orders", {
            "supplierId": s_equip, "offerId": None, "responsibleId": U("supply"), "expectedDate": d(35), "paymentTerms": "30 % / 40 % / 30 %",
            "discount": 0, "vatRate": 12, "pricesIncludeVat": True, "deliveryCost": 0, "comment": "Под заказ клиента «Колбасный цех Самарканд».",
            "lines": [{"requestItemId": line["id"], "quantity": 1, "unitPrice": 360_000_000}], "submit": True, "clientKey": None, "version": None,
        }, who="supply")["id"]
        S.call("POST", f"/api/procurement/orders/{oid}/ordered", {"orderDate": d(-16)}, who="supply")
        complete(rid, "supply", "Заказ оформлен и отправлен поставщику.")
        wait_step(rid, "Отгрузка поставщиком")
    pay = S.call("GET", f"/api/procurement/process/requests/{rid}/payments", who="finance")
    for row in pay["rows"]:
        if row["party"] == "supplier" and row["date"] == d(-16) and not row.get("paidOn"):
            S.call("POST", f"/api/procurement/process/requests/{rid}/payments/{row['id']}/mark", {"paid": True, "paidOn": d(-15)}, who="finance")
            print("    предоплата поставщику 30 % отмечена оплаченной")

    # «Клипсы» для клиента: на складе петель 160 мм нет — ждёт решения директора.
    title = "Петли 160 мм для «Халяль Фуд Сервис»"
    r = find_request(title, "clips")
    rid = r["id"] if r else new_request(
        "clips", title, [item("Петля подвесная 160 мм, бобина 2 500 шт", "components", 12, 450_000, sku="LP-160")],
        desired=d(21), type_id=T["clips"], kind="Regular", client=CLIENTS["hfs"], supplier=s_clips,
        reason="Клиент перешёл на петли 160 мм после пробной партии; на складе их нет.")
    if not process(rid, "clips")["process"]:
        S.call("POST", f"/api/procurement/process/requests/{rid}/start", who="clips")

    # «Обычная закупка» по процессу — у руководителя отдела.
    title = "Демонстрационный комплект клипс для выставки"
    r = find_request(title, "equipment")
    rid = r["id"] if r else new_request(
        "equipment", title, [
            item("Клипса алюминиевая 15-01, упак. 10 000 шт", "components", 2, 1_150_000),
            item("Стойка-витрина для образцов", "marketing", 1, 1_900_000),
        ], desired=d(25), type_id=T["regular"], kind="Regular",
        reason="Стенд на отраслевой выставке в феврале: показываем клипсатор в работе.")
    if not process(rid, "equipment")["process"]:
        S.call("POST", f"/api/procurement/process/requests/{rid}/start", who="equipment")

    # «Обычная закупка» по процессу — финансист вернул на доработку (в отделе «Маркетинг» руководителя нет — этап пропущен).
    title = "Кулер для воды в переговорную"
    r = find_request(title, "employee")
    rid = r["id"] if r else new_request(
        "employee", title, [item("Кулер для воды напольный с нагревом", "household", 1, 2_400_000)],
        desired=d(15), type_id=T["regular"], kind="Regular", reason="В переговорной нет воды для клиентов.")
    if not process(rid, "employee")["process"]:
        S.call("POST", f"/api/procurement/process/requests/{rid}/start", who="employee")
    p, step = current(rid)
    if step and step["name"] == "Финансист":
        decide(rid, "finance", "Returned", "Приложите 2–3 варианта кулера с ценами — выберем по цене и гарантии.")

    # Черновик по типу «Оборудование» — сделка ещё на этапе КП, заявку готовят заранее.
    title = "Куттер 120 л для «Агро Мит Фергана»"
    if not find_request(title, "equipment"):
        body_items = [item("Куттер 120 л с вакуумной крышкой (демо)", "equipment", 1, 980_000_000)]
        mine = S.call("GET", "/api/procurement/requests?scope=my&status=draft&pageSize=50", who="equipment")["items"]
        spare = next((x for x in mine if x["title"] == "Вакуумный шприц для «Колбасного цеха Самарканд»" and x["status"] == "Draft"), None)
        fields = dict(priority="Normal", desired=d(90), type_id=T["equipment"], kind="Equipment", client=CLIENTS["amf"], supplier=s_equip,
                      reason="Клиент выбирает между куттером 80 и 120 л; заявку держим готовой, отправим после подписания договора.")
        if spare:  # лишний черновик от прерванного запуска — превращаем в этот
            det = detail(spare["id"], "equipment")
            S.call("PUT", f"/api/procurement/requests/{spare['id']}", {
                "title": title, "departmentId": det["departmentId"], "priority": "Normal", "desiredDate": fields["desired"], "reason": fields["reason"],
                "comment": None, "items": [dict(body_items[0], id=det["items"][0]["id"])], "submit": False, "clientKey": None,
                "version": det["version"], "kind": "Equipment", "typeId": T["equipment"], "clientId": CLIENTS["amf"], "equipmentId": None,
                "supplierId": s_equip, "warranty": None}, who="equipment")
            print(f"  ~ заявка «{title}» (из лишнего черновика)")
        else:
            new_request("equipment", title, body_items, **fields)

    # Черновик по типу «Запчасти» — ещё не отправлен (в карточке — «Отправить по процессу»).
    title = "Уплотнители шприца для «Мясного двора»"
    if not find_request(title, "parts"):
        new_request("parts", title, [item("Уплотнитель шприца, d=12 мм", "spare_parts", 6, 95_000, sku="SP-GS-12")],
                    desired=d(10), type_id=T["parts"], kind="Parts", client=CLIENTS["mdvor"], equipment=EQUIP["mdvor-fill"],
                    supplier=s_parts, reason="Плановая замена уплотнителей на шприце клиента.")


# ---------------------------------------------------------------- настройки закупок

HOLIDAYS = [(f"{TODAY.year + 1}-01-01", "Новый год"), (f"{TODAY.year + 1}-03-08", "Международный женский день"),
            (f"{TODAY.year + 1}-03-21", "Навруз"), (f"{TODAY.year + 1}-03-22", "Навруз (второй день)")]


def seed_setup():
    have = {h["date"] for h in S.call("GET", f"/api/procurement/setup/holidays?year={TODAY.year + 1}", who="director") or []}
    for day, name in HOLIDAYS:
        if day not in have:
            S.call("PUT", f"/api/procurement/setup/holidays/{day}", {"name": name}, who="director")
            print(f"  нерабочий день {day} {name}")
    terms = {t["name"]: t["id"] for t in S.call("GET", "/api/procurement/setup/terms", who="director")}
    # Условия клиента «Мясной двор»: предоплата 30 %, гарантия — без предоплаты, правила главнее правил типа.
    view = S.call("GET", f"/api/procurement/setup/clients/{CLIENTS['mdvor']}", who="director")
    if not view.get("exists"):
        S.call("PUT", f"/api/procurement/setup/clients/{CLIENTS['mdvor']}", {
            "requirePrepayment": True, "prepaymentPercent": 30, "allowWithoutPrepayment": False, "warrantyWithoutPrepayment": True,
            "minOrderAmount": None, "debtLimit": 200_000_000, "overrides": True, "paymentTermId": None,
            "note": "Постоянный клиент: предоплата 30 %, остаток — по отсрочке из CRM.", "version": None}, who="director")
        print("  условия клиента «Мясной двор»")
    # Условия поставщика «Клип Систем Трейд»: 50 / 50 после отгрузки, доставка до склада.
    sid = supplier_id("Клип Систем Трейд")
    view = S.call("GET", f"/api/procurement/setup/suppliers/{sid}", who="director")
    if not view["terms"].get("paymentTermId"):
        S.call("PUT", f"/api/procurement/setup/suppliers/{sid}", {
            "paymentTermId": terms["Поставщику: 50 % через 20 дней и 50 % через 30 дней после отгрузки"], "currency": "UZS",
            "minOrderAmount": 20_000_000, "deliveryTerms": "Доставка до «Центрального склада» за счёт поставщика, 3–5 дней после отгрузки.",
            "managerId": U("supply"), "agreements": "Скидка 3 % при заказе от 100 бобин петель.", "seen": view.get("updatedAt")}, who="director")
        print("  условия поставщика «Клип Систем Трейд»")
    # Правило автоматизации: поставщик отгрузил — предупредить склад.
    rules = S.call("GET", "/api/procurement/setup/rules", who="director")
    name = "Поставщик отгрузил — предупредить склад"
    if not any(r["name"] == name for r in rules):
        S.call("POST", "/api/procurement/setup/rules", {
            "name": name, "typeId": None, "trigger": "order.shipped", "condition": None, "sortOrder": 10, "isActive": True, "version": None,
            "actions": [{"code": "notify", "params": {
                "recipients": [{"kind": "permission", "permission": "procurement.warehouse"}],
                "title": "Поставщик отгрузил товар — готовьте приёмку",
                "body": "Груз в пути: подготовьте место на складе и документы для приёмки."}}]}, who="director")
        print(f"  правило автоматизации «{name}»")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--step", default="all")
    a = ap.parse_args()
    for name, fn in (("config", seed_config), ("legacy", seed_legacy), ("typed", seed_typed), ("setup", seed_setup)):
        if a.step in ("all", name):
            print(f"[{name}]")
            fn()


if __name__ == "__main__":
    main()
