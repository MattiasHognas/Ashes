// expect: used! x1y1z1x1y1v1z1x1y1z11 x1y1z1.x1y1v1z1.x1y1z1.1 x1y1z1.x1y1v1z1.x1y1z1.1 x1y1z1.x1y1v1z1.x1y1z1.1 x1y1z1.x1y1v1z1.x1y1z1.1 | x1y1z1x1y1v1z1x1y1z11 x1y1z1.x1y1v1z1.x1y1z1.1 x1y1z1.x1y1v1z1.x1y1z1.1 x1y1z1.x1y1v1z1.x1y1z1.1 x1y1z1.x1y1v1z1.x1y1z1.1
// A loop swaps two closure parameters, turns three of them with a new closure coming in, or swaps
// with one new closure, each beside a wrapper closure that calls an old one and stays in the
// arena. The loop normalizes nothing at such a back edge: the slot a new counted closure goes
// into releases what it held, or keeps it until the loop returns where the wrapper may still call
// it, and says afterwards whether it owns its closure. Lists of 5 and 500 elements; 0, 1, 2,
// 1,000 and 50,000 rounds.
// The rows run in the two workers of a Parallel.both. A thunk handed to `both` and everything it
// calls is code a worker runs, outside the general ownership contract: the loops here release
// nothing of what the title names (408,088 cells stay at the exit) and must only give the right
// output without counting a value both threads hold. Before such thunks were taken for worker
// code this program ended with no live cell, which was not a worker result.
import Ashes.Task.Parallel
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

let recursive swapBeside (i: Int) (a: Str -> Str) (b: Str -> Str) (w: Str -> Str) =
    if i <= 0
    then a("x") + b("y") + w("z")
    else
        swapBeside(i - 1)(b)(a)(given (u) -> a(u) + ".")

let recursive turnOfThree (i: Int) (a: Str -> Str) (b: Str -> Str) (c: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then a("x") + b("y") + c("v") + w("z")
    else
        let next = mk(xs)
        in
            turnOfThree(i - 1)(b)(c)(next)(given (u) -> a(u) + ".")(xs)

let recursive swapWithFresh (i: Int) (a: Str -> Str) (b: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then a("x") + b("y") + w("z")
    else
        let next = mk(xs)
        in
            swapWithFresh(i - 1)(b)(next)(given (u) -> a(u) + ".")(xs)

let row (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        swapBeside(n)(mk(big))(mk("z" :: big))(mk(big)) + turnOfThree(n)(mk(big))(mk("z" :: big))(mk("zz" :: big))(mk(big))(big) + swapWithFresh(n)(mk(big))(mk("z" :: big))(mk(big))(big) + Ashes.Text.fromInt(headLen(big)))

let rows (size: Int) = row(size)(0) + " " + row(size)(1) + " " + row(size)(2) + " " + row(size)(1000) + " " + row(size)(50000)

let workers =
    match Ashes.Task.Parallel.both(given (_u) -> rows(5))(given (_u) -> rows(500)) with
        | (short, long) -> short + " | " + long

Ashes.IO.print(usedThunk(0) + " " + workers)
