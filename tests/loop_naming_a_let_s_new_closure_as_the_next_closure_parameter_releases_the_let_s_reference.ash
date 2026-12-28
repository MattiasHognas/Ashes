// expect: used! k1e1a1b1 k1e1a1b1 k1e1a1b1 k1e1a1b1 k1e1a1b1 k1e1a1b1 1010 k1e1a1b1 k1e1a1b1 k1e1a1b1 k1e1a1b1 k1e1a1b1 k1e1a1b1 1010
// A loop binds a new counted closure in a let and names it as the next value of a closure
// parameter that stays an arena-kept word with a reference of its own beside it: on some rounds,
// on every round, and in either of two positions or both. The parameter's slot takes its own
// reference at the back edge and the let releases its own there. Lists of 5 and 500 elements; 0,
// 1, 2, 3, 1,000 and 50,000 rounds; results kept in a list are called after 1,000 further
// allocations.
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

let recursive handOn (i: Int) (f: Str -> Str) xs =
    if i <= 0
    then f
    else
        let next = mk(Ashes.Text.fromInt(i) :: xs)
        in
            if i % 2 == 0
            then handOn(i - 1)(next)(xs)
            else handOn(i - 1)(f)(xs)

let recursive handOnEvery (i: Int) (f: Str -> Str) xs =
    if i <= 0
    then f("e")
    else
        let next = mk(Ashes.Text.fromInt(i) :: xs)
        in handOnEvery(i - 1)(next)(xs)

let recursive handOnTwo (i: Int) (f: Str -> Str) (g: Str -> Str) xs =
    if i <= 0
    then f("a") + g("b")
    else
        let next = mk(Ashes.Text.fromInt(i) :: xs)
        in
            if i % 3 == 0
            then handOnTwo(i - 1)(next)(f)(xs)
            else
                if i % 3 == 1
                then handOnTwo(i - 1)(g)(next)(xs)
                else handOnTwo(i - 1)(next)(next)(xs)

let atOnce (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        handOn(n)(mk(big))(big)("k") + handOnEvery(n)(mk(big))(big) + handOnTwo(n)(mk(big))(mk("z" :: big))(big))

let made (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        handOn(n)(mk(big))(big))

let kept (size: Int) =
    (let fs = [made(size)(0), made(size)(1), made(size)(2), made(size)(3), made(size)(1000)]
    in
        let z = noise(1000)([])
        in Ashes.Text.fromInt(runAll(0)(fs) + z))

let rows (size: Int) = atOnce(size)(0) + " " + atOnce(size)(1) + " " + atOnce(size)(2) + " " + atOnce(size)(3) + " " + atOnce(size)(1000) + " " + atOnce(size)(50000) + " " + kept(size)

Ashes.IO.print(usedThunk(0) + " " + rows(5) + " " + rows(500))
