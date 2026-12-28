// expect: p1p1.,p1p1.,p1
// A loop binds a closure with a let, has a call build a second closure over it and hands a wrapper
// over the second to its next round, in a program whose other loops hand on, wrap or keep a
// let-bound closure and return it. The wrapper is called when the loop ends, after 1, 3 and 0 rounds:
// the let-bound closure is still read then.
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

let both (f: Str -> Str) (g: Str -> Str) =
    given (k: Str) -> f(k) + g(k)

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

let recursive wrapOverParameter (i: Int) (f: Str -> Str) (g: Str -> Str) xs =
    if i <= 0
    then f("p")
    else
        let next =
            Ashes.Text.fromInt(i) :: xs
            |> mk
            |> both(g)
        in
            wrapOverParameter(i - 1)(given (k: Str) -> next(k) + ".")(g)(xs)

let recursive wrapOverNamed (i: Int) (f: Str -> Str) (g: Str -> Str) xs =
    if i <= 0
    then f("p")
    else
        let made = mk(xs)
        in
            let next = both(g)(made)
            in
                wrapOverNamed(i - 1)(given (k: Str) -> next(k) + ".")(g)(xs)

let one (rounds: Int) (size: Int) =
    (let big = build(size)([])
    in
        wrapOverNamed(rounds)(mk(big))(mk("z" :: big))(big))

Ashes.IO.print(one(1)(5) + "," + one(3)(5) + "," + one(0)(5))
