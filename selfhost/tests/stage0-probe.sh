#!/usr/bin/env bash
# Seconds-scale check that a stage 0 does not miscompile loop shapes the self-hosted compiler
# depends on, and, given a stage 1 built by it, that stage 1 survives the inputs that crashed it.
#
#   bash selfhost/tests/stage0-probe.sh <stage0> [<stage1>]
#
# Each fixture is compiled by stage 0 with ASHES_RC_POISON=1 and its output compared with the
# `// expect:` line. With a stage 1, each stage-1 input is compiled by it; a signal exit fails.
set -uo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.."
stage0=${1:?usage: stage0-probe.sh <stage0> [<stage1>]}
stage1=${2:-}
. scripts/selfhost-dev/llvm-runtime.sh
if [ -n "$stage1" ]; then stage_repo_llvm "$stage1" || exit 1; fi
out=work/stage0-probe
mkdir -p "$out"
ulimit -c 0

fixtures=(
    tests/short_circuit_self_call_grows_arena_list_parameter.ash
    tests/short_circuit_and_edge_grows_list_beside_pass_through_edge.ash
    tests/short_circuit_or_tail_call_runs_in_constant_stack.ash
    tests/mutual_recursion_short_circuit_tail_calls.ash
)

stage1_inputs=(
    tests/aliased_tuple_tail_forwarded_drop.ash
    tests/annotated_partial_resolves_evidence_before_returning_function.ash
    tests/bytes_ownership_provenance.ash
    tests/byte_subviews_of_let_bound_call_results_in_every_position.ash
    tests/byte_views_of_let_bound_call_results_in_every_position.ash
    tests/captured_partial_separates_early_and_residual_requirements.ash
    tests/closure_outliving_captured_let_owner_keeps_it.ash
    tests/constrained_partial_returned_through_plain_helpers_is_released.ash
    tests/forwarded_partial_runs_callee_prefix_before_next_binding.ash
)

scoped() {
    local cap=$1
    shift
    systemd-run --user --scope -q -p "MemoryMax=$cap" -p MemorySwapMax=0 "$@"
}

failures=0
for fixture in "${fixtures[@]}"; do
    name=$(basename "$fixture" .ash)
    expected=$(sed -n 's|^// expect: ||p' "$fixture" | head -n 1)
    if ! ASHES_RC_POISON=1 scoped 8G timeout 300 "$stage0" compile "$fixture" -o "$out/$name" >"$out/$name.log" 2>&1; then
        echo "FAIL compile $fixture"
        failures=$((failures + 1))
        continue
    fi
    actual=$( (ulimit -s 8192; scoped 4G timeout 60 "$out/$name") 2>/dev/null)
    if [ "$actual" = "$expected" ]; then
        echo "ok   $fixture"
    else
        echo "FAIL $fixture: expected '$expected', got '$actual'"
        failures=$((failures + 1))
    fi
done

if [ -n "$stage1" ]; then
    for input in "${stage1_inputs[@]}"; do
        name=$(basename "$input" .ash)
        ulimit -s 1048576
        scoped 8G timeout 300 "$stage1" compile "$input" -o "$out/s1-$name" >"$out/s1-$name.log" 2>&1
        status=$?
        if [ "$status" -ge 124 ]; then
            echo "FAIL stage 1 on $input: exit $status"
            failures=$((failures + 1))
        else
            echo "ok   stage 1 on $input"
        fi
    done
fi

echo "$failures failure(s)"
[ "$failures" -eq 0 ]
