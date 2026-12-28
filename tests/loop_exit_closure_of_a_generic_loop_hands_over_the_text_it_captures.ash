// expect: t900/t910 t901/t911 t902/t912 t903/t913 1800
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let recursive chosen i n st =
    if i == n
    then
        if i == 1
        then st
        else
            Unit
            |> st
            |> cl
    else chosen(i + 1)(n)(st)

let recursive paired i n st =
    if i == n
    then
        let w =
            ((i, Unit
            |> st
            |> cl), st)
        in
            match w with
                | ((k, a), b) ->
                    if k == 2
                    then b
                    else a
    else paired(i + 1)(n)(st)

let walk n =
    chosen(0)(n)(900 + n
    |> tx
    |> cl)(Unit) + "/" + paired(0)(n)(910 + n
    |> tx
    |> cl)(Unit)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(walk(0) + " " + walk(1) + " " + walk(2) + " " + walk(3) + " " + Ashes.Text.fromInt(rounds(0)(0)))
