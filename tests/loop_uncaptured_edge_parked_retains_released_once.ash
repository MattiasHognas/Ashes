// expect: p/t903:t900,t901#3287
type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn k n acc =
    match n with
        | 0 -> acc
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k) + "x" + Ashes.Text.fromInt(n) :: acc)

let ls i =
    if i % 5 == 4
    then []
    else churn(i)(i % 3)([tx(i), tx(i + 1)])

let cl s =
    given (u: Unit) -> s

let mk i =
    Run(name = tx(i), go = i + 3
    |> tx
    |> cl, jobs = ls(i))

let show v = v.name + "/" + v.go(Unit) + ":" + Ashes.Text.join(",")(v.jobs)

let pr i = (tx(i), mk(i))

let recursive loop2 i n st =
    if i == n
    then st
    else
        let q =
            match pr(i) with
                | (_, x) -> Run(name = "p", go = st.go, jobs = st.jobs)
        in
            if i % 2 == 1
            then
                loop2(i + 1)(n)(if i % 3 == 0
                then q
                else st)
            else
                let recursive inner2 j a =
                    if j == 2
                    then a
                    else
                        inner2(j + 1)(if j == 0
                        then q
                        else a)
                in
                    st
                    |> inner2(0)
                    |> loop2(i + 1)(n)

let walk2 n =
    900
    |> mk
    |> loop2(0)(n)

let recursive rounds2 i acc =
    if i == 200
    then acc
    else
        rounds2(i + 1)(acc + Ashes.Text.byteLength(i % 7
        |> walk2
        |> show))

Ashes.IO.print(show(walk2(3)) + "#" + Ashes.Text.fromInt(rounds2(0)(0)))
