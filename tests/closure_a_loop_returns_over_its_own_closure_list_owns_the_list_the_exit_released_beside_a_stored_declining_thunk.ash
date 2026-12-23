// expect: used! 0=6 1=6 2=6 100000=21 rounds=6000
// A loop consing closures onto a list parameter and returning, at its exit, a closure over that
// list: the exit can store no arena copy of a list of closures, and took the capture as settled all
// the same, so the result was not copied, the list the function alone held was kept, and nobody
// released it. Also with the list beside a string list and an accumulator, with the closure in a
// pair, and with the closures of 0, 1, 2 and 100,000 iterations kept in a list and called after
// 1,000 further allocations.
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

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive callAll (acc: Int) (fs: List(Unit -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest ->
            callAll(acc + Ashes.Text.byteLength(f(Unit)))(rest)

let recursive walk (xs: List(Str)) (seen: List(Str)) (fs: List(Unit -> Str)) =
    match xs with
        | [] ->
            given (u: Unit) ->
                "w" + Ashes.Text.fromInt(callAll(0)(fs))
        | x :: rest ->
            walk(rest)(x + "." :: seen)((given (u: Unit) -> x + "k") :: fs)

let recursive count (i: Int) (fs: List(Unit -> Str)) =
    if i <= 0
    then
        given (u: Unit) ->
            "c" + Ashes.Text.fromInt(Ashes.Collection.List.length(fs))
    else
        count(i - 1)((given (u: Unit) -> Ashes.Text.fromInt(i) + "c") :: fs)

let recursive paired (i: Int) (fs: List(Unit -> Str)) =
    if i <= 0
    then
        (given (u: Unit) ->
            "p" + Ashes.Text.fromInt(callAll(0)(fs)), i)
    else
        paired(i - 1)((given (u: Unit) -> Ashes.Text.fromInt(i) + "p") :: fs)

let pairLength (p: (Unit -> Str, Int)) =
    match p with
        | (f, _) ->
            Unit
            |> f
            |> Ashes.Text.byteLength

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength(walk(build(i % 4)([]))([])([])(Unit)) + Ashes.Text.byteLength(count(i % 3)([])(Unit)) + pairLength(paired(i % 3)([])))

let kept (n: Int) =
    (let fs =
        [walk(build(n)([]))([])([]), count(n)([])]
    in
        let k =
            []
            |> build(1000)
            |> Ashes.Collection.List.length
        in
            Ashes.Text.fromInt(n) + "=" + Ashes.Text.fromInt(callAll(0)(fs) + pairLength(paired(n)([])) + k - 1000))

Ashes.IO.print(usedThunk(0) + " " + kept(0) + " " + kept(1) + " " + kept(2) + " " + kept(100000) + " rounds=" + Ashes.Text.fromInt(rounds(1000)(0)))
