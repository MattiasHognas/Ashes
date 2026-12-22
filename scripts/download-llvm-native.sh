#!/usr/bin/env bash
# download-llvm-native.sh
# Provisions the LLVM native library the compiler loads, for each host RID, into runtimes/<rid>/.
#
# The LLVM version is <LlvmVersion> in Directory.Build.props, and nowhere else. This script holds
# the sources of that one version: every archive it fetches is named by an exact URL and a sha256,
# checked after the download, so a moved or rebuilt archive fails here instead of silently changing
# the code the compiler generates. Nothing is resolved through a moving package index, and nothing
# comes from the host's package manager, so every machine provisions the same bytes.
#
# Where each target's library comes from:
#   linux-x64, linux-arm64   libllvm23 from Debian, through snapshot.debian.org (an immutable
#                            archive addressed by timestamp). apt.llvm.org is not used: it keeps
#                            only the newest build of a major, so an exact version cannot be asked
#                            of it, and the upstream Linux release archive ships no libLLVM.so.
#   win-x64, win-arm64       LLVM-C.dll from the upstream release archive on GitHub.
#
# libLLVM.so needs shared libraries beyond the baseline every Linux host has (libc, libm,
# libstdc++, libgcc_s, the loader). They are vendored beside it, each with an $ORIGIN RUNPATH, so
# the compiler never loads a system copy of any of them: libxml2 from the same Debian snapshot
# (libLLVM is linked against its libxml2.so.16), the rest from Ubuntu 24.04's release pocket, which
# is frozen and asks for no newer glibc than libLLVM itself does.
#
# Each provisioned directory gets an llvm.version marker, which the build compares with
# <LlvmVersion>.
#
# Usage:
#   ./scripts/download-llvm-native.sh                # the host's Linux RID
#   ./scripts/download-llvm-native.sh --linux-x64    # one target; flags can be combined
#   ./scripts/download-llvm-native.sh --linux-arm64
#   ./scripts/download-llvm-native.sh --win-x64
#   ./scripts/download-llvm-native.sh --win-arm64
#   ./scripts/download-llvm-native.sh --all          # all four
#
# Environment:
#   ASHES_LLVM_CACHE_DIR   keep the downloaded archives in this directory and reuse them (each is
#                          still checked against its sha256 before use)
#
# Prerequisites: wget, sha256sum, ar, readelf and strings (binutils), tar, xz, zstd, patchelf. A
# missing one is installed through apt or pacman when root or sudo is available.
# Under WSL the files land in the repository's runtimes/ directory as regular files, so a build on
# the Windows side sees them.

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
LIB_DIR="$REPO_ROOT/runtimes"

LLVM_VERSION="$(sed -n 's:.*<LlvmVersion>\(.*\)</LlvmVersion>.*:\1:p' "$REPO_ROOT/Directory.Build.props" | head -n 1)"

# The version the table below provisions. Changing <LlvmVersion> means replacing every LLVM row
# (URL and sha256) and this line with it.
LLVM_SOURCES_VERSION="23.1.7"

