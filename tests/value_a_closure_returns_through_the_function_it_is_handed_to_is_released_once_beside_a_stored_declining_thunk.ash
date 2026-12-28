// expect: 1t1f,tf,1t12345f,t1234bt12341,t1234512,t123bt123,t1234bt12341,1t12345f,1t1ft12bt12t12et1234f1t12345ftbttet12f,2010used!
// A closure captures a call's result and is handed to a function that calls it, so the call answers with
// the captured value: as it is, a part of it, out of a pair or a constructor holding the closure, and
// through functions and a loop that hand the answer on.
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

// Hands the constructor on as it is.
let onward (n: Int) =
    if n % 3 == 0
    then doubled(n)
    else other(n)

// Returns a part of a constructor it received.
let part (n: Int) =
    match other(n) with
        | Box(s, xs) -> s
        | Full(x :: rest, f) -> x
        | _ -> "p"

let through (make: Int -> Box) (n: Int) = make(n)

let boxes (n: Int) = [onward(n), other(n + 1), doubled(n)]

let recursive all (acc: Str) (bs: List(Box)) =
    match bs with
        | [] -> acc
        | b :: rest -> all(acc + unpack(b))(rest)

let recursive carried (b: Box) (i: Int) =
    if i <= 0
    then b
    else
        match b with
            | Full(xs, f) ->
                carried(other(i + Ashes.Text.length(f(1))))(i - 1)
            | Box(s, xs) ->
                if i % 2 == 0
                then carried(b)(i - 1)
                else
                    carried(shared(xs)(i))(i - 1)
            | Empty ->
                carried(doubled(i))(i - 1)

let app f = f(0)

let captured (n: Int) =
    (let r = other(n)
    in
        let f =
            given (v: Int) -> r
        in app(f))

let forward (n: Int) = captured(n)

let twice (n: Int) = forward(n)

let fresh (n: Int) =
    (let r = doubled(n)
    in
        app(given (v: Int) -> r))

let partOf (n: Int) =
    (let r = doubled(n)
    in
        app(given (v: Int) ->
            match r with
                | Box(s, xs) -> xs
                | _ -> []))

let appFirst (p: (Int -> Box, Int)) =
    match p with
        | (f, k) -> f(k)

let inPair (n: Int) =
    (let r = doubled(n)
    in
        appFirst((given (v: Int) -> r, n)))

let either (n: Int) =
    (let r = doubled(n)
    in
        let q = other(n)
        in
            app(given (v: Int) ->
                if n % 2 == 0
                then r
                else q))

let recursive listed (i: Int) (acc: List(Box)) =
    if i <= 0
    then acc
    else listed(i - 1)(twice(i) :: acc)

let recursive repeat (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        repeat(i - 1)(acc + Ashes.Text.length(unpack(captured(i)) + unpack(fresh(i)) + joinAll("")(partOf(i)) + unpack(inPair(i)) + unpack(either(i))))

Ashes.IO.print(unpack(captured(1)) + "," + unpack(forward(0)) + "," + unpack(twice(5)) + "," + unpack(fresh(4)) + "," + joinAll("")(partOf(5)) + "," + unpack(inPair(3)) + "," + unpack(either(4)) + "," + unpack(either(5)) + "," + all("")(listed(8)([])) + "," + Ashes.Text.fromInt(repeat(60)(0)) + usedThunk(0))
