// expect: 9x:y 3t3: # 6t0:b,c 6t1: # 7 0t0: # 16946
let tx i = "t" + Ashes.Text.fromInt(i)

let show v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive ping i n st =
    if i == n
    then st
    else
        let a = (i, tx(i), [])
        in pong(i + 1)(n)(a)
and pong i n st =
    if i == n
    then st
    else
        let a = (i, tx(i), [])
        in ping(i + 1)(n)(a)

let recursive left i n st =
    if i == n
    then st
    else
        right(i + 1)(n)(match st with
            | (k, s, js) ->
                if i % 3 == 0
                then (k + 1, tx(i), js)
                else st)
and right i n st =
    if i == n
    then st
    else
        left(i + 1)(n)(match st with
            | (k, _, _) -> (k, tx(i), []))

let recursive here i n st =
    if i == n
    then st
    else there(i + 1)(n)((i, tx(i), []))
and there i n st =
    if i == n
    then st
    else here(i + 1)(n)(st)

let size v =
    match v with
        | (k, s, js) -> k + Ashes.Text.byteLength(s) + Ashes.Collection.List.length(js)

let total v =
    match v with
        | (k, _, js) ->
            Ashes.Collection.List.foldLeft(given (a) ->
                given (b) -> a + b)(k)(js)

let recursive rounds i acc =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.byteLength((9, "x", ["y"])
        |> ping(0)(i % 7)
        |> show) + size(ping(0)(i % 3)((1, "e", []))) + Ashes.Text.byteLength((i, tx(i), [tx(i)])
        |> left(0)(i % 7)
        |> show) + total(here(0)(i % 4)((1, "n", [i, 2]))) + Ashes.Text.byteLength((1, "n", ["a"])
        |> here(0)(i % 4)
        |> show))

Ashes.IO.print(show(ping(0)(0)((9, "x", ["y"]))) + " " + show(ping(0)(4)((9, "x", ["y"]))) + " # " + show(left(0)(1)((5, "a", ["b", "c"]))) + " " + show(left(0)(2)((5, "a", ["b", "c"]))) + " # " + Ashes.Text.fromInt((1, "n", [4, 2])
|> here(0)(0)
|> total) + " " + show(here(0)(1)((1, "n", ["a"]))) + " # " + Ashes.Text.fromInt(rounds(300)(0)))
