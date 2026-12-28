// expect: 1 1 1 2 2 4 2000 used!
// file: other_holders_thunk_input.txt = abcd
// A closure over an open file that a `let` binds to a call's result is not always that closure's
// last holder: the call may return a closure bound elsewhere, its own argument, or one it read out
// of a list, and a loop may match one out of a tuple it hands on. The end of the binding closed the
// file under the other holders, whose reads then failed. A closure a call always makes itself is
// still closed when its binding ends: 2,000 rounds are more than the 1,024 files a process may usually hold open. Beside a stored
// declining thunk.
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

let hold v =
    match Ashes.IO.File.open("other_holders_thunk_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(fh) ->
            given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000

let through v =
    (let f = hold(v)
    in f)

let kept = hold(1)

let pick v = kept

// The call returns a closure bound elsewhere.
let once v =
    (let f = pick(v)
    in f(1))

let id f = f

// The call returns its own argument.
let twice v =
    (let f = hold(v)
    in
        let a =
            let h = id(f)
            in h(1)
        in a + f(1))

let pickFirst fs =
    match fs with
        | f :: _ -> f
        | [] ->
            given (x) -> 0

let readFirst fs =
    match fs with
        | f :: _ -> f(1)
        | [] -> 0

// The call returns a closure it read out of a list.
let listed v =
    (let fs = [hold(v), hold(v)]
    in
        let a =
            let h = pickFirst(fs)
            in h(1)
        in a + readFirst(fs))

let readTuple p =
    match p with
        | (f, _k) -> f(1)

// The loop matches the closure out of a tuple it hands on.
let recursive handedOn n p acc =
    if n == 0
    then acc + readTuple(p)
    else
        match p with
            | (f, _k) -> handedOn(n - 1)(p)(acc + f(1))

// The closure is the call's own: its file is closed every round.
let recursive rounds n acc =
    if n == 0
    then acc
    else
        let f = through(n)
        in rounds(n - 1)(acc + f(1))

let recursive joined (acc: Str) (ns: List(Int)) =
    match ns with
        | [] -> acc
        | n :: rest -> joined(acc + " " + Ashes.Text.fromInt(n))(rest)

let first = once(1)

[once(2), kept(1), twice(1), listed(1), handedOn(3)((hold(1), 1))(0), rounds(2000)(0)]
|> joined(Ashes.Text.fromInt(first))
|> (given (line) -> line + " " + usedThunk(0))
|> Ashes.IO.print
