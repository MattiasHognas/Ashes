// expect: t900/t901/t902/t904t904 t900/t901/t902/t81t81 t1/t21/t902/t82t82 t2/t42/t902/t904t904 t4/t24/t63/t85t85 3862
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let recursive chosen i n st =
    if i == n
    then
        let w =
            (let s = st(Unit)
            in
                given (u: Unit) -> s, i)
        in
            match w with
                | (a, _) -> a
    else
        let r =
            if i % 3 == 0
            then st
            else
                let s = tx(i)
                in
                    given (u: Unit) -> s
        in chosen(i + 1)(n)(r)

let recursive matched i n st =
    if i == n
    then st
    else
        let r =
            match i % 3 with
                | 0 -> st
                | 1 ->
                    let s = tx(i + 20)
                    in
                        given (u: Unit) -> s
                | _ ->
                    i + 40
                    |> tx
                    |> cl
        in matched(i + 1)(n)(r)

let recursive twice i n st older =
    if i == n
    then
        if i % 2 == 0
        then st
        else older
    else
        let r =
            if i % 3 == 1
            then older
            else
                let s = tx(i + 60)
                in
                    given (u: Unit) -> s
        in twice(i + 1)(n)(r)(st)

let once i st =
    (let r =
        if i % 3 == 0
        then st
        else
            let s = tx(i + 80)
            in
                given (u: Unit) -> s
    in r(Unit) + r(Unit))

let walk n =
    chosen(0)(n)(900
    |> tx
    |> cl)(Unit) + "/" + matched(0)(n)(901
    |> tx
    |> cl)(Unit) + "/" + twice(0)(n)(902
    |> tx
    |> cl)(903
    |> tx
    |> cl)(Unit) + "/" + once(n)(904
    |> tx
    |> cl)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(walk(0) + " " + walk(1) + " " + walk(2) + " " + walk(3) + " " + walk(5) + " " + Ashes.Text.fromInt(rounds(0)(0)))
