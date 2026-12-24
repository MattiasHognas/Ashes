// expect: t5t5 t2.t2t1.t1 t5t5t1 1339 1821 1681
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let recursive texts i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        texts(i + 1)(n)(let x = tx(i)
        in
            let s = st(Unit)
            in
                given (u: Unit) -> s)(given (j: Int) -> st(Unit))

let recursive joined i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        joined(i + 1)(n)(let x = tx(i)
        in
            let s = x + "."
            in
                given (u: Unit) -> s + x)(given (j: Int) -> st(Unit))

let recursive closures i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        closures(i + 1)(n)(let x =
            i
            |> tx
            |> cl
        in
            let s = st(Unit)
            in
                given (u: Unit) -> s)(given (j: Int) -> st(Unit) + tx(j))

let recursive rounds f i acc =
    if i == 200
    then acc
    else
        rounds(f)(i + 1)(acc + Ashes.Text.byteLength(f(i % 7)(i)))

let total f =
    0
    |> rounds(f)(0)
    |> Ashes.Text.fromInt

let start i =
    i
    |> tx
    |> cl

Ashes.IO.print(texts(0)(3)(start(5))(given (j: Int) -> "k0") + " " + joined(0)(3)(start(5))(given (j: Int) -> "k0") + " " + closures(0)(3)(start(5))(given (j: Int) -> "k0") + " " + total(given (n) ->
    given (i) ->
        texts(0)(n)(start(i))(given (j: Int) -> "k0")) + " " + total(given (n) ->
    given (i) ->
        joined(0)(n)(start(i))(given (j: Int) -> "k0")) + " " + total(given (n) ->
    given (i) ->
        closures(0)(n)(start(i))(given (j: Int) -> "k0")))
