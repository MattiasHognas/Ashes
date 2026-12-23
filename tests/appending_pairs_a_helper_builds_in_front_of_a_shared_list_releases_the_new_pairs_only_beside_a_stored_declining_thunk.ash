// expect: 1!=2,2!=3,7=7,8=8, 7=7,8=8, 2893 4511used!
// Pairs a helper builds are put in front of a list the caller goes on using, or none are and the call
// returns that list itself. The new pairs are released, the shared list is read again after a
// hundred calls and 1,000 further allocations.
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

let up (e: (Unit -> Str, Int)) =
    match e with
        | (f, i) ->
            (given (u: Unit) -> f(u) + "!", i + 1)

let recursive append (xs: List((Unit -> Str, Int))) (ys: List((Unit -> Str, Int))) =
    match xs with
        | [] -> ys
        | e :: rest -> up(e) :: append(rest)(ys)

let recursive insertAt (k: Int) (x: (Unit -> Str, Int)) (xs: List((Unit -> Str, Int))) =
    match xs with
        | [] -> x :: []
        | e :: rest ->
            if k <= 0
            then x :: e :: rest
            else up(e) :: insertAt(k - 1)(x)(rest)

let recursive runPairs (es: List((Unit -> Str, Int))) (acc: Str) =
    match es with
        | [] -> acc
        | (f, i) :: rest -> runPairs(rest)(acc + f(Unit) + "=" + Ashes.Text.fromInt(i) + ",")

let ys = item(7) :: item(8) :: []

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let none = append([])(ys)
        in
            let one = append(item(i % 9) :: [])(ys)
            in
                loop(i - 1)(acc + Ashes.Text.length(runPairs(none)("")) + Ashes.Text.length(runPairs(append(one)(none))("")) + Ashes.Text.length(runPairs(insertAt(1)(item(5))(ys))("")))

let a = append(item(1) :: item(2) :: [])(ys)

let n = loop(100)(0)

let k = noise(1000)

Ashes.IO.print(runPairs(a)("") + " " + runPairs(ys)("") + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(n) + usedThunk(0))
