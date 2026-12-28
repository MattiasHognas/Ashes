// expect: used! 0 2 4 20000 0 3 5 25000 0 1 1 5000 5 6 1000
// A function stores the closure a call returned in a constructor or a pair it returns,
// `wrap xs = Some(mk(xs))`, and the closure captures one new cell on a long list its caller keeps.
// The closure's type is declined as counted data, since a list keeps the thunk's closures, and the
// closure is not copied into the arena, since the copy would walk the shared list: the arena result
// holds the counted closure as it is and nobody released it. It goes to the caller with the result:
// a caller matching the constructor, one reading the pair, and one that discards the result. Loops
// run zero, one, two and ten thousand times, and results kept in a list are called after a thousand
// further allocations.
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

let wrap xs =
    xs
    |> mk
    |> Some

let paired xs (n: Int) = (mk(xs), n)

let one xs =
    match wrap(xs) with
        | Some(f) ->
            "/"
            |> f
            |> Ashes.Text.byteLength
        | None -> 0

let both xs (n: Int) =
    match paired(xs)(n) with
        | (f, m) ->
            Ashes.Text.byteLength(f("/")) + m % 2

let dropped xs (n: Int) =
    match wrap(xs) with
        | _ -> n % 2

let recursive loop step xs (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else loop(step)(xs)(i - 1)(acc + step(xs)(i))

let recursive keepThem xs (i: Int) acc =
    if i <= 0
    then acc
    else keepThem(xs)(i - 1)(wrap(xs) :: acc)

let recursive callAll os (acc: Int) =
    match os with
        | [] -> acc
        | Some(f) :: rest ->
            callAll(rest)(acc + Ashes.Text.byteLength(f("/")))
        | None :: rest -> callAll(rest)(acc)

let sizes step xs =
    Ashes.Text.fromInt(loop(step)(xs)(0)(0)) + " " + Ashes.Text.fromInt(loop(step)(xs)(1)(0)) + " " + Ashes.Text.fromInt(loop(step)(xs)(2)(0)) + " " + Ashes.Text.fromInt(loop(step)(xs)(10000)(0))

let run (u: Unit) =
    (let big = build(500)([])
    in
        let kept = keepThem(big)(3)([])
        in
            let text =
                sizes(given (xs) ->
                    given (i) -> one(xs))(big) + " " + sizes(both)(big) + " " + sizes(dropped)(big)
            in
                let churn =
                    []
                    |> build(1000)
                    |> Ashes.Collection.List.length
                in
                    text + " " + Ashes.Text.fromInt(callAll(kept)(0) - 1) + " " + Ashes.Text.fromInt(callAll(kept)(0)) + " " + Ashes.Text.fromInt(churn))

Ashes.IO.print(usedThunk(0) + " " + run(Unit))
