# Future Features

Planned features and future work for the Ashes language and ecosystem. **Shipped** features are
documented in the normative docs under [`docs/md/`](../index.md) — syntax/semantics in
[Language Spec](../reference/language.md), library APIs in [Standard Library](../reference/standard-library.md),
runtime/backend behavior in [Architecture](../internals/architecture.md), and the history of the
compiler's optimization/codegen work in the [Compiler Changelog](../internals/changelog.md) — not here.

| Feature | Status | Description |
|---------|--------|-------------|
| [Self-Hosting](SELF_HOSTING.md) | Exploratory | Rewrite the compiler in Ashes |
| [WebAssembly Target](WASM_TARGET.md) | Exploratory | A `wasm32` backend for browsers and sandboxed plugin hosts |
| [Package Registry Website: Follow-up Work](REGISTRY_WEBSITE.md) | Deferred product work | Follow-up work for the shipped public package-discovery website |
| [Compiler Parity Fuzzing](COMPILER_PARITY_FUZZING.md) | Proposed | Differentially fuzz the stage-0 and self-hosted compilers against each other |
| [Inferred Borrow Lifetimes for Ordinary Values](INFERRED_BORROW_LIFETIMES.md) | Research proposal | Investigate richer borrow-lifetime inference to remove provably unnecessary RC operations |
| [Optimizer Pass Observability](OPTIMIZER_PASS_OBSERVABILITY.md) | Proposed | Optional per-pass instrumentation to see which optimizer pass changed what |
| [Single Ownership Pass](SINGLE_OWNERSHIP_PASS.md) | Proposed, after the fixpoint | Move every ownership decision out of lowering into one Perceus pass after the optimizer |

---

## Ground Rules

1. **Spec first.** Update the [Language Reference](../reference/language.md) before
   implementing any new syntax or semantic rule.
2. **Layer discipline.** Respect the project dependency graph
   (Frontend → Semantics → Backend). Runtime behaviour never goes in
   Frontend.
3. **Test every invariant.** Each feature must ship with tests that prove
   the new guarantees.
4. **No user-visible `Drop`.** `Drop` is a compiler concept. Users see
   automatic cleanup.
5. **Purity preserved.** All values are immutable. There is no mutation.
   All APIs — standard library and user-defined — are pure: they return
   new values and never modify their arguments. There are no in-place
   updates visible to user code.
6. **No tracing GC.** Ordinary lifetime operations are compiler-inserted;
   resource cleanup remains statically verified.

---

## Remaining Optimizer Opportunities

