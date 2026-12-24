// expect: 5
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

let recursive loop i n (k: Unit -> Str) st =
    if i == n
    then [st, [k]]
    else
        match mks(i) with
            | _ :: x :: _ ->
                x
                |> part
                |> loop(i + 1)(n)(k)
            | _ -> loop(i + 1)(n)(k)([k])

900
|> mk
|> loop(0)(2000)(5
|> tx
|> cl)
|> Ashes.Collection.List.map(show)
|> Ashes.Text.join("#")
|> Ashes.Text.byteLength
|> Ashes.Text.fromInt
|> Ashes.IO.print