# One archive per line: <rid> <sha256> <url> <file>[,<file>...]
# A file is the name to take out of the archive, optionally followed by =<name to install it as>.
llvm_sources() {
    cat <<'SOURCES'
linux-x64 3d061c7c9f54b8a2cc8ea5db737b527777c9d35248dade0d7d2f3985201a78f7 https://snapshot.debian.org/archive/debian/20261203T023642Z/pool/main/l/llvm-toolchain-23/libllvm23_23.1.7-1_amd64.deb libLLVM.so.23.1=libLLVM.so
linux-x64 f2b4d9acff743ff71f5409ae301452ebbb37d0d8709cf46fc9ec755d7df803ff https://snapshot.debian.org/archive/debian/20261203T023642Z/pool/main/libx/libxml2/libxml2-16_2.15.4+dfsg-1+b1_amd64.deb libxml2.so.16
linux-x64 637e6a7744de08cd331a41f4efd0d24e6ea9064843dea9d1c6ca87bdb5f038a2 https://archive.ubuntu.com/ubuntu/pool/main/libf/libffi/libffi8_3.4.6-1build1_amd64.deb libffi.so.8
linux-x64 3afbc8ddf835049dd4d88275b9d13680e4c4cdd59e191cbd63424152cc08e00e https://archive.ubuntu.com/ubuntu/pool/main/libe/libedit/libedit2_3.1-20230828-1build1_amd64.deb libedit.so.2
linux-x64 67ceb432593fe62afbaf3bd85c73d46c66fa19433a6b58326a3248162f139b19 https://archive.ubuntu.com/ubuntu/pool/universe/z/z3/libz3-4_4.8.12-3.1build1_amd64.deb libz3.so.4
linux-x64 0b93d16d7498f092fa3070fbbad28cdbc6b3d640f1a7681b96fc37f20d1219f1 https://archive.ubuntu.com/ubuntu/pool/main/z/zlib/zlib1g_1.3.dfsg-3.1ubuntu2_amd64.deb libz.so.1
linux-x64 4dcc3ba9606a5837a55248d08162a5b426dd621f75c0eb24d86409e0d0e71d52 https://archive.ubuntu.com/ubuntu/pool/main/libz/libzstd/libzstd1_1.5.5+dfsg2-2build1_amd64.deb libzstd.so.1
linux-x64 53e1e1753729d04cf65b05e6e58abe06e2bb76cc07eff0e1b2a638a638ca209b https://archive.ubuntu.com/ubuntu/pool/main/n/ncurses/libtinfo6_6.4+20240113-1ubuntu2_amd64.deb libtinfo.so.6
linux-x64 8e97b7d541416512a81e7845c5f21910344c9c5c610893cf265d3298e0caad6b https://archive.ubuntu.com/ubuntu/pool/main/libb/libbsd/libbsd0_0.12.1-1build1_amd64.deb libbsd.so.0
linux-x64 77f8cdbf03a43656bbf6604e18bd16834fc8bf2c949d4fbdf24ac297869b667a https://archive.ubuntu.com/ubuntu/pool/main/libm/libmd/libmd0_1.1.0-2build1_amd64.deb libmd.so.0
linux-arm64 9dd8b7e0bb015c9de82cd81b6803e6537ec004d7ea9fd4186878a05783702614 https://snapshot.debian.org/archive/debian/20261203T023642Z/pool/main/l/llvm-toolchain-23/libllvm23_23.1.7-1_arm64.deb libLLVM.so.23.1=libLLVM.so
linux-arm64 06acef645b03587c3c848c4c5859d9c29f1e2bbfe76b5e64f12838398c523f22 https://snapshot.debian.org/archive/debian/20261203T023642Z/pool/main/libx/libxml2/libxml2-16_2.15.4+dfsg-1+b1_arm64.deb libxml2.so.16
linux-arm64 a4d4607144bc599328a913d7312761fd8f4a650d67c7d5058f1f3667d771d37c https://ports.ubuntu.com/ubuntu-ports/pool/main/libf/libffi/libffi8_3.4.6-1build1_arm64.deb libffi.so.8
linux-arm64 cf642fec16d86517e0e715520c3a7cdaee650e7ae8a4993f82d0e1e7a5883efb https://ports.ubuntu.com/ubuntu-ports/pool/main/libe/libedit/libedit2_3.1-20230828-1build1_arm64.deb libedit.so.2
linux-arm64 7297a82d2c3eee4909108ddfb4d11a04cae10868ad03ee469efed0e9f8250959 https://ports.ubuntu.com/ubuntu-ports/pool/universe/z/z3/libz3-4_4.8.12-3.1build1_arm64.deb libz3.so.4
linux-arm64 66aaebb68401a88b4f70a5f48e1a516b611fdcaae15208d8aee677c556d2cf01 https://ports.ubuntu.com/ubuntu-ports/pool/main/z/zlib/zlib1g_1.3.dfsg-3.1ubuntu2_arm64.deb libz.so.1
linux-arm64 98568129024af1a71702d5a13f2e01c53afd5e2c3f71b2ee97fdd9a19cd97eda https://ports.ubuntu.com/ubuntu-ports/pool/main/libz/libzstd/libzstd1_1.5.5+dfsg2-2build1_arm64.deb libzstd.so.1
linux-arm64 e8d06277be81d0f6e7d49ce796a477a9fc88e755bf3048e0afe44fc14a310b72 https://ports.ubuntu.com/ubuntu-ports/pool/main/n/ncurses/libtinfo6_6.4+20240113-1ubuntu2_arm64.deb libtinfo.so.6
linux-arm64 6200ae28cdd976f9bf98571e4f7d49f9c632cfbc7eba241a3fed0f21ec8fe3ca https://ports.ubuntu.com/ubuntu-ports/pool/main/libb/libbsd/libbsd0_0.12.1-1build1_arm64.deb libbsd.so.0
linux-arm64 9d957330c83693dfd870a56794317395b9519b385a69933828ff8e8e14829aa0 https://ports.ubuntu.com/ubuntu-ports/pool/main/libm/libmd/libmd0_1.1.0-2build1_arm64.deb libmd.so.0
win-x64 525654af41500b4ead89a02f1657d23fc1351ffb3950a936155fd19bf77c5322 https://github.com/llvm/llvm-project/releases/download/llvmorg-23.1.7/clang+llvm-23.1.7-x86_64-pc-windows-msvc.tar.zst LLVM-C.dll=libLLVM.dll
win-arm64 2e4f02678e1c895e9fcc86b2da544fb35b3622d8b2dc46a591b54980ed462d7b https://github.com/llvm/llvm-project/releases/download/llvmorg-23.1.7/clang+llvm-23.1.7-aarch64-pc-windows-msvc.tar.zst LLVM-C.dll=libLLVM.dll
SOURCES
}

