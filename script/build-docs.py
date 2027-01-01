#!/usr/bin/env python3
"""Render the hand-written CDPT repository Markdown guides to offline HTML.

Only the eight files below are generated from docs/ Markdown sources.
The stylesheet is embedded so the HTML files can be opened from disk or copied
to a handover package without a web server, fonts, scripts, or external links.
"""

from __future__ import annotations

import html
import posixpath
import re
from pathlib import Path

from markdown_it import MarkdownIt

ROOT = Path(__file__).resolve().parents[1]

DOCS = [
    ("backend/architecture_CN.html", "后端架构", "Backend architecture", "architecture"),
    ("backend/architecture_EN.html", "Backend Architecture", "Backend architecture", "architecture"),
    ("backend/user-manual_CN.html", "后端使用手册", "Backend operator's guide", "manual"),
    ("backend/user-manual_EN.html", "Backend User Manual", "Backend operator's guide", "manual"),
    ("frontend/architecture_CN.html", "前端架构", "Frontend architecture", "architecture"),
    ("frontend/architecture_EN.html", "Frontend Architecture", "Frontend architecture", "architecture"),
    ("frontend/user-manual_CN.html", "前端使用手册", "Frontend user's guide", "manual"),
    ("frontend/user-manual_EN.html", "Frontend User Manual", "Frontend user's guide", "manual"),
]

NAV_GROUPS = [
    ("后端", [
        ("backend/architecture_CN.html", "架构"),
        ("backend/user-manual_CN.html", "使用手册"),
    ]),
    ("前端", [
        ("frontend/architecture_CN.html", "架构"),
        ("frontend/user-manual_CN.html", "使用手册"),
    ]),
]

NAV_GROUPS_EN = [
    ("Backend", [
        ("backend/architecture_EN.html", "Architecture"),
        ("backend/user-manual_EN.html", "User manual"),
    ]),
    ("Frontend", [
        ("frontend/architecture_EN.html", "Architecture"),
        ("frontend/user-manual_EN.html", "User manual"),
    ]),
]


