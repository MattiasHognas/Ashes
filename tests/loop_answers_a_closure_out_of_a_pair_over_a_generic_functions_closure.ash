// expect: t900. t0.. t0.. t4..
type Box =
    | Box(Unit -> Str, Str)
    | Hollow

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

let bx i =
    if i == 1
    then Hollow
    else
        i
        |> tx
        |> Box(mk(i))

let recursive loop i n st =
    if i == n
    then
        let w =
            (given (u: Unit) -> st(Unit) + ".", i)
        in
            match w with
                | (a, b) -> a
    else
        match bx(i) with
            | Box(x, _) ->
                let a =
                    given (u: Unit) -> x(Unit) + "."
                in
                    let b = a
                    in loop(i + 1)(n)(b)
            | Hollow -> loop(i + 1)(n)(st)

let walk n =
    900
    |> mk
    |> loop(0)(n)

Ashes.IO.print(show(walk(0)) + " " + show(walk(1)) + " " + show(walk(2)) + " " + show(walk(5)))
