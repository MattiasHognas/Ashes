// expect: t6|t12|t20
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    match i % 3 with
        | 0 ->
            i
            |> tx
            |> Name
        | 1 -> Jobs([tx(i)])
        | _ ->
            Two(tx(i))([tx(i + 1)])

let show v =
    match v with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let recursive ping i n st =
    if i >= n
    then st
    else
        match mks(i) with
            | x :: _ ->
                let a =
                    match x with
                        | Name(s) -> Jobs([s])
                        | Jobs(js) -> Two("j")(js)
                        | Two(s, js) -> Name(s)
                in pong(i + 1)(n)(a)
            | [] -> pong(i + 1)(n)(st)
and pong i n st =
    if i >= n
    then st
    else ping(i + 1)(n)(st)

Ashes.IO.print(show(900
|> mk
|> ping(0)(7)) + "|" + show(900
|> mk
|> ping(0)(14)) + "|" + show(900
|> mk
|> ping(0)(21)))
