// expect: t900 t901 t902 t905 800
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let recursive renewed i n st =
    if i == n
    then
        if i == 1
        then st
        else
            Unit
            |> st
            |> cl
    else
        Unit
        |> st
        |> cl
        |> renewed(i + 1)(n)

let walk n =
    renewed(0)(n)(900 + n
    |> tx
    |> cl)(Unit)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(1 + i % 3)))

Ashes.IO.print(walk(0) + " " + walk(1) + " " + walk(2) + " " + walk(5) + " " + Ashes.Text.fromInt(rounds(0)(0)))
