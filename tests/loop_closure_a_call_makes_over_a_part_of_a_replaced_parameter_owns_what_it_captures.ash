// expect: 72 t18!|71 t14!|69 5t18|70 z18!|77 v17!
let cl s =
    given (u: Unit) -> s

let mk i = [cl("t" + Ashes.Text.fromInt(i)), cl("v" + Ashes.Text.fromInt(i))]

let wrap (x: List(Unit -> Str)) =
    match x with
        | f :: _ ->
            given (u: Unit) -> f(Unit) + "!"
        | [] ->
            given (u: Unit) -> "none"

let wrapPair (x: (Unit -> Str, Int)) =
    match x with
        | (f, n) ->
            given (u: Unit) -> Ashes.Text.fromInt(n) + f(Unit)

let wrapText (x: List(Str)) =
    match x with
        | s :: _ ->
            given (u: Unit) -> s + "!"
        | [] ->
            given (u: Unit) -> "none"

let recursive moved (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + k(Unit)
    else
        st
        |> wrap
        |> moved(i + 1)(n)(sum + Ashes.Text.byteLength(k(Unit)))(mk(i))

let recursive joined (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + k(Unit)
    else
        if i % 3 == 0
        then
            joined(i + 1)(n)(sum + Ashes.Text.byteLength(k(Unit)))(st)(k)
        else
            joined(i + 1)(n)(sum + Ashes.Text.byteLength(k(Unit)))(mk(i))(if i % 2 == 0
            then wrap(st)
            else k)

let recursive paired (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + k(Unit)
    else
        st
        |> wrapPair
        |> paired(i + 1)(n)(sum + Ashes.Text.byteLength(k(Unit)))((cl("t" + Ashes.Text.fromInt(i)), 5))

let recursive texts (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + k(Unit)
    else
        st
        |> wrapText
        |> texts(i + 1)(n)(sum + Ashes.Text.byteLength(k(Unit)))(["z" + Ashes.Text.fromInt(i)])

let recursive tails (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + k(Unit)
    else
        st
        |> wrap
        |> tails(i + 1)(n)(sum + Ashes.Text.byteLength(k(Unit)))(match st with
            | [] -> mk(i)
            | _ :: rest -> rest)

Ashes.IO.print(moved(0)(20)(0)(mk(900))(cl("first")) + "|" + joined(0)(20)(0)(mk(900))(cl("first")) + "|" + paired(0)(20)(0)((cl("p"), 5))(cl("first")) + "|" + texts(0)(20)(0)(["zz"])(cl("first")) + "|" + tails(0)(20)(0)(mk(900))(cl("first")))
