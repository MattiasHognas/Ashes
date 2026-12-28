// expect: nonom90.no,m1.m1.m1.m11.,m2.m1.m11.m1.,m1.m2.m3.m11.,m2.m1.m11.m3.,m1.m2.m3.m11.
type Bx =
    | Bx(Unit -> Str)
    | No

let tx i = "m" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s + "."

let mk i =
    i
    |> tx
    |> cl

let show b =
    match b with
        | Bx(f) -> f(Unit)
        | No -> "no"

let recursive ga i st =
    if i == 0
    then st
    else
        let f = mk(i)
        in
            let q = Bx(f)
            in
                if i == 2
                then q
                else gb(i - 1)(q)
and gb i st =
    if i == 0
    then st
    else
        let f = mk(i)
        in
            let q = Bx(f)
            in ga(i - 1)(q)

let recursive go w i st =
    match w with
        | 0 ->
            if i == 0
            then st
            else
                let f = mk(i)
                in
                    let q = Bx(f)
                    in
                        if i == 3
                        then q
                        else go(1)(i - 1)(q)
        | _ ->
            if i == 0
            then st
            else
                let q =
                    i + 10
                    |> mk
                    |> Bx
                in go(0)(i - 1)(q)

[0, 1, 2, 3, 4, 5]
|> Ashes.Collection.List.map(given (n: Int) ->
    show(ga(n)(No)) + show(gb(n)(No)) + show(90
    |> mk
    |> Bx
    |> go(0)(n)) + show(go(1)(n)(No)))
|> Ashes.Text.join(",")
|> Ashes.IO.print
