#!/usr/bin/env python3
"""Verify two Lab6Experience.Observation snapshots from separate Play runs.

Usage: python Tools/Lab6/verify_persistence.py save.json restore.json [--output result.json]

This checks supplied runtime observations; it does not run Meta APIs, authenticate
the observations, or establish validation on a physical headset.
"""

import argparse
from datetime import datetime, timezone
import json
import math
from pathlib import Path
import re
import sys
import uuid


EXPECTED_GAP_METERS = 0.002
GAP_TOLERANCE_METERS = 0.005
POSITION_TOLERANCE_METERS = 0.02
ROTATION_TOLERANCE_DEGREES = 2.0
MAX_INPUT_BYTES = 4 * 1024 * 1024
WALL_LABELS = {"WALL_FACE", "INVISIBLE_WALL_FACE", "INNER_WALL_FACE"}


class Checks:
    def __init__(self):
        self.items = []

    def add(self, name, passed, detail):
        self.items.append({"name": name, "passed": bool(passed), "detail": detail})


def reject_constant(value):
    raise ValueError("Non-finite JSON number: " + value)


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Duplicate JSON key: " + key)
        result[key] = value
    return result


def read_snapshot(path):
    if path.stat().st_size > MAX_INPUT_BYTES:
        raise ValueError("Snapshot exceeds the 4 MiB size limit")
    result = json.loads(path.read_text(encoding="utf-8-sig"),
                        parse_constant=reject_constant, object_pairs_hook=unique_object)
    if not isinstance(result, dict):
        raise ValueError("Expected a Lab6Experience.Observation JSON object")
    return result


def finite_number(value):
    if type(value) not in (int, float):
        return False
    try:
        return math.isfinite(value)
    except (OverflowError, ValueError):
        return False


def positive_integer(value):
    return type(value) is int and value >= 1


def valid_guid(value):
    if not isinstance(value, str) or not value.strip():
        return None
    try:
        parsed = uuid.UUID(value.strip())
        return parsed if parsed.int != 0 else None
    except (ValueError, AttributeError):
        return None


def vector(value, keys):
    if not isinstance(value, dict) or not all(finite_number(value.get(k)) for k in keys):
        return None
    return tuple(float(value[k]) for k in keys)


def quaternion(value):
    components = vector(value, "xyzw")
    if components is None:
        return None
    magnitude = math.hypot(*components)
    # Unity serializes rotations as unit quaternions. Reject corrupt or zero data.
    if not math.isfinite(magnitude) or abs(magnitude - 1.0) > 0.01:
        return None
    return tuple(component / magnitude for component in components)


def labels(value):
    return set(re.split(r"[,|\s]+", value)) if isinstance(value, str) else set()


