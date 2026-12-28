# Compiler Architecture

This document describes the internal architecture of the Ashes compiler,
covering the compilation pipeline, project structure, backend design,
intermediate representation, memory model, and linking strategy.

---

## Compilation Pipeline

Source code flows through four major phases before producing a native
executable:

```mermaid
flowchart LR
    A[".ash source"] --> B["Lexer"]
    B --> C["Token stream"]
    C --> D["Parser"]
    D --> E["AST"]
    E --> F["Binder / Resolver\n+ Type Inference"]
    F --> G["Typed AST"]
    G --> H["Lowering"]
    H --> I["IR"]
    I --> J["LLVM Codegen"]
    J --> K["LLVM IR"]
    K --> L["Object code\n(.o / .obj)"]
    L --> M["Linker"]
    M --> N["Native executable\n(ELF / PE)"]
```

| Phase | Project | Key class | Output |
|-------|---------|-----------|--------|
| Tokenization | Ashes.Frontend | `Lexer` | Token stream |
| Parsing | Ashes.Frontend | `Parser` | `Ast` nodes |
| Binding, inference & lowering | Ashes.Semantics | `Lowering` | `IrProgram` |
| Code generation | Ashes.Backend | `LlvmCodegen` | LLVM IR → object file |
| Linking | Ashes.Backend | `LlvmImageLinker` | Native executable bytes |

Each pipeline project's public surface is documented directly from its `///` XML doc comments in
the [Frontend](api/frontend.md), [Semantics](api/semantics.md), [Backend](api/backend.md), and
[Formatter](api/formatter.md) API references.

The self-hosted lexer keeps its ASCII fast paths and UTF-8 byte spans. Its non-ASCII letter,
identifier-continuation and whitespace predicates are generated pure-Ashes integer comparisons
in `UnicodeClassification.ash`, preserving the three fixed regex patterns from the pinned PCRE2
payload. `scripts/selfhost-dev/generate-lexer-unicode.sh` regenerates or verifies that source;
`selfhost/tests/lexer-unicode-classification` compares all Unicode code points against the payload.
Generation is a development step, not part of compiling with the self-hosted compiler.

---

## Project Dependency Graph

The repository is split into ten .NET projects with strict dependency
rules:

```mermaid
graph TD
    Frontend["Ashes.Frontend\n(Lexer, Parser, AST)"]
    Semantics["Ashes.Semantics\n(Binding, Type Inference, IR)"]
    Backend["Ashes.Backend\n(LLVM Codegen, Linker)"]
    Formatter["Ashes.Formatter\n(Canonical Formatting)"]
    TestRunner["Ashes.TestRunner\n(E2E .ash Tests)"]
    Lsp["Ashes.Lsp\n(Language Server)"]
    Dap["Ashes.Dap\n(Debug Adapter Protocol Server)"]
    Cli["Ashes.Cli\n(CLI Orchestration)"]
    Tests["Ashes.Tests\n(Compiler Tests)"]
    LspTests["Ashes.Lsp.Tests\n(LSP Tests)"]

    Semantics --> Frontend
    Backend --> Semantics
    Formatter --> Frontend
    TestRunner --> Backend
    TestRunner --> Formatter
    Lsp --> Frontend
    Lsp --> Semantics
    Lsp --> Formatter
    Cli --> Frontend
    Cli --> Semantics
    Cli --> Backend
    Cli --> Formatter
    Cli --> TestRunner
    Tests --> Frontend
    Tests --> Semantics
    Tests --> Backend
    Tests --> Dap
    Tests --> Lsp
    Tests --> TestRunner
    LspTests --> Lsp
```

**Key rules:**

- **Frontend** has zero internal dependencies.
- **Semantics** depends only on Frontend.
- **Backend** depends only on Semantics (transitively Frontend).
- **Formatter** depends only on Frontend — it never touches Semantics or Backend.
- **Lsp** must **not** depend on Backend.
- **Dap** currently has zero internal compiler dependencies and remains a standalone tooling process.
- **Cli** is the only orchestration project that wires all phases together.

---

## Tooling Servers

Ashes exposes two editor-facing servers alongside the compiler and CLI:

| Project | Protocol | Responsibility |
|---------|----------|----------------|
| Ashes.Lsp | Language Server Protocol | Syntax highlighting, diagnostics, completions, hovers, formatting |
| Ashes.Dap | Debug Adapter Protocol | Launching debug sessions, translating IDE debug requests to native debugger commands, surfacing runtime state |

`Ashes.Lsp` is a consumer of compiler phases: it requests parsing,
binding, and formatting services from the compiler projects and converts
the results into LSP responses.

`Ashes.Dap` is intentionally outside the compiler pipeline. It does not
parse or type-check `.ash` code; instead it brokers DAP traffic between
the IDE and a native debugger backend such as GDB or LLDB, operating on
already-compiled binaries and their debug information.

---

## Package manager

Ashes has **no separate compilation and no binary artifacts**: `ProjectSupport.BuildCompilationPlan`
resolves imports across directories and stitches every module into one source string that is
type-inferred and lowered as a unit (a generic function's body is lowered once and shared by every use; the copies at concrete types described under [Memory Model](#memory-model) are the exception). Three consequences shape the whole package model:

Before stitching, each source module's optional explicit export interface is validated and converted
to one shared value/type/constructor/submodule surface. The stitcher uses that surface for whole-module
imports, selectors, aliases, and constructor qualification; the LSP reads the same source interface
for completion and definition lookup. Hidden declarations remain in the stitched unit for internal
calls, while their compiler names are private to prevent the global combined source from exposing them.

- **A package is a source tree** — nothing to build or version by ABI. The global cache is
  content-addressed *source*; "installing" a cached package makes its roots visible to resolution rather
  than compiling it (so a cached `ashes add` is instant).
- **One version per package per build** — two versions would stitch into the same namespace and collide,
  so a version conflict is an error, not duplicate-and-isolate. This removes npm-style diamond
  duplication by construction.
- **The compiler is never the solver** — resolution happens in the CLI at `restore` time and produces a
  deterministic set of source roots that the compiler, LSP, and test runner all consume through
  `LoadProject`. `ResolveImport` never learns about registries, versions, or archives.

Dependencies are declared in `ashes.json` (see the projects guide) and imported under a namespace (the
`namespace` field, else the PascalCase of the package name). A **path** dependency resolves live from
disk; a **registry** dependency resolves through the registry into the lock and cache. Both are
transitive — a dependency's own dependencies are pulled, diamond-deduplicated, and a cycle is `ASH035` —
and the namespace discipline (`ASH028` / `ASH029`) is enforced across the whole resolved set.

**Resolution** is the Cargo model: SemVer constraints, the highest version satisfying all constraints
across the transitive graph, unified to one version per package, pinned in the selected project's lock
file. A first resolve pins the newest compatible version; later publishes do not change the build until
an explicit update. An empty intersection is a typed conflict (`ASH032`). The single-version world makes
this simpler than npm/Cargo (no multi-version isolation to attempt); unlike Go's MVS it selects
newest-compatible rather than lowest.

**Lock file** — a generated, committed file holding the resolved graph so every front end consumes an
identical root set. Its base name follows the selected manifest: `ashes.json` uses `ashes.lock`, while
`ashes-test.json` uses `ashes-test.lock`. `restore` writes it; `build` / `run` / `test` read it
(auto-restoring a missing or stale lock); `restore --frozen` fails if resolution would change it, and
`--offline` trusts it and only verifies the cache. Each entry records the package's namespace, version,
source (`registry+<url>` or `git+<url>`), and `ash1:` hash.

**Cache** — content-addressed source under `$XDG_CACHE_HOME/ashes` (`cache/pkg/<ns>/<version>/<hash>/…`),
shared across projects, deduplicated, and safe under concurrent CI. The compiler and the CLI compute cache
paths the same way (`ProjectSupport.CachePathFor`), so the compiler reads exactly what `restore` wrote;
cached content is verified against the lock's hash (`ASH034`) before use.

### The `ash1:` content hash

The integrity value is a hash of the **source tree**, not of any archive, so it is identical however the
source was fetched. Over the set of packaged files:

1. Each file is a `(path, bytes)` pair, `path` package-root-relative with `/` separators (no leading
   `./`, no backslashes).
2. Emit the line `"<sha256-hex-of-bytes>  <path>\n"` (two spaces, LF) per file.
3. Sort the lines by `path` (ordinal).
4. Concatenate, SHA-256 the result, hex-encode it lowercase, and prefix `ash1:`.

Directory entries, symlinks, and file modes are excluded — only paths and contents contribute. The
registry recomputes this at publish and rejects a mismatch against the client's declared value; the client
re-verifies every download and cache read. The CLI (`SourceHasher`) and server (`ContentHash`) implement
it independently, locked to agreement by a pinned test vector.

The command surface (`add` / `remove` / `restore` / `tree` / `why`, and the registry verbs) is in the CLI
reference; the manifest shape and namespace discipline are in the projects guide.

---

## Package registry

`Ashes.Registry` is the reference package registry: a standalone ASP.NET Core (.NET 10) minimal-API server
that stores and serves Ashes packages. It lives in the compiler solution for build/test/format but deploys
on its own lifecycle, and is a strict downstream consumer of `Ashes.Frontend`/`Ashes.Semantics` for
publish-time validation — no compiler phase depends on it. Packages are **source**: a published version's
blob is the gzip source tarball, content-addressed by the `ash1:` hash of its uncompressed file tree, so
identical trees deduplicate and a download verifies by re-hashing regardless of transport.

**HTTP API (`/api/v1`).** Read endpoints are unauthenticated and cacheable; writes take a bearer token.

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/healthz`, `/api/v1/index` | Liveness; registry info + effective limits |
| GET | `/api/v1/packages`, `/api/v1/search?q=` | Browse (paginated); search (FTS5-ranked) |
| GET | `/api/v1/packages/{ns}`, `/api/v1/packages/{ns}/{version}` | Package metadata + versions; one version |
| GET | `/api/v1/packages/{ns}/{version}/source` | Download the source tarball (`application/gzip`) |
| GET | `/api/v1/packages/{ns}/{version}/readme` | Extract the root README as Markdown, or `204` when absent |
| POST | `/api/v1/tokens` | Mint an API token |
| PUT | `/api/v1/packages/{ns}/{version}` | Publish (multipart: `metadata` JSON + `source` tarball) |
| POST | `/api/v1/packages/{ns}/{version}/yank`, `/unyank` | Yank / reverse a yank (owner-only) |
| GET/POST/DELETE | `/api/v1/packages/{ns}/owners` | List / add / remove co-owners (owner-only) |

Errors use a uniform envelope `{ "error": { "code", "message" } }` with stable codes: `not_found`,
`unauthorized`, `namespace_owned_by_another`, `version_exists`, `version_yanked`, `limit_exceeded`,
`namespace_lint`, `invalid_version`, `hash_mismatch`. The generated OpenAPI document and its Scalar
reference are mapped in the Development environment only.

**Web UI.** `Ashes.Registry/Web` is a Vue 3 / TypeScript single-page application built by Vite. The
registry project runs its locked `pnpm` build automatically, publishes the generated assets under
`wwwroot`, and serves them from the same ASP.NET Core host. Non-API paths fall back to the SPA entry
point, so package URLs are directly shareable while `/api/v1`, `/healthz`, and development-only API
documentation remain ordinary server routes. The SPA consumes only the public API rather than reaching
into EF storage. It provides package search/browse, version selection, README rendering, capability and
dependency inspection, source downloads, and the copyable `ashes add <namespace>` command. Published
Markdown is sanitized in the client before insertion; embedded images and active HTML are removed.

**Publish pipeline.** `PUT` runs an ordered pipeline that writes nothing until every stage passes:
authenticate → unpack the tarball under the per-file/total/count and decompressed-ceiling limits and the
source-only content allowlist → authorize the namespace (the first publish claims it, later versions
require ownership) → validate SemVer and immutability (a differing hash for an existing version is
`version_exists`; an identical re-publish is an idempotent no-op) → namespace lint → compute the `ash1:`
hash server-side and verify it against the client's declared value → extract the public capability rows →
store the blob, then the package (owner claim), then the version.

**Capability audit.** The namespace lint and capability extraction reuse the compiler front end behind
`IManifestValidator` / `ICapabilityExtractor`. The default extractor parses and lowers the uploaded source
— stitching multi-module packages through the project loader when an `ashes.json` is present — and reads
the inferred `needs {...}` rows off the exported bindings via `Lowering.PublicApiCapabilities()`, so the
audit reflects real inference rather than a heuristic scan. It is best-effort: a compiler failure yields
no capabilities instead of blocking the publish.

**Storage** sits behind narrow interfaces (`IBlobStore`, `IMetadataStore`, `ISearchIndex`, `IAccountStore`)
so the reference filesystem/SQLite implementation can be swapped for object storage / PostgreSQL at scale:

- Content-addressed **blobs** on the filesystem (`data/blobs/<kk>/<hash>`), written atomically and deduplicated.
- **Metadata, accounts, and tokens** in SQLite via EF Core migrations. The database is configured by
  `ConnectionStrings:Registry` (defaulting under the `--data` directory) and swaps to PostgreSQL by provider.
- **Search** is a SQLite FTS5 index over namespace/description/keywords, kept in sync by triggers; queries
  select candidates by prefix-token match and rank name-first (exact > prefix > description, downloads tie-break).

Token secrets are random 256-bit values, shown once and stored only as SHA-256 hashes. `POST
/api/v1/tokens` open self-registration is a self-host convenience gated by `Registry:AllowOpenRegistration`
(default on); a public instance turns it off and provisions tokens out of band. The client verbs
(`login`, `publish`, `yank`, `search`, `info`) are covered in the CLI reference.

---

## Backend Architecture

The backend converts IR into a native executable through LLVM:

The self-hosted backend carries floating-point temporaries as their raw `f64` bits in an
`i64` word. `IntToFloat` uses signed integer-to-float conversion before packing that word;
`FloatToInt` unpacks it before LLVM's signed conversion, matching stage 0. `RuneFromInt`
checks the Unicode scalar bounds and excludes surrogates, then constructs `Some` or `None`
using the instruction's existing arena/RC placement flag.

```mermaid
flowchart TD
    Factory["BackendFactory.Create(targetId)"]
    Linux["LinuxX64LlvmBackend"]
    LinuxArm64["LinuxArm64LlvmBackend"]
    Windows["WindowsX64LlvmBackend"]
    WindowsArm64["WindowsArm64LlvmBackend"]
    Codegen["LlvmCodegen.Compile()"]
    Setup["LlvmTargetSetup\n(LLVM context, module, builder)"]
    LLVMIR["LLVM IR module"]
    ObjLinux[".o  (ELF relocatable)"]
    ObjLinuxArm64[".o  (ELF relocatable, AArch64)"]
    ObjWindows[".obj  (COFF relocatable)"]
    ObjWindowsArm64[".obj  (COFF relocatable, AArch64)"]
    LinkerLinux["LlvmImageLinker\n.LinkLinuxExecutable()"]
    LinkerLinuxArm64["LlvmImageLinker\n.LinkLinuxArm64Executable()"]
    LinkerWindows["LlvmImageLinker\n.LinkWindowsExecutable()"]
    LinkerWindowsArm64["LlvmImageLinker\n.LinkWindowsArm64Executable()"]
    ElfWriter["Hand-rolled\nELF64 writer (x86-64)"]
    ElfArm64Writer["Hand-rolled\nELF64 writer (AArch64)"]
    PeWriter["Hand-rolled\nPE32+ writer"]
    PeArm64Writer["Hand-rolled\nPE32+ writer (AArch64)"]
    ELF["ELF64 executable"]
    ELFArm64["ELF64 executable (AArch64)"]
    PE["PE32+ executable"]
    PEArm64["PE32+ executable (AArch64)"]

    Factory -->|"linux-x64"| Linux
    Factory -->|"linux-arm64"| LinuxArm64
    Factory -->|"win-x64"| Windows
    Factory -->|"win-arm64"| WindowsArm64
    WindowsArm64 --> Codegen
    Linux --> Codegen
    LinuxArm64 --> Codegen
    Windows --> Codegen
    Codegen --> Setup
    Codegen --> LLVMIR
    LLVMIR -->|Linux x64| ObjLinux
    LLVMIR -->|Linux ARM64| ObjLinuxArm64
    LLVMIR -->|Windows| ObjWindows
    ObjLinux --> LinkerLinux
    ObjLinuxArm64 --> LinkerLinuxArm64
    ObjWindows --> LinkerWindows
    LinkerLinux --> ElfWriter --> ELF
    LinkerLinuxArm64 --> ElfArm64Writer --> ELFArm64
    LinkerWindows --> PeWriter --> PE
```

All backends implement `IBackend` and delegate to the same
`LlvmCodegen.Compile()` entry point, which branches internally based on
the target ID.

### Parallel code generation

A large program is split into several LLVM modules that are optimized and turned into
object code on separate threads, merged into one relocatable object, and linked as usual. The
partition count depends only
on the program's size (one partition per 1024 lifted functions, at most 16), so the image is
reproducible across machines; `ASHES_LLVM_JOBS` overrides it, `1` keeps a single module, and
debug builds always use a single module. Each partition is its own LLVM context and module: it
declares every lifted function but defines only the contiguous, instruction-count-balanced range
it owns, only partition 0 defines the entry function, and the runtime helper functions are
defined in every module so they still inline. The globals partition 0 defines (the arena cursors,
the capability handler slots, the string literals its functions use) are exported from it and
replaced by external declarations in the other partitions, so every object shares one set of
runtime state; a literal only a later partition uses stays that partition's own, and the
libc-named helpers every module defines (`memcpy`, `memset`, `memcmp`, `bcmp`, `strlen`) are weak
definitions outside partition 0. The vendored bitcode payloads are linked into partition 0
alone. The partitions' objects are then merged into one ELF relocatable object the way `ld -r`
does (`ElfRelocatableObjects`): sections of the same name are concatenated at their alignment
(`.text`, the `.rodata*` constant pools, `.bss`, and the arm64 `.tbss` arena cursors alike),
every symbol is rebased into the merged section it lands in, section symbols collapse to one per
merged section with the relocation addends adjusted, an undefined global in one object resolves
to the definition another provides, and relocations keep their types, so the merge is the same
for both architectures. The merged object then goes through the target's ordinary single-object
linker. The Windows targets merge the same way into one COFF relocatable object
(`CoffRelocatableObjects`) for the single-object PE linker: sections with the same name and
flags are concatenated at their alignment, a COMDAT several objects carry (the weak helper
definitions and LLVM's `__xmm@`/`__real@` constant sections) is kept once, a relocation against
an input section symbol is redirected to a static marker symbol at that section's offset so the
relocated bytes and the relocation types stay untouched, an external symbol several objects
define outside a COMDAT keeps the first definition external and demotes the later copies to
static, and a section past 0xFFFF relocations uses the `IMAGE_SCN_LNK_NRELOC_OVFL` form.
`ASHES_DUMP_OBJECTS=<dir>` writes the partition objects and the merged object into that
directory.

The self-hosted compiler (`ProgramPartitions`, `PartitionedObjects` and `PartitionProcesses` in
the self-hosted backend) uses the same plan with the same default: `ASHES_LLVM_JOBS` unset,
empty or `auto` sizes it from the program, a number fixes it, and `1` keeps a single module, so
every program below 2048 lifted functions, which includes every test-sized program, takes the
single-module path. It targets linux-x64 only and has no debug or optimization-level options, so
every build it makes is eligible. Rather than threads, it optimizes and emits the partitions in
child processes forked from the compiler (`fork` through glibc), each writing its object under
`<TMPDIR or /tmp>/ashes-partitions-<pid>`; `ASHES_LLVM_PROCESSES` bounds how many run at once
(default 6, at most the online processors and the partition count; `1` builds the partitions one
after another in the compiling process). Each child works on the module the in-process path
would and the parent merges the objects in partition order, so the image depends on the plan
alone, never on the process count, the host's processor count or timing. The children end with
the compiler (`PR_SET_PDEATHSIG`), a watchdog process outside the compiler's process group
removes the directory when the compiler is interrupted or terminated first, and a temporary
directory that cannot be created falls back to the in-process path, which gives the same image.

### External dependencies

| Dependency | Source | Purpose |
|------------|--------|---------|
| libLLVM (native) | Downloaded via `scripts/download-llvm-native.sh` at the exact version `<LlvmVersion>` in `Directory.Build.props` | LLVM C API (`libLLVM.so` / `libLLVM.dll`) |
| Mbed TLS (bitcode) | Vendored under `runtimes/` (refreshed via `scripts/download-mbedtls.sh`) | TLS runtime for `Ashes.Net.Http` / `Ashes.Net.Tls` (`libmbedtls.bc`), linked into programs that use it |
| openlibm (bitcode) | Vendored under `runtimes/` (refreshed via `scripts/download-openlibm.sh`) | Transcendental math for `Ashes.Number.Math` Layer 2 (`libopenlibm.bc`), linked into programs that use it |
| PCRE2 (bitcode) | Vendored under `runtimes/` (refreshed via `scripts/download-pcre2.sh`) | Regular-expression engine for `Ashes.Text.Regex` (`libpcre2.bc`, 8-bit + Unicode, JIT off), linked into programs that use it |

The compiler talks to LLVM through a thin P/Invoke interop layer
(`Ashes.Backend/Llvm/Interop/LlvmApi.cs`) — no managed wrapper packages
are used.

The compiler loads LLVM from one place only: `libLLVM.so` (Linux) or `libLLVM.dll` (Windows)
beside its own executable (`AppContext.BaseDirectory`), where the build, `dotnet publish` and the
release bundles put it. `LlvmLibraryResolver` (`Ashes.Backend/Llvm/Interop/`) is registered as the
backend assembly's import resolver before the first call into LLVM, so the runtime's default
probing, which ends in the operating system's own search and would take `/usr/lib/libLLVM.so` or
whatever `LD_LIBRARY_PATH` or `PATH` offers, is never consulted. For a single-file application
the directories its bundled native libraries are extracted to count as part of the deployment
too. A missing library is a `DllNotFoundException` naming the expected path and
`bash scripts/download-llvm-native.sh`. When the library is loaded its `LLVMGetVersion` is
compared with `<LlvmVersion>`, stamped into the backend assembly as `LlvmVersion` metadata; a
library of any other version is refused with both versions named. The self-hosted compiler makes
the same refusal at start-up (`AshesCompiler.Backend.LlvmRuntime`, see
[SELF_HOSTING.md](../future/SELF_HOSTING.md)).

#### Updating native runtime libraries

The native payloads live in `runtimes/{linux-x64,linux-arm64,win-x64,win-arm64}/`
and are provisioned for build/publish with the following scripts:

| Dependency | Linux / WSL | Windows (run from WSL) |
|------------|-------------|------------------------|
| libLLVM | `./scripts/download-llvm-native.sh` (host arch), `--linux-x64` / `--linux-arm64`, or `--all` | `./scripts/download-llvm-native.sh --win-x64` / `--win-arm64`, or `--all` |
| Mbed TLS | `./scripts/download-mbedtls.sh` (host arch) or `./scripts/download-mbedtls.sh --all` | `./scripts/download-mbedtls.sh --all` (all targets build on one host with clang) |
| openlibm | `./scripts/download-openlibm.sh` (host arch) or `./scripts/download-openlibm.sh --all` | `./scripts/download-openlibm.sh --all` (all targets build on one host with clang) |
| PCRE2 | `./scripts/download-pcre2.sh` (host arch) or `./scripts/download-pcre2.sh --all` | `./scripts/download-pcre2.sh --all` (all targets build on one host with clang) |

`Ashes.Backend.csproj` validates that the expected LLVM library and
Mbed TLS payload exist for the active RID. LLVM is copied into the
build output root, while `libmbedtls.bc` and `mbedtls.version` are
copied under `runtimes/<rid>/`; `Directory.Build.targets` reapplies the
RID-specific copies during `dotnet publish`.

libLLVM is not committed. Its version is `<LlvmVersion>` in `Directory.Build.props`, the same on
all four host RIDs, and `scripts/download-llvm-native.sh` holds the sources of exactly that
version: each archive by URL and sha256, checked after the download. The Linux libraries are
Debian's `libllvm23` taken from `snapshot.debian.org` (apt.llvm.org keeps only the newest build of
a major, and the upstream Linux release ships no `libLLVM.so`); the Windows libraries are
`LLVM-C.dll` from the upstream release. `libLLVM.so`'s own shared-library dependencies are
vendored beside it with an `$ORIGIN` RUNPATH. The script writes `runtimes/<rid>/llvm.version`, and
the build fails when that marker is missing or differs from `<LlvmVersion>`. To change the
version, change `<LlvmVersion>`, replace the LLVM rows of the script's sources table, and
re-provision every checkout.

The Mbed TLS `libmbedtls.bc` payloads are committed to the repository.
Re-run `scripts/download-mbedtls.sh` only when updating `MbedTlsVersion`
or refreshing the vendored bitcode. See *Async & TLS runtime model* below.

The openlibm `libopenlibm.bc` payloads are likewise committed. Re-run
`scripts/download-openlibm.sh` only when updating `OpenlibmVersion` in
`Directory.Build.props` or refreshing the vendored bitcode. Because bitcode is
produced by the clang frontend, every target's payload builds on one host with
clang alone (no cross toolchain). See *Math runtime model* below.

The PCRE2 `libpcre2.bc` payloads (backing `Ashes.Text.Regex`) are committed and provisioned the same
way. Re-run `scripts/download-pcre2.sh` only when updating `Pcre2Version` in
`Directory.Build.props`. The script compiles the 8-bit PCRE2 library (Unicode on, JIT off) from
source to per-target bitcode, then `internalize` + `globaldce` strips everything unreachable from
the exposed API down to a minimal external surface: `malloc`/`free` (routed to an emitted bump
region) and `memcpy`/`memset`/`memcmp`/`strlen` (backend builtins), plus `memchr` (a libc import on
Linux). The Windows payload is compiled with the `windows-gnu` triple — PCRE2's exposed functions
pass more than four arguments, so it needs the Microsoft x64 calling convention — using vendored
declaration-only stub headers plus a small `memchr`/`strchr`/ctype shim, so no MinGW sysroot is
required. The bump region is scratch only: every compile, match and substitute saves its cursor and
restores it afterwards. A compiled pattern with the default character tables is relocatable
(`pcre2_code_copy` is a `memcpy`), so `compileRaw` copies the pattern's one block (its size is the
`blocksize` field of `pcre2_real_code`) into a `Bytes` value before the restore. A `Regex` holds that
value, which the ordinary droppers, arena resets and copy-outs handle like any other bytes; an invalid
pattern yields empty bytes (`GRC_NO_REGEXCODEVALUE` keeps the block in the region instead, never
reclaimed). The payload is linked into a program only when it uses `Ashes.Text.Regex`
(gated on the regex IR intrinsics), after the program's own optimization passes.

To bump the LLVM version, change `<LlvmVersion>` and the download script's sources table as
described above; the interop layer needs no change while the LLVM C API entry points it binds
stay stable. For Mbed TLS, update `MbedTlsVersion` in
`Directory.Build.props` and re-run `scripts/download-mbedtls.sh` to
provision matching payloads.

### Async & TLS runtime model

Networking (TCP/HTTP) and TLS are **async-only**: the `Ashes.Net.Http` / `Ashes.Net.Tcp`
/ `Ashes.Net.Tls` APIs return `Task(E, A)` and are consumed via `await` /
`Ashes.Task.run` (the `Task` type is the enforcement — misuse is an ordinary type
error). Under the hood these lower to **non-blocking leaf tasks** driven by the
coroutine/state-machine machinery (`StateMachineTransform.cs` + the LLVM task
runner): each leaf task carries wait metadata and steps incrementally, returning
*pending* on would-block and resuming on readiness — via `epoll` on Linux and
`WSAPoll` on Windows. Networking crosses a per-module runtime ABI (`ashes_tcp_*`,
`ashes_http_*`, `ashes_step_*_task` symbols) rather than calling backend helpers at
each instruction site.

#### The run-queue scheduler

Every async program, on every target, runs on a **flat run-queue scheduler**
(`ashes_scheduler_run`): tasks link into an intrusive FIFO through a `ReadyNext`
header slot, and the loop pops a task, steps it once, and routes the outcome —
*completed* delivers the result to the task's `Waiter` (the task suspended on it)
and re-enqueues that waiter; *suspended* enqueues the freshly awaited sub-task and
parks the awaiter; a *pending leaf* moves to a parked list. `await` therefore
**parks instead of blocking**: no C-stack recursion, and any number of tasks
interleave fairly on one thread (concurrency, not parallelism). When the ready
queue drains and the main task is incomplete, an **aggregate wait** blocks until
the earliest timer deadline or, when socket/TLS/HTTP leaves are parked, on socket
readiness — an `epoll_wait` on a persistent epoll set on Linux, or one `WSAPoll`
over a pollfd array rebuilt from the parked list on Windows — then re-queues the
parked leaves. A registration in the epoll set outlives the wait it was made for, and
readiness is a level, so an event of a socket no parked leaf asked for in this wait
takes the socket out of the set (`ashes_epoll_wait`): left in, a peer that hung up
while its handler slept ended every wait at once, which kept a core busy and, each
wait taking less than a millisecond, never let the handler's timer run out.
`Ashes.Task.all` / `race` are **parking composite tasks**: children carry the
composite as their `Waiter`, each completion decrements the composite's counter
(`all`) or delivers the first result (`race`), and the composite completes to its
own waiter — a handler blocked in `all` never serializes its peers. A completion
is delivered only to a waiter that is still waiting: a waiter that is itself
complete (a race that resolved and finished, a cancelled loser whose awaited
sub-task is found complete afterwards) is skipped. Delivering to it replaced the
race's result with the cancelled loser's `Ok(0)` and enqueued the race again, so
a race won at once by a task behind a parked one returned 0, and three such
tasks spun forever (`GRC_NO_COMPLETEDWAITERSKIP=1`, read by the backend at
compile time, restores that).
`Ashes.Task.fork` puts its child on the ready queue at once and marks it
(`SchedulerFlagForked` in the flag word). A task that later waits for a marked
child that has not completed (`join`, also as an element of `all` or `race`)
only becomes its waiter; the child is not queued a second time. Queued twice,
it was stepped before what it awaited had finished, so the join returned 0 or
the program crashed (`GRC_NO_FORKEDCHILDQUEUEDONCE=1` restores that). A sleep
task zeroes its scheduler fields like every other task, since its memory may be
a reused arena range holding another task's flags.
`Ashes.Task.spawn` enqueues a detached task with a **private region**
(`ArenaOwner` = itself): each scheduler step installs the owning task's arena
cursor as the global bump allocator and writes it back after, sub-tasks inherit
the awaiter's owner (zero-copy awaits), and a spawned root's arena is reaped when
it completes — a server handling many connections does not grow without bound.
The task outlives the memory it was made in, so `spawn` makes it independent
before it returns (`Lowering.DetachedTask.cs`, `LlvmCodegenExpressions.DetachedTask.cs`).
With the private region installed, the frame dropper is called with the request 1
(0 releases the frame, a pointer relinquishes a socket): every captured word the frame
does not own is retained if counted and copied into counted form otherwise, and the
reference lies in an extra word behind the frame that the ordinary teardown releases.
A value the task's result can hold a part of is copied into the region instead, since
an awaiting task reads the result behind the teardown. A task inside the task (a
scope's parent, the children of `all` and `race`, a captured task) is copied with its
frame, and an operation's arena text with the operation. `GRC_NO_DETACHEDCAPTURES=1`
copies the frame alone. A detached task runs on the thread of its scheduler, so the
counts are the ordinary ones.

#### Async tail-recursive loops

A `let recursive` helper defined **inside an async body whose own body awaits**
(the accept loop of a server, a connection read loop) compiles to **one looping
coroutine**, not a closure of nested blocking runs: the helper becomes a
task-returning closure around a *transparent* coroutine (its result slot holds
the body's raw value, no `Ok`-wrap), saturated call sites await the task
implicitly (so the call keeps the helper body's source-level type), and a
saturated **self tail call restarts the coroutine in place** — new arguments are
stored into the parameter locals and control jumps to a restart label at the body
start. The loop lives in a single task frame (no per-iteration task allocation,
no waiter chain), and its awaits are ordinary suspend points on the enclosing
run. `StateMachineTransform` detects the restart back-edge and switches to
loop-aware liveness for locals (every written-and-read local is saved/restored at
every suspend), since positional before/after analysis is unsound across a
backward jump. Awaits inside *nested plain lambdas* still lower to a blocking
`RunTask` — only the helper's own coroutine scope suspends.

The loop's task has **no task group of its own**: the end of a group reads its
parent's result as a `Result`, and the loop's is a bare value. An activation gets a
scope composite when its body forks, defines a loop that forks, or calls one
(`Lowering.TaskForks.cs`), and `fork` finds that composite by walking the waiters
up from the running task, marking every task on the way as interleaved
(`GRC_NO_LOOPFORKSCOPE=1` gives the loop its own group back). The child outlives
the round and the loop, which release their parameters and names, so `fork` asks the
child's frame to take its captures as its own, as `spawn` does; the frame stays where
it is, and a child forked before is only registered again. The result of a task that was
complete before the fork is copied into the arena at the fork, where its type is known.
A fork also makes the scope watermarks saved before it stale, like
an await: child and join node are allocated above them. The join node is built
in the persistent to-space beside the task structs, so it survives the round's
arena reclaim even when the activation is abandoned mid-run — a race loser, a
spawn never joined — and its scope-close walk never releases it.

The restart back-edge also carries a **per-iteration region reset** (the same
watermark and explicitly classified compaction machinery as region-managed synchronous TCO loops), so a long-lived loop —
an HTTP keep-alive connection serving thousands of requests — reclaims each
iteration's allocations instead of growing its arena per request. Loop-invariant
and scalar arguments take the plain reset (flat memory); fresh heap-typed
arguments are copied out to the watermark (the loop retains only the live
loop-carried state per iteration). Where the arguments cannot all be copied out
as scalars — a closure parameter, a tuple or record holding text — the back edge
normalizes each non-scalar argument onto the RC heap before the entry watermark
is restored, reclaims the abandoned chunks, and releases the replaced
argument's reference-counted contents (`GRC_NO_ASYNCCOROUTINEBACKEDGERESET=1`
leaves only the transfer step, and the replaced argument leaks one cell a
round). A replaced closure parameter's old reference is parked on a bounded
list rather than released at once, since the round's bindings — a match arm's
extracted value — still name the cell (`GRC_NO_COROUTINELOOPPARKREPLACEDCLOSURE`
releases it by runtime shape instead, freeing the cell under their cleanup
reads). The reset is gated twice for soundness: it is off for a loop that
spawns when a coroutine of the program captures a value
`spawn` cannot make the task's own (one of an unresolved type, a TLS session: it
could reference iteration allocations), and at runtime it runs only while the
task is not *interleaved* (see below), where siblings could allocate above a
stale watermark.

#### Interleaved tasks and region scopes

A region scope is a stack discipline: `RestoreArenaState` gives back everything
allocated since the scope's `SaveArenaState`. Inside one task that holds across
an `await`, because the awaited sub-task runs to completion on the same arena
before the awaiter resumes. It does not hold between tasks that share an arena
and run **interleaved**: while one is parked, another allocates above the parked
task's saved watermark, and a rewind to that watermark would release the other
task's live values (and its parked leaf tasks).

The scheduler therefore marks interleaved tasks in the task header (bit 1 of the
flag word at offset 144; bit 0 is the loop-reset eligibility above). The bit is
set on every child of an `all` / `race` composite when the composite enqueues
it, on a forked task and on the task that forked it, and it is inherited from
the top down: an awaited task takes its awaiter's bit when the awaiter suspends,
and a `Task.scope` composite passes its own to the task it runs. It is never
cleared. A spawned root starts unmarked: it has a private region.

`StateMachineTransform` marks every scope release that a suspension may separate
from its save (`AcrossSuspend` on `RestoreArenaState` / `ReclaimArenaChunks`; a
forward must-analysis in which a save makes its slots current and an `await`
makes every saved slot stale). The backend emits such a release behind a test of
the bit and **declines it for an interleaved task**; a copy-out that follows a
declined restore lands above the scope's values instead of over them. A release
whose save ran in the same scheduler step is never declined, and neither is any
release in a task that is not interleaved, so a program without `all`, `race`
or `fork` releases exactly what it did before. An async loop's restart reset
runs only while the flag word shows the loop eligible and not interleaved.

What a declined release costs: the range stays allocated until a scope of the
task awaiting the whole group ends (that task is outside the group, so its own
releases across the `await` still run), or, under a spawned root, until the
root's region is reaped. A child of `all` that loops over many awaits keeps
each iteration's region scratch for as long as the `all` runs; reference-counted
values are unaffected. `GRC_NO_ASYNCSCOPEGATE=1` at compile time restores the
unconditional releases.

#### Task frames and memory

A `Task` value is a heap **state struct** allocated by `CreateTask` in its
scheduler-owned region. The struct holds a fixed header (state index, coroutine function pointer,
result slot, awaited-task pointer, scheduler chaining/wait metadata) followed by
the coroutine's captured environment and one slot per variable that is live
across an `await`. `StateMachineTransform` splits the async body at each
`AwaitTask` into numbered states (N awaits produce N+1 states) and inserts
save/restore sequences, so suspension serializes the live temps into the struct
and resumption reloads them — **no machine stack survives across an `await`**;
a suspended task costs its state struct, not a stack frame.

Task memory is reclaimed by scoped scheduler watermarks plus the
scheduler's spawned-region reap: ordinary task structs return when an enclosing
task/capability scope resets its region, and a spawned root task's private region is freed by
the scheduler when the task completes. Task execution is **single-threaded on
the calling thread** — the scheduler steps every task on the thread that invoked
`Ashes.Task.run` (concurrency, not parallelism), so all task allocations land
in that thread's arenas and never alias another thread's heap. One structural
restriction follows from the layout: a parallel fork/join (`Ashes.Task.Parallel.both`)
must not straddle an `await`, because the worker descriptor and worker arena are
not serialized into the state struct; the transform asserts this.

TLS/HTTPS ride a **hermetic Mbed TLS runtime linked into the executable**: the vendored
bitcode payload (`libmbedtls.bc`, under `runtimes/`) is linked into the program module —
like the openlibm and PCRE2 payloads — only when the program uses `https://` or
`Ashes.Net.Tls`; no shared library is written or loaded at run time. I/O goes through
compiler-emitted BIO callbacks over the program's own nonblocking sockets, and randomness
comes from Mbed TLS's platform entropy (`getrandom` on Linux, `BCryptGenRandom` on
Windows) feeding a CTR_DRBG. The remaining external surface resolves at static link
time: libc imports on Linux, and msvcrt/kernel32/bcrypt PE imports (plus in-payload
`__udivti3`-family shims for i128 division) on Windows. Both the client
(config + certificate-verifier) and the **server** (server-config + acceptor half of
the handshake, from a PEM chain and key) surfaces are wired. Client certificate and
hostname validation are **mandatory** — system trust roots by default, with
`SSL_CERT_FILE` as an explicit PEM-root override (used by loopback TLS tests).
Runtime-init or verifier failures return `Error(...)` rather than crashing. Deferred TLS scope: mutual TLS / client certs, custom trust (per-call CA
bundles, pinning), SNI / multiple certificates, ALPN, HTTP/2, HTTP/3.

