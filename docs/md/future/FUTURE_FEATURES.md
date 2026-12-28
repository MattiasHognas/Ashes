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

## Server Runtime Follow-Ups

- **Timers run late on a busy server.** A sleeping task holds the milliseconds it has left, and only the
  time the scheduler spent waiting is taken off, not the time the tasks ran: `sleep(500)` took 800 ms
  beside 50 busy connections. A deadline on the monotonic clock in the task, compared at each wait,
  would cure it; the wait then lasts until the earliest deadline.
- **A full descriptor table ends a server.** `accept` answers `EMFILE` or `ENFILE` with an error, which ends
  the accept loop and with it every open connection. The listener stays readable meanwhile, so parking on
  it would spin: the accept step has to leave the listener alone until a connection is closed or a short
  timer has run.
- **Started processes inherit sockets.** Sockets are opened without close-on-exec, so a process the
  program starts keeps its connections open, and the peer sees no end while that process runs.
  `SOCK_CLOEXEC` at `socket` and `accept4`, and on Windows a socket that is not inheritable, except for the
  listener the workers share.
- **One stop for all later servers.** The shutdown flag of a process is never taken back, so a second
  `serve` after a graceful stop returns at once.

---

## Memory-Model Follow-Ups

Fixes that are correct today but pay a cost a better design would not, and the cases a fix left
open. Each entry records what was chosen, what it costs, and the design judged workable, so the
analysis is not repeated.

- **Stage release of a runtime-parameter callee root.** The intermediate-stage release resolves the
  entry label from the callee's name, so in a higher-order body whose root is a parameter (a
  `reduceGrained`-style combinator applying a passed closure such as `combine`) the curried call's
  stages are counted but the gate reports `applies=False` and the settled stage closures survive to
  the end of the run. What was chosen: release the chain the application itself records, independent
  of resolving the root's name. The cost: the release covers the specialization paths that record a
  chain (parallel-specialized calls and named-lambda curried calls) but not a passed closure applied
  through a name the lowering never sees. The design judged workable: record the stage chain on the
  closure cell itself (a label list beside the captures, or a per-application registry keyed by the
  built temp), so the release decision never depends on a statically resolvable root.
- **An empty capture word passed through, not tagged.** The closure-environment copy lets an empty
  capture word stand as it is rather than normalizing a zero word as its type, and the synthesized
  dropper skips releasing a zero word — correct for today's fill order (a slot may be read before it
  is bound), but at runtime a passed-through zero is indistinguishable from an intentional zero
  value, so a later binding of that slot cannot tell "never filled" from "filled with nothing". The
  design judged workable: tag presence per capture slot at fill time (a bound bit beside the word, or
  a sentinel outside the counted reservation), letting the copy normalize once and the dropper test
  the tag instead of the value.
- **A counted copy for a captured function value.** A closure-environment copy normalizes a
  function-typed capture through the closure's own normalizer — a fresh counted cell whose environment
  is normalized again, released by the copy's dropper. Each composition level of a staged factory
  therefore deep-copies the captured closure per copy (O(environment) per level). What a move protocol
  would buy: the first consumer of a handed-over factory parameter taking the value over directly, as
  an escaping closure takes a let-bound closure owner over (`ESCAPINGCLOSURETAKESCLOSURE`), instead of
  copying it — one cell and one environment walk per composition saved, at the cost of teaching the
  call protocol which side owns the parameter.
- **A shared suffix in a constructed cell's list child.** The representation-tested copy of a
  list-typed field child shares the counted suffix retained as the copy's own tail rather than
  rebuilding every cell, so a loop over such results is linear per round. The cost: the copied chain
  shares tail cells with the source chain (each share raises the count by one), and any machinery
  downstream that assumes a normalized list owns every cell whole must tolerate the shared suffix. A
  later design could rebuild only the new cells per round (element-specialized conses) and keep the
  sharing out of the aggregate's field copies entirely.
- **A word-shared capture whose type never resolved.** An unresolved capture shares its word when it
  is not counted, so its lifetime stays with whoever built the word — a scalar or an arena-local cell
  needs no reference of its own. If such a capture later resolves to a value that escapes on its own
  (a counted cell stored behind an alias), the share leaves it to the original owner's release; the
  refinement would be re-running the capture's normalization once inference resolves its type, which
  the synthesis-once-per-label caches do not do today.
- **A representation test that knows a scalar word.** The resource-handle capture shares its word so
  its packed bits (a descriptor number beside a close count) are never tested as a pointer, but the
  `IsReferenceCounted` test elsewhere still answers "counted cell or not" from the value's address
  alone — any raw integer word that happens to fall inside the reference-counted reservation is
  misread wherever the test runs without static type context beside it. The design judged workable:
  make the representation test type-aware (a type known to be a scalar word never tests), or reserve
  address ranges that scalar-tagged payloads and counted cells cannot overlap, so the range check is
  sound for every word rather than for pointers alone.
- **A per-round release for every counted placement shape.** The counted placements of this batch put
  values on the reference-counted heap in more loop shapes than the back-edge release machinery
  balances: the plateau/memory-efficiency tests grow a few hundred bytes to about a kilobyte per round
  on loop-heavy programs, because a value placed in one round is not matched by a release when the
  next round replaces it — the shapes accumulate until the function exits (correct output, exit-time
  release only). G7 balanced three of those shapes (curry-stage closures, retained results beside
  arguments, escape bodies behind owned slots). What is left to do is the rest of the family: for each
  placement shape the counted placements produce, give it a matching back-edge release — the value a
  round supersedes goes where the round's arena reset reclaims it — keeping per-round growth only
  where a value genuinely outlives its round. Each shape needs its own proof that nothing past the
  edge still names the superseded value, as the stage-chain rule does for curried calls.
- **One hand-over of the owners behind an arena result.** A function returning an arena value that
  borrows counted values it owns (a list of cells of a type with a function field, a tuple or record
  holding a closure, a value of a non-regular type) hands those owners to a caller that asks, through
  the second word of the caller's request cell; a caller that cannot name the function receives them
  behind a counted closure that is never applied. The contract grew rule by rule, each with a type
  predicate of its own on the answering side and on the asking side, and several rules avoid it by
  copying the value into the arena, which is allowed only when the value alone owns its cells. What is
  left to do is a refactoring: one predicate over the result type used by both sides, the erased owner
  as the only form of the answer, and the retirement of the arena copies a loop makes of a value it
  accumulates. A parked owner lives until its function returns, exactly as long as the arena copy
  does, so the copies buy no memory; they cost one pass over the value and a test of its sharing per
  iteration. Each retirement needs its own proof that a caller asks on every path, a discarded result
  and a match on the result's shape included, because a function whose caller does not ask keeps the
  owners for the rest of the program.
- **A closure in a cell that replaces a loop's last one.** `loop(i - 1)(Box(run = make(i)))`, where the
  type of `run` is one the closure data gate declines, stores an arena copy of the closure and releases
  the counted one at once. The arena keeps every round's copy until the loop returns: 86 MB after
  400,000 rounds of a closure over a list of two texts at most. A cell that replaces the last one
  could keep the counted closure in a slot instead, the earlier round's released at the back edge, as
  the fields of such a cell that are no closures are.
