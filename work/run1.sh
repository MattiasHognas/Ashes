#!/bin/bash
# usage: run1.sh <compiler-dir> <test.ash> <tag>   (env carries the variant switches)
# prints: name status live
ulimit -s 1048576; ulimit -c 0
S0=$1; T=$2; TAG=$3
W=/home/mattias/Documents/source/Ashes/.claude/worktrees/r30-design/work/out/$TAG
mkdir -p $W
N=$(basename $T .ash)
exp=$(grep -m1 '^// expect: ' $T | sed 's|^// expect: ||; s/[[:space:]]*$//')
code=$(grep -m1 '^// exit: ' $T | sed 's|^// exit: ||'); code=${code:-0}
if ! systemd-run --user --scope -q -p MemoryMax=4G -p MemorySwapMax=0 timeout 300 env ASHES_RC_LEAKCHECK=1 $S0/ashes compile $T -o $W/$N > $W/$N.cerr 2>&1; then
  echo "$N COMPILEFAIL -"; exit; fi
systemd-run --user --scope -q -p MemoryMax=4G -p MemorySwapMax=0 timeout 120 $W/$N > $W/$N.out 2> $W/$N.err < /dev/null
rc=$?
live=$(grep -o 'ashes-rc-live [0-9]*' $W/$N.err | tail -1 | cut -d' ' -f2)
got=$(cat $W/$N.out | sed 's/[[:space:]]*$//')
if [ $rc -ge 124 ] && [ $rc != $code ]; then st=CRASH$rc
elif [ "$rc" != "$code" ]; then st=EXIT$rc
elif [ -n "$exp" ] && [ "$got" != "$exp" ]; then st=WRONG
else st=OK; fi
echo "$N $st ${live:--}"
