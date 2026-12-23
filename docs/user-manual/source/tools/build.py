#!/usr/bin/env python3
"""Сборка руководства OneBase: Markdown-главы → HTML (обложка, оглавление, главы) → PDF через Chrome.

    python3 build.py manual|quick|map|all [--html-only]
    python3 build.py preview source/manual/11-crm.md   — одна глава: .build/preview-11-crm.pdf и PNG страниц

Нужно: Python 3.9+ с пакетами markdown, jinja2, pypdf, pypdfium2, pillow; Node 20+; Google Chrome. Скриншоты — screenshots/*.png и *.json
(делает tools/shoot.mjs), схемы — diagrams/*.svg (делает tools/diagrams.py), иконки — lucide (из frontend/node_modules).

Короткие вставки в Markdown:
    ::: класс Заголовок        — блок <div class="класс"> (steps, cards, grid2, meta, legend, wide, keep …), закрывается «:::»
    > [!note] Заголовок        — врезка: note, tip, warn, error, ok
    ![[shot:имя | подпись | w=120]]   — скриншот с пометками из screenshots/имя.json
    ![[diagram:имя | подпись]]        — схема из diagrams/имя.svg
    [[icon:имя]]               — иконка lucide в строке
    [[pill:цвет|текст]]        — метка статуса: blue, green, orange, red, gray
    [[dot:full]], [[dot:part]] — точка в матрице прав: полный доступ / работа в разделе
"""
from __future__ import annotations

import html
import json
import re
import subprocess
import sys
from dataclasses import dataclass, field
from datetime import date
from pathlib import Path

import markdown
from jinja2 import Environment, FileSystemLoader
from markdown.extensions.toc import slugify_unicode
from pypdf import PdfReader

TOOLS = Path(__file__).resolve().parent
SOURCE = TOOLS.parent
ROOT = SOURCE.parent
BUILD = SOURCE / ".build"
SHOTS = ROOT / "screenshots"
DIAGRAMS = ROOT / "diagrams"
ASSETS = ROOT / "assets"
OUTPUT = ROOT / "output"
LUCIDE = ROOT.parents[1] / "frontend" / "node_modules" / "lucide-react" / "dist" / "esm" / "icons"
ICON_CACHE = ASSETS / "icons"

VERSION = "1.0"
MONTHS = ["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря"]

DOCS = {
    "manual": {
        "dir": "manual",
        "title": "Полное руководство пользователя",
        "file": "ONEBASE_USER_MANUAL_RU.pdf",
        "toc_depth": 2,
    },
    "quick": {
        "dir": "quick-start",
        "title": "Быстрый старт для новых сотрудников",
        "file": "ONEBASE_QUICK_START_RU.pdf",
        "toc_depth": 1,
    },
    "map": {
        "dir": "process-map",
        "title": "Карта бизнес-процессов",
        "file": "ONEBASE_PROCESS_MAP_RU.pdf",
        "toc_depth": 1,
    },
}

PILL = {"blue": "pill-blue", "green": "pill-green", "orange": "pill-orange", "red": "pill-red", "gray": "pill-gray"}


# ---------- Иконки ----------

def icon_svg(name: str, cls: str = "ico") -> str:
    ICON_CACHE.mkdir(parents=True, exist_ok=True)
    cached = ICON_CACHE / f"{name}.svg"
    if not cached.exists():
        src = LUCIDE / f"{name}.mjs"
        if not src.exists():
            raise SystemExit(f"нет иконки lucide: {name}")
        text = src.read_text()
        body = re.search(r"node:\s*(\[.*?\n  \])", text, re.S)
        if not body:
            raise SystemExit(f"не разобрать иконку: {name}")
        js = re.sub(r"(\w+):", r'"\1":', body.group(1))
        js = re.sub(r',\s*"key":\s*"[^"]*"', "", js)
        nodes = json.loads(js)
        parts = []
        for tag, attrs in nodes:
            a = " ".join(f'{k}="{html.escape(str(v))}"' for k, v in attrs.items())
            parts.append(f"<{tag} {a}/>")
        cached.write_text(
            '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" '
            f'stroke-linecap="round" stroke-linejoin="round">{"".join(parts)}</svg>\n'
        )
    svg = cached.read_text().strip()
    return svg.replace("<svg ", f'<svg class="{cls}" aria-hidden="true" ', 1)


# ---------- Скриншоты с пометками ----------

@dataclass
class Counter:
    figure: int = 0
    used_shots: list = field(default_factory=list)
    used_diagrams: list = field(default_factory=list)


