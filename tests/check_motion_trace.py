"""Inspect a full airborne grab with STEVE_LOOP_EVIDENCE=1 and STEVE_LOOP_TRACE=1.

One trace may include a regrab during recovery. --wall requires contact AFTER
release. Pin distances are against the requested pointer in the solver plane,
not a measure of input-to-photon latency. Use --ppu only for known scales.
"""
import argparse
import json
import math
from pathlib import Path


def statistics(values):
    if not values or not all(math.isfinite(x) for x in values):
        raise ValueError("Missing or non-finite measurements")
    ordered = sorted(values)
    n = len(ordered)
    return dict(n=n, median=ordered[n // 2], p95=ordered[int(.95*n)], worst=ordered[-1])


def check(path, wall=None, ppu=1.0):
    if not math.isfinite(ppu) or ppu <= 0:
        raise ValueError("Invalid scale")
    phases, grips, errors, seams = [], [], [], []
    stage = "ready"
    for row in path.read_bytes().splitlines():
        event = json.loads(row)
        key, data = event["kind"], event["data"]
        if key == "fatal":
            raise ValueError("Engine reported a fatal error")
        if key == "frame-phase":
            if not (data["frames"] > 0 and 0 < data["p50Ms"] <= data["p95Ms"] <= data["worstMs"] < math.inf):
                raise ValueError("Invalid phase timing")
            phases.append(data)
        elif key == "loop-begin":
            if stage not in ("ready", "recovery", "flight") or data["backend"] != "Jolt Physics" or data["physicsHz"] != 240:
                raise ValueError("Invalid grab or unexpected solver")
            stage = "held"
            grips.append(dict(part=data["part"], contacts=[], resumed=False))
        elif key == "loop-grip-sample" and stage == "held":
            errors.append(math.dist(data["requested"][:2], data["anchor"][:2])*ppu)
            seams.append(data["seamError"]*ppu)
        elif key == "loop-release":
            if stage != "held" or data["extraImpulse"] or grips[-1]["part"] != data["part"]:
                raise ValueError("Unpaired release or nonphysical throw")
            stage = "flight"
        elif key == "loop-contact" and stage == "flight" and not data["held"]:
            grips[-1]["contacts"].append(data["boundary"])
        elif key == "loop-stable":
            if stage != "flight" or "Floor" not in grips[-1]["contacts"]:
                raise ValueError("No free floor contact before settling")
            stage = "settled"
        elif key == "loop-recovery":
            if stage != "settled" or data["support"] not in ("LeftArm", "RightArm"):
                raise ValueError("Unexpected recovery")
            grips[-1]["support"] = data["support"]
            stage = "recovery"
        elif key == "loop-resume":
            if stage != "recovery" or data["owner"] != "animation" or not data["autonomous"]:
                raise ValueError("Did not return to autonomous animation")
            grips[-1]["resumed"] = True
            stage = "ready"
    if not grips or stage != "ready" or not grips[-1]["resumed"]:
        raise ValueError("Incomplete airborne gesture")
    if wall and not any(wall in g["contacts"] for g in grips):
        raise ValueError("Missing requested wall contact after release")
    return dict(grips=grips, scale=ppu, pin=statistics(errors),
                seam=statistics(seams), presentation=phases)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace", type=Path)
    parser.add_argument("--wall", choices=["LeftWall", "RightWall", "Ceiling"])
    parser.add_argument("--ppu", type=float, default=1.0, help="Screen pixels per world unit")
    args = parser.parse_args()
    print(json.dumps(check(args.trace, args.wall, args.ppu), indent=2))
