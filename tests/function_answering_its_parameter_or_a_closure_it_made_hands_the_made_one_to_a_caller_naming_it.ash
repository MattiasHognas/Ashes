// expect: t9 t8 t57 t6 t5 t4 t57 t2 t1 /153/153/153/t1t57
let tx i = "t" + Ashes.Text.fromInt(i)

let sh (v: Str) = v

let show (v: Int -> Str) =
    0
    |> v
    |> sh

let step (i: Int) (st: Int -> Str) =
    if i % 4 == 3
    then st
    else
        let x = tx(i)
        in
            given (u: Int) -> x

let recursive direct (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        direct(i - 1)(st)(acc + show(step(i)(st)) + " ")

let recursive named (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        let f = step(i)(st)
        in named(i - 1)(st)(acc + show(f) + " ")

let recursive applied (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        applied(i - 1)(st)(acc + sh(step(i)(st)(0)) + " ")

let recursive bound (i: Int) (st: Int -> Str) (acc: Str) =
    if i == 0
    then acc
    else
        let s =
            st
            |> step(i)
            |> show
        in bound(i - 1)(st)(acc + s + " ")

let seed (i: Int) =
    given (u: Int) -> tx(i + 7)

let size s =
    s
    |> Ashes.Text.byteLength
    |> Ashes.Text.fromInt

Ashes.IO.print(direct(9)(seed(50))("") + "/" + size(named(40)(seed(51))("")) + "/" + size(applied(40)(seed(52))("")) + "/" + size(bound(40)(seed(53))("")) + "/" + show(50
|> seed
|> step(1)) + show(50
|> seed
|> step(3)))