CONTENT_MM = 178.0


# Ширина букв подписи (Inter, полужирный) в долях кегля — по замерам в Chrome; запас 6 %, чтобы текст не вылезал из «пилюли».
_GLYPH_EM = {**dict.fromkeys("шщжюымфШЩЖЮЫМФWMmw", 0.80), **dict.fromkeys("дцДЦъЪэЭ", 0.66), **dict.fromkeys(" \u00a0.,:;!ijlrtfI'|", 0.30),
             **dict.fromkeys("«»()[]-", 0.42), "—": 0.92, "–": 0.60, "№": 1.0, "%": 0.85}


def label_em(text: str) -> float:
    em = sum(_GLYPH_EM.get(c, 0.62 if c.isdigit() else 0.70 if c.isupper() else 0.585) for c in text)
    return em * 1.06


IMG_MAX_PX = 1600  # длинная сторона снимка в PDF: ≈230 dpi при ширине колонки — читается на телефоне, PDF не раздувается


def print_image(png: Path) -> Path:
    """Снимок для печати: PNG 2× уменьшается до IMG_MAX_PX и сохраняется в JPEG без цветовой субдискретизации (текст остаётся чётким)."""
    from PIL import Image  # noqa: PLC0415

    out = BUILD / "img" / f"{png.stem}.jpg"
    if out.exists() and out.stat().st_mtime >= png.stat().st_mtime:
        return out
    out.parent.mkdir(parents=True, exist_ok=True)
    with Image.open(png) as im:
        im = im.convert("RGB")
        if max(im.size) > IMG_MAX_PX:
            k = IMG_MAX_PX / max(im.size)
            im = im.resize((round(im.width * k), round(im.height * k)), Image.LANCZOS)
        im.save(out, "JPEG", quality=82, subsampling=0, optimize=True)
    return out


def unclash(lx: float, ly: float, tw: float, th: float, side: str, placed: list, target: tuple, W: float, H: float) -> tuple[float, float]:
    """Если подпись задевает уже поставленные, ищет ближайшее свободное место: дешевле всего — отодвинуть её дальше от рамки
    (вверх у «top», вниз у «bottom», в сторону у «left»/«right»), дороже — вдоль рамки, ещё дороже — на саму рамку.
    Подпись не заходит на свою рамку и остаётся внутри снимка."""
    gap = th * 0.25
    tx, ty, tw_, th_ = target

    def free(px: float, py: float) -> bool:
        if not (4 <= px <= W - tw - 4 and 4 <= py <= H - th - 4):
            return False
        if px < tx + tw_ and tx < px + tw and py < ty + th_ and ty < py + th:
            return False
        return not any(px < q[0] + q[2] + gap and q[0] < px + tw + gap and py < q[1] + q[3] + gap and q[1] < py + th + gap for q in placed)

    if free(lx, ly):
        return lx, ly
    away = {"top": (0, -1), "bottom": (0, 1), "left": (-1, 0), "right": (1, 0)}.get(side, (1, 0))
    best, best_cost = (lx, ly), float("inf")
    sx, sy = th * 0.5, th * 0.25
    for i in range(-40, 41):
        for j in range(-60, 61):
            dx, dy = i * sx, j * sy
            cx = abs(dx) * (1.0 if away[0] and dx * away[0] > 0 else 3.0 if away[0] else 1.6)
            cy = abs(dy) * (1.0 if away[1] and dy * away[1] > 0 else 3.0 if away[1] else 1.0)
            cost = cx + cy
            if cost < best_cost and free(lx + dx, ly + dy):
                best, best_cost = (lx + dx, ly + dy), cost
    return best


