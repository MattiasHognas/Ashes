// expect: 3!=4,4!=5, 5=6,4=5,3=4, <5=5,4=4,3=3, 5=5,4=40,3=3, 8=8,8=8,4=4,8=8, 8=8, 2893 3190used!
// Functions map a list of pairs of a closure and a number: wrapping the closure, or keeping it in a
// new pair a match or an if builds, one branch of which may hand on a pair as it is. The pairs read
// and built are released; the closures are called after 1,000 further allocations.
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

let recursive runPairs (es: List((Unit -> Str, Int))) (acc: Str) =
    match es with
        | [] -> acc
        | (f, i) :: rest -> runPairs(rest)(acc + f(Unit) + "=" + Ashes.Text.fromInt(i) + ",")

let recursive shout (xs: List((Unit -> Str, Int))) =
    match xs with
        | [] -> []
        | (f, i) :: rest ->
            (given (u: Unit) -> f(u) + "!", i + 1) :: shout(rest)

let recursive bump (xs: List((Unit -> Str, Int))) (acc: List((Unit -> Str, Int))) =
    match xs with
        | [] -> acc
        | e :: rest ->
            bump(rest)((match e with
                | (f, i) -> (f, i + 1)) :: acc)

let recursive clamp (xs: List((Unit -> Str, Int))) (acc: List((Unit -> Str, Int))) =
    match xs with
        | [] -> acc
        | (f, i) :: rest ->
            clamp(rest)((if i > 5
            then (f, 5)
            else
                if i > 4
                then
                    (given (u: Unit) -> "<" + f(u), i)
                else (f, i)) :: acc)

let recursive mixed (xs: List((Unit -> Str, Int))) (acc: List((Unit -> Str, Int))) =
    match xs with
        | [] -> acc
        | e :: rest ->
            mixed(rest)((match e with
                | (f, i) ->
                    if i % 2 == 0
                    then (f, i * 10)
                    else e) :: acc)

let recursive fill (d: (Unit -> Str, Int)) (xs: List((Unit -> Str, Int))) (acc: List((Unit -> Str, Int))) =
    match xs with
        | [] -> d :: acc
        | (f, i) :: rest ->
            fill(d)(rest)((if i % 2 == 0
            then (f, i)
            else d) :: acc)

let three (n: Int) = item(n) :: item(n + 1) :: item(n + 2) :: []

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(runPairs(shout(item(i % 5) :: item(7) :: []))("")) + Ashes.Text.length(runPairs(bump(three(i % 5))([]))("")) + Ashes.Text.length(runPairs(clamp(three(i % 5))([]))("")) + Ashes.Text.length(runPairs(mixed(three(i % 5))([]))("")) + Ashes.Text.length(runPairs(fill(item(9))(three(i % 5))([]))("")))

let spare = item(8)

let a = shout(item(3) :: item(4) :: [])

let b =
    bump(three(3))([])

let c =
    clamp(three(3))([])

let d =
    mixed(three(3))([])

let e =
    fill(spare)(three(3))([])

let k = noise(1000)

Ashes.IO.print(runPairs(a)("") + " " + runPairs(b)("") + " " + runPairs(c)("") + " " + runPairs(d)("") + " " + runPairs(e)("") + " " + runPairs(spare :: [])("") + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(loop(50)(0)) + usedThunk(0))
