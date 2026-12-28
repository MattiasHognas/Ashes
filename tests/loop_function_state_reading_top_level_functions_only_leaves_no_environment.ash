// expect: t1 t2t1t2 t2! 441 1183 485
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let recursive alone i n k =
    if i == n
    then k(1)
    else
        alone(i + 1)(n)(given (j: Int) -> tx(j))

let recursive beside i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        beside(i + 1)(n)(i
        |> tx
        |> cl)(given (j: Int) -> tx(j) + tx(j + 1))

let recursive chosen i n k =
    if i == n
    then k(1)
    else
        chosen(i + 1)(n)(if i % 2 == 0
        then
            given (j: Int) -> tx(j)
        else
            given (j: Int) -> tx(j + 1) + "!")

let recursive rounds f i acc =
    if i == 200
    then acc
    else
        rounds(f)(i + 1)(acc + Ashes.Text.byteLength(f(i % 7)(i)))

let total f =
    0
    |> rounds(f)(0)
    |> Ashes.Text.fromInt

Ashes.IO.print(alone(0)(3)(tx) + " " + beside(0)(3)(cl("s"))(given (j: Int) -> "k0") + " " + chosen(0)(2)(tx) + " " + total(given (n) ->
    given (i) ->
        alone(0)(n)(given (j: Int) -> tx(i + j))) + " " + total(given (n) ->
    given (i) ->
        beside(0)(n)(i
        |> tx
        |> cl)(given (j: Int) -> "k0")) + " " + total(given (n) ->
    given (i) -> chosen(0)(n)(tx)))
