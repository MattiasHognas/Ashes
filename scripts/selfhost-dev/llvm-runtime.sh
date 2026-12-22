# Sourced, never run. The one place that decides which LLVM a self-hosted binary runs against.
#
# An Ashes-built executable that calls LLVM (the self-hosted compiler at any stage, and the suites that link its
# backend) has NEEDED libLLVM.so and RUNPATH $ORIGIN: the loader looks beside the executable first, and when
# nothing is there it goes on to the system's library directories without a word. A stage built or run against
# the system's LLVM generates different code from one run against the repository's, so every script that runs
# such a binary calls `stage_repo_llvm` on it first.
#
#   stage_repo_llvm <binary>     puts runtimes/<host rid>/libLLVM.so beside the binary as a file of that directory
#                                (a hard link, or a copy across filesystems), links the libraries it needs there,
#                                writes the llvm.version marker beside them, then checks the binary as
#                                require_repo_llvm does. Does nothing for a binary that does not need libLLVM.so.
#   require_repo_llvm <binary>   fails, naming the library the loader would take instead, unless libLLVM.so
#                                resolves to the repository's copy and that copy is the pinned version.
#
# ASHES_LLVM_RUNTIME_DIR overrides the runtime directory (default: runtimes/<host rid> of this checkout).

ASHES_LLVM_REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"

repo_llvm_runtime_dir() {
    if [ -n "${ASHES_LLVM_RUNTIME_DIR:-}" ]; then
        printf '%s\n' "$ASHES_LLVM_RUNTIME_DIR"
        return
    fi
    case "$(uname -m)" in
        x86_64|amd64) printf '%s\n' "$ASHES_LLVM_REPO_ROOT/runtimes/linux-x64" ;;
        aarch64|arm64) printf '%s\n' "$ASHES_LLVM_REPO_ROOT/runtimes/linux-arm64" ;;
        *) echo "llvm-runtime: unsupported host architecture $(uname -m)" >&2; return 1 ;;
    esac
}

needs_libllvm() {
    readelf -d "$1" 2>/dev/null | grep -q '(NEEDED).*\[libLLVM\.so\]'
}

# Fails unless the runtime directory $1 holds the LLVM version Directory.Build.props pins.
require_pinned_llvm_runtime() {
    local runtime=$1 pinned provisioned
    if [ ! -f "$runtime/libLLVM.so" ]; then
        echo "llvm-runtime: $runtime/libLLVM.so is missing. Run: bash scripts/download-llvm-native.sh" >&2
        return 1
    fi
    pinned=$(sed -n 's:.*<LlvmVersion>\(.*\)</LlvmVersion>.*:\1:p' "$ASHES_LLVM_REPO_ROOT/Directory.Build.props" | head -n 1)
    provisioned=$(cat "$runtime/llvm.version" 2>/dev/null)
    if [ -z "$pinned" ] || [ "$provisioned" != "$pinned" ]; then
        echo "llvm-runtime: $runtime holds LLVM '${provisioned:-unknown, no llvm.version marker}', the repository pins '${pinned:-nothing}'. Run: bash scripts/download-llvm-native.sh" >&2
        return 1
    fi
}

require_repo_llvm() {
    local binary=$1 runtime resolved
    if [ ! -f "$binary" ]; then
        echo "llvm-runtime: no such binary: $binary" >&2
        return 1
    fi
    needs_libllvm "$binary" || return 0
    runtime=$(repo_llvm_runtime_dir) || return 1
    require_pinned_llvm_runtime "$runtime" || return 1

    resolved=$(ldd "$binary" 2>/dev/null | awk '$1 == "libLLVM.so" { print $3; exit }')
    if [ -z "$resolved" ] || [ "$resolved" = "not" ]; then
        echo "llvm-runtime: $binary needs libLLVM.so and the loader finds none. Stage the repository's copy beside it (stage_repo_llvm in scripts/selfhost-dev/llvm-runtime.sh)." >&2
        return 1
    fi
    if ! [ "$resolved" -ef "$runtime/libLLVM.so" ] && ! cmp -s "$resolved" "$runtime/libLLVM.so"; then
        echo "llvm-runtime: $binary would run against $resolved ($(strings -a "$resolved" | grep -m1 -oE 'LLVM version [0-9.]+')), not the repository's $runtime/libLLVM.so (LLVM version $(cat "$runtime/llvm.version"))." >&2
        echo "llvm-runtime: stage the repository's copy beside it (stage_repo_llvm in scripts/selfhost-dev/llvm-runtime.sh), and check LD_LIBRARY_PATH='${LD_LIBRARY_PATH:-}'." >&2
        return 1
    fi
}

# Puts the runtime file $1 at $2 as a file of that directory: a hard link, or a copy when the two are on
# different filesystems. A self-hosted compiler checks at start-up that the LLVM mapped into it is the file
# beside its executable, and the kernel names a mapped file by its real path, so a symbolic link does not pass.
place_runtime_file() {
    local source=$1 target=$2
    if [ ! -L "$target" ] && [ "$target" -ef "$source" ]; then return 0; fi
    if [ ! -L "$target" ] && [ -f "$target" ] && cmp -s "$source" "$target"; then return 0; fi
    rm -f "$target" || return 1
    ln "$source" "$target" 2>/dev/null || cp -f "$source" "$target"
}

stage_repo_llvm() {
    local binary=$1 runtime directory library target
    if [ ! -f "$binary" ]; then
        echo "llvm-runtime: no such binary: $binary" >&2
        return 1
    fi
    needs_libllvm "$binary" || return 0
    runtime=$(repo_llvm_runtime_dir) || return 1
    require_pinned_llvm_runtime "$runtime" || return 1

    # $ORIGIN is the directory of the file the loader was started on, links resolved.
    directory=$(dirname "$(readlink -f "$binary")")
    for library in "$runtime"/lib*.so*; do
        target="$directory/$(basename "$library")"
        if [ "$(basename "$library")" = libLLVM.so ]; then
            place_runtime_file "$library" "$target" || return 1
        elif [ "$(readlink -f "$target")" != "$(readlink -f "$library")" ]; then
            ln -sfn "$library" "$target" || return 1
        fi
    done
    # The marker the binary compares with the version LLVM reports. Written, never linked: a link would follow
    # the runtime directory to a later version while the library beside the binary stayed the old one.
    if ! cmp -s "$runtime/llvm.version" "$directory/llvm.version" || [ -L "$directory/llvm.version" ]; then
        rm -f "$directory/llvm.version" && cp -f "$runtime/llvm.version" "$directory/llvm.version" || return 1
    fi
    require_repo_llvm "$binary"
}
