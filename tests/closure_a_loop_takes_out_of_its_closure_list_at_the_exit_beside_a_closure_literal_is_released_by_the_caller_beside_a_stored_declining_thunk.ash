// expect: used! 0=5 1=8 2=8 100000=23 rounds=6047
// A loop consing closures onto a list parameter and returning, at its exit, the first of them, or a
// closure literal when there is none: the list is released there, the closure taken out of it is
// the caller's, and nothing told the caller, so the closure stayed with all it holds on every call.
// Also with a closure parameter as the other arm, through a function that cannot name the loop, and
// with the closures of 0, 1, 2 and 100,000 iterations kept in a list and called after 1,000 further
// allocations.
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

let recursive walk (xs: List(Str)) (fs: List(Unit -> Str)) =
    match xs with
        | [] ->
            match fs with
                | f :: _ -> f
                | [] ->
                    given (u: Unit) -> "n"
        | x :: rest ->
            walk(rest)((given (u: Unit) -> x + "k") :: fs)

let recursive walkOr (xs: List(Str)) (d: Unit -> Str) (fs: List(Unit -> Str)) =
    match xs with
        | [] ->
            match fs with
                | f :: _ -> f
                | [] -> d
        | x :: rest ->
            walkOr(rest)(d)((given (u: Unit) -> x + "o") :: fs)

let recursive count (i: Int) (fs: List(Unit -> Str)) =
    if i <= 0
    then
        match fs with
            | f :: g :: _ ->
                if i == 0
                then g
                else f
            | f :: _ -> f
            | [] ->
                given (u: Unit) -> "c"
    else
        count(i - 1)((given (u: Unit) -> Ashes.Text.fromInt(i) + "c") :: fs)

let mk (s: Str) =
    given (u: Unit) -> s + "d"

let apply f n =
    f(build(n)([]))([])

let recursive total (fs: List(Unit -> Str)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(f(Unit)))

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength(walk(build(i % 4)([]))([])(Unit)) + Ashes.Text.byteLength(walkOr(build(i % 3)([]))(i
        |> Ashes.Text.fromInt
        |> mk)([])(Unit)) + Ashes.Text.byteLength(apply(walk)(i % 3)(Unit)))

let kept (n: Int) =
    (let fs =
        [walk(build(n)([]))([]), walkOr(build(n)([]))(mk("q"))([]), count(n)([]), apply(walk)(n)]
    in
        let k =
            []
            |> build(1000)
            |> Ashes.Collection.List.length
        in Ashes.Text.fromInt(n) + "=" + Ashes.Text.fromInt(total(fs)(0) + k - 1000))

Ashes.IO.print(usedThunk(0) + " " + kept(0) + " " + kept(1) + " " + kept(2) + " " + kept(100000) + " rounds=" + Ashes.Text.fromInt(rounds(1000)(0)))
