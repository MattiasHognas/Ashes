// expect: used! 2 wxyz 4 4 4 4 4 22 22 4 7 4000 4000 4000
// file: kept_reader_input.txt = abcd
// file: other_file_input.txt = wxyz
// A closure over an open file that a scope returns, alone, in a tuple, in `Some`, through another
// closure or a helper, on one branch, or twice in a list: the end of the scope closed the file under
// it, so its reads failed, or reached the file opened next, which had been given the same
// descriptor. A value holding such a closure can also be matched twice. A closure only applied in
// its scope still reads its file there on every round. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive joined (acc: Str) (ns: List(Int)) =
    match ns with
        | [] -> acc
        | n :: rest -> joined(acc + " " + Ashes.Text.fromInt(n))(rest)

let hold v =
    match Ashes.IO.File.open("kept_reader_input.txt") with
        | Error(_e) ->
            given (x) -> -1000
        | Ok(fh) ->
            given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000

let inSome v =
    (let f = hold(v)
    in Some(f))

let inTuple v =
    (let f = hold(v)
    in (f, 1))

let alone v =
    (let f = hold(v)
    in f)

let behind v =
    (let f = hold(v)
    in
        given (y) -> f(y))

let wrap f = Some(f)

let helped v =
    (let f = hold(v)
    in wrap(f))

let twice v =
    (let f = hold(v)
    in [f, f])

let branched v =
    (let f = hold(v)
    in
        if v > 0
        then Some(f)
        else None)

let readSome n p =
    match p with
        | Some(f) -> f(n)
        | None -> 7

let readTuple p =
    match p with
        | (f, _k) -> f(4)

let readBoth fs =
    match fs with
        | f :: g :: _ -> f(2) * 10 + g(2)
        | _ -> 0

let keptMatchedTwice v =
    (let p = inSome(v)
    in
        let first =
            match p with
                | Some(f) -> f(2)
                | None -> 0
        in
            let second =
                match p with
                    | Some(f) -> f(2)
                    | None -> 0
            in first * 10 + second)

let kept = inSome(1)

let other =
    match Ashes.IO.File.open("other_file_input.txt") with
        | Error(_e) -> "no-file"
        | Ok(opened) ->
            let first = readSome(2)(kept)
            in
                match Ashes.IO.File.readChunk(opened)(4) with
                    | Ok(chunk) -> Ashes.Text.fromInt(first) + " " + chunk
                    | Error(_e) -> Ashes.Text.fromInt(first) + " read-err"

let bare = alone(1)

let outer = behind(1)

let recursive applied n acc =
    if n == 0
    then acc
    else
        let f = hold(n)
        in applied(n - 1)(acc + f(4))

let recursive appliedTwice n acc =
    if n == 0
    then acc
    else
        let f = hold(n)
        in appliedTwice(n - 1)(acc + f(2) + f(2))

let recursive direct n acc =
    if n == 0
    then acc
    else
        let size =
            match Ashes.IO.File.open("kept_reader_input.txt") with
                | Error(_e) -> -1000
                | Ok(fh) ->
                    match Ashes.IO.File.readChunk(fh)(4) with
                        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                        | Error(_e) -> -1000
        in direct(n - 1)(acc + size)

[
    1
    |> inTuple
    |> readTuple,
    1
    |> inSome
    |> readSome(4),
    bare(4),
    outer(4),
    1
    |> helped
    |> readSome(4),
    1
    |> twice
    |> readBoth,
    keptMatchedTwice(1),
    1
    |> branched
    |> readSome(4),
    0
    |> branched
    |> readSome(4),
    applied(1000)(0),
    appliedTwice(1000)(0),
    direct(1000)(0)
]
|> joined(usedThunk(0) + " " + other)
|> Ashes.IO.print
