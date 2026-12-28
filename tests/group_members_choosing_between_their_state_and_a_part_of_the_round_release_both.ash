// expect: z t2a # t0/t0 t2/t2 t0/t0 # t2:t3|t0:t1|t0:t1|p:q #  t0:t0 # 16641
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 4 == 3
    then []
    else [tx(i), tx(i + 1)]

let recursive ping i n st =
    if i == n
    then st
    else
        match ls(i) with
            | x :: _ ->
                pong(i + 1)(n)(if i % 3 == 0
                then st
                else x + "a")
            | [] -> pong(i + 1)(n)(st)
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

type Hold =
    | Fn(Str, Unit -> Str)
    | Ls(List(Str), Int -> Str)

let held i =
    if i % 2 == 0
    then
        Fn(tx(i))(given (u: Unit) -> tx(i))
    else
        Ls(ls(i))(given (k: Int) -> tx(k + i))

let showHeld v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)

let recursive hop i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: _ ->
                let a =
                    Fn(s)(given (u: Unit) -> s)
                in
                    skip(i + 1)(n)(if i % 2 == 0
                    then a
                    else st)
            | [] -> skip(i + 1)(n)(st)
and skip i n st =
    if i == n
    then st
    else
        match ls(i) with
            | s :: js ->
                let a =
                    Ls(js)(given (k: Int) -> s)
                in
                    hop(i + 1)(n)(if i % 3 == 0
                    then a
                    else st)
            | [] -> hop(i + 1)(n)(st)

let recursive left i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            match ls(i) with
                | s :: js -> (s, js)
                | [] -> st
        in right(i + 1)(n)(a)(st :: acc)
and right i n st acc =
    if i == n
    then st :: acc
    else left(i + 1)(n)(st)(st :: acc)

let showPairs ps =
    ps
    |> Ashes.Collection.List.map(given (p) ->
        match p with
            | (s, js) -> s + ":" + Ashes.Text.join(",")(js))
    |> Ashes.Text.join("|")

let recursive one i n st =
    if i == n
    then st
    else
        let a =
            match ls(i) with
                | s :: _ -> [(s, [s])]
                | [] -> []
        in two(i + 1)(n)(a)
and two i n st =
    if i == n
    then st
    else three(i + 1)(n)(st)
and three i n st =
    if i == n
    then st
    else one(i + 1)(n)(st)

let recursive rounds i total =
    if i == 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(ping(0)(i % 7)(tx(i)) + showHeld(i
        |> held
        |> hop(0)(i % 7)) + showPairs(left(0)(i % 7)((tx(i), ls(i)))([])) + showPairs(one(0)(i % 7)([(tx(i), ls(i))]))))

Ashes.IO.print(ping(0)(0)("z") + " " + ping(0)(3)("z") + " # " + showHeld(5
|> held
|> hop(0)(1)) + " " + showHeld(6
|> held
|> hop(0)(4)) + " " + showHeld(6
|> held
|> hop(0)(2)) + " # " + showPairs(left(0)(3)(("p", ["q"]))([])) + " # " + showPairs(one(0)(4)([])) + " " + showPairs(one(0)(2)([])) + " # " + Ashes.Text.fromInt(rounds(400)(0)))
