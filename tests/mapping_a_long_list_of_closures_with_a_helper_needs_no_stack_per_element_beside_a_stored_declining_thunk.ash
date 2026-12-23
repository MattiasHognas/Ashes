// expect: 1,2,3,4,5,6,7,8,9,10!,11!, 1!,2!,-,4!,5!, 123719 2893 15675used!
// A helper maps the elements of a list of closures, or of Some(closure): a new closure around the
// old one, the element itself, or one or the other. Lists of 10,000 elements are mapped on an
// ordinary stack; short fresh ones a hundred times, the list read again beside its mapped copy.
// Beside a stored declining thunk the closures are not counted and the maps recurse: the lists are
// shorter than in the test without one.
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

let recursive items (n: Int) (acc: List(Unit -> Str)) =
    if n <= 0
    then acc
    else
        items(n - 1)(mk(Ashes.Text.fromInt(n)) :: acc)

let recursive somes (n: Int) (acc: List(Maybe(Unit -> Str))) =
    if n <= 0
    then acc
    else
        somes(n - 1)((if n % 3 == 0
        then None
        else
            n
            |> Ashes.Text.fromInt
            |> mk
            |> Some) :: acc)

let loud (f: Unit -> Str) =
    given (u: Unit) -> f(u) + "!"

let same (f: Unit -> Str) = f

let either (f: Unit -> Str) =
    if Ashes.Text.length(f(Unit)) == 1
    then f
    else loud(f)

let loudSome (e: Maybe(Unit -> Str)) =
    match e with
        | Some(f) ->
            f
            |> loud
            |> Some
        | None -> None

let sameSome (e: Maybe(Unit -> Str)) = e

let recursive mapLoud (xs: List(Unit -> Str)) =
    match xs with
        | [] -> []
        | e :: rest -> loud(e) :: mapLoud(rest)

let recursive mapSame (xs: List(Unit -> Str)) =
    match xs with
        | [] -> []
        | e :: rest -> same(e) :: mapSame(rest)

let recursive mapEither (xs: List(Unit -> Str)) =
    match xs with
        | [] -> []
        | e :: rest -> either(e) :: mapEither(rest)

let recursive mapSome (xs: List(Maybe(Unit -> Str))) =
    match xs with
        | [] -> []
        | e :: rest -> loudSome(e) :: mapSome(rest)

let recursive mapSameSome (xs: List(Maybe(Unit -> Str))) =
    match xs with
        | [] -> []
        | e :: rest -> sameSome(e) :: mapSameSome(rest)

let recursive mapWith (up: (Unit -> Str) -> Unit -> Str) (xs: List(Unit -> Str)) =
    match xs with
        | [] -> []
        | e :: rest -> up(e) :: mapWith(up)(rest)

let recursive show (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> show(rest)(acc + f(Unit) + ",")

let recursive showSome (fs: List(Maybe(Unit -> Str))) (acc: Str) =
    match fs with
        | [] -> acc
        | Some(f) :: rest -> showSome(rest)(acc + f(Unit) + ",")
        | None :: rest -> showSome(rest)(acc + "-,")

let recursive total (fs: List(Unit -> Str)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            total(rest)(acc + Ashes.Text.length(f(Unit)))

let recursive totalSome (fs: List(Maybe(Unit -> Str))) (acc: Int) =
    match fs with
        | [] -> acc
        | Some(f) :: rest ->
            totalSome(rest)(acc + Ashes.Text.length(f(Unit)))
        | None :: rest -> totalSome(rest)(acc + 1)

let small (n: Int) =
    (let xs = items(n)([])
    in
        let ys = mapEither(xs)
        in
            show(mapLoud(xs))("") + show(mapSame(ys))("") + show(mapWith(either)(xs))("") + show(mapWith(same)(ys))("") + show(xs)("") + showSome([]
            |> somes(n)
            |> mapSome)("") + showSome([]
            |> somes(n)
            |> mapSameSome)(""))

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(small(8 + i % 4)))

let kept =
    []
    |> items(11)
    |> mapEither
    |> mapSame

let keptSome =
    []
    |> somes(5)
    |> mapSome
    |> mapSameSome

let long =
    total([]
    |> items(10000)
    |> mapLoud)(0) + total([]
    |> items(10000)
    |> mapSame)(0) + totalSome([]
    |> somes(10000)
    |> mapSome)(0)

let n = loop(100)(0)

let k = noise(1000)

Ashes.IO.print(show(kept)("") + " " + showSome(keptSome)("") + " " + Ashes.Text.fromInt(long) + " " + Ashes.Text.fromInt(k) + " " + Ashes.Text.fromInt(n) + usedThunk(0))
