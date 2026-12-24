// expect: a401234 b9 5784 t0123456789 0
type W =
    | One(Str)
    | Two(Str, Str)

let tx (i: Int) = "t" + Ashes.Text.fromInt(i)

let cut (s: Str) =
    if Ashes.Text.length(s) > 60
    then ""
    else s

let use (v: (Str, Int)) =
    match v with
        | (s, k) -> s + Ashes.Text.fromInt(k)

let headOf (vs: List(Str)) =
    match vs with
        | s :: _ -> s
        | [] -> ""

trait Rd(a) =
    | rd : a -> Str

implement Rd((Str, Int)) =
    | rd =
        given (v) ->
            match v with
                | (s, k) -> s + Ashes.Text.fromInt(k)

let recursive called (i: Int) (n: Int) (st: Str) =
    if i >= n
    then st
    else
        (st, i)
        |> use
        |> cut
        |> called(i + 1)(n)

let recursive written (i: Int) (n: Int) (st: Str) =
    if i >= n
    then st
    else
        (st, i)
        |> use
        |> written(i + 1)(n)

let recursive listed (i: Int) (st: Str) =
    if i <= 0
    then st
    else
        [st, tx(i)]
        |> headOf
        |> cut
        |> listed(i - 1)

let recursive method (i: Int) (n: Int) (st: Str) =
    if i >= n
    then st
    else
        (st, i)
        |> Rd.rd
        |> method(i + 1)(n)

let recursive total (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        total(i - 1)(acc + Ashes.Text.length(i
        |> tx
        |> called(0)(i % 5)) + Ashes.Text.length(i
        |> tx
        |> listed(3)))

Ashes.IO.print(called(0)(5)("a" + Ashes.Text.fromInt(4)) + " " + listed(4)("b" + Ashes.Text.fromInt(9)) + " " + Ashes.Text.fromInt(total(600)(0)) + " " + written(0)(10)("t" + "") + " " + method(0)(1)(""))
