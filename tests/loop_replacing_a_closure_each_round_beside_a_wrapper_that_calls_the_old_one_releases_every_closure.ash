// expect: used! x1x11 x1.x1.1007 x1.xn.1007 x1.xn.1007 x1x11005 x1.x1.1007 x1.xn.1007 x1.xn.1007 x1.xn.1
// A loop hands on a new closure each round beside a wrapper closure that calls the round's old
// one: the new closure is the result of a call over a list the loop's caller keeps, or a literal
// capturing nothing. The wrapper stays in the arena, so the loop neither resets its arena nor
// normalizes its successors, and the reference the closure parameter's slot held was lost at
// every back edge, the loop's entry reference included. The old closure is released at the back
// edge when no successor can borrow it and kept until the loop returns otherwise; a wrapper that
// is the loop's result takes the closures it calls with it. The list is 5 or 500 long, so the
// wrapper holds an arena copy of the closure or the closure itself. Loops of 0, 1, 2 and 1,000
// rounds; the returned wrappers are kept in a list and called after 1,000 further allocations.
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

let recursive wrapText (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w("x")
    else
        let next = mk(xs)
        in
            wrapText(i - 1)(next)(given (u) -> a(u) + ".")(xs)

let recursive wrapKept (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w
    else
        let next = mk(xs)
        in
            wrapKept(i - 1)(next)(given (u) -> a(u) + ".")(xs)

let recursive plainText (i: Int) (a: Str -> Str) (w: Str -> Str) =
    if i <= 0
    then w("x")
    else
        let next =
            given (k) -> k + "n"
        in
            plainText(i - 1)(next)(given (u) -> a(u) + ".")

let recursive plainKept (i: Int) (a: Str -> Str) (w: Str -> Str) =
    if i <= 0
    then w
    else
        let next =
            given (k) -> k + "n"
        in
            plainKept(i - 1)(next)(given (u) -> a(u) + ".")

let keptOf big (n: Int) =
    [wrapKept(n)(mk(big))(mk(big))(big), big
    |> mk
    |> plainKept(n)(mk(big))]

let row (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let kept = keptOf(big)(n)
        in
            let churn =
                []
                |> build(1000)
                |> Ashes.Collection.List.length
            in
                wrapText(n)(mk(big))(mk(big))(big) + plainText(n)(mk(big))(mk(big)) + Ashes.Text.fromInt(runAll(churn)(kept) + headLen(big)))

let textRow (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        wrapText(n)(mk(big))(mk(big))(big) + plainText(n)(mk(big))(mk(big)) + Ashes.Text.fromInt(headLen(big)))

Ashes.IO.print(usedThunk(0) + " " + textRow(5)(0) + " " + row(5)(1) + " " + row(5)(2) + " " + row(5)(1000) + " " + row(500)(0) + " " + row(500)(1) + " " + row(500)(2) + " " + row(500)(1000) + " " + textRow(5)(50000))
