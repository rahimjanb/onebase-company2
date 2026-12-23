#!/usr/bin/env python3
"""Демо-данные глав «Задачи и «Мой день»», «Управление», «Отделы и файлы» — ТОЛЬКО для локальной демо-базы.

    cd source/demo && python3 seed_work.py [--step heads|tasks|issues|files|all]

Всё вымышленное: проекты, задачи, вопросы руководства, папки и маленькие файлы (txt, pdf, xlsx создаются тут же, в папке
DEMO_DIR/work-files). Повторный запуск ничего не задваивает: задачи, проекты, вопросы и папки ищутся по названию, файлы — по имени
в папке (тот же файл не загружается второй раз).

Просроченные задачи: срок в прошлом сервер не принимает, поэтому им ставится срок «сегодня» со временем через пару минут —
через несколько минут они становятся просроченными (назавтра — просроченными по дате).
"""
from __future__ import annotations

import argparse
import io
import json
import time
import urllib.error
import urllib.request
import uuid
from datetime import datetime, timedelta
from pathlib import Path

import seed_demo as S

OUT = S.init()
FILES_DIR = OUT / "work-files"


def users() -> dict[str, str]:
    """Ключ демо-сотрудника (как в STAFF) → id пользователя."""
    rows = S.call("GET", "/api/users", who="admin")["users"]
    by_login = {u["login"]: u["id"] for u in rows}
    out = {key: by_login[f"demo.{key}"] for key, *_ in S.STAFF if f"demo.{key}" in by_login}
    return out


# ---------------------------------------------------------------- руководители отделов
HEADS = {"sales": "saleshead", "service": "servicehead"}


def seed_heads(U):
    current = {h["code"]: h["heads"] for h in S.call("GET", "/api/work/heads", who="admin")}
    for code, key in HEADS.items():
        if current.get(code):
            continue  # руководителя уже назначили (другой помощник или координатор) — не трогаем
        S.call("PUT", f"/api/work/departments/{code}/heads", {"userIds": [U[key]]}, who="admin")
        print(f"  руководитель отдела {code}: demo.{key}")


# ---------------------------------------------------------------- проекты и задачи
PROJECTS = [
    # название, описание, отдел, кто создаёт, участники [(ключ, PM)]
    ("Линия для «Фуд Продакт Групп»",
     "Поставка и пусконаладка линии наполнения и клипсования: КП, договор, сроки монтажа, обучение персонала клиента.",
     "sales", "saleshead", [("equipment", True), ("saleshead", False), ("parts", False), ("engineer", False)]),
    ("Выставка «Агро-2027»",
     "Участие в отраслевой выставке в марте 2027: стенд, каталоги, приглашения клиентам.",
     "marketing", "director", [("marketing", True), ("employee", False), ("saleshead", False)]),
]

PRIO = {"low": "Low", "mid": "Medium", "high": "High", "crit": "Urgent"}

