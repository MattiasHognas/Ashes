// The start-up check that the self-hosted compiler runs against its own LLVM and no other.
//
// Boundary:
// - A compiler built from these packages has NEEDED `libLLVM.so` and RUNPATH `$ORIGIN`. With no
//   library beside the executable the dynamic loader goes on to the system's directories without a
//   word, and a compiler run against another LLVM build generates different code. `checkLlvmRuntime`
//   is called before any compilation and refuses unless the library mapped into the process is
//   `libLLVM.so` in the executable's own directory, at the version the `llvm.version` marker beside
//   it names.
// - What the process loaded is read from `/proc/self/maps`, line by line (a `/proc` file reports no
//   size, so it cannot be read whole): the first mapped file whose name begins
//   with `libLLVM` (the system's copy maps as `libLLVM.so.<major>.<minor>`). The kernel names a
//   mapped file by its real path, so a symbolic link beside the executable does not pass: the
//   library is staged as a file of that directory (a hard link or a copy), which is what
//   `stage_repo_llvm` in `scripts/selfhost-dev/llvm-runtime.sh` does.
// - The version is the one LLVM itself reports (`LLVMGetVersion`), compared with the marker. A
//   missing or unreadable marker is an error: the version the compiler was staged with is unknown.
// - `LLVMGetVersion` writes three `unsigned` values through pointers. An `out` parameter cannot
//   carry a scalar, so each value is written into a four-byte libc allocation, copied out
//   with `Ashes.Ffi.copyBytes`, and the allocation freed.
// - Linux only, as the self-hosted compiler itself is: it has no Windows host path.

import Ashes.Byte
import Ashes.Ffi
import Ashes.IO.Path
import Ashes.Number.UInt
export (
    value llvmLibraryMappedBy,
    value expectedLlvmLibraryPath,
    value llvmLocationVerdict,
    value llvmVersionVerdict,
    value checkLlvmRuntime,
)

external LLVMGetVersion(*u8, *u8, *u8) -> void = "LLVMGetVersion@libLLVM.so"
external libcMalloc(u64) -> *u8 = "malloc@libc.so.6"
external libcFree(*u8) -> void = "free@libc.so.6"

let stagingHint = "Stage the repository's LLVM beside the compiler, from the repository root: `. scripts/selfhost-dev/llvm-runtime.sh; stage_repo_llvm <path of this executable>`."

// The file a line of `/proc/self/maps` maps, when it maps one: the text from the first `/` on.
let mappedPathOf (line: Str) =
    line
    |> (given (text) -> Ashes.Text.indexOf(text)("/"))
    |> (given (start) ->
        if start < 0
        then None
        else
            start
            |> Ashes.Text.drop(line)
            |> Some)

let isLlvmLibraryPath (path: Str) =
    path
    |> Ashes.IO.Path.basename(Ashes.IO.Path.Unix)
    |> (given (name) -> Ashes.Text.startsWith(name)("libLLVM"))

// The LLVM library a line of `/proc/<pid>/maps` maps, when it maps one.
let llvmLibraryMappedBy (line: Str) =
    if Ashes.Text.contains(line)("libLLVM")
    then
        match mappedPathOf(line) with
            | None -> None
            | Some(path) ->
                if isLlvmLibraryPath(path)
                then Some(path)
                else None
    else None

// The first LLVM library the remaining lines of an open `/proc/<pid>/maps` map.
let recursive firstLlvmMapping mapsFile =
    match Ashes.IO.File.readLine(mapsFile) with
        | None -> None
        | Some(line) ->
            match llvmLibraryMappedBy(line) with
                | Some(path) -> Some(path)
                | None -> firstLlvmMapping(mapsFile)

let expectedLlvmLibraryPath (executableDirectory: Str) = Ashes.IO.Path.join(Ashes.IO.Path.Unix)(executableDirectory)("libLLVM.so")

// Whether the library the process loaded is the one beside the executable.
let llvmLocationVerdict (executableDirectory: Str) (loaded: Maybe(Str)) =
    match loaded with
        | None -> Error("ashes: refusing to compile: no LLVM library is mapped into this process; expected " + expectedLlvmLibraryPath(executableDirectory) + ". " + stagingHint)
        | Some(actual) ->
            if actual == expectedLlvmLibraryPath(executableDirectory)
            then Ok(Unit)
            else Error("ashes: refusing to compile: this compiler loaded LLVM from " + actual + ", not from beside its own executable (" + expectedLlvmLibraryPath(executableDirectory) + "). " + stagingHint)

