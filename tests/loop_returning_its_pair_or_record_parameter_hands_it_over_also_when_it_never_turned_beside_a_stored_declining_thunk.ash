// expect: 9668 2893 8=8,8=8,s2b3used!
// A loop returns its parameter, a pair or a record holding a closure: the one a let built in the last
// turn, or the caller's own when the list was empty. The caller releases the result and goes on
// using its own, which is read after 1,000 further allocations.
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

let recursive last (xs: List((Unit -> Str, Int))) (best: (Unit -> Str, Int)) =
    match xs with
        | [] -> best
        | (f, i) :: rest ->
            let p = (f, i + 100)
            in last(rest)(p)

type Box =
    | name: Str
    | go: Unit -> Str

let recursive pick (xs: List(Box)) (best: Box) =
    match xs with
        | [] -> best
        | Box { name = m, go = f } :: rest ->
            let b = Box(name = m + "+", go = f)
            in pick(rest)(b)

let callBox (b: Box) =
    match b with
        | Box { name = m, go = f } -> m + f(Unit)

let spare = item(8)

let spareBox =
    Box(name = "s" + Ashes.Text.fromInt(noise(2)), go = mk("b" + Ashes.Text.fromInt(noise(3))))

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let own = item(i)
        in
            loop(i - 1)(acc + Ashes.Text.length(runPairs(last([])(spare) :: last([])(own) :: own :: last(if i % 2 == 0
            then []
            else three(1))(spare) :: [])("") + callBox(pick([])(spareBox)) + callBox(pick(if i % 3 == 0
            then []
            else spareBox :: [])(spareBox))))

let n = loop(300)(0)

let k = noise(1000)

Ashes.IO.print(Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(k) + " " + runPairs(spare :: last([])(spare) :: [])("") + callBox(spareBox) + usedThunk(0))
