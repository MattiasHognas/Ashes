// expect: 53 t18|53 t18|64 v17
let cl s =
    given (u: Unit) -> s

let mk i = [cl("t" + Ashes.Text.fromInt(i)), cl("v" + Ashes.Text.fromInt(i))]

let headOf (x: List(Unit -> Str)) =
    match x with
        | f :: _ -> f
        | [] ->
            given (u: Unit) -> "none"

let app g x = g(x)

let recursive read (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + k(Unit)
    else
        st
        |> headOf
        |> read(i + 1)(n)(sum + Ashes.Text.byteLength(k(Unit)))(mk(i))

let recursive applied (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + k(Unit)
    else
        st
        |> app(headOf)
        |> applied(i + 1)(n)(sum + Ashes.Text.byteLength(k(Unit)))(mk(i))

let recursive tails (i: Int) (n: Int) (sum: Int) st k =
    if i == n
    then Ashes.Text.fromInt(sum) + " " + k(Unit)
    else
        st
        |> headOf
        |> tails(i + 1)(n)(sum + Ashes.Text.byteLength(k(Unit)))(match st with
            | [] -> mk(i)
            | _ :: rest -> rest)

Ashes.IO.print(read(0)(20)(0)(mk(900))(cl("first")) + "|" + applied(0)(20)(0)(mk(900))(cl("first")) + "|" + tails(0)(20)(0)(mk(900))(cl("first")))
