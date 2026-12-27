// expect: 163

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

type Box =
    | Box(Unit -> Str, Str)
    | Hollow

let bx i =
    if i % 4 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(mk(i))

let recursive loop2 i n st =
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
                    in loop2(i + 1)(n)(b)
            | Hollow -> loop2(i + 1)(n)(st)

let walk2 n =
    900
    |> mk
    |> loop2(0)(n)

let recursive rounds2 i acc =
    if i == 20
    then acc
    else
        rounds2(i + 1)(acc + Ashes.Text.byteLength(i % 7
        |> walk2
        |> show))

let recursive loop6 i n st =
    if i == n
    then
        let w =
            ((i, Unit
            |> st
            |> cl), st)
        in
            match w with
                | ((k, a), b) ->
                    if k == 1
                    then b
                    else a
    else
        match bx(i) with
            | Box(x, _) -> loop6(i + 1)(n)(st)
            | Hollow -> loop6(i + 1)(n)(st)

let walk6 n =
    900
    |> mk
    |> loop6(0)(n)

let recursive rounds6 i acc =
    if i == 20
    then acc
    else
        rounds6(i + 1)(acc + Ashes.Text.byteLength(i % 7
        |> walk6
        |> show))

rounds2(0)(0) + rounds6(0)(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
