// expect: 458|800|7
let tx i =
    (let whole = "  t" + Ashes.Text.fromInt(i) + " "
    in
        if i % 2 == 0
        then Ashes.Text.trim(whole)
        else
            Ashes.Byte.subView(Ashes.Byte.fromText(whole))(2)(Ashes.Text.byteLength(whole) - 3))

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

let recursive loop5 i n st =
    if i == n
    then st
    else
        match (mk(i), tx(i)) with
            | (x, _) ->
                let q =
                    Unit
                    |> x
                    |> cl
                in
                    let recursive inner5 j a =
                        if j == 2
                        then a
                        else
                            inner5(j + 1)(if j == 0
                            then q
                            else a)
                    in
                        st
                        |> inner5(i % 2)
                        |> loop5(i + 1)(n)

let walk5 n =
    900
    |> mk
    |> loop5(0)(n)

let recursive rounds5 i acc =
    if i == 200
    then acc
    else
        rounds5(i + 1)(acc + Ashes.Text.byteLength(i % 7
        |> walk5
        |> show))

let recursive kept i n st =
    if i == n
    then st
    else
        let s = tx(i)
        in
            let q = cl(s)
            in
                let recursive inner j a =
                    if j == 2
                    then a
                    else inner(j + 1)(q)
                in
                    st
                    |> inner(2)
                    |> kept(i + 1)(n)

let recursive keptRounds i acc =
    if i == 200
    then acc
    else
        keptRounds(i + 1)(acc + Ashes.Text.byteLength(900
        |> mk
        |> kept(0)(i % 7)
        |> show))

let step6 (st: Int) = async(st)

let loop6 (st: Int) =
    async(match await step6(st) with
        | Ok(v) -> v
        | Error(_) -> -1)

let ran =
    match 7
    |> loop6
    |> Ashes.Task.run with
        | Ok(v) -> v
        | Error(_) -> -1

Ashes.IO.print(Ashes.Text.fromInt(rounds5(0)(0)) + "|" + Ashes.Text.fromInt(keptRounds(0)(0)) + "|" + Ashes.Text.fromInt(ran))
