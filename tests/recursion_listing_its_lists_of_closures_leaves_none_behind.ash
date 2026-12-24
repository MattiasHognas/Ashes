// expect: t9;t18|t9.|t9..|t9...#t9;t18|t0;t9;t18|t1;t0;t9;t18#t9;t18#159
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    [i
    |> tx
    |> cl, i + 9
    |> tx
    |> cl]

let show v =
    v
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(";")

let showAll vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let recursive wrapped i n st =
    if i == n
    then [st]
    else
        st :: wrapped(i + 1)(n)(match st with
            | f :: _ ->
                [given (u: Unit) -> f(Unit) + "."]
            | [] -> [])

let recursive grown i n st =
    if i == n
    then [st]
    else
        match mk(i) with
            | f :: _ -> st :: grown(i + 1)(n)(f :: st)
            | [] -> st :: grown(i + 1)(n)(st)

let recursive rounds i acc =
    if i == 10
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(9
        |> mk
        |> grown(0)(i % 3)
        |> showAll))

Ashes.IO.print(showAll(9
|> mk
|> wrapped(0)(3)) + "#" + showAll(9
|> mk
|> grown(0)(2)) + "#" + showAll(9
|> mk
|> wrapped(0)(0)) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
