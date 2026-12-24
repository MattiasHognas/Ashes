// expect: Ot0,t1/Or,t2,t3/Ot2,t3|Et3/Or,t2,t3/Ot2,t3|Ot4,t5/Et3/Et3|Or,r,r,t2,t3|Et1
// A match answers a result whose Ok holds a list built onto the matched one and whose Error only hands
// the matched text on. The list is given back each round, and the text is not released twice.
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    if i % 2 == 0
    then Ok([tx(i), tx(i + 1)])
    else
        i
        |> tx
        |> Error

let show v =
    match v with
        | Ok(js) -> "O" + Ashes.Text.join(",")(js)
        | Error(e) -> "E" + e

let recursive paired i n st k =
    if i == n
    then
        match k with
            | (a, f) -> show(st) + "/" + show(a) + "/" + f(1)
    else
        paired(i + 1)(n)(mk(i))((match st with
            | Ok(js) -> Ok("r" :: js)
            | Error(e) -> Error(e), given (j: Int) -> show(st)))

let recursive captured i n st =
    if i == n
    then st
    else
        let q =
            match st with
                | Ok(js) -> Ok("r" :: js)
                | Error(e) -> Error(e)
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                st
                |> inner(i % 2)
                |> captured(i + 1)(n)

let k0 =
    given (j: Int) -> "k"

let shown =
    [paired(0)(1)(mk(2))((mk(3), k0)), paired(0)(4)(mk(1))((mk(2), k0)), paired(0)(5)(mk(1))((mk(2), k0)), 2
    |> mk
    |> captured(0)(5)
    |> show, 1
    |> mk
    |> captured(0)(5)
    |> show]

shown
|> Ashes.Text.join("|")
|> Ashes.IO.print
