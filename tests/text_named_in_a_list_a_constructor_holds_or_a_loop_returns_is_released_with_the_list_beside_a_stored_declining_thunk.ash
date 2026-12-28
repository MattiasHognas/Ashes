// expect: oddt1,t1t12t1,t1t1w,t1t1t1,pxqpx,s1s1 t12t1212,t12t123t12,t12t12w,t12t12t12,pxxppxx,s12s12 oddt123,t123t1234t123,t123t123w,t123t123t123,pxxxpxpxxx,s123s123 3439 used!
// A let's text is named in a list literal inside a constructor, a record, a tuple or another list, and a
// loop returns its text parameters in a list or beside one. The text is also kept by itself and named
// twice in one list. Read after further allocations.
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
    else build(i - 1)(i :: acc)

let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let noise (k: Int) =
    []
    |> texts(k)
    |> joinAll("")
    |> Ashes.Text.length

let settle (k: Int) (s: Str) =
    if noise(k) < 0
    then "never"
    else s

let mk (n: Int) =
    (let xs = texts(n)([])
    in
        given (k: Int) -> joinAll("")(xs) + Ashes.Text.fromInt(k))

let addTo (xs: List(Str)) (k: Int) = joinAll("")(xs) + Ashes.Text.fromInt(k)

type Box =
    | Box(Str, List(Str))

type Entry =
    | label: Str
    | words: List(Str)

let textOf (n: Int) =
    []
    |> texts(n % 6)
    |> joinAll("t")

let boxed (n: Int) =
    (let s = textOf(n)
    in
        if n % 2 == 0
        then Box(s)(s :: texts(n % 3)([]))
        else Box("odd")([s]))

let twice (n: Int) =
    (let s = textOf(n)
    in
        let u = textOf(n + 1)
        in Some([s, u, s]))

let entry (n: Int) =
    (let s = textOf(n)
    in Entry(label = s, words = [s, "w"]))

let paired (n: Int) =
    (let s = textOf(n)
    in (s, [s], [[s], ["i"]]))

let unpack (b: Box) =
    match b with
        | Box(s, xs) -> s + joinAll("")(xs)

let recursive grown (a: Str) (b: Str) (i: Int) =
    if i <= 0
    then [a, b, a]
    else
        grown(a + "x")(if i % 2 == 0
        then a
        else b)(i - 1)

let recursive split (a: Str) (xs: List(Str)) =
    match xs with
        | [] -> (a, [a])
        | x :: rest -> split(a + x)(rest)

let opened (m: Maybe(List(Str))) =
    match m with
        | None -> "none"
        | Some(xs) -> joinAll("")(xs)

let run (n: Int) =
    (let e = entry(n)
    in
        match paired(n) with
            | (s, xs, ys) ->
                let nested =
                    match ys with
                        | [] -> "none"
                        | y :: _ -> joinAll("")(y)
                in
                    match []
                    |> texts(n % 5)
                    |> split("s") with
                        | (a, zs) ->
                            settle(200)(n
                            |> boxed
                            |> unpack) + "," + opened(twice(n)) + "," + e.label + joinAll("")(e.words) + "," + s + joinAll("")(xs) + nested + "," + joinAll("")(grown("p")("q")(n % 7)) + "," + a + joinAll("")(zs))

let recursive repeat (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        repeat(i - 1)(acc + Ashes.Text.length(run(i)))

Ashes.IO.print(run(1) + " " + run(2) + " " + run(3) + " " + Ashes.Text.fromInt(repeat(60)(0)) + " " + usedThunk(0))
