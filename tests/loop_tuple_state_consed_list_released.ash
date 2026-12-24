// expect: 4t1:t1,t1,t1,t1,t2|1q:t1,q,q,t1,t2|2x!!:t2,x!,x,t2,t3|3t0:n,t0,t0,t0,t1|7a:s,b|9n3:c,n3,t8,t9
// A loop's tuple state whose list grows by a cell each round: the cell is built in the arena over the
// matched list, and gives back the references it took once the round's tuple is copied.
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (i, tx(i), [tx(i), tx(i + 1)])

let show v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive same j m a =
    if j >= m
    then a
    else
        same(j + 1)(m)(match a with
            | (k, s, js) -> (k + 1, s, s :: js))

let recursive literal j m a =
    if j >= m
    then a
    else
        literal(j + 1)(m)(match a with
            | (k, s, js) -> (k, "q", s :: js))

let recursive fresh j m a =
    if j >= m
    then a
    else
        fresh(j + 1)(m)(match a with
            | (k, s, js) -> (k, s + "!", s :: js))

let recursive two j m a =
    if j >= m
    then a
    else
        two(j + 1)(m)(match a with
            | (k, s, js) -> (k + 3, s, "n" :: s :: js))

let recursive some j m a =
    if j >= m
    then a
    else
        some(j + 1)(m)(match a with
            | (k, s, x :: js) -> (k, s, "s" :: js)
            | (k, s, []) -> (k, "e", []))

let recursive outer i n st =
    if i == n
    then st
    else
        outer(i + 1)(n)(match i
        |> mk
        |> same(0)(1) with
            | (k, _, js) ->
                (k, "n" + Ashes.Text.fromInt(i % 5), "c" :: "n" + Ashes.Text.fromInt(i % 5) :: (match js with
                    | _ :: t -> t
                    | [] -> [])))

let answers =
    [1
    |> mk
    |> same(0)(3), 1
    |> mk
    |> literal(0)(3), fresh(0)(2)((2, "x", [tx(2), tx(3)])), 0
    |> mk
    |> two(0)(1), some(0)(2)((7, "a", ["a", "b"])), 1
    |> mk
    |> outer(0)(9)]

answers
|> Ashes.Collection.List.map(show)
|> Ashes.Text.join("|")
|> Ashes.IO.print
