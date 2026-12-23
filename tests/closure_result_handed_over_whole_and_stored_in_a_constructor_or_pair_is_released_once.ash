// expect: used! 0/0 13/3 26/6 13000/3000 1009 a1b1k
// A function elsewhere in the program returns a closure capturing a pair of closures, so every call
// returning a closure asks for it whole. A call's closure is then stored in Some, in a pair beside
// a number, in a pair matched at once, and twice in a pair: the constructor or the pair holds the
// one reference the callee handed over, and it is released once. Loops of 0, 1, 2 and 1,000 calls
// over a long list, results kept in a list and read after 1,000 further allocations.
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

let headLen xs =
    match xs with
        | x :: _ -> Ashes.Text.byteLength(x)
        | [] -> 0

let push x xs = x :: xs

let mk (xs: List(Str)) =
    (let ys = push("q")(xs)
    in
        given (k: Str) ->
            k + Ashes.Text.fromInt(headLen(ys)))

let recursive runAll (acc: Int) (fs: List(Str -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest ->
            runAll(acc + Ashes.Text.byteLength(f("/")))(rest)

let retl (g: Str -> Str) = [g]

let run2 p =
    match p with
        | (x, y) -> x("a") + y("b")

let cap (p: (Str -> Str, Str -> Str)) =
    given (k: Str) -> run2(p) + k

let two xs =
    (let a = mk(xs)
    in
        let b = mk(xs)
        in cap((a, b)))

let wrap xs =
    xs
    |> mk
    |> Some

let inSome xs =
    match wrap(xs) with
        | Some(f) ->
            "/"
            |> f
            |> Ashes.Text.byteLength
        | None -> 0

let pair xs = (mk(xs), 1)

let use p =
    match p with
        | (f, n) ->
            Ashes.Text.byteLength(f("/")) + n

let inPair xs =
    xs
    |> pair
    |> use

let matched xs =
    match (mk(xs), 2) with
        | (f, n) ->
            Ashes.Text.byteLength(f("/")) + n

let both xs = (mk(xs), mk("z" :: xs))

let inBoth xs =
    match both(xs) with
        | (f, g) -> Ashes.Text.byteLength(f("/") + g("-"))

let recursive loop xs (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else loop(xs)(i - 1)(acc + inSome(xs) + inPair(xs) + matched(xs) + inBoth(xs))

let recursive keepPairs xs (i: Int) acc =
    if i <= 0
    then acc
    else keepPairs(xs)(i - 1)(pair(xs) :: acc)

let recursive sum ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> sum(rest)(acc + use(p))

let long = build(300)([])

let row (n: Int) =
    Ashes.Text.fromInt(loop(long)(n)(0)) + "/" + Ashes.Text.fromInt(sum(keepPairs(long)(n)([]))(0))

let held = keepPairs(long)(3)([])

let heldTwo = two(long)

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(0) + " " + row(0) + " " + row(1) + " " + row(2) + " " + row(1000) + " " + Ashes.Text.fromInt(sum(held)(churn)) + " " + heldTwo("k"))
