#!/usr/bin/env python3
"""
Checks Task 1 session folders (pulled from the headset, or written by simulated sessions in the Editor) against the
data workbook's "Individual Measurements" format and the mug-ownership rules.

Usage:
    python3 verify_task1_data.py <session folder> [<session folder> ...]

For each session it checks individual_measurements.csv (the trial file) and participant_metadata.json:
  * exactly the 34 workbook columns A..AH, with the workbook's header names, in order
  * 24 rows: 12 per agent_condition (0/1), 4 per target role in each condition; trials_num 1..24
  * role labels only (Owned / Neutral / AgentOwned) in target_mug and current_mug
  * response_time_sec = initiation_time_sec + execution_time_sec (blank if either is blank)
  * error_rate = sqrt((mug_px - destination_px)^2 + (mug_pz - destination_pz)^2) (blank if an input is blank)
  * wrong_pick_num = 1 exactly when current_mug != target_mug; controller_* and mug_* blank on wrong picks
  * user_owned_mug constant within the session and equal to the chosen mug in participant_metadata.json
  * metadata: the chosen mug is Owned, the three roles are on three different mugs and slots, 24 traceability rows
  * numbers use '.' as the decimal separator
Prints one line per check and exits with 1 if any check fails.
"""
import csv
import json
import math
import os
import sys

HEADER = [
    "PID", "trials_num", "agent_condition", "handedness", "task_type", "miss_num", "retry_count",
    "initiation_time_sec", "execution_time_sec", "response_time_sec", "target_mug", "current_mug", "wrong_pick_num",
    "time_duration", "controller_px", "controller_py", "controller_pz", "controller_rx", "controller_ry", "controller_rz",
    "mug_px", "mug_py", "mug_pz", "mug_rx", "mug_ry", "mug_rz",
    "destination_px", "destination_py", "destination_pz", "destination_rx", "destination_ry", "destination_rz",
    "error_rate", "user_owned_mug",
]
ROLES = {"Owned", "Neutral", "AgentOwned"}
TOL = 2e-6  # values are written with 6 decimals


def num(s):
    return None if s == "" else float(s)


