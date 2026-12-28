// expect: used! 1234. 2893
// Each iteration wraps the newer closure parameter in a fresh closure carried on as the older one;
// the loop returns that wrapper, run by the caller after 1,000 further allocations.
// Beside a used declining thunk, called once and printed first.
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

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive rev xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> rev(rest)(x :: acc)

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

let recursive go2 (i: Int) (a: Unit -> Str) (b: Unit -> Str) =
    if i <= 0
    then b
    else
        let next =
            i + 2
            |> mk
            |> same
        in
            go2(i - 1)(next)(given (u: Unit) -> a(u) + ".")

let kept =
    2
    |> mk
    |> same
    |> go2(4)(1
    |> mk
    |> same)

let count = noise(1000)

kept(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
