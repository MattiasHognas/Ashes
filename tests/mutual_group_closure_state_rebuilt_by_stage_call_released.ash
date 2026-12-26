// expect: t900,t0,t0,t998|t900,t0,t1001,t999 1000
// A member of a mutually recursive group hands on a closure a curry stage builds over a fresh text, written as the call itself: each round's closure is released when the next replaces it, over 0, 1, 2 and 1,000 rounds in a pair and in a ring of three, and the results are read after 1,000 further allocations
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive pairStage i n st =
    if i == n
    then st
    else
        i
        |> tx
        |> cl
        |> pairHeld(i + 1)(n)
and pairHeld i n st =
    if i == n
    then st
    else pairStage(i + 1)(n)(st)

let recursive ringStage i n st =
    if i == n
    then st
    else
        i
        |> tx
        |> cl
        |> ringHeld(i + 1)(n)
and ringHeld i n st =
    if i == n
    then st
    else
        ringLast(i + 1)(n)(if i % 4 == 1
        then
            i + 1000
            |> tx
            |> cl
        else st)
and ringLast i n st =
    if i == n
    then st
    else ringStage(i + 1)(n)(st)

let kept =
    [[900
    |> tx
    |> cl
    |> pairStage(0)(0), 901
    |> tx
    |> cl
    |> pairStage(0)(1), 902
    |> tx
    |> cl
    |> pairStage(0)(2), 903
    |> tx
    |> cl
    |> pairStage(0)(1000)], [900
    |> tx
    |> cl
    |> ringStage(0)(0), 901
    |> tx
    |> cl
    |> ringStage(0)(1), 902
    |> tx
    |> cl
    |> ringStage(0)(2), 903
    |> tx
    |> cl
    |> ringStage(0)(1000)]]

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let line ws =
    ws
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(",")

Ashes.IO.print(Ashes.Text.join("|")(Ashes.Collection.List.map(line)(kept)) + " " + Ashes.Text.fromInt(noise))
