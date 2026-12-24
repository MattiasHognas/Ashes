// expect: t2,t0,t0 # t41,t2,t41 # t4,t2,t2 # t43,t4,t43 # 1772
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let recursive walk fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> walk(rest)(f(1) :: acc)

let chosen i (st: Unit -> Str) =
    if i % 2 == 0
    then mk(i)
    else st

let showAll fs =
    fs
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(",")

let shown i =
    (let st =
        i + 40
        |> mk
        |> chosen(i)
    in
        let fs =
            [given (x) -> st, given (x) -> chosen(i + x)(st), given (x) -> chosen(i + x + 1)(st)]
        in
            []
            |> walk(fs)
            |> showAll)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(shown(i % 7)))

Ashes.IO.print(shown(0) + " # " + shown(1) + " # " + shown(2) + " # " + shown(3) + " # " + Ashes.Text.fromInt(rounds(0)(0)))