# The shared libraries every Linux host is taken to have; anything else a vendored library needs
# must itself be vendored.
LINUX_BASELINE_LIBRARIES="libc.so.6 libm.so.6 libstdc++.so.6 libgcc_s.so.1 libdl.so.2 libpthread.so.0 librt.so.1 ld-linux-x86-64.so.2 ld-linux-aarch64.so.1"

fail() {
    echo "ERROR: $*" >&2
    exit 1
}

usage() {
    sed -n '/^# Usage:/,/^# Prerequisites:/p' "$0" | sed 's/^# \{0,1\}//' >&2
    exit 2
}

# Makes the command $1 available: installs the package $2 (apt name) or $3 (pacman name) when it is
# missing and a package manager and root are at hand, and fails otherwise. This covers only the
# tools this script runs; nothing the compiler loads is ever taken from a package manager.
require_command() {
    local command_name="$1" apt_package="$2" pacman_package="${3:-$2}"
    command -v "$command_name" >/dev/null 2>&1 && return

    local -a as_root=()
    if [ "$(id -u)" -ne 0 ]; then
        command -v sudo >/dev/null 2>&1 || fail "Required command '$command_name' is missing. Install it and retry."
        as_root=(sudo)
    fi

    echo "Installing missing prerequisite: $command_name"
    if command -v apt-get >/dev/null 2>&1; then
        "${as_root[@]}" apt-get install -y -qq "$apt_package"
    elif command -v pacman >/dev/null 2>&1; then
        "${as_root[@]}" pacman -S --noconfirm --needed "$pacman_package"
    else
        fail "Required command '$command_name' is missing. Install it and retry."
    fi
}

