// expect: p1,p1,r11000,w1;p1p1.,p1p1,r1r1.1000,w1.;p1p1.,p1p1,r1r1.1000,w1.;p1p1.,p1p1,r1r1.1000,w1.
// A loop binds a closure with a let, has a call build a second closure over it, and hands that
// second closure to its next round: wrapped in a third, as it is, and wrapped with the loop
// returning the closure it ends with. The closure of the last round is called when the loop ends,
// the returned one after 1,000 further allocations. Loops of 0, 1, 2 and 100,000 rounds, beside a
// loop that hands on, wraps or keeps a let-bound closure by turns and returns the last.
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

let recursive noise (i: Int) acc =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let both (f: Str -> Str) (g: Str -> Str) =
    given (k: Str) -> f(k) + g(k)

let recursive wrapOverNamed (i: Int) (f: Str -> Str) (g: Str -> Str) xs =
    if i <= 0
    then f("p")
    else
        let made = mk(xs)
        in
            let next = both(g)(made)
            in
                wrapOverNamed(i - 1)(given (k: Str) -> next(k) + ".")(g)(xs)

let recursive handOnNamed (i: Int) (f: Str -> Str) (g: Str -> Str) xs =
    if i <= 0
    then f("p")
    else
        let made = mk(xs)
        in
            let next = both(g)(made)
            in handOnNamed(i - 1)(next)(g)(xs)

let recursive wrapAndReturn (i: Int) (f: Str -> Str) (g: Str -> Str) xs =
    if i <= 0
    then f
    else
        let made = mk(xs)
        in
            let next = both(g)(made)
            in
                wrapAndReturn(i - 1)(given (k: Str) -> next(k) + ".")(g)(xs)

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

let row (n: Int) =
    (let big = build(5)([])
    in
        let plain =
            wrapLet(n)(mk(big))(big)
        in
            let wrapped =
                wrapOverNamed(n)(mk(big))(mk("z" :: big))(big)
            in
                let handed =
                    handOnNamed(n)(mk(big))(mk("z" :: big))(big)
                in
                    let returned =
                        wrapAndReturn(n)(mk(big))(mk("z" :: big))(big)
                    in
                        let count = noise(1000)([])
                        in wrapped + "," + handed + "," + returned("r") + Ashes.Text.fromInt(count) + "," + plain("w"))

Ashes.IO.print(row(0) + ";" + row(1) + ";" + row(2) + ";" + row(100000))
