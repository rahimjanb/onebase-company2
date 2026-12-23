"""Простые векторные схемы для руководства: узлы-карточки, группы, стрелки с подписями. Цвета — по легенде руководства:
синий — действие пользователя, зелёный — успешное завершение, оранжевый — ожидание или согласование, красный — ошибка или блокировка,
серый — справочная информация; module — раздел системы (белая «стеклянная» карточка)."""
from __future__ import annotations

import html
import re
from dataclasses import dataclass, field
from pathlib import Path

from build import icon_svg  # noqa: E402

KINDS = {
    #          заливка        рамка      акцент     текст
    "module": ("#FFFFFF", "#D9DEE7", "#007AFF", "#1D1D1F"),
    "user": ("#EAF3FF", "#7DB5FF", "#007AFF", "#0B3D80"),
    "ok": ("#EAF8EE", "#86D8A0", "#34C759", "#14532D"),
    "wait": ("#FFF4E5", "#FFC46B", "#FF9500", "#7A4300"),
    "error": ("#FFEDEC", "#FF9C96", "#FF3B30", "#7F1D1D"),
    "info": ("#F2F2F5", "#D1D1D6", "#8E8E93", "#3A3A3C"),
    "dark": ("#1D1D1F", "#1D1D1F", "#5AC8FA", "#FFFFFF"),
}
EDGE = {"blue": "#007AFF", "green": "#34C759", "orange": "#FF9500", "red": "#FF3B30", "gray": "#8E8E93"}
FONT = "Inter, -apple-system, Helvetica, Arial, sans-serif"


def wrap(text: str, size: float, width: float) -> list[str]:
    max_chars = max(4, int(width / (size * 0.54)))
    lines: list[str] = []
    for para in text.split("\n"):
        cur = ""
        for word in para.split():
            if len(cur) + len(word) + (1 if cur else 0) <= max_chars:
                cur = f"{cur} {word}".strip()
            else:
                if cur:
                    lines.append(cur)
                cur = word
        lines.append(cur)
    return lines


@dataclass
class Node:
    id: str
    x: float
    y: float
    w: float
    h: float
    title: str
    sub: str = ""
    kind: str = "module"
    icon: str | None = None
    num: str | None = None

    @property
    def cx(self):
        return self.x + self.w / 2

    @property
    def cy(self):
        return self.y + self.h / 2

    def port(self, side: str, t: float = 0.5):
        return {
            "l": (self.x, self.y + self.h * t),
            "r": (self.x + self.w, self.y + self.h * t),
            "t": (self.x + self.w * t, self.y),
            "b": (self.x + self.w * t, self.y + self.h),
        }[side]


