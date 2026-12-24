// expect: t900/t903#t0#t0#t9 | t900/t903#t0#t0#t9 | t900/t903#t0/t903#t0/t903#t9/t903 | t900/t903#t0#t0#t9 | t900/t903#t1#t1#t9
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

let recursive direct i n st =
    if i == n
    then st
    else
        direct(i + 1)(n)(match mks(i) with
            | x :: _ ->
                match x with
                    | Fn(s, _) -> Plain(s)
                    | Plain(_) -> st
            | [] -> st)

let recursive named i n st =
    if i == n
    then st
    else
        let q =
            match mks(i) with
                | x :: _ ->
                    match x with
                        | Fn(s, _) -> Plain(s)
                        | Plain(_) -> st
                | [] -> st
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                st
                |> inner(0)
                |> named(i + 1)(n)

let recursive merged i n st =
    if i == n
    then st
    else
        merged(i + 1)(n)(match mks(i) with
            | x :: _ ->
                match x with
                    | Fn(s, _) ->
                        match st with
                            | Fn(_, f) -> Fn(s)(f)
                            | _ -> Plain(s)
                    | Plain(_) -> st
            | [] -> st)

let recursive chosen i n st =
    if i == n
    then st
    else
        chosen(i + 1)(n)(if i % 4 == 3
        then st
        else
            match mk(i) with
                | Fn(s, _) -> Plain(s)
                | Plain(_) -> st)

let recursive swapped i n st =
    if i == n
    then st
    else
        swapped(i + 1)(n)(match mks(i) with
            | [] -> st
            | x :: _ ->
                match x with
                    | Plain(_) -> st
                    | Fn(s, _) ->
                        if i % 4 == 2
                        then st
                        else Plain(s))

let row walk =
    Ashes.Text.join("#")([0
    |> walk
    |> show, 1
    |> walk
    |> show, 1
    |> walk
    |> show, 10
    |> walk
    |> show])

let late walk =
    Ashes.Text.join("#")([0
    |> walk
    |> show, 2
    |> walk
    |> show, 3
    |> walk
    |> show, 10
    |> walk
    |> show])

[row(given (n) ->
    900
    |> mk
    |> direct(0)(n)), row(given (n) ->
    900
    |> mk
    |> named(0)(n)), row(given (n) ->
    900
    |> mk
    |> merged(0)(n)), row(given (n) ->
    900
    |> mk
    |> chosen(0)(n)), late(given (n) ->
    900
    |> mk
    |> swapped(0)(n))]
|> Ashes.Text.join(" | ")
|> Ashes.IO.print
