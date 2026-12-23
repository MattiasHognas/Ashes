// expect: tbt,tbt,e,tbt,ttt,tbt,aa,e,tbt t1bt11,t12bt12t12,e,t12bt1212,1t1f,st12121,t1t1,t1bt11,t12bt1212 t1bt11,t12345bt1234512,e,t1234bt12341,t12345t1234512t12345,st12121,t1t1,t1bt11,t12345bt1234512 st121211t1ft1234bt12341t12bt12t12t1bt11 5705 used!
// A loop over a user type with a closure field returns the last value its calls made, the one before it,
// one it kept for several rounds, the value it was called with, or a value built over a part of one. The
// caller reads the answer, matches it, keeps it in a list, returns it in turn or throws it away.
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

let recursive last (b: Box) (i: Int) =
    if i <= 0
    then b
    else
        last(doubled(i))(i - 1)

let recursive previous (a: Box) (b: Box) (i: Int) =
    if i <= 0
    then a
    else
        previous(b)(other(i))(i - 1)

let recursive swapped (a: Box) (b: Box) (i: Int) =
    if i <= 0
    then b
    else swapped(b)(a)(i - 1)

let recursive kept (a: Box) (b: Box) (i: Int) =
    if i <= 0
    then a
    else
        if i == 4
        then
            kept(doubled(i))(b)(i - 1)
        else
            kept(a)(other(i))(i - 1)

let recursive builtOver (b: Box) (i: Int) =
    if i <= 0
    then
        match b with
            | Box(s, xs) ->
                Full(s :: xs)(given (k: Int) -> s)
            | Full(xs, f) -> Full(xs)(f)
            | Empty -> Empty
    else
        builtOver(other(i))(i - 1)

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

let recursive stringOf (acc: Str) (b: Box) (i: Int) =
    if i <= 0
    then
        Full([acc])(given (k: Int) -> acc)
    else
        stringOf(textOf(i))(doubled(i))(i - 1)

let answer (i: Int) = last(Empty)(i)

let read (n: Int) =
    (let start = doubled(n)
    in
        unpack(last(start)(n % 3)) + "," + unpack(previous(start)(start)(n % 4)) + "," + unpack(swapped(start)(Empty)(n % 3)) + "," + unpack(kept(start)(start)(n % 7)) + "," + unpack(builtOver(start)(n % 5)) + "," + unpack(carried(start)(n % 6)) + "," + unpack(stringOf("a")(start)(n % 3)) + "," + unpack(answer(n % 3)) + "," + unpack(start))

let held (n: Int) =
    (let bs =
        [last(Empty)(n), previous(Empty)(Empty)(n), kept(Empty)(Empty)(n), builtOver(Empty)(n), carried(doubled(n))(n)]
    in
        match bs with
            | a :: b :: c :: d :: e :: [] -> settle(100)("") + unpack(e) + unpack(d) + unpack(c) + unpack(b) + unpack(a)
            | _ -> "none")

let recursive repeat (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let dropped =
            carried(doubled(i))(i % 9)
        in repeat(i - 1)(acc + Ashes.Text.length(read(i) + held(i % 8)))

Ashes.IO.print(read(0) + " " + read(2) + " " + read(5) + " " + held(6) + " " + Ashes.Text.fromInt(repeat(60)(0)) + " " + usedThunk(0))