# Задачи. due — дней от сегодня (число), "late" — сегодня через пару минут (станет просроченной), None — без срока.
# state: new | work | review | done | archived; block — причина блокировки; check — [(пункт, выполнен)].
TASKS = [
    dict(t="Подготовить КП на линию наполнения для «Фуд Продакт Групп»", dep="sales", prj=0, by="saleshead", to="equipment", p="high",
         start=-2, due=3, state="work",
         d="Клиент ждёт обновлённое КП после встречи. Учесть вариант со шприцем меньшей производительности.",
         check=[("Уточнить производительность линии", True), ("Запросить цену у производителя", True),
                ("Рассчитать доставку и растаможку", True), ("Согласовать скидку с руководителем", False), ("Отправить КП клиенту", False)],
         comments=[("saleshead", "@Тимур Рахимов, добавь в КП второй вариант — со шприцем RVF-300, клиент спрашивал на встрече.", ["equipment"]),
                   ("equipment", "Добавил. Цену производителя на RVF-300 жду до завтра.", [])],
         attach="Спецификация линии (демо).pdf"),
    dict(t="Согласовать годовой график отгрузок клипс с «Колбасный цех Самарканд»", dep="sales", by="saleshead", to="clips", p="mid",
         due=2, state="review", result="График на 2027 год согласован с владельцем цеха, отправлен на подпись.",
         d="Помесячные объёмы клипс 15-01 и 18-11 на 2027 год, отгрузка — первая неделя месяца."),
    dict(t="Подготовить сравнение куттеров 80 и 120 л для «Агро Мит Фергана»", dep="sales", by="director", to="saleshead", p="crit",
         due="late", state="work", d="Клиент просил сравнение по цене, производительности и площади до конца дня."),
    dict(t="Выставить «Мясной двор» счёт на предоплату по договору Д-2026/118", dep="sales", by="saleshead", to="equipment", p="mid",
         due=1, state="done", result="Счёт выставлен, предоплата 50 % получена."),
    dict(t="Согласовать с клиентом сроки пусконаладки линии", dep="sales", prj=0, by="equipment", to="engineer", p="mid",
         start=7, due=14, state="new", d="Предложить клиенту две недели на выбор, учесть график сервисной службы."),
    dict(t="Плановое ТО клипсатора КА-300 у «Мясной двор»", dep="service", by="servicehead", to="engineer", p="mid",
         due=5, state="new", d="Серийный номер TK300-1187. Проверить привод, заменить уплотнители, записать наработку."),
    dict(t="Заменить уплотнитель шприца у «Деликатес Плюс»", dep="service", by="servicehead", to="engineer", p="high",
         due=1, state="work", block="Ждём уплотнитель d=12 мм — на складе нет, заказан у поставщика.",
         d="Шприц теряет вакуум. Нужен уплотнитель SP-GS-12, 2 шт."),
    dict(t="Обновить памятку по чистке куттера для клиентов", dep="service", by="servicehead", to="engineer", p="low",
         due=4, state="archived", result="Памятка обновлена и выложена в «Файлы → Сервис → Документы»."),
    dict(t="Запросить у поставщика цену на ножи куттера 40 л", dep="supply", by="storekeeper", to="supply", p="high",
         due="late", state="work", d="Остаток SP-KN-40 — 5 комплектов, нужно пополнение до конца месяца."),
    dict(t="Провести инвентаризацию запчастей на «Центральный склад»", dep="supply", by="supply", to="storekeeper", p="mid",
         due=7, state="work",
         check=[("Подшипники и уплотнители", True), ("Ножи и поршни", True), ("Датчики", False), ("Сверить с учётом и записать расхождения", False)]),
    dict(t="Сверить оплаты по договору Д-2026/118 «Мясной двор»", dep="finance", by="finance", to="accountant", p="mid",
         due=4, state="work", d="Предоплата 50 % получена, остаток — перед отгрузкой. Сверить с банком и графиком в сделке."),
    dict(t="Заказать печать каталогов для выставки «Агро-2027»", dep="marketing", prj=1, by="marketing", to="employee", p="high",
         due=2, state="work",
         check=[("Согласовать макет с отделом продаж", True), ("Получить три цены от типографий", False), ("Оформить заказ на 500 экз.", False)]),
    dict(t="Забронировать стенд на выставке «Агро-2027»", dep="marketing", prj=1, by="marketing", to="employee", p="mid",
         due=10, state="new", d="Стенд 6×3 м в павильоне пищевого оборудования."),
    dict(t="Обновить прайс-лист на сайте", dep="marketing", by="marketing", to="employee", p="mid", due="late", state="new",
         d="Новые цены на клипсы и петли с 1 января."),
    dict(t="Разослать клиентам новогодние поздравления", dep="marketing", by="marketing", to="employee", p="low",
         due=1, state="done", result="Поздравления отправлены 6 клиентам."),
]


def all_tasks():
    rows, page = [], 1
    while True:
        r = S.call("GET", f"/api/work/tasks?scope=all&pageSize=100&page={page}", who="admin")
        rows += r["items"]
        if len(rows) >= r["total"] or not r["items"]:
            break
        page += 1
    arch = S.call("GET", "/api/work/tasks?scope=archive&pageSize=100", who="admin")["items"]
    return {t["title"]: t for t in rows + arch}


def status(task_id, st, who, result=None, comment=None):
    S.call("POST", f"/api/work/tasks/{task_id}/status", {"status": st, "result": result, "comment": comment}, who=who)


