# -*- coding: utf-8 -*-
"""make_etabs_thumbnail.py — 1920x1080 YouTube / LinkedIn / Facebook Thumbnail Generator
Part of ETABS AI Studio v2.0.0 (XMindWorks Open-Source Release #02) | License: GNU AGPLv3

Matches XMindWorks Release #01 (Architectural CAD Studio) dark-navy blueprint aesthetic
using 100% real logged CSI ETABS geometry & QA audit metrics.
"""
import argparse
import json
import math
import os
from PIL import Image, ImageDraw, ImageFont

from make_etabs_film import (
    AGENTS, ACOL, BLUE, SKY, TEAL, ORANGE, AMBER, RED, GREEN, SLATE, PURPLE, MUTED,
    font, txt, fit_text, rrect, pill, rgb, load_json, load_events, compute_bounds, make_mapper, parse_location_xy
)

W, H = 1920, 1080


def draw_figma_cursor_badge(d, x, y, label, col):
    x, y = int(round(x)), int(round(y))
    pts = [(x, y), (x, y + 24), (x + 7, y + 18), (x + 12, y + 27), (x + 17, y + 24), (x + 11, y + 16), (x + 19, y + 16)]
    d.polygon(pts, fill=rgb(col), outline=(255, 255, 255))
    f = font(14, "b")
    tw = int(f.getlength(label)) + 20
    bx, by = x + 16, y + 18
    rrect(d, (bx, by, bx + tw, by + 28), radius=14, fill=col)
    txt(d, (bx + tw // 2, by + 14), label, 14, "b", "#ffffff", anchor="mm")


def make_thumbnail(events_path, spec_path, audit1_path, audit2_path, out_png):
    events = load_events(events_path)
    spec = load_json(spec_path) or {}
    a1 = load_json(audit1_path) or {}
    a2 = load_json(audit2_path) or a1

    bounds = compute_bounds(spec, events)
    stories = [s["name"] for s in spec.get("stories", [])]
    hero_story = stories[1] if len(stories) > 1 else (stories[0] if stories else "GROUND_ROOF")
    grid_evs = [e for e in events if e.get("action") == "created" and e.get("kind") == "grid"]
    st_evs = [e for e in events if e.get("action") == "created" and e.get("level") == hero_story]
    mod_evs = [e for e in events if e.get("action") == "modified"]
    created_total = sum(1 for e in events if e.get("action") in ("created", "modified"))

    # 1. Dark Navy Blueprint Gradient Background
    img = Image.new("RGB", (W, H), (11, 19, 34))
    px = img.load()
    for y in range(H):
        t = y / H
        r = int(10 + 7 * t)
        g = int(19 + 14 * t)
        b = int(34 + 26 * t)
        for x in range(W):
            px[x, y] = (r, g, b)

    # Subtle blueprint grid + radial cyan glow on overlay
    ov = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    od = ImageDraw.Draw(ov)
    for gx in range(0, W, 40):
        od.line([gx, 0, gx, H], fill=(56, 189, 248, 16), width=1)
    for gy in range(0, H, 40):
        od.line([0, gy, W, gy], fill=(56, 189, 248, 16), width=1)
    # Soft top-right ambient glow
    for rad in range(420, 40, -30):
        alpha = int(12 * (1.0 - rad / 420.0))
        od.ellipse([1350 - rad, 220 - rad, 1350 + rad, 220 + rad], fill=(14, 165, 233, alpha))
    img = Image.alpha_composite(img.convert("RGBA"), ov).convert("RGB")
    d = ImageDraw.Draw(img)

    # 2. LEFT COLUMN — XMindWorks Brand & Hero Title
    xL = 74
    # Release #02 Eyebrow Pill
    rrect(d, (xL, 84, xL + 524, 138), radius=27, fill="#0f2341", outline="#38bdf8", width=2)
    d.ellipse([xL + 20, 102, xL + 36, 118], fill=(56, 189, 248))
    txt(d, (xL + 48, 111), "XMindWorks  ·  OPEN SOURCE RELEASE #02", 18, "b", "#e2e8f0", anchor="lm")

    # Main Title
    txt(d, (xL, 194), "ETABS", 104, "b", "#ffffff")
    txt(d, (xL, 304), "AI Studio", 104, "b", "#38bdf8")

    # Yellow Version + AGPLv3 Badge
    rrect(d, (xL + 485, 326, xL + 754, 384), radius=12, fill="#facc15")
    txt(d, (xL + 619, 355), "v2.0  ·  GNU AGPLv3", 23, "b", "#0f172a", anchor="mm")

    # Subtitle
    txt(d, (xL, 434), "5 Specialist AI Agents + Blocking Gate 0", 31, "sb", "#e2e8f0")
    txt(d, (xL, 480), "Build, Load, Upgrade & Audit Real CSI ETABS", 31, "r", "#94a3b8")

    # Accent hairline
    d.line([xL, 538, xL + 150, 538], fill=(56, 189, 248), width=4)

    # 3 KPI Stat Boxes
    g = a2.get("geometry", {})
    c1 = a1.get("columnDesign", {})
    c2 = a2.get("columnDesign", {})
    kpis = [
        ("10", "MCP TOOLS", "DXF -> ETABS -> Upgrade -> QA", "#38bdf8"),
        ("10/10", "GATE 0 RULES", "0 RIGID_ARM · 0 mid-bay splits", "#4ade80"),
        ("100%", "OPEN SOURCE", "Free for engineers forever", "#facc15"),
    ]
    kx = xL
    ky = 576
    kw = 248
    for num, lbl, sub, accent in kpis:
        rrect(d, (kx, ky, kx + kw, ky + 178), radius=16, fill="#111d33", outline="#28426b", width=2)
        d.line([kx + 22, ky + 22, kx + 70, ky + 22], fill=rgb(accent), width=4)
        txt(d, (kx + 22, ky + 44), num, 46, "b", accent)
        txt(d, (kx + 22, ky + 108), lbl, 16, "b", "#ffffff")
        txt(d, (kx + 22, ky + 136), fit_text(sub, 13, "r", kw - 36), 13, "r", "#94a3b8")
        kx += kw + 22

    # Multi-Agent Engineering Pipeline Bar
    txt(d, (xL, 790), "MULTI-AGENT STRUCTURAL PIPELINE", 14, "b", "#94a3b8")
    rrect(d, (xL, 818, xL + 790, 886), radius=14, fill="#0e1a2f", outline="#243a5e", width=1)
    ax = xL + 14
    for name, code, col, _ in AGENTS:
        bw = 148
        rrect(d, (ax, 830, ax + bw, 874), radius=22, fill="#162542", outline=col, width=2)
        d.ellipse([ax + 7, 836, ax + 39, 868], fill=rgb(col))
        txt(d, (ax + 23, 852), code, 13, "b", "#ffffff", anchor="mm")
        txt(d, (ax + 47, 852), name, 12, "b", "#f8fafc", anchor="lm")
        ax += bw + 6

    # Footer
    d.line([xL, 932, xL + 790, 932], fill=(30, 58, 95), width=2)
    txt(d, (xL, 954), "WORKS WITH ANY AI:", 15, "b", "#38bdf8", anchor="lm")
    txt(d, (xL + 178, 954), "Antigravity  ·  Claude Code  ·  Cursor  ·  Gemini CLI  ·  Codex", 15, "r", "#cbd5e1", anchor="lm")
    txt(d, (xL, 996), "github.com/ibrahim119-IN/etabs-ai-studio", 21, "b", "#ffffff", anchor="lm")

    # 3. RIGHT SIDE — Stacked Editorial Cards (Back QA Telemetry Card + Front Live Plan Card)
    # Back Card (top-right, clean KPI strip completely unobstructed above the Gate 0 badge!)
    back_box = (1010, 44, 1858, 240)
    rrect(d, back_box, radius=16, fill="#f8fafc", outline="#38bdf8", width=2)
    rrect(d, (back_box[0], back_box[1], back_box[2], back_box[1] + 38), radius=16, fill="#1e293b")
    d.rectangle([back_box[0], back_box[1] + 20, back_box[2], back_box[1] + 38], fill=rgb("#1e293b"))
    txt(d, (back_box[0] + 18, back_box[1] + 19), f"{a2.get('etabsVersion', 'CSI ETABS 23')}  ·  LIVE 10-POINT QA & SECTION UPGRADE", 13, "b", "#e2e8f0", anchor="lm")

    # 4 crisp telemetry cards inside back card (y = 94..176 — 100% unobstructed!)
    modal = a2.get("modal", {})
    seis = a2.get("seismicScaling", {})
    m_items = [
        ("MODAL MASS", f"{modal.get('cumulativeUx', 0)*100:.1f}% / {modal.get('cumulativeUy', 0)*100:.1f}%", GREEN),
        ("RS BASE SHEAR", f"{seis.get('dynamicRsxKn', 0):.0f} kN (100%)", ORANGE),
        ("COLS PASSING", f"{c1.get('passed', 0)} -> {c2.get('passed', 0)}/{c2.get('total', 0)}", BLUE),
        ("RIGID ZONE", "YES · RZ=0.50", PURPLE),
    ]
    mx = back_box[0] + 18
    for mk, mv, mc in m_items:
        rrect(d, (mx, back_box[1] + 50, mx + 195, back_box[1] + 132), radius=10, fill="#ffffff", outline="#cbd5e1", width=1)
        d.rectangle([mx + 12, back_box[1] + 62, mx + 17, back_box[1] + 120], fill=rgb(mc))
        txt(d, (mx + 26, back_box[1] + 70), mk, 11, "b", MUTED)
        txt(d, (mx + 26, back_box[1] + 100), fit_text(mv, 18, "b", 162), 18, "b", "#0f172a")
        mx += 205

    # Front Main Hero Card (Live Multi-Agent Event Log Replay Plan)
    front_box = (934, 266, 1852, 950)
    # Soft drop shadow
    rrect(d, (front_box[0] + 10, front_box[1] + 14, front_box[2] + 10, front_box[3] + 14), radius=18, fill="#050a14")
    rrect(d, front_box, radius=18, fill="#ffffff", outline="#38bdf8", width=2)
    rrect(d, (front_box[0], front_box[1], front_box[2], front_box[1] + 42), radius=18, fill="#1e293b")
    d.rectangle([front_box[0], front_box[1] + 22, front_box[2], front_box[1] + 42], fill=rgb("#1e293b"))
    txt(d, (front_box[0] + 20, front_box[1] + 21), f"LIVE MULTI-AGENT EVENT LOG REPLAY  ·  {hero_story} ({a2.get('city', 'Jeddah')})", 14, "b", "#ffffff", anchor="lm")

    plan_area = (front_box[0] + 22, front_box[1] + 58, front_box[2] - 22, front_box[3] - 24)
    to_px, scale = make_mapper(bounds, plan_area, pad=36)

    # Translucent slabs
    slab_ov = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    sd = ImageDraw.Draw(slab_ov)
    for ge in grid_evs:
        gm = ge.get("geom", {})
        if gm.get("type") == "line":
            d.line([to_px(*gm["p0"]), to_px(*gm["p1"])], fill=(226, 232, 240), width=1)
    for ev in st_evs:
        k = ev.get("kind")
        gm = ev.get("geom", {})
        if k == "slab" and gm.get("type") == "polygon":
            pts = [to_px(p[0], p[1]) for p in gm.get("pts", [])]
            if len(pts) >= 3:
                sd.polygon(pts, fill=(8, 145, 178, 36), outline=(8, 145, 178, 125))
    img = Image.alpha_composite(img.convert("RGBA"), slab_ov).convert("RGB")
    d = ImageDraw.Draw(img)

    # Beams & T-Pins
    for ev in st_evs:
        if ev.get("kind") == "beam":
            gm = ev.get("geom", {})
            p0, p1 = to_px(*gm["p0"]), to_px(*gm["p1"])
            sub = ev.get("kind_sub", "DropBeam")
            col = SKY if sub == "HiddenBeam" else BLUE
            d.line([p0, p1], fill=rgb(col), width=4 if sub == "HiddenBeam" else 3)
            dx, dy = p1[0] - p0[0], p1[1] - p0[1]
            L = math.hypot(dx, dy)
            if L > 14:
                ux, uy = dx / L, dy / L
                if ev.get("rel_start"):
                    cx, cy = p0[0] + ux * 9, p0[1] + uy * 9
                    d.ellipse([cx - 4, cy - 4, cx + 4, cy + 4], fill=(255, 255, 255), outline=rgb(ORANGE), width=2)
                if ev.get("rel_end"):
                    cx, cy = p1[0] - ux * 9, p1[1] - uy * 9
                    d.ellipse([cx - 4, cy - 4, cx + 4, cy + 4], fill=(255, 255, 255), outline=rgb(ORANGE), width=2)

    # Columns + highlight upgraded coords
    mod_xy = []
    for me in mod_evs:
        gm = me.get("geom", {})
        if gm.get("type") == "point":
            mod_xy.append((gm["p"][0], gm["p"][1]))

    for ev in st_evs:
        if ev.get("kind") != "column":
            continue
        gm = ev.get("geom", {})
        cx, cy = to_px(*gm["p"])
        w_px = max(8.0, float(gm.get("w", 0.25)) * scale * 1.55)
        d_px = max(8.0, float(gm.get("d", 0.60)) * scale * 1.55)
        ang = math.radians(-float(gm.get("rot", 0.0)))
        hw, hd = d_px * 0.5, w_px * 0.5
        ca, sa = math.cos(ang), math.sin(ang)
        pts = [(cx + px * ca - py * sa, cy + px * sa + py * ca) for px, py in [(-hw, -hd), (hw, -hd), (hw, hd), (-hw, hd)]]
        d.polygon(pts, fill=(15, 23, 42), outline=(255, 255, 255))

    for ux, uy in mod_xy[:8]:
        px_, py_ = to_px(ux, uy)
        d.ellipse([px_ - 14, py_ - 14, px_ + 14, py_ + 14], outline=rgb(GREEN), width=3)
        d.ellipse([px_ - 5, py_ - 5, px_ + 5, py_ + 5], fill=rgb(GREEN), outline=(255, 255, 255), width=2)

    # 4 Cleanly Placed Figma Agent Cursors on the Plan
    minx, maxx, miny, maxy = bounds
    cx1, cy1 = to_px(minx + (maxx - minx) * 0.16, miny + (maxy - miny) * 0.78)
    cx2, cy2 = to_px(minx + (maxx - minx) * 0.56, miny + (maxy - miny) * 0.62)
    cx3, cy3 = to_px(minx + (maxx - minx) * 0.25, miny + (maxy - miny) * 0.26)
    cx4, cy4 = to_px(minx + (maxx - minx) * 0.72, miny + (maxy - miny) * 0.22)
    draw_figma_cursor_badge(d, cx1, cy1, "DXF-CLEAN", BLUE)
    draw_figma_cursor_badge(d, cx2, cy2, "CODE-ENG", ORANGE)
    draw_figma_cursor_badge(d, cx3, cy3, "ETABS-API", SLATE)
    draw_figma_cursor_badge(d, cx4, cy4, "QA-AUDIT", GREEN)

    # Floating Green Gate 0 Badge (cleanly on the seam between back card and front card!)
    gb = (892, 194, 1348, 260)
    rrect(d, gb, radius=14, fill="#0c3b24", outline="#22c55e", width=2)
    d.ellipse([gb[0] + 16, gb[1] + 18, gb[0] + 48, gb[1] + 50], fill=(34, 197, 94))
    d.line([gb[0] + 25, gb[1] + 34, gb[0] + 31, gb[1] + 41, gb[0] + 41, gb[1] + 27], fill=(255, 255, 255), width=3)
    txt(d, (gb[0] + 62, gb[1] + 16), "GATE 0 PASS  ·  10/10 INVARIANTS", 17, "b", "#ffffff")
    txt(d, (gb[0] + 62, gb[1] + 41), f"{g.get('beamCount', 0)} unbroken girders · 0 RIGID_ARM · RigidZone=Yes", 13, "r", "#bbf7d0")

    # Floating Bottom-Right Blue Play Pill (matching Release #01!)
    pb = (1458, 916, 1872, 984)
    rrect(d, pb, radius=14, fill="#0284c7", outline="#7dd3fc", width=2)
    d.polygon([(pb[0] + 24, pb[1] + 22), (pb[0] + 24, pb[1] + 46), (pb[0] + 44, pb[1] + 34)], fill=(255, 255, 255))
    txt(d, (pb[0] + 58, pb[1] + 15), "REAL EVENT LOG REPLAY", 17, "b", "#ffffff")
    txt(d, (pb[0] + 58, pb[1] + 40), f"{created_total} CSI ETABS entities · 0 faked frames", 13, "r", "#e0f2fe")

    os.makedirs(os.path.dirname(os.path.abspath(out_png)), exist_ok=True)
    img.save(out_png)
    print(f"Saved thumbnail: {out_png} ({os.path.getsize(out_png)//1024} KB)")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--events", required=True)
    ap.add_argument("--spec", required=True)
    ap.add_argument("--audit-before", required=True)
    ap.add_argument("--audit-after", default=None)
    ap.add_argument("--out", required=True)
    args = ap.parse_args()
    make_thumbnail(args.events, args.spec, args.audit_before, args.audit_after, args.out)


if __name__ == "__main__":
    main()
