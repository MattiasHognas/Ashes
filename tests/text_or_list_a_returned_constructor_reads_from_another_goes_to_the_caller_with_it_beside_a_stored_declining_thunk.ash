// expect: tbt,,tf,tbt,tbt1t1ftbt,t,tbt 1t1f,s111,1t1f,st111,1t1ft12bt12t12t1bt11,1,1t1f t12bt12t12,121212,t12bt12t12,st12121,t12bt12t12et12bt1212,t12,t12bt12t12 t123bt123,s1231123,e,t1bt11,t123bt123t1234ft123bt123,p,t123bt123 1t12345f,s1,1t12345f,st1234t12341,1t12345ftbttt12345bt1234512,1,1t12345f 4801 used!
// A function builds a constructor beside a closure and returns it, or another one whose field or closure
// reads a name matched out of it, or one that holds a text twice. The caller keeps the result, returns it
// in turn, stores it in a list, matches it again, throws it away, gets it through a function parameter or
// hands it to the next iteration of a loop.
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

let run (n: Int) =
    (let a = onward(n)
    in
        let xs = texts(n % 5)([])
        in
            let b = shared(xs)(n)
            in
                let c = through(other)(n)
                in
                    let d =
                        carried(doubled(n))(n % 7)
                    in
                        let bs = boxes(n)
                        in settle(200)("") + unpack(a) + "," + unpack(b) + joinAll("")(xs) + "," + unpack(c) + "," + unpack(d) + "," + all("")(bs) + "," + part(n) + "," + unpack(a))

let recursive repeat (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        repeat(i - 1)(acc + Ashes.Text.length(run(i)))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(2) + " " + run(3) + " " + run(5) + " " + Ashes.Text.fromInt(repeat(80)(0)) + " " + usedThunk(0))