def seed_tasks(U):
    projects = {p["name"]: p["id"] for p in S.call("GET", "/api/work/projects", who="admin")}
    pid = []
    for name, desc, dep, by, members in PROJECTS:
        if name not in projects:
            projects[name] = S.call("POST", "/api/work/projects", {
                "name": name, "description": desc, "department": dep, "archived": False,
                "members": [{"userId": U[k], "isManager": pm} for k, pm in members]}, who=by)["id"]
            print(f"  + проект {name}")
        pid.append(projects[name])
    (OUT / "work-projects.json").write_text(json.dumps(dict(zip([p[0] for p in PROJECTS], pid)), ensure_ascii=False, indent=1))

    have = all_tasks()
    ids = {}
    soon = (datetime.now() + timedelta(minutes=3)).strftime("%H:%M:00")
    for x in TASKS:
        if x["t"] in have:
            ids[x["t"]] = tid = have[x["t"]]["id"]
            # Вложение могло не загрузиться в прошлый раз (хранилище было недоступно) — догружаем.
            if x.get("attach") and not S.call("GET", f"/api/work/tasks/{tid}", who=x["to"]).get("attachments"):
                upload(f"/api/work/tasks/{tid}/attachments", "file", [FILES_DIR / x["attach"]], who=x["to"])
                print(f"  + вложение к задаче {x['t']}")
            continue
        due = x.get("due")
        body = {"department": x["dep"], "title": x["t"], "description": x.get("d"), "assigneeId": U[x["to"]], "priority": PRIO[x["p"]],
                "dueDate": S.d(0) if due == "late" else (S.d(due) if isinstance(due, int) else None),
                "dueTime": soon if due == "late" else None,
                "startDate": S.d(x["start"]) if "start" in x else None,
                "projectId": pid[x["prj"]] if "prj" in x else None}
        tid = S.call("POST", "/api/work/tasks", body, who=x["by"])["id"]
        ids[x["t"]] = tid
        for title, _ in x.get("check", []):
            S.call("POST", f"/api/work/tasks/{tid}/checklist", {"title": title}, who=x["by"])
        detail = S.call("GET", f"/api/work/tasks/{tid}", who=x["to"])
        items = detail.get("checklist") or []
        st = x["state"]
        if st != "new":
            status(tid, "InProgress", x["to"])
        for (title, done), item in zip(x.get("check", []), items):
            if done:
                S.call("PUT", f"/api/work/tasks/{tid}/checklist/{item['id']}", {"title": None, "done": True}, who=x["to"])
        for who, text, mentions in x.get("comments", []):
            S.call("POST", f"/api/work/tasks/{tid}/comments", {"text": text, "mentions": [U[m] for m in mentions]}, who=who)
        if x.get("attach"):
            try:
                upload(f"/api/work/tasks/{tid}/attachments", "file", [FILES_DIR / x["attach"]], who=x["to"])
            except urllib.error.HTTPError as e:
                print(f"  ! вложение к задаче не загрузилось ({e.code}) — хранилище файлов демо-среды недоступно")
        if st in ("review", "done", "archived"):
            status(tid, "Review", x["to"], result=x.get("result"))
        if st in ("done", "archived"):
            status(tid, "Done", x["by"], result=x.get("result"))
        if st == "archived":
            S.call("POST", f"/api/work/tasks/{tid}/archive", {}, who=x["by"])
        if x.get("block"):
            S.call("POST", f"/api/work/tasks/{tid}/block", {"blocked": True, "reason": x["block"]}, who=x["to"])
        print(f"  + задача [{x['dep']}] {x['t']} — {st}")
    (OUT / "work-tasks.json").write_text(json.dumps(ids, ensure_ascii=False, indent=1))


# ---------------------------------------------------------------- вопросы руководства
ISSUES = [
    # что решить, подробности, срочность, сфера, ответственный, срок (дней), автор, состояние, решение, заметки [(кто, текст)]
    ("Купить второй куттер для демозала или взять в лизинг",
     "Демо-куттер занят на показах 3–4 дня в неделю. Сравнить покупку и лизинг на 24 месяца.", "Urgent", "Финансы", "finance", 7,
     "director", "Open", None, []),
    ("Повысить цены на клипсы с 1 февраля",
     "Производитель поднял цены на 6 %. Решить: повышаем на весь объём или только для новых договоров.", "Important", "Продажи",
     "saleshead", -3, "director", "InProgress", None,
     [("saleshead", "Собрала объёмы по ключевым клиентам: 70 % выручки по клипсам — три клиента с годовыми договорами."),
      ("director", "Для годовых договоров — без изменений до конца срока. Подготовьте расчёт для новых.")]),
    ("Нанять второго сервисного инженера",
     "Заявок на ТО стало больше на 40 %, выезды переносятся на неделю.", "Important", "Персонал", "servicehead", 20,
     "servicehead", "InProgress", None, [("servicehead", "Разместили вакансию, на этой неделе — два собеседования.")]),
    ("Сменить перевозчика для поставок из Европы",
     "Текущий перевозчик дважды сорвал сроки доставки.", "Urgent", "ВЭД и логистика", "supply", -10, "director", "Decided",
     "Перешли на перевозчика «Демо Логистик» с 1 декабря: доставка 18 дней вместо 25, ставка та же.",
     [("supply", "Получили три предложения, лучшее — «Демо Логистик».")]),
    ("Открыть склад запчастей в Самарканде",
     "Клиенты области ждут запчасти 2–3 дня.", "Later", "Склад и закупки", "storekeeper", None, "saleshead", "Dropped",
     "Объём заказов в регионе пока мал — вернёмся к вопросу в III квартале.", []),
    ("Отсрочка платежа для новых клиентов — не больше 14 дней",
     "Сейчас менеджеры дают до 45 дней без согласования.", "Later", "Финансы", "finance", 30, "finance", "Open", None, []),
]


