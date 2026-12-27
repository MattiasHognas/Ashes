# Self-Hosting: Building the Ashes Compiler in Ashes

This is the one document for replacing the C# compiler (stage 0) with the self-hosted compiler
(stage 1): what is being done now, where things stand, and what comes after. Git history holds
everything earlier.

## Goal

Done means:

- stage 1 builds stage 2, stage 2 builds stage 3, and stage 2 and stage 3 are byte-identical;
- stage 1's behaviour matches stage 0's, diagnostics and execution included;
- typed lowering is the only lowering (step 8's remaining entries and step 9 below);
- code generation and linking run in parallel;
- no leaks remain, in either compiler;
- the self-hosted compiler compiles faster than the C# compiler.

A successful stage-1 build or a focused test is never a substitute for these gates.

## Tasks

This is the only task list: the order of work first, then the tasks it refers to. Each task ends
with a pull request that is merged before the next starts.

### Order of work

Decided 2026-12-27. This section orders the tasks in the two tables below and adds the work that
has to happen around them; the tables keep each task's "done when". Where the two disagree on
order, this section wins.

The governing decisions:

- Stage 0 is finished first and frozen. The frozen compiler is the reference for every stage-1
  question: same program, compare output, exit code, live cells and, where it helps, the final IR.
  Frozen means it passes the gate in phase B; it can be changed and frozen again at any time.
- The stage-0 ownership rules are reduced before any of them is ported. Every rule has to be
  ported, so a smaller and clearer set is ported once instead of a large one being ported and then
  merged in two compilers.
- In stage 1, crashes and wrong output come before leaks, and the raw lowering is deleted (tasks 5
  and 6) before the rules are ported, so they are ported onto one lowering.
- A stage-0 fix made while the rules are being reduced is not ported one by one; its row under
  [Stage-0 rules awaiting a stage-1 port](#stage-0-rules-awaiting-a-stage-1-port) records what the
  port needs, and the port follows the reduced set.

#### A. Finish stage-0 batch 15 (PR #1178)

1. The batch head must build stage 1; a stage-0 change that the test suites pass can still fail on
   the compiler's own source, so this is checked before the merge and belongs in the gate below.
2. On the final head: build, format, the C# and language-server suites, the fuzzing tests, the
   end-to-end suite plain and under `ASHES_RC_POISON=1` and `ASHES_ARENA_POISON=1`, the formatting
   of every `.ash` test and example, the published self-contained CLI.
3. Live cells at exit for every test and example, and for the generated programs
   (500 programs of six cases, in all four modes): zero everywhere.
4. The self-hosted semantics and backend suites.
5. Stage 1 built by stage 0, with time and peak memory; the frontend package, the leak replica and
   the self-compile at zero live cells; stage 3 byte-identical to stage 2.
6. The same build measured with main's compiler. No regression in time or memory is accepted
   without being stated in the pull request.

#### B. Freeze stage 0

7. One gate script that takes a compiler path and runs steps 2 to 5, so the same gate applies to
   a compiler built by any stage. The stage-1 build and the self-hosted suites are part of it:
   end-to-end and poison runs have been green while the self-hosted suites were broken.
8. Record the frozen commit, the hash of the binary and the numbers it was accepted on in
   [Where the compiler stands](#where-the-compiler-stands), and bring that table up to date.

#### C. Stage-0 leftovers, before the rules are reduced

Each is measured on the frozen compiler first; what still reproduces is fixed or recorded here as
an accepted exception with its reason.

9. The two leaks left open in batch 15 by decision: a loop that awaits while it carries functions
   along, and 40 bytes a round in loops over functions of a type that cannot be copied (counted
   closure parameters).
10. Regular expressions used by several `Ashes.Task.Parallel` workers at once
    ([Known open defects](#known-open-defects)).
11. Values not released when `exit` is called from inside a function (full unwinding; touches
    every function's generated code), values of a self-growing (non-regular) type, and a declared
    destructor that can run twice behind a function that gives its value away only sometimes.
    None of the three is an exception to the zero rule, and no test in the gate covers them yet.
12. Older findings never closed: a lifted function reading a local slot beyond its own frame (the
    IR verifier reports it, the compiler does not); the stage-0 lifetime defect behind the
    self-hosted memo-key workaround, never reproduced; the `requires` diagnostic that can point at
    the wrong declaration and is printed twice.
13. Task 13 (the layout of an unconstrained element type) needs its language decision here: it
    leaks in both compilers.

#### D. Reduce the stage-0 rules

14. A trace of which rules fire for which program, taken once over the tests, the generated
    programs and the saved reproducers. Switching each of about two thousand rules off against
    every program is not feasible; the trace says where each one matters.
15. Rules that fire nowhere are removed, in groups, with the gate after each group.
16. Rules that fire are switched off only on the programs where they fire. A rule that changes no
    test is not thereby unneeded (several leaks were visible only in generated programs), so the
    generated programs and the reproducers count as much as the tests.
17. The remaining rules are grouped by the question they answer and merged group by group, with
    the gate after each. Groups that exist only because a type was still open at the point of
    decision are noted: settling the type first may remove more than merging does.
18. The repeated lowering: stage 0 lowers every function body four times (the closure gate lowers
    the program twice, each with a discovery and an emitting pass), which is most of the time it
    takes to build stage 1. Reducing it shortens every later bisect and stage build.
19. A target count is set after step 16. When it is reached, stage 0 is frozen again and the
    tables under [Stage-0 rules awaiting a stage-1 port](#stage-0-rules-awaiting-a-stage-1-port)
    are rewritten from the reduced set.

#### E. Stage 1: correct first

20. Build stage 1 with the frozen stage 0. Find out which of `ASHES_RC_LEAKCHECK`,
    `ASHES_RC_POISON` and `ASHES_ARENA_POISON` it honours, and add what is missing: leak work
    without the poison modes is slow.
21. Widen the behaviour check (`selfhost/tests/behaviour`) from its 1,309 programs to every test
    plus the generated programs, and take the baseline: same, refused, crash, wrong output, more
    live cells; grouped by cause.
22. Fix refusals, then crashes, then wrong output, largest group first. The value rebuilt in place
    ([Known open defects](#known-open-defects)) and `sort` through trait dispatch are known
    members.
23. Stages 2 and 3 stay byte-identical after each group.

#### F. Stage 1: one lowering

24. Task 5: the remaining step 8 entries.
25. Task 6: step 9, deleting the raw lowering and the fixtures that pin it.

#### G. Stage 1: leaks

26. Task 4: port the reduced rule set by family, each checked against the tests that needed it in
    stage 0.
27. The self-compile's exit census by cause, largest first. The measure is live cells at exit
    minus the entry's own top-level cells; the census's "unreachable" figure has undercounted by
    three orders of magnitude before, because its conservative roots reach almost everything.
28. Close on the gate of phase B, applied to a compiler built by stage 1.

#### H. Replacing stage 0

29. Task 7 (remaining differences, static images), task 8 (CLI parity), task 9 (other targets),
    task 10 (debug information), task 11 (tools in Ashes).
30. Task 12 (performance and memory). The map-then-fold fusion, never ported, belongs here.
31. CI for the self-hosted compiler: no job in `ci/` or `.github/` builds or bootstraps it today.
32. Task 14: the self-hosted compiler becomes the default toolchain.

Not part of this plan: benchmark and optimizer work unrelated to the bootstrap, and the registry
and server follow-ups in [FUTURE_FEATURES.md](FUTURE_FEATURES.md).

### Current

| # | Task | Done when | State |
| --- | --- | --- | --- |
| 1 | Finish round 8 on `selfhost/round11`, fix what breaks, merge PR #1161 | PR #1161 is merged | Done: merged as `3432916f` |
| 2 | Bring every leak fix written so far onto main (no new leak fixes), measure the build with them, fix only what breaks | The fixes are on main and a round with them passes every check in "How a round is run" | Done: merged from `selfhost/round12` after round 12. Left out: the pass-through loop-parameter placement (it leaked 18,000 cells on one test). Merged but not yet effective in stage 1: the matched-tail rule and the self-call hand-over |
| 3 | Give `Ashes.Task.Parallel` workers their own libc thread-local storage; replace step 8's rules that pay for themselves | A worker that calls into libc no longer corrupts the heap; no function body is lowered twice | Parallel runtime done. Step 8 entries 1–3, 5–9 and the copy-out port (8c) done. Double lowering: 2,422 body re-lowerings down to 291 (entry 4). Done; what is left of it is in task 5 |
| 4 | Leaks, stage 1: port the stage-0 leak rules of batches 11 to 14 to the self-hosted compiler ([Stage-0 rules awaiting a stage-1 port](#stage-0-rules-awaiting-a-stage-1-port)), measured by the exit census of a stage-1-built compiler compiling the compiler; then what that census still shows by type and allocation site, then the test rows | The behaviour check reports no program differing in live cells, plain and under `ASHES_RC_POISON=1`, and a compiler built by either stage leaves no live cell after compiling the compiler | In progress. The stage-0 half is reached at stage-0 batch 14: the compiler built by stage 0 compiles the frontend package, the leak replica and itself with 0 live cells at exit (49 thousand after batch 13). Stage 1 is where it was: the compiler built by stage 1 left 85.1 million, not re-measured since. Every stage-0 leak fix was made from an exit census of the compiler stage 0 builds (`ASHES_RC_SITES`, reachability and holder tables) and verified there; the port follows the same census on the stage-1 side. Rounds 17 to 20 merged the first batches |

### Next

| # | Task | Done when | State |
| --- | --- | --- | --- |
| 5 | The step 8 rules skipped for now (table below): entry 10's remaining re-lowerings, results closed only by a generic body's single use (8b), copy-out results inside coroutine bodies and other heap shapes (8c remainder), general reference-counted self results in loop bodies | Every row of the step 8 table is Done or records why it stays | Not started. Also here: entry 11 (held: the caller's argument release must follow the adoption flag first) and the 238 entry 4 sites still lowered twice |
| 6 | Step 9: delete the raw lowering and retire the 258 lowered-IR parity fixtures | `CoreLowering.Raw` and everything only it reaches are gone, with the fixtures and their harnesses | Not started; needs task 5 |
| 7 | Close the remaining stage-1/stage-0 differences: the diagnostics whose text or position differs, and the 32 of 95 whole-program IR parity fixtures if step 9 has not retired them | The behaviour check, plain and under `ASHES_RC_POISON=1`, reports every program as same, and no compile-error test prints a different diagnostic | Not started. Includes: programs built by the self-hosted compiler link `libc.so.6` once they allocate (a never-taken `malloc`/`free` fallback and the memory helpers), where the C# compiler emits them static; low priority, the fix is sized on `fix/r16-static-images` |
| 8 | CLI parity: port the commands `test`, `repl`, `login`, `publish`, `yank`, `search` and `info`, the options `--target`, `--target-cpu`, `-O0`–`-O3`, `--expr`, `--emit-ir`, `--parallel-workers` and `--parallel-stack-size`, and `restore` beyond path dependencies (`Dispatch.ash` and `Compile.ash` in `selfhost/packages/cli` against [the CLI reference](../reference/cli.md)) | Every command and flag in the CLI reference works from the self-hosted binary, or the reference says it is not provided | Not started |
| 9 | Port linux-arm64, win-x64 and win-arm64 code generation and linking (`Compile.ash` hard-codes `x86_64-unknown-linux-gnu`; the linker writes ELF only) | Binaries built by the self-hosted compiler pass the cross-target validation the C# compiler passes: qemu for linux-arm64, wine for win-x64, structural checks for win-arm64 | Not started |
| 10 | Debug information: emit DWARF and accept `--debug`/`-g` (the self-hosted backend has no debug-info builder) | The [debugging guide](../guide/debugging.md)'s workflow works on a self-hosted build | Not started |
| 11 | Replace every .NET tool with one built in Ashes on the self-hosted compiler: the test runner (`src/Ashes.TestRunner`), the language server (`src/Ashes.Lsp`), the debug adapter (`src/Ashes.Dap`), the fuzzers (`src/Ashes.Fuzzing`), the registry server (`src/Ashes.Registry`) and the API docs generator (`tools/docs-api-gen`); port or replace their C# test suites as each moves | Each tool runs from Ashes sources with its tests, the VS Code extension and the docs build use the Ashes-built ones, and nothing in the default build needs .NET | Formatter done (`selfhost/packages/formatter`, wired to `fmt`); the rest not started |
| 12 | Performance and memory: the self-hosted compiler must compile faster than the C# compiler on every target program, and stage 3 must build within stage 2's memory. Known items: heap results with no copy-out keep the caller's arena window open (about 2,500 call sites in the compiler, 370 in loop bodies; a copy rule beyond stage 0), and the borrowed-result copy (a `Str` or `Bytes` returned out of a function from borrowed data is copied in both compilers, where only the trivial field accessor retains it) | The self-hosted compiler builds itself in under 25 s and under 2 GiB (what `dotnet build` of the C# compiler takes: about 25 s, 1.9 GiB), is faster than the C# compiler on ordinary programs, and stage 3 builds within stage 2's memory; the gate is recorded in this document | Not started. Today the self-hosted compiler builds itself in 561 s at 18 GiB (about 60 to 80 s of that is LLVM on six processes); stage 0 takes 38 min at 24.5 GiB for the same source (stage-0 batch 14). Likely needs a per-module cache and an unoptimized development mode besides faster phases |
| 13 | Decide what layout an unconstrained element type gets (a loop parameter whose element type stays a free type variable is never released, in both compilers) | The language reference states the rule and both compilers implement it | Not started |
| 14 | Make the self-hosted compiler the default toolchain; keep the C# compiler, its tools and its tests in the repository as an archive | Tasks 4, 11 and 12 are done (no leaks, every tool built in Ashes, and faster than the C# compiler); releases for all four targets are built by the self-hosted compiler from a pinned, reproducible stage-0 input; CI builds, bootstraps and checks it (no job in `ci/` or `.github/` mentions `selfhost` today); the C# compiler, tools and tests are moved to an archive location and no longer part of the default build | Not started; far off |

## Where the compiler stands

Measured at round 20: main with the first leak batches. Rows marked batch 14 were measured at the
stage-0 batch 14 head with the repository's LLVM 23.1.7; every other figure is the round 20 one.

| Measure | Value |
| --- | --- |
| Stage 1 built by stage 0 | 38 min, 24.5 GiB peak (batch 14; 33 min, 23 GiB at round 20) |
| Stage-1 behaviour against stage 0 (1,309 programs) | 1,199 same, 110 differ only in live cells at exit, 0 other |
| The same under `ASHES_RC_POISON=1` | 1,199 same, 110 live cells only, 0 wrong output or crash |
| Stage 2 built by stage 1, defaults (16 partitions, 6 processes) | 505 s, 16.8 GiB |
| Stage 2 as a single module (`ASHES_LLVM_JOBS=1`) | 875 s, 14.7 GiB |
| Stage 3 built by stage 2 | 520 s, byte-identical to stage 2 |
| The compiler built by stage 0 compiling itself | 14 min (batch 14); 13 min, 7.4 GiB after stage-0 batch 13, the memory not re-measured since (about 40 min and 39 GiB before batch 13) |
| Stage 3 memory, resident plus swap | 21.2 GiB (40.4 GiB before step 8 stopped arena requests and copy-outs from pinning the caller's arena window) |
| Live cells when the compiler finishes compiling the compiler (exit census, `selfhost/tests/behaviour/census`) | built by stage 0: 0, the census reporting "0 cells live at exit, 0 leaked" (batch 14; 49 thousand after batch 13, 33.7 million before it). Built by stage 1: 85.1 million (124.3 million before the leak work), not re-measured since: the stage-0 rules are not ported |
| The same for the compiler built by stage 0 on the frontend package and on the leak replica | 0 live cells at exit each (batch 14). A compiler built by stage 2 leaves 3.27 million on the frontend package, with identical output bytes |
| The same on the frontend test project: stage-1-built against stage-0-built | 20.6 million cells, 2.28 GB against 5.5 million, 1.21 GB (round 20, not re-measured since) |
| Semantics suite | 98 of 99 groups (whole-program IR parity 32 of 95 differing) |
| Backend suite | 497 of 499 (one live-cell count case, twice) |
| C# tests | 3,108 passed, 2 skipped, 0 failed; language-server tests 88 of 88 |
| End-to-end suite (`ashes test tests`, stage 0) | 2,411 passed, 0 failed; 2,413 passed under `ASHES_ARENA_POISON=1` (batch 14) |

- Typed lowering is the only lowering the shipped compiler reaches, with no switch and no fallback.
  The raw lowering survives as a test-only path in `CoreLowering.Raw` until step 9.
- Partitioned multi-process code generation is the default above 2,048 lifted functions.
  `ASHES_LLVM_JOBS=1` selects one module; `ASHES_LLVM_PROCESSES=1` builds partitions in process.
- Both compilers refuse to run with an LLVM other than the pinned one beside their executable.
  Stage binaries are staged with `scripts/selfhost-dev/llvm-runtime.sh`; the rules are in
  [How a round is run](#how-a-round-is-run).

## Known open defects

Wrong output. The six cases the behaviour check found under `ASHES_RC_POISON=1` are fixed as of round 20; what remains:

| Defect | Stage | Fix |
| --- | --- | --- |
| Regular expressions used by several `Ashes.Task.Parallel` workers at once crash or answer wrongly: the PCRE2 payload's `malloc` is a bump allocator over one region whose cursor is a plain global every thread shares | runtime, both | Not written; reproduction: `Ashes.Text.Regex.compile` and `isMatch` in a loop inside `Ashes.Task.Parallel.map` over eight elements |

Leaks, as known:

- Test corpus: 27 programs leave more live cells under stage 1 than under stage 0, all small; the
  constrained-loop family (97,000 cells) is fixed. About a hundred programs leave more than one
  live cell under stage 0 itself.
- The leak fixes so far cleared the test corpus but not the compiler's own footprint: stage 3's peak
  moved from 42.2 to 40.3 GiB. Step 5 starts from a breakdown of the 368.0 million cells by type
  and allocation site.
- As of stage-0 batch 14 the compiler built by stage 0 leaves no live cell compiling itself. The
  compiler built by stage 1 does (85.1 million, not re-measured since) until the rules in
  [Stage-0 rules awaiting a stage-1 port](#stage-0-rules-awaiting-a-stage-1-port) are ported.

## Type inference before lowering

The inference (`ProgramInference.ash`, `TypeInference.ash`) is stage 1's type checker. It runs on
the stitched program before lowering, rejects with stage 0's codes and messages, and fills a node
table: `NodeIdentity.ash` numbers every expression node, and `ProgramInferenceResult.nodeTypes`
records a type per expression, the trait and operand type per operator, the instantiation and
dictionaries per call, and the scheme per binding. Lowering reads its types from that table. The
measurement driver `selfhost/tests/typed-lowering-measurement` (`sweep.sh` for the corpus; see its
README) counts replays, goals, deferred operators and re-lowerings, and per entry below a shadow
count of the sites where the current decision and the final-type decision agree, differ, or have no
record.

### Step 8: rules over the final type

Each entry replaces a lowering decision keyed on whether a type is still open at a site by a rule
over the recorded final type. Counts are shadow sites (driver `--shadow-details`, see its README),
compiler unless marked; each change gets a lowered-IR diff, the behaviour check with
`ASHES_RC_LEAKCHECK=1` and a regression test.

| Entry | Decision | Replacement | State |
| --- | --- | --- | --- |
| 1 | `emitDeferredCoreAdd`, `emitDeferredCoreEquality` | an open operand is refused, never the integer form | Done |
| 2 | `unprovenTraitGoalKey`, `openDictionaryGoalKey`, `pinProvenTraitGoal`, `pinProvenEqualityGoal` | an open goal is refused at its site | Done |
| 3 | `activeEvidenceCoversOperator`, `traitPlanLacksActiveEvidence` | dispatch from the recorded operator instance | Done |
| 5 | `lowerInternalDeepCopy` | the copy at the recorded type | Done |
| 8 | `requestsArenaResult`, `containsUnresolvedLayout` | the call result pinned to its recorded type (closed by the body's instantiation) before the request; an unknown closure keeps its request except for a general reference-counted result (stage 0's `RequestsArenaResultFromUnknownCallee`) | Done (#1163; stage 3 40.4 to 32.4 GiB) |
| 9 | `calleeResultUnsettled` | none: every differing site (22; corpus 237) is a self call, already callee-first | Closed |
| 6 | `selfResultDeferred` | a deferred self call's scalar or general reference-counted result pinned; inside a loop body the general one keeps its deferral (21 sites; corpus 3) | Done (#1164) |
| 7 | `siblingResultOpen` and the pinned and proven sibling results | a group member's scalar or general reference-counted result settled from the table (1,471 sibling and 659 group-member self sites); re-lowerings 2,635 to 2,418 | Done (#1164) |
| 8c | a group-member call's copy-out result left in its window (47 sites, 31 in loop bodies) | the call reads the callee's returns bit on the type its consumer names, as stage 0's pruned arrow does, and copies the result out on the arena branch (`LowerCallConditionalCopyOutResult`); an unconditional copy (`LowerCallCopyOutResult`) where no bit is read. Compiler sites left open 47 to 0 | Done (#1165) |
| 8c-async | the same in a coroutine body (corpus 42 sites, the `async_*` programs) | needs the copy's release across an await first | Later |
| 8c-other | self and sibling copy-out and other-shape results keeping their request (copy-out 148 + 229, other 23 + 45; unknown closures 7 + 4) | stage 0's post-call copy-out per kind | Later |
| 8d | about 2,500 heap results with no copy-out whose window stays open, as in stage 0 (`LowerUncoveredCallResultCopyOut`; about 370 in loop bodies) | a copy-plan rule beyond stage 0 | Not planned |
| 8b | results closed only by the variables a generic body's single use settles (128; corpus 560) | the same pin, beyond stage 0 | Deferred |
| 11 | `normalizesAlwaysReturnedParameter` and the parameter-to-result arena boundary | decided on the parameter type the lambda's node records, `\|?>`/`\|!>` mappers excluded (9 compiler sites; corpus 5 programs). Round 16 showed one release too many where the caller takes the normalized result owned (former_keywords_as_identifiers, poly_id_multi_type: stage 1 fewer, poison reads a freed cell) | Held |
| 4 | `bodyEncounteredRequirementClosedScope` | a mapped-operator body takes at entry, all or nothing, the scope types the table closes by instantiation there (its parameter, captured earlier curried parameters, and its recursive binding by the recorded arrow), outside generic bodies lowered at an instance; a recursive member reads the table at its own lambda node. Compiler rule-4 re-lowerings 2,327 to ~195 (left: module-private member self results, let-bound locals, settled-only generic locals); corpus 8,988 to 281, IR changed in 2 programs, both toward stage 0 | In review |
| 10 | `lowerFunctionBodyResolvingCalls`, `anyCallResultResolved` | none once 4 and 6 to 9 hold (95 re-lowerings left) | After 4 |

Order: 8c, 11, 4, 10, then 8c-async and 8c-other; 8b and 8d go beyond stage 0 and wait.

### Step 9: delete the raw lowering

- Delete `CoreLowering.Raw` entirely, the raw parts of `CoreLowering.Measurement` and
  `CoreLowering.RecordedTypes`, the replay and no-table branch of `CoreLowering.Program`, and,
  once step 8 is done, discovery, pending goals, deferred operators, the per-binding plan and body
  re-lowering.
- Blockers: the 258 lowered-IR parity fixtures (`selfhost/parity/semantics/lowered-ir`, driven by
  `LoweredIrFixtures`, `ir-program-parity`, `semantics-diagnostic-parity` and the backend raw
  fixtures), retired rather than regenerated; and the selfhost semantics tests that import
  `CoreLowering.Raw` (about thirty files), deleted or moved to the numbered entry points.

## Stage-0 rules awaiting a stage-1 port

The stage-0 rules of batch 14 (`b028cd28..fa4a79f9`), none of which stage 1 has. Each rule has a
compile-time off-switch, `GRC_NO_<NAME>`, read from the environment of the C# compiler; searching
`src/Ashes.Semantics` for the switch finds the rule, and the file named in the third column is
where it lives. The third column gives what the rule's author recorded for the port; "no note"
means nothing was recorded and the port is derived from the stage-0 rule, its source comment and
its tests under `tests/`.

### Loops and successors

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_WALKEDPARAMETERSUCCESSOR`, `GRC_NO_WALKEDMATCHLET`, `GRC_NO_WALKEDPREDECESSOR` | A loop call result's predecessor is released at the back edge when every self call hands the parameter on as itself or as a name bound out of it, a let matched out of it included | `predecessorDropsOf` (`CoreLowering.TailCalls.ash`): its refreshed check needs the same scoped walked-parameter test over every self call of the loop body (`Lowering.WalkedParameterSuccessor.cs`). The note covers the first switch; none for the matched-let and predecessor extensions |
| `GRC_NO_ENTRYVALUESUCCESSOR`, `GRC_NO_LOOPOWNEDSUCCESSORCALLS`, `GRC_NO_SUCCESSORPARTTYPES`, `GRC_NO_SUCCESSORSTRINGPARTS` | A tuple-state loop releases the value an earlier iteration's call returned when the successors are entry values or names whose part types cannot hold it, a walked list of strings included | No note: derive from the stage-0 rule (`Lowering.EntryValueSuccessor.cs`, `Lowering.LoopOwnedSuccessorCalls.cs`, `Lowering.SuccessorPartTypes.cs`) |
| `GRC_NO_DICTIONARYOWNEDSLOTCALL` | A trait dictionary call's owned loop result is noted as the loop's owned call, so the rules above see it | No note: derive from the stage-0 rule (`Lowering.DictionaryOwnedSlotCall.cs`) |
| `GRC_NO_OWNEDRESULTDERIVEDPARTS` | A loop's earlier owned match result is released when the successor is derived from its arm | No note: derive from the stage-0 rule (`Lowering.OwnedResultDerivedParts.cs`) |
| `GRC_NO_RETAINEDOWNERBESIDEFRESHJOIN` | A loop's join of a retained parameter part beside a fresh call result (`match known with Some(found) -> found \| None -> call(..)`) is owned, so its let owner releases the call result | No note: derive from the stage-0 rule (`Lowering.RetainedOwnerBesideFreshJoin.cs`) |
| `GRC_NO_TMCGENERICVARIANTLOOP` | A tail-modulo-cons loop places its changing generic variant parameter on the counted heap when the result reach proof excludes the parameter | No note: derive from the stage-0 rule (`Lowering.TmcGenericVariantLoop.cs`) |
| `GRC_NO_GENERICVARIANTDIRECTREUSE`, `GRC_NO_NULLARYREUSEACCUMULATOR` | A generic variant accumulator the loop can own takes counted placement instead of direct in-place reuse, and an accumulator with no fielded dead arm is not a direct reuse at all | No note: derive from the stage-0 rule (`Lowering.FieldedReuseArm.cs`) |
| `GRC_NO_COPIEDVARIANTACCUMULATOR` | A variant threaded through a loop is kept off the counted heap only by a sibling the body's parameter flow says receives it | No note: derive from the stage-0 rule (`Lowering.TcoPromotionCostSignal.cs`) |
| `GRC_NO_SUCCESSORLETOWNS`, `GRC_NO_SUCCESSORLETEXITKEEP`, `GRC_NO_SUCCESSORLETCELLRELEASE` | A let bound for the loop's own tail call keeps the ownership demand of its body, its cell releases its children on every way out of the let, and a loop result's copy leaves the cell's retains in place | No note: derive from the stage-0 rule (`Lowering.SuccessorLetOwnership.cs`, `Lowering.SuccessorLetCellRelease.cs`) |
| `GRC_NO_SHAREDSUCCESSORCELL` | A cell handed to a back edge as two successors is released once | No note: derive from the stage-0 rule (`Lowering.SharedSuccessorCell.cs`) |
| `GRC_NO_ARENATUPLECHILDELEMENTS` | The back edge releases the elements of an arena tuple held by a named successor's cell | No note: derive from the stage-0 rule (`Lowering.ArenaTupleChildRelease.cs`) |
| `GRC_NO_CHAINHEADHELDRETAINS`, `GRC_NO_LETBOUNDCONSHEADRETAINS`, `GRC_NO_CONSHEADPENDINGRETAIN` | The parameter retain an arena record head took at construction is withdrawn at the back edge that copies it: a head in a cons chain, one bound by a let, and a pending field retain in the head of a cons successor | No note: derive from the stage-0 rule (`Lowering.ChainHeadHeldRetains.cs`, `Lowering.ConstructionRetains.cs`) |
| `GRC_NO_NESTEDCALLCELLRETAIN` | A cell built as a call's argument inside a successor is placed on the counted heap when it holds a retain taken for it | No note: derive from the stage-0 rule (`Lowering.JoinNormalization.cs`) |
| `GRC_NO_DEFERREDOWNERDUPSCOPE` | A deferred back edge reads the pattern-owner duplicates its own function's body recorded | No note: derive from the stage-0 rule (`Lowering.DeferredOwnerDuplicateScope.cs`) |
| `GRC_NO_LOOPRESULTLITERALBINDING` | A loop result literal's retain of an arm-bound string goes to an owned slot | No note: derive from the stage-0 rule (`Lowering.LoopResultLiteralBindingRetain.cs`) |
| `GRC_NO_LOOPRESULTLITERALTUPLE` | A tuple element of a loop's result literal takes arena copies of its pattern parts | No note: derive from the stage-0 rule (`Lowering.LoopResultPatternPart.cs`) |
| `GRC_NO_LETBOUNDLITERALTUPLE` | A string pattern part is copied into the arena tuple of a loop's let-bound list literal | No note: derive from the stage-0 rule (`Lowering.LetBoundLiteralTuple.cs`) |
| `GRC_NO_LOOPRESULTOWNERMARKERSETTLE` | A pattern-owner duplicate that placement leaves an identity copy is kept out of its loop-result owned slot, which would otherwise release a borrowed value | No note: derive from the stage-0 rule (`Lowering.LoopResultOwnerDuplicateMarker.cs`) |
| `GRC_NO_LOOPSELFLISTRESULT` | A loop's non-tail self call reads the returns bit of its list result | No note: derive from the stage-0 rule (`Lowering.KnownClosureResults.cs`) |
| `GRC_NO_TAILTHENJOIN` | An `if` whose then branch is the loop's tail call joins with the else branch's type | No note: derive from the stage-0 rule (`Lowering.cs`) |
| `GRC_NO_RECURSIVEFOLDCOPY` | A tree fold over a record accumulator keeps its type copy at the accumulator's type | No note: derive from the stage-0 rule (`Lowering.RecursiveFoldCopy.cs`) |
| `GRC_NO_LETBOUNDARENACELLARMCOPY` | An arm's arena cell read back through a let slot is copied outright, not through the owned-or-copy join | No note: derive from the stage-0 rule (`Lowering.LetBoundArenaCellArmCopy.cs`) |

### Closures

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_SUCCESSORCLOSUREOWNS`, `GRC_NO_ARENASUCCESSORCLOSURECAPTURE` | A closure handed to the next iteration is counted and takes over the let owners it captures; one that stays in the arena keeps those owners out of the back-edge releases | No note: derive from the stage-0 rule (`Lowering.cs`, `Lowering.ArenaSuccessorClosureCaptures.cs`) |
| `GRC_NO_ARENASUCCESSORLETCOPY` | An arena successor closure stores an arena copy of the counted let lists it captures, so the back edge releases the owners | No note: derive from the stage-0 rule (`Lowering.ArenaSuccessorClosureCaptures.cs`). The copy is per iteration: a let owner sharing structure with a parameter (`let xs = x :: acc`) grows quadratically |
| `GRC_NO_SETTLEDCAPTUREDCELL` | A captured arena cell whose retains wait for the copy keeps its drop at the back edge | No note: derive from the stage-0 rule (`Lowering.ArenaSuccessorClosureCaptures.cs`) |
| `GRC_NO_ARENASUCCESSORCLOSURECOPY` | A counted closure slot copies an arena successor of an admitted type at the back edge | No note: derive from the stage-0 rule (`Lowering.SuccessorClosureCaptures.cs`) |
| `GRC_NO_COVEREDARENACLOSURECAPTURE` | A counted successor takes a complete copy of a let arena closure whose label covers its captures | No note: derive from the stage-0 rule (`Lowering.SuccessorClosureCaptures.cs`) |
| `GRC_NO_DECLINEDSUCCESSORSLOT` | A rebuilt closure parameter whose successor was declined keeps the arena placement | No note: derive from the stage-0 rule (`Lowering.SuccessorClosureCaptures.cs`) |
| `GRC_NO_SUCCESSORCLOSURETAKESCAPTURE` | A closure handed to a fresh-closure parameter takes its arena and closure captures | No note: derive from the stage-0 rule (`Lowering.SuccessorClosureCaptures.cs`) |
| `GRC_NO_SUCCESSORCLOSURERETAINSPARAMETER`, `GRC_NO_CHAINEDCLOSURECOUNTED`, `GRC_NO_EXITKEPTCLOSUREPOSITION` | A counted successor closure holds a reference of its own to each closure parameter it captures, closure chains are counted, and a position whose exit keeps the parameter in something it builds stays in the arena | No note: derive from the stage-0 rule (`Lowering.SuccessorClosureParameterCapture.cs`) |
| `GRC_NO_IDENTITYCLOSURERESET`, `GRC_NO_IDENTITYCLOSUREEXITHANDOVER`, `GRC_NO_IDENTITYCLOSURECYCLE`, `GRC_NO_IDENTITYCLOSUREOFPARAMETER` | Identity closure loop positions own their closures: in loops whose only counted parameters are such positions, at exits that hand a closure parameter on as it is, across parameters that hand their closures to each other, and for a let that is the parameter by parametricity | No note: derive from the stage-0 rule (`Lowering.IdentityClosureLoopParameter.cs`) |
| `GRC_NO_STOREDCLOSURELOOPPARAM` | A loop that stores its closure parameter takes a reference of its own at entry | No note: derive from the stage-0 rule (`Lowering.StoredClosureLoopParameter.cs`) |
| `GRC_NO_BORROWEDCLOSURELOOPRESULT`, `GRC_NO_BORROWEDCLOSUREEXITRETAIN` | A closure the function only borrows, returned as a result the caller takes over, is retained at the exit, a loop returning the caller's closure after no iteration included | No note: derive from the stage-0 rule (`Lowering.BorrowedClosureLoopResult.cs`, `Lowering.BorrowedClosureExitResult.cs`) |
| `GRC_NO_FRESHCLOSUREORPASSTHROUGH` | A closure parameter one self call hands on unchanged is still rebuilt as a fresh closure by the others | No note: derive from the stage-0 rule (`Lowering.MoveAnalysis.cs`) |
| `GRC_NO_UNCAPTUREDEDGECELLRETAIN` | A back edge releases a captured let cell's retains when no capturing closure can have run before it | No note: derive from the stage-0 rule (`Lowering.UncapturedEdgeCellRetains.cs`) |
| `GRC_NO_STOREDLETCELLRETAIN` | A let cell stored in a second let cell is captured with it | No note: derive from the stage-0 rule (`Lowering.StoredLetArenaCells.cs`) |
| `GRC_NO_RETURNEDCLOSURECOPYLABEL`, `GRC_NO_APPLIEDCALLRETURNEDSTAGE`, `GRC_NO_OWNEDSLOTSTAGESKIP` | The stages of a curried call through a function returning its local function's closure are released: the returned label is followed through slot reloads and closure copies and through a result that is a call of the local function, and a stage an owned slot already releases is skipped | No note: derive from the stage-0 rule (`Lowering.ReturnedClosureCopyLabel.cs`) |
| `GRC_NO_ARENACAPTURECOPYOWNS` | A counted closure that stores a counted copy of an arena owner does not borrow it, so the let owners it read are released behind a call returning it | No note: derive from the stage-0 rule (`Lowering.ArenaCaptureCopiedIntoEnvironment.cs`) |
| `GRC_NO_LOCALSTAGERESULTREQUEST` | A call through a local function's slot asks for its fresh closure result | No note: derive from the stage-0 rule (`Lowering.LocalStageResultRequest.cs`) |
| `GRC_NO_LETBOUNDSTAGECLOSURERESULT` | Each closure a let-bound stage builds is owned when the stage is applied | No note: derive from the stage-0 rule (`Lowering.LetBoundStageClosureResult.cs`) |
| `GRC_NO_OVERAPPLIEDSTAGECLOSURERESULT` | The closure a call applied through a returned stage builds is owned, and that stage released | No note: derive from the stage-0 rule (`Lowering.OverAppliedStageClosureResult.cs`) |
| `GRC_NO_STAGERESULTBORROWGUARD` | A stage closure stays in the arena when the closure it builds reads its captured closure | No note: derive from the stage-0 rule (`Lowering.StageResultBorrowGuard.cs`) |
| `GRC_NO_LOCALCALLARENACLOSURECOPY` | A local call's arena closure is copied at the let's end so the owner it reads is released | No note: derive from the stage-0 rule (`Lowering.LocalCallArenaClosureCopy.cs`) |
| `GRC_NO_RETAININGCLOSUREJOIN` | A let owner is released behind a match choosing a retaining local closure | No note: derive from the stage-0 rule (`Lowering.RetainingClosureJoin.cs`) |
| `GRC_NO_RETAININGCLOSURETUPLERESULT` | A let owner is released behind a tuple literal of the counted closures that retained it | No note: derive from the stage-0 rule (`Lowering.RetainingClosureTupleResult.cs`) |
| `GRC_NO_ARENACAPTUREDPARAMCLONE` | A string parameter is released behind a returned tuple whose closure element holds a copy of it | No note: derive from the stage-0 rule (`Lowering.ArenaCapturedParameterClone.cs`) |
| `GRC_NO_NORMALIZEDPARAMARENACAPTURE`, `GRC_NO_DEMOTERELEASEAFTERCOPIES` | An arena closure holds an arena copy of the entry-normalized parameter it captures, and a tuple's demotion releases a fresh element only after every element's copy | No note: derive from the stage-0 rule (`Lowering.NormalizedParameterArenaCapture.cs`) |
| `GRC_NO_SCALARCAPTUREREACH` | A scalar closure capture stops the walk for the owned slots a result reaches | No note: derive from the stage-0 rule (`Lowering.ScalarCaptureReach.cs`) |
| `GRC_NO_CLOSUREHOLDERRESULT` | A cell with a function field made by a forwarder's callee is handed over to the asking caller | No note: derive from the stage-0 rule (`Lowering.ClosureHolderResult.cs`) |
| `GRC_NO_FRESHCLOSUREBESIDENULLARM` | A constrained entry's fresh closure beside its null evidence arm is handed over | No note: derive from the stage-0 rule (`Lowering.FreshClosureBesideNullArm.cs`) |
| `GRC_NO_SEQUENTIALBOTHCLOSURERESULT` | A sequential `both` whose thunk returns a closure owns it as a tuple literal does | No note: derive from the stage-0 rule (`Lowering.SequentialBothClosureResult.cs`) |

### Tuples and results

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_DEMOTEUNKNOWNBESIDEARENA`, `GRC_NO_DEMOTEFLATUNKNOWNCOPY`, `GRC_NO_DEMOTEBOUNDEDUNKNOWNCOPY` | Beside an arena-only sibling, a tuple element of unknown representation is not stored borrowed: the tuple takes a reference when the value is counted at runtime, and copies it into the arena when it is a string, a byte block or a type whose copy is bounded | No note: derive from the stage-0 rule (`Lowering.JoinNormalization.cs`). The reference of the first case is released by nothing; a copy was tried and is quadratic when the value grows with the loop |
| `GRC_NO_EMPTYLISTTUPLEELEMENT` | An empty list literal does not keep a tuple beside reference-counted elements in the arena | No note: derive from the stage-0 rule (`Lowering.JoinNormalization.cs`) |
| `GRC_NO_NORMALIZERSIBLINGVARIANT`, `GRC_NO_SHAREDNORMALIZER` | A tuple beside a recursive variant read from the arena is counted and the variant copied out by the synthesized normalizer; a loop's counted tuples share one copy of an arena variant through a table of cells already copied | No note: derive from the stage-0 rule (`Lowering.JoinNormalization.cs`, `Lowering.SharedNormalizer.cs`) |
| `GRC_NO_DESTRUCTUREDSCRUTINEETUPLE` | A scrutinee tuple every arm takes apart holds an element of unknown representation borrowed | No note: derive from the stage-0 rule (`Lowering.DestructuredScrutineeTuple.cs`) |
| `GRC_NO_ENTRYKEPTTUPLEPARTS`, `GRC_NO_FUNCTIONKEPTTUPLEPARTS` | The tuple parts a callee hands over are kept and released by the caller when its own result cannot hold them: in the entry code when the result is not copied out, and in a function whose result type can hold no part of the tuple | No note: derive from the stage-0 rule (`Lowering.EntryKeptTupleParts.cs`, `Lowering.FunctionKeptTupleParts.cs`) |
| `GRC_NO_BYTESTUPLEOWNRESULT` | A tuple result with a `Bytes` element is owned before the consumed arguments are released | No note: derive from the stage-0 rule (`Lowering.BytesTupleOwnResult.cs`) |
| `GRC_NO_JOINPHANTOMLAYOUT` | A join whose type keeps a variable nothing in scope names is normalized at its phantom layout | No note: derive from the stage-0 rule (`Lowering.JoinPhantomLayout.cs`) |
| `GRC_NO_OWNFIELDFRESHRESULT` | A fresh list an arena result cell wraps is released at the end of the caller's match | No note: derive from the stage-0 rule (`Lowering.OwnFieldFreshResult.cs`) |
| `GRC_NO_ARMCELLHEADTUPLECALLTAIL` | A result cell's tuple-head duplicates stay owned over a call's result too | No note: derive from the stage-0 rule (`Lowering.ArmCellHeadSlot.cs`) |
| `GRC_NO_FRESHTAILHEADTUPLEDUP` | The pattern parts an arena tuple head held are released behind the copy a fresh-tail cell stores | No note: derive from the stage-0 rule (`Lowering.KnownClosureResults.cs`) |
| `GRC_NO_JOINEDCALLARENAREQUEST` | A generic result joining a call's result asks the call for its caller's arena request | No note: derive from the stage-0 rule (`Lowering.JoinedResultRequest.cs`) |
| `GRC_NO_FORWARDEDREQUESTREPLACESOWN` | A call forwarding its caller's result request drops its own arena request | No note: derive from the stage-0 rule (`Lowering.TupleResultParts.cs`) |

### Calls and arguments

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_ARENACOPIEDARGUMENTNOTRETAINED` | An argument passed as an arena copy is not retained or handed over as counted | No note: derive from the stage-0 rule (`Lowering.ArenaCopiedArgumentNotRetained.cs`) |
| `GRC_NO_CALLALIASOWNERSLOT` | An arena alias handed to a call keeps the retain of its borrowed owner in an owned slot, released once nothing the function keeps reaches the alias | No note: derive from the stage-0 rule (`Lowering.cs`) |
| `GRC_NO_FRESHBORROWEDCALLRESULTARG`, `GRC_NO_UNHOLDINGRESULTFRESHBORROWEDARG` | A fresh call result passed straight to a call that only borrows it is released after the call: a shallow result handed to a curried call, and any result when the call's result type can hold none of it | No note: derive from the stage-0 rule (`Lowering.FreshBorrowedCallResultArgument.cs`) |
| `GRC_NO_HANDEDGENERICADOPTED` | A handed-over generic argument passed on under the callee's accepts flag is released by that flag | No note: derive from the stage-0 rule (`Lowering.HandedOverGenericAdoption.cs`) |
| `GRC_NO_LITERALPARAMRETAINMARKER` | A list literal's retain marker of a loop parameter is released after the call the literal is handed to | No note: derive from the stage-0 rule (`Lowering.CallArgumentRetains.cs`) |
| `GRC_NO_UNREACHEDARGUMENTCELLRETAIN` | An arena cell argument's loop-parameter retains are released after a call that cannot keep the cell | No note: derive from the stage-0 rule (`Lowering.UnreachedArgumentCellRetains.cs`) |
| `GRC_NO_UNRESOLVEDARGUMENTRETAIN` | An argument retained under the callee's flag skips the empty list while its type is unresolved | No note: derive from the stage-0 rule (`Lowering.UnresolvedArgumentRetain.cs`) |
| `GRC_NO_SCALARBUILTLETARGUMENTARENACOPY`, `GRC_NO_SCALARBUILTLOOPLETARGUMENTCOPY` | A scalar-built let argument of a declined closure call is copied into the arena whatever the call's request, a loop let consed onto a successor included | No note: derive from the stage-0 rule (`Lowering.ScalarBuiltLetArgumentArenaCopy.cs`, `Lowering.ScalarBuiltLoopLetArgumentCopy.cs`) |
| `GRC_NO_LETBOUNDVIEWARGUMENTTYPES` | A let-bound call handed the owner only through scalar arguments does not keep it | No note: derive from the stage-0 rule (`Lowering.LetBoundViewArgumentTypes.cs`) |
| `GRC_NO_REPEATEDNORMALIZEDPARAMMOVE` | An aggregate naming its entry-normalized parameter twice retains every read after the first | No note: derive from the stage-0 rule (`Lowering.RepeatedNormalizedParameterMove.cs`) |
| `GRC_NO_UNMOVEDSTRINGPARAMRELEASE` | The entry-normalized string parameter no counted aggregate took over is released | No note: derive from the stage-0 rule (`Lowering.UnmovedStringParameterRelease.cs`) |
| `GRC_NO_SCALARRESULTCALL`, `GRC_NO_COMPARISONOPERANDRETAINS` | A call returning a scalar is no alias of its closure or arguments, and the retains an equality's arena-cell operands took are released behind its `Bool` | No note: derive from the stage-0 rule (`Lowering.ScalarResultCall.cs`) |

### Async

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_ASYNCSCOPEGATE` | A task interleaved with others on one arena releases no arena scope across a suspension | No port note; the rule was written for stage 0 only and spans four places stage 1 needs too: the across-suspend flag on the arena restore and reclaim instructions (`Ir.cs`), the forward analysis that sets it (`StateMachineTransform.cs`), the release gate in code generation (`LlvmCodegenMemory.cs`), and the interleaved bit of the task flag word, set at composite enqueue and fork and inherited at suspend (`LlvmCodegenExpressions.cs`) |

### Other

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_RETURNEDCELLRELEASE`, `GRC_NO_DROPPEDESCAPEREAD` | Lifetime placement releases a retaining arena cell's field reference once nothing can reach the cell: before the return of a counted value in a function with no back edge or await, and after the drop of an owned call result that was the cell's only other reader | No note: derive from the stage-0 rule (`PerceusLifetimePlacement.ArenaCells.cs`) |

Rules of the earlier batches (11 to 13, on main) whose notes name a port:

- The matched-tail rule and the self-call hand-over, merged but not yet effective in stage 1, and
  the pass-through loop-parameter placement, left out: task 2 in [Tasks](#tasks).
- `GRC_NO_OWNEDBESIDEBORROWEDREACHING`: stage 1's match-join marking needs the same veto. When
  the reaching arms are all reference-counted and include an owned (normalized nested) arm beside
  a loop-parameter arm, normalize instead of marking the join uniform.
- `GRC_NO_ABSTRACTRESULTKEPTSLOTCOPIES`: count the returns that keep owned slots behind a bare
  type-variable result, and register such a top-level function as a full type copy when that
  variable is carried by a parameter type.
- `GRC_NO_SETTLEDCOPYCONSTRAINTCHECK`: if stage 1 replaces a constrained value argument by a
  per-type copy, it must resolve the copy's concrete requirements first and report ASH036 on
  failure.
- `GRC_NO_REACHABLECLOSUREGATE`: the self-hosted closure data gate must collect label facts over
  the reachable functions only (the entry without unread top-level closures, aliases followed),
  for the facts and the agreement check alike.
- `GRC_NO_ARENACELLOWNEDCALLHEAD`: at the cons lowering, under the same condition (the cons is
  the self tail call's whole argument at an arena parameter, and its head is a call whose
  contract result sits in an owned slot), store an arena deep copy in the cell, then release and
  zero the owned slot.
- The non-regular type test (`Lowering.NonRegularTypes.cs`, no switch): stage 1's containment
  walk bounds non-regular recursion by re-entry at changing arguments; check whether it flags
  regular types the way stage 0 did before `d78f6f5f`, and port the parameter-flow test if so.

### Written, not merged

Rules that exist outside `fa4a79f9`. None of them is part of the port until it is merged.

| Switch | What the rule does | Where it is |
| --- | --- | --- |
| `GRC_NO_UNADMITTEDCLOSUREPOSITIONARENA` | A closure position of a function type without a counted copy stays in the arena when it could hold the caller's closure | `fix/r41-s0-accreuse`, commit `8c6dcf7e1` |
| `GRC_NO_ENTRYCLOSURECOPY` | The arena entry closure of a fresh-closure position an exit hands on is copied onto the counted heap at loop entry | `fix/r41-s0-accreuse`, uncommitted in its working tree |
| `GRC_NO_CLOSURETUPLEELEMENT` | A tuple with an admitted closure element is counted | `fix/r41-s0-accreuse`, a patch set aside, never built |
| `GRC_NO_WRAPPEDOWNFIELDHANDOVER` | A result cell wrapping a fresh value outside the contract is handed over to the asking caller | `fix/r41-s0-shapes`, commit `7dcabe85d` |
| `GRC_NO_BORROWEDSUCCESSORCHILD` | A named successor's copy keeps the children its cell only borrowed | `fix/r41-s0-loose`, commit `877e4c34f` |
| `GRC_NO_SUCCESSORLETTUPLE` | A successor let's arena tuple releases the strings it owns | `fix/r41-s0-loose`, commit `c09cfee2b` |
| `GRC_NO_KEPTNAMEDSUCCESSOR` | The named successor of a walked loop parameter is kept in a slot of the loop's own, so the refreshed predecessor is released | `fix/r41-s0-testleaks`, commit `77fdc43ca` |
| `GRC_NO_COPIEDCONSELEMENTRELEASE` | The retains an arena cons cell held are released once a counted tuple has copied the cell as its element | `fix/r41-s0-oldred`, uncommitted in its working tree; only the pattern-owner branch was exercised |
| `GRC_NO_LETLITERALCAPTURE` | A capture of a let-bound closure literal whose labels are all sound is admitted by the closure data gate whatever its type | `fix/r41-s0-labelgate`, uncommitted in its working tree; no tests, the arena-twin case not exercised |
| `GRC_NO_ARENASUCCESSORCELLCOPY` | An arena successor closure stores an arena deep copy of the let cell it captures | `fix/r41-s0-succcapture`, a patch set aside: quadratic when the cell holds a parameter that persists |
| `GRC_NO_ARENASUCCESSORLETCOPYBOUND`, `GRC_NO_SUCCESSOREMPTYENVFUNCTIONCAPTURE` | The arena let copy of `GRC_NO_ARENASUCCESSORLETCOPY` is made only for a type with a bounded copy or a let value reading only scalars and top-level functions | `fix/r41-s0-succcapture`, a patch set aside: two tests rise with it |
| `GRC_NO_CONSHEADHELDRETAINS` | An arena cons head's held retains are released behind the back edge's list copy | Committed as `098e6b9ba` and reverted (`fc5aa2aae`): wrong output on two `tests/tco_*` programs. The site it was written for is covered by `GRC_NO_DEFERREDOWNERDUPSCOPE` |

## How a round is run

The coordinator runs every build, suite and measurement and pushes every branch. Workers implement
in their own worktrees under `.claude/worktrees/`, run quick checks only, commit without attribution
trailers, and do not push. A round on the integration worktree (`step-f-round3`):

1. Integrate commits and run the whole-compiler inference check.
2. Build stage 1 from stage 0.
3. Run the REST checks.
4. Run the behaviour check (`selfhost/tests/behaviour/check.sh`), plainly and under
   `ASHES_RC_POISON=1`.
5. Build stage 2, then stage 3, and compare them byte for byte.
6. Run the stage-2 behaviour check.
7. Run the semantics and backend suites (`scripts/selfhost-dev/suites.sh`).
8. For C# changes, the C# build, tests and format check; before a pull request merges,
   `scripts/verify.sh`.

Limits and rules:

- Every self-hosted stage runs against the repository's LLVM, `runtimes/<rid>/libLLVM.so`, staged
  beside the binary: never the system's. A stage binary has `NEEDED libLLVM.so` and RUNPATH
  `$ORIGIN`, and with nothing beside it the loader silently takes `/usr/lib/libLLVM.so`, whose
  code generation changes with every system package revision. Before running a stage-1, stage-2
  or stage-3 binary, or a suite that links the self-hosted backend, call
  `stage_repo_llvm <binary>` (`scripts/selfhost-dev/llvm-runtime.sh`, sourced by `env.sh`): it
  puts the runtime beside the binary and stops, naming the library the loader would have used,
  unless `libLLVM.so` resolves to the repository's copy at the pinned `<LlvmVersion>`. The
  scripts under `scripts/selfhost-dev/` and `selfhost/tests/` that take a stage binary do this.
- The self-hosted compiler refuses on its own as well. Before a `compile` or `run` compiles
  anything, `checkLlvmRuntime` (`AshesCompiler.Backend.LlvmRuntime`) reads `/proc/self/maps` for
  the `libLLVM` the process loaded and stops with exit code 1, naming the loaded and the expected
  path, unless it is `libLLVM.so` in the executable's own directory; it then compares the version
  LLVM reports (`LLVMGetVersion`) with the `llvm.version` marker in that directory, and a missing
  marker or another version stops it too. The kernel names a mapped file by its real path, so
  `libLLVM.so` beside a stage binary must be a file of that directory, not a symbolic link:
  `stage_repo_llvm` hard-links it (copies it across filesystems), links the libraries it needs,
  and writes `llvm.version`. A stage binary copied elsewhere is staged again before it runs. The
  focused fixture `llvm-runtime-check` (`suites.sh --focused llvm-runtime-check`) covers the
  check. Linux only, as the self-hosted compiler is: it has no Windows host path. Stage 0 makes
  the equivalent refusal in `LlvmLibraryResolver`
  ([architecture.md](../internals/architecture.md#external-dependencies)).
- A reference stage-2 binary is comparable only under the same LLVM build: the same
  `runtimes/<rid>/libLLVM.so` bytes, not merely the same version number. After `<LlvmVersion>`
  changes, rebuild the reference.
- Stage 3 runs under `MemoryMax=40G MemorySwapMax=32G`; sample `VmRSS` and `VmSwap` together.
- At most two compiler builds at once on this 60 GiB machine; anything above 8 GiB starts only
  when 35 GiB is available and at most one other compiler build is running.
- Every compiled program runs under a 4 GiB cap; single compiles under 8 GiB.
- A running queue script does not see edits to its file: stop it by PID and relaunch. Never kill
  by name pattern. Leave a waiter on every build queue.
- Check a probe's `source.commit` before attributing its rows to a commit.
- Never modify a worktree a job is reading.
- Fix the compiler, never the witness. Pair every stage-0 fix with its stage-1 port in the same
  pull request.
- No development tags; never rewrite `main`'s history or touch `release/*`.
- Stage 1 has no `test` command; run a project test through `compile --project`.
- A stage-1-built binary that crashes: `selfhost/tests/behaviour/crash-trace.sh --map` with its
  link map (`ASHES_LINK_MAP=<path>`). Under gdb, start the program as gdb's child; attaching is
  not permitted.
- A leak: take a census of what is live at exit for a tiny input, add one construct and diff the
  census, then put a hardware watchpoint on one leaked cell's count to find the unmatched retain.

Switches in use: `ASHES_RC_LEAKCHECK` and `ASHES_RC_POISON` (read at compile time),
`ASHES_LLVM_JOBS`, `ASHES_LLVM_PROCESSES`, `ASHES_DIAGNOSTIC_LLVM_STATS=<path>`,
`ASHES_DIAGNOSTIC_IR_PREFIX=<prefix>`, `ASHES_LINK_MAP=<path>`.

## Reference

[Language reference](../reference/language.md) · [Architecture](../internals/architecture.md) ·
[Testing](../guide/testing.md) ·
[Self-hosted toolchain README](https://github.com/MattiasHognas/Ashes/blob/main/selfhost/README.md)