# Fetches $2 into the file $3 and checks it against the sha256 $1. With ASHES_LLVM_CACHE_DIR set, an
# archive already there under its checksum is reused, and a fresh download is kept there.
fetch_verified() {
    local sha256="$1" url="$2" destination="$3"
    local cached=""

    if [ -n "${ASHES_LLVM_CACHE_DIR:-}" ]; then
        mkdir -p "$ASHES_LLVM_CACHE_DIR"
        cached="$ASHES_LLVM_CACHE_DIR/$sha256"
        if [ -f "$cached" ] && [ "$(sha256sum "$cached" | cut -d' ' -f1)" = "$sha256" ]; then
            echo "  Cached      $url"
            cp -f "$cached" "$destination"
            return
        fi
    fi

    echo "  Downloading $url"
    wget -q -O "$destination" "$url" || fail "Could not download $url"

    local actual
    actual="$(sha256sum "$destination" | cut -d' ' -f1)"
    if [ "$actual" != "$sha256" ]; then
        fail "Checksum mismatch for $url
  expected sha256 $sha256
  actual   sha256 $actual
The archive at that address is not the one this script was written against. Nothing was installed from it."
    fi

    if [ -n "$cached" ]; then
        cp -f "$destination" "$cached.partial" && mv -f "$cached.partial" "$cached"
    fi
}

# Unpacks the payload of the .deb $1 into the directory $2, with `ar` and `tar` only: dpkg-deb is
# not there on a host outside the Debian family.
extract_deb_payload() {
    local deb_file="$1" extract_dir="$2"

    local data_member
    data_member="$(ar t "$deb_file" | grep -E '^data\.tar\.(xz|gz|zst)$' | head -1 || true)"
    [ -n "$data_member" ] || fail "No data.tar.* member in $deb_file"

    mkdir -p "$extract_dir"
    case "$data_member" in
        *.tar.xz) ar p "$deb_file" "$data_member" | tar -xJf - -C "$extract_dir" ;;
        *.tar.gz) ar p "$deb_file" "$data_member" | tar -xzf - -C "$extract_dir" ;;
        *.tar.zst) ar p "$deb_file" "$data_member" | zstd -dc | tar -xf - -C "$extract_dir" ;;
    esac
}

# Puts the file $1 at $2 by rename, so a destination that is a link to a file elsewhere is replaced
# and the file it points at is left alone.
install_file() {
    local source="$1" destination="$2"
    cp -fL "$source" "$destination.partial"
    chmod u+w "$destination.partial"
    mv -f "$destination.partial" "$destination"
}

# Fails unless the library file $1 says it is LLVM_VERSION.
check_llvm_version() {
    local library="$1"
    local reported
    reported="$(strings -a "$library" | grep -m1 -oE 'LLVM version [0-9]+\.[0-9]+\.[0-9]+' || true)"
    if [ "$reported" != "LLVM version $LLVM_VERSION" ]; then
        fail "$library reports '${reported:-no LLVM version}', expected 'LLVM version $LLVM_VERSION'."
    fi
}

# Fails when a vendored library of $1 needs a shared library that is neither vendored beside it nor
# part of the Linux baseline: the loader would take that one from the host system.
check_linux_closure() {
    local out_dir="$1"
    local library needed
    for library in "$out_dir"/lib*.so*; do
        for needed in $(readelf -d "$library" | sed -n 's/.*(NEEDED).*\[\(.*\)\]/\1/p'); do
            if [ -e "$out_dir/$needed" ]; then
                continue
            fi
            case " $LINUX_BASELINE_LIBRARIES " in
                *" $needed "*) ;;
                *) fail "$(basename "$library") needs $needed, which is not vendored in $out_dir. Add its package to the sources table." ;;
            esac
        done
    done
}

