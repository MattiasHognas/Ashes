// expect: 1t1f e t1bt11 t12bt12t12 1t12345f s11 p t1234f1t12345ft1234bt12341 0 4 14 525000 1t1f 1t1ft12bt12t12 used!
// A function calls its function parameter and returns the result as it is (`let through make n =
// make(n)`). The function it is given builds a constructor beside a closure and keeps the values
// the closure and the fields read until its return. The callers of `through` ask for those values:
// directly, through a second forwarder, with a lambda or a partial application as the parameter,
// keeping the results in a list read after 1,000 further allocations, matching a part out of one,
// throwing one away, and in a loop of 0, 1, 2 and 100,000 rounds.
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

let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> texts(k)
    |> joinAll("")
    |> Ashes.Text.length

type Box =
    | Box(Str, List(Str))
    | Full(List(Str), Int -> Str)
    | Empty

let textOf (n: Int) =
    []
    |> texts(n % 6)
    |> joinAll("t")

let doubled (n: Int) =
    (let s = textOf(n)
    in Box(s)(s :: texts(n % 3)([])))

let other (n: Int) =
    (let s = textOf(n)
    in
        let first =
            Full(s :: texts(n % 4)([]))(given (k: Int) -> "f")
        in
            match first with
                | Full(x :: rest, f) ->
                    if n % 4 == 0
                    then first
                    else
                        if n % 4 == 1
                        then
                            Full(rest)(given (k: Int) -> x + f(k))
                        else
                            if n % 4 == 2
                            then Box(x)([x, x])
                            else Empty
                | _ -> first)

let shared (xs: List(Str)) (n: Int) =
    if n % 2 == 0
    then
        Full(xs)(given (k: Int) -> joinAll("")(xs))
    else
        Full("s" :: xs)(given (k: Int) -> Ashes.Text.fromInt(k))

let unpack (b: Box) =
    match b with
        | Box(s, xs) -> s + joinAll("b")(xs)
        | Full(xs, f) -> joinAll("")(xs) + f(1)
        | Empty -> "e"

let through (make: Int -> Box) (n: Int) = make(n)

// A forwarder of the forwarder.
let twice (make: Int -> Box) (n: Int) = through(make)(n)

// The parameter is a partial application over a list built here.
let overShared (n: Int) =
    (let xs = texts(n)([])
    in
        n
        |> through(shared(xs))
        |> unpack)

// A part of the result is returned, the rest thrown away.
let part (n: Int) =
    match through(other)(n) with
        | Box(s, xs) -> s
        | Full(x :: rest, f) -> x
        | _ -> "p"

let discarded (n: Int) =
    (let b = through(other)(n)
    in noise(n))

let recursive all (acc: Str) (bs: List(Box)) =
    match bs with
        | [] -> acc
        | b :: rest -> all(acc + unpack(b))(rest)

let kept (n: Int) =
    (let bs = [through(other)(n), twice(other)(n + 1), through(doubled)(n)]
    in
        if noise(1000) < 0
        then "never"
        else all("")(bs))

let recursive gather (make: Int -> Box) (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        gather(make)(i - 1)(acc + Ashes.Text.length(i
        |> through(make)
        |> unpack))

let rounds (n: Int) =
    0
    |> gather(other)(n)
    |> Ashes.Text.fromInt

let recursive collect (make: Int -> Box) (i: Int) (acc: List(Box)) =
    if i <= 0
    then acc
    else collect(make)(i - 1)(twice(make)(i) :: acc)

let collected (n: Int) =
    (let bs = collect(other)(n)([])
    in
        if noise(1000) < 0
        then "never"
        else all("")(bs))

Ashes.IO.print(unpack(through(other)(1)) + " " + unpack(through(other)(3)) + " " + unpack(through(doubled)(1)) + " " + unpack(twice(other)(2)) + " " + unpack(through(given (k: Int) -> other(k + 1))(4)) + " " + overShared(1) + " " + part(3) + " " + kept(4) + " " + rounds(0) + " " + rounds(1) + " " + rounds(2) + " " + rounds(100000) + " " + collected(1) + " " + collected(2) + " " + usedThunk(0))
