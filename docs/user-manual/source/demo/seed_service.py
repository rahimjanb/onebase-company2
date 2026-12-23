#!/usr/bin/env python3
"""Демо-данные модуля «Сервис» для руководства — ТОЛЬКО для локальной пустой демо-базы.

    cd source/demo && python3 seed_service.py

Через API, как пользователи интерфейса:
- интервалы планового ТО у оборудования клиентов (руководитель сервиса);
- три заявки в разных статусах:
  A. «Деликатес Плюс», куттер — гарантия, авария, просрочена: выезд, диагноз, нож со склада в резерве, мотор-редуктор (новый артикул)
     ушёл в снабжение → «Ожидает инвойс»;
  B. «Мясной двор», клипсатор КА-300 — консультация без инженера → «Новая» (принял менеджер по оборудованию);
  C. «Колбасный цех Самарканд», клипсатор КА-200 — платный ремонт: выезд руководителя сервиса, диагноз, датчик в резерве, КП выставлено
     → «Ожидает согласования КП».
Ещё две заявки создаются через интерфейс в шагах скриншотов (source/screens/service.json): плановое ТО из «Плановое ТО» и сквозная
заявка «Мясной двор» (шприц) — от создания до закрытия и приёма наличных в кассу.

Повторный запуск ничего не задваивает: заявка ищется по сути обращения, каждый шаг выполняется, только если его ещё нет.
"""
from __future__ import annotations

import json
import uuid
from urllib.parse import urlencode

import seed_demo as S

OUT = S.init()
d = S.d

clients = json.loads((OUT / "clients.json").read_text())
equipment = json.loads((OUT / "equipment.json").read_text())
items = json.loads((OUT / "items.json").read_text())


def options():
    return S.call("GET", "/api/service/options", who="servicehead")


ENG = {e["name"]: e["id"] for e in options()["engineers"]}
SARDOR, BAKHTIYOR = ENG["Сардор Алиев"], ENG["Бахтиёр Назаров"]


def find_ticket(title: str):
    page = S.call("GET", "/api/service/tickets?" + urlencode({"q": title, "status": "all", "pageSize": 50}), who="servicehead")
    for r in page["items"]:
        if r["title"] == title:
            return r["id"]
    return None


def card(tid: str, who="servicehead"):
    return S.call("GET", f"/api/service/tickets/{tid}", who=who)


def ticket(title: str, who: str, **body):
    tid = find_ticket(title)
    if tid:
        return tid, False
    base = {"clientId": None, "equipmentId": None, "dealId": None, "kind": "Repair", "priority": "Normal", "status": None, "title": title,
            "description": None, "contact": None, "openedOn": d(0), "dueDate": None, "plannedOn": None, "engineerId": None, "billable": None,
            "resolution": None}
    base.update(body)
    tid = S.call("POST", "/api/service/tickets", base, who=who)["id"]
    print(f"  + заявка «{title}»")
    return tid, True


def visit(tid: str, who: str, **body):
    if card(tid)["visits"]:
        return
    base = {"date": d(0), "engineerId": None, "hours": None, "laborAmount": None, "expenses": None, "summary": None, "status": "Done",
            "visitFee": None, "diagnosticsFee": None}
    base.update(body)
    S.call("POST", f"/api/service/tickets/{tid}/visits", base, who=who)
    print("    выезд")


def diagnosis(tid: str, who: str, **body):
    c = card(tid)
    if (c.get("details") or {}).get("diagnosedAt"):
        return
    S.call("PUT", f"/api/service/tickets/{tid}/diagnosis", body, who=who)
    print("    диагноз")


def parts(tid: str, who: str, lines: list[dict]):
    if card(tid)["partLines"]:
        return
    for ln in lines:
        S.call("POST", f"/api/service/tickets/{tid}/parts", {"itemId": None, "price": None, "amount": None, "stockItemId": None, "article": None, **ln}, who=who)
    print(f"    запчастей: {len(lines)}")


def supply(tid: str, who: str):
    c = card(tid)
    if not any(p.get("stockItemId") and not p.get("requestId") and not p.get("cancelled") for p in c["partLines"]):
        return
    S.call("POST", f"/api/service/tickets/{tid}/parts/supply", {"clientKey": str(uuid.uuid4())}, who=who)
    print("    на склад и в снабжение")


def set_interval(eq_key: str, months: int):
    S.call("PUT", f"/api/service/plan/{equipment[eq_key]}/interval", {"months": months}, who="servicehead")


