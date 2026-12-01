#!/bin/bash
# Mug-choice verification: 6 new sessions (each mug chosen twice), restart tests and the guard test.
HERE="$(cd "$(dirname "$0")" && pwd)"
R="$HERE/run_sim_session.sh"
B="blue mug with the birds"; F="flowered mug"; S="striped red and blue mug"
echo "### six new sessions"
i=0; for m in "$B" "$F" "$S" "$B" "$F" "$S"; do p=$((11+i)); i=$((i+1)); echo "== P$p chooses $m"; "$R" $p 0 "$m" start-new; done
echo "### A: interrupted -> Resume"
"$R" 20 1 "$F" start-new; "$R" 20 1 "$S" resume
echo "### B: interrupted -> Start new"
"$R" 21 1 "$B" start-new; "$R" 21 1 "$S" start-new
echo "### C: completed session reused (P11 again)"
"$R" 11 1 "$S" resume
echo "### D: P0 reused three times"
"$R" 0 1 "$B" start-new; "$R" 0 1 "$F" start-new; "$R" 0 1 "$S" start-new
echo "### guard"
"$R" 23 1 "" guard
echo "### done"
