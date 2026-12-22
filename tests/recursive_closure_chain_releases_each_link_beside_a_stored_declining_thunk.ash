// expect: used! 1?12 1?1212 1?121212 1? 1?12 1?1212 1?1212 1? 1?1212 1?121212 1?1212 1?12 2004 2002 2000 1002 | 1?12 1?1212 1?121212 1? 1?12 1?1212 1?1212 1? 1?1212 1?121212 1?1212 1?12 2004 2002 2000 1002 | 2893
// A function builds a chain of closures, each holding the one before it, by calling itself or in a
// loop that hands each new link through a call returning it in a Maybe. Every link is released when
// the chain is, also where the loop hands on the link before the last, keeps every link in a list,
// or passes the old closure on unchanged every other step. Chains of 0, 1, 2 and 1,000 links, read
// twice after 1,000 further allocations.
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

let some (g: Str -> Str) = Some(g)

let wrap (g: Str -> Str) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g(k) + joinAll("")(ys))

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

let recursive older (i: Int) (f: Str -> Str) (before: Str -> Str) =
    if i <= 0
    then before
    else
        match f
        |> wrap
        |> some with
            | Some(h) -> older(i - 1)(h)(f)
            | None -> f

let recursive collected (i: Int) (f: Str -> Str) (acc: List(Str -> Str)) =
    if i <= 0
    then acc
    else
        match f
        |> wrap
        |> some with
            | Some(h) -> collected(i - 1)(h)(h :: acc)
            | None -> acc

let recursive sometimes (i: Int) (f: Str -> Str) =
    if i <= 0
    then f
    else
        match f
        |> wrap
        |> some with
            | Some(h) ->
                if i % 2 == 0
                then sometimes(i - 1)(h)
                else sometimes(i - 1)(f)
            | None -> f

let size (f: Str -> Str) =
    "?"
    |> f
    |> Ashes.Text.byteLength

let closures =
    [wrapped(0), wrapped(1), wrapped(2), 1
    |> mk
    |> chained(0), 1
    |> mk
    |> chained(1), 1
    |> mk
    |> chained(2), 3
    |> mk
    |> older(3)(mk(1)), 3
    |> mk
    |> older(1)(mk(1)), 1
    |> mk
    |> sometimes(5)]

let links =
    collected(3)(mk(1))([])

let long =
    [wrapped(1000), 1
    |> mk
    |> chained(1000), 3
    |> mk
    |> older(1000)(mk(1)), 1
    |> mk
    |> sometimes(1000)]

let spare = noise(1000)

let show (u: Unit) =
    Ashes.Text.join(" ")(Ashes.Collection.List.map(given (f) -> f("?"))(closures)) + " " + Ashes.Text.join(" ")(Ashes.Collection.List.map(given (f) -> f("?"))(links)) + " " + Ashes.Text.join(" ")(Ashes.Collection.List.map(given (f) ->
        f
        |> size
        |> Ashes.Text.fromInt)(long))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " | " + Ashes.Text.fromInt(spare))