# ---------------------------------------------------------------- интервалы ТО
# КА-200: последний сервис 120 дней назад, интервал 3 мес. → ТО просрочено; КА-300: 75 дней назад, 3 мес. → ТО скоро;
# шприц RVF-500: 200 дней назад, 6 мес. → просрочено (после сквозной заявки — «В графике»); у куттера интервал не задаётся.
plan = {r["equipmentId"]: r for r in S.call("GET", "/api/service/plan", who="servicehead")["rows"]}
for key, months in (("ksam-clip", 3), ("mdvor-clip", 3), ("mdvor-fill", 6)):
    if plan.get(equipment[key], {}).get("intervalMonths") != months:
        set_interval(key, months)
        print(f"  интервал ТО {key}: {months} мес.")

# ---------------------------------------------------------------- A. Гарантия, авария: часть со склада, часть — в снабжение
a, _ = ticket("Куттер не запускается, гудит мотор", "servicehead", clientId=clients["dplus"], equipmentId=equipment["dplus-cut"], kind="Warranty",
              priority="Urgent", openedOn=d(-2), dueDate=d(-1), engineerId=SARDOR, contact="Фаррух Нуриев, +998 94 000-44-01",
              description="При пуске чаша не вращается, мотор гудит и отключается по защите. Линия стоит.")
visit(a, "engineer", date=d(-1), engineerId=SARDOR, hours=4, expenses=350000,
      summary="Осмотр привода чаши, замер тока двигателя. Мотор-редуктор заклинило, ножи затуплены.")
diagnosis(a, "engineer", diagnosis="Вышел из строя мотор-редуктор привода чаши; комплект ножей изношен.",
          requiredWork="Замена мотор-редуктора и комплекта ножей, проверка защиты.", warranty=True)
parts(a, "engineer", [
    {"stockItemId": items["SP-KN-40"], "name": "Нож куттера 40 л, комплект 6 шт", "quantity": 1},
    {"article": "SP-MR-40", "name": "Мотор-редуктор привода чаши куттера 40 л", "quantity": 1},
])
supply(a, "engineer")

# ---------------------------------------------------------------- B. Консультация без инженера — «Новая»
b, _ = ticket("Настроить шаг клипсования под новую оболочку", "equipment", clientId=clients["mdvor"], equipmentId=equipment["mdvor-clip"],
              kind="Consultation", priority="Low", openedOn=d(-1), dueDate=d(6), contact="Анвар Саидов, главный технолог",
              description="Переходят на полиамидную оболочку 60 мм — нужна консультация по настройке шага и усилия клипсования.")

# ---------------------------------------------------------------- C. Платный ремонт: КП выставлено клиенту
c, _ = ticket("Клипсатор не режет петлю", "servicehead", clientId=clients["ksam"], equipmentId=equipment["ksam-clip"], priority="High",
              openedOn=d(-4), dueDate=d(5), engineerId=BAKHTIYOR, contact="Бекзод Тураев, +998 91 000-22-01",
              description="Петля не отрезается, клипса ставится через раз.")
visit(c, "servicehead", date=d(-2), engineerId=BAKHTIYOR, hours=3, visitFee=400000, diagnosticsFee=250000, expenses=420000,
      summary="Диагностика узла отреза петли и датчика положения ножа.")
diagnosis(c, "servicehead", diagnosis="Неисправен датчик положения ножа — нож не доходит до нижней точки.",
          requiredWork="Замена датчика положения, регулировка хода ножа.", warranty=False, repairPrice=450000)
parts(c, "servicehead", [{"stockItemId": items["SP-SN-05"], "name": "Датчик положения индуктивный", "quantity": 1}])
supply(c, "servicehead")
cc = card(c)
if not any(q.get("active") for q in cc.get("quotes") or []):
    S.call("POST", f"/api/service/tickets/{c}/quote", {"prepaymentPercent": 100}, who="servicehead")
    print("    КП собрано")
cc = card(c)
active = [q for q in cc.get("quotes") or [] if q.get("active")]
if active and active[-1]["status"] == "Draft":
    S.call("POST", f"/api/service/tickets/{c}/quote/status", {"status": "Sent", "reason": None}, who="servicehead")
    print("    КП выставлено клиенту")

for key, tid in (("A", a), ("B", b), ("C", c)):
    x = card(tid)
    print(f"  {key}: № {x['ticket']['number']} · {x['ticket']['status']} · {x['ticket']['title']}")
(OUT / "service-tickets.json").write_text(json.dumps({"A": a, "B": b, "C": c}, ensure_ascii=False, indent=1))
