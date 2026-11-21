#!/usr/bin/env python3
"""Curve density regression: a drawing of thousands of free curves must keep all of them.

    python density.py                       # built tools/Make2DTests (build.ps1 -Make2DTests first)
    python density.py --engine python       # tools/hlr_prototype/hlr.py, at smaller sizes

Make2D drops pieces of the same visibility that run along an already kept piece, within 0.15 % of
the drawing diagonal. That distance is a fraction of the whole drawing, so it grows as a drawing
grows while one chord of a tessellated curve does not: past a few thousand curves every chord was
covered by its own neighbours and by the lines crossing it, and the curves came out as dotted
lines. The cases here have nothing to occlude anything, so the answer is known exactly: every
curve must come back whole, as one visible polyline of its full length.

  packed  N arcs packed into a fixed square, so the chords shrink as N grows
  spread  N straight lines on a grid that grows with N, so the drawing (and the distance) grows
  doubled every curve drawn twice: genuine duplicates must still collapse to one

The polyline count is only checked where the curves do not meet: chaining stops at junctions by
design, so the crossing lines of "spread" come back as one polyline per piece between crossings.

Checked at several N so a failure shows at which density it starts. The prototype is pure Python
and runs the same cases an order of magnitude smaller; the smallest N that still fails without the
fix is around 500 packed curves, so both engines cover the regression.
"""
import argparse
import json
import math
import subprocess
import sys
import tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
sys.path.insert(0, str(HERE))

PLAN = {"name": "plan", "type": "parallel", "direction": [0, 0, -1], "up": [0, 1, 0], "origin": [0, 0, 0]}

# Share of the input length that must come back. Not 1.0 exactly: chaining quantises end points.
KEEP = 0.999


def case(name, curves):
    return {"name": name, "tags": ["density"], "creaseAngle": 20.0, "mergeTolerance": 0.0,
            "bodies": [], "curves": curves, "views": [PLAN]}


def packed(n, chords=24):
    """n arcs on a grid inside a fixed 1000 x 1000 square: the more curves, the shorter the chord."""
    cols = int(math.ceil(math.sqrt(n)))
    pitch = 1000.0 / cols
    r = pitch * 0.35
    curves = []
    for i in range(n):
        cx = (i % cols) * pitch + pitch * 0.5
        cy = (i // cols) * pitch + pitch * 0.5
        phase = (i * 0.37) % (2 * math.pi)
        curves.append([c for k in range(chords + 1)
                       for c in (cx + r * math.cos(phase + 1.6 * math.pi * k / chords),
                                 cy + r * math.sin(phase + 1.6 * math.pi * k / chords), 0.0)])
    return case("packed%04d" % n, curves)


def spread(n, pitch=10.0, chord=2.0):
    """n/2 horizontal and n/2 vertical lines a fixed pitch apart, so the drawing grows with n.
    The pitch stays far above a chord but falls below 0.15 % of the diagonal as n grows."""
    half = n // 2
    extent = half * pitch
    steps = int(extent / chord)
    curves = []
    for i in range(half):
        curves.append([c for k in range(steps + 1) for c in (chord * k, i * pitch, 0.0)])
        curves.append([c for k in range(steps + 1) for c in (i * pitch, chord * k, 0.0)])
    return case("spread%04d" % n, curves)


def doubled(n, chords=16):
    """n/2 arcs, each drawn twice: the copies must collapse, leaving half the input length."""
    curves = []
    for i in range(n // 2):
        cx = (i % 40) * 25 + 12
        cy = (i // 40) * 25 + 12
        pts = [c for k in range(chords + 1)
               for c in (cx + 8 * math.cos(k * 0.39), cy + 8 * math.sin(k * 0.39), 0.0)]
        curves.append(pts)
        curves.append(list(pts))
    return case("doubled%04d" % n, curves)


def length(pts):
    return sum(math.dist(pts[i], pts[i + 1]) for i in range(len(pts) - 1))


def input_length(c):
    return sum(length([(cv[3 * k], cv[3 * k + 1], cv[3 * k + 2]) for k in range(len(cv) // 3)])
               for cv in c["curves"])


def run_python(cases, rdir):
    """Drives tools/hlr_prototype/hlr.py the way suite.py run-python does."""
    sys.path.insert(0, str(ROOT / "tools" / "hlr_prototype"))
    import hlr
    for c in cases:
        curves = [[tuple(cv[i:i + 3]) for i in range(0, len(cv), 3)] for cv in c["curves"]]
        view = hlr.View(False, PLAN["direction"], PLAN["up"])
        res = hlr.make2d([], curves, view, crease_angle_deg=c["creaseAngle"])
        out = {"engine": "python", "error": None, "visible": [], "hidden": []}
        for key, lines in (("visible", res.visible_polylines), ("hidden", res.hidden_polylines)):
            for pts, _ in lines:
                out[key].append({"pts": [[p[0], p[1]] for p in pts]})
        (rdir / (c["name"] + "__plan.json")).write_text(json.dumps(out))


def run_cases(cases, engine, folder):
    """Writes the cases, runs the engine, returns {name: (visible length, polyline count)}."""
    cdir = folder / "cases"
    rdir = folder / "results"
    cdir.mkdir(parents=True, exist_ok=True)
    rdir.mkdir(parents=True, exist_ok=True)
    for c in cases:
        (cdir / (c["name"] + ".json")).write_text(json.dumps(c))
    if engine == "csharp":
        exe = ROOT / "tools" / "Make2DTests" / "bin" / "Release" / "Make2DTests.exe"
        if not exe.exists():
            sys.exit(f"{exe} not found. Build it first: .\\build.ps1 -Make2DTests")
        subprocess.run([str(exe), str(cdir), str(rdir)], check=True, stdout=subprocess.DEVNULL)
    else:
        run_python(cases, rdir)
    out = {}
    for c in cases:
        r = json.loads((rdir / (c["name"] + "__plan.json")).read_text())
        out[c["name"]] = (sum(length(l["pts"]) for l in r["visible"]), len(r["visible"]))
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--engine", default="csharp", choices=["csharp", "python"])
    ap.add_argument("--keep", type=float, default=KEEP)
    args = ap.parse_args()

    # The prototype is pure Python: same cases, sizes it can finish in about a minute.
    big = args.engine == "csharp"
    packed_n = (100, 500, 1500, 3000) if big else (100, 500, 1000)
    spread_n = (200, 1000, 3000) if big else (200, 600)
    doubled_n = 3000 if big else 600

    cases, want = [], {}
    for n in packed_n:
        c = packed(n)
        cases.append(c)
        want[c["name"]] = (input_length(c), n)
    for n in spread_n:
        c = spread(n, chord=2.0 if big else 6.0)
        cases.append(c)
        want[c["name"]] = (input_length(c), None)   # crossing lines: chaining stops at junctions
    c = doubled(doubled_n)
    cases.append(c)
    want[c["name"]] = (input_length(c) * 0.5, doubled_n // 2)

    with tempfile.TemporaryDirectory() as tmp:
        got = run_cases(cases, args.engine, Path(tmp))

    bad = 0
    for c in cases:
        name = c["name"]
        expect, lines = want[name]
        have, nlines = got[name]
        share = have / expect if expect else 1.0
        ok = share >= args.keep and (lines is None or nlines == lines)
        bad += not ok
        print(f"  {'ok  ' if ok else 'FAIL'} {name:12s} {100 * share:6.2f} % of the expected length, "
              f"{nlines} polylines ({'any' if lines is None else 'want %d' % lines})")
    print(f"{args.engine}: {len(cases) - bad}/{len(cases)} density cases pass")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
