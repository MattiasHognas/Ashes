// expect: 1/12! 500005
// A function hands a tuple literal of two let-bound counted closures (one passed through a curry
// stage first) to a call building a closure over the tuple, and returns that closure: the call is
// handed a copy of the tuple holding the closures' arena copies, so both lets are released at the
// end of their scopes. The result runs after 1,000 further allocations, and is made in a loop.
// Beside a stored declining thunk.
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

let id (text: Str) = text + ""

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let run2 p =
    match p with
        | (x, y) -> x(Unit) + "/" + y(Unit)

let capturePair (p: (Unit -> Str, Unit -> Str)) =
    given (u: Unit) -> run2(p) + "!"

let fromLets (n: Int) =
    (let a = mk(n)
    in
        let b =
            n + 1
            |> mk
            |> same
        in capturePair((a, b)))

let recursive loop i acc =
    match i with
        | 0 -> acc
        | _ ->
            loop(i - 1)(acc + Ashes.Text.byteLength(fromLets(i % 3)(Unit)))

let kept = fromLets(1)

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

kept(Unit) + " " + Ashes.Text.fromInt(loop(100000)(count - count + 5)) |> Ashes.IO.print
