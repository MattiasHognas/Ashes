// expect: t900;t909|t2;t11|t1;t10#t900;t909|t0|t1|t2#t1;t10|t1;t10#11468
// A list of closures a call made is handed to the function's own call, whose result is bound by a
// let: the call answers a counted list holding the handed list in a cell, with a reference of its
// own. Run for 200 rounds over 0 to 6 levels, in the plain form, with the argument read out of a
// let-bound match, and with a closure over the handed list in the answer.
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

let showRes vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let recursive plain i st =
    if i == 0
    then [st]
    else
        let r =
            i
            |> mk
            |> plain(i - 1)
        in st :: r

let recursive picked i n st =
    if i == n
    then [st]
    else
        st :: picked(i + 1)(n)(let x = mk(i)
        in
            match x with
                | f :: _ -> [f]
                | [] -> [])

let recursive captured i st =
    if i == 0
    then
        [[given (u: Unit) -> show(st)], st]
    else
        let r =
            i
            |> mk
            |> captured(i - 1)
        in r

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(900
        |> mk
        |> plain(i % 7)
        |> showRes) + Ashes.Text.byteLength(900
        |> mk
        |> picked(0)(i % 7)
        |> showRes) + Ashes.Text.byteLength(900
        |> mk
        |> captured(i % 7)
        |> showRes))

Ashes.IO.print(showRes(900
|> mk
|> plain(2)) + "#" + showRes(900
|> mk
|> picked(0)(3)) + "#" + showRes(900
|> mk
|> captured(2)) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