def shot_html(name: str, caption: str, opts: dict, counter: Counter) -> str:
    meta_path = SHOTS / f"{name}.json"
    png = SHOTS / f"{name}.png"
    if not meta_path.exists() or not png.exists():
        return f'<div class="missing">Скриншот «{html.escape(name)}» не снят: {html.escape(caption)}</div>'
    meta = json.loads(meta_path.read_text())
    counter.figure += 1
    counter.used_shots.append(name)
    W, H = meta["w"], meta["h"]
    # Ширина на странице: весь экран — во всю ширину; окно или телефон — крупнее, но не шире колонки.
    if "w" in opts:
        width_mm = float(opts["w"])
    elif meta.get("mobile"):
        width_mm = min(70.0, W * 0.19)
    elif W >= 1200:
        width_mm = CONTENT_MM
    else:
        width_mm = min(CONTENT_MM, W * 0.2)
    mm_per_px = width_mm / W
    fs = 7.6 * 0.3528 / mm_per_px  # подпись 7.6 pt
    badge = 9.5 * 0.3528 / mm_per_px  # радиус кружка с номером ≈ 2× 9.5 pt
    stroke = 0.6 / mm_per_px * 0.3528 * 2.2
    pad = fs * 0.55
    parts = []
    legend = []
    placed: list[tuple[float, float, float, float]] = []
    for m in meta.get("marks", []):
        r = m["rect"]
        x, y, w, h = r["x"], r["y"], r["w"], r["h"]
        n = m["n"]
        say = (m.get("say") or "").strip()  # без хвостовых пробелов: ширину считает label_em
        if m.get("box", True):
            parts.append(
                f'<rect class="m-box" x="{x - 3:.1f}" y="{y - 3:.1f}" width="{w + 6:.1f}" height="{h + 6:.1f}" rx="{min(12, (h + 6) / 2):.1f}" '
                f'stroke-width="{stroke:.2f}"/>'
            )
        # Подпись со стрелкой: со стороны side, внутри снимка.
        if say:
            tw = label_em(say) * fs + 2 * pad + badge * 1.6
            th = fs + 2 * pad
            side = m.get("side", "right")
            gap = badge * 2.2
            if side == "right":
                lx, ly = x + w + gap, y + h / 2 - th / 2
            elif side == "left":
                lx, ly = x - gap - tw, y + h / 2 - th / 2
            elif side == "top":
                lx, ly = x + w / 2 - tw / 2, y - gap - th
            else:
                lx, ly = x + w / 2 - tw / 2, y + h + gap
            lx, ly = lx + m.get("dx", 0), ly + m.get("dy", 0)  # ручной сдвиг подписи, чтобы соседние не налезали
            lx = max(4, min(W - tw - 4, lx))
            ly = max(4, min(H - th - 4, ly))
            lx, ly = unclash(lx, ly, tw, th, side, placed, (x - 3, y - 3, w + 6, h + 6), W, H)
            placed.append((lx, ly, tw, th))
            # Стрелка от подписи к краю рамки.
            cx, cy = lx + tw / 2, ly + th / 2
            tx = min(max(cx, x), x + w)
            ty = min(max(cy, y), y + h)
            if side == "right":
                sx, sy, tx, ty = lx, cy, x + w + 4, min(max(cy, y + 4), y + h - 4)
            elif side == "left":
                sx, sy, tx, ty = lx + tw, cy, x - 4, min(max(cy, y + 4), y + h - 4)
            elif side == "top":
                sx, sy, tx, ty = cx, ly + th, min(max(cx, x + 4), x + w - 4), y - 4
            else:
                sx, sy, tx, ty = cx, ly, min(max(cx, x + 4), x + w - 4), y + h + 4
            if abs(sx - tx) + abs(sy - ty) > badge:
                parts.append(f'<line class="m-arrow" x1="{sx:.1f}" y1="{sy:.1f}" x2="{tx:.1f}" y2="{ty:.1f}" stroke-width="{stroke:.2f}" marker-end="url(#arr-{name})"/>')
            parts.append(f'<rect class="m-pill" x="{lx:.1f}" y="{ly:.1f}" width="{tw:.1f}" height="{th:.1f}" rx="{th / 2:.1f}"/>')
            parts.append(f'<circle class="m-dot" cx="{lx + pad + badge * 0.55:.1f}" cy="{ly + th / 2:.1f}" r="{badge * 0.55:.1f}"/>')
            parts.append(f'<text class="m-dot-t" x="{lx + pad + badge * 0.55:.1f}" y="{ly + th / 2 + fs * 0.34:.1f}" font-size="{fs * 0.86:.1f}">{n}</text>')
            parts.append(f'<text class="m-say" x="{lx + pad + badge * 1.35:.1f}" y="{ly + th / 2 + fs * 0.35:.1f}" font-size="{fs:.1f}">{html.escape(say)}</text>')
        else:
            bx, by = max(badge, x - badge * 0.4), max(badge, y - badge * 0.4)
            parts.append(f'<circle class="m-dot" cx="{bx:.1f}" cy="{by:.1f}" r="{badge:.1f}"/>')
            parts.append(f'<text class="m-dot-t" x="{bx:.1f}" y="{by + fs * 0.4:.1f}" font-size="{fs * 1.05:.1f}">{n}</text>')
        if m.get("say"):
            legend.append((n, say))
    marker = (
        f'<defs><marker id="arr-{name}" viewBox="0 0 10 10" refX="8.5" refY="5" markerWidth="5" markerHeight="5" orient="auto-start-reverse">'
        f'<path d="M0,0 L10,5 L0,10 z" class="m-head"/></marker></defs>'
    )
    svg = f'<svg class="marks" viewBox="0 0 {W} {H}" preserveAspectRatio="none">{marker}{"".join(parts)}</svg>'
    rel = Path("img") / print_image(png).name
    cls = "shot mobile" if meta.get("mobile") else "shot"
    cap = f'<figcaption><span class="fig-no">Рис. {counter.figure}</span>{html.escape(caption)}</figcaption>' if caption else ""
    return (
        f'<figure class="{cls}" id="fig-{name}" style="width:{width_mm:.1f}mm">'
        f'<div class="shot-frame"><img src="{rel}" alt="{html.escape(caption)}"/>{svg}</div>{cap}</figure>'
    )


