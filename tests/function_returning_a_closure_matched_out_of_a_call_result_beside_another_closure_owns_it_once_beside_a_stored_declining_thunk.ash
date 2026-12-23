// expect: used! 0 24 48 45601 1858 t1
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

// A function returns a closure it matched out of a call's result in one arm and its parameter, a
// literal or another call's closure in the other (`match op(i) with | Some(x) -> x | None -> st`).
// The mixed join kept the matched closure in an owned slot, and the return, taking the join for
// the caller's, counted that same reference as the result's: it was released at the return under
// the caller.
type Held =
    | Held(Unit -> Str, Int)
    | Bare(Int)

type Rec =
    | run: Unit -> Str
    | n: Int

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> tx
        |> cl
        |> Some

let ls i =
    if i % 4 == 3
    then []
    else
        [i
        |> tx
        |> cl, cl("l")]

let pr i =
    (i
    |> tx
    |> cl, i % 4)

let hd i =
    if i % 4 == 3
    then Bare(i)
    else
        Held(i
        |> tx
        |> cl)(i)

let rc i =
    Rec(run = i
    |> tx
    |> cl, n = i % 4)

let fromOption i (st: Unit -> Str) =
    match op(i) with
        | Some(x) -> x
        | None -> st

let fromList i (st: Unit -> Str) =
    match ls(i) with
        | x :: _ -> x
        | [] -> st

let fromPair i (st: Unit -> Str) =
    match pr(i) with
        | (x, 3) -> st
        | (x, _) -> x

let fromHeld i (st: Unit -> Str) =
    match hd(i) with
        | Held(x, _) -> x
        | Bare(_) -> st

let fromRecord i (st: Unit -> Str) =
    match rc(i) with
        | Rec(x, 3) -> st
        | Rec(x, _) -> x

let orLiteral i =
    match op(i) with
        | Some(x) -> x
        | None ->
            given (u: Unit) -> "lit"

let orCall i =
    match op(i) with
        | Some(x) -> x
        | None ->
            i + 100
            |> tx
            |> cl

let bothMatched i =
    match (op(i), ls(i + 1)) with
        | (Some(x), _) -> x
        | (None, y :: _) -> y
        | (None, []) -> cl("none")

let passedOn i (st: Unit -> Str) = fromOption(i)(st)

let recursive spare (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        spare(i - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(i)))

let recursive callAll (acc: Int) (fs: List(Unit -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest ->
            callAll(acc + Ashes.Text.byteLength(f(Unit)))(rest)

let one (i: Int) =
    (let st = cl("s" + Ashes.Text.fromInt(i))
    in
        let stored = [fromOption(i)(st), fromList(i)(st), fromPair(i)(st), fromHeld(i)(st), fromRecord(i)(st), orLiteral(i), orCall(i), bothMatched(i), passedOn(i)(st)]
        in
            let later = spare(1000)(0)
            in
                callAll(0)(stored) + Ashes.Text.byteLength(fromOption(i)(st)(Unit)) + Ashes.Text.byteLength(fromList(i)(cl("a"))(Unit)) + Ashes.Text.byteLength(orLiteral(i)(Unit)) + later - later)

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else rounds(i - 1)(acc + one(i))

let recursive chain (i: Int) (st: Unit -> Str) =
    if i == 0
    then st
    else
        st
        |> fromOption(i)
        |> chain(i - 1)

let recursive chains (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        chains(i - 1)(acc + Ashes.Text.byteLength(chain(i % 7)(cl("c"))(Unit)))

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(rounds(0)(0)) + " " + Ashes.Text.fromInt(rounds(1)(0)) + " " + Ashes.Text.fromInt(rounds(2)(0)) + " " + Ashes.Text.fromInt(rounds(1000)(0)) + " " + Ashes.Text.fromInt(chains(1000)(0)) + " " + chain(100000)(cl("c"))(Unit))
