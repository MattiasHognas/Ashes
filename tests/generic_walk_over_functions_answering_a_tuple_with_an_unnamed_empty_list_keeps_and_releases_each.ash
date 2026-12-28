// expect: 0t0:#1t1:#2t2: / 1t1:|0t0:#2t2:|1t1:#3t3:|2t2: / 1t1:#2t2:#3t3: / t7:#t8: / 3t3::#4t4:: / 5t5:a#6t6:a / t1:,t2: / t9,t9 / 2t2: / 41
let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = (i, tx(i), [tx(i), tx(i + 1)])

let show v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let showPair v =
    match v with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let showBoth v =
    match v with
        | (k, s, js, ks) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js) + ":" + Ashes.Text.join(",")(ks)

let recursive walkInto fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> walkInto(rest)(f(1) :: acc)

let recursive walkOver fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> f(1) :: walkOver(rest)(acc)

let apply f x = f(x)

let named i (st: (Int, Str, List(Str))) =
    (let a =
        let x = mk(i)
        in
            match x with
                | (k, s, _) -> (k, s, [])
    in a)

let bare i (st: (Int, Str, List(Str))) =
    match mk(i) with
        | (k, s, _) -> (k, s, [])

let pair i = (tx(i), [])

let both i = (i, tx(i), [], [])

let holding xs i = (i, tx(i), xs)

let captured n =
    (let st =
        n + 40
        |> mk
        |> named(n)
    in
        walkInto([given (x) -> st])([]))

let mixed n =
    (let st =
        n + 40
        |> mk
        |> named(n)
    in
        walkInto([given (x) -> st, given (x) -> named(n + x)(st)])([]))

let outer n =
    (let st =
        n + 40
        |> mk
        |> bare(n)
    in
        walkOver([given (x) -> bare(n + x)(st)])([]))

let pairs n =
    walkOver([given (x) -> pair(n + x)])([])

let boths n =
    walkInto([given (x) -> both(n + x)])([])

let filled n =
    walkInto([given (x) -> holding(["a"])(n + x)])([])

let rows showOne vs =
    vs
    |> Ashes.Collection.List.map(showOne)
    |> Ashes.Text.join("|")

let lines showOne vss =
    vss
    |> Ashes.Collection.List.map(rows(showOne))
    |> Ashes.Text.join("#")

let first = lines(show)([captured(0), captured(1), captured(2)])

let second = lines(show)([mixed(0), mixed(1), mixed(2)])

let third = lines(show)([outer(0), outer(1), outer(2)])

let fourth = lines(showPair)([pairs(6), pairs(7)])

let fifth = lines(showBoth)([boths(2), boths(3)])

let sixth = lines(show)([filled(4), filled(5)])

let seventh =
    [apply(pair)(1), apply(pair)(2)]
    |> Ashes.Collection.List.map(showPair)
    |> Ashes.Text.join(",")

let eighth =
    match apply(pair)(9) with
        | (s, _) -> s + "," + s

let ninth =
    2
    |> apply(given (x) ->
        0
        |> mk
        |> bare(x))
    |> show

let recursive rounds i acc =
    if i == 10
    then acc
    else
        rounds(i + 1)(acc + Ashes.Collection.List.length(mixed(i)) + Ashes.Collection.List.length(outer(i)))

[first, second, third, fourth, fifth, sixth, seventh, eighth, ninth, 11
|> rounds(0)
|> Ashes.Text.fromInt]
|> Ashes.Text.join(" / ")
|> Ashes.IO.print