- **Field-child release where the construction cannot be seen.** The releasing deep copy of a
  constructed arena aggregate decides per child from the instruction that stored it: a fresh value or a
  materialization is released behind the copy, a bare binding read or a machinery-placed slot passes.
  Two kinds of site cannot ask that question and default to passing every child (the copy's retain is
  then the field's only reference): a cell whose source is read at run time while a back edge copies
  a list chain, and a named successor released cell by cell at its let owner. A nested field of a type
  already on the static copy chain (a self-referential aggregate) likewise keeps the shared normalizer,
  whose duplicates are settled by the outer release's cascading walk rather than by a release of its
  own. Recording each field's ownership where the cell is constructed — one note per field, read by
  every normalization site — would make the release exact at those sites too; until then a child an
  unseen construction owns and no other machinery settles stays one count too high per round. The
  shapes still open under poison mode are that recording's work list: a call-result predecessor
  beside a matched-tail successor (crashes), a parameter record consed over a match on the
  accumulator, a record-update successor consing onto a list field, and function values stored into
  returned arena cells (use-after-free aborts) — each needs the per-field notes to release exactly
  where the construction took a reference without also releasing what the call or the owner contract
  already settles.
- **Container normalization does not release what a move copy carries.** The releasing deep copy's
  guarded pass lives on named aggregates alone: a tuple's or a list's counted copy duplicates each
  element word and leaves the source side's references to the surrounding settling machinery. A loop
  that rebuilds `((label, index), value) :: tail` pairs around a string bound once per round then
  keeps one label cell too high per construction site — two stuck cells per call on
  tests/arena_loop_parameter_some_of_released_label_copied_into_arena.ash where the batch head
  settles them through its own paths. Extending the guarded release pass to container normalization —
  one representation-guarded drop per element word, borrowing-aware where the construction is
  visible, the same guard chain the aggregate copy uses — would close it; the element copies already
  reach the deep-copy dispatch, so only the containers' own source-side release is missing.
- **An arena cell shifted through several loop parameters.** A cell of a type with a function field the
  closure data gate declines (`loop(i + 1)(last)(w)`, `w` built over a counted list) stays in the arena,
  and the list it reads is parked beside the loop until the function returns, because a back edge
  releases only the value of the round before. Nothing is left behind, but the loop holds every
  round's list: 78 MB after 400,000 rounds, where a cell that replaces its parameter directly stays at
  16 MB. The remedy is one predecessor slot per parameter the cell passes through, the last of which
  the back edge releases.
- **Private arenas for interleaved tasks.** Children of `all` / `race` and both sides of a `fork`
  share the awaiter's arena, so a scope whose save and restore straddle an await must not rewind it.
  Such a release is skipped while the task is interleaved (see
  [Architecture](../internals/architecture.md#memory-model)), which holds about 160 bytes per await per
  interleaved child until the awaiting scope ends: two loops of 160,000 awaits under `all` peak at 57 MB
  where a sound per-task arena would stay flat. The remedy is a private arena per child with a copy-out
  of its result into the awaiter's arena; the copy-out contract is the missing piece, the same one an
  awaited spawn already lacks. An await inside a nested plain lambda lowers to a blocking run and has
  not been probed for the same hazard.
- **A loop that forks keeps its memory until the body ends.** A child, its place in the group and what the
  round allocated lie in one arena, and the loop gives none of it back once it forked, also when each
  child is joined in its round: about 0.9 KB a fork, 90 MB after 100,000. A private arena per child, freed
  when it was joined, would keep it flat; it needs the copy-out of the entry above.
- **One task spawned twice out of sight of its name.** `spawn` copies the frame, and a reference the frame
  was given when the task was made goes with the copy. Where a binding names the task and its body spawns,
  forks, awaits it or hands it to `all`, `race` or `scope` — a `let`, a function's parameter, or a name a
  match takes out of a list, record or tuple — `SpawnTask` carries `KeepsTask`, so each copy takes
  references of its own and the frame the binding holds gives them back at the binding's scope end through
  the `UnstartedTask` owned slot. Two remedies stay open: a pattern-bound task's owned slot is released at
  the function's exit rather than the match arm's, so under `ASHES_ARENA_POISON` the list it captured is
  still live (two cells) where a `let`-bound task releases it at the arm; and a composite task (a `scope`,
  `all` or `race`) spawned twice whose body captures a value bound inside the enclosing task still lets
  each copy release that value's reference, because the share and return requests are asked only of a
  coroutine frame and a composite has none of its own.
- **Values a detached task cannot take along.** A TLS session holds its own address, so one the spawning
  code opened stays in that code's memory; the handler of `serveTls` opens its own. A value whose type is
  still open where the task is made is not copied either. A program that captures one of them keeps the
  memory of every loop that spawns until the loop ends.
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
  representation, so its values and a loop state reaching one stay in the arena. What such an arena
  result borrows is released on the caller's side: the callee hands the owners it keeps to a caller
  that names it (`GRC_NO_KEPTOWNERHANDOVER`), and a loop over such a value keeps its accumulator's
  successor cells in the arena (`GRC_NO_NONREGULARLOOPARENACELL`). The
  remedy is a counted representation: droppers, normalizers and deep copiers synthesized
  once per declaration that take the element routine as a runtime argument (or a depth counter for a
  single growing self-flow), instead of one per printed instantiation. About 60 walks decline on
  non-regular types, so no step short of all of them changes a program.
- **`exit` below the top level.** A function calling `Ashes.IO.exit` releases what it owns; its callers'
  frames do not unwind. Full unwinding to the entry point is the planned form.
- **A resource captured by an escaping closure can stay open until exit.** A file or socket a match
  arm binds and a function literal of the arm reads is closed with the function's last holder
  (`GRC_NO_RESOURCEKEEPER`, the language reference §16.6): the arm binds a counted keeper cell beside
  the resource, each such literal holds it, and its last release closes the resource. With `hold(n)`
  opening a file and returning a closure over it, these close at the end of each round of a loop:
  a `let` of the call, a call through other functions, the closure never applied, shared by a list,
  stored in `Some`, a record, a tuple or a list built in a helper, captured by another closure, a
  curried literal, a second read of the file in the arm after the closure, two files in one closure,
  and the literal written inside an option, a list or a record in the binding arm
  (`GRC_NO_KEEPERBEHINDRESULTCOPY`). What still stays open, or costs memory:

  | Shape | Today |
  |---|---|
  | a resource bound inside an `async` body | stays open (no keeper is bound there) |
  | a function over a resource taken out of a parameter (`let hold r = match r with \| Ok(fh) -> given (n) -> ...`) | closed with the function's last holder where every use of `hold` is a complete call that hands a value just opened over (`GRC_NO_HANDEDOVERRESOURCEVALUE`); open where one call's value is named again, where `hold` is used as a value, where the parameter is not the last, and where the value comes out of another function (`hold(reopen(path))`) |
  | the literal also captures a function the program's admissions decline, or a value of a type nothing in the program settles (`let hold k r = ... given (n) -> k(read(fh)(n))`) | stays open and leaves the 16-byte keeper: such a capture has no counted copy, so the literal stays a region closure. A parameter whose type only the literal settles is closed (`GRC_NO_RESOURCEHOLDERCAPTURETYPES`), and so is one of an open type that nobody can read (`GRC_NO_UNREADCAPTUREDVALUE`) |
  | `hold` applied further in the same call (`hold(open(p))(1)`) | stays open, no memory: the call census takes only a call of exactly the function's own parameters |
  | a returned function that calls a member of the recursive group `hold` belongs to | stays open and leaves the 16-byte keeper: the literal captures the member's closure, whose type the literal itself declines. Without such a capture a member lowered before `hold` closes the file (`GRC_NO_CALLBEFOREHOLDERFUNCTION`) |
  | a resource bound by a `let` or a parameter | as before the keeper: closed by its scope or moved into the closure, never counted |
  | a list literal of such closures built in a loop's own body | closed when the loop function returns, not per iteration: the loop holds the counted closures until then, so a long loop runs out of descriptors |
  | the closure passed to a loop as the call that makes it (`loop(3)(hold(1))(0)`), and one stored in a list twice behind another local function (`let w x = g(x) in sum([w, w])(0)`), in a program whose other closures decline the function type | stays open; the closure, its environment and the keeper stay live (3 cells per call). In a program that admits the type to counted data both are closed (`GRC_NO_KEEPERCOVEREDCLOSURE`); a generic function walking a list of functions no longer declines it (`GRC_NO_OPENCLOSURELISTCAPTURE`), a curried reader (`let read fh n = ...`) captured by such a closure still does |

  A `let?` whose payload type holds a resource is lowered as the match it abbreviates
  (`GRC_NO_RESOURCELETRESULTMATCH`), so its binder is owned and kept like an arm's; before, it had no
  owner and the resource stayed open with or without a closure. The sites are found by the pass that
  discovers types before the emitting one; a program that pass does not run over (one with
  inferred-trait elaboration off) keeps the old lowering. The loop
  row is the existing accumulation of owners behind a region value in a loop frame; releasing them at
  the back edge closes it for every counted value. The last row: the argument of a loop is released
  behind the call only for a function type admitted to counted data, and one closure of the type
  without a complete copy anywhere in the program declines it. A `let` of the call asks the callee
  for the closure owned and is released whatever the type.
  A parallel worker handed such a closure borrows it from the scope that started the workers, also
  when the worker's callback is the function's only holder (`map(callback(hold(v)))(xs)`): the
  callback is released by the thread that made it. A worker cannot apply the function or open a
  resource of its own (`ASH018`), so no keeper is ever allocated on a worker.
  A reference a top-level region closure takes to a counted closure without an arena copy
  (`let g = hold(1)` then `let pick v = g`) is owned by a slot of the program entry and released at
  its normal end (`GRC_NO_ENTRYKEPTCLOSURECAPTURE`), inside a function by a slot of the function
  (`GRC_NO_FUNCTIONKEPTCLOSURECAPTURE`).
- **A resource inside a value is owned across a call only for callees proven to read, and a value
  handed to a consuming function can be used again.** The language reference §16.3.1 gives a value
  holding a resource one owner (its binding,
  or the caller for an unnamed argument). Built so far: a named value matched by arms that only
  read what they take out keeps its owner, which closes the resource once at the end of its scope
  (`GRC_NO_BORROWEDRESOURCEARM`); before, a second match read a closed file and closed it again.
  A second match of a value an arm of an earlier match consumed (closed, returned, stored, captured
  or handed on a resource it took out) is an `ASH008` (`GRC_NO_CONSUMEDRESOURCEVALUEMATCH`); it
  compiled and read the closed file. Not built:

  | Shape | Today | By the reference |
  |---|---|---|
  | a callee whose arm does more than read a name it binds while its parameter's type is still a variable (`\| Error(e) -> Ashes.IO.print(e)` beside `\| Ok(fh) -> read(fh)`), a callee that reads through a second function of its own (`use2 r = use(r)`), a parameter that is not the last, a function called before it is lowered (recursion), a callee reached through a value (`apply(use)`) | stays open: not proven to only read | closed once by the caller |
  | the value passed to a function that is not proven to only read, then matched or passed again | compiles; the file stays open | `ASH008` when the callee consumes |
  | a value named more than once in its scope, matched through a list cell or a binder whose type is still a variable, by an arm that does more than read a name it binds (`\| Ok(fh) :: rest -> read(fh) + length(rest)`) | stays open (`GRC_NO_REUSEDRESOURCEVALUEARM`): the walk cannot tell whether the arm consumed the resource, and "named more than once" is a count, not liveness, so the last match does not close either | borrowed, closed once by the value |
  | the same with a function of the arm capturing a binder | as before: the arm hands the resource to the keeper, and a later match binds it again | `ASH008` at the later match |

  Built across a call (`GRC_NO_RESOURCEREADINGPARAMETER`): a function proven to only read the
  resources inside its last parameter borrows its argument, so `let r = open(..) in use(r)` and
  `use(r) + use(r)` leave the binding its owner, and `use(open(..))`, `use(take(open(..)))` and
  `open(..) |> use` bind the argument first so that it has one. An arm over a value its function
  has no owner for (a parameter) closes nothing implicitly (`GRC_NO_UNOWNEDRESOURCEVALUEARM`).
  The `ASH008` of the third row is deliberately not built. The proof of "only reads" is one-sided:
  it fails for callees that are harmless (the first row), and a diagnostic on every callee that is
  merely unproven would reject programs that work today. A sound version needs the opposite
  proof, that a callee does consume (an arm that closes, returns, stores or captures a binder
  whose type holds a resource), which needs the binder's type at summary time: either the
  parameter-type facts of the discovery pass carried into the ownership summaries, or summaries
  computed after inference. Until then an unproven callee keeps the file open and never closes it
  twice.
  The earlier last-holder proof (`GRC_NO_UNPROVENCLOSUREOWNER`, `GRC_NO_SCOPERESULTCLOSURECLEANUP`)
  still decides the closures that hold a resource without a keeper.
  These resources stay open until the program ends, without a warning, a leaked cell or a second close,
  because the compiler cannot follow who holds them: one a function answers after handing it to another
  function (`let pick c = same(f)`); a captured parameter of a function whose caller moved the resource
  into it; the argument of `applyOpen(raw)` in a program where some literal answers a captured resource;
  one a function literal captures and stores in a tuple; and one that a `match` guard releases before it
  fails, on the paths that did not run the release. A file, the pipes of a process, a socket and a TLS
  session are never closed twice: the handle knows whether its file or socket is still open
  (architecture.md, "File handles"). A resource of a type with a declared destructor is closed twice in
  the rare case: a value holding one that is perhaps stored twice (`let k = if c then r else s in let t
  = (k, 1) in let u = (r, 1)`, `r` a `Result`); a parameter closed behind a branch that closed a choice
  it was one of; and one stored or closed behind a call that is not proven to close it but did (accepted
  by the language reference §16.3.1). A declared resource is a pointer of the library's own, which
  leaves no room for one, and a table of live handles could not tell an address the library hands out
  again. The value stored twice needs a copy with the resource left out, made where the flag tells that
  it was given away. The unproven call is

  ```ash
  let maybe h close = if close then shut(h) else "open"

  let _ = maybe(f)(c)
  in shut(f)
  ```

  with `shut` calling the declared destructor: it is accepted, and when `c` holds the destructor runs twice
  (with `free`, the program aborts). The remedy: the ownership summary already sees that `maybe` closes `h`
  on some paths and not on all. The caller hands such a function a cell beside the argument, one while it
  still owns the resource; the function clears it where it calls the destructor or gives the resource away,
  and passes it on to a function of the same kind. Behind the call the cell is the owner's flag
  (`OwnedFlagSlot`), and the uses behind it answer the given-away word as behind a branch
  (`GRC_NO_RELEASEDHANDLE`). It needs a hidden argument for such functions in the calling convention, so a
  function value and any callee the compiler cannot name stay as they are.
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
- **A generalized function used at several types declines every type its closure could have.** A
  `let f n = given (acc) -> ...` is generalized, so the closure it returns is recorded at its open
  type (`a -> a`) with a capture of an abstract type, which no normalizer can copy. That label
  declines every function type it could be an instance of, `Int -> Int` included, for the whole
  program. Such closures stay in the arena. A local function
  whose every read settles on one closed type is lowered at that type instead
  (`GRC_NO_SINGLEINSTANCELOCALFUNCTION`) and declines nothing. What remains is a local function read
  at two types or handed on uninstantiated, and every generic top-level function that returns a
  closure, the standard library's included (the stages of `Ashes.Task.Parallel`'s list helpers
  decline `List<Int> -> List<Int>` in any program that uses them). The remedy for those is one
  label per instance, as element specialization makes for top-level functions; until then the decline is
  sound and costs that memory.
- **A counted closure applied in a loop is kept until the loop's function returns where a
  successor left in the arena holds a part of what it answered.** A closure's result may point at
  a capture without a reference of its own, so the closure a `let` owns outlives the let when the
  let's body applies it and yields an unowned heap value (`GRC_NO_APPLIEDCLOSURECAPTUREBORROW`).
  A loop releases each iteration's closure at the back edge when no successor can hold a part of
  the application's value, and stays flat: a list of numbers computed from it, a text, list, pair,
  record or closure state normalized onto the counted heap. Only a successor that stays an arena
  value and is built from the application's value (a text handed on as it is beside a list naming
  it: `if c then go(st)(t) else go([keep])(keep)`) moves the closure onto a list released when the
  function returns, one cell an iteration; the measured case grows the same way without the rule
  on main (172 MB against 164 MB at 400,000 iterations). The reach test follows values, not types
  or run-time paths, so it also keeps a closure whose answer the successor only copied from.
  Outside a loop the closure lives until its function returns, and the rule fires for results
  that borrow nothing, since no analysis says which results hold a capture. The remedy is a
  per-label fact "the result holds no capture it does not own" (then the let releases as before),
  or a result copy that takes its own references to the counted parts, as closure results get.
- **A queued reduce keeps every operand until the program ends.** The reduce queue publishes
  `f(element)` and `combine(left)(right)` into item slots and nothing releases a slot's value: a
  reduce over N elements of a counted type leaves 2N-1 values in the workers' chunks (N = 13, 26,
  52, 104 strings leave 25, 51, 103, 207; `ASHES_RC_LEAKCHECK=2` reports them as
  `ashes-rc-worker-live`), and the root is copied to the caller. The queue runtime has no types, so
  it cannot drop a value, and a result's ownership is known only from the producing closure's
  owned-result bit. The remedy is in the lowering: pass the queue wrappers of `f` and `combine`
  that normalize each result to an owned cell of the running thread and, in `combine`'s wrapper,
  drop both operands after the merge. Under the worker owner rule that releases the operands the
  combining thread allocated itself; an operand another thread allocated needs a list of cells per
  descriptor that its owner drains before it claims the next task, with the same wrapper as the
  dropper.
