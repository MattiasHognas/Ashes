// expect: 71 230 71 71 142 210
// Loops over a function they cannot name: it is called at the exit, once a round on the value the
// loop carries, at one of two exits, or beside an exit that returns the value itself. The value is
// a constructor made by the function, the argument handed back, one its caller keeps, or a text.
type Box =
    | Box(Str)
    | Empty

let boxOf s = Box(s + "!")

let sameBox b = b

let wrap b =
    match b with
        | Box(s) -> Box(s + "?")
        | Empty -> Box("e")

let box b =
    match b with
        | Box(s) -> s
        | Empty -> "."

let recursive until f n x =
    if n == 0
    then f(x)
    else
        if n % 2 == 1
        then until(f)(n - 1)(x)
        else until(f)(n - 2)(x)

let recursive grow f n x =
    if n == 0
    then f(x)
    else
        if n == 1
        then x
        else
            x
            |> f
            |> grow(f)(n - 1)

let recursive pickLast f g n x =
    if n == 0
    then f(x)
    else
        if n == 7
        then g(x)
        else pickLast(f)(g)(n - 1)(x)

let a v =
    "a" + Ashes.Text.fromInt(v)
    |> until(boxOf)(v)
    |> box

let b v =
    "b"
    |> boxOf
    |> grow(wrap)(v)
    |> box

let c v =
    "c" + Ashes.Text.fromInt(v)
    |> pickLast(boxOf)(boxOf)(v)
    |> box

let d v =
    "d" + Ashes.Text.fromInt(v)
    |> boxOf
    |> until(sameBox)(v)
    |> box

let e v =
    (let k = boxOf("e" + Ashes.Text.fromInt(v))
    in
        box(grow(sameBox)(v)(k)) + box(k))

let f v =
    grow(given (s) -> s + "x")(v)("f")

let recursive total f n acc =
    if n == 0
    then acc
    else
        total(f)(n - 1)(acc + Ashes.Text.byteLength(f(n)))

[a, b, c, d, e, f]
|> Ashes.Collection.List.map(given (k) ->
    0
    |> total(k)(20)
    |> Ashes.Text.fromInt)
|> Ashes.Text.join(" ")
|> Ashes.IO.print
