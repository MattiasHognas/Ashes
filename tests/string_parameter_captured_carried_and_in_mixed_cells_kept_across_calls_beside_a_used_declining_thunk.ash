// expect: used! 3000 k9+u k9|k9 q9 z9
// The declining helper is used: called once, its result printed before the rest.
// As string_parameter_captured_carried_and_in_mixed_cells_kept_across_calls, beside a used declining helper.
type Expr =
    | EVar(Str)
    | EPair(Expr, Expr)

let fa name =
    given (u: Str) -> name + u

let fb name = (EVar(name), EPair(EVar(name))(EVar("y")))

let recursive fc n name =
    if n == 0
    then EVar(name)
    else fc(n - 1)(name)

let fd flag name =
    if flag
    then EVar(name)
    else EPair(EVar(name))(EVar(name))

let recursive show e =
    match e with
        | EVar(n) -> n
        | EPair(a, b) -> show(a) + "|" + show(b)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let entry i =
    (let s = Ashes.Text.fromInt(i % 10)
    in
        let a = fa("k" + s)("+u")
        in
            let b =
                match fb("k" + s) with
                    | (x, _) -> show(x) + "|" + show(x)
            in
                let c =
                    "q" + s
                    |> fc(3)
                    |> show
                in
                    let d =
                        "z" + s
                        |> fd(i % 2 == 1)
                        |> show
                    in [a + " " + b, c, d])

let recursive drive i acc =
    if i == 0
    then acc
    else drive(i - 1)(entry(i + 8) :: acc)

let all = drive(1000)([])

let junk = churn(1000)([])

let total =
    Ashes.Collection.List.foldLeft(given (n) ->
        given (xs) -> n + Ashes.Collection.List.length(xs))(0)(all)

let firstRow =
    match all with
        | row :: _ -> Ashes.Text.join(" ")(row)
        | [] -> ""

Ashes.IO.print(Ashes.Text.fromInt(total + Ashes.Collection.List.length(junk) - 1000) + " " + firstRow)
