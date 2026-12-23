#!/usr/bin/env python3
"""Демонстрационные данные для скриншотов руководства — ТОЛЬКО для локальной пустой демо-базы.

    python3 seed_demo.py --api http://localhost:5180 --admin-token FILE --out DIR [--step users|all]

Все имена, компании, телефоны и суммы вымышлены. Скрипт ходит только в API (как пользователь интерфейса) и отказывается работать
не с localhost. Пароли демо-сотрудников — случайные, пишутся в DIR/passwords.json (не в репозиторий), токены входа — в DIR/tokens/.
"""
from __future__ import annotations

import argparse
import json
import os
import secrets
import sys
import tempfile
import time
import urllib.error
import urllib.request
from pathlib import Path
from urllib.parse import urlparse

API = ""
TOKENS: dict[str, str] = {}


def call(method: str, path: str, body=None, who: str = "admin", ok=(200, 201, 204)):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(API + path, data=data, method=method, headers={"Content-Type": "application/json"})
    if who and who in TOKENS:
        req.add_header("Authorization", f"Bearer {TOKENS[who]}")
    try:
        with urllib.request.urlopen(req) as r:
            raw = r.read()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as e:
        msg = e.read().decode(errors="replace")[:400]
        if e.code in ok:
            return None
        raise RuntimeError(f"{method} {path} → {e.code}: {msg}") from None


# Демо-сотрудники: роль → (логин, имя, фамилия, должность). Имена вымышленные.
STAFF = [
    ("director", "Директор", "Азиз", "Каримов", "Директор"),
    ("saleshead", "Руководитель продаж", "Дилноза", "Юсупова", "Коммерческий директор"),
    ("equipment", "Менеджер по оборудованию", "Тимур", "Рахимов", "Менеджер по оборудованию"),
    ("parts", "Менеджер по запчастям", "Олег", "Ким", "Менеджер по запчастям"),
    ("clips", "Менеджер по клипсам и петлям", "Шахзод", "Умаров", "Менеджер по расходникам"),
    ("servicehead", "Руководитель сервиса", "Бахтиёр", "Назаров", "Руководитель сервиса"),
    ("engineer", "Сервисный инженер", "Сардор", "Алиев", "Сервисный инженер"),
    ("supply", "Снабжение", "Нигора", "Хасанова", "Специалист по закупкам"),
    ("storekeeper", "Кладовщик", "Рустам", "Мирзаев", "Кладовщик"),
    ("finance", "Финансы", "Малика", "Турсунова", "Финансовый менеджер"),
    ("accountant", "Бухгалтер", "Елена", "Соколова", "Бухгалтер"),
    ("marketing", "Маркетинг", "Камила", "Исмоилова", "Маркетолог"),
    ("employee", "Сотрудник", "Жасур", "Хамидов", "Офис-менеджер"),
]


def login(user: str, password: str) -> str:
    # Вход ограничен по частоте (429) — ждём и повторяем.
    for attempt in range(12):
        try:
            return call("POST", "/api/auth/login", {"login": user, "password": password}, who=None)["accessToken"]
        except RuntimeError as e:
            if "→ 429" not in str(e):
                raise
            time.sleep(10 + attempt * 5)
    raise RuntimeError(f"не удалось войти: {user}")


def seed_users(out: Path):
    by_name = {r["name"]: r["id"] for r in call("GET", "/api/users")["roles"]}
    pw_file = out / "passwords.json"
    passwords = json.loads(pw_file.read_text()) if pw_file.exists() else {}
    users = call("GET", "/api/users")
    existing = {u.get("login") for u in users.get("users", [])}
    departments = {d["code"]: d["id"] for d in users.get("departments", [])}
    for key, role, first, last, position in STAFF:
        login_name = f"demo.{key}"
        if login_name not in existing:
            if role not in by_name:
                print(f"  нет роли «{role}» — пропуск {login_name}")
                continue
            pw = passwords.get(login_name) or ("Demo-" + secrets.token_urlsafe(10))
            call("POST", "/api/users", {
                "login": login_name, "firstName": first, "lastName": last, "email": f"{key}@demo.onebase.local",
                "phone": None, "position": position, "roleId": by_name[role], "password": pw, "isActive": True,
                # Роли «Сотрудник» отдел выбирают вручную; у остальных — отдел роли.
                "departmentId": departments.get("marketing") if role == "Сотрудник" else None,
            })
            passwords[login_name] = pw
            print(f"  + {login_name} ({role})")
        pw_file.write_text(json.dumps(passwords, ensure_ascii=False, indent=1))
    pw_file.chmod(0o600)
    tok_dir = out / "tokens"
    tok_dir.mkdir(exist_ok=True)
    for key, *_ in STAFF:
        name = f"demo.{key}"
        if name in passwords:
            f = tok_dir / key
            if f.exists() and time.time() - f.stat().st_mtime < 6 * 3600:
                TOKENS[key] = f.read_text().strip()
                continue
            tok = login(name, passwords[name])
            f.write_text(tok)
            TOKENS[key] = tok
            # «Что нового» уже показан — окно не закрывает экран на скриншотах.
            call("POST", "/api/auth/whats-new", {"version": "2026-12-31"}, who=key)