def seed_issues(U):
    have = {i["title"]: i for i in S.call("GET", "/api/manage/issues?status=all&pageSize=200", who="director")["items"]}
    for title, details, urg, area, owner, due, by, st, decision, notes in ISSUES:
        if title in have:
            continue
        body = {"title": title, "details": details, "urgency": urg, "area": area, "ownerId": U[owner],
                "dueDate": S.d(due) if due is not None else None}
        iid = S.call("POST", "/api/manage/issues", body, who=by)["id"]
        for who, text in notes:
            S.call("POST", f"/api/manage/issues/{iid}/notes", {"text": text}, who=who)
        if st != "Open":
            S.call("PUT", f"/api/manage/issues/{iid}", {**body, "status": st, "decision": decision}, who=by)
        print(f"  + вопрос «{title}» — {st}")


# ---------------------------------------------------------------- файлы
def demo_files():
    """Маленькие вымышленные файлы: txt, pdf (из картинки с текстом), xlsx."""
    from openpyxl import Workbook
    from PIL import Image, ImageDraw, ImageFont

    FILES_DIR.mkdir(parents=True, exist_ok=True)
    font = "/System/Library/Fonts/Supplemental/Arial.ttf"

    def pdf(name, title, lines):
        p = FILES_DIR / name
        if p.exists():
            return
        img = Image.new("RGB", (1240, 1754), "white")
        dr = ImageDraw.Draw(img)
        dr.text((100, 110), "OneBase — демонстрационный документ", fill="#888888", font=ImageFont.truetype(font, 26))
        dr.text((100, 170), title, fill="black", font=ImageFont.truetype(font, 46))
        y = 280
        for line in lines:
            dr.text((100, y), line, fill="#222222", font=ImageFont.truetype(font, 30))
            y += 56
        img.save(p, "PDF", resolution=150)

    def xlsx(name, header, rows, version=None):
        p = FILES_DIR / name
        if p.exists():
            return
        wb = Workbook()
        ws = wb.active
        ws.append(header)
        for r in rows:
            ws.append(r)
        wb.save(p)

    def txt(name, text):
        p = FILES_DIR / name
        if not p.exists():
            p.write_text(text, encoding="utf-8")

    pdf("Спецификация линии (демо).pdf", "Спецификация линии наполнения", [
        "Шприц вакуумный — 1 шт.", "Клипсатор автоматический КА-300 — 1 шт.", "Конвейер отвода — 1 шт.",
        "Производительность: до 1 200 кг/ч.", "Все данные вымышлены."])
    pdf("Регламент планового ТО клипсаторов (демо).pdf", "Регламент планового ТО", [
        "1. Проверить привод и пневматику.", "2. Заменить уплотнители по графику.", "3. Записать наработку в карточку оборудования.",
        "4. Подписать акт с клиентом."])
    pdf("Шаблон договора поставки (демо).pdf", "Договор поставки (шаблон)", [
        "Поставщик: ООО «Демо Техника».", "Покупатель: ________________.", "Предмет договора: оборудование по спецификации.",
        "Оплата: 50 % предоплата, 50 % перед отгрузкой."])
    pdf("Правила внутреннего распорядка (демо).pdf", "Правила внутреннего распорядка", [
        "Рабочий день: 09:00–18:00, обед 13:00–14:00.", "Отпуск согласуется с руководителем отдела за 2 недели.",
        "Задачи и сроки ведутся в OneBase."])
    pdf("План стенда «Агро-2027» (демо).pdf", "План стенда «Агро-2027»", [
        "Площадь: 6 × 3 м.", "Зона показа: клипсатор КА-300.", "Стойка с каталогами и образцами клипс."])
    # Этот файл загружается через интерфейс в задании скриншота files-upload, а не здесь.
    pdf("Акт выполненных работ (демо).pdf", "Акт выполненных работ", [
        "Клиент: «Мясной двор».", "Работы: плановое ТО клипсатора КА-300.", "Инженер: С. Алиев.", "Замечаний нет."])
    txt("Чек-лист выезда инженера.txt", "Чек-лист выезда сервисного инженера (демо)\n\n1. Набор инструмента TL-SET-1.\n"
        "2. Запчасти по заявке.\n3. Бланк акта выполненных работ.\n4. Перчатки и спецодежда.\n")
    txt("Старый прайс (демо).txt", "Прайс-лист 2025 года — устарел.\n")
    xlsx("Прайс-лист клипсы и петли 2027 (демо).xlsx", ["Артикул", "Наименование", "Ед.", "Цена, сум"], [
        ["CL-15-01", "Клипса алюминиевая 15-01, упак. 10 000 шт", "упак.", 1_550_000],
        ["CL-18-11", "Клипса алюминиевая 18-11, упак. 8 000 шт", "упак.", 1_780_000],
        ["LP-120", "Петля подвесная 120 мм, бобина 3 000 шт", "боб.", 560_000],
        ["LP-160", "Петля подвесная 160 мм, бобина 2 500 шт", "боб.", 610_000]])
    xlsx("Отчёт сервиса ноябрь 2026 (демо).xlsx", ["Клиент", "Заявок", "Выездов", "Часов"], [
        ["Мясной двор", 3, 2, 11], ["Деликатес Плюс", 2, 2, 7], ["Колбасный цех Самарканд", 1, 1, 4]])
    xlsx("Поставщики запчастей (демо).xlsx", ["Поставщик", "Что поставляет", "Срок, дней", "Телефон"], [
        ["Демо Партс Европа", "Ножи, уплотнители", 25, "+998 90 000-70-01"], ["Демо Подшипник", "Подшипники", 7, "+998 90 000-70-02"]])
    xlsx("Телефонный справочник (демо).xlsx", ["Сотрудник", "Отдел", "Внутренний"], [
        ["Азиз Каримов", "Руководство", 100], ["Дилноза Юсупова", "Продажи", 201], ["Бахтиёр Назаров", "Сервис", 301],
        ["Нигора Хасанова", "Снабжение", 401], ["Малика Турсунова", "Финансы", 501], ["Камила Исмоилова", "Маркетинг", 601]])
    # Вторая версия отчёта сервиса — те же имя и папка, другое содержимое.
    p2 = FILES_DIR / "v2" / "Отчёт сервиса ноябрь 2026 (демо).xlsx"
    if not p2.exists():
        p2.parent.mkdir(exist_ok=True)
        from openpyxl import Workbook as WB
        wb = WB()
        ws = wb.active
        for r in [["Клиент", "Заявок", "Выездов", "Часов"], ["Мясной двор", 3, 3, 13], ["Деликатес Плюс", 2, 2, 7],
                  ["Колбасный цех Самарканд", 1, 1, 4], ["Фуд Продакт Групп", 1, 1, 3]]:
            ws.append(r)
        wb.save(p2)


