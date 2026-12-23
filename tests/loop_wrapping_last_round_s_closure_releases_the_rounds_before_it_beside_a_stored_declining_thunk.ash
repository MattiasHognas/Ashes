// expect: used!|q3|q2.|q3.|q3.|t1|t1t1|t1t1|t1t1|1000
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later, so closures of these types stay in
// the arena and a wrapper made in a loop borrows the counted closure it captures.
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

let headOf xs =
    match xs with
        | x :: _ -> x
        | [] -> "none"

let headLen xs =
    match xs with
        | x :: _ -> Ashes.Text.byteLength(x)
        | [] -> 0

let push x xs = x :: xs

let same x = x

let mk (n: Int) =
    (let xs =
        []
        |> build(n)
        |> push("q" + Ashes.Text.fromInt(n))
    in
        given (u: Unit) -> headOf(xs))

let mkText (xs: List(Str)) =
    (let ys = push("q")(xs)
    in
        given (k: Str) ->
            k + Ashes.Text.fromInt(headLen(ys)))

// Each round's wrapper holds the closure of the round before; the rounds before that are held
// by nothing.
let recursive wrap (i: Int) (a: Unit -> Str) (b: Unit -> Str) =
    if i <= 0
    then b
    else
        let next =
            i % 7 + 1
            |> mk
            |> same
        in
            wrap(i - 1)(next)(given (u: Unit) -> a(u) + ".")

// The closures move one parameter on each round, and the wrapper holds two of them.
let recursive turnOut (i: Int) (a: Str -> Str) (b: Str -> Str) (c: Str -> Str) (w: Str -> Str) xs =
    if i <= 0
    then w
    else
        let next = mkText(xs)
        in
            turnOut(i - 1)(b)(c)(next)(given (u) -> a(u) + c(u))(xs)

let recursive noise (i: Int) acc =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let big = build(5)([])

let wrapped (n: Int) =
    3
    |> mk
    |> wrap(n)(mk(2))

let turned (n: Int) =
    turnOut(n)(mkText(big))(mkText("z" :: big))(mkText("zz" :: big))(mkText(big))(big)

let w0 = wrapped(0)

let w1 = wrapped(1)

let w2 = wrapped(2)

let wMany = wrapped(100000)

let t0 = turned(0)

let t1 = turned(1)

let t2 = turned(2)

let tMany = turned(100000)

let made = noise(1000)([])

Ashes.IO.print(usedThunk(0) + "|" + w0(Unit) + "|" + w1(Unit) + "|" + w2(Unit) + "|" + wMany(Unit) + "|" + t0("t") + "|" + t1("t") + "|" + t2("t") + "|" + tMany("t") + "|" + Ashes.Text.fromInt(made))
