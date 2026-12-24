// expect: t4#t4#t13;t4#t4#t3;t3#t5;t5#t1;t4#t8#t3;t12
// A branch builds a list around a closure it matched, handed to a function answering its argument.
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let sf f = f(Unit)

let mk i =
    [i
    |> tx
    |> cl, i + 9
    |> tx
    |> cl]

let show (v: List(Unit -> Str)) =
    v
    |> Ashes.Collection.List.map(sf)
    |> Ashes.Text.join(";")

let recursive inner j m (a: List(Unit -> Str)) =
    if j >= m
    then a
    else inner(j + 1)(m)(a)

let recursive literal i n st =
    if i == n
    then st
    else
        (match mk(i) with
            | f :: _ -> [f]
            | [] -> [])
        |> inner(0)(i % 3)
        |> literal(i + 1)(n)

let recursive consed i n st =
    if i == n
    then st
    else
        (match mk(i) with
            | f :: _ -> f :: []
            | [] -> [])
        |> inner(0)(i % 3)
        |> consed(i + 1)(n)

let recursive both i n st =
    if i == n
    then st
    else
        (match mk(i) with
            | f :: g :: _ -> [g, f]
            | _ -> [])
        |> inner(0)(i % 3)
        |> both(i + 1)(n)

let recursive chosen i n st =
    if i == n
    then st
    else
        (match mk(i) with
            | f :: _ ->
                if i % 2 == 0
                then [f]
                else st
            | [] -> [])
        |> inner(0)(i % 3)
        |> chosen(i + 1)(n)

let recursive bound i n st =
    if i == n
    then st
    else
        let r =
            inner(0)(i % 3)(match mk(i) with
                | f :: _ -> [f, f]
                | [] -> [])
        in
            bound(i + 1)(n)(if i % 3 == 1
            then st
            else r)

let recursive ofState i n st =
    if i == n
    then st
    else
        (match st with
            | f :: _ ->
                [f, i
                |> tx
                |> cl]
            | [] ->
                [i
                |> tx
                |> cl])
        |> inner(0)(i % 3)
        |> ofState(i + 1)(n)

let once i =
    inner(0)(1)(match mk(i) with
        | f :: _ -> [f]
        | [] -> [])

let rows =
    [1
    |> mk
    |> literal(0)(5)
    |> show, 1
    |> mk
    |> consed(0)(5)
    |> show, 1
    |> mk
    |> both(0)(5)
    |> show, 1
    |> mk
    |> chosen(0)(6)
    |> show, 1
    |> mk
    |> bound(0)(5)
    |> show, 1
    |> mk
    |> bound(0)(6)
    |> show, 1
    |> mk
    |> ofState(0)(5)
    |> show, 8
    |> once
    |> show, 3
    |> mk
    |> literal(0)(0)
    |> show]

rows
|> Ashes.Text.join("#")
|> Ashes.IO.print
