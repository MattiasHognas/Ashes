// expect: q/t4:c1,t1,t2|p/t5:p,p,q,p,q,q,c1,c2,t2,t3|t1;t10|t4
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

let fs i =
    [i
    |> tx
    |> cl, i + 9
    |> tx
    |> cl]

let showAll v =
    v
    |> Ashes.Collection.List.map(given (f: Unit -> Str) -> f(Unit))
    |> Ashes.Text.join(";")

let recursive inner j m (a: Run) =
    if j >= m
    then a
    else inner(j + 1)(m)(Run(name = "p", go = a.go, jobs = a.name :: a.jobs))

let recursive loop i n (st: Run) =
    if i == n
    then st
    else
        (if i % 2 == 0
        then Run(name = "q", go = st.go, jobs = st.jobs)
        else st)
        |> inner(0)(i % 3)
        |> loop(i + 1)(n)

let recursive same j m (a: List(Unit -> Str)) =
    if j >= m
    then a
    else
        same(j + 1)(m)(match a with
            | f :: _ -> [f]
            | [] -> [])

let recursive heads i n (st: List(Unit -> Str)) =
    if i == n
    then st
    else
        (match fs(i) with
            | f :: _ -> [f]
            | [] -> [])
        |> same(0)(i % 3)
        |> heads(i + 1)(n)

let once =
    1
    |> mk
    |> loop(0)(1)
    |> show

let often =
    2
    |> mk
    |> loop(0)(6)
    |> show

let none =
    1
    |> fs
    |> heads(0)(0)
    |> showAll

let headed =
    2
    |> fs
    |> heads(0)(5)
    |> showAll

Ashes.IO.print(once + "|" + often + "|" + none + "|" + headed)
