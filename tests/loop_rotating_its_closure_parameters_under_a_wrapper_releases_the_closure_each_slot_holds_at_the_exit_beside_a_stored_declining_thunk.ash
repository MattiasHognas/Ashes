// expect: used! 14 14 rounds=7000
// Beside a stored declining thunk a loop moves its closure parameters one position on at every
// step (`turn(i - 1)(b)(c)(next)(given (u) -> a(u) + c(u))`) under a wrapper that stays in the
// arena. A position filled from another parameter was taken as holding a chain, so the wrapper
// stored that parameter bare, and the exit kept the closure a counted position held: a closure with
// the list it captures on every call, also when the loop ran no step at all. Loops of 0, 1, 2 and
// 1,000 steps, one closure in three positions, and the results kept in a list and called after
// 1,000 further allocations.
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

let recursive turnOut (i: Int) (a: Str -> Str) (b: Str -> Str) (c: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w
    else
        let next = mk(xs)
        in
            turnOut(i - 1)(b)(c)(next)(given (u) -> a(u) + c(u))(xs)

let direct (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let f =
            turnOut(n)(mk(big))(mk("z" :: big))(mk("zz" :: big))(mk(big))(big)
        in
            "d"
            |> f
            |> Ashes.Text.byteLength)

let shared (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let a = mk(big)
        in
            let f =
                turnOut(n)(a)(a)(a)(mk(big))(big)
            in
                "s"
                |> f
                |> Ashes.Text.byteLength)

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else rounds(i - 1)(acc + direct(5)(i % 4) + shared(5)(i % 4))

let kept (size: Int) =
    (let big = build(size)([])
    in
        let fs =
            [turnOut(0)(mk(big))(mk("z" :: big))(mk("zz" :: big))(mk(big))(big), turnOut(1)(mk(big))(mk("z" :: big))(mk("zz" :: big))(mk(big))(big), turnOut(2)(mk(big))(mk("z" :: big))(mk("zz" :: big))(mk(big))(big), turnOut(1000)(mk(big))(mk("z" :: big))(mk("zz" :: big))(mk(big))(big)]
        in
            let z = noise(1000)([])
            in Ashes.Text.fromInt(runAll(0)(fs) + z - 1000))

Ashes.IO.print(usedThunk(0) + " " + kept(5) + " " + kept(0) + " rounds=" + Ashes.Text.fromInt(rounds(1000)(0)))
