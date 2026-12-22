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
- **Non-regular types.** A type whose parameter returns to itself wrapped has no finite counted
  representation; values of such types leak a fixed number of cells. Needs a counted representation
  that does not instantiate one layout per nesting depth.
- **`exit` below the top level.** A function calling `Ashes.IO.exit` releases what it owns; its callers'
  frames do not unwind. Full unwinding to the entry point is the planned form.
- **Closure admission by function type.** A closure may live on the counted heap only when every
  closure of its function type has a complete copy. One helper whose capture has an unknown layout
  (`thunk f x = given (_u) -> f(x)`) therefore declines every type it is used at, program-wide, and
  closures of that type stay in the arena and can keep a few cells per call or per iteration. Admission
  per label set is sound for a capture bound to a `let` whose value is a lambda literal; closures held
  inside data need a whole-program flow analysis with admission per flow class. Labels whose closures
  are only ever called are already left out of the facts, so the decline needs a thunk stored in data.
  Two shapes keep a leak only while their type is declined: a successor closure capturing a tuple of
  closures (with the tuple's function types admitted, the tuple is copied whole), and a let an arena
  successor closure captures while it shares a growing loop parameter (`let xs = push(x)(acc)`: the
  arena copy of the let is taken only when it is bounded by the iteration's work,
  `GRC_NO_ARENASUCCESSORLETCOPYBOUND`, so the loop is flat and keeps four cells per iteration).
- **A loop exit tuple of closures the caller cannot take over.** A loop returning a tuple of its
  counted closure parameters hands each closure's reference to the caller that copies the tuple
  (`GRC_NO_CLOSURETUPLEEXITPARTS`), but only when every exit tuple stores each closure parameter once
  and the caller asks for the parts. An exit tuple that also holds a closure built at the exit or a
  scalar beside the parameters (`(a, emitAdd("x")(..))`, `(a, n + 5, b)`) is declined and leaks per
  iteration of the loop that swaps the closures (133,332 cells at 100,000 iterations); a loop applied
  through an unknown function (`apply3(pick)(3)(..)`) is never asked and keeps eight cells. Needs the
  tuple-parts request extended to a fresh closure part and to mixed tuples, and asked through a
  forwarding application.
- **Successor loops demoted to the arena.** A loop whose successor is declined as counted keeps every
  iteration's value until the loop ends: memory is linear in the iteration count. A loop handing a
  curry stage closure to the next iteration where its function type is declined (a declining thunk
  elsewhere in the program) allocates the stage's environment and closure object in the arena each
  iteration, about 50 bytes; no reset is provable at the back edge, because the parameter of the
  next iteration is that arena closure and the bump arena cannot keep it while freeing the replaced
  ones. The owners such a closure reads are kept in a slot of its parameter and released when a
  back edge replaces it (`GRC_NO_LOOPKEPTSTAGECLOSUREOWNERSLOT`), so cells do not leak; only the
  arena grows. Needs the closure admission above, after which the back edge copies the closure to
  the counted heap and resets.
- **Relowering for the closure data gate.** A function type is admitted to the counted heap only by
  the label facts of a whole lowering, so a program whose first lowering asks the gate about a
  function type is lowered a second time with those facts. A let whose literal captures a let the
  accepted lowering relied on (`GRC_NO_LETLITERALCAPTURE`) can take a third and a fourth lowering
  (`GRC_NO_LETLITERALFIXPOINT` stops at two), only while the accepted program has at most 1,000,000
  lowered instructions. Tuples holding a closure of an admitted type (`GRC_NO_CLOSURETUPLEELEMENT`)
  make the self-hosted compiler's own packages ask: the compiler is lowered twice, and its build
  takes 77 minutes and a 29.65 GB peak where one lowering takes 38 to 41 minutes and 24.5 GiB.
  `GRC_NO_CLOSURETUPLEELEMENT=1 GRC_NO_LETLITERALCAPTURE=1` restores the one-lowering compile.
  The remedy is to collect the closure label facts in a cheap pre-pass instead of a full first
  lowering, and to drop the first lowering's state once a relowering is accepted. The CLI lowers in
  a method returning only the final IR and collects before the backend (frontend package peak
  1.85 GB to 1.32 GB), but during the lowerings the outer lowering's tables stay reachable: the
  language server, the REPL and test hooks read them after lowering, so clearing them needs a mode
  flag or the state grouped into one object that can be dropped. The test runner's `CompileToImage`
  keeps the lowering alive through the backend in the same way and is unchanged.
- **A hand-over mask cell in the frame.** A caller asking its callee to hand a result over passes an
  arena word for the mask. When an arena window that opened before the word is restored before the
  mask is read, the word is allocated on the stack instead (`GRC_NO_HANDOVERMASKSTACKCELL`): the
  restore can unmap the word's chunk. The backend emits no native tail call in a function holding a
  stack allocation, so such a function loses its native tail calls (loops the lowering builds from
  self tail calls are not affected); how many functions of the self-hosted compiler this reaches is
  not measured. Needs a mask slot that survives the arena window without a stack allocation, or tail
  calls allowed beside a stack cell that provably does not escape.
- **Owning copies of a nested tuple result.** A tuple result holding a tuple is owned by a copy
  before a consumed argument is released (`GRC_NO_NESTEDTUPLEOWNRESULT`). One call with a large
  growing result peaks at 248 MB where it peaked at 156 MB at 800,000 elements (1.6 times, linear
  both: the exit's independent clones and then the caller's owning copy); a caller loop falls from
  123 MB to 20 MB. Letting the owning copy take over the exit's clones instead of copying them
  again would remove the constant.
- **Evidence-read closures in a constrained aggregate.** A constrained tuple or list literal value
  hands the closures its evidence application built to the reading caller
  (`GRC_NO_EVIDENCEAGGREGATETHUNK`): the stage copies its closure out at every read the caller asks,
  about three times slower per read, with memory flat (8 MB where it grew linearly to 131 MB).
  Handing the stage's closure over without the copy when the read is its only use is the likely
  remedy; not tried.
- **A closure join rebuilt fresh.** A self-call choosing between its closure parameter and a closure
  literal places the position counted and copies the literal at the back edge
  (`GRC_NO_FRESHCLOSUREJOIN`): memory goes from quadratic to flat, and a loop whose closure captures
  the growing accumulator runs about four times slower (2.56 s where it took 0.61 s at 16,000
  iterations, quadratic time both). Where the constant comes from is not traced.
- **Strings of a captured let-bound literal.** A let-bound list literal of tuples a closure captures
  copies its string parts into the iteration's arena (`GRC_NO_CAPTUREDLETBOUNDLITERAL`), so the
  normalization of the closure's result copies those strings onto the counted heap instead of
  retaining the shared one: 46.5 MB where 41.6 MB sufficed at 50,000 names, 165 MB where 146 MB did
  at 200,000. Keeping the duplicate a retain when every closure capturing the literal is copied
  before the window ends would remove it.
- **Stages kept behind a closure result.** A dictionary entry's curried call keeps its intermediate
  stages when the result's type may hold a closure (`Some(f)`, `(f, n)`): an arena closure a stage
  built by applying a constrained function's evidence borrows that stage's captures, and releasing
  the stage was a use after free (`GRC_NO_STAGERELEASECLOSURERESULT`). The kept stages leak six cells
  per such call. Needs the stages in owned slots released through the stage releaser once the
  result's closure holds references of its own.
- **Closure captures of recursive types.** A capture whose type is recursive (a list of tuples over
  a recursive pattern type) or a named type with a function field has no normalizer
  (`CanRuntimeNormalizeClosureCapture` declines), so a staged renderer's closure stays in the arena,
  the escaping-closure rule keeps the counted let it borrows, and nothing releases it (about 30 cells
  per call). Admitting such a list as a contract capture leaked more: the stage then returned the
  normalizer's counted copy, which the caller retained as borrowed. Needs a normalizer that walks a
  recursive type with a visited set, or, narrower, a stage whose result is the counted copy of its
  single arena literal counted as returning an owned closure; a capture whose type keeps a type
  variable is not reached by the narrower form.
- **An intermediate stage of an over-application.** A curry stage a function returns as a counted
  copy and an unknown caller applies past it (`let nameOf g = g(1)(2)`), or a function returning a
  stage applied to more arguments than it declares (`wrapIn(1)(20)` with `let wrapIn x = pairUp`),
  leaves the intermediate stage unreleased: the closure, its environment and what it retains, three
  or four cells per call. The caller cannot simply release it: a final stage may return a view of
  its environment (a field read from the environment, with no reference of its own), and releasing
  the stage frees the result. A stage may be released when the final stage function is known and its
  result's reach provably excludes its environment, or the result is a scalar. For an unknown
  caller the producer must hand the stage an arena copy of its argument, as a stage call in a
  lambda's result position already gets (`GRC_NO_RESULTSTAGEARGUMENTARENACOPY`); for a let-bound
  argument that needs two changes together: the stage call no longer copied to the counted heap,
  and the lambda's arena window kept past its return.
- **An arena aggregate holding a closure of a polymorphic label.** A closure a constrained function
  builds (`a -> (a, Str)`, capturing its dictionary at the open type `a -> a -> a`) is counted, but a
  list a generic dictionary-passing loop conses it onto, or an aggregate returned beside it, is
  arena, and nothing releases the closure: three cells per element (300,001 at 100,000).
  `DemoteOwnedClosureFieldsOfReturnedAggregate` skips loops and has no dispatcher twin for a
  polymorphic label, and the gate rejects a dependency type that stays open, so the label is never
  admitted. Needs a captured closure's open type judged by the facts with its variables as wildcards
  (a sound over-approximation; open top-level types such as a library `List<a> -> b` must stay
  rejected), and a counted list element for an open closure type in the loop.
- **Closure-holder captures.** A closure capturing a handed-over value of a named type with a
  function field (an `Action` holding a closure) stays in the arena inside an arena constructor; the
  whole-result path finds an arena result and both owners it reads stay (about 23 cells per call).
  Needs a capture bound to a handed-over closure-holder slot treated as a handed-over function
  capture is (the normalizer retains it when counted), so the closure and its constructor become
  counted, answer the request themselves and the owners are released behind them.
- **Joined list arms in a loop.** A loop whose list argument joins arms of different kinds (the tail
  of the parameter's own `_ :: tail`, and a call such as `filter(known)`) is declined by the joined
  rebuild (`GRC_NO_JOINEDLISTREBUILD`) and leaks per iteration (86,672 cells at 100,000). Needs a
  per-iteration flag naming the arm that ran and an arm-indexed release at the back edge: none for
  a kept arm, the consumed head cell only for the tail arm, the whole predecessor for the call arm
  only when the call's result holds references of its own to the parts it shares.
- **Owners kept behind escaping arena closures.** A let an arena closure borrows is kept for the rest
  of the program when the function's result may hold that closure (`GRC_NO_ARENACLOSUREOWNERKEPT`;
  turning it off crashes). Its value's type deciding this is too coarse: a let of a record type that
  can hold a function, a list of stages whose picked stage's result may be an arena closure built
  over the list, or a tuple of closures over a let, each keep tens of cells per call. Needs the
  kept owner recorded per body and released behind the function's admitted result copy (which
  copies the result with references of its own), with a zeroed slot for a let on one branch, and
  declined inside a loop and in coroutines; one such program has a second keeping site not yet
  found.
- **Literal retains along single-use results.** A call reading a let-bound literal whose result does
  not own itself (an arena closure over the literal, an arena tuple holding it) keeps the literal's
  retains, since releasing them at that call frees what the result reads. Needs the retains carried
  along a chain of results each read exactly once and not stored, to the first call whose result
  owns itself, and released after it.
- **Tuple parts from calls that are never asked.** A function asked for the parts of a tuple whose
  element is the result of calling a closure parameter (`store f = (f(0), 1)`) does not ask that
  call, since unknown callees are never asked, and the part keeps its reference. Asking is safe
  with a zeroed mask cell (a callee that does not answer leaves it zero), with the element's part
  bit taken from the callee's answer. A call matched as a scrutinee is not asked either: a function
  returning a closure derived from such a call keeps the call's parts (201 cells in one program),
  though the closure's counted copy owns its captures.
- **Constrained curried calls.** A curried function specialized for its trait evidence whose stage
  environment retains a list it reads keeps both intermediate stages when applied twice, and with
  them the whole list (2,004 cells); which condition of the intermediate stage release declines is
  not found. One more constrained shape leaks seven cells per iteration and is not diagnosed.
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