# ---------------------------------------------------------------- общий слой: курсы, КП, склад, CRM
from datetime import date, timedelta

TODAY = date.today()


def d(days: int) -> str:
    return (TODAY + timedelta(days=days)).isoformat()


def ids_by_name(rows, key="name"):
    return {r[key]: r["id"] for r in rows}


def seed_rates(out: Path):
    # Курсы плана (вымышленные, округлённые) — нужны КП, KPI и платёжному календарю.
    for cur, rate in (("EUR", 14500), ("USD", 12800)):
        call("PUT", "/api/finance/plan/rates", {"currency": cur, "rate": rate}, who="admin")
    print("  курсы плана: EUR 14 500, USD 12 800")


def seed_quote_settings(out: Path):
    call("PUT", "/api/crm/quote-settings", {
        "supplierName": "ООО «Демо Техника»", "inn": "300000001", "legalAddress": "г. Ташкент, ул. Примерная, 1",
        "bankAccount": "20208000000000000001", "bankName": "АКБ «Демо Банк»", "mfo": "00000", "officeAddress": "г. Ташкент, ул. Примерная, 1",
        "phone": "+998 71 000-00-00", "email": "info@demo.onebase.local", "website": "demo.onebase.local",
        "signerName": "А. Каримов", "signerTitle": "Директор", "logo": None, "accentColor": "#007AFF",
        "vatPercent": 12, "marginPercent": 35, "dutyPercent": 10, "roundTo": 1000,
        "paymentTerms": "50% предоплата, 50% перед отгрузкой", "deliveryTime": "8–10 недель", "deliveryTerms": "DAP Ташкент",
        "validDays": 14, "warranty": "12 месяцев с даты пусконаладки",
    }, who="saleshead")
    print("  реквизиты КП заполнены (вымышленные)")


# Каталог склада: артикул, название, категория, ед., минимум, приход, цена за ед. (сум).
ITEMS = [
    ("CL-15-01", "Клипса алюминиевая 15-01, упак. 10 000 шт", "components", "шт", 20, 60, 1_150_000),
    ("CL-18-11", "Клипса алюминиевая 18-11, упак. 8 000 шт", "components", "шт", 15, 8, 1_320_000),
    ("LP-120", "Петля подвесная 120 мм, бобина 3 000 шт", "components", "шт", 10, 35, 410_000),
    ("LP-160", "Петля подвесная 160 мм, бобина 2 500 шт", "components", "шт", 10, 0, 450_000),
    ("SP-KN-40", "Нож куттера 40 л, комплект 6 шт", "spare_parts", "шт", 2, 5, 6_800_000),
    ("SP-GS-12", "Уплотнитель шприца, d=12 мм", "spare_parts", "шт", 10, 24, 95_000),
    ("SP-BR-62", "Подшипник 6205-2RS", "spare_parts", "шт", 8, 3, 120_000),
    ("SP-PS-01", "Поршень дозатора, сталь", "spare_parts", "шт", 2, 4, 3_400_000),
    ("SP-SN-05", "Датчик положения индуктивный", "spare_parts", "шт", 4, 6, 780_000),
    ("TL-SET-1", "Набор инструмента сервисного инженера", "tools", "шт", 0, 2, 2_900_000),
    ("ST-A4", "Бумага А4, пачка 500 листов", "stationery", "шт", 20, 40, 52_000),
    ("HH-GL-01", "Перчатки нитриловые, уп. 100 шт", "household", "шт", 10, 12, 85_000),
]


