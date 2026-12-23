// expect: 5=6,4=5,3=4, 4=8,4=8, 5=105, 55,44,33, 2893 2010used!
// A loop matches a closure out of a list and binds a new pair around it with a let. The pair is
// consed onto the accumulator once or twice, left out, handed on as the loop's parameter, or holds
// the closure twice; the closures are called after 1,000 further allocations.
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

let mk (t: Str) =
    given (u: Unit) -> t

let item (n: Int) =
    (n
    |> Ashes.Text.fromInt
    |> mk, n)

let three (n: Int) = item(n) :: item(n + 1) :: item(n + 2) :: []

let recursive runPairs (es: List((Unit -> Str, Int))) (acc: Str) =
    match es with
        | [] -> acc
        | (f, i) :: rest -> runPairs(rest)(acc + f(Unit) + "=" + Ashes.Text.fromInt(i) + ",")

let recursive runBoth (es: List((Unit -> Str, Unit -> Str))) (acc: Str) =
    match es with
        | [] -> acc
        | (f, g) :: rest -> runBoth(rest)(acc + f(Unit) + g(Unit) + ",")

let recursive bump (xs: List((Unit -> Str, Int))) (acc: List((Unit -> Str, Int))) =
    match xs with
        | [] -> acc
        | (f, i) :: rest ->
            let p = (f, i + 1)
            in bump(rest)(p :: acc)

let recursive double (xs: List((Unit -> Str, Int))) (acc: List((Unit -> Str, Int))) =
    match xs with
        | [] -> acc
        | (f, i) :: rest ->
            let p = (f, i * 2)
            in
                if i % 2 == 0
                then double(rest)(p :: p :: acc)
                else double(rest)(acc)

let recursive last (xs: List((Unit -> Str, Int))) (best: (Unit -> Str, Int)) =
    match xs with
        | [] -> best
        | (f, i) :: rest ->
            let p = (f, i + 100)
            in last(rest)(p)

let recursive selves (xs: List((Unit -> Str, Int))) (acc: List((Unit -> Str, Unit -> Str))) =
    match xs with
        | [] -> acc
        | (f, i) :: rest ->
            let p = (f, f)
            in selves(rest)(p :: acc)

let show (n: Int) =
    runPairs(bump(three(n))([]))("") + runPairs(double(three(n))([]))("") + runPairs(last(three(n))(item(0)) :: [])("") + runBoth(selves(three(n))([]))("")

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(show(i % 5)))

let a =
    bump(three(3))([])

let b =
    double(three(3))([])

let c =
    0
    |> item
    |> last(three(3))

let d =
    selves(three(3))([])

let k = noise(1000)

Ashes.IO.print(runPairs(a)("") + " " + runPairs(b)("") + " " + runPairs(c :: [])("") + " " + runBoth(d)("") + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(loop(50)(0)) + usedThunk(0))
