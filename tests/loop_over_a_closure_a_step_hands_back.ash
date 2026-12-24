// expect: t900,t901,t902,t903,t904,t905,t906,t907 t900,t901,t902,t903,t904,t0,t906,t907 t900,t901,t5,t4,t904...,t5,t906,t907
capability Hop =
    | hop : Int -> Str

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let back i (st: Unit -> Str) = st

let backFirst (st: Unit -> Str) i = st

let some i (st: Unit -> Str) =
    if i % 2 == 0
    then st
    else mk(i)

let matched i (st: Unit -> Str) =
    match (mk(i), tx(i)) with
        | (x, _) ->
            if i % 3 == 1
            then x
            else st

let wrapped i (st: Unit -> Str) =
    if i % 2 == 0
    then st
    else
        given (u: Unit) -> st(u) + "."

let handled i (st: Unit -> Str) =
    handle let q = perform Hop.hop(i)
    in
        let a =
            match (mk(i), q) with
                | (x, _) -> st
        in
            if i % 2 == 0
            then a
            else st with
        | Hop.hop(j) ->
            j
            |> tx
            |> resume

let recursive backLoop i n st =
    if i == n
    then st
    else
        st
        |> back(i)
        |> backLoop(i + 1)(n)

let recursive firstLoop i n st =
    if i == n
    then st
    else
        i
        |> backFirst(st)
        |> firstLoop(i + 1)(n)

let recursive someLoop i n st =
    if i == n
    then st
    else
        st
        |> some(i)
        |> someLoop(i + 1)(n)

let recursive matchedLoop i n st =
    if i == n
    then st
    else
        st
        |> matched(i)
        |> matchedLoop(i + 1)(n)

let recursive wrappedLoop i n st =
    if i == n
    then st
    else
        st
        |> wrapped(i)
        |> wrappedLoop(i + 1)(n)

let recursive letLoop i n st =
    if i == n
    then st
    else
        letLoop(i + 1)(n)(let x = mk(i)
        in back(i)(x))

let recursive twiceLoop i n st =
    if i == n
    then st
    else
        st
        |> back(i)
        |> back(i)
        |> twiceLoop(i + 1)(n)

let recursive handledLoop i n st =
    if i == n
    then st
    else
        st
        |> handled(i)
        |> handledLoop(i + 1)(n)

let all n =
    [900
    |> mk
    |> backLoop(0)(n), 901
    |> mk
    |> firstLoop(0)(n), 902
    |> mk
    |> someLoop(0)(n), 903
    |> mk
    |> matchedLoop(0)(n), 904
    |> mk
    |> wrappedLoop(0)(n), 905
    |> mk
    |> letLoop(0)(n), 906
    |> mk
    |> twiceLoop(0)(n), 907
    |> mk
    |> handledLoop(0)(n)]
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(",")

Ashes.IO.print(all(0) + " " + all(1) + " " + all(6))
