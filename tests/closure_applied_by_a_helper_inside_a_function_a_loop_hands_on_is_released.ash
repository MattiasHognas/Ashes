// expect: t5t5 t54 t5<t5> t5t5t5 1339 890 1681 1930
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let show v = v(Unit)

let measured v =
    Ashes.Text.byteLength(v(Unit)) + Ashes.Text.byteLength(v(Unit))

let bracketed v = "<" + v(Unit) + ">"

let recursive shown i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        shown(i + 1)(n)(st)(given (j: Int) ->
            show(let s = st(Unit)
            in
                given (u: Unit) -> s))

let recursive counted i n st k =
    if i == n
    then
        st(Unit) + Ashes.Text.fromInt(k(1))
    else
        counted(i + 1)(n)(st)(given (j: Int) ->
            measured(let s = st(Unit)
            in
                given (u: Unit) -> s))

let recursive wrapped i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        wrapped(i + 1)(n)(st)(given (j: Int) ->
            bracketed(let s = st(Unit)
            in
                given (u: Unit) -> s))

let recursive named i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        named(i + 1)(n)(st)(given (j: Int) ->
            let g =
                Unit
                |> st
                |> cl
            in show(g) + show(g))

let recursive rounds f i acc =
    if i == 200
    then acc
    else
        rounds(f)(i + 1)(acc + Ashes.Text.byteLength(f(i % 7)(i)))

let total f =
    0
    |> rounds(f)(0)
    |> Ashes.Text.fromInt

Ashes.IO.print(shown(0)(3)(5
|> tx
|> cl)(given (j: Int) -> "k0") + " " + counted(0)(3)(5
|> tx
|> cl)(given (j: Int) -> j) + " " + wrapped(0)(3)(5
|> tx
|> cl)(given (j: Int) -> "k0") + " " + named(0)(3)(5
|> tx
|> cl)(given (j: Int) -> "k0") + " " + total(given (n) ->
    given (i) ->
        shown(0)(n)(i
        |> tx
        |> cl)(given (j: Int) -> "k0")) + " " + total(given (n) ->
    given (i) ->
        counted(0)(n)(i
        |> tx
        |> cl)(given (j: Int) -> j)) + " " + total(given (n) ->
    given (i) ->
        wrapped(0)(n)(i
        |> tx
        |> cl)(given (j: Int) -> "k0")) + " " + total(given (n) ->
    given (i) ->
        named(0)(n)(i
        |> tx
        |> cl)(given (j: Int) -> "k0")))
