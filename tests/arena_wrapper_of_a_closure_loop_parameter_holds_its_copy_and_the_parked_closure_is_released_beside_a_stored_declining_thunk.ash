// expect: used! 0:B 1:A. 2:123. 3:123. n:123. 8:12345.. far:1234567.... 2893
// Each iteration wraps the closure parameter in an arena closure handed on as the older one and
// parks a fresh closure; the wrappers are run after their loops ended and 1,000 further allocations.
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

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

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

let recursive deep (i: Int) (a: Unit -> Str) (b: Unit -> Str) =
    if i <= 0
    then b
    else
        let next =
            i % 5 + 1
            |> mk
            |> same
        in
            deep(i - 1)(next)(given (u: Unit) -> b(u) + ".")

let zero =
    wrap(0)(given (u: Unit) -> "A")(given (u: Unit) -> "B")

let one =
    wrap(1)(given (u: Unit) -> "A")(given (u: Unit) -> "B")

let two =
    wrap(2)(given (u: Unit) -> "A")(given (u: Unit) -> "B")

let three =
    9
    |> mk
    |> wrap(3)(mk(1))

let many =
    3
    |> mk
    |> wrap(100000)(mk(2))

let chained =
    5
    |> mk
    |> deep(2)(given (u: Unit) -> "A")

let far =
    7
    |> mk
    |> deep(4)(given (u: Unit) -> "A")

let count = noise(1000)

usedThunk(0) + " 0:" + zero(Unit) + " 1:" + one(Unit) + " 2:" + two(Unit) + " 3:" + three(Unit) + " n:" + many(Unit) + " 8:" + chained(Unit) + " far:" + far(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