#### Server runtime: multi-reactor and graceful shutdown

A server is not a new runtime — it is the composition already described: the run-queue
scheduler (one cooperative poll loop per process), `Ashes.Task.spawn` (each accepted
connection's handler is a detached task with a private region reaped on completion, so
resident memory is bounded under sustained load), and the async tail-recursive loop
transform (the accept loop and each connection's keep-alive loop are single suspending
coroutines with the per-iteration arena reset). `Ashes.Net.Tcp.Server.serve` /
`Ashes.Net.Http.Server.serve` / `serveTls` return the lifecycle `Task(E, ())`: `Ok(())`
is a clean stop, `Error(...)` a bind/listener failure.

`serve` is a **multi-reactor prefork** — one independent reactor process per online CPU,
no shared connection state and no cross-worker scheduler. The two per-target mechanisms
sit behind one `forkWorkers` intrinsic:

- **Linux (x64 / arm64):** the parent binds the port and listens, so that a taken port
  fails in one process, then `fork`s the workers up front; each closes the socket it
  inherited and binds the port itself with `SO_REUSEPORT` so the kernel load-balances new
  connections. The parent's `listen` takes the socket bound first (`__ashes_worker_listener`);
  a worker that cannot bind ends without a word. Children set
  `PR_SET_PDEATHSIG` so they die with the parent (the crash backstop).
- **Windows:** no `fork` / `SO_REUSEPORT`, so the parent creates one inheritable listener,
  publishes it (a `__ashes_worker_listener` global + `ASHES_WORKER_FD` env var) and
  relaunches itself with `CreateProcessW(bInheritHandles=TRUE)`; each worker accepts on
  the shared inherited handle, and a Job Object with `KILL_ON_JOB_CLOSE` ties their
  lifetime to the parent.

Separate address spaces keep each reactor's scheduler state independent, which purity
keeps sound; worker count defaults to the online-CPU count under the `--parallel-workers`
cap (`serveParallel` overrides it).

