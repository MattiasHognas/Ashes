// expect: used! k1e1 k1.e1. k1.e1. k1.e1. k1.e1. k1.e1. 1014 k1e1 k1.e1. k1.e1. k1.e1. k1.e1. k1.e1. 1014
// A loop binds a new counted closure in a let and hands the next round a wrapper closure over it
// that stays in the arena: beside rounds that name the let's closure itself or hand the parameter
// on, and on every round. The wrapper holds the closure with a reference of its own that the loop
// keeps until it returns, so the let releases its own at the back edge and a closure the wrapper
// replaces is released with it. Lists of 5 and 500 elements; 0, 1, 2, 3, 1,000 and 50,000 rounds;
// results kept in a list are called after 1,000 further allocations.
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

let recursive noise (i: Int) acc =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive wrapLet (i: Int) (f: Str -> Str) xs =
    if i <= 0
    then f
    else
        let next = mk(xs)
        in
            if i % 3 == 0
            then wrapLet(i - 1)(next)(xs)
            else
                if i % 3 == 1
                then
                    wrapLet(i - 1)(given (k: Str) -> next(k) + ".")(xs)
                else wrapLet(i - 1)(f)(xs)

let recursive wrapEvery (i: Int) (f: Str -> Str) xs =
    if i <= 0
    then f("e")
    else
        let next = mk(xs)
        in
            wrapEvery(i - 1)(given (k: Str) -> next(k) + ".")(xs)

let atOnce (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        wrapLet(n)(mk(big))(big)("k") + wrapEvery(n)(mk(big))(big))

let made (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        wrapLet(n)(mk(big))(big))

let kept (size: Int) =
    (let fs = [made(size)(0), made(size)(1), made(size)(2), made(size)(3), made(size)(1000)]
    in
        let z = noise(1000)([])
        in Ashes.Text.fromInt(runAll(0)(fs) + z))

let rows (size: Int) = atOnce(size)(0) + " " + atOnce(size)(1) + " " + atOnce(size)(2) + " " + atOnce(size)(3) + " " + atOnce(size)(1000) + " " + atOnce(size)(50000) + " " + kept(size)

Ashes.IO.print(usedThunk(0) + " " + rows(5) + " " + rows(500))