- **Closures of a program too large to lower more than twice.** Where the lowering made with the
  closure-data gate's admissions is rejected, one with every function type declined is tried
  (`GRC_NO_DECLINEDRETRYWITHOUTLETS`), but not for a program of more than a million lowered
  instructions. Such a program keeps its first lowering, in which a list literal does not release
  closures calls returned to it. No program this large that is rejected is known.
- **The open type of an empty-list arm at a join.** When one arm is `[]` and the other's type is not yet
  unified with it, the join reads the element type as one no value has and would copy a list as
  scalars; no program is known where the copied list is not empty.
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
- **Loops replacing a closure parameter keep their region.** A loop handing a new closure to its
  next iteration (`hold(i - 1)(step(i)(i))`) leaks no cell, but never restores its region at the back
  edge, so memory is linear in the iteration count. The parameter is placed in the arena, so its
  successor may point into the region. A named callee does return an arena closure there (20.5 MB at
  100,000 iterations, 69.7 MB at 400,000). A constrained local function's closure is counted, but an
  owned slot keeps it and the parameter only reads it (`GRC_NO_REPLACEDCLOSURESUCCESSOR` releases the
  replaced one): 49 MB at 100,000 iterations, 94 MB at 200,000 and 180 MB at 400,000, about 440 bytes
  an iteration. Needs such a parameter placed counted, with the owned slot's reference moved into it
  at the back edge, and the copy of a constrained call's closure made independent of the region: a
  copy may still share a capture that lies there (`CopyOutClosure.SourceRegionKept`). The first half
  is in place: each such parameter has a reference of its own, taken at the back edge and released
  when no successor can borrow the old value (`GRC_NO_OWNEDCLOSURELOOPPARAMETER`). The region reset
  is not: tried as one more condition on the plain reset (every closure successor counted, with a
  dropper, and no static-evidence copy kept by the iteration), it brought a loop shifting its
  closure between two parameters from 135 MB to 8 MB at 400,000 iterations and printed a wrong
  number with exit code 0 in every poison mode. A counted closure a callee handed over releases the
  counted cells it captured but may still read arena data its callee left in the caller's region
  (the pair-building closure a stage closure captured), and nothing at run time tells the two apart.
  It needs the handed-over closure to say that it holds nothing of the arena, a header bit set by a
  copy that copied every capture. With the parameter's own reference in place,
  `GRC_NO_REPLACEDCLOSURESUCCESSOR`, `GRC_NO_INLINECLOSUREHANDOVER` and
  `GRC_NO_KEPTCLOSURESUCCESSORPOSITIONS` change neither the output nor the live count of the loops
  measured (shift, gather, stay, wrap, pairs, a closure kept in a list or pair beside the parameter,
  and a successor chosen by a call), singly or together; they are kept for the parameters the rule
  does not reach (open types, coroutine bodies, programs with capability handlers).
