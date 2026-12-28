// expect: used! r3?12 s3?12 t33?12 3?12 m3?12 c3?12 w3h?12 p3?12 ?e312 | a4?12 | z9?12 z1?12 z1?12 z1?12 | r3?12 s3?12 t33?12 3?12 m3?12 c3?12 w3h?12 p3?12 ?e312 | a4?12 | z9?12 z1?12 z1?12 z1?12 | 6123?12123 | 2893
// A returned closure capturing a let-bound counted list is reference-counted, and its caller
// reclaims the arena behind the call. Every other value it captures without an owner in the
// function (a record, string, tuple, list, Maybe or closure parameter, an outer parameter of a
// curried function, a name matched out of a parameter) must be its own: here each is built in the
// arena of a caller that returns before the closure runs. The same with values that are counted
// already, with closures returned in an aggregate, from an `if` and from a loop of 0, 1, 2 and
// 100,000 iterations. Every closure is called twice after 1,000 further allocations.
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

type Box =
    | text: Str
    | num: Int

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

let overRecord (g: Box) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g.text + k + joinAll("")(ys))

let overString (g: Str) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g + k + joinAll("")(ys))

let overTuple (g: (Str, Int)) =
    (let ys = build(2)([])
    in
        given (k: Str) ->
            match g with
                | (s, n) -> s + Ashes.Text.fromInt(n) + k + joinAll("")(ys))

let overList (g: List(Int)) =
    (let ys = build(2)([])
    in
        given (k: Str) ->
            Ashes.Text.fromInt(Ashes.Collection.List.length(g)) + k + joinAll("")(ys))

let overMaybe (g: Maybe(Str)) =
    (let ys = build(2)([])
    in
        given (k: Str) ->
            match g with
                | Some(s) -> s + k + joinAll("")(ys)
                | None -> k)

let overClosure (g: Str -> Str) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g(k) + joinAll("")(ys))

let overTwo (g: Box) (h: Str) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g.text + h + k + joinAll("")(ys))

let overPart (g: Maybe(Box)) =
    match g with
        | None ->
            let ys = build(1)([])
            in
                given (k: Str) -> k + joinAll("")(ys)
        | Some(box) ->
            let ys = build(2)([])
            in
                given (k: Str) -> box.text + k + joinAll("")(ys)

let overEither (g: Box) (flag: Bool) =
    (let ys = build(2)([])
    in
        if flag
        then
            given (k: Str) -> g.text + k + joinAll("")(ys)
        else
            given (k: Str) -> k + g.text + joinAll("")(ys))

let inAggregate (g: Box) =
    (let ys = build(2)([])
    in
        Some(given (k: Str) -> g.text + k + joinAll("")(ys)))

let sharing (i: Int) =
    (let value = build(i)([])
    in
        let overValue (g: List(Str)) =
            let ys = build(2)([])
            in
                given (k: Str) -> joinAll("")(g) + k + joinAll("")(ys)
        in
            let short =
                "?"
                |> overValue(value)
                |> Ashes.Text.byteLength
            in
                let kept = overValue(value)
                in Ashes.Text.fromInt(short) + kept("?") + joinAll("")(value))

let make (i: Int) =
    [
        overRecord(Box(text = "r" + Ashes.Text.fromInt(i), num = i)),
        overString("s" + Ashes.Text.fromInt(i)),
        overTuple(("t" + Ashes.Text.fromInt(i), i)),
        overList([i, i, i]),
        overMaybe(Some("m" + Ashes.Text.fromInt(i))),
        overClosure(given (k: Str) -> "c" + Ashes.Text.fromInt(i) + k),
        overTwo(Box(text = "w" + Ashes.Text.fromInt(i), num = i))("h"),
        overPart(Some(Box(text = "p" + Ashes.Text.fromInt(i), num = i))),
        overEither(Box(text = "e" + Ashes.Text.fromInt(i), num = i))(i % 2 == 0)
    ]

let aggregate (i: Int) = inAggregate(Box(text = "a" + Ashes.Text.fromInt(i), num = i))

let single (i: Int) = overRecord(Box(text = "z" + Ashes.Text.fromInt(i), num = i))

let recursive wrapped (i: Int) (f: Str -> Str) =
    if i <= 0
    then f
    else
        i
        |> single
        |> wrapped(i - 1)

let runMaybe (f: Maybe(Str -> Str)) =
    match f with
        | Some(g) -> g("?")
        | None -> "none"

let some = make(3)

let held = aggregate(4)

let loops =
    [9
    |> single
    |> wrapped(0), 9
    |> single
    |> wrapped(1), 9
    |> single
    |> wrapped(2), 9
    |> single
    |> wrapped(100000)]

let spare = noise(1000)

let show (fs: List(Str -> Str)) =
    fs
    |> Ashes.Collection.List.map(given (f) -> f("?"))
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(0) + " " + show(some) + " | " + runMaybe(held) + " | " + show(loops) + " | " + show(some) + " | " + runMaybe(held) + " | " + show(loops) + " | " + sharing(3) + " | " + Ashes.Text.fromInt(spare))
