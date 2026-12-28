// expect: 900 t0 t0|t0 t6|t4|t2|t0 / 900 t0:t0,lit t0:t0,lit|t0:t0,lit m:t7,t8|t4:t4,lit|m:t3,t4|t0:t0,lit
type R =
    | Name(Str)
    | Other(Int)
    | Many(Str, List(Str))

let tx i = "t" + Ashes.Text.fromInt(i)

let show v =
    match v with
        | Name(s) -> s
        | Other(k) -> Ashes.Text.fromInt(k)
        | Many(s, ss) -> s + ":" + Ashes.Text.join(",")(ss)

let recursive ping i n st acc =
    if i == n
    then st :: acc
    else
        match [i
        |> tx
        |> Name] with
            | x :: _ ->
                let a =
                    match x with
                        | Name(s) -> Name(s)
                        | _ -> Other(0)
                in pong(i + 1)(n)(a)(acc)
            | [] -> pong(i + 1)(n)(st)(acc)
and pong i n st acc =
    if i == n
    then st :: acc
    else ping(i + 1)(n)(st)(st :: acc)

let recursive pingTwo i n st acc =
    if i == n
    then st :: acc
    else
        match [i
        |> tx
        |> Name, Many(tx(i))([tx(i + 1), tx(i + 2)])] with
            | x :: y :: _ ->
                let a =
                    match x with
                        | Name(s) ->
                            match y with
                                | Many(k, _) when i % 4 == 0 -> Many(s)([k, "lit"])
                                | Many(_, ks) -> Many("m")(ks)
                                | _ -> Name(s)
                        | _ -> Other(0)
                in pongTwo(i + 1)(n)(a)(acc)
            | _ -> pongTwo(i + 1)(n)(st)(acc)
and pongTwo i n st acc =
    if i == n
    then st :: acc
    else pingTwo(i + 1)(n)(st)(st :: acc)

let all vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let each f =
    [0, 1, 2, 7]
    |> Ashes.Collection.List.map(given (n) ->
        []
        |> f(0)(n)(Other(900))
        |> all)
    |> Ashes.Text.join(" ")

Ashes.IO.print(each(ping) + " / " + each(pingTwo))
