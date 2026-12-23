// expect: t903/t903|t903/t903|t903/t903|t903/t903;p7/p7|p7/p7|p7/p7;500
type Hold =
    | Fn(Str, Unit -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let show v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Plain(s) -> s

let recursive loop i n st =
    if i == n
    then [st]
    else
        let a =
            match st with
                | Fn(s, f) ->
                    Fn(f(Unit))(f)
                | Plain(s) ->
                    Fn(s)(given (u: Unit) -> s)
        in a :: loop(i + 1)(n)(a)

let shown n st =
    st
    |> loop(0)(n)
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

Ashes.IO.print(shown(3)(Fn(tx(900))(given (u: Unit) -> tx(903))) + ";" + shown(2)(Plain("p" + Ashes.Text.fromInt(7))) + ";" + Ashes.Text.fromInt((given (u: Unit) -> tx(2))
|> Fn(tx(1))
|> loop(0)(499)
|> Ashes.Collection.List.length))
