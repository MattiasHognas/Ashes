// expect: t40:t40,t41|t40:#t41:|t41:#t42:|t42: / t40:t40,t41|t40:#t41:|t41:#t42:|t42: / t40:t40,t41#t41:#t42: / t40:#t41:#t42: / t40:t40,t41|t9:#t41:t41,t42|t9:#t42:t42,t43|t9: / t40#t41!#t42! / 58
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (tx(i), [tx(i), tx(i + 1)])

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let show v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let recursive gwalk fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> f(1) :: gwalk(rest)(acc)

let step i (st: (Str, List(Str))) =
    (let r =
        if i % 3 == 0
        then st
        else
            match st with
                | (s, _) -> (s, [])
    in r)

let below i (st: (Str, List(Str))) =
    match mks(i) with
        | _ :: _ -> step(i)(st)
        | [] -> st

let word i (s: Str) =
    (let r =
        if i % 3 == 0
        then s
        else s + "!"
    in r)

let both n =
    (let st =
        n + 40
        |> mk
        |> step(n)
    in
        gwalk([given (x) -> st, given (x) -> step(1)(st)])([]))

let matched n =
    (let st =
        n + 40
        |> mk
        |> below(n)
    in
        gwalk([given (x) -> st, given (x) -> below(1)(st)])([]))

let captured n =
    (let st =
        n + 40
        |> mk
        |> step(n)
    in
        gwalk([given (x) -> st])([]))

let stepped n =
    (let st = mk(n + 40)
    in
        gwalk([given (x) -> step(1)(st)])([]))

let mixed n =
    (let st = mk(n + 40)
    in
        gwalk([given (x) -> st, given (x) -> (tx(9), [])])([]))

let words n =
    (let s =
        n + 40
        |> tx
        |> word(n)
    in
        gwalk([given (x) -> s])([]))

let rows vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let lines walk =
    Ashes.Text.join("#")([0
    |> walk
    |> rows, 1
    |> walk
    |> rows, 2
    |> walk
    |> rows])

let wordLines =
    Ashes.Text.join("#")([0
    |> words
    |> Ashes.Text.join("|"), 1
    |> words
    |> Ashes.Text.join("|"), 2
    |> words
    |> Ashes.Text.join("|")])

let recursive rounds i acc =
    if i == 12
    then acc
    else
        rounds(i + 1)(acc + Ashes.Collection.List.length(both(i)) + Ashes.Collection.List.length(matched(i)))

[lines(both), lines(matched), lines(captured), lines(stepped), lines(mixed), wordLines, 10
|> rounds(0)
|> Ashes.Text.fromInt]
|> Ashes.Text.join(" / ")
|> Ashes.IO.print