- **Closures replaced beside an arena wrapper live until the loop returns.** A loop handing on a new
  closure each round beside a wrapper closure calling the old one
  (`go(i - 1)(next)(given (u) -> a(u) + ".")`) keeps the wrapper in the arena when its function type
  is declined, so the loop never resets its region and never normalizes its successors. It leaks
  nothing: the old closure's reference is parked on a list until the loop returns, because a
  wrapper may hold the closure, and a wrapper that could not copy it (a long shared list) keeps a
  reference of its own on a second list. Each round therefore costs the closure it replaced, two
  list cells and the wrapper: 37 MB at 100,000 rounds, 70 MB at 200,000 and 127 MB at 400,000 for
  two such loops over a 500-element list, linear, against 16, 25 and 37 MB where the wrapper is
  built counted and released at the back edge, about 3.4 times. Needs the wrapper counted where it
  captures only the loop's closure parameters, so the predecessor is released at the back edge and
  the region is reset.
- **A let's closure wrapped for the next round lives until the loop returns.** A loop handing the
  next round an arena wrapper over a counted closure one of its lets made
  (`let next = mk(xs) in go(i - 1)(given (k) -> next(k) + ".")`) leaks nothing: the wrapper holds the
  closure with a reference a list beside the loop owns, released when the loop returns or handed to
  the caller with a result that reaches it. Each round therefore keeps its closure and one list
  cell: 29 MB at 100,000 rounds, 49 MB at 200,000 and 90 MB at 400,000 over a 500-element list,
  linear, against 25, 41 and 78 MB for the same loop leaking four cells a round before. Needs the
  same remedy as the entry above: the wrapper counted, so it owns the closure and the back edge
  releases the wrapper it replaces.
- **An argument cell built inside such a round is not released.** Beside an arena wrapper
  successor the back edge keeps every owned slot a closure might reach. A closure a call made over a
  cell of the iteration and passed on to a second call
  (`let next = both(g)(mk(Ashes.Text.fromInt(i) :: xs)) in go(i - 1)(xs)(given (k) -> next(k) + ".")(g)`,
  beside a stored declining thunk) sits in a slot whose predecessor slot is then overwritten: six
  cells a round are left to nobody. Needs the back edge to know that a wrapper holding only counted
  closures with references of their own borrows none of the iteration's slots.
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
- **Closure arguments of a constrained call at a type kept out of counted data.** A counted closure a
  loop passes to a constrained function that may return it, or a closure over it (`choose(first)
  (second)(n) :: acc`), is retained for the result and released behind the caller's copy of it
  (`GRC_NO_DICTIONARYCALLCLOSUREARGUMENT`). When some closure of the type cannot be owned by counted
  data the copy may still read the argument, so the retain is left: 160 cells for 60 iterations
  keeping their results in a list.
- **A closure over a loop parameter the exit keeps.** A loop called with an arena list copies it onto
  the reference-counted heap at its entry and releases the copy at its exit. A closure in one of its
  exits over a name matched out of the list stores an arena copy when the loop alone holds the list
  (`GRC_NO_LOOPEXITCLOSURECAPTURE`). Two results still reach the list another way, and it is kept
  unreleased for them: a closure bound before the loop decides whether to go on (`let read = given (k)
  -> .. tail in if n == 0 then read else loop(tail)`), where a copy would be made every iteration, and
  a call over a matched part (`reader(tail)`). An owner handed on behind an arena result would release
  both.
