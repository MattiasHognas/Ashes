// expect: k1,k2;k0,k0,k1;k0,k0,k1;k2,k2,k3;k1000,k1000,k1001|k1,k2;k0,k0,k1;k0,k0,k1;k2,k2,k3;k1000,k1000,k1001|k1,k2;k1,k2;k1,k2;k3,k3,k4;k999,k1000|k0,k0,k1;k1000,k1000,k1001|2;4;4;6;1502|1000
// A loop takes a list out of a variant it matches and hands on a cell over it as its state: in the
// arm's own call, bound by a let first, one of two lets chosen by an if, and in a pair. The state
// is an arena cell that borrows the counted list, so every round's list lives until the loop
// returns and is released there. 0, 1, 2, 3 and 1,001 rounds, each read after 1,000 further
// allocations; a state no longer read, and one collected into a list.
type Box =
    | Box(List(Str), Str)
    | Hollow

let key i = "k" + Ashes.Text.fromInt(i)

let box i =
    if i % 4 == 1
    then Hollow
    else
        i
        |> key
        |> Box([key(i), key(i + 1)])

let recursive direct i n st =
    if i == n
    then st
    else
        match box(i) with
            | Box(x, s) -> direct(i + 1)(n)(s :: x)
            | Hollow -> direct(i + 1)(n)(st)

let recursive bound i n st =
    if i == n
    then st
    else
        let next =
            match box(i) with
                | Box(x, s) -> s :: x
                | Hollow -> st
        in bound(i + 1)(n)(next)

let recursive chosen i n st =
    if i == n
    then st
    else
        let a =
            match box(i) with
                | Box(x, _) -> x
                | Hollow -> st
        in
            let b =
                match box(i + 1) with
                    | Box(x, s) -> s :: x
                    | Hollow -> st
            in
                chosen(i + 1)(n)(if i % 2 == 1
                then a
                else b)

let recursive paired i n st =
    if i == n
    then st
    else
        match (box(i), st) with
            | (Box(x, s), (_, k)) -> paired(i + 1)(n)((s :: x, k + 1))
            | (Hollow, (old, k)) -> paired(i + 1)(n)((old, k))

let recursive collected i n acc =
    if i == n
    then Ashes.Collection.List.length(acc)
    else
        match box(i) with
            | Box(x, s) -> collected(i + 1)(n)((s :: x) :: x :: acc)
            | Hollow -> collected(i + 1)(n)(acc)

let recursive churn n acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(key(n) :: acc)

let start = [key(1), key(2)]

let rounds = [0, 1, 2, 3, 1001]

let show loop =
    (let lists =
        Ashes.Collection.List.map(given (n) -> loop(0)(n)([key(1), key(2)]))(rounds)
    in
        let _noise = churn(1000)([])
        in
            lists
            |> Ashes.Collection.List.map(Ashes.Text.join(","))
            |> Ashes.Text.join(";"))

let pairState n =
    match paired(0)(n)((start, 0)) with
        | (xs, _) -> Ashes.Text.join(",")(xs)

let counts =
    [0, 1, 2, 3, 1000]
    |> Ashes.Collection.List.map(given (n) ->
        [start, start]
        |> collected(0)(n)
        |> Ashes.Text.fromInt)
    |> Ashes.Text.join(";")

Ashes.IO.print(show(direct) + "|" + show(bound) + "|" + show(chosen) + "|" + pairState(1) + ";" + pairState(1001) + "|" + counts + "|" + Ashes.Text.fromInt(churn(1000)([])))
