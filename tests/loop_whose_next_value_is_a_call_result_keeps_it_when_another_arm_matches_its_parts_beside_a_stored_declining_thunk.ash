// expect: st12121,e,1t1ft12bt12t12et1234bt12341tbttt1bt11,1922used!
// A loop matches its parameter: one arm hands on a call's result, another binds the parameter's parts and
// hands the parameter or a value built over a part on. The names the other arm binds are names of the next
// iteration and do not decide whether the result just handed on is still held.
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

let recursive carried (b: Box) (i: Int) =
    if i <= 0
    then b
    else
        match b with
            | Full(xs, f) ->
                carried(doubled(i))(i - 1)
            | Box(s, xs) ->
                if i % 2 == 0
                then carried(b)(i - 1)
                else
                    carried(shared(xs)(i))(i - 1)
            | Empty ->
                carried(doubled(i))(i - 1)

let recursive readThenMade (b: Box) (i: Int) =
    if i <= 0
    then b
    else
        match b with
            | Full(xs, f) ->
                readThenMade(other(i + Ashes.Text.length(f(1))))(i - 1)
            | Box(s, xs) ->
                readThenMade(shared(xs)(i))(i - 1)
            | Empty -> readThenMade(Empty)(i - 1)

let recursive collected (bs: List(Box)) (i: Int) =
    if i <= 0
    then bs
    else
        match bs with
            | [] -> collected([doubled(i)])(i - 1)
            | Full(xs, f) :: rest -> collected(doubled(i) :: rest)(i - 1)
            | b :: rest -> collected(other(i) :: b :: rest)(i - 1)

let recursive all (acc: Str) (bs: List(Box)) =
    match bs with
        | [] -> acc
        | b :: rest -> all(acc + unpack(b))(rest)

let recursive repeat (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        repeat(i - 1)(acc + Ashes.Text.length(unpack(carried(doubled(i))(i % 9)) + unpack(readThenMade(doubled(i))(i % 7)) + all("")(collected([])(i % 8))))

Ashes.IO.print(unpack(carried(doubled(5))(5)) + "," + unpack(readThenMade(doubled(5))(5)) + "," + all("")(collected([])(7)) + "," + Ashes.Text.fromInt(repeat(60)(0)) + usedThunk(0))