- **An arena aggregate holding a closure of a polymorphic label.** A closure a constrained function
  builds (`a -> (a, Str)`, capturing its dictionary at the open type `a -> a -> a`) is counted. The
  gate now judges such an open captured type by the facts, its variables as wildcards
  (`GRC_NO_ABSTRACTCAPTUREDCLOSUREADMISSION`), and an arena cell, constructor or returned aggregate
  at a concrete type stores the closure's arena copy (`GRC_NO_ARENAELEMENTEVIDENCECLOSURECOPY`,
  `GRC_NO_EVIDENCERESULTSLOTDEMOTE`). A list a generic dictionary-passing loop conses it onto is
  still arena, and its cells store the arena copy too (`GRC_NO_LOOPCELLEVIDENCECLOSUREHEAD`,
  and `GRC_NO_LOOPLETEVIDENCECLOSUREHEAD` for a head the loop bound with a let): 0 live,
  at about 320 bytes of arena per element where the counted closure took about 190 bytes. Counted
  cells would avoid the copy, but admitting the open element type as a counted list element left
  them owned by nobody (400,001 live at 100,000 elements) and needs the caller side of the loop's
  result at the concrete type.
- **Code outside the general ownership contract.** The contract is off in code a parallel worker may
  run, in coroutine bodies, and in a whole program some handler of which can leave a post that owns
  nothing. Counted values are released there only by the older rules, so programs leak that are at
  zero otherwise. A thunk handed to `Ashes.Task.Parallel.both` directly, or through
  `bothWithWorkers`, and everything it calls is such code too: it used to be lowered under the
  contract and counted, from two threads, values both hold (`GRC_NO_PARALLELBOTHWORKERSEED`). Every
  zero measured before that with `Parallel.both` was therefore not a worker result, the `both` half
  of the first row below included; two loop tests that ended with no live cell end with 278,758 and
  408,088 as worker code. A function such a thunk reaches is outside the contract for every caller,
  ordinary code included. Eleven closure-loop shapes, run on small inputs, with no crash in any:

  | Context | Live cells at exit |
  |---|---|
  | `Parallel` worker (`map` and `both`) | 0 to 29 |
  | Called from an async body (measured before `GRC_NO_ASYNCCALLEECONTRACT`, not since) | 1 for three shapes, 4,833 to 5,034 for eight |
  | Under a pending post that owns nothing | 0 to 156 |
  | Beside such a handler, called outside it | 0 to 265 |
  | With the contract on | 0, two shapes 155 and 230 |

  A function an async body calls is no longer such code: it keeps the contract, for callers in tasks
  and outside them (`GRC_NO_ASYNCCALLEECONTRACT`). Five calls building 1,000 integers each left 9,995
  cells and now leave none; a loop of 400,000 awaits calling a list function each turn went from
  495 MB to 8 MB. Fourteen bodies holding closures, texts, records and joins across awaits went from
  4,114 to 5,729 cells to none for four and 7 to 153 for ten.

  A body that suspends follows the contract as well (`GRC_NO_ASYNCBODYCONTRACT`): its owned slots are
  saved locals of the frame, and the dropper releases them when the task ends suspended. A task result
  built in the body over reference-counted parts (`label(t) :: names`) and the cell a task left on the
  path after an awaited `Error` are released: 606 and 4 cells to none. A closure a callee returned,
  bound in the body, is asked for whole and released (`GRC_NO_ASYNCBODYCLOSURERULES`): 1,016 cells to
  none. The looping coroutine of an async `let recursive` helper is lowered as an ordinary loop under
  the contract (`GRC_NO_ASYNCLOOPCONTRACT`): a loop of 400,000 awaits that replaces a text and a list
  each turn went from 135 MB, growing with the turns, to 8 MB flat with no live cell. Most other rules
  that decline in a coroutine body still decline there. What is left:

  - a closure parameter of such a loop, which stays an arena value: the closures of one of the
    fourteen bodies above, 43 cells;
  - a body that completes without suspending is not under the contract: it asks its callees for
    arena results (`GRC_NO_OLDERRULEBODYARENARESULT`), one copy of each call result, where a body
    under the contract would take the counted result as it is;
  - a text a call builds for a runtime operation whose task is created, never started, and bound to
    a name used otherwise than as the operand of an `await` of the same body, or as a branch of that
    operand (a task handed to a function that drops it): one cell a task, and the same
    for a named text such a task took a reference to (`GRC_NO_OPERATIONTASKRETAINSTEXT`). A task that
    runs owns its text and releases it at its teardown (`GRC_NO_TASKOWNEDTEXT`); one bound and
    awaited in place or not used at all is torn down by its binding (`GRC_NO_UNSTARTEDTASKSLOT`).
    The remedy for the rest is a started flag in the task header, set where the scheduler first
    takes the task, so that a release can tell a pending task from one never started;
  - an `async` body bound by a `let` and never started: its frame is dropped by nobody, so the
    owned values it captured stay;
  - a task still suspended when the program ends through `Ashes.IO.exit` called inside a run: its
    frame is not dropped, so every owned value it holds stays. A run that returns drops the frames
    of the tasks it abandons (`GRC_NO_ABANDONEDFRAMETEARDOWN`).

  A chain of successor closures in worker code stays in the arena
  (`GRC_NO_WORKERSUCCESSORCHAINARENA`): it leaks nothing, and its memory grows with the links.
- **Successors over a list the loop builds.** `go(i - 1)(i :: xs)(given (x) -> .. total(xs)(0))`
  copies `xs` on every iteration, in and outside worker code, so its time is quadratic.
- **Fresh parts of an arena tuple kept over several turns.** A loop handing on a tuple with a part
  whose type it never learns keeps the tuple in the arena; a fresh list of cells with a function
  field in it is owned for one turn (`GRC_NO_REPLACEDTUPLEELEMENT`). Handed on for more turns (the
  same tuple on another branch, a tuple rebuilt from its parts, the previous tuple beside the new
  one), it is kept until the loop returns. Needs the same list of owners beside the loop.
- **A possibly redundant copy before a let.** The arena copy of a handed-over result made before a
  let that reads it (`GRC_NO_CONSEDHANDOVERSUCCESSORLET`) shows no leak when switched off: the copy
  at the self call that builds the let again (`GRC_NO_REBUILTSUCCESSORNAME`) and the list keeping a
  loop's earlier holders (`GRC_NO_CLOSUREHOLDERLOOPPREDECESSORKEEP`) cover its test between them. Remove
  it once a program is found that needs it, or none is.
- **Older checks beside the proof of a successor's children.** The copy of a named loop successor
  releases a child only when the cell is known to hold a reference of its own to it
  (`GRC_NO_PROVENSUCCESSORCHILD`). The checks written before it for a bare field read, a retain left
  without effect and a value an owned slot holds are part of that proof, so the separate test ahead
  of it can go once the proof has been in use for a while. A successor written in the call itself
  still says "release unless known borrowed"; the test
  `loop_successor_tuple_or_cell_over_a_capture_a_matched_name_a_call_or_a_let_keeps_each` guards it
  until that path asks for the same proof.
- **Closure-holder captures.** A closure capturing a handed-over value of a named type with a
  function field (an `Action` holding a closure) is handed over inside its constructor as a counted
  copy (`GRC_NO_HOLDERCAPTURERESULT`), except when it also captures a local function whose own
  environment is not empty, or when the captured value or a captured list lies in the arena at run
  time. Its owners then stay. The first needs such a function capture retained by the copy; the
  second needs a complete copy of an arena value of the type, without copying a list on every call.
  A loop consing such a result onto a list leaves the cell of the closure's constructor behind: the
  copy into the arena list covers only the constructors without a closure.
- **Owners a loop holds until it returns.** A loop calling a function that hands owners over with an
  arena result (`go(i - 1)(acc + size(some(5)([])))`, `some` keeping tuples of closures of a declined
  type) puts each call's owners on a list released at the loop's return, though the result is used up
  in the same iteration: nothing is left at exit, but memory grows with the loop (143 MB at 200,000
  iterations, 8 MB with the call in a function of its own). A back edge could release the owners of a
  call none of its successors reaches.
