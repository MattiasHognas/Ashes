// expect: used! 2014 2014 rounds=4000
// Beside a stored declining thunk a loop's closure parameter is held counted while the closure the
// loop builds for its next step captures the parameter's arena copy. The exit took that closure as
// reading the parameter and kept a parameter the function alone held: a closure with the list it
// captures on every call. Loops of 0, 1, 2 and 1,000 steps, with the results kept in a list and
// called after 1,000 further allocations.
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

let recursive wrapOut (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w
    else
        let next = mk(xs)
        in
            wrapOut(i - 1)(next)(given (u) -> a(u) + w(u))(xs)

let direct (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let w = mk(big)
        in
            let f =
                wrapOut(n)(mk("z" :: big))(w)(big)
            in
                "d"
                |> f
                |> Ashes.Text.byteLength)

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else rounds(i - 1)(acc + direct(5)(i % 3))

let kept (size: Int) =
    (let big = build(size)([])
    in
        let w = mk(big)
        in
            let fs =
                [wrapOut(0)(mk("z" :: big))(w)(big), wrapOut(1)(mk("z" :: big))(w)(big), wrapOut(2)(mk("z" :: big))(w)(big), wrapOut(1000)(mk("z" :: big))(w)(big)]
            in
                let z = noise(1000)([])
                in Ashes.Text.fromInt(runAll(0)(fs) + z - 1000))

Ashes.IO.print(usedThunk(0) + " " + kept(5) + " " + kept(0) + " rounds=" + Ashes.Text.fromInt(rounds(1000)(0)))