**Graceful shutdown** drains rather than cuts. The first `SIGINT`/`SIGTERM` (Linux) or
console-ctrl event (Windows, via `SetConsoleCtrlHandler`) sets a shutdown flag; the accept
step stops accepting and holds the shutdown sentinel until the live spawned-handler count
reaches zero or a drain bound (default 10 s, configurable through `serveWithDrainTimeout`)
elapses, then `serve` returns `Ok(())`; in a worker the process ends there, since the rest of
the program is the parent's. A second signal exits immediately. A multi-reactor
parent forwards the signal to its workers and reaps them (`wait4(WNOHANG)`) before exiting,
so no worker is cut mid-request. The signal interrupts the parked `epoll_wait` via `EINTR`
on Linux; on Windows another thread cannot interrupt a parked `WSAPoll`, so the aggregate
wait's socket timeout is capped at 200 ms to observe the flag promptly. `Stop.stop(Unit)`
(a built-in capability, see [Capabilities Lowering](#capabilities-lowering)) requests the
same drain from inside a handler — a worker signals the parent, so it stops the whole server.

### Math runtime model

`Ashes.Number.Math` is delivered in two layers with no runtime dependency in either.

**Layer 1 (hermetic core).** The integer helpers and pure-Float helpers ship as
ordinary Ashes in `lib/Ashes/Math.ash`; `sqrt`/`floor`/`ceil`/`round`/`trunc`
lower to `llvm.*` intrinsics and `toFloat`/`floorToInt`/`roundToInt`/`truncToInt`
to `sitofp`/`fptosi` — no native payload.

**Layer 2 (transcendentals).** `sin`, `cos`, `exp`, `ln`, `pow`, … are backed by
a vendored **openlibm compiled to LLVM bitcode** (`libopenlibm.bc`, ~50-70 KB per
target, under `runtimes/<rid>/`). Each is an `IrInst.CallLibm` to the openlibm
symbol. When the program's IR references any of them (`ProgramUsesMathRuntimeAbi`,
mirroring the TLS gate), the backend parses the bitcode (`LLVMParseIRInContext`)
and links it into the program module (`LLVMLinkModules2`) so the symbols resolve
as ordinary internal functions in the single emitted object — **no dynamic
import, no `dlopen`, no dependency on a system `libm`**. Hermetic-only and
math-free programs link nothing. The link runs *after* the program's LLVM
optimization passes, so openlibm's already-optimized bitcode is not re-optimized
into libm libcall intrinsics (e.g. `llvm.exp2`).

Provisioning (`scripts/download-openlibm.sh`) builds the bitcode from openlibm's
curated source set with `-fno-builtin -DNDEBUG -ffreestanding`, adds the float
classifiers (`s_isinf`/`s_isnan`) and no-op `fenv` shims, `llvm-link`s them, and
`opt internalize`/`globaldce`s to a minimal self-contained module. Bitcode is
frontend-only, so all four targets build on one host with clang. The win-x64
payload uses the MinGW (`windows-gnu`) triple — its datalayout is identical to
`windows-msvc`, so the bitcode links into the compiler's MSVC-target module — plus
win-only adjustments (neuter openlibm's long-double weak-alias macro; skip the
float/long-double/complex/gamma/bessel source variants; a few forwarding shims).

### BigInt (arbitrary-precision integers)

`BigInt` is a native primitive (`Ashes.Number.BigInt`), consistent with `Int`/`Float`/`u8`–`u64` being
native. It is an **immutable heap value** — a pointer to
`{ i64 header, i64 limb[…] }` where `header = (negFlag << 32) | limbCount`, the magnitude is
sign-magnitude base-2^64 little-endian, and the form is normalized (no leading-zero limbs; zero is
header `0`). Being a pointer word, it flows through slots, closures, tuples, and `match` like any
other heap value, and every operation returns a fresh normalized result (no source-visible mutation).
An independently owned result carries the common RC allocation header immediately before this
payload; temporary arithmetic buffers may remain in a proven scoped arena.

Unlike the openlibm math payload, the BigInt arithmetic is **emitted directly as LLVM-IR runtime
helper functions** by the backend (`EmitBigIntRuntimeHelpers`), the same technique as the
freestanding `memcmp`/`strlen` helpers — there is no vendored library or build step. The helpers
(`bignum_add`/`_sub`/`_mul`/`_divmod`/`_cmp`/`_from_i64`/`_to_decimal`/`_from_decimal`) are emitted
once per program that uses BigInt (gated by `ProgramUsesBigIntRuntimeAbi`), with internal linkage so
unused ones are dead-stripped. The helpers do not allocate themselves: call-site codegen reads the
operand limb counts, pre-sizes result and scratch buffers in the selected RC or scoped region, and
passes them in. The IR is pure integer arithmetic (i64/i128) with no syscalls or soft-int libcalls — the
64×64→128 multiply lowers to hardware `umulh`, and decimal conversion divides 32 bits at a time so it
needs only i64 `udiv` — so all three targets share one implementation. Division is binary long
division (Knuth Algorithm D is a documented performance follow-up).

RC-owned BigInt accumulators release replaced buffers at TCO back-edges; large released buffers return
to the OS instead of accumulating in the small-block cache. `Int↔BigInt` conversions live in
`Ashes.Number.BigInt` (`fromInt`/`toInt`); string conversions live in `Ashes.Text`
(`fromBigInt`/`parseBigInt`), matching `fromInt`/`parseInt`.

---

## Intermediate Representation

The IR is a flat, register-based instruction set defined in
`Ashes.Semantics/Ir.cs`. The `Lowering` pass converts the typed AST into
an `IrProgram`, which the backend consumes.

### IrProgram structure

```mermaid
flowchart TD
    IrProgram --> EntryFunction["EntryFunction : IrFunction<br/>the top-level expression"]
    IrProgram --> Functions["Functions : List(IrFunction)<br/>lifted lambdas / named functions"]
    IrProgram --> StringLiterals["StringLiterals : List(IrStringLiteral)"]
```

Each `IrFunction` contains a flat list of `IrInst` records, a local-slot
count, a temporary-register count, optional debug maps, and stable reporting
metadata in `IrFunction.Origin`.

### Stable function identity and lineage

Ownership analysis uses exact binder identities internally, but those identities
are deliberately not exposed to report consumers. Each
`FunctionOwnershipSummary` instead carries a `SourceFunctionOrigin`: the source
declaration name, its module-qualified name when project stitching knows it, its
declaration location, and a deterministic combined-source offset. The project
stitcher retains the original and qualified names when it rewrites module
bindings into compiler names.

Lowering gives every production `IrFunction` an `IrFunctionOrigin` when the
function is created. It records the unique generated label and an enum describing
the actual generated kind. Source-derived helpers also retain their
`SourceFunctionOrigin` and immediate parent label; shared type, runtime-layout,
external, mutual-recursion-group, and program helpers use a typed compiler owner
instead. Stable discriminators and generation locations distinguish
specializations and anonymous/generated sites without exposing AST identities,
object hashes, or traversal order.

The model covers ordinary source functions and closure layers as well as reuse,
parallel, and concrete trait-operator specializations, mutual-recursion dispatchers and wrappers,
coroutines, external thunks, closure-layout normalizers, structural droppers,
and deep-copy helpers. Optimizer and lifetime-placement rewrites preserve the
init-only origin metadata through record copies. LLVM code generation does not
read it: origins correlate ownership decisions with final semantic IR for
diagnostics and do not affect executable output.

### Instruction categories

| Category | Instructions |
|----------|-------------|
| Constants | `LoadConstInt`, `LoadConstFloat`, `LoadConstBool`, `LoadConstStr`, `LoadProgramArgs` |
| Locals / memory | `LoadLocal`, `StoreLocal`, `LoadEnv`, `LoadMemOffset`, `StoreMemOffset` |
| Arithmetic | `AddInt`, `SubInt`, `MulInt`, `DivInt`, `AddFloat`, `SubFloat`, `MulFloat`, `DivFloat` |
| Comparisons | `CmpIntEq/Ne/Ge/Le`, `CmpFloatEq/Ne/Ge/Le`, `CmpStrEq/Ne` |
| Strings | `ConcatStr` |
| Closures | `MakeClosure`, `CallClosure` |
| Allocation | `Alloc`, `AllocAdt`, `SetAdtField`, `GetAdtTag`, `GetAdtField` |
| Console I/O | `PrintInt`, `PrintStr`, `PrintBool`, `WriteStr`, `WriteErrorStr`, `ReadLine`, `PanicStr`, `ExitProcess` |
| File I/O | `FileReadText`, `FileReadAllBytes`, `FileMmap`, `FileWriteText`, `FileWriteBytes`, `FileExists`, `FileReplace`, `FileMakeExecutable`, `DirectoryEntries`, `DirectoryCreateAll`, `DirectoryRemoveTree`, `FileOpen`, `FileReadChunk`, `FileReadLine`, `FileClose` |
| Networking | `HttpGet`, `HttpPost`, `NetTcpConnect`, `NetTcpSend`, `NetTcpReceive`, `NetTcpClose` |
| Control flow | `Label`, `Jump`, `JumpIfFalse`, `Return` |

Registers are addressed by integer index (temporaries). Each instruction
writes to a `Target` register and reads from `Source` / `Left` / `Right`
registers.

### IR optimizer

`IrOptimizer.Optimize` (`Ashes.Semantics/IrOptimizer.cs`) rewrites the lowered
`IrProgram` before the backend sees it. It runs unconditionally for `compile`,
`run`, and `repl`; only `ashes test --pipeline optimized|lowered|both` gates it,
so the end-to-end suite can catch lowering bugs the optimizer would otherwise
mask (CI runs `--pipeline both`). The `-O0..-O3` flags select the LLVM level
only: at `-O0` no LLVM pass runs and the Ashes-optimized IR is emitted as-is;
`-O1`+ hands the module to LLVM's full `default<Ox>` pipeline.

Every top-level binding of an imported module is lowered whether or not the
importing program uses it, so importing one standard library function compiles in
that module's whole surface. `IrOptimizer.PruneUnreachableFunctions`
(`Ashes.Semantics/IrOptimizer.Reachability.cs`) drops the functions the entry
point cannot reach. It follows the labels instructions name — the closure
constructions, the devirtualized call, and the two releases that delegate to a
generated helper — plus the `$env_normalize` helper the backend resolves by name
suffix rather than through an operand. Because it runs over already-lowered IR,
binding, type inference, and lowering have all happened and every diagnostic they
raise is unaffected; pruning before those phases would instead silence the
diagnostics inside an unused declaration. The compile and test drivers apply it
after `Optimize` — whose own contract is that it never removes a function — and
before the IR dumps and explain reports, so those keep describing the program the
backend receives. It is never gated on a report flag, so asking for a report
cannot select a different image.

Reachability alone is not enough: the entry point materializes a closure for every
top-level binding and cleans it up at scope exit, and that pair keeps the lifted
function reachable even when nothing else names the binding. So the same pass
first elides the bindings whose only readers are that cleanup — and whose
environments capture nothing but other such bindings, which is what makes the
removal ownership-neutral, stranding no live value. A reference-counted closure is
released through RC rather than a cleanup pair and is left alone. On a program
importing `Ashes.Collection.List` only for `length`, the two steps together emit 3
functions where lowering produced 36.

```mermaid
graph TD
    A["IrCompileTimeEval.Evaluate<br/>whole program: pure constant-argument calls become constants"] --> B["per-function pipeline<br/>entry + every function, in order"]
    B --> B1["DevirtualizeCapturedClosureCalls<br/>calls through a captured slot every creation site fills with one label"]
    B1 --> B2["DevirtualizeReturnedClosureCalls<br/>curried second applications via known-returned labels"]
    B2 --> B3["InlineCurryingStages<br/>saturated chains of copy-only stages into one call over a caller-frame environment"]
    B3 --> C["ScalarizeSingleCaptureStackClosures<br/>one- and two-capture stack closures called through a devirtualized CallKnown"]
    C --> D["DevirtualizeReturnedClosureCalls<br/>again, over the scalarized program"]
    D --> E["ComputeNonAllocatingFunctions +<br/>StripRedundantArenaBrackets"]
    E --> F["FoldConcatStrChains<br/>left-nested ConcatStr into one ConcatStrN"]
    F --> G["LLVM default&lt;O1..O3&gt; or none at -O0"]
```

The per-function pipeline is a fixed sequence, each pass run once unless noted:
`ElideTrivialOwnershipCopies`, `SinkRuntimeRcDupsIntoDiamonds` (to its own
fixpoint), `FuseAdjacentRuntimeRcPairs`, `DevirtualizeKnownClosureCalls` (a
closure temp defined by `MakeClosure`/`MakeClosureStack`, directly or through a
local slot written by exactly one `StoreLocal`), `FoldConstants` (meet over every
predecessor edge at a join, for temps and local slots; known conditions fold
their branch), `ReduceIdentitiesAndStrength`, `ElideTrivialOwnershipCopies`
again (identities are rewritten into copies), `EliminateLocalRedundantComputation`
(local CSE of pure `CallKnown` targets — the purity oracle is
`IrCompileTimeEval`'s evaluable-function set — plus field loads and stores to
fresh cells), `ElideTrivialOwnershipCopies` again, then `SimplifyControlFlow` and
`ElideUnreachableCode` iterated together to a fixpoint (jump threading through
empty labels and unreachable-code removal each expose the other), `ElideDeadCode`
(to its own fixpoint), and `ElideErasedRcDrops`. Ordering is deliberate: copies
are cleaned before anything reasons about ownership, calls are made direct before
constants are folded and before CSE, and dead-code elimination runs last so it
sweeps what every earlier pass strands.

The whole-program closure passes (`IrOptimizer.ClosureEnvironments.cs`) run
between the per-function pipeline and scalarization. A stitched module's
functions reach each other through alias bindings captured in closure
environments, so `DevirtualizeCapturedClosureCalls` resolves a `CallClosure`
through a `LoadEnv` slot when every creation site of the enclosing function's
environment stores the same closure label into that slot: a creation site is a
`MakeClosure`/`MakeClosureStack` over a fresh environment with one store per
slot, or the `CallKnown` the per-function devirtualization has already turned an
immediately-called closure into; a stored value resolves directly, through a
single-store local slot, through a captured slot of the creating function (a
`WholeProgramFixpoint` over the capture graph), or through a `CallKnown` to a
function with a known returned label, and any disagreement or unresolvable site
leaves the call indirect. `InlineCurryingStages` then removes the per-stage
environment and closure of a saturated curried call: a *stage* is a function
that only copies its captures and argument into a fresh environment and returns
a closure over the next stage, and a caller that calls a stage directly, extracts
the returned closure's environment, and calls the next stage is rewritten to
build that environment in its own frame (`AllocStack` plus the stores) and call
the next stage with it, repeated to a fixpoint so a three-argument chain reaches
the body with no intermediate allocation. Both passes leave the extracted
environment's ownership placement untouched by keeping every rewritten
instruction at the position of the original.

Shared analysis infrastructure the passes build on:

| Analysis | Lives in | Computes | Consumed by |
|---|---|---|---|
| `IrControlFlowGraph` | `IrControlFlowGraph.cs` | Blocks, predecessors/successors, dominators, post-dominators, generic over the block type | `PerceusLifetimePlacement` (its blocks wrap `IrCfgBlock`), `ElideUnreachableCode`, control-flow-sensitive passes |
| `WholeProgramFixpoint.RunToFixpoint` | `WholeProgramFixpoint.cs` | The shared iterate-until-stable skeleton | `ComputeNonAllocatingFunctions`, `ComputeEvaluableFunctions`, `ComputeKnownReturnedClosureLabels`, the open-world inspect-only parameter proof, coroutine effect propagation |
| `FunctionOwnershipSummary` | `OwnershipSummary.cs` | Parameter ownership, call census, move-safety, result reach/freshness, live-handler effects, result provenance, TCO parameter facts, via a whole-program SCC fixpoint over exact `FuncKey` edges | RC placement, reuse eligibility, TCO parameter representation, result-ownership decisions |
| `PerceusLifetimePlacement` | `PerceusLifetimePlacement.cs` | Per-block liveness and dominance for placing `RcDrop`/`RcDup` at true last use | Ownership placement (see [Memory Model](#memory-model)) |
| `Lowering.MoveAnalysis` | `Lowering.MoveAnalysis.cs` | Interprocedural proof that a fold accumulator is unique at every call site (not general last-use analysis) | Reuse specialization's entry-copy elision, in-place string-append arming |
| `Lowering.DirectCalleeAnalysis` | `Lowering.DirectCalleeAnalysis.cs` | Whether a let-bound name is only ever used as a direct call target | Stack allocation of non-escaping closures |
| `IrCompileTimeEval` | `IrCompileTimeEval.cs` | The whole-program set of provably evaluable (pure, terminating under a budget) functions | Whole-call folding and, as a purity oracle, local CSE |

A runtime-managed match scrutinee owns a reference, which does not imply a unique
wrapper: a call may return a retained alias. Stage 0's direct constructor-field
ownership transfer checks wrapper uniqueness. Shared wrappers retain each eligible
field before that field becomes an independent owner; unique wrappers transfer
without an extra retain. A local flag remembers this initial distinction through
deferred loop cleanup. Only the transferred branch excludes fields from the
wrapper drop; the retained branch performs an ordinary full drop, including its
original child references if the wrapper has since become unique. Stage 1 keeps
constructor bindings aliased to the whole scrutinee owner.

Loop-owned match results record names from resolved pattern bindings, in both
linear and tag-switch lowering. Bare nullary constructor tests such as `None` are
not binders: treating them as names of the old value falsely makes a later fresh
`None` look like an escaping alias and prevents the existing back-edge release
proof. Explicit `as` aliases and other real bindings remain in the reach analysis.
Stage 0 exposes `GRC_NO_RESOLVEDMATCHBINDERS` for regression comparisons;
`GRC_NO_SHAREDMATCHFIELD` disables the shared-wrapper field retain above.

Unspecialized reuse fallback calls record their actual lexical callee and its
returned stages for a final check before Perceus placement. A stage that only
constructs an arena environment and arena closure borrows its captured argument
through the returned closure; it
cannot consume a duplicate reference. The existing strict currying-stage matcher
proves this shape and rejects calls, drops, owned allocations and pending lowering
instructions; non-owning aliases of captured source loads are permitted. Placement
follows argument aliases through the returned closure to its later uses. This
placement fact does not change resource ownership summaries,
call adoption, or result reachability. `GRC_NO_ARENACURRYBORROW` disables it.

Closure-capture normalization projects record and owned-child eligibility directly
from settled cached facts; cache misses read the existing copy-plan view once,
behind the resource guard. Boolean cache hits never copy child descriptors. Runtime
result droppability requests the existing path-sensitive graph verdict directly.
Both queries preserve settled monomorphic full-fact cache answers; uncached
queries do not construct unrelated heap-layout facts or retain new cache state.

Result-reach ancestor-pair detection indexes exact token names per query and
checks slash-delimited prefixes only when a nonempty suffix follows. Duplicate
names and count ordering are unchanged. The capped-count short-circuit avoids
index construction; tokenShared retains its distinct ancestor semantics.

Result-reach sum and branch-join merges preserve ordered count lists and the first
matching count, including negative sentinel behavior. For two tables of at least
256 entries, per-query string maps replace repeated cross-table scans. Smaller
or skewed merges retain the original list path; duplicate detection independently
uses its original scan below 256 entries. Repeated right-hand names still select
the original entry-by-entry fallback. The cutoff reflects measured construction
cost, and introduces no semantic size limit or retained cross-query state.

The self-hosted inspect-only parameter fixpoint keeps its public ownership table
in registration order. Each pass builds a private string-keyed lookup index from
the complete previous table before walking any function bodies. A second name
occurrence permanently marks that index entry ambiguous, including later third
occurrences. Handoffs still require an unshadowed name and exact argument count;
newly promoted parameters become visible only in the following pass. The index
has pass-local lifetime and is not retained between independent inference calls.
The three stage-0 rules are not mirrored for this case: unchanged stage 1 is
already flat at 100 and 1000 complete inference invocations on the exact original
AST, including expression wrappers and byte spans. Reproducible fixtures and the
historical comparison renderer live in `selfhost/tests/ownership-lookup/`.


Which side does what. Everything that depends on ownership, reference counting,
reuse, arena scoping, trait evidence, capabilities, purity across closures and
user ADTs, or closure construction is Ashes-only: LLVM sees opaque calls and
allocations and cannot reconstruct any of it (RC-wrapped calls even look
stateful to its GVN). LLVM in turn owns the classical scalar and control-flow
cleanups at `-O1`+ — `simplifycfg`, `mem2reg`, GVN, cost-modeled inlining, LICM,
unrolling, induction-variable work — so Ashes-side constant folding, identity
reduction, jump threading, and dead-code elimination exist mainly for `-O0`,
`--debug`, `--emit-ir`, and `--explain` fidelity and for shrinking the IR the
Ashes-specific passes see, not as competitors to LLVM. The measured pattern
across the optimizer's history bears this out: an Ashes pass that only re-derives
what LLVM does is identical at `-O2`, while a pass that removes an allocation,
an RC operation, or an arena bracket LLVM cannot prove dead wins at every level.
See [Measuring an optimizer change](../guide/development.md#measuring-an-optimizer-change)
for how such a change is validated.

### Stdlib call fusion

A handful of shapes at a stdlib call site are recognized during lowering itself, before any IR
exists to optimize: `Ashes.Byte.fromList(Ashes.Collection.List.reverse(xs))` never builds the
reversed list. `reverse` is a fixed, capability-free structural fold over a finite list — it cannot
panic or fail to terminate — so its only observable effect is producing the reversed value, and
`fromList` walking `xs` head-to-tail while filling the destination buffer back-to-front produces the
identical bytes. `LowerBytesFromList` recognizes the shape and lowers straight to `xs`, emitting
`IrInst.BytesFromList` with `Reversed: true`; the backend's existing two-pass count-then-fill loop
picks the destination index as `length - 1 - i` instead of `i` in its second pass, everything else
unchanged. A generic loop-fusion pass (pairing an arbitrary producer with an arbitrary consumer)
does not exist and no other builtin gets this treatment yet — this is a fixed recognizer for one
shape, matched against `Ashes.Collection.List.reverse` by *resolved callee identity*, never by the
literal spelling `reverse`: a qualified reference resolves through `ResolveModuleAlias` regardless of
import alias, and a bare name resolves either because it already is the canonical stitched compiler
name or by chasing the import stitcher's own `let name = target in ...` aliases (indistinguishable
here from an alias the user's own source wrote) through the same per-slot table that records every
`let`'s original value. A user's own same-named `reverse` binding resolves through its own bound
value, so it is never mistaken for the stdlib one. The argument must also be a *saturated* call —
`reverse`'s result bound to a name and used again declines, since the expression that would need to
be `xs` is a `Var`, not a call, and forcing that Var's own binding through the same fusion would
double the work if the binding is read more than once.

Fusing a *user-supplied callback* is a different and harder problem, since an arbitrary callback can
panic (division by zero, an out-of-bounds `Byte.get`, none of it gated by a capability row) or fail
to terminate, and `map`-then-`fold` evaluates every mapping callback before any folding call while a
fused loop interleaves them — reordering which callback's panic or non-termination the program
observes first would be a real, user-visible difference. `Ashes.Collection.List.foldLeft(f)(init)
(Ashes.Collection.List.map(g)(xs))` (or its `fold` alias) is fused into this interleaved shape anyway,
but only when that reordering is *provably* unobservable:

- `f` and `g` are each resolved to a lambda — a literal `given (...) -> ...` at the call site, or a
  named non-recursive top-level `let` — and their bodies must fall entirely within a restricted total
  grammar: literals, variable reads, the arithmetic/comparison/boolean operators (excluding `/` and
  `%`, both of which can panic on a zero divisor), and `if`. No `Call`, no `Match`, no `Let` — nothing
  that can itself panic, diverge, or perform a capability effect.
- `init`'s type and `xs`'s element type must both be one of `Int`, `Float`, `BigInt`, `UInt`, `Str`,
  `Rune`, `Bool` — the primitive types whose `Add`/`Multiply`/etc. behavior is fixed by the language
  and can never be overridden by a user `Ashes.Trait` implementation. The total-grammar check alone is
  not sufficient: for any other type, an operator in the grammar could still dispatch to a
  user-defined trait method capable of calling the capability-free `Ashes.IO.panic`.

Both checks passing proves interleaving `g` then `f` per element instead of every `g` then every `f`
changes nothing observable, so the fusion lowers straight to a single recursive loop — `go acc rest =
match rest with | [] -> acc | head :: tail -> go(f(acc)(g(head)))(tail)` — applied to `init` and `xs`,
with `f` and `g` passed in as the loop wrapper's own ordinary lambda parameters (never relocated or
re-lowered, so they retain/release exactly as the unfused chain would) rather than inlined or
re-derived. Like `reverse`-into-`fromList`, callee identity is resolved, not spelled: a user's own
same-named `foldLeft`/`map` never triggers it. The mapped list is a saturated call to `map`, exactly
as `reverse`'s argument must be a saturated call to `reverse` — read the mapped list a second time and
the fusion declines, falling back to plain calls applied to the already-lowered `init`/`xs` rather
than evaluating either twice. Because the loop is a genuine tail-recursive `go`, it also picks up TCO
for free: unlike generic `List.map`'s own recursion (not TCO-eligible), a fused map-then-fold over an
arbitrarily long list never grows the stack.

---

## Memory Model

Ashes uses a hybrid, non-tracing memory model. RC Perceus is the general
lifetime substrate for escaping ordinary heap graphs; compiler-proven scoped
values, scheduler state, OS-backed payload views, and a small number of
specialized data-structure regions retain explicit region lifetimes. There is
no tracing garbage collector and no ownership syntax in the source language.

### Generic variant loop roots

A fully resolved generic variant can use an owned RC loop slot when canonical
ownership facts prove a changing tail-selfcall argument and its exit contract is
safe. A direct return of that same unshadowed parameter is safe. So is a scalar
result, a general-RC result normalized before parameter release, or an exhaustive
unpoisoned proof that the result cannot reach the parameter at any depth. The
concrete candidate is reserved before persistent-region specialization; reservation
only declines that specialization, and final RC admission still requires the exit
proof. Entry acquires an independent root; each back edge acquires
all successor roots before releasing predecessors and iteration temporaries. The
normalizer retains existing RC subtrees and only normalizes fresh arena cells, so
this does not introduce a whole-map copy on each update.

The contextual rule declines TMC, invariant/shadowed parameters, hidden evidence
parameters, unresolved or inadmissible layouts, and unproven terminal returns.
In particular, a polymorphic tuple result can force arena demotion whose
unsupported list-field copy borrows from the released RC root. Such exits retain
the previous placement until an independent returned-field ownership contract is
proved. `GRC_NO_GENERICVARIANTLOOPRC=1` disables the rule; an unset or empty value
leaves it enabled. This does not broaden context-free generic layout predicates.
`GRC_NO_UNREACHEDGENERICLOOPRC=1` disables the additional exit proofs and early
reservation while preserving the original direct-root rule.

The exact nested-map accumulator regression is flat under unchanged stage 1 at
two round counts, so this stage-0 placement correction has no stage-1 mirror.
That exemption is limited to this loop: the larger resource-query fixture still
has pre-existing stage-1 growth, measured separately from candidate regressions.

The visited-map regression separately checks a map of path lists while the pending
work list releases its old references. Its scalar-result and owned-tuple-result loops
are flat at two counts under unchanged stage 1 when constructor heads are built directly. This is a scoped
exemption for generic-loop placement, not for the separate TMC retain correction.

### TMC constructor heads discharge copied field retains

An arena constructor used as a tail-modulo-constructor list head can already hold
protective RC retains for its fields. Immediate normalization gives the RC head
its own references, but the discarded arena shell has no destructor to discharge
the earlier retains. Both stages use existing construction provenance to collect
only single-use retains stored in that arena head or its arena children, then
release them after normalization has acquired its own references. RC-allocated
heads are excluded. `GRC_NO_TMCCONSTRUCTORHEADRETAINS=1` disables this correction
in stage 0; empty or unset leaves it enabled.

The exact path-worklist template leaked in stage 1, so the matching
`ownContractHeadForTmcCell` correction is required. The shared-query fixtures also
exposed an unannotated visited-map reducer failure; it remains a separate coverage
limitation, preserved under `selfhost/tests/shared-query-rc-regressions`, and is
not claimed fixed by annotating the regression's loop parameters.

### Generic call argument representation

When a quantified call parameter requires a persistent-region copy, ownership
metadata follows the actual argument temp. The copied value has no RC header and
must not inherit the source binding's adoption, retain, or accessor-result facts.
Only a real conversion takes this route; scalar/no-op copies and deliberate RC
handoffs retain their existing contracts. Resource-bearing and unsupported layouts
remain excluded by the copy-safety proof. Named or borrowed sources keep their ordinary owner and release. A fresh owned
source is recorded separately for release after the call, since the independent
copy keeps none of its children. Synthesized to-space copiers borrow their input, preventing
lifetime placement from inserting an unconsumed retain around the read-only copy.
The call's result-ownership and requested-result contracts remain independent.
`GRC_NO_TOSPACEARGUMENTREPRESENTATION=1` disables the representation correction for
regression diagnosis; unset or empty leaves it enabled.

### The trade this model makes

The absence of a tracing collector is a deliberate trade with a measurable cost and a measurable
benefit, not an unfinished piece of work. This section records both, so the decision can be
revisited on evidence rather than re-argued from first principles.

**What the model buys.** Deterministic destruction, no collector to ship, no pauses, and resident
memory that is a function of live data rather than of allocation rate. A compiled program has no
runtime dependency at all.

**What the model costs.** Every allocation must eventually answer an ownership question: is this
value uniquely owned, so its cell may be overwritten or its memory reclaimed at a scope exit? When
lowering can prove the answer, reuse rewrites the value in place and the allocation disappears.
When it cannot, the value falls back to reference counting, which charges for every cell it touches
whether or not that cell lives long enough to benefit.

A tracing nursery never asks the question. Allocation is a pointer bump; a minor collection copies
only survivors and resets the bump pointer, so unreachable cells are never visited. Its cost is
proportional to what **survives**. Reference counting's cost is proportional to what is
**allocated**. That single difference explains where each model wins.

**Measured.** Against OCaml ports written inside Ashes' own rules -- lists and records, recursion
and `match`, no arrays, no `ref`, no loops, no mutation -- with every output verified identical
(the ports and harness live in `challenges/xlang/`):

| Benchmark | Ashes | OCaml, immutable |
|---|---|---|
| spectral-norm 5,500 | **0.870 s** | 2.577 s |
| binary-trees 21 | **1.216 s** | 2.453 s |
| n-body 50,000,000 | **1.769 s** | 1.895 s |
| fannkuch-redux 11 | 24.996 s | **3.733 s** |

Ashes is faster on three of the four. Immutability alone costs OCaml 2.3x on spectral-norm and
1.4x on binary-trees; this model pays neither, because those programs either allocate in bulk that
one arena reset reclaims or build a structure once and then read it.

fannkuch-redux is the shape that inverts the trade. It rewrites a small list at very high rate and
almost nothing survives, which is the best case for a nursery and the worst case for reference
counting. Its accumulator is a loop parameter carrying heap fields, so in-place reuse is refused
(see [Drop specialization and reuse](#drop-specialization-and-reuse)), and the fallback charges per
cell for cells that die immediately.

**Why the refusal is not a gap.** Two independent declines put this shape permanently on the
reference-counted path, and both were closed after real defects rather than left unimplemented:

- In-place reuse of a tail-call accumulator whose constructor holds heap fields is declined because
  the back-edge deferred drop re-reads the cell's fields, which the reusing allocation has already
  overwritten.
- A tail-modulo-constructor spine must be reference-counted; an arena spine was attempted twice and
  is unsound in two independent ways -- the back edge frees cells above the watermark, and the
  transformed cons publishes a borrowed head into a longer-lived structure.

Both are recorded with their root causes in the
[compiler changelog](changelog.md). An optimization that appears to close this gap
should be treated as suspect until peak resident memory is measured at several input sizes: the
usual failure is a change that stops reclaiming rather than starts being faster.

**What adopting a nursery would require.** The bump allocator is not the hard part -- arena
allocation is already an inline pointer bump of comparable cost. The collection is:

- Precise root identification, so the compiler must emit stack maps naming which slots hold
  pointers at every call site.
- Relocation of survivors, which conflicts with the raw pointers this language hands to C through
  `Ashes.Ffi`, external signatures returning `*u8`, memory-mapped file views, and TLS buffers. Each
  would need pinning or an added indirection.
- A write barrier on stores into older objects, which taxes every program -- including the three
  above, where this model currently wins.
- A third memory regime alongside arenas and reference counting, with a defined contract at every
  boundary between them.
- A runtime to ship, and the pauses and timing nondeterminism that come with it.

So the benefit lands only on allocate-and-discard workloads while the cost lands on all code. That
is the reasoning behind the current choice. It would be worth revisiting if a workload that matters
in practice -- not a benchmark chosen to stress allocation -- showed the same profile as
fannkuch-redux, or if the reuse refusals above were lifted by a sound redesign of the back-edge drop
protocol, which would remove the allocation rather than make it cheaper.

### Ownership placement

Lowering infers a `FunctionOwnershipSummary` for each visible function:
parameters are borrowed or consumed, results record which parameters they may
reach, captures record their ownership, and unique inputs/results are tracked
where proven. Conservative outcomes are explicit rather than inferred from a
missing positive fact: each summary carries the function's direct-call census,
per-parameter move-safety proofs with stable failure flags, and result-reach
flags for global or unmodelled reach and internal sharing. The existing
`UniqueParameters`, `ResultFresh`, and `ResultPoisoned` values are compatibility
projections of those facts.

Result reach records the depth a parameter is reached at, so a result that embeds
a parameter is distinguished from one rebuilt out of its destructured parts. A cell the
function builds itself is tracked by its parts: what a pattern takes out of `(st, i)` is `st`
itself, not a component of it (`GRC_NO_HELDPARTREACH`).
Whether the result is confined and whether that account is complete are separate
questions. A construct this analysis cannot see through still contributes the
values it was given: an unknown callee — a parameter applied as a function, a
call through a let-bound value — may return an argument, one of their sub-cells,
a global, or a fresh value, and nothing else, because nothing mutates. Such a
result is unconfined and its reach account is still complete, which is what lets
a caller prove that a list handed to a map is never kept: the per-element call
only ever sees a head. Only a construct whose inputs cannot be enumerated — a
lambda's captured environment, an unmodelled node — sets `UnenumeratedInputs`,
and there absence from the account means unknown rather than proven-absent.
A selector import (`import Ashes.Collection.List.reverse`) arrives as a let binding whose value is
exactly the qualified name of a registered function; the function scope maps the name to that
function, so a call through it is that function's call rather than an unknown callee
(`GRC_NO_IMPORTALIASSCOPE`). A partial application is a call, not a name, and never maps. Before
this, a generic loop calling a selector-imported helper had an unmodelled reach, and its taken-over
record was never proven. The rule fixes single-file programs; the self-hosted compiler's own
modules resolve their selector imports differently and do not take this path. Stage 1's
`recordReachOf` still treats both forms as unknown callees, a precision gap with no measured leak
(stage 1 compiles the reproducer flat).

Resolved ordinary heap types are described once by a cycle-guarded
`OrdinaryHeapLayoutCapability`. It records whether the graph can be copied,
whether every owned child can be dropped, the constructor-specific child
offsets and drop kinds, and whether runtime reuse is supported for the outer
cell. Stable rejection flags distinguish resource or borrowed-view containment,
unsupported child/drop layouts, unresolved types, and unsupported outer-cell
reuse. Each `LoweredTempOwnershipFact` snapshots this capability when its type
is refined, so compiler reporting does not need to rerun layout analysis after
inference has moved on. Tuple/ADT drops, TCO child normalization, and runtime
reuse cleanup consume the same child descriptors; construction freshness,
top-cell freshness, and TCO profitability remain independent policies.

Interprocedural result provenance uses a whole-program SCC-aware monotone
fixpoint over exact lexical `FuncKey` forwarding edges. A mutually-recursive
component is eligible for the static runtime-RC result path only when every
considered terminal result is an independently eligible construction or a
saturated forward to another admitted function, and at least one independently
eligible result is reachable. Saturated exact self-recursive arms are neutral:
they neither establish nor reject eligibility. Pure forwarding cycles,
parameter passthrough, unresolved calls, and unmodelled results stay
conservative. The reportable `ForwardsTo` field names one immediate target only
when the source function has exactly one exact forwarding target; it never
substitutes an arbitrary component representative.

Within a recursive producer, list-spine placement also follows the recursive result
through local aliases and joins whose every result is proven recursive. Facts are
recorded by frame-local binding identity in the defining lexical scope; shadowed
names and mixed joins do not inherit them. This provenance requests RC placement,
not uniqueness: a cons still acquires a reference when a local already owns its
tail. Self-closure return metadata is backfilled once the body's placement is known.

A producer's cell is reference-counted only when its head is, and these rules keep the head and the
close-out from forcing an arena cell over a reference-counted tail, which nothing would release:

- A pattern binder under a tuple literal built only to be matched (`match (items, 0) with |
  (entry :: rest, _)`) descends from the element at its position, as in a match on that element
  alone, so it gets the same protective owner (`GRC_NO_TUPLESCRUTINEELINEAGE` switches it off).
  A loop handing such a binder back to its own parameter does not transfer it as well when the
  next iteration already holds a reference: the consumed tail at a list parameter's position
  (`(item :: rest, _)`), which the consumed-tail placement retains, and the whole element at a
  parameter's position (`(n :: rest, kept) -> close(rest)(kept)`), which the read out of the
  reference-counted tuple retains (`GRC_NO_TUPLEELEMENTHANDON` switches the whole-element form off).
  A binder under a constructor at a parameter's position (`(Node(l, _), acc) -> go(l)(acc)`) is
  handed on the same way: the read out of the tuple retains it as a pattern owner of its own
  (`GRC_NO_TUPLESUBPATTERNHANDON`). The tail of a chain of cons patterns at a list parameter's
  position (`(a :: b :: rest, _)`) is that list's consumed tail as a single cons's is, so the list
  takes the consumed-tail placement and releases the copy the tuple normalized it into
  (`GRC_NO_TUPLECHAINTAIL`). A tuple matched on the reference-counted heap holds its own counted
  copy of an arena-placed parameter, so a binder under it that needs a protective owner gets one
  even though its root parameter stays in the arena: the copy is released with the tuple at the end
  of the arm, and a part of it stored in the next iteration's arena cell must be retained first
  (`GRC_NO_TUPLEROOTCOPY`). Such a binder stored into a cell the self-call builds
  (`(n :: rest, Box(inner)) -> close(rest)(Box(inner))`) carries the protective owner's duplicate
  and takes no transfer retain on top of it: a pattern owner is never transferred, in either stage.
- A tuple head the cell cannot count, a borrowed read out of an arena-placed parameter, takes an
  owned reference-counted copy when the cell's tail is a recursive result or the cell is a
  tail-modulo-cons candidate (`GRC_NO_PRODUCERHEADCOPY`).
  A string head of such a cell, a string literal most often (`_ :: tail -> ".." :: parents(tail)`),
  takes the same copy (`GRC_NO_PRODUCERSTRINGHEAD`): an arena cell over the producer's recursive
  result held a reference-counted copy of that result nothing released. A head that is a closure's
  result moves into the cell as it is when it is reference-counted, since the closure handed it over
  owned, and only an arena result is copied (`GRC_NO_PRODUCERCALLHEAD`): a generic map over tuples of
  scalars retained every element once more than it released. A list head built in the arena by
  this function (`(t :: "m" :: ts) :: built(n - 1)`: the literal is no counted head, and the cell
  in front of it follows it into the arena) takes the same copy, which shares the counted list the
  arena cells were built over (`GRC_NO_PRODUCERARENALISTHEAD`): the copy that closes the function's
  result moved such a head as it was, and the result pointed at reclaimed arena cells.
- A counted `let` of a loop's round that the self call hands on and also stores in a constructor
  consed onto the arena accumulator (`let more = grow(prev)(i) in loop(more)(Cell(more) :: acc)`)
  has the reference the cell took kept on the list beside the loop
  (`GRC_NO_HANDEDONLETOWNERKEPT`), and only then: the `let` must be an argument of that self call
  (`GRC_NO_HANDEDONLETISSELFCALLARGUMENT`). A constructor merely standing inside a self call's
  argument (`loop(i - 1)(acc + length(show(Jobs(names))))`) holds a `let` its own scope releases.
- A constructor written as a tail self call's argument takes over the reference of a counted `let`
  it stores once only when no later argument of that call reads the name again
  (`loop(Cell(more))(more)`, `loop(Cell(more))(Cell(more) :: acc)`): otherwise it takes a
  reference of its own and the back edge releases the binding's
  (`GRC_NO_SUCCESSORCHILDREADLATER`).
- An arena cell built in a tail self call's argument that stored only borrows of bindings, and
  whose copy (at the back edge, or as the head of a counted list cell) retains each field for
  itself and releases none, borrows those bindings in lifetime placement as well: the store takes
  no reference, and the binding stays live until the copy has read the field
  (`loop(Some(more))(more)`, where the second argument makes `more` counted after the cell was
  built; a constructor written in a field of such a cell is judged on its own;
  `GRC_NO_BORROWEDLETSUCCESSORCOPY`). A constructor written as an element of a counted tuple,
  which the tuple copies the same way, borrows them too (`GRC_NO_COUNTEDTUPLECELLBORROW`), and so
  does a cell that goes only into a tuple successor and stores parts of a loop parameter's value,
  which lives until the back edge's copies are done (`GRC_NO_TUPLESUCCESSORCELLBORROW`). In an
  arena tuple a loop's `let` only takes apart again, the constructor borrows its pattern owners and
  an owned slot holds a reference of each until the next turn's tuple replaces it
  (`GRC_NO_MATCHEDLETTUPLECELL`). An arena cell only closures hold borrows its bindings whatever is
  copied beside it: a copied closure takes references of its own (`GRC_NO_CLOSUREHELDCELLBORROWS`).
- A reference-counted cell owns a reference of its tail, whatever names the tail
  (`GRC_NO_COUNTEDCELLLETTAIL`). The reference of a `let` that owns its list is duplicated
  (`(let ts = make(n) in t :: ts) :: built(n - 1)`); a loop parameter other than the one the cell
  is the successor of, and a `let` left in the arena (`let ts = t :: kept in step(n - 1)(ts)((t ::
  ts) :: acc)`), take a reference when they are reference-counted and a copy sharing their
  reference-counted suffix when they are not. Before, only a name holding the function's own
  recursive result was treated so, and the other cells pointed at a released list, at the caller's
  list without a reference, or at an arena cell. A list bound out of a pattern and read through
  the duplicate its placement made for the cell (`(argument :: sources) :: recordCall(rest)(flow)`)
  has its reference already and takes no second one (`GRC_NO_NAMEDTAILPATTERNDUPLICATE`).
- An arena cell built over a counted tail and then stored in an arena aggregate (`(None, "b" ::
  ts)`) is copied whole into the arena, as a counted list stored there is, so the aggregate holds
  nothing of the tail and the reference the cell took is released with the function's other owners
  (`GRC_NO_ARENACELLOVERCOUNTEDCOPY`), and so is a cell whose head is such a cell (`(None, ("b" ::
  ts) :: [])`, `GRC_NO_ARENACELLOVERCOUNTEDHEADCELL`). Any other arena cell built by the function
  keeps the slot it passed through within the result's reach (`GRC_NO_DEMOTEDARENACELLREACH`): the
  slot was taken to hold no counted part, and the reference was released under a result still
  reading the list.
- A match arm whose result was written over a part of the matched value and, the cell copied, no
  longer reaches it (`| x :: rest -> (None, "b" :: rest)`) leaves the matched value to the arm's
  scope, which releases it; parked for the result, it was released nowhere
  (`GRC_NO_ARMRESULTREACHESOWNER`).
- An arena cell a loop builds outside every successor, over a tail it owns (a call's result, or a
  choice made to own a reference on each arm: `(t :: "m" :: (if c then ts else us)) :: built(n -
  1)`), keeps that tail in an owned slot, like the cell of a function that is no loop
  (`GRC_NO_LOOPCELLOWNEDTAILSLOT`): whatever holds the cell copies it with a reference of its own.
- A loop that hands on a closure a call built over a `let` of the round parks a second reference to
  the `let` on a list it releases at its return. Where the closure is handed on inside another value
  (`latest(n - 1)(Some(two(t)(g(Unit))))`, a tuple, a record, a constructor), the loop returns that
  arena value still borrowing the `let`: the list is tied to the `let`'s slot, kept behind a result
  that reaches the slot and handed to the caller asking for the owners behind the result
  (`GRC_NO_PARKEDBORROWREACHEDBYSLOT`).
- A named value handed to a call that returns a closure is passed as a reference of its own, which
  waits in an owned slot behind the closure; the `let` is then released at its scope's end as if the
  value had been passed as a copy, when it holds no closure (`GRC_NO_PARKEDARGUMENTCLOSUREBORROW`).
  In a loop the slot's earlier value moves to a predecessor slot, released at the back edge where
  no successor can reach it and kept on a list until the return where one can
  (`GRC_NO_PREDECESSORBEHINDREPLACEDSUCCESSORS`, `GRC_NO_OVERWRITTENPREDECESSORKEPT`). So does the
  slot of a reference handed over for a call's arena result to keep
  (`GRC_NO_HANDEDOVERARGUMENTPREDECESSOR`), and in a loop with a tuple or list state over arena
  closures that of an owned call result a back edge left unreleased
  (`GRC_NO_UNRELEASEDPREDECESSORKEPT`).
- A `let` bound to a concatenation is promoted onto the counted heap once the loop parameter it is
  handed to is placed there, which is after the round's other calls were lowered. A closure call
  lowered before that with the text as its argument (`carried(n - 1)(s)(mk(s))`) passes no
  ownership word, so its callee borrows the text; the call is recorded as borrowing, and lifetime
  placement gives it no reference to consume (`GRC_NO_PROMOTEDCONCATCALLBORROWS`).
- A tail-modulo-cons function whose base case is a borrowed list (`else rest`) gives that list a
  reference of its own on both close-out branches, so the joined result is an owned
  reference-counted list rather than one the caller copies out of an arena it assumes, stranding the
  spine (`GRC_NO_TMCLISTBASE`).

Self-recursive functions also retain positional `TcoParamStructuralFacts`. Each fact carries the
parameter ordinal used as its binding identity plus its diagnostic source name; duplicate curried
parameter names therefore remain distinct in the immutable summary. The analysis threads a lexical
value scope through let and pattern binders instead of treating equal source spellings as equal
bindings. The innermost lowering scope currently exposes only the last slot for duplicate parameter
names. TCO therefore records parameter labels and types by ordinal, gives every ordinal a distinct
back-edge slot, and joins the visible binding to only its own slot. Earlier shadowed occurrences keep
non-participating slots for positional parallel assignment, so their facts cannot bleed into the
visible same-named binding.
Reference shape and arena reset legality are deliberately separate:
`ExpressionFreshness` and `TcoSelfCallArgumentShape.FreshRebuilt` answer whether
the successor value reaches an input reference, while
`ArenaSelfContainedListRebuild` answers whether every exact self-call argument
has the bounded whole-list rebuild shape recognized by
`IsArenaSelfContainedListRebuildExpr`. A helper call can satisfy the latter even
when its result retains an input tail, because the returned list is made
independent of the callee arena; directly consing onto the old accumulator does
not. `FreshClosureRebuild` separately answers whether every exact self-call argument directly
constructs a closure or selects between direct closure constructions. It cannot be folded into
reference freshness: a new closure may capture and therefore reach an input reference. These facts
are computed across exact `FuncKey` self-call identities.
`TcoSelfCallArgumentShape.UnchangedPassthrough`, `ArenaSelfContainedListRebuild`,
`FreshClosureRebuild`, `GrownCons`, and `ConsumedTail` are the live sources for
`TcoParamStaticFacts.LoopInvariant`, `FreshRebuiltList`, `FreshClosureRebuild`, `AffineConsList`, and
`ConsumedListTail`; lowering transports ordinals to their distinct parameter slots. A tail is a
parameter's consumed tail when a match binds it from that parameter, alone (`match pending with |
item :: rest`) or at its own position of a tuple of parameters (`match (pending, lowered) with |
(item :: rest, _)`): such a tuple is a reference-counted scrutinee beside a placed record, its tail
is retained into the next iteration, and only the consumed-tail placement releases the list that
iteration was given (`GRC_NO_TUPLETAILOWNER` switches the tuple form off). A list of inline
elements walked by its consumed tail otherwise stays in the arena, which reclaims it; in such a tuple
beside a parameter that owns heap parts it takes the consumed-tail placement as well, since the
tuple is built on the reference-counted heap and retains the tail it binds
(`GRC_NO_INLINETUPLETAIL` switches that off). A list of general reference-counted values, or of
constructors of different sizes holding only scalars (`TyInt | TyVar(Int)`), walked by its consumed
tail out of such a tuple takes the same placement for the same reason (`GRC_NO_GENERALTUPLETAIL`).
A `GrownCons` argument builds its cell on the reference-counted heap only when the list's element is
one a caller releases as part of a reference-counted list (a loop-placeable element or a value of the
general contract): a list of mixed-size scalar constructors is reclaimed by its callers with the
arena, so its cells stay there (`GRC_NO_RELEASABLEAFFINECONS` switches that off). Closure promotion
also requires a resolved `TFun`, and each concrete edge still applies the closure-producer and
capture-safety checks before requesting runtime-RC allocation. Identity-sensitive edge shapes are
rechecked against resolved local slots. When body inference resolves an unannotated closure
parameter only at post-body refresh, lowering allocates its active local then and splices the
inactive initialization into the one-time entry prologue. Exit and deferred back-edge consumers
consult the placement decision and treat a missing active local as inactive instead of indexing it
directly. Fresh-list reset legality reruns the
arena-self-containment predicate for the concrete edge and combines it with the resolved
representation. The orthogonal `TcoParamUseMode.BorrowInspectOnly` fact classifies a consumed-tail
parameter and every structurally derived head/tail reference as inspection-only or conservatively
general. Its lexical taint environment replaces bindings at let and pattern boundaries instead of
joining by source name. Only a callee resolved through the same lexical `FuncKey` scope under the
recursive binding's source name receives the non-escaping tail-transfer exception, and match guards
are checked as executable uses. Lowering consumes the fact by parameter ordinal before applying the
resolved all-inline-copy record layout gate. A tail call becomes a back edge only when its root
resolves to the current curried function's generated label, or to the transported self slot of a
synthesized coroutine loop; source spelling alone is insufficient.

**Tail modulo constructor.** A producer whose tail is `head :: self(...)` has no tail call at all —
one constructor is still pending when the recursion happens, so the shape costs a native frame per
element and faults on long lists. Lowering recognizes exactly that shape (a cons in tail position
whose tail is a saturated call resolving to the same loop root) and builds the spine iteratively
instead: each iteration allocates its cell, stores the element, stores **nil** into the tail field,
links the cell into the previous cell's tail, and takes the loop's ordinary back edge. Filling the
nil one iteration late is what removes the pending work, and storing nil rather than leaving the
field uninitialized is what makes it safe — the spine is a complete, walkable list at every instant,
so a structural dropper, a copy, or a suspension that observes it terminates at the nil, and the
later store overwrites a value that owns nothing. The function's own return closes the chain: the
body's value is what the innermost call would have returned, so it fills the last nil tail and the
first cell becomes the result, which also gives `append`-shaped producers their non-nil base for
free.

The chain is closed **before** any ownership finalization runs, and that ordering is load-bearing
rather than incidental: from the close onward the function's result is the spine and the body value
is only the last cell's tail, so the returned-root transfer, the exit drops, and the result-ownership
bit the call site branches on must all see the spine. Closing it after those steps instead leaves
them describing a value that is no longer returned, which hands the caller an ownership verdict for
the wrong object. The closed result is a control-flow join of two branches — the spine, whose cells
the eligibility gate below makes reference-counted and whose last tail is the body value, and the
body value alone when no cell was built — so it carries the body value's own representation into
that verdict. A closed result with no representation fact reads as an arena value: the producer's
closure then reports an arena result, and a caller copying an arena result out reclaims only its
arena window, stranding the reference-counted spine one cell per element per call. The cell goes through the ordinary cell lowering with a nil tail, so reuse tokens
and head ownership are decided exactly as they are for a cons that was not transformed, and the back
edge keeps its ordinary per-iteration arena reclaim.

**The spine must be reference-counted**, which is the transform's one real eligibility limit: the
cons is transformed only where the ordinary cell lowering would already place a runtime-managed cell,
meaning the element either survives an arena reset outright (a scalar, a tuple of scalars) or is a
runtime-managed pointer the cell can own (`Str`, `Bytes`, `BigInt`, a list, a named type). Every
other producer — most importantly one whose element type is still a type variable, as in the shipped
generic `List.map` — is declined in its own body and keeps recursing; a call that fixes the element
type routes to a specialized copy instead, described below. An arena spine cannot be substituted, for two
independent reasons. Its cells sit above the loop's per-iteration watermark, so the back edge frees
them unless the loop stops reclaiming, and a loop that stops reclaiming strands every iteration's
garbage for the whole traversal; re-saving the watermark past each cell fixes that, but not the
second reason, which is that the transformed cons publishes its head into a structure that outlives
the iteration while the back edge is free to release the parameter graph the head was borrowed from.
A reference-counted cell retains its head and is safe; an arena cell stores it raw, and a head
derived from the consumed input — a record field bound straight from the list being traversed, or a
callback result that may simply return its argument — is left dangling. At an unresolved element type
neither hazard can be ruled out, so the shape is declined rather than transformed.

**Call-site element specialization** covers the producers that decline for that reason. A top-level
function qualifies as a candidate when its own lowering declined a cons at an abstract element, its
scheme quantifies at least one variable, it carries no trait constraints, and its closure environment
is empty — a copy is lowered in an isolated scope, so anything it would have captured has nothing to
resolve to there. A call that fixes every one of the callee's own curried parameters to concrete types
lowers that function's source again with those types pinned, and routes the call to the copy through a
synthetic local binding, so every call-site fact that resolves the root — its label, its ownership
summary, whether its scheme leaves a position quantified — describes the copy actually called. Copies
are cached on the function name plus the structural identity of the pinned types, and a depth limit
bounds a chain of generic producers specializing one another.

The copy is kept only on evidence that it bought something. If its body still declines a cons at the
cell gate, or still reads the closure of a function being lowered — a recursion the loop did not
absorb — the call stays generic and the rejection is cached against the same key. Without that check a
concrete `filter` whose recursion survives specialization goes quadratic, which is worse than the
generic call it replaced.

**Constrained specialization** extends this to dictionary-passing generic functions
(`GRC_NO_CONSTRAINEDSPECIALIZATION`). Lowered generically, such a function cannot tell what its
values hold: a lookup's `Some`, an association list's replaced entry, or a cons at the abstract
element stays an arena value holding a reference handed over by the caller, and nothing releases it.
A top-level constrained function is a candidate when it recurses, or when its body declined a cons at
an abstract element or called another candidate at its own abstract types. A generic loop that
captures a candidate (so it has no label of its own) is a candidate on the same evidence. A call
whose parameter types all settle is routed to a copy lowered from the function's own source at those
types: every trait goal there resolves to its instance, no dictionary is passed, and the call is
lowered as an ordinary call to the copy. Types settle from the arguments that are variables of a
concrete type, or from what the discovery pass's whole-program substitution settled at the same call
site, since a loop parameter's type is often fixed only by the call that would route. Inside a copy,
a candidate's name resolves to the top-level function (the copy's scope holds only its own
parameters), and the copy's call to itself is a plain self call. A copy that reports a diagnostic is
abandoned with its reports, and the call stays a dictionary call.

**Type copies** (`GRC_NO_GENERICTYPECOPIES`) cover generic functions whose shared body cannot manage
its own result. A generic body is lowered once, and inside it a value whose type is a type variable is
an untagged word: a result whose layout still holds a type variable below its root (a
`List((Constraint, a))`, a `Maybe(a)`, a `MapTree(Str, v)`) cannot be normalized at the return, so
the owned slots that reach it stay unreleased, and an arena result borrowing a counted value keeps
that value from ever being released. A top-level, unconstrained, capability-free function is a
candidate when its result after its curried parameters holds a type variable below the root and every
variable of that result occurs in one of its own parameters. A function returning a closure (`Map.setStr`
returns its worker) is a candidate too, judged by the closure's final result
(`GRC_NO_RETURNEDCLOSURETYPECOPIES` turns that off). So is a function whose own result settles
without its parameters' variables but whose body leaves a call to a candidate unrouted because that
call's parameter types are still its own variables: a call fixing them routes to its copy, inside
which the inner call is settled and routes in turn (`GRC_NO_INNERTYPECOPYCALLS`). A generic member
of a top-level `let recursive ... and ...` group meeting either criterion is a candidate of the whole
group (`GRC_NO_GROUPTYPECOPIES`): its body reaches its siblings by symbol, so a call from outside the
group that settles the member's parameters routes to that member's copy within a copy of every
member, instantiated jointly from the generalized schemes (a variable two members share stays
shared), lowered over the original group's shared environment layout with the siblings bound to one
another's copies. One group copy exists per distinct joint instantiation; a group that needs a trait
dictionary or capability, or that is lowered as a mutual tail-call dispatch loop, keeps the shared
body. Within a group members are monomorphic, so a copy cannot recurse polymorphically, and a copy
reached again through other copies is bounded by the specialization depth limit. An aggregate or list argument at a position the
generic function quantifies is handed to the copy as it was to the generic function (an owned
reference released after the call), and call-result types the discovery pass settles inside a
copy are pinned per copy, so a worker's self call there is owned like a hand-written one's.
A call that settles every parameter routes to a copy
lowered from the function's source at those types, with resolved layouts and the ordinary ownership
contract; the copy is kept whenever it lowers without a diagnostic, recursion included, because the
generic call it replaces leaks. A recursive copy's self binding takes the function's type at the
copy's parameter types before the body is lowered, so its self calls see the concrete result a
hand-written function of those types sees. Copies share the element specialization's cache: one copy
per function and instantiation for the whole program, whatever the number of call sites or modules.
Unlike those copies a type copy does not need an empty environment: a top-level function that
references other top-level bindings captures them, so the copy is lowered in the scope the function
was defined in, with the generic closure's own capture list (never pruned) and the code labels the
top-level frame knows for those bindings, and the call site builds the copy's closure over the
generic closure's environment, which only ever holds top-level values. A call pins its parameter types
from the discovery pass only when that settles every one of them: a partial pin inside a generic body
would bind the shared body's own variables. Nothing a copy settles is recorded as a binding's inferred
type hint, since the binding's generic lowering reads those hints. A function already registered as an
element specialization candidate keeps that role. Not copied (the shared body stays): constrained
functions (constrained specialization covers them), capability-row arrows, local functions,
mutual-recursion groups, a stage whose closure carries adoption records, first-class references and
partial applications, and calls whose parameter types stay abstract.

`TcoParamReuseAffinity.SelfAppendOnly` independently records the affine ownership discipline used
by string reservation reuse. Along every loop-continuing path, the parameter may occur only as the
leftmost leaf of the addition chain producing its own exact self-call argument, or pass through
unchanged; exit-path uses are unrestricted. This fact is positional and binding-identity-aware.
Lowering transports it by ordinal, combines it with the loop-entry watermark, and allocates
`ConcatStrTip` reservation locals in parameter order keyed by the distinct parameter slot. It is not
a successor-shape category and does not imply a physical string representation until types resolve.

This structural summary does not replace the TCO back-edge storage query.
Immutable `TcoParamStaticFacts` stay separate from placement orchestration.
One evaluator produces an immutable `TcoParamPlacementDecision` at provisional
loop entry, each resolved back edge, and post-body type refresh. The decision
records positional binding identity, ownership-shape and resolved-layout
eligibility, dynamic-boundary restrictions, frame profitability and any
blocking sibling, arena or runtime-RC representation, and the transition from
earlier evidence. Final per-function traces keep those decisions in parameter
order for compiler observability without affecting generated code.

A parameter that can never be placed blocks every sibling that may hold it, but not one that holds
nothing it could share. A list accumulator and a value of the general contract's own types are such
siblings, and so is a value whose fields are all scalars (a record of flags folded over a program's
instructions): its producers hand it back on the reference-counted heap, and kept in the arena
beside the unplaceable instruction list, every iteration's value leaked
(`GRC_NO_SCALARFIELDACCUMULATOR`).

A list accumulator a self-call replaces with a call's result is placed on the reference-counted
heap whatever its element holds, a list inside it included (`List(Maybe(List(Str)))`,
`List((Str, List((Int, Int))))`; `GRC_NO_UNBOUNDEDACCUMULATOR`): left in the arena, the call's
results were built over values the iteration owned, which then had no owner to release them. A
sibling may still receive a part of such an element rather than the whole accumulator: a loop
handing `si` out of `Some(si) = lookupAssociation(name)(savedInts)` on as its `knownInts`. Kept in
the arena, that sibling would hold the inner list without a reference of its own while the back
edge releases the accumulator it came from, so a sibling whose type an accumulator element may
contain blocks the accumulator like one that may receive it whole
(`GRC_NO_ACCUMULATORPARTSIBLING`, both stages).

A self-call argument that is a choice, an `if` or a `match` (usually the value of a `let` the
self-call passes on), is classified arm by arm, as that many self-calls would be: `let reaches =
match known with [] -> compute(a) | _ -> if c then compute(b) else known` replaces the list with a
call's result in two arms and hands it on in the third, an accumulator edge; arms that each build
the list afresh (calls, literals, cons cells onto one) are a fresh rebuild; and a list of scalars
built afresh or handed on is the handed-on fresh list above. Read as one unknown expression, the
parameter stayed in the arena while the join handed it a reference-counted call result that no
iteration released, every call's list leaking (`GRC_NO_JOINEDLISTREBUILD`, stage 0). An arm may
also hand on the tail a `_ :: tail` pattern matched out of the parameter itself: the join takes a
reference of its own to what each arm yields, so the back edge releases the predecessor whole and
the tail lives on in the successor (`GRC_NO_JOINEDMATCHEDTAIL`, stage 0). An arm that hands on
another part of the parameter or a sibling parameter still declines the choice.

A list parameter's placement decides who owns what a successor's cells store. A parameter on the
reference-counted heap has its successor copied at the back edge, with references of its own,
before the iteration's owners are released; a cell built for it therefore borrows its children,
and a retain stored in such an arena cell would never be released. A parameter left in the arena
gets no copy, so a cell that escapes into it retains the owned children it stores, whether the
successor is written in place at the self-call or bound by a `let` the self-call passes on. The
back-edge copy also releases what the dying arena successor held, through the literal when the
successor is written as one at the copy site, and otherwise child by child after testing that the
child is reference-counted: a successor bound out of a tuple may still start with an arena cell,
which has no count to release. A
successor that is a choice between the parameter itself and a cons onto it (`ChoiceAccumulatorRebuild`
in the structural facts) places a list of heap elements on the reference-counted heap, with one
exception: when a consed head reads a loop parameter, the accumulator stays in the arena, because
that sibling's predecessor is released at the same back edge. A self-call that starts the list
afresh (`[first]`, or `first :: []`) with elements reading no loop parameter holds nothing of the
predecessor, so beside self-calls that hand the parameter on it keeps the list a choice accumulator
(`GRC_NO_RESETACCUMULATOR`): left in the arena, each fresh start stored a reference-counted element
built from a call's parts in an arena cell that nothing released. An arm of a match over a call's
result that hands on a value its own pattern bound (`match lookup(name)(saved) with Some(si) -> si |
None -> []`, the saved table of a jump target taken at its label) counts as an accumulator arm too
(`GRC_NO_CALLPARTACCUMULATOR`; both stages): the join takes a reference of its own to the part, a
retain when it is reference-counted and a copy when it is not, so nothing is assumed about where the
callee placed its result. In stage 0 the callee may be any function, a loop parameter included, the
arm may have a guard, and it may hand on a local value bound outside the match (not a loop
parameter), each joined with a reference of its own (`GRC_NO_COMPUTEDCALLPARTARM`); stage 1 still
admits only a named callee, an unguarded arm and the pattern's own binding. Left in the arena, the
known and saved tables of the optimizer's branch-folding loop took each helper's owned result and
never released it. When such an arena parameter remains, a join that becomes the parameter (the
value of a `let` the self-call passes on, or the self-call's argument written in place) and mixes a
reference-counted arm with an arena one copies the reference-counted arm into the arena, releasing
it when the arm owned it, instead of copying the arena arm onto the reference-counted heap: the
parameter releases nothing it is given (`GRC_NO_ARENASUCCESSORJOIN`; both stages). Such a fresh
start places a string accumulator beside it on the reference-counted heap as well, so the loop's
string promotion leaves alone a concatenation that the exit's join normalization already retained or
copied (`acc + fromInt(length(table))`; `GRC_NO_NORMALIZEDARMCONCAT`): promoted, it became a fresh
reference-counted string the normalization retained and nothing released. A list whose every
self-call hands on its consumed tail, or a single cons cell onto it (`((x :: xs) :: rest, same) ->
walk(xs :: rest)(same)`), at least one the cell and its head reading no loop parameter, is a choice
accumulator too (`GRC_NO_CONSEDTAILREBUILD`): matched in a tuple, the list is a counted copy, and
left in the arena the rebuilt cell kept the references its parts were retained with for it, which no
later iteration released. A tail matched out of the parameter alone counts the same way
(`GRC_NO_CONSEDTAILANYMATCH` counts only a tuple scrutinee's): placed on the reference-counted heap,
its successor's cell releases the duplicates it took once the back edge has copied it. A choice
between such cells, an arm of which may hand on the consumed tail itself (`walk(if x > 2 then (x - 1
:: xs) :: rest else xs :: rest)`), hands on the same list whichever arm runs and counts as a cell
(`GRC_NO_CONSEDTAILCHOICE`). An arm handing on the bare tail (`else rest`) retains that pattern
binding before the binding's scope releases it, so the arm hands the join a reference of its own
whenever the binding's root parameter is placed on the reference-counted heap, at the loop's entry
or by its back edge, in both stages; under an arena root the retain stays an identity marker and the
arm a plain read. A chain of two or more cells pushed onto the consumed tail (`walk(targets(name) ::
more :: rest)`, a worklist's push) counts like a single cell in stage 0: the back edge copies every
arena cell of the chain down to the counted tail, so each of them borrows its parts as the first one
does (`GRC_NO_COPIEDCHAINCELLS`). Stage 1 still counts a single cell only, since the cells below the
first keep references there that nothing releases. In a list of lists of copy-type values the inner
cells of such a successor (`walk((x - 1 :: xs) :: rest)`) are copied with the outer cell, and their
counted suffix is shared with a reference of the copy's own, so they borrow their tail as the outer
cell borrows its parts (`GRC_NO_COPIEDINNERCELL`). A successor known to be copied only once its
types resolve (a loop over unannotated parameters) keeps the duplicates its cell took for its head
and for its tail until the copy and then releases them (`GRC_NO_LATECOPIEDCELLTAIL` for the tail's).
A binder matched out of a tuple scrutinee on the reference-counted heap at a parameter's own
position and handed back to that position (`(_, same) -> walk(..)(same)`) is passed as the parameter
itself (`GRC_NO_TUPLEBINDERPASSTHROUGH`): the binder is the tuple's counted copy, and a list
parameter left in the arena took it over with a reference nothing released. A cons written as an
updated field of a record successor (`state with labels = name :: state.labels`) is copied when a
record parameter on the reference-counted heap normalizes the arena record at the back edge, string
heads copied outright and other parts retained by the copy, so the duplicates the cell took are
released after that copy (`GRC_NO_RECORDFIELDCELL`). A cons written as a field of a record literal
successor (`State(labels = name :: state.labels, current = state.current)`) is the same cell when
the record's type is copied by its normalizer, and its duplicates are released after the copy too
(`GRC_NO_LITERALFIELDCELL`); a literal the back edge copies inline already releases its children
after the copy, the cell's parts among them, so its duplicates are not released a second time. The
literal's cells are copied at the back edge like a cons cell's, so a head produced right there keeps
an owner of its own, released once the copy holds its reference (`GRC_NO_COPIEDLITERALCELL`). A
tuple that holds a reference-counted element is placed on the reference-counted heap with its arena
siblings copied there, so that whoever matches on it releases all of it; an arena tuple releases
nothing, and a reference-counted value stored in one is stranded. A list whose elements hold `Bytes`
is placed the same way whatever its heads' provenance: its cells are reference-counted regardless (a
borrowed view is materialized or stays uncounted inside the cell), and a list left in the arena for
an unproven head (a record literal, a let-bound value, a helper's result) retained its result at the
loop's exit and never released the list it built (`GRC_NO_UNGATEDBYTESLIST` restores the provenance
gate).

A chain pushed at once onto a list parameter (`a :: b :: acc`) is reference-counted cell by cell.
A cell whose head the arena would keep (a pattern-bound or borrowed value) gives that head a
reference of its own, or a copy when it is not counted, so the cell can follow the counted cell under
it. That holds for the innermost cell too, whose tail is the parameter itself: left in the arena it
kept every cell before it there, and in `fresh :: item :: acc` the fresh head's cell, stored in the
arena, lost its buffer at every step (`GRC_NO_CHAININNERHEAD`, and `GRC_NO_CHAINRCTAILHEAD` for the
outer cells).

Classifier B consumes that placement decision as its representation authority.
Resolved argument layout and concrete per-edge facts still determine whether
`GetTcoCopyOutKind` and the `TcoBackEdge*` machinery can copy, reset, or compact
that particular value. Arena self-containment is one input to this downstream
reset decision, not a substitute ownership classifier.

Reuse entry-copy elision and runtime-managed call-result placement retain
immutable records of the decision facts they consumed and their outcome,
including the concrete runtime-manageable result-type predicate used by the
latter. Evaluated and positive fact sets distinguish a provenance rejection
from a concrete layout rejection without recomputing either decision. This is
reporting metadata only: it neither changes the decision nor exposes lowering's
mutable analysis dictionaries. `PerceusLifetimePlacement` then moves ordinary
lifetime operations from lexical anchors to control-flow-precise positions:

- an owner is moved when its sole reference transfers;
- `RcDup` is emitted as late as possible when ownership splits;
- `RcDrop` is emitted after the last use or at the start of a branch where the
  owner is dead;
- match payloads receive their own reference before a parent is consumed;
- a back edge into the block that defines an owner ends the owner's life on that path: the block
  binds the next iteration's own reference, so the owner is not live around the loop. A tuple
  parameter bound by one irrefutable pattern at the loop head (`match pair with | (xs, extra) ->
  if ... then ... else go((xs, extra))`) defines its owners in the loop's first block; read as live
  around the loop, each iteration's protective references were never released, and the loop kept
  the whole graph (`GRC_NO_REDEFINEDOWNERBACKEDGE`);
- TCO back-edges drop replaced owners, and function exit transfers the returned root while dropping
  every other active owner. When an active TCO parameter is stored inside a returned tuple or ADT,
  construction retains the field reference before the parameter owner is dropped; this applies even
  when post-body inference is what first proves the parameter runtime-managed. The exit compares the
  result with each parameter at run time and transfers the one it equals, unless the result already
  holds a reference of its own: one it just produced, or a join every arm of which hands over its
  own reference (a list moved out of a call's result tuple). Such a result may still be the very list
  a parameter holds, which the exit then releases like every other parameter. A fixpoint loop
  returning the list its helper handed back in a tuple otherwise kept one reference to it per call
  (`GRC_NO_FRESHEXITRESULT`). A join every reaching arm of which stores a retain it just took
  (`let next = settle(xs) in if done then next else loop(next)`, where the helper may hand its
  argument straight back) holds a reference of its own the same way, and so does a result the loop's
  scope copies out to the reference-counted heap, since that copy retains a list already there: a
  fixpoint over a table that stops changing kept the whole table once per call
  (`GRC_NO_RETAINEDARMJOIN`).

A task frame carries its own ownership description. The transform publishes
where it saves each value; lowering turns those offsets and the capture words
into slot descriptors and, when the frame owns references, generates a frame
dropper that releases each owned word and clears it. Scheduler completion,
`ashes_cancel_task` and spawned-task reaping each run it, so a cancelled or
abandoned task releases what it held without any path releasing it twice. A
task still pending when the outermost `ashes_scheduler_run` returns (a spawned
task suspended on a sleep or a socket, one that never completes) is abandoned
there: before the run drops its lists it walks the parked leaves and, from each
one not completed, the waiter words upward, and runs the frame dropper of every
task on the way, stopping at a completed one
(`GRC_NO_ABANDONEDFRAMETEARDOWN=1`, read at compile time, on all four targets).
An inner run leaves the lists to the run around it. A program that ends through
`Ashes.IO.exit` inside a run does not pass this point: the frames of its
suspended tasks stay, as the next section says of coroutine bodies.
Completion runs the dropper before the awaiter reads the result, so a captured
word the result can share (its value flows into the returned value and the
result's type can hold a part of the capture's type) is not released there: the
frame keeps that reference rather than free a value the result points into.
When an awaited operation closes a socket, it first walks its waiter chain. Each
frame relinquishes the matching direct socket cleanup before the operating
system can reuse the handle. Other frame words retain their teardown obligations.
Only the task body itself is placed by the coroutine rules. A function the body
calls, and a lambda written inside it, returns before the body can suspend, so
nothing it holds is alive across an `await`: it is lowered under the ownership
contract of ordinary code, for its callers in tasks and outside them
(`GRC_NO_ASYNCCALLEECONTRACT=1` restores the earlier rule, which placed every
function reachable from an `async` body as coroutine code and left the lists it
built to nobody).

A suspending body follows the contract too (`GRC_NO_ASYNCBODYCONTRACT=1` restores
the older rules there). A call's owned result sits in an owned slot of the body.
At its end the body makes its value independent of the slots, as a function
does at its return, releases them, and copies the value into the task's region,
releasing the reference-counted original: nobody owns a task's result. An owned
slot alive across an `await` is a saved local of the frame; the frame dropper
releases it, behind the same test of its representation the body uses, when the
task ends while suspended (a race loser, a cancelled or reaped task). Resuming
clears the frame word, so the body and the dropper never both release it. Under
the contract a reference-counted value in a saved word can be borrowed (a view
of an owned text, a part read out of an owned record), so its representation no
longer says that the frame owns it: a saved temp or local is frame-owned only
when the body itself releases it, by a release of that temp, a synthesized
dropper called on it, or a release loop walking it. A viewing builtin's new
argument is bound by a let of its own in such a body, as in a function, and a
scope of the body copies a result that may view a value before it releases the
value (`GRC_NO_TASKBODYVIEWCOPY=1` restores the earlier behaviour: no such
binding, and a viewed value kept for the program's life, one text per
`match Ashes.Text.uncons(label(n)) with ...` a body ran). A result the arena
copy cannot reproduce still keeps the value it may view. A closure a call
returns is asked for whole in such a body, as in a function, and kept in an
owned slot (`GRC_NO_ASYNCBODYCLOSURERULES=1` declines the request there again).

The looping coroutine of an async `let recursive` helper follows the contract as
an ordinary loop does (`GRC_NO_ASYNCLOOPCONTRACT=1`). Its loop context is built
from the helper's own parameter facts and the types of the parameters it binds
(`GRC_NO_ASYNCLOOPPARAMETERTYPES=1` leaves the types unrecorded, as they were:
a cell consed onto a list parameter in one arm only then kept a reference the
back edge's copy took again); its parameters are placed, normalized in
front of the restart label, replaced at the back edge and released at the exit
by the code an ordinary loop uses, and the back edge's arena reset and reclaim
carry the coroutine-loop flag, so a task interleaved with others skips them. A
value a scope of the turn owns is released by the scope's own release, which
lifetime placement moves in front of the back edge; the release of a value the
scope's result may view is not placed, so the back edge releases that one, as an
ordinary loop's does (`GRC_NO_ASYNCLOOPTURNOWNERS=1`: a text split in place in
a turn and read after an await stayed, one a turn). Neither is a release that
walks a record's, tuple's or list's parts, nor that of the references an arena
cell's binding took: the back edge releases those, and clears the slot of the
first kind, which the frame would release again
(`GRC_NO_SUSPENDINGLOOPTURNGRAPH=1`). A
parameter the body never reads starts empty and inactive. A closure parameter
is not placed: it stays the arena value it was, because the rules that keep a
counted closure across a back edge have no part for a loop that suspends (one
such loop released a closure twice). A reference-counted
parameter saved across an `await` is a frame word guarded by the word of its
active slot: the frame dropper releases it only while the loop owns it, since
the exit that would release it is never reached by a task that ends suspended.

A loop that keeps an owner for an arena value, or the old value of a closure
parameter a successor may borrow, pushes it onto a list released when the
function returns. Such a list is cut at the back edge where the rounds that may
still reach a value are bounded (`GRC_NO_NEXTROUNDREACH=1` keeps every list
whole). A round receives earlier rounds' values through the loop's parameters
only, so the bound is the longest path of flows between parameters, a flow being
a successor that names another parameter or a name bound from it; a flow that
returns to a parameter, a coroutine body, or a body with a handler or an
operation gives no bound and the list is kept. A parameter a back edge hands on
by its own name holds what it held: that is no flow, and such an edge is not
counted, so the bound is in back edges that hand no holding parameter on and the
lists are cut at those (`GRC_NO_HANDEDONPARAMETERSTAYS=1` takes it for a flow
again). The scope of the self-call decides whether the name is the parameter: a new
value a match or a let bound to the same name replaces it, and the edge is
counted (`GRC_NO_REBOUNDPARAMETERNAMEISNEW=1`). A parameter every back edge hands on as it is holds
the value the loop was entered with and nothing a round made, so it is no holder at all
(`GRC_NO_UNCHANGEDPARAMETERHOLDSNOROUNDSVALUE=1`). A parameter placed reference-counted whose type
is admitted whole owns every value it points to, where every back edge normalizes its successors: it
ends a path of flows as one step, whatever it hands to itself or to another such parameter
(`GRC_NO_COUNTEDPARAMETEROWNS=1`). It stays an ordinary holder when it flows to a parameter that
takes no references. A closure parameter kept in the arena takes them: a successor that names the
counted parameter is copied, as the next paragraph says. With a bound, a counted closure an arena
closure of the round captures is kept by a reference on such a list instead of copied to the arena
(`GRC_NO_BOUNDEDOWNEROVERARENACOPY=1`). A counted closure the function itself captured is the same
in every round, so a call's arena answer that may hold it needs one reference on such a list however
often it is handed out (`GRC_NO_CAPTUREDCLOSUREKEPTONCE=1`), and so do all the arena cells the loop
builds over it (`GRC_NO_CAPTUREDCLOSUREOFLOOPCELL=1`).

An arena closure handed to the next round that may name a part of a counted
parameter the same back edge replaces is copied onto the counted heap before the
old value is released, so its environment owns what it captured
(`GRC_NO_SUCCESSORCLOSUREBESIDEREPLACEDPARAMETER=1`). The same holds for one that
may name a part of a value the round itself owns: the round's reference to the
value is then released at that back edge, where every successor able to hold a
part of it is found at run time to own its captures
(`GRC_NO_SUCCESSORCLOSUREOVERROUNDVALUE=1`). A closure whose copy would
not own its environment stays in the arena, and the old value it reads is kept by
a reference on a list of the kind described above
(`GRC_NO_REPLACEDPARAMETERBEHINDARENACLOSURE=1`).

One body stays with the older rules: one that completes without suspending. It
is lowered inside the function creating the task, keeps every value in the
arena and owns no counted one, while the functions it calls follow the contract.
Its calls therefore ask the callee for the arena form of a result
(`GRC_NO_OLDERRULEBODYARENARESULT=1` takes the counted result instead: nothing
released a call result matched on directly, and a part of a `let`-bound one
returned as the task's value was read after its release): the callee copies its
result into the arena and releases its own, and the caller drops the static
claim that the result is counted. A result holding a closure comes back counted
however it is asked for, so the call itself copies it into the arena, each
counted closure as its arena copy, and releases it where the callee's answer
says it was handed over
(`GRC_NO_TASKBODYCLOSURERESULTCOPY=1`). The same holds for a suspending body lowered
with `GRC_NO_ASYNCBODYCONTRACT=1`. A
handler given to `serve`, `serveParallel` or `serveTls` is ordinary task code:
those start reactor processes, not threads, so its frame is never resumed on
another thread, and its body follows the contract.

A text a runtime operation reads (the text of a `send`, the url and body of an
HTTP request, the host of a `connect`) is read by the operation's task until it
completes. When the text is a value nothing else owns (a call's result written
in place), the task takes it over (`GRC_NO_TASKOWNEDTEXT=1` leaves it, one cell
a send): it is stored in one of the two owned text words behind the header of
the leaf task, and the task's teardown word names one shared function that
releases and clears those words. The scheduler runs the teardown when the task
completes and when it is cancelled, after the operation itself is torn down, so
it makes no difference whether the task is awaited at once, bound first, handed
to `all` or `race`, run by `Ashes.Task.run`, or cancelled while its send is
pending. A text something else owns (a name, a part of a record or list bound
by a name) stays its owner's. When it is a reference-counted text the task
takes a reference of its own, kept in an owned word and released by the same
teardown (`GRC_NO_OPERATIONTASKRETAINSTEXT=1`), so a task handed out of the
owner's scope (returned by the function that named the text) still reads live
bytes. The task also holds the owner as a borrow does:
lifetime placement treats the task, and whatever the task is handed to (a
spawned copy, an `all` or `race` over a list holding it, a forked or joined
handle), as an alias of the owner, so the owner's release lands behind the
last use of the task, an `await` of it included, never right behind the
instruction creating it (`GRC_NO_OPERATIONTASKKEEPSTEXT=1`; without it a
pending send read freed bytes and a cancelled one crashed on a large text). A
text live across the `await` is a saved local the body releases, so a
cancelled frame releases it. A task that is created and never started is torn down by the binding
that holds it: a `let` whose value creates the task, and whose name is used
only as the operand of an `await` of the same body or not at all, keeps the
task in an owned slot of its own kind, released like every owned slot (at the
scope's end, at a back edge leaving the scope, at the function's exit) by
running the task's teardown unless the task has completed
(`GRC_NO_UNSTARTEDTASKSLOT=1`, one cell a task). The operand of an `await`
may also choose the task: the name as the whole result of a branch of an `if`
or of an arm of a `match` that is the operand counts as awaited there, and the
task of the branch not taken is torn down by its binding
(`GRC_NO_UNSTARTEDTASKCHOSEN=1`). A task bound and used in any
other way (handed to a combinator, to `spawn`, to a call, chosen by an `if`
outside an `await`'s operand, captured) may be pending in the scheduler and is left alone: never
started, it keeps its text. With the first switch set, an operation written as the operand of the
`await` itself still has its text released behind the `await` (`GRC_NO_AWAITEDOPERATIONTEXT=1` turns
that off as well; with both a keep-alive server grows by its response for every request).

Under the older
rules a list the body returns is copied into the task's region and released
cell by cell behind the copy (`GRC_NO_TASKRESULTLISTCELLS`), an empty list
having no cell to release (`GRC_NO_EMPTYTASKRESULTLIST`).

A coroutine is placed before its state machine transform rather than by the
program-wide pass. On the linear body an `AwaitTask` is an ordinary control-flow
edge, whereas the split form suspends by returning to the scheduler and resumes
through a later invocation, so its dispatch chain carries no suspend-to-resume
edge for placement to follow. The emitted coroutine records
`IrFunction.LifetimesPlaced` and the program-wide pass leaves it alone. An owner
live across an await is saved and restored by the transform's existing liveness
because its placed drop counts as a use.

Affine string accumulation gives `ConcatStrTip` a consuming ownership contract
when its accumulator is runtime-managed. Extending in place transfers the same
reference; allocating a larger reservation copies the bytes and releases the
old reference. This conditional implementation still presents one uniform
"consume left, produce target" contract to TCO parallel assignment, preventing
both a predecessor double-drop and a retained old reservation.

Self-hosted resource-containment and unresolved-type classification use a per-query worklist
with shared visits keyed by complete instantiated types. Shared branches are expanded once
instead of once per path; regular cycles terminate without caching a path-local negative answer
as a fact about a type. An ancestor reached at different generic arguments switches to a
path-aware worklist preserving the existing name-cycle cuts. This worklist shares an exact
type visit only when an earlier visit has a subset of its blocked ancestor names, so all paths
available to the skipped visit remain covered. Incomparable ancestor sets can still require
separate expansions; this is not a general linear-time guarantee. The path-aware visited index
first selects the exact symbol ID and type name using nested maps, then compares complete
instantiations and blocked-path subsets only inside that nominal bucket. Neither generic
arguments nor incomparable blocked paths are merged; bucket insertion preserves the previous
newest-first comparison order. This avoids structural equality against unrelated named types
without changing traversal order or publishing negative facts. Nominal visit records own
their retained type/path pair, avoiding growth observed for tuple payloads under stage 1.
Work items retain complete type roots,
and the temporary query state is released through ordinary inferred ownership.
Stage 0 refuses non-regular types before any of these walks. A declaration is non-regular when
one of its type parameters is passed on wrapped (`T(List(a))`, `T(Maybe(a))`) and that flow
returns to the same parameter (`type T(a) = | L(a) | N(T(List(a)))`): one value reaches
`T(Int)`, `T(List(Int))`, `T(List(List(Int)))` and so on, so no walk keyed by the printed
instantiation ends, and a copier or dropper synthesized per instantiation would never be
complete. The test follows the parameters only: each field type that applies a type constructor
adds a flow from every parameter its argument mentions to the constructor's parameter at that
position, growing when the parameter is wrapped; a declaration is non-regular when a cycle of
flows among the declarations it reaches has a growing one. A constant instantiation adds no
flow, however large it is and however it nests (`Maybe(Inner)` whose `Inner` holds a
`Maybe((Int, Int))` is two fixed types, not growth). Every such walk answers conservatively for
these types — not admissible, not
copyable, not complete, unbounded parts — and an existential walk ("may it hold a resource")
answers a re-entry from the type arguments alone. Their values therefore live in the arena
with the old lifetime; a parameter stored into one is neither normalized nor element-specialized
to counted ownership, since nothing in the arena value would release it. Polymorphic recursion
over such a type (a `depth` that recurses from `T(a)` into `T(List(a))`) is rejected by the
occurs check as the language reference states.
General RC admissibility asks only for containment flags and ordered child type/drop-kind
pairs. It uses `classifyHeapAdmissibility` for generic or uncached types rather than eagerly
computing unrelated copy/reuse layouts and child copy kinds. A monomorphic cache hit projects
the same facts from the existing full layout; eligibility guards and cycle rules are unchanged.
Copy-plan queries similarly use a dedicated `HeapCopyPlanFacts` view on cache misses: shallow
copy eligibility, the four runtime-layout flags consulted by the planner, arena deep-copy
eligibility, and ordered constructor/field/type/drop-kind children. The view omits child copy
kinds and unrelated root drop/reuse/rejection classifications. Settled monomorphic full-cache
entries remain authoritative through projection. Constructor order, recorded contract answers,
inline-plan recursion, and the general-RC normalizer fallback retain their existing decisions.
Named-root copy-plan and dropper queries share constructor groups, recordness, and a resource
query within that classification's immutable environment. A completed regular resource-free
walk supplies exact negative facts for its visited named types; a changing-instantiation
fallback supplies a negative only for its queried root. Recursive layout gates consult these
facts through symbol-ID/type-name buckets followed by complete instantiated-type equality.
Root constructor and record facts additionally require exact root identity. The context owns
its retained type roots, ends with the classification, and never caches layout answers or
changes the nominal ancestor paths used by recursive layout checks.
The general-RC admissibility lowering query shares pending work across branches and falls back to its original path walk
when display-based cycle keys would merge distinct instantiated types. Completed root answers
are cached by exact type in a bounded, function-local list; substitutions, layout facts,
declarations, and inference defaults invalidate that list. Dropper synthesis separately caches
a drop-specific view within one immutable type environment, sharing it with nested synthesis
and discarding it at the top-level synthesis boundary. The view preserves containment flags,
shallow-copy eligibility, the four relevant runtime layout flags, and ordered child ownership
descriptors. It omits child copy kinds and unrelated reuse/deep-copy support queries. Existing
full layout-cache entries remain authoritative and are projected before the dedicated cache
is consulted. Both caches use exact instantiated type identity within symbol-id buckets.
Within that synthesis, admissibility queries project the containment flags and ordered
child type/drop-kind pairs from an existing exact-type layout-cache hit. A miss still
uses the dedicated admissibility classifier. Path-dependent admissibility answers are
not cached, and neither cache keys nor classification environments change.
Tagless-layout decisions prepare a constructor-shape index once for the declaration's complete
scheme environment. Resource traversal looks up only the matching type name before substituting
its generic fields, preserving constructor order and the existing name-based ancestor cuts.
The index is rebuilt for each declaration decision and does not outlive that environment.
Heap constructor groups are accumulated in a local index keyed by both symbol ID and type name,
then returned in first-seen group order with constructor fields in declaration order. This avoids
rebuilding the preceding group-list prefix for each constructor without reusing renumbered
groups across declarations. Scope-copy decisions and internal shallow-copy checks ask a dedicated
predicate, so a negative shallow answer does not calculate an unused deep-copy classification.
Child projections likewise avoid unrelated root classification. `classifyHeapChildren` returns
the same ordered field descriptors as full classification; `classifyHeapChildTypes` returns only
their types without computing child drop/copy kinds. Both resolve zero-cost wrappers first,
instantiate generic constructor fields at the use site, and preserve a list's element and
self/tail edges. Lowering projects settled monomorphic cached facts before using either narrow
query on a miss. The type-only view is used by bounded-copy and general-RC reachability walks;
their path guards and ownership decisions are unchanged, and path-relative answers are not cached.
`heap-shallow-copy-equivalence` and `heap-classification-plateau` compare the projections with
full facts; `scripts/selfhost-dev/render-heap-child-projections.sh` extracts the Core query
boundaries for cache-authority and fresh-state regression checks.
Lowering also indexes raw constructor layouts by constructor name and result-type name. The
constructor lookup retains the first declaration; type buckets retain declaration order.
Replacing the layout list rebuilds both indexes, while inference and generic substitution
remain at the use site. Dropper preparation separately indexes its freshly renumbered definitions,
preserving first-seen type IDs and rebuilding when the definition environment changes.
The constructor index also retains an ordered field view for a result-name bucket only when
every constructor scheme is unquantified and contains no inference variables or rigid parameters.
Instantiating these closed schemes and applying any substitution leave their fields unchanged,
so declared-field and instantiated-field queries may share this view across fresh-variable supplies.
One open or generic constructor disables the view for the entire bucket. Layout replacement
rebuilds it with the other constructor maps; generic/open queries retain fresh instantiation and
resolution at the use site. This is a field-list cache, not a cached containment or lifetime verdict.
Heap classification retains exact `(symbol ID, type name)` maps for constructor groups and
first-constructor record status in prepared environments. Incremental declarations extend those
maps with the same first-match behavior as the ordered lists; unprepared environments retain
the list-backed path. Lowering's field-name index preserves layout order and does not duplicate
a layout whose field-name list repeats a name. All structural synthesis entry points reuse the
prepared type-ID map rather than searching the ordered ID list for each nested type.
The constructor index uses a nested field-name walk that threads the complete index
through record updates. Unchanged fields retained into an arena call argument remain
tracked after completed normalization branches within that argument: every preceding
jump and switch target must already be defined before the retain. Open conditional arms
still reject the proof. Once the callee's result owns its references, the existing call
cleanup releases those temporary field retains (`GRC_NO_ARGRETCLOSEDREGION`, stage 0).
A blanket rejection of any earlier label missed these retains and leaked the old field
maps. The original nested builder is flat at two round counts in stage 1, so this case
needs no mirrored rule or source-level representation workaround.
Type resolution maintains separate maps for name resolution, parameters, provenance IDs,
zero-cost representations, and external destructors. These have different shadowing predicates:
for example, a nominal declaration does not hide an older external destructor from an
external-only query. Updates retain the original declaration lists for ordered enumeration.
`bash scripts/selfhost-dev/list-classification-callers.sh` lists classification entry points
and wrapper references with their enclosing source functions. Resource-only and arena-deep-copy
queries compute their respective predicates without constructing unrelated drop, child-copy,
or reuse facts. Core resource queries first project any settled monomorphic answer. Callers
whose layout requires exactly one constructor check that condition before classifying it.

Completed function reach summaries have a separate index of per-argument reach counts, selected
by the resolved function identity. Call lowering and flow flags reuse those counts rather than
scanning reach paths for each argument query. Specialization candidates retain their earliest
declaration in a prepared name index; successfully registered top-level closure references
update a separate newest-entry index. Ordered lists and lexical/frame restoration retain their
existing semantics.

Returned-closure stage labels are stored directly in a persistent name map. Both registration
sites replace the previous value, preserving the former prepended-list lookup's newest-entry
semantics. Nested lowering carries the completed map back through the existing outer-frame
restoration. Call-result placement and bounded curry-chain reachability share it, so each hop
looks up one label without scanning every previously compiled function.

These are compiler-internal operations. Resource ownership is separate:
`CleanupResource` closes or reaps files, sockets, processes, declared opaque external resources, and
resource-bearing closures and remains governed by the `ASH006`-`ASH008` diagnostics. A declared
external resource carries its destructor symbol, library, ABI signature, and per-parameter
borrow/consume metadata from frontend declarations through semantic ownership analysis into the IR;
the backend emits automatic cleanup through the same external-call machinery as an explicit call.
The self-hosted compile pipeline also forwards declared symbol/library pairs from that IR to the
ELF linker. Explicit libraries take precedence over runtime defaults. Only undefined symbols in
the emitted object produce dynamic imports, so unused declarations do not add library dependencies;
an unresolved symbol with neither a declaration nor a runtime default remains a link error.
An external `FfiBuffer(T)` parameter has source type `List(T)` but records a distinct call-scoped
buffer shape in IR. Immediately before the direct native call, the backend counts the immutable list,
allocates a target-pointer-width contiguous array in the current stack frame, walks the list again to
copy each opaque handle, and passes the array address. Empty lists pass null. The address never exists
as an Ashes value and the declaration cannot be called indirectly, returned, pointer-nested, or used
with affine resource elements, so its storage cannot escape the call boundary.
The self-hosted emitter mirrors this count/allocation/fill sequence in `IrCodegen.External.ash`;
its temporary native array neither retains nor releases the borrowed handles.
An external `out T` parameter is likewise a declaration-only call shape and consumes no Ashes
argument. The compiler creates a naturally aligned, pointer-sized stack slot initialized to null,
passes its address to the native call, and loads it exactly once after the call. Null materializes as
`None`; a non-null opaque handle or pointer materializes as `Some(value)`. A non-void native result
comes first, followed by out results in declaration order; the source result is the sole component
directly or a tuple when there are multiple components. A non-null declared resource produced through
an out slot is a new owned affine value and participates in the same automatic cleanup as a direct
resource return. The native status value is never interpreted.
An external `FfiStr` result remains a raw pointer only inside the direct-call lowering sequence. The
backend performs a bounded NUL scan, validates UTF-8, and copies successful bytes into a fresh Ashes
string. Conversion failures are explicit `Result` errors. Borrowed pointers are never freed; an owned
non-null pointer is passed exactly once to its declaration-validated external destructor after the
copy or failed conversion and before the result becomes visible to Ashes. Nullable returns and
string-valued out slots materialize null as `Ok(None)`.
The self-hosted backend implements this boundary in `IrCodegen.ForeignStrings.ash`, including
the 1 GiB scan bound and strict UTF-8 continuation bounds. `CoreExternalLowering` makes an out
string nullable while preserving its declared ownership and destructor; it must not silently
turn an owned out string into a borrowed one. The external-symbol scan includes destructors used
only by `CopyFfiString`, even when there is no explicit source call to that destructor.
`Ashes.Ffi.copyBytes` is the sole trusted escape hatch from a raw foreign byte range into an ordinary
managed value. Lowering emits `CopyFfiBytes` after the pointer and `u64` length have been evaluated.
The backend accepts null only for zero length, rejects lengths above 1 GiB with `Error` before pointer
access, allocates an owned `Bytes` value, and performs one immediate copy. Because the owning resource
remains live through the instruction and ordinary cleanup follows it, no foreign pointer is retained
in the resulting value. The private LLVM facade uses this sequence for
`LLVMTargetMachineEmitToMemoryBuffer`: the memory buffer is an affine resource, its start and size are
borrowed reads, and `LLVMDisposeMemoryBuffer` runs after the object bytes have been materialized.
Pure `Ashes.Byte` patch operations use copy-on-write lowering. Update inputs are normalized into the
reference-counted heap. A freshly produced, unaliased update temporary is patched in place and
forwarded; a named, borrowed, or non-RC value is copied before patching, so aliases retain their
original bytes. Fixed-width setters and linker-oriented range copies therefore keep language-level
immutability while avoiding a full buffer allocation for every patch in a linear ownership chain.
Process cleanup closes all pipes, terminates a child that is still running, and then reaps it on Linux
or waits for and releases its process handle on Windows.

### RC allocation and layout

An RC-managed allocation starts with a 16-byte header followed by the existing
value payload:

```text
allocation base  -> [reference_count:i64][allocation_size:i64][payload...]
value pointer    --------------------------------------------^
```

The public value pointer still addresses the legacy payload, so field/tag
offsets do not depend on whether a value is RC- or region-managed. New RC cells
start at count 1. `RcDup` increments the count. `RcDrop` decrements a shared
cell; on the last reference it first releases owned children through the
type-directed drop path, then releases the cell. Both operations are
region-tolerant: a value outside the reserved range has no header to
update, so `RcDup` passes it through unchanged and `RcDrop` does nothing.
Known constructors use
specialized drop paths that avoid unnecessary tag checks; each cell is still
tested for another owner, since a copy may share part of its source (see the
representation test below).

Every RC cell lives inside one address range the program reserves for the RC
heap when it starts (asked for at `0x100000000000`, up to 4 TB; the reservation
commits nothing, memory is committed inside it as cells are handed out). Small
allocations, including the RC header, of at most 4096 bytes come from a dense
per-thread RC bump region inside the range. Released small cells join a
per-thread free list; allocation scans it for an exact-size match before
bump-allocating. Larger cells get their own committed span and return it on
their last drop. Thread teardown releases its RC chunks and any cached cells.
Address space handed out is never handed out again. A program that cannot
reserve the range, or runs through it, falls back to ordinary mappings, which
the representation test below reports as not reference-counted.

All targets reserve the range. Linux maps it inaccessible without reserving
memory for it and commits by mapping over it. Windows reserves it with
`MEM_RESERVE` at an address the system chooses, commits with `MEM_COMMIT` and
gives a large cell's pages back with `MEM_DECOMMIT`; a reservation adds nothing
to the commit charge there, and only the pages a cell needs are committed. A
Windows program compiled with `GRC_NO_WINDOWSRCREGION=1` has no range.

### The representation test

Because nothing but RC cells lives in the reserved range, compiled code can tell
an RC value from an arena, stack or static one by its address alone:
`IsReferenceCounted` compares a value against the range's two bounds. A consumer
that must own a value whose representation lowering cannot see (a parameter, a
field of one, a pattern binding, a call result) tests it: an RC value is
retained, anything else is copied, as it always was before the test existed. The
guarded sites are the RC normalization copies (`CopyOutArena`, `CopyOutList` and
the deep copies built from them), TCO loop entry, and the TCO back edge.

This rests on one invariant: **an RC cell never points at arena memory.** Its
children are RC cells, static data or inline values, so a reference to an RC
root is a reference to a complete owned graph. Two consequences follow:

- A list copy stops at the first RC cell and shares the rest of the list with
  one retain, since everything from there on is already reference-counted. A
  loop that conses onto such a list copies only the new cells.
- A copy may share part of its source, so no value is assumed uniquely owned all
  the way down: a release tests each cell for another owner before freeing it.

The self-hosted backend follows the same model. Its allocator
(`IrCodegen.RcRegion`) reserves the range lazily on the first allocation, keeps
blocks up to 1 KB on per-size free lists and larger ones in whole pages it hands
back to the kernel on release, and falls back to libc when the reservation is
refused.

These debugging aids check the model; all are read by the compiler, so the
program has to be recompiled with the variable set:

| Variable | Effect on the compiled program |
|---|---|
| `ASHES_RC_POISON=1` | On final release, a cached RC cell’s payload is overwritten with `0xDD` before the allocator links the cell into its free list. The self-hosted backend applies this to its own small-block cache. Shared references and cells taken for immediate reuse keep their payloads. A reference taken or released on a freed cell ends the program: `freed cell used` on standard error and exit code 134 on Linux, a panic with the same text on Windows. A freed cell’s count word holds its free-list link, which without the check reads as a large count, so a second release went unnoticed and left the live-cell count right. A closure copied onto the counted heap word for word, because its label has no environment normalizer, ends the program the same way with `closure copied without its captures` when a capture points into a region: the capture would go with that region while the copy lives on. Copies whose holders all keep that region are left out: those of a constrained function's closure result, and those a caller asks for whole of a closure type kept out of counted data. Stage 0 only. |
| `ASHES_RC_POISON=2` | The same, and freed cells of up to 1 KB are never handed out again, so a second release is found even where the cell would already have a new owner. Memory grows with every release. Stage 0 only. |
| `ASHES_ARENA_POISON=1` | Every region release overwrites the bytes it gives back with `0xA5`: `RestoreArenaState` records the cursor it abandons, and the `ReclaimArenaChunks` that follows it, behind the copy-outs that still read the abandoned range, fills from the cursor those copy-outs left up to the recorded one (to the end of the saved chunk when the released range ran on into later chunks, which the reclaim unmaps). A value read after its region was reset then shows an invalid pointer, an implausible length or an unknown tag instead of the bytes that happened to survive until a later allocation. Stage 0 only, all four targets. The fill costs one pass over the bytes released, so a loop that resets its region every iteration pays for what the iteration allocated. |
| `ASHES_ARENA_POISON=2` | Released region memory is never handed out again. With `=1` the poison lasts until the next allocation, and a loop allocates the same shapes at the same addresses each round, so a stale read finds a valid value of the current round. Here a restore leaves the cursor in place, and the reclaim behind it releases everything from the saved cursor to the abandoned one: whole pages become inaccessible, which also gives their memory back, and the rest is filled with a poison word. Every load of a cell's word, a tag, a captured variable or a string's length that finds the poison ends the program with `released region read` on standard error and exit code 134 on Linux (a panic with the same text on Windows); a read of an inaccessible page faults. The chunks of a finished worker or task become inaccessible too. With `ASHES_RC_LEAKCHECK=1` the live count is reported in either case but a fault. Memory stays near the normal build's; time grows with what is released. Stage 0 only, all four targets. |
| `ASHES_RC_VERIFY=1` | Every lowered store into an RC cell checks that the stored value does not point at arena or stack memory, raising `SIGABRT` at the first violating store (linux-x64). |
| `ASHES_RC_LEAKCHECK=1` | The program counts the RC cells it allocates and releases and, when it ends normally or through `Ashes.IO.exit`, writes `ashes-rc-live N` (the cells still live) to standard error. A value kept to the end counts as live, so a leak shows as the difference between one round of the same work and two. The count is updated atomically, so it is exact with worker threads; the cells a worker still holds when it ends are taken out of it before the worker's region is reclaimed. The self-hosted compiler honours the same variable, counting in its region allocator (`__ashes_rc_alloc` up, `__ashes_rc_free` down), so a C string it builds for a system call counts as live where stage 0's arena copy does not. |
| `ASHES_RC_LEAKCHECK=2` | As `=1`, and a second line `ashes-rc-worker-live N`: the total, over all `Ashes.Task.Parallel` workers, of the cells each still held when it ended. A worker ends with its result and what the result reaches; what grows beyond that with the work it did was leaked inside the worker, which `ashes-rc-live` cannot show. Stage 0 only. |

Running the end-to-end suite with `ASHES_RC_POISON=1` set is the quickest way
to surface a latent use-after-free of a counted cell, and with
`ASHES_ARENA_POISON=1` a stale read of region memory; the two can be set
together. The test runner has no per-test directive for either: the variable
is set for the whole `ashes test` run (`ASHES_ARENA_POISON=1 ashes test tests`).

### Complete graphs and copy boundaries

An RC parent may own only inline data, static non-owning data, or independently
owned RC children. When an arena value must escape as RC, lowering normalizes
the complete owned graph rather than copying only its root. A moved child needs
no count change; a retained child receives exactly one `RcDup`.

A closure is such a child when its object and environment are reference-counted.
The packed word at closure offset 16 records that (bit 61, beside the result and
argument ownership bits), and the closure's dropper at offset 24 releases the
owned captures the environment took over: a closure literal whose captures are
inline values beside the entry-normalized parameter it moves into the
environment is a fresh owned child of the record storing it, so the record is
placed on the RC heap and released with its closure. The last `RcDrop` of an RC
closure runs the dropper, then releases the environment and the closure cell; a
shared closure only gives up its count. `CleanupResource` on a closure is the
arena closure's resource cleanup and is a no-op on a reference-counted one. An
RC copy of a closure (`CopyOutClosure`) runs the closure's environment
normalizer, which copies each capture into an owned value and attaches the
dropper to the copy; an arena copy of a reference-counted closure shares the
captures the original still owns and carries no dropper.
Within one outermost copy each source environment is copied once: a normalizer that can copy
several closures keeps a table from environments to copies, handed down through the third argument
of `$env_normalize` and `__rcnorm_*`, and an environment met again gives a reference to its copy. So
a captured closure of a fresh copy may have a count above 1; only the closure the copy answers is
solely owned (`GRC_NO_SHAREDCLOSURECOPIES`).
A closure that outlives the scope of a reference-counted `let` owner it captures (the result of
its function or `let` chain, or an operation arm's post) is an RC closure whatever its body returns:
its environment takes the owner over and an arena-owned capture beside it is copied in, both released
by its dropper. An arena environment would borrow an owner whose release runs first
(`GRC_NO_ESCAPINGCLOSUREOWNS`). The self-hosted compiler makes no RC closures yet, so it still borrows
the owner in both escapes.
Closures enter reference-counted data (a list cell's head, a tuple, record or variant field, a loop
accumulator) only by function type, decided once for the whole program: a function type is
*admitted* when every closure label of the program whose type may be that type carries bit 58 of
its packed word (its environment normalizer copies every capture into a value the copy owns; a
captured closure counts only when its own type is admitted, a greatest fixpoint). Every closure of
an admitted type can then be copied onto the reference-counted heap with references of its own,
so a reference-counted value never holds an arena pointer; data of a type that is not admitted
stays in the arena as before. A label capturing a value of a type variable (a generic function's
closure over its argument) has no such normalizer and keeps its type out, which is the static
decline: no loop accumulator is ever promoted to the reference-counted heap and then met by a
closure it cannot own. A local function that reads nothing of the functions around it is lowered
as a top-level one, declared in front of the item that holds it (`GRC_NO_CLOSEDLOCALFUNCTIONLIFT`;
the compiler's own tables call it `name$localN`, reports and debug information by its name). Some
stay where they are: those of the standard library (`GRC_NO_LIBRARYFUNCTIONSUNLIFTED`), one that
reads the name of the item around it or of that item's group, one whose annotations name a type
variable, and every function of an item that awaits, performs or handles, or of a program that
declares capabilities. What follows concerns these, and among the lifted ones those with a trait
requirement or a closure result of an open type. A local function without annotations (`let f n =
given (acc) -> acc + n` inside a function) would be such a generic function by generalization alone;
when every read of it settles on one closed type it is lowered at that type instead, with no
dictionary parameter, and its closures decline nothing (`GRC_NO_SINGLEINSTANCELOCALFUNCTION`; the
first pass over the program records the reads, and a function read at two types, at an open type or
handed on uninstantiated stays generalized). A local loop is settled the same way
(`GRC_NO_SINGLEINSTANCELOCALRECURSION`), a variable no read fixes taken as any other such variable
is, so the list of partly open values it collects has a layout and is counted. The labels are known
only after lowering, so a program whose lowering asked about a function type for data is lowered a
second time with the admissions its labels allow; the second lowering checks its own labels against
what it admitted and the first lowering's program is kept when they differ (`GRC_NO_CLOSUREDATA`
admits nothing; `ASHES_CLOSURE_DATA_TRACE=1` prints the admissions). `ASHES_RC_VERIFY=1` also checks
bit 58 at every reference-counted closure copy. List cells take closure heads under this rule
(`GRC_NO_CLOSURELISTHEAD`), and a curry stage's closure a `match` or `if` joins from its arms is
copied out like a single stage's when its type is admitted (`GRC_NO_STAGECLOSUREJOIN`). A call's
list of closures of an admitted type has no fixed copy-out, and a callee storing the closure it was
handed in an arena cell (`one (f) = [f]`) left a fresh counted argument with no owner but the
caller, who could not release it while the result read it. Such a result is copied onto the
reference-counted heap at the call: an arena cell is rebuilt with a reference to its counted head or
a counted copy of its arena head, the first counted cell is linked, retained, as the copy's tail (so
a list consed onto a counted one costs its new cells only), and the caller's arguments are released
behind the copy (`GRC_NO_CLOSURELISTCALLRESULT`, stage 0). A counted suffix the callee handed over
in an arena cell is still retained by the copy and leaks, as it did before. A function that returns
such a list as a reference-counted value of its own (another function's result handed on as it is, a
closure parameter's result copied at the return, a join retained to match) says so in the mask of a
caller that asks, so a caller that cannot name it takes the reference over as one that can does
(`GRC_NO_RUNTIMEMANAGEDCLOSURELISTRESULT`, stage 0). A sequential `Ashes.Task.Parallel.both` over a
thunk returning such a list is lowered as the tuple literal of the two applications, whose elements
ask and own what they are handed; the arena pair it built before asked nothing and released nothing
(`GRC_NO_SEQUENTIALBOTHCLOSURELIST`, stage 0). With a list of closures on the left the right thunk
no longer runs on a worker. Tuples, records and variants take closure fields of an admitted type as
reference-counted children (`GRC_NO_CLOSUREFIELD`); a closure value on its own keeps the rules
above. The rules that leave a parameter the caller's when only a closure-field record or variant
reaches it (`GRC_NO_CLOSURERECORDPARAM`, `GRC_NO_CLOSURERECORDSTRINGPARAM`) hold in both cases: an
arena record releases nothing, and a reference-counted one copies its fields into references of its
own as it is built. A curry stage's arena closure that a function or `let` returns over an owned
value it reads (`sumList(makeList(n))`, the stage's closure borrowing the list) is copied onto the
reference-counted heap through its environment normalizer when it has one, so the copy holds a
reference of its own, the owner is released behind it, and the caller owns the closure
(`GRC_NO_STAGECLOSURERESULTOWNS`). A field read out of a counted value a `let` or a match arm
releases at its end (`let r = rec(i) in r.tags`, a record with a closure among its fields) is a part
of that value: as the scope's result it takes a reference of its own ahead of the release
(`GRC_NO_LETOWNERPARTRESULT`). A counted closure an unknown callee answers without handing it over,
and without its header saying that its results are its caller's, is borrowed, and is retained where
the function returns it (`GRC_NO_UNANSWEREDCLOSURERESULT`). A closure capturing a value of a named
type only the general contract's normalizer copies (a recursive syntax tree whose graph holds no
closure) gets an environment normalizer that copies the capture as a call result of the type is
normalized, and a dropper that releases it through the type's general dropper
(`GRC_NO_CONTRACTCLOSURECAPTURE`). A function result of an admitted closure type, or data holding
only admitted closures, that reaches an owned value of the function is copied onto the
reference-counted heap wherever the closure was made, the owned values are released behind the copy,
and the caller owns it (`GRC_NO_ADMITTEDCLOSURERESULTCOPY`). A record of the function's string
parameter beside a closure over it holds the parameter in both places, and the copy takes a
reference for each instead of a text for each (`GRC_NO_STRINGSHAREDBYRECORDANDCLOSURE`). Such a
closure applied where it is made (`make(n)("a")`) is lowered as the `let` it stands for (`let f =
make(n) in f("a")`), whose release follows the use (`GRC_NO_APPLIEDCLOSURELET`), and a lambda under
a `let` applied where it is written (`(let s = f(x) in given (u) -> s)(y)`) as the `let` around the
application, so its closure is on the stack (`GRC_NO_APPLIEDLETCLOSURE`). A closure hands a capture
to its result without a reference (`given (x) -> (x, text)` builds an arena pair pointing at the
text its environment owns), so a `let` owning a counted closure does not release it at its end when
its body applies the closure and yields an unowned value with heap parts: outside a loop the let's
local becomes an owned slot of the function, released behind the function's result or handed over
with it. In a loop the closure sits in an owned slot of the iteration that every back edge empties:
it is released there when no successor can hold a part of what the application yielded (each
successor is an inline value, the parameter handed on as it is, a parameter that path normalized
onto the reference-counted heap, or a value that, followed back through what it was built from, is
never read out of the closure's slot), and otherwise moved onto a list beside the loop that is
released when the function returns unless its result reaches the application's value
(`GRC_NO_APPLIEDCLOSURECAPTUREBORROW`). A result that is itself a closure takes a reference of its
own instead (`GRC_NO_ADMITTEDCLOSURERESULTCOPY`); so does the counted closure a call answers without
handing it over when the closure applied is read out of an owned slot of the function (an element of
a list, an Option or a record it built and matched): the reference is kept in the slot of the call's
handed-over result, moved to the function's result when it is that result and released with the slot
otherwise (`GRC_NO_CLOSURERESULTOFOWNEDCLOSURE`). In a loop that hands such an answer on as its next
state, the applied closure's slot is released at the back edge when every successor that could hold
a part of it is such an answer and is counted at run time
(`GRC_NO_OWNEDCLOSUREBEHINDITSCOUNTEDRESULT`). A closure matched out of a tuple the function built
counts as read out of an owned slot too, the tuple being a counted cell its match scope owns
(`GRC_NO_CLOSURERESULTOFOWNEDTUPLEFIELD`). An `if` choosing between closures that take the same
owner over moves it on both branches, and the branch whose closure does not take it releases it
(`GRC_NO_IFBRANCHCLOSUREMOVE`). The same holds for such a closure stored into an aggregate the
function returns. A reference-counted tuple, record or single-constructor value takes the RC closure
as a child it releases; an arena aggregate (a generic `Option` or a list cell whose layout refuses a
closure child, and a tuple inside one, which then stays in the arena too) keeps an arena closure
whose environment holds an arena copy of the owner, living as long as the aggregate. A second RC
closure taking over an owner the first already took retains it, so each dropper releases its own
reference.

The IR makes every remaining copy operation declare its purpose:

| `CopyOutPurpose` | Meaning |
|---|---|
| `RcNormalization` | Build an independently owned RC graph from an arena/static source. |
| `ArenaScopeBoundary` | Preserve a value across a scheduler/capability scope watermark. |
| `ArenaCallBoundary` | Preserve a value across a scheduler/capability call watermark. |
| `ArenaTcoCompaction` | Keep live loop state while resetting such a region. |
| `IndependentClone` | Explicit `deepCopy`, reuse defense, or worker publication. |
| `ArenaResultBoundary` | A reference-counted result handed to a caller that cannot own one (a generic body applying a closure parameter): the callee clones it into the arena and releases the original. |

A scope that releases a value its result may view (a split of a let-bound string) copies the result
into the arena first. A scope whose result is itself the viewing builtin's call on the bound value
(`let s = trim(text) in Ashes.Byte.fromText(s)`, and the anonymous binding of a text produced in
place: `Ashes.Byte.fromText(build(n))` as a function result, a field, or the value of a `let`
behind another one) is such a scope (`GRC_NO_VIEWINGCALLRESULT`); before, the view left the scope
naming the text the scope had just released. `Ashes.Byte.fromText(s)` is the cell of `s` itself, so
a branch, a cell or a loop's next state holding it takes a reference to `s` as one holding `s` does
(`GRC_NO_TEXTREADASBYTES`), and a view of a value the round releases is copied into a counted text
before it becomes the next round's parameter (`GRC_NO_SUCCESSORVIEWOFROUNDOWNER`). When the result
is a join that owns its reference (normalized, or every arm handing over one of its own: nil, a
value it just produced, a retain it took, or another such join), the join is released behind the
copy (`GRC_NO_VIEWCOPYRELEASE`); before, a path function returning its parts this way leaked the
tuple, its strings and the parts list on every call. A result of the contract's types that has no
arena copy (a record with a recursive child) is normalized onto the reference-counted heap instead,
retained when it already is and copied otherwise, and the values it may view are released behind it;
it is handed on as a value just produced (`GRC_NO_VIEWBACKINGNORMALIZE`, stage 0 only, since stage 1
keeps no such backing). Before, the backing was kept for the program's life: stage 1's optimizer
kept one label table per program this way. An explicit `deepCopy` of a value just produced on the
reference-counted heap (a call's owned result) releases that value once the clone stands in for it,
in both stages (`GRC_NO_DEEPCOPYRELEASE`).

`AllocAdtToSpace` and `CopyOutArenaToSpace` are not general escape mechanisms;
they belong only to the persistent `Map`/`HashMap` region described below.

### Drop specialization and reuse

The optimizer sinks branch-local duplicates and fuses adjacent `RcDup`/
`RcDrop` pairs when no intervening uniqueness observation can see the count.
For a dead matched constructor, `DropReuse` implements the Perceus token
contract:

1. If the cell is unique, release or transfer its old fields and return the
   cell address as the token.
2. If it is shared, decrement it and return null.
3. `AllocReusing` overwrites a compatible non-null cell; a null token allocates
   a fresh RC cell. Its layout discriminator keeps tagged ADTs distinct from
   untagged two-word list cells.
4. Any token not consumed by a compatible constructor is released.

When an old child is also a field of the rebuilt constructor, the unique path
moves that reference. The shared/null path duplicates it because the old shared
parent still owns its field. This is reuse specialization, and it lets pure
recursive code update unique data in place without changing source semantics.
Recursive list-rewriter specializations use the same contract: an entry clone
makes a scalar-element list unique, recursive suffix calls return reused cells
below their call watermark, and each cons rebuild overwrites its matched
untagged cell. Pointer-bearing list heads require an additional conditional
child-transfer proof before they use this path: a unique parent moves each
child, while a shared parent must retain the child before rebuilding. One
strictly local form is proven today: when a fresh arena aggregate feeds an
immediate recursive list rewriter, the rewriter may overwrite both the
untagged spine and single-constructor record heads inside the same arena call
window. The enclosing escape boundary still performs normal whole-graph RC
normalization; the local reused result is never mislabeled as already RC-owned.
The specialization is compiled for arena accumulators only: a call whose
accumulator is the result of a function returning it owned on the
reference-counted heap (`moveBodies(1.0)(makeBodies(3))`) takes the ordinary
call, which reuses the cells it finds unique at run time and releases the
argument behind its result.

### Borrowed parameters, owned results

A value whose type reaches a contract type follows one ownership contract across calls: a function
borrows its parameters and hands its result over owned. The contract types are the named types with
a heap child that only a synthesized normalizer (`__rcnorm_N`) copies, and the single-constructor
records with no fixed copy-out that the entry normalization re-establishes. A function of such a
result type retains or normalizes its result at its return; a caller keeps each call result in an
owned slot and releases it after its last use, at a loop's back edge, or at the function's exit. A
record of the contract is released through one dropper synthesized per type (`__rcdrop_record_N`),
so a loop releasing it at many back edges carries one call each rather than the whole release.
A function whose entry normalizes a parameter its result always reaches owns that value (it adopts
the reference a caller handed over, or copies a borrowed argument), so when it returns the parameter
as it is, its return hands that reference over instead of retaining it as it would a borrowed one.
When it returns anything else, a record, variant or string parameter is released behind the result:
right after the result when the result is reference-counted and only reads the parameter or retains
it, after the result is copied into an owned value when the result is a record or variant, and,
for a string, right after an escaping arena tuple stores an independent copy of it (`let wrap k t =
(k, t)`), since the tuple then holds nothing of the parameter. Without that last case, a curried
helper wrapping its string in a tuple leaked the entry copy of the string at every call
(`GRC_NO_STRPARAMBEHINDRESULT` turns the string case off).

The contract is one calling convention for the whole program. A function that may run while a
one-shot handler's post is pending keeps its values in the arena the post captures unless every
post owns its captures, so a program in which any `handle` can leave a post pending is first
lowered with the contract off everywhere and then lowered a second time with it on and with owned
posts (see owned posts under algebraic effects below). The second program is kept when every post
it built owns what it captures: each post label carries the environment-owned-when-copied bit
(bit 58) in the final program, and every fold of a handle could release its posts
(`GRC_NO_OWNEDPOSTGATE` keeps the first; `ASHES_OWNED_POSTS_TRACE=1` prints the decision and the
reasons a program is declined). What still declines is a post capturing a value of a type
variable's type or a closure of a function type not admitted to reference-counted data, and a fold
whose value contains a closure. Declared or provided capabilities alone leave nothing pending and
do not affect the contract.

A call emitted while its result type is still unresolved (a sibling of a recursive group, say)
requests an arena result, for a caller that could not own one. Once the result turns out to be of a
contract type, the caller owns it after all, so the request is withdrawn: the callee hands over its
reference-counted result instead of deep-copying it into the arena for the caller to normalize back.
Whether it does is read at the call, and a later sibling's result is often settled only once that
sibling is lowered, after its caller. So the compiler pins it: a first pass records each call whose
result type is still open, and the pass that emits the code unifies the call's result with the
type the first pass settled there, right after the call. The call then takes a contract result over
(or normalizes it), and so does the caller's own return when the result flows out. The self-hosted
compiler lowers only the recursive group twice, from the state before the group, and only when the
group's first lowering settled such a call.

A call through a closure that no function or applied lambda names (a function parameter, say) whose
result is a variant outside the contract with no fixed copy-out reads no returns bit and keeps the
result as an arena value. A callee may still have normalized such a result onto the
reference-counted heap (`match lookup(n) with | Some(r) -> r.name | None -> None` joins a field it
read with a fresh `None`), which nothing would then release, so the call asks for an arena result
the same way and the callee copies its result into the arena before releasing its own
(`GRC_NO_UNKNOWNCALLEEARENA` switches this off). A tuple result of such a closure (a callback
returning a string list and a count) asks the same way (`GRC_NO_UNKNOWNCALLEETUPLEARENA`). A lambda applied where it is written (`names |>
(given (xs) -> keep(xs))`) is compiled under its own label just before its call, so its body
verifies its reference-counted result the way a named callee's does, and the list consumed by the
pipe is released with its heads rather than spine-only (`GRC_NO_APPLIEDLAMBDAVERIFIED`). A call
whose result takes a shallow copy-out (a string, or a cell of scalar fields) behind its returns bit
releases a consumed argument with its parts on the bit's arena branch, as a head-copying list
copy-out does: the copy shares nothing with the argument, so a perform's list passed straight to a
callee that returns one of its heads (`first(perform Fetch.get(Unit))`) no longer keeps that head
(`GRC_NO_SHALLOWCOPYPARTS`), and so does a call whose result is a list of scalars
(`GRC_NO_SCALARLISTCOPYPARTS`). The owned branch keeps the spine-only release.

A reference handed over to a closure the caller cannot name, where the result's type has no place
for the argument itself but may hold its parts (a fresh `List(Str)` passed to a `List((Str, Int))`
producer: `instructions |> collectLabelNames |> consume`), used to take the spine-only release at
the call when the callee did not adopt it, leaving one reference on every head for an arena result
that holds the heads as raw references. The record the result is then stored in copies the heads,
and nothing released the originals (stage 1's own `createLabelBlocks` leaked every label name of
every function this way). Such an argument now goes to an owned slot instead, released with its
parts at the function's exit or the loop's back edge, once the function's result or the loop's
successors hold references of their own (`GRC_NO_HANDEDPARTSSLOT`, both stages); a callee whose
result is verified reference-counted, deep-copied or copied with its elements keeps the release at
the call. Where the function's own result stays an arena value that reaches such a slot, the slot
is not released behind it; a slot whose value the result's type has no place for is then released
child-preserving at the return (its cells, not its parts), which is the release the call would have
made, so the shape leaks no more than before the rule.

An arena cell built inside a loop around a newly produced reference-counted list of scalars (a
call's owned `List(Int)` result pushed onto an arena worklist of lists, as a control-flow graph's
postorder walk does with each block's successors) stores an arena copy of the list's spine, and the
original is released right away (`GRC_NO_ARENACELLFRESHLISTHEAD`, both stages). The escaping cell's
owned slot that held such a head before kept only the last iteration's value: each earlier list was
left to a successor that never released it (the `32_16..100` exit class, the successor lists of
every CFG block). Outside a loop the owned slot stays, released at the function's exit.

A function that loops through wrappers of its variant parameter and, in its catch-all arm, builds a
record around the whole parameter (stage 1's `collectCallSpine`: `| root -> CoreCallSpine(root =
root, arguments = [])`) builds that record in the arena with a duplicate of the parameter for the
owning consumer, the return. The return normalizes the record into a reference-counted copy that
retains the field itself, so the arena cell's duplicate was never released (the `32_8` exit class:
the self-call callee's name, once per compiled function). Such a duplicate, of a binding of the
whole loop parameter in a cell built at the loop's result, now goes to an owned slot released behind
the function's result (`GRC_NO_LOOPRESULTCELLOWNERDUP`, both stages; stage 1 keys it on a pattern
binding fact of extraction depth 0). A part matched out of the parameter is released after the copy
by the copy's own rules, and a second release there would free it twice. That holds only where the result
is copied at all: a loop whose result is an arena `Some` around a field of a record matched out of
its list parameter (stage 1's `returnedClosureLabelOf`, `Some(label)`) owns nothing else, so its
return copies nothing and the field's duplicate was never released (the `40_9` exit class, one label
per lowered lambda body). A part's duplicate is kept in an owned slot when the cell it is stored into
stays in the arena, which makes the return copy the result and release the duplicate behind the copy;
the slot is withdrawn again at the return when the result is copied or normalized anyway (a contract
type, a reference-counted result, or any other owned value), where the copy's own rules settle the
part (`GRC_NO_LOOPRESULTPARTOWNERDUP`, both stages). A cell placed on the reference-counted heap owns
its field and takes no slot. The same function's other
arm conses a part of the parameter onto the rebuilt record's list (`arguments = argument ::
arguments`): the arena cons cell, itself a constructor argument of the result, takes a duplicate of
its head that the return's copy retains again. That duplicate goes to an owned slot too
(`GRC_NO_LOOPRESULTFIELDCELLHEADDUP`, both stages), but only for a cell built as a field of a
constructor at the loop's result: applied to any result-position arena cell it released heads a
caller still reads, and stage 0 miscompiled stage 1. A record update of the loop parameter at the
loop's result (`fn with calls = target :: fn.calls`) builds the same kind of arena record with a
retain of each unchanged field, which the return's copy retains again; those retains go to owned
slots released behind the result too (`GRC_NO_LOOPRESULTUPDATEFIELDDUP`, both stages).

A value of an `external type` with no destructor is a foreign handle the program only passes along:
one word copied like an integer that needs no release (`IsOpaqueHandleWord`; stage 1's
`resultSurvivesReset` and the layout classification's `canArenaResetLayoutIn`). It used to keep every aggregate holding one outside the contract, so stage
1's own `CodegenContext`, a record of LLVM handles beside the label blocks, was returned as an arena
tuple that kept the label-name list's owned slot to the end (the `56_26` exit class, ten strings per
compiled function). Such a record is now a contract value, normalized at the return like one of
integers, and the slot is released behind it (`GRC_NO_OPAQUEHANDLEWORD`, both stages). A resource
type (`external type Name resource destructor close`) stays a heap value with its cleanup.

A loop's own non-tail self call reaches a body that is still being lowered, and the loop's exit
may yet place its result on the reference-counted heap. A loop matching such a result (`match
tailForwarded(nestedBody) with | Some(name) -> ...` inside a function whose other arm calls itself
in tail position) left a variant with no fixed copy-out, a `Maybe(Str)`, in the call's open
window, where nothing released the reference-counted value the callee turned out to return. Such
a call now reads the returns bit for any ADT the runtime can copy into an owned value: it takes a
reference-counted result over and copies an arena one, so it owns the result on both paths
(`GRC_NO_LOOPSELFADTRESULT`). A closure result the callee says at run time it handed over (`let
prev = deep(n - 1)` inside `deep`) owns all it captured when its type is admitted to
reference-counted data, so the call's window is given back on that path; without it every level's
captures stayed in the arena beside the closure's own. Only for a call whose arguments are scalars
computed without a call, so nothing the caller made in the window is read later
(`GRC_NO_HANDEDOVERCLOSUREWINDOW`).

A curried call applies every argument but the last to the closure the previous one returned. When
the callee is a local `let recursive` whose environment holds a reference-counted capture (`find`
reading a list in `find(xs)(0)([])`), each stage closure is built on the reference-counted heap and
only the call holds it. The lowering knows which lambdas' closure objects take over reference-counted
captures, and follows a known callee's chain of returned closures (through an applied-closure let's
binding) to see whether one of the call's intermediate stages is such a closure. If so, once its
result is settled the call hands every intermediate stage to one synthesized helper per program,
which tests the address alone (an arena stage goes with the call's window) and releases a
reference-counted one. A later stage copies the captures from the one before it without references
of its own, so the helper clears its dropper word first and only its own cells are freed
(`GRC_NO_STAGECLOSURERELEASE`). The helper keeps a call site at one instruction: inline, the test
and release on stage 1's curried calls grew stage 0's build past its memory cap. A constrained
callee (`idx + step` on unannotated parameters) is called through its trait dictionary: its entry
takes the dictionary and returns the first real stage from a match over it, so no returned closure
is recorded and the entry's own body building such a closure answers instead. That first stage is
the closure the entry built over its own environment, so its dropper releases the captures, and only
the later stages go through the helper that clears it.

A caller hands a fresh argument to a function whose entry normalizes its parameter, and passes it
as owned when the closure's adoption bit (bit 62 of its packed environment word) says the entry
adopts it; for a callee it knows to normalize, the caller then gives the reference up. A body
lowered where its top-level helpers are out of scope (a function inlined into a loop's body)
rebuilds each helper's closure from its label, and that closure carries the helper's adoption bit
as well. Without it the helper copies the argument while the caller has already let it go, and the
fresh list piped or passed into the helper (`xs |> modulesOf |> dropFirst`) leaks
(`GRC_NO_TOPREFADOPTION` switches this off).

An arena cell never releases a fresh reference-counted child stored into it (an owned call result,
or a tuple holding fresh lists). A constructor of the contract's types hands such a child to an
owned slot, released once the result holds a reference of its own; any other constructor is placed
on the reference-counted heap and owns the child. A constructor whose type is unresolved only in a
type argument none of its fields mention, an `Ok` in a function's first branch before any branch has
given the result its error type, still has a known layout: it hands its fresh children to owned
slots too, and the return, with the type resolved by then, decides whether the result is normalized
and the slots released (`GRC_NO_CTORFIELDLESS` switches this off).
A callee that takes a trait dictionary is called outside the ordinary call path, and a fresh
reference-counted argument it only borrows (a call's owned result as a generic lookup's key) goes
to an owned slot the same way (`GRC_NO_DICTFRESHARG`).
An arena cons cell built as a call's argument that the callee's result may reach does the same with
a fresh reference-counted head: in a mutually recursive group the self call is a closure call, not
a loop, so `derive(rest)((value, binders([])(names)) :: derivations)` builds that argument in the
arena, and the fresh tuple goes to an owned slot (`GRC_NO_ESCAPINGCELLFRESHHEAD`, both stages).
A head of a type the function's result copies out rather than owns (`Some(binders([])(names))` in a
`List(Maybe(List(Str)))`) goes to the slot the same way, since the result is copied before the slots
are released (`GRC_NO_ESCAPINGCELLCOPYHEAD`, both stages).
A group sibling lowered after its caller (`applied` in `ds |> applied(root)(arguments) |> derive(rest)`)
has no compiled result placement yet, so its list result is read at run time as a captured self's
is, and the caller owns it on both paths (`GRC_NO_UNCOMPILEDSIBLINGRESULT`, stage 0; stage 1 already
reads any recursive group member's list result at run time).
The retain such a cell takes of its tail goes to an owned slot too when no call collects it: a
function returning `label :: applied` over a list a match bound from a call keeps that list in the
arena cell after the match releases it, and the slot is released once the result is copied out
(`GRC_NO_ESCAPINGCELLTAILSLOT`, both stages).
An arena aggregate stored in another (a record literal holding a `let`-bound list, returned inside a
tuple) retains the owners it borrows, since the `let`'s release would otherwise free them under it;
that retain goes to the call's collected retains or to an owned slot released once the function's
result is normalized, which retains the owners' values again (`GRC_NO_ALIASOWNERSLOT`, both stages).
A fresh argument handed to a closure parameter whose result has no layout in a generic body
(`block |> positionBuilderAtEnd(builder) |> body |> ...`, a foreign call's Unit or a helper's record
passed to `body`) goes to an owned slot when the closure does not adopt it: the slot is released at
the return when the function's own result is out of that call's reach, and kept when the body
forwards the call's result (`GRC_NO_UNRESOLVEDHANDEDSLOT`, both stages).
A function holding owned values whose result the arena has no copy for (a `Maybe(Int)`) and that
none of them reaches keeps the result where it is rather than normalizing it onto the
reference-counted heap, and releases the owned values behind it: its own self-calls, lowered before
its return decided the result's placement, never take such a copy as owned, so each one leaked a
cell (`GRC_NO_UNREACHEDRESULTINPLACE`, both stages).
An arena tuple built in a call's argument from pattern owners (a loop's
`| Item(name, value) :: rest -> walk(rest)(prepare([(name, value)])(total))`) holds the duplicate
each owner took for it, and the arena cell never releases them. They are released after the call
unless the callee's result may reach the argument and does not own itself. A duplicate taken
behind a branch of the argument keeps its reference. The duplicate and its release are markers
promoted together with the owner (`GRC_NO_ARGUMENTTUPLEOWNERDUP`, stage 0; stage 1's
`prepareRecursiveGroup([(name, value)])` kept the binder strings).
The same accounting applies to pattern-owner duplicates stored in an arena cons call argument,
including the tail of `refill(children)(resolved :: path)(rest)`. The helper's normalized result
retains its own paths, so the temporary cons must give up its separate retain after the call.
`RecordCallArgumentCellOwnerDuplicates` collects those head and tail duplicates only in the
active call frame's function and before any argument label. Reference-counted cells own their
duplicates; direct or late-copied back-edge cells and record-field cells keep their existing
cleanup instead. The existing call-result ownership/reachability gate controls release; it is
not an unconditional drop (`GRC_NO_ARGUMENTCELLOWNERDUP`, stage 0; mirrored by
`recordCallArgumentCellOwnerDuplicates` in stage 1). The stage-1 call-frame marker is disabled
inside lifted function bodies and restored with the outer frame. The direct recursive regression
is `selfhost/tests/owned-cons-argument-worklist`; it must not be replaced by a step/fold workaround.
The pattern-owner duplicates an aggregate took, and those already released after a
normalization, are kept per function: temps are numbered per function, and one set shared by
every function let an earlier function's released duplicate stop a later one's release under the
same number (stage 1's `lambdaParts` kept every recursive function's syntax tree,
`GRC_NO_FUNCTIONSCOPEDOWNERDUPS`, stage 0; stage 1 resets its set per lambda body). The generic
deep-copied list results a lambda lowered inside a function records are kept apart from the
enclosing function's the same way, rather than clearing them.
A program that handles a capability is lowered without the general contract, so there are no owned
slots to wait for the function's result: when an applied lambda discards a call's result
(`body(x) |> (given (_) -> ...)`), a reference handed over for that result to keep is released right
after the call unless the callee adopted it, whatever the result's layout
(`GRC_NO_DISCARDEDRESULTRELEASE`, both stages: stage 1 notes the argument call's span when it lowers the lambda's call).
A list literal's arena cell holding a value produced right there (a constructor placed on the
reference-counted heap because it owns a fresh string) is that value's only holder: a callee that
walks the list copies it with references of its own, so the cell's reference goes to an owned slot
(`GRC_NO_ARENALISTFRESHHEAD`, both stages). A fresh string a call returned (`[label(n)]`) is
such a value too: wherever a callee keeps it, a tuple or cell storing it takes a reference of its
own (`GRC_NO_LITERALFRESHSTRHEAD`, both stages). Inside a loop, a non-tail producer's head is
lowered for a reference-counted list whether or not its cell reuses a token, and a bare string
variable its tuple head stores (`(name, base) :: blocks(base + 1)(rest)`) is copied into an owned string; stage 1
had built that tuple in the arena with a retain of the string, which the cell's copy of the tuple
retained again (stage 1's `materializeEscapingStringTupleElement`, stage 0's
`MaterializeEscapingStringTupleElement`). A constrained call of unresolved result (a generic
lookup applied in a generic loop) hands the reference it took for that result to an owned slot
too, released where the function's own result is out of the call's reach
(`GRC_NO_DICTUNRESOLVEDSLOT`, stage 0). Inside a loop, such a slot first moves what an earlier
iteration left in it to a predecessor slot of its own, released at the next back edge once no
successor can name it, as a call result's owned slot does; otherwise each iteration's store
overwrote the last one's reference (`GRC_NO_DICTSLOTPREDECESSOR`, stage 0; stage 1 hands no
dictionary call argument to an owned slot). A constrained call whose result is of the contract's
types takes it over as any other call does: the call opens a window after its dictionaries are
built, reads the final closure's owned-result bit, and keeps the result in an owned slot,
normalizing it into one when the bit is clear; the dictionary chain used to keep it as a bare value
nobody released, whether the dictionary was resolved at the call or threaded in from the enclosing
function (`GRC_NO_DICTIONARYCALLOWNEDRESULT`, stage 0). A result outside those types that the arena can
hold (a tuple of a string list and a count, a string list, an optional string) is still kept as an
arena value, so the final application, of the chain or of a copy lowered at concrete types, asks
the callee for an arena copy, which a callee that built it on the reference-counted heap makes
before releasing its own (`GRC_NO_DICTIONARYCHAINARENARESULT`, stage 0).
A string compared with `==` or `!=` takes the primitive comparison rather than the trait method, and
is released after it on the same terms when no binding owns it (`GRC_NO_STRCOMPAREOPERAND`). An operand
read out of a local an owner releases (a `let` binding, or a call result's owned slot) is left to that
owner, which a later read still needs (`GRC_NO_STRCOMPARELOCAL`).

A result outside the contract's types that is unresolved only in a phantom, a `Result(e, T)` only
`Ok` builds (`match make(k) with | R { xs = xs } -> Ok(xs)`), is detached at the return as if the
phantom were `Never`, when that type has a fixed copy-out or can be normalized onto the
reference-counted heap. The reading is taken at the return, where it also decides whether
the function returns a reference-counted result, which its callers then take as such. Without it
the arena `Ok` kept pointing into the matched record, which the function could then never release
(`GRC_NO_PHANTOMNORMALIZED` switches this off).

A tuple beside a value of unresolved layout (a generic function's parameter, say) cannot go onto the
reference-counted heap, and nothing releases what an arena tuple holds. Such a tuple never holds the
only reference to a reference-counted value: an element that may be reference-counted (other than
one of the contract's types) is copied into the arena beside it, a fresh one is released after its
copy, and no reference is taken for the tuple. A tuple kept in the arena by a sibling the
reference-counted heap cannot take a copy of (a borrowed tuple parameter, as in a function returning
`(reverse(acc), state)`) is in the same place beside a reference-counted element: that element
alone is copied into the arena and released when it was fresh, so the borrowed sibling is not copied
(`GRC_NO_DEMOTEBESIDEARENA` switches this off). Likewise, a loop parameter kept in the arena on a
back edge that does not reset the arena takes an arena copy of a successor retained out of an owner
the iteration releases (a bounded value: no list, no recursive type), and the retain is released.
The same holds for a field of the constructor that is the successor itself: `Some(label)` for an
`agreed` parameter kept in the arena by a sibling list whose elements reach a recursive type, with
`label` bound out of a call result the iteration releases. The field's retain is never released by
the arena cell or the parameter, so the back edge copies the field's value into the arena, stores
the copy back into the cell, and releases the retain. Only the constructor the argument is counts,
not one nested inside it, and only a field of bounded, resolved type
(`GRC_NO_ARENASUCCESSORCHILDCOPY`; stage 1's optimizer leaked one label per resolved capture group
this way).
A loop parameter of still unresolved layout that such a tuple stores (an unannotated accumulator in
`| [] -> (known, conflicting, extra)`, kept in the arena by the unannotated `extra` passed through
unchanged) is retained when it is stored, since its placement is decided only once the loop body is
lowered. When the loop then places the parameter on the reference-counted heap, that retain is
replaced by an arena copy of the parameter, as for a resolved element, of the contract's types too:
the retain left the whole accumulator alive at every call (`GRC_NO_ARENAPARAMCOPY`).
A tuple written inside the head tuple of a successor cell the back edge copies
(`((label, index), 0) :: known`, built in the arena because another arm passes `known` through
unchanged) is copied with it, so it borrows its parts like the head tuple does: the duplicate of
the pattern-bound `label` it took was never released, one per consed entry
(`GRC_NO_NESTEDHEADTUPLE`).

When such a tuple is a function's result, its contract elements (an owned call result, a borrowed
parameter, a part of an owned value) point into values the function would otherwise have to leave
unreleased. A caller that names the function and knows the tuple's concrete type asks for those
parts through bit 2 of the hidden ownership word (see [ir.md](ir.md)). The function then gives each
contract element of its arena result a reference of its own, where the element is stored when every
cell the result can be is known, at the return otherwise, and releases every owned value no other
element reaches; the caller copies the tuple out and releases the handed-over references behind its
copy. The function also signals the hand-over at run time: the request carries the address of a
word the caller cleared, and the function writes into it the mask of the parts it handed over, so
the caller releases only those. A caller can therefore ask any callee, a closure it cannot name
included: one that does not honor the request leaves the mask zero and releases only the owned
values out of its result's reach. A function that returns another call's result as it is (another
function's such tuple, or a result of unresolved type, as a generic `apply f x = f(x)` returns)
forwards its own caller's request and address to that call, in place of a request of its own, and
takes no parts itself; the callee answers the caller that asked.

Known `Str` and `Bytes` fields can use the same tuple-part hand-over instead of copying their
payload into the arena and then back onto the reference-counted heap. This applies only to a
borrowed field stored once in the sole returned arena tuple, outside a loop, whose exact earlier
demotion has one user. The interval between that demotion and the field's store must contain only
non-releasing construction operations and local branches; calls, releases, resets and unproved
operations retain the copy. A caller requesting parts skips the demotion, the store retains each
counted alias separately, and the mask makes the caller release each handed reference after its
own normalization retains it. The requested ownership analysis follows only these proved guarded
demotions back to their original source owners. Without a request the original copy remains;
fixed-copyout callers continue withdrawing the request. Fresh unowned fields, deferred
materializations and multiple possible result cells keep their existing behavior
(`GRC_NO_TUPLESTRINGPARTS`, stage 0; mirrored in stage 1). The regression is
`selfhost/tests/generic-tuple-byte-parts`: this avoids repeated whole-source byte copies in the
parser's legitimately polymorphic state updaters without adding source type annotations.

A result outside the contract's types can also be one of the function's owned values returned as it
is: a generic `Result(e, T)` whose `Ok` arm returns an owned call result of type `Result(Never, T)`,
say. The function cannot release that value, and its caller, which may know the concrete type, does
not know it owns it. A caller of such a function asks with the same request (no parts named); when
it is asked and its result, a reference-counted value, is at run time the value one of its owned
values holds, the function hands that reference over whole: it leaves that owned value unreleased
and writes bit 62 into the mask. A result that is instead an arena cell of a constructor with one
contract field, holding such an owned value, and scalar fields otherwise (an `Ok` around an owned
call result) is copied onto the reference-counted heap with the owned value's reference moved into
the copy, and the copy is handed over the same way. The caller then takes the result as the owned
value of its own type, without copying it. A function returning another call's result of unresolved
type as it is forwards the request to that call, as for a tuple.

The result can also be a part of an owned value: a function that matches an owned call result and
returns what its pattern bound (`match getInt(key)(table) with Some(found) -> found | None ->
fallback`) returns a field of a cell it owns, so that cell is in the result's reach and was left
unreleased behind it (three cells a call for a `Maybe` around a recursive variant). When it is
asked, and its result is at run time a reference-counted field of a reference-counted owned value
of a type outside the contract (a recursive variant, say), the function retains the part, releases
the owned value whole, and writes bit 62 into the mask: the part is handed over owned. A counted
cell holds only counted or immortal parts, so the part is never an arena value; a scalar part
reaches no owned value and needs nothing. A caller asks a known callee that emits such a check
whenever the call's result is a resolved named type the reference-counted heap can own and that
takes no copy-out, and on bit 62 keeps the result in an owned slot, released at its exit or the
loop's back edge, as it keeps a closure handed over whole. A matched parameter is borrowed, not
owned, and takes no part of this; a callee the caller cannot name is not asked and still keeps its
owned value (`GRC_NO_OWNEDSCRUTINEEPART`).

A result that stays in the arena owns nothing, and may still read values its function owns: a
closure of a type declined for counted data borrows its captures, and so does a value of a
non-regular type or an aggregate holding such a closure. The owned values such a result reads are
its owners: call results the function kept, lists and strings bound by a `let` (in a loop, each
round's on a list beside it, `GRC_NO_LOOPLETBEHINDESCAPINGCLOSURE`), counted closures.
The function cannot release them behind the result, so it hands them to its caller
(`GRC_NO_KEPTOWNERHANDOVER`):

- **Who may ask.** A caller that names the function and finds its contract, which is the
  function's identity and the type of what it hands over; and, once any function of the program
  has a contract for a closure result, a caller of a closure it cannot name. A contract made only
  for the owned closures behind a declined copy, described below, does not count for that
  (`GRC_NO_DECLINEDCOPYCONTRACTAPART`). The request is the
  one a tuple's parts are asked with, bit 2 of the hidden ownership word, carrying the address of
  an arena cell of two words: the accept word (bit 57, which no hand-over mask sets) and the
  identity of the function asked, or zero for a callee without a name.
- **Who may answer.** A function whose return has owners to hand over, when the request bit is
  set, the cell starts with the accept word, and its second word names this function or nobody. It
  writes the owners into the second word and clears the slots that held them. A function that is
  not asked keeps its owners unreleased: a leak, never a release under the result. The result
  itself can be handed over through the same cell, by the mask in its first word. The mask
  replaces the accept word, so a return that does both writes its owners first: after the mask the
  cell no longer accepts any.
- **The forms of the bag.** One owner goes as its own value, of the contract's type. A plain owned
  slot's value goes as a list of one, empty when the slot holds nothing counted. Several owners go
  as a counted tuple with one place each, and not at all when every place is empty
  (`GRC_NO_EMPTYOWNERBAG`). A bag for a caller that named nobody is wrapped in a
  counted closure whose dropper releases it by its type, since that caller knows none. A place for
  an owned closure is left empty at the return and filled on the one branch where the result's
  counted copy is declined (a closure whose capture is an arena list is never copied): there the
  result stays the arena closure that borrows the owned one (`GRC_NO_OWNEDCLOSUREBEHINDDECLINEDCOPY`).
  For a caller that accepts owners the copy is not tried at all, and the closure is handed over the
  same way. The copy is judged by its own captures only: a captured closure copied without the
  captures of that one would outlive them (`GRC_NO_HANDONBEFORECLOSURECOPY`).
- **What the caller does with it.** It keeps the bag in an owned slot like a call result of its
  own that an arena value borrows: released at its return or at the loop's back edge, unless its
  own result still reaches the call's result, in which case it hands the bag on as it is, under
  its own contract.

The one predicate decides on both sides: what a function would hand over for a result type is what
its caller asks for.

A result built as an arena record of a type with one constructor and copied onto the
reference-counted heap is garbage once the copy holds references of its own. A field joining
retains the function took, which no owned slot releases, with arena nullary values moves into the
copy: the record's reference is released after the copy retains it. A field one arm of which
stores a borrowed value keeps the copy's retain alone, and so does a value an owned slot
holds. Without it, a record whose `Maybe` field joined a fresh `None` with a retain of a slot read
through borrowed state kept the retained value once per call (`GRC_NO_ARENARECORDCHILDMOVE`).
A result joining that record with arena record updates of it (`if c then built with f = v else
built`) is the same move: a field every update copies from the record without a retain is the same
reference whichever arm returned, and moves into the copy (`GRC_NO_ARENARECORDJOINMOVE`). The
record's own reference is then released from the record itself once after the copy, so an update
that replaces the field (`built with f = None`) is covered too: on its arm nothing else holds the
field (`GRC_NO_ARENARECORDREPLACEDFIELD`). A join none of whose arms returns the let-bound record
itself, every arm an update of it, a record of the type assembled from its fields, or a fresh record,
releases the same way from the let-bound record that every reading arm reads from, provided no branch
taken before its binding lands inside the join, so it is defined on every arm
(`GRC_NO_ARENARECORDDERIVEDJOIN`).

A generic list builder stores results it cannot release. A function whose result is a list of
unresolved element type built from arena cells, each consing a closure call's result onto the empty
list or onto the function's own recursive call (`f(head) :: mapGo(tail)`), leaves the reference a
closure's owned result carries in its cell, and the caller's copy of the list retains the heads
again. A caller that knows the list's concrete element type asks with the same request (no parts
named). A builder that is asked forwards the request to its recursive call, makes every
reference-counted head hold a reference of its own (an owned result's reference moves into the cell,
any other head is retained), and writes bit 60 into the mask; the caller copies the list out and then
releases the reference each arena cell's reference-counted head holds, up to the first
reference-counted cell. A builder with any other cell in its result hands nothing over.

An arena value can also take over references that a function further down kept for it. A generic
body stores what it reads into arena cells as raw pointers, whatever its type: `expandedArms`
conses `(pattern, body, guard)` tuples whose `pattern` is the head of a list its caller owns, and
`setAssociation`, called with a dictionary through a curried chain, conses a key the caller handed
over. The reference that keeps such a field alive belongs to an owned value of the function that
called the generic code (the list `expand` returned, the handed-over key). That function cannot
release it while the arena value lives, and the value is copied out (normalized, or copied across
a scope or loop boundary) only in some function above it. An arena value therefore carries a
*taken-over record*: the field positions of its type, as result-reach paths (`/e/0`, the first
element of every list element), at which each reference-counted value holds a reference the arena
value owns. The record is a compile-time fact, never part of the runtime value:
- **Where it lives.** It is kept on the owned slot, loop parameter or call result that holds the arena
  value, and in a function's result summary beside its result reach. A callee summary says, for
  each position of its result, whether the value there is moved from a position of a consumed
  argument, is a fresh owned value, or is borrowed. The caller combines that with what it knows
  of its arguments: an argument passed at its last use gives its record to the result, and one
  still live afterwards gives none. A loop parameter's record is the one every entry and back
  edge agrees on (`[]` agrees with anything).
- **What happens at the call.** Once a call result's record covers the positions where it holds an
  owned value's parts, that value is released child-preserving: its cells are freed and its parts
  keep the one reference the arena value now owns. So `expand`'s singleton list is freed after
  `expandedArms`, and the key's owned slot is emptied instead of being kept to the loop's exit.
- **Who reads it.** The function that copies the value out. Its copy moves the reference at each
  recorded position into the copy instead of retaining it. A function that returns the value
  hands its record up through its result summary to a caller that names it. A caller that cannot
  name it (a closure, a forwarder) asks with the hidden ownership word's bit 2, and an asked
  function that hands a record over writes bit 59 into the mask; it hands nothing over when it
  is not asked.
- **What releases it.** The value's last holder, and that is always a function that knows the
  concrete type at the recorded positions, since only such a function can settle the record. It
  moves the references into a copy it makes, or, when the value is never copied out (read and
  dropped, or reclaimed with its region), releases each recorded reference type-directed before
  the region reclaims the cells. Settling reads only the recorded positions, so a holder that is
  itself a generic body settles the record when the type at each recorded position is resolved
  there. `matchCoverageError` is generic, but the first field of `coverageExpandCases`' tuples is
  a `Pattern` in it too, so it releases those references at the end of the `let` that binds the
  result, once a reach of its own result, with that value as a value of its own, shows nothing of
  it escaping: not in the returned value, and not in a closure that captures it. A holder for which
  a recorded position is still a type variable settles nothing. The record then travels up through
  its result summary (or bit 59, when it was asked) to the first caller that knows the type there. An arena compaction at a loop's back edge moves the recorded
  references into the compacted copy as well.
- **Mixed joins.** A join whose arms put an owned value and a borrowed one at the same position has
  no record at that position. Its owned value is kept in its owned slot as before, which is a
  named leak and not a release. Covering that join would take a per-cell record in the runtime
  value.
The local case needs no record: when the copy-out runs in the same function that kept the
reference, the copy moves the fields in place of retaining them, which is the move-over-dup of
fresh arena constructor fields.

Stage 0 implements the record for a list of tuples whose first field has a resolved type
(`GRC_NO_TAKENOVERRECORD`). The proof rests on element-level result reach, which says that a callee
holds a parameter only as whole, unshared list elements (`GRC_NO_GENERICSPINERELEASE`), and on a
separate reach of the record holder's result in which each list whose cells were freed is a value of
the holder's own. A construction, an unrecognised token, or a borrowed value that can hold the
record's type at a recorded position declines, so the references stay where they were.

The own-field record is the same mechanism for a second shape: a loop whose result is an arena cell
of a named type built around its own reference-counted parameter at its exit (`if hops <= 0 then
Some(label)`). The cell takes its own reference to the parameter, and nothing releases an arena
cell. A caller holding such a result releases that reference once it is done with the result:
after the scalar call that consumes it, at the end of a `let` holding it, or at the end of a `match`
on it whose result cannot hold a value of any of the cell's heap field types. The walk releases a
reference-counted direct field of the result only when the result itself is an arena cell; a cell
on the reference-counted heap owns its fields already. The release is sound only because every
arena cell at that position owns its child, so the proof is about the producer: every value the
loop can return must be a nullary constructor, its own tail self-call, or a constructor whose heap
arguments are parameters the loop retained outright into the cell (never left to the loop's
placement, which may leave a borrowed reference) and read unshadowed. Any other producer, such as
a `Some` of a list element bound out of a parameter, declines the record, and so does a `match`
whose result could hold the field (`GRC_NO_OWNFIELDRECORD`, both stages).

A result that is a list of variants with only inline fields (`List(Maybe(Int))`) has no fixed
copy-out and is not one of the contract's types, yet it can point into an owned value that holds
such a variant (a syntax tree with an optional offset). When an owned value is in its reach, the
list is deep-copied in the arena, element by element, and the owned values are released behind
the copy (`GRC_NO_SCALARVARIANTLISTRESULT` switches this off).

Which owned values a result can point into is found by following its value back through the
instructions that built it. A call result of the contract's types kept in an owned slot holds
references of its own, so the walk ends at that slot: the owned values the call only borrowed as
arguments are released at the return, even when the function returns the call's result.
A call whose result has an unresolved type may return a part of what it was passed, so the owned
values a function passed into such a call are reached through it. When the function returns that
call's result as it is, it forwards its own caller's request to the call, and the call can say that
its result holds nothing of its arguments: a function of a contract result type, whose result holds
references of its own, writes bit 61 into the mask when it is asked (a function handing its result
over whole, bit 62, says as much). Once the call returns, the forwarding function reads the mask and,
on either bit, releases the owned values its result reached only through the call. A function that
was not asked keeps them, as before.

A match whose every arm that reaches the join is the empty list or one reference-counted cell consed
onto the function's own recursive call (`[] -> []`, `x :: rest -> x :: walk(rest)`) joins a fresh
list: the cell is the join's own, so the function's result does not retain it again. The recursive
result the cell links to as its tail is owned once, by the cell: the arm clears the owned slot that
kept the call's result right after its store, so the slot releases nothing at the return.

The caller that asked reads bit 61 too. A forwarding function asks its own callee for an arena
result, and a function whose record result cannot be copied into the arena (one holding a recursive
variant, say) keeps its reference-counted result and writes only bit 61. The value that reaches the
caller is then that function's owned result, since a forwarder passes the request on only to a call
it returns as it is, so a caller that named no parts and finds bit 61 on a reference-counted result
of a record or variant type of the contract takes the result as its own owned value, as for bit 62.
Copying it instead left the callee's reference unreleased: one lowering state record per tuple
pattern field in stage 1, through `loadTuplePatternField` and its closure parameter.
`GRC_NO_INDEPENDENTCOUNTEDRESULT` turns this off.

A record successor written at the self-call (a record literal or a constructor application) holds
the references its construction retained, so the back edge's copy releases them from the dying cell:
exactly those, read back from the instructions that built the cell, so a child the construction only
borrowed (a retain marker finalization left an identity) is not released. Any other successor, a
call's result say, is borrowed by the copy, and its owner releases it. A copy that borrows an arena
cell's children takes its own reference to each before the loop releases its parameters, so the
retains the cell's construction made of loop-parameter reads have nothing to balance them and are
withdrawn: for a record update or a `let`-bound record successor, for a loop's result copied by its
normalization helper, and for a record built only to be matched when no arm binds a heap-typed part
of it. A retain is withdrawn only when the cell holds its sole reference and the parameter it reads
is not released earlier in the loop (a self call that hands on a pattern-bound child releases the
child's root there). That self call clears the root parameter's active flag, but its back edge
stores the retained child as the next value and sets the flag again, so on the loop's exit the
parameter is still held to the end: such a clear does not count as an early release
(`GRC_NO_BACKEDGEFLAGRESET`). `match body with | ExprAt(_, inner) -> walk(inner) | _ -> Some(body)`
withdraws its option cell's retain of `body` that way.

The same holds for a join that copies an arm's arena cell. A loop handing its record on through
`if name == self then count with references = count.references + 1 else count` builds the update
in the arena, retaining the list field it reads out of the parameter, and the join, owned on the
parameter's arm, normalizes the update's arm by copying the cell; the copy takes its own reference
to the list, so the cell's retain is withdrawn once the loop's placements are final, as a borrowed
scrutinee's is. Left alone, the list stayed one count too high and its cells outlived the loop
(`GRC_NO_JOINCOPYWITHDRAW`). An arm whose value is itself a join carrying such a cell hands over
the cells it carries the same way, in both stages: `if label == fn.label then Fn(label =
fn.label, ...) else retarget(rest)(fn)` builds the constructor on one arm of the `if` that is the
outer match arm's value (`GRC_NO_NESTEDJOINCOPYWITHDRAW`).

A record update written as a child of such a literal (`Step(state = (state with items = n ::
state.items), error = None)`) is an arena cell like the literal, and the copy of the literal copies
it too, so the references its construction took are released from the dying cell field by field: a
field updated to a fresh literal through that literal, and any other field only when the
construction retained what it stored. A field read out of a borrowed record and stored back,
unchanged or through a name, is only borrowed by the update, and releasing it like a literal's child
frees what the record still holds. Left unreleased, the update's cons kept its retain of the old
tail, one list cell per iteration (`GRC_NO_NESTEDUPDATERELEASE`).

A record update successor, alone or inside such a literal, whose field is a match consing onto the
list it matches out of the state builds that cons in the match arm's arena scope:
`go(n - 1)(state with items = (match state with | State { items = is } -> n :: is))`. The cell
holds a pattern-owner duplicate of the list, and the arm's scope copies the cell onto the
reference-counted heap, the copy stopping at that list and taking a reference of its own. The arena
cell never releases the duplicate, so it is released right after the copy by a marker promoted
together with it; left alone, it kept one list cell per iteration (`GRC_NO_SCOPECOPYTAILRELEASE`).

A tuple literal written as the successor of a tuple parameter (`go((t, h :: acc))`,
`go((St(instructions = n :: state.instructions, names = extra), state.names))`) is built in the
arena and copied at the back edge, and the copy takes its own reference to every element. The
tuple's own elements are only borrowed by it, but a literal nested in it (a cons, a record, a
record update) retained what it stored, so those references are released from the dying cell,
each only where the construction made a real retain: a pattern owner stored in a nested literal is
borrowed, and releasing it frees what the parameter still holds. Left unreleased, a reverse over a
tuple of lists kept every cell it consed (`GRC_NO_TUPLESUCCESSORLITERALS`). Stage 1 builds such a
tuple on the reference-counted heap and copies each nested arena literal into it as the tuple is
built, before the back edge releases the old parameters, so the literal takes no reference of its
own: the duplicates its construction took of pattern owners and loop-parameter reads, which the
loop's finalization would promote to retains, are made borrows instead.

A list literal of heap elements written as the successor of a list parameter on the
reference-counted heap (`go([(other, [k])])`) has its arena cells copied at the back edge like a
cons's, the copy taking a reference of its own to each element. Its cells are copied cells: an
element produced right there keeps an owner of its own, released after the copy, and the retains an
arena element (a contract record, say) was built with for loop-parameter reads are withdrawn as a
copied record's are. Otherwise the element and the sibling parameter it read stayed behind the arena
cell with nothing to release them (`GRC_NO_COPIEDLITERALSUCCESSOR` switches this off).

Each self-call argument is lowered against the type of the parameter it replaces, as the lambda that
binds the parameter declared it. Stage 0 knows these types before it lowers the body; stage 1 settles
the recursive binding's own type only once the body is lowered, so it binds the self call's parameter
types to the loop's declared ones before it lowers the arguments. Without that, an argument whose
type comes from that parameter alone (`state |> lowerLoaded(name)(lower) |> lowerFields(rest)(lower)`,
a generic helper ending in a call of the closure parameter `lower`) closed its call window on an
unresolved type: it asked for an arena result and skipped the contract's owned-result protocol, and
the loop then released the arena cell as a counted one.

Stage 1 also carries concrete whole-binding function signatures into the lambda parameters before
lowering their bodies, including curried and mutually recursive bindings. Otherwise an annotated
callback such as `Int -> Maybe(Value)` could be lowered as `Int -> Maybe(a)` when its result was
matched only with `Some(_)`. The generic call requested an arena result, but a callee returning a
recursive reference-counted `Value` could not honor that request, leaving the returned owner
unreleased. Preserving the declared layout selects the existing owned-call protocol, as stage 0
does. Explicit inline annotations are preserved. Signatures with type variables retain their prior
lowering path until mutually recursive members have independent annotation-variable scopes.

Stage 1 defers logical negation when its operand is still a type variable, using the existing
typed trait-goal pass. A call to a later member of a mutually recursive group can have an
unresolved result before that member's body is lowered. The deferred `Not` goal preserves its
operand type as its result (`a -> a`); its Boolean consumer or later body can then settle that
type. Pending goals are withheld from generalization. The final pass pins the proved type and
emits primitive Boolean negation, or rejects a still-unresolved operand. Active `Not` trait
evidence dispatches first. This avoids silently specializing an unsupported generic requirement
to Bool. Concrete invalid operands retain the existing operator diagnostic; proof pinning uses
the normal substitution update and invalidates function-local admissibility answers. Public
expression and recursive-group entry points do not replay discovery, so they pin goals at entry
and reject unresolved evidence rather than emit provisional IR. Ordinary generic `Not` bindings
without mapped evidence remain unsupported for non-Boolean uses; this is not full polymorphic
operator support.

Stage 1 orders the operands of `<`, `<=`, `>`, and `>=` through the same typed trait-goal
replay before numeric defaulting. It first unifies both operands, then records an unresolved
`Ord` goal with a Boolean result. Later callers can settle the shared operand type to `Str`,
for example in the unannotated comparator inside `List.sort`. Replay emits the concrete primitive
comparison or the existing `Ord` method dispatch; active generic implementation evidence is used
immediately. Required dictionaries build the standard ordering predicates through those same
mapped expressions inside a wrapper pinned to the implementation head; otherwise their bare
`Ord.compare` sibling reference has no value binding. Explicit implementation overrides are
preserved. Structural heads with available requirement evidence dispatch without deferral.
Missing evidence and unresolved goals at non-replaying entry points fail closed.
This does not generalize ordinary constrained bindings at multiple concrete types: mixed `Int`
and `Str` uses of the same such binding remain unsupported in stage 1.

Imported modules can contribute unused constrained functions, such as `List.sort` or
`Map.get`. After a successful discovery pass validates every body, final replay builds a
reference dependency graph for nonrecursive top-level lambdas and aliases that read an earlier
proven function binding. References inside those bodies are edges; executed initializers,
recursive groups, trailing code, method/default/provider bodies and exports supply roots.
A worklist visits each reachable name once, so unused wrapper and alias chains are omitted
without repeatedly scanning the program. Calls, captures and escaping function values retain
their dependencies. Membership matches `Some`/`None` and requires no equality on node payloads.
Unknown syntax and duplicate declarations conservatively disable omission. Every eager
initializer remains; a failed discovery pass replays the original declarations. No provisional
body is retained and no unresolved operand is defaulted merely because it is unused. Recursive
declarations remain conservative roots; this does not generalize mixed constrained uses.

A recursive group's disposable member pass keeps trait discovery enabled even inside a
whole-program replay: later siblings still need to settle their result types. The retained member
pass starts again from the original group state with the proved sibling results and the caller's
original pinned-goal flag. If no sibling result settled and discovery's append-only pending-goal
list is empty, the first result is already final: restore the caller's pinned flag and reuse it.
This constant-time check avoids lowering every recursive group twice during whole-program replay.
A nonempty pending-goal list still requires the pinned final pass, so provisional operator values
cannot escape through expression entry points.

A successor consing a freshly built cell onto a list (`Site(creator = facts) :: sites`) has its
arena head copied the same way, so the retains that head was built with for loop-parameter reads are
withdrawn too; the tail is left to the list copy's own rules (`GRC_NO_COPIEDCONSHEAD`).
A constructor cell nested in a copied successor as a field (`Node(seen, Item(name))`) is copied by the
same normalizer, which takes its own reference to the nested cell's children, so the retains the
nested cell was built with are released after the copy as the outer cell's are. Before, each iteration
left the matched head's string one count too high (`GRC_NO_NESTEDHELDRETAINS`).

A back edge releases the owned slots its iteration may have stored. A slot stored inside another arm
of a `match` or `if` that is still open at the back edge is skipped, since one iteration never runs
both arms; a value an earlier iteration left there is released at that arm's own back edge or at the
loop's exit. A join takes its ownership from the arms that reach it: when every one of them hands
over a value it just produced (a loop exit building its result while the other arms jump back), the
join's value is fresh and the function's return takes it over rather than retaining it again, and a
`let` passing a join's value on keeps that fact. An arena value a loop answers whose cells store a
counted parameter or a part of one, with or without a reference of their own, is copied before the
exit releases that parameter, and the references the cells held are withdrawn or released behind the
copy (`GRC_NO_EXITCELLSOVERMATCHEDPARTS`, `GRC_NO_EXITCELLSREACHEDTHROUGHLET`,
`GRC_NO_OWNEDJOINBEHINDEXITCELL`).
A value the iteration itself stored is released at a back edge whose successors may hold a part of
it by type when none of them names anything bound from it. A loop matching `Some((definition,
through))` that conses a value built from `definition` onto one accumulator and, behind `if
through`, an integer onto a second one, left the matched result to leak, since a list of integers
could hold a part of it. The second successor only tests the flag, and a condition hands nothing on,
so the result is released behind its fresh flag (`GRC_NO_ITERATIONSLOTNAMES`, `GRC_NO_IFCONDFLOW`).
The type test behind the fresh flag leaves the value's strings out, as the predecessor's test does:
a string a successor keeps holds a reference of its own. A loop over declarations that pushed a
restore record onto a normalized list of pending closes, beside a set of the names seen so far,
otherwise kept every record it built, since the set could hold the records' strings
(`GRC_NO_ITERATIONSTRINGPARTS`).
A value an earlier iteration left in an owned slot (the slot's predecessor) is released at the back
edge once no successor can still reach it. A pipeline step (`[] |> prepare(x)(state) |> relabel(id)
|> open(outer)`) is never bound to a name and is only ever the argument of the next call, whose result
is kept in an owned slot of its own and holds references of its own, so no successor reaches it
whatever the successors' placement. Without this, a loop whose successors include an arena list that
might hold such a value's parts (the whole-program lowering's remaining top-level items) released the
steps only at its exit, two group records per `let recursive` (`GRC_NO_HANDEDONPREDECESSOR`).
A value no name was bound to that a self call hands on whole as a loop parameter (an insert's result
taken as the next tree: `loop(rest)(insert(name)(Item(name))(seen))`) is held only through that
parameter, so the parameters the body's flow can carry it into stand in for its binders: the value is
released once no successor names one of them. Without this, a loop kept in the arena by a list arm
(`| Wrapped(inner) :: rest -> loop(inner :: rest)(seen)`) released only its last two trees, at its
exit, and each call kept every earlier tree (`GRC_NO_UNNAMEDPREDECESSORFLOW`).
Such a value may also be one argument of a curried call
(`open(name)(value)(remaining)(escapeBody(next))(forwarded)(state)`). The result of the call it is
handed to is then a partial application, which holds it only until the chain's last call returns,
so the result counted as kept in an owned slot is the chain's last one. Without this, the
whole-program lowering kept every top-level `let`'s escape body, and with it the program's trailing
expression, until the end (`GRC_NO_CURRIEDCHAINRESULT`).
A join whose arms mix an owned value with one it does not own normalizes the unowned arms, so the
join owns its value as a whole. A tuple joins the same way when each element is a scalar or a value
that normalizes (`("", "")` beside a tuple of fresh strings): the arena arm is copied into a counted
tuple that retains each counted element it keeps (`GRC_NO_TUPLEJOIN`). The caller then owns the
tuple it takes apart and releases it with its elements at the end of the arm. A pattern binding of
such a tuple that a constructor stores beyond the arm is copied into a string of its own first, since
the binding only borrows from the tuple (`GRC_NO_OWNERPARTCHILD`).
What a branch's result needs is decided from the result expression once the branch is lowered, when
the `let`s of its chain are out of scope, so the result of a `let` chain is read through the chain's
aliases: in `| x :: _ -> let a = x in a` the result is `x`, the arm takes the reference `x` itself
would get before the matched list is released, and a name the chain bound to a value of its own is
never taken for a binding of the same name outside (`GRC_NO_LETALIASRESULT`).
A `let` that only renames a closure parameter of the loop it stands in (`let st = st0 in ..`, or the
`let` the dispatch loop of a mutually recursive group makes for a member's parameter) owns nothing:
the name borrows the parameter, whose reference the loop holds and releases at its back edge, and a
`let` renaming that name borrows it too (`GRC_NO_CLOSUREPARAMETERRENAMEBORROWS`).
A join of such a normalized join and an arm handing over a value it just built (the parser's
`if in then (items, Some(expression), state) else <normalized join>`) owns its value too, so the
function's return takes it over instead of retaining it a second time (`GRC_NO_FRESHUNIFORMJOIN`).
A loop's `match` whose arms that reach the join (a tail self-call never does) are a normalized
nested join beside an arm returning a loop parameter is normalized too: the parameter arm is retained,
so the join owns its value on every path. Before, it counted as reference-counted but borrowed, the
function's return retained it again, and the nested join's own reference was never released: a
helper returning its state or `state with ...` from an inner `match` (`| [] -> state | x :: [] ->
match f(x) with | Some(n) -> state with names = n :: state.names | None -> state | _ :: rest ->
loop(rest)(state)`) left the fresh record on the heap at every call
(`GRC_NO_OWNEDBESIDEBORROWEDREACHING`).
A normalized `match` join whose untouched arms each hand over a reference of their own (a value the
arm just produced, a retain it took) is itself newly produced, not only owned: a consuming read such
as a byte length releases it. Before, `match [fromInt(n), "a"] with | x :: _ -> x | [] -> ""` read
inline by its caller left the copied head on the heap once per call (`GRC_NO_NORMALIZEDFRESHJOIN`).
A function that returns its list parameter on one arm and conses onto its own full recursive call on
another (`| x :: rest -> f(x) :: self(rest) | _ -> xs`) has a promised reference-counted result, so
the cons arm's last arena cell holds an owned reference to that result that nothing else releases.
The join copies that arm's arena cells onto the heap and links the recursive result as their tail,
taking that reference over instead of retaining it, so the join is owned on every arm and the
function's result normalization copies it no further. Before, every such call left the recursive
result's cells on the heap: stage 1's shape walk kept 285 cells of `Some(...)` lists per compiled
function at exit (`GRC_NO_CONSONTOSELFRESULT`). A cell the arm builds over a reuse token (the matched
parameter's own cell, in the function's reuse specialization) is such a cell too, whether the token's
cell was on the arena or the heap; before, the arm retained the recursive result it was built over
(`GRC_NO_REUSEDCONSCELL`).
A call handed a fresh arena argument runs as the callee's reuse specialization, which bypasses the
ordinary call's result handling. A call handed an owned call result (`bumpAll(build(n))`, where `build`
returns its list owned on the reference-counted heap) is not routed there: the specialization's
`DropReuse` carries no runtime-managed flag, so it would rewrite the counted cells in place without
releasing them, and its arena-placed result is never owned by the caller. Such a call takes the
ordinary path, which releases the argument behind its result. Before, every rebuilt cell leaked; a
list of 1,000,000 pairs rebuilt by four chained passes took 0.15 s and 291 MB routed against 0.03 s
and 70 MB on the ordinary path (`GRC_NO_OWNEDACCUMULATORREUSEDECLINE`). When that specialization's compiled body returns a reference-counted result
(a passthrough parameter normalized onto the heap, say), the caller records the result as an owned
call result and releases it after its last use. Before, a caller that only matched or counted the
result (`match observe(xs)(initial(3)) with | [] -> 0 | _ -> 1`) left the whole list on the heap
at every call (`GRC_NO_REUSESPECRESULT`).
Such a specialization rebuilds nothing in place: the join copies every cell onto the heap, while the
fresh cells its arms built (the `Some(shapeOf(argument))` element) went into the persistent to-space,
which nothing reclaims, about 70 bytes per call of the passthrough shape. A call to a function of
concrete types now generates the specialization before lowering its arguments, and when the
specialization's body returns a reference-counted result the call takes the ordinary call path, whose
fresh cells live in the arena and whose counted result the caller releases
(`GRC_NO_COUNTEDSPECRESULT`). The specialization of a generic function is not generated early and
keeps the rule above.
A cons onto a call's fresh reference-counted result builds a reference-counted cell that takes the
result over, and so does a cons onto such a fresh cell: in `x :: s :: keep(rest)(more)`, which is no
tail-recursion-modulo-cons loop, every cell of the chain is counted and owns the next. Before, the
outer cell stayed in the arena, and the result normalization that copied it took a reference of its
own to the counted cell it shared, so each call left the inner cell and everything behind it on the
heap (`GRC_NO_FRESHCONSTAILCELL`).
A tuple placed on the reference-counted heap normalizes each element of the contract's types it does
not already hold counted, a retain or a copy that is the tuple's own reference. Such an element is not
retained again as a loop parameter or a transferred binding the tuple keeps: a loop returning its record
state beside the reversed accumulator (`| [] -> (reverse(acc), state)`) otherwise left one reference
to the final state at every call, which the stage-1 optimizer's scalarization pass leaked once per
program (`GRC_NO_NORMALIZEDELEMENTRETAIN`).
A function that cannot name the arena cells its tuple result may be (a loop, or a mutually recursive
group fused into one) retains each part a caller asks for at its return. When a part is the very
value one of its owned slots holds, that slot is released behind it, so the retain moves the slot's
reference to the caller instead of adding one (`GRC_NO_PARTOWNERMOVE`).
Whether a successor is a loop parameter or a part of one is traced through the instructions that
defined it, however far back they lie in the function: a successor matched out of the parameter
behind a long earlier arm is still the parameter's part, so its iteration's owned values are
released (`GRC_NO_FULLDERIVATION` limits the trace to the last 256 instructions, as it was).
A cell built as a call's argument inside a successor (`loop(wrap(Call(current, x)))`) is not one of
the successor's cells, the call's result is: the retain it takes of a loop parameter read is
released after the call with the other call-argument retains (`GRC_NO_CTORARGRETAIN`).

### File handles

A `FileHandle` is one word: the number the operating system gave the file (a descriptor, or a Windows
`HANDLE`) in the lower half, and in the upper half how often that number had been closed when the file was
opened. The counts are a table the program maps with its first file or socket
(`LlvmCodegenBuiltins.FileNumber.cs`, `GRC_NO_FILENUMBERCOUNT`). A number beyond its end, and every number
where the mapping failed, has no count and is closed as it is. Reads and closes compare the two: behind a
close they differ, the handle stands for no file, a read answers an error and a close does nothing and
answers `Error`. A close the compiler could not prove to be the second one therefore never reaches the file
that got the same number in between. A close moves the count on with one compare-and-exchange from the
count in its handle, and only the thread that succeeds calls the system. The pipes of a `Process` are kept
the same way; its id is a bare number. Every operation that takes a `FileHandle` or a pipe decodes it
(`EmitOpenFileNumber`), and an external function cannot take one, as neither type is allowed in an
external declaration.

A `Socket` is the same word over the same table, since a socket's number and a file's come from one place
(`GRC_NO_SOCKETNUMBERCOUNT`): made where a socket is connected, accepted or listened on, decoded
where a send, a receive, an accept or a close starts. A task waits with the bare number, which is
what epoll and the Windows calls take; a cancelled operation closes its socket through the handle
again. On Windows a `SOCKET` of the system's own provider is a kernel handle like a file's: at most
32 significant bits and a multiple of four. A number that is not a multiple of four (a layered
provider's) has no count and is closed as it is. A TLS session holds its socket's handle, which the
Mbed TLS callbacks decode at each read and write, and forgets its connection where the close frees
it, so a second close neither frees the connection nor reaches the socket.

### Resource keepers

A resource a match arm binds and a function literal of the arm reads is closed with the function's
last holder (the language reference §16.6, `GRC_NO_RESOURCEKEEPER`). The arm is lowered as if it
bound a keeper beside the resource and each such literal held it: a reference-counted cell of two
words, the resource and an armed flag, of a built-in type no program can name (`TResourceKeeper`).
Its release runs `__rcdrop_keeper_N`, which closes the resource when the cell is unique and still
armed. The keeper is an ordinary counted value to every other rule: a counted closure retains it and
its dropper releases it, a copy of the closure retains it again and never copies it, a region or
stack closure borrows it from the arm's owner, which is kept or released as a text such a closure
reads is. The resource itself is a plain word in each environment and is closed by nothing else. An
explicit close, or a move of the resource, clears the flag, so the close stays immediate and happens
once. The closure layout is unchanged. A match whose value type holds no resource, or whose binder no
function literal mentions, is lowered as before. A `let?` whose payload type holds a resource is
lowered as the match it abbreviates (`GRC_NO_RESOURCELETRESULTMATCH`), so its binder is owned, closed
and kept exactly as an arm's is; the discovery pass, which knows the payload types, names the sites.

A parallel worker handed such a function borrows it: a thread writes only the headers of cells it
allocated, so a worker's copy cannot take the parent's count down, and the capability check
(`ASH018`) keeps a worker from applying the function or opening a resource of its own, so no keeper
is allocated on a worker. In 170 runs of the two hand-over shapes (the round holding the function
beside the workers, and the workers' callback as its only holder) every file was closed exactly once,
by the thread that opened it.

### Resources inside values

A binding whose value holds a resource (`let opened = Ashes.IO.File.open(path)`) has an owner that
walks the value at the end of its scope and closes what it finds. A `match` over the binding used to
hand the resource to the arm's binder and mark the binding moved, whatever the arm did. When every
arm only reads the resources it takes out (the first argument of a reading built-in, or an argument a
named function is proven to borrow), the binders get no owner and the binding keeps its own
(`Lowering.BorrowedResourceArm.cs`, `GRC_NO_BORROWEDRESOURCEARM`), so the value can be matched again
and the resource is closed once. The walk types tuple, constructor and record patterns and
alternatives; through a pattern it cannot type (a list cell, a binder whose type is still a
variable) an arm that only reads every name it binds borrows as well. When the walk could read every
arm and one of them does more than read, the binding's owner is recorded as consumed by an arm, and a
later match over the binding while it is still moved is reported as `ASH008`
(`GRC_NO_CONSUMEDRESOURCEVALUEMATCH`), once per match however often its body is lowered.

Two more matches close nothing implicitly (`Lowering.UnclosedResourceArm.cs`). An arm over a name
its function has no owner for, a parameter, gives the resources it takes out no owner: the value
belongs to the caller (`GRC_NO_UNOWNEDRESOURCEVALUEARM`). And when the walk cannot tell what the
arms do and the binding is named more than once in its scope, the binders get no owner and the
binding is marked moved, so the resource stays open instead of being closed by one match and read by
the next (`GRC_NO_REUSEDRESOURCEVALUEARM`). A binder a function of the arm captures keeps its owner,
because the keeper is what closes it; over a parameter only when the call census proves that every
call of the function hands over, as its last argument, a value just opened or a `let` of one named
nowhere else, since two calls with one value would bind two keepers of one resource
(`Lowering.HandedOverResourceValue.cs`, `GRC_NO_HANDEDOVERRESOURCEVALUE`). For such a match the
discovery pass also hands over the scrutinee's type, which is given to the parameter before the arms
are lowered. A binding named once keeps the hand-over to the arm.

A function literal that captures a keeper has to be a counted closure, which is decided from the
types of its captures before its body is lowered. A parameter captured beside the resource whose
type only that body settles takes the type the discovery pass found for it when the arm binds the
keeper (`Lowering.ResourceHolderCaptureTypes.cs`, `GRC_NO_RESOURCEHOLDERCAPTURETYPES`). A parameter
whose type is a variable the function's own type names nowhere else can be read by no one, and is not
captured at all (`Lowering.UnreadCapturedValue.cs`, `GRC_NO_UNREADCAPTUREDVALUE`). A member of a
recursive group that calls such a function before it is lowered asks for the closure the way a call
of an unknown callee does (`Lowering.CallBeforeHolderFunction.cs`, `GRC_NO_CALLBEFOREHOLDERFUNCTION`).
Such a literal has an owner in its caller only when its function type is admitted to counted data. The
curry stage of a reader it calls, which captures the resource itself, does not count against the type
when it is proven to be only called (`Lowering.ResourceStageLabels.cs`, `GRC_NO_CALLEEHELDBYVALUE`),
nor do the stages of a curried function the literal names (`GRC_NO_CALLEEHELDSTAGE`), and the name of
its own function or group is a captured closure like any other
(`Lowering.KeeperBesideOwnName.cs`, `GRC_NO_KEEPERBESIDEOWNNAME`).

Across a call the same borrow needs a fact about the callee (`Lowering.ResourceReadingParameter.cs`,
`GRC_NO_RESOURCEREADINGPARAMETER`). The ownership summaries are computed before types are known, so
the fact is put together during lowering: the discovery pass records every match over a name its
function has no owner for, with the scrutinee's type, and hands the emitting pass the ones whose
type holds a resource; the emitting pass tests the arms of those when it lowers them, with the
scopes of that place. A call then asks whether the callee's last parameter is mentioned only as the
scrutinee of such matches, outside any function literal, in a body that awaits nothing. If so, a
named argument is passed as a borrow and its binding is not marked moved, and an argument written
as a call is lowered as if a `let` bound it first, which gives it an owner that closes it behind
the call. A callee is lowered before its callers (declarations are sequential), so only a
recursive call asks before the answer exists, and gets "not proven".

### Scoped arenas

Region allocation remains an optimization for values proven not to escape.
Each thread has a chunked bump arena. A scope records its cursor and current
chunk with `SaveArenaState`; `RestoreArenaState` resets the cursor, and
`ReclaimArenaChunks` returns abandoned chunks through `munmap` or
`VirtualFree`. TCO and coroutine restart edges use fixed watermarks to reclaim
per-iteration scratch. When a non-recursive helper has a fresh ownership
summary and supplies a TCO successor argument, lowering may inline it into the
back edge. Its aggregate then remains inside the loop's arena window until the
existing copy/reset boundary, avoiding an otherwise redundant intermediate RC
normalization. Capture expansion includes the helper's own function
dependencies; helpers with aliasing or poisoned results keep the ordinary call
boundary.

Arena use is not a permissive fallback: an escaping ordinary graph must be
normalized to RC unless it is inside one of the explicit boundaries above.
Borrowed mmap-backed `Bytes` views remain tied to their resource/runtime
region, and lists containing such views are not blindly deep-copied because
that would duplicate the mapped buffer per cell.

Each thread's runtime-RC allocator caches released blocks up to 4 KiB in
exact-size bins. The lazily allocated bin table makes allocation and release
constant-time even when a workload mixes many string or collection sizes;
larger blocks bypass the cache and return directly to the OS. The bin table
and cached cells belong to the thread's RC region and are reclaimed with that
region.

Tail-recursive cursors through lists of inline elements (`Int`, `Float`, and
other reset-safe values) borrow the caller-owned list instead of normalizing
and reference-counting every cons cell. Every tail remains below the loop
watermark, and there is no owned child to transfer out of a discarded cell.
Lists with owned pointer-bearing elements retain the RC path so pattern
payload transfer can preserve child ownership.

A list of inline elements that a loop rebuilds rather than walks takes the reference-counted
placement instead, once every self-call hands it on unchanged or replaces it with a fresh list: a
literal, a call's result, or a part matched out of a call's result (`| Some((a, b)) -> go(a)`). The
part is retained for the parameter when the call's result is released, and only a parameter on the
reference-counted heap releases that reference at the next back edge (`GRC_NO_CALLPARTREBUILD`
switches the part off). The tail of a sibling list's inner list (`| ((x :: xs) :: rest, s) ->
walk((x - 1 :: s) :: rest)(xs)`) is such a part as well: the match retains it for the arm, and when every
other self-call hands the parameter on, as itself or as its own tuple binder (`s`), the parameter takes
the reference-counted placement and its back edge releases the value it replaces
(`GRC_NO_INNERTAILHANDON`).

A list of strings (or of lists of strings) the loop walks by its consumed tail and refills with a
call's result, a worklist, is placed on the reference-counted heap. So is one used as a stack:
popped by its consumed tail (`| _top :: rest -> keep(tail)(rest)`) and pushed by a cons onto the
parameter (`keep(tail)(head :: stack)`), with fresh lists of literals beside them, as a path
normalizer does (`GRC_NO_WALKEDSTACK`). Left in the arena, each push retained its borrowed head for a
cell nothing released; both stages place it so. A worklist of inline values (block indices) is
placed the same way: its heads need no protection where they escape. A refill read out of a generic
lookup's optional record (`match listAt(blocks)(current) with Some(Block { successors = next }) ->
walk(append(next)(rest))`) otherwise left the earlier queue and the lookup's result unreleased, since
an arena successor might still hold a part of either (`GRC_NO_WALKREFILLSCALARS`). A sibling consed
from such a list's heads (`current :: reachable`) receives copies, not parts: the blocking-sibling
check and the predecessor release follow a list of inline values only through its spine, as they
do a list of strings (`GRC_NO_INLINESPINEFLOW`).

A worklist may combine all three edges: its consumed tail, a proven one-cell cons onto that
tail, and a helper-call refill. The cons-tail analysis accepts the helper call as another edge
without removing the requirement for at least one proven cons-tail edge. Existing head-layout,
tail-identity, and sibling-ownership checks still control RC placement. Thus the successor owns
its children before the ordinary back-edge cleanup releases earlier call results; no broader
release rule is needed (`GRC_NO_CONSEDTAILCALLREFILL`, stage 0; mirrored by
`shapeObserveConsedTails` in stage 1). A pop/refill-only loop keeps its existing classification.
`selfhost/tests/owned-call-result-worklist` preserves the original direct walker and checks an
escaping aggregate head and a borrowed sibling. The latter deliberately retains the existing
conservative placement and is compared with the disabled-rule baseline.

A loop returning an arena constructor such as `Some(label)` may retain a reference-counted
parameter in its field even though the constructor itself has no RC owner. A concrete field
retain at the loop result is registered in an owned slot, as for a returned record update.
Existing result normalization makes the result independent before releasing that slot and the
loop parameter. Runtime-owned constructors, back-edge arguments, unresolved layouts and fields
whose retains are already handled by call cleanup are excluded. This is an exit operation, not
a copy of the graph at each back edge (`GRC_NO_LOOPRESULTCTORFIELDRETAIN`, stage 0; mirrored by
`keepLoopResultConstructorFieldRetainOwned` in stage 1). The unchanged regression lives in
`selfhost/tests/returned-constructor-field` and the last-registered leak template.

### Buffered standard output

`Ashes.IO.writeBuffered` and `writeBufferedLine` append to a process-wide 64 KiB stdout buffer.
The generated runtime flushes it when full, before direct stdout writes, on explicit
`Ashes.IO.flush`, on normal entry-point return, and before panic/runtime failure output. Values
larger than the buffer flush pending bytes and bypass it. A fair ticket lock serializes buffer and
direct-write access across threads on every native target; ordering between concurrent source calls
is unspecified.

### Ending through `Ashes.IO.exit`

`Ashes.IO.exit` does not return, so the releases a function's scopes would run on the way out are
unreachable after it. Lowering therefore evaluates the exit code first and then, before the exit,
releases every value the calling function still owns, innermost scope first, exactly as its scope
exits would: let-bound owners, pending match scrutinee and pattern owners, and, in a tail-recursive
loop body, the parameters the loop owns (released as at the loop's return, guarded by their active
flags). The program entry's scopes hold the top-level bindings, so an exit called from the entry,
directly or piped (`args |> run |> Ashes.IO.exit`), ends the program as its normal end does. The
exit then flushes buffered standard output and, under `ASHES_RC_LEAKCHECK=1`, reports the live
count. The releases belong to the exit's path only; the other arms of an enclosing `match` or `if`
keep their own.

Three kinds of value stay live at an exit:

- **Callers' values.** Only the function calling `exit` releases; the frames below it are not
  unwound, so a list a caller holds across the call is still live.
- **Temporaries of an expression in progress**, such as an argument already evaluated for a call
  whose later argument is the `exit` (`f(build(n))(Ashes.IO.exit(1))`). They are not scope owners.
- **Values a closure captured, and coroutine bodies.** A captured value is left to its closure, as
  the scope exit leaves it, and an `async` body releases nothing at an exit: its frame is split at
  each await and the task owns what crosses one.

`exit` cannot be passed as a value (it must be called directly), so every exit is one of these call
sites. `GRC_NO_PROCESSEXITRELEASE=1` restores the earlier behaviour, an exit with no releases.

### Task and capability regions

Task frames and capability-handler state are scheduler-owned regions rather
than ordinary RC cells. Suspension and resumptive control flow can retain state
non-linearly; keeping one explicit region owner avoids publishing a partially
RC-managed graph across those edges. Spawned roots have private arenas that are
reaped on completion. Their fixed initial 4 MiB chunk leaves its far footer
page untouched: the reaper derives that first chunk from the task address,
while chunks allocated on growth use the normal footer/previous-end chain.
This preserves variable-size reclamation without faulting a second physical
page for every short-lived request. Main-task and async-TCO regions use scoped
or restart watermarks. Multi-scale RSS tests cover task runs, detached
handlers, HTTP keep-alive loops, and capability-bearing TCO; a native
minor-fault gate covers the lazy initial task footer.

### Threads and structured parallelism

RC counts are deliberately thread-local and non-atomic. Ashes does not yet
implement Perceus `tshare` marking. `Ashes.Task.Parallel` therefore never
publishes an RC cell directly to another thread: captures and results cross the
boundary through independent deep copies, and each worker owns its arena, RC
region, and free list. The parent waits for true worker exit before reclaiming
the worker stack, TCB, regions, and copied result source.

A closure never crosses a fork. A `both` whose thunks yield a function value, bare or inside a
constructor or a tuple, is lowered sequentially: both thunks run on the forking thread and in its
arena, and no thread is created (measured as `clone` calls of a program running
`Ashes.Task.Parallel.map` over 60 and then 40 elements: 0 when the mapped function returns a
closure, 73 when it returns an `Int`). The same holds for a list or tuple without an arena copy, such as
a list of lists of strings, on either side: the pair owns both counted results. Closures a worker
builds, keeps and applies stay inside the worker and end with its arena and RC region. A closure
copied onto the counted heap may therefore keep pointing into the arena it was made in.

Per-thread allocator state is reached through `%gs` on linux-x64, the TEB
`ArbitraryUserPointer` on Windows, and ELF local-exec TLS via `TPIDR_EL0` on
linux-arm64. The worker cap comes from `--parallel-workers` or the detected core
count; `Ashes.Task.Parallel.withWorkers` may lower that cap dynamically but
cannot raise it. Direct cross-thread RC publication requires a future atomic
or thread-share transition.

### Persistent collection region

The in-place reuse specialization (a `Map`/`HashMap` update, a user trie's upsert) builds on
reference-counted cells, not in a region of its own (`GRC_NO_COUNTEDREUSESPECIALIZATION` restores
the persistent to-space/blob region below; stage 0). A call takes it only where the caller runs
without general reference counting: a function a `Task.Parallel` worker may run, say, whose
accumulator would otherwise be rebuilt in the worker's arena on every call; and under general
reference counting where the accumulator is a loop parameter placed on the counted heap that the
loop hands to the specialization as its tail self-call's argument (every tail self-call passes the
parameter there, or that call on it). The loop's entry owns a reference to the parameter (adopting
a transferred one, retaining or copying a borrowed one), the call consumes it, its result is the
owned successor, and the back edge releases no predecessor (`GRC_NO_OWNEDSPECACCUMULATOR` keeps the
ordinary call, which takes the accumulator borrowed and copies the path it rebuilds: on a
sequential 1BRC of 30M rows of 3 stations 52.6G instructions against 15.3G, 10M rows of 10,000
stations 59.8G against 18.3G). Any other general reference counting call takes the ordinary call.
In the body, a fresh node is a counted cell and a fresh
nullary node the shared immortal cell; a value kept from outside the accumulator (a key, an
upsert's value) is retained when counted and copied onto the counted heap otherwise. A matched
node becomes a token through a run-time test: a unique counted cell is rewritten in place, its
children moving into the arm's binders, and a child the arm never uses is released; a shared cell
is released and the children the arm uses retained, so the arm builds a counted copy; an arena
node (an accumulator the caller built in its arena, unique by the call's qualification) is
rewritten in place. An arm that could keep a child twice, or on some paths only, declines the
specialization. On 1BRC (4 workers) the counted body runs 30M rows of 3 stations in 0.16 s and
304 MB (300 MB of it the mapped input; the region body took 0.18 s and 623 MB) and 10M rows of
10,000 stations in 0.51 s and 2.5 GB (0.50 s and 2.7 GB), and its peak no longer grows with rows.
The 10,000-station peak is the merge path, which worker code without general reference counting
rebuilds in the worker arena.

A shared immortal cell (a nullary constructor, an `Ashes.IO.File.mmap` view) takes a page of the
counted region of its own, outside every thread's chunks: a worker that creates it first must not
free it with its chunks when it exits. An mmap view being counted and immortal, an owned reference
to it is the view itself: a copy onto the counted heap used to duplicate the whole mapped file.

Under the switch, the region specialization keeps new nodes and copied keys/values in the
to-space/blob region; they survive loop watermarks; same-key updates overwrite compatible storage
in place after region and capacity checks.

There a node keeps a copy of each value it stores, never the value itself, so a call
into the specialization borrows every argument but the map, and an owned value
a field was copied from (the result of an upsert's closure, say) is released
once copied. Nothing reclaims the region: a map the specialization built stays
there after its last use, as does each value a call site copies in for a
generic function's quantified parameter, so a loop that builds a fresh map per
round grows by that map every round.

A string passed to a quantified parameter skips that copy when the call's final
result has a resolved layout with no closure in it: the caller passes an owned
reference instead (a retain of a reference-counted string, a reference-counted
copy of any other) and hands it over unadopted, so it is released once the
result is copied out, or parked in an owned slot while an arena result may hold
it (`GRC_NO_GENERICSTRARG`, both stages). A loop inserting into a generic tree
used to grow by one blob copy of the key per call. A call inside a generic body
whose result type is still unresolved there (`Map`'s own worker, for one) still
copies, since it has no point at which the result is copied out.

An argument of a call whose final result is a closure or holds one
(`delay(join(""))(names)`, a partial application) may be read by that closure for
as long as it lives. The caller passes a counted reference (a retain, the
reference of a fresh value, or one counted copy of an arena value) and keeps it
behind the result: released at its own return, or with the round of a loop that
hands nothing on, and given with the other owners to a caller that asks
(`GRC_NO_GENERICARGUMENTBEHINDRESULT`, stage 0). The persistent copy used to cost
the argument's whole length at every call: 2,000 calls with a list of 8,000
strings took 762 MB, and take 8 MB.

A value of the contract's types passed to a quantified parameter goes the same way: it is
retained when it is reference-counted, or copied onto the reference-counted heap when it is still
in the arena, and released after the call (`GRC_NO_GENERICADTARG`, both stages). A loop handing a
fresh syntax tree to a generic walker (`walk(items)(trailing)(0)`, `trailing` never annotated)
used to grow by one to-space copy of the tree per call.
So does a list of strings, inline values or the contract's values, settled by a final result of the
contract's types as well (`GRC_NO_GENERICLISTARG`, both stages): a loop calling
`expand(pattern)(["env"])`, whose `environment` parameter is generic, grew its resident memory by one
to-space copy of the list per call while its reference-counted heap stayed flat.
A variant with a fixed shallow copy (an enum of nullary constructors, a record of scalars) is
retained or copied onto the reference-counted heap the same way, lent to the callee as the
persistent copy was, and released once the result is copied out (`GRC_NO_GENERICSHALLOWADTARG`,
stage 0): a loop inserting an enum value into a fresh map grew by one 8-byte copy per insert.
A string goes the same way when the final result is of the contract's types without a fixed
copy-out, a tuple holding a tree say, which the caller normalizes, retaining or copying the string
(`GRC_NO_GENERICSTRCONTRACTRESULT`, stage 0): `Array.append(fromInt(n))(array)` grew by one blob
copy of the string per call.

Inside a generic body, a string read out of the function's own parameter, whose type has no
layout there, is passed to a generic parameter of a call whose final result has no layout either
as it is, not copied (`GRC_NO_PARAMETERPARTGENERICSTR`, stage 0). That call's result is an arena
value that already aliases the parameter's other parts uncopied (a rebuilt tree node's subtrees
and value), so it lives only while the parameter is borrowed, until the caller that resolves its
type copies it out, retaining or copying the string as it does those parts. `Map`'s worker
rebuilding an existing node passed the node's key to `makeNode` this way, and a loop of two
inserts into a fresh map grew by one key copy per rebuilt node.

Bytes and a tuple of inline values take the string's hand-over too (`GRC_NO_GENERICBYTESARG`,
`GRC_NO_GENERICSCALARTUPLEARG`, stage 0), and a value of a sole nullary constructor (`Unit`) is
passed as the program's shared immortal cell for its tag instead of a copy
(`GRC_NO_GENERICNULLARYARG`, stage 0): a loop inserting `(n, 1)` into a fresh map, passing `Unit`
to a generic helper and keeping a fresh `Bytes` grew by 55 bytes per round.
With `ASHES_TOSPACE_REPORT` set, `ashes compile` prints `ashes-tospace N specialization-bodies M`
to stderr: the persistent-region instructions in the program the backend receives, outside and
inside the functions that build to-space cells (the specialization's bodies). `N` is 0 outside
generic bodies whose call results have no layout and partial applications whose closure may keep
the argument.

### Cycles

Reference counting does not collect cycles. RC admission is limited to acyclic
immutable graphs: inductive ADTs, lists, tuples, records, scalar heap buffers,
and non-self-referential closure environments. Task/scheduler links remain
region-owned. A future mutable reference type or cyclic closure representation
must add cycle handling or be explicitly excluded from RC admission.

### Runtime payload layouts

| Value | Payload addressed by the value pointer |
|---|---|
| String / Bytes | `[length_and_view_flag:i64][bytes...]`, or for a view `[length_and_view_flag:i64][pointer_to_bytes:i64]`: every reader of a text the program supplies finds the bytes through the flag, the socket send and the file write included. No zero byte is promised after the bytes: a text whose length is a multiple of eight has no padding, and a view ends inside another text. A builtin that hands text to code expecting a terminator (a path, a host name, the PEM texts of `serveTls`) copies it into a buffer one byte longer that ends in zero |
| String / Bytes | `[length_and_view_flag:i64][bytes...]` |
| BigInt | `[sign_and_limb_count:i64][limb0:i64]...` |
| List cons | `[head:i64][tail:i64]`; nil is zero |
| ADT / record | `[tag:i64][field0:i64]...` |
| Zero-cost nominal type | Exactly its sole constructor payload; no tag or wrapper cell |
| Tuple / environment | `[word0:i64][word1:i64]...` |
| Closure | `[code:i64][env:i64][packed_env_size_and_ownership:i64][dropper:i64]` |

An RC value has the common 16-byte allocation header immediately before this
payload. Read-only literals and borrowed views do not. Stack allocation remains
available for short-lived compiler-proven values.

Transparent aliases are expanded before unification and therefore have no runtime layout. A
zero-cost nominal type remains distinct during semantic checking, then construction, matching,
ownership classification, resource containment, temporary-layout tracking, and FFI ABI selection
delegate to its payload representation. Wrapping never creates an RC cell, and unwrapping never
loads a tag or field.

The closure packed word reserves bit 63 for runtime-managed result ownership,
bit 62 for RC-argument adoption, bit 61 for a reference-counted closure, bit 60
for a result owned under the general contract, or one of another type the function
always retains or copies at its return, so that it holds a reference of its own
even where it is the argument (`GRC_NO_RETAINEDRESULTBESIDEARGUMENT`), bit 59 for a curried stage whose
call returns a fresh closure holding a take-over record (below), bit 58 for a
closure whose environment is owned when copied, and the low 58 bits for
environment size. Bit 58 is set when the environment is empty or when the
closure's label has an environment normalizer that copies every capture into a
value the copy owns and a dropper that releases them: no capture of a type
variable's type, of a kind the normalizer cannot copy, or of another closure
other than the closure itself (`GRC_NO_ENVOWNEDBIT` leaves it clear on every
non-empty environment). A reference-counted copy of a closure with the bit holds
no arena pointer; one without it would copy some capture's bytes unchanged.
Closure code uses the internal `(env, arg, owns_arg) -> value` ABI. When
`owns_arg` is set, a normalizing direct-parameter entry adopts the transferred
RC root. A caller retains the root when it must keep its own reference, while a
fresh result can transfer its existing reference. Otherwise the entry
defensively copies an arena graph. Curried parameters already captured in an
environment do not advertise direct-argument adoption through bit 62: a partial
application can be called more than once, and a stage closure that released an
adopted capture would release it once per call.

A generic function cannot release a value of a type variable: it has no layout
and no dropper for it. It can still own such a value, provided every path moves
it exactly once — returns it, or hands it to a call that takes it over. A
function whose type-variable parameter is used that way on every path is an
*adopting* function for that parameter, recorded in its ownership summary. Its
adoption is a mode the caller picks per call, so a caller that cannot prove the
value will be taken over keeps the borrowed protocol above.

The mode travels in a *record*, not in the ownership word. Bit 0 of that word
cannot carry it: a caller sets bit 0 whenever it retained an argument the
callee's result may keep, partial applications included, and releases the
argument again after the call unless bit 62 says the callee adopted it. The
word's three low bits are all taken, so no other bit is free either.

- A *recording stage* is a curried stage whose argument can be taken over:
  either a stage whose parameter is of a reference-counted general-contract
  type, captured by every later stage of its chain, whose final stage
  normalizes its result to hold references of its own (a *take-over* stage);
  or the stage of an adopting function's type-variable parameter (a *mode*
  stage). It appends one record word to the environment of the next stage's
  closure, after the captures, and stores 0 there; each later stage copies the
  records it holds into the environment of the closure it builds, in the same
  order. A chain with a self-recursive or recursive-group stage after the
  recording stage, a shared trait-method lambda or a coroutine body gets no
  record.
- Bit 59 marks a closure whose call returns a closure freshly made by that
  call, whose last environment word is the record for the argument just
  passed. A recording stage carries it only when its body is exactly the next
  stage's closure construction. A stage that returns its argument's partial
  application of a mode stage (`Map.foldLeft`'s `state` stage returning
  `go(state)`) carries it too: that call builds go's next closure, so the
  closure returned is fresh. No stage that can return an existing closure (a
  captured or top-level one, one picked by a match, a memoized one) carries it.
- The caller that picks the owned mode calls the stage, reads bit 59 on the
  closure it called, and when it is set stores 1 into the returned closure's
  environment at its size minus 8, read from the packed word, so the same code
  serves an unknown closure. An adopting function's self call at the adopting
  position, whose returned closure is the function's own final stage, stores
  its mode at that stage's record slot, known statically. Either store happens
  only in a saturated chain the caller lowers itself, applying the returned
  closure next, so a closure whose record is 1 is called once and copied by
  nobody in between. Currying-stage inlining collapses a link with a store at a
  constant offset into the returned closure's environment by redirecting the
  store into the caller's stack environment, and declines a link whose store
  reads the size at run time; the record store an inlined stage makes is the
  constant 0. Copies of a closure keep the record: an arena copy moves the
  environment's bytes and a reference-counted copy's environment normalizer
  copies the record words.
- The caller retains the value it hands over (or copies an arena value onto the
  reference-counted heap), so its own reference and its release after the call
  are unchanged, and takes the result over as owned. It picks the owned mode
  only when every closure the function hands the value to is an argument whose
  stage carries bit 59: a known function, a closure a local `let` binds (its
  local is stored once in the caller, by that closure's construction), or a
  partial application of either. A closure picked by a condition or read from a
  value is not one (`GRC_NO_LOCALCLOSUREROUTE` drops the local `let` case).
- A take-over stage's final stage releases the adopted capture once when its
  record is 1, after its result has been normalized to hold references of its
  own.
- An adopting function's body reads its mode stage's record as its mode. In the
  owned mode a self call or a call of another adopting function passes the
  value on owned, setting the record of the closure the adopting stage returns
  to 1; an intermediate stage of an unknown callee receives the value, and when
  that closure carries bit 59 the closure it returns gets record 1; the final
  stage of a call that took the value over is not asked for an arena result; a
  returned value is owned. In the borrowed mode the body behaves as before.

A fresh reference handed over for the callee's result to keep is settled after the call. An adopting
callee owns it outright; otherwise the caller releases it, consulting the callee's result-ownership
bit only where a result of that type could hold a value of the argument's type at all. Structural
containment answers that last question: the result type itself, everything under its type arguments,
and a named type's constructor field types, with an unresolved variable, a rigid type parameter, or a
function value — which can have captured anything — answering yes. A producer mapping records to
their labels returns a list that cannot hold the list of records it consumed, so its adoption flag
alone decides and the input is released. Reading the result-ownership bit unconditionally instead
keeps the reference on every reference-counted result, stranding the whole consumed argument — its
spine, its elements and their own children — once per call.

Stage 1's containment walk shares its visited set across sibling constructor fields. Keeping only
the current path makes a shared type graph expand once per path, which can take exponential time
during compiler lowering. Identical named instantiations are expanded once per query, while
different sibling instantiations are searched separately. Recursive expansion of the same name
at changing type arguments conservatively answers "may contain" to bound non-regular recursion;
a negative answer for one instantiation must never justify a release for another. Structural type
arguments are checked before the visited-set test. Stage 0 already shares its expansion set
across siblings.

When checking whether a result may hold any heap part of one owned value, stage 1 searches the
result graph once against the complete candidate list. This is the same existential answer as
running a separate containment query for every candidate: expansion, path checks, and conservative
unknown outcomes do not depend on the candidate until a match succeeds. Empty candidate lists
answer false without entering the walk. The shared traversal is local to one immutable lowering
state, so resolved types and constructor fields never survive into a different substitution or
constructor environment. Exact structural equality and the existing recursive-type rules remain
the release proof; no approximate membership answer is used.

Types cannot answer that question when the result's element type equals the argument's — a map from
strings to strings — and the hand-over is what a caller falls back on whenever the callee's result
reach is unproven. A complete reach account settles it without types: a callee that provably never
holds the argument whole takes the ordinary consumed-argument release instead, giving up the spine it
handed over while preserving the elements the result may still hold.

A `let recursive ... and ...` group whose members tail-call each other is lowered into one dispatch
loop. That loop is synthesized while the group is lowered, after the move analysis has run, so it is
summarized on its own: its parameters get the structural facts an ordinary recursive loop gets, and a
fresh reference-counted value one member hands its sibling (`withdrawStoredRetains(storedValuesOf(cell)(instructions)([]))`)
is placed and released like an ordinary loop's successor (`GRC_NO_DISPATCHFACTS` turns this off).

### Stacks

Heap allocators serve values; call frames use the ordinary machine stack, and
the compiler does not install guard handlers — exhausting a stack faults the
process (SIGSEGV on Linux, stack-overflow exception on Windows). Tail-recursive
loops (including eligible `let recursive ... and ...` groups, which lowering merges
into a single dispatch loop) run in constant stack space; only non-tail
recursion depth is bounded by these sizes:

- **Main thread, Linux (x64/arm64).** The ELF images do not override the
  platform stack, so the main thread gets the OS default (`RLIMIT_STACK`,
  commonly 8 MiB).
- **Main thread, win-x64.** The PE optional header reserves 8 MiB
  (`SizeOfStackReserve`, 4 KiB initially committed). The reserve can be
  overridden at compile time via the `ASHES_WIN_STACK_RESERVE_BYTES`
  environment variable read by the PE linker.
- **Parallel workers.** `Ashes.Task.Parallel` workers get 1 MiB by default —
  `mmap`'d on Linux for a static executable, given to `pthread_create` for one
  that loads libc (glibc adds a guard page), passed to `CreateThread` on
  win-x64 — configurable with the `--parallel-stack-size` CLI flag.

How a linux worker thread is made depends on the executable. A static Ashes
image loads no libc: its runtime makes system calls directly and keeps every
per-thread value in its own control block (GS on x86-64, the arm64 TLS block),
so a worker is a raw `clone` thread on a mapped stack, joined through the
kernel-cleared exit word. An image with any shared-library import runs under the
dynamic loader, and glibc's thread pointer, malloc caches and `errno` are live;
a raw thread would share the starting thread's, so every worker is started with
`pthread_create` and reaped with `pthread_join`. The x86-64 worker still points
GS at the control block its starter prepared; an arm64 worker uses its glibc
static TLS copy, which holds the image's arena cursors. The compiler reads which
case applies from the object, as the linker reads it: it compiles with the
likely choice and again with the other when the object's imports say otherwise,
so the choice depends on the program alone (`CompileLinuxObjectWithWorkerThreads`;
stage 1's `compileWithWorkerThreads`). Windows workers are `CreateThread`
threads either way. A program ends with `exit_group`, so a worker that ends it
takes every thread with it.

---

## Trait Lowering

Stage 0 records how each emitted dictionary parameter maps to the generalized
scheme's constraint ordinal. The declaration fixes the physical parameter order,
but type inference may allocate variables in a different order (for example,
tuple-pattern fields versus curried arguments). Calls and active dictionary
references use that mapping rather than assuming matching ordinals. The
`constrained_lookup_preserves_dictionary_positions.ash` regression exercises three
same-trait requirements with string and integer arguments in differing field order.

Self-hosted let, let-rec, top-level, and recursive-group inference generalize against
the surrounding environment after applying the binding's checked substitution.
`generalizeUnderSubstitution` follows only the environment schemes' free variables;
quantified variables are excluded first. This keeps newly exposed argument, result,
constraint, and capability-row variables of a captured monomorphic value monomorphic,
while independent bindings still generalize. The value type and constraints passed
to this helper are already resolved. A closed candidate skips the environment scan.
`CapturedEnvironmentInferenceTests` covers these boundaries and independent polymorphism.

`RecursiveTraitEvidence` provides the pure self-reference elaboration for a monomorphic
recursive body: each free reference receives its ordered dictionary parameters before
dictionary lambdas are wrapped and recursive call-shape analysis runs. Lexical binders
shadow the recursive name; a binder that would capture an inserted dictionary reference
or an unsupported syntax variant makes elaboration fail. Call spans and layout survive.
Its caller must then use the physical self type, without inserting evidence a second time.

The source surface, coherence rules, and type-system behavior are specified in
[Language Reference](../reference/language.md) section 21. Trait selection is entirely static; there
is no runtime registry, name lookup, or open-world dispatch.

### Symbols, constraints, and resolution

Project stitching registers every visible trait and implementation before expression lowering.
Traits, methods, implementations, supertraits, and source provenance have dedicated immutable
semantic symbols. Constrained type schemes retain canonical `Trait(type...)` requirements alongside
their rank-1 HM type. Inferred constraints are elaborated before runtime lowering, so written and
inferred requirements use the same evidence path.

Resolution freshens each candidate head, tests it by unification without mutating caller inference
state, and requires exactly one applicable implementation. Conditional requirements and supertraits
form a `TraitEvidencePlan` proof tree. Cache keys, candidate order, method order, and traversal order
are ordinal and canonical. Repeated goals, non-decreasing conditional requirements, supertrait cycles,
missing implementations, ambiguous implementations, overlap, and orphan violations all become
bounded diagnostics with source provenance; resolution never falls back to source-order selection.

### Dictionary ABI

A constrained function is elaborated to curried hidden dictionary parameters placed before its
ordinary source parameters. Dictionaries are immutable compiler-generated values. A one-field
dictionary is represented by that field directly; a larger dictionary is an ordinary tuple-shaped
allocation with one eight-byte field per entry. Method closures come first in ordinal method-name
order, followed by direct supertrait dictionaries in ordinal qualified-trait order. Multiple root
constraints are passed in ordinal qualified-trait order, with canonical printed type-argument order as
the stable tie-breaker. Each root slot retains the complete instantiated constraint identity, including its type
arguments, so two slots such as `Eq(a)` and `Eq(b)` never alias merely because they share a trait name.
Syntax-only call rewriting declines ambiguous same-trait mappings; semantic lowering selects the slot
after ordinary arguments have unified the constraint types.

The function body destructures each dictionary once and rewrites `Trait.method` references and
trait-backed operators to the corresponding method value. Calls at abstract types thread the
lexically available dictionary. Calls at concrete types construct the unique evidence plan and apply
it before ordinary arguments. Recursive and mutually recursive edges explicitly forward the hidden
parameters; nested or escaping closures capture them through the normal closure environment. The
resulting closures and dictionary tuples therefore participate in ordinary ownership analysis,
Perceus insertion, async-frame capture, and tail-call lowering without a trait-specific lifetime
model.

Default methods are filled while constructing the selected dictionary. References between methods
use the dictionary being constructed, and their dependency order is checked before lowering. Derived
implementations are expanded into ordinary implementation declarations before registration, so they
use this exact ABI and resolution path.

Every use of a concrete instance constructs its own dictionary value, but the implementation
lambdas behind that value are compiled once per program. A fully concrete method implementation is
lowered the first time its dictionary is built and recorded under the goal, the method, and the
construction context (the enclosing instances whose self-ties it may capture, the hidden dictionary
parameters active at the site, and whether the site lies in a coroutine body); a later construction
in the same context with the same captures emits only the environment and the closure object over
the recorded function. Nested instances built inside a method body (a field type's own `Eq`, a
list element's `Show`) are compiled inside that single body, so the emitted code grows with the
number of instances a program uses rather than with the number of places it uses them.

### Self-hosted constrained bindings

The self-hosted Core lowerer keeps a constrained binding's source scheme separate from its physical
closure type. The closure receives the ordered dictionary parameters before its source parameters;
method projections remain inside that complete lambda prefix so recursive calls retain their
physical tail-call arity. Free recursive references forward the existing dictionaries, including
references used as values. Each call instantiates the source scheme independently and uses a private
callee binding, leaving references to the original polymorphic name in argument expressions intact.

Dictionary slots keep their definition order through generalization and instantiation, even when two
requirements instantiate to the same type. Ordinary methods precede supertrait dictionaries in the
physical layout. Newly emitted bindings resolve their provisional types before publishing a logical
scheme; already-generalized aliases preserve their quantified variables. Query environments apply
substitution only to free variables of a scheme. Concrete and outer-fixed requirements remain the
responsibility of the scope that introduced them.

Call inference reads the same registered constructor schemes, nominal and alias types, intrinsic
builtins, seeded trait methods, and external direct/first-class contracts as Core lowering. Static
query bindings are cached when their metadata is registered. Closed global references retain their
logical schemes; a registration-time flag identifies schemes with free IDs that must be resolved
against the current substitution at a query. Current lexical bindings take precedence. This context
projection avoids rebuilding all static constructor and builtin bindings at every constrained call;
it does not eliminate the separate traversal of live bindings or argument re-inference.

Dictionary closures and tuples use ordinary lexical ownership scopes. Their owners close after the
normal call-result normalization, so a returned closure or aggregate must preserve any evidence it
captures. Dictionary construction cannot consume reuse tokens belonging to the source arguments.
The supported ordinary operator evidence path currently covers `Eq`, `Ord`, and `Not`.

The self-hosted concrete-copy registry retains original source and logical schemes for constrained
top-level functions and wrappers that reference them, including wrappers with fully concrete types.
A bound candidate must match its original program-entry local slot; ambiguous captures keep the
ordinary dictionary path. Copies require saturated source arity, closed ordinary arguments and
results, and proven empty capability rows. Only quantified source row variables may receive a pure
instantiation. Higher-order arguments and unresolved or effectful rows decline this path.

Copy generation starts without caller locals, active dictionaries, reuse tokens, or special fresh-input
ownership flags. It resolves transitive candidates through the registry and accepts only a closed
result without surviving non-tail self references. A failed trial discards its generated state and
uses the ordinary dictionary call. Accepted copies use ordinary ownership lowering and closure-call
normalization; their cache is keyed by candidate identity and exact concrete argument types, with
separate variants per candidate. These structural gates do not substitute for native lifetime tests.

### Specialization and observability

Primitive trait-backed operators retain their dedicated semantic IR instructions after resolution,
preserving the existing integer, unsigned, floating-point, string, and BigInt backend paths. Nominal
and abstract calls use ordinary closure application. Two bounded concrete cases clone the function
once per concrete instantiation and report a `TraitOperatorSpecialization`: recursive constrained
functions whose ownership facts prove an affine self-appending `Str` accumulator, and capture-free
non-reuse helpers with one primitive constraint and fully concrete ordinary arguments. The latter may
also specialize inside a reuse specialization, so collection helpers such as an integer `hMax` do not
repeatedly construct and invoke an `Ord(Int)` dictionary in a hot path. Keeping this gate narrow avoids
bypassing evidence carried by captured or higher-order arguments. Each clone lowers its trait-backed
operators directly and retains the original tail-call ownership facts. Disabling trait-operator
specialization keeps the dictionary-only path for differential validation without changing trait
resolution or observable behavior. Concrete evidence construction and other known-closure calls may
subsequently be folded or devirtualized by the normal IR optimizer, but those optimizer passes are not
required for correctness.

`--emit-ir lowered|final` carries stable trait-evidence annotations listing dictionary parameters and
resolved implementations. `--explain traits` renders the same facts, while `--explain memory` includes
them with ownership, RC, reuse, and representation decisions. These annotations retain source paths
and offsets only; they do not expose inference objects or runtime addresses and do not affect code
generation.

---

## Capabilities Lowering

The capability surface and typing rules are specified in
[Language Reference](../reference/language.md) section 20; this section documents how they compile.

### Capability typing: the ambient row

Typing threads an **ambient capability row** through lowering. Each lambda's arrow carries a row
variable that becomes the body's ambient row; operation calls insert their capability into it. At an
application, an *open* (inferred) callee row unifies with the caller's ambient row, while a
written *closed* row only subsumes into it — calling a `needs {Prices}` function from a
`{Prices, Clock}` context is fine. A `handle` lowers its body under `{handled capabilities | t}` with
`t` unified into the enclosing row, which is what makes handlers transparent to capabilities they do
not list. Rows generalize with let-polymorphism; the ambient row's variables count as part of the
environment (the row analog of the value restriction). Unsigned operations infer monomorphically
within the compilation unit by unifying all perform-sites and handler arms.

Runtime-provided marker capabilities use the same rows without handler evidence. Direct and
higher-order builtin calls insert `ConsoleIO`, `FileRead`, `FileWrite`, `ProcessSpawn`, `ProcessExit`, `TimeRead`,
`EnvironmentRead`, `NetListen`, `NetConnect`, or `Stop` at their acquisition site. External
declarations carry a closed runtime row in `IrExternalFunction.RuntimeCapabilities`; ordinary
externals default to `UnsafeFfi`, while declared resource destructors default to the empty row. The
top-level unsatisfied-capability check recognizes these runtime-supplied names, but closed-row
subsumption still rejects omissions. Possession-only operations on an existing handle do not insert
another marker.

### Handler evidence: dynamically-scoped globals

Handler evidence is dynamically scoped, with no per-call threading. The backend materializes one
module global per declared capability (`__ashes_capability_handler_<i>`, index = declaration order)
holding a pointer to the innermost installed handler frame for that capability, 0 when none. A
`handle` expression stack-allocates one frame per handled capability:

```text
[0 .. numCapabilities-1]              snapshot of every capability global, taken before any of this
                                 handle's frames install
[numCapabilities]                     pointer to the handle's shared posts-list head slot
[numCapabilities + 1 + opDeclIndex]   one arm closure per operation (declaration order)
```

and installs it by writing the frame pointer into the capability's global; on body exit it restores
the global from the frame's own snapshot slot. A perform site loads the capability's global (O(1) —
no search), swaps **all** capability globals to the frame's snapshot, calls the arm closure with the
operation's arguments through the ordinary closure ABI, and swaps back. The snapshot swap is what
gives correct deep-handler semantics: an arm runs under the evidence in scope at its handler's
installation (with the handler itself removed), so an arm performing its own capability reaches the
next outer handler, and handlers installed between the handler and the perform site are invisible
to the arm. Typing makes a missing handler unreachable; the emitted guard panics with a clear
message rather than dereferencing null if that invariant is ever broken.

A tail-resumptive arm compiles to an ordinary closure: every tail-position `resume(e)` is
rewritten to `e` at the AST level ("resume with v" is exactly "return v to the perform site"), so
there is no continuation capture at all.

The perform site owns the arm's result the way any closure call owns an unknown callee's result.
An arm closure carries the result-ownership bit its compiled body earned (an arm that resumes
with its own parameter normalizes that parameter into an owned reference-counted value and
returns it). When the operation's result type has a complete copy-out layout (a string, bytes, a
shallow-copyable ADT, or a list over such heads), the site reads that bit at the saturating
call, keeps a reference-counted result as newly produced, and normalizes an arena result into a
reference-counted copy. Every other result (one whose layout is still unresolved, or a heap shape
with no flat copy-out such as a constructor or `Result` holding a string), and every result at a
site in an `async` body that completes without suspending, asks the arm for the arena form through
bit 1 of the ownership word instead; the arm's epilogue copies a reference-counted result into
the arena and releases the original, and does nothing when its result never was
reference-counted. The self-hosted compiler's perform site follows the same plan (it has no
coroutine bodies, so only the layout decides). A `handle` whose body value is owned this way applies its `return` arm as a
continuation `given pattern -> body` under the same contract as a post: the value is retained
only when the closure's entry adopts reference-counted arguments, the result is adopted or
normalized by the closure's returns bit, and the original is released once the result cannot
reach it. The posts fold applies each one-shot continuation the same way, so the handle's value
stays reference-counted through every post and its caller releases it exactly once. A fold that
starts from an arena value asks each post for its result in the arena through bit 1 of the
ownership word, so a post that builds a reference-counted value copies it out and releases the
original (`GRC_NO_POSTARENARESULT`). The self-hosted compiler folds the same way: a
reference-counted starting value whose type has a
complete copy-out goes to each post under the owned-argument contract, and any other starting
value asks each post for an arena result. The
self-hosted compiler applies the `return` arm inline instead, as a `let` of the body value scoped
over the arm and bracketed like a nested `let`: the binding adopts a newly produced body value and
releases it when the arm's result does not hand it on.

A function that installs a handler keeps its match scrutinees off the reference-counted owner
path, because a pending post can leave a scope's result as a raw arena pointer. A perform result
is the exception: the site adopts it into an owned reference-counted value on both of its
branches, so a `match` directly on `perform` there lowers as a `let` binding of the result scoped
over the match. The binding owns the value and releases it after the match, and the arms read its
parts as views copied out of their scopes (`GRC_NO_PERFORMSCRUTINEE`).

An adopted perform result appended to a loop's string accumulator in place (`ConcatStrTip`) is
released once its bytes are copied, as a plain concatenation releases its operands
(`GRC_NO_TIPRIGHTRELEASE`, both compilers). One stored as the head of an arena cons cell is copied
into the arena and released at the cons, since an arena cell never releases its head and a
caller's copy-out copies the heads without dropping them; a cell's retain of a `let` binding's
string is replaced the same way, except where the back edge copies the cell or a late release
still names the duplicate (`GRC_NO_ARENACELLFRESHHEAD`, both compilers). When the cell is part of a
call's argument, its retain was also collected for release after the call; the cell's immediate
release takes it out of that collection, so the call does not release it a second time
(`GRC_NO_FORGETARGRET`, both compilers).

A tail-recursive loop that may run while a handler's one-shot post is pending gets no
reference-counted placement for its list accumulator, so the successor cells it conses onto that
accumulator stay in the arena with it and the loop takes the compacting back edge. A counted
successor cell (its head a perform's adopted result) made the accumulator a counted list that
nothing released: the loop returned it under an arena result flag and the caller copied it
(`GRC_NO_HANDLERCONTEXTARENACELL`, stage 0). Stage 1 needs no counterpart: it places that
accumulator on the reference-counted heap by its own design and returns it as an owned result.

An arena constructor cell built without general reference counting treats a field as an arena cons
cell treats its head: a newly produced reference-counted string stored there
(`Item(perform Cap.get(Unit), i)`) is replaced by an arena copy, and the original is released
before the cell is built (`GRC_NO_ARENACTORFRESHFIELD`, stage 0; stage 1 does not leak on this
shape and needs no counterpart). A newly produced list, tuple, record or variant field is replaced
by an arena deep copy when every value it reaches can be copied, and the original is released the
same way, so `Item(perform Cap.get(Unit), i)` with a `List(Str)` result no longer strands the list
(`GRC_NO_ARENACTORFRESHAGGREGATE`, stage 0; stage 1 does not leak on this shape either).
An arena tuple literal does the same with its elements before it is placed: without the copy, a
fresh reference-counted string element (`(perform Cap.get(Unit), i)`) put the tuple on the
reference-counted heap to own it, and a caller without the contract took the handle's value as an
arena value and released neither (`GRC_NO_ARENATUPLEFRESHELEMENT`, both stages).
A tuple the cell asked for on the reference-counted heap that still ends up in the arena, because it
cannot own one of its elements, copies its fresh elements the same way: a recursive producer's
`(Ashes.Text.fromInt(n + k), build(3)(n)) :: rest` asks for a reference-counted name and keeps it.
A call through another module's export (`Names.collect(...)`, or the `let collected = Names.collect`
alias a selector import stitches in) resolves to the stitched binding's function label the way a
call by the binding's own name does. Unresolved, the caller could not see that the callee's compiled
result is reference-counted, so a fresh list it returned and the caller handed to a further call
(`pick(flag)(Names.collect(items)([]))`, whose result is the list or a new one over its elements)
was released by nobody: stage 1's `classifyParameterOwnership` list behind every callee's facts
(`GRC_NO_QUALIFIEDCALLEELABEL`, stage 0).
A function's non-tail call to itself by its own name (`appendExports(exportsFor(item))(collectExports(rest))`)
reaches the body still being lowered, so like a call through a captured self it reads the callee's
returns bit for a list result: a reference-counted result is owned by the caller and released once the
further call that took it returns. Taken unread, that list stayed with nobody: the export lists
stage 1's `collectCompatibilityExports` builds for a module interface (`GRC_NO_DIRECTSELFRESULT`, stage 0).
A nullary constructor built on the reference-counted heap is an immortal cell, so a tuple holding one
is not made a reference-counted tuple on its account: in stage 1's `buildLineTree` the base arm
`(LineLeaf, starts)` otherwise went to the heap with a copy of `starts` beside an arm through the
function's own call that builds an arena pair, and the caller, reading an arena result, released
neither (`GRC_NO_NULLARYTUPLEELEMENT`, both stages).
A pattern owner's duplicate an arena constructor cell takes is still a marker while the cell is
built, so the rule that hands a retain taken for an arena cell to an owned slot did not see it: stage
1's `listAt` returns `Some(head)` in the arena from a loop over the block list it normalized at its
entry, and once the marker became a retain, every call left the record copy with its successor list
behind. The marker now goes to an owned slot holding zero, and the marker is stored into it once the
pattern owners are placed and the marker turned out to be a retain (`GRC_NO_CTORMARKERSLOT`, both
stages). The constructor argument whose marker went to such a slot is recorded with the fresh ones
handed to slots, so a back edge that copies the arena cell as a successor and releases the
source's children skips that field: releasing it there as well released the promoted retain twice
(`GRC_NO_CTORMARKERSKIP`, stage 0).
A pattern owner's reference handed to a constrained (trait-dictionary) call for its result is released
right after the call when the callee's summary proves the result never holds that argument, as
itself or as a part: `lookupAssociation(site)(known)` returns a value of `known`, never `site`. Parked
in an owned slot instead, it waited for the loop's successors to hold references of their own, and
the arm whose accumulator keeps the call's arena result (`(site, label) :: acc` in a generic loop)
never released it: the label pairs stage 1's optimizer builds in `computeKnownCapturedClosureLabels`
(`GRC_NO_DICTUNREACHEDRELEASE`, stage 0; stage 1 calls such a callee through its ordinary call
path and keeps no such slot).
A curry stage's argument the caller retained for the final result (`devirt(firstKnownLabels)` handed
to a map, whose final result may keep parts of the list) is settled even though the stage's own
result is a closure: a stage that does not adopt the reference stores the pointer in an arena
environment, so the reference goes to an owned slot the function releases. Before, the settling
stopped at a function-typed result, and every such call left the whole list behind: stage 1's
optimizer kept every `firstKnownLabels` list to the end (`GRC_NO_CURRYSTAGESLOT`, stage 0; stage 1
already releases it).
A tuple literal placed in the arena as the head of a reference-counted cell (`(fn.label, n) :: acc`
over a reference-counted accumulator) holds the duplicates its pattern owners took for its elements,
and the cell does not store it: it normalizes the tuple into a reference-counted copy that retains the
elements itself. The arena tuple is garbage from then on, so its duplicates are released once the copy
is made, as a reference-counted tuple releases the duplicate of an element it normalizes, and the
late release the back edge would have made after copying the successor is withdrawn (the cell is
reference-counted already, so that copy never happens). Released by nobody, every pair left one string
behind: the `(label, index)` groups and `(label, next label)` entries stage 1's optimizer collects
(`GRC_NO_NORMALIZEDHEADTUPLEDUP`, stage 0; stage 1 keeps such a tuple's duplicate balanced already).
A trait method applied to a concrete operand (`Ashes.Trait.Show.show(counter)`) is its
implementation's closure applied in place, outside the call path that settles a reference-counted
result. Without a request in its ownership word the closure hands its result over owned, and the
caller, reading the call as an arena value, released it nowhere: the one-character strings stage 1's
optimizer concatenates into each scalar-environment variant's label. The last application now asks
for the result in the arena (bit 1 of the ownership word, as a post call does) whenever the result
has a complete copy-out and is not one of the contract's types, so the method copies a
reference-counted result out and releases its original (`GRC_NO_TRAITMETHODARENARESULT`, both stages).
A call whose label resolves to a function whose body is not lowered yet (a function's non-tail call
to itself, or to one later in its group) has no compiled result fact to read, so its variant result
with no fixed copy-out is asked for in the arena as an unknown callee's is. Read as an arena value
without the request, the result a callee normalized onto the reference-counted heap was released by
nobody: `scalarCaptureLayout`'s `Some([])` base case and every cell built on it, from
`match (value |> f |> g, layout(rest)(index + 1)) with` (`GRC_NO_UNSETTLEDCALLEEARENA`, both stages).
A back edge keeps a value this iteration produced while any successor could hold a part of it
without a reference of its own, and judges that by type where the successor names nothing bound
from the value. A successor of inline heads consed onto a loop parameter (`loadPosition :: removed`
over a `List(Int)`) counts as a part of that parameter: its new cells hold only scalars and its tail
is the parameter's value from before this iteration, so it holds nothing of a value this iteration
produced, whatever its type allows. Kept by type, the record `retargetKnownCallEnvironment` builds
in stage 1's currying-stage inlining, which holds a `List(Int)` by its type, stayed in its slot until
the next iteration overwrote it. A head that is not a scalar (`record.positions :: removed`, a field
of the released value) is a part the successor really holds, and the rule does not apply to it
(`GRC_NO_INLINECONSPARAMETERPART`, stage 0; stage 1 mirrors it in the fresh-slot release of a value
this iteration produced, the only place stage 0 reads these parts).
A function returning its parameter on some arms and a fresh value on the others copies the
parameter's arm into an owned reference-counted value and promises its result reference-counted. A
tuple of scalars only is otherwise placed in the arena like any scalar, so a join of such tuples was
left alone: the fresh arena arm and the retained parameter met unnormalized, and the promise, kept at
the return, retained the joined value a second time. One reference leaked per call: the `(Bool, Int)`
release guard stage 1's call lowering passes through `deepCopiedResultSevers` and
`normalizedOwnedResultSevers`. Inside such a function a scalar tuple join is now normalized like a
mixed join of any other type, its arena arms copied, so it is owned on every arm and returned as it is
(`GRC_NO_PASSTHROUGHSCALARJOIN`, both stages).
An element specialization (a generic list function lowered again at a call's concrete element types)
is lowered on demand, in the middle of the caller's body. Its bindings were always kept apart from the
caller's, but its ownership scopes, owned-value index and ownership aliases were not. A pattern
binding of the specialization resolved its owner through a caller alias of the same name: stage 1's
`parserParameterNames parameters` resolved its `tail` owner through the caller's `parameters` alias to
the reference-counted `header` tuple. So the specialization retained every tail at its back edge for an
owner whose release its own body never emitted, and each sugar parameter after the first leaked its
cell, tuple, annotation and name. The specialization now saves, clears and restores the caller's
ownership state around its body, as it does the bindings (`GRC_NO_SPECIALIZATIONOWNERSHIPSCOPE`, stage 0;
stage 1 has no element specialization).
A loop's owned call results shift into predecessor slots at every back edge, and a predecessor is
released only once no successor can still hold a part of it. An earlier iteration's value reaches
this iteration's successors only through the loop's parameters, since they are what the earlier
successors were, and through this iteration's owned call results, which hold references of their own
to everything they keep. So when no successor names a parameter part bare, the predecessor is
released. "Bare" means as itself, or inside a cons, tuple, list or constructor the successor builds.
Two things don't count. A part handed to a call whose compiled result is owned on the
reference-counted heap is held by that result. A name bound out of this iteration's owned call
results is that result's part. Example: a worklist step
`match spine(call)([]) with | (root, arguments) -> walk(root :: append(arguments)(rest))` releases
the tuple and the appended list from two iterations back, where they were overwritten unreleased
before. A successor that conses the head it matched onto an arena accumulator (`call :: nodes`) still
keeps them, since that head may be a part the earlier tuple borrowed
(`GRC_NO_OWNEDRESULTSUCCESSORPARTS`, both stages). A name bound to a join that is the owned call
result in one arm and a parameter, or a cell built over a parameter's part, in another
(`let a = match mk(i) with | Ls(js, _) -> (match st with | Ls(_, g) -> Ls(js, g) | o -> o) | o -> o`)
is both: it stays a parameter part, since the parameter may be the earlier iteration's result
(`GRC_NO_OWNEDBINDERHOLDINGPARAMETERPART`, stage 0).
A pattern owner's duplicate is an identity marker until the loop's placement is settled, and only the
owners of a root parameter placed on the reference-counted heap have their markers promoted to
retains. A root left in the arena keeps them as identities, yet a reference-counted aggregate that
stores one (a fresh match scrutinee `(irInst, 0)`), or a join whose owner releases a branch handing one
on as its result, releases that child with itself: the release freed a value the loop's input still
held, and stage 1 compiled such loops into crashing code. Stage 1 now follows each such marker of an
unplaced owner with a guarded retain (`IsReferenceCounted`, then `RcDup`), so the aggregate or join
owns its child whatever the root's placement (stage 1; stage 0 placed these roots and never hit it).
A binder that only borrows such a root (classified borrowed, so it takes no marker) can still be stored
by a reference-counted cell: stage 1 places a scrutinee tuple holding it on the reference-counted heap
where stage 0 keeps it in the arena, and the tuple released the binder with itself at the back edge.
A reference-counted cell now retains, guarded the same way, every plain binding read it stores that no
other rule retained (not a pattern owner, live owner, loop-parameter read, or fresh runtime value).

A loop that returns a placed accumulator inside an arena tuple beside a value of unresolved type
returns through the generic tuple-parts protocol, and the tuple's retain of the accumulator sits in an
owned slot (stage 0's `HandArenaAggregateRetainToOwnedSlot`). A caller that asks for an arena
result instead of the parts took the tuple through the not-requested path, which releases only the
owned values out of the result's reach, so the accumulator was released by nobody. Under that request a part that is the very value an owned slot
holds is now copied into the arena in the tuple's field and the slot is released
(`GRC_NO_ARENAREQUESTEDPARTCOPY`; stage 1 had the rule already). Stage 1 places such an accumulator
only once its element type is resolved, as stage 0's `IsGeneralRcValueType` requires.

A fresh tuple a loop builds only to match it by its shape (`match (irInst, 0) with (Shape { .. }, _)`,
no arm binding a heap-typed part) stays in the arena, and its construction's retains are withdrawn once
the loop's placements are final. Only the retains of loop-parameter reads were, yet the tuple also holds
the pattern-owner duplicate of a binder that escapes elsewhere (into an accumulator), which the root's
placement promotes to a real retain the arena tuple never releases: every round leaked each binder's
graph. Such a duplicate is now withdrawn the same way when the tuple is its only reader and no promoted
release was paired with it (`GRC_NO_SCRUTINEEOWNERDUPWITHDRAW`, stage 0). Stage 1 builds that tuple on
the reference-counted heap when its element types are known and owns the binder there.

In a loop still generic in its element type (an unread pass-through parameter keeps it so), the same
shape was matched against a type variable and counted as binding a heap value, so the tuple was never
taken for a borrowed scrutinee: a record, constructor, tuple, or cons shape that names no binder now
binds nothing even against a variable (`GRC_NO_SHAPEONLYPATTERN`, both stages). Stage 1 keeps that
generic tuple in the arena too, and settles it where it records the borrowed scrutinee: each
pattern-owner marker the arena tuple stores, the tuple its only reader, becomes a plain borrow the
root's placement never promotes; a tuple built on the reference-counted heap keeps its markers, whose
retains it owns.

An arm that names a part of such a tuple and never reads it (`(IrInstruction { location = loc }, _)` with
`loc` unused) keeps nothing of the tuple either, yet its binder counted as binding a heap value: binders
the arm's body and guard never mention now leave the tuple a borrowed scrutinee
(`GRC_NO_UNUSEDSCRUTINEEBINDER`, stage 0). Stage 1 is flat on that loop, generic or not, and is owed a
port only if it ever shows the leak.

### One-shot resumptive arms: the pre/post split

An arm that does work after `resume` returns needs no continuation capture either, because the
deep-handler reduction `handle E[perform op] with h  →  C[handle E[v] with h]` runs the arm
context `C` *around* the resumed computation. The arm splits syntactically at its single
`resume` call: `let x = resume(v) in B` (or `match resume(v) with cases`) becomes the resume
argument `v` — returned to the perform site exactly like a tail arm — plus a **post-resume
continuation** `given x -> B`, handed to the perform site through a reserved pending-post register
(one extra evidence global) and pushed onto the handle's shared LIFO posts list (a
`{closure, next}` cell chain; each frame stores a pointer to the handle's list-head slot). On
body exit, after the `return` arm, the handle folds the pending posts over the result — LIFO, so
the most recent perform's continuation applies innermost, matching the reduction order. Posts
run outside the handle under the enclosing evidence, exactly where `C` sits in the reduction.
`resume` must run exactly once per arm path; aborting paths (never resume) need unwinding and
are rejected, and multi-shot is out of scope under the no-GC rule.

Because a pending post (and everything it captures) lives in arena allocations of the dynamic
extent it was pushed in, every arena reclaim (per-call watermarks, scope exits, TCO back-edge
resets, failed-match-arm cleanups) is guarded by a **live-posts counter** (a second reserved
global): while it is non-zero the reclaim is skipped. Data a post references always predates its
push, so windows with no push during them stay safe to reclaim; the counter is decremented as
each post is folded. A post the arm has stored in the pending-post register but its perform
site has not yet counted is pending too, so the guard also reads that register: a `let` scoped
over the arm's one-shot `resume` closes its window before the arm returns, and would otherwise
reset the arena under the post it just made (`GRC_NO_PENDINGPOSTGUARD`). The call-window exits
that settle a result's placement at run time (the conditional copy-out, the conditional
normalization, the generic list deep copy, and the general-RC result) are guarded the same way: a
perform in a call's argument, or inside its callee, pushes its post into that call's window, and
the restore and reclaim are skipped while it is pending, with the result's copy into
reference-counted storage still made on both paths (`GRC_NO_CALLRESULTPOSTGUARD`). The
self-hosted compiler guards the same four exits, and the same unconditional ones stage 0 guards:
the call window's reset and plain copy-out (a deferred one included), a scope's reset and
copy-out, and the plain and compacting back-edge resets, the copy-outs routing their result
through a slot the skipped path leaves holding the original pointer. The runtime-managed back-edge
reset is guarded too, its restore and its reclaim separately, with the reference-counted
successors' stores between them running either way (`GRC_NO_RCTCORESETGUARD`): stage 1 places a
string or list accumulator that a perform feeds on that path, where stage 0 compacts it. Both
compilers count a post live from the perform site that pushes it to the fold that runs it. A post capturing a reference-counted owner of its arm's `let`
prefix is an RC closure that owns it (see the closure representation above), and the fold releases
such a post once it has run. The fold emits that release only for a handle whose arms lowered such
a post. Programs that declare no capabilities compile byte-for-byte as before — the guards are only
emitted when capabilities exist.

**Owned posts.** In a program lowered with owned posts (the second lowering described under the
result contract), every post of a handle is a reference-counted closure that owns its captures:
right after the arm builds it, while the performing function still holds the operation's
arguments, an arena post whose label copies every capture (bit 58) is copied onto the
reference-counted heap by its environment normalizer, which copies arena captures and retains
reference-counted ones; a post that captures a closure asks for that closure's function type to be
admitted to reference-counted data. The perform site pushes a reference-counted post onto a
reference-counted cell and leaves the live-posts counter alone, so the counter (and with it the
suppressed arena resets) covers arena posts only and a loop performing under a post-leaving handler
does not grow the arena per operation (`GRC_NO_POSTOWNSCAPTURES` turns owned posts off, and with them
the second lowering). No operation arm can abort, so every post reaches its handle's fold: "released"
means the fold drops each post and its cell after calling it. A post's result may still point into
the environment it owns, unless the handle's value is a copy value or the fold adopts each result as
an owned reference-counted copy; such a fold keeps its posts until all have run, deep-copies its
value into the arena (a part of a type variable's type stays shared: a post's code cannot put a
capture of a concrete type there), releases the owned value it started from, and only then drops
the posts and their cells.

The IR surface is two instructions, `LoadEffectHandler` and `StoreEffectHandler` (see
[IR Reference](ir.md)); frames, posts cells, and the fold loop use the ordinary
`AllocStack` / `Alloc` / `StoreMemOffset` / `LoadMemOffset` / `CallClosure` / label machinery.

Current limitations: the evidence globals are per-process, so installing or using handlers
across `Ashes.Task.Parallel` workers is unspecified (per-thread evidence belongs with the TLS arena
work), and a `handle` whose body suspends (`await`) is unspecified — handler frames are
stack-allocated and do not survive coroutine suspension.

### Static providers and generic dictionary passing

A `provide` (registered in `Lowering.CapabilityDictionaries`/`Lowering.Capabilities`) satisfies a
capability *statically*. At a concrete instance the operation compiles to a direct call to the
provider's implementation — no evidence global. Generic uses take two forms. A non-recursive generic
function whose body performs a parameterized operation is **monomorphized by inlining** at each
concrete call site. A function annotated with an explicit `needs {Cap(a)}` row is instead compiled by
**dictionary passing** (`RegisterAndTransformDictionaryFunctions`, a pre-lowering AST pass): each
operation of each parameterized needed capability becomes a hidden leading parameter, `Cap.op` in the
body is rewritten to reference it, and calls to dictionary functions are threaded — self and sibling
calls syntactically (so the parameter is captured by any nested closure), external calls at lowering
(`LowerDictionaryFunctionCall`), where the concrete instance is recovered from the pinned argument
types and supplied from a provider. This is the strategy that reaches recursive and higher-order
generics, which inlining cannot. Unparameterized capabilities in a `needs` row stay on the dynamic
(handler/provider) path even when the row also carries a dictionary-passed one.

---

## Linking

The compiler does **not** shell out to an external linker. Instead,
`LlvmImageLinker` directly transforms LLVM-emitted object files into
executable images.

### Linux x86-64 (ELF64)

1. LLVM emits an **ELF relocatable** (`.o`).
2. `ParseElfObject` reads section headers, symbol table, and string tables
   using `System.Buffers.Binary`.
3. Allocated data sections (`.rodata`, `.data`, `.bss`) are laid out at a
   page-aligned data VA.
4. `.text` relocations (`R_X86_64_PC32`, `R_X86_64_32`, `R_X86_64_32S`)
   are resolved against text and data section base addresses.
5. A 20-byte **trampoline** is prepended: saves the stack pointer, calls
   the entry function, then invokes `syscall exit(0)`.
6. A hand-rolled binary writer emits the final two-segment (text + data)
   ELF64 executable with the ELF header and two `PT_LOAD` program headers.

### Linux AArch64 (ELF64)

1. LLVM emits an **ELF relocatable** (`.o`) targeting `aarch64-unknown-linux-gnu`.
2. The same `ParseElfObject` parser is reused — the ELF container format
   is identical for both architectures.
3. AArch64-specific relocations are applied: `R_AARCH64_CALL26`,
   `R_AARCH64_JUMP26`, `R_AARCH64_ADR_PREL_PG_HI21`,
   `R_AARCH64_ADD_ABS_LO12_NC`, `R_AARCH64_LDST_IMM12_LO12_NC*`,
   `R_AARCH64_ABS64`, `R_AARCH64_ABS32`, and `R_AARCH64_PREL32`.
4. A 28-byte **trampoline** (7 AArch64 instructions) is prepended:
   `mov x0, sp; bl entry; mov x0, #0; mov x8, #93; svc #0; brk #0; brk #0`.
5. The ELF header uses `EM_AARCH64 (183)` as the machine type.
6. The same two-segment layout (text + data) is used.
7. Syscall numbers are translated through `ResolveSyscallNr`; two calls change shape rather than
   number. `fork` has no AArch64 syscall and maps to `clone`, which takes `flags` first, so the
   compiler emits `clone(SIGCHLD = 17, 0, 0)` unconditionally (x86-64's `fork` ignores its argument
   registers). `waitpid` maps to `wait4`, whose fourth argument is an `rusage` pointer, so it is
   always emitted through the four-argument syscall helper with an explicit NULL — the three-argument
   helper leaves that register unconstrained and the kernel would write to whatever it held.

### Windows (PE32+)

1. LLVM emits a **COFF relocatable** (`.obj`).
2. `ParseCoffObject` reads section headers, symbols, and relocations.
3. Data sections (`.rdata`, `.data`) are packed into a single PE `.rdata`
   section; `.bss` becomes a separate zero-filled PE section.
4. Import tables are constructed for **KERNEL32.DLL** (`ExitProcess`,
   `GetStdHandle`, `WriteFile`, `ReadFile`, `CreateFileW`, `CloseHandle`,
   `VirtualAlloc`, `VirtualFree`, `Sleep`, `CreatePipe`, `CreateProcessW`,
   `TerminateProcess`, `WaitForSingleObject`, etc.), **SHELL32.DLL**
   (`CommandLineToArgvW`), **WS2_32.DLL** (socket APIs), and **CRYPT32.DLL**
   (certificate store APIs).
5. COFF relocations (`IMAGE_REL_AMD64_ADDR32`, `IMAGE_REL_AMD64_REL32`)
   are resolved, preserving encoded addends.
6. A 24-byte **trampoline** + 35-byte **`__chkstk` stub** are prepended.
   The chkstk stub probes each 4 KB page for stack allocations >4096 bytes.
7. A hand-rolled binary writer assembles the final PE32+ executable with
   `.text`, `.rdata`, optional `.bss` sections, and the import directory.

Import-table slots are positional: KERNEL32 entries are declared in a fixed hint array, each slot's
IAT address is computed from its index, and the `__imp_<Name>` symbol map points at that address.
Adding an import changes all three together; skipping one leaves a symbol unresolved at link time.
A function that takes or returns text is called in its wide form (`...W`): `Str` is UTF-8, and the
`...A` form reads it in the system's code page. `EmitWindowsWidePath` converts an argument; text that
is not UTF-8 becomes the empty string, so the call fails instead of naming another file.
On the codegen side a Windows `HANDLE` is an `i64` throughout — the `ReadFile`/`WriteFile` wrappers
take it as `i64`, so a pipe or process handle is never converted to a pointer first. On a Linux host
a win-x64 executable runs under Wine with `WINEDEBUG=-all` and `WINEDLLOVERRIDES="mscoree,mshtml=d"`:
the emitted PE never loads .NET or Gecko, and without the override a fresh Wine prefix blocks on an
interactive installer dialog that looks like a hung test.

### Constants

| Constant | Value | Notes |
|----------|-------|-------|
| Image base | `0x400000` | Both ELF and PE |
| Page/section alignment | `0x1000` | 4 KB |
| Arena chunk size | 4 MB | Chunked, grow-on-demand — not a static slab |
| Input buffer | 64 KB | `ReadLine` buffer |
| Max file read | 1 MB | `FileReadText` limit |

---

## How to Add a New Target

Adding a new compile target requires:

1. **Add a target ID** in `Backends/TargetIds.cs`.
2. **Create a backend class** implementing `IBackend` in `Backends/`.
   It should delegate to `LlvmCodegen.Compile()` with the new target ID.
3. **Register it** in `BackendFactory.Create()`.
4. **Add a target triple** in `Llvm/LlvmTargetSetup.cs` (e.g.,
   `"aarch64-unknown-linux-gnu"`).
5. **Add a codegen flavor** in `LlvmCodegen.LlvmCodegenFlavor` and add
   codegen branches for any platform-specific code (syscall numbers,
   calling conventions, ABI details). Use `IsLinuxFlavor()` for shared
   Linux behavior and `ResolveSyscallNr()` for syscall number translation.
6. **Add a linker path** in `LlvmImageLinker` for the new object format
   and executable format.
7. **Initialize the LLVM target** in `LlvmTargetSetup.EnsureInitialized()`
   (e.g., `LlvmApi.InitializeAArch64*`).

### Currently supported targets

| Target ID | Triple | Object format | Executable format |
|-----------|--------|---------------|-------------------|
| `linux-x64` | `x86_64-unknown-linux-gnu` | ELF64 | ELF64 (x86-64) |
| `linux-arm64` | `aarch64-unknown-linux-gnu` | ELF64 | ELF64 (AArch64) |
| `win-x64` | `x86_64-pc-windows-msvc` | COFF | PE32+ |
| `win-arm64` | `aarch64-pc-windows-msvc` | COFF (AArch64) | PE32+ (AArch64) |

### Selfhost join ownership follows emitted backedges

A syntactic saturated self-call is not proof that a branch cannot reach its join:
inside a curried helper it can remain a `CallClosure` whose returned owner is
parked in a local cleanup slot. Stage 1 now uses the existing function-local
backedge dummy-temp provenance for both unreachable-arm and neutral-funnel arm
facts, matching stage 0's emitted ownership-neutral values. A nonempty join of
only proven backedges propagates that fact; a mixed join keeps every reaching
call result in its ownership calculation. The separate syntactic funnel checks
used for escape-shape and static-string planning retain their existing meaning.

This corrects a premature free in `parserParseSugarParameters`: a recursive
owned pair was returned unchanged and then freed by its local owned-slot cleanup.
The fix establishes the join's real reference ownership rather than retaining a
child of an already freed returned owner. The extracted metadata regression is
`selfhost/tests/join-backedge-provenance`; the original parser-only runtime case
is preserved in `selfhost/tests/parser-curried-result`.

### Indexed whole-program ownership handoff approval

Core lowering prepares a name index when installing the completed whole-program
parameter-ownership table. The index preserves the first entry, including an
empty parameter list; it deliberately differs from the inference fixpoint's
unique-name index, where duplicates are ambiguous. Qualified names remain exact
string keys. Handoff approval still requires top-level registration and the same
ordered parameter-name chain before overlaying proven borrows. The index shares
its immutable ownership lists under ordinary RC lifetimes and is scoped to the
lowering state. `selfhost/tests/handoff-ownership-index` compares the old scan and
actual approval logic, including fresh index/state lifetimes.

### Constructor arguments preserve their returning continuation

Stage0 suppresses loop tail position while evaluating a runtime constructor's
fields. A recursive call in a field must return so that the enclosing constructor
can still allocate and store its result. The surrounding tail state is restored
before constructor ownership and allocation are completed. Erased zero-cost
constructors retain their existing transparent treatment; direct tail calls and
the separate list tail-modulo-constructor path are unchanged.

This fixes `semanticRuntimeRepresentation` losing `SemPointer` wrappers: its
pointer arm previously became a plain self backedge, skipping the constructor.
The defect predates the generic-variant RC loop rule. Stage1 already preserves
single and nested pointers. Focused regressions cover direct/piped, multi-field,
and generic constructors with a genuine tail-recursive alternate branch, plus
the real selfhost type-resolution function.

### Shared immutable type-graph classification

`TypeGraphIndex` owns one immutable type environment and assigns exact node IDs
within that index lineage. Nodes retain both source and runtime-resolved
constructor groups, record shape and query-specific child edges. Complete type
fingerprints select integer-AVL buckets; full semantic-type equality resolves
collisions. A hash alone never establishes type identity.
Each node also records whether its source and resolved types are structurally equal,
computed once in that immutable environment. Alias resolution and named layout views
reuse that boolean instead of comparing the same trees on every visit. A lookup followed
by insertion or fact update shares one fingerprint within the operation; collision checks
still compare complete types, and the cached resolution fact stays within its index lineage.

`TypeGraphQueries` reuses those nodes for resource, unresolved-type and drop
queries. Only completed context-free root facts are published. Regular negative
searches may publish their fully visited named closure; nonregular fallback
publishes only its queried root. Blocked-path visits remain query-local.

Traversal work records a parent's node ID, edge policy and child position. The
index caches the resolved child node at that coordinate only when the work item
is visited and the canonical node was already interned before that visit. A new
node gets no extra edge-map entry until sharing or a revisit demonstrates reuse.
Repeated edges therefore avoid structural hashing and equality;
initial interning still checks complete types. Resource and unresolved edges
have separate maps, and each map belongs to its immutable environment lineage.
Enqueuing never discovers a child, preserving short-circuit order and lazy
nonregular recursion. These entries cache adjacency, not path-dependent answers.
They retain immutable nodes that contain type roots but no index references, so
recursive type edges do not create RC reference cycles.

Every indexed heap-layout view returns its updated index alongside its answer.
Layout gates retain their original nominal cycle paths and short-circuit order;
path-dependent answers are not cached as root facts. Legacy public classifiers
are fresh-index compatibility wrappers around the same implementation, rather
than a second traversal engine. Stateful lowering and synthesis consumers must
retain the returned index and replace it when their type environment changes.

Dropper synthesis also retains completed dropper and admissibility views in a
`DropperQueryContext`. Its integer-keyed table uses exact node IDs from the paired
graph lineage, including all generic arguments, and has at most one entry per
queried type. Opening another synthesized body preserves this context; preparing
a new type environment starts an empty graph and table. Inline synthesis returns
the context even when it emits no release. Body-local full layout facts retain
priority over shared projections. Only context-free facts are shared: recursive
admissibility still evaluates its nominal cycle path, and lowering-dependent copy
plans are not stored in this table.

The dropper's admissibility decision uses a query-local worklist. Every newly
visited exact type leaves all of its children pending, so another branch can
skip that type without skipping a possible rejecting descendant. The original
nominal cycle key is preserved: if one key identifies different exact types,
the query falls back to the original path-only traversal with its discovered
view context retained. Caller-supplied blocked paths still precede constructor
and resource checks, and body-local full facts remain authoritative. No final
path-dependent Boolean is persisted in the shared context. The query-local
visited set keeps bare named types separate from types with rendered keys,
preserving the cycle relation's distinction between those classes. Each pending
named visit computes its key once; previous rendered keys are retained alongside
their exact types instead of being reformatted at each comparison. Membership
remains a linear search. Bare names use their existing cheap name comparison.
The first entry of a caller-supplied path wins when that path contains multiple
exact types with one nominal key. Initial paths are built in linear order without
deduplicating aliases; a match still compares the exact types before deciding
whether alias fallback is needed.

Core lowering has a separate `CoreHeapQueryContext` for its coverage environment,
whose symbol IDs differ from the prepared dropper environment. Copy-plan,
admissibility, shallow-copy, child-layout and child-type views are populated on
demand and keyed by exact nodes of that context's graph. Settled monomorphic
layout facts still take precedence. The final copy plan, general-RC decision and
cycle-path answer are not stored there: their indexed evaluators return the
updated state, preserving the original guards and short-circuit order. Legacy
answer-only entry points delegate to these same evaluators.

Call argument hand-off, call-result window classification and call admissibility
preparation retain the returned context. Returning from a nested function also
retains both coverage and dropper query contexts, while preserving the outer
dropper contract-record decisions. A coverage-environment version advances on
type declaration; equal versions prove no replacement only along the descendant
frame lineage passed to restoration, not between independently initialized
states. Replacing the coverage environment resets its query context. Startup
constructs one coverage environment shared by the context and settled facts.

Some pure lowering boundaries still discard cold query updates. Raw tuple-element
and recursive-copy gates, full-layout/owned-child views, and closure-capture's
intentional settled-cache bypass remain separate paths; this migration does not
claim to make every classification persistent.
