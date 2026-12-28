// expect: 21,22,22i1,22i12,22i123,2l11l1,2l1212l12,2l123123l123,"2"c1,"2"c12,"2"c123,2t1,2t12,2t123, 2893 4600used!
// A function returns the closure another function handed over, over a string, a list or a closure of
// its own. The closure holds its own reference to them, so the function gives its one up; a closure
// that may only borrow the value keeps it. Each is called again after 1,000 further allocations.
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

let further (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("t")
    in
        []
        |> build(n + 3)
        |> over(given (s: Str) -> s + tag))

let constrained (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("c")
    in
        let g x = Ashes.Trait.Show.show(x) + tag
        in
            []
            |> build(n + 3)
            |> over(g))

let viaList (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("l")
    in
        let tags = tag :: build(n)([])
        in
            []
            |> build(n + 3)
            |> over(given (s: Str) -> joinAll(s)(tags) + tag))

let viaInner (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("i")
    in
        let inner =
            []
            |> build(n + 1)
            |> over(given (s: Str) -> s + tag)
        in
            []
            |> build(n + 3)
            |> over(given (s: Str) -> s + inner(Unit)))

let unused (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("u")
    in
        []
        |> build(Ashes.Text.length(tag))
        |> over(given (s: Str) -> s + Ashes.Text.fromInt(n)))

let recursive keep make (i: Int) (fs: List(Unit -> Str)) =
    if i <= 0
    then fs
    else keep(make)(i - 1)(make(i % 4) :: fs)

let recursive runAll (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> runAll(rest)(acc + f(Unit) + ",")

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + first(further(i % 4)) + first(constrained(i % 4)) + first(viaList(i % 4)) + first(viaInner(i % 4)) + first(unused(i % 4)))

let fs =
    []
    |> keep(further)(3)
    |> keep(constrained)(3)
    |> keep(viaList)(3)
    |> keep(viaInner)(3)
    |> keep(unused)(2)

let k = noise(1000)

Ashes.IO.print(runAll(fs)("") + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(loop(200)(0)) + usedThunk(0))
