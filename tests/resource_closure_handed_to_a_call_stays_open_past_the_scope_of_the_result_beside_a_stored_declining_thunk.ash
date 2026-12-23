// expect: used! 22 22 22 22 22 22 22000
// file: handed_reader_input.txt = abcdefgh
// A closure over an open file handed to a call, whose result a `let` binds: the result may be the
// closure itself (`same(g)`, also on one branch or through two calls), come out of a pair it was put
// into, or be a closure around it. The end
// of the result's scope closed the file under the closure handed in, whose next read failed.
// Beside a stored declining thunk.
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

let recursive joined (acc: Str) (ns: List(Int)) =
    match ns with
        | [] -> acc
        | n :: rest ->
            joined(if acc == ""
            then Ashes.Text.fromInt(n)
            else acc + " " + Ashes.Text.fromInt(n))(rest)

let hold v =
    match Ashes.IO.File.open("handed_reader_input.txt") with
        | Error(_e) ->
            given (x) -> -1000
        | Ok(fh) ->
            given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000

let same x = x

let first p =
    match p with
        | (f, _k) -> f

let around f =
    given (y) -> f(y)

let throughIdentity v =
    (let g = hold(v)
    in
        let before =
            let f = same(g)
            in f(2)
        in before * 10 + g(2))

let throughPair v =
    (let g = hold(v)
    in
        let before =
            let f = first((g, v))
            in f(2)
        in before * 10 + g(2))

let throughClosure v =
    (let g = hold(v)
    in
        let before =
            let f = around(g)
            in f(2)
        in before * 10 + g(2))

let throughBranch v =
    (let g = hold(v)
    in
        let before =
            let f =
                if v > 0
                then same(g)
                else g
            in f(2)
        in before * 10 + g(2))

let eitherBranch v =
    (let g = hold(v)
    in
        let before =
            let f =
                if v > 0
                then g
                else g
            in f(2)
        in before * 10 + g(2))

let throughTwoCalls v =
    (let g = hold(v)
    in
        let before =
            let f =
                g
                |> same
                |> same
            in f(2)
        in before * 10 + g(2))

let recursive rounds n acc =
    if n == 0
    then acc
    else rounds(n - 1)(acc + throughIdentity(n))

[throughIdentity(1), throughPair(1), throughClosure(1), throughBranch(1), eitherBranch(1), throughTwoCalls(1), rounds(1000)(0)]
|> joined(usedThunk(0))
|> Ashes.IO.print