STYLE = r"""
:root{--ink:#172033;--muted:#667085;--line:#d9e0ea;--paper:#fff;--bg:#f3f6fa;--navy:#0b2545;--blue:#0b4f8a;--cyan:#0e7490;--code:#eff4fb;--amber:#fff7e6}
*{box-sizing:border-box}html{scroll-behavior:smooth}body{margin:0;background:var(--bg);color:var(--ink);font-family:"Segoe UI","Microsoft YaHei UI","Microsoft YaHei",Arial,sans-serif;line-height:1.7;font-size:15px}
a{color:var(--blue)}a:hover{color:var(--cyan)}.layout{max-width:1420px;margin:0 auto;display:grid;grid-template-columns:252px minmax(0,1fr);gap:26px;padding:28px}
aside{position:sticky;top:20px;align-self:start;max-height:calc(100vh - 40px);overflow:auto;background:var(--paper);border:1px solid var(--line);border-radius:14px;padding:20px 18px}
.brand{font-weight:750;color:var(--navy);font-size:19px;letter-spacing:.02em}.brand small{display:block;color:var(--muted);font-size:11px;font-weight:500;letter-spacing:.08em;text-transform:uppercase;margin-top:2px}
.home{display:block;margin:16px 0 6px;font-size:13px;text-decoration:none}.nav-group{margin-top:17px}.nav-title{font-size:11px;font-weight:700;color:var(--muted);letter-spacing:.13em;text-transform:uppercase;margin-bottom:5px}.nav-group a{display:block;text-decoration:none;border-radius:7px;padding:5px 9px;font-size:13px;color:#334155}.nav-group a:hover{background:#f1f5f9}.nav-group a.active{background:#e6f0fb;color:#0b4f8a;font-weight:650}
main{background:var(--paper);border:1px solid var(--line);border-radius:16px;box-shadow:0 6px 24px rgba(15,23,42,.045);padding:40px 48px 56px;min-width:0}
.eyebrow{font-size:11px;letter-spacing:.16em;font-weight:750;text-transform:uppercase;color:#0e7490}.doc-title{font-size:34px;line-height:1.25;color:#0b2545;margin:8px 0 6px;letter-spacing:-.01em}.page-kind{color:var(--muted);font-size:13px;margin-bottom:26px}
article h1{display:none}article h2{font-size:25px;line-height:1.35;color:#0b2545;margin:42px 0 16px;padding-bottom:9px;border-bottom:1px solid var(--line);letter-spacing:-.01em;scroll-margin-top:20px}article h3{font-size:18px;color:#123b63;margin:28px 0 10px;scroll-margin-top:20px}article h4{font-size:15px;color:#1f3b57;margin:22px 0 8px}
article p{margin:11px 0}article ul,article ol{padding-left:25px;margin:10px 0}article li{margin:5px 0}strong{font-weight:700;color:#0f2742}
blockquote{margin:16px 0;padding:12px 18px;border-left:4px solid #1a7ea1;background:#f0f8fc;border-radius:0 9px 9px 0;color:#344054}blockquote p{margin:3px 0}blockquote strong{color:#0b4f8a}
code{font-family:"Cascadia Mono",Consolas,"Courier New",monospace;font-size:.9em;background:var(--code);color:#164e63;border-radius:4px;padding:2px 5px;overflow-wrap:anywhere}pre{margin:16px 0;background:#0c1b2a;color:#e5f2fa;border-radius:11px;padding:17px 20px;overflow:auto;line-height:1.6;border:1px solid #16334b}pre code{background:none;color:inherit;padding:0;font-size:13px;overflow-wrap:normal}
table{width:100%;border-collapse:collapse;margin:16px 0 24px;font-size:13.5px;line-height:1.55;display:block;overflow-x:auto}thead,tr{width:100%}thead{background:#eef5fc}th{text-align:left;color:#123b63;font-weight:700;padding:11px 13px;border-bottom:2px solid #c7d8e8;vertical-align:top}td{padding:10px 13px;border-bottom:1px solid #e5eaf1;vertical-align:top}tbody tr:nth-child(even){background:#fafcff}td code{font-size:.9em}
hr{border:0;border-top:1px solid var(--line);margin:28px 0}.doc-footer{display:flex;justify-content:space-between;gap:14px;color:var(--muted);font-size:12px;border-top:1px solid var(--line);padding-top:16px;margin-top:44px}
@media(max-width:900px){.layout{display:block;padding:14px}aside{position:static;max-height:none;margin-bottom:14px;padding:13px 16px}aside nav{display:flex;flex-wrap:wrap;gap:8px;align-items:center}.nav-group{margin:0}.nav-title{display:none}.nav-group a{display:inline-block}.home{margin:4px 8px}.brand{display:inline-block}.brand small{display:inline;margin-left:8px}main{padding:25px 20px}.doc-title{font-size:27px}article h2{font-size:22px}}
@media print{body{background:white}.layout{display:block;max-width:none;padding:0}aside{display:none}main{border:0;box-shadow:none;padding:0}.doc-footer{margin-top:25px}pre{white-space:pre-wrap}table{display:table;font-size:10px}article h2{break-after:avoid}article h3{break-after:avoid}}
"""


