// expect: 1209 1409 2109 15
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

let recursive handed i n st =
    if i == n
    then [st]
    else
        match mks(i) with
            | _ :: x :: _ ->
                let a = part(x)
                in st :: handed(i + 1)(n)(a)
            | _ -> st :: handed(i + 1)(n)(st)

let recursive consed i n st =
    if i == n
    then [st]
    else
        match mks(i) with
            | _ :: x :: _ -> part(x) :: consed(i + 1)(n)(st)
            | _ -> st :: consed(i + 1)(n)(st)

let recursive both i n st =
    if i == n
    then [st]
    else
        match mks(i) with
            | _ :: x :: _ ->
                let a = part(x)
                in a :: st :: both(i + 1)(n)(a)
            | _ -> st :: both(i + 1)(n)(st)

let recursive leaving i n st =
    if i == n
    then [st]
    else
        match mks(i) with
            | _ :: x :: _ when i > 150 -> [part(x), st]
            | _ :: x :: _ -> leaving(i + 1)(n)(st)
            | _ -> leaving(i + 1)(n)(st)

let size v =
    v
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("#")
    |> Ashes.Text.byteLength
    |> Ashes.Text.fromInt

Ashes.IO.print(size(900
|> mk
|> handed(0)(200)) + " " + size(900
|> mk
|> consed(0)(200)) + " " + size(900
|> mk
|> both(0)(200)) + " " + size(900
|> mk
|> leaving(0)(200)))
