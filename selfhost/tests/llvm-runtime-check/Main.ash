// The checks behind the self-hosted compiler's refusal to run against any LLVM but the one beside it
// (`AshesCompiler.Backend.LlvmRuntime`): which library a `/proc/<pid>/maps` line names, the two verdicts,
// and the live check on this program itself, which passes only when `libLLVM.so` and `llvm.version` are
// staged beside it (`stage_repo_llvm` in `scripts/selfhost-dev/llvm-runtime.sh`).

import AshesCompiler.Backend.LlvmRuntime
let assertCheck (name: Str) (condition: Bool) =
    if condition
    then Unit
    else Ashes.IO.panic("llvm runtime check mismatch: " + name)

let isError result =
    match result with
        | Error(_) -> true
        | Ok(_) -> false

let recursive namesAll (fragments: List(Str)) (message: Str) =
    match fragments with
        | [] -> true
        | fragment :: rest ->
            if Ashes.Text.contains(message)(fragment)
            then namesAll(rest)(message)
            else false

let errorNames (fragments: List(Str)) result =
    match result with
        | Ok(_) -> false
        | Error(message) -> namesAll(fragments)(message)

let testMappedLibrary unit =
    Unit
    |> (given (_) -> assertCheck("staged library")(llvmLibraryMappedBy("7f10a0000000-7f10a0e00000 r--p 00000000 00:1f 4242 /opt/ashes/libLLVM.so") == Some("/opt/ashes/libLLVM.so")))
    |> (given (_) -> assertCheck("system library")(llvmLibraryMappedBy("7f10a0000000-7f10a0e00000 r-xp 00e00000 00:1f 17 /usr/lib/libLLVM.so.23.1") == Some("/usr/lib/libLLVM.so.23.1")))
    |> (given (_) -> assertCheck("directory with a space")(llvmLibraryMappedBy("7f10a0000000-7f10a0e00000 r--p 00000000 00:1f 4242 /opt/my tools/libLLVM.so") == Some("/opt/my tools/libLLVM.so")))
    |> (given (_) -> assertCheck("another library")(llvmLibraryMappedBy("7f10a0000000-7f10a0e00000 r--p 00000000 00:1f 9 /usr/lib/libc.so.6") == None))
    |> (given (_) -> assertCheck("llvm only in a directory name")(llvmLibraryMappedBy("7f10a0000000-7f10a0e00000 r--p 00000000 00:1f 9 /opt/libLLVM/libz.so.1") == None))
    |> (given (_) -> assertCheck("anonymous mapping")(llvmLibraryMappedBy("7ffd5a1e2000-7ffd5a203000 rw-p 00000000 00:00 0 [stack]") == None))
    |> (given (_) -> assertCheck("empty line")(llvmLibraryMappedBy("") == None))

let testLocationVerdict unit =
    Unit
    |> (given (_) -> assertCheck("expected path")(expectedLlvmLibraryPath("/opt/ashes") == "/opt/ashes/libLLVM.so"))
    |> (given (_) ->
        assertCheck("library beside the executable")(isError(llvmLocationVerdict("/opt/ashes")(Some("/opt/ashes/libLLVM.so"))) == false))
    |> (given (_) ->
        Some("/usr/lib/libLLVM.so.23.1")
        |> llvmLocationVerdict("/opt/ashes")
        |> errorNames(["/usr/lib/libLLVM.so.23.1", "/opt/ashes/libLLVM.so", "stage_repo_llvm"])
        |> assertCheck("system library refused"))
    |> (given (_) ->
        Some("/repo/runtimes/linux-x64/libLLVM.so")
        |> llvmLocationVerdict("/opt/ashes")
        |> isError
        |> assertCheck("library in another directory refused"))
    |> (given (_) ->
        None
        |> llvmLocationVerdict("/opt/ashes")
        |> errorNames(["/opt/ashes/libLLVM.so", "stage_repo_llvm"])
        |> assertCheck("no library refused"))

let testVersionVerdict unit =
    Unit
    |> (given (_) ->
        assertCheck("matching marker")(isError(llvmVersionVerdict("/opt/ashes")(Ok("23.1.7\n"))(Ok("23.1.7"))) == false))
    |> (given (_) ->
        "22.1.8"
        |> Ok
        |> llvmVersionVerdict("/opt/ashes")(Ok("23.1.7\n"))
        |> errorNames(["/opt/ashes/libLLVM.so", "22.1.8", "/opt/ashes/llvm.version", "23.1.7"])
        |> assertCheck("other version refused"))
    |> (given (_) ->
        "23.1.7"
        |> Ok
        |> llvmVersionVerdict("/opt/ashes")(Error("no such file"))
        |> errorNames(["/opt/ashes/llvm.version", "no such file", "stage_repo_llvm"])
        |> assertCheck("missing marker refused"))
    |> (given (_) ->
        "unreadable"
        |> Error
        |> llvmVersionVerdict("/opt/ashes")(Ok("23.1.7"))
        |> errorNames(["unreadable"])
        |> assertCheck("unreported version refused"))

let testLiveCheck unit =
    match checkLlvmRuntime(Unit) with
        | Ok(_) -> Unit
        | Error(message) -> Ashes.IO.panic(message)

Unit
|> testMappedLibrary
|> testLocationVerdict
|> testVersionVerdict
|> testLiveCheck
|> (given (_) -> Ashes.IO.print("llvm runtime check ok"))
