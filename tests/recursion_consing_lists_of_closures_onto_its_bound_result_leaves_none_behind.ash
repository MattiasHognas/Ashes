// expect: t900;t909|t900;t909|t1;t10|t2;t11 t0;t9|t1;t10|t2;t11|t2;t11 t900;t909|t900;t909|t1;t10|t2;t11 2:t0;t9|t1;t10 t0;t9|t0;t9 t5;t14 t7;t16|t8;t17#1000 8004 21
// Recursions answering a list of lists of closures that are no tail call modulo a cons: the own
// call's result is bound first, consed onto after a choice between the round's list and the one
// before, returned from the arms of a match, beside a count in a pair, by a function that keeps a
// list twice, and through a function that cannot name its callee. The results are read after a
// thousand further allocations; a long run and lists of many closures share what they keep.
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    [i
    |> tx
    |> cl, i + 9
    |> tx
    |> cl]

let recursive bound i n st =
    if i == n
    then [st]
    else
        let r = mk(i)
        in
            let more = bound(i + 1)(n)(r)
            in r :: more

let recursive chosen i n st =
    if i == n
    then [st]
    else
        let r =
            if i % 3 == 0
            then st
            else mk(i)
        in st :: chosen(i + 1)(n)(r)

let op i =
    if i % 4 == 3
    then None
    else
        i
        |> mk
        |> Some

let recursive matched i n st =
    if i == n
    then [st]
    else
        match op(i) with
            | Some(x) ->
                let r =
                    if i % 3 == 0
                    then st
                    else x
                in st :: matched(i + 1)(n)(r)
            | None -> st :: matched(i + 1)(n)(st)

let recursive counted i n =
    if i == n
    then (0, [])
    else
        match counted(i + 1)(n) with
            | (c, rows) -> (c + 1, mk(i) :: rows)

let twice xs = [xs, xs]

let apply f x = f(x)

let show v =
    v
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(";")

let rows vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive many n acc =
    if n == 0
    then acc
    else
        many(n - 1)(cl(tx(n)) :: acc)

let recursive wide i n st =
    if i == n
    then [st]
    else
        let more = wide(i + 1)(n)(st)
        in st :: more

let recursive sum vs acc =
    match vs with
        | [] -> acc
        | v :: rest -> sum(rest)(acc + Ashes.Collection.List.length(v))

let a =
    900
    |> mk
    |> matched(0)(3)

let b =
    900
    |> mk
    |> bound(0)(3)

let c =
    900
    |> mk
    |> chosen(0)(3)

let d = counted(0)(2)

let e =
    0
    |> mk
    |> twice

let f =
    apply(given (n) ->
        5
        |> mk
        |> bound(5)(n))(5)

let g =
    7
    |> mk
    |> apply(twice)

let h =
    match g with
        | x :: _ -> x :: [mk(8)]
        | [] -> []

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let pair p =
    match p with
        | (n, vs) -> Ashes.Text.fromInt(n) + ":" + rows(vs)

let long =
    sum([]
    |> many(4)
    |> wide(0)(2000))(0)

let first =
    900
    |> mk
    |> bound(0)(20)
    |> Ashes.Collection.List.length

Ashes.IO.print(rows(a) + " " + rows(b) + " " + rows(c) + " " + pair(d) + " " + rows(e) + " " + rows(f) + " " + rows(h) + "#" + Ashes.Text.fromInt(noise) + " " + Ashes.Text.fromInt(long) + " " + Ashes.Text.fromInt(first))