- **A call's new value for a loop parameter kept in the arena, held for the whole loop.** A list
  parameter an arena constructor stores (`loop(i + 1)(churn(2)([]))(Cell(prev))`, `Cell` of a type
  holding a declined closure) stays in the arena, and the call result handed to it each round is
  kept by a second reference on the list the loop releases at its return
  (`GRC_NO_FRESHCALLRESULTFORARENAPARAMETER`): nothing is left at exit, but every round's value
  lives until the loop returns, one list cell a round beside it. A reference-counted parameter whose
  arena constructor takes a reference the back edge releases with the constructor would free each
  round's value as soon as no successor holds it; so would an arena the back edge resets. A list a
  `let` names first (`let more = grow(prev)(i) in loop(..)(more)`) is kept the same way
  (`GRC_NO_RETAINEDOWNERFORARENAPARAMETER`), and so is the reference a constructor consed onto an
  arena accumulator takes of such a list in the same round
  (`let more = grow(prev)(i) in loop(..)(more)(Cell(more) :: acc)`, `GRC_NO_HANDEDONLETOWNERKEPT`):
  one more list cell a round.
- **A pair's list a later turn still holds, kept for the whole loop.** A loop generic in one part of
  a pair keeps the pair in the arena. A new list in it that a later turn carries on (the pair
  written again around it, the old pair handed on in place of the new one, or shifted into a second
  parameter) is kept until the loop returns once the next new list takes its slot
  (`GRC_NO_REPLACEDTUPLEELEMENTKEPT`): nothing is left at exit, but peak memory grows with the turns
  (25 / 41 / 78 MB at 100,000 / 200,000 / 400,000 turns of a loop shifting the pair, 12 / 25 / 45 MB
  before closures of such types were counted, when the lists lived in the loop's arena). An owner
  that moves with the parameters at the back edge would release each list in the turn that drops
  it.
- **A let-bound closure a call's closure borrows, kept for the whole loop.** A loop that hands on a
  closure a call built over a `let` of the iteration (`let made = mk(xs) in let next = both(g)(made)
  in loop(i - 1)(given (k) -> next(k) + ".")`) puts a second reference to the `let` on the list the
  loop releases at its return (`GRC_NO_CALLCLOSUREBORROWKEPT`, `GRC_NO_CALLCLOSUREBORROWPARKED`),
  since the copy of the call's closure borrows the `let` as the original did; without it the next
  round read a freed closure. Each round's closure therefore lives until the loop returns, though
  only the last round's is still reachable: nothing is left at exit, but memory grows with the loop
  (127 MB at 400,000 rounds). The copy of the call's closure taking references of its own to what
  its environment holds would let the back edge release each round's `let`.
- **A call result an arena closure of the round borrows, kept for the whole loop.**
  `latest(n - 1)(Some(two(t)(g(Unit))))` beside a stored declining thunk parks the text `g(Unit)`
  returned in an owned slot the closure borrows. Where the back edge cannot prove the round before's
  text dead (here the other arm passes the old closure through), it goes onto a list the loop
  keeps until its return (`GRC_NO_OVERWRITTENPREDECESSORKEPT`): nothing is left at exit, but one
  text and one list cell live for each such round, though only the last closure is reachable. The
  released compiler lost them outright. A proof per arm, not per loop, would release them at the
  back edges that rebuild the closure. The same list keeps the argument handed over for an arena
  result (`let a = part(x) in loop(i + 1)(n)(if c then a else st)(given (j) -> show(st))`,
  `GRC_NO_HANDEDOVERARGUMENTPREDECESSOR`): linear in the rounds as before, but up to 64 % more
  memory a round than the released compiler, which lost the values without a list cell.
- **Release of long constructor chains.** The dropper of a recursive type (`__rcdrop_general_N`)
  calls itself for a field of its own type, one stack frame per level: `Link(Str, Chain)` and a tree
  that is deep on its left, both of 1,000,000 levels, overflow the default 8 MB stack at their
  release. Lists are released in a loop, and closures through a queue
  (`GRC_NO_CLOSURERELEASEQUEUE`). A cell of a named type has no spare word naming its dropper, so the
  queue needs one list per type, linked through the count word of the dead cells.
- **Copy of long closure chains.** Copying a chain of arena closures onto the counted heap runs one
  environment normalizer per link, each from within the one before
  (`__ashes_closure_env_normalize`), so a long chain copied at once overflows the stack: on a worker
  thread's smaller stack at 20,000 links. A loop that keeps its closure parameter in the arena copies
  the chain at every step (`GRC_NO_ARENASUCCESSORCLOSURECOPY`), which also makes it quadratic: 20,000
  links take 20 seconds, and 6 milliseconds with the copy switched off.
- **`List.map` to lists of records.** `mapGo` is lowered to a loop when the mapped function returns a
  record, and stays recursive when it returns a list of records, about 1 KB of stack per element:
  `map(given (i) -> jobs(i % 4))` over 200,000 elements overflows the default stack.
- **Known functions captured by closures.** A closure calling a top-level function captures that
  function's closure value, also when the function has an empty environment and is therefore one
  constant (`look k m` captures the library's `getInt`, and every closure calling `look` captures
  `look`). The capture costs an environment word and a copy of the function's closure per counted
  copy, and it declines the type of the capturing closure for counted data: by type, because a
  generic library closure that cannot be copied may have the captured function's type, and by the
  function itself, because `look(k)` reads `getInt` out of `look`'s environment, so a released copy
  of `look` would leave a dangling pointer. The values behind such a closure are then handed to the
  caller as kept owners (`GRC_NO_UNIFIEDKEPTOWNERS`) instead of being released at the return. Not
  capturing a known function with an empty environment, and rebuilding its closure where it is used,
  would leave `look` without captures, and so on up the callers: smaller environments, fewer copies,
  more types admitted. It changes the code of every program, so it needs its own round of
  verification.
- **A sequential `both` of closure lists.** A `Parallel.both` whose thunk returns a list of closures
  that a call copies onto the counted heap is lowered as the tuple literal of its two applications,
  which owns both results (`GRC_NO_SEQUENTIALBOTHCLOSURELIST`); with the list on the left, the right
  thunk no longer runs on a worker either. Such a `both` runs sequentially: the cost is the lost
  parallelism. The same holds for a left result without an arena copy, such as a list of lists of texts.
  Needs the forked path to own the left application's result.
- **Arena copies of a requested result part.** An arena closure or arena cell built from a part of a
  call result held under a hand-over request stores an arena deep copy of the part
  (`GRC_NO_ARENAHOLDERREQUESTEDPARTCOPY`), so the request stands and the result is released. The
  copy lives beside the counted original until the caller returns: peak memory is about 1.9 times
  (491 MB where 260 MB sufficed at 2,000,000 elements, the latter leaking), time and memory linear.
- **Arena copies of a let record captured by a successor closure.** An arena successor closure
  stores an arena copy of the let-bound record it captures each iteration
  (`GRC_NO_ARENASUCCESSORCELLCOPY`), so the record's retains are released at the back edge. The copy
  is taken only when it is bounded by the iteration's own work (the record reads scalars, top-level
  functions and parameters every self call rebuilds from them); memory stays linear in the chain
  the loop keeps, about 9% above the leaking build.
- **Stage closures consed in a loop.** A counted closure a call produces into an arena cell
  (`stage(x) :: acc`, the type declined) is copied into the arena and the counted original released
  (`GRC_NO_ARENACELLFRESHCLOSUREHEAD`): about 2.3 times slower at large N, with less memory (385 MB
  where the leaking build took 610 MB).
