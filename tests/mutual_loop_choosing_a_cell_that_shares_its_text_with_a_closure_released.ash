// expect: c2x1/c2x1 c2x1/c2x1 t0/t0 1568
type Hold =
    | Fn(Str, Unit -> Str)
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i =
    (let whole = "  t" + Ashes.Text.fromInt(i) + " "
    in
        if i % 2 == 0
        then Ashes.Text.trim(whole)
        else
            Ashes.Byte.subView(Ashes.Byte.fromText(whole))(2)(Ashes.Text.byteLength(whole) - 3))

let recursive churn k n acc =
    match n with
        | 0 -> acc
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k) + "x" + Ashes.Text.fromInt(n) :: acc)

let ls i =
    if i % 5 == 4
    then []
    else churn(i)(i % 3)([tx(i), tx(i + 1)])

let cl s =
    given (u: Unit) -> s

let mk i =
    match i % 3 with
        | 0 ->
            i + 3
            |> tx
            |> cl
            |> Fn(tx(i))
        | 1 ->
            Ls(ls(i))(given (k: Int) -> tx(k + i))
        | _ ->
            i
            |> tx
            |> Plain

let show v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let recursive ping i n st =
    if i == n
    then st
    else
        let w = ls(i)
        in
            match w with
                | s :: js ->
                    let a =
                        s
                        |> cl
                        |> Fn(s)
                    in
                        pong(i + 1)(n)(if i % 2 == 0
                        then a
                        else st)
                | [] -> pong(i + 1)(n)(st)
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(900
        |> mk
        |> ping(0)(i % 7)
        |> show))

Ashes.IO.print(show(3
|> mk
|> ping(0)(4)) + " " + show(3
|> mk
|> ping(0)(5)) + " " + show(4
|> mk
|> ping(0)(1)) + " " + Ashes.Text.fromInt(rounds(0)(0)))
