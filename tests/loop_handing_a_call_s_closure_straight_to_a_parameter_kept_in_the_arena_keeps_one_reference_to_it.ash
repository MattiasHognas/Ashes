// expect: used! x1x1y1z1x1y1z1x1y1z11 x1.x1y1z1!x1y1z1!x1y1z1!1 x1.x1y1z1!x1y1z1!x1y1z1!1 x1.x1y1z1!x1y1z1!x1y1z1!1 x1.x1y1z1!x1y1z1!x1y1z1!1 x1x1y1z1x1y1z1x1y1z11 x1.x1y1z1!x1y1z1!x1y1z1!1 x1.x1y1z1!x1y1z1!x1y1z1!1 x1.x1y1z1!x1y1z1!x1y1z1!1 x1.x1y1z1!x1y1z1!x1y1z1!1
// A loop hands the closure a call returned to a closure parameter, as the argument itself or
// through a let, beside a wrapper closure that stays in the arena, on its only back edge or on
// one of two. The closure comes with one reference: a parameter kept in the arena takes that one
// for the slot beside it, and a parameter with a counted slot leaves it to the slot. A second
// retain was released by no one, one closure a round. Lists of 5 and 500 elements; 0, 1, 2, 1,000
// and 50,000 rounds.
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

let recursive straight (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w("x")
    else
        straight(i - 1)(mk(xs))(given (u) -> a(u) + ".")(xs)

let recursive shifted (i: Int) (a: Str -> Str) (b: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then a("x") + b("y") + w("z")
    else
        shifted(i - 1)(mk(xs))(a)(given (u) -> b(u) + "!")(xs)

let recursive twoEdges (i: Int) (a: Str -> Str) (b: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then a("x") + b("y") + w("z")
    else
        if i % 2 == 0
        then
            twoEdges(i - 1)(b)(a)(given (u) -> a(u) + ".")(xs)
        else
            twoEdges(i - 1)(mk(xs))(a)(given (u) -> b(u) + "!")(xs)

let recursive namedOnOneEdge (i: Int) (a: Str -> Str) (b: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then a("x") + b("y") + w("z")
    else
        if i % 2 == 0
        then namedOnOneEdge(i - 1)(a)(b)(w)(xs)
        else
            let next = mk(xs)
            in
                namedOnOneEdge(i - 1)(next)(a)(given (u) -> b(u) + "!")(xs)

let row (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        straight(n)(mk(big))(mk(big))(big) + shifted(n)(mk(big))(mk("z" :: big))(mk(big))(big) + twoEdges(n)(mk(big))(mk("z" :: big))(mk(big))(big) + namedOnOneEdge(n)(mk(big))(mk("z" :: big))(mk(big))(big) + Ashes.Text.fromInt(headLen(big)))

let rows (size: Int) = row(size)(0) + " " + row(size)(1) + " " + row(size)(2) + " " + row(size)(1000) + " " + row(size)(50000)

Ashes.IO.print(usedThunk(0) + " " + rows(5) + " " + rows(500))