- **Cost of the owners kept beside a chain of successor closures.** When the captured let record
  holds a parameter that grows every iteration (`registry` pushed onto), the arena copy of
  `GRC_NO_ARENASUCCESSORCELLCOPY` would be quadratic, so the record's references are kept on a list
  and handed to the caller with the chain (`GRC_NO_SUCCESSORCLOSURECELLOWNERS`): one more counted
  cell per iteration, 138 MB at 400,000 iterations where the leaking build took 123 MB. A caller
  that applies a function value asks for the list only when a function handing one on was lowered
  before it, and otherwise the references stay unreleased. A chain built and dropped in every iteration
  of a caller's loop is released when that loop returns.
- **Cost of the arena copy of a closure in a returned or consed pair.** A counted closure a call
  returned into a pair that a function returns or a loop conses onto its accumulator is copied into
  the arena and released (`GRC_NO_TRANSFERREDTUPLEFRESHCLOSURECOPY`): at 400,000 pairs about 0.2 s
  where the leaking build took 0.06 s (0.04 s against 0.02 s consed), with less memory.
- **Cost of the lists kept by a loop returning declined closures.** A loop whose result holds only
  its latest closure (`latest(n - 1)([stage(["a"])])`) keeps every earlier iteration's owner on a
  list until its caller releases them: 90 / 172 MB at 100,000 / 200,000 iterations against 41 / 70 MB
  with `GRC_NO_UNIFIEDKEPTOWNERS=1`, both linear. Releasing an iteration's owner at the back edge
  once no closure in the successor borrows it would bring the constant back.
- **Owners released at the back edge by type only.** A loop whose parameters are all scalars,
  counted values of a type without a function, or handed on unchanged at every back edge releases
  the owners a call handed over at each back edge (8 MB flat at 100,000 / 200,000 / 400,000
  iterations, against 33 / 61 / 119 MB before). Every other loop keeps them until it returns, with
  no reach analysis of the successor: the loop above stays at 90 / 172 / 340 MB, and a loop consing
  the handed-over pairs onto its accumulator at 37 / 66 / 123 MB (there the successor does hold the
  value). A borrowed list parameter the loop walks (`loop(rest)(..)`) is in neither group and
  needs the successor's reach.
- **Parked lists of a loop that replaces its closure.** A loop making its closure parameter anew
  each round over a list a call returned releases the list of the round before last at the back
  edge only where no successor reads a parameter that can hold a closure: 16 / 25 / 41 MB at
  100,000 / 200,000 / 400,000 rounds, against 29 / 49 / 90 MB while it leaked. Where a successor
  may be the parameter itself (`if c then f else adder(..)`, two parameters swapping, the closure
  consed onto an accumulator) every list is kept until the loop returns, with one list cell each:
  29 / 53 / 102 MB, more than the leak it replaces. Releasing there needs to know at run time
  which closure the successor is. The growth that remains in the proven case is not counted
  memory and was not traced.
- **Cost of handing on a closure a captured pair keeps.** A closure capturing a pair of closures over
  a long shared list (`cap((mk(xs), mk(xs)))`) no longer leaks the closures the pair stores uncopied:
  each goes onto a list handed to the caller with the capturing closure. A loop keeping 400,000
  such closures peaks at 184 / 365 / 725 MB for 100,000 / 200,000 / 400,000 iterations against
  102 / 201 / 393 MB while it leaked, both linear. Per kept closure that is 450 to 700 bytes against
  the 250 to 390 of the leaking form: each call adds one 16-byte list cell per closure the pair
  keeps, the tuple of those lists, an 8-byte environment and the closure wrapping it so the caller
  can release owners it cannot name, and one list cell in the loop that receives them. A capturing
  closure that owned the pair's closures itself would need neither the list nor the wrapper around
  it.
- **LLVM version check of the self-hosted compiler.** The expected version is read from the marker
  file staged beside the executable, which proves the library matches what was staged. A constant
  compiled into the compiler would be stricter and needs a build step the self-hosted packages lack.
- **Arena poison coverage.** `ASHES_ARENA_POISON=1` does not fill a chunk that was unmapped and mapped
  again (a stale read there sees zeros), the tail of a saved chunk when a later copy-out grew into a
  fresh chunk, task-arena switches, or the to-space and blob arenas. `ASHES_ARENA_POISON=2` covers the
  first two. It checks the loads generated for a program's own reads, not those inside runtime
  helpers: a copy of a stale cell copies the poison and is caught when the copy is read, and bytes
  behind a string view are not checked.
- **A scope's list behind a cell that replaces a loop's state.** `let r = (let names = .. in let z =
  Jobs(names) in z) in latest(i + 1)(n)(r)`, with the cell's type kept in the arena (a declined
  function field): each turn's list is moved onto a list beside the loop and released when the
  function returns, or handed on with its result (`GRC_NO_VIEWEDOWNERLEFTTOSUCCESSOR`). Memory grows
  by one list a turn until then, as it did when they leaked, where a one-turn owner would hold one:
  the turn that replaces the state makes the list before it dead. That needs the back edge to know
  which parameter holds the scope's result, as the replaced-cell predecessor does for a cell written
  in the successor (`GRC_NO_REPLACEDCELLFRESHFIELD`).
