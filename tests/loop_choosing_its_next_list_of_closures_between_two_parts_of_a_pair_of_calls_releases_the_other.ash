// expect: t905,t914/t900,t909/t901,t910/t902,t911/t904,t913 t0,t9/t0,t9/t0,t9/t0,t9/t10 t2,t11/t0,t9/t0,t9/t0,t9/ t4,t13/t4,t13/t4,t13/t4,t13/ 6006
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    if i % 4 == 3
    then []
    else
        [i
        |> tx
        |> cl, i + 9
        |> tx
        |> cl]

let show fs =
    fs
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(",")

let step i (st: List(Unit -> Str)) =
    if i % 3 == 2
    then st
    else mk(i)

let recursive paired i n st =
    if i == n
    then st
    else
        match (step(i)(st), step(i + 1)(st)) with
            | (a, b) ->
                paired(i + 1)(n)(if i % 2 == 0
                then a
                else b)

let recursive forked i n st =
    if i == n
    then st
    else
        match Ashes.Task.Parallel.both(given (_a) -> step(i)(st))(given (_b) -> step(i + 1)(st)) with
            | (a, b) ->
                forked(i + 1)(n)(if i % 2 == 0
                then a
                else b)

let recursive chosen i n st =
    if i == n
    then st
    else
        match (step(i)(st), step(i + 1)(st)) with
            | (a, b) ->
                let next =
                    match i % 4 with
                        | 0 -> a
                        | 1 -> b
                        | 2 -> st
                        | _ -> mk(i + 20)
                in chosen(i + 1)(n)(next)

let recursive tails i n st =
    if i == n
    then st
    else
        match (step(i)(st), step(i + 1)(st)) with
            | (a, b) ->
                tails(i + 1)(n)(match b with
                    | _ :: a -> a
                    | [] -> a)

let recursive inside i n st =
    if i == n
    then st
    else
        inside(i + 1)(n)(match (mk(i), mk(i + 1)) with
            | (a, b) ->
                if i % 2 == 0
                then a
                else b)

let walk n =
    show(905
    |> mk
    |> inside(0)(n)) + "/" + show(900
    |> mk
    |> paired(0)(n)) + "/" + show(901
    |> mk
    |> forked(0)(n)) + "/" + show(902
    |> mk
    |> chosen(0)(n)) + "/" + show(904
    |> mk
    |> tails(0)(n))

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)))

Ashes.IO.print(walk(0) + " " + walk(1) + " " + walk(2) + " " + walk(5) + " " + Ashes.Text.fromInt(rounds(0)(0)))
