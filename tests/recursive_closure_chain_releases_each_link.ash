// expect: 1?12 1?1212 1?121212 1? 1?12 1?1212 2004 2002 | 1?12 1?1212 1?121212 1? 1?12 1?1212 2004 2002 | 2893
// A function builds a chain of closures, each holding the one before it, by calling itself or in a
// loop that hands each new link through a call returning it in a Maybe. Every link is released when
// the chain is. Chains of 0, 1, 2 and 1,000 links, read twice after 1,000 further allocations.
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
    |> chained(2)]

let long =
    [wrapped(1000), 1
    |> mk
    |> chained(1000)]

let spare = noise(1000)

let show (u: Unit) =
    Ashes.Text.join(" ")(Ashes.Collection.List.map(given (f) -> f("?"))(closures)) + " " + Ashes.Text.join(" ")(Ashes.Collection.List.map(given (f) ->
        f
        |> size
        |> Ashes.Text.fromInt)(long))

Ashes.IO.print(show(Unit) + " | " + show(Unit) + " | " + Ashes.Text.fromInt(spare))
