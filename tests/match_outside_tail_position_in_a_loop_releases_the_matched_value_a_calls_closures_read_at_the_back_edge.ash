// expect: 1209 1005 5 t297.- 1409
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

let size v =
    v
    |> show
    |> Ashes.Text.byteLength

let showO o =
    match o with
        | Some(v) -> show(v)
        | None -> "-"

let recursive consed i n st =
    if i == n
    then [st]
    else
        let v =
            match mks(i) with
                | _ :: x :: _ -> part(x)
                | _ -> st
        in st :: consed(i + 1)(n)(v)

let recursive summed i n st acc =
    if i == n
    then acc + size(st)
    else
        let v =
            match mks(i) with
                | _ :: x :: _ -> part(x)
                | _ -> st
        in summed(i + 1)(n)(v)(acc + size(v))

let recursive last i n st =
    if i == n
    then [st]
    else
        let v =
            match mks(i) with
                | _ :: x :: _ -> part(x)
                | _ -> st
        in last(i + 1)(n)(v)

let recursive wrapped i n st =
    if i == n
    then st
    else
        let v =
            match mks(i) with
                | _ :: x :: _ ->
                    x
                    |> part
                    |> Some
                | _ -> st
        in
            if i % 7 == 0
            then wrapped(i + 1)(n)(None)
            else wrapped(i + 1)(n)(v)

let recursive gathered i n st acc =
    if i == n
    then st :: acc
    else
        let v =
            match mks(i) with
                | _ :: x :: _ -> part(x)
                | _ -> st
        in gathered(i + 1)(n)(st)(v :: acc)

let total v =
    v
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("#")
    |> Ashes.Text.byteLength
    |> Ashes.Text.fromInt

Ashes.IO.print(total(900
|> mk
|> consed(0)(200)) + " " + Ashes.Text.fromInt(summed(0)(200)(mk(900))(0)) + " " + total(900
|> mk
|> last(0)(200)) + " " + showO(900
|> mk
|> Some
|> wrapped(0)(198)) + showO(900
|> mk
|> Some
|> wrapped(0)(197)) + " " + total(gathered(0)(200)(mk(900))([])))
