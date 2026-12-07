#!/usr/bin/env bash
# Standing memory probe for stage 0: every operation in memory-probe.ops runs once per iteration of a
# counting loop, compiled at 100,000 and at 800,000 iterations. An operation whose peak resident set
# grows with the iteration count holds memory nothing reclaims, whatever the live-cell count says.
#
#   bash selfhost/tests/memory-probe.sh <stage0> [<name-filter>]
#
# Each program is compiled with ASHES_RC_LEAKCHECK=1 (so it prints `ashes-rc-live N` at exit) and run
# under /usr/bin/time. An operation fails when its compile or run fails or when the larger run's peak
# exceeds the smaller one's by more than MEMORY_PROBE_MARGIN_KB (default 1024). Prints a table and
# exits non-zero when anything failed. MEMORY_PROBE_OPS names another operation list.
set -uo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.."
stage0=${1:?usage: memory-probe.sh <stage0> [<name-filter>]}
filter=${2:-}
margin=${MEMORY_PROBE_MARGIN_KB:-1024}
small=100000
large=800000
out=work/memory-probe
mkdir -p "$out"
ulimit -c 0
ulimit -s 1048576
fixture="$PWD/$out/fixture.txt"

# A helper is written only when the expression names it: a handler, an async block or a trait
# constraint anywhere in a program changes how the rest of it is compiled.
write_helpers() {
    local expression=$1
    if [[ "$expression" == *decorate* ]]; then
        cat <<'ASH'
capability Tag =
    | tag : Str -> Str

let decorate (s: Str) =
    handle Tag.tag(s) with
        | Tag.tag(text) -> resume(text)
        | return(r) -> r

ASH
    fi
    if [[ "$expression" == *awaitedTask* ]]; then
        cat <<'ASH'
let awaitedTask (seed: Int) =
    match (match await async seed with
        | Error(_) -> 0
        | Ok(x) -> x % 5)
    |> async
    |> Ashes.Task.run with
        | Ok(n) -> n
        | Error(_) -> 0

ASH
    fi
    if [[ "$expression" == *showTwice* ]]; then
        cat <<'ASH'
let showTwice x = Ashes.Trait.Show.show(x) + Ashes.Trait.Show.show(x)

ASH
    fi
    if [[ "$expression" == *Holder* ]]; then
        cat <<'ASH'
type Holder =
    | run: Str -> Str
    | tag: Str

ASH
    fi
}

write_program() {
    local path=$1 iterations=$2 expression=$3
    expression=${expression//@FIXTURE@/$fixture}
    {
        cat <<'ASH'
import Ashes.Collection.Map

type Pair =
    | name: Str
    | count: Int

let recordScore (p: Pair) = Ashes.Text.byteLength(p.name) + p.count

let applyTwice f x = Ashes.Text.byteLength(f(f(x)))

ASH
        write_helpers "$expression"
        cat <<ASH
let step (seed: Int) = $expression

let recursive memoryLoop (remaining: Int) (checksum: Int) =
    if remaining == 0
    then checksum
    else memoryLoop(remaining - 1)(checksum + step(remaining))

Ashes.IO.print(Ashes.Text.fromInt(memoryLoop($iterations)(0)))
ASH
    } > "$path"
}

# Prints "<peak KB> <live>" for one iteration count, or a failure word. The peak is the largest of
# three runs: a run now and then reports a few MB less than the program's steady peak.
measure() {
    local name=$1 iterations=$2 expression=$3
    local source="$out/${name}_$iterations.ash" binary="$out/${name}_$iterations"
    write_program "$source" "$iterations" "$expression"
    if ! ASHES_RC_LEAKCHECK=1 systemd-run --user --scope -q -p MemoryMax=8G -p MemorySwapMax=0 \
        timeout 300 "$stage0" compile "$source" -o "$binary" > "$binary.compile" 2>&1 < /dev/null; then
        echo "compile-failed"
        return
    fi
    local best=0 run peak live
    for run in 1 2 3; do
        if ! systemd-run --user --scope -q -p MemoryMax=4G -p MemorySwapMax=0 \
            timeout 600 /usr/bin/time -f "peak %M" "$binary" > "$binary.out" 2>&1 < /dev/null; then
            echo "run-failed"
            return
        fi
        peak=$(grep -o 'peak [0-9]*' "$binary.out" | tail -1 | cut -d' ' -f2)
        (( ${peak:-0} > best )) && best=$peak
    done
    live=$(grep -o 'ashes-rc-live [0-9]*' "$binary.out" | tail -1 | cut -d' ' -f2)
    echo "$best ${live:--}"
}

failures=0
printf '%-24s %12s %12s %10s %6s  %s\n' operation "100k KB" "800k KB" "B/iter" live status
while IFS='|' read -r name expression; do
    [[ -z "$name" || "$name" == \#* ]] && continue
    [[ -n "$filter" && ! "$name" =~ $filter ]] && continue
    read -r smallPeak _ <<< "$(measure "$name" "$small" "$expression")"
    read -r largePeak largeLive <<< "$(measure "$name" "$large" "$expression")"
    if [[ ! "$smallPeak" =~ ^[0-9]+$ || ! "$largePeak" =~ ^[0-9]+$ ]]; then
        printf '%-24s %12s %12s %10s %6s  %s\n' "$name" "$smallPeak" "$largePeak" - - FAIL
        failures=$((failures + 1))
        continue
    fi
    growth=$((largePeak - smallPeak))
    perIteration=$((growth * 1024 / (large - small)))
    status=ok
    if (( growth > margin )); then
        status=GROWS
        failures=$((failures + 1))
    fi
    printf '%-24s %12s %12s %10s %6s  %s\n' "$name" "$smallPeak" "$largePeak" "$perIteration" "${largeLive:--}" "$status"
done < "${MEMORY_PROBE_OPS:-selfhost/tests/memory-probe.ops}"
echo "$failures failure(s)"
(( failures == 0 ))
