// expect: 58786
type Expr =
    | EVar(Str)
    | EQual(Str, Str)

let mk name = EQual(name)(name)

let show e =
    match e with
        | EVar(n) -> n
        | EQual(a, b) -> a + "/" + b

let recursive churn i acc =
    if i == 0
    then acc
    else churn(i - 1)("c" + Ashes.Text.fromInt(i) :: acc)

let recursive drive i acc =
    if i == 0
    then acc
    else
        let e = mk("n" + Ashes.Text.fromInt(i))
        in
            let junk = churn(50)([])
            in
                drive(i - 1)(acc + Ashes.Text.byteLength(show(e)) + Ashes.Collection.List.length(junk))

0
|> drive(1000)
|> Ashes.IO.print
