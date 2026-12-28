// expect: 24 held! h12? 2# 2893 11375024h12?108898used!
// A closure returned from a match arm captures the matched rest of a list and a closure parameter of
// a type a declining thunk may be: a literal, or the thunk's own closure, made in a function that has
// returned when it runs. It is returned further, let-bound, held in a pair or used where it is made,
// 5,000 times and in a loop over a 20,000 element list, and read after 1,000 further allocations.
// Beside a stored declining thunk.
// g may be a closure no counted data can own: the declining thunk's.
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

// g is made here, in the arena of a call that has returned when the closure runs.
let further (n: Int) =
    (let m = n * 2
    in
        []
        |> build(n + 3)
        |> over(given (s: Str) -> s + Ashes.Text.fromInt(m)))

let overThunk (n: Int) =
    []
    |> build(n + 3)
    |> over(thunk(given (s: Str) -> s + "!")("held"))

let overEither (n: Int) =
    (let g =
        if n % 2 == 0
        then
            thunk(given (s: Str) -> s + "?")("h12")
        else
            given (s: Str) -> s + "#"
    in
        []
        |> build(n + 3)
        |> over(g))

let bound (g: Str -> Str) (xs: List(Str)) =
    (let r = over(g)(xs)
    in r)

let inPair (g: Str -> Str) (xs: List(Str)) = (over(g)(xs), 1)

let nestedUse (g: Str -> Str) (xs: List(Str)) =
    (let f =
        match hold(xs) with
            | x :: rest ->
                if x == "1"
                then
                    given (u: Unit) -> g(x + headOr(x)(rest))
                else
                    given (u: Unit) -> g(x)
            | [] ->
                given (u: Unit) -> "e"
    in
        Ashes.Text.length(f(Unit)) + first(f))

let recursive inLoop (g: Str -> Str) (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: tl ->
            let f =
                match hold(xs) with
                    | x :: rest ->
                        given (u: Unit) ->
                            rest
                            |> headOr(x)
                            |> g
                    | [] ->
                        given (u: Unit) -> "e"
            in inLoop(g)(tl)(acc + first(f))

let useAll (n: Int) =
    match []
    |> build(n + 2)
    |> inPair(given (s: Str) -> s + "p") with
        | (f, m) ->
            Ashes.Text.length(f(Unit)) + m + first(further(n)) + first(overThunk(n)) + first(overEither(n)) + first([]
            |> build(n)
            |> bound(given (s: Str) -> s + "b")) + nestedUse(given (s: Str) -> s + "n")(build(n)([])) + inLoop(given (s: Str) -> s + "l")(build(n)([]))(0)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else loop(i - 1)(acc + useAll(i % 4))

let a = further(2)

let b = overThunk(2)

let c = overEither(2)

let d = overEither(3)

let count = noise(1000)

a(Unit) + " " + b(Unit) + " " + c(Unit) + " " + d(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(5000)(0)) + a(Unit) + c(Unit) + Ashes.Text.fromInt(inLoop(given (s: Str) -> s + "L")(build(20000)([]))(0)) + usedThunk(0) |> Ashes.IO.print
