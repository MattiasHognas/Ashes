// expect: t900./t901+ t0/t0+ t1./t1 t2./t2+ 1458
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let recursive chosen i n st =
    if i == n
    then
        if i == 1
        then st
        else cl(st(Unit) + ".")
    else
        i
        |> tx
        |> cl
        |> chosen(i + 1)(n)

let recursive paired i n st =
    if i == n
    then
        let w = ((i, cl(st(Unit) + "+")), st)
        in
            match w with
                | ((k, a), b) ->
                    if k == 2
                    then b
                    else a
    else
        i
        |> tx
        |> cl
        |> paired(i + 1)(n)

let walk n =
    chosen(0)(n)(900
    |> tx
    |> cl)(Unit) + "/" + paired(0)(n)(901
    |> tx
    |> cl)(Unit)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(walk(0) + " " + walk(1) + " " + walk(2) + " " + walk(3) + " " + Ashes.Text.fromInt(rounds(0)(0)))
