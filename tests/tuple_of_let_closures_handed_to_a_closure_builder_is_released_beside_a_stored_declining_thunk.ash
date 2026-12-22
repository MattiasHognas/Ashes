// expect: used! 1/12! 123/123! n2122 1/12!112 | 1/12! 123/123! n2122 1/12!112 | 0 10 23 1000000 | 2893
// A function hands a tuple literal of let-bound counted closures (two, the same one twice, or one
// beside a string and an int) to a call that builds a closure over the tuple. The tuple and its
// closures are released with their scopes, though the closures may still be called there and the
// result outlives them. A loop of 0, 1, 2 and 100,000 iterations builds such a closure each time.
// The results are read twice after 1,000 further allocations.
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

let captureNamed (p: (Str, Unit -> Str, Int)) =
    given (u: Unit) ->
        match p with
            | (name, f, n) -> name + f(Unit) + Ashes.Text.fromInt(n)

let fromLets (n: Int) =
    (let a = mk(n)
    in
        let b = mk(n + 1)
        in capturePair((a, b)))

let twice (n: Int) =
    (let a = mk(n)
    in capturePair((a, a)))

let named (n: Int) =
    (let a = mk(n)
    in
        let label = "n" + Ashes.Text.fromInt(n)
        in captureNamed((label, a, n)))

let usedAfter (n: Int) =
    (let a = mk(n)
    in
        let b = mk(n + 1)
        in
            let c = capturePair((a, b))
            in
                given (u: Unit) -> c(u) + a(u) + b(u))

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let a = mk(i % 3)
        in
            let c = capturePair((a, a))
            in loop(i - 1)(acc + Ashes.Text.byteLength(c(Unit) + a(Unit) + fromLets(1)(Unit)))

let kept = [fromLets(1), twice(3), named(2), usedAfter(1)]

let counts =
    [0, 1, 2, 100000]
    |> Ashes.Collection.List.map(given (n) ->
        0
        |> loop(n)
        |> Ashes.Text.fromInt)
    |> Ashes.Text.join(" ")

let spare = noise(1000)

let show (u: Unit) =
    kept
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " | " + counts + " | " + Ashes.Text.fromInt(spare))
