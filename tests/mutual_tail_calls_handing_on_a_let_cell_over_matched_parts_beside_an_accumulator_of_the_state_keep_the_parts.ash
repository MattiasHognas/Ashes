// expect: t6|j:t4|j:t4|t2|t2|t0|t0|t900#t8|t8|t6|t6|j:t4|j:t4|t2|t2|t0|t0|t900#t900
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

let recursive ping i n st acc =
    if i == n
    then st :: acc
    else
        match mks(i) with
            | x :: _ ->
                let a =
                    match x with
                        | Name(s) -> Jobs([s])
                        | Jobs(js) -> Two("j")(js)
                        | Two(s, js) -> Name(s)
                in pong(i + 1)(n)(a)(st :: acc)
            | [] -> pong(i + 1)(n)(st)(st :: acc)
and pong i n st acc =
    if i == n
    then st :: acc
    else ping(i + 1)(n)(st)(st :: acc)

let run n =
    []
    |> ping(0)(n)(mk(900))
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

Ashes.IO.print(run(7) + "#" + run(10) + "#" + run(0))
