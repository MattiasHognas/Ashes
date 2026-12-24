// expect-compile-error: Type mismatch: Str vs Int
let read (n: Int) =
    if n == 7
    then Error("seven")
    else Ashes.IO.File.readText("/etc/hostname")

let use n =
    match read(n) with
        | Ok(text) -> text + 1
        | Error(_) -> 0

1
|> use
|> Ashes.IO.print
