// expect: t77|t77|t136,t66|t114,t44|t114,t44|t33|t11|t11|t70,t00|a0#t77|t77|t136,t66|t114,t44|t114,t44|t33|t11|t11|t70,t00|a0#t7|t7|t13,t6|t11,t4|t11,t4|t3|t1|t1|t7,t0|a#t7,t7|t7,t7|t13,t6,t6|t11,t4,t4|t11,t4,t4|t3,t3|t1,t1|t1,t1|t7,t0,t0|a#13
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1)]

let fst p =
    match p with
        | (a, b) -> a + Ashes.Text.fromInt(b)

let pl p =
    match p with
        | (a, js) -> a + Ashes.Text.join("")(js)

let opt o =
    match o with
        | Some(s) -> s
        | None -> "-"

let recursive namedHead i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                let x = [(tx(i), i)]
                in
                    if i % 2 == 0
                    then
                        let p = (tx(i + 7), i)
                        in p :: x
                    else x
        in namedHead(i + 1)(n)(a)(st :: acc)

let recursive namedInList i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                let p = (tx(i), i)
                in
                    let x = [p]
                    in
                        if i % 2 == 0
                        then (tx(i + 7), i) :: x
                        else x
        in namedInList(i + 1)(n)(a)(st :: acc)

let recursive namedOption i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                let p =
                    i + 7
                    |> tx
                    |> Some
                in
                    let x =
                        [i
                        |> tx
                        |> Some]
                    in
                        if i % 2 == 0
                        then p :: x
                        else x
        in namedOption(i + 1)(n)(a)(st :: acc)

let recursive namedTwice i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                let p = tx(i)
                in
                    let x = [p, p]
                    in
                        if i % 2 == 0
                        then tx(i + 7) :: x
                        else x
        in namedTwice(i + 1)(n)(a)(st :: acc)

let recursive namedInPairs i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            if i % 3 == 2
            then st
            else
                let p = ls(i)
                in
                    let x = [(tx(i), p)]
                    in
                        if i % 2 == 0
                        then (tx(i + 7), p) :: x
                        else x
        in namedInPairs(i + 1)(n)(a)(st :: acc)

let showWith f ys =
    ys
    |> Ashes.Collection.List.map(given (y) ->
        y
        |> Ashes.Collection.List.map(f)
        |> Ashes.Text.join(","))
    |> Ashes.Text.join("|")

Ashes.IO.print(showWith(fst)(namedHead(0)(9)([("a", 0)])([])) + "#" + showWith(fst)(namedInList(0)(9)([("a", 0)])([])) + "#" + showWith(opt)(namedOption(0)(9)([Some("a")])([])) + "#" + showWith(given (s) -> s)(namedTwice(0)(9)(["a"])([])) + "#" + Ashes.Text.fromInt(Ashes.Text.length([]
|> namedInPairs(0)(90)([("a", [])])
|> showWith(pl)) / 100))