def seed_stock(out: Path):
    cats = {c["code"]: c["id"] for c in call("GET", "/api/procurement/categories")}
    stock = call("GET", "/api/procurement/stock", who="storekeeper") or {}
    rows = stock.get("items") or stock.get("rows") or []
    have = {r.get("sku") for r in rows}
    ids = {r.get("sku"): (r.get("itemId") or r.get("id")) for r in rows}
    for sku, name, cat, unit, mn, qty, price in ITEMS:
        if sku in have:
            continue
        r = call("POST", "/api/procurement/items", {"sku": sku, "name": name, "categoryId": cats[cat], "unitCode": unit, "barcode": None,
                                                    "description": None, "minQty": mn}, who="storekeeper")
        ids[sku] = r["id"]
        print(f"  + позиция {sku}")
    lines = [{"itemId": ids[sku], "quantity": qty, "unitCost": price} for sku, _, _, _, _, qty, price in ITEMS if qty > 0 and sku not in have]
    if lines:
        call("POST", "/api/procurement/stock/receipt", {"lines": lines, "comment": "Начальные остатки (демо)", "reference": "НАК-0001",
                                                        "clientKey": None}, who="storekeeper")
        print(f"  приход: {len(lines)} позиций")
    (out / "items.json").write_text(json.dumps(ids, ensure_ascii=False, indent=1))


CLIENTS = [
    # ключ, название, юр. название, ИНН (вымышленный), сегмент, регион, источник, менеджер, направления, отсрочка
    ("mdvor", "Мясной двор", "ООО «Мясной двор»", "309000101", "Мясокомбинат", "г. Ташкент", "Выставка", "equipment",
     ["Оборудование", "Клипсы и петли", "Сервис"], 30),
    ("ksam", "Колбасный цех Самарканд", "ЧП «Колбасный цех Самарканд»", "309000102", "Колбасный цех", "Самаркандская обл.", "Рекомендация", "clips",
     ["Клипсы и петли", "Запчасти"], 14),
    ("fpg", "Фуд Продакт Групп", "ООО «Фуд Продакт Групп»", "309000103", "Мясокомбинат", "Ташкентская обл.", "Сайт", "equipment",
     ["Оборудование", "Запчасти"], 45),
    ("dplus", "Деликатес Плюс", "ООО «Деликатес Плюс»", "309000104", "Колбасный цех", "Бухарская обл.", "Входящий звонок", "parts",
     ["Запчасти", "Сервис"], 30),
    ("amf", "Агро Мит Фергана", "ООО «Агро Мит Фергана»", "309000105", "Птицефабрика", "Ферганская обл.", "Холодный звонок", "saleshead",
     ["Оборудование"], 0),
    ("hfs", "Халяль Фуд Сервис", "ООО «Халяль Фуд Сервис»", "309000106", "Розница и HoReCa", "Наманганская обл.", "Повторное обращение", "clips",
     ["Клипсы и петли"], 14),
]

CONTACTS = {
    "mdvor": [("Анвар Саидов", "Главный технолог", "+998 90 000-11-01", True), ("Зарина Халилова", "Бухгалтер", "+998 90 000-11-02", False)],
    "ksam": [("Бекзод Тураев", "Владелец", "+998 91 000-22-01", True)],
    "fpg": [("Ирина Павлова", "Директор по производству", "+998 93 000-33-01", True), ("Улугбек Ахмедов", "Главный механик", "+998 93 000-33-02", False)],
    "dplus": [("Фаррух Нуриев", "Главный инженер", "+998 94 000-44-01", True)],
    "amf": [("Мансур Юлдашев", "Генеральный директор", "+998 95 000-55-01", True)],
    "hfs": [("Нодира Расулова", "Менеджер по закупкам", "+998 97 000-66-01", True)],
}


