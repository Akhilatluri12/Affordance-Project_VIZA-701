#!/bin/bash
# Runs one simulated Task 1 session in the open Unity Editor (Play mode) and prints the session folder.
# usage: run_sim_session.sh <participant number> [stop-after-choice 0/1] [mug name] [resume|start-new|guard]
HERE="$(cd "$(dirname "$0")" && pwd)"
PROJECT="$(cd "$HERE/../../.." && pwd)"
TMP="${TMPDIR:-/tmp}/task1sim_$1.cs"
sed -e "s/__PID__/$1/g" -e "s/__STOPAFTERCHOICE__/${2:-0}/g" -e "s/__MUG__/${3:-}/g" -e "s/__RESUME__/${4:-start-new}/g" "$HERE/simsess.cs.txt" > "$TMP"
cd "$PROJECT"
LOG=~/Library/Logs/Unity/Editor.log
unity command editor.playmode stop >/dev/null 2>&1; sleep 4
unity command editor.playmode start >/dev/null 2>&1
for i in $(seq 1 40); do sleep 2; r=$(unity command script eval --code 'return UnityEngine.Application.isPlaying.ToString();' 2>&1 | tail -1); [ "$r" = "True" ] && break; done
sleep 3; unity command script eval --code 'UnityEditor.EditorApplication.isPaused = false; return "ok";' >/dev/null 2>&1
N0=$(grep -c "\[SimDone\]\|\[SimStop\]" $LOG)
unity command script eval --file "$TMP" >/dev/null 2>&1
for i in $(seq 1 300); do
  [ $(grep -c "\[SimDone\]\|\[SimStop\]" $LOG) -gt $N0 ] && break
  sleep 3
  pl=$(unity command script eval --code 'return UnityEngine.Application.isPlaying.ToString();' 2>&1 | tail -1)
  [ "$pl" = "False" ] && { echo "PLAY MODE ENDED UNEXPECTEDLY after $((i*3)) s"; break; }
  p=$(unity command script eval --code 'return UnityEditor.EditorApplication.isPaused.ToString();' 2>&1 | tail -1); [ "$p" = "True" ] && unity command script eval --code 'UnityEditor.EditorApplication.isPaused = false; return "u";' >/dev/null 2>&1
done
grep "\[SimCheck\]" $LOG | tail -2 | grep -v "^$"; grep "\[SimDone\]\|\[SimStop\]" $LOG | tail -1
unity command editor.playmode stop >/dev/null 2>&1; sleep 3