def inspect_snapshot(checks, phase, data):
    prefix = phase + "."
    for field in ("xrReady", "headTracked", "leftTracked", "rightTracked",
                  "passthroughSupported", "passthroughInitialized", "passthroughExtensionEnabled"):
        checks.add(prefix + field, data.get(field) is True, field + "=" + repr(data.get(field)))
    for field in ("passthroughResumes", "rooms", "floors", "walls", "tables", "runtimeAnchors"):
        checks.add(prefix + field, positive_integer(data.get(field)), field + "=" + repr(data.get(field)))
    invalid = data.get("invalidHandles")
    checks.add(prefix + "no_invalid_runtime_handles", type(invalid) is int and invalid == 0,
               "invalidHandles=" + repr(invalid))

    diagnostics = data.get("sceneAnchors")
    diagnostic_list = isinstance(diagnostics, list) and len(diagnostics) > 0
    valid_entries = []
    if diagnostic_list:
        valid_entries = [item for item in diagnostics if isinstance(item, dict)
                         and item.get("hasValidHandle") is True
                         and valid_guid(item.get("uuid")) is not None
                         and valid_guid(item.get("roomUuid")) is not None]
    checks.add(prefix + "runtime_anchor_diagnostics", diagnostic_list and len(valid_entries) == len(diagnostics),
               "Valid runtime handles with nonzero anchor/room UUIDs: " + str(len(valid_entries))
               + "; reported entries: " + str(len(diagnostics) if isinstance(diagnostics, list) else "missing"))
    runtime_count = data.get("runtimeAnchors")
    checks.add(prefix + "runtime_anchor_count_supported",
               positive_integer(runtime_count) and runtime_count <= len(valid_entries),
               "runtimeAnchors=" + repr(runtime_count) + "; valid diagnostics=" + str(len(valid_entries)))
    semantic_labels = set().union(*(labels(item.get("labels")) for item in valid_entries)) if valid_entries else set()
    checks.add(prefix + "runtime_semantic_surfaces",
               "FLOOR" in semantic_labels and bool(WALL_LABELS & semantic_labels) and "TABLE" in semantic_labels,
               "Runtime semantic labels: " + ", ".join(sorted(semantic_labels)))
    table_uuid = valid_guid(data.get("tableUuid"))
    selected_table = table_uuid is not None and any(valid_guid(item.get("uuid")) == table_uuid
                                                   and "TABLE" in labels(item.get("labels"))
                                                   for item in valid_entries)
    checks.add(prefix + "selected_table_is_runtime_anchor", selected_table,
               "tableUuid=" + repr(data.get("tableUuid")))

    for field in ("objectPlaced", "anchorCreated", "anchorLocalized", "anchorTracked"):
        checks.add(prefix + field, data.get(field) is True, field + "=" + repr(data.get(field)))
    gap = data.get("surfaceGapMeters")
    checks.add(prefix + "object_on_table_surface",
               finite_number(gap) and abs(gap - EXPECTED_GAP_METERS) <= GAP_TOLERANCE_METERS,
               "surfaceGapMeters=" + repr(gap) + "; required 0.002 +/- 0.005 m")
    checks.add(prefix + "valid_saved_uuid", valid_guid(data.get("savedUuid")) is not None,
               "savedUuid=" + repr(data.get("savedUuid")))
    checks.add(prefix + "valid_anchor_in_table_position", vector(data.get("anchorInTable"), "xyz") is not None,
               "anchorInTable=" + repr(data.get("anchorInTable")))
    checks.add(prefix + "valid_anchor_in_table_rotation", quaternion(data.get("anchorRotationInTable")) is not None,
               "anchorRotationInTable=" + repr(data.get("anchorRotationInTable")))


