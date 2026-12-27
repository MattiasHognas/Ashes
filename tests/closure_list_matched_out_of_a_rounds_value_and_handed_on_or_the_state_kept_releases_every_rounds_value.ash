// expect: t2;t11|t2;t11|t2;t11|t0;t9|t0;t9#t1;t10|t1;t10|t1;t10|t1;t10|t1;t10|t900;t909#11119
// Each round matches a list of closures out of a list the round made, names it with a let, and
// hands on either that name or the state unchanged, consed onto the accumulator as well. The
// round's list is released whichever is handed on, over 200 walks of 0 to 6 rounds, with the name
// bound by a let and with the matched name read as it is.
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

let mks i =
    if i % 5 == 3
    then []
    else [mk(i), mk(i + 100), mk(i + 200)]

let recursive loop i n st acc =
    if i == n
    then st :: acc
    else
        match mks(i) with
            | x :: _ ->
                let a = x
                in
                    let nx =
                        if i % 2 == 0
                        then a
                        else st
                    in loop(i + 1)(n)(nx)(nx :: acc)
            | [] ->
                let nx = st
                in loop(i + 1)(n)(nx)(nx :: acc)

let recursive direct i n st acc =
    if i == n
    then st :: acc
    else
        match mks(i) with
            | x :: _ ->
                let nx =
                    if i % 2 == 1
                    then x
                    else st
                in direct(i + 1)(n)(nx)(nx :: acc)
            | [] ->
                let nx = st
                in direct(i + 1)(n)(nx)(nx :: acc)

let walk n =
    loop(0)(n)(mk(900))([])

let walkDirect n =
    direct(0)(n)(mk(900))([])

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(i % 7
        |> walk
        |> showRes) + Ashes.Text.byteLength(i % 7
        |> walkDirect
        |> showRes))

Ashes.IO.print(showRes(walk(4)) + "#" + showRes(walkDirect(5)) + "#" + Ashes.Text.fromInt(rounds(0)(0)))
