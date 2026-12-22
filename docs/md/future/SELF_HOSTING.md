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

This is the only task list. Each task ends with a pull request that is merged before the next
starts.

### Current

| # | Task | Done when | State |
| --- | --- | --- | --- |
| 1 | Finish round 8 on `selfhost/round11`, fix what breaks, merge PR #1161 | PR #1161 is merged | Done: merged as `3432916f` |
| 2 | Bring every leak fix written so far onto main (no new leak fixes), measure the build with them, fix only what breaks | The fixes are on main and a round with them passes every check in "How a round is run" | Done: merged from `selfhost/round12` after round 12. Left out: the pass-through loop-parameter placement (it leaked 18,000 cells on one test). Merged but not yet effective in stage 1: the matched-tail rule and the self-call hand-over |
| 3 | Give `Ashes.Task.Parallel` workers their own libc thread-local storage; replace step 8's rules that pay for themselves | A worker that calls into libc no longer corrupts the heap; no function body is lowered twice | Parallel runtime done. Step 8 entries 1–3, 5–9 and the copy-out port (8c) done. Double lowering: 2,422 body re-lowerings down to 291 (entry 4). Done; what is left of it is in task 5 |
| 4 | Leaks, stage 1: port the stage-0 leak rules of batches 11 to 15 to the self-hosted compiler ([Stage-0 rules awaiting a stage-1 port](#stage-0-rules-awaiting-a-stage-1-port)), measured by the exit census of a stage-1-built compiler compiling the compiler; then what that census still shows by type and allocation site, then the test rows | The behaviour check reports no program differing in live cells, plain and under `ASHES_RC_POISON=1`, and a compiler built by either stage leaves no live cell after compiling the compiler | In progress. The stage-0 half is reached at stage-0 batch 14: the compiler built by stage 0 compiles the frontend package, the leak replica and itself with 0 live cells at exit (49 thousand after batch 13). Stage 1 is where it was: the compiler built by stage 1 left 85.1 million, not re-measured since. Every stage-0 leak fix was made from an exit census of the compiler stage 0 builds (`ASHES_RC_SITES`, reachability and holder tables) and verified there; the port follows the same census on the stage-1 side. Rounds 17 to 20 merged the first batches |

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

The stage-0 rules of batch 14 (`b028cd28..fa4a79f9`) and batch 15 (`02733f5e..435a6646`), none
of which stage 1 has. Each rule has a compile-time off-switch, `GRC_NO_<NAME>`, read from the
environment of the C# compiler; searching `src/Ashes.Semantics` for the switch finds the rule, and
the file named in the third column is where it lives. The third column gives what the rule's
author recorded for the port; "no note" means nothing was recorded and the port is derived from
the stage-0 rule, its source comment and its tests under `tests/`. The batch-15 tables say instead
"port note derived from the code" where the port need was read from the rule's code and comment.

The batch-15 tables start each entry with what the rule fixes: a crash, wrong output or a hang
(port these first), a leak, or a growth in time or memory. Within a table the crash fixes come
first.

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

### Batch 15: loops and successors

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_ARENAJOINCOPYBEHINDRESTORE` | Crash. An arena successor join (`let reaches = match known with [] -> compute(..)` beside an arm returning `known`) copied its counted arm into the arena before that arm's own arena restore and reclaim, so the next iteration's parameter pointed at reclaimed memory (segfault under `ASHES_ARENA_POISON=1`). The arm's join store now moves behind the resets that follow it; the copy moves, none is added | Stage 1's arena successor join demotion must write the arm's copy behind the arm's arena resets (`Lowering.ArenaSuccessorJoin.cs`) |
| `GRC_NO_BORROWEDSUCCESSORCHILD` | Crash. The copy of a successor handed on by name released every counted child of the dying arena cell, also a child the cell only borrowed: a variant rebuilt out of an earlier let-bound variant (`Full(s) -> Full(s)`), or a name handed on beside a list literal holding it, so the owner's reference was released (segfault, on main too). A child a cell stores as a bare field read or through a retain left without effect is no longer released | The same test on the stored child where stage 1 releases the source children at the named successor copy (stage 0: `EmitRuntimeManagedTcoConstructorDeepCopy`; the rule is in `Lowering.BorrowedSuccessorChild.cs`) |
| `GRC_NO_RESOLVEDOWNERMATERIALIZATION` | Wrong output and crash. A loop exit tuple element read from a pattern owner whose type was still a variable took a provisional string copy that later became a plain read, so the exit tuple borrowed a part the exit released with the loop state (wrong output plainly, segfault under poison). Where the owner's type is a resolved heap type other than a string when the owner is placed, the copy becomes the read there and the owner's duplicate is placed with the others | Wherever stage 1 emits a provisional string copy for an unresolved tuple element (if it does), the pattern-owner placement must see through it once the type is known (`Lowering.ResolvedOwnerMaterialization.cs`) |
| `GRC_NO_KEPTNAMEDSUCCESSOR` | Leak. A loop whose call result is kept in an owned slot released the earlier result at a back edge only when every successor was inline, walked its own parameter or was a part of the let; a successor that is a name matched out of another parameter left the predecessor slot overwritten unreleased. Such a parameter now has a slot holding the loop's own reference to the named value, retained at the back edge, the earlier one released, the last released at the exit; a named value not on the counted heap freezes the slot and the predecessor stays | `predecessorDropsOf` (`CoreLowering.TailCalls.ash`) needs the same scan (walked part or plain name), the derived-name check over the other arguments, and the kept slot with its flag at every back edge and at the exit (`Lowering.KeptNamedSuccessor.cs`) |
| `GRC_NO_SUCCESSORSCOPETYPES` | Leak. The predecessor release by part types (`GRC_NO_SUCCESSORPARTTYPES`) needed a part's name to be bound once in the loop body, so an exit arm rebinding it (`(_m, acc) -> acc`) kept every earlier tree. A part's type is now read from the back edge's scope when no successor rebinds the name | Stage 1's successor-part-type rule, once ported, takes the same scope reading (`Lowering.SuccessorPartTypes.cs`) |
| `GRC_NO_JOINEDLISTREBUILD` | Leak. A list parameter replaced by a let whose value is an `if` or `match` over calls and the parameter itself was read as one unknown expression and left in the arena; the arena parameter retained the join, nothing released it, and every call's list leaked. The join is now classified arm by arm: all arms built afresh, arms built afresh or handing the parameter on, or arms that are calls or the parameter | Port note derived from the code: the move analysis's tail-call shape walk must classify a self-call argument that is a join, or a let bound to one, arm by arm, a pattern rebinding the parameter's name ending the match (`Lowering.JoinedListRebuild.cs`) |
| `GRC_NO_GENERICWRAPPERLOOPPARAM` | Leak. A variant loop parameter of a type with type arguments (`Maybe(List(Maybe(List(Int))))` handed `Some(reaches)`) stayed in the arena, and its cell held a counted value nothing released. A generic type whose declaration never names itself again is now placed like a monomorphic variant when the contract covers it | Port note derived from the code: the loop-parameter placement must treat a non-recursive generic variant as a monomorphic one (`Lowering.NestedInstantiationLayout.cs`) |
| `GRC_NO_TMCOWNINGRESULTEXIT` | Leak. A tail-modulo-cons loop whose result reaches its generic variant parameter kept that parameter in the arena, and the arena successor's retained reference was never released (a constant 12 cells). A loop whose result list type the contract admits whole places the parameter on the counted heap, since its cells own every part they hold | The generic-variant loop placement's tail-modulo-cons branch and its exit contract must accept a loop whose result list type is admitted whole (`Lowering.TmcGenericVariantLoop.cs`) |
| `GRC_NO_TAILCALLIFDISTRIBUTION`, `GRC_NO_TAILCALLTUPLEIFDISTRIBUTION`, `GRC_NO_TAILCALLCONSCHOICEDISTRIBUTION` | Leak. Syntax rewrites before lowering: a saturated tail self call whose one argument is an `if` (directly, or as one element of a tuple argument) becomes one self call per branch, and one consing a plain head onto a `match` or `if` is distributed into the choice's arms, so each branch is a back edge naming one successor and the successor let a branch names is released. Every other argument must be a variable, a literal or arithmetic on them, so nothing that can fail or has an effect moves past the condition; the `if` rule also needs a branch naming a let on the tail path and no scalar branch | A pre-pass over the parsed program before stage 1's tail-call analysis; it needs only syntax: the self name, the arity and the let names on the tail path (`Lowering.TailSelfCallIfDistribution.cs`, `Lowering.TailSelfCallConsChoiceDistribution.cs`). The note covers the first switch; the other two are the same pass |
| `GRC_NO_SUCCESSORLETCELLNORESET` | Leak. A back edge that cannot reset the arena copied its counted successors but never released the cells of the successor lets, so a let cell's construction retain was kept for the rest of the program. The no-reset path now makes the same release when no successor can still hold an arena cell of this iteration | The no-reset back-edge emitter, after its successor normalization; it needs the successor-let cell table keyed by the tail call (`Lowering.SuccessorLetCellNoReset.cs`) |
| `GRC_NO_SUCCESSORLETTUPLE`, `GRC_NO_SUCCESSORLETCELLLETTUPLE` | Leak. A successor let bound to a tuple holding a string taken out of the loop parameter, and a successor let's cell whose field is a let-bound tuple (`let t = (s, k + 1) in Full(t)`), left one string reference per iteration: the back edge's copy released nothing, and exits and edges not handing the let on never released the tuple. The dying tuple's string elements are now released after the copy and on every other way out of the let | Admit string tuples in the successor-let cell type gate, add the element release after the named tuple successor's copy and the tuple branch of the cell release; the cell ownership check needs the let-bound tuple resolution (one store, one read besides the owner drop) that the back-edge copy uses (`Lowering.SuccessorLetTuple.cs`, `Lowering.SuccessorLetCellLetTuple.cs`) |
| `GRC_NO_SUCCESSORLETCELLBORROW`, `GRC_NO_ARENASUCCESSORTUPLECELLBORROW`, `GRC_NO_ARENASUCCESSORTUPLEELEMENTBORROW`, `GRC_NO_ARENASUCCESSORCHAINCELLBORROW` | Leak. The arena successor cell borrow (a cell consing a walked string onto an arena parameter borrows its head instead of retaining it, when the string's root parameter and the destination both stay in the arena) is extended to a cell a successor let binds, a cons written as an element of a tuple successor, a bare string element of a tuple successor, and every cell of a cons chain written in place as the successor. Each shape left one string reference per iteration | The arena successor cell borrow itself first, if stage 1 does not mirror it yet; then the let destination (a let whose body is the tail self call handing the name on bare), the cells and bare elements of a tuple-literal argument, and the walk down a cons chain (`Lowering.SuccessorLetCellBorrow.cs`, `Lowering.ArenaSuccessorCellBorrow.cs`) |
| `GRC_NO_ARENATUPLELETELEMENT`, `GRC_NO_ARENATUPLELITERALELEMENT`, `GRC_NO_ARENATUPLEPARAMETERFIELDRETAIN` | Leak. The release of the elements of an arena tuple held by a named successor's cell (`GRC_NO_ARENATUPLECHILDELEMENTS`) declined three shapes: a field written as a let-bound tuple's name, now resolved to the let slot's one store; a tuple storing a string literal on some path, which is static; and a tuple only borrowing a loop parameter's string field beside others owning theirs, whose construction now takes a retain of the field when the release's settle check passes | For the parameter field: the successor-let cell release settle needs the "bare field read of a parameter slot" test on the stored word and an insertion point before the tuple's store. The let element and the literal: port note derived from the code, the same let-slot resolution and literal skip in the arena tuple element release (`Lowering.ArenaTupleChildRelease.cs`, `Lowering.ArenaTupleParameterFieldRetain.cs`) |
| `GRC_NO_ARENALISTCHILDWORDS` | Leak. A let-bound variant successor whose list field is an arena cons built onto the matched list (`Full("e" :: xs)`) was copied at the back edge without releasing the tail retain and fresh string head its arena cells held. The arena cells are walked, releasing each string head and the first counted cell, when every cell reaching the successor stores a retain of loop parameter data or such a chain | Port note derived from the code: the named successor copy's source child release must walk an arena cons field under the same condition (`Lowering.ArenaListChildRelease.cs`) |
| `GRC_NO_COPIEDCHAINHEADREADS`, `GRC_NO_BACKEDGECOPIEDHEADREADS` | Leak. An arena record head's retain of a loop parameter was withdrawn only when its let slot was read once; a slot read several times (`slot :: slot :: reversed`), each read copied as a chain head or by the back edge's own cons copy, kept one retain too many. Several reads are now accepted when every read is copied | Port note derived from the code: extend the port of `GRC_NO_LETBOUNDCONSHEADRETAINS` to several reads that are each a copied chain head (`Lowering.ChainHeadHeldRetains.cs`) |
| `GRC_NO_LOOPRESULTNESTEDTUPLE` | Leak. A tuple nested in a loop's exit tuple (`((xs, acc), 1)`) is lowered out of tail position, so its pattern-owner duplicates of the state's parts were never deferred to arena copies and became retains nothing released. Such a tuple now counts as part of the loop result | Wherever stage 1 defers the loop-result pattern-part copies for a tail tuple, also for a tuple literal that is an element of such a tuple (`Lowering.LoopResultNestedTuple.cs`) |
| `GRC_NO_LOOPRESULTFIELDHANDOVER` | Leak. A loop generic in its error type returning `Ok(found)` of a counted list parameter kept the parameter's retain in an owned slot that the return keeps, so the caller took the arena cell and the list was never released. The slot is now a fresh-field hand-over slot: a caller asking for the whole result gets the cell copied onto the counted heap with the slot's reference moved in | Port note derived from the code: on top of the wrapped own-field hand-over (`GRC_NO_WRAPPEDOWNFIELDHANDOVER`, below), the loop-result constructor field retain registers as its slot (`Lowering.LoopResultFieldHandOver.cs`) |

### Batch 15: closures over a let arena cell

Each rule accepts one more use of a closure capturing the iteration's let-bound arena cell as
unable to outlive the iteration, so the back edge releases the cell's retains.

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_PEREDGESETTLEDCELLCLOSURE` | Crash. The closures settled as call-only were one set for every back edge: an edge lowered first settled a closure that a later edge hands on as its successor, and that edge released the cell's retains while its arena successor still read the cell (crash under RC poison beside a declining thunk). The settled set is now taken per tail call | Port note derived from the code: keep the settled set per tail call, together with `GRC_NO_CALLONLYCELLCLOSURE` (`Lowering.CallOnlyArenaCellClosures.cs`) |
| `GRC_NO_CALLONLYCELLCLOSURE`, `GRC_NO_SUCCESSOREMPTYENVFUNCTIONCAPTURE` | Leak and memory growth. A successor closure literal reading a top-level function with an empty environment (`given (u) -> headLength(xs)`) stayed in the arena, and the back edge copied the chain with an arena copy of each let list it read, quadratic in memory when the list shares the growing accumulator (8,000 iterations: 1,961 MB, now 9 MB); the capture is now skipped, so the closure is counted. A closure created counted in the loop body, one the body only calls, hands to a call whose result was copied for a successor, or copies onto the counted heap, now settles a captured cell too | Port note derived from the code: skip an empty-environment top-level function capture in the counted-successor capture test, and accept counted and call-only closures in the captured-cell rule (`Lowering.CallOnlyArenaCellClosures.cs`, `Lowering.SuccessorEmptyEnvFunctionCapture.cs`) |
| `GRC_NO_HOSTEDCELLCLOSURE`, `GRC_NO_CALLARGUMENTCELLCLOSURE` | Leak. A closure over the cell that is stored into an arena tuple read back into the next iteration's closure, or captured raw by that closure, is copied with its host at the back edge, so the retains are released when every host is a successor whose positions are counted and copied there. A closure passed to a curried call whose partial results are only applied again, and whose value is bound to a string or scalar, cannot outlive the iteration either | Port note derived from the code: record each such closure with its hosts at the tail call, and accept both uses in the settled-closure test (`Lowering.HostedCellClosure.cs`) |
| `GRC_NO_STAGECOPIEDCELLCLOSURE`, `GRC_NO_STAGECOPIEDHOLDER`, `GRC_NO_COUNTEDFINALAPPLICATION` | Leak. Three more uses that end with the iteration: the closure copied where it is handed on, the closure given to a curry stage whose closure is only bound, tested and copied by a label whose normalizer owns every capture, and the final stage of a curried call passing no ownership word whose result the lowering already holds as a counted value (`apply2(probe)(i)(1)`) | Port note derived from the code: three more accepted uses in the same test (`Lowering.HostedCellClosure.cs`) |
| `GRC_NO_NESTEDCELLCLOSURE`, `GRC_NO_FRAMEBOUNDNESTEDCELLCLOSURE` | Leak. A closure created in the body of a successor closure captures the cell only through that closure's environment, and only when it runs: when every capturing closure of the loop body is a successor nothing in the iteration calls or a counted closure that copied its captures, the nested closure only reads a copy. A closure applied in place on the frame of a let-bound successor closure's body ends with each run of it | Port note derived from the code: the settled-closure test must look into the closures created inside a successor closure's body (`Lowering.NestedCellClosure.cs`) |
| `GRC_NO_EDGEPATHCELLCLOSURE` | Leak. The settled-closure scans read every instruction of the loop body, so another back edge's successor store of the closure made it look read after its store. Only instructions that can reach the end of the body lowered so far now count for an edge | Port note derived from the code: limit the scans to the edge's own path (`Lowering.EdgePathCellClosures.cs`) |
| `GRC_NO_LETSUCCESSORCELLCLOSURE`, `GRC_NO_LETSUCCESSORHEADERLOAD`, `GRC_NO_STAGECOPIEDLETSUCCESSOR` | Leak. A capturing closure bound by a let (or joined in an `if`'s slot) before it is handed to the next iteration reaches the back edge through loads of its slot. Its alias set is now followed through those slots, accepting the environment fill, slot stores, this edge's successor store, calls, representation tests, a call's load of the closure's header flags, and the presence test and slot read of the copy `GRC_NO_LETSUCCESSORSTAGECLOSURECOPY` makes | Port note derived from the code: follow the closure's alias set through let and join slots in the successor-only test (`Lowering.LetBoundSuccessorCellClosure.cs`) |

### Batch 15: closures

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_UNADMITTEDCLOSUREPOSITIONARENA` | Crash. A loop position rebuilt as a closure literal was placed on the counted heap whatever its function type. Where the type is not admitted to counted data the caller's closure has no complete counted copy, and it reached counted ownership through an exit handing the parameter on or a successor literal capturing a closure parameter (segfault). Such a position, and the loop's other closure parameters with it, stay in the arena. Cost, only beside a declining closure of the same type: these loops are back to the arena lifetime, peak memory linear in the iterations | The same decline where the fresh-closure position is made eligible for the counted reset, with the identity acceptance declined for the whole loop (`Lowering.SuccessorClosureParameterCapture.cs`) |
| `GRC_NO_ENTRYCLOSURECOPY` | Crash. A closure position whose parameter an exit hands on returns the caller's closure when no back edge runs, while the function's result is recorded as counted: a caller's arena closure went out bare and the result's first call crashed after the caller's arena restore. The arena closure is copied through its environment normalizer at loop entry and the slot owns the copy; one closure copy per call that passes an arena closure | The same copy at the loop entry, where the closure slot's active flag is set (`Lowering.SuccessorClosureParameterCapture.cs`) |
| `GRC_NO_CLOSUREENVSTOREDUP` | Wrong output and crash. A successor closure taking a let owner over on one back edge, while another edge hands the previous closure on unchanged, kept the owner's lexical release, which lifetime placement put on the closure edge too: the environment's dropper and the placed release both freed the string. The environment store now gets the compensating duplicate a counted record's field store gets | Port note derived from the code: in stage 1's lifetime placement, a store into a counted closure environment of an owner whose release is still placed gets the field-store duplicate (`PerceusLifetimePlacement.cs`) |
| `GRC_NO_TUPLEARGUMENTCLOSUREBORROW` | Crash. A closure a call builds over a tuple literal argument of let-bound counted closures (`capturePair((a, b))`) read them after their owners were released at the function's return (segfault whenever the closure type is declined): only variable arguments were noted as borrowed. The variables of a tuple literal argument are now borrowed the same way; a declined type keeps them (a leak, the arena lifetime) | Port note derived from the code: the call-result closure borrow noting looks into tuple literal arguments (`Lowering.ArenaClosureOwnerKept.cs`) |
| `GRC_NO_FRESHCLOSUREJOIN`, `GRC_NO_TUPLEPATTERNFRESHCLOSURE` | Leak. A closure position is a fresh rebuild also when the self call passes a let whose value is an `if` choosing between the closure parameter and a closure literal, or a closure read out of a let-bound tuple literal by a pattern; the position is counted and the literal copied at the back edge. The copy is per iteration: a closure capturing a growing list parameter costs time linear in the list each iteration | Port note derived from the code: the fresh-closure classification of a self-call argument follows these two shapes (`Lowering.FreshClosureJoin.cs`, `Lowering.TuplePatternFreshClosure.cs`) |
| `GRC_NO_KEPTOWNERSLOTMOVE` | Leak. A back edge handing a closure parameter on in another position (a swap, a rotation, a duplicate) overwrote the kept owner slot of every parameter another position read without releasing it. When every position is a parameter handed on as it is, the one closure the edge built over its kept owner, or a value reading no closure parameter, each position's slot takes the slot of the parameter it receives, and a slot no position receives is released | Port note derived from the code: needs the kept owner slots of `GRC_NO_LOOPKEPTSTAGECLOSUREOWNERSLOT` first, then the slot permutation at such a back edge (`Lowering.KeptOwnerSlotMove.cs`) |
| `GRC_NO_ARENASUCCESSORLETCOPYBOUND` | Memory growth. The arena copy of a counted let owner an arena successor closure captures (`GRC_NO_ARENASUCCESSORLETCOPY`) was taken every iteration and made a loop quadratic in memory when the owner shares the growing accumulator (4,000 iterations beside a used declining thunk: 372 MB). The copy is now taken only for a type whose values are bounded graphs or a let of the loop body reading nothing but scalars and top-level functions; other owners stay out of the drops as before the copy existed (4 cells per iteration, flat memory) | Port with `GRC_NO_ARENASUCCESSORLETCOPY`. Port note derived from the code: the bound test on the owner's type or let value (`Lowering.ArenaSuccessorLetCopyBound.cs`) |
| `GRC_NO_SUCCESSORSTAGECLOSURECOPY`, `GRC_NO_SUCCESSORSTAGECLOSUREADMISSION` | Leak. A self-call argument that is a known function's call returning a curry stage's closure with a sound normalizer (`drive(..)(wrapF(given (k) -> nameOf(context)))`) is copied by that normalizer, so the successor holds references of its own and the position counts its call results. When the callee's label captures its closure parameter, the rule asks the closure gate about the captured closure types, so a further lowering can admit them | Port note derived from the code: the copy and the gate question both sit in the successor-argument lowering (`Lowering.SuccessorStageClosureResult.cs`) |
| `GRC_NO_CAPTURINGLETCLOSURECOPY` | Leak. A counted let string captured by an arena closure literal, in a scope that returns a call's closure over that literal, was kept for the program. When every occurrence of the name is inside lambda literals bound by the scope's lets and the scope ends in a call, those closures store an arena copy of the string and the owner is released at the scope's end | Port note derived from the code: the occurrence check over the scope and the arena copy at the environment fill (`Lowering.CapturingLetClosureCopy.cs`) |
| `GRC_NO_TUPLERESULTCLOSURELET` | Leak. A let-bound closure the let chain returns as a tuple element (`let f = given (k) -> lengths(xs)(k) in (f, n)`) stayed in the arena and its captures were never released. It is counted when every other element has a closed layout, so the tuple is counted and owns it | Port note derived from the code: extend the escaping-binding test to an element of the returned tuple (`Lowering.TupleResultClosureLet.cs`) |
| `GRC_NO_LETLITERALCAPTURE`, `GRC_NO_LETLITERALFIXPOINT` | Leak. Beside a used declining helper no function type is admitted, so a closure capturing a let-bound closure literal had no counted copy and kept the let owners it read. A capture slot bound to a let of a lambda literal holds only that literal's labels and their arena twins, so it is copied when every such label has a complete counted copy; a literal capturing another sound let literal is sound, found by a further lowering (at most four in all). Cost: the frontend package takes a third lowering | The same let key on stage 1's binding record, the label set per key, and the check after its second lowering; the fixpoint is derived from the code (`Lowering.LetLiteralCaptureGate.cs`) |

### Batch 15: closure data gate and closure data

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_ADMITTEDCLOSURERESULTCOUNTEDDUP` | Crash. The counted branch of the admitted closure-data result copy returned the value as the caller's owned result without a reference of its own, so a borrowed parameter, or a handed-over keep slot released behind the copy, was released twice (segfault) | Port note derived from the code: the counted branch of the result copy takes a reference (`Lowering.ContractClosureCapture.cs`) |
| `GRC_NO_FORWARDERRESULTBITS`, `GRC_NO_TRANSPARENTFORWARDERWORD` | Crash and leak. A closure returning a captured closure's result as it is (`pick f xs = f(xs)`) had no result-ownership bit, so callers copied or retained an owned counted result (the whole result leaked, a stored list of tuples crashed). The forwarder's closure now takes bits 63 and 60 of the captured closure, and a list result only the generic deep copy rebuilds reads the bit at run time. Such a forwarder must pass the captured closure its caller's ownership word as it is: its own arena request had the closure answer with an arena copy that the inherited bit handed over as owned, in a region the caller reclaimed (segfault) | Port note derived from the code: the bit inheritance where the forwarder's closure is built, the run-time bit read at the caller, and the forwarder's call without its own arena request (`Lowering.ForwarderResultBits.cs`) |
| `GRC_NO_CALLEEONLYCLOSURELABEL`, `GRC_NO_CALLEEONLYHEADERWRITE`, `GRC_NO_CALLEEONLYHEADERWRITESHAPE` | Leak. A closure label whose closures are only ever called (a curry intermediate such as foldLeft's stage after its initial value) declined its function type program-wide. A whole-program proof now leaves such a label out of the gate's facts: every closure of it is followed through borrows, retains, local slots, returns of callee-only functions and captures into environments used only by callee-only closures. A write of the closure's own header word counts as no use only in the forwarder's shape (an OR with bits 63 and 60 of another word) | Port note derived from the code: the self-hosted closure data gate needs the same proof over its lowered program, run again over the second lowering's program (`Lowering.CalleeOnlyClosureLabels.cs`) |
| `GRC_NO_CLOSURETUPLECAPTURE` | Leak. A closure capturing a tuple of closures counted as uncovered and declined its type for the whole program, keeping loops over such pairs in the arena. The tuple's function types are now the label's dependencies; once they are admitted the normalizer copies the tuple whole | Port note derived from the code: the closure coverage dependencies take a tuple capture's function types (`Lowering.ClosureDataGate.cs`) |
| `GRC_NO_CLOSURETUPLEELEMENT`, `GRC_NO_EXITTUPLECLOSUREMOVE`, `GRC_NO_CLOSURETUPLEEXITPARTS` | Leak. A tuple element of an admitted function type is an element a counted tuple owns: its copy copies or retains the closure, its release runs the closure's dropper. A loop exit returning a tuple of its bare closure parameters counts as handing each on, and the arena tuple's retain is withdrawn behind the copy onto the counted heap; a caller copying such an exit tuple asks for the closure elements through the tuple-parts request and releases those the mask names | The tuple-parts request on the caller's copy of a closure-tuple result, and the mask write at the loop exit with the check that every cell stores one retain per closure element; the layout admission and the exit move are derived from the code (`Lowering.LayoutCapability.cs`, `Lowering.ClosureTupleExit.cs`, `Lowering.ClosureTupleExitParts.cs`) |
| `GRC_NO_CLOSURETUPLESIBLING` | Leak. `(mk(2), given (u) -> "M")` kept the tuple in the arena, holding mk's counted closure with a reference nothing released. A closure of an admitted type has a complete counted copy, so it is now a normalizable sibling: the tuple is counted and owns both | Port note derived from the code: the join normalization's sibling test accepts admitted closures (`Lowering.JoinNormalization.cs`) |
| `GRC_NO_CLOSURETUPLECALLRESULT` | Leak. A generic swap of a counted pair of closures returned an arena pair holding them with no reference of its own, and the caller released only the argument's header. The call reads the callee's returns bit for such a tuple, copies an arena result and releases the consumed argument with its parts | The call-result normalization choice (run-time ownership read, uncovered copy-out) for a tuple of admitted closures; needs the closure-tuple layout admission (`GRC_NO_CLOSURETUPLEELEMENT`) first (`Lowering.ClosureTupleCallResult.cs`) |
| `GRC_NO_CLOSURELISTCALLRESULT` | Leak. A list-of-closures call result of an admitted type had no copy-out kind, so a fresh counted argument the callee stored in an arena cell (`one (f) = [f]`) could not be released while the result read it. The result is now copied onto the counted heap at the call, sharing its counted suffix, and the arguments are released behind the copy (a whole copy per call was quadratic) | Port note derived from the code: a copy-out kind for a list of admitted closures in the call-result lowering (`Lowering.ClosureListCallResult.cs`) |
| `GRC_NO_CLOSURELISTCELLHANDOVER`, `GRC_NO_CLOSURELISTRESULTCOPYHANDOVER`, `GRC_NO_CLOSURELISTOWNEDHEAD` | Leak. A function returning a closure consed in the arena onto an owned counted list (`f :: fresh(n)`), a recursive producer consing onto its own call's result (`f :: self(n - 1)`), and one consing a closure a call returned owned (`renderer(..)(env) :: acc`) held its reference only through the arena cell, and the caller's copy retained it again. Asked through the tuple-parts request, the function rebuilds the cell counted (head retained, copied or moved, the tail's reference moved in) and writes the whole-result bit, and the caller takes the list over | The same hook at the function return (an arena cons result whose tail is an owned counted value) and the caller-side mask read in the closure-list deep copy; needs the tuple-parts request protocol. The recursive producer also needs the join normalization's moved-tail marker and the self-call request (`Lowering.ClosureListCellHandOver.cs`) |
| `GRC_NO_CLOSUREHOLDERJOINEDCELLS`, `GRC_NO_CLOSUREHOLDEROWNEDCOPY`, `GRC_NO_CLOSUREHOLDERREQUESTFORWARD` | Leak. Three widenings of the closure-holder hand-over (`GRC_NO_CLOSUREHOLDERRESULT`): a result joined from match arms that each build a fresh counted cell, a result the function copies onto the counted heap at its return, and a lambda returning a closure-holder call result as it is, which now forwards its caller's request and mask into the call | Port with `GRC_NO_CLOSUREHOLDERRESULT`. Port note derived from the code (`Lowering.ClosureHolderResult.cs`) |

### Batch 15: curried stages

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_LETSUCCESSORSTAGECLOSURECOPY`, `GRC_NO_LOOPHANDEDSTAGECLOSUREOWNER` | Wrong output (use after free). In `let r = rtOf(fresh(n)) in let f = emitAdd("p")(r) in pick(n - 1)(f)` the stage result is an arena closure borrowing `r`; the back edge released `r` and the next call of the closure read freed memory (garbage on main too). A successor naming a let bound to a normalizable stage closure now gets the counted copy the call form already got. Where that copy declines (closure type not admitted), a back edge whose argument can hold an arena closure naming an iteration value keeps every owner an arena closure borrowed: a leak instead of the use after free | The successor-argument lowering and the back-edge drop list; needs the let's stage-closure provenance and the per-argument "left in the arena" fact at back-edge resolution (`Lowering.SuccessorStageClosureResult.cs`, `Lowering.LoopHandedStageClosureOwner.cs`) |
| `GRC_NO_TUPLEREADATSTAGECOPY` | Crash. A stage closure copied out of an arena tuple (`let p = (pairUp, 1) in match p with (f, _) -> f`): lifetime placement follows no field read of an ordinary aggregate, so the let owner the closure reads was released behind the tuple's last use, before the copy whose normalizer then retained the freed owner. The tuple's slots are read again behind the copy | Port note derived from the code: where stage 1 copies a stage closure read out of a tuple, keep the tuple read until the copy (`Lowering.StageClosureResult.cs`) |
| `GRC_NO_CURRYSTAGECALLRESULTOWNER`, `GRC_NO_ENTRYCURRYSTAGEARGUMENTOWNER`, `GRC_NO_FUNCTIONCURRYSTAGEARGUMENTOWNER`, `GRC_NO_ENTRYSTAGEARGUMENTMAYBEABSENT` | Leak, and one crash. A counted call result passed straight to a curry stage (`emitAdd("p")(rtOf(fresh(n)))`) is kept in an arena closure environment with no reference of its own and had no owner. It is now stored in a slot owned by the let binding the stage result, by a top-level let whose value only passes the stage on, or, when no let owns it, released at the function's end when the function's result can hold neither the closure nor a view of the argument. The top-level owner's release skips an empty slot: a branch not taken crashed on it | The call-argument lowering's fresh borrowed argument path and the let ownership tracker; needs the stage-call result temp to identify the let's value. The top-level, function-end and empty-slot extensions are derived from the code (`Lowering.CurryStageCallResultOwner.cs`, `Lowering.FunctionCurryStageArgumentOwner.cs`) |
| `GRC_NO_LOOPKEPTSTAGECLOSUREOWNERSLOT` | Leak. The owner a back edge keeps for a loop parameter's stage closure (`GRC_NO_LOOPHANDEDSTAGECLOSUREOWNER`) goes into a slot of that parameter, released by a later back edge whose successors read nothing derived from the parameter and by exits that cannot return a derived value | Needs the back-edge keep of `GRC_NO_LOOPHANDEDSTAGECLOSUREOWNER` first; then a slot per closure parameter, the derived-name fixpoint over the loop body, and the release, keep or forget decision at the resolved back edge (`Lowering.LoopKeptStageClosureOwnerSlot.cs`) |
| `GRC_NO_RESULTSTAGEARGUMENTARENACOPY` | Leak. A curry stage call that is the function's own result handed its counted call result argument to the stage's arena environment, where no let and no caller could own it. The stage is handed an arena copy made in the window its environment is built in, and the counted original is released at once | Where the self-hosted lowering notes a curry stage argument owner, a stage call in result position of the lambda body (body, let bodies, branches and arms) passes an arena deep copy and drops the counted original; needs the shares-nothing arena copy helper and the result-position set per lambda (`Lowering.ResultStageArgumentArenaCopy.cs`) |
| `GRC_NO_BORROWEDSTAGECLOSUREREAD`, `GRC_NO_TUPLEPATTERNSTAGECLOSURE`, `GRC_NO_JOINEDCLOSURELITERALCOPY` | Leak. The stage-closure value rule (a stage closure returned out of a let is copied and the owner it read released behind the copy) now follows a let read through a borrow or a call of a generic identity, a field read of an arena tuple literal taken apart by a pattern, and a join or tuple element that is a closure literal whose normalizer copies every capture | The stage-closure value predicate that the let-result and result stage-closure ownership use (`Lowering.StageClosureResult.cs`); the borrowed read is derived from the code |
| `GRC_NO_LETBOUNDSTAGEINTERMEDIATERELEASE` | Leak. `let g = pair(xs) in g(2)(7)` left the closure `g(2)` built unreleased, since the intermediate stage release was asked of known functions only. When the let-bound stage rule hands that closure over owned, the call releases it once the final result is settled | Port note derived from the code: in the over-applied call of a let-bound stage (`Lowering.LetBoundStageIntermediateRelease.cs`) |

### Batch 15: tuples and results

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_POISONEDCAPTURINGRESULTPARTS` | Crash. In `mapg(mk)(range(3)([]))`, with mapg's summary poisoned by an unknown call, the fresh list argument was released with its strings while mk's arena closures in the result still read them (garbage or segfault, pre-existing). The release keeps the argument's parts when the callee's summary is poisoned and the result type may hold a function or an unresolved type; the result is owned first and the argument goes whole | The consumed-argument registration keeps parts for a poisoned callee whose result type holds a function or an unresolved type (`Lowering.PoisonedCapturingResultParts.cs`) |
| `GRC_NO_PROVISIONALWRAPPEDREQUEST`, `GRC_NO_RETIREDKEEPSTOREREMOVAL` | Leak, and a crash its first version caused. An unknown callee applied where its result type is still a variable made no request, so the fresh list in its arena cell was never released. The call passes a provisional request with its constant cleared, switched on when the type turns out to be one the caller takes whole, and retired otherwise. A retired request's keep must also lose its store of the call result: that second reader made a generic join over the call ask for an arena result of its own, copied into a region the caller reclaims (crash or garbage) | Port note derived from the code: both together, on top of the wrapped own-field hand-over (`Lowering.ProvisionalWrappedRequest.cs`) |
| `GRC_NO_WRAPPEDOWNFIELDHANDOVER`, `GRC_NO_WRAPPEDCELLREACHBYCONSTRUCTOR`, `GRC_NO_WRAPPEDSTRINGFIELDS` | Leak. The wrapped-result hand-over (mask bit 62) is widened: the wrapped field may be any resolved type whose release by type reaches every cell below it, a fresh-field slot of the callee's loop is a candidate when no back edge holds it, and a caller asks a known callee, or any callee it cannot name, when its result is a named type outside the contract. A kept slot is released behind the result when every kept constructor's heap fields are out of the result type's reach, and a string field is allowed beside the wrapped field | The three widenings sit in the whole-result hand-over and the tuple-parts request; the caller side reuses the handed-over closure result slot. The mask cell must not lie in an arena window restored before the mask is read: in the stage-1 binary this request crashed the link step until `GRC_NO_HANDOVERMASKSTACKCELL` (below). The constructor reach and the string field are derived from the code (`Lowering.WrappedOwnFieldHandOver.cs`, `Lowering.WholeResultHandOver.cs`) |
| `GRC_NO_CONTRACTRESULTKEPTTUPLEPARTS`, `GRC_NO_STRINGRESULTKEPTTUPLEPARTS` | Leak. A function whose result could hold a part withdrew a call's tuple-parts request until its return and forgot the kept slots, so the parts the callee handed over were never released (a forwarder `fwd n = drive(n)(empty)([])`, a string read out of a map the loop handed over). A result of the contract's types, or a string, holds its own references once returned, so the request stands and the kept parts are released behind it | Stage 1's mirror of the function-kept tuple parts settle, once ported, takes contract-typed and string results (`Lowering.FunctionKeptTupleParts.cs`) |
| `GRC_NO_NESTEDTUPLEOWNRESULT` | Leak. A call's nested tuple result (`((List(Str), List(Str)), Int)`) was not ownable before the consumed argument's release, so the argument was released spine-only and every head the result did not keep was lost. A tuple element whose elements are all ownable is now ownable | Stage 1's mirror of the own-result-before-argument-release test, if any, accepts such an element (`Lowering.NestedTupleOwnResult.cs`) |
| `GRC_NO_ARMCELLHEADTUPLECHAIN` | Leak. The hand-over of a tuple-headed result cell's pattern-owner duplicates to owned slots covered one cell over a variable or a call; a chain of such cells (`(name, name) :: (name, "z") :: keep(name)(aliases(rest))`) is copied whole by the result's copy, yet each tuple kept its duplicates. The walk now follows the chain to the call or variable | Port note derived from the code: extend the port of `GRC_NO_ARMCELLHEADTUPLECALLTAIL` along the cells' tail words (`Lowering.ArmCellHeadSlot.cs`) |
| `GRC_NO_COPIEDCONSELEMENTRELEASE`, `GRC_NO_COPIEDCONSCHAINRELEASE` | Leak. A counted tuple literal copying an element written as an arena cons (`(step(xs), i :: acc)`) retained the tail, and the arena cell's own pattern-owner retain was never released: one list cell per iteration. The retains held by the copied cell alone, and by every inner cell stored only as the tail of a copied cell, are released right behind the copy | The same release after the per-element normalization of a counted tuple literal, keyed on the pattern-owner duplicate set, following the tail through arena cells stored only as that tail (`Lowering.CopiedConsElementRelease.cs`) |

### Batch 15: lists

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_CALLRESULTCOUNTEDSUFFIX` | Time growth. The deep copy of a call's list result made without a run-time flag copied every cell, the shared counted suffix included, so a recursion appending onto its deeper result was quadratic (25,000 levels: 6.1 s, now 0.01 s). The copy stops at the first counted cell and links it, retained, as its tail | Port note derived from the code: the unflagged call-result list copy shares its counted suffix as the flagged one does (`Lowering.cs`) |
| `GRC_NO_FRESHCOUNTEDCHAINTAIL` | Leak. A counted cell built under a chain of arena cells (`(a, p) :: (a + "+", p) :: self(more)`) was retained again by the chain's copy, though its one reference was created for the arena cell storing it. The copy now takes that reference over | The cons-chain tail owned-slot walk of the join and pass-through normalization, with the same single-use test on the cell (`Lowering.ParameterPassthrough.cs`) |

### Batch 15: let-bound literals

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_LETBOUNDLITERALCALLRETAIN`, `GRC_NO_UNREADBRANCHLITERALRETAINS` | Leak. A list literal a loop binds with a let and reads once, as a call's argument, holds arena tuples whose retains of a non-string pattern part nothing released; they now go to that call's argument frame. A branch that never reads such a literal, beside a sibling holding the read, releases them as it begins | Port note derived from the code: on top of the port of `GRC_NO_LETBOUNDLITERALTUPLE` (`Lowering.LetBoundLiteralCallRetains.cs`) |
| `GRC_NO_CAPTUREDLETBOUNDLITERAL` | Leak. The let-bound literal rule (`GRC_NO_LETBOUNDLITERALTUPLE`) declined a literal a lambda of the body captures, keeping the duplicates its tuples took of a string pattern part (2 per iteration). The copies go into the arena there too: they live in the window the literal's tuples live in, and a closure leaving that window is copied with its environment | Port with `GRC_NO_LETBOUNDLITERALTUPLE`. Port note derived from the code (`Lowering.LetBoundLiteralTuple.cs`) |

### Batch 15: traits and evidence

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_ANNOTATEDDICTIONARYFUNCTIONLET` | Crash. `let h : Int -> (Int, Str) = pairUp`, with pairUp trait-constrained, stored the dictionary-taking function itself under a scheme with no constraint: a call of `h` passed its argument where the dictionary belongs (segfault, or ASH010 inside the scope), on every earlier build. The value is lowered as `given (x) -> pairUp(x)`, resolving the evidence at the annotated types | Wherever stage 1 lowers annotated lets of constrained functions; check that it does not have the same alias ABI copy (`Lowering.AnnotatedDictionaryFunctionLet.cs`) |
| `GRC_NO_DICTIONARYFUNCTIONVALUEREAD` | Crash. A constrained function stored in an annotated list, a record field or a constructor, or returned from an arm joined with an evidence application, was read as its dictionary-taking closure and later called as a plain closure (crash or garbage). A function-typed value read at a concrete type now applies its resolved evidence | Port note derived from the code: the value read of a constrained function in the dictionary value lowering (`Lowering.DictionaryValueRead.cs`) |
| `GRC_NO_EVIDENCEREADRESULTTYPE` | Crash. A constrained function returning another raw inside its result (`let quad x = (pairUp, x + x)`) stored the dictionary-taking closure: with two dictionaries of one trait no parameter was chosen, and the later call passed a plain argument as the dictionary (garbage or a crash, on main too). The innermost lambda's result type is walked along the body's literal shape and each read chooses its evidence with its part of that type | Wherever stage 1 lowers a reference to a constrained function inside another's result with two dictionaries of one trait; check whether it has only the sole-parameter fallback (`Lowering.EvidenceReadResultTypes.cs`) |
| `GRC_NO_STAGERELEASECLOSURERESULT` | Crash. `l(1)` on a dictionary entry returning a constrained local wrapped in `Some` released the stages right after the call, while the closure in the `Some`, an arena closure built over the last stage's captures, still read them (crash under poison). The stages are kept when the result type may hold a closure: a leak where there was a use after free | Stage 1's intermediate stage release for dictionary entries (`Lowering.StageReleaseClosureResult.cs`) |
| `GRC_NO_ANNOTATEDEVIDENCEVALUE` | Leak. The annotated let of a constrained function was an arena wrapper closure over the dictionary-taking one, which kept every owner the function captured alive for good. The value is now the evidence application at the annotated type, a counted closure in an owned slot; a scope storing a non-constant in a literal keeps the wrapper | Port with `GRC_NO_ANNOTATEDDICTIONARYFUNCTIONLET`. Port note derived from the code (`Lowering.AnnotatedDictionaryFunctionLet.cs`) |
| `GRC_NO_DICTIONARYFUNCTIONCAPTUREBORROW` | Leak. The arena closure of a let-bound constrained function borrowed a counted capture, and the arena-closure owner keep (`GRC_NO_ARENACLOSUREOWNERKEPT`) kept it for the program. When every borrower is an evidence application's counted closure and no read takes it without its evidence, the keep is skipped and the owner released with its let | Port note derived from the code: the exception in stage 1's counterpart of the owner keep (`Lowering.DictionaryFunctionCaptureBorrow.cs`) |
| `GRC_NO_EVIDENCEAGGREGATETHUNK` | Leak. The evidence-read closures of a constrained tuple or list literal value were owned by nobody once a caller read the value. The read asks with the tuple-parts request, each element asks its stage for the whole result and is marked handed over, and the caller keeps each closure element in an owned slot and reads the aggregate rebuilt over those slots | Port note derived from the code: the thunk side in the trait dictionary value transform, the caller side in the dictionary value read (`Lowering.EvidenceAggregateThunk.cs`) |
| `GRC_NO_EVIDENCECLOSURECAPTURENORMALIZER` | Leak. The counted copy a static-evidence application keeps in an owned slot is the function's own reference; a let bound to it and captured by an escaping closure shared it, declined, and the slot was never released. The capturing closure's copy now takes its own reference through a normalizer, so the slot is released behind it | Port note derived from the code: the capture normalizer for such a let (`Lowering.StaticEvidence.cs`) |
| `GRC_NO_TRAITOPERATORSTRINGARENARESULT` | Leak. A string operator left to its dictionary (`s + n` in a fold lambda, lowered through `Add(Str)`) got an owned counted concatenation that the lambda returned as an arena value, so one concatenation per application was never released. A `Str` operand now asks the method for the arena copy, as a named type or a type variable already did | Stage 1's trait operator result call asks a string result's method for the arena copy (`Lowering.Traits.cs`) |

### Batch 15: other

| Switch | What the rule does | Stage 1 |
| --- | --- | --- |
| `GRC_NO_SELFOWNERSHIPALIAS` | Hang. `let s = s` inside a function pointed the name's ownership alias at itself, and the next lookup never left the alias chain: the compiler hung. The rebinding is now the same owner | Port note derived from the code: check whether stage 1's ownership alias lookup can loop on a self-rebinding (`Lowering.Ownership.cs`) |
| `GRC_NO_ADTDROPLIVECONSTRUCTOR` | Crash. The last route of the counted variant drop read the first constructor's fields from any cell, so for a type with a function field a cell of another constructor was released as the first one (a list released as a closure, a closure walked as a list: segfault once the wrapped own-field hand-over kept such cells). A type with more than one constructor, any of which owns a heap child, now goes through the synthesized dropper that switches on the tag | Port note derived from the code: check that stage 1's variant droppers switch on the tag for every multi-constructor type, function fields included (`Lowering.Ownership.cs`) |

### Batch 15: no port needed

- `GRC_NO_HANDOVERMASKSTACKCELL` (`Lowering.HandOverMaskCell.cs`): a call asking its callee to
  hand a result over allocates a mask word and reads it after the call. Stage 0 allocated it in
  an arena window that was restored and reclaimed before the read, so the stage-1 binary faulted at
  the link step of every large compile. The fix is to stage 0's own code generation (the word
  becomes a frame allocation); stage 1 has no hand-over request yet. Its port of
  `GRC_NO_WRAPPEDOWNFIELDHANDOVER` must place the mask word the same way.
- The compiler memory of repeated lowerings (commits `29a0a120`, `6a93de3b`, no switch): the C#
  compiler kept the first lowering's program and state reachable while further lowerings and the
  backend ran. Peak memory compiling the frontend package fell from about 1.8 GB to 1.3 GB with
  byte-identical output. It concerns the C# process only.

### Written, not merged

Rules that exist outside `435a6646`. None of them is part of the port until it is merged.

| Switch | What the rule does | Where it is |
| --- | --- | --- |
| `GRC_NO_ARENASUCCESSORCELLCOPY` | An arena successor closure stores an arena deep copy of the let cell it captures | `fix/r41-s0-succcapture`, a patch set aside: quadratic when the cell holds a parameter that persists |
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