def diagram_html(name: str, caption: str, opts: dict, counter: Counter) -> str:
    path = DIAGRAMS / f"{name}.svg"
    if not path.exists():
        return f'<div class="missing">Схема «{html.escape(name)}» не построена</div>'
    counter.figure += 1
    counter.used_diagrams.append(name)
    svg = path.read_text()
    svg = re.sub(r"<\?xml[^>]*\?>", "", svg).strip()
    cap = f'<figcaption><span class="fig-no">Рис. {counter.figure}</span>{html.escape(caption)}</figcaption>' if caption else ""
    style = f' style="width:{opts["w"]}mm"' if "w" in opts else ""
    return f'<figure class="diagram" id="dia-{name}"{style}>{svg}{cap}</figure>'


# ---------- Markdown ----------

def parse_opts(parts: list[str]) -> tuple[str, dict]:
    caption = ""
    opts: dict = {}
    for p in parts:
        p = p.strip()
        m = re.fullmatch(r"(\w+)=(.+)", p)
        if m:
            opts[m.group(1)] = m.group(2)
        elif p:
            caption = p
    return caption, opts


def preprocess(text: str, counter: Counter) -> str:
    out: list[str] = []
    stack: list[str] = []
    lines = text.split("\n")
    i = 0
    while i < len(lines):
        line = lines[i]
        m = re.match(r"^:::\s*([\w-]+)?\s*(.*)$", line)
        if m:
            cls, title = m.group(1), m.group(2).strip()
            if cls is None:  # закрытие
                if stack:
                    stack.pop()
                    out.append("\n</div>\n")
            else:
                # «::: cards three» = «::: cards.three»: модификаторы через пробел.
                while title.split(" ", 1)[0] in ("three", "two", "keep", "tight"):
                    mod, _, title = title.partition(" ")
                    cls += "." + mod
                stack.append(cls)
                out.append(f'\n<div class="{" ".join(cls.split("."))}" markdown="1">\n')
                if title:
                    out.append(f'<div class="blk-title">{inline(title)}</div>\n')
            i += 1
            continue
        m = re.match(r"^>\s*\[!(note|tip|warn|error|ok)\]\s*(.*)$", line)
        if m:
            kind, title = m.group(1), m.group(2).strip()
            body = []
            i += 1
            while i < len(lines) and lines[i].startswith(">"):
                body.append(lines[i][1:].lstrip() if len(lines[i]) > 1 else "")
                i += 1
            icons = {"note": "info", "tip": "lightbulb", "warn": "triangle-alert", "error": "octagon-x", "ok": "circle-check"}
            out.append(f'\n<div class="callout {kind}" markdown="1">\n<div class="callout-ico">{icon_svg(icons[kind])}</div>\n<div class="callout-body" markdown="1">\n')
            if title:
                out.append(f'<div class="callout-title">{inline(title)}</div>\n')
            out.append("\n".join(body))
            out.append("\n</div>\n</div>\n")
            continue
        m = re.match(r"^!\[\[(shot|diagram):([\w.-]+)\s*(?:\|(.*))?\]\]\s*$", line)
        if m:
            kind, name, rest = m.group(1), m.group(2), m.group(3) or ""
            caption, opts = parse_opts(rest.split("|"))
            out.append("\n" + (shot_html if kind == "shot" else diagram_html)(name, caption, opts, counter) + "\n")
            i += 1
            continue
        out.append(inline(line))
        i += 1
    while stack:
        stack.pop()
        out.append("\n</div>\n")
    return "\n".join(out)


