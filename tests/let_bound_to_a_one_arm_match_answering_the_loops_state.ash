// expect: t900,t900,t901,,t900t901,t902,Ot900,t901,t900t901t902,t903,t900t901,t900,t901,t900 # t900,t900,t901,,t900t901,t902,Et5,t900t901t902,t903,t900t901,t900,t901,t900
type Run =
    | name: Str
    | go: Unit -> Str
    | jobs: List(Str)

type Held =
    | Fn(Str, Unit -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let cl s =
    given (u: Unit) -> s

let join parts = Ashes.Text.join(",")(parts)

let recursive textLoop i n (st: Str) =
    if i == n
    then st
    else
        let a =
            match (tx(i), i) with
                | (_, k) -> st
        in
            textLoop(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let recursive listLoop i n (st: List(Str)) =
    if i == n
    then join(st)
    else
        let a =
            match (tx(i), ls(i)) with
                | (_, x) -> st
        in listLoop(i + 1)(n)(a)

let recursive pairLoop i n (st: (Str, List(Str))) =
    if i == n
    then
        match st with
            | (s, js) -> s + join(js)
    else
        let a =
            match (tx(i), ls(i)) with
                | (_, x) -> st
        in
            let b = a
            in
                pairLoop(i + 1)(n)(if i % 2 == 0
                then b
                else st)

let recursive resultLoop i n (st: Result(Str, List(Str))) =
    if i == n
    then
        match st with
            | Ok(js) -> "O" + join(js)
            | Error(e) -> "E" + e
    else
        let a =
            match (tx(i), i
            |> ls
            |> Ok) with
                | (_, x) -> st
        in
            resultLoop(i + 1)(n)(if i % 3 == 2
            then
                i
                |> tx
                |> Error
            else a)

let recursive recordLoop i n (st: Run) =
    if i == n
    then st.name + st.go(Unit) + join(st.jobs)
    else
        let a =
            match (tx(i), i) with
                | (_, k) -> st
        in
            recordLoop(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let recursive heldLoop i n (st: Held) =
    if i == n
    then
        match st with
            | Fn(s, f) -> s + f(Unit)
            | Plain(s) -> s
    else
        let a =
            match (i
            |> tx
            |> Plain, tx(i)) with
                | (x, _) -> st
        in
            heldLoop(i + 1)(n)(if i % 2 == 0
            then a
            else st)

let recursive closuresLoop i n (st: List(Unit -> Str)) =
    if i == n
    then
        st
        |> Ashes.Collection.List.map(given (f) -> f(Unit))
        |> join
    else
        let a =
            match (tx(i), i) with
                | (_, k) -> st
        in closuresLoop(i + 1)(n)(a)

let recursive nestedLoop i n (st: Maybe(Str)) =
    if i == n
    then
        match st with
            | Some(s) -> s
            | None -> "none"
    else
        let a =
            match (tx(i), i) with
                | (_, k) ->
                    if k % 2 == 0
                    then st
                    else st
        in nestedLoop(i + 1)(n)(a)

let all n =
    join([900
    |> tx
    |> textLoop(0)(n), 900
    |> ls
    |> listLoop(0)(n), listLoop(0)(n)([]), pairLoop(0)(n)((tx(900), ls(901))), 900
    |> ls
    |> Ok
    |> resultLoop(0)(n), recordLoop(0)(n)(Run(name = tx(900), go = 901
    |> tx
    |> cl, jobs = ls(902))), 901
    |> tx
    |> cl
    |> Fn(tx(900))
    |> heldLoop(0)(n), closuresLoop(0)(n)([900
    |> tx
    |> cl, 901
    |> tx
    |> cl]), 900
    |> tx
    |> Some
    |> nestedLoop(0)(n)])

Ashes.IO.print(all(2) + " # " + all(7))