def compare_snapshots(checks, saved, restored):
    save_run, restore_run = saved.get("runId"), restored.get("runId")
    valid_runs = all(isinstance(value, str) and value.strip() for value in (save_run, restore_run))
    checks.add("two_distinct_play_runs", valid_runs and save_run.strip() != restore_run.strip(),
               "save runId=" + repr(save_run) + "; restore runId=" + repr(restore_run))
    checks.add("first_run_saved", saved.get("anchorState") == "Saved" and positive_integer(saved.get("saves")),
               "anchorState=" + repr(saved.get("anchorState")) + "; saves=" + repr(saved.get("saves")))
    checks.add("second_run_restored", restored.get("restored") is True
               and restored.get("anchorState") == "Restored" and positive_integer(restored.get("loads")),
               "restored=" + repr(restored.get("restored")) + "; anchorState=" + repr(restored.get("anchorState"))
               + "; loads=" + repr(restored.get("loads")))
    save_uuid, restore_uuid = valid_guid(saved.get("savedUuid")), valid_guid(restored.get("savedUuid"))
    checks.add("same_saved_anchor_uuid", save_uuid is not None and save_uuid == restore_uuid,
               "save=" + repr(saved.get("savedUuid")) + "; restore=" + repr(restored.get("savedUuid")))
    save_table, restore_table = valid_guid(saved.get("tableUuid")), valid_guid(restored.get("tableUuid"))
    checks.add("same_selected_table_uuid", save_table is not None and save_table == restore_table,
               "save=" + repr(saved.get("tableUuid")) + "; restore=" + repr(restored.get("tableUuid")))

    a, b = vector(saved.get("anchorInTable"), "xyz"), vector(restored.get("anchorInTable"), "xyz")
    position_error = math.dist(a, b) if a is not None and b is not None else None
    checks.add("anchor_in_table_position_agrees", position_error is not None
               and math.isfinite(position_error) and position_error <= POSITION_TOLERANCE_METERS,
               "position error=" + (format(position_error, ".9g") if position_error is not None else "unavailable")
               + " m; maximum 0.02 m")
    qa, qb = quaternion(saved.get("anchorRotationInTable")), quaternion(restored.get("anchorRotationInTable"))
    rotation_error = None
    if qa is not None and qb is not None:
        # q and -q represent the same rotation; compare the shortest angular distance.
        dot = min(1.0, max(0.0, abs(sum(x * y for x, y in zip(qa, qb)))))
        rotation_error = math.degrees(2.0 * math.acos(dot))
    checks.add("anchor_in_table_rotation_agrees", rotation_error is not None
               and rotation_error <= ROTATION_TOLERANCE_DEGREES,
               "rotation error=" + (format(rotation_error, ".9g") if rotation_error is not None else "unavailable")
               + " degrees; maximum 2 degrees")
    return {"anchorInTablePositionErrorMeters": position_error if position_error is not None
            and math.isfinite(position_error) else None, "anchorInTableRotationErrorDegrees": rotation_error}


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("save", type=Path, help="Observation after saving the anchor in the first Play run")
    parser.add_argument("restore", type=Path, help="Observation after restoring it in a different Play run")
    parser.add_argument("--output", type=Path, help="Also write the JSON summary to this path")
    args = parser.parse_args(argv)
    checks = Checks()
    snapshots = {}
    for phase, path in (("save", args.save), ("restore", args.restore)):
        try:
            snapshots[phase] = read_snapshot(path)
            checks.add(phase + ".read_json", True, str(path.resolve()))
        except (OSError, ValueError, RecursionError) as error:
            checks.add(phase + ".read_json", False, str(error))
    for phase, data in snapshots.items():
        inspect_snapshot(checks, phase, data)
    metrics = {}
    if len(snapshots) == 2:
        metrics = compare_snapshots(checks, snapshots["save"], snapshots["restore"])
    else:
        checks.add("two_play_comparison_available", False, "Both valid JSON observations are required")
    output_allowed = args.output is not None
    if args.output is not None and args.output.resolve() in (args.save.resolve(), args.restore.resolve()):
        output_allowed = False
        checks.add("output_preserves_source_evidence", False, "--output must not overwrite an input snapshot")
    failed = sum(not item["passed"] for item in checks.items)
    report = {
        "schemaVersion": 1,
        "verifiedUtc": datetime.now(timezone.utc).isoformat(),
        "scope": "Consistency of supplied Lab6Experience runtime observations from two Play runs; not hardware validation or provenance verification.",
        "saveObservation": str(args.save.resolve()),
        "restoreObservation": str(args.restore.resolve()),
        "passed": failed == 0,
        "totalChecks": len(checks.items),
        "passedChecks": len(checks.items) - failed,
        "failedChecks": failed,
        "thresholds": {"surfaceGapMeters": EXPECTED_GAP_METERS, "surfaceGapToleranceMeters": GAP_TOLERANCE_METERS,
                       "anchorPositionToleranceMeters": POSITION_TOLERANCE_METERS,
                       "anchorRotationToleranceDegrees": ROTATION_TOLERANCE_DEGREES},
        "metrics": metrics,
        "checks": checks.items,
    }
    output_error = None
    if output_allowed:
        try:
            args.output.parent.mkdir(parents=True, exist_ok=True)
            args.output.write_text(json.dumps(report, ensure_ascii=True, allow_nan=False, indent=2) + "\n", encoding="utf-8")
        except OSError as error:
            output_error = str(error)
            checks.add("write_output", False, output_error)
            report.update(passed=False, totalChecks=len(checks.items), failedChecks=failed + 1)
    for check in checks.items:
        print(("PASS" if check["passed"] else "FAIL") + " " + check["name"] + ": "
              + json.dumps(check["detail"], ensure_ascii=True))
    print("JSON_SUMMARY")
    print(json.dumps(report, ensure_ascii=True, allow_nan=False, indent=2))
    return 0 if report["passed"] and output_error is None else 1


if __name__ == "__main__":
    sys.exit(main())
