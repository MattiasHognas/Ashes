// expect: used! a1b1za1b1ya1b1xa17w1 a1b1za1b1ya1b1xa17w1 1 20 39 19001 1 20 39 19001 1038
// A closure capturing a pair of closures, each over one new cell on a list their maker keeps. The
// pair is built from two lets, from one let twice, straight from the two calls, and beside a
// number. A short shared list is copied into the arena with the closure; a long one is not, and the
// closure the pair then stores as it is has its reference released with the capturing closure, at
// the return of the function that made it or by the caller it was handed to. Loops of 0, 1, 2 and
// 1,000 capturing closures keep them all in a list, called again after 1,000 further allocations.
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

let cap1 (p: (Str -> Str, Int)) =
    given (k: Str) ->
        (match p with
            | (x, n) -> x("a") + Ashes.Text.fromInt(n)) + k

let two xs =
    (let a = mk(xs)
    in
        let b = mk(xs)
        in cap((a, b)))

let same xs =
    (let a = mk(xs)
    in cap((a, a)))

let direct xs = cap((mk(xs), mk(xs)))

let withNumber xs =
    (let a = mk(xs)
    in cap1((a, 7)))

let recursive keepWith make xs i acc =
    if i <= 0
    then acc
    else keepWith(make)(xs)(i - 1)(make(xs) :: acc)

let recursive keepTwo xs i acc =
    if i <= 0
    then acc
    else keepTwo(xs)(i - 1)(two(xs) :: acc)

let recursive keepDirect xs i acc =
    if i <= 0
    then acc
    else keepDirect(xs)(i - 1)(direct(xs) :: acc)

let recursive keepNumber xs i acc =
    if i <= 0
    then acc
    else keepNumber(xs)(i - 1)(withNumber(xs) :: acc)

let once size =
    (let big = build(size)([])
    in
        two(big)("z") + same(big)("y") + direct(big)("x") + withNumber(big)("w") + Ashes.Text.fromInt(headLen(big)))

let go size n =
    (let big = build(size)([])
    in
        runAll(0)(keepTwo(big)(n)([])) + runAll(0)(keepDirect(big)(n)([])) + runAll(0)(keepNumber(big)(n)([])) + runAll(0)(keepWith(same)(big)(n)([])) + headLen(big))

let row size =
    Ashes.Text.fromInt(go(size)(0)) + " " + Ashes.Text.fromInt(go(size)(1)) + " " + Ashes.Text.fromInt(go(size)(2)) + " " + Ashes.Text.fromInt(go(size)(1000))

let long = build(300)([])

let heldLong = keepTwo(long)(3)([])

let heldDirect = keepDirect(long)(2)([])

let heldShort =
    keepNumber(build(3)([]))(3)([])

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(0) + " " + once(3) + " " + once(300) + " " + row(3) + " " + row(300) + " " + Ashes.Text.fromInt(runAll(churn)(heldLong) + runAll(0)(heldDirect) + runAll(0)(heldShort) + headLen(long)))
