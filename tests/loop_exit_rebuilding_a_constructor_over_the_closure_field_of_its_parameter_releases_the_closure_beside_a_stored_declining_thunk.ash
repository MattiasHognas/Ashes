// expect: 1t1ff1t1fw12t1fttt 1t1ft12345f1t12345fw121t1t11t1 1t1ft12345f1t12345fw121t12t1212t12 1t1ft12345f1t12345fw121 6838 used!
// A loop over a user type with a closure field ends by matching its parameter and building a
// constructor over the parts: the list and the closure as they are, the closure alone, the closure
// in a new closure, or the closure beside a new list. The caller reads the result, keeps results in
// a list read after 1,000 further allocations, or throws one away; the loop runs 0, 1, 2 and
// 100,000 rounds over a value made new each round.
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

let recursive rebuilt (b: Box) (i: Int) =
    if i <= 0
    then
        match b with
            | Box(s, xs) ->
                Full(s :: xs)(given (k: Int) -> s)
            | Full(xs, f) -> Full(xs)(f)
            | Empty -> Empty
    else
        rebuilt(other(i))(i - 1)

let recursive closureOnly (b: Box) (i: Int) =
    if i <= 0
    then
        match b with
            | Full(xs, f) -> Full([])(f)
            | _ -> Empty
    else
        closureOnly(other(i * 4 + 1))(i - 1)

let recursive wrapped (b: Box) (i: Int) =
    if i <= 0
    then
        match b with
            | Full(xs, f) ->
                Full(xs)(given (k: Int) -> f(k) + "w")
            | _ -> Empty
    else
        wrapped(other(i * 4 + 1))(i - 1)

let recursive besideNew (b: Box) (i: Int) =
    if i <= 0
    then
        match b with
            | Full(xs, f) ->
                Full(texts(2)([]))(f)
            | _ -> b
    else
        besideNew(shared(texts(i % 3)([]))(i))(i - 1)

let recursive all (acc: Str) (bs: List(Box)) =
    match bs with
        | [] -> acc
        | b :: rest -> all(acc + unpack(b))(rest)

let kept (n: Int) =
    (let bs =
        [rebuilt(other(1))(n), closureOnly(other(n))(n), wrapped(other(1))(n), besideNew(other(1))(n), rebuilt(doubled(n))(0)]
    in
        if noise(1000) < 0
        then "never"
        else all("")(bs))

let discarded (n: Int) =
    (let b =
        rebuilt(other(1))(n)
    in noise(n))

let recursive repeat (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        repeat(i - 1)(acc + Ashes.Text.length(kept(i % 7)) + discarded(i % 5))

Ashes.IO.print(kept(0) + " " + kept(1) + " " + kept(2) + " " + unpack(rebuilt(Empty)(100000)) + unpack(closureOnly(Empty)(100000)) + unpack(wrapped(Empty)(100000)) + unpack(besideNew(Empty)(100000)) + " " + Ashes.Text.fromInt(repeat(200)(0)) + " " + usedThunk(0))
