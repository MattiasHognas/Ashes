// expect: 4t4:#4t4m:#6t6:#1t1:c2,t1,t2#4t4:#4t4:#4t4:c5,t4,t5#0t0:
// A function of the round answers a tuple around it whose empty list has no element type yet.
let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn k n acc =
    match n with
        | 0 -> acc
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k + n) :: acc)

let ls i = churn(i)(i % 3)([tx(i), tx(i + 1)])

let mk i = (i, tx(i), ls(i))

let show (v: (Int, Str, List(Str))) =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive chosen i n st =
    if i == n
    then st
    else
        let q =
            match mk(i) with
                | (k, s, _) -> (k, s, [])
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
                |> inner(0)
                |> chosen(i + 1)(n)

let recursive matched i n st =
    if i == n
    then st
    else
        let q =
            match mk(i) with
                | (k, s, _) -> (k, s + "m", [])
        in
            let recursive inner j a =
                if j == 3
                then a
                else
                    inner(j + 1)(match j with
                        | 1 -> q
                        | _ -> a)
            in
                st
                |> inner(i % 3)
                |> matched(i + 1)(n)

let recursive bound i n st =
    if i == n
    then st
    else
        let q =
            match mk(i) with
                | (k, s, _) -> (k, s, [])
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    let b =
                        if j == 0
                        then q
                        else a
                    in inner(j + 1)(b)
            in
                st
                |> inner(i % 2)
                |> bound(i + 1)(n)

let recursive never i n st =
    if i == n
    then st
    else
        let q =
            match mk(i) with
                | (k, s, _) -> (k, s, [])
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 7
                    then q
                    else a)
            in
                st
                |> inner(0)
                |> never(i + 1)(n)

let recursive answered i n st =
    if i == n
    then st
    else
        let q =
            match mk(i) with
                | (k, s, _) -> (k, s, [])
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

let recursive twice i n st =
    if i == n
    then st
    else
        let q =
            match mk(i) with
                | (k, s, _) -> (k, s, [])
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                let b = inner(0)(st)
                in
                    twice(i + 1)(n)(if i % 2 == 0
                    then inner(1)(b)
                    else inner(0)(b))

let rows =
    [1
    |> mk
    |> chosen(0)(5)
    |> show, 1
    |> mk
    |> matched(0)(6)
    |> show, 1
    |> mk
    |> bound(0)(7)
    |> show, 1
    |> mk
    |> never(0)(4)
    |> show, 1
    |> mk
    |> answered(0)(6)
    |> show, 1
    |> mk
    |> twice(0)(5)
    |> show, 4
    |> mk
    |> chosen(0)(0)
    |> show, 4
    |> mk
    |> answered(0)(1)
    |> show]

rows
|> Ashes.Text.join("#")
|> Ashes.IO.print
