// expect: 10 1/n1 n20
// The string parameter in a match whose arms both build arena cells, consumed by a callee that keeps it in a list returned to the caller.
type Expr =
    | EVar(Str)
    | EQual(Str, Str)

let resolve flag name =
    match flag with
        | true -> EQual(Ashes.Text.fromInt(1) + "")(name)
        | false -> EVar(name)

let show e =
    match e with
        | EVar(n) -> n
        | EQual(a, b) -> a + "/" + b

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let keepAll e acc = e :: acc

let recursive build i acc =
    if i == 0
    then acc
    else
        acc
        |> keepAll(resolve(i % 2 == 1)("n" + Ashes.Text.fromInt(i % 3)))
        |> build(i - 1)

let es = build(10)([])

let junk = churn(1000)([])

let first =
    match es with
        | e :: _ -> show(e)
        | [] -> "none"

let second =
    match es with
        | _ :: e :: _ -> show(e)
        | _ -> "none"

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(es)) + " " + first + " " + second + Ashes.Text.fromInt(Ashes.Collection.List.length(junk) - 1000))