def seed_crm(out: Path):
    form = call("GET", "/api/crm/form", who="saleshead")
    dic = {}
    for x in form["dictionary"]:
        dic.setdefault(x["kind"], {})[x["name"]] = x["id"]
    users = {u["login"]: u["id"] for u in call("GET", "/api/users")["users"]}
    mgr = lambda key: users[f"demo.{key}"]
    existing = {c["name"]: c["id"] for c in (call("GET", "/api/crm/clients?pageSize=100", who="saleshead") or {}).get("items", [])}
    cid = {}
    for key, name, legal, inn, seg, reg, src, m, dirs, pay in CLIENTS:
        if name in existing:
            cid[key] = existing[name]
            continue
        cid[key] = call("POST", "/api/crm/clients", {
            "name": name, "legalName": legal, "inn": inn, "status": "Lead", "segmentId": dic["segment"][seg], "regionId": dic["region"][reg],
            "sourceId": dic["source"][src], "managerId": mgr(m), "phone": CONTACTS[key][0][2], "email": f"{key}@example.uz",
            "address": f"{reg}, ул. Демонстрационная, {len(name)}", "website": None, "clipSupplier": None, "clipSizes": None,
            "notes": "Демо-клиент для руководства.", "directionIds": [dic["direction"][x] for x in dirs], "paymentTermDays": pay or None,
        }, who="saleshead")["id"]
        for cname, pos, phone, primary in CONTACTS[key]:
            call("POST", f"/api/crm/clients/{cid[key]}/contacts", {"name": cname, "position": pos, "phone": phone, "email": None, "notes": None,
                                                                    "isPrimary": primary}, who="saleshead")
        print(f"  + клиент {name}")
    (out / "clients.json").write_text(json.dumps(cid, ensure_ascii=False, indent=1))
    if (out / "deals.json").exists():
        return
    man = dic["manufacturer"]
    eq = {}
    # Оборудование клиентов: гарантия действует / истекает / закончилась.
    for key, k2, mf, model, serial, year, inst, warr, last in [
        ("mdvor", "mdvor-clip", "ТехноКлип", "Клипсатор КА-300", "TK300-1187", 2023, d(-640), d(90), d(-75)),
        ("mdvor", "mdvor-fill", "REX", "Шприц вакуумный RVF-500 (демо)", "RX-55021", 2021, d(-1500), d(-400), d(-200)),
        ("dplus", "dplus-cut", "ULMA", "Куттер 40 л (демо)", "UL-40-3390", 2024, d(-300), d(400), d(-30)),
        ("ksam", "ksam-clip", "ТехноКлип", "Клипсатор КА-200", "TK200-0731", 2022, d(-900), d(-170), d(-120)),
    ]:
        eq[k2] = call("POST", "/api/crm/equipment", {"clientId": cid[key], "manufacturerId": man[mf], "model": model, "serialNumber": serial,
                                                     "year": year, "installedOn": inst, "warrantyUntil": warr, "lastServiceOn": last, "dealId": None,
                                                     "inUse": True, "notes": None}, who="saleshead")["id"]
    deals = {}
    D = dic["direction"]

    def deal(k, client, title, direction, manuf, amount, cur, m, close, stage=None, who="saleshead", **extra):
        body = {"clientId": cid[client], "title": title, "directionId": D[direction], "manufacturerId": man.get(manuf) if manuf else None,
                "stage": "Lead", "probability": None, "amount": amount, "currency": cur, "commissionPercent": None, "exchangeRate": None,
                "managerId": mgr(m), "expectedCloseDate": close, "contractDate": None, "contractNumber": None, "prepaymentDate": None,
                "shipmentDate": None, "installationDate": None, "revenueMonth": None, "lossReasonId": None, "lossComment": None,
                "notes": None}
        body.update(extra)
        deals[k] = call("POST", "/api/crm/deals", body, who=who)["id"]
        if stage:
            call("POST", f"/api/crm/deals/{deals[k]}/stage", {"stage": stage, **({"lossReasonId": dic["lossReason"]["Цена"],
                                                                                   "lossComment": "Выбрали более дешёвый вариант"} if stage == "Lost" else {})}, who=who)

    deal("fpg-line", "fpg", "Линия наполнения и клипсования", "Оборудование", "REX", 186000, "EUR", "equipment", d(45), "Negotiation")
    deal("amf-cut", "amf", "Куттер 120 л для птицефабрики", "Оборудование", "ULMA", 74000, "EUR", "saleshead", d(60), "Proposal")
    deal("mdvor-clip", "mdvor", "Второй клипсатор КА-300", "Оборудование", "ТехноКлип", 38500, "EUR", "equipment", d(20), "Contract",
         contractNumber="Д-2026/118", contractDate=d(-6))
    deal("dplus-parts", "dplus", "Комплект ножей и уплотнителей", "Запчасти", None, 52_000_000, "UZS", "parts", d(10), "Qualification")
    deal("ksam-clips", "ksam", "Годовой объём клипс 2027", "Клипсы и петли", None, 240_000_000, "UZS", "clips", d(30), "Lead")
    deal("hfs-loop", "hfs", "Петли 160 мм — пробная партия", "Клипсы и петли", None, 9_000_000, "UZS", "clips", d(-12), "Lost")
    # График оплат по договору: предоплата оплачена, остаток — по сроку.
    call("POST", f"/api/crm/deals/{deals['mdvor-clip']}/payments", {"dueDate": d(-3), "amount": 19250, "paidOn": d(-2), "paidAmount": 19250,
                                                                    "note": "Предоплата 50%"}, who="equipment")
    call("POST", f"/api/crm/deals/{deals['mdvor-clip']}/payments", {"dueDate": d(25), "amount": 19250, "paidOn": None, "paidAmount": None,
                                                                    "note": "Перед отгрузкой"}, who="equipment")
    (out / "deals.json").write_text(json.dumps(deals, ensure_ascii=False, indent=1))
    (out / "equipment.json").write_text(json.dumps(eq, ensure_ascii=False, indent=1))
    # Контакты с клиентами: просроченный, сегодняшний и будущий следующий шаг.
    for client, dl, kind, date_, summary, nxt, due, who in [
        ("fpg", "fpg-line", "Meeting", d(-9), "Обсудили спецификацию линии и сроки поставки.", "Отправить обновлённое КП", d(-2), "equipment"),
        ("amf", "amf-cut", "Call", d(-1), "Клиент запросил вариант с меньшим объёмом чаши.", "Подготовить сравнение 80 и 120 л", d(0), "saleshead"),
        ("ksam", "ksam-clips", "Visit", d(-4), "Посетили цех, проверили расход клипс за квартал.", "Согласовать годовой график отгрузок", d(5), "clips"),
        ("mdvor", "mdvor-clip", "Email", d(-6), "Подписан договор, выставлен счёт на предоплату.", "Заказать клипсатор у производителя", d(2), "equipment"),
    ]:
        call("POST", "/api/crm/activities", {"clientId": cid[client], "dealId": deals[dl], "kind": kind, "date": date_, "summary": summary,
                                             "nextStep": nxt, "nextStepDue": due}, who=who)
    print(f"  сделок: {len(deals)}, оборудования: {len(eq)}, контактов: 4")


