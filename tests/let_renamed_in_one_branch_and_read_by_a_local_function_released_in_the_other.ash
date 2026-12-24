// expect: t0,t1|c1,t4,t5|c1,c2,t2,t3|c1,t4,t5/t6,t7;t3,t4;t0,t1
let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let ls i = churn(i % 3)([tx(i), tx(i + 1)])

let show v = Ashes.Text.join(",")(v)

let recursive named i n st =
    if i == n
    then st
    else
        let y = ls(i)
        in
            if i % 2 == 0
            then
                let q = y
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
                        |> named(i + 1)(n)
            else named(i + 1)(n)(st)

let recursive matched i n st =
    if i == n
    then st
    else
        match (ls(i), i) with
            | (x, k) ->
                if k % 2 == 0
                then
                    let q = x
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
                            |> inner(1)
                            |> matched(i + 1)(n)
                else
                    let q = st
                    in
                        let recursive inner j a =
                            if j == 2
                            then a
                            else
                                inner(j + 1)(if j == 0
                                then q
                                else a)
                        in
                            x
                            |> inner(0)
                            |> matched(i + 1)(n)

let recursive kept i n st fs =
    if i == n
    then
        let read =
            Ashes.Collection.List.map(given (f: Unit -> Str) -> f(Unit))(fs)
        in show(st) + "/" + Ashes.Text.join(";")(read)
    else
        let y = ls(i)
        in
            if i % 3 == 0
            then
                let q = y
                in
                    kept(i + 1)(n)(st)((given (u: Unit) -> show(q)) :: fs)
            else
                if i % 3 == 1
                then kept(i + 1)(n)(y)(fs)
                else kept(i + 1)(n)(st)(fs)

let r1 =
    2
    |> ls
    |> named(0)(1)
    |> show

let r2 =
    2
    |> ls
    |> named(0)(6)
    |> show

let r3 =
    2
    |> ls
    |> matched(0)(5)
    |> show

let r4 =
    kept(0)(7)(ls(1))([])

Ashes.IO.print(r1 + "|" + r2 + "|" + r3 + "|" + r4)
