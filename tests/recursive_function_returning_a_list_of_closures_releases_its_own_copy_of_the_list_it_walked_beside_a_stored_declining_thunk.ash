// expect: 1,2,3,4,5,6,7,8,9, p2!,q!,1,2,3,4,5,6,7,8,9, r31,s0,p2!,q!,1,2,3,4,5,6,7,8,9, 2893used!
// A recursive function walks a list of closures and returns another: the same closures in front of a
// second list, or new ones capturing an element or the rest of the list. Its own copy of the list is
// released at each return; the closures are called after 1,000 further allocations.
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

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let hold (xs: List(Str)) = xs

let first f =
    Unit
    |> f
    |> Ashes.Text.length

let headOr (x: Str) (rest: List(Str)) =
    match rest with
        | [] -> x
        | y :: _ -> y

let over (g: Str -> Str) (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            given (u: Unit) ->
                rest
                |> headOr(x)
                |> g
        | [] ->
            given (u: Unit) -> "e"

let recursive append (xs: List(Unit -> Str)) (ys: List(Unit -> Str)) =
    match xs with
        | [] -> ys
        | x :: rest -> x :: append(rest)(ys)

let recursive wrapAll (xs: List(Unit -> Str)) (ys: List(Unit -> Str)) =
    match xs with
        | [] -> ys
        | x :: rest ->
            (given (u: Unit) -> x(u) + "!") :: wrapAll(rest)(ys)

let recursive tails (xs: List(Unit -> Str)) (ys: List(Unit -> Str)) =
    match xs with
        | [] -> ys
        | x :: rest ->
            (given (u: Unit) ->
                x(u) + Ashes.Text.fromInt(Ashes.Collection.List.length(rest))) :: tails(rest)(ys)

let recursive runAll (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> runAll(rest)(acc + f(Unit) + ",")

let mk (t: Str) =
    given (u: Unit) -> t

let recursive loop (i: Int) (fs: List(Unit -> Str)) =
    if i <= 0
    then fs
    else
        fs
        |> append(mk(Ashes.Text.fromInt(i)) :: [])
        |> loop(i - 1)

let a = loop(9)([])

let b =
    wrapAll(mk("p" + Ashes.Text.fromInt(noise(2))) :: mk("q") :: [])(a)

let c =
    tails(mk("r" + Ashes.Text.fromInt(noise(3))) :: mk("s") :: [])(b)

let k = noise(1000)

Ashes.IO.print(runAll(a)("") + " " + runAll(b)("") + " " + runAll(c)("") + " " + Ashes.Text.fromInt(k) + usedThunk(0))
