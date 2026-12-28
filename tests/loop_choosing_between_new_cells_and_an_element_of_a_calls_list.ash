// expect: t0/t903 t1/t903 t8/t903 t2
type Hold =
    | Fn(Str, Unit -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i + 3
    |> tx
    |> cl
    |> Fn(tx(i))

let show v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Plain(s) -> s

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let recursive loop i n st =
    if i == n
    then st
    else
        loop(i + 1)(n)(match mks(i) with
            | x :: _ ->
                match x with
                    | Fn(s, _) ->
                        match st with
                            | Fn(_, f) -> Fn(s)(f)
                            | _ -> Plain(s)
                    | o -> o
            | [] -> st)

Ashes.IO.print(show(900
|> mk
|> loop(0)(1)) + " " + show(900
|> mk
|> loop(0)(2)) + " " + show(900
|> mk
|> loop(0)(9)) + " " + show(loop(0)(3)(Plain("p"))))
