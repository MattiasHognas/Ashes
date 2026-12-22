// expect: used! 12/1/ 123/1/ 1234/1/ 1234/12/ 1/12121234/12 12345? 1/121/12121/1212121/1/121/1212 4006 | 12/1/ 123/1/ 1234/1/ 1234/12/ 1/12121234/12 12345? 1/121/12121/1212121/1/121/1212 4006 | 1234. | 123s 123/1/ | 0 8 18 800000 | 2893
// A counted closure handed to a call whose result stays in the arena and keeps it (a list, a Maybe
// or a closure of a type a declining thunk keeps out of counted data) is passed as its arena copy:
// a fresh closure is released behind the copy, and a let or top-level closure by its owner, which
// still calls it afterwards. Chains of 0, 1, 2 and 1,000 links and a loop of 0, 1, 2 and 100,000
// iterations. The results are read twice after 1,000 further allocations.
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
        given (k: Str) -> joinAll("")(xs) + k)

let recursive runAll (acc: Str) (fs: List(Str -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest -> runAll(acc + f("/"))(rest)

let consed (g: Str -> Str) (n: Int) = g :: mk(n) :: []

let listed (g: Str -> Str) (n: Int) = [g, mk(n)]

let some (g: Str -> Str) = Some(g)

let runSome (f: Maybe(Str -> Str)) =
    match f with
        | Some(g) -> g("?")
        | None -> "none"

let wrap (g: Str -> Str) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g(k) + joinAll("")(ys))

let ofLet (n: Int) =
    (let shared = mk(n)
    in
        let first = listed(shared)(1)
        in shared("s") :: runAll("")(first) :: [])

let recursive wrapped (i: Int) =
    if i <= 0
    then
        1
        |> mk
        |> wrap
    else
        i - 1
        |> wrapped
        |> wrap

let recursive chained (i: Int) (f: Str -> Str) =
    if i <= 0
    then f
    else
        match f
        |> wrap
        |> some with
            | Some(h) -> chained(i - 1)(h)
            | None -> f

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let s = mk(i % 3)
        in
            loop(i - 1)(acc + Ashes.Text.byteLength(runAll("")(listed(s)(1)) + runSome(1
            |> mk
            |> some) + s(".")))

let shared = mk(4)

let lists =
    [consed(mk(2))(1), listed(mk(3))(1), consed(shared)(1), listed(shared)(2), [1
    |> mk
    |> wrap
    |> wrap, wrap(shared)]]

let held =
    5
    |> mk
    |> some

let deep =
    [wrapped(0), wrapped(1), wrapped(2), 1
    |> mk
    |> chained(0), 1
    |> mk
    |> chained(1), 1
    |> mk
    |> chained(2)]

let long =
    [wrapped(1000), 1
    |> mk
    |> chained(1000)]

let spare = noise(1000)

let show (u: Unit) =
    Ashes.Text.join(" ")(Ashes.Collection.List.map(runAll(""))(lists)) + " " + runSome(held) + " " + runAll("")(deep) + " " + Ashes.Text.fromInt(long
    |> runAll("")
    |> Ashes.Text.byteLength)

let counts =
    [0, 1, 2, 100000]
    |> Ashes.Collection.List.map(given (n) ->
        0
        |> loop(n)
        |> Ashes.Text.fromInt)
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " | " + shared(".") + " | " + Ashes.Text.join(" ")(ofLet(3)) + " | " + counts + " | " + Ashes.Text.fromInt(spare))
