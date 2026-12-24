// expect: t900./t901+/t902/t904/t906o t0/t0+/t50/t0/t906io t1./t1/t1t51/t1/t1 t2./t2+/t2/t2/t3io 4031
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

let recursive either i n a b =
    if i == n
    then
        if i % 3 == 0
        then a
        else
            if i % 3 == 1
            then b
            else cl(a(Unit) + b(Unit))
    else
        i + 50
        |> tx
        |> cl
        |> either(i + 1)(n)(i
        |> tx
        |> cl)

let recursive shared i n a b =
    if i == n
    then
        if i % 2 == 0
        then a
        else b
    else
        let next =
            i
            |> tx
            |> cl
        in shared(i + 1)(n)(next)(next)

let recursive outer i n st =
    if i == n
    then
        if i == 2
        then st
        else cl(st(Unit) + "o")
    else
        let recursive inner j m held =
            if j == m
            then
                if j == 1
                then held
                else cl(held(Unit) + "i")
            else
                j + i
                |> tx
                |> cl
                |> inner(j + 1)(m)
        in
            st
            |> inner(0)(i % 3)
            |> outer(i + 1)(n)

let walk n =
    chosen(0)(n)(900
    |> tx
    |> cl)(Unit) + "/" + paired(0)(n)(901
    |> tx
    |> cl)(Unit) + "/" + either(0)(n)(902
    |> tx
    |> cl)(903
    |> tx
    |> cl)(Unit) + "/" + shared(0)(n)(904
    |> tx
    |> cl)(905
    |> tx
    |> cl)(Unit) + "/" + outer(0)(n)(906
    |> tx
    |> cl)(Unit)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(walk(0) + " " + walk(1) + " " + walk(2) + " " + walk(3) + " " + Ashes.Text.fromInt(rounds(0)(0)))
