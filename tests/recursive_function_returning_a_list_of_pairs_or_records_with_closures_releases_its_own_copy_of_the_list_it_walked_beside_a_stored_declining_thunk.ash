// expect: 3/4=7,4/5=9,5=5,6=6, n3n4=3!/4!,n4=4!, 2893 1860used!
// A recursive function walks a list of pairs or records holding closures and returns another list of
// them, some of whose closures call those of two elements it walked. Its own copy of the list is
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

type Box =
    | name: Str
    | go: Unit -> Str

let mk (t: Str) =
    given (u: Unit) -> t

let item (n: Int) =
    (n
    |> Ashes.Text.fromInt
    |> mk, n)

let box (n: Int) =
    Box(name = "n" + Ashes.Text.fromInt(n), go = n
    |> Ashes.Text.fromInt
    |> mk)

let recursive runPairs (es: List((Unit -> Str, Int))) (acc: Str) =
    match es with
        | [] -> acc
        | (f, i) :: rest -> runPairs(rest)(acc + f(Unit) + "=" + Ashes.Text.fromInt(i) + ",")

let recursive runBoxes (es: List(Box)) (acc: Str) =
    match es with
        | [] -> acc
        | Box { name = m, go = f } :: rest -> runBoxes(rest)(acc + m + "=" + f(Unit) + ",")

let recursive append (xs: List((Unit -> Str, Int))) (ys: List((Unit -> Str, Int))) =
    match xs with
        | [] -> ys
        | x :: rest -> x :: append(rest)(ys)

let recursive keepOver (k: Int) (xs: List((Unit -> Str, Int))) =
    match xs with
        | [] -> []
        | (f, i) :: rest ->
            if i > k
            then (f, i) :: keepOver(k)(rest)
            else keepOver(k)(rest)

let recursive joinNext (xs: List((Unit -> Str, Int))) =
    match xs with
        | [] -> []
        | (f, i) :: rest ->
            match rest with
                | [] -> (f, i) :: []
                | (g, j) :: _ ->
                    (given (u: Unit) -> f(u) + "/" + g(u), i + j) :: joinNext(rest)

let recursive shout (xs: List(Box)) =
    match xs with
        | [] -> []
        | Box { name = m, go = f } :: rest ->
            Box(name = m, go = given (u: Unit) -> f(u) + "!") :: shout(rest)

let recursive joinNextBox (xs: List(Box)) =
    match xs with
        | [] -> []
        | Box { name = m, go = f } :: rest ->
            match rest with
                | [] -> Box(name = m, go = f) :: []
                | Box { name = o, go = g } :: _ ->
                    Box(name = m + o, go = given (u: Unit) -> f(u) + "/" + g(u)) :: joinNextBox(rest)

let pairs (n: Int) =
    item(n) :: item(n + 3) :: []
    |> keepOver(n)
    |> append(joinNext(item(n) :: item(n + 1) :: item(n + 2) :: []))

let boxes (n: Int) =
    box(n) :: box(n + 1) :: []
    |> shout
    |> joinNextBox

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(runPairs(pairs(i % 5))("")) + Ashes.Text.length(runBoxes(boxes(i % 5))("")))

let p = pairs(3)

let b = boxes(3)

let k = noise(1000)

Ashes.IO.print(runPairs(p)("") + " " + runBoxes(b)("") + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(loop(50)(0)) + usedThunk(0))