def render_doc(rel_out: str, title: str, subtitle: str, kind: str) -> str:
    md_path = ROOT / "docs" / rel_out.replace(".html", ".md")
    source = md_path.read_text(encoding="utf-8")
    english = "_EN." in rel_out
    if not source.lstrip().startswith("# "):
        raise ValueError(f"{md_path}: expected a level-1 title")

    parser = MarkdownIt("commonmark", {"html": False, "linkify": False, "typographer": False})
    parser.enable("table")
    parser.enable("strikethrough")
    rendered = parser.render(source)

    toc: list[tuple[int, str, str]] = []

    def add_heading(match: re.Match[str]) -> str:
        level = int(match.group(1))
        if level not in (2, 3):
            return match.group(0)
        inner = match.group(2)
        ident = f"sec-{len(toc) + 1}"
        text = html.unescape(re.sub(r"<[^>]+>", "", inner)).strip()
        toc.append((level, ident, text))
        return f'<h{level} id="{ident}">{inner}</h{level}>'

    rendered = re.sub(r"<h([234])>(.*?)</h\1>", add_heading, rendered, flags=re.S)

    def local_html_link(match: re.Match[str]) -> str:
        href = match.group(1)
        if re.match(r"^[a-z]+:", href, flags=re.I) or href.startswith("#"):
            return match.group(0)
        clean, sep, fragment = href.partition("#")
        if clean.endswith(".md"):
            clean = clean[:-3] + ".html"
        return 'href="' + clean + (sep + fragment if sep else "") + '"'

    rendered = re.sub(r'href="([^"]+)"', local_html_link, rendered)
    if re.search(r'<a\s[^>]*href="https?://', rendered, flags=re.I):
        raise ValueError(f"{md_path}: guides must be offline; an external link was found")

    links = []
    for group, entries in (NAV_GROUPS_EN if english else NAV_GROUPS):
        links.append(f'<div class="nav-group"><div class="nav-title">{group}</div>')
        for href, label in entries:
            active = ' class="active" aria-current="page"' if href == rel_out else ""
            local_href = posixpath.relpath(href, posixpath.dirname(rel_out))
            links.append(f'<a href="{local_href}"{active}>{label}</a>')
        links.append("</div>")

    toc_links = []
    for level, ident, label in toc:
        toc_links.append(
            f'<a class="toc-{level}" href="#{ident}">{html.escape(label)}</a>'
        )
    toc_style = """
.toc-title{font-size:11px;font-weight:700;color:var(--muted);letter-spacing:.13em;text-transform:uppercase;margin:23px 0 5px}.toc{border-top:1px solid var(--line);padding-top:12px;margin-top:17px}.toc a{display:block;text-decoration:none;color:#526174;font-size:12.5px;line-height:1.45;padding:3px 0 3px 9px}.toc a:hover{color:#0b4f8a}.toc a.toc-3{padding-left:22px;font-size:12px}.toc a.toc-2{font-weight:600}
"""
    return f"""<!doctype html>
<html lang="{'en' if english else 'zh-CN'}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="color-scheme" content="light"><meta name="generator" content="script/build-docs.py">
<title>{html.escape(title)} · CDPT</title>
<style>{STYLE}{toc_style}</style></head><body>
<div class="layout">
<aside><div class="brand">CDPT Docs<small>Engineering handbook</small></div>
<a class="home" href="{posixpath.relpath('README.md' if english else 'README_CN.md', posixpath.dirname(posixpath.join('docs', rel_out)))}">{'Repository README ↗' if english else '仓库 README ↗'}</a>
{''.join(links)}
<nav class="toc" aria-label="{'On this page' if english else '本页目录'}"><div class="toc-title">{'On this page' if english else '本页内容'}</div>{''.join(toc_links)}</nav>
</aside>
<main><div class="eyebrow">CDPT · {html.escape(group_for(rel_out))}</div>
<div class="doc-title">{html.escape(title)}</div><div class="page-kind">{html.escape(subtitle)} · v0.0.1-alpha.1 · 2026-12-31 · offline edition</div>
<article>{rendered}</article>
<div class="doc-footer"><span>CDPT · {'Generated from Markdown · offline edition' if english else '由 Markdown 生成的离线版本'}</span><span>{'CDPT docs generator' if english else 'CDPT 文档构建脚本'}</span></div>
</main></div></body></html>
"""


def group_for(rel: str) -> str:
    if rel.startswith("backend/") and "_EN." in rel:
        return "Backend documentation"
    if rel.startswith("frontend/") and "_EN." in rel:
        return "Frontend documentation"
    return "后端文档" if rel.startswith("backend/") else "前端文档"


def main() -> None:
    for rel, title, subtitle, kind in DOCS:
        output = ROOT / "docs" / rel
        output.write_text(render_doc(rel, title, subtitle, kind), encoding="utf-8", newline="\n")
        print(f"{output.relative_to(ROOT)}  {output.stat().st_size} bytes")


if __name__ == "__main__":
    main()