- **A fresh field a loop's arena accumulator keeps a part of.** `match Jobs(churn(k)([])) with |
  Jobs(js) -> loop(i + 1)(n)(Jobs(js) :: acc)`: each turn's list stays counted and is kept on a list
  beside the loop, one extra cell a turn, until the function returns
  (`GRC_NO_FRESHFIELDLEFTTOSUCCESSOR`). An arena copy of the list where it alone owns its cells, as a
  cell consed directly takes (`GRC_NO_ACCUMULATEDCELLFRESHFIELD`), would free the counted cells each
  turn and need no list; it needs the matched part rebuilt over the copy.
- **A matched name a loop writes into the cell that replaces its parameter.** `| Jobs(h :: t) ->
  loop(i + 1)(n)(Name(h))`: the reference taken for the new cell is kept on the same kind of list,
  one cell and one text a turn, until the function returns
  (`GRC_NO_PROMOTEDMARKERLEFTTOSUCCESSOR`); measured 41 MB against 29 MB leaked before at 800,000
  turns. The value lives one or two turns only. Releasing it when the parameter that holds it is
  replaced needs the owner of a value to follow the cell it was written into, which is the
  one-turn-owner proposal.
- **A counted part of what a callee answered with, returned beside a stored declining thunk.**
  `match mks(i) with | x :: _ -> x | [] -> st` over a type with a closure constructor and a counted
  one: the counted part is copied into the arena at the return, and the callee's owners go to the
  caller (`GRC_NO_PARTRESULTBEHINDRECEIVEDBAG`). A caller that drops the result is flat, but a loop
  that keeps it as its state or in its accumulator cannot reset its arena and pays for the copy:
  with a 1 KB text at 400,000 turns, 1,093 MB as the state and 1,663 MB with one result in a hundred
  kept, against 655 MB and 1,077 MB leaked before (742 MB and 1,311 MB where no part is ever
  copied). Returning the part as a counted result the caller owns would avoid the copy. A plain
  retain across the release of the owners leaked the cell and its text, since the caller is not told
  that it owns the result; the part has to go through the hand-over of a whole owned result
  (`TryHandOverOwnedResultWhole`), which today only hands over a value an owned slot holds. No
  program reaches the rule's branch for a counted cell of a constructor with a function field (such
  a cell is in the arena wherever the owners are handed over), so its retain is untested.
- **A text in a pair that a loop's consed closures capture.** `let v = (h, t) in cl(i + 1)(n)(last)(
  (given (x) -> size(v) + x) :: acc)` beside a stored declining thunk: the reference the pair takes
  to the text is kept on a list, one cell a turn, until the function returns or hands the list on
  with its closures (`GRC_NO_CAPTUREDTUPLETEXTKEPT`). An arena copy of the text was tried and
  dropped: one copy a turn, 463 MB against 49 MB at 400,000 turns with a 1 KB text. Where every turn
  reads the same text, one reference for the whole loop run would do; that needs the loop to know
  that the matched value does not change between turns.
- **Coroutine frame size.** `HasBackwardJump` in the state-machine transform ignores `SwitchTag`
  targets and answers true for ordinary match code, so loop-aware liveness (save every local at every
  suspend) applies more often than it needs to. Frame size only.
- **Code sections beside `.text`.** The ELF image linker maps one `.text` section as code and refuses an
  object with code in another, such as `.text.unlikely`, where LLVM puts a function marked `cold`.
  Mapping every `.text.*` section means merging them before symbols and relocations are resolved,
  which are looked up by the one section's index. It would let rare paths be marked `cold`.
- **A closure parameter of a declined type, counted in a loop.** A function type is declined when one
  closure of it has no complete counted copy (`thunk f x = given (_) -> f(x)` stored in data). A loop's
  parameter of such a type stays in the arena, and so does every closure literal handed on to it: 40
  bytes a round that the back edge cannot give back, because the parameter of the next round lies among
  them. The rules that put it there (`GRC_NO_UNADMITTEDCLOSUREPOSITIONARENA`,
  `GRC_NO_DECLINEDSUCCESSORSLOT`, `GRC_NO_EXITKEPTCLOSUREPOSITION`) each closed a crash: a counted holder
  over a closure whose captures nobody owns. The coroutine of an async loop keeps every closure
  parameter in the arena whatever its type, and can lose the counted closure a round made: a loop
  handing on a closure of its own leaves 43 cells in one test program. The remedy decides by the value
  when the program runs, not by the type: the slot beside the parameter that holds a reference today
  takes a counted copy of the literal where every capture of it can be owned (bit 58 of a captured
  closure, tested at run time), and the back edge resets the arena when no parameter of the round is
  an arena value made in the loop. The first form is a loop whose other parameters are scalars or
  handed on as they are, outside a coroutine and a handler. The reset is the dangerous half: one slot
  that still points into the round's arena is a crash. A coroutine needs the slot in its frame and a
  case for closures in the frame's dropper. A closure built over the one before it grows either way,
  since that chain is the value.
- **Plain data that shares a part is copied once per path.** The counted copy of a value of a type
  without a closure copies a part as often as it is reached. In `let next = Pair(t, t)`, repeated 20
  times, the value has 21 cells and its copy a million: ten such values peak at 115 MB returned from a
  function, 328 MB as a loop's state and 1.07 GB in a list or captured by a closure; at 15 levels at 8,
  16 and 41 MB. A closure's copy keeps a table of the environments it has copied
  (`GRC_NO_SHAREDCLOSURECOPIES`), and the table already reaches the copying helpers of named types.
  Left to do: a lookup and an entry in each helper that copies a deep field, with the kind of the cell
  beside the entry so that it can be released; a start of the table in the outermost copy of a type
  with two or more deep fields; and the same for the copies written inline, which call no helper. An
  entry for every cell would more than double the cost of data that shares nothing (about 100
  instructions beside 50 to 80 for the cell). `Lowering.SharedNormalizer.cs` enters a cell only when
  eight were copied beneath it since the last entry, which bounds what is copied again; that rule with
  one table for each outermost copy is the smaller change.
- **Functions that read nothing are copied with the closures over them.** The counted copy of a
  closure copies the closure of a top-level function it captured, though that closure is a constant.
  Storing the pointer instead was built and dropped: beside the table of the entry above it saves no
  memory (8.2 MB either way) and half a millisecond for 1,000 closures 20 levels deep, and it admits
  more closure types to counted data, `Int -> Int` as a whole among them, on which path a list of pairs
  of closures leaked 8 cells a round. Before it is tried again, that leak has to be found, and it has
  to be shown that no worker, task frame, reuse or destructor writes into the constant, on every target.
- **The table of a closure copy.** Copying each environment once costs a closure with two captured
  closures 29 % more instructions a copy, since the table holds a reference to every copy in it. The
  references are needed only when a copier can release a closure while the copy runs. A cheaper form
  leaves them out where the compiler proves that none can: no copying helper contains a release of a
  closure, of a type that can hold one, or a call of a dropper that reaches one. A release of a plain
  cell counts too when that cell can hold the copy.
- **Loops that keep owners to their return grow more steeply.** Where a value was lost each round, a
  list beside the loop now holds it until the function returns, one cell more a round. Memory is
  linear in the rounds as before, with a larger factor: at 400,000 rounds, 209 MB against 123 MB for a
  loop replacing a cell that holds a wrapped closure and a list of texts, and 381 MB against 205 MB
  with closures in the list. The remedy is the bound on the rounds that may still reach a value
  (`GRC_NO_NEXTROUNDREACH`) for the loops it declines today, or a value counted in its parameter.
- **Code size of functions defined inside functions.** A program made of functions nested in functions
  compiles to about 2.5 times the instructions it had before these functions followed the ownership
  rules, and to about three times the bytes. The added code is releases, hand-overs and copies on the
  paths a caller may ask for. The remedy is fewer rules with one form of the answer (the first entry of
  this section), so that a function whose callers are all known contains only what they ask for.
- **A loop of `Ashes.Collection.Map` inserts builds fresh nodes.** The counted reuse specialization
  moves a matched node's children into the arm, so it takes only a rewriter that uses each child
  exactly once on every path (`CountedReuseArmUsesChildrenLinearly`). `Map.setStr` and `Map.setInt`
  do not have that shape: the key is compared and kept, and the old value is dropped in the arm that
  replaces it. A loop threading a map therefore takes the ordinary insert, which rebuilds the path
  and releases the old one. What it costs: one million inserts over 5,000 keys take 0.61 s
  (`setStr`) and 0.58 s (`setInt`), against 0.08 s and 0.06 s for the in-place rewrite in the
  persistent region, which leaked the replaced values (about four cells per insert when the values
  are maps). Lifting the check alone is unsound: both loops then read a freed cell. The design judged
  workable: count a comparison of the key as a read and not as a use, release a child on the paths
  that drop it, and carry the same accounting through the inlined `makeNode` and `balance`.

---

## Runtime and Language Follow-Ups

- **Timers run late on a busy server.** A waiting reactor takes only the whole milliseconds it waited
  off its sleeping tasks, not the time other tasks ran: `Ashes.Task.sleep(500)` took 800 ms beside 50
  busy connections. The remedy is a deadline in the task in place of the time that is left.
- **A full file table ends a server.** When the process or the system has no descriptor left (`EMFILE`,
  `ENFILE`), `accept` answers an error, the accept loop ends, and with it the server and its open
  connections. Waiting for a free number needs a timer beside the listener: the listener stays
  readable, so waiting for it alone would spin.
- **Started processes inherit sockets.** Sockets are made without close-on-exec on Linux, and Windows
  starts a process with every inheritable handle. A program started by `Ashes.IO.Process` holds the
  connections open at that moment, and their peers see no end while it runs. The remedy is
  `SOCK_CLOEXEC` where a socket is made or accepted, and on Windows a list of the handles to inherit;
  the listener of `serve`, which its workers inherit by design, stays out of it.
- **Reading lines from two files by turns.** `Ashes.IO.File.readLine` has one buffer for all handles.
  Reading from a second file drops what was read ahead of the first, so lines are lost without an
  error. The remedy is a buffer for each open file, or an `Error` in place of the silent loss.
- **An implementation for a type with a function that takes `Unit`.** `implement Adv(Unit -> Str)` is
  accepted, but no use finds it: the function at the call has an effect row (`Unit -> Str needs {..}`)
  that the declared type does not have. The use is refused with `ASH036`, or with `ASH010` for a row
  still open. The remedy is a rule for the row when an instance is looked up, stated in the language
  reference first.
- **Two functions with trait requirements in one value.** A record or constructor that stores two
  functions which each need a trait (`Pair(first = given (y) -> y + y, second = given (z) -> z + z)`) is
  refused with `ASH010`; a tuple or list of them is accepted. The requirements of the fields are to be
  supplied one by one, as those of a tuple's elements are.
