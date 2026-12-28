// expect: p/t0:t0-t1,q/t0+t1:,r/t0t0:,pt0,t900/t903:t900-t901,t901/t904:t901-t902 p/t1:t1-t2,q/t1+t2:,r/t1t1:,pt1,p/t0:t0-t1,g/t0:t0-t1 p/t7:t7-t8,q/t7+t8:,r/t7t7:,pt7,p/t6:t6-t7,g/t4:t4-t5
type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    Run(name = tx(i), go = i + 3
    |> tx
    |> cl, jobs = [tx(i), tx(i + 1)])

let show v = v.name + "/" + v.go(Unit) + ":" + Ashes.Text.join("-")(v.jobs)

let overText i =
    (let x = mk(i)
    in
        let s = x.name
        in
            Run(name = "p", go = given (u: Unit) -> s, jobs = x.jobs))

let overList i =
    (let x = mk(i)
    in
        let js = x.jobs
        in
            Run(name = "q", go = given (u: Unit) -> Ashes.Text.join("+")(js), jobs = []))

let overAlias i =
    (let x = mk(i)
    in
        let t = x.name
        in
            let s = t
            in
                Run(name = "r", go = given (u: Unit) -> s + x.name, jobs = []))

let inTuple i =
    (let x = mk(i)
    in
        let s = x.name
        in
            ("p", given (u: Unit) -> s))

let showTuple i =
    match inTuple(i) with
        | (a, h) -> a + h(Unit)

let step i (st: Run) =
    (let a = overText(i)
    in
        if i % 2 == 0
        then a
        else st)

let recursive loop i n st =
    if i == n
    then st
    else
        st
        |> step(i)
        |> loop(i + 1)(n)

let recursive ping i n st =
    if i == n
    then st
    else
        pong(i + 1)(n)(if i % 4 == 2
        then st
        else
            let x = mk(i)
            in
                let s = x.name
                in
                    Run(name = "g", go = given (u: Unit) -> s, jobs = x.jobs))
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let all n =
    Ashes.Text.join(",")([n
    |> overText
    |> show, n
    |> overList
    |> show, n
    |> overAlias
    |> show, showTuple(n), 900
    |> mk
    |> loop(0)(n)
    |> show, 901
    |> mk
    |> ping(0)(n)
    |> show])

Ashes.IO.print(all(0) + " " + all(1) + " " + all(7))
