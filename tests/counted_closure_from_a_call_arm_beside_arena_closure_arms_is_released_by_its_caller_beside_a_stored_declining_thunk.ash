// expect: e1232a123 470725used!
// A match or an if picks the closure a call returned, a closure over a matched part and a closure
// parameter, or one capturing nothing; it is called in a loop and after 1,000 further allocations.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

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

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let mixed (g: Str -> Str) (k: Int) (xs: List(Str)) =
    match hold(xs) with
        | [] ->
            given (u: Unit) -> "e"
        | x :: [] -> mk(k)
        | x :: rest ->
            given (u: Unit) ->
                rest
                |> headOr(x)
                |> g

let outer (g: Str -> Str) (k: Int) (xs: List(Str)) =
    if k % 3 == 0
    then
        given (u: Unit) -> "o"
    else
        if k % 3 == 1
        then over(g)(xs)
        else mk(k)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + first([]
        |> build(i % 4)
        |> mixed(given (s: Str) -> s + "l")(i % 5)) + first([]
        |> build(i % 4)
        |> outer(thunk(given (s: Str) -> s + "?")("t"))(i)))

let m0 =
    mixed(given (s: Str) -> s + "a")(3)([])

let m1 =
    []
    |> build(1)
    |> mixed(given (s: Str) -> s + "a")(3)

let m2 =
    []
    |> build(2)
    |> mixed(given (s: Str) -> s + "a")(3)

let z = noise(1000)

Ashes.IO.print(m0(Unit) + m1(Unit) + m2(Unit) + m1(Unit) + " " + Ashes.Text.fromInt(z + loop(1000)(0)) + usedThunk(0))
