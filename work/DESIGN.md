# The two parked leak items: handlers and closures in data

Base: origin/main eca7dafa, stage 0 Release build. Experiments ran from the uncommitted switches in
`work/experiment.patch` (env vars, no compiler commit). Every program was compiled with
`ASHES_RC_LEAKCHECK=1` (live count at exit), each variant once plain and once with `ASHES_RC_POISON=1`.
Programs: all 108 `tests/*` whose names match handler/effect/resume/capabilit/handle (55) or
async/coroutine/task (53), minus fixtures needing stdin, files, tcp or stderr directives. Runner:
`work/run1.sh`, `work/matrix.sh`; raw rows in `work/results/`.

## Item A: handlers and coroutine bodies switch general RC off

### What happens today

- `GeneralRcEnabled` (src/Ashes.Semantics/Lowering.GeneralRc.cs:103) needs, among others,
  `AllowsOrdinaryRcPlacement` (per function), `AllowsAsyncIndependentRcPlacement` (per function),
  `!ProgramMayRunUnderLiveHandlerPost` (whole program) and `!_inCoroutineBody`.
- `ProgramMayRunUnderLiveHandlerPost` (GeneralRc.cs:118) is true when the program declares a capability
  and either the entry or any function is in `_maFunctionsMayExecuteUnderLiveHandlerPost`.
- That set is seeded by `SeedLiveHandlerEffects` (Lowering.HandlerEffects.cs:112) from
  `ExpressionContainsHandleForOwner` (HandlerEffects.cs:211), which returns true for ANY `Expr.Handle`,
  then closed over callees and escaped functions by `PropagateLiveHandlerEffects` (:139). The same set
  drives the per-function `OwnershipPlacementContext.AllowsOrdinaryRc` (:12), the summary bit
  `MayExecuteUnderLiveHandlerPost` (OwnershipSummary.cs:378) and a perform-site rule (Capabilities.cs:1529).
- History: the gate was `CapabilityGlobalCount == 0` in #1119, narrowed to "some handle can be live"
  in #1142. Its stated reason: the contract is one calling convention for the whole program, and a
  function under a pending one-shot post keeps its values in the arena the post captures.
- Stage 1 mirrors it: `generalRcEnabled` (selfhost/.../CoreLowering.LoweringState.ash:2415) and
  `HandlerEffectScan.containsHandle` (CoreLowering.Program.ash:2773). The self-hosted compiler's own
  code contains no `handle`, so none of this affects stage 1 compiling itself.

