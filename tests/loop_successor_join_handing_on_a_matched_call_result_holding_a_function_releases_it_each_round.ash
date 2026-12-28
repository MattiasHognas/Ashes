// expect: t900,t901/t901 t0,t1/t901 t0,t1/t901 t1 t2 t2 t5 | t901 t901 t901 t1 t2 t2 t5 | t4+n,t3,t4/t4+t2+t1+n,t0,t1/t1+t900,t901/t901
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

let recursive ping i n st =
    if i >= n
    then st
    else
        let a =
            match mk(i / 2) with
                | Ls(js, _) ->
                    match st with
                        | Ls(_, g) -> Ls(js)(g)
                        | o -> o
                | o -> o
        in pong(i + 1)(n)(a)
and pong i n st =
    if i >= n
    then st
    else ping(i + 1)(n)(st)

let recursive aloneKept i n st0 acc =
    (let st = st0
    in
        if i >= n
        then st :: acc
        else
            let a =
                match mk(i) with
                    | Ls(js, g) -> Ls("n" :: js)(g)
                    | o -> o
            in aloneKept(i + 1)(n)(a)(st :: acc))

let rounds = [0, 1, 2, 3, 5, 7, 12]

let each f =
    rounds
    |> Ashes.Collection.List.map(f)
    |> Ashes.Text.join(" ")

let all vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("+")

Ashes.IO.print(each(given (n) ->
    900
    |> mk
    |> ping(0)(n)
    |> show) + " | " + each(given (n) ->
    901
    |> mk
    |> ping(0)(n)
    |> show) + " | " + all(aloneKept(0)(5)(mk(900))([])))
