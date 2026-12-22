# Local containerized CI/CD for Ashes — see docs/md/guide/local-ci.md.
#
# Quick start:
#   just images          # build base and Wine runners (once)
#   just images-arm64    # optional full ARM64 host image
#   just provision       # fetch LLVM native libs into runtimes/ (once / on bump)
#   just ci-quick        # fast build + test
#   just fuzz            # deterministic bounded compiler fuzz suite
#   just fuzz-memory     # native generated memory-growth campaign
#   just fuzz-long -- --profile perceus --cases 100000 --seed 12345 --campaign-timeout 3600
#   just ci              # full PR-equivalent pipeline
#   just release 1.2.3   # build release artifacts into artifacts/release/ (local)
#   just release-github  # build + tag + publish a GitHub Release
#   just install-hooks   # wire commit-msg (ban trailers) + pre-commit (ci-quick) + pre-push (ci)

engine     := env_var_or_default("CI_ENGINE", "podman")
node_major := env_var_or_default("NODE_MAJOR", "26")

# List available recipes.
default:
    @just --list

# Bootstrap a fresh machine: install deps, build images, provision runtimes.
# Pass flags through, e.g. `just init --all`. See scripts/init-local-ci.sh.
init *args:
    scripts/init-local-ci.sh {{args}}

# --- Container images ------------------------------------------------------

# Build the base and Wine images. ARM64 output is cross-compiled in base.
# Use images-arm64 only for optional ARM64-host compiler verification.
images:
    {{engine}} build -t ashes-ci-base:latest --build-arg NODE_MAJOR={{node_major}} -f ci/images/Containerfile.base ci/images
    {{engine}} build -t ashes-ci-win:latest --build-arg BASE_IMAGE=ashes-ci-base:latest -f ci/images/Containerfile.win ci/images

# Optional full ARM64 host image for ARM64 compiler verification.
images-arm64:
    {{engine}} build -t ashes-ci-arm64:latest --platform=linux/arm64 -f ci/images/Containerfile.arm64 ci/images

# Populate runtimes/ with LLVM native libs (run after `just images`; re-run on LLVM bump).
# Keeps the downloaded archives (each checked against its sha256) in
# .ci-cache/llvm so re-running provision reuses them instead of re-downloading;
# .ci-cache/apt caches the packages of any tool the script has to install.
provision:
    mkdir -p {{justfile_directory()}}/.ci-cache/apt/archives/partial {{justfile_directory()}}/.ci-cache/llvm
    {{engine}} run --rm --user root \
        -v {{justfile_directory()}}:/work:Z -w /work \
        -v {{justfile_directory()}}/.ci-cache/apt:/var/cache/apt:Z \
        -e ASHES_LLVM_CACHE_DIR=/work/.ci-cache/llvm \
        ashes-ci-base:latest \
        bash -lc "scripts/download-llvm-native.sh --all"

# --- CI jobs ---------------------------------------------------------------

build:
    ci/jobs.sh build

fmt-check:
    ci/jobs.sh fmt_check

test:
    ci/jobs.sh test

# Deterministic bounded fuzz suite.
fuzz:
    ci/jobs.sh fuzz

# Native generated workloads measured at increasing scales for RSS growth.
fuzz-memory *args:
    ci/jobs.sh fuzz_memory {{args}}

# Extended configurable fuzz campaign; arguments are forwarded to Ashes.Fuzzing.
fuzz-long *args:
    ci/jobs.sh fuzz_long {{args}}

# Replay one reported failure exactly.
fuzz-replay seed case profile="all":
    ci/jobs.sh fuzz_replay {{seed}} {{case}} {{profile}}

# Run checked-in minimized fuzz regressions.
fuzz-corpus:
    ci/jobs.sh fuzz_corpus

coverage:
    ci/jobs.sh coverage

# Dependency freshness + vulnerabilities (local Dependabot stand-in). Gates on
# vulnerable NuGet packages and pnpm advisories of any severity; reports outdated packages.
deps-check:
    ci/jobs.sh deps_check

# Static analysis / SAST via Semgrep (local CodeQL stand-in). C#, TS, secrets.
sast:
    ci/jobs.sh sast

ext:
    ci/jobs.sh ext

# Build the documentation site (docs/builder -> docs/site); fails on dead links.
docs:
    ci/jobs.sh docs

publish-cli:
    ci/jobs.sh publish_cli

matrix:
    ci/jobs.sh matrix

# Run the matrix for a single arch only (linux-x64 | linux-arm64 | win-x64);
# publishes just that RID first. Inner loop for iterating on one target.
matrix-one arch:
    ci/jobs.sh matrix_one {{arch}}

# Fast inner loop (build + tests + fixed-seed fuzz smoke); used by the pre-commit hook.
ci-quick:
    ci/jobs.sh ci_quick

# Full PR-equivalent pipeline; used by the pre-push hook.
ci:
    ci/jobs.sh ci

# --- Release / CD ----------------------------------------------------------

# Build all release artifacts for version VERSION into artifacts/release/ (local).
release version:
    ci/jobs.sh release_build {{version}}

# Interactive GitHub release: cut release/X.Y.Z from origin/main, build the
# artifacts, tag vX.Y.Z, and publish a GitHub Release. Pass a version to
# pre-fill, e.g. `just release-github 1.2.3`. Requires gh (authenticated).
release-github *args:
    ci/jobs.sh release_github {{args}}

# --- Git hooks -------------------------------------------------------------

# Route git hooks to ci/hooks (commit-msg -> ban trailers, pre-commit -> ci-quick, pre-push -> ci).
install-hooks:
    git config core.hooksPath ci/hooks
    @echo "Hooks installed. Bypass with SKIP_CI=1 or 'git push --no-verify'."

# Revert to the default .git/hooks.
uninstall-hooks:
    git config --unset core.hooksPath
