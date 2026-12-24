// expect: 690#1582#1980#1580#1580#690#1339#t7k0
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let answered i =
    ((let s = tx(i)
    in
        given (u: Unit) -> s))(Unit)

let joined i =
    ((let s = tx(i)
    in
        given (u: Str) -> [s, u]))(tx(i + 1))

let shadowed s =
    ((let s = s + "."
    in
        given (u: Str) ->
            given (v: Str) -> u + s + v))(tx(4))(s)

let partial s =
    ((let q = s + "."
    in
        given (u: Str) ->
            given (v: Str) -> u + q + v))(s)

let paired s =
    ((let q = s + "."
    in
        given (u: Str) -> (u, [q])))(s)

let named i =
    ((let s = tx(i)
    in
        let g =
            given (u: Unit) -> s
        in g))(Unit)

let recursive loop i n st k =
    if i == n
    then st(Unit) + k(1)
    else
        loop(i + 1)(n)(st)(given (j: Int) ->
            ((let s = st(Unit)
            in
                given (u: Unit) -> s))(Unit))

let recursive rounds f i acc =
    if i == 200
    then acc
    else
        rounds(f)(i + 1)(acc + Ashes.Text.byteLength(f(i)))

let total f =
    0
    |> rounds(f)(0)
    |> Ashes.Text.fromInt

let results =
    [total(answered), total(given (i) ->
        i
        |> joined
        |> Ashes.Text.join(",")), total(given (i) ->
        i
        |> tx
        |> shadowed), total(given (i) ->
        partial(tx(i))("")), total(given (i) ->
        match i
        |> tx
        |> paired with
            | (a, b) -> a + Ashes.Text.join(",")(b)), total(named), total(given (i) ->
        loop(0)(i % 7)(i
        |> tx
        |> cl)(given (j: Int) -> "k0")), loop(0)(0)(7
    |> tx
    |> cl)(given (j: Int) -> "k0")]

results
|> Ashes.Text.join("#")
|> Ashes.IO.print
