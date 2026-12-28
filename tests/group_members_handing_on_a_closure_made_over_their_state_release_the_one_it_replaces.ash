// expect: s t02 t43 # t0-1 t2-3 # 2592
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

type Box =
    | Box(Unit -> Str, Str)
    | Hollow

let bx i =
    if i % 4 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(i
        |> tx
        |> cl)

let recursive ping i n st =
    if i == n
    then st
    else
        match bx(i) with
            | Box(x, _) ->
                pong(i + 1)(n)(let a =
                    Unit
                    |> st
                    |> Ashes.Text.byteLength
                in
                    given (u: Unit) -> x(Unit) + Ashes.Text.fromInt(a))
            | Hollow -> pong(i + 1)(n)(st)
and pong i n st =
    if i == n
    then st
    else
        match bx(i) with
            | Box(x, _) ->
                pang(i + 1)(n)(let a =
                    Unit
                    |> st
                    |> Ashes.Text.byteLength
                in
                    given (u: Unit) -> x(Unit) + Ashes.Text.fromInt(a))
            | Hollow -> pang(i + 1)(n)(st)
and pang i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let recursive named i n st =
    if i == n
    then st
    else
        other(i + 1)(n)(let s = tx(i)
        in
            let k = i + 1
            in
                given (u: Unit) -> s + "-" + Ashes.Text.fromInt(k))
and other i n st =
    if i == n
    then st
    else named(i + 1)(n)(st)

let recursive rounds i total =
    if i == 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(ping(0)(i % 9)(i
        |> tx
        |> cl)(Unit) + named(0)(i % 5)(cl("n"))(Unit)))

Ashes.IO.print(ping(0)(0)(cl("s"))(Unit) + " " + ping(0)(1)(cl("ab"))(Unit) + " " + ping(0)(5)(cl("s"))(Unit) + " # " + named(0)(1)(cl("n"))(Unit) + " " + named(0)(4)(cl("n"))(Unit) + " # " + Ashes.Text.fromInt(rounds(400)(0)))
