// expect: 200 300 200 200 2 closed used!
// file: aggregate_holder_thunk_input.txt = abcd
// A function literal written inside an option, a list or a record in the arm that binds the file is
// a region closure there, and the file's keeper had no owner: the file stayed open and one keeper
// cell per file was never released. The keeper is released behind the function's counted result,
// whose closures hold it. Each form opens 100 files; a form that left them open would still hold
// descriptor 40, which Linux shows under /proc/self/fd. A value held to the end still reads its file.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Box =
    | f: Int -> Int
    | k: Int

let inOption v =
    match Ashes.IO.File.open("aggregate_holder_thunk_input.txt") with
        | Error(_e) -> None
        | Ok(fh) ->
            Some(given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000)

let inList v =
    match Ashes.IO.File.open("aggregate_holder_thunk_input.txt") with
        | Error(_e) -> []
        | Ok(fh) ->
            [given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000, given (x) ->
                x + (match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000)]

let inRecord v =
    match Ashes.IO.File.open("aggregate_holder_thunk_input.txt") with
        | Error(_e) ->
            Box(f = given (x) -> -1000000, k = v)
        | Ok(fh) ->
            Box(f = given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000, k = v)

let usedInArm v =
    match Ashes.IO.File.open("aggregate_holder_thunk_input.txt") with
        | Error(_e) -> -1000000
        | Ok(fh) ->
            let p =
                Some(given (x) ->
                    match Ashes.IO.File.readChunk(fh)(x) with
                        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                        | Error(_e) -> -1000000)
            in
                match p with
                    | Some(f) ->
                        f(1) + (match Ashes.IO.File.readChunk(fh)(1) with
                            | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                            | Error(_e) -> -1000000)
                    | None -> -5

let kept = inOption(0)

let recursive options n acc =
    if n == 0
    then acc
    else
        match inOption(n) with
            | Some(f) -> options(n - 1)(acc + f(1) + f(1))
            | None -> options(n - 1)(acc - 1000000)

let recursive lists n acc =
    if n == 0
    then acc
    else
        match inList(n) with
            | f :: g :: _ -> lists(n - 1)(acc + f(1) + g(1))
            | _ -> lists(n - 1)(acc - 1000000)

let recursive records n acc =
    if n == 0
    then acc
    else
        let b = inRecord(n)
        in records(n - 1)(acc + b.f(1) + b.f(1))

let recursive inArm n acc =
    if n == 0
    then acc
    else inArm(n - 1)(acc + usedInArm(n))

let sums = [options(100)(0), lists(100)(0), records(100)(0), inArm(100)(0)]

let leftOpen =
    match Ashes.IO.File.exists("/proc/self/fd/40") with
        | Ok(found) ->
            if found
            then "open"
            else "closed"
        | Error(_e) -> "closed"

let late =
    match kept with
        | Some(f) -> f(1) + f(1)
        | None -> -7

let recursive line xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> line(rest)(acc + Ashes.Text.fromInt(x) + " ")

Ashes.IO.print(line(sums)("") + Ashes.Text.fromInt(late) + " " + leftOpen + " " + usedThunk(0))
