// expect: t3:t3,t43#t3:t3,t43#t10:c11,t10,t1110#t8:c9,c10,t8,t98#t6:t6,t76#t8:c9,c10,t8,t98#t8:c9,c10,t8,t98#t4:c5,t4,t54#t4:c5,t4,t54
// A record chosen in a let that is written straight as a call's argument.
type Rec =
    | name: Str
    | jobs: List(Str)
    | num: Int

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive churn k n acc =
    match n with
        | 0 -> acc
        | _ -> churn(k)(n - 1)("c" + Ashes.Text.fromInt(k + n) :: acc)

let ls i = churn(i)(i % 3)([tx(i), tx(i + 1)])

let mk i = Rec(name = tx(i), jobs = ls(i), num = i)

let show (v: Rec) = v.name + ":" + Ashes.Text.join(",")(v.jobs) + Ashes.Text.fromInt(v.num)

let recursive inner j m (a: Rec) =
    if j >= m
    then a
    else inner(j + 1)(m)(a)

let recursive named i n (st: Rec) =
    if i == n
    then st
    else
        (let q =
            if i % 3 == 1
            then st
            else mk(i)
        in q)
        |> inner(0)(i % 3)
        |> named(i + 1)(n)

let recursive renamed i n (st: Rec) =
    if i == n
    then st
    else
        (let q =
            match i % 3 with
                | 1 -> st
                | _ -> mk(i)
        in
            let r = q
            in r)
        |> inner(0)(i % 3)
        |> renamed(i + 1)(n)

let recursive nested i n (st: Rec) =
    if i == n
    then st
    else
        (let q =
            let p =
                if i % 4 == 1
                then mk(i + 5)
                else st
            in p
        in q)
        |> inner(0)(i % 3)
        |> nested(i + 1)(n)

let recursive beside i n (st: Rec) =
    if i == n
    then st
    else
        (let z = i + 2
        in
            let q =
                if i % 2 == 1
                then st
                else mk(z)
            in q)
        |> inner(0)(i % 3)
        |> beside(i + 1)(n)

let recursive read i n (st: Rec) =
    if i == n
    then st
    else
        (let q =
            if i % 3 == 1
            then st
            else mk(i)
        in
            let z = q.num + i
            in
                if z % 5 == 1
                then st
                else q)
        |> inner(0)(i % 2)
        |> read(i + 1)(n)

let recursive partly i n (st: Rec) =
    if i == n
    then st
    else
        (let q =
            if i % 3 == 1
            then st
            else mk(i)
        in
            let z = q.num + 1
            in q)
        |> inner(0)(i % 2)
        |> partly(i + 1)(n)

let recursive shadowed i n (st: Rec) =
    if i == n
    then st
    else
        (let q =
            if i % 3 == 1
            then st
            else mk(i)
        in
            let q =
                if i % 5 == 1
                then mk(i + 7)
                else q
            in q)
        |> inner(0)(i % 2)
        |> shadowed(i + 1)(n)

let row run =
    Ashes.Text.join("|")([1
    |> mk
    |> run(0)(0)
    |> show, 2
    |> mk
    |> run(0)(1)
    |> show, 3
    |> mk
    |> run(0)(9)
    |> show])

let rows =
    [1
    |> mk
    |> named(0)(4)
    |> show, 1
    |> mk
    |> renamed(0)(5)
    |> show, 1
    |> mk
    |> nested(0)(6)
    |> show, 1
    |> mk
    |> beside(0)(7)
    |> show, 1
    |> mk
    |> read(0)(9)
    |> show, 1
    |> mk
    |> partly(0)(9)
    |> show, 1
    |> mk
    |> shadowed(0)(9)
    |> show, 4
    |> mk
    |> named(0)(0)
    |> show, 4
    |> mk
    |> nested(3)(3)
    |> show]

rows
|> Ashes.Text.join("#")
|> Ashes.IO.print
