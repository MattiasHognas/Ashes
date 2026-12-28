// expect: t900,t901/t902,t903/k0 t900/t903/t902/k0#t0,t900,t901/t900/t900,t901 t0/t900/t900/t903#t0,t900,t901/t0/t0,t900,t901 /t2/t0/t0/t0#t2,t0,t900,t901/t0/t0,t900,t901 t2/t2//t2//t2#t22,t20,t18,t16,t12,t10,t8,t6,t2,t0,t900,t901/t22/t22,t20,t18,t16,t12,t10,t8,t6,t2,t0,t900,t901 t24//t23//t23#9047
type Hold =
    | Fn(Str, Unit -> Str)
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let texts v = Ashes.Text.join(",")(v)

let pr i = (tx(i), ls(i))

let recursive lists i n st k =
    if i == n
    then
        match k with
            | (a, f) -> texts(st) + "/" + texts(a) + "/" + f(1)
    else
        match pr(i) with
            | (_, x) ->
                let a =
                    match x with
                        | h :: _ -> h :: st
                        | [] -> st
                in
                    lists(i + 1)(n)(if i % 2 == 0
                    then a
                    else st)((match st with
                        | h :: _ -> [h]
                        | [] -> [], given (j: Int) -> texts(st)))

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
        | Ls(js, g) -> texts(js) + "/" + g(1)
        | Plain(s) -> s

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let recursive holds i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        match mks(i) with
            | x :: _ ->
                let a =
                    match x with
                        | Fn(s, f) -> Plain(s)
                        | Ls(js, g) -> Ls([])(g)
                        | Plain(s) ->
                            Ls([s])(given (k: Int) -> s)
                in
                    let b = a
                    in
                        holds(i + 1)(n)(b)((match st with
                            | Fn(s, f) -> Plain(s)
                            | Ls(js, g) -> Ls([])(g)
                            | Plain(s) ->
                                Ls([s])(given (k: Int) -> s), given (j: Int) -> show(st)))
            | [] ->
                holds(i + 1)(n)(st)((match st with
                    | Fn(s, f) -> Plain(s)
                    | Ls(js, g) -> Ls([])(g)
                    | Plain(s) ->
                        Ls([s])(given (k: Int) -> s), given (j: Int) -> show(st)))

let walk n =
    lists(0)(n)(ls(900))((ls(902), given (j: Int) -> "k0")) + " " + holds(0)(n)(mk(900))((mk(902), given (j: Int) -> "k0"))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(Ashes.Text.join("#")([walk(0), walk(1), walk(2), walk(3), walk(25)]) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
