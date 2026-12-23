// expect: used! 2020 2020 rounds=7000 shadowed=6000
// Beside a stored declining thunk a loop holds one closure parameter counted and returns another,
// which it only ever replaces by a wrapper it builds. Given one closure for both, the exit took the
// counted position's value for the result and sent its reference along, and the caller, which
// holds the closure it passed, was told nothing: the closure with the list it captures on every
// call. Also with a parameter that is never replaced, with 0, 1, 2 and 1,000 steps, and the results
// kept in a list and called after 1,000 further allocations.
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

let recursive keepOut (i: Int) (a: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w
    else
        let next = mk(xs)
        in keepOut(i - 1)(next)(w)(xs)

// The exit arm binds the parameter's name again: what it returns is the list's closure, which the
// counted position may hold too, and not the closure the caller passed for `w`.
let recursive shadowOut (i: Int) (a: Str -> Str) (w: Str -> Str) (fs: List(Str -> Str)) xs =
    if i <= 0
    then
        match fs with
            | w :: _ -> w
            | [] -> w
    else
        let next = mk(xs)
        in shadowOut(i - 1)(next)(w)(fs)(xs)

// The same loop with the arm's binder renamed.
let recursive renamedOut (i: Int) (a: Str -> Str) (w: Str -> Str) (fs: List(Str -> Str)) xs =
    if i <= 0
    then
        match fs with
            | v :: _ -> v
            | [] -> w
    else
        let next = mk(xs)
        in renamedOut(i - 1)(next)(w)(fs)(xs)

let shadowed (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let w = mk(big)
        in
            let o = mk("o" :: big)
            in
                let f = shadowOut(n)(o)(w)([o])(big)
                in
                    let g = renamedOut(n)(o)(w)([o])(big)
                    in
                        let h = shadowOut(n)(o)(w)([])(big)
                        in
                            let z = noise(1000)([])
                            in
                                Ashes.Text.byteLength(f("d")) + Ashes.Text.byteLength(g("e")) + Ashes.Text.byteLength(h("f")) + z - 1000)

let recursive shadowRounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else shadowRounds(i - 1)(acc + shadowed(5)(i % 4))

let direct (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let w = mk(big)
        in
            let f = wrapOut(n)(w)(w)(big)
            in
                let g = keepOut(n)(w)(w)(big)
                in
                    Ashes.Text.byteLength(f("d")) + Ashes.Text.byteLength(g("e")))

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else rounds(i - 1)(acc + direct(5)(i % 4))

let kept (size: Int) =
    (let big = build(size)([])
    in
        let w = mk(big)
        in
            let fs = [wrapOut(0)(w)(w)(big), wrapOut(1)(w)(w)(big), wrapOut(2)(w)(w)(big), wrapOut(1000)(w)(w)(big), keepOut(0)(w)(w)(big), keepOut(1)(w)(w)(big), keepOut(1000)(w)(w)(big)]
            in
                let z = noise(1000)([])
                in Ashes.Text.fromInt(runAll(0)(fs) + z - 1000))

Ashes.IO.print(usedThunk(0) + " " + kept(5) + " " + kept(0) + " rounds=" + Ashes.Text.fromInt(rounds(1000)(0)) + " shadowed=" + Ashes.Text.fromInt(shadowRounds(1000)(0)))