@dataclass
class Diagram:
    w: float
    h: float
    nodes: dict = field(default_factory=dict)
    parts_bg: list = field(default_factory=list)
    parts_edges: list = field(default_factory=list)
    parts_labels: list = field(default_factory=list)
    parts_nodes: list = field(default_factory=list)

    def group(self, x, y, w, h, title, tone="#F0F4FA", line="#DCE3EE", title_color="#5B6B82", dashed=False):
        dash = ' stroke-dasharray="6 5"' if dashed else ""
        self.parts_bg.append(
            f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="18" fill="{tone}" stroke="{line}" stroke-width="1.2"{dash}/>'
            f'<text x="{x + 16}" y="{y + 24}" font-size="12.5" font-weight="700" letter-spacing="0.08em" fill="{title_color}">{html.escape(title.upper())}</text>'
        )

    def text(self, x, y, s, size=12, weight=500, color="#86868B", anchor="start"):
        self.parts_labels.append(f'<text x="{x}" y="{y}" font-size="{size}" font-weight="{weight}" fill="{color}" text-anchor="{anchor}">{html.escape(s)}</text>')

    def node(self, id, x, y, w, h, title, sub="", kind="module", icon=None, num=None):
        n = Node(id, x, y, w, h, title, sub, kind, icon, num)
        self.nodes[id] = n
        fill, line, accent, ink = KINDS[kind]
        p = []
        shadow = ' filter="url(#sh)"' if kind in ("module", "user", "ok", "wait", "error") else ""
        p.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="14" fill="{fill}" stroke="{line}" stroke-width="1.3"{shadow}/>')
        if kind == "module":
            p.append(f'<rect x="{x + 1}" y="{y + 1}" width="{w - 2}" height="{min(h / 2, 26)}" rx="13" fill="url(#gl)"/>')
        tx = x + 14
        if icon:
            size = 26
            p.append(f'<rect x="{x + 12}" y="{y + (h - size) / 2 if h < 64 else y + 12}" width="{size}" height="{size}" rx="8" fill="{accent}" fill-opacity="0.13"/>')
            iy = (y + (h - size) / 2 if h < 64 else y + 12) + 5
            svg = icon_svg(icon)
            inner = re.sub(r"^<svg[^>]*>|</svg>$", "", svg.strip())
            p.append(f'<svg x="{x + 17}" y="{iy}" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="{accent}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">{inner}</svg>')
            tx = x + 12 + size + 10
        if num:
            p.append(f'<circle cx="{x + w - 16}" cy="{y + 16}" r="10" fill="{accent}"/><text x="{x + w - 16}" y="{y + 20}" font-size="11" font-weight="800" fill="#fff" text-anchor="middle">{html.escape(num)}</text>')
        avail = x + w - tx - (30 if num else 12)
        t_lines = wrap(title, 14, avail)
        s_lines = wrap(sub, 11.2, avail) if sub else []
        total = len(t_lines) * 17 + len(s_lines) * 14.5 + (3 if s_lines else 0)
        ty = y + (h - total) / 2 + 13
        if icon and h >= 64:
            ty = max(ty, y + 22)
        for ln in t_lines:
            p.append(f'<text x="{tx}" y="{ty}" font-size="14" font-weight="700" fill="{ink}" letter-spacing="-0.01em">{html.escape(ln)}</text>')
            ty += 17
        ty += 3
        for ln in s_lines:
            p.append(f'<text x="{tx}" y="{ty}" font-size="11.2" font-weight="500" fill="{ink}" fill-opacity="0.72">{html.escape(ln)}</text>')
            ty += 14.5
        self.parts_nodes.append("".join(p))
        return n

    def line(self, pts, color="gray", dashed=False):
        """Линия без наконечника (например, сливается с другой стрелкой)."""
        col = EDGE[color]
        dash = ' stroke-dasharray="5 4"' if dashed else ""
        d = "M" + " L".join(f"{x:.1f},{y:.1f}" for x, y in pts)
        self.parts_edges.append(f'<path d="{d}" fill="none" stroke="{col}" stroke-width="1.8" stroke-linejoin="round"{dash}/>')

    def arrow(self, pts, label="", color="blue", dashed=False, both=False, label_seg=None, label_at=0.5, label_dx=0, label_dy=0):
        """Стрелка по точкам (ломаная). both — наконечник с двух сторон. label_seg — номер отрезка для подписи (по умолчанию самый длинный)."""
        self._draw(list(pts), label, color, dashed, both, label_seg, label_at, label_dx, label_dy)

    def edge(self, a, b, label="", color="blue", ports=None, via=None, dashed=False, t=(0.5, 0.5), label_at=0.5, label_dx=0, label_dy=0, bend=None,
             both=False, label_seg=None):
        na, nb = self.nodes[a], self.nodes[b]
        if ports:
            pa, pb = ports
        else:
            dx, dy = nb.cx - na.cx, nb.cy - na.cy
            if abs(dx) * 0.8 >= abs(dy):
                pa, pb = ("r", "l") if dx > 0 else ("l", "r")
            else:
                pa, pb = ("b", "t") if dy > 0 else ("t", "b")
        x1, y1 = na.port(pa, t[0])
        x2, y2 = nb.port(pb, t[1])
        pts = [(x1, y1)]
        if via:
            pts += via
        elif pa in "lr" and pb in "lr":
            mx = bend if bend is not None else (x1 + x2) / 2
            if abs(y1 - y2) > 1:
                pts += [(mx, y1), (mx, y2)]
        elif pa in "tb" and pb in "tb":
            my = bend if bend is not None else (y1 + y2) / 2
            if abs(x1 - x2) > 1:
                pts += [(x1, my), (x2, my)]
        elif pa in "lr" and pb in "tb":
            pts += [(x2, y1)]
        else:
            pts += [(x1, y2)]
        pts.append((x2, y2))
        self._draw(pts, label, color, dashed, both, label_seg, label_at, label_dx, label_dy)

    def _draw(self, pts, label, color, dashed, both, label_seg, label_at, label_dx, label_dy):
        col = EDGE[color]
        d = "M" + " L".join(f"{x:.1f},{y:.1f}" for x, y in pts)
        dash = ' stroke-dasharray="5 4"' if dashed else ""
        start = f' marker-start="url(#a-{color})"' if both else ""
        self.parts_edges.append(f'<path d="{d}" fill="none" stroke="{col}" stroke-width="1.8" stroke-linejoin="round"{dash}{start} marker-end="url(#a-{color})"/>')
        if label:
            # Подпись — на середине самого длинного отрезка (или заданного).
            segs = [(pts[i], pts[i + 1]) for i in range(len(pts) - 1)]
            if label_seg is not None:
                (sx, sy), (ex, ey) = segs[label_seg]
            else:
                (sx, sy), (ex, ey) = max(segs, key=lambda s: abs(s[0][0] - s[1][0]) + abs(s[0][1] - s[1][1]))
            lx, ly = sx + (ex - sx) * label_at + label_dx, sy + (ey - sy) * label_at + label_dy
            if label.startswith("#"):
                n = label[1:]
                self.parts_labels.append(f'<circle cx="{lx:.1f}" cy="{ly:.1f}" r="10.5" fill="{col}" stroke="#FFFFFF" stroke-width="2"/>'
                                         f'<text x="{lx:.1f}" y="{ly + 4:.1f}" font-size="11.5" font-weight="800" fill="#FFFFFF" text-anchor="middle">{html.escape(n)}</text>')
                return
            lines = label.split("\n")
            wpx = max(len(l) for l in lines) * 6.0 + 14
            hpx = len(lines) * 13 + 7
            self.parts_labels.append(
                f'<rect x="{lx - wpx / 2:.1f}" y="{ly - hpx / 2:.1f}" width="{wpx:.1f}" height="{hpx}" rx="{min(10, hpx / 2)}" fill="#FFFFFF" stroke="{col}" stroke-opacity="0.35" stroke-width="1"/>'
                + "".join(
                    f'<text x="{lx:.1f}" y="{ly - hpx / 2 + 14 + i * 13:.1f}" font-size="10.6" font-weight="600" fill="{col if color != "gray" else "#636366"}" text-anchor="middle">{html.escape(l)}</text>'
                    for i, l in enumerate(lines)
                )
            )

    def svg(self) -> str:
        defs = ['<filter id="sh" x="-10%" y="-10%" width="120%" height="140%"><feDropShadow dx="0" dy="2" stdDeviation="3" flood-color="#14284F" flood-opacity="0.10"/></filter>',
                '<linearGradient id="gl" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#F3F7FD"/><stop offset="1" stop-color="#FFFFFF" stop-opacity="0"/></linearGradient>']
        for name, col in EDGE.items():
            defs.append(f'<marker id="a-{name}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0,0.5 L10,5 L0,9.5 z" fill="{col}"/></marker>')
        return (
            f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {self.w} {self.h}" font-family="{FONT}">'
            f'<defs>{"".join(defs)}</defs>'
            + "".join(self.parts_bg) + "".join(self.parts_edges) + "".join(self.parts_nodes) + "".join(self.parts_labels)
            + "</svg>\n"
        )

    def save(self, path: Path):
        # id маркеров и фильтров уникальны в документе: префикс по имени файла.
        s = self.svg()
        key = path.stem.replace("-", "_")
        s = re.sub(r'id="(sh|gl|a-\w+)"', lambda m: f'id="{key}_{m.group(1)}"', s)
        s = re.sub(r'url\(#(sh|gl|a-\w+)\)', lambda m: f'url(#{key}_{m.group(1)})', s)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(s)


def legend(d: Diagram, x: float, y: float):
    items = [("user", "действие пользователя"), ("ok", "успешное завершение"), ("wait", "ожидание / согласование"), ("error", "ошибка / блокировка"), ("info", "справочная информация")]
    cx = x
    for kind, text in items:
        fill, line, accent, ink = KINDS[kind]
        d.parts_labels.append(f'<rect x="{cx}" y="{y}" width="14" height="14" rx="4" fill="{accent}"/><text x="{cx + 20}" y="{y + 11.5}" font-size="11.5" font-weight="500" fill="#424245">{text}</text>')
        cx += 20 + len(text) * 6.4 + 22