// Whether the version LLVM reports is the one the marker beside the executable names.
let llvmVersionVerdict (executableDirectory: Str) (marker: Result(Str, Str)) (reported: Result(Str, Str)) =
    match (marker, reported) with
        | (Error(message), _) -> Error("ashes: refusing to compile: " + Ashes.IO.Path.join(Ashes.IO.Path.Unix)(executableDirectory)("llvm.version") + " cannot be read (" + message + "), so the LLVM version this compiler was staged with is unknown. " + stagingHint)
        | (_, Error(message)) -> Error("ashes: refusing to compile: LLVM did not report its version: " + message)
        | (Ok(markerText), Ok(reportedVersion)) ->
            if Ashes.Text.trim(markerText) == reportedVersion
            then Ok(Unit)
            else Error("ashes: refusing to compile: " + expectedLlvmLibraryPath(executableDirectory) + " is LLVM " + reportedVersion + ", but " + Ashes.IO.Path.join(Ashes.IO.Path.Unix)(executableDirectory)("llvm.version") + " names LLVM " + Ashes.Text.trim(markerText) + ". " + stagingHint)

let scratchWord unit = libcMalloc(4u64)

let versionComponent word =
    match Ashes.Ffi.copyBytes(word)(4u64) with
        | Error(message) -> Error(message)
        | Ok(bytes) ->
            bytes
            |> (given (value) -> Ashes.Byte.getU32Le(value)(0))
            |> Ashes.Number.UInt.toInt
            |> Ashes.Text.fromInt
            |> Ok

let versionText major minor patch =
    match (major, minor, patch) with
        | (Ok(majorText), Ok(minorText), Ok(patchText)) -> Ok(majorText + "." + minorText + "." + patchText)
        | (Error(message), _, _) -> Error(message)
        | (_, Error(message), _) -> Error(message)
        | (_, _, Error(message)) -> Error(message)

let fillVersionWords words =
    match words with
        | (major, minor, patch) ->
            let _ = LLVMGetVersion(major)(minor)(patch)
            in words

let readVersionWords words =
    match words with
        | (major, minor, patch) ->
            (patch
            |> versionComponent
            |> versionText(versionComponent(major))(versionComponent(minor)), words)

let releaseVersionWords read =
    match read with
        | (version, (major, minor, patch)) ->
            Unit
            |> (given (_) -> libcFree(major))
            |> (given (_) -> libcFree(minor))
            |> (given (_) -> libcFree(patch))
            |> (given (_) -> version)

// The version of the LLVM library the process loaded, as `major.minor.patch`.
let reportedLlvmVersion unit =
    (scratchWord(Unit), scratchWord(Unit), scratchWord(Unit))
    |> fillVersionWords
    |> readVersionWords
    |> releaseVersionWords

let checkLoadedVersion (executableDirectory: Str) =
    "llvm.version"
    |> Ashes.IO.Path.join(Ashes.IO.Path.Unix)(executableDirectory)
    |> Ashes.IO.File.readText
    |> (given (marker) ->
        Unit
        |> reportedLlvmVersion
        |> llvmVersionVerdict(executableDirectory)(marker))

let checkFromDirectory (executableDirectory: Str) =
    match Ashes.IO.File.open("/proc/self/maps") with
        | Error(message) -> Error("ashes: refusing to compile: /proc/self/maps cannot be opened (" + message + "), so the LLVM library this compiler loaded is unknown.")
        | Ok(maps) ->
            match maps
            |> firstLlvmMapping
            |> llvmLocationVerdict(executableDirectory) with
                | Error(message) -> Error(message)
                | Ok(_) -> checkLoadedVersion(executableDirectory)

// `Ok` when the process runs against `libLLVM.so` beside its own executable at the staged version;
// otherwise the message to print before exiting.
let checkLlvmRuntime unit =
    match Ashes.IO.Environment.executableDirectory(Unit) with
        | Error(message) -> Error("ashes: refusing to compile: the compiler's own directory cannot be determined (" + message + "), so the LLVM library it loaded cannot be checked.")
        | Ok(executableDirectory) -> checkFromDirectory(executableDirectory)
