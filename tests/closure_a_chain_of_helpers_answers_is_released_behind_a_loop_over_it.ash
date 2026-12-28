// expect: t9t9t8t8t2t2|t9k0t8k0t7k0|600
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let show v = v(Unit)

let start i =
    i
    |> tx
    |> cl

// The state is read through a let inside a function given to a top-level helper.
let recursive behindLet i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        behindLet(i + 1)(n)(st)(given (j: Int) ->
            show(let s = st(Unit)
            in
                given (u: Unit) -> s))

// The state's answer goes through two helpers.
let recursive piped i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        piped(i + 1)(n)(st)(given (j: Int) ->
            Unit
            |> st
            |> cl
            |> show)

// The new state is made in the round as well.
let recursive renewed i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        renewed(i + 1)(n)(if i % 2 == 0
        then start(i)
        else st)(given (j: Int) ->
            show(let s = st(Unit)
            in
                given (u: Unit) -> s))

let none =
    given (j: Int) -> "k0"

let walk n =
    behindLet(0)(n)(start(9))(none) + piped(0)(n)(start(8))(none) + renewed(0)(n)(start(7))(none)

let recursive rounds i acc =
    if i == 50
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 5)))

Ashes.IO.print(walk(4) + "|" + walk(0) + "|" + Ashes.Text.fromInt(rounds(0)(0)))
