// expect: 8382 8382 19182 13782 36000 m1234m1234m1234k123452893used!
// A function applies its parameter to a list and calls the closure it gets back: bound first, passed
// on, or called where it stands, in a loop and outside one. The closure is made by a match's arms,
// chosen by an `if`, built by a call, or one that outlives the call and is called again after it
// and 1,000 further allocations.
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

let mkc (x: Str) (rest: List(Str)) =
    given (u: Unit) -> headOr(x)(rest)

let ifarm (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            if Ashes.Text.length(x) > 2
            then
                given (u: Unit) -> headOr(x)(rest)
            else
                given (u: Unit) -> headOr("q")(rest)
        | [] ->
            given (u: Unit) -> "e"

let callarm (xs: List(Str)) =
    match hold(xs) with
        | x :: rest -> mkc(x)(rest)
        | [] ->
            given (u: Unit) -> "e"

let strcap2 (tag: Str) (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            given (u: Unit) -> tag + headOr(x)(rest)
        | [] ->
            given (u: Unit) -> "e"

let strcap (xs: List(Str)) = strcap2("ab")(xs)

let clocap2 (g: Str -> Str) (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            given (u: Unit) ->
                rest
                |> headOr(x)
                |> g
        | [] ->
            given (u: Unit) -> "e"

let clocap (xs: List(Str)) =
    clocap2(given (s: Str) -> s + "c")(xs)

let held =
    (let kept =
        []
        |> build(5)
        |> joinAll("k")
    in
        given (u: Unit) -> kept)

let choose g (xs: List(Str)) =
    match hold(xs) with
        | _ :: _ -> g
        | [] -> held

let recursive walk pick (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            let f = pick(xs)
            in
                walk(pick)(rest)(acc + first(pick(xs)) + Ashes.Text.length(f(Unit)) + Ashes.Text.length(pick(xs)(Unit)))

let byLet pick (xs: List(Str)) =
    (let f = pick(xs)
    in f(Unit) + f(Unit))

let recursive fresh pick (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        fresh(pick)(i - 1)(acc + Ashes.Text.length([]
        |> build(i % 4)
        |> byLet(pick)) + first([]
        |> build(i % 4)
        |> pick))

let big = build(300)([])

let both pick = Ashes.Text.fromInt(walk(pick)(big)(0) + fresh(pick)(2000)(0)) + " "

let local =
    (let tag =
        []
        |> build(4)
        |> joinAll("m")
    in
        given (u: Unit) -> tag)

let sums =
    both(ifarm) + both(callarm) + both(strcap) + both(clocap) + both(choose(local))

let count = noise(1000)

sums + byLet(choose(local))(big) + local(Unit) + held(Unit) + Ashes.Text.fromInt(count) + usedThunk(0) |> Ashes.IO.print
