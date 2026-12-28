// expect: p1232 2c12 2 2893 88898 128898 108898 88898used!
// Closures over the rest of a caller's 20,000 element list, matched from a call: chosen by an `if`,
// also capturing a string or a closure parameter, or made in the loop's own body. Each refers to the
// rest, so a step of the loop costs the same however long the list is. The same over fresh lists
// the match releases, read after 1,000 further allocations.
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

let recursive walkifarm (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            walkifarm(rest)(acc + first(ifarm(xs)))

let recursive walkstrcap (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            walkstrcap(rest)(acc + first(strcap(xs)))

let recursive walkclocap (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            walkclocap(rest)(acc + first(clocap(xs)))

let recursive body (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: tl ->
            let f =
                match hold(xs) with
                    | x :: rest ->
                        given (u: Unit) -> headOr(x)(rest)
                    | [] ->
                        given (u: Unit) -> "e"
            in body(tl)(acc + first(f))

let big = build(20000)([])

let a =
    []
    |> build(12)
    |> strcap2([]
    |> build(3)
    |> joinAll("p"))

let b =
    []
    |> build(12)
    |> clocap2(given (s: Str) ->
        s + joinAll("c")(build(2)([])))

let c =
    []
    |> build(12)
    |> ifarm

let count = noise(1000)

a(Unit) + " " + b(Unit) + " " + c(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(walkifarm(big)(0)) + " " + Ashes.Text.fromInt(walkstrcap(big)(0)) + " " + Ashes.Text.fromInt(walkclocap(big)(0)) + " " + Ashes.Text.fromInt(body(big)(0)) + usedThunk(0) |> Ashes.IO.print
