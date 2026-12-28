// expect: used!50n71,50n61,50n5x2,50n41,50n31,50n2x2,50n11,an41n31bn31n41an4x2n31bn31n4x2an4xx3n3x2bn3x2n4xx3;1000;1004;1044
// Beside a stored declining thunk a function binds a list with a let, builds a closure over it and
// returns what a loop makes of the closure and the list. The let may be read by the returned closure,
// so its scope did not release it, and a closure result has no slot for such a let: the list stayed
// for every call. Covered: the closure handed on as it was and wrapped once and more, a text beside
// the list, the closures kept in a list and called after further allocations, one called through
// another.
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

let word (s: Str) (t: List(Str)) =
    given (k: Str) ->
        k + s + Ashes.Text.fromInt(headLen(t))

let recursive spin (i: Int) (w: Str -> Str) (s: Str) xs =
    if i <= 0
    then w
    else
        spin(i - 1)(word(s)(xs))(s + "x")(s :: xs)

let named (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let name = "n" + Ashes.Text.fromInt(size)
        in
            let w = word(name)(big)
            in spin(n)(w)(name)(big))

let recursive joined (i: Int) (acc: Str) =
    if i <= 0
    then acc
    else
        let f = named(i)(i % 3)
        in
            let junk = noise(50)([])
            in
                joined(i - 1)(acc + f(Ashes.Text.fromInt(junk)) + ",")

let both (n: Int) =
    (let f = named(3)(n)
    in
        let g = named(4)(n + 1)
        in
            f(g("a")) + g(f("b")))

let made (size: Int) (n: Int) =
    (let big = build(size)([])
    in
        let w = mk(big)
        in
            wrapOut(n)(mk("z" :: big))(w)(big))

let recursive collect (i: Int) acc =
    if i <= 0
    then acc
    else collect(i - 1)(made(i)(i % 4) :: acc)

let later n =
    (let fs = collect(n)([])
    in
        let junk = noise(1000)([])
        in runAll(junk)(fs))

Ashes.IO.print(usedThunk(0) + joined(7)("") + both(0) + both(1) + both(2) + ";" + Ashes.Text.fromInt(later(0)) + ";" + Ashes.Text.fromInt(later(1)) + ";" + Ashes.Text.fromInt(later(9)))