What the language allows: `resume` is ONE-SHOT (language.md "Multi-shot ... out of scope and
rejected"; `TryRewriteResume`, Capabilities.cs:1939). No stack is copied. A tail `resume(e)` is
rewritten to `e` (the arm is an ordinary closure, nothing pending). Only `let x = resume(v) in B` and
`match resume(v) with ...` create a post: a closure `given x -> B` pushed on the handle's posts list,
capturing arena data, protected by the live-posts counter that skips arena reclaims. So the hazard
is not multi-shot or stack capture; it is a post closure holding arena pointers (and, under general
RC, borrowed RC pointers it does not own) across the rest of the handled computation.

Key finding: the seed does not distinguish handles that can leave a post. Three of the four named
tests have only tail-resumptive arms and therefore never have a post pending, yet lose general RC
program-wide. Only 12 of the 55 handler tests have a post arm.

### Evidence (55 handler programs; 4 named tests)

| Variant (switch) | correct | crash/wrong | live changes vs base |
|---|---|---|---|
| base | 55 | 0 | leaking: plateau 200,000; fresh_list 36; generic_threading 1 |
| P: drop the program gate only (`XP_GRC_PROG`) = per-function scope | 54 | 1 segv (capability_oneshot_conformance_implicit) | plateau 200,000 -> 0 |
| PF: general RC on everywhere, also under posts (`XP_GRC_PROG`+`XP_GRC_FN`) | 54 | same 1 segv | plateau -> 0, generic_threading 1 -> 0; NEW: 3 programs 0 -> 2, 2, 8 |
| S: seed only handles with a post arm (`XP_POSTONLY`) | 55 | 0 | plateau -> 0, generic_threading -> 0; NEW: handler_passes_performed_tuple_to_function 0 -> 8 |

Poison runs: identical outcomes for every variant except that base itself fails 2 conformance tests
under poison with "failed to allocate heap memory" (pre-existing, same in all variants); no variant
adds a poison failure. The 4th named test (from stage0/batch9, copied to work/) goes 2 -> 0 under both
S and PF. handler_builds_constructor_around_fresh_list stays 36 in every variant: it has a real post.

The P/PF segv needs a record field built from a string parameter (`Receipt(item = item, ...)`)
travelling as the handle's value through the `return` arm and the posts fold `(r, msg :: rest)`;
with the field a literal it does not crash (work/cx_noitem.ash). That is the arena/RC mix in the fold,
i.e. exactly the boundary the program gate exists to avoid.

Coroutines (53 async programs): base has NO leaking async program (all live 0; one pre-existing WRONG,
async_https_overlap, and one compile failure, tls_connect_outside_async, in every variant).

| Variant | correct | compiler crash | live changes |
|---|---|---|---|
| general RC in coroutine bodies (`XP_GRC_CORO`) | 48 | 3 (IndexOutOfRange after lowering, in the IR passes/state-machine transform) | 3 new leaks: 1, 101, 1 |
| plus functions that may run inside a coroutine (`XP_GRC_ASYNCFN`) | 48 | same 3 | 4 new leaks |

### Options

| Option | Scope | Size | Risk |
|---|---|---|---|
| A1 (= S) seed only handles whose arms can leave a post | the existing analysis, one predicate | stage 0: ~25 lines in HandlerEffects.cs; stage 1: same rule in `scanHandlerEffects`; one tests/ fixture each | low: tail-resumptive arms are ordinary closure calls; no new crash plain or poisoned; one 8-cell spot fix follows |
| A2 per-function contract (= P) | functions not reachable under a post get the contract, the rest stay arena | gate is one line, but every call edge between the two regimes needs conversion (owned result vs arena request, argument adoption): GeneralRc, Ownership, Capabilities, call lowering; both stages | medium-high: P already segfaults one program; buys nothing beyond A1 on these tests |
| A3 per value across the post boundary (= PF plus fixes) | contract on everywhere; a post is an RC closure owning every capture (retain on push, release after the fold); `resume` results and the fold handled as owned | posts become RC closures with full env normalizers (depends on item B), fold rewritten, live-posts guards revisited; both stages | high: crash + 3 new leaks today; needs item B first |

Coroutines: leave general RC off in coroutine bodies (option C0). There is no leak to win on the test
corpus and turning it on crashes the compiler on 3 programs. If a coroutine leak appears later, the fix
belongs at the await boundary (owned values saved in the frame across a suspend: the frame owns them,
the transform's liveness drops them), which is A3-sized work.

### Recommendation for A

Do A1 now, in both stages, as an ordinary leak batch item: it removes the 200,000-cell plateau and two
of the other three named leaks, keeps the one-calling-convention invariant (a program with a real
post still runs entirely without the contract), and the residual 8-cell tuple leak and the 36-cell
fresh_list case are spot fixes. Do not pursue A2. Keep A3 parked behind item B: posts owning their
captures is item B's closure-ownership problem applied to one closure kind.

## Item B: closures stored in data

### What happens today

- `IsGeneralRcAdmissible` (Lowering.GeneralRc.cs:29, switch at :54) has no `TFun` arm: a type reaching
  a function is outside the contract; a tuple, record, list or ADT holding a closure is not admissible.
- List cells: `IsRuntimeTcoListElementLayout` (Lowering.LayoutCapability.cs:757) has no `TFun` arm,
  so `List(a -> b)` stays an arena list (no RC cells, no head drop).
- Closures can already be RC: offset-16 bit 61, a dropper at offset 24 (architecture.md "Complete graphs
  and copy boundaries"). `EmitCopyOutClosure` (src/Ashes.Backend/Llvm/LlvmCodegenMemory.cs:2594)
  normalizes the environment only if the label has an `$env_normalize`; otherwise it memcpys it, so
  the copy borrows arena pointers.
- A normalizer is synthesized only when EVERY capture is normalizable
  (`CanRuntimeNormalizeClosureCapture`, Lowering.Ownership.cs:4066): scalars, Str/Bytes/BigInt,
  lists of inline scalars only, owned tuples, manageable ADTs. Not: a captured closure (curried stage
  over a stage), a generic `TVar` capture, `List(Str)` or other lists of heap values.
- Drop side exists: `EmitRuntimeManagedChildDrop` handles `TFun` (RcDrop, runs the dropper).
- Parked 333d4a78 (origin/fix/r22-s0-loops) made match-joined stage closures RC; the curried test rose
  603 -> 1201 because 300 RC closures then sat in an arena list that cannot release a closure head.
- Stage 1 makes no RC closures at all (architecture.md: "The self-hosted compiler makes no RC closures yet").

### Evidence

curried_stage_capture_outlives_caller_release: 602 live = 300 stage closures x 2 (each holds its own
`Where` record and name string) + 2 for `one`. loop_record_stack_head_captured_by_closure_stays_in_arena:
20 live, deliberate (the stack stays in the arena while a closure borrows its head).

Value of the change, by grep over type declarations and annotations:

| Corpus | records/ADTs with a function field | `List(... -> ...)` |
|---|---|---|
| selfhost/packages (198 files) | 0 | 0 |
| lib/ | 1 (`HttpStreamed` in Net.Http.Server) | 0 |
| tests/ | 16 files | 3 files |

The self-hosted compiler stores no closures in data (consistent with the earlier finding that a closure
field in stage-1 state records broke memory: 660 MB -> 3.4 GB), so item B does not move its census.

### Options

| Option | What | Size | Risk |
|---|---|---|---|
| B0 keep closures out of the contract | arena residency for data holding closures, documented | none | none; the two tests keep 602 and 20 |
| B1 list cells (and RC aggregates) own RC closure heads | `TFun` arm in a capability separate from the element gate, admitted only for statically RC closures; cons placement, TCO accumulator promotion for `List(a -> b)`, list deep copy, then land 333d4a78 | stage 0: LayoutCapability.cs, NormalizeRuntimeManagedListElement and list copy in Lowering.cs, ~20 element-gate call sites audited; stage 1 needs RC closures first (new) | medium: an arena closure stored in an RC cell must be normalized, and closures without a normalizer cannot be |
| B2 closures in the full contract | `TFun` admissible; every escaping closure RC with a dropper; env normalizers for every capture kind incl. closures, generics (needs a runtime type-directed copy), lists of heap values; arena captures copied | large: Ownership, GeneralRc, LayoutCapability, StageClosureResult, backend copy/drop; stage 1 from zero | high, and the prerequisite for A3 |

### Recommendation for B

B0 now: the remaining cost is ~600 cells in one synthetic test, bounded by the number of closures a
program builds, and nothing in the self-hosted compiler or the standard library (apart from one
streaming HTTP variant) benefits. Revisit as B1 only when stage 1 gains RC closures (its own design
item), and treat B2 as the prerequisite of handler option A3, not as a leak fix.