provision() {
    local rid="$1"
    local out_dir="$LIB_DIR/$rid"

    echo ""
    echo "=== LLVM $LLVM_VERSION for $rid ==="

    local work_dir
    work_dir="$(mktemp -d)"
    # shellcheck disable=SC2064
    trap "rm -rf '$work_dir'" EXIT

    mkdir -p "$out_dir"
    # A library an earlier version needed and this one does not would otherwise stay and ship.
    rm -f "$out_dir"/lib*.so* "$out_dir/libLLVM.dll" "$out_dir/llvm.version"

    local source_rid sha256 url files index=0
    while read -r source_rid sha256 url files; do
        [ "$source_rid" = "$rid" ] || continue
        index=$((index + 1))

        local archive="$work_dir/archive-$index"
        local extract_dir="$work_dir/extract-$index"
        fetch_verified "$sha256" "$url" "$archive"

        mkdir -p "$extract_dir"
        case "$url" in
            *.deb) extract_deb_payload "$archive" "$extract_dir" ;;
            *.tar.zst) zstd -dc --long=31 "$archive" | tar -xf - -C "$extract_dir" --wildcards '*/bin/LLVM-C.dll' ;;
            *) fail "Do not know how to unpack $url" ;;
        esac

        local entry wanted installed found
        local -a entries
        IFS=',' read -r -a entries <<< "$files"
        for entry in "${entries[@]}"; do
            wanted="${entry%%=*}"
            installed="${entry#*=}"
            found="$(find -L "$extract_dir" -type f -name "$wanted" 2>/dev/null | head -1 || true)"
            [ -n "$found" ] || fail "$wanted not found in $url"
            install_file "$found" "$out_dir/$installed"
            echo "  -> $out_dir/$installed"
        done

        rm -rf "$archive" "$extract_dir"
    done < <(llvm_sources)

    [ "$index" -gt 0 ] || fail "No sources listed for $rid."

    case "$rid" in
        linux-*)
            # Each file carries its own $ORIGIN RUNPATH: the loader resolves a library's dependencies
            # (libedit.so.2 -> libtinfo.so.6, say) with that library's own search path, never with
            # the path of whatever loaded it.
            local library
            for library in "$out_dir"/lib*.so*; do
                patchelf --set-rpath '$ORIGIN' "$library"
            done
            check_linux_closure "$out_dir"
            check_llvm_version "$out_dir/libLLVM.so"
            ;;
        win-*)
            check_llvm_version "$out_dir/libLLVM.dll"
            ;;
    esac

    printf '%s\n' "$LLVM_VERSION" > "$out_dir/llvm.version"
    echo "  -> $out_dir/llvm.version ($LLVM_VERSION)"

    rm -rf "$work_dir"
    trap - EXIT
}

host_linux_rid() {
    case "$(uname -m)" in
        x86_64|amd64) echo "linux-x64" ;;
        aarch64|arm64) echo "linux-arm64" ;;
        *) fail "Unsupported host architecture: $(uname -m)" ;;
    esac
}

TARGETS=()
for argument in "$@"; do
    case "$argument" in
        --all|-a) TARGETS=(linux-x64 linux-arm64 win-x64 win-arm64) ;;
        --linux-x64|--linux-arm64|--win-x64|--win-arm64) TARGETS+=("${argument#--}") ;;
        --help|-h) usage ;;
        *)
            echo "ERROR: Unknown argument '$argument'. The LLVM version is <LlvmVersion> in Directory.Build.props and cannot be given here." >&2
            usage
            ;;
    esac
done
if [ "${#TARGETS[@]}" -eq 0 ]; then
    TARGETS=("$(host_linux_rid)")
fi

[ -n "$LLVM_VERSION" ] || fail "Could not read <LlvmVersion> from $REPO_ROOT/Directory.Build.props."
if [ "$LLVM_VERSION" != "$LLVM_SOURCES_VERSION" ]; then
    fail "Directory.Build.props asks for LLVM $LLVM_VERSION, but this script's sources table is for LLVM $LLVM_SOURCES_VERSION. Replace the table's LLVM rows (URL and sha256) and LLVM_SOURCES_VERSION."
fi

require_command wget wget
require_command sha256sum coreutils
require_command ar binutils
require_command readelf binutils
require_command strings binutils
require_command tar tar
require_command xz xz-utils xz
require_command zstd zstd
require_command patchelf patchelf

for rid in "${TARGETS[@]}"; do
    provision "$rid"
done

echo ""
echo "=== Done (LLVM $LLVM_VERSION: ${TARGETS[*]}) ==="
