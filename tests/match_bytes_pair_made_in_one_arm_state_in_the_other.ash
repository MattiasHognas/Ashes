// expect: t2,u+t2,u # t900,u # t5,u+t5,u
let tx i = "t" + Ashes.Text.fromInt(i) + ",u"

let ls i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let show v =
    v
    |> Ashes.Byte.length
    |> Ashes.Byte.subText(v)(0)

let heldOf i (st: Bytes) =
    match ls(i) with
        | s :: _ ->
            (Ashes.Byte.fromText(s), s
            |> Ashes.Byte.fromText
            |> Some)
        | [] -> (st, None)

let showHeld held =
    match held with
        | (a, Some(b)) -> show(a) + "+" + show(b)
        | (a, None) -> show(a)

let start =
    900
    |> tx
    |> Ashes.Byte.fromText

let all n =
    [start
    |> heldOf(n)
    |> showHeld]

Ashes.IO.print(Ashes.Text.join(" ")(all(2)) + " # " + Ashes.Text.join(" ")(all(4)) + " # " + Ashes.Text.join(" ")(all(5)))
