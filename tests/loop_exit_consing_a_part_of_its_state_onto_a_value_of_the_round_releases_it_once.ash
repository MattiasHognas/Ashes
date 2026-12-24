// expect: t900,t0,t1 # t0,t2,t3,z # 3712
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = [tx(i), tx(i + 1)]

let show v = Ashes.Text.join(",")(v)

let recursive single i n st =
    if i == n
    then
        let q = mk(i)
        in
            match st with
                | s :: _ ->
                    let w = (s :: q, i)
                    in
                        match w with
                            | (a, _) -> a
                | [] -> q
    else
        single(i + 1)(n)(if i % 5 == 3
        then st
        else mk(i))

let recursive paired i n st =
    if i == n
    then
        let q = mk(i)
        in
            match st with
                | s :: _ ->
                    let w = (i, (s :: q, "z"))
                    in
                        match w with
                            | (_, (a, z)) -> Ashes.Collection.List.append(a)([z])
                | [] -> q
    else
        paired(i + 1)(n)(if i % 5 == 1
        then st
        else mk(i))

let recursive rounds i total =
    if i == 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(900
        |> mk
        |> single(0)(i % 7)
        |> show) + Ashes.Text.byteLength(900
        |> mk
        |> paired(0)(i % 7)
        |> show))

Ashes.IO.print(show(900
|> mk
|> single(0)(0)) + " # " + show(900
|> mk
|> paired(0)(2)) + " # " + Ashes.Text.fromInt(rounds(200)(0)))