def inline(text: str) -> str:
    text = re.sub(r"\[\[icon:([\w-]+)\]\]", lambda m: icon_svg(m.group(1), "ico inline"), text)
    text = re.sub(r"\[\[pill:(\w+)\|([^\]]+)\]\]", lambda m: f'<span class="pill {PILL.get(m.group(1), "pill-gray")}">{m.group(2)}</span>', text)
    text = re.sub(r"\[\[dot:(full|part)\]\]", lambda m: f'<span class="dot dot-{m.group(1)}"></span>', text)
    return text


@dataclass
class Chapter:
    num: str
    title: str
    anchor: str
    html: str
    heads: list  # (level, id, text)
    wide: bool
    kind: str


def load_chapter(path: Path, counter: Counter, index: int) -> Chapter:
    raw = path.read_text()
    meta = {}
    if raw.startswith("---\n"):
        head, raw = raw[4:].split("\n---\n", 1)
        for line in head.splitlines():
            if ":" in line:
                k, v = line.split(":", 1)
                meta[k.strip()] = v.strip()
    anchor = meta.get("id", path.stem)
    md = markdown.Markdown(
        extensions=["tables", "attr_list", "md_in_html", "sane_lists", "def_list", "toc"],
        extension_configs={"toc": {"slugify": lambda v, s: f"{anchor}-" + slugify_unicode(v, s), "toc_depth": "2-3"}},
    )
    body = md.convert(preprocess(raw, counter))
    heads = [(int(t["level"]), t["id"], html.unescape(t["name"])) for t in flatten_toc(md.toc_tokens)]
    return Chapter(
        num=meta.get("num", str(index)),
        title=meta.get("title", path.stem),
        anchor=anchor,
        html=body,
        heads=heads,
        wide=meta.get("page") == "wide",
        kind=meta.get("kind", "chapter"),
    )


def flatten_toc(tokens):
    for t in tokens:
        yield t
        yield from flatten_toc(t.get("children", []))


# ---------- Сборка ----------

def today_ru() -> str:
    d = date.today()
    return f"{d.day} {MONTHS[d.month - 1]} {d.year}"


def render(doc_key: str, pages: dict | None, only: Path | None = None) -> tuple[Path, Counter, list[Chapter]]:
    cfg = DOCS[doc_key]
    counter = Counter()
    files = [only] if only else sorted((SOURCE / cfg["dir"]).glob("*.md"))
    chapters = [load_chapter(p, counter, i + 1) for i, p in enumerate(files)]
    env = Environment(loader=FileSystemLoader(SOURCE / "templates"), autoescape=False)
    tpl = env.get_template("document.html.j2")
    css = (SOURCE / "templates" / "style.css").read_text()
    page_css = []
    for i, ch in enumerate(chapters):
        label = f"{ch.num} · {ch.title}" if ch.kind == "chapter" else ch.title
        size = "size: A4 landscape;" if ch.wide else ""
        page_css.append(f'@page ch{i} {{ {size} @top-left {{ content: "{label}"; }} }}')
    toc = []
    for ch in chapters:
        toc.append({"level": 1, "id": ch.anchor, "num": ch.num if ch.kind == "chapter" else "", "text": ch.title, "page": (pages or {}).get(ch.anchor, "")})
        if cfg["toc_depth"] >= 2:
            for lvl, hid, text in ch.heads:
                if lvl == 2:
                    toc.append({"level": 2, "id": hid, "num": "", "text": text, "page": (pages or {}).get(hid, "")})
    html_text = tpl.render(
        doc=cfg,
        version=VERSION,
        date=today_ru(),
        chapters=chapters,
        toc=toc,
        css=css,
        page_css="\n".join(page_css),
        icon=icon_svg,
    )
    BUILD.mkdir(parents=True, exist_ok=True)
    (BUILD / ".gitignore").write_text("*\n")
    out = BUILD / (f"preview-{only.stem}.html" if only else f"{doc_key}.html")
    if only:  # предпросмотр одной главы: без обложки и оглавления
        html_text = re.sub(r'<section class="cover.*?</section>', "", html_text, count=1, flags=re.S)
        html_text = re.sub(r'<section class="toc.*?</section>', "", html_text, count=1, flags=re.S)
    out.write_text(html_text)
    return out, counter, chapters


def print_pdf(html_path: Path, pdf_path: Path) -> None:
    subprocess.run(["node", str(TOOLS / "print-pdf.mjs"), str(html_path), str(pdf_path)], check=True)


