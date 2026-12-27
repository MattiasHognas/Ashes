// expect: 960
// `pick` reads the generic `cl` at its own open type and is called by nothing. Its read is no use
// of `cl`'s generic closure, so `Unit -> Str` stays a type counted data may hold, and the loop
// below, whose state is a closure and whose second state is a tuple of closures over it, releases
// every round's closures over 100 walks.
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

let part (x: Unit -> Str) =
    Unit
    |> x
    |> cl

let recursive loop i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        match (mk(i), tx(i)) with
            | (x, _) ->
                loop(i + 1)(n)(part(x))((Unit
                |> st
                |> cl, given (j: Int) -> show(st)))

let walk n =
    loop(0)(n)(mk(900))((mk(902), given (j: Int) -> "k0"))

let pick st =
    (let w =
        (Unit
        |> st
        |> cl, st)
    in
        match w with
            | (a, b) ->
                if 1 == 1
                then b
                else a)

let recursive rounds i acc =
    if i == 100
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 5)))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
