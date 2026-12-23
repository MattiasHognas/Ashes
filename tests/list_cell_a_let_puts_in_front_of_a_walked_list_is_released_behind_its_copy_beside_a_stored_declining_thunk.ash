// expect: 10,8, x6c,x5c, xa3b,a3b,xa3b,xa22b,a22b,xa22b,xa1b,a1b,xa1b, a3a3b,a3b,a22b,a1a1b,a1b, la22b a1b,a22b,a3b, 2893 8755used!
// A loop puts one element in front of each list it walks, binds the new list with a let and conses
// it onto its accumulator once or twice, beside the walked list itself, hands it on as its
// parameter, or only reads it. The walked lists are shared by every call and read at the end.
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

let words (n: Int) = "a" + Ashes.Text.fromInt(n) :: "b" :: []

let nums (n: Int) = n :: n + 1 :: []

let calls (n: Int) =
    mk(Ashes.Text.fromInt(n)) :: mk("c") :: []

let recursive showWords (es: List(List(Str))) (acc: Str) =
    match es with
        | [] -> acc
        | e :: rest -> showWords(rest)(acc + joinAll("")(e) + ",")

let recursive sum (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + x)

let recursive showNums (es: List(List(Int))) (acc: Str) =
    match es with
        | [] -> acc
        | e :: rest ->
            showNums(rest)(acc + Ashes.Text.fromInt(sum(e)(0)) + ",")

let recursive runFs (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> runFs(rest)(acc + f(Unit))

let recursive showCalls (es: List(List(Unit -> Str))) (acc: Str) =
    match es with
        | [] -> acc
        | e :: rest -> showCalls(rest)(acc + runFs(e)("") + ",")

let recursive revNums (xs: List(List(Int))) (acc: List(List(Int))) =
    match xs with
        | [] -> acc
        | e :: rest ->
            let y = 1 :: e
            in revNums(rest)(y :: acc)

let recursive revCalls (xs: List(List(Unit -> Str))) (acc: List(List(Unit -> Str))) =
    match xs with
        | [] -> acc
        | e :: rest ->
            let y = mk("x") :: e
            in revCalls(rest)(y :: acc)

let recursive twice (xs: List(List(Str))) (acc: List(List(Str))) =
    match xs with
        | [] -> acc
        | e :: rest ->
            let y = "x" :: e
            in twice(rest)(y :: e :: y :: acc)

let recursive heads (xs: List(List(Str))) (acc: List(List(Str))) =
    match xs with
        | [] -> acc
        | [] :: rest -> heads(rest)(acc)
        | (s :: e) :: rest ->
            let y = s :: s :: e
            in
                let z = s :: e
                in
                    if Ashes.Text.length(s) > 2
                    then heads(rest)(z :: acc)
                    else heads(rest)(y :: z :: acc)

let recursive longest (xs: List(List(Str))) (best: List(Str)) =
    match xs with
        | [] -> best
        | e :: rest ->
            let y = "l" :: e
            in
                if Ashes.Text.length(joinAll("")(y)) > Ashes.Text.length(joinAll("")(best))
                then longest(rest)(y)
                else longest(rest)(best)

let ws = words(1) :: words(22) :: words(3) :: []

let show (n: Int) =
    showNums(revNums(nums(n) :: nums(2) :: [])([]))("") + showCalls(revCalls(calls(n) :: calls(2) :: [])([]))("") + showWords(twice(ws)([]))("") + showWords(heads(ws)([]))("") + joinAll("")(longest(ws)([]))

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(show(i % 9)))

let a = revNums(nums(3) :: nums(4) :: [])([])

let b = revCalls(calls(5) :: calls(6) :: [])([])

let c = twice(ws)([])

let d = heads(ws)([])

let n = loop(100)(0)

let k = noise(1000)

Ashes.IO.print(showNums(a)("") + " " + showCalls(b)("") + " " + showWords(c)("") + " " + showWords(d)("") + " " + joinAll("")(longest(ws)([])) + " " + showWords(ws)("") + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(n) + usedThunk(0))
