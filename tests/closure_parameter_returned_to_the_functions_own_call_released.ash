// expect: t1|t4|t0|t3|t7;t7|t2|kept
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show (f: Unit -> Str) = f(Unit)

let recursive last i n st =
    if i == n
    then st
    else
        let r =
            i
            |> mk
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
            if i % 4 == 3
            then st
            else r

let recursive both i n st =
    if i == n
    then st
    else
        let r = both(i + 1)(n)(st)
        in
            if show(r) == show(st)
            then r
            else st

let r1 =
    1
    |> mk
    |> last(0)(0)
    |> show

let r2 =
    1
    |> mk
    |> last(0)(5)
    |> show

let r3 =
    8
    |> mk
    |> either(0)(4)
    |> show

let r4 =
    3
    |> mk
    |> either(3)(4)
    |> show

let r5 =
    (let f = mk(7)
    in
        show(both(0)(3)(f)) + ";" + show(f))

let r6 =
    9
    |> mk
    |> chosen(1)(6)
    |> show

let r7 =
    (given (u: Unit) -> "kept")
    |> either(1)(1)
    |> show

Ashes.IO.print(r1 + "|" + r2 + "|" + r3 + "|" + r4 + "|" + r5 + "|" + r6 + "|" + r7)
