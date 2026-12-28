// expect: 221 258
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let sf f = f(Unit)

let mk i =
    if i % 4 == 3
    then []
    else
        [i
        |> tx
        |> cl, i + 9
        |> tx
        |> cl]

let show v =
    v
    |> Ashes.Collection.List.map(sf)
    |> Ashes.Text.join(";")

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100), mk(i + 200)]

let part (x: List(Unit -> Str)) =
    match x with
        | f :: _ ->
            [given (u: Unit) -> f(Unit) + "."]
        | [] -> []

let recursive leaving i n st =
    if i == n
    then [st]
    else
        match mks(i) with
            | _ :: x :: _ when i > 150 ->
                st :: leaving(i + 1)(n)(part(x))
            | _ :: x :: _ ->
                x
                |> part
                |> leaving(i + 1)(n)
            | _ -> leaving(i + 1)(n)(st)

let recursive late i n st =
    if i == n
    then [st]
    else
        match mks(i) with
            | _ :: x :: _ when i > n - 50 ->
                st :: late(i + 1)(n)(part(x))
            | _ :: x :: _ ->
                x
                |> part
                |> late(i + 1)(n)
            | _ -> late(i + 1)(n)(st)

let size v =
    v
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("#")
    |> Ashes.Text.byteLength
    |> Ashes.Text.fromInt

Ashes.IO.print(size(900
|> mk
|> leaving(0)(200)) + " " + size(900
|> mk
|> late(0)(1000)))
