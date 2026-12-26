// expect: used!1600
// Beside a stored declining thunk a loop passes its closure parameters on unchanged and returns one
// of them, or the head of a list of closures it was given, and never looks into its last
// parameter, whose type stays open. The loop holds a reference of its own to each closure
// parameter once it went round, and hands it to a caller that asks. The call's last argument, of
// the open type, was applied on a path that asked for nothing: one closure with the list it
// captures for every call that went round the loop. Covered: one closure parameter and two, the
// result the first, the second or the list's head, the list holding either closure, both or a
// third; 0 to 3 rounds of the loop, 100 calls.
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

let recursive soleOut (i: Int) (w: Str -> Str) xs =
    if i <= 0
    then w
    else soleOut(i - 1)(w)(xs)

let recursive secondOut (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w
    else secondOut(i - 1)(a)(w)(xs)

let recursive firstOut (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then a
    else firstOut(i - 1)(a)(w)(xs)

let recursive headOut (i: Int) (a: Str -> Str) (w: Str -> Str) (fs: List(Str -> Str)) xs =
    if i <= 0
    then
        match fs with
            | v :: _ -> v
            | [] -> w
    else headOut(i - 1)(a)(w)(fs)(xs)

let len (f: Str -> Str) =
    "d"
    |> f
    |> Ashes.Text.byteLength

let one (i: Int) =
    (let big = build(5)([])
    in
        let w = mk(big)
        in
            let o = mk("o" :: big)
            in
                len(soleOut(i % 4)(w)(big)) + len(secondOut(i % 4)(o)(w)(big)) + len(firstOut(i % 4)(o)(w)(big)) + len(headOut(i % 4)(o)(w)([o])(big)) + len(headOut(i % 4)(o)(w)([w])(big)) + len(headOut(i % 4)(o)(w)([w, o])(big)) + len(headOut(i % 4)(o)(w)([mk(big)])(big)) + len(headOut(i % 4)(o)(w)([])(big)))

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else rounds(i - 1)(acc + one(i))

Ashes.IO.print(usedThunk(0) + Ashes.Text.fromInt(rounds(100)(0)))
