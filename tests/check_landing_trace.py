"""Check a single edge drop recorded with STEVE_LOOP_EVIDENCE=1.

Lift the pet by its torso, release it near the chosen wall and let it stand up.
Pass its probe-*.jsonl trace and the side to this script. If it bounced too far
from the edge, repeat the gesture closer to the wall.
"""
import argparse
import json
from pathlib import Path


def check(path, side):
    events = [json.loads(line) for line in path.read_bytes().splitlines() if line]
    work = None
    previous = None
    released = grounded = False
    checks = []
    for event in events:
        kind, data = event["kind"], event["data"]
        if kind == "desktop-change":
            work = data["WorkArea"]
        elif kind == "loop-release":
            previous = None
            released, grounded = True, False
        elif kind == "loop-contact" and released and not data["held"] and data["boundary"] == "Floor":
            grounded = True
        elif kind == "loop-test-target" and data["owner"] == "recovery":
            previous = data
        elif kind == "loop-resume" and previous and work:
            x = data["origin"][0]
            at_edge = x < work["Left"] if side == "left" else x + previous["width"] > work["Right"]
            if at_edge and released and grounded and previous["recoveryPhase"] > 0.85:
                shift = abs(x - previous["originX"])
                if shift > 2:
                    raise ValueError(f"Window shifted {shift} px at the {side} edge")
                checks.append(shift)
            released = grounded = False
            previous = None
    if not checks:
        raise ValueError(f"No completed near-{side} floor recovery in this trace")
    return checks


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace", type=Path)
    parser.add_argument("side", choices=["left", "right"])
    args = parser.parse_args()
    print("Window displacement at handoff (px):", check(args.trace, args.side))
