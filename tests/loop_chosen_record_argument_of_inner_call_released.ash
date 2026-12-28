// expect: t8:t8,t9 8|t8: 1|t6: 1|t7:t7,t8 7|k:t8,t9 8|t2:t2,t3 2
// A record chosen between branches is passed straight to a call inside a loop: the call borrows it,
// and the round releases it.
type Rec =
    | name: Str
    | jobs: List(Str)
    | num: Int

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = Rec(name = tx(i), jobs = [tx(i), tx(i + 1)], num = i)

let show (v: Rec) = v.name + ":" + Ashes.Text.join(",")(v.jobs) + " " + Ashes.Text.fromInt(v.num)

let recursive keep j m (a: Rec) =
    if j >= m
    then a
    else keep(j + 1)(m)(a)

let recursive strip j m (a: Rec) =
    if j >= m
    then a
    else strip(j + 1)(m)(Rec(name = a.name, jobs = [], num = 1))

let rename (a: Rec) = a with name = "k"

let recursive byIf i n (st: Rec) =
    if i == n
    then st
    else
        (if i == 3
        then st
        else mk(i))
        |> keep(0)(i % 3)
        |> byIf(i + 1)(n)

let recursive rebuilt i n (st: Rec) =
    if i == n
    then st
    else
        (if i == 3
        then st
        else mk(i))
        |> strip(0)(i % 3)
        |> rebuilt(i + 1)(n)

let recursive byMatch i n (st: Rec) =
    if i == n
    then st
    else
        (match i % 3 with
            | 0 -> mk(i)
            | 1 -> st
            | _ -> st)
        |> strip(0)(i % 2 + 1)
        |> byMatch(i + 1)(n)

let recursive named i n (st: Rec) =
    if i == n
    then st
    else
        let q = mk(i)
        in
            (if i == 8
            then st
            else q)
            |> keep(0)(i % 3)
            |> named(i + 1)(n)

let recursive once i n (st: Rec) =
    if i == n
    then st
    else
        (if i == 3
        then st
        else mk(i))
        |> rename
        |> once(i + 1)(n)

let recursive notLast i n (st: Rec) =
    if i == n
    then st
    else
        let r =
            (if i == 3
            then st
            else mk(i))
            |> keep(0)(1)
            |> notLast(i + 1)(n)
        in
            if i == 3
            then r
            else st

[1
|> mk
|> byIf(0)(9), 1
|> mk
|> rebuilt(0)(9), 1
|> mk
|> byMatch(0)(9), 1
|> mk
|> named(0)(9), 1
|> mk
|> once(0)(9), 2
|> mk
|> notLast(3)(6)]
|> Ashes.Collection.List.map(show)
|> Ashes.Text.join("|")
|> Ashes.IO.print
