// expect: t4/t4|t0/t3|t0/t3|t9|t3/t6;t9|3
type Hold =
    | Fn(Str, Unit -> Str)
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let fn i j =
    (let g =
        j
        |> tx
        |> cl
    in
        Fn(tx(i))(g))

let mk i =
    match i % 3 with
        | 0 -> fn(i)(i + 3)
        | 1 ->
            Ls([tx(i), tx(i + 1)])(given (k: Int) -> tx(k + i))
        | _ ->
            i
            |> tx
            |> Plain

let show (v: Hold) =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let recursive last i n st =
    if i == n
    then st
    else
        let r =
            i
            |> fn(i)
            |> last(i + 1)(n)
        in r

let recursive either i n st =
    if i == n
    then st
    else
        let r =
            i
            |> mk
            |> either(i + 1)(n)
        in
            if i % 2 == 0
            then r
            else st

let recursive chosen i n st =
    if i == n
    then st
    else
        let r =
            chosen(i + 1)(n)(if i % 2 == 0
            then mk(i)
            else st)
        in
            match r with
                | Plain(_) -> st
                | _ -> r

let recursive paired i n st =
    if i == n
    then
        (st, 9
        |> tx
        |> Plain)
    else
        let r = paired(i + 1)(n)(st)
        in r

let recursive counted i n st =
    if i == n
    then 0
    else
        let r = either(i)(n)(st)
        in
            match r with
                | Plain(_) -> counted(i + 1)(n)(r)
                | _ -> 1 + counted(i + 1)(n)(r)

let r1 =
    1
    |> mk
    |> last(0)(5)
    |> show

let r2 =
    5
    |> fn(2)
    |> either(0)(1)
    |> show

let r3 =
    2
    |> mk
    |> either(0)(6)
    |> show

let r4 =
    Plain(tx(9))
    |> chosen(1)(4)
    |> show

let r5 =
    match 3
    |> mk
    |> paired(0)(3) with
        | (a, b) -> show(a) + ";" + show(b)

let r6 =
    4
    |> mk
    |> counted(0)(5)
    |> Ashes.Text.fromInt

Ashes.IO.print(r1 + "|" + r2 + "|" + r3 + "|" + r4 + "|" + r5 + "|" + r6)
