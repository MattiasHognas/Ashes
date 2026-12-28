// expect: 152
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (i, tx(i), [tx(i), tx(i + 1)])

let show v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive loop i n st =
    if i == n
    then st
    else
        let a =
            match st with
                | (k, s, js) -> (k, "q", js)
        in loop(i + 1)(n)(a)

let through g n =
    900
    |> mk
    |> g(0)(n)

let walk n = through(loop)(n)

let recursive rounds i acc =
    if i == 10
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(i % 3
        |> walk
        |> show))

0
|> rounds(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