def upload(path, field, files, who):
    boundary = "----onebase" + uuid.uuid4().hex
    buf = io.BytesIO()
    for f in files:
        ctype = {".pdf": "application/pdf", ".txt": "text/plain",
                 ".xlsx": "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"}.get(f.suffix, "application/octet-stream")
        buf.write(f"--{boundary}\r\nContent-Disposition: form-data; name=\"{field}\"; filename=\"{f.name}\"\r\n"
                  f"Content-Type: {ctype}\r\n\r\n".encode())
        buf.write(f.read_bytes())
        buf.write(b"\r\n")
    buf.write(f"--{boundary}--\r\n".encode())
    req = urllib.request.Request(S.API + path, data=buf.getvalue(), method="POST",
                                 headers={"Content-Type": f"multipart/form-data; boundary={boundary}", "Authorization": f"Bearer {S.TOKENS[who]}"})
    with urllib.request.urlopen(req) as r:
        raw = r.read()
        return json.loads(raw) if raw else None


def folder(fid, who):
    return S.call("GET", f"/api/files/folders/{fid}", who=who)


def subfolder(root, name, who):
    for f in root["folders"]:
        if f["name"] == name:
            return folder(f["id"], who)
    r = S.call("POST", "/api/files/folders", {"parentId": root["id"], "name": name}, who=who)
    print(f"  + папка {root['name']}/{name}")
    return folder(r["id"], who)