The 2026-08 optimizer audit shipped its backlog; what it built and measured is recorded in the
[Compiler Changelog](../internals/changelog.md), the current pipeline in
[Architecture](../internals/architecture.md#ir-optimizer), and the self-hosting deltas in
[Self-Hosting](SELF_HOSTING.md). These are the pieces it deliberately left open, with the finding that
should gate any future attempt so it is not re-derived:

- **Match compilation beyond one grouping level.** Arms are grouped by outer constructor tag with one
  shared tag test per group; a multi-case group still re-tests the outer tag per case, and there is no
  column reordering or guard interaction within a group. Any dead-arm elimination must use the sound
  recursive coverage engine (`TryGetMissingPatternCore`, the one behind the "missing case" diagnostic),
  never top-level tag coverage — tag coverage was tried twice and is unsound for nested sub-patterns
  (`Ok(true) | Ok(false) | Error(_)`) — and must unify each guard-free pattern's type with the scrutinee
  first, because a parameter's type is routinely still unresolved when the match is lowered.
- **Tail contification of local helpers.** Deferred. `TcoContext` is the backbone of the enclosing
  function's per-parameter RC/arena representation decisions, so a second join point per contified
  helper means a second instance of that machinery inside one frame. The motivating case also
  disappeared: once a real read-builtin RC leak found during baselining was fixed, a local helper and
  its hand-inlined form measured identically at `-O0` and `-O2`. Find a program where they differ
  before implementing.
- **Multi-anchor Perceus drop placement.** Implemented, then reverted on evidence. Placing one drop for
  a value with several lexical anchors needs a union of reachable regions that is unsound across a
  TCO back-edge (a `HasBackEdge` guard fixes the segfault), and after the fix every real and synthetic
  program produced byte-identical IR: lowering already places each branch's drop at that branch's true
  last use. Revisit only with a program where a lexical anchor provably sits later than the branch's
  real last use.
- **Closure devirtualization to a small label set.** A call whose closure can be one of 2-4 known
  labels could dispatch directly per arm (lambda-set specialization); today only a single agreeing
  label devirtualizes.
- **Closures with three or more scalar captures.** One capture rides the `env` word and a second the
  otherwise-unused ownership-flag word of the shared three-word call signature; a third needs a
  direct-call-only worker with a per-function parameter list. A worker for a unary function alone is
  what LLVM's dead-argument elimination already does at `-O2`, so build the convention only together
  with a measured consumer (N>=3 scalarization, uncurrying, or contification of curried helpers).
- **Open-world reuse past a statically-resolved callee.** In-place reuse borrowing now survives a
  hand-off to a callee proven inspect-only by a whole-program fixpoint; a higher-order or unresolved
  callee still forces the defensive copy.
- **Mutual-recursion merging for slot types without a default.** Groups whose differing parameter
  types are user-declared, tuples, functions, or unresolved keep the closure path; merging them needs
  the loop's per-parameter active-flag machinery to tolerate an uninitialized inactive slot rather than
  a default literal.
- **Heap-closure local helpers.** A let-bound helper that also escapes keeps its runtime-managed
  closure and `RcDrop`; only stack closures lose their environment through scalarization.
- **Interprocedural summary unification.** Only the fixpoint skeleton (`WholeProgramFixpoint`) is
  shared; `FunctionOwnershipSummary` (AST-phase, `FuncKey`-keyed) and the IR-phase label-keyed
  analyses stay separate by design, since forcing one node type across that phase boundary buys
  nothing their consumers need.

---

## Memory-Model Follow-Ups

Fixes that are correct today but pay a cost a better design would not, and the cases a fix left
open. Each entry records what was chosen, what it costs, and the design judged workable, so the
analysis is not repeated.

- **Private arenas for interleaved tasks.** Children of `all` / `race` and both sides of a `fork`
  share the awaiter's arena, so a scope whose save and restore straddle an await must not rewind it.
  Such a release is skipped while the task is interleaved (see
  [Architecture](../internals/architecture.md#memory-model)), which holds about 160 bytes per await per
  interleaved child until the awaiting scope ends: two loops of 160,000 awaits under `all` peak at 57 MB
  where a sound per-task arena would stay flat. The remedy is a private arena per child with a copy-out
  of its result into the awaiter's arena; the copy-out contract is the missing piece, the same one an
  awaited spawn already lacks. An await inside a nested plain lambda lowers to a blocking run and has
  not been probed for the same hazard.
- **A tuple beside a recursive variant read from the arena.** A tuple holding such a variant and a
  counted sibling is built counted, and the variant is deep-copied per element. When the arena variants
  share subtrees that grow with the input, the copy is quadratic (985 MB at 8,000 elements where the
  arena placement uses 10 MB). The arena placement is linear but leaves the sibling's per-element retain
  without an owner. Nothing visible when the tuple is built separates the two cases: they are the same
  code over different data. Two designs remove the trade-off. A sharing-preserving normalizer keeps a
  table from arena address to the counted copy already made, passed through the normalizer's
  environment word, created in the tail-modulo-cons prologue and released at every exit; it is sound
  only for values bound out of an arena loop parameter whose arena outlives the loop. A worker/wrapper
  split copies the loop-invariant counted field into the caller's arena once and threads it as a hidden
  parameter, which also covers a variant with a closure constructor, where no complete copy exists.
  Hoisting the copy to a loop prologue is not available: with the tuple in the arena the
  tail-modulo-cons transform is declined and the function is plain recursion. Admitting the variant as
  a counted loop parameter changes every loop that carries one.
- **A successor closure capturing a tuple that holds a closure.** A tuple with a closure element has
  no normalizer, so the successor is declined as a counted closure and stays in the arena inside a
  counted slot. Needs tuple-with-closure normalization, or a demotion of the slot and the loop's result
  contract when a successor is declined.
- **Non-regular types.** A type whose parameter returns to itself wrapped has no finite counted
  representation; values of such types leak a fixed number of cells. Needs a counted representation
  that does not instantiate one layout per nesting depth.
- **`exit` below the top level.** A function calling `Ashes.IO.exit` releases what it owns; its callers'
  frames do not unwind. Full unwinding to the entry point is the planned form.
- **A let captured by a successor closure while a loop parameter it shares grows.** The let's counted
  owner is copied into the arena for an arena successor closure. When the value shares structure with
  a parameter that persists and grows (`let xs = push(x)(acc)`), the copy is taken every iteration and
  memory is quadratic: 1,960 MB at 8,000 iterations where the loop without the copy is flat at 9 MB and
  leaks four cells per iteration (`GRC_NO_ARENASUCCESSORLETCOPY=1` restores that). The remedy is to make
  the chain counted so nothing is copied: a successor closure that captures a top-level function is
  refused as counted today although an empty-environment capture needs no owner. Bounding the copy to
  values of bounded size is the fallback.
- **Closure admission by function type.** A closure may live on the counted heap only when every
  closure of its function type has a complete copy. One helper whose capture has an unknown layout
  (`thunk f x = given (_u) -> f(x)`) therefore declines every type it is used at, program-wide, and
  closures of that type stay in the arena and can keep a few cells per call or per iteration. Admission
  per label set is sound for a capture bound to a `let` whose value is a lambda literal; closures held
  inside data need a whole-program flow analysis with admission per flow class.
- **A counted tuple with a function element.** Tuples admit no function element, so a loop returning
  a pair of its closure parameters keeps both in the arena. Where the parameters are counted (curry
  stage closures over a counted record, `pick(n - 1)(f)(a)`), the exit's arena tuple retains each
  counted parameter, the parameter's own reference is released at the exit, and the caller's
  normalization of the arena result retains each element again for its counted copy: the arena
  tuple's reference is never released, four cells per returned closure (cell, environment, copied
  prefix, record), whatever the iteration count. Needs a tuple element of an admitted function
  type, released through the closure's dropper, or a hand-over mask for closure parts of an arena
  tuple result (as the contract's tuple parts have) so the caller takes the exit's reference over.
- **Appending inside a counted loop.** A loop that appends to a counted list each iteration copies the
  list each time; time is quadratic in the list length. Needs a builder with a tail pointer, or
  append fused into the loop.
- **Successor loops demoted to the arena.** A loop whose successor is declined as counted keeps every
  iteration's value until the loop ends: memory is linear in the iteration count. A loop handing a
  curry stage closure to the next iteration where its function type is declined (a declining thunk
  elsewhere in the program) allocates the stage's environment and closure object in the arena each
  iteration, about 50 bytes; no reset is provable at the back edge, because the parameter of the
  next iteration is that arena closure and the bump arena cannot keep it while freeing the replaced
  ones. Needs the closure admission above, after which the back edge copies the closure to the
  counted heap and resets.
- **A constructor cell over a prepended element as a loop accumulator.** `boxes(rest)(box(head) :: acc)`
  is rejected with "Unsupported runtime-managed TCO aggregate" instead of falling back to the arena.
- **LLVM version check of the self-hosted compiler.** The expected version is read from the marker
  file staged beside the executable, which proves the library matches what was staged. A constant
  compiled into the compiler would be stricter and needs a build step the self-hosted packages lack.
- **Arena poison coverage.** `ASHES_ARENA_POISON=1` does not fill a chunk that was unmapped and mapped
  again (a stale read there sees zeros), the tail of a saved chunk when a later copy-out grew into a
  fresh chunk, task-arena switches, or the to-space and blob arenas.
- **Coroutine frame size.** `HasBackwardJump` in the state-machine transform ignores `SwitchTag`
  targets and answers true for ordinary match code, so loop-aware liveness (save every local at every
  suspend) applies more often than it needs to. Frame size only.