def check_session(folder):
    failures = []

    def check(ok, what):
        print(("  PASS  " if ok else "  FAIL  ") + what)
        if not ok:
            failures.append(what)

    trial_file = os.path.join(folder, "individual_measurements.csv")
    meta_file = os.path.join(folder, "participant_metadata.json")
    with open(trial_file, newline="", encoding="utf-8") as f:
        rows = list(csv.reader(f))
    header, data = rows[0], [r for r in rows[1:] if any(c.strip() for c in r)]
    print(f"{os.path.basename(folder)}: {len(data)} rows")
    check(header == HEADER, "34 columns with the workbook's header names, in order")
    check(all(len(r) == 34 for r in data), "every row has exactly 34 cells")
    rec = [dict(zip(HEADER, r)) for r in data]

    check(len(rec) == 24, "24 trial rows")
    check([int(r["trials_num"]) for r in rec] == list(range(1, len(rec) + 1)), "trials_num runs 1..24 across both conditions")
    pids = {r["PID"] for r in rec}
    check(len(pids) == 1 and all(p.isdigit() for p in pids), f"one integer PID per file ({sorted(pids)})")
    for cond in ("0", "1"):
        rc = [r for r in rec if r["agent_condition"] == cond]
        check(len(rc) == 12, f"agent_condition {cond}: 12 rows")
        for role in sorted(ROLES):
            check(sum(r["target_mug"] == role for r in rc) == 4, f"agent_condition {cond}: 4 trials with target {role}")
    check({r["agent_condition"] for r in rec} <= {"0", "1"}, "agent_condition is 0/1")
    check(all(r["target_mug"] in ROLES for r in rec), "target_mug holds role labels")
    check(all(r["current_mug"] in ROLES or r["current_mug"] == "" for r in rec), "current_mug holds role labels (or blank if nothing was grabbed)")
    check(all(r["task_type"] == "pick_and_place" for r in rec), "task_type = pick_and_place")
    check(all(r["handedness"] in ("left", "right") for r in rec), "handedness left/right")
    check(all("," not in c for r in data for c in r[:33]) and all(
        c == "" or c.replace(".", "", 1).replace("-", "", 1).replace("E", "", 1).replace("e", "", 1).replace("+", "", 1).isdigit()
        for r in data for i, c in enumerate(r) if HEADER[i] not in ("handedness", "task_type", "target_mug", "current_mug", "user_owned_mug")),
        "numbers use '.' as the decimal separator")

    ok_rt = ok_err = ok_wrong = ok_blank = True
    for r in rec:
        h, i, j = num(r["initiation_time_sec"]), num(r["execution_time_sec"]), num(r["response_time_sec"])
        if h is None or i is None:
            ok_rt &= j is None
        else:
            ok_rt &= j is not None and abs(j - (h + i)) <= TOL
        mx, mz, dx, dz, e = (num(r[k]) for k in ("mug_px", "mug_pz", "destination_px", "destination_pz", "error_rate"))
        if None in (mx, mz, dx, dz):
            ok_err &= e is None
        else:
            ok_err &= e is not None and abs(e - math.hypot(mx - dx, mz - dz)) <= TOL
        wrong = r["current_mug"] != "" and r["current_mug"] != r["target_mug"]
        ok_wrong &= int(r["wrong_pick_num"]) == (1 if wrong else 0)
        if wrong:
            ok_blank &= all(r[k] == "" for k in HEADER[14:26])
    check(ok_rt, "response_time_sec = initiation_time_sec + execution_time_sec")
    check(ok_err, "error_rate = horizontal distance mug -> destination")
    check(ok_wrong, "wrong_pick_num = 1 exactly when current_mug != target_mug")
    check(ok_blank, f"controller_* and mug_* blank on wrong picks ({sum(r['current_mug'] not in ('', r['target_mug']) for r in rec)} wrong picks)")
    owned = {r["user_owned_mug"] for r in rec}
    check(len(owned) == 1 and "" not in owned, f"user_owned_mug constant within the session ({sorted(owned)})")

    with open(meta_file, encoding="utf-8") as f:
        meta = json.load(f)
    entries = {e["role"]: e for e in meta["assignment"]}
    check(set(entries) == ROLES, "metadata: all three roles assigned")
    check(entries.get("Owned", {}).get("mugName") == meta["chosenMugName"], "metadata: the chosen mug is Owned")
    check(meta["chosenMugName"] in owned, "metadata: chosen mug = user_owned_mug")
    check(len({e["mugName"] for e in entries.values()}) == 3 and len({e["slot"] for e in entries.values()}) == 3,
          "metadata: three different mugs in three different slots")
    check(len(meta.get("trials", [])) == len(rec), "metadata: one traceability entry per trial row")
    for k in ("pid", "chosenMugSlot", "assignmentSeed", "selectionTimestampUtc", "restored", "buildVersion"):
        check(k in meta, f"metadata has {k}")
    return failures, meta, rec


def main(argv):
    if len(argv) < 2:
        print(__doc__)
        return 2
    all_fail = []
    summary = []
    for folder in argv[1:]:
        fails, meta, rec = check_session(folder)
        all_fail += fails
        summary.append((meta["participantId"], meta["chosenMugName"], meta["chosenMugSlot"],
                        {e["role"]: f'{e["mugName"]} ({e["slot"]})' for e in meta["assignment"]}, meta["assignmentSeed"], meta["restored"]))
        print()
    print("Role assignment per session:")
    for pid, name, slot, roles, seed, restored in summary:
        print(f"  {pid}: chose {name} ({slot}); Neutral = {roles['Neutral']}; AgentOwned = {roles['AgentOwned']}; seed {seed}; restored={restored}")
    print("\nRESULT:", "ALL CHECKS PASSED" if not all_fail else f"{len(all_fail)} CHECK(S) FAILED")
    return 0 if not all_fail else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
