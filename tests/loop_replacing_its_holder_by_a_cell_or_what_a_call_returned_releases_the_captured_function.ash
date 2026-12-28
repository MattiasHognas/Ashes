// expect: t900,t901/t901 t0,t1/t901 t2 t2 t5 t8 t10 | t900,t901/t901 t0/t901 t2 t2 t5 t8 t11 | t900,t901/t901 t0,t1/t901 y x y y y | t900,t901/t901 t0,t1/t901 t2 t3,t4/t901 t5 t8 t11
type Hold =
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let show v =
    match v with
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let mk i =
    match i % 3 with
        | 0 ->
            Ls([tx(i), tx(i + 1)])(given (k: Int) -> tx(k + i))
        | _ ->
            i
            |> tx
            |> Plain

// The successor is a cell over the parameter's function, the parameter, or what the call returned.
let recursive named i n st0 =
    (let st = st0
    in
        if i >= n
        then st
        else
            let a =
                match mk(i) with
                    | Ls(js, _) ->
                        match st with
                            | Ls(_, g) -> Ls(js)(g)
                            | o -> o
                    | o -> o
            in
                if i % 4 == 3
                then named(i + 1)(n)(st)
                else named(i + 1)(n)(a))

let recursive written i n st =
    if i >= n
    then st
    else
        written(i + 1)(n)(match mk(i) with
            | Ls(_, _) ->
                match st with
                    | Ls(_, g) -> Ls([tx(i)])(g)
                    | o -> o
            | o -> o)

let recursive replaced i n st =
    if i >= n
    then st
    else
        let a =
            match mk(i) with
                | Ls(js, _) ->
                    match st with
                        | Ls(_, g) -> Ls(js)(g)
                        | _ -> Plain("x")
                | _ -> Plain("y")
        in replaced(i + 1)(n)(a)

// The function goes on for as long as the rounds hand it on.
let recursive kept i n f st =
    if i >= n
    then st
    else
        let a =
            match mk(i) with
                | Ls(js, _) ->
                    match f with
                        | Ls(_, g) -> Ls(js)(g)
                        | o -> o
                | o -> o
        in kept(i + 1)(n)(f)(a)

let each f =
    [0, 1, 3, 4, 6, 9, 12]
    |> Ashes.Collection.List.map(given (n) ->
        n
        |> f
        |> show)
    |> Ashes.Text.join(" ")

Ashes.IO.print(each(given (n) ->
    900
    |> mk
    |> named(0)(n)) + " | " + each(given (n) ->
    900
    |> mk
    |> written(0)(n)) + " | " + each(given (n) ->
    900
    |> mk
    |> replaced(0)(n)) + " | " + each(given (n) ->
    900
    |> mk
    |> kept(0)(n)(mk(900))))
