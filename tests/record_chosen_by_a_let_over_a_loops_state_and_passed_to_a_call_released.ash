// expect: q/t4:c1,t1,t2|p/t5:c1,c2,t2,t3|p/p:t3,t4|q/t7:c1,t4,t5|q/t5:c1,c2,t2,t3
type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let ls i = churn(i % 3)([tx(i), tx(i + 1)])

let cl s =
    given (u: Unit) -> s

let mk i =
    (let go =
        i + 3
        |> tx
        |> cl
    in Run(name = tx(i), go = go, jobs = ls(i)))

let show (v: Run) = v.name + "/" + v.go(Unit) + ":" + Ashes.Text.join(",")(v.jobs)

let recursive inner j m (a: Run) =
    if j >= m
    then a
    else inner(j + 1)(m)(Run(name = "p", go = a.go, jobs = a.jobs))

let recursive chosen i n (st: Run) =
    if i == n
    then st
    else
        let a =
            if i % 2 == 0
            then Run(name = "q", go = st.go, jobs = st.jobs)
            else st
        in
            a
            |> inner(0)(i % 3)
            |> chosen(i + 1)(n)

let recursive nested i n (st: Run) =
    if i == n
    then st
    else
        let a =
            let s = st.name
            in
                Run(name = "p", go = given (u: Unit) -> s, jobs = st.jobs)
        in
            let b = a
            in
                b
                |> inner(0)(i % 3)
                |> nested(i + 1)(n)

let recursive handed i n (st: Run) =
    if i == n
    then st
    else
        let a =
            if i % 2 == 0
            then Run(name = "q", go = st.go, jobs = st.jobs)
            else st
        in
            if i % 3 == 0
            then handed(i + 1)(n)(a)
            else
                handed(i + 1)(n)(if i == 4
                then a
                else mk(i))

let r1 =
    1
    |> mk
    |> chosen(0)(1)
    |> show

let r2 =
    2
    |> mk
    |> chosen(0)(6)
    |> show

let r3 =
    3
    |> mk
    |> nested(0)(5)
    |> show

let r4 =
    4
    |> mk
    |> handed(0)(1)
    |> show

let r5 =
    4
    |> mk
    |> handed(0)(5)
    |> show

Ashes.IO.print(r1 + "|" + r2 + "|" + r3 + "|" + r4 + "|" + r5)
