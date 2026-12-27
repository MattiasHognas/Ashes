// expect: 700t7
// `pick` applies the generic `cl` at an open type and is called, so `Unit -> Str` is kept out of
// counted data. The loop's closure state is made by a call of a function answering its own
// closure (`part(mk(i))`), beside a tuple state the back edge replaces: the call brings the
// closure's reference, and the state's slot takes it without a second one, over 100 walks.
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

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

let picked =
    7
    |> mk
    |> pick
    |> show

let part (x: Unit -> Str) =
    Unit
    |> x
    |> cl

let recursive loop i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + f
    else
        loop(i + 1)(n)(i
        |> mk
        |> part)((mk(i), "q"))

let walk n =
    loop(0)(n)(mk(900))((mk(902), "k0"))

let recursive rounds i acc =
    if i == 100
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 5)))

Ashes.IO.print(Ashes.Text.fromInt(rounds(0)(0)) + picked)
