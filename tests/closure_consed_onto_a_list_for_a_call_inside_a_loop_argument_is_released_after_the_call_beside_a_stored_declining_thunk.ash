// expect: 900 2t1,2t12,2t123,2t,2t1,2t12,2t123,2t,2t1,67 2t1,2t12,2t123,2t,2t1,2t12,2t123,2t,2t1, 2893used!
// A loop's next argument calls a function with a list a closure was just consed onto. The closure is
// released after the call when only the call reads the list, and kept when the call hands the list
// back for the accumulator, whose closures are called after 1,000 further allocations.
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

let twice (g: Str -> Str) (xs: List(Str)) =
    (let r = over(g)(xs)
    in r)

let recursive again (n: Int) (g: Str -> Str) (xs: List(Str)) =
    if n <= 0
    then over(g)(xs)
    else
        again(n - 1)(given (s: Str) -> g(s) + Ashes.Text.fromInt(n))(xs)

let tagged (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("t")
    in
        []
        |> build(n + 3)
        |> over(given (s: Str) -> s + tag))

let nested (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("n")
    in
        let inner =
            given (s: Str) -> s + tag
        in
            []
            |> build(n + 3)
            |> twice(given (s: Str) -> inner(s) + tag))

let shared (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("s")
    in
        let f =
            []
            |> build(n + 1)
            |> over(given (s: Str) -> s + tag)
        in
            let k =
                Ashes.Text.length(f(Unit)) + Ashes.Text.length(tag)
            in
                if k > 5
                then f
                else
                    over(given (s: Str) -> tag + s)([]))

let either (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("h")
    in
        let g =
            if n % 2 == 0
            then
                given (s: Str) -> s + tag
            else
                given (s: Str) -> s + "#"
        in
            []
            |> build(n + 3)
            |> over(g))

let deep (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("d")
    in
        []
        |> build(n + 2)
        |> again(n)(given (s: Str) -> s + tag))

let pair (n: Int) =
    (let tag =
        []
        |> build(n)
        |> joinAll("p")
    in
        let f =
            []
            |> build(n + 1)
            |> over(given (s: Str) -> s + tag)
        in (f, tag))

let recursive runAll (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> runAll(rest)(acc + f(Unit) + ",")

let same (fs: List(Unit -> Str)) = fs

let recursive viaSame (i: Int) (fs: List(Unit -> Str)) =
    if i <= 0
    then fs
    else
        tagged(i % 4) :: fs
        |> same
        |> viaSame(i - 1)

let recursive viaPair (i: Int) (p: (List(Unit -> Str), Int)) =
    if i <= 0
    then p
    else
        match p with
            | (fs, n) ->
                viaPair(i - 1)((same(tagged(i % 4) :: fs), n + Ashes.Text.length(runAll(tagged(i % 3) :: either(i % 4) :: [])(""))))

let recursive count (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        count(i - 1)(acc + Ashes.Text.length(runAll(tagged(i % 4) :: [])("")))

let a = viaSame(9)([])

let c = viaPair(9)(([], 0))

let k = noise(1000)

let pairText =
    match c with
        | (fs, n) -> runAll(fs)("") + Ashes.Text.fromInt(n)

Ashes.IO.print(Ashes.Text.fromInt(count(200)(0)) + " " + pairText + " " + runAll(a)("") + " " + Ashes.Text.fromInt(k) + usedThunk(0))