# Папка демо-окружения: токены, пароли, файлы. Задаётся переменной ONEBASE_MANUAL_DEMO (как и для tools/shoot.mjs).
DEMO_DIR = Path(os.environ.get("ONEBASE_MANUAL_DEMO") or Path(tempfile.gettempdir()) / "onebase-manual-demo")


# Адрес демо-API: ONEBASE_MANUAL_API (если порт 5180 занят), по умолчанию http://localhost:5180.
DEFAULT_API = os.environ.get("ONEBASE_MANUAL_API") or "http://localhost:5180"


def init(api: str = DEFAULT_API, out: Path = DEMO_DIR) -> Path:
    """Для скриптов модулей (seed_<модуль>.py): адрес API и токены демо-сотрудников из out/tokens (ключи — как в STAFF, плюс admin)."""
    global API
    if urlparse(api).hostname not in ("localhost", "127.0.0.1"):
        sys.exit("Только локальная демо-база: API должен быть localhost.")
    API = api.rstrip("/")
    for f in (out / "tokens").glob("*"):
        TOKENS[f.name] = f.read_text().strip()
    return out


def main():
    global API
    ap = argparse.ArgumentParser()
    ap.add_argument("--api", default=DEFAULT_API)
    ap.add_argument("--admin-token", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--step", default="all")
    a = ap.parse_args()
    if urlparse(a.api).hostname not in ("localhost", "127.0.0.1"):
        sys.exit("Только локальная демо-база: --api должен быть localhost.")
    API = a.api.rstrip("/")
    TOKENS["admin"] = Path(a.admin_token).read_text().strip()
    out = Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    for f in (out / "tokens").glob("*"):
        if f.name != "admin":
            TOKENS[f.name] = f.read_text().strip()
    steps = {"users": seed_users, "rates": seed_rates, "quotes": seed_quote_settings, "stock": seed_stock, "crm": seed_crm}
    for name, fn in steps.items():
        if a.step in ("all", name):
            print(f"[{name}]")
            fn(out)


if __name__ == "__main__":
    main()
