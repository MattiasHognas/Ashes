// expect: t900,t901/t900 t901:t901x 14 | t0,t1/t900 t0,t1/t901x 25 | t0,t1/t1x t0,t1/t1x 34 | t2 t2 43 | t5 t5 86 | t8 t8 145 | t8 t8 301
// A loop builds its next state in an arm that bound a part of a call's result, over that part and a
// part matched out of the state itself: a list, a text, or a list of texts under a second variant,
// behind a match or an if. The state is handed on, or kept beside the new one, by the round's
// number. 0, 1, 2, 3, 7, 12 and 25 rounds.
type Hold =
    | Ls(List(Str), List(Str))
    | Named(Str, List(Str))
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let show v =
    match v with
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + Ashes.Text.join("")(g)
        | Named(s, g) -> s + ":" + Ashes.Text.join("")(g)
        | Plain(s) -> s

let mk i =
    match i % 3 with
        | 0 -> Ls([tx(i), tx(i + 1)])([tx(i)])
        | 1 ->
            Named(tx(i))([tx(i), "x"])
        | _ ->
            i
            |> tx
            |> Plain

let recursive alone i n st =
    if i >= n
    then st
    else
        let a =
            match mk(i) with
                | Ls(js, _) ->
                    match st with
                        | Ls(_, g) -> Ls(js)(g)
                        | Named(_, g) -> Ls(js)(g)
                        | o -> o
                | Named(s, ks) ->
                    match st with
                        | Ls(js, _) ->
                            if i % 2 == 0
                            then Named(s)(js)
                            else Ls(js)(ks)
                        | Named(t, _) -> Named(t)(ks)
                        | _ -> Named(s)(ks)
                | o -> o
        in
            if i % 4 == 3
            then alone(i + 1)(n)(st)
            else
                if i == 9
                then a
                else alone(i + 1)(n)(a)

let recursive kept (i: Int) (n: Int) st acc =
    if i >= n
    then st :: acc
    else
        let a =
            match mk(i) with
                | Ls(js, _) ->
                    match st with
                        | Ls(_, g) -> Ls(js)(g)
                        | o -> Ls(js)(["o"])
                | _ -> mk(i * 3)
        in kept(i + 1)(n)(a)(st :: acc)

let line n =
    (let states =
        kept(0)(n)(mk(900))([])
    in
        show(900
        |> mk
        |> alone(0)(n)) + " " + show(901
        |> mk
        |> alone(0)(n)) + " " + Ashes.Text.fromInt(states
        |> Ashes.Collection.List.map(show)
        |> Ashes.Text.join("+")
        |> Ashes.Text.byteLength))

[0, 1, 2, 3, 7, 12, 25]
|> Ashes.Collection.List.map(line)
|> Ashes.Text.join(" | ")
|> Ashes.IO.print
