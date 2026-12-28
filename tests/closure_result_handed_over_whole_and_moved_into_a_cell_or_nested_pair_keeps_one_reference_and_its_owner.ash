// expect: used! 0/0 16/14 32/28 16000/14000 1033 a1b1k
// A function elsewhere in the program returns a closure capturing a pair of closures, so every call
// returning a closure asks for it whole. A call's closure is then moved into a list cell, into a
// pair nested in a pair, and, borrowing a counted list its maker built, into a pair and into Some:
// the holder has the one reference, and the owner of the borrowed list reaches the caller with it.
// Loops of 0, 1, 2 and 1,000 calls; results kept in lists and read after 1,000 further allocations.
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

let size (s: Str) = Ashes.Text.byteLength(s)

let mkOwned (n: Int) =
    (let ys = build(n + 2)([])
    in
        given (k: Str) -> k + Ashes.Text.fromInt(headLen(ys) + Ashes.Collection.List.length(ys)))

let inCell xs = mk(xs) :: []

let inNested xs = ((mk(xs), 3), 4)

let ownedPair (n: Int) = (mkOwned(n), 1)

let ownedSome (n: Int) =
    n
    |> mkOwned
    |> Some

let useCell fs =
    match fs with
        | f :: _ ->
            "/"
            |> f
            |> size
        | [] -> 0

let useNested p =
    match p with
        | ((f, a), b) ->
            size(f("/")) + a + b

let usePair p =
    match p with
        | (f, n) ->
            size(f("/")) + n

let useSome o =
    match o with
        | Some(f) ->
            "/"
            |> f
            |> size
        | None -> 0

let once xs (i: Int) =
    useCell(inCell(xs)) + useNested(inNested(xs)) + usePair(ownedPair(i % 3)) + useSome(ownedSome(i % 3))

let recursive loop xs (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else loop(xs)(i - 1)(acc + once(xs)(i))

let recursive keepNested xs (i: Int) acc =
    if i <= 0
    then acc
    else keepNested(xs)(i - 1)(inNested(xs) :: acc)

let recursive keepOwned (i: Int) acc =
    if i <= 0
    then acc
    else keepOwned(i - 1)(ownedPair(i % 3) :: acc)

let recursive keepCells xs (i: Int) acc =
    if i <= 0
    then acc
    else keepCells(xs)(i - 1)(inCell(xs) :: acc)

let recursive sumNested ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> sumNested(rest)(acc + useNested(p))

let recursive sumOwned ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> sumOwned(rest)(acc + usePair(p))

let recursive sumCells cs (acc: Int) =
    match cs with
        | [] -> acc
        | c :: rest -> sumCells(rest)(acc + useCell(c))

let long = build(300)([])

let row (n: Int) =
    Ashes.Text.fromInt(loop(long)(n)(0)) + "/" + Ashes.Text.fromInt(sumNested(keepNested(long)(n)([]))(0) + sumOwned(keepOwned(n)([]))(0) + sumCells(keepCells(long)(n)([]))(0))

let heldNested = keepNested(long)(2)([])

let heldOwned = keepOwned(3)([])

let heldCells = keepCells(long)(3)([])

let heldTwo = two(long)

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(0) + " " + row(0) + " " + row(1) + " " + row(2) + " " + row(1000) + " " + Ashes.Text.fromInt(sumNested(heldNested)(churn) + sumOwned(heldOwned)(0) + sumCells(heldCells)(0)) + " " + heldTwo("k"))
