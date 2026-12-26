// expect: 4t4:
let show (v: (Int, Str, List(Str))) =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive answered i n st =
    if i == n
    then st
    else
        let q = (i, "t" + Ashes.Text.fromInt(i), [])
        in
            let recursive inner j a =
                if j == 2
                then
                    if i % 2 == 0
                    then q
                    else a
                else inner(j + 1)(a)
            in
                st
                |> inner(0)
                |> answered(i + 1)(n)

(1, "t", [])
|> answered(0)(6)
|> show
|> Ashes.IO.print
