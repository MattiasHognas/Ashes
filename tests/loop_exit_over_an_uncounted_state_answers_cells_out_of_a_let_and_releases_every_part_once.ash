// expect: t900:t900 # t1:t1,t1:t2 # N:t0 # t2:,t902:t3 # 6936
type Named =
    | Named(Str, List(Str))
    | Nobody

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    if i % 4 == 3
    then []
    else [(tx(i), [tx(i + 1)]), (tx(i + 50), [])]

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let showPair p =
    match p with
        | (s, js) -> s + ":" + Ashes.Text.join(";")(js)

let showPairs ps =
    ps
    |> Ashes.Collection.List.map(showPair)
    |> Ashes.Text.join(",")

let showNamed v =
    match v with
        | Named(s, js) -> "N:" + Ashes.Text.join(";")(s :: js)
        | Nobody -> "-"

let recursive tupled i n st =
    if i == n
    then
        let w =
            (match st with
                | (s, _) :: _ -> [(s, [s])]
                | [] -> [], i)
        in
            match w with
                | (a, _) -> a
    else
        match mks(i) with
            | x :: _ ->
                tupled(i + 1)(n)(if i % 2 == 0
                then x
                else st)
            | [] -> tupled(i + 1)(n)(st)

let recursive bound i n st =
    if i == n
    then
        let w =
            match st with
                | (s, js) :: _ -> [(s, [s]), (s, js)]
                | [] -> []
        in w
    else
        match mks(i) with
            | x :: _ ->
                bound(i + 1)(n)(if i % 2 == 0
                then st
                else x)
            | [] -> bound(i + 1)(n)(st)

let recursive built i n st =
    if i == n
    then
        let w =
            (match st with
                | (s, _) :: _ -> Named(s)([])
                | [] -> Nobody, i)
        in
            match w with
                | (a, _) -> a
    else
        match mks(i) with
            | x :: _ ->
                built(i + 1)(n)(if i % 2 == 0
                then x
                else st)
            | [] -> built(i + 1)(n)(st)

let recursive consed i n st =
    if i == n
    then
        let w =
            (match st with
                | (s, js) :: _ -> (s, []) :: [("t902", js)]
                | [] -> [], i)
        in
            match w with
                | (a, _) -> a
    else
        match mks(i) with
            | x :: _ ->
                consed(i + 1)(n)(if i % 2 == 0
                then x
                else st)
            | [] -> consed(i + 1)(n)(st)

let one =
    900
    |> mk
    |> tupled(0)(0)
    |> showPairs

let two =
    900
    |> mk
    |> bound(0)(2)
    |> showPairs

let three =
    900
    |> mk
    |> built(0)(1)
    |> showNamed

let four =
    900
    |> mk
    |> consed(0)(3)
    |> showPairs

let recursive rounds i total =
    if i == 0
    then total
    else
        rounds(i - 1)(total + Ashes.Text.byteLength(900
        |> mk
        |> tupled(0)(i % 7)
        |> showPairs) + Ashes.Text.byteLength(900
        |> mk
        |> bound(0)(i % 7)
        |> showPairs) + Ashes.Text.byteLength(900
        |> mk
        |> built(0)(i % 7)
        |> showNamed) + Ashes.Text.byteLength(900
        |> mk
        |> consed(0)(i % 7)
        |> showPairs))

Ashes.IO.print(one + " # " + two + " # " + three + " # " + four + " # " + Ashes.Text.fromInt(rounds(200)(0)))