def put(fold, names, who):
    have = {f["name"] for f in fold["files"]}
    todo = [FILES_DIR / n for n in names if n not in have]
    if todo:
        try:
            upload(f"/api/files/folders/{fold['id']}/upload", "files", todo, who)
        except urllib.error.HTTPError as e:
            print(f"  ! {fold['name']}: файлы не загрузились ({e.code}) — хранилище файлов демо-среды недоступно")
            return False
        print(f"  + {fold['name']}: {', '.join(p.name for p in todo)}")
    return True


def seed_files(U):
    demo_files()
    # Продажи
    sales = S.call("GET", "/api/files/departments/sales", who="saleshead")
    put(subfolder(sales, "Документы", "saleshead"), ["Прайс-лист клипсы и петли 2027 (демо).xlsx", "Шаблон договора поставки (демо).pdf"], "saleshead")
    # Сервис: документы, отчёт с двумя версиями, файл в корзине
    svc = S.call("GET", "/api/files/departments/service", who="servicehead")
    docs = subfolder(svc, "Документы", "servicehead")
    put(docs, ["Регламент планового ТО клипсаторов (демо).pdf", "Чек-лист выезда инженера.txt"], "engineer")
    rep = subfolder(svc, "Отчёты", "servicehead")
    if not any(f["name"] == "Отчёт сервиса ноябрь 2026 (демо).xlsx" for f in rep["files"]) \
            and put(rep, ["Отчёт сервиса ноябрь 2026 (демо).xlsx"], "servicehead"):
        time.sleep(1)
        upload(f"/api/files/folders/{rep['id']}/upload", "files", [FILES_DIR / "v2" / "Отчёт сервиса ноябрь 2026 (демо).xlsx"], "servicehead")
        print("  + Отчёты: вторая версия отчёта сервиса")
    trash = S.call("GET", "/api/files/departments/service/trash", who="servicehead")
    trash_names = {x.get("name") for x in (trash.get("files", []) if isinstance(trash, dict) else trash)}
    if "Старый прайс (демо).txt" not in trash_names:
        arch = subfolder(svc, "Архив", "servicehead")
        if not any(f["name"] == "Старый прайс (демо).txt" for f in arch["files"]):
            put(arch, ["Старый прайс (демо).txt"], "servicehead")
            arch = folder(arch["id"], "servicehead")
        fid = next((f["id"] for f in arch["files"] if f["name"] == "Старый прайс (демо).txt"), None)
        if fid:
            S.call("DELETE", f"/api/files/{fid}", who="servicehead")
            print("  Старый прайс (демо).txt → корзина")
    # Снабжение, маркетинг
    sup = S.call("GET", "/api/files/departments/supply", who="supply")
    put(subfolder(sup, "Документы", "supply"), ["Поставщики запчастей (демо).xlsx"], "supply")
    mkt = S.call("GET", "/api/files/departments/marketing", who="marketing")
    put(subfolder(mkt, "Выставка «Агро-2027»", "marketing"), ["План стенда «Агро-2027» (демо).pdf"], "marketing")
    # Общая папка: всем отделам — просмотр, Сервису — редактирование
    shared = {f["name"]: f["id"] for f in S.call("GET", "/api/files/shared", who="admin")}
    name = "Общие документы компании"
    if name not in shared:
        shared[name] = S.call("POST", "/api/files/shared", {"name": name}, who="admin")["id"]
        print(f"  + общая папка {name}")
        deps = {d["code"]: d["id"] for d in S.call("GET", "/api/users", who="admin")["departments"]}
        for code, level in [("sales", "read"), ("service", "write"), ("supply", "read"), ("finance", "read"), ("marketing", "read")]:
            S.call("PUT", f"/api/files/shared/{shared[name]}/access", {"type": "department", "id": deps[code], "access": level}, who="admin")
    root = S.call("GET", f"/api/files/shared/{shared[name]}", who="admin")
    put(root, ["Правила внутреннего распорядка (демо).pdf", "Телефонный справочник (демо).xlsx"], "admin")
    (OUT / "work-files.json").write_text(json.dumps({"shared": shared}, ensure_ascii=False, indent=1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--step", default="all")
    a = ap.parse_args()
    U = users()
    demo_files()
    for name, fn in {"heads": seed_heads, "tasks": seed_tasks, "issues": seed_issues, "files": seed_files}.items():
        if a.step in ("all", name):
            print(f"[{name}]")
            fn(U)


if __name__ == "__main__":
    main()
