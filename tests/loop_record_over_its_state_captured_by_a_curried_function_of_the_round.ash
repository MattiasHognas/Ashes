// expect: t4/t4:#t4/t4:c2,t1,t2#t4/t4:#t5c/t4:#t4/t7:c5,t4,t5#t0/t7:c5,t4,t5
// A record over a part of the loop's state, read by a function of the round with several parameters.
type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn k n acc =
    match n with
        | 0 -> acc
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k + n) :: acc)

let ls i = churn(i)(i % 3)([tx(i), tx(i + 1)])

let cl s =
    given (u: Unit) -> s

let mk i =
    Run(name = tx(i), go = i + 3
    |> tx
    |> cl, jobs = ls(i))

let show (v: Run) = v.name + "/" + v.go(Unit) + ":" + Ashes.Text.join(",")(v.jobs)

let recursive two i n st =
    if i == n
    then st
    else
        let q = Run(name = tx(i), go = st.go, jobs = [])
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
                |> two(i + 1)(n)

let recursive three i n st =
    if i == n
    then st
    else
        let q = Run(name = tx(i), go = st.go, jobs = st.jobs)
        in
            let recursive inner j m a =
                if j == m
                then a
                else
                    inner(j + 1)(m)(if j == 0
                    then q
                    else a)
            in
                st
                |> inner(i % 2)(2)
                |> three(i + 1)(n)

let recursive staged i n st =
    if i == n
    then st
    else
        let q = Run(name = tx(i), go = st.go, jobs = [])
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                let from = inner(i % 2)
                in
                    st
                    |> from
                    |> staged(i + 1)(n)

let recursive called i n st =
    if i == n
    then st
    else
        let q = Run(name = tx(i), go = st.go, jobs = [])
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
                    called(i + 1)(n)(if i % 2 == 0
                    then inner(1)(b)
                    else Run(name = b.name + "c", go = b.go, jobs = st.jobs))

let rows =
    [1
    |> mk
    |> two(0)(5)
    |> show, 1
    |> mk
    |> three(0)(6)
    |> show, 1
    |> mk
    |> staged(0)(5)
    |> show, 1
    |> mk
    |> called(0)(6)
    |> show, 4
    |> mk
    |> two(0)(0)
    |> show, 4
    |> mk
    |> three(0)(1)
    |> show]

rows
|> Ashes.Text.join("#")
|> Ashes.IO.print
