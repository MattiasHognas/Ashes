// expect: t40! # t0! # t1! # t2! # 629
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let recursive last i n st =
    if i == n
    then
        let s = st(Unit)
        in
            given (u: Unit) -> s + "!"
    else
        i
        |> mk
        |> last(i + 1)(n)

let shown i =
    last(0)(i)(mk(i + 40))(Unit)

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(shown(i % 7)))

Ashes.IO.print(shown(0) + " # " + shown(1) + " # " + shown(2) + " # " + shown(3) + " # " + Ashes.Text.fromInt(rounds(0)(0)))