def dest_pages(pdf_path: Path) -> dict:
    r = PdfReader(str(pdf_path))
    out = {}
    for name, dest in r.named_destinations.items():
        try:
            out[name.lstrip("/")] = r.get_destination_page_number(dest) + 1
        except Exception:
            pass
    return out


def check_pdf(pdf_path: Path, chapters: list[Chapter], counter: Counter) -> list[str]:
    """Контроль: пустые страницы, недостающие скриншоты/схемы, ссылки оглавления."""
    import pypdfium2 as pdfium  # noqa: PLC0415
    import pypdfium2.raw as pdfium_c  # noqa: PLC0415

    problems = []
    doc = pdfium.PdfDocument(str(pdf_path))
    for i in range(len(doc)):
        p = doc[i]
        text = p.get_textpage().get_text_range().strip()
        body = [ln for ln in text.splitlines() if not re.fullmatch(r"\d+( / \d+)?", ln.strip())]
        kinds = [o.type for o in p.get_objects(max_depth=3)]
        if len("".join(body)) < 25 and pdfium_c.FPDF_PAGEOBJ_IMAGE not in kinds and kinds.count(pdfium_c.FPDF_PAGEOBJ_PATH) < 5:
            problems.append(f"страница {i + 1} почти пустая")
    missing = [ln for ln in html_missing(chapters)]
    problems += missing
    return problems


def html_missing(chapters: list[Chapter]):
    for ch in chapters:
        for m in re.finditer(r'class="missing">([^<]+)<', ch.html):
            yield f"{ch.anchor}: {html.unescape(m.group(1))}"


def build(doc_key: str, html_only: bool = False) -> None:
    cfg = DOCS[doc_key]
    OUTPUT.mkdir(parents=True, exist_ok=True)
    html_path, counter, chapters = render(doc_key, None)
    if html_only:
        print(f"{doc_key}: {html_path}")
        return
    tmp = BUILD / f"{doc_key}.pass1.pdf"
    print_pdf(html_path, tmp)
    pages = dest_pages(tmp)
    html_path, counter, chapters = render(doc_key, pages)
    final = OUTPUT / cfg["file"]
    print_pdf(html_path, final)
    # Номера страниц могли сдвинуться от второго прохода — проверяем и при необходимости повторяем.
    pages2 = dest_pages(final)
    if any(pages2.get(k) != v for k, v in pages.items() if k in pages2):
        html_path, counter, chapters = render(doc_key, pages2)
        print_pdf(html_path, final)
    tmp.unlink(missing_ok=True)
    n = len(PdfReader(str(final)).pages)
    problems = check_pdf(final, chapters, counter)
    print(f"{doc_key}: {final.name} — {n} стр., рисунков {counter.figure} (скриншотов {len(counter.used_shots)}, схем {len(counter.used_diagrams)})")
    for p in problems:
        print("  ! " + p)


def preview(chapter: Path) -> None:
    """Одна глава отдельно (не трогает output/): .build/preview-<имя>.pdf и PNG страниц в .build/preview-<имя>/."""
    import pypdfium2 as pdfium  # noqa: PLC0415

    chapter = chapter.resolve()
    doc_key = next((k for k, c in DOCS.items() if chapter.parent == SOURCE / c["dir"]), "manual")
    html_path, counter, chapters = render(doc_key, None, only=chapter)
    pdf_path = html_path.with_suffix(".pdf")
    print_pdf(html_path, pdf_path)
    png_dir = BUILD / f"preview-{chapter.stem}"
    png_dir.mkdir(exist_ok=True)
    for old in png_dir.glob("*.png"):
        old.unlink()
    doc = pdfium.PdfDocument(str(pdf_path))
    for i in range(len(doc)):
        doc[i].render(scale=1.4).to_pil().save(png_dir / f"page-{i + 1:02d}.png")
    print(f"{chapter.name}: {pdf_path} — {len(doc)} стр., рисунков {counter.figure}; страницы: {png_dir}/page-NN.png")
    for p in check_pdf(pdf_path, chapters, counter):
        print("  ! " + p)


if __name__ == "__main__":
    if len(sys.argv) >= 3 and sys.argv[1] == "preview":
        for f in sys.argv[2:]:
            preview(Path(f))
        sys.exit(0)
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    keys = list(DOCS) if not args or args == ["all"] else args
    for k in keys:
        build(k, "--html-only" in sys.argv)
