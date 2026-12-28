// expect: t0#t1#t2#t1#t1#t3#t0#t4#t0r#t0t2t4t5#t1#t7#t0#t77#t77#t77
// A recursive call's closure and the parameter answered from the branches behind a let.
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show (v: Unit -> Str) = v(Unit)

let recursive bound i n st =
    if i == n
    then st
    else
        let a = mk(i)
        in
            let r = bound(i + 1)(n)(a)
            in
                if i % 2 == 0
                then r
                else st

let recursive swapped i n st =
    if i == n
    then st
    else
        let a = mk(i)
        in
            let r = swapped(i + 1)(n)(a)
            in
                if i % 2 == 0
                then st
                else r

let recursive three i n st =
    if i == n
    then st
    else
        let a = mk(i)
        in
            let r = three(i + 1)(n)(a)
            in
                if i % 3 == 0
                then r
                else
                    if i % 3 == 1
                    then a
                    else st

let recursive matched i n st =
    if i == n
    then st
    else
        let a = mk(i)
        in
            let r = matched(i + 1)(n)(a)
            in
                match i % 3 with
                    | 0 -> r
                    | 1 -> st
                    | _ -> a

let recursive renamed i n st =
    if i == n
    then st
    else
        let a =
            let x = mk(i)
            in cl(x(Unit) + "r")
        in
            let b = a
            in
                let r = renamed(i + 1)(n)(b)
                in
                    if i % 2 == 0
                    then r
                    else st

let recursive fresh i n st =
    if i == n
    then st
    else
        let a = mk(i)
        in
            let r = fresh(i + 1)(n)(a)
            in
                if i % 2 == 0
                then r
                else cl(st(Unit) + r(Unit))

let recursive kept i n st =
    if i == n
    then st
    else
        let a = mk(i)
        in
            let r = kept(i + 1)(n)(st)
            in
                if i % 2 == 1
                then a
                else r

let base = mk(77)

let rows =
    [1
    |> mk
    |> bound(0)(5)
    |> show, 1
    |> mk
    |> bound(1)(5)
    |> show, 2
    |> mk
    |> swapped(0)(5)
    |> show, 2
    |> mk
    |> swapped(1)(5)
    |> show, 3
    |> mk
    |> three(0)(6)
    |> show, 3
    |> mk
    |> three(2)(6)
    |> show, 4
    |> mk
    |> matched(0)(6)
    |> show, 4
    |> mk
    |> matched(1)(6)
    |> show, 5
    |> mk
    |> renamed(0)(5)
    |> show, 6
    |> mk
    |> fresh(0)(6)
    |> show, 7
    |> mk
    |> kept(0)(4)
    |> show, 7
    |> mk
    |> kept(0)(1)
    |> show, base
    |> bound(0)(4)
    |> show, base
    |> bound(1)(4)
    |> show, base
    |> kept(0)(1)
    |> show, show(base)]

rows
|> Ashes.Text.join("#")
|> Ashes.IO.print
